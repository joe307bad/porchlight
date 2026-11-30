// Who's an admin (src/admins.ts): ADMIN_EMAILS, a verified address, and Keycloak's admin role kept in step.

import assert from 'node:assert/strict';
import { createServer, type Server } from 'node:http';
import { after, before, test } from 'node:test';
import { adminEmailsFrom, AdminRoleSync, isAdmin } from '../src/admins.ts';
import { createHandler, SESSION_COOKIE } from '../src/app.ts';
import { loadConfig } from '../src/config.ts';
import { seal } from '../src/cookies.ts';

test('ADMIN_EMAILS: comma-separated, any case, blanks and non-addresses ignored; unset is nobody', () => {
  assert.deepEqual([...adminEmailsFrom(' Ada@Example.com , ,bob@example.com,nonsense ')], ['ada@example.com', 'bob@example.com']);
  assert.equal(adminEmailsFrom(undefined).size, 0);
  assert.equal(adminEmailsFrom('').size, 0);
});

test('an admin is someone signed in with an address on the list that the identity provider vouched for', () => {
  const admins = adminEmailsFrom('ada@example.com');
  assert.equal(isAdmin({ email: 'ADA@example.com' }, admins), true);
  assert.equal(isAdmin({ email: 'ada@example.com', verified: true }, admins), true);
  assert.equal(isAdmin({ email: 'ada@example.com', verified: false }, admins), false, 'not vouched for');
  assert.equal(isAdmin({ email: 'bob@example.com' }, admins), false);
  assert.equal(isAdmin({ email: null }, admins), false);
  assert.equal(isAdmin(null, admins), false);
  assert.equal(isAdmin({ email: 'ada@example.com' }, new Set()), false, 'nobody when the list is empty');
});

/** A Keycloak just big enough: a token for the service account, the admin role, users' realm roles. */
function fakeKeycloak() {
  const roles = new Map<string, Set<string>>([['u-admin', new Set()], ['u-other', new Set(['admin'])], ['u-stale', new Set(['admin'])]]);
  const emails: Record<string, string> = { 'u-admin': 'ada@example.com', 'u-other': 'bob@example.com', 'u-stale': 'old@example.com' };
  const calls: string[] = [];
  const f = (async (input: string | URL | Request, init?: RequestInit) => {
    const url = new URL(String(input));
    const method = init?.method ?? 'GET';
    calls.push(`${method} ${url.pathname}`);
    const json = (v: unknown, status = 200) => new Response(v === null ? null : JSON.stringify(v), { status });
    if (url.pathname === '/realms/p/protocol/openid-connect/token') {
      const body = new URLSearchParams(String(init?.body));
      return body.get('grant_type') === 'client_credentials' && body.get('client_secret') === 's' ? json({ access_token: 'T' }) : json({}, 401);
    }
    if ((init?.headers as Record<string, string>)?.authorization !== 'Bearer T') return json({}, 401);
    if (url.pathname === '/admin/realms/p/roles/admin' && method === 'GET') return json({ id: 'r1', name: 'admin' });
    if (url.pathname === '/admin/realms/p/roles/admin/users')
      return json([...roles].filter(([, r]) => r.has('admin')).map(([id]) => ({ id, email: emails[id], emailVerified: true })));
    const m = /^\/admin\/realms\/p\/users\/([^/]+)\/role-mappings\/realm$/.exec(url.pathname);
    if (m) {
      const r = roles.get(decodeURIComponent(m[1]));
      if (!r) return json({}, 404);
      if (method === 'GET') return json([...r].map((name) => ({ name })));
      const names = (JSON.parse(String(init?.body)) as { name: string }[]).map((x) => x.name);
      for (const n of names) method === 'POST' ? r.add(n) : r.delete(n);
      return json(null, 204);
    }
    return json({}, 404);
  }) as typeof fetch;
  return { roles, calls, f };
}

test("Keycloak's admin role: granted to an admin, taken from anyone else, left alone when it's right", async () => {
  const kc = fakeKeycloak();
  const sync = new AdminRoleSync({ realmUrl: 'http://kc/realms/p', clientId: 'porchlight-web', clientSecret: 's', fetch: kc.f, log: () => {} });
  assert.equal(await sync.sync('u-admin', true), 'granted');
  assert.ok(kc.roles.get('u-admin')!.has('admin'));
  assert.equal(await sync.sync('u-admin', true), 'unchanged');
  assert.equal(await sync.sync('u-other', false), 'revoked');
  assert.ok(!kc.roles.get('u-other')!.has('admin'));
});

