// Everything in the county map that doesn't move (docs: rendering/drawing-the-map), built once into a handful of
// static GPU meshes: the towns' ground, the spaces, highways, railways and stations, parks (with trees), buildings
// raised by what they are, streets by kind and width, roundabouts. Draw calls stay flat however big the county is:
// one mesh per layer, not per street or building. Toggling a layer only hides its mesh.
//
// Order on the ground is kept by small heights (tiles), not by draw order: ground 0, parks, highways, rail, paths,
// streets, main roads, roundabouts, then what's drawn over them each frame.

import * as THREE from 'three';
import type { CountyMap, RailMap } from '../api.ts';
import { PARK, ZONES, measuredAlong, parkArea, streetLabels, type StreetLabel } from '../geo.ts';
import { RibbonBuilder } from './layers.ts';
import { decalMaterial, ribbonMaterial } from './materials.ts';

export const H = {
  park: 0.004,
  highway: 0.008,
  rail: 0.01,
  sleepers: 0.011,
  station: 0.009,
  road: [0.03, 0.025, 0.02] as const,
  rim: 0.04,
  ringRoad: 0.041,
  island: 0.042,
  congestion: 0.06,
  lamp: 0.09,
  focus: 0.12,
};

export const COLORS = {
  background: '#0b0f14',
  ground: '#121a22',
  groundPrivate: '#141b1f',
  edge: '#22303d',
  edgePrivate: '#2f4a3a',
  space: '#26323c',
  road: ['#3a4654', '#2a3440', '#1f2832'] as const,
  highway: '#3a4654',
  railBed: '#6e5d4c',
  sleepers: '#d8ccb6',
  station: '#e8c547',
  stationGround: '#5a5852',
  rim: '#e8a33d',
  island: '#4f8a46',
};

/** Where on the rail each point is (the server's `at`, or measured), for placing trains. */
export interface RailLine {
  rail: RailMap;
  at: number[];
  colours: string[];
}

export interface Still {
  group: THREE.Group;
  /** Toggled by layer. */
  roads: THREE.Object3D;
  zoning: THREE.Object3D[];
  labels: StreetLabel[];
  parkMarks: { x: number; y: number; across: number }[];
  rails: RailLine[];
  bounds: { x0: number; y0: number; x1: number; y1: number };
  /** Each building's roof height (tiles), by town key then index: people indoors are drawn on it. */
  roofs: Map<string, Float32Array>;
  dispose(): void;
}

const mix = (a: string, b: string, t: number) => new THREE.Color(a).lerp(new THREE.Color(b), t);

/** A building's height in tiles (a tile is ~4 m), from what it's for, varied a little by where it is. */
function buildingHeight(b: number[]): number {
  const zone = b[0], kind = b.length > 7 ? b[7] : 0;
  const h = ((Math.imul((b[1] * 73856093) ^ (b[2] * 19349663), 2654435761) >>> 0) % 1000) / 1000;
  const area = (b[3] - b[1]) * (b[4] - b[2]);
  if (kind === 3) return 3.2; // a church
  if (kind === 5 || kind === 4) return 2.4;
  switch (zone) {
    case 0: return 1.2 + h * 0.8;
    case 1: return 2 + h * 1.6;
    case 2: return 1.4 + h * 1.2;
    case 3: return 2.6 + h * (area > 40 ? 6 : 3);
    case 4: return 1.6 + h * 0.8;
    default: return 2.2 + h;
  }
}

