// Playing: the body, the train, the room, and the camera behind them, stepped once a frame by the map's view.
//
// What the player can do, as in the game: walk, run, sprint and jump; get into a car beside them (a traffic car, or the
// one they left parked) and drive it, or into a player's car as their passenger; board the County Loop where a train
// stands at a station with its doors open (with All aboard), ride it from town to town, and step off at a station.
// Crossing into another room's ground joins that room (net.ts). Everything else (traffic, other players) is the feed's.

import type { CountyMap } from '../api.ts';
import type { RoomView, World } from '../world.ts';
import type { Character } from './account.ts';
import { Body, FOOT_RADIUS, RUN, type Input } from './body.ts';
import { Net, type NetStatus, type Pose, type Spawn } from './net.ts';
import { Rooms, type RoomPlace } from './rooms.ts';
import { ICON, Roads, formatDistance, progress, type Way } from './route.ts';
import { MID_U, MID_V, Trains, type Aboard } from './train.ts';

/** How near a car's middle to be to get in (tiles; the game's CAR_REACH is 1, from its side). */
const CAR_REACH = 1.2;
/** Settled this long on another room's ground before it's joined (ms; at once aboard a train). */
const ROOM_SETTLE_MS = 400;
const KMH = 14.4;

export interface Hud {
  mode: Body['mode'];
  town: string;
  status: NetStatus;
  kmh: number;
  /** What the action buttons would do now. */
  car: 'in' | 'out' | 'ride' | null;
  train: 'board' | 'off' | 'locked' | null;
  notice: string | null;
  /** The way to your waypoint: the next step, how far to it, and how far in all. */
  directions: { icon: string; text: string; in: string; left: string; then: string | null } | null;
}

/** How near your waypoint counts as there (tiles): on foot (ExploreView's WAYPOINT_REACHED), and in a car. */
const REACHED = 1.5, REACHED_DRIVING = 5;
/** Off the way by more than this (tiles) for OFF_FOR ms, it's found again (no sooner than AGAIN ms after the last). */
const OFF = 8, OFF_FOR = 1500, AGAIN = 3000;

export interface Camera {
  /** Which way it looks (0 looks +y), how far down (radians), how far behind (tiles). */
  yaw: number;
  pitch: number;
  dist: number;
}

export class Game {
  readonly body: Body;
  readonly net: Net;
  readonly rooms: Rooms;
  readonly trains: Trains | null;
  readonly input: Input = { x: 0, y: 0, sprint: false, jump: false };
  readonly cam: Camera = { yaw: 0, pitch: (17 * Math.PI) / 180, dist: 2.4 };
  /** How much further out (over 1) or closer in (under) than usual the player has put the camera. */
  zoom = 1;
  /** Until when the camera stays where the player turned it (performance.now()). */
  turnedUntil = 0;
  aboard: Aboard | null = null;
  /** The player whose car they ride in (their feed session id). */
  ridingWith: string | null = null;
  /** The traffic car taken (its room and slot): hidden from the feed's traffic while it's ours. */
  taken: { key: string; slot: number } | null = null;
  /** Where they left the car they drove, to get back into. */
  parked: { x: number; y: number; heading: number } | null = null;
  readonly character: Character;
  readonly world: World;
  private unlocks: string[] = [];
  private spawned = false;
  private otherRoom: { key: string; since: number } | null = null;
  private roomCheckAt = 0;
  private status: NetStatus = { state: 'joining', town: '' };
  private notice: { text: string; until: number } | null = null;
  private hud: Hud;
  /** Where you've asked the way to (a click on the big map), the way there, and how far along it you are. */
  waypoint: { x: number; y: number } | null = null;
  way: Way | null = null;
  /** Goes up each time the way changes (for what draws it). */
  wayVersion = 0;
  private wayAt = { i: 0, along: 0 };
  private roads: Roads | null = null;
  private routedAt = 0;
  private offSince = 0;
  private wayCheckAt = 0;

