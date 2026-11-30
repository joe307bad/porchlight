// The edit screen's skeleton (docs/street-editor-api.md, "The skeleton"): the downtown bullseye, and the
// regions an editor has asked to be made again (the blocks they picked, a salt, and what they'd like there).
// Also picking blocks (a block's middle, toggling, a box, finding the new blocks inside an old area once a
// plan's come back), and rebasing a draft. Roads drawn (`streets`), existing ones edited (a street redrawn between
// its ends and the old one `removed`; a main road's stretch laid again in `mains`), junctions and buildings.
// Pure: no DOM, so the tests run it as it is.

import type { BuildingOverride, Control, JunctionOverride, PlanAnswer, Pt, Region, RoadOverride, Skeleton, SkeletonRoad, TownBlock, TownJunction, Want } from './types.ts';

/** How near a saved end has to be to a road's end to be it (tiles). */
export const MATCH = 1;
/** How far from the town's centre the downtown may go, as a share of the town's radius. */
export const DOWNTOWN_REACH = 0.7;

// --- Geometry --------------------------------------------------------------------------------------

export const dist = (a: Pt, b: Pt): number => Math.hypot(a[0] - b[0], a[1] - b[1]);

export function polyLength(pts: Pt[]): number {
  let s = 0;
  for (let i = 1; i < pts.length; i++) s += dist(pts[i - 1], pts[i]);
  return s;
}

export interface OnLine {
  point: Pt;
  /** The segment it's on, and how far along that segment (0..1). */
  seg: number;
  t: number;
  /** How far from the line, and how far along it from its start. */
  d: number;
  s: number;
}

export function closestOn(p: Pt, pts: Pt[]): OnLine {
  let best: OnLine = { point: pts[0], seg: 0, t: 0, d: dist(p, pts[0]), s: 0 };
  let along = 0;
  for (let i = 0; i + 1 < pts.length; i++) {
    const [a, b] = [pts[i], pts[i + 1]];
    const dx = b[0] - a[0], dy = b[1] - a[1];
    const len2 = dx * dx + dy * dy;
    const t = len2 < 1e-12 ? 0 : Math.max(0, Math.min(1, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / len2));
    const q: Pt = [a[0] + dx * t, a[1] + dy * t];
    const d = dist(p, q);
    if (d < best.d) best = { point: q, seg: i, t, d, s: along + Math.sqrt(len2) * t };
    along += Math.sqrt(len2);
  }
  return best;
}

const round = (p: Pt): Pt => [Math.round(p[0] * 100) / 100, Math.round(p[1] * 100) / 100];

export function sameEnds(a: Pt, b: Pt, x: Pt, y: Pt, tol = MATCH): boolean {
  return (dist(a, x) <= tol && dist(b, y) <= tol) || (dist(a, y) <= tol && dist(b, x) <= tol);
}

/** Whether a point's inside a polygon (its edges crossed an odd number of times going right). */
export function inPoly(p: Pt, poly: Pt[]): boolean {
  let inside = false;
  for (let i = 0, k = poly.length - 1; i < poly.length; k = i++) {
    const [a, b] = [poly[i], poly[k]];
    if (a[1] > p[1] !== b[1] > p[1] && p[0] < ((b[0] - a[0]) * (p[1] - a[1])) / (b[1] - a[1]) + a[0]) inside = !inside;
  }
  return inside;
}

/**
 * A block's middle: its centroid, or, for a block bent round so far that the centroid's outside it, the middle
 * of the widest stretch of it level with the centroid. What a box and a re-selection go by.
 */
export function middle(poly: Pt[]): Pt {
  let a = 0, x = 0, y = 0;
  for (let i = 0, k = poly.length - 1; i < poly.length; k = i++) {
    const c = poly[k][0] * poly[i][1] - poly[i][0] * poly[k][1];
    a += c;
    x += (poly[k][0] + poly[i][0]) * c;
    y += (poly[k][1] + poly[i][1]) * c;
  }
  let m: Pt;
  if (Math.abs(a) < 1e-9) {
    const n = poly.length || 1;
    m = [poly.reduce((s, p) => s + p[0], 0) / n, poly.reduce((s, p) => s + p[1], 0) / n];
  } else m = [x / (3 * a), y / (3 * a)];
  if (poly.length < 3 || inPoly(m, poly)) return m;
  const xs: number[] = [];
  for (let i = 0, k = poly.length - 1; i < poly.length; k = i++) {
    const [p, q] = [poly[i], poly[k]];
    if (p[1] > m[1] !== q[1] > m[1]) xs.push(p[0] + ((m[1] - p[1]) * (q[0] - p[0])) / (q[1] - p[1]));
  }
  xs.sort((u, v) => u - v);
  let best: Pt = m, wide = -1;
  for (let i = 0; i + 1 < xs.length; i += 2)
    if (xs[i + 1] - xs[i] > wide) {
      wide = xs[i + 1] - xs[i];
      best = [(xs[i] + xs[i + 1]) / 2, m[1]];
    }
  return best;
}

