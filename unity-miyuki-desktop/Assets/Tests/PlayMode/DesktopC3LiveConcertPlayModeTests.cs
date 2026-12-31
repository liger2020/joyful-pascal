using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    [TestFixture]
    public sealed class DesktopC3LiveConcertPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC3Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiSh3ProbeGridController.ClearGlobalUniforms();
            MiyukiLumenMirrorRenderFeature.DisableRuntime();
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator C3_LiveConcert_StageBroadcast_LiveFormationTransition_Dmx_AndRenders()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(app.Modules.Count, Is.EqualTo(15));
            Assert.That(app.LiveConcertService, Is.Not.Null);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_c3"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");

            // 1. Open Roster/Squad modal, switch to Live Concert tab, start show with live formation + DMX + Hype Burst
            app.CompanionUi.OpenRosterAndGroupModal();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 3; i++) yield return null;

            RosterGroupModalView modal = app.CompanionUi.View?.RosterGroupView;
            Assert.That(modal, Is.Not.Null);
            Assert.That(modal.TabLiveConcertButton, Is.Not.Null);
            Assert.That(modal.LiveConcertView, Is.Not.Null);

            modal.TabLiveConcertButton.onClick.Invoke();
            Assert.That(modal.LiveConcertView.TabBodyRoot.activeSelf, Is.True);
            Assert.That(modal.SquadRoomTabBody.activeSelf, Is.False);

            modal.LiveConcertView.StartStopButton.onClick.Invoke();
            modal.LiveConcertView.DmxToggleButton.onClick.Invoke();
            modal.LiveConcertView.HypePulseButton.onClick.Invoke();

            for (int i = 0; i < 8; i++)
            {
                app.LiveConcertService.Tick(0.05f);
                yield return null;
            }

            Assert.That(app.LiveConcertService.IsConcertActive, Is.True);
            Assert.That(app.CharacterRosterService.IsGroupDanceActive, Is.True);
            GroupDanceDirector gd = app.CharacterRosterService.Director;
            Assert.That(gd, Is.Not.Null);
            Assert.That(gd.ActiveDancerCount, Is.GreaterThanOrEqualTo(2));

            // Verify live mid-show formation change (UpdateLiveFormationAndSync) preserves >= 0.78 m pairwise separation
            Assert.That(app.LiveConcertService.SetLiveFormation("Triangle"), Is.True);
            Assert.That(app.LiveConcertService.SetLiveSyncPattern("CanonWave"), Is.True);
            for (int i = 0; i < 4; i++) yield return null;
            for (int a = 0; a < gd.Slots.Count; a++)
            {
                Vector3 pa = gd.Slots[a].RootTransform != null
                    ? gd.Slots[a].RootTransform.position
                    : gd.Slots[a].Actor.transform.position;
                for (int b = a + 1; b < gd.Slots.Count; b++)
                {
                    Vector3 pb = gd.Slots[b].RootTransform != null
                        ? gd.Slots[b].RootTransform.position
                        : gd.Slots[b].Actor.transform.position;
                    float dist = Vector3.Distance(pa, pb);
                    Assert.That(dist, Is.GreaterThanOrEqualTo(GroupFormationLibrary.MinPairwiseSeparationMeters - 0.005f), $"Dancers {a} and {b} too close ({dist:0.00}m)");
                }
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(modal.Rect);
            for (int i = 0; i < 4; i++) yield return null;

            // Render #1: Live Concert controls tab inside RosterAndGroupModal over active Crystal Holo Stage
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c3_live_concert_controls.png"));

            // 2. Close drawer, trigger Encore + manual Camera Cut + Hype Burst for full broadcast stage showcase
            app.CompanionUi.CloseAllDrawers();
            app.CompanionUi.ResetPointerIdle();
            Assert.That(app.LiveConcertService.TriggerEncore(), Is.True);
            app.LiveConcertService.TriggerCameraCut();
            app.LiveConcertService.TriggerHypePulse();
            for (int i = 0; i < 12; i++)
            {
                app.LiveConcertService.Tick(0.03f);
                yield return null;
            }
            Assert.That(app.LiveConcertService.Phase, Is.EqualTo(LiveConcertPhase.Encore));

            // Render #2: Full unobstructed Live Concert Encore broadcast stage
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c3_live_concert_stage_broadcast.png"));

            // 3. Clean teardown
            app.LiveConcertService.StopConcert("PlayMode cleanup");
            yield return null;
            Assert.That(app.LiveConcertService.IsConcertActive, Is.False);
            Assert.That(app.CharacterRosterService.IsGroupDanceActive, Is.False);
        }

        private static IEnumerator CaptureAndSaveWithUi(Camera cam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            uiRt.Create();

            Camera uiCam = null;
            var baseData = cam.GetUniversalAdditionalCameraData();
            if (baseData != null && baseData.cameraStack != null)
            {
                for (int i = 0; i < baseData.cameraStack.Count; i++)
                {
                    if (baseData.cameraStack[i] != null && baseData.cameraStack[i].name == "MiyukiUiOverlayCamera")
                    {
                        uiCam = baseData.cameraStack[i];
                        break;
                    }
                }
            }

            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                if (uiCam != null && baseData != null) baseData.cameraStack.Remove(uiCam);
                cam.targetTexture = rt;
                if (MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled) cam.Render();
                cam.Render();
                RenderTexture.active = rt;
                var texScene = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                texScene.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texScene.Apply(false, false);

                if (uiCam != null)
                {
                    var uiData = uiCam.GetUniversalAdditionalCameraData();
                    RenderTexture prevUiTarget = uiCam.targetTexture;
                    CameraClearFlags prevUiClear = uiCam.clearFlags;
                    Color prevUiBg = uiCam.backgroundColor;
                    float prevUiFov = uiCam.fieldOfView;
                    CameraRenderType prevUiType = uiData != null ? uiData.renderType : CameraRenderType.Overlay;
                    bool prevUiPost = uiData != null && uiData.renderPostProcessing;
                    try
                    {
                        Shader.SetGlobalTexture("_CameraOpaqueTexture", rt);
                        if (uiData != null)
                        {
                            uiData.renderType = CameraRenderType.Base;
                            uiData.renderPostProcessing = false;
                        }
                        uiCam.fieldOfView = cam.fieldOfView;
                        uiCam.clearFlags = CameraClearFlags.SolidColor;
                        uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                        uiCam.targetTexture = uiRt;
                        Canvas.ForceUpdateCanvases();
                        uiCam.Render();
                        RenderTexture.active = uiRt;

                        var texUi = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                        texUi.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                        texUi.Apply(false, false);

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
                        texScene.Apply(false, false);
                        UnityEngine.Object.Destroy(texUi);
                    }
                    finally
                    {
                        uiCam.targetTexture = prevUiTarget;
                        uiCam.clearFlags = prevUiClear;
                        uiCam.backgroundColor = prevUiBg;
                        uiCam.fieldOfView = prevUiFov;
                        if (uiData != null)
                        {
                            uiData.renderType = prevUiType;
                            uiData.renderPostProcessing = prevUiPost;
                        }
                        if (baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
                        {
                            baseData.cameraStack.Add(uiCam);
                        }
                    }
                }

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True);
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}
