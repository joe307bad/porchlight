import { Link, Outlet, useLocation } from 'react-router';
import { BLOG, ROOT, SITE_NAME } from '../content.ts';

const navClass = (on: boolean) => (on ? 'font-semibold underline' : 'underline');

export function Root() {
  const { pathname } = useLocation();
  const inBlog = pathname === BLOG || pathname.startsWith(`${BLOG}/`);
  return (
    <div className="min-h-screen">
      <header className="border-b border-gray-300">
        <div className="mx-auto flex max-w-6xl items-center gap-6 px-4 py-3">
          <Link to={ROOT} className="font-bold">
            {SITE_NAME}
          </Link>
          <nav className="flex gap-4">
            <Link to={ROOT} className={navClass(!inBlog)}>
              Docs
            </Link>
            <Link to={BLOG} className={navClass(inBlog)}>
              Blog
            </Link>
          </nav>
          {/* The game has the rest of the origin: a whole page load, not the router. */}
          <a href="/" className="ml-auto underline">
            Play Porchlight
          </a>
        </div>
      </header>
      <Outlet />
    </div>
  );
}

export function NotFound() {
  return (
    <main className="mx-auto max-w-3xl px-4 py-10">
      <h1 className="mb-4 text-3xl font-bold">Not found</h1>
      <p className="my-4">
        There is no page here. <Link to={ROOT} className="underline">Go to the docs</Link>.
      </p>
    </main>
  );
}
