// How much the town's camera draws, and the screen-clearing camera kept to the
// part of the screen nothing else draws over.
//
// On the web everything happens on one thread (the game, Unity's culling and
// skinning, every WebGL call), and a laptop's integrated GPU draws a canvas at
// the screen's full pixel ratio: the native look (HDR, 4x MSAA, bloom, soft
// shadows in two cascades out to 110 tiles) ran at 5-20 fps where a Mac ran at
// 50-100. So the web picks a tier and moves it with the frame rate: the median
// frame over the last two seconds, judged once a second. Two slow judgements
// in a row (under 40 fps) drop a tier; eight fast ones (55 fps or more) climb
// one, but not back into a tier that was just too slow (it waits 30 s, then
// twice that each time it fails again). Native players keep the look as built
// (tier 3) and never move. PORCHLIGHT_QUALITY (on the web, ?PORCHLIGHT_QUALITY=
// in the page's address) pins a tier (0-3) or, natively, turns the moving on
// ("auto"); PORCHLIGHT_SRP_BATCHER=1 or 0 turns URP's SRP batcher on or off, to
// compare in a profile.
//
//   tier  3D pixels         MSAA      HDR+bloom  post  shadows (close / overhead)
//   3     the screen's      4x        yes        yes   soft, 2 cascades, 110 / 110  (as built: native)
//   2     1 per CSS pixel   4x        yes        yes   soft, 1 cascade,   80 / 110  (where the web starts)
//   1     0.85 per CSS px   2x+FXAA   no         yes   soft (low), 1 cascade, 60 / 100
//   0     0.7 per CSS px    FXAA      no         yes   none
//
// Below tier 2 the edges are kept smooth the cheap way: FXAA, one pass over
// the finished picture (URP's, on the town's camera), where 2x MSAA alone left
// buildings' edges stepped and tier 0's none left them jagged and crawling as
// the camera moved, and worse for the picture being stretched up from fewer
// pixels. FXAA needs post-processing on, so tier 0 keeps it (bloom stays off
// with HDR), and with it the tonemapping, so dropping to it no longer shifts the
// colours. Tier 1's shadows stay soft, on the cheapest filter (Low: four
// bilinear taps, about a hard shadow's cost) rather than hard, whose stepped
// edges ran along every wall and roof.
//
// The close camera's fog is thick by 60 tiles, so a shadow further off than
// that is never seen (out in open country the view goes further: there, far
// shadows go first). Overhead the camera stands 60 tiles back from what it
// looks at, so its shadows have to reach further.
//
// Each tier also films the portraits beside the minimap less often on the web
// (Portraits.FilmEvery): two more cameras, each culling the whole scene. And
// on the web the close camera stops at its fog's end (EndAtTheFog). Up in the
// air over a town the view opens out to the open country's haze: natively
// always, on the web only at tier 2 or above (SEE_FAR).

