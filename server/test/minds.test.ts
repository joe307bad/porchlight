// Possession (src/minds/, docs/possession-contract.md): reading commands, carrying
// them out through the sim, the narrator, then the routes end to end over a stand-in
// for the sim worker. The sim's side (Minds.cs) is checked by the sim itself
// (unity/Tools~/Checks MindsCheck); here it's canned answers.

import assert from 'node:assert/strict';
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { after, before, test } from 'node:test';
import { SESSION_COOKIE } from '../src/app.ts';
import { seal } from '../src/cookies.ts';
import type { Llm } from '../src/minds/llm.ts';
import { bondOf, choicesFor, commandIn, happiness, newBond, opening, placeWords, reply, type Hands, type Mind } from '../src/minds/mind.ts';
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
  places: [{ building: 20, name: 'Town Hall', kind: 'Civic', minutes: 6 }],
  ...over,
});

/** The sim's hands, recording what it was told. */
function hands(over: Partial<Hands> = {}): Hands & { orders: { act: string; place?: number; value?: Record<string, number> }[] } {
  const orders: { act: string; place?: number; value?: Record<string, number> }[] = [];
  return {
    orders,
    async order(act, place, value) {
      orders.push({ act, place, value });
      return act === 'ask_raise' ? { ok: false, reason: 'Business is slow: they said no.' } : { ok: true, what: 'Off you go.' };
    },
    look: async () => mind(),
    find: async (name) => (name === 'bram' ? { name: 'Bram Okafor', work: 30, workName: 'Okafor Garage', home: 31 } : null),
    players: [],
    ...over,
  };
}

test('placeWords: their own house is home, anyone else’s a neighbour’s', () => {
  assert.equal(placeWords({ homeBuilding: 41 }, 'Going home: building 41'), 'Going home');
  assert.equal(placeWords({ homeBuilding: 41 }, 'Visit: building 7'), "Visit: a neighbour's house");
});

test('happiness: the parts, mood counting a little less', () => {
  const h = happiness(mind().happiness);
  assert.equal(h.band, 'Getting by');
  assert.ok(h.score > 50 && h.score < 62);
});

test('commands read from plain words', () => {
  const m = mind();
  const players = [{ name: 'Joe Bad', x: 50, y: 60 }];
  const read = (t: string) => commandIn(t, m, players);
  assert.deepEqual(read('go to the store'), { act: 'go_to', place: 3 }, 'the cheapest shop with stock');
  assert.deepEqual(read('pop into the Corner Shop'), { act: 'go_to', place: 5 });
  assert.deepEqual(read('go to the town hall'), { act: 'go_to', place: 20 });
  assert.deepEqual(read('go outside'), { act: 'walk' });
  assert.deepEqual(read('go see the neighbours'), { act: 'visit' });
  assert.deepEqual(read('go home'), { act: 'go_home' });
  assert.deepEqual(read('go to work'), { act: 'go_work' });
  assert.deepEqual(read('get in the car and drive to work'), { act: 'go_work', drive: true });
  assert.deepEqual(read("drive to Bram's work"), { act: 'go_to', person: { name: 'bram', where: 'work' }, drive: true });
  assert.deepEqual(read('follow Joe'), { act: 'go_near', player: 'Joe Bad', follow: true });
  assert.deepEqual(read('find the other players'), { act: 'go_near' });
  assert.deepEqual(read('work longer hours'), { act: 'extra_hours' });
  assert.deepEqual(read('find a better job'), { act: 'change_job', place: 9 });
  assert.equal(read('where am I?'), null);
  assert.equal(read('how much money do I have?'), null);
});