  constructor(map: CountyMap, world: World, character: Character, account: string) {
    this.character = character;
    this.world = world;
    this.body = new Body(map);
    this.rooms = new Rooms(map, account);
    this.trains = map.rail && map.rail.trains.length ? new Trains(map.rail) : null;
    this.net = new Net(character.id);
    this.net.onStatus = (s) => (this.status = s);
    this.net.onSpawn = (place, s) => this.spawn(place, s);
    this.net.onCorrect = (x, y) => {
      if (this.body.mode === 'train' || this.body.mode === 'passenger') return;
      if (this.body.mode === 'car') {
        this.body.x = x;
        this.body.y = y;
        this.body.speed = 0;
      } else this.body.place(x, y);
    };
    this.net.onNotice = (text) => this.say(text);
    this.hud = this.readHud();
  }

  /** Into the game: their home town (or where they're playing). */
  start(): void {
    const key = this.character.town ?? this.character.home?.townKey;
    const place = key ? this.rooms.byKey(key) : this.rooms.place(this.rooms.map.towns.find((t) => !t.private) ?? null);
    void this.net.enter(place);
  }

  stop(): void {
    this.net.leave();
  }

  /** After losing the room: back into the one they were in (or their home). */
  retry(): void {
    const place = this.net.place ?? this.rooms.byKey(this.character.town ?? this.character.home?.townKey ?? '');
    void this.net.enter(place, this.spawned ? this.pose() : undefined);
  }

  /** Show the way to (x, y) in the county: along the streets and highways, step by step. */
  setWaypoint(x: number, y: number): void {
    this.waypoint = { x, y };
    this.route();
  }

  clearWaypoint(): void {
    this.waypoint = null;
    this.way = null;
    this.wayVersion++;
  }

  private route(): void {
    const w = this.waypoint;
    if (!w) return;
    const b = this.body;
    this.roads ??= new Roads(this.rooms.map);
    // No streets to go by (or none joined up): straight there.
    this.way = this.roads.way(b.x, b.y, w.x, w.y) ?? {
      points: [b.x, b.y, w.x, w.y],
      along: [0, Math.hypot(w.x - b.x, w.y - b.y)],
      length: Math.hypot(w.x - b.x, w.y - b.y),
      steps: [{ kind: 'arrive', text: 'Head for your waypoint', at: Math.hypot(w.x - b.x, w.y - b.y) }],
    };
    this.wayAt = { i: 0, along: 0 };
    this.routedAt = performance.now();
    this.offSince = 0;
    this.wayVersion++;
  }

  /** Along the way, four times a second: there yet, or gone off it (found again, if for a while). */
  private followWay(now: number): void {
    const w = this.waypoint, way = this.way;
    if (!w || !way || now - this.wayCheckAt < 250) return;
    this.wayCheckAt = now;
    const b = this.body;
    const driving = b.mode === 'car' || b.mode === 'passenger';
    if (Math.hypot(b.x - w.x, b.y - w.y) < (driving ? REACHED_DRIVING : REACHED)) {
      this.clearWaypoint();
      this.say("You've reached your waypoint");
      return;
    }
    const p = progress(way, b.x, b.y, this.wayAt.i);
    this.wayAt = { i: p.i, along: p.along };
    // Aboard a train it's the train's way, not the streets': found again once you're off.
    if (p.off < OFF || b.mode === 'train') this.offSince = 0;
    else if (!this.offSince) this.offSince = now;
    else if (now - this.offSince > OFF_FOR && now - this.routedAt > AGAIN) this.route();
  }

  /** The point along the way you're past (an index into its points): what's behind needn't be drawn. */
  get wayFrom(): number {
    return this.wayAt.i;
  }

