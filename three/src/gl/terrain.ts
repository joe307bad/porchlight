// The land the county stands on (playing): rolling hills between and around the towns, lakes in the hollows, and
// mountains past the county's edge, so the horizon is a skyline, not a flat haze. The towns, their streets, the
// highways and the railway stay flat (as the game has them: everything that moves is on the level). The hills rise
// only away from them, so nothing built ever stands on a slope.
//
// It's built once, from one height function (noise in a few octaves, masked by how far a point is from anything
// built), into:
//  - chunks of ground every 4 tiles out to well past where you can walk: drawn with the street, culled like its
//    buildings;
//  - the same chunks again, and a coarse ring of mountains out to 3,000 tiles, for the backdrop: drawn first, with a
//    camera whose near plane is past the street's far one, so the far hills and the peaks are there without the
//    street's depth range having to stretch to them;
//  - a texture of the height (and the sun on it: each point's view of the sun past the hills, baked) that the trees,
//    cars and people stand on (env.ts groundAt).
//
// The haze on the land thins with height (env's exponential fog, less on what's high), so the peaks stand out blue
// against the sky while the low ground melts into the haze, as far ranges do.

import * as THREE from 'three';
import type { CountyMap } from '../api.ts';
import { ENV, GLSL_COMMON, SUN, fogUniforms } from './env.ts';

/** The near grid's spacing, and how far past the county it goes (tiles). */
const RES = 4;
const NEAR_PAD = 520;
/** The mountains' ring: its spacing and how far out it goes. */
const RING_RES = 32;
const RING_PAD = 3000;
/** Chunks of the near grid (tiles a side). */
const CHUNK = 192;
/** The backdrop's copy of the near grid: every BACK_STEP'th point, in pieces BACK_PIECE points a side. */
const BACK_STEP = 4,
  BACK_PIECE = 64;
/** Lakes: the water's level (tiles; the ground's 0). */
export const WATER = -0.7;

// --- Noise (seeded gradient noise, as the GLSL's: the same land every time) ---
const PERM = new Uint8Array(512);
{
  let s = 1013;
  const p = Array.from({ length: 256 }, (_, i) => i);
  for (let i = 255; i > 0; i--) {
    s = (Math.imul(s, 1103515245) + 12345) | 0;
    const j = (s >>> 8) % (i + 1);
    [p[i], p[j]] = [p[j], p[i]];
  }
  for (let i = 0; i < 512; i++) PERM[i] = p[i & 255];
}
const GX = new Float32Array(256),
  GY = new Float32Array(256);
for (let i = 0; i < 256; i++) {
  const a = (i / 256) * Math.PI * 2;
  GX[i] = Math.cos(a);
  GY[i] = Math.sin(a);
}
/** Gradient noise, about -0.7..0.7. */
function noise(x: number, y: number): number {
  const xi = Math.floor(x),
    yi = Math.floor(y);
  const fx = x - xi,
    fy = y - yi;
  const X = xi & 255,
    Yy = yi & 255;
  const g = (i: number, j: number, dx: number, dy: number) => {
    const h = PERM[PERM[(X + i) & 255] + ((Yy + j) & 255)];
    return GX[h] * dx + GY[h] * dy;
  };
  const u = fx * fx * fx * (fx * (fx * 6 - 15) + 10),
    v = fy * fy * fy * (fy * (fy * 6 - 15) + 10);
  const a = g(0, 0, fx, fy),
    b = g(1, 0, fx - 1, fy),
    c = g(0, 1, fx, fy - 1),
    d = g(1, 1, fx - 1, fy - 1);
  return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
}
function fbm(x: number, y: number, octaves: number): number {
  let s = 0,
    amp = 1,
    f = 1,
    norm = 0;
  for (let o = 0; o < octaves; o++) {
    s += noise(x * f + o * 17.3, y * f - o * 9.1) * amp;
    norm += amp;
    amp *= 0.5;
    f *= 2.03;
  }
  return s / norm;
}
/** Ridges: sharp crests, broad valleys (0..1). */
function ridged(x: number, y: number, octaves: number): number {
  let s = 0,
    amp = 1,
    f = 1,
    norm = 0,
    w = 1;
  for (let o = 0; o < octaves; o++) {
    let n = 1 - Math.abs(noise(x * f + o * 31.7, y * f + o * 7.7) * 1.4);
    n *= n;
    s += n * amp * w;
    w = Math.min(1, n * 1.6);
    norm += amp;
    amp *= 0.5;
    f *= 2.1;
  }
  return s / norm;
}

const smooth = (a: number, b: number, x: number) => {
  const t = Math.min(1, Math.max(0, (x - a) / (b - a)));
  return t * t * (3 - 2 * t);
};

