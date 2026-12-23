// The county, drawn with Three.js and held to 60 frames a second.
//
// What's drawn where:
//  - The still scene (still.ts): ground, streets, buildings, parks, rail... built once, a mesh a layer.
//  - The moving scene: every car, townsperson and train as one instanced draw each (layers.ts, materials.ts), their
//    buffers written in place every frame from the World's smoothed typed arrays; lamps, stop signs and people
//    indoors the same way; the players as little pillars of their own colour.
//  - Two 2D canvases over the top, for what's text or a few screen-sized marks: one redrawn only when the camera or
//    what's shown changes (town and street names, park words, congestion numbers), one each frame but only while
//    there's something on it (players' names and rings, the focus and its way ahead, trains' names).
//
// The frame's budget is kept three ways: nothing per car allocates or calls into three (the instance buffers are
// plain Float32Arrays, filled by index); only what's in view is written; and a governor watches the frame time and
// lowers the drawing resolution (devicePixelRatio) when the GPU can't keep up, raising it again when it can.
//
// The camera is orthographic, so close in or far out a tile is `scale` pixels across, as on Manage's canvas: it
// looks straight down (the map) until tilted (shift-drag, or the 3D button), then the buildings stand up.

import * as THREE from 'three';
import type { CountyMap, RailMap } from '../api.ts';
import { PARK, buildingIndexAt, describe, parkArea, parkAt } from '../geo.ts';
import { congestionWidth, indoorRadius, lampColor, type CongestedStreet, type EntityFocus, type Signals, type TownLife } from '../life.ts';
import { REACH, STOPPED, doing, type Layer, type PlayerView, type RoomView, type World } from '../world.ts';
import { InstancedLayer, RibbonBuilder } from './layers.ts';
import { discMaterial, flatShape, frameUniforms, instancedMaterial, ribbonMaterial } from './materials.ts';
import { COLORS, H, buildStill, type Still } from './still.ts';
import { ENV, makeFog } from './env.ts';
import { CAR_PAINTS, HAIRS, SHIRTS, SKINS, TROUSERS, carModel, carriageModel, personModel, signalModel, stopModel, streetMaterial } from './models.ts';
import { Gait, PERSON_HEIGHT, loadPeople, type People } from './people.ts';
import { buildStreet, type Street } from './street.ts';
import { WayMarks } from './way.ts';
import type { Game } from '../play/game.ts';
import { lookOf } from '../play/account.ts';
import { CARS, CAR_LENGTH, CAR_WIDTH, FLOOR, Trains } from '../play/train.ts';

export interface Layers {
  roads: boolean;
  zoning: boolean;
  cars: boolean;
  people: boolean;
  players: boolean;
  names: boolean;
  reach: boolean;
  trails: boolean;
  signals: boolean;
  stops: boolean;
}

export const DEFAULT_LAYERS: Layers = { roads: true, zoning: true, cars: true, people: true, players: true, names: true, reach: true, trails: false, signals: true, stops: true };

export const LAMPS = {
  green: '#3ddc84',
  amber: '#ffb020',
  red: '#ff4d4d',
} as const;
export const STOP_SIGN = '#e5484d';
export const ALL_WAY = '#ff8fa3';
export const SPEEDS = [
  { under: STOPPED, color: '#ff4d4f', label: 'Stopped' },
  { under: 1.5, color: '#ffb02e', label: 'Crawling' },
  { under: 4, color: '#3ddc84', label: 'Moving' },
  { under: Infinity, color: '#38bdf8', label: 'Fast' },
];
export const PERSON = '#e9e4ff';
export const FOCUS = '#ffcf4a';
export const CONGESTED = '#ff4d4d';
export const INDOORS = '#f4f1e8';
/** From this close in (pixels a tile), lamps and stop signs are drawn (and asked for). */
export const SIGNALS_FROM = 2;
const STREET_NAMES = 6;
const PARK_WORD = 64;
/** The trains' paint (a colour a train: the County Loop's two, then your own line's), and their parts (models.ts carriageModel). */
const TRAIN_PAINTS = ['#b84a36', '#3654b0', '#3a8556', '#c0923a'];
const TRAIN_PARTS = ['#7d93a8', '#202022', '#8a6a4a', '#5d5f63', '#6f7378', '#fff'];
/** A rider's feet aboard: the carriage's floor, on the sleepers. */
const ABOARD_LIFT = FLOOR + 0.016;
/** The sky at street level, and the haze the county fades into. */
const PINNED_QUALITY = typeof location !== 'undefined' && new URLSearchParams(location.search).has('quality');
const MIN_SCALE = 0.15;
const MAX_SCALE = 40;
const MAX_PITCH = 1.1;
export const KMH = 14.4;

export interface Hover {
  key?: string;
  x: number;
  y: number;
  text: string;
}

interface Cam {
  cx: number;
  cy: number;
  scale: number;
  pitch: number;
  yaw: number;
}

/** The resolutions the governor steps between (a fraction of the screen's own pixels, capped at 2). */
const DPR_STEPS = [0.6, 0.75, 0.9, 1, 1.25, 1.5, 1.75, 2];

export interface PerfStats {
  fps: number;
  /** Main-thread milliseconds a frame (stepping, filling buffers, drawing calls), averaged. */
  cpuMs: number;
  /** Time between frames, averaged (ms). */
  frameMs: number;
  /** Frames over 20 ms in the last second. */
  slow: number;
  dpr: number;
  drawCalls: number;
  instances: number;
  /** Triangles drawn last frame. */
  triangles?: number;
  /** Playing: how much of the street is drawn (2 all, down to 0: nearer, in a thicker haze), when the GPU is slow even at the fewest pixels. */
  quality?: number;
}

export class MapView {
  // --- What the App hears ---
  onSelect: (sid: string | null) => void = () => {};
  onFollowEnd: () => void = () => {};
  onFollowMoved: (sid: string) => void = () => {};
  onFocusFollowEnd: () => void = () => {};
  onBuilding: (b: { key: string; i: number } | null) => void = () => {};
  onHover: (h: Hover | null) => void = () => {};
  onHoverEntity: (
    e: {
      key: string;
      kind: 'car' | 'person';
      slot: number;
      x: number;
      y: number;
    } | null,
  ) => void = () => {};
  onEntity: (e: { key: string; kind: 'car' | 'person'; slot: number }) => void = () => {};
  onContext: (c: { clientX: number; clientY: number; x: number; y: number }) => void = () => {};
  /** The camera tilted or turned (for the 3D button's state). */
  onCamera: () => void = () => {};

  layers: Layers = { ...DEFAULT_LAYERS };
  /** ENTITY_KINDS ids not drawn ('car:v', ...). */
  hidden = new Set<string>();
  readonly perf: PerfStats = {
    fps: 0,
    cpuMs: 0,
    frameMs: 0,
    slow: 0,
    dpr: 1,
    drawCalls: 0,
    instances: 0,
  };

  private readonly renderer: THREE.WebGLRenderer;
  private readonly camera = new THREE.OrthographicCamera(-1, 1, 1, -1, 1, 8000);
  private readonly stillScene = new THREE.Scene();
  private readonly dynScene = new THREE.Scene();
  private still: Still;
  private map: CountyMap;
  private readonly canvas: HTMLCanvasElement;
  private readonly labels: HTMLCanvasElement;
  private readonly marks: HTMLCanvasElement;
  private readonly labelCtx: CanvasRenderingContext2D;
  private readonly markCtx: CanvasRenderingContext2D;
  private marksDirty = false;
  private labelKey = '';
  private labelWidths = new Float32Array(0);

  private cam: Cam = { cx: 0, cy: 0, scale: 1, pitch: 0, yaw: 0 };
  private camKey = '';
  private width = 0;
  private height = 0;
  private textDpr = 1;
  private dprStep = 3;
  private maxDprStep = 3;
  private view = { x0: 0, y0: 0, x1: 0, y1: 0 };
  /** View-projection, for putting county points on screen (CSS pixels) without three's objects. */
  private readonly vp = new Float32Array(16);
  private readonly raycaster = new THREE.Raycaster();
  private readonly ground = new THREE.Plane(new THREE.Vector3(0, 1, 0), 0);
  private readonly tmpV = new THREE.Vector3();
  private readonly tmpN = new THREE.Vector2();

  private readonly cars: InstancedLayer;
  private readonly people: InstancedLayer;
  private readonly trains: InstancedLayer;
  private readonly trainsOpen: InstancedLayer;
  /** Each line's trains, laid out as the game lays them (play/train.ts). */
  private readonly lines = new Map<RailMap, Trains>();
  private readonly carMat: THREE.ShaderMaterial;
  private readonly personMat: THREE.ShaderMaterial;
  private readonly housings: InstancedLayer;
  private readonly lamps: InstancedLayer[];
  private readonly stopSigns: InstancedLayer[];
  private readonly indoors: InstancedLayer;
  private readonly playerPillars: THREE.InstancedMesh;
  private readonly playerBoxes: THREE.InstancedMesh;
  private congestionMesh: THREE.Mesh | null = null;

  private readonly trailRT: THREE.WebGLRenderTarget;
  private readonly fadeScene = new THREE.Scene();
  private readonly trailQuadScene = new THREE.Scene();
  private readonly quadCam = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
  private trailKey = '';

  // --- State the App sets ---
  readonly life = new Map<string, TownLife>();
  private lifeVersion = 0;
  private indoorsVersion = -1;
  private signals = new Map<string, { s: Signals; skew: number }>();
  private stops = new Map<string, [number, number, number][]>();
  private congested: { key: string; streets: CongestedStreet[] } | null = null;
  private congestionVersion = 0;
  private focused: EntityFocus | null = null;
  private followingFocus = false;
  private following: string | null = null;
  private followingCharacter: string | null = null;
  private selected: string | null = null;
  hoverBuilding: { key: string; i: number } | null = null;

  // --- Playing (play/game.ts): a camera behind the player, at street level, in a haze ---
  private game: Game | null = null;
  /** The way to your waypoint, on the ground. */
  private readonly wayMarks = new WayMarks();
  private readonly pcam = new THREE.PerspectiveCamera(50, 1, 0.3, 360);
  /** The backdrop's camera (the sky, far hills, mountains): where the street's is, seeing from past its far plane. */
  private readonly backCam = new THREE.PerspectiveCamera(50, 1, 250, 6000);
  private readonly backScene = new THREE.Scene();
  private street: Street | null = null;
  /** The layers' map models and materials, while they're drawn with the street's. */
  private mapLooks: {
    layer: InstancedLayer;
    geo: THREE.BufferGeometry;
    mat: THREE.Material;
  }[] = [];
  private playLooks:
    | {
        layer: InstancedLayer;
        geo: THREE.BufferGeometry;
        mat: THREE.ShaderMaterial;
      }[]
    | null = null;
  /** Playing: you (on foot), your car and the one you left parked, other players and their cars. */
  private readonly me: InstancedLayer;
  private readonly myCars: InstancedLayer;
  private readonly others: InstancedLayer;
  private readonly othersCars: InstancedLayer;
  /** Playing: traffic and townspeople far off, in their lighter models. */
  private readonly carsFar: InstancedLayer;
  private readonly peopleFar: InstancedLayer;
  /** Playing: the game's own people (once loaded), and how each near one is moving. */
  private crowd: People | null = null;
  private readonly myGait = new Gait();
  private myYaw = 0;
  private readonly playerGaits = new Map<string, { gait: Gait; at: number; z: number; yaw: number }>();
  private readonly townGaits = new WeakMap<Layer, { gaits: (Gait | undefined)[]; at: Float64Array }>();
  private stepDt = 0;
  /** Playing: who's about near you this frame (x, y pairs): you, other players, the townspeople. The doors open for them. */
  private folk = new Float32Array(1024);
  private folkN = 0;
  private addFolk(x: number, y: number): void {
    if (this.folkN * 2 + 2 > this.folk.length) return;
    this.folk[this.folkN * 2] = x;
    this.folk[this.folkN * 2 + 1] = y;
    this.folkN++;
  }
  private stepAt = 0;
  /** Playing: where the camera is and which way it looks, on the ground (for drawing only what's ahead). */
  private readonly eyeAt = { x: 0, y: 0, fx: 0, fy: 1 };
  private lastStep = 0;
  /** The camera's pitch and distance as drawn (eased toward the game's, round walls). */
  private readonly eye = { dist: 2.4 };