// --- Picking blocks --------------------------------------------------------------------------------

const key = (v: unknown): string => JSON.stringify(v);

/** The selection with one block's polygon added, or taken out if it was in it. */
export function toggleBlock(sel: Pt[][], poly: Pt[]): Pt[][] {
  const k = key(poly);
  return sel.some((p) => key(p) === k) ? sel.filter((p) => key(p) !== k) : [...sel, poly];
}

/** Whether a block's polygon is in the selection. */
export function isSelected(sel: Pt[][], poly: Pt[]): boolean {
  const k = key(poly);
  return sel.some((p) => key(p) === k);
}

/** The blocks whose middle is inside the box between two corners (either way round). */
export function blocksInBox(blocks: TownBlock[], a: Pt, b: Pt): Pt[][] {
  const [x0, x1] = [Math.min(a[0], b[0]), Math.max(a[0], b[0])];
  const [y0, y1] = [Math.min(a[1], b[1]), Math.max(a[1], b[1])];
  return blocks
    .map((bl) => bl.poly)
    .filter((poly) => {
      const m = middle(poly);
      return m[0] >= x0 && m[0] <= x1 && m[1] >= y0 && m[1] <= y1;
    });
}

/** The selection with more blocks added (a box's), each once. */
export function addBlocks(sel: Pt[][], polys: Pt[][]): Pt[][] {
  const out = [...sel];
  for (const p of polys) if (!isSelected(out, p)) out.push(p);
  return out;
}

/**
 * The blocks of a new answer whose middle is inside the area the old blocks covered: once a region's been
 * planned its blocks are new ones, so this picks them again (and pressing Regenerate re-rolls the same area).
 */
export function reselect(blocks: TownBlock[], area: Pt[][]): Pt[][] {
  if (!area.length) return [];
  return blocks.map((b) => b.poly).filter((poly) => {
    const m = middle(poly);
    return area.some((a) => inPoly(m, a));
  });
}

// --- Skeleton edits --------------------------------------------------------------------------------

const clonePts = (pts: Pt[]): Pt[] => pts.map((p) => [p[0], p[1]] as Pt);

/** A skeleton tidied and copied: the lists it has, each copied; empty ones left out (they mean the same as none). */
export function normalize(s: Partial<Skeleton> | null | undefined): Skeleton {
  const out: Skeleton = { v: 1 };
  if (!s) return out;
  if (s.center) out.center = [s.center[0], s.center[1]];
  const roads = (l: SkeletonRoad[]) => l.map((r) => ({ ...r, pts: clonePts(r.pts) }));
  if (s.mains) out.mains = roads(s.mains);
  if (s.streets?.length) out.streets = roads(s.streets);
  if (s.removed?.length) out.removed = s.removed.map(([a, b]) => [[a[0], a[1]], [b[0], b[1]]] as [Pt, Pt]);
  if (s.roads?.length) out.roads = s.roads.map((r) => ({ ...r }));
  if (s.junctions?.length) out.junctions = s.junctions.map((j) => ({ ...j, ...(j.slips?.length ? { slips: [...j.slips] } : {}) }));
  if (s.buildings?.length) out.buildings = s.buildings.map((b) => ({ ...b, at: [b.at[0], b.at[1]] as Pt }));
  if (s.regions?.length) out.regions = s.regions.map((r) => ({ blocks: r.blocks.map(clonePts), salt: r.salt, want: { ...NO_WANT, ...r.want } }));
  return out;
}

export const NO_WANT: Want = { roundabout: false, park: false, school: false, shops: false, houses: false };

/** Whether two skeletons say the same thing. */
export function sameSkeleton(a: Skeleton, b: Skeleton): boolean {
  return key(normalize(a)) === key(normalize(b));
}

