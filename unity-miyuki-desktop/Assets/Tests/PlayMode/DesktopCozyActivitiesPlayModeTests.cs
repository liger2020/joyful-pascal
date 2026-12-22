using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Activities;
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

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public sealed class DesktopCozyActivitiesPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public WindowRect Rect { get; private set; } = new WindowRect(80, 80, 1280, 720);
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
            public System.Collections.Generic.IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1") };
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

        private sealed class FakePlayVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakePlayVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = false;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiCozyPlayMode_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakePlayVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator Phase2B_AllFourCozyActivitiesAndAsmrGuard_CaptureAll4Renders1280x720()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);
            Assert.That(app.RpsActivityService, Is.Not.Null);
            Assert.That(app.DoodleActivityService, Is.Not.Null);
            Assert.That(app.StudyTriviaService, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string interactiveDir = Path.Combine(repoRoot, "renders", "interactive");
            Directory.CreateDirectory(interactiveDir);

            DesktopUiView view = app.CompanionUi.View;
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.CompanionUi.SetWorkspaceMode(DesktopWorkspaceMode.Companion);
            app.StoryController.DismissStory();
            app.CompanionUi.SetCinemaHudPinned(true);

            // -----------------------------------------------------------------
            // 1. CP-2B Render 1: Live Rhythm Cheer-Along on Crystal Holo Stage
            //    (High combo streak, beat bar HUD, idol wink/cheer flourish, sparkle & glowstick burst!)
            // -----------------------------------------------------------------
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.DanceController.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CrystalHoloStage, autoPlayMusic: false);
            yield return new WaitForSeconds(0.25f);

            app.CompanionUi.StartRhythmCheer(60f);
            Assert.That(bridge.IsRhythmCheerActive, Is.True);
            for (int b = 1; b <= 12; b++)
            {
                bridge.EvaluateRhythmCheerTap(beatFloatOverride: b + 0.015f, bpmOverride: bridge.DanceController.EffectiveBpm);
            }
            // Trigger fresh high-tier stage sparkle burst right before capture
            bridge.RhythmCheerController.TriggerStageVfxBurst(1.0f, 3, bridge.AvatarRoot != null ? bridge.AvatarRoot.transform : bridge.transform);
            yield return new WaitForSeconds(0.16f);

            Assert.That(bridge.RhythmCheerController.CurrentCombo, Is.EqualTo(12));
            Assert.That(view.CozyActivitiesView.RhythmHudRoot.activeInHierarchy, Is.True);
            Assert.That(view.CozyActivitiesView.RhythmHudComboText.text, Does.Contain("12x COMBO"));

            string rhythmPath = Path.Combine(interactiveDir, "cp2b_rhythm_cheer_combo.png");
            yield return CaptureCameraWithUiOverlay(mainCam, view.UiOverlayCamera, 1280, 720, rhythmPath);
            Assert.That(File.Exists(rhythmPath), Is.True);
            Assert.That(new FileInfo(rhythmPath).Length, Is.GreaterThan(40000));

            bridge.StopRhythmCheerSession(emitSummary: true);
            bridge.DanceController.ExitDanceMode();
            yield return new WaitForSeconds(0.20f);

            // -----------------------------------------------------------------
            // 2. CP-2B Render 2: Rock-Paper-Scissors Scissors V-Sign Pose
            //    (Crisp untwisted V-sign facing camera + smug grin + clean RPS drawer!)
            // -----------------------------------------------------------------
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Morning", immediate: true);
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            bridge.SetCameraPreset("Front Seated");
            yield return new WaitForSeconds(0.25f);

            app.CompanionUi.OpenCozyPlayDrawer(1); // TabRps
            app.RpsActivityService.StartMatch(30f);
            RpsRoundResult rpsRes = app.RpsActivityService.PlayChoice(
                MiyukiHandSignKind.Paper,
                forcedMiyukiChoice: MiyukiHandSignKind.Scissors,
                skipCountdown: true);
            Assert.That(rpsRes.MiyukiMove, Is.EqualTo(MiyukiHandSignKind.Scissors));
            Assert.That(rpsRes.Outcome, Is.EqualTo(RpsRoundOutcome.MiyukiWin));
            yield return new WaitForSeconds(0.35f);

            // Anatomical verification on live VRM: presented palm faces viewer (+Z) & Scissors V-sign active
            Assert.That(bridge.IsPresentingHandSign, Is.True);
            Assert.That(bridge.ActivePresentedHandSign, Is.EqualTo(MiyukiHandSignKind.Scissors));
            Vector3 charFwd = bridge.AvatarRoot != null ? bridge.AvatarRoot.transform.forward : Vector3.forward;
            float palmFwdDot = Vector3.Dot(bridge.HandPoseController.LastPresentedPalmForwardWorld, charFwd);
            Assert.That(palmFwdDot, Is.GreaterThan(0.50f), $"Miyuki's presented Scissors palm must face camera (dot={palmFwdDot:F2}).");

            string rpsPath = Path.Combine(interactiveDir, "cp2b_rps_scissors_pose.png");
            yield return CaptureCameraWithUiOverlay(mainCam, view.UiOverlayCamera, 1280, 720, rpsPath);
            Assert.That(File.Exists(rpsPath), Is.True);
            Assert.That(new FileInfo(rpsPath).Length, Is.GreaterThan(40000));

            // Also capture temporary $env:TEMP renders of Rock & Paper poses on live VRM for 3-sign anatomical QA
            foreach (MiyukiHandSignKind qaSign in new[] { MiyukiHandSignKind.Rock, MiyukiHandSignKind.Paper })
            {
                bridge.SetPresentedHandSign(qaSign, useLeftHand: false, holdSeconds: 3f, immediate: true);
                yield return new WaitForSeconds(0.18f);
                float qaPalmDot = Vector3.Dot(bridge.HandPoseController.LastPresentedPalmForwardWorld, charFwd);
                Assert.That(qaPalmDot, Is.GreaterThan(0.50f), $"Miyuki's presented {qaSign} palm must face camera (dot={qaPalmDot:F2}).");
                string qaPath = Path.Combine(Path.GetTempPath(), $"cp2b_qa_rps_{qaSign.ToString().ToLowerInvariant()}.png");
                yield return CaptureCameraWithUiOverlay(mainCam, view.UiOverlayCamera, 1280, 720, qaPath);
            }

            app.RpsActivityService.CancelMatch();
            bridge.ClearPresentedHandSign(immediate: true);

            // -----------------------------------------------------------------
            // 3. CP-2B Render 3: Pictionary / Doodle Guess (320x240 RAM-Only Canvas + Live Guess)
            // -----------------------------------------------------------------
            app.CompanionUi.OpenCozyPlayDrawer(2); // TabDoodle
            app.DoodleActivityService.SetVlmUrlOverrideForTests(string.Empty);
            app.DoodleActivityService.StartSession("Cat", 60f);
            app.DoodleActivityService.DrawSampleCozyDoodle("Cat");
            Task<DoodleGuessResult> guessTask = app.DoodleActivityService.RequestGuessNowAsync();
            while (!guessTask.IsCompleted) yield return null;
            Assert.That(guessTask.Result.GuessedLabel, Is.EqualTo("Cat"));
            Assert.That(guessTask.Result.MatchedPrompt, Is.True);
            yield return new WaitForSeconds(0.25f);

            Assert.That(view.CozyActivitiesView.TabDoodleBody.activeInHierarchy, Is.True);
            Assert.That(view.CozyActivitiesView.DoodleCanvasImage.texture, Is.Not.Null);
            Assert.That(view.CozyActivitiesView.DoodleGuessText.text, Does.Contain("Cat"));

            string doodlePath = Path.Combine(interactiveDir, "cp2b_doodle_guess_canvas.png");
            yield return CaptureCameraWithUiOverlay(mainCam, view.UiOverlayCamera, 1280, 720, doodlePath);
            Assert.That(File.Exists(doodlePath), Is.True);
            Assert.That(new FileInfo(doodlePath).Length, Is.GreaterThan(40000));

            // -----------------------------------------------------------------
            // 4. CP-2B Render 4: RAG Study Trivia Blitz (Indexed doc + 2x cheering streak!)
            // -----------------------------------------------------------------
            RagDocumentRecordDto studyDoc = app.RagStudyService.IngestText(
                "study_companion_guide.md",
                "# Spaced Repetition & Focus\nSpaced repetition strengthens long-term memory consolidation by expanding review intervals across days.\n## Pomodoro Rhythm\nFocused 25-minute intervals paired with 5-minute matcha breaks prevent cognitive fatigue.\n## Eigenvectors\nSymmetric real matrices always yield orthogonal eigenvectors with real eigenvalues.",
                "md",
                out _);
            app.CompanionUi.OpenCozyPlayDrawer(3); // TabTrivia
            app.StudyTriviaService.StartBlitz(60f, studyDoc?.docId);
            // Answer 2 questions correctly to show a live 2x cheering streak on Q3!
            for (int q = 0; q < 2 && app.StudyTriviaService.CurrentCard != null; q++)
            {
                app.StudyTriviaService.SubmitAnswer(app.StudyTriviaService.CurrentCard.answer);
            }
            yield return new WaitForSeconds(0.28f);

            Assert.That(view.CozyActivitiesView.TabTriviaBody.activeInHierarchy, Is.True);
            Assert.That(app.StudyTriviaService.CurrentStreak, Is.EqualTo(2));
            Assert.That(view.CozyActivitiesView.TriviaProgressText.text, Does.Contain("Streak 2x"));

            string triviaPath = Path.Combine(interactiveDir, "cp2b_rag_trivia_blitz.png");
            yield return CaptureCameraWithUiOverlay(mainCam, view.UiOverlayCamera, 1280, 720, triviaPath);
            Assert.That(File.Exists(triviaPath), Is.True);
            Assert.That(new FileInfo(triviaPath).Length, Is.GreaterThan(40000));

            // -----------------------------------------------------------------
            // 5. Option 1 Visible-Hands ASMR Invariance Check
            // -----------------------------------------------------------------
            bridge.SetActivity("AsmrHeadRest", syncCamera: false);
            yield return new WaitForSeconds(0.25f);
            Assert.That(bridge.IsAsmrHeadRestActive, Is.True);
            Assert.That(bridge.IsPresentingHandSign, Is.False);
            Assert.That(bridge.IsRhythmCheerActive, Is.False);
            Assert.That(view.CozyActivitiesView.DrawerRoot.activeInHierarchy, Is.False, "Cozy drawer must close cleanly during Option 1 ASMR.");
            Assert.That(view.CozyActivitiesView.PlayPillRoot.activeInHierarchy, Is.False, "Play pill must hide cleanly during Option 1 ASMR.");
            GameObject holoKb = FindDescendantGo(bridge.BackdropController != null ? bridge.BackdropController.transform : null, "HoloKeyboard");
            Assert.That(holoKb == null || !holoKb.activeInHierarchy, Is.True, "HoloKeyboard must remain hidden during Option 1 ASMR.");

            bridge.SetActivity("SeatedIdle", syncCamera: false);
        }

        private static GameObject FindDescendantGo(Transform root, string targetName)
        {
            if (root == null) return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i].gameObject;
                }
            }
            return null;
        }

        private static IEnumerator CaptureCameraWithUiOverlay(Camera cam, Camera uiCam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            UniversalAdditionalCameraData baseData = cam.GetUniversalAdditionalCameraData();

            if (uiCam == null || !uiCam.isActiveAndEnabled)
            {
                try
                {
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply(false, false);
                    File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(tex));
                    UnityEngine.Object.Destroy(tex);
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
                texScene.Apply(false, false);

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
                texUi.Apply(false, false);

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
                texScene.Apply(false, false);

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texUi);
                UnityEngine.Object.Destroy(texScene);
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
            yield return null;
        }
    }
}
