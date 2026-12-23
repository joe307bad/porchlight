// The game's own people at street level: RG Poly's Cartoon City characters (CC0), baked by tools/bake_people.py into
// public/people/ (each mesh lighter and coloured from the atlas, its four strongest bones a vertex; the clips the game
// plays sampled as bone matrices 60 times a second, once for all, as they share one skeleton).
//
// Skinned on the GPU and instanced: one draw a character that's in view, however many of them there are. Each
// instance blends two clips (idle into walk, walk into run, the ground into the air), so a vertex reads 2 × 4 bones of
// 3 texels from one small float texture. Gait holds how someone moves, the ideas of the game's Avatar: idle, walk and
// run blended by pace (as its blend tree does), stepped quicker the faster they go (but less than in proportion, so
// short legs don't whirr), leaning into a run, banking into turns, stretching on take-off and squashing on landing.

import * as THREE from 'three';
import { ENV, GLSL_COMMON, GLSL_OUT, fogUniforms } from './env.ts';

/** How tall a person stands (tiles): the game's PERSON_HEIGHT, measured to where the head starts over its share. */
export const PERSON_HEIGHT = 0.36;
const HEAD_SHARE = 0.71;

interface Clip {
  name: string;
  start: number;
  frames: number;
  fps: number;
}
interface MeshInfo {
  id: string;
  vertices: number;
  indices: number;
  position: number;
  normal: number;
  color: number;
  bones: number;
  weights: number;
  index: number;
}
interface Baked {
  headY: number;
  bones: number;
  anim: number;
  animRows: number;
  clips: Clip[];
  meshes: MeshInfo[];
}

export const CLIP = { idle: 0, walk: 1, run: 2, jump: 3, fall: 4, land: 5, wrist: 6, look: 7 } as const;

/** One character's instances: x, y, heading, lift; two clips (index + phase) and their mix; lean, bank, stretch. */
class Crowd {
  readonly mesh: THREE.Mesh;
  private readonly geo: THREE.InstancedBufferGeometry;
  private inst: Float32Array;
  private anim: Float32Array;
  private pose: Float32Array;
  private attrs: THREE.InstancedBufferAttribute[] = [];
  count = 0;

  constructor(base: THREE.BufferGeometry, material: THREE.Material) {
    const geo = new THREE.InstancedBufferGeometry();
    geo.index = base.index;
    for (const [name, a] of Object.entries(base.attributes)) geo.setAttribute(name, a);
    this.geo = geo;
    this.inst = this.anim = this.pose = new Float32Array(0);
    this.grow(16);
    this.mesh = new THREE.Mesh(geo, material);
    this.mesh.frustumCulled = false;
    this.mesh.visible = false;
  }

  private grow(cap: number): void {
    const next = [new Float32Array(cap * 4), new Float32Array(cap * 4), new Float32Array(cap * 4)];
    next[0].set(this.inst);
    next[1].set(this.anim);
    next[2].set(this.pose);
    [this.inst, this.anim, this.pose] = next;
    this.attrs = ['aInst', 'aAnim', 'aPose'].map((name, i) => {
      const a = new THREE.InstancedBufferAttribute(next[i], 4).setUsage(THREE.DynamicDrawUsage);
      this.geo.setAttribute(name, a);
      return a;
    });
  }

  push(x: number, y: number, heading: number, lift: number, g: GaitOut): void {
    if ((this.count + 1) * 4 > this.inst.length) this.grow(this.inst.length / 2);
    const o = this.count * 4;
    const i = this.inst, a = this.anim, p = this.pose;
    i[o] = x;
    i[o + 1] = y;
    i[o + 2] = heading;
    i[o + 3] = lift;
    a[o] = g.a;
    a[o + 1] = g.b;
    a[o + 2] = g.mix;
    a[o + 3] = 0;
    p[o] = g.lean;
    p[o + 1] = g.bank;
    p[o + 2] = g.stretch;
    p[o + 3] = 0;
    this.count++;
  }

  end(): void {
    this.geo.instanceCount = this.count;
    for (const a of this.attrs) {
      a.clearUpdateRanges();
      if (this.count > 0) {
        a.addUpdateRange(0, this.count * 4);
        a.needsUpdate = true;
      }
    }
    this.mesh.visible = this.count > 0;
  }

  dispose(): void {
    this.geo.dispose();
  }
}

