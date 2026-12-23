// The feed's bytes (docs: feed/framing, feed/rooms-frame, feed/positions-frame). A frame is a u32 LE length, a type
// byte and a body. Rooms frames are JSON; positions frames are binary, little-endian except the 7-byte car and person
// records, which are big-endian as the game packs them. Nothing here allocates per record: decodePositions only notes
// where each room's parts start, and world.ts reads them straight into typed arrays.

export const FRAME_ROOMS = 1;
export const FRAME_POSITIONS = 2;

export const RECORD = 7;
export const PLAYER_BYTES = 18;
/** x and y both this: an empty slot. */
export const HIDDEN = 0xffff;
/** A room's age: nobody's running its traffic (clear it). */
export const NO_WORLD = 0xffff;
/** A room's age: its traffic as last sent, no records follow (a town not looked at closely). */
export const KEPT = 0xfffe;
/** A u16 heading to radians. */
export const TURN = (2 * Math.PI) / 65536;

/** A player's anim byte. */
export const ANIM = { idle: 0, walk: 1, run: 2, jump: 3, drive: 4, ride: 5 } as const;

export interface PlayerMeta {
  sid: string;
  id: string;
  name: string;
  look: string;
}

export interface RoomMeta {
  id: number;
  key: string;
  name: string;
  ox: number;
  oy: number;
  host: number;
  players: PlayerMeta[];
}

export interface RoomsFrame {
  feed?: string;
  rooms: RoomMeta[];
}

export interface RoomPositions {
  id: number;
  age: number;
  players: number;
  playersAt: number;
  cars: number;
  carsAt: number;
  people: number;
  peopleAt: number;
}

export interface PositionsFrame {
  time: number;
  rooms: RoomPositions[];
  view: DataView;
}

export type RawFrame = { type: number; body: Uint8Array };

/** Puts frames back together from a stream's chunks (one chunk can hold many frames, or part of one). */
export class FrameReader {
  private buf = new Uint8Array(64 * 1024);
  private start = 0;
  private end = 0;

  push(chunk: Uint8Array): RawFrame[] {
    this.append(chunk);
    const out: RawFrame[] = [];
    for (;;) {
      const have = this.end - this.start;
      if (have < 4) break;
      const b = this.buf;
      const s = this.start;
      const len = (b[s] | (b[s + 1] << 8) | (b[s + 2] << 16) | (b[s + 3] << 24)) >>> 0;
      if (len < 1 || len > 64 * 1024 * 1024) throw new Error(`a frame of ${len} bytes`);
      if (have < 4 + len) break;
      out.push({ type: b[s + 4], body: b.slice(s + 5, s + 4 + len) });
      this.start += 4 + len;
    }
    return out;
  }

  private append(chunk: Uint8Array): void {
    if (this.start === this.end) this.start = this.end = 0;
    if (this.end + chunk.length > this.buf.length) {
      const have = this.end - this.start;
      if (have + chunk.length > this.buf.length) {
        const next = new Uint8Array((have + chunk.length) * 2);
        next.set(this.buf.subarray(this.start, this.end));
        this.buf = next;
      } else this.buf.copyWithin(0, this.start, this.end);
      this.start = 0;
      this.end = have;
    }
    this.buf.set(chunk, this.end);
    this.end += chunk.length;
  }
}

/** Where each room's players, cars and people are in a positions frame's body; nothing decoded yet. */
export function decodePositions(body: Uint8Array): PositionsFrame {
  const v = new DataView(body.buffer, body.byteOffset, body.byteLength);
  const time = v.getFloat64(0, true);
  const n = v.getUint16(8, true);
  let o = 10;
  const rooms: RoomPositions[] = [];
  for (let i = 0; i < n; i++) {
    const id = v.getUint32(o, true);
    const age = v.getUint16(o + 4, true);
    const players = v.getUint16(o + 6, true);
    o += 8;
    const playersAt = o;
    o += players * PLAYER_BYTES;
    if (age === KEPT) {
      rooms.push({ id, age, players, playersAt, cars: 0, carsAt: o, people: 0, peopleAt: o });
      continue;
    }
    const cars = v.getUint16(o, true);
    o += 2;
    const carsAt = o;
    o += cars * RECORD;
    const people = v.getUint16(o, true);
    o += 2;
    const peopleAt = o;
    o += people * RECORD;
    rooms.push({ id, age, players, playersAt, cars, carsAt, people, peopleAt });
  }
  if (o !== body.byteLength) throw new Error(`a positions frame of ${body.byteLength} bytes said ${o}`);
  return { time, rooms, view: v };
}

