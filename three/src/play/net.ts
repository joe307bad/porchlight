// Playing a character: the town's room (docs: reference/player-rooms), as the game joins it (Multiplayer.cs).
//
//   join     POST /mp/matchmake/joinOrCreate/city { town, width, height, character, tab, joinAt, follows, client,
//            arrive? }, then the WebSocket (the SDK acks the room's JOIN_ROOM, which the room waits 30 s for)
//   moves    every 33 ms while anything changes, for 300 ms after it stops, then once a second
//   spawn    where they were last time in this town (or null: the town's middle)
//   correct  snap there; moves sent before it carry an older epoch and are ignored
//   ping     pong, with the same t
//
// Moving into another room's ground (rooms.ts), the next room is joined with `arrive` (where they are, in its terms)
// while they go on moving; the old one is left once the new one has them. Traffic comes from the feed, as on the
// map, not from the room's world messages (which this doesn't follow).

import { Client, type Room } from '@colyseus/sdk';
import { isMock } from '../api.ts';
import { TAB } from './account.ts';
import type { RoomPlace } from './rooms.ts';

const SEND_MS = 33;
const SETTLE_MS = 300;
const HEARTBEAT_MS = 1000;

export interface Pose {
  /** In the county. */
  x: number;
  y: number;
  lift: number;
  yaw: number;
  anim: number;
  car: number;
  ride: string;
}

export type NetStatus =
  | { state: 'joining'; town: string }
  | { state: 'playing'; town: string }
  | { state: 'lost'; why: string; again: boolean };

export interface Spawn {
  at: { x: number; z: number; yaw: number } | null;
  unlocks: string[];
}

const WHY: Record<number, string> = {
  4100: 'Signed in somewhere else.',
  4101: 'Sent off by an admin.',
  4102: 'That character is being played on another device.',
};

/** How long a join may take before it's given up on (ms). */
const JOIN_TIMEOUT_MS = 20_000;

export class Net {
  onStatus: (s: NetStatus) => void = () => {};
  onSpawn: (place: RoomPlace, s: Spawn) => void = () => {};
  /** Snap here (county), from the room. */
  onCorrect: (x: number, y: number) => void = () => {};
  onNotice: (text: string) => void = () => {};
  /** The room's session id for us (the feed names players by it). */
  session = '';

  private readonly client = isMock() ? null : new Client(`${location.origin}/mp`);
  private room: Room | null = null;

  /** What a player in our room says they ride (the room's state): a driver's session, "train:<g>:<u>:<v>", or "". */
  rideOf(sid: string): string {
    const st = this.room?.state as { players?: { get(k: string): { ride?: string } | undefined } } | undefined;
    return st?.players?.get(sid)?.ride ?? '';
  }
  place: RoomPlace | null = null;
  private joining: RoomPlace | null = null;
  private joinAt = 0;
  private epoch = 0;
  private seq = 0;
  private lastKey = '';
  private changedAt = 0;
  private sentAt = 0;
  private gone = false;
  private readonly character: string;

  constructor(character: string) {
    this.character = character;
  }