/** Where the bullseye may be: no further than 0.7 of the town's radius from its centre. */
export function clampDowntown(p: Pt, center: Pt, radius: number, reach = DOWNTOWN_REACH): Pt {
  const max = Math.max(0, radius * reach);
  const d = dist(p, center);
  if (d <= max) return p;
  return [center[0] + ((p[0] - center[0]) / d) * max, center[1] + ((p[1] - center[1]) / d) * max];
}

/** The bullseye moved: the downtown, kept inside its reach of the town's centre when that's known. */
export function moveDowntown(skel: Skeleton, at: Pt, town?: { center: Pt; townRadius: number } | null): Skeleton {
  const p = town ? clampDowntown(at, town.center, town.townRadius) : at;
  return { ...normalize(skel), center: round(p) };
}

/** A salt for a new region: any non-negative whole number. */
export const newSalt = (): number => Math.floor(Math.random() * 0x7fffffff);

/** A region asked for: the selected blocks' polygons as they are, a salt, and what's ticked. Appended after the rest. */
export function addRegion(skel: Skeleton, blocks: Pt[][], want: Want, salt: number = newSalt()): Skeleton {
  const s = normalize(skel);
  if (!blocks.length) return s;
  const region: Region = { blocks: blocks.map(clonePts), salt, want: { ...NO_WANT, ...want } };
  return { ...s, regions: [...(s.regions ?? []), region] };
}

/** Whether a tile is water (the town's bitmap). */
export function decodeWater(town: { width: number; height: number; water: string }): Uint8Array {
  const out = new Uint8Array(town.width * town.height);
  if (!town.water) return out;
  const bin = typeof atob === 'function' ? atob(town.water) : Buffer.from(town.water, 'base64').toString('binary');
  for (let i = 0; i < out.length; i++) {
    const byte = bin.charCodeAt(i >> 3);
    out[i] = (byte >> (i & 7)) & 1;
  }
  return out;
}

// --- Rebasing --------------------------------------------------------------------------------------

type ListField = 'streets' | 'removed' | 'roads' | 'junctions' | 'buildings' | 'regions';

/**
 * A draft whose base revision is behind: its own changes (from `base` to `draft`) laid over the `current`
 * revision's skeleton. Where both changed the same thing, the draft wins and it's listed as a clash. The
 * draft's new regions go after the current revision's, so they're made over it.
 */
export function rebase(base: Skeleton, draft: Skeleton, current: Skeleton): { skeleton: Skeleton; clashes: string[] } {
  const [b, d, c] = [normalize(base), normalize(draft), normalize(current)];
  const out = normalize(c);
  const clashes: string[] = [];
  if (key(d.center) !== key(b.center)) {
    if (key(c.center) !== key(b.center) && key(c.center) !== key(d.center)) clashes.push('downtown (yours kept)');
    if (d.center) out.center = d.center;
    else delete out.center;
  }
  if (key(d.mains) !== key(b.mains)) {
    if (key(c.mains) !== key(b.mains) && key(c.mains) !== key(d.mains)) clashes.push('the main roads (yours kept)');
    if (d.mains) out.mains = d.mains;
    else delete out.mains;
  }
  // Lists: what the draft added, added; what it took away, taken away.
  const merge = <T>(field: ListField, label: (x: T) => string, what: string) => {
    const [bl, dl, cl] = [(b[field] ?? []) as T[], (d[field] ?? []) as T[], (c[field] ?? []) as T[]];
    const was = new Set(bl.map(key));
    const now = new Set(dl.map(key));
    let list = ((out[field] ?? []) as T[]).filter((x) => !(was.has(key(x)) && !now.has(key(x))));
    for (const x of dl) {
      if (was.has(key(x)) || list.some((y) => key(y) === key(x))) continue;
      list.push(x);
    }
    // The same thing set differently by both (regions never clash: a later one's simply made over an earlier).
    if (field !== 'regions')
      for (const x of dl) {
        if (was.has(key(x))) continue;
        const same = cl.find((y) => label(y) === label(x) && key(y) !== key(x) && !was.has(key(y)));
        if (same) {
          clashes.push(`${what} at ${label(x)} (yours kept)`);
          list = list.filter((y) => key(y) !== key(same));
        }
      }
    (out as unknown as Record<string, T[]>)[field] = list;
  };
  const at = (p: Pt) => `${Math.round(p[0])},${Math.round(p[1])}`;
  merge<SkeletonRoad>('streets', (r) => at(r.pts[0]) + '–' + at(r.pts[r.pts.length - 1]), 'the road');
  merge<[Pt, Pt]>('removed', (r) => at(r[0]) + '–' + at(r[1]), 'the road');
  merge<RoadOverride>('roads', (r) => at(r.a) + '–' + at(r.b), 'the road');
  merge<JunctionOverride>('junctions', (j) => at(j.at), 'the junction');
  merge<BuildingOverride>('buildings', (x) => at(x.at), 'the building');
  merge<Region>('regions', () => '', 'the area');
  return { skeleton: normalize(out), clashes };
}

