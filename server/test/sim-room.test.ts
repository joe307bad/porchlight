// The server running a town end to end: a real game server with the simulation
// worker (sim/), played by SDK clients. Nobody hosts; each player arriving gets the
// whole town, then deltas; a client's world is turned down; Manage's feed has the
// town's traffic with nobody in it, looked at closely or not; and where a car is,
// is a request away. Skipped where there's no build of the worker.

import assert from 'node:assert/strict';
import { after, before, test } from 'node:test';
import { Client } from '@colyseus/sdk';
import { SESSION_COOKIE } from '../src/app.ts';
import { seal } from '../src/cookies.ts';
import { startGameServer, type GameServer } from '../src/multiplayer/index.ts';
import { MemoryPersistence, STARTER_TOWNS } from '../src/multiplayer/persistence.ts';
import { RaceWatch, type CourseLine } from '../src/multiplayer/played.ts';
import { MSG_COMPANY, MSG_SPAWN, MSG_WORLD, MSG_WORLD_DELTA, MSG_WORLD_WANT, SERVER_HOST } from '../src/multiplayer/protocol.ts';
import { findWorker } from '../src/sim/pool.ts';

const worker = findWorker({ ...process.env, SIM: undefined });
const skip = worker ? false : 'no build of the simulation worker (sim/)';

const SECRET = 'x'.repeat(40);
const APP = 'http://localhost:5173';
const persistence = new MemoryPersistence();
let game: GameServer;
let base = '';
const KEY = STARTER_TOWNS[0].key;

const token = (sub: string) => seal(SECRET, { sub, name: `Person ${sub}`, email: null, idToken: 't' }, 3600);
const headers = (sub: string) => ({ cookie: `${SESSION_COOKIE}=${token(sub)}`, origin: APP });

async function until(what: string, check: () => boolean, ms = 20_000): Promise<void> {
  const end = Date.now() + ms;
  while (!check()) {
    if (Date.now() > end) throw new Error(`timed out waiting for ${what}`);
    await new Promise((r) => setTimeout(r, 20));
  }
}

// The town's clock (US Eastern) at the next weekday's 8:30 am, whenever the tests run: the morning rush, with people out
// walking (nobody wanders, so at midnight there'd be nobody to meet). The worker reads SIM_CLOCK_SHIFT_MS.
function shiftToMorningRush(now = Date.now()): number {
  const parts = Object.fromEntries(new Intl.DateTimeFormat('en-US', { timeZone: 'America/New_York', weekday: 'short', hour: 'numeric', minute: 'numeric', hourCycle: 'h23' }).formatToParts(new Date(now)).map((p) => [p.type, p.value]));
  const days = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
  let day = days.indexOf(parts.weekday);
  let minutes = 8 * 60 + 30 - (Number(parts.hour) * 60 + Number(parts.minute));
  if (minutes <= 0) { minutes += 24 * 60; day = (day + 1) % 7; }
  while (day === 0 || day === 6) { minutes += 24 * 60; day = (day + 1) % 7; }
  return minutes * 60_000;
}
process.env.SIM_CLOCK_SHIFT_MS ??= String(shiftToMorningRush());

before(async () => {
  if (!worker) return;
  persistence.start();
  game = await startGameServer({
    port: 0,
    appUrl: APP,
    sessionSecret: SECRET,
    persistence,
    handleSignals: false,
    handler: async (_req, res) => {
      res.writeHead(404);
      res.end();
    },
    sim: worker,
  });
  base = `http://localhost:${game.port}`;
  game.sim!.pool.log = () => {};
  await until('the town to be run', () => !!game.sim!.running(KEY));
});

after(async () => {
  if (game) await game.server.gracefullyShutdown(false);
});

