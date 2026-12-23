// A town's life as the simulation has it (docs/town-life.md): its clock, who's
// indoors in each building, who's off the map at each gate, and the day's figures
// so far. The server keeps the latest (once a second) for each town it runs:
// GET /mp/sim/life; and who's in one building: GET /mp/sim/building.

/** GET /mp/sim/life (sim/src/SimTown.cs Life, TownLife.Summary). */
export interface TownLife {
  town: string;
  /** The town clock (unix ms), and as hh:mm (the county's time zone). */
  clock: number;
  time: string;
  /** [building (its place in the town's buildings), people inside]. */
  inside: [number, number][];
  /** People off the map at each gate. */
  offMap: number[];
  gates: [number, number][];
  stops: [number, number][];
  summary: LifeSummary;
  /** What each of the tick's car and person records is: a letter each (ENTITY_KINDS), '-' for an empty one. */
  kinds?: { cars: string; people: string };
  /** Today and the week ahead (Life/Calendar.cs). */
  calendar?: CalendarDay[];
  /** The market in the plaza, or null if the town has none. */
  market?: MarketNow | null;
}

/** A day in the town's calendar (sim/src/SimTown.cs Calendar). */
export interface CalendarDay {
  /** Days since 1 Jan 1970 (county time). */
  day: number;
  /** "Saturday 28 November". */
  name: string;
  weekend: boolean;
  holiday: string | null;
  school: boolean;
  market: boolean;
  /** What's on: the holiday, market day, school hours, the bins. */
  events: string[];
}

/** The market now (sim/src/SimTown.cs Market). */
export interface MarketNow {
  /** Its pitches, and how many are taken today. */
  stalls: number;
  up: number;
  open: boolean;
  /** Today's hours ("9 AM to 12 PM"), or null if it isn't market day. */
  hours: string | null;
  /** Shoppers and stallholders there now. */
  people: number;
  at: [number, number];
}

/** A line on the market: open with how many there, or when it's next on (from the calendar). */
export function marketText(life: TownLife): string | null {
  const m = life.market;
  if (!m) return null;
  if (m.open) return `Open till ${m.hours?.split(' to ')[1] ?? '?'}: ${m.up} of ${m.stalls} stalls, ${m.people.toLocaleString()} there`;
  if (m.people > 0) return `Packing up: ${m.people.toLocaleString()} still there`;
  const days = life.calendar ?? [];
  // Today's still to come, or over: and the next one.
  const next = days.slice(1).find((d) => d.market);
  if (m.hours && days[0]?.market) return `Today ${m.hours}${next ? `; next on ${next.name}` : ''}`;
  return next ? `Next on ${next.name}` : 'Not this week';
}

/** The kinds of thing on the map: what each car and person record is (sim/src/SimTown.cs Kinds). */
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

/** Each of a kind out now, across the towns: [town key, its place in the records]. */
export function ofKind(lives: Map<string, TownLife>, kind: (typeof ENTITY_KINDS)[number]): [string, number][] {
  const o: [string, number][] = [];
  for (const [key, life] of lives) {
    const s = kind.of === 'car' ? life.kinds?.cars : life.kinds?.people;
    if (!s) continue;
    for (let i = 0; i < s.length; i++) if (s[i] === kind.letter) o.push([key, i]);
  }
  return o;
}

/** A town's population table (Analytics.Population): a row a kind of person, then where they are now. */
export const POPULATION_COLUMNS = ['People', 'Home', 'Work / school', 'Elsewhere', 'Walking', 'Driving', 'Bus', 'Off map', 'Own a car'] as const;
export const POPULATION_KINDS: Record<string, string> = { Worker: 'Workers', Student: 'Students', AtHome: 'At home in the day', CommuterIn: 'Commuters', Through: 'Through traffic' };

export interface LifeSummary {
  clock: string;
  people: number;
  out: number;
  cars: number;
  trips: { started: number; finished: number; failed: number };
  /** Trips started each hour of the day: [walk, drive, bus]. */
  byHour: number[][];
  /** Mean trip (seconds): [walk, drive, bus]. */
  meanTrip: number[];
  /** Kerb spots taken, of all of them. */
  parking: [number, number];
  /** The roads most driven today: [road, cars]. */
  busiestRoads: [number, number][];
  /** Junctions where cars waited long: x, y (tiles), mean and longest wait (s). */
  waits: { x: number; y: number; mean: number; longest: number }[];
  problems: number;
  gridlockBroken: number;
  mainCrossings: number;
  hunts: number;
  /** [kind, people, home, work or school, elsewhere, walking, driving, on the bus, off the map, own a car]. */
  population?: [string, ...number[]][];
  /** The town's money, goods and prices (Life/Economy.cs). Older servers, or a town run without them: none. */
  economy?: TownEconomy | null;
}

