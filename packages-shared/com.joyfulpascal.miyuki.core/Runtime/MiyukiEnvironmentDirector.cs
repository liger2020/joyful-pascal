using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
namespace JoyfulPascal.Miyuki.Core
{
    public enum WorkPeriod
    {
        Morning = 0,
        Noon = 1,
        Sunset = 2,
        Night = 3,
        Auto = 4
    }

    public enum WeatherPreset
    {
        Clear = 0,
        LightRain = 1,
        Snowflakes = 2,
        CherryBlossoms = 3,
        ShootingStars = 4,
        Fireworks = 5
    }

    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class MiyukiEnvironmentDirector : MonoBehaviour
    {
        public const float DefaultCrossFadeSeconds = 1.2f;

        [Serializable]
        public struct StageDirectionalBounceSh
        {
            public Color skyTopBounce;
            public Color windowHorizonBounce;
            public Color warmFloorBounce;
            public Color characterRimTint;
            public Vector3 dominantBounceDir;

            public static StageDirectionalBounceSh Lerp(in StageDirectionalBounceSh a, in StageDirectionalBounceSh b, float t)
            {
                float k = Mathf.Clamp01(t);
                Vector3 da = a.dominantBounceDir.sqrMagnitude > 1e-4f ? a.dominantBounceDir.normalized : Vector3.forward;
                Vector3 db = b.dominantBounceDir.sqrMagnitude > 1e-4f ? b.dominantBounceDir.normalized : Vector3.forward;
                Vector3 dir = Vector3.Slerp(da, db, k);
                return new StageDirectionalBounceSh
                {
                    skyTopBounce = Color.Lerp(a.skyTopBounce, b.skyTopBounce, k),
                    windowHorizonBounce = Color.Lerp(a.windowHorizonBounce, b.windowHorizonBounce, k),
                    warmFloorBounce = Color.Lerp(a.warmFloorBounce, b.warmFloorBounce, k),
                    characterRimTint = Color.Lerp(a.characterRimTint, b.characterRimTint, k),
                    dominantBounceDir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward
                };
            }

            public bool IsFinite()
            {
                return IsColorFinite(skyTopBounce)
                    && IsColorFinite(windowHorizonBounce)
                    && IsColorFinite(warmFloorBounce)
                    && IsColorFinite(characterRimTint)
                    && !float.IsNaN(dominantBounceDir.x) && !float.IsInfinity(dominantBounceDir.x)
                    && !float.IsNaN(dominantBounceDir.y) && !float.IsInfinity(dominantBounceDir.y)
                    && !float.IsNaN(dominantBounceDir.z) && !float.IsInfinity(dominantBounceDir.z);
            }

            private static bool IsColorFinite(Color c)
            {
                return !float.IsNaN(c.r) && !float.IsInfinity(c.r)
                    && !float.IsNaN(c.g) && !float.IsInfinity(c.g)
                    && !float.IsNaN(c.b) && !float.IsInfinity(c.b)
                    && !float.IsNaN(c.a) && !float.IsInfinity(c.a);
            }
        }

        [Serializable]
        public struct EnvironmentLookState
        {
            public Color skyTopColor;
            public Color skyHorizonColor;
            public Color skySunMoonColor;
            public Color skyBuildingTint;
            public float skyStarIntensity;
            public float skyWindowLightScale;

            public Color keyColor;
            public float keyIntensity;
            public Vector3 keyPosition;

            public Color fillColor;
            public float fillIntensity;
            public Vector3 fillPosition;

            public Color rimColor;
            public float rimIntensity;
            public Vector3 rimPosition;

            public Color ambientSky;
            public Color ambientEquator;
            public Color ambientGround;

            public Color deskLampColor;
            public float deskLampIntensity;

            public Color mtoonGlobalRimTint;
            public Color backdropRoomTint;
            public float backdropRoomExposure;
            public Vector3 giWeights;
            public Color splitToningShadows;
            public Color splitToningHighlights;
            public float splitToningBalance;

            public static EnvironmentLookState Lerp(in EnvironmentLookState a, in EnvironmentLookState b, float t)
            {
                float u = Mathf.Clamp01(t);
                return new EnvironmentLookState
                {
                    skyTopColor = Color.Lerp(a.skyTopColor, b.skyTopColor, u),
                    skyHorizonColor = Color.Lerp(a.skyHorizonColor, b.skyHorizonColor, u),
                    skySunMoonColor = Color.Lerp(a.skySunMoonColor, b.skySunMoonColor, u),
                    skyBuildingTint = Color.Lerp(a.skyBuildingTint, b.skyBuildingTint, u),
                    skyStarIntensity = Mathf.Lerp(a.skyStarIntensity, b.skyStarIntensity, u),
                    skyWindowLightScale = Mathf.Lerp(a.skyWindowLightScale, b.skyWindowLightScale, u),
                    keyColor = Color.Lerp(a.keyColor, b.keyColor, u),
                    keyIntensity = Mathf.Lerp(a.keyIntensity, b.keyIntensity, u),
                    keyPosition = Vector3.Lerp(a.keyPosition, b.keyPosition, u),
                    fillColor = Color.Lerp(a.fillColor, b.fillColor, u),
                    fillIntensity = Mathf.Lerp(a.fillIntensity, b.fillIntensity, u),
                    fillPosition = Vector3.Lerp(a.fillPosition, b.fillPosition, u),
                    rimColor = Color.Lerp(a.rimColor, b.rimColor, u),
                    rimIntensity = Mathf.Lerp(a.rimIntensity, b.rimIntensity, u),
                    rimPosition = Vector3.Lerp(a.rimPosition, b.rimPosition, u),
                    ambientSky = Color.Lerp(a.ambientSky, b.ambientSky, u),
                    ambientEquator = Color.Lerp(a.ambientEquator, b.ambientEquator, u),
                    ambientGround = Color.Lerp(a.ambientGround, b.ambientGround, u),
                    deskLampColor = Color.Lerp(a.deskLampColor, b.deskLampColor, u),
                    deskLampIntensity = Mathf.Lerp(a.deskLampIntensity, b.deskLampIntensity, u),
                    mtoonGlobalRimTint = Color.Lerp(a.mtoonGlobalRimTint, b.mtoonGlobalRimTint, u),
                    backdropRoomTint = Color.Lerp(a.backdropRoomTint, b.backdropRoomTint, u),
                    backdropRoomExposure = Mathf.Lerp(a.backdropRoomExposure, b.backdropRoomExposure, u),
                    giWeights = Vector3.Lerp(a.giWeights, b.giWeights, u),
                    splitToningShadows = Color.Lerp(a.splitToningShadows, b.splitToningShadows, u),
                    splitToningHighlights = Color.Lerp(a.splitToningHighlights, b.splitToningHighlights, u),
                    splitToningBalance = Mathf.Lerp(a.splitToningBalance, b.splitToningBalance, u)
                };
            }
        }

        [Header("Active Modes")]
        [SerializeField] private WorkPeriod workPeriod = WorkPeriod.Auto;
        [SerializeField] private WeatherPreset weatherPreset = WeatherPreset.Clear;
        [SerializeField] private float crossFadeSeconds = DefaultCrossFadeSeconds;
        [SerializeField] private bool quietLateNightWarmthEnabled;

        [Header("Scene References")]
        [SerializeField] private MonoBehaviour urpSetup;
        [SerializeField] private MiyukiBackdropController backdropController;
        [SerializeField] private Light keyLight;
        [SerializeField] private Light fillLight;
        [SerializeField] private Light rimLight;
        [SerializeField] private Light deskLampLight;
        [SerializeField] private Material windowSkylineMaterial;
        [SerializeField] private Material windowGlassMaterial;
        [SerializeField] private Material windowLightShaftMaterial;
        [SerializeField] private Material fairyLightGlowMaterial;
        [SerializeField] private GameObject avatarRoot;

        [Header("2K Painted Skyline Vistas")]
        [SerializeField] private Texture2D morningVistaTex;
        [SerializeField] private Texture2D noonVistaTex;
        [SerializeField] private Texture2D sunsetVistaTex;
        [SerializeField] private Texture2D nightVistaTex;

        [Header("Weather Particle Emitters")]
        [SerializeField] private GameObject weatherVfxRoot;
        [SerializeField] private ParticleSystem lightRainEmitter;
        [SerializeField] private ParticleSystem snowflakesEmitter;
        [SerializeField] private ParticleSystem cherryBlossomsEmitter;
        [SerializeField] private ParticleSystem shootingStarsEmitter;
        [SerializeField] private ParticleSystem fireworksEmitter;

        private IMiyukiClock _clock;
        private Func<DateTime> _localTimeOverride;
        private bool _hasInitializedState;
        private bool _isBlending;
        private float _blendElapsed;
        private EnvironmentLookState _blendFromState;
        private EnvironmentLookState _currentState;
        private EnvironmentLookState _targetState;
        private EnvironmentLookState _lastAppliedLookState;
        private WorkPeriod _lastAutoPeriod = WorkPeriod.Night;
        private Texture2D _vistaFromTex;
        private Texture2D _vistaToTex;
        private float _vistaBlendFactor;
        private float _weatherTime;
        private float _rainGlassWeight;
        private readonly Dictionary<Material, Color> _baseMToonRimColors = new Dictionary<Material, Color>();
        private Material _runtimeParticleMat;
        private Material _runtimeAlphaParticleMat;
        private Material _panoramicSkyboxMat;
        private bool _skyboxAppliedByDirector;
        private Texture2D _runtimeParticleTex;
        private Texture2D _deskLampSpotCookie;
        private MiyukiIblProbeController _iblProbeController;
        private MiyukiGpuWeatherController _gpuWeather;
        private MiyukiAvatarContext _context;
        private bool? _lastWeatherBackdropVisible;
        private bool _weatherCaptureHidden;
        private bool _lookStateDirty = true;
        private float _lastAutoEvaluatedHour = -100f;
        private bool _hasLastBackdropKey;
        private StudioBackdropPreset _lastBackdropPreset;
        private DanceStageMode _lastDanceStageMode;
        private bool _lastIsDanceMode;
        private bool _lastIsArHidden;
        private bool _lastBackdropActive;
        private string _lastBackdropMood;
        private GaussianSplatAsset _lastSplatAsset;
        private bool _lastExternalLightingOverride;
        private bool _lastTransparentOverlay;
        private Shader _cachedPanoramicSkyShader;
        private string _cachedHdriPath;
        private Cubemap _cachedHdriCubemap;
        private GameObject _lastRimTintAvatarRoot;
        private Color _lastAppliedRimTint;
        private bool _hasAppliedRimTint;
        private Volume _cachedGlobalVolume;
        private Texture2D _cachedAnimeRampLut;
        private StageDirectionalBounceSh _lastAppliedStageBounceSh;
        private StudioBackdropPreset _lastAppliedBounceStage = StudioBackdropPreset.CozyStudyDesk;
        private StageDirectionalBounceSh _blendFromStageBounceSh;
        private StudioBackdropPreset _blendFromBounceStage = StudioBackdropPreset.CozyStudyDesk;
        private bool _hasBlendFromBounceSnapshot;
        private WorkPeriod _blendFromPeriod = WorkPeriod.Night;
        private bool _blendFromWasAuto;
        private float _blendFromAutoHour;
        private WorkPeriod _lastSettledWorkPeriod = WorkPeriod.Auto;
        private float _currentBlendSmoothT = 1f;
        private MiyukiBackdropController _subscribedBackdrop;
        private bool _isApplyingLookState;
        private bool _moodAtmosphereActive;
        private WeatherPreset _preMoodWeatherPreset = WeatherPreset.Clear;
        private MoodWeatherAtmosphereSpec _moodAtmosphereSpec;
        private bool _gentleWarmthActive;
        private Color _gentleWarmthTint = Color.white;

        public bool IsWeatherCaptureHidden => _weatherCaptureHidden;
        public MiyukiGpuWeatherController GpuWeatherController => _gpuWeather;
        public bool IsGpuWeatherActive => _gpuWeather != null && _gpuWeather.IsReady;
        public bool IsMoodAtmosphereActive => _moodAtmosphereActive;
        public MoodWeatherAtmosphereSpec ActiveMoodAtmosphere => _moodAtmosphereSpec;
        public bool IsGentleWarmthActive => _gentleWarmthActive;
        public Color GentleWarmthTint => _gentleWarmthTint;
        public bool IsRealityLockTintActive => _realityLockTintActive;
        public Color RealityLockTint => _realityLockTint;
        public float RealityLockTintWeight => _realityLockTintWeight;
        private bool _realityLockTintActive;
        private Color _realityLockTint = Color.white;
        private float _realityLockTintWeight;
        public float CurtainAmbientScale { get; set; } = 1f;
        public bool IsDeskLampUserOff { get; set; } = false;

        /// <summary>
        /// Feature #16 (C5): Applies Wave 3.1 Chameleon Light ambient tint strictly clamped to [0.82, 1.18]
        /// while bypassing Studio Baseline lock and ExternalLightingOverrideActive.
        /// </summary>
        public void SetRealityLockChameleonTint(Color tint, float weight01, bool active)
        {
            float w = active && float.IsFinite(weight01) ? Mathf.Clamp01(weight01) : 0f;
            bool nextActive = active && w > 0.001f;
            Color clamped = nextActive ? LumenMirrorLightMath.ClampExternalBounceTint(tint) : Color.white;
            bool changed = _realityLockTintActive != nextActive ||
                Mathf.Abs(_realityLockTintWeight - w) > 0.002f ||
                Mathf.Abs(_realityLockTint.r - clamped.r) > 0.002f ||
                Mathf.Abs(_realityLockTint.g - clamped.g) > 0.002f ||
                Mathf.Abs(_realityLockTint.b - clamped.b) > 0.002f;
            _realityLockTintActive = nextActive;
            _realityLockTint = clamped;
            _realityLockTintWeight = nextActive ? w : 0f;
            if (changed)
            {
                _lookStateDirty = true;
                if (_hasInitializedState)
                {
                    ApplyLookState(_currentState);
                }
            }
        }

        /// <summary>
        /// Round 2 (#23 / F4): Applies a cel-safe (&lt;= +/-18%) desk warmth tint from Gentle Sense
        /// while strictly respecting Studio Baseline lock and ExternalLightingOverrideActive.
        /// </summary>
        public void SetGentleWarmthTint(float r, float g, float b, bool active)
        {
            float sr = active && float.IsFinite(r) ? Mathf.Clamp(r, 0.82f, 1.18f) : 1f;
            float sg = active && float.IsFinite(g) ? Mathf.Clamp(g, 0.82f, 1.18f) : 1f;
            float sb = active && float.IsFinite(b) ? Mathf.Clamp(b, 0.82f, 1.18f) : 1f;
            Color next = new Color(sr, sg, sb, 1f);
            bool changed = _gentleWarmthActive != active ||
                Mathf.Abs(_gentleWarmthTint.r - next.r) > 0.002f ||
                Mathf.Abs(_gentleWarmthTint.g - next.g) > 0.002f ||
                Mathf.Abs(_gentleWarmthTint.b - next.b) > 0.002f;
            _gentleWarmthActive = active;
            _gentleWarmthTint = next;
            if (changed)
            {
                _lookStateDirty = true;
                ApplyLookState(_currentState);
            }
        }

        /// <summary>
        /// Round 1 (#42 / C14): Applies damped Mood Weather atmosphere (weather preset, particle density,
        /// fog scale, sunbeam scale) non-destructively while respecting Studio Baseline mode and ASMR guards.
        /// </summary>
        public void ApplyMoodWeatherAtmosphere(in MoodWeatherAtmosphereSpec spec, bool immediate = false)
        {
            if (!_moodAtmosphereActive)
            {
                _preMoodWeatherPreset = weatherPreset;
            }
            _moodAtmosphereActive = true;
            _moodAtmosphereSpec = spec;
            _gpuWeather?.SetDensityScale(spec.Density01);
            if (weatherPreset != spec.Weather)
            {
                SetWeatherPreset(spec.Weather, immediate);
            }
            if (_hasInitializedState)
            {
                ApplyLookState(_currentState);
            }
        }

        public void ClearMoodWeatherAtmosphere(bool immediate = false, bool restoreWeather = true)
        {
            if (!_moodAtmosphereActive) return;
            WeatherPreset priorWeather = _preMoodWeatherPreset;
            _moodAtmosphereActive = false;
            _moodAtmosphereSpec = default;
            _gpuWeather?.SetDensityScale(1.0f);
            if (restoreWeather && weatherPreset != priorWeather)
            {
                SetWeatherPreset(priorWeather, immediate);
            }
            if (_hasInitializedState)
            {
                if (immediate) ApplyImmediate();
                else ApplyLookState(_currentState);
            }
        }

        public bool IsStudioBaselineModeLocked => IsStudioBaselineLocked();

        private bool IsStudioBaselineLocked()
        {
            VolumeProfile activeProfile = ResolveGlobalVolumeProfile();
            return activeProfile != null &&
                activeProfile.TryGet<ColorAdjustments>(out var ca) &&
                ca != null &&
                !ca.active;
        }

        public void SetWeatherCaptureHidden(bool hidden)
        {
            _weatherCaptureHidden = hidden;
            _gpuWeather?.SetCaptureHidden(hidden);
            SetEmitterRendererEnabled(lightRainEmitter, !hidden);
            SetEmitterRendererEnabled(snowflakesEmitter, !hidden);
            SetEmitterRendererEnabled(cherryBlossomsEmitter, !hidden);
            SetEmitterRendererEnabled(shootingStarsEmitter, !hidden);
            SetEmitterRendererEnabled(fireworksEmitter, !hidden);
        }

        private static void SetEmitterRendererEnabled(ParticleSystem ps, bool enabled)
        {
            if (ps == null) return;
            var psr = ps.GetComponent<ParticleSystemRenderer>();
            if (psr != null) psr.enabled = enabled;
        }

        public MiyukiAvatarContext AvatarContext => _context;

        public void BindContext(MiyukiAvatarContext context)
        {
            _context = context;
            if (context == null) return;
            if (context.BackdropController != null) backdropController = context.BackdropController;
            if (context.UrpSetup != null) urpSetup = context.UrpSetup as MonoBehaviour;
            if (context.AvatarRoot != null) avatarRoot = context.AvatarRoot;
            if (context.IblProbeController != null) _iblProbeController = context.IblProbeController;
            ResolveReferences();
        }

        public event Action<WorkPeriod> OnWorkPeriodChanged;
        public event Action<WeatherPreset> OnWeatherPresetChanged;
        public event Action<WorkPeriod> OnLookStateApplied;

        public WorkPeriod CurrentWorkPeriod => workPeriod;
        public WeatherPreset CurrentWeatherPreset => weatherPreset;
        public string CurrentWorkPeriodName => ToWorkPeriodName(workPeriod);
        public string CurrentWeatherPresetName => ToWeatherPresetName(weatherPreset);
        public WorkPeriod ResolvedWorkPeriod => workPeriod == WorkPeriod.Auto
            ? ResolveWorkPeriodForHour(GetCurrentLocalHour())
            : workPeriod;
        public EnvironmentLookState CurrentEvaluatedState => _currentState;
        public EnvironmentLookState LastAppliedLookState => _lastAppliedLookState;
        public StageDirectionalBounceSh LastAppliedStageBounceSh => _lastAppliedStageBounceSh;
        public StudioBackdropPreset LastAppliedBounceStage => _lastAppliedBounceStage;
        public float CurrentRainGlassIntensity => _rainGlassWeight;
        public float CrossFadeSeconds => crossFadeSeconds;
        public bool ExternalLightingOverrideActive { get; set; }
        public bool IsStudioBaselineLockedPublic => IsStudioBaselineLocked();

        public bool QuietLateNightWarmthEnabled
        {
            get => quietLateNightWarmthEnabled;
            set
            {
                if (quietLateNightWarmthEnabled == value) return;
                quietLateNightWarmthEnabled = value;
                if (_hasInitializedState)
                {
                    ApplyLookState(_currentState);
                }
            }
        }

        private void OnEnable()
        {
            ResolveReferences();
            SyncBackdropEventSubscription();
            EnsureWeatherEmittersExist();
            ApplyImmediate();
        }

        private void OnDisable()
        {
            UnsubscribeBackdropEvents();
        }

        private void OnDestroy()
        {
            UnsubscribeBackdropEvents();
            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Shader.SetGlobalFloat("_MiyukiFogDensity", 0f);
                Shader.SetGlobalFloat("_MiyukiRainGlassIntensity", 0f);
                Shader.SetGlobalColor("_MiyukiStageBounceSky", Color.black);
                Shader.SetGlobalColor("_MiyukiStageBounceHorizon", Color.black);
                Shader.SetGlobalColor("_MiyukiStageBounceGround", Color.black);
                if (_panoramicSkyboxMat != null && RenderSettings.skybox == _panoramicSkyboxMat)
                {
                    RenderSettings.skybox = null;
                }
            }
            _baseMToonRimColors.Clear();
            _hasAppliedRimTint = false;
            _lastRimTintAvatarRoot = null;
            if (_runtimeParticleMat != null)
            {
                if (Application.isPlaying) Destroy(_runtimeParticleMat);
                else DestroyImmediate(_runtimeParticleMat);
                _runtimeParticleMat = null;
            }
            if (_runtimeAlphaParticleMat != null)
            {
                if (Application.isPlaying) Destroy(_runtimeAlphaParticleMat);
                else DestroyImmediate(_runtimeAlphaParticleMat);
                _runtimeAlphaParticleMat = null;
            }
            if (_runtimeParticleTex != null)
            {
                if (Application.isPlaying) Destroy(_runtimeParticleTex);
                else DestroyImmediate(_runtimeParticleTex);
                _runtimeParticleTex = null;
            }
            if (_deskLampSpotCookie != null)
            {
                if (Application.isPlaying) Destroy(_deskLampSpotCookie);
                else DestroyImmediate(_deskLampSpotCookie);
                _deskLampSpotCookie = null;
            }
            if (_panoramicSkyboxMat != null)
            {
                if (Application.isPlaying) Destroy(_panoramicSkyboxMat);
                else DestroyImmediate(_panoramicSkyboxMat);
                _panoramicSkyboxMat = null;
                _skyboxAppliedByDirector = false;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            StepTransition(Time.deltaTime);
        }

        public void SetClock(IMiyukiClock clock)
        {
            _clock = clock;
            if (workPeriod == WorkPeriod.Auto)
            {
                RefreshTargetState(immediate: false);
            }
        }

        public void ConfigureIblProbeController(MiyukiIblProbeController probeController)
        {
            _iblProbeController = probeController;
            if (_hasInitializedState && _iblProbeController != null)
            {
                _iblProbeController.EnsureForWorkPeriod(ResolvedWorkPeriod);
            }
        }

        public void SetClockOverrideForTests(Func<DateTime> localTimeProvider)
        {
            _localTimeOverride = localTimeProvider;
            if (workPeriod == WorkPeriod.Auto)
            {
                RefreshTargetState(immediate: true);
            }
        }

        public void ConfigureReferences(
            MonoBehaviour urp,
            MiyukiBackdropController backdrop,
            Light key,
            Light fill,
            Light rim,
            Light lamp,
            Material skylineMat,
            Material glassMat,
            GameObject characterRoot)
        {
            urpSetup = urp;
            backdropController = backdrop;
            keyLight = key;
            fillLight = fill;
            rimLight = rim;
            if (lamp != null) deskLampLight = lamp;
            if (skylineMat != null) windowSkylineMaterial = skylineMat;
            if (glassMat != null) windowGlassMaterial = glassMat;
            if (characterRoot != null) avatarRoot = characterRoot;
            SyncBackdropEventSubscription();
            CacheBaseMToonRims();
            ApplyImmediate();
        }

        private void SyncBackdropEventSubscription()
        {
            if (_subscribedBackdrop == backdropController) return;
            UnsubscribeBackdropEvents();
            _subscribedBackdrop = backdropController;
            if (_subscribedBackdrop != null)
            {
                _subscribedBackdrop.OnPresetChanged += HandleBackdropStageChanged;
                _subscribedBackdrop.OnDanceStageChanged += HandleDanceStageChanged;
            }
        }

        private void UnsubscribeBackdropEvents()
        {
            if (_subscribedBackdrop != null)
            {
                _subscribedBackdrop.OnPresetChanged -= HandleBackdropStageChanged;
                _subscribedBackdrop.OnDanceStageChanged -= HandleDanceStageChanged;
                _subscribedBackdrop = null;
            }
        }

        private void HandleBackdropStageChanged(StudioBackdropPreset _)
        {
            if (_hasInitializedState && !_isApplyingLookState)
            {
                ApplyLookState(_currentState);
            }
            else
            {
                _lookStateDirty = true;
            }
        }

        private void HandleDanceStageChanged(DanceStageMode _)
        {
            if (_hasInitializedState && !_isApplyingLookState)
            {
                ApplyLookState(_currentState);
            }
            else
            {
                _lookStateDirty = true;
            }
        }

        public void ConfigureWeatherEmitters(
            GameObject vfxRoot,
            ParticleSystem rain,
            ParticleSystem snow,
            ParticleSystem sakura,
            ParticleSystem stars,
            ParticleSystem fireworks)
        {
            weatherVfxRoot = vfxRoot;
            lightRainEmitter = rain;
            snowflakesEmitter = snow;
            cherryBlossomsEmitter = sakura;
            shootingStarsEmitter = stars;
            fireworksEmitter = fireworks;
            ApplyWeatherVisibilityImmediate();
        }

        public void SetWorkPeriod(string periodName, bool immediate = false)
        {
            SetWorkPeriod(ParseWorkPeriod(periodName), immediate);
        }

        public void SetWorkPeriod(WorkPeriod period, bool immediate = false)
        {
            bool changed = workPeriod != period;
            WorkPeriod previousWorkPeriod = workPeriod;
            workPeriod = period;
            RefreshTargetState(immediate || !Application.isPlaying, previousWorkPeriod);
            if (changed)
            {
                OnWorkPeriodChanged?.Invoke(workPeriod);
            }
        }

        public void SetWeatherPreset(string presetName, bool immediate = false)
        {
            SetWeatherPreset(ParseWeatherPreset(presetName), immediate);
        }

        public void SetWeatherPreset(WeatherPreset preset, bool immediate = false)
        {
            bool changed = weatherPreset != preset;
            weatherPreset = preset;
            EnsureWeatherEmittersExist();
            ApplyWeatherVisibilityImmediate();
            if (immediate || !Application.isPlaying)
            {
                ApplyWeatherShaderEffects(0f);
            }
            if (changed)
            {
                OnWeatherPresetChanged?.Invoke(weatherPreset);
            }
        }

        public void CycleWorkPeriod()
        {
            WorkPeriod next = workPeriod switch
            {
                WorkPeriod.Morning => WorkPeriod.Noon,
                WorkPeriod.Noon => WorkPeriod.Sunset,
                WorkPeriod.Sunset => WorkPeriod.Night,
                WorkPeriod.Night => WorkPeriod.Auto,
                _ => WorkPeriod.Morning
            };
            SetWorkPeriod(next);
        }

        public void CycleWeatherPreset()
        {
            WeatherPreset next = (WeatherPreset)(((int)weatherPreset + 1) % 6);
            SetWeatherPreset(next);
        }

        public void ApplyImmediate()
        {
            ResolveReferences();
            EnsureWeatherEmittersExist();
            RefreshTargetState(immediate: true);
            ApplyWeatherVisibilityImmediate();
            ApplyWeatherShaderEffects(0f);
        }

        public void StepTransition(float dt)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.15f);
            _weatherTime += safeDt;

