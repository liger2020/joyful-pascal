#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.Avatar;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Editor
{
    public static class Phase34RenderCapture
    {
        private const string ScenePath = "Assets/Scenes/DesktopCompanion.unity";
        private const int Width = 1280;
        private const int Height = 720;

        public static void CapturePhase34Renders()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Camera cam = Camera.main;
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var camDir = UnityEngine.Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();

            if (cam == null || bridge == null || env == null || camDir == null || activity == null)
            {
                throw new InvalidOperationException("DesktopCompanion.unity is missing required Phase 3-4 components.");
            }

            bridge.ResolveReferences();
            if (backdrop != null) backdrop.SetArHidden(false);
            bridge.SetBackdropPreset("Cozy Study Desk");

            SkinnedMeshRenderer[] avatarSmrs = bridge.AvatarRoot != null
                ? bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                : Array.Empty<SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer smr in avatarSmrs)
            {
                if (smr != null) smr.forceMatrixRecalculationPerRender = true;
            }

            // Warmup shaders & URP targets after seated pose is applied
            activity.PreviewActivityAtTime(MiyukiActivityState.SeatedIdle, 0.5f);
            var steamPs = GameObject.Find("TeacupSteamParticles")?.GetComponent<ParticleSystem>();
            if (steamPs != null)
            {
                steamPs.Clear(true);
                steamPs.Simulate(1.4f, true, true);
                steamPs.Pause(true);
            }
            Shader.WarmupAllShaders();
            CaptureWarmup(cam);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string rendersDir = Path.Combine(repoRoot, "renders");
            Directory.CreateDirectory(rendersDir);

            // 1. Re-capture Round 1 Polish: updated Sit_Chair_Drape + palms-down Seated_Idle_Breathe
            env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
            activity.PreviewActivityAtTime(MiyukiActivityState.SeatedIdle, 0.5f);
            camDir.SetView(CameraViewAngle.Standing, "full", immediate: true);
            // Force Cozy seated full framing for full desk silhouette + upper window header/fairy lights
            cam.fieldOfView = 31f;
            cam.transform.position = new Vector3(0.42f, 1.16f, 2.86f);
            cam.transform.LookAt(new Vector3(0f, 0.90f, 0.05f));
            CaptureCamera(cam, Path.Combine(rendersDir, "phase2_cozy_desk_full.png"));

            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase2_cozy_desk_upper.png"));

            // 2. Phase 3 Time-of-Day & Weather VFX Captures
            activity.PreviewActivityAtTime(MiyukiActivityState.SeatedIdle, 0.0f);
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);

            env.SetWorkPeriod(WorkPeriod.Morning, immediate: true);
            env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
            env.SimulateWeatherForPreview(1.6f);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase3_morning_clear.png"));

            env.SetWorkPeriod(WorkPeriod.Sunset, immediate: true);
            env.SetWeatherPreset(WeatherPreset.LightRain, immediate: true);
            env.SimulateWeatherForPreview(2.2f);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase3_sunset_rain.png"));

            env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            env.SetWeatherPreset(WeatherPreset.CherryBlossoms, immediate: true);
            env.SimulateWeatherForPreview(2.5f);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase3_night_sakura.png"));

            env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            env.SetWeatherPreset(WeatherPreset.Fireworks, immediate: true);
            env.SimulateWeatherForPreview(1.8f);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase3_night_fireworks.png"));

            // 3. Phase 4 Full-Body Seated/Prop Activities + 4-Angle Camera Choreography
            env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
            env.SimulateWeatherForPreview(1.0f);

            activity.PreviewActivityAtTime(MiyukiActivityState.WorkingFocus, 1.6f);
            camDir.SetView(CameraViewAngle.ThreeQuarterWork, "upper", immediate: true);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase4_typing_three_quarter.png"));

            activity.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 2.25f);
            LogPoseDiag("SipTea_BeforeCam", bridge, activity);
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase4_sip_tea_peak.png"));
            LogPoseDiag("SipTea_AfterCam", bridge, activity);

            activity.PreviewActivityAtTime(MiyukiActivityState.BreakStretch, 2.1f);
            LogPoseDiag("StretchYawn_BeforeCam", bridge, activity);
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase4_stretch_yawn.png"));

            activity.PreviewActivityAtTime(MiyukiActivityState.GreetingWave, 2.5f);
            camDir.SetView(CameraViewAngle.Standing, "full", immediate: true);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase4_standup_wave.png"));

            activity.PreviewActivityAtTime(MiyukiActivityState.AsmrHeadRest, 1.5f);
            LogPoseDiag("Asmr_BeforeCam", bridge, activity);
            camDir.SetView(CameraViewAngle.DeskHeadRestAsmr, "face", immediate: true);
            CaptureCamera(cam, Path.Combine(rendersDir, "phase4_asmr_headrest_closeup.png"));
            CaptureCamera(cam, Path.Combine(rendersDir, "asmr_diag_closeup_no_ui.png"));

            // Desk-height 3/4 side contact check (verifies stacked forearms grounded on mat & cheek contact)
            cam.fieldOfView = 26f;
            cam.transform.position = new Vector3(0.62f, 0.85f, 0.66f);
            cam.transform.LookAt(new Vector3(0.0f, 0.79f, 0.28f));
            CaptureCamera(cam, Path.Combine(rendersDir, "asmr_diag_side_contact.png"));

            // ChatListening (Lean_Desk_Drape = 0.22) check
            activity.PreviewActivityAtTime(MiyukiActivityState.ChatListening, 1.25f);
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            CaptureCamera(cam, Path.Combine(rendersDir, "asmr_diag_chat_listen.png"));

            // Restore clean default EditMode state without saving scene
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log($"[Phase34RenderCapture] Captured all Phase 3-4 verification renders to {rendersDir}");
        }

        [MenuItem("Miyuki Desktop/Capture 6-Frame Motion Filmstrips")]
        public static void CaptureMotionFilmstrips()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Camera cam = Camera.main;
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var camDir = UnityEngine.Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            var wardrobe = UnityEngine.Object.FindAnyObjectByType<MiyukiWardrobeController>();

            if (cam == null || bridge == null || env == null || camDir == null || activity == null || dance == null)
            {
                throw new InvalidOperationException("DesktopCompanion.unity is missing required components for CaptureMotionFilmstrips.");
            }

            bridge.ResolveReferences();
            if (backdrop != null) backdrop.SetArHidden(false);
            bridge.SetBackdropPreset("Cozy Study Desk");

            SkinnedMeshRenderer[] avatarSmrs = bridge.AvatarRoot != null
                ? bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                : Array.Empty<SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer smr in avatarSmrs)
            {
                if (smr != null) smr.forceMatrixRecalculationPerRender = true;
            }

            activity.PreviewActivityAtTime(MiyukiActivityState.SeatedIdle, 0.5f);
            Shader.WarmupAllShaders();
            CaptureWarmup(cam);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string framesRoot = Path.Combine(repoRoot, "renders", "motion_qa", "frames");
            Directory.CreateDirectory(framesRoot);

            env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
            env.SimulateWeatherForPreview(1.0f);

            var manifestEntries = new List<string>();

            void CaptureActivityStrip(
                string clipKey,
                string displayTitle,
                MiyukiActivityState state,
                CameraViewAngle viewAngle,
                string subPreset,
                (float timeSec, string label)[] frames)
            {
                string clipDir = Path.Combine(framesRoot, clipKey);
                Directory.CreateDirectory(clipDir);
                if (dance.IsDanceActive) dance.ExitDanceMode();
                wardrobe?.SetSmartAutoAttireEnabled(false, evaluateNow: false);
                wardrobe?.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
                wardrobe?.SetAccessories(false, false);

                var frameJson = new List<string>();
                for (int i = 0; i < frames.Length; i++)
                {
                    activity.PreviewActivityAtTime(state, frames[i].timeSec);
                    camDir.SetView(viewAngle, subPreset, immediate: true);
                    string relPath = $"{clipKey}/frame_{i}.png";
                    CaptureCamera(cam, Path.Combine(clipDir, $"frame_{i}.png"));
                    frameJson.Add(
                        $"      {{\"file\": \"{relPath}\", \"t\": {frames[i].timeSec.ToString("0.00", CultureInfo.InvariantCulture)}, \"label\": \"{EscapeJson(frames[i].label)}\"}}");
                }
                manifestEntries.Add(
                    $"  \"{clipKey}\": {{\n" +
                    $"    \"title\": \"{EscapeJson(displayTitle)}\",\n" +
                    $"    \"frames\": [\n{string.Join(",\n", frameJson)}\n    ]\n  }}");
            }

            void CaptureDanceStrip(
                string clipKey,
                string displayTitle,
                string routineId,
                DanceStageMode stageMode,
                MiyukiOutfitId outfit,
                WorkPeriod period,
                (float timeSec, string label)[] frames)
            {
                string clipDir = Path.Combine(framesRoot, clipKey);
                Directory.CreateDirectory(clipDir);
                env.SetWorkPeriod(period, immediate: true);
                env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
                wardrobe?.SetSmartAutoAttireEnabled(false, evaluateNow: false);
                wardrobe?.SetOutfit(outfit, playShimmerFx: false);
                wardrobe?.SetAccessories(false, false);

                float[] bands = { 0.88f, 0.80f, 0.74f, 0.66f, 0.72f, 0.84f, 0.88f, 0.80f };
                var frameJson = new List<string>();
                for (int i = 0; i < frames.Length; i++)
                {
                    dance.PreviewDanceAtTime(routineId, frames[i].timeSec, stageMode, dynamicMvCam: false);
                    backdrop?.SetDanceAudioVisuals(0.85f, bands);
                    // Consistent clean full-body framing showing soaring fingertips to boots & foot locking
                    cam.fieldOfView = 30f;
                    cam.transform.position = new Vector3(0.0f, 0.98f, 3.82f);
                    cam.transform.LookAt(new Vector3(0.0f, 0.88f, 0.0f));
                    string relPath = $"{clipKey}/frame_{i}.png";
                    CaptureCamera(cam, Path.Combine(clipDir, $"frame_{i}.png"));
                    frameJson.Add(
                        $"      {{\"file\": \"{relPath}\", \"t\": {frames[i].timeSec.ToString("0.00", CultureInfo.InvariantCulture)}, \"label\": \"{EscapeJson(frames[i].label)}\"}}");
                }
                manifestEntries.Add(
                    $"  \"{clipKey}\": {{\n" +
                    $"    \"title\": \"{EscapeJson(displayTitle)}\",\n" +
                    $"    \"frames\": [\n{string.Join(",\n", frameJson)}\n    ]\n  }}");
            }

            // 4 Seated & Prop Activity Filmstrips
            CaptureActivityStrip(
                "Stretch_Yawn",
                "Seated_Overhead_Stretch_Yawn (4.2s)",
                MiyukiActivityState.BreakStretch,
                CameraViewAngle.FrontSeated,
                "upper",
                new[]
                {
                    (0.32f, "Anticipation"),
                    (0.90f, "Asym Lift"),
                    (1.45f, "Arch Sweep"),
                    (2.10f, "Yawn Peak"),
                    (2.95f, "Release Drop"),
                    (3.85f, "Desk Settle")
                });

            CaptureActivityStrip(
                "StandUp_Wave",
                "StandUp_Wave_And_Sit (5.0s)",
                MiyukiActivityState.GreetingWave,
                CameraViewAngle.Standing,
                "full",
                new[]
                {
                    (0.45f, "Forward Prep"),
                    (1.05f, "Stand Rise"),
                    (2.02f, "Wave Sweep L"),
                    (2.50f, "Wave Peak R"),
                    (3.60f, "Sit Return"),
                    (4.45f, "Seated Settle")
                });

            CaptureActivityStrip(
                "Sip_Tea",
                "Seated_Sip_Tea (4.5s)",
                MiyukiActivityState.SippingTea,
                CameraViewAngle.FrontSeated,
                "upper",
                new[]
                {
                    (0.45f, "Gaze + Reach"),
                    (0.99f, "Handle Grab"),
                    (1.55f, "Lift Arc"),
                    (2.25f, "Warm Sip Peak"),
                    (3.25f, "Lower Arc"),
                    (4.15f, "Saucer Return")
                });

            CaptureActivityStrip(
                "Typing_CAD",
                "Seated_Typing_CAD (4.0s)",
                MiyukiActivityState.WorkingFocus,
                CameraViewAngle.ThreeQuarterWork,
                "upper",
                new[]
                {
                    (0.05f, "Burst 1 Start"),
                    (0.65f, "Burst 1 Mid"),
                    (1.30f, "CAD Glance"),
                    (1.85f, "Enter Tap"),
                    (2.70f, "Burst 2 Mid"),
                    (3.45f, "Cadence Rest")
                });

            // 3 Multi-Phrase AIST++ Real Mocap Dance Filmstrips (24-32s @ 120 BPM)
            CaptureDanceStrip(
                "Dance_Cozy_Pop_Groove",
                "Dance_Cozy_Pop_Groove (24.0s AIST++ 3-Phrase @ 120 BPM)",
                MiyukiDanceController.CozyPopGrooveId,
                DanceStageMode.CozyRoomOpenFloor,
                MiyukiOutfitId.HonorUniform,
                WorkPeriod.Sunset,
                new[]
                {
                    (1.80f, "P1 Pop-Lock Hero"),
                    (5.00f, "P1 Lock Groove"),
                    (10.50f, "P2 Pop Chorus"),
                    (14.00f, "P2 Hit Pose"),
                    (19.00f, "P3 Street Hip-Hop"),
                    (22.00f, "P3 Finale Groove")
                });

            CaptureDanceStrip(
                "Dance_Crystal_Idol_Step",
                "Dance_Crystal_Idol_Step (32.0s AIST++ 5-Segment @ 120 BPM)",
                MiyukiDanceController.CrystalIdolStepId,
                DanceStageMode.CrystalHoloStage,
                MiyukiOutfitId.CrystalIdol,
                WorkPeriod.Night,
                new[]
                {
                    (2.40f, "P1 Waack Hero"),
                    (5.45f, "P2 360 Spin Back"),
                    (13.00f, "P3 Idol Chorus"),
                    (19.00f, "P4 Waack Break"),
                    (22.00f, "P4 High Whip"),
                    (29.00f, "P5 High Finale")
                });

            CaptureDanceStrip(
                "Dance_Mellow_Sway",
                "Dance_Mellow_Sway (24.0s AIST++ 3-Phrase @ 120 BPM)",
                MiyukiDanceController.MellowSwayId,
                DanceStageMode.CozyRoomOpenFloor,
                MiyukiOutfitId.HonorUniform,
                WorkPeriod.Night,
                new[]
                {
                    (1.50f, "P1 Street-Jazz Hero"),
                    (5.00f, "P1 Jazz Sway"),
                    (11.20f, "P2 Jazz Ribbon"),
                    (14.00f, "P2 Fluid Turn"),
                    (18.50f, "P3 Melodic Lock"),
                    (22.00f, "P3 Loop Glide")
                });

            // Bonus 6-tile Standing Procedural Gestures Visual QA Strip (verifies Wave, Peace, Nod, Think, Bow, Headpat_React)
            {
                string clipKey = "Standing_Gestures";
                string clipDir = Path.Combine(framesRoot, clipKey);
                Directory.CreateDirectory(clipDir);
                if (dance.IsDanceActive) dance.ExitDanceMode();
                backdrop?.SetDanceStage(true, DanceStageMode.CozyRoomOpenFloor);
                env.SetWorkPeriod(WorkPeriod.Morning, immediate: true);
                env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
                wardrobe?.SetSmartAutoAttireEnabled(false, evaluateNow: false);
                wardrobe?.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
                wardrobe?.SetAccessories(false, false);
                bridge.SetSeatedMode(false);
                bridge.SetSeatedDrapeWeights(0f, 0f);

                (string gesture, float timeSec, string label)[] standingShots =
                {
                    ("Wave", 1.15f, "Wave"),
                    ("Peace", 1.15f, "Peace"),
                    ("Nod", 0.62f, "Nod"),
                    ("Think", 1.30f, "Think"),
                    ("Bow", 1.25f, "Bow"),
                    ("Headpat_React", 1.10f, "Headpat React")
                };

                var frameJson = new List<string>();
                for (int i = 0; i < standingShots.Length; i++)
                {
                    bridge.RestoreRestPosesPublic();
                    bridge.EvaluateClipPoseImmediate(standingShots[i].gesture, standingShots[i].timeSec);
                    bridge.SettleSpringBonesForPreviewPublic();
                    cam.fieldOfView = 28f;
                    cam.transform.position = new Vector3(0.16f, 1.18f, 2.52f);
                    cam.transform.LookAt(new Vector3(0.0f, 1.10f, 0.0f));
                    string relPath = $"{clipKey}/frame_{i}.png";
                    CaptureCamera(cam, Path.Combine(clipDir, $"frame_{i}.png"));
                    frameJson.Add(
                        $"      {{\"file\": \"{relPath}\", \"t\": {standingShots[i].timeSec.ToString("0.00", CultureInfo.InvariantCulture)}, \"label\": \"{EscapeJson(standingShots[i].label)}\"}}");
                }
                manifestEntries.Add(
                    $"  \"{clipKey}\": {{\n" +
                    $"    \"title\": \"Standing Procedural Gestures QA (6 Clips)\",\n" +
                    $"    \"frames\": [\n{string.Join(",\n", frameJson)}\n    ]\n  }}");
                backdrop?.SetDanceStage(false, DanceStageMode.CozyRoomOpenFloor);
            }

            string manifestPath = Path.Combine(framesRoot, "manifest.json");
            string manifestJson = "{\n" + string.Join(",\n", manifestEntries) + "\n}\n";
            File.WriteAllText(manifestPath, manifestJson, Encoding.UTF8);

            if (dance.IsDanceActive) dance.ExitDanceMode();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log($"[Phase34RenderCapture] Captured 7x6 motion filmstrip frames & manifest to {framesRoot}");
        }

        [MenuItem("Miyuki Desktop/Capture 30fps Motion Preview Sequences")]
        public static void CaptureMotionPreviewSequences()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Camera cam = Camera.main;
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var camDir = UnityEngine.Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            var wardrobe = UnityEngine.Object.FindAnyObjectByType<MiyukiWardrobeController>();

            if (cam == null || bridge == null || env == null || camDir == null || activity == null || dance == null)
            {
                throw new InvalidOperationException("DesktopCompanion.unity is missing required components for CaptureMotionPreviewSequences.");
            }

            bridge.ResolveReferences();
            if (backdrop != null) backdrop.SetArHidden(false);
            bridge.SetBackdropPreset("Cozy Study Desk");

            SkinnedMeshRenderer[] avatarSmrs = bridge.AvatarRoot != null
                ? bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                : Array.Empty<SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer smr in avatarSmrs)
            {
                if (smr != null) smr.forceMatrixRecalculationPerRender = true;
            }

            activity.PreviewActivityAtTime(MiyukiActivityState.SeatedIdle, 0.5f);
            Shader.WarmupAllShaders();
            CaptureWarmup(cam);

            const int previewW = 960;
            const int previewH = 540;
            const float previewFps = 30f;
            const float maxDurationSec = 6.0f;

            string previewRoot = Path.Combine(Path.GetTempPath(), "motion_preview_frames");
            Directory.CreateDirectory(previewRoot);

            var rt = new RenderTexture(previewW, previewH, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
            rt.Create();
            var tex = new Texture2D(previewW, previewH, TextureFormat.RGBA32, false);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            void RenderFrameToPng(string outPath)
            {
                cam.targetTexture = rt;
                RenderTexture.active = rt;
                cam.Render();
                tex.ReadPixels(new Rect(0, 0, previewW, previewH), 0, 0);
                tex.Apply();
                File.WriteAllBytes(outPath, tex.EncodeToPNG());
            }

            string PrepareClipDir(string clipKey)
            {
                string clipDir = Path.Combine(previewRoot, clipKey);
                if (Directory.Exists(clipDir))
                {
                    Directory.Delete(clipDir, true);
                }
                Directory.CreateDirectory(clipDir);
                return clipDir;
            }

            void CaptureActivityPreview(
                string clipKey,
                float durationSec,
                MiyukiActivityState state,
                CameraViewAngle viewAngle,
                string subPreset)
            {
                string clipDir = PrepareClipDir(clipKey);
                if (dance.IsDanceActive) dance.ExitDanceMode();
                env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
                env.SimulateWeatherForPreview(1.0f);
                wardrobe?.SetSmartAutoAttireEnabled(false, evaluateNow: false);
                wardrobe?.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
                wardrobe?.SetAccessories(false, false);

                float dur = Mathf.Min(maxDurationSec, durationSec);
                int count = Mathf.Max(1, Mathf.RoundToInt(dur * previewFps));
                for (int i = 0; i < count; i++)
                {
                    float t = i / previewFps;
                    activity.PreviewActivityAtTime(state, t);
                    camDir.SetView(viewAngle, subPreset, immediate: true);
                    RenderFrameToPng(Path.Combine(clipDir, $"frame_{i:D4}.png"));
                }
            }

            void CaptureDancePreview(
                string clipKey,
                float durationSec,
                string routineId,
                DanceStageMode stageMode,
                MiyukiOutfitId outfit,
                WorkPeriod period)
            {
                string clipDir = PrepareClipDir(clipKey);
                env.SetWorkPeriod(period, immediate: true);
                env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
                wardrobe?.SetSmartAutoAttireEnabled(false, evaluateNow: false);
                wardrobe?.SetOutfit(outfit, playShimmerFx: false);
                wardrobe?.SetAccessories(false, false);

                float[] bands = { 0.88f, 0.80f, 0.74f, 0.66f, 0.72f, 0.84f, 0.88f, 0.80f };
                float dur = Mathf.Min(maxDurationSec, durationSec);
                int count = Mathf.Max(1, Mathf.RoundToInt(dur * previewFps));
                for (int i = 0; i < count; i++)
                {
                    float t = i / previewFps;
                    dance.PreviewDanceAtTime(routineId, t, stageMode, dynamicMvCam: false);
                    backdrop?.SetDanceAudioVisuals(0.85f, bands);
                    cam.fieldOfView = 30f;
                    cam.transform.position = new Vector3(0.0f, 0.98f, 3.82f);
                    cam.transform.LookAt(new Vector3(0.0f, 0.88f, 0.0f));
                    RenderFrameToPng(Path.Combine(clipDir, $"frame_{i:D4}.png"));
                }
            }

            try
            {
                CaptureActivityPreview("Stretch_Yawn", 4.2f, MiyukiActivityState.BreakStretch, CameraViewAngle.FrontSeated, "upper");
                CaptureActivityPreview("StandUp_Wave", 5.0f, MiyukiActivityState.GreetingWave, CameraViewAngle.Standing, "full");
                CaptureActivityPreview("Sip_Tea", 4.5f, MiyukiActivityState.SippingTea, CameraViewAngle.FrontSeated, "upper");
                CaptureActivityPreview("Typing_CAD", 4.0f, MiyukiActivityState.WorkingFocus, CameraViewAngle.ThreeQuarterWork, "upper");

                CaptureDancePreview("Dance_Cozy_Pop_Groove", 24.0f, MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, MiyukiOutfitId.HonorUniform, WorkPeriod.Sunset);
                CaptureDancePreview("Dance_Crystal_Idol_Step", 32.0f, MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CrystalHoloStage, MiyukiOutfitId.CrystalIdol, WorkPeriod.Night);
                CaptureDancePreview("Dance_Mellow_Sway", 24.0f, MiyukiDanceController.MellowSwayId, DanceStageMode.CozyRoomOpenFloor, MiyukiOutfitId.HonorUniform, WorkPeriod.Night);

                // 8th subject: Standing_Gestures (6 gestures x 1.0s = 6.0s = 180 frames)
                {
                    string clipDir = PrepareClipDir("Standing_Gestures");
                    if (dance.IsDanceActive) dance.ExitDanceMode();
                    backdrop?.SetDanceStage(true, DanceStageMode.CozyRoomOpenFloor);
                    env.SetWorkPeriod(WorkPeriod.Morning, immediate: true);
                    env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
                    wardrobe?.SetSmartAutoAttireEnabled(false, evaluateNow: false);
                    wardrobe?.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
                    wardrobe?.SetAccessories(false, false);
                    bridge.SetSeatedMode(false);
                    bridge.SetSeatedDrapeWeights(0f, 0f);

                    (string gesture, float peakT)[] standingGestures =
                    {
                        ("Wave", 1.15f),
                        ("Peace", 1.15f),
                        ("Nod", 0.62f),
                        ("Think", 1.30f),
                        ("Bow", 1.25f),
                        ("Headpat_React", 1.10f),
                    };

                    int frameIdx = 0;
                    const int framesPerGesture = 30; // 1.0s each -> 6.0s total
                    foreach (var (gesture, peakT) in standingGestures)
                    {
                        float startT = Mathf.Max(0f, peakT - 0.5f);
                        for (int j = 0; j < framesPerGesture; j++)
                        {
                            float gt = startT + (j / previewFps);
                            bridge.RestoreRestPosesPublic();
                            bridge.EvaluateClipPoseImmediate(gesture, gt);
                            bridge.SettleSpringBonesForPreviewPublic();
                            cam.fieldOfView = 28f;
                            cam.transform.position = new Vector3(0.16f, 1.18f, 2.52f);
                            cam.transform.LookAt(new Vector3(0.0f, 1.10f, 0.0f));
                            RenderFrameToPng(Path.Combine(clipDir, $"frame_{frameIdx:D4}.png"));
                            frameIdx++;
                        }
                    }
                    backdrop?.SetDanceStage(false, DanceStageMode.CozyRoomOpenFloor);
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
            }

            if (dance.IsDanceActive) dance.ExitDanceMode();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log($"[Phase34RenderCapture] Captured 8 motion preview sequences (960x540 @ 30fps) to {previewRoot}");
        }

        [MenuItem("Tools/Miyuki/Capture Mocap VRMA Smoke Filmstrip")]
        public static void CaptureMocapVrmaFilmstrip()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var wardrobe = UnityEngine.Object.FindAnyObjectByType<MiyukiWardrobeController>();
            var cam = Camera.main;
            if (bridge == null || dance == null || cam == null)
            {
                throw new InvalidOperationException("DesktopCompanion scene is missing bridge, dance controller, or Camera.main.");
            }

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string smokeDir = Path.Combine(repoRoot, "renders", "mocap_smoke");
            string vrmaPath = Path.Combine(smokeDir, "smoke_dance_mocap.vrma");
            if (!File.Exists(vrmaPath))
            {
                throw new FileNotFoundException($"Missing smoke VRMA at {vrmaPath}. Run tools/mocap/run_video_to_vrma.ps1 first.");
            }

            bridge.ResolveReferences();
            SkinnedMeshRenderer[] avatarSmrs = bridge.AvatarRoot != null
                ? bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                : Array.Empty<SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer smr in avatarSmrs)
            {
                if (smr != null) smr.forceMatrixRecalculationPerRender = true;
            }

            Shader.WarmupAllShaders();
            CaptureWarmup(cam);

            bool loaded = dance.LoadExternalDanceFileAsync(vrmaPath, enterDanceIfInactive: false).GetAwaiter().GetResult();
            if (!loaded)
            {
                throw new InvalidOperationException($"Failed loading Blender-exported VRMA: {vrmaPath}");
            }

            env?.SetWorkPeriod(WorkPeriod.Sunset, immediate: true);
            env?.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
            wardrobe?.SetSmartAutoAttireEnabled(false, evaluateNow: false);
            wardrobe?.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe?.SetAccessories(false, false);

            string framesDir = Path.Combine(smokeDir, "unity_frames");
            Directory.CreateDirectory(framesDir);

            (float timeSec, string label)[] shots =
            {
                (0.00f, "Mocap Start"),
                (0.60f, "Left Wave"),
                (1.20f, "Arm Sweep"),
                (1.80f, "Hero Salute"),
                (2.40f, "Left Salute"),
                (2.86f, "Loop Settle")
            };

            Transform lHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightHand);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);

            float[] bands = { 0.85f, 0.78f, 0.72f, 0.64f, 0.70f, 0.82f, 0.86f, 0.78f };
            var frameJson = new List<string>();
            for (int i = 0; i < shots.Length; i++)
            {
                dance.PreviewDanceAtTime(null, shots[i].timeSec, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
                backdrop?.SetDanceAudioVisuals(0.80f, bands);

                cam.fieldOfView = 30f;
                cam.transform.position = new Vector3(0.0f, 0.98f, 3.82f);
                cam.transform.LookAt(new Vector3(0.0f, 0.88f, 0.0f));

                string frameFile = Path.Combine(framesDir, $"frame_{i}.png");
                CaptureCamera(cam, frameFile);
                if (i == 3)
                {
                    File.Copy(frameFile, Path.Combine(smokeDir, "unity_vrma_showcase.png"), overwrite: true);
                }

                Debug.Log(
                    $"[MocapVrmaQA] #{i} t={shots[i].timeSec:F2}s hips={(hips != null ? hips.position.ToString("F3") : "n/a")} " +
                    $"lHand={(lHand != null ? lHand.position.ToString("F3") : "n/a")} rHand={(rHand != null ? rHand.position.ToString("F3") : "n/a")} " +
                    $"lFootY={(lFoot != null ? lFoot.position.y.ToString("F4") : "n/a")} rFootY={(rFoot != null ? rFoot.position.y.ToString("F4") : "n/a")}");

                frameJson.Add(
                    $"      {{\"file\": \"frame_{i}.png\", \"t\": {shots[i].timeSec.ToString("0.00", CultureInfo.InvariantCulture)}, \"label\": \"{EscapeJson(shots[i].label)}\"}}");
            }

            string manifestJson =
                "{\n" +
                "  \"Unity_Mocap_VRMA\": {\n" +
                "    \"title\": \"Local GPU Video-to-VRMA Playback (Unity URP)\",\n" +
                "    \"frames\": [\n" + string.Join(",\n", frameJson) + "\n    ]\n" +
                "  }\n" +
                "}\n";
            File.WriteAllText(Path.Combine(framesDir, "manifest.json"), manifestJson, Encoding.UTF8);

            dance.ExitDanceMode();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log($"[Phase34RenderCapture] Captured Unity VRMA smoke filmstrip & showcase to {smokeDir}");
        }

        private static string EscapeJson(string raw)
        {
            return (raw ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static void LogPoseDiag(string tag, MiyukiUnityBridge bridge, MiyukiActivityController activity)
        {
            var anim = bridge?.AvatarRoot != null ? bridge.AvatarRoot.GetComponentInChildren<Animator>(true) : null;
            Transform rArm = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightUpperArm) : null;
            Transform rHand = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
            Transform head = anim != null ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            SkinnedMeshRenderer smr = bridge?.AvatarRoot != null ? bridge.AvatarRoot.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            Debug.Log($"[PoseDiag:{tag}] act={activity.CurrentActivity} rArmRot={(rArm != null ? rArm.localRotation.eulerAngles.ToString() : "null")} rHandPos={(rHand != null ? rHand.position.ToString("F3") : "null")} headPos={(head != null ? head.position.ToString("F3") : "null")} cupPos={(activity.TeacupTransform != null ? activity.TeacupTransform.position.ToString("F3") : "null")} smrUpdateOff={(smr != null ? smr.updateWhenOffscreen.ToString() : "null")}");
        }

        private static void CaptureWarmup(Camera cam)
        {
            var rt = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                RenderTexture.active = rt;
                cam.Render();
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        private static void CaptureCamera(Camera cam, string outPath)
        {
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            rt.Create();

            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                RenderTexture.active = rt;
                cam.Render();

                var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                tex.Apply();

                File.WriteAllBytes(outPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }
    }
}
#endif
