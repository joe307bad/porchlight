// A made-up county with no server, for ?mock=1 (and the perf test): seven towns of grid streets, buildings, parks,
// roundabouts, highways and a railway, and their traffic, as busy as `busy` says (1: every town at the sim's most
// slots, 900 cars and 1,200 people; 2: twice that). The traffic goes out as real positions frames (protocol.ts), so
// the page decodes, smooths and draws exactly as it would from a server. The JSON routes answer with plausible
// shapes of the docs' types. Everything is drawn from a seed, so the worker (the feed) and the page (the routes) agree
// on the towns without talking.

import type { CountyMap, RailMap, Town } from './api.ts';
import { KEPT, writePositions, type PlayerRecord, type RoomsFrame } from './protocol.ts';

function rng(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const SIZE = 256;
const BLOCK = 16;
const MAIN = 64;
const PLACES: { name: string; x0: number; y0: number; mine?: boolean }[] = [
  { name: 'Porchlight', x0: 384, y0: 384 },
  { name: 'Lanternport', x0: 768, y0: 384 },
  { name: 'Ember Crossing', x0: 384, y0: 768 },
  { name: 'Juniper Falls', x0: 0, y0: 384 },
  { name: 'Hollow Brook', x0: 0, y0: 0, mine: true },
  { name: 'Wrenfield', x0: 384, y0: 0, mine: true },
  { name: 'Marigold', x0: 768, y0: 0, mine: true },
];
const STREET_WORDS = ['Elm', 'Oak', 'Maple', 'Cedar', 'Birch', 'Willow', 'Ash', 'Pine', 'Hazel', 'Rowan', 'Alder', 'Linden', 'Chestnut', 'Holly', 'Juniper'];
const keyOf = (i: number) => `seed=${PLACES[i].name.toLowerCase().replace(/ /g, '-')}&width=${SIZE}&height=${SIZE}`;

let countyCache: CountyMap | null = null;

export function mockCounty(): CountyMap {
  if (countyCache) return countyCache;
  const towns: Town[] = PLACES.map((p, ti) => {
    const r = rng(ti * 7919 + 1);
    const roads: number[][] = [];
    const roadNames: string[] = [];
    const lines: number[] = [];
    for (let v = BLOCK / 2; v < SIZE; v += BLOCK) lines.push(v);
    lines.forEach((v, n) => {
      const main = Math.abs(v - SIZE / 2) < BLOCK / 2 + 0.1 || (v - BLOCK / 2) % MAIN === 0;
      roads.push([main ? 0 : 1, main ? 1.6 : 1.0, v, 2, v, SIZE - 2]);
      roadNames.push(`${STREET_WORDS[n % STREET_WORDS.length]} ${main ? 'Avenue' : 'Street'}`);
      roads.push([main ? 0 : 1, main ? 1.6 : 1.0, 2, v, SIZE - 2, v]);
      roadNames.push(`${STREET_WORDS[(n + 7) % STREET_WORDS.length]} ${main ? 'Road' : 'Lane'}`);
    });
    // A winding path through the middle.
    const path = [2, 2, 40, 30];
    for (let k = 0; k < 10; k++) path.push(40 + k * 20, 30 + Math.sin(k) * 14 + k * 18);
    roads.push(path);
    roadNames.push('');
    const buildings: number[][] = [];
    const parks: { at: [number, number]; rings: number[][] }[] = [];
    for (let bx = 0; bx + 1 < lines.length; bx++)
      for (let by = 0; by + 1 < lines.length; by++) {
        const x0 = lines[bx] + 1.2, y0 = lines[by] + 1.2, x1 = lines[bx + 1] - 1.2, y1 = lines[by + 1] - 1.2;
        const cx = (x0 + x1) / 2 - SIZE / 2, cy = (y0 + y1) / 2 - SIZE / 2;
        const d = Math.hypot(cx, cy) / (SIZE / 2);
        if (r() < 0.06) {
          parks.push({
            at: [(x0 + x1) / 2, (y0 + y1) / 2],
            rings: [
              [x0, y0, x1, y0, x1, y1, x0, y1],
              [x0 + 5, y0 + 5, x0 + 5, y0 + 8, x0 + 8, y0 + 8, x0 + 8, y0 + 5],
            ],
          });
          continue;
        }
        const lot = d < 0.3 ? 3.5 : 4.5;
        for (let lx = x0; lx + lot <= x1 + 0.01; lx += lot)
          for (let ly = y0; ly + lot <= y1 + 0.01; ly += lot) {
            if (lx > x0 && lx + lot < x1 && ly > y0 && ly + lot < y1 && r() < 0.6) continue; // a back garden
            const zone = d < 0.25 ? (r() < 0.5 ? 2 : 3) : d < 0.45 ? (r() < 0.4 ? 1 : 0) : d > 0.85 && r() < 0.3 ? 4 : r() < 0.04 ? 5 : 0;
            const kind = zone === 5 ? 3 + Math.floor(r() * 7) : zone === 2 ? (r() < 0.1 ? 6 : 1) : zone === 4 ? 2 : 0;
            const homes = zone === 0 ? 1 : zone === 1 ? 3 : 0;
            const jobs = zone >= 1 && zone <= 4 ? 2 + Math.floor(r() * 10) : zone === 5 ? 8 : 0;
            buildings.push([zone, +(lx + 0.2).toFixed(1), +(ly + 0.2).toFixed(1), +(lx + lot - 0.2).toFixed(1), +(ly + lot - 0.2).toFixed(1), homes, jobs, kind]);
          }
      }
    const roundabouts = [[lines[8], lines[8], 3]];
    const homes = buildings.reduce((n, b) => n + b[5], 0);
    const jobs = buildings.reduce((n, b) => n + b[6], 0);
    return {
      key: keyOf(ti),
      name: p.name,
      x0: p.x0,
      y0: p.y0,
      width: SIZE,
      height: SIZE,
      private: !!p.mine,
      roads,
      roadNames,
      zoning: { homes, residents: homes * 2, workers: Math.round(homes * 1.2), jobs },
      buildings,
      parks,
      roundabouts,
    };
  });
  const mid = (i: number) => [PLACES[i].x0 + SIZE / 2, PLACES[i].y0 + SIZE / 2];
  const highways = [
    [PLACES[3].x0 + SIZE, mid(3)[1] + 8, PLACES[0].x0, mid(0)[1] + 8],
    [PLACES[0].x0 + SIZE, mid(0)[1] + 8, PLACES[1].x0, mid(1)[1] + 8],
    [mid(0)[0] + 8, PLACES[0].y0 + SIZE, mid(2)[0] + 8, PLACES[2].y0],
    [mid(0)[0] + 8, PLACES[0].y0, mid(0)[0] + 8, PLACES[5].y0 + SIZE],
    [PLACES[4].x0 + SIZE, mid(4)[1] + 8, PLACES[5].x0, mid(5)[1] + 8],
    [PLACES[5].x0 + SIZE, mid(5)[1] + 8, PLACES[6].x0, mid(6)[1] + 8],
  ];
  // The County Loop: round the four towns, a little outside them.
  const pts: number[] = [];
  const cx = 512 + 128, cy = 640, rx = 560, ry = 330;
  for (let k = 0; k < 96; k++) {
    const a = (k / 96) * Math.PI * 2;
    pts.push(+(cx + Math.cos(a) * rx).toFixed(1), +(cy + Math.sin(a) * ry).toFixed(1));
  }
  const at = [0];
  for (let i = 2; i < pts.length; i += 2) at.push(at[at.length - 1] + Math.hypot(pts[i] - pts[i - 2], pts[i + 1] - pts[i - 1]));
  const length = at[at.length - 1] + Math.hypot(pts[0] - pts[pts.length - 2], pts[1] - pts[pts.length - 1]);
  pts.push(pts[0], pts[1]);
  at.push(length);
  // Round the loop in 216 s, then 24 s standing at the station (the real timetable's DWELL is 22 s), eased in and out.
  const lap = 240;
  const DWELL = 24;
  const station = at[24];
  const s = Array.from({ length: lap }, (_, k) => {
    if (k < DWELL) return station;
    const f = (k - DWELL) / (lap - DWELL);
    return (station + (f - Math.sin(f * 2 * Math.PI) / (2 * Math.PI)) * length) % length;
  });
  const rail: RailMap = {
    length,
    points: pts,
    at,
    stations: [{ name: 'Porchlight Central', town: keyOf(0), at: [pts[48], pts[49]], box: [pts[48] - 10, pts[49] - 3, 20, 6] }],
    trains: [
      { name: 'Clockwise', dir: 1, lap, s },
      { name: 'Anticlockwise', dir: -1, lap, offset: lap / 2, s: s.map((v) => (((2 * station - v) % length) + length) % length) },
    ],
  };
  countyCache = {
    towns,
    spaces: [{ kind: 'junction', x0: 448, y0: 272, width: 128, height: 96 }],
    highways,
    rail,
    homeRail: null,
    sim: true,
  };
  return countyCache;
}

// --- Traffic --------------------------------------------------------------------------------------------------

const CAR_KINDS = 'rrrrrrcccttvbgpppp';
const PERSON_KINDS = 'wwwwsshhcm';

class TownTraffic {
  readonly cars: Float32Array;
  readonly people: Float32Array;
  private readonly carDir: Uint8Array;
  private readonly carWait: Float32Array;
  private readonly carCruise: Float32Array;
  private readonly personDir: Uint8Array;
  private readonly r: () => number;

  constructor(seed: number, nCars: number, nPeople: number) {
    this.r = rng(seed);
    this.cars = new Float32Array(nCars * 4);
    this.people = new Float32Array(nPeople * 4);
    this.carDir = new Uint8Array(nCars);
    this.carWait = new Float32Array(nCars);
    this.carCruise = new Float32Array(nCars);
    this.personDir = new Uint8Array(nPeople);
    for (let i = 0; i < nCars; i++) this.place(this.cars, this.carDir, i, false);
    for (let i = 0; i < nPeople; i++) this.place(this.people, this.personDir, i, true);
    for (let i = 0; i < nCars; i++) this.carCruise[i] = 2 + this.r() * 3.5;
  }

  /** Somewhere on a street, or (one in seven) hidden: an empty slot. */
  private place(a: Float32Array, dirs: Uint8Array, i: number, person: boolean): void {
    if (this.r() < 0.14) {
      a[i * 4] = NaN;
      return;
    }
    const line = BLOCK / 2 + BLOCK * Math.floor(this.r() * (SIZE / BLOCK));
    const along = 4 + this.r() * (SIZE - 8);
    const d = Math.floor(this.r() * 4);
    dirs[i] = d;
    const side = person ? 1.1 : 0.4;
    // Keep to the right of the street's middle, for the way it's going.
    if (d % 2 === 0) {
      a[i * 4] = along;
      a[i * 4 + 1] = line + (d === 0 ? side : -side);
    } else {
      a[i * 4] = line + (d === 1 ? -side : side);
      a[i * 4 + 1] = along;
    }
    a[i * 4 + 3] = person ? 0.8 + this.r() * 0.6 : 2 + this.r() * 3;
  }

  step(dt: number): void {
    this.move(this.cars, this.carDir, dt, false);
    this.move(this.people, this.personDir, dt, true);
  }

  private move(a: Float32Array, dirs: Uint8Array, dt: number, person: boolean): void {
    const n = a.length / 4;
    const r = this.r;
    for (let i = 0; i < n; i++) {
      const o = i * 4;
      if (Number.isNaN(a[o])) {
        if (r() < 0.002) this.place(a, dirs, i, person);
        continue;
      }
      if (r() < 0.0008) {
        a[o] = NaN; // parked and put away, or indoors: the slot empties
        continue;
      }
      let speed = a[o + 3];
      if (!person) {
        // Now and then a car waits at a junction (red, a stop sign), then sets off again.
        if (this.carWait[i] > 0) {
          this.carWait[i] -= dt;
          speed = Math.max(0, speed - 6 * dt);
        } else {
          speed = Math.min(this.carCruise[i], speed + 2 * dt);
          if (r() < 0.002) this.carWait[i] = 2 + r() * 8;
        }
        a[o + 3] = speed;
      }
      const d = dirs[i];
      const dx = d === 0 ? 1 : d === 2 ? -1 : 0;
      const dy = d === 1 ? 1 : d === 3 ? -1 : 0;
      const step = speed * dt;
      let x = a[o] + dx * step;
      let y = a[o + 1] + dy * step;
      // Past a crossing: sometimes turn (onto the crossing street, on its right side).
      const along = dx !== 0 ? x : y;
      const was = dx !== 0 ? a[o] : a[o + 1];
      const cross = Math.floor((was - BLOCK / 2) / BLOCK) !== Math.floor((along - BLOCK / 2) / BLOCK);
      if (cross && r() < 0.3) {
        const snap = (v: number) => BLOCK / 2 + BLOCK * Math.round((v - BLOCK / 2) / BLOCK);
        const ix = snap(x);
        const iy = snap(y);
        const nd = (d + (r() < 0.5 ? 1 : 3)) % 4;
        const side = person ? 1.1 : 0.4;
        if (nd % 2 === 0) {
          x = ix;
          y = iy + (nd === 0 ? side : -side);
        } else {
          x = ix + (nd === 1 ? -side : side);
          y = iy;
        }
        dirs[i] = nd;
      }
      if (x < 3 || x > SIZE - 3 || y < 3 || y > SIZE - 3) {
        dirs[i] = (d + 2) % 4;
        x = Math.max(3, Math.min(SIZE - 3, x));
        y = Math.max(3, Math.min(SIZE - 3, y));
      }
      a[o] = x;
      a[o + 1] = y;
      const fd = dirs[i];
      const fx = fd === 0 ? 1 : fd === 2 ? -1 : 0;
      const fy = fd === 1 ? 1 : fd === 3 ? -1 : 0;
      // A car faces (cos h, sin h); a person (sin h, cos h).
      a[o + 2] = person ? Math.atan2(fx, fy) : Math.atan2(fy, fx);
    }
  }
}

export class MockTraffic {
  private readonly towns: TownTraffic[];
  private focused: Set<string> | null = null;
  private ticks = 0;
  private walk = 0;

  constructor(busy: number) {
    const c = mockCounty();
    this.towns = c.towns.map((_, i) => new TownTraffic(i * 104729 + 7, Math.round(900 * busy), Math.round(1200 * busy)));
  }

  rooms(): RoomsFrame {
    const c = mockCounty();
    return {
      feed: 'mock-feed',
      rooms: c.towns.map((t, i) => ({
        id: i + 1,
        key: t.key,
        name: t.name,
        ox: t.x0,
        oy: t.y0,
        host: -1,
        players:
          i === 0
            ? [
                { sid: 'mock-a', id: 'char-ada', name: 'Ada', look: 'people/casual-03' },
                { sid: 'mock-b', id: 'char-bo', name: 'Bo', look: 'people/casual-07' },
                { sid: 'mock-c', id: 'char-cy', name: 'Cy', look: 'people/casual-01' },
              ]
            : [],
      })),
    };
  }

  focus(towns: string[] | null): void {
    this.focused = towns ? new Set(towns) : null;
  }

  tick(dt: number): Uint8Array {
    dt = Math.min(0.5, dt);
    this.ticks++;
    this.walk += dt;
    const c = mockCounty();
    const full = this.ticks % 10 === 0;
    for (const t of this.towns) t.step(dt);
    const w = this.walk;
    const ada: PlayerRecord = { x: 128 + Math.cos(w * 0.1) * 30, z: 128 + Math.sin(w * 0.1) * 30, y: 0, yaw: w * 0.1 + Math.PI, anim: 1, car: 0, ride: -1 };
    const bo: PlayerRecord = { x: 72 + ((w * 4) % 112), z: 104.4, y: 0, yaw: Math.PI / 2, anim: 4, car: 3, ride: -1 };
    const cy: PlayerRecord = { ...bo, x: bo.x - 0.3, anim: 5, car: 0, ride: 1 };
    return writePositions(
      Date.now(),
      this.towns.map((t, i) => {
        const players = i === 0 ? [ada, bo, cy] : [];
        const quiet = this.focused !== null && !this.focused.has(c.towns[i].key) && !full;
        return quiet ? { id: i + 1, age: KEPT, players } : { id: i + 1, age: 20, players, cars: t.cars, people: t.people };
      }),
    );
  }
}

// --- The routes ------------------------------------------------------------------------------------------------

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });
const FIRST = ['Ada', 'Bo', 'Cy', 'Dee', 'Eli', 'Fay', 'Gus', 'Hal', 'Ivy', 'Jo', 'Kit', 'Lou', 'May', 'Ned', 'Oda', 'Pip'];
const LAST = ['Brekke', 'Calloway', 'Dunmore', 'Easton', 'Fairweather', 'Grieve', 'Holt', 'Ingram'];
const nameOf = (id: number) => `${FIRST[id % FIRST.length]} ${LAST[(id * 7) % LAST.length]}`;
const clockText = (ms: number) => new Date(ms).toLocaleTimeString('en-US', { timeZone: 'America/New_York', hour: 'numeric', minute: '2-digit' });