            bool needsLookApply = _lookStateDirty || !_hasInitializedState;

            if (workPeriod == WorkPeriod.Auto)
            {
                float currentHour = GetCurrentLocalHour();
                WorkPeriod autoResolved = ResolveWorkPeriodForHour(currentHour);
                if (autoResolved != _lastAutoPeriod)
                {
                    _lastAutoPeriod = autoResolved;
                    RefreshTargetState(immediate: false);
                    _lastAutoEvaluatedHour = currentHour;
                    needsLookApply = true;
                }
                else if (Mathf.Abs(currentHour - _lastAutoEvaluatedHour) > 0.002f)
                {
                    _targetState = EvaluateLookForHour(currentHour);
                    _lastAutoEvaluatedHour = currentHour;
                    needsLookApply = true;
                }
            }

            if (_isBlending)
            {
                float dur = Mathf.Max(0.05f, crossFadeSeconds);
                _blendElapsed += safeDt;
                float rawT = Mathf.Clamp01(_blendElapsed / dur);
                float smoothT = rawT * rawT * (3f - 2f * rawT);
                _currentState = EnvironmentLookState.Lerp(_blendFromState, _targetState, smoothT);
                _vistaBlendFactor = smoothT;
                _currentBlendSmoothT = smoothT;
                if (rawT >= 1f)
                {
                    _currentState = _targetState;
                    _vistaFromTex = _vistaToTex;
                    _vistaBlendFactor = 0f;
                    _currentBlendSmoothT = 1f;
                    _isBlending = false;
                    _hasBlendFromBounceSnapshot = false;
                    _lastSettledWorkPeriod = workPeriod;
                }
                needsLookApply = true;
            }
            else if (workPeriod == WorkPeriod.Auto && needsLookApply)
            {
                _currentState = _targetState;
                EvaluateAutoVistaPair(GetCurrentLocalHour());
            }

            if (!needsLookApply && HasBackdropOrContextStateChanged())
            {
                needsLookApply = true;
            }

            float targetRain = weatherPreset == WeatherPreset.LightRain ? 1f : 0f;
            float rainAlpha = 1f - Mathf.Exp(-safeDt / 0.35f);
            float prevRain = _rainGlassWeight;
            _rainGlassWeight = Mathf.Lerp(_rainGlassWeight, targetRain, rainAlpha);
            if (Mathf.Abs(_rainGlassWeight - targetRain) < 0.0005f)
            {
                _rainGlassWeight = targetRain;
            }