/** What a gait draws: clip a and clip b (each its index plus its phase, 0–1), how much b, and the body's lean. */
export interface GaitOut {
  a: number;
  b: number;
  mix: number;
  lean: number;
  bank: number;
  stretch: number;
}

const NATURAL_WALK = 0.53;
const NATURAL_RUN = 1.1;
const WALK_FROM = 0.4;
const WALK_TOP = 1.7;
const RUN_FROM = 2.5;
const CADENCE = 0.55;
const RUN_LEAN = 0.12;
const BANK = 0.05;
const MAX_TILT = 0.3;
/** Where the clips meet the body's own flight: the take-off's spring, the landing's touch-down (shares of each). */
const JUMP_FROM = 0.55;
const IDLE_RATE = 0.75;
const LAND_FROM = 0.28;

const smooth = (a: number, b: number, x: number) => {
  const t = Math.max(0, Math.min(1, (x - a) / (b - a)));
  return t * t * (3 - 2 * t);
};
const ease = (v: number, to: number, rate: number, dt: number) => v + (to - v) * (1 - Math.exp(-rate * dt));

/** How one person moves, frame to frame. */
export class Gait {
  /** Where in their stride (0–1), shared by idle, walk and run so they blend in step. */
  phase = Math.random();
  private pace = 0;
  private move = 0;
  private air = 0;
  private sinceTakeoff = Infinity;
  private sinceLanding = Infinity;
  private wasAir = false;
  private impact = 0;
  private lastRise = 0;
  private lean = 0;
  private bank = 0;
  private airPhase = 0;
  /** Stood still this long (s), and when (after how long still) the next fidget comes; the one going, if any. */
  private still = 0;
  private fidgetAt = 5 + Math.random() * 9;
  private fidget = -1;
  private fidgetT = 0;
  readonly out: GaitOut = { a: 0, b: 0, mix: 0, lean: 0, bank: 0, stretch: 1 };

