// One town, shared. Everyone who opens the same town (seed and params) in
// explore mode lands in the same room (up to 100; past that a second copy of
// the town opens). Each client plays one of their account's characters and
// tells the room where it is about 30 times a second; the room checks each
// move as it arrives, and sends every client the players near them
// (interest.ts) as delta patches, also about 30 a second. Each position
// carries the time its sender took it, which is what other clients play it
// back by: the room's own ticks never decide its timing.
//
// The town itself is shared too. Where the server runs it (sim/, the game's own
// code in a .NET worker), the room is its host: each player arriving gets the
// whole town, then what changed, ten times a second (simTick). Where it doesn't
// (no worker, or it's down), one client, the host, runs its traffic and
// townsfolk and sends them out about 10 times a second, which the room passes
// on to everyone else (if the host goes quiet or leaves, another client takes
// over from where things were). Night or day, the town's cars someone has got
// into and everyone's parked car are in the room's state.
//
// The tick never waits on the database. A character is read once when it
// joins, and written in batches every 30 s (if it moved), when it leaves, and
// on shutdown. If the database is down the game goes on and the writes wait.

import { ClientState, CloseCode, Room, ServerError, type AuthContext, type Client, type ClientPrivate } from '@colyseus/core';
import { StateView } from '@colyseus/schema';
import { foreignOrigin, readSession, type GameDeps } from './accounts.ts';
import { Interest } from './interest.ts';
import { ARRIVE_GRACE_SECONDS, MAX_SPEED, RateLimit, Strikes, clampToBounds, creditAfter, creditAt, inBounds, judgeMove, newTrack, parseMove, type Bounds, type Track } from './movement.ts';
import { played, RaceWatch, type CourseLine } from './played.ts';
import { cleanLook, revOf, starterTowns, type EndReason, type Snapshot } from './persistence.ts';
import { describeClient, parseClient, parsePerf, SessionPerf, short, type ClientInfo } from './telemetry.ts';
import { County, mineSlot, PRIVATE_LINE } from '../county.ts';
import { isHomeTrain, isTrainRide, parseTrainRide, railLine } from '../rail.ts';
import { COMPANY_STALE_MS, encodeCompany, nearby, parseCompany, unclaimed, type CompanyEntry } from './company.ts';
import { Interactions, type Party } from './interact.ts';
import {
  ANIM_DRIVE,
  ANIM_IDLE,
  CAR_SEATS,
  CLOSE_IN_USE,
  CLOSE_JOIN_UNACKED,
  IN_USE,
  CLOSE_KICKED,
  CLOSE_SIGNED_IN_ELSEWHERE,
  CLOSE_STALE_JOIN,
  CLOSE_TOWN_REBUILT,
  HOST_SILENT_MS,
  MSG_ACT,
  MSG_ANSWER,
  MSG_ASK,
  MSG_CAR,
  MSG_COMPANY,
  MSG_CORRECT,
  MSG_DOTS,
  MSG_LOOK,
  MSG_MISSION_DONE,
  MSG_MOVE,
  MSG_NOTICE,
  MSG_NIGHT,
  MSG_PERF,
  MSG_PICNIC,
  MSG_PING,
  MSG_PONG,
  MSG_SIT,
  MSG_SPAWN,
  MSG_STAND,
  MSG_TAKE,
  MSG_TELEPORT,
  MSG_TOWN_REBUILDING,
  MSG_UNLOCK,
  MSG_UNLOCKS,
  MSG_WORLD,
  MSG_WORLD_DELTA,
  MSG_WORLD_WANT,
  STALE_JOIN,
  SERVER_HOST,
  UNLOCKS,
  lookAllowed,
  SEND_MS,
  WORLD_MAX_BYTES,
  WORLD_PER_SECOND,
  quantizeYaw,
  yawFromWire,
  type CorrectMessage,
  type DotsMessage,
  type MoveMessage,
  type SpawnMessage,
} from './protocol.ts';
import { CityState, ParkedCar, Player } from './schema.ts';
import type { Mission } from '../missions.ts';
import { sim } from '../sim/link.ts';
import type { SimTown } from '../sim/pool.ts';
import { doing, timed } from '../slow.ts';

/** The room's housekeeping tick (idle players, who sees whom). Moves don't wait for it. */
const TICK_MS = 50;
const FLUSH_MS = 30_000;
const DOTS_MS = 1_000;
/** How often the room asks each game for a pong, to measure the round trip. */
const PING_MS = 10_000;
/** Seconds a dropped client has to come back. */
const RECONNECT_SECONDS = 20;
/** How close (tiles) to a car you have to be to get in with its driver. */
const RIDE_REACH = 3;
/** Least time between telling someone their ride's refused (ms). */
const RIDE_REFUSAL_GAP_MS = 500;
/** No moves for this long: show them standing. */
const IDLE_AFTER_MS = 2_000;
/** A new look is saved this long after the last change. */
const LOOK_SAVE_DELAY_MS = 2_000;
/** Most minimap jumps a second. */
const TELEPORT_GAP_MS = 1_000;
/** Shutdown doesn't wait longer than this on the database. */
const SHUTDOWN_SAVE_MS = 8_000;
/** How close (tiles) the server must have someone to a car they get into: the game's own reach (1), and what the network lags. */
const TAKE_REACH = 6;
/** Least time between one player's cars (ms). */
const TAKE_GAP_MS = 1_000;
/** How often a room without its town's ground (the race course, the parked cars) asks the simulation again (ms). */
const GROUND_RETRY_MS = 5_000;
/** Most cars a town's `taken` list holds. */
const MAX_TAKEN = 4_000;
/**
 * Longest a client may go without acking its join (ms). Until it does, Colyseus keeps every message to it
 * (each patch, dot and ping) and never sends or frees them: a hidden web tab, whose loop doesn't run, held
 * hundreds of MB that way in beta #2.
 */
export const joinAck = { ms: 30_000 };

interface JoinAuth {
  accountId: string;
  characterId: string;
  name: string;
  look: string | null;
  /** The WebSocket's User-Agent (the browser's; the native game sends none). */
  userAgent: string | null;
}

interface JoinOptions {
  town?: unknown;
  width?: unknown;
  height?: unknown;
  character?: unknown;
  /**
   * Driving (or flying) in from the next room's ground: where they are now, in this room's frame
   * ({ x, y, z, yaw }). They carry on from there, if it's this room's ground.
   */
  arrive?: unknown;
  /** Which tab or device this is (it makes this up, and keeps it for as long as the tab lasts). */
  tab?: unknown;
  /**
   * When the game set out on this join (ms since 1970, its own clock, each later than the last). A game moving from
   * room to room can have two joins on their way at once, and they can arrive in either order: this is how the
   * server tells the one it gave up on from the one it wants. Older games don't say.
   */
  joinAt?: unknown;
  /** The game follows the server's town by its deltas (MSG_WORLD_DELTA). Older games don't say so. */
  follows?: unknown;
  /** What it's played on (telemetry.ts ClientInfo). Older games don't say. */
  client?: unknown;
}

