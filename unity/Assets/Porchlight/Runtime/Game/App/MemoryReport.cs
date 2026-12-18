// What the game holds in memory, by kind: for the web build, whose one wasm heap (4 GB at most, never given back)
// holds the managed heap, Unity's own memory and every mesh's CPU copy together, and where running out kills the tab
// (beta, 18 December 2026). `?PORCHLIGHT_MEMLOG=1` logs it every few seconds; the smoke runs log it per leg.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Porchlight.Rendering;
using UnityEngine;
using UnityEngine.Profiling;

namespace Porchlight.App
{
    public static class MemoryReport
    {
        const double MB = 1 << 20;

        /// <summary>A mesh's bytes: its vertex buffers and indices, twice over while it's readable (the CPU copy, in the heap).</summary>
        public static long Bytes(Mesh m, out bool readable)
        {
            readable = false;
            if (m == null) return 0;
            long b = 0;
            int verts = m.vertexCount;
            for (int s = 0; s < m.vertexBufferCount; s++) b += (long)verts * m.GetVertexBufferStride(s);
            long indices = 0;
            for (int i = 0; i < m.subMeshCount; i++) indices += (long)m.GetIndexCount(i);
            b += indices * (m.indexFormat == UnityEngine.Rendering.IndexFormat.UInt32 ? 4 : 2);
            readable = m.isReadable;
            return b;
        }

        /// <summary>Every mesh loaded, grouped: the static batches, what the towns made themselves (by name), and models'.</summary>
        public static string Meshes()
        {
            var groups = new Dictionary<string, (int n, long gpu, long cpu)>();
            foreach (var m in Resources.FindObjectsOfTypeAll<Mesh>())
            {
                long b = Bytes(m, out bool readable);
                string name = m.name ?? "";
                string g = name.StartsWith("Combined Mesh", StringComparison.Ordinal) ? "batches"
                    : MeshBuilder.Made(m) ? "made:" + (name.Length > 0 && char.IsDigit(name[name.Length - 1]) ? name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', ' ') : name)
                    : "models";
                if (g.StartsWith("made:wall", StringComparison.Ordinal)) g = "made:wall";
                groups.TryGetValue(g, out var got);
                groups[g] = (got.n + 1, got.gpu + b, got.cpu + (readable ? b : 0));
            }
            var sb = new StringBuilder();
            long cpu = 0, gpu = 0;
            foreach (var kv in groups.OrderByDescending(kv => kv.Value.gpu).Take(14))
                sb.Append($"{kv.Key} {kv.Value.n}×{kv.Value.gpu / MB:0}/{kv.Value.cpu / MB:0}, ");
            foreach (var v in groups.Values)
            {
                cpu += v.cpu;
                gpu += v.gpu;
            }
            return $"meshes {gpu / MB:0} MB, {cpu / MB:0} MB of it readable (in the heap) [{sb}]";
        }

        /// <summary>
        /// A line on it all. `collect`: a full collection first, so the managed figure is what's live (not on the web: its
        /// collector only runs between frames, so asked in a frame it frees nothing).
        /// </summary>
        public static string Describe(bool collect)
        {
            long before = GC.GetTotalMemory(false);
            long live = collect ? GC.GetTotalMemory(true) : before;
            var sb = new StringBuilder();
            sb.Append($"managed {before / MB:0} MB{(collect ? $" ({live / MB:0} live)" : "")} of a {Profiler.GetMonoHeapSizeLong() / MB:0} MB heap, {GC.CollectionCount(0)} collections; ");
            sb.Append($"Unity {Profiler.GetTotalAllocatedMemoryLong() / MB:0} of {Profiler.GetTotalReservedMemoryLong() / MB:0} MB; ");
            sb.Append(Meshes());
            sb.Append($"; {Resources.FindObjectsOfTypeAll<GameObject>().Length} game objects, {Resources.FindObjectsOfTypeAll<Renderer>().Length} renderers, ");
            sb.Append($"{Resources.FindObjectsOfTypeAll<Material>().Length} materials, {Resources.FindObjectsOfTypeAll<Texture>().Length} textures");
            return sb.ToString();
        }
    }
}
