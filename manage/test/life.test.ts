// A town's life as Manage reads it (life.ts), from what the server sends
// (GET /mp/sim/life, /mp/sim/building), and the hidden slots in the feed.

import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ENTITY_KINDS, POPULATION_COLUMNS, buildingFacts, buildingTitle, congestionWidth, dayLines, describeInside, dollars, economyRows, economyText, hoursText, figures, heldText, holdBars, indoorRadius, indoors, marketText, ofKind, shopLines, type DayEntry, type DayView, type TownEconomy, type TownLife } from '../src/life.ts';
import { HIDDEN, RECORD, readRecord } from '../src/protocol.ts';
import { buildingIndexAt } from '../src/zoning.ts';

const hours = Array.from({ length: 24 }, () => [0, 0, 0]);
hours[8] = [30, 20, 2];
hours[17] = [10, 25, 1];

const life: TownLife = {
  town: 'seed=x',
  clock: 0,
  time: '08:15',
  inside: [
    [0, 4],
    [3, 9],
  ],
  offMap: [2, 1],
  gates: [],
  stops: [],
  summary: {
    clock: '08:15',
    people: 20,
    out: 4,
    cars: 3,
    trips: { started: 88, finished: 80, failed: 2 },
    byHour: hours,
    meanTrip: [240, 360, 0],
    parking: [30, 120],
    busiestRoads: [],
    waits: [],
    problems: 0,
    gridlockBroken: 0,
    mainCrossings: 0,
    hunts: 0,
  },
};

test("given a town's life, then everyone's counted once: indoors, out, or out of town", () => {
  const f = figures(life);
  assert.equal(f.indoors, 13);
  assert.equal(f.offMap, 3);
  assert.equal(f.atMarket, 0);
  assert.equal(f.indoors + f.atMarket + f.offMap + f.out, f.people);
  assert.equal(f.busiestHour, 8);
  assert.deepEqual(f.shares.map((x) => Math.round(x * 88)), [40, 45, 3]);
  assert.deepEqual(f.meanMinutes, [4, 6, null]);
  assert.equal(f.parked, 0.25);
});

test("given market day, then the market's crowd is counted too: it isn't in any building", () => {
  const saturday: TownLife = {
    ...life,
    summary: { ...life.summary, people: 26 },
    market: { stalls: 12, up: 8, open: true, hours: '9 AM to 12 PM', people: 6, at: [10, 10] },
  };
  const f = figures(saturday);
  assert.equal(f.atMarket, 6);
  assert.equal(f.indoors + f.atMarket + f.offMap + f.out, f.people);
});

test('given who is indoors, then each building has its count, and a bigger crowd a bigger disc', () => {
  const m = indoors(life);
  assert.equal(m.get(3), 9);
  assert.equal(m.get(1), undefined);
  assert.ok(indoorRadius(9) > indoorRadius(4));
  assert.ok(indoorRadius(1) >= 0.35, 'one person still shows');
  assert.ok(indoorRadius(10_000) <= 4, 'a crowd never covers the town');
});

test("given a building clicked, then who's in it is said a line each", () => {
  const lines = describeInside({
    town: 'seed=x',
    building: 3,
    inside: [
      { id: 7, kind: 'Worker', next: '17:30', to: 'building 1', purpose: 'Home' },
      { id: 9, kind: 'AtHome', next: null, to: null, purpose: null },
    ],
  });
  assert.deepEqual(lines, ['#7 · worker · out at 17:30 (home)', '#9 · at home · in for the day']);
});

test('given the hidden sentinel in a record, then it reads as nobody; anything else is where it says', () => {
  const b = new DataView(new ArrayBuffer(RECORD * 2));
  b.setUint16(0, HIDDEN, false);
  b.setUint16(2, HIDDEN, false);
  b.setUint16(RECORD, 1234, false);
  b.setUint16(RECORD + 2, HIDDEN, false); // only one of x, y at the top: still a place
  assert.equal(readRecord(b, 0), null);
  const r = readRecord(b, RECORD)!;
  assert.equal(r.x, 12.34);
  assert.equal(r.y, 655.35);
});

test('given a point on the map, then the building there is found by its place in the list', () => {
  const t = { buildings: [[0, 0, 0, 2, 2, 1, 0], [3, 5, 5, 8, 8, 0, 4]] };
  assert.equal(buildingIndexAt(t, 6, 7), 1);
  assert.equal(buildingIndexAt(t, 4, 4), -1);
});