/** How many things a skeleton changes from `base` (the revision it began from), roughly (for the panel's head). */
export function changeCount(s: Skeleton, base: Skeleton = normalize(null)): number {
  const [n, b] = [normalize(s), normalize(base)];
  const diff = (x: unknown[] = [], y: unknown[] = []) => {
    const was = new Set(y.map(key)), now = new Set(x.map(key));
    return x.filter((v) => !was.has(key(v))).length + y.filter((v) => !now.has(key(v))).length;
  };
  return (
    (key(n.center) !== key(b.center) ? 1 : 0) +
    (key(n.mains) !== key(b.mains) ? 1 : 0) +
    diff(n.streets, b.streets) +
    diff(n.removed, b.removed) +
    diff(n.roads, b.roads) +
    diff(n.junctions, b.junctions) +
    diff(n.buildings, b.buildings) +
    diff(n.regions, b.regions)
  );
}

/** Whether Commit's open: the draft says something the revision it's from doesn't, and no plan's on its way. */
export function canCommit(s: Skeleton, base: Skeleton, pending: boolean): boolean {
  return !pending && changeCount(s, base) > 0;
}

/** What the plan said of the latest region (the last in its skeleton), if it said anything. */
export function latestRegionNote(a: PlanAnswer, planned: Skeleton): { ok: boolean; text: string } | null {
  const last = (planned.regions?.length ?? 0) - 1;
  if (last < 0) return null;
  const r = a.regions?.find((x) => x.index === last);
  return r?.text ? { ok: r.ok, text: r.text } : null;
}

/** A warning when the draft houses fewer people than the town does now (no list of houses lost: just the net loss). */
export function populationNote(a: PlanAnswer): { ok: boolean; text: string } | null {
  const p = a.changes?.population;
  if (!p || p[1] >= p[0]) return null;
  return { ok: false, text: `Population down by ${(p[0] - p[1]).toLocaleString()} (${p[0].toLocaleString()} → ${p[1].toLocaleString()})` };
}

/** The one line under the boxes: what the newest area couldn't have, else a fall in population, else the area's note. */
export function noteOf(a: PlanAnswer, planned: Skeleton): { ok: boolean; text: string } | null {
  const region = latestRegionNote(a, planned);
  if (region && !region.ok) return region;
  return populationNote(a) ?? region;
}

// --- Junctions, roads and buildings (docs/street-editor.md §14) -----------------------------------------

/** How near (tiles) a junction edit is to its junction (Skeleton.JunctionAt), and a building edit to its building. */
export const JUNCTION_MATCH = 1.5;
export const BUILDING_MATCH = 1.5;

/**
 * What the town says about a junction (its design's notes there: no room for the roundabout or the slip road asked
 * for, and why), and, if a roundabout was asked for and isn't there and the town gave no reason, that it couldn't
 * be made. `asked` is the draft's control for it; `pending`, a plan on its way (the town's word is not in yet).
 */
export function junctionNotes(j: TownJunction, notes: { at: Pt; text: string }[], asked: Control, pending: boolean): string[] {
  if (pending) return [];
  const here = notes.filter((n) => dist(n.at, j.at) <= 1).map((n) => n.text);
  if (asked === 'roundabout' && j.form !== 'roundabout' && !here.some((t) => /roundabout/i.test(t))) {
    here.unshift('No roundabout here: the town couldn’t fit one at this junction.');
  }
  return [...new Set(here)];
}

/** A junction's controls as the panel offers them. */
export const CONTROLS: { id: Control; label: string }[] = [
  { id: 'auto', label: 'As the town would' },
  { id: 'free', label: 'No control' },
  { id: 'stop', label: 'Stop signs on the minor road' },
  { id: 'allway', label: 'All-way stop' },
  { id: 'signal', label: 'Traffic lights' },
  { id: 'roundabout', label: 'Roundabout' },
];

