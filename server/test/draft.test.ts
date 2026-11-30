// The street editor's draft worker (sim/src/Draft.cs) run for real through DraftWorker: a plan, a plan
// against a base with the bullseye (the downtown) moved, an area of blocks regenerated, houses, a skeleton
// it can't read, a plan superseded while it waited, and a worker that stops started again; and the
// simulation (SimPool) growing an edited town from the skeleton sent with it; and a day, saying how it goes.
// Skipped where there's no build of it (as sim.test.ts).

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { findWorker, SimPool } from '../src/sim/pool.ts';
import { DraftWorker } from '../src/sim/draft.ts';

const worker = findWorker({ ...process.env, SIM: undefined });
const skip = worker ? false : 'no build of the simulation worker (sim/)';
const KEY = 'seed=draft-test&width=96&height=96';

test('the draft worker plans a town, what changed when the downtown moves, and an area regenerated', { skip, timeout: 120_000 }, async () => {
  const w = new DraftWorker(worker!);
  w.log = () => {};
  try {
    const plain = (await w.request({ op: 'plan', key: KEY, skeleton: null })) as any;
    assert.equal(plain.ok, true, plain.error);
    const t = plain.town;
    assert.equal(t.width, 96);
    assert.ok(t.roads.length > 0 && t.nodes.length > 0 && t.blocks.length > 0 && t.buildings.length > 0);
    assert.equal(typeof t.water, 'string');
    assert.equal(Buffer.from(t.water, 'base64').length, Math.ceil((96 * 96) / 8));
    assert.ok(t.roads.every((r: any) => Array.isArray(r.pts) && r.pts.length >= 2 && typeof r.name === 'string' && ('design' in r)));
    assert.ok(t.junctions.every((j: any) => typeof j.control === 'string'));
    assert.equal(plain.changes, null);
    assert.ok(Object.keys(t.stats.ms).includes('buildings'));

    const houses = (await w.request({ op: 'houses', key: KEY, skeleton: null })) as any;
    assert.equal(houses.ok, true);
    assert.equal(houses.houses.length, t.stats.houses);

    const moved = (await w.request({ op: 'plan', key: KEY, skeleton: { v: 1, center: [t.center[0] + 8, t.center[1]] }, base: { key: KEY, skeleton: null } })) as any;
    assert.equal(moved.ok, true, moved.error);
    // The bullseye moves the downtown; the town's circle stays where it was.
    assert.deepEqual(moved.town.center, t.center);
    assert.deepEqual(plain.town.downtown, t.center);
    assert.notDeepEqual(moved.town.downtown, t.center);
    // What changed is told as the town's people, before and after: not a list of houses.
    assert.equal(moved.changes.population.length, 2);
    assert.equal(moved.changes.population[0], t.stats.people);
    assert.ok(!('lostHouses' in moved.changes));
    assert.equal(moved.changes.shops[0], t.stats.shops);

    // A few blocks near the middle regenerated, wanting a park: the worker settles on a skeleton (the parks the
    // town kept green kept so), and says whether the area got what it wanted.
    const mid = (poly: number[][]) => [poly.reduce((s, p) => s + p[0], 0) / poly.length, poly.reduce((s, p) => s + p[1], 0) / poly.length];
    const near = t.blocks
      .map((b: any) => ({ poly: b.poly, d: Math.hypot(mid(b.poly)[0] - t.center[0], mid(b.poly)[1] - t.center[1]) }))
      .sort((a: any, b: any) => a.d - b.d)
      .slice(0, 3)
      .map((b: any) => b.poly);
    const want = { roundabout: false, park: true, school: false, shops: false, houses: false };
    const regen = (await w.request({ op: 'plan', key: KEY, skeleton: { v: 1, regions: [{ blocks: near, salt: 42, want }] } })) as any;
    assert.equal(regen.ok, true, regen.error);
    assert.equal(regen.skeleton.regions.length, 1);
    assert.ok(Array.isArray(regen.skeleton.parks), 'the parks kept green are kept in the skeleton');
    assert.equal(regen.regions.length, 1);
    assert.equal(typeof regen.regions[0].ok, 'boolean');
    assert.ok(!regen.problems.some((p: any) => p.level === 'error'), 'no errors left');

    const bad = await w.request({ op: 'plan', key: KEY, skeleton: { junctions: [{ at: [1, 1], control: 'teleport' }] } });
    assert.equal(bad.ok, false);
    assert.match(String(bad.error), /control/);
  } finally {
    w.close();
  }
});

test('the simulation grows an edited town (a key with `rev`) with the skeleton sent beside it in TOWNS', { skip, timeout: 120_000 }, async () => {
  const pool = new SimPool(worker!, 1);
  pool.log = () => {};
  const edited = `${KEY}&rev=1`;
  pool.setTowns([KEY, edited], new Map([[edited, { v: 1, center: [60.5, 40.5] }]]));
  pool.start();
  try {
    const end = Date.now() + 60_000;
    while (!(pool.town(KEY)?.roads && pool.town(edited)?.roads) && Date.now() < end) await new Promise((r) => setTimeout(r, 100));
    assert.ok(pool.town(KEY)?.roads && pool.town(edited)?.roads, 'both towns made');
    // The bullseye moved the downtown, so what the buildings are for moved with it.
    const until = Date.now() + 60_000;
    while (!(pool.town(KEY)?.zoning && pool.town(edited)?.zoning) && Date.now() < until) await new Promise((r) => setTimeout(r, 100));
    assert.notDeepEqual(pool.town(edited)!.zoning, pool.town(KEY)!.zoning, 'the bullseye moved the downtown');
  } finally {
    pool.close();
  }
});