export interface PlayerRecord {
  x: number;
  z: number;
  y: number;
  yaw: number;
  anim: number;
  car: number;
  ride: number;
}

export function readPlayer(v: DataView, at: number): PlayerRecord {
  return {
    x: v.getFloat32(at, true),
    z: v.getFloat32(at + 4, true),
    y: v.getFloat32(at + 8, true),
    yaw: v.getUint16(at + 12, true) * TURN,
    anim: v.getUint8(at + 14),
    car: v.getUint8(at + 15),
    ride: v.getInt16(at + 16, true),
  };
}

// --- Writing (the mock server and the tests) ------------------------------------------------------------------

/** One frame, head and all. */
export function frame(type: number, body: Uint8Array): Uint8Array {
  const out = new Uint8Array(5 + body.length);
  new DataView(out.buffer).setUint32(0, body.length + 1, true);
  out[4] = type;
  out.set(body, 5);
  return out;
}

export interface RoomWrite {
  id: number;
  age: number;
  players: PlayerRecord[];
  /** Records as x, y, heading (radians), speed; x NaN: hidden. Absent with age KEPT. */
  cars?: Float32Array;
  people?: Float32Array;
}

/** A positions frame's body. Cars and people are packed 4 floats a record: x, y, heading, speed. */
export function writePositions(time: number, rooms: RoomWrite[]): Uint8Array {
  let size = 10;
  for (const r of rooms) {
    size += 8 + r.players.length * PLAYER_BYTES;
    if (r.age !== KEPT) size += 4 + ((r.cars?.length ?? 0) / 4 + (r.people?.length ?? 0) / 4) * RECORD;
  }
  const out = new Uint8Array(size);
  const v = new DataView(out.buffer);
  v.setFloat64(0, time, true);
  v.setUint16(8, rooms.length, true);
  let o = 10;
  const records = (a: Float32Array | undefined) => {
    const n = (a?.length ?? 0) / 4;
    v.setUint16(o, n, true);
    o += 2;
    for (let i = 0; i < n; i++, o += RECORD) {
      const x = a![i * 4];
      if (Number.isNaN(x)) {
        v.setUint16(o, HIDDEN, false);
        v.setUint16(o + 2, HIDDEN, false);
        v.setUint16(o + 4, 0, false);
        v.setUint8(o + 6, 0);
        continue;
      }
      const h = a![i * 4 + 2];
      v.setUint16(o, Math.max(0, Math.min(65534, Math.round(x * 100))), false);
      v.setUint16(o + 2, Math.max(0, Math.min(65534, Math.round(a![i * 4 + 1] * 100))), false);
      v.setUint16(o + 4, Math.round((((h % (2 * Math.PI)) + 2 * Math.PI) % (2 * Math.PI)) / TURN) & 0xffff, false);
      v.setUint8(o + 6, Math.max(0, Math.min(255, Math.round(a![i * 4 + 3] * 40))));
    }
  };
  for (const r of rooms) {
    v.setUint32(o, r.id, true);
    v.setUint16(o + 4, r.age, true);
    v.setUint16(o + 6, r.players.length, true);
    o += 8;
    for (const p of r.players) {
      v.setFloat32(o, p.x, true);
      v.setFloat32(o + 4, p.z, true);
      v.setFloat32(o + 8, p.y, true);
      v.setUint16(o + 12, Math.round((((p.yaw % (2 * Math.PI)) + 2 * Math.PI) % (2 * Math.PI)) / TURN) & 0xffff, true);
      v.setUint8(o + 14, p.anim);
      v.setUint8(o + 15, p.car);
      v.setInt16(o + 16, p.ride, true);
      o += PLAYER_BYTES;
    }
    if (r.age === KEPT) continue;
    records(r.cars);
    records(r.people);
  }
  return out;
}
