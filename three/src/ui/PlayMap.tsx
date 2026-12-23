// A map to look at while playing: a round one in the corner, turned with the camera (where you are, which way
// you're facing, and who's near), and the whole county when it's tapped or M is pressed (dragged, zoomed with the
// wheel or a pinch, M or Esc to close).
//
// Both are Canvas 2D drawings of the county's own data (towns, roads, buildings, parks, highways, the railway and
// its stations), not another WebGL pass: the corner map keeps a north-up picture of the ground round you, redrawn
// only when you've gone a fair way, and each frame turns it and puts the marks on (one drawImage, a few arcs); the
// county map draws its streets again only when it's moved or zoomed.

import { useEffect, useRef, useState } from 'react';
import type { CountyMap, Town } from '../api.ts';
import type { Game } from '../play/game.ts';
import type { World } from '../world.ts';

const INK = {
  country: '#1d2b22',
  town: '#26323d',
  privateTown: '#27322f',
  park: '#2f5c3c',
  building: '#3e4c5a',
  road: ['#e6d29a', '#cfd6de', '#9aa4ad'],
  highway: '#f0a35a',
  rail: '#b59f84',
  station: '#e8c547',
  label: '#e9eef3',
};

/** Each town's streets, buildings and parks as paths (in county tiles), made once. */
interface TownPaths {
  t: Town;
  roads: { path: Path2D; width: number; kind: number }[];
  buildings: Path2D;
  parks: Path2D;
}
interface Picture {
  towns: TownPaths[];
  highways: Path2D;
  rail: Path2D;
  stations: { x: number; y: number; name: string }[];
  bounds: { x0: number; y0: number; x1: number; y1: number };
}

const pictures = new WeakMap<CountyMap, Picture>();
function pictureOf(map: CountyMap): Picture {
  let p = pictures.get(map);
  if (p) return p;
  let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
  const grow = (x: number, y: number) => {
    x0 = Math.min(x0, x);
    y0 = Math.min(y0, y);
    x1 = Math.max(x1, x);
    y1 = Math.max(y1, y);
  };
  const towns = map.towns.map((t) => {
    grow(t.x0, t.y0);
    grow(t.x0 + t.width, t.y0 + t.height);
    const byKind = new Map<string, { path: Path2D; width: number; kind: number }>();
    for (const r of t.roads ?? []) {
      const kind = r[0], width = r[1];
      const key = `${kind}:${width}`;
      let e = byKind.get(key);
      if (!e) byKind.set(key, (e = { path: new Path2D(), width, kind }));
      e.path.moveTo(t.x0 + r[2], t.y0 + r[3]);
      for (let i = 4; i + 1 < r.length; i += 2) e.path.lineTo(t.x0 + r[i], t.y0 + r[i + 1]);
    }
    const buildings = new Path2D();
    for (const b of t.buildings ?? []) buildings.rect(t.x0 + b[1], t.y0 + b[2], b[3] - b[1], b[4] - b[2]);
    const parks = new Path2D();
    for (const pk of t.parks ?? [])
      for (const ring of pk.rings) {
        parks.moveTo(t.x0 + ring[0], t.y0 + ring[1]);
        for (let i = 2; i + 1 < ring.length; i += 2) parks.lineTo(t.x0 + ring[i], t.y0 + ring[i + 1]);
        parks.closePath();
      }
    // Wide streets under narrow ones, so junctions read.
    const roads = [...byKind.values()].sort((a, b) => b.width - a.width);
    return { t, roads, buildings, parks };
  });
  const highways = new Path2D();
  for (const h of map.highways) {
    highways.moveTo(h[0], h[1]);
    for (let i = 2; i + 1 < h.length; i += 2) {
      highways.lineTo(h[i], h[i + 1]);
      grow(h[i], h[i + 1]);
    }
  }
  const rail = new Path2D();
  const stations: Picture['stations'] = [];
  for (const r of [map.rail, map.homeRail]) {
    if (!r || r.points.length < 4) continue;
    rail.moveTo(r.points[0], r.points[1]);
    for (let i = 2; i + 1 < r.points.length; i += 2) rail.lineTo(r.points[i], r.points[i + 1]);
    for (const s of r.stations) stations.push({ x: s.at[0], y: s.at[1], name: s.name });
  }
  for (const s of map.spaces) {
    grow(s.x0, s.y0);
    grow(s.x0 + s.width, s.y0 + s.height);
  }
  p = { towns, highways, rail, stations, bounds: { x0: x0 - 30, y0: y0 - 30, x1: x1 + 30, y1: y1 + 30 } };
  pictures.set(map, p);
  return p;
}

