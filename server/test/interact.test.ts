// Hugs, high fives and picnics, end to end: a real server on a spare port,
// played by SDK clients the way the game plays it (docs/interactions.md).

import assert from 'node:assert/strict';
import { after, before, test } from 'node:test';
import { Client, type Room } from '@colyseus/sdk';
import { SESSION_COOKIE } from '../src/app.ts';
import { seal } from '../src/cookies.ts';
import { startGameServer, type GameServer } from '../src/multiplayer/index.ts';
import { MemoryPersistence } from '../src/multiplayer/persistence.ts';
import { apart, onFoot, parseAct } from '../src/multiplayer/interact.ts';
import { MSG_ACT, MSG_ANSWER, MSG_ANSWERED, MSG_ASK, MSG_ASKED, MSG_COMPANY, MSG_PICNIC, MSG_SIT, MSG_SPAWN, MSG_STAND } from '../src/multiplayer/protocol.ts';

const SECRET = 'x'.repeat(40);
const persistence = new MemoryPersistence();
let game: GameServer;
let base = '';

const token = (sub: string) => seal(SECRET, { sub, name: `Person ${sub}`, email: null, idToken: 't' }, 3600);

async function character(sub: string, name: string): Promise<string> {
  const res = await fetch(`${base}/mp/characters`, {
    method: 'POST',
    headers: { cookie: `${SESSION_COOKIE}=${token(sub)}`, 'content-type': 'application/json' },
    body: JSON.stringify({ name }),
  });
  return ((await res.json()) as { id: string }).id;
}

async function until(what: string, check: () => boolean, ms = 3000): Promise<void> {
  const end = Date.now() + ms;
  while (!check()) {
    if (Date.now() > end) throw new Error(`timed out waiting for ${what}`);
    await new Promise((r) => setTimeout(r, 20));
  }
}

const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

let seq = 0;
const move = (room: Room, x: number, z: number, extra: { anim?: number; car?: number } = {}) =>
  room.send('move', { seq: ++seq & 0xffff, t: Math.round(performance.now()), epoch: 0, x, y: 0, z, yaw: 0, anim: 0, car: 0, ride: '', ...extra });

interface Asked {
  from: string;
  name: string;
  kind: string;
}
interface Answered {
  by: string;
  name: string;
  kind: string;
  yes: boolean;
}

/** Players in one town, each placed where given and seeing the others. */
async function players(town: string, at: [number, number][]): Promise<{ rooms: Room[]; asked: Asked[][]; answered: Answered[][] }> {
  const sub = `sub-${town}`;
  const rooms: Room[] = [];
  const asked: Asked[][] = [];
  const answered: Answered[][] = [];
  for (let i = 0; i < at.length; i++) {
    const c = new Client(`${base}/mp`);
    c.auth.token = token(sub);
    const room = await c.joinOrCreate('city', { town, width: 128, height: 128, character: await character(sub, `P${i}`) });
    room.onMessage(MSG_SPAWN, () => {});
    const mine: Asked[] = [];
    const told: Answered[] = [];
    room.onMessage(MSG_ASKED, (m: Asked) => mine.push(m));
    room.onMessage(MSG_ANSWERED, (m: Answered) => told.push(m));
    asked.push(mine);
    answered.push(told);
    rooms.push(room);
  }
  rooms.forEach((r, i) => move(r, at[i][0], at[i][1]));
  await until('everyone to see everyone', () => rooms.every((r) => rooms.every((o) => !!r.state.players?.get(o.sessionId))));
  return { rooms, asked, answered };
}

const actOf = (viewer: Room, of: Room): string => viewer.state.players.get(of.sessionId)?.act ?? '';

before(async () => {
  game = await startGameServer({
    port: 0,
    appUrl: 'http://localhost:5173',
    sessionSecret: SECRET,
    persistence,
    handleSignals: false,
    handler: async (_req, res) => {
      res.writeHead(404);
      res.end();
    },
  });
  base = `http://localhost:${game.port}`;
});

