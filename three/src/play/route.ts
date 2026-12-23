// Directions to a waypoint, as the game gives them (Shared/Explore: StreetRoute, Directions): the way along the
// streets and highways, onto the nearest street at the start and off it to the spot at the last, read out as steps
// on named streets the way a map app would ("Head north on Castle Road", "Turn left onto Orchard Lane", "Arrive at
// your waypoint on South Road").
//
// The game finds ways over one town's roads, which know their junctions; the county map gives each town's roads as
// polylines and the highways between them, so here they're joined into one graph across the county: every point a
// node, shared points joined, an end that stops on another road's side joined to it there, and a highway's end with
// nothing at it (they meet at the junction, which has no streets) joined to the nearest other highway's end. Like the
// game's, the way it picks is the one a local would give: main roads count for less than side streets, highways
// less still, and a change of street costs a few tiles, so it goes straight on rather than block by block.
//
// Built once per county map (some 13,000 points: a few ms), and a way is found only when a waypoint is set or you've
// gone well off it, never every frame.

import type { CountyMap } from '../api.ts';

export type StepKind = 'start' | 'straight' | 'slight-left' | 'slight-right' | 'left' | 'right' | 'uturn' | 'arrive';

export interface Step {
  kind: StepKind;
  text: string;
  /** How far along the way it is (tiles). */
  at: number;
}

export interface Way {
  /** From where you were to the spot, flat (x, y, x, y, …), and how far along each point is. */
  points: number[];
  along: number[];
  length: number;
  steps: Step[];
}

/** About how many metres a tile is (Directions.METRES_PER_TILE). */
export const METRES_PER_TILE = 4;
/** What a tile along each counts for: main roads, streets, paths; highways. */
const WEIGHT = [0.75, 1, 1.4];
const HIGHWAY = 0.5;
/** A change of street costs this many tiles (StreetRoute's TURN_COST, roughly: no turn costs in a node search). */
const CHANGE = 8;
/** An end this near another road's side is joined to it; a highway's end with none, to another's this near. */
const JOIN = 1.2, HIGHWAY_JOIN = 80;
const CELL = 8;

interface Edge {
  to: number;
  len: number;
  w: number;
  name: number;
}

export class Roads {
  private readonly xs: number[] = [];
  private readonly ys: number[] = [];
  private readonly adj: Edge[][] = [];
  private readonly names: string[] = [];
  /** Segments (node a, node b, name, weight), by grid cell. */
  private readonly segs: number[] = [];
  private readonly grid = new Map<number, number[]>();
  private readonly keys = new Map<string, number>();
  /** Segments split since (their pieces are in the grid too). */
  private readonly dead = new Set<number>();

