// The account's characters and towns, as the game reads and makes them (server/src/multiplayer/accounts.ts; docs:
// api/account-routes). A character is made with a name and a look, then given a home town; then it plays.

import { isMock } from '../api.ts';

export interface Character {
  id: string;
  name: string;
  look: string | null;
  home: { townId: string; townName: string; townKey: string; house: { x: number; y: number } | null } | null;
  /** The room it's playing in now, if any. */
  town: string | null;
  session: string | null;
  /** Played by another tab or device. */
  inUse: boolean;
}

export interface TownChoice {
  id: string;
  name: string;
  key: string;
  playing: number;
}

/** The looks a new character can have (the game's Catalog.cs), and what each looks like here: a coat and a skin. */
export const LOOKS: { id: string; coat: string; skin: string }[] = [
  { id: 'people/character-1-2-2', coat: '#e2525c', skin: '#f1c9a5' },
  { id: 'people/character-2-1-3', coat: '#4a9ee0', skin: '#d9a77c' },
  { id: 'people/character-3-2-3', coat: '#3ddc84', skin: '#8d5a3b' },
  { id: 'people/character-4-1-1', coat: '#e8c547', skin: '#f1c9a5' },
  { id: 'people/character-5-2-3', coat: '#c85fb4', skin: '#c68b5e' },
  { id: 'people/character-5-3-1', coat: '#e8833a', skin: '#f6d7b8' },
  { id: 'people/character-6-2-2', coat: '#8f78e0', skin: '#a9714b' },
  { id: 'people/character-8-3-1', coat: '#38bdf8', skin: '#f1c9a5' },
  { id: 'people/character-9-3-4', coat: '#5cc068', skin: '#6b4329' },
  { id: 'people/character-9-5-7', coat: '#ff8fa3', skin: '#e0b48d' },
  { id: 'people/character-10-4-3', coat: '#d9b44a', skin: '#8d5a3b' },
  { id: 'people/character-11-3-1', coat: '#2f4a6a', skin: '#f6d7b8' },
  { id: 'people/character-b-1', coat: '#7a7a7a', skin: '#d9a77c' },
  { id: 'people/policeman-a-4-1', coat: '#1d2c55', skin: '#c68b5e' },
];

export function lookOf(look: string | null | undefined): { coat: string; skin: string } {
  return LOOKS.find((l) => l.id === look) ?? { coat: '#9fb0c0', skin: '#e0b48d' };
}

/** This tab's id, kept for the tab's life (the game's Account.Tab): a character this tab plays isn't "in use" to it. */
export const TAB = (() => {
  try {
    const kept = sessionStorage.getItem('porchlight.tab');
    if (kept) return kept;
    const id = crypto.randomUUID();
    sessionStorage.setItem('porchlight.tab', id);
    return id;
  } catch {
    return Math.random().toString(36).slice(2);
  }
})();

async function call<T>(path: string, init?: RequestInit): Promise<T> {
  if (isMock()) return mockAccount(path, init) as T;
  const res = await fetch(path, { credentials: 'same-origin', ...init, headers: { 'content-type': 'application/json', ...(init?.headers ?? {}) } });
  const body = (await res.json().catch(() => ({}))) as { error?: string };
  if (!res.ok) throw new Error(body.error ?? `${res.status} ${res.statusText}`);
  return body as T;
}

export const characters = () => call<{ characters: Character[] }>(`/mp/characters?tab=${encodeURIComponent(TAB)}`).then((r) => r.characters);
export const makeCharacter = (name: string, look: string) => call<Character>('/mp/characters', { method: 'POST', body: JSON.stringify({ name, look }) });
export const towns = () => call<{ towns: TownChoice[]; account: string }>('/mp/towns');
export const moveTo = (character: string, town: string) => call<unknown>(`/mp/characters/${encodeURIComponent(character)}/town`, { method: 'PUT', body: JSON.stringify({ town }) });
/** What the account has earned: `train` opens the County Loop's doors (All aboard). */
export const unlocks = () =>
  call<{ unlocks: { id: string; at: string | null }[] }>('/mp/progress').then((r) => r.unlocks.filter((u) => u.at).map((u) => u.id));

// --- ?mock=1: an account with one character, in Porchlight -------------------------------------------------------

const made: Character[] = [
  { id: 'c-mock', name: 'Ada', look: LOOKS[7].id, home: { townId: 't0', townName: 'Porchlight', townKey: 'seed=porchlight&width=256&height=256', house: null }, town: null, session: null, inUse: false },
];

function mockAccount(path: string, init?: RequestInit): unknown {
  if (path.startsWith('/mp/characters?')) return { characters: made };
  if (path === '/mp/characters' && init?.method === 'POST') {
    const { name, look } = JSON.parse(String(init.body)) as { name: string; look: string };
    const c: Character = { id: `c-${made.length}`, name, look, home: null, town: null, session: null, inUse: false };
    made.push(c);
    return c;
  }
  if (path.endsWith('/town')) {
    const c = made.find((x) => path.includes(x.id));
    if (c) c.home = { townId: 't0', townName: 'Porchlight', townKey: 'seed=porchlight&width=256&height=256', house: null };
    return {};
  }
  if (path === '/mp/towns') return { towns: [{ id: 't0', name: 'Porchlight', key: 'seed=porchlight&width=256&height=256', playing: 3 }], account: 'mock' };
  if (path === '/mp/progress') return { unlocks: [{ id: 'train', at: '2026-01-01' }] };
  return {};
}