  // --- Input ---
  private readonly pointers = new Map<number, { x: number; y: number }>();
  private dragged = false;
  private turning = false;
  private lastHover = 0;
  private readonly resize: ResizeObserver;
  private raf = 0;
  private hiddenLetters = {
    car: new Uint8Array(128),
    person: new Uint8Array(128),
  };
  private hiddenKey = '';

  // --- Timing ---
  private last = 0;
  private emaFrame = 16.7;
  private emaCpu = 0;
  private overBudget = 0;
  private underBudget = 0;
  private fpsCount = 0;
  private fpsAt = 0;
  private slowCount = 0;

  private readonly host: HTMLElement;
  private readonly world: World;

  constructor(host: HTMLElement, world: World, map: CountyMap, loop = true) {
    this.host = host;
    this.world = world;
    this.map = map;
    this.canvas = document.createElement('canvas');
    this.canvas.className = 'map';
    this.canvas.setAttribute('aria-label', 'The county map, live');
    this.labels = document.createElement('canvas');
    this.marks = document.createElement('canvas');
    for (const c of [this.labels, this.marks]) c.className = 'map-overlay';
    host.append(this.canvas, this.labels, this.marks);
    this.labelCtx = this.labels.getContext('2d')!;
    this.markCtx = this.marks.getContext('2d')!;

    this.renderer = new THREE.WebGLRenderer({
      canvas: this.canvas,
      antialias: true,
      powerPreference: 'high-performance',
      stencil: false,
    });
    this.renderer.setClearColor(COLORS.background);
    this.renderer.autoClear = false;
    this.renderer.info.autoReset = false;
    this.maxDprStep = DPR_STEPS.findLastIndex((d) => d <= Math.min(2, window.devicePixelRatio || 1) + 1e-6);
    this.dprStep = Math.max(0, this.maxDprStep);

    const light = () => {
      const g = new THREE.Group();
      g.add(new THREE.AmbientLight(0xffffff, 1.6));
      const sun = new THREE.DirectionalLight(0xffffff, 1.5);
      sun.position.set(-400, 1000, -300);
      g.add(sun);
      return g;
    };
    this.stillScene.add(light());
    this.dynScene.add(light());
    this.still = buildStill(map);
    this.stillScene.add(this.still.group);

    // Cars: a body and a cabin, nose to +x, 1.7 by 0.85 tiles; a dot of 3 pixels far out.
    const body = new THREE.BoxGeometry(1.7, 0.5, 0.85).translate(0, 0.25, 0);
    const cabin = new THREE.BoxGeometry(0.85, 0.32, 0.74).translate(-0.12, 0.66, 0);
    const car = mergeBoxes([body, cabin]);
    this.carMat = instancedMaterial(
      SPEEDS.map((s) => s.color),
      { minPx: 3, size: 1.7 },
    );
    this.cars = new InstancedLayer(car, this.carMat, 4096);
    const person = new THREE.CylinderGeometry(0.22, 0.22, 0.9, 6).translate(0, 0.45, 0);
    this.personMat = instancedMaterial([PERSON], { minPx: 2, size: 0.45 });
    this.people = new InstancedLayer(person, this.personMat, 4096);
    const carriage = new THREE.BoxGeometry(CAR_LENGTH, 1.0, CAR_WIDTH).translate(0, 0.5, 0);
    this.trains = new InstancedLayer(
      carriage,
      instancedMaterial(['#c8553d', '#3d5ac8', '#3d8f5a', '#c89a3d'], {
        minPx: 5,
        size: 1,
        y: H.sleepers,
      }),
      64,
    );
    this.cars.mesh.layers.enable(1);
    const person3 = personModel(),
      car3 = carModel();
    const peopleOpts = {
      paint: 'rgb' as const,
      walk: true,
      vary: [TROUSERS, SKINS, HAIRS] as [string[], string[], string[]],
      parts: ['#333', '#ccc', '#222', '#2a2420', '#1a1512', '#fff'],
    };
    const carParts = ['#1c2733', '#161618', '#f4efe0', '#b0201c', '#a9adb2', '#e8e6dc'];
    this.me = new InstancedLayer(person3, streetMaterial(peopleOpts), 1);
    // The train you're aboard: its carriages without their roofs, to see in.
    this.trainsOpen = new InstancedLayer(
      carriageModel(false),
      streetMaterial({
        paint: 'palette',
        palette: TRAIN_PAINTS,
        parts: TRAIN_PARTS,
        y: H.sleepers,
      }),
      8,
    );
    this.myCars = new InstancedLayer(car3, streetMaterial({ paint: 'rgb', shiny: true, parts: carParts }), 2);
    this.others = new InstancedLayer(person3, streetMaterial(peopleOpts), 64);
    this.othersCars = new InstancedLayer(car3, streetMaterial({ paint: 'rgb', shiny: true, parts: carParts }), 64);
    this.carsFar = new InstancedLayer(carModel(true), this.carMat, 2048);
    // Far off: in their light model, the game's people's height.
    this.peopleFar = new InstancedLayer(
      personModel(true).scale(PERSON_HEIGHT / 0.46, PERSON_HEIGHT / 0.46, PERSON_HEIGHT / 0.46),
      this.personMat,
      2048,
    );
    for (const l of [this.me, this.myCars, this.others, this.othersCars, this.carsFar, this.peopleFar]) l.mesh.visible = false;
    this.people.mesh.layers.enable(1);

    this.housings = new InstancedLayer(flatShape('square'), discMaterial('#0b0d12', 6), 256);
    this.lamps = [LAMPS.green, LAMPS.amber, LAMPS.red].map((c) => new InstancedLayer(flatShape('circle'), discMaterial(c, 4), 256));
    this.stopSigns = [STOP_SIGN, ALL_WAY].map((c) => new InstancedLayer(flatShape('octagon'), discMaterial(c, 5), 256));
    this.indoors = new InstancedLayer(flatShape('circle'), discMaterial(INDOORS, 0, 0.55), 1024);
    this.indoors.mesh.renderOrder = 2;

    const pillar = new THREE.CylinderGeometry(1, 1, 1, 14).translate(0, 0.5, 0);
    const box = new THREE.BoxGeometry(2, 1, 2).translate(0, 0.5, 0);
    const mat = () => new THREE.MeshLambertMaterial({ color: 0xffffff });
    this.playerPillars = new THREE.InstancedMesh(pillar, mat(), 64);
    this.playerBoxes = new THREE.InstancedMesh(box, mat(), 64);
    for (const m of [this.playerPillars, this.playerBoxes]) {
      m.count = 0;
      m.frustumCulled = false;
    }

    this.dynScene.add(
      this.cars.mesh,
      this.people.mesh,
      this.trains.mesh,
      this.housings.mesh,
      ...this.lamps.map((l) => l.mesh),
      ...this.stopSigns.map((l) => l.mesh),
      this.indoors.mesh,
      this.playerPillars,
      this.playerBoxes,
      this.me.mesh,
      this.trainsOpen.mesh,
      this.myCars.mesh,
      this.carsFar.mesh,
      this.peopleFar.mesh,
      this.others.mesh,
      this.othersCars.mesh,
      this.wayMarks.group,
    );

    // Trails: a screen-sized texture each frame faded a little and drawn on, laid between the streets and the traffic.
    this.trailRT = new THREE.WebGLRenderTarget(1, 1, { depthBuffer: false });
    const quad = new THREE.PlaneGeometry(2, 2);
    this.fadeScene.add(
      new THREE.Mesh(
        quad,
        new THREE.ShaderMaterial({
          vertexShader: 'void main() { gl_Position = vec4(position.xy, 0.0, 1.0); }',
          fragmentShader: 'void main() { gl_FragColor = vec4(0.0, 0.0, 0.0, 0.035); }',
          transparent: true,
          depthTest: false,
          depthWrite: false,
          blending: THREE.CustomBlending,
          blendEquation: THREE.AddEquation,
          blendSrc: THREE.ZeroFactor,
          blendDst: THREE.OneMinusSrcAlphaFactor,
          blendSrcAlpha: THREE.ZeroFactor,
          blendDstAlpha: THREE.OneMinusSrcAlphaFactor,
        }),
      ),
    );
    this.trailQuadScene.add(
      new THREE.Mesh(
        quad,
        new THREE.ShaderMaterial({
          uniforms: { uTex: { value: this.trailRT.texture } },
          vertexShader: 'varying vec2 vUv; void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }',
          // The trails are kept in linear colour, as everything's worked in; put on screen in sRGB, as the rest is.
          fragmentShader: 'uniform sampler2D uTex; varying vec2 vUv; void main() { gl_FragColor = texture2D(uTex, vUv);\n#include <colorspace_fragment>\n}',
          transparent: true,
          depthTest: false,
          depthWrite: false,
          blending: THREE.CustomBlending,
          blendSrc: THREE.OneFactor,
          blendDst: THREE.OneMinusSrcAlphaFactor,
        }),
      ),
    );

    this.resize = new ResizeObserver(() => this.fitCanvas());
    this.resize.observe(host);
    this.fitCanvas();
    this.fitAll();
    const c = this.canvas;
    c.addEventListener('wheel', this.wheel, { passive: false });
    c.addEventListener('pointerdown', this.down);
    c.addEventListener('pointermove', this.move);
    c.addEventListener('pointerup', this.up);
    c.addEventListener('pointercancel', this.up);
    c.addEventListener('pointerleave', this.leave);
    c.addEventListener('dblclick', this.dbl);
    c.addEventListener('contextmenu', this.context);
    c.addEventListener('webglcontextlost', (e) => e.preventDefault());
    if (loop) this.raf = requestAnimationFrame(this.frame);
  }

  dispose(): void {
    cancelAnimationFrame(this.raf);
    this.resize.disconnect();
    this.still.dispose();
    for (const l of [this.cars, this.people, this.trains, this.trainsOpen, this.housings, this.indoors, ...this.lamps, ...this.stopSigns, this.me, this.myCars, this.others, this.othersCars, this.carsFar, this.peopleFar]) l.dispose();
    this.street?.dispose();
    this.wayMarks.dispose();
    this.crowd?.dispose();
    for (const p of this.playLooks ?? []) {
      p.geo.dispose();
      p.mat.dispose();
    }
    this.congestionMesh?.geometry.dispose();
    this.trailRT.dispose();
    this.renderer.dispose();
    this.canvas.remove();
    this.labels.remove();
    this.marks.remove();
  }

  setMap(map: CountyMap): void {
    this.map = map;
    this.stillScene.remove(this.still.group);
    this.still.dispose();
    this.still = buildStill(map);
    this.stillScene.add(this.still.group);
    // The street's rebuilt from the new map when next played (or now, if playing).
    if (this.street) {
      this.stillScene.remove(this.street.group);
      this.backScene.remove(this.street.back);
      this.street.dispose();
      this.street = null;
      if (this.game) {
        this.street = buildStreet(map, this.still);
        this.stillScene.add(this.street.group);
        this.backScene.add(this.street.back);
        this.still.group.visible = false;
      }
    }
    this.labelKey = '';
    this.labelWidths = new Float32Array(0);
    this.indoorsVersion = -1;
  }

