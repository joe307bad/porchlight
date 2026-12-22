// Which room's ground a county point is, as the server decides it (server/src/county.ts roomAt, the game's
// CountyMap.RoomAt): a town's own rectangle is its room; the junction, vacant plots and stations without a town are the
// account's north room; a highway's corridor belongs to its nearer end; anywhere else, the nearest space on the same
// side of the private line. A room measures positions from its town's corner (the north room from the county's).

import type { CountyMap, Town } from '../api.ts';

/** North of this (county y), the account's own towns (server/src/county.ts PRIVATE_LINE). */
export const PRIVATE_LINE = -82;
const CORRIDOR = 24;
/** The north room's size as the game joins it. */
const NORTH_SIZE = 48;

export interface RoomPlace {
  key: string;
  /** Where its positions are measured from, in the county. */
  ox: number;
  oy: number;
  width: number;
  height: number;
  town: Town | null;
}

interface Box {
  x0: number;
  y0: number;
  width: number;
  height: number;
  town: Town | null;
  private: boolean;
}

export class Rooms {
  private readonly boxes: Box[];
  readonly map: CountyMap;
  readonly account: string;

  constructor(map: CountyMap, account: string) {
    this.map = map;
    this.account = account;
    const north: Box[] = [
      ...map.spaces.map((s) => ({ ...s, town: null, private: s.y0 + s.height / 2 < PRIVATE_LINE })),
      ...(map.rail?.stations ?? []).filter((s) => !s.town).map((s) => ({ x0: s.box[0], y0: s.box[1], width: s.box[2], height: s.box[3], town: null, private: s.box[1] < PRIVATE_LINE })),
    ];
    this.boxes = [...map.towns.map((t) => ({ x0: t.x0, y0: t.y0, width: t.width, height: t.height, town: t, private: t.private })), ...north];
  }

  get northKey(): string {
    return this.account ? `north:${this.account}` : 'north';
  }

  place(box: Box | Town | null): RoomPlace {
    const t = box && 'key' in box ? box : (box?.town ?? null);
    if (t) return { key: t.key, ox: t.x0, oy: t.y0, width: t.width, height: t.height, town: t };
    return { key: this.northKey, ox: 0, oy: 0, width: NORTH_SIZE, height: NORTH_SIZE, town: null };
  }

  byKey(key: string): RoomPlace {
    const t = this.map.towns.find((x) => x.key === key) ?? this.map.towns.find((x) => sameTown(x.key, key));
    return this.place(t ?? null);
  }

  /** The room whose ground (x, y) in the county is. */
  at(x: number, y: number): RoomPlace {
    for (const b of this.boxes) if (x >= b.x0 && y >= b.y0 && x <= b.x0 + b.width && y <= b.y0 + b.height) return this.place(b);
    // A highway's corridor: the room at its nearer end.
    let best = Infinity;
    let end: [number, number] | null = null;
    for (const h of this.map.highways) {
      let along = 0, total = 0, at = 0;
      for (let i = 0; i + 3 < h.length; i += 2) total += Math.hypot(h[i + 2] - h[i], h[i + 3] - h[i + 1]);
      for (let i = 0; i + 3 < h.length; i += 2) {
        const ax = h[i], ay = h[i + 1], bx = h[i + 2], by = h[i + 3];
        const len = Math.hypot(bx - ax, by - ay) || 1;
        const t = Math.max(0, Math.min(1, ((x - ax) * (bx - ax) + (y - ay) * (by - ay)) / (len * len)));
        const d = Math.hypot(ax + (bx - ax) * t - x, ay + (by - ay) * t - y);
        if (d < best) {
          best = d;
          at = along + t * len;
          end = at < total / 2 ? [h[0], h[1]] : [h[h.length - 2], h[h.length - 1]];
        }
        along += len;
      }
    }
    if (end && best <= CORRIDOR) return this.nearest(end[0], end[1], end[1] < PRIVATE_LINE);
    return this.nearest(x, y, y < PRIVATE_LINE);
  }

  private nearest(x: number, y: number, mine: boolean): RoomPlace {
    let best: Box | null = null;
    let bestD = Infinity;
    for (const b of this.boxes) {
      if (b.private !== mine) continue;
      const dx = Math.max(0, b.x0 - x, x - (b.x0 + b.width));
      const dy = Math.max(0, b.y0 - y, y - (b.y0 + b.height));
      const d = Math.hypot(dx, dy);
      if (d < bestD) {
        bestD = d;
        best = b;
      }
    }
    return this.place(best ?? this.boxes[0] ?? null);
  }
}

/** A town's key without its revision (an edited town's key gains `rev=N`). */
export const sameTown = (a: string, b: string) => strip(a) === strip(b);
const strip = (k: string) => k.replace(/(^|&)rev=\d+/, '').replace(/^&/, '');
