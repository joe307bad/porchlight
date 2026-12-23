// The county at street level, playing (the map keeps still.ts's look): grass, streets with pavements, kerbs, lane
// markings and zebra crossings, highways, the railway on its ballast and sleepers, station shelters, and the buildings
// as they'd stand: houses with pitched roofs and windows, brick flats, shop fronts, glass offices, sheds, and stone
// civic buildings, each in a colour of its own, under a low sun whose shadows are laid on the ground once. Trees on
// the lawns, along the streets and in woods round the towns; lamps along the streets.
//
// Built once when play starts. What's drawn stays cheap: the buildings in 64-tile cells (so what's behind or past the
// haze is never drawn), the ground in a few meshes, and the trees and lamps instanced, filled each frame with only
// those near and ahead (`update`). Every material is a small ShaderMaterial: lit by env.ts's sun and sky, its detail
// (bricks, windows, grain) worked out per pixel from where it is, not from textures, and faded out with distance.

import { CROSSING, CROSSING_OUT, HALF_WIDTH, PLATFORM, TRACK, Trains, type BoardRow } from '../play/train.ts';
import * as THREE from 'three';
import type { CountyMap } from '../api.ts';
import { buildingIndexAt } from '../geo.ts';
import { ENV, GLSL_COMMON, GLSL_OUT, SUN, fogUniforms, makeSky } from './env.ts';
import { InstancedLayer, RibbonBuilder } from './layers.ts';
import { CAR_PAINTS, FIRS, LEAVES, carModel, firModel, grassModel, hydrantModel, lampModel, mailboxModel, streetMaterial, treeModel } from './models.ts';
import type { Still } from './still.ts';

const C = (hex: string) => new THREE.Color(hex);
const pick = <T>(list: readonly T[], h: number): T => list[Math.floor(h * list.length) % list.length];
const hashOf = (a: number, b: number, c = 0) => ((Math.imul((a * 73856093) ^ (b * 19349663) ^ (c * 83492791), 2654435761) >>> 0) % 100000) / 100000;

/** Heights on the ground (tiles): each lies over the one before. */
const Y = { drive: 0.007, ao: 0.049, pavement: 0.012, verge: 0.013, kerb: 0.014, park: 0.006, pad: 0.008, rail: { ballast: 0.01, sleepers: 0.016, steel: 0.03 }, marks: 0.004, shadow: 0.05 };

const ASPHALT = ['#3d3f42', '#47494c', '#8e897d'] as const;
const PAVEMENT = '#a6a298';
const KERB = '#c9c5bb';

// --- What a building is made of, by style (aStyle; the building shader's windows and detail follow it) ---
const S = { flat: 0, pitched: 1, house: 2, brick: 3, shop: 4, office: 5, shed: 6, civic: 7, plain: 8, awning: 9 } as const;
const SIDING = ['#e8e2d4', '#d9d2c0', '#c9d3d6', '#e6d7b8', '#b9c4b2', '#d8c3a5', '#f0ece2', '#a9b7c2', '#e2cfc0', '#c8c0b0'];
const BRICK = ['#8a4a36', '#9c5a40', '#7a4434', '#a8644a', '#8f5c48', '#6f4a3c'];
const STUCCO = ['#d8cdb5', '#e3d8c2', '#cbbfa6', '#e8e0d0', '#c2b59a', '#d6c6b0'];
const OFFICE = ['#5d6f7d', '#6b7680', '#4f6070', '#707a84'];
const SHED = ['#a3a6a3', '#8f9a9e', '#b5ae9c', '#9aa39a', '#a89f90'];
const STONE = ['#b8b0a0', '#c4bba8', '#a9a291'];
const ROOF_PITCHED = ['#4a4b50', '#5b3f33', '#8a4b34', '#4f5865', '#3d3d40', '#6a5a4c', '#7a4030'];
const FASCIA = new THREE.Color('#e9e7e0');
const AWNINGS = ['#2f5d3a', '#7a2230', '#24395e', '#a0522d', '#3a3a3a', '#8a6d1f'];
const DOORS = ['#5a2e22', '#2e3f5a', '#3d5a3a', '#e8e4da', '#7a2a2a', '#2a2a2a', '#8a6a3a'];
const ROOF_FLAT = ['#7a7873', '#8a8780', '#6c6a66', '#5f5e5b'];

/** Where things are on the county's ground, every half tile: what's there, so trees and lamps keep off it. */
class Grid {
  readonly x0: number;
  readonly y0: number;
  readonly w: number;
  readonly h: number;
  readonly data: Uint8Array;
  static readonly RES = 0.5;
  constructor(x0: number, y0: number, x1: number, y1: number) {
    this.x0 = x0;
    this.y0 = y0;
    this.w = Math.ceil((x1 - x0) / Grid.RES) + 1;
    this.h = Math.ceil((y1 - y0) / Grid.RES) + 1;
    this.data = new Uint8Array(this.w * this.h);
  }
  get(x: number, y: number): number {
    const i = Math.floor((x - this.x0) / Grid.RES), j = Math.floor((y - this.y0) / Grid.RES);
    if (i < 0 || j < 0 || i >= this.w || j >= this.h) return 255;
    return this.data[j * this.w + i];
  }
  rect(ax: number, ay: number, bx: number, by: number, bit: number): void {
    const i0 = Math.max(0, Math.floor((ax - this.x0) / Grid.RES)), i1 = Math.min(this.w - 1, Math.floor((bx - this.x0) / Grid.RES));
    const j0 = Math.max(0, Math.floor((ay - this.y0) / Grid.RES)), j1 = Math.min(this.h - 1, Math.floor((by - this.y0) / Grid.RES));
    for (let j = j0; j <= j1; j++) for (let i = i0; i <= i1; i++) this.data[j * this.w + i] |= bit;
  }
  line(pts: ArrayLike<number>, half: number, bit: number, ox = 0, oy = 0): void {
    for (let k = 0; k + 3 < pts.length; k += 2) {
      const ax = ox + pts[k], ay = oy + pts[k + 1], bx = ox + pts[k + 2], by = oy + pts[k + 3];
      const len = Math.hypot(bx - ax, by - ay);
      const steps = Math.max(1, Math.ceil(len / (Grid.RES * 0.8)));
      for (let s = 0; s <= steps; s++) {
        const x = ax + ((bx - ax) * s) / steps, y = ay + ((by - ay) * s) / steps;
        this.rect(x - half, y - half, x + half, y + half, bit);
      }
    }
  }
}
const G = { road: 1, verge: 2, building: 4, rail: 8, park: 16 };

/** A polyline moved sideways by d (left of its direction, +), its corners mitred. */
function offsetLine(pts: ArrayLike<number>, d: number, ox = 0, oy = 0): number[] {
  const n = Math.floor(pts.length / 2);
  const out: number[] = [];
  for (let i = 0; i < n; i++) {
    const x = ox + pts[2 * i], y = oy + pts[2 * i + 1];
    let nx = 0, ny = 0;
    for (const [a, b] of [
      [i - 1, i],
      [i, i + 1],
    ]) {
      if (a < 0 || b >= n) continue;
      const dx = pts[2 * b] - pts[2 * a], dy = pts[2 * b + 1] - pts[2 * a + 1];
      const l = Math.hypot(dx, dy) || 1;
      nx += -dy / l;
      ny += dx / l;
    }
    const l = Math.hypot(nx, ny) || 1;
    nx /= l;
    ny /= l;
    out.push(x + nx * d, y + ny * d);
  }
  return out;
}

/** A polyline with `a` tiles cut off its start and `b` off its end (empty if that's all of it). */
function trimLine(pts: number[], a: number, b: number): number[] {
  const n = pts.length / 2;
  const seg: number[] = [];
  let total = 0;
  for (let i = 0; i + 1 < n; i++) {
    const l = Math.hypot(pts[2 * i + 2] - pts[2 * i], pts[2 * i + 3] - pts[2 * i + 1]);
    seg.push(l);
    total += l;
  }
  if (a + b >= total - 0.05) return [];
  const at = (d: number): [number, number, number] => {
    let acc = 0;
    for (let i = 0; i < seg.length; i++) {
      if (acc + seg[i] >= d) {
        const f = seg[i] > 0 ? (d - acc) / seg[i] : 0;
        return [pts[2 * i] + (pts[2 * i + 2] - pts[2 * i]) * f, pts[2 * i + 1] + (pts[2 * i + 3] - pts[2 * i + 1]) * f, i];
      }
      acc += seg[i];
    }
    return [pts[2 * n - 2], pts[2 * n - 1], seg.length - 1];
  };
  const [sx, sy, si] = at(a);
  const [ex, ey, ei] = at(total - b);
  const out = [sx, sy];
  for (let i = si + 1; i <= ei; i++) out.push(pts[2 * i], pts[2 * i + 1]);
  out.push(ex, ey);
  return out;
}

/** Dashes along a polyline: `on` tiles drawn, `off` not, keeping `skip` clear at each end (the junctions). */
function dashes(rb: RibbonBuilder, pts: number[], half: number, y: number, c: THREE.Color, on: number, off: number, skip: number): void {
  let total = 0;
  for (let k = 0; k + 3 < pts.length; k += 2) total += Math.hypot(pts[k + 2] - pts[k], pts[k + 3] - pts[k + 1]);
  let along = 0;
  for (let k = 0; k + 3 < pts.length; k += 2) {
    const ax = pts[k], ay = pts[k + 1], bx = pts[k + 2], by = pts[k + 3];
    const len = Math.hypot(bx - ax, by - ay);
    if (len < 1e-6) continue;
    for (let s = 0; s < len; ) {
      const at = along + s;
      const phase = at % (on + off);
      if (phase < on) {
        const e = Math.min(len, s + Math.max(1e-3, on - phase));
        const a0 = along + s, a1 = along + e;
        if (a0 > skip && a1 < total - skip) rb.line([ax + ((bx - ax) * s) / len, ay + ((by - ay) * s) / len, ax + ((bx - ax) * e) / len, ay + ((by - ay) * e) / len], half, 0, y, c, false);
        s = e + 1e-4;
      } else s += Math.max(1e-3, on + off - phase);
    }
    along += len;
  }
}

