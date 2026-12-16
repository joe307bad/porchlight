// What the game client and the city room say to each other. The game keeps its
// own copy of these in unity/Assets/Porchlight/Runtime/Shared/Net/Protocol.cs: change both together.
//
// Units are the town's: 1 unit = 1 tile (about 4 m). The ground is x (east)
// and z (south: the map's y); y is height off the ground (mid-jump).

/** Room name for matchmaking. */
export const CITY_ROOM = 'city';

/** Client → server. */
export const MSG_MOVE = 'move'; // MoveMessage, about 30 a second while moving (see SEND_MS)
export const MSG_TELEPORT = 'teleport'; // { x, z }: a minimap jump; answered with `correct`
export const MSG_LOOK = 'look'; // { model }: a new character
export const MSG_NIGHT = 'night'; // { on }: switch the town to night or day, for everyone
export const MSG_TAKE = 'take'; // { car }: "p3" or "t12", a parked or traffic car got into
export const MSG_CAR = 'car'; // ParkedCarMessage: where their own car is parked (or that it's gone)
export const MSG_WORLD = 'world'; // the host's traffic and townsfolk (WorldMessage), about 10 a second
export const MSG_UNLOCK = 'unlock'; // { what }: earned; one of UNLOCKS, kept with the account
export const MSG_MISSION_DONE = 'mission_done'; // { id }: a mission played to its end
export const MSG_COMPANY = 'company'; // { c }: the townsfolk they've stopped or who follow them (company.ts), 10 a second while any, once when none
// Hugs, high fives and picnics (interact.ts, docs/interactions.md):
export const MSG_ASK = 'ask'; // { to, kind }: ask another player for a hug or a high five (GESTURES); they're sent `asked`
export const MSG_ANSWER = 'answer'; // { from, kind, yes }: yes or no to someone's ask
export const MSG_ACT = 'act'; // { kind, record }: a hug or high five with a townsperson in their company (no asking: they've stopped for you)
export const MSG_PICNIC = 'picnic'; // { x, z, yaw }: lay a picnic there and sit down at it (seat 0)
export const MSG_SIT = 'sit'; // { picnic, seat }: sit down at someone's picnic
export const MSG_STAND = 'stand'; // {}: get up from a picnic (the last up packs it away)

/** Server → client. */
export const MSG_SPAWN = 'spawn'; // SpawnMessage, once after joining
export const MSG_CORRECT = 'correct'; // CorrectMessage: snap here
export const MSG_DOTS = 'dots'; // DotsMessage, once a second: everyone in the room, for the minimap
export const MSG_UNLOCKS = 'unlocks'; // { unlocks }: another of the account's characters earned something
export const MSG_TOWN_REBUILDING = 'town-rebuilding'; // { name, by, seconds, key }: an editor committed new streets; in `seconds` everyone's sent to `key` (CLOSE_TOWN_REBUILT)
export const MSG_NOTICE = 'notice'; // { text }: something that happened while they were away (their house moved when the streets changed), once
export const MSG_GOTO = 'goto'; // GotoMessage: Manage's right-click, for this character: directions to a spot, or taken there
export const MSG_PERF = 'perf'; // { fps, slow, worstMs, memMb?, host?, q? }: the game's last minute (telemetry.ts)
export const MSG_PING = 'ping'; // { t }: the room asks for a pong, every 10 s
export const MSG_PONG = 'pong'; // { t }: the ping's t, sent straight back
export const MSG_ASKED = 'asked'; // { from, name, kind }: another player asks you for a hug or a high five (answer within ASK_MS)
export const MSG_ANSWERED = 'answered'; // { by, name, kind, yes }: what came of your ask (no: turned down, walked off or timed out)
// MSG_WORLD, passed on from the host to everyone else as it comes; or, where the
// server runs the town (sim/), the whole town to each player arriving, and then:
export const MSG_WORLD_DELTA = 'world_delta'; // { d }: what changed since the last (sim/src/Delta.cs), 10 a second
export const MSG_WORLD_WANT = 'world_want'; // {}: a player whose delta didn't fit (their town wasn't ready for the whole): the whole again, to them
/** The room's `host` while the server runs the town: no player is. */
export const SERVER_HOST = 'server';

/** Close codes (4000 is a consented leave; 4001-4010 are Colyseus's own). */
export const CLOSE_SIGNED_IN_ELSEWHERE = 4100;
export const CLOSE_KICKED = 4101;
export const CLOSE_IN_USE = 4102;
/** The town was rebuilt from an editor's commit (docs/street-editor-api.md): the reason is `rev=N`, its new revision (the new key came with MSG_TOWN_REBUILDING). */
export const CLOSE_TOWN_REBUILT = 4103;
/** Joined, but never acked the room's JOIN_ROOM (a hidden web tab's loop doesn't run): sent off, to join again once it's running. */
export const CLOSE_JOIN_UNACKED = 4104;
/** A join older than the session it would take over, from the same tab (its `joinAt`): turned down (STALE_JOIN). */
export const CLOSE_STALE_JOIN = 4105;

/** A join refused because someone else is playing this character (the game knows this message: Protocol.IN_USE). */
export const IN_USE = 'That character is being played on another device.';
/**
 * A join turned down because the same game has joined somewhere since (its `joinAt` is older than the session it would
 * take over): one it gave up on while it was still on its way here. The game knows this message (Protocol.STALE_JOIN).
 */
export const STALE_JOIN = 'This game has joined somewhere newer.';

/** Player.anim. */
export const ANIM_IDLE = 0;
export const ANIM_WALK = 1;
export const ANIM_RUN = 2;
export const ANIM_JUMP = 3;
export const ANIM_DRIVE = 4;
/** A passenger in someone else's car. */
export const ANIM_RIDE = 5;
export const ANIM_MAX = 5;

