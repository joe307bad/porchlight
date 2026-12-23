// The routes, all under /auth on the app's own origin (Caddy in production,
// unity/Tools~/serve.mjs in dev), so the cookies are first-party:
//
//   GET  /auth/login?returnTo=/#seed=x   off to Keycloak (and on to Google)
//   GET  /auth/callback                  back from Keycloak: set the session cookie
//   GET  /auth/me                        who's signed in (200), or 401
//   POST /auth/logout                    clear the cookie, end the Keycloak session
//   GET  /auth/health
//   POST /auth/errors                    the game's exceptions and the page's script errors, logged (clientErrors.ts)
//
// The desktop app (desktop/, no browser cookies of its own) signs in through
// the system browser and a loopback address, as native apps do (RFC 8252):
//
//   GET  /auth/login?native=<port>&challenge=<S256 of a verifier>
//        the same handshake, but at the end the browser goes to
//        http://127.0.0.1:<port>/?code=<one-time code> (no cookie set there)
//   POST /auth/native {code, verifier}
//        the app trades the code (one use, two minutes) and the verifier only
//        it knows for the session value, which it then sends as the cookie
//
// The phone and Mac app (mac/) does the same from the system's sign-in sheet
// (ASWebAuthenticationSession), which can't listen on a port: it asks with
// native=app, and the browser comes back to its own URL scheme instead,
// porchlight-county://auth?code=… (fixed here, so it can't be sent anywhere else).
//
// A desktop sign-in's handshake is also kept here, under its state, not only
// in the pl_signin cookie: the app may be set to another address for this
// server than APP_URL (http://devbox:5173 behind https://devbox.<tailnet>.ts.net),
// so the cookie is set on a host the callback, at APP_URL, never sees. Without
// it the callback couldn't tell it was the app's, and the browser played instead.
// (The app's own PKCE challenge still guards the session, as it always has.)
//
// Two cookies, both HttpOnly + SameSite=Lax (+ Secure over HTTPS):
//   pl_signin   the in-flight handshake (state, nonce, PKCE verifier), 10 minutes, /auth only
//   pl_session  who signed in and their id token, for as long as Keycloak's session

import type { IncomingMessage, ServerResponse } from 'node:http';
import type { Config } from './config.ts';
import { clearCookie, parseCookies, seal, serializeCookie, unseal } from './cookies.ts';
import { isAdmin, type AdminRoleSync } from './admins.ts';
import { describeErrors, MAX_BODY, parseErrorReport, ReportLimiter } from './clientErrors.ts';
import { authorizeUrl, codeChallenge, exchangeCode, logoutUrl, randomToken, type Identity } from './oidc.ts';

export const SESSION_COOKIE = 'pl_session';
export const SIGNIN_COOKIE = 'pl_signin';
const SIGNIN_TTL = 600;
/** How long the desktop app has to trade its code for the session (ms). */
const HANDOFF_MS = 120_000;

/** Where a native sign-in goes back to: the desktop app's loopback port, or the Apple app's URL scheme. */
interface Native {
  port?: number;
  app?: true;
  challenge: string;
}

/** The Apple app's way back (mac/PorchlightCounty/SignIn.swift). */
export const APP_CALLBACK = 'porchlight-county://auth';

interface Pending {
  state: string;
  nonce: string;
  verifier: string;
  returnTo: string;
  native?: Native;
}

interface Handoff {
  payload: SessionPayload;
  seconds: number;
  challenge: string;
  until: number;
}

/** A native app's way back (a loopback port, or `app`) and PKCE challenge, if this is its sign-in; null if it isn't, 'bad' if they're malformed. */
export function nativeOf(port: string | null, challenge: string | null): Native | null | 'bad' {
  if (port === null && challenge === null) return null;
  if (!challenge || !/^[A-Za-z0-9_-]{43}$/.test(challenge)) return 'bad';
  if (port === 'app') return { app: true, challenge };
  const n = Number(port);
  if (!Number.isInteger(n) || n < 1024 || n > 65535) return 'bad';
  return { port: n, challenge };
}

