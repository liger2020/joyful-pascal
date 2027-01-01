#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.Avatar;
using TMPro;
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
using UnityEngine.TextCore.LowLevel;
using JoyfulPascal.Miyuki.Core;
using JoyfulPascal.Miyuki.Core.Editor;

namespace JoyfulPascal.Desktop.Editor
{
    /// <summary>
    /// Populates Assets/Scenes/DesktopCompanion.unity using UniVRM 1.0, URP 17.6.0,
    /// InputSystemUIInputModule, 7 baked skeletal gesture clips, hit colliders for dynamic
    /// overlay click-through, and Player/Graphics settings required by the desktop companion.
    /// </summary>
    public static class DesktopScenePopulator
    {
        private const string VrmPath = "Assets/Models/shiba_miyuki.vrm";
        private const string RoomGlbPath = "Assets/Models/miyuki_studio_room.glb";
        private const string CozyDeskGlbPath = "Assets/Models/miyuki_cozy_study_desk.glb";
        private const string MellowAnimationsGlbPath = "Assets/Models/miyuki_mellow_animations.glb";
        private const string DanceAnimationsGlbPath = "Assets/Models/miyuki_dance_animations.glb";
        private const string AnimationsGlbPath = "Assets/Models/miyuki_animations.glb";
        private const string ControllerPath = "Assets/Models/MiyukiAnimatorController.controller";
        private const string ScenePath = "Assets/Scenes/DesktopCompanion.unity";
        private const string AnimeRoomTexPath = "Assets/Art/AnimeStudyRoom_Backdrop.png";

        private const string GeneratedRoot = "Assets/Models/Generated";
        private const string AnimationsDir = GeneratedRoot + "/Animations";
        private const string CozyDeskMaterialsDir = GeneratedRoot + "/CozyDeskMaterials";
        private const string BackdropMaterialsDir = GeneratedRoot + "/BackdropMaterials";
        private const string SoftBokehTexPath = GeneratedRoot + "/SoftBokeh.png";
        private const string ProfileAssetPath = GeneratedRoot + "/MiyukiStudioProfile.asset";
        private const string MToonVariantCollectionPath = GeneratedRoot + "/MToon10ShaderVariants.shadervariants";
        private const string MToonUrpShaderName = "VRM10/Universal Render Pipeline/MToon10";
        private const string FaceSdfMapPath = "Assets/Resources/Textures/MiyukiFaceSdfMap.png";
        private const string PcRendererPath = "Assets/Settings/PC_Renderer.asset";
        private const string MobileRendererPath = "Assets/Settings/Mobile_Renderer.asset";

        [MenuItem("Miyuki Desktop/Populate DesktopCompanion Scene")]
        public static void PopulateDesktopScene()
        {
            bool saved = PopulateDesktopSceneInternal();
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(saved ? 0 : 1);
            }
        }

