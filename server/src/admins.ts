// Who's an admin. Anyone can host Porchlight, so admins are a setting, not code: ADMIN_EMAILS (comma-separated,
// in the server's .env; in production deploy.sh reads it from Secrets Manager). Signing in with one of those
// addresses (a verified one) makes you an admin; nobody else is, ever.
//
// Keycloak has a realm role `admin` (infra/keycloak/init-keycloak.sh) kept in step with the list, so the
// admin console shows who they are: each sign-in grants it to an admin and takes it from anyone else, and the
// server takes it from anyone not on the list when it starts. The list is what counts. A Keycloak that can't
// be reached costs only the mirror, never a sign-in.
//
// Admin-only so far: the street editor (Manage's "Edit streets" and /mp/edit/*). Manage hides what's
// admin-only from everyone else (`<AdminOnly>`), and the server refuses it too.

import type { SessionPayload } from './app.ts';

export const ADMIN_ROLE = 'admin';

/** ADMIN_EMAILS as a set of lower-cased addresses. */
export function adminEmailsFrom(raw: string | undefined): Set<string> {
  return new Set(
    (raw ?? '')
      .split(',')
      .map((s) => s.trim().toLowerCase())
      .filter((s) => s.includes('@')),
  );
}

/** Is this signed-in person an admin? Their address is on the list, and the identity provider vouched for it. */
export function isAdmin(session: Pick<SessionPayload, 'email' | 'verified'> | null | undefined, admins: Set<string>): boolean {
  if (!session?.email || session.verified === false) return false;
  return admins.has(session.email.toLowerCase());
}

export interface RoleSyncOptions {
  /** The realm as this server reaches it, e.g. http://keycloak:8080/realms/porchlight. */
  realmUrl: string;
  clientId: string;
  clientSecret: string;
  fetch?: typeof fetch;
  log?: (line: string) => void;
}

/**
 * Keycloak's `admin` role, kept in step with ADMIN_EMAILS through the admin API, as the web client's service
 * account (it has realm-management's view-users and manage-users: init-keycloak.sh).
 */
export class AdminRoleSync {
  private readonly f: typeof fetch;
  private readonly log: (line: string) => void;
  private readonly adminBase: string;
  private readonly o: RoleSyncOptions;

  constructor(o: RoleSyncOptions) {
    this.o = o;
    this.f = o.fetch ?? fetch;
    this.log = o.log ?? ((l) => console.warn(l));
    // http://host/realms/x → http://host/admin/realms/x
    this.adminBase = o.realmUrl.replace(/\/realms\/([^/]+)\/?$/, '/admin/realms/$1');
  }

  private async token(): Promise<string> {
    const res = await this.f(`${this.o.realmUrl}/protocol/openid-connect/token`, {
      method: 'POST',
      headers: { 'content-type': 'application/x-www-form-urlencoded' },
      body: new URLSearchParams({ grant_type: 'client_credentials', client_id: this.o.clientId, client_secret: this.o.clientSecret }),
      signal: AbortSignal.timeout(10_000),
    });
    if (!res.ok) throw new Error(`service account token: ${res.status}`);
    return ((await res.json()) as { access_token: string }).access_token;
  }

  private async call(token: string, method: string, path: string, body?: unknown): Promise<unknown> {
    const res = await this.f(`${this.adminBase}${path}`, {
      method,
      headers: { authorization: `Bearer ${token}`, ...(body !== undefined ? { 'content-type': 'application/json' } : {}) },
      body: body !== undefined ? JSON.stringify(body) : undefined,
      signal: AbortSignal.timeout(10_000),
    });
    if (!res.ok) throw new Error(`${method} ${path}: ${res.status}`);
    return res.status === 204 ? null : res.json().catch(() => null);
  }

  /** Give the user (Keycloak's id: the session's `sub`) the role if `admin`, else take it away. */
  async sync(sub: string, admin: boolean): Promise<'granted' | 'revoked' | 'unchanged'> {
    const t = await this.token();
    const role = (await this.call(t, 'GET', `/roles/${ADMIN_ROLE}`)) as { id: string; name: string };
    const has = ((await this.call(t, 'GET', `/users/${encodeURIComponent(sub)}/role-mappings/realm`)) as { name: string }[]).some((r) => r.name === ADMIN_ROLE);
    if (admin === has) return 'unchanged';
    await this.call(t, admin ? 'POST' : 'DELETE', `/users/${encodeURIComponent(sub)}/role-mappings/realm`, [{ id: role.id, name: role.name }]);
    return admin ? 'granted' : 'revoked';
  }

  /** Take the role from everyone who has it and isn't on the list (the server's start). Returns who lost it. */
  async sweep(admins: Set<string>): Promise<string[]> {
    const t = await this.token();
    const role = (await this.call(t, 'GET', `/roles/${ADMIN_ROLE}`)) as { id: string; name: string };
    const holders = (await this.call(t, 'GET', `/roles/${ADMIN_ROLE}/users?max=1000`)) as { id: string; email?: string; emailVerified?: boolean }[];
    const gone: string[] = [];
    for (const u of holders) {
      if (u.email && u.emailVerified !== false && admins.has(u.email.toLowerCase())) continue;
      await this.call(t, 'DELETE', `/users/${encodeURIComponent(u.id)}/role-mappings/realm`, [{ id: role.id, name: role.name }]);
      gone.push(u.email ?? u.id);
    }
    return gone;
  }

  /** `sync`, never throwing: logged instead (a sign-in never waits on, or fails for, the mirror). */
  syncQuietly(sub: string, admin: boolean): void {
    this.sync(sub, admin).then(
      (r) => r !== 'unchanged' && this.log(`admins: ${ADMIN_ROLE} role ${r} for ${sub}`),
      (err) => this.log(`admins: couldn't keep Keycloak's ${ADMIN_ROLE} role in step for ${sub}: ${(err as Error).message}`),
    );
  }
}
