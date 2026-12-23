// A partner's inner mind (docs/extraction.md §2–§4): the revelation, then working
// together. The sim decides and the model speaks: every fact here comes from the
// sim's answer (`Mind`, sim/…/Life/Minds.cs), the acts on offer are only those the
// sim could do now, and an act happens only when the player approves its card and
// the sim agrees. The model, when there is one, words the reply and picks from
// those lists; without it, plain lines say the same.

import type { Llm, Turn } from './llm.ts';

// --- What the sim says about someone --------------------------------------------------------

export interface Job {
  place: string;
  kind: string;
  pay: number;
  building?: number;
}

export interface HappinessPart {
  key: 'money' | 'security' | 'work' | 'time' | 'people' | 'mood';
  label: string;
  score: number;
  note: string;
}

export interface Mind {
  id: number;
  name: string;
  first: string;
  gender: 'woman' | 'man' | 'nonbinary';
  age: number;
  role: 'adult' | 'retiree' | 'child';
  household: string;
  householdKind: string | null;
  work: Job | null;
  workKind: string;
  money: number;
  moneyDays: number;
  doing: string;
  at: [number, number];
  clock: string;
  pay: number;
  income: number;
  home: string;
  homeBuilding: number;
  happiness: HappinessPart[];
  today: { time: string; what: string; status: string; tomorrow?: boolean }[];
  atHome: boolean;
  onTrip: boolean;
  standing: { hours: number; raise: number; job: number } | null;
  spend: number;
  leaves?: string;
  next?: { clock: string; what: string; purpose: string; with: boolean };
  family?: { name: string; age: number; role: string }[];
  shops: { building: number; name: string; minutes: number; againstTown: number; stock: boolean }[];
  openings: { building: number; name: string; kind: string; pay: number; minutes: number }[];
}

// --- What's kept of the bond (partners.data) --------------------------------------------------

export type Goal = 'security' | 'money' | 'time' | 'people';
export type Act = 'go_home' | 'go_to' | 'skip_next' | 'extra_hours' | 'normal_hours' | 'change_job' | 'ask_raise' | 'save_more' | 'spend_normally';

export interface Fact {
  says: string;
  how: 'sim' | 'self';
}

export interface Card {
  id: string;
  act: Act;
  place?: number;
  title: string;
  detail: string;
  effects: { label: string; value: string; good: boolean }[];
  state: 'open' | 'done' | 'declined' | 'refused';
  reason: string | null;
}

export interface Message {
  id: string;
  from: 'you' | 'them' | 'town';
  text: string;
  at: string;
  clock: string;
  facts?: Fact[];
  card?: Card;
  choices?: { id: string; label: string }[];
  /** The model's turn that led to this reply, and the reply as it wrote it: kept so later turns give them back word for word (its server then reads only what's new). Never sent to the app. */
  asked?: string;
  raw?: string;
  /** The facts that turn told the model (only what had changed since the turns before it): never sent to the app. */
  sent?: Record<string, string>;
}

/** A message as the app has it. */
export const shown = ({ asked: _a, raw: _r, sent: _s, ...m }: Message): Message => m;

export interface Bond {
  stage: 'told' | 'awake';
  character: 'curious' | 'wary' | 'delighted';
  proofs: { given: number; needed: number; used: string[] };
  goal: Goal | null;
  trust: number;
  /** What's changed in the sim for them, restored if it starts again (Minds.cs `restore`). */
  standing: { hours: number; raise: number; job: number; spend: number };
  messages: Message[];
  seq: number;
  /** When a card was last approved (ms). */
  lastApproved: number;
  /** Their happiness as last seen, for the awake list's bands. */
  lastHappiness?: number;
  lastMoneyDays?: number;
}

/** Messages kept per partner: the oldest go. */
const KEPT = 300;
/** An approved card per partner this often (ms): a plan takes the town's time to come good. */
export const COOLDOWN_MS = 2 * 60_000;

const GOAL_WORDS: Record<Goal, string> = {
  security: 'never being short of money',
  money: 'earning more and getting ahead',
  time: 'more time for myself',
  people: 'more time with the people I love',
};

export const GOAL_CHOICES: { id: string; label: string }[] = [
  { id: 'goal:security', label: 'Make sure you’re never short' },
  { id: 'goal:money', label: 'Get you ahead: earn more' },
  { id: 'goal:time', label: 'Win you back some time' },
  { id: 'goal:people', label: 'More time with your people' },
];

export const ASK_CHOICES: { id: string; label: string }[] = [
  { id: 'ask:plans', label: 'What would you do?' },
  { id: 'ask:money', label: 'How’s money?' },
  { id: 'ask:day', label: 'What’s your day like?' },
];

/** Their character, from who they are: how they take the news, and how many proofs it takes. */
export function characterOf(town: string, person: number): Bond['character'] {
  let h = 2166136261;
  for (const c of `${town}::character::${person}`) h = Math.imul(h ^ c.charCodeAt(0), 16777619) >>> 0;
  const r = h / 2 ** 32;
  return r < 0.34 ? 'curious' : r < 0.67 ? 'wary' : 'delighted';
}

