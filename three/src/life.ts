// What the /mp/sim routes answer (docs: reference/types, api/life, api/building, api/focus, api/signals,
// api/congestion), and the words the panel says them in.

export interface TownLife {
  town: string;
  clock: number;
  time: string;
  inside: [number, number][];
  offMap: number[];
  gates: [number, number][];
  stops: [number, number][];
  summary: LifeSummary;
  kinds?: { cars: string; people: string };
  calendar?: CalendarDay[];
  market?: MarketNow | null;
}

export interface LifeSummary {
  clock: string;
  people: number;
  out: number;
  cars: number;
  trips: { started: number; finished: number; failed: number };
  byHour: number[][];
  meanTrip: number[];
  parking: [number, number];
  busiestRoads: [number, number][];
  waits: { x: number; y: number; mean: number; longest: number }[];
  problems: number;
  gridlockBroken: number;
  mainCrossings: number;
  hunts: number;
  population?: [string, ...number[]][];
}

export interface CalendarDay {
  day: number;
  name: string;
  weekend: boolean;
  holiday: string | null;
  school: boolean;
  market: boolean;
  events: string[];
}

export interface MarketNow {
  stalls: number;
  up: number;
  open: boolean;
  hours: string | null;
  people: number;
  at: [number, number];
}

export interface Named {
  id: number;
  name: string;
  kind: string;
}

export interface BuildingLife {
  town: string;
  building: number;
  kind?: string;
  zone?: string;
  floors?: number;
  area?: number;
  homes?: number;
  jobs?: number;
  name?: string;
  what?: string;
  trade?: string;
  display?: string;
  named?: boolean;
  sign?: { words: string; shape: string; edge: string; mount: string; font: string; board: string; ink: string; slogan: string };
  hours?: { open: boolean; opens?: string; closes?: string; shut?: string };
  residents?: Named[];
  residentCount?: number;
  staff?: Named[];
  staffCount?: number;
  inside: { id: number; kind: string; next: string | null; to: string | null; purpose: string | null }[];
}

export interface Why {
  q: string;
  a: string;
  yes?: boolean;
  note?: string;
  under?: Why[];
}

export interface QueueItem {
  at: number | null;
  time: string | null;
  what: string;
  now: boolean;
}

export interface DayEntry {
  at: number;
  time: string;
  tomorrow: boolean;
  what: string;
  mode: string | null;
  status: 'start' | 'done' | 'failed' | 'met' | 'now' | 'next' | 'later';
  note: string | null;
  place?: { building?: number; name?: string; gate?: number; market?: boolean };
}

export interface DayView {
  who: string;
  rule: string;
  entries: DayEntry[];
  decides: string;
}

export interface EntityFocus {
  town: string;
  kind: 'car' | 'person';
  id: number;
  clock: number;
  time: string;
  who: string;
  household?: string | null;
  name?: string;
  ownerName?: string | null;
  doing: string;
  where?: string;
  car?: number;
  owner?: number;
  bus?: number;
  van?: number;
  service?: string | null;
  siren?: boolean;
  state?: string;
  drawn: 'car' | 'person' | 'none';
  slot: number;
  at: [number, number];
  tree: Why[];
  queue: QueueItem[];
  path: [number, number][];
  dest: [number, number] | null;
  day?: DayView;
  recent?: { purpose: string; mode: string; to: string; started: string; ended: string | null; made: boolean; failed: string | null }[];
  met?: { started: string; ended: string | null; stopped: number; followed: number; during: string; what: string }[];
}

export type FocusAnswer = EntityFocus | { town: string; empty: true };
export const isFocus = (a: FocusAnswer | null): a is EntityFocus => !!a && 'id' in a;

/** Who's followed: a town's car or person, by who they are (never by slot: slots are reused). */
export interface FocusTarget {
  town: string;
  kind: 'car' | 'person';
  id: number;
}

export interface Signals {
  town: string;
  now: number;
  stageMs: number;
  lights: { node: number; stage: number; ends: number; greens?: [number, number]; lamps: [number, number, number][] }[];
  stops?: [number, number, number][];
}

export interface Congestion {
  town: string;
  ago: number;
  hours: { from: number; time: string; cars: number; hold: number }[];
  streets: CongestedStreet[];
}

