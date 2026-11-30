// The street editor's day, end to end in a headless Chromium on the made-up town (?mock=1, no server): "Run a
// day" shows each run's bar and what it's doing as it goes, then the results; the worst junctions are red on the
// map, one picked has its roads in red too (picked again, let go); "Clear results" takes the lot away. Then the
// tools: a junction clicked made a roundabout, a slip road asked for at a corner; a road drawn between two
// junctions and bent by its handle; a building named, made a favourite, made a shop, then taken away.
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

  // --- The tools ---------------------------------------------------------------------------------------
  const canvasBox = await page.locator('canvas.map').boundingBox();
  const clickAt = async (pt) => {
    const sp = await page.evaluate((p) => window.editRenderer.screenOf(p), pt);
    await page.mouse.click(canvasBox.x + sp.x, canvasBox.y + sp.y);
  };
  const planned = () => page.waitForFunction(() => !/Planning/.test(document.querySelector('.edit-status')?.textContent ?? ''), null, { timeout: 10_000 });
  await page.evaluate(() => window.editRenderer.fit());

  // A junction: made a roundabout; another, a slip road at a corner.
  await page.getByRole('button', { name: 'Junctions', exact: true }).click();
  const plain = await page.evaluate(() => window.editRenderer.town.junctions.filter((j) => j.form === 'plain' && j.control !== 'signal' && (j.legs?.length ?? 0) >= 4).map((j) => j.at));
  check(plain.length >= 2, `crossroads to pick (${plain.length})`);
  await clickAt(plain[0]);
  await page.locator('.edit-junction').waitFor();
  check((await page.locator('.edit-junction').textContent()).includes('4 roads meet'), 'a junction clicked: how many roads meet there');
  await page.getByRole('combobox', { name: 'Control' }).selectOption('roundabout');
  await planned();
  const formNow = await page.evaluate((at) => window.editRenderer.town.junctions.find((j) => Math.hypot(j.at[0] - at[0], j.at[1] - at[1]) < 1.5)?.form, plain[0]);
  check(formNow === 'roundabout', `made a roundabout, and planned so (${formNow})`);
  check((await page.locator('.edit-junction .edit-note.warn').count()) === 0, 'a roundabout made: no reason given against it');
  // Where the main roads cross, one won't fit: the panel says why, rather than nothing happening.
  const mains = await page.evaluate(() => window.editRenderer.town.junctions.filter((j) => j.form === 'plain' && j.control === 'signal').map((j) => j.at));
  check(mains.length >= 1, `a crossing of main roads to pick (${mains.length})`);
  await clickAt(mains[0]);
  await page.getByRole('combobox', { name: 'Control' }).selectOption('roundabout');
  await planned();
  const why = await page.locator('.edit-junction .edit-note.warn').allTextContents();
  const stillPlain = await page.evaluate((at) => window.editRenderer.town.junctions.find((j) => Math.hypot(j.at[0] - at[0], j.at[1] - at[1]) < 1.5)?.form, mains[0]);
  check(stillPlain === 'plain' && why.some((t) => t.includes('No room for a roundabout')), `a roundabout that won't fit: the panel says why (${why.join(' | ')})`);
  await page.getByRole('combobox', { name: 'Control' }).selectOption('auto');
  await planned();
  await clickAt(plain[1]);
  await page.locator('[aria-label="Slip roads"]').waitFor();
  const corners = page.locator('[aria-label="Slip roads"] input');
  check((await corners.count()) === 4, `a crossroads' four corners to ask a slip road at (${await corners.count()})`);
  await corners.first().check();
  await planned();
  const slips = await page.evaluate((at) => window.editRenderer.town.junctions.find((j) => Math.hypot(j.at[0] - at[0], j.at[1] - at[1]) < 1.5)?.slips.length, plain[1]);
  check(slips === 1 && (await corners.first().isChecked()), `a slip road asked for, laid (${slips})`);

  // A road: from one junction to another, then bent by its handle.
  await page.getByRole('button', { name: 'Roads', exact: true }).click();
  const streetsBefore = await page.evaluate(() => window.editRenderer.town.roads.length);
  const nodes = await page.evaluate(() => {
    const t = window.editRenderer.town;
    const js = t.junctions.map((j) => j.at);
    // Two junctions a block or two apart, not already joined.
    for (const a of js) for (const b of js) { const d = Math.hypot(a[0] - b[0], a[1] - b[1]); if (d > 15 && d < 30) return [a, b]; }
    return null;
  });
  await clickAt(nodes[0]);
  check((await page.locator('.edit-road').textContent()).includes('Now click the junction it goes to'), 'the first end down: the panel says click the second');
  await clickAt(nodes[1]);
  await planned();
  check((await page.evaluate(() => window.editRenderer.town.roads.length)) > streetsBefore, 'the second end down: the road in the draft, the town planned with it');
  const handle = await page.evaluate((n) => window.editRenderer.screenOf([(n[0][0] + n[1][0]) / 2, (n[0][1] + n[1][1]) / 2]), nodes);
  await page.mouse.move(canvasBox.x + handle.x, canvasBox.y + handle.y);
  await page.mouse.down();
  await page.mouse.move(canvasBox.x + handle.x + 30, canvasBox.y + handle.y + 30, { steps: 6 });
  await page.mouse.up();
  await planned();
  const bentPts = await page.evaluate(() => window.editRenderer.road?.handle);
  check(!!bentPts, 'the handle dragged: the road bent');
  check((await page.locator('.edit-tools').textContent()).length > 0 && (await page.getByRole('button', { name: 'Undo', exact: true }).first().getAttribute('title')).includes('Bend the road'), 'and undoable as "Bend the road"');

  // An existing street: picked by clicking it, squared off into a right angle, then taken away.
  await page.getByRole('button', { name: 'Another road' }).click();
  const street = await page.evaluate(() => {
    const t = window.editRenderer.town;
    const len = (pts) => pts.slice(1).reduce((s, p, i) => s + Math.hypot(p[0] - pts[i][0], p[1] - pts[i][1]), 0);
    const r = t.roads.find((x) => x.kind === 'street' && len(x.pts) > 10 && len(x.pts) < 40);
    if (!r) return null;
    // The point half way along it (where it's clicked).
    let d = len(r.pts) / 2, mid = r.pts[0];
    for (let i = 1; i < r.pts.length; i++) {
      const l = Math.hypot(r.pts[i][0] - r.pts[i - 1][0], r.pts[i][1] - r.pts[i - 1][1]);
      if (d <= l) {
        mid = [r.pts[i - 1][0] + ((r.pts[i][0] - r.pts[i - 1][0]) * d) / l, r.pts[i - 1][1] + ((r.pts[i][1] - r.pts[i - 1][1]) * d) / l];
        break;
      }
      d -= l;
    }
    return { a: r.pts[0], b: r.pts[r.pts.length - 1], mid };
  });
  check(!!street, 'a street to change');
  const mid = street.mid;
  await clickAt(mid);
  await page.locator('.edit-road h2', { hasText: /^Change / }).waitFor({ timeout: 5000 });
  check((await page.getByRole('radio', { name: 'Curve' }).getAttribute('aria-checked')) === 'true', 'clicked: picked to change, a curve to start with');
  // The road picked (a piece of a drawn road is that whole road): squared off from its handle, the corner on the
  // circle over its ends.
  const picked = await page.evaluate(() => window.editRenderer.road);
  await page.getByRole('radio', { name: 'Right angle' }).click();
  await planned();
  const corner = (() => {
    const [a, b, h] = [picked.from, picked.to, picked.handle];
    const m = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
    const r = Math.hypot(b[0] - a[0], b[1] - a[1]) / 2;
    let dx = h[0] - m[0], dy = h[1] - m[1], d = Math.hypot(dx, dy);
    if (d < 1e-6) [dx, dy, d] = [-(b[1] - a[1]), b[0] - a[0], 2 * r];
    return [m[0] + (dx / d) * r, m[1] + (dy / d) * r];
  })();
  const near = (c) => page.evaluate((c) => Math.min(...window.editRenderer.town.roads.flatMap((r) => r.pts.map((p) => Math.hypot(p[0] - c[0], p[1] - c[1])))), c);
  const atCorner = await near(corner);
  check(atCorner < 2.5, `squared off: a road turns a right angle there (${atCorner.toFixed(2)} tiles from the corner)`);
  check((await page.getByRole('button', { name: 'Undo', exact: true }).first().getAttribute('title')).includes('Square off'), 'and undoable as "Square off …"');
  const onOld = () => page.evaluate((m) => window.editRenderer.town.roads.some((r) => r.kind !== 'main' && r.pts.some((p) => Math.hypot(p[0] - m[0], p[1] - m[1]) < 0.6)), mid);
  check(!(await onOld()), 'the old straight street gone from under it');
  await page.getByRole('button', { name: 'Take it away' }).click();
  await planned();
  check((await near(corner)) > 2.5 && !(await onOld()), 'taken away: neither the new nor the old there');

  // A building: named, a favourite, made a shop, then taken away.
  await page.getByRole('button', { name: 'Buildings', exact: true }).click();
  const house = await page.evaluate(() => window.editRenderer.town.buildings.find((b) => b.kind === 'house' && b.everyday)?.at);
  await clickAt(house);
  await page.locator('.edit-building').waitFor();
  await page.getByRole('textbox', { name: 'Name' }).fill("Grandma's");
  await page.getByRole('textbox', { name: 'Name' }).press('Enter');
  await planned();
  await page.locator('.edit-building h2', { hasText: "Grandma's" }).waitFor({ timeout: 5000 });
  check(true, 'named: its name over the panel, as planned');
  await page.getByRole('checkbox', { name: /A favourite/ }).check();
  await planned();
  const fav = await page.evaluate((at) => window.editRenderer.town.buildings.find((b) => b.at && Math.hypot(b.at[0] - at[0], b.at[1] - at[1]) < 1.5)?.favorite, house);
  check(fav === true, 'made a favourite');
  await page.getByRole('combobox', { name: 'What it is' }).selectOption('shop');
  await planned();
  await page.getByRole('combobox', { name: 'Sells' }).waitFor({ timeout: 5000 });
  check(true, 'made a shop: what it sells to pick');
  const count = await page.evaluate(() => window.editRenderer.town.buildings.length);
  await page.getByRole('button', { name: 'Take it away' }).click();
  await planned();
  check((await page.evaluate(() => window.editRenderer.town.buildings.length)) === count - 1, 'taken away: one building fewer');
  const school = await page.evaluate(() => window.editRenderer.town.buildings.find((b) => b.kind === 'school')?.at);
  if (school) {
    await clickAt(school);
    await page.locator('.edit-building').waitFor();
    check((await page.getByRole('button', { name: 'Take it away' }).count()) === 0 && (await page.locator('.edit-building').textContent()).includes('can be named, not changed'), "a school: the town's own, named but not changed");
  }
} catch (err) {
  console.error('FAIL', err);
  failed = true;
} finally {
  await browser.close();
  await server.close();
}
console.log(failed ? 'edit: failed' : 'edit: all ok');
process.exit(failed ? 1 : 0);
