#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JoyfulPascal.Companion;
using UniVRM10;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using JoyfulPascal.Miyuki.Core;
using JoyfulPascal.Miyuki.Core.Editor;

namespace JoyfulPascal.Companion.Editor
{
    /// <summary>
    /// Populates SampleScene.unity using official UniVRM 1.0 (com.vrmc.vrm & com.vrmc.gltf)
    /// for Shiba Miyuki (104-bone skinning, Humanoid Avatar, URP MToon10 shader, SpringBone physics),
    /// extracts and wires all 7 skeletal gesture clips with 44-bone cascading finger curl,
    /// builds BOTH switchable studio backgrounds (Option A: 2.5D Illustrated Anime Room,
    /// Option B: Sleek Minimalist WebGL-style Studio Stage), and configures calibrated URP lighting.
    /// </summary>
    public static class MiyukiScenePopulator
    {
        private const string VrmPath = "Assets/Models/shiba_miyuki.vrm";
        private const string RoomGlbPath = "Assets/Models/miyuki_studio_room.glb";
        private const string CozyDeskGlbPath = "Assets/Models/miyuki_cozy_study_desk.glb";
        private const string MellowAnimationsGlbPath = "Assets/Models/miyuki_mellow_animations.glb";
        private const string DanceAnimationsGlbPath = "Assets/Models/miyuki_dance_animations.glb";
        private const string AnimationsGlbPath = "Assets/Models/miyuki_animations.glb";
        private const string ControllerPath = "Assets/Models/MiyukiAnimatorController.controller";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string AnimeRoomTexPath = "Assets/Art/AnimeStudyRoom_Backdrop.png";

        private const string GeneratedRoot = "Assets/Models/Generated";
        private const string AnimationsDir = GeneratedRoot + "/Animations";
        private const string CozyDeskMaterialsDir = GeneratedRoot + "/CozyDeskMaterials";
        private const string BackdropMaterialsDir = GeneratedRoot + "/BackdropMaterials";
        private const string SoftBokehTexPath = GeneratedRoot + "/SoftBokeh.png";
        private const string ProfileAssetPath = GeneratedRoot + "/MiyukiStudioProfile.asset";
        private const string FaceSdfMapPath = "Assets/Resources/Textures/MiyukiFaceSdfMap.png";
        private const string PcRendererPath = "Assets/Settings/PC_Renderer.asset";
        private const string MobileRendererPath = "Assets/Settings/Mobile_Renderer.asset";

        [InitializeOnLoadMethod]
        private static void RegisterAutoPopulate()
        {
            EditorApplication.delayCall += () =>
            {
                if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode) return;
                GameObject existing = GameObject.Find("ShibaMiyuki_V9_1");
                GameObject backdrop = GameObject.Find("MiyukiStudioBackdrop");
                bool needsUniVrmRebuild = existing == null ||
                    existing.GetComponent<Vrm10Instance>() == null ||
                    backdrop == null ||
                    backdrop.GetComponent<MiyukiBackdropController>() == null ||
                    backdrop.transform.Find("CozyStudyDeskRoot") == null ||
                    !File.Exists(AnimationsDir + "/Idle.anim");
                if (needsUniVrmRebuild)
                {
                    Debug.Log("[MiyukiScenePopulator] Rebuilding SampleScene with Character 2.0 + Cozy Study Desk + 2.5D Anime Room + Studio Stage presets...");
                    PopulateSampleScene();
                }
            };
        }

        [MenuItem("Miyuki Studio/Background Preset/Option 0 - Cozy Study Desk (Default)")]
        public static void SelectCozyStudyDeskPresetMenu()
        {
            SwitchBackdropPresetInEditor(StudioBackdropPreset.CozyStudyDesk);
        }

        [MenuItem("Miyuki Studio/Background Preset/Option A - 2.5D Anime Room")]
        public static void SelectAnimeRoomPresetMenu()
        {
            SwitchBackdropPresetInEditor(StudioBackdropPreset.AnimeRoom);
        }

        [MenuItem("Miyuki Studio/Background Preset/Option B - Minimalist Studio Stage (WebGL)")]
        public static void SelectStudioStagePresetMenu()
        {
            SwitchBackdropPresetInEditor(StudioBackdropPreset.StudioStage);
        }