export interface Terrain {
  /** The ground near: in the street's scene. */
  group: THREE.Group;
  /** The backdrop: the same ground and the mountains past it, drawn first with the far camera. */
  back: THREE.Group;
  /** The ground's height at (x, y) (tiles; 0 in the towns and on the roads). */
  heightAt(x: number, y: number): number;
  /** How much (x, y) is farmland (0–1: near the towns and roads, not too near). */
  farmAt(x: number, y: number): number;
  /** How steep the land is at (x, y) (rise a tile). */
  slopeAt(x: number, y: number): number;
  /** Open grass (not farmland, water or the steep): for the blades round the player. */
  meadow(x: number, y: number): boolean;
  /** Chunks past the haze, or well behind: not drawn. */
  update(x: number, y: number, fx: number, fy: number, reach: number): void;
  dispose(): void;
}

/** What's built: the towns (and a margin), the open spaces, the highways and the railway. */
function builtMask(map: CountyMap, rails: number[][], x0: number, y0: number, w: number, h: number): Float32Array {
  // Distance (tiles) from anything built, by a two-pass chamfer over the grid.
  const INF = 1e9;
  const d = new Float32Array(w * h).fill(INF);
  const mark = (x: number, y: number) => {
    const i = Math.round((x - x0) / RES),
      j = Math.round((y - y0) / RES);
    if (i >= 0 && j >= 0 && i < w && j < h) d[j * w + i] = 0;
  };
  const rect = (ax: number, ay: number, bx: number, by: number) => {
    for (let y = ay; y <= by + 1e-6; y += RES / 2) for (let x = ax; x <= bx + 1e-6; x += RES / 2) mark(x, y);
  };
  const line = (p: ArrayLike<number>, half: number, ox = 0, oy = 0, step = 2) => {
    for (let k = 0; k + 3 < p.length; k += step) {
      const ax = ox + p[k],
        ay = oy + p[k + 1],
        bx = ox + p[k + 2],
        by = oy + p[k + 3];
      const len = Math.hypot(bx - ax, by - ay);
      const n = Math.max(1, Math.ceil(len / (RES / 2)));
      for (let s = 0; s <= n; s++) {
        const x = ax + ((bx - ax) * s) / n,
          y = ay + ((by - ay) * s) / n;
        rect(x - half, y - half, x + half, y + half);
      }
    }
  };
  for (const t of map.towns) rect(t.x0 - 2, t.y0 - 2, t.x0 + t.width + 2, t.y0 + t.height + 2);
  for (const s of map.spaces) rect(s.x0, s.y0, s.x0 + s.width, s.y0 + s.height);
  for (const hw of map.highways) line(hw, 2);
  for (const r of rails) line(r, 3);
  const D = RES,
    DD = RES * Math.SQRT2;
  for (let j = 0; j < h; j++)
    for (let i = 0; i < w; i++) {
      const k = j * w + i;
      let v = d[k];
      if (i > 0) v = Math.min(v, d[k - 1] + D);
      if (j > 0) {
        v = Math.min(v, d[k - w] + D);
        if (i > 0) v = Math.min(v, d[k - w - 1] + DD);
        if (i < w - 1) v = Math.min(v, d[k - w + 1] + DD);
      }
      d[k] = v;
    }
  for (let j = h - 1; j >= 0; j--)
    for (let i = w - 1; i >= 0; i--) {
      const k = j * w + i;
      let v = d[k];
      if (i < w - 1) v = Math.min(v, d[k + 1] + D);
      if (j < h - 1) {
        v = Math.min(v, d[k + w] + D);
        if (i < w - 1) v = Math.min(v, d[k + w + 1] + DD);
        if (i > 0) v = Math.min(v, d[k + w - 1] + DD);
      }
      d[k] = v;
    }
  return d;
}

/** The height of the land at (x, y), given its distance from anything built and from the county's edge. */
function landAt(x: number, y: number, built: number, out: number): number {
  const mask = smooth(4, 48, built);
  let hills = 0;
  if (mask > 0) {
    // Rolling hills: broad swells, smaller ones over them; a few hollows below the water (lakes).
    const wx = x + noise(x * 0.004, y * 0.004) * 90,
      wy = y + noise(x * 0.004 + 5.2, y * 0.004 - 3.1) * 90;
    hills = fbm(wx / 260, wy / 260, 4) * 26 + fbm(wx / 70, wy / 70, 3) * 5 + 3.2;
    // Hollows: where the broad noise is low, a lake bed.
    const hollow = noise(x / 340 + 40, y / 340 - 20);
    hills -= smooth(0.12, 0.42, hollow) * 9;
  }
  // The mountains: rising past the county, ridge on ridge.
  let mtn = 0;
  if (out > 200) {
    const m = smooth(260, 1100, out);
    if (m > 0) mtn = m * (ridged(x / 520, y / 520, 4) * 190 + ridged(x / 160, y / 160, 2) * 32 + 18);
    mtn += smooth(200, 600, out) * fbm(x / 120, y / 120, 3) * 14;
  }
  return hills * mask + mtn;
}

