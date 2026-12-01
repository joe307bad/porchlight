// Who's asking, for the game: the signed-in account (from the same sealed
// session cookie the auth routes set), and the routes for its characters, the
// towns and what it's earned.
//
//   GET    /mp/characters?tab=       this account's characters (where each lives, the town each is playing in, if any, and whether someone other than this tab has them)
//   POST   /mp/characters            { name, look } → a new one
//   DELETE /mp/characters/:id        delete one (not while it's being played)
//   PUT    /mp/characters/:id/town   { town } move them to a town (out of any house they had)
//   PUT    /mp/characters/:id/home   { x, y, flat? } move them into the house at this tile of their town, or that flat of the block there
//   GET    /mp/towns                 the towns this account can live in (Porchlight, everyone's; and its own), and how many more it can make
//   POST   /mp/towns                 { name, key? } → a new one, from the town editor's key or a fresh seed (MAX_TOWNS at most: delete one to make another)
//   DELETE /mp/towns/:id             delete one of this account's (not while anyone's playing there)
//   GET    /mp/towns/:id/homes       the homes people live in there (houses, and flats)
//   GET    /mp/progress              the missions and unlocks, and which this account has earned
//   GET    /mp/players/:id           where a character (anyone's, by the id the room shows) is playing right now: { town, session, x, z, name }, or 404 (not playing, or in a town that's someone else's)
//   GET    /mp/records?town=&mission=          a mission's best times in a town (its key), and this account's
//   POST   /mp/records               { town, mission, character, seconds } keep a time for a race the server saw run (if it's the account's best there) → the board
//
// One account plays as any of its characters, several at once: a parent and
// child on one sign-in each play their own. What's earned is the account's, so
// all of them have it, in every town. A town an account makes is its own: only
// the towns that come with the game (Porchlight) are shared between accounts.

import type { IncomingMessage, ServerResponse } from 'node:http';
import { SESSION_COOKIE, type SessionPayload } from '../app.ts';
import { parseCookies, unseal } from '../cookies.ts';
import type { Mission } from '../missions.ts';
import { CharacterError, cleanLook, cleanName, cleanSeconds, cleanTownKey, MAX_TOWNS, TOWN_NAME_MAX, type Persistence } from './persistence.ts';
import { played } from './played.ts';
import { lookAllowed, MSG_GOTO, UNLOCK_NAMES, UNLOCKS, type GotoMessage } from './protocol.ts';

export interface GameDeps {
  persistence: Persistence;
  /** ADMIN_EMAILS (../admins.ts): who may use what's admin-only (the street editor). */
  admins: Set<string>;
  sessionSecret: string;
  appUrl: string;
  /** Is this character in a room right now? */
  isOnline(characterId: string): boolean;
  /** This character right now, as this tab sees it. */
  presence(characterId: string, tab: string): { town: string | null; session: string | null; inUse: boolean };
  /** An account made or deleted a town: its rooms work out their ground again. */
  countyChanged?(account: string): void;
  /** How many characters are playing in this town (its key) right now. */
  playingIn(townKey: string): number;
  /** Where a character is playing right now (their room's key, session, and spot in its terms), or null. */
  whereIs?(characterId: string): { town: string; session: string; x: number; z: number; name: string } | null;
  /** Send a message to whoever's playing this character right now; false if nobody is. */
  tell?(characterId: string, type: string, message: unknown): boolean;
  /** The missions on offer. */
  missions: { list(): Promise<Mission[]>; get(id: string): Promise<Mission | null> };
}

/**
 * The session from the cookie, or from a bearer token holding the same sealed
 * value (scripts like the load-test bots, which can't set cookies on a
 * WebSocket). Either way it's the HttpOnly cookie's content, which page script
 * never sees.
 */
export function readSession(secret: string, cookieHeader: string | null | undefined, token?: string | null): SessionPayload | null {
  const fromCookie = unseal<SessionPayload>(secret, parseCookies(cookieHeader ?? undefined).get(SESSION_COOKIE));
  if (fromCookie) return fromCookie;
  return token ? unseal<SessionPayload>(secret, token) : null;
}

