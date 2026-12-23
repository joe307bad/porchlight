// Manage's sidebar, end to end in a real (headless) Chromium: the real page,
// against a stand-in server (the routes it asks for, answered here). The towns
// with their people, then who's playing (nobody: no feed here), and nothing else; into a town: collapsible sections as the
// game's sidebar has them (its congestion by street name, then each sort of
// thing out in it), one open at a time, the open one scrolling between the
// headings so none leaves the window; a van clicked (followed, a crumb on), its
// driver by name and back (in its place, never a crumb more); then back along
// the breadcrumbs, each as it was left: the section open, the hour, the van picked.
//
//   npm run test:sidebar
//
// Chromium as for stress.mjs: CHROME_PATH, or Playwright's own.

import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';
import { createServer } from 'vite';

// Each town's buildings: [zone, x0, y0, x1, y1, homes, jobs]; Lanternport's 4th is the whole top half, to hover over.
const town = (key, name, x0, buildings = null) => ({ key, name, x0, y0: 0, width: 64, height: 64, private: false, roads: [[0, 2, 0, 32, 64, 32]], roadNames: ['High Street'], zoning: null, buildings });
const flats = [0, 1, 2, 3].map((k) => (k === 3 ? [0, 0, 0, 64, 31, 12, 0] : [0, 70 + k, 70, 71 + k, 71, 1, 0]));
const county = { sim: true, towns: [town('seed=a', 'Lanternport', 0, flats), town('seed=b', 'Porchlight', 80)], spaces: [], highways: [] };
const summary = (people) => ({ clock: '8:05 AM', people, out: 10, cars: 5, trips: { started: 0, finished: 0, failed: 0 }, byHour: Array.from({ length: 24 }, () => [0, 0, 0]), meanTrip: [0, 0, 0], parking: [0, 1], busiestRoads: [], waits: [], problems: 0, gridlockBroken: 0, mainCrossings: 0, hunts: 0 });
// Porchlight's money, goods and prices; Lanternport's from a server too old to say.
const economyDay = (sales) => ({ wages: 384_628, sales, purchases: 2755, wentWithout: 15, deliveries: 27, taxes: 42_799 });
const economy = { priceIndex: 101.2, householdMoney: 4310, shops: 33, emptyShelves: 1, ordersWaiting: 6, ordersOnVans: 2, today: economyDay(12_400), yesterday: economyDay(74_176) };
// Lanternport: 203 cars (residents', one commuter's: more than the sidebar has room for), a van, two people. Porchlight: one car.
const lives = {
  'seed=a': { town: 'seed=a', clock: 0, time: '8:05 AM', inside: [], offMap: [], gates: [], stops: [], summary: summary(1234), kinds: { cars: `rrv${'r'.repeat(200)}c`, people: 'w-s' } },
  'seed=b': { town: 'seed=b', clock: 0, time: '8:05 AM', inside: [], offMap: [], gates: [], stops: [], summary: { ...summary(5678), economy }, kinds: { cars: 'r', people: '' } },
};
const congestion = (key, ago) => ({
  town: key,
  ago,
  hours: Array.from({ length: 24 }, (_, i) => ({ from: i * 3600_000, time: `${(i % 12) + 1}:00 AM`, cars: 10 + i, hold: 60 * (i + 1) })),
  streets: [{ road: 0, name: 'High Street', stretch: 'High Street, Elm Street to Oak Avenue', kind: 0, cars: 9, hold: 300, mean: 33, points: [0, 32, 64, 32] }],
});
// Who's in each record: a car's id is its record + 20, a person's + 40; the van's driver is person 40.
const focus = (key, kind, id) => ({
  town: key, kind, id, clock: 0, time: '8:05 AM',
  who: kind === 'car' ? 'A van' : 'A worker',
  name: kind === 'person' ? 'Ada Brekke' : undefined, ownerName: kind === 'car' ? 'Ada Brekke' : undefined,
  doing: kind === 'car' ? 'Delivering on High Street' : 'Driving the van',
  owner: kind === 'car' ? 40 : undefined, car: kind === 'person' ? 22 : undefined, van: kind === 'car' ? -1 : undefined, bus: -1,
  drawn: kind, slot: 0, at: [10, 32], tree: [], queue: [{ at: null, time: null, what: 'Back to the depot', now: false }], path: [], dest: null,
  day: { who: 'Worker', rule: '', decides: 'Their plan.', entries: dayOf() },
});
// A long day: seven trips done (the first to the bakery, building 3), one under way, six to come.
const entry = (i, status, place) => ({ at: i * 3600_000, time: `${i}:00 AM`, tomorrow: false, what: `${i === 0 ? "Work: Brekke's Bakery" : `Errand: building ${i}`}`, mode: null, status, note: null, place });
const dayOf = () => [
  ...Array.from({ length: 7 }, (_, i) => entry(i, 'done', i === 0 ? { building: 3, name: "Brekke's Bakery" } : { building: 10 + i })),
  entry(7, 'now', { gate: 0 }),
  ...Array.from({ length: 6 }, (_, i) => entry(8 + i, i === 0 ? 'next' : 'later', { building: 20 + i })),
];
// The bakery: its name, sign, hours, staff (Ada and one more), a resident, nobody in.
const bakery = {
  town: 'seed=a', building: 3, kind: 'Shop', zone: 'Retail', floors: 2, area: 640, homes: 1, jobs: 4,
  name: "Brekke's Bakery", what: 'Bakery', trade: 'Bakery', display: 'Food', named: false,
  sign: { words: "BREKKE'S", shape: 'Arch', edge: 'Bulbs', mount: 'Bracket', font: 'Lobster', board: '#1f3b2d', ink: '#f2e3c2', slogan: 'Fresh bread daily' },
  hours: { open: true, opens: '7:00 AM', closes: '6:00 PM' },
  staff: [{ id: 40, name: 'Ada Brekke', kind: 'Worker' }, { id: 41, name: 'Cy Lowe', kind: 'CommuterIn' }], staffCount: 2,
  residents: [{ id: 44, name: 'Dot Hahn', kind: 'AtHome' }], residentCount: 1,
  business: { payroll: 580, price: 6.7, againstTown: 2, stock: 60, fullShelf: 240, onOrder: 180, salesToday: 412, salesYesterday: 1930, draw: 1.1, local: true },
  inside: [],
};