/** Grass, in the world's own pattern: two greens over a few sizes of noise, some dry patches. */
function grassMaterial(tint: string, y = 0, fields = false): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    fog: true,
    uniforms: { ...ENV, ...fogUniforms(), uTint: { value: C(tint) } },
    defines: fields ? { FIELDS: '' } : {},
    polygonOffset: true,
    polygonOffsetFactor: 1,
    polygonOffsetUnits: 1,
    side: THREE.DoubleSide,
    vertexShader: /* glsl */ `
      varying vec3 vW;
      #include <fog_pars_vertex>
      void main() {
        vec4 w = modelMatrix * vec4(position, 1.0);
        w.y += ${y.toFixed(4)};
        vW = w.xyz;
        vec4 mvPosition = viewMatrix * w;
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }
    `,
    fragmentShader: /* glsl */ `
      ${GLSL_COMMON}
      uniform vec3 uTint;
      varying vec3 vW;
      #include <fog_pars_fragment>
      void main() {
        vec2 p = vW.xz;
        float big = vnoise(p * 0.05) * 0.6 + vnoise(p * 0.17) * 0.4;
        float mid = vnoise(p * 0.9);
        float far = smoothstep(0.02, 0.25, fwidth(p.x) + fwidth(p.y));
        // (The finest grain only close to: far off it's averaged away, and not worth the work.)
        float fine = far < 0.99 ? vnoise(p * 7.0) * 0.5 + vnoise(p * 19.0) * 0.5 : 0.5;
        vec3 a = uTint * (0.8 + 0.35 * big);
        a = mix(a, vec3(0.32, 0.29, 0.16), smoothstep(0.62, 0.85, big) * 0.45);
        #ifdef FIELDS
          // Farmland: fields of their own crop, rows ploughed one way or the other, hedges between.
          vec2 q = p + vec2(vnoise(p * 0.02), vnoise(p * 0.02 + 9.0)) * 18.0;
          vec2 cellSize = vec2(46.0, 33.0);
          vec2 id = floor(q / cellSize);
          vec2 f = fract(q / cellSize) * cellSize;
          float kind = hash12(id);
          vec2 dir = hash12(id + 3.0) > 0.5 ? vec2(1.0, 0.0) : vec2(0.0, 1.0);
          float rows = 0.5 + 0.5 * sin(dot(q, dir) * 9.0);
          float rowFade = 1.0 - smoothstep(0.08, 0.3, fwidth(dot(q, dir)) * 9.0);
          vec3 crop = a;
          if (kind < 0.18) crop = mix(vec3(0.24, 0.16, 0.08), vec3(0.3, 0.21, 0.11), rows * rowFade + (1.0 - rowFade) * 0.5);
          else if (kind < 0.36) crop = vec3(0.55, 0.45, 0.17) * (0.92 + 0.12 * mix(0.5, rows, rowFade));
          else if (kind < 0.52) crop = mix(vec3(0.2, 0.16, 0.08), uTint * 1.1, 0.35 + 0.65 * mix(0.5, rows, rowFade));
          else if (kind < 0.6) crop = vec3(0.5, 0.48, 0.28);
          a = mix(a, crop, 0.9);
          float edge = min(min(f.x, cellSize.x - f.x), min(f.y, cellSize.y - f.y));
          a = mix(vec3(0.12, 0.18, 0.07), a, smoothstep(0.25, 0.7, edge));
        #endif
        a *= 0.88 + 0.16 * mid;
        a *= mix(0.85 + 0.3 * fine, 1.0, far);
        gSun = cloudSun(p);
        vec3 col = lit(a, vec3(0.0, 1.0, 0.0), 1.0);
        gl_FragColor = vec4(col, 1.0);
        ${GLSL_OUT}
      }
    `,
  });
}

/**
 * Flat things laid on the ground as ribbons (RibbonBuilder: streets, pavements, markings, ballast): their vertex colour,
 * a grain of asphalt or stone, cracks and wear, lit by the sun.
 */
function surfaceMaterial(grain = 1): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    fog: true,
    vertexColors: true,
    uniforms: { ...ENV, ...fogUniforms(), uGrain: { value: grain } },
    side: THREE.DoubleSide,
    vertexShader: /* glsl */ `
      attribute vec2 aCenter;
      attribute vec2 aDir;
      attribute float aHalf;
      attribute float aY;
      varying vec3 vColor;
      varying vec3 vW;
      #include <fog_pars_vertex>
      void main() {
        vec2 p = aCenter + aDir * aHalf;
        vColor = color;
        vW = vec3(p.x, aY, p.y);
        vec4 mvPosition = viewMatrix * vec4(vW, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }
    `,
    fragmentShader: /* glsl */ `
      ${GLSL_COMMON}
      uniform float uGrain;
      varying vec3 vColor;
      varying vec3 vW;
      #include <fog_pars_fragment>
      void main() {
        vec2 p = vW.xz;
        float far = smoothstep(0.03, 0.3, fwidth(p.x) + fwidth(p.y));
        float fine = vnoise(p * 31.0) * 0.5 + vnoise(p * 13.0) * 0.5;
        float wear = vnoise(p * 0.6);
        vec3 a = vColor * (0.9 + 0.2 * wear);
        a *= mix(1.0 + (fine - 0.5) * 0.28 * uGrain, 1.0, far);
        // Pavements are slabs: their joints, close to.
        float lum = dot(vColor, vec3(0.3, 0.59, 0.11));
        if (lum > 0.3 && lum < 0.45) {
          vec2 g = abs(fract(p * 2.2) - 0.5);
          float joint = 1.0 - smoothstep(0.44, 0.48, max(g.x, g.y));
          a *= mix(1.0, 0.88 + 0.12 * joint, 1.0 - far);
        }
        gSun = cloudSun(p);
        vec3 col = lit(a, vec3(0.0, 1.0, 0.0), 1.0);
        // A sheen of the sky at a low angle (a road toward the horizon lightens), and the sun's glare off it.
        vec3 v = normalize(cameraPosition - vW);
        float fres = pow(1.0 - max(v.y, 0.0), 5.0);
        col += skyIn(reflect(-v, vec3(0.0, 1.0, 0.0))) * fres * 0.18 + uSunCol * glint(vec3(0.0, 1.0, 0.0), v, 18.0) * 0.05 * gSun;
        gl_FragColor = vec4(col, 1.0);
        ${GLSL_OUT}
      }
    `,
  });
}

/** Buildings: walls by style (siding, brick, stucco, glass, corrugated metal, stone) with their windows; roofs. */
function buildingMaterial(): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    fog: true,
    vertexColors: true,
    side: THREE.DoubleSide,
    uniforms: { ...ENV, ...fogUniforms() },
    vertexShader: /* glsl */ `
      attribute float aStyle;
      attribute vec3 aWall;
      varying vec3 vColor;
      varying vec3 vN;
      varying vec3 vW;
      varying vec3 vWall;
      varying float vStyle;
      #include <fog_pars_vertex>
      void main() {
        vColor = color;
        vN = normal;
        vW = position;
        vWall = aWall;
        vStyle = aStyle;
        vec4 mvPosition = viewMatrix * vec4(position, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }
    `,
    fragmentShader: /* glsl */ `
      ${GLSL_COMMON}
      varying vec3 vColor;
      varying vec3 vN;
      varying vec3 vW;
      varying vec3 vWall;
      varying float vStyle;
      #include <fog_pars_fragment>

      // The glass of window (cell i, floor f): a room behind it (darker or lit, a curtain), the sky in it.
      vec3 glass(vec3 n, vec3 v, vec2 id, float tint) {
        float h = hash12(id);
        vec3 room = mix(vec3(0.03, 0.03, 0.035), vec3(0.09, 0.075, 0.06), h);
        if (h > 0.82) room = vec3(0.32, 0.3, 0.26) * (0.6 + 0.4 * hash12(id + 7.0)); // a curtain
        vec3 sky = skyIn(reflect(-v, n)) * mix(vec3(1.0), vec3(0.55, 0.72, 0.8), tint);
        float fres = 0.18 + 0.75 * pow(1.0 - max(dot(n, v), 0.0), 3.0);
        return mix(room, sky * 0.85, fres) + uSunCol * glint(n, v, 200.0) * 0.6;
      }

      void main() {
        vec3 v = normalize(cameraPosition - vW);
        gSun = cloudSun(vW.xz);
        // Seen from either side (eaves from below): lit as the side facing the eye.
        vec3 n = normalize(vN);
        if (dot(n, v) < 0.0) n = -n;
        int style = int(vStyle + 0.5);
        vec3 a = vColor;
        vec3 col;
        float px = fwidth(vW.x) + fwidth(vW.y) + fwidth(vW.z);
        float detail = 1.0 - smoothstep(0.025, 0.08, px);
        if (style == 9) {
          // An awning: stripes of its colour and white, across it.
          a = mix(vec3(0.85, 0.84, 0.8), a, step(0.5, fract(vWall.x * 3.0)));
          col = lit(a, n, 1.0);
          gl_FragColor = vec4(col, 1.0);
        } else if (style <= 1 || style == 8) {
          // Roofs: shingles in rows down the slope; flat ones gravel; plain boxes as they are.
          if (style == 1) a *= mix(1.0, 0.86 + 0.14 * step(0.22, fract(vW.y * 16.0 + hash12(floor(vW.xz * 6.0)) * 0.3)), detail);
          if (style == 0) a *= mix(1.0, 0.85 + 0.3 * vnoise(vW.xz * 18.0), detail) * (0.9 + 0.2 * vnoise(vW.xz * 1.3));
          col = lit(a, n, 1.0);
          gl_FragColor = vec4(col, 1.0);
        } else {
          float u = vWall.x, len = vWall.y, hw = vWall.z, y = vW.y;
          // Spacing along the wall, storey height, window width and height, sill.
          vec4 w = vec4(0.85, 0.75, 0.26, 0.3);
          float sill = 0.24;
          if (style == 3) { w = vec4(0.62, 0.7, 0.28, 0.36); sill = 0.18; }
          if (style == 4) { w = vec4(0.7, 0.72, 0.32, 0.34); sill = 0.2; }
          if (style == 5) { w = vec4(0.42, 0.7, 0.38, 0.52); sill = 0.1; }
          if (style == 6) { w = vec4(1.1, 2.0, 0.6, 0.18); sill = 0.0; }
          if (style == 7) { w = vec4(0.75, 0.95, 0.22, 0.55); sill = 0.22; }
          float cells = max(1.0, floor(len / w.x));
          float off = (len - cells * w.x) * 0.5;
          float lu = u - off;
          float cell = floor(lu / w.x);
          float cu = lu - (cell + 0.5) * w.x;
          float fl = floor(y / w.y);
          float cy = y - fl * w.y - sill;
          float topOk = step(fl * w.y + sill + w.z * 0.0 + w.w, hw - 0.08);
          if (style == 6) { cy = y - (hw - 0.42); fl = 0.0; topOk = step(0.6, hw); }
          float inU = step(0.0, lu) * step(lu, cells * w.x) * step(abs(cu), w.z * 0.5);
          float inV = step(0.0, cy) * step(cy, w.w) * topOk;
          // Wall texture: siding boards, brick courses, stucco, corrugation, stone blocks.
          float tex = 1.0;
          if (style == 2) tex = 0.93 + 0.07 * step(0.25, fract(y * 21.0));
          if (style == 3) {
            float row = floor(y * 22.0);
            float b = fract((u + mod(row, 2.0) * 0.05) * 10.0);
            tex = (step(0.1, fract(y * 22.0)) * step(0.08, b)) > 0.5 ? 0.95 + 0.1 * hash12(vec2(floor((u + mod(row, 2.0) * 0.05) * 10.0), row)) : 1.25;
          }
          if (style == 4) tex = 0.94 + 0.12 * vnoise(vec2(u, y) * 9.0);
          if (style == 6) tex = 0.88 + 0.12 * sin(u * 70.0);
          if (style == 7) tex = (step(0.06, fract(y * 6.0)) * step(0.04, fract((u + mod(floor(y * 6.0), 2.0) * 0.1) * 4.0))) > 0.5 ? 0.97 + 0.06 * hash12(floor(vec2(u * 4.0, y * 6.0))) : 0.8;
          a *= mix(1.0, tex, detail);
          // Grime at the foot of the wall, and the ground's shade on it.
          float ao = 0.55 + 0.45 * smoothstep(0.0, 0.45, y);
          a *= 0.85 + 0.15 * smoothstep(0.0, 0.25, y);
          vec3 wall = lit(a, n, ao);
          vec2 id = vec2(cell + floor(vW.x * 0.37) * 31.0 + floor(vW.z * 0.29) * 17.0, fl);
          float win = inU * inV;
          // Frames round the windows (white on houses), sills under.
          float frame = 0.0;
          if (style != 5 && style != 6) {
            float fu = step(abs(cu), w.z * 0.5 + 0.03) * step(-0.03, cy) * step(cy, w.w + 0.03) * topOk * step(0.0, lu) * step(lu, cells * w.x);
            frame = fu * (1.0 - win);
          }
          vec3 g = glass(n, v, id, style == 5 ? 1.0 : 0.0);
          // Muntins: a cross in house and flat windows.
          if ((style == 2 || style == 3 || style == 7) && (abs(cu) < 0.012 || abs(cy - w.w * 0.5) < 0.012)) g = vec3(0.85);
          // Shop fronts: glass at the street, a fascia over it; offices are glass between spandrels.
          if (style == 4 && y < 0.62) {
            float m = step(0.025, abs(fract(u / 0.55) - 0.5) * 0.55 * 2.0);
            win = step(0.05, y) * step(y, 0.5) * step(0.15, u) * step(u, len - 0.15) * m;
            frame = 0.0;
            if (y > 0.52) wall = lit(vColor * 0.55, n, 1.0);
            g = glass(n, v, vec2(floor(u / 0.55), 99.0), 0.0) * 1.1;
          }
          if (style == 5) {
            float sp = fract(y / w.y);
            float mull = step(0.012, abs(fract(u / 0.35) - 0.5) * 0.35);
            win = step(0.16, sp) * mull * step(0.12, y) * step(y, hw - 0.1);
            g = glass(n, v, vec2(floor(u / 0.35), floor(y / w.y)), 1.0);
          }
          vec3 trim = lit(style == 2 ? vec3(0.85, 0.85, 0.82) : vColor * 1.25, n, ao);
          col = mix(wall, trim, frame * detail);
          // Shutters either side of a house's windows (on about half the houses, each its own colour).
          float hh = hash12(floor(vColor.rg * 255.0) + floor(vColor.b * 97.0));
          if (style == 2 && hh > 0.45) {
            float sh = step(w.z * 0.5 + 0.035, abs(cu)) * step(abs(cu), w.z * 0.5 + 0.13) * step(-0.02, cy) * step(cy, w.w + 0.02) * topOk * step(0.0, lu) * step(lu, cells * w.x);
            vec3 shc = hh > 0.8 ? vec3(0.05, 0.08, 0.04) : hh > 0.65 ? vec3(0.04, 0.05, 0.1) : hh > 0.55 ? vec3(0.12, 0.03, 0.025) : vec3(0.03, 0.03, 0.03);
            // Louvres.
            shc *= 0.8 + 0.4 * step(0.5, fract(y * 60.0));
            col = mix(col, lit(shc, n, ao), sh * detail);
          }
          // Far off, windows are a share of the wall's colour, not a pattern that shimmers.
          float share = style == 5 ? 0.75 : style == 6 ? 0.05 : (w.z * w.w) / (w.x * w.y);
          vec3 avgGlass = glass(n, v, vec2(0.0), style == 5 ? 1.0 : 0.0) * 0.8;
          vec3 near = mix(col, g, win);
          vec3 farC = mix(wall, avgGlass, share * 0.8);
          col = mix(farC, near, detail);
          gl_FragColor = vec4(col, 1.0);
        }
        ${GLSL_OUT}
      }
    `,
  });
}

