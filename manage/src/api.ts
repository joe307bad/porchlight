// The server's own routes, on this origin: the same sign-in as the game's
// (server/src/app.ts), and the county map (server/src/multiplayer/feed.ts).
// In the desktop app the page is served by the game (Game/Net/ManageLink.cs),
// which passes these on to the server with the game's own session.

export interface CountyMap {
  /** Whether the server runs the towns' simulation (sim/): without it there are no lights, stop signs, people in buildings or focus. */
  sim?: boolean;
  towns: {
    key: string;
    name: string;
    x0: number;
    y0: number;
    width: number;
    height: number;
    private: boolean;
    /** Each street: [kind (0 main, 1 street, 2 path), width, x0, y0, x1, y1, ...] in the town's tiles. */
    roads: number[][] | null;
    /** Each street's name, in roads' order (the game's: Explore/Names.cs; "" for a path); null if not known. */
    roadNames?: string[] | null;
    /** What its buildings are for, the town's figures (Zoning.cs); null until known. */
    zoning: { homes: number; residents: number; workers: number; jobs: number } | null;
    /** Each building: [zone (zoning.ts ZONES), x0, y0, x1, y1 (tiles, exclusive), homes, jobs, kind (zoning.ts KINDS)] in the town's tiles. */
    buildings: number[][] | null;
    /** Its parks (the game's Explore/Parks.cs): each one's middle [x, y], and its outline's rings, each flat [x0, y0, x1, y1, ...], in the town's tiles; null if not known. */
    parks?: { at: [number, number]; rings: number[][] }[] | null;
    /** Its roundabouts: [x, y, radius] each, the middle of the ring (the game's junction design), in the town's tiles; null if not known. */
    roundabouts?: number[][] | null;
  }[];
  spaces: { kind: string; x0: number; y0: number; width: number; height: number }[];
  highways: number[][];
  /**
   * The County Loop (the game's Shared/Rail): its line's middle, flat [x0, y0, x1, y1, ...] round a closed loop; its stations
   * (the platform's middle and the station's ground [x0, y0, width, height]); each train's place along the line (tiles from its
   * start) each second of its lap, from the clock's seconds since the epoch modulo the lap. Null (or missing) if there's none.
   */
  rail?: RailMap | null;
  /** Your own line (the Home Line, round your own towns), laid out by the server's sim as your game lays it out; null if you've none. */
  homeRail?: RailMap | null;
}

/** Who's signed in: `admin` if their address is in the server's ADMIN_EMAILS (../admin.tsx). */
export type Me = { name: string; admin?: boolean } | null;

/** Who's signed in, or null. */
export async function me(): Promise<Me> {
  const res = await fetch('/auth/me', { cache: 'no-store', credentials: 'same-origin' });
  if (res.status === 401) return null;
  if (!res.ok) throw new Error(`Couldn't reach the server (${res.status}).`);
  return (await res.json()) as { name: string; admin?: boolean };
}

export async function county(): Promise<CountyMap> {
  const res = await fetch('/mp/traffic/county', { cache: 'no-store', credentials: 'same-origin' });
  if (!res.ok) {
    const body = (await res.json().catch(() => null)) as { error?: string } | null;
    throw new Error(body?.error ?? `Couldn't load the map (${res.status}).`);
  }
  return (await res.json()) as CountyMap;
}

/** Opened by the desktop app (from its own address), rather than on the web. */
export const inDesktopApp = (): boolean => location.hostname === '127.0.0.1';

export const signInUrl = (): string => `/auth/login?returnTo=${encodeURIComponent(location.pathname + location.search)}`;

/** A town's life (the simulation's), or null if it isn't running that town. */
export async function townLife(key: string): Promise<import('./life.ts').TownLife | null> {
  const res = await fetch(`/mp/sim/life?town=${encodeURIComponent(key)}`, { cache: 'no-store', credentials: 'same-origin' });
  if (!res.ok) return null;
  return (await res.json()) as import('./life.ts').TownLife;
}

