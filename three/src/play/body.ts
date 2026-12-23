// The player's body: on foot and at the wheel, with the game's own numbers (Shared/Explore/Actors.cs, Driving.cs;
// see play/README in three/README.md). Everything is in county tiles: x east, y south, `lift` off the ground. A
// heading on foot (`yaw`) faces (sin yaw, cos yaw), as the game's characters do; a car's (`heading`) faces
// (cos h, sin h), as the traffic's records do. Nothing here allocates: it runs every frame.

import type { CountyMap, Town } from '../api.ts';
import { buildingIndexAt } from '../geo.ts';

// On foot (Actors.cs).
export const RUN = 3.4;
const WALK_SHARE = 0.45;
const SPRINT = 1.8;
const FAST_SPRINT = 2.4;
const ACCEL = 14;
const BRAKE = 22;
const AIR_ACCEL = 4;
const GRAVITY_HELD = 5.5;
const GRAVITY_LET_GO = 14;
const GRAVITY_FALL = 8.5;
const JUMP_BUFFER = 0.15;
export const FOOT_RADIUS = 0.1;

// At the wheel (Driving.cs).
const TOP = 5.2;
const REVERSE = 1.6;
const CAR_ACCEL = 3.2;
const CAR_BRAKE = 16;
const DRAG = 1.4;
const BOOST_TOP = 3.4;
const BOOST_ACCEL = 3.0;
/** The car's box for bumping into buildings: half its length and width (the game's is 0.5 by 0.22). */
export const CAR_HALF_LENGTH = 0.55;
export const CAR_HALF_WIDTH = 0.26;

export interface Input {
  /** The stick or keys: x right, y forward (from the camera), each -1..1. */
  x: number;
  y: number;
  sprint: boolean;
  /** Held (a jump on foot; the brake at the wheel). */
  jump: boolean;
}

export type Mode = 'foot' | 'car' | 'passenger' | 'train';

export class Body {
  mode: Mode = 'foot';
  x = 0;
  y = 0;
  lift = 0;
  /** On foot: which way they face (0 faces +y). */
  yaw = 0;
  vx = 0;
  vy = 0;
  private vz = 0;
  private grounded = true;
  private jumpWanted = 0;
  private jumpWas = false;
  /** At the wheel: heading (faces cos, sin), speed (tiles a second, negative in reverse), the wheel (-1..1). */
  heading = 0;
  speed = 0;
  private wheel = 0;
  fastSprint = false;
  private readonly towns: Town[];
  private readonly bounds: { x0: number; y0: number; x1: number; y1: number };

