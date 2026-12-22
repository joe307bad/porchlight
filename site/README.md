# site: the sim docs and blog

A static site with the docs for building a UI on top of the town simulation, and a blog. It's Vite, React and MDX,
styled with nothing but a few Tailwind classes, and prerendered to plain HTML, one page per route, each with its own
OG image. It's live at https://porchlight.joebad.com/docs: the whole site is under `/docs` (the game has the rest of
the origin), with the introduction as its home page and the blog at `/docs/blog`.

```sh
npm install
npm run dev        # http://localhost:5173/docs (drawn in the browser, no prerender)
npm run build      # dist/docs/: every page as HTML, and dist/docs/og/**.png
npm run preview    # serve it at http://localhost:4173/docs
npm run typecheck
node scripts/check-mdx.mjs   # compile every MDX page, without building
```

`SITE_URL` (no trailing slash) is where the built site will be served, for the OG tags' whole URLs:
`SITE_URL=https://example.com npm run build`. It defaults to `http://localhost:4173`.

## Deploying

`.github/workflows/site.yml` builds the site and copies `dist/` to the box's `/opt/porchlight/docs`, which Caddy serves
at `/docs` (`infra/docker/Caddyfile`). It runs on a push to `main` that changes `site/`, and its first step checks the
push's commits again, so the site is only rebuilt when something in it changed. Run it by hand to rebuild anyway. The
game's deploy (`deploy.yml`) never touches the docs.

## Where things are

| Path | What it is |
| --- | --- |
| `src/content/docs/**.mdx` | The docs. `feed/positions-frame.mdx` is `/docs/feed/positions-frame`, and a folder's `index.mdx` is the folder's own page (`/docs/feed`) and names its section in the sidebar. |
| `src/content/blog/YYYY-MM-DD-slug.mdx` | Blog posts, at `/docs/blog/slug`, newest first. |
| `src/content.ts` | Finds the pages, builds the sidebar and the list of routes. |
| `src/App.tsx` | The routes, nested under `/docs`: the site's frame, then the docs (with the sidebar) and `/docs/blog`. |
| `src/layouts/` | The frame, the docs layout (sidebar, previous and next) and the blog's pages. |
| `src/mdx-components.tsx` | The Tailwind classes on MDX's elements, and `<Note>`. |
| `scripts/prerender.mjs` | Writes every route out as HTML with its head (title, description, OG and Twitter tags). |
| `scripts/og.mjs` | Draws a page's OG image: Satori to SVG, resvg to a 2400 × 1260 PNG. |

## Writing a page

Every page starts with frontmatter:

```mdx
---
title: The positions frame
description: One sentence. It's the page's meta description, and it's on its OG image.
order: 3
---
```

- **Docs:** `order` puts the page in its place in the sidebar (lowest first).
- **Blog posts:** use `date: YYYY-MM-DD` and `author` instead of `order`.
- **Headings:** the layout prints the title, so start the body at `##`.
- **Links:** within the site, link by absolute path, such as `[the feed](/docs/feed)`.
- **MDX:** `{`, `}`, `<` and `>` in prose are JSX. Put them in backticks or escape them. Inside a table cell, write
  `|` as `\|`.
