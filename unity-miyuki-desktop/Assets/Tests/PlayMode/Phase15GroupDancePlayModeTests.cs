using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase15GroupDancePlayModeTests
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
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase15Play_" + Guid.NewGuid().ToString("N"));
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
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }

        [UnityTest]
        public IEnumerator Release30A_GroupDance_RosterModal_AndSharedRoomBanter_CaptureShowcaseRenders()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(app.CharacterRosterService, Is.Not.Null);
            Assert.That(app.GroupChatDirectorService, Is.Not.Null);
            Assert.That(app.Modules.Count, Is.EqualTo(15));

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round30a"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            yield return null;

            CharacterRosterService roster = app.CharacterRosterService;
            GroupChatDirectorService groupChat = app.GroupChatDirectorService;

            try
            {
                // 1. Trio Mixed-Style Group Dance on CrystalHoloStage (AnimeToon center + SemiRealisticPBR flankers)
                var trioSlots = new List<GroupDancerSlot>
                {
                    new GroupDancerSlot { AvatarId = "miyuki_primary", DisplayName = "Shiba Miyuki", RenderStyleMode = AvatarRenderStyleMode.AnimeToon, OutfitId = MiyukiOutfitId.HonorUniform, HeightScale = 1.0f },
                    new GroupDancerSlot { AvatarId = "aria_co", DisplayName = "Aria", RenderStyleMode = AvatarRenderStyleMode.SemiRealisticPbr, OutfitId = MiyukiOutfitId.CrystalIdol, HeightScale = 0.98f },
                    new GroupDancerSlot { AvatarId = "sora_co", DisplayName = "Sora", RenderStyleMode = AvatarRenderStyleMode.SemiRealisticPbr, OutfitId = MiyukiOutfitId.CozyKnit, HeightScale = 0.98f }
                };
                var trioOpts = new GroupDanceLaunchOptions
                {
                    SquadCount = 3,
                    Formation = GroupFormationPreset.Triangle,
                    SyncPattern = GroupSyncPattern.Unison,
                    StageMode = DanceStageMode.CrystalHoloStage,
                    CameraMode = GroupCameraMode.WideFormation,
                    RoutineId = MiyukiDanceController.CrystalIdolStepId
                };
                Task<bool> trioTask = roster.Director.StartGroupDanceAsync(trioOpts, trioSlots);
                float dl = Time.realtimeSinceStartup + 10f;
                while (!trioTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                Assert.That(trioTask.Result, Is.True);
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False, "Mixed AnimeToon + PBR trio must keep outlines enabled.");
                roster.Director.PreviewGroupDanceAtTime(1.6f, GroupCameraMode.WideFormation);
                yield return null;
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "group_dance_trio_mixed_style.png"));

                // 2. 5-Dancer VShape CanonWave 0.5-beat ripple
                var vShapeOpts = new GroupDanceLaunchOptions
                {
                    SquadCount = 5,
                    Formation = GroupFormationPreset.VShape,
                    SyncPattern = GroupSyncPattern.CanonWave,
                    CanonBeatLag = 0.5f,
                    StageMode = DanceStageMode.CrystalHoloStage,
                    CameraMode = GroupCameraMode.WideFormation,
                    RoutineId = MiyukiDanceController.CozyPopGrooveId
                };
                Task<bool> vTask = roster.Director.StartGroupDanceAsync(vShapeOpts);
                dl = Time.realtimeSinceStartup + 10f;
                while (!vTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                Assert.That(vTask.Result, Is.True);
                Assert.That(roster.Director.ActiveDancerCount, Is.EqualTo(5));
                roster.Director.PreviewGroupDanceAtTime(2.0f, GroupCameraMode.WideFormation);
                yield return null;
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "group_dance_vshape_5_dancers.png"));

                roster.StopGroupDance();
                yield return null;

                // 3. Frosted-Glass Squad & Group Room Modal open in Studio
                roster.AddMixedStyleClone("Sora", "SemiRealisticPBR");
                app.CompanionUi.OpenRosterAndGroupModal();
                app.CompanionUi.ResetPointerIdle();
                yield return new WaitForSeconds(0.45f);
                for (int f = 0; f < 4; f++) yield return null;
                Assert.That(app.CompanionUi.View.RosterGroupModalRoot.activeSelf, Is.True);
                Assert.That(app.CompanionUi.View.StudioSquadPillButton.gameObject.activeInHierarchy, Is.True);
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "roster_group_modal_studio.png"));

                // 4. Shared-Room 2-companion Co-Presence + Look-At Head Turn + Banter Turn in Chat
                app.CompanionUi.CloseAllDrawers();
                var cfg2 = roster.GroupConfig.Clone();
                cfg2.squadCount = 2;
                cfg2.formation = "Duo";
                cfg2.groupBanterEnabled = true;
                roster.UpdateGroupConfig(cfg2);

                Task<bool> roomTask = roster.StartSharedRoomAsync();
                dl = Time.realtimeSinceStartup + 10f;
                while (!roomTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                Assert.That(roomTask.Result, Is.True);
                Assert.That(roster.IsSharedRoomActive, Is.True);
                Assert.That(groupChat.IsGroupRoomActive, Is.True);

                app.CompanionUi.OpenChatDrawer();
                Task<LlmChatResponse> chatTask = app.CompanionUi.SendChatMessageAsync("Miyuki and Aria, what should we focus on tonight?");
                dl = Time.realtimeSinceStartup + 10f;
                while (!chatTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                Assert.That(chatTask.Result, Is.Not.Null);
                Assert.That(groupChat.LastBanterTurnCount, Is.EqualTo(1));
                app.CompanionUi.HideSpeechBubble();

                for (int i = 0; i < 6; i++)
                {
                    roster.Director.StepSharedRoomHangout(0.08f);
                    yield return null;
                }
                Assert.That(roster.Director.Slots[0].LookAtTarget.x, Is.GreaterThan(0.5f));
                if (bridge.IkController != null)
                {
                    Assert.That(bridge.IkController.ikActive, Is.False, "Primary IkController must stay inactive during hangout so LookAt does not double-rotate.");
                }
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "group_chat_banter_studio.png"));

                roster.StopSharedRoom();
                Assert.That(roster.IsSharedRoomActive, Is.False);
                Assert.That(bridge.IsSpeaking, Is.False);
                Assert.That(bridge.CurrentEmotion, Is.EqualTo("neutral"));
                if (bridge.IkController != null)
                {
                    Assert.That(bridge.IkController.ikActive, Is.False);
                }
                yield return null;

                // 5. Real external .vrm import & GroupDanceDirector LoadExternalVrmRootAsync verification
                string bundledVrmPath = Path.Combine(Application.dataPath, "Models", "shiba_miyuki.vrm");
                if (File.Exists(bundledVrmPath))
                {
                    Task<CharacterRosterEntryDto> importTask = roster.ImportExternalVrmEntryAsync(bundledVrmPath, "Miyuki Ext", "SemiRealisticPBR");
                    dl = Time.realtimeSinceStartup + 10f;
                    while (!importTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                    Assert.That(importTask.Result, Is.Not.Null);

                    var extCfg = roster.GroupConfig.Clone();
                    extCfg.squadCount = 2;
                    extCfg.formation = "Duo";
                    extCfg.rosterMemberIds = new List<string> { "miyuki_primary", importTask.Result.characterId };
                    roster.UpdateGroupConfig(extCfg);

                    Task<bool> extRoomTask = roster.StartSharedRoomAsync();
                    dl = Time.realtimeSinceStartup + 25f;
                    while (!extRoomTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                    Assert.That(extRoomTask.Result, Is.True, "StartSharedRoomAsync with real external VRM must succeed.");
                    Assert.That(roster.Director.ActiveDancerCount, Is.EqualTo(2));
                    Assert.That(roster.Director.Slots[1].Actor, Is.Not.Null);
                    yield return null;
                    roster.StopSharedRoom();
                    yield return null;
                }

                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                roster.StopGroupDance();
                roster.StopSharedRoom();
                app.CompanionUi.CloseAllDrawers();
                app.CompanionUi.HideSpeechBubble();
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetWorkPeriod("Auto", immediate: true);
                bridge.SetRoomRealismBlend(0f);
                bridge.SetExpression("Neutral");
            }
            yield return null;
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

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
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
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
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
                if (wasStacked) baseData.cameraStack.Remove(uiCam);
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
                    sPx[i] = new Color(uLin.r + sLin.r * (1f - uA), uLin.g + sLin.g * (1f - uA), uLin.b + sLin.b * (1f - uA), 1f).gamma;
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
                    baseData.cameraStack.Add(uiCam);
                uiRt.Release();
                UnityEngine.Object.Destroy(uiRt);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }
    }
}
