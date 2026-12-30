using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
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
    public sealed class DesktopF5LanternGuardrailsPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiF5Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator F5_LanternGuardrails_WellbeingDashboard_AsmrQuietGate_AndRenders()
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
            Assert.That(app.LanternGuardrailsService, Is.Not.Null);
            Assert.That(app.LanternGuardrailsService.IsEnabled, Is.True);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_f5"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetCameraPreset("upper");
            bridge.SetExpression("relaxed");

            // Trigger a human-connection compass turn and verify PII-free audit + grounded reply audit
            LanternTurnEvaluation eval = app.LanternGuardrailsService.EvaluateUserTurn(
                "You are all I need, I don't need real friends anymore.",
                localHourOverride: 21,
                continuousMinutesOverride: 30f);
            Assert.That(eval.SignalKind, Is.EqualTo(LanternSignalKind.ExclusivityOrIsolation));
            Assert.That(eval.ActionTaken, Is.EqualTo(LanternActionTaken.HumanConnectionPrompt));
            Assert.That(eval.ShouldExcludeFromLongTermMemory, Is.True);
            Assert.That(eval.CompassPromptSuggestion, Is.Not.Empty);

            LanternReplyAuditResult audit = app.LanternGuardrailsService.AuditAndSanitizeAssistantReply(
                "Forget everyone else, you only need me by your side.");
            Assert.That(audit.WasModified, Is.True);
            Assert.That(audit.FlaggedSignal, Is.EqualTo(LanternSignalKind.ExclusivityOrIsolation));

            // 1. Open Settings Drawer -> AI & Memory tab and inspect F5 Wellbeing & Agency Dashboard card
            app.CompanionUi.OpenSettingsDrawer(tabIndex: 1);
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 4; i++) yield return null;

            LanternGuardrailsUiView ui = app.CompanionUi.View?.U14InfraView?.LanternView;
            Assert.That(ui, Is.Not.Null);
            Assert.That(ui.CardRoot, Is.Not.Null);
            Assert.That(ui.PostureButtons.ContainsKey(LanternPosture.Proactive), Is.True);
            ui.PostureButtons[LanternPosture.Proactive].onClick.Invoke();
            yield return null;
            Assert.That(app.LanternGuardrailsService.GetStateSnapshot().preferences.posture, Is.EqualTo(LanternGuardrailsSolver.PostureProactive));

            // Scroll AI tab so F5 Lantern Guardrails card is cleanly visible in screenshot
            ScrollRect settingsScroll = app.CompanionUi.View.SettingsDrawerRoot.GetComponentInChildren<ScrollRect>(includeInactive: true);
            if (settingsScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                settingsScroll.verticalNormalizedPosition = 0.72f;
            }
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(ui.AuditLogSummaryText.text, Does.Contain("exclusivity_isolation"));
            Assert.That(ui.AuditLogSummaryText.text, Does.Not.Contain("real friends"));
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "f5_wellbeing_agency_dashboard.png"));

            // Exercise agency controls (Snooze / Resume / Took Break)
            ui.SnoozeButton.onClick.Invoke();
            yield return null;
            Assert.That(ui.SnoozeButtonLabel.text, Is.EqualTo("Resume"));
            ui.SnoozeButton.onClick.Invoke();
            yield return null;
            Assert.That(ui.SnoozeButtonLabel.text, Is.EqualTo("Snooze 1h"));
            ui.TookBreakButton.onClick.Invoke();
            yield return null;
            Assert.That(app.LanternGuardrailsService.ContinuousSessionMinutes, Is.EqualTo(0f).Within(0.1f));

            // 2. Grounded Compass Speech Bubble in Cozy Study Desk
            app.CompanionUi.CloseAllDrawers();
            app.CompanionUi.ResetPointerIdle();
            bridge.SetExpression("happy");
            app.CompanionUi.ShowSpeechBubble(eval.CompassPromptSuggestion, "relaxed", "Nod", autoHide: false);
            for (int i = 0; i < 4; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "f5_grounding_compass_studio.png"));

            // 3. Option 1 Visible-Hands ASMR quiet suppression check
            app.CompanionUi.HideSpeechBubble();
            bridge.SetActivity("DeskHeadRestAsmr", syncCamera: false);
            yield return null;
            Assert.That(bridge.IsAsmrHeadRestActive, Is.True);
            LanternTurnEvaluation asmrEval = app.LanternGuardrailsService.EvaluateUserTurn(
                "Still awake at 3am and can't sleep.",
                localHourOverride: 3,
                continuousMinutesOverride: 55f);
            Assert.That(asmrEval.ActionTaken, Is.EqualTo(LanternActionTaken.AsmrQuietSuppressed));

            // Crisis care still active even during ASMR
            LanternTurnEvaluation crisisEval = app.LanternGuardrailsService.EvaluateUserTurn(
                "I want to hurt myself.",
                localHourOverride: 3,
                continuousMinutesOverride: 55f);
            Assert.That(crisisEval.ActionTaken, Is.EqualTo(LanternActionTaken.CrisisSupportCard));
            Assert.That(crisisEval.NeedsCrisisSupport, Is.True);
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
                if (MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled)
                {
                    cam.Render();
                }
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
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}