/** A request from another site (only checked when the browser says where it's from). */
export const foreignOrigin = (appUrl: string, origin: string | null | undefined): boolean => !!origin && origin !== appUrl;

/** How long a time waits for the race's last moves to arrive. */
const RACE_WAITS = 4;
const RACE_WAIT_MS = 250;

const PREFIX = '/mp/characters';
const TOWNS = '/mp/towns';
const PROGRESS = '/mp/progress';
const RECORDS = '/mp/records';
const PLAYERS = '/mp/players';
const GOTO = '/mp/goto';

export async function readJson(req: IncomingMessage, limit = 1024): Promise<unknown> {
  let size = 0;
  const chunks: Buffer[] = [];
  for await (const chunk of req) {
    size += (chunk as Buffer).length;
    if (size > limit) throw new CharacterError('Too big.', 413);
    chunks.push(chunk as Buffer);
  }
  try {
    return JSON.parse(Buffer.concat(chunks).toString('utf8') || '{}');
  } catch {
    throw new CharacterError('Not JSON.');
  }
}

/** A tile of a town: towns are at most 1024 across. */
const tile = (v: unknown): v is number => Number.isInteger(v) && (v as number) >= 0 && (v as number) < 1024;

/** Handles the character routes; false if the request isn't one of them. */
export function createCharacterRoutes(deps: GameDeps) {
  return async (req: IncomingMessage, res: ServerResponse): Promise<boolean> => {
    const path = (req.url ?? '/').split('?')[0];
    const under = (prefix: string) => path === prefix || path.startsWith(`${prefix}/`);
    if (!under(PREFIX) && !under(TOWNS) && !under(PLAYERS) && path !== PROGRESS && path !== RECORDS && path !== GOTO) return false;
    const send = (status: number, body: unknown): true => {
      // Turned away for the server's sake, not the player's: said in the log, so a player's 503s can be found.
      if (status >= 500) console.warn(`${req.method} ${req.url?.split('?')[0]} → ${status}: ${(body as { error?: string })?.error ?? ''}`);
      res.writeHead(status, { 'content-type': 'application/json', 'cache-control': 'no-store' });
      res.end(JSON.stringify(body));
      return true;
    };
    try {
      const session = readSession(deps.sessionSecret, req.headers.cookie);
      if (!session) return send(401, { error: 'Not signed in.' });
      if (foreignOrigin(deps.appUrl, req.headers.origin)) return send(403, { error: 'Wrong origin.' });
      if (!deps.persistence.ready) return send(503, { error: 'The game is starting up. Try again in a moment.' });
      const account = await deps.persistence.account(session.sub, session.name);
      if (account.banned) return send(403, { error: 'This account is banned.' });

      const json = async <T>(): Promise<T> => {
        // JSON only: a cross-site form can't send it without a preflight.
        if (!req.headers['content-type']?.startsWith('application/json')) throw new CharacterError('Send JSON.', 415);
        return (await readJson(req)) as T;
      };
      const parts = path.split('/').slice(1).map(decodeURIComponent); // ['mp', 'towns', id, 'homes']

      if (parts[1] === 'players') {
        if (req.method !== 'GET') return send(405, { error: 'Method not allowed.' });
        if (parts.length !== 3 || !parts[2] || parts[2].length > 64) return send(404, { error: 'Not found.' });
        const where = deps.whereIs?.(parts[2]) ?? null;
        // In a town that's someone else's, they might as well not be playing: not even its key is said.
        return where && (await deps.persistence.mayEnter(account.id, where.town)) ? send(200, where) : send(404, { error: 'Not playing right now.' });
      }

      // Manage's right-click: which of the account's characters are playing (GET), and sending one of them
      // directions to a spot, or there (POST), on to the game playing them (MSG_GOTO).
      if (path === GOTO) {
        if (req.method === 'GET') {
          const characters = await deps.persistence.listCharacters(account.id);
          const playing = characters
            .map((c) => ({ id: c.id, name: c.name, town: deps.presence(c.id, '').town }))
            .filter((c): c is { id: string; name: string; town: string } => c.town !== null);
          return send(200, { playing });
        }
        if (req.method !== 'POST') return send(405, { error: 'Method not allowed.' });
        const b = await json<{ character?: unknown; town?: unknown; x?: unknown; y?: unknown; how?: unknown; label?: unknown }>();
        const how = b.how === 'directions' || b.how === 'transport' ? b.how : null;
        const town = typeof b.town === 'string' ? cleanTownKey(b.town) : null;
        const at = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v) && v >= 0 && v < 1024;
        if (typeof b.character !== 'string' || !how || !town || !at(b.x) || !at(b.y)) throw new CharacterError('Who, where and how?');
        if (!(await deps.persistence.character(account.id, b.character))) return send(404, { error: 'No such character.' });
        if (!(await deps.persistence.mayEnter(account.id, town))) return send(403, { error: "That town is someone else's." });
        const label = typeof b.label === 'string' ? b.label.replace(/[\u0000-\u001f]/g, '').slice(0, 80) : '';
        const message: GotoMessage = { town, x: b.x, y: b.y, how, label };
        if (!deps.tell?.(b.character, MSG_GOTO, message)) return send(409, { error: 'Not playing right now.' });
        return send(200, { ok: true });
      }

      if (path === PROGRESS) {
        if (req.method !== 'GET') return send(405, { error: 'Method not allowed.' });
        const [earned, missions] = await Promise.all([deps.persistence.progress(account.id), deps.missions.list()]);
        const done = new Map(earned.completions.map((c) => [c.missionId, c]));
        const had = new Map(earned.unlocks.map((u) => [u.what, u.at]));
        return send(200, {
          missions: missions
            .filter((m) => !m.error)
            .map((m) => {
              const c = done.get(m.id);
              return { id: m.id, title: m.title, summary: m.summary, unlocks: m.unlocks, times: c?.times ?? 0, firstAt: c?.firstAt ?? null, lastAt: c?.lastAt ?? null, firstCharacter: c?.firstCharacter ?? null };
            }),
          unlocks: UNLOCKS.map((id) => ({ id, name: UNLOCK_NAMES[id], at: had.get(id) ?? null, mission: missions.find((m) => m.unlocks === id)?.title ?? null })),
        });
      }

      if (path === RECORDS) {
        const mission = async (id: unknown) => {
          // Only real missions: nothing's kept for any other name a client makes up.
          if (typeof id !== 'string' || !(await deps.missions.get(id))) throw new CharacterError('No such mission.', 404);
          return id;
        };
        // A town's board is for those who can play there.
        const enterable = async (town: string) => {
          if (!(await deps.persistence.mayEnter(account.id, town))) throw new CharacterError("That town is someone else's.", 403);
        };
        if (req.method === 'GET') {
          const query = new URL(req.url ?? '/', 'http://x').searchParams;
          const town = cleanTownKey(query.get('town'));
          if (!town) throw new CharacterError("That isn't a town.");
          await enterable(town);
          return send(200, await deps.persistence.records(account.id, town, await mission(query.get('mission'))));
        }
        if (req.method === 'POST') {
          const body = await json<{ town?: unknown; mission?: unknown; character?: unknown; seconds?: unknown }>();
          const town = cleanTownKey(body.town);
          if (!town) throw new CharacterError("That isn't a town.");
          const seconds = cleanSeconds(body.seconds);
          if (seconds === null) throw new CharacterError("That isn't a time.");
          if (typeof body.character !== 'string') throw new CharacterError('Who ran it?');
          await enterable(town);
          const id = await mission(body.mission);
          if (!(await deps.persistence.character(account.id, body.character))) throw new CharacterError('No such character.', 404);
          if (!(await deps.missions.get(id))?.race) throw new CharacterError("That mission doesn't keep times.", 409);
          // The finish may still be on its way over their other connection (the game's socket).
          let time = played.claimRace(body.character, town, seconds);
          for (let i = 0; time === null && i < RACE_WAITS; i++) {
            await new Promise((r) => setTimeout(r, RACE_WAIT_MS));
            time = played.claimRace(body.character, town, seconds);
          }
          if (time === null) throw new CharacterError("The server didn't see that race run.", 409);
          return send(200, await deps.persistence.keepRecord(account.id, body.character, town, id, time));
        }
        return send(405, { error: 'Method not allowed.' });
      }

      if (under(TOWNS)) {
        if (req.method === 'GET' && path === TOWNS) {
          const towns = await deps.persistence.listTowns(account.id);
          // `account`: the north room (your own part of the county) is named for it.
          return send(200, { towns: towns.map((t) => ({ ...t, playing: deps.playingIn(t.key) })), made: towns.filter((t) => t.mine).length, max: MAX_TOWNS, account: account.id });
        }
        if (req.method === 'POST' && path === TOWNS) {
          const body = await json<{ name?: unknown; key?: unknown }>();
          const name = cleanName(body.name, TOWN_NAME_MAX);
          if (!name) throw new CharacterError(`Town names are 1 to ${TOWN_NAME_MAX} characters.`);
          const key = body.key === undefined ? undefined : cleanTownKey(body.key);
          if (key === null) throw new CharacterError("That isn't a town.");
          const town = await deps.persistence.createTown(account.id, name, key);
          deps.countyChanged?.(account.id);
          return send(201, { ...town, playing: 0 });
        }
        if (req.method === 'DELETE' && parts.length === 3) {
          const key = await deps.persistence.ownTownKey(account.id, parts[2]);
          if (deps.playingIn(key) > 0) throw new CharacterError('Someone is playing in that town right now.', 409);
          await deps.persistence.deleteTown(account.id, parts[2]);
          deps.countyChanged?.(account.id);
          return send(200, { ok: true });
        }
        if (req.method === 'GET' && parts.length === 4 && parts[3] === 'homes') {
          return send(200, { homes: await deps.persistence.listHomes(account.id, parts[2]) });
        }
        return send(405, { error: 'Method not allowed.' });
      }

      if (req.method === 'PUT' && parts.length === 4 && parts[3] === 'town') {
        const town = (await json<{ town?: unknown }>()).town;
        if (typeof town !== 'string') throw new CharacterError('Which town?');
        await deps.persistence.moveToTown(account.id, parts[2], town);
        return send(200, await deps.persistence.character(account.id, parts[2]));
      }
      if (req.method === 'PUT' && parts.length === 4 && parts[3] === 'home') {
        const { x, y, flat = 0 } = await json<{ x?: unknown; y?: unknown; flat?: unknown }>();
        if (!tile(x) || !tile(y)) throw new CharacterError('Which house?');
        if (!Number.isInteger(flat) || (flat as number) < 0 || (flat as number) > 100000) throw new CharacterError('Which flat?');
        await deps.persistence.claimHome(account.id, parts[2], x, y, flat as number);
        return send(200, await deps.persistence.character(account.id, parts[2]));
      }

      if (req.method === 'GET' && path === PREFIX) {
        const characters = await deps.persistence.listCharacters(account.id);
        const tab = new URLSearchParams((req.url ?? '').split('?')[1] ?? '').get('tab')?.slice(0, 64) ?? '';
        return send(200, { characters: characters.map((c) => ({ ...c, ...deps.presence(c.id, tab) })) });
      }
      if (req.method === 'POST' && path === PREFIX) {
        const body = await json<{ name?: unknown; look?: unknown }>();
        const name = cleanName(body.name);
        if (!name) throw new CharacterError('Names are 1 to 20 characters.');
        // Only what the account has unlocked: no animals until a mission's earned them.
        const look = cleanLook(body.look);
        const created = await deps.persistence.createCharacter(account.id, name, look && lookAllowed(look, await deps.persistence.unlocks(account.id)) ? look : null);
        return send(201, created);
      }
      if (req.method === 'DELETE' && path.startsWith(`${PREFIX}/`)) {
        const id = parts[2];
        if (deps.isOnline(id)) throw new CharacterError('That character is playing right now.', 409);
        const gone = await deps.persistence.deleteCharacter(account.id, id);
        return send(gone ? 200 : 404, gone ? { ok: true } : { error: 'No such character.' });
      }
      return send(405, { error: 'Method not allowed.' });
    } catch (err) {
      if (err instanceof CharacterError) return send(err.status, { error: err.message });
      console.error('characters:', err);
      return send(503, { error: "The game's database isn't answering. Try again in a moment." });
    }
  };
}
