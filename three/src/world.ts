// Everything that moves, in the county's frame (tiles), as the feed last had it, smoothed for drawing
// (docs: rendering/smoothing). Each room has two Layers (its cars, its townsfolk) of typed arrays, reused while its
// counts hold, so neither a feed frame nor a drawn frame allocates anything per car. A feed frame sets each slot's
// target; every drawn frame carries the targets on along their heading at their speed (dead reckoning, as the game
// and the server's deltas assume) and eases the drawn position toward them.
//
// Who's near which player (Reach) is worked out once per feed frame, not per drawn frame (docs: rendering/performance).

import { ANIM, HIDDEN, KEPT, NO_WORLD, PLAYER_BYTES, RECORD, TURN, readPlayer, type PositionsFrame, type RoomMeta } from './protocol.ts';

const EASE = 8;
const JUMP = 3;
const PLAYER_EASE = 12;
const PLAYER_JUMP = 24;
/** A town's traffic with no word for this long (ms, its age included) stands still. */
export const STALE_MS = 2500;
/** Tiles round a player that count as near them. */
export const REACH = 12;
/** Under this (tiles a second) a car counts as stopped. */
export const STOPPED = 0.25;

export class Layer {
  n = 0;
  /** Slots out now (not hidden), as of the last feed frame. */
  out = 0;
  tx = new Float32Array(0);
  ty = new Float32Array(0);
  th = new Float32Array(0);
  ts = new Float32Array(0);
  x = new Float32Array(0);
  y = new Float32Array(0);
  h = new Float32Array(0);
  shown = new Uint8Array(0);
  /** Within REACH of a player, as of the last feed frame. */
  near = new Uint8Array(0);
  readonly people: boolean;

  constructor(people: boolean) {
    this.people = people;
  }

  read(v: DataView, at: number, n: number, ox: number, oy: number): void {
    if (n !== this.n) this.resize(n);
    let out = 0;
    for (let i = 0, o = at; i < n; i++, o += RECORD) {
      const rx = v.getUint16(o, false);
      const ry = v.getUint16(o + 2, false);
      if (rx === HIDDEN && ry === HIDDEN) {
        this.shown[i] = 0;
        this.ts[i] = 0;
        this.x[i] = NaN;
        continue;
      }
      out++;
      this.shown[i] = 1;
      this.tx[i] = ox + rx / 100;
      this.ty[i] = oy + ry / 100;
      this.th[i] = v.getUint16(o + 4, false) * TURN;
      this.ts[i] = v.getUint8(o + 6) / 40;
    }
    this.out = out;
  }

  step(dt: number, going: boolean): void {
    const k = Math.min(1, 1 - Math.exp(-dt * EASE));
    const { tx, ty, th, ts, x, y, h, shown } = this;
    const people = this.people;
    const J2 = JUMP * JUMP;
    for (let i = 0; i < this.n; i++) {
      if (!shown[i]) continue;
      if (going && ts[i] > 0) {
        const d = ts[i] * dt;
        if (people) {
          tx[i] += Math.sin(th[i]) * d;
          ty[i] += Math.cos(th[i]) * d;
        } else {
          tx[i] += Math.cos(th[i]) * d;
          ty[i] += Math.sin(th[i]) * d;
        }
      }
      const dx = tx[i] - x[i];
      const dy = ty[i] - y[i];
      if (!(dx * dx + dy * dy <= J2)) {
        x[i] = tx[i];
        y[i] = ty[i];
        h[i] = th[i];
        continue;
      }
      x[i] += dx * k;
      y[i] += dy * k;
      let turn = th[i] - h[i];
      turn -= Math.round(turn / (2 * Math.PI)) * 2 * Math.PI;
      h[i] += turn * k;
    }
  }

  clear(): void {
    this.shown.fill(0);
    this.ts.fill(0);
    this.x.fill(NaN);
    this.out = 0;
  }

  private resize(n: number): void {
    const had = this.n;
    const keep = (a: Float32Array) => {
      const b = new Float32Array(n);
      b.set(a.subarray(0, Math.min(a.length, n)));
      return b;
    };
    this.tx = new Float32Array(n);
    this.ty = new Float32Array(n);
    this.th = new Float32Array(n);
    this.ts = new Float32Array(n);
    this.x = keep(this.x);
    this.y = keep(this.y);
    this.h = keep(this.h);
    this.shown = new Uint8Array(n);
    this.near = new Uint8Array(n);
    if (n > had) this.x.fill(NaN, had);
    this.n = n;
  }
}

