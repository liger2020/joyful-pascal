using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    public enum StudioBackdropPreset
    {
        CozyStudyDesk = 0,
        AnimeRoom = 1,
        StudioStage = 2,
        ModernLoft = 3,
        CafeWindow = 4,
        NightBalcony = 5,
        GaussianSplatRoom = 6
    }

    public enum DanceStageMode
    {
        CozyRoomOpenFloor = 0,
        CrystalHoloStage = 1,
        NightBalcony = 2,
        GaussianSplatRoom = 3
    }

    /// <summary>
    /// Manages switchable Studio Mode backgrounds in both Edit Mode and Play Mode across
    /// CozyStudyDesk, 2.5D AnimeRoom, StudioStage, ModernLoft, CafeWindow, and CrystalHoloStage.
    /// Delegates modular desk slots and procedural stage construction to Stages/ builders.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class MiyukiBackdropController : MonoBehaviour
    {
        [Header("Active Preset")]
        [SerializeField] private StudioBackdropPreset activePreset = StudioBackdropPreset.CozyStudyDesk;
        [SerializeField] private string currentMoodPreset = "Studio Dark";
        [SerializeField] private bool hiddenForArPassthrough = false;

        [Header("3D Cozy CAD Study Desk (Default)")]
        [SerializeField] private GameObject cozyStudyDeskRoot;
        [SerializeField] private Light deskLampLight;
        [SerializeField] private Material windowSkylineMaterial;
        [SerializeField] private Material[] holoScreenMaterials;
        [SerializeField] private ParticleSystem deskAmbientParticles;

        [Header("2.5D Anime Room (Option A)")]
        [SerializeField] private GameObject animeRoomRoot;
        [SerializeField] private Transform roomBackdropPlane;
        [SerializeField] private Transform roomShaftsGroup;
        [SerializeField] private Transform roomForegroundGroup;
        [SerializeField] private Material roomBackdropMaterial;
        [SerializeField] private Material roomShaftMaterial;
        [SerializeField] private Material roomFloorGlowMaterial;
        [SerializeField] private ParticleSystem roomBokehParticles;

        [Header("Minimalist Studio Stage (Option B)")]
        [SerializeField] private GameObject studioStageRoot;
        [SerializeField] private Material stageBackdropMaterial;
        [SerializeField] private Material stageFloorMaterial;
        [SerializeField] private ParticleSystem stageAmbientParticles;

        [Header("Modern Loft & Cafe Window Stages (Release 2.4-E)")]
        [SerializeField] private GameObject modernLoftRoot;
        [SerializeField] private GameObject cafeWindowRoot;
        [SerializeField] private GameObject nightBalconyRoot;
        [SerializeField] private GameObject gaussianSplatRoomRoot;
        [SerializeField, Range(0f, 1f)] private float roomRealismBlend = 0f;

        [Header("Parallax Settings (Anime Room Play Mode)")]
        [SerializeField] private Camera trackedCamera;
        [SerializeField] private float parallaxStrength = 0.08f;

        [Header("Dance Stages (Phase 14)")]
        [SerializeField] private DanceStageMode danceStageMode = DanceStageMode.CozyRoomOpenFloor;
        [SerializeField] private GameObject crystalHoloStageRoot;

        private Vector3 _backdropBasePos;
        private Vector3 _shaftsBasePos;
        private Vector3 _foregroundBasePos;
        private bool _basePositionsCaptured;
        private Vector2 _smoothedParallaxOffset;
        private readonly Vector3 _restCamPos = new Vector3(0f, 1.24f, 1.92f);

        private bool _isDanceMode;
        private MiyukiAvatarContext _avatarContext;
        private readonly List<UnityEngine.Object> _runtimeOwnedAssets = new List<UnityEngine.Object>();

        private CozyStudyDeskStageBuilder _cozyDeskStage;
        private DeskSlotsController _deskSlots;
        private CrystalHoloStageBuilder _crystalStage;
        private ModernLoftStageBuilder _modernLoftStage;
        private CafeWindowStageBuilder _cafeWindowStage;
        private NightBalconyStageBuilder _nightBalconyStage;
        private GaussianSplatStageBuilder _gaussianSplatStage;

        private CozyStudyDeskStageBuilder CozyDeskStage => _cozyDeskStage ??= new CozyStudyDeskStageBuilder();
        private CrystalHoloStageBuilder CrystalStage => _crystalStage ??= new CrystalHoloStageBuilder(_runtimeOwnedAssets);
        private ModernLoftStageBuilder ModernLoftStage => _modernLoftStage ??= new ModernLoftStageBuilder(_runtimeOwnedAssets);
        private CafeWindowStageBuilder CafeWindowStage => _cafeWindowStage ??= new CafeWindowStageBuilder(_runtimeOwnedAssets);
        private NightBalconyStageBuilder NightBalconyStage => _nightBalconyStage ??= new NightBalconyStageBuilder(_runtimeOwnedAssets);
        private GaussianSplatStageBuilder GaussianSplatStage => _gaussianSplatStage ??= new GaussianSplatStageBuilder(_runtimeOwnedAssets);
        private DeskSlotsController DeskSlots => _deskSlots ??= new DeskSlotsController(
            () => cozyStudyDeskRoot,
            _runtimeOwnedAssets,
            CozyDeskStage.SavedDeskPropStates,
            () => _isDanceMode && danceStageMode == DanceStageMode.CozyRoomOpenFloor,
            () => CozyDeskStage.ApplyCozyOpenFloorDeskVisibility(cozyStudyDeskRoot, _isDanceMode && danceStageMode == DanceStageMode.CozyRoomOpenFloor));

        private bool CanWriteGlobalShaderState => MiyukiAvatarContext.CanWriteGlobals(_avatarContext);

        public event Action<StudioBackdropPreset> OnPresetChanged;
        public event Action<string> OnMoodChanged;
        public event Action<DanceStageMode> OnDanceStageChanged;

        public StudioBackdropPreset ActivePreset => activePreset;
        public string CurrentMoodPreset => currentMoodPreset;
        public MiyukiAvatarContext AvatarContext => _avatarContext;
        public Vector2 CurrentParallaxOffset => _smoothedParallaxOffset;
        public bool IsSnowflakeKeepsakeUnlocked => DeskSlots.IsSnowflakeKeepsakeUnlocked;
        public GameObject SnowflakeKeepsakeRoot => DeskSlots.SnowflakeKeepsakeRoot;
        public DeskKeepsakeKind ActiveKeepsakeKind => DeskSlots.ActiveKeepsakeKind;
        public DeskTeacupStyle ActiveTeacupStyle => DeskSlots.ActiveTeacupStyle;
        public DeskWallArtPreset ActiveWallArtPreset => DeskSlots.ActiveWallArtPreset;
        public string ActiveWallArtCustomPath => DeskSlots.ActiveWallArtCustomPath;
        public GameObject WallArtRoot => DeskSlots.WallArtRoot;
        public GameObject ActiveKeepsakeRoot => DeskSlots.ActiveKeepsakeRoot;
        public bool IsDanceMode => _isDanceMode;
        public DanceStageMode ActiveDanceStageMode => danceStageMode;
        public GameObject CozyStudyDeskRoot => cozyStudyDeskRoot;
        public GameObject AnimeRoomRoot => animeRoomRoot;
        public GameObject StudioStageRoot => studioStageRoot;
        public Light DeskLampLight => deskLampLight;
        public GameObject CrystalHoloStageRoot => crystalHoloStageRoot;
        public GameObject ModernLoftRoot => modernLoftRoot;
        public GameObject CafeWindowRoot => cafeWindowRoot;
        public GameObject NightBalconyRoot => nightBalconyRoot;
        public GameObject GaussianSplatRoomRoot => gaussianSplatRoomRoot;

        public GameObject GetActiveStageRoot() => activePreset switch
        {
            StudioBackdropPreset.AnimeRoom => animeRoomRoot,
            StudioBackdropPreset.StudioStage => studioStageRoot,
            StudioBackdropPreset.ModernLoft => modernLoftRoot,
            StudioBackdropPreset.CafeWindow => cafeWindowRoot,
            StudioBackdropPreset.NightBalcony => nightBalconyRoot,
            StudioBackdropPreset.GaussianSplatRoom => gaussianSplatRoomRoot,
            _ => cozyStudyDeskRoot
        };
        public bool IsArHidden => hiddenForArPassthrough;
        public GaussianSplatRenderer ActiveGaussianSplatRenderer => gaussianSplatRoomRoot != null
            ? gaussianSplatRoomRoot.GetComponent<GaussianSplatRenderer>()
            : null;
        public GaussianSplatAsset ActiveGaussianSplatAsset => _gaussianSplatStage?.ActiveAsset ?? ActiveGaussianSplatRenderer?.ActiveAsset;
        public float SplatExposure => _gaussianSplatStage != null ? _gaussianSplatStage.Exposure : 1.0f;
        public float SplatScale => _gaussianSplatStage != null ? _gaussianSplatStage.Scale : 1.0f;
        public float RoomRealismBlend => roomRealismBlend;

        public string ActivePresetId => activePreset switch
        {
            StudioBackdropPreset.AnimeRoom => "Anime Room",
            StudioBackdropPreset.StudioStage => "Studio Stage",
            StudioBackdropPreset.ModernLoft => "Modern Loft",
            StudioBackdropPreset.CafeWindow => "Cafe Window",
            StudioBackdropPreset.NightBalcony => "Night Balcony",
            StudioBackdropPreset.GaussianSplatRoom => "Gaussian Splat Room",
            _ => "Cozy Study Desk"
        };

        public void BindContext(MiyukiAvatarContext context)
        {
            _avatarContext = context;
            if (context != null && context.MainCamera != null)
            {
                trackedCamera = context.MainCamera;
            }
        }

        public void SetRoomRealismBlend(float blend01)
        {
            float clamped = (!float.IsNaN(blend01) && !float.IsInfinity(blend01)) ? Mathf.Clamp01(blend01) : 0f;
            roomRealismBlend = clamped;
            if (CanWriteGlobalShaderState)
            {
                Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", clamped);
            }
        }

        private void OnEnable()
        {
            AutoResolveChildReferences();
            StageBuilderUtilities.ExcludeHierarchyFromGpuResidentDrawer(gameObject);
            CaptureBasePositionsIfNeeded();
            if (CanWriteGlobalShaderState)
            {
                Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", Mathf.Clamp01(roomRealismBlend));
            }
            ApplyPresetImmediate();
            ApplyMoodImmediate(currentMoodPreset);
        }

        private void OnValidate()
        {
            AutoResolveChildReferences();
            CaptureBasePositionsIfNeeded();
            if (CanWriteGlobalShaderState)
            {
                Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", Mathf.Clamp01(roomRealismBlend));
            }
            ApplyPresetImmediate();
            ApplyMoodImmediate(currentMoodPreset);
            OnPresetChanged?.Invoke(activePreset);
            OnMoodChanged?.Invoke(currentMoodPreset);
        }

        private void OnDestroy()
        {
            if (CanWriteGlobalShaderState)
            {
                Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
            }
            ReleaseRuntimeOwnedAssets();
        }

        private void ReleaseRuntimeOwnedAssets()
        {
            _deskSlots?.RestoreOriginalTeacupMaterials();
            bool ownedLoft = modernLoftRoot != null && modernLoftRoot.hideFlags == HideFlags.HideAndDontSave;
            bool ownedCafe = cafeWindowRoot != null && cafeWindowRoot.hideFlags == HideFlags.HideAndDontSave;
            bool ownedBalcony = nightBalconyRoot != null && nightBalconyRoot.hideFlags == HideFlags.HideAndDontSave;
            bool ownedSplat = gaussianSplatRoomRoot != null && gaussianSplatRoomRoot.hideFlags == HideFlags.HideAndDontSave;

            StageBuilderUtilities.ReleaseAssets(_runtimeOwnedAssets);
            _deskSlots?.ClearRuntimeRefs();
            _crystalStage?.ClearRefs();
            _modernLoftStage?.ClearRefs();
            _cafeWindowStage?.ClearRefs();
            _nightBalconyStage?.ClearRefs();
            _gaussianSplatStage?.ClearRefs();
            if (ownedLoft) modernLoftRoot = null;
            if (ownedCafe) cafeWindowRoot = null;
            if (ownedBalcony) nightBalconyRoot = null;
            if (ownedSplat) gaussianSplatRoomRoot = null;
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || hiddenForArPassthrough)
            {
                return;
            }

            if (_isDanceMode && danceStageMode == DanceStageMode.CrystalHoloStage)
            {
                CrystalStage.AnimateCrystalStageIdle(Time.deltaTime);
                return;
            }

            if (!_isDanceMode && activePreset == StudioBackdropPreset.AnimeRoom)
            {
                UpdateAnimeRoomParallax(Time.deltaTime);
            }
        }

        public void SetDanceStage(bool danceActive, DanceStageMode stageMode)
        {
            bool stageChanged = _isDanceMode != danceActive || danceStageMode != stageMode;
            _isDanceMode = danceActive;
            danceStageMode = stageMode;
            ApplyPresetImmediate();
            ApplyMoodImmediate(currentMoodPreset);
            if (stageChanged)
            {
                OnDanceStageChanged?.Invoke(danceStageMode);
            }
        }

        public void SetDanceStageMode(DanceStageMode stageMode)
        {
            bool changed = danceStageMode != stageMode;
            danceStageMode = stageMode;
            ApplyPresetImmediate();
            ApplyMoodImmediate(currentMoodPreset);
            if (changed)
            {
                OnDanceStageChanged?.Invoke(danceStageMode);
            }
        }

        public void ToggleDanceStageMode()
        {
            SetDanceStageMode(danceStageMode == DanceStageMode.CozyRoomOpenFloor
                ? DanceStageMode.CrystalHoloStage
                : DanceStageMode.CozyRoomOpenFloor);
        }

        public void SetDanceAudioVisuals(float beatPulse01, IReadOnlyList<float> eqBands01)
        {
            CrystalStage.SetDanceAudioVisuals(crystalHoloStageRoot, beatPulse01, eqBands01);
        }

        public void TriggerRhythmCheerStageBurst(float intensity01, int comboTier)
        {
            if (crystalHoloStageRoot != null && crystalHoloStageRoot.activeSelf)
            {
                CrystalStage.TriggerCheerSparkleBurst(crystalHoloStageRoot, intensity01, comboTier);
                return;
            }
            if (stageAmbientParticles != null && stageAmbientParticles.gameObject.activeInHierarchy)
            {
                stageAmbientParticles.Emit(comboTier >= 3 ? 32 : (comboTier >= 2 ? 20 : 12));
            }
        }

        public void SetPreset(StudioBackdropPreset preset)
        {
            bool changed = activePreset != preset;
            activePreset = preset;
            ApplyPresetImmediate();
            ApplyMoodImmediate(currentMoodPreset);
            if (changed)
            {
                OnPresetChanged?.Invoke(activePreset);
            }
        }

        public void SetPreset(string presetName) => SetPreset(ParsePreset(presetName));

        public void TogglePreset()
        {
            StudioBackdropPreset next = activePreset switch
            {
                StudioBackdropPreset.CozyStudyDesk => StudioBackdropPreset.AnimeRoom,
                StudioBackdropPreset.AnimeRoom => StudioBackdropPreset.StudioStage,
                _ => StudioBackdropPreset.CozyStudyDesk
            };
            SetPreset(next);
        }

        public void SetMoodPreset(string moodPreset)
        {
            string clean = string.IsNullOrWhiteSpace(moodPreset) ? "Studio Dark" : moodPreset.Trim();
            bool changed = !string.Equals(currentMoodPreset, clean, StringComparison.OrdinalIgnoreCase);
            currentMoodPreset = clean;
            ApplyMoodImmediate(currentMoodPreset);
            if (changed)
            {
                OnMoodChanged?.Invoke(currentMoodPreset);
            }
        }

        public void SetArHidden(bool hidden)
        {
            hiddenForArPassthrough = hidden;
            ApplyPresetImmediate();
        }

        public void SetSnowflakeKeepsakeUnlocked(bool unlocked) => DeskSlots.SetSnowflakeKeepsakeUnlocked(unlocked);

        public void SetDeskKeepsake(string slotId, int totalFocusSessions = 0) => DeskSlots.SetDeskKeepsake(slotId, totalFocusSessions);

        public void SetDeskTeacupStyle(string styleId) => DeskSlots.SetDeskTeacupStyle(styleId);

        public bool SetDeskWallArt(string presetId, string customImagePath = null) => DeskSlots.SetDeskWallArt(presetId, customImagePath);

        public bool SetDeskWallArtFromImageBytes(
            byte[] encodedBytes,
            string sourceKey,
            int maxDimPx = DeskSlotHelper.MaxLivingWallArtDimPx)
            => DeskSlots.SetDeskWallArtFromImageBytes(encodedBytes, sourceKey, maxDimPx);

        public void SetDeskWallArtMemoryPlaceholder(string title, string mood, string sourceKey = null)
            => DeskSlots.SetDeskWallArtMemoryPlaceholder(title, mood, sourceKey);

        public void SetDeskMemoryRaycastHidden(bool hidden) => DeskSlots.SetDeskMemoryRaycastHidden(hidden);

        public bool TryRaycastDeskMemorySlot(Ray ray, float maxDistance, out DeskMemorySlotKind slotKind, out Vector3 hitPoint)
            => DeskSlots.TryRaycastDeskMemorySlot(ray, maxDistance, out slotKind, out hitPoint);

        public bool TryGetDeskMemorySlotWorldPosition(DeskMemorySlotKind slotKind, out Vector3 worldPos)
            => DeskSlots.TryGetDeskMemorySlotWorldPosition(slotKind, out worldPos);

        public Texture2D ActiveWallArtTexture => DeskSlots.ActiveWallArtTexture;

        public static StudioBackdropPreset ParsePreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return StudioBackdropPreset.CozyStudyDesk;
            string n = raw.Trim().ToLowerInvariant().Replace("_", " ").Replace("-", " ");
            if (n.Contains("splat") || n.Contains("gaussian") || n.Contains("3dgs")) return StudioBackdropPreset.GaussianSplatRoom;
            if (n.Contains("balcony")) return StudioBackdropPreset.NightBalcony;
            if (n.Contains("loft")) return StudioBackdropPreset.ModernLoft;
            if (n.Contains("cafe") || n.Contains("bistro")) return StudioBackdropPreset.CafeWindow;
            if (n.Contains("stage") || n.Contains("minimal") || n.Contains("webgl") || n == "option b" || n == "b") return StudioBackdropPreset.StudioStage;
            if (n.Contains("anime") || n.Contains("2.5d") || n == "option a" || n == "a" || n == "room") return StudioBackdropPreset.AnimeRoom;
            return StudioBackdropPreset.CozyStudyDesk;
        }

        public static string NormalizePresetName(string raw)
        {
            return ParsePreset(raw) switch
            {
                StudioBackdropPreset.AnimeRoom => "Anime Room",
                StudioBackdropPreset.StudioStage => "Studio Stage",
                StudioBackdropPreset.ModernLoft => "Modern Loft",
                StudioBackdropPreset.CafeWindow => "Cafe Window",
                StudioBackdropPreset.NightBalcony => "Night Balcony",
                StudioBackdropPreset.GaussianSplatRoom => "Gaussian Splat Room",
                _ => "Cozy Study Desk"
            };
        }

        public void ConfigureCozyDeskReferences(
            GameObject cozyDeskRoot,
            Light lampLight,
            Material skylineMat,
            Material[] holoMats,
            ParticleSystem deskParticles)
        {
            cozyStudyDeskRoot = cozyDeskRoot;
            deskLampLight = lampLight;
            windowSkylineMaterial = skylineMat;
            holoScreenMaterials = holoMats;
            deskAmbientParticles = deskParticles;
            ApplyPresetImmediate();
            ApplyMoodImmediate(currentMoodPreset);
        }

        public void ConfigureReferences(
            GameObject roomRoot,
            Transform backdropPlane,
            Transform shaftsGroup,
            Transform foregroundGroup,
            Material backdropMat,
            Material shaftMat,
            Material floorGlowMat,
            ParticleSystem roomParticles,
            GameObject stageRoot,
            Material stageBgMat,
            Material stageFlrMat,
            ParticleSystem stageParticles,
            Camera mainCam)
        {
            animeRoomRoot = roomRoot;
            roomBackdropPlane = backdropPlane;
            roomShaftsGroup = shaftsGroup;
            roomForegroundGroup = foregroundGroup;
            roomBackdropMaterial = backdropMat;
            roomShaftMaterial = shaftMat;
            roomFloorGlowMaterial = floorGlowMat;
            roomBokehParticles = roomParticles;
            studioStageRoot = stageRoot;
            stageBackdropMaterial = stageBgMat;
            stageFloorMaterial = stageFlrMat;
            stageAmbientParticles = stageParticles;
            trackedCamera = mainCam;

            _basePositionsCaptured = false;
            CaptureBasePositionsIfNeeded();
            ApplyPresetImmediate();
            ApplyMoodImmediate(currentMoodPreset);
        }

        public GameObject EnsureCrystalHoloStageBuilt()
        {
            bool active = !hiddenForArPassthrough && _isDanceMode && danceStageMode == DanceStageMode.CrystalHoloStage;
            return CrystalStage.EnsureBuilt(transform, ref crystalHoloStageRoot, active);
        }

        public GameObject EnsureModernLoftBuilt()
        {
            bool active = !hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.ModernLoft;
            return ModernLoftStage.EnsureBuilt(transform, ref modernLoftRoot, active);
        }

        public GameObject EnsureCafeWindowBuilt()
        {
            bool active = !hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.CafeWindow;
            return CafeWindowStage.EnsureBuilt(transform, ref cafeWindowRoot, active);
        }

        public GameObject EnsureNightBalconyBuilt()
        {
            bool active = !hiddenForArPassthrough &&
                ((!_isDanceMode && activePreset == StudioBackdropPreset.NightBalcony) ||
                 (_isDanceMode && danceStageMode == DanceStageMode.NightBalcony));
            return NightBalconyStage.EnsureBuilt(transform, ref nightBalconyRoot, active);
        }

        public GameObject EnsureGaussianSplatBuilt()
        {
            bool active = !hiddenForArPassthrough &&
                ((!_isDanceMode && activePreset == StudioBackdropPreset.GaussianSplatRoom) ||
                 (_isDanceMode && danceStageMode == DanceStageMode.GaussianSplatRoom));
            return GaussianSplatStage.EnsureBuilt(transform, ref gaussianSplatRoomRoot, active);
        }

        public bool LoadGaussianSplatFile(string path)
        {
            return LoadGaussianSplatFile(path, out _);
        }

        public bool LoadGaussianSplatFile(string path, out string error)
        {
            EnsureGaussianSplatBuilt();
            return GaussianSplatStage.LoadFromFile(path, out error);
        }

        public void SetSplatExposure(float exposure)
        {
            GaussianSplatStage.SetExposure(exposure);
        }

        public void SetSplatScale(float scale)
        {
            GaussianSplatStage.SetScale(scale);
        }

        public void UpdateStageWorkPeriodVisuals(WorkPeriod period)
        {
            Color skyCol;
            float lampBoost;
            switch (period)
            {
                case WorkPeriod.Morning:
                    skyCol = new Color(0.86f, 0.89f, 0.98f, 1f);
                    lampBoost = 0.75f;
                    break;
                case WorkPeriod.Noon:
                    skyCol = new Color(0.68f, 0.87f, 1.0f, 1f);
                    lampBoost = 0.45f;
                    break;
                case WorkPeriod.Sunset:
                    skyCol = new Color(0.96f, 0.56f, 0.34f, 1f);
                    lampBoost = 1.15f;
                    break;
                default:
                    skyCol = new Color(0.14f, 0.20f, 0.36f, 1f);
                    lampBoost = 1.30f;
                    break;
            }

            if (modernLoftRoot != null) ModernLoftStage.BindExistingIfNeeded(modernLoftRoot);
            if (cafeWindowRoot != null) CafeWindowStage.BindExistingIfNeeded(cafeWindowRoot);
            if (nightBalconyRoot != null) NightBalconyStage.BindExistingIfNeeded(nightBalconyRoot);

            _modernLoftStage?.UpdateWorkPeriodVisuals(period, skyCol, lampBoost);
            _cafeWindowStage?.UpdateWorkPeriodVisuals(period, skyCol, lampBoost);
            _nightBalconyStage?.UpdateWorkPeriodVisuals(period, skyCol, lampBoost);
            _gaussianSplatStage?.UpdateWorkPeriodVisuals(period, skyCol, lampBoost);
        }

        private void AutoResolveChildReferences()
        {
            if (cozyStudyDeskRoot == null)
            {
                Transform tf = transform.Find("CozyStudyDeskRoot");
                if (tf != null) cozyStudyDeskRoot = tf.gameObject;
            }
            if (cozyStudyDeskRoot != null)
            {
                if (deskLampLight == null) deskLampLight = cozyStudyDeskRoot.GetComponentInChildren<Light>(true);
                if (deskAmbientParticles == null)
                {
                    Transform p = cozyStudyDeskRoot.transform.Find("DeskAmbientParticles");
                    if (p != null) deskAmbientParticles = p.GetComponent<ParticleSystem>();
                }
            }
            if (animeRoomRoot == null)
            {
                Transform tf = transform.Find("AnimeRoomRoot");
                if (tf != null) animeRoomRoot = tf.gameObject;
            }
            if (studioStageRoot == null)
            {
                Transform tf = transform.Find("StudioStageRoot");
                if (tf != null) studioStageRoot = tf.gameObject;
            }
            if (crystalHoloStageRoot == null)
            {
                Transform tf = transform.Find("Stage_Crystal_Holo");
                if (tf != null) crystalHoloStageRoot = tf.gameObject;
            }
            if (modernLoftRoot == null)
            {
                Transform tf = transform.Find("ModernLoftRoot");
                if (tf != null) modernLoftRoot = tf.gameObject;
            }
            if (cafeWindowRoot == null)
            {
                Transform tf = transform.Find("CafeWindowRoot");
                if (tf != null) cafeWindowRoot = tf.gameObject;
            }
            if (nightBalconyRoot == null)
            {
                Transform tf = transform.Find("NightBalconyRoot");
                if (tf != null) nightBalconyRoot = tf.gameObject;
            }
            if (gaussianSplatRoomRoot == null)
            {
                Transform tf = transform.Find("GaussianSplatRoomRoot");
                if (tf != null) gaussianSplatRoomRoot = tf.gameObject;
            }
            if (crystalHoloStageRoot != null && CrystalStage.NeedsChildCache)
            {
                CrystalStage.CacheChildren(crystalHoloStageRoot);
            }
            if (animeRoomRoot != null)
            {
                if (roomBackdropPlane == null) roomBackdropPlane = animeRoomRoot.transform.Find("FarRoomBackdrop");
                if (roomShaftsGroup == null) roomShaftsGroup = animeRoomRoot.transform.Find("WindowLightShafts") ?? animeRoomRoot.transform.Find("MidgroundParallax");
                if (roomForegroundGroup == null) roomForegroundGroup = animeRoomRoot.transform.Find("ForegroundParallax");
                if (roomBokehParticles == null)
                {
                    Transform p = animeRoomRoot.transform.Find("WarmBokehParticles");
                    roomBokehParticles = p != null ? p.GetComponent<ParticleSystem>() : animeRoomRoot.GetComponentInChildren<ParticleSystem>(true);
                }
            }
            if (studioStageRoot != null && stageAmbientParticles == null)
            {
                Transform p = studioStageRoot.transform.Find("StageAmbientParticles");
                if (p != null) stageAmbientParticles = p.GetComponent<ParticleSystem>();
            }
            if (trackedCamera == null) trackedCamera = _avatarContext?.MainCamera ?? Camera.main;
        }

        private void CaptureBasePositionsIfNeeded()
        {
            if (_basePositionsCaptured) return;
            if (roomBackdropPlane != null) _backdropBasePos = roomBackdropPlane.localPosition;
            if (roomShaftsGroup != null) _shaftsBasePos = roomShaftsGroup.localPosition;
            if (roomForegroundGroup != null) _foregroundBasePos = roomForegroundGroup.localPosition;
            _basePositionsCaptured = roomBackdropPlane != null || roomShaftsGroup != null || roomForegroundGroup != null;
        }

        private void ApplyPresetImmediate()
        {
            bool showCrystalHoloDance = !hiddenForArPassthrough && _isDanceMode && danceStageMode == DanceStageMode.CrystalHoloStage;
            bool showCozyOpenFloorDance = !hiddenForArPassthrough && _isDanceMode && danceStageMode == DanceStageMode.CozyRoomOpenFloor;

            if (showCrystalHoloDance && crystalHoloStageRoot == null) EnsureCrystalHoloStageBuilt();

            bool showCozy = showCozyOpenFloorDance || (!hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.CozyStudyDesk);
            bool showRoom = !hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.AnimeRoom;
            bool showStage = !hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.StudioStage;
            bool showModernLoft = !hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.ModernLoft;
            bool showCafeWindow = !hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.CafeWindow;
            bool showNightBalcony = !hiddenForArPassthrough &&
                ((!_isDanceMode && activePreset == StudioBackdropPreset.NightBalcony) ||
                 (_isDanceMode && danceStageMode == DanceStageMode.NightBalcony));
            bool showGaussianSplat = !hiddenForArPassthrough &&
                ((!_isDanceMode && activePreset == StudioBackdropPreset.GaussianSplatRoom) ||
                 (_isDanceMode && danceStageMode == DanceStageMode.GaussianSplatRoom));

            if (showModernLoft)
            {
                if (modernLoftRoot == null) EnsureModernLoftBuilt();
                else ModernLoftStage.BindExistingIfNeeded(modernLoftRoot);
            }
            if (showCafeWindow)
            {
                if (cafeWindowRoot == null) EnsureCafeWindowBuilt();
                else CafeWindowStage.BindExistingIfNeeded(cafeWindowRoot);
            }
            if (showNightBalcony)
            {
                if (nightBalconyRoot == null) EnsureNightBalconyBuilt();
                else NightBalconyStage.BindExistingIfNeeded(nightBalconyRoot);
            }
            if (showGaussianSplat && gaussianSplatRoomRoot == null) EnsureGaussianSplatBuilt();

            if (cozyStudyDeskRoot != null) cozyStudyDeskRoot.SetActive(showCozy);
            if (animeRoomRoot != null) animeRoomRoot.SetActive(showRoom);
            if (studioStageRoot != null) studioStageRoot.SetActive(showStage);
            if (modernLoftRoot != null) modernLoftRoot.SetActive(showModernLoft);
            if (cafeWindowRoot != null) cafeWindowRoot.SetActive(showCafeWindow);
            if (nightBalconyRoot != null) nightBalconyRoot.SetActive(showNightBalcony);
            if (gaussianSplatRoomRoot != null) gaussianSplatRoomRoot.SetActive(showGaussianSplat);
            if (crystalHoloStageRoot != null) crystalHoloStageRoot.SetActive(showCrystalHoloDance);

            _avatarContext?.ContactShadow?.SetStageFloorClearanceY(showModernLoft ? 0.002f : 0f);
            ApplyStageLensFlareForActiveBackdrop(showNightBalcony, showCrystalHoloDance, showCafeWindow);

            CozyDeskStage.ApplyCozyOpenFloorDeskVisibility(cozyStudyDeskRoot, showCozyOpenFloorDance);
            bool isAsmr = _avatarContext?.ActivityController != null &&
                          _avatarContext.ActivityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest;
            bool hideRoomInteractables = _isDanceMode || hiddenForArPassthrough || isAsmr;
            _avatarContext?.ClickableRoomObjectController?.SetModeHidden(hideRoomInteractables);
            DeskSlots.SetDeskMemoryRaycastHidden(hideRoomInteractables);

            if (showCozy && deskAmbientParticles != null && !deskAmbientParticles.isPlaying) deskAmbientParticles.Play(true);
            if (showRoom && roomBokehParticles != null && !roomBokehParticles.isPlaying) roomBokehParticles.Play(true);
            if (showStage && stageAmbientParticles != null && !stageAmbientParticles.isPlaying) stageAmbientParticles.Play(true);
            if (showCrystalHoloDance) CrystalStage.PlayParticlesIfNeeded();
        }

        private void ApplyStageLensFlareForActiveBackdrop(bool showNightBalcony, bool showCrystalHoloDance, bool showCafeWindow)
        {
            if (!MiyukiAvatarContext.CanWriteGlobals(_avatarContext)) return;
            Volume vol = _avatarContext?.StudioVolume;
            if (vol == null) return;
            VolumeProfile prof = vol.sharedProfile != null ? vol.sharedProfile : vol.profile;
            if (prof == null) return;

            if (hiddenForArPassthrough)
            {
                MiyukiUrpSharedHelpers.ApplyStageLensFlare(prof, enable: false);
                return;
            }

            if (showCrystalHoloDance)
            {
                MiyukiUrpSharedHelpers.ApplyStageLensFlare(prof, enable: true, intensity: 0.20f, tint: new Color(0.76f, 0.92f, 1.0f, 1f), streaksIntensity: 0.24f);
            }
            else if (showNightBalcony)
            {
                MiyukiUrpSharedHelpers.ApplyStageLensFlare(prof, enable: true, intensity: 0.18f, tint: new Color(1.0f, 0.90f, 0.76f, 1f), streaksIntensity: 0.20f);
            }
            else if (showCafeWindow)
            {
                MiyukiUrpSharedHelpers.ApplyStageLensFlare(prof, enable: true, intensity: 0.15f, tint: new Color(1.0f, 0.88f, 0.70f, 1f), streaksIntensity: 0.14f);
            }
            else
            {
                MiyukiUrpSharedHelpers.ApplyStageLensFlare(prof, enable: false);
            }
        }

        private void ApplyMoodImmediate(string mood)
        {
            string m = (mood ?? "Studio Dark").Trim().ToLowerInvariant();
            BackdropMoodPalette pal = StageBuilderUtilities.GetMoodPalette(m);

            CozyDeskStage.ApplyMood(deskLampLight, windowSkylineMaterial, pal.LampCol, pal.LampInt, pal.SkylineEm);

            if (roomBackdropMaterial != null)
            {
                roomBackdropMaterial.SetColor("_TintColor", pal.RoomTint);
                roomBackdropMaterial.SetFloat("_Exposure", pal.RoomExposure);
                roomBackdropMaterial.SetColor("_WindowGlowTint", pal.WinGlow);
                roomBackdropMaterial.SetFloat("_WindowGlowIntensity", pal.WinGlowInt);
            }
            if (roomShaftMaterial != null) roomShaftMaterial.SetColor("_Color", pal.ShaftCol);
            if (roomFloorGlowMaterial != null) roomFloorGlowMaterial.SetColor("_Color", pal.RoomFloorGlow);

            if (stageBackdropMaterial != null)
            {
                stageBackdropMaterial.SetColor("_CenterColor", pal.StageCenter);
                stageBackdropMaterial.SetColor("_MidColor", pal.StageMid);
                stageBackdropMaterial.SetColor("_OuterColor", pal.StageOuter);
                stageBackdropMaterial.SetColor("_AccentGlowColor", pal.StageAccent);
            }
            if (stageFloorMaterial != null)
            {
                stageFloorMaterial.SetColor("_SpotlightColor", pal.FloorSpot);
                stageFloorMaterial.SetColor("_GridColor", pal.FloorGrid);
            }

            _modernLoftStage?.ApplyMood(m, pal.LampCol);
            _cafeWindowStage?.ApplyMood(m, pal.LampCol);
            _nightBalconyStage?.ApplyMood(m, pal.LampCol);
            _gaussianSplatStage?.ApplyMood(m, pal.LampCol);
        }

        private void UpdateAnimeRoomParallax(float dt)
        {
            if (!_basePositionsCaptured) return;

            Vector2 goalOffset = Vector2.zero;
            if (trackedCamera != null)
            {
                float dx = Mathf.Clamp(trackedCamera.transform.position.x - _restCamPos.x, -0.8f, 0.8f);
                float dy = Mathf.Clamp(trackedCamera.transform.position.y - _restCamPos.y, -0.5f, 0.5f);
                goalOffset = new Vector2(-dx, -dy) * parallaxStrength;
            }

            float t = Time.time;
            goalOffset.x += Mathf.Sin(t * 0.35f) * 0.012f;
            goalOffset.y += Mathf.Cos(t * 0.27f) * 0.006f;

            float alpha = 1f - Mathf.Exp(-Mathf.Clamp(dt, 0f, 0.1f) / 0.18f);
            _smoothedParallaxOffset = Vector2.Lerp(_smoothedParallaxOffset, goalOffset, alpha);

            if (roomBackdropPlane != null)
            {
                roomBackdropPlane.localPosition = _backdropBasePos + new Vector3(_smoothedParallaxOffset.x * 0.45f, _smoothedParallaxOffset.y * 0.35f, 0f);
            }
            if (roomShaftsGroup != null)
            {
                roomShaftsGroup.localPosition = _shaftsBasePos + new Vector3(_smoothedParallaxOffset.x * 0.90f, _smoothedParallaxOffset.y * 0.65f, 0f);
            }
            if (roomForegroundGroup != null)
            {
                roomForegroundGroup.localPosition = _foregroundBasePos + new Vector3(_smoothedParallaxOffset.x * 1.45f, _smoothedParallaxOffset.y * 0.95f, 0f);
            }
        }
    }
}
