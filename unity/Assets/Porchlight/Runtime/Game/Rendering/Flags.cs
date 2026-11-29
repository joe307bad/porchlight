// Flags that wave: a cloth hung from the top of a flagpole (the pole is a
// model, Tools~/streets/furniture.py), as a grid of little quads coloured
// through the town's palette in one of a few made-up town flags' designs, both
// faces. Each frame the town nearest you moves its flags' corners in a wave
// running out from the pole, growing towards the fly end, each flag on its own
// beat. A town has a few dozen at most, each a few hundred corners: cheap to
// move on the CPU, and no shader of our own.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Porchlight.Rendering
{
    public sealed class FlagCloth
    {
        public Mesh mesh;
        public Transform transform;
        /// <summary>Each corner at rest (x out from the pole, y down from its top, z 0), and how far out it is (0 at the pole, 1 at the fly).</summary>
        public Vector3[] rest;
        public float[] reach;
        public Vector3[] now;
        public float phase, length;
    }

    public static class Flags
    {
        /// <summary>How many quads along a flag and down it.</summary>
        const int ALONG = 10, DOWN = 6;

        /// <summary>The designs: each a colour for a point (u along from the pole, v down from the top, both 0..1).</summary>
        static readonly Func<double, double, int>[] DESIGNS =
        {
            // Three bands across: red, cream, blue.
            (u, v) => v < 1 / 3.0 ? 0xcf534f : v < 2 / 3.0 ? 0xfde4c7 : 0x6794d9,
            // Three bands down: green, cream, orange.
            (u, v) => u < 1 / 3.0 ? 0x61cb8b : u < 2 / 3.0 ? 0xfde4c7 : 0xff7e44,
            // Stars and stripes, of a kind: a blue canton over red and cream stripes.
            (u, v) => u < 0.4 && v < 0.5 ? ((int)(u * 10) + (int)(v * 12)) % 2 == 0 ? 0xffffff : 0x4f5a9e : (int)(v * 6) % 2 == 0 ? 0xcf534f : 0xfde4c7,
            // A cross: yellow on blue.
            (u, v) => Math.Abs(u - 0.36) < 0.09 || Math.Abs(v - 0.5) < 0.12 ? 0xffc044 : 0x4a7fd0,
            // Cut on the diagonal: purple over yellow.
            (u, v) => v < 1 - u ? 0xa878e8 : 0xffc044,
            // A porchlight: a warm lamp on a deep blue field, a cream stripe at the hoist.
            (u, v) => u < 0.16 ? 0xfde4c7 : (u - 0.58) * (u - 0.58) * 2.3 + (v - 0.5) * (v - 0.5) < 0.045 ? 0xffc044 : 0x3c4a8a,
        };

        public static int Designs => DESIGNS.Length;

        /// <summary>
        /// A flag of design `design` hung under `parent`, its hoist at `top` (town terms) and its fly out along map
        /// direction `heading` (Coords.Yaw's), `length` by `height` (tiles).
        /// </summary>
        public static FlagCloth Hang(Palette palette, Transform parent, Vector3 top, double heading, float length, float height, int design, float phase)
        {
            var paint = DESIGNS[((design % DESIGNS.Length) + DESIGNS.Length) % DESIGNS.Length];
            var pos = new List<Vector3>();
            var uv = new List<Vector2>();
            var tris = new List<int>();
            var reach = new List<float>();
            for (int j = 0; j < DOWN; j++)
                for (int i = 0; i < ALONG; i++)
                {
                    double u0 = (double)i / ALONG, u1 = (double)(i + 1) / ALONG, v0 = (double)j / DOWN, v1 = (double)(j + 1) / DOWN;
                    var at = palette.UV(paint((u0 + u1) / 2, (v0 + v1) / 2));
                    foreach (int face in new[] { 1, -1 })
                    {
                        int start = pos.Count;
                        foreach (var (u, v) in new[] { (u0, v0), (u1, v0), (u1, v1), (u0, v1) })
                        {
                            // x out along the fly (local +x), y down.
                            pos.Add(new Vector3((float)(u * length), (float)(-v * height), 0));
                            uv.Add(at);
                            reach.Add((float)u);
                        }
                        if (face > 0)
                        {
                            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
                            tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
                        }
                        else
                        {
                            tris.Add(start); tris.Add(start + 2); tris.Add(start + 1);
                            tris.Add(start); tris.Add(start + 3); tris.Add(start + 2);
                        }
                    }
                }
            var mesh = MeshBuilder.Track(new Mesh { name = "flag" });
            mesh.MarkDynamic();
            mesh.SetVertices(pos);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            // A little over the flag's own size, so its bounds hold it however it waves.
            mesh.bounds = new Bounds(new Vector3(length / 2, -height / 2, 0), new Vector3(length * 1.2f, height * 1.2f, length));
            var go = new GameObject("flag");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = top;
            // Local +x (the fly) along the map direction (sin r, cos r): Yaw turns +z there, and a quarter turn back takes +x to +z.
            go.transform.localRotation = Coords.Yaw(heading) * Quaternion.Euler(0, -90, 0);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = palette.Material;
            r.shadowCastingMode = ShadowCastingMode.On;
            return new FlagCloth { mesh = mesh, transform = go.transform, rest = pos.ToArray(), reach = reach.ToArray(), now = pos.ToArray(), phase = phase, length = length };
        }

        /// <summary>Every flag's cloth moved to time `t` (seconds), in a breeze of `wind` (0 still, 1 blowing hard).</summary>
        public static void Wave(List<FlagCloth> flags, double t, double wind)
        {
            float w = (float)Math.Max(0.15, Math.Min(1.2, wind));
            foreach (var f in flags)
            {
                if (f.mesh == null) continue;
                float amp = f.length * (0.08f + 0.1f * w);
                float speed = 3.2f + 3.5f * w;
                for (int k = 0; k < f.rest.Length; k++)
                {
                    var p = f.rest[k];
                    float s = f.reach[k];
                    float wave = Mathf.Sin((float)t * speed + f.phase - s * 7.5f) + 0.35f * Mathf.Sin((float)t * speed * 1.7f + f.phase * 2 - s * 13 + p.y * 9);
                    float z = amp * s * wave;
                    // Out at the fly it rides up and in a little as it ripples, and droops when the wind drops.
                    f.now[k] = new Vector3(p.x * (1 - 0.06f * Mathf.Abs(wave) * s), p.y - (1.2f - w) * 0.12f * f.length * s * s, z);
                }
                f.mesh.SetVertices(f.now);
                f.mesh.RecalculateNormals();
            }
        }
    }
}
