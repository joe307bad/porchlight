// The routes, nested, all under /docs: the site's frame (header) round everything;
// the sidebar round each doc (/docs itself is the introduction, the home page);
// under /docs/blog the blog's index and its posts.

import { MDXProvider } from '@mdx-js/react';
import { useEffect } from 'react';
import { Route, Routes, useLocation } from 'react-router';
import { docs, metaFor, posts, ROOT, SITE_NAME } from './content.ts';
import { components } from './mdx-components.tsx';
import { BlogIndex, BlogLayout, BlogPost } from './layouts/Blog.tsx';
import { DocPage, DocsLayout } from './layouts/Docs.tsx';
import { NotFound, Root } from './layouts/Root.tsx';

/** Keeps the tab's title in step with the page, and starts each new page at its top (or its #anchor). */
function OnNavigate() {
  const { pathname, hash } = useLocation();
  useEffect(() => {
    const m = metaFor(pathname);
    document.title = m.path === ROOT ? SITE_NAME : `${m.title} · ${SITE_NAME}`;
    if (hash) document.getElementById(decodeURIComponent(hash.slice(1)))?.scrollIntoView();
    else window.scrollTo(0, 0);
  }, [pathname, hash]);
  return null;
}

export function App() {
  return (
    <MDXProvider components={components}>
      <OnNavigate />
      <Routes>
        <Route path="docs" element={<Root />}>
          <Route element={<DocsLayout />}>
            {docs.map((d) => (
              <Route
                key={d.path}
                index={d.path === ROOT}
                path={d.path === ROOT ? undefined : d.path.slice(ROOT.length + 1)}
                element={<DocPage doc={d} />}
              />
            ))}
          </Route>
          <Route path="blog" element={<BlogLayout />}>
            <Route index element={<BlogIndex />} />
            {posts.map((p) => (
              <Route key={p.slug} path={p.slug} element={<BlogPost post={p} />} />
            ))}
          </Route>
          <Route path="*" element={<NotFound />} />
        </Route>
        <Route path="*" element={<Root />}>
          <Route path="*" element={<NotFound />} />
        </Route>
      </Routes>
    </MDXProvider>
  );
}