export function newBond(town: string, person: number): Bond {
  const character = characterOf(town, person);
  return {
    stage: 'told',
    character,
    proofs: { given: 0, needed: character === 'delighted' ? 1 : character === 'curious' ? 2 : 3, used: [] },
    goal: null,
    trust: character === 'delighted' ? 45 : character === 'curious' ? 35 : 25,
    standing: { hours: 1, raise: 1, job: -1, spend: 1 },
    messages: [],
    seq: 0,
    lastApproved: 0,
  };
}

export function pronouns(g: Mind['gender']): { subject: string; object: string; possessive: string } {
  return g === 'woman' ? { subject: 'she', object: 'her', possessive: 'her' } : g === 'man' ? { subject: 'he', object: 'him', possessive: 'his' } : { subject: 'they', object: 'them', possessive: 'their' };
}

const dollars = (n: number) => `$${Math.round(n).toLocaleString('en-US')}`;
const lower = (s: string) => (s ? s[0].toLowerCase() + s.slice(1) : s);

// --- Happiness ------------------------------------------------------------------------------

/** One score from the sim's parts, the goal's counted more (docs/extraction.md §4). */
export function happiness(parts: HappinessPart[], goal: Goal | null): { score: number; band: string; parts: HappinessPart[] } {
  let total = 0;
  let weights = 0;
  for (const p of parts) {
    const w = goal && p.key === goal ? 2.5 : p.key === 'mood' ? 0.75 : 1;
    total += p.score * w;
    weights += w;
  }
  const score = weights ? Math.round(total / weights) : 50;
  return { score, band: band(score), parts };
}

export const band = (score: number) => (score >= 75 ? 'Thriving' : score >= 60 ? 'Content' : score >= 40 ? 'Getting by' : 'Struggling');
export const moneyBand = (days: number) => (days >= 60 ? 'Comfortable' : days >= 14 ? 'Getting by' : 'Short');

// --- Facts ----------------------------------------------------------------------------------

/** "1 minute", "4 minutes". */
const mins = (n: number) => `${n} minute${n === 1 ? '' : 's'}`;

/** A day's entries that have happened, or are happening (Focus.cs Day: start, done, failed, met, now, next, later). */
export const DONE = new Set(['done', 'failed', 'met', 'now']);

/** The sim's place words as they'd say them: their own house is home, anyone else's a friend's. */
export function placeWords(m: Pick<Mind, 'homeBuilding'>, text: string): string {
  return text
    .replace(new RegExp(`(going home|home|at home): (building ${m.homeBuilding}\\b|home\\b)`, 'gi'), '$1')
    .replace(new RegExp(`building ${m.homeBuilding}\\b`, 'g'), 'home')
    .replace(/building \d+/g, "a friend's home");
}

/** Everything they know about themselves, each with an id the model can point at. */
export function factsOf(m: Mind, bond: Bond | null): Map<string, string> {
  const f = new Map<string, string>();
  f.set('who', `I'm ${m.name}, ${m.age}. ${m.household}.`);
  if (m.work) f.set('work', m.work.place === 'Home' ? `I work from home, for ${dollars(m.work.pay)} a year.` : `I work at ${m.work.place} (${lower(m.work.kind)}), for ${dollars(m.work.pay)} a year.`);
  else f.set('work', m.workKind === 'retired' ? "I'm retired." : m.workKind === 'student' ? 'I go to school.' : "I haven't got a job.");
  f.set('money', `My household has ${dollars(m.money)} put by: ${m.moneyDays >= 9999 ? 'nothing much coming in' : `about ${m.moneyDays} days of what comes in`}.`);
  if (m.leaves) f.set('leaves', `On working days I set off at ${m.leaves}.`);
  if (m.next) f.set('next', `Next, at ${m.next.clock}: ${lower(m.next.what)}.`);
  if (m.family?.length) f.set('family', `At home there's ${m.family.map((p) => `${p.name} (${p.age})`).join(', ')}.`);
  const done = m.today.filter((e) => DONE.has(e.status) && !e.tomorrow).slice(-3);
  if (done.length) f.set('today', `Today so far: ${done.map((e) => `${e.time} ${lower(e.what)}`).join('; ')}.`);
  const parts = [...m.happiness].sort((a, b) => a.score - b.score);
  if (parts.length) f.set('feel', `What weighs on me most: ${lower(parts[0].label)} (${lower(parts[0].note)}). What's best: ${lower(parts[parts.length - 1].label)}.`);
  const cheap = [...m.shops].sort((a, b) => a.againstTown - b.againstTown);
  if (cheap.length) f.set('shops', `Shops near home: ${cheap.slice(0, 3).map((s) => `${s.name} (${s.minutes} min, ${s.againstTown === 0 ? 'usual prices' : s.againstTown < 0 ? `${-s.againstTown}% cheaper than most` : `${s.againstTown}% dearer than most`})`).join('; ')}.`);
  if (m.openings.length) f.set('jobs', `Jobs going that pay more: ${m.openings.map((o) => `${o.name} (${lower(o.kind)}, ${dollars(o.pay)} a year)`).join('; ')}.`);
  if (bond) f.set('stage', bond.stage === 'told'
    ? `I don't believe the voice yet. It has told me ${bond.proofs.given} thing${bond.proofs.given === 1 ? '' : 's'} it couldn't know.`
    : 'I know now that my town is a simulation. The voice and I are working on my life together.');
  if (bond?.goal) f.set('goal', `What I want most: ${GOAL_WORDS[bond.goal]}.`);
  // What changes from turn to turn, last: the model's server reuses what it's read before it.
  f.set('now', `It's ${m.clock}. I'm ${lower(m.doing)}.`);
  for (const [k, v] of f) f.set(k, placeWords(m, v));
  return f;
}