async function readJson(req: IncomingMessage, limit = 4096): Promise<Record<string, unknown> | null> {
  let body = '';
  for await (const chunk of req) {
    body += chunk;
    if (body.length > limit) return null;
  }
  try {
    const v = JSON.parse(body);
    return v && typeof v === 'object' ? v : null;
  } catch {
    return null;
  }
}

export interface SessionPayload {
  sub: string;
  name: string;
  email: string | null;
  idToken: string;
  /** The identity provider vouched for `email` (absent in sessions from before it was kept: taken as vouched). */
  verified?: boolean;
}

/** Only ever a path on this site: no scheme, no `//host`, no backslash tricks. */
export function safeReturnTo(raw: string | null): string {
  if (!raw || !raw.startsWith('/') || raw.startsWith('//') || raw.includes('\\')) return '/';
  return raw;
}

type Exchange = (config: Config, code: string, verifier: string, nonce: string) => Promise<Identity>;

export function createHandler(
  config: Config,
  exchange: Exchange = exchangeCode,
  now: () => number = Date.now,
  roles: AdminRoleSync | null = null,
  log: (line: string) => void = (line) => console.log(line),
) {
  const signinCookie = { path: '/auth', secure: config.secureCookies };
  // The desktop app's codes waiting to be traded: in memory, as they last two minutes at most.
  const handoffs = new Map<string, Handoff>();
  // The desktop app's handshakes under way, by state (see the top): ten minutes at most, as the cookie.
  const nativeSignins = new Map<string, { pending: Pending; until: number }>();
  const sweep = () => {
    for (const [code, h] of handoffs) if (h.until <= now()) handoffs.delete(code);
    for (const [state, n] of nativeSignins) if (n.until <= now()) nativeSignins.delete(state);
  };
  const errorReports = new ReportLimiter(undefined, now);

  return async (req: IncomingMessage, res: ServerResponse): Promise<void> => {
    const url = new URL(req.url ?? '/', config.appUrl);
    const cookies = parseCookies(req.headers.cookie);
    const send = (status: number, body: unknown, headers: Record<string, string | string[]> = {}) => {
      res.writeHead(status, { 'content-type': 'application/json', 'cache-control': 'no-store', ...headers });
      res.end(JSON.stringify(body));
    };
    const redirect = (location: string, setCookie: string[] = [], status = 302) => {
      res.writeHead(status, { location, 'cache-control': 'no-store', 'set-cookie': setCookie });
      res.end();
    };
    const session = () => unseal<SessionPayload>(config.sessionSecret, cookies.get(SESSION_COOKIE));

    try {
      if (req.method === 'GET' && url.pathname === '/auth/health') return send(200, { ok: true });

      if (req.method === 'POST' && url.pathname === '/auth/errors') {
        // Anyone may report (an error before sign-in matters as much), so it's held to a few reports a minute an address.
        // Behind Caddy the address is the first X-Forwarded-For.
        const forwarded = req.headers['x-forwarded-for'];
        const address = (Array.isArray(forwarded) ? forwarded[0] : forwarded)?.split(',')[0].trim() || req.socket.remoteAddress || '-';
        if (!errorReports.allow(address)) return send(429, { error: 'too many reports' });
        const report = parseErrorReport(await readJson(req, MAX_BODY), typeof req.headers['user-agent'] === 'string' ? req.headers['user-agent'] : null);
        if (!report) return send(400, { error: 'not an error report' });
        for (const line of describeErrors(report)) log(line);
        res.writeHead(204, { 'cache-control': 'no-store' });
        res.end();
        return;
      }

      if (req.method === 'GET' && url.pathname === '/auth/me') {
        const s = session();
        if (!s) return send(401, { signIn: config.idpHint });
        return send(200, { name: s.name, email: s.email, admin: isAdmin(s, config.adminEmails) });
      }

      if (req.method === 'GET' && url.pathname === '/auth/login') {
        const native = nativeOf(url.searchParams.get('native'), url.searchParams.get('challenge'));
        if (native === 'bad') return send(400, { error: 'bad native sign-in' });
        const pending: Pending = {
          state: randomToken(),
          nonce: randomToken(),
          verifier: randomToken(),
          returnTo: safeReturnTo(url.searchParams.get('returnTo')),
          ...(native ? { native } : {}),
        };
        if (native) {
          sweep();
          nativeSignins.set(pending.state, { pending, until: now() + SIGNIN_TTL * 1000 });
        }
        const cookie = serializeCookie(SIGNIN_COOKIE, seal(config.sessionSecret, pending, SIGNIN_TTL), {
          ...signinCookie,
          maxAge: SIGNIN_TTL,
        });
        return redirect(authorizeUrl(config, pending), [cookie]);
      }

      if (req.method === 'GET' && url.pathname === '/auth/callback') {
        // This browser's handshake, or else the desktop app's under this state (set on another host, see the top).
        const state = url.searchParams.get('state');
        const fromCookie = unseal<Pending>(config.sessionSecret, cookies.get(SIGNIN_COOKIE));
        sweep();
        const held = state ? nativeSignins.get(state) : undefined;
        if (state) nativeSignins.delete(state);
        const pending = fromCookie && fromCookie.state === state ? fromCookie : (held?.pending ?? fromCookie);
        const done = clearCookie(SIGNIN_COOKIE, signinCookie);
        const back = pending?.native?.app ? APP_CALLBACK : pending?.native ? `http://127.0.0.1:${pending.native.port}/` : null;
        const fail = (message: string) =>
          redirect(back ? `${back}?error=${encodeURIComponent(message)}` : `${config.appUrl}/?auth_error=${encodeURIComponent(message)}`, [done]);

        const error = url.searchParams.get('error');
        if (error) return fail(url.searchParams.get('error_description') ?? error);
        const code = url.searchParams.get('code');
        if (!pending || !code || state !== pending.state) {
          return fail('Sign-in was interrupted. Please try again.');
        }
        let identity: Identity;
        try {
          identity = await exchange(config, code, pending.verifier, pending.nonce);
        } catch (err) {
          console.error('sign-in failed:', err);
          return fail('Sign-in failed. Please try again.');
        }
        const payload: SessionPayload = {
          sub: identity.sub,
          name: identity.name,
          email: identity.email,
          idToken: identity.idToken,
          ...(identity.emailVerified === false ? { verified: false } : {}),
        };
        // Keycloak's admin role, in step with ADMIN_EMAILS (granted to an admin, taken from anyone else).
        roles?.syncQuietly(identity.sub, isAdmin(payload, config.adminEmails));
        if (back && pending.native) {
          // A native app: a one-time code to its loopback address or URL scheme, and no cookie in this browser.
          sweep();
          const handoff = randomToken();
          handoffs.set(handoff, { payload, seconds: identity.sessionSeconds, challenge: pending.native.challenge, until: now() + HANDOFF_MS });
          return redirect(`${back}?code=${encodeURIComponent(handoff)}`, [done]);
        }
        const cookie = serializeCookie(SESSION_COOKIE, seal(config.sessionSecret, payload, identity.sessionSeconds), {
          maxAge: identity.sessionSeconds,
          secure: config.secureCookies,
        });
        return redirect(`${config.appUrl}${pending.returnTo}`, [done, cookie]);
      }

      if (req.method === 'POST' && url.pathname === '/auth/native') {
        const body = await readJson(req);
        const code = typeof body?.code === 'string' ? body.code : '';
        const verifier = typeof body?.verifier === 'string' ? body.verifier : '';
        const h = handoffs.get(code);
        // One go only, right verifier or not.
        handoffs.delete(code);
        if (!h || h.until <= now() || codeChallenge(verifier) !== h.challenge) {
          return send(400, { error: 'Sign-in was interrupted. Please try again.' });
        }
        return send(200, {
          session: seal(config.sessionSecret, h.payload, h.seconds, now()),
          seconds: h.seconds,
          name: h.payload.name,
          email: h.payload.email,
          admin: isAdmin(h.payload, config.adminEmails),
        });
      }

      if (req.method === 'POST' && url.pathname === '/auth/logout') {
        const s = session();
        // 303: the browser follows a POST's redirect with a GET.
        return redirect(logoutUrl(config, s?.idToken ?? null), [clearCookie(SESSION_COOKIE, { secure: config.secureCookies })], 303);
      }

      send(404, { error: 'not found' });
    } catch (err) {
      console.error(err);
      send(500, { error: 'internal error' });
    }
  };
}