/** Buildings into geometry, in cells: each a box or a house, its walls marked for the windows. */
class Walls {
  pos: number[] = [];
  nrm: number[] = [];
  col: number[] = [];
  style: number[] = [];
  wall: number[] = [];
  idx: number[] = [];
  private n = 0;
  private v(p: number[], n: number[], c: THREE.Color, s: number, w: number[]) {
    this.pos.push(p[0], p[1], p[2]);
    this.nrm.push(n[0], n[1], n[2]);
    this.col.push(c.r, c.g, c.b);
    this.style.push(s);
    this.wall.push(w[0], w[1], w[2]);
    return this.n++;
  }
  /** A quad, with along-the-wall positions ua..ub at its two bottom corners (for windows), the wall's length and height. */
  quad(a: number[], b: number[], c: number[], d: number[], n: number[], k: THREE.Color, s: number, ua = 0, ub = 0, len = 0, hw = 0) {
    const i0 = this.v(a, n, k, s, [ua, len, hw]);
    const i1 = this.v(b, n, k, s, [ub, len, hw]);
    const i2 = this.v(c, n, k, s, [ub, len, hw]);
    const i3 = this.v(d, n, k, s, [ua, len, hw]);
    this.idx.push(i0, i1, i2, i0, i2, i3);
  }
  tri(a: number[], b: number[], c: number[], n: number[], k: THREE.Color, s: number, ua: number, ub: number, uc: number, len: number, hw: number) {
    const i0 = this.v(a, n, k, s, [ua, len, hw]);
    const i1 = this.v(b, n, k, s, [ub, len, hw]);
    const i2 = this.v(c, n, k, s, [uc, len, hw]);
    this.idx.push(i0, i1, i2);
  }
  /** Four walls from y0 to h round (ax, az)–(bx, bz), and a flat top unless `open`. */
  box(ax: number, az: number, bx: number, bz: number, y0: number, h: number, wall: THREE.Color, s: number, top: THREE.Color | null, topStyle: number = S.flat) {
    const lx = bx - ax, lz = bz - az;
    if (top) this.quad([ax, h, az], [ax, h, bz], [bx, h, bz], [bx, h, az], [0, 1, 0], top, topStyle);
    this.quad([ax, y0, bz], [bx, y0, bz], [bx, h, bz], [ax, h, bz], [0, 0, 1], wall, s, 0, lx, lx, h);
    this.quad([bx, y0, az], [ax, y0, az], [ax, h, az], [bx, h, az], [0, 0, -1], wall, s, 0, lx, lx, h);
    this.quad([bx, y0, bz], [bx, y0, az], [bx, h, az], [bx, h, bz], [1, 0, 0], wall, s, 0, lz, lz, h);
    this.quad([ax, y0, az], [ax, y0, bz], [ax, h, bz], [ax, h, az], [-1, 0, 0], wall, s, 0, lz, lz, h);
  }
  /** A gabled roof over walls of height h: its ridge along the longer side, eaves overhanging. */
  gable(ax: number, az: number, bx: number, bz: number, h: number, wall: THREE.Color, s: number, roof: THREE.Color, pitch = 0.36) {
    const o = 0.1;
    const alongX = bx - ax >= bz - az;
    if (alongX) {
      const mz = (az + bz) / 2, half = (bz - az) / 2, rise = half * pitch * 2, k = rise / half, ye = h - o * k;
      const n1 = new THREE.Vector3(0, half, -rise).normalize().toArray();
      const n2 = new THREE.Vector3(0, half, rise).normalize().toArray();
      this.quad([ax - o, ye, az - o], [bx + o, ye, az - o], [bx + o, h + rise, mz], [ax - o, h + rise, mz], n1, roof, S.pitched);
      this.quad([bx + o, ye, bz + o], [ax - o, ye, bz + o], [ax - o, h + rise, mz], [bx + o, h + rise, mz], n2, roof, S.pitched);
      // Fascia boards along the eaves.
      this.quad([ax - o, ye - 0.06, az - o], [bx + o, ye - 0.06, az - o], [bx + o, ye, az - o], [ax - o, ye, az - o], [0, 0, -1], FASCIA, S.plain);
      this.quad([bx + o, ye - 0.06, bz + o], [ax - o, ye - 0.06, bz + o], [ax - o, ye, bz + o], [bx + o, ye, bz + o], [0, 0, 1], FASCIA, S.plain);
      const l = bz - az;
      this.tri([ax, h, bz], [ax, h, az], [ax, h + rise, mz], [-1, 0, 0], wall, s, l, 0, l / 2, l, h);
      this.tri([bx, h, az], [bx, h, bz], [bx, h + rise, mz], [1, 0, 0], wall, s, 0, l, l / 2, l, h);
    } else {
      const mx = (ax + bx) / 2, half = (bx - ax) / 2, rise = half * pitch * 2, k = rise / half, ye = h - o * k;
      const n1 = new THREE.Vector3(-rise, half, 0).normalize().toArray();
      const n2 = new THREE.Vector3(rise, half, 0).normalize().toArray();
      this.quad([ax - o, ye, bz + o], [ax - o, ye, az - o], [mx, h + rise, az - o], [mx, h + rise, bz + o], n1, roof, S.pitched);
      this.quad([bx + o, ye, az - o], [bx + o, ye, bz + o], [mx, h + rise, bz + o], [mx, h + rise, az - o], n2, roof, S.pitched);
      this.quad([ax - o, ye - 0.06, bz + o], [ax - o, ye - 0.06, az - o], [ax - o, ye, az - o], [ax - o, ye, bz + o], [-1, 0, 0], FASCIA, S.plain);
      this.quad([bx + o, ye - 0.06, az - o], [bx + o, ye - 0.06, bz + o], [bx + o, ye, bz + o], [bx + o, ye, az - o], [1, 0, 0], FASCIA, S.plain);
      const l = bx - ax;
      this.tri([ax, h, az], [bx, h, az], [mx, h + rise, az], [0, 0, -1], wall, s, l, 0, l / 2, l, h);
      this.tri([bx, h, bz], [ax, h, bz], [mx, h + rise, bz], [0, 0, 1], wall, s, 0, l, l / 2, l, h);
    }
  }
  get empty(): boolean {
    return this.n === 0;
  }
  build(): THREE.BufferGeometry {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(this.pos, 3));
    g.setAttribute('normal', new THREE.Float32BufferAttribute(this.nrm, 3));
    g.setAttribute('color', new THREE.Float32BufferAttribute(this.col, 3));
    g.setAttribute('aStyle', new THREE.Float32BufferAttribute(this.style, 1));
    g.setAttribute('aWall', new THREE.Float32BufferAttribute(this.wall, 3));
    g.setIndex(this.n > 65535 ? new THREE.Uint32BufferAttribute(this.idx, 1) : new THREE.Uint16BufferAttribute(this.idx, 1));
    g.computeBoundingSphere();
    return g;
  }
}

/** The convex hull of points (flat x, y, …), anticlockwise. */
function hull(p: number[]): number[] {
  const pts: [number, number][] = [];
  for (let i = 0; i + 1 < p.length; i += 2) pts.push([p[i], p[i + 1]]);
  pts.sort((a, b) => a[0] - b[0] || a[1] - b[1]);
  const cross = (o: number[], a: number[], b: number[]) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]);
  const lower: [number, number][] = [], upper: [number, number][] = [];
  for (const q of pts) {
    while (lower.length >= 2 && cross(lower[lower.length - 2], lower[lower.length - 1], q) <= 0) lower.pop();
    lower.push(q);
  }
  for (const q of pts.slice().reverse()) {
    while (upper.length >= 2 && cross(upper[upper.length - 2], upper[upper.length - 1], q) <= 0) upper.pop();
    upper.push(q);
  }
  return [...lower.slice(0, -1), ...upper.slice(0, -1)].flat();
}

