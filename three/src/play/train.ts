// The County Loop, from aboard, laid out as the game lays it (Shared/Rail: RailLine.cs, Timetable.cs, Carriage.cs,
// RailRide.cs), so a native player and this one agree on where every train, door and rider is.
//
// Where each train is comes from the county map's timetable (a sample a second, a pure function of the clock), so every
// client and the server agree. The line's points are its middle; each train runs on its own track TRACK to its right
// (the clockwise one to the middle's right, the other to its left), its three carriages each the chord between two
// bogies spaced along that track. Between the tracks at a station is an island platform, reached over a crossing at
// its town end.
//
// Aboard you're in the train's own terms (Carriage.cs): u along it from its back (END to END + TRAIN), v across it
// from its left (LEFT to RIGHT, the middle 1.5); the room is told just that (`ride` = "train:<g>:<u>:<v>"), and each
// client works out where it puts you from its own copy of the train. You walk about inside, between its walls and
// benches; its left doors (the platform's side) open for you if the account has `train` (All aboard), from 1.5 s
// after it stands at a station until 3.5 s before it goes; out through one and you're on the platform.

import type { RailMap } from '../api.ts';
import { measuredAlong, railPointAt, trainAt } from '../geo.ts';

const DOORS_OPEN = 1.5;
const DOORS_SHUT_BEFORE = 3.5;
/** How hard a train brakes (tiles/s²): Timetable.BRAKE. */
const BRAKE = 2.8;

// The carriages (Carriage.cs).
export const CARS = 3;
export const CAR_LENGTH = 6;
export const CAR_WIDTH = 1.5;
const GAP = 0.25;
/** The train's length (tiles), carriages and the gangways between. */
export const TRAIN = CARS * CAR_LENGTH + (CARS - 1) * GAP;
/** Kept for the older name. */
export const TRAIN_LENGTH = TRAIN;
const MARGIN = 0.75;
export const END = 0.25;
/** The walls' faces (v), the left one's the platform's side. */
export const LEFT = MARGIN;
export const RIGHT = MARGIN + CAR_WIDTH;
const WALL = 0.08;
const DOOR = 0.6;
const DOORS = [1.6, 4.4];
const GANGWAY = 0.55;
const BENCH = 0.3;
const BENCHES: [number, number][] = [
  [0.35, 1.2],
  [2.0, 4.0],
  [4.8, 5.65],
];
const STEPPED_OFF = 0.35;
const GRID_W = 19;
const GRID_H = 3;
export const MID_U = END + TRAIN / 2;
export const MID_V = MARGIN + CAR_WIDTH / 2;
/** The floor's height (tiles: Trains.cs FLOOR). */
export const FLOOR = 0.14;
/** How far in from the wall you're put getting on (RailRide.IN_FROM_DOOR). */
const IN_FROM_DOOR = 0.25;
const BOGIE = 2.3;

// The line (RailLine.cs).
/** Each track is this far either side of the line's middle (tiles). */
export const TRACK = 2.5;
/** A platform's length (tiles): a train and a little either end. */
export const PLATFORM = 24;
/** The platform's half width, from the line's middle to either edge. */
export const HALF_WIDTH = TRACK - CAR_WIDTH / 2;
/** The crossing over the near track at the platform's town end: how long (along the line) and how far out. */
export const CROSSING = 1.6;
export const CROSSING_OUT = TRACK + 1.6;
const TRACK_STEP = 0.5;
/** From a door's step this near (tiles), T walks you aboard. */
const REACH = 1.6;

export const carStart = (c: number): number => END + c * (CAR_LENGTH + GAP);
export const carAt = (u: number): number => Math.max(0, Math.min(CARS - 1, Math.floor((u - END) / (CAR_LENGTH + GAP))));

/** Every left door's middle (u): the platform's side, the only ones that open. */
const LEFT_DOORS: number[] = [];
for (let c = 0; c < CARS; c++) for (const d of DOORS) LEFT_DOORS.push(carStart(c) + d);

