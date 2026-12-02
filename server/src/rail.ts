// The County Loop, as the game lays it out (unity/.../Shared/County/CountyRail.cs)
// and `Checks rail` writes it (towns/rail/county-loop.json): a railway round the inside of
// the public towns, the same in every county (it's laid out from the public
// towns alone). The server uses it for one thing: a rider aboard a train goes
// faster than any car, so a move that says it's aboard (ride "train:<k>:<u>:<v>")
// skips the speed check, and is held to being on the line instead. Trains 0 and 1
// are the County Loop's; 2 and 3 your own line's (the Home Line, round your own
// towns: laid out from them, so not known here), held to the private side.
// See docs/trains.md.

import { readFileSync } from 'node:fs';

export interface RailStationInfo {
  name: string;
  town: string;
  gate: number;
  s: number;
  at: [number, number];
  box: [number, number, number, number];
}

export interface RailInfo {
  length: number;
  points: [number, number][];
  /** Each point's distance along the line (the trains' `s`), where the chords between points come up short on a bend. */
  at?: number[];
  stations: RailStationInfo[];
  bridges: { highway: number; s: number }[];
  timetable?: unknown;
}

/** How far (tiles) from the line's middle a rider may be: out to a track (2.5), across a carriage (1.5), and a step off it, and the lag of a train going by. */
export const RAIL_REACH = 8;
/** How long a train ride string is allowed to be, and what it looks like: train, its number (0-1 the County Loop's, 2-3 your own line's), and where aboard (u along, v across). */
const RIDE = /^train:([0-3]):(\d{1,2}(?:\.\d{1,3})?):(\d(?:\.\d{1,3})?)$/;

/** Aboard a train: which, and where in its carriages. Null for anything else (a car's driver's session, or nothing). */
export function parseTrainRide(ride: string): { train: number; u: number; v: number } | null {
  const m = RIDE.exec(ride);
  return m ? { train: Number(m[1]), u: Number(m[2]), v: Number(m[3]) } : null;
}

export const isTrainRide = (ride: string): boolean => ride.startsWith('train:');

/** Is train `k` (as parseTrainRide reads it) one of your own line's, not the County Loop's? */
export const isHomeTrain = (k: number): boolean => k >= 2;

export class RailLine {
  readonly info: RailInfo;
  /** The line's segments by 32-tile cell, so a point's nearest is found among a few. */
  private readonly cells = new Map<string, number[]>();
  private static readonly CELL = 32;

  constructor(info: RailInfo) {
    this.info = info;
    const pts = info.points;
    for (let i = 1; i < pts.length; i++) {
      const [ax, ay] = pts[i - 1];
      const [bx, by] = pts[i];
      const c = RailLine.CELL;
      for (let cx = Math.floor((Math.min(ax, bx) - RAIL_REACH) / c); cx <= Math.floor((Math.max(ax, bx) + RAIL_REACH) / c); cx++)
        for (let cy = Math.floor((Math.min(ay, by) - RAIL_REACH) / c); cy <= Math.floor((Math.max(ay, by) + RAIL_REACH) / c); cy++) {
          const k = `${cx},${cy}`;
          let list = this.cells.get(k);
          if (!list) this.cells.set(k, (list = []));
          list.push(i);
        }
    }
  }

  /** How far (tiles) a world point is from the line's middle (Infinity if nowhere near). */
  distance(x: number, y: number): number {
    const list = this.cells.get(`${Math.floor(x / RailLine.CELL)},${Math.floor(y / RailLine.CELL)}`);
    if (!list) return Infinity;
    let best = Infinity;
    const pts = this.info.points;
    for (const i of list) {
      const [ax, ay] = pts[i - 1];
      const [bx, by] = pts[i];
      const dx = bx - ax;
      const dy = by - ay;
      const l2 = dx * dx + dy * dy;
      const t = l2 > 0 ? Math.max(0, Math.min(1, ((x - ax) * dx + (y - ay) * dy) / l2)) : 0;
      best = Math.min(best, Math.hypot(x - (ax + dx * t), y - (ay + dy * t)));
    }
    return best;
  }

  /** Is a world point on the line (within RAIL_REACH of its middle)? */
  on(x: number, y: number): boolean {
    return this.distance(x, y) <= RAIL_REACH;
  }
}

let loaded: RailLine | null | undefined;

/** The line, from towns/rail/county-loop.json (null, and said once, if it isn't there or won't read). */
export function railLine(): RailLine | null {
  if (loaded !== undefined) return loaded;
  try {
    loaded = new RailLine(JSON.parse(readFileSync(new URL('../towns/rail/county-loop.json', import.meta.url), 'utf8')) as RailInfo);
  } catch (err) {
    console.error('rail: no line:', (err as Error).message);
    loaded = null;
  }
  return loaded;
}