const root = fileURLToPath(new URL('..', import.meta.url));
const server = await createServer({ root, configFile: fileURLToPath(new URL('../vite.config.ts', import.meta.url)), server: { port: 0, host: '127.0.0.1', proxy: {} }, logLevel: 'error' });
await server.listen();
const base = server.resolvedUrls.local[0];
const browser = await chromium.launch({ executablePath: process.env.CHROME_PATH || undefined });
let failed = false;
const check = (ok, what) => {
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`);
  if (!ok) failed = true;
};
try {
  const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
  page.on('pageerror', (e) => {
    console.error('page error:', e);
    failed = true;
  });
  const asked = [];
  const json = (route, body, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
  // Everything else: nothing to say. First: the last route added wins.
  await page.route(/\/(mp|auth)\//, (r) => json(r, { error: 'Not here.' }, 404));
  await page.route('**/auth/me', (r) => json(r, { name: 'Tester' }));
  await page.route('**/mp/traffic/county', (r) => json(r, county));
  await page.route('**/mp/sim/life?*', (r) => json(r, lives[new URL(r.request().url()).searchParams.get('town')]));
  await page.route('**/mp/sim/congestion?*', (r) => {
    const q = new URL(r.request().url()).searchParams;
    asked.push(`congestion ${q.get('town')} ${q.get('ago')}`);
    return json(r, congestion(q.get('town'), Number(q.get('ago'))));
  });
  await page.route('**/mp/sim/focus?*', (r) => {
    const q = new URL(r.request().url()).searchParams;
    const kind = q.get('kind');
    const id = q.has('id') ? Number(q.get('id')) : Number(q.get('slot')) + (kind === 'car' ? 20 : 40);
    if (q.has('brief')) return json(r, { line: `${kind === 'car' ? 'Car' : 'Person'} ${id}: out and about` });
    return json(r, focus(q.get('town'), kind, id));
  });
  await page.route('**/mp/sim/building?*', (r) => {
    const q = new URL(r.request().url()).searchParams;
    asked.push(`building ${q.get('town')} ${q.get('i')}`);
    return json(r, Number(q.get('i')) === 3 ? bakery : { town: q.get('town'), building: Number(q.get('i')), kind: 'House', floors: 1, homes: 1, inside: [] });
  });
  await page.goto(`${base}manage/`);
  const panel = page.locator('.panel-body');
  const crumbs = () => page.locator('.crumbs li').allTextContents().then((t) => t.join(' › '));

  // The county: the towns, each with its people, then who's playing, and nothing else.
  await page.waitForFunction(() => document.querySelector('[aria-label="Towns"]')?.textContent?.includes('1,234'));
  const rows = await page.locator('[aria-label="Towns"] li').allTextContents();
  check(rows.join(' | ') === 'Lanternport1,234 | Porchlight5,678', `the towns, each with its people (${rows.join(' | ')})`);
  const h2s = await panel.locator('h2').allTextContents();
  check(h2s.join(' | ') === 'Players' && (await panel.textContent()).includes("Nobody's playing right now."), `then the players: nobody, with no feed (${h2s.join(' | ')})`);
  check((await crumbs()) === 'County', 'and nothing else: no layers or kinds');

  // Into Lanternport: a heading a section, as the game's sidebar has them, all shut till one's opened.
  const heads = () => page.locator('.sb-section-head').allTextContents().then((t) => t.map((x) => x.replace('›', '').trim()).join(' | '));
  const expanded = () => page.locator('.sb-section-head[aria-expanded="true"]').allTextContents().then((t) => t.map((x) => x.replace('›', '').trim()));
  const head = (name) => page.locator('.sb-section-head', { hasText: new RegExp(`^${name}`) });
  await page.locator('[aria-label="Towns"]').getByRole('button', { name: /^Lanternport/ }).click();
  await head('Congestion').waitFor();
  await head('Cars').filter({ hasText: '203' }).waitFor();
  check((await crumbs()) === 'County › Lanternport', 'a town is a crumb on');
  check((await heads()) === 'Congestion | Cars203 | Vans1 | People2', `a heading for its congestion, then each sort out now, with how many (${await heads()})`);
  check((await expanded()).length === 0 && (await page.locator('.congestion').count()) === 0, 'every section shut, the congestion too');
  await head('Congestion').click();
  await page.locator('[aria-label="Most congested streets"] li').first().waitFor();
  check((await expanded()).join() === 'Congestion', 'its congestion opened');
  const worst = await page.locator('[aria-label="Most congested streets"] li').first().textContent();
  const between = await page.locator('[aria-label="Most congested streets"] li .between').first().textContent();
  check(worst.startsWith('1. High Street') && between === 'Elm Street to Oak Avenue', `its most congested road by name, the streets at its ends under it (${worst})`);

  // Cars opened: the congestion closes; the list scrolls between the headings, which all stay in the window.
  await page.locator('.congestion .bar').nth(20).click();
  await page.waitForFunction(() => document.querySelector('.congestion .bar:nth-child(21)')?.classList.contains('on'));
  check(asked.includes('congestion seed=a 3'), 'an hour picked: its congestion asked for');
  await head('Cars').click();
  await page.waitForFunction(() => document.querySelector('[role="region"][aria-label="Cars"]')?.textContent?.includes('Car 20: out and about'));
  check((await expanded()).join() === 'Cars203' && (await page.locator('.congestion').count()) === 0, 'Cars open, and the congestion closed: one at a time');
  const fit = () =>
    page.evaluate(() => {
      const body = document.querySelector('.panel-body');
      const open = document.querySelector('.sb-section.open .sb-section-body');
      const box = body.getBoundingClientRect();
      const heads = [...document.querySelectorAll('.sb-section-head')].map((h) => h.getBoundingClientRect());
      return {
        inside: heads.every((h) => h.top >= box.top - 0.5 && h.bottom <= Math.min(box.bottom, innerHeight) + 0.5),
        scrolls: open ? open.scrollHeight > open.clientHeight + 4 : false,
        panelStill: body.scrollHeight <= body.clientHeight + 1 && document.scrollingElement.scrollHeight <= innerHeight + 1,
      };
    });
  let f = await fit();
  check(f.scrolls && f.panelStill, `the open list scrolls on its own, the sidebar doesn't (${JSON.stringify(f)})`);
  check(f.inside, 'every heading in the window, above and below the open one');
  await page.locator('.sb-section.open .sb-section-body').evaluate((e) => e.scrollTo(0, e.scrollHeight));
  await page.locator('.sb-section.open .sb-section-body').hover();
  await page.mouse.wheel(0, 2000);
  f = await fit();
  check(f.inside && f.panelStill, `scrolled to its end: the headings still where they were (${JSON.stringify(f)})`);
  await head('Cars').click();
  check((await expanded()).length === 0 && (await heads()) === 'Congestion | Cars203 | Vans1 | People2', 'clicked again: closed, the headings all there');
  await head('Congestion').click();
  await page.locator('.congestion').waitFor();

  // A building hovered on the map: its number, as its crumb has it.
  const map = await page.locator('canvas.map').boundingBox();
  await page.mouse.move(map.x + map.width / 2, map.y + map.height / 2 - 40);
  await page.waitForFunction(() => document.querySelector('.tip')?.textContent?.startsWith('Building'), null, { timeout: 5000 }).catch(() => {});
  const tip = (await page.locator('.tip').textContent().catch(() => '')) ?? '';
  check(tip.startsWith('Building 3 · '), `a building hovered: its number (${tip})`);
  await page.mouse.move(map.x + 5, map.y + map.height - 5);

  // The Vans opened, the van: followed, a crumb on.
  await head('Vans').click();
  await page.getByRole('region', { name: 'Vans' }).getByRole('button', { name: /Car 22/ }).click();
  await page.waitForFunction(() => document.querySelector('.entity .doing')?.textContent?.includes('Delivering'));
  check((await crumbs()) === 'County › Lanternport › Car 22', 'the van clicked: a crumb on');
  check((await page.locator('.entity').textContent()).includes("Ada Brekke's car"), 'its driver named');
  check((await page.getByRole('button', { name: 'Follow' }).getAttribute('aria-pressed')) === 'true', 'and followed on the map');
  await page.getByRole('button', { name: 'Its driver' }).click();
  await page.waitForFunction(() => document.querySelector('.entity .doing')?.textContent?.includes('Driving the van'));
  check((await crumbs()) === 'County › Lanternport › Ada Brekke', `its driver, by name: in its place, still under the town (${await crumbs()})`);
  check((await page.locator('.entity h2').textContent()).startsWith('Ada Brekke'), 'named over what they are doing');
  // Back and forth between the van and its driver: never more crumbs.
  for (let k = 0; k < 3; k++) {
    await page.getByRole('button', { name: 'Their car' }).click();
    await page.waitForFunction(() => document.querySelector('.entity .doing')?.textContent?.includes('Delivering'));
    await page.getByRole('button', { name: 'Its driver' }).click();
    await page.waitForFunction(() => document.querySelector('.entity .doing')?.textContent?.includes('Driving the van'));
  }
  check((await crumbs()) === 'County › Lanternport › Ada Brekke', `toggled van, driver, van, …: still one crumb under the town (${await crumbs()})`);
  await page.getByRole('button', { name: 'Their car' }).click();
  await page.waitForFunction(() => document.querySelector('.entity .doing')?.textContent?.includes('Delivering'));
  check((await crumbs()) === 'County › Lanternport › Car 22' && (await page.getByRole('button', { name: 'Follow' }).getAttribute('aria-pressed')) === 'true', 'back to the van: followed');

  // Their day: all of it, nothing trimmed; a place in it opens that building, a crumb on from them.
  await page.getByRole('button', { name: 'Its driver' }).click();
  await page.waitForFunction(() => document.querySelector('.entity .doing')?.textContent?.includes('Driving the van'));
  const dayRows = () => page.locator('[aria-label="Their day"] li:not(.day-group)').count();
  check((await dayRows()) === 14, `their whole day, nothing trimmed (${await dayRows()})`);
  await page.getByRole('button', { name: "Work: Brekke's Bakery" }).click();
  await page.locator('.building h2', { hasText: "Brekke's Bakery" }).waitFor();
  check(asked.includes('building seed=a 3'), 'the place clicked: that building asked for');
  check((await crumbs()) === "County › Lanternport › Ada Brekke › Brekke's Bakery", `a crumb on from them, by its name (${await crumbs()})`);
  const shopText = await page.locator('.building').textContent();
  check(shopText.includes('Bakery · 2 floors · 640 m² · 1 home · 4 jobs'), 'what it is and its size');
  check(shopText.includes('Open till 6:00 PM'), "today's hours");
  check(shopText.includes('Sales $412 today, $1,930 yesterday') && shopText.includes('Shelves 25% full, more on the way from a workshop in town'), 'its sales and its shelves');
  if (process.env.SHOT) await page.screenshot({ path: `${process.env.SHOT}-shop.png` });
  check(shopText.includes('In the window: food'), 'what is in its window');
  check((await page.locator('.sign-board').textContent()) === "BREKKE'S" && (await page.locator('.sign-board').getAttribute('class')).includes('shape-arch'), 'its sign, in its shape and colours');
  check((await page.locator('[aria-label="Works here"] li').count()) === 2 && (await page.locator('[aria-label="Lives here"] li').count()) === 1, 'who works there, who lives there');
  await page.getByRole('list', { name: 'Works here' }).getByRole('button', { name: /Cy Lowe/ }).click();
  await page.waitForFunction(() => document.querySelector('.entity .doing'));
  check((await crumbs()).startsWith("County › Lanternport › Ada Brekke › Brekke's Bakery › "), `someone who works there clicked: a crumb on again (${await crumbs()})`);
  await page.locator('.crumbs').getByRole('button', { name: "Brekke's Bakery" }).click();
  await page.locator('.building h2', { hasText: "Brekke's Bakery" }).waitFor();
  check(true, `back to the bakery along the crumbs (${await crumbs()})`);
  await page.locator('.crumbs').getByRole('button', { name: 'Ada Brekke' }).click();
  await page.waitForFunction(() => document.querySelector('.entity .doing')?.textContent?.includes('Driving the van'));
  await page.getByRole('button', { name: 'Their car' }).click();
  await page.waitForFunction(() => document.querySelector('.entity .doing')?.textContent?.includes('Delivering'));

  // Back to the town: as left.
  await page.locator('.crumbs').getByRole('button', { name: 'Lanternport' }).click();
  await page.getByRole('region', { name: 'Vans' }).waitFor();
  check((await expanded()).join() === 'Vans1', 'back to the town: its Vans open as left');
  await page.waitForFunction(() => document.querySelector('[role="region"] li.sel')?.textContent?.includes('Car 22'), null, { timeout: 5000 }).catch(() => {});
  check((await page.locator('[role="region"] li.sel').textContent()).includes('Car 22'), 'with the van picked from it highlighted');
  await head('Congestion').click();
  await page.waitForFunction(() => document.querySelector('.congestion .bar:nth-child(21)')?.classList.contains('on'));
  check(true, 'and its congestion at the hour it was looking at');

  // Back to the county, and into each town again.
  await page.locator('.crumbs').getByRole('button', { name: 'County' }).click();
  await page.locator('[aria-label="Towns"]').waitFor();
  check((await page.locator('[aria-label="Towns"] li.sel').textContent()).startsWith('Lanternport'), 'back to the county: the town last in highlighted');
  await page.locator('[aria-label="Towns"]').getByRole('button', { name: /^Lanternport/ }).click();
  await page.locator('.congestion').waitFor();
  check((await expanded()).join() === 'Congestion', 'into it again: still as left');
  await page.locator('.crumbs').getByRole('button', { name: 'County' }).click();
  await page.locator('[aria-label="Towns"]').getByRole('button', { name: /^Porchlight/ }).click();
  await head('Congestion').waitFor();
  check((await expanded()).length === 0 && (await crumbs()) === 'County › Porchlight', 'another town: its own, all shut');
  await head('Economy').click();
  const money = await page.locator('.economy').textContent();
  check(money.includes('Prices 101.2 · middle household $4,310') && money.includes('1 of 33 shops sold out'), `its economy opened: how things stand (${money})`);
  check((await page.locator('.economy tbody tr').nth(1).textContent()) === 'Shop sales$12.4k$74.2k', "today's sales so far, and yesterday's");
  if (process.env.SHOT) await page.screenshot({ path: `${process.env.SHOT}-town.png` });
} catch (err) {
  console.error('FAIL', err);
  failed = true;
} finally {
  await browser.close();
  await server.close();
}
console.log(failed ? 'sidebar: failed' : 'sidebar: all ok');
process.exit(failed ? 1 : 0);
