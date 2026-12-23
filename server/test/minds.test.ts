// Extraction (src/minds/, docs/extraction-contract.md): the conversation's logic on
// its own, then the routes end to end over a stand-in for the sim worker. The sim's
// side (Minds.cs) is checked by the sim itself; here it's canned answers.

import assert from 'node:assert/strict';
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { after, before, test } from 'node:test';
import { SESSION_COOKIE } from '../src/app.ts';
import { seal } from '../src/cookies.ts';
import type { Llm } from '../src/minds/llm.ts';
import { cardAnswered, cardDone, cardsFor, happiness, newBond, opening, placeWords, proofsOf, reply, type Bond, type Mind } from '../src/minds/mind.ts';
import { createMindRoutes } from '../src/minds/routes.ts';
import { MemoryPersistence, starterTowns } from '../src/multiplayer/persistence.ts';

const mind = (over: Partial<Mind> = {}): Mind => ({
  id: 7, name: 'Nora Pell', first: 'Nora', gender: 'woman', age: 34, role: 'adult', household: 'Lives with a partner', householdKind: 'couple',
  work: { place: 'Mill Street Books', kind: 'Shop', pay: 37310, building: 12 }, workKind: 'working', money: 4812, moneyDays: 31, doing: 'At work at Mill Street Books',
  at: [10, 20], clock: '11:05 AM', pay: 37310, income: 60000, home: 'building 41', homeBuilding: 41,
  happiness: [
    { key: 'money', label: 'Money', score: 50, note: '$60,000 a year coming in at home' },
    { key: 'security', label: 'Security', score: 52, note: "31 days' income put by" },
    { key: 'work', label: 'Work', score: 68, note: 'Works at Mill Street Books' },
    { key: 'time', label: 'Time', score: 60, note: 'a 6-minute commute' },
    { key: 'people', label: 'People', score: 62, note: 'Lives with 1 other' },
    { key: 'mood', label: 'Mood', score: 55, note: 'Even' },
  ],
  today: [{ time: '7:42 AM', what: 'Going to work: Mill Street Books', status: 'done' }, { time: '5:30 PM', what: 'Going home: building 41', status: 'next' }],
  atHome: false, onTrip: false, standing: null, spend: 1, leaves: '7:42 AM',
  next: { clock: '12:10 PM', what: "Lunch: Rosa's Café", purpose: 'Lunch', with: false },
  family: [{ name: 'Sam', age: 36, role: 'adult' }],
  shops: [{ building: 3, name: "Rosa's Café", minutes: 4, againstTown: -6, stock: true }, { building: 5, name: 'Corner Shop', minutes: 2, againstTown: 3, stock: true }],
  openings: [{ building: 9, name: 'Harbor Office', kind: 'Office', pay: 51560, minutes: 9 }],
  ...over,
});

test('placeWords: their own house is home, anyone else\'s a friend\'s', () => {
  assert.equal(placeWords({ homeBuilding: 41 }, 'Going home: building 41'), 'Going home');
  assert.equal(placeWords({ homeBuilding: 41 }, 'going home: home'), 'going home');
  assert.equal(placeWords({ homeBuilding: 41 }, 'Visit: building 7'), "Visit: a friend's home");
});

test('happiness counts their goal more', () => {
  const parts = mind().happiness;
  const none = happiness(parts, null).score;
  assert.ok(happiness(parts, 'money').score < none, 'money is their weakest part: weighting it lowers the score');
  assert.ok(happiness(parts, 'people').score > none);
  assert.equal(happiness(parts, null).band, 'Getting by');
});

