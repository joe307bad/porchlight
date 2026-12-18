// How the game keeps its memory down where memory is short: the web build, whose one wasm heap (4 GB at most, and
// never given back) holds the managed heap, Unity's own memory and every mesh's CPU copy together, and where running
// out kills the tab (beta, 18 December 2026: in Bransel, a town of 2,229 towers, the tab started at 3.6 GB and ran out
// driving to Babo City). Each can be turned off for comparison with `?PORCHLIGHT_LEAN_<NAME>=0` (or on natively with =1).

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

        /// <summary>The buildings' shells combined by static batching, a second copy of every one (BATCH).</summary>
        public static bool BatchShells = true;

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
            if (double.TryParse(env("PORCHLIGHT_LEAN_GC"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var share)) CollectorShare = share;
            Debug.Log($"porchlight: lean: free batched {FreeBatched}, rooms near you only {LazyRooms}, buildings batched {BatchShells}, life warmed a share a frame {WarmByFrame}, copies dropped {DropCopies}, the collector's share of a frame {CollectorShare}");
        }

        static bool Flag(string v, bool otherwise) => v == "1" ? true : v == "0" ? false : otherwise;
    }
}
