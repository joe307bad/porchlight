// The worked example in the "A company in town" post (docs/startups.md §7): a supplier, its six shops' ready
// orders, two vans, and the routes. A toy town on a 12 × 12 grid of blocks, not a real one; the sums are real.

export interface Order {
  id: string;
  shop: string;
  x: number;
  y: number;
  crates: number;
  ready: string;
}

export type Van = 'van-1' | 'van-2';
export type Pick = Van | 'none';

export const DEPOT = { name: 'Brightwater Provisions', x: 1, y: 6 };

export const ORDERS: Order[] = [
  { id: 'o:51', shop: 'Larch St Grocer', x: 3, y: 2, crates: 14, ready: '06:50' },
  { id: 'o:52', shop: 'Corner Bakery', x: 7, y: 1, crates: 6, ready: '07:05' },
  { id: 'o:53', shop: 'Harbour Deli', x: 11, y: 3, crates: 9, ready: '06:40' },
  { id: 'o:54', shop: 'Market Hall', x: 6, y: 6, crates: 11, ready: '06:55' },
  { id: 'o:55', shop: 'Mill Rd Pharmacy', x: 10, y: 10, crates: 4, ready: '07:10' },
  { id: 'o:56', shop: 'Hilltop Store', x: 3, y: 11, crates: 8, ready: '06:45' },
];

export const VANS: { id: Van; driver: string; colour: string }[] = [
  { id: 'van-1', driver: 'Priya Nkemelu', colour: '#2563eb' },
  { id: 'van-2', driver: 'Tom Hale', colour: '#d97706' },
];

/** Minutes to drive one block, and to unload at a stop. */
export const PER_BLOCK = 1.5;
export const PER_STOP = 4;
/** A van's shift has this long left when the vans leave at 08:00. */
export const SHIFT_LEFT = 90;
export const SHIFT_ENDS = '09:30';
/** Crates a van holds. */
export const CAPACITY = 30;

const byId = new Map(ORDERS.map((o) => [o.id, o]));
export const order = (id: string) => byId.get(id)!;

const blocks = (a: { x: number; y: number }, b: { x: number; y: number }) => Math.abs(a.x - b.x) + Math.abs(a.y - b.y);

/** Stops in the order given, from the depot and back: blocks driven and minutes on the road. */
export function routeMinutes(stops: string[]) {
  if (!stops.length) return { blocks: 0, minutes: 0 };
  let at = { x: DEPOT.x, y: DEPOT.y };
  let b = 0;
  for (const id of stops) {
    const o = order(id);
    b += blocks(at, o);
    at = o;
  }
  b += blocks(at, DEPOT);
  return { blocks: b, minutes: b * PER_BLOCK + stops.length * PER_STOP };
}

/** The product orders a van's stops: nearest first, from the depot. */
export function nearestFirst(ids: string[]): string[] {
  const left = [...ids];
  const out: string[] = [];
  let at = { x: DEPOT.x, y: DEPOT.y };
  while (left.length) {
    left.sort((a, b) => blocks(at, order(a)) - blocks(at, order(b)) || a.localeCompare(b));
    const next = left.shift()!;
    out.push(next);
    at = order(next);
  }
  return out;
}

export type Plan = Record<Van, string[]>;

export const crates = (stops: string[]) => stops.reduce((n, id) => n + order(id).crates, 0);

/** The sim's check on an assign_stops effect: null if accepted, else why not. */
export function refusal(plan: Plan, van: Van): string | null {
  const name = van === 'van-1' ? 'Van 1' : 'Van 2';
  const c = crates(plan[van]);
  if (c > CAPACITY) return `${name} holds ${CAPACITY} crates; this route has ${c}`;
  const { minutes } = routeMinutes(plan[van]);
  if (minutes > SHIFT_LEFT) return `${name}'s shift ends at ${SHIFT_ENDS}; this route takes ${minutes} min`;
  return null;
}

/** The town today: each ready order is the next call for whichever van is next, first come first served. */
export function townPlan(): Plan {
  const queue = [...ORDERS].sort((a, b) => a.ready.localeCompare(b.ready));
  const plan: Plan = { 'van-1': [], 'van-2': [] };
  queue.forEach((o, i) => plan[i % 2 ? 'van-2' : 'van-1'].push(o.id));
  return plan;
}

/** Stockroom's suggestion: split the shops by their angle from the depot, then nearest first. */
export function suggestedPlan(): Record<string, Pick> {
  const angle = (o: Order) => Math.atan2(o.y - DEPOT.y, o.x - DEPOT.x);
  const sorted = [...ORDERS].sort((a, b) => angle(a) - angle(b));
  const half = Math.ceil(sorted.length / 2);
  return Object.fromEntries(sorted.map((o, i) => [o.id, i < half ? 'van-1' : 'van-2']));
}

/** The dispatcher's picks as routes, stops ordered by the product. */
export function planFromPicks(picks: Record<string, Pick>): Plan {
  const of = (v: Van) => nearestFirst(ORDERS.filter((o) => picks[o.id] === v).map((o) => o.id));
  return { 'van-1': of('van-1'), 'van-2': of('van-2') };
}

export function planMinutes(plan: Plan) {
  const a = routeMinutes(plan['van-1']);
  const b = routeMinutes(plan['van-2']);
  return { 'van-1': a, 'van-2': b, total: a.minutes + b.minutes };
}