type Rect = [number, number, number, number];
/** The walls, end walls, benches and gangways' sides (Carriage.Build), and outside the train's ends. */
const SOLIDS: Rect[] = [];
/** Each door's gap in its wall, left doors first: shut unless open for you. */
const LEFT_GAPS: Rect[] = [];
const RIGHT_GAPS: Rect[] = [];
for (let c = 0; c < CARS; c++) {
  const c0 = carStart(c), c1 = c0 + CAR_LENGTH;
  for (const side of [LEFT, RIGHT]) {
    let from = c0;
    for (const d of DOORS) {
      SOLIDS.push([from, side - WALL, c0 + d - DOOR / 2, side + WALL]);
      (side === LEFT ? LEFT_GAPS : RIGHT_GAPS).push([c0 + d - DOOR / 2, side - WALL, c0 + d + DOOR / 2, side + WALL]);
      from = c0 + d + DOOR / 2;
    }
    SOLIDS.push([from, side - WALL, c1, side + WALL]);
  }
  for (const e of [c0, c1]) {
    const outer = (c === 0 && e === c0) || (c === CARS - 1 && e === c1);
    const x0 = e === c0 ? e : e - WALL * 2, x1 = e === c0 ? e + WALL * 2 : e;
    if (outer) SOLIDS.push([x0, LEFT - WALL, x1, RIGHT + WALL]);
    else {
      SOLIDS.push([x0, LEFT - WALL, x1, MID_V - GANGWAY / 2]);
      SOLIDS.push([x0, MID_V + GANGWAY / 2, x1, RIGHT + WALL]);
    }
  }
  for (const [a, b] of BENCHES) {
    SOLIDS.push([c0 + a, LEFT + WALL, c0 + b, LEFT + BENCH]);
    SOLIDS.push([c0 + a, RIGHT - BENCH, c0 + b, RIGHT - WALL]);
  }
  if (c < CARS - 1) {
    SOLIDS.push([c1, LEFT - WALL, c1 + GAP, MID_V - GANGWAY / 2]);
    SOLIDS.push([c1, MID_V + GANGWAY / 2, c1 + GAP, RIGHT + WALL]);
  }
}
SOLIDS.push([0, 0, END, GRID_H]);
SOLIDS.push([END + TRAIN, 0, GRID_W, GRID_H]);

const hits = (r: Rect, u: number, v: number, rad: number) => u > r[0] - rad && u < r[2] + rad && v > r[1] - rad && v < r[3] + rad;

export interface Aboard {
  /** Which train (its index in the county's list, which is `g` for the County Loop). */
  k: number;
  /** Where in it (the train's terms: u from its back, v across from its left). */
  u: number;
  v: number;
  /** Which way they face in its terms (0 faces +v), and how they're moving in them. */
  yaw: number;
  vu: number;
  vv: number;
}

/** A station as the game lays out its platform (RailStation, RailRide.By). */
export interface StationShape {
  name: string;
  /** The line's middle at the station, and the way along it (the clockwise way). */
  x: number;
  y: number;
  ax: number;
  ay: number;
  /** Which side of the line the forecourt (and the crossing) is: +1 to its right, -1 its left. */
  near: number;
  /** Which end of the platform is its town's: +1 the clockwise way along, -1 the other. */
  townEnd: number;
  box: [number, number, number, number];
  /** Its distance along the line. */
  s: number;
}

/** One line of a departures board (RailBoards.Row): which train, where it goes on to, and when it's in. */
export interface BoardRow {
  name: string;
  to: string;
  /** "2:14", "Due", "Boarding" or "Departing". */
  when: string;
  /** Seconds till then (0: standing there now), for ordering. */
  seconds: number;
}

/** A train's call at a station in its lap: which station, and the seconds into the lap it pulls in and leaves. */
interface Stop {
  st: number;
  arrive: number;
  leave: number;
}

/** Seconds as m:ss ("0:42", "3:05"): RailBoards.Clock. */
export const boardClock = (seconds: number): string => {
  const s = Math.max(0, Math.round(seconds));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
};

export interface CarPose {
  x: number;
  y: number;
  /** The way its front faces (a unit vector). */
  fx: number;
  fy: number;
}

export class Trains {
  private readonly at: number[];
  readonly rail: RailMap;
  readonly stations: StationShape[];
  private readonly tables: [Float64Array | null, Float64Array | null] = [null, null];
  private readonly car: CarPose = { x: 0, y: 0, fx: 1, fy: 0 };
  private calls: Stop[][] | null = null;

