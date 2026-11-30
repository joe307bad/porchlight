// What only admins see (server/src/admins.ts: ADMIN_EMAILS). /auth/me says whether you're one; the app puts it in
// AdminContext, and <AdminOnly> shows its children to admins alone. The server refuses the same things to everyone
// else, so this only keeps the screen tidy: it isn't the lock.

import { createContext, useContext, type ReactNode } from 'react';

export const AdminContext = createContext(false);

/** Are you an admin (as /auth/me said)? */
export const useAdmin = (): boolean => useContext(AdminContext);

/** Its children for admins; `otherwise` (nothing by default) for everyone else. */
export function AdminOnly({ children, otherwise = null }: { children: ReactNode; otherwise?: ReactNode }) {
  return <>{useAdmin() ? children : otherwise}</>;
}
