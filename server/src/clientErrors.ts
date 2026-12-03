// The game's own errors, reported to the server so a beta test's exceptions
// can be read from the logs afterwards instead of guessed at (#40). Two
// sources send them, both to POST /auth/errors:
//
// - the game (ErrorReports.cs): an exception or error Unity logged, from any
//   thread, collected and sent every few seconds;
// - the web page (WebGLTemplates/Porchlight/index.html): window.onerror and
//   unhandled promise rejections, the errors the game never sees (the
//   WebAssembly runtime aborting, the loader failing, a browser API throwing
//   in the .jslib).
//
// Each error becomes one log line:
//
//   client error 9f8e7d6c web/Windows 10, web.232 · 57f8b33, Chrome/158.0 (x3): NullReferenceException: ... @ Porchlight.App.Foo.Bar () ← ...
//
// Nothing personal is sent or kept: the install id is the game's random one,
// and the messages are the game's own. A sender can't flood the logs: each
// report is capped in size and number of errors, and each address in how many
// reports a minute it may send.

import { describeClient, parseClient, short, type ClientInfo } from './multiplayer/telemetry.ts';

/** A report's errors past this are dropped (the game sends at most this many). */
export const MAX_ERRORS = 20;
/** Reports a minute from one address; more are refused with 429. */
export const REPORTS_PER_MINUTE = 12;
/** A report's body past this is refused (bytes). */
export const MAX_BODY = 32 * 1024;

export interface ClientError {
  /** "exception", "error", "assert", "js" (window.onerror) or "rejection". */
  kind: string;
  message: string;
  /** The first few frames, joined with " ← ". */
  stack?: string;
  /** How many times it happened since the last report (the game folds repeats into one). */
  count: number;
  /** What the game was doing, as it says ("county", "join", "train"). */
  where?: string;
}

export interface ErrorReport {
  client: ClientInfo;
  /** The room it happened in, if the game was in one (ties it to the room's and its sessions' log lines). */
  room?: string;
  errors: ClientError[];
  /** Different errors the game had but didn't fit in the report. */
  dropped?: number;
}

const KINDS = new Set(['exception', 'error', 'assert', 'js', 'rejection']);

const clean = (v: unknown, max: number): string | undefined => {
  if (typeof v !== 'string') return undefined;
  // One line each: no control characters, so nothing forges a log line of its own.
  const s = v.replace(/[\x00-\x1f\x7f-\x9f\u2028\u2029]+/g, ' ').replace(/\s+/g, ' ').trim().slice(0, max);
  return s || undefined;
};

/** A stack as sent (newline-separated frames): its first few frames, one line. */
export function stackLine(raw: unknown, frames = 6): string | undefined {
  if (typeof raw !== 'string') return undefined;
  const lines = raw
    .split(/\r?\n/)
    .map((l) => clean(l, 200))
    .filter((l): l is string => !!l)
    // Unity's own logging frames say nothing about where it went wrong.
    .filter((l) => !/^UnityEngine\.(Debug|Logger|DebugLogHandler|StackTraceUtility)[.:]/.test(l));
  return lines.length ? lines.slice(0, frames).join(' ← ') : undefined;
}

/** A report as sent, cleaned up; null if it isn't one. */
export function parseErrorReport(raw: unknown, userAgent: string | null): ErrorReport | null {
  const r = (raw && typeof raw === 'object' ? raw : null) as Record<string, unknown> | null;
  if (!r || !Array.isArray(r.errors)) return null;
  const errors: ClientError[] = [];
  for (const e of r.errors.slice(0, MAX_ERRORS)) {
    const o = (e && typeof e === 'object' ? e : null) as Record<string, unknown> | null;
    const message = clean(o?.message, 500);
    if (!o || !message) continue;
    const kind = typeof o.kind === 'string' && KINDS.has(o.kind) ? o.kind : 'error';
    const count = typeof o.count === 'number' && Number.isFinite(o.count) && o.count >= 1 ? Math.min(Math.round(o.count), 1_000_000) : 1;
    const err: ClientError = { kind, message, count };
    const stack = stackLine(o.stack);
    if (stack) err.stack = stack;
    const where = clean(o.where, 40);
    if (where) err.where = where;
    errors.push(err);
  }
  if (!errors.length) return null;
  const report: ErrorReport = { client: parseClient(r.client, userAgent), errors };
  const room = clean(r.room, 64)?.replace(/[^\w-]/g, '');
  if (room) report.room = room;
  if (typeof r.dropped === 'number' && Number.isFinite(r.dropped) && r.dropped >= 1) report.dropped = Math.min(Math.round(r.dropped), 1_000_000);
  return report;
}

/** The report's log lines, one per error. */
export function describeErrors(report: ErrorReport): string[] {
  const who = `${report.client.device ? short(report.client.device) : '-'} ${describeClient({ ...report.client, device: undefined })}`;
  const room = report.room ? ` in ${report.room}` : '';
  const lines = report.errors.map((e) => {
    const times = e.count > 1 ? ` (x${e.count})` : '';
    const where = e.where ? ` [${e.where}]` : '';
    const stack = e.stack ? ` @ ${e.stack}` : '';
    return `client ${e.kind} ${who}${room}${where}${times}: ${e.message}${stack}`;
  });
  if (report.dropped) lines.push(`client error ${who}${room}: ${report.dropped} more different error(s) didn't fit in the report`);
  return lines;
}

/** How many reports each address has sent this minute: a fixed window, forgotten as it passes. */
export class ReportLimiter {
  private windowStart = 0;
  private counts = new Map<string, number>();
  private readonly perMinute: number;
  private readonly now: () => number;
  constructor(perMinute = REPORTS_PER_MINUTE, now: () => number = Date.now) {
    this.perMinute = perMinute;
    this.now = now;
  }

  /** Whether this address may send one more now (and count it). */
  allow(address: string): boolean {
    const t = this.now();
    if (t - this.windowStart >= 60_000) {
      this.windowStart = t;
      this.counts.clear();
    }
    const n = (this.counts.get(address) ?? 0) + 1;
    this.counts.set(address, n);
    return n <= this.perMinute;
  }
}
