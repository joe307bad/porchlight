// The edit screen's skeleton (src/edit/skeleton.ts): picking blocks, regions, the downtown bullseye, Commit's
// rule and rebasing, against the mock's made-up town.

import assert from 'node:assert/strict';
import { test } from 'node:test';
import { mockGrow, mockPlan } from '../src/edit/mock.ts';
import {
  addBlocks,
  addStreet,
  cornersOf,
  junctionNotes,
  roadCurve,
  cornerRoad,
  editRoad,
  mainsOf,
  pickRoad,
  removeRoad,
  rightCorner,
  roadShape,
  setBuilding,
  setJunction,
  setStreet,
  toggleSlip,
  addRegion,
  blocksInBox,
  canCommit,
  changeCount,
  clampDowntown,
  dist,
  inPoly,
  isSelected,
  latestRegionNote,
  noteOf,
  populationNote,
  middle,
  moveDowntown,
  NO_WANT,
  normalize,
  rebase,
  reselect,
  sameSkeleton,
  toggleBlock,
} from '../src/edit/skeleton.ts';
import type { Pt, Skeleton, Town } from '../src/edit/types.ts';

const empty = normalize(null);
const town: Town = mockGrow(empty);
const square: Pt[] = [[0, 0], [10, 0], [10, 10], [0, 10]];

test('a point in a polygon, and a block’s middle', () => {
  assert.ok(inPoly([5, 5], square));
  assert.ok(!inPoly([11, 5], square));
  assert.deepEqual(middle(square), [5, 5]);
  // An L whose centroid falls in its notch: the middle is still inside it.
  const ell: Pt[] = [[0, 0], [10, 0], [10, 2], [2, 2], [2, 10], [0, 10]];
  assert.ok(inPoly(middle(ell), ell));
});

test('clicking a block picks it, clicking it again puts it back', () => {
  const [a, b] = town.blocks;
  let sel = toggleBlock([], a.poly);
  sel = toggleBlock(sel, b.poly);
  assert.equal(sel.length, 2);
  assert.ok(isSelected(sel, a.poly));
  sel = toggleBlock(sel, a.poly.map((p) => [p[0], p[1]] as Pt));
  assert.equal(sel.length, 1, 'the same polygon, though a different array');
  assert.ok(!isSelected(sel, a.poly) && isSelected(sel, b.poly));
});

test('a box picks the blocks whose middle is inside it, added to what’s picked, each once', () => {
  const box = blocksInBox(town.blocks, [80, 80], [50, 50]);
  assert.ok(box.length > 0);
  for (const p of box) {
    const m = middle(p);
    assert.ok(m[0] >= 50 && m[0] <= 80 && m[1] >= 50 && m[1] <= 80);
  }
  const sel = addBlocks([box[0]], box);
  assert.equal(sel.length, box.length);
});

test('a region goes on the end with its blocks, its salt and what’s wanted; nothing picked, nothing added', () => {
  const blocks = town.blocks.slice(0, 2).map((b) => b.poly);
  const s = addRegion(empty, blocks, { ...NO_WANT, park: true }, 42);
  assert.deepEqual(s.regions, [{ blocks, salt: 42, want: { ...NO_WANT, park: true } }]);
  const s2 = addRegion(s, blocks, NO_WANT);
  assert.equal(s2.regions!.length, 2);
  assert.ok(Number.isInteger(s2.regions![1].salt) && s2.regions![1].salt >= 0);
  assert.equal(addRegion(empty, [], NO_WANT).regions, undefined);
  // The UI makes no road edits.
  assert.equal(s2.streets, undefined);
  assert.equal(s2.mains, undefined);
});