/**
 * The county drawn into `ctx` as it stands transformed (tiles to pixels at `scale` a tile), only what's within
 * `view` (county tiles); buildings once they'd be a couple of pixels.
 */
function drawCounty(ctx: CanvasRenderingContext2D, pic: Picture, scale: number, view: { x0: number; y0: number; x1: number; y1: number }, labels: boolean): void {
  const px = 1 / scale;
  for (const tp of pic.towns) {
    const t = tp.t;
    if (t.x0 > view.x1 || t.y0 > view.y1 || t.x0 + t.width < view.x0 || t.y0 + t.height < view.y0) continue;
    ctx.fillStyle = t.private ? INK.privateTown : INK.town;
    ctx.fillRect(t.x0, t.y0, t.width, t.height);
    ctx.fillStyle = INK.park;
    ctx.fill(tp.parks);
    if (scale > 0.9) {
      ctx.fillStyle = INK.building;
      ctx.fill(tp.buildings);
    }
  }
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';
  ctx.strokeStyle = INK.rail;
  ctx.lineWidth = Math.max(1.6, 2.2 * px);
  ctx.setLineDash([4 * px, 3 * px]);
  ctx.stroke(pic.rail);
  ctx.setLineDash([]);
  ctx.strokeStyle = INK.highway;
  ctx.lineWidth = Math.max(2.4, 3 * px);
  ctx.stroke(pic.highways);
  for (const tp of pic.towns) {
    const t = tp.t;
    if (t.x0 > view.x1 || t.y0 > view.y1 || t.x0 + t.width < view.x0 || t.y0 + t.height < view.y0) continue;
    for (const r of tp.roads) {
      ctx.strokeStyle = INK.road[Math.min(2, r.kind)];
      ctx.lineWidth = Math.max(r.kind === 0 ? 1.6 : 1, r.width * (scale > 2 ? 0.9 : 1.4), px * (r.kind === 0 ? 1.6 : 1));
      ctx.stroke(r.path);
    }
  }
  ctx.fillStyle = INK.station;
  for (const s of pic.stations) {
    ctx.beginPath();
    ctx.arc(s.x, s.y, Math.max(2.2, 3 * px), 0, Math.PI * 2);
    ctx.fill();
  }
  if (labels) {
    // Town names (upright, whatever the turn: drawn in screen space by the caller's own transform).
    ctx.save();
    const m = ctx.getTransform();
    ctx.resetTransform();
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.font = '600 14px system-ui, sans-serif';
    ctx.lineWidth = 4;
    ctx.strokeStyle = 'rgba(10,14,20,0.8)';
    ctx.fillStyle = INK.label;
    for (const tp of pic.towns) {
      const t = tp.t;
      const p = m.transformPoint(new DOMPoint(t.x0 + t.width / 2, t.y0 + t.height / 2));
      ctx.strokeText(t.name, p.x, p.y);
      ctx.fillText(t.name, p.x, p.y);
    }
    if (scale > 1.2) {
      ctx.font = '12px system-ui, sans-serif';
      for (const s of pic.stations) {
        const p = m.transformPoint(new DOMPoint(s.x, s.y));
        ctx.strokeText(s.name, p.x, p.y - 12);
        ctx.fillText(s.name, p.x, p.y - 12);
      }
    }
    ctx.restore();
  }
}