test("on starting, the server takes Keycloak's admin role from everyone not in ADMIN_EMAILS", async () => {
  const kc = fakeKeycloak();
  kc.roles.get('u-admin')!.add('admin');
  const sync = new AdminRoleSync({ realmUrl: 'http://kc/realms/p', clientId: 'porchlight-web', clientSecret: 's', fetch: kc.f, log: () => {} });
  const gone = await sync.sweep(adminEmailsFrom('ada@example.com'));
  assert.deepEqual(gone.sort(), ['bob@example.com', 'old@example.com']);
  assert.deepEqual([...kc.roles].filter(([, r]) => r.has('admin')).map(([id]) => id), ['u-admin'], 'the admin alone keeps it');
});

test("a Keycloak that can't be reached never fails a sign-in: it's logged", async () => {
  const lines: string[] = [];
  const sync = new AdminRoleSync({ realmUrl: 'http://kc/realms/p', clientId: 'porchlight-web', clientSecret: 'wrong', fetch: fakeKeycloak().f, log: (l) => lines.push(l) });
  sync.syncQuietly('u-admin', true);
  await new Promise((r) => setTimeout(r, 20));
  assert.equal(lines.length, 1);
  assert.match(lines[0], /couldn't keep Keycloak's admin role in step/);
});

// The auth routes: /auth/me says whether you're an admin; a sign-in mirrors it into Keycloak.
const SECRET = 'y'.repeat(40);
const config = loadConfig({
  APP_URL: 'https://porchlight.example',
  KEYCLOAK_ISSUER: 'https://auth.porchlight.example/realms/porchlight',
  KEYCLOAK_CLIENT_ID: 'porchlight-web',
  KEYCLOAK_CLIENT_SECRET: 's',
  SESSION_SECRET: SECRET,
  ADMIN_EMAILS: 'ada@example.com',
});
let server: Server;
let base = '';
before(async () => {
  const handler = createHandler(config);
  server = createServer((req, res) => void handler(req, res));
  await new Promise<void>((r) => server.listen(0, r));
  base = `http://127.0.0.1:${(server.address() as { port: number }).port}`;
});
after(() => server.close());

test('/auth/me says whether you\'re an admin', async () => {
  const me = async (payload: object) =>
    (await (await fetch(`${base}/auth/me`, { headers: { cookie: `${SESSION_COOKIE}=${seal(SECRET, { sub: 'x', name: 'X', idToken: 't', ...payload }, 60)}` } })).json()) as { admin: boolean };
  assert.equal((await me({ email: 'ada@example.com' })).admin, true);
  assert.equal((await me({ email: 'ada@example.com', verified: false })).admin, false);
  assert.equal((await me({ email: 'bob@example.com' })).admin, false);
});

test("signing in mirrors it into Keycloak's role: granted to an admin, taken from anyone else", async () => {
  const synced: [string, boolean][] = [];
  const roles = { syncQuietly: (sub: string, admin: boolean) => synced.push([sub, admin]) } as unknown as AdminRoleSync;
  const signIn = async (sub: string, email: string, emailVerified: boolean | null) => {
    const handler = createHandler(config, async () => ({ sub, name: sub, email, emailVerified, idToken: 't', sessionSeconds: 60 }), undefined, roles);
    const s = createServer((req, res) => void handler(req, res));
    await new Promise<void>((r) => s.listen(0, r));
    const at = `http://127.0.0.1:${(s.address() as { port: number }).port}`;
    try {
      const r = await fetch(`${at}/auth/login`, { redirect: 'manual' });
      const state = new URL(r.headers.get('location')!).searchParams.get('state');
      const jar = r.headers.getSetCookie()[0].split(';')[0];
      const back = await fetch(`${at}/auth/callback?code=c&state=${state}`, { redirect: 'manual', headers: { cookie: jar } });
      const session = back.headers.getSetCookie().find((c) => c.startsWith(`${SESSION_COOKIE}=`))!.split(';')[0];
      return ((await (await fetch(`${at}/auth/me`, { headers: { cookie: session } })).json()) as { admin: boolean }).admin;
    } finally {
      s.close();
    }
  };
  assert.equal(await signIn('ada', 'ada@example.com', true), true);
  assert.equal(await signIn('bob', 'bob@example.com', true), false);
  assert.equal(await signIn('eve', 'ada@example.com', false), false, 'the admin\'s address, not vouched for');
  assert.deepEqual(synced, [['ada', true], ['bob', false], ['eve', false]]);
});
