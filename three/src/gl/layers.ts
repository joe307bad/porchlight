// Two ways of putting many things on the GPU cheaply.
//
// InstancedLayer: one base shape drawn n times in one call, each instance four floats (x, y, heading, colour word).
// The buffer is written in place each frame (no objects, no allocation once it's big enough) and only the part used
// is uploaded.
//
// RibbonBuilder: polylines as triangle ribbons with round joins and ends, built once into one geometry, widened on
// the GPU to their least pixels (materials.ts).

import * as THREE from 'three';

export class InstancedLayer {
  readonly mesh: THREE.Mesh;
  private readonly geo: THREE.InstancedBufferGeometry;
  private attr: THREE.InstancedBufferAttribute;
  private data: Float32Array;
  count = 0;

  constructor(base: THREE.BufferGeometry, material: THREE.Material, capacity = 1024) {
    const geo = new THREE.InstancedBufferGeometry();
    geo.index = base.index;
    for (const [name, a] of Object.entries(base.attributes)) geo.setAttribute(name, a);
    this.data = new Float32Array(capacity * 4);
    this.attr = new THREE.InstancedBufferAttribute(this.data, 4).setUsage(THREE.DynamicDrawUsage);
    geo.setAttribute('aInst', this.attr);
    geo.instanceCount = 0;
    this.geo = geo;
    this.mesh = new THREE.Mesh(geo, material);
    this.mesh.frustumCulled = false;
  }

  begin(): void {
    this.count = 0;
  }

  /** Room for n more this frame (call before a run of push()es that might pass the end). */
  reserve(n: number): void {
    const need = (this.count + n) * 4;
    if (need <= this.data.length) return;
    let cap = this.data.length;
    while (cap < need) cap *= 2;
    const next = new Float32Array(cap);
    next.set(this.data.subarray(0, this.count * 4));
    this.data = next;
    this.attr = new THREE.InstancedBufferAttribute(this.data, 4).setUsage(THREE.DynamicDrawUsage);
    this.geo.setAttribute('aInst', this.attr);
  }

  push(x: number, y: number, h: number, word: number): void {
    const o = this.count * 4;
    if (o + 4 > this.data.length) this.reserve(1);
    const d = this.data;
    d[o] = x;
    d[o + 1] = y;
    d[o + 2] = h;
    d[o + 3] = word;
    this.count++;
  }

  /** Raw access for hot loops: the buffer and the next free float, after reserve(). */
  get buffer(): Float32Array {
    return this.data;
  }

  end(): void {
    this.geo.instanceCount = this.count;
    this.attr.clearUpdateRanges();
    if (this.count > 0) {
      this.attr.addUpdateRange(0, this.count * 4);
      this.attr.needsUpdate = true;
    }
    this.mesh.visible = this.count > 0;
  }

  /** Draw with another base shape and material (playing: the street's models), keeping the instances. */
  swap(base: THREE.BufferGeometry, material: THREE.Material): void {
    for (const name of Object.keys(this.geo.attributes)) if (name !== 'aInst') this.geo.deleteAttribute(name);
    this.geo.index = base.index;
    for (const [name, a] of Object.entries(base.attributes)) this.geo.setAttribute(name, a);
    this.mesh.material = material;
  }

  dispose(): void {
    this.geo.dispose();
  }
}

export class RibbonBuilder {
  private center: number[] = [];
  private dir: number[] = [];
  private half: number[] = [];
  private minPx: number[] = [];
  private ys: number[] = [];
  private color: number[] = [];
  private index: number[] = [];
  private n = 0;

  private vert(cx: number, cy: number, dx: number, dy: number, half: number, minPx: number, y: number, c: THREE.Color): number {
    this.center.push(cx, cy);
    this.dir.push(dx, dy);
    this.half.push(half);
    this.minPx.push(minPx);
    this.ys.push(y);
    this.color.push(c.r, c.g, c.b);
    return this.n++;
  }

