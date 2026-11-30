// The street editor's shop trades (src/edit/trades.ts) are the game's (Explore/Storefronts.cs): the same names,
// called the same, every one a shop picks among, so a trade picked in the editor is one the game knows.

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { SHOP_TRADES } from '../src/edit/trades.ts';

test("the editor's trades are the game's shop trades, each called what the game calls it", () => {
  const cs = readFileSync(new URL('../../unity/Assets/Porchlight/Runtime/Shared/Explore/Storefronts.cs', import.meta.url), 'utf8');
  const rows = [...cs.matchAll(/\[Trade\.(\w+)\] = T\(Display\.\w+, "([^"]+)", ([\d.]+),/g)].filter((m) => Number(m[3]) > 0).map((m) => ({ id: m[1], label: m[2] }));
  assert.ok(rows.length >= 30, `the game's shop trades read (${rows.length})`);
  assert.deepEqual(SHOP_TRADES, rows);
});
