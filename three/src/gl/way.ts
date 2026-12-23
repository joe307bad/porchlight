// The way to your waypoint at street level (ExploreView's find path): a line of blue dots on the ground ahead of you,
// as far as FAR tiles along it, and a column of light standing on the spot itself so it can be seen from afar.
//
// The dots are one instanced mesh of flat discs, laid again only when the way changes or you've gone a few tiles
// along it (not every frame); the column is one mesh, moved when the waypoint is.

import * as THREE from 'three';
import type { Game } from '../play/game.ts';

/** Dots this far apart along the way (tiles), this far ahead at most, and how many that is. */
const EVERY = 0.9, FAR = 160, MAX = Math.ceil(FAR / EVERY) + 2;
/** Over the road's top (tiles), so it lies over every street and pavement. */
const LIFT = 0.06;

export class WayMarks {
  readonly group = new THREE.Group();
  private readonly dots: THREE.InstancedMesh;
  private readonly column: THREE.Mesh;
  private version = -1;
  private laidAt = { x: Infinity, y: Infinity };
  private readonly m = new THREE.Matrix4();

  constructor() {
    const disc = new THREE.CircleGeometry(0.075, 10).rotateX(-Math.PI / 2);
    const mat = new THREE.MeshBasicMaterial({ color: '#4f8dff', toneMapped: false, transparent: true, opacity: 0.95, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -4, polygonOffsetUnits: -4 });
    this.dots = new THREE.InstancedMesh(disc, mat, MAX);
    this.dots.count = 0;
    this.dots.frustumCulled = false;
    this.dots.renderOrder = 2;
    const col = new THREE.CylinderGeometry(0.35, 0.35, 14, 16, 1, true).translate(0, 7, 0);
    this.column = new THREE.Mesh(col, new THREE.MeshBasicMaterial({ color: '#5b9bff', toneMapped: false, transparent: true, opacity: 0.35, depthWrite: false, side: THREE.DoubleSide }));
    this.column.visible = false;
    this.group.add(this.dots, this.column);
  }

  update(game: Game | null): void {
    const way = game?.way, w = game?.waypoint;
    if (!game || !way || !w) {
      this.dots.count = 0;
      this.column.visible = false;
      this.version = -1;
      return;
    }
    this.column.visible = true;
    this.column.position.set(w.x, 0, w.y);
    const b = game.body;
    if (this.version === game.wayVersion && Math.hypot(b.x - this.laidAt.x, b.y - this.laidAt.y) < 3) return;
    this.version = game.wayVersion;
    this.laidAt = { x: b.x, y: b.y };
    // From the point you're past, every EVERY tiles along the way, for FAR tiles.
    const P = way.points, A = way.along;
    const n = P.length / 2;
    let i = Math.max(0, game.wayFrom);
    const start = A[i] + Math.max(0, Math.hypot(b.x - P[i * 2], b.y - P[i * 2 + 1]) - 1);
    let s = Math.ceil(start / EVERY) * EVERY;
    let count = 0;
    while (count < MAX && s < Math.min(way.length, start + FAR)) {
      while (i < n - 2 && A[i + 1] < s) i++;
      const seg = A[i + 1] - A[i];
      const f = seg > 0 ? (s - A[i]) / seg : 0;
      const x = P[i * 2] + (P[i * 2 + 2] - P[i * 2]) * f, y = P[i * 2 + 1] + (P[i * 2 + 3] - P[i * 2 + 1]) * f;
      this.m.makeTranslation(x, LIFT, y);
      this.dots.setMatrixAt(count++, this.m);
      s += EVERY;
    }
    this.dots.count = count;
    this.dots.instanceMatrix.needsUpdate = true;
  }

  dispose(): void {
    this.dots.geometry.dispose();
    (this.dots.material as THREE.Material).dispose();
    this.dots.dispose();
    this.column.geometry.dispose();
    (this.column.material as THREE.Material).dispose();
  }
}
