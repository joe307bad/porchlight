// How the map is keeping up: frames a second, the main thread's share of each frame, and the resolution the
// governor has settled on. Read once a second, so it costs nothing to show.

import { useEffect, useState } from 'react';
import type { MapView, PerfStats } from '../gl/view.ts';

export function PerfBadge({ view }: { view: MapView }) {
  const [p, setP] = useState<PerfStats>({ ...view.perf });
  const [open, setOpen] = useState(false);
  useEffect(() => {
    const t = setInterval(() => setP({ ...view.perf }), 1000);
    return () => clearInterval(t);
  }, [view]);
  const good = p.fps >= 58 || p.frameMs <= 17.5;
  return (
    <button className={`perf ${good ? 'good' : 'bad'}`} onClick={() => setOpen(!open)} title="Frames a second (click for more)">
      {p.fps} fps
      {open && (
        <span className="perf-more">
          {' '}
          · {p.frameMs.toFixed(1)} ms a frame · JS {p.cpuMs.toFixed(1)} ms · {p.slow} slow · ×{p.dpr} res · {p.drawCalls} draws · {p.instances.toLocaleString()} drawn
        </span>
      )}
    </button>
  );
}
