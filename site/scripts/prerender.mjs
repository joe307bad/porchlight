// After the client and server builds: every route written out as its own page
// (dist/docs/feed/index.html and so on; every route is under /docs, and dist/ is
// laid out as the origin is), with its title, description and OG
// tags in the head, and its OG image (dist/og/...png) drawn.
//
// SITE_URL (no trailing slash) is where the site will be served: OG images need
// whole URLs. Default: http://localhost:4173 (vite preview). CI: https://porchlight.joebad.com.

import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { OG_HEIGHT, OG_WIDTH, ogImage } from './og.mjs';

const root = fileURLToPath(new URL('..', import.meta.url));
const dist = join(root, 'dist');
const site = (process.env.SITE_URL ?? 'http://localhost:4173').replace(/\/+$/, '');

const { render, allRoutes, ogPath, ROOT, SITE_NAME } = await import(join(root, 'dist-ssr', 'entry-server.js'));
// Vite's page, read before the home page (/docs, the same file) is written over it.
const template = readFileSync(join(dist, ROOT, 'index.html'), 'utf8');

const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

function head(route) {
  const title = route.path === ROOT ? SITE_NAME : `${route.title} · ${SITE_NAME}`;
  const url = `${site}${route.path}`;
  const image = `${site}${ogPath(route.path)}`;
  return [
    `<title>${esc(title)}</title>`,
    `<meta name="description" content="${esc(route.description)}" />`,
    `<link rel="canonical" href="${esc(url)}" />`,
    `<meta property="og:type" content="${route.path.startsWith('/blog/') ? 'article' : 'website'}" />`,
    `<meta property="og:site_name" content="${esc(SITE_NAME)}" />`,
    `<meta property="og:title" content="${esc(route.title)}" />`,
    `<meta property="og:description" content="${esc(route.description)}" />`,
    `<meta property="og:url" content="${esc(url)}" />`,
    `<meta property="og:image" content="${esc(image)}" />`,
    `<meta property="og:image:width" content="${OG_WIDTH}" />`,
    `<meta property="og:image:height" content="${OG_HEIGHT}" />`,
    `<meta property="og:image:alt" content="${esc(route.title)}" />`,
    `<meta name="twitter:card" content="summary_large_image" />`,
    `<meta name="twitter:title" content="${esc(route.title)}" />`,
    `<meta name="twitter:description" content="${esc(route.description)}" />`,
    `<meta name="twitter:image" content="${esc(image)}" />`,
  ].join('\n    ');
}

const write = (file, data) => {
  mkdirSync(dirname(file), { recursive: true });
  writeFileSync(file, data);
};

const routes = allRoutes();
// `/` is the game's (the header's way back to it), not this site's.
const known = new Set(['/', ...routes.map((r) => r.path)]);
/** Links within the site to no page: [from, to]. A build with any fails. */
const broken = [];
const started = performance.now();
for (const route of routes) {
  const body = render(route.path);
  for (const [, href] of body.matchAll(/href="(\/[^"#?]*)/g)) {
    const to = href.replace(/\/+$/, '') || '/';
    if (!known.has(to)) broken.push([route.path, href]);
  }
  const html = template.replace('<!--head-->', head(route)).replace('<!--app-->', body);
  // /docs/feed → dist/docs/feed/index.html; the 404 page as dist/docs/404.html (Caddy serves it for a miss under /docs).
  if (route.path === `${ROOT}/404`) write(join(dist, ROOT, '404.html'), html);
  else write(join(dist, route.path, 'index.html'), html);
  write(join(dist, ogPath(route.path)), await ogImage({ ...route, site: SITE_NAME }));
}
rmSync(join(root, 'dist-ssr'), { recursive: true, force: true });
if (broken.length) {
  for (const [from, to] of broken) console.error(`broken link: ${from} → ${to}`);
  process.exit(1);
}
console.log(`prerendered ${routes.length} pages and their OG images (${OG_WIDTH}×${OG_HEIGHT}) in ${((performance.now() - started) / 1000).toFixed(1)} s, for ${site}`);