test('after a plan, the new blocks inside the region are picked again', () => {
  const picked = blocksInBox(town.blocks, [55, 55], [80, 80]);
  const s = addRegion(empty, picked, NO_WANT, 7);
  const after = mockGrow(s);
  assert.ok(after.blocks.length > town.blocks.length, 'the mock split some of them');
  const again = reselect(after.blocks, picked);
  assert.ok(again.length >= picked.length);
  for (const p of again) assert.ok(picked.some((a) => inPoly(middle(p), a)));
  // A block outside isn't.
  const outside = after.blocks.find((b) => !picked.some((a) => inPoly(middle(b.poly), a)))!;
  assert.ok(!isSelected(again, outside.poly));
  assert.deepEqual(reselect(after.blocks, []), []);
  // Another salt makes it differently.
  const other = mockGrow(addRegion(empty, picked, NO_WANT, 8));
  assert.notDeepEqual(other.blocks.map((b) => b.poly), after.blocks.map((b) => b.poly));
});

test('the mock says how a region came out, and the screen shows the latest one’s word', () => {
  const picked = blocksInBox(town.blocks, [55, 55], [80, 80]);
  const s = addRegion(addRegion(empty, picked, NO_WANT, 1), picked, { ...NO_WANT, roundabout: true, park: true }, 2);
  const { town: t, regions } = mockPlan(s);
  assert.equal(regions.length, 2);
  assert.ok(regions[1].ok, regions[1].text);
  assert.ok(t.junctions.some((j) => j.form === 'roundabout'));
  assert.ok(t.blocks.some((b) => b.park && picked.some((a) => inPoly(middle(b.poly), a))));
  assert.equal(latestRegionNote({ ok: true, regions: [{ index: 0, ok: true }, { index: 1, ok: false, text: 'No room for a roundabout there' }] }, s)?.text, 'No room for a roundabout there');
  assert.equal(latestRegionNote({ ok: true, regions: [{ index: 0, ok: false, text: 'old' }, { index: 1, ok: true }] }, s), null);
  assert.equal(latestRegionNote({ ok: true }, empty), null);
});

test('the bullseye stays within 0.7 of the town’s radius of its centre', () => {
  const c: Pt = [80, 80];
  assert.deepEqual(clampDowntown([90, 80], c, 60), [90, 80]);
  const far = clampDowntown([200, 80], c, 60);
  assert.ok(Math.abs(dist(far, c) - 42) < 1e-9);
  assert.ok(Math.abs(far[1] - 80) < 1e-9);
  const s = moveDowntown(empty, [200, 80.123], town);
  assert.ok(dist(s.center!, town.center) <= 0.7 * town.townRadius + 0.01);
  assert.deepEqual(moveDowntown(empty, [70.123, 90.456]).center, [70.12, 90.46]);
});

test('downtown moves the shops, not the town', () => {
  const s = moveDowntown(empty, [65, 95], town);
  const moved = mockGrow(s);
  assert.deepEqual(moved.center, town.center);
  assert.deepEqual(moved.downtown, [65, 95]);
  const shops = moved.buildings.filter((b) => b.kind === 'shop');
  const mean = shops.reduce((a, b) => [a[0] + b.poly[0][0], a[1] + b.poly[0][1]], [0, 0]).map((v) => v / shops.length) as Pt;
  assert.ok(dist(mean, [65, 95]) < 12, `shops gather near downtown (${mean})`);
});

test('Commit opens with a change and shuts again when undo takes it back, or while a plan’s on its way', () => {
  const base = empty;
  assert.equal(canCommit(base, base, false), false, 'nothing to commit');
  const step1 = addRegion(base, [town.blocks[0].poly], NO_WANT, 3);
  assert.equal(canCommit(step1, base, false), true);
  assert.equal(canCommit(step1, base, true), false, 'a plan in flight');
  const step2 = moveDowntown(step1, [70, 70], town);
  assert.equal(canCommit(step2, base, false), true);
  // Undo pops back to the base: shut again.
  const undo: Skeleton[] = [base, step1];
  const back = undo.pop()!;
  assert.equal(canCommit(back, base, false), true);
  assert.equal(canCommit(undo.pop()!, base, false), false);
  // An older draft's road edits count as changes too.
  assert.equal(canCommit(normalize({ junctions: [{ at: [1, 1], control: 'signal' }] }), base, false), true);
});