/** Everything about a player the clients don't get. */
interface PlayerRuntime {
  sessionId: string;
  accountId: string;
  characterId: string;
  player: Player;
  view: StateView;
  client: Client | null;
  sessionRow: string | null;
  joinedAt: number;
  /** When this connection opened (joining, or coming back): its join's to be acked within joinAck.ms of it. */
  connectedAt: number;
  track: Track;
  lastInputAt: number;
  /** When a ride they asked for was last refused (ms). */
  rideRefusedAt: number;
  lastTeleportAt: number;
  /** When they last got into one of the town's cars (ms). */
  lastTakeAt: number;
  /** They've been placed by a move, so the next one's distance means something. */
  moves: boolean;
  /** Their way along the town's race course, once it's known. */
  race: RaceWatch | null;
  /** What they say they've earned, checked one thing at a time, in order. */
  earning: Promise<void>;
  /** When they were last sent the whole town on asking (ms): once a second at most. */
  worldWantAt: number;
  /** Their game follows the server's town (JoinOptions.follows). While anyone's doesn't, a player hosts. */
  follows: boolean;
  rate: RateLimit;
  /** World messages this second (while they're the host). */
  worldRate: RateLimit;
  strikes: Strikes;
  /** Bumped on every saveable change; `savedChange` is the last one written. */
  change: number;
  savedChange: number;
  version: number;
  lookTimer: ReturnType<typeof setTimeout> | null;
  /** What their account has unlocked (UNLOCKS). */
  unlocks: string[];
  /** Saved and signed off (left, timed out, kicked, shut down): nothing more to do. */
  finished: boolean;
  /** What it's played on, and how it's running (telemetry.ts). */
  clientInfo: ClientInfo;
  perf: SessionPerf;
  /** Connections dropped and come back. */
  drops: number;
  /** More on why it ended (a kick's reason, a close code), for its row and the log. */
  endDetail: string | null;
  /** The townsfolk in their company (company.ts), and when they last said (ms). */
  company: CompanyEntry[];
  companyAt: number;
}

/** Who's playing a character: the room and session, the tab or device, and when that game set out on the join (null: an older game). */
interface Presence {
  room: CityRoom;
  sessionId: string;
  tab: string;
  joinAt: number | null;
}

/** Characters being played right now, across every room in this process. */
const online = new Map<string, Presence>();

export const isOnline = (characterId: string): boolean => online.has(characterId);

/** Is someone other than this tab playing this character, and still connected? */
const inUse = (o: Presence | undefined, tab: string): boolean => !!o && o.tab !== tab && o.room.connected(o.sessionId);

/**
 * Is this a join the same game has given up on? The session it would take over is from the same tab, and was set out
 * on later. A game moving on from room to room before its last join has landed leaves that one on its way (beta #3's
 * desktop game, joining two rooms in the same millisecond): arriving after the newer one, it mustn't take over from it.
 */
export const staleJoin = (prior: { tab: string; joinAt: number | null } | undefined, tab: string, joinAt: number | null): boolean =>
  !!prior && prior.tab === tab && tab !== '' && prior.joinAt !== null && joinAt !== null && prior.joinAt > joinAt;

/** A join's `joinAt`, if the game said one. */
const parseJoinAt = (raw: unknown): number | null => (typeof raw === 'number' && Number.isFinite(raw) ? raw : null);

/** This character right now, as `tab` sees it: the town (its room's key) and session they're playing in, and whether someone else has them. */
export const presence = (characterId: string, tab: string): { town: string | null; session: string | null; inUse: boolean } => {
  const o = online.get(characterId);
  return { town: o?.room.town ?? null, session: o?.sessionId ?? null, inUse: inUse(o, tab) };
};

/**
 * Where this character is right now, if they're playing: their room (a town's key, or the north room's), their
 * session there, and where in its terms. For following someone from town to town (their session changes as they go).
 */
export const whereIs = (characterId: string): { town: string; session: string; x: number; z: number; name: string } | null => {
  const o = online.get(characterId);
  const at = o?.room.positionOf(o.sessionId);
  return o && at ? { town: o.room.town, session: o.sessionId, ...at } : null;
};

/** Send a message to whoever's playing this character right now; false if nobody is. */
export const tell = (characterId: string, type: string, message: unknown): boolean => {
  const o = online.get(characterId);
  return !!o && o.room.tellSession(o.sessionId, type, message);
};

/** How many characters are playing in this town (its room's key) right now. */
export const playingIn = (town: string): number => [...online.values()].filter((o) => o.room.town === town).length;

/** Night or day in each town, kept while this process runs (a town's room closes when everyone's left). */
/** Night or day: the same all over the county, so driving to the next town doesn't change it. */
let night = false;
/** The rooms open in this process (to tell them all when night falls, or someone's county changes). */
const rooms = new Set<CityRoom>();

/** The rooms open in this process (the traffic feed reads them: feed.ts). */
export const openRooms = (): Iterable<CityRoom> => rooms;

/** Each room's number in the traffic feed, never reused while this process runs. */
let nextWatchId = 1;

/** A player as the traffic feed sees them. */
export interface WatchedPlayer {
  sessionId: string;
  characterId: string;
  name: string;
  look: string;
  x: number;
  y: number;
  z: number;
  rotY: number;
  anim: number;
  car: number;
  /** A passenger: the driver's session id; otherwise ''. */
  ride: string;
}
/** How far past its ground (tiles) a room still takes a move: the moment between crossing over and joining the next room. */
const TERRITORY_SLACK = 16;
/**
 * Aboard a train, how far past its ground a room still takes a move. A train covers ground faster than any car, so
 * the moment between crossing over and the next room taking you over (settling, then joining) carries a rider well past
 * TERRITORY_SLACK; they're held to the line instead (onTrain).
 */
const TRAIN_TERRITORY_SLACK = 240;

/** An account made or deleted a town: the rooms in its part of the county work out their ground again. */
export function countyChanged(account: string): void {
  for (const r of rooms) if (r.countyAccount === account) void r.loadCounty();
  // A town placed or gone: the simulation runs it, or stops.
  void sim()?.refreshTowns();
}

/** Where someone driving in says they are (this room's frame), or null. */
function parseArrive(raw: unknown): { x: number; y: number; z: number; yaw: number } | null {
  if (typeof raw !== 'object' || raw === null) return null;
  const a = raw as Record<string, unknown>;
  const ok = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);
  return ok(a.x) && ok(a.z) && ok(a.yaw) ? { x: a.x, y: ok(a.y) ? a.y : 0, z: a.z, yaw: a.yaw } : null;
}

/** Messages Colyseus is holding for a client that hasn't acked its join (0 once it has). */
const unsent = (client: Client | null): number => (client as ClientPrivate | null)?._enqueuedMessages?.length ?? 0;

const byteLength = (v: unknown): number => (v instanceof Uint8Array ? v.byteLength : -1);

let deps: GameDeps | null = null;

/** Hand the room what it needs (before any room is created). */
export function configureCityRoom(d: GameDeps): void {
  deps = d;
}

const withTimeout = <T>(p: Promise<T>, ms: number): Promise<T> =>
  Promise.race([p, new Promise<T>((_, reject) => setTimeout(() => reject(new Error(`timed out after ${ms} ms`)), ms).unref())]);

export class CityRoom extends Room<{ state: CityState }> {
  maxClients = 100;
  patchRate = SEND_MS;
  autoDispose = true;
  /** Colyseus's own hard limit; RateLimit below drops and kicks well before it. */
  maxMessagesPerSecond = 200;

  town = '';
  /** The room's number in the traffic feed (feed.ts). */
  readonly watchId = nextWatchId++;
  /** The host's latest traffic and townsfolk, as the game packed them (WorldSync.cs), and when it came (ms). */
  world: { cars: Uint8Array; people: Uint8Array; at: number } | null = null;
  bounds: Bounds = { width: 0, height: 0 };
  /** The bounds a train's rider is held to (TRAIN_TERRITORY_SLACK), once the county's known. */
  trainBounds: Bounds | null = null;
  private readonly runtime = new Map<string, PlayerRuntime>();
  private readonly interest = new Interest();
  /** Hugs, high fives and picnics (interact.ts). */
  private readonly interactions = new Interactions({
    party: (session) => this.party(session),
    parties: () => this.parties(),
    send: (session, type, message) => void this.tellSession(session, type, message),
    picnics: () => this.state.picnics,
    bounds: () => this.bounds,
  });
  /** The town's race course and its parked cars, as the simulation has them (null: not known). */
  private ground: { course: CourseLine | null; parked: [number, number][] } | null = null;
  private groundAskedAt = 0;
  /** The `taken` list, as a set. */
  private readonly taken = new Set<string>();
  /** When the host was chosen, and last sent the world. */
  private hostSince = 0;
  private hostHeardAt = 0;
  private shuttingDown = false;
  /** Being rebuilt (rebuild): everyone's on their way to the town's new key. */
  private rebuilding: Promise<void> | null = null;
  private flushing = false;
  private createdAt = Date.now();
  private flushFailures = 0;
  private flushSkip = 0;
  /** When the whole town is due again to everyone (just after the server took it over: a client still hosting ignores the first). */
  private simFullAt = 0;
  private tickTotal = 0;
  private tickMax = 0;
  private ticks = 0;

