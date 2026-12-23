// Buildings as geometry (street.ts): quads with what the building shader needs to draw their windows and detail
// (the style, where along the wall a point is, the wall's length and height), and the shapes they're made of: boxes,
// gabled and hipped roofs, prisms, spires.

import * as THREE from 'three';

/** What a surface is, for the building shader (aStyle): its windows and texture follow it. */
export const S = {
  flat: 0,
  pitched: 1,
  house: 2,
  brick: 3,
  shop: 4,
  office: 5,
  shed: 6,
  civic: 7,
  plain: 8,
  awning: 9,
  shutter: 10,
  doorway: 11,
  slate: 12,
  siding: 13,
} as const;
export const FASCIA = new THREE.Color('#e9e7e0');

/** Buildings into geometry, in cells: each a box or a house, its walls marked for the windows. */
export class Walls {
  // Growable typed arrays, written in place: the county's tens of thousands of quads without a garbage heap.
  private pos = new Float32Array(3 * 256);
  private nrm = new Float32Array(3 * 256);
  private col = new Float32Array(3 * 256);
  private style = new Float32Array(256);
  private wall = new Float32Array(3 * 256);
  private idx = new Uint32Array(384);
  private ni = 0;
  private n = 0;
  /** Added to every height while it's set: for what stands on the hills (the farms). */
  lift = 0;
  private grow() {
    const cap = this.style.length * 2;
    const g = <T extends Float32Array | Uint32Array>(a: T, k: number): T => {
      const b = new (a.constructor as { new (n: number): T })(cap * k);
      b.set(a);
      return b;
    };
    this.pos = g(this.pos, 3);
    this.nrm = g(this.nrm, 3);
    this.col = g(this.col, 3);
    this.style = g(this.style, 1);
    this.wall = g(this.wall, 3);
  }
  private v(p: number[], n: number[], c: THREE.Color, s: number, u: number, len: number, hw: number) {
    if (this.n >= this.style.length) this.grow();
    const i = this.n,
      o = i * 3;
    this.pos[o] = p[0];
    this.pos[o + 1] = p[1] + this.lift;
    this.pos[o + 2] = p[2];
    this.nrm[o] = n[0];
    this.nrm[o + 1] = n[1];
    this.nrm[o + 2] = n[2];
    this.col[o] = c.r;
    this.col[o + 1] = c.g;
    this.col[o + 2] = c.b;
    this.style[i] = s;
    this.wall[o] = u;
    this.wall[o + 1] = len;
    this.wall[o + 2] = hw;
    this.n++;
    return i;
  }
  private index(...ids: number[]) {
    if (this.ni + ids.length > this.idx.length) {
      const b = new Uint32Array(this.idx.length * 2);
      b.set(this.idx);
      this.idx = b;
    }
    for (const id of ids) this.idx[this.ni++] = id;
  }
  /** A quad, with along-the-wall positions ua..ub at its two bottom corners (for windows), the wall's length and height. */
  quad(a: number[], b: number[], c: number[], d: number[], n: number[], k: THREE.Color, s: number, ua = 0, ub = 0, len = 0, hw = 0) {
    const i0 = this.v(a, n, k, s, ua, len, hw);
    const i1 = this.v(b, n, k, s, ub, len, hw);
    const i2 = this.v(c, n, k, s, ub, len, hw);
    const i3 = this.v(d, n, k, s, ua, len, hw);
    this.index(i0, i1, i2, i0, i2, i3);
  }
  tri(
    a: number[],
    b: number[],
    c: number[],
    n: number[],
    k: THREE.Color,
    s: number,
    ua: number,
    ub: number,
    uc: number,
    len: number,
    hw: number,
  ) {
    const i0 = this.v(a, n, k, s, ua, len, hw);
    const i1 = this.v(b, n, k, s, ub, len, hw);
    const i2 = this.v(c, n, k, s, uc, len, hw);
    this.index(i0, i1, i2);
  }
  /** Four walls from y0 to h round (ax, az)–(bx, bz), and a flat top unless `open`. */
  box(
    ax: number,
    az: number,
    bx: number,
    bz: number,
    y0: number,
    h: number,
    wall: THREE.Color,
    s: number,
    top: THREE.Color | null,
    topStyle: number = S.flat,
  ) {
    const lx = bx - ax,
      lz = bz - az;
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
      const mz = (az + bz) / 2,
        half = (bz - az) / 2,
        rise = half * pitch * 2,
        k = rise / half,
        ye = h - o * k;
      const n1 = new THREE.Vector3(0, half, -rise).normalize().toArray();
      const n2 = new THREE.Vector3(0, half, rise).normalize().toArray();
      this.quad([ax - o, ye, az - o], [bx + o, ye, az - o], [bx + o, h + rise, mz], [ax - o, h + rise, mz], n1, roof, S.pitched);
      this.quad([bx + o, ye, bz + o], [ax - o, ye, bz + o], [ax - o, h + rise, mz], [bx + o, h + rise, mz], n2, roof, S.pitched);
      // Fascia boards along the eaves.
      this.quad(
        [ax - o, ye - 0.06, az - o],
        [bx + o, ye - 0.06, az - o],
        [bx + o, ye, az - o],
        [ax - o, ye, az - o],
        [0, 0, -1],
        FASCIA,
        S.plain,
      );
      this.quad(
        [bx + o, ye - 0.06, bz + o],
        [ax - o, ye - 0.06, bz + o],
        [ax - o, ye, bz + o],
        [bx + o, ye, bz + o],
        [0, 0, 1],
        FASCIA,
        S.plain,
      );
      const l = bz - az;
      this.tri([ax, h, bz], [ax, h, az], [ax, h + rise, mz], [-1, 0, 0], wall, s, l, 0, l / 2, l, h);
      this.tri([bx, h, az], [bx, h, bz], [bx, h + rise, mz], [1, 0, 0], wall, s, 0, l, l / 2, l, h);
    } else {
      const mx = (ax + bx) / 2,
        half = (bx - ax) / 2,
        rise = half * pitch * 2,
        k = rise / half,
        ye = h - o * k;
      const n1 = new THREE.Vector3(-rise, half, 0).normalize().toArray();
      const n2 = new THREE.Vector3(rise, half, 0).normalize().toArray();
      this.quad([ax - o, ye, bz + o], [ax - o, ye, az - o], [mx, h + rise, az - o], [mx, h + rise, bz + o], n1, roof, S.pitched);
      this.quad([bx + o, ye, az - o], [bx + o, ye, bz + o], [mx, h + rise, bz + o], [mx, h + rise, az - o], n2, roof, S.pitched);
      this.quad(
        [ax - o, ye - 0.06, bz + o],
        [ax - o, ye - 0.06, az - o],
        [ax - o, ye, az - o],
        [ax - o, ye, bz + o],
        [-1, 0, 0],
        FASCIA,
        S.plain,
      );
      this.quad(
        [bx + o, ye - 0.06, az - o],
        [bx + o, ye - 0.06, bz + o],
        [bx + o, ye, bz + o],
        [bx + o, ye, az - o],
        [1, 0, 0],
        FASCIA,
        S.plain,
      );
      const l = bx - ax;
      this.tri([ax, h, az], [bx, h, az], [mx, h + rise, az], [0, 0, -1], wall, s, l, 0, l / 2, l, h);
      this.tri([bx, h, bz], [ax, h, bz], [mx, h + rise, bz], [0, 0, 1], wall, s, 0, l, l / 2, l, h);
    }
  }

  /** A hipped roof over walls of height h: four slopes up to a short ridge along the longer side, eaves overhanging. */
  hip(ax: number, az: number, bx: number, bz: number, h: number, roof: THREE.Color, pitch = 0.4, style: number = S.pitched) {
    const o = 0.1;
    const x0 = ax - o,
      x1 = bx + o,
      z0 = az - o,
      z1 = bz + o;
    const alongX = bx - ax >= bz - az;
    const half = (alongX ? z1 - z0 : x1 - x0) / 2;
    const rise = half * pitch * 2;
    const ye = h - o * pitch * 2;
    const top = ye + rise;
    const mx = (x0 + x1) / 2,
      mz = (z0 + z1) / 2;
    // The ridge: inset `half` from each end.
    const r0 = alongX ? [x0 + half, top, mz] : [mx, top, z0 + half];
    const r1 = alongX ? [x1 - half, top, mz] : [mx, top, z1 - half];
    const A = [x0, ye, z0],
      B = [x1, ye, z0],
      Cc = [x1, ye, z1],
      D = [x0, ye, z1];
    const nrm = (a: number[], b: number[], c: number[]) =>
      new THREE.Vector3(b[0] - a[0], b[1] - a[1], b[2] - a[2])
        .cross(new THREE.Vector3(c[0] - a[0], c[1] - a[1], c[2] - a[2]))
        .normalize()
        .toArray();
    if (alongX) {
      // The long slopes (to -z and +z), the hips at the ends.
      this.quad(A, r0, r1, B, nrm(A, r0, B), roof, style);
      this.quad(Cc, r1, r0, D, nrm(Cc, r1, D), roof, style);
      this.tri(D, r0, A, nrm(D, r0, A), roof, style, 0, 0, 0, 0, 0);
      this.tri(B, r1, Cc, nrm(B, r1, Cc), roof, style, 0, 0, 0, 0, 0);
    } else {
      this.quad(D, r1, r0, A, nrm(D, r1, A), roof, style);
      this.quad(B, r0, r1, Cc, nrm(B, r0, Cc), roof, style);
      this.tri(A, r0, B, nrm(A, r0, B), roof, style, 0, 0, 0, 0, 0);
      this.tri(Cc, r1, D, nrm(Cc, r1, D), roof, style, 0, 0, 0, 0, 0);
    }
    // Fascia boards all round.
    this.quad([x0, ye - 0.06, z0], [x1, ye - 0.06, z0], [x1, ye, z0], [x0, ye, z0], [0, 0, -1], FASCIA, S.plain);
    this.quad([x1, ye - 0.06, z1], [x0, ye - 0.06, z1], [x0, ye, z1], [x1, ye, z1], [0, 0, 1], FASCIA, S.plain);
    this.quad([x1, ye - 0.06, z0], [x1, ye - 0.06, z1], [x1, ye, z1], [x1, ye, z0], [1, 0, 0], FASCIA, S.plain);
    this.quad([x0, ye - 0.06, z1], [x0, ye - 0.06, z0], [x0, ye, z0], [x0, ye, z1], [-1, 0, 0], FASCIA, S.plain);
    // Soffits under the overhang.
    return top;
  }
  /** An upright prism of n sides, radius r, round (cx, cz) from y0 to y1 (posts, columns, tanks, silos), its top capped. */
  prism(
    cx: number,
    cz: number,
    r: number,
    y0: number,
    y1: number,
    n: number,
    k: THREE.Color,
    s: number = S.plain,
    top: THREE.Color | null = k,
  ) {
    for (let i = 0; i < n; i++) {
      const a0 = (i / n) * Math.PI * 2,
        a1 = ((i + 1) / n) * Math.PI * 2,
        am = (a0 + a1) / 2;
      const p0 = [cx + Math.cos(a0) * r, cz + Math.sin(a0) * r],
        p1 = [cx + Math.cos(a1) * r, cz + Math.sin(a1) * r];
      this.quad(
        [p1[0], y0, p1[1]],
        [p0[0], y0, p0[1]],
        [p0[0], y1, p0[1]],
        [p1[0], y1, p1[1]],
        [Math.cos(am), 0, Math.sin(am)],
        k,
        s,
        0,
        0,
        0,
        y1,
      );
      if (top) this.tri([cx, y1, cz], [p1[0], y1, p1[1]], [p0[0], y1, p0[1]], [0, 1, 0], top, S.plain, 0, 0, 0, 0, 0);
    }
  }
  /** A spire or a pyramid roof: from a square (half-size r) round (cx, cz) at y0 to a point at y1. */
  spire(cx: number, cz: number, r: number, y0: number, y1: number, k: THREE.Color, n = 4, rot = Math.PI / 4) {
    for (let i = 0; i < n; i++) {
      const a0 = rot + (i / n) * Math.PI * 2,
        a1 = rot + ((i + 1) / n) * Math.PI * 2,
        am = (a0 + a1) / 2;
      const p0 = [cx + Math.cos(a0) * r, y0, cz + Math.sin(a0) * r],
        p1 = [cx + Math.cos(a1) * r, y0, cz + Math.sin(a1) * r];
      const slope = r / (y1 - y0);
      const nn = new THREE.Vector3(Math.cos(am), slope, Math.sin(am)).normalize().toArray();
      this.tri(p1, p0, [cx, y1, cz], nn, k, S.slate, 0, 0, 0, 0, 0);
    }
  }
  /** A parapet round a flat roof at h: a low wall `t` thick and `up` high on each edge, its coping lighter. */
  parapet(
    ax: number,
    az: number,
    bx: number,
    bz: number,
    h: number,
    up: number,
    t: number,
    wall: THREE.Color,
    s: number,
    coping: THREE.Color,
  ) {
    // Outside faces carry on the wall below (its texture); inside and the top plain.
    const y1 = h + up;
    this.quad([ax, h, bz], [bx, h, bz], [bx, y1, bz], [ax, y1, bz], [0, 0, 1], wall, S.plain);
    this.quad([bx, h, az], [ax, h, az], [ax, y1, az], [bx, y1, az], [0, 0, -1], wall, S.plain);
    this.quad([bx, h, bz], [bx, h, az], [bx, y1, az], [bx, y1, bz], [1, 0, 0], wall, S.plain);
    this.quad([ax, h, az], [ax, h, bz], [ax, y1, bz], [ax, y1, az], [-1, 0, 0], wall, S.plain);
    const inner = wall.clone().multiplyScalar(0.8);
    this.quad([bx - t, h, bz - t], [ax + t, h, bz - t], [ax + t, y1, bz - t], [bx - t, y1, bz - t], [0, 0, -1], inner, S.plain);
    this.quad([ax + t, h, az + t], [bx - t, h, az + t], [bx - t, y1, az + t], [ax + t, y1, az + t], [0, 0, 1], inner, S.plain);
    this.quad([bx - t, h, az + t], [bx - t, h, bz - t], [bx - t, y1, bz - t], [bx - t, y1, az + t], [-1, 0, 0], inner, S.plain);
    this.quad([ax + t, h, bz - t], [ax + t, h, az + t], [ax + t, y1, az + t], [ax + t, y1, bz - t], [1, 0, 0], inner, S.plain);
    // The coping: a frame on top.
    const c = 0.015;
    for (const [x0, z0, x1, z1] of [
      [ax - c, az - c, bx + c, az + t],
      [ax - c, bz - t, bx + c, bz + c],
      [ax - c, az + t, ax + t, bz - t],
      [bx - t, az + t, bx + c, bz - t],
    ])
      this.quad([x0, y1, z0], [x0, y1, z1], [x1, y1, z1], [x1, y1, z0], [0, 1, 0], coping, S.plain);
    void s;
  }
  get empty(): boolean {
    return this.n === 0;
  }
  /** Its geometry; `bounds` if what it holds is known to lie in that sphere (else it's worked out). */
  build(bounds?: THREE.Sphere): THREE.BufferGeometry {
    const g = new THREE.BufferGeometry();
    const n = this.n;
    g.setAttribute('position', new THREE.BufferAttribute(this.pos.slice(0, n * 3), 3));
    g.setAttribute('normal', new THREE.BufferAttribute(this.nrm.slice(0, n * 3), 3));
    g.setAttribute('color', new THREE.BufferAttribute(this.col.slice(0, n * 3), 3));
    g.setAttribute('aStyle', new THREE.BufferAttribute(this.style.slice(0, n), 1));
    g.setAttribute('aWall', new THREE.BufferAttribute(this.wall.slice(0, n * 3), 3));
    const ids = this.idx.subarray(0, this.ni);
    let index: Uint16Array | Uint32Array;
    if (n > 65535) index = ids.slice();
    else (index = new Uint16Array(ids.length)).set(ids);
    g.setIndex(new THREE.BufferAttribute(index, 1));
    if (bounds) g.boundingSphere = bounds;
    else g.computeBoundingSphere();
    return g;
  }
}

