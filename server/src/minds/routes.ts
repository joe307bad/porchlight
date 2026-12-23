// Extraction's routes (docs/extraction-contract.md), for the Apple app:
//
//   GET    /mp/minds/towns                      the towns you can search, and how many are awake in each
//   GET    /mp/minds/people?town=&…             a town's residents, filtered and paged
//   GET    /mp/minds/people/<id>?town=          one, with their day
//   GET    /mp/minds/partners                   yours (three at most)
//   POST   /mp/minds/partners                   wake someone: { town, person }
//   GET    /mp/minds/partners/<id>              one of them
//   DELETE /mp/minds/partners/<id>              let them go back to sleep
//   GET    /mp/minds/partners/<id>/messages     the conversation
//   POST   /mp/minds/partners/<id>/messages     say something: { text } or { choice }
//   POST   /mp/minds/partners/<id>/cards/<card> approve a plan, or not: { approve }
//   GET    /mp/minds/awake?town=                who's awake there, anyone's, as bands
//
// The sim knows the people (its `people`, `mind` and `order` asks: sim/…/Life/Minds.cs);
// the database keeps the bonds (partners); mind.ts holds the conversation; llm.ts words it.

import type { IncomingMessage, ServerResponse } from 'node:http';
import { foreignOrigin, readJson, readSession, type GameDeps } from '../multiplayer/accounts.ts';
import { MAX_PARTNERS, PartnerError, starterOf, type PartnerRow } from '../multiplayer/persistence.ts';
import type { SimLink } from '../sim/link.ts';
import type { Llm } from './llm.ts';
import { band, DONE, placeWords, prefix, cardAnswered, cardDone, COOLDOWN_MS, happiness, moneyBand, newBond, opening, pronouns, reply, shown, type Bond, type Mind } from './mind.ts';

const PREFIX = '/mp/minds';
const PAGE = 50;

