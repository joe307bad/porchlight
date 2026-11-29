// The simulation (pool.ts) and the game's rooms, joined up: which towns it runs
// (every town in a county: those that come with the game and each account's placed
// ones, looked at again whenever a county changes and every minute), where the
// players in each are (ten times a second, for the traffic to stop for) and the
// townsfolk in their company (held where the players say: company.ts), which cars
// they've taken, and each tick passed on to the rooms of its town (CityRoom.simTick).

import type { GameDeps } from '../multiplayer/accounts.ts';
import type { CityRoom } from '../multiplayer/CityRoom.ts';
import { revOf, starterTowns } from '../multiplayer/persistence.ts';
import type { CompanyEntry } from '../multiplayer/company.ts';
import type { SimPlayer, SimPool, SimTown } from './pool.ts';

const PLAYERS_MS = 100;
const TOWNS_MS = 60_000;
/** A town the simulation hasn't moved on for this long isn't being run (its worker's down): its players run it. */
export const SIM_STALE_MS = 1_500;

export class SimLink {
  private timers: ReturnType<typeof setInterval>[] = [];
  private refreshing = false;
  /** Asked again while it was at it (a commit's new key): once more when it's done. */
  private again = false;

  readonly pool: SimPool;
  private readonly deps: GameDeps;
  private readonly rooms: () => Iterable<CityRoom>;

  constructor(pool: SimPool, deps: GameDeps, rooms: () => Iterable<CityRoom>) {
    this.pool = pool;
    this.deps = deps;
    this.rooms = rooms;
    pool.onTick = (towns) => this.ticked(towns);
  }

  start(): void {
    this.pool.start();
    // The towns that come with the game straight away; the accounts' once the database answers.
    this.pool.setTowns(starterTowns().filter((t) => revOf(t.key) === 0).map((t) => t.key));
    void this.refreshTowns();
    this.timers.push(setInterval(() => void this.refreshTowns(), TOWNS_MS));
    this.timers.push(setInterval(() => this.sendPlayers(), PLAYERS_MS));
    for (const t of this.timers) t.unref();
  }

  close(): void {
    for (const t of this.timers) clearInterval(t);
    this.timers = [];
    this.pool.close();
  }

  /** The town with this key, if the simulation is running it right now. */
  running(key: string, now = Date.now()): SimTown | null {
    const town = this.pool.town(key);
    return town && town.ready && now - town.at < SIM_STALE_MS ? town : null;
  }

  /** Every town in a county, run; an edited one (its key has a `rev`) with its skeleton. */
  async refreshTowns(): Promise<void> {
    if (!this.deps.persistence.ready) return;
    if (this.refreshing) {
      this.again = true;
      return;
    }
    this.refreshing = true;
    try {
      const keys = [...new Set([...starterTowns().map((t) => t.key), ...(await this.deps.persistence.countyTownKeys())])];
      const skeletons = new Map<string, unknown>();
      for (const key of keys) {
        if (revOf(key) === 0 || this.pool.town(key)) continue;
        const found = await this.deps.persistence.skeletonOf(key);
        if (found) skeletons.set(key, found.skeleton);
      }
      this.pool.setTowns(keys, skeletons);
    } catch (err) {
      console.error('sim: couldn\'t list the towns:', (err as Error).message);
    } finally {
      this.refreshing = false;
      if (this.again) {
        this.again = false;
        void this.refreshTowns();
      }
    }
  }

  /** A room's cars someone's in changed: the simulation's told (every room of that town's, together). */
  takenChanged(key: string): void {
    const all = new Set<string>();
    for (const room of this.rooms()) if (room.town === key) for (const id of room.takenList()) all.add(id);
    this.pool.setTaken(key, [...all]);
  }

  private sendPlayers(): void {
    const by = new Map<string, SimPlayer[]>();
    const company = new Map<string, CompanyEntry[]>();
    for (const room of this.rooms()) {
      if (!this.pool.town(room.town)) continue;
      const list = by.get(room.town) ?? [];
      for (const p of room.watchPlayers()) list.push({ x: p.x, y: p.z });
      for (const c of room.parkedCars()) list.push(c);
      by.set(room.town, list);
      // The townsfolk in the players' company, held where they say (every room of the town's together).
      const held = company.get(room.town) ?? [];
      for (const e of room.companyList()) held.push(e);
      if (held.length) company.set(room.town, held);
    }
    this.pool.setPlayers(by);
    this.pool.setCompany(company);
  }

  private ticked(towns: SimTown[]): void {
    const moved = new Map(towns.map((t) => [t.key, t]));
    for (const room of this.rooms()) {
      const town = moved.get(room.town);
      if (!town) continue;
      // Townsfolk added or gone: the whole town (a delta of other counts would be turned down).
      if (town.fullDue) room.simFull(town);
      else room.simTick(town);
    }
    for (const t of towns) t.fullDue = false;
  }
}

/** The simulation, if this server runs one (multiplayer/index.ts sets it). */
let link: SimLink | null = null;

export const sim = (): SimLink | null => link;

export function setSim(l: SimLink | null): void {
  link = l;
}