/** The editor's word on the junction at `at`, if any. */
export function junctionAt(skel: Skeleton, at: Pt): JunctionOverride | null {
  return normalize(skel).junctions?.find((j) => dist(j.at, at) <= JUNCTION_MATCH) ?? null;
}

/** A junction's control or slip roads set (back to `auto` with no slips: the edit's dropped). */
export function setJunction(skel: Skeleton, at: Pt, patch: { control?: Control; slips?: number[] }): Skeleton {
  const s = normalize(skel);
  const was = junctionAt(s, at);
  const next: JunctionOverride = { at: was?.at ?? round(at), control: patch.control ?? was?.control ?? 'auto' };
  const slips = patch.slips ?? was?.slips ?? [];
  if (slips.length) next.slips = slips.map((d) => Math.round(d * 10) / 10);
  const rest = (s.junctions ?? []).filter((j) => dist(j.at, at) > JUNCTION_MATCH);
  const list = next.control === 'auto' && !next.slips ? rest : [...rest, next];
  const out: Skeleton = { ...s, junctions: list };
  if (!list.length) delete out.junctions;
  return out;
}

/**
 * A junction's corners, a slip road's each: from a road out of it round to the next road on the right (as the
 * town's design stage pairs them: Gen/Design.cs RightLeg), with a word for where it is ("north-east").
 */
export function cornersOf(legs: { road: number; heading: number; name: string }[]): { heading: number; from: string; to: string; where: string }[] {
  const out: { heading: number; from: string; to: string; where: string }[] = [];
  const dir = (deg: number): Pt => [Math.cos((deg * Math.PI) / 180), Math.sin((deg * Math.PI) / 180)];
  for (const a of legs) {
    const ad = dir(a.heading);
    const arriving: Pt = [-ad[0], -ad[1]];
    let best: (typeof legs)[number] | null = null,
      bestAngle = 0;
    for (const b of legs) {
      if (b === a) continue;
      const bd = dir(b.heading);
      const angle = Math.atan2(arriving[0] * bd[1] - arriving[1] * bd[0], arriving[0] * bd[0] + arriving[1] * bd[1]);
      if (angle > 0.5 && (!best || angle > bestAngle)) {
        best = b;
        bestAngle = angle;
      }
    }
    if (!best) continue;
    const bd = dir(best.heading);
    out.push({ heading: a.heading, from: a.name || 'the road', to: best.name || 'the road', where: compass([ad[0] + bd[0], ad[1] + bd[1]]) });
  }
  return out;
}

/** A direction on the map (x east, y south) in words. */
export function compass(d: Pt): string {
  const names = ['east', 'south-east', 'south', 'south-west', 'west', 'north-west', 'north', 'north-east'];
  const a = Math.atan2(d[1], d[0]);
  return names[((Math.round(a / (Math.PI / 4)) % 8) + 8) % 8];
}

/** Whether two headings (degrees) are the same corner's (within the design stage's SLIP_MATCH). */
export const sameHeading = (a: number, b: number): boolean => Math.abs(((((a - b) % 360) + 540) % 360) - 180) < (0.6 * 180) / Math.PI;

/** A slip road at a corner asked for, or not. */
export function toggleSlip(skel: Skeleton, at: Pt, heading: number): Skeleton {
  const slips = junctionAt(skel, at)?.slips ?? [];
  const has = slips.some((h) => sameHeading(h, heading));
  return setJunction(skel, at, { slips: has ? slips.filter((h) => !sameHeading(h, heading)) : [...slips, heading] });
}

/** A road from one junction to another, curved through `handle` (null: straight), as points a tile or so apart. */
export function roadCurve(a: Pt, b: Pt, handle: Pt | null): Pt[] {
  if (!handle) return [round(a), round(b)];
  // A quadratic through the handle at its middle: its control point twice as far out.
  const c: Pt = [2 * handle[0] - (a[0] + b[0]) / 2, 2 * handle[1] - (a[1] + b[1]) / 2];
  const n = Math.max(4, Math.min(24, Math.round((dist(a, handle) + dist(handle, b)) / 2)));
  const out: Pt[] = [];
  for (let i = 0; i <= n; i++) {
    const t = i / n;
    out.push(round([(1 - t) ** 2 * a[0] + 2 * (1 - t) * t * c[0] + t * t * b[0], (1 - t) ** 2 * a[1] + 2 * (1 - t) * t * c[1] + t * t * b[1]]));
  }
  return out;
}

