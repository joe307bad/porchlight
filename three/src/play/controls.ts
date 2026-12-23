// What moves the player, on any device. Writes the game's input (body.ts Input) and turns its camera; nothing here
// runs per frame, only per event.
//
//   keys       WASD or the arrows move (or drive), Shift sprints (boosts at the wheel), Space jumps (brakes),
//              G or B gets in or out of a car, T boards or leaves the train
//   mouse      drag to look round, the wheel to come in closer or go further out
//   touch      the left half of the screen is a thumbstick wherever the thumb lands; the right half drags to look
//              round, and a pinch there comes closer or goes further out. The buttons (ui/Play.tsx) do the rest.

import type { Game } from './game.ts';

const STICK_R = 56;
const LOOK = 0.0055;
const MIN_PITCH = 0.03;
const MAX_PITCH = 1.25;

export class Controls {
  private readonly keys = new Set<string>();
  private stick = { x: 0, y: 0 };
  private stickId: number | null = null;
  private stickAt = { x: 0, y: 0 };
  private readonly looks = new Map<number, { x: number; y: number }>();
  private pinch = 0;
  private readonly base: HTMLDivElement;
  private readonly knob: HTMLDivElement;
  /** The buttons held (from the HUD): sprint and jump. */
  held = { sprint: false, jump: false };
  private readonly game: Game;
  private readonly host: HTMLElement;

  constructor(host: HTMLElement, game: Game) {
    this.host = host;
    this.game = game;
    this.base = document.createElement('div');
    this.base.className = 'stick';
    this.knob = document.createElement('div');
    this.knob.className = 'stick-knob';
    this.base.append(this.knob);
    host.append(this.base);
    window.addEventListener('keydown', this.keyDown);
    window.addEventListener('keyup', this.keyUp);
    window.addEventListener('blur', this.blur);
    host.addEventListener('pointerdown', this.down);
    host.addEventListener('pointermove', this.move);
    host.addEventListener('pointerup', this.up);
    host.addEventListener('pointercancel', this.up);
    host.addEventListener('wheel', this.wheel, { passive: false });
    host.addEventListener('contextmenu', this.noMenu);
  }

  dispose(): void {
    window.removeEventListener('keydown', this.keyDown);
    window.removeEventListener('keyup', this.keyUp);
    window.removeEventListener('blur', this.blur);
    this.host.removeEventListener('pointerdown', this.down);
    this.host.removeEventListener('pointermove', this.move);
    this.host.removeEventListener('pointerup', this.up);
    this.host.removeEventListener('pointercancel', this.up);
    this.host.removeEventListener('wheel', this.wheel);
    this.host.removeEventListener('contextmenu', this.noMenu);
    this.base.remove();
  }

  /** The keys and the stick, and the buttons held, into the game's input. */
  private apply(): void {
    const k = this.keys;
    let x = (k.has('KeyD') || k.has('ArrowRight') ? 1 : 0) - (k.has('KeyA') || k.has('ArrowLeft') ? 1 : 0);
    let y = (k.has('KeyW') || k.has('ArrowUp') ? 1 : 0) - (k.has('KeyS') || k.has('ArrowDown') ? 1 : 0);
    const n = Math.hypot(x, y);
    if (n > 1) {
      x /= n;
      y /= n;
    }
    const i = this.game.input;
    i.x = Math.max(-1, Math.min(1, x + this.stick.x));
    i.y = Math.max(-1, Math.min(1, y + this.stick.y));
    i.sprint = k.has('ShiftLeft') || k.has('ShiftRight') || this.held.sprint;
    i.jump = k.has('Space') || this.held.jump;
  }

  /** A HUD button held or let go. */
  hold(what: 'sprint' | 'jump', on: boolean): void {
    this.held[what] = on;
    this.apply();
  }

  private readonly keyDown = (e: KeyboardEvent) => {
    if (e.target instanceof HTMLInputElement || e.target instanceof HTMLTextAreaElement) return;
    if (e.code === 'KeyG' || e.code === 'KeyB') this.game.action('car');
    else if (e.code === 'KeyT') this.game.action('train');
    if (['Space', 'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(e.code)) e.preventDefault();
    this.keys.add(e.code);
    this.apply();
  };

  private readonly keyUp = (e: KeyboardEvent) => {
    this.keys.delete(e.code);
    this.apply();
  };

  private readonly blur = () => {
    this.keys.clear();
    this.apply();
  };

  private local(e: PointerEvent): { x: number; y: number } {
    const r = this.host.getBoundingClientRect();
    return { x: e.clientX - r.left, y: e.clientY - r.top };
  }

  private readonly down = (e: PointerEvent) => {
    if ((e.target as HTMLElement).closest('button, .play-hud, .panel')) return;
    const p = this.local(e);
    this.host.setPointerCapture?.(e.pointerId);
    const touch = e.pointerType === 'touch';
    if (touch && this.stickId === null && p.x < this.host.clientWidth / 2) {
      this.stickId = e.pointerId;
      this.stickAt = p;
      this.base.style.left = `${p.x}px`;
      this.base.style.top = `${p.y}px`;
      this.base.classList.add('on');
      this.knob.style.transform = '';
      return;
    }
    this.looks.set(e.pointerId, p);
    if (this.looks.size === 2) {
      const [a, b] = [...this.looks.values()];
      this.pinch = Math.hypot(a.x - b.x, a.y - b.y);
    }
  };

  private readonly move = (e: PointerEvent) => {
    const p = this.local(e);
    if (e.pointerId === this.stickId) {
      let dx = p.x - this.stickAt.x, dy = p.y - this.stickAt.y;
      const d = Math.hypot(dx, dy);
      if (d > STICK_R) {
        dx *= STICK_R / d;
        dy *= STICK_R / d;
      }
      this.knob.style.transform = `translate(${dx}px, ${dy}px)`;
      this.stick = { x: dx / STICK_R, y: -dy / STICK_R };
      this.apply();
      return;
    }
    const was = this.looks.get(e.pointerId);
    if (!was) return;
    this.looks.set(e.pointerId, p);
    const c = this.game.cam;
    if (this.looks.size === 2) {
      const [a, b] = [...this.looks.values()];
      const d = Math.hypot(a.x - b.x, a.y - b.y);
      if (this.pinch > 0) this.game.zoom = clamp(this.game.zoom * (this.pinch / Math.max(1, d)), 0.45, 3);
      this.pinch = d;
      return;
    }
    c.yaw -= (p.x - was.x) * LOOK;
    c.pitch = clamp(c.pitch + (p.y - was.y) * LOOK, MIN_PITCH, MAX_PITCH);
    this.game.turnedUntil = performance.now() + 2500;
  };

  private readonly up = (e: PointerEvent) => {
    if (e.pointerId === this.stickId) {
      this.stickId = null;
      this.stick = { x: 0, y: 0 };
      this.base.classList.remove('on');
      this.apply();
      return;
    }
    this.looks.delete(e.pointerId);
    if (this.looks.size < 2) this.pinch = 0;
  };

  private readonly wheel = (e: WheelEvent) => {
    e.preventDefault();
    this.game.zoom = clamp(this.game.zoom * Math.exp(e.deltaY * 0.0012), 0.45, 3);
  };

  private readonly noMenu = (e: Event) => e.preventDefault();
}

const clamp = (v: number, lo: number, hi: number) => Math.max(lo, Math.min(hi, v));