  /** Into the room for `place`; `arrive`: where they are now, in the county (crossing in from next door). */
  async enter(place: RoomPlace, arrive?: Pose): Promise<void> {
    if (this.gone || this.joining?.key === place.key) return;
    this.joining = place;
    this.joinAt = Math.max(Date.now(), this.joinAt + 1);
    const first = !this.room;
    this.onStatus({ state: 'joining', town: place.town?.name ?? 'the county' });
    if (!this.client) {
      // ?mock=1: no server; in at once.
      await new Promise((r) => setTimeout(r, first ? 300 : 50));
      this.place = place;
      this.joining = null;
      this.session = 'mock-me';
      this.onStatus({ state: 'playing', town: place.town?.name ?? 'the county' });
      if (first) this.onSpawn(place, { at: null, unlocks: ['train'] });
      return;
    }
    const options: Record<string, unknown> = {
      town: place.key,
      width: place.width,
      height: place.height,
      character: this.character,
      tab: TAB,
      joinAt: this.joinAt,
      follows: 1,
      client: { platform: 'web-three', os: navigator.platform, device: navigator.userAgent.slice(0, 120), screen: `${screen.width}x${screen.height}`, cores: navigator.hardwareConcurrency },
    };
    if (arrive) options.arrive = { x: round(arrive.x - place.ox), y: round(arrive.lift), z: round(arrive.y - place.oy), yaw: arrive.yaw };
    let room: Room;
    try {
      // The SDK can leave a join hanging when its socket's closed under it (4002): given up on after a while.
      const join = this.client.joinOrCreate('city', options);
      let timer = 0;
      try {
        room = await Promise.race([
          join,
          new Promise<never>((_, fail) => {
            timer = window.setTimeout(() => {
              // Too late: if it ever lands, it's left at once.
              void join.then((r) => r.leave(true), () => {});
              fail(new Error('The town took too long to answer.'));
            }, JOIN_TIMEOUT_MS);
          }),
        ]);
      } finally {
        clearTimeout(timer);
      }
    } catch (err) {
      if (this.joining?.key !== place.key) return;
      this.joining = null;
      const e = err as { code?: number; message?: string };
      this.onStatus({ state: 'lost', why: e.message || 'Could not join the town.', again: e.code !== 4102 && e.code !== 403 && e.code !== 404 });
      return;
    }
    if (this.gone || this.joining?.key !== place.key) {
      room.leave(true);
      return;
    }
    const old = this.room;
    this.room = room;
    this.place = place;
    this.joining = null;
    this.session = room.sessionId;
    this.epoch = 0;
    this.lastKey = '';
    room.onMessage('spawn', (s: Spawn) => this.onSpawn(place, s));
    room.onMessage('correct', (c: { x: number; z: number; epoch: number }) => {
      this.epoch = c.epoch;
      this.lastKey = '';
      this.onCorrect(place.ox + c.x, place.oy + c.z);
    });
    room.onMessage('ping', (p: unknown) => room.send('pong', p));
    room.onMessage('notice', (n: { text: string }) => this.onNotice(n.text));
    room.onMessage('town-rebuilding', (m: { name: string; seconds: number }) => this.onNotice(`${m.name}'s streets are changing: moving you in ${m.seconds} s.`));
    room.onMessage('goto', (g: { label?: string; how?: string }) => this.onNotice(g.how === 'transport' ? `Taken to ${g.label ?? 'a spot'}` : `Directions to ${g.label ?? 'a spot'} (follow the map)`));
    // What this doesn't use: the room's traffic (the feed has it), the minimap's dots, and the rest.
    for (const m of ['dots', 'world', 'world_delta', 'unlocks', 'asked', 'answered', 'perf']) room.onMessage(m, () => {});
    room.onLeave((code: number) => {
      if (this.room !== room || this.gone) return;
      this.room = null;
      const why = WHY[code] ?? `Lost the town (${code}).`;
      this.onStatus({ state: 'lost', why, again: !(code in WHY) });
    });
    this.onStatus({ state: 'playing', town: place.town?.name ?? 'the county' });
    old?.leave(true);
  }

  /** Whether a room is joined (and not on the way to another). */
  get ready(): boolean {
    return !!this.room && !this.joining;
  }

  get switching(): boolean {
    return !!this.joining;
  }

  /** Each frame: a move, if it's time (and something changed, or it's settling, or a heartbeat's due). */
  tick(now: number, p: Pose): void {
    const room = this.room, place = this.place;
    if (!room || !place || this.joining) return;
    if (now - this.sentAt < SEND_MS) return;
    const x = p.x - place.ox, z = p.y - place.oy;
    const key = `${x.toFixed(3)},${p.lift.toFixed(3)},${z.toFixed(3)},${p.yaw.toFixed(2)},${p.anim},${p.car},${p.ride}`;
    if (key !== this.lastKey) {
      this.lastKey = key;
      this.changedAt = now;
    } else if (now - this.changedAt > SETTLE_MS && now - this.sentAt < HEARTBEAT_MS) return;
    this.sentAt = now;
    this.seq = (this.seq + 1) & 0xffff;
    room.send('move', { seq: this.seq, t: Math.floor(now) >>> 0, epoch: this.epoch, x, y: p.lift, z, yaw: p.yaw, anim: p.anim, car: p.car, ride: p.ride });
  }

  /** Got into a parked ("p3") or traffic ("t12") car. */
  take(car: string): void {
    this.room?.send('take', { car });
  }

  leave(): void {
    this.gone = true;
    this.room?.leave(true);
    this.room = null;
  }
}

const round = (v: number) => Math.round(v * 100) / 100;
