// Where the sidebar is, as breadcrumbs: the county (its towns and players), a town (its calendar, congestion, then
// everything out in it a section a sort), then what was clicked (a car or person, followed; a building), and on from
// there (a driver's car, someone in a building). Going back to a crumb picks up as it was left (Memory). Pure: the
// App moves the map to match.

import { ENTITY_KINDS, slotsOfKind, type FocusTarget, type TownLife } from './life.ts';

export type Crumb =
  | { at: 'county' }
  | { at: 'town'; town: string }
  | { at: 'entity'; town: string; target: FocusTarget }
  | { at: 'building'; town: string; building: number };

export const TABS: { id: string; label: string; kinds: string[] }[] = [
  { id: 'cars', label: 'Cars', kinds: ['car:r', 'car:c', 'car:t'] },
  { id: 'vans', label: 'Vans', kinds: ['car:v'] },
  { id: 'buses', label: 'Buses', kinds: ['car:b'] },
  { id: 'services', label: 'Services', kinds: ['car:g', 'car:e'] },
  { id: 'people', label: 'People', kinds: ['person:w', 'person:s', 'person:h', 'person:c', 'person:m', 'person:x'] },
  { id: 'parked', label: 'Parked', kinds: ['car:p'] },
  { id: 'boats', label: 'Boats', kinds: ['car:s'] },
];

export const CONGESTION = 'congestion';
export const CALENDAR = 'calendar';
/** Listed at first, and added by each "Show more". */
export const PAGE = 40;

export interface TownMemory {
  open: string | null;
  ago: number;
  shown: number;
  picked: string | null;
}

export class Memory {
  town: string | null = null;
  private readonly towns = new Map<string, TownMemory>();

  of(town: string): TownMemory {
    return this.towns.get(town) ?? { open: null, ago: 0, shown: PAGE, picked: null };
  }

  set(town: string, patch: Partial<TownMemory>): TownMemory {
    const was = this.of(town);
    const m = { ...was, ...patch };
    if (patch.open !== undefined && patch.open !== was.open && patch.shown === undefined) m.shown = PAGE;
    this.towns.set(town, m);
    return m;
  }
}

export const COUNTY: Crumb = { at: 'county' };

export const intoTown = (town: string): Crumb[] => [COUNTY, { at: 'town', town }];

export const sameTarget = (a: FocusTarget, b: FocusTarget): boolean => a.town === b.town && a.kind === b.kind && a.id === b.id;

/** On to a car or person: from the map (`fresh`) or the county, county › town › them; from another one, in its place. */
export function onTo(stack: Crumb[], target: FocusTarget, fresh = false): Crumb[] {
  const top = stack[stack.length - 1];
  const crumb: Crumb = { at: 'entity', town: target.town, target };
  if (fresh || top.at === 'county' || ('town' in top && top.town !== target.town)) return [...intoTown(target.town), crumb];
  if (top.at === 'entity') return sameTarget(top.target, target) ? stack : [...stack.slice(0, -1), crumb];
  return [...stack, crumb];
}

/** On to a building: from someone in the same town, a crumb on from them; else county › town › it. */
export function onToBuilding(town: string, building: number, from?: Crumb[]): Crumb[] {
  const crumb: Crumb = { at: 'building', town, building };
  const top = from?.[from.length - 1];
  if (from && top && top.at === 'entity' && top.town === town) return [...from, crumb];
  return [...intoTown(town), crumb];
}

export const backTo = (stack: Crumb[], i: number): Crumb[] => stack.slice(0, Math.max(1, Math.min(stack.length, i + 1)));

export function crumbLabel(c: Crumb, townName: (key: string) => string, personName?: (town: string, id: number) => string | undefined, buildingName?: (town: string, b: number) => string | undefined): string {
  switch (c.at) {
    case 'county':
      return 'County';
    case 'town':
      return townName(c.town);
    case 'entity':
      if (c.target.kind === 'car') return `Car ${c.target.id}`;
      return personName?.(c.town, c.target.id) ?? `Person ${c.target.id}`;
    case 'building':
      return buildingName?.(c.town, c.building) ?? `Building ${c.building}`;
  }
}

/** Everything of a section's sorts out now in a town: cars then people, in ENTITY_KINDS' order. */
export function tabEntities(life: TownLife | undefined, tab: string): { of: 'car' | 'person'; slot: number; kind: string }[] {
  const t = TABS.find((x) => x.id === tab);
  if (!life || !t) return [];
  const o: { of: 'car' | 'person'; slot: number; kind: string }[] = [];
  for (const k of ENTITY_KINDS) if (t.kinds.includes(k.id)) for (const slot of slotsOfKind(life, k.of, k.letter)) o.push({ of: k.of, slot, kind: k.label });
  return o;
}