test('normalize leaves empty lists out, keeps an older draft’s road edits as they are', () => {
  const old = { v: 1 as const, streets: [{ pts: [[1, 1], [5, 1]] as Pt[], kind: 'street' as const }], removed: [], roads: [], junctions: [{ at: [3, 3] as Pt, control: 'stop' as const }] };
  const n = normalize(old);
  assert.deepEqual(n, { v: 1, streets: old.streets, junctions: old.junctions });
  assert.ok(sameSkeleton(old, n));
  assert.deepEqual(normalize(null), { v: 1 });
});

test('changeCount counts the downtown and each region', () => {
  const s = addRegion(moveDowntown(empty, [70, 70]), [square], NO_WANT, 1);
  assert.equal(changeCount(s), 2);
  assert.equal(changeCount(s, s), 0);
});

test('rebase lays the draft over a newer revision and lists what both changed', () => {
  const base = empty;
  const mine = addRegion(moveDowntown(base, [70, 70]), [square], NO_WANT, 1);
  const theirs = addRegion(moveDowntown(base, [90, 90]), [[[20, 20], [30, 20], [30, 30]]], NO_WANT, 2);
  const r = rebase(base, mine, theirs);
  assert.deepEqual(r.skeleton.center, [70, 70]);
  assert.equal(r.skeleton.regions!.length, 2);
  assert.equal(r.skeleton.regions![1].salt, 1, 'the draft’s region goes after theirs');
  assert.ok(r.clashes.some((c) => c.includes('downtown')));
  // Nothing in common: no clash.
  const r2 = rebase(base, addRegion(base, [square], NO_WANT, 1), moveDowntown(base, [90, 90]));
  assert.equal(r2.clashes.length, 0);
  assert.deepEqual(r2.skeleton.center, [90, 90]);
  // An older draft's junction set differently by both still clashes.
  const j = (control: 'signal' | 'stop') => normalize({ junctions: [{ at: [10, 10], control }] });
  const r3 = rebase(base, j('signal'), j('stop'));
  assert.equal(r3.clashes.length, 1);
  assert.deepEqual(r3.skeleton.junctions, [{ at: [10, 10], control: 'signal' }]);
});

test('a fall in population is one warning line; a region that lacks what it asked for comes first', () => {
  const s = { v: 1, regions: [{ blocks: [], salt: 1, want: { roundabout: true, park: false, school: false, shops: false, houses: false } }] } as any;
  const down = { ok: true, changes: { population: [1200, 1150], shops: [1, 1], roadsAdded: 0, roadsRemoved: 0, roundabouts: [0, 0], signals: [0, 0] } } as any;
  assert.deepEqual(populationNote(down), { ok: false, text: 'Population down by 50 (1,200 → 1,150)' });
  assert.equal(populationNote({ ...down, changes: { ...down.changes, population: [1200, 1300] } }), null);
  assert.equal(noteOf(down, s)?.text, 'Population down by 50 (1,200 → 1,150)');
  assert.equal(noteOf({ ...down, regions: [{ index: 0, ok: false, text: 'No room for a roundabout there' }] }, s)?.text, 'No room for a roundabout there');
});

// --- Junctions, roads and buildings (docs/street-editor.md §14) --------------------------------------------

test('a junction made a roundabout, then back to the town’s choice: the edit dropped', () => {
  const s = setJunction(normalize(null), [10, 10], { control: 'roundabout' });
  assert.deepEqual(s.junctions, [{ at: [10, 10], control: 'roundabout' }]);
  const again = setJunction(s, [10.4, 10.2], { control: 'signal' });
  assert.equal(again.junctions!.length, 1, 'the same junction (within 1.5 tiles), not another');
  assert.equal(again.junctions![0].control, 'signal');
  assert.equal(setJunction(again, [10, 10], { control: 'auto' }).junctions, undefined, 'back to auto with no slips: nothing kept');
});