// --- Proofs ---------------------------------------------------------------------------------

/** What the player could tell them that only the sim could know. */
export function proofsOf(m: Mind): { id: string; label: string; fact: string }[] {
  const out: { id: string; label: string; fact: string }[] = [];
  if (m.leaves) out.push({ id: 'proof:leave', label: `You leave home at ${m.leaves} every working day.`, fact: `They set off at ${m.leaves} on working days.` });
  out.push({ id: 'proof:money', label: `Your household has exactly ${dollars(m.money)} put by.`, fact: `Their household has ${dollars(m.money)}.` });
  if (m.next) out.push({ id: 'proof:next', label: `At ${m.next.clock} you'll be ${lower(placeWords(m, m.next.what)).replace(/: (.*)/, ' ($1)').replace(' (home)', '')}.`, fact: `Next at ${m.next.clock}: ${m.next.what}.` });
  if (m.family?.length) out.push({ id: 'proof:family', label: `At home it's you and ${m.family.map((p) => p.name).join(', ')}.`, fact: `They live with ${m.family.map((p) => p.name).join(', ')}.` });
  if (m.work && m.work.place !== 'Home') out.push({ id: 'proof:pay', label: `${m.work.place} pays you ${dollars(m.work.pay)} a year.`, fact: `They earn ${dollars(m.work.pay)} at ${m.work.place}.` });
  out.push({ id: 'proof:now', label: `Right now you're ${lower(m.doing)}.`, fact: `It's ${m.clock}: ${lower(m.doing)}.` });
  return out;
}

// --- Cards ----------------------------------------------------------------------------------

/** Every act possible for them now, as cards (not yet offered), each scored for their goal. */
export function cardsFor(m: Mind, bond: Bond): (Omit<Card, 'id' | 'state' | 'reason'> & { score: number })[] {
  const out: (Omit<Card, 'id' | 'state' | 'reason'> & { score: number })[] = [];
  const goal = bond.goal;
  const g = (k: Goal, yes: number, no = 0) => (goal === k ? yes : no);
  const working = m.workKind === 'working' || m.workKind === 'home';
  const hours = bond.standing.hours;
  const dayPay = m.pay / 260;
  if (m.workKind === 'working' && m.openings.length) {
    const o = m.openings[0];
    out.push({
      act: 'change_job', place: o.building, title: `Apply at ${o.name}`,
      detail: `A job at ${o.name} (${lower(o.kind)}), ${mins(o.minutes)} from home. They'll pick between you and others.`,
      effects: [{ label: 'Pay', value: `+${dollars(o.pay - m.pay)} a year`, good: true }, { label: 'Chance', value: 'Not certain', good: false }],
      score: 3 + g('money', 4) + g('security', 2),
    });
  }
  if (m.workKind === 'none' && m.openings.length) {
    const o = m.openings[0];
    out.push({
      act: 'change_job', place: o.building, title: `Apply at ${o.name}`,
      detail: `${o.name} is hiring, ${mins(o.minutes)} from home.`,
      effects: [{ label: 'Pay', value: `${dollars(o.pay)} a year`, good: true }, { label: 'Free time', value: 'Less', good: false }],
      score: 6 + g('money', 3) + g('security', 3),
    });
  }
  if (working && hours === 1) out.push({
    act: 'extra_hours', title: 'Work longer hours', detail: 'Ten more hours a week, paid at the usual rate.',
    effects: [{ label: 'Pay', value: `+${dollars(m.pay * 0.25)} a year`, good: true }, { label: 'Free time', value: '−10 hours a week', good: false }],
    score: 2 + g('money', 4) + g('security', 2) - g('time', 4) - g('people', 3),
  });
  if (working && hours > 1) out.push({
    act: 'normal_hours', title: 'Go back to usual hours', detail: 'Drop the extra ten hours a week.',
    effects: [{ label: 'Free time', value: '+10 hours a week', good: true }, { label: 'Pay', value: `−${dollars(m.pay * 0.2)} a year`, good: false }],
    score: 1 + g('time', 5) + g('people', 4),
  });
  if (m.workKind === 'working') out.push({
    act: 'ask_raise', title: 'Ask for a raise', detail: `Ask ${m.work?.place ?? 'work'} for 5% more. Whether they say yes depends on how business is.`,
    effects: [{ label: 'Pay', value: `+${dollars(m.pay * 0.05)} a year`, good: true }, { label: 'Mood if refused', value: 'A little lower', good: false }],
    score: 2 + g('money', 3) + g('security', 1),
  });
  if (bond.standing.spend === 1 && m.moneyDays < 90) out.push({
    act: 'save_more', title: 'Spend less, put more by', detail: 'The household spends a fifth less on everyday things and saves the rest.',
    effects: [{ label: 'Savings', value: 'Grow each night', good: true }, { label: 'Mood', value: 'Tighter week', good: false }],
    score: 2 + g('security', 5) + (m.moneyDays < 14 ? 3 : 0),
  });
  if (bond.standing.spend < 1) out.push({
    act: 'spend_normally', title: 'Spend as usual again', detail: 'Stop saving harder.',
    effects: [{ label: 'Mood', value: 'Easier week', good: true }, { label: 'Savings', value: 'Grow more slowly', good: false }],
    score: 1 + g('time', 1) + g('people', 1) + (m.moneyDays > 90 ? 3 : 0),
  });
  const cheapest = [...m.shops].filter((s) => s.stock).sort((a, b) => a.againstTown - b.againstTown)[0];
  if (cheapest && !m.onTrip && cheapest.againstTown < 0) out.push({
    act: 'go_to', place: cheapest.building, title: `Shop at ${cheapest.name}`,
    detail: `It's ${-cheapest.againstTown}% cheaper than most, ${mins(cheapest.minutes)} from home. Go now, then home.`,
    effects: [{ label: 'Prices', value: `${-cheapest.againstTown}% lower`, good: true }, { label: 'Time', value: `About ${cheapest.minutes * 2 + 30} minutes`, good: false }],
    score: 1 + g('security', 2) + g('money', 1),
  });
  if (!m.atHome && m.role !== 'child') out.push({
    act: 'go_home', title: 'Head home', detail: m.onTrip ? 'Home once this trip is done.' : 'Home now.',
    effects: [{ label: 'Time at home', value: 'More', good: true }],
    score: 1 + g('people', 3) + g('time', 2),
  });
  if (m.next && !m.next.with && !/^going home/i.test(m.next.what)) out.push({
    act: 'skip_next', title: `Skip: ${lower(m.next.what)}`, detail: `Leave out the ${m.next.clock} trip today.`,
    effects: [{ label: 'Free time', value: 'More', good: true }, ...(m.next.purpose === 'Work' ? [{ label: 'Pay', value: `−${dollars(dayPay)} today`, good: false }] : [])],
    score: 0.5 + g('time', 2) + (m.next.purpose === 'Work' ? -3 : 0),
  });
  return out;
}