  private readDirections(): Hud['directions'] {
    const way = this.way;
    if (!way) return null;
    const along = this.wayAt.along;
    const k = way.steps.findIndex((s) => s.at > along + 1 || s.kind === 'arrive');
    const step = way.steps[Math.max(0, along < 1 ? 0 : k)];
    const after = way.steps[way.steps.indexOf(step) + 1];
    return {
      icon: ICON[step.kind],
      text: step.text,
      in: (step.kind === 'start' && along < 1) || step.kind === 'arrive' ? '' : formatDistance(step.at - along),
      left: formatDistance(way.length - along) || 'here',
      then: after && after.at - step.at < 40 ? after.text : null,
    };
  }

  get ready(): boolean {
    return this.spawned;
  }

  private say(text: string): void {
    this.notice = { text, until: performance.now() + 4000 };
  }

  private spawn(place: RoomPlace, s: Spawn): void {
    this.unlocks = s.unlocks ?? [];
    this.body.fastSprint = this.unlocks.includes('sprint');
    if (this.spawned) return;
    const b = this.body;
    let x: number, y: number, yaw = 0;
    const house = this.character.home?.house;
    if (house && this.character.home && place.town && sameKey(this.character.home.townKey, place.key)) {
      x = place.ox + house.x + 0.5;
      y = place.oy + house.y + 0.5;
    } else if (s.at) {
      x = place.ox + s.at.x;
      y = place.oy + s.at.z;
      yaw = s.at.yaw;
    } else {
      // The town's middle, on its nearest road (facing along it): a random step off it, as the game does.
      [x, y, yaw] = roadNear(place);
      const a = Math.random() * Math.PI * 2, r = 0.2 + Math.random() * 0.5;
      x += Math.cos(a) * r;
      y += Math.sin(a) * r;
    }
    const [sx, sy] = b.standableNear(x, y);
    b.place(sx, sy, yaw);
    this.cam.yaw = yaw;
    this.spawned = true;
  }

  /** The car or the train button. */
  action(what: 'car' | 'train'): void {
    if (!this.spawned) return;
    const b = this.body;
    const now = Date.now();
    if (what === 'train') {
      if (b.mode === 'train' && this.aboard && this.trains?.doorsOpen(this.aboard.k, now)) {
        const at = this.trains.stepOff(this.aboard.k, now, this.aboard.u);
        if (at) this.offTrain(at[0], at[1]);
        return;
      }
      if (b.mode !== 'foot' || !this.trains) return;
      if (!this.unlocks.includes('train')) return this.say("The County Loop's doors open for those with All aboard.");
      const a = this.trains.boardable(b.x, b.y, now);
      if (a) this.onTrain(a);
      return;
    }
    if (b.mode === 'car') {
      this.parked = { x: b.x, y: b.y, heading: b.heading };
      b.getOut();
      return;
    }
    if (b.mode === 'passenger') {
      this.ridingWith = null;
      b.heading = Math.atan2(Math.cos(b.yaw), Math.sin(b.yaw));
      b.mode = 'car'; // to step out beside it
      b.getOut();
      return;
    }
    if (b.mode !== 'foot') return;
    const near = this.nearestCar();
    if (!near) return;
    if (near.kind === 'parked') {
      b.drive(near.x, near.y, near.heading, 0);
      this.parked = null;
    } else if (near.kind === 'traffic') {
      b.drive(near.x, near.y, near.heading, near.speed);
      this.taken = { key: near.key, slot: near.slot };
      this.net.take(`t${near.slot}`);
    } else {
      this.ridingWith = near.sid;
      b.mode = 'passenger';
    }
  }