  constructor(rail: RailMap) {
    this.rail = rail;
    this.at = rail.at ?? measuredAlong(rail.points);
    this.stations = rail.stations.map((st) => this.shape(st));
    // Each track's distances, worked out now rather than on the first frame that draws a train.
    if (rail.length > 0) {
      this.table(-1);
      this.table(1);
    }
  }

  /** The line's middle at `s`. */
  private pointAt(s: number): [number, number, number] {
    return railPointAt(this.rail.points, this.at, this.rail.length, s);
  }

  /** The way the clockwise train goes at `s`, smoothed over a tile or so (RailLine.Along). */
  along(s: number): [number, number] {
    const a = this.pointAt(s - 0.8), b = this.pointAt(s + 0.8);
    const dx = b[0] - a[0], dy = b[1] - a[1], l = Math.hypot(dx, dy);
    return l > 0 ? [dx / l, dy / l] : [1, 0];
  }

  /** A point on a track: `side` +1 to the clockwise train's right (its own), -1 its left (the other's). */
  trackAt(s: number, side: number): [number, number] {
    const p = this.pointAt(s);
    const [dx, dy] = this.along(s);
    return [p[0] - dy * TRACK * side, p[1] + dx * TRACK * side];
  }

  /** Distance along track `side` at each TRACK_STEP of the middle's `s` (worked out once). */
  private table(side: number): Float64Array {
    const k = side < 0 ? 0 : 1;
    const had = this.tables[k];
    if (had) return had;
    const L = this.rail.length;
    const n = Math.max(1, Math.ceil(L / TRACK_STEP));
    const t = new Float64Array(n + 1);
    let prev = this.trackAt(0, side);
    for (let i = 1; i <= n; i++) {
      const p = this.trackAt(Math.min(L, i * TRACK_STEP), side);
      t[i] = t[i - 1] + Math.hypot(p[0] - prev[0], p[1] - prev[1]);
      prev = p;
    }
    return (this.tables[k] = t);
  }

  /** How far along track `side` the point beside `s` on the middle is. */
  private trackDist(s: number, side: number): number {
    const t = this.table(side), L = this.rail.length;
    s = ((s % L) + L) % L;
    const i = Math.min(t.length - 2, Math.floor(s / TRACK_STEP));
    const s0 = i * TRACK_STEP, s1 = Math.min(L, (i + 1) * TRACK_STEP);
    return t[i] + (t[i + 1] - t[i]) * (s1 > s0 ? (s - s0) / (s1 - s0) : 0);
  }

  /** The middle's `s` beside the point `d` along track `side`. */
  private middleAt(d: number, side: number): number {
    const t = this.table(side), L = this.rail.length;
    const total = t[t.length - 1];
    d = ((d % total) + total) % total;
    let lo = 0, hi = t.length - 1;
    while (hi - lo > 1) {
      const m = (lo + hi) >> 1;
      if (t[m] <= d) lo = m;
      else hi = m;
    }
    const s0 = lo * TRACK_STEP, s1 = Math.min(L, hi * TRACK_STEP);
    const s = s0 + (s1 - s0) * (t[hi] > t[lo] ? (d - t[lo]) / (t[hi] - t[lo]) : 0);
    return ((s % L) + L) % L;
  }

  /** Train k's distance along the line at `ms`. */
  s(k: number, ms: number): number | null {
    return trainAt(this.rail.trains[k], this.rail.length, ms);
  }

  /**
   * Carriage `c` of train k at `ms`: its middle (on its two bogies, each on the rails, so through a bend it's the chord
   * between them) and the way its front faces. Timetable.CarPose. The result is reused: copy what's kept.
   */
  carPose(k: number, ms: number, c: number): CarPose | null {
    const s = this.s(k, ms);
    if (s === null) return null;
    const dir = this.rail.trains[k].dir >= 0 ? 1 : -1;
    const side = dir;
    const mid = carStart(c) + CAR_LENGTH / 2;
    const t = this.trackDist(s, side) + dir * (mid - MID_U);
    const front = this.trackAt(this.middleAt(t + dir * BOGIE, side), side);
    const back = this.trackAt(this.middleAt(t - dir * BOGIE, side), side);
    let fx = front[0] - back[0], fy = front[1] - back[1];
    const n = Math.hypot(fx, fy);
    if (n > 1e-9) {
      fx /= n;
      fy /= n;
    } else {
      const a = this.along(s);
      fx = a[0] * dir;
      fy = a[1] * dir;
    }
    const o = this.car;
    o.x = (front[0] + back[0]) / 2;
    o.y = (front[1] + back[1]) / 2;
    o.fx = fx;
    o.fy = fy;
    return o;
  }