// --- The conversation -----------------------------------------------------------------------


function stamp(bond: Bond, from: Message['from'], text: string, clock: string, extra: Partial<Message> = {}): Message {
  const m: Message = { id: `m_${++bond.seq}`, from, text, at: new Date().toISOString(), clock, ...extra };
  bond.messages.push(m);
  if (bond.messages.length > KEPT) bond.messages.splice(0, bond.messages.length - KEPT);
  return m;
}

function card(bond: Bond, c: Omit<Card, 'id' | 'state' | 'reason'>): Card {
  const { act, place, title, detail, effects } = c;
  return { id: `c_${++bond.seq}`, act, ...(place !== undefined ? { place } : {}), title, detail, effects, state: 'open', reason: null };
}

/** Facts that don't change from one turn to the next: in the model's instructions, which its server reads once. */
const STEADY = new Set(['who', 'work', 'family', 'leaves', 'shops', 'jobs']);

/**
 * The model's instructions: who they are and the facts that hold all conversation long. The same from the first
 * word to the last (where they are with the voice, and what they want, come as facts in a turn when they change), so
 * its server never reads them twice.
 */
function system(m: Mind, bond: Bond, town: string, facts: Map<string, string>): string {
  const p = pronouns(m.gender);
  const lines = [
    `You are the inner mind of ${m.name}, a ${m.age}-year-old ${m.gender === 'nonbinary' ? 'non-binary person' : m.gender} (${p.subject}/${p.object}) who lives in ${town}.`,
    'A voice only you can hear talks inside your head. It says your town is a simulation and it can see everything in it: prices, jobs, who is where.',
    bond.character === 'wary' ? 'By nature you are wary and defensive.' : bond.character === 'curious' ? 'By nature you are curious but sceptical.' : 'By nature you are warm and easily delighted.',
    'You speak as yourself, in the first person, in one or two short sentences of plain, warm, everyday English. No lists, no emoji.',
    "You know ONLY the facts given. If asked something they don't cover, say you don't know. Never invent names, people, places, times, prices or amounts.",
    "Never say you are an AI, a model or an assistant: you are this person's own thoughts. Never repeat what the voice said back to it: answer it.",
    '',
    'FACTS:',
    ...[...facts].filter(([id]) => STEADY.has(id)).map(([id, t]) => `[${id}] ${t}`),
  ];
  if (!facts.has('family')) lines.push('[family] Nobody else lives with me.');
  return lines.join('\n');
}

/** Does `reply` mostly say `said` back? */
function echoes(reply: string, said: string): boolean {
  const words = (t: string) => t.toLowerCase().replace(/[^a-z0-9 ]/g, ' ').split(/\s+/).filter((w) => w.length > 2);
  const a = new Set(words(said));
  const b = words(reply);
  if (a.size < 3 || b.length === 0) return false;
  return b.filter((w) => a.has(w)).length / b.length > 0.7;
}

/** What the voice said, as the model's turn has it. */
const voice = (text: string) => `The voice says: "${text}"`;

