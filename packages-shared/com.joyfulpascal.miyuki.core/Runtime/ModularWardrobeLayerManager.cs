using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UniGLTF;
using UniVRM10;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    public readonly struct ModularAccessoryLoadResult
    {
        public readonly bool Success;
        public readonly WardrobeLayerSlot Slot;
        public readonly string DisplayName;
        public readonly string ErrorMessage;

        public ModularAccessoryLoadResult(bool success, WardrobeLayerSlot slot, string displayName, string errorMessage = "")
        {
            Success = success;
            Slot = slot;
            DisplayName = displayName ?? string.Empty;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public static ModularAccessoryLoadResult Ok(WardrobeLayerSlot slot, string displayName) =>
            new ModularAccessoryLoadResult(true, slot, displayName, string.Empty);

        public static ModularAccessoryLoadResult Fail(WardrobeLayerSlot slot, string error) =>
            new ModularAccessoryLoadResult(false, slot, string.Empty, error);
    }

    /// <summary>
    /// Manages layered modular accessories (7 zero-binary built-in procedural accessories +
    /// validated runtime user .glb accessories loaded via UniGLTF) across Eyewear, Headwear,
    /// Neckwear, and Shoulders humanoid bone sockets with deterministic GPU/object cleanup
    /// and Option 1 Visible-Hands ASMR obstruction hiding.
    /// </summary>
    public sealed class ModularWardrobeLayerManager : IDisposable
    {
        public const string LayerRootPrefix = "MiyukiModularLayer_";

        private sealed class ActiveSlotInstance
        {
            public WardrobeLayerSlot Slot;
            public BuiltInAccessoryId BuiltInId;
            public string CustomGlbPath = string.Empty;
            public string DisplayName = string.Empty;
            public bool HideInAsmr;
            public GameObject RootObject;
            public RuntimeGltfInstance GltfInstance;
            public readonly List<Material> OwnedMaterials = new List<Material>();
            public readonly List<Mesh> OwnedMeshes = new List<Mesh>();
        }

        private readonly Dictionary<WardrobeLayerSlot, ActiveSlotInstance> _activeSlots =
            new Dictionary<WardrobeLayerSlot, ActiveSlotInstance>();

        private GameObject _avatarRoot;
        private ResolvedAvatarRenderProfile _renderProfile = ResolvedAvatarRenderProfile.AnimeToon;
        private bool _isAsmrRestActive;
        private int _disposedLayerCount;
        private readonly int[] _slotLoadGenerations = new int[4];
        private int _resetGeneration;

        public int ActiveLayerCount => _activeSlots.Count;
        public int DisposedLayerCount => _disposedLayerCount;
        public bool IsAsmrRestActive => _isAsmrRestActive;

        public static bool IsInsideModularLayerSubtree(Transform candidate, Transform stopAt)
        {
            Transform cur = candidate;
            while (cur != null && cur != stopAt)
            {
                if (cur.name.StartsWith(LayerRootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                cur = cur.parent;
            }
            return false;
        }

        public void BindAvatarRoot(GameObject avatarRoot, ResolvedAvatarRenderProfile renderProfile)
        {
            if (_avatarRoot == avatarRoot)
            {
                _renderProfile = renderProfile;
                RefreshLayerStylesAndVisibility();
                return;
            }

            _resetGeneration++;

            // Snapshot active built-in bindings so switching VRM avatars cleanly rebuilds layers on the new rig
            var preservedBuiltIns = new List<(WardrobeLayerSlot slot, BuiltInAccessoryId id)>(_activeSlots.Count);
            foreach (KeyValuePair<WardrobeLayerSlot, ActiveSlotInstance> kvp in _activeSlots)
            {
                if (kvp.Value != null && kvp.Value.BuiltInId != BuiltInAccessoryId.None)
                {
                    preservedBuiltIns.Add((kvp.Key, kvp.Value.BuiltInId));
                }
            }

            ClearAllLayers();
            _avatarRoot = avatarRoot;
            _renderProfile = renderProfile;

            for (int i = 0; i < preservedBuiltIns.Count; i++)
            {
                EquipBuiltInAccessory(preservedBuiltIns[i].slot, preservedBuiltIns[i].id);
            }
        }

        public void SetAsmrRestActive(bool active)
        {
            _isAsmrRestActive = active;
            RefreshLayerStylesAndVisibility();
        }

        public void OnRenderStyleChanged(ResolvedAvatarRenderProfile renderProfile)
        {
            _renderProfile = renderProfile;
            RefreshLayerStylesAndVisibility();
        }

        public BuiltInAccessoryId GetActiveBuiltIn(WardrobeLayerSlot slot)
        {
            return _activeSlots.TryGetValue(slot, out ActiveSlotInstance inst) && inst != null
                ? inst.BuiltInId
                : BuiltInAccessoryId.None;
        }

        public string GetActiveCustomGlbPath(WardrobeLayerSlot slot)
        {
            return _activeSlots.TryGetValue(slot, out ActiveSlotInstance inst) && inst != null
                ? inst.CustomGlbPath
                : string.Empty;
        }

        public GameObject GetLayerRootObject(WardrobeLayerSlot slot)
        {
            return _activeSlots.TryGetValue(slot, out ActiveSlotInstance inst) ? inst?.RootObject : null;
        }

        public bool IsLayerVisible(WardrobeLayerSlot slot)
        {
            GameObject go = GetLayerRootObject(slot);
            return go != null && go.activeSelf;
        }

        public bool EquipBuiltInAccessory(WardrobeLayerSlot slot, BuiltInAccessoryId accessoryId)
        {
            _slotLoadGenerations[(int)slot]++;
            ClearSlotInternal(slot);

            if (accessoryId == BuiltInAccessoryId.None)
            {
                return true;
            }

            if (!WardrobeStudioCatalog.TryGetAccessorySpec(accessoryId, out BuiltInAccessorySpec spec) || spec.Slot != slot)
            {
                return false;
            }

            if (_avatarRoot == null) return false;

            Transform attachBone = ResolveAttachBone(_avatarRoot, spec.AttachBone);
            if (attachBone == null) attachBone = _avatarRoot.transform;

            var inst = new ActiveSlotInstance
            {
                Slot = slot,
                BuiltInId = accessoryId,
                DisplayName = spec.DisplayName,
                HideInAsmr = spec.HideInAsmr
            };

            var rootGo = new GameObject($"{LayerRootPrefix}{slot}_{spec.IdString}")
            {
                hideFlags = HideFlags.DontSave
            };
            rootGo.transform.SetParent(attachBone, false);
            inst.RootObject = rootGo;

            BuildProceduralAccessoryGeometry(inst, attachBone == _avatarRoot.transform);
            _activeSlots[slot] = inst;

            ApplyStyleToSlotInstance(inst);
            UpdateSlotVisibility(inst);
            return true;
        }

        public Task<ModularAccessoryLoadResult> EquipCustomGlbAsync(
            WardrobeLayerSlot slot,
            string glbPath,
            CancellationToken ct = default)
        {
            ModularGlbValidationResult validation = ModularGlbValidator.ValidateFileAndReadBytes(glbPath, out byte[] bytes);
            if (!validation.IsValid || bytes == null)
            {
                return Task.FromResult(ModularAccessoryLoadResult.Fail(slot, validation.ErrorMessage));
            }
            return EquipValidatedGlbBytesAsync(slot, validation.NormalizedPath, bytes, Path.GetFileNameWithoutExtension(validation.NormalizedPath), ct);
        }

        public async Task<ModularAccessoryLoadResult> EquipValidatedGlbBytesAsync(
            WardrobeLayerSlot slot,
            string sourcePathForLabel,
            byte[] validatedGlbBytes,
            string displayNameOverride = null,
            CancellationToken ct = default)
        {
            if (validatedGlbBytes == null || validatedGlbBytes.Length == 0)
            {
                return ModularAccessoryLoadResult.Fail(slot, "Modular .glb byte payload is empty.");
            }

            if (_avatarRoot == null)
            {
                return ModularAccessoryLoadResult.Fail(slot, "No active avatar root available for modular layer.");
            }

            int slotIndex = (int)slot;
            int expectedSlotGen = ++_slotLoadGenerations[slotIndex];
            int expectedResetGen = _resetGeneration;
            GameObject expectedAvatarRoot = _avatarRoot;
            RuntimeGltfInstance loadedInstance = null;
            try
            {
                ct.ThrowIfCancellationRequested();

                IAwaitCaller awaitCaller = Application.isPlaying
                    ? (IAwaitCaller)new RuntimeOnlyAwaitCaller()
                    : new ImmediateCaller();

                loadedInstance = await GltfUtility.LoadBytesAsync(
                    sourcePathForLabel ?? "modular_accessory.glb",
                    validatedGlbBytes,
                    awaitCaller,
                    new UrpGltfMaterialDescriptorGenerator());

                if (ct.IsCancellationRequested ||
                    expectedSlotGen != _slotLoadGenerations[slotIndex] ||
                    expectedResetGen != _resetGeneration ||
                    !ReferenceEquals(_avatarRoot, expectedAvatarRoot) ||
                    _avatarRoot == null)
                {
                    DisposeGltfInstanceSafe(loadedInstance);
                    return ModularAccessoryLoadResult.Fail(slot, "Modular .glb load superseded or cancelled.");
                }

                if (loadedInstance == null || loadedInstance.gameObject == null)
                {
                    return ModularAccessoryLoadResult.Fail(slot, "UniGLTF returned an empty modular accessory.");
                }

                loadedInstance.ShowMeshes();
                ClearSlotInternal(slot);

                HumanBodyBones targetBone = ResolveDefaultBoneForSlot(slot);
                Transform attachBone = ResolveAttachBone(_avatarRoot, targetBone) ?? _avatarRoot.transform;

                string displayName = !string.IsNullOrWhiteSpace(displayNameOverride)
                    ? displayNameOverride.Trim()
                    : Path.GetFileNameWithoutExtension(sourcePathForLabel ?? "CustomLayer");
                var wrapperGo = new GameObject($"{LayerRootPrefix}Custom_{slot}")
                {
                    hideFlags = HideFlags.DontSave
                };
                wrapperGo.transform.SetParent(attachBone, false);
                ApplySlotDefaultSocketTransform(wrapperGo.transform, slot, attachBone == _avatarRoot.transform);

                GameObject gltfGo = loadedInstance.gameObject;
                gltfGo.hideFlags = HideFlags.DontSave;
                gltfGo.transform.SetParent(null, false);
                gltfGo.transform.position = Vector3.zero;
                gltfGo.transform.rotation = Quaternion.identity;
                gltfGo.transform.localScale = Vector3.one;
                NormalizeImportedGlbBoundsLocalSpace(gltfGo, slot);
                gltfGo.transform.SetParent(wrapperGo.transform, false);

                // Prefix material names so Live Fabric Studio classifies them safely as modular layers
                Renderer[] renderers = gltfGo.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                {
                    Renderer rend = renderers[r];
                    if (rend == null) continue;
                    Material[] mats = rend.sharedMaterials;
                    if (mats == null) continue;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] != null && !mats[m].name.StartsWith(LayerRootPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            mats[m].name = $"{LayerRootPrefix}Custom_{mats[m].name}";
                        }
                    }
                }

                var inst = new ActiveSlotInstance
                {
                    Slot = slot,
                    BuiltInId = BuiltInAccessoryId.None,
                    CustomGlbPath = sourcePathForLabel ?? string.Empty,
                    DisplayName = displayName,
                    HideInAsmr = slot == WardrobeLayerSlot.Headwear || slot == WardrobeLayerSlot.Shoulders || slot == WardrobeLayerSlot.Neckwear,
                    RootObject = wrapperGo,
                    GltfInstance = loadedInstance
                };
                _activeSlots[slot] = inst;

                ApplyStyleToSlotInstance(inst);
                UpdateSlotVisibility(inst);
                return ModularAccessoryLoadResult.Ok(slot, displayName);
            }
            catch (OperationCanceledException)
            {
                DisposeGltfInstanceSafe(loadedInstance);
                return ModularAccessoryLoadResult.Fail(slot, "Modular .glb import cancelled.");
            }
            catch (Exception ex)
            {
                DisposeGltfInstanceSafe(loadedInstance);
                return ModularAccessoryLoadResult.Fail(slot, $"Modular .glb load failed: {ex.Message}");
            }
        }

        public void ClearSlot(WardrobeLayerSlot slot)
        {
            _slotLoadGenerations[(int)slot]++;
            ClearSlotInternal(slot);
        }

        private void ClearSlotInternal(WardrobeLayerSlot slot)
        {
            if (!_activeSlots.TryGetValue(slot, out ActiveSlotInstance inst)) return;
            _activeSlots.Remove(slot);
            DisposeSlotInstance(inst);
        }

        public void ClearAllLayers()
        {
            _resetGeneration++;
            for (int i = 0; i < _slotLoadGenerations.Length; i++) _slotLoadGenerations[i]++;
            if (_activeSlots.Count == 0) return;
            var toDispose = new List<ActiveSlotInstance>(_activeSlots.Values);
            _activeSlots.Clear();
            for (int i = 0; i < toDispose.Count; i++)
            {
                DisposeSlotInstance(toDispose[i]);
            }
        }

        public void ApplyFabricToActiveLayers(LiveFabricStudioController fabricController)
        {
            if (fabricController == null) return;
            foreach (KeyValuePair<WardrobeLayerSlot, ActiveSlotInstance> kvp in _activeSlots)
            {
                if (kvp.Value?.RootObject != null)
                {
                    // Always use sharedMaterials on modular layers (already dedicated per-instance runtime materials)
                    // so PlayMode never clones untracked Material (Instance) leaks.
                    fabricController.ApplyToModularSubtree(kvp.Value.RootObject, _renderProfile, useSharedMaterials: true);
                }
            }
        }

        public void Dispose()
        {
            _resetGeneration++;
            ClearAllLayers();
            _avatarRoot = null;
        }

        private void RefreshLayerStylesAndVisibility()
        {
            foreach (KeyValuePair<WardrobeLayerSlot, ActiveSlotInstance> kvp in _activeSlots)
            {
                if (kvp.Value == null) continue;
                ApplyStyleToSlotInstance(kvp.Value);
                UpdateSlotVisibility(kvp.Value);
            }
        }

        private void UpdateSlotVisibility(ActiveSlotInstance inst)
        {
            if (inst?.RootObject == null) return;
            bool visible = !(_isAsmrRestActive && inst.HideInAsmr);
            if (inst.RootObject.activeSelf != visible)
            {
                inst.RootObject.SetActive(visible);
            }
        }

        private void ApplyStyleToSlotInstance(ActiveSlotInstance inst)
        {
            if (inst?.RootObject == null) return;
            Shader targetShader = _renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr
                ? (Shader.Find(MiyukiPbrMaterialUtility.UrpLitShaderName) ?? Shader.Find("Standard"))
                : (Shader.Find("JoyfulPascal/AAAAnimeToon") ?? Shader.Find(MiyukiPbrMaterialUtility.UrpLitShaderName));

            Shader sheerShader = _renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr
                ? (Shader.Find(MiyukiPbrMaterialUtility.UrpLitShaderName) ?? Shader.Find("Standard"))
                : (Shader.Find("JoyfulPascal/AAAAnimeSheer") ?? Shader.Find("JoyfulPascal/MiyukiGlassLens") ?? targetShader);

            if (targetShader == null) return;

            var uniqueMats = new HashSet<Material>();
            for (int i = 0; i < inst.OwnedMaterials.Count; i++)
            {
                if (inst.OwnedMaterials[i] != null) uniqueMats.Add(inst.OwnedMaterials[i]);
            }
            Renderer[] childRenderers = inst.RootObject.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < childRenderers.Length; r++)
            {
                if (childRenderers[r] == null) continue;
                Material[] shared = childRenderers[r].sharedMaterials;
                if (shared == null) continue;
                for (int m = 0; m < shared.Length; m++)
                {
                    if (shared[m] != null) uniqueMats.Add(shared[m]);
                }
            }

            foreach (Material mat in uniqueMats)
            {
                if (mat == null) continue;
                string mLower = (mat.name ?? string.Empty).ToLowerInvariant();
                bool isTransparent = mLower.Contains("lens") || mLower.Contains("sheer") || mLower.Contains("visor") ||
                                     (mat.HasProperty("_Surface") && mat.GetFloat("_Surface") > 0.5f);
                Shader chosen = isTransparent && sheerShader != null ? sheerShader : targetShader;
                if (mat.shader != chosen)
                {
                    Texture preservedTex = mat.HasProperty("_BaseMap")
                        ? mat.GetTexture("_BaseMap")
                        : (mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null);
                    Color preservedColor = mat.HasProperty("_BaseColor")
                        ? mat.GetColor("_BaseColor")
                        : (mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white);
                    mat.shader = chosen;
                    if (preservedTex != null)
                    {
                        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", preservedTex);
                        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", preservedTex);
                    }
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", preservedColor);
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", preservedColor);
                    if (mat.HasProperty("_ShadeColor"))
                    {
                        mat.SetColor("_ShadeColor", new Color(preservedColor.r * 0.72f, preservedColor.g * 0.74f, preservedColor.b * 0.84f, preservedColor.a));
                    }
                }

                if (_renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr && isTransparent)
                {
                    if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                    if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.renderQueue = (int)RenderQueue.Transparent + 2;
                }
                else if (isTransparent)
                {
                    mat.renderQueue = (int)RenderQueue.Transparent + 2;
                }
                else
                {
                    if (mat.HasProperty("_OutlineWidth")) mat.SetFloat("_OutlineWidth", 0.00075f);
                    if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
                    mat.renderQueue = (int)RenderQueue.Geometry;
                }
            }
        }

        private void BuildProceduralAccessoryGeometry(ActiveSlotInstance inst, bool fallbackRootSpace)
        {
            Transform root = inst.RootObject.transform;
            switch (inst.BuiltInId)
            {
                case BuiltInAccessoryId.ScholarGlasses:
                {
                    // Calibrated to shiba_miyuki.vrm Miyuki_Acc_Glasses bounds (Head Y=1.437m -> eye bridge Y=+0.026m, Z=+0.123m)
                    root.localPosition = fallbackRootSpace ? new Vector3(0f, 1.463f, 0.123f) : new Vector3(0f, 0.026f, 0.123f);
                    Material frameMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}ScholarGlasses_Frame_Metallic", new Color(0.88f, 0.74f, 0.42f, 1f), metallic: 0.78f, smoothness: 0.76f);
                    Material lensMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}ScholarGlasses_Lens", new Color(0.84f, 0.96f, 1.0f, 0.22f), metallic: 0f, smoothness: 0.96f);
                    AddRingMesh(inst, "RimL", root, new Vector3(-0.032f, 0f, 0f), Quaternion.identity, 0.021f, 0.0026f, 20, frameMat);
                    AddRingMesh(inst, "RimR", root, new Vector3(0.032f, 0f, 0f), Quaternion.identity, 0.021f, 0.0026f, 20, frameMat);
                    AddPrimitivePart(inst, "Bridge", PrimitiveType.Cube, root, new Vector3(0f, 0.003f, 0.001f), Quaternion.identity, new Vector3(0.022f, 0.0036f, 0.0036f), frameMat);
                    AddPrimitivePart(inst, "TempleL", PrimitiveType.Cube, root, new Vector3(-0.056f, 0.003f, -0.058f), Quaternion.Euler(0f, -5f, 0f), new Vector3(0.0034f, 0.0036f, 0.118f), frameMat);
                    AddPrimitivePart(inst, "TempleR", PrimitiveType.Cube, root, new Vector3(0.056f, 0.003f, -0.058f), Quaternion.Euler(0f, 5f, 0f), new Vector3(0.0034f, 0.0036f, 0.118f), frameMat);
                    AddPrimitivePart(inst, "LensL", PrimitiveType.Cylinder, root, new Vector3(-0.032f, 0f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.039f, 0.0008f, 0.039f), lensMat);
                    AddPrimitivePart(inst, "LensR", PrimitiveType.Cylinder, root, new Vector3(0.032f, 0f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.039f, 0.0008f, 0.039f), lensMat);
                    break;
                }
                case BuiltInAccessoryId.StarlightVisor:
                {
                    root.localPosition = fallbackRootSpace ? new Vector3(0f, 1.466f, 0.128f) : new Vector3(0f, 0.029f, 0.128f);
                    Material clipMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}StarlightVisor_Frame_Metallic", new Color(0.24f, 0.30f, 0.42f, 1f), metallic: 0.82f, smoothness: 0.80f);
                    Material visorMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}StarlightVisor_Visor_Sheer", new Color(0.32f, 0.86f, 1.0f, 0.44f), metallic: 0.15f, smoothness: 0.92f);
                    AddArcRibbonMesh(inst, "VisorShield", root, new Vector3(0f, 0f, -0.072f), 0.088f, 0.034f, -58f, 58f, 18, visorMat);
                    AddPrimitivePart(inst, "SideClipL", PrimitiveType.Cube, root, new Vector3(-0.078f, 0.002f, -0.045f), Quaternion.identity, new Vector3(0.012f, 0.022f, 0.042f), clipMat);
                    AddPrimitivePart(inst, "SideClipR", PrimitiveType.Cube, root, new Vector3(0.078f, 0.002f, -0.045f), Quaternion.identity, new Vector3(0.012f, 0.022f, 0.042f), clipMat);
                    break;
                }
                case BuiltInAccessoryId.VelvetRibbonBow:
                {
                    // Perched cleanly outside Miyuki's upper-right hair crown (Hair max X=0.152, Y=+0.247 above Head)
                    root.localPosition = fallbackRootSpace ? new Vector3(0.112f, 1.622f, 0.042f) : new Vector3(0.112f, 0.185f, 0.042f);
                    root.localRotation = Quaternion.Euler(8f, 24f, -28f);
                    Material bowMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}VelvetRibbonBow_Fabric", new Color(0.76f, 0.18f, 0.38f, 1f), metallic: 0f, smoothness: 0.24f);
                    Material gemMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}VelvetRibbonBow_Gold_Metallic", new Color(0.98f, 0.86f, 0.46f, 1f), metallic: 0.85f, smoothness: 0.82f);
                    AddPrimitivePart(inst, "BowLoopL", PrimitiveType.Sphere, root, new Vector3(-0.038f, 0.006f, 0f), Quaternion.Euler(0f, 0f, 18f), new Vector3(0.068f, 0.036f, 0.022f), bowMat);
                    AddPrimitivePart(inst, "BowLoopR", PrimitiveType.Sphere, root, new Vector3(0.038f, 0.006f, 0f), Quaternion.Euler(0f, 0f, -18f), new Vector3(0.068f, 0.036f, 0.022f), bowMat);
                    AddPrimitivePart(inst, "BowTailL", PrimitiveType.Cube, root, new Vector3(-0.020f, -0.038f, -0.003f), Quaternion.Euler(0f, 0f, -18f), new Vector3(0.020f, 0.062f, 0.007f), bowMat);
                    AddPrimitivePart(inst, "BowTailR", PrimitiveType.Cube, root, new Vector3(0.020f, -0.038f, -0.003f), Quaternion.Euler(0f, 0f, 18f), new Vector3(0.020f, 0.062f, 0.007f), bowMat);
                    AddPrimitivePart(inst, "BowKnot", PrimitiveType.Sphere, root, Vector3.zero, Quaternion.identity, new Vector3(0.024f, 0.024f, 0.020f), bowMat);
                    AddPrimitivePart(inst, "BowGem", PrimitiveType.Cube, root, new Vector3(0f, 0f, 0.012f), Quaternion.Euler(0f, 0f, 45f), new Vector3(0.015f, 0.015f, 0.009f), gemMat);
                    break;
                }
                case BuiltInAccessoryId.WinterBeret:
                {
                    root.localPosition = fallbackRootSpace ? new Vector3(-0.018f, 1.595f, -0.012f) : new Vector3(-0.018f, 0.194f, -0.012f);
                    root.localRotation = Quaternion.Euler(-8f, 0f, 15f);
                    Material feltMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}WinterBeret_Fabric", new Color(0.24f, 0.28f, 0.44f, 1f), metallic: 0f, smoothness: 0.18f);
                    Material pinMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}WinterBeret_Pin_Metallic", new Color(0.95f, 0.85f, 0.48f, 1f), metallic: 0.86f, smoothness: 0.82f);
                    AddPrimitivePart(inst, "BeretDome", PrimitiveType.Sphere, root, new Vector3(0f, 0.024f, 0f), Quaternion.identity, new Vector3(0.232f, 0.086f, 0.228f), feltMat);
                    AddRingMesh(inst, "BeretBand", root, new Vector3(0f, -0.006f, 0f), Quaternion.Euler(90f, 0f, 0f), 0.094f, 0.012f, 24, feltMat);
                    AddPrimitivePart(inst, "BeretStem", PrimitiveType.Cylinder, root, new Vector3(0f, 0.068f, 0f), Quaternion.Euler(8f, 0f, -10f), new Vector3(0.010f, 0.014f, 0.010f), feltMat);
                    AddPrimitivePart(inst, "BeretPin", PrimitiveType.Cube, root, new Vector3(0.072f, 0.018f, 0.086f), Quaternion.Euler(10f, 34f, 45f), new Vector3(0.018f, 0.018f, 0.006f), pinMat);
                    break;
                }
                case BuiltInAccessoryId.SilkScarf:
                {
                    root.localPosition = fallbackRootSpace ? new Vector3(0f, 1.370f, 0.010f) : new Vector3(0f, 0.014f, 0.008f);
                    Material scarfMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}SilkScarf_Fabric", new Color(0.92f, 0.78f, 0.86f, 1f), metallic: 0f, smoothness: 0.56f);
                    Material trimMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}SilkScarf_Brooch_Metallic", new Color(0.95f, 0.86f, 0.56f, 1f), metallic: 0.84f, smoothness: 0.82f);
                    AddRingMesh(inst, "ScarfCollar", root, new Vector3(0f, 0.004f, -0.004f), Quaternion.Euler(94f, 0f, 0f), 0.068f, 0.020f, 26, scarfMat);
                    AddPrimitivePart(inst, "ScarfKnot", PrimitiveType.Sphere, root, new Vector3(0.018f, -0.012f, 0.082f), Quaternion.identity, new Vector3(0.044f, 0.032f, 0.028f), scarfMat);
                    AddPrimitivePart(inst, "ScarfTailLong", PrimitiveType.Cube, root, new Vector3(0.032f, -0.100f, 0.116f), Quaternion.Euler(-14f, -8f, -6f), new Vector3(0.044f, 0.155f, 0.010f), scarfMat);
                    AddPrimitivePart(inst, "ScarfTailShort", PrimitiveType.Cube, root, new Vector3(-0.006f, -0.082f, 0.110f), Quaternion.Euler(-12f, 8f, 10f), new Vector3(0.036f, 0.112f, 0.009f), scarfMat);
                    AddPrimitivePart(inst, "ScarfClasp", PrimitiveType.Cube, root, new Vector3(0.018f, -0.012f, 0.098f), Quaternion.Euler(0f, 0f, 45f), new Vector3(0.016f, 0.016f, 0.008f), trimMat);
                    break;
                }
                case BuiltInAccessoryId.CrystalChoker:
                {
                    root.localPosition = fallbackRootSpace ? new Vector3(0f, 1.388f, 0.004f) : new Vector3(0f, 0.032f, 0.004f);
                    Material bandMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}CrystalChoker_Fabric", new Color(0.14f, 0.16f, 0.24f, 1f), metallic: 0f, smoothness: 0.28f);
                    Material crystalMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}CrystalChoker_Crystal_Metallic", new Color(0.56f, 0.90f, 1.0f, 1f), metallic: 0.88f, smoothness: 0.92f);
                    AddRingMesh(inst, "ChokerBand", root, Vector3.zero, Quaternion.Euler(90f, 0f, 0f), 0.056f, 0.007f, 24, bandMat);
                    AddPrimitivePart(inst, "CrystalPendant", PrimitiveType.Cube, root, new Vector3(0f, -0.012f, 0.062f), Quaternion.Euler(0f, 0f, 45f), new Vector3(0.018f, 0.018f, 0.010f), crystalMat);
                    break;
                }
                case BuiltInAccessoryId.FrostCapelet:
                {
                    root.localPosition = fallbackRootSpace ? new Vector3(0f, 1.318f, -0.006f) : new Vector3(0f, 0.082f, -0.006f);
                    Material capeMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}FrostCapelet_Sheer", new Color(0.84f, 0.94f, 1.0f, 0.78f), metallic: 0f, smoothness: 0.62f);
                    Material claspMat = CreateLayerMaterial(inst, $"{LayerRootPrefix}FrostCapelet_Clasp_Metallic", new Color(0.95f, 0.86f, 0.56f, 1f), metallic: 0.88f, smoothness: 0.85f);
                    AddArcRibbonMesh(inst, "CapeMantle", root, new Vector3(0f, -0.048f, 0f), 0.215f, 0.185f, 55f, 305f, 24, capeMat, topRadiusScale: 0.54f);
                    AddPrimitivePart(inst, "CapeClaspL", PrimitiveType.Sphere, root, new Vector3(-0.038f, 0.008f, 0.114f), Quaternion.identity, new Vector3(0.016f, 0.016f, 0.010f), claspMat);
                    AddPrimitivePart(inst, "CapeClaspR", PrimitiveType.Sphere, root, new Vector3(0.038f, 0.008f, 0.114f), Quaternion.identity, new Vector3(0.016f, 0.016f, 0.010f), claspMat);
                    AddPrimitivePart(inst, "CapeChain", PrimitiveType.Cube, root, new Vector3(0f, 0.006f, 0.116f), Quaternion.identity, new Vector3(0.076f, 0.005f, 0.005f), claspMat);
                    break;
                }
            }
        }

        private Material CreateLayerMaterial(ActiveSlotInstance inst, string matName, Color color, float metallic, float smoothness)
        {
            Shader s = Shader.Find("JoyfulPascal/AAAAnimeToon")
                ?? Shader.Find(MiyukiPbrMaterialUtility.UrpLitShaderName)
                ?? Shader.Find("Standard");
            var mat = new Material(s)
            {
                name = matName,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_ShadeColor")) mat.SetColor("_ShadeColor", new Color(color.r * 0.72f, color.g * 0.74f, color.b * 0.84f, color.a));
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            inst.OwnedMaterials.Add(mat);
            return mat;
        }

        private static void AddPrimitivePart(
            ActiveSlotInstance inst,
            string partName,
            PrimitiveType primitive,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale,
            Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(primitive);
            go.name = partName;
            go.hideFlags = HideFlags.DontSave;
            Collider col = go.GetComponent<Collider>();
            if (col != null) DestroySafe(col);

            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;

            var rend = go.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = ShadowCastingMode.On;
                rend.receiveShadows = true;
            }
        }

        private static void AddRingMesh(
            ActiveSlotInstance inst,
            string partName,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            float majorRadius,
            float minorRadius,
            int segments,
            Material mat)
        {
            const int tubeSegs = 8;
            int vertCount = (segments + 1) * (tubeSegs + 1);
            var verts = new Vector3[vertCount];
            var norms = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var tris = new int[segments * tubeSegs * 6];

            int vi = 0;
            for (int i = 0; i <= segments; i++)
            {
                float u = i / (float)segments;
                float theta = u * Mathf.PI * 2f;
                float ct = Mathf.Cos(theta);
                float st = Mathf.Sin(theta);
                Vector3 center = new Vector3(ct * majorRadius, st * majorRadius, 0f);
                Vector3 radial = new Vector3(ct, st, 0f);
                for (int j = 0; j <= tubeSegs; j++)
                {
                    float v = j / (float)tubeSegs;
                    float phi = v * Mathf.PI * 2f;
                    Vector3 offsetDir = radial * Mathf.Cos(phi) + Vector3.forward * Mathf.Sin(phi);
                    verts[vi] = center + offsetDir * minorRadius;
                    norms[vi] = offsetDir;
                    uvs[vi] = new Vector2(u * 3f, v);
                    vi++;
                }
            }

            int ti = 0;
            int stride = tubeSegs + 1;
            for (int i = 0; i < segments; i++)
            {
                for (int j = 0; j < tubeSegs; j++)
                {
                    int a = i * stride + j;
                    int b = (i + 1) * stride + j;
                    int c = (i + 1) * stride + j + 1;
                    int d = i * stride + j + 1;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = c;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = d;
                }
            }

            AttachProceduralMesh(inst, partName, parent, localPos, localRot, verts, norms, uvs, tris, mat);
        }

        private static void AddArcRibbonMesh(
            ActiveSlotInstance inst,
            string partName,
            Transform parent,
            Vector3 localPos,
            float radius,
            float height,
            float startAngleDeg,
            float endAngleDeg,
            int segments,
            Material mat,
            float topRadiusScale = 1.0f)
        {
            int vertCount = (segments + 1) * 2;
            var verts = new Vector3[vertCount];
            var norms = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var tris = new int[segments * 6];

            float topRad = radius * topRadiusScale;
            float halfH = height * 0.5f;

            for (int i = 0; i <= segments; i++)
            {
                float u = i / (float)segments;
                float ang = Mathf.Lerp(startAngleDeg, endAngleDeg, u) * Mathf.Deg2Rad;
                float sx = Mathf.Sin(ang);
                float cz = Mathf.Cos(ang);
                Vector3 dir = new Vector3(sx, 0f, cz);
                verts[i * 2] = new Vector3(sx * topRad, halfH, cz * topRad);
                verts[i * 2 + 1] = new Vector3(sx * radius, -halfH, cz * radius);
                norms[i * 2] = dir;
                norms[i * 2 + 1] = dir;
                uvs[i * 2] = new Vector2(u, 1f);
                uvs[i * 2 + 1] = new Vector2(u, 0f);
            }

            int ti = 0;
            for (int i = 0; i < segments; i++)
            {
                int a = i * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
                tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
            }

            AttachProceduralMesh(inst, partName, parent, localPos, Quaternion.identity, verts, norms, uvs, tris, mat);
        }

        private static void AttachProceduralMesh(
            ActiveSlotInstance inst,
            string partName,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            Vector3[] verts,
            Vector3[] norms,
            Vector2[] uvs,
            int[] tris,
            Material mat)
        {
            var mesh = new Mesh
            {
                name = $"{LayerRootPrefix}Mesh_{partName}",
                hideFlags = HideFlags.HideAndDontSave
            };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            inst.OwnedMeshes.Add(mesh);

            var go = new GameObject(partName, typeof(MeshFilter), typeof(MeshRenderer))
            {
                hideFlags = HideFlags.DontSave
            };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
        }

        private static HumanBodyBones ResolveDefaultBoneForSlot(WardrobeLayerSlot slot)
        {
            return slot switch
            {
                WardrobeLayerSlot.Eyewear => HumanBodyBones.Head,
                WardrobeLayerSlot.Headwear => HumanBodyBones.Head,
                WardrobeLayerSlot.Neckwear => HumanBodyBones.Neck,
                _ => HumanBodyBones.UpperChest
            };
        }

        private static void ApplySlotDefaultSocketTransform(Transform tf, WardrobeLayerSlot slot, bool fallbackRootSpace)
        {
            tf.localRotation = Quaternion.identity;
            tf.localPosition = slot switch
            {
                WardrobeLayerSlot.Eyewear => fallbackRootSpace ? new Vector3(0f, 1.463f, 0.123f) : new Vector3(0f, 0.026f, 0.123f),
                WardrobeLayerSlot.Headwear => fallbackRootSpace ? new Vector3(0f, 1.62f, 0f) : new Vector3(0f, 0.185f, 0f),
                WardrobeLayerSlot.Neckwear => fallbackRootSpace ? new Vector3(0f, 1.375f, 0.01f) : new Vector3(0f, 0.02f, 0.01f),
                _ => fallbackRootSpace ? new Vector3(0f, 1.318f, 0f) : new Vector3(0f, 0.080f, 0f)
            };
        }

        private static void NormalizeImportedGlbBoundsLocalSpace(GameObject gltfGo, WardrobeLayerSlot slot)
        {
            Renderer[] rends = gltfGo.GetComponentsInChildren<Renderer>(true);
            if (rends == null || rends.Length == 0) return;

            bool hasBounds = false;
            Bounds combined = default;
            Matrix4x4 invRoot = gltfGo.transform.worldToLocalMatrix;

            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                Mesh m = null;
                if (r is SkinnedMeshRenderer smr) m = smr.sharedMesh;
                else if (r is MeshRenderer)
                {
                    MeshFilter mf = r.GetComponent<MeshFilter>();
                    if (mf != null) m = mf.sharedMesh;
                }
                if (m == null || m.vertexCount == 0) continue;

                Bounds mb = m.bounds;
                Matrix4x4 toRoot = invRoot * r.transform.localToWorldMatrix;
                Vector3 c = mb.center;
                Vector3 e = mb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sy = -1; sy <= 1; sy += 2)
                    {
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 pt = toRoot.MultiplyPoint3x4(new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z));
                            if (!hasBounds)
                            {
                                combined = new Bounds(pt, Vector3.zero);
                                hasBounds = true;
                            }
                            else
                            {
                                combined.Encapsulate(pt);
                            }
                        }
                    }
                }
            }

            if (!hasBounds) return;
            float maxExtent = Mathf.Max(combined.size.x, Mathf.Max(combined.size.y, combined.size.z));
            float maxAllowed = (slot == WardrobeLayerSlot.Eyewear || slot == WardrobeLayerSlot.Headwear) ? 0.28f : 0.38f;
            float scale = (maxExtent > maxAllowed && maxExtent > 1e-4f) ? (maxAllowed / maxExtent) : 1f;
            gltfGo.transform.localScale = Vector3.one * scale;
            gltfGo.transform.localPosition = -combined.center * scale;
        }

        private static Transform ResolveAttachBone(GameObject avatarRoot, HumanBodyBones bone)
        {
            if (avatarRoot == null) return null;
            Animator anim = avatarRoot.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.isHuman)
            {
                Transform t = anim.GetBoneTransform(bone);
                if (t != null) return t;
            }
            Vrm10Instance vrm = avatarRoot.GetComponentInChildren<Vrm10Instance>(true);
            if (vrm != null && vrm.TryGetBoneTransform(bone, out Transform vt) && vt != null)
            {
                return vt;
            }
            string fallbackName = bone switch
            {
                HumanBodyBones.Head => "J_Bip_C_Head",
                HumanBodyBones.Neck => "J_Bip_C_Neck",
                HumanBodyBones.UpperChest => "J_Bip_C_UpperChest",
                _ => "J_Bip_C_Chest"
            };
            return MiyukiAvatarPoseCompositor.FindDescendantRecursive(avatarRoot.transform, fallbackName);
        }

        private void DisposeSlotInstance(ActiveSlotInstance inst)
        {
            if (inst == null) return;

            if (inst.GltfInstance != null)
            {
                DisposeGltfInstanceSafe(inst.GltfInstance);
                inst.GltfInstance = null;
            }

            if (inst.RootObject != null)
            {
                DestroySafe(inst.RootObject);
                inst.RootObject = null;
            }

            for (int i = 0; i < inst.OwnedMaterials.Count; i++)
            {
                if (inst.OwnedMaterials[i] != null) DestroySafe(inst.OwnedMaterials[i]);
            }
            inst.OwnedMaterials.Clear();

            for (int i = 0; i < inst.OwnedMeshes.Count; i++)
            {
                if (inst.OwnedMeshes[i] != null) DestroySafe(inst.OwnedMeshes[i]);
            }
            inst.OwnedMeshes.Clear();

            _disposedLayerCount++;
        }

        private static void DisposeGltfInstanceSafe(RuntimeGltfInstance instance)
        {
            if (instance == null) return;
            try
            {
                instance.Dispose();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularWardrobeLayerManager] RuntimeGltfInstance dispose warning: {ex.Message}");
            }
            if (instance != null && instance.gameObject != null)
            {
                DestroySafe(instance.gameObject);
            }
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