  private get deps(): GameDeps {
    if (!deps) throw new Error('configureCityRoom() was never called');
    return deps;
  }

  /** The account whose part of the county this room's in (null: the public part, or no county). */
  countyAccount: string | null = null;
  /** Where the room's frame starts in the county (world tiles), once the county's known. */
  private origin: { x: number; y: number } | null = null;

  /**
   * The room's ground: its town, its half of each of its highways and the countryside nearest
   * it (county.ts), once the county's known; until then (or for a town no one's saved), the town.
   */
  async loadCounty(): Promise<void> {
    try {
      const found = await this.deps.persistence.countyFor(this.town);
      if (!found) return;
      const county = timed(`${this.roomId}: laying out its county`, () =>
        County.of(
          [...starterTowns().map((t) => ({ place: t.place, key: t.key })), ...found.mine.filter((m) => m.slot >= 0 && m.slot < 3).map((m) => ({ place: mineSlot(m.slot), key: m.key }))],
          found.account ?? undefined,
        ),
      );
      if (!county.rooms().includes(this.town)) return;
      const home = county.home(this.town);
      this.countyAccount = found.account;
      this.origin = county.roomOrigin(this.town);
      this.bounds = { x0: home.x0, z0: home.z0, width: home.x1 - home.x0, height: home.z1 - home.z0, owns: county.territory(this.town, TERRITORY_SLACK) };
      this.trainBounds = { ...this.bounds, owns: county.territory(this.town, TRAIN_TERRITORY_SLACK) };
    } catch (err) {
      console.error(`city: couldn't lay out ${this.town}'s county:`, (err as Error).message);
    }
  }

  async onCreate(options: JoinOptions): Promise<void> {
    const town = typeof options.town === 'string' ? options.town : '';
    const width = Number(options.width);
    const height = Number(options.height);
    if (!town || town.length > 512 || !(width >= 16 && width <= 1024) || !(height >= 16 && height <= 1024)) {
      throw new ServerError(400, 'bad town');
    }
    this.town = town;
    this.bounds = { width, height };
    rooms.add(this);
    doing(`room ${this.roomId} opened`);
    await this.loadCounty();
    this.state = new CityState();
    this.state.night = night;
    this.state.taken = '';
    this.state.host = '';

    this.onMessage(MSG_MOVE, (client, raw: unknown) => {
      const rt = this.admit(client);
      const move = rt && parseMove(raw);
      if (!rt || !move) return;
      // Applied as it arrives (in order: the socket keeps it), not on the next tick.
      this.applyMove(rt, move, Date.now());
    });
    this.onMessage(MSG_COMPANY, (client, raw: unknown) => {
      const rt = this.admit(client);
      if (!rt || !rt.track.anchored) return;
      const list = parseCompany(raw, { x: rt.player.x, z: rt.player.z }, this.bounds);
      if (list) this.setCompany(rt, list, Date.now());
    });
    // Hugs, high fives and picnics (interact.ts).
    this.onMessage(MSG_ASK, (client, raw: unknown) => {
      const p = this.admitted(client);
      if (p) this.interactions.ask(p, raw, Date.now());
    });
    this.onMessage(MSG_ANSWER, (client, raw: unknown) => {
      const p = this.admitted(client);
      if (p) this.interactions.answer(p, raw, Date.now());
    });
    this.onMessage(MSG_ACT, (client, raw: unknown) => {
      const p = this.admitted(client);
      if (p) this.interactions.act(p, raw, Date.now());
    });
    this.onMessage(MSG_PICNIC, (client, raw: unknown) => {
      const p = this.admitted(client);
      if (p) this.interactions.lay(p, raw);
    });
    this.onMessage(MSG_SIT, (client, raw: unknown) => {
      const p = this.admitted(client);
      if (p) this.interactions.sit(p, raw);
    });
    this.onMessage(MSG_STAND, (client) => {
      const p = this.admitted(client);
      if (p) this.interactions.stand(p);
    });
    this.onMessage(MSG_TELEPORT, (client, raw: unknown) => {
      const rt = this.admit(client);
      const m = raw as { x?: unknown; z?: unknown } | null;
      if (!rt || typeof m?.x !== 'number' || typeof m.z !== 'number' || !Number.isFinite(m.x) || !Number.isFinite(m.z)) return;
      this.applyTeleport(rt, m.x, m.z, Date.now());
    });
    this.onMessage(MSG_LOOK, (client, raw: unknown) => {
      const rt = this.admit(client);
      const look = cleanLook((raw as { model?: unknown } | null)?.model);
      if (!rt || !look || look === rt.player.appearance || !lookAllowed(look, rt.unlocks)) return;
      rt.player.appearance = look;
      rt.change++;
      // Debounced: someone flicking through characters is saved once they settle.
      if (rt.lookTimer) clearTimeout(rt.lookTimer);
      rt.lookTimer = setTimeout(() => {
        rt.lookTimer = null;
        if (!rt.finished) void this.save([rt]);
      }, LOOK_SAVE_DELAY_MS);
    });
    this.onMessage(MSG_UNLOCK, (client, raw: unknown) => {
      const rt = this.admit(client);
      const what = (raw as { what?: unknown } | null)?.what;
      if (!rt || typeof what !== 'string' || !UNLOCKS.includes(what) || rt.unlocks.includes(what)) return;
      this.earn(rt, async () => {
        const mission = (await this.deps.missions.list()).find((m) => m.unlocks === what);
        if (rt.unlocks.includes(what)) return;
        if (!mission || !this.finished(rt, mission, false)) return console.warn(`city: ${rt.characterId} hasn't earned ${what}`);
        rt.unlocks.push(what);
        // The account's: its other characters playing right now have it too.
        for (const o of online.values()) o.room.granted(rt, o.sessionId, what);
        await this.deps.persistence.unlock(rt.accountId, what);
      });
    });
    this.onMessage(MSG_MISSION_DONE, (client, raw: unknown) => {
      const rt = this.admit(client);
      const id = (raw as { id?: unknown } | null)?.id;
      if (!rt || typeof id !== 'string') return;
      // Only real missions: nothing's kept for any other name a client makes up.
      this.earn(rt, async () => {
        const mission = await this.deps.missions.get(id);
        if (!mission) return;
        if (!this.finished(rt, mission, true)) return console.warn(`city: ${rt.characterId} hasn't finished ${id}`);
        await this.deps.persistence.completeMission(rt.accountId, rt.characterId, id);
      });
    });

    this.onMessage(MSG_NIGHT, (client, raw: unknown) => {
      const rt = this.admit(client);
      const on = (raw as { on?: unknown } | null)?.on;
      if (!rt || typeof on !== 'boolean') return;
      night = on;
      for (const r of rooms) r.state.night = on;
    });
    this.onMessage(MSG_TAKE, (client, raw: unknown) => {
      const rt = this.admit(client);
      const car = (raw as { car?: unknown } | null)?.car;
      if (!rt || typeof car !== 'string' || !/^[pt]\d{1,5}$/.test(car) || this.taken.has(car) || this.taken.size >= MAX_TAKEN || !this.mayTake(rt, car, Date.now())) return;
      rt.lastTakeAt = Date.now();
      this.taken.add(car);
      this.state.taken = [...this.taken].join(',');
      sim()?.takenChanged(this.town);
    });
    this.onMessage(MSG_CAR, (client, raw: unknown) => {
      const rt = this.admit(client);
      const m = raw as { model?: unknown; x?: unknown; z?: unknown; yaw?: unknown } | null;
      if (!rt || typeof m?.model !== 'number' || !Number.isInteger(m.model) || m.model < 0 || m.model > 255) return;
      if (m.model === 0) {
        this.state.cars.delete(client.sessionId);
        return;
      }
      if (typeof m.x !== 'number' || typeof m.z !== 'number' || typeof m.yaw !== 'number' || !Number.isFinite(m.yaw)) return;
      const c = clampToBounds(this.bounds, m.x, m.z);
      const car = this.state.cars.get(client.sessionId) ?? new ParkedCar();
      car.model = m.model;
      car.x = c.x;
      car.z = c.z;
      car.yaw = quantizeYaw(m.yaw);
      if (!this.state.cars.has(client.sessionId)) this.state.cars.set(client.sessionId, car);
    });
    // How the game's running (once a minute), and the round trip to it (the room asks: PING_MS).
    this.onMessage(MSG_PERF, (client, raw: unknown) => {
      const rt = this.admit(client);
      const report = rt && parsePerf(raw);
      if (!rt || !report) return;
      rt.perf.report(report);
      console.log(
        `perf ${short(rt.sessionRow)}: ${report.fps} fps, ${report.slow} slow frame(s), worst ${report.worstMs} ms, ${rt.perf.takeRecentRtt()}${report.memMb !== undefined ? `, ${report.memMb} MB` : ''}${report.host ? ', hosting' : ''}${report.quality !== undefined ? `, quality ${report.quality}` : ''}, ${rt.clientInfo.platform}`,
      );
    });
    this.onMessage(MSG_PONG, (client, raw: unknown) => {
      const rt = this.admit(client);
      // The game sends back the t it was sent; its MessagePack may make it a 64-bit int (a bigint here).
      const t = (raw as { t?: unknown } | null)?.t;
      if (rt && (typeof t === 'number' || typeof t === 'bigint')) rt.perf.rtt(Date.now() - Number(t));
    });

    this.onMessage(MSG_WORLD_WANT, (client) => {
      const rt = this.runtime.get(client.sessionId);
      const now = Date.now();
      if (!rt || this.state.host !== SERVER_HOST || now - rt.worldWantAt < 1_000) return;
      const town = sim()?.running(this.town, now);
      if (!town) return;
      rt.worldWantAt = now;
      client.send(MSG_WORLD, this.worldOf(town));
    });
    this.onMessage(MSG_WORLD, (client, raw: unknown) => {
      const rt = this.admit(client);
      if (!rt || client.sessionId !== this.state.host) return;
      const m = raw as { cars?: unknown; people?: unknown; looks?: unknown } | null;
      const cars = byteLength(m?.cars);
      const people = byteLength(m?.people);
      if (cars < 0 || people < 0 || cars + people > WORLD_MAX_BYTES || !Array.isArray(m?.looks) || m.looks.length > 256) return;
      if (rt.worldRate.hit(Date.now()) !== 'ok') return;
      this.hostHeardAt = Date.now();
      this.world = { cars: m.cars as Uint8Array, people: m.people as Uint8Array, at: this.hostHeardAt };
      this.broadcast(MSG_WORLD, { cars: m.cars, people: m.people, looks: m.looks.filter((l) => typeof l === 'string' && l.length < 64) }, { except: client });
    });

    this.setSimulationInterval(() => this.tick(), TICK_MS);
    this.clock.setInterval(() => void this.flush(), FLUSH_MS);
    this.clock.setInterval(() => this.sendDots(), DOTS_MS);
    this.clock.setInterval(() => this.ping(), PING_MS);
  }