/** A building's height in tiles, as on the map (still.ts), so the game's roofs and these agree. */
function heightOf(roofs: Float32Array | undefined, i: number): number {
  return roofs?.[i] ?? 1.5;
}

export interface Street {
  group: THREE.Group;
  /** Trees and lamps near (x, y) and ahead (fx, fy), the sky round the camera. */
  update(camera: THREE.Camera, x: number, y: number, fx: number, fy: number): void;
  /** How much is drawn: 2 everything to the haze, 1 nearer, 0 nearest (a slow GPU; the view thickens the haze to match). */
  quality: number;
  /** How tall what's built at (x, y) is, roof and all (0 on open ground): for keeping the camera out of buildings. */
  heightAt(x: number, y: number): number;
  /** The stations' departure boards near (x, y) say again what they say at `ms`. */
  boards(ms: number, x: number, y: number): void;
  dispose(): void;
}

const CELL = 64;

// The stations' departure boards (Trains.cs: MakeBoard, StationText): on a gantry over each end of the platform,
// across it, a screen on both faces in amber lettering, saying where you are, the time, and each train's next call
// here, where it goes on to and when. One canvas per station for its four faces, written again only when what it
// says changes (once a second, the countdowns), and only near you.
/** Where along the platform the gantries stand, their screens' width, and the screens' bottom and top (tiles). */
const BOARD_AT = 7.5, BOARD_W = 2 * HALF_WIDTH - 0.3, BOARD_LO = 0.62, BOARD_HI = 1.02, BOARD_HT = 0.035, BOARD_M = 0.03;
/** How often a board near you is written (s), and how near (tiles); it's only drawn that near. */
const BOARD_EVERY = 0.5, BOARD_NEAR = 160;
const BOARD_PX = [1024, 120] as const;
const LED = '#ffbd40';
const countyTime = new Intl.DateTimeFormat('en-US', { timeZone: 'America/New_York', hour: 'numeric', minute: '2-digit' });

interface Board {
  name: string;
  x: number;
  y: number;
  /** Whose departures it shows: its own line's station, and at the junction the other line's there too. */
  from: { T: Trains; st: number }[];
  ctx: CanvasRenderingContext2D;
  tex: THREE.CanvasTexture;
  mesh: THREE.Mesh;
  text: string;
  /** When it was last written (ms). */
  wrote: number;
}

/** A board's screen: the station and time, then a row a train. */
function drawBoard(b: Board, time: string, rows: BoardRow[]): void {
  const { ctx } = b;
  const [W, H] = BOARD_PX;
  ctx.fillStyle = '#0c0e10';
  ctx.fillRect(0, 0, W, H);
  const n = Math.max(3, rows.length + 1);
  const row = H / n;
  ctx.fillStyle = LED;
  ctx.textBaseline = 'middle';
  const line = (i: number, bold: boolean, parts: [string, number][]) => {
    ctx.font = `${bold ? 'bold ' : ''}${Math.round(row * 0.74)}px ui-monospace, Menlo, Consolas, monospace`;
    for (const [t, at] of parts) ctx.fillText(t, 14 + at * (W - 28), row * (i + 0.5));
  };
  line(0, true, [
    [b.name.toUpperCase(), 0],
    [time, 0.74],
  ]);
  rows.forEach((r, i) =>
    line(i + 1, false, [
      [r.name, 0],
      [r.to, 0.36],
      [r.when, 0.8],
    ]),
  );
  b.tex.needsUpdate = true;
}