  /** A disc at (x, y): a joint or an end. */
  disc(x: number, y: number, half: number, minPx: number, height: number, c: THREE.Color, segs = 10): void {
    const mid = this.vert(x, y, 0, 0, half, minPx, height, c);
    const first = this.n;
    for (let k = 0; k < segs; k++) {
      const a = (k / segs) * Math.PI * 2;
      this.vert(x, y, Math.cos(a), Math.sin(a), half, minPx, height, c);
    }
    for (let k = 0; k < segs; k++) this.index.push(mid, first + ((k + 1) % segs), first + k);
  }

  /** A polyline (flat x, y, … in tiles): a quad a segment, a disc at each point (`joints` false: none). */
  line(pts: ArrayLike<number>, half: number, minPx: number, height: number, color: string | THREE.Color, joints = true, closed = false): void {
    const c = color instanceof THREE.Color ? color : new THREE.Color(color);
    const n = Math.floor(pts.length / 2);
    if (n < 2) return;
    const seg = (ax: number, ay: number, bx: number, by: number) => {
      const len = Math.hypot(bx - ax, by - ay);
      if (len < 1e-6) return;
      const nx = -(by - ay) / len, ny = (bx - ax) / len;
      const a = this.vert(ax, ay, nx, ny, half, minPx, height, c);
      const b = this.vert(ax, ay, -nx, -ny, half, minPx, height, c);
      const d = this.vert(bx, by, nx, ny, half, minPx, height, c);
      const e = this.vert(bx, by, -nx, -ny, half, minPx, height, c);
      this.index.push(a, d, b, b, d, e);
    };
    for (let i = 0; i + 1 < n; i++) seg(pts[2 * i], pts[2 * i + 1], pts[2 * i + 2], pts[2 * i + 3]);
    if (closed) seg(pts[2 * n - 2], pts[2 * n - 1], pts[0], pts[1]);
    // Round joints only where the line turns (and its ends): on a straight run the quads already meet.
    if (joints)
      for (let i = 0; i < n; i++) {
        if (i > 0 && i < n - 1) {
          const ax = pts[2 * i] - pts[2 * i - 2], ay = pts[2 * i + 1] - pts[2 * i - 1];
          const bx = pts[2 * i + 2] - pts[2 * i], by = pts[2 * i + 3] - pts[2 * i + 1];
          const la = Math.hypot(ax, ay), lb = Math.hypot(bx, by);
          if (la > 1e-6 && lb > 1e-6 && (ax * bx + ay * by) / (la * lb) > 0.995) continue;
        }
        this.disc(pts[2 * i], pts[2 * i + 1], half, minPx, height, c, 8);
      }
  }

  /** A ring (an annulus between r - half and r + half), as a closed line round a circle. */
  ring(x: number, y: number, r: number, half: number, minPx: number, height: number, color: string, segs = 48): void {
    const pts: number[] = [];
    for (let k = 0; k < segs; k++) {
      const a = (k / segs) * Math.PI * 2;
      pts.push(x + Math.cos(a) * r, y + Math.sin(a) * r);
    }
    this.line(pts, half, minPx, height, color, false, true);
  }

  get empty(): boolean {
    return this.n === 0;
  }

  build(): THREE.BufferGeometry {
    const g = new THREE.BufferGeometry();
    // Positions only matter to three for bounds; the shader places everything from aCenter.
    const pos = new Float32Array(this.n * 3);
    for (let i = 0; i < this.n; i++) {
      pos[i * 3] = this.center[i * 2];
      pos[i * 3 + 1] = this.ys[i];
      pos[i * 3 + 2] = this.center[i * 2 + 1];
    }
    g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
    g.setAttribute('aCenter', new THREE.Float32BufferAttribute(this.center, 2));
    g.setAttribute('aDir', new THREE.Float32BufferAttribute(this.dir, 2));
    g.setAttribute('aHalf', new THREE.Float32BufferAttribute(this.half, 1));
    g.setAttribute('aMinPx', new THREE.Float32BufferAttribute(this.minPx, 1));
    g.setAttribute('aY', new THREE.Float32BufferAttribute(this.ys, 1));
    g.setAttribute('color', new THREE.Float32BufferAttribute(this.color, 3));
    g.setIndex(this.n > 65535 ? new THREE.Uint32BufferAttribute(this.index, 1) : new THREE.Uint16BufferAttribute(this.index, 1));
    return g;
  }
}