  /** A point in train k's terms (u along from its back, v across from its left) in the world: x, y, and the way it faces there (a map heading). */
  pose(k: number, ms: number, u: number, v = MID_V): [number, number, number] | null {
    const c = carAt(u);
    const p = this.carPose(k, ms, c);
    if (!p) return null;
    const du = u - (carStart(c) + CAR_LENGTH / 2), dv = v - MID_V;
    // Right of the way the carriage faces, with y south: (-f.y, f.x).
    return [p.x + p.fx * du - p.fy * dv, p.y + p.fy * du + p.fx * dv, Math.atan2(p.fy, p.fx)];
  }

  /** A world point in train k's terms (the carriage nearest it): Train.ToLocal. */
  toLocal(k: number, ms: number, x: number, y: number): [number, number] | null {
    let best = Infinity;
    let out: [number, number] | null = null;
    for (let c = 0; c < CARS; c++) {
      const p = this.carPose(k, ms, c);
      if (!p) return null;
      const dx = x - p.x, dy = y - p.y;
      const du = dx * p.fx + dy * p.fy, dv = -dx * p.fy + dy * p.fx;
      const d = Math.abs(du) - CAR_LENGTH / 2;
      if (d < best) {
        best = d;
        out = [carStart(c) + CAR_LENGTH / 2 + du, MID_V + dv];
      }
    }
    return out;
  }

  /** The way the carriage at `u` faces (a unit vector), for turning headings between its terms and the world's. */
  facing(k: number, ms: number, u: number): [number, number] | null {
    const p = this.carPose(k, ms, carAt(u));
    return p ? [p.fx, p.fy] : null;
  }

  private still(k: number, a: number, b: number): boolean {
    const p = this.s(k, a), q = this.s(k, b);
    return p !== null && q !== null && Math.abs(p - q) < 1e-3;
  }

  /** Train k standing with its doors open now: stood still since 1.5 s ago, and will till 3.5 s from now. */
  doorsOpen(k: number, ms: number): boolean {
    return this.still(k, ms - DOORS_OPEN * 1000, ms) && this.still(k, ms, ms + DOORS_SHUT_BEFORE * 1000);
  }

  /** The station train k stands at now, if it's standing at one. */
  private standingAt(k: number, ms: number): StationShape | null {
    const p = this.carPose(k, ms, 1);
    if (!p) return null;
    for (const st of this.stations) if (Math.hypot(st.x - p.x, st.y - p.y) < PLATFORM) return st;
    return null;
  }

  /**
   * Each train's calls round its lap, from its timetable's samples (a second apart): wherever it stands still near a
   * station. Its pulling in is put between samples, as if it slowed evenly to a stop, so the boards say what the game's
   * (which has the runs themselves) say to the second.
   */
  private stops(): Stop[][] {
    if (this.calls) return this.calls;
    const L = this.rail.length;
    this.calls = this.rail.trains.map((t) => {
      const n = t.s.length;
      const out: Stop[] = [];
      if (!(t.lap > 0) || n < 3) return out;
      const still = (i: number) => Math.abs(t.s[(i + 1) % n] - t.s[i]) < 1e-3;
      for (let i = 0; i < n; i++) {
        if (!still(i) || still((i - 1 + n) % n)) continue;
        // A stand starts at sample i: how long since it got there.
        let j = i;
        while (still(j % n) && j - i < n) j++;
        // The sample before (the one at the lap's end, if this is its first) and how far short of the stop it was:
        // braking evenly (Timetable.BRAKE), it covers that in √(2d / BRAKE).
        const prev = i === 0 ? n - 1 - t.lap : i - 1;
        let d = Math.abs(t.s[i] - t.s[(i - 1 + n) % n]);
        if (d > L / 2) d = L - d;
        const arrive = Math.min(i, prev + Math.sqrt((2 * d) / BRAKE));
        let st = -1, best = PLATFORM;
        this.stations.forEach((x, idx) => {
          let gap = Math.abs(x.s - t.s[i]);
          if (gap > L / 2) gap = L - gap;
          if (gap < best) {
            best = gap;
            st = idx;
          }
        });
        // It stands a whole number of seconds (DWELL, or HOLD at the junction): it leaves as far past its last still sample.
        if (st >= 0) out.push({ st, arrive, leave: j + arrive - Math.floor(arrive) });
      }
      return out.sort((p, q) => p.arrive - q.arrive);
    });
    return this.calls;
  }