        [MenuItem("Miyuki Studio/Background Preset/Toggle Preset")]
        public static void ToggleBackdropPresetMenu()
        {
            var ctrl = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            if (ctrl == null)
            {
                PopulateSampleScene();
                ctrl = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            }
            if (ctrl != null)
            {
                StudioBackdropPreset next;
                switch (ctrl.ActivePreset)
                {
                    case StudioBackdropPreset.CozyStudyDesk:
                        next = StudioBackdropPreset.AnimeRoom;
                        break;
                    case StudioBackdropPreset.AnimeRoom:
                        next = StudioBackdropPreset.StudioStage;
                        break;
                    default:
                        next = StudioBackdropPreset.CozyStudyDesk;
                        break;
                }
                SwitchBackdropPresetInEditor(next);
            }
        }

        private static void SwitchBackdropPresetInEditor(StudioBackdropPreset preset)
        {
            var ctrl = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            if (ctrl == null)
            {
                PopulateSampleScene();
                ctrl = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            }
            if (ctrl == null) return;

            Undo.RecordObject(ctrl, "Switch Studio Backdrop Preset");
            ctrl.SetPreset(preset);
            EditorUtility.SetDirty(ctrl);

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            if (bridge != null)
            {
                bridge.SetBackdropPreset(ctrl.ActivePresetId);
                EditorUtility.SetDirty(bridge);
            }

            if (!Application.isPlaying)
            {
                EditorSceneManager.MarkSceneDirty(ctrl.gameObject.scene);
                SceneView.RepaintAll();
            }
        }