  constructor(map: CountyMap) {
    this.towns = map.towns;
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const b of [...map.towns, ...map.spaces]) {
      x0 = Math.min(x0, b.x0);
      y0 = Math.min(y0, b.y0);
      x1 = Math.max(x1, b.x0 + b.width);
      y1 = Math.max(y1, b.y0 + b.height);
    }
    const pad = 140; // the countryside and highways between and around the towns
    this.bounds = { x0: x0 - pad, y0: y0 - pad, x1: x1 + pad, y1: y1 + pad };
  }

  /** How fast they're going, either way. */
  /** Going up (tiles a second; negative falling). */
  get rise(): number {
    return this.vz;
  }

  get pace(): number {
    return this.mode === 'car' ? Math.abs(this.speed) : Math.hypot(this.vx, this.vy);
  }

  /** The game's anim for a move (Multiplayer.cs): ride 5, at the wheel 4, in the air 3, running 2, walking 1. */
  get anim(): number {
    if (this.mode === 'passenger') return 5;
    if (this.mode === 'car') return 4;
    if (this.lift > 0) return 3;
    const v = this.pace;
    return v > 2.5 ? 2 : v > 0.05 ? 1 : 0;
  }

  /** Is anything solid at (x, y) in the county: a building, or off the county's ground. */
  solid(x: number, y: number): boolean {
    const b = this.bounds;
    if (x < b.x0 || y < b.y0 || x > b.x1 || y > b.y1) return true;
    for (const t of this.towns) {
      if (x < t.x0 || y < t.y0 || x >= t.x0 + t.width || y >= t.y0 + t.height) continue;
      return buildingIndexAt(t, x - t.x0, y - t.y0) >= 0;
    }
    return false;
  }

  /** Room for someone standing at (x, y): their middle and four points round them. */
  standable(x: number, y: number): boolean {
    const r = FOOT_RADIUS;
    return !this.solid(x, y) && !this.solid(x + r, y) && !this.solid(x - r, y) && !this.solid(x, y + r) && !this.solid(x, y - r);
  }

  /** The nearest spot someone can stand near (x, y), looking further out a ring at a time. */
  standableNear(x: number, y: number): [number, number] {
    if (this.standable(x, y)) return [x, y];
    for (let r = 0.5; r <= 30; r += 0.5) {
      const n = Math.max(8, Math.round(r * 8));
      for (let k = 0; k < n; k++) {
        const a = (k / n) * Math.PI * 2;
        const px = x + Math.cos(a) * r, py = y + Math.sin(a) * r;
        if (this.standable(px, py)) return [px, py];
      }
    }
    return [x, y];
  }

  /** Room for the car at (x, y) facing h: eight points round its box. */
  private carFits(x: number, y: number, h: number): boolean {
    const c = Math.cos(h), s = Math.sin(h);
    const L = CAR_HALF_LENGTH, W = CAR_HALF_WIDTH;
    for (let i = -1; i <= 1; i++)
      for (let j = -1; j <= 1; j += 2) {
        if (i === 0 && j === 1) continue;
        const along = i * L, across = j * W;
        if (this.solid(x + c * along - s * across, y + s * along + c * across)) return false;
      }
    return !this.solid(x + c * L, y + s * L) && !this.solid(x - c * L, y - s * L);
  }

  place(x: number, y: number, yaw = this.yaw): void {
    this.x = x;
    this.y = y;
    this.yaw = yaw;
    this.vx = this.vy = this.vz = 0;
    this.lift = 0;
    this.grounded = true;
  }

  /** Into a car at its spot and heading, at its speed (at most a crawl: the game takes over a moving car gently). */
  drive(x: number, y: number, heading: number, speed: number): void {
    this.mode = 'car';
    this.x = x;
    this.y = y;
    this.heading = heading;
    this.speed = Math.min(speed, 1);
    this.wheel = 0;
    this.lift = 0;
  }

  /** Out of the car: beside it, else behind or in front, else wherever's nearest (Driving.cs ExitSpot). */
  getOut(): void {
    const c = Math.cos(this.heading), s = Math.sin(this.heading);
    const beside = CAR_HALF_WIDTH + 0.28, ends = CAR_HALF_LENGTH + 0.28;
    const spots: [number, number][] = [
      [0, beside],
      [0, -beside],
      [-ends, 0],
      [ends, 0],
      [0, 0.9],
      [0, -0.9],
    ];
    let at: [number, number] | null = null;
    for (const [along, across] of spots) {
      const px = this.x + c * along - s * across, py = this.y + s * along + c * across;
      if (this.standable(px, py)) {
        at = [px, py];
        break;
      }
    }
    at ??= this.standableNear(this.x, this.y);
    this.mode = 'foot';
    // Facing the way the car faced.
    this.place(at[0], at[1], Math.atan2(c, s));
    this.speed = 0;
  }

  /** On foot or at the wheel, for one frame. `camYaw`: which way the camera looks (0 looks +y). */
  step(dt: number, input: Input, camYaw: number): void {
    if (this.mode === 'car') this.stepCar(dt, input);
    else if (this.mode === 'foot') this.stepFoot(dt, input, camYaw);
  }

  /** Where a step may go: the county's ground, or (aboard) the carriage's floor. */
  private fits: (x: number, y: number) => boolean = (x, y) => this.standable(x, y);
  private readonly ground = this.fits;

  /**
   * A step on foot somewhere else's terms (aboard a train: x, y, yaw and the velocity are the train's u and v, set by
   * the caller before and read back after), with `fits` saying where they may stand. No jumping there.
   */
  stepWithin(dt: number, input: Input, camYaw: number, fits: (x: number, y: number) => boolean): void {
    this.fits = fits;
    const jump = input.jump;
    input.jump = false;
    this.stepFoot(dt, input, camYaw);
    input.jump = jump;
    this.fits = this.ground;
    this.lift = 0;
  }

  private stepFoot(dt: number, input: Input, camYaw: number): void {
    // Where the stick points, from the camera: forward is the way it looks, right is to its right.
    const fx = Math.sin(camYaw), fy = Math.cos(camYaw);
    let dx = fx * input.y - fy * input.x;
    let dy = fy * input.y + fx * input.x;
    const push = Math.min(1, Math.hypot(input.x, input.y));
    let target = 0;
    if (push > 0.05) {
      const n = Math.hypot(dx, dy) || 1;
      dx /= n;
      dy /= n;
      // Up to 0.6 of the way it walks, from 0.9 it runs, between them it eases (the game's stick).
      const t = Math.max(0, Math.min(1, (push - 0.6) / 0.3));
      const pace = WALK_SHARE + (1 - WALK_SHARE) * t * t * (3 - 2 * t);
      target = RUN * pace * (input.sprint ? (this.fastSprint ? FAST_SPRINT : SPRINT) : 1);
      this.yaw = Math.atan2(dx, dy);
    }
    const tx = dx * target, ty = dy * target;
    const rate = !this.grounded ? AIR_ACCEL : target * target >= this.vx * this.vx + this.vy * this.vy ? ACCEL : BRAKE;
    let ex = tx - this.vx, ey = ty - this.vy;
    const e = Math.hypot(ex, ey);
    const most = rate * dt;
    if (e > most) {
      ex *= most / e;
      ey *= most / e;
    }
    this.vx += ex;
    this.vy += ey;

    // The jump (held for a higher one), with a moment's grace for a press just before landing.
    if (input.jump && !this.jumpWas) this.jumpWanted = JUMP_BUFFER;
    this.jumpWas = input.jump;
    this.jumpWanted = Math.max(0, this.jumpWanted - dt);
    if (this.grounded && this.jumpWanted > 0) {
      this.vz = 1.5 + 0.06 * Math.hypot(this.vx, this.vy);
      this.grounded = false;
      this.jumpWanted = 0;
    }
    if (!this.grounded) {
      this.vz -= (this.vz > 0 ? (input.jump ? GRAVITY_HELD : GRAVITY_LET_GO) : GRAVITY_FALL) * dt;
      this.lift += this.vz * dt;
      if (this.lift <= 0) {
        this.lift = 0;
        this.vz = 0;
        this.grounded = true;
      }
    }

    // The step, then each way alone: sliding along a wall rather than stopping at it.
    const nx = this.x + this.vx * dt, ny = this.y + this.vy * dt;
    if (this.fits(nx, ny)) {
      this.x = nx;
      this.y = ny;
    } else if (this.fits(nx, this.y)) {
      this.x = nx;
      this.vy = 0;
    } else if (this.fits(this.x, ny)) {
      this.y = ny;
      this.vx = 0;
    } else {
      this.vx = this.vy = 0;
    }
  }

  private stepCar(dt: number, input: Input): void {
    const boost = input.sprint;
    const top = TOP * (boost ? BOOST_TOP : 1);
    const accel = CAR_ACCEL * (boost ? BOOST_ACCEL : 1);
    const throttle = boost ? Math.max(input.y, 1) : input.y;
    if (input.jump) this.speed -= Math.sign(this.speed) * Math.min(Math.abs(this.speed), CAR_BRAKE * dt);
    else if (throttle > 0.05) {
      if (this.speed < 0) this.speed = Math.min(0, this.speed + CAR_BRAKE * throttle * dt);
      else this.speed = Math.min(Math.max(this.speed, top * throttle), this.speed + accel * throttle * dt);
      if (this.speed > top) this.speed = Math.max(top, this.speed - DRAG * 4 * dt);
    } else if (throttle < -0.05) {
      if (this.speed > 0) this.speed = Math.max(0, this.speed + CAR_BRAKE * throttle * dt);
      else this.speed = Math.max(-REVERSE, this.speed + accel * 0.6 * throttle * dt);
    } else this.speed -= Math.sign(this.speed) * Math.min(Math.abs(this.speed), DRAG * dt);

    // The wheel follows the stick, quicker back to the middle than away from it.
    const want = Math.max(-1, Math.min(1, input.x));
    const back = Math.abs(want) < Math.abs(this.wheel) || Math.sign(want) !== Math.sign(this.wheel);
    const rate = (back ? 10 : 5) * dt;
    this.wheel += Math.max(-rate, Math.min(rate, want - this.wheel));
    const steer = this.wheel * (0.4 + 0.6 * Math.abs(this.wheel));
    const v = Math.abs(this.speed);
    const turn = v > 1e-3 ? Math.min(3.6, 2.6 * Math.sqrt(TOP / v)) * Math.min(1, v / 1.0) : 0;
    const h = this.heading + steer * turn * Math.sign(this.speed) * dt;

    const nx = this.x + Math.cos(h) * this.speed * dt, ny = this.y + Math.sin(h) * this.speed * dt;
    if (this.carFits(nx, ny, h)) {
      this.x = nx;
      this.y = ny;
      this.heading = h;
    } else {
      this.speed = 0;
      if (this.carFits(this.x, this.y, h)) this.heading = h; // still turns on the spot
    }
    this.yaw = Math.atan2(Math.cos(this.heading), Math.sin(this.heading));
  }
}
