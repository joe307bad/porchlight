// The feed as this page reads it (src/protocol.ts, src/world.ts): frames whole however the stream splits them, every
// record read straight into the World's typed arrays, and what's drawn eased between frames, never jumping on a
// near move and never easing a long one.

import assert from 'node:assert/strict';
import { test } from 'node:test';
import { FRAME_POSITIONS, FRAME_ROOMS, FrameReader, KEPT, NO_WORLD, decodePositions, frame, writePositions, type RoomMeta } from '../src/protocol.ts';
import { World } from '../src/world.ts';

const meta: RoomMeta = { id: 7, key: 'seed=x', name: 'Ex', ox: 100, oy: 200, host: 0, players: [{ sid: 'a', id: 'ca', name: 'Ann', look: '' }, { sid: 'b', id: 'cb', name: 'Bo', look: '' }] };
const roomsFrame = () => frame(FRAME_ROOMS, new TextEncoder().encode(JSON.stringify({ rooms: [meta] })));
const player = (x: number, z: number, ride = -1) => ({ x, z, y: 0, yaw: 0, anim: 0, car: 0, ride });
const records = (...r: [number, number, number, number][]) => new Float32Array(r.flat());

function world(...bodies: Uint8Array[]): World {
  const w = new World();
  w.applyRooms([meta]);
  for (const b of bodies) w.applyPositions(decodePositions(b), 1000);
  return w;
}

test('frames come out whole however the stream splits them', () => {
  const body = writePositions(5, [{ id: 7, age: 0, players: [player(1, 2)], cars: records([10, 20, 0, 2]), people: records([1, 1, 0, 0]) }]);
  const stream = new Uint8Array([...roomsFrame(), ...frame(FRAME_POSITIONS, body)]);
  for (const size of [1, 2, 3, 7, 50, stream.length]) {
    const r = new FrameReader();
    const got = [];
    for (let i = 0; i < stream.length; i += size) got.push(...r.push(stream.subarray(i, i + size)));
    assert.deepEqual(got.map((f) => f.type), [FRAME_ROOMS, FRAME_POSITIONS], `in chunks of ${size}`);
  }
  // A frame bigger than the reader's buffer grows it.
  const many = new Float32Array(30_000 * 4).map((_, i) => (i % 4 === 0 ? (i / 4) % 600 : i % 4 === 1 ? 5 : 0));
  const big = frame(FRAME_POSITIONS, writePositions(5, [{ id: 7, age: 0, players: [], cars: many }]));
  const r = new FrameReader();
  const got = [...r.push(big.subarray(0, 1000)), ...r.push(big.subarray(1000))];
  assert.equal(got.length, 1);
  assert.equal(decodePositions(got[0].body).rooms[0].cars, 30_000);
});

test('records land on the county map, to the hundredth of a tile; hidden ones are not drawn; riders tie to drivers', () => {
  const w = world(writePositions(5, [{ id: 7, age: 0, players: [player(1, 2), player(1.5, 2, 0)], cars: records([5.25, 6.5, Math.PI / 2, 2], [NaN, 0, 0, 0]), people: records([3, 4, 0, 1]) }]));
  const room = w.order[0];
  assert.equal(room.cars.n, 2);
  assert.ok(Math.abs(room.cars.tx[0] - 105.25) < 0.01 && Math.abs(room.cars.ty[0] - 206.5) < 0.01);
  assert.ok(Math.abs(room.cars.th[0] - Math.PI / 2) < 1e-3);
  assert.ok(Math.abs(room.cars.ts[0] - 2) < 0.03);
  assert.equal(room.cars.shown[1], 0, 'x = y = 0xFFFF: hidden');
  assert.equal(room.people.tx[0], 103);
  const [ann, bo] = w.players();
  assert.equal(bo.ride, ann);
  assert.equal(ann.tx, 101);
  assert.equal(ann.ty, 202);
});

test('a kept room keeps its traffic; a room with no world clears it', () => {
  const w = world(writePositions(5, [{ id: 7, age: 0, players: [], cars: records([5, 6, 0, 2]) }]));
  w.applyPositions(decodePositions(writePositions(6, [{ id: 7, age: KEPT, players: [] }])), 1100);
  assert.equal(w.order[0].cars.shown[0], 1);
  w.applyPositions(decodePositions(writePositions(7, [{ id: 7, age: NO_WORLD, players: [] }])), 1200);
  assert.equal(w.order[0].cars.shown[0], 0);
});

test('drawn positions ease toward the feed, carry on at speed between frames, and stop when the feed goes stale', () => {
  const w = world(writePositions(5, [{ id: 7, age: 0, players: [], cars: records([5, 6, 0, 2]) }]));
  const cars = w.order[0].cars;
  w.step(1000);
  w.step(1016);
  assert.equal(cars.x[0], cars.tx[0], 'a new car is placed, not eased in from nowhere');
  const x0 = cars.x[0];
  for (let t = 1032; t <= 1500; t += 16) w.step(t);
  assert.ok(cars.x[0] > x0 + 0.6, `carried on east at 2 tiles a second, less the easing's lag (${cars.x[0] - x0})`);
  // A near move eases; a far one (more than 3 tiles) jumps.
  w.applyPositions(decodePositions(writePositions(6, [{ id: 7, age: 0, players: [], cars: records([6, 6, 0, 0]) }])), 1500);
  const before = cars.x[0];
  w.step(1516);
  assert.ok(cars.x[0] !== 106 && Math.abs(cars.x[0] - before) < 1, 'eased');
  w.applyPositions(decodePositions(writePositions(7, [{ id: 7, age: 0, players: [], cars: records([50, 6, 0, 0]) }])), 1520);
  w.step(1536);
  assert.equal(cars.x[0], 150, 'jumped');
  // Stale: nothing heard for 2.5 s, so nothing carries on.
  w.applyPositions(decodePositions(writePositions(8, [{ id: 7, age: 0, players: [], cars: records([50, 6, 0, 3]) }])), 2000);
  for (let t = 2000; t <= 5000; t += 16) w.step(t);
  const stale = cars.x[0];
  for (let t = 5016; t <= 6000; t += 16) w.step(t);
  assert.ok(Math.abs(cars.x[0] - stale) < 0.05, 'only settling the last of the easing');
});