        [MenuItem("Miyuki Studio/Populate SampleScene (Character + Room + URP)")]
        public static void PopulateSampleScene()
        {
            try
            {
                Debug.Log("[MiyukiScenePopulator] Starting UniVRM SampleScene population...");
                EnsureAssetDirectories();

                if (!File.Exists(VrmPath))
                {
                    throw new FileNotFoundException($"Missing VRM asset at {VrmPath}");
                }
                if (!File.Exists(AnimationsGlbPath))
                {
                    throw new FileNotFoundException($"Missing Animations GLB at {AnimationsGlbPath}");
                }
                if (!File.Exists(CozyDeskGlbPath))
                {
                    throw new FileNotFoundException($"Missing Cozy Study Desk GLB at {CozyDeskGlbPath}");
                }
                if (!File.Exists(MellowAnimationsGlbPath))
                {
                    throw new FileNotFoundException($"Missing Mellow Animations GLB at {MellowAnimationsGlbPath}");
                }
                if (!File.Exists(DanceAnimationsGlbPath))
                {
                    throw new FileNotFoundException($"Missing Dance Animations GLB at {DanceAnimationsGlbPath}");
                }

                // 1. Ensure UniVRM & Backdrop Texture importers use URP and crisp sRGB settings
                MiyukiScenePopulatorShared.ConfigureImporters();
                EnsureMiyukiRendererFeatures();
                EnsureCharacterShadersPreserved();

                GameObject vrmPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(VrmPath);
                if (vrmPrefab == null)
                {
                    throw new InvalidOperationException($"UniVRM did not produce a GameObject prefab for {VrmPath}. Check Editor.log for importer errors.");
                }

                // 2. Open SampleScene cleanly
                Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                CleanupExistingGeneratedRoots();

                // 3. Instantiate VRM Character (Full 104-bone skinning, Humanoid Avatar, MToon10, SpringBone)
                GameObject characterRoot = (GameObject)PrefabUtility.InstantiatePrefab(vrmPrefab);
                characterRoot.name = "ShibaMiyuki_V9_1";
                characterRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                characterRoot.transform.localScale = Vector3.one;

                ConfigureCharacterComponents(characterRoot);

                // 4. Extract 7 gesture clips -> .anim files, AnimatorController & Bridge tracks (44 bones + curled fingers)
                List<MiyukiUnityBridgeBase.GestureClipData> gestureClips = MiyukiScenePopulatorShared.ExtractAndWireAnimations(characterRoot, "MiyukiScenePopulator", MiyukiAnimatorSetup.BatchSetupAnimator);

                // 5. Build 3-Point URP Lighting Rig, framed Main Camera & EventSystem
                Camera mainCam = SetupMainCamera();
                SetupEventSystem();
                GameObject rigRoot = MiyukiScenePopulatorShared.BuildStudioLightingRig<MiyukiUrpSetup>();

                // 6. Build BOTH Switchable Studio Backgrounds (Option A: 2.5D Anime Room + Option B: Minimalist Studio Stage)
                GameObject backdropRoot = BuildSwitchableBackdrops(mainCam, out GameObject shadowCatcherPlane);

                // 7. Wire MiyukiUnityBridge & Play Mode Preset Switcher
                MiyukiScenePopulatorShared.WireUnityBridge(characterRoot, characterRoot, backdropRoot, shadowCatcherPlane, rigRoot, mainCam, gestureClips);
                WirePresetSwitcher(rigRoot, characterRoot, backdropRoot);
                MiyukiUnityBridge.ApplyAnimeMToonPolish(characterRoot);
                LogVerificationSummary(characterRoot, backdropRoot);

                EditorSceneManager.MarkSceneDirty(scene);
                bool saved = EditorSceneManager.SaveScene(scene, ScenePath);
                AssetDatabase.SaveAssets();

                Debug.Log($"[MiyukiScenePopulator] Completed UniVRM population! Scene saved={saved}, GestureClips={gestureClips.Count}");

                if (!Application.isBatchMode && SceneView.lastActiveSceneView != null)
                {
                    SceneView.lastActiveSceneView.LookAt(
                        new Vector3(0f, 1.16f, 0f),
                        Quaternion.Euler(3f, 180f, 0f),
                        1.58f);
                    SceneView.lastActiveSceneView.Repaint();
                }

                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(saved ? 0 : 1);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MiyukiScenePopulator] Failed: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
            }
        }

        [MenuItem("Miyuki Studio/Capture Preset Previews (renders/unity_studio_preset_*.png)")]
        public static void CapturePresetPreviews()
        {
            try
            {
                Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
                var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
                var urpSetup = UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>();
                var character = GameObject.Find("ShibaMiyuki_V9_1");
                Camera cam = Camera.main;

                if (bridge == null || backdrop == null || urpSetup == null || cam == null)
                {
                    throw new InvalidOperationException("SampleScene is missing required Miyuki studio components.");
                }

                urpSetup.ApplyStudioSetup();
                if (character != null)
                {
                    MiyukiUnityBridge.ApplyAnimeMToonPolish(character);
                }

                // Ensure skinned meshes recalculate bone matrices cleanly in headless EditMode renders
                foreach (var smr in character.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    smr.forceMatrixRecalculationPerRender = true;
                }

                string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders"));
                Directory.CreateDirectory(rendersDir);

                var shots = new (string preset, string camPreset, string fileName)[]
                {
                    ("Cozy Study Desk", "face", "unity_studio_cozy_desk_face.png"),
                    ("Cozy Study Desk", "upper", "unity_studio_cozy_desk_upper.png"),
                    ("Cozy Study Desk", "full", "unity_studio_cozy_desk_full.png"),
                    ("Anime Room", "upper", "unity_studio_preset_a_upper.png"),
                    ("Anime Room", "full", "unity_studio_preset_a_full.png"),
                    ("Studio Stage", "upper", "unity_studio_preset_b_upper.png"),
                    ("Studio Stage", "full", "unity_studio_preset_b_full.png")
                };

                bool prevAsync = ShaderUtil.allowAsyncCompilation;
                ShaderUtil.allowAsyncCompilation = false;
                try
                {
                    // Warm-up render so all MToon10 and backdrop shader variants are compiled before capture
                    backdrop.SetPreset("Cozy Study Desk");
                    bridge.SetBackdropPreset("Cozy Study Desk");
                    bridge.SetEnvironmentPreset("Studio Dark");
                    bridge.SetCameraPreset("upper");
                    WarmupCameraRender(cam, 1280, 720);

                    foreach (var shot in shots)
                    {
                        backdrop.SetPreset(shot.preset);
                        bridge.SetBackdropPreset(shot.preset);
                        bridge.SetEnvironmentPreset("Studio Dark");
                        bridge.SetCameraPreset(shot.camPreset);
                        bridge.ApplyEditorPreviewPosture();
                        var activityCtrl = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
                        if (activityCtrl != null && string.Equals(shot.preset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
                        {
                            activityCtrl.PreviewActivityAtTime(MiyukiActivityState.SeatedIdle, 0.5f);
                        }
                        var steamPs = GameObject.Find("TeacupSteamParticles")?.GetComponent<ParticleSystem>();
                        if (steamPs != null)
                        {
                            steamPs.Clear(true);
                            steamPs.Simulate(1.4f, true, true);
                            steamPs.Pause(true);
                        }

                        string outPath = Path.Combine(rendersDir, shot.fileName);
                        RenderCameraToPng(cam, 1280, 720, outPath);
                        Debug.Log($"[MiyukiScenePopulator] Captured preset preview: {outPath}");
                    }
                }
                finally
                {
                    ShaderUtil.allowAsyncCompilation = prevAsync;
                }

                // Reopen unmodified SampleScene so editor state remains clean
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(0);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MiyukiScenePopulator] CapturePresetPreviews failed: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
            }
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
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4
            };
            rt.Create();

            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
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

        private static void EnsureAssetDirectories()
        {
            string[] staleDirs =
            {
                GeneratedRoot + "/Meshes",
                GeneratedRoot + "/Textures",
                GeneratedRoot + "/Materials"
            };
            foreach (string stale in staleDirs)
            {
                if (Directory.Exists(stale))
                {
                    AssetDatabase.DeleteAsset(stale);
                }
            }

            string[] folders = { GeneratedRoot, AnimationsDir, CozyDeskMaterialsDir, BackdropMaterialsDir };
            foreach (string folder in folders)
            {
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }
            }
            MiyukiScenePopulatorShared.EnsureSoftBokehTexture();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        [MenuItem("Miyuki Studio/Ensure URP Renderer Features")]
        public static void EnsureMiyukiRendererFeatures() => MiyukiScenePopulatorShared.EnsureMiyukiRendererFeatures(ensureRpAssetTextures: true);

        public static void EnsureCharacterShadersPreserved()
        {
            UnityEngine.Object gsAsset = UnityEngine.Rendering.GraphicsSettings.GetGraphicsSettings();
            if (gsAsset == null) return;

            string[] shaderNames =
            {
                "VRM10/Universal Render Pipeline/MToon10",
                "JoyfulPascal/MToon10Bangs",
                "JoyfulPascal/MToon10BrowThroughBangs",
                "JoyfulPascal/AAAAnimeFace",
                "JoyfulPascal/AAAAnimeHair",
                "JoyfulPascal/AAAAnimeEye",
                "JoyfulPascal/AAAAnimeEyeHighlight",
                "JoyfulPascal/AAAAnimeMouth",
                "JoyfulPascal/AAAAnimeSheer",
                "JoyfulPascal/AAAAnimeToon",
                "JoyfulPascal/MiyukiGlassLens",
                "JoyfulPascal/AnimeCelToon",
                "JoyfulPascal/FrostedGlassUI",
                "JoyfulPascal/MiyukiKawaseBlur",
                "JoyfulPascal/OverlaySsaaDownsample",
                "JoyfulPascal/CrystalHoloStageFloor",
                "JoyfulPascal/AnimeStudioBackdrop",
                "JoyfulPascal/ContactShadow",
                "JoyfulPascal/SemiRealisticSkinSSS",
                "JoyfulPascal/SemiRealisticHairAniso",
                "JoyfulPascal/SemiRealisticEyeCornea",
                AuthoredStageSceneBuilder.PanoramicSkyboxShaderName,
                AuthoredStageSceneBuilder.ArchitecturalStageShaderName,
                "Universal Render Pipeline/Lit"
            };

            var gsSo = new SerializedObject(gsAsset);
            SerializedProperty alwaysProp = gsSo.FindProperty("m_AlwaysIncludedShaders");
            if (alwaysProp != null && alwaysProp.isArray)
            {
                foreach (string sName in shaderNames)
                {
                    Shader req = Shader.Find(sName);
                    if (req == null) continue;
                    bool alreadyPresent = false;
                    for (int i = 0; i < alwaysProp.arraySize; i++)
                    {
                        if (alwaysProp.GetArrayElementAtIndex(i).objectReferenceValue == req)
                        {
                            alreadyPresent = true;
                            break;
                        }
                    }
                    if (!alreadyPresent)
                    {
                        int idx = alwaysProp.arraySize;
                        alwaysProp.InsertArrayElementAtIndex(idx);
                        alwaysProp.GetArrayElementAtIndex(idx).objectReferenceValue = req;
                    }
                }
            }
            gsSo.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        private static void ConfigureCharacterComponents(GameObject characterRoot)
        {
            var animator = characterRoot.GetComponent<Animator>();
            if (animator == null)
            {
                animator = characterRoot.AddComponent<Animator>();
            }
            animator.applyRootMotion = false;

            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            if (controller != null)
            {
                animator.runtimeAnimatorController = controller;
            }

            var vrm = characterRoot.GetComponent<Vrm10Instance>();
            if (vrm != null)
            {
                vrm.enabled = true;
                vrm.UpdateType = Vrm10Instance.UpdateTypes.LateUpdate;
            }

            SkinnedMeshRenderer[] renderers = characterRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in renderers)
            {
                smr.updateWhenOffscreen = true;
                EditorUtility.SetDirty(smr);
            }

            MiyukiUnityBridge.ApplyAnimeMToonPolish(characterRoot);

            // Ensure hip sphere collider (0.135m) on J_Bip_C_Hips
            Transform hips = animator.isHuman
                ? animator.GetBoneTransform(HumanBodyBones.Hips)
                : MiyukiScenePopulatorShared.FindDescendantRecursive(characterRoot.transform, "J_Bip_C_Hips");

            if (hips != null && hips.Find("MiyukiHipCollider") == null)
            {
                GameObject hipColObj = new GameObject("MiyukiHipCollider");
                hipColObj.transform.SetParent(hips, false);
                var sphereCol = hipColObj.AddComponent<SphereCollider>();
                sphereCol.radius = 0.135f;
                sphereCol.center = Vector3.zero;
            }

            if (characterRoot.GetComponent<MiyukiIkController>() == null)
            {
                characterRoot.AddComponent<MiyukiIkController>();
            }
            if (characterRoot.GetComponent<MiyukiUnityBridge>() == null)
            {
                characterRoot.AddComponent<MiyukiUnityBridge>();
            }
        }

        private static void CleanupExistingGeneratedRoots()
        {
            string[] managedNames =
            {
                "ShibaMiyuki_V9_1",
                "MiyukiStudioRoom",
                "MiyukiStudioBackdrop",
                "MiyukiStudioRig",
                "EventSystem",
                "Directional Light",
                "Global Volume"
            };
            foreach (string rootName in managedNames)
            {
                GameObject existing = GameObject.Find(rootName);
                while (existing != null)
                {
                    UnityEngine.Object.DestroyImmediate(existing);
                    existing = GameObject.Find(rootName);
                }
            }
        }

        private static void SetupEventSystem()
        {
            var eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            var inputModule = eventSystemGo.AddComponent<InputSystemUIInputModule>();
            inputModule.AssignDefaultActions();
        }

        private static GameObject BuildSwitchableBackdrops(Camera mainCam, out GameObject shadowCatcherPlane)
        {
            var root = new GameObject("MiyukiStudioBackdrop");
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            // -----------------------------------------------------------------
            // Option A: Illustrated 2.5D Anime Room + Parallax Props
            // -----------------------------------------------------------------
            var animeRoomRoot = new GameObject("AnimeRoomRoot");
            animeRoomRoot.transform.SetParent(root.transform, false);

            Texture2D roomTex = AssetDatabase.LoadAssetAtPath<Texture2D>(AnimeRoomTexPath);
            Shader roomBgShader = Shader.Find("JoyfulPascal/AnimeRoomBackdrop") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material roomBgMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_Backdrop.mat", roomBgShader);
            if (roomTex != null)
            {
                if (roomBgMat.HasProperty("_MainTex")) roomBgMat.SetTexture("_MainTex", roomTex);
                roomBgMat.mainTexture = roomTex;
            }
            if (roomBgMat.HasProperty("_Exposure")) roomBgMat.SetFloat("_Exposure", 0.94f);
            if (roomBgMat.HasProperty("_VignetteStrength")) roomBgMat.SetFloat("_VignetteStrength", 0.22f);
            EditorUtility.SetDirty(roomBgMat);

            GameObject farBackdrop = CreateBackdropQuad(
                animeRoomRoot.transform,
                "FarRoomBackdrop",
                new Vector3(0f, 1.18f, -2.95f),
                Quaternion.Euler(0f, 180f, 0f),
                new Vector3(8.40f, 4.725f, 1f),
                roomBgMat);

            // 2.5D Midground Volumetric Window Light Shafts & Desk Lamp Glow (screen-left window at +X, desk lamp at -X)
            var shaftsGroup = new GameObject("WindowLightShafts");
            shaftsGroup.transform.SetParent(animeRoomRoot.transform, false);
            shaftsGroup.transform.localPosition = new Vector3(0f, 0f, -1.75f);

            Shader softQuadShader = Shader.Find("JoyfulPascal/SoftRadialQuad") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material shaftMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_LightShaft.mat", softQuadShader);
            if (shaftMat.HasProperty("_Color")) shaftMat.SetColor("_Color", new Color(0.76f, 0.88f, 1.0f, 0.11f));
            if (shaftMat.HasProperty("_Mode")) shaftMat.SetFloat("_Mode", 1f);
            if (shaftMat.HasProperty("_ShimmerSpeed")) shaftMat.SetFloat("_ShimmerSpeed", 0.65f);
            EditorUtility.SetDirty(shaftMat);

            CreateBackdropQuad(
                shaftsGroup.transform,
                "Shaft_Upper",
                new Vector3(1.48f, 1.48f, 0f),
                Quaternion.Euler(0f, 0f, -33f),
                new Vector3(1.05f, 2.95f, 1f),
                shaftMat);
            CreateBackdropQuad(
                shaftsGroup.transform,
                "Shaft_Lower",
                new Vector3(1.18f, 1.06f, 0.25f),
                Quaternion.Euler(0f, 0f, -37f),
                new Vector3(1.25f, 3.05f, 1f),
                shaftMat);

            Material lampGlowMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_LampGlow.mat", softQuadShader);
            if (lampGlowMat.HasProperty("_Color")) lampGlowMat.SetColor("_Color", new Color(1.0f, 0.78f, 0.40f, 0.13f));
            if (lampGlowMat.HasProperty("_Mode")) lampGlowMat.SetFloat("_Mode", 0f);
            if (lampGlowMat.HasProperty("_Falloff")) lampGlowMat.SetFloat("_Falloff", 2.4f);
            EditorUtility.SetDirty(lampGlowMat);

            CreateBackdropQuad(
                shaftsGroup.transform,
                "LampWarmGlow",
                new Vector3(-1.82f, 1.06f, 0.10f),
                Quaternion.Euler(0f, 180f, 0f),
                new Vector3(1.45f, 1.45f, 1f),
                lampGlowMat);

            // Stationary Grounded Floor Anchor (never lifted/shifted off y=0 by parallax)
            var floorAnchor = new GameObject("RoomFloorAnchor");
            floorAnchor.transform.SetParent(animeRoomRoot.transform, false);
            floorAnchor.transform.localPosition = Vector3.zero;

            Material floorGlowMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_FloorGlow.mat", softQuadShader);
            if (floorGlowMat.HasProperty("_Color")) floorGlowMat.SetColor("_Color", new Color(0.72f, 0.84f, 1.0f, 0.12f));
            if (floorGlowMat.HasProperty("_Mode")) floorGlowMat.SetFloat("_Mode", 0f);
            if (floorGlowMat.HasProperty("_Falloff")) floorGlowMat.SetFloat("_Falloff", 2.1f);
            EditorUtility.SetDirty(floorGlowMat);

            Material contactShadowMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_ContactShadow.mat", softQuadShader);
            if (contactShadowMat.HasProperty("_Color")) contactShadowMat.SetColor("_Color", new Color(0.02f, 0.03f, 0.05f, 0.62f));
            if (contactShadowMat.HasProperty("_Mode")) contactShadowMat.SetFloat("_Mode", 0f);
            if (contactShadowMat.HasProperty("_Falloff")) contactShadowMat.SetFloat("_Falloff", 2.2f);
            EditorUtility.SetDirty(contactShadowMat);

            CreateBackdropQuad(
                floorAnchor.transform,
                "RoomFloorGlow",
                new Vector3(0f, 0.001f, 0f),
                Quaternion.Euler(90f, 0f, 0f),
                new Vector3(2.35f, 1.75f, 1f),
                floorGlowMat);
            CreateBackdropQuad(
                floorAnchor.transform,
                "RoomContactShadow",
                new Vector3(0f, 0.002f, 0f),
                Quaternion.Euler(90f, 0f, 0f),
                new Vector3(1.05f, 0.78f, 1f),
                contactShadowMat);

            // 2.5D Foreground Depth Framing & Bokeh Parallax Layer
            var fgGroup = new GameObject("ForegroundParallax");
            fgGroup.transform.SetParent(animeRoomRoot.transform, false);
            fgGroup.transform.localPosition = new Vector3(0f, 0f, -0.85f);

            Material fgVignetteMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_FgVignette.mat", softQuadShader);
            if (fgVignetteMat.HasProperty("_Color")) fgVignetteMat.SetColor("_Color", new Color(0.03f, 0.04f, 0.07f, 0.34f));
            if (fgVignetteMat.HasProperty("_Mode")) fgVignetteMat.SetFloat("_Mode", 0f);
            if (fgVignetteMat.HasProperty("_Falloff")) fgVignetteMat.SetFloat("_Falloff", 1.85f);
            EditorUtility.SetDirty(fgVignetteMat);

            CreateBackdropQuad(
                fgGroup.transform,
                "FgDepthFrame_Left",
                new Vector3(2.55f, 1.15f, 0f),
                Quaternion.Euler(0f, 180f, 0f),
                new Vector3(1.80f, 3.60f, 1f),
                fgVignetteMat);
            CreateBackdropQuad(
                fgGroup.transform,
                "FgDepthFrame_Right",
                new Vector3(-2.55f, 1.15f, 0f),
                Quaternion.Euler(0f, 180f, 0f),
                new Vector3(1.80f, 3.60f, 1f),
                fgVignetteMat);

            Material bokehMat = MiyukiScenePopulatorShared.CreateBokehParticleMaterial();
            ParticleSystem roomParticles = MiyukiScenePopulatorShared.CreateAmbientBokehParticles(
                fgGroup.transform,
                "WarmBokehParticles",
                bokehMat,
                new Vector3(0f, 1.15f, 0f),
                new Vector3(3.4f, 2.0f, 1.4f),
                new Color(1.0f, 0.86f, 0.56f, 0.38f),
                new Color(0.75f, 0.88f, 1.0f, 0.28f),
                maxParticles: 28,
                rateOverTime: 4.5f,
                minSize: 0.025f,
                maxSize: 0.065f);

            // -----------------------------------------------------------------
            // Option B: Sleek Minimalist Anime Studio Stage (WebGL Parity)
            // -----------------------------------------------------------------
            var studioStageRoot = new GameObject("StudioStageRoot");
            studioStageRoot.transform.SetParent(root.transform, false);

            Shader stageBgShader = Shader.Find("JoyfulPascal/AnimeStudioBackdrop") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material stageBgMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_StudioStage_Backdrop.mat", stageBgShader);
            EditorUtility.SetDirty(stageBgMat);

            CreateBackdropQuad(
                studioStageRoot.transform,
                "StageRadialBackdrop",
                new Vector3(0f, 1.15f, -3.40f),
                Quaternion.Euler(0f, 180f, 0f),
                new Vector3(8.60f, 5.40f, 1f),
                stageBgMat);

            Shader stageFloorShader = Shader.Find("JoyfulPascal/AnimeStudioStageFloor") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material stageFloorMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_StudioStage_Floor.mat", stageFloorShader);
            EditorUtility.SetDirty(stageFloorMat);

            CreateBackdropQuad(
                studioStageRoot.transform,
                "StageReflectiveFloor",
                new Vector3(0f, 0.001f, 0f),
                Quaternion.Euler(90f, 0f, 0f),
                new Vector3(5.0f, 5.0f, 1f),
                stageFloorMat);

            ParticleSystem stageParticles = MiyukiScenePopulatorShared.CreateAmbientBokehParticles(
                studioStageRoot.transform,
                "StageAmbientParticles",
                bokehMat,
                new Vector3(0f, 1.10f, -0.55f),
                new Vector3(3.0f, 2.0f, 1.4f),
                new Color(0.431f, 0.906f, 0.718f, 0.34f),
                new Color(0.576f, 0.773f, 0.992f, 0.26f),
                maxParticles: 30,
                rateOverTime: 5.0f,
                minSize: 0.018f,
                maxSize: 0.048f);

            // AR Desk Mode ground shadowcatcher plane (disabled unless AR passthrough is active)
            Material arShadowMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AR_ShadowCatcher.mat", softQuadShader);
            if (arShadowMat.HasProperty("_Color")) arShadowMat.SetColor("_Color", new Color(0.02f, 0.03f, 0.05f, 0.42f));
            if (arShadowMat.HasProperty("_Mode")) arShadowMat.SetFloat("_Mode", 0f);
            if (arShadowMat.HasProperty("_Falloff")) arShadowMat.SetFloat("_Falloff", 2.2f);
            EditorUtility.SetDirty(arShadowMat);

            shadowCatcherPlane = CreateBackdropQuad(
                root.transform,
                "ShadowCatcherPlane",
                new Vector3(0f, 0.001f, 0f),
                Quaternion.Euler(90f, 0f, 0f),
                new Vector3(1.1f, 0.9f, 1f),
                arShadowMat);
            shadowCatcherPlane.SetActive(false);

            var controller = root.AddComponent<MiyukiBackdropController>();
            var envDirector = root.AddComponent<MiyukiEnvironmentDirector>();

            GameObject cozyDeskRoot = MiyukiScenePopulatorShared.BuildCozyStudyDeskStage(
                root.transform,
                bokehMat,
                out Light deskLampLight,
                out Material skylineMat,
                out Material windowGlassMat,
                out Material[] holoMats,
                out ParticleSystem deskParticles);

            AuthoredStageSceneBuilder.BuildAuthoredStagesUnderBackdrop(root.transform);

            var weatherVfxRoot = new GameObject("WeatherVfxRoot");
            weatherVfxRoot.transform.SetParent(root.transform, false);
            weatherVfxRoot.transform.localPosition = Vector3.zero;
            weatherVfxRoot.SetActive(false);

            controller.ConfigureCozyDeskReferences(cozyDeskRoot, deskLampLight, skylineMat, holoMats, deskParticles);
            controller.ConfigureReferences(
                animeRoomRoot,
                farBackdrop.transform,
                shaftsGroup.transform,
                fgGroup.transform,
                roomBgMat,
                shaftMat,
                floorGlowMat,
                roomParticles,
                studioStageRoot,
                stageBgMat,
                stageFloorMat,
                stageParticles,
                mainCam);
            controller.SetPreset(StudioBackdropPreset.CozyStudyDesk);

            if (envDirector != null)
            {
                Texture2D vistaMorning = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/Vista_Morning.png");
                Texture2D vistaNoon = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/Vista_Noon.png");
                Texture2D vistaSunset = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/Vista_Sunset.png");
                Texture2D vistaNight = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/Vista_Night.png");

                envDirector.ConfigureReferences(
                    UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>(),
                    controller,
                    null, null, null,
                    deskLampLight,
                    skylineMat,
                    windowGlassMat,
                    null);
                envDirector.SetVistaTextures(vistaMorning, vistaNoon, vistaSunset, vistaNight);
                envDirector.ConfigureWeatherEmitters(weatherVfxRoot, null, null, null, null, null);
                envDirector.EnsureWeatherEmittersExist();
                envDirector.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
                envDirector.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
            }

            return root;
        }

        private static GameObject CreateBackdropQuad(
            Transform parent,
            string name,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale,
            Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;

            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);

            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return go;
        }

        private static Camera SetupMainCamera()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                var camObj = new GameObject("Main Camera");
                camObj.tag = "MainCamera";
                cam = camObj.AddComponent<Camera>();
                camObj.AddComponent<AudioListener>();
                camObj.AddComponent<UniversalAdditionalCameraData>();
            }

            Vector3 camPos = new Vector3(0f, 1.24f, 1.92f);
            Vector3 lookTarget = new Vector3(0f, 1.18f, 0f);
            cam.transform.position = camPos;
            cam.transform.rotation = Quaternion.LookRotation(lookTarget - camPos, Vector3.up);
            cam.fieldOfView = 28f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.031f, 0.047f, 0.082f, 1f);

            var urpCam = cam.GetComponent<UniversalAdditionalCameraData>();
            if (urpCam != null)
            {
                urpCam.renderPostProcessing = true;
                urpCam.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                urpCam.antialiasingQuality = AntialiasingQuality.High;
            }

            return cam;
        }

        private static void WirePresetSwitcher(GameObject rigRoot, GameObject characterRoot, GameObject backdropRoot)
        {
            if (rigRoot == null) return;
            var switcher = rigRoot.GetComponent<MiyukiStudioPresetSwitcher>() ?? rigRoot.AddComponent<MiyukiStudioPresetSwitcher>();
            var so = new SerializedObject(switcher);
            so.FindProperty("bridge").objectReferenceValue = characterRoot != null ? characterRoot.GetComponent<MiyukiUnityBridge>() : null;
            so.FindProperty("backdropController").objectReferenceValue = backdropRoot != null ? backdropRoot.GetComponent<MiyukiBackdropController>() : null;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(switcher);
        }

        private static void LogVerificationSummary(GameObject characterRoot, GameObject roomRoot)
        {
            var anim = characterRoot.GetComponent<Animator>();
            var vrm = characterRoot.GetComponent<Vrm10Instance>();
            var smrs = characterRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);

            int mtoonCount = 0;
            int totalBones = 0;
            foreach (var smr in smrs)
            {
                totalBones = Math.Max(totalBones, smr.bones != null ? smr.bones.Length : 0);
                foreach (var mat in smr.sharedMaterials)
                {
                    if (mat != null && mat.shader != null &&
                        mat.shader.name.IndexOf("MToon10", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        mtoonCount++;
                    }
                }
            }

            int springCount = vrm != null && vrm.SpringBone != null ? vrm.SpringBone.Springs.Count : 0;
            int roomRenderers = roomRoot.GetComponentsInChildren<MeshRenderer>(true).Length;

            Debug.Log($"[MiyukiScenePopulator] VERIFY: Vrm10Instance={vrm != null}, Animator.isHuman={anim != null && anim.isHuman}, Avatar={anim?.avatar?.name}, SkinnedMeshes={smrs.Length}, MaxSkinBones={totalBones}, MToon10Materials={mtoonCount}, SpringChains={springCount}, RoomRenderers={roomRenderers}");
        }

    }
}
#endif