/**
 * Player.act: what they're doing with someone, '' for nothing.
 *   "hug,<session>" / "five,<session>"   hugging or high-fiving another player (both have it, each naming the other)
 *   "hug,#<record>" / "five,#<record>"   with a townsperson in their company (the town's record, as in `company`)
 *   "sit,<picnic>,<seat>"                 sat at a picnic (CityState.picnics' key), in seat 0-3
 */
export const ACT_HUG = 'hug';
export const ACT_FIVE = 'five';
export const ACT_SIT = 'sit';
/** What can be asked for. */
export const GESTURES = [ACT_HUG, ACT_FIVE];
/** How long each lasts once it starts (ms): the room clears it then. The game's Gestures.HUG_S / FIVE_S. */
export const GESTURE_MS: Record<string, number> = { hug: 3_000, five: 1_600 };
/** An ask unanswered this long lapses (ms). */
export const ASK_MS = 10_000;
/** Seats at a picnic table (two on each bench). The game's Picnics.SEATS. */
export const PICNIC_SEATS = 4;

/** Seats in a car: the driver and three passengers. */
export const CAR_SEATS = 4;

/** How often clients send moves, and the room sends patches (ms): about 30 a second. */
export const SEND_MS = 33;

export interface MoveMessage {
  /** Increments every send (wraps at 65536). */
  seq: number;
  /**
   * When the sender sampled this position, on its own clock (ms). Others play
   * each player back on that player's clock, so the spacing of their moves
   * stays even however the network and the room's ticks bunch them up.
   */
  t: number;
  /** The `epoch` of the last `correct` the client applied. */
  epoch: number;
  x: number;
  y: number;
  z: number;
  /** Heading, radians (0 faces +z, the way the town's characters face). */
  yaw: number;
  anim: number;
  /** At the wheel: the car model's index + 1; on foot 0. */
  car: number;
  /** A passenger: the driver's session id; otherwise ''. */
  ride: string;
}

export interface SpawnMessage {
  /** Where they were last time in this town, or null: use the town's spawn point. */
  at: { x: number; z: number; yaw: number } | null;
  /** Their saved character, if any. */
  look: string | null;
  /** What their account has unlocked (UNLOCKS). */
  unlocks: string[];
}

/** What an account can unlock, for all its characters: `animals`, to look like one of the zoo's animals; `firefighter`, to look like the firefighter (and drive the fire engine); `sprint`, to sprint faster on foot; `feast`, Thanksgiving dinner on every house's dining table; `christmas`, a Christmas tree with presents under it in most houses; `train`, the County Loop's doors open for you (All aboard). */
export const UNLOCKS = ['animals', 'firefighter', 'sprint', 'feast', 'christmas', 'train'];

/** What each unlock is, for the Journal. */
export const UNLOCK_NAMES: Record<string, string> = {
  animals: "Play as the zoo's animals",
  firefighter: 'Play as the firefighter, and drive the fire engine',
  sprint: 'Sprint faster on foot',
  feast: "Thanksgiving dinner on every house's table",
  christmas: 'A Christmas tree with presents in most houses',
  train: "The County Loop's doors open for you at every station",
};

/** The firefighter's look, which needs `firefighter`. */
export const FIREFIGHTER = 'people/firefighter';

/** Whether a character with these unlocks may look like this (an animal needs `animals`, the firefighter `firefighter`). */
export const lookAllowed = (look: string, unlocks: readonly string[]): boolean =>
  (!look.startsWith('animals/') || unlocks.includes('animals')) && (look !== FIREFIGHTER || unlocks.includes('firefighter'));

export interface CorrectMessage {
  x: number;
  y: number;
  z: number;
  /** Moves sent before this correction carry an older epoch and are ignored. */
  epoch: number;
}

/** [sessionId, x, z, name, characterId] per player, positions rounded to a tenth of a tile (the character's id, as in the room's state, is what stays the same from room to room). */
export type DotsMessage = [string, number, number, string, string][];

/** Their own car, left parked: the model + 1 (0: no car, or they're driving it), where, and its heading in radians. */
export interface ParkedCarMessage {
  model: number;
  x: number;
  z: number;
  yaw: number;
}

/**
 * The host's town, as the clients encode it: the traffic (`cars`) and the
 * townsfolk (`people`), packed into bytes, and the looks of townsfolk added
 * since the town was built. The room only checks its size and passes it on.
 */
export interface WorldMessage {
  cars: Uint8Array;
  people: Uint8Array;
  looks: string[];
}

/** Most bytes a world message may carry. */
export const WORLD_MAX_BYTES = 16_384;
/** The host's world messages, at most this many a second. */
export const WORLD_PER_SECOND = 12;
/** No world message from the host for this long: someone else takes over. */
export const HOST_SILENT_MS = 3_000;

/**
 * Heading in radians ↔ the 0-65535 on the wire. (A byte's 1.4° steps were
 * enough to see from a passenger's seat: the camera behind a car swung with
 * each step.)
 */
export const quantizeYaw = (yaw: number): number => Math.round((yaw / (2 * Math.PI)) * 65536) & 0xffff;
export const yawFromWire = (q: number): number => (q / 65536) * 2 * Math.PI;

/** Manage's right-click on its map, sent on to the game playing the character (POST /mp/goto). */
export interface GotoMessage {
  /** The town's key (its room's), and the spot in its own tiles. */
  town: string;
  x: number;
  y: number;
  /** Show the way there, or take them straight there. */
  how: 'directions' | 'transport';
  /** What's there, for the directions' last line ("near Elm Street"). */
  label: string;
}
