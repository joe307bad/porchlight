// Possession (docs/possession.md): a player possesses a townsperson, up to three at
// once, and plays them through a narrator. What the player types is read as a
// command the sim can carry out (keywords first, then the model, from a fixed list),
// and the sim does it at once: no asking, no refusing, only what the town can't do
// (it's late, someone's counting on them). The model narrates, in the second person,
// from the sim's facts and the sim's answer; it never says anything happened that
// the sim didn't do. Without a model, plain lines say the same.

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
  /** Everywhere in town with a name: its businesses, civic ones too. */
  places?: { building: number; name: string; kind: string; minutes: number }[];
}

/** Someone playing the game in their town right now (the game's rooms), where they are. */
export interface Player {
  name: string;
  x: number;
  y: number;
}

// --- What's kept (partners.data) ----------------------------------------------------------------

export type Act = 'go_home' | 'go_to' | 'go_work' | 'go_near' | 'walk' | 'visit' | 'skip_next' | 'extra_hours' | 'normal_hours' | 'change_job' | 'ask_raise' | 'save_more' | 'spend_normally';
export const ACTS: Act[] = ['go_home', 'go_to', 'go_work', 'go_near', 'walk', 'visit', 'skip_next', 'extra_hours', 'normal_hours', 'change_job', 'ask_raise', 'save_more', 'spend_normally'];

export interface Fact {
  says: string;
  how: 'sim' | 'self';
}

/** A command the player gave, and what the sim did with it. */
export interface Did {
  act: Act;
  place?: number;
  label: string;
  ok: boolean;
  /** What happened, or why it couldn't, in the sim's words. */
  what: string;
}

export interface Choice {
  id: string;
  label: string;
}

export interface Message {
  id: string;
  from: 'you' | 'narrator';
  text: string;
  at: string;
  clock: string;
  facts?: Fact[];
  did?: Did;
  choices?: Choice[];
  /** The model's turn that led to this, and its reply as written: given back word for word in later turns. Never sent to the app. */
  asked?: string;
  raw?: string;
  /** The facts that turn told the model (what had changed since the turns before it). Never sent to the app. */
  sent?: Record<string, string>;
}

/** A message as the app has it. */
export const shown = ({ asked: _a, raw: _r, sent: _s, ...m }: Message): Message => m;

export interface Bond {
  stage: 'possessed';
  /** What's changed in the sim for them, restored if it starts again (Minds.cs `restore`). */
  standing: { hours: number; raise: number; job: number; spend: number };
  messages: Message[];
  seq: number;
  /** A player they're following (kept up with as they move), and since when (ms). */
  follow?: { player: string; since: number };
  /** Their happiness as last seen, for others' list of who's possessed. */
  lastHappiness?: number;
  lastMoneyDays?: number;
}

/** Messages kept per person: the oldest go. */
const KEPT = 300;

export function newBond(): Bond {
  return { stage: 'possessed', standing: { hours: 1, raise: 1, job: -1, spend: 1 }, messages: [], seq: 0 };
}

/** A bond as stored, whatever version wrote it: extraction's partners (proofs, trust, cards) are possessed now. */
export function bondOf(data: Record<string, unknown>): Bond {
  const d = data as Partial<Omit<Bond, 'stage'>> & { stage?: string };
  if (d.stage === 'possessed') return d as Bond;
  return {
    stage: 'possessed',
    standing: d.standing ?? { hours: 1, raise: 1, job: -1, spend: 1 },
    // Their old words stay to read; none of them go back to the model, which reads a narrator now.
    messages: ((d.messages ?? []) as unknown as (Omit<Message, 'from'> & { from: string; card?: unknown })[])
      .filter((m) => m.from === 'you' || m.from === 'them')
      .map(({ asked: _a, raw: _r, sent: _s, card: _c, choices: _ch, ...m }) => ({ ...m, from: m.from === 'you' ? 'you' : 'narrator' }) as Message),
    seq: d.seq ?? 0,
    lastHappiness: d.lastHappiness,
    lastMoneyDays: d.lastMoneyDays,
  };
}

export function pronouns(g: Mind['gender']): { subject: string; object: string; possessive: string } {
  return g === 'woman' ? { subject: 'she', object: 'her', possessive: 'her' } : g === 'man' ? { subject: 'he', object: 'him', possessive: 'his' } : { subject: 'they', object: 'them', possessive: 'their' };
}