  /** Ask every connected game for a pong (MSG_PONG, with this `t`): the round trip, for the perf log. Older games don't answer. */
  private ping(): void {
    const t = Date.now();
    for (const rt of this.runtime.values()) if (!rt.finished && rt.client) rt.client.send(MSG_PING, { t });
  }

  async onAuth(_client: Client, options: JoinOptions, context: AuthContext): Promise<JoinAuth> {
    const d = this.deps;
    const session = readSession(d.sessionSecret, context.headers.get('cookie'), context.token);
    if (!session) throw new ServerError(401, 'Not signed in.');
    if (foreignOrigin(d.appUrl, context.headers.get('origin'))) throw new ServerError(403, 'Wrong origin.');
    if (!d.persistence.ready) {
      console.warn('city: join refused, the database not ready yet');
      throw new ServerError(503, 'The game is starting up. Try again in a moment.');
    }
    try {
      const account = await d.persistence.account(session.sub, session.name);
      if (account.banned) throw new ServerError(403, 'This account is banned.');
      const character = await d.persistence.character(account.id, String(options.character ?? ''));
      if (!character) throw new ServerError(404, 'No such character.');
      // This room's town, whatever they asked for: matchmaking finds any room at all for someone who doesn't name one.
      if (options.town !== this.town) throw new ServerError(400, 'bad town');
      // A town someone made is theirs alone: only Porchlight (and the others that come with the game) is everyone's.
      if (!(await d.persistence.mayEnter(account.id, this.town))) throw new ServerError(403, "That town is someone else's.");
      return { accountId: account.id, characterId: character.id, name: character.name, look: character.look, userAgent: context.headers.get('user-agent') };
    } catch (err) {
      if (err instanceof ServerError) throw err;
      console.error('city: join refused, database unavailable:', (err as Error).message);
      throw new ServerError(503, 'Service unavailable. Try again in a moment.');
    }
  }

