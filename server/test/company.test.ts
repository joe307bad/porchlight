// A player's company (company.ts): what the room takes from a game's word on who
// it's stopped and who's following it.

import assert from 'node:assert/strict';
import { test } from 'node:test';
import { COMPANY_ABOARD, COMPANY_FOLLOWING, COMPANY_MAX, COMPANY_REACH, COMPANY_STOPPED, encodeCompany, nearby, parseCompany, recordAt, unclaimed } from '../src/multiplayer/company.ts';

const bounds = { width: 128, height: 128 };
const at = { x: 50, z: 50 };

test('a company message is read as the game writes it, and written back the same', () => {
  const list = parseCompany({ c: '12,2,51.25,49.50,3.14;7,1,50.10,50.00,0.00' }, at, bounds);
  assert.deepEqual(list, [
    { record: 12, mode: COMPANY_FOLLOWING, x: 51.25, z: 49.5, heading: 3.14 },
    { record: 7, mode: COMPANY_STOPPED, x: 50.1, z: 50, heading: 0 },
  ]);
  assert.equal(encodeCompany(list!), '12,2,51.25,49.50,3.14;7,1,50.10,50.00,0.00');
  assert.deepEqual(parseCompany({ c: '' }, at, bounds), []);
});

test('anything malformed, out of the town or away from the player is left out; a message that is not one is null', () => {
  assert.equal(parseCompany(null, at, bounds), null);
  assert.equal(parseCompany({ c: 5 }, at, bounds), null);
  assert.equal(parseCompany({ c: 'x'.repeat(300) }, at, bounds), null);
  assert.equal(parseCompany({ c: Array.from({ length: COMPANY_MAX + 1 }, (_, i) => `${i},1,50,50,0`).join(';') }, at, bounds), null);
  const list = parseCompany(
    {
      c: [
        '2,9,50,50,0', // no such mode
        '3,1,50e1,50,0', // not a plain number
        `4,2,${50 + COMPANY_REACH + 1},50,0`, // too far from the player
        '1,1,50,50,0', // fine
      ].join(';'),
    },
    at,
    bounds,
  );
  assert.deepEqual(list?.map((e) => e.record), [1]);
  assert.deepEqual(parseCompany({ c: '1,2,50,50;5,1,50,50,0' }, at, bounds)?.map((e) => e.record), [5], 'too short');
  assert.deepEqual(parseCompany({ c: '5,1,50,50,0;5,2,51,50,0' }, at, bounds)?.length, 1, 'named twice: once');
  assert.deepEqual(parseCompany({ c: '6,1,-1,50,0' }, { x: 0.5, z: 50 }, bounds), [], 'out of the town');
  assert.deepEqual(parseCompany({ c: '70000,1,50,50,0' }, at, bounds), [], 'no such record');
});

test('someone aboard is wherever the player is', () => {
  assert.deepEqual(parseCompany({ c: '9,3,120,120,1' }, at, bounds), [{ record: 9, mode: COMPANY_ABOARD, x: 50, z: 50, heading: 1 }]);
});

test('the first to stop someone keeps them', () => {
  const list = parseCompany({ c: '1,1,50,50,0;2,2,51,50,0' }, at, bounds)!;
  assert.deepEqual(unclaimed(list, new Set([2])).map((e) => e.record), [1]);
});

test("you only newly stop someone you're by, as the town has them; once yours, they go where you go", () => {
  // Two records: one at (50.5, 50), one an empty slot.
  const people = new Uint8Array(14);
  people.set([0x13, 0xba, 0x13, 0x88, 0, 0, 0], 0); // 5050, 5000 hundredths
  people.set([0xff, 0xff, 0xff, 0xff, 0, 0, 0], 7);
  assert.deepEqual(recordAt(people, 0), { x: 50.5, z: 50 });
  assert.equal(recordAt(people, 1), null);
  assert.equal(recordAt(people, 2), null);
  const near = parseCompany({ c: '0,1,51,50,0' }, at, bounds)!;
  const far = parseCompany({ c: '0,2,56,50,0' }, at, bounds)!;
  const empty = parseCompany({ c: '1,1,50,50,0' }, at, bounds)!;
  assert.equal(nearby(near, new Set(), people).length, 1);
  assert.equal(nearby(far, new Set(), people).length, 0, 'a new claim far from where the town has them');
  assert.equal(nearby(far, new Set([0]), people).length, 1, 'already theirs: wherever they lead');
  assert.equal(nearby(empty, new Set(), people).length, 0, 'an empty slot');
  assert.equal(nearby(far, new Set(), null).length, 1, "the town not known: the player's word");
});
