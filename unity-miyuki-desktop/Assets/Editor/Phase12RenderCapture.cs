#if UNITY_EDITOR
using System;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Editor
{
    public static class Phase12RenderCapture
    {
        private const string ScenePath = "Assets/Scenes/DesktopCompanion.unity";

        [MenuItem("Miyuki Desktop/Capture Phase 1-2 Showcase Renders")]
        public static void CaptureAll()
        {
            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
                var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
                Camera cam = Camera.main ?? UnityEngine.Object.FindAnyObjectByType<Camera>();
                if (bridge == null || backdrop == null || cam == null)
                {
                    throw new InvalidOperationException("Missing MiyukiUnityBridge, MiyukiBackdropController, or Main Camera in DesktopCompanion.unity");
                }

                string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders"));
                Directory.CreateDirectory(rendersDir);

                bool prevAsync = ShaderUtil.allowAsyncCompilation;
                ShaderUtil.allowAsyncCompilation = false;
                var smrs = bridge.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                foreach (var smr in smrs)
                {
                    if (smr != null) smr.forceMatrixRecalculationPerRender = true;
                }
                try
                {
                    MiyukiUnityBridge.ApplyAnimeMToonPolish(bridge.gameObject);

                    // Warm up shaders in Cozy Study Desk seated mode
                    bridge.SetDesktopOverlayMode(false);
                    bridge.SetBackdropPreset("Cozy Study Desk");
                    bridge.SetEnvironmentPreset("Studio Dark");
                    bridge.SetCameraPreset("upper");
                    bridge.ApplyEditorPreviewPosture();
                    WarmupCameraRender(cam, 1280, 720);

                    // 1. Phase 1 close-up face/hair/eyes at 0.55m (seated, subtle micro-expressions)
                    bridge.SetMicroExpression("cheekBlush", 0.65f);
                    bridge.SetMicroExpression("softCatSmile", 0.35f);
                    bridge.ApplyEditorPreviewPosture();
                    Transform headBone = FindHeadBone(bridge.transform);
                    Vector3 faceTarget = headBone != null
                        ? headBone.position + new Vector3(0f, 0.045f, 0.02f)
                        : new Vector3(0f, 1.02f, -0.05f);
                    cam.fieldOfView = 28f;
                    cam.transform.position = faceTarget + new Vector3(0.04f, 0.01f, 0.55f);
                    cam.transform.rotation = Quaternion.LookRotation((faceTarget - cam.transform.position).normalized, Vector3.up);
                    RenderCameraToPng(cam, 1280, 720, Path.Combine(rendersDir, "phase1_face_closeup_055m.png"));

                    // Clear micro-expressions for neutral stage shots
                    bridge.ClearMicroExpressions();

                    // 2. Phase 1 seated chair drape check (unobstructed 3/4 side-low view of hips/skirt/chair/desk/boots)
                    bridge.SetBackdropPreset("Cozy Study Desk");
                    bridge.ApplyEditorPreviewPosture();
                    Vector3 drapeTarget = new Vector3(0f, 0.44f, 0.06f);
                    cam.fieldOfView = 28f;
                    cam.transform.position = new Vector3(-1.42f, 0.56f, -0.32f);
                    cam.transform.rotation = Quaternion.LookRotation((drapeTarget - cam.transform.position).normalized, Vector3.up);
                    RenderCameraToPng(cam, 1280, 720, Path.Combine(rendersDir, "phase1_seated_chair_drape.png"));

                    // 3. Cozy Study Desk - upper
                    bridge.SetBackdropPreset("Cozy Study Desk");
                    bridge.SetEnvironmentPreset("Studio Dark");
                    bridge.SetCameraPreset("upper");
                    bridge.ApplyEditorPreviewPosture();
                    RenderCameraToPng(cam, 1280, 720, Path.Combine(rendersDir, "phase2_cozy_desk_upper.png"));

                    // 4. Cozy Study Desk - full
                    bridge.SetCameraPreset("full");
                    bridge.ApplyEditorPreviewPosture();
                    RenderCameraToPng(cam, 1280, 720, Path.Combine(rendersDir, "phase2_cozy_desk_full.png"));

                    // 5. Anime Room - full standing verification
                    bridge.SetBackdropPreset("Anime Room");
                    bridge.SetCameraPreset("full");
                    bridge.ApplyEditorPreviewPosture();
                    RenderCameraToPng(cam, 1280, 720, Path.Combine(rendersDir, "phase2_anime_room.png"));

                    // 6. Studio Stage - full standing verification
                    bridge.SetBackdropPreset("Studio Stage");
                    bridge.SetCameraPreset("full");
                    bridge.ApplyEditorPreviewPosture();
                    RenderCameraToPng(cam, 1280, 720, Path.Combine(rendersDir, "phase2_studio_stage.png"));

                    // 7. Overlay mode (standing, transparent alpha)
                    bridge.SetDesktopOverlayMode(true);
                    bridge.SetCameraPreset("full");
                    bridge.ApplyEditorPreviewPosture();
                    RenderCameraToPng(cam, 1280, 720, Path.Combine(rendersDir, "phase2_overlay_mode.png"));
                }
                finally
                {
                    ShaderUtil.allowAsyncCompilation = prevAsync;
                }

                // Restore clean untouched scene state
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Debug.Log("[Phase12RenderCapture] Captured all 7 Phase 1-2 showcase PNGs into renders/.");

                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(0);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Phase12RenderCapture] Failed: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
            }
        }

        private static Transform FindHeadBone(Transform root)
        {
            if (root == null) return null;
            var anim = root.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.isHuman)
            {
                var h = anim.GetBoneTransform(HumanBodyBones.Head);
                if (h != null) return h;
            }
            return FindChildRecursive(root, "J_Bip_C_Head");
        }

        private static Transform FindChildRecursive(Transform p, string target)
        {
            if (p == null) return null;
            if (string.Equals(p.name, target, StringComparison.OrdinalIgnoreCase)) return p;
            for (int i = 0; i < p.childCount; i++)
            {
                var found = FindChildRecursive(p.GetChild(i), target);
                if (found != null) return found;
            }
            return null;
        }

        private static void WarmupCameraRender(Camera cam, int width, int height)
        {
            RenderTexture prevTarget = cam.targetTexture;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            rt.Create();
            try
            {
                cam.targetTexture = rt;
                cam.Render();
            }
            finally
            {
                cam.targetTexture = prevTarget;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        private static void RenderCameraToPng(Camera cam, int width, int height, string outPath)
        {
            RenderTexture prevActive = RenderTexture.active;
            RenderTexture prevTarget = cam.targetTexture;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            rt.Create();

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(outPath, tex.EncodeToPNG());
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }
    }
}
#endif
