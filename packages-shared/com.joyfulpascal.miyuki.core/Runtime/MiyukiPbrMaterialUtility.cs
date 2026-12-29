using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Caches an avatar's original material shaders, queues, keywords, and renderer shadow flags
    /// prior to Semi-Realistic PBR conversion so toggling back to AnimeToon is 100% lossless.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiyukiAvatarStyleSnapshot : MonoBehaviour
    {
        [Serializable]
        private sealed class RendererEntry
        {
            public Renderer renderer;
            public bool receiveShadows;
            public uint renderingLayerMask;
        }

        [Serializable]
        private sealed class MaterialEntry
        {
            public Material material;
            public Shader shader;
            public int renderQueue;
            public string[] keywords;
            public string renderTypeTag;
            public bool depthOnlyEnabled;
            public bool hasBaseColor;
            public Color baseColor;
            public bool hasColor;
            public Color color;
            public bool hasShadeColor;
            public Color shadeColor;
            public bool hasBumpScale;
            public float bumpScale;
            public Vector2 bumpMapScale = Vector2.one;
            public Vector2 bumpMapOffset = Vector2.zero;
            public bool hasCutoff;
            public float cutoff;
            public bool hasEmissionColor;
            public Color emissionColor;
            public bool hasMainTex;
            public Texture mainTex;
            public Vector2 mainTexScale;
            public Vector2 mainTexOffset;
            public bool hasBaseMap;
            public Texture baseMap;
            public Vector2 baseMapScale;
            public Vector2 baseMapOffset;
            public bool hasBumpMap;
            public Texture bumpMap;
            public bool hasMetallicGlossMap;
            public Texture metallicGlossMap;
            public bool hasOcclusionMap;
            public Texture occlusionMap;
            public bool hasEmissionMap;
            public Texture emissionMap;
            public readonly Dictionary<string, float> floatProps = new Dictionary<string, float>(12);
        }

        private static readonly string[] TrackedSurfaceFloatProps =
        {
            "_Cull",
            "_Surface",
            "_Blend",
            "_SrcBlend",
            "_DstBlend",
            "_SrcBlendAlpha",
            "_DstBlendAlpha",
            "_ZWrite",
            "_AlphaClip",
            "_AlphaToMask",
            "_AlphaMode",
            "_Metallic",
            "_Smoothness",
            "_OcclusionStrength"
        };

        private readonly Dictionary<Renderer, RendererEntry> _renderers = new Dictionary<Renderer, RendererEntry>();
        private readonly Dictionary<Material, MaterialEntry> _materials = new Dictionary<Material, MaterialEntry>();

        public int CapturedRendererCount => _renderers.Count;
        public int CapturedMaterialCount => _materials.Count;

        public IEnumerable<Shader> EnumerateCapturedShaders()
        {
            foreach (var kvp in _materials)
            {
                if (kvp.Value != null && kvp.Value.shader != null)
                {
                    yield return kvp.Value.shader;
                }
            }
        }

        public void CaptureIfMissing(GameObject targetRoot, bool useSharedMaterials = false)
        {
            if (targetRoot == null) return;

            Renderer[] renderers = targetRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null || !(rend is MeshRenderer || rend is SkinnedMeshRenderer))
                {
                    continue;
                }
                if (ModularWardrobeLayerManager.IsInsideModularLayerSubtree(rend.transform, targetRoot.transform))
                {
                    continue;
                }

                if (!_renderers.ContainsKey(rend))
                {
                    _renderers[rend] = new RendererEntry
                    {
                        renderer = rend,
                        receiveShadows = rend.receiveShadows,
                        renderingLayerMask = rend.renderingLayerMask
                    };
                }

                Material[] mats = (!useSharedMaterials && Application.isPlaying) ? rend.materials : rend.sharedMaterials;
                if (mats == null) continue;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null) continue;
                    if (_materials.ContainsKey(mat)) continue;

                    var entry = new MaterialEntry
                    {
                        material = mat,
                        shader = mat.shader,
                        renderQueue = mat.renderQueue,
                        keywords = mat.shaderKeywords != null ? (string[])mat.shaderKeywords.Clone() : Array.Empty<string>(),
                        renderTypeTag = mat.GetTag("RenderType", false, string.Empty),
                        depthOnlyEnabled = mat.GetShaderPassEnabled("DepthOnly"),
                        hasBaseColor = mat.HasProperty("_BaseColor"),
                        baseColor = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white,
                        hasColor = mat.HasProperty("_Color"),
                        color = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white,
                        hasShadeColor = mat.HasProperty("_ShadeColor"),
                        shadeColor = mat.HasProperty("_ShadeColor") ? mat.GetColor("_ShadeColor") : Color.white,
                        hasBumpScale = mat.HasProperty("_BumpScale"),
                        bumpScale = mat.HasProperty("_BumpScale") ? mat.GetFloat("_BumpScale") : 1f,
                        bumpMapScale = mat.HasProperty("_BumpMap") ? mat.GetTextureScale("_BumpMap") : Vector2.one,
                        bumpMapOffset = mat.HasProperty("_BumpMap") ? mat.GetTextureOffset("_BumpMap") : Vector2.zero,
                        hasCutoff = mat.HasProperty("_Cutoff"),
                        cutoff = mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff") : 0.5f,
                        hasEmissionColor = mat.HasProperty("_EmissionColor"),
                        emissionColor = mat.HasProperty("_EmissionColor") ? mat.GetColor("_EmissionColor") : Color.black,
                        hasMainTex = mat.HasProperty("_MainTex"),
                        mainTex = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null,
                        mainTexScale = mat.HasProperty("_MainTex") ? mat.GetTextureScale("_MainTex") : Vector2.one,
                        mainTexOffset = mat.HasProperty("_MainTex") ? mat.GetTextureOffset("_MainTex") : Vector2.zero,
                        hasBaseMap = mat.HasProperty("_BaseMap"),
                        baseMap = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null,
                        baseMapScale = mat.HasProperty("_BaseMap") ? mat.GetTextureScale("_BaseMap") : Vector2.one,
                        baseMapOffset = mat.HasProperty("_BaseMap") ? mat.GetTextureOffset("_BaseMap") : Vector2.zero,
                        hasBumpMap = mat.HasProperty("_BumpMap"),
                        bumpMap = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null,
                        hasMetallicGlossMap = mat.HasProperty("_MetallicGlossMap"),
                        metallicGlossMap = mat.HasProperty("_MetallicGlossMap") ? mat.GetTexture("_MetallicGlossMap") : null,
                        hasOcclusionMap = mat.HasProperty("_OcclusionMap"),
                        occlusionMap = mat.HasProperty("_OcclusionMap") ? mat.GetTexture("_OcclusionMap") : null,
                        hasEmissionMap = mat.HasProperty("_EmissionMap"),
                        emissionMap = mat.HasProperty("_EmissionMap") ? mat.GetTexture("_EmissionMap") : null
                    };
                    for (int p = 0; p < TrackedSurfaceFloatProps.Length; p++)
                    {
                        string prop = TrackedSurfaceFloatProps[p];
                        if (mat.HasProperty(prop))
                        {
                            entry.floatProps[prop] = mat.GetFloat(prop);
                        }
                    }
                    _materials[mat] = entry;
                }
            }
        }

        public void RestoreAll()
        {
            foreach (var kvp in _renderers)
            {
                RendererEntry entry = kvp.Value;
                if (entry?.renderer != null)
                {
                    entry.renderer.receiveShadows = entry.receiveShadows;
                    entry.renderer.renderingLayerMask = entry.renderingLayerMask;
                }
            }

            foreach (var kvp in _materials)
            {
                MaterialEntry entry = kvp.Value;
                Material mat = entry?.material;
                if (mat == null || entry.shader == null) continue;

                if (!entry.hasEmissionMap && mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", null);
                if (!entry.hasEmissionColor && mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);

                mat.shader = entry.shader;
                mat.shaderKeywords = entry.keywords ?? Array.Empty<string>();
                mat.SetOverrideTag("RenderType", entry.renderTypeTag ?? string.Empty);
                mat.SetShaderPassEnabled("DepthOnly", entry.depthOnlyEnabled);
                mat.renderQueue = entry.renderQueue;

                foreach (var fp in entry.floatProps)
                {
                    if (mat.HasProperty(fp.Key))
                    {
                        mat.SetFloat(fp.Key, fp.Value);
                    }
                }

                if (entry.hasBaseColor && mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", entry.baseColor);
                if (entry.hasColor && mat.HasProperty("_Color")) mat.SetColor("_Color", entry.color);
                if (entry.hasShadeColor && mat.HasProperty("_ShadeColor")) mat.SetColor("_ShadeColor", entry.shadeColor);
                if (entry.hasBumpScale && mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", entry.bumpScale);
                if (entry.hasCutoff && mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", entry.cutoff);
                if (entry.hasEmissionColor && mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", entry.emissionColor);
                if (entry.hasMainTex && mat.HasProperty("_MainTex"))
                {
                    mat.SetTexture("_MainTex", entry.mainTex);
                    mat.SetTextureScale("_MainTex", entry.mainTexScale);
                    mat.SetTextureOffset("_MainTex", entry.mainTexOffset);
                }
                if (entry.hasBaseMap && mat.HasProperty("_BaseMap"))
                {
                    mat.SetTexture("_BaseMap", entry.baseMap);
                    mat.SetTextureScale("_BaseMap", entry.baseMapScale);
                    mat.SetTextureOffset("_BaseMap", entry.baseMapOffset);
                }
                if (entry.hasBumpMap && mat.HasProperty("_BumpMap"))
                {
                    mat.SetTexture("_BumpMap", entry.bumpMap);
                    mat.SetTextureScale("_BumpMap", entry.bumpMapScale);
                    mat.SetTextureOffset("_BumpMap", entry.bumpMapOffset);
                }
                if (entry.hasMetallicGlossMap && mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", entry.metallicGlossMap);
                if (entry.hasOcclusionMap && mat.HasProperty("_OcclusionMap")) mat.SetTexture("_OcclusionMap", entry.occlusionMap);
                if (entry.hasEmissionMap && mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", entry.emissionMap);
            }
        }
    }

    public static class MiyukiPbrMaterialUtility
    {
        public const string SkinSssShaderName = "JoyfulPascal/SemiRealisticSkinSSS";
        public const string HairAnisoShaderName = "JoyfulPascal/SemiRealisticHairAniso";
        public const string EyeCorneaShaderName = "JoyfulPascal/SemiRealisticEyeCornea";
        public const string UrpLitShaderName = "Universal Render Pipeline/Lit";
        public const uint PbrCharacterLightLayerBit = 1u << 1;

        private static readonly string[] StaleMToonKeywords =
        {
            "_MTOON_OUTLINE_WORLD",
            "_MTOON_OUTLINE_SCREEN",
            "_MTOON_EMISSIVEMAP",
            "_MTOON_RIMMAP",
            "_MTOON_PARAMETERMAP"
        };

        public static void ApplySemiRealisticPbrProfile(GameObject targetRoot, bool useSharedMaterials = false)
        {
            if (targetRoot == null) return;

            MiyukiAvatarStyleSnapshot snapshot = targetRoot.GetComponent<MiyukiAvatarStyleSnapshot>();
            if (snapshot == null)
            {
                snapshot = targetRoot.AddComponent<MiyukiAvatarStyleSnapshot>();
            }
            snapshot.CaptureIfMissing(targetRoot, useSharedMaterials);

            Shader urpLit = Shader.Find(UrpLitShaderName);
            Shader skinShader = Shader.Find(SkinSssShaderName) ?? urpLit;
            Shader hairShader = Shader.Find(HairAnisoShaderName) ?? urpLit;
            Shader eyeShader = Shader.Find(EyeCorneaShaderName) ?? urpLit;

            Renderer[] renderers = targetRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null || !(rend is MeshRenderer || rend is SkinnedMeshRenderer))
                {
                    continue;
                }
                if (ModularWardrobeLayerManager.IsInsideModularLayerSubtree(rend.transform, targetRoot.transform))
                {
                    continue;
                }

                Material[] mats = (!useSharedMaterials && Application.isPlaying) ? rend.materials : rend.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                Mesh rendMesh = null;
                if (rend is SkinnedMeshRenderer smr) rendMesh = smr.sharedMesh;
                else if (rend.TryGetComponent(out MeshFilter mf)) rendMesh = mf.sharedMesh;

                bool rendererHasOpaqueShadowSurface = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null) continue;

                    ConvertMaterialToPbr(mat, rendMesh, i, skinShader, hairShader, eyeShader, urpLit, out bool shouldReceiveShadows);
                    if (shouldReceiveShadows)
                    {
                        rendererHasOpaqueShadowSurface = true;
                    }
                }

                rend.receiveShadows = rendererHasOpaqueShadowSurface;
                rend.renderingLayerMask |= PbrCharacterLightLayerBit;
            }
        }

        public static void RestoreAnimeToonProfile(GameObject targetRoot, bool useSharedMaterials = false)
        {
            if (targetRoot == null) return;

            MiyukiAvatarStyleSnapshot snapshot = targetRoot.GetComponent<MiyukiAvatarStyleSnapshot>();
            if (snapshot != null)
            {
                snapshot.RestoreAll();
            }

            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(targetRoot, useSharedMaterials);
        }

        private static void ConvertMaterialToPbr(
            Material mat,
            Mesh rendMesh,
            int subMeshIndex,
            Shader skinShader,
            Shader hairShader,
            Shader eyeShader,
            Shader urpLit,
            out bool shouldReceiveShadows)
        {
            shouldReceiveShadows = true;
            string mName = (mat.name ?? string.Empty).ToLowerInvariant();

            Texture baseTex = ReadFirstTexture(mat, "_BaseMap", "_MainTex") ?? mat.mainTexture;
            Vector2 texScale = mat.HasProperty("_MainTex")
                ? mat.GetTextureScale("_MainTex")
                : (mat.HasProperty("_BaseMap") ? mat.GetTextureScale("_BaseMap") : Vector2.one);
            Vector2 texOffset = mat.HasProperty("_MainTex")
                ? mat.GetTextureOffset("_MainTex")
                : (mat.HasProperty("_BaseMap") ? mat.GetTextureOffset("_BaseMap") : Vector2.zero);

            Color baseColor = mat.HasProperty("_Color")
                ? mat.GetColor("_Color")
                : (mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white);
            Texture bumpMap = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
            float bumpScale = mat.HasProperty("_BumpScale") ? mat.GetFloat("_BumpScale") : 1.0f;
            Texture metallicGlossMap = mat.HasProperty("_MetallicGlossMap") ? mat.GetTexture("_MetallicGlossMap") : null;
            Texture occlusionMap = mat.HasProperty("_OcclusionMap") ? mat.GetTexture("_OcclusionMap") : null;
            bool hadRealEmission = mat.IsKeywordEnabled("_MTOON_EMISSIVEMAP") || mat.IsKeywordEnabled("_EMISSION");
            Texture emissionMap = hadRealEmission && mat.HasProperty("_EmissionMap") ? mat.GetTexture("_EmissionMap") : null;
            Color emissionColor = (hadRealEmission && emissionMap != null && mat.HasProperty("_EmissionColor"))
                ? mat.GetColor("_EmissionColor")
                : Color.black;
            float cutoff = mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff") : 0.5f;

            int alphaMode = mat.HasProperty("_AlphaMode") ? mat.GetInt("_AlphaMode") : -1;
            bool wasAlphaTest = alphaMode == 1 || mat.IsKeywordEnabled("_ALPHATEST_ON");
            bool wasTransparent = alphaMode == 2 ||
                                  mat.IsKeywordEnabled("_ALPHABLEND_ON") ||
                                  mat.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") ||
                                  mat.renderQueue >= (int)RenderQueue.Transparent;

            bool isBangs = mName.Contains("hair_bangs");
            bool isBrowLash = mName.Contains("brow_lash") || mName.Contains("eyelash") || (mName.Contains("brow") && mName.Contains("lash"));
            bool isEyeHighlight = mName.Contains("eye_highlight") || mName.Contains("eyehighlight");
            bool isMouth = mName.Contains("mouth");
            bool isGlassesLens = mName.Contains("glasses_lens");
            bool isCrystalRibbon = mName.Contains("crystal_ribbon");
            bool isSheer = mName.Contains("sheer") || isCrystalRibbon;
            bool isBlush = mName.Contains("blush");
            bool isFaceEye = !isBrowLash && !isEyeHighlight && (mName.Contains("face_eye") || (mName.Contains("eye") && !mName.Contains("lash")));
            bool isFace = !isFaceEye && !isBrowLash && !isEyeHighlight && !isBlush && !isMouth && mName.Contains("face");
            bool isHairpin = mName.Contains("hairpin");
            bool isHair = !isBangs && !isHairpin && mName.Contains("hair");
            bool isNails = mName.Contains("nails");
            bool isEmissiveCrystal = mName.Contains("crystal_brooch") || mName.Contains("headphones_emblem");
            bool isGlassesFrame = mName.Contains("glasses_frame");
            bool isHeadphonesBody = mName.Contains("headphones_body");
            bool isCozyKnit = mName.Contains("outfit_cozy_knit");
            bool isCrystalIdol = mName.Contains("outfit_crystal_idol");
            bool isDressShirt = mName.Contains("outfit_dress_shirt");
            bool isBoots = mName.Contains("boot") || mName.Contains("shoe");
            bool isUniform = !isDressShirt && (mName.Contains("uniform") || mName.Contains("skirt"));
            bool isMetal = mName.Contains("crest") || mName.Contains("tassel") || mName.Contains("metal") || isHairpin || isEmissiveCrystal || isGlassesFrame;
            bool isSkin = !isFace && !isNails && (mName.Contains("skin") || mName.Contains("body"));

            for (int k = 0; k < StaleMToonKeywords.Length; k++)
            {
                mat.DisableKeyword(StaleMToonKeywords[k]);
            }

            if (isBangs || isHair)
            {
                if (hairShader != null) mat.shader = hairShader;
                ApplyCommonMaps(mat, baseTex, baseColor, texScale, texOffset, bumpMap, bumpScale > 0.01f ? Mathf.Min(bumpScale, 0.85f) : 0.55f, metallicGlossMap, occlusionMap, emissionMap, emissionColor, cutoff);
                if (wasAlphaTest) mat.EnableKeyword("_ALPHATEST_ON");
                else mat.DisableKeyword("_ALPHATEST_ON");
                mat.renderQueue = wasAlphaTest ? (int)RenderQueue.AlphaTest : (isBangs ? (int)RenderQueue.Geometry + 1 : (int)RenderQueue.Geometry);
            }
            else if (isFaceEye)
            {
                if (eyeShader != null) mat.shader = eyeShader;
                ApplyCommonMaps(mat, baseTex, baseColor, texScale, texOffset, null, 0f, null, null, null, Color.black, cutoff);
                mat.renderQueue = (int)RenderQueue.Geometry;
            }
            else if (isFace || isSkin)
            {
                if (skinShader != null) mat.shader = skinShader;
                ApplyCommonMaps(mat, baseTex, baseColor, texScale, texOffset, bumpMap, bumpMap != null ? 0.45f : 0f, metallicGlossMap, occlusionMap, null, Color.black, cutoff);
                mat.DisableKeyword("_EMISSION");
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", isFace ? 0.34f : 0.36f);
                if (mat.HasProperty("_SssStrength")) mat.SetFloat("_SssStrength", isFace ? 0.44f : 0.38f);
                if (mat.HasProperty("_WrapFactor")) mat.SetFloat("_WrapFactor", 0.30f);
                if (mat.HasProperty("_IblIntensity")) mat.SetFloat("_IblIntensity", 0.85f);
                if (mat.HasProperty("_FaceUvScaleOffset"))
                {
                    Vector4 faceUvSO = isFace
                        ? MiyukiMToonPolishUtility.DetectFaceUvScaleOffset(rendMesh, subMeshIndex)
                        : Vector4.zero;
                    mat.SetVector("_FaceUvScaleOffset", faceUvSO);
                }
                if (wasAlphaTest) mat.EnableKeyword("_ALPHATEST_ON");
                else mat.DisableKeyword("_ALPHATEST_ON");
                mat.renderQueue = wasAlphaTest ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry;
            }
            else
            {
                if (urpLit != null) mat.shader = urpLit;
                ApplyCommonMaps(mat, baseTex, baseColor, texScale, texOffset, bumpMap, bumpMap != null ? bumpScale : 0f, metallicGlossMap, occlusionMap, emissionMap, emissionColor, cutoff);

                bool makeTransparent = isBrowLash || isEyeHighlight || isBlush || isSheer || isGlassesLens || (wasTransparent && !wasAlphaTest);
                if (makeTransparent)
                {
                    shouldReceiveShadows = false;
                    Color transCol = baseColor;
                    if (isGlassesLens)
                    {
                        transCol = new Color(0.88f, 0.97f, 1.0f, 0.14f);
                    }
                    else if (isEyeHighlight)
                    {
                        transCol.a = Mathf.Min(transCol.a, 0.65f);
                    }
                    else if (isBlush)
                    {
                        transCol.a = Mathf.Min(transCol.a, 0.55f);
                    }

                    ConfigureUrpLitSurface(
                        mat,
                        transparent: true,
                        alphaClip: false,
                        cutoff: cutoff,
                        doubleSided: isSheer || isGlassesLens || isCrystalRibbon,
                        metallic: 0.0f,
                        smoothness: isGlassesLens ? 0.96f : (isSheer ? 0.55f : 0.20f),
                        baseColor: transCol);

                    if (isEyeHighlight)
                    {
                        mat.EnableKeyword("_EMISSION");
                        if (mat.HasProperty("_EmissionMap") && baseTex != null) mat.SetTexture("_EmissionMap", baseTex);
                        if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", new Color(0.80f, 0.88f, 1.0f, 1f));
                        mat.renderQueue = (int)RenderQueue.Transparent + 3;
                    }
                    else
                    {
                        mat.DisableKeyword("_EMISSION");
                        if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", null);
                        if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
                        if (isGlassesLens)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent + 4;
                        }
                        else if (isBrowLash)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent + 2;
                        }
                        else
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent;
                        }
                    }
                }
                else
                {
                    bool isCloth = isUniform || isDressShirt || isCozyKnit || isCrystalIdol;
                    float metallic = isMetal ? 0.82f : (isHeadphonesBody ? 0.25f : (isNails ? 0.05f : (isBoots ? 0.05f : 0.0f)));
                    float smoothness = isMetal ? 0.78f
                        : (isNails ? 0.85f
                        : (isHeadphonesBody ? 0.65f
                        : (isBoots ? 0.55f
                        : (isCozyKnit ? 0.16f
                        : (isUniform ? 0.20f
                        : (isDressShirt ? 0.22f
                        : (isCrystalIdol ? 0.34f
                        : (isMouth ? 0.25f : 0.36f))))))));
                    bool doubleSided = isMetal || isHeadphonesBody || isCloth || isBoots;

                    ConfigureUrpLitSurface(
                        mat,
                        transparent: false,
                        alphaClip: wasAlphaTest,
                        cutoff: cutoff,
                        doubleSided: doubleSided,
                        metallic: metallic,
                        smoothness: smoothness,
                        baseColor: baseColor);

                    if (mat.HasProperty("_OcclusionStrength"))
                    {
                        mat.SetFloat("_OcclusionStrength", isCloth ? 0.45f : 1.0f);
                    }

                    if (isEmissiveCrystal && mat.HasProperty("_EmissionColor"))
                    {
                        mat.EnableKeyword("_EMISSION");
                        mat.SetColor("_EmissionColor", new Color(0.28f, 0.88f, 1.0f, 1f));
                    }
                    else if (emissionMap != null && emissionColor.maxColorComponent > 0.01f)
                    {
                        mat.EnableKeyword("_EMISSION");
                    }
                    else if (isCloth)
                    {
                        // Match MiyukiPbrCommon's calibrated hemisphere bounce floor on URP/Lit cloth so backlit
                        // white blouses render clean sunlit pearl-white under ACES while dark ties/jackets stay rich.
                        Color clothBounce = (isUniform || isDressShirt)
                            ? new Color(0.38f, 0.39f, 0.41f, 1f)
                            : (isCozyKnit
                                ? new Color(0.28f, 0.27f, 0.26f, 1f)
                                : new Color(0.24f, 0.26f, 0.30f, 1f));
                        mat.EnableKeyword("_EMISSION");
                        if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", baseTex);
                        if (mat.HasProperty("_EmissionColor"))
                        {
                            Color effectiveBounce = clothBounce * baseColor.linear;
                            effectiveBounce.a = 1f;
                            mat.SetColor("_EmissionColor", effectiveBounce);
                        }
                    }
                    else
                    {
                        mat.DisableKeyword("_EMISSION");
                        if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
                    }

                    mat.renderQueue = wasAlphaTest ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry;
                }
            }
        }

        private static void ApplyCommonMaps(
            Material mat,
            Texture baseTex,
            Color baseColor,
            Vector2 texScale,
            Vector2 texOffset,
            Texture bumpMap,
            float bumpScale,
            Texture metallicGlossMap,
            Texture occlusionMap,
            Texture emissionMap,
            Color emissionColor,
            float cutoff)
        {
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", baseTex);
                mat.SetTextureScale("_BaseMap", texScale);
                mat.SetTextureOffset("_BaseMap", texOffset);
            }
            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", baseTex);
                mat.SetTextureScale("_MainTex", texScale);
                mat.SetTextureOffset("_MainTex", texOffset);
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);

            if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", bumpMap);
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", bumpMap != null ? bumpScale : 0f);
            if (bumpMap != null) mat.EnableKeyword("_NORMALMAP");
            else mat.DisableKeyword("_NORMALMAP");

            if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", metallicGlossMap);
            if (metallicGlossMap != null) mat.EnableKeyword("_METALLICGLOSSMAP");
            else mat.DisableKeyword("_METALLICGLOSSMAP");

            if (mat.HasProperty("_OcclusionMap")) mat.SetTexture("_OcclusionMap", occlusionMap != null ? occlusionMap : Texture2D.whiteTexture);
            if (occlusionMap != null) mat.EnableKeyword("_OCCLUSIONMAP");
            else mat.DisableKeyword("_OCCLUSIONMAP");

            if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", emissionMap);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emissionColor);
            if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", cutoff);
        }

        private static void ConfigureUrpLitSurface(
            Material mat,
            bool transparent,
            bool alphaClip,
            float cutoff,
            bool doubleSided,
            float metallic,
            float smoothness,
            Color baseColor)
        {
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", doubleSided ? 0f : 2f);
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", alphaClip ? 1f : 0f);
            if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", cutoff);

            if (mat.HasProperty("_BlendModePreserveSpecular")) mat.SetFloat("_BlendModePreserveSpecular", 0f);
            if (mat.HasProperty("_AlphaToMask")) mat.SetFloat("_AlphaToMask", transparent ? 0f : (alphaClip ? 1f : 0f));
            mat.DisableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAMODULATE_ON");

            if (transparent)
            {
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.SetShaderPassEnabled("DepthOnly", false);
                mat.SetOverrideTag("RenderType", "Transparent");
            }
            else
            {
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 0f);
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.One);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.Zero);
                if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", (float)BlendMode.Zero);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 1f);
                mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.SetShaderPassEnabled("DepthOnly", true);
                if (alphaClip)
                {
                    mat.EnableKeyword("_ALPHATEST_ON");
                    mat.SetOverrideTag("RenderType", "TransparentCutout");
                }
                else
                {
                    mat.DisableKeyword("_ALPHATEST_ON");
                    mat.SetOverrideTag("RenderType", "Opaque");
                }
            }
        }

        private static Texture ReadFirstTexture(Material mat, string primaryProp, string secondaryProp)
        {
            if (mat.HasProperty(primaryProp))
            {
                Texture t = mat.GetTexture(primaryProp);
                if (t != null) return t;
            }
            if (mat.HasProperty(secondaryProp))
            {
                Texture t = mat.GetTexture(secondaryProp);
                if (t != null) return t;
            }
            return null;
        }
    }
}
