using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum StudioBackdropPreset
    {
        CozyStudyDesk = 0,
        AnimeRoom = 1,
        StudioStage = 2
    }

    public enum DanceStageMode
    {
        CozyRoomOpenFloor = 0,
        CrystalHoloStage = 1
    }

    public enum DeskKeepsakeKind
    {
        CrystalSnowflake = 0,
        SakuraPrism = 1,
        StarlightOrrery = 2,
        AcademyCrest = 3
    }

    public enum DeskTeacupStyle
    {
        PorcelainSnowflake = 0,
        SakuraBlush = 1,
        MidnightGold = 2,
        MatchaCeramic = 3
    }

    public enum DeskWallArtPreset
    {
        AcademyCrestArt = 0,
        WinterGardenArt = 1,
        StarlightChartArt = 2,
        CustomImage = 3
    }

    public static class DeskSlotHelper
    {
        public const int MaxCustomWallArtBytes = 10 * 1024 * 1024;

        public static DeskKeepsakeKind ParseKeepsake(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DeskKeepsakeKind.CrystalSnowflake;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            if (n.Contains("sakura") || n.Contains("prism")) return DeskKeepsakeKind.SakuraPrism;
            if (n.Contains("starlight") || n.Contains("orrery")) return DeskKeepsakeKind.StarlightOrrery;
            if (n.Contains("academy") || n.Contains("crest")) return DeskKeepsakeKind.AcademyCrest;
            return DeskKeepsakeKind.CrystalSnowflake;
        }

        public static string ToKeepsakeId(DeskKeepsakeKind kind) => kind switch
        {
            DeskKeepsakeKind.SakuraPrism => "SakuraPrism",
            DeskKeepsakeKind.StarlightOrrery => "StarlightOrrery",
            DeskKeepsakeKind.AcademyCrest => "AcademyCrest",
            _ => "CrystalSnowflake"
        };

        public static string ToKeepsakeDisplayName(DeskKeepsakeKind kind) => kind switch
        {
            DeskKeepsakeKind.SakuraPrism => "Sakura Prism",
            DeskKeepsakeKind.StarlightOrrery => "Starlight Orrery",
            DeskKeepsakeKind.AcademyCrest => "Academy Crest",
            _ => "Crystal Snowflake"
        };

        public static DeskKeepsakeKind CycleNextKeepsake(string currentRaw)
        {
            DeskKeepsakeKind cur = ParseKeepsake(currentRaw);
            return (DeskKeepsakeKind)(((int)cur + 1) % 4);
        }

        public static DeskTeacupStyle ParseTeacupStyle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DeskTeacupStyle.PorcelainSnowflake;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            if (n.Contains("sakura") || n.Contains("blush")) return DeskTeacupStyle.SakuraBlush;
            if (n.Contains("midnight") || n.Contains("gold")) return DeskTeacupStyle.MidnightGold;
            if (n.Contains("matcha") || n.Contains("ceramic")) return DeskTeacupStyle.MatchaCeramic;
            return DeskTeacupStyle.PorcelainSnowflake;
        }

        public static string ToTeacupStyleId(DeskTeacupStyle style) => style switch
        {
            DeskTeacupStyle.SakuraBlush => "SakuraBlush",
            DeskTeacupStyle.MidnightGold => "MidnightGold",
            DeskTeacupStyle.MatchaCeramic => "MatchaCeramic",
            _ => "PorcelainSnowflake"
        };

        public static string ToTeacupDisplayName(DeskTeacupStyle style) => style switch
        {
            DeskTeacupStyle.SakuraBlush => "Sakura Blush",
            DeskTeacupStyle.MidnightGold => "Midnight Gold",
            DeskTeacupStyle.MatchaCeramic => "Matcha Ceramic",
            _ => "Porcelain Snowflake"
        };

        public static DeskTeacupStyle CycleNextTeacupStyle(string currentRaw)
        {
            DeskTeacupStyle cur = ParseTeacupStyle(currentRaw);
            return (DeskTeacupStyle)(((int)cur + 1) % 4);
        }

        public static DeskWallArtPreset ParseWallArtPreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DeskWallArtPreset.AcademyCrestArt;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            if (n.Contains("winter") || n.Contains("garden")) return DeskWallArtPreset.WinterGardenArt;
            if (n.Contains("starlight") || n.Contains("chart")) return DeskWallArtPreset.StarlightChartArt;
            if (n.Contains("custom")) return DeskWallArtPreset.CustomImage;
            return DeskWallArtPreset.AcademyCrestArt;
        }

        public static string ToWallArtPresetId(DeskWallArtPreset preset) => preset switch
        {
            DeskWallArtPreset.WinterGardenArt => "WinterGardenArt",
            DeskWallArtPreset.StarlightChartArt => "StarlightChartArt",
            DeskWallArtPreset.CustomImage => "CustomImage",
            _ => "AcademyCrestArt"
        };

        public static string ToWallArtDisplayName(DeskWallArtPreset preset) => preset switch
        {
            DeskWallArtPreset.WinterGardenArt => "Winter Garden",
            DeskWallArtPreset.StarlightChartArt => "Starlight Chart",
            DeskWallArtPreset.CustomImage => "Custom Art",
            _ => "Academy Crest"
        };

        public static DeskWallArtPreset CycleNextWallArtPreset(string currentRaw)
        {
            DeskWallArtPreset cur = ParseWallArtPreset(currentRaw);
            return cur switch
            {
                DeskWallArtPreset.AcademyCrestArt => DeskWallArtPreset.WinterGardenArt,
                DeskWallArtPreset.WinterGardenArt => DeskWallArtPreset.StarlightChartArt,
                _ => DeskWallArtPreset.AcademyCrestArt
            };
        }

        public static bool IsSafeWallArtPath(string path, out string canonicalPath, out string error)
        {
            canonicalPath = string.Empty;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                error = "Empty wall art path.";
                return false;
            }

            string trimmed = path.Trim();
            if (trimmed.Contains(".."))
            {
                error = "Path traversal ('..') is not allowed.";
                return false;
            }

            try
            {
                canonicalPath = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }

            string ext = Path.GetExtension(canonicalPath).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg")
            {
                error = "Only .png, .jpg, or .jpeg files are supported.";
                return false;
            }

            if (!File.Exists(canonicalPath))
            {
                error = "Wall art image file not found.";
                return false;
            }

            var info = new FileInfo(canonicalPath);
            if (info.Length <= 0 || info.Length > MaxCustomWallArtBytes)
            {
                error = $"Wall art image must be between 1 byte and {MaxCustomWallArtBytes} bytes.";
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Manages switchable Studio Mode backgrounds in both Edit Mode and Play Mode:
    /// - CozyStudyDesk (Default): Full 3D seated study stage (ergonomic chair, foreground desk,
    ///   glowing magic-CAD holo-monitors & holo-keyboard, teacup, brass/snowflake lamp, plushie,
    ///   greenery, and panoramic skyline window) rendered in unified AnimeCelToon shaders.
    /// - AnimeRoom (Option A): High-res 2.5D illustrated anime study room with depth parallax.
    /// - StudioStage (Option B): Sleek minimalist WebGL-style radial studio stage.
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
        private readonly List<UnityEngine.Object> _runtimeOwnedAssets = new List<UnityEngine.Object>();

        private bool _isDanceMode;
        private readonly Dictionary<GameObject, bool> _savedDeskPropStates = new Dictionary<GameObject, bool>();
        private Material _crystalFloorMat;
        private Material _crystalBackdropMat;
        private Transform[] _crystalEqPillars;
        private Material[] _crystalEqMats;
        private Material[] _crystalSpotCones;
        private Light[] _crystalBeatLights;
        private ParticleSystem _crystalParticles;
        private float _danceBeatPulse;

        private static readonly string[] OpenFloorHiddenDeskObjects =
        {
            "Desk_Chair",
            "Desk_Body",
            "HoloMonitor_Main",
            "HoloMonitor_Sub",
            "HoloKeyboard",
            "Prop_Saucer",
            "Prop_Teacup",
            "Prop_DeskLamp",
            "Prop_DeskPlant",
            "Prop_Plushie",
            "Prop_Notebook",
            "Prop_FountainPen",
            "Prop_Coaster",
            "DeskLampLightAnchor",
            "DeskLampLight",
            "Keepsake_SnowflakePaperweight",
            "Keepsake_SakuraPrism",
            "Keepsake_StarlightOrrery",
            "Keepsake_AcademyCrest",
            "Prop_FramedWallArt",
            "ForearmShadow_L",
            "ForearmShadow_R",
            "SaucerContactShadow",
            "CoasterContactShadow",
            "NotebookContactShadow"
        };

        public event Action<StudioBackdropPreset> OnPresetChanged;
        public event Action<string> OnMoodChanged;
        public event Action<DanceStageMode> OnDanceStageChanged;

        public StudioBackdropPreset ActivePreset => activePreset;
        public string CurrentMoodPreset => currentMoodPreset;
        public Vector2 CurrentParallaxOffset => _smoothedParallaxOffset;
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
        public bool IsDanceMode => _isDanceMode;
        public DanceStageMode ActiveDanceStageMode => danceStageMode;
        public GameObject CrystalHoloStageRoot => crystalHoloStageRoot;

        public string ActivePresetId => activePreset switch
        {
            StudioBackdropPreset.AnimeRoom => "Anime Room",
            StudioBackdropPreset.StudioStage => "Studio Stage",
            _ => "Cozy Study Desk"
        };

        private void OnEnable()
        {
            AutoResolveChildReferences();
            CaptureBasePositionsIfNeeded();
            ApplyPresetImmediate();
            ApplyMoodImmediate(currentMoodPreset);
        }

        private void OnValidate()
        {
            AutoResolveChildReferences();
            CaptureBasePositionsIfNeeded();
            ApplyPresetImmediate();
            ApplyMoodImmediate(currentMoodPreset);
            OnPresetChanged?.Invoke(activePreset);
            OnMoodChanged?.Invoke(currentMoodPreset);
        }

        private void OnDestroy()
        {
            ReleaseRuntimeOwnedAssets();
        }

        private void RegisterOwnedAsset(UnityEngine.Object asset)
        {
            if (asset != null && !_runtimeOwnedAssets.Contains(asset))
            {
                _runtimeOwnedAssets.Add(asset);
            }
        }

        private void DestroyObjectSafe(UnityEngine.Object asset)
        {
            if (asset == null) return;
            if (Application.isPlaying) Destroy(asset);
            else DestroyImmediate(asset);
        }

        private void ReleaseRuntimeOwnedAssets()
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

            for (int i = _runtimeOwnedAssets.Count - 1; i >= 0; i--)
            {
                DestroyObjectSafe(_runtimeOwnedAssets[i]);
            }
            _runtimeOwnedAssets.Clear();
            _wallArtCurrentTex = null;
            _wallArtCanvasMat = null;
            _crystalFloorMat = null;
            _crystalBackdropMat = null;
            _crystalEqMats = null;
            _crystalSpotCones = null;
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || hiddenForArPassthrough)
            {
                return;
            }

            if (_isDanceMode && danceStageMode == DanceStageMode.CrystalHoloStage)
            {
                AnimateCrystalStageIdle(Time.deltaTime);
                return;
            }

            if (!_isDanceMode && activePreset == StudioBackdropPreset.AnimeRoom)
            {
                UpdateAnimeRoomParallax(Time.deltaTime);
            }
        }

        public void SetDanceStage(bool danceActive, DanceStageMode stageMode)
        {
            bool stageChanged = danceStageMode != stageMode;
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
            _danceBeatPulse = Mathf.Clamp01(beatPulse01);
            if (crystalHoloStageRoot == null || !crystalHoloStageRoot.activeSelf)
            {
                return;
            }

            if (_crystalFloorMat != null)
            {
                _crystalFloorMat.SetFloat("_BeatPulse", _danceBeatPulse);
            }
            if (_crystalBackdropMat != null)
            {
                Color accent = Color.Lerp(
                    new Color(0.24f, 0.85f, 1.0f, 0.20f),
                    new Color(0.68f, 0.42f, 1.0f, 0.42f),
                    _danceBeatPulse);
                _crystalBackdropMat.SetColor("_AccentGlowColor", accent);
            }

            if (_crystalEqPillars != null)
            {
                int bandCount = eqBands01 != null ? eqBands01.Count : 0;
                for (int i = 0; i < _crystalEqPillars.Length; i++)
                {
                    Transform p = _crystalEqPillars[i];
                    if (p == null) continue;
                    float band = bandCount > 0
                        ? Mathf.Clamp01(eqBands01[i % bandCount])
                        : Mathf.Clamp01(0.25f + 0.5f * Mathf.Abs(Mathf.Sin(Time.time * 4.5f + i * 0.55f)));
                    float combined = Mathf.Clamp01(band * 0.78f + _danceBeatPulse * 0.35f);
                    float h = 0.24f + combined * 1.48f;
                    Vector3 sc = p.localScale;
                    sc.y = h;
                    p.localScale = sc;
                    Vector3 lp = p.localPosition;
                    lp.y = h * 0.5f;
                    p.localPosition = lp;

                    if (_crystalEqMats != null && i < _crystalEqMats.Length && _crystalEqMats[i] != null)
                    {
                        Color glow = Color.Lerp(
                            new Color(0.18f, 0.86f, 1.00f, 1f),
                            new Color(0.76f, 0.44f, 1.00f, 1f),
                            (i / (float)Mathf.Max(1, _crystalEqPillars.Length - 1)) * 0.65f + _danceBeatPulse * 0.35f);
                        float emScale = 1.1f + combined * 2.1f;
                        _crystalEqMats[i].SetColor("_BaseColor", glow);
                        if (_crystalEqMats[i].HasProperty("_EmissionColor"))
                        {
                            _crystalEqMats[i].SetColor("_EmissionColor", glow * emScale);
                        }
                    }
                }
            }

            if (_crystalSpotCones != null)
            {
                for (int i = 0; i < _crystalSpotCones.Length; i++)
                {
                    if (_crystalSpotCones[i] == null) continue;
                    Color baseCol = (i % 2 == 0)
                        ? new Color(0.32f, 0.88f, 1.0f, 0.08f + _danceBeatPulse * 0.16f)
                        : new Color(0.72f, 0.48f, 1.0f, 0.08f + _danceBeatPulse * 0.16f);
                    _crystalSpotCones[i].SetColor("_Color", baseCol);
                    if (_crystalSpotCones[i].HasProperty("_BaseColor"))
                    {
                        _crystalSpotCones[i].SetColor("_BaseColor", baseCol);
                    }
                }
            }

            if (_crystalBeatLights != null)
            {
                for (int i = 0; i < _crystalBeatLights.Length; i++)
                {
                    if (_crystalBeatLights[i] == null) continue;
                    _crystalBeatLights[i].intensity = 1.4f + _danceBeatPulse * 2.6f;
                }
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

        public void SetPreset(string presetName)
        {
            SetPreset(ParsePreset(presetName));
        }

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

        public void SetSnowflakeKeepsakeUnlocked(bool unlocked)
        {
            _snowflakeKeepsakeUnlocked = unlocked;
            if (_activeKeepsakeKind == DeskKeepsakeKind.CrystalSnowflake)
            {
                if (unlocked && _snowflakeKeepsakeRoot == null && cozyStudyDeskRoot != null)
                {
                    EnsureSnowflakeKeepsakeBuilt();
                }
                if (_snowflakeKeepsakeRoot != null)
                {
                    _snowflakeKeepsakeRoot.SetActive(unlocked);
                }
            }
        }

        /// <summary>
        /// Slot 1 — Keepsake Pedestal: keeps CrystalSnowflake Keepsake_SnowflakePaperweight untouched
        /// when selected/unlocked at >= 1, or swaps visual pedestal variant cleanly at the same spot.
        /// </summary>
        public void SetDeskKeepsake(string slotId, int totalFocusSessions = 0)
        {
            DeskKeepsakeKind target = DeskSlotHelper.ParseKeepsake(slotId);
            _activeKeepsakeKind = target;
            if (totalFocusSessions >= 1)
            {
                _snowflakeKeepsakeUnlocked = true;
            }

            if (cozyStudyDeskRoot == null) return;

            bool showSnowflake = target == DeskKeepsakeKind.CrystalSnowflake && (_snowflakeKeepsakeUnlocked || totalFocusSessions >= 1);
            if (showSnowflake && _snowflakeKeepsakeRoot == null)
            {
                EnsureSnowflakeKeepsakeBuilt();
            }
            if (_snowflakeKeepsakeRoot != null)
            {
                _snowflakeKeepsakeRoot.SetActive(showSnowflake);
            }

            if (target == DeskKeepsakeKind.SakuraPrism && _sakuraKeepsakeRoot == null)
            {
                _sakuraKeepsakeRoot = BuildCustomKeepsakeVariant(DeskKeepsakeKind.SakuraPrism);
            }
            if (target == DeskKeepsakeKind.StarlightOrrery && _orreryKeepsakeRoot == null)
            {
                _orreryKeepsakeRoot = BuildCustomKeepsakeVariant(DeskKeepsakeKind.StarlightOrrery);
            }
            if (target == DeskKeepsakeKind.AcademyCrest && _crestKeepsakeRoot == null)
            {
                _crestKeepsakeRoot = BuildCustomKeepsakeVariant(DeskKeepsakeKind.AcademyCrest);
            }

            if (_sakuraKeepsakeRoot != null) _sakuraKeepsakeRoot.SetActive(target == DeskKeepsakeKind.SakuraPrism);
            if (_orreryKeepsakeRoot != null) _orreryKeepsakeRoot.SetActive(target == DeskKeepsakeKind.StarlightOrrery);
            if (_crestKeepsakeRoot != null) _crestKeepsakeRoot.SetActive(target == DeskKeepsakeKind.AcademyCrest);

            if (_isDanceMode && danceStageMode == DanceStageMode.CozyRoomOpenFloor)
            {
                ApplyCozyOpenFloorDeskVisibility(true);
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
            if (cozyStudyDeskRoot == null) return;
            if (_hasAppliedTeacupStyle && _appliedTeacupStyle == target && _runtimeTeacupMats.Count > 0)
            {
                return;
            }

            Transform teacupTf = FindDescendantRecursive(cozyStudyDeskRoot.transform, "Prop_Teacup");
            Transform saucerTf = FindDescendantRecursive(cozyStudyDeskRoot.transform, "Prop_Saucer");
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

            if (cozyStudyDeskRoot != null &&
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
                    bool shouldHideForDance = _isDanceMode && danceStageMode == DanceStageMode.CozyRoomOpenFloor;
                    _wallArtRoot.SetActive(!shouldHideForDance);
                    if (shouldHideForDance) _savedDeskPropStates[_wallArtRoot] = true;
                    return true;
                }
            }

            bool usedCustom = false;
            Texture2D loadedCustomTex = null;

            if (!string.IsNullOrWhiteSpace(customImagePath) &&
                (target == DeskWallArtPreset.CustomImage || string.IsNullOrWhiteSpace(presetId)))
            {
                if (TryLoadValidatedWallArtTexture(customImagePath, out loadedCustomTex, out string canonical))
                {
                    target = DeskWallArtPreset.CustomImage;
                    _activeWallArtCustomPath = canonical;
                    usedCustom = true;
                }
                else
                {
                    target = DeskWallArtPreset.AcademyCrestArt;
                    _activeWallArtCustomPath = string.Empty;
                }
            }
            else if (target == DeskWallArtPreset.CustomImage)
            {
                if (TryLoadValidatedWallArtTexture(_activeWallArtCustomPath, out loadedCustomTex, out string canonical))
                {
                    _activeWallArtCustomPath = canonical;
                    usedCustom = true;
                }
                else
                {
                    target = DeskWallArtPreset.AcademyCrestArt;
                    _activeWallArtCustomPath = string.Empty;
                }
            }
            else
            {
                _activeWallArtCustomPath = string.Empty;
            }

            _activeWallArtPreset = target;

            if (cozyStudyDeskRoot == null)
            {
                if (loadedCustomTex != null) DestroyObjectSafe(loadedCustomTex);
                return usedCustom || !requestedCustom;
            }

            EnsureWallArtBuilt();
            if (_wallArtCanvasMat != null)
            {
                Texture2D nextTex = loadedCustomTex != null ? loadedCustomTex : GenerateProceduralWallArtTexture(target);
                if (nextTex != null)
                {
                    if (_wallArtCurrentTex != null && _wallArtCurrentTex != nextTex)
                    {
                        _runtimeOwnedAssets.Remove(_wallArtCurrentTex);
                        DestroyObjectSafe(_wallArtCurrentTex);
                    }
                    _wallArtCurrentTex = nextTex;
                    RegisterOwnedAsset(nextTex);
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
                bool shouldHideForDance = _isDanceMode && danceStageMode == DanceStageMode.CozyRoomOpenFloor;
                _wallArtRoot.SetActive(!shouldHideForDance);
                if (shouldHideForDance)
                {
                    _savedDeskPropStates[_wallArtRoot] = true;
                }
            }

            return usedCustom || !requestedCustom;
        }

        private void EnsureSnowflakeKeepsakeBuilt()
        {
            if (_snowflakeKeepsakeRoot != null || cozyStudyDeskRoot == null) return;
            Transform existing = cozyStudyDeskRoot.transform.Find("Keepsake_SnowflakePaperweight");
            if (existing != null)
            {
                _snowflakeKeepsakeRoot = existing.gameObject;
                _snowflakeKeepsakeRoot.SetActive(_snowflakeKeepsakeUnlocked && _activeKeepsakeKind == DeskKeepsakeKind.CrystalSnowflake);
                return;
            }

            var root = new GameObject("Keepsake_SnowflakePaperweight");
            root.transform.SetParent(cozyStudyDeskRoot.transform, false);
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
                RegisterOwnedAsset(brassMat);

                crystalMat = new Material(celShader) { hideFlags = HideFlags.HideAndDontSave };
                crystalMat.SetColor("_BaseColor", new Color(0.72f, 0.94f, 1.0f, 1f));
                crystalMat.SetColor("_ShadeColor", new Color(0.32f, 0.68f, 0.94f, 1f));
                crystalMat.SetColor("_RimColor", new Color(0.75f, 0.96f, 1.0f, 1f));
                crystalMat.SetFloat("_RimIntensity", 1.1f);
                crystalMat.SetColor("_EmissionColor", new Color(0.14f, 0.46f, 0.72f, 1f));
                crystalMat.SetFloat("_SpecIntensity", 0.95f);
                RegisterOwnedAsset(crystalMat);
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

        private GameObject BuildCustomKeepsakeVariant(DeskKeepsakeKind kind)
        {
            if (cozyStudyDeskRoot == null) return null;
            string goName = kind switch
            {
                DeskKeepsakeKind.SakuraPrism => "Keepsake_SakuraPrism",
                DeskKeepsakeKind.StarlightOrrery => "Keepsake_StarlightOrrery",
                DeskKeepsakeKind.AcademyCrest => "Keepsake_AcademyCrest",
                _ => "Keepsake_SnowflakePaperweight"
            };
            Transform existing = cozyStudyDeskRoot.transform.Find(goName);
            if (existing != null) return existing.gameObject;

            var root = new GameObject(goName);
            root.transform.SetParent(cozyStudyDeskRoot.transform, false);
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
                CreateOrbitTorus("OrbitRingA", root.transform, new Vector3(0f, 0.045f, 0f), Quaternion.Euler(28f, 15f, 0f), 0.032f, 0.0026f, baseMat);
                CreateOrbitTorus("OrbitRingB", root.transform, new Vector3(0f, 0.045f, 0f), Quaternion.Euler(-34f, 55f, 0f), 0.026f, 0.0024f, starMat);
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
            RegisterOwnedAsset(mat);
            return mat;
        }

        private void ApplyTeacupStyleToHierarchy(Transform rootTf, DeskTeacupStyle style)
        {
            if (rootTf == null) return;

            Color baseTint;
            Color shadeTint;
            Color rimCol;
            float specInt;
            float smoothness;
            float metallic;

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
                        RegisterOwnedAsset(clone);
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

        private void EnsureWallArtBuilt()
        {
            if (_wallArtRoot != null || cozyStudyDeskRoot == null) return;
            Transform existing = cozyStudyDeskRoot.transform.Find("Prop_FramedWallArt");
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

            // Place cleanly on study wall to the right of the window (outside [-1.16, 1.16] window bounds, clear of clock pill & shelf occlusion)
            var root = new GameObject("Prop_FramedWallArt");
            root.transform.SetParent(cozyStudyDeskRoot.transform, false);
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
                RegisterOwnedAsset(_wallArtCanvasMat);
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
                    if (Application.isPlaying) Destroy(candidate);
                    else DestroyImmediate(candidate);
                    return false;
                }

                tex = candidate;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static Texture2D GenerateProceduralWallArtTexture(DeskWallArtPreset preset)
        {
            const int w = 128;
            const int h = 160;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float ny = y / (float)(h - 1);
                for (int x = 0; x < w; x++)
                {
                    float nx = x / (float)(w - 1);
                    float dx = (nx - 0.5f) * 2f;
                    float dy = (ny - 0.5f) * 2f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c;

                    if (preset == DeskWallArtPreset.WinterGardenArt)
                    {
                        c = Color.Lerp(new Color(0.10f, 0.24f, 0.34f), new Color(0.76f, 0.90f, 0.98f), ny * 0.85f);
                        float petal = Mathf.Sin(nx * 14f) * Mathf.Cos(ny * 12f);
                        if (r < 0.55f && petal > 0.35f)
                        {
                            c = Color.Lerp(c, new Color(0.98f, 0.76f, 0.86f), 0.85f);
                        }
                        if (ny < 0.26f)
                        {
                            c = Color.Lerp(c, new Color(0.92f, 0.97f, 1.0f), 0.7f);
                        }
                    }
                    else if (preset == DeskWallArtPreset.StarlightChartArt)
                    {
                        c = Color.Lerp(new Color(0.04f, 0.06f, 0.18f), new Color(0.14f, 0.20f, 0.44f), ny);
                        float ring = Mathf.Abs(r - 0.58f);
                        float innerRing = Mathf.Abs(r - 0.32f);
                        if (ring < 0.03f || innerRing < 0.025f)
                        {
                            c = new Color(0.45f, 0.90f, 1.0f);
                        }
                        else if (Mathf.Abs(dx) < 0.025f || Mathf.Abs(dy) < 0.025f)
                        {
                            c = Color.Lerp(c, new Color(0.95f, 0.82f, 0.48f), 0.65f);
                        }
                    }
                    else
                    {
                        // AcademyCrestArt
                        c = Color.Lerp(new Color(0.07f, 0.16f, 0.28f), new Color(0.14f, 0.38f, 0.52f), ny);
                        float diamond = Mathf.Abs(dx) + Mathf.Abs(dy);
                        if (diamond < 0.62f && diamond > 0.52f)
                        {
                            c = new Color(0.94f, 0.78f, 0.38f);
                        }
                        else if (diamond <= 0.52f)
                        {
                            c = Color.Lerp(new Color(0.16f, 0.54f, 0.72f), new Color(0.38f, 0.88f, 0.96f), 1f - diamond);
                            if (Mathf.Abs(dx) < 0.04f || Mathf.Abs(dy) < 0.04f)
                            {
                                c = new Color(0.95f, 0.98f, 1.0f);
                            }
                        }
                    }

                    pixels[y * w + x] = (Color32)c;
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return tex;
        }

        private static void CreateKeepsakePrimitive(PrimitiveType type, string name, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private void CreateOrbitTorus(string name, Transform parent, Vector3 localPos, Quaternion localRot, float majorRadius, float minorRadius, Material mat)
        {
            const int majorSegs = 28;
            const int minorSegs = 10;
            var vertices = new Vector3[(majorSegs + 1) * (minorSegs + 1)];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[majorSegs * minorSegs * 6];

            for (int i = 0; i <= majorSegs; i++)
            {
                float u = (i / (float)majorSegs) * Mathf.PI * 2f;
                float cu = Mathf.Cos(u);
                float su = Mathf.Sin(u);
                var ringCenter = new Vector3(cu * majorRadius, 0f, su * majorRadius);

                for (int j = 0; j <= minorSegs; j++)
                {
                    float v = (j / (float)minorSegs) * Mathf.PI * 2f;
                    float cv = Mathf.Cos(v);
                    float sv = Mathf.Sin(v);
                    int idx = i * (minorSegs + 1) + j;
                    var normal = new Vector3(cu * cv, sv, su * cv).normalized;
                    normals[idx] = normal;
                    vertices[idx] = ringCenter + normal * minorRadius;
                }
            }

            int t = 0;
            for (int i = 0; i < majorSegs; i++)
            {
                for (int j = 0; j < minorSegs; j++)
                {
                    int a = i * (minorSegs + 1) + j;
                    int b = (i + 1) * (minorSegs + 1) + j;
                    int c = (i + 1) * (minorSegs + 1) + (j + 1);
                    int d = i * (minorSegs + 1) + (j + 1);
                    triangles[t++] = a;
                    triangles[t++] = b;
                    triangles[t++] = d;
                    triangles[t++] = b;
                    triangles[t++] = c;
                    triangles[t++] = d;
                }
            }

            var mesh = new Mesh
            {
                name = $"{name}_Mesh",
                hideFlags = HideFlags.HideAndDontSave
            };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            RegisterOwnedAsset(mesh);

            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        public static StudioBackdropPreset ParsePreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return StudioBackdropPreset.CozyStudyDesk;
            string n = raw.Trim().ToLowerInvariant().Replace("_", " ").Replace("-", " ");
            if (n.Contains("stage") || n.Contains("minimal") || n.Contains("webgl") || n == "option b" || n == "b")
            {
                return StudioBackdropPreset.StudioStage;
            }
            if (n.Contains("anime") || n.Contains("2.5d") || n == "option a" || n == "a" || n == "room")
            {
                return StudioBackdropPreset.AnimeRoom;
            }
            return StudioBackdropPreset.CozyStudyDesk;
        }

        public static string NormalizePresetName(string raw)
        {
            return ParsePreset(raw) switch
            {
                StudioBackdropPreset.AnimeRoom => "Anime Room",
                StudioBackdropPreset.StudioStage => "Studio Stage",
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

        private void AutoResolveChildReferences()
        {
            if (cozyStudyDeskRoot == null)
            {
                Transform tf = transform.Find("CozyStudyDeskRoot");
                if (tf != null) cozyStudyDeskRoot = tf.gameObject;
            }
            if (cozyStudyDeskRoot != null)
            {
                if (deskLampLight == null)
                {
                    deskLampLight = cozyStudyDeskRoot.GetComponentInChildren<Light>(true);
                }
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
            if (crystalHoloStageRoot != null && (_crystalFloorMat == null || _crystalEqPillars == null))
            {
                CacheCrystalHoloStageChildren();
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
            if (trackedCamera == null) trackedCamera = Camera.main;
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

            if (showCrystalHoloDance && crystalHoloStageRoot == null)
            {
                EnsureCrystalHoloStageBuilt();
            }

            bool showCozy = showCozyOpenFloorDance || (!hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.CozyStudyDesk);
            bool showRoom = !hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.AnimeRoom;
            bool showStage = !hiddenForArPassthrough && !_isDanceMode && activePreset == StudioBackdropPreset.StudioStage;

            if (cozyStudyDeskRoot != null) cozyStudyDeskRoot.SetActive(showCozy);
            if (animeRoomRoot != null) animeRoomRoot.SetActive(showRoom);
            if (studioStageRoot != null) studioStageRoot.SetActive(showStage);
            if (crystalHoloStageRoot != null) crystalHoloStageRoot.SetActive(showCrystalHoloDance);

            ApplyCozyOpenFloorDeskVisibility(showCozyOpenFloorDance);

            if (showCozy && deskAmbientParticles != null && !deskAmbientParticles.isPlaying)
            {
                deskAmbientParticles.Play(true);
            }
            if (showRoom && roomBokehParticles != null && !roomBokehParticles.isPlaying)
            {
                roomBokehParticles.Play(true);
            }
            if (showStage && stageAmbientParticles != null && !stageAmbientParticles.isPlaying)
            {
                stageAmbientParticles.Play(true);
            }
            if (showCrystalHoloDance && _crystalParticles != null && !_crystalParticles.isPlaying)
            {
                _crystalParticles.Play(true);
            }
        }

        private void ApplyCozyOpenFloorDeskVisibility(bool hideForegroundDeskForDance)
        {
            if (cozyStudyDeskRoot == null)
            {
                return;
            }

            if (hideForegroundDeskForDance)
            {
                for (int i = 0; i < OpenFloorHiddenDeskObjects.Length; i++)
                {
                    Transform child = FindDescendantRecursive(cozyStudyDeskRoot.transform, OpenFloorHiddenDeskObjects[i]);
                    if (child == null)
                    {
                        continue;
                    }
                    GameObject go = child.gameObject;
                    if (!_savedDeskPropStates.ContainsKey(go))
                    {
                        _savedDeskPropStates[go] = go.activeSelf;
                    }
                    if (go.activeSelf)
                    {
                        go.SetActive(false);
                    }
                }
            }
            else if (_savedDeskPropStates.Count > 0)
            {
                foreach (var kv in _savedDeskPropStates)
                {
                    if (kv.Key != null)
                    {
                        kv.Key.SetActive(kv.Value);
                    }
                }
                _savedDeskPropStates.Clear();
            }
        }

        public GameObject EnsureCrystalHoloStageBuilt()
        {
            if (crystalHoloStageRoot != null)
            {
                CacheCrystalHoloStageChildren();
                return crystalHoloStageRoot;
            }

            Transform existing = transform.Find("Stage_Crystal_Holo");
            if (existing != null)
            {
                crystalHoloStageRoot = existing.gameObject;
                CacheCrystalHoloStageChildren();
                return crystalHoloStageRoot;
            }

            var root = new GameObject("Stage_Crystal_Holo");
            root.transform.SetParent(transform, false);

            Shader floorShader = Shader.Find("JoyfulPascal/CrystalHoloStageFloor")
                ?? Shader.Find("JoyfulPascal/AnimeStudioStageFloor")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (floorShader != null)
            {
                _crystalFloorMat = new Material(floorShader) { name = "CrystalHoloStageFloor_Mat" };
                if (_crystalFloorMat.HasProperty("_FloorBaseColor")) _crystalFloorMat.SetColor("_FloorBaseColor", new Color(0.022f, 0.036f, 0.088f, 0.94f));
                if (_crystalFloorMat.HasProperty("_SpotlightColor")) _crystalFloorMat.SetColor("_SpotlightColor", new Color(0.095f, 0.245f, 0.460f, 0.58f));
                if (_crystalFloorMat.HasProperty("_MagicCyanColor")) _crystalFloorMat.SetColor("_MagicCyanColor", new Color(0.360f, 0.910f, 1.000f, 0.95f));
                if (_crystalFloorMat.HasProperty("_MagicVioletColor")) _crystalFloorMat.SetColor("_MagicVioletColor", new Color(0.620f, 0.480f, 1.000f, 0.85f));
                if (_crystalFloorMat.HasProperty("_MaxRadius")) _crystalFloorMat.SetFloat("_MaxRadius", 3.25f);
                if (_crystalFloorMat.HasProperty("_ContactShadowStrength")) _crystalFloorMat.SetFloat("_ContactShadowStrength", 0.55f);

                var floorQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                floorQuad.name = "CrystalHoloFloor";
                floorQuad.transform.SetParent(root.transform, false);
                floorQuad.transform.localPosition = new Vector3(0f, 0.001f, 0f);
                floorQuad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                floorQuad.transform.localScale = new Vector3(7.6f, 7.6f, 1f);
                StripCollider(floorQuad);
                var floorMr = floorQuad.GetComponent<MeshRenderer>();
                floorMr.sharedMaterial = _crystalFloorMat;
                floorMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            Shader bgShader = Shader.Find("JoyfulPascal/AnimeStudioBackdrop")
                ?? Shader.Find("JoyfulPascal/StudioStageBackdrop")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (bgShader != null)
            {
                _crystalBackdropMat = new Material(bgShader) { name = "CrystalHoloBackdrop_Mat" };
                if (_crystalBackdropMat.HasProperty("_CenterColor")) _crystalBackdropMat.SetColor("_CenterColor", new Color(0.11f, 0.16f, 0.34f, 1f));
                if (_crystalBackdropMat.HasProperty("_MidColor")) _crystalBackdropMat.SetColor("_MidColor", new Color(0.05f, 0.07f, 0.18f, 1f));
                if (_crystalBackdropMat.HasProperty("_OuterColor")) _crystalBackdropMat.SetColor("_OuterColor", new Color(0.02f, 0.03f, 0.08f, 1f));
                if (_crystalBackdropMat.HasProperty("_AccentGlowColor")) _crystalBackdropMat.SetColor("_AccentGlowColor", new Color(0.28f, 0.86f, 1.0f, 0.24f));

                var bgQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                bgQuad.name = "CrystalHoloBackdrop";
                bgQuad.transform.SetParent(root.transform, false);
                bgQuad.transform.localPosition = new Vector3(0f, 1.80f, -2.90f);
                bgQuad.transform.localScale = new Vector3(9.6f, 5.2f, 1f);
                StripCollider(bgQuad);
                var bgMr = bgQuad.GetComponent<MeshRenderer>();
                bgMr.sharedMaterial = _crystalBackdropMat;
                bgMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // 12 holographic cyan/violet equalizer pillars in a rear semicircular arc
            var pillarsGroup = new GameObject("CrystalEqPillars");
            pillarsGroup.transform.SetParent(root.transform, false);
            const int PillarCount = 12;
            _crystalEqPillars = new Transform[PillarCount];
            _crystalEqMats = new Material[PillarCount];
            Shader pillarShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Standard");
            for (int i = 0; i < PillarCount; i++)
            {
                float frac = i / (float)(PillarCount - 1);
                float angleDeg = Mathf.Lerp(-60f, 60f, frac);
                float rad = angleDeg * Mathf.Deg2Rad;
                float radius = 1.68f;
                float x = Mathf.Sin(rad) * radius;
                float z = -0.35f - Mathf.Cos(rad) * radius;

                var pillar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pillar.name = $"EqPillar_{i:D2}";
                pillar.transform.SetParent(pillarsGroup.transform, false);
                float initH = 0.48f + 0.35f * Mathf.Sin(frac * Mathf.PI);
                pillar.transform.localPosition = new Vector3(x, initH * 0.5f, z);
                pillar.transform.localRotation = Quaternion.Euler(0f, -angleDeg, 0f);
                pillar.transform.localScale = new Vector3(0.095f, initH, 0.095f);
                StripCollider(pillar);

                if (pillarShader != null)
                {
                    Color c = Color.Lerp(new Color(0.20f, 0.88f, 1.0f, 1f), new Color(0.72f, 0.46f, 1.0f, 1f), frac);
                    var pMat = new Material(pillarShader) { name = $"CrystalEqMat_{i:D2}" };
                    pMat.SetColor("_BaseColor", c);
                    if (pMat.HasProperty("_EmissionColor")) pMat.SetColor("_EmissionColor", c * 1.6f);
                    pillar.GetComponent<MeshRenderer>().sharedMaterial = pMat;
                    pillar.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    _crystalEqMats[i] = pMat;
                }
                _crystalEqPillars[i] = pillar.transform;
            }

            // 2 soft volumetric spotlight beams + 2 beat-reactive Lights
            var lightsGroup = new GameObject("CrystalSpotlights");
            lightsGroup.transform.SetParent(root.transform, false);
            _crystalSpotCones = new Material[2];
            _crystalBeatLights = new Light[2];
            Shader coneShader = Shader.Find("JoyfulPascal/SoftRadialQuad") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
            float[] coneX = { -0.95f, 0.95f };
            float[] coneTilt = { -22f, 22f };
            Color[] coneCols =
            {
                new Color(0.32f, 0.88f, 1.0f, 0.14f),
                new Color(0.72f, 0.48f, 1.0f, 0.14f)
            };
            for (int i = 0; i < 2; i++)
            {
                var cone = GameObject.CreatePrimitive(PrimitiveType.Quad);
                cone.name = $"CrystalSpotCone_{i}";
                cone.transform.SetParent(lightsGroup.transform, false);
                cone.transform.localPosition = new Vector3(coneX[i], 1.55f, -1.15f);
                cone.transform.localRotation = Quaternion.Euler(0f, 180f, coneTilt[i]);
                cone.transform.localScale = new Vector3(1.15f, 3.60f, 1f);
                StripCollider(cone);
                if (coneShader != null)
                {
                    var cMat = new Material(coneShader) { name = $"CrystalSpotConeMat_{i}" };
                    cMat.SetColor("_Color", coneCols[i]);
                    if (cMat.HasProperty("_BaseColor")) cMat.SetColor("_BaseColor", coneCols[i]);
                    if (cMat.HasProperty("_Mode")) cMat.SetFloat("_Mode", 1f);
                    if (cMat.HasProperty("_Falloff")) cMat.SetFloat("_Falloff", 2.5f);
                    if (cMat.HasProperty("_ShimmerSpeed")) cMat.SetFloat("_ShimmerSpeed", 0.55f);
                    var mr = cone.GetComponent<MeshRenderer>();
                    mr.sharedMaterial = cMat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    _crystalSpotCones[i] = cMat;
                }

                var lightGo = new GameObject($"CrystalBeatLight_{i}");
                lightGo.transform.SetParent(lightsGroup.transform, false);
                lightGo.transform.localPosition = new Vector3(coneX[i] * 1.15f, 2.35f, 0.85f);
                lightGo.transform.LookAt(root.transform.position + new Vector3(0f, 0.90f, 0f));
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Spot;
                l.spotAngle = 48f;
                l.range = 8.0f;
                l.color = i == 0 ? new Color(0.45f, 0.90f, 1.00f) : new Color(0.78f, 0.56f, 1.00f);
                l.intensity = 1.6f;
                l.shadows = LightShadows.None;
                _crystalBeatLights[i] = l;
            }

            // Drifting starlight / crystal dust particles (soft radial bokeh sprite)
            var psGo = new GameObject("CrystalStarlightParticles");
            psGo.transform.SetParent(root.transform, false);
            psGo.transform.localPosition = new Vector3(0f, 0.15f, -0.35f);
            var ps = psGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = 4.6f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.14f, 0.36f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.062f);
            main.maxParticles = 72;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.45f, 0.94f, 1.00f, 0.65f),
                new Color(0.84f, 0.72f, 1.00f, 0.60f));
            var emission = ps.emission;
            emission.rateOverTime = 16f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 2.15f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);
            vel.y = new ParticleSystem.MinMaxCurve(0.22f, 0.46f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);
            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var pGrad = new Gradient();
            pGrad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.25f), new GradientAlphaKey(0.85f, 0.75f), new GradientAlphaKey(0f, 1f) });
            colLife.color = new ParticleSystem.MinMaxGradient(pGrad);

            var psRenderer = psGo.GetComponent<ParticleSystemRenderer>();
            Shader psShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (psRenderer != null && psShader != null)
            {
                Texture2D bokehTex = CreateSoftStarBokehTexture();
                var pMat = new Material(psShader) { name = "CrystalStarlightParticleMat" };
                if (pMat.HasProperty("_BaseMap")) pMat.SetTexture("_BaseMap", bokehTex);
                if (pMat.HasProperty("_MainTex")) pMat.SetTexture("_MainTex", bokehTex);
                pMat.mainTexture = bokehTex;
                if (pMat.HasProperty("_BaseColor")) pMat.SetColor("_BaseColor", new Color(0.85f, 0.96f, 1f, 0.85f));
                if (pMat.HasProperty("_Surface")) pMat.SetFloat("_Surface", 1f);
                if (pMat.HasProperty("_Blend")) pMat.SetFloat("_Blend", 2f);
                if (pMat.HasProperty("_SrcBlend")) pMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (pMat.HasProperty("_DstBlend")) pMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                if (pMat.HasProperty("_ZWrite")) pMat.SetFloat("_ZWrite", 0f);
                pMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                pMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                psRenderer.sharedMaterial = pMat;
                psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psRenderer.receiveShadows = false;
            }
            ps.Simulate(2.0f, true, true);
            _crystalParticles = ps;

            crystalHoloStageRoot = root;
            crystalHoloStageRoot.SetActive(!hiddenForArPassthrough && _isDanceMode && danceStageMode == DanceStageMode.CrystalHoloStage);
            return crystalHoloStageRoot;
        }

        private void CacheCrystalHoloStageChildren()
        {
            if (crystalHoloStageRoot == null) return;
            Transform floorTf = crystalHoloStageRoot.transform.Find("CrystalHoloFloor");
            if (floorTf != null && _crystalFloorMat == null)
            {
                var mr = floorTf.GetComponent<MeshRenderer>();
                if (mr != null) _crystalFloorMat = mr.sharedMaterial;
            }
            Transform bgTf = crystalHoloStageRoot.transform.Find("CrystalHoloBackdrop");
            if (bgTf != null && _crystalBackdropMat == null)
            {
                var mr = bgTf.GetComponent<MeshRenderer>();
                if (mr != null) _crystalBackdropMat = mr.sharedMaterial;
            }
            Transform pillarsGroup = crystalHoloStageRoot.transform.Find("CrystalEqPillars");
            if (pillarsGroup != null && (_crystalEqPillars == null || _crystalEqPillars.Length == 0))
            {
                int count = pillarsGroup.childCount;
                _crystalEqPillars = new Transform[count];
                _crystalEqMats = new Material[count];
                for (int i = 0; i < count; i++)
                {
                    Transform c = pillarsGroup.GetChild(i);
                    _crystalEqPillars[i] = c;
                    var mr = c.GetComponent<MeshRenderer>();
                    if (mr != null) _crystalEqMats[i] = mr.sharedMaterial;
                }
            }
            Transform lightsGroup = crystalHoloStageRoot.transform.Find("CrystalSpotlights");
            if (lightsGroup != null)
            {
                if (_crystalSpotCones == null)
                {
                    var cones = new List<Material>();
                    for (int i = 0; i < 2; i++)
                    {
                        Transform cf = lightsGroup.Find($"CrystalSpotCone_{i}");
                        var mr = cf != null ? cf.GetComponent<MeshRenderer>() : null;
                        if (mr != null && mr.sharedMaterial != null) cones.Add(mr.sharedMaterial);
                    }
                    _crystalSpotCones = cones.ToArray();
                }
                if (_crystalBeatLights == null)
                {
                    _crystalBeatLights = lightsGroup.GetComponentsInChildren<Light>(true);
                }
            }
            if (_crystalParticles == null)
            {
                Transform psTf = crystalHoloStageRoot.transform.Find("CrystalStarlightParticles");
                if (psTf != null)
                {
                    _crystalParticles = psTf.GetComponent<ParticleSystem>();
                    var psr = psTf.GetComponent<ParticleSystemRenderer>();
                    if (psr != null && psr.sharedMaterial != null && psr.sharedMaterial.mainTexture == null)
                    {
                        Texture2D bokehTex = CreateSoftStarBokehTexture();
                        if (psr.sharedMaterial.HasProperty("_BaseMap")) psr.sharedMaterial.SetTexture("_BaseMap", bokehTex);
                        if (psr.sharedMaterial.HasProperty("_MainTex")) psr.sharedMaterial.SetTexture("_MainTex", bokehTex);
                        psr.sharedMaterial.mainTexture = bokehTex;
                    }
                }
            }
        }

        private void AnimateCrystalStageIdle(float dt)
        {
            if (_crystalFloorMat != null && _danceBeatPulse <= 0.01f)
            {
                float idlePulse = 0.25f + 0.25f * Mathf.Sin(Time.time * 4.0f);
                _crystalFloorMat.SetFloat("_BeatPulse", idlePulse);
            }
        }

        private static Texture2D CreateSoftStarBokehTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float glow = Mathf.Pow(Mathf.Clamp01(1f - r), 2.1f);
                    float cross = Mathf.Exp(-Mathf.Abs(dx) * 8f) * Mathf.Exp(-Mathf.Abs(dy) * 2.2f)
                                + Mathf.Exp(-Mathf.Abs(dy) * 8f) * Mathf.Exp(-Mathf.Abs(dx) * 2.2f);
                    float a = Mathf.Clamp01(glow * 0.92f + cross * 0.28f * Mathf.Clamp01(1f - r));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }

        private static Transform FindDescendantRecursive(Transform parent, string targetName)
        {
            if (parent == null || string.IsNullOrEmpty(targetName)) return null;
            if (string.Equals(parent.name, targetName, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindDescendantRecursive(parent.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static void StripCollider(GameObject go)
        {
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
        }

        private void ApplyMoodImmediate(string mood)
        {
            string m = (mood ?? "Studio Dark").Trim().ToLowerInvariant();

            Color roomTint = new Color(0.95f, 0.97f, 1.00f, 1f);
            float roomExposure = 0.94f;
            Color winGlow = new Color(0.68f, 0.85f, 1.0f, 1f);
            float winGlowInt = 0.09f;
            Color shaftCol = new Color(0.76f, 0.88f, 1.0f, 0.13f);
            Color roomFloorGlow = new Color(0.72f, 0.84f, 1.0f, 0.12f);

            Color stageCenter = new Color(0.137f, 0.192f, 0.322f, 1f);
            Color stageMid = new Color(0.067f, 0.094f, 0.161f, 1f);
            Color stageOuter = new Color(0.031f, 0.047f, 0.082f, 1f);
            Color stageAccent = new Color(0.431f, 0.906f, 0.718f, 0.06f);
            Color floorSpot = new Color(0.165f, 0.275f, 0.425f, 0.55f);
            Color floorGrid = new Color(0.431f, 0.906f, 0.718f, 0.50f);

            Color lampCol = new Color(1.0f, 0.78f, 0.44f);
            float lampInt = 0.12f;
            Color skylineEm = new Color(0.55f, 0.62f, 0.82f, 1f);

            if (m.Contains("daylight"))
            {
                roomTint = new Color(1.06f, 1.02f, 0.95f, 1f);
                roomExposure = 1.06f;
                winGlow = new Color(1.00f, 0.96f, 0.82f, 1f);
                winGlowInt = 0.18f;
                shaftCol = new Color(1.00f, 0.96f, 0.82f, 0.17f);
                roomFloorGlow = new Color(1.00f, 0.95f, 0.84f, 0.16f);

                stageCenter = new Color(0.180f, 0.340f, 0.520f, 1f);
                stageMid = new Color(0.090f, 0.180f, 0.300f, 1f);
                stageOuter = new Color(0.045f, 0.090f, 0.165f, 1f);
                stageAccent = new Color(0.729f, 0.902f, 0.992f, 0.15f);
                floorSpot = new Color(0.240f, 0.420f, 0.620f, 0.55f);
                floorGrid = new Color(0.729f, 0.902f, 0.992f, 0.52f);

                lampCol = new Color(1.0f, 0.88f, 0.65f);
                lampInt = 0.10f;
                skylineEm = new Color(0.95f, 0.96f, 1.05f, 1f);
            }
            else if (m.Contains("sunset"))
            {
                roomTint = new Color(1.08f, 0.88f, 0.76f, 1f);
                roomExposure = 0.96f;
                winGlow = new Color(1.00f, 0.72f, 0.42f, 1f);
                winGlowInt = 0.20f;
                shaftCol = new Color(1.00f, 0.74f, 0.42f, 0.18f);
                roomFloorGlow = new Color(1.00f, 0.76f, 0.48f, 0.16f);

                stageCenter = new Color(0.353f, 0.141f, 0.267f, 1f);
                stageMid = new Color(0.169f, 0.075f, 0.157f, 1f);
                stageOuter = new Color(0.071f, 0.031f, 0.078f, 1f);
                stageAccent = new Color(0.984f, 0.749f, 0.141f, 0.14f);
                floorSpot = new Color(0.450f, 0.200f, 0.220f, 0.55f);
                floorGrid = new Color(0.984f, 0.749f, 0.141f, 0.50f);

                lampCol = new Color(1.0f, 0.72f, 0.34f);
                lampInt = 0.18f;
                skylineEm = new Color(1.02f, 0.66f, 0.48f, 1f);
            }
            else if (m.Contains("midnight") || m.Contains("neon"))
            {
                roomTint = new Color(0.76f, 0.84f, 1.06f, 1f);
                roomExposure = 0.86f;
                winGlow = new Color(0.35f, 0.90f, 1.00f, 1f);
                winGlowInt = 0.17f;
                shaftCol = new Color(0.42f, 0.86f, 1.00f, 0.14f);
                roomFloorGlow = new Color(0.45f, 0.82f, 1.00f, 0.14f);

                stageCenter = new Color(0.180f, 0.102f, 0.369f, 1f);
                stageMid = new Color(0.071f, 0.082f, 0.188f, 1f);
                stageOuter = new Color(0.020f, 0.027f, 0.071f, 1f);
                stageAccent = new Color(0.220f, 0.741f, 0.973f, 0.18f);
                floorSpot = new Color(0.240f, 0.180f, 0.480f, 0.60f);
                floorGrid = new Color(0.220f, 0.741f, 0.973f, 0.58f);

                lampCol = new Color(0.55f, 0.82f, 1.0f);
                lampInt = 0.16f;
                skylineEm = new Color(0.40f, 0.52f, 0.85f, 1f);
            }

            if (deskLampLight != null)
            {
                deskLampLight.color = lampCol;
                deskLampLight.intensity = lampInt;
                deskLampLight.range = 2.4f;
            }
            if (windowSkylineMaterial != null && windowSkylineMaterial.HasProperty("_EmissionColor"))
            {
                windowSkylineMaterial.SetColor("_EmissionColor", skylineEm);
            }

            if (roomBackdropMaterial != null)
            {
                roomBackdropMaterial.SetColor("_TintColor", roomTint);
                roomBackdropMaterial.SetFloat("_Exposure", roomExposure);
                roomBackdropMaterial.SetColor("_WindowGlowTint", winGlow);
                roomBackdropMaterial.SetFloat("_WindowGlowIntensity", winGlowInt);
            }
            if (roomShaftMaterial != null)
            {
                roomShaftMaterial.SetColor("_Color", shaftCol);
            }
            if (roomFloorGlowMaterial != null)
            {
                roomFloorGlowMaterial.SetColor("_Color", roomFloorGlow);
            }

            if (stageBackdropMaterial != null)
            {
                stageBackdropMaterial.SetColor("_CenterColor", stageCenter);
                stageBackdropMaterial.SetColor("_MidColor", stageMid);
                stageBackdropMaterial.SetColor("_OuterColor", stageOuter);
                stageBackdropMaterial.SetColor("_AccentGlowColor", stageAccent);
            }
            if (stageFloorMaterial != null)
            {
                stageFloorMaterial.SetColor("_SpotlightColor", floorSpot);
                stageFloorMaterial.SetColor("_GridColor", floorGrid);
            }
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
