// What moves (and the furniture of the street) at street level, playing: a car with its glass, wheels and lamps; a
// townsperson with legs and arms that swing as they walk; a train carriage with its band of windows; trees that sway a
// little; street lamps and traffic signals. Each is one small mesh drawn instanced (layers.ts), so a street full of
// them is one draw call a kind, and its parts (paint, glass, tyres, skin...) are told apart by a vertex attribute and
// coloured and lit in one shader, with a soft shadow on the ground under it.
//
// Sizes are true (a tile is about 4 m): a car 1.1 tiles long, a person 0.45 tall. Nose to +x, as the map's models.

import * as THREE from 'three';
import { ENV, GLSL_COMMON, GLSL_OUT, fogUniforms } from './env.ts';

/** Parts, by the aPart attribute. */
export const PART = { paint: 0, one: 1, two: 2, three: 3, front: 3, back: 4, metal: 5, bulb: 6, shadow: 7 } as const;

class ModelBuilder {
  pos: number[] = [];
  nrm: number[] = [];
  part: number[] = [];
  limb: number[] = [];

  private tri(a: number[], b: number[], c: number[], part: number, limb: number, n?: number[]) {
    const nn = n ?? new THREE.Vector3(b[0] - a[0], b[1] - a[1], b[2] - a[2]).cross(new THREE.Vector3(c[0] - a[0], c[1] - a[1], c[2] - a[2])).normalize().toArray();
    for (const p of [a, b, c]) {
      this.pos.push(p[0], p[1], p[2]);
      this.nrm.push(nn[0], nn[1], nn[2]);
      this.part.push(part);
      this.limb.push(limb);
    }
  }

  quad(a: number[], b: number[], c: number[], d: number[], part: number, limb = 0) {
    this.tri(a, b, c, part, limb);
    this.tri(a, c, d, part, limb);
  }

  /**
   * A box narrowing from its bottom (x0..x1, z0..z1 at y0) to its top (tx0..tx1, tz0..tz1 at y1): a car's cabin, or
   * (with top = bottom) a plain box. `sides` paints the four sides, `top` the top; no bottom.
   */
  hull(b: [number, number, number, number], t: [number, number, number, number], y0: number, y1: number, sides: number, top: number, limb = 0, bottom = false) {
    const [x0, x1, z0, z1] = b;
    const [tx0, tx1, tz0, tz1] = t;
    const B = [[x0, y0, z0], [x1, y0, z0], [x1, y0, z1], [x0, y0, z1]];
    const T = [[tx0, y1, tz0], [tx1, y1, tz0], [tx1, y1, tz1], [tx0, y1, tz1]];
    this.quad(T[0], T[3], T[2], T[1], top, limb);
    if (bottom) this.quad(B[0], B[1], B[2], B[3], sides, limb);
    this.quad(B[0], T[0], T[1], B[1], sides, limb); // -z
    this.quad(B[1], T[1], T[2], B[2], sides, limb); // +x
    this.quad(B[2], T[2], T[3], B[3], sides, limb); // +z
    this.quad(B[3], T[3], T[0], B[0], sides, limb); // -x
  }

  box(x0: number, x1: number, y0: number, y1: number, z0: number, z1: number, part: number, limb = 0) {
    this.hull([x0, x1, z0, z1], [x0, x1, z0, z1], y0, y1, part, part, limb);
  }

  /** Any of three's geometries, moved by m, all one part; `round` gives it normals out from `round` (a soft blob). */
  add(g: THREE.BufferGeometry, m: THREE.Matrix4, part: number, limb = 0, round?: THREE.Vector3) {
    const geo = (g.index ? g.toNonIndexed() : g).applyMatrix4(m);
    geo.computeVertexNormals();
    const p = geo.attributes.position as THREE.BufferAttribute;
    const n = geo.attributes.normal as THREE.BufferAttribute;
    const v = new THREE.Vector3();
    for (let i = 0; i < p.count; i++) {
      this.pos.push(p.getX(i), p.getY(i), p.getZ(i));
      if (round) {
        v.set(p.getX(i), p.getY(i), p.getZ(i)).sub(round).normalize();
        this.nrm.push(v.x, v.y, v.z);
      } else this.nrm.push(n.getX(i), n.getY(i), n.getZ(i));
      this.part.push(part);
      this.limb.push(limb);
    }
  }

