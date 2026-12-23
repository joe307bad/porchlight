// The few materials everything is drawn with. Each keeps a size on screen where the canvas map did so with
// `Math.max(tiles, n * px)`: the vertex shader is told how many tiles a pixel is (uTilesPerPx, set once a frame) and
// widens or grows things that would be thinner or smaller than their least pixels. So a street is its true width
// close in and never under a pixel far out, and a car is its true shape close in and a dot far out, with no geometry
// rebuilt as the camera moves.

import * as THREE from 'three';

/** Shared by every material: tiles per CSS pixel at the camera's scale. */
export const frameUniforms = {
  uTilesPerPx: { value: 1 },
};

/** Fog's uniforms, filled in by three when a scene has fog (playing, at street level); nothing without it (the map). */
const fogUniforms = () => THREE.UniformsUtils.clone(THREE.UniformsLib.fog);

/**
 * Ribbons: streets, highways, rails, congestion, rims. Each vertex is a centre point, a unit direction to push it
 * out along (zero for a joint's middle), the true half-width (tiles) and the least width (pixels).
 */
export function ribbonMaterial(opts: { opacity?: number } = {}): THREE.ShaderMaterial {
  const transparent = (opts.opacity ?? 1) < 1;
  return new THREE.ShaderMaterial({
    uniforms: { ...frameUniforms, ...fogUniforms(), uOpacity: { value: opts.opacity ?? 1 } },
    fog: true,
    vertexColors: true,
    transparent,
    depthWrite: !transparent,
    side: THREE.DoubleSide,
    vertexShader: /* glsl */ `
      attribute vec2 aCenter;
      attribute vec2 aDir;
      attribute float aHalf;
      attribute float aMinPx;
      attribute float aY;
      uniform float uTilesPerPx;
      varying vec3 vColor;
      #include <fog_pars_vertex>
      void main() {
        float hw = max(aHalf, 0.5 * aMinPx * uTilesPerPx);
        vec2 p = aCenter + aDir * hw;
        vColor = color;
        vec4 mvPosition = viewMatrix * vec4(p.x, aY, p.y, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }
    `,
    fragmentShader: /* glsl */ `
      uniform float uOpacity;
      varying vec3 vColor;
      #include <fog_pars_fragment>
      void main() {
        gl_FragColor = vec4(vColor, uOpacity);
        #include <colorspace_fragment>
        #include <fog_fragment>
      }
    `,
  });
}

/**
 * Instanced things on the ground: cars, people, trains, lamps, stop signs, discs. One instance attribute, aInst:
 * x, y (county tiles), heading (radians, the car convention: facing (cos h, sin h)), and a packed word: the palette
 * index (0–15) + 16 × dim (drawn faded: not near a player while Reach is on). The base geometry is in tiles, facing
 * +x; it's grown about its middle so its footprint is never under uMinPx pixels across, and lit by a fixed sun.
 */
