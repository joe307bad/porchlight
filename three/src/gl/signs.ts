// Signs on the buildings (street.ts): over each shop front its name on a board, and on the town's own buildings what
// they are (the hall, the school, the fire station...). One canvas of every board, drawn once, and all the signs in
// one mesh, lit as the walls are.

import * as THREE from 'three';
import { ENV, GLSL_COMMON, GLSL_OUT, fogUniforms } from './env.ts';

/** The shops' names: plain trades, as a small town's high street has them. */
const SHOPS = [
  'BAKERY',
  'HARDWARE',
  'DRUGSTORE',
  'CAFE',
  'BOOKS',
  'DINER',
  'FLOWERS',
  'BARBER',
  'DELI',
  'PIZZA',
  'TAILOR',
  'GROCER',
  'OPTICIAN',
  'SAVINGS BANK',
  'ANTIQUES',
  'RECORDS',
  'TOYS',
  'BICYCLES',
  'LAUNDROMAT',
  'BUTCHER',
  'NEWSSTAND',
  'SHOES',
  'JEWELER',
  'TEA ROOM',
  'HAIR SALON',
  'DRY CLEANING',
  'PET SUPPLIES',
  'FABRICS',
  'GALLERY',
  'ICE CREAM',
  'TACOS',
  'DONUTS',
];
/** What each kind of building (geo.ts KINDS) says over its door. */
const KIND_SIGNS: Record<number, string> = {
  4: 'TOWN HALL',
  5: 'SCHOOL',
  6: 'SUPERMARKET',
  8: 'FIRE STATION',
  9: 'CLINIC',
};

export const SIGN_SHOPS = SHOPS.length;
const ALL = [...SHOPS, ...Object.values(KIND_SIGNS), 'GAS · FOOD'];
export const SIGN_KIND: Record<number, number> = Object.fromEntries(Object.keys(KIND_SIGNS).map((k, i) => [Number(k), SHOPS.length + i]));
export const SIGN_GAS = ALL.length - 1;
/** A board's shape (width to height): the sign is drawn at it. */
export const SIGN_ASPECT = 8;

const COLS = 2,
  SLOT_W = 512,
  SLOT_H = 64;
const ROWS = Math.ceil(ALL.length / COLS);
const BOARDS = ['#1f3b2c', '#6a1f24', '#1d2c4a', '#2a2a2a', '#f1ece0', '#7a5a2a', '#2f5a6a', '#e8d9b0', '#4a2a4a', '#efefea'];
const INK_ON_DARK = ['#f3e6c4', '#ffffff', '#e8c76a', '#f0f0e8'];
const INK_ON_LIGHT = ['#1d2c4a', '#6a1f24', '#1f3b2c', '#2a2a2a'];

function drawAtlas(): HTMLCanvasElement | null {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas');
  c.width = COLS * SLOT_W;
  c.height = ROWS * SLOT_H;
  const ctx = c.getContext('2d');
  if (!ctx) return null;
  ALL.forEach((name, i) => {
    const x = (i % COLS) * SLOT_W,
      y = Math.floor(i / COLS) * SLOT_H;
    const board = i === SIGN_GAS ? '#c4302b' : i >= SHOPS.length ? '#2a3a4a' : BOARDS[(i * 7) % BOARDS.length];
    const light = parseInt(board.slice(1, 3), 16) > 0xb0;
    ctx.fillStyle = board;
    ctx.fillRect(x, y, SLOT_W, SLOT_H);
    // A border a little in, a shadow under the letters.
    const ink = light ? INK_ON_LIGHT[i % INK_ON_LIGHT.length] : INK_ON_DARK[i % INK_ON_DARK.length];
    ctx.strokeStyle = ink;
    ctx.globalAlpha = 0.55;
    ctx.lineWidth = 3;
    ctx.strokeRect(x + 6, y + 6, SLOT_W - 12, SLOT_H - 12);
    ctx.globalAlpha = 1;
    const serif = i % 3 === 0;
    ctx.font = `${serif ? '' : 'bold '}${serif ? 40 : 38}px ${serif ? 'Georgia, "Times New Roman", serif' : '"Helvetica Neue", Arial, sans-serif'}`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    const tw = ctx.measureText(name).width;
    const sx = Math.min(1, (SLOT_W - 40) / tw);
    ctx.save();
    ctx.translate(x + SLOT_W / 2, y + SLOT_H / 2 + 2);
    ctx.scale(sx, 1);
    ctx.fillStyle = 'rgba(0,0,0,0.35)';
    ctx.fillText(name, 2, 2);
    ctx.fillStyle = ink;
    ctx.fillText(name, 0, 0);
    ctx.restore();
  });
  return c;
}