            if (needsLookApply)
            {
                _lookStateDirty = false;
                ApplyLookState(_currentState);
            }
            if (needsLookApply || _rainGlassWeight > 0.001f || prevRain > 0.001f || weatherPreset != WeatherPreset.Clear)
            {
                ApplyWeatherShaderEffects(safeDt);
            }
            _gpuWeather?.Step(safeDt);
        }

        private bool HasBackdropOrContextStateChanged()
        {
            StudioBackdropPreset preset = backdropController != null ? backdropController.ActivePreset : StudioBackdropPreset.CozyStudyDesk;
            DanceStageMode danceStage = backdropController != null ? backdropController.ActiveDanceStageMode : DanceStageMode.CozyRoomOpenFloor;
            bool isDance = backdropController != null && backdropController.IsDanceMode;
            bool isArHidden = backdropController != null && backdropController.IsArHidden;
            bool isActive = backdropController != null && backdropController.gameObject.activeInHierarchy;
            string mood = backdropController != null ? backdropController.CurrentMoodPreset : string.Empty;
            GaussianSplatAsset splatAsset = backdropController != null ? backdropController.ActiveGaussianSplatAsset : null;
            Camera mainCam = _context != null && _context.MainCamera != null ? _context.MainCamera : Camera.main;
            bool isTransparent = mainCam != null && mainCam.backgroundColor.a < 0.99f;

            return !_hasLastBackdropKey
                || _lastBackdropPreset != preset
                || _lastDanceStageMode != danceStage
                || _lastIsDanceMode != isDance
                || _lastIsArHidden != isArHidden
                || _lastBackdropActive != isActive
                || !string.Equals(_lastBackdropMood, mood, StringComparison.Ordinal)
                || _lastSplatAsset != splatAsset
                || _lastExternalLightingOverride != ExternalLightingOverrideActive
                || _lastTransparentOverlay != isTransparent;
        }

        private void RecordAppliedBackdropKey()
        {
            _hasLastBackdropKey = true;
            _lastBackdropPreset = backdropController != null ? backdropController.ActivePreset : StudioBackdropPreset.CozyStudyDesk;
            _lastDanceStageMode = backdropController != null ? backdropController.ActiveDanceStageMode : DanceStageMode.CozyRoomOpenFloor;
            _lastIsDanceMode = backdropController != null && backdropController.IsDanceMode;
            _lastIsArHidden = backdropController != null && backdropController.IsArHidden;
            _lastBackdropActive = backdropController != null && backdropController.gameObject.activeInHierarchy;
            _lastBackdropMood = backdropController != null ? backdropController.CurrentMoodPreset : string.Empty;
            _lastSplatAsset = backdropController != null ? backdropController.ActiveGaussianSplatAsset : null;
            _lastExternalLightingOverride = ExternalLightingOverrideActive;
            Camera mainCam = _context != null && _context.MainCamera != null ? _context.MainCamera : Camera.main;
            _lastTransparentOverlay = mainCam != null && mainCam.backgroundColor.a < 0.99f;
        }

        public void SimulateWeatherForPreview(float seconds = 1.6f)
        {
            EnsureWeatherEmittersExist();
            ApplyWeatherVisibilityImmediate();
            _rainGlassWeight = weatherPreset == WeatherPreset.LightRain ? 1f : 0f;
            _weatherTime = Mathf.Max(0.45f, seconds);
            if (IsGpuWeatherActive)
            {
                _gpuWeather.SimulateToTime(Mathf.Max(0.25f, seconds));
            }
            else
            {
                ParticleSystem active = GetEmitter(weatherPreset);
                if (active != null && active.gameObject.activeInHierarchy)
                {
                    active.Clear(true);
                    active.Simulate(Mathf.Max(0.25f, seconds), true, true);
                    active.Pause(true);
                }
            }
            ApplyWeatherShaderEffects(0f);
        }

        public ParticleSystem GetEmitter(WeatherPreset preset)
        {
            return preset switch
            {
                WeatherPreset.LightRain => lightRainEmitter,
                WeatherPreset.Snowflakes => snowflakesEmitter,
                WeatherPreset.CherryBlossoms => cherryBlossomsEmitter,
                WeatherPreset.ShootingStars => shootingStarsEmitter,
                WeatherPreset.Fireworks => fireworksEmitter,
                _ => null
            };
        }

        public static WorkPeriod ParseWorkPeriod(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return WorkPeriod.Auto;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            return n switch
            {
                "morning" => WorkPeriod.Morning,
                "noon" or "day" or "daylight" => WorkPeriod.Noon,
                "sunset" or "evening" or "dusk" => WorkPeriod.Sunset,
                "night" or "midnight" => WorkPeriod.Night,
                _ => WorkPeriod.Auto
            };
        }

        public static string ToWorkPeriodName(WorkPeriod p) => p switch
        {
            WorkPeriod.Morning => "Morning",
            WorkPeriod.Noon => "Noon",
            WorkPeriod.Sunset => "Sunset",
            WorkPeriod.Night => "Night",
            _ => "Auto"
        };

        public static WeatherPreset ParseWeatherPreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return WeatherPreset.Clear;
            string n = raw.Trim().ToLowerInvariant().Replace("_", " ").Replace("-", " ");
            if (n.Contains("rain")) return WeatherPreset.LightRain;
            if (n.Contains("snow")) return WeatherPreset.Snowflakes;
            if (n.Contains("cherry") || n.Contains("sakura") || n.Contains("blossom")) return WeatherPreset.CherryBlossoms;
            if (n.Contains("star") || n.Contains("meteor")) return WeatherPreset.ShootingStars;
            if (n.Contains("firework")) return WeatherPreset.Fireworks;
            return WeatherPreset.Clear;
        }

        public static string ToWeatherPresetName(WeatherPreset w) => w switch
        {
            WeatherPreset.LightRain => "Light Rain",
            WeatherPreset.Snowflakes => "Snowflakes",
            WeatherPreset.CherryBlossoms => "Cherry Blossoms",
            WeatherPreset.ShootingStars => "Shooting Stars",
            WeatherPreset.Fireworks => "Fireworks",
            _ => "Clear"
        };

        public static WorkPeriod ResolveWorkPeriodForHour(float hour24)
        {
            float h = ((hour24 % 24f) + 24f) % 24f;
            if (h >= 5f && h < 11f) return WorkPeriod.Morning;
            if (h >= 11f && h < 17f) return WorkPeriod.Noon;
            if (h >= 17f && h < 20f) return WorkPeriod.Sunset;
            return WorkPeriod.Night;
        }

        public static EnvironmentLookState GetPaletteForPeriod(WorkPeriod period)
        {
            return period switch
            {
                WorkPeriod.Morning => new EnvironmentLookState
                {
                    skyTopColor = new Color(0.32f, 0.66f, 0.98f, 1f),
                    skyHorizonColor = new Color(1.00f, 0.89f, 0.74f, 1f),
                    skySunMoonColor = new Color(1.00f, 0.95f, 0.78f, 1f),
                    skyBuildingTint = new Color(0.24f, 0.30f, 0.42f, 1f),
                    skyStarIntensity = 0.0f,
                    skyWindowLightScale = 0.04f,
                    keyColor = new Color(1.00f, 0.94f, 0.86f, 1f),
                    keyIntensity = 1.24f,
                    keyPosition = new Vector3(-1.05f, 2.25f, -2.15f),
                    fillColor = new Color(0.84f, 0.92f, 1.00f, 1f),
                    fillIntensity = 0.16f,
                    fillPosition = new Vector3(-1.6f, 1.5f, 2.0f),
                    rimColor = new Color(0.98f, 0.86f, 0.62f, 1f),
                    rimIntensity = 0.68f,
                    rimPosition = new Vector3(0f, 2.2f, -2.4f),
                    ambientSky = new Color(0.98f, 0.95f, 0.90f) * 0.20f,
                    ambientEquator = new Color(0.76f, 0.78f, 0.86f) * 0.18f,
                    ambientGround = new Color(0.32f, 0.34f, 0.40f) * 0.12f,
                    deskLampColor = new Color(1.00f, 0.84f, 0.58f, 1f),
                    deskLampIntensity = 0.08f,
                    mtoonGlobalRimTint = new Color(0.42f, 0.58f, 0.68f, 1f),
                    backdropRoomTint = new Color(1.04f, 0.98f, 0.92f, 1f),
                    backdropRoomExposure = 0.94f,
                    giWeights = new Vector3(1f, 0f, 0f),
                    splitToningShadows = new Color(0.45f, 0.49f, 0.56f, 1f),
                    splitToningHighlights = new Color(0.55f, 0.52f, 0.46f, 1f),
                    splitToningBalance = 6f
                },
                WorkPeriod.Noon => new EnvironmentLookState
                {
                    skyTopColor = new Color(0.18f, 0.52f, 0.92f, 1f),
                    skyHorizonColor = new Color(0.76f, 0.91f, 1.00f, 1f),
                    skySunMoonColor = new Color(1.00f, 0.98f, 0.90f, 1f),
                    skyBuildingTint = new Color(0.24f, 0.31f, 0.44f, 1f),
                    skyStarIntensity = 0.0f,
                    skyWindowLightScale = 0.05f,
                    keyColor = new Color(1.00f, 0.985f, 0.945f, 1f),
                    keyIntensity = 0.90f,
                    keyPosition = new Vector3(-0.55f, 2.75f, -1.90f),
                    fillColor = new Color(0.86f, 0.94f, 1.00f, 1f),
                    fillIntensity = 0.32f,
                    fillPosition = new Vector3(-1.5f, 1.4f, 1.9f),
                    rimColor = new Color(0.58f, 0.90f, 0.98f, 1f),
                    rimIntensity = 0.62f,
                    rimPosition = new Vector3(0f, 2.2f, -2.4f),
                    ambientSky = Color.white * 0.38f,
                    ambientEquator = new Color(0.76f, 0.84f, 0.94f) * 0.34f,
                    ambientGround = new Color(0.34f, 0.38f, 0.46f) * 0.28f,
                    deskLampColor = new Color(1.00f, 0.90f, 0.72f, 1f),
                    deskLampIntensity = 0.04f,
                    mtoonGlobalRimTint = new Color(0.30f, 0.58f, 0.74f, 1f),
                    backdropRoomTint = new Color(1.05f, 1.02f, 0.98f, 1f),
                    backdropRoomExposure = 1.06f,
                    giWeights = new Vector3(1f, 0f, 0f),
                    splitToningShadows = new Color(0.47f, 0.50f, 0.54f, 1f),
                    splitToningHighlights = new Color(0.52f, 0.51f, 0.49f, 1f),
                    splitToningBalance = 0f
                },
                WorkPeriod.Sunset => new EnvironmentLookState
                {
                    skyTopColor = new Color(0.22f, 0.16f, 0.44f, 1f),
                    skyHorizonColor = new Color(0.99f, 0.54f, 0.34f, 1f),
                    skySunMoonColor = new Color(1.00f, 0.76f, 0.42f, 1f),
                    skyBuildingTint = new Color(0.14f, 0.12f, 0.24f, 1f),
                    skyStarIntensity = 0.34f,
                    skyWindowLightScale = 0.72f,
                    keyColor = new Color(1.00f, 0.76f, 0.50f, 1f),
                    keyIntensity = 0.76f,
                    keyPosition = new Vector3(-1.25f, 1.55f, -2.15f),
                    fillColor = new Color(0.92f, 0.76f, 0.92f, 1f),
                    fillIntensity = 0.36f,
                    fillPosition = new Vector3(-1.6f, 1.4f, 1.9f),
                    rimColor = new Color(1.00f, 0.72f, 0.34f, 1f),
                    rimIntensity = 0.84f,
                    rimPosition = new Vector3(0f, 2.0f, -2.4f),
                    ambientSky = new Color(0.98f, 0.78f, 0.66f) * 0.42f,
                    ambientEquator = new Color(0.72f, 0.58f, 0.74f) * 0.38f,
                    ambientGround = new Color(0.28f, 0.26f, 0.36f) * 0.34f,
                    deskLampColor = new Color(1.00f, 0.76f, 0.42f, 1f),
                    deskLampIntensity = 0.36f,
                    mtoonGlobalRimTint = new Color(0.68f, 0.42f, 0.32f, 1f),
                    backdropRoomTint = new Color(1.06f, 0.88f, 0.76f, 1f),
                    backdropRoomExposure = 0.96f,
                    giWeights = new Vector3(0f, 1f, 0f),
                    splitToningShadows = new Color(0.48f, 0.45f, 0.56f, 1f),
                    splitToningHighlights = new Color(0.58f, 0.50f, 0.43f, 1f),
                    splitToningBalance = 12f
                },
                _ => new EnvironmentLookState
                {
                    skyTopColor = new Color(0.06f, 0.09f, 0.20f, 1f),
                    skyHorizonColor = new Color(0.24f, 0.30f, 0.56f, 1f),
                    skySunMoonColor = new Color(0.98f, 0.96f, 0.86f, 1f),
                    skyBuildingTint = new Color(0.08f, 0.11f, 0.20f, 1f),
                    skyStarIntensity = 1.15f,
                    skyWindowLightScale = 1.0f,
                    keyColor = new Color(0.56f, 0.74f, 1.00f, 1f),
                    keyIntensity = 0.38f,
                    keyPosition = new Vector3(-0.95f, 2.20f, -2.25f),
                    fillColor = new Color(0.76f, 0.84f, 1.00f, 1f),
                    fillIntensity = 0.34f,
                    fillPosition = new Vector3(-1.6f, 1.5f, 2.0f),
                    rimColor = new Color(0.50f, 0.88f, 1.00f, 1f),
                    rimIntensity = 1.48f,
                    rimPosition = new Vector3(0f, 2.2f, -2.4f),
                    ambientSky = new Color(0.84f, 0.88f, 1.00f) * 0.38f,
                    ambientEquator = new Color(0.52f, 0.58f, 0.76f) * 0.34f,
                    ambientGround = new Color(0.22f, 0.26f, 0.34f) * 0.30f,
                    deskLampColor = new Color(1.00f, 0.78f, 0.44f, 1f),
                    deskLampIntensity = 0.52f,
                    mtoonGlobalRimTint = new Color(0.36f, 0.68f, 0.96f, 1f),
                    backdropRoomTint = new Color(0.92f, 0.95f, 1.02f, 1f),
                    backdropRoomExposure = 0.92f,
                    giWeights = new Vector3(0f, 0f, 1f),
                    splitToningShadows = new Color(0.43f, 0.47f, 0.57f, 1f),
                    splitToningHighlights = new Color(0.55f, 0.51f, 0.45f, 1f),
                    splitToningBalance = -10f
                }
            };
        }

        public static EnvironmentLookState EvaluateLookForHour(float hour24)
        {
            float h = ((hour24 % 24f) + 24f) % 24f;
            var morning = GetPaletteForPeriod(WorkPeriod.Morning);
            var noon = GetPaletteForPeriod(WorkPeriod.Noon);
            var sunset = GetPaletteForPeriod(WorkPeriod.Sunset);
            var night = GetPaletteForPeriod(WorkPeriod.Night);

            if (h >= 5.0f && h < 6.5f) return EnvironmentLookState.Lerp(night, morning, (h - 5.0f) / 1.5f);
            if (h >= 6.5f && h < 10.0f) return morning;
            if (h >= 10.0f && h < 11.5f) return EnvironmentLookState.Lerp(morning, noon, (h - 10.0f) / 1.5f);
            if (h >= 11.5f && h < 16.0f) return noon;
            if (h >= 16.0f && h < 17.5f) return EnvironmentLookState.Lerp(noon, sunset, (h - 16.0f) / 1.5f);
            if (h >= 17.5f && h < 19.0f) return sunset;
            if (h >= 19.0f && h < 20.5f) return EnvironmentLookState.Lerp(sunset, night, (h - 19.0f) / 1.5f);
            return night;
        }

        private float GetCurrentLocalHour()
        {
            DateTime now = _localTimeOverride != null
                ? _localTimeOverride()
                : (_clock != null ? _clock.LocalNow : DateTime.Now);
            return now.Hour + now.Minute / 60f + now.Second / 3600f;
        }

        public void SetVistaTextures(Texture2D morning, Texture2D noon, Texture2D sunset, Texture2D night)
        {
            morningVistaTex = morning;
            noonVistaTex = noon;
            sunsetVistaTex = sunset;
            nightVistaTex = night;
            RefreshTargetState(immediate: true);
        }

        private Texture2D GetVistaTextureForPeriod(WorkPeriod p) => p switch
        {
            WorkPeriod.Morning => morningVistaTex,
            WorkPeriod.Noon => noonVistaTex,
            WorkPeriod.Sunset => sunsetVistaTex,
            WorkPeriod.Night => nightVistaTex,
            _ => nightVistaTex
        };

        private void EvaluateAutoVistaPair(float hour24)
        {
            float h = ((hour24 % 24f) + 24f) % 24f;
            if (h >= 5.0f && h < 6.5f) { _vistaFromTex = nightVistaTex; _vistaToTex = morningVistaTex; _vistaBlendFactor = (h - 5.0f) / 1.5f; }
            else if (h >= 6.5f && h < 10.0f) { _vistaFromTex = morningVistaTex; _vistaToTex = morningVistaTex; _vistaBlendFactor = 0f; }
            else if (h >= 10.0f && h < 11.5f) { _vistaFromTex = morningVistaTex; _vistaToTex = noonVistaTex; _vistaBlendFactor = (h - 10.0f) / 1.5f; }
            else if (h >= 11.5f && h < 16.0f) { _vistaFromTex = noonVistaTex; _vistaToTex = noonVistaTex; _vistaBlendFactor = 0f; }
            else if (h >= 16.0f && h < 17.5f) { _vistaFromTex = noonVistaTex; _vistaToTex = sunsetVistaTex; _vistaBlendFactor = (h - 16.0f) / 1.5f; }
            else if (h >= 17.5f && h < 19.0f) { _vistaFromTex = sunsetVistaTex; _vistaToTex = sunsetVistaTex; _vistaBlendFactor = 0f; }
            else if (h >= 19.0f && h < 20.5f) { _vistaFromTex = sunsetVistaTex; _vistaToTex = nightVistaTex; _vistaBlendFactor = (h - 19.0f) / 1.5f; }
            else { _vistaFromTex = nightVistaTex; _vistaToTex = nightVistaTex; _vistaBlendFactor = 0f; }
        }

        private void RefreshTargetState(bool immediate)
        {
            RefreshTargetState(immediate, _lastSettledWorkPeriod);
        }

        private void RefreshTargetState(bool immediate, WorkPeriod previousWorkPeriod)
        {
            Texture2D nextVista;
            float currentHour = GetCurrentLocalHour();
            if (workPeriod == WorkPeriod.Auto)
            {
                _lastAutoPeriod = ResolveWorkPeriodForHour(currentHour);
                _targetState = EvaluateLookForHour(currentHour);
                EvaluateAutoVistaPair(currentHour);
                nextVista = _vistaToTex;
            }
            else
            {
                _targetState = GetPaletteForPeriod(workPeriod);
                nextVista = GetVistaTextureForPeriod(workPeriod);
            }

            if (immediate || !_hasInitializedState)
            {
                _hasInitializedState = true;
                _isBlending = false;
                _blendElapsed = 0f;
                _currentBlendSmoothT = 1f;
                _hasBlendFromBounceSnapshot = false;
                _lastSettledWorkPeriod = workPeriod;
                _blendFromWasAuto = workPeriod == WorkPeriod.Auto;
                _blendFromAutoHour = currentHour;
                _blendFromPeriod = ResolvedWorkPeriod;
                _currentState = _targetState;
                if (workPeriod != WorkPeriod.Auto)
                {
                    _vistaFromTex = nextVista;
                    _vistaToTex = nextVista;
                    _vistaBlendFactor = 0f;
                }
                ApplyLookState(_currentState);
            }
            else
            {
                _blendFromState = _currentState;
                _blendFromStageBounceSh = _lastAppliedStageBounceSh;
                _blendFromBounceStage = _lastAppliedBounceStage;
                _hasBlendFromBounceSnapshot = true;
                _blendFromWasAuto = previousWorkPeriod == WorkPeriod.Auto;
                _blendFromAutoHour = currentHour;
                _blendFromPeriod = previousWorkPeriod == WorkPeriod.Auto
                    ? ResolveWorkPeriodForHour(currentHour)
                    : previousWorkPeriod;
                _vistaFromTex = _vistaFromTex ?? _vistaToTex ?? nextVista;
                _vistaToTex = nextVista;
                _vistaBlendFactor = 0f;
                _currentBlendSmoothT = 0f;
                _blendElapsed = 0f;
                _isBlending = true;
            }
        }

        public StudioBackdropPreset ResolveEffectiveBounceStage()
        {
            if (backdropController == null) return StudioBackdropPreset.CozyStudyDesk;
            if (backdropController.IsDanceMode)
            {
                return backdropController.ActiveDanceStageMode switch
                {
                    DanceStageMode.NightBalcony => StudioBackdropPreset.NightBalcony,
                    DanceStageMode.GaussianSplatRoom => StudioBackdropPreset.GaussianSplatRoom,
                    _ => StudioBackdropPreset.CozyStudyDesk
                };
            }
            return backdropController.ActivePreset;
        }

        /// <summary>
        /// Evaluates calibrated per-stage x per-WorkPeriod tri-band directional SH bounce
        /// (sky top, window horizon, warm floor bounce, harmonized character rim, and dominant bounce direction).
        /// Replaces overlapping-stage APV with zero-leak, zero-bloat stage transitions across Desktop, Studio, Overlay, and Mobile.
        /// </summary>
        public static StageDirectionalBounceSh EvaluateStageDirectionalBounceSh(
            StudioBackdropPreset stage,
            WorkPeriod period,
            in EnvironmentLookState baseState)
        {
            WorkPeriod concrete = period == WorkPeriod.Auto ? WorkPeriod.Night : period;
            Vector3 defaultDir = Vector3.Slerp(
                new Vector3(-0.46f, 0.44f, 0.77f).normalized,
                new Vector3(0.58f, 0.42f, 0.69f).normalized,
                Mathf.Clamp01(baseState.giWeights.z));

            Color sky = baseState.ambientSky;
            Color eq = baseState.ambientEquator;
            Color grd = baseState.ambientGround;
            Color rim = baseState.mtoonGlobalRimTint;
            Vector3 dir = defaultDir;

            switch (stage)
            {
                case StudioBackdropPreset.ModernLoft:
                    // Herringbone oak parquet + terracotta brick left wall + Venetian cream plaster + tall industrial window
                    switch (concrete)
                    {
                        case WorkPeriod.Morning:
                            sky = new Color(0.28f, 0.34f, 0.42f, 1f);
                            eq = new Color(0.27f, 0.25f, 0.24f, 1f);
                            grd = new Color(0.22f, 0.16f, 0.12f, 1f);
                            rim = new Color(0.56f, 0.66f, 0.74f, 1f);
                            dir = new Vector3(-0.52f, 0.48f, 0.71f).normalized;
                            break;
                        case WorkPeriod.Noon:
                            sky = new Color(0.42f, 0.46f, 0.52f, 1f);
                            eq = new Color(0.36f, 0.35f, 0.34f, 1f);
                            grd = new Color(0.28f, 0.22f, 0.17f, 1f);
                            rim = new Color(0.52f, 0.72f, 0.82f, 1f);
                            dir = new Vector3(-0.34f, 0.62f, 0.71f).normalized;
                            break;
                        case WorkPeriod.Sunset:
                            sky = new Color(0.44f, 0.30f, 0.34f, 1f);
                            eq = new Color(0.42f, 0.26f, 0.22f, 1f);
                            grd = new Color(0.30f, 0.17f, 0.13f, 1f);
                            rim = new Color(0.84f, 0.52f, 0.34f, 1f);
                            dir = new Vector3(-0.56f, 0.36f, 0.74f).normalized;
                            break;
                        default:
                            sky = new Color(0.24f, 0.28f, 0.40f, 1f);
                            eq = new Color(0.26f, 0.23f, 0.25f, 1f);
                            grd = new Color(0.22f, 0.16f, 0.13f, 1f);
                            rim = new Color(0.48f, 0.60f, 0.86f, 1f);
                            dir = new Vector3(0.48f, 0.46f, 0.75f).normalized;
                            break;
                    }
                    break;

                case StudioBackdropPreset.CafeWindow:
                    // Warm walnut floor + espresso wainscot + cream stucco + amber pendant lamps + European/Tokyo street window
                    switch (concrete)
                    {
                        case WorkPeriod.Morning:
                            sky = new Color(0.32f, 0.30f, 0.27f, 1f);
                            eq = new Color(0.30f, 0.27f, 0.22f, 1f);
                            grd = new Color(0.21f, 0.15f, 0.10f, 1f);
                            rim = new Color(0.76f, 0.68f, 0.48f, 1f);
                            dir = new Vector3(-0.42f, 0.42f, 0.80f).normalized;
                            break;
                        case WorkPeriod.Noon:
                            sky = new Color(0.44f, 0.42f, 0.38f, 1f);
                            eq = new Color(0.38f, 0.36f, 0.32f, 1f);
                            grd = new Color(0.26f, 0.20f, 0.14f, 1f);
                            rim = new Color(0.68f, 0.76f, 0.66f, 1f);
                            dir = new Vector3(-0.28f, 0.56f, 0.78f).normalized;
                            break;
                        case WorkPeriod.Sunset:
                            sky = new Color(0.48f, 0.33f, 0.26f, 1f);
                            eq = new Color(0.46f, 0.29f, 0.20f, 1f);
                            grd = new Color(0.32f, 0.19f, 0.11f, 1f);
                            rim = new Color(0.92f, 0.60f, 0.30f, 1f);
                            dir = new Vector3(-0.50f, 0.34f, 0.80f).normalized;
                            break;
                        default:
                            sky = new Color(0.28f, 0.23f, 0.24f, 1f);
                            eq = new Color(0.30f, 0.22f, 0.18f, 1f);
                            grd = new Color(0.25f, 0.16f, 0.10f, 1f);
                            rim = new Color(0.84f, 0.60f, 0.36f, 1f);
                            dir = new Vector3(0.34f, 0.48f, 0.81f).normalized;
                            break;
                    }
                    break;

                case StudioBackdropPreset.NightBalcony:
                    // Open panoramic sky + dark slate paver deck + warm cedar pergola + gold fairy lights & bay skyline
                    switch (concrete)
                    {
                        case WorkPeriod.Morning:
                            sky = new Color(0.28f, 0.38f, 0.50f, 1f);
                            eq = new Color(0.26f, 0.32f, 0.40f, 1f);
                            grd = new Color(0.14f, 0.16f, 0.21f, 1f);
                            rim = new Color(0.46f, 0.76f, 0.92f, 1f);
                            dir = new Vector3(-0.48f, 0.58f, 0.66f).normalized;
                            break;
                        case WorkPeriod.Noon:
                            sky = new Color(0.38f, 0.48f, 0.60f, 1f);
                            eq = new Color(0.34f, 0.42f, 0.50f, 1f);
                            grd = new Color(0.19f, 0.22f, 0.28f, 1f);
                            rim = new Color(0.56f, 0.84f, 0.96f, 1f);
                            dir = new Vector3(-0.30f, 0.68f, 0.67f).normalized;
                            break;
                        case WorkPeriod.Sunset:
                            sky = new Color(0.38f, 0.24f, 0.44f, 1f);
                            eq = new Color(0.44f, 0.26f, 0.34f, 1f);
                            grd = new Color(0.22f, 0.15f, 0.20f, 1f);
                            rim = new Color(0.90f, 0.54f, 0.48f, 1f);
                            dir = new Vector3(-0.54f, 0.38f, 0.75f).normalized;
                            break;
                        default:
                            sky = new Color(0.18f, 0.24f, 0.44f, 1f);
                            eq = new Color(0.20f, 0.24f, 0.40f, 1f);
                            grd = new Color(0.14f, 0.15f, 0.22f, 1f);
                            rim = new Color(0.44f, 0.74f, 1.00f, 1f);
                            dir = new Vector3(-0.36f, 0.56f, 0.75f).normalized;
                            break;
                    }
                    break;

                default:
                    // CozyStudyDesk: slate-indigo room + honey-oak desk + subtle warm practical desk-lamp bounce in Sunset/Night
                    switch (concrete)
                    {
                        case WorkPeriod.Morning:
                            sky = new Color(0.21f, 0.22f, 0.24f, 1f);
                            eq = new Color(0.16f, 0.17f, 0.20f, 1f);
                            grd = new Color(0.11f, 0.09f, 0.08f, 1f);
                            rim = new Color(0.44f, 0.60f, 0.70f, 1f);
                            dir = new Vector3(-0.44f, 0.45f, 0.78f).normalized;
                            break;
                        case WorkPeriod.Noon:
                            sky = new Color(0.37f, 0.39f, 0.42f, 1f);
                            eq = new Color(0.27f, 0.30f, 0.35f, 1f);
                            grd = new Color(0.15f, 0.14f, 0.14f, 1f);
                            rim = new Color(0.32f, 0.60f, 0.76f, 1f);
                            dir = new Vector3(-0.36f, 0.52f, 0.77f).normalized;
                            break;
                        case WorkPeriod.Sunset:
                            sky = new Color(0.40f, 0.32f, 0.30f, 1f);
                            eq = new Color(0.30f, 0.24f, 0.29f, 1f);
                            grd = new Color(0.24f, 0.17f, 0.13f, 1f);
                            rim = new Color(0.72f, 0.46f, 0.34f, 1f);
                            dir = new Vector3(0.40f, 0.40f, 0.82f).normalized;
                            break;
                        default:
                            sky = new Color(0.30f, 0.33f, 0.40f, 1f);
                            eq = new Color(0.20f, 0.22f, 0.30f, 1f);
                            grd = new Color(0.22f, 0.16f, 0.12f, 1f);
                            rim = new Color(0.40f, 0.68f, 0.94f, 1f);
                            dir = new Vector3(0.56f, 0.40f, 0.72f).normalized;
                            break;
                    }
                    break;
            }

            return new StageDirectionalBounceSh
            {
                skyTopBounce = sky,
                windowHorizonBounce = eq,
                warmFloorBounce = grd,
                characterRimTint = rim,
                dominantBounceDir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward
            };
        }

        public static StageDirectionalBounceSh EvaluateStageDirectionalBounceShForHour(
            StudioBackdropPreset stage,
            float hour24,
            in EnvironmentLookState baseState)
        {
            float h = ((hour24 % 24f) + 24f) % 24f;
            var morning = EvaluateStageDirectionalBounceSh(stage, WorkPeriod.Morning, baseState);
            var noon = EvaluateStageDirectionalBounceSh(stage, WorkPeriod.Noon, baseState);
            var sunset = EvaluateStageDirectionalBounceSh(stage, WorkPeriod.Sunset, baseState);
            var night = EvaluateStageDirectionalBounceSh(stage, WorkPeriod.Night, baseState);

            if (h >= 5.0f && h < 6.5f) return StageDirectionalBounceSh.Lerp(night, morning, (h - 5.0f) / 1.5f);
            if (h >= 6.5f && h < 10.0f) return morning;
            if (h >= 10.0f && h < 11.5f) return StageDirectionalBounceSh.Lerp(morning, noon, (h - 10.0f) / 1.5f);
            if (h >= 11.5f && h < 16.0f) return noon;
            if (h >= 16.0f && h < 17.5f) return StageDirectionalBounceSh.Lerp(noon, sunset, (h - 16.0f) / 1.5f);
            if (h >= 17.5f && h < 19.0f) return sunset;
            if (h >= 19.0f && h < 20.5f) return StageDirectionalBounceSh.Lerp(sunset, night, (h - 19.0f) / 1.5f);
            return night;
        }

        private StageDirectionalBounceSh EvaluateActiveStageBounceSh(StudioBackdropPreset stage, in EnvironmentLookState s)
        {
            StageDirectionalBounceSh targetBounce = workPeriod == WorkPeriod.Auto
                ? EvaluateStageDirectionalBounceShForHour(stage, GetCurrentLocalHour(), s)
                : EvaluateStageDirectionalBounceSh(stage, workPeriod, s);

            if (_isBlending)
            {
                StageDirectionalBounceSh fromBounce = (_hasBlendFromBounceSnapshot && _blendFromBounceStage == stage)
                    ? _blendFromStageBounceSh
                    : (_blendFromWasAuto
                        ? EvaluateStageDirectionalBounceShForHour(stage, _blendFromAutoHour, s)
                        : EvaluateStageDirectionalBounceSh(stage, _blendFromPeriod, s));
                return StageDirectionalBounceSh.Lerp(fromBounce, targetBounce, _currentBlendSmoothT);
            }

            return targetBounce;
        }

        private void ApplyLookState(in EnvironmentLookState rawState)
        {
            if (_isApplyingLookState) return;
            _isApplyingLookState = true;
            try
            {
            _lookStateDirty = false;
            RecordAppliedBackdropKey();
            EnvironmentLookState s = rawState;
            WorkPeriod resolvedPeriod = ResolvedWorkPeriod;
            StudioBackdropPreset bounceStage = ResolveEffectiveBounceStage();
            StageDirectionalBounceSh stageBounce = EvaluateActiveStageBounceSh(bounceStage, s);

            if (quietLateNightWarmthEnabled && resolvedPeriod == WorkPeriod.Night)
            {
                s.deskLampColor = Color.Lerp(s.deskLampColor, new Color(1.00f, 0.78f, 0.42f, 1f), 0.35f);
                s.deskLampIntensity *= 1.28f;
                s.keyColor = Color.Lerp(s.keyColor, new Color(0.96f, 0.78f, 0.56f, 1f), 0.25f);
                stageBounce.skyTopBounce = Color.Lerp(stageBounce.skyTopBounce, new Color(0.42f, 0.36f, 0.32f, 1f), 0.18f);
                stageBounce.windowHorizonBounce = Color.Lerp(stageBounce.windowHorizonBounce, new Color(0.32f, 0.28f, 0.28f, 1f), 0.18f);
                stageBounce.warmFloorBounce = Color.Lerp(stageBounce.warmFloorBounce, new Color(0.30f, 0.22f, 0.16f, 1f), 0.20f);
                stageBounce.characterRimTint = Color.Lerp(stageBounce.characterRimTint, new Color(0.76f, 0.64f, 0.52f, 1f), 0.22f);
                s.splitToningHighlights = Color.Lerp(s.splitToningHighlights, new Color(0.57f, 0.51f, 0.43f, 1f), 0.35f);
                s.splitToningBalance = Mathf.Lerp(s.splitToningBalance, 4f, 0.35f);
            }

            if ((_gentleWarmthActive || (_realityLockTintActive && _realityLockTintWeight > 0.001f)) &&
                !ExternalLightingOverrideActive && !IsStudioBaselineLocked())
            {
                // Compose Gentle Warmth (F4/C2/C6) + Chameleon Light (C5) and clamp ONCE strictly to [0.82, 1.18]
                Color gw = _gentleWarmthActive ? LumenMirrorLightMath.ClampExternalBounceTint(_gentleWarmthTint) : Color.white;
                Color rl = (_realityLockTintActive && _realityLockTintWeight > 0.001f)
                    ? LumenMirrorLightMath.ClampExternalBounceTint(Color.Lerp(Color.white, _realityLockTint, _realityLockTintWeight))
                    : Color.white;
                Color composedKey = LumenMirrorLightMath.ClampExternalBounceTint(new Color(gw.r * rl.r, gw.g * rl.g, gw.b * rl.b, 1f));

                s.keyColor = new Color(
                    Mathf.Clamp01(s.keyColor.r * composedKey.r),
                    Mathf.Clamp01(s.keyColor.g * composedKey.g),
                    Mathf.Clamp01(s.keyColor.b * composedKey.b),
                    s.keyColor.a);

                if (_gentleWarmthActive)
                {
                    s.deskLampColor = new Color(
                        Mathf.Clamp01(s.deskLampColor.r * gw.r),
                        Mathf.Clamp01(s.deskLampColor.g * gw.g),
                        Mathf.Clamp01(s.deskLampColor.b * gw.b),
                        s.deskLampColor.a);
                    stageBounce.warmFloorBounce = new Color(
                        Mathf.Clamp01(stageBounce.warmFloorBounce.r * gw.r),
                        Mathf.Clamp01(stageBounce.warmFloorBounce.g * gw.g),
                        Mathf.Clamp01(stageBounce.warmFloorBounce.b * gw.b),
                        1f);
                }

                if (_realityLockTintActive && _realityLockTintWeight > 0.001f)
                {
                    s.rimColor = new Color(
                        Mathf.Clamp01(s.rimColor.r * rl.r),
                        Mathf.Clamp01(s.rimColor.g * rl.g),
                        Mathf.Clamp01(s.rimColor.b * rl.b),
                        s.rimColor.a);
                    stageBounce.characterRimTint = new Color(
                        Mathf.Clamp01(stageBounce.characterRimTint.r * rl.r),
                        Mathf.Clamp01(stageBounce.characterRimTint.g * rl.g),
                        Mathf.Clamp01(stageBounce.characterRimTint.b * rl.b),
                        1f);
                    stageBounce.windowHorizonBounce = new Color(
                        Mathf.Clamp01(stageBounce.windowHorizonBounce.r * rl.r),
                        Mathf.Clamp01(stageBounce.windowHorizonBounce.g * rl.g),
                        Mathf.Clamp01(stageBounce.windowHorizonBounce.b * rl.b),
                        1f);
                }
            }

            bool isGaussianSplatStage = backdropController != null &&
                !backdropController.IsArHidden &&
                ((!backdropController.IsDanceMode && backdropController.ActivePreset == StudioBackdropPreset.GaussianSplatRoom) ||
                 (backdropController.IsDanceMode && backdropController.ActiveDanceStageMode == DanceStageMode.GaussianSplatRoom)) &&
                backdropController.gameObject.activeInHierarchy;

            if (isGaussianSplatStage && backdropController.ActiveGaussianSplatAsset != null)
            {
                GaussianSplatAsset splatAsset = backdropController.ActiveGaussianSplatAsset;
                s.keyColor = Color.Lerp(s.keyColor, splatAsset.KeyTint, 0.55f);
                s.keyIntensity = Mathf.Max(s.keyIntensity, 0.72f);
                stageBounce.skyTopBounce = Color.Lerp(stageBounce.skyTopBounce, splatAsset.AmbientTint * 0.65f, 0.60f);
                stageBounce.windowHorizonBounce = Color.Lerp(stageBounce.windowHorizonBounce, splatAsset.AmbientTint * 0.48f, 0.60f);
                stageBounce.warmFloorBounce = Color.Lerp(stageBounce.warmFloorBounce, splatAsset.AmbientTint * 0.30f, 0.60f);
                stageBounce.characterRimTint = Color.Lerp(stageBounce.characterRimTint, splatAsset.KeyTint, 0.50f);
                s.rimColor = Color.Lerp(s.rimColor, splatAsset.KeyTint, 0.50f);
            }

            s.ambientSky = stageBounce.skyTopBounce;
            s.ambientEquator = stageBounce.windowHorizonBounce;
            s.ambientGround = stageBounce.warmFloorBounce;
            s.mtoonGlobalRimTint = stageBounce.characterRimTint;
            _lastAppliedStageBounceSh = stageBounce;
            _lastAppliedBounceStage = bounceStage;
            _lastAppliedLookState = s;

            bool driveSceneLights = backdropController == null ||
                (!backdropController.IsArHidden &&
                 ((!backdropController.IsDanceMode &&
                   (backdropController.ActivePreset == StudioBackdropPreset.CozyStudyDesk ||
                    backdropController.ActivePreset == StudioBackdropPreset.ModernLoft ||
                    backdropController.ActivePreset == StudioBackdropPreset.CafeWindow ||
                    backdropController.ActivePreset == StudioBackdropPreset.NightBalcony ||
                    backdropController.ActivePreset == StudioBackdropPreset.GaussianSplatRoom)) ||
                  (backdropController.IsDanceMode &&
                   (backdropController.ActiveDanceStageMode == DanceStageMode.CozyRoomOpenFloor ||
                    backdropController.ActiveDanceStageMode == DanceStageMode.NightBalcony ||
                    backdropController.ActiveDanceStageMode == DanceStageMode.GaussianSplatRoom))) &&
                 backdropController.gameObject.activeInHierarchy);

            backdropController?.UpdateStageWorkPeriodVisuals(ResolvedWorkPeriod);

            bool currentWeatherBackdropVisible = ComputeWeatherBackdropVisible();
            if (!_lastWeatherBackdropVisible.HasValue || _lastWeatherBackdropVisible.Value != currentWeatherBackdropVisible)
            {
                ApplyWeatherVisibilityImmediate();
            }
            else
            {
                SyncGpuWeatherState(currentWeatherBackdropVisible);
            }

            if (driveSceneLights && !ExternalLightingOverrideActive)
            {
                if (keyLight != null)
                {
                    keyLight.enabled = true;
                    keyLight.type = LightType.Directional;
                    keyLight.color = s.keyColor;
                    keyLight.intensity = s.keyIntensity;
                    keyLight.transform.position = s.keyPosition;
                    keyLight.transform.LookAt(new Vector3(0f, 0.85f, 0.25f));
                }
                if (fillLight != null)
                {
                    fillLight.type = LightType.Point;
                    fillLight.intensity = 0f;
                    fillLight.enabled = false;
                }
                if (rimLight != null)
                {
                    rimLight.type = LightType.Point;
                    rimLight.intensity = 0f;
                    rimLight.enabled = false;
                }

                Color fillBounce = s.fillColor * (s.fillIntensity * 0.45f);
                float curtainAmb = Mathf.Clamp(CurtainAmbientScale, 0.45f, 1f);
                if (MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    Color shSky = (stageBounce.skyTopBounce + fillBounce * 0.30f) * curtainAmb;
                    Color shHorizon = (stageBounce.windowHorizonBounce + fillBounce * 0.45f) * curtainAmb;
                    Color shGround = (stageBounce.warmFloorBounce + fillBounce * 0.25f) * Mathf.Lerp(1f, curtainAmb, 0.55f);

                    RenderSettings.ambientMode = AmbientMode.Trilight;
                    RenderSettings.ambientSkyColor = shSky;
                    RenderSettings.ambientEquatorColor = shHorizon;
                    RenderSettings.ambientGroundColor = shGround;

                    Shader.SetGlobalColor("_MiyukiStageBounceSky", shSky);
                    Shader.SetGlobalColor("_MiyukiStageBounceHorizon", shHorizon);
                    Shader.SetGlobalColor("_MiyukiStageBounceGround", shGround);

                    Color stageRimCol = Color.Lerp(s.rimColor, stageBounce.characterRimTint, 0.38f);
                    Shader.SetGlobalColor("_MiyukiRimColor", stageRimCol);
                    Shader.SetGlobalFloat("_MiyukiRimIntensity", s.rimIntensity);

                    // Subtle warm practical desk-lamp fill boost on CozyStudyDesk in Night/Sunset (continuous via giWeights)
                    Color fillGlobal = s.fillColor * (s.fillIntensity * Mathf.Lerp(1f, curtainAmb, 0.60f));
                    if (bounceStage == StudioBackdropPreset.CozyStudyDesk && !IsDeskLampUserOff)
                    {
                        float warmFillWeight = Mathf.Clamp01(s.giWeights.z) * 0.16f + Mathf.Clamp01(s.giWeights.y) * 0.13f;
                        if (warmFillWeight > 0.001f)
                        {
                            fillGlobal += s.deskLampColor * warmFillWeight;
                        }
                    }
                    Shader.SetGlobalColor("_MiyukiFillColor", fillGlobal);

                    Vector3 charKeyDir = stageBounce.dominantBounceDir;
                    Shader.SetGlobalVector("_MiyukiCharKeyDir", new Vector4(charKeyDir.x, charKeyDir.y, charKeyDir.z, 0.85f));
                    Shader.SetGlobalVector("_MiyukiGiWeights", new Vector4(s.giWeights.x, s.giWeights.y, s.giWeights.z, 0.88f));
                }

                ApplyMToonGlobalRimTint(stageBounce.characterRimTint);
            }
            else if (!ExternalLightingOverrideActive && MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Shader.SetGlobalVector("_MiyukiCharKeyDir", Vector4.zero);
            }

            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Vector3 rampWeights = s.giWeights;
                float rampWeightSum = rampWeights.x + rampWeights.y + rampWeights.z;
                rampWeights = rampWeightSum > 0.001f ? (rampWeights / rampWeightSum) : new Vector3(1f, 0f, 0f);
                Shader.SetGlobalVector(
                    MiyukiCharacterShaderGlobals.ShaderIdRampTimeBlend,
                    new Vector4(rampWeights.x, rampWeights.y, rampWeights.z, 1f));
                if (_cachedAnimeRampLut == null)
                {
                    _cachedAnimeRampLut = Resources.Load<Texture2D>(MiyukiMToonPolishUtility.AnimeRampLutResourcePath);
                }
                if (_cachedAnimeRampLut != null)
                {
                    Shader.SetGlobalTexture(MiyukiCharacterShaderGlobals.ShaderIdRampLutTex, _cachedAnimeRampLut);
                }
            }

            if (MiyukiAvatarContext.CanWriteGlobals(_context) && !ExternalLightingOverrideActive)
            {
                VolumeProfile activeProfile = ResolveGlobalVolumeProfile();
                if (activeProfile != null)
                {
                    bool allowSplitToning = !activeProfile.TryGet<ColorAdjustments>(out var ca) || ca == null || ca.active;
                    if (!allowSplitToning)
                    {
                        MiyukiUrpSharedHelpers.ApplySplitToning(
                            activeProfile,
                            MiyukiUrpSharedHelpers.DefaultSplitToningShadows,
                            MiyukiUrpSharedHelpers.DefaultSplitToningHighlights,
                            MiyukiUrpSharedHelpers.DefaultSplitToningBalance,
                            active: false);
                    }
                    else if (driveSceneLights)
                    {
                        Color stShadows = s.splitToningShadows.a > 0.01f ? s.splitToningShadows : MiyukiUrpSharedHelpers.DefaultSplitToningShadows;
                        Color stHighlights = s.splitToningHighlights.a > 0.01f ? s.splitToningHighlights : MiyukiUrpSharedHelpers.DefaultSplitToningHighlights;
                        MiyukiUrpSharedHelpers.ApplySplitToning(activeProfile, stShadows, stHighlights, s.splitToningBalance, active: true);
                    }
                    else
                    {
                        MiyukiUrpSharedHelpers.ApplySplitToning(
                            activeProfile,
                            MiyukiUrpSharedHelpers.DefaultSplitToningShadows,
                            MiyukiUrpSharedHelpers.DefaultSplitToningHighlights,
                            MiyukiUrpSharedHelpers.DefaultSplitToningBalance,
                            active: true);
                    }
                }
            }

            if (deskLampLight != null)
            {
                deskLampLight.type = LightType.Spot;
                deskLampLight.color = s.deskLampColor;
                deskLampLight.enabled = !IsDeskLampUserOff;
                deskLampLight.intensity = IsDeskLampUserOff ? 0f : s.deskLampIntensity;
                deskLampLight.range = 2.65f;
                deskLampLight.spotAngle = 118f;
                deskLampLight.innerSpotAngle = 42f;
                deskLampLight.shadows = LightShadows.Soft;
                deskLampLight.shadowStrength = 0.74f;
                deskLampLight.shadowBias = 0.04f;
                deskLampLight.shadowNormalBias = 0.25f;
                deskLampLight.cookie = EnsureDeskLampSpotCookie();
                deskLampLight.transform.LookAt(new Vector3(0.06f, 0.84f, 0.34f));
            }

            if (windowLightShaftMaterial != null)
            {
                float rainDim = weatherPreset == WeatherPreset.LightRain ? 0.35f : 1.0f;
                bool allowMoodScale = _moodAtmosphereActive && !ExternalLightingOverrideActive && !IsStudioBaselineLocked();
                float moodSunScale = allowMoodScale ? Mathf.Clamp(_moodAtmosphereSpec.SunbeamScale, 0.2f, 1.35f) : 1.0f;
                float shaftAlpha = Mathf.Clamp(Mathf.Lerp(0.075f, 0.030f, Mathf.Clamp01(s.giWeights.z)) * rainDim * moodSunScale, 0.008f, 0.14f);
                Color shaftCol = Color.Lerp(s.keyColor, new Color(0.55f, 0.74f, 1.0f, 1f), Mathf.Clamp01(s.giWeights.z));
                shaftCol.a = shaftAlpha;
                if (windowLightShaftMaterial.HasProperty("_BaseColor")) windowLightShaftMaterial.SetColor("_BaseColor", shaftCol);
                if (windowLightShaftMaterial.HasProperty("_EmissionColor")) windowLightShaftMaterial.SetColor("_EmissionColor", shaftCol * 1.05f);
            }

            if (fairyLightGlowMaterial != null && fairyLightGlowMaterial.HasProperty("_EmissionColor"))
            {
                float fairyGlow = Mathf.Lerp(0.45f, 2.25f, Mathf.Clamp01(s.giWeights.y * 0.65f + s.giWeights.z));
                fairyLightGlowMaterial.SetColor("_EmissionColor", new Color(1.0f, 0.78f, 0.36f, 1f) * fairyGlow);
            }

            Texture2D primaryVista = _vistaFromTex != null ? _vistaFromTex : GetVistaTextureForPeriod(ResolvedWorkPeriod);
            Texture2D targetVista = _vistaToTex != null ? _vistaToTex : primaryVista;
            bool hasPaintedVistas = primaryVista != null;

            if (windowSkylineMaterial != null)
            {
                if (windowSkylineMaterial.HasProperty("_SkyGradientMode")) windowSkylineMaterial.SetFloat("_SkyGradientMode", hasPaintedVistas ? 2f : 1f);
                if (hasPaintedVistas)
                {
                    windowSkylineMaterial.SetTexture("_BaseMap", primaryVista);
                    windowSkylineMaterial.mainTexture = primaryVista;
                    if (windowSkylineMaterial.HasProperty("_VistaBlendMap")) windowSkylineMaterial.SetTexture("_VistaBlendMap", targetVista);
                    if (windowSkylineMaterial.HasProperty("_VistaBlend")) windowSkylineMaterial.SetFloat("_VistaBlend", _vistaBlendFactor);
                    if (windowSkylineMaterial.HasProperty("_EmissionMap")) windowSkylineMaterial.SetTexture("_EmissionMap", primaryVista);
                }
                if (windowSkylineMaterial.HasProperty("_SkyTopColor")) windowSkylineMaterial.SetColor("_SkyTopColor", s.skyTopColor);
                if (windowSkylineMaterial.HasProperty("_SkyHorizonColor")) windowSkylineMaterial.SetColor("_SkyHorizonColor", s.skyHorizonColor);
                if (windowSkylineMaterial.HasProperty("_SkySunMoonColor")) windowSkylineMaterial.SetColor("_SkySunMoonColor", s.skySunMoonColor);
                if (windowSkylineMaterial.HasProperty("_SkyBuildingTint")) windowSkylineMaterial.SetColor("_SkyBuildingTint", s.skyBuildingTint);
                if (windowSkylineMaterial.HasProperty("_SkyStarIntensity")) windowSkylineMaterial.SetFloat("_SkyStarIntensity", s.skyStarIntensity);
                if (windowSkylineMaterial.HasProperty("_SkyWindowLightScale")) windowSkylineMaterial.SetFloat("_SkyWindowLightScale", s.skyWindowLightScale);
                float warmOrNight = Mathf.Clamp01(s.giWeights.y + s.giWeights.z);
                Color paintedVistaEm = Color.white * Mathf.Lerp(0.20f, 0.10f, warmOrNight);
                if (windowSkylineMaterial.HasProperty("_EmissionColor")) windowSkylineMaterial.SetColor("_EmissionColor", hasPaintedVistas ? paintedVistaEm : s.skyHorizonColor * 0.72f);
            }

            if (windowGlassMaterial != null)
            {
                if (windowGlassMaterial.HasProperty("_GlassMode")) windowGlassMaterial.SetFloat("_GlassMode", 1f);
                if (windowGlassMaterial.HasProperty("_BaseMap")) windowGlassMaterial.SetTexture("_BaseMap", null);
                windowGlassMaterial.mainTexture = null;
                if (hasPaintedVistas)
                {
                    if (windowGlassMaterial.HasProperty("_VistaRefractMap")) windowGlassMaterial.SetTexture("_VistaRefractMap", primaryVista);
                    if (windowGlassMaterial.HasProperty("_VistaBlendMap")) windowGlassMaterial.SetTexture("_VistaBlendMap", targetVista);
                    if (windowGlassMaterial.HasProperty("_VistaBlend")) windowGlassMaterial.SetFloat("_VistaBlend", _vistaBlendFactor);
                }
                if (windowGlassMaterial.HasProperty("_SkyHorizonColor")) windowGlassMaterial.SetColor("_SkyHorizonColor", s.skyHorizonColor);
            }

            ApplyStageSkyboxAndFog(s, resolvedPeriod);
            if (_iblProbeController != null)
            {
                _iblProbeController.EnsureForWorkPeriod(resolvedPeriod);
            }
            OnLookStateApplied?.Invoke(resolvedPeriod);
            }
            finally
            {
                _isApplyingLookState = false;
            }
        }

        private void ApplyStageSkyboxAndFog(in EnvironmentLookState s, WorkPeriod resolvedPeriod)
        {
            if (!MiyukiAvatarContext.CanWriteGlobals(_context)) return;

            bool isOpaqueStage = backdropController != null &&
                !backdropController.IsArHidden &&
                backdropController.gameObject.activeInHierarchy;
            bool isModernLoft = isOpaqueStage && !backdropController.IsDanceMode && backdropController.ActivePreset == StudioBackdropPreset.ModernLoft;
            bool isCafeWindow = isOpaqueStage && !backdropController.IsDanceMode && backdropController.ActivePreset == StudioBackdropPreset.CafeWindow;
            bool isNightBalcony = isOpaqueStage &&
                ((!backdropController.IsDanceMode && backdropController.ActivePreset == StudioBackdropPreset.NightBalcony) ||
                 (backdropController.IsDanceMode && backdropController.ActiveDanceStageMode == DanceStageMode.NightBalcony));

            bool wantPanoramicSkybox = isModernLoft || isCafeWindow || isNightBalcony;
            Camera mainCam = _context != null && _context.MainCamera != null ? _context.MainCamera : Camera.main;
            bool isTransparentOverlay = mainCam != null && mainCam.backgroundColor.a < 0.99f;

            if (wantPanoramicSkybox && !isTransparentOverlay)
            {
                string hdriPath = MiyukiIblProbeController.ResolveHdriResourcePath(
                    resolvedPeriod,
                    backdropController != null ? backdropController.CurrentMoodPreset : "Studio Dark");
                if (!string.Equals(_cachedHdriPath, hdriPath, StringComparison.Ordinal) || _cachedHdriCubemap == null)
                {
                    _cachedHdriPath = hdriPath;
                    _cachedHdriCubemap = Resources.Load<Cubemap>(hdriPath);
                }
                Cubemap hdriCube = _cachedHdriCubemap;
                if (_cachedPanoramicSkyShader == null)
                {
                    _cachedPanoramicSkyShader = Shader.Find("JoyfulPascal/PanoramicSkybox");
                }
                Shader skyShader = _cachedPanoramicSkyShader;
                if (hdriCube != null && skyShader != null)
                {
                    if (_panoramicSkyboxMat == null || _panoramicSkyboxMat.shader != skyShader)
                    {
                        if (_panoramicSkyboxMat != null)
                        {
                            if (Application.isPlaying) Destroy(_panoramicSkyboxMat);
                            else DestroyImmediate(_panoramicSkyboxMat);
                        }
                        _panoramicSkyboxMat = new Material(skyShader)
                        {
                            name = "MiyukiPanoramicSkyboxRuntimeMat",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                    }
                    _panoramicSkyboxMat.SetTexture("_MainTex", hdriCube);
                    _panoramicSkyboxMat.SetTexture("_SecondTex", hdriCube);
                    _panoramicSkyboxMat.SetFloat("_Blend", 0f);
                    Color skyTint = (isNightBalcony && resolvedPeriod == WorkPeriod.Night)
                        ? new Color(0.46f, 0.52f, 0.78f, 1f)
                        : Color.white;
                    _panoramicSkyboxMat.SetColor("_Tint", skyTint);
                    _panoramicSkyboxMat.SetFloat("_Exposure", (isNightBalcony && resolvedPeriod == WorkPeriod.Night) ? 0.85f : 0.96f);
                    _panoramicSkyboxMat.SetFloat("_Rotation", isNightBalcony ? 215f : 165f);
                    _panoramicSkyboxMat.SetFloat("_StarTwinkle", (isNightBalcony && resolvedPeriod == WorkPeriod.Night) ? 1.0f : 0.0f);
                    RenderSettings.skybox = _panoramicSkyboxMat;
                    if (mainCam != null)
                    {
                        mainCam.clearFlags = CameraClearFlags.Skybox;
                    }
                    _skyboxAppliedByDirector = true;
                }

                // Subtle architectural horizon fog (deep twilight indigo on NightBalcony, light warm haze on Loft/Cafe)
                Color fogCol = isNightBalcony
                    ? (resolvedPeriod == WorkPeriod.Night
                        ? new Color(0.07f, 0.10f, 0.22f, 1f)
                        : Color.Lerp(s.skyHorizonColor, s.skyTopColor, 0.40f))
                    : Color.Lerp(s.skyHorizonColor, new Color(0.85f, 0.80f, 0.76f, 1f), 0.15f);
                Shader.SetGlobalColor("_MiyukiFogColor", fogCol);
                bool allowMoodFog = _moodAtmosphereActive && !ExternalLightingOverrideActive && !IsStudioBaselineLocked();
                float moodFogScale = allowMoodFog ? Mathf.Clamp(_moodAtmosphereSpec.FogDensityScale, 0.75f, 1.35f) : 1.0f;
                Shader.SetGlobalFloat("_MiyukiFogDensity", (isNightBalcony ? 0.052f : 0.028f) * moodFogScale);
                Shader.SetGlobalFloat("_MiyukiFogHeightFalloff", isNightBalcony ? 0.38f : 0.28f);
                Shader.SetGlobalFloat("_MiyukiFogStartDist", isNightBalcony ? 3.8f : 3.2f);
            }
            else
            {
                Shader.SetGlobalFloat("_MiyukiFogDensity", 0f);
                if (_skyboxAppliedByDirector)
                {
                    if (RenderSettings.skybox == _panoramicSkyboxMat)
                    {
                        RenderSettings.skybox = null;
                    }
                    if (mainCam != null && !isTransparentOverlay && mainCam.clearFlags == CameraClearFlags.Skybox)
                    {
                        mainCam.clearFlags = CameraClearFlags.SolidColor;
                    }
                    _skyboxAppliedByDirector = false;
                }
            }
        }

        private void ApplyMToonGlobalRimTint(Color rimTint)
        {
            if (avatarRoot == null) return;
            if (_hasAppliedRimTint && _lastRimTintAvatarRoot == avatarRoot &&
                Mathf.Abs(_lastAppliedRimTint.r - rimTint.r) < 0.002f &&
                Mathf.Abs(_lastAppliedRimTint.g - rimTint.g) < 0.002f &&
                Mathf.Abs(_lastAppliedRimTint.b - rimTint.b) < 0.002f)
            {
                return;
            }
            _lastRimTintAvatarRoot = avatarRoot;
            _lastAppliedRimTint = rimTint;
            _hasAppliedRimTint = true;
            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null) continue;
                Material[] mats = Application.isPlaying ? rend.materials : rend.sharedMaterials;
                if (mats == null) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null || mat.shader == null) continue;
                    string sn = mat.shader.name;
                    if (sn.IndexOf("MToon10", StringComparison.OrdinalIgnoreCase) < 0 &&
                        sn.IndexOf("AAAAnime", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!mat.HasProperty("_RimColor")) continue;

                    if (!_baseMToonRimColors.TryGetValue(mat, out Color baseCol))
                    {
                        baseCol = mat.GetColor("_RimColor");
                        _baseMToonRimColors[mat] = baseCol;
                    }

                    Color blended = Color.Lerp(baseCol, rimTint, 0.55f);
                    blended.a = 1f;
                    mat.SetColor("_RimColor", blended);
                }
            }
        }

        private void ApplyWeatherShaderEffects(float dt)
        {
            float rainVal = Application.isPlaying ? _rainGlassWeight : (weatherPreset == WeatherPreset.LightRain ? 1f : 0f);
            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Shader.SetGlobalFloat("_MiyukiRainGlassIntensity", ComputeWeatherBackdropVisible() ? rainVal : 0f);
            }
            if (windowGlassMaterial != null)
            {
                if (windowGlassMaterial.HasProperty("_RainGlassIntensity")) windowGlassMaterial.SetFloat("_RainGlassIntensity", rainVal);
                if (windowGlassMaterial.HasProperty("_RainPhase")) windowGlassMaterial.SetFloat("_RainPhase", _weatherTime);
            }

            Color glowCol = Color.black;
            float glowInt = 0f;
            if (weatherPreset == WeatherPreset.Fireworks)
            {
                float burst = Mathf.Pow(0.5f + 0.5f * Mathf.Sin(_weatherTime * 3.1f), 3f);
                float hue = Mathf.Repeat(_weatherTime * 0.27f, 1f);
                glowCol = Color.HSVToRGB(hue, 0.65f, 1.0f);
                glowInt = 0.14f + 0.34f * burst;

                if (!ExternalLightingOverrideActive && MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    Shader.SetGlobalColor("_MiyukiRimColor", Color.Lerp(_currentState.rimColor, glowCol, 0.28f * burst));
                    Shader.SetGlobalFloat("_MiyukiRimIntensity", _currentState.rimIntensity + 0.14f * burst);
                }
            }
            else if (weatherPreset == WeatherPreset.ShootingStars)
            {
                glowCol = new Color(0.65f, 0.88f, 1.0f, 1f);
                glowInt = 0.08f;
            }
            else if (weatherPreset == WeatherPreset.LightRain)
            {
                glowCol = new Color(0.28f, 0.44f, 0.68f, 1f);
                glowInt = 0.06f * rainVal;
            }

            if (windowSkylineMaterial != null)
            {
                if (windowSkylineMaterial.HasProperty("_WeatherGlowColor")) windowSkylineMaterial.SetColor("_WeatherGlowColor", glowCol);
                if (windowSkylineMaterial.HasProperty("_WeatherGlowIntensity")) windowSkylineMaterial.SetFloat("_WeatherGlowIntensity", glowInt);
                if (windowSkylineMaterial.HasProperty("_RainPhase")) windowSkylineMaterial.SetFloat("_RainPhase", _weatherTime);
            }
            if (windowGlassMaterial != null)
            {
                if (windowGlassMaterial.HasProperty("_WeatherGlowColor")) windowGlassMaterial.SetColor("_WeatherGlowColor", glowCol);
                if (windowGlassMaterial.HasProperty("_WeatherGlowIntensity")) windowGlassMaterial.SetFloat("_WeatherGlowIntensity", glowInt);
            }
        }

        private bool ComputeWeatherBackdropVisible()
        {
            return backdropController == null ||
                (!backdropController.IsArHidden &&
                 ((!backdropController.IsDanceMode &&
                   (backdropController.ActivePreset == StudioBackdropPreset.CozyStudyDesk ||
                    backdropController.ActivePreset == StudioBackdropPreset.ModernLoft ||
                    backdropController.ActivePreset == StudioBackdropPreset.CafeWindow ||
                    backdropController.ActivePreset == StudioBackdropPreset.NightBalcony)) ||
                  (backdropController.IsDanceMode &&
                   (backdropController.ActiveDanceStageMode == DanceStageMode.CozyRoomOpenFloor ||
                    backdropController.ActiveDanceStageMode == DanceStageMode.NightBalcony))) &&
                 backdropController.gameObject.activeInHierarchy);
        }

        private void ApplyWeatherVisibilityImmediate()
        {
            bool weatherBackdropVisible = ComputeWeatherBackdropVisible();
            _lastWeatherBackdropVisible = weatherBackdropVisible;
            if (weatherVfxRoot != null)
            {
                weatherVfxRoot.SetActive(weatherBackdropVisible && weatherPreset != WeatherPreset.Clear);
            }

            bool gpuActive = IsGpuWeatherActive;
            ToggleEmitter(lightRainEmitter, weatherBackdropVisible && weatherPreset == WeatherPreset.LightRain, gpuActive);
            ToggleEmitter(snowflakesEmitter, weatherBackdropVisible && weatherPreset == WeatherPreset.Snowflakes, gpuActive);
            ToggleEmitter(cherryBlossomsEmitter, weatherBackdropVisible && weatherPreset == WeatherPreset.CherryBlossoms, gpuActive);
            ToggleEmitter(shootingStarsEmitter, weatherBackdropVisible && weatherPreset == WeatherPreset.ShootingStars, gpuActive);
            ToggleEmitter(fireworksEmitter, weatherBackdropVisible && weatherPreset == WeatherPreset.Fireworks, gpuActive);

            SyncGpuWeatherState(weatherBackdropVisible);
        }

        private void SyncGpuWeatherState(bool weatherBackdropVisible)
        {
            if (_gpuWeather == null) return;

            Transform space = backdropController != null ? backdropController.transform : transform;
            bool restrictBehindWindow = true;
            Vector3 volCenter = new Vector3(0f, 1.85f, -2.55f);
            Vector3 volExtents = new Vector3(1.35f, 0.72f, 0.28f);
            float floorY = 0.85f;
            float windowBackWallZ = -2.26f;

            if (backdropController != null)
            {
                if ((!backdropController.IsDanceMode && backdropController.ActivePreset == StudioBackdropPreset.NightBalcony) ||
                    (backdropController.IsDanceMode && backdropController.ActiveDanceStageMode == DanceStageMode.NightBalcony))
                {
                    restrictBehindWindow = false;
                    volCenter = new Vector3(0f, 2.35f, -2.6f);
                    volExtents = new Vector3(6.2f, 2.8f, 4.6f);
                    floorY = 0.02f;
                }
                else if (!backdropController.IsDanceMode &&
                         (backdropController.ActivePreset == StudioBackdropPreset.ModernLoft ||
                          backdropController.ActivePreset == StudioBackdropPreset.CafeWindow))
                {
                    restrictBehindWindow = false;
                    volCenter = new Vector3(0f, 2.0f, -3.5f);
                    volExtents = new Vector3(3.4f, 1.35f, 1.4f);
                    floorY = 0.05f;
                }
                else if (backdropController.IsDanceMode && backdropController.ActiveDanceStageMode == DanceStageMode.CozyRoomOpenFloor)
                {
                    restrictBehindWindow = true;
                    volCenter = new Vector3(0f, 1.85f, -2.55f);
                    volExtents = new Vector3(1.55f, 0.80f, 0.28f);
                    floorY = 0.85f;
                }
            }

            Color tint = _currentState.keyColor.maxColorComponent > 0.05f
                ? _currentState.keyColor
                : new Color(1f, 0.94f, 0.84f, 1f);
            if (_moodAtmosphereActive)
            {
                Color c = _moodAtmosphereSpec.BounceTint;
                tint = new Color(
                    Mathf.Clamp(tint.r * c.r, 0.05f, 1.5f),
                    Mathf.Clamp(tint.g * c.g, 0.05f, 1.5f),
                    Mathf.Clamp(tint.b * c.b, 0.05f, 1.5f),
                    1f);
                _gpuWeather.SetDensityScale(_moodAtmosphereSpec.Density01);
            }

            _gpuWeather.ApplyState(
                weatherPreset,
                weatherBackdropVisible,
                _weatherCaptureHidden,
                restrictBehindWindow,
                volCenter,
                volExtents,
                floorY,
                windowBackWallZ,
                tint,
                space);
        }

        private static void ToggleEmitter(ParticleSystem ps, bool active, bool silenceCpuEmissionForGpu)
        {
            if (ps == null) return;
            ps.gameObject.SetActive(active);
            if (silenceCpuEmissionForGpu)
            {
                // Keep GameObject active state, transform, texture sheet, and ParticleSystemRenderer.enabled
                // intact for compatibility contracts while letting MiyukiGpuWeatherController draw all particles.
                var em = ps.emission;
                em.enabled = false;
                if (ps.isPlaying)
                {
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                else
                {
                    ps.Clear(true);
                }
                return;
            }

            if (active && Application.isPlaying && !ps.isPlaying)
            {
                ps.Play(true);
            }
            else if (!active && ps.isPlaying)
            {
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void ResolveReferences()
        {
            if (_context != null)
            {
                if (backdropController == null) backdropController = _context.BackdropController;
                if (urpSetup == null) urpSetup = _context.UrpSetup as MonoBehaviour;
                if (avatarRoot == null) avatarRoot = _context.AvatarRoot;
                if (_iblProbeController == null && _context.IblProbeController != null)
                {
                    _iblProbeController = _context.IblProbeController;
                }
            }
            else
            {
                if (backdropController == null) backdropController = FindAnyObjectByType<MiyukiBackdropController>();
                if (urpSetup == null || avatarRoot == null)
                {
                    MonoBehaviour[] allBehaviours = FindObjectsByType<MonoBehaviour>();
                    for (int i = 0; i < allBehaviours.Length; i++)
                    {
                        MonoBehaviour mb = allBehaviours[i];
                        if (urpSetup == null && mb is IMiyukiUrpRig)
                        {
                            urpSetup = mb;
                        }
                        if (avatarRoot == null && mb is IMiyukiAvatarPoseHost host)
                        {
                            avatarRoot = host.AvatarRootGameObject;
                        }
                        if (urpSetup != null && avatarRoot != null) break;
                    }
                }
            }
            if (keyLight == null || fillLight == null || rimLight == null)
            {
                Transform rig = urpSetup != null
                    ? urpSetup.transform
                    : (_context == null ? GameObject.Find("MiyukiStudioRig")?.transform : null);
                if (rig != null)
                {
                    if (keyLight == null) keyLight = rig.Find("KeyLight")?.GetComponent<Light>();
                    if (fillLight == null) fillLight = rig.Find("FillLight")?.GetComponent<Light>();
                    if (rimLight == null) rimLight = rig.Find("RimLight")?.GetComponent<Light>();
                }
            }
            if (backdropController != null)
            {
                Transform cozy = backdropController.transform.Find("CozyStudyDeskRoot");
                if (cozy != null)
                {
                    if (deskLampLight == null) deskLampLight = cozy.GetComponentInChildren<Light>(true);
                    if (windowSkylineMaterial == null)
                    {
                        var mr = FindChildByName(cozy, "Window_Skyline")?.GetComponent<MeshRenderer>();
                        if (mr != null) windowSkylineMaterial = Application.isPlaying ? mr.material : mr.sharedMaterial;
                    }
                    if (windowGlassMaterial == null)
                    {
                        var mr = FindChildByName(cozy, "Window_Glass")?.GetComponent<MeshRenderer>();
                        if (mr != null) windowGlassMaterial = Application.isPlaying ? mr.material : mr.sharedMaterial;
                    }
                    if (windowLightShaftMaterial == null)
                    {
                        var mr = FindChildByName(cozy, "WindowLightShafts_Desk")?.GetComponent<MeshRenderer>();
                        if (mr != null) windowLightShaftMaterial = Application.isPlaying ? mr.material : mr.sharedMaterial;
                    }
                    if (fairyLightGlowMaterial == null)
                    {
                        var mr = FindChildByName(cozy, "Window_HeaderFairyLights")?.GetComponent<MeshRenderer>();
                        if (mr != null && mr.sharedMaterials != null && mr.sharedMaterials.Length > 1)
                        {
                            fairyLightGlowMaterial = Application.isPlaying ? mr.materials[1] : mr.sharedMaterials[1];
                        }
                    }
                }
                if (weatherVfxRoot == null)
                {
                    weatherVfxRoot = backdropController.transform.Find("WeatherVfxRoot")?.gameObject;
                }
            }
            SyncBackdropEventSubscription();
            CacheBaseMToonRims();
        }

        private void CacheBaseMToonRims()
        {
            if (avatarRoot == null) return;
            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                if (renderers[r] == null) continue;
                Material[] mats = Application.isPlaying ? renderers[r].materials : renderers[r].sharedMaterials;
                if (mats == null) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m != null && m.HasProperty("_RimColor") && !_baseMToonRimColors.ContainsKey(m))
                    {
                        _baseMToonRimColors[m] = m.GetColor("_RimColor");
                    }
                }
            }
        }

        public void EnsureWeatherEmittersExist()
        {
            if (weatherVfxRoot == null)
            {
                Transform parent = backdropController != null ? backdropController.transform : transform;
                Transform existing = parent.Find("WeatherVfxRoot");
                if (existing != null)
                {
                    weatherVfxRoot = existing.gameObject;
                }
                else
                {
                    weatherVfxRoot = new GameObject("WeatherVfxRoot");
                    weatherVfxRoot.transform.SetParent(parent, false);
                }
            }

            if (lightRainEmitter == null) lightRainEmitter = FindOrCreateEmitter("Weather_LightRain", WeatherPreset.LightRain);
            if (snowflakesEmitter == null) snowflakesEmitter = FindOrCreateEmitter("Weather_Snowflakes", WeatherPreset.Snowflakes);
            if (cherryBlossomsEmitter == null) cherryBlossomsEmitter = FindOrCreateEmitter("Weather_CherryBlossoms", WeatherPreset.CherryBlossoms);
            if (shootingStarsEmitter == null) shootingStarsEmitter = FindOrCreateEmitter("Weather_ShootingStars", WeatherPreset.ShootingStars);
            if (fireworksEmitter == null) fireworksEmitter = FindOrCreateEmitter("Weather_Fireworks", WeatherPreset.Fireworks);

            if (_gpuWeather == null)
            {
                _gpuWeather = GetComponent<MiyukiGpuWeatherController>();
                if (_gpuWeather == null)
                {
                    _gpuWeather = gameObject.AddComponent<MiyukiGpuWeatherController>();
                }
            }
            _gpuWeather.Initialize(EnsureSdfWeatherAtlas(), backdropController != null ? backdropController.transform : transform);
            SyncGpuWeatherState(ComputeWeatherBackdropVisible());
        }

        private ParticleSystem FindOrCreateEmitter(string objName, WeatherPreset preset)
        {
            Material mat = preset == WeatherPreset.CherryBlossoms
                ? EnsureRuntimeAlphaParticleMaterial()
                : EnsureRuntimeParticleMaterial();
            Transform tf = weatherVfxRoot.transform.Find(objName);
            if (tf != null)
            {
                ParticleSystem existing = tf.GetComponent<ParticleSystem>();
                if (existing != null)
                {
                    ConfigureEmitterDefaults(existing, preset, mat);
                    return existing;
                }
            }

            var go = new GameObject(objName);
            go.transform.SetParent(weatherVfxRoot.transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ConfigureEmitterDefaults(ps, preset, mat);
            return ps;
        }

        public static void ConfigureEmitterDefaults(ParticleSystem ps, WeatherPreset preset, Material mat)
        {
            if (ps == null) return;
            var main = ps.main;
            var emission = ps.emission;
            var shape = ps.shape;
            var vel = ps.velocityOverLifetime;
            var colLife = ps.colorOverLifetime;
            var sizeLife = ps.sizeOverLifetime;
            var rotLife = ps.rotationOverLifetime;
            var noise = ps.noise;
            var trails = ps.trails;
            var texSheet = ps.textureSheetAnimation;

            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startRotation3D = false;
            rotLife.enabled = false;
            noise.enabled = false;
            trails.enabled = false;

            // 4-Quadrant SDF Particle Atlas (0=CherryBlossom, 1=Snowflake, 2=RainStreak, 3=Starburst)
            texSheet.enabled = true;
            texSheet.mode = ParticleSystemAnimationMode.Grid;
            texSheet.numTilesX = 2;
            texSheet.numTilesY = 2;
            texSheet.animation = ParticleSystemAnimationType.WholeSheet;
            texSheet.cycleCount = 1;
            texSheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);

            var psr = ps.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                if (mat != null)
                {
                    psr.sharedMaterial = mat;
                    psr.trailMaterial = mat;
                }
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            switch (preset)
            {
                case WeatherPreset.LightRain:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(2.05f / 4f);
                    ps.transform.localPosition = new Vector3(0f, 2.34f, -2.29f);
                    ps.transform.localScale = Vector3.one;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.65f);
                    main.startSpeed = 0f; // VelocityOverLifetime drives XY drop; keep particles strictly behind window glass (z < -2.24)
                    main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.028f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.68f, 0.86f, 1.0f, 0.72f), new Color(0.84f, 0.94f, 1.0f, 0.86f));
                    main.maxParticles = 180;
                    emission.rateOverTime = 140f;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(2.08f, 0.06f, 0.04f);
                    vel.enabled = true;
                    vel.x = new ParticleSystem.MinMaxCurve(-0.18f, -0.08f);
                    vel.y = new ParticleSystem.MinMaxCurve(-3.0f, -2.4f);
                    vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                    if (psr != null)
                    {
                        psr.renderMode = ParticleSystemRenderMode.Stretch;
                        psr.lengthScale = 5.4f;
                        psr.velocityScale = 0.05f;
                    }
                    break;

                case WeatherPreset.Snowflakes:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(1.05f / 4f);
                    ps.transform.localPosition = new Vector3(0f, 2.34f, -2.29f);
                    ps.transform.localScale = Vector3.one;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(3.4f, 5.0f);
                    main.startSpeed = 0f;
                    main.startSize = new ParticleSystem.MinMaxCurve(0.030f, 0.056f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.95f, 0.98f, 1.0f, 0.88f), new Color(0.82f, 0.92f, 1.0f, 0.96f));
                    main.maxParticles = 140;
                    emission.rateOverTime = 34f;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(2.08f, 0.08f, 0.04f);
                    vel.enabled = true;
                    vel.x = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
                    vel.y = new ParticleSystem.MinMaxCurve(-0.48f, -0.28f);
                    vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                    rotLife.enabled = true;
                    rotLife.separateAxes = false;
                    rotLife.z = new ParticleSystem.MinMaxCurve(-1.4f, 1.4f);
                    noise.enabled = true;
                    noise.strength = 0.08f;
                    noise.frequency = 0.5f;
                    if (psr != null) psr.renderMode = ParticleSystemRenderMode.Billboard;
                    break;

                case WeatherPreset.CherryBlossoms:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(0.05f / 4f);
                    ps.transform.localPosition = new Vector3(-0.14f, 2.32f, -2.28f);
                    ps.transform.localScale = Vector3.one;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(3.2f, 4.6f);
                    main.startSpeed = 0f;
                    main.startSize = new ParticleSystem.MinMaxCurve(0.044f, 0.072f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.72f, 0.86f, 0.94f), new Color(1.0f, 0.88f, 0.94f, 0.98f));
                    main.startRotation3D = true;
                    main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    main.maxParticles = 140;
                    emission.rateOverTime = 40f;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(1.65f, 0.14f, 0.04f);
                    vel.enabled = true;
                    vel.x = new ParticleSystem.MinMaxCurve(0.08f, 0.24f);
                    vel.y = new ParticleSystem.MinMaxCurve(-0.52f, -0.30f);
                    vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                    rotLife.enabled = true;
                    rotLife.separateAxes = true;
                    rotLife.x = new ParticleSystem.MinMaxCurve(-2.2f, 2.2f);
                    rotLife.y = new ParticleSystem.MinMaxCurve(-2.5f, 2.5f);
                    rotLife.z = new ParticleSystem.MinMaxCurve(-1.8f, 1.8f);
                    noise.enabled = true;
                    noise.strength = 0.14f;
                    noise.frequency = 0.65f;
                    if (psr != null) psr.renderMode = ParticleSystemRenderMode.Billboard;
                    break;

                case WeatherPreset.ShootingStars:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(2.05f / 4f);
                    ps.transform.localPosition = new Vector3(-0.24f, 2.16f, -2.32f);
                    ps.transform.localScale = Vector3.one;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.40f, 0.65f);
                    main.startSpeed = 0f;
                    main.startSize = new ParticleSystem.MinMaxCurve(0.026f, 0.044f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.84f, 0.96f, 1.0f, 0.98f), new Color(1.0f, 0.92f, 0.65f, 0.98f));
                    main.maxParticles = 24;
                    emission.rateOverTime = 4.5f;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(1.40f, 0.32f, 0.03f);
                    vel.enabled = true;
                    vel.x = new ParticleSystem.MinMaxCurve(1.6f, 2.4f);
                    vel.y = new ParticleSystem.MinMaxCurve(-1.0f, -0.55f);
                    vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                    if (psr != null)
                    {
                        psr.renderMode = ParticleSystemRenderMode.Stretch;
                        psr.lengthScale = 8.0f;
                        psr.velocityScale = 0.08f;
                    }
                    break;

                case WeatherPreset.Fireworks:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(3.05f / 4f);
                    ps.transform.localPosition = new Vector3(0.58f, 1.72f, -2.31f);
                    ps.transform.localScale = new Vector3(1f, 1f, 0.05f);
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.75f, 1.15f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
                    main.startSize = new ParticleSystem.MinMaxCurve(0.038f, 0.072f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.68f, 0.38f, 0.98f), new Color(1.0f, 0.45f, 0.85f, 0.98f));
                    main.gravityModifier = 0.14f;
                    main.maxParticles = 160;
                    emission.rateOverTime = 22f;
                    emission.SetBursts(new[]
                    {
                        new ParticleSystem.Burst(0.0f, 42, 54, 0, 1.1f),
                        new ParticleSystem.Burst(0.55f, 34, 46, 0, 1.1f)
                    });
                    shape.shapeType = ParticleSystemShapeType.Sphere;
                    shape.radius = 0.16f;
                    vel.enabled = false;
                    sizeLife.enabled = true;
                    sizeLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.1f));
                    trails.enabled = true;
                    trails.ratio = 0.80f;
                    trails.lifetime = new ParticleSystem.MinMaxCurve(0.22f);
                    trails.widthOverTrail = new ParticleSystem.MinMaxCurve(0.016f, AnimationCurve.Linear(0f, 1f, 1f, 0.05f));
                    trails.inheritParticleColor = true;
                    if (psr != null)
                    {
                        psr.renderMode = ParticleSystemRenderMode.Stretch;
                        psr.lengthScale = 3.0f;
                        psr.velocityScale = 0.05f;
                    }
                    EnsureFireworkLaunchTrailChild(ps, mat);
                    break;
            }

            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f, 0.18f), new GradientAlphaKey(0.85f, 0.72f), new GradientAlphaKey(0f, 1f) });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);
        }

        private static void EnsureFireworkLaunchTrailChild(ParticleSystem parentPs, Material mat)
        {
            if (parentPs == null) return;
            const string childName = "Weather_Fireworks_Launch";
            Transform existing = parentPs.transform.Find(childName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null) go.transform.SetParent(parentPs.transform, false);
            go.transform.localPosition = new Vector3(0f, -0.78f, 0f);
            go.transform.localScale = Vector3.one;

            var childPs = go.GetComponent<ParticleSystem>();
            if (childPs == null) childPs = go.AddComponent<ParticleSystem>();
            var main = childPs.main;
            var emission = childPs.emission;
            var shape = childPs.shape;
            var vel = childPs.velocityOverLifetime;
            var trails = childPs.trails;
            var texSheet = childPs.textureSheetAnimation;

            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.48f, 0.62f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.024f, 0.038f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.88f, 0.56f, 0.98f), new Color(1.0f, 0.68f, 0.42f, 0.98f));
            main.maxParticles = 16;
            emission.rateOverTime = 2.4f;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(0.45f, 0.04f, 0.02f);
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.14f, 0.14f);
            vel.y = new ParticleSystem.MinMaxCurve(1.35f, 1.65f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            texSheet.enabled = true;
            texSheet.mode = ParticleSystemAnimationMode.Grid;
            texSheet.numTilesX = 2;
            texSheet.numTilesY = 2;
            texSheet.cycleCount = 1;
            texSheet.startFrame = new ParticleSystem.MinMaxCurve(2.05f / 4f);
            texSheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);

            trails.enabled = true;
            trails.ratio = 1.0f;
            trails.lifetime = new ParticleSystem.MinMaxCurve(0.32f);
            trails.widthOverTrail = new ParticleSystem.MinMaxCurve(0.014f, AnimationCurve.Linear(0f, 1f, 1f, 0.05f));
            trails.inheritParticleColor = true;

            var psr = childPs.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                if (mat != null)
                {
                    psr.sharedMaterial = mat;
                    psr.trailMaterial = mat;
                }
                psr.renderMode = ParticleSystemRenderMode.Stretch;
                psr.lengthScale = 4.2f;
                psr.velocityScale = 0.04f;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }
        }

        private Texture2D EnsureSdfWeatherAtlas()
        {
            if (_runtimeParticleTex != null) return _runtimeParticleTex;
            const int size = 512;
            const int half = 256;
            _runtimeParticleTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool topHalf = y >= half;
                    bool rightHalf = x >= half;
                    float lx = ((x % half) + 0.5f) / half * 2f - 1f;
                    float ly = ((y % half) + 0.5f) / half * 2f - 1f;
                    Color c = new Color(1f, 1f, 1f, 0f);

                    if (topHalf && !rightHalf)
                    {
                        // Quadrant 0 (Top-Left): Notched 5-petal Cherry Blossom (Sakura)
                        float r = Mathf.Sqrt(lx * lx + ly * ly);
                        float ang = Mathf.Atan2(ly, lx);
                        float sector = Mathf.Repeat(ang + Mathf.PI / 5f, 2f * Mathf.PI / 5f) - Mathf.PI / 5f;
                        float absSec = Mathf.Abs(sector);
                        float petalProfile = 0.80f * Mathf.Cos(absSec * 1.45f) - 0.16f * Mathf.Exp(-absSec * absSec * 140f);
                        float d = r - petalProfile;
                        float alpha = Mathf.Clamp01(1f - (d + 0.03f) / 0.06f);
                        float innerGlow = Mathf.Clamp01(1f - r / 0.72f);
                        float vein = Mathf.Exp(-absSec * absSec * 90f) * (1f - Mathf.Clamp01(r / 0.55f)) * 0.25f;
                        float colMix = Mathf.Clamp01(innerGlow * 0.65f + vein);
                        c = new Color(1f, Mathf.Lerp(0.84f, 0.99f, colMix), Mathf.Lerp(0.92f, 1f, colMix), alpha);
                    }
                    else if (topHalf && rightHalf)
                    {
                        // Quadrant 1 (Top-Right): 6-Arm Crystalline Snowflake
                        float r = Mathf.Sqrt(lx * lx + ly * ly);
                        float ang = Mathf.Atan2(ly, lx);
                        float sector = Mathf.Repeat(ang + Mathf.PI / 6f, Mathf.PI / 3f) - Mathf.PI / 6f;
                        float sx = r * Mathf.Cos(sector);
                        float sy = Mathf.Abs(r * Mathf.Sin(sector));
                        float mainArm = Mathf.Max(sy - 0.042f, sx - 0.86f);
                        mainArm = Mathf.Max(mainArm, -sx);
                        // 45-degree side branches at sx = 0.36 and 0.60
                        float b1 = Mathf.Abs((sx - 0.36f) - sy * 0.95f) * 0.707f - 0.028f;
                        b1 = Mathf.Max(b1, sy - 0.34f);
                        float b2 = Mathf.Abs((sx - 0.60f) - sy * 0.95f) * 0.707f - 0.024f;
                        b2 = Mathf.Max(b2, sy - 0.22f);
                        float core = Mathf.Max(r - 0.18f, Mathf.Abs(sy) - 0.15f);
                        float sdf = Mathf.Min(Mathf.Min(mainArm, b1), Mathf.Min(b2, core));
                        float alpha = Mathf.Clamp01(1f - (sdf + 0.015f) / 0.045f) * Mathf.Clamp01((0.94f - r) * 8f);
                        c = new Color(0.94f, 0.98f, 1f, alpha);
                    }
                    else if (!topHalf && !rightHalf)
                    {
                        // Quadrant 2 (Bottom-Left): Tapered Rain / Meteor Streak
                        float widthAtY = Mathf.Lerp(0.05f, 0.22f, Mathf.Clamp01((ly + 0.9f) / 1.8f));
                        float dx = Mathf.Abs(lx) / Mathf.Max(0.03f, widthAtY);
                        float dyFade = Mathf.Clamp01((ly + 0.92f) / 1.25f) * Mathf.Clamp01((0.92f - ly) / 0.28f);
                        float core = Mathf.Clamp01(1f - dx);
                        float alpha = Mathf.Pow(core, 1.55f) * dyFade;
                        c = new Color(1f, 1f, 1f, alpha);
                    }
                    else
                    {
                        // Quadrant 3 (Bottom-Right): 4-Point Starburst / Firework Spark
                        float r = Mathf.Sqrt(lx * lx + ly * ly);
                        float core = Mathf.Exp(-r * r * 26f);
                        float rayX = Mathf.Exp(-Mathf.Abs(ly) * 18f) * Mathf.Clamp01(1f - Mathf.Abs(lx));
                        float rayY = Mathf.Exp(-Mathf.Abs(lx) * 18f) * Mathf.Clamp01(1f - Mathf.Abs(ly));
                        float alpha = Mathf.Clamp01(core + (rayX + rayY) * 0.75f) * Mathf.Clamp01((0.95f - r) * 5f);
                        c = new Color(1f, 1f, 1f, alpha);
                    }
                    pixels[y * size + x] = c;
                }
            }
            _runtimeParticleTex.SetPixels(pixels);
            _runtimeParticleTex.Apply();
            return _runtimeParticleTex;
        }

        private Texture2D EnsureDeskLampSpotCookie()
        {
            if (_deskLampSpotCookie != null) return _deskLampSpotCookie;
            const int size = 128;
            _deskLampSpotCookie = new Texture2D(size, size, TextureFormat.Alpha8, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color[] cols = new Color[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.SmoothStep(1.0f, 0.25f, r);
                    cols[y * size + x] = new Color(1f, 1f, 1f, a * a);
                }
            }
            _deskLampSpotCookie.SetPixels(cols);
            _deskLampSpotCookie.Apply();
            return _deskLampSpotCookie;
        }

        private Material EnsureRuntimeParticleMaterial()
        {
            if (_runtimeParticleMat != null) return _runtimeParticleMat;
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) return null;
            _runtimeParticleMat = new Material(sh);
            if (Application.isPlaying) _runtimeParticleMat.hideFlags = HideFlags.HideAndDontSave;
            Texture2D atlas = EnsureSdfWeatherAtlas();
            if (_runtimeParticleMat.HasProperty("_BaseMap")) _runtimeParticleMat.SetTexture("_BaseMap", atlas);
            if (_runtimeParticleMat.HasProperty("_MainTex")) _runtimeParticleMat.SetTexture("_MainTex", atlas);
            _runtimeParticleMat.mainTexture = atlas;
            if (_runtimeParticleMat.HasProperty("_Surface")) _runtimeParticleMat.SetFloat("_Surface", 1f);
            if (_runtimeParticleMat.HasProperty("_SrcBlend")) _runtimeParticleMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (_runtimeParticleMat.HasProperty("_DstBlend")) _runtimeParticleMat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (_runtimeParticleMat.HasProperty("_ZWrite")) _runtimeParticleMat.SetFloat("_ZWrite", 0f);
            _runtimeParticleMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _runtimeParticleMat.renderQueue = (int)RenderQueue.Transparent;
            return _runtimeParticleMat;
        }

        private Material EnsureRuntimeAlphaParticleMaterial()
        {
            if (_runtimeAlphaParticleMat != null) return _runtimeAlphaParticleMat;
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) return null;
            _runtimeAlphaParticleMat = new Material(sh);
            if (Application.isPlaying) _runtimeAlphaParticleMat.hideFlags = HideFlags.HideAndDontSave;
            Texture2D atlas = EnsureSdfWeatherAtlas();
            if (_runtimeAlphaParticleMat.HasProperty("_BaseMap")) _runtimeAlphaParticleMat.SetTexture("_BaseMap", atlas);
            if (_runtimeAlphaParticleMat.HasProperty("_MainTex")) _runtimeAlphaParticleMat.SetTexture("_MainTex", atlas);
            _runtimeAlphaParticleMat.mainTexture = atlas;
            if (_runtimeAlphaParticleMat.HasProperty("_Surface")) _runtimeAlphaParticleMat.SetFloat("_Surface", 1f);
            if (_runtimeAlphaParticleMat.HasProperty("_SrcBlend")) _runtimeAlphaParticleMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (_runtimeAlphaParticleMat.HasProperty("_DstBlend")) _runtimeAlphaParticleMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (_runtimeAlphaParticleMat.HasProperty("_ZWrite")) _runtimeAlphaParticleMat.SetFloat("_ZWrite", 0f);
            _runtimeAlphaParticleMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _runtimeAlphaParticleMat.renderQueue = (int)RenderQueue.Transparent;
            return _runtimeAlphaParticleMat;
        }

        private VolumeProfile ResolveGlobalVolumeProfile()
        {
            if (_context != null && _context.StudioVolume != null)
            {
                return _context.StudioVolume.sharedProfile != null ? _context.StudioVolume.sharedProfile : _context.StudioVolume.profile;
            }
            if (_cachedGlobalVolume == null)
            {
                if (urpSetup != null)
                {
                    _cachedGlobalVolume = urpSetup.GetComponent<Volume>();
                }
                if (_cachedGlobalVolume == null)
                {
                    _cachedGlobalVolume = FindAnyObjectByType<Volume>();
                }
            }
            if (_cachedGlobalVolume == null) return null;
            return _cachedGlobalVolume.sharedProfile != null ? _cachedGlobalVolume.sharedProfile : _cachedGlobalVolume.profile;
        }

        private static Transform FindChildByName(Transform root, string targetName)
        {
            if (root == null) return null;
            if (string.Equals(root.name, targetName, StringComparison.OrdinalIgnoreCase)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform hit = FindChildByName(root.GetChild(i), targetName);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