  /** The car nearest them that they could get into: their own left parked, a traffic car, or a player's (as passenger). */
  private nearestCar():
    | { kind: 'parked'; x: number; y: number; heading: number; d: number }
    | { kind: 'traffic'; key: string; slot: number; x: number; y: number; heading: number; speed: number; d: number }
    | { kind: 'player'; sid: string; d: number }
    | null {
    const b = this.body;
    let best: ReturnType<Game['nearestCar']> = null;
    if (this.parked) {
      const d = Math.hypot(this.parked.x - b.x, this.parked.y - b.y);
      if (d < CAR_REACH) best = { kind: 'parked', ...this.parked, d };
    }
    const room = this.currentRoom();
    if (room) {
      const l = room.cars;
      for (let i = 0; i < l.n; i++) {
        if (!l.shown[i]) continue;
        const d = Math.hypot(l.x[i] - b.x, l.y[i] - b.y);
        if (d < CAR_REACH && (!best || d < best.d)) best = { kind: 'traffic', key: room.meta.key, slot: i, x: l.x[i], y: l.y[i], heading: l.h[i], speed: l.ts[i], d };
      }
    }
    for (const p of this.world.players()) {
      if (!p.seen || p.car <= 0 || p.sid === this.net.session || p.id === this.character.id) continue;
      const d = Math.hypot(p.x - b.x, p.y - b.y);
      if (d < CAR_REACH && (!best || d < best.d)) best = { kind: 'player', sid: p.sid, d };
    }
    return best;
  }

  private currentRoom(): RoomView | null {
    const key = this.net.place?.key;
    if (!key) return null;
    return this.world.order.find((r) => r.meta.key === key) ?? null;
  }

  /** One frame: move, keep to the right room, tell it where we are, and aim the camera. */
  step(now: number, dt: number): void {
    if (!this.spawned) return;
    const b = this.body;
    const ms = Date.now();
    if (b.mode === 'train' && this.aboard && this.trains) this.stepAboard(this.aboard, this.trains, ms, dt);
    else if (b.mode === 'passenger') {
      const driver = this.world.players().find((p) => p.sid === this.ridingWith);
      if (!driver || !driver.seen || driver.car <= 0) {
        // They've got out (or gone): so do we.
        this.ridingWith = null;
        b.heading = Math.atan2(Math.cos(b.yaw), Math.sin(b.yaw));
        b.mode = 'car';
        b.getOut();
      } else {
        b.x = driver.x;
        b.y = driver.y;
        b.yaw = driver.yaw;
      }
    } else {
      b.step(dt, this.input, this.cam.yaw);
      // Walked into an open doorway of a standing train (with All aboard): aboard, as the game has it.
      if (b.mode === 'foot' && this.trains && this.unlocks.includes('train')) {
        const a = this.trains.walkedIn(b.x, b.y, ms);
        if (a) this.onTrain(a);
      }
    }

    // The taken car is ours now: not drawn in the traffic as well.
    if (this.taken) {
      const r = this.world.order.find((x) => x.meta.key === this.taken!.key);
      if (r && this.taken.slot < r.cars.n) r.cars.shown[this.taken.slot] = 0;
      if (b.mode !== 'car' && !this.parked) this.taken = null;
    }

    this.keepToRoom(now);
    this.net.tick(now, this.pose());
    this.aim(now, dt);
    this.followWay(now);
    if (now - this.hudAt > 200) {
      this.hudAt = now;
      this.hud = this.readHud();
    }
  }

  private hudAt = 0;
  private trainSpeed = 0;
  private wasAt: [number, number] = [0, 0];

  /** Where someone in our room is aboard a train now, from their ride tag (as the game's Trains.Remote has it), or null. */
  aboardOf(sid: string, ms: number): { x: number; y: number; yaw: number } | null {
    if (!this.trains) return null;
    const t = Trains.parse(this.net.rideOf(sid));
    if (!t || t.k >= this.trains.rail.trains.length) return null;
    const p = this.trains.pose(t.k, ms, t.u, t.v);
    if (!p) return null;
    // Facing the way the train goes (Train.Heading): they walk about, but the tag doesn't say which way they face.
    return { x: p[0], y: p[1], yaw: Math.atan2(Math.cos(p[2]), Math.sin(p[2])) };
  }