test('without a model: the revelation, the deal, a plan proposed and approved', async () => {
  const m = mind();
  const bond = newBond('town', 7);
  const first = await opening(null, m, bond, 'Juniper Falls');
  assert.equal(first[0].from, 'town');
  assert.equal(first[1].choices?.length, 3);
  assert.ok(first[1].choices!.every((c) => c.id.startsWith('proof:')));
  // Proof after proof, till they're convinced: then the goals.
  let last;
  for (const proof of proofsOf(m)) {
    if (bond.stage === 'awake') break;
    last = await reply(null, m, bond, 'Juniper Falls', { choice: proof.id });
  }
  assert.equal(bond.stage, 'awake');
  assert.equal(bond.proofs.given, bond.proofs.needed);
  assert.ok(last!.at(-1)!.choices!.some((c) => c.id === 'goal:money'));
  // A proof already used doesn't count twice.
  const given = bond.proofs.given;
  await reply(null, m, bond, 'Juniper Falls', { choice: 'goal:money' });
  assert.equal(bond.goal, 'money');
  assert.equal(bond.proofs.given, given);
  // Asked what they'd do: their ideas, as cards, best for their goal first.
  const plans = await reply(null, m, bond, 'Juniper Falls', { choice: 'ask:plans' });
  const cards = plans.filter((x) => x.card).map((x) => x.card!);
  assert.equal(cards.length, 2);
  assert.equal(cards[0].act, 'change_job', 'the job that pays more, for someone who wants money');
  // Approved: what the sim's asked to do; then its answer, and what's kept for after a restart.
  const a = cardAnswered(bond, cards[0].id, true)!;
  assert.deepEqual(a.ask, { act: 'change_job', place: 9 });
  const after = await cardDone(null, m, bond, 'Juniper Falls', a.card, { ok: true, what: 'Hired at Harbor Office, starting tomorrow.', town: 'Nora got a job at Harbor Office.' }, true);
  assert.equal(a.card.state, 'done');
  assert.equal(bond.standing.job, 9);
  assert.equal(after[0].from, 'town');
  // Answered once only; the other declined.
  assert.equal(cardAnswered(bond, cards[0].id, true), null);
  assert.equal(cardAnswered(bond, cards[1].id, false)!.card.state, 'declined');
});

test('cards are only what the sim could do now', () => {
  const bond: Bond = { ...newBond('t', 1), stage: 'awake', goal: 'time' };
  const retired = cardsFor(mind({ role: 'retiree', workKind: 'retired', work: null, openings: [], atHome: true, next: undefined }), bond);
  assert.ok(!retired.some((c) => ['change_job', 'extra_hours', 'ask_raise', 'go_home', 'skip_next'].includes(c.act)));
  const atSchoolRun = cardsFor(mind({ next: { clock: '3:00 PM', what: 'Picking up: School', purpose: 'PickUp', with: true } }), bond);
  assert.ok(!atSchoolRun.some((c) => c.act === 'skip_next'), 'never skip a trip someone is counting on');
});

test("a model's reply is kept word for word for the next turn; an echo of the player isn't kept at all", async () => {
  const seen: { role: string; content: string }[][] = [];
  let echo = false;
  const llm: Llm = {
    name: 'fake',
    warm() {},
    async reply(turns) {
      seen.push(turns);
      const last = turns.at(-1)!.content;
      const said = /The voice says: "([^"]*)"/.exec(last)?.[1] ?? '';
      const raw = JSON.stringify({ say: echo ? said : 'Who is that?' });
      return { data: JSON.parse(raw), raw };
    },
  };
  const m = mind();
  const bond = newBond('town', 7);
  await opening(llm, m, bond, 'Town');
  await reply(llm, m, bond, 'Town', { text: 'Hello there, Nora' });
  // The second call gave back the first exchange exactly as it was.
  const firstAsked = seen[0].at(-1)!.content;
  assert.equal(seen[1][1].content, firstAsked);
  assert.equal(seen[1][2].content, JSON.stringify({ say: 'Who is that?' }));
  echo = true;
  // A turn tells it only the facts that changed: none, here.
  assert.ok(seen[0].at(-1)!.content.includes('[now]'));
  assert.ok(!seen[1].at(-1)!.content.includes('[now]'));
  const out = await reply(llm, m, bond, 'Town', { text: 'I can see your whole life from outside your town' });
  assert.notEqual(out.at(-1)!.text, 'I can see your whole life from outside your town');
  assert.equal(out.at(-1)!.raw, undefined);
});

// --- The routes, over a stand-in sim ---------------------------------------------------------

const SECRET = 'z'.repeat(40);
const APP = 'http://localhost:5173';
const TOWN = starterTowns()[3].key;
const orders: unknown[] = [];
let server: Server;
let base = '';

const fakeSim = {
  running: (key: string) => (key === TOWN ? {} : null),
  pool: {
    onReady: (_t: unknown) => {},
    async minds(key: string, kind: string, body: { i?: number; query?: Record<string, unknown>; act?: string; place?: number }) {
      if (key !== TOWN) return null;
      const people = [mind(), mind({ id: 8, name: 'Ivy Pell', first: 'Ivy', age: 9, role: 'child', workKind: 'student', work: null })];
      if (kind === 'people') return { total: people.length, people: people.map(({ happiness: _h, shops: _s, openings: _o, ...p }) => p) };
      if (kind === 'mind') return people.find((p) => p.id === body.i) ?? null;
      orders.push(body);
      return { ok: true, what: 'Heading home now.', town: 'Nora set off home.' };
    },
  },
};

