// Every page the site has, from the MDX under src/content: docs/**.mdx at
// /docs/**, blog/*.mdx at /docs/blog/<slug>. The whole site lives under /docs
// (https://porchlight.joebad.com/docs; the game has the rest of the origin), and
// its home page is the docs' introduction (docs/index.mdx). Each file's frontmatter gives its title,
// description and (docs) order in the sidebar, or (blog) date.
//
// docs/feed/index.mdx is /docs/feed, and names the sidebar's "feed" section.

import type { ComponentType } from 'react';

interface Module {
  default: ComponentType;
  frontmatter?: Record<string, unknown>;
}

export interface Page {
  /** Its URL path, no trailing slash ("/docs/feed/frames"). */
  path: string;
  title: string;
  description: string;
  Component: ComponentType;
}

export interface Doc extends Page {
  /** Its folders under docs/ (["feed"]), and whether it's a folder's index. */
  dirs: string[];
  index: boolean;
  order: number;
}

export interface Post extends Page {
  slug: string;
  /** YYYY-MM-DD. */
  date: string;
  author: string;
}

/** Where the site and the blog live. */
export const ROOT = '/docs';
export const BLOG = '/docs/blog';

const str = (v: unknown, or = ''): string => (typeof v === 'string' ? v : or);

const docModules = import.meta.glob<Module>('./content/docs/**/*.mdx', { eager: true });
const blogModules = import.meta.glob<Module>('./content/blog/*.mdx', { eager: true });

export const docs: Doc[] = Object.entries(docModules)
  .map(([file, m]) => {
    const parts = file.replace('./content/docs/', '').replace(/\.mdx$/, '').split('/');
    const name = parts.pop()!;
    const index = name === 'index';
    const fm = m.frontmatter ?? {};
    const segs = index ? parts : [...parts, name];
    return {
      path: segs.length ? `/docs/${segs.join('/')}` : '/docs',
      title: str(fm.title, name),
      description: str(fm.description),
      Component: m.default,
      dirs: parts,
      index,
      order: typeof fm.order === 'number' ? fm.order : 999,
    };
  })
  .sort((a, b) => a.path.localeCompare(b.path));

export const posts: Post[] = Object.entries(blogModules)
  .map(([file, m]) => {
    const fm = m.frontmatter ?? {};
    // Files are named date-slug.mdx; the URL is the slug alone.
    const slug = file.replace('./content/blog/', '').replace(/\.mdx$/, '').replace(/^\d{4}-\d{2}-\d{2}-/, '');
    return {
      path: `${BLOG}/${slug}`,
      slug,
      title: str(fm.title, slug),
      description: str(fm.description),
      date: str(fm.date),
      author: str(fm.author, 'The Porchlight team'),
      Component: m.default,
    };
  })
  .sort((a, b) => b.date.localeCompare(a.date));

/** A sidebar entry: a page, and (a folder's index) the pages under it. */
export interface NavNode {
  doc: Doc;
  children: NavNode[];
}

/** The docs as the sidebar lists them: each folder under its index page, in `order`, then by title. */
export function navTree(): NavNode[] {
  const byOrder = (a: NavNode, b: NavNode) => a.doc.order - b.doc.order || a.doc.title.localeCompare(b.doc.title);
  const build = (dirs: string[]): NavNode[] => {
    const depth = dirs.length;
    const here = docs.filter((d) => d.dirs.length >= depth && dirs.every((s, i) => d.dirs[i] === s));
    const nodes: NavNode[] = [];
    for (const d of here) {
      if (d.index && d.dirs.length === depth + 1) nodes.push({ doc: d, children: build(d.dirs) });
      else if (!d.index && d.dirs.length === depth) nodes.push({ doc: d, children: [] });
    }
    return nodes.sort(byOrder);
  };
  const root = docs.find((d) => d.index && d.dirs.length === 0);
  const top = build([]);
  return root ? [{ doc: root, children: [] }, ...top] : top;
}

/** The docs in reading order (the sidebar's, flattened): for "previous" and "next". */
export function readingOrder(): Doc[] {
  const out: Doc[] = [];
  const walk = (nodes: NavNode[]) => {
    for (const n of nodes) {
      out.push(n.doc);
      walk(n.children);
    }
  };
  walk(navTree());
  return out;
}

export const SITE_NAME = 'Porchlight Sim Docs';
export const SITE_DESCRIPTION = 'How to build a UI on top of the Porchlight town simulation: the live feed, the sim API, and drawing it all.';

/** The title, description and OG image of every route the site has (what the prerender writes, one page each). */
export interface RouteMeta {
  path: string;
  title: string;
  description: string;
  /** What the OG image says above the title ("Docs · The feed", "Blog · 22 Dec 2026"). */
  eyebrow: string;
}

export function sectionOf(d: Doc): string {
  if (d.dirs.length === 0) return 'Porchlight';
  const index = docs.find((x) => x.index && x.dirs.join('/') === d.dirs.join('/'));
  return d.index ? 'Docs' : `Docs · ${index?.title ?? d.dirs.join(' / ')}`;
}

export function formatDate(date: string): string {
  const d = new Date(`${date}T12:00:00Z`);
  return Number.isNaN(d.getTime()) ? date : d.toLocaleDateString('en-US', { year: 'numeric', month: 'long', day: 'numeric', timeZone: 'UTC' });
}

export function allRoutes(): RouteMeta[] {
  return [
    { path: BLOG, title: 'Blog', description: 'Notes on the simulation, the feed and the UIs built on them.', eyebrow: 'Porchlight' },
    ...docs.map((d) => ({ path: d.path, title: d.title, description: d.description, eyebrow: sectionOf(d) })),
    ...posts.map((p) => ({ path: p.path, title: p.title, description: p.description, eyebrow: `Blog · ${formatDate(p.date)}` })),
    { path: `${ROOT}/404`, title: 'Not found', description: 'There is no page here.', eyebrow: 'Porchlight' },
  ];
}

export function metaFor(path: string): RouteMeta {
  const clean = path.replace(/\/+$/, '') || '/';
  return allRoutes().find((r) => r.path === clean) ?? allRoutes().find((r) => r.path === `${ROOT}/404`)!;
}

/** Where a route's OG image is served ("/docs/og/feed.png"; "/docs/og/index.png" for the home page, /docs). */
export function ogPath(path: string): string {
  return `${ROOT}/og${path.slice(ROOT.length) || '/index'}.png`;
}