  async onJoin(client: Client, options: JoinOptions, auth: JoinAuth): Promise<void> {
    const d = this.deps;
    const tab = typeof options.tab === 'string' ? options.tab.slice(0, 64) : '';
    const joinAt = parseJoinAt(options.joinAt);
    // This tab again (a reload, or another town), or someone who's lost their connection: saved and signed out
    // first, so what's loaded below is up to date. Another join can land while that's being done (the same game's,
    // on its way to two rooms at once): then it's looked at again, the newer of the two going ahead.
    let prior: Presence | undefined;
    for (let tries = 0; ; tries++) {
      const now = online.get(auth.characterId);
      if (!now) break;
      // One person to a character: someone connected on another tab or device keeps them.
      if (inUse(now, tab)) throw new ServerError(CLOSE_IN_USE, IN_USE);
      // One this game has left behind: the newer session stays.
      if (staleJoin(now, tab, joinAt)) {
        console.log(`city: a join for character ${short(auth.characterId)} in ${this.roomId} turned down: older than its session in ${now.room.roomId} (the same game moved on before it landed)`);
        throw new ServerError(CLOSE_STALE_JOIN, STALE_JOIN);
      }
      if (tries >= 3) throw new ServerError(CLOSE_IN_USE, IN_USE); // round and round: someone else is quicker each time
      prior ??= now;
      await now.room.evict(now.sessionId);
      // Still joining there (nothing to evict yet): this one takes over, as ever.
      if (online.get(auth.characterId) === now) break;
    }
    online.set(auth.characterId, { room: this, sessionId: client.sessionId, tab, joinAt });
    doing(`join in ${this.roomId}`);

    try {
      const saved = await d.persistence.loadState(auth.characterId);
      const earned = await d.persistence.unlocks(auth.accountId);
      const player = new Player();
      player.id = auth.characterId;
      player.name = auth.name;
      player.company = '';
      player.act = '';
      const unlocks = earned.filter((u) => UNLOCKS.includes(u));
      const look = saved?.look ?? auth.look ?? '';
      player.appearance = look && lookAllowed(look, unlocks) ? look : '';
      let at: SpawnMessage['at'] = null;
      const arrive = parseArrive(options.arrive);
      const arriving = arrive !== null && inBounds(this.bounds, arrive.x, arrive.y, arrive.z);
      if (arriving) at = { x: arrive.x, z: arrive.z, yaw: arrive.yaw };
      else if (saved && saved.town === this.town && inBounds(this.bounds, saved.x, 0, saved.z)) {
        at = { x: saved.x, z: saved.z, yaw: saved.rotY };
      }
      const clientInfo = parseClient(options.client, auth.userAgent);
      const sessionRow = await d.persistence.openSession(auth.characterId, this.roomId, clientInfo);
      console.log(
        `session ${short(sessionRow)} start: character ${short(auth.characterId)} in ${this.roomId}${arriving ? ' (driving in)' : ''}${prior ? ' (took over its last session)' : ''}, ${describeClient(clientInfo)}`,
      );

      this.state.players.set(client.sessionId, player);
      const view = new StateView();
      view.add(player); // always see yourself
      client.view = view;
      this.runtime.set(client.sessionId, {
        sessionId: client.sessionId,
        accountId: auth.accountId,
        characterId: auth.characterId,
        player,
        view,
        client,
        sessionRow,
        joinedAt: Date.now(),
        connectedAt: Date.now(),
        track: newTrack(),
        worldWantAt: 0,
        follows: options.follows === 1 || options.follows === true,
        lastInputAt: Date.now(),
        rideRefusedAt: 0,
        lastTeleportAt: 0,
        lastTakeAt: 0,
        moves: false,
        race: null,
        earning: Promise.resolve(),
        // Moves come about 30 a second, the host's world 10 and their company 10: room for those and the odd teleport, look or car.
        rate: new RateLimit(75),
        worldRate: new RateLimit(WORLD_PER_SECOND),
        strikes: new Strikes(),
        change: 0,
        savedChange: 0,
        version: saved?.version ?? 0,
        lookTimer: null,
        unlocks,
        finished: false,
        clientInfo,
        perf: new SessionPerf(),
        drops: 0,
        endDetail: null,
        company: [],
        companyAt: 0,
      });
      // Driving in from next door: they're where they say (it's this room's ground), and their
      // first move is held to the speed limit from there, like any other.
      // They went on driving while joining, though: that much is let off their first move.
      if (arriving) Object.assign(this.runtime.get(client.sessionId)!.track, { anchored: true, x: arrive.x, y: arrive.y, z: arrive.z, t: Date.now(), grace: MAX_SPEED * ARRIVE_GRACE_SECONDS, credit: 0 });
      // Nobody sees them (and they're on no one's minimap) until their first
      // move says where they are: the client checks the spot against the town.
      client.send(MSG_SPAWN, { at, look: player.appearance || null, unlocks } satisfies SpawnMessage);
      client.send(MSG_PING, { t: Date.now() }); // a round trip from the start
      // What happened while they were away (their house moved when an editor changed the streets), told once.
      void d.persistence
        .takeNotices(auth.characterId)
        .then((list) => {
          for (const text of list) client.send(MSG_NOTICE, { text });
        })
        .catch((err: Error) => console.error('city: notices:', err.message));
      // The town as the server has it, to carry on from (then what changes, each tick).
      const town = this.state.host === SERVER_HOST && this.allFollow() ? sim()?.running(this.town) : null;
      if (town) timed(`${this.roomId}: a joiner's world`, () => client.send(MSG_WORLD, this.worldOf(town)));
    } catch (err) {
      if (online.get(auth.characterId)?.sessionId === client.sessionId) online.delete(auth.characterId);
      this.state.players.delete(client.sessionId);
      this.runtime.delete(client.sessionId);
      if (err instanceof ServerError) throw err;
      console.error('city: join failed:', (err as Error).message);
      throw new ServerError(503, 'Service unavailable. Try again in a moment.');
    }
  }

  /** Check, and keep, something a player says they've earned: after whatever they said before it. */
  private earn(rt: PlayerRuntime, check: () => Promise<void>): void {
    rt.earning = rt.earning.then(check).catch((err: Error) => console.error(`city: couldn't keep what ${rt.accountId} earned:`, err.message));
  }

  /** Can they have played this mission to its end? Started, with time and ground enough since; and a race run, where its course is known. */
  private finished(rt: PlayerRuntime, mission: Mission, spend: boolean): boolean {
    if (mission.race && this.ground?.course && !played.hasRaced(rt.characterId)) return false;
    return played.couldHaveFinished(rt.accountId, mission, spend);
  }

  /** Is this one of the town's cars, beside them? (As far as the server can tell: without the simulation, only that they aren't taking one after another.) */
  private mayTake(rt: PlayerRuntime, car: string, now: number): boolean {
    if (!rt.track.anchored || now - rt.lastTakeAt < TAKE_GAP_MS) return false;
    const i = Number(car.slice(1));
    const near = (x: number, z: number) => Math.hypot(x - rt.player.x, z - rt.player.z) <= TAKE_REACH;
    if (car[0] === 'p') {
      if (!this.ground) return true;
      const at = this.ground.parked[i];
      return !!at && near(at[0], at[1]);
    }
    const cars = sim()?.running(this.town, now)?.cars;
    if (!cars) return true;
    if ((i + 1) * 7 > cars.byteLength) return false;
    const v = new DataView(cars.buffer, cars.byteOffset + i * 7, 4);
    return near(v.getUint16(0) / 100, v.getUint16(2) / 100);
  }

  /** The town's race course and parked cars, from the simulation (asked again now and then until it answers). */
  private learnGround(now: number): void {
    if (this.ground || now - this.groundAskedAt < GROUND_RETRY_MS || !sim()?.running(this.town, now)) return;
    this.groundAskedAt = now;
    sim()!
      .pool.ask(this.town, 'ground', 0)
      .then((a) => {
        if (a) this.ground = a as NonNullable<typeof this.ground>;
      })
      .catch((err: Error) => console.error(`city: couldn't learn ${this.town}'s ground:`, err.message));
  }

  /** A message to one of this room's sessions (Manage's goto); false if it isn't connected here. */
  tellSession(sessionId: string, type: string, message: unknown): boolean {
    const rt = this.runtime.get(sessionId);
    if (!rt?.client || rt.finished) return false;
    rt.client.send(type, message);
    return true;
  }

  /** Someone on `from`'s account earned this: if this session is another of the account's, it has it too. */
  granted(from: PlayerRuntime, sessionId: string, what: string): void {
    const rt = this.runtime.get(sessionId);
    if (!rt || rt === from || rt.accountId !== from.accountId || rt.unlocks.includes(what)) return;
    rt.unlocks.push(what);
    rt.client?.send(MSG_UNLOCKS, { unlocks: rt.unlocks });
  }

  /** Dropped without saying goodbye: hold their place for a while. */
  onDrop(client: Client): void {
    const rt = this.runtime.get(client.sessionId);
    if (!rt || rt.finished || this.shuttingDown) return; // onLeave follows straight away
    this.interactions.left(rt.sessionId, Date.now());
    rt.client = null;
    rt.drops++;
    rt.player.away = true;
    if (rt.player.anim !== ANIM_DRIVE) rt.player.anim = ANIM_IDLE;
    // Not awaited: Colyseus calls onLeave if the window runs out. It's turned down at once for a client that
    // never acked its join (Colyseus calls onLeave straight after): caught, or Node takes the whole process down
    // with it (beta #2's four silent restarts).
    this.allowReconnection(client, RECONNECT_SECONDS).catch((err: unknown) => {
      if (err instanceof Error) {
        rt.endDetail ??= `no reconnection: ${err.message}`;
        console.log(`session ${short(rt.sessionRow)}: dropped, and can't come back (${err.message})`);
      }
    });
  }

  onReconnect(client: Client): void {
    const rt = this.runtime.get(client.sessionId);
    // Signed in elsewhere while they were away: this connection is stale.
    if (!rt || rt.finished) throw new ServerError(CLOSE_SIGNED_IN_ELSEWHERE, 'Signed in elsewhere.');
    rt.client = client;
    rt.connectedAt = Date.now();
    client.view = rt.view;
    rt.player.away = false;
    rt.lastInputAt = Date.now();
    // They kept playing offline: take their next move as given, like on joining.
    rt.track.anchored = false;
  }