export async function mockRoute(path: string, init: RequestInit | undefined, busy: number): Promise<Response> {
  const url = new URL(path, 'http://mock');
  const q = url.searchParams;
  const c = mockCounty();
  const town = c.towns.find((t) => t.key === q.get('town'));
  const now = Date.now();
  await new Promise((r) => setTimeout(r, 30));
  switch (url.pathname) {
    case '/auth/me':
      return json({ name: 'Mock', email: null, admin: false });
    case '/mp/traffic/county':
      return json(c);
    case '/mp/edit/towns':
      return json([]);
    case '/mp/goto':
      if (init?.method === 'POST') return json({ ok: true });
      return json({ playing: [{ id: 'char-ada', name: 'Ada', town: c.towns[0].key }] });
  }
  if (!town) return json({ error: 'The simulation isn\'t running that town.' }, 404);
  const ti = c.towns.indexOf(town);
  const nCars = Math.round(900 * busy), nPeople = Math.round(1200 * busy);
  switch (url.pathname) {
    case '/mp/sim/life': {
      const r = rng(ti + Math.floor(now / 5000));
      const inside: [number, number][] = [];
      (town.buildings ?? []).forEach((_, i) => r() < 0.4 && inside.push([i, 1 + Math.floor(r() * (r() < 0.1 ? 60 : 6))]));
      const byHour = Array.from({ length: 24 }, (_, h) => {
        const peak = Math.exp(-((h - 8) ** 2) / 4) + Math.exp(-((h - 17.5) ** 2) / 5) + 0.15;
        return [Math.round(peak * 80 * busy), Math.round(peak * 140 * busy), Math.round(peak * 20 * busy)];
      });
      const day = Math.floor(now / 86_400_000);
      const calendar = Array.from({ length: 8 }, (_, k) => {
        const d = new Date((day + k) * 86_400_000);
        const dow = d.getUTCDay();
        const weekend = dow === 0 || dow === 6;
        const market = dow === 6 || dow === 3;
        const events = [...(market ? ['Market day, 9 AM to 12 PM'] : []), ...(!weekend ? ['School, 8 AM to 3 PM'] : []), ...(dow === 2 ? [`Bins: ${40 + ti} stops`] : [])];
        return { day: day + k, name: d.toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long', timeZone: 'UTC' }), weekend, holiday: null, school: !weekend, market, events };
      });
      return json({
        town: town.key,
        clock: now,
        time: clockText(now),
        inside,
        offMap: [12, 4, 9],
        gates: [[0, 136], [256, 136], [136, 256]],
        stops: [[100, 104], [168, 136]],
        summary: {
          clock: clockText(now), people: 4200 * busy, out: Math.round(nPeople * 0.86 + nCars * 0.7), cars: Math.round(nCars * 0.86),
          trips: { started: 5400, finished: 5100, failed: 12 }, byHour, meanTrip: [420, 300, 900], parking: [380, 900], busiestRoads: [[2, 900], [9, 700]],
          waits: [], problems: 3, gridlockBroken: 0, mainCrossings: 40, hunts: 22,
          population: [['Worker', 2000, 400, 1200, 100, 100, 180, 20, 0, 1400], ['Student', 900, 100, 700, 20, 60, 0, 20, 0, 0]],
        },
        kinds: { cars: Array.from({ length: nCars }, (_, i) => CAR_KINDS[i % CAR_KINDS.length]).join(''), people: Array.from({ length: nPeople }, (_, i) => PERSON_KINDS[i % PERSON_KINDS.length]).join('') },
        calendar,
        market: calendar[0].market ? { stalls: 24, up: 19, open: true, hours: '9 AM to 12 PM', people: 140, at: [128, 128] } : { stalls: 24, up: 0, open: false, hours: null, people: 0, at: [128, 128] },
      });
    }
    case '/mp/sim/building': {
      const i = Number(q.get('i'));
      const b = town.buildings?.[i];
      if (!b) return json({ error: 'No such building.' }, 404);
      const shop = b[0] === 2;
      return json({
        town: town.key, building: i, kind: shop ? 'Shop' : b[0] === 5 ? 'School' : 'House', zone: ['Residential', 'MixedUse', 'Retail', 'Office', 'Industrial', 'Civic'][b[0]],
        floors: 2, area: Math.round((b[3] - b[1]) * (b[4] - b[2]) * 32), homes: b[5], jobs: b[6],
        ...(shop ? { name: `${LAST[i % LAST.length]}'s Bakery`, what: 'Bakery', trade: 'Baker', display: 'Bread', sign: { words: `${LAST[i % LAST.length]}'s`, shape: 'Oval', edge: 'Gilt', mount: 'Fascia', font: 'Serif', board: '#2d4a3e', ink: '#f2e6c8', slogan: 'Fresh every morning' }, hours: { open: true, opens: '7:00 AM', closes: '6:00 PM' } } : {}),
        residents: b[5] ? [{ id: i * 3, name: nameOf(i * 3), kind: 'Worker' }, { id: i * 3 + 1, name: nameOf(i * 3 + 1), kind: 'Student' }] : [],
        residentCount: b[5] ? 2 : 0,
        staff: b[6] ? [{ id: i * 5, name: nameOf(i * 5), kind: 'CommuterIn' }] : [],
        staffCount: b[6] ? b[6] : 0,
        inside: [{ id: i * 3, kind: 'Worker', next: '5:30 PM', to: 'Home', purpose: 'Home' }, { id: i * 3 + 1, kind: 'AtHome', next: null, to: null, purpose: null }],
      });
    }
    case '/mp/sim/focus': {
      const kind = q.get('kind') === 'car' ? 'car' : 'person';
      const id = Number(q.get('id') ?? q.get('slot'));
      const slot = Number(q.get('slot') ?? q.get('id'));
      if (q.get('brief')) return json({ town: town.key, id, line: kind === 'car' ? `${nameOf(id)}'s car · Going to work, by car · trip 1 of 3 today` : `${nameOf(id)} · Out on errands · trip 2 of 4 today` });
      const at: [number, number] = [128, 128];
      return json({
        town: town.key, kind, id, clock: now, time: clockText(now),
        who: kind === 'car' ? 'A car' : 'Works, and lives in town', household: kind === 'person' ? '34, an adult, in a household of 4 (a family with two children)' : null,
        name: nameOf(id), ownerName: kind === 'car' ? nameOf(id) : null, doing: kind === 'car' ? 'Driving to work on Elm Street' : 'Walking to the shops',
        car: kind === 'person' ? id : undefined, owner: kind === 'car' ? id : undefined, bus: -1, van: -1, service: null, state: 'Driving',
        drawn: kind, slot, at,
        tree: [{ q: 'Is it a school day?', a: 'Yes, Tuesday', yes: true }],
        queue: [{ at: null, time: null, what: 'Drive to work', now: true }, { at: now + 40_000, time: clockText(now + 40_000), what: 'Turn left onto Oak Lane', now: false }, { at: now + 300_000, time: clockText(now + 300_000), what: 'Park on Maple Street', now: false }],
        path: [[128, 104.4], [160, 104.4], [160, 136], [200, 136]], dest: [200, 136],
        day: { who: 'A worker', rule: 'Works 9 to 5', decides: 'Home at 5:30 PM, unless it rains.', entries: [
          { at: now - 3.6e6, time: clockText(now - 3.6e6), tomorrow: false, what: 'At home', mode: null, status: 'start', note: null, place: { building: 3, name: 'House 3' } },
          { at: now - 1.8e6, time: clockText(now - 1.8e6), tomorrow: false, what: 'To the bakery', mode: 'walking', status: 'done', note: null, place: { building: 20, name: "Holt's Bakery" } },
          { at: now, time: clockText(now), tomorrow: false, what: 'To work', mode: 'driving', status: 'now', note: null, place: { building: 40 } },
          { at: now + 3.6e6, time: clockText(now + 3.6e6), tomorrow: false, what: 'Home', mode: 'driving', status: 'next', note: null, place: { building: 3 } },
          { at: now + 8.6e7, time: clockText(now + 8.6e7), tomorrow: true, what: 'To work', mode: 'driving', status: 'later', note: null },
        ] },
      });
    }
    case '/mp/sim/signals': {
      const lights = [];
      for (const v of [40, 104, 168, 232])
        for (const u of [40, 104, 168, 232]) {
          const greens: [number, number] = [20_000 + ((u * 37 + v) % 9) * 1000, 18_000];
          lights.push({ node: lights.length, stage: 0, ends: now + ((u * 13 + v * 7) % 18) * 1000, greens, lamps: [[u - 1.2, v - 1.2, 0], [u + 1.2, v + 1.2, 0], [u + 1.2, v - 1.2, 1], [u - 1.2, v + 1.2, 1]] as [number, number, number][] });
        }
      const stops: [number, number, number][] = [];
      if (q.get('stops')) for (const v of [24, 88, 152, 216]) for (const u of [24, 88, 152, 216]) stops.push([u + 1, v + 1.2, (u + v) % 64 === 0 ? 1 : 0]);
      return json({ town: town.key, now, stageMs: 20_000, lights, ...(q.get('stops') ? { stops } : {}) });
    }
    case '/mp/sim/congestion': {
      const ago = Number(q.get('ago') ?? 0);
      const hours = Array.from({ length: 24 }, (_, k) => {
        const from = Math.floor(now / 3.6e6) * 3.6e6 - (23 - k) * 3.6e6;
        const h = new Date(from).getUTCHours() - 5;
        const hh = (h + 24) % 24;
        const peak = Math.exp(-((hh - 8) ** 2) / 3) + Math.exp(-((hh - 17) ** 2) / 3);
        return { from, time: clockText(from), cars: Math.round(800 * peak + 100), hold: Math.round(9000 * peak + 300) };
      });
      const roads = town.roads ?? [];
      const streets = [3, 8, 12, 17, 22, 5].map((road, n) => ({ road, name: town.roadNames?.[road] || undefined, stretch: `${town.roadNames?.[road]}, Elm Street to Oak Lane`, kind: roads[road]?.[0] ?? 1, cars: 200 - n * 20, hold: Math.round((hours[23 - ago].hold / 4) / (n + 1)), mean: 12 - n, points: roads[road]?.slice(2) ?? [] }));
      return json({ town: town.key, ago, hours, streets });
    }
    case '/mp/sim/where':
      return json({ town: town.key, kind: q.get('kind'), i: Number(q.get('i')), hidden: true, x: null, y: null, heading: 0, speed: 0, at: now, about: null });
  }
  return json({ error: 'Not found.' }, 404);
}
