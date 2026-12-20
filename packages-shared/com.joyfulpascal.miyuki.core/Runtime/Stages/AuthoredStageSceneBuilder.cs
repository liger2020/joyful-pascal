#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Shared Editor helper used by both DesktopScenePopulator and MiyukiScenePopulator
    /// to configure HDRI cubemaps, configure stage PBR/Cycles GI textures, and instantiate
    /// the Blender 5.3 authored architectural stages (ModernLoft, CafeWindow, NightBalcony)
    /// with MiyukiArchitecturalStage materials and Forward+ practical lights.
    /// </summary>
    public static class AuthoredStageSceneBuilder
    {
        public const string ModernLoftGlbPath = "Assets/Models/miyuki_modern_loft.glb";
        public const string CafeWindowGlbPath = "Assets/Models/miyuki_cafe_window.glb";
        public const string NightBalconyGlbPath = "Assets/Models/miyuki_night_balcony.glb";

        public const string ArchitecturalStageShaderName = "JoyfulPascal/MiyukiArchitecturalStage";
        public const string PanoramicSkyboxShaderName = "JoyfulPascal/PanoramicSkybox";

        public static void ConfigureHdriCubemapImporters()
        {
            string hdriDir = "Assets/Resources/HDRI";
            if (!Directory.Exists(hdriDir)) return;

            foreach (string exrPath in Directory.GetFiles(hdriDir, "*.exr"))
            {
                string assetPath = exrPath.Replace('\\', '/');
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (imp == null) continue;

                bool dirty = false;
                if (imp.textureShape != TextureImporterShape.TextureCube) { imp.textureShape = TextureImporterShape.TextureCube; dirty = true; }
                if (imp.generateCubemap != TextureImporterGenerateCubemap.AutoCubemap) { imp.generateCubemap = TextureImporterGenerateCubemap.AutoCubemap; dirty = true; }
                var texSettings = new TextureImporterSettings();
                imp.ReadTextureSettings(texSettings);
                if (texSettings.cubemapConvolution != TextureImporterCubemapConvolution.Specular)
                {
                    texSettings.cubemapConvolution = TextureImporterCubemapConvolution.Specular;
                    imp.SetTextureSettings(texSettings);
                    dirty = true;
                }
                if (imp.sRGBTexture) { imp.sRGBTexture = false; dirty = true; }
                if (!imp.mipmapEnabled) { imp.mipmapEnabled = true; dirty = true; }
                if (imp.filterMode != FilterMode.Trilinear) { imp.filterMode = FilterMode.Trilinear; dirty = true; }
                if (imp.maxTextureSize != 512) { imp.maxTextureSize = 512; dirty = true; }
                if (imp.textureCompression != TextureImporterCompression.CompressedHQ) { imp.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
                if (dirty) imp.SaveAndReimport();
            }
        }

        public static void ConfigureStageArtImporters()
        {
            string stagesDir = "Assets/Art/Stages";
            if (!Directory.Exists(stagesDir)) return;

            foreach (string pngPath in Directory.GetFiles(stagesDir, "*.png", SearchOption.AllDirectories))
            {
                string assetPath = pngPath.Replace('\\', '/');
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (imp == null) continue;

                bool isNormal = assetPath.EndsWith("_Normal.png", StringComparison.OrdinalIgnoreCase);
                bool isMas = assetPath.EndsWith("_MAS.png", StringComparison.OrdinalIgnoreCase);
                bool isGi = assetPath.IndexOf("GI_Lightmap_", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isVista = assetPath.IndexOf("_Vista_", StringComparison.OrdinalIgnoreCase) >= 0;
                bool dirty = false;

                if (isNormal)
                {
                    if (imp.textureType != TextureImporterType.NormalMap) { imp.textureType = TextureImporterType.NormalMap; dirty = true; }
                    if (imp.sRGBTexture) { imp.sRGBTexture = false; dirty = true; }
                }
                else
                {
                    if (imp.textureType != TextureImporterType.Default) { imp.textureType = TextureImporterType.Default; dirty = true; }
                    bool wantSrgb = !isMas;
                    if (imp.sRGBTexture != wantSrgb) { imp.sRGBTexture = wantSrgb; dirty = true; }
                }

                TextureWrapMode wantWrap = (isGi || isVista) ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                if (imp.wrapMode != wantWrap) { imp.wrapMode = wantWrap; dirty = true; }
                int wantMaxSize = isVista ? 2048 : 1024;
                if (imp.maxTextureSize < wantMaxSize) { imp.maxTextureSize = wantMaxSize; dirty = true; }
                if (isVista)
                {
                    if (imp.npotScale != TextureImporterNPOTScale.None) { imp.npotScale = TextureImporterNPOTScale.None; dirty = true; }
                    if (imp.filterMode != FilterMode.Trilinear) { imp.filterMode = FilterMode.Trilinear; dirty = true; }
                    if (imp.anisoLevel < 4) { imp.anisoLevel = 4; dirty = true; }
                }

                TextureImporterCompression wantComp = isGi ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
                if (imp.textureCompression != wantComp) { imp.textureCompression = wantComp; dirty = true; }

                if (dirty) imp.SaveAndReimport();
            }
        }

        public static void BuildAuthoredStagesUnderBackdrop(Transform backdropRoot)
        {
            if (backdropRoot == null) return;

            EnsureFolderPath("Assets/Materials/AuthoredStages");
            EnsureFolderPath("Assets/Materials/AuthoredStages/ModernLoft");
            EnsureFolderPath("Assets/Materials/AuthoredStages/CafeWindow");
            EnsureFolderPath("Assets/Materials/AuthoredStages/NightBalcony");

            BuildSingleAuthoredStage(
                backdropRoot,
                rootName: "ModernLoftRoot",
                glbPath: ModernLoftGlbPath,
                stageFolder: "ModernLoft",
                giMeshNames: new[] { "Loft_FloorAndRug", "Loft_Architecture", "Loft_Furniture" },
                configureLights: AddModernLoftLights);

            BuildSingleAuthoredStage(
                backdropRoot,
                rootName: "CafeWindowRoot",
                glbPath: CafeWindowGlbPath,
                stageFolder: "CafeWindow",
                giMeshNames: new[] { "Cafe_Floor", "Cafe_Architecture", "Cafe_Furniture" },
                configureLights: AddCafeWindowLights);

            BuildSingleAuthoredStage(
                backdropRoot,
                rootName: "NightBalconyRoot",
                glbPath: NightBalconyGlbPath,
                stageFolder: "NightBalcony",
                giMeshNames: new[] { "Balcony_Deck", "Balcony_RailingAndPergola", "Balcony_FurnitureAndPlanters" },
                configureLights: AddNightBalconyLights);
        }

        private static void BuildSingleAuthoredStage(
            Transform backdropRoot,
            string rootName,
            string glbPath,
            string stageFolder,
            string[] giMeshNames,
            Action<Transform> configureLights)
        {
            Transform stale = backdropRoot.Find(rootName);
            if (stale != null)
            {
                UnityEngine.Object.DestroyImmediate(stale.gameObject);
            }

            GameObject glbPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(glbPath);
            if (glbPrefab == null)
            {
                Debug.LogWarning($"[AuthoredStageSceneBuilder] Missing authored stage GLB at {glbPath}; procedural fallback will be used.");
                return;
            }

            var stageRoot = new GameObject(rootName);
            stageRoot.transform.SetParent(backdropRoot, false);

            var glbInst = (GameObject)PrefabUtility.InstantiatePrefab(glbPrefab);
            glbInst.name = $"{stageFolder}_3D";
            glbInst.transform.SetParent(stageRoot.transform, false);
            glbInst.transform.localPosition = Vector3.zero;
            glbInst.transform.localRotation = Quaternion.identity;
            glbInst.transform.localScale = Vector3.one;

            Shader archShader = Shader.Find(ArchitecturalStageShaderName) ?? Shader.Find("Universal Render Pipeline/Lit");
            string artPrefix = $"Assets/Art/Stages/{stageFolder}";
            Texture2D giDay = AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/GI_Lightmap_Day.png");
            Texture2D giSunset = AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/GI_Lightmap_Sunset.png");
            Texture2D giNight = AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/GI_Lightmap_Night.png");

            var giSet = new HashSet<string>(giMeshNames, StringComparer.OrdinalIgnoreCase);
            var matCache = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

            MeshRenderer[] renderers = glbInst.GetComponentsInChildren<MeshRenderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                MeshRenderer mr = renderers[r];
                if (mr == null) continue;
                bool useGi = giSet.Contains(mr.gameObject.name);
                bool isExterior = mr.gameObject.name.IndexOf("Skyline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  mr.gameObject.name.IndexOf("Exterior", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isGlassObj = mr.gameObject.name.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isVeilObj = mr.gameObject.name.IndexOf("Veil", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isSheerObj = mr.gameObject.name.IndexOf("Sheer", StringComparison.OrdinalIgnoreCase) >= 0;

                Material[] origMats = mr.sharedMaterials;
                if (origMats == null || origMats.Length == 0) continue;
                var newMats = new Material[origMats.Length];
                for (int i = 0; i < origMats.Length; i++)
                {
                    Material src = origMats[i];
                    string matName = src != null ? src.name : $"{stageFolder}_Mat_{i}";
                    string cacheKey = $"{matName}_{(useGi ? "GI" : "NOGI")}";
                    if (!matCache.TryGetValue(cacheKey, out Material targetMat))
                    {
                        targetMat = CreateOrUpdateStageMaterialAsset(
                            stageFolder,
                            matName,
                            src,
                            archShader,
                            artPrefix,
                            useGi ? giDay : null,
                            useGi ? giSunset : null,
                            useGi ? giNight : null,
                            isExterior,
                            isGlassObj,
                            isVeilObj,
                            isSheerObj);
                        matCache[cacheKey] = targetMat;
                    }
                    newMats[i] = targetMat;
                }
                mr.sharedMaterials = newMats;
                if (isGlassObj || isExterior || isVeilObj || isSheerObj)
                {
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
            }

            configureLights?.Invoke(stageRoot.transform);
            stageRoot.SetActive(false);
        }

        private static Material CreateOrUpdateStageMaterialAsset(
            string stageFolder,
            string rawMatName,
            Material srcMat,
            Shader archShader,
            string artPrefix,
            Texture2D giDay,
            Texture2D giSunset,
            Texture2D giNight,
            bool isExterior,
            bool isGlassObj,
            bool isVeilObj = false,
            bool isSheerObj = false)
        {
            string safeName = rawMatName.Replace(" (Instance)", string.Empty).Replace("/", "_").Trim();
            string matPath = $"Assets/Materials/AuthoredStages/{stageFolder}/{safeName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(archShader) { name = safeName };
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (archShader != null && mat.shader != archShader)
            {
                mat.shader = archShader;
            }

            Color baseCol = Color.white;
            if (srcMat != null)
            {
                if (srcMat.HasProperty("_BaseColor")) baseCol = srcMat.GetColor("_BaseColor");
                else if (srcMat.HasProperty("_Color")) baseCol = srcMat.GetColor("_Color");
            }
            float metallic = (srcMat != null && srcMat.HasProperty("_Metallic")) ? srcMat.GetFloat("_Metallic") : 0f;
            float smoothness = (srcMat != null && srcMat.HasProperty("_Smoothness")) ? srcMat.GetFloat("_Smoothness") : 0.42f;
            Color emissionCol = (srcMat != null && srcMat.HasProperty("_EmissionColor")) ? srcMat.GetColor("_EmissionColor") : Color.black;

            string lower = safeName.ToLowerInvariant();
            bool isVistaPanorama = lower.Contains("skyline") || lower.Contains("exteriorstreet") || lower.Contains("vistapanorama");
            bool isBloomVeil = isVeilObj || lower.Contains("windowveil") || lower.Contains("horizonveil");
            bool isSheerCurtain = isSheerObj || lower.Contains("sheercurtain");
            bool isExteriorSil = lower.Contains("exteriorsilhouette");

            string texStem = ResolvePbrTextureStem(stageFolder, lower);
            Texture2D albedoTex = !string.IsNullOrEmpty(texStem) ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/{texStem}_Albedo.png") : null;
            Texture2D normalTex = !string.IsNullOrEmpty(texStem) ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/{texStem}_Normal.png") : null;
            Texture2D masTex = !string.IsNullOrEmpty(texStem) ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/{texStem}_MAS.png") : null;
            Texture2D emissiveTex = isVistaPanorama ? null : ResolveEmissiveTexture(stageFolder, lower, artPrefix);

            if (albedoTex != null)
            {
                mat.SetTexture("_BaseMap", albedoTex);
                mat.SetColor("_BaseColor", Color.white);
            }
            else
            {
                mat.SetTexture("_BaseMap", null);
                Color resolvedBase = baseCol;
                if (isVistaPanorama)
                {
                    resolvedBase = Color.white;
                }
                else if (isExteriorSil)
                {
                    // Calibrated deep architectural silhouette tone (prevents flat washed-out grey against painted panoramas)
                    resolvedBase = stageFolder switch
                    {
                        "NightBalcony" => new Color(0.11f, 0.13f, 0.20f, 1f),
                        "CafeWindow" => new Color(0.18f, 0.15f, 0.19f, 1f),
                        _ => new Color(0.16f, 0.18f, 0.23f, 1f)
                    };
                }
                else if (lower.Contains("glassrail"))
                {
                    resolvedBase = new Color(0.24f, 0.34f, 0.48f, 1f);
                }
                mat.SetColor("_BaseColor", resolvedBase);
            }

            if (normalTex != null)
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetFloat("_BumpScale", lower.Contains("brick") ? 1.10f : 0.85f);
                mat.EnableKeyword("_NORMALMAP");
            }
            else
            {
                mat.SetTexture("_BumpMap", null);
                mat.DisableKeyword("_NORMALMAP");
            }

            if (masTex != null)
            {
                mat.SetTexture("_MetallicGlossMap", masTex);
                mat.EnableKeyword("_METALLICGLOSSMAP");
                mat.SetFloat("_Metallic", Mathf.Max(metallic, lower.Contains("slate") ? 0.15f : 0.0f));
                mat.SetFloat("_Smoothness", 0.90f);
            }
            else
            {
                mat.SetTexture("_MetallicGlossMap", null);
                mat.DisableKeyword("_METALLICGLOSSMAP");
                mat.SetFloat("_Metallic", ResolveMaterialMetallic(lower, metallic));
                mat.SetFloat("_Smoothness", ResolveMaterialSmoothness(lower, smoothness));
            }

            if (emissiveTex != null)
            {
                mat.SetTexture("_EmissionMap", emissiveTex);
                mat.EnableKeyword("_EMISSION");
                Color emTint = stageFolder == "CafeWindow"
                    ? new Color(1.0f, 0.82f, 0.52f, 1f) * 1.15f
                    : new Color(0.95f, 0.90f, 0.80f, 1f) * 1.35f;
                mat.SetColor("_EmissionColor", emTint);
            }
            else
            {
                mat.SetTexture("_EmissionMap", null);
                mat.DisableKeyword("_EMISSION");
                Color resolvedEm = isVistaPanorama ? Color.black : ResolveMaterialEmission(lower, emissionCol);
                mat.SetColor("_EmissionColor", resolvedEm);
            }

            if (isVistaPanorama)
            {
                string vistaPrefix = stageFolder switch
                {
                    "ModernLoft" => "Loft",
                    "CafeWindow" => "Cafe",
                    _ => "Balcony"
                };
                Texture2D vistaDay = AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/{vistaPrefix}_Vista_Day.png");
                Texture2D vistaSunset = AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/{vistaPrefix}_Vista_Sunset.png");
                Texture2D vistaNight = AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/{vistaPrefix}_Vista_Night.png");
                bool hasVistas = vistaDay != null && vistaSunset != null && vistaNight != null;

                mat.SetTexture("_GiDayMap", vistaDay);
                mat.SetTexture("_GiSunsetMap", vistaSunset);
                mat.SetTexture("_GiNightMap", vistaNight);
                mat.SetFloat("_UseBakedGi", 0f);
                mat.SetFloat("_VistaMode", hasVistas ? 1f : 0f);
                mat.SetFloat("_VistaExposure", stageFolder == "NightBalcony" ? 1.00f : (stageFolder == "CafeWindow" ? 0.94f : 0.96f));
                mat.SetFloat("_SheerMode", 0f);
                mat.SetFloat("_GlassMode", 0f);
                mat.SetFloat("_FogInfluence", 0.28f);
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                mat.SetFloat("_ZWrite", 1f);
                mat.SetFloat("_Cull", 0f);
                mat.SetOverrideTag("RenderType", "Opaque");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
                EditorUtility.SetDirty(mat);
                return mat;
            }

            bool hasGi = giDay != null && giSunset != null && giNight != null;
            mat.SetTexture("_GiDayMap", giDay);
            mat.SetTexture("_GiSunsetMap", giSunset);
            mat.SetTexture("_GiNightMap", giNight);
            mat.SetFloat("_UseBakedGi", hasGi ? 1f : 0f);
            mat.SetFloat("_GiStrength", 0.95f);
            mat.SetFloat("_IblIntensity", isExteriorSil ? 0.20f : (lower.Contains("brass") || lower.Contains("steel") ? 1.15f : 0.78f));
            if (isExteriorSil)
            {
                mat.SetFloat("_Metallic", 0.08f);
                mat.SetFloat("_Smoothness", 0.14f);
            }
            mat.SetFloat("_FogInfluence", isExteriorSil ? 0.24f : (isExterior ? 0.85f : (isGlassObj ? 0.40f : 0.12f)));
            mat.SetFloat("_VistaMode", isBloomVeil ? 2f : 0f);
            mat.SetFloat("_VistaExposure", 1.0f);
            mat.SetFloat("_SheerMode", isSheerCurtain ? 1f : 0f);

            bool isGlass = isGlassObj || lower.Contains("glass");
            if (isBloomVeil)
            {
                mat.SetFloat("_GlassMode", 0f);
                mat.SetFloat("_GlassOpacity", stageFolder == "NightBalcony" ? 0.07f : 0.09f);
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetFloat("_Cull", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 10;
            }
            else if (isSheerCurtain)
            {
                mat.SetFloat("_GlassMode", 0f);
                mat.SetFloat("_GlassOpacity", 0.26f);
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetFloat("_Cull", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 5;
            }
            else if (isGlass)
            {
                mat.SetFloat("_GlassMode", 1f);
                mat.SetFloat("_GlassOpacity", lower.Contains("rail") ? 0.18f : 0.15f);
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetFloat("_Cull", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            else
            {
                mat.SetFloat("_GlassMode", 0f);
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                mat.SetFloat("_ZWrite", 1f);
                mat.SetFloat("_Cull", lower.Contains("foliage") ? 0f : 2f);
                mat.SetOverrideTag("RenderType", "Opaque");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static string ResolvePbrTextureStem(string stageFolder, string lowerMatName)
        {
            if (stageFolder == "ModernLoft")
            {
                if (lowerMatName.Contains("parquet")) return "Loft_Parquet";
                if (lowerMatName.Contains("brick")) return "Loft_Brick";
                if (lowerMatName.Contains("plaster")) return "Loft_Plaster";
                if (lowerMatName.Contains("rug")) return "Loft_RugFabric";
                if (lowerMatName.Contains("sofa")) return "Loft_SofaFabric";
            }
            else if (stageFolder == "CafeWindow")
            {
                if (lowerMatName.Contains("woodfloor")) return "Cafe_WoodFloor";
                if (lowerMatName.Contains("creamwall")) return "Cafe_CreamWall";
                if (lowerMatName.Contains("espresso")) return "Cafe_EspressoWood";
                if (lowerMatName.Contains("cushion")) return "Cafe_CushionFabric";
            }
            else if (stageFolder == "NightBalcony")
            {
                if (lowerMatName.Contains("slatedeck")) return "Balcony_SlateDeck";
                if (lowerMatName.Contains("concrete")) return "Balcony_Concrete";
                if (lowerMatName.Contains("cedar")) return "Balcony_CedarWood";
                if (lowerMatName.Contains("cushion")) return "Balcony_BenchCushion";
            }
            return null;
        }

        private static Texture2D ResolveEmissiveTexture(string stageFolder, string lowerMatName, string artPrefix)
        {
            if (lowerMatName.Contains("skyline") || lowerMatName.Contains("exteriorstreet"))
            {
                string fname = stageFolder switch
                {
                    "ModernLoft" => "Loft_Skyline_Emissive.png",
                    "CafeWindow" => "Cafe_Street_Emissive.png",
                    _ => "Balcony_Skyline_Emissive.png"
                };
                return AssetDatabase.LoadAssetAtPath<Texture2D>($"{artPrefix}/{fname}");
            }
            return null;
        }

        private static float ResolveMaterialMetallic(string lower, float fallback)
        {
            if (lower.Contains("brass")) return 0.86f;
            if (lower.Contains("steel")) return 0.78f;
            return fallback;
        }

        private static float ResolveMaterialSmoothness(string lower, float fallback)
        {
            if (lower.Contains("brass")) return 0.76f;
            if (lower.Contains("steel")) return 0.66f;
            if (lower.Contains("marble") || lower.Contains("porcelain") || lower.Contains("ceramic")) return 0.80f;
            if (lower.Contains("walnut") || lower.Contains("cedar")) return 0.54f;
            if (lower.Contains("foliage")) return 0.44f;
            if (lower.Contains("pillow") || lower.Contains("awning") || lower.Contains("chalkboard")) return 0.16f;
            return Mathf.Clamp(fallback, 0.15f, 0.85f);
        }

        private static Color ResolveMaterialEmission(string lower, Color srcEmission)
        {
            if (lower.Contains("lampglow")) return new Color(1.0f, 0.84f, 0.56f, 1f) * 2.1f;
            if (lower.Contains("pendantglow")) return new Color(1.0f, 0.78f, 0.44f, 1f) * 2.4f;
            if (lower.Contains("fairyglow")) return new Color(1.0f, 0.82f, 0.48f, 1f) * 2.8f;
            if (lower.Contains("lanternglow")) return new Color(1.0f, 0.74f, 0.36f, 1f) * 2.5f;
            if (lower.Contains("coveglow")) return new Color(1.0f, 0.82f, 0.48f, 1f) * 1.85f;
            if (lower.Contains("streetlampglow")) return new Color(1.0f, 0.80f, 0.42f, 1f) * 2.35f;
            if (lower.Contains("exteriorwarmglow")) return new Color(1.0f, 0.80f, 0.44f, 1f) * 1.45f;
            if (lower.Contains("deckled")) return new Color(0.45f, 0.82f, 1.0f, 1f) * 1.6f;
            if (lower.Contains("beacon")) return new Color(1.0f, 0.22f, 0.32f, 1f) * 3.0f;
            return srcEmission;
        }

        private static void AddModernLoftLights(Transform root)
        {
            CreateStageLight(root, "ModernLoftFloorLampLight", LightType.Point, new Vector3(1.62f, 1.98f, -1.08f), Vector3.zero,
                new Color(1.0f, 0.82f, 0.54f), 1.45f, 5.5f, 0f, LightShadows.None);
            CreateStageLight(root, "ModernLoftPendantSpot", LightType.Spot, new Vector3(0.0f, 2.34f, -1.25f), new Vector3(0.0f, 0.45f, -1.25f),
                new Color(1.0f, 0.86f, 0.64f), 1.85f, 6.0f, 82f, LightShadows.Soft, 0.45f);
            CreateStageLight(root, "ModernLoftWindowBounceLight", LightType.Point, new Vector3(0.0f, 1.65f, -2.02f), Vector3.zero,
                new Color(0.76f, 0.86f, 1.0f), 0.75f, 5.5f, 0f, LightShadows.None);
        }

        private static void AddCafeWindowLights(Transform root)
        {
            CreateStageLight(root, "CafePendantAmberLight", LightType.Spot, new Vector3(0.0f, 2.15f, -1.24f), new Vector3(0.0f, 0.55f, -1.24f),
                new Color(1.0f, 0.78f, 0.44f), 1.95f, 5.8f, 88f, LightShadows.Soft, 0.42f);
            CreateStageLight(root, "CafePendantLeftLight", LightType.Point, new Vector3(-1.18f, 2.12f, -1.24f), Vector3.zero,
                new Color(1.0f, 0.76f, 0.42f), 1.25f, 4.2f, 0f, LightShadows.None);
            CreateStageLight(root, "CafePendantRightLight", LightType.Point, new Vector3(1.18f, 2.12f, -1.24f), Vector3.zero,
                new Color(1.0f, 0.76f, 0.42f), 1.25f, 4.2f, 0f, LightShadows.None);
            CreateStageLight(root, "CafeWindowBounceLight", LightType.Point, new Vector3(0.0f, 1.68f, -1.78f), Vector3.zero,
                new Color(1.0f, 0.82f, 0.62f), 0.80f, 5.0f, 0f, LightShadows.None);
        }

        private static void AddNightBalconyLights(Transform root)
        {
            CreateStageLight(root, "NightBalconyLanternLight", LightType.Point, new Vector3(2.15f, 0.42f, -0.88f), Vector3.zero,
                new Color(1.0f, 0.76f, 0.40f), 1.55f, 5.5f, 0f, LightShadows.None);
            CreateStageLight(root, "NightBalconyFairyLightL", LightType.Point, new Vector3(-1.35f, 2.48f, -2.05f), Vector3.zero,
                new Color(1.0f, 0.82f, 0.50f), 1.15f, 5.2f, 0f, LightShadows.None);
            CreateStageLight(root, "NightBalconyFairyLightR", LightType.Point, new Vector3(1.35f, 2.48f, -2.05f), Vector3.zero,
                new Color(1.0f, 0.82f, 0.50f), 1.15f, 5.2f, 0f, LightShadows.None);
            CreateStageLight(root, "NightBalconyMoonRimSpot", LightType.Spot, new Vector3(-0.85f, 2.88f, -2.42f), new Vector3(0.0f, 0.95f, 0.15f),
                new Color(0.56f, 0.74f, 1.0f), 1.40f, 8.0f, 74f, LightShadows.Soft, 0.38f);
        }

        private static Light CreateStageLight(
            Transform parent,
            string name,
            LightType type,
            Vector3 localPos,
            Vector3 lookTargetLocal,
            Color color,
            float intensity,
            float range,
            float spotAngle,
            LightShadows shadows,
            float shadowStrength = 0.45f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            if (type == LightType.Spot)
            {
                Vector3 dir = lookTargetLocal - localPos;
                if (dir.sqrMagnitude > 1e-4f)
                {
                    go.transform.localRotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
                }
            }
            var l = go.AddComponent<Light>();
            l.type = type;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            if (type == LightType.Spot)
            {
                l.spotAngle = spotAngle;
                l.innerSpotAngle = spotAngle * 0.45f;
            }
            l.shadows = shadows;
            l.shadowStrength = shadowStrength;
            return l;
        }

        private static void EnsureFolderPath(string unityPath)
        {
            string[] parts = unityPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }
    }
}
#endif