after(async () => {
  await game.server.gracefullyShutdown(false);
});

test('Player.act reads back what the room writes', () => {
  assert.deepEqual(parseAct('hug,abc'), { kind: 'hug', partner: 'abc', record: null });
  assert.deepEqual(parseAct('five,#12'), { kind: 'five', partner: '', record: 12 });
  assert.deepEqual(parseAct('sit,3,1'), { kind: 'sit', picnic: '3', seat: 1 });
  assert.equal(parseAct(''), null);
  assert.equal(parseAct('dance,abc'), null);
});

test('stood aboard a train is on foot, and two aboard the same train are measured in its carriages (#40)', () => {
  assert.equal(onFoot({ car: 0, ride: '', away: false }), true);
  assert.equal(onFoot({ car: 0, ride: 'train:0:4.5:1.2', away: false }), true);
  assert.equal(onFoot({ car: 0, ride: 'some-driver', away: false }), false);
  assert.equal(onFoot({ car: 2, ride: '', away: false }), false);
  // Side by side in the carriage, but 20 tiles apart in the world (each one's position lags the train by their round trip).
  const a = { x: 100, z: 0, ride: 'train:1:4.5:1.2' };
  const b = { x: 120, z: 0, ride: 'train:1:5.5:1.2' };
  assert.equal(apart(a, b), 1);
  // Different trains, or one not aboard: as ever, in the world.
  assert.equal(apart(a, { ...b, ride: 'train:0:5.5:1.2' }), 20);
  assert.equal(apart(a, { x: 120, z: 0, ride: '' }), 20);
});

test('a high five is asked for, said yes to, and over for both at once', async () => {
  const { rooms, asked, answered } = await players('seed=five', [
    [20, 20],
    [20.6, 20],
  ]);
  const [a, b] = rooms;
  a.send(MSG_ASK, { to: b.sessionId, kind: 'five' });
  await until('the ask to reach them', () => asked[1].length === 1);
  assert.deepEqual(asked[1][0], { from: a.sessionId, name: 'P0', kind: 'five' });
  // Nothing happens until they say yes.
  await sleep(100);
  assert.equal(actOf(b, a), '');
  b.send(MSG_ANSWER, { from: a.sessionId, kind: 'five', yes: true });
  await until('both high-fiving', () => actOf(b, a) === `five,${b.sessionId}` && actOf(a, b) === `five,${a.sessionId}`);
  assert.deepEqual(answered[0][0], { by: b.sessionId, name: 'P1', kind: 'five', yes: true });
  // Over after GESTURE_MS (1.6 s), for both.
  await until('the high five to be over', () => actOf(a, a) === '' && actOf(a, b) === '', 3000);
  await Promise.all(rooms.map((r) => r.leave()));
});

test('no means no; too far, or in a car, nobody is asked; and asking someone who asked you is a yes', async () => {
  const { rooms, asked, answered } = await players('seed=hug', [
    [40, 40],
    [40.5, 40],
    [50, 40],
  ]);
  const [a, b, far] = rooms;
  a.send(MSG_ASK, { to: b.sessionId, kind: 'hug' });
  await until('the ask', () => asked[1].length === 1);
  b.send(MSG_ANSWER, { from: a.sessionId, kind: 'hug', yes: false });
  await until('the no', () => answered[0].length === 1);
  assert.equal(answered[0][0].yes, false);
  await sleep(100);
  assert.equal(actOf(a, a), '');

  // Across the park, or at the wheel: no ask goes out.
  await sleep(1_000); // ASK_GAP_MS
  a.send(MSG_ASK, { to: far.sessionId, kind: 'hug' });
  move(b, 40.5, 40, { anim: 4, car: 1 });
  await until('them at the wheel', () => a.state.players.get(b.sessionId)?.car === 1);
  far.send(MSG_ASK, { to: a.sessionId, kind: 'hug' });
  b.send(MSG_ASK, { to: a.sessionId, kind: 'hug' });
  await sleep(200);
  assert.equal(asked[2].length, 0);
  assert.equal(asked[0].length, 0);

  // Out of the car: each asks the other for a hug, which is as good as a yes from both.
  move(b, 40.5, 40);
  await until('them out', () => a.state.players.get(b.sessionId)?.car === 0);
  await sleep(1_000);
  a.send(MSG_ASK, { to: b.sessionId, kind: 'hug' });
  await until('the ask', () => asked[1].length === 2);
  b.send(MSG_ASK, { to: a.sessionId, kind: 'hug' });
  await until('hugging', () => actOf(far, a) === `hug,${b.sessionId}` && actOf(far, b) === `hug,${a.sessionId}`);
  // One walks off mid-hug: over for both.
  move(b, 45, 40, { anim: 2 });
  await until('the hug broken off', () => actOf(far, a) === '' && actOf(far, b) === '');
  await Promise.all(rooms.map((r) => r.leave()));
});