export interface PlayerView {
  sid: string;
  id: string;
  name: string;
  look: string;
  roomId: number;
  town: string;
  tx: number;
  ty: number;
  x: number;
  y: number;
  /** Height off the ground. */
  z: number;
  /** Radians, 0 facing +y (south). */
  yaw: number;
  anim: number;
  car: number;
  ride: PlayerView | null;
  host: boolean;
  nearCars: number;
  nearPeople: number;
  nearPlayers: PlayerView[];
  color: string;
  /** The same colour as 0xRRGGBB, for the GPU. */
  rgb: number;
  seen: boolean;
}

export interface RoomView {
  meta: RoomMeta;
  age: number;
  receivedAt: number;
  cars: Layer;
  people: Layer;
  players: PlayerView[];
}

/** A colour of each character's own, the same every visit: hashed from their id. */
export function colorOf(id: string): { css: string; rgb: number } {
  let h = 2166136261;
  for (let i = 0; i < id.length; i++) h = Math.imul(h ^ id.charCodeAt(i), 16777619);
  const hue = (h >>> 0) % 360;
  return { css: `hsl(${hue} 85% 62%)`, rgb: hslToRgb(hue / 360, 0.85, 0.62) };
}

function hslToRgb(h: number, s: number, l: number): number {
  const q = l < 0.5 ? l * (1 + s) : l + s - l * s;
  const p = 2 * l - q;
  const f = (t: number) => {
    t = (t + 1) % 1;
    if (t < 1 / 6) return p + (q - p) * 6 * t;
    if (t < 1 / 2) return q;
    if (t < 2 / 3) return p + (q - p) * (2 / 3 - t) * 6;
    return p;
  };
  return (Math.round(f(h + 1 / 3) * 255) << 16) | (Math.round(f(h) * 255) << 8) | Math.round(f(h - 1 / 3) * 255);
}

/** What a player's doing, in a word or two. */
export function doing(p: PlayerView): string {
  if (p.ride) return `Riding with ${p.ride.name}`;
  if (p.car > 0 || p.anim === ANIM.drive) return 'Driving';
  if (p.z > 3) return 'Flying';
  switch (p.anim) {
    case ANIM.walk:
      return 'Walking';
    case ANIM.run:
      return 'Running';
    case ANIM.jump:
      return 'Jumping';
    default:
      return 'Standing';
  }
}

export class World {
  readonly rooms = new Map<number, RoomView>();
  order: RoomView[] = [];
  /** Bumped on each feed frame: panels read again only when it moves. */
  version = 0;
  serverTime = 0;
  private stepped = 0;
  private everyone: PlayerView[] = [];

  applyRooms(metas: RoomMeta[]): void {
    const keep = new Set<number>();
    const order: RoomView[] = [];
    for (const meta of metas) {
      keep.add(meta.id);
      let r = this.rooms.get(meta.id);
      if (!r) {
        r = { meta, age: NO_WORLD, receivedAt: 0, cars: new Layer(false), people: new Layer(true), players: [] };
        this.rooms.set(meta.id, r);
      }
      r.meta = meta;
      const was = new Map(r.players.map((p) => [p.sid, p]));
      r.players = meta.players.map((m, i) => {
        const p = was.get(m.sid);
        const c = p ? null : colorOf(m.id);
        const v: PlayerView = p ?? {
          sid: m.sid,
          id: m.id,
          name: m.name,
          look: m.look,
          roomId: meta.id,
          town: meta.name,
          tx: NaN,
          ty: NaN,
          x: NaN,
          y: NaN,
          z: 0,
          yaw: 0,
          anim: 0,
          car: 0,
          ride: null,
          host: false,
          nearCars: 0,
          nearPeople: 0,
          nearPlayers: [],
          color: c!.css,
          rgb: c!.rgb,
          seen: false,
        };
        v.name = m.name;
        v.look = m.look;
        v.town = meta.name;
        v.host = i === meta.host;
        return v;
      });
      order.push(r);
    }
    for (const id of [...this.rooms.keys()]) if (!keep.has(id)) this.rooms.delete(id);
    this.order = order;
    this.everyone = order.flatMap((r) => r.players);
    this.version++;
  }

