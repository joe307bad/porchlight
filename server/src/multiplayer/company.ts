// A player's company: the townsfolk they've stopped to talk to, and whoever's
// following them about (the game's Explore/Company.cs). Their game walks them
// and says where they are about ten times a second (MSG_COMPANY); the room keeps
// it on the player (Player.company) for everyone near to see, and the server's
// town (sim/) holds those people there, out of their own stroll or day, until
// they're dropped from it. Like movement, it's the client's word, so the room
// only checks it's well-formed, short, in the town and beside the player. Pure.
// docs/npc-company.md has the whole of it.

import { inBounds, type Bounds } from './movement.ts';

/** Most a player keeps company with at once (the game's Company.MAX). */
export const COMPANY_MAX = 4;
/** Highest townsfolk record that can be named. */
export const COMPANY_MAX_RECORD = 0xffff;
/**
 * How far from the player someone in their company can be (tiles): a follower keeps a few steps behind
 * (more in a line of them, and a player sprinting gets a little ahead), and someone stopped is right by them.
 */
export const COMPANY_REACH = 8;
/** Not said again for this long (ms: a frozen tab, an older game): everyone in it is let go. */
export const COMPANY_STALE_MS = 3_000;
/** Longest company string taken (a full one is about 120 characters). */
const MAX_LENGTH = 256;

export const COMPANY_STOPPED = 1;
export const COMPANY_FOLLOWING = 2;
/** Following them in their car: out of sight, wherever the car is. */
export const COMPANY_ABOARD = 3;

export interface CompanyEntry {
  /** The person's place in the town's townsfolk (the world message's people records). */
  record: number;
  mode: 1 | 2 | 3;
  /** Where they are (the room's tiles) and which way they face (radians). */
  x: number;
  z: number;
  heading: number;
}

/**
 * A company message ({ c: "record,mode,x,z,heading;…" }) from a player standing at `at`, checked: null if it's
 * not a company message at all (or too long). Someone named twice, out of the town or too far from the player is
 * left out; someone aboard is wherever the player is.
 */
export function parseCompany(raw: unknown, at: { x: number; z: number }, bounds: Bounds): CompanyEntry[] | null {
  const c = (raw as { c?: unknown } | null)?.c;
  if (typeof c !== 'string' || c.length > MAX_LENGTH) return null;
  const out: CompanyEntry[] = [];
  if (c === '') return out;
  const parts = c.split(';');
  if (parts.length > COMPANY_MAX) return null;
  for (const part of parts) {
    const f = part.split(',');
    if (f.length !== 5 || !f.every((s) => /^-?\d+(\.\d+)?$/.test(s))) continue;
    const [record, mode, x, z, heading] = f.map(Number);
    if (!Number.isInteger(record) || record < 0 || record > COMPANY_MAX_RECORD) continue;
    if (mode !== COMPANY_STOPPED && mode !== COMPANY_FOLLOWING && mode !== COMPANY_ABOARD) continue;
    if (out.some((e) => e.record === record)) continue;
    if (mode === COMPANY_ABOARD) {
      out.push({ record, mode, x: at.x, z: at.z, heading });
      continue;
    }
    if (!inBounds(bounds, x, 0, z) || Math.hypot(x - at.x, z - at.z) > COMPANY_REACH) continue;
    out.push({ record, mode, x, z, heading });
  }
  return out;
}

const f2 = (v: number): string => (Math.round(v * 100) / 100).toFixed(2);

/** As the game reads it (Company.Parse): "record,mode,x,z,heading;…", to a hundredth. */
export function encodeCompany(list: readonly CompanyEntry[]): string {
  return list.map((e) => `${e.record},${e.mode},${f2(e.x)},${f2(e.z)},${f2(e.heading)}`).join(';');
}

/**
 * How far from where the town has them (tiles) someone can be when a player first says they're in their company:
 * a player stops someone beside them, and the town they see is a moment behind the server's.
 */
export const COMPANY_CLAIM_REACH = 3;
/** Bytes a person record takes in the world message (WorldSync's). */
const RECORD = 7;

/** Where townsfolk record `i` is in a world message's people (tiles), or null: an empty slot, or no such record. */
export function recordAt(people: Uint8Array, i: number): { x: number; z: number } | null {
  const at = i * RECORD;
  if (at < 0 || at + RECORD > people.byteLength) return null;
  const x = (people[at] << 8) | people[at + 1];
  const z = (people[at + 2] << 8) | people[at + 3];
  if (x === 0xffff && z === 0xffff) return null;
  return { x: x / 100, z: z / 100 };
}

/**
 * `list` less anyone newly in it (not in `had`) who isn't where they're said to be in the town (`people`: its
 * latest records; null, not known, and they're taken at the player's word): you only stop someone you're by.
 */
export function nearby(list: readonly CompanyEntry[], had: ReadonlySet<number>, people: Uint8Array | null): CompanyEntry[] {
  if (!people) return [...list];
  return list.filter((e) => {
    if (had.has(e.record)) return true;
    const at = recordAt(people, e.record);
    return at !== null && Math.hypot(at.x - e.x, at.z - e.z) <= COMPANY_CLAIM_REACH;
  });
}

/** `list` less anyone already in someone else's company (`taken`): the first to stop someone keeps them. */
export function unclaimed(list: readonly CompanyEntry[], taken: ReadonlySet<number>): CompanyEntry[] {
  return list.filter((e) => !taken.has(e.record));
}
