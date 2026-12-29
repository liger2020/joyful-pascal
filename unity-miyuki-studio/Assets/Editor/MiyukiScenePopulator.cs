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
        private const string RoomMaterialsDir = GeneratedRoot + "/RoomMaterials";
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
                ConfigureImporters();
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
                List<MiyukiUnityBridge.GestureClipData> gestureClips = ExtractAndWireAnimations(characterRoot);

                // 5. Build 3-Point URP Lighting Rig, framed Main Camera & EventSystem
                Camera mainCam = SetupMainCamera();
                SetupEventSystem();
                GameObject rigRoot = BuildStudioLightingRig();

                // 6. Build BOTH Switchable Studio Backgrounds (Option A: 2.5D Anime Room + Option B: Minimalist Studio Stage)
                GameObject backdropRoot = BuildSwitchableBackdrops(mainCam, out GameObject shadowCatcherPlane);

                // 7. Wire MiyukiUnityBridge & Play Mode Preset Switcher
                WireUnityBridge(characterRoot, backdropRoot, shadowCatcherPlane, rigRoot, mainCam, gestureClips);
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

            string[] folders = { GeneratedRoot, AnimationsDir, RoomMaterialsDir, CozyDeskMaterialsDir, BackdropMaterialsDir };
            foreach (string folder in folders)
            {
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }
            }
            EnsureSoftBokehTexture();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static void EnsureSoftBokehTexture()
        {
            if (File.Exists(SoftBokehTexPath)) return;

            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float core = Mathf.Clamp01(1f - r);
                    float alpha = Mathf.Pow(core, 1.85f) * 0.92f + Mathf.Exp(-r * r * 6f) * 0.25f;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(alpha)));
                }
            }
            tex.Apply();
            File.WriteAllBytes(SoftBokehTexPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static void ConfigureImporters()
        {
            if (File.Exists(AnimeRoomTexPath))
            {
                AssetDatabase.ImportAsset(AnimeRoomTexPath, ImportAssetOptions.ForceSynchronousImport);
                var texImporter = AssetImporter.GetAtPath(AnimeRoomTexPath) as TextureImporter;
                if (texImporter != null)
                {
                    bool dirty = false;
                    if (!texImporter.sRGBTexture) { texImporter.sRGBTexture = true; dirty = true; }
                    if (texImporter.mipmapEnabled) { texImporter.mipmapEnabled = false; dirty = true; }
                    if (texImporter.wrapMode != TextureWrapMode.Clamp) { texImporter.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                    if (texImporter.filterMode != FilterMode.Bilinear) { texImporter.filterMode = FilterMode.Bilinear; dirty = true; }
                    if (texImporter.maxTextureSize < 4096) { texImporter.maxTextureSize = 4096; dirty = true; }
                    if (texImporter.textureCompression != TextureImporterCompression.CompressedHQ) { texImporter.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
                    if (dirty) texImporter.SaveAndReimport();
                }
            }

            if (File.Exists(SoftBokehTexPath))
            {
                AssetDatabase.ImportAsset(SoftBokehTexPath, ImportAssetOptions.ForceSynchronousImport);
                var bokehImporter = AssetImporter.GetAtPath(SoftBokehTexPath) as TextureImporter;
                if (bokehImporter != null)
                {
                    bool dirty = false;
                    if (!bokehImporter.alphaIsTransparency) { bokehImporter.alphaIsTransparency = true; dirty = true; }
                    if (bokehImporter.wrapMode != TextureWrapMode.Clamp) { bokehImporter.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                    if (dirty) bokehImporter.SaveAndReimport();
                }
            }
            if (File.Exists(FaceSdfMapPath))
            {
                AssetDatabase.ImportAsset(FaceSdfMapPath, ImportAssetOptions.ForceSynchronousImport);
                var sdfImporter = AssetImporter.GetAtPath(FaceSdfMapPath) as TextureImporter;
                if (sdfImporter != null)
                {
                    bool dirty = false;
                    if (sdfImporter.sRGBTexture) { sdfImporter.sRGBTexture = false; dirty = true; }
                    if (sdfImporter.mipmapEnabled) { sdfImporter.mipmapEnabled = false; dirty = true; }
                    if (sdfImporter.wrapMode != TextureWrapMode.Clamp) { sdfImporter.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                    if (sdfImporter.filterMode != FilterMode.Bilinear) { sdfImporter.filterMode = FilterMode.Bilinear; dirty = true; }
                    if (sdfImporter.maxTextureSize != 1024) { sdfImporter.maxTextureSize = 1024; dirty = true; }
                    if (sdfImporter.textureCompression != TextureImporterCompression.Uncompressed) { sdfImporter.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
                    if (dirty) sdfImporter.SaveAndReimport();
                }
            }
            ConfigureMellowArtImporters();
            AuthoredStageSceneBuilder.ConfigureHdriCubemapImporters();
            AuthoredStageSceneBuilder.ConfigureStageArtImporters();
            AssetDatabase.ImportAsset(VrmPath, ImportAssetOptions.ForceSynchronousImport);
            AssetImporter vrmImporter = AssetImporter.GetAtPath(VrmPath);
            if (vrmImporter != null)
            {
                var vrmSo = new SerializedObject(vrmImporter);
                var migrateProp = vrmSo.FindProperty("MigrateToVrm1");
                var rpProp = vrmSo.FindProperty("RenderPipeline");
                bool dirty = false;
                if (migrateProp != null && !migrateProp.boolValue)
                {
                    migrateProp.boolValue = true;
                    dirty = true;
                }
                // ImporterRenderPipelineTypes.UniversalRenderPipeline == 2
                if (rpProp != null && rpProp.enumValueIndex != 2)
                {
                    rpProp.enumValueIndex = 2;
                    dirty = true;
                }
                if (dirty)
                {
                    vrmSo.ApplyModifiedPropertiesWithoutUndo();
                    vrmImporter.SaveAndReimport();
                }
            }

            ConfigureGlbImporter(RoomGlbPath);
            ConfigureGlbImporter(CozyDeskGlbPath);
            ConfigureGlbImporter(AuthoredStageSceneBuilder.ModernLoftGlbPath);
            ConfigureGlbImporter(AuthoredStageSceneBuilder.CafeWindowGlbPath);
            ConfigureGlbImporter(AuthoredStageSceneBuilder.NightBalconyGlbPath);
            ConfigureGlbImporter(MellowAnimationsGlbPath);
            ConfigureGlbImporter(DanceAnimationsGlbPath);
        }

        public static void EnsureMiyukiRendererFeatures()
        {
            var pcRpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            if (pcRpAsset != null)
            {
                bool rpDirty = false;
                if (!pcRpAsset.supportsCameraOpaqueTexture) { pcRpAsset.supportsCameraOpaqueTexture = true; rpDirty = true; }
                if (!pcRpAsset.supportsCameraDepthTexture) { pcRpAsset.supportsCameraDepthTexture = true; rpDirty = true; }
                if (rpDirty) EditorUtility.SetDirty(pcRpAsset);
            }
            var mobileRpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/Mobile_RPAsset.asset");
            if (mobileRpAsset != null && !mobileRpAsset.supportsCameraDepthTexture)
            {
                mobileRpAsset.supportsCameraDepthTexture = true;
                EditorUtility.SetDirty(mobileRpAsset);
            }

            string[] rendererPaths = { PcRendererPath, MobileRendererPath };
            foreach (string path in rendererPaths)
            {
                var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (rendererData == null) continue;

                bool hasHairShadow = false;
                bool hasOutline = false;
                bool hasOverlaySsaa = false;
                bool hasKawaseBlur = false;
                bool hasLumenMirror = false;
                if (rendererData.rendererFeatures != null)
                {
                    foreach (var f in rendererData.rendererFeatures)
                    {
                        if (f is MiyukiHairShadowRenderFeature) hasHairShadow = true;
                        if (f is MiyukiOutlineRenderFeature) hasOutline = true;
                        if (f is MiyukiOverlaySsaaRenderFeature) hasOverlaySsaa = true;
                        if (f is MiyukiKawaseBlurRenderFeature) hasKawaseBlur = true;
                        if (f is MiyukiLumenMirrorRenderFeature) hasLumenMirror = true;
                    }
                }

                if (!hasHairShadow)
                {
                    AddRendererFeatureSubAsset<MiyukiHairShadowRenderFeature>(rendererData, "MiyukiHairShadowRenderFeature");
                }
                if (!hasOutline)
                {
                    AddRendererFeatureSubAsset<MiyukiOutlineRenderFeature>(rendererData, "MiyukiOutlineRenderFeature");
                }
                if (!hasLumenMirror)
                {
                    AddRendererFeatureSubAsset<MiyukiLumenMirrorRenderFeature>(rendererData, "MiyukiLumenMirrorRenderFeature");
                }
                if (!hasKawaseBlur)
                {
                    AddRendererFeatureSubAsset<MiyukiKawaseBlurRenderFeature>(rendererData, "MiyukiKawaseBlurRenderFeature");
                }
                if (!hasOverlaySsaa)
                {
                    AddRendererFeatureSubAsset<MiyukiOverlaySsaaRenderFeature>(rendererData, "MiyukiOverlaySsaaRenderFeature");
                }
            }
        }

        private static void AddRendererFeatureSubAsset<T>(UniversalRendererData rendererData, string featureName) where T : ScriptableRendererFeature
        {
            T feature = ScriptableObject.CreateInstance<T>();
            feature.name = featureName;
            feature.SetActive(true);
            AssetDatabase.AddObjectToAsset(feature, rendererData);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);

            var so = new SerializedObject(rendererData);
            SerializedProperty featuresProp = so.FindProperty("m_RendererFeatures");
            SerializedProperty mapProp = so.FindProperty("m_RendererFeatureMap");
            if (featuresProp != null && featuresProp.isArray)
            {
                int idx = featuresProp.arraySize;
                featuresProp.InsertArrayElementAtIndex(idx);
                featuresProp.GetArrayElementAtIndex(idx).objectReferenceValue = feature;
            }
            if (mapProp != null && mapProp.isArray)
            {
                int idx = mapProp.arraySize;
                mapProp.InsertArrayElementAtIndex(idx);
                mapProp.GetArrayElementAtIndex(idx).longValue = localId;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            rendererData.SetDirty();
            EditorUtility.SetDirty(rendererData);
            AssetDatabase.SaveAssets();
        }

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

        private static void ConfigureGlbImporter(string glbPath)
        {
            if (!File.Exists(glbPath)) return;
            AssetDatabase.ImportAsset(glbPath, ImportAssetOptions.ForceSynchronousImport);
            AssetImporter roomImporter = AssetImporter.GetAtPath(glbPath);
            if (roomImporter != null)
            {
                var roomSo = new SerializedObject(roomImporter);
                var axisProp = roomSo.FindProperty("reverseAxis") ?? roomSo.FindProperty("m_reverseAxis");
                var rpProp = roomSo.FindProperty("renderPipeline") ?? roomSo.FindProperty("m_renderPipeline");
                bool dirty = false;
                if (axisProp != null && axisProp.enumValueIndex != 2)
                {
                    axisProp.enumValueIndex = 2;
                    dirty = true;
                }
                if (rpProp != null && rpProp.enumValueIndex != 2)
                {
                    rpProp.enumValueIndex = 2;
                    dirty = true;
                }
                if (dirty)
                {
                    roomSo.ApplyModifiedPropertiesWithoutUndo();
                    roomImporter.SaveAndReimport();
                }
            }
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
                : FindDescendantRecursive(characterRoot.transform, "J_Bip_C_Hips");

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

        private static readonly string[] CharacterGestureBones =
        {
            "hips", "spine", "chest", "upperChest", "neck", "head",
            "leftUpperLeg", "leftLowerLeg", "leftFoot",
            "rightUpperLeg", "rightLowerLeg", "rightFoot",
            "leftShoulder", "leftUpperArm", "leftLowerArm", "leftHand",
            "leftThumbMetacarpal", "leftThumbProximal", "leftThumbDistal",
            "leftIndexProximal", "leftIndexIntermediate", "leftIndexDistal",
            "leftMiddleProximal", "leftMiddleIntermediate", "leftMiddleDistal",
            "leftRingProximal", "leftRingIntermediate", "leftRingDistal",
            "leftLittleProximal", "leftLittleIntermediate", "leftLittleDistal",
            "rightShoulder", "rightUpperArm", "rightLowerArm", "rightHand",
            "rightThumbMetacarpal", "rightThumbProximal", "rightThumbDistal",
            "rightIndexProximal", "rightIndexIntermediate", "rightIndexDistal",
            "rightMiddleProximal", "rightMiddleIntermediate", "rightMiddleDistal",
            "rightRingProximal", "rightRingIntermediate", "rightRingDistal",
            "rightLittleProximal", "rightLittleIntermediate", "rightLittleDistal"
        };

        private static List<MiyukiUnityBridge.GestureClipData> ExtractAndWireAnimations(GameObject characterRoot)
        {
            var bridgeClips = new List<MiyukiUnityBridge.GestureClipData>();
            var unityClips = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);

            var animator = characterRoot.GetComponent<Animator>();
            var vrm = characterRoot.GetComponent<Vrm10Instance>();

            // Cache T-pose localRotation and character-space world rotation for every bone before posing
            var boneTransforms = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            var initLocalRots = new Dictionary<string, Quaternion>(StringComparer.OrdinalIgnoreCase);
            var initWorldRots = new Dictionary<string, Quaternion>(StringComparer.OrdinalIgnoreCase);

            Quaternion invRootRot = Quaternion.Inverse(characterRoot.transform.rotation);
            foreach (string boneName in CharacterGestureBones)
            {
                Transform tf = ResolveVrmBoneTransform(characterRoot.transform, animator, vrm, boneName);
                if (tf != null)
                {
                    boneTransforms[boneName] = tf;
                    initLocalRots[boneName] = tf.localRotation;
                    initWorldRots[boneName] = invRootRot * tf.rotation;
                }
            }

            (string name, float duration, bool loop)[] clipSpecs =
            {
                ("Idle", 8.0f, true),
                ("Wave", 2.4f, false),
                ("Peace", 2.3f, false),
                ("Nod", 1.8f, false),
                ("Think", 2.6f, false),
                ("Bow", 2.5f, false),
                ("Headpat_React", 2.2f, false)
            };

            const float fps = 60f;
            foreach (var spec in clipSpecs)
            {
                int frameCount = Math.Max(2, Mathf.RoundToInt(spec.duration * fps) + 1);
                float[] times = new float[frameCount];
                for (int k = 0; k < frameCount; k++)
                {
                    times[k] = (k / (float)(frameCount - 1)) * spec.duration;
                }

                var clipData = new MiyukiUnityBridge.GestureClipData
                {
                    name = spec.name,
                    duration = spec.duration,
                    loop = spec.loop
                };

                var animClip = new AnimationClip
                {
                    name = spec.name
                };

                // Allocate per-bone euler storage across all frames
                var frameAngles = new Dictionary<string, Vector3[]>(StringComparer.OrdinalIgnoreCase);
                foreach (string b in boneTransforms.Keys)
                {
                    frameAngles[b] = new Vector3[frameCount];
                }

                for (int k = 0; k < frameCount; k++)
                {
                    float t = times[k];
                    float p = spec.duration > 1e-4f ? Mathf.Clamp01(t / spec.duration) : 0f;
                    EvaluateProceduralGestureFrame(spec.name, t, p, k, frameAngles);
                }

                foreach (var kvp in boneTransforms)
                {
                    string boneName = kvp.Key;
                    Transform boneTf = kvp.Value;
                    Quaternion initLocal = initLocalRots[boneName];
                    Quaternion initWorld = initWorldRots[boneName];
                    Quaternion invInitWorld = Quaternion.Inverse(initWorld);

                    Quaternion[] rots = new Quaternion[frameCount];
                    Vector3[] angles = frameAngles[boneName];
                    bool anyNonZero = false;

                    for (int k = 0; k < frameCount; k++)
                    {
                        Vector3 rad = angles[k];
                        if (rad.sqrMagnitude > 1e-8f) anyNonZero = true;

                        Quaternion qChar = Quaternion.Euler(
                            rad.x * Mathf.Rad2Deg,
                            -rad.y * Mathf.Rad2Deg,
                            -rad.z * Mathf.Rad2Deg);
                        Quaternion qDeltaLocal = invInitWorld * qChar * initWorld;
                        rots[k] = Quaternion.Normalize(initLocal * qDeltaLocal);

                        if (k > 0 && Quaternion.Dot(rots[k - 1], rots[k]) < 0f)
                        {
                            rots[k] = new Quaternion(-rots[k].x, -rots[k].y, -rots[k].z, -rots[k].w);
                        }
                    }

                    // Keep all core upper-body/arm bones on every clip so cross-fading cleanly resets fingers/arms
                    if (!anyNonZero && boneName.StartsWith("right", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(boneName, "rightUpperArm", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(boneName, "rightLowerArm", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(boneName, "rightHand", StringComparison.OrdinalIgnoreCase))
                    {
                        // Still include rest pose on finger bones when gesture doesn't move them so fingers uncurl on Idle
                    }

                    clipData.tracks.Add(new MiyukiUnityBridge.BonePoseTrack
                    {
                        humanoidBone = boneName,
                        boneTransform = boneTf,
                        times = times,
                        rotations = rots
                    });

                    string relPath = AnimationUtility.CalculateTransformPath(boneTf, characterRoot.transform);
                    var curveX = new AnimationCurve();
                    var curveY = new AnimationCurve();
                    var curveZ = new AnimationCurve();
                    var curveW = new AnimationCurve();
                    for (int k = 0; k < frameCount; k++)
                    {
                        curveX.AddKey(times[k], rots[k].x);
                        curveY.AddKey(times[k], rots[k].y);
                        curveZ.AddKey(times[k], rots[k].z);
                        curveW.AddKey(times[k], rots[k].w);
                    }
                    animClip.SetCurve(relPath, typeof(Transform), "localRotation.x", curveX);
                    animClip.SetCurve(relPath, typeof(Transform), "localRotation.y", curveY);
                    animClip.SetCurve(relPath, typeof(Transform), "localRotation.z", curveZ);
                    animClip.SetCurve(relPath, typeof(Transform), "localRotation.w", curveW);
                }

                AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(animClip);
                settings.loopTime = spec.loop;
                AnimationUtility.SetAnimationClipSettings(animClip, settings);

                string clipAssetPath = $"{AnimationsDir}/{SanitizeFileName(spec.name)}.anim";
                SaveOrReplaceAsset(animClip, clipAssetPath);
                AnimationClip savedClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipAssetPath);

                unityClips[spec.name] = savedClip;
                bridgeClips.Add(clipData);
            }

            // Apply Idle frame 0 onto characterRoot's bones so Miyuki stands naturally at rest in Edit Mode
            MiyukiUnityBridge.GestureClipData idleData = bridgeClips.Find(c => string.Equals(c.name, "Idle", StringComparison.OrdinalIgnoreCase));
            if (idleData != null)
            {
                foreach (var track in idleData.tracks)
                {
                    if (track.boneTransform != null && track.rotations != null && track.rotations.Length > 0)
                    {
                        track.boneTransform.localRotation = track.rotations[0];
                        PrefabUtility.RecordPrefabInstancePropertyModifications(track.boneTransform);
                    }
                }
            }

            AppendGlbClipsFromPath(MellowAnimationsGlbPath, characterRoot, animator, vrm, bridgeClips, unityClips);
            AppendGlbClipsFromPath(DanceAnimationsGlbPath, characterRoot, animator, vrm, bridgeClips, unityClips);
            WireClipsIntoAnimatorController(unityClips);
            return bridgeClips;
        }

        private static void AppendGlbClipsFromPath(
            string glbPath,
            GameObject characterRoot,
            Animator animator,
            Vrm10Instance vrm,
            List<MiyukiUnityBridge.GestureClipData> results,
            Dictionary<string, AnimationClip> unityClips)
        {
            GameObject mellowPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(glbPath);
            if (mellowPrefab == null || characterRoot == null)
            {
                Debug.LogWarning($"[MiyukiScenePopulator] Missing animations GLB at {glbPath}");
                return;
            }

            UnityEngine.Object[] allSubAssets = AssetDatabase.LoadAllAssetsAtPath(glbPath);
            var glbClips = new List<AnimationClip>();
            if (allSubAssets != null)
            {
                foreach (var obj in allSubAssets)
                {
                    if (obj is AnimationClip ac && !ac.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                    {
                        glbClips.Add(ac);
                    }
                }
            }

            if (glbClips.Count == 0)
            {
                Debug.LogWarning($"[MiyukiScenePopulator] No AnimationClips found inside {glbPath}");
                return;
            }

            GameObject tempGo = UnityEngine.Object.Instantiate(mellowPrefab);
            tempGo.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var boneMaps = new List<(Transform tempTf, Transform charTf, string humanoidName, Vector3 tempRestPos, Quaternion tempRestRot, Vector3 charRestPos)>();
                var reverseHumanMap = BuildReverseHumanoidMap(animator);
                Transform[] tempTransforms = tempGo.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < tempTransforms.Length; i++)
                {
                    Transform tTf = tempTransforms[i];
                    if (tTf == null || !tTf.name.StartsWith("J_Bip_", StringComparison.OrdinalIgnoreCase)) continue;
                    Transform cTf = FindDescendantRecursive(characterRoot.transform, tTf.name);
                    if (cTf == null) continue;
                    string hName = reverseHumanMap.TryGetValue(cTf, out string mapped) ? mapped : tTf.name;
                    boneMaps.Add((tTf, cTf, hName, tTf.localPosition, tTf.localRotation, cTf.localPosition));
                }

                foreach (AnimationClip srcClip in glbClips)
                {
                    float duration = Mathf.Max(0.1f, srcClip.length);
                    bool loop =
                        string.Equals(srcClip.name, "Seated_Idle_Breathe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(srcClip.name, "Seated_Typing_CAD", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(srcClip.name, "Seated_Chat_Listen", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(srcClip.name, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase) ||
                        srcClip.name.StartsWith("Dance_", StringComparison.OrdinalIgnoreCase);

                    const float fps = 30f;
                    int sampleCount = Math.Max(2, Mathf.RoundToInt(duration * fps) + 1);
                    float[] times = new float[sampleCount];
                    for (int k = 0; k < sampleCount; k++)
                    {
                        times[k] = duration * k / (sampleCount - 1f);
                    }

                    int boneCount = boneMaps.Count;
                    Quaternion invTempRootRot = Quaternion.Inverse(tempGo.transform.rotation);
                    var rotArrays = new Quaternion[boneCount][];
                    var charRotArrays = new Quaternion[boneCount][];
                    var posArrays = new Vector3[boneCount][];
                    var rotChanged = new bool[boneCount];
                    var posChanged = new bool[boneCount];
                    for (int b = 0; b < boneCount; b++)
                    {
                        rotArrays[b] = new Quaternion[sampleCount];
                        charRotArrays[b] = new Quaternion[sampleCount];
                        posArrays[b] = new Vector3[sampleCount];
                    }

                    for (int k = 0; k < sampleCount; k++)
                    {
                        for (int b = 0; b < boneCount; b++)
                        {
                            boneMaps[b].tempTf.localPosition = boneMaps[b].tempRestPos;
                            boneMaps[b].tempTf.localRotation = boneMaps[b].tempRestRot;
                        }
                        srcClip.SampleAnimation(tempGo, times[k]);

                        for (int b = 0; b < boneCount; b++)
                        {
                            Quaternion q = boneMaps[b].tempTf.localRotation;
                            if (k > 0 && Quaternion.Dot(rotArrays[b][k - 1], q) < 0f)
                            {
                                q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                            }
                            rotArrays[b][k] = q;
                            Quaternion qc = invTempRootRot * boneMaps[b].tempTf.rotation;
                            if (k > 0 && Quaternion.Dot(charRotArrays[b][k - 1], qc) < 0f)
                            {
                                qc = new Quaternion(-qc.x, -qc.y, -qc.z, -qc.w);
                            }
                            charRotArrays[b][k] = qc;
                            if (Quaternion.Angle(q, boneMaps[b].tempRestRot) > 0.05f) rotChanged[b] = true;

                            bool isHips = string.Equals(boneMaps[b].humanoidName, "hips", StringComparison.OrdinalIgnoreCase);
                            if (isHips)
                            {
                                Vector3 delta = boneMaps[b].tempTf.localPosition - boneMaps[b].tempRestPos;
                                posArrays[b][k] = boneMaps[b].charRestPos + delta;
                                if (delta.sqrMagnitude > 1e-6f) posChanged[b] = true;
                            }
                        }
                    }

                    var clipData = new MiyukiUnityBridge.GestureClipData
                    {
                        name = srcClip.name,
                        duration = duration,
                        loop = loop,
                        includesLowerBodyPose = true
                    };

                    var unityClip = new AnimationClip { name = srcClip.name, frameRate = fps };
                    if (loop)
                    {
                        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(unityClip);
                        settings.loopTime = true;
                        AnimationUtility.SetAnimationClipSettings(unityClip, settings);
                    }

                    bool isLongDanceClip = srcClip.name.StartsWith("Dance_", StringComparison.OrdinalIgnoreCase) && duration > 10f;
                    for (int b = 0; b < boneCount; b++)
                    {
                        if (!rotChanged[b] && !posChanged[b]) continue;
                        bool isFinger = IsFingerBoneName(boneMaps[b].tempTf.name);

                        float[] trTimes = times;
                        Quaternion[] trRots = rotArrays[b];
                        Quaternion[] trCharRots = charRotArrays[b];
                        Vector3[] trPos = posChanged[b] ? posArrays[b] : null;
                        if (isLongDanceClip && isFinger && !posChanged[b] && sampleCount > 12)
                        {
                            DownsampleRotationTrack(times, rotArrays[b], charRotArrays[b], 5, out trTimes, out trRots, out trCharRots);
                        }

                        var tr = new MiyukiUnityBridge.BonePoseTrack
                        {
                            humanoidBone = boneMaps[b].humanoidName,
                            boneTransform = boneMaps[b].charTf,
                            times = trTimes,
                            rotations = trRots,
                            characterRotations = trCharRots,
                            localPositions = trPos
                        };
                        clipData.tracks.Add(tr);

                        string relPath = AnimationUtility.CalculateTransformPath(boneMaps[b].charTf, characterRoot.transform);
                        List<int> rotKeys = isLongDanceClip
                            ? SelectReducedRotationIndices(trTimes, trRots, isFinger ? 1.5f : 0.35f)
                            : null;
                        var cx = new AnimationCurve();
                        var cy = new AnimationCurve();
                        var cz = new AnimationCurve();
                        var cw = new AnimationCurve();
                        int rotKeyCount = rotKeys != null ? rotKeys.Count : trTimes.Length;
                        for (int ki = 0; ki < rotKeyCount; ki++)
                        {
                            int k = rotKeys != null ? rotKeys[ki] : ki;
                            Quaternion q = trRots[k];
                            cx.AddKey(trTimes[k], q.x);
                            cy.AddKey(trTimes[k], q.y);
                            cz.AddKey(trTimes[k], q.z);
                            cw.AddKey(trTimes[k], q.w);
                        }
                        unityClip.SetCurve(relPath, typeof(Transform), "localRotation.x", cx);
                        unityClip.SetCurve(relPath, typeof(Transform), "localRotation.y", cy);
                        unityClip.SetCurve(relPath, typeof(Transform), "localRotation.z", cz);
                        unityClip.SetCurve(relPath, typeof(Transform), "localRotation.w", cw);

                        if (posChanged[b])
                        {
                            List<int> posKeys = isLongDanceClip
                                ? SelectReducedPositionIndices(times, posArrays[b], 0.0015f)
                                : null;
                            var px = new AnimationCurve();
                            var py = new AnimationCurve();
                            var pz = new AnimationCurve();
                            int posKeyCount = posKeys != null ? posKeys.Count : sampleCount;
                            for (int ki = 0; ki < posKeyCount; ki++)
                            {
                                int k = posKeys != null ? posKeys[ki] : ki;
                                Vector3 p = posArrays[b][k];
                                px.AddKey(times[k], p.x);
                                py.AddKey(times[k], p.y);
                                pz.AddKey(times[k], p.z);
                            }
                            unityClip.SetCurve(relPath, typeof(Transform), "localPosition.x", px);
                            unityClip.SetCurve(relPath, typeof(Transform), "localPosition.y", py);
                            unityClip.SetCurve(relPath, typeof(Transform), "localPosition.z", pz);
                        }
                    }

                    string animAssetPath = $"{AnimationsDir}/{SanitizeFileName(srcClip.name)}.anim";
                    SaveOrReplaceAsset(unityClip, animAssetPath);
                    AnimationClip savedClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(animAssetPath);

                    results.RemoveAll(c => string.Equals(c?.name, srcClip.name, StringComparison.OrdinalIgnoreCase));
                    results.Add(clipData);
                    if (savedClip != null) unityClips[srcClip.name] = savedClip;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempGo);
            }
        }

        private static bool IsFingerBoneName(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return false;
            return boneName.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Little", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void DownsampleRotationTrack(
            float[] srcTimes,
            Quaternion[] srcRots,
            Quaternion[] srcCharRots,
            int step,
            out float[] dstTimes,
            out Quaternion[] dstRots,
            out Quaternion[] dstCharRots)
        {
            int n = srcTimes.Length;
            int stride = Math.Max(1, step);
            var indices = new List<int>((n / stride) + 2);
            for (int k = 0; k < n - 1; k += stride)
            {
                indices.Add(k);
            }
            if (indices.Count == 0 || indices[indices.Count - 1] != n - 1)
            {
                indices.Add(n - 1);
            }
            int m = indices.Count;
            dstTimes = new float[m];
            dstRots = new Quaternion[m];
            dstCharRots = new Quaternion[m];
            for (int i = 0; i < m; i++)
            {
                int idx = indices[i];
                dstTimes[i] = srcTimes[idx];
                Quaternion q = srcRots[idx];
                if (i > 0 && Quaternion.Dot(dstRots[i - 1], q) < 0f)
                    q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                dstRots[i] = q;

                Quaternion qc = srcCharRots[idx];
                if (i > 0 && Quaternion.Dot(dstCharRots[i - 1], qc) < 0f)
                    qc = new Quaternion(-qc.x, -qc.y, -qc.z, -qc.w);
                dstCharRots[i] = qc;
            }
        }

        private static List<int> SelectReducedRotationIndices(float[] times, Quaternion[] rots, float maxAngleErrorDeg)
        {
            int n = times.Length;
            if (n <= 2)
            {
                var trivial = new List<int>(n);
                for (int i = 0; i < n; i++) trivial.Add(i);
                return trivial;
            }
            var keep = new bool[n];
            keep[0] = true;
            keep[n - 1] = true;
            var stack = new Stack<(int a, int b)>();
            stack.Push((0, n - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                if (b - a <= 1) continue;
                float span = times[b] - times[a];
                float worstErr = -1f;
                int worstIdx = -1;
                for (int k = a + 1; k < b; k++)
                {
                    float u = span > 1e-6f ? (times[k] - times[a]) / span : 0f;
                    Quaternion interp = Quaternion.Slerp(rots[a], rots[b], u);
                    float err = Quaternion.Angle(interp, rots[k]);
                    if (err > worstErr)
                    {
                        worstErr = err;
                        worstIdx = k;
                    }
                }
                if (worstIdx > a && worstErr > maxAngleErrorDeg)
                {
                    keep[worstIdx] = true;
                    stack.Push((a, worstIdx));
                    stack.Push((worstIdx, b));
                }
            }
            var result = new List<int>(n / 3);
            for (int i = 0; i < n; i++)
            {
                if (keep[i]) result.Add(i);
            }
            return result;
        }

        private static List<int> SelectReducedPositionIndices(float[] times, Vector3[] pos, float maxPosErrorMeters)
        {
            int n = times.Length;
            if (n <= 2)
            {
                var trivial = new List<int>(n);
                for (int i = 0; i < n; i++) trivial.Add(i);
                return trivial;
            }
            var keep = new bool[n];
            keep[0] = true;
            keep[n - 1] = true;
            float maxErrSq = maxPosErrorMeters * maxPosErrorMeters;
            var stack = new Stack<(int a, int b)>();
            stack.Push((0, n - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                if (b - a <= 1) continue;
                float span = times[b] - times[a];
                float worstErrSq = -1f;
                int worstIdx = -1;
                for (int k = a + 1; k < b; k++)
                {
                    float u = span > 1e-6f ? (times[k] - times[a]) / span : 0f;
                    Vector3 interp = Vector3.Lerp(pos[a], pos[b], u);
                    float errSq = (interp - pos[k]).sqrMagnitude;
                    if (errSq > worstErrSq)
                    {
                        worstErrSq = errSq;
                        worstIdx = k;
                    }
                }
                if (worstIdx > a && worstErrSq > maxErrSq)
                {
                    keep[worstIdx] = true;
                    stack.Push((a, worstIdx));
                    stack.Push((worstIdx, b));
                }
            }
            var result = new List<int>(n / 3);
            for (int i = 0; i < n; i++)
            {
                if (keep[i]) result.Add(i);
            }
            return result;
        }

        private static Dictionary<Transform, string> BuildReverseHumanoidMap(Animator animator)
        {
            var map = new Dictionary<Transform, string>();
            if (animator == null || !animator.isHuman) return map;
            foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (hb == HumanBodyBones.LastBone) continue;
                Transform tf = animator.GetBoneTransform(hb);
                if (tf == null || map.ContainsKey(tf)) continue;
                string vrmName = hb switch
                {
                    HumanBodyBones.LeftThumbProximal => "leftThumbMetacarpal",
                    HumanBodyBones.LeftThumbIntermediate => "leftThumbProximal",
                    HumanBodyBones.RightThumbProximal => "rightThumbMetacarpal",
                    HumanBodyBones.RightThumbIntermediate => "rightThumbProximal",
                    _ => char.ToLowerInvariant(hb.ToString()[0]) + hb.ToString().Substring(1)
                };
                map[tf] = vrmName;
            }
            return map;
        }

        private static void EvaluateProceduralGestureFrame(
            string gestureName,
            float t,
            float progress,
            int frameIdx,
            Dictionary<string, Vector3[]> angles)
        {
            void SetAngle(string bone, Vector3 targetRad)
            {
                if (angles.TryGetValue(bone, out Vector3[] arr))
                {
                    arr[frameIdx] = targetRad;
                }
            }

            void BlendAngle(string bone, Vector3 baseRad, Vector3 targetRad, float weight)
            {
                if (angles.TryGetValue(bone, out Vector3[] arr))
                {
                    arr[frameIdx] = Vector3.Lerp(baseRad, targetRad, weight);
                }
            }

            void BlendFingerCurl(bool isRightHand, string fingerName, float curlRad, float spreadYRad, float weight, bool fromZero = false)
            {
                string sidePrefix = isRightHand ? "right" : "left";
                float sign = isRightHand ? 1f : -1f;
                string[] segs = fingerName == "Thumb"
                    ? new[] { "Metacarpal", "Proximal", "Distal" }
                    : new[] { "Proximal", "Intermediate", "Distal" };

                for (int s = 0; s < segs.Length; s++)
                {
                    string bName = $"{sidePrefix}{fingerName}{segs[s]}";
                    float z = curlRad * (s == 0 ? 0.45f : 0.35f) * sign;
                    float y = (s == 0 ? spreadYRad * sign : 0f);
                    Vector3 target = new Vector3(0f, y, z);
                    if (angles.TryGetValue(bName, out Vector3[] arr))
                    {
                        arr[frameIdx] = fromZero
                            ? Vector3.Lerp(Vector3.zero, target, weight)
                            : Vector3.Lerp(arr[frameIdx], target, weight);
                    }
                }
            }

            // Graceful HSR/ZZZ Hybrid contrapposto Idle base carriage + asymmetric breathing & cascading finger curl
            float w1 = (2f * Mathf.PI) / 8.0f;
            float w2 = w1 * 2f;
            float w3 = w1 * 3f;
            float breathSin = 0.72f * Mathf.Sin(t * w2) + 0.28f * Mathf.Sin(t * w3 + 0.6f);
            float breathLag1 = 0.72f * Mathf.Sin((t - 0.08f) * w2) + 0.28f * Mathf.Sin((t - 0.08f) * w3 + 0.6f);
            float breathLag2 = 0.72f * Mathf.Sin((t - 0.16f) * w2) + 0.28f * Mathf.Sin((t - 0.16f) * w3 + 0.6f);
            float weightShift = Mathf.Sin(t * w1);
            float weightLag = Mathf.Sin((t - 0.12f) * w1);
            float fingerBreath = breathLag2 * 0.025f;

            Vector3 idleHips = new Vector3(0.005f * breathSin + 0.006f, 0.015f + weightShift * 0.009f, -0.060f - weightShift * 0.006f);
            Vector3 idleSpine = new Vector3(breathSin * 0.011f, -0.010f + weightLag * 0.009f, 0.030f - weightLag * 0.007f);
            Vector3 idleChest = new Vector3(breathLag1 * 0.020f, -0.005f, 0.022f - weightLag * 0.005f);
            Vector3 idleUpperChest = new Vector3(breathLag2 * 0.015f, -weightLag * 0.006f, 0.010f);
            Vector3 idleNeck = new Vector3(-breathLag2 * 0.006f, weightLag * 0.008f, 0.008f);
            Vector3 idleHead = new Vector3(-breathLag2 * 0.008f, Mathf.Sin(t * w2) * 0.036f, 0.014f + Mathf.Cos(t * w2) * 0.018f);
            Vector3 idleLeftShoulder = new Vector3(0f, 0.012f, -0.030f + breathLag1 * 0.010f);
            Vector3 idleRightShoulder = new Vector3(0f, -0.012f, 0.052f - breathLag1 * 0.010f);
            // Anatomical elbow flexion in Populator sign convention (-rad.y): leftLowerArm.y < 0 bends forward; rightLowerArm.y > 0 bends forward!
            Vector3 idleLeftUpper = new Vector3(-0.02f, -0.04f, -1.27f + breathLag1 * 0.018f);
            Vector3 idleLeftLower = new Vector3(-0.03f, -0.22f - breathLag2 * 0.014f, -0.03f);
            Vector3 idleLeftHand = new Vector3(0.02f, -0.04f, -0.05f + breathLag2 * 0.015f);
            Vector3 idleRightUpper = new Vector3(0.01f, 0.04f, 1.28f - breathLag1 * 0.018f);
            Vector3 idleRightLower = new Vector3(-0.03f, 0.18f + breathLag2 * 0.014f, 0.03f);
            Vector3 idleRightHand = new Vector3(0.02f, 0.04f, 0.05f - breathLag2 * 0.015f);
            Vector3 idleLeftUpperLeg = new Vector3(-0.025f, 0.035f, -0.045f);
            Vector3 idleLeftLowerLeg = new Vector3(0.045f, 0f, 0f);
            Vector3 idleLeftFoot = new Vector3(-0.020f, 0.030f, 0.045f);
            Vector3 idleRightUpperLeg = new Vector3(-0.105f, -0.065f, -0.055f);
            Vector3 idleRightLowerLeg = new Vector3(0.105f + breathLag1 * 0.006f, 0f, 0f);
            Vector3 idleRightFoot = new Vector3(-0.035f, -0.060f, 0.055f);

            SetAngle("hips", idleHips);
            SetAngle("spine", idleSpine);
            SetAngle("chest", idleChest);
            SetAngle("upperChest", idleUpperChest);
            SetAngle("neck", idleNeck);
            SetAngle("head", idleHead);
            SetAngle("leftUpperLeg", idleLeftUpperLeg);
            SetAngle("leftLowerLeg", idleLeftLowerLeg);
            SetAngle("leftFoot", idleLeftFoot);
            SetAngle("rightUpperLeg", idleRightUpperLeg);
            SetAngle("rightLowerLeg", idleRightLowerLeg);
            SetAngle("rightFoot", idleRightFoot);
            SetAngle("leftShoulder", idleLeftShoulder);
            SetAngle("rightShoulder", idleRightShoulder);
            SetAngle("leftUpperArm", idleLeftUpper);
            SetAngle("leftLowerArm", idleLeftLower);
            SetAngle("leftHand", idleLeftHand);
            SetAngle("rightUpperArm", idleRightUpper);
            SetAngle("rightLowerArm", idleRightLower);
            SetAngle("rightHand", idleRightHand);

            // Graceful cascading base finger curl on BOTH hands (all 30 finger bones)
            for (int side = 0; side < 2; side++)
            {
                bool isRight = side == 1;
                float sidePhase = isRight ? 0.8f : 0.0f;
                float r1 = Mathf.Sin(t * w2 + sidePhase) * 0.018f;
                float r2 = Mathf.Sin(t * w2 + sidePhase - 0.55f) * 0.018f;
                float r3 = Mathf.Sin(t * w2 + sidePhase - 1.10f) * 0.018f;
                float r4 = Mathf.Sin(t * w2 + sidePhase - 1.65f) * 0.018f;
                BlendFingerCurl(isRight, "Thumb", 0.22f + fingerBreath * 0.5f, 0.08f, 1f, fromZero: true);
                BlendFingerCurl(isRight, "Index", 0.26f + fingerBreath + r1, 0f, 1f, fromZero: true);
                BlendFingerCurl(isRight, "Middle", 0.36f + fingerBreath + r2, 0f, 1f, fromZero: true);
                BlendFingerCurl(isRight, "Ring", 0.46f + fingerBreath + r3, 0f, 1f, fromZero: true);
                BlendFingerCurl(isRight, "Little", 0.56f + fingerBreath + r4, 0f, 1f, fromZero: true);
            }

            float Smootherstep(float x)
            {
                float c = Mathf.Clamp01(x);
                return c * c * c * (c * (c * 6f - 15f) + 10f);
            }

            float SmoothEnv(float pVal, float riseA, float riseB, float fallA, float fallB)
            {
                float r = riseB > riseA ? Smootherstep((pVal - riseA) / (riseB - riseA)) : (pVal >= riseB ? 1f : 0f);
                float f = fallB > fallA ? (1f - Smootherstep((pVal - fallA) / (fallB - fallA))) : (pVal >= fallB ? 0f : 1f);
                return r * f;
            }

            float PulseBell(float pVal, float center, float halfWidth)
            {
                float d = Mathf.Abs(pVal - center) / Mathf.Max(1e-4f, halfWidth);
                if (d >= 1f) return 0f;
                float c = 1f - d;
                return c * c * (3f - 2f * c);
            }

            float clampedP = Mathf.Clamp01(progress);
            float env = SmoothEnv(clampedP, 0.06f, 0.26f, 0.72f, 0.94f);
            float envLag1 = SmoothEnv(clampedP, 0.09f, 0.29f, 0.74f, 0.96f);
            float envLag2 = SmoothEnv(clampedP, 0.12f, 0.32f, 0.76f, 0.98f);
            float antic = PulseBell(clampedP, 0.07f, 0.07f);
            float settle = PulseBell(clampedP, 0.91f, 0.08f);

            switch (gestureName)
            {
                case "Wave":
                    {
                        float wavePhase = t * 6.8f;
                        float forearmOsc = Mathf.Sin(wavePhase);
                        float wristLagOsc = Mathf.Sin(wavePhase - 0.58f);
                        float fingerLagOsc = Mathf.Sin(wavePhase - 0.98f);

                        // Contrapposto hip/spine shift + anticipation dip + settle cushion
                        BlendAngle("hips", idleHips, new Vector3(0.01f, -0.055f, 0.038f), env);
                        BlendAngle("spine", idleSpine, new Vector3(-0.025f + antic * 0.03f, 0.055f, -0.032f - forearmOsc * 0.012f), env);
                        BlendAngle("chest", idleChest, new Vector3(-0.020f + antic * 0.02f, 0.048f, -0.024f - forearmOsc * 0.010f), envLag1);
                        BlendAngle("upperChest", idleUpperChest, new Vector3(-0.012f, 0.022f, -0.012f), envLag1);
                        BlendAngle("neck", idleNeck, new Vector3(-0.015f, -0.020f, 0.030f), envLag1);
                        BlendAngle("head", idleHead, new Vector3(-0.020f, 0.055f, -0.085f - wristLagOsc * 0.022f), envLag2);

                        // Off-hand waist/skirt poise (anatomical forward elbow flexion: leftLowerArm.y < 0)
                        BlendAngle("leftShoulder", idleLeftShoulder, new Vector3(0f, 0.03f, -0.015f), env);
                        BlendAngle("leftUpperArm", idleLeftUpper, new Vector3(-0.08f, -0.35f, -1.16f), env);
                        BlendAngle("leftLowerArm", idleLeftLower, new Vector3(-0.04f, -0.72f, -0.06f), envLag1);
                        BlendAngle("leftHand", idleLeftHand, new Vector3(0.04f, -0.08f, -0.08f), envLag2);

                        // Right clavicle lift + open airy wave with palm clearly facing camera (+Z)
                        BlendAngle("rightShoulder", idleRightShoulder, new Vector3(0f, -0.055f, -0.110f + antic * 0.07f + settle * 0.035f), Mathf.Clamp01(env + antic * 0.45f));
                        BlendAngle("rightUpperArm", idleRightUpper, new Vector3(-1.35f + forearmOsc * 0.03f, 0.06f, 0.58f + forearmOsc * 0.04f + antic * 0.08f), env);
                        BlendAngle("rightLowerArm", idleRightLower, new Vector3(0.18f, 1.08f, -0.35f + forearmOsc * 0.16f), env);
                        BlendAngle("rightHand", idleRightHand, new Vector3(0.30f, 0.55f + wristLagOsc * 0.14f, 0.08f + wristLagOsc * 0.10f), envLag1);

                        BlendFingerCurl(false, "Index", 0.24f, 0f, env);
                        BlendFingerCurl(false, "Middle", 0.34f, 0f, env);
                        BlendFingerCurl(false, "Ring", 0.46f, 0.02f, env);
                        BlendFingerCurl(false, "Little", 0.56f, 0.04f, env);

                        BlendFingerCurl(true, "Thumb", 0.14f, 0.11f, env);
                        BlendFingerCurl(true, "Index", 0.13f + fingerLagOsc * 0.03f, -0.05f, env);
                        BlendFingerCurl(true, "Middle", 0.17f + fingerLagOsc * 0.035f, 0f, env);
                        BlendFingerCurl(true, "Ring", 0.24f + fingerLagOsc * 0.04f, 0.05f, env);
                        BlendFingerCurl(true, "Little", 0.30f + fingerLagOsc * 0.045f, 0.09f, env);
                        break;
                    }
                case "Peace":
                    {
                        float pop = PulseBell(clampedP, 0.28f, 0.14f);
                        BlendAngle("hips", idleHips, new Vector3(0.01f, -0.062f, 0.042f), env);
                        BlendAngle("spine", idleSpine, new Vector3(-0.022f + antic * 0.028f, 0.062f, -0.038f), env);
                        BlendAngle("chest", idleChest, new Vector3(-0.018f - pop * 0.015f, 0.050f, -0.026f), envLag1);
                        BlendAngle("neck", idleNeck, new Vector3(-0.015f, -0.022f, 0.035f), envLag1);
                        BlendAngle("head", idleHead, new Vector3(-0.018f, 0.045f, -0.118f - pop * 0.025f), envLag2);

                        // Left off-hand hip/skirt poise (anatomical forward elbow flexion)
                        BlendAngle("leftShoulder", idleLeftShoulder, new Vector3(0f, 0.025f, -0.02f), env);
                        BlendAngle("leftUpperArm", idleLeftUpper, new Vector3(-0.06f, -0.32f, -1.15f), env);
                        BlendAngle("leftLowerArm", idleLeftLower, new Vector3(-0.04f, -0.66f, -0.06f), envLag1);
                        BlendAngle("leftHand", idleLeftHand, new Vector3(0.03f, -0.06f, -0.08f), envLag2);

                        // Right clavicle lift + cheek-side peace V clearly facing camera (+Z)
                        BlendAngle("rightShoulder", idleRightShoulder, new Vector3(0f, -0.05f, -0.105f + antic * 0.065f - pop * 0.025f), Mathf.Clamp01(env + antic * 0.4f));
                        BlendAngle("rightUpperArm", idleRightUpper, new Vector3(-1.40f - pop * 0.03f, 0.14f, 0.72f - pop * 0.04f), env);
                        BlendAngle("rightLowerArm", idleRightLower, new Vector3(0.28f, 1.22f, -0.32f + pop * 0.05f), env);
                        BlendAngle("rightHand", idleRightHand, new Vector3(0.36f, 0.45f + pop * 0.06f, 0.08f - settle * 0.04f), envLag1);

                        BlendFingerCurl(true, "Index", 0f, -0.17f, env);
                        BlendFingerCurl(true, "Middle", 0f, 0.17f, env);
                        BlendFingerCurl(true, "Ring", 1.38f, 0f, env);
                        BlendFingerCurl(true, "Little", 1.48f, 0f, env);
                        BlendFingerCurl(true, "Thumb", 0.96f, 0.22f, env);
                        break;
                    }
                case "Nod":
                    {
                        // Asymmetric double-nod (first warm nod deeper, second softer echo) with relaxed thigh-facing arms
                        float nod1 = PulseBell(clampedP, 0.34f, 0.18f) * 0.24f;
                        float nod2 = PulseBell(clampedP, 0.66f, 0.17f) * 0.15f;
                        float nodAngle = nod1 + nod2 - antic * 0.055f;
                        float nodLag = PulseBell(clampedP, 0.38f, 0.19f) * 0.24f + PulseBell(clampedP, 0.70f, 0.18f) * 0.15f;

                        BlendAngle("spine", idleSpine, new Vector3(nodAngle * 0.14f, 0.015f, -0.010f), env);
                        BlendAngle("chest", idleChest, new Vector3(nodAngle * 0.22f, 0.012f, 0f), env);
                        BlendAngle("upperChest", idleUpperChest, new Vector3(nodLag * 0.14f, 0f, 0f), env);
                        BlendAngle("leftShoulder", idleLeftShoulder, new Vector3(0f, 0f, -0.045f), env);
                        BlendAngle("rightShoulder", idleRightShoulder, new Vector3(0f, 0f, 0.045f), env);
                        BlendAngle("leftUpperArm", idleLeftUpper, new Vector3(-0.02f, -0.04f, -1.29f), env);
                        BlendAngle("rightUpperArm", idleRightUpper, new Vector3(0.01f, 0.04f, 1.29f), env);
                        BlendAngle("leftLowerArm", idleLeftLower, new Vector3(-0.02f, -0.20f, -0.02f), env);
                        BlendAngle("rightLowerArm", idleRightLower, new Vector3(-0.02f, 0.20f, 0.02f), env);
                        BlendAngle("leftHand", idleLeftHand, new Vector3(0.02f, -0.03f, -0.06f), env);
                        BlendAngle("rightHand", idleRightHand, new Vector3(0.02f, 0.03f, 0.06f), env);
                        BlendAngle("neck", idleNeck, new Vector3(nodAngle * 0.48f, 0.015f, -0.022f), Mathf.Clamp01(env + antic * 0.6f));
                        BlendAngle("head", idleHead, new Vector3(nodLag * 0.88f - antic * 0.045f, 0.025f, -0.048f), Mathf.Clamp01(env + antic * 0.6f));
                        break;
                    }
                case "Think":
                    {
                        float sway = Mathf.Sin(t * 2.4f);
                        BlendAngle("hips", idleHips, new Vector3(0.01f, 0.048f, -0.032f), env);
                        BlendAngle("spine", idleSpine, new Vector3(0.032f, -0.042f, 0.028f), env);
                        BlendAngle("chest", idleChest, new Vector3(0.026f, -0.032f, 0.020f), envLag1);
                        BlendAngle("neck", idleNeck, new Vector3(0.030f, -0.035f, 0.042f), envLag1);
                        BlendAngle("head", idleHead, new Vector3(0.082f, -0.075f, 0.118f + sway * 0.025f), envLag2);

                        // Left off-hand folded forward gracefully across waist supporting thoughtful pose
                        BlendAngle("leftShoulder", idleLeftShoulder, new Vector3(0f, 0.04f, -0.01f), env);
                        BlendAngle("leftUpperArm", idleLeftUpper, new Vector3(-0.12f, -0.68f, -1.12f), env);
                        BlendAngle("leftLowerArm", idleLeftLower, new Vector3(-0.04f, -1.28f, -0.04f), envLag1);
                        BlendAngle("leftHand", idleLeftHand, new Vector3(0.02f, -0.08f, -0.06f), envLag2);

                        // Right clavicle lift + chin-touch with angled wrist follow-through (clear of eyes!)
                        BlendAngle("rightShoulder", idleRightShoulder, new Vector3(0f, -0.06f, -0.085f + antic * 0.05f), Mathf.Clamp01(env + antic * 0.4f));
                        BlendAngle("rightUpperArm", idleRightUpper, new Vector3(-0.76f, 0.44f, 1.00f), env);
                        BlendAngle("rightLowerArm", idleRightLower, new Vector3(0.04f, 1.84f, 0.04f), env);
                        BlendAngle("rightHand", idleRightHand, new Vector3(-0.10f, 0.14f, 0.10f + sway * 0.035f), envLag1);

                        BlendFingerCurl(true, "Index", 0.04f, 0f, env);
                        BlendFingerCurl(true, "Middle", 1.35f, 0f, env);
                        BlendFingerCurl(true, "Ring", 1.45f, 0f, env);
                        BlendFingerCurl(true, "Little", 1.50f, 0f, env);
                        BlendFingerCurl(true, "Thumb", 0.45f, 0.08f, env);
                        break;
                    }
                case "Bow":
                    {
                        // Staggered spinal cascade (breath-in anticipation lift -> spine -> chest -> neck -> head, head recovers last!)
                        float bSpine = SmoothEnv(clampedP, 0.08f, 0.28f, 0.68f, 0.90f);
                        float bChest = SmoothEnv(clampedP, 0.11f, 0.31f, 0.71f, 0.93f);
                        float bNeck = SmoothEnv(clampedP, 0.14f, 0.34f, 0.74f, 0.95f);
                        float bHead = SmoothEnv(clampedP, 0.16f, 0.36f, 0.76f, 0.97f);

                        // Send more bend through Spine/Chest while counter-lifting Neck/Head so eyes stay visible to camera at peak
                        BlendAngle("hips", idleHips, new Vector3(0.06f - antic * 0.025f, 0f, 0f), Mathf.Clamp01(bSpine + antic * 0.5f));
                        BlendAngle("spine", idleSpine, new Vector3(0.30f - antic * 0.04f, 0f, 0f), Mathf.Clamp01(bSpine + antic * 0.5f));
                        BlendAngle("chest", idleChest, new Vector3(0.28f - antic * 0.03f, 0f, 0f), Mathf.Clamp01(bChest + antic * 0.5f));
                        BlendAngle("upperChest", idleUpperChest, new Vector3(0.08f, 0f, 0f), bChest);
                        BlendAngle("neck", idleNeck, new Vector3(-0.16f, 0f, 0f), bNeck);
                        BlendAngle("head", idleHead, new Vector3(-0.24f, 0f, 0f), bHead);
                        BlendAngle("leftUpperLeg", idleLeftUpperLeg, new Vector3(-0.04f, 0.02f, -0.02f), bSpine);
                        BlendAngle("leftLowerLeg", idleLeftLowerLeg, new Vector3(0.07f, 0f, 0f), bSpine);
                        BlendAngle("leftFoot", idleLeftFoot, new Vector3(-0.03f, 0.02f, 0.02f), bSpine);
                        BlendAngle("rightUpperLeg", idleRightUpperLeg, new Vector3(-0.04f, -0.02f, 0.02f), bSpine);
                        BlendAngle("rightLowerLeg", idleRightLowerLeg, new Vector3(0.07f, 0f, 0f), bSpine);
                        BlendAngle("rightFoot", idleRightFoot, new Vector3(-0.03f, -0.02f, -0.02f), bSpine);

                        // Graceful honor-student folded hands in front of waist (anatomical forward elbow flexion on BOTH arms!)
                        BlendAngle("leftShoulder", idleLeftShoulder, new Vector3(0f, 0.06f, -0.055f), bSpine);
                        BlendAngle("rightShoulder", idleRightShoulder, new Vector3(0f, -0.06f, 0.055f), bSpine);
                        BlendAngle("leftUpperArm", idleLeftUpper, new Vector3(-0.06f, -0.52f, -1.24f), bSpine);
                        BlendAngle("rightUpperArm", idleRightUpper, new Vector3(-0.06f, 0.52f, 1.24f), bSpine);
                        BlendAngle("leftLowerArm", idleLeftLower, new Vector3(-0.04f, -0.82f, -0.04f), bChest);
                        BlendAngle("rightLowerArm", idleRightLower, new Vector3(-0.04f, 0.82f, 0.04f), bChest);
                        BlendAngle("leftHand", idleLeftHand, new Vector3(0.03f, -0.08f, -0.06f), bNeck);
                        BlendAngle("rightHand", idleRightHand, new Vector3(0.03f, 0.08f, 0.06f), bNeck);
                        break;
                    }
                case "Headpat_React":
                    {
                        float nuzzle = Mathf.Sin(t * 6.0f);
                        float nuzzleLag = Mathf.Sin(t * 6.0f - 0.42f);
                        BlendAngle("hips", idleHips, new Vector3(0.01f, -0.025f, 0.022f + nuzzle * 0.012f), env);
                        BlendAngle("spine", idleSpine, new Vector3(0.035f, 0.022f, -0.022f - nuzzle * 0.015f), env);
                        BlendAngle("chest", idleChest, new Vector3(0.028f, 0.018f, -0.018f), envLag1);
                        BlendAngle("neck", idleNeck, new Vector3(0.045f, 0.012f, nuzzle * 0.055f), env);
                        BlendAngle("head", idleHead, new Vector3(0.085f + Mathf.Sin(t * 4.5f) * 0.04f, 0.020f, nuzzleLag * 0.105f), envLag1);

                        // Relaxed natural arms with palms facing thighs (not turned out; anatomical forward elbow flexion!)
                        BlendAngle("leftShoulder", idleLeftShoulder, new Vector3(0f, 0.02f, 0.035f), env);
                        BlendAngle("rightShoulder", idleRightShoulder, new Vector3(0f, -0.02f, -0.035f), env);
                        BlendAngle("leftUpperArm", idleLeftUpper, new Vector3(-0.02f, -0.05f, -1.28f), env);
                        BlendAngle("rightUpperArm", idleRightUpper, new Vector3(0.01f, 0.05f, 1.28f), env);
                        BlendAngle("leftLowerArm", idleLeftLower, new Vector3(-0.03f, -0.24f, -0.03f), envLag1);
                        BlendAngle("rightLowerArm", idleRightLower, new Vector3(-0.03f, 0.22f, 0.03f), envLag1);
                        BlendAngle("leftHand", idleLeftHand, new Vector3(0.02f, -0.04f, -0.06f + nuzzleLag * 0.02f), envLag2);
                        BlendAngle("rightHand", idleRightHand, new Vector3(0.02f, 0.04f, 0.06f - nuzzleLag * 0.02f), envLag2);
                        break;
                    }
            }
        }

        private static void WireClipsIntoAnimatorController(Dictionary<string, AnimationClip> unityClips)
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
            {
                MiyukiAnimatorSetup.BatchSetupAnimator();
                controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            }
            if (controller == null) return;

            for (int l = 0; l < controller.layers.Length; l++)
            {
                var layer = controller.layers[l];
                var sm = layer.stateMachine;
                if (sm == null) continue;

                // Ensure Upper-Body layer (layer 1) also has the gesture states populated if empty
                if (l == 1 && sm.states.Length == 0)
                {
                    AnimatorState idleState = sm.AddState("Idle");
                    sm.defaultState = idleState;
                    foreach (var kvp in unityClips)
                    {
                        if (!string.Equals(kvp.Key, "Idle", StringComparison.OrdinalIgnoreCase))
                        {
                            AnimatorState st = sm.AddState(kvp.Key);
                            var backToIdle = st.AddTransition(idleState);
                            backToIdle.hasExitTime = true;
                            backToIdle.exitTime = 0.90f;
                            backToIdle.duration = 0.25f;
                        }
                    }
                }

                foreach (var kvp in unityClips)
                {
                    bool exists = false;
                    foreach (var cs in sm.states)
                    {
                        if (cs.state != null && string.Equals(cs.state.name, kvp.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists)
                    {
                        sm.AddState(kvp.Key);
                    }
                }

                foreach (var childState in sm.states)
                {
                    if (childState.state != null && unityClips.TryGetValue(childState.state.name, out AnimationClip clip))
                    {
                        childState.state.motion = clip;
                        EditorUtility.SetDirty(childState.state);
                    }
                }
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
        }

        private static Transform ResolveVrmBoneTransform(Transform root, Animator animator, Vrm10Instance vrm, string vrmBoneName)
        {
            if (string.IsNullOrEmpty(vrmBoneName)) return null;

            HumanBodyBones unityBone;
            if (string.Equals(vrmBoneName, "leftThumbMetacarpal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.LeftThumbProximal;
            }
            else if (string.Equals(vrmBoneName, "leftThumbProximal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.LeftThumbIntermediate;
            }
            else if (string.Equals(vrmBoneName, "rightThumbMetacarpal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.RightThumbProximal;
            }
            else if (string.Equals(vrmBoneName, "rightThumbProximal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.RightThumbIntermediate;
            }
            else if (!Enum.TryParse<HumanBodyBones>(vrmBoneName, true, out unityBone))
            {
                return FindDescendantRecursive(root, vrmBoneName);
            }

            if (animator != null && animator.isHuman)
            {
                Transform t = animator.GetBoneTransform(unityBone);
                if (t != null) return t;
            }

            return FindDescendantRecursive(root, vrmBoneName);
        }

        private static void EnhanceRoomMaterials(GameObject roomRoot)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (urpLit == null) return;

            var renderers = roomRoot.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var mr in renderers)
            {
                Material[] srcMats = mr.sharedMaterials;
                if (srcMats == null || srcMats.Length == 0) continue;

                bool changed = false;
                Material[] dstMats = new Material[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    Material src = srcMats[i];
                    if (src == null) continue;

                    string matName = !string.IsNullOrEmpty(src.name) ? src.name : $"RoomMat_{mr.name}_{i}";
                    string matAssetPath = $"{RoomMaterialsDir}/{SanitizeFileName(matName)}.mat";
                    Material cloned = CreateOrReplaceMaterial(matAssetPath, urpLit);
                    cloned.name = matName;

                    Texture mainTex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.mainTexture;
                    Vector2 texScale = mainTex != null
                        ? (src.HasProperty("_BaseMap") ? src.GetTextureScale("_BaseMap") : src.mainTextureScale)
                        : Vector2.one;
                    Vector2 texOffset = mainTex != null
                        ? (src.HasProperty("_BaseMap") ? src.GetTextureOffset("_BaseMap") : src.mainTextureOffset)
                        : Vector2.zero;

                    Color baseCol = src.HasProperty("_BaseColor")
                        ? src.GetColor("_BaseColor")
                        : (src.HasProperty("_Color") ? src.GetColor("_Color") : Color.gray);

                    float metallic = 0.0f;
                    float smoothness = 0.25f;
                    bool isTransparent = baseCol.a < 0.99f || matName.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (matName.IndexOf("Brass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        matName.IndexOf("Gold", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        metallic = 0.82f;
                        smoothness = 0.72f;
                    }
                    else if (matName.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        smoothness = 0.90f;
                        baseCol = new Color(0.55f, 0.80f, 1.0f, 0.22f);
                    }
                    else if (matName.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             matName.IndexOf("Desk", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        smoothness = 0.42f;
                    }
                    else if (matName.IndexOf("Porcelain", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        smoothness = 0.82f;
                    }

                    ConfigureRoomLitMaterial(cloned, baseCol, smoothness, metallic, isTransparent);

                    if (mainTex != null)
                    {
                        if (cloned.HasProperty("_BaseMap"))
                        {
                            cloned.SetTexture("_BaseMap", mainTex);
                            cloned.SetTextureScale("_BaseMap", texScale);
                            cloned.SetTextureOffset("_BaseMap", texOffset);
                        }
                        cloned.mainTexture = mainTex;
                        cloned.mainTextureScale = texScale;
                        cloned.mainTextureOffset = texOffset;
                    }

                    Texture emTex = src.HasProperty("_EmissionMap") ? src.GetTexture("_EmissionMap") : null;
                    bool hasEmissiveProp = src.HasProperty("_EmissionColor") && src.GetColor("_EmissionColor").maxColorComponent > 0.02f;
                    bool isCad = matName.IndexOf("Cad", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 matName.IndexOf("Cyan", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isLampGlow = matName.IndexOf("Lamp_Glow", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isWindowSky = matName.IndexOf("Window_Sky", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (emTex != null || hasEmissiveProp || isCad || isLampGlow || isWindowSky)
                    {
                        cloned.EnableKeyword("_EMISSION");
                        if (emTex != null && cloned.HasProperty("_EmissionMap"))
                        {
                            cloned.SetTexture("_EmissionMap", emTex);
                            cloned.SetTextureScale("_EmissionMap", texScale);
                            cloned.SetTextureOffset("_EmissionMap", texOffset);
                        }
                        if (cloned.HasProperty("_EmissionColor"))
                        {
                            Color emCol = hasEmissiveProp
                                ? src.GetColor("_EmissionColor")
                                : (isCad ? new Color(0.28f, 0.92f, 0.88f, 1f)
                                    : (isLampGlow ? new Color(1.0f, 0.82f, 0.50f, 1f) : new Color(0.68f, 0.72f, 0.88f, 1f)));
                            cloned.SetColor("_EmissionColor", emCol);
                        }
                    }

                    EditorUtility.SetDirty(cloned);
                    dstMats[i] = cloned;
                    changed = true;
                }

                if (changed)
                {
                    mr.sharedMaterials = dstMats;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(mr);
                }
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

        private static GameObject BuildStudioLightingRig()
        {
            var rigRoot = new GameObject("MiyukiStudioRig");
            rigRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var urpSetup = rigRoot.AddComponent<MiyukiUrpSetup>();
            var volume = rigRoot.GetComponent<Volume>();
            if (volume == null) volume = rigRoot.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1.0f;

            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "MiyukiStudioProfile";
            SaveOrReplaceAsset(profile, ProfileAssetPath);
            VolumeProfile savedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfileAssetPath);
            volume.sharedProfile = savedProfile;

            Light keyLight = CreateDirectionalLight(rigRoot.transform, "KeyLight", urpSetup.keyPosition, Vector3.up * 1.2f, urpSetup.keyColor, urpSetup.keyIntensity, shadows: true);
            Light fillLight = CreateDirectionalLight(rigRoot.transform, "FillLight", urpSetup.fillPosition, Vector3.up * 1.2f, urpSetup.fillColor, urpSetup.fillIntensity, shadows: false);
            Light rimLight = CreateDirectionalLight(rigRoot.transform, "RimLight", urpSetup.rimPosition, Vector3.up * 1.4f, urpSetup.rimColor, urpSetup.rimIntensity, shadows: false);

            var so = new SerializedObject(urpSetup);
            so.FindProperty("globalVolume").objectReferenceValue = volume;
            so.FindProperty("profile").objectReferenceValue = savedProfile;
            so.FindProperty("keyLight").objectReferenceValue = keyLight;
            so.FindProperty("fillLight").objectReferenceValue = fillLight;
            so.FindProperty("rimLight").objectReferenceValue = rimLight;
            so.ApplyModifiedPropertiesWithoutUndo();

            urpSetup.ApplyStudioSetup();
            AssetDatabase.SaveAssets();

            return rigRoot;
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
            Material roomBgMat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_Backdrop.mat", roomBgShader);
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
            Material shaftMat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_LightShaft.mat", softQuadShader);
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

            Material lampGlowMat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_LampGlow.mat", softQuadShader);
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

            Material floorGlowMat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_FloorGlow.mat", softQuadShader);
            if (floorGlowMat.HasProperty("_Color")) floorGlowMat.SetColor("_Color", new Color(0.72f, 0.84f, 1.0f, 0.12f));
            if (floorGlowMat.HasProperty("_Mode")) floorGlowMat.SetFloat("_Mode", 0f);
            if (floorGlowMat.HasProperty("_Falloff")) floorGlowMat.SetFloat("_Falloff", 2.1f);
            EditorUtility.SetDirty(floorGlowMat);

            Material contactShadowMat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_ContactShadow.mat", softQuadShader);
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

            Material fgVignetteMat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_FgVignette.mat", softQuadShader);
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

            Material bokehMat = CreateBokehParticleMaterial();
            ParticleSystem roomParticles = CreateAmbientBokehParticles(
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
            Material stageBgMat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_StudioStage_Backdrop.mat", stageBgShader);
            EditorUtility.SetDirty(stageBgMat);

            CreateBackdropQuad(
                studioStageRoot.transform,
                "StageRadialBackdrop",
                new Vector3(0f, 1.15f, -3.40f),
                Quaternion.Euler(0f, 180f, 0f),
                new Vector3(8.60f, 5.40f, 1f),
                stageBgMat);

            Shader stageFloorShader = Shader.Find("JoyfulPascal/AnimeStudioStageFloor") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material stageFloorMat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_StudioStage_Floor.mat", stageFloorShader);
            EditorUtility.SetDirty(stageFloorMat);

            CreateBackdropQuad(
                studioStageRoot.transform,
                "StageReflectiveFloor",
                new Vector3(0f, 0.001f, 0f),
                Quaternion.Euler(90f, 0f, 0f),
                new Vector3(5.0f, 5.0f, 1f),
                stageFloorMat);

            ParticleSystem stageParticles = CreateAmbientBokehParticles(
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
            Material arShadowMat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AR_ShadowCatcher.mat", softQuadShader);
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

            GameObject cozyDeskRoot = BuildCozyStudyDeskStage(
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

        private static void ConfigureMellowArtImporters()
        {
            string mellowArtDir = "Assets/Art/MellowArt";
            if (!Directory.Exists(mellowArtDir)) return;
            foreach (string pngPath in Directory.GetFiles(mellowArtDir, "*.png"))
            {
                string assetPath = pngPath.Replace('\\', '/');
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (imp == null) continue;
                bool isHolo = assetPath.IndexOf("Holo_", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isGi = assetPath.IndexOf("GI_Lightmap_", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isClamp = isHolo || isGi || assetPath.IndexOf("Vista_", StringComparison.OrdinalIgnoreCase) >= 0 || assetPath.IndexOf("Rug", StringComparison.OrdinalIgnoreCase) >= 0;
                bool dirty = false;
                if (!imp.sRGBTexture) { imp.sRGBTexture = true; dirty = true; }
                if (imp.maxTextureSize < 2048) { imp.maxTextureSize = 2048; dirty = true; }
                if (isHolo && !imp.alphaIsTransparency) { imp.alphaIsTransparency = true; dirty = true; }
                if (isHolo && imp.mipmapEnabled) { imp.mipmapEnabled = false; dirty = true; }
                if (isClamp && imp.wrapMode != TextureWrapMode.Clamp) { imp.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                if (isGi && imp.textureCompression != TextureImporterCompression.Uncompressed) { imp.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
                else if (!isGi && imp.textureCompression != TextureImporterCompression.CompressedHQ) { imp.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
                if (dirty) imp.SaveAndReimport();
            }
        }

        private static GameObject BuildCozyStudyDeskStage(
            Transform parent,
            Material bokehMat,
            out Light deskLampLight,
            out Material skylineMat,
            out Material windowGlassMat,
            out Material[] holoMats,
            out ParticleSystem deskParticles)
        {
            deskLampLight = null;
            skylineMat = null;
            windowGlassMat = null;
            var holoList = new List<Material>();

            var cozyRoot = new GameObject("CozyStudyDeskRoot");
            cozyRoot.transform.SetParent(parent, false);

            GameObject deskPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CozyDeskGlbPath);
            if (deskPrefab != null)
            {
                GameObject deskInstance = (GameObject)PrefabUtility.InstantiatePrefab(deskPrefab);
                deskInstance.name = "CozyStudyDesk_3D";
                deskInstance.transform.SetParent(cozyRoot.transform, false);
                deskInstance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                ConvertStageMaterialsToAnimeCelToon(deskInstance, out skylineMat, out windowGlassMat, holoList);

                Transform lampAnchor = FindDescendantRecursive(deskInstance.transform, "DeskLampLightAnchor");
                var lampGo = new GameObject("DeskLampLight");
                lampGo.transform.SetParent(lampAnchor != null ? lampAnchor : deskInstance.transform, false);
                lampGo.transform.localPosition = lampAnchor == null ? new Vector3(0.62f, 1.00f, 0.68f) : Vector3.zero;

                deskLampLight = lampGo.AddComponent<Light>();
                deskLampLight.type = LightType.Spot;
                deskLampLight.color = new Color(1.0f, 0.74f, 0.36f);
                deskLampLight.intensity = 2.40f;
                deskLampLight.range = 2.65f;
                deskLampLight.spotAngle = 96f;
                deskLampLight.innerSpotAngle = 48f;
                deskLampLight.shadows = LightShadows.Soft;
                deskLampLight.shadowStrength = 0.74f;
                deskLampLight.transform.LookAt(new Vector3(0.08f, 0.71f, 0.38f));
                lampGo.AddComponent<UniversalAdditionalLightData>();

                AttachTeacupSteamParticles(deskInstance.transform, bokehMat);
                CreateCozyContactShadowDecals(cozyRoot.transform);
            }

            deskParticles = CreateAmbientBokehParticles(
                cozyRoot.transform,
                "DeskAmbientParticles",
                bokehMat,
                new Vector3(0f, 1.15f, -0.35f),
                new Vector3(2.8f, 1.8f, 1.8f),
                new Color(1.0f, 0.88f, 0.58f, 0.34f),
                new Color(0.45f, 0.94f, 0.88f, 0.24f),
                24, 4.0f, 0.018f, 0.048f);

            holoMats = holoList.ToArray();
            return cozyRoot;
        }

        private static void AttachTeacupSteamParticles(Transform deskInstance, Material bokehMat)
        {
            Transform teacup = FindDescendantRecursive(deskInstance, "Prop_Teacup");
            if (teacup == null) return;

            var steamGo = new GameObject("TeacupSteamParticles");
            steamGo.transform.SetParent(teacup, false);
            steamGo.transform.localPosition = new Vector3(0f, 0.060f, 0f);

            var ps = steamGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.011f, 0.022f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.98f, 0.94f, 0.22f),
                new Color(0.95f, 0.96f, 1.0f, 0.15f));
            main.maxParticles = 32;

            var emission = ps.emission;
            emission.rateOverTime = 11.0f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.022f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.008f, 0.012f);
            vel.y = new ParticleSystem.MinMaxCurve(0.042f, 0.068f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.006f, 0.008f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.018f;
            noise.frequency = 1.4f;

            var sizeLife = ps.sizeOverLifetime;
            sizeLife.enabled = true;
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.45f), new Keyframe(0.55f, 1.15f), new Keyframe(1f, 1.65f)));

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.24f), new GradientAlphaKey(0.55f, 0.70f), new GradientAlphaKey(0f, 1f) });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var psr = ps.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                if (bokehMat != null)
                {
                    Material steamMat = new Material(bokehMat);
                    steamMat.name = "Mat_Teacup_SteamWisp";
                    if (steamMat.HasProperty("_SrcBlend")) steamMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    if (steamMat.HasProperty("_DstBlend")) steamMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    AssetDatabase.CreateAsset(steamMat, CozyDeskMaterialsDir + "/Mat_Teacup_SteamWisp.mat");
                    psr.sharedMaterial = steamMat;
                }
                psr.renderMode = ParticleSystemRenderMode.Billboard;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }
        }

        private static void CreateCozyContactShadowDecals(Transform cozyRoot)
        {
            Shader celShader = Shader.Find("JoyfulPascal/AnimeCelToon");
            if (celShader == null) return;

            Material CreateDecalMat(string matName, float alpha)
            {
                Material m = CreateOrReplaceMaterial($"{CozyDeskMaterialsDir}/{matName}.mat", celShader);
                m.name = matName;
                m.SetFloat("_SoftDecalMode", 1f);
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Cull", 0f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_OutlineWidth", 0f);
                m.SetColor("_BaseColor", new Color(0.04f, 0.05f, 0.09f, alpha));
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = (int)RenderQueue.Transparent - 2;
                EditorUtility.SetDirty(m);
                return m;
            }

            void SpawnShadowQuad(string qName, Vector3 localPos, Vector3 localScale, Material mat)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = qName;
                q.transform.SetParent(cozyRoot, false);
                q.transform.localPosition = localPos;
                q.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                q.transform.localScale = localScale;
                var col = q.GetComponent<Collider>();
                if (col != null) UnityEngine.Object.DestroyImmediate(col);
                var mr = q.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
            }

            SpawnShadowQuad("ForearmShadow_L", new Vector3(0.14f, 0.7165f, 0.36f), new Vector3(0.11f, 0.21f, 1f), CreateDecalMat("Mat_ContactShadow_ForearmL", 0.28f));
            SpawnShadowQuad("ForearmShadow_R", new Vector3(-0.14f, 0.7165f, 0.36f), new Vector3(0.11f, 0.21f, 1f), CreateDecalMat("Mat_ContactShadow_ForearmR", 0.28f));
            SpawnShadowQuad("SaucerContactShadow", new Vector3(0.26f, 0.7158f, 0.35f), new Vector3(0.17f, 0.17f, 1f), CreateDecalMat("Mat_ContactShadow_Saucer", 0.30f));
            SpawnShadowQuad("CoasterContactShadow", new Vector3(0.315f, 0.7158f, 0.54f), new Vector3(0.13f, 0.13f, 1f), CreateDecalMat("Mat_ContactShadow_Coaster", 0.26f));
            SpawnShadowQuad("NotebookContactShadow", new Vector3(0.49f, 0.7138f, 0.65f), new Vector3(0.26f, 0.19f, 1f), CreateDecalMat("Mat_ContactShadow_Notebook", 0.24f));
        }

        private static void ConvertStageMaterialsToAnimeCelToon(
            GameObject stageRoot,
            out Material skylineMat,
            out Material windowGlassMat,
            List<Material> holoMaterials)
        {
            skylineMat = null;
            windowGlassMat = null;
            Shader celShader = Shader.Find("JoyfulPascal/AnimeCelToon");
            if (celShader == null) return;

            Texture2D giDayTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/GI_Lightmap_Day.png");
            Texture2D giSunsetTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/GI_Lightmap_Sunset.png");
            Texture2D giNightTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/GI_Lightmap_Night.png");
            Texture2D holoSubTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/Holo_SubTelemetryAlpha.png");
            Texture2D holoRingTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/Holo_SubRingAlpha.png");

            var matCache = new Dictionary<(Material, bool), Material>();
            MeshRenderer[] renderers = stageRoot.GetComponentsInChildren<MeshRenderer>(true);
            foreach (MeshRenderer mr in renderers)
            {
                if (mr == null) continue;
                Material[] srcMats = mr.sharedMaterials;
                if (srcMats == null || srcMats.Length == 0) continue;

                bool hasGiTile =
                    string.Equals(mr.name, "Room_Architecture", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(mr.name, "Window_FrameAndCurtains", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(mr.name, "Desk_Chair", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(mr.name, "Desk_Body", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(mr.name, "Room_FloorAndRug", StringComparison.OrdinalIgnoreCase);

                var dstMats = new Material[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    Material src = srcMats[i];
                    if (src == null) continue;
                    if (matCache.TryGetValue((src, hasGiTile), out Material cached)) { dstMats[i] = cached; continue; }

                    string matName = !string.IsNullOrEmpty(src.name) ? src.name : $"CozyMat_{mr.name}_{i}";
                    string suffix = hasGiTile ? "_GI" : string.Empty;
                    Material celMat = CreateOrReplaceMaterial($"{CozyDeskMaterialsDir}/{SanitizeFileName(matName + suffix)}.mat", celShader);
                    celMat.name = matName + suffix;

                    Texture mainTex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.mainTexture;
                    Texture bumpTex = src.HasProperty("_BumpMap") ? src.GetTexture("_BumpMap") : null;
                    Color baseCol = src.HasProperty("_BaseColor") ? src.GetColor("_BaseColor") : (src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white);
                    Texture emTex = src.HasProperty("_EmissionMap") ? src.GetTexture("_EmissionMap") : null;
                    Color emCol = src.HasProperty("_EmissionColor") ? src.GetColor("_EmissionColor") : Color.black;

                    string lower = matName.ToLowerInvariant();
                    bool isHoloSub = lower.Contains("holo_subscreen");
                    bool isHoloRing = lower.Contains("holo_subring");
                    bool isHolo = lower.Contains("holo_cad") || lower.Contains("holo_keyboard") || isHoloSub || isHoloRing;
                    bool isCadTerminal = lower.Contains("cadterminal") || lower.Contains("caddock");
                    bool isCone = lower.Contains("emittercone");
                    bool isShaft = lower.Contains("lightshaft");
                    bool isTeaLiquid = lower.Contains("tea_amber");
                    bool isCrystal = lower.Contains("crystal_glass");
                    bool isGlass = lower.Contains("window_glass") || (!isCrystal && !isHolo && lower.Contains("glass"));
                    bool isSky = lower.Contains("skyline");
                    bool isLampGlow = lower.Contains("lamp_warmshade");
                    bool isFairyGlow = lower.Contains("fairylight_glow");
                    bool isCurtain = lower.Contains("curtain");
                    bool isWinFrame = lower.Contains("window_creamframe");
                    bool isWood = lower.Contains("oak") || lower.Contains("floor") || lower.Contains("trim_cream");
                    bool isBrass = lower.Contains("brass");
                    bool isPorcelain = lower.Contains("porcelain");
                    bool isPlush = lower.Contains("plush");
                    bool isFoliage = lower.Contains("foliage") || lower.Contains("rug");

                    if (isHoloSub && holoSubTex != null) mainTex = holoSubTex;
                    if (isHoloRing && holoRingTex != null) mainTex = holoRingTex;

                    bool isTransparent = isHolo || isGlass || isCone || isShaft || isTeaLiquid || isCrystal || baseCol.a < 0.99f;

                    Color resolvedBaseCol = isHolo
                        ? new Color(0.62f, 0.78f, 0.80f, 1f)
                        : (isWinFrame ? new Color(0.82f, 0.80f, 0.78f, 1f) : baseCol);
                    celMat.SetColor("_BaseColor", resolvedBaseCol);
                    if (isGlass) { celMat.SetTexture("_BaseMap", null); celMat.mainTexture = null; }
                    else if (mainTex != null) { celMat.SetTexture("_BaseMap", mainTex); celMat.mainTexture = mainTex; }
                    if (bumpTex != null && !isTransparent && !isSky)
                    {
                        celMat.SetTexture("_BumpMap", bumpTex);
                        celMat.SetFloat("_BumpScale", isPlush ? 0.30f : (isPorcelain ? 0.28f : (isCadTerminal ? 0.36f : 0.34f)));
                    }
                    else
                    {
                        celMat.SetTexture("_BumpMap", null);
                        celMat.SetFloat("_BumpScale", 0f);
                    }
                    celMat.SetFloat("_GlassMode", isGlass ? 1f : 0f);
                    celMat.SetFloat("_HoloGlassMode", isHolo ? 1f : 0f);
                    celMat.SetFloat("_HoloSpinSpeed", isHoloRing ? 0.42f : 0f);
                    celMat.SetFloat("_LightConeMode", (isCone || isShaft) ? 1f : 0f);
                    celMat.SetFloat("_TeaLiquidMode", isTeaLiquid ? 1f : 0f);
                    celMat.SetFloat("_VelvetSheen", (isPlush || isCurtain) ? 0.62f : 0f);

                    if (hasGiTile && !isTransparent && !isSky && giDayTex != null && giSunsetTex != null && giNightTex != null)
                    {
                        celMat.SetFloat("_UseGiLightmap", 1f);
                        celMat.SetTexture("_GiDayMap", giDayTex);
                        celMat.SetTexture("_GiSunsetMap", giSunsetTex);
                        celMat.SetTexture("_GiNightMap", giNightTex);
                    }
                    else
                    {
                        celMat.SetFloat("_UseGiLightmap", 0f);
                    }

                    celMat.SetColor("_ShadeColor", isWood ? new Color(0.62f, 0.50f, 0.44f, 1f)
                        : (isBrass ? new Color(0.66f, 0.50f, 0.28f, 1f)
                        : (isPorcelain ? new Color(0.76f, 0.82f, 0.92f, 1f)
                        : (isPlush ? new Color(0.78f, 0.66f, 0.60f, 1f)
                        : (isCurtain ? new Color(0.56f, 0.62f, 0.78f, 1f)
                        : (isFoliage ? new Color(0.48f, 0.64f, 0.56f, 1f)
                        : (isHolo ? new Color(0.28f, 0.36f, 0.48f, 1f) : new Color(0.64f, 0.68f, 0.80f, 1f))))))));
                    celMat.SetFloat("_CelThreshold", (isSky || isHolo) ? -0.5f : 0.05f);
                    celMat.SetFloat("_CelSmoothness", (isPlush || isPorcelain || isFoliage || isCurtain) ? 0.08f : 0.04f);
                    celMat.SetFloat("_ReceiveShadows", (isSky || isHolo || isCone || isShaft || isFairyGlow) ? 0f : 0.55f);
                    celMat.SetFloat("_SpecIntensity", isWinFrame ? 0.03f : (isCadTerminal ? 0.28f : ((isPorcelain || isBrass || isCrystal) ? 0.54f : (isWood ? 0.14f : 0.08f))));
                    celMat.SetFloat("_SpecSize", isCadTerminal ? 0.95f : ((isPorcelain || isCrystal) ? 0.93f : 0.90f));
                    celMat.SetColor("_RimColor", (isLampGlow || isFairyGlow) ? new Color(1.0f, 0.82f, 0.45f, 1f) : new Color(0.45f, 0.85f, 0.95f, 1f));
                    celMat.SetFloat("_RimIntensity", (isSky || isGlass || isCone || isShaft || isTeaLiquid) ? 0.0f : (isWinFrame ? 0.04f : (isHolo ? 0.38f : (isCrystal ? 0.60f : (isCadTerminal ? 0.24f : 0.22f)))));

                    if (emTex != null) celMat.SetTexture("_EmissionMap", emTex);
                    else if (mainTex != null && (isSky || isHolo)) celMat.SetTexture("_EmissionMap", mainTex);

                    if (isHolo) { celMat.SetColor("_EmissionColor", new Color(0.19f, 0.44f, 0.42f, 1f)); holoMaterials.Add(celMat); }
                    else if (isCone) { celMat.SetColor("_BaseColor", new Color(0.28f, 0.84f, 0.88f, 0.17f)); celMat.SetColor("_EmissionColor", new Color(0.26f, 0.76f, 0.80f, 1f)); }
                    else if (isShaft) { celMat.SetColor("_BaseColor", new Color(1.0f, 0.92f, 0.76f, 0.16f)); celMat.SetColor("_EmissionColor", new Color(1.0f, 0.90f, 0.72f, 1f)); }
                    else if (isLampGlow) { if (mainTex != null) celMat.SetTexture("_EmissionMap", mainTex); celMat.SetColor("_BaseColor", new Color(0.62f, 0.46f, 0.32f, 1f)); celMat.SetColor("_EmissionColor", new Color(0.18f, 0.11f, 0.05f, 1f)); celMat.SetFloat("_RimIntensity", 0.06f); }
                    else if (isFairyGlow) { celMat.SetColor("_EmissionColor", new Color(1.0f, 0.78f, 0.36f, 1f) * 1.9f); }
                    else if (isSky)
                    {
                        Texture2D vistaNight = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/MellowArt/Vista_Night.png");
                        if (vistaNight != null)
                        {
                            celMat.SetTexture("_BaseMap", vistaNight);
                            celMat.mainTexture = vistaNight;
                            celMat.SetTexture("_EmissionMap", vistaNight);
                            if (celMat.HasProperty("_VistaBlendMap")) celMat.SetTexture("_VistaBlendMap", vistaNight);
                            if (celMat.HasProperty("_VistaBlend")) celMat.SetFloat("_VistaBlend", 0f);
                            if (celMat.HasProperty("_SkyGradientMode")) celMat.SetFloat("_SkyGradientMode", 2f);
                            celMat.SetColor("_EmissionColor", Color.white * 0.25f);
                        }
                        else
                        {
                            celMat.SetColor("_EmissionColor", new Color(0.55f, 0.62f, 0.82f, 1f));
                            if (celMat.HasProperty("_SkyGradientMode")) celMat.SetFloat("_SkyGradientMode", 1f);
                        }
                        if (celMat.HasProperty("_SkyStarIntensity")) celMat.SetFloat("_SkyStarIntensity", 1.15f);
                        skylineMat = celMat;
                    }
                    else { celMat.SetColor("_EmissionColor", emCol); }
                    if (isGlass)
                    {
                        windowGlassMat = celMat;
                    }

                    celMat.SetFloat("_OutlineWidth", (isTransparent || isSky || isLampGlow || isFairyGlow) ? 0f : ((isPorcelain || isPlush) ? 0.0010f : (isWood ? 0.0011f : 0.0015f)));
                    celMat.SetColor("_OutlineColor", isWood ? new Color(0.18f, 0.10f, 0.06f, 1f)
                        : (isBrass ? new Color(0.24f, 0.16f, 0.06f, 1f)
                        : (isPlush ? new Color(0.28f, 0.18f, 0.14f, 1f)
                        : (isPorcelain ? new Color(0.24f, 0.28f, 0.38f, 1f) : new Color(0.08f, 0.11f, 0.18f, 1f)))));

                    if (isTransparent)
                    {
                        celMat.SetFloat("_Surface", 1f);
                        celMat.SetFloat("_Cull", isCrystal ? 2f : 0f);
                        celMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                        celMat.SetFloat("_DstBlend", (float)((isCone || isShaft) ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
                        celMat.SetFloat("_ZWrite", 0f);
                        celMat.SetOverrideTag("RenderType", "Transparent");
                        celMat.renderQueue = (int)RenderQueue.Transparent;
                    }
                    else
                    {
                        celMat.SetFloat("_Surface", 0f);
                        celMat.SetFloat("_Cull", isSky ? 0f : 2f);
                        celMat.SetFloat("_SrcBlend", (float)BlendMode.One);
                        celMat.SetFloat("_DstBlend", (float)BlendMode.Zero);
                        celMat.SetFloat("_ZWrite", 1f);
                        celMat.SetOverrideTag("RenderType", "Opaque");
                        celMat.renderQueue = (int)RenderQueue.Geometry;
                    }

                    EditorUtility.SetDirty(celMat);
                    matCache[(src, hasGiTile)] = celMat;
                    dstMats[i] = celMat;
                }
                mr.sharedMaterials = dstMats;
                if (mr.name.IndexOf("Holo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mr.name.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mr.name.IndexOf("Skyline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mr.name.IndexOf("Shaft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mr.name.IndexOf("FairyLight", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                }
                PrefabUtility.RecordPrefabInstancePropertyModifications(mr);
            }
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

        private static Material CreateBokehParticleMaterial()
        {
            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material mat = CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_Bokeh_Particle.mat", particleShader);
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(SoftBokehTexPath);
            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                mat.mainTexture = tex;
            }
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f); // Transparent
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);     // Additive
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static ParticleSystem CreateAmbientBokehParticles(
            Transform parent,
            string name,
            Material mat,
            Vector3 localPos,
            Vector3 boxSize,
            Color colorA,
            Color colorB,
            int maxParticles,
            float rateOverTime,
            float minSize,
            float maxSize)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(5.5f, 9.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.015f, 0.045f);
            main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
            main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);
            main.maxParticles = maxParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;

            var emission = ps.emission;
            emission.rateOverTime = rateOverTime;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = boxSize;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.015f, 0.015f);
            vel.y = new ParticleSystem.MinMaxCurve(0.015f, 0.040f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.005f, 0.005f);

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.25f), new GradientAlphaKey(0.85f, 0.75f), new GradientAlphaKey(0f, 1f) });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);

            var psr = go.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                psr.sharedMaterial = mat;
                psr.renderMode = ParticleSystemRenderMode.Billboard;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            ps.Simulate(2.5f, true, true);
            ps.Pause(true);
            return ps;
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

        private static void WireUnityBridge(
            GameObject characterRoot,
            GameObject backdropRoot,
            GameObject shadowCatcherPlane,
            GameObject rigRoot,
            Camera mainCam,
            List<MiyukiUnityBridge.GestureClipData> gestureClips)
        {
            var bridge = characterRoot.GetComponent<MiyukiUnityBridge>();
            if (bridge == null) return;

            var animator = characterRoot.GetComponent<Animator>();
            var vrmInstance = characterRoot.GetComponent<Vrm10Instance>();
            var ik = characterRoot.GetComponent<MiyukiIkController>();
            var backdropCtrl = backdropRoot != null ? backdropRoot.GetComponent<MiyukiBackdropController>() : null;
            var envDirector = backdropRoot != null ? backdropRoot.GetComponent<MiyukiEnvironmentDirector>() : null;
            var camDirector = characterRoot.GetComponent<MiyukiCameraDirector>() ?? characterRoot.AddComponent<MiyukiCameraDirector>();
            var actController = characterRoot.GetComponent<MiyukiActivityController>() ?? characterRoot.AddComponent<MiyukiActivityController>();
            var wardrobeCtrl = characterRoot.GetComponent<MiyukiWardrobeController>() ?? characterRoot.AddComponent<MiyukiWardrobeController>();
            var danceCtrl = characterRoot.GetComponent<MiyukiDanceController>() ?? characterRoot.AddComponent<MiyukiDanceController>();
            var contactShadow = characterRoot.GetComponent<MiyukiContactShadow>() ?? characterRoot.AddComponent<MiyukiContactShadow>();
            backdropCtrl?.EnsureCrystalHoloStageBuilt();

            SkinnedMeshRenderer[] allSmrs = characterRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer faceSmr = null;
            foreach (var smr in allSmrs)
            {
                if (smr.name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    faceSmr = smr;
                    break;
                }
            }
            if (faceSmr == null && allSmrs.Length > 0) faceSmr = allSmrs[0];

            Volume volume = rigRoot.GetComponent<Volume>();
            var urpSetup = rigRoot.GetComponent<MiyukiUrpSetup>();
            Transform keyTrans = rigRoot.transform.Find("KeyLight");
            Transform fillTrans = rigRoot.transform.Find("FillLight");
            Transform rimTrans = rigRoot.transform.Find("RimLight");
            Light keyL = keyTrans != null ? keyTrans.GetComponent<Light>() : null;
            Light fillL = fillTrans != null ? fillTrans.GetComponent<Light>() : null;
            Light rimL = rimTrans != null ? rimTrans.GetComponent<Light>() : null;

            camDirector.ConfigureReferences(mainCam, volume, urpSetup);
            camDirector.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);

            if (envDirector != null)
            {
                envDirector.ConfigureReferences(urpSetup, backdropCtrl, keyL, fillL, rimL, null, null, null, characterRoot);
                envDirector.ApplyImmediate();
            }

            var actSo = new SerializedObject(actController);
            actSo.FindProperty("bridge").objectReferenceValue = bridge;
            actSo.FindProperty("cameraDirector").objectReferenceValue = camDirector;
            actSo.FindProperty("teacupTransform").objectReferenceValue = backdropRoot != null ? FindDescendantRecursive(backdropRoot.transform, "Prop_Teacup") : null;
            actSo.FindProperty("saucerTransform").objectReferenceValue = backdropRoot != null ? FindDescendantRecursive(backdropRoot.transform, "Prop_Saucer") : null;
            actSo.FindProperty("rightHandBone").objectReferenceValue = ResolveVrmBoneTransform(characterRoot.transform, animator, vrmInstance, "rightHand");
            actSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(actController);

            var wardrobeSo = new SerializedObject(wardrobeCtrl);
            wardrobeSo.FindProperty("bridge").objectReferenceValue = bridge;
            wardrobeSo.FindProperty("avatarRoot").objectReferenceValue = characterRoot;
            wardrobeSo.ApplyModifiedPropertiesWithoutUndo();
            wardrobeCtrl.ApplyWardrobeVisibilityImmediate();
            EditorUtility.SetDirty(wardrobeCtrl);

            var danceSo = new SerializedObject(danceCtrl);
            danceSo.FindProperty("bridge").objectReferenceValue = bridge;
            danceSo.FindProperty("backdropController").objectReferenceValue = backdropCtrl;
            danceSo.FindProperty("cameraDirector").objectReferenceValue = camDirector;
            danceSo.FindProperty("wardrobeController").objectReferenceValue = wardrobeCtrl;
            danceSo.FindProperty("activityController").objectReferenceValue = actController;
            danceSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(danceCtrl);

            var so = new SerializedObject(bridge);
            so.FindProperty("characterAnimator").objectReferenceValue = animator;
            so.FindProperty("characterMesh").objectReferenceValue = faceSmr;
            so.FindProperty("vrmInstance").objectReferenceValue = vrmInstance;
            so.FindProperty("ikController").objectReferenceValue = ik;
            so.FindProperty("mainCamera").objectReferenceValue = mainCam;
            so.FindProperty("studioVolume").objectReferenceValue = volume;
            so.FindProperty("keyLight").objectReferenceValue = keyL;
            so.FindProperty("fillLight").objectReferenceValue = fillL;
            so.FindProperty("rimLight").objectReferenceValue = rimL;
            so.FindProperty("shadowCatcherPlane").objectReferenceValue = shadowCatcherPlane;
            so.FindProperty("studioBackdrop").objectReferenceValue = backdropRoot;
            so.FindProperty("backdropController").objectReferenceValue = backdropCtrl;
            so.FindProperty("environmentDirector").objectReferenceValue = envDirector;
            so.FindProperty("cameraDirector").objectReferenceValue = camDirector;
            so.FindProperty("activityController").objectReferenceValue = actController;
            so.FindProperty("wardrobeController").objectReferenceValue = wardrobeCtrl;
            so.FindProperty("danceController").objectReferenceValue = danceCtrl;
            so.FindProperty("contactShadow").objectReferenceValue = contactShadow;
            so.FindProperty("currentBackdropPreset").stringValue = backdropCtrl != null ? backdropCtrl.ActivePresetId : "Cozy Study Desk";

            SerializedProperty meshesProp = so.FindProperty("characterMeshes");
            meshesProp.arraySize = allSmrs.Length;
            for (int i = 0; i < allSmrs.Length; i++)
            {
                meshesProp.GetArrayElementAtIndex(i).objectReferenceValue = allSmrs[i];
            }

            SerializedProperty clipsProp = so.FindProperty("gestureClips");
            clipsProp.arraySize = gestureClips.Count;
            for (int c = 0; c < gestureClips.Count; c++)
            {
                var srcClip = gestureClips[c];
                var clipEl = clipsProp.GetArrayElementAtIndex(c);
                clipEl.FindPropertyRelative("name").stringValue = srcClip.name;
                clipEl.FindPropertyRelative("duration").floatValue = srcClip.duration;
                clipEl.FindPropertyRelative("loop").boolValue = srcClip.loop;
                clipEl.FindPropertyRelative("includesLowerBodyPose").boolValue = srcClip.includesLowerBodyPose;

                var tracksProp = clipEl.FindPropertyRelative("tracks");
                tracksProp.arraySize = srcClip.tracks.Count;
                for (int t = 0; t < srcClip.tracks.Count; t++)
                {
                    var srcTrack = srcClip.tracks[t];
                    var trackEl = tracksProp.GetArrayElementAtIndex(t);
                    trackEl.FindPropertyRelative("humanoidBone").stringValue = srcTrack.humanoidBone;
                    trackEl.FindPropertyRelative("boneTransform").objectReferenceValue = srcTrack.boneTransform;

                    var timesProp = trackEl.FindPropertyRelative("times");
                    timesProp.arraySize = srcTrack.times.Length;
                    for (int k = 0; k < srcTrack.times.Length; k++)
                    {
                        timesProp.GetArrayElementAtIndex(k).floatValue = srcTrack.times[k];
                    }

                    var rotsProp = trackEl.FindPropertyRelative("rotations");
                    rotsProp.arraySize = srcTrack.rotations.Length;
                    for (int k = 0; k < srcTrack.rotations.Length; k++)
                    {
                        rotsProp.GetArrayElementAtIndex(k).quaternionValue = srcTrack.rotations[k];
                    }

                    var charRotsProp = trackEl.FindPropertyRelative("characterRotations");
                    if (charRotsProp != null && srcTrack.characterRotations != null)
                    {
                        charRotsProp.arraySize = srcTrack.characterRotations.Length;
                        for (int k = 0; k < srcTrack.characterRotations.Length; k++)
                        {
                            charRotsProp.GetArrayElementAtIndex(k).quaternionValue = srcTrack.characterRotations[k];
                        }
                    }

                    var posProp = trackEl.FindPropertyRelative("localPositions");
                    int posCount = srcTrack.localPositions != null ? srcTrack.localPositions.Length : 0;
                    posProp.arraySize = posCount;
                    for (int k = 0; k < posCount; k++)
                    {
                        posProp.GetArrayElementAtIndex(k).vector3Value = srcTrack.localPositions[k];
                    }
                }
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            bridge.ResolveReferences();
            bridge.CaptureRestPoses();
            EditorUtility.SetDirty(bridge);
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

        private static Light CreateDirectionalLight(Transform parent, string name, Vector3 pos, Vector3 lookAtTarget, Color color, float intensity, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.LookAt(lookAtTarget);

            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            go.AddComponent<UniversalAdditionalLightData>();
            return light;
        }

        private static Transform FindDescendantRecursive(Transform parent, string targetName)
        {
            if (parent == null || string.IsNullOrEmpty(targetName)) return null;
            if (string.Equals(parent.name, targetName, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                var found = FindDescendantRecursive(parent.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static Material CreateOrReplaceMaterial(string assetPath, Shader shader)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existing != null)
            {
                existing.shader = shader;
                return existing;
            }
            var mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, assetPath);
            return mat;
        }

        private static void SaveOrReplaceAsset(UnityEngine.Object asset, string assetPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (existing != null)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }
            AssetDatabase.CreateAsset(asset, assetPath);
        }

        private static void ConfigureRoomLitMaterial(Material mat, Color baseColor, float smoothness, float metallic, bool transparent)
        {
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);

            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (transparent)
            {
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
                mat.SetOverrideTag("RenderType", "Transparent");
            }
            else
            {
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 0f);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 1f);
                mat.renderQueue = (int)RenderQueue.Geometry;
                mat.SetOverrideTag("RenderType", "Opaque");
            }
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Unnamed";
            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' ? c : '_');
            }
            return sb.ToString();
        }
    }
}
#endif
