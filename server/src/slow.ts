// What holds up the event loop, named: a stall over STALL_MS is logged as it
// happens with what the server was doing around then (doing()), and work that
// might be slow is timed where it runs (timed()). Every player's game waits on
// the one loop, so a stall is lag for all of them at once. Lines start `slow:`.

/** A stall this long (ms) is logged as it happens, with what the server was doing. */
const STALL_MS = 150;
const STALL_CHECK_MS = 50;
/** What the server did lately (rooms opened and closed, joins, the county map): told with a stall. */
const recent: { at: number; what: string }[] = [];
const RECENT_KEPT = 16;

/**
 * Something the server's doing that might hold up the event loop (a room opening, a join, the county map), kept
 * a little while: a stall names those of the last second or two. The minute's max alone couldn't say what blocked
 * in beta #3 (docs/beta-2026-12-12.md, finding 5).
 */
export function doing(what: string): void {
  recent.push({ at: Date.now(), what });
  if (recent.length > RECENT_KEPT) recent.shift();
}

/**
 * Something that ran on the event loop, timed: said in the log if it took `over` ms or more, so a stall's cause is
 * named by the code that caused it.
 */
export function timed<T>(what: string, run: () => T, over = 25): T {
  const t0 = performance.now();
  try {
    return run();
  } finally {
    const ms = performance.now() - t0;
    if (ms >= over) console.log(`slow: ${what} took ${ms.toFixed(0)} ms`);
  }
}

/** Every STALL_CHECK_MS: a check that came that much late was a stall (the loop was held up), told at once. */
export function watchStalls(): void {
  let expected = Date.now() + STALL_CHECK_MS;
  setInterval(() => {
    const now = Date.now();
    const late = now - expected;
    expected = now + STALL_CHECK_MS;
    if (late < STALL_MS) return;
    const since = now - late - STALL_CHECK_MS - 1_000;
    const near = recent.filter((r) => r.at >= since).map((r) => `${r.what} (${r.at - now} ms)`);
    console.log(`slow: event loop stalled ${late} ms${near.length ? `; around then: ${near.join(', ')}` : ''}`);
  }, STALL_CHECK_MS).unref();
}