  constructor(map: CountyMap) {
    const nameId = new Map<string, number>();
    const nameOf = (n: string) => {
      let i = nameId.get(n);
      if (i === undefined) {
        nameId.set(n, (i = this.names.length));
        this.names.push(n);
      }
      return i;
    };
    const ends: { node: number; highway: boolean }[] = [];
    const line = (pts: number[], ox: number, oy: number, from: number, name: number, w: number, highway: boolean) => {
      let prev = -1;
      for (let i = from; i + 1 < pts.length; i += 2) {
        const n = this.node(ox + pts[i], oy + pts[i + 1]);
        if (prev >= 0 && n !== prev) this.link(prev, n, w, name, true);
        prev = n;
      }
      if (prev < 0) return;
      ends.push({ node: this.node(ox + pts[from], oy + pts[from + 1]), highway }, { node: prev, highway });
    };
    for (const t of map.towns)
      (t.roads ?? []).forEach((r, i) => {
        if (r[0] === 2) return;
        line(r, t.x0, t.y0, 2, nameOf(t.roadNames?.[i] || 'the road'), WEIGHT[r[0]] ?? 1, false);
      });
    const highway = nameOf('the highway');
    for (const h of map.highways) line(h, 0, 0, 0, highway, HIGHWAY, true);
    this.splitCrossings();
    // Ends that stop just short of another road's side, joined there; a highway's lone end, to the nearest other's.
    const lone: number[] = [];
    for (const e of ends) {
      if (this.adj[e.node].length !== 1) continue;
      const x = this.xs[e.node], y = this.ys[e.node];
      const s = this.nearestSeg(x, y, JOIN, e.node);
      if (s) {
        // Split the road it stops on there, so the way can go either way along it from the join.
        const [a, b, id, , px, py] = s;
        const name = this.segs[id * 4 + 2], w = this.segs[id * 4 + 3];
        this.dead.add(id);
        this.adj[a] = this.adj[a].filter((x) => x.to !== b);
        this.adj[b] = this.adj[b].filter((x) => x.to !== a);
        const p = this.node(px, py);
        if (p !== a) this.link(a, p, w, name, true);
        if (p !== b) this.link(p, b, w, name, true);
        // The stub to it is the end's own street's.
        const own = this.adj[e.node][0];
        if (p !== e.node) this.link(e.node, p, own.w, own.name, true);
      } else if (e.highway) lone.push(e.node);
    }
    for (const a of lone) {
      let best = -1, bd = HIGHWAY_JOIN;
      for (const b of lone) {
        if (b === a) continue;
        const d = Math.hypot(this.xs[a] - this.xs[b], this.ys[a] - this.ys[b]);
        if (d < bd) {
          bd = d;
          best = b;
        }
      }
      if (best >= 0 && a < best) this.link(a, best, HIGHWAY, highway, false);
    }
  }

  /** Where two roads cross (or one's end is on the other's side) without sharing a point there: both split there. */
  private splitCrossings(): void {
    const cuts = new Map<number, { t: number; node: number }[]>();
    const cut = (id: number, t: number, node: number) => {
      let l = cuts.get(id);
      if (!l) cuts.set(id, (l = []));
      l.push({ t, node });
    };
    const E = 1e-6;
    for (const [key, ids] of this.grid) {
      for (let i = 0; i < ids.length; i++)
        for (let j = i + 1; j < ids.length; j++) {
          const s1 = ids[i], s2 = ids[j];
          const a = this.segs[s1 * 4], b = this.segs[s1 * 4 + 1], c = this.segs[s2 * 4], d = this.segs[s2 * 4 + 1];
          if (a === c || a === d || b === c || b === d) continue;
          const ax = this.xs[a], ay = this.ys[a], rx = this.xs[b] - ax, ry = this.ys[b] - ay;
          const cx = this.xs[c], cy = this.ys[c], sx = this.xs[d] - cx, sy = this.ys[d] - cy;
          const den = rx * sy - ry * sx;
          if (Math.abs(den) < 1e-9) continue;
          const t = ((cx - ax) * sy - (cy - ay) * sx) / den, u = ((cx - ax) * ry - (cy - ay) * rx) / den;
          if (t < -E || t > 1 + E || u < -E || u > 1 + E) continue;
          const x = ax + rx * t, y = ay + ry * t;
          // Once, in the cell it's in.
          if (Math.floor(x / CELL) * 100003 + Math.floor(y / CELL) !== key) continue;
          const n = this.node(x, y);
          if (n !== a && n !== b) cut(s1, t, n);
          if (n !== c && n !== d) cut(s2, u, n);
        }
    }
    for (const [id, list] of cuts) {
      const a = this.segs[id * 4], b = this.segs[id * 4 + 1], name = this.segs[id * 4 + 2], w = this.segs[id * 4 + 3];
      this.dead.add(id);
      this.adj[a] = this.adj[a].filter((x) => x.to !== b);
      this.adj[b] = this.adj[b].filter((x) => x.to !== a);
      list.sort((p, q) => p.t - q.t);
      let prev = a;
      for (const { node } of list) {
        if (node !== prev) this.link(prev, node, w, name, true);
        prev = node;
      }
      if (prev !== b) this.link(prev, b, w, name, true);
    }
  }