  /**
   * Station `st`'s departures at `ms` (RailBoards.Departures): each train, the station it calls at next after this one,
   * and when it's in ("Boarding" / "Departing" while it stands here), soonest first.
   */
  departures(st: number, ms: number): BoardRow[] {
    const rows: BoardRow[] = [];
    const calls = this.stops();
    this.rail.trains.forEach((t, k) => {
      const list = calls[k];
      if (!list.length) return;
      const phase = (((ms / 1000 + (t.offset ?? 0)) % t.lap) + t.lap) % t.lap;
      let wait = Infinity, at = -1;
      for (let i = 0; i < list.length; i++) {
        const c = list[i];
        if (c.st !== st) continue;
        const since = (((phase - c.arrive) % t.lap) + t.lap) % t.lap;
        const w = since <= c.leave - c.arrive ? 0 : t.lap - since;
        if (w < wait) {
          wait = w;
          at = i;
        }
      }
      if (at < 0) return;
      const to = this.stations[list[(at + 1) % list.length].st]?.name ?? '';
      const when = wait === 0 ? (this.doorsOpen(k, ms) ? 'Boarding' : 'Departing') : wait < 1 ? 'Due' : boardClock(wait);
      rows.push({ name: t.name, to: `to ${to}`, when, seconds: wait });
    });
    return rows.sort((a, b) => a.seconds - b.seconds || (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));
  }

  /**
   * A train someone at (x, y) can board now: standing at a station, doors open, one of its left doors (the platform's
   * side) beside them. Where aboard that puts them: just inside the door, facing in.
   */
  boardable(x: number, y: number, ms: number, reach = REACH): Aboard | null {
    let best: Aboard | null = null, bd = reach;
    for (let k = 0; k < this.rail.trains.length; k++) {
      if (!this.doorsOpen(k, ms) || !this.standingAt(k, ms)) continue;
      for (const u of LEFT_DOORS) {
        const p = this.pose(k, ms, u, LEFT - STEPPED_OFF);
        if (!p) continue;
        const d = Math.hypot(p[0] - x, p[1] - y);
        if (d < bd) {
          bd = d;
          best = { k, u, v: LEFT + IN_FROM_DOOR, yaw: 0, vu: 0, vv: 0 };
        }
      }
    }
    return best;
  }

  /** In an open doorway of a standing train (walked into it, as the game boards you: RailRide.TryBoard), or null. */
  walkedIn(x: number, y: number, ms: number): Aboard | null {
    for (let k = 0; k < this.rail.trains.length; k++) {
      if (!this.doorsOpen(k, ms) || !this.standingAt(k, ms)) continue;
      const at = this.toLocal(k, ms, x, y);
      if (!at || Math.abs(at[1] - LEFT) > 0.2) continue;
      for (const u of LEFT_DOORS) if (Math.abs(at[0] - u) <= DOOR / 2) return { k, u, v: LEFT + IN_FROM_DOOR, yaw: 0, vu: 0, vv: 0 };
    }
    return null;
  }

  /** Where to step off train k onto the platform: out through the left door nearest `u`, past its step. */
  stepOff(k: number, ms: number, u: number): [number, number] | null {
    let door = LEFT_DOORS[0];
    for (const d of LEFT_DOORS) if (Math.abs(d - u) < Math.abs(door - u)) door = d;
    const p = this.pose(k, ms, door, LEFT - STEPPED_OFF - 0.25);
    return p ? [p[0], p[1]] : null;
  }