test('a plan still waiting is superseded by the next for the same editor; a worker that stops is started again', { skip, timeout: 120_000 }, async () => {
  const w = new DraftWorker(worker!);
  w.log = () => {};
  try {
    const first = w.request({ op: 'plan', key: KEY, skeleton: null }, 'me');
    const second = w.request({ op: 'plan', key: KEY, skeleton: null }, 'me');
    const third = w.request({ op: 'plan', key: KEY, skeleton: null }, 'me');
    // The first was sent at once; the second waited, and the third took its place.
    assert.equal((await first).ok, true);
    assert.deepEqual(await second, { ok: false, error: 'superseded' });
    assert.equal((await third).ok, true);

    (w as any).proc.kill('SIGKILL');
    while ((w as any).proc) await new Promise((r) => setTimeout(r, 20));
    const after = await w.request({ op: 'houses', key: KEY, skeleton: null });
    assert.equal(after.ok, true, String(after.error));
  } finally {
    w.close();
  }
});

test("a day run for real says how it's going on the way: growing, each half hour lived, counting; then its figures", { skip, timeout: 300_000 }, async () => {
  const w = new DraftWorker(worker!);
  w.log = () => {};
  try {
    const heard: { stage: string; done: number }[] = [];
    const day = (await w.request({ op: 'day', key: KEY, skeleton: null }, undefined, (p) => heard.push(p))) as any;
    assert.equal(day.ok, true, String(day.error));
    assert.ok(day.day.trips > 0, 'trips made');
    assert.equal(heard[0].stage, 'Growing the town');
    assert.ok(heard.some((p) => /^Living the day: 12:00 PM/.test(p.stage)), 'midday lived');
    assert.equal(heard[heard.length - 1].stage, 'Counting the trips and the hold-ups');
    assert.ok(heard.every((p, i) => i === 0 || p.done >= heard[i - 1].done), 'never backwards');
    assert.ok(heard.length >= 50, `a line each half hour (${heard.length})`);
    // The same day again is kept: answered at once, nothing to say on the way.
    const again: unknown[] = [];
    assert.equal(((await w.request({ op: 'day', key: KEY, skeleton: null }, undefined, (p) => again.push(p))) as any).ok, true);
    assert.equal(again.length, 0);
  } finally {
    w.close();
  }
});

test("the draft worker's junctions say their roads and what's asked of them; its buildings their edits (§14)", { skip, timeout: 120_000 }, async () => {
  const w = new DraftWorker(worker!);
  w.log = () => {};
  try {
    const plain = (await w.request({ op: 'plan', key: KEY, skeleton: null })) as any;
    const t = plain.town;
    assert.ok(t.junctions.every((j: any) => Array.isArray(j.legs) && j.legs.length >= 3 && j.legs.every((l: any) => typeof l.heading === 'number' && typeof l.name === 'string')), 'each junction its roads, by heading');
    assert.ok(t.junctions.every((j: any) => j.asked === null), 'nothing asked of them yet');
    assert.ok(t.buildings.every((b: any) => Array.isArray(b.at) && typeof b.everyday === 'boolean'));
    const shop = t.buildings.find((b: any) => b.kind === 'shop' && b.everyday);
    const house = t.buildings.filter((b: any) => b.kind === 'house');
    assert.ok(shop && typeof shop.name === 'string' && shop.name.length > 0, 'a shop has its name');
    const j = t.junctions.find((x: any) => x.form === 'plain');
    const edited = (await w.request({
      op: 'plan',
      key: KEY,
      skeleton: {
        v: 1,
        junctions: [{ at: j.at, control: 'roundabout' }],
        buildings: [
          { at: shop.at, name: "Joe's Place", trade: 'Books', favorite: true },
          { at: house[0].at, removed: true },
          { at: house[1].at, kind: 'workshop' },
        ],
      },
    })) as any;
    assert.equal(edited.ok, true, edited.error);
    const e = edited.town;
    const jj = e.junctions.find((x: any) => Math.hypot(x.at[0] - j.at[0], x.at[1] - j.at[1]) < 1.5);
    assert.equal(jj?.asked?.control, 'roundabout', 'what was asked of the junction, said back');
    const named = e.buildings.find((b: any) => b.name === "Joe's Place");
    assert.ok(named && named.named && named.favorite && named.trade === 'Books', 'the shop named, a favourite, selling books');
    assert.equal(e.buildings.length, t.buildings.length - 1, 'a house taken away');
    assert.ok(e.buildings.some((b: any) => b.kind === 'workshop' && Math.hypot(b.at[0] - house[1].at[0], b.at[1] - house[1].at[1]) < 1), 'a house made a workshop');
  } finally {
    w.close();
  }
});
