// In the web game's frame over the game, or opened from the desktop app (docs: recipes/embedding). The game closes
// its frame when the page posts { porchlight: 'manage-close' } to its own origin; Escape does it too, unless something
// in the page used the key first.

export const embedded = (() => {
  try {
    return window.parent !== window;
  } catch {
    return true;
  }
})();

export function backToGame(): void {
  window.parent.postMessage({ porchlight: 'manage-close' }, location.origin);
}

/** The desktop app serves this on 127.0.0.1: bring its window to the front. */
export async function backToApp(): Promise<boolean> {
  try {
    return (await fetch('/app/front', { method: 'POST' })).ok;
  } catch {
    return false;
  }
}

if (embedded) {
  document.documentElement.classList.add('embedded');
  window.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && !e.defaultPrevented) backToGame();
  });
}