export function buildStreet(map: CountyMap, still: Still): Street {
  const group = new THREE.Group();
  const disposers: (() => void)[] = [];
  const own = <T extends THREE.Mesh>(m: T): T => {
    disposers.push(() => {
      m.geometry.dispose();
      (m.material as THREE.Material).dispose();
    });
    return m;
  };
  /** A mesh whose material others share: its geometry disposed with it, the material once, elsewhere. */
  const shared = <T extends THREE.Mesh>(m: T): T => {
    m.geometry.computeBoundingSphere();
    disposers.push(() => m.geometry.dispose());
    return m;
  };
  const b = still.bounds;
  const grid = new Grid(b.x0 - 200, b.y0 - 200, b.x1 + 200, b.y1 + 200);

  const sky = makeSky();
  group.add(own(sky));

  // The ground: grass to well past the haze.
  {
    const padding = 900;
    const plane = new THREE.PlaneGeometry(b.x1 - b.x0 + padding * 2, b.y1 - b.y0 + padding * 2, 1, 1).rotateX(-Math.PI / 2).translate((b.x0 + b.x1) / 2, 0, (b.y0 + b.y1) / 2);
    const m = own(new THREE.Mesh(plane, grassMaterial('#5d7f3a', 0, true)));
    m.renderOrder = -10;
    group.add(m);
    // The towns' ground: lawns.
    const pos: number[] = [];
    for (const t of map.towns) {
      const x0 = t.x0 - 1, y0 = t.y0 - 1, x1 = t.x0 + t.width + 1, y1 = t.y0 + t.height + 1;
      pos.push(x0, 0, y0, x1, 0, y1, x1, 0, y0, x0, 0, y0, x0, 0, y1, x1, 0, y1);
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    const lawn = own(new THREE.Mesh(g, grassMaterial('#5f8a3a', 0.003)));
    lawn.renderOrder = -9;
    group.add(lawn);
  }

  // Parks: greener, mown.
  const parkTrees: number[] = [];
  {
    const shapes: THREE.Shape[] = [];
    for (const t of map.towns)
      for (const p of t.parks ?? []) {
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
        // Mark it, for the trees.
        let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
        for (const v of rings[0]) {
          x0 = Math.min(x0, v.x);
          x1 = Math.max(x1, v.x);
          y0 = Math.min(y0, v.y);
          y1 = Math.max(y1, v.y);
        }
        parkTrees.push(x0, y0, x1, y1);
      }
    if (shapes.length) {
      const g = new THREE.ShapeGeometry(shapes);
      const pos = g.attributes.position as THREE.BufferAttribute;
      for (let i = 0; i < pos.count; i++) pos.setXYZ(i, pos.getX(i), 0, pos.getY(i));
      g.deleteAttribute('normal');
      g.deleteAttribute('uv');
      group.add(own(new THREE.Mesh(g, grassMaterial('#4f8a34', Y.park))));
    }
  }

  // Streets: pavement and kerb under each (but paths), the asphalt, then its markings; zebra crossings at junctions.
  {
    // A set of builders a town (so a town behind the camera, or past the haze, isn't drawn), and one for the county's.
    const sets = new Map<string, { under: RibbonBuilder; top: RibbonBuilder; marks: RibbonBuilder }>();
    const setFor = (key: string) => {
      let r = sets.get(key);
      if (!r) sets.set(key, (r = { under: new RibbonBuilder(), top: new RibbonBuilder(), marks: new RibbonBuilder() }));
      return r;
    };
    let { under, top, marks } = setFor('');
    const use = (key: string) => ({ under, top, marks } = setFor(key));
    const white = C('#e6e4dc'), yellow = C('#d9b23a');
    // How many street ends meet at each point: junctions are where three or more do.
    const ends = new Map<string, number>();
    const key = (x: number, y: number) => `${Math.round(x * 4)},${Math.round(y * 4)}`;
    for (const t of map.towns)
      for (const r of t.roads ?? []) {
        if (r.length < 6) continue;
        for (const [x, y] of [
          [t.x0 + r[2], t.y0 + r[3]],
          [t.x0 + r[r.length - 2], t.y0 + r[r.length - 1]],
        ]) {
          const k = key(x, y);
          ends.set(k, (ends.get(k) ?? 0) + 1);
        }
      }
    for (const t of map.towns)
      for (const r of t.roads ?? []) {
        use(t.key);
        const kind = Math.max(0, Math.min(2, r[0]));
        const width = r[1];
        const pts: number[] = [];
        for (let i = 2; i + 1 < r.length; i += 2) pts.push(t.x0 + r[i], t.y0 + r[i + 1]);
        if (pts.length < 4) continue;
        grid.line(pts, width / 2 + (kind === 2 ? 0.1 : 0.15), G.road);
        if (kind < 2) {
          grid.line(pts, width / 2 + 0.9, G.verge);
          under.line(pts, width / 2 + 0.62, 0, Y.pavement, C(PAVEMENT));
          // Residential streets: a strip of grass between the kerb and the pavement (stopping short of junctions,
          // where the pavements meet).
          if (kind === 1) {
            const cutA = (ends.get(key(pts[0], pts[1])) ?? 0) >= 2 ? width / 2 + 2.2 : 0;
            const cutB = (ends.get(key(pts[pts.length - 2], pts[pts.length - 1])) ?? 0) >= 2 ? width / 2 + 2.2 : 0;
            const v = trimLine(pts, cutA, cutB);
            if (v.length >= 4) under.line(v, width / 2 + 0.3, 0, Y.verge, C('#5b8238'), false);
          }
          under.line(pts, width / 2 + 0.07, 0, Y.kerb, C(KERB));
        }
        top.line(pts, width / 2, 0, [0.03, 0.025, 0.02][kind], C(ASPHALT[kind]));
        const y = [0.03, 0.025, 0.02][kind] + Y.marks;
        // Markings: on main roads a double yellow line, lanes dashed, the edges white; on streets a dashed centre.
        if (kind === 0) {
          marks.line(offsetLine(pts, 0.05), 0.016, 0, y, yellow, false);
          marks.line(offsetLine(pts, -0.05), 0.016, 0, y, yellow, false);
          if (width >= 2.4) for (const d of [width / 4, -width / 4]) dashes(marks, offsetLine(pts, d), 0.018, y, white, 0.75, 1.1, 1.6);
          for (const d of [width / 2 - 0.1, -(width / 2 - 0.1)]) dashes(marks, offsetLine(pts, d), 0.018, y, white, 1e9, 0, width / 2 + 0.3);
        } else if (kind === 1 && width >= 1.4) dashes(marks, pts, 0.016, y, white, 0.6, 0.8, 1.2);
        // A zebra crossing near each end that's a junction.
        if (kind < 2)
          for (const end of [0, 1]) {
            const i = end === 0 ? 0 : pts.length - 2;
            const j = end === 0 ? 2 : pts.length - 4;
            if ((ends.get(key(pts[i], pts[i + 1])) ?? 0) < 3) continue;
            const dx = pts[j] - pts[i], dy = pts[j + 1] - pts[i + 1];
            const len = Math.hypot(dx, dy);
            if (len < width + 1.5) continue;
            const ux = dx / len, uy = dy / len;
            const at = width / 2 + 0.75;
            const cx = pts[i] + ux * at, cy = pts[i + 1] + uy * at;
            const nx = -uy, ny = ux;
            for (let s = -width / 2 + 0.15; s < width / 2 - 0.1; s += 0.22) {
              const sx = cx + nx * s, sy = cy + ny * s;
              marks.line([sx - ux * 0.25, sy - uy * 0.25, sx + ux * 0.25, sy + uy * 0.25], 0.055, 0, y + 0.001, white, false);
            }
          }
      }
    for (const t of map.towns)
      for (const r of t.roundabouts ?? []) {
        use(t.key);
        if (r.length < 3 || !(r[2] > 0)) continue;
        const x = t.x0 + r[0], y = t.y0 + r[1], rad = r[2];
        under.disc(x, y, rad + 1.5, 0, Y.pavement, C(PAVEMENT), 32);
        top.disc(x, y, rad + 0.85, 0, 0.041, C(KERB), 32);
        top.disc(x, y, rad + 0.8, 0, 0.042, C(ASPHALT[0]), 32);
        top.disc(x, y, Math.max(0.1, rad - 0.85), 0, 0.043, C(KERB), 32);
        top.disc(x, y, Math.max(0.1, rad - 0.92), 0, 0.044, C('#4f7a34'), 32);
        grid.rect(x - rad - 1, y - rad - 1, x + rad + 1, y + rad + 1, G.road);
      }
    // Highways: wide asphalt, shoulders, lanes.
    use('');
    for (const h of map.highways) {
      top.line(h, 1.3, 0, 0.008, C('#6b6a64'));
      top.line(h, 1.15, 0, 0.009, C(ASPHALT[0]));
      grid.line(h, 1.8, G.road);
      for (const d of [1.0, -1.0]) dashes(marks, offsetLine(h, d), 0.025, 0.009 + Y.marks, white, 1e9, 0, 0);
      dashes(marks, h, 0.022, 0.009 + Y.marks, white, 1.2, 2.0, 0);
    }
    const ground = surfaceMaterial(), paint = surfaceMaterial(0.5);
    disposers.push(() => {
      ground.dispose();
      paint.dispose();
    });
    for (const set of sets.values()) {
      for (const rb of [set.under, set.top]) if (!rb.empty) group.add(shared(new THREE.Mesh(rb.build(), ground)));
      if (!set.marks.empty) group.add(shared(new THREE.Mesh(set.marks.build(), paint)));
    }
  }

  // The railway: ballast, sleepers, two steel rails; a shelter at each station.
  const boards: Board[] = [];
  const walls = new Map<string, Walls>();
  const wallsAt = (x: number, y: number) => {
    const k = `${Math.floor(x / CELL)},${Math.floor(y / CELL)}`;
    let w = walls.get(k);
    if (!w) walls.set(k, (w = new Walls()));
    return w;
  };
  {
    const rb = new RibbonBuilder();
    const sleeperC = C('#5b4c3e'), steel = C('#8c8f93'), ballast = C('#857c70');
    for (const { rail } of still.rails) {
      const p = rail.points;
      // Two tracks, TRACK either side of the line's middle (RailLine.TrackAt): each train on its own.
      grid.line(p, TRACK * 2 + 1.4, G.rail);
      for (const side of [1, -1]) {
        const tp = offsetLine(p, side * TRACK);
        rb.line(tp, 0.8, 0, Y.rail.ballast, ballast);
        for (const d of [0.32, -0.32]) rb.line(offsetLine(p, side * TRACK + d), 0.028, 0, Y.rail.steel, steel, true);
        // Sleepers: one every 0.3 tiles across the track.
        let carry = 0;
        for (let k = 0; k + 3 < tp.length; k += 2) {
          const ax = tp[k], ay = tp[k + 1], bx = tp[k + 2], by = tp[k + 3];
          const len = Math.hypot(bx - ax, by - ay);
          if (len < 1e-6) continue;
          const ux = (bx - ax) / len, uy = (by - ay) / len;
          for (let s = carry; s < len; s += 0.3) {
            const x = ax + ux * s, y = ay + uy * s;
            rb.line([x - uy * 0.52, y + ux * 0.52, x + uy * 0.52, y - ux * 0.52], 0.055, 0, Y.rail.sleepers, sleeperC, false);
            carry = s + 0.3 - len;
          }
        }
      }
      const T = new Trains(rail);
      T.stations.forEach((st, stIdx) => {
        // The island platform between the tracks (RailRide: PLATFORM long, out to HALF_WIDTH each side), its yellow
        // edges, and the crossing over the near track at its town end, out to the forecourt.
        const h = PLATFORM / 2;
        const along: number[] = [];
        for (let t = -h; t <= h + 1e-6; t += 2) along.push(...Trains.by(st, t, 0));
        rb.line(along, HALF_WIDTH * 2, 0, Y.pad + 0.004, C('#a9a59c'), true);
        grid.line(along, HALF_WIDTH * 2, G.road);
        for (const l of [HALF_WIDTH - 0.12, -(HALF_WIDTH - 0.12)]) {
          const edge: number[] = [];
          for (let t = -h; t <= h + 1e-6; t += 2) edge.push(...Trains.by(st, t, l));
          rb.line(edge, 0.08, 0, Y.pad + 0.006, C('#d9b23a'), true);
        }
        const tc = st.townEnd * (h - CROSSING / 2);
        const cross = [...Trains.by(st, tc, HALF_WIDTH - 0.2), ...Trains.by(st, tc, CROSSING_OUT + 0.6)];
        rb.line(cross, CROSSING, 0, Y.pad + 0.005, C('#8a6a48'), false);
        grid.line(cross, CROSSING, G.road);
        // The shelter: a roof on four posts, on the platform a little way from its middle, with a bench.
        const [x, y] = Trains.by(st, -st.townEnd * 3, 0);
        const w = wallsAt(x, y);
        const post = C('#4a4f55'), roof = C('#5d6770');
        const alongX = Math.abs(st.ax) > Math.abs(st.ay);
        const hx = alongX ? 1.4 : 0.7, hy = alongX ? 0.7 : 1.4;
        for (const [px, py] of [
          [-hx + 0.15, -hy + 0.15],
          [hx - 0.15, -hy + 0.15],
          [-hx + 0.15, hy - 0.15],
          [hx - 0.15, hy - 0.15],
        ])
          w.box(x + px - 0.04, y + py - 0.04, x + px + 0.04, y + py + 0.04, 0, 0.95, post, S.plain, null);
        w.box(x - hx, y - hy, x + hx, y + hy, 0.95, 1.03, roof, S.plain, roof, S.plain);
        const benchW = alongX ? 0.8 : 0.1, benchH = alongX ? 0.1 : 0.8;
        w.box(x - benchW, y - benchH, x + benchW, y + benchH, 0.14, 0.18, C('#7a5a3a'), S.plain, C('#7a5a3a'), S.plain);
        // Lamps along it.
        for (const t of [-h + 2, -h / 3, h / 3, h - 2]) {
          const [lx, ly] = Trains.by(st, t, 0);
          w.box(lx - 0.03, ly - 0.03, lx + 0.03, ly + 0.03, 0, 1.2, post, S.plain, null);
          w.box(lx - 0.09, ly - 0.09, lx + 0.09, ly + 0.09, 1.2, 1.26, C('#f3e3b0'), S.plain, C('#f3e3b0'), S.plain);
        }
        // The departure boards: a gantry over each end, across the platform, its housing and legs with the buildings,
        // its screens (both faces of both) one mesh on the station's canvas.
        const ux = -st.ay, uy = st.ax;
        const hw = BOARD_W / 2, housing = C('#2b3036'), legs = C('#55595e');
        const pos: number[] = [], uv: number[] = [], idx: number[] = [];
        for (const t of [-BOARD_AT, BOARD_AT]) {
          const [cx, cy] = Trains.by(st, t, 0);
          const wb = wallsAt(cx, cy);
          orientedBox(wb, cx, cy, ux, uy, hw, BOARD_HT, BOARD_LO, BOARD_HI, housing);
          for (const e of [-1, 1]) orientedBox(wb, cx + ux * e * (hw - 0.06), cy + uy * e * (hw - 0.06), ux, uy, 0.035, 0.035, 0, BOARD_LO, legs);
          for (const face of [-1, 1]) {
            // Out along the platform on this face; r is its reader's right (across, the other way on the other face).
            const ox = cx + st.ax * face * (BOARD_HT + 0.004), oy = cy + st.ay * face * (BOARD_HT + 0.004);
            const rx = st.ay * face, ry = -st.ax * face, sw = hw - BOARD_M;
            const i0 = pos.length / 3;
            pos.push(ox - rx * sw, BOARD_LO + BOARD_M, oy - ry * sw, ox + rx * sw, BOARD_LO + BOARD_M, oy + ry * sw, ox + rx * sw, BOARD_HI - BOARD_M, oy + ry * sw, ox - rx * sw, BOARD_HI - BOARD_M, oy - ry * sw);
            uv.push(0, 0, 1, 0, 1, 1, 0, 1);
            // Left to right (+r) and up as its reader sees it: wound facing them.
            idx.push(i0, i0 + 1, i0 + 2, i0, i0 + 2, i0 + 3);
          }
        }
        if (typeof document !== 'undefined') {
          const canvas = document.createElement('canvas');
          [canvas.width, canvas.height] = BOARD_PX;
          const ctx = canvas.getContext('2d');
          if (ctx) {
            const tex = new THREE.CanvasTexture(canvas);
            tex.colorSpace = THREE.SRGBColorSpace;
            tex.anisotropy = 4;
            const g = new THREE.BufferGeometry();
            g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
            g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
            g.setIndex(idx);
            const mesh = own(new THREE.Mesh(g, new THREE.MeshBasicMaterial({ map: tex, toneMapped: false })));
            mesh.visible = false;
            disposers.push(() => tex.dispose());
            group.add(mesh);
            boards.push({ name: st.name, x: st.x, y: st.y, from: [{ T, st: stIdx }], ctx, tex, mesh, text: '', wrote: 0 });
          }
        }
      });
    }
    // At the junction, the other line's trains too: the change is across the road (StationText).
    for (const b of boards)
      for (const o of boards)
        if (o.from[0].T !== b.from[0].T && Math.hypot(o.x - b.x, o.y - b.y) < 60 && o.from.length === 1) b.from.push(o.from[0]);
    if (!rb.empty) group.add(own(new THREE.Mesh(rb.build(), surfaceMaterial(1.6))));
  }

  // Buildings, and their shadows on the ground (the sun doesn't move: worked out once).
  const shadowPos: number[] = [];
  const aoPos: number[] = [], aoA: number[] = [];
  const hulls: number[][] = [];
  const fences: number[] = [];
  const sx = -SUN.x / SUN.y, sz = -SUN.z / SUN.y;
  const free = (x: number, y: number, keep: number) => (grid.get(x, y) & keep) === 0;
  /** Inside a building's own footprint (not the margin the grid keeps round it). */
  const buildingAt = (x: number, y: number) => {
    for (const t of map.towns) {
      if (x < t.x0 || y < t.y0 || x >= t.x0 + t.width || y >= t.y0 + t.height) continue;
      return buildingIndexAt(t, x - t.x0, y - t.y0) >= 0;
    }
    return false;
  };
  const parked: number[] = [], hydrants: number[] = [], mailboxes: number[] = [];
  /** The side of a footprint facing the nearest street (its middle and outward normal), or null if none is near. */
  const streetSide = (ax: number, az: number, bx: number, bz: number): [number, number, number, number] | null => {
    const mx = (ax + bx) / 2, mz = (az + bz) / 2;
    const sides: [number, number, number, number][] = [
      [mx, az, 0, -1],
      [mx, bz, 0, 1],
      [ax, mz, -1, 0],
      [bx, mz, 1, 0],
    ];
    for (let reach = 0.8; reach <= 4; reach += 0.8) {
      const hit = sides.find(([x, z, nx, nz]) => (grid.get(x + nx * reach, z + nz * reach) & (G.road | G.verge)) !== 0);
      if (hit) return hit;
    }
    return null;
  };
  const tops = new Map<string, Float32Array>();
  for (const t of map.towns) {
    const roofs = still.roofs.get(t.key);
    const topsHere = new Float32Array(t.buildings?.length ?? 0);
    tops.set(t.key, topsHere);
    (t.buildings ?? []).forEach((bd, i) => {
      const [zone, lx0, ly0, lx1, ly1] = bd;
      const homes = bd[5] ?? 0, kind = bd[7] ?? 0;
      const ax = t.x0 + lx0, az = t.y0 + ly0, bx = t.x0 + lx1, bz = t.y0 + ly1;
      const h = heightOf(roofs, i);
      const r1 = hashOf(Math.round(ax * 10), Math.round(az * 10)), r2 = hashOf(Math.round(bz * 10), Math.round(bx * 10), 7);
      const w = wallsAt((ax + bx) / 2, (az + bz) / 2);
      grid.rect(ax - 0.3, az - 0.3, bx + 0.3, bz + 0.3, G.building);
      let top = h;
      const area = (bx - ax) * (bz - az);
      if (kind === 3) {
        // A church: stone, a steep roof, a tower at one end.
        const stone = C(pick(STONE, r1));
        w.box(ax, az, bx, bz, 0, h * 0.7, stone, S.civic, null);
        w.gable(ax, az, bx, bz, h * 0.7, stone, S.civic, C('#4a4d55'), 0.6);
        const tw = Math.min(bx - ax, bz - az) * 0.4;
        w.box(ax, az, ax + tw, az + tw, 0, h * 1.6, stone, S.civic, C('#4a4d55'));
        top = h * 1.6;
      } else if (zone === 0 && homes <= 2) {
        // A house: walls a storey or two, a pitched roof.
        const wallC = r2 < 0.3 ? C(pick(BRICK, r1)) : C(pick(SIDING, r1));
        const wh = Math.min(h, 0.78 * Math.max(1, Math.round(h / 0.9)));
        w.box(ax, az, bx, bz, 0, wh, wallC, r2 < 0.3 ? S.brick : S.house, null);
        w.gable(ax, az, bx, bz, wh, wallC, r2 < 0.3 ? S.brick : S.house, C(pick(ROOF_PITCHED, r2)));
        top = wh + Math.min(bx - ax, bz - az) * 0.36;
        // The front door, on the side nearest the street, with a step.
        const door = streetSide(ax, az, bx, bz) ?? ([(ax + bx) / 2, bz, 0, 1] as [number, number, number, number]);
        {
          const [x, z, nx, nz] = door;
          const tx = -nz, tz = nx;
          const o = 0.006, hw = 0.12, dh = 0.5;
          const dc = C(pick(DOORS, r2 * 7 % 1));
          w.quad([x + nx * o - tx * hw, 0.03, z + nz * o - tz * hw], [x + nx * o + tx * hw, 0.03, z + nz * o + tz * hw], [x + nx * o + tx * hw, dh, z + nz * o + tz * hw], [x + nx * o - tx * hw, dh, z + nz * o - tz * hw], [nx, 0, nz], dc, S.plain);
          const fx0 = x - tx * 0.2, fz0 = z - tz * 0.2, fx1 = x + tx * 0.2 + nx * 0.22, fz1 = z + tz * 0.2 + nz * 0.22;
          w.box(Math.min(fx0, fx1), Math.min(fz0, fz1), Math.max(fx0, fx1), Math.max(fz0, fz1), 0, 0.05, C('#b5b0a6'), S.plain, C('#b5b0a6'), S.plain);
        }
        const parkedBefore = parked.length;
        // A driveway beside it, from the street, with the car on it (on some).
        if (r1 < 0.6) {
          const [x, z, nx, nz] = door;
          const tx = -nz, tz = nx;
          const halfT = Math.abs(tx) > 0.5 ? (bx - ax) / 2 : (bz - az) / 2;
          for (const sgn of [1, -1]) {
            const cx = x + tx * sgn * (halfT + 0.42), cz = z + tz * sgn * (halfT + 0.42);
            // Room for it: nothing built or paved from the house back to its front, and the street within reach.
            let ok = true;
            for (const [u, v] of [
              [0, -0.3],
              [0, 0.5],
              [0.24, 0.1],
              [-0.24, 0.1],
            ])
              if (!free(cx + tx * u + nx * v, cz + tz * u + nz * v, G.road | G.rail) || buildingAt(cx + tx * u + nx * v, cz + tz * u + nz * v)) ok = false;
            if (!ok) continue;
            let reach = 0;
            for (let d = 0.6; d < 6; d += 0.3)
              if ((grid.get(cx + nx * d, cz + nz * d) & G.road) !== 0) {
                reach = d;
                break;
              }
            if (!reach) continue;
            const d0 = -0.4, d1 = reach;
            const p0 = [cx + nx * d0, cz + nz * d0], p1 = [cx + nx * d1, cz + nz * d1];
            const hw = 0.3;
            w.quad([p0[0] - tx * hw, Y.drive, p0[1] - tz * hw], [p0[0] + tx * hw, Y.drive, p0[1] + tz * hw], [p1[0] + tx * hw, Y.drive, p1[1] + tz * hw], [p1[0] - tx * hw, Y.drive, p1[1] - tz * hw], [0, 1, 0], C('#7d7a73'), S.flat);
            // Nose to the street, or backed in.
            parked.push(cx + nx * 0.25, cz + nz * 0.25, Math.atan2(nz, nx) + (r2 < 0.5 ? 0 : Math.PI), (r1 * 1e5) | 0);
            break;
          }
        }
        // A mailbox at the end of the path, by the pavement.
        {
          const [x, z, nx, nz] = door;
          for (let d = 0.3; d < 5; d += 0.15)
            if ((grid.get(x + nx * d, z + nz * d) & (G.road | G.verge)) !== 0) {
              const tx = -nz, tz = nx;
              if (d > 0.5) mailboxes.push(x + nx * (d - 0.2) + tx * 0.35, z + nz * (d - 0.2) + tz * 0.35, Math.atan2(nz, nx), (r1 * 1e5) | 0);
              break;
            }
        }
        // A picket fence along the front, where the lawn meets the pavement: a gap for the path and the drive.
        if (r2 > 0.15) {
          const [x, z, nx, nz] = door;
          let reach = 0;
          for (let d = 0.3; d < 5; d += 0.15)
            if ((grid.get(x + nx * d, z + nz * d) & (G.road | G.verge)) !== 0) {
              reach = d;
              break;
            }
          if (reach > 0.7) {
            const tx = -nz, tz = nx;
            const halfT = (Math.abs(tx) > 0.5 ? bx - ax : bz - az) / 2 + 0.9;
            const fx = x + nx * (reach - 0.15), fz = z + nz * (reach - 0.15);
            for (const [u0, u1] of [
              [-halfT, -0.25],
              [0.25, halfT],
            ]) {
              // Not across a driveway (paved there: the grid doesn't know, so look for the car).
              let a0 = u0, a1 = u1;
              for (let k = parked.length - 4; k >= parkedBefore; k -= 4) {
                const pu = (parked[k] - x) * tx + (parked[k + 1] - z) * tz;
                if (pu > a0 && pu < a1) {
                  if (pu - a0 > a1 - pu) a1 = Math.min(a1, pu - 0.45);
                  else a0 = Math.max(a0, pu + 0.45);
                }
              }
              if (a1 - a0 > 0.3) fences.push(fx + tx * a0, fz + tz * a0, fx + tx * a1, fz + tz * a1);
            }
          }
        }
        // A chimney, on some.
        if (r1 > 0.45) {
          const cx = ax + (bx - ax) * (0.25 + 0.5 * r2), cz = az + (bz - az) * 0.3;
          w.box(cx - 0.09, cz - 0.09, cx + 0.09, cz + 0.09, wh, top + 0.15, C(pick(BRICK, r2)), S.plain, C('#3a3a3a'), S.plain);
        }
      } else {
        const style = zone === 0 ? S.brick : zone === 1 || zone === 2 ? S.shop : zone === 3 ? S.office : zone === 4 ? S.shed : S.civic;
        const palette = style === S.brick ? BRICK : style === S.shop ? (r2 < 0.5 ? BRICK : STUCCO) : style === S.office ? OFFICE : style === S.shed ? SHED : kind === 8 ? ['#9a3a2e'] : kind === 9 ? ['#e8e6e0'] : STONE;
        const wallC = C(pick(palette, r1));
        const roofC = C(pick(ROOF_FLAT, r2));
        if (zone === 4 && area > 12) {
          // A shed: low-pitched metal roof.
          w.box(ax, az, bx, bz, 0, h, wallC, style, null);
          w.gable(ax, az, bx, bz, h, wallC, S.plain, C(pick(SHED, r2)).multiplyScalar(0.8), 0.12);
        } else {
          w.box(ax, az, bx, bz, 0, h, wallC, style, roofC);
          // Shops: an awning over the windows on the street side.
          if (style === S.shop) {
            const side = streetSide(ax, az, bx, bz);
            if (side) {
              const [x, z, nx, nz] = side;
              const tx = -nz, tz = nx;
              const half = (Math.abs(tx) > 0.5 ? bx - ax : bz - az) / 2 - 0.12;
              const out = 0.38, y0 = 0.6, y1 = 0.47;
              const ac = C(pick(AWNINGS, r2));
              w.quad(
                [x - tx * half + nx * 0.01, y0, z - tz * half + nz * 0.01],
                [x + tx * half + nx * 0.01, y0, z + tz * half + nz * 0.01],
                [x + tx * half + nx * out, y1, z + tz * half + nz * out],
                [x - tx * half + nx * out, y1, z - tz * half + nz * out],
                [nx * 0.3, 0.95, nz * 0.3],
                ac,
                S.awning,
                0,
                half * 2,
                half * 2,
                1,
              );
            }
          }
          // A parapet's lip, and plant on bigger roofs.
          if (area > 20) {
            const ux = ax + (bx - ax) * (0.2 + 0.3 * r1), uz = az + (bz - az) * (0.25 + 0.3 * r2);
            w.box(ux, uz, ux + 0.5, uz + 0.35, h, h + 0.2, C('#8f9295'), S.plain, C('#7c7f82'), S.plain);
          }
          // A paved lot round shops, offices and works.
          if (zone >= 1) {
            const pad = 0.7;
            w.quad([ax - pad, Y.pad, az - pad], [ax - pad, Y.pad, bz + pad], [bx + pad, Y.pad, bz + pad], [bx + pad, Y.pad, az - pad], [0, 1, 0], C('#8e8b84'), S.flat);
          }
        }
      }
      topsHere[i] = top + 0.2;
      // The ground darkened where it meets the walls.
      {
        const r = 0.4;
        const ring = [ax, az, bx, az, bx, bz, ax, bz];
        const out = [ax - r, az - r, bx + r, az - r, bx + r, bz + r, ax - r, bz + r];
        for (let k = 0; k < 4; k++) {
          const k2 = (k + 1) % 4;
          const a0 = [ring[k * 2], ring[k * 2 + 1]], a1 = [ring[k2 * 2], ring[k2 * 2 + 1]];
          const b0 = [out[k * 2], out[k * 2 + 1]], b1 = [out[k2 * 2], out[k2 * 2 + 1]];
          aoPos.push(a0[0], Y.ao, a0[1], a1[0], Y.ao, a1[1], b1[0], Y.ao, b1[1], a0[0], Y.ao, a0[1], b1[0], Y.ao, b1[1], b0[0], Y.ao, b0[1]);
          aoA.push(1, 1, 0, 1, 0, 0);
        }
      }
      // Its shadow: the footprint and the footprint moved by the sun, and everything between.
      const dx = sx * top, dz = sz * top;
      const hp = hull([ax, az, bx, az, bx, bz, ax, bz, ax + dx, az + dz, bx + dx, az + dz, bx + dx, bz + dz, ax + dx, bz + dz]);
      for (let k = 2; k + 3 < hp.length; k += 2) shadowPos.push(hp[0], Y.shadow, hp[1], hp[k + 2], Y.shadow, hp[k + 3], hp[k], Y.shadow, hp[k + 1]);
      hulls.push(hp);
    });
  }
  const bmat = buildingMaterial();
  disposers.push(() => bmat.dispose());
  const cells: THREE.Mesh[] = [];
  for (const w of walls.values()) {
    if (w.empty) continue;
    const g = w.build();
    disposers.push(() => g.dispose());
    const m = new THREE.Mesh(g, bmat);
    cells.push(m);
    group.add(m);
  }
  if (shadowPos.length) {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(shadowPos, 3));
    // Shadows drawn once a pixel (depth equal fails the second): overlapping ones don't darken twice.
    const m = own(
      new THREE.Mesh(
        g,
        new THREE.ShaderMaterial({
          fog: true,
          transparent: true,
          depthWrite: true,
          depthFunc: THREE.LessDepth,
          side: THREE.DoubleSide,
          uniforms: { ...fogUniforms() },
          vertexShader: `#include <fog_pars_vertex>
            void main() { vec4 mvPosition = viewMatrix * vec4(position, 1.0); gl_Position = projectionMatrix * mvPosition;
            #include <fog_vertex>
            }`,
          fragmentShader: `#include <fog_pars_fragment>
            void main() { gl_FragColor = vec4(0.05, 0.07, 0.14, 0.42);
            #include <fog_fragment>
            }`,
        }),
      ),
    );
    m.renderOrder = 5;
    group.add(m);
  }

  if (aoPos.length) {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(aoPos, 3));
    g.setAttribute('aA', new THREE.Float32BufferAttribute(aoA, 1));
    const m = own(
      new THREE.Mesh(
        g,
        new THREE.ShaderMaterial({
          fog: true,
          transparent: true,
          depthWrite: false,
          side: THREE.DoubleSide,
          uniforms: { ...fogUniforms() },
          vertexShader: `attribute float aA; varying float vA;
            #include <fog_pars_vertex>
            void main() { vA = aA; vec4 mvPosition = viewMatrix * vec4(position, 1.0); gl_Position = projectionMatrix * mvPosition;
            #include <fog_vertex>
            }`,
          fragmentShader: `varying float vA;
            #include <fog_pars_fragment>
            void main() { gl_FragColor = vec4(0.02, 0.03, 0.05, vA * vA * 0.5);
            #include <fog_fragment>
            }`,
        }),
      ),
    );
    m.renderOrder = 6;
    group.add(m);
  }

  if (fences.length) {
    // One upright quad a run; the pickets are cut out of it per pixel.
    const pos: number[] = [], uv: number[] = [];
    const H = 0.28;
    for (let k = 0; k < fences.length; k += 4) {
      const [x0, z0, x1, z1] = fences.slice(k, k + 4);
      const len = Math.hypot(x1 - x0, z1 - z0);
      pos.push(x0, 0, z0, x1, 0, z1, x1, H, z1, x0, 0, z0, x1, H, z1, x0, H, z0);
      uv.push(0, 0, len, 0, len, H, 0, 0, len, H, 0, H);
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
    group.add(
      own(
        new THREE.Mesh(
          g,
          new THREE.ShaderMaterial({
            fog: true,
            side: THREE.DoubleSide,
            uniforms: { ...ENV, ...fogUniforms() },
            vertexShader: `varying vec2 vUv; varying vec3 vW;
              #include <fog_pars_vertex>
              void main() { vUv = uv; vW = position; vec4 mvPosition = viewMatrix * vec4(position, 1.0); gl_Position = projectionMatrix * mvPosition;
              #include <fog_vertex>
              }`,
            fragmentShader: `${GLSL_COMMON}
              varying vec2 vUv; varying vec3 vW;
              #include <fog_pars_fragment>
              void main() {
                float u = fract(vUv.x * 8.0), y = vUv.y;
                bool picket = abs(u - 0.5) < 0.22 && y < 0.26 - abs(u - 0.5) * 0.18;
                bool rail = abs(y - 0.07) < 0.012 || abs(y - 0.2) < 0.012;
                if (!picket && !rail) discard;
                gSun = cloudSun(vW.xz);
                vec3 col = lit(vec3(0.86, 0.85, 0.82), vec3(0.0, 0.7, 0.7), 0.85 + 0.15 * y / 0.28);
                gl_FragColor = vec4(col, 1.0);
                ${GLSL_OUT}
              }`,
          }),
        ),
      ),
    );
  }

  // The buildings' shadows as a texture, a tile a texel: what moves darkens passing through them.
  const shade = (() => {
    const x0 = Math.floor(grid.x0), y0 = Math.floor(grid.y0);
    const w = Math.ceil(grid.w * Grid.RES), h = Math.ceil(grid.h * Grid.RES);
    const data = new Uint8Array(w * h);
    for (const hp of hulls) {
      let hx0 = Infinity, hy0 = Infinity, hx1 = -Infinity, hy1 = -Infinity;
      for (let k = 0; k + 1 < hp.length; k += 2) {
        hx0 = Math.min(hx0, hp[k]);
        hx1 = Math.max(hx1, hp[k]);
        hy0 = Math.min(hy0, hp[k + 1]);
        hy1 = Math.max(hy1, hp[k + 1]);
      }
      for (let j = Math.max(0, Math.floor(hy0 - y0)); j <= Math.min(h - 1, Math.ceil(hy1 - y0)); j++)
        for (let i = Math.max(0, Math.floor(hx0 - x0)); i <= Math.min(w - 1, Math.ceil(hx1 - x0)); i++) {
          const px = x0 + i + 0.5, py = y0 + j + 0.5;
          let inside = true;
          for (let k = 0; k + 1 < hp.length; k += 2) {
            const k2 = (k + 2) % hp.length;
            if ((hp[k2] - hp[k]) * (py - hp[k + 1]) - (hp[k2 + 1] - hp[k + 1]) * (px - hp[k]) < 0) {
              inside = false;
              break;
            }
          }
          if (inside) data[j * w + i] = 255;
        }
    }
    const tex = new THREE.DataTexture(data, w, h, THREE.RedFormat, THREE.UnsignedByteType);
    tex.magFilter = tex.minFilter = THREE.LinearFilter;
    tex.unpackAlignment = 1;
    tex.needsUpdate = true;
    return { tex, box: new THREE.Vector4(x0, y0, w, h) };
  })();
  const before = { tex: ENV.uShade.value, box: ENV.uShadeBox.value.clone() };
  ENV.uShade.value = shade.tex;
  ENV.uShadeBox.value.copy(shade.box);
  disposers.push(() => {
    ENV.uShade.value = before.tex;
    ENV.uShadeBox.value.copy(before.box);
    shade.tex.dispose();
  });

  // Trees: on lawns in the towns, along the streets, in woods round them; lamps along the streets.
  const trees: number[] = [], firs: number[] = [], lamps: number[] = [];
  let seed = 12345;
  const rand = () => ((seed = (Math.imul(seed, 1103515245) + 12345) | 0) >>> 0) / 4294967296;
  for (let k = 0; k < parkTrees.length; k += 4) {
    const [x0, y0, x1, y1] = parkTrees.slice(k, k + 4);
    const n = Math.min(60, Math.round(((x1 - x0) * (y1 - y0)) / 14));
    for (let i = 0; i < n; i++) {
      const x = x0 + rand() * (x1 - x0), y = y0 + rand() * (y1 - y0);
      if (free(x, y, G.road | G.building | G.rail)) (rand() < 0.25 ? firs : trees).push(x, y, rand() * 6.28, (rand() * 1e5) | 0);
    }
  }
  for (const t of map.towns) {
    // Street trees and lamps, along both sides.
    for (const r of t.roads ?? []) {
      const kind = r[0];
      if (kind > 1) continue;
      const pts: number[] = [];
      for (let i = 2; i + 1 < r.length; i += 2) pts.push(t.x0 + r[i], t.y0 + r[i + 1]);
      for (const side of [1, -1]) {
        const line = offsetLine(pts, side * (r[1] / 2 + (kind === 1 ? 0.19 : 0.75)));
        const lampLine = offsetLine(pts, side * (r[1] / 2 + (kind === 1 ? 0.22 : 0.28)));
        let along = 0;
        for (let k = 0; k + 3 < line.length; k += 2) {
          const len = Math.hypot(line[k + 2] - line[k], line[k + 3] - line[k + 1]);
          for (let s = 1.5; s < len - 1.5; s += 0.5) {
            const at = along + s;
            const f = s / len;
            const x = line[k] + (line[k + 2] - line[k]) * f, y = line[k + 1] + (line[k + 3] - line[k + 1]) * f;
            if (kind === 1 && Math.abs((at % 4.5) - 2.2) < 0.25 && at > r[1] + 2.5 && free(x, y, G.building | G.rail)) trees.push(x, y, rand() * 6.28, (rand() * 1e5) | 0);
            if (side > 0 && Math.abs((at % 35) - 17) < 0.25) {
              const hx = lampLine[k] + (lampLine[k + 2] - lampLine[k]) * f, hy = lampLine[k + 1] + (lampLine[k + 3] - lampLine[k + 1]) * f;
              if (free(hx, hy, G.road | G.building)) hydrants.push(hx, hy, rand() * 6.28, 0);
            }
            if (Math.abs(((at + (side > 0 ? 0 : 4.5)) % 9) - 4.5) < 0.25) {
              const lx = lampLine[k] + (lampLine[k + 2] - lampLine[k]) * f, ly = lampLine[k + 1] + (lampLine[k + 3] - lampLine[k + 1]) * f;
              // The arm reaches over the road: facing back toward its middle.
              const ang = Math.atan2(-(line[k + 2] - line[k]) * side, (line[k + 3] - line[k + 1]) * side);
              if (free(lx, ly, G.road | G.building)) lamps.push(lx, ly, ang + Math.PI, 0);
            }
          }
          along += len;
        }
      }
    }
    // Lawns: a tree here and there on open ground in the town.
    const n = Math.round((t.width * t.height) / 30);
    for (let i = 0; i < n; i++) {
      const x = t.x0 + rand() * t.width, y = t.y0 + rand() * t.height;
      if (free(x, y, G.road | G.building | G.rail | G.verge) && free(x + 0.6, y + 0.6, G.road | G.building) && free(x - 0.6, y - 0.6, G.road | G.building))
        (rand() < 0.3 ? firs : trees).push(x, y, rand() * 6.28, (rand() * 1e5) | 0);
    }
  }
  // Woods in the country round the towns: where a slow noise is high, thick; elsewhere a tree now and then.
  {
    const inTown = (x: number, y: number) => map.towns.some((t) => x > t.x0 - 2 && x < t.x0 + t.width + 2 && y > t.y0 - 2 && y < t.y0 + t.height + 2);
    const wood = (x: number, y: number) => {
      const s = Math.sin(x * 0.021 + Math.sin(y * 0.017) * 2) + Math.sin(y * 0.026 + Math.cos(x * 0.013) * 2);
      return s;
    };
    const tries = Math.min(260000, Math.round(((b.x1 - b.x0 + 300) * (b.y1 - b.y0 + 300)) / 10));
    for (let i = 0; i < tries; i++) {
      const x = b.x0 - 150 + rand() * (b.x1 - b.x0 + 300), y = b.y0 - 150 + rand() * (b.y1 - b.y0 + 300);
      const wv = wood(x, y);
      const keep = wv > 1.1 ? 0.7 : wv > 0.6 ? 0.18 : 0.006;
      if (rand() > keep) continue;
      if (inTown(x, y) || !free(x, y, G.road | G.rail | G.building)) continue;
      (rand() < 0.55 ? firs : trees).push(x, y, rand() * 6.28, (rand() * 1e5) | 0);
    }
  }

  const leaf = streetMaterial({ paint: 'hash', paints: LEAVES, parts: ['#4a3a2c'], tree: [0.75, 1.35] });
  const fir = streetMaterial({ paint: 'hash', paints: FIRS, parts: ['#3e3026'], tree: [0.8, 1.5] });
  const lampMat = streetMaterial({ paint: 'palette', palette: ['#4a4f55'], parts: ['#333', '#222', '#f2ead0', '#ccc', '#40454b', '#fff'] });
  const carMat = streetMaterial({ paint: 'hash', paints: CAR_PAINTS, shiny: true, parts: ['#1c2733', '#161618', '#f4efe0', '#b0201c', '#a9adb2', '#e8e6dc'] });
  // Near (within `near` tiles) the full model, further out (to `reach`) a lighter one.
  const layers = [
    { list: Float32Array.from(trees), layer: new InstancedLayer(treeModel(), leaf, 2048), far: new InstancedLayer(treeModel(true), leaf, 4096), near: 45, reach: 230 },
    { list: Float32Array.from(firs), layer: new InstancedLayer(firModel(), fir, 2048), far: new InstancedLayer(firModel(true), fir, 4096), near: 45, reach: 230 },
    { list: Float32Array.from(lamps), layer: new InstancedLayer(lampModel(), lampMat, 1024), far: null, near: 150, reach: 150 },
    { list: Float32Array.from(hydrants), layer: new InstancedLayer(hydrantModel(), streetMaterial({ paint: 'palette', palette: ['#b3261e'], parts: ['#333', '#333', '#333', '#333', '#c9c9c4', '#fff'] }), 256), far: null, near: 60, reach: 60 },
    { list: Float32Array.from(mailboxes), layer: new InstancedLayer(mailboxModel(), streetMaterial({ paint: 'hash', paints: ['#2a2c30', '#2a2c30', '#3b5f8a', '#7a1f1f', '#e8e6df', '#2f4f3a'], parts: ['#5a4632', '#333', '#333', '#c8312a', '#555', '#fff'] }), 512), far: null, near: 50, reach: 50 },
    { list: Float32Array.from(parked), layer: new InstancedLayer(carModel(), carMat, 512), far: new InstancedLayer(carModel(true), carMat, 1024), near: 45, reach: 160 },
  ];
  for (const l of layers) {
    group.add(l.layer.mesh);
    if (l.far) group.add(l.far.mesh);
    disposers.push(() => {
      l.layer.dispose();
      l.far?.dispose();
      (l.layer.mesh.material as THREE.Material).dispose();
    });
  }

  if (typeof process !== 'undefined' && process.env?.STREET_STATS) console.error('street', { fences: fences.length / 4, trees: trees.length / 4, firs: firs.length / 4, lamps: lamps.length / 4, parked: parked.length / 4, cells: cells.length });
  // Grass blades on the lawns round the player: a patch regrown as they go (on a fixed lattice, so it doesn't shift).
  const GRASS_R = 5, GRASS_STEP = 0.08;
  const grassMat = streetMaterial({ paint: 'hash', paints: ['#567f33', '#5c8636', '#527a30', '#608a3a', '#5a8234', '#55802f', '#5e8737', '#64893c', '#537c31', '#5b8436', '#577f32', '#618838'], grass: true });
  const grassLayer = new InstancedLayer(grassModel(), grassMat, 16384);
  group.add(grassLayer.mesh);
  disposers.push(() => {
    grassLayer.dispose();
    grassMat.dispose();
  });
  const grassAt = { x: Infinity, y: Infinity };
  const notLawn = G.road | G.building | G.rail | G.verge;
  const regrow = (cx: number, cy: number) => {
    grassAt.x = cx;
    grassAt.y = cy;
    grassLayer.begin();
    // Only in a town (the farmland has its own crops); the patch is small, so at most a town or two.
    const near = map.towns.filter((t) => cx + GRASS_R > t.x0 && cy + GRASS_R > t.y0 && cx - GRASS_R < t.x0 + t.width && cy - GRASS_R < t.y0 + t.height);
    if (near.length > 0) {
      const i0 = Math.floor((cx - GRASS_R) / GRASS_STEP), i1 = Math.ceil((cx + GRASS_R) / GRASS_STEP);
      const j0 = Math.floor((cy - GRASS_R) / GRASS_STEP), j1 = Math.ceil((cy + GRASS_R) / GRASS_STEP);
      const r2 = GRASS_R * GRASS_R;
      for (let j = j0; j <= j1; j++)
        for (let i = i0; i <= i1; i++) {
          const h = hashOf(i, j, 3);
          const x = (i + h) * GRASS_STEP, y = (j + hashOf(j, i, 5)) * GRASS_STEP;
          if ((x - cx) * (x - cx) + (y - cy) * (y - cy) > r2) continue;
          if ((grid.get(x, y) & notLawn) !== 0) continue;
          let inTown = false;
          for (const t of near) if (x > t.x0 && y > t.y0 && x < t.x0 + t.width && y < t.y0 + t.height) inTown = true;
          if (inTown) grassLayer.push(x, y, h * 6.28, (h * 1e5) | 0);
        }
    }
    grassLayer.end();
    grassMat.uniforms.uCenter.value.set(cx, cy, GRASS_R);
  };

  return {
    group,
    quality: 2,
    update(camera, x, y, fx, fy) {
      const q = this.quality;
      const scale = [0.4, 0.65, 1][q];
      // The camera's patch of grass (none at the lowest quality).
      if (q === 0) grassLayer.mesh.visible = false;
      else if (Math.hypot(x - grassAt.x, y - grassAt.y) > 1.2) regrow(x, y);
      else grassLayer.mesh.visible = grassLayer.count > 0;
      sky.position.copy(camera.position);
      for (const { list, layer, far, near, reach } of layers) {
        layer.begin();
        far?.begin();
        layer.reserve(Math.min(list.length / 4, 1200));
        far?.reserve(Math.min(list.length / 4, 6000));
        const d = layer.buffer, fd = far?.buffer;
        let o = 0, fo = 0;
        const r2 = reach * reach * scale * scale, n2 = near * near * scale * scale;
        for (let i = 0; i < list.length; i += 4) {
          const dx = list[i] - x, dy = list[i + 1] - y;
          const dd = dx * dx + dy * dy;
          if (dd > r2) continue;
          // Behind the camera (more than a few tiles): not drawn.
          if (dx * fx + dy * fy < -12) continue;
          // Near, while there's room (past that, they're drawn light too).
          if ((dd < n2 || !fd) && o + 4 <= d.length) {
            d[o] = list[i];
            d[o + 1] = list[i + 1];
            d[o + 2] = list[i + 2];
            d[o + 3] = list[i + 3];
            o += 4;
          } else if (fd) {
            if (fo + 4 > fd.length) continue;
            fd[fo] = list[i];
            fd[fo + 1] = list[i + 1];
            fd[fo + 2] = list[i + 2];
            fd[fo + 3] = list[i + 3];
            fo += 4;
          }
        }
        layer.count = o / 4;
        layer.end();
        if (far) {
          far.count = fo / 4;
          far.end();
        }
      }
      // Cells of buildings past the haze, or well behind: not drawn.
      for (const m of cells) {
        const s = m.geometry.boundingSphere!;
        const dx = s.center.x - x, dy = s.center.z - y;
        const dist = Math.hypot(dx, dy) - s.radius;
        m.visible = dist < 330 * scale && (dist < 10 || dx * fx + dy * fy > -s.radius - 10);
      }
    },
    heightAt(x, y) {
      for (const t of map.towns) {
        if (x < t.x0 || y < t.y0 || x >= t.x0 + t.width || y >= t.y0 + t.height) continue;
        const i = buildingIndexAt(t, x - t.x0, y - t.y0);
        return i >= 0 ? (tops.get(t.key)?.[i] ?? 2) : 0;
      }
      return 0;
    },
    boards(ms, x, y) {
      let time: string | null = null;
      for (const b of boards) {
        const near = Math.hypot(b.x - x, b.y - y) < BOARD_NEAR;
        b.mesh.visible = near;
        if (!near) continue;
        if (b.text && ms - b.wrote < BOARD_EVERY * 1000) continue;
        b.wrote = ms;
        time ??= countyTime.format(ms);
        const rows = b.from.flatMap(({ T, st }) => T.departures(st, ms)).sort((p, q) => p.seconds - q.seconds);
        const text = time + rows.map((r) => r.name + r.to + r.when).join('|');
        if (text === b.text) continue;
        b.text = text;
        drawBoard(b, time, rows);
      }
    },
    dispose: () => disposers.forEach((d) => d()),
  };
}

