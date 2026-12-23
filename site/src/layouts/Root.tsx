import { Link, Outlet, useLocation } from 'react-router';
import { BLOG, ROOT } from '../content.ts';

const navClass = (on: boolean) => (on ? 'font-semibold underline' : 'underline');

export function Root() {
  const { pathname } = useLocation();
  const inBlog = pathname === BLOG || pathname.startsWith(`${BLOG}/`);
  return (
    <div className="min-h-screen">
      <header className="border-b border-gray-300">
        <div className="mx-auto flex max-w-6xl items-center gap-4 px-4 sm:gap-6 py-3">
          <nav className="flex gap-4 whitespace-nowrap">
            <Link to={ROOT} className={navClass(!inBlog)}>
              Docs
            </Link>
            <Link to={BLOG} className={navClass(inBlog)}>
              Blog
            </Link>
          </nav>
          {/* The game has the rest of the origin: a whole page load, not the router. */}
          <a href="/" className="ml-auto whitespace-nowrap underline">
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