/** How a road goes from one end to the other through its handle: a curve, a corner there, or a right-angled corner. */
export type RoadShape = 'curve' | 'corner' | 'right';

/** How sharply a corner's rounded off (tiles): enough for the kerbs to meet cleanly, a main road's a little more. */
export const CORNER_RADIUS = { street: 2, main: 3 } as const;

/** The corner of a right-angled road from `a` to `b` nearest `at`: on the circle with a–b as its diameter (Thales). */
export function rightCorner(a: Pt, b: Pt, at: Pt): Pt {
  const m: Pt = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
  const r = dist(a, b) / 2;
  let dx = at[0] - m[0], dy = at[1] - m[1];
  let d = Math.hypot(dx, dy);
  // From the middle itself: square off to the left of a→b.
  if (d < 1e-6) {
    dx = -(b[1] - a[1]);
    dy = b[0] - a[0];
    d = Math.hypot(dx, dy) || 1;
  }
  return [m[0] + (dx / d) * r, m[1] + (dy / d) * r];
}

/**
 * A road from `a` to `b` turning at `corner`: straight to it and on, the corner rounded off `radius` (less where a
 * leg is short), so it's a corner and not a kink in the kerb. Almost straight through, it's just the two legs.
 */
export function cornerRoad(a: Pt, b: Pt, corner: Pt, radius: number): Pt[] {
  const la = dist(a, corner), lb = dist(corner, b);
  if (la < 0.5 || lb < 0.5) return [round(a), round(b)];
  const ua: Pt = [(a[0] - corner[0]) / la, (a[1] - corner[1]) / la];
  const ub: Pt = [(b[0] - corner[0]) / lb, (b[1] - corner[1]) / lb];
  const angle = Math.acos(Math.max(-1, Math.min(1, ua[0] * ub[0] + ua[1] * ub[1])));
  if (angle > Math.PI - 0.05) return [round(a), round(corner), round(b)];
  const half = angle / 2;
  // Where the rounding leaves each leg: no more than 0.4 of the shorter leg back from the corner.
  const t = Math.min(radius / Math.tan(half), 0.4 * Math.min(la, lb));
  const r = t * Math.tan(half);
  const p1: Pt = [corner[0] + ua[0] * t, corner[1] + ua[1] * t];
  const p2: Pt = [corner[0] + ub[0] * t, corner[1] + ub[1] * t];
  const bis = [ua[0] + ub[0], ua[1] + ub[1]];
  const bl = Math.hypot(bis[0], bis[1]) || 1;
  const off = r / Math.sin(half);
  const c: Pt = [corner[0] + (bis[0] / bl) * off, corner[1] + (bis[1] / bl) * off];
  const a1 = Math.atan2(p1[1] - c[1], p1[0] - c[0]);
  let sweep = Math.atan2(p2[1] - c[1], p2[0] - c[0]) - a1;
  while (sweep > Math.PI) sweep -= 2 * Math.PI;
  while (sweep < -Math.PI) sweep += 2 * Math.PI;
  const n = Math.max(2, Math.ceil(Math.abs(sweep) / 0.3));
  const out: Pt[] = [round(a)];
  for (let i = 0; i <= n; i++) {
    const th = a1 + (sweep * i) / n;
    out.push(round([c[0] + Math.cos(th) * r, c[1] + Math.sin(th) * r]));
  }
  out.push(round(b));
  return out;
}

/** A road from `a` to `b` through `handle` (null: straight), in the shape asked for. */
export function roadShape(a: Pt, b: Pt, handle: Pt | null, shape: RoadShape = 'curve', kind: SkeletonRoad['kind'] = 'street'): Pt[] {
  if (!handle) return [round(a), round(b)];
  if (shape === 'curve') return roadCurve(a, b, handle);
  const corner = shape === 'right' ? rightCorner(a, b, handle) : handle;
  return cornerRoad(a, b, corner, kind === 'main' ? CORNER_RADIUS.main : CORNER_RADIUS.street);
}

/** The point `d` along a polyline. */
export function pointAlong(pts: Pt[], d: number): Pt {
  for (let i = 1; i < pts.length; i++) {
    const l = dist(pts[i - 1], pts[i]);
    if (d <= l || i === pts.length - 1) {
      const t = l > 1e-9 ? Math.max(0, Math.min(1, d / l)) : 0;
      return [pts[i - 1][0] + (pts[i][0] - pts[i - 1][0]) * t, pts[i - 1][1] + (pts[i][1] - pts[i - 1][1]) * t];
    }
    d -= l;
  }
  return pts[0];
}