  // --- What the App sets --------------------------------------------------------------------------------------

  setLife(key: string, life: TownLife): void {
    this.life.set(key, life);
    this.lifeVersion++;
  }

  setSignals(key: string, s: Signals | null): void {
    if (!s) this.signals.delete(key);
    else {
      this.signals.set(key, { s, skew: s.now - Date.now() });
      if (s.stops) this.stops.set(key, s.stops);
    }
  }

  hasStops(key: string): boolean {
    return this.stops.has(key);
  }

  showsSignals(): boolean {
    if (this.game) return this.layers.signals || this.layers.stops;
    return (this.layers.signals || this.layers.stops) && this.cam.scale >= SIGNALS_FROM;
  }

  setCongestion(key: string | null, streets: CongestedStreet[] | null): void {
    const next = key && streets && streets.length > 0 ? { key, streets } : null;
    if (!next && !this.congested) return;
    this.congested = next;
    this.congestionVersion++;
    if (this.congestionMesh) {
      this.dynScene.remove(this.congestionMesh);
      this.congestionMesh.geometry.dispose();
      (this.congestionMesh.material as THREE.Material).dispose();
      this.congestionMesh = null;
    }
    const t = next && this.map.towns.find((x) => x.key === next.key);
    if (!next || !t) return;
    const worst = next.streets[0].hold;
    const rb = new RibbonBuilder();
    for (const s of next.streets) {
      if (s.points.length < 4) continue;
      const pts = s.points.map((v, i) => v + (i % 2 === 0 ? t.x0 : t.y0));
      rb.line(pts, 0.15, congestionWidth(s.hold, worst) * 2, H.congestion, CONGESTED);
    }
    if (rb.empty) return;
    this.congestionMesh = new THREE.Mesh(rb.build(), ribbonMaterial({ opacity: 0.8 }));
    this.congestionMesh.frustumCulled = false;
    this.dynScene.add(this.congestionMesh);
  }

  setFocus(f: EntityFocus | null): void {
    this.focused = f;
  }

  followFocus(on: boolean): void {
    this.followingFocus = on;
    if (on) {
      this.following = null;
      this.cam.scale = Math.max(this.cam.scale, 8);
    }
  }

  follow(sid: string | null): void {
    this.following = sid;
    this.followingCharacter = sid ? (this.world.find(sid)?.id ?? null) : null;
    this.selected = sid;
    if (sid) this.cam.scale = Math.max(this.cam.scale, 6);
  }

  select(sid: string | null): void {
    this.selected = sid;
  }

  // --- Playing ------------------------------------------------------------------------------------------------

  /** Into play (a game, from the character screen) or back to the map (null). */
  setPlay(game: Game | null): void {
    this.game = game;
    this.lastStep = 0;
    // At street level: the street's own scene (sky, sun, buildings as they stand, trees), in a haze, tone-mapped; the
    // map's flat look is put back on the way out.
    const fog = game ? makeFog() : null;
    this.stillScene.fog = fog;
    this.dynScene.fog = fog;
    this.backScene.fog = fog;
    this.renderer.toneMapping = game ? THREE.ACESFilmicToneMapping : THREE.NoToneMapping;
    this.renderer.toneMappingExposure = 1.05;
    this.renderer.setClearColor(game ? fog!.color : COLORS.background);
    if (game) {
      if (!this.street) this.street = buildStreet(this.map, this.still);
      this.stillScene.add(this.street.group);
      this.backScene.add(this.street.back);
      const pin = Number(new URLSearchParams(location.search).get('quality'));
      this.setStreetQuality(PINNED_QUALITY && pin >= 0 && pin <= 2 ? Math.round(pin) : this.street.quality);
    } else if (this.street) {
      this.stillScene.remove(this.street.group);
      this.backScene.remove(this.street.back);
    }
    this.still.group.visible = !game;
    this.swapLooks(!!game);
    if (game && !this.crowd)
      void loadPeople().then((people) => {
        if (!people || this.crowd) return;
        this.crowd = people;
        this.dynScene.add(people.group);
        if (this.game) {
          for (const m of people.group.children) m.visible = true;
          this.renderer.compile(this.dynScene, this.pcam);
          for (const m of people.group.children) m.visible = false;
        }
      });
    if (this.crowd) this.crowd.group.visible = !!game;
    if (game) {
      const look = lookOf(game.character.look);
      const skin = new THREE.Color(look.skin);
      for (const m of [this.me.mesh.material as THREE.ShaderMaterial]) m.uniforms.uSkin.value.set(skin.r, skin.g, skin.b, 1);
    }
    if (game) {
      // Every street shader compiled now, not the first time each is seen (a stall mid-drive).
      const all = [...this.dynScene.children, ...this.street!.group.children];
      const was = all.map((o) => o.visible);
      for (const o of all) o.visible = true;
      this.pcam.updateMatrixWorld();
      this.renderer.compile(this.stillScene, this.pcam);
      this.renderer.compile(this.dynScene, this.pcam);
      all.forEach((o, i) => (o.visible = was[i]));
    }
    for (const l of [this.me, this.myCars, this.others, this.othersCars]) l.mesh.visible = false;
    this.camKey = '';
    this.labelKey = '';
    this.labels.style.visibility = game ? 'hidden' : '';
    this.onHover(null);
    if (!game) this.updateCamera();
  }

  /** Cars, people, trains and signals drawn with the street's models (true size, lit, animated), or the map's again. */
  private swapLooks(street: boolean): void {
    if (!this.playLooks) {
      const signal = (c: string) => {
        const m = streetMaterial({
          paint: 'palette',
          post: true,
          parts: ['#2a3036', '#1d1f22', '#fff', '#fff', '#3f4448', '#fff'],
        });
        m.uniforms.uBulb.value.set(c);
        return m;
      };
      const stop = (c: string) => {
        const m = streetMaterial({
          paint: 'palette',
          post: true,
          parts: ['#333', '#1d1f22', '#fff', '#fff', '#9a9ea3', '#fff'],
        });
        m.uniforms.uBulb.value.set(c).multiplyScalar(0.3);
        return m;
      };
      const stp = stopModel();
      this.playLooks = [
        {
          layer: this.cars,
          geo: carModel(),
          mat: streetMaterial({
            paint: 'hash',
            paints: CAR_PAINTS,
            shiny: true,
            parts: ['#1c2733', '#161618', '#f4efe0', '#b0201c', '#a9adb2', '#e8e6dc'],
          }),
        },
        {
          layer: this.people,
          geo: personModel(),
          mat: streetMaterial({
            paint: 'hash',
            paints: SHIRTS,
            walk: true,
            vary: [TROUSERS, SKINS, HAIRS],
            parts: ['#333', '#ccc', '#222', '#2a2420', '#1a1512', '#fff'],
          }),
        },
        {
          layer: this.trains,
          geo: carriageModel(),
          mat: streetMaterial({
            paint: 'palette',
            palette: TRAIN_PAINTS,
            parts: TRAIN_PARTS,
            y: H.sleepers,
          }),
        },
        ...this.lamps.map((layer, k) => ({
          layer,
          geo: signalModel(k),
          mat: signal([LAMPS.green, LAMPS.amber, LAMPS.red][k]),
        })),
        ...this.stopSigns.map((layer, k) => ({
          layer,
          geo: stp,
          mat: stop([STOP_SIGN, ALL_WAY][k]),
        })),
      ];
      this.mapLooks = this.playLooks.map(({ layer }) => {
        const geo = new THREE.BufferGeometry();
        const g = layer.mesh.geometry;
        geo.index = g.index;
        for (const [name, a] of Object.entries(g.attributes)) if (name !== 'aInst') geo.setAttribute(name, a);
        return { layer, geo, mat: layer.mesh.material as THREE.Material };
      });
    }
    for (const l of street ? this.playLooks : this.mapLooks) l.layer.swap(l.geo, l.mat);
    this.carsFar.mesh.material = this.playLooks[0].mat;
    this.peopleFar.mesh.material = this.playLooks[1].mat;
  }

  private setStreetQuality(q: number): void {
    if (!this.street) return;
    this.street.quality = q;
    const fog = this.stillScene.fog;
    if (fog instanceof THREE.FogExp2) fog.density = [0.013, 0.0085, 0.0056][q];
    this.perf.quality = q;
  }

  /** The ground's height under (x, y) while playing (the hills; 0 in the towns). */
  private groundAt(x: number, y: number): number {
    return this.street ? this.street.groundAt(x, y) : 0;
  }

  get playing(): boolean {
    return !!this.game;
  }

  /** The camera behind the player, pulled in short of any building between them, and what's in view around them. */
  private aimPlay(g: Game): void {
    const b = g.body;
    const c = g.cam;
    const tx = b.x,
      ty = b.y,
      th = b.lift + this.groundAt(tx, ty) + (b.mode === 'foot' ? 0.3 : b.mode === 'train' ? 1.4 : 0.5);
    const fx = Math.sin(c.yaw),
      fy = Math.cos(c.yaw);
    let dist = c.dist;
    const pitch = c.pitch;
    const street = this.street;
    if (street && b.mode !== 'train') {
      // Something built between them and the camera (taller than the line from their head to it, there): the camera
      // comes in, in front of it.
      const cp = Math.cos(pitch),
        sp = Math.sin(pitch);
      for (let k = 1; k <= 16; k++) {
        const d = (dist * k) / 16;
        const x = tx - fx * d * cp,
          y = ty - fy * d * cp,
          h = th + d * sp;
        if (street.heightAt(x, y) > h - 0.12) {
          dist = Math.max(0.45, d - (dist / 16) * 1.5);
          break;
        }
      }
    }
    // Eased, so rising over a wall (or coming back down) is a swing, not a jump.
    // In at once (never through a wall), back out eased.
    this.eye.dist = dist < this.eye.dist ? dist : this.eye.dist + (dist - this.eye.dist) * 0.08;
    dist = this.eye.dist;
    const h = dist * Math.cos(pitch);
    const cx = tx - fx * h,
      cy = ty - fy * h;
    // Never under the hill behind them.
    this.pcam.position.set(cx, Math.max(th + dist * Math.sin(pitch), this.groundAt(cx, cy) + 0.25), cy);
    this.pcam.lookAt(tx + fx * 0.6, th, ty + fy * 0.6);
    this.pcam.updateMatrixWorld();
    const m = new THREE.Matrix4().multiplyMatrices(this.pcam.projectionMatrix, this.pcam.matrixWorldInverse);
    this.vp.set(m.elements);
    // True sizes at street level (the map's least-pixel sizes are for looking down from far up).
    frameUniforms.uTilesPerPx.value = 0;
    const R = [150, 230, 330][this.street?.quality ?? 2];
    this.view = { x0: tx - R, y0: ty - R, x1: tx + R, y1: ty + R };
    this.camKey = 'play';
    this.street?.update(this.pcam, tx, ty, fx, fy);
    this.street?.boards(Date.now(), tx, ty);
    this.eyeAt.x = this.pcam.position.x;
    this.eyeAt.y = this.pcam.position.z;
    this.eyeAt.fx = fx;
    this.eyeAt.fy = fy;
  }