using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Porchlight.Rendering
{
    public sealed class RenderQuality : MonoBehaviour
    {
        struct Tier
        {
            /// <summary>The 3D view's pixels per CSS pixel (0: the screen's own, render scale 1).</summary>
            public float pixels;
            public int msaa;
            /// <summary>FXAA on the town's camera (needs post).</summary>
            public bool fxaa;
            public bool hdr, post, shadows;
            /// <summary>The sun's soft shadows' filter (UsePipelineSettings: the pipeline's, as built).</summary>
            public SoftShadowQuality softness;
            public int cascades;
            public float closeShadows, overheadShadows;
        }

        static readonly Tier[] Tiers =
        {
            new Tier { pixels = 0.7f, msaa = 1, fxaa = true, hdr = false, post = true, shadows = false, softness = SoftShadowQuality.Low, cascades = 1, closeShadows = 0, overheadShadows = 0 },
            new Tier { pixels = 0.85f, msaa = 2, fxaa = true, hdr = false, post = true, shadows = true, softness = SoftShadowQuality.Low, cascades = 1, closeShadows = 60, overheadShadows = 100 },
            new Tier { pixels = 1f, msaa = 4, hdr = true, post = true, shadows = true, softness = SoftShadowQuality.UsePipelineSettings, cascades = 1, closeShadows = 80, overheadShadows = 110 },
            // Filled from the pipeline as built (Start).
            new Tier { pixels = 0, msaa = 4, hdr = true, post = true, shadows = true, softness = SoftShadowQuality.UsePipelineSettings, cascades = 2, closeShadows = 110, overheadShadows = 110 },
        };
        const int TOP = 3, WEB_START = 2;
        /// <summary>The lowest tier that still sees clear across a town from the air (ExploreView.SeeFarAloft): the web's start.</summary>
        public const int SEE_FAR = WEB_START;

        /// <summary>A judgement's frames (s), and how often one's made.</summary>
        const float SPAN = 2f, EVERY = 1f;
        /// <summary>A median frame longer than this is slow (40 fps); shorter than this, fast (55 fps).</summary>
        const float SLOW = 1 / 40f, FAST = 1 / 55f;
        const int SLOW_RUNS = 2, FAST_RUNS = 8;
        /// <summary>How long a tier that was too slow waits before it's tried again (s), doubling each time.</summary>
        const float RETRY = 30f, RETRY_MAX = 600f;

        Camera view, clear;
        Func<float> dpr;
        UniversalRenderPipelineAsset asset, original;
        UniversalAdditionalCameraData viewData;
        /// <summary>Changing the quality at all (the web, or asked to); moving it with the frame rate.</summary>
        bool active, adaptive;
        int tier = TOP;
        int slowRuns, fastRuns;
        float judgeAt, settledAt;
        readonly float[] retryAt = new float[Tiers.Length];
        readonly int[] failures = new int[Tiers.Length];
        readonly float[] scratch = new float[Porchlight.App.FrameStats.CAPACITY];
        /// <summary>What this turned off (or on) on the town's camera, to give back when a tier has it as built again.</summary>
        bool postOff, shadowsOff, fxaaOn;
        Light sunSeen;
        UniversalAdditionalLightData sunData;

        /// <summary>The tier now (0-3) while it's being changed, or -1 (the look as built).</summary>
        public static int Current { get; private set; } = -1;

        /// <summary>
        /// Onto the app's object: `view` is the town's camera, `clear` the one that clears the screen behind the UI;
        /// `setting` is PORCHLIGHT_QUALITY's value (null if unset), `srpBatcher` PORCHLIGHT_SRP_BATCHER's.
        /// </summary>
        public static RenderQuality Install(GameObject on, Camera view, Camera clear, Func<float> dpr, string setting, string srpBatcher)
        {
            var q = on.AddComponent<RenderQuality>();
            q.view = view;
            q.clear = clear;
            q.dpr = dpr;
            bool web = Application.platform == RuntimePlatform.WebGLPlayer;
            setting = setting?.Trim().ToLowerInvariant();
            bool pinned = int.TryParse(setting, out int pin) && pin >= 0 && pin <= TOP;
            q.active = web || pinned || setting == "auto" || !string.IsNullOrEmpty(srpBatcher);
            q.adaptive = !pinned && (web || setting == "auto");
            q.tier = pinned ? pin : q.adaptive ? WEB_START : TOP;
            q.Begin(srpBatcher);
            return q;
        }

        void Begin(string srpBatcher)
        {
            if (!active) return;
            original = UniversalRenderPipeline.asset;
            if (original == null)
            {
                active = false;
                return;
            }
            asset = original;
            // In the editor the asset is the project's own: change a copy, never the file.
            if (Application.isEditor)
            {
                asset = Instantiate(original);
                asset.name = original.name + " (quality)";
                QualitySettings.renderPipeline = asset;
            }
            var top = Tiers[TOP];
            top.msaa = asset.msaaSampleCount;
            top.hdr = asset.supportsHDR;
            top.cascades = asset.shadowCascadeCount;
            top.closeShadows = top.overheadShadows = asset.shadowDistance;
            Tiers[TOP] = top;
            if (srpBatcher == "1" || srpBatcher == "0")
            {
                asset.useSRPBatcher = srpBatcher == "1";
                // URP reads it only as the pipeline starts.
                GraphicsSettings.useScriptableRenderPipelineBatching = asset.useSRPBatcher;
            }
            Apply();
        }

        void OnDestroy()
        {
            Current = -1;
            if (asset != null && asset != original)
            {
                QualitySettings.renderPipeline = original;
                Destroy(asset);
            }
        }

        /// <summary>The tier's settings on the pipeline (once per change; the per-camera ones are kept each frame, in LateUpdate).</summary>
        void Apply()
        {
            var t = Tiers[tier];
            float ratio = Mathf.Max(1, dpr != null ? dpr() : 1);
            asset.renderScale = t.pixels > 0 ? Mathf.Clamp(t.pixels / ratio, 0.5f, 1f) : 1f;
            asset.msaaSampleCount = t.msaa;
            asset.supportsHDR = t.hdr;
            asset.shadowCascadeCount = t.cascades;
            Sky.BloomOn = t.hdr;
            Portraits.FilmEvery = Application.platform == RuntimePlatform.WebGLPlayer ? (tier >= TOP ? 1 / 15f : tier >= 1 ? 1 / 10f : 1 / 6f) : 0;
            Current = tier;
            settledAt = Time.unscaledTime + SPAN;
            slowRuns = fastRuns = 0;
            Debug.Log($"porchlight: quality {tier} (render scale {asset.renderScale:0.##}, MSAA {t.msaa}x{(t.fxaa ? " + FXAA" : "")}, HDR {(t.hdr ? "on" : "off")}, shadows {(t.shadows ? t.cascades + " cascade(s)" : "off")})");
        }

        void LateUpdate()
        {
            KeepClearToTheEdges();
            if (!active || view == null) return;
            var t = Tiers[tier];
            if (viewData == null) viewData = view.GetUniversalAdditionalCameraData();
            // The sky turns post-processing and shadows on for the town's camera as it's made: off again here, while the tier has them off.
            if (!t.post)
            {
                if (viewData.renderPostProcessing)
                {
                    viewData.renderPostProcessing = false;
                    postOff = true;
                }
            }
            else if (postOff)
            {
                viewData.renderPostProcessing = true;
                postOff = false;
            }
            if (!t.shadows)
            {
                if (viewData.renderShadows)
                {
                    viewData.renderShadows = false;
                    shadowsOff = true;
                }
            }
            else if (shadowsOff)
            {
                viewData.renderShadows = true;
                shadowsOff = false;
            }
            if (t.fxaa)
            {
                if (viewData.antialiasing == AntialiasingMode.None)
                {
                    viewData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
                    fxaaOn = true;
                }
            }
            else if (fxaaOn)
            {
                viewData.antialiasing = AntialiasingMode.None;
                fxaaOn = false;
            }
            var sun = RenderSettings.sun;
            if (sun != null)
            {
                if (sun != sunSeen)
                {
                    sunSeen = sun;
                    sunData = sun.GetUniversalAdditionalLightData();
                }
                if (sunData != null && sunData.softShadowQuality != t.softness) sunData.softShadowQuality = t.softness;
            }
            float reach = view.orthographic ? t.overheadShadows : t.closeShadows;
            if (t.shadows && asset.shadowDistance != reach) asset.shadowDistance = reach;
            EndAtTheFog();
            if (adaptive) Judge();
        }

        /// <summary>
        /// The close camera sees no further than its fog: in a town the fog is the sky's own colour, so past its end
        /// (60 tiles) everything is drawn as nothing but sky, yet the far plane was 40 tiles beyond it, and most of what
        /// the camera drew (and cast shadows for) was out there. Out in open country the haze isn't the sky's colour,
        /// and the view's left as it is.
        /// </summary>
        void EndAtTheFog()
        {
            if (view.orthographic || !RenderSettings.fog || RenderSettings.fogMode != FogMode.Linear) return;
            Color f = RenderSettings.fogColor, b = view.backgroundColor;
            const float SAME = 1 / 512f;
            if (Mathf.Abs(f.r - b.r) > SAME || Mathf.Abs(f.g - b.g) > SAME || Mathf.Abs(f.b - b.b) > SAME) return;
            float end = RenderSettings.fogEndDistance + FOG_MARGIN;
            if (end > view.nearClipPlane * 10 && view.farClipPlane > end) view.farClipPlane = end;
        }

        /// <summary>How far past the fog's end the close camera still draws (tiles).</summary>
        const float FOG_MARGIN = 1;

        /// <summary>Once a second, the last two seconds' median frame: a tier down if it's slow, up if it's been fast a while.</summary>
        void Judge()
        {
            float now = Time.unscaledTime;
            if (now < judgeAt) return;
            judgeAt = now + EVERY;
            // Only the town's frames count (not the map's), and none from before the last change.
            if (now < settledAt || !view.enabled) return;
            float median = Porchlight.App.FrameStats.Median(SPAN, scratch);
            if (median <= 0) return;
            if (median > SLOW)
            {
                fastRuns = 0;
                if (++slowRuns < SLOW_RUNS || tier == 0) return;
                failures[tier]++;
                retryAt[tier] = now + Mathf.Min(RETRY_MAX, RETRY * (1 << Mathf.Min(failures[tier] - 1, 5)));
                tier--;
                Apply();
            }
            else if (median < FAST)
            {
                slowRuns = 0;
                if (++fastRuns < FAST_RUNS || tier == TOP || now < retryAt[tier + 1]) return;
                tier++;
                Apply();
            }
            else slowRuns = fastRuns = 0;
        }

        /// <summary>
        /// The clearing camera clears only what the town's camera doesn't draw (the strip under the sidebar), and nothing
        /// when the town fills the screen: it was a whole screen's clear, in a 4x MSAA HDR target of its own, resolved and
        /// copied to the screen, every frame, under a view that then drew over nearly all of it.
        /// </summary>
        void KeepClearToTheEdges()
        {
            if (clear == null) return;
            int w = Screen.width, h = Screen.height;
            if (view != null && view.enabled && view.targetTexture == null)
            {
                var r = view.pixelRect;
                if (r.xMin <= 0.5f && r.yMin <= 0.5f && r.yMax >= h - 0.5f)
                {
                    float from = Mathf.Floor(r.xMax);
                    if (from >= w - 0.5f)
                    {
                        if (clear.enabled) clear.enabled = false;
                        return;
                    }
                    if (!clear.enabled) clear.enabled = true;
                    var strip = new Rect(from, 0, w - from, h);
                    if (clear.pixelRect != strip) clear.pixelRect = strip;
                    return;
                }
            }
            if (!clear.enabled) clear.enabled = true;
            var all = new Rect(0, 0, w, h);
            if (clear.pixelRect != all) clear.pixelRect = all;
        }
    }
}