  private node(x: number, y: number): number {
    const k = `${Math.round(x * 4)},${Math.round(y * 4)}`;
    let n = this.keys.get(k);
    if (n === undefined) {
      this.keys.set(k, (n = this.xs.length));
      this.xs.push(x);
      this.ys.push(y);
      this.adj.push([]);
    }
    return n;
  }

  private edge(a: number, b: number, len: number, w: number, name: number) {
    this.adj[a].push({ to: b, len, w, name });
  }

  /** Both ways between a and b; `seg` puts it in the grid, to be found as the nearest street. */
  private link(a: number, b: number, w: number, name: number, seg: boolean) {
    const len = Math.hypot(this.xs[a] - this.xs[b], this.ys[a] - this.ys[b]);
    this.edge(a, b, len, w, name);
    this.edge(b, a, len, w, name);
    if (!seg) return;
    const id = this.segs.length / 4;
    this.segs.push(a, b, name, w);
    const x0 = Math.floor(Math.min(this.xs[a], this.xs[b]) / CELL), x1 = Math.floor(Math.max(this.xs[a], this.xs[b]) / CELL);
    const y0 = Math.floor(Math.min(this.ys[a], this.ys[b]) / CELL), y1 = Math.floor(Math.max(this.ys[a], this.ys[b]) / CELL);
    for (let cx = x0; cx <= x1; cx++)
      for (let cy = y0; cy <= y1; cy++) {
        const k = cx * 100003 + cy;
        let l = this.grid.get(k);
        if (!l) this.grid.set(k, (l = []));
        l.push(id);
      }
  }

  /** The nearest segment within `within` of (x, y) not touching node `not`: [a, b, id, f along it, x, y on it]. */
  private nearestSeg(x: number, y: number, within: number, not = -1): [number, number, number, number, number, number] | null {
    let best: [number, number, number, number, number, number] | null = null;
    let bd = within;
    const r = Math.ceil(within / CELL);
    const cx = Math.floor(x / CELL), cy = Math.floor(y / CELL);
    for (let i = cx - r; i <= cx + r; i++)
      for (let j = cy - r; j <= cy + r; j++)
        for (const id of this.grid.get(i * 100003 + j) ?? []) {
          const a = this.segs[id * 4], b = this.segs[id * 4 + 1];
          if (a === not || b === not || this.dead.has(id)) continue;
          const ax = this.xs[a], ay = this.ys[a], dx = this.xs[b] - ax, dy = this.ys[b] - ay;
          const l2 = dx * dx + dy * dy || 1;
          const f = Math.max(0, Math.min(1, ((x - ax) * dx + (y - ay) * dy) / l2));
          const px = ax + dx * f, py = ay + dy * f;
          const d = Math.hypot(px - x, py - y);
          if (d < bd) {
            bd = d;
            best = [a, b, id, f, px, py];
          }
        }
    return best;
  }

  /** The nearest street to (x, y), looking further out till one's found (or 200 tiles). */
  private snap(x: number, y: number) {
    for (const within of [6, 24, 80, 200]) {
      const s = this.nearestSeg(x, y, within);
      if (s) return s;
    }
    return null;
  }

