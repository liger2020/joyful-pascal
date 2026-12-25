using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum MiyukiOutfitId
    {
        HonorUniform = 0,
        DressShirt = 1,
        CozyKnit = 2,
        CrystalIdol = 3
    }

    /// <summary>
    /// Controls 0 ms instant toggling across Miyuki's 4 built-in outfits, 2 modular accessories
    /// (Study Glasses &amp; Snowflake Studio Headphones), outfit-scoped body occlusion, 0.35s ice-crystal
    /// frost shimmer FX, and opt-in Smart Auto-Attire coordination.
    /// </summary>
    [DisallowMultipleComponent]
    public class MiyukiWardrobeController : MonoBehaviour, IMiyukiDanceWardrobeHost
    {
        public const float ShimmerFxDurationSeconds = 0.35f;

        private static readonly string[] SharedAlwaysOnMeshTokens =
        {
            "Face",
            "Miyuki_CheekBlush",
            "Miyuki_HairBoots",
            "Body"
        };

        [Header("References")]
        [SerializeField] private MonoBehaviour bridge;
        [SerializeField] private GameObject avatarRoot;

        [Header("Current Wardrobe State")]
        [SerializeField] private MiyukiOutfitId currentOutfit = MiyukiOutfitId.HonorUniform;
        [SerializeField] private bool glassesEnabled;
        [SerializeField] private bool headphonesEnabled;
        [SerializeField] private bool smartAutoAttireEnabled;

        private IMiyukiWardrobeBridgeHost _bridgeHost;
        private MiyukiAvatarContext _context;
        private readonly Dictionary<string, GameObject> _meshObjects = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
        private readonly LiveFabricStudioController _fabricStudio = new LiveFabricStudioController();
        private readonly ModularWardrobeLayerManager _modularLayers = new ModularWardrobeLayerManager();
        private ResolvedAvatarRenderProfile _activeRenderProfile = ResolvedAvatarRenderProfile.AnimeToon;
        private bool _deskChairCollidersEnabled = true;

        private ParticleSystem _shimmerParticles;
        private Material _shimmerParticleMat;
        private Texture2D _shimmerSnowflakeTex;
        private GameObject _bondVelvetRibbonAccentGo;
        private Material _bondVelvetRibbonMat;
        private Material _bondVelvetCharmMat;
        private ParticleSystem _bondCrownAuraParticles;
        private bool _bondVelvetRibbonAccentEnabled;
        private bool _bondCrownAuraEnabled;
        private float _shimmerRemainingSeconds;
        private bool _isCrystalHoloDanceActive;
        private bool _isSpatialAsmrActive;
        private bool _isMusicPlaying;
        private bool _isNightPeriod;
        private bool _isAsmrRestActive;
        private bool _isPomodoroFocusActive;

        private IMiyukiWardrobeBridgeHost BridgeHost => _bridgeHost ??= bridge as IMiyukiWardrobeBridgeHost;

        public event Action<MiyukiOutfitId, bool, bool, bool> OnWardrobeChanged;
        public event Action OnWardrobeStudioChanged;
        public event Action<MiyukiFoleyKind, float> OnShimmerFoleyRequested;

        public MiyukiOutfitId CurrentOutfit => currentOutfit;
        public string CurrentOutfitKey => ToOutfitKey(currentOutfit);
        public bool GlassesEnabled => glassesEnabled;
        public bool HeadphonesEnabled => headphonesEnabled;
        public bool SmartAutoAttireEnabled => smartAutoAttireEnabled;
        public bool IsShimmerFxActive => _shimmerRemainingSeconds > 0f;
        public float ShimmerRemainingSeconds => _shimmerRemainingSeconds;
        public ParticleSystem ShimmerParticles => _shimmerParticles;
        public bool BondVelvetRibbonAccentEnabled => _bondVelvetRibbonAccentEnabled;
        public bool BondCrownAuraEnabled => _bondCrownAuraEnabled;
        public GameObject BondVelvetRibbonAccentObject => _bondVelvetRibbonAccentGo;
        public ParticleSystem BondCrownAuraParticles => _bondCrownAuraParticles;
        public LiveFabricStudioController FabricStudio => _fabricStudio;
        public ModularWardrobeLayerManager ModularLayers => _modularLayers;
        public FabricStudioProfile ActiveFabricProfile => _fabricStudio.ActiveProfile;
        public bool DeskChairCollidersEnabled => _deskChairCollidersEnabled;

        /// <summary>
        /// Toggles the additive Lv.6 Bond Velvet Starlight Ribbon wardrobe charm.
        /// All 4 base outfits and 2 base accessories remain 100% unlocked at Level 1.
        /// </summary>
        public void SetBondVelvetRibbonAccentEnabled(bool enabled)
        {
            _bondVelvetRibbonAccentEnabled = enabled;
            ResolveReferences();
            SyncBondRewardVisuals();
        }

        /// <summary>
        /// Toggles the additive Lv.8 Bond Idol Starlight Crown Aura particle accent.
        /// Automatically paused during Option 1 Visible-Hands ASMR to preserve cozy framing.
        /// </summary>
        public void SetBondCrownAuraEnabled(bool enabled)
        {
            _bondCrownAuraEnabled = enabled;
            ResolveReferences();
            SyncBondRewardVisuals();
        }

        private void Awake()
        {
            ResolveReferences();
            ApplyWardrobeVisibilityImmediate();
        }

        private void Update()
        {
            if (_shimmerRemainingSeconds > 0f)
            {
                _shimmerRemainingSeconds = Mathf.Max(0f, _shimmerRemainingSeconds - Time.unscaledDeltaTime);
            }
        }

        private void OnDestroy()
        {
            _fabricStudio.Dispose();
            _modularLayers.Dispose();
            CleanupShimmerResources();
        }

        public void BindContext(MiyukiAvatarContext context)
        {
            _context = context;
            if (context == null) return;

            if (context.BridgeBehaviour != null || context.WardrobeBridgeHost != null)
            {
                bridge = context.BridgeBehaviour ?? (context.WardrobeBridgeHost as MonoBehaviour);
                _bridgeHost = context.WardrobeBridgeHost ?? (bridge as IMiyukiWardrobeBridgeHost);
            }
            if (context.AvatarRoot != null && avatarRoot != context.AvatarRoot)
            {
                avatarRoot = context.AvatarRoot;
                _meshObjects.Clear();
            }
            ResolveReferences();
            if (_context.PoseCompositor != null)
            {
                _context.PoseCompositor.DeskChairCollidersEnabled = _deskChairCollidersEnabled;
            }
            if (avatarRoot != null)
            {
                _modularLayers.BindAvatarRoot(avatarRoot, _activeRenderProfile);
                _fabricStudio.ApplyProfile(avatarRoot, _fabricStudio.ActiveProfile, _activeRenderProfile);
                _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
            }
            ApplyWardrobeVisibilityImmediate();
        }

        private MonoBehaviour FindWardrobeBridgeHostComponent()
        {
            MonoBehaviour[] local = GetComponents<MonoBehaviour>();
            for (int i = 0; i < local.Length; i++)
            {
                if (local[i] is IMiyukiWardrobeBridgeHost) return local[i];
            }
            MonoBehaviour[] parents = GetComponentsInParent<MonoBehaviour>(true);
            for (int i = 0; i < parents.Length; i++)
            {
                if (parents[i] is IMiyukiWardrobeBridgeHost) return parents[i];
            }
            if (_context != null) return null;

            MonoBehaviour[] all = FindObjectsByType<MonoBehaviour>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] is IMiyukiWardrobeBridgeHost) return all[i];
            }
            return null;
        }

        public void ResolveReferences()
        {
            if (bridge == null)
            {
                bridge = _context != null
                    ? (_context.BridgeBehaviour ?? (_context.WardrobeBridgeHost as MonoBehaviour) ?? FindWardrobeBridgeHostComponent())
                    : FindWardrobeBridgeHostComponent();
            }
            _bridgeHost = _context?.WardrobeBridgeHost ?? (bridge as IMiyukiWardrobeBridgeHost);
            if (avatarRoot == null)
            {
                avatarRoot = _context?.AvatarRoot ?? _bridgeHost?.AvatarRootGameObject;
            }
            CacheMeshObjects();
        }

        public void RebindAvatarRoot(GameObject newAvatarRoot)
        {
            if (avatarRoot != newAvatarRoot)
            {
                CleanupShimmerResources();
            }
            avatarRoot = newAvatarRoot;
            _meshObjects.Clear();
            CacheMeshObjects();
            _modularLayers.BindAvatarRoot(avatarRoot, _activeRenderProfile);
            _fabricStudio.RebindAvatarRoot(avatarRoot, _activeRenderProfile);
            _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
            ApplyWardrobeVisibilityImmediate();
        }

        public void RefreshRenderStyleAndFabric(ResolvedAvatarRenderProfile renderProfile)
        {
            ResolveReferences();
            _activeRenderProfile = renderProfile;
            _modularLayers.OnRenderStyleChanged(renderProfile);
            if (avatarRoot != null)
            {
                _fabricStudio.OnRenderStyleApplied(avatarRoot, renderProfile);
                _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
            }
        }

        public void SetFabricPreset(string presetId, bool playShimmerFx = true)
        {
            SetFabricPreset(WardrobeStudioCatalog.ParsePresetId(presetId), playShimmerFx);
        }

        public void SetFabricPreset(FabricPresetId preset, bool playShimmerFx = true)
        {
            SetFabricProfile(WardrobeStudioCatalog.CreatePresetProfile(preset), playShimmerFx);
        }

        public void SetFabricProfile(FabricStudioProfile profile, bool playShimmerFx = false)
        {
            ResolveReferences();
            FabricStudioProfile clean = WardrobeStudioCatalog.SanitizeProfile(profile);
            if (avatarRoot != null)
            {
                _modularLayers.BindAvatarRoot(avatarRoot, _activeRenderProfile);
                _fabricStudio.ApplyProfile(avatarRoot, clean, _activeRenderProfile);
                _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
            }
            else
            {
                _fabricStudio.ApplyProfile(null, clean, _activeRenderProfile);
            }
            if (playShimmerFx)
            {
                TriggerFrostShimmerFx();
            }
            OnWardrobeStudioChanged?.Invoke();
        }

        public void ResetFabricProfile(bool playShimmerFx = false)
        {
            ResolveReferences();
            _fabricStudio.ResetToDefault(avatarRoot, _activeRenderProfile);
            _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
            if (playShimmerFx)
            {
                TriggerFrostShimmerFx();
            }
            OnWardrobeStudioChanged?.Invoke();
        }

        public bool SetModularAccessory(string slotName, string accessoryId, bool playShimmerFx = false)
        {
            WardrobeLayerSlot slot = WardrobeStudioCatalog.ParseLayerSlot(slotName);
            BuiltInAccessoryId id = WardrobeStudioCatalog.NormalizeAccessoryForSlot(slot, accessoryId);
            return SetModularAccessory(slot, id, playShimmerFx);
        }

        public bool SetModularAccessory(WardrobeLayerSlot slot, BuiltInAccessoryId accessoryId, bool playShimmerFx = false)
        {
            ResolveReferences();
            if (avatarRoot != null)
            {
                _modularLayers.BindAvatarRoot(avatarRoot, _activeRenderProfile);
            }
            bool ok = _modularLayers.EquipBuiltInAccessory(slot, accessoryId);
            if (ok)
            {
                _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
                if (playShimmerFx && accessoryId != BuiltInAccessoryId.None)
                {
                    TriggerFrostShimmerFx();
                }
                OnWardrobeStudioChanged?.Invoke();
            }
            return ok;
        }

        public Task<ModularAccessoryLoadResult> ImportModularGlbAccessoryAsync(
            WardrobeLayerSlot slot,
            string glbPath,
            CancellationToken ct = default)
        {
            ResolveReferences();
            if (avatarRoot != null)
            {
                _modularLayers.BindAvatarRoot(avatarRoot, _activeRenderProfile);
            }
            return FinishModularGlbImportAsync(_modularLayers.EquipCustomGlbAsync(slot, glbPath, ct));
        }

        public Task<ModularAccessoryLoadResult> ImportValidatedModularGlbBytesAsync(
            WardrobeLayerSlot slot,
            string sourcePathForLabel,
            byte[] validatedGlbBytes,
            string displayNameOverride = null,
            CancellationToken ct = default)
        {
            ResolveReferences();
            if (avatarRoot != null)
            {
                _modularLayers.BindAvatarRoot(avatarRoot, _activeRenderProfile);
            }
            return FinishModularGlbImportAsync(_modularLayers.EquipValidatedGlbBytesAsync(
                slot,
                sourcePathForLabel,
                validatedGlbBytes,
                displayNameOverride,
                ct));
        }

        private async Task<ModularAccessoryLoadResult> FinishModularGlbImportAsync(Task<ModularAccessoryLoadResult> loadTask)
        {
            ModularAccessoryLoadResult res = await loadTask;
            if (res.Success)
            {
                _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
                TriggerFrostShimmerFx();
                OnWardrobeStudioChanged?.Invoke();
            }
            return res;
        }

        public void ClearModularAccessory(string slotName)
        {
            ClearModularAccessory(WardrobeStudioCatalog.ParseLayerSlot(slotName));
        }

        public void ClearModularAccessory(WardrobeLayerSlot slot)
        {
            _modularLayers.ClearSlot(slot);
            OnWardrobeStudioChanged?.Invoke();
        }

        public void SetDeskChairCollidersEnabled(bool enabled)
        {
            _deskChairCollidersEnabled = enabled;
            if (_context?.PoseCompositor != null)
            {
                _context.PoseCompositor.DeskChairCollidersEnabled = enabled;
                if (avatarRoot != null && _context.PoseHost != null)
                {
                    _context.PoseCompositor.StepSeatedStageColliders(avatarRoot.transform, _context.PoseHost.IsSeatedMode);
                }
            }
            OnWardrobeStudioChanged?.Invoke();
        }

        public WardrobeStudioDiagnostics GetWardrobeStudioDiagnostics()
        {
            FabricStudioProfile active = _fabricStudio.ActiveProfile;
            int stageGroups = _context?.PoseCompositor != null ? _context.PoseCompositor.StageColliderGroupCount : 0;
            return new WardrobeStudioDiagnostics(
                active.presetId,
                active.weaveMode,
                _fabricStudio.IsNeutralDefault,
                _fabricStudio.LastCustomMaterialCount,
                _fabricStudio.LastProtectedMaterialCount,
                _modularLayers.ActiveLayerCount,
                _modularLayers.DisposedLayerCount,
                _deskChairCollidersEnabled,
                stageGroups);
        }

        public static MiyukiOutfitId ParseOutfitId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return MiyukiOutfitId.HonorUniform;
            string clean = raw.Trim().ToLowerInvariant().Replace(" ", "_").Replace("-", "_");
            if (clean.Contains("shirt") || clean.Contains("jacket_off")) return MiyukiOutfitId.DressShirt;
            if (clean.Contains("cozy") || clean.Contains("knit") || clean.Contains("lounge")) return MiyukiOutfitId.CozyKnit;
            if (clean.Contains("crystal") || clean.Contains("idol") || clean.Contains("stage")) return MiyukiOutfitId.CrystalIdol;
            return MiyukiOutfitId.HonorUniform;
        }

        public static string ToOutfitKey(MiyukiOutfitId id)
        {
            return id switch
            {
                MiyukiOutfitId.DressShirt => "dress_shirt",
                MiyukiOutfitId.CozyKnit => "cozy_knit",
                MiyukiOutfitId.CrystalIdol => "crystal_idol",
                _ => "honor"
            };
        }

        public static string ToOutfitDisplayName(MiyukiOutfitId id)
        {
            return id switch
            {
                MiyukiOutfitId.DressShirt => "Jacket-Off Shirt",
                MiyukiOutfitId.CozyKnit => "Cozy Knit",
                MiyukiOutfitId.CrystalIdol => "Crystal Idol",
                _ => "Honor Uniform"
            };
        }

        public void ApplySettingsState(string outfitKey, bool glasses, bool headphones, bool smartAutoAttire)
        {
            currentOutfit = ParseOutfitId(outfitKey);
            glassesEnabled = glasses;
            headphonesEnabled = headphones;
            smartAutoAttireEnabled = smartAutoAttire;
            ApplyWardrobeVisibilityImmediate();
            RaiseChanged();
        }

        public void UpdateExternalAutoAttireContext(
            bool? isPomodoroFocusActive = null,
            bool? isSpatialAsmrActive = null,
            bool? isMusicPlaying = null,
            bool? isNightPeriod = null,
            bool? isAsmrRestActive = null,
            bool? isCrystalHoloDanceActive = null,
            bool evaluateNow = true,
            bool playShimmerFx = true)
        {
            if (isPomodoroFocusActive.HasValue) _isPomodoroFocusActive = isPomodoroFocusActive.Value;
            if (isSpatialAsmrActive.HasValue) _isSpatialAsmrActive = isSpatialAsmrActive.Value;
            if (isMusicPlaying.HasValue) _isMusicPlaying = isMusicPlaying.Value;
            if (isNightPeriod.HasValue) _isNightPeriod = isNightPeriod.Value;
            if (isAsmrRestActive.HasValue) _isAsmrRestActive = isAsmrRestActive.Value;
            if (isCrystalHoloDanceActive.HasValue) _isCrystalHoloDanceActive = isCrystalHoloDanceActive.Value;

            if (evaluateNow && smartAutoAttireEnabled)
            {
                EvaluateSmartAutoAttire(playShimmerFx);
            }
        }

        public void SetOutfit(string outfitKeyOrName, bool playShimmerFx = true)
        {
            SetOutfit(ParseOutfitId(outfitKeyOrName), playShimmerFx);
        }

        public void SetOutfit(MiyukiOutfitId outfit, bool playShimmerFx = true)
        {
            bool changed = currentOutfit != outfit;
            currentOutfit = outfit;
            ApplyWardrobeVisibilityImmediate();
            if (playShimmerFx && changed)
            {
                TriggerFrostShimmerFx();
            }
            RaiseChanged();
        }

        public void SetGlassesEnabled(bool enabled, bool playShimmerFx = false)
        {
            bool changed = glassesEnabled != enabled;
            glassesEnabled = enabled;
            ApplyWardrobeVisibilityImmediate();
            if (playShimmerFx && changed)
            {
                TriggerFrostShimmerFx();
            }
            RaiseChanged();
        }

        public void SetHeadphonesEnabled(bool enabled, bool playShimmerFx = false)
        {
            bool changed = headphonesEnabled != enabled;
            headphonesEnabled = enabled;
            ApplyWardrobeVisibilityImmediate();
            if (playShimmerFx && changed)
            {
                TriggerFrostShimmerFx();
            }
            RaiseChanged();
        }

        public void SetAccessories(bool glasses, bool headphones)
        {
            if (glassesEnabled == glasses && headphonesEnabled == headphones) return;
            glassesEnabled = glasses;
            headphonesEnabled = headphones;
            ApplyWardrobeVisibilityImmediate();
            RaiseChanged();
        }

        public void SetSmartAutoAttireEnabled(bool enabled, bool evaluateNow = true)
        {
            if (smartAutoAttireEnabled == enabled && !evaluateNow) return;
            smartAutoAttireEnabled = enabled;
            if (enabled && evaluateNow)
            {
                EvaluateSmartAutoAttire(playShimmerFx: true);
            }
            else
            {
                RaiseChanged();
            }
        }

        public void SetAsmrPreviewVisualState(bool isAsmrRestActive)
        {
            _isAsmrRestActive = isAsmrRestActive;
            _modularLayers.SetAsmrRestActive(isAsmrRestActive);
            SyncBondRewardVisuals();
        }

        public void NotifyActivityChanged(MiyukiActivityState activity)
        {
            _isAsmrRestActive = activity == MiyukiActivityState.AsmrHeadRest;
            _modularLayers.SetAsmrRestActive(_isAsmrRestActive);
            SyncBondRewardVisuals();
            if (smartAutoAttireEnabled)
            {
                EvaluateSmartAutoAttire(playShimmerFx: true);
            }
        }

        public void NotifyDanceModeChanged(bool active, bool isCrystalHoloStage)
        {
            _isCrystalHoloDanceActive = active && isCrystalHoloStage;
            if (smartAutoAttireEnabled)
            {
                EvaluateSmartAutoAttire(playShimmerFx: true);
            }
        }

        public void TriggerFrostShimmerFx()
        {
            ResolveReferences();
            _shimmerRemainingSeconds = ShimmerFxDurationSeconds;
            BridgeHost?.TriggerWardrobeShimmerPulse(ShimmerFxDurationSeconds);
            OnShimmerFoleyRequested?.Invoke(MiyukiFoleyKind.WardrobeShimmer, 0.85f);

            EnsureShimmerParticlesBuilt();
            if (_shimmerParticles != null)
            {
                _shimmerParticles.Clear(true);
                _shimmerParticles.Play(true);
                if (!Application.isPlaying)
                {
                    _shimmerParticles.Simulate(0.10f, true, true);
                }
            }
        }

        public bool IsMeshObjectActive(string meshNameToken)
        {
            ResolveReferences();
            foreach (var kvp in _meshObjects)
            {
                if (kvp.Key.IndexOf(meshNameToken, StringComparison.OrdinalIgnoreCase) >= 0 && kvp.Value != null)
                {
                    return kvp.Value.activeSelf;
                }
            }
            return false;
        }

        public void ApplyWardrobeVisibilityImmediate()
        {
            ResolveReferences();
            if (_meshObjects.Count == 0) return;

            bool isHonor = currentOutfit == MiyukiOutfitId.HonorUniform;
            bool isDressShirt = currentOutfit == MiyukiOutfitId.DressShirt;
            bool isCozyKnit = currentOutfit == MiyukiOutfitId.CozyKnit;
            bool isCrystalIdol = currentOutfit == MiyukiOutfitId.CrystalIdol;

            // 1. Outfit Meshes
            SetMeshActive("Miyuki_Uniform", isHonor);
            SetMeshActive("Miyuki_Sheer", isHonor);
            SetMeshActive("Miyuki_BloomCrests", isHonor);
            SetMeshActive("Miyuki_Boots_Honor", isHonor || isDressShirt);
            SetMeshActive("Miyuki_Outfit_DressShirt", isDressShirt);
            SetMeshActive("Miyuki_Outfit_CozyKnit", isCozyKnit);
            SetMeshActive("Miyuki_Outfit_CrystalIdol", isCrystalIdol);

            // 2. Outfit-Scoped Body Occlusion (prevents skin-through-cloth clipping in every pose)
            SetMeshActive("Body_Skin_Calves", isHonor || isDressShirt);
            SetMeshActive("Body_Skin_KnitThighs", isCozyKnit);
            SetMeshActive("Body_Skin_IdolLimbs", isCrystalIdol);

            // 3. Modular Head Accessories
            SetMeshActive("Miyuki_Acc_Glasses", glassesEnabled);
            SetMeshActive("Miyuki_Acc_Headphones", headphonesEnabled);

            // 4. Shared character meshes stay active (exact match so occluded Body_Skin_* never re-enables)
            for (int i = 0; i < SharedAlwaysOnMeshTokens.Length; i++)
            {
                SetMeshExactActive(SharedAlwaysOnMeshTokens[i], true);
            }

            // Re-apply active Sit_Chair_Drape / Lean_Desk_Drape / Body_* weights immediately
            BridgeHost?.RefreshDrapeAndBodyMorphs();
            SyncBondRewardVisuals();
        }

        private void SyncBondRewardVisuals()
        {
            if (avatarRoot == null) return;

            bool showRibbon = _bondVelvetRibbonAccentEnabled && !_isAsmrRestActive;
            if (showRibbon && _bondVelvetRibbonAccentGo == null)
            {
                BuildBondVelvetRibbonAccent();
            }
            if (_bondVelvetRibbonAccentGo != null)
            {
                UpdateBondVelvetRibbonPlacementForOutfit();
                _bondVelvetRibbonAccentGo.SetActive(showRibbon);
            }

            bool showCrownAura = _bondCrownAuraEnabled && !_isAsmrRestActive;
            if (showCrownAura && _bondCrownAuraParticles == null)
            {
                EnsureBondCrownAuraBuilt();
            }
            if (_bondCrownAuraParticles != null)
            {
                if (showCrownAura)
                {
                    if (!_bondCrownAuraParticles.isPlaying)
                    {
                        _bondCrownAuraParticles.Play(true);
                    }
                }
                else
                {
                    _bondCrownAuraParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }
        }

        private void UpdateBondVelvetRibbonPlacementForOutfit()
        {
            if (_bondVelvetRibbonAccentGo == null || avatarRoot == null) return;
            bool attachedToRoot = _bondVelvetRibbonAccentGo.transform.parent == avatarRoot.transform;
            if (attachedToRoot)
            {
                _bondVelvetRibbonAccentGo.transform.localPosition = new Vector3(-0.056f, 1.24f, 0.12f);
                return;
            }

            // Place cleanly on Miyuki's upper-right collar/lapel (opposite Honor Uniform's left-chest crest)
            // with per-outfit depth clearance so bulky knit sweaters and fitted shirts stay clip-free.
            Vector3 offset = currentOutfit switch
            {
                MiyukiOutfitId.CozyKnit => new Vector3(-0.052f, 0.024f, 0.146f),
                MiyukiOutfitId.DressShirt => new Vector3(-0.052f, 0.064f, 0.104f),
                MiyukiOutfitId.CrystalIdol => new Vector3(-0.054f, 0.066f, 0.112f),
                _ => new Vector3(-0.056f, 0.068f, 0.116f)
            };
            _bondVelvetRibbonAccentGo.transform.localPosition = offset;
            _bondVelvetRibbonAccentGo.transform.localRotation = Quaternion.Euler(8f, -14f, 5f);
        }

        private void BuildBondVelvetRibbonAccent()
        {
            if (avatarRoot == null) return;
            Transform attachParent = avatarRoot.transform;
            Animator anim = avatarRoot.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.isHuman)
            {
                Transform chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
                if (chest != null) attachParent = chest;
            }

            var root = new GameObject("MiyukiBondVelvetRibbonAccent")
            {
                hideFlags = HideFlags.DontSave
            };
            root.transform.SetParent(attachParent, false);

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (litShader != null)
            {
                _bondVelvetRibbonMat = new Material(litShader) { hideFlags = HideFlags.HideAndDontSave };
                if (_bondVelvetRibbonMat.HasProperty("_BaseColor")) _bondVelvetRibbonMat.SetColor("_BaseColor", new Color(0.72f, 0.15f, 0.34f, 1f));
                if (_bondVelvetRibbonMat.HasProperty("_Color")) _bondVelvetRibbonMat.SetColor("_Color", new Color(0.72f, 0.15f, 0.34f, 1f));
                if (_bondVelvetRibbonMat.HasProperty("_EmissionColor"))
                {
                    _bondVelvetRibbonMat.EnableKeyword("_EMISSION");
                    _bondVelvetRibbonMat.SetColor("_EmissionColor", new Color(0.16f, 0.03f, 0.07f, 1f));
                }
                _bondVelvetCharmMat = new Material(litShader) { hideFlags = HideFlags.HideAndDontSave };
                if (_bondVelvetCharmMat.HasProperty("_BaseColor")) _bondVelvetCharmMat.SetColor("_BaseColor", new Color(1.00f, 0.88f, 0.46f, 1f));
                if (_bondVelvetCharmMat.HasProperty("_Color")) _bondVelvetCharmMat.SetColor("_Color", new Color(1.00f, 0.88f, 0.46f, 1f));
                if (_bondVelvetCharmMat.HasProperty("_EmissionColor"))
                {
                    _bondVelvetCharmMat.EnableKeyword("_EMISSION");
                    _bondVelvetCharmMat.SetColor("_EmissionColor", new Color(0.28f, 0.22f, 0.06f, 1f));
                }
            }

            CreateRibbonPiece("RibbonWingL", root.transform, new Vector3(-0.017f, 0f, 0f), new Vector3(0.025f, 0.013f, 0.007f), Quaternion.Euler(0f, 0f, 16f), _bondVelvetRibbonMat);
            CreateRibbonPiece("RibbonWingR", root.transform, new Vector3(0.017f, 0f, 0f), new Vector3(0.025f, 0.013f, 0.007f), Quaternion.Euler(0f, 0f, -16f), _bondVelvetRibbonMat);
            CreateRibbonPiece("RibbonTailL", root.transform, new Vector3(-0.009f, -0.013f, -0.001f), new Vector3(0.009f, 0.022f, 0.005f), Quaternion.Euler(0f, 0f, -18f), _bondVelvetRibbonMat);
            CreateRibbonPiece("RibbonTailR", root.transform, new Vector3(0.009f, -0.013f, -0.001f), new Vector3(0.009f, 0.022f, 0.005f), Quaternion.Euler(0f, 0f, 18f), _bondVelvetRibbonMat);
            CreateRibbonPiece("RibbonStarCharm", root.transform, new Vector3(0f, 0f, 0.003f), new Vector3(0.011f, 0.011f, 0.008f), Quaternion.Euler(0f, 0f, 45f), _bondVelvetCharmMat);
            root.SetActive(false);
            _bondVelvetRibbonAccentGo = root;
            UpdateBondVelvetRibbonPlacementForOutfit();
        }

        private static void CreateRibbonPiece(string name, Transform parent, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.hideFlags = HideFlags.DontSave;
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            if (mat != null)
            {
                var r = go.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = mat;
            }
        }

        private void EnsureBondCrownAuraBuilt()
        {
            if (_bondCrownAuraParticles != null || avatarRoot == null) return;
            EnsureShimmerParticlesBuilt();

            Transform attachParent = avatarRoot.transform;
            Animator anim = avatarRoot.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.isHuman)
            {
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                if (head != null) attachParent = head;
            }

            var go = new GameObject("MiyukiBondCrownAuraFx")
            {
                hideFlags = HideFlags.DontSave
            };
            go.SetActive(false);
            go.transform.SetParent(attachParent, false);
            go.transform.localPosition = attachParent == avatarRoot.transform
                ? new Vector3(0f, 1.56f, 0.02f)
                : new Vector3(0f, 0.19f, 0.01f);

            _bondCrownAuraParticles = go.AddComponent<ParticleSystem>();
            _bondCrownAuraParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _bondCrownAuraParticles.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 2.4f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.04f, 0.11f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.022f, 0.044f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.00f, 0.91f, 0.62f, 0.80f),
                new Color(0.74f, 0.94f, 1.00f, 0.80f));
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 28;

            var emission = _bondCrownAuraParticles.emission;
            emission.enabled = true;
            emission.rateOverTime = 10f;

            var shape = _bondCrownAuraParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.17f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var psRend = go.GetComponent<ParticleSystemRenderer>();
            if (psRend != null && _shimmerParticleMat != null)
            {
                psRend.sharedMaterial = _shimmerParticleMat;
                psRend.renderMode = ParticleSystemRenderMode.Billboard;
            }
            go.SetActive(true);
            _bondCrownAuraParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private void EvaluateSmartAutoAttire(bool playShimmerFx)
        {
            if (!smartAutoAttireEnabled) return;

            MiyukiOutfitId targetOutfit = currentOutfit;
            if (_isCrystalHoloDanceActive)
            {
                targetOutfit = MiyukiOutfitId.CrystalIdol;
            }
            else if (_isAsmrRestActive || _isNightPeriod)
            {
                targetOutfit = MiyukiOutfitId.CozyKnit;
            }

            bool desiredGlasses = glassesEnabled || _isPomodoroFocusActive;
            bool desiredHeadphones = headphonesEnabled || _isSpatialAsmrActive || _isMusicPlaying || _isAsmrRestActive;

            bool outfitChanged = currentOutfit != targetOutfit;
            bool glassesChanged = glassesEnabled != desiredGlasses;
            bool headphonesChanged = headphonesEnabled != desiredHeadphones;
            if (!outfitChanged && !glassesChanged && !headphonesChanged) return;

            currentOutfit = targetOutfit;
            glassesEnabled = desiredGlasses;
            headphonesEnabled = desiredHeadphones;

            ApplyWardrobeVisibilityImmediate();
            if (playShimmerFx && outfitChanged)
            {
                TriggerFrostShimmerFx();
            }
            RaiseChanged();
        }

        private void RaiseChanged()
        {
            OnWardrobeChanged?.Invoke(currentOutfit, glassesEnabled, headphonesEnabled, smartAutoAttireEnabled);
        }

        private void CacheMeshObjects()
        {
            if (avatarRoot == null) return;
            _meshObjects.Clear();
            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || r.gameObject == null) continue;
                if (IsInsideModularLayerSubtree(r.transform, avatarRoot.transform)) continue;
                if (!_meshObjects.ContainsKey(r.gameObject.name))
                {
                    _meshObjects[r.gameObject.name] = r.gameObject;
                }
            }
        }

        private static bool IsInsideModularLayerSubtree(Transform candidate, Transform stopAt)
        {
            Transform cur = candidate;
            while (cur != null && cur != stopAt)
            {
                if (cur.name.StartsWith(ModularWardrobeLayerManager.LayerRootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                cur = cur.parent;
            }
            return false;
        }

        private void SetMeshExactActive(string exactName, bool active)
        {
            if (_meshObjects.TryGetValue(exactName, out GameObject exactGo) && exactGo != null)
            {
                if (exactGo.activeSelf != active) exactGo.SetActive(active);
                return;
            }
            foreach (var kvp in _meshObjects)
            {
                if (kvp.Key.StartsWith(exactName + ".", StringComparison.OrdinalIgnoreCase) && kvp.Value != null)
                {
                    if (kvp.Value.activeSelf != active) kvp.Value.SetActive(active);
                }
            }
        }

        private void SetMeshActive(string exactOrPrefix, bool active)
        {
            if (_meshObjects.TryGetValue(exactOrPrefix, out GameObject exactGo) && exactGo != null)
            {
                if (exactGo.activeSelf != active) exactGo.SetActive(active);
                return;
            }
            foreach (var kvp in _meshObjects)
            {
                if (kvp.Key.StartsWith(exactOrPrefix, StringComparison.OrdinalIgnoreCase) && kvp.Value != null)
                {
                    if (kvp.Value.activeSelf != active) kvp.Value.SetActive(active);
                }
            }
        }

        private void EnsureShimmerParticlesBuilt()
        {
            if (_shimmerParticles != null || avatarRoot == null) return;

            Transform existing = avatarRoot.transform.Find("MiyukiWardrobeShimmerFx");
            if (existing != null)
            {
                _shimmerParticles = existing.GetComponent<ParticleSystem>();
                if (_shimmerParticles != null) return;
            }

            var go = new GameObject("MiyukiWardrobeShimmerFx")
            {
                hideFlags = HideFlags.DontSave
            };
            go.SetActive(false);
            go.transform.SetParent(avatarRoot.transform, false);
            go.transform.localPosition = new Vector3(0f, 1.05f, 0.04f);

            _shimmerParticles = go.AddComponent<ParticleSystem>();
            _shimmerParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _shimmerParticles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = ShimmerFxDurationSeconds;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.24f, ShimmerFxDurationSeconds);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 1.15f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.085f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.65f, 0.94f, 1.0f, 0.95f),
                new Color(1.0f, 1.0f, 1.0f, 0.95f));
            main.gravityModifier = -0.18f;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 48;

            var emission = _shimmerParticles.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 32) });

            var shape = _shimmerParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 35f;
            shape.radius = 0.24f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var colOverLife = _shimmerParticles.colorOverLifetime;
            colOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.70f, 0.96f, 1.0f), 0f),
                    new GradientColorKey(Color.white, 0.45f),
                    new GradientColorKey(new Color(0.45f, 0.86f, 1.0f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.18f),
                    new GradientAlphaKey(0f, 1f)
                });
            colOverLife.color = new ParticleSystem.MinMaxGradient(grad);

            _shimmerSnowflakeTex = BuildSnowflakeTexture();
            Shader partShader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default");
            if (partShader != null)
            {
                _shimmerParticleMat = new Material(partShader) { hideFlags = HideFlags.HideAndDontSave };
                if (_shimmerParticleMat.HasProperty("_BaseMap")) _shimmerParticleMat.SetTexture("_BaseMap", _shimmerSnowflakeTex);
                if (_shimmerParticleMat.HasProperty("_MainTex")) _shimmerParticleMat.SetTexture("_MainTex", _shimmerSnowflakeTex);
                _shimmerParticleMat.mainTexture = _shimmerSnowflakeTex;
                if (_shimmerParticleMat.HasProperty("_Surface")) _shimmerParticleMat.SetFloat("_Surface", 1f);
                if (_shimmerParticleMat.HasProperty("_Blend")) _shimmerParticleMat.SetFloat("_Blend", 2f);
                if (_shimmerParticleMat.HasProperty("_SrcBlend")) _shimmerParticleMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (_shimmerParticleMat.HasProperty("_DstBlend")) _shimmerParticleMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                if (_shimmerParticleMat.HasProperty("_ZWrite")) _shimmerParticleMat.SetFloat("_ZWrite", 0f);
                _shimmerParticleMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _shimmerParticleMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }

            var psRend = go.GetComponent<ParticleSystemRenderer>();
            if (psRend != null && _shimmerParticleMat != null)
            {
                psRend.sharedMaterial = _shimmerParticleMat;
                psRend.renderMode = ParticleSystemRenderMode.Billboard;
            }
            go.SetActive(true);
            _shimmerParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private static Texture2D BuildSnowflakeTexture()
        {
            const int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, mipChain: false)
            {
                name = "MiyukiWardrobeSnowflakeTex",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            float half = (sz - 1) * 0.5f;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    float arm = Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 3f)), 10f);
                    float core = Mathf.Exp(-r * r * 14f);
                    float crystal = Mathf.Clamp01(arm * Mathf.Clamp01(1f - r) * 1.1f + core * 0.85f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, crystal));
                }
            }
            tex.Apply();
            return tex;
        }

        private void CleanupShimmerResources()
        {
            if (_shimmerParticles != null)
            {
                GameObject fxGo = _shimmerParticles.gameObject;
                _shimmerParticles = null;
                if (fxGo != null)
                {
                    if (Application.isPlaying) Destroy(fxGo);
                    else DestroyImmediate(fxGo);
                }
            }
            if (_shimmerParticleMat != null)
            {
                if (Application.isPlaying) Destroy(_shimmerParticleMat);
                else DestroyImmediate(_shimmerParticleMat);
                _shimmerParticleMat = null;
            }
            if (_shimmerSnowflakeTex != null)
            {
                if (Application.isPlaying) Destroy(_shimmerSnowflakeTex);
                else DestroyImmediate(_shimmerSnowflakeTex);
                _shimmerSnowflakeTex = null;
            }
            if (_bondCrownAuraParticles != null)
            {
                GameObject auraGo = _bondCrownAuraParticles.gameObject;
                _bondCrownAuraParticles = null;
                if (auraGo != null)
                {
                    if (Application.isPlaying) Destroy(auraGo);
                    else DestroyImmediate(auraGo);
                }
            }
            if (_bondVelvetRibbonAccentGo != null)
            {
                if (Application.isPlaying) Destroy(_bondVelvetRibbonAccentGo);
                else DestroyImmediate(_bondVelvetRibbonAccentGo);
                _bondVelvetRibbonAccentGo = null;
            }
            if (_bondVelvetRibbonMat != null)
            {
                if (Application.isPlaying) Destroy(_bondVelvetRibbonMat);
                else DestroyImmediate(_bondVelvetRibbonMat);
                _bondVelvetRibbonMat = null;
            }
            if (_bondVelvetCharmMat != null)
            {
                if (Application.isPlaying) Destroy(_bondVelvetCharmMat);
                else DestroyImmediate(_bondVelvetCharmMat);
                _bondVelvetCharmMat = null;
            }
        }
    }
}
