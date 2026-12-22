// Porchlight in Three.js, served at /three/. Like Manage it has to be on the game's own origin: every /mp route wants
// the session cookie and turns away a foreign Origin (site/src/content/docs/signing-in).
//
// `npm run dev` serves it at http://localhost:5175/three/ with /auth and /mp passed to the server on :3017, and the
// Origin rewritten to the server's APP_URL on the way, so POST /mp/traffic/focus and /mp/goto are taken too
// (docs: getting-started/running-locally, "Serving your own UI"). Sign in on the game at localhost:5173 first.
// `?mock=1` runs it with no server at all: a made-up county, as busy as you like (`&busy=4`).
//
// `npm run build` writes dist/, which unity/Tools~/serve.mjs serves at /three/ beside the game (./dev.sh builds it).

import react from '@vitejs/plugin-react';
import { defineConfig, type ProxyOptions } from 'vite';

const APP_URL = process.env.APP_URL ?? 'http://localhost:5173';

const toServer: ProxyOptions = {
  target: `http://127.0.0.1:${process.env.SERVER_PORT ?? 3017}`,
  ws: true,
  configure: (proxy) => {
    proxy.on('proxyReq', (req) => {
      if (req.getHeader('origin')) req.setHeader('origin', APP_URL);
    });
    // The town's room is a WebSocket: its upgrade carries an Origin too.
    proxy.on('proxyReqWs', (req) => {
      if (req.getHeader('origin')) req.setHeader('origin', APP_URL);
    });
  },
};

export default defineConfig({
  base: '/three/',
  plugins: [react()],
  build: { outDir: 'dist', chunkSizeWarningLimit: 1200, emptyOutDir: true, target: 'es2022', sourcemap: false },
  worker: { format: 'es' },
  server: {
    port: 5175,
    host: process.env.HOST ?? '127.0.0.1',
    proxy: { '/auth': toServer, '/mp': toServer },
  },
});