  async onLeave(client: Client, code?: number): Promise<void> {
    const rt = this.runtime.get(client.sessionId);
    if (!rt) return;
    const reason: EndReason = code === CloseCode.CONSENTED ? 'consented' : this.shuttingDown ? 'shutdown' : 'timeout';
    if (code !== undefined && code !== CloseCode.CONSENTED) rt.endDetail ??= `close ${code}`;
    await this.finish(rt, reason);
    this.forget(rt);
  }

  /**
   * An editor committed new streets (edit.ts): everyone here is told (MSG_TOWN_REBUILDING), and `seconds` later
   * saved, their places carried over to the new key, and sent off to it (CLOSE_TOWN_REBUILT, the reason `rev=N`).
   * Nobody new joins meanwhile. Resolves once they're all gone.
   */
  rebuild(info: { name: string; by: string; key: string }, seconds: number): Promise<void> {
    if (this.rebuilding) return this.rebuilding;
    void this.lock();
    this.broadcast(MSG_TOWN_REBUILDING, { name: info.name, by: info.by, seconds, key: info.key });
    this.rebuilding = new Promise<void>((resolve) => {
      this.clock.setTimeout(() => {
        const all = [...this.runtime.values()].filter((rt) => !rt.finished);
        void Promise.all(all.map((rt) => this.finish(rt, 'rebuilt')))
          .then(() => this.deps.persistence.movePlaces(this.town, info.key))
          .catch((err: Error) => console.error(`city: rebuilding ${this.town}:`, err.message))
          .finally(() => {
            for (const rt of all) {
              // A close reason holds 123 bytes at most, and a key is longer: its `rev` (the full key came with MSG_TOWN_REBUILDING).
              rt.client?.leave(CLOSE_TOWN_REBUILT, `rev=${revOf(info.key)}`);
              if (!rt.client) this.forget(rt); // dropped and waiting to come back: gone now
            }
            resolve();
          });
      }, seconds * 1000);
    });
    return this.rebuilding;
  }

  /** On deploy (SIGTERM): save everyone, then let Colyseus close the room. */
  onBeforeShutdown(): void {
    this.shuttingDown = true;
    const all = [...this.runtime.values()].filter((rt) => !rt.finished);
    void withTimeout(Promise.all(all.map((rt) => this.finish(rt, 'shutdown'))), SHUTDOWN_SAVE_MS)
      .catch((err) => console.error('city: shutdown save:', (err as Error).message))
      .finally(() => void this.disconnect(CloseCode.SERVER_SHUTDOWN).catch(() => {}));
  }

  async onDispose(): Promise<void> {
    rooms.delete(this);
    doing(`room ${this.roomId} closed`);
    console.log(`city ${this.roomId}: closed after ${((Date.now() - this.createdAt) / 60_000).toFixed(1)} min${this.shuttingDown ? ' (shutting down)' : ''}`);
    // Its taken cars back into the traffic (unless another copy of the town has them).
    if (this.taken.size > 0) sim()?.takenChanged(this.town);
    // Normally everyone's been saved on their way out; catch anyone who wasn't.
    const left = [...this.runtime.values()].filter((rt) => !rt.finished);
    await Promise.all(left.map((rt) => this.finish(rt, this.shuttingDown ? 'shutdown' : 'timeout')));
  }

  /** Is this session connected (or still joining), rather than dropped and waiting to come back? */
  connected(sessionId: string): boolean {
    const rt = this.runtime.get(sessionId);
    return !rt || rt.client !== null;
  }

  /** Where this session's player is (the room's terms, to a tenth of a tile), once they're placed; null if not. */
  positionOf(sessionId: string): { x: number; z: number; name: string } | null {
    const rt = this.runtime.get(sessionId);
    if (!rt || rt.finished || !rt.track.anchored) return null;
    return { x: Math.round(rt.player.x * 10) / 10, z: Math.round(rt.player.z * 10) / 10, name: rt.player.name };
  }

  /** Everyone playing here right now (for the traffic feed), in the order they joined. */
  *watchPlayers(): Generator<WatchedPlayer> {
    for (const rt of this.runtime.values()) {
      if (rt.finished || !rt.track.anchored) continue;
      const p = rt.player;
      yield { sessionId: rt.sessionId, characterId: rt.characterId, name: p.name, look: p.appearance, x: p.x, y: p.y, z: p.z, rotY: p.rotY, anim: p.anim, car: p.car, ride: p.ride };
    }
  }

  /** Everyone in someone's company here (company.ts), for the server's town to hold. */
  *companyList(): Generator<CompanyEntry> {
    for (const rt of this.runtime.values()) if (!rt.finished) yield* rt.company;
  }

  /**
   * What a player says is in their company now (checked: company.ts), less anyone already in someone else's here:
   * the first to stop someone keeps them, and the other's game sees they're taken (Player.company) and lets go.
   */
  private setCompany(rt: PlayerRuntime, list: CompanyEntry[], now: number): void {
    const taken = new Set<number>();
    for (const o of this.runtime.values()) if (o !== rt && !o.finished) for (const e of o.company) taken.add(e.record);
    // Someone new in it has to be where the town has them (the server's, or the host's): you only stop someone you're by.
    const had = new Set(rt.company.map((e) => e.record));
    const town = list.length && this.state.host === SERVER_HOST ? sim()?.running(this.town, now) : null;
    const people = town ? town.people : this.world && now - this.world.at < COMPANY_STALE_MS ? this.world.people : null;
    rt.company = unclaimed(nearby(list, had, people), taken);
    rt.companyAt = now;
    const s = encodeCompany(rt.company);
    if (rt.player.company !== s) rt.player.company = s;
  }

  /** The cars someone's in here ("t3", "p12"). */
  takenList(): Iterable<string> {
    return this.taken;
  }

  /** Where everyone's own cars are parked (tiles): the traffic stops for them too. */
  *parkedCars(): Generator<{ x: number; y: number }> {
    // A room being disposed has no state left; the simulation's link may still ask it once.
    if (!this.state?.cars) return;
    for (const c of this.state.cars.values()) yield { x: c.x, y: c.z };
  }

  /** The whole town, as the world message has it. */
  private worldOf(town: SimTown): { cars: Uint8Array; people: Uint8Array; looks: string[] } {
    return { cars: town.cars, people: town.people, looks: town.looks };
  }

  /** The simulation moved the town on: what changed, to everyone here. */
  simTick(town: SimTown): void {
    if (!this.state || this.state.host !== SERVER_HOST || this.clients.length === 0) return;
    this.broadcast(MSG_WORLD_DELTA, { d: town.delta });
  }

  /** The whole town, to everyone here (the server's just taken it over, or its townsfolk changed). */
  simFull(town: SimTown): void {
    if (!this.state || this.state.host !== SERVER_HOST || this.clients.length === 0) return;
    this.broadcast(MSG_WORLD, this.worldOf(town));
  }

  /** Someone else has taken this character: save, sign off and close this session. */
  async evict(sessionId: string): Promise<void> {
    const rt = this.runtime.get(sessionId);
    if (!rt) return;
    rt.endDetail ??= 'the character joined again (another tab, device or room)';
    await this.finish(rt, 'kicked');
    rt.client?.leave(CLOSE_SIGNED_IN_ELSEWHERE, 'Signed in elsewhere.');
    if (!rt.client) this.forget(rt); // dropped and waiting to come back: gone now (onReconnect refuses them)
  }

  private kick(rt: PlayerRuntime, why: string): void {
    if (rt.finished) return;
    console.warn(`city: kicking session ${short(rt.sessionRow)} (character ${short(rt.characterId)}): ${why}`);
    rt.endDetail ??= why;
    void this.finish(rt, 'kicked'); // marks them finished at once, so no reconnection window
    rt.client?.leave(CLOSE_KICKED, why);
  }