export function createMindRoutes(deps: GameDeps, sim: SimLink | null, llm: Llm | null) {
  /** Accounts with a reply on its way: one at a time each. */
  const busy = new Set<string>();
  const townName = async (accountId: string, key: string) => (await deps.persistence.listTowns(accountId)).find((t) => t.key === key)?.name ?? starterOf(key)?.name ?? 'Town';

  const running = (key: string) => (sim ? sim.running(key, Date.now()) : null);

  async function mindOf(key: string, person: number): Promise<Mind | null> {
    if (!running(key)) return null;
    return (await sim!.pool.minds(key, 'mind', { i: person })) as Mind | null;
  }

  /** Whatever's been changed for partners goes back into a town the sim's started again (its books aren't saved). */
  async function restore(key: string): Promise<void> {
    if (!deps.persistence.ready) return;
    for (const row of await deps.persistence.partnersIn(key)) {
      const s = (row.data as unknown as Bond).standing;
      if (!s || (s.hours === 1 && s.raise === 1 && s.job < 0 && s.spend === 1)) continue;
      await sim!.pool.minds(key, 'order', { i: row.person, act: 'restore', place: s.job, value: { hours: s.hours, raise: s.raise, spend: s.spend } });
    }
  }
  if (sim) {
    const before = sim.pool.onReady;
    sim.pool.onReady = (town) => {
      before(town);
      // After this tick's done with: the worker's ready for asks.
      setTimeout(() => void restore(town.key).catch((err: Error) => console.warn(`minds: ${town.key} not restored: ${err.message}`)), 500);
    };
  }

  /** A partner as the app has it. */
  /** Has the model read this conversation ahead of the player's next turn (llm.warm): after a reply, and when the chat opens. */
  function ahead(row: PartnerRow, accountId: string, bond: Bond, mind?: Mind | null): void {
    if (!llm) return;
    void (async () => {
      const m = mind ?? (await mindOf(row.townKey, row.person));
      if (m) llm.warm(prefix(m, bond, await townName(accountId, row.townKey)));
    })().catch(() => {});
  }

  async function partnerJson(row: PartnerRow, accountId: string, mind?: Mind | null): Promise<Record<string, unknown>> {
    const bond = row.data as unknown as Bond;
    const m = mind === undefined ? await mindOf(row.townKey, row.person) : mind;
    const h = m ? happiness(m.happiness, bond.goal) : null;
    if (m && h) {
      bond.lastHappiness = h.score;
      bond.lastMoneyDays = m.moneyDays;
    }
    return {
      id: row.id,
      town: row.townKey,
      townName: await townName(accountId, row.townKey),
      person: row.person,
      name: row.name,
      first: m?.first ?? row.name.split(' ')[0],
      gender: m?.gender ?? null,
      pronouns: m ? pronouns(m.gender) : null,
      age: m?.age ?? null,
      stage: bond.stage,
      proofs: { given: bond.proofs.given, needed: bond.proofs.needed },
      goal: bond.goal,
      trust: bond.trust,
      money: m?.money ?? null,
      moneyDays: m?.moneyDays ?? null,
      pay: m?.pay ?? null,
      work: m?.work ?? null,
      happiness: h,
      doing: m?.doing ?? 'Out of reach: the town isn’t running right now',
      clock: m?.clock ?? null,
      at: m?.at ?? null,
      since: row.createdAt,
      model: llm?.name ?? null,
      cooldown: Math.max(0, Math.ceil((bond.lastApproved + COOLDOWN_MS - Date.now()) / 1000)),
    };
  }

  return async (req: IncomingMessage, res: ServerResponse): Promise<boolean> => {
    const [path, query = ''] = (req.url ?? '/').split('?');
    if (path !== PREFIX && !path.startsWith(`${PREFIX}/`)) return false;
    const send = (status: number, body: unknown): true => {
      if (status >= 500) console.warn(`${req.method} ${path} → ${status}: ${(body as { error?: string })?.error ?? ''}`);
      if (status === 204) {
        res.writeHead(204, { 'cache-control': 'no-store' });
        res.end();
        return true;
      }
      res.writeHead(status, { 'content-type': 'application/json', 'cache-control': 'no-store' });
      res.end(JSON.stringify(body));
      return true;
    };
    const session = readSession(deps.sessionSecret, req.headers.cookie);
    if (!session) return send(401, { error: 'Not signed in.' });
    if (foreignOrigin(deps.appUrl, req.headers.origin)) return send(403, { error: 'Wrong origin.' });
    if (!deps.persistence.ready) return send(503, { error: 'The game is starting up. Try again in a moment.' });
    const account = await deps.persistence.account(session.sub, session.name);
    if (account.banned) return send(403, { error: 'This account is banned.' });
    if (!sim) return send(503, { error: "This server doesn't run its towns' lives, so nobody can be woken here.", code: 'no_sim' });
    const parts = path.split('/').slice(3).map(decodeURIComponent); // after /mp/minds
    const q = new URLSearchParams(query);
    const body = async (): Promise<Record<string, unknown>> => {
      if (!req.headers['content-type']?.startsWith('application/json')) throw new PartnerError('Send JSON.', 415, 'json');
      return ((await readJson(req, 8 * 1024)) ?? {}) as Record<string, unknown>;
    };

    try {
      // --- Towns ---
      if (parts[0] === 'towns' && parts.length === 1) {
        if (req.method !== 'GET') return send(405, { error: 'Method not allowed.' });
        const towns = await deps.persistence.listTowns(account.id);
        const awake = await deps.persistence.partnersIn(null);
        const out = [];
        for (const t of towns) {
          const live = !!running(t.key);
          const count = live ? ((await sim.pool.minds(t.key, 'people', { query: { limit: 1 } })) as { total: number } | null)?.total ?? null : null;
          out.push({ key: t.key, name: t.name, people: count, awake: awake.filter((p) => p.townKey === t.key).length, running: live });
        }
        return send(200, { towns: out });
      }

      // --- People ---
      if (parts[0] === 'people') {
        if (req.method !== 'GET') return send(405, { error: 'Method not allowed.' });
        const key = q.get('town') ?? '';
        if (!(await deps.persistence.mayEnter(account.id, key))) return send(403, { error: "That town is someone else's." });
        if (!running(key)) return send(503, { error: "That town isn't running right now. Try again in a minute.", code: 'not_running' });
        const awake = await deps.persistence.partnersIn(key);
        const mark = (p: Record<string, unknown>) => {
          const who = awake.find((a) => a.person === p.id);
          const mine = who?.accountId === account.id;
          const taken = !!who && !mine;
          const child = p.role === 'child';
          return { town: key, ...p, pronouns: pronouns(p.gender as Mind['gender']), taken, mine, extractable: !child && !who, whyNot: child ? 'Children can’t be woken.' : mine ? 'Already yours.' : taken ? 'Someone else has woken them.' : null };
        };
        if (parts.length === 2) {
          const id = Number(parts[1]);
          if (!Number.isInteger(id) || id < 0) return send(404, { error: 'No such person.' });
          const m = await mindOf(key, id);
          if (!m || m.householdKind === null) return send(404, { error: 'No such person.' });
          const { happiness: _h, shops: _s, openings: _o, standing: _st, ...rest } = m;
          // Looked at, perhaps to be woken: the model reads who they are now, so their first words come quickly.
          if (llm && m.role !== 'child') void townName(account.id, key).then((town) => llm.warm(prefix(m, newBond(key, id), town))).catch(() => {});
          return send(200, { ...mark(rest as unknown as Record<string, unknown>), today: m.today.filter((e) => !e.tomorrow).map((e) => ({ clock: e.time, what: placeWords(m, e.what), done: DONE.has(e.status) })) });
        }
        const age = (q.get('age') ?? '').match(/^(\d+)-(\d*)$/);
        const offset = Math.max(0, Number(q.get('offset')) || 0);
        const search = {
          q: q.get('q') || null, gender: q.get('gender') || null, household: q.get('household') || null, work: q.get('work') || null,
          money: q.get('money') || null, sort: q.get('sort') || null, ageMin: age ? Number(age[1]) : -1, ageMax: age && age[2] ? Number(age[2]) : -1, offset, limit: PAGE,
        };
        const answer = (await sim.pool.minds(key, 'people', { query: search })) as { total: number; people: Record<string, unknown>[] } | null;
        if (!answer) return send(503, { error: "That town didn't answer. Try again.", code: 'not_running' });
        return send(200, { total: answer.total, offset, next: offset + PAGE < answer.total ? offset + PAGE : null, people: answer.people.map(mark) });
      }

      // --- Who's awake ---
      if (parts[0] === 'awake' && parts.length === 1) {
        if (req.method !== 'GET') return send(405, { error: 'Method not allowed.' });
        const key = q.get('town') ?? '';
        if (!(await deps.persistence.mayEnter(account.id, key))) return send(403, { error: "That town is someone else's." });
        const rows = await deps.persistence.partnersIn(key);
        const live = running(key) && rows.length ? ((await sim.pool.minds(key, 'people', { query: { ids: rows.map((r) => r.person), limit: 200 } })) as { people: Record<string, unknown>[] } | null) : null;
        const out = [];
        for (const r of rows) {
          const bond = r.data as unknown as Bond;
          const p = live?.people.find((x) => x.id === r.person);
          const player = r.accountId === account.id ? 'You' : (await deps.persistence.listCharacters(r.accountId))[0]?.name ?? 'Someone';
          out.push({
            name: r.name, doing: (p?.doing as string) ?? 'Somewhere in town', player, mine: r.accountId === account.id, stage: bond.stage,
            money: moneyBand((p?.moneyDays as number) ?? bond.lastMoneyDays ?? 30), happiness: band(bond.lastHappiness ?? 50), at: p?.at ?? null,
          });
        }
        return send(200, { awake: out });
      }

      // --- Partners ---
      if (parts[0] === 'partners') {
        if (parts.length === 1 && req.method === 'GET') {
          const rows = await deps.persistence.partners(account.id);
          return send(200, { limit: MAX_PARTNERS, partners: await Promise.all(rows.map((r) => partnerJson(r, account.id))) });
        }
        if (parts.length === 1 && req.method === 'POST') {
          const b = await body();
          const key = typeof b.town === 'string' ? b.town : '';
          const person = Number(b.person);
          if (!(await deps.persistence.mayEnter(account.id, key))) return send(403, { error: "That town is someone else's." });
          if (!running(key)) return send(503, { error: "That town isn't running right now. Try again in a minute.", code: 'not_running' });
          if (!Number.isInteger(person) || person < 0) return send(404, { error: 'No such person.', code: 'not_found' });
          const m = await mindOf(key, person);
          if (!m || m.householdKind === null) return send(404, { error: 'No such person.', code: 'not_found' });
          if (m.role === 'child') return send(403, { error: 'Children can’t be woken.', code: 'child' });
          if (busy.has(account.id)) return send(429, { error: 'One thing at a time.', code: 'busy' });
          busy.add(account.id);
          try {
            const bond = newBond(key, person);
            const row = await deps.persistence.addPartner(account.id, key, person, m.name, bond as unknown as Record<string, unknown>);
            const town = await townName(account.id, key);
            const messages = await opening(llm, m, bond, town);
            await deps.persistence.savePartner(row.id, bond as unknown as Record<string, unknown>);
            row.data = bond as unknown as Record<string, unknown>;
            ahead(row, account.id, bond, m);
            return send(201, { partner: await partnerJson(row, account.id, m), messages: messages.map(shown) });
          } finally {
            busy.delete(account.id);
          }
        }
        const row = (await deps.persistence.partners(account.id)).find((r) => r.id === parts[1]);
        if (!row) return send(404, { error: 'Not one of yours.' });
        const bond = row.data as unknown as Bond;
        if (parts.length === 2 && req.method === 'GET') return send(200, { partner: await partnerJson(row, account.id) });
        if (parts.length === 2 && req.method === 'DELETE') {
          await deps.persistence.releasePartner(account.id, row.id);
          if (running(row.townKey)) await sim.pool.minds(row.townKey, 'order', { i: row.person, act: 'release' });
          return send(204, null);
        }
        if (parts.length === 3 && parts[2] === 'messages') {
          if (req.method === 'GET') {
            ahead(row, account.id, bond);
            return send(200, { messages: bond.messages.map(shown), partner: await partnerJson(row, account.id) });
          }
          if (req.method !== 'POST') return send(405, { error: 'Method not allowed.' });
          const b = await body();
          const text = typeof b.text === 'string' ? b.text : undefined;
          const choice = typeof b.choice === 'string' ? b.choice : undefined;
          if (!text?.trim() && !choice) return send(400, { error: 'Say something.' });
          const m = await mindOf(row.townKey, row.person);
          if (!m) return send(503, { error: "Their town isn't running right now. Try again in a minute.", code: 'not_running' });
          if (busy.has(account.id)) return send(429, { error: 'One thing at a time.', code: 'busy' });
          busy.add(account.id);
          try {
            const messages = await reply(llm, m, bond, await townName(account.id, row.townKey), { text, choice });
            await deps.persistence.savePartner(row.id, bond as unknown as Record<string, unknown>);
            ahead(row, account.id, bond, m);
            return send(200, { messages: messages.map(shown), partner: await partnerJson(row, account.id, m) });
          } finally {
            busy.delete(account.id);
          }
        }
        if (parts.length === 4 && parts[2] === 'cards' && req.method === 'POST') {
          const b = await body();
          const approve = b.approve === true;
          const m = await mindOf(row.townKey, row.person);
          if (!m) return send(503, { error: "Their town isn't running right now. Try again in a minute.", code: 'not_running' });
          if (approve && bond.lastApproved + COOLDOWN_MS > Date.now()) {
            const retryAfter = Math.ceil((bond.lastApproved + COOLDOWN_MS - Date.now()) / 1000);
            return send(429, { error: `Give the last plan time to work: one every ${COOLDOWN_MS / 60_000} minutes.`, code: 'cooldown', retryAfter });
          }
          if (busy.has(account.id)) return send(429, { error: 'One thing at a time.', code: 'busy' });
          busy.add(account.id);
          try {
            const answered = cardAnswered(bond, parts[3], approve);
            if (!answered) return send(404, { error: 'That plan isn’t open any more.' });
            const town = await townName(account.id, row.townKey);
            let messages = [] as Awaited<ReturnType<typeof cardDone>>;
            if (answered.ask && answered.willing) {
              const result = (await sim.pool.minds(row.townKey, 'order', { i: row.person, act: answered.ask.act, place: answered.ask.place ?? -1 })) as { ok: boolean; what?: string; reason?: string; town?: string } | null;
              const after = (await mindOf(row.townKey, row.person)) ?? m;
              messages = await cardDone(llm, after, bond, town, answered.card, result, true);
              await deps.persistence.savePartner(row.id, bond as unknown as Record<string, unknown>);
              ahead(row, account.id, bond, after);
              return send(200, { messages: messages.map(shown), card: answered.card, partner: await partnerJson(row, account.id, after) });
            }
            if (answered.ask) messages = await cardDone(llm, m, bond, town, answered.card, null, false);
            await deps.persistence.savePartner(row.id, bond as unknown as Record<string, unknown>);
            ahead(row, account.id, bond, m);
            return send(200, { messages: messages.map(shown), card: answered.card, partner: await partnerJson(row, account.id, m) });
          } finally {
            busy.delete(account.id);
          }
        }
      }
      return send(404, { error: 'Not found.' });
    } catch (err) {
      if (err instanceof PartnerError) return send(err.status, { error: err.message, code: err.code });
      if ((err as { status?: number }).status) return send((err as { status: number }).status, { error: (err as Error).message });
      throw err;
    }
  };
}