/** Whether every point of `piece` (and its middle) is on `line`, within `tol` tiles. */
function liesOn(piece: Pt[], line: Pt[], tol = 0.5): boolean {
  if (line.length < 2) return false;
  const mid = pointAlong(piece, polyLength(piece) / 2);
  return [piece[0], mid, piece[piece.length - 1]].every((p) => closestOn(p, line).d <= tol);
}

/** The drawn street a planned road is (or is a piece of: a drawn street's crossed by others), or null. */
export function drawnStreetOf(skel: Skeleton, pts: Pt[]): number | null {
  const list = skel.streets ?? [];
  for (let i = 0; i < list.length; i++) if (liesOn(pts, list[i].pts)) return i;
  return null;
}

/**
 * An existing road being edited (picked with the road tool): what it is, where its ends are, and once it's been
 * changed which of the skeleton's roads holds it now (a drawn street, or one of the main roads).
 */
export interface RoadEdit {
  kind: SkeletonRoad['kind'];
  cls?: SkeletonRoad['cls'];
  from: Pt;
  to: Pt;
  /** The road's points as it was picked (drawn as it is until its handle's moved). */
  pts: Pt[];
  /** The drawn street it is in skeleton.streets (it was drawn, or it's been redrawn), or null. */
  street: number | null;
  /** The main road it is in skeleton.mains once the main roads are the editor's, or null. */
  main: number | null;
  /** The town laid it (not an editor): taking it away removes it by its ends. */
  generated: boolean;
  name?: string;
}

/** A planned road picked to edit: a drawn street is that whole street; anything else is the road between its two junctions. */
export function pickRoad(skel: Skeleton, road: { kind: SkeletonRoad['kind']; cls?: SkeletonRoad['cls']; pts: Pt[]; name?: string }): { edit: RoadEdit; handle: Pt } {
  const s = normalize(skel);
  if (road.kind !== 'main') {
    const i = drawnStreetOf(s, road.pts);
    if (i !== null) {
      const d = s.streets![i];
      return { edit: { kind: d.kind, cls: d.cls, from: d.pts[0], to: d.pts[d.pts.length - 1], pts: d.pts, street: i, main: null, generated: false, name: road.name }, handle: pointAlong(d.pts, polyLength(d.pts) / 2) };
    }
  }
  const pts = road.pts;
  return { edit: { kind: road.kind, cls: road.cls, from: pts[0], to: pts[pts.length - 1], pts, street: null, main: null, generated: road.kind !== 'main', name: road.name }, handle: pointAlong(pts, polyLength(pts) / 2) };
}

/**
 * An existing road laid again as `pts`. A drawn street's points change. A generated street or path is taken away by
 * its ends and drawn again between them (the planner keeps a drawn one there). A main road: the main roads become the
 * editor's (all of them, as the town has them: `mains`), with this one's stretch laid as `pts`. The edit comes back
 * with where it's held now, for the next change.
 */
export function editRoad(skel: Skeleton, edit: RoadEdit, pts: Pt[], townMains: SkeletonRoad[]): { skel: Skeleton; edit: RoadEdit } {
  const s = normalize(skel);
  const laid = pts.map(round);
  if (edit.kind === 'main') {
    const mains = (s.mains ?? townMains).map((m) => ({ ...m, pts: [...m.pts] }));
    let i = edit.main ?? mains.findIndex((m) => sameEnds(m.pts[0], m.pts[m.pts.length - 1], edit.from, edit.to, 0.5));
    if (i < 0) {
      // A stretch of a longer main road: that road cut where the stretch leaves it, the stretch between laid anew.
      const k = mains.findIndex((m) => liesOn(edit.pts, m.pts, 0.75));
      if (k < 0) return { skel: s, edit };
      const m = mains[k].pts;
      const p = closestOn(edit.from, m), q = closestOn(edit.to, m);
      const [first, last] = p.s <= q.s ? [p, q] : [q, p];
      const before = [...m.slice(0, first.seg + 1), first.point];
      const after = [last.point, ...m.slice(last.seg + 1)];
      const pieces: SkeletonRoad[] = [];
      if (polyLength(before) > 0.5) pieces.push({ ...mains[k], pts: before.map(round) });
      pieces.push({ ...mains[k], pts: laid });
      if (polyLength(after) > 0.5) pieces.push({ ...mains[k], pts: after.map(round) });
      mains.splice(k, 1, ...pieces);
      i = k + (polyLength(before) > 0.5 ? 1 : 0);
    } else mains[i] = { ...mains[i], pts: laid };
    return { skel: { ...s, mains }, edit: { ...edit, main: i } };
  }
  if (edit.street !== null) return { skel: setStreet(s, edit.street, laid), edit };
  const removed = s.removed ?? [];
  const gone = removed.some(([a, b]) => sameEnds(a, b, edit.from, edit.to, 0.5)) ? removed : [...removed, [round(edit.from), round(edit.to)] as [Pt, Pt]];
  const streets = [...(s.streets ?? []), { pts: laid, kind: edit.kind, ...(edit.cls ? { cls: edit.cls } : {}) }];
  return { skel: { ...s, removed: gone, streets }, edit: { ...edit, street: streets.length - 1 } };
}