/** A town's money, goods and prices (sim's Economy.Summary): dollars. */
export interface TownEconomy {
  /** What the shops ask, against 100 as the town's books were opened. */
  priceIndex: number;
  /** The middle household's money. */
  householdMoney: number;
  shops: number;
  /** Shops with nothing left to sell. */
  emptyShelves: number;
  /** Shops' orders not on a van yet, and those on one. */
  ordersWaiting: number;
  ordersOnVans: number;
  today: EconomyDay;
  /** Yesterday's whole day (null: the books were opened today). */
  yesterday: EconomyDay | null;
}

export interface EconomyDay {
  wages: number;
  sales: number;
  purchases: number;
  /** Shoppers who found too little on the shelf. */
  wentWithout: number;
  deliveries: number;
  taxes: number;
}

/** Money in a few characters: "$6.83", "$940", "$12.4k", "$1.2M". */
export function dollars(n: number): string {
  const a = Math.abs(n), sign = n < 0 ? '-' : '';
  if (a > 0 && a < 100) return `${sign}$${a.toFixed(2)}`;
  if (a < 9_999.5) return `${sign}$${Math.round(a).toLocaleString('en-US')}`;
  if (a < 999_500) return `${sign}$${(a / 1e3).toFixed(a < 99_950 ? 1 : 0)}k`;
  return `${sign}$${(a / 1e6).toFixed(1)}M`;
}

/** The town's economy as the panel lists it: what each figure is, now, and yesterday's whole day where it's a day's. */
export function economyRows(e: TownEconomy): { label: string; now: string; before: string | null }[] {
  const y = e.yesterday;
  const n = (k: number) => k.toLocaleString('en-US');
  return [
    { label: 'Pay', now: dollars(e.today.wages), before: y && dollars(y.wages) },
    { label: 'Shop sales', now: dollars(e.today.sales), before: y && dollars(y.sales) },
    { label: 'Purchases', now: n(e.today.purchases), before: y && n(y.purchases) },
    { label: 'Too little in stock', now: n(e.today.wentWithout), before: y && n(y.wentWithout) },
    { label: 'Deliveries', now: n(e.today.deliveries), before: y && n(y.deliveries) },
    { label: 'Taxes', now: dollars(e.today.taxes), before: y && dollars(y.taxes) },
  ];
}

/** How things stand, in a line: "Prices 101.2 · middle household $4,310 · 6 orders waiting, 2 on vans". */
export function economyText(e: TownEconomy): string {
  return [
    `Prices ${e.priceIndex.toFixed(1)}`,
    `middle household ${dollars(e.householdMoney)}`,
    `${e.ordersWaiting} ${e.ordersWaiting === 1 ? 'order' : 'orders'} waiting, ${e.ordersOnVans} on vans`,
    e.emptyShelves > 0 ? `${e.emptyShelves} of ${e.shops} shops sold out` : null,
  ]
    .filter(Boolean)
    .join(' · ');
}

/** Someone a building names (who lives or works there): click to follow them. */
export interface Named {
  id: number;
  name: string;
  kind: string;
}

/** GET /mp/sim/building: what it is (a shop's name, trade, window and sign), today's hours, who lives and works there, who's inside. */
export interface BuildingLife {
  town: string;
  building: number;
  /** BuildingKind (House, Shop, Supermarket, School...) and Zone. Older servers: none. */
  kind?: string;
  zone?: string;
  floors?: number;
  /** Floor area, every floor, m². */
  area?: number;
  homes?: number;
  jobs?: number;
  /** A shop's or civic building's name, what it is ("Bakery"), and what's in its window. */
  name?: string;
  what?: string;
  trade?: string;
  display?: string;
  /** Named by an admin. */
  named?: boolean;
  sign?: { words: string; shape: string; edge: string; mount: string; font: string; board: string; ink: string; slogan: string };
  /** A shop's or supermarket's hours today. */
  hours?: { open: boolean; opens?: string; closes?: string; shut?: string };
  residents?: Named[];
  residentCount?: number;
  staff?: Named[];
  staffCount?: number;
  /** Its books, if anyone works there (Economy.About). Older servers: none. */
  business?: Business;
  inside: { id: number; kind: string; next: string | null; to: string | null; purpose: string | null }[];
}