/** The terrain's look: grass and farmland low, woods, rock on the steep, snow up high, all in the haze that thins with height. */
function landMaterial(): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    fog: true,
    uniforms: { ...ENV, ...fogUniforms() },
    polygonOffset: true,
    polygonOffsetFactor: 1,
    polygonOffsetUnits: 1,
    vertexShader: /* glsl */ `
      attribute vec2 aInfo;
      varying vec3 vW;
      varying vec3 vN;
      varying vec2 vInfo;
      varying float vDepth;
      void main() {
        vW = position;
        vN = normal;
        vInfo = aInfo;
        vec4 mv = viewMatrix * vec4(position, 1.0);
        vDepth = -mv.z;
        gl_Position = projectionMatrix * mv;
      }
    `,
    fragmentShader: /* glsl */ `
      ${GLSL_COMMON}
      uniform vec3 fogColor;
      uniform float fogDensity;
      varying vec3 vW;
      varying vec3 vN;
      varying vec2 vInfo;
      varying float vDepth;
      float wood(vec2 p) {
        return sin(p.x * 0.021 + sin(p.y * 0.017) * 2.0) + sin(p.y * 0.026 + cos(p.x * 0.013) * 2.0);
      }
      void main() {
        vec2 p = vW.xz;
        vec3 n = normalize(vN);
        float slope = 1.0 - n.y;
        float alt = vW.y;
        float px = fwidth(p.x) + fwidth(p.y);
        float far = smoothstep(0.05, 0.6, px);
        float big = vnoise(p * 0.05) * 0.6 + vnoise(p * 0.17) * 0.4;
        float mid = vnoise(p * 0.9);
        float fine = far < 0.99 ? vnoise(p * 7.0) * 0.5 + vnoise(p * 19.0) * 0.5 : 0.5;
        // Close to: clumps, a blade's grain (longer one way), bare earth here and there.
        float near = 1.0 - smoothstep(0.01, 0.06, px);
        float clump = near > 0.01 ? vnoise(p * 2.3) * 0.6 + vnoise(p * vec2(47.0, 13.0)) * 0.4 : 0.5;
        // Grass: two greens and dry patches.
        vec3 grass = vec3(0.109, 0.212, 0.042) * (0.8 + 0.35 * big);
        grass = mix(grass, vec3(0.34, 0.31, 0.16), smoothstep(0.62, 0.85, big) * 0.45);
        vec3 a = grass;
        // Farmland near the towns, on the flat: fields of their own crop, rows, hedges between.
        float farm = vInfo.y * (1.0 - smoothstep(0.04, 0.12, slope));
        if (farm > 0.01) {
          vec2 q = p + vec2(vnoise(p * 0.02), vnoise(p * 0.02 + 9.0)) * 18.0;
          vec2 cellSize = vec2(46.0, 33.0);
          vec2 id = floor(q / cellSize);
          vec2 f = fract(q / cellSize) * cellSize;
          float kind = hash12(id);
          vec2 dir = hash12(id + 3.0) > 0.5 ? vec2(1.0, 0.0) : vec2(0.0, 1.0);
          float rowFade = 1.0 - smoothstep(0.08, 0.3, fwidth(dot(q, dir)) * 9.0);
          float rows = mix(0.5, 0.5 + 0.5 * sin(dot(q, dir) * 9.0), rowFade);
          vec3 crop = a;
          if (kind < 0.18) crop = mix(vec3(0.24, 0.16, 0.08), vec3(0.3, 0.21, 0.11), rows);
          else if (kind < 0.36) crop = vec3(0.55, 0.45, 0.17) * (0.92 + 0.12 * rows);
          else if (kind < 0.52) crop = mix(vec3(0.2, 0.16, 0.08), vec3(0.12, 0.23, 0.05), 0.35 + 0.65 * rows);
          else if (kind < 0.6) crop = vec3(0.5, 0.48, 0.28);
          float edge = min(min(f.x, cellSize.x - f.x), min(f.y, cellSize.y - f.y));
          crop = mix(vec3(0.12, 0.18, 0.07), crop, smoothstep(0.25, 0.7, edge));
          a = mix(a, crop, 0.9 * farm);
        }
        // Woods: the floor under the trees near, a canopy of crowns far (where the street's woods are).
        float wd = wood(p);
        float canopy = smoothstep(0.75, 1.15, wd + (vnoise(p * 0.08) - 0.5) * 0.5) * (1.0 - farm);
        // Up the mountains: the tree line, bare above it.
        canopy = max(canopy, smoothstep(10.0, 24.0, alt) * (1.0 - smoothstep(80.0, 110.0, alt + vnoise(p * 0.03) * 30.0)) * smoothstep(0.2, 0.6, vnoise(p * 0.012) + 0.35) * (1.0 - smoothstep(0.35, 0.6, slope)));
        float crowns = vnoise(p * 1.3) * 0.6 + vnoise(p * 4.1) * 0.4;
        vec3 forest = mix(vec3(0.025, 0.06, 0.02), vec3(0.07, 0.13, 0.035), crowns) * (0.8 + 0.4 * big);
        a = mix(a, forest, canopy * 0.92);
        // Rock where it's steep, and high up; snow on the peaks (lying where it's not too steep).
        vec3 rock = mix(vec3(0.075, 0.07, 0.065), vec3(0.17, 0.16, 0.145), vnoise(p * 0.11 + alt * 0.07)) * (0.85 + 0.3 * vnoise(vec2(alt * 0.6, p.x * 0.02)));
        float bare = smoothstep(0.32, 0.55, slope + vnoise(p * 0.07) * 0.15) + smoothstep(85.0, 120.0, alt + vnoise(p * 0.02) * 30.0);
        a = mix(a, rock, clamp(bare, 0.0, 1.0));
        float snow = smoothstep(150.0, 175.0, alt + vnoise(p * 0.015) * 40.0 - slope * 70.0);
        a = mix(a, vec3(0.8, 0.83, 0.88), snow);
        // Wet ground at the lakes' shores, sand where it meets the water.
        float shore = 1.0 - smoothstep(${WATER.toFixed(2)}, ${(WATER + 0.5).toFixed(2)}, alt);
        a = mix(a, vec3(0.3, 0.26, 0.17), shore * 0.8);
        a *= 0.88 + 0.16 * mid;
        a *= mix(0.8 + 0.4 * fine, 1.0, far);
        a *= mix(1.0, 0.72 + 0.56 * clump, near * (1.0 - farm * 0.6));
        gSun = cloudSun(p) * mix(0.35, 1.0, vInfo.x);
        vec3 col = lit(a, n, 0.85 + 0.15 * vInfo.x);
        col += uSunCol * glint(n, normalize(cameraPosition - vW), 40.0) * 0.08 * snow * gSun;
        gl_FragColor = vec4(col, 1.0);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
        // The haze: env's, thinning with height (the peaks show through it), and all of it by the far edge.
        float fogF = 1.0 - exp(-fogDensity * fogDensity * vDepth * vDepth);
        float high = smoothstep(4.0, 140.0, alt);
        fogF *= 1.0 - 0.55 * high;
        fogF = max(fogF, smoothstep(1700.0, 2900.0, vDepth));
        // Far and high: the air's blue between, not the haze's white.
        vec3 air = mix(fogColor, vec3(0.55, 0.66, 0.8), high * smoothstep(300.0, 1200.0, vDepth) * 0.6);
        gl_FragColor.rgb = mix(gl_FragColor.rgb, air, fogF);
      }
    `,
  });
}

