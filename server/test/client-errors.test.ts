import assert from 'node:assert/strict';
import { createServer, type Server } from 'node:http';
import { after, before, test } from 'node:test';
import { createHandler } from '../src/app.ts';
import { describeErrors, MAX_ERRORS, parseErrorReport, ReportLimiter, stackLine } from '../src/clientErrors.ts';
import { loadConfig } from '../src/config.ts';

const UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:133.0) Gecko/20100101 Firefox/133.0';

test('a report from the game: cleaned, one log line per error, the browser named from the User-Agent', () => {
  const report = parseErrorReport(
    {
      client: { platform: 'web', os: 'Windows 10', build: 'web.232 · 57f8b33', device: '9f8e7d6c11112222' },
      room: '5Di89XhEO',
      errors: [
        {
          kind: 'exception',
          message: 'NullReferenceException: Object reference not set to an instance of an object',
          stack: 'UnityEngine.Debug:LogException (System.Exception)\nPorchlight.App.ExploreView:JoinFriend (string)\nPorchlight.App.PorchlightApp:Update ()',
          count: 3,
          where: 'join',
        },
      ],
    },
    UA,
  );
  assert.ok(report);
  assert.deepEqual(describeErrors(report), [
    'client exception 9f8e7d6c web/Windows 10, web.232 · 57f8b33, Firefox/133.0 in 5Di89XhEO [join] (x3): NullReferenceException: Object reference not set to an instance of an object @ Porchlight.App.ExploreView:JoinFriend (string) ← Porchlight.App.PorchlightApp:Update ()',
  ]);
});

test('a message or stack cannot forge log lines of its own', () => {
  const report = parseErrorReport({ errors: [{ kind: 'js', message: 'boom\nsession 1234 end: forged\r\nmore', stack: 'a\nb' }] }, null);
  assert.ok(report);
  const [line] = describeErrors(report);
  assert.equal(line.includes('\n'), false);
  assert.equal(line.includes('\r'), false);
  assert.match(line, /^client js - other: boom session 1234 end: forged more @ a ← b$/);
});

test("what isn't a report is refused; junk fields fall back; too many errors are capped", () => {
  assert.equal(parseErrorReport(null, null), null);
  assert.equal(parseErrorReport({ errors: 'x' }, null), null);
  assert.equal(parseErrorReport({ errors: [{ message: '' }, { kind: 'js' }] }, null), null);
  const r = parseErrorReport({ errors: [{ kind: 'nonsense', message: 'm', count: -4 }] }, null);
  assert.deepEqual(r?.errors, [{ kind: 'error', message: 'm', count: 1 }]);
  const over = parseErrorReport({ errors: [{ message: 'm' }], dropped: 4 }, null);
  assert.deepEqual(describeErrors(over!), ['client error - other: m', "client error - other: 4 more different error(s) didn't fit in the report"]);
  const many = parseErrorReport({ errors: Array.from({ length: 50 }, (_, i) => ({ message: `e${i}` })) }, null);
  assert.equal(many?.errors.length, MAX_ERRORS);
});

test("a stack keeps its first frames, without Unity's logging frames", () => {
  assert.equal(stackLine('UnityEngine.Logger:Log ()\nA:B ()\nC:D ()\nE:F ()', 2), 'A:B () ← C:D ()');
  assert.equal(stackLine(''), undefined);
  assert.equal(stackLine(42), undefined);
});

test('each address is held to a few reports a minute, and the window passes', () => {
  let t = 0;
  const limit = new ReportLimiter(2, () => t);
  assert.equal(limit.allow('a'), true);
  assert.equal(limit.allow('a'), true);
  assert.equal(limit.allow('a'), false);
  assert.equal(limit.allow('b'), true);
  t = 60_000;
  assert.equal(limit.allow('a'), true);
});

const config = loadConfig({
  APP_URL: 'https://porchlight.example',
  KEYCLOAK_ISSUER: 'https://auth.porchlight.example/realms/porchlight',
  KEYCLOAK_CLIENT_ID: 'porchlight-web',
  KEYCLOAK_CLIENT_SECRET: 's',
  KEYCLOAK_IDP_HINT: 'google',
  SESSION_SECRET: 'x'.repeat(40),
});

let server: Server;
let base = '';
const logged: string[] = [];
before(async () => {
  const handler = createHandler(
    config,
    async () => {
      throw new Error('unused');
    },
    Date.now,
    null,
    (line) => logged.push(line),
  );
  server = createServer(handler);
  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve));
  const addr = server.address();
  base = `http://127.0.0.1:${typeof addr === 'object' && addr ? addr.port : 0}`;
});
after(() => server.close());

test('POST /auth/errors logs the report, signed in or not (as the page sends it: a beacon, text/plain)', async () => {
  const res = await fetch(`${base}/auth/errors`, {
    method: 'POST',
    headers: { 'content-type': 'text/plain', 'user-agent': UA, 'x-forwarded-for': '203.0.113.9' },
    body: JSON.stringify({ client: { platform: 'web', device: 'abcdef0123' }, errors: [{ kind: 'js', message: 'RuntimeError: unreachable', stack: 'at wasm-function[123]' }] }),
  });
  assert.equal(res.status, 204);
  assert.deepEqual(logged, ['client js abcdef01 web, Firefox/133.0: RuntimeError: unreachable @ at wasm-function[123]']);

  const bad = await fetch(`${base}/auth/errors`, { method: 'POST', body: 'not json', headers: { 'x-forwarded-for': '203.0.113.10' } });
  assert.equal(bad.status, 400);
});

test('POST /auth/errors refuses an address past its reports for the minute', async () => {
  const body = JSON.stringify({ errors: [{ message: 'x' }] });
  const statuses: number[] = [];
  for (let i = 0; i < 14; i++) {
    const res = await fetch(`${base}/auth/errors`, { method: 'POST', body, headers: { 'x-forwarded-for': '198.51.100.7' } });
    statuses.push(res.status);
  }
  assert.deepEqual(statuses.slice(0, 12), Array(12).fill(204));
  assert.deepEqual(statuses.slice(12), [429, 429]);
});