const dollars = (n: number) => `$${Math.round(n).toLocaleString('en-US')}`;
const lower = (s: string) => (s ? s[0].toLowerCase() + s.slice(1) : s);
/** "1 minute", "4 minutes". */
const mins = (n: number) => `${n} minute${n === 1 ? '' : 's'}`;

// --- Happiness ------------------------------------------------------------------------------

/** One score from the sim's parts (mood counts a little less: it's the day's weather). */
export function happiness(parts: HappinessPart[]): { score: number; band: string; parts: HappinessPart[] } {
  let total = 0;
  let weights = 0;
  for (const p of parts) {
    const w = p.key === 'mood' ? 0.75 : 1;
    total += p.score * w;
    weights += w;
  }
  const score = weights ? Math.round(total / weights) : 50;
  return { score, band: band(score), parts };
}

export const band = (score: number) => (score >= 75 ? 'Thriving' : score >= 60 ? 'Content' : score >= 40 ? 'Getting by' : 'Struggling');
export const moneyBand = (days: number) => (days >= 60 ? 'Comfortable' : days >= 14 ? 'Getting by' : 'Short');

// --- Facts ----------------------------------------------------------------------------------

/** A day's entries that have happened, or are happening (Focus.cs Day: start, done, failed, met, now, next, later). */
export const DONE = new Set(['done', 'failed', 'met', 'now']);

/** The sim's place words as the player would have them: their own house is home, anyone else's a neighbour's. */
export function placeWords(m: Pick<Mind, 'homeBuilding'>, text: string): string {
  return text
    .replace(new RegExp(`(going home|home|at home): (building ${m.homeBuilding}\\b|home\\b)`, 'gi'), '$1')
    .replace(new RegExp(`building ${m.homeBuilding}\\b`, 'g'), 'home')
    .replace(/building \d+/g, "a neighbour's house");
}

/** Everything about them, to the player who is them now: each with an id, for "Why?". */
export function factsOf(m: Mind, players: Player[] = []): Map<string, string> {
  const f = new Map<string, string>();
  f.set('who', `You're ${m.name}, ${m.age}. You ${lower(m.household).replace(/^lives/, 'live')}.`);
  if (m.work) f.set('work', m.work.place === 'Home' ? `You work from home, for ${dollars(m.work.pay)} a year.` : `You work at ${m.work.place} (${lower(m.work.kind)}), for ${dollars(m.work.pay)} a year.`);
  else f.set('work', m.workKind === 'retired' ? "You're retired." : m.workKind === 'student' ? 'You go to school.' : "You haven't got a job.");
  if (m.leaves) f.set('leaves', `On working days you set off at ${m.leaves}.`);
  if (m.family?.length) f.set('family', `At home: ${m.family.map((p) => `${p.name} (${p.age})`).join(', ')}.`);
  const cheap = [...m.shops].sort((a, b) => a.againstTown - b.againstTown);
  if (cheap.length) f.set('shops', `Shops near home: ${cheap.slice(0, 3).map((s) => `${s.name} (${mins(s.minutes)}, ${s.againstTown === 0 ? 'usual prices' : s.againstTown < 0 ? `${-s.againstTown}% cheaper than most` : `${s.againstTown}% dearer than most`})`).join('; ')}.`);
  if (m.openings.length) f.set('jobs', `Jobs going that pay more: ${m.openings.map((o) => `${o.name} (${lower(o.kind)}, ${dollars(o.pay)} a year)`).join('; ')}.`);
  // What changes from turn to turn, last: the model's server reuses what it's read before it.
  f.set('money', `Your household has ${dollars(m.money)} put by: ${m.moneyDays >= 9999 ? 'nothing much coming in' : `about ${m.moneyDays} days of what comes in`}.`);
  const done = m.today.filter((e) => DONE.has(e.status) && !e.tomorrow).slice(-3);
  if (done.length) f.set('today', `Today so far: ${done.map((e) => `${e.time} ${lower(e.what)}`).join('; ')}.`);
  if (m.next) f.set('next', `Next, at ${m.next.clock}: ${lower(m.next.what)}.`);
  const parts = [...m.happiness].sort((a, b) => a.score - b.score);
  if (parts.length) f.set('feel', `What weighs on you most: ${lower(parts[0].label)} (${lower(parts[0].note)}). What's best: ${lower(parts[parts.length - 1].label)}.`);
  f.set('players', players.length ? `Other players in town right now: ${players.slice(0, 4).map((p) => `${p.name} (${Math.max(1, Math.round(Math.hypot(p.x - m.at[0], p.y - m.at[1]) / 8))} min away)`).join(', ')}.` : 'No other players are in town right now.');
  f.set('now', `It's ${m.clock}. You're ${lower(m.doing)}.`);
  for (const [k, v] of f) f.set(k, placeWords(m, v));
  return f;
}