  /** Can someone stand at (u, v) aboard (their radius `r`): clear of the walls, benches and shut doors. */
  walkable(u: number, v: number, r: number, doorsOpen: boolean): boolean {
    if (v < r || v > RIGHT + WALL) return false;
    for (const s of SOLIDS) if (hits(s, u, v, r)) return false;
    for (const s of RIGHT_GAPS) if (hits(s, u, v, r)) return false;
    if (!doorsOpen) for (const s of LEFT_GAPS) if (hits(s, u, v, r)) return false;
    // Out on the step past a door's width (between doors, outside the wall): only in front of an open door.
    if (v < LEFT - WALL) return doorsOpen && LEFT_DOORS.some((d) => Math.abs(u - d) < DOOR / 2 - r * 0.5);
    return true;
  }

  /** Out past the step through an open door: off. */
  static steppedOff(v: number): boolean {
    return v < LEFT - STEPPED_OFF;
  }

  /** Still in a doorway as the doors shut: in through it, not carried along outside the wall. */
  static inside(a: Aboard): void {
    if (a.v >= LEFT) return;
    let best = LEFT_DOORS[0];
    for (const d of LEFT_DOORS) if (Math.abs(d - a.u) < Math.abs(best - a.u)) best = d;
    a.u = best;
    a.v = LEFT + IN_FROM_DOOR;
  }

  /** The ride as the room is told it (RailRide.RideTag). */
  static ride(a: Aboard): string {
    return `train:${a.k}:${a.u.toFixed(2)}:${a.v.toFixed(2)}`;
  }

  /** Someone else's ride tag: which train, and where aboard (RailRide.ParseTag). */
  static parse(tag: string): { k: number; u: number; v: number } | null {
    if (!tag.startsWith('train:')) return null;
    const p = tag.split(':');
    if (p.length !== 4) return null;
    const k = Number(p[1]), u = Number(p[2]), v = Number(p[3]);
    return Number.isInteger(k) && k >= 0 && Number.isFinite(u) && Number.isFinite(v) ? { k, u, v } : null;
  }

  /** A point by station `st`'s platform: `t` along it from its middle (the clockwise way), `l` out towards the forecourt (RailRide.By). */
  static by(st: StationShape, t: number, l: number): [number, number] {
    const rx = -st.ay * st.near, ry = st.ax * st.near;
    return [st.x + st.ax * t + rx * l, st.y + st.ay * t + ry * l];
  }

  /**
   * A station's shape from what the county map gives (its middle and box): the forecourt's the box's far side from the
   * line (the line sits a track and a bit in from its other long side), and the town end is the box's further end (it
   * runs from the town's edge out past the platform).
   */
  private shape(st: RailMap['stations'][number]): StationShape {
    // Its distance along the line: the nearest point to its middle.
    const pts = this.rail.points;
    let bestS = 0, bd = Infinity;
    for (let i = 0; i + 3 < pts.length; i += 2) {
      const ax = pts[i], ay = pts[i + 1], ex = pts[i + 2] - ax, ey = pts[i + 3] - ay;
      const l2 = ex * ex + ey * ey || 1;
      const f = Math.max(0, Math.min(1, ((st.at[0] - ax) * ex + (st.at[1] - ay) * ey) / l2));
      const d = Math.hypot(ax + ex * f - st.at[0], ay + ey * f - st.at[1]);
      if (d < bd) {
        bd = d;
        bestS = this.at[i / 2] + f * (this.at[i / 2 + 1] - this.at[i / 2]);
      }
    }
    const p = this.pointAt(bestS);
    const [ax, ay] = this.along(bestS);
    const [bx, by, bw, bh] = st.box;
    let t0 = Infinity, t1 = -Infinity, l0 = Infinity, l1 = -Infinity;
    for (const [cx, cy] of [
      [bx, by],
      [bx + bw, by],
      [bx, by + bh],
      [bx + bw, by + bh],
    ]) {
      const dx = cx - p[0], dy = cy - p[1];
      const t = dx * ax + dy * ay, l = -dx * ay + dy * ax;
      t0 = Math.min(t0, t);
      t1 = Math.max(t1, t);
      l0 = Math.min(l0, l);
      l1 = Math.max(l1, l);
    }
    return { name: st.name, x: p[0], y: p[1], ax, ay, near: l1 > -l0 ? 1 : -1, townEnd: t1 > -t0 ? 1 : -1, box: st.box, s: bestS };
  }
}