  private onTrain(a: Aboard): void {
    const b = this.body;
    this.aboard = a;
    b.mode = 'train';
    b.lift = 0;
    b.vx = b.vy = 0;
    this.wasAt = [b.x, b.y];
    this.trainSpeed = 0;
    this.say('All aboard');
  }

  private offTrain(x: number, y: number): void {
    const b = this.body;
    const [px, py] = b.standableNear(x, y);
    b.mode = 'foot';
    b.place(px, py, b.yaw);
    b.vx = b.vy = 0;
    this.aboard = null;
    this.otherRoom = null;
  }

  /**
   * A frame aboard: walking about in the train's terms (its walls and benches round them, its left doors open at a
   * station), then where that is in the world, from where the train is (RailRide.Step, World, Heading).
   */
  private stepAboard(a: Aboard, trains: Trains, ms: number, dt: number): void {
    const b = this.body;
    const f = trains.facing(a.k, ms, a.u);
    if (!f) return;
    const [fx, fy] = f;
    // The camera's way in the train's terms: u along the way it faces, v to its right.
    const cx = Math.sin(this.cam.yaw), cy = Math.cos(this.cam.yaw);
    const camLocal = Math.atan2(cx * fx + cy * fy, -cx * fy + cy * fx);
    const open = trains.doorsOpen(a.k, ms) && this.unlocks.includes('train');
    b.x = a.u;
    b.y = a.v;
    b.yaw = a.yaw;
    b.vx = a.vu;
    b.vy = a.vv;
    b.stepWithin(dt, this.input, camLocal, (u, v) => trains.walkable(u, v, FOOT_RADIUS, open));
    a.u = b.x;
    a.v = b.y;
    a.yaw = b.yaw;
    a.vu = b.vx;
    a.vv = b.vy;
    if (!open) Trains.inside(a);
    if (open && Trains.steppedOff(a.v)) {
      const w = trains.pose(a.k, ms, a.u, a.v - 0.15);
      const su = Math.sin(a.yaw), sv = Math.cos(a.yaw);
      b.yaw = Math.atan2(fx * su - fy * sv, fy * su + fx * sv);
      if (w) {
        b.x = w[0];
        b.y = w[1];
        this.offTrain(w[0], w[1]);
        return;
      }
    }
    const p = trains.pose(a.k, ms, a.u, a.v);
    if (!p) return;
    b.x = p[0];
    b.y = p[1];
    b.heading = p[2];
    // Their facing from the train's terms to the world's.
    const su = Math.sin(a.yaw), sv = Math.cos(a.yaw);
    b.yaw = Math.atan2(fx * su - fy * sv, fy * su + fx * sv);
    // The train's speed, for the HUD (their own walking aside): how far the middle of their carriage went.
    const mid = trains.pose(a.k, ms, MID_U, MID_V);
    if (mid) {
      const moved = Math.hypot(mid[0] - this.wasAt[0], mid[1] - this.wasAt[1]);
      if (dt > 0 && moved < 3) this.trainSpeed += (moved / dt - this.trainSpeed) * Math.min(1, dt * 4);
      this.wasAt = [mid[0], mid[1]];
    }
  }

  pose(): Pose {
    const b = this.body;
    return {
      x: b.x,
      y: b.y,
      lift: b.lift,
      yaw: b.yaw,
      anim: b.mode === 'train' ? (b.pace > 2.5 ? 2 : b.pace > 0.05 ? 1 : 0) : b.anim,
      car: b.mode === 'car' ? 1 : 0,
      ride: b.mode === 'train' && this.aboard ? Trains.ride(this.aboard) : b.mode === 'passenger' ? (this.ridingWith ?? '') : '',
    };
  }