test("a junction's corners: from each road round to the next on the right, said by where they are", () => {
  // A crossroads: east (0°), south (90°), west (180°), north (-90°); y runs south.
  const legs = [
    { road: 1, heading: 0, name: 'High Street' },
    { road: 2, heading: 90, name: 'Oak Avenue' },
    { road: 3, heading: 180, name: 'High Street' },
    { road: 4, heading: -90, name: '' },
  ];
  const c = cornersOf(legs);
  assert.equal(c.length, 4, 'four corners');
  // Arriving from the east (heading west), a right turn goes north: the north-east corner.
  const east = c.find((x) => x.heading === 0)!;
  assert.equal(east.where, 'north-east');
  assert.equal(east.to, 'the road', "an unnamed road is 'the road'");
  assert.deepEqual(c.map((x) => x.where).sort(), ['north-east', 'north-west', 'south-east', 'south-west']);
  // A T: three corners at most, one with no road to its right.
  assert.equal(cornersOf(legs.slice(0, 3)).length, 2);
});

test('slip roads asked for a corner at a time, and taken back', () => {
  let s = toggleSlip(normalize(null), [5, 5], 0);
  s = toggleSlip(s, [5, 5], 90);
  assert.deepEqual(s.junctions![0].slips, [0, 90]);
  assert.equal(s.junctions![0].control, 'auto', 'the control left as the town would have it');
  s = toggleSlip(s, [5, 5], 2); // the same corner, a heading a little off
  assert.deepEqual(s.junctions![0].slips, [90]);
  assert.equal(toggleSlip(s, [5, 5], 90).junctions, undefined, 'no slips and auto: nothing kept');
});

test('a road drawn between two junctions, bent through its handle, and taken away', () => {
  const straight = roadCurve([0, 0], [20, 0], null);
  assert.deepEqual(straight, [[0, 0], [20, 0]]);
  const bent = roadCurve([0, 0], [20, 0], [10, 6]);
  assert.deepEqual(bent[0], [0, 0]);
  assert.deepEqual(bent[bent.length - 1], [20, 0]);
  const mid = bent[Math.floor(bent.length / 2)];
  assert.ok(Math.abs(mid[0] - 10) < 0.6 && Math.abs(mid[1] - 6) < 0.3, `through the handle at its middle (${mid})`);
  let s = addStreet(normalize(null), straight);
  assert.deepEqual(s.streets, [{ pts: straight, kind: 'street' }]);
  s = setStreet(s, 0, bent);
  assert.equal(s.streets![0].pts.length, bent.length);
  assert.equal(setStreet(s, 0, null).streets, undefined);
  assert.equal(changeCount(addStreet(normalize(null), straight)), 1);
});

test('a building named, made a favourite, given a trade, made a house, taken away; an edit that says nothing is dropped', () => {
  let s = setBuilding(normalize(null), [30, 30], { name: "  Joe's Place  ", favorite: true });
  assert.deepEqual(s.buildings, [{ at: [30, 30], name: "Joe's Place", favorite: true }]);
  s = setBuilding(s, [30.5, 29.8], { trade: 'Books' });
  assert.equal(s.buildings!.length, 1, 'the same building');
  assert.equal(s.buildings![0].trade, 'Books');
  s = setBuilding(s, [30, 30], { favorite: false, name: undefined, trade: undefined });
  assert.equal(s.buildings, undefined, 'nothing left to say: no edit');
  s = setBuilding(normalize(null), [40, 40], { removed: true });
  assert.deepEqual(s.buildings, [{ at: [40, 40], removed: true }]);
  assert.equal(setBuilding(normalize(null), [1, 1], { name: 'x'.repeat(60) }).buildings![0].name!.length, 40, 'a name 40 letters at most');
});

test("rebasing keeps the draft's building edits over a revision that changed others", () => {
  const base = normalize(null);
  const draft = setBuilding(base, [10, 10], { name: 'Mine' });
  const current = setBuilding(base, [50, 50], { removed: true });
  const { skeleton, clashes } = rebase(base, draft, current);
  assert.equal(skeleton.buildings!.length, 2);
  assert.deepEqual(clashes, []);
});