  /**
   * A step of `dt` seconds at `pace` tiles a second, `turn` radians a second, `inAir` off the ground (rising: `rise`
   * up, tiles a second). `durations` are the clips' lengths in seconds.
   */
  update(dt: number, pace: number, turn: number, inAir: boolean, rise: number, durations: number[]): GaitOut {
    dt = Math.min(dt, 0.1);
    this.pace = ease(this.pace, pace, 12, dt);
    const v = this.pace;
    const moving = pace > 0.05;
    this.move = ease(this.move, moving ? 1 : 0, moving ? 10 : 7, dt);
    if (inAir && !this.wasAir) {
      this.sinceTakeoff = 0;
      this.airPhase = 0;
    }
    if (!inAir && this.wasAir) {
      this.sinceLanding = 0;
      this.impact = Math.min(1, -this.lastRise / 2.2);
    }
    this.lastRise = rise;
    this.wasAir = inAir;
    this.sinceTakeoff += dt;
    this.sinceLanding += dt;
    this.air = ease(this.air, inAir ? 1 : 0, inAir ? 20 : 12, dt);

    // The ground: idle into walk up to WALK_FROM, walk to WALK_TOP, then into a run by RUN_FROM.
    const s = moving ? Math.max(0.4, v) : v * this.move;
    let a: number = CLIP.idle, b: number = CLIP.walk, mix = smooth(0, WALK_FROM, s);
    if (s >= WALK_TOP) {
      a = CLIP.walk;
      b = CLIP.run;
      mix = smooth(WALK_TOP, RUN_FROM, s);
    } else if (s >= WALK_FROM) {
      a = CLIP.walk;
      mix = 0;
    }
    const run = smooth(WALK_TOP, RUN_FROM, v);
    const walkRate = Math.pow(Math.max(0.05, v) / NATURAL_WALK, CADENCE);
    const runRate = Math.pow(Math.max(0.05, v) / NATURAL_RUN, CADENCE);
    // Stood: breathing a little slower than the clip's own (it's a quick loop).
    const cadence = moving ? Math.min(3, walkRate + (runRate - walkRate) * run) : IDLE_RATE;
    const dur = durations[a] + (durations[b] - durations[a]) * mix;
    this.phase = (this.phase + (dt * cadence) / dur) % 1;
    const o = this.out;
    o.a = a + this.phase * 0.999;
    o.b = b + this.phase * 0.999;
    o.mix = mix;
    // Stood about a while: now and then a glance at the wrist or a look round, once through, eased in and out.
    if (moving || inAir) {
      this.still = 0;
      this.fidget = -1;
      if (this.fidgetAt < 3) this.fidgetAt = 3 + Math.random() * 6;
    } else this.still += dt;
    if (this.fidget < 0 && this.still > this.fidgetAt) {
      this.fidget = Math.random() < 0.5 ? CLIP.wrist : CLIP.look;
      this.fidgetT = 0;
    }
    if (this.fidget >= 0) {
      this.fidgetT += dt / durations[this.fidget];
      if (this.fidgetT >= 1) {
        this.fidget = -1;
        this.fidgetAt = this.still + 6 + Math.random() * 10;
      } else {
        o.a = CLIP.idle + this.phase * 0.999;
        o.b = this.fidget + this.fidgetT * 0.999;
        o.mix = smooth(0, 0.12, this.fidgetT) * (1 - smooth(0.85, 1, this.fidgetT)) * (1 - this.move);
      }
    }
    // Off the ground: the take-off, then hanging in the air; the landing as they touch down (over what they were doing).
    if (this.air > 0.01 || this.sinceLanding < 0.35) {
      // The take-off clip from its spring (its first half crouches, and they've already left the ground), then the
      // clip of hanging in the air, tucked.
      const spring = JUMP_FROM + this.sinceTakeoff / durations[CLIP.jump];
      const air = spring < 1 && rise > -0.3 ? CLIP.jump : CLIP.fall;
      this.airPhase = (this.airPhase + dt / durations[air]) % 1;
      const t = air === CLIP.jump ? Math.min(0.999, spring) : this.airPhase;
      const dominant = mix > 0.5 ? o.b : o.a;
      if (this.air > 0.01) {
        o.a = dominant;
        o.b = air + t * 0.999;
        o.mix = this.air;
      } else if (!moving) {
        // Landing on the spot: the landing clip, eased back to the ground's.
        o.a = dominant;
        o.b = CLIP.land + Math.min(0.999, LAND_FROM + this.sinceLanding / durations[CLIP.land]) * 0.999;
        o.mix = 1 - smooth(0.15, 0.35, this.sinceLanding);
      }
    }
    // The body: leaning into a run, banking into a turn (not in the air), stretched leaving the ground and squashed
    // landing.
    const runLean = this.move * smooth(0.3, RUN_FROM, v);
    const lean = Math.max(-MAX_TILT, Math.min(MAX_TILT, runLean * RUN_LEAN));
    const bank = Math.max(-MAX_TILT, Math.min(MAX_TILT, -turn * BANK * runLean * (1 - this.air)));
    this.lean = ease(this.lean, lean, 10, dt);
    this.bank = ease(this.bank, bank, 10, dt);
    o.lean = this.lean;
    o.bank = this.bank;
    const stretch = 0.12 * Math.max(0, 1 - this.sinceTakeoff / 0.18);
    const squash = 0.2 * this.impact * Math.sin(Math.PI * Math.min(1, this.sinceLanding / 0.2));
    o.stretch = 1 + stretch - squash;
    return o;
  }
}

/** The people, loaded: a crowd for each character, drawn with one material. */
export class People {
  readonly group = new THREE.Group();
  readonly ids: string[];
  readonly durations: number[];
  readonly material: THREE.ShaderMaterial;
  private readonly crowds: Crowd[];
  private readonly bones: THREE.DataTexture;