async function api(sub: string, method: string, path: string, body?: unknown) {
  const res = await fetch(`${base}${path}`, {
    method,
    headers: { cookie: `${SESSION_COOKIE}=${seal(SECRET, { sub, name: sub, email: null, idToken: 't' }, 3600)}`, ...(body ? { 'content-type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  });
  return { status: res.status, json: res.status === 204 ? null : ((await res.json()) as any) };
}

before(async () => {
  const persistence = new MemoryPersistence();
  const routes = createMindRoutes({ persistence, sessionSecret: SECRET, appUrl: APP } as any, fakeSim as any, null);
  server = createServer((req, res) => void routes(req, res).then((handled) => handled || (res.writeHead(404), res.end())));
  await new Promise<void>((r) => server.listen(0, r));
  base = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
});
after(() => server.close());

test('routes: find someone, wake them, talk, approve, and the limits', async () => {
  assert.equal((await fetch(`${base}/mp/minds/partners`)).status, 401);
  const found = await api('a', 'GET', `/mp/minds/people?town=${encodeURIComponent(TOWN)}`);
  assert.equal(found.status, 200);
  assert.equal(found.json.total, 2);
  assert.equal(found.json.people[1].extractable, false);
  assert.equal(found.json.people[1].whyNot, 'Children can’t be woken.');
  assert.equal((await api('a', 'POST', '/mp/minds/partners', { town: TOWN, person: 8 })).json.code, 'child');

  const woke = await api('a', 'POST', '/mp/minds/partners', { town: TOWN, person: 7 });
  assert.equal(woke.status, 201);
  assert.equal(woke.json.partner.stage, 'told');
  assert.equal(woke.json.messages.length, 2);
  assert.ok(!('asked' in woke.json.messages[1]), "the model's turn stays on the server");
  const id = woke.json.partner.id;
  // Nobody's awake for two accounts.
  assert.equal((await api('b', 'POST', '/mp/minds/partners', { town: TOWN, person: 7 })).json.code, 'taken');
  assert.equal((await api('b', 'GET', `/mp/minds/people?town=${encodeURIComponent(TOWN)}`)).json.people[0].taken, true);

  for (let k = 0; k < 4; k++) {
    const p = (await api('a', 'GET', `/mp/minds/partners/${id}`)).json.partner;
    if (p.stage === 'awake') break;
    const msgs = (await api('a', 'GET', `/mp/minds/partners/${id}/messages`)).json.messages;
    const proof = msgs.at(-1).choices.find((c: { id: string }) => c.id.startsWith('proof:'));
    assert.equal((await api('a', 'POST', `/mp/minds/partners/${id}/messages`, { choice: proof.id })).status, 200);
  }
  await api('a', 'POST', `/mp/minds/partners/${id}/messages`, { choice: 'goal:time' });
  // Asked plainly, until they're willing (they can say no).
  let card;
  for (let k = 0; k < 20 && !card; k++) card = (await api('a', 'POST', `/mp/minds/partners/${id}/messages`, { text: 'Go home now.' })).json.messages.find((x: { card?: unknown }) => x.card)?.card;
  assert.equal(card.act, 'go_home');
  const done = await api('a', 'POST', `/mp/minds/partners/${id}/cards/${card.id}`, { approve: true });
  assert.equal(done.status, 200);
  assert.equal(done.json.card.state, 'done');
  assert.deepEqual(orders.at(-1), { i: 7, act: 'go_home', place: -1 });
  assert.equal(done.json.messages[0].text, 'Nora set off home.');
  // The next plan waits.
  let next;
  for (let k = 0; k < 20 && !next; k++) next = (await api('a', 'POST', `/mp/minds/partners/${id}/messages`, { text: 'Can you save more money?' })).json.messages.find((x: { card?: unknown }) => x.card)?.card;
  const wait = await api('a', 'POST', `/mp/minds/partners/${id}/cards/${next.id}`, { approve: true });
  assert.equal(wait.status, 429);
  assert.equal(wait.json.code, 'cooldown');

  const awake = await api('b', 'GET', `/mp/minds/awake?town=${encodeURIComponent(TOWN)}`);
  assert.equal(awake.json.awake.length, 1);
  assert.equal(awake.json.awake[0].mine, false);
  assert.ok(!('money' in awake.json.awake[0]) || typeof awake.json.awake[0].money === 'string', 'bands, never figures');

  // Released: the sim's told, and they can be woken by someone else.
  assert.equal((await api('a', 'DELETE', `/mp/minds/partners/${id}`)).status, 204);
  assert.equal((orders.at(-1) as { act: string }).act, 'release');
  assert.equal((await api('b', 'POST', '/mp/minds/partners', { town: TOWN, person: 7 })).status, 201);
});