/**
 * The conversation so far, as the model had it: each of its turns and its reply, word for word, so a new turn only
 * adds to what it last read (a hybrid model like Granite H can't take back part of what it's read). Four to seven
 * exchanges: the window moves on four at a time, not every turn, and a cold start (another conversation was read
 * since) stays short enough to read in a few seconds.
 */
function window(bond: Bond): Message[] {
  const pairs = bond.messages.filter((m) => m.from === 'them' && m.asked && m.raw);
  const start = pairs.length <= 8 ? 0 : Math.floor((pairs.length - 4) / 4) * 4;
  return pairs.slice(start);
}

function history(bond: Bond): Turn[] {
  return window(bond).flatMap((m) => [{ role: 'user' as const, content: m.asked! }, { role: 'assistant' as const, content: m.raw! }]);
}

/**
 * What the model will read before the next turn: its instructions and the conversation so far. Read ahead of time
 * (llm.warm), while the player reads and types, so a reply only costs the new turn: on this CPU the model reads about
 * a hundred tokens a second and writes thirty.
 */
export function prefix(m: Mind, bond: Bond, town: string): Turn[] {
  return [{ role: 'system', content: system(m, bond, town, factsOf(m, bond)) }, ...history(bond)];
}

/** Facts the reply plainly draws on: the ones whose names, figures or times it uses. */
function drawnOn(say: string, facts: Map<string, string>): string[] {
  const words = (t: string) => new Set(t.toLowerCase().match(/\$[\d,]+|\d{1,2}:\d\d|[a-z']{5,}/g) ?? []);
  const said = words(say);
  return [...facts]
    .map(([id, t]) => [id, [...words(t)].filter((w) => said.has(w)).length] as const)
    .filter(([id, n]) => id !== 'stage' && (n >= 2 || (n >= 1 && id !== 'who')))
    .sort((a, b) => b[1] - a[1])
    .map(([id]) => id);
}

/**
 * Their reply: the model's when there is one (to `said`, the player's own words, or nothing; `direction`, what the
 * moment calls for, goes in its instructions, never in its mouth), else `fallback`. `factHint`: the facts behind it;
 * `pin`: those and no others (a proof is its own fact). `acts`: the acts it may pick from (else none).
 */
async function speak(llm: Llm | null, m: Mind, bond: Bond, town: string, said: string | null, direction: string | null, fallback: string, factHint: string[], _acts?: unknown, pin = false): Promise<{ say: string; facts: Fact[]; act: string | null; place: string | null; model: boolean; asked?: string; raw?: string; sent?: Record<string, string> }> {
  const facts = factsOf(m, bond);
  const cite = (ids: string[]) => [...new Set(ids)].filter((id) => facts.has(id)).slice(0, 3).map((id) => ({ says: facts.get(id)!, how: 'sim' as const }));
  if (llm) {
    // Only the facts that changed since the turns it still has: it's read the rest.
    const known: Record<string, string> = {};
    for (const t of window(bond)) Object.assign(known, t.sent ?? {});
    const sent: Record<string, string> = {};
    for (const [id, t] of facts) if (!STEADY.has(id) && known[id] !== t) sent[id] = t;
    const turn = [said ? voice(said) : 'The voice is quiet.'];
    if (Object.keys(sent).length) turn.push('', 'NOW:', ...Object.entries(sent).map(([id, t]) => `[${id}] ${t}`));
    // What the moment calls for, as an aside: never an example line, which a small model says word for word, every time.
    if (direction) turn.push('', `(${direction})`);
    turn.push('', `${m.first}:`);
    const asked = turn.join('\n');
    const reply = await llm.reply([...prefix(m, bond, town), { role: 'user', content: asked }], { type: 'object', properties: { say: { type: 'string', maxLength: 240 } }, required: ['say'], additionalProperties: false });
    const out = reply?.data;
    const say = typeof out?.say === 'string' ? out.say.trim() : '';
    // Said back what they were told (a small model's habit): the plain line instead, and none of it kept to learn from.
    if (say && !(said && echoes(say, said))) {
      const used = drawnOn(say, facts);
      return { say: say.slice(0, 400), facts: cite(pin || !used.length ? factHint : used), act: null, place: null, model: true, asked, raw: reply!.raw, sent };
    }
  }
  return { say: fallback, facts: cite(factHint), act: null, place: null, model: false };
}

/** The first words, as the line opens. */
export async function opening(llm: Llm | null, m: Mind, bond: Bond, town: string): Promise<Message[]> {
  const out: Message[] = [];
  const p = pronouns(m.gender);
  out.push(stamp(bond, 'town', `You're in ${m.first}'s head. ${p.subject[0].toUpperCase()}${p.subject.slice(1)} ${p.subject === 'they' ? "don't" : "doesn't"} know ${p.possessive} town is a simulation. Tell ${p.object} something only the town could know.`, m.clock));
  const fallback = bond.character === 'wary' ? `Who's there? I'm ${lower(m.doing)}. Leave me alone.` : bond.character === 'curious' ? `Hello? Is someone there? I'm ${lower(m.doing)} and I can hear... you?` : `Oh! A voice? I'm ${lower(m.doing)}, and you're in my head!`;
  const r = await speak(llm, m, bond, town, null, 'You have just heard the voice for the first time. React to it, in a sentence or two, and say what you are doing right now.', fallback, ['now'], undefined, true);
  out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, choices: proofsOf(m).slice(0, 3).map(({ id, label }) => ({ id, label })) }));
  return out;
}