test('given what each record is in two towns, then a kind lists each of its own across them, and nothing else', () => {
  const a: TownLife = { ...life, town: 'a', kinds: { cars: 'rv-vbs', people: 'xxwsh-c' } };
  const b: TownLife = { ...life, town: 'b', kinds: { cars: '--v', people: 'w' } };
  const lives = new Map([
    ['a', a],
    ['b', b],
  ]);
  const vans = ENTITY_KINDS.find((k) => k.id === 'car:v')!;
  assert.deepEqual(ofKind(lives, vans), [
    ['a', 1],
    ['a', 3],
    ['b', 2],
  ]);
  const workers = ENTITY_KINDS.find((k) => k.id === 'person:w')!;
  assert.deepEqual(ofKind(lives, workers), [
    ['a', 2],
    ['b', 0],
  ]);
  // A car's letter isn't a person's: a student is 's', and so is a boat, but each is only of its own.
  const boats = ENTITY_KINDS.find((k) => k.id === 'car:s')!;
  assert.deepEqual(ofKind(lives, boats), [['a', 5]]);
  // Every record counted once, empties ('-') in none.
  const all = ENTITY_KINDS.reduce((n, k) => n + ofKind(lives, k).length, 0);
  assert.equal(all, 'rv-vbs--v'.replace(/-/g, '').length + 'xxwsh-cw'.replace(/-/g, '').length);
  // A town the server hasn't said kinds for (an older one): none of anything.
  assert.deepEqual(ofKind(new Map([['c', life]]), vans), []);
});

test('the kinds Manage shows are the fifteen the simulation sends: nine of vehicle, six on foot', () => {
  assert.equal(ENTITY_KINDS.filter((k) => k.of === 'car').length, 9);
  assert.equal(ENTITY_KINDS.filter((k) => k.of === 'person').length, 6);
  assert.equal(new Set(ENTITY_KINDS.map((k) => k.id)).size, 15);
  assert.equal(ENTITY_KINDS.filter((k) => k.of === 'car').map((k) => k.letter).join(''), 'rctvbgesp');
  assert.equal(ENTITY_KINDS.filter((k) => k.of === 'person').map((k) => k.letter).join(''), 'wshcmx');
  assert.equal(POPULATION_COLUMNS.length, 9, "the town table's columns: Analytics.POPULATION_COLUMNS");
});

test('the congestion slider: hold-ups in a few characters, each hour a bar against the worst, streets as wide as theirs', () => {
  assert.equal(heldText(40), '40 s');
  assert.equal(heldText(12 * 60), '12 min');
  assert.equal(heldText(3.4 * 3600), '3.4 h');
  const hours = [0, 30, 120, 60].map((hold, i) => ({ from: i * 3_600_000, time: `0${i}:00`, cars: hold, hold }));
  assert.deepEqual(holdBars(hours), [0, 0.25, 1, 0.5]);
  assert.deepEqual(holdBars(hours.map((h) => ({ ...h, hold: 0 }))), [0, 0, 0, 0], 'a quiet day: no bars, no dividing by nothing');
  assert.equal(congestionWidth(120, 120), 6);
  assert.equal(congestionWidth(0, 120), 1);
  assert.equal(congestionWidth(60, 120), 3.5);
});

const week = (market: boolean[]): TownLife['calendar'] =>
  market.map((m, i) => ({ day: 20000 + i, name: `Day ${i}`, weekend: m, holiday: null, school: !m, market: m, events: m ? ['Market day, 9 AM to 12 PM'] : [] }));

test('given market day with the stalls up, then the market line says how many are there till when', () => {
  const t = marketText({ ...life, calendar: week([true, false]), market: { stalls: 6, up: 4, open: true, hours: '9 AM to 12 PM', people: 120, at: [1, 1] } });
  assert.equal(t, 'Open till 12 PM: 4 of 6 stalls, 120 there');
});

test('given market day before it opens, then it says today, and the next', () => {
  const t = marketText({ ...life, calendar: week([true, false, false, false, false, false, false, true]), market: { stalls: 6, up: 4, open: false, hours: '9 AM to 12 PM', people: 0, at: [1, 1] } });
  assert.equal(t, 'Today 9 AM to 12 PM; next on Day 7');
});

test('given a weekday, then the market line says when it is next on; and a town with no market has none', () => {
  assert.equal(marketText({ ...life, calendar: week([false, false, true]), market: { stalls: 6, up: 0, open: false, hours: null, people: 0, at: [1, 1] } }), 'Next on Day 2');
  assert.equal(marketText({ ...life, market: null }), null);
});

test('given someone at the market, then they are their own kind on the map', () => {
  const kind = ENTITY_KINDS.find((k) => k.id === 'person:m')!;
  assert.equal(kind.letter, 'm');
  assert.deepEqual(ofKind(new Map([['t', { ...life, kinds: { cars: '', people: 'wm-m' } }]]), kind), [['t', 1], ['t', 3]]);
});

