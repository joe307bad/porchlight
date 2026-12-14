// Town-hopping load: bots that sign in, then drive from town to town every few
// seconds (a room left, the next one joined), as players did in beta #3
// (docs/beta-2026-12-12.md, finding 5). The towns are the ones that come with the
// game, so the simulation runs them and every join is sent its world. Watch the
// server's `slow:` lines and its event-loop max (logged every minute).
//
//   npm run hop -- 4 [seconds] [dwell seconds]  (server/.env.development supplies SESSION_SECRET)
//
// Like bots.ts it seals its own sessions, so it only works against a server whose
// secret you hold: dev, not production.

import { Client, type Room } from '@colyseus/sdk';
import { SESSION_COOKIE } from '../src/app.ts';
import { seal } from '../src/cookies.ts';
import { keySize } from '../src/county.ts';
import { starterTowns } from '../src/multiplayer/persistence.ts';
import { SEND_MS } from '../src/multiplayer/protocol.ts';

const count = Number(process.argv[2] ?? 4);
const seconds = Number(process.argv[3] ?? 120);
const dwell = Number(process.argv[4] ?? 6);
const base = process.env.BOTS_URL ?? `http://localhost:${process.env.PORT ?? 3017}`;
const secret = process.env.SESSION_SECRET;
if (!secret) throw new Error('SESSION_SECRET is not set');

const towns = starterTowns().map((t) => ({ key: t.key, width: keySize(t.key, 'width'), height: keySize(t.key, 'height') }));
const until = Date.now() + seconds * 1000;
const joins: number[] = [];

async function hopper(i: number): Promise<void> {
  const sub = `hop-test-bot-${i}`;
  const t = seal(secret!, { sub, name: `Hopper ${i}`, email: null, idToken: '' }, 3600);
  const h = { cookie: `${SESSION_COOKIE}=${t}`, 'content-type': 'application/json' };
  const list = (await (await fetch(`${base}/mp/characters`, { headers: h })).json()) as { characters: { id: string }[] };
  const id =
    list.characters[0]?.id ??
    ((await (await fetch(`${base}/mp/characters`, { method: 'POST', headers: h, body: JSON.stringify({ name: `Hopper ${i}` }) })).json()) as { id: string }).id;
  const client = new Client(`${base}/mp`);
  client.auth.token = t;
  const tab = `hop-${i}-${Date.now()}`;
  let at = i % towns.length;
  while (Date.now() < until) {
    const town = towns[at];
    const asked = performance.now();
    let room: Room;
    try {
      room = await client.joinOrCreate('city', { town: town.key, width: town.width, height: town.height, character: id, tab, joinAt: Date.now(), follows: 1 });
    } catch (err) {
      console.log(`hopper ${i}: couldn't join ${town.key.slice(0, 24)}: ${(err as Error).message}`);
      await new Promise((r) => setTimeout(r, 1000));
      continue;
    }
    for (const type of ['spawn', 'dots', 'world', 'ping', 'notice', 'correct', 'unlocks', 'delta']) room.onMessage(type, () => {});
    room.onMessage('*', () => {});
    joins.push(performance.now() - asked);
    let x = town.width / 2;
    let z = town.height / 2;
    let heading = Math.random() * Math.PI * 2;
    let seq = 0;
    const timer = setInterval(() => {
      heading += (Math.random() - 0.5) * 0.4;
      x = Math.min(town.width - 2, Math.max(2, x + Math.sin(heading) * 3.4 * (SEND_MS / 1000)));
      z = Math.min(town.height - 2, Math.max(2, z + Math.cos(heading) * 3.4 * (SEND_MS / 1000)));
      seq = (seq + 1) & 0xffff;
      room.send('move', { seq, t: Math.round(performance.now()), epoch: 0, x, y: 0, z, yaw: heading, anim: 1, car: 0, ride: '' });
    }, SEND_MS);
    await new Promise((r) => setTimeout(r, (dwell * (0.5 + Math.random())) * 1000));
    clearInterval(timer);
    await room.leave(true).catch(() => {});
    at = (at + 1 + Math.floor(Math.random() * (towns.length - 1))) % towns.length;
  }
}

console.log(`${count} hoppers → ${base}, ${towns.length} towns, a hop every ~${dwell}s, for ${seconds}s`);
await Promise.all(Array.from({ length: count }, (_, i) => hopper(i)));
joins.sort((a, b) => a - b);
const q = (p: number) => joins[Math.min(joins.length - 1, Math.floor(joins.length * p))]?.toFixed(0);
console.log(`${joins.length} joins: median ${q(0.5)} ms, p90 ${q(0.9)} ms, max ${q(1)} ms`);
process.exit(0);
