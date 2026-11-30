// Admin-only parts of Manage (src/admin.tsx), end to end in a headless Chromium against a stand-in server: someone
// who isn't an admin never sees "Edit streets", and the editor's address tells them it's admin-only; an admin sees
// it and can open the editor.
//
//   npm run test:admin

import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';
import { createServer } from 'vite';

const town = (key, name, x0) => ({ key, name, x0, y0: 0, width: 64, height: 64, private: false, roads: [[0, 2, 0, 32, 64, 32]], roadNames: ['High Street'], zoning: null, buildings: [] });
const county = { sim: true, towns: [town('seed=a', 'Lanternport', 0)], spaces: [], highways: [] };
const summary = { clock: '8:05 AM', people: 10, out: 1, cars: 1, trips: { started: 0, finished: 0, failed: 0 }, byHour: Array.from({ length: 24 }, () => [0, 0, 0]), meanTrip: [0, 0, 0], parking: [0, 1], busiestRoads: [], waits: [], problems: 0, gridlockBroken: 0, mainCrossings: 0, hunts: 0 };
const life = { town: 'seed=a', clock: 0, time: '8:05 AM', inside: [], offMap: [], gates: [], stops: [], summary, kinds: { cars: 'r', people: '' } };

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

async function open(admin, hash = '') {
  const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
  page.on('pageerror', (e) => {
    console.error('page error:', e);
    failed = true;
  });
  const json = (route, body, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
  await page.route(/\/(mp|auth)\//, (r) => json(r, { error: 'Not here.' }, 404));
  await page.route('**/auth/me', (r) => json(r, { name: 'Tester', admin }));
  await page.route('**/mp/traffic/county', (r) => json(r, county));
  await page.route('**/mp/sim/life?*', (r) => json(r, life));
  await page.route('**/mp/sim/congestion?*', (r) => json(r, { town: 'seed=a', ago: 0, hours: [], streets: [] }));
  // The server says an admin may edit every town, and refuses anyone else (as server/src/multiplayer/edit.ts does).
  await page.route('**/mp/edit/towns', (r) => (admin ? json(r, [{ key: 'seed=a', name: 'Lanternport', rev: 0, mine: false, editable: true }]) : json(r, { error: 'Only admins can edit streets.' }, 403)));
  await page.goto(`${base}manage/${hash}`);
  return page;
}

async function intoTown(page) {
  await page.locator('[aria-label="Towns"]').getByRole('button', { name: /^Lanternport/ }).click();
  await page.locator('.crumbs li', { hasText: 'Lanternport' }).waitFor();
  await page.waitForTimeout(500);
}

try {
  const visitor = await open(false);
  await intoTown(visitor);
  check((await visitor.getByRole('button', { name: 'Edit streets' }).count()) === 0, 'not an admin: no "Edit streets" in a town');
  await visitor.close();

  const admin = await open(true);
  await intoTown(admin);
  await admin.getByRole('button', { name: 'Edit streets' }).waitFor({ timeout: 5000 }).catch(() => {});
  check((await admin.getByRole('button', { name: 'Edit streets' }).count()) === 1, 'an admin: "Edit streets" in a town');
  await admin.close();

  const sneaky = await open(false, `#edit=${encodeURIComponent('seed=a')}`);
  await sneaky.getByText('Only admins can edit streets.').waitFor({ timeout: 5000 }).catch(() => {});
  check((await sneaky.getByText('Only admins can edit streets.').count()) === 1, "not an admin, the editor's address: told it's admin-only, no editor");
  check((await sneaky.locator('.edit').count()) === 0, 'and the editor never opens');
  await sneaky.close();
} finally {
  await browser.close();
  await server.close();
}
console.log(failed ? 'admin: failed' : 'admin: all ok');
process.exit(failed ? 1 : 0);