/** A box `hu` either way along (ux, uy) and `hv` across it, from y0 to y1, round (cx, cy): for what isn't square to the map. */
export function orientedBox(
  w: Walls,
  cx: number,
  cy: number,
  ux: number,
  uy: number,
  hu: number,
  hv: number,
  y0: number,
  y1: number,
  k: THREE.Color,
): void {
  const vx = -uy,
    vy = ux;
  const P = (a: number, b: number, h: number) => [cx + ux * a + vx * b, h, cy + uy * a + vy * b];
  const sides: [number, number, number, number, number[]][] = [
    [hu, -hv, hu, hv, [ux, 0, uy]],
    [-hu, hv, -hu, -hv, [-ux, 0, -uy]],
    [hu, hv, -hu, hv, [vx, 0, vy]],
    [-hu, -hv, hu, -hv, [-vx, 0, -vy]],
  ];
  for (const [a0, b0, a1, b1, n] of sides) {
    // Wound so it faces out along n.
    const A = P(a0, b0, y0),
      B = P(a1, b1, y0),
      Cc = P(a1, b1, y1),
      D = P(a0, b0, y1);
    const ex = B[0] - A[0],
      ez = B[2] - A[2];
    // (B - A) × up points out for a quad wound A, B, C, D seen from outside: its x is -ez, its z ex.
    if (-ez * n[0] + ex * n[2] > 0) w.quad(A, B, Cc, D, n, k, S.plain);
    else w.quad(B, A, D, Cc, n, k, S.plain);
  }
  w.quad(P(-hu, -hv, y1), P(-hu, hv, y1), P(hu, hv, y1), P(hu, -hv, y1), [0, 1, 0], k, S.plain);
}

/** Walls that keep nothing: for a pass that only wants a building's other parts. */
export class NoWalls extends Walls {
  override quad(): void {}
  override tri(): void {}
}
