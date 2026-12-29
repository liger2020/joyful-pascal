using System.IO;
using JoyfulPascal.Miyuki.Core;
using JoyfulPascal.Mobile;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace JoyfulPascal.Mobile.Editor
{
    /// <summary>
    /// Generates Assets/Scenes/MobileCompanion.unity and enforces canonical Android ARM64 IL2CPP
    /// Vulkan URP PlayerSettings + consolidated core shader checks.
    /// </summary>
    public static class MobileSceneBuilder
    {
        public const string MobileScenePath = "Assets/Scenes/MobileCompanion.unity";

        private static readonly string[] RequiredCoreShaders =
        {
            "JoyfulPascal/AAAAnimeFace",
            "JoyfulPascal/AAAAnimeHair",
            "JoyfulPascal/AAAAnimeToon",
            "JoyfulPascal/AAAAnimeEye",
            "JoyfulPascal/AAAAnimeEyeHighlight",
            "JoyfulPascal/AAAAnimeMouth",
            "JoyfulPascal/AAAAnimeSheer",
            "JoyfulPascal/MToon10Bangs",
            "JoyfulPascal/MToon10BrowThroughBangs",
            "JoyfulPascal/SemiRealisticSkinSSS",
            "JoyfulPascal/SemiRealisticHairAniso",
            "JoyfulPascal/SemiRealisticEyeCornea",
            "JoyfulPascal/AnimeStudioBackdrop",
            "JoyfulPascal/ContactShadow"
        };

        [MenuItem("JoyfulPascal/Mobile/Build & Configure Mobile Companion Scene")]
        public static void BuildAndConfigureMobileProject()
        {
            ConfigureAndroidPlayerSettings();
            EnsureMobileRendererFeatures();
            BuildMobileCompanionScene();
            VerifyCoreShadersResolve();
            AssetDatabase.SaveAssets();
            Debug.Log("[MobileSceneBuilder] unity-miyuki-mobile configured and MobileCompanion.unity saved cleanly.");
        }

        public static void EnsureMobileRendererFeatures()
        {
            var mobileRpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/Mobile_RPAsset.asset");
            if (mobileRpAsset != null)
            {
                bool dirty = false;
                if (!mobileRpAsset.supportsCameraOpaqueTexture) { mobileRpAsset.supportsCameraOpaqueTexture = true; dirty = true; }
                if (!mobileRpAsset.supportsCameraDepthTexture) { mobileRpAsset.supportsCameraDepthTexture = true; dirty = true; }
                if (dirty) EditorUtility.SetDirty(mobileRpAsset);
            }

            const string rendererPath = "Assets/Settings/Mobile_Renderer.asset";
            var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (rendererData == null) return;

            bool hasLumenMirror = false;
            if (rendererData.rendererFeatures != null)
            {
                foreach (var f in rendererData.rendererFeatures)
                {
                    if (f is MiyukiLumenMirrorRenderFeature) hasLumenMirror = true;
                }
            }

            if (!hasLumenMirror)
            {
                var feature = ScriptableObject.CreateInstance<MiyukiLumenMirrorRenderFeature>();
                feature.name = "MiyukiLumenMirrorRenderFeature";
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
        }

        public static void ConfigureAndroidPlayerSettings()
        {
            PlayerSettings.companyName = "JoyfulPascal";
            PlayerSettings.productName = "MiyukiMobileCompanion";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.joyfulpascal.companion");
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.preserveFramebufferAlpha = true;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel31;
            PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)36;
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(
                BuildTarget.Android,
                new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
        }

        public static void BuildMobileCompanionScene()
        {
            string scenesDir = Path.Combine(Application.dataPath, "Scenes");
            if (!Directory.Exists(scenesDir))
            {
                Directory.CreateDirectory(scenesDir);
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Main Camera
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.position = new Vector3(0f, 1.32f, 1.62f);
            camGo.transform.LookAt(new Vector3(0f, 1.22f, 0f));
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.08f;
            cam.farClipPlane = 45f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.06f, 0.11f, 1f);
            cam.allowHDR = true;
            cam.allowMSAA = true;
            var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;

            // Global ACES + Bloom Volume (clean serialized asset with zero orphaned test components)
            var volGo = new GameObject("Global Volume");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = EnsureCleanMobileVolumeProfile();

            // Bridge + Bootstrap Root
            var bridgeGo = new GameObject(MiyukiMobileBridge.BridgeObjectName);
            bridgeGo.AddComponent<MiyukiMobileBootstrap>();
            bridgeGo.AddComponent<MiyukiMobileBridge>();

            EditorSceneManager.SaveScene(scene, MobileScenePath);
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(MobileScenePath, true)
            };
        }

        public static VolumeProfile EnsureCleanMobileVolumeProfile()
        {
            const string profilePath = "Assets/Settings/DefaultVolumeProfile.asset";
            string settingsDir = Path.Combine(Application.dataPath, "Settings");
            if (!Directory.Exists(settingsDir))
            {
                Directory.CreateDirectory(settingsDir);
            }

            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
            if (profile != null)
            {
                // Preserve existing asset GUID so URP 17.6 UniversalRenderPipelineGlobalSettings never
                // loses its reference or spawns a stray duplicate Assets/DefaultVolumeProfile.asset.
                UnityEngine.Object[] allSubAssets = AssetDatabase.LoadAllAssetsAtPath(profilePath);
                if (allSubAssets != null)
                {
                    foreach (UnityEngine.Object sub in allSubAssets)
                    {
                        if (sub != null && sub != profile)
                        {
                            UnityEngine.Object.DestroyImmediate(sub, allowDestroyingAssets: true);
                        }
                    }
                }
                profile.components.Clear();
            }
            else
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, profilePath);
            }

            var tonemapping = profile.Add<Tonemapping>(overrides: true);
            tonemapping.hideFlags = HideFlags.HideInHierarchy;
            tonemapping.mode.overrideState = true;
            tonemapping.mode.value = TonemappingMode.ACES;
            AssetDatabase.AddObjectToAsset(tonemapping, profile);

            var bloom = profile.Add<Bloom>(overrides: true);
            bloom.hideFlags = HideFlags.HideInHierarchy;
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 1.08f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.28f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.62f;
            AssetDatabase.AddObjectToAsset(bloom, profile);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        public static void VerifyCoreShadersResolve()
        {
            int missing = 0;
            foreach (string shaderName in RequiredCoreShaders)
            {
                Shader s = Shader.Find(shaderName);
                if (s == null)
                {
                    Debug.LogError($"[MobileSceneBuilder] Required consolidated shader missing: {shaderName}");
                    missing++;
                }
            }
            if (missing > 0)
            {
                throw new System.InvalidOperationException($"{missing} required consolidated core shaders failed to resolve in unity-miyuki-mobile.");
            }
            Debug.Log($"[MobileSceneBuilder] Verified all {RequiredCoreShaders.Length} consolidated core shaders resolved cleanly.");
        }
    }
}
