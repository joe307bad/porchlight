// The county map's still parts, looked up (docs: rendering/hit-testing, rendering/drawing-the-map): which town a
// point is in, which building or park, the nearest named street, where each street's name is written, and what the
// zones and kinds are called.

import type { Town } from './api.ts';

export const ZONES = [
  { label: 'Residential', color: '#d9b44a' },
  { label: 'Mixed use', color: '#e8833a' },
  { label: 'Retail', color: '#e2525c' },
  { label: 'Office', color: '#c85fb4' },
  { label: 'Industrial', color: '#8f78e0' },
  { label: 'Civic', color: '#4a9ee0' },
] as const;

export const PARK = { label: 'Park', color: '#3f9a4a', edge: '#7fd28a' } as const;

/** BuildingKind, by index: named where it says more than the zone. */
export const KINDS: (string | null)[] = [null, null, null, 'Church', 'Hall', 'School', 'Supermarket', 'Petrol station', 'Fire station', 'Clinic'];

export function describe(b: number[]): string {
  const zone = ZONES[b[0]]?.label ?? 'Building';
  const kind = b.length > 7 ? KINDS[b[7]] : null;
  const parts: string[] = [kind ? `${kind} (${zone})` : zone];
  if (b[5]) parts.push(`${b[5].toLocaleString()} ${b[5] === 1 ? 'home' : 'homes'}`);
  if (b[6]) parts.push(`${b[6].toLocaleString()} ${b[6] === 1 ? 'job' : 'jobs'}`);
  return parts.join(' · ');
}

export function townAt(towns: Town[], x: number, y: number): { town: Town; x: number; y: number } | null {
  for (const t of towns) if (x >= t.x0 && y >= t.y0 && x < t.x0 + t.width && y < t.y0 + t.height) return { town: t, x: x - t.x0, y: y - t.y0 };
  return null;
}

/**
 * Which of a town's buildings is at (x, y) in its frame, or -1. A grid of each town's buildings is built once, so a
 * hover (up to 20 a second) looks at a handful of boxes, not thousands.
 */
const grids = new WeakMap<Town, { cell: number; cols: number; rows: number; cells: Int32Array[] }>();
const CELL = 8;
export function buildingIndexAt(t: Town, x: number, y: number): number {
  const list = t.buildings;
  if (!list || list.length === 0) return -1;
  let g = grids.get(t);
  if (!g) {
    const cols = Math.max(1, Math.ceil(t.width / CELL)), rows = Math.max(1, Math.ceil(t.height / CELL));
    const buckets: number[][] = Array.from({ length: cols * rows }, () => []);
    list.forEach((b, i) => {
      const c0 = clampI(Math.floor(b[1] / CELL), cols), c1 = clampI(Math.floor((b[3] - 1e-6) / CELL), cols);
      const r0 = clampI(Math.floor(b[2] / CELL), rows), r1 = clampI(Math.floor((b[4] - 1e-6) / CELL), rows);
      for (let r = r0; r <= r1; r++) for (let c = c0; c <= c1; c++) buckets[r * cols + c].push(i);
    });
    g = { cell: CELL, cols, rows, cells: buckets.map((b) => Int32Array.from(b)) };
    grids.set(t, g);
  }
  if (!(x >= 0 && y >= 0)) {
    return -1;
  }
  const c = Math.floor(x / g.cell), r = Math.floor(y / g.cell);
  if (c >= g.cols || r >= g.rows) return -1;
  for (const i of g.cells[r * g.cols + c]) {
    const b = list[i];
    if (x >= b[1] && x < b[3] && y >= b[2] && y < b[4]) return i;
  }
  return -1;
}
const clampI = (v: number, n: number) => Math.max(0, Math.min(n - 1, v));

export type Park = NonNullable<Town['parks']>[number];

export function parkArea(p: Pick<Park, 'rings'>): number {
  let sum = 0;
  for (const r of p.rings)
    for (let i = 0; i + 1 < r.length; i += 2) {
      const j = (i + 2) % r.length;
      sum += r[i] * r[j + 1] - r[j] * r[i + 1];
    }
  return Math.abs(sum) / 2;
}

export function parkAt(t: Pick<Town, 'parks'>, x: number, y: number): Park | null {
  for (const p of t.parks ?? []) {
    let inside = false;
    for (const r of p.rings)
      for (let i = 0, j = r.length - 2; i + 1 < r.length; j = i, i += 2) {
        const xi = r[i], yi = r[i + 1], xj = r[j], yj = r[j + 1];
        if (yi > y !== yj > y && x < ((xj - xi) * (y - yi)) / (yj - yi) + xi) inside = !inside;
      }
    if (inside) return p;
  }
  return null;
}