// --- Commands -------------------------------------------------------------------------------

export interface Command {
  act: Act;
  place?: number;
  label: string;
  /** How much it would help, by what weighs on them most: the best few are suggested. */
  score: number;
}

const choiceId = (c: { act: Act; place?: number }) => `do:${c.act}${c.place !== undefined ? `:${c.place}` : ''}`;

/** The shop a plain "go shopping" means: the cheapest near home with stock, else the nearest. */
function shopFor(m: Mind): Mind['shops'][number] | undefined {
  const stocked = m.shops.filter((s) => s.stock);
  return [...stocked].sort((a, b) => a.againstTown - b.againstTown || a.minutes - b.minutes)[0] ?? [...m.shops].sort((a, b) => a.minutes - b.minutes)[0];
}

/** What they could do now, each scored by what weighs on them most. */
export function commandsFor(m: Mind, bond: Bond, players: Player[] = []): Command[] {
  const worst = [...m.happiness].sort((a, b) => a.score - b.score)[0]?.key;
  const w = (k: HappinessPart['key'], n: number) => (worst === k ? n : 0);
  const out: Command[] = [];
  const working = m.workKind === 'working' || m.workKind === 'home';
  const free = !m.onTrip;
  if (!m.atHome) out.push({ act: 'go_home', label: 'Go home', score: 1 + w('time', 2) + w('people', 2) });
  if (players.length && free) out.push({ act: 'go_near', label: `Find ${players[0].name}`, score: 3 });
  const shop = shopFor(m);
  if (shop && free) out.push({ act: 'go_to', place: shop.building, label: `Go to ${shop.name}`, score: 1 + (shop.againstTown < 0 ? 1 : 0) + w('money', 1) });
  if (free) out.push({ act: 'walk', label: 'Go for a walk', score: 1.5 + w('mood', 3) + w('time', 1) });
  if (free) out.push({ act: 'visit', label: 'Visit the neighbours', score: 1 + w('people', 4) + w('mood', 1) });
  if (m.next && !m.next.with && !/^going home/i.test(m.next.what)) out.push({ act: 'skip_next', label: `Skip ${lower(m.next.what.replace(/:.*/, ''))} at ${m.next.clock}`, score: 0.5 + w('time', 2) - (m.next.purpose === 'Work' ? 2 : 0) });
  if (working && bond.standing.hours === 1) out.push({ act: 'extra_hours', label: 'Work longer hours', score: 1 + w('money', 3) + w('security', 2) - w('time', 3) });
  if (working && bond.standing.hours > 1) out.push({ act: 'normal_hours', label: 'Back to usual hours', score: 1 + w('time', 4) + w('people', 3) });
  if (m.workKind === 'working') out.push({ act: 'ask_raise', label: 'Ask for a raise', score: 1.5 + w('money', 3) + w('security', 1) });
  if ((m.workKind === 'working' || m.workKind === 'none') && m.openings.length) {
    const o = m.openings[0];
    out.push({ act: 'change_job', place: o.building, label: `Apply at ${o.name}`, score: 2 + w('money', 4) + w('work', 4) + w('security', 2) });
  }
  if (bond.standing.spend === 1) out.push({ act: 'save_more', label: 'Spend less, save more', score: 0.5 + w('security', 4) + (m.moneyDays < 14 ? 2 : 0) });
  else out.push({ act: 'spend_normally', label: 'Spend as usual again', score: 0.5 + w('mood', 2) + (m.moneyDays > 90 ? 2 : 0) });
  return out;
}

/** What's suggested: the best few things to do now, and a look around. */
const GOING = new Set<Act>(['go_home', 'go_to', 'go_work', 'go_near', 'walk', 'visit']);

