using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using UnityEngine;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Avatar
{
    public enum MiyukiOutfitId
    {
        HonorUniform = 0,
        DressShirt = 1,
        CozyKnit = 2,
        CrystalIdol = 3
    }

    public readonly struct WardrobeChangedEvent
    {
        public readonly MiyukiOutfitId OutfitId;
        public readonly bool GlassesEnabled;
        public readonly bool HeadphonesEnabled;
        public readonly bool SmartAutoAttireEnabled;

        public WardrobeChangedEvent(
            MiyukiOutfitId outfitId,
            bool glassesEnabled,
            bool headphonesEnabled,
            bool smartAutoAttireEnabled)
        {
            OutfitId = outfitId;
            GlassesEnabled = glassesEnabled;
            HeadphonesEnabled = headphonesEnabled;
            SmartAutoAttireEnabled = smartAutoAttireEnabled;
        }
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
        [SerializeField] private MiyukiUnityBridge bridge;
        [SerializeField] private GameObject avatarRoot;

        [Header("Current Wardrobe State")]
        [SerializeField] private MiyukiOutfitId currentOutfit = MiyukiOutfitId.HonorUniform;
        [SerializeField] private bool glassesEnabled;
        [SerializeField] private bool headphonesEnabled;
        [SerializeField] private bool smartAutoAttireEnabled;

        private CompanionEventBus _eventBus;
        private readonly Dictionary<string, GameObject> _meshObjects = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);

        private ParticleSystem _shimmerParticles;
        private Material _shimmerParticleMat;
        private Texture2D _shimmerSnowflakeTex;
        private float _shimmerRemainingSeconds;
        private bool _isCrystalHoloDanceActive;
        private bool _isSpatialAsmrActive;
        private bool _isMusicPlaying;
        private bool _isNightPeriod;
        private bool _isAsmrRestActive;
        private bool _isPomodoroFocusActive;

        public event Action<MiyukiOutfitId, bool, bool, bool> OnWardrobeChanged;

        public MiyukiOutfitId CurrentOutfit => currentOutfit;
        public string CurrentOutfitKey => ToOutfitKey(currentOutfit);
        public bool GlassesEnabled => glassesEnabled;
        public bool HeadphonesEnabled => headphonesEnabled;
        public bool SmartAutoAttireEnabled => smartAutoAttireEnabled;
        public bool IsShimmerFxActive => _shimmerRemainingSeconds > 0f;
        public float ShimmerRemainingSeconds => _shimmerRemainingSeconds;
        public ParticleSystem ShimmerParticles => _shimmerParticles;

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
            UnbindEventBus();
            CleanupShimmerResources();
        }

        public void ResolveReferences()
        {
            if (bridge == null)
            {
                bridge = GetComponent<MiyukiUnityBridge>() ?? GetComponentInParent<MiyukiUnityBridge>() ?? FindAnyObjectByType<MiyukiUnityBridge>();
            }
            if (avatarRoot == null && bridge != null)
            {
                avatarRoot = bridge.AvatarRoot;
            }
            CacheMeshObjects();
        }

        public void RebindAvatarRoot(GameObject newAvatarRoot)
        {
            avatarRoot = newAvatarRoot;
            _meshObjects.Clear();
            CacheMeshObjects();
            ApplyWardrobeVisibilityImmediate();
        }

        public void BindEventBus(CompanionEventBus eventBus)
        {
            UnbindEventBus();
            _eventBus = eventBus;
            if (_eventBus != null)
            {
                _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Subscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
                _eventBus.Subscribe<SoundscapeStateChangedEvent>(HandleSoundscapeStateChanged);
            }
            if (bridge?.EnvironmentDirector != null)
            {
                bridge.EnvironmentDirector.OnWorkPeriodChanged -= HandleWorkPeriodChanged;
                bridge.EnvironmentDirector.OnWorkPeriodChanged += HandleWorkPeriodChanged;
                _isNightPeriod = bridge.EnvironmentDirector.ResolvedWorkPeriod == WorkPeriod.Night;
            }
        }

        public void UnbindEventBus()
        {
            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Unsubscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
                _eventBus.Unsubscribe<SoundscapeStateChangedEvent>(HandleSoundscapeStateChanged);
                _eventBus = null;
            }
            if (bridge?.EnvironmentDirector != null)
            {
                bridge.EnvironmentDirector.OnWorkPeriodChanged -= HandleWorkPeriodChanged;
            }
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

        public void ApplyFromSettings(DesktopSettingsDto settings)
        {
            if (settings == null) return;
            currentOutfit = ParseOutfitId(settings.activeOutfitId);
            glassesEnabled = settings.accessoryGlassesEnabled;
            headphonesEnabled = settings.accessoryHeadphonesEnabled;
            smartAutoAttireEnabled = settings.smartAutoAttireEnabled;
            ApplyWardrobeVisibilityImmediate();
            RaiseChanged();
        }

        public void WriteToSettings(DesktopSettingsDto settings)
        {
            if (settings == null) return;
            settings.activeOutfitId = CurrentOutfitKey;
            settings.accessoryGlassesEnabled = glassesEnabled;
            settings.accessoryHeadphonesEnabled = headphonesEnabled;
            settings.smartAutoAttireEnabled = smartAutoAttireEnabled;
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

        public void NotifyActivityChanged(MiyukiActivityState activity)
        {
            _isAsmrRestActive = activity == MiyukiActivityState.AsmrHeadRest;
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
            bridge?.TriggerWardrobeShimmerPulse(ShimmerFxDurationSeconds);
            _eventBus?.Publish(new FoleyRequestedEvent(FoleyCategory.WardrobeShimmer, 0.85f));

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
            bridge?.RefreshDrapeAndBodyMorphs();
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

            bool outfitChanged = currentOutfit != targetOutfit;
            currentOutfit = targetOutfit;
            if (_isPomodoroFocusActive)
            {
                glassesEnabled = true;
            }
            if (_isSpatialAsmrActive || _isMusicPlaying || _isAsmrRestActive)
            {
                headphonesEnabled = true;
            }

            ApplyWardrobeVisibilityImmediate();
            if (playShimmerFx && outfitChanged)
            {
                TriggerFrostShimmerFx();
            }
            RaiseChanged();
        }

        private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            _isPomodoroFocusActive = evt.Phase == PomodoroPhase.FocusWork && !evt.IsPaused;
            if (!smartAutoAttireEnabled) return;
            if (_isPomodoroFocusActive && !glassesEnabled)
            {
                SetGlassesEnabled(true);
            }
        }

        private void HandleAsmrSpatialModeChanged(AsmrSpatialModeChangedEvent evt)
        {
            _isSpatialAsmrActive = evt.Enabled;
            if (smartAutoAttireEnabled && evt.Enabled && !headphonesEnabled)
            {
                SetHeadphonesEnabled(true);
            }
        }

        private void HandleSoundscapeStateChanged(SoundscapeStateChangedEvent evt)
        {
            _isMusicPlaying = evt.IsPlaying;
            if (smartAutoAttireEnabled && evt.IsPlaying && !headphonesEnabled)
            {
                SetHeadphonesEnabled(true);
            }
        }

        private void HandleWorkPeriodChanged(WorkPeriod period)
        {
            WorkPeriod resolved = bridge?.EnvironmentDirector != null
                ? bridge.EnvironmentDirector.ResolvedWorkPeriod
                : period;
            _isNightPeriod = resolved == WorkPeriod.Night;
            if (smartAutoAttireEnabled)
            {
                EvaluateSmartAutoAttire(playShimmerFx: true);
            }
        }

        private void RaiseChanged()
        {
            OnWardrobeChanged?.Invoke(currentOutfit, glassesEnabled, headphonesEnabled, smartAutoAttireEnabled);
            _eventBus?.Publish(new WardrobeChangedEvent(currentOutfit, glassesEnabled, headphonesEnabled, smartAutoAttireEnabled));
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
                if (!_meshObjects.ContainsKey(r.gameObject.name))
                {
                    _meshObjects[r.gameObject.name] = r.gameObject;
                }
            }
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

            var go = new GameObject("MiyukiWardrobeShimmerFx");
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
                if (_shimmerParticleMat.HasProperty("_Surface")) _shimmerParticleMat.SetFloat("_Surface", 1f);
                if (_shimmerParticleMat.HasProperty("_Blend")) _shimmerParticleMat.SetFloat("_Blend", 2f);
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
        }
    }
}
