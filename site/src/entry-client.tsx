import { StrictMode } from 'react';
import { createRoot, hydrateRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router';
import { App } from './App.tsx';
import './styles.css';

const root = document.getElementById('root')!;
const app = (
  <StrictMode>
    <BrowserRouter>
      <App />
    </BrowserRouter>
  </StrictMode>
);
// Built, every page comes prerendered (scripts/prerender.mjs): taken over where it is. In `vite` dev, drawn fresh.
if (root.hasChildNodes()) hydrateRoot(root, app);
else createRoot(root).render(app);