/** A business's books: a day's pay for its staff; and a shop's price, shelves and sales. Dollars. */
export interface Business {
  payroll: number;
  /** A shop's: what it asks for a unit of goods, and that against the town's shops (%). */
  price?: number;
  againstTown?: number;
  stock?: number;
  fullShelf?: number;
  onOrder?: number;
  salesToday?: number;
  salesYesterday?: number;
  /** How it's grown on people since the books were opened (1: not at all). */
  draw?: number;
  /** Supplied by a workshop in town. */
  local?: boolean;
}

/** A shop's books in a line each ("Sales $412 today, $1,930 yesterday"); [] for anywhere else. */
export function shopLines(b: Business | undefined): string[] {
  if (!b || b.price === undefined) return [];
  const off = Math.round(b.againstTown ?? 0);
  const stock = b.fullShelf ? Math.round((100 * (b.stock ?? 0)) / b.fullShelf) : 0;
  return [
    `Sales ${dollars(b.salesToday ?? 0)} today, ${dollars(b.salesYesterday ?? 0)} yesterday`,
    `Prices ${off === 0 ? "about the town's average" : `${Math.abs(off)}% ${off > 0 ? 'above' : 'below'} the town's average`}`,
    `Shelves ${stock === 0 ? 'empty' : `${stock}% full`}${b.onOrder ? `, more on the way ${b.local ? 'from a workshop in town' : 'from out of town'}` : ''}`,
  ];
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

/** A building's title: its name, else what it is and its number ("House 12"). */
export function buildingTitle(b: Pick<BuildingLife, 'name' | 'kind' | 'building'>): string {
  return b.name ?? `${(b.kind && KIND_WORDS[b.kind]) ?? 'Building'} ${b.building}`;
}

/** A building's facts in a line: what it is, how tall and big, homes and jobs ("Bakery · 2 floors · 180 m² · 1 home · 4 jobs"). */
export function buildingFacts(b: BuildingLife): string {
  const n = (k: number | undefined, one: string, many: string) => (k ? `${k} ${k === 1 ? one : many}` : null);
  return [
    b.what ?? (b.kind && b.name ? KIND_WORDS[b.kind] : null),
    n(b.floors, 'floor', 'floors'),
    b.area ? `${b.area.toLocaleString('en-US')} m²` : null,
    n(b.homes, 'home', 'homes'),
    n(b.jobs, 'job', 'jobs'),
  ]
    .filter(Boolean)
    .join(' · ');
}

/** Today's hours in words: "Open till 6:00 PM", "Shut · opens 9:00 AM", "Shut today (Thanksgiving)"; null: no hours. */
export function hoursText(h: BuildingLife['hours']): string | null {
  if (!h) return null;
  if (h.shut) return `Shut today${h.shut !== 'Shut today' ? ` (${h.shut})` : ''}`;
  if (h.open) return `Open till ${h.closes} · from ${h.opens}`;
  return `Shut · open ${h.opens}–${h.closes}`;
}

export const MODES = ['walk', 'drive', 'bus'] as const;

const cache = new WeakMap<TownLife, Map<number, number>>();

/** People inside each building, by its index. */
export function indoors(life: TownLife): Map<number, number> {
  let m = cache.get(life);
  if (!m) {
    m = new Map(life.inside);
    cache.set(life, m);
  }
  return m;
}

/** A disc for this many people indoors (tiles): its area as many as there are, never smaller than a dot. */
export function indoorRadius(n: number): number {
  return Math.max(0.35, Math.min(4, Math.sqrt(n) * 0.35));
}

export interface LifeFigures {
  people: number;
  indoors: number;
  /** At the market in the plaza (not one of its buildings): market day's shoppers and stallholders. */
  atMarket: number;
  offMap: number;
  out: number;
  /** Trips made of those started, and how many couldn't be made. */
  made: number;
  failed: number;
  /** Each mode's share of the trips started today (0-1), walk, drive, bus. */
  shares: number[];
  /** The hour most trips started in (0-23), or -1 before any. */
  busiestHour: number;
  /** Mean trip, minutes, by mode (null: none yet). */
  meanMinutes: (number | null)[];
  /** Share of kerb spots taken (0-1). */
  parked: number;
}

/** A town's life summed up for the panel. */
export function figures(life: TownLife): LifeFigures {
  const s = life.summary;
  const indoorsN = life.inside.reduce((n, [, k]) => n + k, 0);
  const offMap = life.offMap.reduce((n, k) => n + k, 0);
  const byMode = [0, 0, 0];
  let busiest = -1, most = 0;
  s.byHour.forEach((h, hour) => {
    const n = h[0] + h[1] + h[2];
    for (let m = 0; m < 3; m++) byMode[m] += h[m];
    if (n > most) {
      most = n;
      busiest = hour;
    }
  });
  const total = byMode[0] + byMode[1] + byMode[2];
  return {
    people: s.people,
    indoors: indoorsN,
    atMarket: life.market?.people ?? 0,
    offMap,
    out: s.out,
    made: s.trips.finished,
    failed: s.trips.failed,
    shares: byMode.map((n) => (total ? n / total : 0)),
    busiestHour: busiest,
    meanMinutes: s.meanTrip.map((sec) => (sec > 0 ? sec / 60 : null)),
    parked: s.parking[1] ? s.parking[0] / s.parking[1] : 0,
  };
}

/** Who's in a building, said in a line each. */
export function describeInside(b: BuildingLife): string[] {
  return b.inside.map((p) => {
    const kind = p.kind === 'AtHome' ? 'at home' : p.kind === 'CommuterIn' ? 'commuter' : p.kind.toLowerCase();
    const next = p.next ? `out at ${p.next}${p.purpose ? ` (${p.purpose.toLowerCase()})` : ''}` : 'in for the day';
    return `#${p.id} · ${kind} · ${next}`;
  });
}

// --- Focus: one car or townsperson (GET /mp/sim/focus; sim's Life/Focus.cs) -------------------

/** One question in a decision tree: its answer, which way it went (a yes-or-no decision; none for a fact), and what it went by. */
export interface Why {
  q: string;
  a: string;
  yes?: boolean;
  note?: string;
  under?: Why[];
}

/** A step in a decision queue, and when it starts (unix ms; null: not known yet). */
export interface QueueItem {
  at: number | null;
  time: string | null;
  what: string;
  /** The step under way now. */
  now: boolean;
}

/** GET /mp/sim/focus: one car or person, followed by who it is. */
export interface EntityFocus {
  town: string;
  kind: 'car' | 'person';
  id: number;
  /** The town clock when asked (unix ms), and as hh:mm. */
  clock: number;
  time: string;
  /** Who they are ("Works, and lives in town"; "A car"). */
  who: string;
  /** A person's age and household in a line ("34, an adult, in a household of 4 (a family with two children)"). Older servers: none. */
  household?: string | null;
  /** A person's name (PersonNames: the same as over them in the game); a car's driver's. Older servers: none. */
  name?: string;
  ownerName?: string | null;
  /** What they're doing, in a line. */
  doing: string;
  /** A person: Inside, OnTrip or OffMap; their car (-1: none). */
  where?: string;
  car?: number;
  /** A car: whose (-1: a bus or van), which bus (-1: none), its state. */
  owner?: number;
  bus?: number;
  /** A van on its rounds: which one (-1: not a van). */
  van?: number;
  /** A service vehicle's kind (Bins, Ambulance, FireEngine), and whether its siren's going. Older servers: none. */
  service?: string | null;
  siren?: boolean;
  state?: string;
  /** What they're drawn as now (a person driving is drawn as their car), and its place in the feed's records. */
  drawn: 'car' | 'person' | 'none';
  slot: number;
  /** Where they are (town frame, tiles). */
  at: [number, number];
  tree: Why[];
  queue: QueueItem[];
  /** The way ahead (town frame), and where it ends. */
  path: [number, number][];
  dest: [number, number] | null;
  /** A person's day (a car's: its owner's): where they are in it, and what decides what's next. */
  day?: DayView;
  /** A person's last few trips. */
  recent?: { purpose: string; mode: string; to: string; started: string; ended: string | null; made: boolean; failed: string | null }[];
  /**
   * The last few times a player stopped them (Life/Interrupt.cs): when, seconds stood chatting and following, what
   * they were doing, and all that in a line. Older servers: none.
   */
  met?: { started: string; ended: string | null; stopped: number; followed: number; during: string; what: string }[];
}

/** Where someone is in their day (sim's Focus.cs Day). */
export interface DayView {
  /** Who they are, and the rule their day was drawn up by. */
  who: string;
  rule: string;
  /**
   * The whole day, in order: where it began (`start`: at home), today's trips made or failed, the times a player
   * stopped them (`met`: how long chatting and following), the one under way (or a player holding them now), the
   * next and the later ones, then tomorrow's plan.
   */
  entries: DayEntry[];
  /** What happens next, and what decides it, in a sentence. */
  decides: string;
}

export interface DayEntry {
  at: number;
  time: string;
  tomorrow: boolean;
  what: string;
  mode: string | null;
  status: 'start' | 'done' | 'failed' | 'met' | 'now' | 'next' | 'later';
  note: string | null;
  /** Where it's to: a building (Manage's number, and its name if it has one), a gate, the market. Older servers: none. */
  place?: DayPlace;
}

export interface DayPlace {
  building?: number;
  name?: string;
  gate?: number;
  market?: boolean;
}

/** A day's entry's mark: ⌂ where it began, ✓ made, ✗ couldn't be, ◆ stopped by a player, ▶ under way, → next, · later. */
export function dayMark(status: DayEntry['status']): string {
  return { start: '⌂', done: '✓', failed: '✗', met: '◆', now: '▶', next: '→', later: '·' }[status];
}

/**
 * A person's whole day as the focus lists it, in the order it happens, under the day it's on: where it began, what
 * they've done (trips made or not, and the times a player stopped them), what's under way and what's still to
 * come today (Today), then tomorrow's plan (Tomorrow). Each a line: "8:15 AM", its mark, what and how.
 */
export interface DayLine {
  /** Its time of day; which day is `day`. */
  when: string;
  day: 'Today' | 'Tomorrow';
  mark: string;
  text: string;
  note: string | null;
  status: DayEntry['status'];
  /** The building it's to, to open (none: a gate, the market, an older server). */
  building: number | null;
}

/** Every entry of the day, as the server lists them (in order). */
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

/** What's focused on: a town's car or person, by who it is. */
export interface FocusTarget {
  town: string;
  kind: 'car' | 'person';
  id: number;
}

/** What a click found that has no day to explain. */
export type FocusAnswer = EntityFocus | { empty: true };

export const isFocus = (a: FocusAnswer | null): a is EntityFocus => !!a && 'id' in a;

/** A decision's mark: ✓ yes (passed), ✗ no, nothing for a fact. */
export function mark(w: Why): string {
  return w.yes === undefined ? '' : w.yes ? '✓' : '✗';
}

/** When a queued step starts, from the town clock `clock`: now, in so long, or at a time of day. */
export function untilText(item: QueueItem, clock: number): string {
  if (item.now) return 'now';
  if (item.at === null) return 'then';
  const s = Math.round((item.at - clock) / 1000);
  if (s <= 0) return 'now';
  if (s < 90) return `in ${s} s`;
  if (s < 60 * 60) return `in ${Math.round(s / 60)} min`;
  return `at ${item.time}`;
}

/** The records a focus can be drawn from: a room's cars and people (county frame), as the feed has them now. */
export interface FocusRoom {
  ox: number;
  oy: number;
  cars: { n: number; shown: Uint8Array; x: Float32Array; y: Float32Array };
  people: { n: number; shown: Uint8Array; x: Float32Array; y: Float32Array };
}

/**
 * Where a focus is now, on the county map: where it's drawn (its car's or its own record, moving smoothly), or
 * where the simulation last said (indoors, parked, or its town not in the feed).
 */
export function focusPoint(f: EntityFocus, room: FocusRoom | null | undefined): { x: number; y: number; live: boolean } | null {
  if (!room) return null;
  const layer = f.drawn === 'car' ? room.cars : f.drawn === 'person' ? room.people : null;
  if (layer && f.slot >= 0 && f.slot < layer.n && layer.shown[f.slot]) return { x: layer.x[f.slot], y: layer.y[f.slot], live: true };
  return { x: room.ox + f.at[0], y: room.oy + f.at[1], live: false };
}

/** A town's traffic lights (sim's TownLife.Signals): each signal's stage showing green and when it ends, its timing, and its lamps. */
export interface Signals {
  town: string;
  /** The town's clock when asked (ms). */
  now: number;
  /** A stage's green before the signals were retimed by the traffic (an older server's every stage). */
  stageMs: number;
  /** `greens`: each stage's green (ms, amber included), Webster's split of the traffic measured (absent from an older server). */
  lights: { node: number; stage: number; ends: number; greens?: [number, number]; lamps: [number, number, number][] }[];
  /** Its stop signs, when asked for (&stops=1): x, y, 1 if an all-way stop. */
  stops?: [number, number, number][];
}

/** The last few seconds of a green show amber. */
export const AMBER_MS = 3_000;

/**
 * A lamp's colour at town time `now`: green if its stage is the one showing (amber in its last seconds), red if not.
 * Before and past the stage it was asked in, the stages take turns on the light's own greens (each `stageMs` from an
 * older server), as the server's lights do until it says one changed early (StreetFurniture.Showing).
 */
export function lampColor(light: { stage: number; ends: number; greens?: [number, number] }, lampStage: number, now: number, stageMs: number): 'green' | 'amber' | 'red' {
  const [g0, g1] = light.greens ?? [stageMs, stageMs];
  const period = Math.max(1, g0 + g1);
  const anchor = light.stage === 0 ? g0 : period;
  const into = (((anchor - (light.ends - now)) % period) + period) % period;
  const showing = into < g0 ? 0 : 1;
  const left = (showing === 0 ? g0 : period) - into;
  if (lampStage !== showing) return 'red';
  return left <= AMBER_MS ? 'amber' : 'green';
}

/** GET /mp/sim/congestion (sim's SimTown.Congestion): the last day's hold-ups an hour at a time, and the streets that held cars up most in the hour asked about. */
export interface Congestion {
  town: string;
  /** Hours back from this one (0: this hour so far). */
  ago: number;
  /** The last 24 hours, oldest first: when each started (unix ms, and as hh:mm), cars that left a lane in it, and their hold-ups (s, in all). */
  hours: { from: number; time: string; cars: number; hold: number }[];
  /** The worst streets that hour, worst first: kind (0 main, 1 street), cars, hold-ups (s, in all and on average), centreline (town tiles: x, y, …). */
  streets: CongestedStreet[];
}

export interface CongestedStreet {
  road: number;
  /** Its street's name ("High Street"), and this stretch of it ("High Street, Elm Street to Oak Lane"); older servers: none. */
  name?: string;
  stretch?: string;
  kind: number;
  cars: number;
  hold: number;
  mean: number;
  points: number[];
}

/** A congested stretch as listed: its street and the streets at its ends, or (unnamed) what kind of road it is. */
export function streetText(s: CongestedStreet): string {
  return s.stretch || s.name || `${s.kind === 0 ? 'Main road' : 'Street'} ${s.road}`;
}

/** A congested stretch's street ("High Street"), as its signs in the game have it; unnamed, what kind of road it is. */
export function streetName(s: CongestedStreet): string {
  return s.name || (s.stretch ? s.stretch.split(', ')[0] : `${s.kind === 0 ? 'Main road' : 'Street'} ${s.road}`);
}

/** Where along it the stretch is, between the streets at its ends ("Elm Street to Oak Lane", "at Elm Street"), or "". */
export function streetBetween(s: CongestedStreet): string {
  const name = streetName(s);
  return s.stretch && s.stretch.startsWith(`${name}, `) ? s.stretch.slice(name.length + 2) : '';
}

/** A hold-up in a few characters: "40 s", "12 min", "3.4 h". */
export function heldText(seconds: number): string {
  if (seconds < 90) return `${Math.round(seconds)} s`;
  if (seconds < 90 * 60) return `${Math.round(seconds / 60)} min`;
  return `${(seconds / 3600).toFixed(1)} h`;
}

/** Each hour's bar on the slider, 0–1 of the worst hour's hold-ups. */
export function holdBars(hours: Congestion['hours']): number[] {
  const most = Math.max(0, ...hours.map((h) => h.hold));
  return hours.map((h) => (most > 0 ? h.hold / most : 0));
}

/** A street drawn as congested: as wide as its share of the worst one's hold-ups (1–6 px, before zoom). */
export function congestionWidth(hold: number, worst: number): number {
  return worst > 0 ? 1 + 5 * Math.min(1, hold / worst) : 1;
}