  /** The way from (fx, fy) to (tx, ty), to be called `dest` at the end ("your waypoint"); null with no streets. */
  way(fx: number, fy: number, tx: number, ty: number, dest = 'your waypoint'): Way | null {
    const A = this.snap(fx, fy), B = this.snap(tx, ty);
    if (!A || !B) return null;
    const N = this.xs.length;
    const START = N, GOAL = N + 1;
    const segName = (s: typeof A) => this.segs[s[2] * 4 + 2];
    const segW = (s: typeof A) => this.segs[s[2] * 4 + 3];
    const cost = new Float64Array(N + 2).fill(Infinity);
    const prev = new Int32Array(N + 2).fill(-1);
    const via = new Int32Array(N + 2).fill(-1);
    const heap: [number, number][] = [];
    const push = (n: number, f: number) => {
      heap.push([f, n]);
      let i = heap.length - 1;
      while (i > 0) {
        const p = (i - 1) >> 1;
        if (heap[p][0] <= heap[i][0]) break;
        [heap[p], heap[i]] = [heap[i], heap[p]];
        i = p;
      }
    };
    const pop = (): number => {
      const top = heap[0][1];
      const last = heap.pop()!;
      if (heap.length) {
        heap[0] = last;
        let i = 0;
        for (;;) {
          const l = i * 2 + 1, r = l + 1;
          let m = i;
          if (l < heap.length && heap[l][0] < heap[m][0]) m = l;
          if (r < heap.length && heap[r][0] < heap[m][0]) m = r;
          if (m === i) break;
          [heap[m], heap[i]] = [heap[i], heap[m]];
          i = m;
        }
      }
      return top;
    };
    const gx = B[4], gy = B[5];
    const h = (n: number) => (n === GOAL ? 0 : Math.hypot((n === START ? A[4] : this.xs[n]) - gx, (n === START ? A[5] : this.ys[n]) - gy) * HIGHWAY);
    const relax = (from: number, to: number, c: number, name: number) => {
      if (c >= cost[to]) return;
      cost[to] = c;
      prev[to] = from;
      via[to] = name;
      push(to, c + h(to));
    };
    cost[START] = 0;
    via[START] = segName(A);
    // From the start, along its street to either end; and straight to the goal if it's on the same stretch.
    const dA = (n: number) => Math.hypot(A[4] - this.xs[n], A[5] - this.ys[n]);
    relax(START, A[0], dA(A[0]) * segW(A), segName(A));
    relax(START, A[1], dA(A[1]) * segW(A), segName(A));
    if (A[2] === B[2]) relax(START, GOAL, Math.hypot(A[4] - gx, A[5] - gy) * segW(A), segName(A));
    const done = new Uint8Array(N + 2);
    while (heap.length) {
      const n = pop();
      if (done[n]) continue;
      done[n] = 1;
      if (n === GOAL) break;
      const c = cost[n], came = via[n];
      for (const e of this.adj[n]) relax(n, e.to, c + e.len * e.w + (e.name !== came ? CHANGE : 0), e.name);
      if (n === B[0] || n === B[1]) relax(n, GOAL, c + Math.hypot(this.xs[n] - gx, this.ys[n] - gy) * segW(B) + (segName(B) !== came ? CHANGE : 0), segName(B));
    }
    if (prev[GOAL] < 0) return null;
    // Back from the goal: the nodes in order, each with the street it was reached along.
    const chain: number[] = [];
    for (let n = GOAL; n >= 0; n = prev[n]) chain.push(n);
    chain.reverse();
    const P = (n: number): [number, number] => (n === START ? [A[4], A[5]] : n === GOAL ? [gx, gy] : [this.xs[n], this.ys[n]]);
    const points: number[] = [fx, fy];
    const along: number[] = [0];
    const add = (x: number, y: number) => {
      const lx = points[points.length - 2], ly = points[points.length - 1];
      const d = Math.hypot(x - lx, y - ly);
      if (d < 1e-6) return;
      points.push(x, y);
      along.push(along[along.length - 1] + d);
    };
    // Stretches: a street each, its start and end headings, and where along it starts.
    const stretches: { name: number; at: number; length: number; sx: number; sy: number; ex: number; ey: number }[] = [];
    for (let i = 0; i < chain.length; i++) {
      const [x, y] = P(chain[i]);
      const before = along[along.length - 1];
      const lx = points[points.length - 2], ly = points[points.length - 1];
      add(x, y);
      const d = along[along.length - 1] - before;
      if (i === 0 || d < 1e-6) continue;
      const name = via[chain[i]];
      const ux = (x - lx) / d, uy = (y - ly) / d;
      const last = stretches[stretches.length - 1];
      if (last && last.name === name) {
        last.length += d;
        // Its end heading over the last tile or so, not one tiny segment's.
        if (d > 0.3 || last.length < 1) {
          last.ex = ux;
          last.ey = uy;
        }
      } else stretches.push({ name, at: before, length: d, sx: ux, sy: uy, ex: ux, ey: uy });
    }
    add(tx, ty);
    const length = along[along.length - 1];
    const steps: Step[] = [];
    const nameOf = (i: number) => this.names[i];
    stretches.forEach((s, i) => {
      if (i === 0) {
        steps.push({ kind: 'start', text: `Head ${compass(s.sx, s.sy)} on ${nameOf(s.name)}`, at: 0 });
        return;
      }
      const p = stretches[i - 1];
      const kind = turnKind(p.ex, p.ey, s.sx, s.sy);
      steps.push({ kind, text: turnText(kind, s.name === p.name, nameOf(s.name)), at: s.at });
    });
    const lastName = stretches.length ? nameOf(stretches[stretches.length - 1].name) : null;
    steps.push({ kind: 'arrive', text: lastName ? `Arrive at ${dest} on ${lastName}` : `Arrive at ${dest}, just here`, at: length });
    return { points, along, length, steps };
  }
}