/** Lakes: the sky in them, ripples, darker deep. */
function waterMaterial(): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    fog: true,
    uniforms: { ...ENV, ...fogUniforms() },
    vertexShader: /* glsl */ `
      varying vec3 vW;
      varying float vDepth;
      void main() {
        vW = position;
        vec4 mv = viewMatrix * vec4(position, 1.0);
        vDepth = -mv.z;
        gl_Position = projectionMatrix * mv;
      }
    `,
    fragmentShader: /* glsl */ `
      ${GLSL_COMMON}
      uniform vec3 fogColor;
      uniform float fogDensity;
      varying vec3 vW;
      varying float vDepth;
      void main() {
        vec2 p = vW.xz;
        float t = uTime;
        vec2 e = vec2(0.6, 0.0);
        float h0 = vnoise(p * 1.7 + vec2(t * 0.4, t * 0.3)) + vnoise(p * 4.3 - vec2(t * 0.7, -t * 0.5)) * 0.5;
        float hx = vnoise((p + e.xy) * 1.7 + vec2(t * 0.4, t * 0.3)) + vnoise((p + e.xy) * 4.3 - vec2(t * 0.7, -t * 0.5)) * 0.5;
        float hz = vnoise((p + e.yx) * 1.7 + vec2(t * 0.4, t * 0.3)) + vnoise((p + e.yx) * 4.3 - vec2(t * 0.7, -t * 0.5)) * 0.5;
        float far = smoothstep(0.05, 0.5, fwidth(p.x) + fwidth(p.y));
        vec3 n = normalize(vec3((h0 - hx) * 0.35 * (1.0 - far), 1.0, (h0 - hz) * 0.35 * (1.0 - far)));
        vec3 v = normalize(cameraPosition - vW);
        float fres = 0.04 + 0.96 * pow(1.0 - max(dot(n, v), 0.0), 5.0);
        vec3 deep = vec3(0.03, 0.08, 0.1);
        vec3 sky = skyIn(reflect(-v, n));
        gSun = cloudSun(p);
        vec3 col = mix(deep * (uSkyCol * 2.0 + uSunCol * 0.3), sky, fres) + uSunCol * glint(n, v, 300.0) * 1.6 * gSun;
        gl_FragColor = vec4(col, 1.0);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
        float fogF = 1.0 - exp(-fogDensity * fogDensity * vDepth * vDepth);
        fogF = max(fogF, smoothstep(1700.0, 2900.0, vDepth));
        gl_FragColor.rgb = mix(gl_FragColor.rgb, fogColor, fogF);
      }
    `,
  });
}

