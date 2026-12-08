// Hugs, high fives and picnics: what players do together (docs/interactions.md).
//
// A hug or a high five takes two: one player asks (MSG_ASK), the other is told
// (MSG_ASKED) and says yes or no (MSG_ANSWER), and only then do both get it on
// them (Player.act, each naming the other) for GESTURE_MS, when the room clears
// it. Asking someone who's already asked you the same is a yes. A townsperson
// stopped to chat with you, or following you, needs no asking (MSG_ACT).
//
// A picnic is one press: MSG_PICNIC lays a picnic table where the player says
// and sits them at it; anyone else can sit at a free seat (MSG_SIT). Who sits
// where is on each player (`act`), so the picnic itself is only where it is;
// once nobody's sat at it, it's packed away.
//
// Like movement and company, where things are is the client's word: the room
// only checks it's beside them, in the town, clear of other picnics, and that
// both of a pair are on foot, free and near each other.

import type { MapSchema } from '@colyseus/schema';
import { inBounds, type Bounds } from './movement.ts';
import { ACT_SIT, ASK_MS, GESTURES, GESTURE_MS, MSG_ANSWERED, MSG_ASKED, PICNIC_SEATS, quantizeYaw } from './protocol.ts';
import { Picnic, type Player } from './schema.ts';
import { isTrainRide, parseTrainRide } from '../rail.ts';

/** How near (tiles) two players must be to start a hug or a high five: the game's own reach, and what the network lags. */
export const GESTURE_REACH = 2.5;
/** Further apart than this mid-hug (tiles: one walked off, or was put back), it's over for both. */
export const GESTURE_BREAK = 4;
/** How near (tiles) a player must be to where they lay a picnic, or to a picnic they sit at. */
export const PICNIC_REACH = 2.5;
/** A sitter further than this from their picnic (tiles) has got up. */
export const PICNIC_LEAVE = 3;
/** Least distance between two picnics' middles (tiles): a table and its benches are about half a tile across. */
export const PICNIC_APART = 1.2;
/** Most picnics out in one town at once. */
export const MAX_PICNICS = 40;
/** Least time between one player's asks (ms). */
export const ASK_GAP_MS = 1_000;

/** A player as the interactions see them (the room's PlayerRuntime, in part). */
export interface Party {
  session: string;
  player: Player;
  /** The townsfolk in their company (company.ts): only they can be hugged without asking. */
  company: readonly { record: number }[];
}

/** What the room lends the interactions. */
export interface InteractHost {
  /** A player who's here, placed and connected; null if not. */
  party(session: string): Party | null;
  parties(): Iterable<Party>;
  send(session: string, type: string, message: unknown): void;
  picnics(): MapSchema<Picnic>;
  bounds(): Bounds;
}

/** Player.act, read. */
export type Act =
  | { kind: 'hug' | 'five'; partner: string; record: number | null }
  | { kind: 'sit'; picnic: string; seat: number }
  | null;

export function parseAct(s: string): Act {
  if (!s) return null;
  const f = s.split(',');
  if ((f[0] === 'hug' || f[0] === 'five') && f.length === 2) {
    const record = f[1].startsWith('#') ? Number(f[1].slice(1)) : null;
    return { kind: f[0], partner: record === null ? f[1] : '', record };
  }
  if (f[0] === ACT_SIT && f.length === 3) return { kind: 'sit', picnic: f[1], seat: Number(f[2]) };
  return null;
}

const finite = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);
/**
 * How far apart two players are (tiles). Two aboard the same train are measured in its carriages (their ride tags'
 * u, v): each one's world position lags the train by their own round trip, at 40 tiles a second, so side by side
 * aboard they can be many tiles apart in the world.
 */
export const apart = (a: { x: number; z: number; ride?: string }, b: { x: number; z: number; ride?: string }): number => {
  const ta = a.ride ? parseTrainRide(a.ride) : null;
  const tb = ta && b.ride ? parseTrainRide(b.ride) : null;
  if (ta && tb && ta.train === tb.train) return Math.hypot(ta.u - tb.u, ta.v - tb.v);
  return Math.hypot(a.x - b.x, a.z - b.z);
};
/** On their own feet: not in a car (driving or riding in one) and not away. Stood aboard a train counts (#40). */
export const onFoot = (p: Pick<Player, 'car' | 'ride' | 'away'>): boolean => p.car === 0 && (p.ride === '' || isTrainRide(p.ride)) && !p.away;

interface Ask {
  to: string;
  kind: string;
  at: number;
}