/** The arrow that is you: at (x, y) in pixels, pointing along `angle` (canvas radians, 0 to the right). */
function drawMe(ctx: CanvasRenderingContext2D, x: number, y: number, angle: number, size: number): void {
  ctx.save();
  ctx.translate(x, y);
  ctx.rotate(angle);
  ctx.beginPath();
  ctx.moveTo(size, 0);
  ctx.lineTo(-size * 0.7, size * 0.65);
  ctx.lineTo(-size * 0.35, 0);
  ctx.lineTo(-size * 0.7, -size * 0.65);
  ctx.closePath();
  ctx.fillStyle = '#ffffff';
  ctx.strokeStyle = '#e2525c';
  ctx.lineWidth = 2.5;
  ctx.stroke();
  ctx.fill();
  ctx.restore();
}

/** The other players in view, as dots of their own colours (and names, if `names`). */
function drawPlayers(ctx: CanvasRenderingContext2D, world: World, me: string, toScreen: (x: number, y: number) => [number, number], names: boolean, r: number): void {
  ctx.font = '600 12px system-ui, sans-serif';
  ctx.textAlign = 'center';
  for (const p of world.players()) {
    if (!p.seen || p.id === me) continue;
    const [x, y] = toScreen(p.x, p.y);
    ctx.beginPath();
    ctx.arc(x, y, r, 0, Math.PI * 2);
    ctx.fillStyle = p.color;
    ctx.fill();
    ctx.lineWidth = 1.5;
    ctx.strokeStyle = '#0b0f14';
    ctx.stroke();
    if (names) {
      ctx.lineWidth = 3;
      ctx.strokeStyle = 'rgba(10,14,20,0.85)';
      ctx.strokeText(p.name, x, y - r - 6);
      ctx.fillStyle = '#fff';
      ctx.fillText(p.name, x, y - r - 6);
    }
  }
}

/** The way to your waypoint, dotted in blue from where you are, and its pin: `toScreen` puts county tiles in pixels. */
function drawWay(ctx: CanvasRenderingContext2D, game: Game, toScreen: (x: number, y: number) => [number, number], dpr: number): void {
  const way = game.way, w = game.waypoint;
  if (!w) return;
  if (way) {
    ctx.beginPath();
    const [x0, y0] = toScreen(game.body.x, game.body.y);
    ctx.moveTo(x0, y0);
    for (let i = (game.wayFrom + 1) * 2; i + 1 < way.points.length; i += 2) {
      const [x, y] = toScreen(way.points[i], way.points[i + 1]);
      ctx.lineTo(x, y);
    }
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    ctx.setLineDash([0.1, 7 * dpr]);
    ctx.strokeStyle = 'rgba(8, 20, 40, 0.8)';
    ctx.lineWidth = 7 * dpr;
    ctx.stroke();
    ctx.strokeStyle = '#5b9bff';
    ctx.lineWidth = 4.5 * dpr;
    ctx.stroke();
    ctx.setLineDash([]);
  }
  // A blue pin standing on its spot.
  const [px, py] = toScreen(w.x, w.y);
  const r = 7 * dpr;
  ctx.beginPath();
  ctx.moveTo(px, py);
  ctx.bezierCurveTo(px - r * 0.4, py - r * 1.2, px - r * 1.1, py - r * 1.5, px - r, py - r * 2.3);
  ctx.arc(px, py - r * 2.3, r, Math.PI, 0);
  ctx.bezierCurveTo(px + r * 1.1, py - r * 1.5, px + r * 0.4, py - r * 1.2, px, py);
  ctx.fillStyle = '#3d7bff';
  ctx.strokeStyle = '#ffffff';
  ctx.lineWidth = 2 * dpr;
  ctx.fill();
  ctx.stroke();
  ctx.beginPath();
  ctx.arc(px, py - r * 2.3, r * 0.38, 0, Math.PI * 2);
  ctx.fillStyle = '#ffffff';
  ctx.fill();
}

/** How many tiles from the middle to the edge of the corner map: further the faster you go. */
const reachFor = (mode: string) => (mode === 'train' ? 160 : mode === 'car' || mode === 'passenger' ? 75 : 38);

