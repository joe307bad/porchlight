// The town's light, all Unity's own: a directional sun casting URP's soft
// shadows, a three-colour ambient (sky, horizon, ground), linear fog for the
// close-up camera, bloom and tonemapping on a global volume, clouds and stars
// (Heavens), and at night the street lamps: every bulb glows and lights the
// ground under it. Day and night blend by `dusk` (0 day, 1 night).

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Porchlight.Rendering
{
    public sealed class Sky
    {
        /// <summary>Where the sun is, as a direction from the ground (map x, up, map y).</summary>
        static readonly Vector3 SunFrom = Coords.Map(-0.5, -0.3, 1.15).normalized;

        static readonly Color DaySky = Coords.Hex(0x87b7d8), NightSky = Coords.Hex(0x101828);
        static readonly Color DaySun = Coords.Hex(0xfff1d8), NightSun = Coords.Hex(0x9fb0e0);
        static readonly Color DayAmbient = Coords.Hex(0xd6e4f5), NightAmbient = Coords.Hex(0x2c3552);
        static readonly Color DayHorizon = Coords.Hex(0xb9c3c0), NightHorizon = Coords.Hex(0x1d2333);
        static readonly Color DayGround = Coords.Hex(0x7d8a5a), NightGround = Coords.Hex(0x12161f);
        public static readonly Color Warm = Coords.Hex(0xffd890);

        readonly Camera camera;
        readonly GameObject root;
        readonly Light sun;
        readonly Light room;
        readonly Volume volume;
        readonly UnityEngine.Rendering.Universal.Bloom bloom;
        readonly Heavens heavens;
        /// <summary>Bloom on (RenderQuality turns it off where there's no HDR for it to bloom from).</summary>
        public static bool BloomOn = true;
        /// <summary>How many lamps were last set dark (-1: not all of them), so a town's lamps by day are set once, not every frame.</summary>
        int lampsDark = -1;
        IReadOnlyList<Lamp> lampsDarkOf;

        public Sky(Camera camera)
        {
            this.camera = camera;
            root = new GameObject("sky");
            sun = new GameObject("sun").AddComponent<Light>();
            sun.transform.SetParent(root.transform, false);
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.75f;
            sun.transform.rotation = Quaternion.LookRotation(-SunFrom, Vector3.up);
            RenderSettings.sun = sun;

            room = Point("room light", 6);

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.fogMode = FogMode.Linear;

            var go = new GameObject("post");
            go.transform.SetParent(root.transform, false);
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            bloom = profile.Add<UnityEngine.Rendering.Universal.Bloom>(true);
            bloom.threshold.Override(1f);
            bloom.intensity.Override(0.7f);
            bloom.scatter.Override(0.65f);
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);
            volume.sharedProfile = profile;

            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.renderShadows = true;

            heavens = new Heavens(camera, root.transform);
        }

        Light Point(string name, float range)
        {
            var l = new GameObject(name).AddComponent<Light>();
            l.transform.SetParent(root.transform, false);
            l.type = LightType.Point;
            l.range = range;
            l.color = Warm;
            l.shadows = LightShadows.None;
            l.enabled = false;
            return l;
        }

        /// <summary>
        /// Light the scene for this frame. `focus`: what the camera looks at (world);
        /// `roomLight`: inside a building, where its ceiling light is.
        /// </summary>
        /// <summary>How grey it is (0 clear, 1 heavy cloud): the weather's.</summary>
        public float Overcast;
        static readonly Color Overcasting = new Color(0.62f, 0.66f, 0.7f);

        /// <summary>
        /// Out in the open country (the county, away from any town: CountyDrive says so), where there's nothing to
        /// close the view in: the close camera sees the fields and hills out to OPEN_FAR, not the town's FOG_FAR,
        /// and the haze it fades into is a touch greyer than the sky, so the land meets the sky at a horizon.
        /// </summary>
        public static bool OpenCountry;
        /// <summary>
        /// Up in the air over a town (ExploreView says so, where the frame rate allows it): the view opens out as it
        /// does over the open country, so a town's seen clear across from a plane, not only on the way in to it.
        /// </summary>
        public static bool Aloft;
        /// <summary>The open country's fog (tiles): where it starts and where it's thick.</summary>
        const float OPEN_NEAR = 120, OPEN_FAR = 650;
        /// <summary>How far into the open view it is (eased, so it doesn't snap on the way out of a town).</summary>
        float open;
        /// <summary>
        /// A ring round the camera, just inside its far plane, standing from the ground up to the camera's own height
        /// (the horizon): past the far plane there's only the camera's background (the sky's colour), so a look that
        /// skims the fields out past it would see sky below the horizon. Every such look meets the ring first. It's the
        /// haze the land fades into (with the fog on), or the far fields' own green (without it, looking down from above).
        /// </summary>
        GameObject horizon;
        Material horizonMaterial;
        static readonly int HorizonColor = Shader.PropertyToID("_BaseColor");
        /// <summary>The far fields' green, lit by day (the countryside's grass, CountyDrive.GRASS, as it looks out there).</summary>
        static readonly Color FarFields = new Color(0.47f, 0.64f, 0.36f);

        void Horizon(float o)
        {
            bool want = o > 0.01f && !camera.orthographic;
            if (!want)
            {
                if (horizon != null) horizon.SetActive(false);
                return;
            }
            if (horizon == null)
            {
                const int SEGMENTS = 64;
                var verts = new List<Vector3>();
                var tris = new List<int>();
                for (int i = 0; i <= SEGMENTS; i++)
                {
                    float a = 2 * Mathf.PI * i / SEGMENTS;
                    var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    verts.Add(dir);
                    verts.Add(dir + Vector3.up);
                }
                for (int i = 0; i < SEGMENTS; i++)
                {
                    int v = 2 * i;
                    // Both ways round: seen from inside.
                    tris.AddRange(new[] { v, v + 1, v + 2, v + 2, v + 1, v + 3 });
                    tris.AddRange(new[] { v, v + 2, v + 1, v + 2, v + 3, v + 1 });
                }
                var mesh = new Mesh { name = "horizon" };
                mesh.SetVertices(verts);
                mesh.SetTriangles(tris, 0);
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4);
                horizon = new GameObject("horizon");
                horizon.transform.SetParent(root.transform, false);
                horizon.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = horizon.AddComponent<MeshRenderer>();
                horizonMaterial = new Material(Materials.Unlit(Color.white)) { name = "horizon" };
                r.sharedMaterial = horizonMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            horizon.SetActive(true);
            float radius = camera.farClipPlane * 0.93f;
            var at = camera.transform.position;
            // From just under the countryside's ground (y 0) up to the camera's eye: the horizon, seen from there.
            const float FOOT = -0.5f;
            horizon.transform.position = new Vector3(at.x, FOOT, at.z);
            horizon.transform.rotation = Quaternion.identity;
            horizon.transform.localScale = new Vector3(radius, Mathf.Max(1, at.y - FOOT), radius);
        }

        public void Update(double dusk, bool night, bool fog, double fogNear, double fogFar, Vector3 focus,
            IReadOnlyList<Lamp> lamps, IReadOnlyList<double> levels, Vector3? roomLight)
        {
            open = Mathf.MoveTowards(open, (OpenCountry || Aloft) && roomLight == null ? 1 : 0, Time.deltaTime * 0.5f);
            float o = open * open * (3 - 2 * open);
            if (o > 0)
            {
                // Nearer where that's set (Lean.OpenHaze): out there the far plane follows the haze, and all it reaches is drawn.
                float far = Lean.OpenHaze > 0 ? (float)Lean.OpenHaze : OPEN_FAR;
                fogNear = Mathf.Lerp((float)fogNear, OPEN_NEAR * far / OPEN_FAR, o);
                fogFar = Mathf.Lerp((float)fogFar, far, o);
                // The camera's placed (and its far plane set for a town) already: out to the fog's end, and past it a
                // little, so nothing's cut off before it's gone in the haze. Looking down from above, the same.
                float reach = camera.orthographic ? Mathf.Lerp(camera.farClipPlane, 2 * far, o) : (float)fogFar + 60;
                camera.farClipPlane = Mathf.Max(camera.farClipPlane, reach);
            }
            Horizon(o);
            float d = (float)dusk;
            var sky = Color.Lerp(DaySky, NightSky, d);
            // Under cloud (rain, snow): a grey sky and a weaker sun.
            sky = Color.Lerp(sky, Color.Lerp(Overcasting, NightSky, d), Overcast * 0.85f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = sky;
            sun.color = Color.Lerp(DaySun, NightSun, d);
            sun.intensity = Mathf.Lerp(1.6f, 0.22f, d) * (1 - 0.6f * Overcast);
            RenderSettings.ambientSkyColor = Color.Lerp(DayAmbient, NightAmbient, d);
            RenderSettings.ambientEquatorColor = Color.Lerp(DayHorizon, NightHorizon, d);
            RenderSettings.ambientGroundColor = Color.Lerp(DayGround, NightGround, d);
            RenderSettings.fog = fog;
            // Out in the country the far fields fade to a paler, greyer haze than the sky over them.
            RenderSettings.fogColor = Color.Lerp(sky, Color.Lerp(Color.Lerp(DayHorizon, NightHorizon, d), sky, 0.45f), 0.6f * o);
            RenderSettings.fogStartDistance = (float)fogNear;
            RenderSettings.fogEndDistance = (float)fogFar;
            if (horizon != null && horizon.activeSelf)
                horizonMaterial.SetColor(HorizonColor, fog ? RenderSettings.fogColor : Color.Lerp(FarFields, sky, 0.3f) * Mathf.Lerp(1, 0.35f, d));

            heavens.Update(d, night, fog, (float)fogNear, focus, roomLight != null);
            if (bloom.active != BloomOn) bloom.active = BloomOn;

            Materials.WindowGlow(Mathf.Clamp01(d * 1.2f - 0.1f), Warm);

            room.enabled = roomLight != null;
            if (roomLight != null)
            {
                room.transform.position = roomLight.Value;
                room.intensity = 0.8f + d * 2.2f;
            }

            // Every lamp in town at once: its bulb glows (and blooms), and it throws a pool of
            // warm light on the ground below, both following its own level (faulty ones flicker).
            // By day they're all dark: set so once, not every frame (two property blocks a lamp).
            bool dark = d < 0.001f;
            if (dark && lampsDark == lamps.Count && lampsDarkOf == lamps) return;
            lampsDark = dark ? lamps.Count : -1;
            lampsDarkOf = lamps;
            for (int i = 0; i < lamps.Count; i++)
            {
                if (dark)
                {
                    Materials.SetGlow(lamps[i].bulb, Warm, 0);
                    Materials.SetTint(lamps[i].pool, Color.black);
                    continue;
                }
                float level = (float)levels[i];
                Materials.SetGlow(lamps[i].bulb, Warm, level * 3);
                Materials.SetTint(lamps[i].pool, Warm * (level * 0.55f));
            }
        }

        /// <summary>The scene's origin has moved this far in the world (the county's floating origin): the sky keeps to the world.</summary>
        public void Shift(Vector3 by) => heavens.Shift(by);

        public void Dispose()
        {
            heavens.Dispose();
            if (horizon != null) UnityEngine.Object.Destroy(horizon.GetComponent<MeshFilter>().sharedMesh);
            if (horizonMaterial != null) UnityEngine.Object.Destroy(horizonMaterial);
            UnityEngine.Object.Destroy(root);
        }
    }
}