/** Compass point of a map direction (north up the map, -y): Directions.Compass. */
export function compass(x: number, y: number): string {
  const points = ['north', 'north-east', 'east', 'south-east', 'south', 'south-west', 'west', 'north-west'];
  const deg = (Math.atan2(x, -y) * 180) / Math.PI;
  return points[(((Math.round(deg / 45) % 8) + 8) % 8)];
}

/** The turn from heading a to heading b (unit vectors, y south): Directions.TurnKind. */
export function turnKind(ax: number, ay: number, bx: number, by: number): StepKind {
  const angle = (Math.atan2(ax * by - ay * bx, ax * bx + ay * by) * 180) / Math.PI;
  const m = Math.abs(angle);
  if (m < 30) return 'straight';
  if (m > 150) return 'uturn';
  const right = angle > 0;
  if (m < 60) return right ? 'slight-right' : 'slight-left';
  return right ? 'right' : 'left';
}

function turnText(kind: StepKind, same: boolean, name: string): string {
  if (kind === 'uturn') return same ? `Turn round at the end of ${name}` : `Turn round onto ${name}`;
  if (kind === 'straight') return `Continue onto ${name}`;
  const slight = kind === 'slight-left' || kind === 'slight-right';
  const left = kind === 'slight-left' || kind === 'left';
  return `${slight ? 'Bear' : 'Turn'} ${left ? 'left' : 'right'} onto ${name}`;
}

/** A distance as shown: metres, rounded like a map app would (Directions.FormatDistance). */
export function formatDistance(tiles: number): string {
  const m = tiles * METRES_PER_TILE;
  if (m < 10) return '';
  if (m < 100) return `${Math.round(m / 5) * 5} m`;
  if (m < 1000) return `${Math.round(m / 10) * 10} m`;
  return `${(m / 1000).toFixed(1)} km`;
}

export const ICON: Record<StepKind, string> = {
  start: '↑',
  straight: '↑',
  'slight-left': '↖',
  'slight-right': '↗',
  left: '↰',
  right: '↱',
  uturn: '⤺',
  arrive: '⚑',
};

/**
 * Where you are along `way`, near where you were (`from`, an index into its points): the point index you're past,
 * how far along, and how far off it. Looks a little back and well ahead only, so it's cheap each time.
 */
export function progress(way: Way, x: number, y: number, from: number): { i: number; along: number; off: number } {
  const n = way.points.length / 2;
  let bi = from, ba = way.along[from] ?? 0, bd = Infinity;
  for (let i = Math.max(0, from - 4); i < Math.min(n - 1, from + 80); i++) {
    const ax = way.points[i * 2], ay = way.points[i * 2 + 1], dx = way.points[i * 2 + 2] - ax, dy = way.points[i * 2 + 3] - ay;
    const l2 = dx * dx + dy * dy || 1;
    const f = Math.max(0, Math.min(1, ((x - ax) * dx + (y - ay) * dy) / l2));
    const d = Math.hypot(ax + dx * f - x, ay + dy * f - y);
    if (d < bd) {
      bd = d;
      bi = i;
      ba = way.along[i] + Math.sqrt(l2) * f;
    }
  }
  return { i: bi, along: ba, off: bd };
}
