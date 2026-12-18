// How the game's running, as the sidebar's frame-rate line shows it and the
// web's quality governor (Rendering/RenderQuality) reads it: the last couple
// of seconds of frame times in a ring, read a few times a second. Nothing here
// allocates.

namespace Porchlight.App
{
    public static class FrameStats
    {
        /// <summary>Frame times (s), newest at `next - 1`. 512 is two seconds at 240 fps.</summary>
        static readonly float[] times = new float[CAPACITY];
        static int next, count;

        /// <summary>Every frame (Telemetry.Frame). A frame over a second (a hidden tab, a sleeping laptop) isn't one.</summary>
        public static void Frame(float dt)
        {
            if (dt <= 0 || dt > 1f) return;
            times[next] = dt;
            next = (next + 1) % times.Length;
            if (count < times.Length) count++;
        }

        /// <summary>Frames a second, over the last `span` seconds (at least one frame); 0 before there are any.</summary>
        public static float Fps(float span = 0.5f)
        {
            float sum = 0;
            int n = 0;
            for (int i = 0; i < count && (sum < span || n == 0); i++)
            {
                sum += times[(next - 1 - i + times.Length) % times.Length];
                n++;
            }
            return sum > 0 ? n / sum : 0;
        }

        /// <summary>The longest frame (s) of the last `span` seconds.</summary>
        public static float Worst(float span = 1f)
        {
            float sum = 0, worst = 0;
            for (int i = 0; i < count && sum < span; i++)
            {
                float t = times[(next - 1 - i + times.Length) % times.Length];
                sum += t;
                if (t > worst) worst = t;
            }
            return worst;
        }

        /// <summary>
        /// The median frame (s) of the last `span` seconds: how long a frame takes, not counting the odd hitch (a town
        /// building, a collection). Sorted into `scratch`, which must hold CAPACITY; 0 if there are too few frames.
        /// </summary>
        public static float Median(float span, float[] scratch)
        {
            float sum = 0;
            int n = 0;
            for (int i = 0; i < count && sum < span; i++)
            {
                float t = times[(next - 1 - i + times.Length) % times.Length];
                sum += t;
                scratch[n++] = t;
            }
            if (n < 8) return 0;
            System.Array.Sort(scratch, 0, n);
            return scratch[n / 2];
        }

        /// <summary>How many frame times are kept (Median's scratch must hold this many).</summary>
        public const int CAPACITY = 512;
    }
}
