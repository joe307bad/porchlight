// The site: MDX pages (src/content) through Vite, React for the layouts, Tailwind
// for the little styling there is. It's served at /docs on the game's origin
// (https://porchlight.joebad.com/docs), so it's built into dist/docs: dist/ is
// laid out as the origin's paths are. `npm run build` builds the client, then the
// same app for Node (src/entry-server.tsx), then scripts/prerender.mjs writes
// every route out as its own HTML page with its own OG image.

import mdx from '@mdx-js/rollup';
import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import rehypeSlug from 'rehype-slug';
import remarkFrontmatter from 'remark-frontmatter';
import remarkGfm from 'remark-gfm';
import remarkMdxFrontmatter from 'remark-mdx-frontmatter';
import { existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { defineConfig, type Plugin } from 'vite';

/** Where the site is served: the game's origin has everything else. */
const BASE = '/docs/';

/**
 * `vite preview` serves the home page for any path without a trailing slash (/docs), so the prerendered
 * dist/docs/index.html is never reached and React finds another page's HTML to hydrate. This serves each
 * route's own file, as a static host does.
 */
const prerendered = (): Plugin => ({
  name: 'prerendered-pages',
  configurePreviewServer(server) {
    const dist = fileURLToPath(new URL('./dist', import.meta.url));
    server.middlewares.use((req, _res, next) => {
      const [path, query = ''] = (req.url ?? '/').split('?');
      if (path.includes('.')) return next();
      const page = path.replace(/\/+$/, '');
      req.url = existsSync(`${dist}${page}/index.html`) ? `${page}/index.html${query ? `?${query}` : ''}` : `${BASE}404.html`;
      next();
    });
  },
});


export default defineConfig({
  plugins: [
    {
      enforce: 'pre',
      ...mdx({
        providerImportSource: '@mdx-js/react',
        remarkPlugins: [remarkGfm, remarkFrontmatter, [remarkMdxFrontmatter, { name: 'frontmatter' }]],
        rehypePlugins: [rehypeSlug],
      }),
    },
    react({ include: /\.(mdx|tsx?)$/ }),
    tailwindcss(),
    prerendered(),
  ],
  base: BASE,
  build: { target: 'es2022', outDir: 'dist/docs', emptyOutDir: true },
});