export class Interactions {
  /** Each player's open ask, by who asked. */
  private readonly asks = new Map<string, Ask>();
  /** When each player's hug or high five ends (ms). */
  private readonly until = new Map<string, number>();
  private readonly askedAt = new Map<string, number>();
  private nextPicnic = 1;

  private readonly host: InteractHost;

  constructor(host: InteractHost) {
    this.host = host;
  }

  /** On foot, here, and doing nothing with anyone. */
  private free(p: Party): boolean {
    return onFoot(p.player) && p.player.act === '';
  }

  /** `from` asks someone for a hug or a high five. */
  ask(from: Party, raw: unknown, now: number): void {
    const m = raw as { to?: unknown; kind?: unknown } | null;
    if (typeof m?.to !== 'string' || typeof m.kind !== 'string' || !GESTURES.includes(m.kind) || m.to === from.session) return;
    if (now - (this.askedAt.get(from.session) ?? -Infinity) < ASK_GAP_MS) return;
    const to = this.host.party(m.to);
    if (!to || !this.free(from) || !this.free(to) || apart(from.player, to.player) > GESTURE_REACH) return;
    this.askedAt.set(from.session, now);
    // They'd already asked us for the same: that's a yes on both sides.
    const theirs = this.asks.get(to.session);
    if (theirs && theirs.to === from.session && theirs.kind === m.kind) {
      this.asks.delete(to.session);
      this.asks.delete(from.session);
      this.host.send(to.session, MSG_ANSWERED, { by: from.session, name: from.player.name, kind: m.kind, yes: true });
      this.start(from, to, m.kind, now);
      return;
    }
    this.drop(from.session, now);
    this.asks.set(from.session, { to: to.session, kind: m.kind, at: now });
    this.host.send(to.session, MSG_ASKED, { from: from.session, name: from.player.name, kind: m.kind });
  }

  /** `by` answers someone's ask. */
  answer(by: Party, raw: unknown, now: number): void {
    const m = raw as { from?: unknown; kind?: unknown; yes?: unknown } | null;
    if (typeof m?.from !== 'string' || typeof m.yes !== 'boolean') return;
    const ask = this.asks.get(m.from);
    if (!ask || ask.to !== by.session || (typeof m.kind === 'string' && m.kind !== ask.kind)) return;
    this.asks.delete(m.from);
    const from = this.host.party(m.from);
    const yes = m.yes && !!from && this.free(from) && this.free(by) && apart(from.player, by.player) <= GESTURE_REACH;
    if (from) this.host.send(from.session, MSG_ANSWERED, { by: by.session, name: by.player.name, kind: ask.kind, yes });
    if (yes && from) this.start(from, by, ask.kind, now);
  }

  /** A hug or high five with a townsperson in their company. */
  act(p: Party, raw: unknown, now: number): void {
    const m = raw as { kind?: unknown; record?: unknown } | null;
    if (typeof m?.kind !== 'string' || !GESTURES.includes(m.kind) || !finite(m.record) || !this.free(p)) return;
    const record = m.record;
    if (!p.company.some((e) => e.record === record)) return;
    this.drop(p.session, now);
    p.player.act = `${m.kind},#${record}`;
    this.until.set(p.session, now + GESTURE_MS[m.kind]);
  }

  private start(a: Party, b: Party, kind: string, now: number): void {
    this.drop(b.session, now);
    a.player.act = `${kind},${b.session}`;
    b.player.act = `${kind},${a.session}`;
    const end = now + GESTURE_MS[kind];
    this.until.set(a.session, end);
    this.until.set(b.session, end);
  }

  /** Lay a picnic at { x, z, yaw } and sit `p` at it. */
  lay(p: Party, raw: unknown): void {
    const m = raw as { x?: unknown; z?: unknown; yaw?: unknown } | null;
    if (!finite(m?.x) || !finite(m.z) || !finite(m.yaw)) return;
    const at = { x: m.x, z: m.z };
    // Sat at another picnic: up from it first.
    if (parseAct(p.player.act)?.kind === 'sit') this.stand(p);
    // Not aboard a train: a picnic stays where it's laid, and the train would carry them off from it.
    if (!this.free(p) || isTrainRide(p.player.ride) || !inBounds(this.host.bounds(), at.x, 0, at.z) || apart(p.player, at) > PICNIC_REACH || this.host.picnics().size >= MAX_PICNICS) return;
    for (const other of this.host.picnics().values()) if (apart(other, at) < PICNIC_APART) return;
    const id = String(this.nextPicnic++);
    const picnic = new Picnic();
    picnic.x = at.x;
    picnic.z = at.z;
    picnic.yaw = quantizeYaw(m.yaw);
    picnic.by = p.player.name;
    this.host.picnics().set(id, picnic);
    p.player.act = `${ACT_SIT},${id},0`;
  }

