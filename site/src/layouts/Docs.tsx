import { useEffect, useState } from 'react';
import { Link, NavLink, Outlet, useLocation } from 'react-router';
import { navTree, readingOrder, sectionOf, type Doc, type NavNode } from '../content.ts';

function Entries({ nodes, depth }: { nodes: NavNode[]; depth: number }) {
  return (
    <ul className={depth ? 'ml-3 border-l border-gray-300 pl-3' : ''}>
      {nodes.map((n) => (
        <li key={n.doc.path} className="my-1">
          <NavLink
            to={n.doc.path}
            end
            className={({ isActive }) => `${isActive ? 'font-semibold underline' : 'hover:underline'} ${n.children.length ? 'font-medium' : ''}`}
          >
            {n.doc.title}
          </NavLink>
          {n.children.length > 0 && <Entries nodes={n.children} depth={depth + 1} />}
        </li>
      ))}
    </ul>
  );
}

export function Sidebar() {
  return (
    <nav aria-label="Docs" className="text-sm">
      <Entries nodes={navTree()} depth={0} />
    </nav>
  );
}

// On a phone the sidebar is a bottom sheet, opened by a button in the bottom-right
// corner and closed by the backdrop, Escape, or following a link; from md up it is
// the sticky column beside the page.
export function DocsLayout() {
  const [open, setOpen] = useState(false);
  const { pathname } = useLocation();
  useEffect(() => setOpen(false), [pathname]);
  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false);
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open]);
  return (
    <div className="mx-auto flex max-w-6xl flex-col gap-8 px-4 py-8 md:flex-row">
      <div
        aria-hidden="true"
        onClick={() => setOpen(false)}
        className={`fixed inset-0 z-40 bg-black/40 transition-opacity md:hidden ${open ? 'opacity-100' : 'pointer-events-none opacity-0'}`}
      />
      <aside
        id="docs-nav"
        className={`fixed inset-x-0 bottom-0 z-50 max-h-[75vh] overflow-y-auto rounded-t-2xl border-t border-gray-300 bg-white px-4 pt-2 pb-24 shadow-2xl transition-transform duration-200 ${open ? 'translate-y-0' : 'invisible translate-y-full'} md:visible md:sticky md:inset-auto md:top-4 md:z-auto md:max-h-[calc(100vh-2rem)] md:w-64 md:shrink-0 md:translate-y-0 md:rounded-none md:border-0 md:bg-transparent md:p-0 md:shadow-none md:transition-none`}
      >
        <div className="mx-auto mb-3 h-1.5 w-10 rounded-full bg-gray-300 md:hidden" />
        <Sidebar />
      </aside>
      <button
        type="button"
        aria-controls="docs-nav"
        aria-expanded={open}
        aria-label={open ? 'Close the docs menu' : 'Open the docs menu'}
        onClick={() => setOpen((o) => !o)}
        className="fixed right-4 bottom-4 z-[60] flex h-14 w-14 items-center justify-center rounded-full bg-gray-900 text-white shadow-lg active:scale-95 md:hidden"
      >
        <svg viewBox="0 0 24 24" width="24" height="24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true">
          {open ? <path d="M6 6l12 12M18 6L6 18" /> : <path d="M4 7h16M4 12h16M4 17h16" />}
        </svg>
      </button>
      <main className="min-w-0 max-w-3xl flex-1">
        <Outlet />
      </main>
    </div>
  );
}

export function DocPage({ doc }: { doc: Doc }) {
  const order = readingOrder();
  const i = order.findIndex((d) => d.path === doc.path);
  const prev = i > 0 ? order[i - 1] : null;
  const next = i >= 0 && i < order.length - 1 ? order[i + 1] : null;
  const { Component } = doc;
  return (
    <article>
      <p className="text-sm text-gray-600">{sectionOf(doc)}</p>
      <h1 className="mt-2 mb-4 text-3xl font-bold">{doc.title}</h1>
      {doc.description && <p className="my-4 text-lg leading-7 text-gray-700">{doc.description}</p>}
      <Component />
      <nav className="mt-12 flex justify-between gap-4 border-t border-gray-300 pt-4 text-sm">
        <span>{prev && <Link to={prev.path} className="underline">← {prev.title}</Link>}</span>
        <span>{next && <Link to={next.path} className="underline">{next.title} →</Link>}</span>
      </nav>
    </article>
  );
}