export function buildStill(map: CountyMap): Still {
  const group = new THREE.Group();
  const disposers: (() => void)[] = [];
  const own = <T extends THREE.Mesh | THREE.LineSegments | THREE.InstancedMesh>(o: T): T => {
    disposers.push(() => {
      o.geometry.dispose();
      (Array.isArray(o.material) ? o.material : [o.material]).forEach((m) => m.dispose());
    });
    return o;
  };
  let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
  const grow = (x: number, y: number) => {
    x0 = Math.min(x0, x);
    y0 = Math.min(y0, y);
    x1 = Math.max(x1, x);
    y1 = Math.max(y1, y);
  };

  // The towns' ground, and their edges; the spaces between, dashed.
  {
    const pos: number[] = [], col: number[] = [], idx: number[] = [];
    for (const t of map.towns) {
      grow(t.x0, t.y0);
      grow(t.x0 + t.width, t.y0 + t.height);
      const c = new THREE.Color(t.private ? COLORS.groundPrivate : COLORS.ground);
      const n = pos.length / 3;
      pos.push(t.x0, 0, t.y0, t.x0 + t.width, 0, t.y0, t.x0 + t.width, 0, t.y0 + t.height, t.x0, 0, t.y0 + t.height);
      for (let k = 0; k < 4; k++) col.push(c.r, c.g, c.b);
      idx.push(n, n + 2, n + 1, n, n + 3, n + 2);
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    g.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
    g.setIndex(idx);
    group.add(own(new THREE.Mesh(g, new THREE.MeshBasicMaterial({ vertexColors: true, side: THREE.DoubleSide }))));

    const edges = new RibbonBuilder();
    for (const t of map.towns) edges.line([t.x0, t.y0, t.x0 + t.width, t.y0, t.x0 + t.width, t.y0 + t.height, t.x0, t.y0 + t.height], 0, 1, 0.001, t.private ? COLORS.edgePrivate : COLORS.edge, false, true);
    if (!edges.empty) group.add(own(new THREE.Mesh(edges.build(), ribbonMaterial())));

    const dash: number[] = [];
    for (const s of map.spaces) {
      const corners = [s.x0, s.y0, s.x0 + s.width, s.y0, s.x0 + s.width, s.y0 + s.height, s.x0, s.y0 + s.height, s.x0, s.y0];
      for (let k = 0; k + 3 < corners.length; k += 2) dash.push(corners[k], 0.002, corners[k + 1], corners[k + 2], 0.002, corners[k + 3]);
      grow(s.x0, s.y0);
      grow(s.x0 + s.width, s.y0 + s.height);
    }
    if (dash.length) {
      const g2 = new THREE.BufferGeometry();
      g2.setAttribute('position', new THREE.Float32BufferAttribute(dash, 3));
      const lines = new THREE.LineSegments(g2, new THREE.LineDashedMaterial({ color: COLORS.space, dashSize: 4, gapSize: 4 }));
      lines.computeLineDistances();
      group.add(own(lines));
    }
  }

  // Highways and railways.
  const transport = new RibbonBuilder();
  for (const h of map.highways) {
    for (let i = 0; i + 1 < h.length; i += 2) grow(h[i], h[i + 1]);
    transport.line(h, 1.2, 1.6, H.highway, COLORS.highway);
  }
  const rails: RailLine[] = [];
  const stationGround = new RibbonBuilder();
  for (const [r, colours] of [
    [map.rail, ['#c8553d', '#3d5ac8']],
    [map.homeRail, ['#3d8f5a', '#c89a3d']],
  ] as const) {
    if (!r || r.points.length < 4) continue;
    transport.line(r.points, 2.5, 2.6, H.rail, COLORS.railBed);
    transport.line(r.points, 1.8, 1.8, H.sleepers, mix(COLORS.railBed, COLORS.sleepers, 0.55), false);
    for (const st of r.stations) {
      const [bx, by, bw, bh] = st.box;
      stationGround.line([bx, by + bh / 2, bx + bw, by + bh / 2], bh / 2, 0, H.station, COLORS.stationGround, false);
      stationGround.disc(st.at[0], st.at[1], 1.6, 7, H.sleepers + 0.002, new THREE.Color(COLORS.station));
    }
    const at = r.at && r.at.length * 2 === r.points.length ? r.at : measuredAlong(r.points);
    rails.push({ rail: r, at, colours: [...colours] });
  }
  if (!transport.empty) group.add(own(new THREE.Mesh(transport.build(), ribbonMaterial())));
  if (!stationGround.empty) group.add(own(new THREE.Mesh(stationGround.build(), ribbonMaterial())));

  // Land use: parks (with their trees) and buildings.
  const zoning: THREE.Object3D[] = [];
  const parkMarks: Still['parkMarks'] = [];
  {
    const shapes: THREE.Shape[] = [];
    const edge = new RibbonBuilder();
    const trees: number[] = [];
    for (const t of map.towns)
      for (const p of t.parks ?? []) {
        parkMarks.push({ x: t.x0 + p.at[0], y: t.y0 + p.at[1], across: Math.sqrt(parkArea(p)) });
        // Rings winding one way are outlines; the other way, holes (in the first outline).
        const rings = p.rings.filter((r) => r.length >= 6).map((r) => {
          const v: THREE.Vector2[] = [];
          for (let i = 0; i + 1 < r.length; i += 2) v.push(new THREE.Vector2(t.x0 + r[i], t.y0 + r[i + 1]));
          return v;
        });
        if (!rings.length) continue;
        const outerCw = THREE.ShapeUtils.isClockWise(rings[0]);
        const shape = new THREE.Shape(rings[0]);
        for (const ring of rings.slice(1)) {
          if (THREE.ShapeUtils.isClockWise(ring) === outerCw) shapes.push(new THREE.Shape(ring));
          else shape.holes.push(new THREE.Path(ring));
        }
        shapes.push(shape);
        for (const r of p.rings) {
          const pts: number[] = [];
          for (let i = 0; i + 1 < r.length; i += 2) pts.push(t.x0 + r[i], t.y0 + r[i + 1]);
          edge.line(pts, 0.06, 1.2, H.park + 0.001, PARK.edge, false, true);
        }
        // A few trees, scattered through the outline (never in its holes).
        const ring = p.rings[0];
        let bx0 = Infinity, by0 = Infinity, bx1 = -Infinity, by1 = -Infinity;
        for (let i = 0; i + 1 < ring.length; i += 2) {
          bx0 = Math.min(bx0, ring[i]);
          bx1 = Math.max(bx1, ring[i]);
          by0 = Math.min(by0, ring[i + 1]);
          by1 = Math.max(by1, ring[i + 1]);
        }
        const want = Math.min(24, Math.max(1, Math.round(parkArea(p) / 18)));
        let seed = (t.x0 * 31 + p.at[0] * 7 + p.at[1]) | 0;
        const rand = () => ((seed = (Math.imul(seed, 1103515245) + 12345) | 0) >>> 0) / 4294967296;
        for (let k = 0, tries = 0; k < want && tries < want * 6; tries++) {
          const x = bx0 + 1 + rand() * Math.max(0, bx1 - bx0 - 2), y = by0 + 1 + rand() * Math.max(0, by1 - by0 - 2);
          if (!inRings(p.rings, x, y)) continue;
          trees.push(t.x0 + x, t.y0 + y, 0.7 + rand() * 0.6);
          k++;
        }
      }
    if (shapes.length) {
      const g = new THREE.ShapeGeometry(shapes);
      // ShapeGeometry lies in XY: onto the ground (XZ).
      const pos = g.attributes.position as THREE.BufferAttribute;
      const col: number[] = [];
      const c = mix(COLORS.ground, PARK.color, 0.45);
      for (let i = 0; i < pos.count; i++) {
        pos.setXYZ(i, pos.getX(i), H.park, pos.getY(i));
        col.push(c.r, c.g, c.b);
      }
      g.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
      const m = own(new THREE.Mesh(g, new THREE.MeshBasicMaterial({ vertexColors: true, side: THREE.DoubleSide })));
      group.add(m);
      zoning.push(m);
    }
    if (!edge.empty) {
      const m = own(new THREE.Mesh(edge.build(), ribbonMaterial({ opacity: 0.85 })));
      group.add(m);
      zoning.push(m);
    }
    if (trees.length) {
      const crown = new THREE.ConeGeometry(0.9, 2.2, 7);
      crown.translate(0, 1.9, 0);
      const trunk = new THREE.CylinderGeometry(0.15, 0.2, 0.9, 5);
      trunk.translate(0, 0.45, 0);
      const crowns = own(new THREE.InstancedMesh(crown, new THREE.MeshLambertMaterial({ color: '#5cc068' }), trees.length / 3));
      const trunks = own(new THREE.InstancedMesh(trunk, new THREE.MeshLambertMaterial({ color: '#8a6a43' }), trees.length / 3));
      const m = new THREE.Matrix4();
      for (let i = 0; i < trees.length / 3; i++) {
        const s = trees[i * 3 + 2];
        m.makeScale(s, s, s).setPosition(trees[i * 3], 0, trees[i * 3 + 1]);
        crowns.setMatrixAt(i, m);
        trunks.setMatrixAt(i, m);
      }
      group.add(crowns, trunks);
      zoning.push(crowns, trunks);
    }
  }

  // Buildings: a box each, its roof lit, its walls shaded by the sun, in one mesh. Four walls and a roof (no floor).
  const roofs = new Map<string, Float32Array>();
  {
    let count = 0;
    for (const t of map.towns) count += t.buildings?.length ?? 0;
    if (count > 0) {
      const pos = new Float32Array(count * 20 * 3);
      const nrm = new Float32Array(count * 20 * 3);
      const col = new Float32Array(count * 20 * 3);
      const idx = new Uint32Array(count * 30);
      const zoneColors = ZONES.map((z) => mix(COLORS.ground, z.color, 0.72));
      let v = 0, ii = 0;
      const quad = (a: number[], b: number[], c: number[], d: number[], n: number[], k: THREE.Color) => {
        const base = v;
        for (const p of [a, b, c, d]) {
          pos.set(p, v * 3);
          nrm.set(n, v * 3);
          col[v * 3] = k.r;
          col[v * 3 + 1] = k.g;
          col[v * 3 + 2] = k.b;
          v++;
        }
        idx.set([base, base + 1, base + 2, base, base + 2, base + 3], ii);
        ii += 6;
      };
      for (const t of map.towns) {
        const list = t.buildings ?? [];
        const heights = new Float32Array(list.length);
        list.forEach((b, i) => {
          const h = buildingHeight(b);
          heights[i] = h;
          const k = zoneColors[b[0]] ?? zoneColors[0];
          const ax = t.x0 + b[1], az = t.y0 + b[2], bx = t.x0 + b[3], bz = t.y0 + b[4];
          quad([ax, h, az], [ax, h, bz], [bx, h, bz], [bx, h, az], [0, 1, 0], k);
          quad([ax, 0, bz], [bx, 0, bz], [bx, h, bz], [ax, h, bz], [0, 0, 1], k);
          quad([bx, 0, az], [ax, 0, az], [ax, h, az], [bx, h, az], [0, 0, -1], k);
          quad([bx, 0, bz], [bx, 0, az], [bx, h, az], [bx, h, bz], [1, 0, 0], k);
          quad([ax, 0, az], [ax, 0, bz], [ax, h, bz], [ax, h, az], [-1, 0, 0], k);
        });
        roofs.set(t.key, heights);
      }
      const g = new THREE.BufferGeometry();
      g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
      g.setAttribute('normal', new THREE.BufferAttribute(nrm, 3));
      g.setAttribute('color', new THREE.BufferAttribute(col, 3));
      g.setIndex(new THREE.BufferAttribute(idx, 1));
      const m = own(new THREE.Mesh(g, new THREE.MeshLambertMaterial({ vertexColors: true, side: THREE.DoubleSide })));
      group.add(m);
      zoning.push(m);
    }
  }

  // Streets: paths, streets, main roads, each at its own height so the bigger lies over the smaller; then the
  // roundabouts picked out over them (an amber rim a few pixels wide however far out, the ring, a green island).
  const roads = new THREE.Group();
  {
    const rb = new RibbonBuilder();
    for (const t of map.towns)
      for (const r of t.roads ?? []) {
        const kind = Math.max(0, Math.min(2, r[0]));
        const pts = new Float32Array(r.length - 2);
        for (let i = 2; i + 1 < r.length; i += 2) {
          pts[i - 2] = t.x0 + r[i];
          pts[i - 1] = t.y0 + r[i + 1];
        }
        rb.line(pts, r[1] / 2, kind === 2 ? 0.6 : 0.9, H.road[kind], COLORS.road[kind]);
      }
    for (const t of map.towns)
      for (const r of t.roundabouts ?? []) {
        if (r.length < 3 || !(r[2] > 0)) continue;
        const x = t.x0 + r[0], y = t.y0 + r[1], rad = r[2];
        const rim = new THREE.Color(COLORS.rim);
        rb.disc(x, y, rad + 0.8 + 0.35, 10, H.rim, rim, 24);
        rb.disc(x, y, rad + 0.8, 5, H.ringRoad, new THREE.Color(COLORS.road[0]), 24);
        rb.disc(x, y, Math.max(0.1, rad - 0.8), 4, H.island, new THREE.Color(COLORS.island), 24);
      }
    if (!rb.empty) roads.add(own(new THREE.Mesh(rb.build(), ribbonMaterial())));
  }
  group.add(roads);

  return {
    group,
    roads,
    zoning,
    labels: streetLabels(map.towns),
    parkMarks,
    rails,
    bounds: { x0, y0, x1, y1 },
    roofs,
    dispose: () => disposers.forEach((d) => d()),
  };
}

function inRings(rings: number[][], x: number, y: number): boolean {
  let inside = false;
  for (const r of rings)
    for (let i = 0, j = r.length - 2; i + 1 < r.length; j = i, i += 2) {
      const xi = r[i], yi = r[i + 1], xj = r[j], yj = r[j + 1];
      if (yi > y !== yj > y && x < ((xj - xi) * (y - yi)) / (yj - yi) + xi) inside = !inside;
    }
  return inside;
}

export { decalMaterial };