test('the server hosts its towns: the whole town on arrival, then deltas', { skip }, async () => {
  const c = new Client(`${base}/mp`);
  c.auth.token = token('walker');
  const id = (await (await fetch(`${base}/mp/characters`, { method: 'POST', headers: { ...headers('walker'), 'content-type': 'application/json' }, body: JSON.stringify({ name: 'Walker' }) })).json()).id;
  const worlds: { cars: Uint8Array; people: Uint8Array; looks: string[] }[] = [];
  const deltas: Uint8Array[] = [];
  const room = await c.joinOrCreate('city', { town: KEY, width: 256, height: 256, character: id, follows: 1 });
  room.onMessage(MSG_SPAWN, () => {});
  room.onMessage(MSG_WORLD, (m) => worlds.push(m));
  room.onMessage(MSG_WORLD_DELTA, (m) => deltas.push(m.d));
  await until('the server to host', () => room.state.host === SERVER_HOST);
  await until('the whole town', () => worlds.length > 0);
  await until('deltas', () => deltas.length >= 5);
  const w = worlds[0];
  assert.ok(w.cars.byteLength > 0 && w.cars.byteLength % 7 === 0);
  // Each delta is of the town the player was sent (same counts), and smaller than it.
  for (const d of deltas) {
    const v = new DataView(d.buffer, d.byteOffset, d.byteLength);
    assert.equal(v.getUint16(0), w.cars.byteLength / 7);
    assert.equal(v.getUint16(2), w.people.byteLength / 7);
  }
  const avg = deltas.reduce((s, d) => s + d.byteLength, 0) / deltas.length;
  assert.ok(avg < (w.cars.byteLength + w.people.byteLength) * 0.6, `a delta averages ${avg} B`);

  // A player's world is turned down while the server hosts.
  const before = worlds.length;
  room.send(MSG_WORLD, { cars: new Uint8Array([1, 2, 3, 4, 5, 6, 7]), people: new Uint8Array(0), looks: [] });
  await new Promise((r) => setTimeout(r, 300));
  assert.ok(worlds.slice(before).every((x) => x.cars.byteLength !== 7));

  // A game whose town wasn't ready for the whole asks again: sent it (once a second at most).
  const had = worlds.length;
  room.send(MSG_WORLD_WANT, {});
  room.send(MSG_WORLD_WANT, {});
  await until('the whole town again', () => worlds.length > had);
  await new Promise((r) => setTimeout(r, 300));
  assert.equal(worlds.length, had + 1);

  // Where's car 0? As the simulation has it.
  const where = await (await fetch(`${base}/mp/sim/where?town=${encodeURIComponent(KEY)}&kind=car&i=0`, { headers: headers('walker') })).json();
  assert.equal(where.kind, 'car');
  assert.ok(where.x >= 0 && where.x <= 256 && where.y >= 0 && where.y <= 256);
  assert.equal((await fetch(`${base}/mp/sim/where?town=${encodeURIComponent(KEY)}&kind=car&i=99999`, { headers: headers('walker') })).status, 404);
  await room.leave();
});

/** A game following the server's town: its townsfolk records, the whole then each delta patched in (sim/src/Delta.cs). */
function follow(room: { onMessage: (type: string, cb: (m: any) => void) => void }): { people: () => Uint8Array | null } {
  let people: Uint8Array | null = null;
  room.onMessage(MSG_WORLD, (m) => {
    people = new Uint8Array(m.people);
  });
  room.onMessage(MSG_WORLD_DELTA, (m) => {
    const d: Uint8Array = m.d;
    if (!people) return;
    const v = new DataView(d.buffer, d.byteOffset, d.byteLength);
    if (v.getUint16(2) * 7 !== people.byteLength) return;
    let at = 4;
    const cars = v.getUint16(at);
    at += 2 + cars * 9;
    const n = v.getUint16(at);
    at += 2;
    for (let k = 0; k < n; k++, at += 9) people.set(d.subarray(at + 2, at + 9), v.getUint16(at) * 7);
  });
  return { people: () => people };
}

const personAt = (people: Uint8Array, i: number) => ({ x: ((people[i * 7] << 8) | people[i * 7 + 1]) / 100, z: ((people[i * 7 + 2] << 8) | people[i * 7 + 3]) / 100 });

