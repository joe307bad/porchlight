// The skate park (Explore/SkatePark.cs) drawn in the town: the plaza's
// concrete and the track's dirt on the yard's grass, every piece where the
// layout put it (Models/skatepark, drawn at scale 1: a unit's a tile, each
// model's origin the middle of its run-in edge), the fence round it, and its
// gate. The gate's shut, a solid like the fence, until you've unlocked wheels
// (the Drop in mission): then its leaves swing open and you can go in. Every
// town has its park from the start; it's only the gate that waits.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using UnityEngine;
using Rect = Porchlight.Explore.Rect;

namespace Porchlight.Rendering
{
    public sealed partial class TownWorld
    {
        static class SK
        {
            public const int concrete = 0xc9c8c2, dirt = 0xa47b52, edge = 0x8f8d86;
        }

        /// <summary>The town's skate park (null: none).</summary>
        public SkatePark skatePark;
        /// <summary>The park's gate: a solid while it's shut.</summary>
        Solids.Door skateGate;
        Transform gateLeafL, gateLeafR;
        float gateSwing, gateWant;

        /// <summary>Open (wheels unlocked) or shut, the skate park's gate; it swings there over a second.</summary>
        public void SetSkateGate(bool open)
        {
            if (skateGate == null) return;
            skateGate.open = open;
            gateWant = open ? 1 : 0;
        }

        /// <summary>The gate's leaves, a step nearer where they're going.</summary>
        public void SwingSkateGate(float dt)
        {
            if (gateLeafL == null || Mathf.Approximately(gateSwing, gateWant)) return;
            gateSwing = Mathf.MoveTowards(gateSwing, gateWant, dt);
            // Each swings in, about its hinge (glTF's x flip makes the left leaf turn the other way).
            float a = Mathf.SmoothStep(0, 1, gateSwing) * 100;
            gateLeafL.localRotation = Quaternion.Euler(0, -a, 0);
            gateLeafR.localRotation = Quaternion.Euler(0, a, 0);
        }

        /// <summary>A park piece at its origin (not centred on its bounds, as Props.Place would), facing `heading`.</summary>
        GameObject PlacePiece(string name, Vec2 at, double heading, double lift = 0)
        {
            var m = library.Get(name);
            var holder = new GameObject(m.name);
            holder.transform.SetParent(props, false);
            holder.transform.localPosition = Coords.Map(at.x, at.y, lift);
            holder.transform.localRotation = Coords.Yaw(heading);
            UnityEngine.Object.Instantiate(m.prefab, holder.transform, false);
            return holder;
        }

        void AddSkatePark()
        {
            var park = skatePark;
            if (park == null) return;
            var b = new MeshBuilder(palette);
            const double G = 0.004;
            void Flat(double x0, double y0, double x1, double y1, double h, int color) =>
                b.Quad(v3(x0, h, y0), v3(x1, h, y0), v3(x1, h, y1), v3(x0, h, y1), color);

            // The plaza's concrete, a darker kerb round it; the dirt under the track's straights; the track itself.
            Flat(park.plazaX0 - 0.06, park.plazaY0 - 0.06, park.plazaX1 + 0.06, park.plazaY1 + 0.06, G, SK.edge);
            Flat(park.plazaX0, park.plazaY0, park.plazaX1, park.plazaY1, G * 1.5, SK.concrete);
            foreach (var d in park.dirt) Flat(d[0], d[1], d[2], d[3], G, SK.dirt);
            double half = SkatePark.TRACK_WIDTH / 2;
            for (int i = 0; i < park.track.Count; i++)
            {
                var a = park.track[i];
                var c = park.track[(i + 1) % park.track.Count];
                double len = Numbers.Hypot(c.x - a.x, c.y - a.y);
                if (len < 1e-6) continue;
                double nx = -(c.y - a.y) / len * half, ny = (c.x - a.x) / len * half;
                b.Quad(v3(a.x + nx, G, a.y + ny), v3(c.x + nx, G, c.y + ny), v3(c.x - nx, G, c.y - ny), v3(a.x - nx, G, a.y - ny), SK.dirt);
            }
            b.Build("skatepark", still);

            // The pieces (the berms, start hill and all), the sign, the floodlights.
            foreach (var r in park.ramps)
            {
                if (r.kind == RampKind.Gate) continue;
                PlacePiece(Catalog.SkateParkModel(r.kind), r.at, r.Heading);
                // The grind rail's decor, but solid: you go round it.
                if (r.kind == RampKind.Rail || r.kind == RampKind.Sign || r.kind == RampKind.Floodlight)
                {
                    double s = r.kind == RampKind.Rail ? 0.05 : 0.06;
                    var p0 = r.kind == RampKind.Rail ? r.Map(0, 0) : r.at;
                    var p1 = r.kind == RampKind.Rail ? r.Map(0, 2.0) : r.at;
                    solids.Add(new Rect(Math.Min(p0.x, p1.x) - s, Math.Min(p0.y, p1.y) - s, Math.Max(p0.x, p1.x) + s, Math.Max(p0.y, p1.y) + s));
                }
            }

            // The fence along each run, a fence model a tile at a time, and a solid along it.
            var fence = library.Get("suburban/fence");
            double fsx = 1 / fence.size.x;
            const double ft = 0.04;
            foreach (var (a, c) in park.FenceRuns())
            {
                double len = Numbers.Hypot(c.x - a.x, c.y - a.y);
                if (len < 0.05) continue;
                double turn = DetMath.Atan2(c.x - a.x, c.y - a.y) - Math.PI / 2;
                int n = Math.Max(1, (int)Math.Round(len));
                for (int k = 0; k < n; k++)
                {
                    double t = (k + 0.5) / n;
                    Props.Place(fence, props, a.x + (c.x - a.x) * t, a.y + (c.y - a.y) * t, turn, fsx * len / n, 1.3, 1.3);
                }
                solids.Add(new Rect(Math.Min(a.x, c.x) - ft, Math.Min(a.y, c.y) - ft, Math.Max(a.x, c.x) + ft, Math.Max(a.y, c.y) + ft));
            }

            // The gate, facing out of the park, and the door that's shut until wheels are yours.
            var gate = PlacePiece(Catalog.SkateParkModel(RampKind.Gate), park.gate, DetMath.Atan2(park.outward.x, park.outward.y));
            foreach (var t in gate.GetComponentsInChildren<Transform>())
            {
                if (t.name == "leaf-l") gateLeafL = t;
                if (t.name == "leaf-r") gateLeafR = t;
            }
            double gw = SkatePark.GATE_WIDTH / 2;
            var across = new Vec2(-park.outward.y, park.outward.x);
            var e0 = new Vec2(park.gate.x + across.x * gw, park.gate.y + across.y * gw);
            var e1 = new Vec2(park.gate.x - across.x * gw, park.gate.y - across.y * gw);
            skateGate = solids.AddDoor(new Rect(Math.Min(e0.x, e1.x) - ft, Math.Min(e0.y, e1.y) - ft, Math.Max(e0.x, e1.x) + ft, Math.Max(e0.y, e1.y) + ft));
        }
    }
}
