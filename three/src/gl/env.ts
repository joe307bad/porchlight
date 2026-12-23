// The daylight everything at street level is lit by (playing; the map keeps its own flat look): a sun low in the
// south-west sky, a blue sky above and the ground's bounce below, a haze toward the horizon that the sky fades into, and
// the few bits of GLSL every street material shares (light, hashes, value noise). One set of uniforms, shared by
// reference, so a change (the time, for anything that sways or walks) is one write a frame.

import * as THREE from 'three';

const lin = (hex: string) => new THREE.Color(hex);
/** A colour kept as its sRGB numbers: for what's mixed in after the conversion to the screen (fog, the sky). */
const display = (hex: string) => new THREE.Color(hex).convertLinearToSRGB();

/** Toward the sun (y up; the map's y is three's z). Its shadows fall 0.74 of a thing's height to +x, 0.56 to +z. */
export const SUN = new THREE.Vector3(-0.47, 0.64, -0.36).normalize();

/** The horizon's haze: the fog colour, and the sky's at the horizon, so the far town melts into it. */
export const HAZE = '#c3d3e0';

/** Where the buildings' shadows fall, a tile a texel (filled by street.ts): what moves darkens in it. */
const noShade = new THREE.DataTexture(new Uint8Array([0, 0, 0, 0]), 1, 1);
noShade.needsUpdate = true;
/** The ground's height and the sun on it (terrain.ts), R and G: flat and lit until the terrain's laid. */
const flat = new THREE.DataTexture(new Float32Array([0, 1, 0, 1]), 1, 1, THREE.RGBAFormat, THREE.FloatType);
flat.needsUpdate = true;

export const ENV = {
  uShade: { value: noShade as THREE.Texture },
  /** The shade texture's county rectangle: x0, y0, width, height (tiles). */
  uShadeBox: { value: new THREE.Vector4(0, 0, 1, 1) },
  /** The hills (terrain.ts): height (R, tiles) and how much sun reaches the ground (G), over uHeightBox. */
  uHeight: { value: flat as THREE.Texture },
  uHeightBox: { value: new THREE.Vector4(0, 0, 1, 1) },
  uSunDir: { value: SUN },
  uSunCol: { value: lin('#fff0d8').multiplyScalar(1.55) },
  uSkyCol: { value: lin('#9db8d6').multiplyScalar(0.62) },
  uBounceCol: { value: lin('#7d7566').multiplyScalar(0.4) },
  /** The sky as reflected in glass and paint (linear). */
  uZenith: { value: lin('#4d7fb8') },
  uHorizon: { value: lin(HAZE) },
  uTime: { value: 0 },
};

export const fogColor = (): THREE.Color => display(HAZE);

/** Exponential haze: about 70% clear at 100 tiles, gone by 330 (where nothing more is drawn). */
export const makeFog = (): THREE.FogExp2 => new THREE.FogExp2(fogColor(), 0.0056);

export const GLSL_COMMON = /* glsl */ `
  uniform vec3 uSunDir;
  uniform vec3 uSunCol;
  uniform vec3 uSkyCol;
  uniform vec3 uBounceCol;
  uniform vec3 uZenith;
  uniform vec3 uHorizon;
  uniform float uTime;
  uniform sampler2D uShade;
  uniform vec4 uShadeBox;
  uniform sampler2D uHeight;
  uniform vec4 uHeightBox;
  // How much sun reaches here: under a cloud's shadow less (set per pixel by each shader, or left full).
  float gSun = 1.0;
  float hash12(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
  }
  float hash11(float p) {
    p = fract(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return fract(p);
  }
  float vnoise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash12(i), hash12(i + vec2(1.0, 0.0)), u.x), mix(hash12(i + vec2(0.0, 1.0)), hash12(i + vec2(1.0, 1.0)), u.x), u.y);
  }
  // The clouds' shadows drifting over the ground (0.55 under one, 1 in the open).
  float cloudSun(vec2 p) {
    vec2 q = p * 0.011 + vec2(uTime * 0.018, uTime * 0.011);
    float c = vnoise(q) * 0.65 + vnoise(q * 2.3) * 0.35;
    return 1.0 - 0.45 * smoothstep(0.52, 0.72, c);
  }
  // In a building's shadow (baked: 0 in the open, 1 in it), at county point p.
  float buildingShade(vec2 p) {
    return texture2D(uShade, (p - uShadeBox.xy) / uShadeBox.zw).r;
  }
  // The ground's height at county point p (0 in the towns and along the roads, the hills between), and the sun on it
  // (a hill's own shadow).
  vec2 groundAt(vec2 p) {
    vec2 uv = (p - uHeightBox.xy) / uHeightBox.zw;
    if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) return vec2(0.0, 1.0);
    return texture2D(uHeight, uv).rg;
  }
  // Sun, sky and bounce on a surface of albedo a, facing n; 'ao' darkens the ambient (corners, the ground under things).
  vec3 lit(vec3 a, vec3 n, float ao) {
    float d = max(dot(n, uSunDir), 0.0) * gSun;
    vec3 amb = mix(uBounceCol, uSkyCol, n.y * 0.5 + 0.5);
    return a * (amb * ao + uSunCol * d);
  }
  vec3 skyIn(vec3 r) {
    return mix(uHorizon, uZenith, clamp(r.y * 1.8, 0.0, 1.0));
  }
  // A glint of the sun off something shiny.
  float glint(vec3 n, vec3 v, float power) {
    return pow(max(dot(reflect(-uSunDir, n), v), 0.0), power);
  }
`;