export function instancedMaterial(palette: string[], opts: { minPx: number; size: number; lit?: boolean; y?: number; flat?: boolean }): THREE.ShaderMaterial {
  const colors = palette.map((c) => new THREE.Color(c));
  while (colors.length < 16) colors.push(new THREE.Color('#ffffff'));
  return new THREE.ShaderMaterial({
    fog: true,
    uniforms: {
      ...frameUniforms,
      ...fogUniforms(),
      uPalette: { value: colors },
      uMinPx: { value: opts.minPx },
      uSize: { value: opts.size },
      uScale: { value: 1 },
      uY: { value: opts.y ?? 0 },
      uDim: { value: new THREE.Color('#0b0f14') },
      uTrail: { value: 0 },
      uTrailColor: { value: new THREE.Vector4(1, 1, 1, 0.5) },
    },
    vertexShader: /* glsl */ `
      attribute vec4 aInst;
      uniform float uTilesPerPx;
      uniform float uMinPx;
      uniform float uSize;
      uniform float uScale;
      uniform float uY;
      uniform vec3 uPalette[16];
      uniform vec3 uDim;
      varying vec3 vColor;
      varying float vShade;
      #include <fog_pars_vertex>
      void main() {
        float grow = max(1.0, uMinPx * uTilesPerPx / uSize);
        float c = cos(aInst.z), s = sin(aInst.z);
        vec3 p = position * grow * uScale;
        // Turned on the ground: +x (the car's nose) to (cos h, sin h) on the map, the map's y being three's z.
        vec3 w = vec3(p.x * c - p.z * s, p.y, p.x * s + p.z * c);
        vec3 n = vec3(normal.x * c - normal.z * s, normal.y, normal.x * s + normal.z * c);
        float word = aInst.w;
        float dim = floor(word / 16.0);
        int idx = int(word - dim * 16.0 + 0.5);
        vec3 col = uPalette[idx];
        vColor = mix(col, uDim, dim * 0.55);
        ${opts.lit === false ? 'vShade = 1.0;' : 'vShade = 0.62 + 0.38 * max(dot(n, normalize(vec3(-0.4, 1.0, -0.3))), 0.0);'}
        vec4 mvPosition = viewMatrix * vec4(aInst.x + w.x, uY + w.y, aInst.y + w.z, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }
    `,
    fragmentShader: /* glsl */ `
      uniform float uTrail;
      uniform vec4 uTrailColor;
      varying vec3 vColor;
      varying float vShade;
      #include <fog_pars_fragment>
      void main() {
        if (uTrail > 0.5) gl_FragColor = uTrailColor;
        else gl_FragColor = vec4(vColor * vShade, 1.0);
        #include <colorspace_fragment>
        #include <fog_fragment>
      }
    `,
  });
}

/** A flat, unlit, see-through fill (vertex colours), for ground decals like the people-indoors discs. */
export function decalMaterial(opacity: number): THREE.MeshBasicMaterial {
  return new THREE.MeshBasicMaterial({ vertexColors: true, transparent: opacity < 1, opacity, depthWrite: false });
}

/**
 * Flat discs (or any flat shape) on the ground, one colour a layer: aInst is x, y, radius (tiles) and the height to
 * draw it at. Grown to at least uMinPx pixels across. For lamps, stop signs, stations and people indoors.
 */
export function discMaterial(color: string, minPx: number, opacity = 1): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    fog: true,
    uniforms: { ...frameUniforms, ...fogUniforms(), uColor: { value: new THREE.Color(color) }, uMinPx: { value: minPx }, uOpacity: { value: opacity } },
    transparent: opacity < 1,
    depthWrite: opacity >= 1,
    side: THREE.DoubleSide,
    vertexShader: /* glsl */ `
      attribute vec4 aInst;
      uniform float uTilesPerPx;
      uniform float uMinPx;
      #include <fog_pars_vertex>
      void main() {
        float r = max(aInst.z, 0.5 * uMinPx * uTilesPerPx);
        vec4 mvPosition = viewMatrix * vec4(aInst.x + position.x * r, aInst.w, aInst.y + position.z * r, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        #include <fog_vertex>
      }
    `,
    fragmentShader: /* glsl */ `
      uniform vec3 uColor;
      uniform float uOpacity;
      #include <fog_pars_fragment>
      void main() {
        gl_FragColor = vec4(uColor, uOpacity);
        #include <colorspace_fragment>
        #include <fog_fragment>
      }
    `,
  });
}

/** A unit shape lying on the ground (XZ), for discMaterial: a circle, a square or an octagon. */
export function flatShape(kind: 'circle' | 'square' | 'octagon'): THREE.BufferGeometry {
  const segs = kind === 'circle' ? 16 : kind === 'octagon' ? 8 : 4;
  const turn = kind === 'square' ? Math.PI / 4 : kind === 'octagon' ? Math.PI / 8 : 0;
  const r = kind === 'square' ? Math.SQRT2 : 1;
  const pos = [0, 0, 0];
  for (let k = 0; k < segs; k++) {
    const a = turn + (k / segs) * Math.PI * 2;
    pos.push(Math.cos(a) * r, 0, Math.sin(a) * r);
  }
  const idx: number[] = [];
  for (let k = 0; k < segs; k++) idx.push(0, 1 + ((k + 1) % segs), 1 + k);
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setIndex(idx);
  return g;
}
