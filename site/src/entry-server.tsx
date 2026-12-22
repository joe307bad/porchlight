// The app for Node: scripts/prerender.mjs renders each route to HTML with this.

import { StrictMode } from 'react';
import { renderToString } from 'react-dom/server';
import { StaticRouter } from 'react-router';
import { App } from './App.tsx';

export { allRoutes, ogPath, ROOT, SITE_NAME } from './content.ts';

export function render(url: string): string {
  return renderToString(
    <StrictMode>
      <StaticRouter location={url}>
        <App />
      </StaticRouter>
    </StrictMode>,
  );
}
