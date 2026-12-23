// The map under load, in a real (headless) Chromium, with no server: ?mock=1's county at `BUSY` times the sim's
// most slots (default 2: seven towns of 1,800 car and 2,400 person slots, about 25,000 things moving), timed frame
// by frame in four views (the whole county, close in on a town, tilted (3D), and with trails), then playing: on
// foot, driving, and aboard the train.
//
//   npm run test:perf                  BUSY=4 SHOT=/tmp/x.png npm run test:perf
//   HEADED=1 CHROME_PATH=/usr/bin/google-chrome npm run test:perf    (a real browser on a real GPU: the fps that count)
//
// What it holds to is the main thread's work a frame (stepping every car and person, filling the instance buffers,
// the draw calls): JS_BUDGET ms at the 95th percentile, which leaves the rest of a 16.7 ms frame to the GPU. Frames
// a second are printed too, but headless Chromium draws WebGL in software (SwiftShader) unless it has a GPU, so
// they say more about the machine than the page there. Chromium: CHROME_PATH, or Playwright's own.

import { readdirSync } from 'node:fs';
import { homedir } from 'node:os';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';
import { createServer } from 'vite';

// Playwright's own Chromium, whichever version of it is installed, if CHROME_PATH doesn't name one.
function installed() {
  const dir = `${homedir()}/.cache/ms-playwright`;
  try {
    const shell = readdirSync(dir).filter((d) => d.startsWith('chromium_headless_shell-')).sort().pop();
    return shell ? `${dir}/${shell}/chrome-headless-shell-linux64/chrome-headless-shell` : undefined;
  } catch {
    return undefined;
  }
}

const JS_BUDGET = Number(process.env.JS_BUDGET ?? 8);
const BUSY = Number(process.env.BUSY ?? 2);
const root = fileURLToPath(new URL('..', import.meta.url));
const server = await createServer({ root, configFile: fileURLToPath(new URL('../vite.config.ts', import.meta.url)), server: { port: 5391, host: '127.0.0.1' }, logLevel: 'error' });
await server.listen();
const url = `${server.resolvedUrls.local[0]}?mock=1&busy=${BUSY}`;
const browser = await chromium.launch({
  headless: !process.env.HEADED,
  executablePath: process.env.CHROME_PATH || (process.platform === 'linux' ? installed() : undefined),
  args: ['--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--enable-gpu-rasterization', '--disable-frame-rate-limit'],
});
let failed = false;
try {
  const page = await browser.newPage({ viewport: { width: Number(process.env.W ?? 1280), height: Number(process.env.H ?? 800) } });
  page.on('pageerror', (e) => console.error('page error:', e));
  page.on('console', (m) => m.type() === 'error' && console.error('console:', m.text()));
  await page.goto(url);
  await page.waitForFunction(() => window.__view && window.__perf, null, { timeout: 60_000 });
  await page.waitForTimeout(1500);
  const views = {
    county: (v) => v.fitAll(),
    town: (v) => v.fit(384, 384, 128, 128),
    tilted: (v) => {
      v.fit(384, 384, 256, 256);
      v.setTilt(true);
    },
    trails: (v) => {
      v.setTilt(false);
      v.fitAll();
      v.layers = { ...v.layers, trails: true };
    },
  };
  async function measure(name) {
    await page.waitForTimeout(800);
    const r = await page.evaluate(
      () =>
        new Promise((done) => {
          const v = window.__view;
          const js = [], gaps = [];
          let last = 0, n = 0;
          // Time the view's own frame work by wrapping it: what the page spends per frame on the main thread.
          const frameAt = v.frameAt.bind(v);
          v.frameAt = (now) => {
            const t0 = performance.now();
            frameAt(now);
            js.push(performance.now() - t0);
            if (last) gaps.push(now - last);
            last = now;
            if (++n >= 180 || (n >= 20 && js.length && gaps.reduce((a, b) => a + b, 0) > 6000)) {
              v.frameAt = frameAt;
              const p = (a, q) => [...a].sort((x, y) => x - y)[Math.min(a.length - 1, Math.floor(a.length * q))];
              done({ jsAvg: js.reduce((a, b) => a + b, 0) / js.length, js95: p(js, 0.95), gapAvg: gaps.reduce((a, b) => a + b, 0) / gaps.length, perf: window.__perf });
            }
          };
        }),
    );
    if (process.env.SHOT) await page.screenshot({ path: process.env.SHOT.replace(/(\.png)?$/, `-${name}.png`) });
    const ok = r.js95 <= JS_BUDGET;
    if (!ok) failed = true;
    console.log(
      `${ok ? 'ok  ' : 'FAIL'} ${name.padEnd(7)} JS a frame avg ${r.jsAvg.toFixed(2)} ms, p95 ${r.js95.toFixed(2)} ms (budget ${JS_BUDGET}); ` +
        `${(1000 / r.gapAvg).toFixed(0)} fps here; feed frame ${r.perf.feedMs.toFixed(2)} ms; ${r.perf.instances.toLocaleString()} drawn, ${r.perf.drawCalls} draw calls, ×${r.perf.dpr} res`,
    );
  }
  for (const [name, set] of Object.entries(views)) {
    await page.evaluate(`(${set.toString()})(window.__view)`);
    await measure(name);
  }
  // Playing: on foot, at the wheel (boosting), and aboard the train, with the camera behind them at street level.
  await page.evaluate(() => {
    const v = window.__view;
    v.setTilt(false);
    v.layers = { ...v.layers, trails: false };
  });
  await page.click('text=▶ Play');
  await page.click('.char >> nth=0');
  await page.waitForFunction(() => window.__game?.ready, null, { timeout: 30_000 });
  const plays = {
    walking: (g) => {
      g.input.y = 1;
      g.input.sprint = true;
    },
    driving: (g) => {
      g.body.drive(g.body.x, g.body.y, 0, 0);
      g.input.y = 1;
      g.input.x = 0.3;
      g.input.sprint = true;
    },
    train: (g) => {
      g.input.y = g.input.x = 0;
      g.input.sprint = false;
      g.body.mode = 'train';
      g.aboard = { k: 0, u: 9.5, v: 1.5, yaw: 0, vu: 0, vv: 0 };
    },
  };
  for (const [name, set] of Object.entries(plays)) {
    await page.evaluate(`(${set.toString()})(window.__game)`);
    await measure(name);
  }
} finally {
  await browser.close();
  await server.close();
}
process.exit(failed ? 1 : 0);