  constructor(meta: Baked, bin: ArrayBuffer) {
    const rows = meta.animRows, width = meta.bones * 3;
    this.bones = new THREE.DataTexture(new Uint16Array(bin, meta.anim, rows * width * 4), width, rows, THREE.RGBAFormat, THREE.HalfFloatType);
    this.bones.needsUpdate = true;
    this.durations = meta.clips.map((c) => c.frames / c.fps);
    const scale = PERSON_HEIGHT / (meta.headY / HEAD_SHARE);
    const clips = meta.clips.map((c) => new THREE.Vector2(c.start, c.frames));
    while (clips.length < 8) clips.push(new THREE.Vector2(0, 1));
    this.material = peopleMaterial(this.bones, clips, scale);
    this.ids = meta.meshes.map((m) => m.id);
    this.crowds = meta.meshes.map((m) => {
      const n = m.vertices;
      const geo = new THREE.BufferGeometry();
      // Four more corners: the soft shadow on the ground under them, drawn in the same call.
      const pos = new Float32Array((n + 4) * 3);
      pos.set(new Float32Array(bin, m.position, n * 3));
      const R = 0.17 / scale;
      pos.set([-R, 0, -R, R, 0, -R, R, 0, R, -R, 0, R], n * 3);
      const nrm = new Int8Array((n + 4) * 3);
      nrm.set(new Int8Array(bin, m.normal, n * 3));
      nrm.set([-127, 0, -127, 127, 0, -127, 127, 0, 127, -127, 0, 127], n * 3);
      const col = new Uint8Array((n + 4) * 4);
      const rgb = new Uint8Array(bin, m.color, n * 3);
      for (let i = 0; i < n; i++) {
        col[i * 4] = rgb[i * 3];
        col[i * 4 + 1] = rgb[i * 3 + 1];
        col[i * 4 + 2] = rgb[i * 3 + 2];
        col[i * 4 + 3] = 255;
      }
      // (Alpha 0: the shadow's corners.)
      const bi = new Uint8Array((n + 4) * 4);
      bi.set(new Uint8Array(bin, m.bones, n * 4));
      const bw = new Uint8Array((n + 4) * 4);
      bw.set(new Uint8Array(bin, m.weights, n * 4));
      const idx = new Uint16Array(m.indices + 6);
      idx.set(new Uint16Array(bin, m.index, m.indices));
      idx.set([n, n + 2, n + 1, n, n + 3, n + 2], m.indices);
      geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
      geo.setAttribute('normal', new THREE.BufferAttribute(nrm, 3, true));
      geo.setAttribute('aColor', new THREE.BufferAttribute(col, 4, true));
      geo.setAttribute('aBones', new THREE.BufferAttribute(bi, 4));
      geo.setAttribute('aWeights', new THREE.BufferAttribute(bw, 4, true));
      geo.setIndex(new THREE.BufferAttribute(idx, 1));
      const crowd = new Crowd(geo, this.material);
      this.group.add(crowd.mesh);
      return crowd;
    });
  }

  /** Which character a look is (one of the game's), else -1. */
  indexOf(look: string | null | undefined): number {
    return look ? this.ids.indexOf(look) : -1;
  }

  get count(): number {
    return this.crowds.length;
  }

  begin(): void {
    for (const c of this.crowds) c.count = 0;
  }

  push(character: number, x: number, y: number, heading: number, lift: number, g: GaitOut): void {
    this.crowds[character % this.crowds.length].push(x, y, heading, lift, g);
  }

  end(): void {
    for (const c of this.crowds) c.end();
  }

  /** How many drawn this frame. */
  get drawn(): number {
    let n = 0;
    for (const c of this.crowds) n += c.count;
    return n;
  }

  dispose(): void {
    for (const c of this.crowds) c.dispose();
    this.material.dispose();
    this.bones.dispose();
  }
}

/** The baked people, fetched once (null if they can't be). */
let loading: Promise<People | null> | null = null;
export function loadPeople(): Promise<People | null> {
  if (!loading) {
    const base = `${import.meta.env.BASE_URL}people/`;
    loading = Promise.all([fetch(`${base}people.json`).then((r) => r.json() as Promise<Baked>), fetch(`${base}people.bin`).then((r) => r.arrayBuffer())])
      .then(([meta, bin]) => new People(meta, bin))
      .catch((e) => {
        console.warn('people: not loaded', e);
        return null;
      });
  }
  return loading;
}