  /** Moving onto another room's ground: that room, once settled there (at once aboard a train). */
  private keepToRoom(now: number): void {
    if (now - this.roomCheckAt < 100) return;
    this.roomCheckAt = now;
    const here = this.net.place;
    if (!here || this.net.switching) return;
    const at = this.rooms.at(this.body.x, this.body.y);
    if (at.key === here.key) {
      this.otherRoom = null;
      return;
    }
    if (!this.otherRoom || this.otherRoom.key !== at.key) this.otherRoom = { key: at.key, since: now };
    if (this.body.mode === 'train' || now - this.otherRoom.since >= ROOM_SETTLE_MS) {
      this.otherRoom = null;
      void this.net.enter(at, this.pose());
    }
  }

  /** The camera behind them: swung round as they run or drive, unless the player's turned it lately. */
  private aim(now: number, dt: number): void {
    const b = this.body;
    const c = this.cam;
    // The game's chase: 2.4 tiles behind on foot, 1.7 times that in a car; further back on the train, to see it.
    const want = b.mode === 'train' ? 9 : b.mode === 'car' || b.mode === 'passenger' ? 4.1 : 2.4;
    c.dist += (want * this.zoom - c.dist) * Math.min(1, dt * 3);
    if (now < this.turnedUntil) return;
    const facing = b.yaw;
    let d = facing - c.yaw;
    d -= Math.round(d / (2 * Math.PI)) * 2 * Math.PI;
    let rate = 0;
    if (b.mode === 'car' || b.mode === 'passenger' || b.mode === 'train') rate = 3.5;
    else if (b.pace >= 2) rate = 1.6;
    else if (b.pace > 0.05) rate = 2 * Math.max(0, Math.cos(d)) * Math.min(1, b.pace / RUN);
    c.yaw += d * Math.min(1, rate * dt);
  }

  readHud(): Hud {
    const b = this.body;
    const ms = Date.now();
    let car: Hud['car'] = null;
    if (b.mode === 'car' || b.mode === 'passenger') car = 'out';
    else if (b.mode === 'foot') {
      const n = this.spawned ? this.nearestCar() : null;
      car = n ? (n.kind === 'player' ? 'ride' : 'in') : null;
    }
    let train: Hud['train'] = null;
    if (this.trains) {
      if (b.mode === 'train' && this.aboard) train = this.trains.doorsOpen(this.aboard.k, ms) ? 'off' : null;
      else if (b.mode === 'foot' && this.spawned && this.trains.boardable(b.x, b.y, ms)) train = this.unlocks.includes('train') ? 'board' : 'locked';
    }
    const notice = this.notice && performance.now() < this.notice.until ? this.notice.text : null;
    return {
      mode: b.mode,
      town: this.net.place?.town?.name ?? 'the county',
      status: this.status,
      kmh: Math.round((b.mode === 'train' ? this.trainSpeed : b.pace) * KMH),
      car,
      train,
      notice,
      directions: this.readDirections(),
    };
  }

  get hudNow(): Hud {
    return this.hud;
  }
}

const sameKey = (a: string, b: string) => a.replace(/(^|&)rev=\d+/, '') === b.replace(/(^|&)rev=\d+/, '');

/** The point on a town's streets nearest its middle (the game spawns there when it knows nothing better). */
function roadNear(place: RoomPlace): [number, number, number] {
  const t = place.town;
  const cx = place.ox + place.width / 2, cy = place.oy + place.height / 2;
  if (!t?.roads) return [cx, cy, 0];
  let best: [number, number, number] = [cx, cy, 0];
  let bestD = Infinity;
  for (const r of t.roads) {
    for (let i = 2; i + 3 < r.length; i += 2) {
      const x = place.ox + r[i], y = place.oy + r[i + 1];
      const d = Math.hypot(x - cx, y - cy);
      if (d < bestD) {
        bestD = d;
        best = [x, y, Math.atan2(r[i + 2] - r[i], r[i + 3] - r[i + 1])];
      }
    }
  }
  return best;
}