  /** Joined but never acked it: saved, signed off and sent away, freeing what Colyseus held for them. Its game joins again once it runs. */
  private dropUnacked(rt: PlayerRuntime): void {
    const held = unsent(rt.client);
    console.warn(`city: session ${short(rt.sessionRow)} (character ${short(rt.characterId)}) never acked its join: sending it off (${held} message(s) held)`);
    rt.endDetail ??= `never acked its join (${held} message(s) held)`;
    const client = rt.client;
    void this.finish(rt, 'kicked');
    client?.leave(CLOSE_JOIN_UNACKED, 'never acked its join');
  }

  /** The runtime of a client allowed to send right now, or null (and maybe a kick). */
  private admit(client: Client): PlayerRuntime | null {
    const rt = this.runtime.get(client.sessionId);
    if (!rt || rt.finished || !rt.client) return null;
    const verdict = rt.rate.hit(Date.now());
    if (verdict === 'kick') this.kick(rt, 'too many messages');
    return verdict === 'ok' ? rt : null;
  }

  /** A player as the interactions see them: here and placed (dropped ones too: they're `away`); null if not. */
  private party(session: string): Party | null {
    const rt = this.runtime.get(session);
    return rt && !rt.finished && rt.track.anchored ? { session, player: rt.player, company: rt.company } : null;
  }

  private *parties(): Generator<Party> {
    for (const rt of this.runtime.values()) if (!rt.finished && rt.track.anchored) yield { session: rt.sessionId, player: rt.player, company: rt.company };
  }

  /** admit(), as a party: placed, and allowed to send right now. */
  private admitted(client: Client): Party | null {
    const rt = this.admit(client);
    return rt ? this.party(rt.sessionId) : null;
  }

  private allFollow(): boolean {
    for (const rt of this.runtime.values()) if (!rt.follows) return false;
    return true;
  }

  private tick(): void {
    const start = performance.now();
    const now = Date.now();
    for (const rt of this.runtime.values()) {
      // Company not said again for a while (a frozen tab, dropped and maybe coming back): let go.
      if (rt.company.length > 0 && now - rt.companyAt > COMPANY_STALE_MS) this.setCompany(rt, [], now);
      if (rt.finished || !rt.client) continue;
      if (rt.client.state === ClientState.JOINING && now - rt.connectedAt > joinAck.ms) {
        this.dropUnacked(rt);
        continue;
      }
      // Gone quiet (a background tab, a sleeping laptop): show them standing.
      if (now - rt.lastInputAt > IDLE_AFTER_MS && rt.player.anim !== ANIM_IDLE && rt.player.anim !== ANIM_DRIVE) {
        rt.player.anim = ANIM_IDLE;
      }
    }
    this.interactions.tick(now);
    this.learnGround(now);
    // Run by the server only if every game here can follow it (an older one would see the traffic stand still).
    const town = this.allFollow() ? sim()?.running(this.town, now) : null;
    if (town) {
      if (this.state.host !== SERVER_HOST) {
        this.state.host = SERVER_HOST;
        this.simFull(town);
        this.simFullAt = now + 300;
      } else if (this.simFullAt && now >= this.simFullAt) {
        this.simFullAt = 0;
        this.simFull(town);
      }
    } else {
      // Not run here (or not right now): a player runs it, as before.
      if (this.state.host === SERVER_HOST) this.state.host = '';
      this.chooseHost(now);
    }
    for (const op of this.interest.drain()) {
      const viewer = this.runtime.get(op.viewer);
      const target = this.state.players.get(op.target);
      if (!viewer || !target) continue;
      if (op.add) viewer.view.add(target);
      else viewer.view.remove(target);
    }
    this.measure(performance.now() - start);
  }

  /**
   * Someone to run the town: the host stays while they're here and sending; if
   * they leave, drop out or go quiet (a hidden tab), whoever's been here
   * longest among those still playing (moving, or at least saying they're
   * there) takes over. A quiet host stays on if nobody else is playing either,
   * rather than handing the town to another quiet tab.
   */
  private chooseHost(now: number): void {
    const ready = (rt: PlayerRuntime | undefined): rt is PlayerRuntime => !!rt && !rt.finished && !!rt.client && rt.track.anchored;
    const active = (rt: PlayerRuntime): boolean => now - rt.lastInputAt <= HOST_SILENT_MS;
    const host = this.runtime.get(this.state.host);
    const silent = ready(host) && now - Math.max(this.hostHeardAt, this.hostSince) > HOST_SILENT_MS;
    if (ready(host) && !silent) return;
    let next: PlayerRuntime | null = null;
    for (const rt of this.runtime.values()) {
      if (!ready(rt) || rt === host) continue;
      if (!next || (active(rt) && !active(next)) || (active(rt) === active(next) && rt.joinedAt < next.joinedAt)) next = rt;
    }
    if (next && ready(host) && !active(next)) next = null;
    if (!next) {
      if (!ready(host) && this.state.host !== '') this.state.host = '';
      return;
    }
    this.state.host = next.sessionId;
    this.hostSince = now;
    this.hostHeardAt = 0;
  }

  private applyMove(rt: PlayerRuntime, m: MoveMessage, at: number): void {
    // A passenger who can't ride with who they say is put back below, without a strike (a race, not a cheat).
    // Aboard a train they go faster than any car: held to being on the line instead.
    const train = !!m.ride && isTrainRide(m.ride);
    const riding = !!m.ride && (train ? this.onTrain(m) : this.canRide(rt, m));
    const verdict = judgeMove(rt.track, m, at, train && riding && this.trainBounds ? this.trainBounds : this.bounds, { riding });
    if (verdict === 'stale') return;
    if (verdict !== 'ok') {
      // Back to the last good spot (or, before there is one, the nearest spot in town).
      if (!rt.track.anchored) {
        const c = clampToBounds(this.bounds, m.x, m.z);
        Object.assign(rt.track, { anchored: true, x: c.x, y: 0, z: c.z, t: at, grace: 0, credit: 0 });
        this.place(rt, c.x, 0, c.z);
      }
      this.correct(rt);
      if (rt.strikes.add(at)) this.kick(rt, `too many bad moves (${verdict})`);
      return;
    }
    if (m.ride && !riding) {
      // The car's full, or its driver got out or left: put them back where they were (no strike: a race, not a cheat).
      // Not more than twice a second, though: an older client answers each correction straight back.
      if (at - rt.rideRefusedAt >= RIDE_REFUSAL_GAP_MS) {
        rt.rideRefusedAt = at;
        this.correct(rt);
      }
      return;
    }
    // A passenger's budget isn't spent on the car's jumps (they're held to its driver instead).
    const credit = !rt.track.anchored ? 0 : riding ? creditAt(rt.track, at) : creditAfter(rt.track, m, at);
    Object.assign(rt.track, { anchored: true, x: m.x, y: m.y, z: m.z, t: at, seq: m.seq, grace: 0, credit });
    rt.lastInputAt = at;
    const p = rt.player;
    const moved = p.x !== m.x || p.z !== m.z;
    if (moved && rt.moves) played.moved(rt.accountId, Math.hypot(p.x - m.x, p.z - m.z));
    rt.moves = true;
    if (this.ground?.course) {
      rt.race ??= new RaceWatch(this.ground.course);
      const seconds = rt.race.step(m.x, m.z, m.car === 0 && m.ride === '' && m.anim < ANIM_DRIVE && m.y < 1, at);
      if (seconds !== null) played.raced(rt.characterId, this.town, seconds);
    }
    this.place(rt, m.x, m.y, m.z);
    p.rotY = quantizeYaw(m.yaw);
    p.t = m.t;
    p.anim = m.anim;
    p.car = m.ride ? 0 : m.car;
    p.ride = m.ride;
    if (moved) rt.change++;
    if (p.act) this.interactions.moved(this.party(rt.sessionId)!, at);
  }