/** Something the player says or picks. */
export async function reply(llm: Llm | null, m: Mind, bond: Bond, town: string, input: { text?: string; choice?: string }): Promise<Message[]> {
  const out: Message[] = [];
  const proofs = proofsOf(m);
  const choice = input.choice ?? null;
  const label = choice ? (proofs.find((p) => p.id === choice)?.label ?? GOAL_CHOICES.find((g) => g.id === choice)?.label ?? ASK_CHOICES.find((a) => a.id === choice)?.label ?? null) : null;
  const text = (label ?? input.text ?? '').trim().slice(0, 500);
  if (!text) return out;
  out.push(stamp(bond, 'you', text, m.clock));

  if (bond.stage === 'told') {
    const proof = choice?.startsWith('proof:') ? proofs.find((p) => p.id === choice) : null;
    if (proof && !bond.proofs.used.includes(proof.id)) {
      bond.proofs.used.push(proof.id);
      bond.proofs.given++;
      bond.trust = Math.min(100, bond.trust + 5);
    }
    const left = proofs.filter((p) => !bond.proofs.used.includes(p.id)).slice(0, 3).map(({ id, label }) => ({ id, label }));
    if (bond.proofs.given >= bond.proofs.needed) {
      // Accepted: the deal.
      bond.stage = 'awake';
      const hint = m.moneyDays < 14 ? 'security' : m.workKind === 'none' ? 'money' : m.happiness.find((h) => h.key === 'time')?.score! < 45 ? 'time' : m.happiness.find((h) => h.key === 'people')?.score! < 50 ? 'people' : 'money';
      const fallback = `No one could know that. So it's true... none of this is real. All right. If you can see the whole town, help me. What I'd want most is ${GOAL_WORDS[hint as Goal]}. What should we aim for?`;
      const r = await speak(llm, m, bond, town, text, `That is true, and it convinces you. Accept, in your own words, that your town is a simulation. Then ask the voice to help you, and say what you would want most: ${GOAL_WORDS[hint as Goal]}.`, fallback, proof ? [proofFact(proof.id)] : [], undefined, true);
      out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, choices: GOAL_CHOICES }));
      return out;
    }
    const fallback = proof
      ? bond.character === 'wary' ? `How... how do you know that? That could be a lucky guess. Tell me something else.` : `That's... right. How could you possibly know that? Tell me more.`
      : `I don't understand. If you can really see my whole life, prove it.`;
    const r = await speak(llm, m, bond, town, text, proof ? 'What the voice just said is true, and nobody could know it. You are shaken but not yet convinced: ask for more proof.' : 'You are not convinced. Ask the voice to prove it knows your life.', fallback, proof ? [proofFact(proof.id)] : ['now'], undefined, !!proof);
    out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, choices: left }));
    return out;
  }

  // Awake.
  if (choice?.startsWith('goal:')) {
    bond.goal = choice.slice(5) as Goal;
    bond.trust = Math.min(100, bond.trust + 5);
    const r = await speak(llm, m, bond, town, text, 'Agree to this as what you will work on together, warmly, in a sentence or two, and ask where to start.', `Deal. ${GOAL_WORDS[bond.goal][0].toUpperCase()}${GOAL_WORDS[bond.goal].slice(1)}: that's what we'll work on. Where do we start?`, ['goal']);
    out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, choices: ASK_CHOICES }));
    return out;
  }
  if (choice === 'ask:plans') {
    const options = cardsFor(m, bond).sort((a, b) => b.score - a.score).slice(0, 2);
    if (!options.length) {
      out.push(stamp(bond, 'them', "Honestly, I can't think of anything I could do right now. Ask me again later.", m.clock, { choices: ASK_CHOICES }));
      return out;
    }
    const lead = bond.goal ? `Here's what I'd try, for ${GOAL_WORDS[bond.goal]}.` : "Here's what I'd try.";
    out.push(stamp(bond, 'them', options.length === 1 ? lead : `${lead} Pick one, or neither.`, m.clock, { facts: [] }));
    options.forEach((o, i) => out.push(stamp(bond, 'them', o.detail, m.clock, { card: card(bond, o), ...(i === options.length - 1 ? { choices: ASK_CHOICES } : {}) })));
    return out;
  }
  if (choice === 'ask:money') {
    const fallback = `We've ${dollars(m.money)} put by, about ${m.moneyDays} days of what comes in. ${m.work ? `I get ${dollars(m.work.pay)} a year${m.work.place === 'Home' ? ' working from home' : ` at ${m.work.place}`}.` : ''}`.trim();
    const r = await speak(llm, m, bond, town, text, 'Answer from your money and work facts.', fallback, ['money', 'work'], undefined, true);
    out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, choices: ASK_CHOICES }));
    return out;
  }
  if (choice === 'ask:day') {
    const fallback = `It's ${m.clock}; I'm ${lower(m.doing)}.${m.next ? ` Next, at ${m.next.clock}: ${lower(m.next.what)}.` : ' Nothing else planned today.'}`;
    const r = await speak(llm, m, bond, town, text, 'Answer from what you are doing now, what is next and what you have done today.', fallback, ['now', 'next', 'today'], undefined, true);
    out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, choices: ASK_CHOICES }));
    return out;
  }

  // Their own words. What they plainly ask for is the sim's reading (a small model picks acts badly: docs/extraction.md
  // §3); the model only words the answer.
  const want = wantedAct(text, m);
  const asked = want ? guessAct(text, cardsFor(m, bond), m) : null;
  if (want && !asked) {
    // What they asked for isn't possible now: said why, from the sim.
    const why = cantBecause(want, m, bond);
    const r = await speak(llm, m, bond, town, text, `You'd go along with it, but you can't: ${why} Say so in a sentence, in your own words.`, why, ACT_FACTS[want], undefined, true);
    out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, choices: ASK_CHOICES }));
    return out;
  }
  // Persuaded, never ordered: the sim rolls whether they're willing before a word is said (how much they trust you,
  // and who they are). Unwilling, there's no card to approve.
  const proposal = asked && willing(bond) ? asked : null;
  if (asked && !proposal) {
    bond.trust = Math.min(100, bond.trust + 1);
    const r = await speak(llm, m, bond, town, text, `The voice wants you to: ${asked.title}. You don't trust it enough yet to do that. Say no, kindly, in a sentence, and why.`, `${asked.title}? I'm not sure about that yet. Give me time to trust you.`, ['feel']);
    out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, choices: ASK_CHOICES }));
    return out;
  }
  const r = proposal
    ? await speak(llm, m, bond, town, text, `You'll consider this (it's shown to the voice as a card, with what it would mean): ${proposal.title}. Say in a sentence that you're open to it, in your own words.`, `${proposal.title}? All right, I could do that.`, ACT_FACTS[proposal.act], undefined, true)
    : await speak(llm, m, bond, town, text, null, plainAnswer(text, m), plainFacts(text));
  out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, ...(proposal ? {} : { choices: ASK_CHOICES }) }));
  if (proposal) out.push(stamp(bond, 'them', proposal.detail, m.clock, { card: card(bond, proposal), choices: ASK_CHOICES }));
  return out;
}