  private placeAvatar(g0: Game): void {
    const g = g0;
    const b = g.body;
    const look = lookOf(g.character.look);
    const coat = new THREE.Color(look.coat).getHex();
    this.me.begin();
    const crowd = this.crowd;
    if (b.mode === 'foot' && crowd) {
      // As themselves: their own character, blending idle, walk and run by their pace, in the air when they jump.
      const dt = this.stepDt;
      let turn = 0;
      if (dt > 0) {
        let d = b.yaw - this.myYaw;
        d = Math.atan2(Math.sin(d), Math.cos(d));
        turn = -d / dt;
      }
      this.myYaw = b.yaw;
      const g = this.myGait.update(dt, b.pace, turn, b.lift > 0.01, b.rise, crowd.durations);
      crowd.push(Math.max(0, crowd.indexOf(g0.character.look)), b.x, b.y, Math.PI / 2 - b.yaw, b.lift + this.groundAt(b.x, b.y), g);
    } else if (b.mode === 'train' && crowd) {
      // Aboard: on the carriage's floor, walking about it.
      const dt = this.stepDt;
      let d = b.yaw - this.myYaw;
      d = Math.atan2(Math.sin(d), Math.cos(d));
      this.myYaw = b.yaw;
      const out = this.myGait.update(dt, b.pace, dt > 0 ? -d / dt : 0, false, 0, crowd.durations);
      crowd.push(Math.max(0, crowd.indexOf(g0.character.look)), b.x, b.y, Math.PI / 2 - b.yaw, ABOARD_LIFT, out);
    } else if (b.mode === 'foot') {
      const walking = b.pace > 0.05 && b.lift < 0.01;
      this.me.push(b.x, b.y, Math.PI / 2 - b.yaw + (walking ? 100 : 0), coat);
      const m = this.me.mesh.material as THREE.ShaderMaterial;
      m.uniforms.uY.value = b.lift;
      // Their stride quickens with their pace.
      m.uniforms.uRate.value = 5 + b.pace * 2.2;
    }
    this.me.end();
    this.myCars.begin();
    if (b.mode === 'car') this.myCars.push(b.x, b.y, b.heading, coat);
    const p = g.parked;
    if (p) this.myCars.push(p.x, p.y, p.heading, coat);
    this.myCars.end();
  }

  // --- The camera ---------------------------------------------------------------------------------------------

  townsInView(minScale = 1.5): string[] {
    if (this.game) {
      const here = this.game.net.place?.key;
      const v = this.view;
      const near = this.map.towns.filter((t) => t.x0 < v.x1 && t.x0 + t.width > v.x0 && t.y0 < v.y1 && t.y0 + t.height > v.y0).map((t) => t.key);
      return here && !near.includes(here) ? [here, ...near] : near;
    }
    if (this.cam.scale < minScale || !this.width) return [];
    const v = this.view;
    return this.map.towns.filter((t) => t.x0 < v.x1 && t.x0 + t.width > v.x0 && t.y0 < v.y1 && t.y0 + t.height > v.y0).map((t) => t.key);
  }

  /** The town under the middle of the view (else the nearest on screen), and that spot in its own tiles. */
  lookingAt(): { key: string; x: number; y: number } | null {
    const { cx, cy } = this.cam;
    const v = this.view;
    let best: { key: string; x: number; y: number } | null = null;
    let bestD = Infinity;
    for (const t of this.map.towns) {
      if (t.x0 >= v.x1 || t.x0 + t.width <= v.x0 || t.y0 >= v.y1 || t.y0 + t.height <= v.y0) continue;
      const x = clamp(cx, t.x0, t.x0 + t.width), y = clamp(cy, t.y0, t.y0 + t.height);
      const d = Math.hypot(x - cx, y - cy);
      if (d < bestD) {
        bestD = d;
        best = { key: t.key, x: x - t.x0, y: y - t.y0 };
      }
    }
    return best;
  }

  fitAll(): void {
    const b = this.still.bounds;
    if (!Number.isFinite(b.x0)) return;
    this.fit(b.x0, b.y0, b.x1 - b.x0, b.y1 - b.y0, 24);
  }

  fit(x0: number, y0: number, w: number, h: number, pad = 32): void {
    if (!this.width || !this.height) return;
    const scale = Math.min((this.width - pad * 2) / Math.max(1, w), (this.height - pad * 2) / Math.max(1, h));
    this.cam.cx = x0 + w / 2;
    this.cam.cy = y0 + h / 2;
    this.cam.scale = clamp(scale, MIN_SCALE, MAX_SCALE);
  }

  fitStreet(key: string, points: number[]): void {
    const t = this.map.towns.find((x) => x.key === key);
    if (!t || points.length < 2) return;
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (let i = 0; i + 1 < points.length; i += 2) {
      x0 = Math.min(x0, points[i]);
      x1 = Math.max(x1, points[i]);
      y0 = Math.min(y0, points[i + 1]);
      y1 = Math.max(y1, points[i + 1]);
    }
    this.fit(t.x0 + x0 - 6, t.y0 + y0 - 6, x1 - x0 + 12, y1 - y0 + 12, 64);
  }

  /** Tilted (3D) or straight down (the map). */
  get tilted(): boolean {
    return this.cam.pitch > 0.05;
  }

  setTilt(on: boolean): void {
    this.cam.pitch = on ? 0.9 : 0;
    if (!on) this.cam.yaw = 0;
    this.onCamera();
  }