/** A box `hu` either way along (ux, uy) and `hv` across it, from y0 to y1, round (cx, cy): for what isn't square to the map. */
function orientedBox(w: Walls, cx: number, cy: number, ux: number, uy: number, hu: number, hv: number, y0: number, y1: number, k: THREE.Color): void {
  const vx = -uy, vy = ux;
  const P = (a: number, b: number, h: number) => [cx + ux * a + vx * b, h, cy + uy * a + vy * b];
  const sides: [number, number, number, number, number[]][] = [
    [hu, -hv, hu, hv, [ux, 0, uy]],
    [-hu, hv, -hu, -hv, [-ux, 0, -uy]],
    [hu, hv, -hu, hv, [vx, 0, vy]],
    [-hu, -hv, hu, -hv, [-vx, 0, -vy]],
  ];
  for (const [a0, b0, a1, b1, n] of sides) {
    // Wound so it faces out along n.
    const A = P(a0, b0, y0), B = P(a1, b1, y0), Cc = P(a1, b1, y1), D = P(a0, b0, y1);
    const ex = B[0] - A[0], ez = B[2] - A[2];
    // (B - A) × up points out for a quad wound A, B, C, D seen from outside: its x is -ez, its z ex.
    if (-ez * n[0] + ex * n[2] > 0) w.quad(A, B, Cc, D, n, k, S.plain);
    else w.quad(B, A, D, Cc, n, k, S.plain);
  }
  w.quad(P(-hu, -hv, y1), P(-hu, hv, y1), P(hu, hv, y1), P(hu, -hv, y1), [0, 1, 0], k, S.plain);
}