test('a hug with a townsperson is only for someone in their company', async () => {
  const { rooms } = await players('seed=folk', [[30, 30]]);
  const [a] = rooms;
  a.send(MSG_ACT, { kind: 'hug', record: 4 });
  await sleep(150);
  assert.equal(actOf(a, a), '');
  a.send(MSG_COMPANY, { c: '4,1,30.30,30.00,1.00' });
  await until('them stopped to chat', () => a.state.players.get(a.sessionId)?.company !== '');
  a.send(MSG_ACT, { kind: 'hug', record: 4 });
  await until('the hug', () => actOf(a, a) === 'hug,#4');
  await until('the hug over', () => actOf(a, a) === '', 4000);
  await a.leave();
});

test('a picnic: laid in one go and sat at; others take the free seats; the last up packs it away', async () => {
  const { rooms } = await players('seed=picnic', [
    [60, 60],
    [61, 60],
    [61, 61],
  ]);
  const [a, b, c] = rooms;
  a.send(MSG_PICNIC, { x: 60.3, z: 60, yaw: 0.5 });
  await until('the picnic', () => b.state.picnics?.size === 1);
  const [id] = [...b.state.picnics.keys()];
  const picnic = b.state.picnics.get(id);
  assert.equal(picnic.by, 'P0');
  assert.ok(Math.abs(picnic.x - 60.3) < 1e-4);
  await until('its layer sat at it', () => actOf(b, a) === `sit,${id},0`);
  // Not another right on top of it.
  b.send(MSG_PICNIC, { x: 60.6, z: 60, yaw: 0 });
  await sleep(150);
  assert.equal(b.state.picnics.size, 1);
  // Seats: taken ones stay theirs.
  b.send(MSG_SIT, { picnic: id, seat: 0 });
  b.send(MSG_SIT, { picnic: id, seat: 1 });
  await until('the second sat', () => actOf(a, b) === `sit,${id},1`);
  c.send(MSG_SIT, { picnic: id, seat: 1 });
  c.send(MSG_SIT, { picnic: id, seat: 9 });
  await sleep(150);
  assert.equal(actOf(a, c), '');
  c.send(MSG_SIT, { picnic: id, seat: 3 });
  await until('the third sat', () => actOf(a, c) === `sit,${id},3`);
  // Getting up: by saying so, or walking off.
  c.send(MSG_STAND, {});
  move(b, 70, 60, { anim: 2 });
  await until('two up', () => actOf(a, b) === '' && actOf(a, c) === '');
  assert.equal(a.state.picnics.size, 1, "still out: someone's sat at it");
  a.send(MSG_STAND, {});
  await until('packed away', () => b.state.picnics.size === 0);
  // Leaving while sat at one packs it away too.
  b.send(MSG_PICNIC, { x: 70, z: 60.2, yaw: 0 });
  await until('another picnic', () => a.state.picnics.size === 1);
  await b.leave();
  await until('packed away when they left', () => a.state.picnics.size === 0);
  await a.leave();
  await c.leave();
});
