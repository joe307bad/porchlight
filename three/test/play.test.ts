// Playing (src/play/): the body keeps to the game's speeds and doesn't go through buildings, the county's ground is
// split into rooms as the server splits it, and the train's doors open only while it stands at a station.

import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { CountyMap, RailMap, Town } from '../src/api.ts';
import { Body } from '../src/play/body.ts';
import { Rooms } from '../src/play/rooms.ts';
import { HALF_WIDTH, LEFT, MID_U, MID_V, RIGHT, TRACK, Trains } from '../src/play/train.ts';

const town = (key: string, x0: number, y0: number, buildings: number[][] = []): Town =>
  ({ key, name: key, x0, y0, width: 100, height: 100, private: false, roads: [], zoning: null, buildings }) as unknown as Town;

// Two towns side by side with a highway between them; a building in the first, from (40, 40) to (60, 60).
const map = {
  towns: [town('a', 0, 0, [[0, 40, 40, 60, 60]]), town('b', 220, 0)],
  spaces: [{ kind: 'junction', x0: 100, y0: -300, width: 48, height: 48 }],
  highways: [[100, 50, 220, 50]],
} as unknown as CountyMap;

const still = { x: 0, y: 0, sprint: false, jump: false };
const run = (b: Body, seconds: number, input = still, camYaw = 0) => {
  for (let t = 0; t < seconds; t += 1 / 60) b.step(1 / 60, input, camYaw);
};

test('on foot: runs at 3.4 tiles a second, sprints at 1.8 times that, and slides along a wall rather than through it', () => {
  const b = new Body(map);
  b.place(10, 10);
  run(b, 1, { ...still, y: 1 });
  assert.ok(Math.abs(b.pace - 3.4) < 0.01, `ran at ${b.pace}`);
  assert.ok(b.y > 12.5 && Math.abs(b.x - 10) < 1e-6, 'forward is the way the camera looks (+y at yaw 0)');
  run(b, 1, { ...still, y: 1, sprint: true });
  assert.ok(Math.abs(b.pace - 3.4 * 1.8) < 0.01, `sprinted at ${b.pace}`);
  // Up against the building's west wall, pushing south and a little east: along the wall, never into it.
  b.place(38, 45);
  run(b, 2, { ...still, x: 1, y: 0.3 }, Math.PI / 2); // looking east: forward is east, right is south
  assert.ok(b.x < 40, `kept out of the building (x ${b.x})`);
  assert.ok(b.y > 45.5, `slid along it (y ${b.y})`);
});

test('a jump goes up about 0.2 tiles and comes down', () => {
  const b = new Body(map);
  b.place(10, 10);
  let top = 0;
  b.step(1 / 60, { ...still, jump: true }, 0);
  for (let i = 0; i < 120; i++) {
    b.step(1 / 60, { ...still, jump: i < 15 }, 0);
    top = Math.max(top, b.lift);
  }
  assert.ok(top > 0.1 && top < 0.3, `rose ${top}`);
  assert.equal(b.lift, 0);
});

test('at the wheel: tops out at 5.2, boosts to 3.4 times that, stops dead at a wall, and gets out beside the car', () => {
  const b = new Body(map);
  b.drive(10, 80, 0, 0);
  run(b, 4, { ...still, y: 1 });
  assert.ok(Math.abs(b.speed - 5.2) < 0.01, `top speed ${b.speed}`);
  b.drive(10, 90, 0, 0);
  run(b, 6, { ...still, y: 1, sprint: true });
  assert.ok(b.speed > 17 || b.x > 95, `boosted to ${b.speed}`);
  b.drive(30, 50, 0, 0);
  run(b, 6, { ...still, y: 1 });
  assert.ok(b.x < 40 - 0.5, `stopped short of the building (x ${b.x})`);
  assert.equal(b.speed, 0);
  b.getOut();
  assert.equal(b.mode, 'foot');
  assert.ok(b.standable(b.x, b.y));
});

test("rooms: a town is its own; a highway goes to its nearer end; the junction is the account's north room", () => {
  const rooms = new Rooms(map, 'acct');
  assert.equal(rooms.at(50, 10).key, 'a');
  assert.equal(rooms.at(130, 55).key, 'a', 'nearer the west end');
  assert.equal(rooms.at(190, 45).key, 'b', 'nearer the east end');
  assert.equal(rooms.at(120, -280).key, 'north:acct');
  const b = rooms.at(250, 10);
  assert.deepEqual([b.ox, b.oy, b.width], [220, 0, 100], "measured from its town's corner");
});