test('without a model: possessed, then commands carried out at once, and questions answered', async () => {
  const m = mind();
  const bond = newBond();
  const first = await opening(null, m, bond, 'Juniper Falls');
  assert.equal(first[0].from, 'narrator');
  assert.ok(first[0].text.startsWith("You're Nora Pell now"));
  assert.ok(first[0].choices!.some((c) => c.id === 'look'));

  // A command: done straight away, no asking.
  const h = hands();
  const went = await reply(null, m, bond, 'Juniper Falls', { text: 'go to the store' }, h);
  assert.deepEqual(h.orders[0], { act: 'go_to', place: 3, value: undefined });
  assert.equal(went[1].did!.ok, true);
  assert.equal(went[1].did!.label, "Go to Rosa's Café");
  // A suggestion tapped: the same.
  await reply(null, m, bond, 'Juniper Falls', { choice: 'do:extra_hours' }, h);
  assert.equal(h.orders[1].act, 'extra_hours');
  assert.equal(bond.standing.hours, 1.25, 'kept, to restore if the sim starts again');
  // What the town can't do, it says why: and nothing's kept.
  const no = await reply(null, m, bond, 'Juniper Falls', { text: 'ask for a raise' }, h);
  assert.equal(no[1].did!.ok, false);
  assert.equal(no[1].text, 'Business is slow: they said no.');
  assert.equal(bond.standing.raise, 1);
  // Someone's work, by their name, by car.
  await reply(null, m, bond, 'Juniper Falls', { text: "drive to Bram's work" }, h);
  assert.deepEqual(h.orders.at(-1), { act: 'go_to', place: 30, value: { drive: 1 } });
  const nobody = await reply(null, m, bond, 'Juniper Falls', { text: "go to Zed's house" }, h);
  assert.equal(nobody[1].did!.what, 'Nobody called Zed lives in Juniper Falls.');
  // Nobody else playing: nobody to find.
  const alone = await reply(null, m, bond, 'Juniper Falls', { text: 'find the other players' }, h);
  assert.equal(alone[1].did!.ok, false);
  // A player to follow: off to where they are, and kept after.
  const p = hands({ players: [{ name: 'Joe Bad', x: 50, y: 60 }] });
  await reply(null, m, bond, 'Juniper Falls', { text: 'follow Joe' }, p);
  assert.deepEqual(p.orders[0], { act: 'go_near', place: undefined, value: { x: 50, y: 60 } });
  assert.equal(bond.follow?.player, 'Joe Bad');
  await reply(null, m, bond, 'Juniper Falls', { text: 'go home' }, p);
  assert.equal(bond.follow, undefined, 'another command stops it');
  // A question: answered from the facts, nothing done.
  const before = h.orders.length;
  const q = await reply(null, m, bond, 'Juniper Falls', { text: 'how much money do I have?' }, h);
  assert.equal(h.orders.length, before);
  assert.ok(q[1].text.includes('$4,812'));
});

test('suggestions: two places to go and one other thing, then a look around', () => {
  const c = choicesFor(mind(), newBond());
  assert.equal(c.length, 4);
  assert.equal(c.at(-1)!.id, 'look');
  assert.ok(c.filter((x) => /^do:(go_|walk|visit)/.test(x.id)).length >= 2);
});

test("an extraction partner's bond is a possession's now", () => {
  const old = { stage: 'awake', character: 'wary', proofs: { given: 3, needed: 3, used: [] }, goal: 'time', trust: 70, standing: { hours: 1.25, raise: 1, job: -1, spend: 1 }, seq: 4, lastApproved: 0,
    messages: [{ id: 'm_1', from: 'town', text: 'x', at: '', clock: '' }, { id: 'm_2', from: 'them', text: 'Hello?', at: '', clock: '', asked: 'a', raw: 'r' }, { id: 'm_3', from: 'you', text: 'Hi', at: '', clock: '' }] };
  const b = bondOf(old);
  assert.equal(b.stage, 'possessed');
  assert.equal(b.standing.hours, 1.25);
  assert.deepEqual(b.messages.map((m) => m.from), ['narrator', 'you']);
  assert.equal(b.messages[0].raw, undefined, "the old mind's words don't go back to the narrator");
});