/** How much sun reaches each point of a height grid past the land toward it (0 in a hill's shadow, 1 in the open). */
function bakeSun(hs0: Float32Array, w0: number, h0g: number, res0: number): Float32Array {
  // At half the grid's resolution (the hills are broad), then spread back over it.
  const w = Math.ceil(w0 / 2),
    h = Math.ceil(h0g / 2),
    res = res0 * 2;
  const hs = new Float32Array(w * h);
  for (let j = 0; j < h; j++) for (let i = 0; i < w; i++) hs[j * w + i] = hs0[Math.min(h0g - 1, j * 2) * w0 + Math.min(w0 - 1, i * 2)];
  const out = new Float32Array(w * h);
  const len = Math.hypot(SUN.x, SUN.z);
  const dx = SUN.x / len,
    dz = SUN.z / len,
    rise = SUN.y / len;
  const at = (fx: number, fz: number) => {
    const i = Math.floor(fx),
      j = Math.floor(fz);
    if (i < 0 || j < 0 || i >= w - 1 || j >= h - 1) return -1e9;
    const u = fx - i,
      v = fz - j,
      k = j * w + i;
    return (hs[k] * (1 - u) + hs[k + 1] * u) * (1 - v) + (hs[k + w] * (1 - u) + hs[k + w + 1] * u) * v;
  };
  let top = -Infinity;
  for (let k = 0; k < hs.length; k++) top = Math.max(top, hs[k]);
  for (let j = 0; j < h; j++)
    for (let i = 0; i < w; i++) {
      const h0 = hs[j * w + i];
      let lit = 1;
      // March toward the sun; soft: how far under the line to it the land comes (and done once it's over all of it).
      for (let s = 1, d = 1; s <= 28; s++, d *= 1.18) {
        const ray = h0 + rise * d * res;
        if (ray > top) break;
        const ground = at(i + dx * d, j + dz * d);
        const under = ground - ray;
        if (under > 0) lit = Math.min(lit, Math.max(0, 1 - under / (1.5 + d * res * 0.05)));
        if (lit <= 0) break;
      }
      out[j * w + i] = lit;
    }
  const full = new Float32Array(w0 * h0g);
  for (let j = 0; j < h0g; j++)
    for (let i = 0; i < w0; i++) {
      const fx = Math.min(w - 1.001, i / 2),
        fy = Math.min(h - 1.001, j / 2);
      const a = Math.floor(fx),
        b = Math.floor(fy),
        u = fx - a,
        v = fy - b,
        k = b * w + a;
      full[j * w0 + i] = (out[k] * (1 - u) + out[k + 1] * u) * (1 - v) + (out[k + w] * (1 - u) + out[k + w + 1] * u) * v;
    }
  return full;
}