export function choicesFor(m: Mind, bond: Bond, players: Player[] = []): Choice[] {
  const all = commandsFor(m, bond, players).sort((a, b) => b.score - a.score);
  // Somewhere to go, twice, and one other thing: the game's about getting about, and about money.
  const best = [...all.filter((c) => GOING.has(c.act)).slice(0, 2), ...all.filter((c) => !GOING.has(c.act)).slice(0, 1)];
  return [...best.map((c) => ({ id: choiceId(c), label: c.label })), { id: 'look', label: 'Look around' }];
}

/** A command as read: what to do, and where (a building, someone's work or home, a player), and how. */
export interface Order {
  act: Act;
  place?: number;
  /** By car. */
  drive?: boolean;
  /** Someone in town by name, and which of their places: their work or their home. */
  person?: { name: string; where: 'work' | 'home' };
  /** A player by name (else the nearest), to go to; `follow`, and keep going to them as they move. */
  player?: string;
  follow?: boolean;
}

/** A command plainly typed, by its words (the model reads the rest). */
export function commandIn(text: string, m: Mind, players: Player[] = []): Order | null {
  const base = commandWords(text, m, players);
  if (!base) return null;
  const t = text.toLowerCase();
  if (/\b(drive|car|by car)\b/.test(t)) base.drive = true;
  return base;
}