        /// <summary>
        /// Builds and saves Assets/Scenes/DesktopCompanion.unity without exiting batchmode,
        /// allowing chained build pipelines such as DesktopPlayerBuilder.BuildWindowsX64().
        /// </summary>
        public static bool PopulateDesktopSceneInternal()
        {
            try
            {
                Debug.Log("[DesktopScenePopulator] Starting DesktopCompanion.unity population...");
                EnsureDirectories();
                ValidateSourceAssets();

                MiyukiScenePopulatorShared.ConfigureImporters();
                EnsureTmpResourcesAndFonts();
                EnforcePlayerAndGraphicsSettings();

                GameObject vrmPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(VrmPath)
                    ?? throw new InvalidOperationException($"UniVRM did not produce a prefab for {VrmPath}.");

                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                var avatarHost = new GameObject("MiyukiAvatarHost");
                avatarHost.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                GameObject characterRoot = (GameObject)PrefabUtility.InstantiatePrefab(vrmPrefab);
                characterRoot.name = "ShibaMiyuki_V9_1";
                characterRoot.transform.SetParent(avatarHost.transform, false);
                characterRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                characterRoot.transform.localScale = Vector3.one;

                ConfigureCharacterComponents(avatarHost, characterRoot);
                List<MiyukiUnityBridgeBase.GestureClipData> gestureClips = MiyukiScenePopulatorShared.ExtractAndWireAnimations(characterRoot, "DesktopScenePopulator");

                Camera mainCam = SetupMainCamera();
                SetupEventSystem();
                GameObject rigRoot = MiyukiScenePopulatorShared.BuildStudioLightingRig<MiyukiUrpSetup>();
                GameObject roomRoot = BuildSwitchableBackdrops(mainCam, out GameObject shadowCatcherPlane);

                MiyukiScenePopulatorShared.WireUnityBridge(avatarHost, characterRoot, roomRoot, shadowCatcherPlane, rigRoot, mainCam, gestureClips);
                MiyukiUnityBridge.ApplyAnimeMToonPolish(characterRoot);

                var desktopRoot = new GameObject("MiyukiDesktopRoot");
                desktopRoot.AddComponent<DesktopCompanionApp>();

                LogVerificationSummary(characterRoot, roomRoot, desktopRoot);

                EditorSceneManager.MarkSceneDirty(scene);
                bool saved = EditorSceneManager.SaveScene(scene, ScenePath);
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
                AssetDatabase.SaveAssets();

                Debug.Log($"[DesktopScenePopulator] Completed! Scene saved={saved}, GestureClips={gestureClips.Count}");
                return saved;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DesktopScenePopulator] Failed: {ex}");
                return false;
            }
        }

        private static void EnsureDirectories()
        {
            string[] dirs = { "Assets/Scenes", GeneratedRoot, AnimationsDir, CozyDeskMaterialsDir, BackdropMaterialsDir };
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i]))
                {
                    Directory.CreateDirectory(dirs[i]);
                }
            }
            MiyukiScenePopulatorShared.EnsureSoftBokehTexture();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static void ValidateSourceAssets()
        {
            if (!File.Exists(VrmPath)) throw new FileNotFoundException($"Missing VRM asset at {VrmPath}");
            if (!File.Exists(AnimationsGlbPath)) throw new FileNotFoundException($"Missing Animations GLB at {AnimationsGlbPath}");
            if (!File.Exists(CozyDeskGlbPath)) throw new FileNotFoundException($"Missing Cozy Study Desk GLB at {CozyDeskGlbPath}");
            if (!File.Exists(MellowAnimationsGlbPath)) throw new FileNotFoundException($"Missing Mellow Animations GLB at {MellowAnimationsGlbPath}");
            if (!File.Exists(DanceAnimationsGlbPath)) throw new FileNotFoundException($"Missing Dance Animations GLB at {DanceAnimationsGlbPath}");
        }

        private static void EnsureTmpResourcesAndFonts()
        {
            if (!File.Exists("Assets/TextMesh Pro/Resources/TMP Settings.asset"))
            {
                string pkgPath = Path.GetFullPath("Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage");
                if (!File.Exists(pkgPath))
                {
                    string[] matches = Directory.GetFiles(Path.GetFullPath("Library/PackageCache"), "TMP Essential Resources.unitypackage", SearchOption.AllDirectories);
                    if (matches.Length > 0) pkgPath = matches[0];
                }
                if (File.Exists(pkgPath))
                {
                    UnityEditor.AssetPackage.Package.Import(pkgPath, interactive: false);
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
            }

            string[] fontPaths =
            {
                "Assets/Fonts/PlusJakartaSans-Regular.ttf",
                "Assets/Fonts/PlusJakartaSans-SemiBold.ttf",
                "Assets/Fonts/PlusJakartaSans-Bold.ttf",
                "Assets/Fonts/NotoSansJP-Regular.otf"
            };
            foreach (string fp in fontPaths)
            {
                if (!File.Exists(fp)) continue;
                AssetDatabase.ImportAsset(fp, ImportAssetOptions.ForceSynchronousImport);
                if (AssetImporter.GetAtPath(fp) is TrueTypeFontImporter ttfImp)
                {
                    bool dirty = false;
                    if (!ttfImp.includeFontData) { ttfImp.includeFontData = true; dirty = true; }
                    if (dirty) ttfImp.SaveAndReimport();
                }
            }

            const string resFontsDir = "Assets/Resources/Fonts";
            if (!Directory.Exists(resFontsDir))
            {
                Directory.CreateDirectory(resFontsDir);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            TMP_FontAsset notoJpSdf = CreateOrLoadDynamicSdfAsset("Assets/Fonts/NotoSansJP-Regular.otf", resFontsDir + "/NotoSansJP-SDF.asset", "NotoSansJP-SDF");
            TMP_FontAsset jakartaSdf = CreateOrLoadDynamicSdfAsset("Assets/Fonts/PlusJakartaSans-SemiBold.ttf", resFontsDir + "/PlusJakartaSans-SDF.asset", "PlusJakartaSans-SDF");
            TMP_FontAsset jakartaBoldSdf = CreateOrLoadDynamicSdfAsset("Assets/Fonts/PlusJakartaSans-Bold.ttf", resFontsDir + "/PlusJakartaSans-Bold-SDF.asset", "PlusJakartaSans-Bold-SDF");

            if (jakartaSdf != null && notoJpSdf != null)
            {
                jakartaSdf.fallbackFontAssetTable ??= new List<TMP_FontAsset>();
                if (!jakartaSdf.fallbackFontAssetTable.Contains(notoJpSdf))
                {
                    jakartaSdf.fallbackFontAssetTable.Add(notoJpSdf);
                    EditorUtility.SetDirty(jakartaSdf);
                }
            }
            if (jakartaBoldSdf != null && notoJpSdf != null)
            {
                jakartaBoldSdf.fallbackFontAssetTable ??= new List<TMP_FontAsset>();
                if (!jakartaBoldSdf.fallbackFontAssetTable.Contains(notoJpSdf))
                {
                    jakartaBoldSdf.fallbackFontAssetTable.Add(notoJpSdf);
                    EditorUtility.SetDirty(jakartaBoldSdf);
                }
            }
            if (jakartaSdf != null && TMP_Settings.GetSettings() != null)
            {
                TMP_Settings.defaultFontAsset = jakartaSdf;
                EditorUtility.SetDirty(TMP_Settings.GetSettings());
            }
            AssetDatabase.SaveAssets();
        }

        private static TMP_FontAsset CreateOrLoadDynamicSdfAsset(string sourceFontPath, string targetAssetPath, string assetName)
        {
            if (!File.Exists(sourceFontPath)) return null;
            Font sourceFont = AssetDatabase.LoadAssetAtPath<Font>(sourceFontPath);
            if (sourceFont == null) return null;

            TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(targetAssetPath);
            if (existing != null && existing.material != null && existing.atlasTexture != null && existing.characterTable.Count > 10)
            {
                existing.isMultiAtlasTexturesEnabled = true;
                return existing;
            }

            if (File.Exists(targetAssetPath))
            {
                AssetDatabase.DeleteAsset(targetAssetPath);
            }

            TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
                sourceFont,
                90,
                9,
                GlyphRenderMode.SDFAA,
                1024,
                1024,
                AtlasPopulationMode.Dynamic,
                enableMultiAtlasSupport: true);
            if (fontAsset == null)
            {
                Debug.LogWarning($"[DesktopScenePopulator] TMP_FontAsset.CreateFontAsset failed for {sourceFontPath}");
                return null;
            }

            fontAsset.name = assetName;
            AssetDatabase.CreateAsset(fontAsset, targetAssetPath);

            // Pre-populate printable ASCII + common symbols into the Dynamic SDF atlas so static & preset materials stay bound to a populated 1024x1024 atlas
            var sb = new StringBuilder(128);
            for (char c = ' '; c <= '~'; c++) sb.Append(c);
            sb.Append("•×♥…—–「」『』、。");
            fontAsset.TryAddCharacters(sb.ToString(), out _);

            if (fontAsset.atlasTextures != null)
            {
                for (int i = 0; i < fontAsset.atlasTextures.Length; i++)
                {
                    Texture2D tex = fontAsset.atlasTextures[i];
                    if (tex != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(tex)))
                    {
                        tex.name = assetName + (i == 0 ? " Atlas" : $" Atlas {i}");
                        AssetDatabase.AddObjectToAsset(tex, fontAsset);
                    }
                }
            }
            if (fontAsset.material != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(fontAsset.material)))
            {
                fontAsset.material.name = assetName + " Material";
                AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            }

            EditorUtility.SetDirty(fontAsset);
            AssetDatabase.SaveAssets();
            return fontAsset;
        }

        public static void EnsureMiyukiRendererFeatures() => MiyukiScenePopulatorShared.EnsureMiyukiRendererFeatures(ensureRpAssetTextures: false);

        public static void EnforcePlayerAndGraphicsSettings()
        {
            PlayerSettings.companyName = "JoyfulPascal";
            PlayerSettings.productName = "MiyukiDesktopCompanion";
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.defaultScreenWidth = 460;
            PlayerSettings.defaultScreenHeight = 640;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.preserveFramebufferAlpha = true;

            PlayerSettings[] psAssets = Resources.FindObjectsOfTypeAll<PlayerSettings>();
            if (psAssets != null && psAssets.Length > 0)
            {
                var psSo = new SerializedObject(psAssets[0]);
                SerializedProperty flipProp = psSo.FindProperty("useFlipModelSwapchain");
                if (flipProp != null) flipProp.boolValue = false;

                SerializedProperty presAlphaProp = psSo.FindProperty("preserveFramebufferAlpha");
                if (presAlphaProp != null) presAlphaProp.boolValue = true;

                SerializedProperty inputProp = psSo.FindProperty("activeInputHandler");
                if (inputProp != null) inputProp.intValue = 2;

                psSo.ApplyModifiedPropertiesWithoutUndo();
            }

            EnsureMToonShaderPreserved();
            EnsureMiyukiRendererFeatures();

            var pcRpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            if (pcRpAsset != null)
            {
                bool rpDirty = false;
                if (!pcRpAsset.supportsCameraOpaqueTexture)
                {
                    pcRpAsset.supportsCameraOpaqueTexture = true;
                    rpDirty = true;
                }
                if (!pcRpAsset.supportsCameraDepthTexture)
                {
                    pcRpAsset.supportsCameraDepthTexture = true;
                    rpDirty = true;
                }
                if (rpDirty) EditorUtility.SetDirty(pcRpAsset);
            }

            var mobileRpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/Mobile_RPAsset.asset");
            if (mobileRpAsset != null && !mobileRpAsset.supportsCameraDepthTexture)
            {
                mobileRpAsset.supportsCameraDepthTexture = true;
                EditorUtility.SetDirty(mobileRpAsset);
            }
        }

        private static void EnsureMToonShaderPreserved()
        {
            Shader mtoonShader = Shader.Find(MToonUrpShaderName) ?? Shader.Find("VRM10/UniversalRenderPipeline/MToon10");
            if (mtoonShader == null)
            {
                Debug.LogWarning($"[DesktopScenePopulator] Could not locate shader '{MToonUrpShaderName}' during GraphicsSettings setup.");
                return;
            }

            Shader bangsShader = Shader.Find("JoyfulPascal/MToon10Bangs");
            Shader browShader = Shader.Find("JoyfulPascal/MToon10BrowThroughBangs");
            Shader aaaFaceShader = Shader.Find("JoyfulPascal/AAAAnimeFace");
            Shader aaaHairShader = Shader.Find("JoyfulPascal/AAAAnimeHair");
            Shader aaaEyeShader = Shader.Find("JoyfulPascal/AAAAnimeEye");
            Shader aaaEyeHighlightShader = Shader.Find("JoyfulPascal/AAAAnimeEyeHighlight");
            Shader aaaMouthShader = Shader.Find("JoyfulPascal/AAAAnimeMouth");
            Shader aaaSheerShader = Shader.Find("JoyfulPascal/AAAAnimeSheer");
            Shader aaaToonShader = Shader.Find("JoyfulPascal/AAAAnimeToon");
            Shader glassLensShader = Shader.Find("JoyfulPascal/MiyukiGlassLens");
            Shader celToonShader = Shader.Find("JoyfulPascal/AnimeCelToon");
            Shader frostedUiShader = Shader.Find("JoyfulPascal/FrostedGlassUI");
            Shader kawaseBlurShader = Shader.Find("JoyfulPascal/MiyukiKawaseBlur");
            Shader overlaySsaaShader = Shader.Find("JoyfulPascal/OverlaySsaaDownsample");
            Shader crystalHoloFloorShader = Shader.Find("JoyfulPascal/CrystalHoloStageFloor");
            Shader studioStageBackdropShader = Shader.Find("JoyfulPascal/AnimeStudioBackdrop") ?? Shader.Find("JoyfulPascal/StudioStageBackdrop");
            Shader contactShadowShader = Shader.Find("JoyfulPascal/ContactShadow");
            Shader pbrSkinSssShader = Shader.Find("JoyfulPascal/SemiRealisticSkinSSS");
            Shader pbrHairAnisoShader = Shader.Find("JoyfulPascal/SemiRealisticHairAniso");
            Shader pbrEyeCorneaShader = Shader.Find("JoyfulPascal/SemiRealisticEyeCornea");
            Shader panoramicSkyboxShader = Shader.Find(AuthoredStageSceneBuilder.PanoramicSkyboxShaderName);
            Shader architecturalStageShader = Shader.Find(AuthoredStageSceneBuilder.ArchitecturalStageShaderName);
            Shader urpLitShader = Shader.Find("Universal Render Pipeline/Lit");
            Shader tmpSdfShader = Shader.Find("TextMeshPro/Distance Field");
            Shader tmpMobileSdfShader = Shader.Find("TextMeshPro/Mobile/Distance Field");

            var svc = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(MToonVariantCollectionPath);
            if (svc == null)
            {
                svc = new ShaderVariantCollection();
                AssetDatabase.CreateAsset(svc, MToonVariantCollectionPath);
            }
            svc.Clear();
            TryAddVariant(svc, mtoonShader, PassType.ScriptableRenderPipeline);
            TryAddVariant(svc, mtoonShader, PassType.ShadowCaster);
            TryAddVariant(svc, mtoonShader, PassType.Normal);
            Shader[] aaaShaders = { aaaFaceShader, aaaHairShader, aaaEyeShader, aaaEyeHighlightShader, aaaMouthShader, aaaSheerShader, aaaToonShader, glassLensShader, bangsShader, browShader };
            foreach (Shader s in aaaShaders)
            {
                if (s != null) TryAddVariant(svc, s, PassType.ScriptableRenderPipeline);
            }
            if (celToonShader != null)
            {
                TryAddVariant(svc, celToonShader, PassType.ScriptableRenderPipeline);
                TryAddVariant(svc, celToonShader, PassType.ShadowCaster);
            }
            if (frostedUiShader != null)
            {
                TryAddVariant(svc, frostedUiShader, PassType.Normal);
            }
            if (kawaseBlurShader != null)
            {
                TryAddVariant(svc, kawaseBlurShader, PassType.ScriptableRenderPipeline);
            }
            if (overlaySsaaShader != null)
            {
                TryAddVariant(svc, overlaySsaaShader, PassType.ScriptableRenderPipeline);
            }
            if (contactShadowShader != null)
            {
                TryAddVariant(svc, contactShadowShader, PassType.ScriptableRenderPipeline);
            }
            Shader[] pbrShaders = { pbrSkinSssShader, pbrHairAnisoShader, pbrEyeCorneaShader, architecturalStageShader, urpLitShader };
            foreach (Shader s in pbrShaders)
            {
                if (s == null) continue;
                TryAddVariant(svc, s, PassType.ScriptableRenderPipeline);
                TryAddVariant(svc, s, PassType.ShadowCaster);
            }
            if (panoramicSkyboxShader != null)
            {
                TryAddVariant(svc, panoramicSkyboxShader, PassType.Normal);
            }
            EditorUtility.SetDirty(svc);

            UnityEngine.Object gsAsset = UnityEngine.Rendering.GraphicsSettings.GetGraphicsSettings();
            if (gsAsset == null) return;

            var gsSo = new SerializedObject(gsAsset);
            SerializedProperty alwaysProp = gsSo.FindProperty("m_AlwaysIncludedShaders");
            if (alwaysProp != null && alwaysProp.isArray)
            {
                Shader[] requiredShaders =
                {
                    mtoonShader, bangsShader, browShader,
                    aaaFaceShader, aaaHairShader, aaaEyeShader, aaaEyeHighlightShader, aaaMouthShader, aaaSheerShader, aaaToonShader, glassLensShader,
                    celToonShader, frostedUiShader, kawaseBlurShader, overlaySsaaShader, crystalHoloFloorShader, studioStageBackdropShader, contactShadowShader,
                    pbrSkinSssShader, pbrHairAnisoShader, pbrEyeCorneaShader, panoramicSkyboxShader, architecturalStageShader, urpLitShader,
                    tmpSdfShader, tmpMobileSdfShader
                };
                foreach (Shader req in requiredShaders)
                {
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

            SerializedProperty preloadedProp = gsSo.FindProperty("m_PreloadedShaders");
            if (preloadedProp != null && preloadedProp.isArray)
            {
                bool svcPresent = false;
                for (int i = 0; i < preloadedProp.arraySize; i++)
                {
                    if (preloadedProp.GetArrayElementAtIndex(i).objectReferenceValue == svc)
                    {
                        svcPresent = true;
                        break;
                    }
                }
                if (!svcPresent)
                {
                    int idx = preloadedProp.arraySize;
                    preloadedProp.InsertArrayElementAtIndex(idx);
                    preloadedProp.GetArrayElementAtIndex(idx).objectReferenceValue = svc;
                }
            }

            gsSo.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void TryAddVariant(ShaderVariantCollection svc, Shader shader, PassType passType)
        {
            try
            {
                svc.Add(new ShaderVariantCollection.ShaderVariant(shader, passType));
            }
            catch (ArgumentException)
            {
                // Ignore pass types not declared by the shader
            }
        }

        private static void ConfigureCharacterComponents(GameObject avatarHost, GameObject characterRoot)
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
            foreach (SkinnedMeshRenderer smr in renderers)
            {
                smr.updateWhenOffscreen = true;
                EditorUtility.SetDirty(smr);
            }

            MiyukiUnityBridge.ApplyAnimeMToonPolish(characterRoot);

            Transform hips = MiyukiScenePopulatorShared.ResolveVrmBoneTransform(characterRoot.transform, animator, vrm, "Hips")
                ?? MiyukiScenePopulatorShared.FindDescendantRecursive(characterRoot.transform, "J_Bip_C_Hips");

            if (hips != null && hips.Find("MiyukiHipCollider") == null)
            {
                var hipColObj = new GameObject("MiyukiHipCollider");
                hipColObj.transform.SetParent(hips, false);
                var sphereCol = hipColObj.AddComponent<SphereCollider>();
                sphereCol.radius = 0.135f;
                sphereCol.center = Vector3.zero;
            }

            Transform head = MiyukiScenePopulatorShared.ResolveVrmBoneTransform(characterRoot.transform, animator, vrm, "Head")
                ?? MiyukiScenePopulatorShared.FindDescendantRecursive(characterRoot.transform, "J_Bip_C_Head")
                ?? characterRoot.transform;

            if (MiyukiScenePopulatorShared.FindDescendantRecursive(characterRoot.transform, "HeadHitCollider") == null)
            {
                var headHit = new GameObject("HeadHitCollider");
                headHit.transform.SetParent(head, false);
                headHit.transform.localPosition = head == characterRoot.transform
                    ? new Vector3(0f, 1.45f, 0f)
                    : new Vector3(0f, 0.08f, 0f);
                var headCol = headHit.AddComponent<SphereCollider>();
                headCol.radius = 0.16f;
                headCol.center = Vector3.zero;
            }

            Transform torso = MiyukiScenePopulatorShared.ResolveVrmBoneTransform(characterRoot.transform, animator, vrm, "UpperChest")
                ?? MiyukiScenePopulatorShared.ResolveVrmBoneTransform(characterRoot.transform, animator, vrm, "Chest")
                ?? MiyukiScenePopulatorShared.FindDescendantRecursive(characterRoot.transform, "J_Bip_C_UpperChest")
                ?? characterRoot.transform;

            if (MiyukiScenePopulatorShared.FindDescendantRecursive(characterRoot.transform, "BodyHitCollider") == null)
            {
                var bodyHit = new GameObject("BodyHitCollider");
                bodyHit.transform.SetParent(torso, false);
                bodyHit.transform.localPosition = torso == characterRoot.transform
                    ? new Vector3(0f, 0.95f, 0f)
                    : Vector3.zero;
                var bodyCol = bodyHit.AddComponent<CapsuleCollider>();
                bodyCol.radius = 0.20f;
                bodyCol.height = 0.75f;
                bodyCol.center = Vector3.zero;
            }

            if (avatarHost.GetComponent<MiyukiIkController>() == null)
            {
                avatarHost.AddComponent<MiyukiIkController>();
            }
            if (avatarHost.GetComponent<MiyukiUnityBridge>() == null)
            {
                avatarHost.AddComponent<MiyukiUnityBridge>();
            }
        }

        private static GameObject BuildSwitchableBackdrops(Camera mainCam, out GameObject shadowCatcherPlane)
        {
            // Keep canonical root name "MiyukiStudioRoom" for backward compatibility with desktop PlayMode tests
            var root = new GameObject("MiyukiStudioRoom");
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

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

            var shaftsGroup = new GameObject("WindowLightShafts");
            shaftsGroup.transform.SetParent(animeRoomRoot.transform, false);
            shaftsGroup.transform.localPosition = new Vector3(0f, 0f, -1.75f);

            Shader softQuadShader = Shader.Find("JoyfulPascal/SoftRadialQuad") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material shaftMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_LightShaft.mat", softQuadShader);
            if (shaftMat.HasProperty("_Color")) shaftMat.SetColor("_Color", new Color(0.76f, 0.88f, 1.0f, 0.11f));
            if (shaftMat.HasProperty("_Mode")) shaftMat.SetFloat("_Mode", 1f);
            if (shaftMat.HasProperty("_ShimmerSpeed")) shaftMat.SetFloat("_ShimmerSpeed", 0.65f);
            EditorUtility.SetDirty(shaftMat);

            CreateBackdropQuad(shaftsGroup.transform, "Shaft_Upper", new Vector3(1.48f, 1.48f, 0f), Quaternion.Euler(0f, 0f, -33f), new Vector3(1.05f, 2.95f, 1f), shaftMat);
            CreateBackdropQuad(shaftsGroup.transform, "Shaft_Lower", new Vector3(1.18f, 1.06f, 0.25f), Quaternion.Euler(0f, 0f, -37f), new Vector3(1.25f, 3.05f, 1f), shaftMat);

            Material lampGlowMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_LampGlow.mat", softQuadShader);
            if (lampGlowMat.HasProperty("_Color")) lampGlowMat.SetColor("_Color", new Color(1.0f, 0.78f, 0.40f, 0.13f));
            if (lampGlowMat.HasProperty("_Mode")) lampGlowMat.SetFloat("_Mode", 0f);
            if (lampGlowMat.HasProperty("_Falloff")) lampGlowMat.SetFloat("_Falloff", 2.4f);
            EditorUtility.SetDirty(lampGlowMat);

            CreateBackdropQuad(shaftsGroup.transform, "LampWarmGlow", new Vector3(-1.82f, 1.06f, 0.10f), Quaternion.Euler(0f, 180f, 0f), new Vector3(1.45f, 1.45f, 1f), lampGlowMat);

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

            CreateBackdropQuad(floorAnchor.transform, "RoomFloorGlow", new Vector3(0f, 0.001f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector3(2.35f, 1.75f, 1f), floorGlowMat);
            CreateBackdropQuad(floorAnchor.transform, "RoomContactShadow", new Vector3(0f, 0.002f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector3(1.05f, 0.78f, 1f), contactShadowMat);

            var fgGroup = new GameObject("ForegroundParallax");
            fgGroup.transform.SetParent(animeRoomRoot.transform, false);
            fgGroup.transform.localPosition = new Vector3(0f, 0f, -0.85f);

            Material fgVignetteMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AnimeRoom_FgVignette.mat", softQuadShader);
            if (fgVignetteMat.HasProperty("_Color")) fgVignetteMat.SetColor("_Color", new Color(0.03f, 0.04f, 0.07f, 0.34f));
            if (fgVignetteMat.HasProperty("_Mode")) fgVignetteMat.SetFloat("_Mode", 0f);
            if (fgVignetteMat.HasProperty("_Falloff")) fgVignetteMat.SetFloat("_Falloff", 1.85f);
            EditorUtility.SetDirty(fgVignetteMat);

            CreateBackdropQuad(fgGroup.transform, "FgDepthFrame_Left", new Vector3(2.55f, 1.15f, 0f), Quaternion.Euler(0f, 180f, 0f), new Vector3(1.80f, 3.60f, 1f), fgVignetteMat);
            CreateBackdropQuad(fgGroup.transform, "FgDepthFrame_Right", new Vector3(-2.55f, 1.15f, 0f), Quaternion.Euler(0f, 180f, 0f), new Vector3(1.80f, 3.60f, 1f), fgVignetteMat);

            Material bokehMat = MiyukiScenePopulatorShared.CreateBokehParticleMaterial();
            ParticleSystem roomParticles = MiyukiScenePopulatorShared.CreateAmbientBokehParticles(
                fgGroup.transform,
                "WarmBokehParticles",
                bokehMat,
                new Vector3(0f, 1.15f, 0f),
                new Vector3(3.4f, 2.0f, 1.4f),
                new Color(1.0f, 0.86f, 0.56f, 0.38f),
                new Color(0.75f, 0.88f, 1.0f, 0.28f),
                28, 4.5f, 0.025f, 0.065f);

            var studioStageRoot = new GameObject("StudioStageRoot");
            studioStageRoot.transform.SetParent(root.transform, false);

            Shader stageBgShader = Shader.Find("JoyfulPascal/AnimeStudioBackdrop") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material stageBgMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_StudioStage_Backdrop.mat", stageBgShader);
            EditorUtility.SetDirty(stageBgMat);

            CreateBackdropQuad(studioStageRoot.transform, "StageRadialBackdrop", new Vector3(0f, 1.15f, -3.40f), Quaternion.Euler(0f, 180f, 0f), new Vector3(8.60f, 5.40f, 1f), stageBgMat);

            Shader stageFloorShader = Shader.Find("JoyfulPascal/AnimeStudioStageFloor") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material stageFloorMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_StudioStage_Floor.mat", stageFloorShader);
            EditorUtility.SetDirty(stageFloorMat);

            CreateBackdropQuad(studioStageRoot.transform, "StageReflectiveFloor", new Vector3(0f, 0.001f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector3(5.0f, 5.0f, 1f), stageFloorMat);

            ParticleSystem stageParticles = MiyukiScenePopulatorShared.CreateAmbientBokehParticles(
                studioStageRoot.transform,
                "StageAmbientParticles",
                bokehMat,
                new Vector3(0f, 1.10f, -0.55f),
                new Vector3(3.0f, 2.0f, 1.4f),
                new Color(0.431f, 0.906f, 0.718f, 0.34f),
                new Color(0.576f, 0.773f, 0.992f, 0.26f),
                30, 5.0f, 0.018f, 0.048f);

            Material arShadowMat = MiyukiScenePopulatorShared.CreateOrReplaceMaterial(BackdropMaterialsDir + "/Mat_AR_ShadowCatcher.mat", softQuadShader);
            if (arShadowMat.HasProperty("_Color")) arShadowMat.SetColor("_Color", new Color(0.02f, 0.03f, 0.05f, 0.42f));
            if (arShadowMat.HasProperty("_Mode")) arShadowMat.SetFloat("_Mode", 0f);
            if (arShadowMat.HasProperty("_Falloff")) arShadowMat.SetFloat("_Falloff", 2.2f);
            EditorUtility.SetDirty(arShadowMat);

            shadowCatcherPlane = CreateBackdropQuad(root.transform, "ShadowCatcherPlane", new Vector3(0f, 0.001f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector3(1.1f, 0.9f, 1f), arShadowMat);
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

        private static GameObject CreateBackdropQuad(Transform parent, string name, Vector3 localPos, Quaternion localRot, Vector3 localScale, Material mat)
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
            var camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            var cam = camObj.AddComponent<Camera>();
            camObj.AddComponent<AudioListener>();
            var urpCam = camObj.AddComponent<UniversalAdditionalCameraData>();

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
            urpCam.renderPostProcessing = true;
            urpCam.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            urpCam.antialiasingQuality = AntialiasingQuality.High;

            return cam;
        }

        private static void SetupEventSystem()
        {
            var eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            var inputModule = eventSystemGo.AddComponent<InputSystemUIInputModule>();
            inputModule.AssignDefaultActions();
        }

        private static void LogVerificationSummary(GameObject characterRoot, GameObject roomRoot, GameObject desktopRoot)
        {
            var anim = characterRoot.GetComponent<Animator>();
            var vrm = characterRoot.GetComponent<Vrm10Instance>();
            SkinnedMeshRenderer[] smrs = characterRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);

            int mtoonCount = 0;
            int totalBones = 0;
            foreach (SkinnedMeshRenderer smr in smrs)
            {
                totalBones = Math.Max(totalBones, smr.bones != null ? smr.bones.Length : 0);
                foreach (Material mat in smr.sharedMaterials)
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
            bool hasAppRoot = desktopRoot != null && desktopRoot.GetComponent<DesktopCompanionApp>() != null;

            Debug.Log($"[DesktopScenePopulator] VERIFY: Vrm10Instance={vrm != null}, Animator.isHuman={anim != null && anim.isHuman}, Avatar={anim?.avatar?.name}, SkinnedMeshes={smrs.Length}, MaxSkinBones={totalBones}, MToon10Materials={mtoonCount}, SpringChains={springCount}, RoomRenderers={roomRenderers}, AppRoot={hasAppRoot}");
        }

    }
}
#endif