export interface CongestedStreet {
  road: number;
  name?: string;
  stretch?: string;
  kind: number;
  cars: number;
  hold: number;
  mean: number;
  points: number[];
}

// --- Kinds of car and person (docs: concepts/slots) ------------------------------------------------------------

export const ENTITY_KINDS: { id: string; of: 'car' | 'person'; letter: string; label: string }[] = [
  { id: 'car:r', of: 'car', letter: 'r', label: "Residents' cars" },
  { id: 'car:c', of: 'car', letter: 'c', label: "Commuters' cars" },
  { id: 'car:t', of: 'car', letter: 't', label: 'Through traffic' },
  { id: 'car:v', of: 'car', letter: 'v', label: 'Vans on their rounds' },
  { id: 'car:b', of: 'car', letter: 'b', label: 'Buses' },
  { id: 'car:g', of: 'car', letter: 'g', label: 'Bin lorries' },
  { id: 'car:e', of: 'car', letter: 'e', label: 'Ambulances and fire engines' },
  { id: 'car:s', of: 'car', letter: 's', label: 'Boats' },
  { id: 'car:p', of: 'car', letter: 'p', label: 'Parked cars' },
  { id: 'person:w', of: 'person', letter: 'w', label: 'Workers' },
  { id: 'person:s', of: 'person', letter: 's', label: 'Students' },
  { id: 'person:h', of: 'person', letter: 'h', label: 'Out on errands' },
  { id: 'person:c', of: 'person', letter: 'c', label: 'Commuters on foot' },
  { id: 'person:m', of: 'person', letter: 'm', label: 'At the market' },
  { id: 'person:x', of: 'person', letter: 'x', label: 'Wanderers' },
];

/** Each of a kind out now in a town: its slots. */
export function slotsOfKind(life: TownLife | undefined, of: 'car' | 'person', letter: string): number[] {
  const s = of === 'car' ? life?.kinds?.cars : life?.kinds?.people;
  const out: number[] = [];
  if (!s) return out;
  for (let i = 0; i < s.length; i++) if (s[i] === letter) out.push(i);
  return out;
}

// --- Words ------------------------------------------------------------------------------------------------------

export function marketText(life: TownLife): string | null {
  const m = life.market;
  if (!m) return null;
  if (m.open) return `Open till ${m.hours?.split(' to ')[1] ?? '?'}: ${m.up} of ${m.stalls} stalls, ${m.people.toLocaleString()} there`;
  if (m.people > 0) return `Packing up: ${m.people.toLocaleString()} still there`;
  const days = life.calendar ?? [];
  const next = days.slice(1).find((d) => d.market);
  if (m.hours && days[0]?.market) return `Today ${m.hours}${next ? `; next on ${next.name}` : ''}`;
  return next ? `Next on ${next.name}` : 'Not this week';
}

const KIND_WORDS: Record<string, string> = {
  House: 'House',
  Shop: 'Shop',
  Workshop: 'Workshop',
  Church: 'Church',
  Hall: 'Town hall',
  School: 'School',
  Supermarket: 'Supermarket',
  PetrolStation: 'Gas station',
  FireStation: 'Fire station',
  Clinic: 'Clinic',
};

/** "Brekke's Bakery", or "House 12". */
export function buildingTitle(b: Pick<BuildingLife, 'name' | 'kind' | 'building'>): string {
  return b.name ?? `${(b.kind && KIND_WORDS[b.kind]) ?? 'Building'} ${b.building}`;
}

/** "Bakery · 2 floors · 180 m² · 1 home · 4 jobs". */
export function buildingFacts(b: BuildingLife): string {
  const n = (k: number | undefined, one: string, many: string) => (k ? `${k} ${k === 1 ? one : many}` : null);
  return [b.what ?? (b.kind && b.name ? KIND_WORDS[b.kind] : null), n(b.floors, 'floor', 'floors'), b.area ? `${b.area.toLocaleString('en-US')} m²` : null, n(b.homes, 'home', 'homes'), n(b.jobs, 'job', 'jobs')]
    .filter(Boolean)
    .join(' · ');
}

export function hoursText(h: BuildingLife['hours']): string | null {
  if (!h) return null;
  if (h.shut) return `Shut today${h.shut !== 'Shut today' ? ` (${h.shut})` : ''}`;
  if (h.open) return `Open till ${h.closes} · from ${h.opens}`;
  return `Shut · open ${h.opens}–${h.closes}`;
}