  /** A soft shadow on the ground: a quad (half-sizes hx, hz) the shader fades from its middle (its corners carry ±1 in the normal). */
  shadow(hx: number, hz: number, cx = 0) {
    const corner = (u: number, v: number) => {
      this.pos.push(cx + u * hx, 0.006, v * hz);
      this.nrm.push(u, 0, v);
      this.part.push(PART.shadow);
      this.limb.push(0);
    };
    for (const [u, v] of [[-1, -1], [-1, 1], [1, 1], [-1, -1], [1, 1], [1, -1]]) corner(u, v);
  }

  build(): THREE.BufferGeometry {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(this.pos, 3));
    g.setAttribute('normal', new THREE.Float32BufferAttribute(this.nrm, 3));
    g.setAttribute('aPart', new THREE.Float32BufferAttribute(this.part, 1));
    g.setAttribute('aLimb', new THREE.Float32BufferAttribute(this.limb, 1));
    return g;
  }
}

const M = () => new THREE.Matrix4();

/**
 * A car: 1.1 by 0.45 tiles, 0.37 tall. Paint, glass (1), tyres (2), headlamps (3), tail lamps (4), hubs (5), plates (6).
 * `far`: the same shape in a tenth of the triangles (past 45 tiles, where wheels are a dark band).
 */
export function carModel(far = false): THREE.BufferGeometry {
  const b = new ModelBuilder();
  if (far) {
    b.shadow(0.66, 0.31);
    b.box(-0.55, 0.55, 0.03, 0.12, -0.2, 0.2, 2);
    b.hull([-0.55, 0.55, -0.215, 0.215], [-0.56, 0.56, -0.225, 0.225], 0.1, 0.22, 0, 0);
    b.hull([-0.37, 0.17, -0.215, 0.215], [-0.27, 0.0, -0.18, 0.18], 0.22, 0.37, 1, 0);
    b.box(0.556, 0.565, 0.13, 0.17, -0.2, 0.2, PART.front);
    b.box(-0.565, -0.556, 0.15, 0.19, -0.21, 0.21, PART.back);
    return b.build();
  }
  b.shadow(0.66, 0.31);
  // Body: sills flaring out to the waist, then in to the shoulders; the bonnet and boot on it, their edges eased.
  b.hull([-0.53, 0.53, -0.2, 0.2], [-0.56, 0.565, -0.225, 0.225], 0.055, 0.13, 0, 0);
  b.hull([-0.56, 0.565, -0.225, 0.225], [-0.555, 0.555, -0.218, 0.218], 0.13, 0.19, 0, 0);
  b.hull([0.15, 0.555, -0.218, 0.218], [0.19, 0.53, -0.2, 0.2], 0.19, 0.232, 0, 0);
  b.hull([-0.555, -0.36, -0.218, 0.218], [-0.54, -0.38, -0.2, 0.2], 0.19, 0.242, 0, 0);
  // The glasshouse, raked front and back, and its roof.
  b.hull([-0.37, 0.17, -0.215, 0.215], [-0.27, 0.0, -0.18, 0.18], 0.19, 0.355, 1, 0);
  b.hull([-0.27, 0.0, -0.18, 0.18], [-0.255, -0.01, -0.172, 0.172], 0.355, 0.37, 0, 0);
  // Pillars between the side windows.
  b.box(-0.11, -0.085, 0.2, 0.36, -0.205, 0.205, 0);
  // Wheels (their arches dark), lamps, bumpers.
  const wheel = new THREE.CylinderGeometry(0.088, 0.088, 0.07, 10).rotateX(Math.PI / 2);
  const hub = new THREE.CylinderGeometry(0.05, 0.05, 0.074, 6).rotateX(Math.PI / 2);
  for (const x of [-0.34, 0.34])
    for (const z of [-0.19, 0.19]) {
      b.add(wheel, M().makeTranslation(x, 0.088, z), 2);
      b.add(hub, M().makeTranslation(x, 0.088, z), PART.metal);
    }
  for (const z of [-1, 1]) {
    b.box(0.555, 0.565, 0.13, 0.17, z > 0 ? 0.12 : -0.205, z > 0 ? 0.205 : -0.12, PART.front);
    b.box(-0.565, -0.555, 0.15, 0.19, z > 0 ? 0.13 : -0.21, z > 0 ? 0.21 : -0.13, PART.back);
  }
  b.box(0.555, 0.58, 0.055, 0.105, -0.22, 0.22, 2);
  b.box(-0.58, -0.555, 0.055, 0.105, -0.22, 0.22, 2);
  // Number plates, and the mirrors.
  b.box(0.58, 0.585, 0.065, 0.1, -0.06, 0.06, 6);
  b.box(-0.585, -0.58, 0.12, 0.15, -0.06, 0.06, 6);
  for (const z of [-1, 1]) b.box(0.08, 0.13, 0.22, 0.26, z > 0 ? 0.215 : -0.25, z > 0 ? 0.25 : -0.215, 0);
  return b.build();
}