test("the model's reply is given back word for word; a command goes to the reader's own slot", async () => {
  const seen: { turns: { role: string; content: string }[]; slot?: number }[] = [];
  const llm: Llm = {
    name: 'fake',
    warm() {},
    async reply(turns, _schema, _max, slot) {
      seen.push({ turns, slot });
      if (slot === 1) return { data: { command: 'walk' }, raw: '{"command":"walk"}' };
      const raw = JSON.stringify({ say: 'You stretch and look about you.' });
      return { data: JSON.parse(raw), raw };
    },
  };
  const m = mind();
  const bond = newBond();
  await opening(llm, m, bond, 'Town');
  const h = hands();
  await reply(llm, m, bond, 'Town', { text: 'let us get moving' }, h);
  assert.equal(seen[1].slot, 1, 'read by the command reader');
  assert.equal(h.orders[0].act, 'walk');
  // The narrator's next turn had the first exchange exactly as it was, and only what had changed since.
  assert.equal(seen[2].turns[1].content, seen[0].turns.at(-1)!.content);
  assert.equal(seen[2].turns[2].content, JSON.stringify({ say: 'You stretch and look about you.' }));
  assert.ok(seen[0].turns.at(-1)!.content.includes('[now]'));
  assert.ok(seen[2].turns.at(-1)!.content.includes('TOWN DID: Off you go.'));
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
      return { ok: true, what: 'Heading home now.' };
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

test('routes: find someone, possess them, command them, and the limits', async () => {
  assert.equal((await fetch(`${base}/mp/minds/partners`)).status, 401);
  const found = await api('a', 'GET', `/mp/minds/people?town=${encodeURIComponent(TOWN)}`);
  assert.equal(found.status, 200);
  assert.equal(found.json.people[1].possessable, false);
  assert.equal(found.json.people[1].whyNot, 'Children can’t be possessed.');
  assert.equal((await api('a', 'POST', '/mp/minds/partners', { town: TOWN, person: 8 })).json.code, 'child');

  const got = await api('a', 'POST', '/mp/minds/partners', { town: TOWN, person: 7 });
  assert.equal(got.status, 201);
  assert.equal(got.json.partner.stage, 'possessed');
  assert.equal(got.json.messages[0].from, 'narrator');
  assert.ok(!('asked' in got.json.messages[0]), "the model's turn stays on the server");
  const id = got.json.partner.id;
  // One player each.
  assert.equal((await api('b', 'POST', '/mp/minds/partners', { town: TOWN, person: 7 })).json.code, 'taken');
  assert.equal((await api('b', 'GET', `/mp/minds/people?town=${encodeURIComponent(TOWN)}`)).json.people[0].taken, true);

  // A command, carried out at once.
  const said = await api('a', 'POST', `/mp/minds/partners/${id}/messages`, { text: 'Go home now.' });
  assert.equal(said.status, 200);
  assert.deepEqual(orders.at(-1), { i: 7, act: 'go_home', place: -1 });
  assert.equal(said.json.messages[1].did.ok, true);
  assert.equal(said.json.messages[1].text, 'Heading home now.');
  // And again straight away: no waiting.
  assert.equal((await api('a', 'POST', `/mp/minds/partners/${id}/messages`, { choice: 'do:walk' })).json.messages[1].did.act, 'walk');

  const others = await api('b', 'GET', `/mp/minds/possessed?town=${encodeURIComponent(TOWN)}`);
  assert.equal(others.json.possessed.length, 1);
  assert.equal(others.json.possessed[0].mine, false);
  assert.equal(typeof others.json.possessed[0].money, 'string', 'bands, never figures');

  // Released: the sim's told, and someone else can possess them.
  assert.equal((await api('a', 'DELETE', `/mp/minds/partners/${id}`)).status, 204);
  assert.equal((orders.at(-1) as { act: string }).act, 'release');
  assert.equal((await api('b', 'POST', '/mp/minds/partners', { town: TOWN, person: 7 })).status, 201);
});