function commandWords(text: string, m: Mind, players: Player[]): Order | null {
  const t = text.toLowerCase();
  // A player by name: following, or going to.
  const player = players.find((p) => new RegExp(`\\b${p.name.split(' ')[0].toLowerCase().replace(/[^a-z0-9]/g, '')}\\b`).test(t));
  if (/\b(follow|tail|shadow|stay with|keep up with|go after)\b/.test(t) && (player || /\b(players?|them|him|her)\b/.test(t))) return { act: 'go_near', player: player?.name, follow: true };
  if (player && /\b(go|find|meet|join|visit|see|head|drive|walk)\b/.test(t)) return { act: 'go_near', player: player.name };
  // Someone's work or home, by their name ("drive to Bransel's work").
  const whose = /\b([a-z][a-z'-]+)(?:'s|s') (work|job|office|shop|workplace|house|home|place)\b/.exec(t);
  if (whose && !['your', 'my', 'our', 'their', 'his', 'her'].includes(whose[1])) return { act: 'go_to', person: { name: whose[1], where: /house|home|place/.test(whose[2]) ? 'home' : 'work' } };
  const word = (n: string) => n.split(/[\s&']/)[0].toLowerCase();
  const generic = new Set(['the', 'town', 'city', 'north', 'south', 'east', 'west', 'little', 'main', 'county']);
  const named = [...m.shops, ...(m.places ?? [])].find((s) => t.includes(s.name.toLowerCase()) || (word(s.name).length > 3 && !generic.has(word(s.name)) && new RegExp(`\\b${word(s.name).replace(/[^a-z]/g, '')}`).test(t)));
  if (/\b(go|head|get|walk|run|come|back) (back )?home\b|\bhome now\b|\bgo back\b/.test(t)) return { act: 'go_home' };
  if (/\b(players?|gamers?)\b|\bfind (some ?one|somebody|people|others)\b|\bwho else\b.*\b(here|playing)\b/.test(t) && !/\?$/.test(t.trim())) return { act: 'go_near' };
  if (/\b(go|head|get|walk|drive) (in )?to (your |my )?work\b|\bgo (in to )?work\b|\bclock in\b|\bto the office\b/.test(t)) return { act: 'go_work' };
  if (named && !/\bjob\b|\bapply\b/.test(t)) return { act: 'go_to', place: named.building };
  if (/\braise\b|more money from (work|your boss)|ask (your |the )?boss/.test(t)) return { act: 'ask_raise' };
  if (/(new|another|better|different|change|switch|find|get)\b.*\bjob\b|\bapply\b|\bhiring\b|\bquit\b/.test(t)) return { act: 'change_job', place: m.openings[0]?.building };
  if (/(more|extra|longer) hours|overtime|work (more|longer|harder)\b/.test(t)) return { act: 'extra_hours' };
  if (/(usual|normal|fewer|less|shorter) hours|work less\b/.test(t)) return { act: 'normal_hours' };
  if (/spend (more|normally|as usual)|stop saving|treat (yourself|myself)/.test(t)) return { act: 'spend_normally' };
  if (/\bsave\b|spend less|cut back|tighten|budget/.test(t)) return { act: 'save_more' };
  if (/\bskip\b|cancel (your|the|my) next|don'?t go/.test(t)) return { act: 'skip_next' };
  if (/\b(store|stores|shop|shops|shopping|groceries|grocer|grocery|market|supermarket|buy|errands?)\b/.test(t)) return { act: 'go_to', place: shopFor(m)?.building };
  if (/\b(walk|stroll|outside|outdoors|fresh air|go out|get out|wander)\b/.test(t)) return { act: 'walk' };
  if (/\b(visit|neighbou?rs?|friends?|call on|pop round|go round)\b/.test(t)) return { act: 'visit' };
  return null;
}

/** The model's reading of a command, from what they said (its own slot: its instructions are read once, ever). */
const READER = [
  'You turn what a player types into one command for the person they control in a small town. Answer with one of:',
  'go_home: go home. go_to: go to a shop or store. go_work: go to work. go_near: go and find other players. walk: go for a walk, go outside. visit: visit neighbours or friends.',
  'skip_next: skip the next thing planned. extra_hours: work longer. normal_hours: work usual hours.',
  'change_job: find or apply for a better job. ask_raise: ask for a raise. save_more: spend less, save. spend_normally: spend as usual.',
  'none: a question, a remark, or anything that is not one of these.',
  'Examples: "drive to the store" go_to. "head to the shops" go_to. "get some air" walk. "go meet the others" go_near. "off to the office" go_work. "where am I?" none. "go see Sam" visit. "earn more" ask_raise. "dance" none. "how much money do I have" none. "take the day off work" skip_next.',
].join('\n');

/** What the command reader reads before what was typed. */
export const readerPrefix = (): Turn[] => [{ role: 'system', content: READER }];

async function readCommand(llm: Llm, text: string, m: Mind): Promise<Order | null> {
  const r = await llm.reply([...readerPrefix(), { role: 'user', content: text }], { type: 'object', properties: { command: { type: 'string', enum: ['none', ...ACTS] } }, required: ['command'], additionalProperties: false }, 24, 1);
  const act = r?.data.command;
  if (typeof act !== 'string' || act === 'none' || !ACTS.includes(act as Act)) return null;
  const drive = /\b(drive|car)\b/i.test(text) ? { drive: true } : {};
  if (act === 'go_to') return { act, place: shopFor(m)?.building, ...drive };
  if (act === 'change_job') return { act, place: m.openings[0]?.building };
  return { act: act as Act, ...drive };
}

/** A command's name, for its line in the chat. */
function labelOf(c: { act: Act; place?: number }, m: Mind, players: Player[] = []): string {
  const shop = [...m.shops, ...(m.places ?? [])].find((s) => s.building === c.place)?.name;
  const job = m.openings.find((o) => o.building === c.place)?.name;
  return ({
    go_home: 'Go home', go_to: shop ? `Go to ${shop}` : 'Go shopping', go_work: 'Go to work', go_near: players[0] ? `Find ${players[0].name}` : 'Find the other players', walk: 'Go for a walk', visit: 'Visit the neighbours', skip_next: 'Skip what’s next',
    extra_hours: 'Work longer hours', normal_hours: 'Back to usual hours', change_job: job ? `Apply at ${job}` : 'Look for a better job', ask_raise: 'Ask for a raise',
    save_more: 'Spend less, save more', spend_normally: 'Spend as usual',
  } satisfies Record<Act, string>)[c.act];
}

/** Why a command can't be carried out before the sim's even asked (nothing to apply for, nothing to shop at). */
function cantYet(c: Order, m: Mind, players: Player[], town: string): string | null {
  if (c.player && !players.some((p) => p.name === c.player)) return `${c.player} isn't playing in ${town} right now.`;
  if (c.act === 'go_near' && !players.length) return `Nobody else is playing in ${town} right now.`;
  if (c.act === 'change_job' && c.place === undefined) return m.workKind === 'retired' ? "You're retired: there's no job to look for." : 'Nobody in town who is hiring pays more than you get now.';
  if (c.act === 'go_to' && c.place === undefined) return 'There are no shops near enough to go to.';
  return null;
}

// --- The narrator ---------------------------------------------------------------------------

/** Facts that hold all conversation long: in the narrator's instructions, which its server reads once. */
const STEADY = new Set(['who', 'family', 'leaves']);

function stamp(bond: Bond, from: Message['from'], text: string, clock: string, extra: Partial<Message> = {}): Message {
  const m: Message = { id: `m_${++bond.seq}`, from, text, at: new Date().toISOString(), clock, ...extra };
  bond.messages.push(m);
  if (bond.messages.length > KEPT) bond.messages.splice(0, bond.messages.length - KEPT);
  return m;
}

/** The narrator's instructions: the same all conversation long, so its server never reads them twice. */
function system(m: Mind, town: string, facts: Map<string, string>): string {
  const p = pronouns(m.gender);
  return [
    `You are the narrator of a life in ${town}, a small town that is a simulation. The player has possessed ${m.name}, a ${m.age}-year-old ${m.gender === 'nonbinary' ? 'non-binary person' : m.gender} (${p.subject}/${p.object}): for now the player IS ${m.first}.`,
    `Always speak to the player as "you" (never "${m.first}", never "I"), in the present tense, in one or two short sentences of plain, vivid, everyday English. No lists, no emoji. For example: "You pull on your coat and step out into the evening." or "You've $4,200 put by: about a month's pay."`,
    "Use ONLY the facts given. Never invent names, people, places, times, prices or amounts. If the facts don't say, say you can't tell.",
    'Never say something happened unless TOWN DID says it did. If TOWN COULDN\'T, say plainly why not.',
    '',
    'FACTS:',
    ...[...facts].filter(([id]) => STEADY.has(id)).map(([id, t]) => `[${id}] ${t}`),
    ...(facts.has('family') ? [] : ['[family] Nobody else lives with you.']),
  ].join('\n');
}

/** Does `reply` mostly say `said` back? */
function echoes(reply: string, said: string): boolean {
  const words = (t: string) => t.toLowerCase().replace(/[^a-z0-9 ]/g, ' ').split(/\s+/).filter((w) => w.length > 2);
  const a = new Set(words(said));
  const b = words(reply);
  if (a.size < 3 || b.length === 0) return false;
  return b.filter((w) => a.has(w)).length / b.length > 0.7;
}

/**
 * The conversation so far, as the model had it: each of its turns and its reply word for word, so a new turn only
 * adds to what it last read (a hybrid model like Granite H can't take back part of what it's read). Up to eight
 * exchanges; past that the window moves on four at a time, and is read again ahead of the next turn (llm.warm).
 */
function window(bond: Bond): Message[] {
  const pairs = bond.messages.filter((m) => m.from === 'narrator' && m.asked && m.raw);
  const start = pairs.length <= 8 ? 0 : Math.floor((pairs.length - 4) / 4) * 4;
  return pairs.slice(start);
}

/** What the model reads before the next turn: read ahead of time, while the player reads and types. */
export function prefix(m: Mind, bond: Bond, town: string): Turn[] {
  return [{ role: 'system', content: system(m, town, factsOf(m)) }, ...window(bond).flatMap((x) => [{ role: 'user' as const, content: x.asked! }, { role: 'assistant' as const, content: x.raw! }])];
}

/** Facts the line plainly draws on: the ones whose names, figures or times it uses. */
function drawnOn(say: string, facts: Map<string, string>): string[] {
  const words = (t: string) => new Set(t.toLowerCase().match(/\$[\d,]+|\d{1,2}:\d\d|[a-z']{5,}/g) ?? []);
  const said = words(say);
  return [...facts]
    .map(([id, t]) => [id, [...words(t)].filter((w) => said.has(w)).length] as const)
    .filter(([id, n]) => n >= 2 || (n >= 1 && id !== 'who'))
    .sort((a, b) => b[1] - a[1])
    .map(([id]) => id);
}

/** The narrator's line: the model's when there is one, else `fallback`. `pin`: cite `hint`'s facts, whatever the model drew on. */
async function narrate(llm: Llm | null, m: Mind, bond: Bond, town: string, said: string | null, town_: string | null, direction: string, fallback: string, hint: string[], pin = false, players: Player[] = []): Promise<Partial<Message> & { text: string }> {
  const facts = factsOf(m, players);
  const cite = (ids: string[]) => [...new Set(ids)].filter((id) => facts.has(id)).slice(0, 3).map((id) => ({ says: facts.get(id)!, how: 'sim' as const }));
  if (llm) {
    const known: Record<string, string> = {};
    for (const t of window(bond)) Object.assign(known, t.sent ?? {});
    const sent: Record<string, string> = {};
    for (const [id, t] of facts) if (!STEADY.has(id) && known[id] !== t) sent[id] = t;
    const turn = [said ? `PLAYER: "${said}"` : 'PLAYER: (nothing yet)'];
    if (Object.keys(sent).length) turn.push('', 'NOW:', ...Object.entries(sent).map(([id, t]) => `[${id}] ${t}`));
    if (town_) turn.push('', town_);
    turn.push('', `(${direction})`, '', 'Narrator:');
    const asked = turn.join('\n');
    const reply = await llm.reply([...prefix(m, bond, town), { role: 'user', content: asked }], { type: 'object', properties: { say: { type: 'string', maxLength: 200 } }, required: ['say'], additionalProperties: false });
    const say = typeof reply?.data.say === 'string' ? reply.data.say.trim() : '';
    if (say && !(said && echoes(say, said))) {
      const used = drawnOn(say, facts);
      return { text: say.slice(0, 400), facts: cite(pin || !used.length ? hint : used), asked, raw: reply!.raw, sent };
    }
  }
  return { text: fallback, facts: cite(hint) };
}

/** The first lines, as the player possesses them. */
export async function opening(llm: Llm | null, m: Mind, bond: Bond, town: string, players: Player[] = []): Promise<Message[]> {
  const fallback = `You're ${m.name} now, ${m.age}, in ${town}. It's ${m.clock}, and you're ${lower(placeWords(m, m.doing))}.`;
  const r = await narrate(llm, m, bond, town, null, null, `The player has just possessed ${m.first}. In two sentences, tell them who they are now and where they are, as "you".`, fallback, ['who', 'now'], true, players);
  return [stamp(bond, 'narrator', r.text, m.clock, { ...r, choices: choicesFor(m, bond, players) })];
}

/** The sim, as the conversation needs it: do something, and look again after. */
export interface Hands {
  order(act: Act, place: number | undefined, value?: Record<string, number>): Promise<{ ok: boolean; what?: string; reason?: string } | null>;
  look(): Promise<Mind | null>;
  /** Someone in their town by (first or last) name: who, where they work (a building, if in town) and live. */
  find(name: string): Promise<{ name: string; work: number | null; workName: string | null; home: number } | null>;
  /** The other players in their town now, nearest first. */
  players: Player[];
}

/** Something the player types or picks. */
export async function reply(llm: Llm | null, m: Mind, bond: Bond, town: string, input: { text?: string; choice?: string }, hands: Hands): Promise<Message[]> {
  const out: Message[] = [];
  const choice = input.choice ?? null;
  let command: Order | null = null;
  let text = (input.text ?? '').trim().slice(0, 500);
  if (choice?.startsWith('do:')) {
    const [, act, place] = choice.split(':');
    if (ACTS.includes(act as Act)) command = { act: act as Act, ...(place !== undefined && place !== '' ? { place: Number(place) } : {}) };
    text = command ? labelOf(command, m, hands.players) : '';
  } else if (choice === 'look') {
    text = 'Look around';
  } else if (text) {
    command = commandIn(text, m, hands.players) ?? (llm ? await readCommand(llm, text, m) : null);
    if (!command && /^\s*(stop|stay|wait|halt)\b/i.test(text) && bond.follow) {
      bond.follow = undefined;
      out.push(stamp(bond, 'you', text, m.clock));
      const r = await narrate(llm, m, bond, town, text, 'TOWN DID: You stop following.', 'Narrate it, in a sentence.', 'You stop following.', ['now'], false, hands.players);
      out.push(stamp(bond, 'narrator', r.text, m.clock, { ...r, choices: choicesFor(m, bond, hands.players) }));
      return out;
    }
  }
  if (!text) return out;
  out.push(stamp(bond, 'you', text, m.clock));

  if (command) {
    const players = hands.players;
    let early: string | null = null;
    // Someone's work or home: found by name.
    let label: string;
    if (command.person) {
      const who = await hands.find(command.person.name);
      const name = command.person.name[0].toUpperCase() + command.person.name.slice(1);
      if (!who) early = `Nobody called ${name} lives in ${town}.`;
      else if (command.person.where === 'work' && who.work === null) early = `${who.name} doesn't work anywhere in town.`;
      else command.place = command.person.where === 'work' ? who.work! : who.home;
      label = `${command.drive ? 'Drive' : 'Go'} to ${who ? who.name.split(' ')[0] : name}'s ${command.person.where === 'work' ? 'work' : 'house'}`;
    } else label = `${labelOf(command, m, players)}${command.drive ? ' by car' : ''}`;
    early ??= cantYet(command, m, players, town);
    const target = command.player ? players.find((p) => p.name === command!.player) : null;
    const near = command.act === 'go_near' ? (target ?? [...players].sort((a, b) => Math.hypot(a.x - m.at[0], a.y - m.at[1]) - Math.hypot(b.x - m.at[0], b.y - m.at[1]))[0]) : null;
    if (command.act === 'go_near' && near) label = `${command.follow ? 'Follow' : 'Find'} ${near.name}${command.drive ? ' by car' : ''}`;
    const value: Record<string, number> = { ...(near ? { x: near.x, y: near.y } : {}), ...(command.drive ? { drive: 1 } : {}) };
    const result = early ? { ok: false, reason: early } : await hands.order(command.act, command.place, Object.keys(value).length ? value : undefined);
    // Following: kept up with as they move (routes.ts), till another command.
    bond.follow = result?.ok && command.follow && near ? { player: near.name, since: Date.now() } : undefined;
    const ok = !!result?.ok;
    let what = (ok ? result?.what : result?.reason) ?? "The town couldn't do that just now.";
    if (ok && near) what = command.follow ? `You set off after ${near.name}, and you'll keep after them.` : `${what.replace(/\.$/, '')}, where ${near.name} is.`;
    if (ok) {
      const s = bond.standing;
      if (command.act === 'extra_hours') s.hours = 1.25;
      if (command.act === 'normal_hours') s.hours = 1;
      if (command.act === 'ask_raise' && /raise|more/i.test(what)) s.raise = Math.round(s.raise * 1.05 * 10000) / 10000;
      if (command.act === 'change_job' && command.place !== undefined) s.job = command.place;
      if (command.act === 'save_more') s.spend = 0.8;
      if (command.act === 'spend_normally') s.spend = 1;
    }
    const after = ok ? ((await hands.look()) ?? m) : m;
    const r = await narrate(llm, after, bond, town, text, ok ? `TOWN DID: ${placeWords(after, what)}` : `TOWN COULDN'T: ${placeWords(after, what)}`, ok ? 'Narrate it happening to "you", in a sentence or two.' : "Tell \"you\" plainly why it can't happen, in a sentence.", placeWords(after, what), ['now'], false, players);
    out.push(stamp(bond, 'narrator', r.text, after.clock, { ...r, did: { act: command.act, ...(command.place !== undefined ? { place: command.place } : {}), label, ok, what: placeWords(after, what) }, choices: choicesFor(after, bond, players) }));
    return out;
  }
  const look = choice === 'look';
  const r = await narrate(llm, m, bond, town, look ? null : text, null,
    look ? 'Describe where they are and what they are doing now, and what is next, in two sentences.'
      : "Answer from the facts in a sentence or two. If the player asked to do something the town can't do, say so: nothing happens.",
    plainAnswer(look ? 'now next' : text, m), look ? ['now', 'next'] : plainFacts(text), false, hands.players);
  out.push(stamp(bond, 'narrator', r.text, m.clock, { ...r, choices: choicesFor(m, bond, hands.players) }));
  return out;
}

function plainFacts(text: string): string[] {
  const t = text.toLowerCase();
  const ids: string[] = [];
  if (/money|save|savings|afford|bank|pay|earn|wage|rich|poor/.test(t)) ids.push('money', 'work');
  if (/job|work|boss/.test(t)) ids.push('work', 'jobs');
  if (/where|doing|now|am i/.test(t)) ids.push('now');
  if (/next|later|plan|today|tomorrow/.test(t)) ids.push('next', 'today');
  if (/family|kids|children|partner|wife|husband|live with|alone/.test(t)) ids.push('family', 'who');
  if (/shop|store|price|cheap/.test(t)) ids.push('shops');
  if (/player|anyone|anybody|someone|who else|others/.test(t)) ids.push('players');
  if (/happy|feel|mood/.test(t)) ids.push('feel');
  return ids.length ? ids : ['now'];
}

function plainAnswer(text: string, m: Mind): string {
  const facts = factsOf(m);
  const said = plainFacts(text).map((id) => facts.get(id)).filter(Boolean);
  return said.length ? said.join(' ') : facts.get('now')!;
}
