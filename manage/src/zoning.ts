// What a town's buildings are for (land use), as the game zones them when it
// makes the town from its seed (unity/.../Explore/Zoning.cs): homes, work, or
// both. Drawn on the map under the streets, and summed up in the panel.

import type { CountyMap } from './api.ts';

export type Town = CountyMap['towns'][number];

/** Zoning.Zone, in its order: a building's [0]. */
export const ZONES = [
  { label: 'Residential', color: '#d9b44a', business: false, homes: true },
  { label: 'Mixed use', color: '#e8833a', business: true, homes: true },
  { label: 'Retail', color: '#e2525c', business: true, homes: false },
  { label: 'Office', color: '#c85fb4', business: true, homes: false },
  { label: 'Industrial', color: '#8f78e0', business: true, homes: false },
  { label: 'Civic', color: '#4a9ee0', business: false, homes: false },
] as const;

/** The parks, drawn under the buildings: a green fill, a lighter edge, and a tree (and the word, close in) in each. */
export const PARK = { label: 'Park', color: '#3f9a4a', edge: '#7fd28a', crown: '#5cc068', trunk: '#8a6a43' } as const;

export type Park = NonNullable<Town['parks']>[number];

/** A park's area (tiles): its outline's rings by the shoelace, holes taken off (they run the other way round). */
export function parkArea(p: Pick<Park, 'rings'>): number {
  let sum = 0;
  for (const r of p.rings) {
    for (let i = 0; i + 1 < r.length; i += 2) {
      const j = (i + 2) % r.length;
      sum += r[i] * r[j + 1] - r[j] * r[i + 1];
    }
  }
  return Math.abs(sum) / 2;
}

/** The park of this town at (x, y), the town's frame (inside an odd number of its rings); or null. */
export function parkAt(t: Pick<Town, 'parks'>, x: number, y: number): Park | null {
  for (const p of t.parks ?? []) {
    let inside = false;
    for (const r of p.rings) {
      for (let i = 0, j = r.length - 2; i + 1 < r.length; j = i, i += 2) {
        const xi = r[i], yi = r[i + 1], xj = r[j], yj = r[j + 1];
        if (yi > y !== yj > y && x < ((xj - xi) * (y - yi)) / (yj - yi) + xi) inside = !inside;
      }
    }
    if (inside) return p;
  }
  return null;
}

/**
 * A balanced town (Zoning.JOBS_PER_HOME): a job for every resident who goes out to work at the rush, a
 * household's 1.2 workers over 3.6 (the rush the roads were laid out for: docs/downtowns.md).
 */
export const JOBS_PER_HOME = 1.2 / 3.6;
/** The band planners count as balanced (US EPA EnviroAtlas, 0.75-1.5 a worker), here jobs a home (Zoning.BALANCED_LOW/HIGH). */
export const BALANCED = { low: 0.75 * JOBS_PER_HOME, high: 1.5 * JOBS_PER_HOME };

export interface LandUse {
  buildings: number;
  /** Buildings by zone, in ZONES order. */
  byZone: number[];
  /** Buildings with homes only, with work only (shops, offices, industry), and with both. */
  residential: number;
  business: number;
  mixed: number;
  homes: number;
  jobs: number;
  residents: number;
  workers: number;
  /** One household a home (docs/downtowns.md): about 2.3. */
  peoplePerHome: number;
  jobsPerHome: number;
  balance: 'balanced' | 'too few jobs' | 'too many jobs';
}

/** A town's land use, or null if it isn't known yet (a player's town the simulation hasn't made). */
export function landUse(t: Pick<Town, 'zoning' | 'buildings'>): LandUse | null {
  if (!t.buildings || !t.zoning) return null;
  const byZone = ZONES.map(() => 0);
  for (const b of t.buildings) if (b[0] >= 0 && b[0] < byZone.length) byZone[b[0]]++;
  const mixed = byZone[1];
  const business = byZone[2] + byZone[3] + byZone[4];
  const { homes, jobs, residents, workers } = t.zoning;
  const jobsPerHome = homes ? jobs / homes : 0;
  return {
    buildings: t.buildings.length,
    byZone,
    residential: byZone[0],
    business,
    mixed,
    homes,
    jobs,
    residents,
    workers,
    peoplePerHome: homes ? residents / homes : 0,
    jobsPerHome,
    balance: jobsPerHome < BALANCED.low ? 'too few jobs' : jobsPerHome > BALANCED.high ? 'too many jobs' : 'balanced',
  };
}

/**
 * Model.BuildingKind, in its order: a building's [7]. Named only where it says more than the zone does (a
 * supermarket, not just "Retail"); null for the rest (houses, shops, workshops).
 */
export const KINDS: (string | null)[] = [null, null, null, 'Church', 'Hall', 'School', 'Supermarket', 'Petrol station', 'Fire station', 'Clinic'];

/** One building, said: what it's for and what it holds. */
export function describe(b: number[]): string {
  const zone = ZONES[b[0]]?.label ?? 'Building';
  const kind = b.length > 7 ? KINDS[b[7]] : null;
  const parts: string[] = [kind ? `${kind} (${zone})` : zone];
  if (b[5]) parts.push(`${b[5].toLocaleString()} ${b[5] === 1 ? 'home' : 'homes'}`);
  if (b[6]) parts.push(`${b[6].toLocaleString()} ${b[6] === 1 ? 'job' : 'jobs'}`);
  return parts.join(' · ');
}

/** The building of this town at (x, y), the town's frame; or null. */
export function buildingAt(t: Pick<Town, 'buildings'>, x: number, y: number): number[] | null {
  const i = buildingIndexAt(t, x, y);
  return i < 0 ? null : t.buildings![i];
}

/** Which of this town's buildings is at (x, y) (its place in the list the server sent), or -1. */
export function buildingIndexAt(t: Pick<Town, 'buildings'>, x: number, y: number): number {
  const list = t.buildings ?? [];
  for (let i = 0; i < list.length; i++) {
    const b = list[i];
    if (x >= b[1] && x < b[3] && y >= b[2] && y < b[4]) return i;
  }
  return -1;
}
