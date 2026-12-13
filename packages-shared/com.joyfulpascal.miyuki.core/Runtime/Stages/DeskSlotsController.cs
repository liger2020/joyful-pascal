using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Builds and toggles the 3 modular Cozy Study Desk slots: Keepsake Pedestal,
    /// Teacup Ceramic Style, and Framed Wall Art.
    /// </summary>
    internal sealed class DeskSlotsController
    {
        private readonly Func<GameObject> _getCozyDeskRoot;
        private readonly List<UnityEngine.Object> _ownedAssets;
        private readonly Dictionary<GameObject, bool> _savedDeskPropStates;
        private readonly Func<bool> _isOpenFloorDanceActive;
        private readonly Action _applyOpenFloorDeskVisibility;

        private GameObject _snowflakeKeepsakeRoot;
        private bool _snowflakeKeepsakeUnlocked;
        private DeskKeepsakeKind _activeKeepsakeKind = DeskKeepsakeKind.CrystalSnowflake;
        private GameObject _sakuraKeepsakeRoot;
        private GameObject _orreryKeepsakeRoot;
        private GameObject _crestKeepsakeRoot;

        private DeskTeacupStyle _activeTeacupStyle = DeskTeacupStyle.PorcelainSnowflake;
        private DeskTeacupStyle _appliedTeacupStyle = DeskTeacupStyle.PorcelainSnowflake;
        private bool _hasAppliedTeacupStyle;
        private readonly Dictionary<MeshRenderer, Material[]> _originalTeacupMats = new Dictionary<MeshRenderer, Material[]>();
        private readonly Dictionary<MeshRenderer, Material[]> _runtimeTeacupMats = new Dictionary<MeshRenderer, Material[]>();

        private DeskWallArtPreset _activeWallArtPreset = DeskWallArtPreset.AcademyCrestArt;
        private DeskWallArtPreset _appliedWallArtPreset = DeskWallArtPreset.AcademyCrestArt;
        private string _activeWallArtCustomPath = string.Empty;
        private string _appliedWallArtCustomPath = string.Empty;
        private bool _hasAppliedWallArt;
        private GameObject _wallArtRoot;
        private Material _wallArtCanvasMat;
        private Texture2D _wallArtCurrentTex;

        public DeskSlotsController(
            Func<GameObject> getCozyDeskRoot,
            List<UnityEngine.Object> ownedAssets,
            Dictionary<GameObject, bool> savedDeskPropStates,
            Func<bool> isOpenFloorDanceActive,
            Action applyOpenFloorDeskVisibility)
        {
            _getCozyDeskRoot = getCozyDeskRoot ?? throw new ArgumentNullException(nameof(getCozyDeskRoot));
            _ownedAssets = ownedAssets ?? throw new ArgumentNullException(nameof(ownedAssets));
            _savedDeskPropStates = savedDeskPropStates ?? throw new ArgumentNullException(nameof(savedDeskPropStates));
            _isOpenFloorDanceActive = isOpenFloorDanceActive ?? (() => false);
            _applyOpenFloorDeskVisibility = applyOpenFloorDeskVisibility ?? (() => { });
        }

        public bool IsSnowflakeKeepsakeUnlocked => _snowflakeKeepsakeUnlocked;
        public GameObject SnowflakeKeepsakeRoot => _snowflakeKeepsakeRoot;
        public DeskKeepsakeKind ActiveKeepsakeKind => _activeKeepsakeKind;
        public DeskTeacupStyle ActiveTeacupStyle => _activeTeacupStyle;
        public DeskWallArtPreset ActiveWallArtPreset => _activeWallArtPreset;
        public string ActiveWallArtCustomPath => _activeWallArtCustomPath;
        public GameObject WallArtRoot => _wallArtRoot;

        public GameObject ActiveKeepsakeRoot => _activeKeepsakeKind switch
        {
            DeskKeepsakeKind.SakuraPrism => _sakuraKeepsakeRoot,
            DeskKeepsakeKind.StarlightOrrery => _orreryKeepsakeRoot,
            DeskKeepsakeKind.AcademyCrest => _crestKeepsakeRoot,
            _ => _snowflakeKeepsakeRoot
        };

        public void RestoreOriginalTeacupMaterials()
        {
            foreach (var kvp in _originalTeacupMats)
            {
                if (kvp.Key != null && kvp.Value != null)
                {
                    kvp.Key.sharedMaterials = kvp.Value;
                }
            }
            _originalTeacupMats.Clear();
            _runtimeTeacupMats.Clear();
        }

        public void ClearRuntimeRefs()
        {
            _wallArtCurrentTex = null;
            _wallArtCanvasMat = null;
        }

        public void SetSnowflakeKeepsakeUnlocked(bool unlocked)
        {
            _snowflakeKeepsakeUnlocked = unlocked;
            if (_activeKeepsakeKind != DeskKeepsakeKind.CrystalSnowflake) return;

            GameObject cozyDeskRoot = _getCozyDeskRoot();
            if (unlocked && _snowflakeKeepsakeRoot == null && cozyDeskRoot != null)
            {
                EnsureSnowflakeKeepsakeBuilt(cozyDeskRoot);
            }
            if (_snowflakeKeepsakeRoot != null)
            {
                _snowflakeKeepsakeRoot.SetActive(unlocked);
            }
        }

        /// <summary>
        /// Slot 1 — Keepsake Pedestal: keeps CrystalSnowflake Keepsake_SnowflakePaperweight untouched
        /// when selected/unlocked at &gt;= 1, or swaps visual pedestal variant cleanly at the same spot.
        /// </summary>
        public void SetDeskKeepsake(string slotId, int totalFocusSessions = 0)
        {
            DeskKeepsakeKind target = DeskSlotHelper.ParseKeepsake(slotId);
            _activeKeepsakeKind = target;
            if (totalFocusSessions >= 1)
            {
                _snowflakeKeepsakeUnlocked = true;
            }

            GameObject cozyDeskRoot = _getCozyDeskRoot();
            if (cozyDeskRoot == null) return;

            bool showSnowflake = target == DeskKeepsakeKind.CrystalSnowflake &&
                (_snowflakeKeepsakeUnlocked || totalFocusSessions >= 1);
            if (showSnowflake && _snowflakeKeepsakeRoot == null)
            {
                EnsureSnowflakeKeepsakeBuilt(cozyDeskRoot);
            }
            if (_snowflakeKeepsakeRoot != null)
            {
                _snowflakeKeepsakeRoot.SetActive(showSnowflake);
            }

            if (target == DeskKeepsakeKind.SakuraPrism && _sakuraKeepsakeRoot == null)
            {
                _sakuraKeepsakeRoot = BuildCustomKeepsakeVariant(cozyDeskRoot, DeskKeepsakeKind.SakuraPrism);
            }
            if (target == DeskKeepsakeKind.StarlightOrrery && _orreryKeepsakeRoot == null)
            {
                _orreryKeepsakeRoot = BuildCustomKeepsakeVariant(cozyDeskRoot, DeskKeepsakeKind.StarlightOrrery);
            }
            if (target == DeskKeepsakeKind.AcademyCrest && _crestKeepsakeRoot == null)
            {
                _crestKeepsakeRoot = BuildCustomKeepsakeVariant(cozyDeskRoot, DeskKeepsakeKind.AcademyCrest);
            }

            if (_sakuraKeepsakeRoot != null) _sakuraKeepsakeRoot.SetActive(target == DeskKeepsakeKind.SakuraPrism);
            if (_orreryKeepsakeRoot != null) _orreryKeepsakeRoot.SetActive(target == DeskKeepsakeKind.StarlightOrrery);
            if (_crestKeepsakeRoot != null) _crestKeepsakeRoot.SetActive(target == DeskKeepsakeKind.AcademyCrest);

            if (_isOpenFloorDanceActive())
            {
                _applyOpenFloorDeskVisibility();
            }
        }

        /// <summary>
        /// Slot 2 — Teacup Ceramic Style: applies runtime material instance tint/smoothness/metallic
        /// on Prop_Teacup and Prop_Saucer ONLY without ever touching their transforms.
        /// </summary>
        public void SetDeskTeacupStyle(string styleId)
        {
            DeskTeacupStyle target = DeskSlotHelper.ParseTeacupStyle(styleId);
            _activeTeacupStyle = target;
            GameObject cozyDeskRoot = _getCozyDeskRoot();
            if (cozyDeskRoot == null) return;

            if (_hasAppliedTeacupStyle && _appliedTeacupStyle == target && _runtimeTeacupMats.Count > 0)
            {
                return;
            }

            Transform teacupTf = StageBuilderUtilities.FindDescendantRecursive(cozyDeskRoot.transform, "Prop_Teacup");
            Transform saucerTf = StageBuilderUtilities.FindDescendantRecursive(cozyDeskRoot.transform, "Prop_Saucer");
            ApplyTeacupStyleToHierarchy(teacupTf, target);
            ApplyTeacupStyleToHierarchy(saucerTf, target);
            _appliedTeacupStyle = target;
            _hasAppliedTeacupStyle = true;
        }

        /// <summary>
        /// Slot 3 — Framed Wall-Art Slot (Prop_FramedWallArt): places a framed canvas on the study wall
        /// beside the window with procedural preset art or a validated custom PNG/JPG texture.
        /// </summary>
        public bool SetDeskWallArt(string presetId, string customImagePath = null)
        {
            DeskWallArtPreset target = DeskSlotHelper.ParseWallArtPreset(presetId);
            bool requestedCustom = target == DeskWallArtPreset.CustomImage ||
                (!string.IsNullOrWhiteSpace(customImagePath) && string.IsNullOrWhiteSpace(presetId));

            GameObject cozyDeskRoot = _getCozyDeskRoot();
            if (cozyDeskRoot != null &&
                _hasAppliedWallArt &&
                _wallArtRoot != null &&
                _wallArtCurrentTex != null &&
                _appliedWallArtPreset == target)
            {
                string requestedPath = (customImagePath ?? string.Empty).Trim();
                if (target != DeskWallArtPreset.CustomImage ||
                    string.Equals(requestedPath, _appliedWallArtCustomPath, StringComparison.OrdinalIgnoreCase) ||
                    (requestedPath.Length == 0 && _appliedWallArtCustomPath.Length > 0))
                {
                    bool shouldHideForDance = _isOpenFloorDanceActive();
                    _wallArtRoot.SetActive(!shouldHideForDance);
                    if (shouldHideForDance) _savedDeskPropStates[_wallArtRoot] = true;
                    return true;
                }
            }

            bool usedCustom = ResolveCustomWallArtRequest(
                ref target,
                presetId,
                customImagePath,
                out Texture2D loadedCustomTex);

            _activeWallArtPreset = target;

            if (cozyDeskRoot == null)
            {
                if (loadedCustomTex != null) StageBuilderUtilities.DestroyObjectSafe(loadedCustomTex);
                return usedCustom || !requestedCustom;
            }

            EnsureWallArtBuilt(cozyDeskRoot);
            if (_wallArtCanvasMat != null)
            {
                Texture2D nextTex = loadedCustomTex != null ? loadedCustomTex : StageBuilderUtilities.GenerateProceduralWallArtTexture(target);
                if (nextTex != null)
                {
                    if (_wallArtCurrentTex != null && _wallArtCurrentTex != nextTex)
                    {
                        _ownedAssets.Remove(_wallArtCurrentTex);
                        StageBuilderUtilities.DestroyObjectSafe(_wallArtCurrentTex);
                    }
                    _wallArtCurrentTex = nextTex;
                    StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, nextTex);
                    _wallArtCanvasMat.mainTexture = nextTex;
                    if (_wallArtCanvasMat.HasProperty("_BaseMap")) _wallArtCanvasMat.SetTexture("_BaseMap", nextTex);
                    if (_wallArtCanvasMat.HasProperty("_EmissionMap")) _wallArtCanvasMat.SetTexture("_EmissionMap", nextTex);
                }
            }

            _appliedWallArtPreset = _activeWallArtPreset;
            _appliedWallArtCustomPath = _activeWallArtCustomPath;
            _hasAppliedWallArt = true;

            if (_wallArtRoot != null)
            {
                bool shouldHideForDance = _isOpenFloorDanceActive();
                _wallArtRoot.SetActive(!shouldHideForDance);
                if (shouldHideForDance)
                {
                    _savedDeskPropStates[_wallArtRoot] = true;
                }
            }

            return usedCustom || !requestedCustom;
        }

        private bool ResolveCustomWallArtRequest(
            ref DeskWallArtPreset target,
            string presetId,
            string customImagePath,
            out Texture2D loadedCustomTex)
        {
            loadedCustomTex = null;
            if (!string.IsNullOrWhiteSpace(customImagePath) &&
                (target == DeskWallArtPreset.CustomImage || string.IsNullOrWhiteSpace(presetId)))
            {
                if (TryLoadValidatedWallArtTexture(customImagePath, out loadedCustomTex, out string canonical))
                {
                    target = DeskWallArtPreset.CustomImage;
                    _activeWallArtCustomPath = canonical;
                    return true;
                }

                target = DeskWallArtPreset.AcademyCrestArt;
                _activeWallArtCustomPath = string.Empty;
                return false;
            }

            if (target == DeskWallArtPreset.CustomImage)
            {
                if (TryLoadValidatedWallArtTexture(_activeWallArtCustomPath, out loadedCustomTex, out string canonical))
                {
                    _activeWallArtCustomPath = canonical;
                    return true;
                }

                target = DeskWallArtPreset.AcademyCrestArt;
                _activeWallArtCustomPath = string.Empty;
                return false;
            }

            _activeWallArtCustomPath = string.Empty;
            return false;
        }

        private void EnsureSnowflakeKeepsakeBuilt(GameObject cozyDeskRoot)
        {
            if (_snowflakeKeepsakeRoot != null || cozyDeskRoot == null) return;
            Transform existing = cozyDeskRoot.transform.Find("Keepsake_SnowflakePaperweight");
            if (existing != null)
            {
                _snowflakeKeepsakeRoot = existing.gameObject;
                _snowflakeKeepsakeRoot.SetActive(_snowflakeKeepsakeUnlocked && _activeKeepsakeKind == DeskKeepsakeKind.CrystalSnowflake);
                return;
            }

            var root = new GameObject("Keepsake_SnowflakePaperweight");
            root.transform.SetParent(cozyDeskRoot.transform, false);
            root.transform.localPosition = new Vector3(-0.270f, 0.716f, 0.445f);
            root.transform.localRotation = Quaternion.Euler(0f, 22f, 0f);

            Shader celShader = Shader.Find("JoyfulPascal/AnimeCelToon") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material brassMat = null;
            Material crystalMat = null;
            if (celShader != null)
            {
                brassMat = new Material(celShader) { hideFlags = HideFlags.HideAndDontSave };
                brassMat.SetColor("_BaseColor", new Color(0.84f, 0.70f, 0.42f, 1f));
                brassMat.SetColor("_ShadeColor", new Color(0.52f, 0.40f, 0.22f, 1f));
                brassMat.SetFloat("_SpecIntensity", 0.55f);
                StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, brassMat);

                crystalMat = new Material(celShader) { hideFlags = HideFlags.HideAndDontSave };
                crystalMat.SetColor("_BaseColor", new Color(0.72f, 0.94f, 1.0f, 1f));
                crystalMat.SetColor("_ShadeColor", new Color(0.32f, 0.68f, 0.94f, 1f));
                crystalMat.SetColor("_RimColor", new Color(0.75f, 0.96f, 1.0f, 1f));
                crystalMat.SetFloat("_RimIntensity", 1.1f);
                crystalMat.SetColor("_EmissionColor", new Color(0.14f, 0.46f, 0.72f, 1f));
                crystalMat.SetFloat("_SpecIntensity", 0.95f);
                StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, crystalMat);
            }

            CreateKeepsakePrimitive(PrimitiveType.Cylinder, "BaseRim", root.transform, new Vector3(0f, 0.003f, 0f), Quaternion.identity, new Vector3(0.056f, 0.003f, 0.056f), brassMat);
            CreateKeepsakePrimitive(PrimitiveType.Sphere, "CrystalDome", root.transform, new Vector3(0f, 0.020f, 0f), Quaternion.identity, new Vector3(0.050f, 0.036f, 0.050f), crystalMat);
            for (int i = 0; i < 3; i++)
            {
                CreateKeepsakePrimitive(PrimitiveType.Cube, $"SnowflakeArm_{i}", root.transform, new Vector3(0f, 0.022f, 0f), Quaternion.Euler(0f, i * 60f, 0f), new Vector3(0.036f, 0.014f, 0.006f), crystalMat);
            }

            _snowflakeKeepsakeRoot = root;
            _snowflakeKeepsakeRoot.SetActive(_snowflakeKeepsakeUnlocked && _activeKeepsakeKind == DeskKeepsakeKind.CrystalSnowflake);
        }

        private GameObject BuildCustomKeepsakeVariant(GameObject cozyDeskRoot, DeskKeepsakeKind kind)
        {
            if (cozyDeskRoot == null) return null;
            string goName = kind switch
            {
                DeskKeepsakeKind.SakuraPrism => "Keepsake_SakuraPrism",
                DeskKeepsakeKind.StarlightOrrery => "Keepsake_StarlightOrrery",
                DeskKeepsakeKind.AcademyCrest => "Keepsake_AcademyCrest",
                _ => "Keepsake_SnowflakePaperweight"
            };
            Transform existing = cozyDeskRoot.transform.Find(goName);
            if (existing != null) return existing.gameObject;

            var root = new GameObject(goName);
            root.transform.SetParent(cozyDeskRoot.transform, false);
            root.transform.localPosition = new Vector3(-0.270f, 0.716f, 0.445f);
            root.transform.localRotation = Quaternion.Euler(0f, 22f, 0f);

            Shader celShader = Shader.Find("JoyfulPascal/AnimeCelToon") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material baseMat = CreateKeepsakeMaterial(celShader, new Color(0.84f, 0.70f, 0.42f, 1f), new Color(0.52f, 0.40f, 0.22f, 1f), Color.black, 0.55f);

            if (kind == DeskKeepsakeKind.SakuraPrism)
            {
                Material sakuraMat = CreateKeepsakeMaterial(celShader, new Color(0.98f, 0.72f, 0.84f, 1f), new Color(0.76f, 0.42f, 0.58f, 1f), new Color(0.32f, 0.12f, 0.20f, 1f), 0.92f);
                CreateKeepsakePrimitive(PrimitiveType.Cylinder, "BaseRim", root.transform, new Vector3(0f, 0.003f, 0f), Quaternion.identity, new Vector3(0.054f, 0.003f, 0.054f), baseMat);
                CreateKeepsakePrimitive(PrimitiveType.Cube, "PrismCore", root.transform, new Vector3(0f, 0.032f, 0f), Quaternion.Euler(22f, 35f, 18f), new Vector3(0.034f, 0.052f, 0.034f), sakuraMat);
                CreateKeepsakePrimitive(PrimitiveType.Sphere, "PetalOrb", root.transform, new Vector3(0f, 0.062f, 0f), Quaternion.identity, new Vector3(0.016f, 0.016f, 0.016f), sakuraMat);
            }
            else if (kind == DeskKeepsakeKind.StarlightOrrery)
            {
                Material starMat = CreateKeepsakeMaterial(celShader, new Color(0.54f, 0.86f, 1.0f, 1f), new Color(0.24f, 0.48f, 0.86f, 1f), new Color(0.18f, 0.42f, 0.78f, 1f), 0.96f);
                CreateKeepsakePrimitive(PrimitiveType.Cylinder, "Pedestal", root.transform, new Vector3(0f, 0.004f, 0f), Quaternion.identity, new Vector3(0.056f, 0.004f, 0.056f), baseMat);
                CreateKeepsakePrimitive(PrimitiveType.Cylinder, "Stem", root.transform, new Vector3(0f, 0.022f, 0f), Quaternion.identity, new Vector3(0.008f, 0.018f, 0.008f), baseMat);
                CreateKeepsakePrimitive(PrimitiveType.Sphere, "StarCore", root.transform, new Vector3(0f, 0.045f, 0f), Quaternion.identity, new Vector3(0.024f, 0.024f, 0.024f), starMat);
                StageBuilderUtilities.CreateOrbitTorus(_ownedAssets, "OrbitRingA", root.transform, new Vector3(0f, 0.045f, 0f), Quaternion.Euler(28f, 15f, 0f), 0.032f, 0.0026f, baseMat);
                StageBuilderUtilities.CreateOrbitTorus(_ownedAssets, "OrbitRingB", root.transform, new Vector3(0f, 0.045f, 0f), Quaternion.Euler(-34f, 55f, 0f), 0.026f, 0.0024f, starMat);
            }
            else
            {
                Material crestMat = CreateKeepsakeMaterial(celShader, new Color(0.20f, 0.56f, 0.74f, 1f), new Color(0.10f, 0.30f, 0.48f, 1f), new Color(0.08f, 0.24f, 0.38f, 1f), 0.88f);
                CreateKeepsakePrimitive(PrimitiveType.Cylinder, "Plinth", root.transform, new Vector3(0f, 0.004f, 0f), Quaternion.identity, new Vector3(0.058f, 0.004f, 0.058f), baseMat);
                CreateKeepsakePrimitive(PrimitiveType.Cube, "ShieldPlate", root.transform, new Vector3(0f, 0.032f, 0f), Quaternion.Euler(-8f, 0f, 0f), new Vector3(0.044f, 0.050f, 0.010f), crestMat);
                CreateKeepsakePrimitive(PrimitiveType.Sphere, "EmblemGem", root.transform, new Vector3(0f, 0.034f, 0.006f), Quaternion.identity, new Vector3(0.018f, 0.018f, 0.010f), baseMat);
            }

            return root;
        }

        private Material CreateKeepsakeMaterial(Shader shader, Color baseCol, Color shadeCol, Color emCol, float spec)
        {
            if (shader == null) return null;
            var mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseCol);
            if (mat.HasProperty("_ShadeColor")) mat.SetColor("_ShadeColor", shadeCol);
            if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", Color.Lerp(baseCol, Color.white, 0.45f));
            if (mat.HasProperty("_RimIntensity")) mat.SetFloat("_RimIntensity", 0.75f);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emCol);
            if (mat.HasProperty("_SpecIntensity")) mat.SetFloat("_SpecIntensity", spec);
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, mat);
            return mat;
        }

        private void ApplyTeacupStyleToHierarchy(Transform rootTf, DeskTeacupStyle style)
        {
            if (rootTf == null) return;

            GetTeacupPalette(style, out Color baseTint, out Color shadeTint, out Color rimCol,
                out float specInt, out float smoothness, out float metallic);

            MeshRenderer[] renderers = rootTf.GetComponentsInChildren<MeshRenderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                MeshRenderer mr = renderers[r];
                if (mr == null) continue;

                if (!_originalTeacupMats.TryGetValue(mr, out Material[] origMats))
                {
                    origMats = mr.sharedMaterials;
                    _originalTeacupMats[mr] = origMats;
                }
                if (origMats == null || origMats.Length == 0) continue;

                if (!_runtimeTeacupMats.TryGetValue(mr, out Material[] rtMats) || rtMats == null || rtMats.Length != origMats.Length)
                {
                    rtMats = new Material[origMats.Length];
                    for (int i = 0; i < origMats.Length; i++)
                    {
                        if (origMats[i] == null) continue;
                        var clone = new Material(origMats[i])
                        {
                            name = $"{origMats[i].name}_TeacupRuntime",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, clone);
                        rtMats[i] = clone;
                    }
                    _runtimeTeacupMats[mr] = rtMats;
                }

                for (int i = 0; i < rtMats.Length; i++)
                {
                    Material mat = rtMats[i];
                    if (mat == null) continue;
                    string matLower = (origMats[i] != null ? origMats[i].name : mat.name).ToLowerInvariant();
                    if (matLower.Contains("tea_amber") || matLower.Contains("steam")) continue;

                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseTint);
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseTint);
                    if (mat.HasProperty("_ShadeColor")) mat.SetColor("_ShadeColor", shadeTint);
                    if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", rimCol);
                    if (mat.HasProperty("_SpecIntensity")) mat.SetFloat("_SpecIntensity", specInt);
                    if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                    if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
                }

                mr.sharedMaterials = rtMats;
            }
        }

        private static void GetTeacupPalette(
            DeskTeacupStyle style,
            out Color baseTint,
            out Color shadeTint,
            out Color rimCol,
            out float specInt,
            out float smoothness,
            out float metallic)
        {
            switch (style)
            {
                case DeskTeacupStyle.SakuraBlush:
                    baseTint = new Color(0.98f, 0.76f, 0.85f, 1f);
                    shadeTint = new Color(0.76f, 0.48f, 0.62f, 1f);
                    rimCol = new Color(1.00f, 0.84f, 0.92f, 1f);
                    specInt = 0.62f;
                    smoothness = 0.82f;
                    metallic = 0.05f;
                    break;
                case DeskTeacupStyle.MidnightGold:
                    baseTint = new Color(0.15f, 0.21f, 0.36f, 1f);
                    shadeTint = new Color(0.07f, 0.10f, 0.20f, 1f);
                    rimCol = new Color(0.98f, 0.82f, 0.36f, 1f);
                    specInt = 0.88f;
                    smoothness = 0.90f;
                    metallic = 0.35f;
                    break;
                case DeskTeacupStyle.MatchaCeramic:
                    baseTint = new Color(0.60f, 0.80f, 0.63f, 1f);
                    shadeTint = new Color(0.34f, 0.52f, 0.38f, 1f);
                    rimCol = new Color(0.84f, 0.95f, 0.80f, 1f);
                    specInt = 0.42f;
                    smoothness = 0.68f;
                    metallic = 0.0f;
                    break;
                default:
                    baseTint = new Color(0.96f, 0.98f, 1.00f, 1f);
                    shadeTint = new Color(0.76f, 0.82f, 0.92f, 1f);
                    rimCol = new Color(0.55f, 0.88f, 0.98f, 1f);
                    specInt = 0.54f;
                    smoothness = 0.78f;
                    metallic = 0.0f;
                    break;
            }
        }

        private void EnsureWallArtBuilt(GameObject cozyDeskRoot)
        {
            if (_wallArtRoot != null || cozyDeskRoot == null) return;
            Transform existing = cozyDeskRoot.transform.Find("Prop_FramedWallArt");
            if (existing != null)
            {
                _wallArtRoot = existing.gameObject;
                Transform existingCanvas = existing.Find("WallArtCanvas");
                if (existingCanvas != null)
                {
                    var mr = existingCanvas.GetComponent<MeshRenderer>();
                    if (mr != null) _wallArtCanvasMat = mr.sharedMaterial;
                }
                return;
            }

            var root = new GameObject("Prop_FramedWallArt");
            root.transform.SetParent(cozyDeskRoot.transform, false);
            root.transform.localPosition = new Vector3(-1.28f, 1.16f, -1.84f);
            root.transform.localRotation = Quaternion.Euler(0f, 194f, 0f);

            Shader celShader = Shader.Find("JoyfulPascal/AnimeCelToon") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material frameMat = CreateKeepsakeMaterial(celShader, new Color(0.42f, 0.26f, 0.15f, 1f), new Color(0.24f, 0.14f, 0.08f, 1f), new Color(0.10f, 0.06f, 0.03f, 1f), 0.30f);
            Material matBoardMat = CreateKeepsakeMaterial(celShader, new Color(0.95f, 0.93f, 0.89f, 1f), new Color(0.80f, 0.78f, 0.74f, 1f), new Color(0.18f, 0.17f, 0.16f, 1f), 0.05f);

            CreateKeepsakePrimitive(PrimitiveType.Cube, "WallArtFrame", root.transform, new Vector3(0f, 0f, 0.014f), Quaternion.identity, new Vector3(0.36f, 0.44f, 0.022f), frameMat);
            CreateKeepsakePrimitive(PrimitiveType.Cube, "WallArtMatte", root.transform, new Vector3(0f, 0f, 0.002f), Quaternion.identity, new Vector3(0.31f, 0.39f, 0.008f), matBoardMat);

            Shader artShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture") ?? celShader;
            if (artShader != null)
            {
                _wallArtCanvasMat = new Material(artShader) { name = "WallArtCanvasMat", hideFlags = HideFlags.HideAndDontSave };
                if (_wallArtCanvasMat.HasProperty("_BaseColor")) _wallArtCanvasMat.SetColor("_BaseColor", Color.white);
                if (_wallArtCanvasMat.HasProperty("_Color")) _wallArtCanvasMat.SetColor("_Color", Color.white);
                StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, _wallArtCanvasMat);
            }

            CreateKeepsakePrimitive(PrimitiveType.Quad, "WallArtCanvas", root.transform, new Vector3(0f, 0f, -0.004f), Quaternion.identity, new Vector3(0.27f, 0.35f, 1f), _wallArtCanvasMat);
            _wallArtRoot = root;
        }

        private static bool TryLoadValidatedWallArtTexture(string rawPath, out Texture2D tex, out string canonicalPath)
        {
            tex = null;
            canonicalPath = string.Empty;
            if (!DeskSlotHelper.IsSafeWallArtPath(rawPath, out canonicalPath, out _))
            {
                return false;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(canonicalPath);
                if (bytes == null || bytes.Length == 0 || bytes.Length > DeskSlotHelper.MaxCustomWallArtBytes)
                {
                    return false;
                }

                var candidate = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (!ImageConversion.LoadImage(candidate, bytes) || candidate.width < 8 || candidate.height < 8)
                {
                    StageBuilderUtilities.DestroyObjectSafe(candidate);
                    return false;
                }

                tex = candidate;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiBackdropController] Could not load custom wall art '{canonicalPath}': {ex.Message}");
                return false;
            }
        }

        private static void CreateKeepsakePrimitive(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale,
            Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            StageBuilderUtilities.StripCollider(go);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }
    }
}