/** An existing street or path taken away: a drawn one's gone from the skeleton; a generated one's removed by its ends. */
export function removeRoad(skel: Skeleton, edit: RoadEdit): Skeleton {
  let s = normalize(skel);
  if (edit.kind === 'main') return s;
  if (edit.street !== null) s = setStreet(s, edit.street, null);
  // One the town laid mustn't come back (it may be removed already, if it was redrawn).
  if (!edit.generated) return s;
  const removed = s.removed ?? [];
  if (removed.some(([a, b]) => sameEnds(a, b, edit.from, edit.to, 0.5))) return s;
  return { ...s, removed: [...removed, [round(edit.from), round(edit.to)]] };
}

/** The town's main roads as the skeleton holds them (each stretch between junctions), for the first main road edited. */
export function mainsOf(roads: { kind: SkeletonRoad['kind']; cls?: SkeletonRoad['cls']; pts: Pt[] }[]): SkeletonRoad[] {
  return roads.filter((r) => r.kind === 'main' && r.pts.length >= 2).map((r) => ({ pts: r.pts.map(round), kind: 'main' as const, ...(r.cls ? { cls: r.cls } : {}) }));
}

/** A road drawn: kept where it is, and the streets round it planned to meet it. */
export function addStreet(skel: Skeleton, pts: Pt[]): Skeleton {
  const s = normalize(skel);
  if (pts.length < 2) return s;
  return { ...s, streets: [...(s.streets ?? []), { pts: pts.map(round), kind: 'street' }] };
}

/** The drawn road `i` laid again (its handle moved), or taken away (null). */
export function setStreet(skel: Skeleton, i: number, pts: Pt[] | null): Skeleton {
  const s = normalize(skel);
  const list = [...(s.streets ?? [])];
  if (i < 0 || i >= list.length) return s;
  if (pts) list[i] = { ...list[i], pts: pts.map(round) };
  else list.splice(i, 1);
  const out: Skeleton = { ...s, streets: list };
  if (!list.length) delete out.streets;
  return out;
}

/** The editor's word on the building at `at`, if any. */
export function buildingAt(skel: Skeleton, at: Pt): BuildingOverride | null {
  return normalize(skel).buildings?.find((b) => dist(b.at, at) <= BUILDING_MATCH) ?? null;
}

/** A building edited: what's set merged over what was (an edit that says nothing any more is dropped). */
export function setBuilding(skel: Skeleton, at: Pt, patch: Partial<Omit<BuildingOverride, 'at'>>): Skeleton {
  const s = normalize(skel);
  const was = buildingAt(s, at);
  const next: BuildingOverride = { ...(was ?? {}), ...patch, at: was?.at ?? round(at) };
  for (const k of Object.keys(next) as (keyof BuildingOverride)[]) if (next[k] === undefined || next[k] === false || next[k] === '') delete next[k];
  if (typeof next.name === 'string') next.name = next.name.trim().slice(0, 40) || undefined;
  if (next.name === undefined) delete next.name;
  const rest = (s.buildings ?? []).filter((b) => dist(b.at, at) > BUILDING_MATCH);
  const says = next.removed || next.kind || next.trade || next.name || next.favorite;
  const list = says ? [...rest, next] : rest;
  const out: Skeleton = { ...s, buildings: list };
  if (!list.length) delete out.buildings;
  return out;
}