export function buildTerrain(map: CountyMap, bounds: { x0: number; y0: number; x1: number; y1: number }, rails: number[][]): Terrain {
  const group = new THREE.Group();
  const back = new THREE.Group();
  const disposers: (() => void)[] = [];
  const gx0 = Math.floor((bounds.x0 - NEAR_PAD) / CHUNK) * CHUNK,
    gy0 = Math.floor((bounds.y0 - NEAR_PAD) / CHUNK) * CHUNK;
  const gx1 = Math.ceil((bounds.x1 + NEAR_PAD) / CHUNK) * CHUNK,
    gy1 = Math.ceil((bounds.y1 + NEAR_PAD) / CHUNK) * CHUNK;
  const w = (gx1 - gx0) / RES + 1,
    h = (gy1 - gy0) / RES + 1;
  const outOf = (x: number, y: number) => {
    const ox = Math.max(bounds.x0 - x, 0, x - bounds.x1),
      oy = Math.max(bounds.y0 - y, 0, y - bounds.y1);
    return Math.hypot(ox, oy);
  };
  const built = builtMask(map, rails, gx0, gy0, w, h);
  const hs = new Float32Array(w * h);
  for (let j = 0; j < h; j++)
    for (let i = 0; i < w; i++) {
      const x = gx0 + i * RES,
        y = gy0 + j * RES;
      hs[j * w + i] = landAt(x, y, built[j * w + i], outOf(x, y));
    }
  const sun = bakeSun(hs, w, h, RES);
  // How near farmland is: near the towns and roads, not too near.
  const farmOf = (b: number) => smooth(6, 14, b) * (1 - smooth(70, 160, b));

  const heightAt = (x: number, y: number) => {
    const fx = (x - gx0) / RES,
      fy = (y - gy0) / RES;
    const i = Math.floor(fx),
      j = Math.floor(fy);
    if (i < 0 || j < 0 || i >= w - 1 || j >= h - 1) return 0;
    const u = fx - i,
      v = fy - j,
      k = j * w + i;
    return (hs[k] * (1 - u) + hs[k + 1] * u) * (1 - v) + (hs[k + w] * (1 - u) + hs[k + w + 1] * u) * v;
  };

  // The texture the things on the ground stand on: height and sun, over the county and a way past it.
  {
    const tex = new THREE.DataTexture(new Uint16Array(w * h * 2), w, h, THREE.RGFormat, THREE.HalfFloatType);
    const d = tex.image.data as Uint16Array;
    for (let k = 0; k < w * h; k++) {
      d[k * 2] = THREE.DataUtils.toHalfFloat(hs[k]);
      d[k * 2 + 1] = THREE.DataUtils.toHalfFloat(sun[k]);
    }
    tex.magFilter = tex.minFilter = THREE.LinearFilter;
    tex.needsUpdate = true;
    const before = {
      tex: ENV.uHeight.value,
      box: ENV.uHeightBox.value.clone(),
    };
    ENV.uHeight.value = tex;
    // Texel centres at the grid's points.
    ENV.uHeightBox.value.set(gx0 - RES / 2, gy0 - RES / 2, w * RES, h * RES);
    disposers.push(() => {
      ENV.uHeight.value = before.tex;
      ENV.uHeightBox.value.copy(before.box);
      tex.dispose();
    });
  }

  const land = landMaterial(),
    water = waterMaterial();
  disposers.push(() => {
    land.dispose();
    water.dispose();
  });

  // The near chunks: a grid of quads each, normals from the heights round each point.
  const chunks: { mesh: THREE.Mesh; cx: number; cy: number; flat: boolean }[] = [];
  const per = CHUNK / RES;
  const waterPos: number[] = [];
  for (let cy = gy0; cy < gy1; cy += CHUNK)
    for (let cx = gx0; cx < gx1; cx += CHUNK) {
      const i0 = (cx - gx0) / RES,
        j0 = (cy - gy0) / RES;
      const pos = new Float32Array((per + 1) * (per + 1) * 3);
      const nrm = new Float32Array((per + 1) * (per + 1) * 3);
      const info = new Float32Array((per + 1) * (per + 1) * 2);
      let lo = Infinity,
        hi = -Infinity;
      for (let j = 0; j <= per; j++)
        for (let i = 0; i <= per; i++) {
          const gi = i0 + i,
            gj = j0 + j,
            k = gj * w + gi,
            o = j * (per + 1) + i;
          const y = hs[k];
          lo = Math.min(lo, y);
          hi = Math.max(hi, y);
          pos[o * 3] = gx0 + gi * RES;
          pos[o * 3 + 1] = y;
          pos[o * 3 + 2] = gy0 + gj * RES;
          const l = hs[gj * w + Math.max(0, gi - 1)],
            r = hs[gj * w + Math.min(w - 1, gi + 1)];
          const u = hs[Math.max(0, gj - 1) * w + gi],
            dn = hs[Math.min(h - 1, gj + 1) * w + gi];
          const nx = l - r,
            nz = u - dn,
            ny = 2 * RES,
            nl = Math.hypot(nx, ny, nz);
          nrm[o * 3] = nx / nl;
          nrm[o * 3 + 1] = ny / nl;
          nrm[o * 3 + 2] = nz / nl;
          info[o * 2] = sun[k];
          info[o * 2 + 1] = farmOf(built[k]);
        }
      const idx = new Uint16Array(per * per * 6);
      let q = 0;
      for (let j = 0; j < per; j++)
        for (let i = 0; i < per; i++) {
          const a = j * (per + 1) + i,
            b = a + 1,
            c = a + per + 1,
            d = c + 1;
          // Split each quad along the diagonal that follows the land.
          if (Math.abs(pos[a * 3 + 1] - pos[d * 3 + 1]) < Math.abs(pos[b * 3 + 1] - pos[c * 3 + 1])) idx.set([a, c, d, a, d, b], q);
          else idx.set([a, c, b, b, c, d], q);
          q += 6;
        }
      const g = new THREE.BufferGeometry();
      g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
      g.setAttribute('normal', new THREE.BufferAttribute(nrm, 3));
      g.setAttribute('aInfo', new THREE.BufferAttribute(info, 2));
      g.setIndex(new THREE.BufferAttribute(idx, 1));
      g.computeBoundingSphere();
      disposers.push(() => g.dispose());
      const m = new THREE.Mesh(g, land);
      m.renderOrder = -10;
      group.add(m);
      chunks.push({
        mesh: m,
        cx: cx + CHUNK / 2,
        cy: cy + CHUNK / 2,
        flat: hi - lo < 0.01,
      });
      // A lake in it: the water's level over the chunk (the land hides it where it's higher).
      if (lo < WATER)
        waterPos.push(
          cx,
          WATER,
          cy,
          cx,
          WATER,
          cy + CHUNK,
          cx + CHUNK,
          WATER,
          cy + CHUNK,
          cx,
          WATER,
          cy,
          cx + CHUNK,
          WATER,
          cy + CHUNK,
          cx + CHUNK,
          WATER,
          cy,
        );
    }
  // The backdrop's copy of the near grid, coarse (it's only seen past the street's far plane).
  for (let pj = 0; pj < h - 1; pj += BACK_STEP * BACK_PIECE)
    for (let pi = 0; pi < w - 1; pi += BACK_STEP * BACK_PIECE) {
      const pos: number[] = [],
        nrm: number[] = [],
        info: number[] = [],
        idx: number[] = [];
      const ni = Math.min(BACK_PIECE, Math.floor((w - 1 - pi) / BACK_STEP)),
        nj = Math.min(BACK_PIECE, Math.floor((h - 1 - pj) / BACK_STEP));
      if (ni < 1 || nj < 1) continue;
      for (let j = 0; j <= nj; j++)
        for (let i = 0; i <= ni; i++) {
          const gi = pi + i * BACK_STEP,
            gj = pj + j * BACK_STEP,
            k = gj * w + gi;
          pos.push(gx0 + gi * RES, hs[k], gy0 + gj * RES);
          const S = BACK_STEP;
          const l = hs[gj * w + Math.max(0, gi - S)],
            r = hs[gj * w + Math.min(w - 1, gi + S)];
          const u = hs[Math.max(0, gj - S) * w + gi],
            dn = hs[Math.min(h - 1, gj + S) * w + gi];
          const nx = l - r,
            nz = u - dn,
            ny = 2 * RES * S,
            nl = Math.hypot(nx, ny, nz);
          nrm.push(nx / nl, ny / nl, nz / nl);
          info.push(sun[k], farmOf(built[k]));
        }
      for (let j = 0; j < nj; j++)
        for (let i = 0; i < ni; i++) {
          const a = j * (ni + 1) + i,
            b2 = a + 1,
            c = a + ni + 1,
            d = c + 1;
          idx.push(a, c, d, a, d, b2);
        }
      const g = new THREE.BufferGeometry();
      g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
      g.setAttribute('normal', new THREE.Float32BufferAttribute(nrm, 3));
      g.setAttribute('aInfo', new THREE.Float32BufferAttribute(info, 2));
      g.setIndex(idx);
      g.computeBoundingSphere();
      disposers.push(() => g.dispose());
      back.add(new THREE.Mesh(g, land));
    }
  if (waterPos.length) {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(waterPos, 3));
    g.computeBoundingSphere();
    disposers.push(() => g.dispose());
    group.add(new THREE.Mesh(g, water));
    back.add(new THREE.Mesh(g, water));
  }

  // The ring of mountains past the near grid: coarse, out to the haze's end; a hole where the near grid is.
  {
    const rx0 = gx0 - RING_PAD,
      ry0 = gy0 - RING_PAD;
    const rw = Math.ceil((gx1 - gx0 + RING_PAD * 2) / RING_RES) + 1,
      rh = Math.ceil((gy1 - gy0 + RING_PAD * 2) / RING_RES) + 1;
    const rs = new Float32Array(rw * rh);
    for (let j = 0; j < rh; j++)
      for (let i = 0; i < rw; i++) {
        const x = rx0 + i * RING_RES,
          y = ry0 + j * RING_RES;
        // Inside the near grid it's under it (and hidden by it): the same land, so the seam meets.
        rs[j * rw + i] = landAt(x, y, 1e9, outOf(x, y));
      }
    const rsun = bakeSun(rs, rw, rh, RING_RES);
    // In pieces, so what's behind the camera is culled.
    const PIECE = 80;
    for (let pj = 0; pj < rh - 1; pj += PIECE)
      for (let pi = 0; pi < rw - 1; pi += PIECE) {
        const pos: number[] = [],
          nrm: number[] = [],
          info: number[] = [],
          idx: number[] = [];
        const ni = Math.min(PIECE, rw - 1 - pi),
          nj = Math.min(PIECE, rh - 1 - pj);
        // Wholly inside the near grid (a little in from its edge): nothing to draw.
        const ax = rx0 + pi * RING_RES,
          ay = ry0 + pj * RING_RES,
          bx = ax + ni * RING_RES,
          by = ay + nj * RING_RES;
        if (ax > gx0 + RING_RES && bx < gx1 - RING_RES && ay > gy0 + RING_RES && by < gy1 - RING_RES) continue;
        for (let j = 0; j <= nj; j++)
          for (let i = 0; i <= ni; i++) {
            const gi = pi + i,
              gj = pj + j,
              k = gj * rw + gi;
            pos.push(rx0 + gi * RING_RES, rs[k], ry0 + gj * RING_RES);
            const l = rs[gj * rw + Math.max(0, gi - 1)],
              r = rs[gj * rw + Math.min(rw - 1, gi + 1)];
            const u = rs[Math.max(0, gj - 1) * rw + gi],
              dn = rs[Math.min(rh - 1, gj + 1) * rw + gi];
            const nx = l - r,
              nz = u - dn,
              ny = 2 * RING_RES,
              nl = Math.hypot(nx, ny, nz);
            nrm.push(nx / nl, ny / nl, nz / nl);
            info.push(rsun[k], 0);
          }
        for (let j = 0; j < nj; j++)
          for (let i = 0; i < ni; i++) {
            const cxp = rx0 + (pi + i + 0.5) * RING_RES,
              cyp = ry0 + (pj + j + 0.5) * RING_RES;
            // Quads inside the near grid are left out (it's drawn there).
            if (cxp > gx0 + RING_RES && cxp < gx1 - RING_RES && cyp > gy0 + RING_RES && cyp < gy1 - RING_RES) continue;
            const a = j * (ni + 1) + i,
              b = a + 1,
              c = a + ni + 1,
              d = c + 1;
            idx.push(a, c, d, a, d, b);
          }
        if (!idx.length) continue;
        const g = new THREE.BufferGeometry();
        g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
        g.setAttribute('normal', new THREE.Float32BufferAttribute(nrm, 3));
        g.setAttribute('aInfo', new THREE.Float32BufferAttribute(info, 2));
        g.setIndex(idx);
        g.computeBoundingSphere();
        disposers.push(() => g.dispose());
        back.add(new THREE.Mesh(g, land));
      }
  }

  const meadow = (x: number, y: number) => {
    const i = Math.round((x - gx0) / RES),
      j = Math.round((y - gy0) / RES);
    if (i < 1 || j < 1 || i >= w - 1 || j >= h - 1) return false;
    const k = j * w + i;
    if (hs[k] < WATER + 0.3 || farmOf(built[k]) > 0.3) return false;
    return Math.abs(hs[k + 1] - hs[k - 1]) + Math.abs(hs[k + w] - hs[k - w]) < RES * 0.6;
  };
  const farmAt = (x: number, y: number) => {
    const i = Math.round((x - gx0) / RES),
      j = Math.round((y - gy0) / RES);
    if (i < 0 || j < 0 || i >= w || j >= h) return 0;
    return farmOf(built[j * w + i]);
  };
  const slopeAt = (x: number, y: number) =>
    (Math.abs(heightAt(x + 2, y) - heightAt(x - 2, y)) + Math.abs(heightAt(x, y + 2) - heightAt(x, y - 2))) / 4;
  return {
    group,
    back,
    heightAt,
    meadow,
    farmAt,
    slopeAt,
    update(x, y, fx, fy, reach) {
      for (const c of chunks) {
        const dx = c.cx - x,
          dy = c.cy - y;
        const dist = Math.hypot(dx, dy) - CHUNK * 0.72;
        c.mesh.visible = dist < reach && (dist < 10 || dx * fx + dy * fy > -CHUNK);
      }
    },
    dispose: () => disposers.forEach((d) => d()),
  };
}