/**
 * A person 0.45 tiles tall: shirt (paint), trousers (1), skin (2), hair (3), shoes (4), eyes (5). aLimb: ±1 the legs,
 * ±2 the arms (each swinging against the leg on its side). Nose to +x.
 */
export function personModel(far = false): THREE.BufferGeometry {
  const b = new ModelBuilder();
  if (far) {
    // Past 30 tiles: legs, body, head as three boxes (no limbs to swing).
    b.shadow(0.1, 0.1);
    b.box(-0.024, 0.024, 0.0, 0.215, -0.055, 0.055, 1);
    b.hull([-0.036, 0.036, -0.065, 0.065], [-0.034, 0.034, -0.07, 0.07], 0.2, 0.36, 0, 0);
    b.box(-0.04, 0.045, 0.37, 0.46, -0.04, 0.04, 2);
    return b.build();
  }
  b.shadow(0.1, 0.1);
  for (const side of [1, -1]) {
    const z = side * 0.031;
    // Thigh to ankle, narrowing; a shoe longer than it's wide.
    b.hull([-0.026, 0.026, z - 0.026, z + 0.026], [-0.02, 0.02, z - 0.019, z + 0.019], 0.025, 0.215, 1, 1, side);
    b.hull([-0.026, 0.05, z - 0.021, z + 0.021], [-0.024, 0.03, z - 0.019, z + 0.019], 0.0, 0.028, 4, 4, side);
    // Upper arm into the sleeve, the forearm and a hand.
    const az = side * 0.084;
    b.hull([-0.016, 0.016, az - 0.015, az + 0.015], [-0.019, 0.019, az - 0.018, az + 0.018], 0.27, 0.352, 0, 0, -2 * side);
    b.hull([-0.013, 0.013, az - 0.012, az + 0.012], [-0.016, 0.016, az - 0.015, az + 0.015], 0.215, 0.27, 2, 2, -2 * side);
    b.box(-0.014, 0.016, 0.188, 0.215, az - 0.011, az + 0.011, 2, -2 * side);
  }
  // Hips, then a torso broader at the shoulders than the waist.
  b.hull([-0.034, 0.034, -0.058, 0.058], [-0.036, 0.036, -0.06, 0.06], 0.195, 0.24, 1, 1);
  b.hull([-0.035, 0.035, -0.058, 0.058], [-0.036, 0.04, -0.072, 0.072], 0.24, 0.35, 0, 0);
  b.hull([-0.036, 0.04, -0.072, 0.072], [-0.026, 0.028, -0.05, 0.05], 0.35, 0.365, 0, 0);
  b.box(-0.013, 0.015, 0.36, 0.385, -0.014, 0.014, 2);
  const c = new THREE.Vector3(0.004, 0.415, 0);
  b.add(new THREE.IcosahedronGeometry(0.044, 2), M().makeScale(0.95, 1.12, 0.88).setPosition(c.x, c.y, c.z), 2, 0, c);
  // Hair over the back and crown; the eyes, so you can tell which way they face.
  const hc = new THREE.Vector3(-0.006, 0.43, 0);
  b.add(new THREE.IcosahedronGeometry(0.047, 1), M().makeScale(0.92, 0.78, 0.96).setPosition(hc.x, hc.y, hc.z), 3, 0, hc);
  for (const z of [-0.016, 0.016]) b.box(0.041, 0.046, 0.418, 0.426, z - 0.005, z + 0.005, 5);
  return b.build();
}

/** A train carriage `len` tiles long, 0.78 wide, a tile tall: paint, windows (1), bogies (2), roof (5). */
/**
 * A carriage as the game builds one (Carriage.cs, Trains.cs): 6 tiles by 1.5, its floor at 0.14, windows from the sill
 * (0.42) to the lintel (0.74), eaves at 0.92 and the roof at 1. Two doors a side, benches along the walls inside, a bogie
 * under each end. Its front faces +x; +z is its right, so the platform's (left) doors are on -z. `roof` false: open
 * from above, for the train you're in, so you can see in. Parts: paint, glass (1), bogies (2), benches (3), floor (4),
 * roof (metal).
 */
