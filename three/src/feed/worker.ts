// The feed, read off the main thread. GET /mp/traffic/feed is one response that never ends; this worker reads it,
// puts its frames back together (protocol.ts), parses the rooms frames' JSON, and hands each frame to the page:
// positions frames as their bytes, transferred, not copied. The page's main thread then only reads records into
// typed arrays (a millisecond or so a frame for a busy county) and draws.
//
// It keeps the stream open as Manage's Feed does (docs: feed/reconnecting): five states, a backoff of 500 ms × 2^n up
// to 10 s, reset once a stream delivers; 401 stops (signed out), 403 and 429 stop with the server's word; everything
// else (a drop, a restart, a 503) tries again.
//
// With `mock` it makes up a county's traffic itself (mock.ts), ten frames a second, so the page does exactly the work
// it would with a real server.

import { FRAME_POSITIONS, FRAME_ROOMS, FrameReader } from '../protocol.ts';
import { MockTraffic } from '../mock.ts';

export type FeedStatus =
  | { state: 'connecting' }
  | { state: 'live' }
  | { state: 'retrying'; why: string; inMs: number }
  | { state: 'signedOut' }
  | { state: 'refused'; why: string };

export type ToWorker = { type: 'start'; mock?: { busy: number } } | { type: 'stop' } | { type: 'mockFocus'; towns: string[] | null };
export type FromWorker =
  | { type: 'status'; status: FeedStatus }
  | { type: 'rooms'; json: unknown }
  | { type: 'positions'; body: ArrayBuffer; at: number };

const post = (m: FromWorker, transfer?: Transferable[]) => (self as unknown as Worker).postMessage(m, transfer ?? []);

let ctl: AbortController | null = null;
let stopped = true;
let retry = 0;
let timer: ReturnType<typeof setTimeout> | null = null;
let mock: MockTraffic | null = null;
let mockTimer: ReturnType<typeof setInterval> | null = null;
const text = new TextDecoder();

function deliver(type: number, body: Uint8Array): void {
  if (type === FRAME_ROOMS) post({ type: 'rooms', json: JSON.parse(text.decode(body)) });
  else if (type === FRAME_POSITIONS) {
    // The body is its own copy (FrameReader slices), so its buffer can be handed over whole.
    const buf = body.byteOffset === 0 && body.byteLength === body.buffer.byteLength ? body.buffer : body.slice().buffer;
    post({ type: 'positions', body: buf as ArrayBuffer, at: performance.now() }, [buf as ArrayBuffer]);
  }
  // Any other type: a kind this build doesn't know, skipped.
}

async function run(): Promise<void> {
  post({ type: 'status', status: { state: 'connecting' } });
  const c = (ctl = new AbortController());
  let why = 'The connection dropped.';
  try {
    const res = await fetch('/mp/traffic/feed', { signal: c.signal, cache: 'no-store', credentials: 'same-origin' });
    if (res.status === 401) return post({ type: 'status', status: { state: 'signedOut' } });
    if (res.status === 429 || res.status === 403) {
      const body = (await res.json().catch(() => null)) as { error?: string } | null;
      return post({ type: 'status', status: { state: 'refused', why: body?.error ?? `The server said ${res.status}.` } });
    }
    if (!res.ok || !res.body) throw new Error(`The server said ${res.status}.`);
    const reader = res.body.getReader();
    const frames = new FrameReader();
    let live = false;
    for (;;) {
      const { value, done } = await reader.read();
      if (done) break;
      for (const f of frames.push(value)) deliver(f.type, f.body);
      if (!live) {
        live = true;
        retry = 0;
        post({ type: 'status', status: { state: 'live' } });
      }
    }
  } catch (err) {
    if (stopped) return;
    why = (err as Error).message || why;
  }
  if (stopped) return;
  const inMs = Math.min(10_000, 500 * 2 ** retry++);
  post({ type: 'status', status: { state: 'retrying', why, inMs } });
  timer = setTimeout(() => void run(), inMs);
}

function startMock(busy: number): void {
  mock = new MockTraffic(busy);
  post({ type: 'status', status: { state: 'live' } });
  deliver(FRAME_ROOMS, new TextEncoder().encode(JSON.stringify(mock.rooms())));
  let last = performance.now();
  mockTimer = setInterval(() => {
    const now = performance.now();
    const body = mock!.tick((now - last) / 1000);
    last = now;
    deliver(FRAME_POSITIONS, body);
  }, 100);
}

self.onmessage = (e: MessageEvent<ToWorker>) => {
  const m = e.data;
  if (m.type === 'start') {
    if (!stopped) return;
    stopped = false;
    if (m.mock) startMock(m.mock.busy);
    else void run();
  } else if (m.type === 'stop') {
    stopped = true;
    if (timer) clearTimeout(timer);
    if (mockTimer) clearInterval(mockTimer);
    ctl?.abort();
  } else if (m.type === 'mockFocus') mock?.focus(m.towns);
};
