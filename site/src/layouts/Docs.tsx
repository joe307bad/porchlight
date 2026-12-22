import { Link, NavLink, Outlet } from 'react-router';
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

export function DocsLayout() {
  return (
    <div className="mx-auto flex max-w-6xl flex-col gap-8 px-4 py-8 md:flex-row">
      <aside className="md:sticky md:top-4 md:max-h-[calc(100vh-2rem)] md:w-64 md:shrink-0 md:overflow-y-auto">
        <Sidebar />
      </aside>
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