/** The end of every street fragment shader: tone, the screen's colour space, then the haze. */
export const GLSL_OUT = /* glsl */ `
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
  #include <fog_fragment>
`;

export const fogUniforms = () => THREE.UniformsUtils.clone(THREE.UniformsLib.fog);

/** A dome of sky round the camera: blue overhead into the haze at the horizon, the sun and its glow, a few clouds. */
export function makeSky(): THREE.Mesh {
  const geo = new THREE.SphereGeometry(300, 32, 16);
  const mat = new THREE.ShaderMaterial({
    uniforms: {
      uSun: { value: SUN },
      uTop: { value: display('#3f78c0') },
      uMid: { value: display('#86acd6') },
      uHaze: { value: display(HAZE) },
      uTime: ENV.uTime,
    },
    side: THREE.BackSide,
    depthWrite: false,
    depthTest: false,
    vertexShader: /* glsl */ `
      varying vec3 vDir;
      void main() {
        vDir = position;
        gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
      }
    `,
    // In the screen's colour space already (the uniforms are its sRGB numbers), as the fog is mixed.
    fragmentShader: /* glsl */ `
      uniform vec3 uSun;
      uniform vec3 uTop;
      uniform vec3 uMid;
      uniform vec3 uHaze;
      uniform float uTime;
      varying vec3 vDir;
      float h2(vec2 p) { vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
      float n2(vec2 p) {
        vec2 i = floor(p), f = fract(p);
        vec2 u = f * f * (3.0 - 2.0 * f);
        return mix(mix(h2(i), h2(i + vec2(1, 0)), u.x), mix(h2(i + vec2(0, 1)), h2(i + vec2(1, 1)), u.x), u.y);
      }
      void main() {
        vec3 d = normalize(vDir);
        float up = max(d.y, 0.0);
        vec3 c = mix(uHaze, uMid, smoothstep(0.0, 0.22, up));
        c = mix(c, uTop, smoothstep(0.2, 0.9, up));
        // Clouds: a few soft octaves on a plane overhead, thinning toward the horizon.
        if (d.y > 0.02) {
          vec2 q = d.xz / (d.y + 0.08) * 1.4 + vec2(uTime * 0.004, uTime * 0.002);
          float f = n2(q) * 0.5 + n2(q * 2.1) * 0.27 + n2(q * 4.3) * 0.14 + n2(q * 8.7) * 0.07;
          float cl = smoothstep(0.52, 0.8, f) * smoothstep(0.02, 0.25, d.y);
          float lit = 0.9 + 0.1 * dot(d, uSun);
          c = mix(c, vec3(0.97, 0.97, 0.98) * lit, cl * 0.85);
        }
        float s = max(dot(d, uSun), 0.0);
        c += vec3(1.0, 0.92, 0.75) * (pow(s, 900.0) * 3.0 + pow(s, 30.0) * 0.18 + pow(s, 4.0) * 0.06);
        // Below the horizon: the haze (the ground is drawn over it anyway).
        if (d.y < 0.0) c = uHaze;
        gl_FragColor = vec4(c, 1.0);
      }
    `,
  });
  const m = new THREE.Mesh(geo, mat);
  m.frustumCulled = false;
  m.renderOrder = -1000;
  return m;
}