  /**
   * May they ride with `m.ride`: someone else, driving, close by, with a seat free?
   * Getting in takes being beside the car; once in, a rider sits where they see the
   * car, which is a little behind where its driver last said it was (interpolation
   * and the network both lag), so at speed they're allowed a second's drive behind.
   */
  private canRide(rt: PlayerRuntime, m: MoveMessage): boolean {
    const driver = this.runtime.get(m.ride);
    if (!driver || driver === rt || driver.finished || driver.player.anim !== ANIM_DRIVE) return false;
    // Riding in from next door (still on their arrival grace) they were already in the car, in the other room.
    const reach = rt.player.ride === m.ride || rt.track.grace > 0 ? RIDE_REACH + MAX_SPEED : RIDE_REACH;
    if (Math.hypot(driver.player.x - m.x, driver.player.z - m.z) > reach) return false;
    let riders = 0;
    for (const other of this.runtime.values()) if (other !== rt && other.player.ride === m.ride) riders++;
    return riders < CAR_SEATS - 1;
  }

  /**
   * Aboard a train (ride "train:<k>:<u>:<v>"), and on its line: the room's county known, and where they are within reach
   * of the County Loop (its trains), or on the private side (your own line's: laid out from your own towns, not known here).
   */
  private onTrain(m: MoveMessage): boolean {
    const ride = parseTrainRide(m.ride);
    if (!ride || !this.origin) return false;
    const x = this.origin.x + m.x;
    const y = this.origin.y + m.z;
    if (isHomeTrain(ride.train)) return y < PRIVATE_LINE;
    const line = railLine();
    return !!line && line.on(x, y);
  }

  private applyTeleport(rt: PlayerRuntime, x: number, z: number, at: number): void {
    if (at - rt.lastTeleportAt < TELEPORT_GAP_MS) return;
    rt.lastTeleportAt = at;
    const c = clampToBounds(this.bounds, x, z);
    Object.assign(rt.track, { anchored: true, x: c.x, y: 0, z: c.z, t: at, grace: 0, credit: 0 });
    rt.race?.lost();
    rt.player.car = 0;
    rt.player.ride = '';
    rt.player.anim = ANIM_IDLE;
    this.place(rt, c.x, 0, c.z);
    rt.change++;
    this.correct(rt);
    this.interactions.left(rt.sessionId, at);
  }

  private place(rt: PlayerRuntime, x: number, y: number, z: number): void {
    rt.player.x = x;
    rt.player.y = y;
    rt.player.z = z;
    this.interest.move(rt.sessionId, x, z);
  }

  /** Tell the client where the server has them; moves it sent before this are ignored. */
  private correct(rt: PlayerRuntime): void {
    rt.track.epoch = (rt.track.epoch + 1) & 0xffff;
    rt.track.seq = null;
    rt.client?.send(MSG_CORRECT, { x: rt.track.x, y: rt.track.y, z: rt.track.z, epoch: rt.track.epoch } satisfies CorrectMessage);
  }

  /** Everyone's position, roughly, for the minimap (far players aren't in anyone's view). */
  private sendDots(): void {
    if (!this.clients.length) return;
    const dots: DotsMessage = [];
    for (const rt of this.runtime.values()) {
      if (!rt.track.anchored || rt.finished) continue;
      dots.push([rt.sessionId, Math.round(rt.player.x * 10) / 10, Math.round(rt.player.z * 10) / 10, rt.player.name, rt.characterId]);
    }
    this.broadcast(MSG_DOTS, dots);
  }

  private snapshot(rt: PlayerRuntime): Snapshot {
    rt.version++;
    return {
      characterId: rt.characterId,
      town: this.town,
      x: rt.player.x,
      y: 0, // never saved mid-jump
      z: rt.player.z,
      rotY: yawFromWire(rt.player.rotY),
      look: rt.player.appearance,
      version: rt.version,
    };
  }

  /** Write these players now; true if it worked. Their dirty marks clear only on success. */
  private async save(rts: PlayerRuntime[]): Promise<boolean> {
    const live = rts.filter((rt) => rt.track.anchored);
    if (!live.length) return true;
    const marks = live.map((rt) => rt.change);
    try {
      await this.deps.persistence.save(live.map((rt) => this.snapshot(rt)));
      live.forEach((rt, i) => (rt.savedChange = Math.max(rt.savedChange, marks[i])));
      return true;
    } catch (err) {
      console.error(`city: save failed for ${live.length} player(s): ${(err as Error).message}`);
      return false;
    }
  }

  /** Every 30 s: everyone who's changed since they were last saved, in one write. */
  private async flush(): Promise<void> {
    if (this.flushing) return;
    // After failures, back off: skip 1, 2, 4, then 8 intervals.
    if (this.flushSkip > 0) {
      this.flushSkip--;
      return;
    }
    this.flushing = true;
    try {
      const dirty = [...this.runtime.values()].filter((rt) => !rt.finished && rt.change !== rt.savedChange);
      if (await this.save(dirty)) this.flushFailures = 0;
      else this.flushSkip = 2 ** Math.min(3, this.flushFailures++);
    } finally {
      this.flushing = false;
    }
  }

  /** Save one last time and close their session row. Runs once per player. */
  private async finish(rt: PlayerRuntime, reason: EndReason): Promise<void> {
    if (rt.finished) return;
    rt.finished = true;
    if (rt.lookTimer) clearTimeout(rt.lookTimer);
    if (online.get(rt.characterId)?.sessionId === rt.sessionId) online.delete(rt.characterId);
    await this.save([rt]);
    const seconds = (Date.now() - rt.joinedAt) / 1000;
    const perf = rt.perf.summary();
    console.log(
      `session ${short(rt.sessionRow)} end: ${reason}${rt.endDetail ? ` (${rt.endDetail})` : ''} after ${(seconds / 60).toFixed(1)} min, ${rt.drops} drop(s)` +
        (perf.reports ? `, ${perf.fpsAvg} fps avg (min ${perf.fpsMin}), ${perf.slow} slow frame(s), worst ${perf.worstMs} ms` : '') +
        (perf.rttSamples ? `, rtt ${perf.rttAvg} ms avg (max ${perf.rttMax})` : '') +
        `, ${rt.clientInfo.platform}`,
    );
    if (rt.sessionRow) {
      await this.deps.persistence
        .closeSession(rt.sessionRow, rt.characterId, reason, seconds, { detail: rt.endDetail ?? undefined, perf: perf.reports || perf.rttSamples ? perf : undefined, drops: rt.drops })
        .catch((err) => console.error(`city: closing session ${short(rt.sessionRow)}: ${(err as Error).message}`));
    }
  }

  /** Out of the room's state, everyone's views and the grid. Safe to call twice. */
  private forget(rt: PlayerRuntime): void {
    this.interactions.left(rt.sessionId, Date.now());
    this.interest.remove(rt.sessionId);
    this.state.players.delete(rt.sessionId);
    this.state.cars.delete(rt.sessionId);
    this.runtime.delete(rt.sessionId);
  }

  /** Tick time, logged every minute while anyone's here. */
  private measure(ms: number): void {
    this.ticks++;
    this.tickTotal += ms;
    this.tickMax = Math.max(this.tickMax, ms);
    if (this.ticks < 60_000 / TICK_MS) return;
    if (this.runtime.size) {
      let held = 0;
      let unacked = 0;
      for (const rt of this.runtime.values()) {
        const n = unsent(rt.client);
        held += n;
        if (rt.client?.state === ClientState.JOINING) unacked++;
      }
      console.log(
        `city ${this.roomId}: ${this.runtime.size} player(s), tick avg ${(this.tickTotal / this.ticks).toFixed(2)} ms, max ${this.tickMax.toFixed(2)} ms` +
          (unacked ? `, ${unacked} not acked (${held} message(s) held)` : ''),
      );
    }
    this.ticks = 0;
    this.tickTotal = 0;
    this.tickMax = 0;
  }
}
