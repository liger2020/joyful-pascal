using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UniVRM10;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase1112WardrobePlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public WindowRect Rect { get; private set; } = new WindowRect(100, 100, 1280, 720);
            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => Rect;
            public void SetWindowRect(int x, int y, int width, int height) => Rect = new WindowRect(x, y, width, height);
            public Vector2Int GetCursorScreenPos() => Vector2Int.zero;
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = cy = cw = ch = 0; return false; }
            public bool IsFullscreenAppActive() => false;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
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
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakeVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = true;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase1112Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator WardrobeRuntimeSwap_ShimmerFx_AutoAttire_AndGate6Captures_VerifyVisualsAndMechanics()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(bridge.WardrobeController, Is.Not.Null);

            MiyukiWardrobeController wardrobe = bridge.WardrobeController;
            var foleyLog = new List<FoleyCategory>();
            app.Context.EventBus.Subscribe<FoleyRequestedEvent>(e => foleyLog.Add(e.Category));

            // Switch to 1280x720 Studio Mode
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            yield return null;

            // Seed one saved external .vrm slot for the Wardrobe Modal capture (without activating it yet)
            string bundledVrm = Path.GetFullPath(Path.Combine(Application.dataPath, "Models", "shiba_miyuki.vrm"));
            if (app.AvatarLoader is VrmRuntimeAvatarLoader slotLoader && File.Exists(bundledVrm))
            {
                Task<AvatarLoadResult> importTask = slotLoader.ImportWardrobeSlotAsync(bundledVrm, "Saved Concert VRM", activateImmediately: false);
                while (!importTask.IsCompleted) yield return null;
                Assert.That(importTask.Result.Success, Is.True);
            }

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders"));
            Directory.CreateDirectory(rendersDir);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            // Hide Studio HUD temporarily for clean character & costume inspection captures
            GameObject studioHud = app.CompanionUi.View.StudioHudRoot;
            bool prevHudActive = studioHud != null && studioHud.activeSelf;
            if (studioHud != null) studioHud.SetActive(false);

            // 1. Honor Uniform (full seated view)
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe.SetAccessories(false, false);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetCameraPreset("Front Seated");
            bridge.CameraDirector.SetView(CameraViewAngle.FrontSeated, "full", immediate: true);
            yield return new WaitForSeconds(0.18f);
            for (int f = 0; f < 4; f++) yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "wardrobe_honor_uniform.png"));

            // 2. Jacket-Off Dress Shirt + Study Glasses (with 0.35s Frost Shimmer FX verification)
            foleyLog.Clear();
            wardrobe.SetOutfit(MiyukiOutfitId.DressShirt, playShimmerFx: true);
            wardrobe.SetGlassesEnabled(true, playShimmerFx: false);
            wardrobe.SetHeadphonesEnabled(false, playShimmerFx: false);
            Assert.That(wardrobe.IsShimmerFxActive, Is.True, "Outfit change must trigger 0.35s Ice-Crystal Frost Shimmer FX.");
            Assert.That(wardrobe.ShimmerParticles, Is.Not.Null);
            Assert.That(foleyLog, Does.Contain(FoleyCategory.WardrobeShimmer), "Outfit change must play FoleyCategory.WardrobeShimmer.");
            Assert.That(Shader.GetGlobalFloat("_MiyukiWardrobeShimmerPulse"), Is.GreaterThan(0.1f));

            // Wait > 0.35s so shimmer settles cleanly before screenshot
            yield return new WaitForSeconds(0.42f);
            Assert.That(wardrobe.IsShimmerFxActive, Is.False);

            bridge.CameraDirector.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            yield return new WaitForSeconds(0.12f);
            for (int f = 0; f < 4; f++) yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "wardrobe_dress_shirt_glasses.png"));

            // 3. Cozy Knit Loungewear + Snowflake Studio Headphones in Option 1 AsmrHeadRest
            wardrobe.SetOutfit(MiyukiOutfitId.CozyKnit, playShimmerFx: false);
            wardrobe.SetAccessories(glasses: false, headphones: true);
            bridge.ActivityController.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: true);
            bridge.CameraDirector.SetView(CameraViewAngle.DeskHeadRestAsmr, "upper", immediate: true);
            yield return new WaitForSeconds(0.22f);
            for (int f = 0; f < 6; f++) yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "wardrobe_cozy_knit_headphones_asmr.png"));

            // Extra standing QA capture of Cozy Knit + Headphones into TEMP to inspect legs/socks/slippers/headband
            bridge.SetBackdropPreset("Studio Stage");
            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetSeatedMode(false);
            bridge.SetSeatedDrapeWeights(0f, 0f);
            bridge.SetGesture("Wave", 5.0f);
            bridge.CameraDirector.SetView(CameraViewAngle.Standing, "full", immediate: true);
            yield return new WaitForSeconds(0.25f);
            for (int f = 0; f < 4; f++) yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(Path.GetTempPath(), "wardrobe_cozy_knit_standing_qa.png"));

            // 4. Crystal Idol Stage Dress Standing (full Studio Stage view)
            wardrobe.SetOutfit(MiyukiOutfitId.CrystalIdol, playShimmerFx: false);
            wardrobe.SetAccessories(false, false);
            bridge.SetBackdropPreset("Studio Stage");
            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetSeatedMode(false);
            bridge.SetSeatedDrapeWeights(0f, 0f);
            bridge.SetGesture("Wave", 5.0f);
            bridge.CameraDirector.SetView(CameraViewAngle.Standing, "full", immediate: true);
            yield return new WaitForSeconds(0.35f);
            for (int f = 0; f < 4; f++) yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "wardrobe_crystal_idol_standing.png"));

            // 5. Wardrobe Modal UI Open (Dual-Kawase + +0.16m camera offset + saved .vrm slot + PillDock)
            if (studioHud != null) studioHud.SetActive(prevHudActive);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetGesture("Idle", 0f);
            bridge.SetSeatedMode(true);
            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.CameraDirector.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            wardrobe.SetOutfit(MiyukiOutfitId.CozyKnit, playShimmerFx: false);
            wardrobe.SetAccessories(glasses: true, headphones: false);
            app.CompanionUi.OpenWardrobeModal();
            yield return new WaitForSeconds(0.45f);
            for (int f = 0; f < 4; f++) yield return null;
            Assert.That(app.CompanionUi.View.WardrobeModalRoot.activeSelf, Is.True);
            Assert.That(app.CompanionUi.View.PillDockWardrobeButton, Is.Not.Null);
            Assert.That(bridge.CameraDirector.ScreenHorizontalOffset, Is.GreaterThan(0.10f),
                "Opening Wardrobe Modal in Studio must shift Miyuki camera +0.16m left.");
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "wardrobe_modal_ui.png"));

            // Verify Overlay (460x640) Wardrobe Modal layout and real slot equip/return
            app.WindowController.SetMode(DesktopWindowMode.Overlay);
            yield return null;
            yield return null;
            Assert.That(app.CompanionUi.View.WardrobeModalRoot.activeSelf, Is.True);
            Assert.That(app.CompanionUi.View.DockWardrobeButton, Is.Not.Null);
            yield return CaptureAndSave(cam, 460, 640, Path.Combine(Path.GetTempPath(), "wardrobe_overlay_qa.png"));

            // Switch back to Studio and verify real external .vrm slot activation + 1-click return
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            if (app.AvatarLoader is VrmRuntimeAvatarLoader realSlotLoader && realSlotLoader.WardrobeSlots.Count > 0)
            {
                string sid = realSlotLoader.WardrobeSlots[0].slotId;
                Task<AvatarLoadResult> actTask = realSlotLoader.ActivateWardrobeSlotAsync(sid);
                while (!actTask.IsCompleted) yield return null;
                Assert.That(actTask.Result.Success, Is.True, actTask.Result.ErrorMessage);
                Assert.That(realSlotLoader.IsCustomAvatarActive, Is.True);
                Assert.That(realSlotLoader.ActiveWardrobeSlotId, Is.EqualTo(sid));

                realSlotLoader.ReturnToBuiltInWardrobe();
                Assert.That(realSlotLoader.IsCustomAvatarActive, Is.False);
                Assert.That(realSlotLoader.ActiveWardrobeSlotId, Is.Empty);
            }

            // Verify Smart Auto-Attire live triggers
            app.CompanionUi.CloseAllDrawers();
            wardrobe.SetSmartAutoAttireEnabled(true, evaluateNow: false);
            app.PomodoroController.ToggleStartPause();
            yield return null;
            Assert.That(wardrobe.GlassesEnabled, Is.True, "Pomodoro Focus with Smart Auto-Attire must equip Study Glasses.");

            app.PomodoroController.Reset();
            wardrobe.SetSmartAutoAttireEnabled(false, evaluateNow: false);
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe.SetAccessories(false, false);
        }

        [UnityTest]
        public IEnumerator Wardrobe20_LiveFabric_ModularLayers_PbrRoundTrip_AndRoundU1Captures()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(bridge.WardrobeController, Is.Not.Null);
            Assert.That(app.WardrobeStudioService, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            yield return null;

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string roundU1Dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_u1"));
            Directory.CreateDirectory(roundU1Dir);

            GameObject studioHud = app.CompanionUi.View.StudioHudRoot;
            bool prevHudActive = studioHud != null && studioHud.activeSelf;
            if (studioHud != null) studioHud.SetActive(false);

            MiyukiWardrobeController wardrobe = bridge.WardrobeController;
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetSeatedMode(true);
            bridge.SetAvatarRenderStyle("AnimeToon");
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe.SetAccessories(false, false);

            // 1. AnimeToon + MidnightVelvet Live Fabric + 4 Modular Layers (ScholarGlasses + WinterBeret + SilkScarf + FrostCapelet)
            app.WardrobeStudioService.SelectFabricPreset("MidnightVelvet", playShimmerFx: false);
            app.WardrobeStudioService.SelectBuiltInLayer(WardrobeLayerSlot.Eyewear, BuiltInAccessoryId.ScholarGlasses, playShimmerFx: false);
            app.WardrobeStudioService.SelectBuiltInLayer(WardrobeLayerSlot.Headwear, BuiltInAccessoryId.WinterBeret, playShimmerFx: false);
            app.WardrobeStudioService.SelectBuiltInLayer(WardrobeLayerSlot.Neckwear, BuiltInAccessoryId.SilkScarf, playShimmerFx: false);
            app.WardrobeStudioService.SelectBuiltInLayer(WardrobeLayerSlot.Shoulders, BuiltInAccessoryId.FrostCapelet, playShimmerFx: false);
            app.WardrobeStudioService.SetDeskChairCollidersEnabled(true);

            WardrobeStudioDiagnostics animeDiag = bridge.GetWardrobeStudioDiagnostics();
            Assert.That(animeDiag.ActiveFabricPresetId, Is.EqualTo("MidnightVelvet"));
            Assert.That(animeDiag.ActiveModularLayerCount, Is.EqualTo(4));
            Assert.That(animeDiag.StageColliderGroupCount, Is.EqualTo(7));
            Assert.That(animeDiag.ProtectedMaterialCount, Is.GreaterThanOrEqualTo(8));
            Assert.That(animeDiag.CustomMaterialCount, Is.GreaterThanOrEqualTo(6));

            bridge.CameraDirector.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            yield return new WaitForSeconds(0.22f);
            for (int f = 0; f < 5; f++) yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(roundU1Dir, "wardrobe_u1_layered_anime_studio.png"));

            // 2. SemiRealisticPBR + SakuraSilk Live Fabric + VelvetRibbonBow + CrystalChoker
            bridge.SetAvatarRenderStyle("SemiRealisticPBR");
            app.WardrobeStudioService.SelectFabricPreset("SakuraSilk", playShimmerFx: false);
            app.WardrobeStudioService.ClearLayer(WardrobeLayerSlot.Eyewear);
            app.WardrobeStudioService.ClearLayer(WardrobeLayerSlot.Shoulders);
            app.WardrobeStudioService.SelectBuiltInLayer(WardrobeLayerSlot.Headwear, BuiltInAccessoryId.VelvetRibbonBow, playShimmerFx: false);
            app.WardrobeStudioService.SelectBuiltInLayer(WardrobeLayerSlot.Neckwear, BuiltInAccessoryId.CrystalChoker, playShimmerFx: false);
            yield return new WaitForSeconds(0.22f);
            for (int f = 0; f < 5; f++) yield return null;

            Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));
            Assert.That(bridge.GetWardrobeStudioDiagnostics().ActiveFabricPresetId, Is.EqualTo("SakuraSilk"));
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(roundU1Dir, "wardrobe_u1_layered_pbr_studio.png"));

            // 3. Option 1 Visible-Hands ASMR hides obstructing layers cleanly without throwing
            app.WardrobeStudioService.SelectBuiltInLayer(WardrobeLayerSlot.Headwear, BuiltInAccessoryId.WinterBeret, playShimmerFx: false);
            app.WardrobeStudioService.SelectBuiltInLayer(WardrobeLayerSlot.Neckwear, BuiltInAccessoryId.SilkScarf, playShimmerFx: false);
            bridge.ActivityController.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            yield return null;
            Assert.That(wardrobe.ModularLayers.IsLayerVisible(WardrobeLayerSlot.Headwear), Is.False);
            Assert.That(wardrobe.ModularLayers.IsLayerVisible(WardrobeLayerSlot.Neckwear), Is.False);

            // 4. Wardrobe 2.0 & Live Fabric Studio Modal UI Capture in AnimeToon
            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetAvatarRenderStyle("AnimeToon");
            app.WardrobeStudioService.SelectFabricPreset("SnowflakeSatin", playShimmerFx: false);
            if (studioHud != null) studioHud.SetActive(prevHudActive);
            bridge.CameraDirector.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            app.CompanionUi.OpenWardrobeModal();
            Canvas.ForceUpdateCanvases();
            if (app.CompanionUi.View.WardrobeStudioView?.MainScrollRect != null)
            {
                app.CompanionUi.View.WardrobeStudioView.MainScrollRect.verticalNormalizedPosition = 0.62f;
            }
            yield return new WaitForSeconds(0.45f);
            for (int f = 0; f < 5; f++) yield return null;
            Assert.That(app.CompanionUi.View.WardrobeModalRoot.activeSelf, Is.True);
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(roundU1Dir, "wardrobe_u1_modal_ui_studio.png"));

            // Clean restore to neutral defaults
            app.CompanionUi.CloseAllDrawers();
            app.WardrobeStudioService.ClearLayer(WardrobeLayerSlot.Eyewear);
            app.WardrobeStudioService.ClearLayer(WardrobeLayerSlot.Headwear);
            app.WardrobeStudioService.ClearLayer(WardrobeLayerSlot.Neckwear);
            app.WardrobeStudioService.ClearLayer(WardrobeLayerSlot.Shoulders);
            app.WardrobeStudioService.ResetFabricProfile(playShimmerFx: false);
            app.WardrobeStudioService.SetDeskChairCollidersEnabled(true);
            bridge.SetAvatarRenderStyle("AnimeToon");
        }

        private static IEnumerator CaptureAndSave(Camera cam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();

            Transform uiTf = cam.transform.Find("MiyukiUiOverlayCamera");
            Camera uiCam = uiTf != null ? uiTf.GetComponent<Camera>() : null;
            UniversalAdditionalCameraData baseData = cam.GetUniversalAdditionalCameraData();
            bool renderUiOverlay = uiCam != null && uiCam.enabled && uiCam.gameObject.activeInHierarchy;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 4
            };
            rt.Create();

            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            if (!renderUiOverlay)
            {
                try
                {
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;

                    var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                    File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(tex));
                    UnityEngine.Object.Destroy(tex);
                    Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
                }
                finally
                {
                    RenderTexture.active = prevActive;
                    cam.targetTexture = prevTarget;
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }
                yield break;
            }

            UniversalAdditionalCameraData uiData = uiCam.GetUniversalAdditionalCameraData();
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 4
            };
            uiRt.Create();

            bool wasStacked = baseData != null && baseData.cameraStack != null && baseData.cameraStack.Contains(uiCam);
            RenderTexture prevUiTarget = uiCam.targetTexture;
            CameraClearFlags prevUiClear = uiCam.clearFlags;
            Color prevUiBg = uiCam.backgroundColor;
            float prevUiFov = uiCam.fieldOfView;
            CameraRenderType prevUiType = uiData != null ? uiData.renderType : CameraRenderType.Overlay;
            bool prevUiPost = uiData != null && uiData.renderPostProcessing;
            CameraOverrideOption prevUiColorOpt = uiData != null ? uiData.requiresColorOption : CameraOverrideOption.UsePipelineSettings;
            CameraOverrideOption prevUiDepthOpt = uiData != null ? uiData.requiresDepthOption : CameraOverrideOption.UsePipelineSettings;

            try
            {
                if (wasStacked)
                {
                    baseData.cameraStack.Remove(uiCam);
                }

                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;

                var texScene = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                texScene.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texScene.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                Shader.SetGlobalTexture("_CameraOpaqueTexture", rt);
                if (uiData != null)
                {
                    uiData.renderType = CameraRenderType.Base;
                    uiData.renderPostProcessing = false;
                    uiData.requiresColorOption = CameraOverrideOption.Off;
                    uiData.requiresDepthOption = CameraOverrideOption.Off;
                }
                uiCam.fieldOfView = cam.fieldOfView;
                uiCam.clearFlags = CameraClearFlags.SolidColor;
                uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                uiCam.targetTexture = uiRt;
                Canvas.ForceUpdateCanvases();
                uiCam.Render();
                RenderTexture.active = uiRt;

                var texUi = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                texUi.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texUi.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                Color[] sPx = texScene.GetPixels();
                Color[] uPx = texUi.GetPixels();
                for (int i = 0; i < sPx.Length; i++)
                {
                    float uA = uPx[i].a;
                    if (uA <= 0.0005f) continue;
                    Color sLin = sPx[i].linear;
                    Color uLin = uPx[i].linear;
                    Color outLin = new Color(
                        uLin.r + sLin.r * (1f - uA),
                        uLin.g + sLin.g * (1f - uA),
                        uLin.b + sLin.b * (1f - uA),
                        1f);
                    sPx[i] = outLin.gamma;
                }
                texScene.SetPixels(sPx);
                texScene.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texUi);
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                uiCam.targetTexture = prevUiTarget;
                uiCam.clearFlags = prevUiClear;
                uiCam.backgroundColor = prevUiBg;
                uiCam.fieldOfView = prevUiFov;
                if (uiData != null)
                {
                    uiData.renderType = prevUiType;
                    uiData.renderPostProcessing = prevUiPost;
                    uiData.requiresColorOption = prevUiColorOpt;
                    uiData.requiresDepthOption = prevUiDepthOpt;
                }
                if (wasStacked && baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
                {
                    baseData.cameraStack.Add(uiCam);
                }
                uiRt.Release();
                UnityEngine.Object.Destroy(uiRt);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }
    }
}