test("a townsperson following a player is seen following them by everyone in the town, and let go they walk on from there", { skip }, async () => {
  const join = async (sub: string) => {
    const c = new Client(`${base}/mp`);
    c.auth.token = token(sub);
    const id = (await (await fetch(`${base}/mp/characters`, { method: 'POST', headers: { ...headers(sub), 'content-type': 'application/json' }, body: JSON.stringify({ name: sub }) })).json()).id;
    const room = await c.joinOrCreate('city', { town: KEY, width: 256, height: 256, character: id, follows: 1 });
    room.onMessage('*', () => {});
    return room;
  };
  const leader = await join('leader');
  const seen = follow(leader);
  await until('the leader to have the town', () => !!seen.people());
  // Someone out walking (every townsperson has a day of their own; the hidden sentinel is someone indoors): the
  // leader walks up to them (a first move is taken as given).
  const shown = (p: Uint8Array, i: number) => !(personAt(p, i).x >= 655.35 && personAt(p, i).z >= 655.35);
  let who = -1;
  await until('someone out walking', () => {
    const p = seen.people()!;
    for (let i = 0; i < p.byteLength / 7; i++) if (shown(p, i)) return (who = i) >= 0;
    return false;
  }, 30_000);
  const start = personAt(seen.people()!, who);
  let seq = 0;
  const moveTo = (x: number, z: number) => leader.send('move', { seq: ++seq, t: Math.round(performance.now()), epoch: 0, x, y: 0, z, yaw: 0, anim: 1, car: 0, ride: '' });
  moveTo(start.x + 0.6, start.z);
  await until('the leader placed', () => leader.state.players?.get(leader.sessionId)?.x > 0);
  const watcher = await join('watcher');
  const watched = follow(watcher);
  watcher.send('move', { seq: 1, t: Math.round(performance.now()), epoch: 0, x: start.x + 1, y: 0, z: start.z + 1, yaw: 0, anim: 0, car: 0, ride: '' });
  await until('the watcher to have the town', () => !!watched.people());

  // Stopped, then led off a tile and a half east: the watcher sees them there, and the leader's company says so.
  const say = (x: number, mode: number) => leader.send(MSG_COMPANY, { c: `${who},${mode},${x.toFixed(2)},${start.z.toFixed(2)},1.57` });
  say(start.x + 0.2, 1);
  const near = (x: number) => {
    const p = watched.people();
    if (!p) return false;
    const at = personAt(p, who);
    return Math.abs(at.x - x) < 0.05 && Math.abs(at.z - start.z) < 0.05;
  };
  await until('the watcher to see them stopped', () => near(start.x + 0.2), 5000);
  for (let k = 1; k <= 15; k++) {
    moveTo(start.x + 0.6 + k * 0.1, start.z);
    say(start.x + 0.2 + k * 0.1, 2);
    await new Promise((r) => setTimeout(r, 100));
  }
  await until('the watcher to see them following', () => near(start.x + 1.7), 5000);
  assert.match(watcher.state.players.get(leader.sessionId)?.company ?? '', new RegExp(`^${who},2,`));
  // Held: still there a second on, the leader standing still.
  for (let k = 0; k < 10; k++) {
    say(start.x + 1.7, 2);
    await new Promise((r) => setTimeout(r, 100));
  }
  assert.ok(near(start.x + 1.7), 'held where the leader says');

  // Let go: they walk on to where they were going, from there (never jumping back to where they were).
  leader.send(MSG_COMPANY, { c: '' });
  await until('the leader to have nobody', () => watcher.state.players.get(leader.sessionId)?.company === '');
  let far = 0;
  await until('them to stroll on', () => {
    const at = personAt(watched.people()!, who);
    far = Math.max(far, Math.hypot(at.x - (start.x + 1.7), at.z - start.z));
    return far > 0.2;
  }, 10_000);
  assert.ok(far < 4, `let go, they walk on from where they were let go (${far.toFixed(2)} tiles at most)`);
  await leader.leave();
  await watcher.leave();
});

