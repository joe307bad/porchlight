// The County Loop as the server reads it (src/rail.ts, from towns/rail/county-loop.json written by `Checks rail`):
// train riders are held to being on the line, and only well-formed rides count as aboard.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { PRIVATE_LINE } from '../src/county.ts';
import { isHomeTrain, isTrainRide, parseTrainRide, railLine } from '../src/rail.ts';

test('the line is there, with a station for every public town and one at the North junction', () => {
  const line = railLine();
  assert.ok(line);
  assert.equal(line.info.stations.length, 5);
  assert.equal(line.info.stations[0].name, 'Porchlight');
  assert.ok(line.info.stations.some((st) => st.name === 'North Junction'));
  assert.ok(line.info.length > 1000);
});

test('the County Loop goes onto the private side only up beside the north road to the junction', () => {
  const line = railLine()!;
  for (const [x, y] of line.info.points) if (y < PRIVATE_LINE) assert.ok(x > 40 && x < 216 && y > -170, `${x},${y}`);
});

test('on the line: its points, its platforms and a track either side; off it: a town, far away', () => {
  const line = railLine()!;
  for (const [x, y] of line.info.points) assert.ok(line.on(x, y));
  for (const st of line.info.stations) {
    assert.ok(line.on(st.at[0], st.at[1]), st.name);
    // A rider stepping off onto the platform's far side is still near enough.
    assert.ok(line.distance(st.at[0], st.at[1]) < 1, st.name);
  }
  // The middle of Porchlight (256×256 at the origin) is nowhere near.
  assert.ok(!line.on(128, 128));
  assert.equal(line.distance(5000, 5000), Infinity);
});

test('a train ride: train, number, and where aboard; anything else is not', () => {
  assert.deepEqual(parseTrainRide('train:0:9.12:1.5'), { train: 0, u: 9.12, v: 1.5 });
  assert.deepEqual(parseTrainRide('train:1:18:0.75'), { train: 1, u: 18, v: 0.75 });
  assert.deepEqual(parseTrainRide('train:3:2:1'), { train: 3, u: 2, v: 1 });
  assert.ok(isHomeTrain(2) && isHomeTrain(3) && !isHomeTrain(0) && !isHomeTrain(1));
  for (const bad of ['', 'abcdefghi', 'train:4:1:1', 'train:0:-1:1', 'train:0:1', 'train:0:100:1', 'train:0:1:1:1', 'train:0:1e3:1']) assert.equal(parseTrainRide(bad), null, bad);
  assert.ok(isTrainRide('train:0:1:1'));
  // A car's driver is named by their session id (never with a colon).
  assert.ok(!isTrainRide('aBc123xyz'));
});