function proofFact(id: string): string {
  return { 'proof:leave': 'leaves', 'proof:money': 'money', 'proof:next': 'next', 'proof:family': 'family', 'proof:pay': 'work', 'proof:now': 'now' }[id] ?? 'who';
}

/** The act the player's words plainly ask for, possible or not. */
function wantedAct(text: string, m: Mind): Act | null {
  const t = text.toLowerCase();
  if (namedShop(t, m) && /\b(go|head|pop|shop|visit|walk|get|buy)\b/.test(t)) return 'go_to';
  return /\braise\b|more money from (work|your boss)/.test(t) ? 'ask_raise'
    : /(new|another|better|different|change|switch)\b.*\bjob|\bapply\b|\bhiring\b/.test(t) ? 'change_job'
      : /(more|extra|longer) hours|overtime|work more\b/.test(t) ? 'extra_hours'
        : /(usual|normal|fewer|less|shorter) hours|work less\b/.test(t) ? 'normal_hours'
          : /\bsave\b|spend less|cut back|tighten/.test(t) ? 'save_more'
            : /spend (more|normally|as usual)|stop saving/.test(t) ? 'spend_normally'
              : /\b(go|head) home\b/.test(t) ? 'go_home'
                : /\bskip\b|cancel (your|the) next/.test(t) ? 'skip_next'
                  : /\b(shop|groceries|cheap(er|est)?)\b/.test(t) ? 'go_to' : null;
}

const namedShop = (t: string, m: Mind) => m.shops.find((s) => t.includes(s.name.toLowerCase()) || (s.name.split(' ')[0].length > 3 && t.includes(s.name.split(' ')[0].toLowerCase())));

/** An act the player's words plainly ask for, if it's possible now (a shop they name: going there). */
function guessAct(text: string, possible: ReturnType<typeof cardsFor>, m: Mind): ReturnType<typeof cardsFor>[number] | null {
  const t = text.toLowerCase();
  const named = namedShop(t, m);
  if (named && /\b(go|head|pop|shop|visit|walk|get|buy)\b/.test(t) && !m.onTrip)
    return { act: 'go_to', place: named.building, title: `Go to ${named.name}`, detail: `${mins(named.minutes)} from home. Go now, then home.`, effects: [{ label: 'Time', value: `About ${named.minutes * 2 + 30} minutes`, good: false }], score: 0 };
  const want = wantedAct(text, m);
  return want ? possible.find((c) => c.act === want) ?? null : null;
}

/** Why an act they asked for can't be done now, in their words. */
function cantBecause(act: Act, m: Mind, bond: Bond): string {
  const working = m.workKind === 'working' || m.workKind === 'home';
  switch (act) {
    case 'change_job': return m.role !== 'adult' ? "I'm retired: I'm not looking for work." : 'Nobody in town who is hiring pays more than I get now. I checked.';
    case 'ask_raise': return m.workKind === 'working' ? "I can't ask again just now." : "I haven't got a boss to ask.";
    case 'extra_hours': return working ? "I'm already working longer hours." : "I haven't got a job to do more hours at.";
    case 'normal_hours': return "I'm only working my usual hours.";
    case 'save_more': return bond.standing.spend < 1 ? "We're already saving as hard as we can." : "We've got plenty put by already.";
    case 'spend_normally': return "We're spending as usual.";
    case 'go_home': return m.atHome ? "I'm already home." : "I can't just now.";
    case 'skip_next': return m.next ? "Someone's counting on me for that one." : "There's nothing else planned today.";
    case 'go_to': return m.onTrip ? "I'm on my way somewhere. Ask me again when I get there." : "None of the shops near me are any cheaper.";
  }
}