test('an older game that can\'t follow the server\'s town gets a player hosting instead', { skip }, async () => {
  const join = async (sub: string, follows: boolean) => {
    const c = new Client(`${base}/mp`);
    c.auth.token = token(sub);
    const id = (await (await fetch(`${base}/mp/characters`, { method: 'POST', headers: { ...headers(sub), 'content-type': 'application/json' }, body: JSON.stringify({ name: sub }) })).json()).id;
    const room = await c.joinOrCreate('city', { town: KEY, width: 256, height: 256, character: id, ...(follows ? { follows: 1 } : {}) });
    room.onMessage('*', () => {});
    // A first move puts them somewhere (only someone somewhere can host).
    room.send('move', { seq: 1, t: Math.round(performance.now()), epoch: 0, x: 128, y: 0, z: 128, yaw: 0, anim: 0, car: 0, ride: '' });
    return room;
  };
  const newer = await join('newer', true);
  await until('the server to host', () => newer.state.host === SERVER_HOST);
  const older = await join('older', false);
  await until('a player to host', () => newer.state.host !== SERVER_HOST && newer.state.host !== '');
  // While a player runs it, what's asked of the town is theirs (it's what the players see), not the simulation's.
  const host = [newer, older].find((r) => r.state.host === r.sessionId)!;
  host.send(MSG_WORLD, { cars: new Uint8Array([0x01, 0xf4, 0x01, 0xf4, 0, 0, 0]), people: new Uint8Array(0), looks: [] });
  const car0 = async () => (await (await fetch(`${base}/mp/sim/where?town=${encodeURIComponent(KEY)}&kind=car&i=0`, { headers: headers('older') })).json()) as { x: number; y: number };
  let seen = { x: -1, y: -1 };
  for (let i = 0; i < 50 && !(seen.x === 5 && seen.y === 5); i++) {
    seen = await car0();
    await new Promise((r) => setTimeout(r, 50));
  }
  assert.deepEqual([seen.x, seen.y], [5, 5]);
  await older.leave();
  await until('the server to host again', () => newer.state.host === SERVER_HOST);
  await newer.leave();
});

test('the feed has every town\'s traffic, nobody in them; towns not looked at closely come once a second', { skip }, async () => {
  const ctl = new AbortController();
  const res = await fetch(`${base}/mp/traffic/feed`, { headers: headers('viewer'), signal: ctl.signal });
  assert.equal(res.status, 200);
  const reader = res.body!.getReader();
  let buf = new Uint8Array(0);
  let feedId = '';
  let ids = new Map<number, string>();
  const frames: { at: number; rooms: { key: string; age: number; cars: number }[] }[] = [];
  const read = async () => {
    for (;;) {
      const { value, done } = await reader.read();
      if (done) return;
      const joined = new Uint8Array(buf.length + value.length);
      joined.set(buf);
      joined.set(value, buf.length);
      buf = joined;
      for (;;) {
        if (buf.length < 5) break;
        const v = new DataView(buf.buffer, buf.byteOffset);
        const len = v.getUint32(0, true);
        if (buf.length < 4 + len) break;
        const type = buf[4];
        const body = buf.subarray(5, 4 + len);
        buf = buf.subarray(4 + len);
        if (type === 1) {
          const j = JSON.parse(new TextDecoder().decode(body));
          feedId = j.feed;
          ids = new Map(j.rooms.map((r: { id: number; key: string }) => [r.id, r.key]));
        } else if (type === 2) {
          const b = new DataView(body.buffer, body.byteOffset, body.byteLength);
          const n = b.getUint16(8, true);
          let o = 10;
          const rooms = [];
          for (let i = 0; i < n; i++) {
            const id = b.getUint32(o, true), age = b.getUint16(o + 4, true), players = b.getUint16(o + 6, true);
            o += 8 + players * 18;
            let cars = 0;
            if (age !== 0xfffe) {
              cars = b.getUint16(o, true);
              o += 2 + cars * 7;
              const people = b.getUint16(o, true);
              o += 2 + people * 7;
            }
            rooms.push({ key: ids.get(id) ?? '?', age, cars });
          }
          assert.equal(o, body.byteLength);
          frames.push({ at: Date.now(), rooms });
        }
      }
    }
  };
  const reading = read().catch(() => {});
  await until('every starter town in the feed with its traffic', () => {
    const last = frames.at(-1);
    return !!last && STARTER_TOWNS.every((t) => last.rooms.some((r) => r.key === t.key && r.cars > 0));
  });
  // Looking closely at one town: it every tick, the others' traffic once a second.
  const focus = await fetch(`${base}/mp/traffic/focus`, { method: 'POST', headers: { ...headers('viewer'), 'content-type': 'application/json' }, body: JSON.stringify({ feed: feedId, towns: [KEY] }) });
  assert.equal(focus.status, 200);
  assert.equal((await fetch(`${base}/mp/traffic/focus`, { method: 'POST', headers: { ...headers('someone-else'), 'content-type': 'application/json' }, body: JSON.stringify({ feed: feedId, towns: [] }) })).status, 404);
  const from = frames.length;
  await until('two seconds of frames', () => frames.length - from >= 20);
  const later = frames.slice(from + 1);
  const other = STARTER_TOWNS[1].key;
  assert.ok(later.every((f) => f.rooms.find((r) => r.key === KEY)!.age !== 0xfffe), 'the focused town every tick');
  const full = later.filter((f) => f.rooms.find((r) => r.key === other)!.age !== 0xfffe).length;
  assert.ok(full >= 1 && full <= 4, `the other town in full ${full} times in ${later.length}`);
  ctl.abort();
  await reading;
});