test('the train: doors open only while it stands at a station, and the ride is told as the server reads it', () => {
  // A straight line 200 tiles long along +x; the train stands at 100 for 20 s of its 60 s lap. The station's box runs
  // from its town's edge (x 60) out past the platform, from the forecourt (y -15) to past the far track (y 4.75).
  const s = Array.from({ length: 60 }, (_, k) => (k < 20 ? 100 : 100 + ((k - 20) / 40) * 200) % 200);
  const rail = {
    length: 200,
    points: [0, 0, 200, 0],
    at: [0, 200],
    stations: [{ name: 'Mid', town: 'a', at: [100, 0], box: [60, -15, 62, 20] }],
    trains: [{ name: 'Only', dir: 1, lap: 60, s }],
  } as unknown as RailMap;
  const trains = new Trains(rail);
  assert.equal(trains.doorsOpen(0, 10_000), true, 'standing');
  assert.equal(trains.doorsOpen(0, 1_000), false, 'just stopped');
  assert.equal(trains.doorsOpen(0, 18_000), false, 'about to go');
  assert.equal(trains.doorsOpen(0, 30_000), false, 'moving');
  // On its own track, TRACK to the right of the way it goes (y south: +y), its middle the train's middle.
  const mid = trains.pose(0, 10_000, MID_U, MID_V)!;
  assert.ok(Math.abs(mid[0] - 100) < 1e-6 && Math.abs(mid[1] - TRACK) < 1e-6, `on its track (${mid})`);
  // The station: its forecourt the -y side, its town's end the -x one.
  const st = trains.stations[0];
  assert.equal(Trains.by(st, 0, 1)[1] < 0, true, 'forecourt side');
  assert.equal(st.townEnd * st.ax < 0, true, 'town end');
  // From the platform, beside a left door: aboard just inside it. Not from the far side, nor too far off.
  const a = trains.boardable(100 - MID_U + 1.85, 1.4, 10_000);
  assert.ok(a, 'beside the doors');
  assert.ok(a!.v > LEFT && a!.v < LEFT + 0.5, `just inside (${a!.v})`);
  assert.equal(trains.boardable(100, 4.5, 10_000), null, 'the far side');
  assert.equal(trains.boardable(100, -6, 10_000), null, 'too far from it');
  assert.equal(trains.boardable(100 - MID_U + 1.85, 1.4, 30_000), null, 'moving');
  assert.match(Trains.ride(a!), /^train:([0-3]):(\d{1,2}(?:\.\d{1,3})?):(\d(?:\.\d{1,3})?)$/);
  assert.deepEqual(Trains.parse(Trains.ride(a!)), { k: 0, u: a!.u, v: a!.v });
  // Inside: the walls hold you, a shut door too; an open one lets you out onto the step.
  assert.equal(trains.walkable(5, MID_V, 0.1, false), true, 'the aisle');
  assert.equal(trains.walkable(5, RIGHT + 0.2, 0.1, true), false, 'through the far wall');
  assert.equal(trains.walkable(a!.u, LEFT - 0.2, 0.1, false), false, 'a shut door');
  assert.equal(trains.walkable(a!.u, LEFT - 0.2, 0.1, true), true, 'an open one');
  const off = trains.stepOff(0, 10_000, a!.u)!;
  assert.ok(Math.abs(off[1]) < HALF_WIDTH, `stepped off onto the platform (y ${off[1]})`);
});

test("a station's board: each train's next call there, where it goes on to and when, soonest first", () => {
  // A ring 400 long with stations at 100 and 300; one train each way, standing 22 s at each, 78 s between.
  const lap = 200;
  const s = (dir: number) =>
    Array.from({ length: lap }, (_, k) => {
      const leg = Math.floor(k / 100), t = k % 100;
      const from = dir > 0 ? 100 + leg * 200 : 300 - leg * 200;
      return (((from + dir * (t < 22 ? 0 : ((t - 22) / 78) * 200)) % 400) + 400) % 400;
    });
  const rail = {
    length: 400,
    points: [0, 0, 400, 0],
    at: [0, 400],
    stations: [
      { name: 'East', town: 'a', at: [100, 0], box: [60, -15, 62, 20] },
      { name: 'West', town: 'b', at: [300, 0], box: [260, -15, 62, 20] },
    ],
    trains: [
      { name: 'Up', dir: 1, lap, s: s(1) },
      { name: 'Down', dir: -1, lap, s: s(-1) },
    ],
  } as unknown as RailMap;
  const T = new Trains(rail);
  // 10 s in: Up stands at East (doors open), Down at West, both 90 s from the other.
  let east = T.departures(0, 10_000);
  assert.deepEqual(
    east.map((r) => [r.name, r.to, r.when]),
    [
      ['Up', 'to West', 'Boarding'],
      ['Down', 'to West', '1:30'],
    ],
  );
  // 21 s in: Up's doors have shut; it's still there.
  assert.equal(T.departures(0, 21_000)[0].when, 'Departing');
  // 40 s in: both have gone; Down's in at East in 60 s, Up only after its lap round (160 s).
  east = T.departures(0, 40_000);
  assert.deepEqual(
    east.map((r) => [r.name, r.to, r.when]),
    [
      ['Down', 'to West', '1:00'],
      ['Up', 'to West', '2:40'],
    ],
  );
});
