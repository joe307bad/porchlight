// The page's end of the feed: starts the worker that reads the stream (worker.ts), applies what it hands over to the
// World, and says which towns are looked at closely (POST /mp/traffic/focus, docs: feed/focus) whenever that changes,
// and again on every new stream (each has its own name and starts with no focus).

import { decodePositions, type RoomsFrame } from '../protocol.ts';
import type { World } from '../world.ts';
import type { FeedStatus, FromWorker, ToWorker } from './worker.ts';

export type { FeedStatus };

export class Feed {
  private readonly worker: Worker;
  private id: string | null = null;
  private focusWanted: string[] = [];
  private focusSent: string | null = null;
  /** A key in a rooms frame that the county map hasn't got (a town made since): fetch the map again. */
  onUnknownTown: (key: string) => void = () => {};
  /** Main-thread time taking in positions frames, for the perf readout (ms, last frame). */
  lastApplyMs = 0;

  private readonly world: World;
  private readonly onStatus: (s: FeedStatus) => void;
  private readonly known: (key: string) => boolean;
  private readonly mock: { busy: number } | null;

  constructor(world: World, onStatus: (s: FeedStatus) => void, known: (key: string) => boolean, mock: { busy: number } | null = null) {
    this.world = world;
    this.onStatus = onStatus;
    this.known = known;
    this.mock = mock;
    this.worker = new Worker(new URL('./worker.ts', import.meta.url), { type: 'module' });
    this.worker.onmessage = (e: MessageEvent<FromWorker>) => this.take(e.data);
  }

  start(): void {
    this.send({ type: 'start', mock: this.mock ?? undefined });
  }

  stop(): void {
    this.send({ type: 'stop' });
    this.worker.terminate();
  }

  /** The towns looked at closely (their keys): sent only when the list changes. */
  focus(towns: string[]): void {
    this.focusWanted = [...towns].sort();
    void this.sendFocus();
  }

  private send(m: ToWorker): void {
    this.worker.postMessage(m);
  }

  private take(m: FromWorker): void {
    if (m.type === 'status') {
      this.onStatus(m.status);
      return;
    }
    if (m.type === 'rooms') {
      const f = m.json as RoomsFrame;
      this.world.applyRooms(f.rooms ?? []);
      for (const r of f.rooms ?? []) if (!r.key.startsWith('north:') && !this.known(r.key)) this.onUnknownTown(r.key);
      if (f.feed && f.feed !== this.id) {
        this.id = f.feed;
        this.focusSent = null;
        void this.sendFocus();
      }
      return;
    }
    const t0 = performance.now();
    this.world.applyPositions(decodePositions(new Uint8Array(m.body)), t0);
    this.lastApplyMs = performance.now() - t0;
  }

  private async sendFocus(): Promise<void> {
    if (this.mock) {
      const body = JSON.stringify(this.focusWanted);
      if (body === this.focusSent) return;
      this.focusSent = body;
      this.send({ type: 'mockFocus', towns: this.focusWanted });
      return;
    }
    const body = JSON.stringify({ feed: this.id, towns: this.focusWanted });
    if (!this.id || body === this.focusSent) return;
    this.focusSent = body;
    try {
      const res = await fetch('/mp/traffic/focus', { method: 'POST', credentials: 'same-origin', headers: { 'content-type': 'application/json' }, body });
      if (!res.ok) this.focusSent = null;
    } catch {
      this.focusSent = null;
    }
  }
}