/** The corner map. */
export function MiniMap({ game, world, map, onOpen }: { game: Game; world: World; map: CountyMap; onOpen: () => void }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const c = canvas.current!;
    const ctx = c.getContext('2d')!;
    const pic = pictureOf(map);
    // The north-up picture round where it was last drawn: SPAN times the reach across, so turning and going a way
    // stays within it.
    const SPAN = 3.2;
    const cache = document.createElement('canvas');
    const cctx = cache.getContext('2d')!;
    let at = { x: Infinity, y: Infinity, reach: 0, size: 0 };
    let raf = 0, last = 0;
    let reach = reachFor(game.body.mode);
    const frame = (now: number) => {
      raf = requestAnimationFrame(frame);
      // 30 a second is plenty for a map.
      if (now - last < 32) return;
      last = now;
      const dpr = Math.min(2, devicePixelRatio || 1);
      const css = c.clientWidth;
      if (!css) return;
      const size = Math.round(css * dpr);
      if (c.width !== size) c.width = c.height = size;
      const b = game.body;
      // The reach eases toward what the mode wants, and the picture's redrawn when it's changed much.
      const want = reachFor(b.mode);
      reach += (want - reach) * 0.08;
      const scale = size / 2 / reach; // pixels a tile
      if (Math.hypot(b.x - at.x, b.y - at.y) > reach * 0.5 || Math.abs(reach - at.reach) > at.reach * 0.25 || at.size !== size) {
        const span = reach * SPAN;
        const csize = Math.ceil(span * scale);
        cache.width = cache.height = csize;
        cctx.fillStyle = INK.country;
        cctx.fillRect(0, 0, csize, csize);
        cctx.setTransform(scale, 0, 0, scale, -(b.x - span / 2) * scale, -(b.y - span / 2) * scale);
        drawCounty(cctx, pic, scale, { x0: b.x - span / 2, y0: b.y - span / 2, x1: b.x + span / 2, y1: b.y + span / 2 }, false);
        cctx.resetTransform();
        at = { x: b.x, y: b.y, reach, size };
      }
      // Turned so the camera's forward is up.
      const yaw = game.cam.yaw;
      const turn = -Math.PI / 2 - Math.atan2(Math.cos(yaw), Math.sin(yaw));
      const k = scale / (at.size / 2 / at.reach);
      ctx.resetTransform();
      ctx.fillStyle = INK.country;
      ctx.fillRect(0, 0, size, size);
      ctx.save();
      ctx.translate(size / 2, size / 2);
      ctx.rotate(turn);
      ctx.scale(k, k);
      const cs = at.size / 2 / at.reach;
      ctx.drawImage(cache, -(b.x - (at.x - (at.reach * SPAN) / 2)) * cs, -(b.y - (at.y - (at.reach * SPAN) / 2)) * cs);
      ctx.restore();
      const cos = Math.cos(turn), sin = Math.sin(turn);
      const toScreen = (x: number, y: number): [number, number] => {
        const dx = (x - b.x) * scale, dy = (y - b.y) * scale;
        return [size / 2 + dx * cos - dy * sin, size / 2 + dx * sin + dy * cos];
      };
      drawWay(ctx, game, toScreen, dpr * 0.7);
      drawPlayers(ctx, world, game.character.id, toScreen, false, 4 * dpr);
      // You, pointing the way you face.
      const face = b.mode === 'car' ? b.heading : Math.atan2(Math.cos(b.yaw), Math.sin(b.yaw));
      drawMe(ctx, size / 2, size / 2, face + turn, 8 * dpr);
      // North, on the rim.
      const [nx, ny] = [size / 2 + -size * 0.42 * -sin, size / 2 - size * 0.42 * cos];
      ctx.font = `700 ${11 * dpr}px system-ui, sans-serif`;
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';
      ctx.fillStyle = 'rgba(10,14,20,0.75)';
      ctx.beginPath();
      ctx.arc(nx, ny, 8 * dpr, 0, Math.PI * 2);
      ctx.fill();
      ctx.fillStyle = '#ffd27a';
      ctx.fillText('N', nx, ny + 0.5);
    };
    raf = requestAnimationFrame(frame);
    return () => cancelAnimationFrame(raf);
  }, [game, world, map]);
  return (
    <button className="minimap" onClick={onOpen} title="The map (M)" aria-label="Open the map">
      <canvas ref={canvas} />
    </button>
  );
}