function peopleMaterial(bones: THREE.DataTexture, clips: THREE.Vector2[], scale: number): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    fog: true,
    transparent: false,
    blending: THREE.CustomBlending,
    blendSrc: THREE.SrcAlphaFactor,
    blendDst: THREE.OneMinusSrcAlphaFactor,
    uniforms: {
      ...ENV,
      ...fogUniforms(),
      uBones: { value: bones },
      uClips: { value: clips },
      uScale: { value: scale },
    },
    vertexShader: /* glsl */ `
      ${GLSL_COMMON}
      attribute vec4 aInst;
      attribute vec4 aAnim;
      attribute vec4 aPose;
      attribute vec4 aColor;
      attribute vec4 aBones;
      attribute vec4 aWeights;
      uniform highp sampler2D uBones;
      uniform vec2 uClips[8];
      uniform float uScale;
      varying vec3 vAlb;
      varying vec3 vN;
      varying vec3 vW;
      varying float vShadow;
      varying vec2 vQuad;
      varying float vSun;
      varying float vUp;
      #include <fog_pars_vertex>

      // A clip and its phase (index + phase) to its row of bone matrices.
      int rowOf(float packed) {
        int c = int(packed);
        vec2 cl = uClips[c];
        return int(cl.x) + int(min(fract(packed) * cl.y, cl.y - 1.0));
      }
      void skin(int row, inout vec3 p, inout vec3 n, float k) {
        vec4 v = vec4(position, 1.0);
        vec4 nn = vec4(normal, 0.0);
        vec3 sp = vec3(0.0), sn = vec3(0.0);
        for (int i = 0; i < 4; i++) {
          float w = aWeights[i];
          if (w <= 0.0) continue;
          int b = int(aBones[i] + 0.5) * 3;
          vec4 r0 = texelFetch(uBones, ivec2(b, row), 0);
          vec4 r1 = texelFetch(uBones, ivec2(b + 1, row), 0);
          vec4 r2 = texelFetch(uBones, ivec2(b + 2, row), 0);
          sp += w * vec3(dot(r0, v), dot(r1, v), dot(r2, v));
          sn += w * vec3(dot(r0, nn), dot(r1, nn), dot(r2, nn));
        }
        p += sp * k;
        n += sn * k;
      }

      void main() {
        vShadow = 1.0 - aColor.a;
        vQuad = position.xz;
        vec3 p = vec3(0.0), n = vec3(0.0);
        if (vShadow > 0.5) {
          p = position;
          n = vec3(0.0, 1.0, 0.0);
        } else {
          float mixB = aAnim.z;
          if (mixB < 0.999) skin(rowOf(aAnim.x), p, n, 1.0 - mixB);
          if (mixB > 0.001) skin(rowOf(aAnim.y), p, n, mixB);
          // The body: stretched or squashed about the feet, leaning forward (to +x) and banking (to z).
          float sy = aPose.z;
          p.y *= sy;
          p.xz /= sqrt(sy);
          float lc = cos(aPose.x), ls = sin(aPose.x);
          p.xy = vec2(p.x * lc + p.y * ls, -p.x * ls + p.y * lc);
          n.xy = vec2(n.x * lc + n.y * ls, -n.x * ls + n.y * lc);
          float bc = cos(aPose.y), bs = sin(aPose.y);
          p.zy = vec2(p.z * bc + p.y * bs, -p.z * bs + p.y * bc);
          n.zy = vec2(n.z * bc + n.y * bs, -n.z * bs + n.y * bc);
        }
        vUp = p.y;
        p *= uScale;
        float c = cos(aInst.z), s = sin(aInst.z);
        vec3 w = vec3(p.x * c - p.z * s, p.y, p.x * s + p.z * c);
        vN = vec3(n.x * c - n.z * s, n.y, n.x * s + n.z * c);
        vAlb = pow(aColor.rgb, vec3(2.2));
        vec3 world = vec3(aInst.x + w.x, (vShadow > 0.5 ? 0.004 : aInst.w) + w.y, aInst.y + w.z);
        vSun = cloudSun(aInst.xy) * (1.0 - 0.8 * buildingShade(aInst.xy) * (1.0 - smoothstep(0.6, 2.5, w.y)));
        vW = world;
        vec4 mvPosition = viewMatrix * vec4(world, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }
    `,
    fragmentShader: /* glsl */ `
      ${GLSL_COMMON}
      varying vec3 vAlb;
      varying vec3 vN;
      varying vec3 vW;
      varying float vShadow;
      varying vec2 vQuad;
      varying float vSun;
      varying float vUp;
      #include <fog_pars_fragment>
      void main() {
        float alpha = 1.0;
        vec3 col;
        gSun = vSun;
        if (vShadow > 0.5) {
          float d = length(vQuad) * ${(1 / 0.17).toFixed(4)} * ${scale.toFixed(5)};
          col = vec3(0.0);
          alpha = (1.0 - smoothstep(0.2, 1.0, d)) * 0.5;
        } else {
          vec3 n = normalize(vN);
          vec3 v = normalize(cameraPosition - vW);
          // A little darker toward the feet (the ground's bounce is less there), and a rim of sky light.
          float ao = 0.78 + 0.22 * smoothstep(0.0, 0.9, vUp);
          col = lit(vAlb, n, ao);
          float fres = pow(1.0 - max(dot(n, v), 0.0), 3.0);
          col += skyIn(n) * vAlb * fres * 0.25;
        }
        gl_FragColor = vec4(col, alpha);
        ${GLSL_OUT}
      }
    `,
  });
}
