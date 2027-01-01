#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Miyuki.Core;
using JoyfulPascal.Miyuki.Core.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace JoyfulPascal.Desktop.Editor
{
    public static class Phase34RenderCapture
    {
        private const string ScenePath = "Assets/Scenes/DesktopCompanion.unity";

        [MenuItem("Miyuki Desktop/Capture 6-Frame Motion Filmstrips")]
        public static void CaptureMotionFilmstrips()
        {
            MiyukiRenderCaptureCore.CaptureMotionFilmstrips(
                ScenePath,
                "DesktopCompanion.unity",
                "7x6 motion filmstrip");
        }

        [MenuItem("Miyuki Desktop/Capture 30fps Motion Preview Sequences")]
        public static void CaptureMotionPreviewSequences()
        {
            MiyukiRenderCaptureCore.CaptureMotionPreviewSequences(
                ScenePath,
                "DesktopCompanion.unity",
                "8 motion preview sequences");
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
            MiyukiRenderCaptureCore.CaptureWarmup(cam);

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
                MiyukiRenderCaptureCore.CaptureCamera(cam, frameFile);
                if (i == 3)
                {
                    File.Copy(frameFile, Path.Combine(smokeDir, "unity_vrma_showcase.png"), overwrite: true);
                }

                Debug.Log(
                    $"[MocapVrmaQA] #{i} t={shots[i].timeSec:F2}s hips={(hips != null ? hips.position.ToString("F3") : "n/a")} " +
                    $"lHand={(lHand != null ? lHand.position.ToString("F3") : "n/a")} rHand={(rHand != null ? rHand.position.ToString("F3") : "n/a")} " +
                    $"lFootY={(lFoot != null ? lFoot.position.y.ToString("F4") : "n/a")} rFootY={(rFoot != null ? rFoot.position.y.ToString("F4") : "n/a")}");

                frameJson.Add(
                    $"      {{\"file\": \"frame_{i}.png\", \"t\": {shots[i].timeSec.ToString("0.00", CultureInfo.InvariantCulture)}, \"label\": \"{MiyukiRenderCaptureCore.EscapeJson(shots[i].label)}\"}}");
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
    }
}
#endif