/** All the signs (each: middle x, z, y; the way out nx, nz; width, height; which board) as one mesh, or null. */
export function buildSigns(list: number[]): { mesh: THREE.Mesh; dispose(): void } | null {
  if (!list.length) return null;
  const canvas = drawAtlas();
  if (!canvas) return null;
  const tex = new THREE.CanvasTexture(canvas);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 8;
  const pos: number[] = [],
    nrm: number[] = [],
    uv: number[] = [],
    idx: number[] = [];
  for (let k = 0; k + 7 < list.length; k += 8) {
    const [x, z, y, nx, nz, w0, h0, which] = list.slice(k, k + 8);
    // At the board's own shape, as wide as there's room for.
    const hh = Math.min(h0, w0 / SIGN_ASPECT) / 2,
      hw = hh * SIGN_ASPECT;
    const tx = -nz,
      tz = nx;
    const u0 = (which % COLS) / COLS,
      u1 = u0 + 1 / COLS;
    const v1 = 1 - Math.floor(which / COLS) / ROWS,
      v0 = v1 - 1 / ROWS;
    const i0 = pos.length / 3;
    // Left to right as you face it (its right is -t, facing back along n).
    pos.push(
      x + tx * hw,
      y - hh,
      z + tz * hw,
      x - tx * hw,
      y - hh,
      z - tz * hw,
      x - tx * hw,
      y + hh,
      z - tz * hw,
      x + tx * hw,
      y + hh,
      z + tz * hw,
    );
    for (let q = 0; q < 4; q++) nrm.push(nx, 0, nz);
    uv.push(u0, v0, u1, v0, u1, v1, u0, v1);
    idx.push(i0, i0 + 1, i0 + 2, i0, i0 + 2, i0 + 3);
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('normal', new THREE.Float32BufferAttribute(nrm, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setIndex(idx);
  g.computeBoundingSphere();
  const mat = new THREE.ShaderMaterial({
    fog: true,
    side: THREE.DoubleSide,
    polygonOffset: true,
    polygonOffsetFactor: -1,
    polygonOffsetUnits: -2,
    uniforms: { ...ENV, ...fogUniforms(), uMap: { value: tex } },
    vertexShader: /* glsl */ `
      varying vec2 vUv;
      varying vec3 vN;
      varying vec3 vW;
      #include <fog_pars_vertex>
      void main() {
        vUv = uv;
        vN = normal;
        vW = position;
        vec4 mvPosition = viewMatrix * vec4(position, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }
    `,
    fragmentShader: /* glsl */ `
      ${GLSL_COMMON}
      uniform sampler2D uMap;
      varying vec2 vUv;
      varying vec3 vN;
      varying vec3 vW;
      #include <fog_pars_fragment>
      void main() {
        vec3 a = texture2D(uMap, vUv).rgb;
        gSun = cloudSun(vW.xz);
        vec3 col = lit(a, normalize(vN), 1.0) + a * 0.12;
        gl_FragColor = vec4(col, 1.0);
        ${GLSL_OUT}
      }
    `,
  });
  const mesh = new THREE.Mesh(g, mat);
  return {
    mesh,
    dispose() {
      g.dispose();
      mat.dispose();
      tex.dispose();
    },
  };
}