export const kindWord = (k: string): string => (k === 'AtHome' ? 'at home' : k === 'CommuterIn' ? 'commuter' : k.toLowerCase());

export function describeInside(b: BuildingLife): string[] {
  return b.inside.map((p) => {
    const next = p.next ? `out at ${p.next}${p.purpose ? ` (${p.purpose.toLowerCase()})` : ''}` : 'in for the day';
    return `#${p.id} · ${kindWord(p.kind)} · ${next}`;
  });
}

/** A disc for this many people indoors (tiles): its area as many as there are. */
export const indoorRadius = (n: number): number => Math.max(0.35, Math.min(4, Math.sqrt(n) * 0.35));

export const dayMark = (s: DayEntry['status']): string => ({ start: '⌂', done: '✓', failed: '✗', met: '◆', now: '▶', next: '→', later: '·' })[s];

export interface DayLine {
  when: string;
  day: 'Today' | 'Tomorrow';
  mark: string;
  text: string;
  note: string | null;
  status: DayEntry['status'];
  building: number | null;
}

export function dayLines(day: DayView | undefined): DayLine[] {
  if (!day) return [];
  return day.entries.map((e) => ({
    when: e.time,
    day: e.tomorrow ? 'Tomorrow' : 'Today',
    mark: dayMark(e.status),
    text: e.mode ? `${e.what}, ${e.mode}` : e.what,
    note: e.note,
    status: e.status,
    building: e.place?.building !== undefined && e.place.building >= 0 ? e.place.building : null,
  }));
}

/** "now", "in 40 s", "in 12 min", "at 5:30 PM": from the answer's own clock, not ours. */
export function untilText(item: QueueItem, clock: number): string {
  if (item.now) return 'now';
  if (item.at === null) return 'then';
  const s = Math.round((item.at - clock) / 1000);
  if (s <= 0) return 'now';
  if (s < 90) return `in ${s} s`;
  if (s < 60 * 60) return `in ${Math.round(s / 60)} min`;
  return `at ${item.time}`;
}

export const AMBER_MS = 3_000;

/** A lamp's colour at town time `now` (docs: rendering/traffic-lights): 0 green, 1 amber, 2 red. */
export function lampColor(light: { stage: number; ends: number; greens?: [number, number] }, lampStage: number, now: number, stageMs: number): 0 | 1 | 2 {
  const [g0, g1] = light.greens ?? [stageMs, stageMs];
  const period = Math.max(1, g0 + g1);
  const anchor = light.stage === 0 ? g0 : period;
  const into = (((anchor - (light.ends - now)) % period) + period) % period;
  const showing = into < g0 ? 0 : 1;
  const left = (showing === 0 ? g0 : period) - into;
  if (lampStage !== showing) return 2;
  return left <= AMBER_MS ? 1 : 0;
}

export const streetText = (s: CongestedStreet): string => s.stretch || s.name || `${s.kind === 0 ? 'Main road' : 'Street'} ${s.road}`;
export const streetName = (s: CongestedStreet): string => s.name || (s.stretch ? s.stretch.split(', ')[0] : `${s.kind === 0 ? 'Main road' : 'Street'} ${s.road}`);
export function streetBetween(s: CongestedStreet): string {
  const name = streetName(s);
  return s.stretch && s.stretch.startsWith(`${name}, `) ? s.stretch.slice(name.length + 2) : '';
}

export function heldText(seconds: number): string {
  if (seconds < 90) return `${Math.round(seconds)} s`;
  if (seconds < 90 * 60) return `${Math.round(seconds / 60)} min`;
  return `${(seconds / 3600).toFixed(1)} h`;
}

export function holdBars(hours: Congestion['hours']): number[] {
  const most = Math.max(0, ...hours.map((h) => h.hold));
  return hours.map((h) => (most > 0 ? h.hold / most : 0));
}

/** 1–6 px, as wide as its share of the worst street's hold-ups. */
export const congestionWidth = (hold: number, worst: number): number => (worst > 0 ? 1 + 5 * Math.min(1, hold / worst) : 1);

export const SERVICE_NAMES: Record<string, string> = { Bins: 'Bin lorry', Ambulance: 'Ambulance', FireEngine: 'Fire engine' };