test('a junction says why a roundabout asked for is not there', () => {
  const j = { node: 1, at: [10, 10] as Pt, form: 'plain' as const, radius: 0, control: 'stop' as const, protectedLeft: false, slips: [], entering: 0 };
  const notes = [
    { at: [10.4, 10] as Pt, text: 'No room for a roundabout: a road out of it reaches the next junction in 4.0 tiles, and a ring here needs 6.5' },
    { at: [40, 40] as Pt, text: 'Somewhere else' },
  ];
  // The town's own reason, and only the ones at this junction.
  assert.deepEqual(junctionNotes(j, notes, 'roundabout', false), [notes[0].text]);
  // No reason given: still says it couldn't be made.
  assert.match(junctionNotes(j, [], 'roundabout', false)[0], /No roundabout here/);
  // Nothing while the plan is on its way, nothing when it was made, nothing when none was asked for.
  assert.deepEqual(junctionNotes(j, notes, 'roundabout', true), []);
  assert.deepEqual(junctionNotes({ ...j, form: 'roundabout' }, [], 'roundabout', false), []);
  assert.deepEqual(junctionNotes(j, [], 'signal', false), []);
  // A slip road's reason shows too.
  assert.deepEqual(junctionNotes(j, [{ at: [10, 10], text: 'No room for a slip road at that corner' }], 'auto', false), ['No room for a slip road at that corner']);
});

test('the mock refuses a roundabout where the main roads cross, and says why', () => {
  const t = mockGrow(empty);
  const crossing = t.junctions.find((j) => j.control === 'signal' && j.form === 'plain');
  assert.ok(crossing);
  const planned = mockPlan(setJunction(empty, crossing.at, { control: 'roundabout' })).town;
  const after = planned.junctions.find((j) => j.node === crossing.node)!;
  assert.equal(after.form, 'plain');
  assert.match(junctionNotes(after, planned.notes, 'roundabout', false)[0], /No room for a roundabout/);
});

test('a road shaped: a curve through the handle, a corner at it (rounded), or a square corner', () => {
  const a: [number, number] = [0, 0], b: [number, number] = [20, 0];
  assert.deepEqual(roadShape(a, b, null, 'right'), [[0, 0], [20, 0]], 'no handle: straight, whatever the shape');
  assert.deepEqual(roadShape(a, b, [10, 6], 'curve'), roadCurve(a, b, [10, 6]));
  // A right angle: the corner on the circle over a–b, so the legs meet square.
  const c = rightCorner(a, b, [4, 9]);
  const dot = (c[0] - a[0]) * (c[0] - b[0]) + (c[1] - a[1]) * (c[1] - b[1]);
  assert.ok(Math.abs(dot) < 1e-6, `square at the corner (${c})`);
  assert.ok(c[1] > 0 && c[0] < 10, 'on the side and the end the handle was');
  const fromMiddle = rightCorner(a, b, [10, 0]);
  assert.ok(Math.abs(Math.abs(fromMiddle[1]) - 10) < 1e-6 && Math.abs(fromMiddle[0] - 10) < 1e-6, 'from the middle itself: squared off to one side');
  // A corner: straight down each leg, the corner rounded within a couple of tiles of it.
  const corner = cornerRoad(a, b, [10, 10], 2);
  assert.deepEqual(corner[0], [0, 0]);
  assert.deepEqual(corner[corner.length - 1], [20, 0]);
  const nearest = Math.min(...corner.map((p) => Math.hypot(p[0] - 10, p[1] - 10)));
  assert.ok(nearest > 0.3 && nearest < 2, `the corner rounded, not a point (${nearest.toFixed(2)})`);
  for (const p of corner.slice(1, -1)) assert.ok(Math.abs(p[1] - p[0]) < 2.1 || Math.abs(p[1] - (20 - p[0])) < 2.1 || Math.hypot(p[0] - 10, p[1] - 10) < 3, `on a leg or the rounding (${p})`);
  assert.deepEqual(roadShape(a, b, [10, 0], 'corner'), [[0, 0], [10, 0], [20, 0]], 'a corner in line: no turn at all');
});