export function carriageModel(roof = true): THREE.BufferGeometry {
  const b = new ModelBuilder();
  const h = 3, w = 0.75, t = 0.05;
  const FLOOR = 0.14, SILL = 0.42, LINTEL = 0.74, EAVES = 0.92;
  b.shadow(h + 0.1, w + 0.05);
  for (const x of [-2.3, 2.3]) b.box(x - 0.5, x + 0.5, 0, 0.12, -0.55, 0.55, 2);
  b.box(-h, h, 0.1, FLOOR, -w, w, 4);
  const doors = [-1.4, 1.4];
  for (const [z0, z1] of [
    [-w, -w + t],
    [w - t, w],
  ]) {
    // Between the doors: a panel below the sill, glass between pillars, a band above the lintel.
    let from = -h;
    for (const d of [...doors, h + 0.3]) {
      const to = d - 0.3;
      if (to > from) {
        b.box(from, to, FLOOR, SILL, z0, z1, 0);
        b.box(from, to, LINTEL, EAVES, z0, z1, 0);
        for (let x = from + 0.04; x < to - 0.05; x += 0.62) b.box(x, x + 0.08, SILL, LINTEL, z0, z1, 0);
        b.box(to - 0.08, to, SILL, LINTEL, z0, z1, 0);
      }
      // The door: glass in its upper half, its frame and lintel painted.
      if (d < h) {
        b.box(d - 0.3, d + 0.3, 0.84, EAVES, z0, z1, 0);
        b.box(d - 0.3, d - 0.26, FLOOR, 0.84, z0, z1, 0);
        b.box(d + 0.26, d + 0.3, FLOOR, 0.84, z0, z1, 0);
        const zz = z0 < 0 ? [z0 + 0.01, z0 + 0.03] : [z1 - 0.03, z1 - 0.01];
        b.box(d - 0.26, d + 0.26, SILL, 0.8, zz[0], zz[1], 1);
      }
      from = d + 0.3;
    }
  }
  // The ends, with a window each.
  for (const [x0, x1] of [
    [-h, -h + t],
    [h - t, h],
  ]) {
    b.box(x0, x1, FLOOR, SILL, -w, w, 0);
    b.box(x0, x1, LINTEL, EAVES, -w, w, 0);
    b.box(x0, x1, SILL, LINTEL, -w, -0.3, 0);
    b.box(x0, x1, SILL, LINTEL, 0.3, w, 0);
    b.box(x0, x1, SILL, LINTEL, -0.3, 0.3, 1);
  }
  // Benches along each wall.
  for (const [a, c] of [
    [0.35, 1.2],
    [2.0, 4.0],
    [4.8, 5.65],
  ])
    for (const [z0, z1] of [
      [-w + t, -w + 0.3],
      [w - 0.3, w - t],
    ]) {
      b.box(a - h, c - h, FLOOR, 0.26, z0, z1, 3);
      const back = z0 < 0 ? [z0, z0 + 0.06] : [z1 - 0.06, z1];
      b.box(a - h, c - h, 0.26, 0.44, back[0], back[1], 3);
    }
  if (roof) b.hull([-h, h, -w, w], [-h + 0.05, h - 0.05, -0.5, 0.5], EAVES, 1.0, PART.metal, PART.metal);
  return b.build();
}

/** A broadleaf tree about 2.2 tiles tall: foliage (paint), bark (1). `far`: a lighter one, for past 60 tiles. */
export function treeModel(far = false): THREE.BufferGeometry {
  const b = new ModelBuilder();
  const d = far ? 0 : 1;
  b.shadow(0.75, 0.75, 0.6);
  b.add(new THREE.CylinderGeometry(0.045, 0.075, 1.0, far ? 4 : 6), M().makeTranslation(0, 0.5, 0), 1);
  const c = new THREE.Vector3(0, 1.45, 0);
  b.add(new THREE.IcosahedronGeometry(0.62, d), M().makeScale(1, 0.85, 1).setPosition(0, 1.4, 0), 0, 0, c);
  b.add(new THREE.IcosahedronGeometry(0.45, d), M().makeTranslation(0.28, 1.75, 0.15), 0, 0, c);
  if (!far) b.add(new THREE.IcosahedronGeometry(0.42, d), M().makeTranslation(-0.25, 1.6, -0.22), 0, 0, c);
  return b.build();
}

/** A fir about 2.6 tiles tall: foliage (paint), bark (1). `far`: a lighter one. */
export function firModel(far = false): THREE.BufferGeometry {
  const b = new ModelBuilder();
  b.shadow(0.55, 0.55, 0.7);
  b.add(new THREE.CylinderGeometry(0.04, 0.06, 0.6, far ? 4 : 5), M().makeTranslation(0, 0.3, 0), 1);
  for (const [r, y, hgt] of [
    [0.62, 0.95, 1.0],
    [0.48, 1.55, 0.85],
    [0.32, 2.1, 0.7],
  ])
    b.add(new THREE.ConeGeometry(r, hgt, far ? 6 : 9), M().makeTranslation(0, y, 0), 0, 0, new THREE.Vector3(0, y - hgt, 0));
  return b.build();
}