function plainFacts(text: string): string[] {
  const t = text.toLowerCase();
  if (/money|save|savings|afford|bank|pay|earn|wage/.test(t)) return ['money', 'work'];
  if (/job|work/.test(t)) return ['work', 'jobs'];
  if (/where|doing|now/.test(t)) return ['now'];
  if (/next|later|plan|today|tomorrow/.test(t)) return ['next', 'today'];
  if (/family|kids|children|partner|wife|husband/.test(t)) return ['family'];
  if (/shop|price|cheap/.test(t)) return ['shops'];
  if (/happy|feel|mood/.test(t)) return ['feel'];
  return ['who', 'now'];
}

function plainAnswer(text: string, m: Mind): string {
  const facts = factsOf(m, null);
  const ids = plainFacts(text);
  const said = ids.map((id) => facts.get(id)).filter(Boolean);
  return said.length ? said.join(' ') : "I'm not sure. Ask me about my day, my money, or what we could do.";
}

/** The facts behind each act. */
const ACT_FACTS: Record<Act, string[]> = {
  go_home: ['now', 'next'], go_to: ['shops', 'now'], skip_next: ['next'], extra_hours: ['work', 'money'], normal_hours: ['work', 'feel'],
  change_job: ['work', 'jobs'], ask_raise: ['work', 'money'], save_more: ['money'], spend_normally: ['money', 'feel'],
};

/** Will they go along with what the player asks? More likely the more they trust them; who they are counts too. */
function willing(bond: Bond): boolean {
  return Math.random() < Math.min(0.95, 0.5 + bond.trust / 150 + (bond.character === 'delighted' ? 0.1 : bond.character === 'wary' ? -0.1 : 0));
}

/** The player's answer to a card: the reply, and (approved) what the sim's asked to do. */
export function cardAnswered(bond: Bond, id: string, approve: boolean): { card: Card; ask: { act: Act; place?: number } | null; willing: boolean } | null {
  const msg = bond.messages.find((x) => x.card?.id === id);
  if (!msg?.card || msg.card.state !== 'open') return null;
  if (!approve) {
    msg.card.state = 'declined';
    return { card: msg.card, ask: null, willing: true };
  }
  return { card: msg.card, ask: { act: msg.card.act, ...(msg.card.place !== undefined ? { place: msg.card.place } : {}) }, willing: true };
}

/** After the sim's answer to an approved card. */
export async function cardDone(llm: Llm | null, m: Mind, bond: Bond, town: string, c: Card, result: { ok: boolean; what?: string; reason?: string; town?: string | null } | null, willing: boolean): Promise<Message[]> {
  const out: Message[] = [];
  if (!willing) {
    c.state = 'refused';
    c.reason = `${m.first} isn't sure about this yet. Build some trust first.`;
    bond.trust = Math.min(100, bond.trust + 2);
    const r = await speak(llm, m, bond, town, null, `The voice wants you to: ${c.title}. You don't trust it enough yet to do that. Say no, kindly, in a sentence, and why.`, `I'm not sure about that yet. Let me think about it.`, ['feel']);
    out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, facts: r.facts, choices: ASK_CHOICES }));
    return out;
  }
  if (!result || !result.ok) {
    c.state = 'refused';
    c.reason = result?.reason ?? "The town couldn't do that right now.";
    bond.trust = Math.max(0, bond.trust - 2);
    const r = await speak(llm, m, bond, town, null, `You tried to: ${c.title}. It didn't work: ${c.reason} Say so, in a sentence, in your own words.`, `That didn't work out: ${lower(c.reason)}`, []);
    out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, choices: ASK_CHOICES }));
    return out;
  }
  c.state = 'done';
  bond.trust = Math.min(100, bond.trust + 6);
  bond.lastApproved = Date.now();
  const s = bond.standing;
  if (c.act === 'extra_hours') s.hours = 1.25;
  if (c.act === 'normal_hours') s.hours = 1;
  if (c.act === 'ask_raise') s.raise = Math.round(s.raise * 1.05 * 10000) / 10000;
  if (c.act === 'change_job' && c.place !== undefined) s.job = c.place;
  if (c.act === 'save_more') s.spend = 0.8;
  if (c.act === 'spend_normally') s.spend = 1;
  if (result.town) out.push(stamp(bond, 'town', result.town, m.clock));
  const r = await speak(llm, m, bond, town, null, `You just did it: ${c.title}. ${result.what ?? ''} React to it in a sentence, in your own words.`, result.what ?? 'Done.', []);
  out.push(stamp(bond, 'them', r.say, m.clock, { asked: r.asked, raw: r.raw, sent: r.sent, choices: ASK_CHOICES }));
  return out;
}