  /** Sit `p` at a free seat of a picnic. */
  sit(p: Party, raw: unknown): void {
    const m = raw as { picnic?: unknown; seat?: unknown } | null;
    if (typeof m?.picnic !== 'string' || !finite(m.seat) || !Number.isInteger(m.seat) || m.seat < 0 || m.seat >= PICNIC_SEATS) return;
    const picnic = this.host.picnics().get(m.picnic);
    if (!picnic || apart(p.player, picnic) > PICNIC_REACH) return;
    const now = parseAct(p.player.act);
    if (now?.kind === 'sit' && now.picnic === m.picnic && now.seat === m.seat) return;
    if (now?.kind === 'sit') this.stand(p);
    if (!this.free(p) || isTrainRide(p.player.ride)) return;
    const want = `${ACT_SIT},${m.picnic},${m.seat}`;
    for (const o of this.host.parties()) if (o !== p && o.player.act === want) return;
    p.player.act = want;
  }

  /** Up from a picnic (the last up packs it away, on the next tick). */
  stand(p: Party): void {
    if (parseAct(p.player.act)?.kind === 'sit') p.player.act = '';
  }

  /** `p` has moved (or got into a car): up from a picnic they've walked off from, out of a hug they've walked out of. */
  moved(p: Party, now: number): void {
    const act = parseAct(p.player.act);
    if (!act) return;
    if (act.kind === 'sit') {
      const picnic = this.host.picnics().get(act.picnic);
      if (!onFoot(p.player) || isTrainRide(p.player.ride) || !picnic || apart(p.player, picnic) > PICNIC_LEAVE) p.player.act = '';
      return;
    }
    const partner = act.record === null ? this.host.party(act.partner) : null;
    if (!onFoot(p.player) || (act.record === null && (!partner || apart(p.player, partner.player) > GESTURE_BREAK))) this.end(p.session, now);
  }

  /** `session` is leaving, dropped or put somewhere else: their asks lapse, their hug ends for both, and they're up from any picnic. */
  left(session: string, now: number): void {
    this.drop(session, now);
    for (const [from, ask] of this.asks) if (ask.to === session) this.lapse(from, ask);
    this.end(session, now);
    const p = this.host.party(session);
    if (p) this.stand(p);
  }

  /** Their open ask withdrawn (they asked again, or started something else). */
  private drop(session: string, _now: number): void {
    const ask = this.asks.get(session);
    if (ask) this.lapse(session, ask);
  }

  private lapse(from: string, ask: Ask): void {
    this.asks.delete(from);
    const to = this.host.party(ask.to);
    this.host.send(from, MSG_ANSWERED, { by: ask.to, name: to?.player.name ?? '', kind: ask.kind, yes: false });
  }

  /** A hug or high five over: cleared on them, and on their partner if it's theirs too. */
  private end(session: string, _now: number): void {
    if (!this.until.has(session)) return;
    this.until.delete(session);
    const p = this.host.party(session);
    const act = p ? parseAct(p.player.act) : null;
    if (p && act && act.kind !== 'sit') {
      p.player.act = '';
      if (act.record === null) {
        const partner = this.host.party(act.partner);
        if (partner && parseAct(partner.player.act)?.kind !== 'sit' && partner.player.act.endsWith(`,${session}`)) {
          partner.player.act = '';
          this.until.delete(partner.session);
        }
      }
    }
  }

  /** The room's tick: hugs and high fives run out, asks lapse, partners gone end theirs, and empty picnics are packed away. */
  tick(now: number): void {
    for (const [session, end] of this.until) {
      const p = this.host.party(session);
      const act = p ? parseAct(p.player.act) : null;
      const gone = act && act.kind !== 'sit' && act.record === null && !this.host.party(act.partner);
      if (now >= end || !p || gone) this.end(session, now);
      if (!p) this.until.delete(session);
    }
    for (const [from, ask] of this.asks) if (now - ask.at > ASK_MS || !this.host.party(from) || !this.host.party(ask.to)) this.lapse(from, ask);
    if (this.host.picnics().size === 0) return;
    const sat = new Set<string>();
    for (const p of this.host.parties()) {
      const act = parseAct(p.player.act);
      if (act?.kind === 'sit') sat.add(act.picnic);
    }
    for (const id of [...this.host.picnics().keys()]) if (!sat.has(id)) this.host.picnics().delete(id);
  }
}