/** Who's in one of a town's buildings (its index in the town's buildings), or null. */
export async function buildingLife(key: string, i: number): Promise<import('./life.ts').BuildingLife | null> {
  const res = await fetch(`/mp/sim/building?town=${encodeURIComponent(key)}&i=${i}`, { cache: 'no-store', credentials: 'same-origin' });
  if (!res.ok) return null;
  return (await res.json()) as import('./life.ts').BuildingLife;
}

/**
 * Manage's focus on a car or townsperson: found where it's drawn (`slot`, its place in the feed's records) or
 * followed by who it is (`id`, from an earlier answer). Null if there's nobody (or the town isn't running).
 */
/** A line about the car or townsperson drawn at `slot` (who, what they're doing, where in their day), for the map's hover; null if none. */
export async function briefOn(town: string, kind: 'car' | 'person', slot: number): Promise<string | null> {
  const res = await fetch(`/mp/sim/focus?town=${encodeURIComponent(town)}&kind=${kind}&slot=${slot}&brief=1`, { cache: 'no-store', credentials: 'same-origin' });
  if (!res.ok) return null;
  const a = (await res.json()) as { line?: string | null };
  return a.line ?? null;
}

/** A town's traffic lights now, or null if it isn't running. */
export async function signalsOf(town: string, stops = false): Promise<import('./life.ts').Signals | null> {
  const res = await fetch(`/mp/sim/signals?town=${encodeURIComponent(town)}${stops ? '&stops=1' : ''}`, { cache: 'no-store', credentials: 'same-origin' });
  if (!res.ok) return null;
  return (await res.json()) as import('./life.ts').Signals;
}

export async function focusOn(town: string, kind: 'car' | 'person', by: 'slot' | 'id', i: number): Promise<import('./life.ts').FocusAnswer | null> {
  const res = await fetch(`/mp/sim/focus?town=${encodeURIComponent(town)}&kind=${kind}&${by}=${i}`, { cache: 'no-store', credentials: 'same-origin' });
  if (!res.ok) return null;
  return (await res.json()) as import('./life.ts').FocusAnswer;
}

/** A town's congestion over the last day, and its worst streets `ago` hours back; null if it isn't running. */
export async function congestionOf(town: string, ago: number): Promise<import('./life.ts').Congestion | null> {
  const res = await fetch(`/mp/sim/congestion?town=${encodeURIComponent(town)}&ago=${ago}`, { cache: 'no-store', credentials: 'same-origin' });
  if (!res.ok) return null;
  return (await res.json()) as import('./life.ts').Congestion;
}

/** One of your characters playing right now, and the town (room) they're in. */
export interface Playing {
  id: string;
  name: string;
  town: string;
}

/** Your characters playing right now (the right-click menu's). */
export async function playingNow(): Promise<Playing[]> {
  const res = await fetch('/mp/goto', { cache: 'no-store', credentials: 'same-origin' });
  if (!res.ok) return [];
  return ((await res.json()) as { playing: Playing[] }).playing;
}

/** Send one of your characters directions to a spot in a town (its tiles), or there; the server's error if it can't. */
export async function sendTo(character: string, town: string, x: number, y: number, how: 'directions' | 'transport', label: string): Promise<string | null> {
  const res = await fetch('/mp/goto', {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ character, town, x: Math.round(x * 10) / 10, y: Math.round(y * 10) / 10, how, label }),
  });
  if (res.ok) return null;
  const body = (await res.json().catch(() => null)) as { error?: string } | null;
  return body?.error ?? `Couldn't (${res.status}).`;
}

/** A railway as the county map draws it. */
export interface RailMap {
  length: number;
  points: number[];
  /** Each point's distance along the line (the trains' `s`); missing from an older server, when it's measured along the points. */
  at?: number[];
  stations: { name: string; town: string; at: [number, number]; box: [number, number, number, number] }[];
  /** Each train's timetable: `s` where it is each second of its lap, from (now + offset) mod lap. */
  trains: { name: string; dir: number; lap: number; offset?: number; s: number[] }[];
}