test("the server knows the town's race course and parked cars: a car far off isn't taken", { skip, timeout: 60_000 }, async () => {
  const ground = (await game.sim!.pool.ask(KEY, 'ground', 0)) as { course: { points: number[][] }; parked: [number, number][] };
  assert.ok(ground.course.points.length > 2 && ground.parked.length > 10);
  const id = (await (await fetch(`${base}/mp/characters`, { method: 'POST', headers: { ...headers('taker'), 'content-type': 'application/json' }, body: JSON.stringify({ name: 'Taker' }) })).json()).id;
  const c = new Client(`${base}/mp`);
  c.auth.token = token('taker');
  const room = await c.joinOrCreate('city', { town: KEY, width: 256, height: 256, character: id, follows: 1 });
  room.onMessage('*', () => {});
  const far = ground.parked.findIndex((p) => Math.hypot(p[0] - ground.parked[0][0], p[1] - ground.parked[0][1]) > 30);
  const [x, z] = ground.parked[0];
  room.send('move', { seq: 1, t: 1, epoch: 0, x, y: 0, z, yaw: 0, anim: 0, car: 0, ride: '' });
  await new Promise((r) => setTimeout(r, 1_000)); // the room has learnt the ground
  room.send('take', { car: `p${far}` });
  room.send('take', { car: 'p99999' });
  room.send('take', { car: 't99999' });
  room.send('take', { car: 'p0' });
  await until('the car beside them', () => room.state.taken !== '');
  assert.equal(room.state.taken, 'p0');
  await room.leave();
});

test("a marathon is run along the town's own course", { skip, timeout: 60_000 }, async () => {
  const { course } = (await game.sim!.pool.ask(KEY, 'ground', 0)) as { course: CourseLine };
  const w = new RaceWatch(course);
  assert.ok(w.length > 100);
  let t = 0, got: number | null = null;
  for (let k = 1; k < course.points.length; k++) {
    const [a, b] = [course.points[k - 1], course.points[k]];
    const d = Math.hypot(b[0] - a[0], b[1] - a[1]);
    for (let s = 0; s <= d; s += 0.2) got = w.step(a[0] + ((b[0] - a[0]) * s) / (d || 1), a[1] + ((b[1] - a[1]) * s) / (d || 1), true, (t += 33)) ?? got;
  }
  assert.ok(got !== null && got * 6.2 > w.length * 0.8, `${got} s for ${w.length}`);
});