/** A tuft of grass: four fine blades, crossed, about 0.025 tiles (a hand's height to a person) tall (paint), tips lighter. */
export function grassModel(): THREE.BufferGeometry {
  const b = new ModelBuilder();
  for (let k = 0; k < 4; k++) {
    const a = (k / 4) * Math.PI + 0.3;
    const c = Math.cos(a) * 0.006, s = Math.sin(a) * 0.006;
    const ox = Math.cos(a * 3.1) * 0.016, oz = Math.sin(a * 2.3) * 0.016;
    // One blade a triangle, two-sided by the material (normals up, so they light as the lawn does).
    b.pos.push(ox - c, 0, oz - s, ox + c, 0, oz + s, ox + 0.008 * (k - 1.5), 0.018 + 0.005 * k, oz);
    for (let i = 0; i < 3; i++) {
      b.nrm.push(0, 1, 0);
      b.part.push(0);
      b.limb.push(i === 2 ? 1 : 0);
    }
  }
  return b.build();
}

/** A fire hydrant, 0.2 tiles tall: red (paint), its caps metal (5). */
export function hydrantModel(): THREE.BufferGeometry {
  const b = new ModelBuilder();
  b.shadow(0.06, 0.06);
  b.add(new THREE.CylinderGeometry(0.035, 0.04, 0.16, 8), M().makeTranslation(0, 0.08, 0), 0);
  b.add(new THREE.SphereGeometry(0.036, 8, 4, 0, Math.PI * 2, 0, Math.PI / 2), M().makeTranslation(0, 0.16, 0), 0);
  b.add(new THREE.CylinderGeometry(0.014, 0.014, 0.1, 6).rotateX(Math.PI / 2), M().makeTranslation(0, 0.11, 0), PART.metal);
  return b.build();
}

/** A mailbox on its post, 0.3 tiles up: the box (paint), the post (1), the flag (4). */
export function mailboxModel(): THREE.BufferGeometry {
  const b = new ModelBuilder();
  b.box(-0.012, 0.012, 0, 0.26, -0.012, 0.012, 1);
  b.box(-0.06, 0.06, 0.26, 0.31, -0.028, 0.028, 0);
  b.add(new THREE.CylinderGeometry(0.028, 0.028, 0.12, 8, 1, false, 0, Math.PI).rotateZ(Math.PI / 2), M().makeTranslation(0, 0.31, 0), 0);
  b.box(-0.02, -0.014, 0.3, 0.36, 0.028, 0.034, 4);
  return b.build();
}

/** A street lamp, 2 tiles tall, its arm reaching +x over the road: post (metal), lamp (3). */
export function lampModel(): THREE.BufferGeometry {
  const b = new ModelBuilder();
  b.add(new THREE.CylinderGeometry(0.022, 0.03, 2.0, 6), M().makeTranslation(0, 1.0, 0), PART.metal);
  b.box(0, 0.42, 1.94, 1.98, -0.015, 0.015, PART.metal);
  b.box(0.3, 0.5, 1.9, 1.96, -0.05, 0.05, PART.metal);
  b.box(0.31, 0.49, 1.895, 1.905, -0.045, 0.045, PART.front);
  return b.build();
}

/**
 * A traffic signal: a post, a head of three lenses on each side, the one lit (stage 0 green at the bottom, 1 amber, 2
 * red at the top) the layer's colour, the others dark glass.
 */
export function signalModel(stage: number): THREE.BufferGeometry {
  const b = new ModelBuilder();
  b.add(new THREE.CylinderGeometry(0.02, 0.025, 0.95, 6), M().makeTranslation(0, 0.475, 0), PART.metal);
  b.box(-0.045, 0.045, 0.88, 1.2, -0.045, 0.045, 2);
  // A hood over each lens isn't worth the triangles: the lenses stand a little proud of the head, front and back.
  const lens = new THREE.CylinderGeometry(0.03, 0.03, 0.1, 10).rotateZ(Math.PI / 2);
  for (let k = 0; k < 3; k++) {
    const y = 0.94 + k * 0.1;
    b.add(lens, M().makeTranslation(0, y, 0), k === stage ? PART.bulb : 1);
    b.add(lens.clone().rotateY(Math.PI / 2), M().makeTranslation(0, y, 0), k === stage ? PART.bulb : 1);
  }
  return b.build();
}