  applyPositions(f: PositionsFrame, now: number): void {
    const v = f.view;
    this.serverTime = f.time;
    for (const rp of f.rooms) {
      const r = this.rooms.get(rp.id);
      if (!r) continue;
      const { ox, oy } = r.meta;
      const kept = rp.age === KEPT;
      if (!kept) {
        r.age = rp.age;
        r.receivedAt = now;
      }
      for (let i = 0; i < rp.players && i < r.players.length; i++) {
        const p = r.players[i];
        const d = readPlayer(v, rp.playersAt + i * PLAYER_BYTES);
        p.tx = ox + d.x;
        p.ty = oy + d.z;
        p.z = d.y;
        p.yaw = d.yaw;
        p.anim = d.anim;
        p.car = d.car;
        p.ride = d.ride >= 0 && d.ride < r.players.length && d.ride !== i ? r.players[d.ride] : null;
        p.seen = true;
      }
      if (kept) {
        // Carried on as it was.
      } else if (rp.age === NO_WORLD) {
        r.cars.clear();
        r.people.clear();
      } else {
        r.cars.read(v, rp.carsAt, rp.cars, ox, oy);
        r.people.read(v, rp.peopleAt, rp.people, ox, oy);
      }
    }
    this.neighbours();
    this.version++;
  }

  /** Everything drawn moved on to `now` (performance.now()). */
  step(now: number): void {
    const dt = this.stepped ? Math.min(0.25, (now - this.stepped) / 1000) : 0;
    this.stepped = now;
    if (dt <= 0) return;
    const kp = Math.min(1, 1 - Math.exp(-dt * PLAYER_EASE));
    for (const r of this.order) {
      const going = r.age !== NO_WORLD && r.age + (now - r.receivedAt) < STALE_MS;
      r.cars.step(dt, going);
      r.people.step(dt, going);
      for (const p of r.players) {
        if (!p.seen) continue;
        const dx = p.tx - p.x;
        const dy = p.ty - p.y;
        if (!(dx * dx + dy * dy <= PLAYER_JUMP * PLAYER_JUMP)) {
          p.x = p.tx;
          p.y = p.ty;
        } else {
          p.x += dx * kp;
          p.y += dy * kp;
        }
      }
    }
  }

  players(): PlayerView[] {
    return this.everyone;
  }

  find(sid: string): PlayerView | null {
    for (const p of this.everyone) if (p.sid === sid) return p;
    return null;
  }

  /** The player followed: by session, or (gone into another town, another session) by character. */
  followed(sid: string, character: string | null): PlayerView | null {
    const p = this.find(sid);
    if (p || !character) return p;
    for (const q of this.everyone) if (q.id === character) return q;
    return null;
  }

  roomByKey(key: string): RoomView | undefined {
    for (const r of this.order) if (r.meta.key === key) return r;
    return undefined;
  }

  private neighbours(): void {
    const R2 = REACH * REACH;
    const all: PlayerView[] = [];
    for (const r of this.order) {
      r.cars.near.fill(0, 0, r.cars.n);
      r.people.near.fill(0, 0, r.people.n);
      for (const p of r.players) {
        if (!p.seen) continue;
        all.push(p);
        p.nearCars = count(r.cars, p, R2);
        p.nearPeople = count(r.people, p, R2);
      }
    }
    for (const p of all) p.nearPlayers = [];
    for (let i = 0; i < all.length; i++)
      for (let j = i + 1; j < all.length; j++) {
        const a = all[i];
        const b = all[j];
        const dx = a.tx - b.tx;
        const dy = a.ty - b.ty;
        if (dx * dx + dy * dy <= R2) {
          a.nearPlayers.push(b);
          b.nearPlayers.push(a);
        }
      }
  }
}

function count(l: Layer, p: PlayerView, r2: number): number {
  let n = 0;
  const { tx, ty, near, shown } = l;
  for (let i = 0; i < l.n; i++) {
    if (!shown[i]) continue;
    const dx = tx[i] - p.tx;
    const dy = ty[i] - p.ty;
    if (dx * dx + dy * dy <= r2) {
      near[i] = 1;
      n++;
    }
  }
  return n;
}
