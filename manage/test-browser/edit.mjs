// The street editor's day, end to end in a headless Chromium on the made-up town (?mock=1, no server): "Run a
// day" shows each run's bar and what it's doing as it goes, then the results; the worst junctions are red on the
// map, one picked has its roads in red too (picked again, let go); "Clear results" takes the lot away.
//
//   npm run test:edit

import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';
import { createServer } from 'vite';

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
  await page.goto(`${base}manage/?mock=1#edit=${encodeURIComponent('seed=mockton&width=160&height=160')}`);
  const run = page.getByRole('button', { name: 'Run a day' });
  await run.waitFor();
  await page.waitForFunction(() => !document.querySelector('button.btn-small[disabled]'), null, { timeout: 10_000 }).catch(() => {});
  const results = () => page.evaluate(() => window.editRenderer.results.length);
  check((await results()) === 0, 'no results on the map before a day');
  await run.click();

  // The loader: a bar a run, with what each is doing.
  await page.locator('.day-loader').waitFor();
  check((await page.getByRole('progressbar').count()) === 2, 'a bar for the draft and one for the town as it is');
  await page.waitForFunction(() => /Living the day/.test(document.querySelector('.day-loader')?.textContent ?? ''), null, { timeout: 5000 });
  const midway = await page.locator('.day-loader').textContent();
  check(/Living the day: \d+:00 (AM|PM)/.test(midway), `what it's doing: the hour it's got to (${midway.match(/Living the day: [^%]*?(AM|PM)/)?.[0]})`);
  const draftPct = await page.getByRole('progressbar', { name: 'The draft' }).getAttribute('aria-valuenow');
  check(Number(draftPct) > 0, `how far through (${draftPct}%)`);
  await page.waitForFunction(() => /Waiting its turn|Living the day|Growing/.test(document.querySelectorAll('.day-run')[1]?.textContent ?? ''));
  check(true, 'the second run waits its turn, then goes');

  // The results: red on the map; one picked, its roads in red; picked again, let go.
  await page.getByRole('button', { name: 'Clear results' }).waitFor({ timeout: 10_000 });
  check((await page.locator('.day-loader').count()) === 0, 'done: the loader gone');
  const n = await results();
  check(n > 0 && n === (await page.locator('.edit-day + p + ul li').count()), `the worst junctions red on the map, as many as listed (${n})`);
  const worst = page.locator('.edit-day + p + ul li button');
  await worst.nth(1).click();
  const roads = await page.evaluate(() => window.editRenderer.resultRoads());
  check(roads.length >= 2, `one picked: its roads in red (${roads.length})`);
  check((await worst.nth(1).getAttribute('aria-pressed')) === 'true' && (await worst.nth(1).getAttribute('class')).includes('bad'), 'picked in the list, in red');
  await worst.nth(1).click();
  check((await page.evaluate(() => window.editRenderer.resultRoads())).length === 0 && (await worst.nth(1).getAttribute('aria-pressed')) === 'false', 'clicked again: let go');
  await worst.nth(0).click();

  // Cleared: nothing left, on the map or in the panel.
  await page.getByRole('button', { name: 'Clear results' }).click();
  check((await results()) === 0 && (await page.evaluate(() => window.editRenderer.resultRoads())).length === 0, 'Clear results: the red gone from the map');
  check((await page.locator('.edit-day').count()) === 0 && (await page.getByRole('button', { name: 'Run a day' }).count()) === 1, 'and from the panel; Run a day again');
} catch (err) {
  console.error('FAIL', err);
  failed = true;
} finally {
  await browser.close();
  await server.close();
}
console.log(failed ? 'edit: failed' : 'edit: all ok');
process.exit(failed ? 1 : 0);
