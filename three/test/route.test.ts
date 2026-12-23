// Directions (src/play/route.ts): the way along the streets and highways to a waypoint, read out as the game reads it.

import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { CountyMap, Town } from '../src/api.ts';
import { Roads, compass, formatDistance, progress, turnKind } from '../src/play/route.ts';

const town = (key: string, x0: number, roads: number[][], names: string[]): Town =>
  ({ key, name: key, x0, y0: 0, width: 100, height: 100, private: false, roads, roadNames: names, zoning: null, buildings: [] }) as unknown as Town;

// Town a: Long Road east to its edge, Side Street south off it at x 50 (its end on Long Road's side, not a point of
// it). A highway to town b, whose Market Road runs on from its edge.
const map = {
  towns: [
    town('a', 0, [[0, 2.5, 10, 50, 100, 50], [1, 1.5, 50, 50.4, 50, 90]], ['Long Road', 'Side Street']),
    town('b', 220, [[0, 2.5, 0, 50, 60, 50]], ['Market Road']),
  ],
  spaces: [],
  highways: [[100, 50, 160, 50, 220, 50]],
} as unknown as CountyMap;

test('directions: along the street, a turn onto the next, and arriving on it', () => {
  const R = new Roads(map);
  const w = R.way(12, 51, 50.5, 88)!;
  assert.deepEqual(
    w.steps.map((s) => s.text),
    ['Head east on Long Road', 'Turn right onto Side Street', 'Arrive at your waypoint on Side Street'],
  );
  assert.ok(Math.abs(w.length - (38 + 38 + 1.5)) < 2, `about 78 tiles (${w.length})`);
  assert.ok(Math.abs(w.steps[1].at - 39) < 1.5, `the turn 38 tiles on (${w.steps[1].at})`);
});

test('directions: from town to town along the highway', () => {
  const R = new Roads(map);
  const w = R.way(20, 50, 250, 50)!;
  assert.deepEqual(
    w.steps.map((s) => s.text),
    ['Head east on Long Road', 'Continue onto the highway', 'Continue onto Market Road', 'Arrive at your waypoint on Market Road'],
  );
  // Where you are along it, and how far off.
  const p = progress(w, 160, 52, 0);
  assert.ok(Math.abs(p.along - 140) < 1 && Math.abs(p.off - 2) < 1e-6, JSON.stringify(p));
});

test('directions read as the game reads them', () => {
  assert.equal(compass(0, -1), 'north');
  assert.equal(compass(1, 1), 'south-east');
  assert.equal(turnKind(1, 0, 0, 1), 'right');
  assert.equal(turnKind(1, 0, 0, -1), 'left');
  assert.equal(turnKind(1, 0, 1, 0.3), 'straight');
  assert.equal(formatDistance(2), '');
  assert.equal(formatDistance(19), '75 m');
  assert.equal(formatDistance(120), '480 m');
  assert.equal(formatDistance(300), '1.2 km');
});