  private updateCamera(): void {
    const { cx, cy, scale, pitch, yaw } = this.cam;
    const key = `${cx},${cy},${scale},${pitch},${yaw},${this.width},${this.height}`;
    if (key === this.camKey) return;
    this.camKey = key;
    const cam = this.camera;
    const hw = this.width / 2 / scale, hh = this.height / 2 / scale;
    cam.left = -hw;
    cam.right = hw;
    cam.top = hh;
    cam.bottom = -hh;
    cam.updateProjectionMatrix();
    const nx = -Math.sin(yaw), nz = -Math.cos(yaw);
    const D = 3000;
    cam.up.set(nx, 0, nz);
    cam.position.set(cx - nx * D * Math.sin(pitch), D * Math.cos(pitch), cy - nz * D * Math.sin(pitch));
    cam.lookAt(cx, 0, cy);
    cam.updateMatrixWorld();
    const m = new THREE.Matrix4().multiplyMatrices(cam.projectionMatrix, cam.matrixWorldInverse);
    this.vp.set(m.elements);
    frameUniforms.uTilesPerPx.value = 1 / scale;
    // What's in view: the ground under the screen's corners, and a margin.
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const [px, py] of [
      [0, 0],
      [this.width, 0],
      [0, this.height],
      [this.width, this.height],
    ]) {
      const g = this.toGround(px, py);
      if (!g) continue;
      x0 = Math.min(x0, g.x);
      y0 = Math.min(y0, g.y);
      x1 = Math.max(x1, g.x);
      y1 = Math.max(y1, g.y);
    }
    const m2 = 4 + 20 / scale;
    this.view = { x0: x0 - m2, y0: y0 - m2, x1: x1 + m2, y1: y1 + m2 };
  }

  /** The county point under a screen point (CSS pixels), on the ground. */
  private toGround(px: number, py: number): { x: number; y: number } | null {
    this.tmpN.set((px / this.width) * 2 - 1, -(py / this.height) * 2 + 1);
    this.raycaster.setFromCamera(this.tmpN, this.camera);
    const hit = this.raycaster.ray.intersectPlane(this.ground, this.tmpV);
    return hit ? { x: hit.x, y: hit.z } : null;
  }

  /** A county point (at a height) on screen, in CSS pixels. */
  private toScreen(x: number, y: number, h = 0): { x: number; y: number } {
    const e = this.vp;
    const w = e[3] * x + e[7] * h + e[11] * y + e[15];
    const nx = (e[0] * x + e[4] * h + e[8] * y + e[12]) / w;
    const ny = (e[1] * x + e[5] * h + e[9] * y + e[13]) / w;
    return { x: ((nx + 1) / 2) * this.width, y: ((1 - ny) / 2) * this.height };
  }

  private fitCanvas(): void {
    const r = this.host.getBoundingClientRect();
    this.width = Math.max(1, r.width);
    this.height = Math.max(1, r.height);
    this.applyDpr();
    this.textDpr = Math.min(2, window.devicePixelRatio || 1);
    for (const c of [this.labels, this.marks]) {
      c.width = Math.round(this.width * this.textDpr);
      c.height = Math.round(this.height * this.textDpr);
      c.style.width = `${this.width}px`;
      c.style.height = `${this.height}px`;
    }
    this.camKey = '';
    this.labelKey = '';
    this.pcam.aspect = this.width / this.height;
    this.pcam.updateProjectionMatrix();
    if (!this.game) this.updateCamera();
  }

  private applyDpr(): void {
    const dpr = DPR_STEPS[this.dprStep];
    this.renderer.setPixelRatio(dpr);
    this.renderer.setSize(this.width, this.height, true);
    const size = this.renderer.getDrawingBufferSize(new THREE.Vector2());
    this.trailRT.setSize(size.x, size.y);
    this.trailKey = '';
    this.perf.dpr = dpr;
  }

  // --- Input ---------------------------------------------------------------------------------------------------

  private local(e: { clientX: number; clientY: number }): {
    x: number;
    y: number;
  } {
    const r = this.canvas.getBoundingClientRect();
    return { x: e.clientX - r.left, y: e.clientY - r.top };
  }

  private zoomAt(px: number, py: number, scale: number): void {
    const before = this.toGround(px, py);
    this.cam.scale = clamp(scale, MIN_SCALE, MAX_SCALE);
    this.updateCamera();
    const after = this.toGround(px, py);
    if (before && after) {
      this.cam.cx += before.x - after.x;
      this.cam.cy += before.y - after.y;
    }
  }

  private readonly wheel = (e: WheelEvent) => {
    if (this.game) return; // play/controls.ts has the pointer
    e.preventDefault();
    const p = this.local(e);
    const lines = e.deltaMode === 1 ? 16 : e.deltaMode === 2 ? 400 : 1;
    this.zoomAt(p.x, p.y, this.cam.scale * Math.exp(-e.deltaY * lines * 0.0015));
  };

  private readonly context = (e: MouseEvent) => {
    if (this.game) return; // play/controls.ts has the pointer
    e.preventDefault();
    // A long press on a touch screen opens the menu itself (below); the browser's own menu event after it doesn't.
    if (performance.now() - this.pressedAt < 1000) return;
    const p = this.local(e);
    const g = this.toGround(p.x, p.y);
    if (g) this.onContext({ clientX: e.clientX, clientY: e.clientY, ...g });
  };

  private readonly dbl = (e: MouseEvent) => {
    if (this.game) return; // play/controls.ts has the pointer
    const p = this.local(e);
    this.zoomAt(p.x, p.y, this.cam.scale * 2);
  };

  // --- Touch ---
  //   one finger           pan; tap to pick (as a click); hold to open the spot menu (as a right-click)
  //   two fingers          pinch to zoom, twist to turn, both up or down together to tilt
  //   double-tap           zoom in (the browser's dblclick)
  private gesture: {
    d: number;
    angle: number;
    mid: { x: number; y: number };
    ground: { x: number; y: number } | null;
    scale: number;
    yaw: number;
    pitch: number;
    mode: 'undecided' | 'zoom' | 'tilt';
    turning: boolean;
    turnFrom: number;
  } | null = null;
  private pressTimer = 0;
  private pressedAt = -Infinity;
  private touch = false;

  private endFollow(): void {
    if (this.following) {
      this.following = null;
      this.onFollowEnd();
    }
    if (this.followingFocus) {
      this.followingFocus = false;
      this.onFocusFollowEnd();
    }
  }

  private startGesture(): void {
    const [a, b] = [...this.pointers.values()];
    const mid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
    this.gesture = {
      d: Math.max(1, Math.hypot(a.x - b.x, a.y - b.y)),
      angle: Math.atan2(b.y - a.y, b.x - a.x),
      mid,
      ground: this.toGround(mid.x, mid.y),
      scale: this.cam.scale,
      yaw: this.cam.yaw,
      pitch: this.cam.pitch,
      mode: 'undecided',
      turning: false,
      turnFrom: 0,
    };
  }

  private moveGesture(): void {
    const g = this.gesture!;
    const [a, b] = [...this.pointers.values()];
    const mid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
    const d = Math.max(1, Math.hypot(a.x - b.x, a.y - b.y));
    let turn = Math.atan2(b.y - a.y, b.x - a.x) - g.angle;
    turn -= Math.round(turn / (2 * Math.PI)) * 2 * Math.PI;
    const dy = mid.y - g.mid.y;
    if (g.mode === 'undecided') {
      // Decided once the fingers have moved a little: both going up or down, apart no more or less, is a tilt.
      const spread = Math.abs(d - g.d);
      if (Math.abs(dy) > 12 && spread < 18 && Math.abs(turn) < 0.12) g.mode = 'tilt';
      else if (spread > 10 || Math.abs(turn) > 0.12 || Math.hypot(mid.x - g.mid.x, dy) > 12) g.mode = 'zoom';
      else return;
    }
    if (g.mode === 'tilt') {
      this.cam.pitch = clamp(g.pitch - dy * 0.008, 0, MAX_PITCH);
      this.onCamera();
      return;
    }
    // A twist turns the map only once it's plainly meant (a pinch alone wobbles a little), then follows the fingers.
    if (!g.turning && Math.abs(turn) > 0.15) {
      g.turning = true;
      g.turnFrom = turn;
    }
    this.cam.scale = clamp(g.scale * (d / g.d), MIN_SCALE, MAX_SCALE);
    if (g.turning) {
      this.cam.yaw = g.yaw + turn - g.turnFrom;
      this.onCamera();
    }
    // The ground first under the fingers stays under them.
    this.updateCamera();
    const now = this.toGround(mid.x, mid.y);
    if (g.ground && now) {
      this.cam.cx += g.ground.x - now.x;
      this.cam.cy += g.ground.y - now.y;
    }
    this.updateCamera();
  }

  private readonly down = (e: PointerEvent) => {
    if (this.game) return; // play/controls.ts has the pointer
    if (e.button === 2) return;
    this.touch = e.pointerType === 'touch';
    this.canvas.setPointerCapture(e.pointerId);
    const p = this.local(e);
    this.pointers.set(e.pointerId, p);
    this.dragged = false;
    // Shift-drag or the middle button turns and tilts the view instead of moving it.
    this.turning = e.shiftKey || e.button === 1;
    clearTimeout(this.pressTimer);
    if (this.touch) this.onHover(null);
    if (this.pointers.size === 1 && this.touch) {
      this.pressTimer = window.setTimeout(() => {
        if (this.dragged || this.pointers.size !== 1) return;
        this.pressedAt = performance.now();
        this.dragged = true; // not a tap as well
        const g = this.toGround(p.x, p.y);
        const r = this.canvas.getBoundingClientRect();
        navigator.vibrate?.(12);
        if (g) this.onContext({ clientX: p.x + r.left, clientY: p.y + r.top, ...g });
      }, 500);
    }
    if (this.pointers.size === 2) {
      this.dragged = true;
      this.endFollow();
      this.startGesture();
    }
  };

  private readonly move = (e: PointerEvent) => {
    if (this.game) return; // play/controls.ts has the pointer
    const p = this.local(e);
    const was = this.pointers.get(e.pointerId);
    if (!was) {
      if (e.pointerType !== 'touch') this.hover(p.x, p.y);
      return;
    }
    this.pointers.set(e.pointerId, p);
    if (this.pointers.size >= 2) {
      if (this.gesture) this.moveGesture();
      return;
    }
    const dx = p.x - was.x, dy = p.y - was.y;
    if (!this.dragged && Math.hypot(dx, dy) < (this.touch ? 8 : 3)) {
      this.pointers.set(e.pointerId, was);
      return;
    }
    this.dragged = true;
    clearTimeout(this.pressTimer);
    if (this.turning) {
      this.cam.yaw -= dx * 0.006;
      this.cam.pitch = clamp(this.cam.pitch - dy * 0.006, 0, MAX_PITCH);
      this.onCamera();
      return;
    }
    this.endFollow();
    const g0 = this.toGround(was.x, was.y), g1 = this.toGround(p.x, p.y);
    if (g0 && g1) {
      this.cam.cx -= g1.x - g0.x;
      this.cam.cy -= g1.y - g0.y;
      this.updateCamera();
    }
  };

  private readonly up = (e: PointerEvent) => {
    if (this.game) return; // play/controls.ts has the pointer
    if (e.button === 2) return;
    const p = this.local(e);
    this.pointers.delete(e.pointerId);
    clearTimeout(this.pressTimer);
    if (this.pointers.size < 2) this.gesture = null;
    if (!this.dragged && e.type === 'pointerup') {
      // A fingertip is less exact than a mouse: what's under it is looked for a little further out.
      const touch = e.pointerType === 'touch';
      const hit = this.playerAt(p.x, p.y, touch ? 22 : 14);
      this.selected = hit?.sid ?? null;
      this.onSelect(this.selected);
      // No hovering on a touch screen: a tap says what it was, as hovering would.
      if (touch) this.hover(p.x, p.y, true);
      if (hit) return;
      const ent = this.entityAt(p.x, p.y, touch ? 16 : 10);
      if (ent) this.onEntity(ent);
      else {
        this.pickBuilding(p.x, p.y);
        this.onBuilding(this.hoverBuilding);
      }
    }
  };

  /** The map's own buttons: zoom about the middle, and back to north-up and flat. */
  zoomBy(f: number): void {
    this.zoomAt(this.width / 2, this.height / 2, this.cam.scale * f);
  }

  get yaw(): number {
    return this.cam.yaw;
  }

  northUp(): void {
    this.cam.yaw = 0;
    this.cam.pitch = 0;
    this.onCamera();
  }

  private readonly leave = (e: PointerEvent) => {
    // A finger lifting leaves too: a tap's line stays (it goes on its own, or at the next touch).
    if (!this.pointers.size && e.pointerType !== 'touch') this.onHover(null);
  };

  private hiddenTables(): { car: Uint8Array; person: Uint8Array } {
    const key = [...this.hidden].sort().join(',');
    if (key !== this.hiddenKey) {
      this.hiddenKey = key;
      this.hiddenLetters.car.fill(0);
      this.hiddenLetters.person.fill(0);
      for (const id of this.hidden) {
        const [of, letter] = id.split(':');
        if (letter && (of === 'car' || of === 'person')) this.hiddenLetters[of][letter.charCodeAt(0) & 127] = 1;
      }
    }
    return this.hiddenLetters;
  }

  /** Whether a room's slot is of a kind not drawn. */
  private off(room: RoomView, kind: 'car' | 'person', i: number): boolean {
    if (this.hidden.size === 0) return false;
    const k = this.life.get(room.meta.key)?.kinds;
    if (!k) return false;
    const s = kind === 'car' ? k.cars : k.people;
    return i < s.length && this.hiddenTables()[kind][s.charCodeAt(i) & 127] === 1;
  }

  /** The car or person drawn nearest a screen point, within `within` pixels (of what's shown). */
  private entityAt(px: number, py: number, within: number): { key: string; kind: 'car' | 'person'; slot: number } | null {
    let best = within * within;
    let hit: { key: string; kind: 'car' | 'person'; slot: number } | null = null;
    const e = this.vp, W = this.width, Hh = this.height;
    for (const r of this.world.order) {
      for (const [kind, l, on] of [
        ['car', r.cars, this.layers.cars],
        ['person', r.people, this.layers.people],
      ] as const) {
        if (!on) continue;
        for (let i = 0; i < l.n; i++) {
          if (!l.shown[i]) continue;
          const x = l.x[i], y = l.y[i];
          const w = e[3] * x + e[11] * y + e[15];
          const sx = (((e[0] * x + e[8] * y + e[12]) / w + 1) / 2) * W;
          const sy = ((1 - (e[1] * x + e[9] * y + e[13]) / w) / 2) * Hh;
          const d = (sx - px) ** 2 + (sy - py) ** 2;
          if (d < best && !this.off(r, kind, i)) {
            best = d;
            hit = { key: r.meta.key, kind, slot: i };
          }
        }
      }
    }
    return hit;
  }

  private playerAt(px: number, py: number, within: number): PlayerView | null {
    let best: PlayerView | null = null;
    let bestD = within;
    for (const p of this.world.players()) {
      if (!p.seen) continue;
      const s = this.toScreen(p.x, p.y);
      const d = Math.hypot(s.x - px, s.y - py);
      if (d < bestD) {
        bestD = d;
        best = p;
      }
    }
    return best;
  }

  /** The building under a screen point, if its town's life is known (so there's someone to ask about). */
  private pickBuilding(px: number, py: number): string | null {
    const w = this.toGround(px, py);
    this.hoverBuilding = null;
    if (!w) return null;
    for (const t of this.map.towns) {
      if (w.x < t.x0 || w.y < t.y0 || w.x > t.x0 + t.width || w.y > t.y0 + t.height) continue;
      const i = this.layers.zoning ? buildingIndexAt(t, w.x - t.x0, w.y - t.y0) : -1;
      const b = i >= 0 ? t.buildings![i] : null;
      const life = this.life.get(t.key);
      let inside: number | null = null;
      if (life && i >= 0) {
        inside = 0;
        for (const [bi, n] of life.inside)
          if (bi === i) {
            inside = n;
            break;
          }
      }
      const park = !b && this.layers.zoning ? parkAt(t, w.x - t.x0, w.y - t.y0) : null;
      this.hoverBuilding = b && life ? { key: t.key, i } : null;
      return b
        ? `Building ${i} · ${describe(b)}${inside === null ? '' : ` · ${inside.toLocaleString()} inside`} · ${t.name}`
        : park
          ? `${PARK.label} · ${Math.round(parkArea(park) * 16).toLocaleString()} m² · ${t.name}`
          : t.name;
    }
    return null;
  }

  private hover(px: number, py: number, tapped = false): void {
    const now = performance.now();
    if (!tapped && now - this.lastHover < 50) return;
    this.lastHover = now;
    const p = this.playerAt(px, py, tapped ? 22 : 12);
    if (p) {
      this.onHover({
        x: px,
        y: py,
        text: `${p.name} · ${doing(p)} · ${p.town}${p.host ? ' · runs its traffic' : ''}`,
      });
      return;
    }
    const e = this.entityAt(px, py, tapped ? 16 : 8);
    this.onHoverEntity(e ? { ...e, x: px, y: py } : null);
    if (e) {
      const r = this.world.roomByKey(e.key);
      const l = e.kind === 'car' ? r?.cars : r?.people;
      if (r && l) {
        const s = l.ts[e.slot];
        const text = e.kind === 'car' ? `Car · ${s < STOPPED ? 'stopped' : `${Math.round(s * KMH)} km/h`} · ${r.meta.name}` : `Townsperson · ${s < 0.1 ? 'standing' : 'walking'} · ${r.meta.name}`;
        this.onHover({ x: px, y: py, text });
        return;
      }
    }
    const text = this.pickBuilding(px, py);
    this.onHover(text ? { x: px, y: py, text } : null);
  }

  // --- Each frame ----------------------------------------------------------------------------------------------

  private readonly frame = (now: number) => {
    this.raf = requestAnimationFrame(this.frame);
    this.frameAt(now);
  };

  /** Everything moved on to `now`, and drawn. */
  frameAt(now: number): void {
    const t0 = performance.now();
    this.world.step(now);
    const g = this.game;
    if (g) {
      const dt = this.lastStep ? Math.min(0.1, (now - this.lastStep) / 1000) : 0;
      this.lastStep = now;
      ENV.uTime.value = now / 1000;
      g.step(now, dt);
      this.stepDt = dt;
      this.stepAt = now / 1000;
      this.aimPlay(g);
      this.crowd?.begin();
      this.placeAvatar(g);
      this.draw();
      this.govern(now, performance.now() - t0);
      return;
    }
    if (this.following) {
      const p = this.world.followed(this.following, this.followingCharacter);
      if (p && p.sid !== this.following) {
        this.following = p.sid;
        this.selected = p.sid;
        this.onFollowMoved(p.sid);
      }
      if (p && p.seen) {
        this.cam.cx = p.x;
        this.cam.cy = p.y;
      }
    } else if (this.followingFocus) {
      const at = this.focusAt();
      if (at) {
        this.cam.cx = at.x;
        this.cam.cy = at.y;
      }
    }
    this.updateCamera();
    this.draw();
    const cpu = performance.now() - t0;
    this.govern(now, cpu);
  }

  /** Keep to the frame: a slow GPU gets fewer pixels to fill, a quick one gets them back. */
  private govern(now: number, cpu: number): void {
    const dt = this.last ? now - this.last : 16.7;
    this.last = now;
    this.emaCpu += (cpu - this.emaCpu) * 0.05;
    if (dt < 250) {
      this.emaFrame += (dt - this.emaFrame) * 0.08;
      if (dt > 20) this.slowCount++;
      // A frame well over 60 Hz's 16.7 ms, held for half a second: fewer pixels. Steadily under it for three seconds
      // (and with the GPU clearly idle part of the frame): one step back up.
      if (this.emaFrame > 18.5) {
        this.overBudget++;
        this.underBudget = 0;
      } else if (this.emaFrame < 17.2) {
        this.underBudget++;
        this.overBudget = 0;
      }
      // (?quality=0–2 pins it: for looking at, or a test.)
      const street = this.game && !PINNED_QUALITY ? this.street : null;
      if (this.overBudget > 30 && this.dprStep > 0) {
        this.dprStep--;
        this.applyDpr();
        this.overBudget = 0;
        this.underBudget = -240; // give it a while before trying higher again
      } else if (this.overBudget > 30 && street && street.quality > 0) {
        // Already at the fewest pixels: less of the street (nearer, in a thicker haze).
        this.setStreetQuality(street.quality - 1);
        this.overBudget = 0;
        this.underBudget = -240;
      } else if (this.underBudget > 180 && street && street.quality < 2) {
        this.setStreetQuality(street.quality + 1);
        this.underBudget = -300;
      } else if (this.underBudget > 180 && this.dprStep < this.maxDprStep) {
        this.dprStep++;
        this.applyDpr();
        this.underBudget = -300;
      }
    }
    this.fpsCount++;
    if (now - this.fpsAt >= 1000) {
      this.perf.fps = Math.round((this.fpsCount * 1000) / (now - this.fpsAt));
      this.perf.slow = this.slowCount;
      this.fpsCount = 0;
      this.slowCount = 0;
      this.fpsAt = now;
    }
    this.perf.cpuMs = this.emaCpu;
    this.perf.frameMs = this.emaFrame;
  }

  private focusAt(): { x: number; y: number; live: boolean } | null {
    const f = this.focused;
    if (!f) return null;
    const room = this.world.roomByKey(f.town);
    if (!room) return null;
    const layer = f.drawn === 'car' ? room.cars : f.drawn === 'person' ? room.people : null;
    if (layer && f.slot >= 0 && f.slot < layer.n && layer.shown[f.slot]) return { x: layer.x[f.slot], y: layer.y[f.slot], live: true };
    return {
      x: room.meta.ox + f.at[0],
      y: room.meta.oy + f.at[1],
      live: false,
    };
  }

  private draw(): void {
    const L = this.layers;
    const play = !!this.game;
    const scale = play ? 10 : this.cam.scale;
    const camera = play ? this.pcam : this.camera;
    this.still.roads.visible = L.roads;
    for (const o of this.still.zoning) o.visible = L.zoning;
    const dim = !play && L.reach && this.world.players().length > 0;

    this.folkN = 0;
    if (play) {
      const b = this.game!.body;
      if (b.mode === 'foot') this.addFolk(b.x, b.y);
    }
    this.fillEntities(dim);
    this.fillSignals(scale);
    this.fillTrains();
    this.wayMarks.update(play && this.street ? this.game : null);
    this.fillIndoors();
    this.fillPlayers(scale);
    if (play) this.street?.doors(this.folk, this.folkN, this.eyeAt.x, this.eyeAt.y, Math.min(0.1, this.stepDt));
    if (play) this.crowd?.end();
    if (this.congestionMesh) this.congestionMesh.visible = !play;
    if (play) {
      // The map's marks that aren't things in the street: the lamp housings (the signals stand on posts), people indoors.
      this.housings.mesh.visible = false;
      this.indoors.mesh.visible = false;
    }

    const r = this.renderer;
    r.info.reset();
    r.setRenderTarget(null);
    r.clear(true, true, false);
    camera.layers.set(0);
    if (play && this.street) {
      // The backdrop first, then the street over it (its own depth).
      const bc = this.backCam;
      bc.position.copy(this.pcam.position);
      bc.quaternion.copy(this.pcam.quaternion);
      if (bc.fov !== this.pcam.fov || bc.aspect !== this.pcam.aspect) {
        bc.fov = this.pcam.fov;
        bc.aspect = this.pcam.aspect;
        bc.updateProjectionMatrix();
      }
      bc.updateMatrixWorld();
      r.render(this.backScene, bc);
      r.clearDepth();
    }
    r.render(this.stillScene, camera);
    if (!play && L.trails && (L.cars || L.people)) this.drawTrails();
    else if (this.trailKey) this.trailKey = '';
    r.render(this.dynScene, camera);
    this.perf.drawCalls = r.info.render.calls;
    this.perf.triangles = r.info.render.triangles;
    this.perf.instances = this.cars.count + this.people.count + this.carsFar.count + this.peopleFar.count + (play && this.crowd ? this.crowd.drawn : 0);

    if (play) this.drawPlayMarks();
    else {
      this.drawLabels();
      this.drawMarks();
    }
  }

  /** Playing: the names of the players near, over their heads. */
  private drawPlayMarks(): void {
    const ctx = this.markCtx;
    const dpr = this.textDpr;
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, this.marks.width, this.marks.height);
    this.marksDirty = true;
    if (!this.layers.players || !this.layers.names) return;
    const g = this.game!;
    const e = this.vp;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.font = '600 12px system-ui, sans-serif';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'bottom';
    ctx.lineWidth = 3;
    ctx.strokeStyle = '#05080b';
    ctx.fillStyle = '#ffffff';
    for (const p of this.world.players()) {
      if (!p.seen || p.id === g.character.id) continue;
      if (Math.hypot(p.x - g.body.x, p.y - g.body.y) > 80) continue;
      const x = p.x, y = p.y, h = Math.max(0, p.z) + 0.75;
      const w = e[3] * x + e[7] * h + e[11] * y + e[15];
      if (w <= 0.5) continue; // behind the camera
      const sx = (((e[0] * x + e[4] * h + e[8] * y + e[12]) / w + 1) / 2) * this.width;
      const sy = ((1 - (e[1] * x + e[5] * h + e[9] * y + e[13]) / w) / 2) * this.height;
      ctx.strokeText(p.name, sx, sy);
      ctx.fillText(p.name, sx, sy);
    }
  }

  private fillEntities(dim: boolean): void {
    const v = this.view;
    const L = this.layers;
    const tables = this.hidden.size ? this.hiddenTables() : null;
    this.cars.begin();
    this.people.begin();
    this.carsFar.begin();
    this.peopleFar.begin();
    for (const r of this.world.order) {
      const kinds = tables ? this.life.get(r.meta.key)?.kinds : undefined;
      if (this.game) {
        if (L.cars) this.fillStreet(this.cars, this.carsFar, r.cars, false, 45, kinds?.cars, tables?.car);
        if (L.people) this.fillStreet(this.people, this.peopleFar, r.people, true, 30, kinds?.people, tables?.person);
        continue;
      }
      if (L.cars) this.fillLayer(this.cars, r.cars, false, dim, v, kinds?.cars, tables?.car);
      if (L.people) this.fillLayer(this.people, r.people, true, dim, v, kinds?.people, tables?.person);
    }
    this.cars.end();
    this.people.end();
    this.carsFar.end();
    this.peopleFar.end();
  }

  /**
   * Playing: one room's cars or people, near ones (within `near` tiles of the camera) in their full models, the rest
   * in their light ones, out to the haze; none behind the camera. Each its own colours (from its slot), a person's
   * legs going if they walk, a car's tail lamps lit when it's stopped.
   */
  private fillStreet(out: InstancedLayer, far: InstancedLayer, l: Layer, people: boolean, near: number, kinds: string | undefined, hiddenTable: Uint8Array | undefined): void {
    const n = l.n;
    if (n === 0) return;
    const { x, y, h, ts, shown } = l;
    const kn = kinds && hiddenTable ? kinds.length : 0;
    const e = this.eyeAt;
    const reach = this.view.x1 - (this.view.x0 + this.view.x1) / 2;
    const r2 = reach * reach, n2 = near * near;
    const crowd = people ? this.crowd : null;
    const now = this.stepAt;
    const seed = l.x.length;
    for (let i = 0; i < n; i++) {
      if (!shown[i]) continue;
      const dx = x[i] - e.x, dy = y[i] - e.y;
      const dd = dx * dx + dy * dy;
      if (dd > r2 || dx * e.fx + dy * e.fy < -3) continue;
      if (i < kn && hiddenTable![kinds!.charCodeAt(i) & 127] === 1) continue;
      let turn = people ? Math.PI / 2 - h[i] : h[i];
      let word: number;
      if (people) {
        if (dd < 900) this.addFolk(x[i], y[i]);
        word = i;
        if (ts[i] > 0.05 && dd < n2) turn += 100;
      } else word = i * 2 + (ts[i] < SPEEDS[0].under ? 1 : 0);
      if (people && crowd && dd < n2) {
        // Near: one of the game's people (the same one for this slot), moving as they go.
        let gs = this.townGaits.get(l);
        if (!gs) this.townGaits.set(l, (gs = { gaits: [], at: new Float64Array(0) }));
        if (gs.at.length < n) {
          const at = new Float64Array(Math.max(n, gs.at.length * 2));
          at.set(gs.at);
          gs.at = at;
        }
        const gait = gs.gaits[i] ?? (gs.gaits[i] = new Gait());
        const dt = gs.at[i] > 0 ? Math.min(0.1, now - gs.at[i]) : 0;
        gs.at[i] = now;
        const out3 = gait.update(dt, ts[i], 0, false, 0, crowd.durations);
        crowd.push((Math.imul(i + seed, 2654435761) >>> 0) % crowd.count, x[i], y[i], Math.PI / 2 - h[i], 0, out3);
        continue;
      }
      (dd < n2 ? out : far).push(x[i], y[i], turn, word);
    }
  }

  /** One room's cars or people into an instance buffer: only those shown, in view, and of kinds not hidden. */
  private fillLayer(out: InstancedLayer, l: Layer, people: boolean, dim: boolean, v: { x0: number; y0: number; x1: number; y1: number }, kinds: string | undefined, hiddenTable: Uint8Array | undefined): void {
    const n = l.n;
    if (n === 0) return;
    out.reserve(n);
    const d = out.buffer;
    let o = out.count * 4;
    const { x, y, h, ts, shown, near } = l;
    const kn = kinds && hiddenTable ? kinds.length : 0;
    for (let i = 0; i < n; i++) {
      if (!shown[i]) continue;
      const px = x[i], py = y[i];
      if (px < v.x0 || px > v.x1 || py < v.y0 || py > v.y1) continue;
      if (i < kn && hiddenTable![kinds!.charCodeAt(i) & 127] === 1) continue;
      let word: number;
      const turn = people ? Math.PI / 2 - h[i] : h[i];
      if (people) word = 0;
      else {
        const s = ts[i];
        word = s < SPEEDS[0].under ? 0 : s < SPEEDS[1].under ? 1 : s < SPEEDS[2].under ? 2 : 3;
      }
      if (dim && near[i] !== 1) word += 16;
      d[o] = px;
      d[o + 1] = py;
      // A person's heading faces (sin h, cos h): as the car convention, π/2 − h.
      d[o + 2] = turn;
      d[o + 3] = word;
      o += 4;
    }
    out.count = o / 4;
  }

  private fillSignals(scale: number): void {
    const L = this.layers;
    const v = this.view;
    this.housings.begin();
    for (const l of this.lamps) l.begin();
    for (const l of this.stopSigns) l.begin();
    if (scale >= SIGNALS_FROM) {
      if (L.signals)
        for (const [key, { s, skew }] of this.signals) {
          const room = this.world.roomByKey(key);
          if (!room) continue;
          const now = Date.now() + skew;
          for (const light of s.lights)
            for (const [lx, ly, stage] of light.lamps) {
              const x = room.meta.ox + lx, y = room.meta.oy + ly;
              if (x < v.x0 || x > v.x1 || y < v.y0 || y > v.y1) continue;
              this.housings.push(x, y, 0.33, H.lamp);
              this.lamps[lampColor(light, stage, now, s.stageMs)].push(x, y, 0.22, H.lamp + 0.005);
            }
        }
      if (L.stops)
        for (const [key, stops] of this.stops) {
          const room = this.world.roomByKey(key);
          if (!room) continue;
          for (const [sx, sy, a] of stops) {
            const x = room.meta.ox + sx, y = room.meta.oy + sy;
            if (x < v.x0 || x > v.x1 || y < v.y0 || y > v.y1) continue;
            this.stopSigns[a ? 1 : 0].push(x, y, 0.3, H.lamp);
          }
        }
    }
    this.housings.end();
    for (const l of this.lamps) l.end();
    for (const l of this.stopSigns) l.end();
  }

  /** A line's trains, laid out as the game lays them (built once a line). */
  private lineOf(rail: RailMap): Trains {
    if (this.game?.trains?.rail === rail) return this.game.trains;
    let t = this.lines.get(rail);
    if (!t) this.lines.set(rail, (t = new Trains(rail)));
    return t;
  }

  private fillTrains(): void {
    this.trains.begin();
    this.trainsOpen.begin();
    const now = Date.now();
    const g = this.game;
    const mine = g && g.body.mode === 'train' && g.aboard && g.trains ? g.aboard.k : -1;
    this.still.rails.forEach(({ rail }, line) => {
      const T = this.lineOf(rail);
      const own = mine >= 0 && T === g?.trains;
      rail.trains.forEach((_t, k) => {
        // Each carriage on its own track, the chord between its bogies (Timetable.CarPose); yours open-topped.
        const into = own && k === mine && this.street ? this.trainsOpen : this.trains;
        for (let c = 0; c < CARS; c++) {
          const p = T.carPose(k, now, c);
          if (!p) return;
          into.push(p.x, p.y, Math.atan2(p.fy, p.fx), line * 2 + (k % 2));
        }
      });
    });
    this.trains.end();
    this.trainsOpen.end();
  }

  private fillIndoors(): void {
    if (this.indoorsVersion === this.lifeVersion) {
      this.indoors.mesh.visible = this.layers.zoning && this.indoors.count > 0;
      return;
    }
    this.indoorsVersion = this.lifeVersion;
    this.indoors.begin();
    for (const t of this.map.towns) {
      const life = this.life.get(t.key);
      const roofs = this.still.roofs.get(t.key);
      if (!life || !t.buildings) continue;
      for (const [i, n] of life.inside) {
        const b = t.buildings[i];
        if (!b) continue;
        this.indoors.push(t.x0 + (b[1] + b[3]) / 2, t.y0 + (b[2] + b[4]) / 2, indoorRadius(n), (roofs?.[i] ?? 0) + 0.03);
      }
    }
    this.indoors.end();
    this.indoors.mesh.visible = this.layers.zoning && this.indoors.count > 0;
  }

  private readonly m4 = new THREE.Matrix4();
  private readonly color = new THREE.Color();

  private fillPlayers(scale: number): void {
    let pillars = 0, boxes = 0;
    this.others.begin();
    this.othersCars.begin();
    if (this.layers.players) {
      const play = this.game;
      const R = play ? 0.11 : Math.max(0.5, 5.5 / scale);
      const tall = play ? 0.45 : Math.max(1.6, 10 / scale);
      for (const p of this.world.players()) {
        if (!p.seen) continue;
        if (play && p.id === play.character.id) continue; // drawn as themselves
        const v = this.view;
        if (p.x < v.x0 - REACH || p.x > v.x1 + REACH || p.y < v.y0 - REACH || p.y > v.y1 + REACH) continue;
        const driving = p.car > 0;
        if (play) {
          // As they look: walking or driving, in their own colour.
          let turn = Math.PI / 2 - p.yaw;
          // Aboard a train (in our room, where we have their tag): where our copy of their train has them, on its floor.
          const on = play.aboardOf(p.sid, Date.now());
          let px = p.x, py = p.y, pz = p.z;
          if (on) {
            px = on.x;
            py = on.y;
            pz = ABOARD_LIFT;
            if (p.anim === 0) turn = Math.PI / 2 - on.yaw;
          }
          if (driving) this.othersCars.push(p.x, p.y, turn, p.rgb);
          else if (!p.ride) {
            if (!on) this.addFolk(px, py);
            const crowd = this.crowd;
            if (crowd) {
              // Their own character; how fast they go from what they're doing (as the game guesses a remote's pace).
              let st = this.playerGaits.get(p.sid);
              if (!st) this.playerGaits.set(p.sid, (st = { gait: new Gait(), at: 0, z: p.z, yaw: p.yaw }));
              const now = this.stepAt;
              const dt = st.at > 0 ? Math.min(0.1, now - st.at) : 0;
              const rise = dt > 0 ? (p.z - st.z) / dt : 0;
              let dy = p.yaw - st.yaw;
              dy = Math.atan2(Math.sin(dy), Math.cos(dy));
              st.at = now;
              st.z = p.z;
              st.yaw = p.yaw;
              const pace = p.anim === 2 ? 4 : p.anim === 1 ? 2 : 0;
              const out3 = st.gait.update(dt, pace, dt > 0 ? -dy / dt : 0, !on && p.z > 0.01, on ? 0 : rise, crowd.durations);
              crowd.push(Math.max(0, crowd.indexOf(p.look)), px, py, turn, Math.max(0, pz) + this.groundAt(px, py), out3);
            } else this.others.push(px, py, turn + (p.anim >= 1 && p.anim < 3 ? 100 : 0), p.rgb);
          }
          continue;
        }
        const mesh = driving ? this.playerBoxes : this.playerPillars;
        const i = driving ? boxes++ : pillars++;
        if (i >= 64) continue;
        if (play && driving) this.m4.makeScale(0.5, 0.35, 0.26).setPosition(p.x, 0, p.y);
        else this.m4.makeScale(R, tall, R).setPosition(p.x, Math.max(0, p.z), p.y);
        mesh.setMatrixAt(i, this.m4);
        mesh.setColorAt(i, this.color.setHex(p.rgb));
      }
    }
    for (const [m, n] of [
      [this.playerPillars, pillars],
      [this.playerBoxes, boxes],
    ] as const) {
      m.count = Math.min(64, n);
      m.visible = n > 0;
      m.instanceMatrix.needsUpdate = true;
      if (m.instanceColor) m.instanceColor.needsUpdate = true;
    }
    this.others.end();
    this.othersCars.end();
  }

  private drawTrails(): void {
    const r = this.renderer;
    const key = this.camKey;
    r.setRenderTarget(this.trailRT);
    if (key !== this.trailKey) {
      r.setClearColor(0x000000, 0);
      r.clear(true, false, false);
      r.setClearColor(COLORS.background, 1);
      this.trailKey = key;
    }
    r.render(this.fadeScene, this.quadCam);
    this.camera.layers.set(1);
    this.carMat.uniforms.uTrail.value = 1;
    this.personMat.uniforms.uTrail.value = 1;
    const car = this.color.set('#38bdf8'), person = new THREE.Color(PERSON);
    (this.carMat.uniforms.uTrailColor.value as THREE.Vector4).set(car.r, car.g, car.b, 0.5);
    (this.personMat.uniforms.uTrailColor.value as THREE.Vector4).set(person.r, person.g, person.b, 0.35);
    this.carMat.transparent = this.personMat.transparent = true;
    r.render(this.dynScene, this.camera);
    this.carMat.transparent = this.personMat.transparent = false;
    this.carMat.uniforms.uTrail.value = 0;
    this.personMat.uniforms.uTrail.value = 0;
    this.camera.layers.set(0);
    r.setRenderTarget(null);
    r.render(this.trailQuadScene, this.quadCam);
  }

  // --- Text and marks over the map ----------------------------------------------------------------------------

  /** Town and street names, park words, congestion numbers: redrawn only when the view or what's shown changes. */
  private drawLabels(): void {
    const L = this.layers;
    const key = `${this.camKey},${L.names},${L.roads},${L.zoning},${this.congestionVersion}`;
    if (key === this.labelKey) return;
    this.labelKey = key;
    const ctx = this.labelCtx;
    const dpr = this.textDpr;
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, this.labels.width, this.labels.height);
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.lineJoin = 'round';
    const W = this.width, Hh = this.height;
    const scale = this.cam.scale;

    if (L.zoning)
      for (const m of this.still.parkMarks) {
        if (m.across * scale < PARK_WORD) continue;
        const s = this.toScreen(m.x, m.y);
        if (s.x < -40 || s.y < -20 || s.x > W + 40 || s.y > Hh + 20) continue;
        ctx.font = '600 11px system-ui, sans-serif';
        ctx.textAlign = 'center';
        ctx.textBaseline = 'top';
        ctx.lineWidth = 3;
        ctx.strokeStyle = 'rgba(11, 15, 20, 0.8)';
        ctx.strokeText(PARK.label, s.x, s.y + 8);
        ctx.fillStyle = PARK.edge;
        ctx.fillText(PARK.label, s.x, s.y + 8);
      }

    if (L.names && L.roads && scale >= STREET_NAMES) {
      const labels = this.still.labels;
      if (this.labelWidths.length !== labels.length) {
        this.labelWidths = new Float32Array(labels.length);
        labels.forEach((l, i) => {
          ctx.font = l.kind === 0 ? '600 12px system-ui, sans-serif' : '500 11px system-ui, sans-serif';
          this.labelWidths[i] = ctx.measureText(l.name).width;
        });
      }
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';
      const taken: number[] = [];
      for (let i = 0; i < labels.length; i++) {
        const l = labels[i];
        const s = this.toScreen(l.x, l.y);
        if (s.x < -100 || s.y < -20 || s.x > W + 100 || s.y > Hh + 20) continue;
        // Its stretch on screen: how long, and at what angle (the view may be turned and tilted).
        const ax = l.x - (Math.cos(l.angle) * l.length) / 2, ay = l.y - (Math.sin(l.angle) * l.length) / 2;
        const bx = l.x + (Math.cos(l.angle) * l.length) / 2, by = l.y + (Math.sin(l.angle) * l.length) / 2;
        const sa = this.toScreen(ax, ay), sb = this.toScreen(bx, by);
        const w = this.labelWidths[i];
        if (w + 8 > Math.hypot(sb.x - sa.x, sb.y - sa.y)) continue;
        let angle = Math.atan2(sb.y - sa.y, sb.x - sa.x);
        if (angle > Math.PI / 2) angle -= Math.PI;
        else if (angle < -Math.PI / 2) angle += Math.PI;
        const hw = (Math.abs(Math.cos(angle)) * w + Math.abs(Math.sin(angle)) * 12) / 2 + 2;
        const hh = (Math.abs(Math.sin(angle)) * w + Math.abs(Math.cos(angle)) * 12) / 2 + 2;
        const x0 = s.x - hw, y0 = s.y - hh, x1 = s.x + hw, y1 = s.y + hh;
        let clash = false;
        for (let k = 0; k < taken.length; k += 4)
          if (taken[k] < x1 && x0 < taken[k + 2] && taken[k + 1] < y1 && y0 < taken[k + 3]) {
            clash = true;
            break;
          }
        if (clash) continue;
        taken.push(x0, y0, x1, y1);
        ctx.font = l.kind === 0 ? '600 12px system-ui, sans-serif' : '500 11px system-ui, sans-serif';
        ctx.setTransform(dpr * Math.cos(angle), dpr * Math.sin(angle), -dpr * Math.sin(angle), dpr * Math.cos(angle), s.x * dpr, s.y * dpr);
        ctx.lineWidth = 3;
        ctx.strokeStyle = COLORS.background;
        ctx.strokeText(l.name, 0, 0);
        ctx.fillStyle = l.kind === 0 ? '#c9d4df' : '#9fb0c0';
        ctx.fillText(l.name, 0, 0);
      }
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    }

    if (L.names) {
      ctx.font = '600 12px system-ui, sans-serif';
      ctx.textAlign = 'center';
      ctx.textBaseline = 'bottom';
      ctx.fillStyle = '#8193a6';
      for (const t of this.map.towns) {
        const s = this.toScreen(t.x0 + t.width / 2, t.y0);
        ctx.fillText(t.name, s.x, s.y - 4);
      }
    }

    const c = this.congested;
    const t = c && this.map.towns.find((x) => x.key === c.key);
    if (c && t) {
      ctx.font = 'bold 9px system-ui, sans-serif';
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';
      c.streets.forEach((s, n) => {
        if (s.points.length < 2) return;
        const m = Math.floor(s.points.length / 4) * 2;
        const p = this.toScreen(t.x0 + s.points[m], t.y0 + s.points[m + 1]);
        const r = Math.max(7, 0.6 * scale);
        ctx.fillStyle = CONGESTED;
        ctx.beginPath();
        ctx.arc(p.x, p.y, r, 0, Math.PI * 2);
        ctx.fill();
        ctx.fillStyle = '#ffffff';
        ctx.fillText(String(n + 1), p.x, p.y);
      });
    }
  }

  /** Players' rings and names, the focus and its way ahead, the trains' names: each frame, while there are any. */
  private drawMarks(): void {
    const ctx = this.markCtx;
    const dpr = this.textDpr;
    const players = this.layers.players ? this.world.players().filter((p) => p.seen) : [];
    const f = this.focused;
    const at = f ? this.focusAt() : null;
    const trains = this.layers.names && this.still.rails.some((r) => r.rail.trains.length > 0);
    if (!players.length && !at && !trains) {
      if (this.marksDirty) {
        ctx.setTransform(1, 0, 0, 1, 0, 0);
        ctx.clearRect(0, 0, this.marks.width, this.marks.height);
        this.marksDirty = false;
      }
      return;
    }
    this.marksDirty = true;
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, this.marks.width, this.marks.height);
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    const scale = this.cam.scale;

    if (trains) {
      ctx.font = '11px sans-serif';
      ctx.textAlign = 'left';
      ctx.textBaseline = 'alphabetic';
      ctx.fillStyle = '#f4efe4';
      const now = Date.now();
      for (const { rail } of this.still.rails)
        for (let k = 0; k < rail.trains.length; k++) {
          const t = rail.trains[k];
          const c = this.lineOf(rail).carPose(k, now, CARS - 1);
          if (!c) continue;
          const p = this.toScreen(c.x, c.y);
          if (p.x < -50 || p.y < -20 || p.x > this.width + 50 || p.y > this.height + 20) continue;
          ctx.fillText(t.name, p.x + 6, p.y - 6);
        }
    }

    if (f && at) {
      const room = this.world.roomByKey(f.town);
      const ox = room ? room.meta.ox : 0, oy = room ? room.meta.oy : 0;
      const here = this.toScreen(at.x, at.y);
      if (f.path.length > 1) {
        let from = 0, best = Infinity;
        for (let i = 0; i < Math.min(f.path.length, 40); i++) {
          const d = (f.path[i][0] + ox - at.x) ** 2 + (f.path[i][1] + oy - at.y) ** 2;
          if (d < best) {
            best = d;
            from = i;
          }
        }
        ctx.strokeStyle = FOCUS;
        ctx.globalAlpha = 0.85;
        ctx.lineWidth = 3;
        ctx.setLineDash([6, 4]);
        ctx.beginPath();
        ctx.moveTo(here.x, here.y);
        for (let i = from + 1; i < f.path.length; i++) {
          const p = this.toScreen(f.path[i][0] + ox, f.path[i][1] + oy);
          ctx.lineTo(p.x, p.y);
        }
        ctx.stroke();
        ctx.setLineDash([]);
        ctx.globalAlpha = 1;
      }
      if (f.dest) {
        const p = this.toScreen(f.dest[0] + ox, f.dest[1] + oy);
        const s = Math.max(6, 0.5 * scale);
        ctx.strokeStyle = FOCUS;
        ctx.lineWidth = 2.5;
        ctx.beginPath();
        ctx.moveTo(p.x - s, p.y - s);
        ctx.lineTo(p.x + s, p.y + s);
        ctx.moveTo(p.x + s, p.y - s);
        ctx.lineTo(p.x - s, p.y + s);
        ctx.stroke();
      }
      const R = Math.max(10, 1.2 * scale);
      ctx.strokeStyle = '#ffffff';
      ctx.lineWidth = 2.5;
      ctx.setLineDash(at.live ? [] : [3, 3]);
      ctx.beginPath();
      ctx.arc(here.x, here.y, R, 0, Math.PI * 2);
      ctx.stroke();
      ctx.strokeStyle = FOCUS;
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.arc(here.x, here.y, R + 3, 0, Math.PI * 2);
      ctx.stroke();
      ctx.setLineDash([]);
    }

    if (players.length) {
      const pos = players.map((p) => this.toScreen(p.x, p.y, Math.max(0, p.z)));
      if (this.layers.reach) {
        ctx.lineWidth = 1;
        ctx.setLineDash([3, 3]);
        players.forEach((p, i) => {
          ctx.strokeStyle = p.color;
          ctx.globalAlpha = 0.45;
          ctx.beginPath();
          // The reach is a circle on the ground: on a tilted view, an ellipse.
          for (let k = 0; k <= 32; k++) {
            const a = (k / 32) * Math.PI * 2;
            const s = this.toScreen(p.x + Math.cos(a) * REACH, p.y + Math.sin(a) * REACH);
            if (k === 0) ctx.moveTo(s.x, s.y);
            else ctx.lineTo(s.x, s.y);
          }
          ctx.stroke();
          void i;
        });
        ctx.setLineDash([]);
        ctx.globalAlpha = 0.5;
        ctx.strokeStyle = '#ffffff';
        ctx.lineWidth = 1.2;
        ctx.beginPath();
        players.forEach((p, i) => {
          for (const q of p.nearPlayers) {
            if (q.sid < p.sid || q.ride === p || p.ride === q) continue;
            const j = players.indexOf(q);
            if (j < 0) continue;
            ctx.moveTo(pos[i].x, pos[i].y);
            ctx.lineTo(pos[j].x, pos[j].y);
          }
        });
        ctx.stroke();
        ctx.globalAlpha = 1;
      }
      ctx.lineWidth = 2.5;
      ctx.strokeStyle = '#ffd166';
      ctx.beginPath();
      players.forEach((p, i) => {
        if (!p.ride || !p.ride.seen) return;
        const s = this.toScreen(p.ride.x, p.ride.y, Math.max(0, p.ride.z));
        ctx.moveTo(pos[i].x, pos[i].y);
        ctx.lineTo(s.x, s.y);
      });
      ctx.stroke();
      const R = 5.5;
      players.forEach((p, i) => {
        const s = pos[i];
        // Their heading (0 faces south, +y), a stroke from them the way they face.
        const ahead = this.toScreen(p.x + Math.sin(p.yaw) * 2, p.y + Math.cos(p.yaw) * 2, Math.max(0, p.z));
        const len = Math.hypot(ahead.x - s.x, ahead.y - s.y) || 1;
        ctx.strokeStyle = p.color;
        ctx.lineWidth = 2;
        ctx.beginPath();
        ctx.moveTo(s.x, s.y);
        ctx.lineTo(s.x + ((ahead.x - s.x) / len) * R * 2.2, s.y + ((ahead.y - s.y) / len) * R * 2.2);
        ctx.stroke();
        if (p.host) {
          ctx.strokeStyle = '#ffffff';
          ctx.lineWidth = 1;
          ctx.beginPath();
          ctx.arc(s.x, s.y, R + 3, 0, Math.PI * 2);
          ctx.stroke();
        }
        if (p.sid === this.selected) {
          ctx.strokeStyle = '#ffffff';
          ctx.lineWidth = 2;
          ctx.beginPath();
          ctx.arc(s.x, s.y, R + 7, 0, Math.PI * 2);
          ctx.stroke();
        }
      });
      if (this.layers.names) {
        ctx.font = '600 12px system-ui, sans-serif';
        ctx.textAlign = 'left';
        ctx.textBaseline = 'middle';
        ctx.lineWidth = 3;
        ctx.strokeStyle = '#05080b';
        ctx.fillStyle = '#ffffff';
        players.forEach((p, i) => {
          ctx.strokeText(p.name, pos[i].x + 10, pos[i].y);
          ctx.fillText(p.name, pos[i].x + 10, pos[i].y);
        });
      }
    }
  }
}

function mergeBoxes(parts: THREE.BufferGeometry[]): THREE.BufferGeometry {
  const pos: number[] = [], nrm: number[] = [], idx: number[] = [];
  for (const g of parts) {
    const base = pos.length / 3;
    pos.push(...(g.attributes.position.array as Float32Array));
    nrm.push(...(g.attributes.normal.array as Float32Array));
    const ia = g.index!.array;
    for (let k = 0; k < ia.length; k++) idx.push(base + ia[k]);
  }
  const out = new THREE.BufferGeometry();
  out.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  out.setAttribute('normal', new THREE.Float32BufferAttribute(nrm, 3));
  out.setIndex(idx);
  return out;
}

const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v));
