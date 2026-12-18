// Project setup and the builds, from the Porchlight menu or batch mode
// (-executeMethod Porchlight.EditorTools.Setup.Run / BuildWebGL): URP (HDR,
// 4x MSAA, soft shadows, per-pixel lamp lights, bloom and tonemapping), the
// renderer's two extra passes (you, drawn through walls; name tags, over
// everything) on their layers, linear colour, the Input System, TextMeshPro,
// the UI panel and its theme, the model library, the boot scene, and the
// WebGL player (a full-window canvas at the screen's pixel ratio).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Porchlight.App;
using Porchlight.Rendering;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Porchlight.EditorTools
{
    public static class Setup
    {
        const string Root = "Assets/Porchlight";
        const string SettingsDir = Root + "/Settings";
        const string UiDir = Root + "/Resources/Porchlight/UI";
        const string ScenePath = Root + "/Scenes/Boot.unity";

        [MenuItem("Porchlight/Set Up Project")]
        public static void Run()
        {
            Directory.CreateDirectory(SettingsDir);
            Directory.CreateDirectory(Root + "/Scenes");
            TextMeshPro();
            Layers();
            Pipeline();
            Player();
            Panel();
            Library.Build();
            Scene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("Porchlight: project set up");
        }

        /// <summary>TextMeshPro's shaders and settings (its "essential resources", kept in Assets/TextMesh Pro).</summary>
        static void TextMeshPro()
        {
            if (!AssetDatabase.IsValidFolder("Assets/TextMesh Pro"))
                throw new Exception("Assets/TextMesh Pro is missing: Window ▸ TextMeshPro ▸ Import TMP Essential Resources");
        }

        static int Layer(SerializedProperty layers, string name, int preferred)
        {
            for (int i = 8; i < layers.arraySize; i++)
                if (layers.GetArrayElementAtIndex(i).stringValue == name) return i;
            for (int i = preferred; i < layers.arraySize; i++)
            {
                var l = layers.GetArrayElementAtIndex(i);
                if (string.IsNullOrEmpty(l.stringValue))
                {
                    l.stringValue = name;
                    return i;
                }
            }
            throw new Exception("no free layer for " + name);
        }

        static int playerLayer, labelsLayer, companionLayer;

        /// <summary>You (drawn through walls) and the name tags (drawn over everything) each have a layer.</summary>
        static void Layers()
        {
            var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tags.FindProperty("layers");
            playerLayer = Layer(layers, Porchlight.Rendering.Avatar.PLAYER_LAYER, 8);
            labelsLayer = Layer(layers, NameTag.LABELS_LAYER, 9);
            Layer(layers, Portraits.PORTRAIT_LAYER, 10);
            companionLayer = Layer(layers, Porchlight.Rendering.Avatar.COMPANION_LAYER, 11);
            tags.ApplyModifiedPropertiesWithoutUndo();
        }

        static void Pipeline()
        {
            string rendererPath = SettingsDir + "/Renderer.asset";
            string pipelinePath = SettingsDir + "/Pipeline.asset";
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, rendererPath);
            }
            renderer.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
            int labels = 1 << labelsLayer;
            renderer.opaqueLayerMask = ~labels;
            renderer.transparentLayerMask = ~labels;
            Features(renderer);
            EditorUtility.SetDirty(renderer);

            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);
            if (pipeline == null)
            {
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, pipelinePath);
            }
            var so = new SerializedObject(pipeline);
            void Set(string name, Action<SerializedProperty> set)
            {
                var prop = so.FindProperty(name);
                if (prop == null) Debug.LogWarning("Porchlight: no pipeline setting " + name);
                else set(prop);
            }
            Set("m_SupportsHDR", p => p.boolValue = true);
            Set("m_MSAA", p => p.intValue = 4);
            Set("m_RenderScale", p => p.floatValue = 1);
            Set("m_MainLightShadowsSupported", p => p.boolValue = true);
            Set("m_MainLightShadowmapResolution", p => p.intValue = 2048);
            Set("m_SoftShadowsSupported", p => p.boolValue = true);
            Set("m_ShadowDistance", p => p.floatValue = 110);
            Set("m_ShadowCascadeCount", p => p.intValue = 2);
            Set("m_AdditionalLightsRenderingMode", p => p.intValue = (int)LightRenderingMode.PerPixel);
            Set("m_AdditionalLightsPerObjectLimit", p => p.intValue = 8);
            Set("m_RequireDepthTexture", p => p.boolValue = false);
            // GPU instancing for the town's many copies of each model (the SRP batcher would take over from it).
            Set("m_UseSRPBatcher", p => p.boolValue = false);
            Set("m_RequireOpaqueTexture", p => p.boolValue = false);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(pipeline);

            GraphicsSettings.defaultRenderPipeline = pipeline;
            int levels = QualitySettings.names.Length;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < levels; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = pipeline;
                // The web's level (its default, m_PerPlatformDefaultQuality) makes the WebGL context, and its antialias
                // is this, fixed at startup: a 4x MSAA canvas the size of the screen that URP only ever copies its own
                // (already antialiased) picture into, resolved every frame. URP's MSAA is the pipeline's, above.
                QualitySettings.antiAliasing = QualitySettings.names[i] == WebQualityLevel ? 0 : 4;
                QualitySettings.vSyncCount = 1;
            }
            QualitySettings.SetQualityLevel(current, false);

            // The close-up camera's linear fog is turned on at runtime: keep its shader variants in builds.
            var graphics = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
            graphics.FindProperty("m_FogStripping").intValue = 1;
            graphics.FindProperty("m_FogKeepLinear").boolValue = true;
            graphics.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>The quality level the WebGL player starts at (ProjectSettings/QualitySettings.asset, WebGL: 3).</summary>
        const string WebQualityLevel = "High";

        const string StencilFeature = "Player visible";
        const string CompanionFeature = "Companions visible";

        /// <summary>
        /// The renderer's extra passes. You (and the car you drive) are drawn in flat
        /// orange wherever something else hides you: first you're drawn again where
        /// you're in sight, marking the stencil, then the orange copy goes only where
        /// you're behind something and not marked, so your own nearer parts (your head
        /// in front of your glasses, a car's body in front of its far wheels) never
        /// x-ray each other; those working alongside you (Avatar.COMPANION_LAYER) mark the stencil
        /// the same way, so the orange isn't drawn over them either. Then the name tags, their plates and text, over everything
        /// (their layer is left out of the ordinary passes).
        /// </summary>
        static void Features(UniversalRendererData renderer)
        {
            var so = new SerializedObject(renderer);
            var list = so.FindProperty("m_RendererFeatures");
            var map = so.FindProperty("m_RendererFeatureMap");
            foreach (var old in renderer.rendererFeatures.ToList()) if (old != null) AssetDatabase.RemoveObjectFromAsset(old);
            list.ClearArray();
            map.ClearArray();
            so.ApplyModifiedPropertiesWithoutUndo();

            string xrayPath = Root + "/Generated/Materials/X-ray.mat";
            Directory.CreateDirectory(Root + "/Generated/Materials");
            var xray = AssetDatabase.LoadAssetAtPath<Material>(xrayPath);
            if (xray == null)
            {
                xray = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                AssetDatabase.CreateAsset(xray, xrayPath);
            }
            xray.SetColor("_BaseColor", new Color(1f, 0.416f, 0f));

            RenderObjects Feature(string name, RenderPassEvent at, RenderQueueType queue, int layers, Material material, CompareFunction depth,
                CompareFunction stencil = CompareFunction.Always, StencilOp onPass = StencilOp.Keep)
            {
                var f = ScriptableObject.CreateInstance<RenderObjects>();
                f.name = name;
                f.settings.Event = at;
                f.settings.filterSettings.RenderQueueType = queue;
                f.settings.filterSettings.LayerMask = layers;
                f.settings.overrideMaterial = material;
                f.settings.overrideDepthState = true;
                f.settings.depthCompareFunction = depth;
                f.settings.enableWrite = false;
                if (stencil != CompareFunction.Always || onPass != StencilOp.Keep)
                {
                    f.settings.stencilSettings.overrideStencilState = true;
                    f.settings.stencilSettings.stencilReference = 1;
                    f.settings.stencilSettings.stencilCompareFunction = stencil;
                    f.settings.stencilSettings.passOperation = onPass;
                    f.settings.stencilSettings.failOperation = StencilOp.Keep;
                    f.settings.stencilSettings.zFailOperation = StencilOp.Keep;
                }
                f.Create();
                AssetDatabase.AddObjectToAsset(f, renderer);
                return f;
            }
            var features = new[]
            {
                Feature(StencilFeature, RenderPassEvent.AfterRenderingOpaques, RenderQueueType.Opaque, 1 << playerLayer, null, CompareFunction.LessEqual, CompareFunction.Always, StencilOp.Replace),
                // Those alongside you mark where they're seen too, so your x-ray isn't drawn over them.
                Feature(CompanionFeature, RenderPassEvent.AfterRenderingOpaques, RenderQueueType.Opaque, 1 << companionLayer, null, CompareFunction.LessEqual, CompareFunction.Always, StencilOp.Replace),
                Feature("Player x-ray", RenderPassEvent.AfterRenderingOpaques, RenderQueueType.Opaque, 1 << playerLayer, xray, CompareFunction.Greater, CompareFunction.NotEqual),
                Feature("Name tag plates", RenderPassEvent.AfterRenderingTransparents, RenderQueueType.Opaque, 1 << labelsLayer, null, CompareFunction.Always),
                Feature("Name tag text", RenderPassEvent.AfterRenderingTransparents, RenderQueueType.Transparent, 1 << labelsLayer, null, CompareFunction.Always),
            };
            so.Update();
            foreach (var f in features)
            {
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(f, out string _, out long id);
                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = f;
                map.InsertArrayElementAtIndex(map.arraySize);
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void Player()
        {
            PlayerSettings.companyName = "Porchlight";
            PlayerSettings.productName = "Porchlight";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            // Desktop: a window you can resize and zoom (macOS's green button) once out of fullscreen.
            PlayerSettings.resizableWindow = true;
            // Straight into the game: no "Made with Unity" splash.
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SplashScreen.showUnityLogo = false;
            // Both input backends: the game reads the Input System; UI Toolkit works with either.
            var settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset").FirstOrDefault();
            if (settings != null)
            {
                var so = new SerializedObject(settings);
                var handler = so.FindProperty("activeInputHandler");
                if (handler != null) handler.intValue = 2;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            PlayerSettings.SetManagedStrippingLevel(UnityEditor.Build.NamedBuildTarget.WebGL, ManagedStrippingLevel.Low);
            PlayerSettings.WebGL.template = "PROJECT:Porchlight";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            // The function names in a file of their own beside the build (not in it: no bigger download), fetched by the
            // page only when there's an error, so the errors it reports name the game's functions (index.html, #40).
            PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.External;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.nameFilesAsHashes = false;
            PlayerSettings.WebGL.initialMemorySize = 256;
            PlayerSettings.WebGL.maximumMemorySize = 4096;
            PlayerSettings.WebGL.powerPreference = WebGLPowerPreference.HighPerformance;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { GraphicsDeviceType.OpenGLES3 });
            WebGLSpeed();
        }

        /// <summary>
        /// The web build compiled for speed (beta, 15 December 2026: 4–20 fps in Chrome where the Mac app did 60–100).
        /// Everything on the web runs on one thread, so how well the game's C# is compiled to wasm is frame rate:
        /// IL2CPP's Master configuration and OptimizeSpeed code generation, and the Build Profile's Code Optimization
        /// at Runtime Speed (Unity's default favours a shorter build). Not with LTO: linking the whole player at once
        /// ran CI's runner out of memory (wasm-ld killed, PR #45). CI's build takes longer for it. The
        /// last setting lives in the WebGL build module (reached by name, so this file compiles without it).
        /// </summary>
        static void WebGLSpeed()
        {
            var web = UnityEditor.Build.NamedBuildTarget.WebGL;
            PlayerSettings.SetIl2CppCompilerConfiguration(web, Il2CppCompilerConfiguration.Master);
            PlayerSettings.SetIl2CppCodeGeneration(web, UnityEditor.Build.Il2CppCodeGeneration.OptimizeSpeed);
            var settings = Type.GetType("UnityEditor.WebGL.UserBuildSettings, UnityEditor.WebGL.Extensions", false);
            var opt = settings?.GetProperty("codeOptimization", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (opt == null)
            {
                Debug.LogWarning("Porchlight: no WebGL build module here (or no codeOptimization); the web build keeps its code optimization");
                return;
            }
            try { opt.SetValue(null, Enum.Parse(opt.PropertyType, "RuntimeSpeed")); }
            catch (Exception e) { Debug.LogWarning("Porchlight: couldn't set the web build's code optimization: " + e.Message); }
        }

        static void Panel()
        {
            string themePath = UiDir + "/Theme.tss";
            if (!File.Exists(themePath))
            {
                File.WriteAllText(themePath, "@import url(\"unity-theme://default\");\n");
                AssetDatabase.ImportAsset(themePath);
            }
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(themePath);
            string panelPath = UiDir + "/Panel.asset";
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(panelPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, panelPath);
            }
            panel.themeStyleSheet = theme;
            panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            panel.scale = 1;
            panel.clearColor = false;
            EditorUtility.SetDirty(panel);
        }

        static void Scene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("Porchlight");
            go.AddComponent<PorchlightApp>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        /// <summary>A fresh checkout has no model library (it's generated): make it when the editor opens, or again when the catalog names models it lacks.</summary>
        [InitializeOnLoadMethod]
        static void EnsureLibrary()
        {
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += () =>
            {
                // Every street sign and name tag is a TextMeshPro: don't stamp its "T" icon
                // over each one in the Scene and Game views when gizmos are on.
                GizmoUtility.SetIconEnabled(typeof(TMPro.TextMeshPro), false);
                // Only the library: the rest of the setup is committed, and Run() would
                // replace the open scene.
                if (!Library.UpToDate()) Library.Build();
                // A renderer from before a change to its passes: bring them up to date.
                var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(SettingsDir + "/Renderer.asset");
                if (renderer != null && !new[] { StencilFeature, CompanionFeature }.All(n => renderer.rendererFeatures.Any(f => f != null && f.name == n)))
                {
                    Layers();
                    Features(renderer);
                    EditorUtility.SetDirty(renderer);
                    AssetDatabase.SaveAssets();
                    Debug.Log("Porchlight: renderer passes updated");
                }
            };
        }

        [MenuItem("Porchlight/Build WebGL")]
        public static void BuildWebGL() => Build(BuildTarget.WebGL, "Builds/WebGL");

        [MenuItem("Porchlight/Build macOS")]
        public static void BuildMac() => Build(BuildTarget.StandaloneOSX, "Builds/macOS/Porchlight.app");

        // The desktop app (desktop.yml): Windows and macOS (both kinds of Mac), signing in
        // through the system browser to the live server, with the lantern for an icon and
        // `-porchlightVersion 0.0.N` for a version. Velopack and desktop/Launcher do the rest.

        [MenuItem("Porchlight/Build desktop app (Windows)")]
        public static void BuildWindowsApp()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor || Environment.GetEnvironmentVariable("PORCHLIGHT_NO_BURST") == "1") NoBurst("StandaloneWindows", "StandaloneWindows64");
            Build(BuildTarget.StandaloneWindows64, "Builds/Windows/Porchlight.exe", true);
        }

        [MenuItem("Porchlight/Build desktop app (macOS)")]
        public static void BuildMacApp()
        {
            MacUniversal();
            if (Application.platform != RuntimePlatform.OSXEditor || Environment.GetEnvironmentVariable("PORCHLIGHT_NO_BURST") == "1") NoBurst("StandaloneOSX");
            Build(BuildTarget.StandaloneOSX, DevBuild ? "Builds/macOS-dev/Porchlight Dev.app" : "Builds/macOS-app/Porchlight.app", true);
        }

        /// <summary>
        /// Burst links native code with the target system's own tools (Apple's, Microsoft's), so
        /// it can't build a Mac or Windows player anywhere else: built elsewhere (desktop.yml builds
        /// on Linux), or with PORCHLIGHT_NO_BURST=1, the jobs it would compile run as managed code.
        /// The settings file is the build machine's only (desktop.yml's is thrown away).
        /// </summary>
        static void NoBurst(params string[] targets)
        {
            foreach (var t in targets)
                File.WriteAllText($"ProjectSettings/BurstAotSettings_{t}.json",
                    "{\n  \"MonoBehaviour\": {\n    \"Version\": 4,\n    \"EnableBurstCompilation\": false\n  }\n}\n");
            AssetDatabase.Refresh();
            Debug.Log("Porchlight: Burst off for " + string.Join(", ", targets));
        }

        /// <summary>
        /// Both kinds of Mac in one app. The setting lives in the Mac build module, which only
        /// some editors have (CI's WebGL and Windows images don't): reached by name, so this
        /// file compiles without it.
        /// </summary>
        static void MacUniversal()
        {
            var settings = Type.GetType("UnityEditor.OSXStandalone.UserBuildSettings, UnityEditor.OSXStandalone.Extensions", false);
            var arch = settings?.GetProperty("architecture", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (arch == null)
            {
                Debug.LogWarning("Porchlight: no macOS build module here; building for this Mac's kind only");
                return;
            }
            arch.SetValue(null, Enum.Parse(arch.PropertyType, "x64ARM64"));
        }

        const string AppIconPath = "Assets/Porchlight/Branding/AppIcon.png";

        static void Desktop()
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-porchlightVersion");
            if (at >= 0 && at + 1 < args.Length) PlayerSettings.bundleVersion = args[at + 1];
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(AppIconPath);
            // Every size from the one picture (Unity scales it).
            var standalone = UnityEditor.Build.NamedBuildTarget.Standalone;
            // A dev server is plain http (desktop/dev-mac.sh's http://devbox:5173, chosen in a dev build's Settings), which Unity
            // refuses unless told. The live server is https, and its session is never sent to another (NativeSignIn).
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            if (icon != null) PlayerSettings.SetIcons(standalone, Enumerable.Repeat(icon, PlayerSettings.GetIconSizes(standalone, IconKind.Application).Length).ToArray(), IconKind.Application);
            else Debug.LogWarning("Porchlight: no app icon at " + AppIconPath);
        }

        const string StampPath = "Assets/Porchlight/Resources/Porchlight/BuildInfo.txt";

        /// <summary>
        /// Which release this is, for the game to show (App/BuildInfo.cs): CI passes `-porchlightVersion 0.0.N`
        /// (the desktop app, shown as v0.0.N) or `-porchlightRelease web.N` (the site), and
        /// `-porchlightCommit` with the commit. Built by hand it's "dev". The file isn't checked in.
        /// </summary>
        static void Stamp()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name)
            {
                int at = Array.IndexOf(args, name);
                return at >= 0 && at + 1 < args.Length ? args[at + 1].Trim() : null;
            }
            string version = Arg("-porchlightVersion");
            string release = Arg("-porchlightRelease") ?? (string.IsNullOrEmpty(version) ? "dev" : "v" + version);
            string commit = Arg("-porchlightCommit") ?? "";
            if (commit.Length > 7) commit = commit.Substring(0, 7);
            File.WriteAllText(StampPath, release + "\n" + commit + "\n");
            AssetDatabase.ImportAsset(StampPath, ImportAssetOptions.ForceUpdate);
            Debug.Log($"Porchlight: stamped {release} {commit}");
        }

        /// <summary>
        /// The desktop app's define; and PORCHLIGHT_NO_THREADS=1 in the environment builds a player that runs as the
        /// web build does, with no threads (towns ahead grown and built a share a frame), to try the web's way natively.
        /// </summary>
        static string[] Defines(bool desktop)
        {
            var d = new List<string>();
            if (desktop) d.Add("PORCHLIGHT_DESKTOP");
            if (desktop && DevBuild) d.Add("PORCHLIGHT_DEV");
            if (Environment.GetEnvironmentVariable("PORCHLIGHT_NO_THREADS") == "1") d.Add("PORCHLIGHT_NO_THREADS");
            return d.Count > 0 ? d.ToArray() : null;
        }

        /// <summary>
        /// `-porchlightDev` (desktop/dev-mac.sh): the desktop app for trying a dev server. Its server can be chosen
        /// (PORCHLIGHT_DEV; Platform.ServerChoosable), and it's another app to the system: "Porchlight Dev", with its
        /// own bundle id, so its own folder for the session and the chosen server, never the released app's.
        /// </summary>
        static bool DevBuild => Array.IndexOf(Environment.GetCommandLineArgs(), "-porchlightDev") >= 0;

        const string DEV_PRODUCT = "Porchlight Dev";
        const string DEV_BUNDLE = "com.joebad.porchlight.dev";

        static void Build(BuildTarget target, string path, bool desktop = false)
        {
            Run();
            if (desktop) Desktop();
            Stamp();
            bool dev = desktop && DevBuild;
            var standalone = UnityEditor.Build.NamedBuildTarget.Standalone;
            string product = PlayerSettings.productName, bundle = PlayerSettings.GetApplicationIdentifier(standalone);
            if (dev)
            {
                PlayerSettings.productName = DEV_PRODUCT;
                PlayerSettings.SetApplicationIdentifier(standalone, DEV_BUNDLE);
            }
            BuildReport report;
            try
            {
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = path,
                    target = target,
                    options = BuildOptions.None,
                    extraScriptingDefines = Defines(desktop),
                });
            }
            finally
            {
                // Back as they were: the project's own settings are the released app's.
                if (dev)
                {
                    PlayerSettings.productName = product;
                    PlayerSettings.SetApplicationIdentifier(standalone, bundle);
                }
            }
            var s = report.summary;
            Debug.Log($"Porchlight: build {s.result} in {s.totalTime} ({s.totalErrors} errors, {s.totalWarnings} warnings) → {path}");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
