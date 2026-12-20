using System;
using System.Collections.Generic;
using JoyfulPascal.Companion.Editor;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioDualStylePbrTests
    {
        private const string StudioScenePath = "Assets/Scenes/SampleScene.unity";

        private DefaultReflectionMode _prevReflectionMode;
        private Texture _prevReflectionTex;

        [SetUp]
        public void SetUp()
        {
            _prevReflectionMode = RenderSettings.defaultReflectionMode;
            _prevReflectionTex = RenderSettings.customReflectionTexture;
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            RenderSettings.defaultReflectionMode = _prevReflectionMode;
            RenderSettings.customReflectionTexture = _prevReflectionTex;
        }

        [Test]
        public void StudioPbrShaders_AreSupported_HaveZeroErrors_AndAreInAlwaysIncludedShaders()
        {
            MiyukiScenePopulator.EnsureCharacterShadersPreserved();

            string[] pbrShaderNames =
            {
                "JoyfulPascal/SemiRealisticSkinSSS",
                "JoyfulPascal/SemiRealisticHairAniso",
                "JoyfulPascal/SemiRealisticEyeCornea",
                "Universal Render Pipeline/Lit"
            };

            foreach (string sName in pbrShaderNames)
            {
                Shader shader = Shader.Find(sName);
                Assert.That(shader, Is.Not.Null, $"Studio missing shader: {sName}");
                Assert.That(shader.isSupported, Is.True, $"Studio shader unsupported: {sName}");
                Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, $"Studio shader compilation error: {sName}");
            }

            UnityEngine.Object gsAsset = GraphicsSettings.GetGraphicsSettings();
            Assert.That(gsAsset, Is.Not.Null);
            var gsSo = new SerializedObject(gsAsset);
            SerializedProperty alwaysProp = gsSo.FindProperty("m_AlwaysIncludedShaders");
            Assert.That(alwaysProp, Is.Not.Null);

            var included = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < alwaysProp.arraySize; i++)
            {
                if (alwaysProp.GetArrayElementAtIndex(i).objectReferenceValue is Shader s)
                {
                    included.Add(s.name);
                }
            }

            foreach (string required in pbrShaderNames)
            {
                Assert.That(included.Contains(required), Is.True, $"Studio AlwaysIncludedShaders missing {required}");
            }
        }

        [Test]
        public void StudioUrpSetup_PreservesAll11BaselineConstants_AndTogglesNeutralAcesCleanly()
        {
            Assert.That(MiyukiUrpSetup.BaselineTonemappingMode, Is.EqualTo(TonemappingMode.Neutral));
            Assert.That(MiyukiUrpSetup.BaselineBloomThreshold, Is.EqualTo(0.88f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineBloomIntensity, Is.EqualTo(0.65f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineBloomScatter, Is.EqualTo(0.65f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineVignetteIntensity, Is.EqualTo(0.24f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineDofMode, Is.EqualTo(DepthOfFieldMode.Gaussian));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianStart, Is.EqualTo(1.8f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianEnd, Is.EqualTo(4.5f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineKeyIntensity, Is.EqualTo(1.45f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineFillIntensity, Is.EqualTo(0.75f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineRimIntensity, Is.EqualTo(0.85f).Within(0.001f));

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var urpSetup = UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>();
            var volume = UnityEngine.Object.FindAnyObjectByType<Volume>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(urpSetup, Is.Not.Null);
            Assert.That(volume, Is.Not.Null);

            try
            {
                bridge.SetAvatarRenderStyle("Auto");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
                Assert.That(volume.sharedProfile.TryGet<Tonemapping>(out var tm), Is.True);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.Neutral));

                bridge.SetAvatarRenderStyle("SemiRealisticPBR");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.ACES));
                Assert.That(bridge.IblProbeController, Is.Not.Null);
                Assert.That(bridge.IblProbeController.IsIblActive, Is.True);
                Assert.That(bridge.IblProbeController.ActiveCubemap.width, Is.EqualTo(64));

                bridge.SetWorkPeriod("Sunset");
                Assert.That(bridge.IblProbeController.LastWorkPeriod, Is.EqualTo(WorkPeriod.Sunset));

                bridge.SetAvatarRenderStyle("AnimeToon");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.Neutral));
                Assert.That(bridge.IblProbeController.IsIblActive, Is.False);
            }
            finally
            {
                bridge.SetAvatarRenderStyle("Auto");
            }
        }

        [Test]
        public void Round2_StudioAuthoredStages_HdriCubemaps_AndShadersMatchDesktopParity()
        {
            MiyukiScenePopulator.EnsureCharacterShadersPreserved();

            string[] requiredNewShaders =
            {
                "JoyfulPascal/PanoramicSkybox",
                "JoyfulPascal/MiyukiArchitecturalStage",
                "JoyfulPascal/ContactShadow"
            };
            foreach (string sName in requiredNewShaders)
            {
                Shader sh = Shader.Find(sName);
                Assert.That(sh, Is.Not.Null, $"Studio missing shader: {sName}");
                Assert.That(sh.isSupported, Is.True, $"Studio unsupported shader: {sName}");
                Assert.That(ShaderUtil.ShaderHasError(sh), Is.False, $"Studio shader error in {sName}");
            }

            string[] hdriPaths =
            {
                "HDRI/HDRI_Morning_Clear",
                "HDRI/HDRI_Noon_Daylight",
                "HDRI/HDRI_Sunset_Golden",
                "HDRI/HDRI_Night_CitySky",
                "HDRI/HDRI_Midnight_Neon"
            };
            foreach (string path in hdriPaths)
            {
                Cubemap cm = Resources.Load<Cubemap>(path);
                Assert.That(cm, Is.Not.Null, $"Studio failed to load Cubemap at Resources/{path}");
                Assert.That(cm.width, Is.EqualTo(512), $"Expected 512x512 HDRI cubemap at {path}");
                var imp = AssetImporter.GetAtPath($"Assets/Resources/{path}.exr") as TextureImporter;
                Assert.That(imp, Is.Not.Null);
                var texSettings = new TextureImporterSettings();
                imp.ReadTextureSettings(texSettings);
                Assert.That(texSettings.cubemapConvolution, Is.EqualTo(TextureImporterCubemapConvolution.Specular),
                    $"Studio {path}.exr must use GGX Specular cubemap convolution.");
            }

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(backdrop, Is.Not.Null);

            foreach (string rootName in new[] { "ModernLoftRoot", "CafeWindowRoot", "NightBalconyRoot" })
            {
                Transform stageTf = backdrop.transform.Find(rootName);
                Assert.That(stageTf, Is.Not.Null, $"Studio SampleScene missing pre-baked {rootName}");
                Assert.That(stageTf.gameObject.activeSelf, Is.False);

                int triCount = 0;
                int giCount = 0;
                foreach (MeshFilter mf in stageTf.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf != null && mf.sharedMesh != null) triCount += mf.sharedMesh.triangles.Length / 3;
                }
                foreach (MeshRenderer mr in stageTf.GetComponentsInChildren<MeshRenderer>(true))
                {
                    foreach (Material m in mr.sharedMaterials)
                    {
                        if (m != null && m.shader != null &&
                            m.shader.name == "JoyfulPascal/MiyukiArchitecturalStage" &&
                            m.HasProperty("_UseBakedGi") && m.GetFloat("_UseBakedGi") > 0.5f &&
                            m.GetTexture("_GiNightMap") != null)
                        {
                            giCount++;
                        }
                    }
                }
                Assert.That(triCount, Is.GreaterThan(2500), $"Studio {rootName} triangle count too low ({triCount}).");
                Assert.That(giCount, Is.GreaterThanOrEqualTo(3), $"Studio {rootName} missing Cycles GI lightmaps.");
                Assert.That(stageTf.GetComponentsInChildren<Light>(true).Length, Is.GreaterThanOrEqualTo(3));
            }
        }

        [Test]
        public void RoundL1_StudioHdrGrading_SplitToning_PbrCloth_AndBaselineContractPreserved()
        {
            var rpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            Assert.That(rpAsset, Is.Not.Null);
            Assert.That(rpAsset.supportsHDR, Is.True);
            Assert.That(rpAsset.colorGradingMode, Is.EqualTo(ColorGradingMode.HighDynamicRange));
            Assert.That(rpAsset.colorGradingLutSize, Is.EqualTo(32));

            // Verify Studio Baseline* contract remains intact and Baseline mode disables SplitToning
            Assert.That(MiyukiUrpSetup.BaselineTonemappingMode, Is.EqualTo(TonemappingMode.Neutral));
            Assert.That(MiyukiUrpSetup.BaselineRimIntensity, Is.EqualTo(0.85f).Within(0.001f));

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var urpSetup = UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>();
            var envDir = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var volume = UnityEngine.Object.FindAnyObjectByType<Volume>();
            Assert.That(urpSetup, Is.Not.Null);
            Assert.That(envDir, Is.Not.Null);
            Assert.That(volume, Is.Not.Null);

            bool origCalibrated = urpSetup.useCalibratedStudioLook;
            try
            {
                urpSetup.useCalibratedStudioLook = false;
                urpSetup.SetupVolumeProfile();
                Assert.That(volume.sharedProfile.TryGet<SplitToning>(out var st), Is.True);
                Assert.That(st.active, Is.False, "Studio Baseline mode must keep SplitToning inactive.");
                envDir.SetWorkPeriod(WorkPeriod.Sunset, immediate: true);
                Assert.That(st.active, Is.False, "MiyukiEnvironmentDirector must NOT re-enable SplitToning in Studio Baseline mode.");

                urpSetup.useCalibratedStudioLook = true;
                urpSetup.SetupVolumeProfile();
                Assert.That(st.active, Is.True, "Studio calibrated look must enable SplitToning.");

                envDir.SetWorkPeriod(WorkPeriod.Sunset, immediate: true);
                Assert.That(st.highlights.value.r, Is.GreaterThan(st.highlights.value.b));
            }
            finally
            {
                urpSetup.useCalibratedStudioLook = origCalibrated;
                urpSetup.SetupVolumeProfile();
                envDir.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
            }

            Shader overlayShader = Shader.Find("JoyfulPascal/OverlaySsaaDownsample");
            Assert.That(overlayShader, Is.Not.Null);
            var overlayMat = new Material(overlayShader);
            try
            {
                Assert.That(overlayMat.HasProperty("_OverlaySplitShadows"), Is.True);
                Assert.That(overlayMat.HasProperty("_OverlaySplitHighlights"), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(overlayMat);
            }
        }

        [Test]
        public void RoundL2_StudioRampLut_OutlineCbufferParity_AndSelectiveReceiveShadows()
        {
            Texture2D rampLut = Resources.Load<Texture2D>(MiyukiMToonPolishUtility.AnimeRampLutResourcePath);
            Assert.That(rampLut, Is.Not.Null, "Studio must resolve MiyukiAnimeRampLut from shared core package Resources.");
            Assert.That(rampLut.width, Is.EqualTo(256));
            Assert.That(rampLut.height, Is.EqualTo(32));
            Assert.That(rampLut.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
            Assert.That(rampLut.mipmapCount, Is.EqualTo(1));

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var envDir = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            Assert.That(envDir, Is.Not.Null);
            try
            {
                envDir.SetWorkPeriod(WorkPeriod.Noon, immediate: true);
                Assert.That(Shader.GetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdRampTimeBlend).x, Is.GreaterThan(0.95f));
                envDir.SetWorkPeriod(WorkPeriod.Sunset, immediate: true);
                Assert.That(Shader.GetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdRampTimeBlend).y, Is.GreaterThan(0.95f));
                envDir.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                Assert.That(Shader.GetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdRampTimeBlend).z, Is.GreaterThan(0.95f));
            }
            finally
            {
                envDir.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
            }

            foreach (string sName in new[]
            {
                "JoyfulPascal/AAAAnimeFace",
                "JoyfulPascal/AAAAnimeToon",
                "JoyfulPascal/AAAAnimeHair",
                "JoyfulPascal/MToon10Bangs"
            })
            {
                Shader sh = Shader.Find(sName);
                Assert.That(sh, Is.Not.Null, $"Studio missing shader {sName}");
                Assert.That(sh.isSupported, Is.True, $"Studio unsupported shader {sName}");
                Assert.That(ShaderUtil.ShaderHasError(sh), Is.False, $"Studio shader compile error in {sName}");
            }

            Shader mtoon = Shader.Find("VRM10/Universal Render Pipeline/MToon10") ?? Shader.Find("JoyfulPascal/AAAAnimeToon");
            var root = new GameObject("StudioRoundL2ShadowCheck");
            var faceGo = new GameObject("Face");
            faceGo.transform.SetParent(root.transform, false);
            var faceMr = faceGo.AddComponent<MeshRenderer>();
            var faceMat = new Material(mtoon) { name = "miyuki.face_skin_iris" };
            faceMr.sharedMaterial = faceMat;

            var uniGo = new GameObject("Uniform");
            uniGo.transform.SetParent(root.transform, false);
            var uniMr = uniGo.AddComponent<MeshRenderer>();
            var uniMat = new Material(mtoon) { name = "miyuki.uniform" };
            uniMr.sharedMaterial = uniMat;
            try
            {
                MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(root, useSharedMaterials: true);
                Assert.That(faceMr.receiveShadows, Is.False);
                Assert.That(uniMr.receiveShadows, Is.True);
                Assert.That(uniMat.GetFloat("_UseRampLut"), Is.EqualTo(1f).Within(1e-4f));
                Assert.That(uniMat.GetFloat("_SpecMaskLayout"), Is.EqualTo(0f).Within(1e-4f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(faceMat);
                UnityEngine.Object.DestroyImmediate(uniMat);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RoundL3_StudioDirectionalBounceSh_LayeredVistas_AndCozyDeskLock()
        {
            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var envDir = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(envDir, Is.Not.Null);

            Transform cozyRoot = backdrop.transform.Find("CozyStudyDeskRoot");
            Assert.That(cozyRoot, Is.Not.Null);
            foreach (MeshRenderer mr in cozyRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                foreach (Material m in mr.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    Assert.That(m.shader.name, Is.EqualTo("JoyfulPascal/AnimeCelToon"),
                        $"Studio CozyStudyDesk lock violated on '{mr.name}': '{m.shader.name}'.");
                }
            }

            foreach (var (rootName, vistaObj, fgObj, veilObj) in new[]
            {
                ("ModernLoftRoot", "Loft_Exterior_Skyline", "Loft_Exterior_Foreground", "Loft_Window_BloomVeil"),
                ("CafeWindowRoot", "Cafe_Exterior_Street", "Cafe_Exterior_Foreground", "Cafe_Window_BloomVeil"),
                ("NightBalconyRoot", "Balcony_Skyline", "Balcony_Exterior_Foreground", "Balcony_Horizon_Veil")
            })
            {
                Transform stageTf = backdrop.transform.Find(rootName);
                Assert.That(stageTf, Is.Not.Null, $"Studio missing {rootName}");
                MeshRenderer vistaMr = FindDescendantMr(stageTf, vistaObj);
                Assert.That(vistaMr, Is.Not.Null, $"Studio {rootName} missing {vistaObj}");
                Assert.That(FindDescendantMr(stageTf, fgObj), Is.Not.Null, $"Studio {rootName} missing {fgObj}");
                MeshRenderer veilMr = FindDescendantMr(stageTf, veilObj);
                Assert.That(veilMr, Is.Not.Null, $"Studio {rootName} missing {veilObj}");
                Assert.That(vistaMr.sharedMaterial.GetFloat("_VistaMode"), Is.EqualTo(1f).Within(0.01f));
                Assert.That(vistaMr.sharedMaterial.GetTexture("_GiDayMap"), Is.Not.Null);
                Assert.That(vistaMr.sharedMaterial.GetTexture("_GiSunsetMap"), Is.Not.Null);
                Assert.That(vistaMr.sharedMaterial.GetTexture("_GiNightMap"), Is.Not.Null);
                Assert.That(veilMr.sharedMaterial.GetFloat("_VistaMode"), Is.EqualTo(2f).Within(0.01f));
                MeshRenderer fgMr = FindDescendantMr(stageTf, fgObj);
                Assert.That(fgMr.sharedMaterial.GetColor("_BaseColor").maxColorComponent, Is.LessThanOrEqualTo(0.28f));
                Assert.That(fgMr.sharedMaterial.GetFloat("_IblIntensity"), Is.LessThanOrEqualTo(0.25f));
            }

            StudioBackdropPreset[] stages =
            {
                StudioBackdropPreset.CozyStudyDesk,
                StudioBackdropPreset.ModernLoft,
                StudioBackdropPreset.CafeWindow,
                StudioBackdropPreset.NightBalcony
            };
            WorkPeriod[] periods = { WorkPeriod.Morning, WorkPeriod.Noon, WorkPeriod.Sunset, WorkPeriod.Night };
            var palettes = new Dictionary<(StudioBackdropPreset, WorkPeriod), MiyukiEnvironmentDirector.StageDirectionalBounceSh>();
            try
            {
                foreach (StudioBackdropPreset st in stages)
                {
                    backdrop.SetPreset(st);
                    foreach (WorkPeriod wp in periods)
                    {
                        envDir.SetWorkPeriod(wp, immediate: true);
                        var sh = envDir.LastAppliedStageBounceSh;
                        Assert.That(sh.IsFinite(), Is.True, $"Studio non-finite SH for {st}/{wp}");
                        Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Trilight));
                        palettes[(st, wp)] = sh;
                    }
                }
                foreach (WorkPeriod wp in periods)
                {
                    for (int a = 0; a < stages.Length; a++)
                    {
                        for (int b = a + 1; b < stages.Length; b++)
                        {
                            var pa = palettes[(stages[a], wp)];
                            var pb = palettes[(stages[b], wp)];
                            float d = Vector4.Distance((Vector4)pa.skyTopBounce, (Vector4)pb.skyTopBounce)
                                + Vector4.Distance((Vector4)pa.windowHorizonBounce, (Vector4)pb.windowHorizonBounce)
                                + Vector4.Distance((Vector4)pa.warmFloorBounce, (Vector4)pb.warmFloorBounce)
                                + Vector4.Distance((Vector4)pa.characterRimTint, (Vector4)pb.characterRimTint);
                            Assert.That(d, Is.GreaterThan(0.08f));
                        }
                    }
                }

                // Daylight dimming on DeckLed in Studio scene
                backdrop.SetPreset(StudioBackdropPreset.NightBalcony);
                envDir.SetWorkPeriod(WorkPeriod.Noon, immediate: true);
                Material deckLed = null;
                foreach (MeshRenderer mr in backdrop.transform.Find("NightBalconyRoot").GetComponentsInChildren<MeshRenderer>(true))
                {
                    foreach (Material m in mr.sharedMaterials)
                    {
                        if (m != null && m.name.IndexOf("DeckLed", StringComparison.OrdinalIgnoreCase) >= 0) deckLed = m;
                    }
                }
                Assert.That(deckLed, Is.Not.Null);
                float noonDeckEm = deckLed.GetColor("_EmissionColor").maxColorComponent;
                envDir.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                float nightDeckEm = deckLed.GetColor("_EmissionColor").maxColorComponent;
                Assert.That(noonDeckEm, Is.LessThan(nightDeckEm * 0.35f));
            }
            finally
            {
                backdrop.SetPreset(StudioBackdropPreset.CozyStudyDesk);
                envDir.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
            }
        }

        private static MeshRenderer FindDescendantMr(Transform root, string name)
        {
            foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr != null && string.Equals(mr.gameObject.name, name, StringComparison.OrdinalIgnoreCase))
                    return mr;
            }
            return null;
        }
    }
}
