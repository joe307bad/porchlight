// The JSON routes (docs: api/*), all on the game's own origin with the session cookie, never cached. A 404 from a
// /mp/sim route means "not now" (the sim isn't running that town, or didn't answer in 2 s), so it comes back as null.
// With ?mock=1 every route is answered by mock.ts instead, with no server at all.

import type { BuildingLife, Congestion, FocusAnswer, Signals, TownLife } from './life.ts';
import { mockRoute } from './mock.ts';

export interface RailMap {
  length: number;
  points: number[];
  at?: number[];
  stations: { name: string; town: string; at: [number, number]; box: [number, number, number, number] }[];
  trains: { name: string; dir: number; lap: number; offset?: number; s: number[] }[];
}

export interface Town {
  key: string;
  name: string;
  x0: number;
  y0: number;
  width: number;
  height: number;
  private: boolean;
  roads: number[][] | null;
  roadNames?: string[] | null;
  zoning: { homes: number; residents: number; workers: number; jobs: number } | null;
  buildings: number[][] | null;
  parks?: { at: [number, number]; rings: number[][] }[] | null;
  roundabouts?: number[][] | null;
}

export interface CountyMap {
  towns: Town[];
  spaces: { kind: string; x0: number; y0: number; width: number; height: number }[];
  highways: number[][];
  rail?: RailMap | null;
  homeRail?: RailMap | null;
  sim?: boolean;
}

export type Me = { name: string; email?: string | null; admin?: boolean };

export const isMock = (): boolean => new URLSearchParams(location.search).has('mock');
export const mockBusy = (): number => Math.max(0.1, Number(new URLSearchParams(location.search).get('busy') ?? 1) || 1);

async function request(path: string, init?: RequestInit): Promise<Response> {
  if (isMock()) return mockRoute(path, init, mockBusy());
  return fetch(path, { cache: 'no-store', credentials: 'same-origin', ...init });
}

async function get<T>(path: string, query: Record<string, string | number> = {}): Promise<T | null> {
  const q = new URLSearchParams(Object.entries(query).map(([k, v]) => [k, String(v)]));
  const res = await request(`${path}${q.size ? `?${q}` : ''}`);
  if (res.status === 404) return null;
  if (!res.ok) {
    const body = (await res.json().catch(() => null)) as { error?: string } | null;
    throw new Error(body?.error ?? `The server said ${res.status}.`);
  }
  return (await res.json()) as T;
}

/** Who's signed in, or null (401). */
export async function me(): Promise<Me | null> {
  const res = await request('/auth/me');
  if (res.status === 401) return null;
  if (!res.ok) throw new Error(`Couldn't reach the server (${res.status}).`);
  return (await res.json()) as Me;
}

export async function county(): Promise<CountyMap> {
  const m = await get<CountyMap>('/mp/traffic/county');
  if (!m) throw new Error('The server has no county map.');
  return m;
}

export const inDesktopApp = (): boolean => location.hostname === '127.0.0.1';
export const signInUrl = (): string => `/auth/login?returnTo=${encodeURIComponent(location.pathname + location.search)}`;

export const townLife = (town: string) => get<TownLife>('/mp/sim/life', { town });
export const buildingLife = (town: string, i: number) => get<BuildingLife>('/mp/sim/building', { town, i });
export const focusOn = (town: string, kind: 'car' | 'person', by: 'slot' | 'id', i: number) => get<FocusAnswer>('/mp/sim/focus', { town, kind, [by]: i });
export const signalsOf = (town: string, stops: boolean) => get<Signals>('/mp/sim/signals', stops ? { town, stops: 1 } : { town });
export const congestionOf = (town: string, ago: number) => get<Congestion>('/mp/sim/congestion', { town, ago });

/** The simulation's line on one record ("Ada Brekke · Going to work, by car"), for a hover or a list. */
export async function briefOn(town: string, kind: 'car' | 'person', slot: number): Promise<string | null> {
  const a = await get<{ line?: string }>('/mp/sim/focus', { town, kind, slot, brief: 1 }).catch(() => null);
  return a?.line ?? null;
}

export interface Playing {
  id: string;
  name: string;
  town: string;
}

export async function playingNow(): Promise<Playing[]> {
  const a = await get<{ playing: Playing[] }>('/mp/goto').catch(() => null);
  return a?.playing ?? [];
}

/** Send one of your characters directions to a spot (town frame), or take them there; null, or why not. */
export async function sendTo(character: string, town: string, x: number, y: number, how: 'directions' | 'transport', label: string): Promise<string | null> {
  const res = await request('/mp/goto', {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ character, town, x: Math.round(x * 10) / 10, y: Math.round(y * 10) / 10, how, label }),
  });
  if (res.ok) return null;
  return ((await res.json().catch(() => null)) as { error?: string } | null)?.error ?? `Couldn't (${res.status}).`;
}

/** The towns this account may edit the streets of (admins: GET /mp/edit/towns). */
export async function editableTowns(): Promise<{ key: string; editable: boolean }[]> {
  try {
    return (await get<{ key: string; editable: boolean }[]>('/mp/edit/towns')) ?? [];
  } catch {
    return [];
  }
}

/** A town's key without its revision: the same town before and after a street edit. */
export const townOnly = (key: string): string => key.replace(/(^|&)rev=\d+/, '').replace(/^&/, '');

/** The street editor is Manage's (/manage/#edit=<key>&at=x,y): it opens there. */
export function editorUrl(key: string, at?: { x: number; y: number }): string {
  return `/manage/#edit=${encodeURIComponent(key)}${at ? `&at=${Math.round(at.x)},${Math.round(at.y)}` : ''}`;
}
