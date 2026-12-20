using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopDualStylePbrTests
    {
        private const string DesktopScenePath = "Assets/Scenes/DesktopCompanion.unity";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => new WindowRect(0, 0, 1280, 720);
            public void SetWindowRect(int x, int y, int width, int height) { }
            public Vector2Int GetCursorScreenPos() => new Vector2Int(640, 360);
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = 640; cy = 360; cw = 1280; ch = 720; return true; }
            public bool IsFullscreenAppActive() => false;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
            public void ShowTrayIcon(string tooltip) { }
            public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false) { }
            public void HideTrayIcon() { }
            public bool RegisterSummonHotkey() => true;
            public void UnregisterSummonHotkey() { }
            public bool RegisterPushToTalkHotkey() => true;
            public void UnregisterPushToTalkHotkey() { }
            public string OpenFileDialog(string title, string filter, string defaultExt) => null;
            public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName) => null;
            public void ProcessNativeMessages() { }
            public void Dispose() { }
        }

        private sealed class FakeVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking => false;
            public string ActiveVoiceName => "StubVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) { }
            public void Stop() { }
            public void Dispose() { }
        }

        private sealed class FakeLlmProvider : ILlmProvider
        {
            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "Stub";
            public System.Threading.Tasks.Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, System.Threading.CancellationToken ct = default)
                => System.Threading.Tasks.Task.FromResult<IReadOnlyList<string>>(new[] { "stub" });
            public System.Threading.Tasks.Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, System.Threading.CancellationToken ct = default)
                => System.Threading.Tasks.Task.FromResult<IReadOnlyList<string>>(new[] { "stub" });
            public System.Threading.Tasks.Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, System.Threading.CancellationToken ct = default)
                => System.Threading.Tasks.Task.FromResult(true);
            public System.Threading.Tasks.Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, System.Threading.CancellationToken ct = default)
                => System.Threading.Tasks.Task.FromResult(new LlmChatResponse("ok", "ok", "neutral", "Idle", false, "Stub", 10f, "stub"));
        }

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private string _tempDir;
        private DefaultReflectionMode _prevReflectionMode;
        private Texture _prevReflectionTex;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiDualStyleTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _prevReflectionMode = RenderSettings.defaultReflectionMode;
            _prevReflectionTex = RenderSettings.customReflectionTexture;
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            RenderSettings.defaultReflectionMode = _prevReflectionMode;
            RenderSettings.customReflectionTexture = _prevReflectionTex;

            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;
            DesktopCompanionApp.SttProviderOverrideForTests = null;

            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_created[i]);
                }
            }
            _created.Clear();

            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            _created.Add(obj);
            return obj;
        }

        [Test]
        public void PbrShaders_CompileCleanly_AreSupported_HaveExpectedProperties_AndAreAlwaysIncluded()
        {
            string[] pbrShaderNames =
            {
                "JoyfulPascal/SemiRealisticSkinSSS",
                "JoyfulPascal/SemiRealisticHairAniso",
                "JoyfulPascal/SemiRealisticEyeCornea",
                "Universal Render Pipeline/Lit"
            };

            foreach (string sName in pbrShaderNames)
            {
                Shader shader = Shader.Find(sName);
                Assert.That(shader, Is.Not.Null, $"Shader not found: {sName}");
                Assert.That(shader.isSupported, Is.True, $"Shader unsupported: {sName}");
                Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, $"Shader compilation error in {sName}");
            }

            Shader skin = Shader.Find("JoyfulPascal/SemiRealisticSkinSSS");
            Assert.That(skin.FindPropertyIndex("_SssColor"), Is.GreaterThanOrEqualTo(0));
            Assert.That(skin.FindPropertyIndex("_SssStrength"), Is.GreaterThanOrEqualTo(0));
            Assert.That(skin.FindPropertyIndex("_WrapFactor"), Is.GreaterThanOrEqualTo(0));

            Shader hair = Shader.Find("JoyfulPascal/SemiRealisticHairAniso");
            Assert.That(hair.FindPropertyIndex("_PrimaryShift"), Is.GreaterThanOrEqualTo(0));
            Assert.That(hair.FindPropertyIndex("_SecondaryShift"), Is.GreaterThanOrEqualTo(0));
            Assert.That(hair.FindPropertyIndex("_TransmissionStrength"), Is.GreaterThanOrEqualTo(0));

            Shader eye = Shader.Find("JoyfulPascal/SemiRealisticEyeCornea");
            Assert.That(eye.FindPropertyIndex("_CorneaIor"), Is.GreaterThanOrEqualTo(0));
            Assert.That(eye.FindPropertyIndex("_IrisDepth"), Is.GreaterThanOrEqualTo(0));
            Assert.That(eye.FindPropertyIndex("_CatchlightBoost"), Is.GreaterThanOrEqualTo(0));

            UnityEngine.Object gsAsset = GraphicsSettings.GetGraphicsSettings();
            Assert.That(gsAsset, Is.Not.Null);
            var gsSo = new SerializedObject(gsAsset);
            SerializedProperty alwaysProp = gsSo.FindProperty("m_AlwaysIncludedShaders");
            Assert.That(alwaysProp, Is.Not.Null);

            var includedNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < alwaysProp.arraySize; i++)
            {
                if (alwaysProp.GetArrayElementAtIndex(i).objectReferenceValue is Shader s)
                {
                    includedNames.Add(s.name);
                }
            }

            foreach (string required in pbrShaderNames)
            {
                Assert.That(includedNames.Contains(required), Is.True,
                    $"AlwaysIncludedShaders missing '{required}'. Run DesktopScenePopulator / BuildWindowsX64 first.");
            }
        }

        [Test]
        public void AvatarStyleDetector_AutoAndExplicitModes_ClassifyAnimeAndPbrCorrectly()
        {
            Shader mtoonShader = Shader.Find("VRM10/Universal Render Pipeline/MToon10") ?? Shader.Find("JoyfulPascal/AAAAnimeFace");
            Shader urpLitShader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(mtoonShader, Is.Not.Null);
            Assert.That(urpLitShader, Is.Not.Null);

            GameObject animeRoot = Track(new GameObject("AnimeAvatarRoot"));
            var animeRend = animeRoot.AddComponent<MeshRenderer>();
            Material animeMat = Track(new Material(mtoonShader) { name = "mat_face" });
            animeRend.sharedMaterial = animeMat;

            AvatarStyleDetectionReport autoAnime = AvatarStyleDetector.DetectRenderProfile(animeRoot, AvatarRenderStyleMode.Auto);
            Assert.That(autoAnime.ResolvedProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));
            Assert.That(autoAnime.AnimeMaterialCount, Is.EqualTo(1));

            AvatarStyleDetectionReport forcedPbr = AvatarStyleDetector.DetectRenderProfile(animeRoot, AvatarRenderStyleMode.SemiRealisticPbr);
            Assert.That(forcedPbr.ResolvedProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));

            GameObject pbrRoot = Track(new GameObject("PbrAvatarRoot"));
            var pbrRend = pbrRoot.AddComponent<MeshRenderer>();
            Material pbrMat = Track(new Material(urpLitShader) { name = "mat_skin" });
            pbrRend.sharedMaterial = pbrMat;

            AvatarStyleDetectionReport autoPbr = AvatarStyleDetector.DetectRenderProfile(pbrRoot, AvatarRenderStyleMode.Auto);
            Assert.That(autoPbr.ResolvedProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));
            Assert.That(autoPbr.PbrMaterialCount, Is.EqualTo(1));
            Assert.That(autoPbr.AnimeMaterialCount, Is.EqualTo(0));

            AvatarStyleDetectionReport forcedAnime = AvatarStyleDetector.DetectRenderProfile(pbrRoot, AvatarRenderStyleMode.AnimeToon);
            Assert.That(forcedAnime.ResolvedProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));

            Assert.That(AvatarStyleProfileHelper.NormalizeMode("anime cel"), Is.EqualTo("AnimeToon"));
            Assert.That(AvatarStyleProfileHelper.NormalizeMode("Semi-Real PBR"), Is.EqualTo("SemiRealisticPBR"));
            Assert.That(AvatarStyleProfileHelper.NormalizeMode("'; alert(1);"), Is.EqualTo("Auto"));
        }

        [Test]
        public void MiyukiPbrMaterialUtility_BidirectionalSwitch_PreservesOriginalShadersTexturesAndReceiveShadows()
        {
            Shader mtoonShader = Shader.Find("VRM10/Universal Render Pipeline/MToon10");
            Shader aaaFaceShader = Shader.Find("JoyfulPascal/AAAAnimeFace");
            Shader aaaHairShader = Shader.Find("JoyfulPascal/AAAAnimeHair");
            Shader aaaEyeShader = Shader.Find("JoyfulPascal/AAAAnimeEye");
            Shader aaaToonShader = Shader.Find("JoyfulPascal/AAAAnimeToon");
            Assert.That(mtoonShader, Is.Not.Null);
            Assert.That(aaaFaceShader, Is.Not.Null);
            Assert.That(aaaHairShader, Is.Not.Null);
            Assert.That(aaaEyeShader, Is.Not.Null);
            Assert.That(aaaToonShader, Is.Not.Null);

            Texture2D skinTex = Track(new Texture2D(4, 4));
            Texture2D hairTex = Track(new Texture2D(4, 4));
            Texture2D eyeTex = Track(new Texture2D(4, 4));
            Texture2D uniformTex = Track(new Texture2D(4, 4));
            Texture2D capeTex = Track(new Texture2D(4, 4));

            GameObject root = Track(new GameObject("TestAvatarRoot"));
            Renderer skinR = CreateSubRenderer(root, "Face", aaaFaceShader, "mat_face_skin", skinTex, out Material skinMat);
            Renderer hairR = CreateSubRenderer(root, "Hair", aaaHairShader, "mat_hair_main", hairTex, out Material hairMat);
            Renderer eyeR = CreateSubRenderer(root, "Eye", aaaEyeShader, "mat_face_eye", eyeTex, out Material eyeMat);
            Renderer uniR = CreateSubRenderer(root, "Uniform", aaaToonShader, "mat_uniform_skirt", uniformTex, out Material uniMat);
            Renderer capeR = CreateSubRenderer(root, "Cape", mtoonShader, "mat_custom_cape", capeTex, out Material capeMat);
            if (capeMat.HasProperty("_AlphaMode")) capeMat.SetInt("_AlphaMode", 2);
            capeMat.EnableKeyword("_ALPHABLEND_ON");
            capeMat.renderQueue = (int)RenderQueue.Transparent;
            Texture2D skinEmissionTex = Track(new Texture2D(4, 4));
            if (skinMat.HasProperty("_EmissionMap")) skinMat.SetTexture("_EmissionMap", skinEmissionTex);
            bool origCapeDepthOnly = capeMat.GetShaderPassEnabled("DepthOnly");
            string origCapeRenderType = capeMat.GetTag("RenderType", false, string.Empty);

            skinR.receiveShadows = false;
            hairR.receiveShadows = false;
            eyeR.receiveShadows = false;
            uniR.receiveShadows = false;
            capeR.receiveShadows = false;
            int origSkinQueue = skinMat.renderQueue;
            int origCapeQueue = capeMat.renderQueue;

            MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(root);

            Assert.That(skinMat.shader.name, Is.EqualTo("JoyfulPascal/SemiRealisticSkinSSS"));
            Assert.That(hairMat.shader.name, Is.EqualTo("JoyfulPascal/SemiRealisticHairAniso"));
            Assert.That(eyeMat.shader.name, Is.EqualTo("JoyfulPascal/SemiRealisticEyeCornea"));
            Assert.That(uniMat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(capeMat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(capeMat.GetShaderPassEnabled("DepthOnly"), Is.False);
            Assert.That(capeMat.GetTag("RenderType", false, string.Empty), Is.EqualTo("Transparent"));
            Assert.That(skinMat.GetTexture("_BaseMap"), Is.SameAs(skinTex));
            Assert.That(hairMat.GetTexture("_BaseMap"), Is.SameAs(hairTex));
            Assert.That(eyeMat.GetTexture("_BaseMap"), Is.SameAs(eyeTex));
            Assert.That(uniMat.GetTexture("_BaseMap"), Is.SameAs(uniformTex));
            Assert.That(capeMat.GetTexture("_BaseMap"), Is.SameAs(capeTex));
            Assert.That(skinR.receiveShadows, Is.True);
            Assert.That(hairR.receiveShadows, Is.True);

            MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(root);

            Assert.That(skinMat.shader, Is.SameAs(aaaFaceShader));
            Assert.That(hairMat.shader, Is.SameAs(aaaHairShader));
            Assert.That(eyeMat.shader, Is.SameAs(aaaEyeShader));
            Assert.That(uniMat.shader, Is.SameAs(aaaToonShader));
            Assert.That(capeMat.shader, Is.SameAs(mtoonShader));
            Assert.That(skinMat.renderQueue, Is.EqualTo(origSkinQueue));
            Assert.That(capeMat.renderQueue, Is.EqualTo(origCapeQueue));
            Assert.That(capeMat.GetShaderPassEnabled("DepthOnly"), Is.EqualTo(origCapeDepthOnly));
            Assert.That(capeMat.GetTag("RenderType", false, string.Empty), Is.EqualTo(origCapeRenderType));
            if (skinMat.HasProperty("_EmissionMap")) Assert.That(skinMat.GetTexture("_EmissionMap"), Is.SameAs(skinEmissionTex));
            if (skinMat.HasProperty("_OcclusionMap")) Assert.That(skinMat.GetTexture("_OcclusionMap"), Is.Null);
            Assert.That(skinR.receiveShadows, Is.False);
            Assert.That(hairR.receiveShadows, Is.False);
            Assert.That(eyeR.receiveShadows, Is.False);
            // Round L2: dedicated Body/Clothing renderers (Uniform, DressShirt, CozyKnit, CrystalIdol) receive soft shadows
            Assert.That(uniR.receiveShadows, Is.True);
            Assert.That(capeR.receiveShadows, Is.False);
        }

        [Test]
        public void MiyukiIblProbeController_Generates64x64CubemapsPerPeriod_AndCleansUpOnDestroy()
        {
            GameObject host = new GameObject("TestIblHost");
            var probeCtrl = host.AddComponent<MiyukiIblProbeController>();

            probeCtrl.SetPbrIblActive(true, WorkPeriod.Morning, "Studio Dark");
            Assert.That(probeCtrl.IsIblActive, Is.True);
            Assert.That(probeCtrl.ActiveCubemap, Is.Not.Null);
            Assert.That(probeCtrl.ActiveCubemap.width, Is.EqualTo(64));
            Assert.That(probeCtrl.Probe.enabled, Is.True);
            Assert.That(RenderSettings.defaultReflectionMode, Is.EqualTo(DefaultReflectionMode.Custom));
            Assert.That(RenderSettings.customReflectionTexture, Is.SameAs(probeCtrl.ActiveCubemap));
            Color morningTop = probeCtrl.ActiveCubemap.GetPixel(CubemapFace.PositiveY, 32, 32);

            probeCtrl.SetPbrIblActive(true, WorkPeriod.Sunset, "Sunset Warmth");
            Color sunsetHorizon = probeCtrl.ActiveCubemap.GetPixel(CubemapFace.PositiveZ, 32, 32);
            probeCtrl.EnsureForWorkPeriod(WorkPeriod.Sunset);
            Assert.That(probeCtrl.LastEnvironmentPreset, Is.EqualTo("Sunset Warmth"),
                "EnsureForWorkPeriod(period) without preset arg must preserve active environmentPreset.");
            probeCtrl.SetPbrIblActive(true, WorkPeriod.Night, "Midnight Neon");
            Color nightTop = probeCtrl.ActiveCubemap.GetPixel(CubemapFace.PositiveY, 32, 32);
            probeCtrl.SetPbrIblActive(true, WorkPeriod.Noon, "Daylight Sun");
            Color noonTop = probeCtrl.ActiveCubemap.GetPixel(CubemapFace.PositiveY, 32, 32);

            Assert.That(morningTop, Is.Not.EqualTo(nightTop));
            Assert.That(noonTop, Is.Not.EqualTo(sunsetHorizon));

            probeCtrl.SetPbrIblActive(false, WorkPeriod.Noon, "Daylight Sun");
            Assert.That(probeCtrl.IsIblActive, Is.False);
            Assert.That(probeCtrl.Probe.enabled, Is.False);
            Assert.That(RenderSettings.defaultReflectionMode, Is.EqualTo(DefaultReflectionMode.Skybox));

            Cubemap createdCube = probeCtrl.ActiveCubemap;
            UnityEngine.Object.DestroyImmediate(host);
            Assert.That(createdCube == null, Is.True, "Cubemap must be destroyed in OnDestroy.");
        }

        [Test]
        public void DesktopSceneBridge_AndUrpSetup_SwitchBetweenAnimeToonAndSemiRealisticPbrCleanly()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var urpSetup = UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>();
            var volume = UnityEngine.Object.FindAnyObjectByType<Volume>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(urpSetup, Is.Not.Null);
            Assert.That(volume, Is.Not.Null);

            try
            {
                bridge.SetAvatarRenderStyle("Auto");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon),
                    "Default shiba_miyuki.vrm must auto-detect as AnimeToon.");
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
                Assert.That(volume.sharedProfile.TryGet<Tonemapping>(out var tm), Is.True);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.Neutral));

                bridge.SetAvatarRenderStyle("SemiRealisticPBR");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.ACES));
                Assert.That(bridge.IblProbeController, Is.Not.Null);
                Assert.That(bridge.IblProbeController.IsIblActive, Is.True);

                bridge.SetAvatarRenderStyle("Auto");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.Neutral));
                Assert.That(bridge.IblProbeController.IsIblActive, Is.False);
            }
            finally
            {
                bridge.SetAvatarRenderStyle("Auto");
            }
        }

        [Test]
        public void CompanionBackupSerializer_AvatarRenderStyle_RoundTripsAndSanitizes()
        {
            var bundle = new CompanionBackupBundleDto();
            Assert.That(bundle.settings.avatarRenderStyle, Is.EqualTo("Auto"));

            bundle.settings.avatarRenderStyle = "SemiRealisticPBR";
            string json = CompanionBackupSerializer.ExportJson(bundle, prettyPrint: false);
            Assert.That(json, Does.Contain("SemiRealisticPBR"));

            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto imported, out string err), Is.True, err);
            Assert.That(imported.settings.avatarRenderStyle, Is.EqualTo("SemiRealisticPBR"));

            CompanionSettingsDto sanitizedAlias = CompanionBackupSerializer.SanitizeCompanionSettings(
                new CompanionSettingsDto { avatarRenderStyle = "anime cel" });
            Assert.That(sanitizedAlias.avatarRenderStyle, Is.EqualTo("AnimeToon"));

            CompanionSettingsDto sanitizedBad = CompanionBackupSerializer.SanitizeCompanionSettings(
                new CompanionSettingsDto { avatarRenderStyle = "<script>evil()</script>" });
            Assert.That(sanitizedBad.avatarRenderStyle, Is.EqualTo("Auto"));
        }

        [Test]
        public void DesktopCompanionApp_ModulesCountIs8_UiCycleWorks_AndZeroDllImportInUi()
        {
            string uiDir = Path.Combine(Application.dataPath, "Scripts", "UI");
            foreach (string csFile in Directory.GetFiles(uiDir, "*.cs", SearchOption.AllDirectories))
            {
                string src = File.ReadAllText(csFile);
                Assert.That(src, Does.Not.Contain("DllImport"), $"DllImport forbidden in UI file: {csFile}");
            }

            var camGo = Track(new GameObject("TestDualStyleCam"));
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var appGo = Track(new GameObject("TestDualStyleApp"));
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
            DesktopCompanionApp.LlmProviderOverrideForTests = new FakeLlmProvider();

            var app = appGo.AddComponent<DesktopCompanionApp>();
            try
            {
                app.InitializeApp();
                Assert.That(app.IsInitialized, Is.True);
                Assert.That(app.Modules.Count, Is.EqualTo(15));

                DesktopUiView view = app.CompanionUi.View;
                Assert.That(view, Is.Not.Null);
                Assert.That(view.HoverDockRect.sizeDelta.x, Is.LessThanOrEqualTo(440f));
                Assert.That(view.RenderStyleCycleButton, Is.Not.Null);
                Assert.That(view.RenderStyleCycleLabel.text, Is.EqualTo("Auto"));

                view.RenderStyleCycleButton.onClick.Invoke();
                Assert.That(app.Storage.LoadCompanionSettings().avatarRenderStyle, Is.EqualTo("AnimeToon"));
                Assert.That(view.RenderStyleCycleLabel.text, Is.EqualTo("Anime Cel"));

                view.RenderStyleCycleButton.onClick.Invoke();
                Assert.That(app.Storage.LoadCompanionSettings().avatarRenderStyle, Is.EqualTo("SemiRealisticPBR"));
                Assert.That(view.RenderStyleCycleLabel.text, Is.EqualTo("Semi-Real PBR"));

                view.RenderStyleCycleButton.onClick.Invoke();
                Assert.That(app.Storage.LoadCompanionSettings().avatarRenderStyle, Is.EqualTo("Auto"));
                Assert.That(view.RenderStyleCycleLabel.text, Is.EqualTo("Auto"));
            }
            finally
            {
                app.ShutdownApp();
            }
        }

        [Test]
        public void HybridVrm_TransparentUrpLitMaterials_PreserveRenderTargetAlphaAndDisableEmptyQuadSpecular()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            Shader aaaFace = Shader.Find("JoyfulPascal/AAAAnimeFace");
            Assert.That(urpLit, Is.Not.Null, "Universal Render Pipeline/Lit shader required.");
            Assert.That(aaaFace, Is.Not.Null, "JoyfulPascal/AAAAnimeFace shader required.");

            var root = Track(new GameObject("HybridPilotRoot"));
            var dummyTex = Track(new Texture2D(4, 4, TextureFormat.RGBA32, false));

            CreateSubRenderer(root, "Face", aaaFace, "studio.face_skin", dummyTex, out _);
            CreateSubRenderer(root, "Armor", urpLit, "mat.armor_obsidian_carbon", dummyTex, out Material armorMat);
            CreateSubRenderer(root, "Cornea", urpLit, "Eyes_Cornea", null, out Material corneaMat);
            CreateSubRenderer(root, "HoloFin", urpLit, "mat.holo_fin_cyan", dummyTex, out Material holoFinMat);
            CreateSubRenderer(root, "AdditiveGlow", urpLit, "mat.wing_additive_glow", dummyTex, out Material additiveMat);

            // Simulate UniGLTF's UrpBaseShaderContext defaults (omits _DstBlendAlpha -> 0, leaves _BlendModePreserveSpecular -> 1)
            armorMat.SetFloat("_Surface", 0f);
            armorMat.SetFloat("_SrcBlend", (float)BlendMode.One);
            armorMat.SetFloat("_DstBlend", (float)BlendMode.Zero);
            armorMat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            armorMat.SetFloat("_DstBlendAlpha", (float)BlendMode.Zero);

            foreach (Material m in new[] { corneaMat, holoFinMat })
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f); // Alpha
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                m.SetFloat("_DstBlendAlpha", (float)BlendMode.Zero);
                if (m.HasProperty("_BlendModePreserveSpecular")) m.SetFloat("_BlendModePreserveSpecular", 1f);
            }

            additiveMat.SetFloat("_Surface", 1f);
            additiveMat.SetFloat("_Blend", 2f); // Additive
            additiveMat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            additiveMat.SetFloat("_DstBlendAlpha", (float)BlendMode.Zero);

            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(root);

            // Opaque PBR material must stay untouched
            Assert.That(armorMat.GetFloat("_Surface"), Is.EqualTo(0f));
            Assert.That(armorMat.GetFloat("_DstBlendAlpha"), Is.EqualTo((float)BlendMode.Zero));

            // Transparent Alpha PBR materials must preserve RT alpha and disable empty-quad specular sheen
            foreach (Material m in new[] { corneaMat, holoFinMat })
            {
                Assert.That(m.GetFloat("_SrcBlendAlpha"), Is.EqualTo((float)BlendMode.One), m.name);
                Assert.That(m.GetFloat("_DstBlendAlpha"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha), m.name);
                if (m.HasProperty("_BlendModePreserveSpecular"))
                {
                    Assert.That(m.GetFloat("_BlendModePreserveSpecular"), Is.EqualTo(0f), m.name);
                }
            }

            // Additive transparent PBR must keep additive alpha blend
            Assert.That(additiveMat.GetFloat("_SrcBlendAlpha"), Is.EqualTo((float)BlendMode.One));
            Assert.That(additiveMat.GetFloat("_DstBlendAlpha"), Is.EqualTo((float)BlendMode.One));
        }

        [Test]
        public void AutoCalibrateFromAvatar_WithPoseCompositor_IsSeatedInvariant_WingSafe_AndAppliesSeatedOffset()
        {
            var root = Track(new GameObject("TallWingedVrm"));
            var hips = new GameObject("J_Bip_C_Hips").transform;
            hips.SetParent(root.transform, false);
            hips.localPosition = new Vector3(0f, 0.96f, 0f);

            var upperChest = new GameObject("J_Bip_C_UpperChest").transform;
            upperChest.SetParent(hips, false);
            upperChest.localPosition = new Vector3(0f, 0.36f, 0f);

            var lEye = new GameObject("J_Adj_L_FaceEye").transform;
            lEye.SetParent(upperChest, false);
            lEye.localPosition = new Vector3(-0.03f, 0.30f, 0f); // standing y = 1.62

            var rEye = new GameObject("J_Adj_R_FaceEye").transform;
            rEye.SetParent(upperChest, false);
            rEye.localPosition = new Vector3(0.03f, 0.30f, 0f);

            var wingGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wingGo.name = "Holo_Wing_Fin_L";
            wingGo.transform.SetParent(upperChest, false);
            wingGo.transform.localPosition = new Vector3(-0.35f, 0.45f, -0.45f);
            wingGo.transform.localScale = new Vector3(0.20f, 1.20f, 0.30f); // extends far above head & behind torso

            var comp = new MiyukiAvatarPoseCompositor();
            comp.HipsBone = hips;
            comp.CaptureRestPoses(root.transform, null, null);

            // Now crouch hips into a seated pose (-0.42m) before calling AutoCalibrateFromAvatar
            hips.localPosition = new Vector3(0f, 0.54f, -0.10f);

            AvatarCalibrationProfile detected = AvatarCalibrationProfile.AutoCalibrateFromAvatar(root, null, comp);
            Assert.That(detected.seatHeightOffsetMeters, Is.EqualTo(-0.10f).Within(0.002f),
                "Rest-pose-aware auto-calibration must ignore live seated crouch.");
            Assert.That(detected.eyeLevelOffsetMeters, Is.EqualTo(0.14f).Within(0.002f));
            Assert.That(detected.detectedHeightMeters, Is.EqualTo(1.785f).Within(0.02f),
                "Tall wings must not inflate skeletal detectedHeightMeters.");
            Assert.That(detected.chairForwardOffsetMeters, Is.GreaterThan(0.02f).And.LessThanOrEqualTo(0.09f),
                "Back wings must compute automatic positive chair-clearance forward offset.");
            Assert.That(hips.localPosition.y, Is.EqualTo(0.54f).Within(0.001f),
                "Live posed transform must be restored after rest-pose measurement.");

            // Verify seated offsets actually take effect on lower-body seated clips (includesLowerBodyPose = true)
            comp.SetSeatHeightOffsetMeters(-0.08f);
            comp.SetChairForwardOffsetMeters(0.05f);
            var seatedClips = new List<MiyukiRuntimeGestureClip>
            {
                new MiyukiRuntimeGestureClip
                {
                    name = "Seated_Idle_Breathe",
                    duration = 1f,
                    loop = true,
                    includesLowerBodyPose = true,
                    tracks =
                    {
                        new MiyukiRuntimeBoneTrack
                        {
                            humanoidBone = "hips",
                            boneTransform = hips,
                            times = new[] { 0f, 1f },
                            rotations = new[] { Quaternion.identity, Quaternion.identity },
                            localPositions = new[] { new Vector3(0f, 0.50f, -0.10f), new Vector3(0f, 0.50f, -0.10f) }
                        }
                    }
                }
            };
            comp.BuildGestureLookup(seatedClips);
            comp.EvaluateClipPoseImmediate(root.transform, null, "Seated_Idle_Breathe", 0.5f, isSeatedMode: true, currentGesture: "Seated_Idle_Breathe");
            Assert.That(hips.localPosition.y, Is.EqualTo(0.42f).Within(0.001f));
            Assert.That(hips.localPosition.z, Is.EqualTo(-0.05f).Within(0.001f));
        }

        [Test]
        public void PerAvatarCalibration_BackupRoundTrip_AndMvEyeFraming_WorkCleanly()
        {
            var settings = new CompanionSettingsDto();
            var pilotCalib = new AvatarCalibrationProfile
            {
                seatHeightOffsetMeters = -0.09f,
                eyeLevelOffsetMeters = 0.14f,
                teacupGripOffsetMeters = 0.04f,
                chairForwardOffsetMeters = 0.06f
            };
            settings.ApplyCalibrationProfile(pilotCalib);
            settings.UpsertAvatarCalibration("ete_aerial_pilot_unity_hybrid_pbr.vrm", pilotCalib);

            var bundle = new CompanionBackupBundleDto
            {
                settings = settings,
                desktopSettings = new DesktopSettingsDto()
            };
            string json = CompanionBackupSerializer.ExportJson(bundle);
            bool parsedOk = CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto restored, out string err);
            Assert.That(parsedOk, Is.True, err);
            Assert.That(restored.settings.TryGetSavedAvatarCalibration("ete_aerial_pilot_unity_hybrid_pbr.vrm", out var restoredPilot), Is.True);
            Assert.That(restoredPilot.seatHeightOffsetMeters, Is.EqualTo(-0.09f).Within(0.001f));
            Assert.That(restoredPilot.chairForwardOffsetMeters, Is.EqualTo(0.06f).Within(0.001f));
            Assert.That(restored.settings.TryGetSavedAvatarCalibration("shiba_miyuki.vrm", out _), Is.False);

            // Verify 8-arg ComputeBuiltInMvShot shifts Shot 3 vertically by exact eyeLevelOffsetMeters
            MiyukiCameraDirector.ComputeBuiltInMvShot(3, 0.5f, Vector3.zero, 0f, out Vector3 p0, out Vector3 t0, out _, 0f);
            MiyukiCameraDirector.ComputeBuiltInMvShot(3, 0.5f, Vector3.zero, 0f, out Vector3 p1, out Vector3 t1, out _, 0.14f);
            Assert.That(p1.y - p0.y, Is.EqualTo(0.14f).Within(0.0001f));
            Assert.That(t1.y - t0.y, Is.EqualTo(0.14f).Within(0.0001f));
        }

        [Test]
        public void Round2V1_ShadersUseClusterLightLoopAndLightLayers_AndNewShadersCompileCleanly()
        {
            string shadersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "packages-shared", "com.joyfulpascal.miyuki.core", "Shaders"));
            string[] migratedShaders =
            {
                "MiyukiAAAAnimeFace.shader",
                "MiyukiAAAAnimeHair.shader",
                "MiyukiAAAAnimeToon.shader",
                "MiyukiAnimeCelToon.shader",
                "MiyukiMToonBangs.shader",
                "MiyukiMToonBrowThroughBangs.shader"
            };

            foreach (string fname in migratedShaders)
            {
                string src = File.ReadAllText(Path.Combine(shadersDir, fname));
                Assert.That(src, Does.Not.Contain(" _FORWARD_PLUS"), $"{fname} must migrate from deprecated _FORWARD_PLUS pragma.");
                Assert.That(src, Does.Contain("_CLUSTER_LIGHT_LOOP"), $"{fname} must declare _CLUSTER_LIGHT_LOOP.");
                Assert.That(src, Does.Contain("_LIGHT_LAYERS"), $"{fname} must declare _LIGHT_LAYERS.");
            }

            string contactShaderPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "packages-shared", "com.joyfulpascal.miyuki.core", "Shaders", "MiyukiContactShadow.shader"));
            string contactSrc = File.ReadAllText(contactShaderPath);
            Assert.That(contactSrc, Does.Contain("Blend DstColor Zero, Zero One"), "Contact shadow must use alpha-safe multiplicative blending.");

            string[] round2Shaders =
            {
                "JoyfulPascal/PanoramicSkybox",
                "JoyfulPascal/MiyukiArchitecturalStage",
                "JoyfulPascal/ContactShadow"
            };
            foreach (string sName in round2Shaders)
            {
                Shader sh = Shader.Find(sName);
                Assert.That(sh, Is.Not.Null, $"Missing Round 2 shader: {sName}");
                Assert.That(sh.isSupported, Is.True, $"Unsupported Round 2 shader: {sName}");
                Assert.That(ShaderUtil.ShaderHasError(sh), Is.False, $"Shader compile error in {sName}");
            }

            UnityEngine.Object gsAsset = GraphicsSettings.GetGraphicsSettings();
            var gsSo = new SerializedObject(gsAsset);
            SerializedProperty alwaysProp = gsSo.FindProperty("m_AlwaysIncludedShaders");
            var included = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < alwaysProp.arraySize; i++)
            {
                if (alwaysProp.GetArrayElementAtIndex(i).objectReferenceValue is Shader s) included.Add(s.name);
            }
            Assert.That(included.Contains("JoyfulPascal/PanoramicSkybox"), Is.True);
            Assert.That(included.Contains("JoyfulPascal/MiyukiArchitecturalStage"), Is.True);
        }

        [Test]
        public void Round2V1_PbrLightLayer2Isolation_Hdri256Probe_ContactShadowTorso_AndDesktopAcesClamp()
        {
            // 1. Light Layer 2 bit applied to PBR renderers & losslessly restored on AnimeToon
            var avatar = Track(new GameObject("TestPbrLayerAvatar"));
            Shader mtoon = Shader.Find("VRM10/Universal Render Pipeline/MToon10") ?? Shader.Find("Universal Render Pipeline/Lit");
            var tex = Track(new Texture2D(4, 4));
            Renderer skinR = CreateSubRenderer(avatar, "FaceMesh", mtoon, "miyuki_face_skin", tex, out _);
            uint origMask = skinR.renderingLayerMask;

            MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(avatar);
            Assert.That((skinR.renderingLayerMask & MiyukiPbrMaterialUtility.PbrCharacterLightLayerBit) != 0u, Is.True,
                "PBR renderers must include URP Rendering Layer 2.");

            MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(avatar);
            Assert.That(skinR.renderingLayerMask, Is.EqualTo(origMask), "Restoring AnimeToon must restore exact renderingLayerMask.");

            // 2. 512x512 GGX HDRI probe + 64x64 ActiveCubemap identity + FrontFillLight Layer 2 isolation
            var iblHost = Track(new GameObject("TestRound2IblHost"));
            var ibl = iblHost.AddComponent<MiyukiIblProbeController>();
            ibl.SetPbrIblActive(true, WorkPeriod.Night, "Studio Dark", enableFrontFill: true, tonemapComp: 1.14f);
            Assert.That(ibl.ActiveCubemap, Is.Not.Null);
            Assert.That(ibl.ActiveCubemap.width, Is.EqualTo(64));
            Assert.That(RenderSettings.customReflectionTexture, Is.SameAs(ibl.ActiveCubemap));
            Assert.That(ibl.ActiveHdriCubemap, Is.Not.Null, "Bundled 512x512 HDRI cubemap must load from Resources/HDRI.");
            Assert.That(ibl.ActiveHdriCubemap.width, Is.EqualTo(512));
            Assert.That(ibl.Probe.customBakedTexture, Is.SameAs(ibl.ActiveHdriCubemap));
            Assert.That(ibl.FrontFillLight, Is.Not.Null);
            Assert.That(ibl.FrontFillLight.enabled, Is.True);
            var urpLightData = ibl.FrontFillLight.GetComponent<UniversalAdditionalLightData>();
            Assert.That(urpLightData, Is.Not.Null);
            Assert.That((uint)urpLightData.renderingLayers, Is.EqualTo(MiyukiPbrMaterialUtility.PbrCharacterLightLayerBit),
                "MiyukiPbrFrontFillLight must be strictly isolated to Light Layer 2.");
            Assert.That(Shader.GetGlobalFloat("_MiyukiPbrTonemapComp"), Is.EqualTo(1.14f).Within(0.001f));
            ibl.SetPbrIblActive(false, WorkPeriod.Night, "Studio Dark");

            // 3. ContactShadow 3rd torso drop-shadow oval + SetCaptureHidden
            var csHost = Track(new GameObject("TestContactShadowHost"));
            var cs = csHost.AddComponent<MiyukiContactShadow>();
            var lf = Track(new GameObject("LF")).transform; lf.position = new Vector3(-0.12f, 0.05f, 0f);
            var rf = Track(new GameObject("RF")).transform; rf.position = new Vector3(0.12f, 0.05f, 0f);
            cs.UpdateContactShadows(csHost.transform, lf, rf, null, null, isOverlayOrAr: false, isSeated: false, restFootMinLocalY: 0.05f);
            Assert.That(cs.TorsoShadowRenderer, Is.Not.Null);
            Assert.That(cs.TorsoShadowRenderer.enabled, Is.True);
            cs.SetCaptureHidden(true);
            Assert.That(cs.TorsoShadowRenderer.enabled, Is.False);
            Assert.That(cs.AreShadowsVisible, Is.False);

            // 4. Desktop ACES ColorAdjustments contrast clamp under SemiRealisticPBR
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var volume = UnityEngine.Object.FindAnyObjectByType<Volume>();
            try
            {
                bridge.SetAvatarRenderStyle("SemiRealisticPBR");
                Assert.That(volume.sharedProfile.TryGet<ColorAdjustments>(out var colorAdj), Is.True);
                Assert.That(colorAdj.contrast.value, Is.LessThanOrEqualTo(8.0f),
                    "Desktop anime contrast must clamp under ACES PBR to prevent muddy crushed skin.");
                bridge.SetAvatarRenderStyle("Auto");
                Assert.That(colorAdj.contrast.value, Is.EqualTo(14.0f).Within(0.5f),
                    "Returning to AnimeToon must restore calibrated Desktop HDR anime contrast (14.0).");
                Assert.That(colorAdj.saturation.value, Is.EqualTo(9.0f).Within(0.5f),
                    "Returning to AnimeToon must restore calibrated Desktop HDR anime saturation (9.0).");
            }
            finally
            {
                bridge.SetAvatarRenderStyle("Auto");
            }
        }

        [Test]
        public void Round2V2_AuthoredStages_AreBakedWithArchitecturalShader_CyclesGi_AndPreserveCozyDeskLock()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var envDir = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(envDir, Is.Not.Null);

            // 1. Default preset remains CozyStudyDesk and stays 100% JoyfulPascal/AnimeCelToon
            Transform cozyRoot = backdrop.transform.Find("CozyStudyDeskRoot");
            Assert.That(cozyRoot, Is.Not.Null);
            Assert.That(cozyRoot.gameObject.activeSelf, Is.True);
            foreach (MeshRenderer mr in cozyRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                foreach (Material m in mr.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    Assert.That(m.shader.name, Is.Not.EqualTo("JoyfulPascal/MiyukiArchitecturalStage"),
                        "CozyStudyDesk lock violated: CozyStudyDeskRoot must never use MiyukiArchitecturalStage.");
                }
            }

            // 2. All 3 Blender-authored stages exist (inactive by default), > 2500 tris, Cycles GI + practical lights
            string[] stageRoots = { "ModernLoftRoot", "CafeWindowRoot", "NightBalconyRoot" };
            foreach (string rootName in stageRoots)
            {
                Transform stageTf = backdrop.transform.Find(rootName);
                Assert.That(stageTf, Is.Not.Null, $"Missing pre-baked authored stage: {rootName}");
                Assert.That(stageTf.gameObject.activeSelf, Is.False, $"{rootName} must start inactive by default.");

                int triCount = 0;
                int archMatCount = 0;
                int giBakedCount = 0;
                foreach (MeshFilter mf in stageTf.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf != null && mf.sharedMesh != null) triCount += mf.sharedMesh.triangles.Length / 3;
                }
                foreach (MeshRenderer mr in stageTf.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Assert.That(mr.gameObject.name, Is.Not.EqualTo("Window_Glass"), $"{rootName} must not collide with CozyStudyDesk Window_Glass.");
                    Assert.That(mr.gameObject.name, Is.Not.EqualTo("Window_Skyline"), $"{rootName} must not collide with CozyStudyDesk Window_Skyline.");
                    foreach (Material m in mr.sharedMaterials)
                    {
                        if (m == null || m.shader == null) continue;
                        if (m.shader.name == "JoyfulPascal/MiyukiArchitecturalStage")
                        {
                            archMatCount++;
                            if (m.HasProperty("_UseBakedGi") && m.GetFloat("_UseBakedGi") > 0.5f &&
                                m.GetTexture("_GiDayMap") != null &&
                                m.GetTexture("_GiSunsetMap") != null &&
                                m.GetTexture("_GiNightMap") != null)
                            {
                                giBakedCount++;
                            }
                        }
                    }
                }
                Light[] lights = stageTf.GetComponentsInChildren<Light>(true);
                Assert.That(triCount, Is.GreaterThan(2500), $"{rootName} authored mesh triangle count too low ({triCount}).");
                Assert.That(archMatCount, Is.GreaterThanOrEqualTo(5), $"{rootName} must use MiyukiArchitecturalStage materials.");
                Assert.That(giBakedCount, Is.GreaterThanOrEqualTo(3), $"{rootName} must wire Cycles OIDN Day/Sunset/Night GI maps.");
                Assert.That(lights.Length, Is.GreaterThanOrEqualTo(3), $"{rootName} must include >= 3 Forward+ practical lights.");
            }

            // 3. Multi-stage horizon fog & rain glass activate on NightBalcony/ModernLoft and zero cleanly on CozyStudyDesk
            try
            {
                backdrop.SetPreset(StudioBackdropPreset.NightBalcony);
                envDir.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                Assert.That(Shader.GetGlobalFloat("_MiyukiFogDensity"), Is.GreaterThan(0.01f),
                    "NightBalcony should enable atmospheric horizon fog.");

                backdrop.SetPreset(StudioBackdropPreset.ModernLoft);
                envDir.SetWeatherPreset(WeatherPreset.LightRain, immediate: true);
                Assert.That(Shader.GetGlobalFloat("_MiyukiRainGlassIntensity"), Is.GreaterThan(0.5f),
                    "ModernLoft must drive _MiyukiRainGlassIntensity during LightRain.");

                backdrop.SetPreset(StudioBackdropPreset.CozyStudyDesk);
                envDir.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
                envDir.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                Assert.That(Shader.GetGlobalFloat("_MiyukiFogDensity"), Is.EqualTo(0f).Within(0.0001f),
                    "Returning to CozyStudyDesk must zero _MiyukiFogDensity.");
            }
            finally
            {
                backdrop.SetPreset(StudioBackdropPreset.CozyStudyDesk);
                envDir.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
                envDir.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
            }
        }

        [Test]
        public void RoundL1_HdrColorGrading_GgxHdri_SplitToningOverlayMirror_AndPbrWhiteClothCalibration()
        {
            // 1. URP 17.6 HDR Color Grading enabled on Desktop PC_RPAsset
            var rpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            Assert.That(rpAsset, Is.Not.Null, "Desktop PC_RPAsset.asset must load.");
            Assert.That(rpAsset.supportsHDR, Is.True);
            Assert.That(rpAsset.colorGradingMode, Is.EqualTo(ColorGradingMode.HighDynamicRange));
            Assert.That(rpAsset.colorGradingLutSize, Is.EqualTo(32));

            // 2. All 5 bundled HDRIs are 512x512 GGX Specular convolved
            string[] hdriFiles =
            {
                "Assets/Resources/HDRI/HDRI_Morning_Clear.exr",
                "Assets/Resources/HDRI/HDRI_Noon_Daylight.exr",
                "Assets/Resources/HDRI/HDRI_Sunset_Golden.exr",
                "Assets/Resources/HDRI/HDRI_Night_CitySky.exr",
                "Assets/Resources/HDRI/HDRI_Midnight_Neon.exr"
            };
            foreach (string assetPath in hdriFiles)
            {
                var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                Assert.That(imp, Is.Not.Null, $"Missing TextureImporter for {assetPath}");
                Assert.That(imp.maxTextureSize, Is.EqualTo(512), $"{assetPath} must import at 512px.");
                var texSettings = new TextureImporterSettings();
                imp.ReadTextureSettings(texSettings);
                Assert.That(texSettings.cubemapConvolution, Is.EqualTo(TextureImporterCubemapConvolution.Specular),
                    $"{assetPath} must use GGX Specular cubemap convolution.");
            }

            // 3. Desktop serialized contrast/saturation + SplitToning per WorkPeriod + zero null Volume slots
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var urpSetup = UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>();
            var envDir = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var volume = UnityEngine.Object.FindAnyObjectByType<Volume>();
            Assert.That(urpSetup, Is.Not.Null);
            Assert.That(envDir, Is.Not.Null);
            Assert.That(volume, Is.Not.Null);
            Assert.That(urpSetup.colorContrast, Is.EqualTo(14.0f).Within(0.1f));
            Assert.That(urpSetup.colorSaturation, Is.EqualTo(9.0f).Within(0.1f));
            foreach (var comp in volume.sharedProfile.components)
            {
                Assert.That(comp, Is.Not.Null, "Desktop MiyukiStudioProfile must contain zero null component slots.");
            }

            try
            {
                envDir.SetWorkPeriod(WorkPeriod.Sunset, immediate: true);
                Assert.That(volume.sharedProfile.TryGet<SplitToning>(out var st), Is.True);
                Assert.That(st.active, Is.True);
                Color sunsetHi = st.highlights.value;
                float sunsetBal = st.balance.value;

                envDir.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                Color nightHi = st.highlights.value;
                float nightBal = st.balance.value;
                Assert.That(sunsetBal, Is.GreaterThan(nightBal), "Sunset SplitToning balance should skew warmer than Night.");
                Assert.That(sunsetHi.r, Is.GreaterThan(sunsetHi.b), "Sunset SplitToning highlights should skew warm.");
                Assert.That(st.shadows.value.b, Is.GreaterThan(st.shadows.value.r), "Night SplitToning shadows should skew cool.");
                Assert.That(Mathf.Abs(nightBal), Is.LessThanOrEqualTo(20f));
                Assert.That(nightHi.r, Is.InRange(0.40f, 0.62f));
            }
            finally
            {
                envDir.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
            }

            // 4. Overlay SSAA downsample shader exposes bit-exact URP SplitToning mirror uniforms
            Shader overlayShader = Shader.Find("JoyfulPascal/OverlaySsaaDownsample");
            Assert.That(overlayShader, Is.Not.Null);
            var overlayMat = Track(new Material(overlayShader));
            Assert.That(overlayMat.HasProperty("_OverlaySplitShadows"), Is.True);
            Assert.That(overlayMat.HasProperty("_OverlaySplitHighlights"), Is.True);

            // 5. Calibrated PBR URP/Lit white cloth bounce + matte roughness + Layer-2 FrontFill + lossless restore
            var avatar = Track(new GameObject("TestRoundL1ClothAvatar"));
            Shader mtoon = Shader.Find("VRM10/Universal Render Pipeline/MToon10") ?? Shader.Find("Universal Render Pipeline/Lit");
            var whiteTex = Track(new Texture2D(4, 4));
            CreateSubRenderer(avatar, "UniformMesh", mtoon, "miyuki_uniform", whiteTex, out Material uniMat);
            CreateSubRenderer(avatar, "ShirtMesh", mtoon, "miyuki_outfit_dress_shirt", whiteTex, out Material shirtMat);
            CreateSubRenderer(avatar, "SkinMesh", mtoon, "miyuki_face_skin", whiteTex, out _);

            MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(avatar);
            Assert.That(uniMat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(uniMat.GetFloat("_Smoothness"), Is.LessThanOrEqualTo(0.25f));
            Assert.That(uniMat.GetFloat("_OcclusionStrength"), Is.LessThanOrEqualTo(0.50f));
            Assert.That(uniMat.IsKeywordEnabled("_EMISSION"), Is.True);
            Assert.That(uniMat.GetTexture("_EmissionMap"), Is.SameAs(whiteTex));
            Assert.That(uniMat.GetColor("_EmissionColor").maxColorComponent, Is.InRange(0.30f, 0.45f));
            Assert.That(shirtMat.GetFloat("_Smoothness"), Is.LessThanOrEqualTo(0.25f));

            MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(avatar);
            Assert.That(uniMat.shader.name, Is.EqualTo("JoyfulPascal/AAAAnimeToon"));
            Assert.That(uniMat.IsKeywordEnabled("_EMISSION"), Is.False);
            Assert.That(uniMat.GetColor("_EmissionColor"), Is.EqualTo(Color.black));

            var iblHost = Track(new GameObject("TestRoundL1IblFill"));
            var ibl = iblHost.AddComponent<MiyukiIblProbeController>();
            ibl.SetPbrIblActive(true, WorkPeriod.Noon, "Daylight Sun", enableFrontFill: true);
            Assert.That(ibl.FrontFillLight.intensity, Is.InRange(1.5f, 2.6f));
            var urpLightData = ibl.FrontFillLight.GetComponent<UniversalAdditionalLightData>();
            Assert.That((uint)urpLightData.renderingLayers, Is.EqualTo(MiyukiPbrMaterialUtility.PbrCharacterLightLayerBit));
            ibl.SetPbrIblActive(false, WorkPeriod.Noon, "Daylight Sun");
        }

        [Test]
        public void RoundL2_RampLut_FaceUvAutoDetect_CbufferParity_SpecMaskAndV7CraftAutoIngestion()
        {
            // 1. Multi-Row Shadow Ramp LUT loads cleanly (256x32, Clamp, no mipmaps) and EnvironmentDirector drives Day/Sunset/Night
            Texture2D rampLut = Resources.Load<Texture2D>(MiyukiMToonPolishUtility.AnimeRampLutResourcePath);
            Assert.That(rampLut, Is.Not.Null, "Expected MiyukiAnimeRampLut in com.joyfulpascal.miyuki.core Resources/Textures/");
            Assert.That(rampLut.width, Is.EqualTo(256));
            Assert.That(rampLut.height, Is.EqualTo(32));
            Assert.That(rampLut.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
            Assert.That(rampLut.mipmapCount, Is.EqualTo(1), "Ramp LUT must disable mipmaps to prevent cross-row color bleed.");

            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var envDir = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            Assert.That(envDir, Is.Not.Null);
            try
            {
                envDir.SetWorkPeriod(WorkPeriod.Noon, immediate: true);
                Vector4 dayWeights = Shader.GetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdRampTimeBlend);
                Assert.That(dayWeights.x, Is.GreaterThan(0.95f));
                Assert.That(dayWeights.y, Is.LessThan(0.05f));
                Assert.That(dayWeights.z, Is.LessThan(0.05f));

                envDir.SetWorkPeriod(WorkPeriod.Sunset, immediate: true);
                Vector4 sunsetWeights = Shader.GetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdRampTimeBlend);
                Assert.That(sunsetWeights.y, Is.GreaterThan(0.95f));

                envDir.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                Vector4 nightWeights = Shader.GetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdRampTimeBlend);
                Assert.That(nightWeights.z, Is.GreaterThan(0.95f));
            }
            finally
            {
                envDir.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
            }

            // 2. All 4 real outline shaders compile cleanly with byte-identical UnityPerMaterial CBUFFERs
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string coreShadersDir = Path.Combine(repoRoot, "packages-shared", "com.joyfulpascal.miyuki.core", "Shaders");
            (string shaderName, string fileName)[] outlineShaders =
            {
                ("JoyfulPascal/AAAAnimeFace", "MiyukiAAAAnimeFace.shader"),
                ("JoyfulPascal/AAAAnimeToon", "MiyukiAAAAnimeToon.shader"),
                ("JoyfulPascal/AAAAnimeHair", "MiyukiAAAAnimeHair.shader"),
                ("JoyfulPascal/MToon10Bangs", "MiyukiMToonBangs.shader")
            };
            foreach (var (sName, fName) in outlineShaders)
            {
                Shader sh = Shader.Find(sName);
                Assert.That(sh, Is.Not.Null, $"Missing shader {sName}");
                Assert.That(sh.isSupported, Is.True, $"Unsupported shader {sName}");
                Assert.That(ShaderUtil.ShaderHasError(sh), Is.False, $"Shader compilation error in {sName}");

                var matCheck = Track(new Material(sh));
                Assert.That(matCheck.HasProperty("_RampLutTex"), Is.True, $"{sName} missing _RampLutTex");
                Assert.That(matCheck.HasProperty("_UseRampLut"), Is.True, $"{sName} missing _UseRampLut");
                Assert.That(matCheck.HasProperty("_RampRowId"), Is.True, $"{sName} missing _RampRowId");
                Assert.That(matCheck.HasProperty("_OutlineAlbedoTint"), Is.True, $"{sName} missing _OutlineAlbedoTint");
                Assert.That(matCheck.HasProperty("_OutlineTintPower"), Is.True, $"{sName} missing _OutlineTintPower");

                string src = File.ReadAllText(Path.Combine(coreShadersDir, fName));
                var matches = System.Text.RegularExpressions.Regex.Matches(
                    src,
                    @"CBUFFER_START\(UnityPerMaterial\)(.*?)CBUFFER_END",
                    System.Text.RegularExpressions.RegexOptions.Singleline);
                Assert.That(matches.Count, Is.EqualTo(2), $"{fName} must declare UnityPerMaterial in both UniversalForward and MToonOutline.");
                Assert.That(matches[0].Groups[1].Value, Is.EqualTo(matches[1].Groups[1].Value),
                    $"{fName} UniversalForward and MToonOutline UnityPerMaterial CBUFFERs must be byte-for-byte identical for SRP Batcher.");
            }

            // 3. _FaceUvScaleOffset auto-detection: VRoid top-left submesh vs full-UV v7 submesh
            Mesh vroidFaceMesh = Track(new Mesh());
            vroidFaceMesh.vertices = new[]
            {
                Vector3.zero, Vector3.up, Vector3.right,
                Vector3.forward, Vector3.forward + Vector3.up, Vector3.forward + Vector3.right
            };
            vroidFaceMesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            vroidFaceMesh.uv = new[]
            {
                // Submesh 0: VRoid top-left quadrant [0..0.5, 0.5..1.0]
                new Vector2(0.05f, 0.55f), new Vector2(0.25f, 0.95f), new Vector2(0.48f, 0.60f),
                // Submesh 1: Eye/lash submesh spanning full UV (must NOT pollute submesh 0 detection!)
                new Vector2(0.02f, 0.05f), new Vector2(0.95f, 0.45f), new Vector2(0.85f, 0.10f)
            };
            vroidFaceMesh.subMeshCount = 2;
            vroidFaceMesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            vroidFaceMesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            Assert.That(MiyukiMToonPolishUtility.DetectFaceUvScaleOffset(vroidFaceMesh, 0),
                Is.EqualTo(MiyukiMToonPolishUtility.VroidTopLeftFaceUvScaleOffset));

            Mesh v7FullUvFaceMesh = Track(new Mesh());
            v7FullUvFaceMesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right };
            v7FullUvFaceMesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
            v7FullUvFaceMesh.uv = new[] { new Vector2(0.08f, 0.12f), new Vector2(0.50f, 0.92f), new Vector2(0.90f, 0.18f) };
            v7FullUvFaceMesh.triangles = new[] { 0, 1, 2 };
            // Pre-author non-uniform smooth tangent-space normals in COLOR_0.rgb + custom weights in COLOR_0.a
            Color[] authoredColors =
            {
                new Color(0.50f, 0.50f, 1.00f, 0.25f),
                new Color(0.70f, 0.50f, 0.958f, 0.40f),
                new Color(0.32f, 0.62f, 0.942f, 0.15f)
            };
            v7FullUvFaceMesh.colors = authoredColors;
            Assert.That(MiyukiMToonPolishUtility.DetectFaceUvScaleOffset(v7FullUvFaceMesh, 0),
                Is.EqualTo(MiyukiMToonPolishUtility.FullUvFaceScaleOffset));
            Assert.That(MiyukiOutlineNormalUtility.HasPreAuthoredSmoothOutlineNormals(v7FullUvFaceMesh), Is.True);

            // 4. v7 VRM Auto-Ingestion: embedded Face SDF + embedded ILM (_SpecMaskLayout=1) + preserved COLOR_0 + badge
            Shader mtoonShader = Shader.Find("VRM10/Universal Render Pipeline/MToon10") ?? Shader.Find("JoyfulPascal/AAAAnimeToon");
            var v7Root = Track(new GameObject("SyntheticV7AvatarRoot"));
            var v7FaceGo = Track(new GameObject("Face"));
            v7FaceGo.transform.SetParent(v7Root.transform, false);
            v7FaceGo.AddComponent<MeshFilter>().sharedMesh = v7FullUvFaceMesh;
            var v7FaceMr = v7FaceGo.AddComponent<MeshRenderer>();
            Texture2D embeddedSdf = Track(new Texture2D(4, 4) { name = "v7_character_face_sdf" });
            var v7FaceMat = Track(new Material(mtoonShader) { name = "v7_face_skin" });
            if (v7FaceMat.HasProperty("_ShadingShiftTex")) v7FaceMat.SetTexture("_ShadingShiftTex", embeddedSdf);
            v7FaceMr.sharedMaterial = v7FaceMat;

            var v7ClothGo = Track(new GameObject("OutfitUniform"));
            v7ClothGo.transform.SetParent(v7Root.transform, false);
            Mesh unAuthoredClothMesh = Track(new Mesh());
            unAuthoredClothMesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right };
            unAuthoredClothMesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
            unAuthoredClothMesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.right };
            unAuthoredClothMesh.triangles = new[] { 0, 1, 2 };
            v7ClothGo.AddComponent<MeshFilter>().sharedMesh = unAuthoredClothMesh;
            var v7ClothMr = v7ClothGo.AddComponent<MeshRenderer>();
            Texture2D embeddedIlm = Track(new Texture2D(4, 4) { name = "v7_outfit_ilm" });
            var v7ClothMat = Track(new Material(mtoonShader) { name = "v7_uniform_jacket" });
            if (v7ClothMat.HasProperty("_RimTex")) v7ClothMat.SetTexture("_RimTex", embeddedIlm);
            v7ClothMr.sharedMaterial = v7ClothMat;

            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(v7Root, useSharedMaterials: true);

            // Pre-authored COLOR_0.rgb & COLOR_0.a must be preserved verbatim on v7FaceMesh
            Assert.That(MiyukiOutlineNormalUtility.WasPreservedAsAuthored(v7FullUvFaceMesh), Is.True);
            Assert.That(v7FullUvFaceMesh.colors[1].r, Is.EqualTo(authoredColors[1].r).Within(1e-4f));
            Assert.That(v7FullUvFaceMesh.colors[1].a, Is.EqualTo(authoredColors[1].a).Within(1e-4f));
            // Un-authored cloth mesh must have smooth normals generated
            Assert.That(MiyukiOutlineNormalUtility.WasPreservedAsAuthored(unAuthoredClothMesh), Is.False);
            Assert.That(unAuthoredClothMesh.colors.Length, Is.EqualTo(3));

            Assert.That(v7FaceMat.shader.name, Is.EqualTo("JoyfulPascal/AAAAnimeFace"));
            Assert.That(v7FaceMat.GetTexture("_FaceSdfMap"), Is.SameAs(embeddedSdf), "Embedded v7 Face SDF must not be overwritten.");
            Assert.That(v7FaceMat.GetVector("_FaceUvScaleOffset"), Is.EqualTo(MiyukiMToonPolishUtility.FullUvFaceScaleOffset));
            Assert.That(v7FaceMat.GetFloat("_UseRampLut"), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(v7FaceMr.receiveShadows, Is.False, "Face renderer must stay receiveShadows=false.");

            Assert.That(v7ClothMat.shader.name, Is.EqualTo("JoyfulPascal/AAAAnimeToon"));
            Assert.That(v7ClothMat.GetTexture("_SpecMaskMap"), Is.SameAs(embeddedIlm));
            Assert.That(v7ClothMat.GetFloat("_SpecMaskLayout"), Is.EqualTo(1f).Within(1e-4f), "v7 ILM must select _SpecMaskLayout=1.");
            Assert.That(v7ClothMat.GetFloat("_UseRampLut"), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(v7ClothMr.receiveShadows, Is.True, "Dedicated clothing renderer must enable selective receiveShadows=true.");

            AvatarCalibrationProfile v7Profile = AvatarCalibrationProfile.AutoCalibrateFromAvatar(v7Root, null);
            Assert.That(v7Profile.FormatV7CraftBadge(), Is.EqualTo("v7 Craft: SDF + ILM + COLOR_0"));

            // 5. Legacy Miyuki ZZZ SpecMask backward compatibility (_SpecMaskLayout == 0) + non-v7 badge on Miyuki
            var miyukiClothGo = Track(new GameObject("MiyukiUniformCheck"));
            var miyukiClothMr = miyukiClothGo.AddComponent<MeshRenderer>();
            var miyukiUniMat = Track(new Material(mtoonShader) { name = "miyuki.uniform" });
            miyukiClothMr.sharedMaterial = miyukiUniMat;
            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(miyukiClothGo, useSharedMaterials: true);
            Assert.That(miyukiUniMat.GetTexture("_SpecMaskMap"), Is.Not.Null);
            Assert.That(miyukiUniMat.GetFloat("_SpecMaskLayout"), Is.EqualTo(0f).Within(1e-4f), "Miyuki ZZZ SpecMask must use _SpecMaskLayout=0.");
            Assert.That(miyukiUniMat.GetFloat("_ReceiveShadowStrength"), Is.EqualTo(0.32f).Within(1e-4f));
            Assert.That(miyukiClothMr.receiveShadows, Is.True);

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            AvatarCalibrationProfile miyukiProfile = bridge.DetectActiveAvatarCalibrationMetrics();
            Assert.That(miyukiProfile.FormatV7CraftBadge(), Is.EqualTo(string.Empty),
                "Default VRoid-layout shiba_miyuki.vrm must not falsely display v7 Craft badge.");

            // 6. Regression guards:
            // (a) Post-polish non-v7 curved full-UV mesh without pre-authored COLOR_0 must NOT falsely report v7 COLOR_0
            // (b) Greyscale vertex AO in [0.74..0.84] must NOT be misclassified as tangent-space smooth outline normals
            // (c) Non-v7 full-UV face with standard MToon _ShadingShiftTex ('face_shading_shift') must NOT falsely trigger v7 SDF
            // (d) Unmatched clothing ILM in RuntimeGltfInstance must NOT cross-contaminate body_skin material
            // (e) Generic clothing materials ('v7_cloth_coat') must enable selective soft shadow receiving
            var nonV7Root = Track(new GameObject("NonV7FullUvRegressionRoot"));
            var nonV7FaceGo = Track(new GameObject("Face"));
            nonV7FaceGo.transform.SetParent(nonV7Root.transform, false);
            Mesh curvedUnAuthoredMesh = Track(new Mesh());
            // Build a 4-vertex creased corner mesh with distinct face normals so EnsureTangentSpaceSmoothNormals writes non-uniform RGB
            curvedUnAuthoredMesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f),
                new Vector3(0f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f)
            };
            curvedUnAuthoredMesh.normals = new[]
            {
                Vector3.back, Vector3.back, Vector3.back,
                Vector3.left, Vector3.left, Vector3.left
            };
            curvedUnAuthoredMesh.uv = new[]
            {
                new Vector2(0.05f, 0.05f), new Vector2(0.95f, 0.05f), new Vector2(0.05f, 0.95f),
                new Vector2(0.05f, 0.05f), new Vector2(0.05f, 0.95f), new Vector2(0.95f, 0.95f)
            };
            curvedUnAuthoredMesh.triangles = new[] { 0, 1, 2, 3, 4, 5 };
            nonV7FaceGo.AddComponent<MeshFilter>().sharedMesh = curvedUnAuthoredMesh;
            var nonV7FaceMr = nonV7FaceGo.AddComponent<MeshRenderer>();
            Texture2D regularShiftTex = Track(new Texture2D(4, 4) { name = "face_shading_shift" });
            var nonV7FaceMat = Track(new Material(mtoonShader) { name = "custom_face_skin" });
            if (nonV7FaceMat.HasProperty("_ShadingShiftTex")) nonV7FaceMat.SetTexture("_ShadingShiftTex", regularShiftTex);
            nonV7FaceMr.sharedMaterial = nonV7FaceMat;

            var genericCoatGo = Track(new GameObject("Coat"));
            genericCoatGo.transform.SetParent(nonV7Root.transform, false);
            var genericCoatMr = genericCoatGo.AddComponent<MeshRenderer>();
            var genericCoatMat = Track(new Material(mtoonShader) { name = "custom_cloth_coat" });
            genericCoatMr.sharedMaterial = genericCoatMat;

            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(nonV7Root, useSharedMaterials: true);
            Assert.That(MiyukiOutlineNormalUtility.WasPreservedAsAuthored(curvedUnAuthoredMesh), Is.False);
            Assert.That(MiyukiOutlineNormalUtility.HasPreAuthoredSmoothOutlineNormals(curvedUnAuthoredMesh), Is.False,
                "Post-polish synthesized COLOR_0 normals must NOT falsely trigger HasPreAuthoredSmoothOutlineNormals.");
            Assert.That(nonV7FaceMat.GetTexture("_FaceSdfMap"), Is.Not.SameAs(regularShiftTex),
                "Standard MToon _ShadingShiftTex must not be mistaken for a v7 Face SDF.");
            Assert.That(genericCoatMr.receiveShadows, Is.True, "Generic opaque clothing renderer must enable selective receiveShadows.");
            Assert.That(genericCoatMat.GetFloat("_ReceiveShadowStrength"), Is.EqualTo(0.32f).Within(1e-4f));
            AvatarCalibrationProfile nonV7Profile = AvatarCalibrationProfile.AutoCalibrateFromAvatar(nonV7Root, null);
            Assert.That(nonV7Profile.FormatV7CraftBadge(), Is.EqualTo(string.Empty),
                "Non-v7 full-UV custom avatar must not falsely report v7 Craft badge after polish.");

            // Greyscale vertex AO rejection check
            Mesh greyscaleAoMesh = Track(new Mesh());
            greyscaleAoMesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right };
            greyscaleAoMesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
            greyscaleAoMesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.right };
            greyscaleAoMesh.triangles = new[] { 0, 1, 2 };
            greyscaleAoMesh.colors = new[]
            {
                new Color(0.75f, 0.75f, 0.75f, 1f),
                new Color(0.80f, 0.80f, 0.80f, 1f),
                new Color(0.84f, 0.84f, 0.84f, 1f)
            };
            Assert.That(MiyukiOutlineNormalUtility.HasPreAuthoredSmoothOutlineNormals(greyscaleAoMesh), Is.False,
                "Greyscale vertex AO (R==G==B) must not be misclassified as tangent-space smooth normals.");

            // Cross-material ILM isolation check: body_skin & unrelated boots must NOT inherit outfit_jacket_ilm from glTF textures
            Texture2D jacketOnlyIlm = Track(new Texture2D(4, 4) { name = "outfit_jacket_ilm" });
            Texture2D sharedAtlasIlm = Track(new Texture2D(4, 4) { name = "character_ilm" });
            var skinIsolationMat = Track(new Material(mtoonShader) { name = "v7_body_skin" });
            var jacketMatchMat = Track(new Material(mtoonShader) { name = "v7_outfit_jacket" });
            var bootsOtherMat = Track(new Material(mtoonShader) { name = "v7_boots_leather" });
            Assert.That(MiyukiMToonPolishUtility.FindEmbeddedIlmTexture(skinIsolationMat, new Texture[] { jacketOnlyIlm }, allowGenericFallback: false), Is.Null,
                "Body skin must never inherit an unrelated jacket ILM texture.");
            Assert.That(MiyukiMToonPolishUtility.FindEmbeddedIlmTexture(bootsOtherMat, new Texture[] { jacketOnlyIlm }, allowGenericFallback: true), Is.Null,
                "Unrelated boots material must not inherit jacket-specific ILM texture.");
            Assert.That(MiyukiMToonPolishUtility.FindEmbeddedIlmTexture(jacketMatchMat, new Texture[] { jacketOnlyIlm }, allowGenericFallback: true), Is.SameAs(jacketOnlyIlm),
                "Matching jacket material must resolve outfit_jacket_ilm.");
            Assert.That(MiyukiMToonPolishUtility.FindEmbeddedIlmTexture(bootsOtherMat, new Texture[] { sharedAtlasIlm }, allowGenericFallback: true), Is.SameAs(sharedAtlasIlm),
                "Single shared atlas ILM ('character_ilm') should resolve for clothing when generic fallback is allowed.");
            Assert.That(MiyukiMToonPolishUtility.FindEmbeddedIlmTexture(skinIsolationMat, new Texture[] { sharedAtlasIlm }, allowGenericFallback: false), Is.Null,
                "Skin material with allowGenericFallback=false must not silently inherit a generic character ILM.");
        }

        [Test]
        public void RoundL3_StageDirectionalBounceSh_LayeredVistas_AndCozyDeskValueHierarchy()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var envDir = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(envDir, Is.Not.Null);

            // 1. CozyStudyDesk remains 100% JoyfulPascal/AnimeCelToon with attenuated holo emission & soft window frame rim
            Transform cozyRoot = backdrop.transform.Find("CozyStudyDeskRoot");
            Assert.That(cozyRoot, Is.Not.Null);
            bool foundAttenuatedHolo = false;
            bool foundSoftWinFrame = false;
            foreach (MeshRenderer mr in cozyRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                foreach (Material m in mr.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    Assert.That(m.shader.name, Is.EqualTo("JoyfulPascal/AnimeCelToon"),
                        $"CozyStudyDesk lock violated on '{mr.name}': found '{m.shader.name}'.");
                    string lower = m.name.ToLowerInvariant();
                    if (lower.Contains("holo_cad") || lower.Contains("holo_subscreen"))
                    {
                        Color em = m.GetColor("_EmissionColor");
                        Assert.That(em.g, Is.LessThan(0.50f), $"Expected attenuated holo emission on {m.name}, got {em}");
                        foundAttenuatedHolo = true;
                    }
                    if (lower.Contains("window_creamframe"))
                    {
                        Assert.That(m.GetFloat("_RimIntensity"), Is.LessThanOrEqualTo(0.06f),
                            $"Window muntin frame {m.name} must keep low rim to avoid bright halo behind silhouette.");
                        foundSoftWinFrame = true;
                    }
                }
            }
            Assert.That(foundAttenuatedHolo, Is.True, "Missing CozyStudyDesk holographic monitor material.");
            Assert.That(foundSoftWinFrame, Is.True, "Missing CozyStudyDesk window muntin frame material.");

            // 2. All 3 authored stages have 3-depth layered vistas (_VistaMode=1 w/ Day/Sunset/Night + _VistaMode=2 veil + foreground silhouettes)
            (string rootName, string vistaObj, string fgObj, string veilObj)[] vistaStages =
            {
                ("ModernLoftRoot", "Loft_Exterior_Skyline", "Loft_Exterior_Foreground", "Loft_Window_BloomVeil"),
                ("CafeWindowRoot", "Cafe_Exterior_Street", "Cafe_Exterior_Foreground", "Cafe_Window_BloomVeil"),
                ("NightBalconyRoot", "Balcony_Skyline", "Balcony_Exterior_Foreground", "Balcony_Horizon_Veil")
            };
            foreach (var (rootName, vistaObj, fgObj, veilObj) in vistaStages)
            {
                Transform stageTf = backdrop.transform.Find(rootName);
                Assert.That(stageTf, Is.Not.Null, $"Missing authored stage root {rootName}");
                MeshRenderer vistaMr = FindDescendantMr(stageTf, vistaObj);
                MeshRenderer fgMr = FindDescendantMr(stageTf, fgObj);
                MeshRenderer veilMr = FindDescendantMr(stageTf, veilObj);
                Assert.That(vistaMr, Is.Not.Null, $"{rootName} missing midground panorama '{vistaObj}'");
                Assert.That(fgMr, Is.Not.Null, $"{rootName} missing foreground silhouettes '{fgObj}'");
                Assert.That(veilMr, Is.Not.Null, $"{rootName} missing bloom veil '{veilObj}'");

                Material vMat = vistaMr.sharedMaterial;
                Assert.That(vMat, Is.Not.Null);
                Assert.That(vMat.shader.name, Is.EqualTo("JoyfulPascal/MiyukiArchitecturalStage"));
                Assert.That(vMat.GetFloat("_VistaMode"), Is.EqualTo(1f).Within(0.01f), $"{rootName} vista must enable _VistaMode=1.");
                Texture tDay = vMat.GetTexture("_GiDayMap");
                Texture tSun = vMat.GetTexture("_GiSunsetMap");
                Texture tNgt = vMat.GetTexture("_GiNightMap");
                Assert.That(tDay, Is.Not.Null, $"{rootName} missing Day vista texture.");
                Assert.That(tSun, Is.Not.Null, $"{rootName} missing Sunset vista texture.");
                Assert.That(tNgt, Is.Not.Null, $"{rootName} missing Night vista texture.");
                Assert.That(tDay.width, Is.EqualTo(1536));
                Assert.That(tDay.height, Is.EqualTo(864));

                Material veilMat = veilMr.sharedMaterial;
                Assert.That(veilMat, Is.Not.Null);
                Assert.That(veilMat.GetFloat("_VistaMode"), Is.EqualTo(2f).Within(0.01f), $"{rootName} veil must enable _VistaMode=2.");

                Material silMat = fgMr.sharedMaterial;
                Assert.That(silMat, Is.Not.Null);
                Assert.That(silMat.GetColor("_BaseColor").maxColorComponent, Is.LessThanOrEqualTo(0.28f),
                    $"{rootName} exterior silhouette must stay dark calibrated, got {silMat.GetColor("_BaseColor")}");
                Assert.That(silMat.GetFloat("_IblIntensity"), Is.LessThanOrEqualTo(0.25f),
                    $"{rootName} exterior silhouette IBL must stay matte to prevent washed-out grey triangles.");
            }

            // 3. Per-stage x per-WorkPeriod tri-band directional bounce SH: 4 stages x 4 periods = 16 finite distinct palettes
            StudioBackdropPreset[] stages =
            {
                StudioBackdropPreset.CozyStudyDesk,
                StudioBackdropPreset.ModernLoft,
                StudioBackdropPreset.CafeWindow,
                StudioBackdropPreset.NightBalcony
            };
            WorkPeriod[] periods = { WorkPeriod.Morning, WorkPeriod.Noon, WorkPeriod.Sunset, WorkPeriod.Night };
            var palettes = new Dictionary<(StudioBackdropPreset, WorkPeriod), MiyukiEnvironmentDirector.StageDirectionalBounceSh>();

            try
            {
                foreach (StudioBackdropPreset st in stages)
                {
                    backdrop.SetPreset(st);
                    foreach (WorkPeriod wp in periods)
                    {
                        envDir.SetWorkPeriod(wp, immediate: true);
                        var sh = envDir.LastAppliedStageBounceSh;
                        Assert.That(envDir.LastAppliedBounceStage, Is.EqualTo(st));
                        Assert.That(sh.IsFinite(), Is.True, $"Non-finite bounce SH for {st}/{wp}");
                        Assert.That(sh.dominantBounceDir.magnitude, Is.EqualTo(1f).Within(0.01f));
                        Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Trilight));
                        AssertColorFiniteBounded(RenderSettings.ambientSkyColor, $"{st}/{wp} ambientSky");
                        AssertColorFiniteBounded(RenderSettings.ambientEquatorColor, $"{st}/{wp} ambientEquator");
                        AssertColorFiniteBounded(RenderSettings.ambientGroundColor, $"{st}/{wp} ambientGround");
                        Assert.That(Shader.GetGlobalColor("_MiyukiStageBounceSky").maxColorComponent, Is.GreaterThan(0.05f));
                        Assert.That(Shader.GetGlobalColor("_MiyukiStageBounceGround").maxColorComponent, Is.GreaterThan(0.05f));
                        palettes[(st, wp)] = sh;
                    }
                }

                // Distinctness across stages for every period
                foreach (WorkPeriod wp in periods)
                {
                    for (int a = 0; a < stages.Length; a++)
                    {
                        for (int b = a + 1; b < stages.Length; b++)
                        {
                            float dist = BouncePaletteDistance(palettes[(stages[a], wp)], palettes[(stages[b], wp)]);
                            Assert.That(dist, Is.GreaterThan(0.08f),
                                $"Bounce SH too similar between {stages[a]} and {stages[b]} at {wp} (dist={dist:F4}).");
                        }
                    }
                }

                // Distinctness across periods for every stage
                foreach (StudioBackdropPreset st in stages)
                {
                    for (int a = 0; a < periods.Length; a++)
                    {
                        for (int b = a + 1; b < periods.Length; b++)
                        {
                            float dist = BouncePaletteDistance(palettes[(st, periods[a])], palettes[(st, periods[b])]);
                            Assert.That(dist, Is.GreaterThan(0.08f),
                                $"Bounce SH too similar between {periods[a]} and {periods[b]} on {st} (dist={dist:F4}).");
                        }
                    }
                }

                // 4. Smooth continuous hour interpolation & daylight emissive dimming on DeckLed / StreetLampGlow / CoveGlow
                var noonState = MiyukiEnvironmentDirector.GetPaletteForPeriod(WorkPeriod.Noon);
                var twilightSh = MiyukiEnvironmentDirector.EvaluateStageDirectionalBounceShForHour(
                    StudioBackdropPreset.NightBalcony, 16.75f, noonState);
                var balcNoon = palettes[(StudioBackdropPreset.NightBalcony, WorkPeriod.Noon)];
                var balcSunset = palettes[(StudioBackdropPreset.NightBalcony, WorkPeriod.Sunset)];
                Assert.That(twilightSh.IsFinite(), Is.True);
                Assert.That(BouncePaletteDistance(twilightSh, balcNoon), Is.GreaterThan(0.04f));
                Assert.That(BouncePaletteDistance(twilightSh, balcSunset), Is.GreaterThan(0.04f));

                backdrop.SetPreset(StudioBackdropPreset.NightBalcony);
                envDir.SetWorkPeriod(WorkPeriod.Noon, immediate: true);
                Material deckLed = FindStageMaterialByName(backdrop.transform.Find("NightBalconyRoot"), "DeckLed");
                Assert.That(deckLed, Is.Not.Null, "Missing Mat_Balcony_DeckLed.");
                float noonDeckEm = deckLed.GetColor("_EmissionColor").maxColorComponent;
                envDir.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                float nightDeckEm = deckLed.GetColor("_EmissionColor").maxColorComponent;
                Assert.That(noonDeckEm, Is.LessThan(nightDeckEm * 0.35f),
                    $"NightBalcony DeckLed must dim in Daylight (Noon={noonDeckEm:F3}, Night={nightDeckEm:F3}).");

                backdrop.SetPreset(StudioBackdropPreset.CafeWindow);
                envDir.SetWorkPeriod(WorkPeriod.Noon, immediate: true);
                Material streetLamp = FindStageMaterialByName(backdrop.transform.Find("CafeWindowRoot"), "StreetLampGlow");
                Assert.That(streetLamp, Is.Not.Null, "Missing Mat_Cafe_StreetLampGlow.");
                float noonLampEm = streetLamp.GetColor("_EmissionColor").maxColorComponent;
                envDir.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                float nightLampEm = streetLamp.GetColor("_EmissionColor").maxColorComponent;
                Assert.That(noonLampEm, Is.LessThan(nightLampEm * 0.35f),
                    $"Cafe StreetLampGlow must dim in Daylight (Noon={noonLampEm:F3}, Night={nightLampEm:F3}).");
            }
            finally
            {
                backdrop.SetPreset(StudioBackdropPreset.CozyStudyDesk);
                envDir.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
            }
        }

        private static Material FindStageMaterialByName(Transform root, string contains)
        {
            if (root == null) return null;
            foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr == null || mr.sharedMaterials == null) continue;
                foreach (Material m in mr.sharedMaterials)
                {
                    if (m != null && m.name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                        return m;
                }
            }
            return null;
        }

        private static MeshRenderer FindDescendantMr(Transform root, string name)
        {
            foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr != null && string.Equals(mr.gameObject.name, name, StringComparison.OrdinalIgnoreCase))
                    return mr;
            }
            return null;
        }

        private static void AssertColorFiniteBounded(Color c, string label)
        {
            Assert.That(float.IsNaN(c.r) || float.IsInfinity(c.r), Is.False, $"{label}.r non-finite");
            Assert.That(float.IsNaN(c.g) || float.IsInfinity(c.g), Is.False, $"{label}.g non-finite");
            Assert.That(float.IsNaN(c.b) || float.IsInfinity(c.b), Is.False, $"{label}.b non-finite");
            Assert.That(c.r, Is.InRange(0.01f, 1.5f), $"{label}.r out of bounds");
            Assert.That(c.g, Is.InRange(0.01f, 1.5f), $"{label}.g out of bounds");
            Assert.That(c.b, Is.InRange(0.01f, 1.5f), $"{label}.b out of bounds");
        }

        private static float BouncePaletteDistance(
            in MiyukiEnvironmentDirector.StageDirectionalBounceSh a,
            in MiyukiEnvironmentDirector.StageDirectionalBounceSh b)
        {
            return Vector4.Distance((Vector4)a.skyTopBounce, (Vector4)b.skyTopBounce)
                + Vector4.Distance((Vector4)a.windowHorizonBounce, (Vector4)b.windowHorizonBounce)
                + Vector4.Distance((Vector4)a.warmFloorBounce, (Vector4)b.warmFloorBounce)
                + Vector4.Distance((Vector4)a.characterRimTint, (Vector4)b.characterRimTint);
        }

        private Renderer CreateSubRenderer(GameObject parent, string goName, Shader shader, string matName, Texture tex, out Material mat)
        {
            var go = Track(new GameObject(goName));
            go.transform.SetParent(parent.transform, false);
            var rend = go.AddComponent<MeshRenderer>();
            mat = Track(new Material(shader) { name = matName });
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            rend.sharedMaterial = mat;
            return rend;
        }
    }
}