test('an existing road changed: a generated street redrawn between its ends, a drawn one moved, a main road laid again', () => {
  const street = { kind: 'street' as const, cls: 'local' as const, pts: [[0, 0], [10, 0], [20, 0]] as [number, number][], name: 'Elm Street' };
  // Generated: picked with its handle at its middle; changing it removes it by its ends and draws it again.
  const picked = pickRoad(normalize(null), street);
  assert.deepEqual(picked.handle, [10, 0]);
  assert.equal(picked.edit.generated, true);
  const bent = roadShape([0, 0], [20, 0], [10, 5], 'curve');
  let out = editRoad(normalize(null), picked.edit, bent, []);
  assert.deepEqual(out.skel.removed, [[[0, 0], [20, 0]]]);
  assert.equal(out.skel.streets!.length, 1);
  assert.equal(out.edit.street, 0, 'held as drawn street 0 now');
  // Changed again: the same drawn street, the removal not doubled.
  const again = editRoad(out.skel, out.edit, roadShape([0, 0], [20, 0], [8, 8], 'right'), []);
  assert.equal(again.skel.streets!.length, 1);
  assert.equal(again.skel.removed!.length, 1);
  assert.notDeepEqual(again.skel.streets![0].pts, out.skel.streets![0].pts);
  // Taken away: gone from the drawn ones, and still removed.
  const gone = removeRoad(again.skel, again.edit);
  assert.equal(gone.streets, undefined);
  assert.deepEqual(gone.removed, [[[0, 0], [20, 0]]]);
  // A piece of a drawn street picked: the whole drawn street, and taking it away removes nothing else.
  const drawn = addStreet(normalize(null), [[0, 0], [40, 0]]);
  const piece = pickRoad(drawn, { kind: 'street', pts: [[10, 0], [20, 0]] });
  assert.equal(piece.edit.street, 0);
  assert.deepEqual([piece.edit.from, piece.edit.to], [[0, 0], [40, 0]]);
  assert.deepEqual(removeRoad(drawn, piece.edit), normalize(null));
  // A main road: the mains become the editor's, this stretch laid again; the others as the town has them.
  const roads = [
    { kind: 'main' as const, cls: 'arterial' as const, pts: [[0, 50], [30, 50]] as [number, number][] },
    { kind: 'main' as const, cls: 'arterial' as const, pts: [[30, 50], [60, 50]] as [number, number][] },
    street,
  ];
  const main = pickRoad(normalize(null), roads[1]).edit;
  assert.equal(main.generated, false);
  out = editRoad(normalize(null), main, roadShape([30, 50], [60, 50], [45, 40], 'corner', 'main'), mainsOf(roads));
  assert.equal(out.skel.mains!.length, 2);
  assert.deepEqual(out.skel.mains![0].pts, [[0, 50], [30, 50]]);
  assert.ok(out.skel.mains![1].pts.length > 3 && out.edit.main === 1);
  assert.deepEqual(removeRoad(out.skel, out.edit), out.skel, "a main road isn’t taken away");
  // A stretch of a longer main road (the mains already the editor's): cut out of it, laid between.
  const long = { ...normalize(null), mains: [{ kind: 'main' as const, pts: [[0, 0], [100, 0]] as [number, number][] }] };
  const stretch = pickRoad(long, { kind: 'main', pts: [[40, 0], [60, 0]] }).edit;
  out = editRoad(long, stretch, [[40, 0], [50, 8], [60, 0]], []);
  assert.deepEqual(out.skel.mains!.map((m) => m.pts), [[[0, 0], [40, 0]], [[40, 0], [50, 8], [60, 0]], [[60, 0], [100, 0]]]);
  assert.equal(out.edit.main, 1);
});