/** A stop sign: a post and a red octagon facing both ways. */
export function stopModel(): THREE.BufferGeometry {
  const b = new ModelBuilder();
  b.add(new THREE.CylinderGeometry(0.015, 0.015, 0.7, 5), M().makeTranslation(0, 0.35, 0), PART.metal);
  b.add(new THREE.CylinderGeometry(0.1, 0.1, 0.015, 8).rotateZ(Math.PI / 2).rotateX(Math.PI / 8), M().makeTranslation(0, 0.72, 0), PART.bulb);
  return b.build();
}

const C = (hex: string) => new THREE.Color(hex);
const pad = (list: THREE.Color[], n: number) => {
  const out = list.slice(0, n);
  while (out.length < n) out.push(out[out.length % Math.max(1, list.length)] ?? C('#ffffff'));
  return out;
};

export const CAR_PAINTS = ['#e9e9e6', '#b9bdc2', '#1d1e22', '#5d6167', '#1f3d6b', '#8e1e1e', '#3c6fa6', '#2f5640', '#c4b48e', '#f2f2ef', '#9a9ea3', '#5a1f2a'];
export const SHIRTS = ['#3b5b8a', '#c94f3d', '#e8e4d8', '#2f2f35', '#6f8f4e', '#d9a441', '#8a4f7d', '#4f7f9f', '#b5b2a8', '#7a3b2e', '#1f4f4a', '#e0c9b0'];
export const TROUSERS = ['#2b3a55', '#3a3a3c', '#6b5a45', '#1e2833'];
export const SKINS = ['#f1c7a5', '#d9a17c', '#a86f4c', '#6e4630'];
export const HAIRS = ['#2a1d15', '#5a3a22', '#b08850', '#1a1a1a'];
export const LEAVES = ['#4d7d36', '#5a8a3c', '#668a33', '#457237', '#588044', '#6e9a44', '#4a6c34', '#7a8f36', '#557d38', '#609046', '#8a8a34', '#517642'];
export const FIRS = ['#2c4a2e', '#30503a', '#2a4430', '#355236', '#2e4b35', '#26402c', '#33553c', '#2b4630', '#30503a', '#2c4a2e', '#344e33', '#2a4432'];

export type Paint = 'palette' | 'hash' | 'rgb';

export interface StreetOpts {
  /** How part 0 is painted: the layer's palette by the word's index (0–15), one of `paints` hashed from the word, or the word as 0xRRGGBB. */
  paint: Paint;
  palette?: string[];
  paints?: string[];
  /** Parts 1–6. */
  parts?: string[];
  /** Parts 1–3 picked per instance from four each (people's trousers, skin and hair). */
  vary?: [string[], string[], string[]];
  /** People: a heading over 50 means walking (heading + 100): legs and arms swing. */
  walk?: boolean;
  /** Trees: foliage sways, and each is scaled by its hash between these. */
  tree?: [number, number];
  /** Cars: the paint shines; an odd word (stopped) lights the tail lamps. */
  shiny?: boolean;
  /** Signals: aInst is x, y, r, height; the bulb (6) is uBulb, glowing. */
  post?: boolean;
  /** Grass: tips (aLimb 1) sway; shrinks to nothing toward uCenter's radius (x, y, r), so the patch has no edge. */
  grass?: boolean;
  y?: number;
}