test("given a shop clicked, then its name, what it is, its size, today's hours and its window are said", () => {
  const shop = {
    town: 'a',
    building: 12,
    kind: 'Shop',
    floors: 2,
    area: 1240,
    homes: 1,
    jobs: 4,
    name: "Brekke's Bakery",
    what: 'Bakery',
    display: 'Food',
    hours: { open: true, opens: '9:00 AM', closes: '6:00 PM' },
    inside: [],
  };
  assert.equal(buildingTitle(shop), "Brekke's Bakery");
  assert.equal(buildingFacts(shop), 'Bakery · 2 floors · 1,240 m² · 1 home · 4 jobs');
  assert.equal(hoursText(shop.hours), 'Open till 6:00 PM · from 9:00 AM');
  assert.equal(hoursText({ open: false, opens: '9:00 AM', closes: '6:00 PM' }), 'Shut · open 9:00 AM–6:00 PM');
  assert.equal(hoursText({ open: false, shut: 'Thanksgiving' }), 'Shut today (Thanksgiving)');
  assert.equal(hoursText(undefined), null);
});

test('given a house or an older server, then a building is called what it is and its number', () => {
  assert.equal(buildingTitle({ building: 3, kind: 'House' }), 'House 3');
  assert.equal(buildingTitle({ building: 3, kind: 'PetrolStation', name: 'Gas' }), 'Gas');
  assert.equal(buildingTitle({ building: 3 }), 'Building 3');
  assert.equal(buildingFacts({ town: 'a', building: 3, kind: 'House', floors: 1, homes: 2, inside: [] }), '1 floor · 2 homes');
});

test("given a long day, then all of it is listed, each place to click", () => {
  const entry = (status: DayEntry['status'], i: number, place?: DayEntry['place']): DayEntry => ({ at: i, time: `${i}:00`, tomorrow: false, what: `Shop: ${i}`, mode: null, status, note: null, place });
  const day: DayView = {
    who: 'Worker',
    rule: '',
    decides: '',
    entries: [
      ...Array.from({ length: 8 }, (_, i) => entry('done', i, { building: i, name: `Shop ${i}` })),
      entry('now', 8, { gate: 0 }),
      ...Array.from({ length: 7 }, (_, i) => entry(i === 0 ? 'next' : 'later', 9 + i, i === 2 ? { market: true } : { building: 20 + i })),
    ],
  };
  const all = dayLines(day);
  assert.equal(all.length, 16, 'every entry');
  assert.equal(all[0].building, 0, 'a place to open');
  assert.equal(all[8].building, null, 'a gate: nothing to open');
  assert.equal(all[11].building, null, 'the market: nothing to open');
  assert.equal(all[12].building, 23);
});

const economy: TownEconomy = {
  priceIndex: 101.24,
  householdMoney: 4310,
  shops: 33,
  emptyShelves: 0,
  ordersWaiting: 1,
  ordersOnVans: 2,
  today: { wages: 384_628, sales: 12_400, purchases: 512, wentWithout: 3, deliveries: 4, taxes: 42_799 },
  yesterday: null,
};

test('given sums of money, then each is said in a few characters', () => {
  assert.deepEqual([0, 6.83, 940, 4310, 12_400, 99_960, 999_600, -19_589].map(dollars), ['$0', '$6.83', '$940', '$4,310', '$12.4k', '$100k', '$1.0M', '-$19.6k']);
});

test("given a town's economy, then its figures are listed against yesterday's, if there was one", () => {
  assert.equal(economyText(economy), 'Prices 101.2 · middle household $4,310 · 1 order waiting, 2 on vans');
  assert.match(economyText({ ...economy, emptyShelves: 2 }), /2 of 33 shops sold out$/);
  assert.deepEqual(economyRows(economy)[1], { label: 'Shop sales', now: '$12.4k', before: null });
  const second = { ...economy, yesterday: { ...economy.today, sales: 74_176, wentWithout: 0 } };
  assert.equal(economyRows(second)[1].before, '$74.2k');
  assert.equal(economyRows(second)[3].before, '0');
});

test("given a shop's books, then its sales, prices and shelves are said; anywhere else, nothing", () => {
  const shop = { payroll: 600, price: 6.7, againstTown: 2.4, stock: 60, fullShelf: 240, onOrder: 180, salesToday: 412, salesYesterday: 1930, draw: 1, local: true };
  assert.deepEqual(shopLines(shop), ['Sales $412 today, $1,930 yesterday', "Prices 2% above the town's average", 'Shelves 25% full, more on the way from a workshop in town']);
  assert.deepEqual(shopLines({ ...shop, againstTown: -0.3, stock: 0, onOrder: 0 }).slice(1), ["Prices about the town's average", 'Shelves empty']);
  assert.deepEqual(shopLines({ payroll: 900 }), []);
  assert.deepEqual(shopLines(undefined), []);
});
