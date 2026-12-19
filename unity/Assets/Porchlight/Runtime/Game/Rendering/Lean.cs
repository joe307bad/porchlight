// How the game keeps its memory down where memory is short: the web build, whose one wasm heap (4 GB at most, and
// never given back) holds the managed heap, Unity's own memory and every mesh's CPU copy together, and where running
// out kills the tab (beta, 18 December 2026: in Bransel, a town of 2,229 towers, the tab started at 3.6 GB and ran out
// driving to Babo City). Each can be turned off for comparison with `?PORCHLIGHT_LEAN_<NAME>=0` (or on natively with =1).

using System.Collections.Generic;
using UnityEngine;

namespace Porchlight.Rendering
{
    public static class Lean
    {
        static bool Web => Application.platform == RuntimePlatform.WebGLPlayer;

        /// <summary>A town's own meshes (its ground, roads, sheds) freed once static batching has copied them into its batches (FREE).</summary>
        public static bool FreeBatched = true;

        /// <summary>Only the rooms near you furnished: built as you come near, taken down as you leave (ROOMS).</summary>
        public static bool LazyRooms = Web;

        /// <summary>
        /// A town's life made a part at a time and its warm-up (20 minutes of it, run up to the time now) brought on a share
        /// a frame, only if this game runs it (WARM). In one frame Bransel's were 0.6 s and 260 MB of garbage, then 3 s
        /// and 800 MB, and the web build only collects between frames, so its heap kept all of it.
        /// </summary>
        public static bool WarmByFrame = Web;

        /// <summary>
        /// The town's biggest meshes (its ground, roads and lit signs) kept on the GPU only once they're made, not a copy in
        /// memory as well (COPIES).
        /// </summary>
        public static bool DropCopies = Web;

        /// <summary>The meshes DropCopies lets go the copy of, by name (MeshBuilder.Build's).</summary>
        public static bool Dropped(string name) => name == "ground" || name == "roads" || name == "lit signs";

        /// <summary>
        /// How far the town's details are drawn (tiles; 0: as far as anything): its doors, fences, flowers, lamps, signs and
        /// lettering, its street signs and signals (DETAIL). In a town the close camera ends at its fog (61 tiles) and this
        /// changes nothing; out on the highway it sees 710 tiles, and drew whole towns' details: 33,000–45,000 renderers,
        /// as many draw calls a frame, the web's 5 fps driving out of Bransel (beta, 18 December 2026). Past here they're
        /// a pixel or two, where the haze begins.
        /// </summary>
        public static double DetailReach = Web ? 120 : 0;

        /// <summary>Where the open country's haze is thick (tiles; 0: as built, 650), and the close camera's far plane with it (HAZE).</summary>
        public static double OpenHaze = 0;

        /// <summary>The layer the town's details are on (DetailReach): drawn like any other, culled by distance.</summary>
        public const int DETAIL_LAYER = 20;

        /// <summary>The town's groups of details (TownWorld's root's children, by name).</summary>
        public static bool IsDetail(string group) => group == "props" || group == "doors" || group == "lamps" || group == "signs";

        /// <summary>The camera's distances: the details past DetailReach not drawn (by their bounds' distance).</summary>
        public static void CullDetails(Camera camera)
        {
            var d = new float[32];
            if (DetailReach > 0) d[DETAIL_LAYER] = (float)DetailReach;
            camera.layerCullDistances = d;
            camera.layerCullSpherical = true;
        }

        /// <summary>`t` and everything under it on the details' layer.</summary>
        public static void Layer(Transform t)
        {
            t.gameObject.layer = DETAIL_LAYER;
            for (int i = 0; i < t.childCount; i++) Layer(t.GetChild(i));
        }

        /// <summary>Everything under `group` on the details' layer, a share at a time.</summary>
        public static IEnumerable<int> Detail(Transform group, int perShare = 4000)
        {
            if (DetailReach <= 0) yield break;
            int n = 0;
            foreach (var t in group.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = DETAIL_LAYER;
                if (++n % perShare == 0) yield return n;
            }
        }

        /// <summary>
        /// The buildings' shells combined by static batching, a second copy of every one (BATCH). Not on the web: there it
        /// drew no fewer calls than instancing the models does (static batches still draw each building's range of
        /// their own), and Porchlight's took 26 s of the frames you drove towards it in, steps of up to 3 s, and 700 MB
        /// of the GPU's memory (beta, 18 December 2026).
        /// </summary>
        public static bool BatchShells = !Web;

        /// <summary>
        /// The share of each frame the garbage collector is given (GC). The web build collects only between frames, a slice
        /// at a time (incremental), 3 ms a frame by default: at 5 fps that was 15 ms a second, a pass over a big town's heap
        /// took minutes, and meanwhile the heap grew to hold everything thrown away, for good. A slice in proportion to the
        /// frame keeps it collecting as fast as it's made garbage at any frame rate. 0: Unity's own.
        /// </summary>
        public static double CollectorShare = Web ? 0.12 : 0;

        const double SLICE_MIN_MS = 3, SLICE_MAX_MS = 60;

        /// <summary>Each frame: the collector's slice for the next, in proportion to this one (CollectorShare).</summary>
        public static void PaceCollector(double dt)
        {
            if (CollectorShare <= 0 || !UnityEngine.Scripting.GarbageCollector.isIncremental) return;
            double ms = System.Math.Max(SLICE_MIN_MS, System.Math.Min(SLICE_MAX_MS, dt * 1000 * CollectorShare));
            UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds = (ulong)(ms * 1e6);
        }

        /// <summary>Set from the page's address (or the environment), once, before any town is built.</summary>
        public static void Configure(System.Func<string, string> env)
        {
            FreeBatched = Flag(env("PORCHLIGHT_LEAN_FREE"), FreeBatched);
            LazyRooms = Flag(env("PORCHLIGHT_LEAN_ROOMS"), LazyRooms);
            BatchShells = Flag(env("PORCHLIGHT_LEAN_BATCH"), BatchShells);
            WarmByFrame = Flag(env("PORCHLIGHT_LEAN_WARM"), WarmByFrame);
            DropCopies = Flag(env("PORCHLIGHT_LEAN_COPIES"), DropCopies);
            if (double.TryParse(env("PORCHLIGHT_LEAN_HAZE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var haze)) OpenHaze = haze;
            if (double.TryParse(env("PORCHLIGHT_LEAN_DETAIL"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var reach)) DetailReach = reach;
            if (double.TryParse(env("PORCHLIGHT_LEAN_GC"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var share)) CollectorShare = share;
            Debug.Log($"porchlight: lean: free batched {FreeBatched}, rooms near you only {LazyRooms}, buildings batched {BatchShells}, life warmed a share a frame {WarmByFrame}, copies dropped {DropCopies}, the collector's share of a frame {CollectorShare}, details drawn to {DetailReach} tiles, the open country's haze {(OpenHaze > 0 ? OpenHaze + " tiles" : "as built")}");
        }

        static bool Flag(string v, bool otherwise) => v == "1" ? true : v == "0" ? false : otherwise;
    }
}