/** The one material all of these are drawn with (aInst: x, y, heading, word). */
export function streetMaterial(o: StreetOpts): THREE.ShaderMaterial {
  const parts = pad((o.parts ?? ['#333333', '#1a1a1c', '#f4efe0', '#b0201c', '#6c7075', '#ffffff']).map(C), 6);
  const vary = o.vary ? [...pad(o.vary[0].map(C), 4), ...pad(o.vary[1].map(C), 4), ...pad(o.vary[2].map(C), 4)] : pad([C('#000000')], 12);
  const defines: Record<string, string> = {};
  if (o.walk) defines.WALK = '';
  if (o.tree) defines.TREE = '';
  if (o.shiny) defines.SHINY = '';
  if (o.post) defines.POST = '';
  if (o.grass) defines.GRASS = '';
  if (o.vary) defines.VARY = '';
  defines.PAINT = o.paint === 'palette' ? '0' : o.paint === 'hash' ? '1' : '2';
  return new THREE.ShaderMaterial({
    defines,
    fog: true,
    // Opaque, but blended: the soft shadow under each is drawn in the same call as the thing itself.
    transparent: false,
    blending: THREE.CustomBlending,
    blendSrc: THREE.SrcAlphaFactor,
    blendDst: THREE.OneMinusSrcAlphaFactor,
    uniforms: {
      ...ENV,
      ...fogUniforms(),
      uPalette: { value: pad((o.palette ?? ['#ffffff']).map(C), 16) },
      uPaints: { value: pad((o.paints ?? ['#ffffff']).map(C), 12) },
      uParts: { value: parts },
      uVary: { value: vary },
      uY: { value: o.y ?? 0 },
      uRate: { value: 9 },
      uSkin: { value: new THREE.Vector4(0, 0, 0, 0) },
      uBulb: { value: C('#ffffff') },
      uTreeSize: { value: new THREE.Vector2(...(o.tree ?? [1, 1])) },
      uCenter: { value: new THREE.Vector3(0, 0, 1) },
    },
    side: o.grass ? THREE.DoubleSide : THREE.FrontSide,
    vertexShader: /* glsl */ `
      ${GLSL_COMMON}
      attribute vec4 aInst;
      attribute float aPart;
      attribute float aLimb;
      uniform vec3 uPalette[16];
      uniform vec3 uPaints[12];
      uniform vec3 uParts[6];
      uniform vec3 uVary[12];
      uniform vec4 uSkin;
      uniform float uY;
      uniform float uRate;
      uniform vec2 uTreeSize;
      uniform vec3 uCenter;
      varying vec3 vAlb;
      varying vec3 vN;
      varying vec3 vW;
      varying vec3 vLocal;
      varying float vPart;
      varying float vLit;
      varying vec3 vRaw;
      varying float vSun;
      #include <fog_pars_vertex>
      void main() {
        #ifdef POST
          float h = 0.0;
          float word = 0.0;
        #else
          float h = aInst.z;
          float word = aInst.w;
        #endif
        float walking = 0.0;
        #ifdef WALK
          if (h > 50.0) { walking = 1.0; h -= 100.0; }
        #endif
        float key = word;
        #ifdef SHINY
          key = floor(word * 0.5);
        #endif
        float seed = hash11(key * 0.6180339 + 0.137);
        vec3 p = position;
        vec3 n = normal;
        #ifdef TREE
          float sc = mix(uTreeSize.x, uTreeSize.y, hash11(seed * 91.7));
          p *= sc;
          if (aPart < 0.5) {
            // Lumps in the crown (each tree its own), and a sway in the wind.
            vec3 q = position * 5.0 + seed * 17.0;
            p += normal * (vnoise(q.xy + q.z) * 0.22 - 0.09) * sc;
            p.x += sin(uTime * 1.1 + aInst.x * 0.37 + aInst.y * 0.23) * 0.025 * p.y;
          }
        #endif
        #ifdef GRASS
          float edge = length(aInst.xy - uCenter.xy) / uCenter.z;
          p *= (0.7 + 0.6 * hash11(seed * 5.1)) * (1.0 - smoothstep(0.6, 1.0, edge));
          if (aLimb > 0.5) p.xz += vec2(sin(uTime * 1.7 + aInst.x * 1.3), cos(uTime * 1.3 + aInst.y * 1.1)) * 0.004;
        #endif
        #ifdef WALK
          if (abs(aLimb) > 0.5) {
            bool arm = abs(aLimb) > 1.5;
            float pivot = arm ? 0.35 : 0.215;
            float a = sin(uTime * uRate + seed * 6.2831) * sign(aLimb) * (arm ? 0.55 : 0.6) * walking;
            float c = cos(a), s = sin(a);
            vec2 q = vec2(p.x, p.y - pivot);
            p.xy = vec2(q.x * c - q.y * s, q.x * s + q.y * c + pivot);
            n.xy = vec2(n.x * c - n.y * s, n.x * s + n.y * c);
          }
          // A little bob in the step.
          p.y += abs(sin(uTime * uRate + seed * 6.2831)) * 0.012 * walking * step(0.5, aPart < 6.5 ? 1.0 : 0.0);
        #endif
        float c = cos(h), s = sin(h);
        vec3 w = vec3(p.x * c - p.z * s, p.y, p.x * s + p.z * c);
        vN = vec3(n.x * c - n.z * s, n.y, n.x * s + n.z * c);
        vLocal = position;
        vRaw = normal;
        vPart = aPart;
        int part = int(aPart + 0.5);
        vec3 paint;
        #if PAINT == 0
          paint = uPalette[int(mod(word, 16.0) + 0.5)];
        #elif PAINT == 1
          paint = uPaints[int(seed * 11.999)];
        #else
          float r = floor(word / 65536.0);
          float g = floor((word - r * 65536.0) / 256.0);
          float bl = word - r * 65536.0 - g * 256.0;
          paint = pow(vec3(r, g, bl) / 255.0, vec3(2.2));
        #endif
        vec3 alb = paint;
        if (part >= 1 && part <= 6) alb = uParts[part - 1];
        #ifdef VARY
          if (part >= 1 && part <= 3) alb = uVary[(part - 1) * 4 + int(hash11(seed * float(part) * 13.1) * 3.999)];
        #endif
        if (part == 2 && uSkin.w > 0.5) alb = uSkin.rgb;
        #ifdef TREE
          // Each tree's leaves a shade of its own; some lighter tips.
          if (part == 0) alb *= 0.85 + 0.3 * hash11(seed * 3.3);
        #endif
        vAlb = alb;
        // Cars: the tail lamps lit when stopped (an odd word).
        vLit = mod(word, 2.0);
        #if PAINT == 2
          vLit = 0.0;
        #endif
        vec3 world = vec3(aInst.x + w.x, uY + w.y, aInst.y + w.z);
        // In a building's shadow, or a cloud's: where it stands (a little up the thing, a little less).
        vSun = cloudSun(aInst.xy) * (1.0 - 0.8 * buildingShade(aInst.xy) * (1.0 - smoothstep(0.6, 2.5, w.y)));
        vW = world;
        vec4 mvPosition = viewMatrix * vec4(world, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }
    `,
    fragmentShader: /* glsl */ `
      ${GLSL_COMMON}
      uniform vec3 uBulb;
      varying vec3 vAlb;
      varying vec3 vN;
      varying vec3 vW;
      varying vec3 vLocal;
      varying float vPart;
      varying float vLit;
      varying vec3 vRaw;
      varying float vSun;
      #include <fog_pars_fragment>
      void main() {
        int part = int(vPart + 0.5);
        vec3 n = normalize(vN);
        vec3 v = normalize(cameraPosition - vW);
        float alpha = 1.0;
        gSun = vSun;
        vec3 col;
        #ifdef TREE
          // Close to the camera (it's in among the leaves): thinned away, a dither, not a wall of green.
          float near = length(cameraPosition - vW);
          if (near < 1.8 && (near < 1.2 || hash12(floor(gl_FragCoord.xy * 0.5)) > (near - 1.2) / 0.6)) discard;
        #endif
        if (part == 7) {
          // The shadow: darkest under the middle, gone at the quad's edge.
          float d = length(vRaw.xz);
          col = vec3(0.0);
          alpha = (1.0 - smoothstep(0.25, 1.0, d)) * 0.5;
        } else {
          float ao = 0.75 + 0.25 * smoothstep(0.0, 0.3, vLocal.y);
          col = lit(vAlb, n, ao);
          float fres = pow(1.0 - max(dot(n, v), 0.0), 3.0);
          #ifdef SHINY
            if (part == 0) col += skyIn(reflect(-v, n)) * (0.06 + 0.35 * fres) + uSunCol * glint(n, v, 60.0) * 0.5 * gSun;
            if (part == 1) col = mix(vAlb * 0.25, skyIn(reflect(-v, n)) * 0.9, 0.2 + 0.7 * fres) + uSunCol * glint(n, v, 120.0) * gSun;
          #else
            if (part == 1 && vAlb.b > vAlb.r * 1.5) col = mix(vAlb * 0.4, skyIn(reflect(-v, n)), 0.3 + 0.6 * fres);
          #endif
          if (part == 3) col = vAlb * 1.4;
          #ifdef SHINY
            if (part == 4) col = vAlb * (0.5 + vLit * 2.5);
          #endif
          #ifdef POST
            if (part == 6) col = uBulb * 2.6;
          #endif
          #ifdef GRASS
            col *= 0.7 + 0.45 * smoothstep(0.0, 0.03, vLocal.y);
          #endif
          #ifdef TREE
            if (part == 0) {
              float leaf = vnoise(vW.xz * 9.0 + vW.y * 7.0) * 0.6 + vnoise(vW.xz * 23.0 - vW.y * 19.0) * 0.4;
              col *= 0.7 + 0.65 * leaf;
              // Light through the leaves at the edge, against the sun.
              col += vAlb * uSunCol * 0.18 * pow(max(dot(-v, uSunDir), 0.0), 4.0);
            }
          #endif
        }
        gl_FragColor = vec4(col, alpha);
        ${GLSL_OUT}
      }
    `,
  });
}