export interface StreetLabel {
  name: string;
  kind: number;
  x: number;
  y: number;
  /** Turned so it never reads upside down. */
  angle: number;
  length: number;
}

/** One label per named street per town, at its longest straight stretch; main roads first, then the longest. */
export function streetLabels(towns: Town[]): StreetLabel[] {
  const out: StreetLabel[] = [];
  for (const t of towns) {
    if (!t.roads || !t.roadNames) continue;
    const best = new Map<string, StreetLabel>();
    t.roads.forEach((r, i) => {
      const name = t.roadNames?.[i];
      const kind = r[0];
      if (!name || kind > 1) return;
      for (let k = 2; k + 3 < r.length; k += 2) {
        const ax = r[k], ay = r[k + 1], bx = r[k + 2], by = r[k + 3];
        const length = Math.hypot(bx - ax, by - ay);
        const had = best.get(name);
        if (had && had.length >= length) continue;
        let angle = Math.atan2(by - ay, bx - ax);
        if (angle > Math.PI / 2) angle -= Math.PI;
        else if (angle < -Math.PI / 2) angle += Math.PI;
        best.set(name, { name, kind, x: t.x0 + (ax + bx) / 2, y: t.y0 + (ay + by) / 2, angle, length });
      }
    });
    out.push(...best.values());
  }
  return out.sort((a, b) => a.kind - b.kind || b.length - a.length);
}

export function nearestStreet(t: Town, x: number, y: number, within = 6): string | null {
  if (!t.roads || !t.roadNames) return null;
  let best: string | null = null;
  let bestD = within;
  t.roads.forEach((r, i) => {
    const name = t.roadNames?.[i];
    if (!name) return;
    for (let k = 2; k + 3 < r.length; k += 2) {
      const d = toSegment(x, y, r[k], r[k + 1], r[k + 2], r[k + 3]);
      if (d < bestD) {
        bestD = d;
        best = name;
      }
    }
  });
  return best;
}

function toSegment(px: number, py: number, ax: number, ay: number, bx: number, by: number): number {
  const dx = bx - ax, dy = by - ay;
  const len2 = dx * dx + dy * dy;
  const u = len2 > 0 ? Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / len2)) : 0;
  return Math.hypot(px - (ax + u * dx), py - (ay + u * dy));
}

/** "near Elm Street", or "in Lanternport": what the right-click menu says a spot is. */
export function spotLabel(towns: Town[], x: number, y: number): string | null {
  const at = townAt(towns, x, y);
  if (!at) return null;
  const street = nearestStreet(at.town, at.x, at.y);
  return street ? `near ${street}` : `in ${at.town.name}`;
}

/** Each train's middle on its line now (docs: api/county, Rail), and a way to find any other distance along it. */
export function railPointAt(points: number[], at: number[], length: number, s: number): [number, number, number] {
  s = ((s % length) + length) % length;
  let lo = 0, hi = at.length - 1;
  while (hi - lo > 1) {
    const m = (lo + hi) >> 1;
    if (at[m] <= s) lo = m;
    else hi = m;
  }
  const f = at[hi] > at[lo] ? (s - at[lo]) / (at[hi] - at[lo]) : 0;
  const x0 = points[2 * lo], y0 = points[2 * lo + 1], x1 = points[2 * hi], y1 = points[2 * hi + 1];
  return [x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, Math.atan2(y1 - y0, x1 - x0)];
}

/** A train's distance along its line at `nowMs` (its timetable: s[k] at second k of its lap). */
export function trainAt(t: { lap: number; offset?: number; s: number[] }, length: number, nowMs: number): number | null {
  if (!(t.lap > 0) || t.s.length === 0) return null;
  const now = nowMs / 1000;
  const phase = (((now + (t.offset ?? 0)) % t.lap) + t.lap) % t.lap;
  const i = Math.floor(phase) % t.s.length;
  const a = t.s[i], b = t.s[(i + 1) % t.s.length];
  let d = b - a;
  if (d > length / 2) d -= length;
  if (d < -length / 2) d += length;
  return a + d * (phase - Math.floor(phase));
}

/** Distance along a line at each of its points, measured (an older server sends no `at`). */
export function measuredAlong(pts: number[]): number[] {
  const at = [0];
  for (let i = 2; i + 1 < pts.length; i += 2) at.push(at[at.length - 1] + Math.hypot(pts[i] - pts[i - 2], pts[i + 1] - pts[i - 1]));
  return at;
}