/** The county, over the game: where you are and everyone else, to drag about and zoom. */
export function BigMap({ game, world, map, onClose }: { game: Game; world: World; map: CountyMap; onClose: () => void }) {
  const wrap = useRef<HTMLDivElement>(null);
  const base = useRef<HTMLCanvasElement>(null);
  const marks = useRef<HTMLCanvasElement>(null);
  const [, setTick] = useState(0);
  const cam = useRef({ cx: game.body.x, cy: game.body.y, scale: 0 });
  useEffect(() => {
    const el = wrap.current!;
    const b = base.current!, m = marks.current!;
    const bctx = b.getContext('2d')!, mctx = m.getContext('2d')!;
    const pic = pictureOf(map);
    let drawnKey = '';
    let raf = 0;
    const fit = () => {
      // At first: the whole of your town and round it (about 3 tiles a pixel at most).
      const town = map.towns.find((t) => game.body.x >= t.x0 && game.body.y >= t.y0 && game.body.x < t.x0 + t.width && game.body.y < t.y0 + t.height);
      const span = town ? Math.max(town.width, town.height) * 1.3 : 260;
      cam.current.scale = Math.min(el.clientWidth, el.clientHeight) / span;
    };
    if (!cam.current.scale) fit();
    const frame = () => {
      raf = requestAnimationFrame(frame);
      const dpr = Math.min(2, devicePixelRatio || 1);
      const w = Math.round(el.clientWidth * dpr), h = Math.round(el.clientHeight * dpr);
      for (const c of [b, m])
        if (c.width !== w || c.height !== h) {
          c.width = w;
          c.height = h;
        }
      const { cx, cy, scale } = cam.current;
      const s = scale * dpr;
      const key = `${w}x${h} ${cx.toFixed(2)} ${cy.toFixed(2)} ${s.toFixed(4)}`;
      if (key !== drawnKey) {
        drawnKey = key;
        bctx.resetTransform();
        bctx.fillStyle = INK.country;
        bctx.fillRect(0, 0, w, h);
        bctx.setTransform(s, 0, 0, s, w / 2 - cx * s, h / 2 - cy * s);
        const view = { x0: cx - w / 2 / s, y0: cy - h / 2 / s, x1: cx + w / 2 / s, y1: cy + h / 2 / s };
        drawCounty(bctx, pic, s, view, true);
      }
      mctx.resetTransform();
      mctx.clearRect(0, 0, w, h);
      const toScreen = (x: number, y: number): [number, number] => [w / 2 + (x - cx) * s, h / 2 + (y - cy) * s];
      mctx.scale(1, 1);
      drawWay(mctx, game, toScreen, dpr);
      drawPlayers(mctx, world, game.character.id, toScreen, true, 5 * dpr);
      const bd = game.body;
      const [mx, my] = toScreen(bd.x, bd.y);
      const face = bd.mode === 'car' ? bd.heading : Math.atan2(Math.cos(bd.yaw), Math.sin(bd.yaw));
      drawMe(mctx, mx, my, face, 10 * dpr);
    };
    raf = requestAnimationFrame(frame);

    // Dragged with a finger or the mouse; zoomed with the wheel or a pinch.
    const pointers = new Map<number, { x: number; y: number }>();
    let pinch = 0;
    // A tap or click (not a drag, nor a pinch) sets a waypoint there.
    let pressed: { x: number; y: number; moved: number } | null = null;
    const clampScale = (v: number) => Math.max(0.15, Math.min(14, v));
    const down = (e: PointerEvent) => {
      if ((e.target as HTMLElement).closest('button')) return;
      el.setPointerCapture(e.pointerId);
      pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      pressed = pointers.size === 1 ? { x: e.clientX, y: e.clientY, moved: 0 } : null;
      if (pointers.size === 2) {
        const [a, c] = [...pointers.values()];
        pinch = Math.hypot(a.x - c.x, a.y - c.y);
      }
    };
    const move = (e: PointerEvent) => {
      const p = pointers.get(e.pointerId);
      if (!p) return;
      if (pressed) pressed.moved = Math.max(pressed.moved, Math.hypot(e.clientX - pressed.x, e.clientY - pressed.y));
      const c = cam.current;
      if (pointers.size === 1) {
        c.cx -= (e.clientX - p.x) / c.scale;
        c.cy -= (e.clientY - p.y) / c.scale;
      }
      p.x = e.clientX;
      p.y = e.clientY;
      if (pointers.size === 2) {
        const [a, q] = [...pointers.values()];
        const d = Math.hypot(a.x - q.x, a.y - q.y);
        if (pinch > 0) c.scale = clampScale((c.scale * d) / pinch);
        pinch = d;
      }
    };
    const up = (e: PointerEvent) => {
      const had = pointers.delete(e.pointerId);
      pinch = 0;
      if (had && pressed && pointers.size === 0 && pressed.moved < 6 && e.type === 'pointerup') {
        const c = cam.current;
        const r = el.getBoundingClientRect();
        game.setWaypoint(c.cx + (e.clientX - r.left - r.width / 2) / c.scale, c.cy + (e.clientY - r.top - r.height / 2) / c.scale);
        setTick((t) => t + 1);
      }
      if (pointers.size === 0) pressed = null;
    };
    const wheel = (e: WheelEvent) => {
      e.preventDefault();
      e.stopPropagation();
      const c = cam.current;
      const r = el.getBoundingClientRect();
      // About the pointer: the spot under it stays under it.
      const ox = e.clientX - r.left - r.width / 2, oy = e.clientY - r.top - r.height / 2;
      const wx = c.cx + ox / c.scale, wy = c.cy + oy / c.scale;
      c.scale = clampScale(c.scale * Math.exp(-e.deltaY * 0.0015));
      c.cx = wx - ox / c.scale;
      c.cy = wy - oy / c.scale;
    };
    // M or Esc closes it (and Esc doesn't leave the game while it's open).
    const key = (e: KeyboardEvent) => {
      if (e.code === 'Escape' || e.code === 'KeyM') {
        e.preventDefault();
        e.stopImmediatePropagation();
        onClose();
      }
    };
    el.addEventListener('pointerdown', down);
    el.addEventListener('pointermove', move);
    el.addEventListener('pointerup', up);
    el.addEventListener('pointercancel', up);
    el.addEventListener('wheel', wheel, { passive: false });
    window.addEventListener('keydown', key, true);
    return () => {
      cancelAnimationFrame(raf);
      el.removeEventListener('pointerdown', down);
      el.removeEventListener('pointermove', move);
      el.removeEventListener('pointerup', up);
      el.removeEventListener('pointercancel', up);
      el.removeEventListener('wheel', wheel);
      window.removeEventListener('keydown', key, true);
    };
  }, [game, world, map, onClose]);
  const zoom = (f: number) => {
    cam.current.scale = Math.max(0.15, Math.min(14, cam.current.scale * f));
    setTick((t) => t + 1);
  };
  return (
    <div className="bigmap" ref={wrap} role="dialog" aria-label="The county map">
      <canvas ref={base} />
      <canvas ref={marks} />
      <p className="bigmap-hint">{game.waypoint ? 'Click elsewhere to move your waypoint' : 'Click anywhere for directions there'}</p>
      <div className="bigmap-buttons">
        {game.waypoint && (
          <button
            className="btn"
            onClick={() => {
              game.clearWaypoint();
              setTick((t) => t + 1);
            }}
            title="Clear the waypoint"
          >
            Clear
          </button>
        )}
        <button className="btn" onClick={() => zoom(1.4)} aria-label="Zoom in">
          +
        </button>
        <button className="btn" onClick={() => zoom(1 / 1.4)} aria-label="Zoom out">
          −
        </button>
        <button
          className="btn"
          onClick={() => {
            cam.current.cx = game.body.x;
            cam.current.cy = game.body.y;
            setTick((t) => t + 1);
          }}
          title="Back to where you are"
        >
          Me
        </button>
        <button className="btn btn-primary" onClick={onClose} title="Close the map (M or Esc)">
          Close
        </button>
      </div>
    </div>
  );
}
