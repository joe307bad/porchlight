// The County Loop, from aboard (the game's Shared/Rail: Timetable.cs, RailRide.cs). Where each train is comes from
// the county map's timetable (a sample a second, a pure function of the clock), so every client and the server agree.
// Its doors open for you if the account has `train` (All aboard): from 1.5 s after it stands at a station until 3.5 s
// before it goes. On board you're carried along; the room is told where you are in the train (`ride` =
// "train:<g>:<u>:<v>"), which lets you go faster than any car and across rooms.

import type { RailMap } from '../api.ts';
import { measuredAlong, railPointAt, trainAt } from '../geo.ts';

const DOORS_OPEN = 1.5;
const DOORS_SHUT_BEFORE = 3.5;
/** A carriage set: 3 cars of 6, 0.25 between (Timetable.cs); the train's middle is its point on the line. */
export const TRAIN_LENGTH = 3 * 6 + 2 * 0.25;
/** How near a standing train's side to be to step aboard (tiles). */
const REACH = 3;

export interface Aboard {
  /** Which train (its index in the county's list, which is `g` for the County Loop). */
  k: number;
  /** Where in it, from its back (0..TRAIN_LENGTH) and across (0..1.5, the left side's seats at 1). */
  u: number;
  v: number;
}

export class Trains {
  private readonly at: number[];
  readonly rail: RailMap;

  constructor(rail: RailMap) {
    this.rail = rail;
    this.at = rail.at ?? measuredAlong(rail.points);
  }

  /** Train k's distance along the line at `ms`. */
  along(k: number, ms: number): number | null {
    return trainAt(this.rail.trains[k], this.rail.length, ms);
  }

  private still(k: number, a: number, b: number): boolean {
    const p = this.along(k, a), q = this.along(k, b);
    return p !== null && q !== null && Math.abs(p - q) < 1e-3;
  }

  /** Train k standing with its doors open now: stood still since 1.5 s ago, and will till 3.5 s from now. */
  doorsOpen(k: number, ms: number): boolean {
    return this.still(k, ms - DOORS_OPEN * 1000, ms) && this.still(k, ms, ms + DOORS_SHUT_BEFORE * 1000);
  }

  /** Where in the county a spot in train k is now: x, y, and the way it faces (a map heading). */
  pose(k: number, ms: number, u: number, v = 1): [number, number, number] | null {
    const s = this.along(k, ms);
    if (s === null) return null;
    const t = this.rail.trains[k];
    const [x, y, a] = railPointAt(this.rail.points, this.at, this.rail.length, s + t.dir * (u - TRAIN_LENGTH / 2));
    const h = t.dir > 0 ? a : a + Math.PI;
    // Across: from the left side (v 0) to the right (1.5), the middle at 0.75.
    const off = v - 0.75;
    return [x - Math.sin(h) * off, y + Math.cos(h) * off, h];
  }

  /** A train someone at (x, y) can board now: standing at a station, doors open, beside them. */
  boardable(x: number, y: number, ms: number): Aboard | null {
    for (let k = 0; k < this.rail.trains.length; k++) {
      if (!this.doorsOpen(k, ms)) continue;
      const mid = this.pose(k, ms, TRAIN_LENGTH / 2);
      if (!mid) continue;
      if (!this.rail.stations.some((st) => Math.hypot(st.at[0] - mid[0], st.at[1] - mid[1]) < 30)) continue;
      // Nearest point of the train to them, along it.
      const c = Math.cos(mid[2]), s = Math.sin(mid[2]);
      const along = (x - mid[0]) * c + (y - mid[1]) * s;
      const across = -(x - mid[0]) * s + (y - mid[1]) * c;
      if (Math.abs(along) <= TRAIN_LENGTH / 2 + 0.5 && Math.abs(across) <= REACH) {
        const u = Math.max(0.5, Math.min(TRAIN_LENGTH - 0.5, along + TRAIN_LENGTH / 2));
        return { k, u: Math.round(u * 100) / 100, v: 1 };
      }
    }
    return null;
  }

  /** Where to step off train k onto the platform: beside the door, on the station's side. */
  stepOff(k: number, ms: number, u: number): [number, number] | null {
    const p = this.pose(k, ms, u, 1);
    if (!p) return null;
    const st = this.rail.stations.reduce((a, b) => (Math.hypot(b.at[0] - p[0], b.at[1] - p[1]) < Math.hypot(a.at[0] - p[0], a.at[1] - p[1]) ? b : a));
    // The side the station's middle is on; the platform's a couple of tiles out from the train's middle.
    const nx = -Math.sin(p[2]), ny = Math.cos(p[2]);
    const side = (st.box[0] + st.box[2] / 2 - p[0]) * nx + (st.box[1] + st.box[3] / 2 - p[1]) * ny >= 0 ? 1 : -1;
    return [p[0] + nx * side * 2.2, p[1] + ny * side * 2.2];
  }

  /** The ride as the room is told it. */
  static ride(a: Aboard): string {
    return `train:${a.k}:${a.u.toFixed(2)}:${a.v.toFixed(2)}`;
  }
}
