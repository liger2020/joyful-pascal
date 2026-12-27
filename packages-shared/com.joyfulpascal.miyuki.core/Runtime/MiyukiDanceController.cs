using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public interface IMiyukiDanceAudioSource
    {
        bool IsMusicPlaying { get; }
        float EstimatedBpm { get; }
        float DanceTempoScale { get; }
        float BeatPulse01 { get; }
        float VocalBandEnergy01 { get; }
        int BeatCount { get; }
        IReadOnlyList<float> EqBands01 { get; }
        float MusicPlaybackTimeSeconds { get; }
        void EnsureDanceIdolTrackInPlaylist();
        bool SelectDanceIdolTrack(bool autoPlay, float startSeconds);
        bool PlayExternalDanceAudio(string audioPath, bool loop = true);
        void SeekMusicSeconds(float seconds);
    }

    /// <summary>
    /// Optional extension implemented by audio sources that provide per-routine 120 BPM built-in
    /// dance tracks, exact known-BPM metadata, and explicit pause detection for zero-drift beat lock.
    /// </summary>
    public interface IMiyukiBuiltInDanceSyncAudioSource
    {
        float ActiveTrackKnownBpm { get; }
        bool IsMusicExplicitlyPaused { get; }
        bool SelectDanceTrackForRoutine(string builtInRoutineId, bool autoPlay, float startSeconds);
        void ClearDanceTrackLoopOverride();
    }

    public enum DanceRoutineKind
    {
        BuiltIn = 0,
        ExternalVmd = 1,
        ExternalVrma = 2,
        CustomChoreography = 3
    }

    public sealed class ExternalDanceEntry
    {
        public string Id;
        public string DisplayName;
        public string MotionPath;
        public DanceRoutineKind Kind;
        public string PairedAudioPath;
        public string PairedCameraVmdPath;
    }

    [DisallowMultipleComponent]
    public class MiyukiDanceController : MonoBehaviour
    {
        public const string CozyPopGrooveId = "Dance_Cozy_Pop_Groove";
        public const string CrystalIdolStepId = "Dance_Crystal_Idol_Step";
        public const string MellowSwayId = "Dance_Mellow_Sway";
        public const float BuiltInDanceAuthoringBpm = 120.0f;
        public const float OverlayMaxRootDisplacementMeters = 0.06f;
        public const float DanceCrossFadeSeconds = 0.22f;
        public const float MaxAdaptiveCrossFadeSeconds = 0.38f;

        public static readonly string[] BuiltInRoutineIds =
        {
            CozyPopGrooveId,
            CrystalIdolStepId,
            MellowSwayId
        };

        [Header("Scene References")]
        [SerializeField] private MonoBehaviour bridge;
        [SerializeField] private MiyukiBackdropController backdropController;
        [SerializeField] private MiyukiCameraDirector cameraDirector;
        [SerializeField] private MonoBehaviour wardrobeController;
        [SerializeField] private MonoBehaviour activityController;

        private IMiyukiAvatarPoseHost _poseHost;
        private IMiyukiDanceWardrobeHost _wardrobeHost;
        private IMiyukiDanceActivityHost _activityHost;
        private MiyukiAvatarContext _context;

        private IMiyukiAvatarPoseHost PoseHost => _poseHost ??= bridge as IMiyukiAvatarPoseHost;
        private IMiyukiDanceWardrobeHost WardrobeHost => _wardrobeHost ??= wardrobeController as IMiyukiDanceWardrobeHost;
        private IMiyukiDanceActivityHost ActivityHost => _activityHost ??= activityController as IMiyukiDanceActivityHost;

        [Header("Dance State")]
        [SerializeField] private bool isDanceActive;
        [SerializeField] private string activeRoutineId = CrystalIdolStepId;
        [SerializeField] private DanceStageMode stageMode = DanceStageMode.CozyRoomOpenFloor;

        private IMiyukiDanceAudioSource _audioSource;
        private string _dancesFolderOverride;
        private readonly List<ExternalDanceEntry> _discoveredDances = new List<ExternalDanceEntry>();

        private DanceRoutineKind _activeKind = DanceRoutineKind.BuiltIn;
        private float _danceTimeSec;
        private float _fallbackBeatClockSec;
        private float _seatedGrooveClockSec;
        private float _seatedGrooveWeight;
        private bool _usingPairedAudio;
        private bool _forceOverlayRootClamp;

        private VmdMotionData _activeVmdData;
        private VmdMotionData _activeCameraVmdData;
        private VrmaMotionClip _activeVrmaClip;
        private Animator _cachedForwardAnimator;
        private Transform _cachedLeftUpperLeg;
        private Transform _cachedRightUpperLeg;
        private Transform _cachedHipsTransform;
        private ChoreographySequenceDto _activeChoreography;
        private int _activeChoreographyBeatIndex = -1;
        private string _lastChoreographyMoveId;
        private string _lastChoreographyClipName;
        private string _activeChoreographyExpression;

        private VmdEvaluatedPose _vmdPoseScratch = new VmdEvaluatedPose(true);
        private readonly Dictionary<HumanBodyBones, Quaternion> _vrmaRotScratch = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly Dictionary<string, float> _vrmaExprScratch = new Dictionary<string, float>(32, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _speechVisemeScratch = new Dictionary<string, float>(8, StringComparer.OrdinalIgnoreCase);
        private LookAtInput? _vrmaLookAt;

        private float _winkEnvelope;
        private int _lastWinkBeat = -1;
        private float _nextAutoBlinkTime = 2.4f;
        private float _autoBlinkElapsed = -1f;
        private float _currentVocalMouth;
        private bool _isLoadingExternal;
        private int _externalLoadGeneration;
        private CancellationTokenSource _externalLoadCts;
        private bool _isDestroyed;
        private string _activeExternalDisplayName = string.Empty;
        private readonly Dictionary<Transform, Quaternion> _danceBlendFromRots = new Dictionary<Transform, Quaternion>(64);
        private Vector3 _danceBlendFromHipsPos;
        private float _danceBlendElapsed = DanceCrossFadeSeconds;
        private float _danceBlendDuration = DanceCrossFadeSeconds;
        private bool _danceBlendDurationResolved;
        private bool _isDanceCrossFading;
        private bool _externalTimeDriveActive;
        private float _externalDriveTimeSec;
        private readonly DancePoseOneEuroFilter _dancePoseFilter = new DancePoseOneEuroFilter();
        private bool _hasAudioClockLock;
        private float _lastEvaluatedDanceTimeSec = -1f;
        private int _lastEvaluatedLoopIndex = -1;

        public bool Smooth60FpsFilterEnabled { get; set; } = true;
        public Task<bool> PendingExternalLoadTask { get; private set; }

        public event Action<bool> OnDanceModeChanged;
        public event Action<string> OnRoutineChanged;
        public event Action<IReadOnlyList<ExternalDanceEntry>> OnExternalDancesRefreshed;
        public event Action<int> OnChoreographyBeatChanged;

        public bool IsDanceActive => isDanceActive;
        public bool IsDanceCrossFading => _isDanceCrossFading;
        public float DanceCrossFadeProgress01 => _isDanceCrossFading
            ? Mathf.Clamp01(_danceBlendElapsed / Mathf.Max(0.01f, _danceBlendDuration))
            : 1f;
        public string ActiveRoutineId => activeRoutineId;
        public string ActiveDisplayName => _activeKind == DanceRoutineKind.BuiltIn
            ? GetBuiltInDisplayName(activeRoutineId)
            : (_activeKind == DanceRoutineKind.CustomChoreography && _activeChoreography != null && !string.IsNullOrWhiteSpace(_activeChoreography.title)
                ? _activeChoreography.title
                : (!string.IsNullOrEmpty(_activeExternalDisplayName) ? _activeExternalDisplayName : Path.GetFileNameWithoutExtension(activeRoutineId)));
        public DanceRoutineKind ActiveKind => _activeKind;
        public ChoreographySequenceDto ActiveChoreography => _activeChoreography;
        public int ActiveChoreographyBeatIndex => _activeChoreographyBeatIndex;
        public DanceStageMode ActiveStageMode => stageMode;
        public float DanceTimeSeconds => _danceTimeSec;
        public float TrackElapsedSeconds => _danceTimeSec;
        public float EffectiveBpm
        {
            get
            {
                if (_activeKind == DanceRoutineKind.CustomChoreography && _activeChoreography != null && _activeChoreography.bpm > 1f)
                {
                    return Mathf.Clamp(_activeChoreography.bpm, ChoreographySequenceSerializer.MinBpm, ChoreographySequenceSerializer.MaxBpm);
                }
                if (_audioSource is IMiyukiBuiltInDanceSyncAudioSource syncAudio && syncAudio.ActiveTrackKnownBpm > 10f)
                {
                    return Mathf.Clamp(syncAudio.ActiveTrackKnownBpm, 60f, 180f);
                }
                if (_audioSource != null && _audioSource.EstimatedBpm > 10f)
                {
                    return Mathf.Clamp(_audioSource.EstimatedBpm, 60f, 180f);
                }
                return BuiltInDanceAuthoringBpm;
            }
        }
        public float CurrentBeatFloat
        {
            get
            {
                // Built-in AIST++ routines are authored at exact 120.0 BPM, and _danceTimeSec is
                // already tempo-scaled/phase-locked into clip-time, so 2.0 beats/sec yields exact
                // audio-synced beats without double-multiplying ActiveTempoScale.
                if (_activeKind == DanceRoutineKind.BuiltIn)
                {
                    return Mathf.Max(0f, _danceTimeSec * (BuiltInDanceAuthoringBpm / 60f));
                }
                return Mathf.Max(0f, _danceTimeSec * (EffectiveBpm / 60f));
            }
        }
        public int CurrentBeatIndex => Mathf.FloorToInt(CurrentBeatFloat);
        public bool IsUsingPairedAudio => _usingPairedAudio;
        public bool IsLoadingExternal => _isLoadingExternal;
        public bool HasExternalCameraTrack => _activeCameraVmdData != null && _activeCameraVmdData.HasCameraTrack;
        public float SeatedGrooveWeight => _seatedGrooveWeight;
        public IReadOnlyList<ExternalDanceEntry> DiscoveredExternalDances => _discoveredDances;

        public float ActiveTempoScale
        {
            get
            {
                if (_activeKind != DanceRoutineKind.BuiltIn) return 1.0f;
                if (_audioSource is IMiyukiBuiltInDanceSyncAudioSource syncAudio &&
                    _audioSource.IsMusicPlaying &&
                    syncAudio.ActiveTrackKnownBpm > 10f)
                {
                    return Mathf.Clamp(syncAudio.ActiveTrackKnownBpm / BuiltInDanceAuthoringBpm, 0.55f, 1.50f);
                }
                if (_audioSource != null && _audioSource.IsMusicPlaying)
                {
                    return Mathf.Clamp(_audioSource.DanceTempoScale, 0.75f, 1.35f);
                }
                return 1.0f;
            }
        }

        // Dance mode always drives facial state (either from external morph/VRMA tracks or the procedural smile/blink/lip overlay).
        public bool ControlsFacialExpressions => isDanceActive;

        /// <summary>
        /// Copies Miyuki's current reference upper-body normalized rotations into <paramref name="dst"/>
        /// for Roadmap #18 (C7) Choreography Coach scoring across BuiltIn, VMD, VRMA, and CustomChoreography routines.
        /// Zero-allocation when <paramref name="dst"/> is pre-allocated by the caller.
        /// </summary>
        public bool TryCopyReferenceNormalizedRotations(Dictionary<HumanBodyBones, Quaternion> dst)
        {
            if (dst == null) return false;
            dst.Clear();

            if (PoseHost is IMiyukiReferencePoseSampler sampler && sampler.TryCopyReferenceUpperBodyRotations(dst))
            {
                return true;
            }

            if (_activeKind == DanceRoutineKind.ExternalVmd && _vmdPoseScratch.BoneLocalRotationsCharSpace != null &&
                _vmdPoseScratch.BoneLocalRotationsCharSpace.Count > 0)
            {
                for (int i = 0; i < ChoreographyCoachEvaluator.UpperBodyBones.Length; i++)
                {
                    HumanBodyBones boneId = ChoreographyCoachEvaluator.UpperBodyBones[i].Bone;
                    if (_vmdPoseScratch.BoneLocalRotationsCharSpace.TryGetValue(boneId, out Quaternion rot))
                    {
                        dst[boneId] = ChoreographyCoachEvaluator.SanitizeQuaternion(rot);
                    }
                }
                if (dst.Count > 0) return true;
            }

            if (_activeKind == DanceRoutineKind.ExternalVrma && _vrmaRotScratch.Count > 0)
            {
                for (int i = 0; i < ChoreographyCoachEvaluator.UpperBodyBones.Length; i++)
                {
                    HumanBodyBones boneId = ChoreographyCoachEvaluator.UpperBodyBones[i].Bone;
                    if (_vrmaRotScratch.TryGetValue(boneId, out Quaternion rot))
                    {
                        dst[boneId] = ChoreographyCoachEvaluator.SanitizeQuaternion(rot);
                    }
                }
                if (dst.Count > 0) return true;
            }

            ChoreographyCoachEvaluator.SampleBuiltInBeatReferencePose(activeRoutineId, CurrentBeatIndex, dst);
            return dst.Count > 0;
        }

        private void Awake()
        {
            ResolveReferences();
        }

        private void OnDestroy()
        {
            _isDestroyed = true;
            CancelPendingExternalLoad();
            DisposeActiveVrma();
        }

        public void ConfigureReferences(
            MonoBehaviour unityBridge,
            MiyukiBackdropController backdrop,
            MiyukiCameraDirector cameraDir,
            MonoBehaviour wardrobe,
            MonoBehaviour activity)
        {
            bridge = unityBridge;
            backdropController = backdrop;
            cameraDirector = cameraDir;
            wardrobeController = wardrobe;
            activityController = activity;
            _poseHost = unityBridge as IMiyukiAvatarPoseHost;
            _wardrobeHost = wardrobe as IMiyukiDanceWardrobeHost;
            _activityHost = activity as IMiyukiDanceActivityHost;
        }

        public void BindAudioSource(IMiyukiDanceAudioSource audioSource)
        {
            _audioSource = audioSource;
        }

        public void SetDancesFolderOverride(string folderPath)
        {
            _dancesFolderOverride = folderPath;
            RefreshExternalDances();
        }

        public string GetDancesFolderPath()
        {
            if (!string.IsNullOrWhiteSpace(_dancesFolderOverride))
            {
                return _dancesFolderOverride;
            }
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = Application.persistentDataPath;
            }
            return Path.Combine(localAppData, "JoyfulPascal", "MiyukiDesktop", "dances");
        }

        public IReadOnlyList<ExternalDanceEntry> RefreshExternalDances()
        {
            _discoveredDances.Clear();
            string dir = GetDancesFolderPath();
            try
            {
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string[] files = Directory.GetFiles(dir);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                var audioByStem = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var camByStem = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string ext = Path.GetExtension(f);
                    string stem = Path.GetFileNameWithoutExtension(f);
                    if (string.Equals(ext, ".ogg", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ext, ".mp3", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!audioByStem.ContainsKey(stem)) audioByStem[stem] = f;
                    }
                    else if (string.Equals(ext, ".vmd", StringComparison.OrdinalIgnoreCase))
                    {
                        if (stem.EndsWith("_cam", StringComparison.OrdinalIgnoreCase))
                        {
                            camByStem[stem.Substring(0, stem.Length - 4)] = f;
                        }
                        else if (stem.EndsWith("_camera", StringComparison.OrdinalIgnoreCase))
                        {
                            camByStem[stem.Substring(0, stem.Length - 7)] = f;
                        }
                    }
                }

                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string ext = Path.GetExtension(f);
                    string fileName = Path.GetFileName(f);
                    string stem = Path.GetFileNameWithoutExtension(f);
                    bool isChoreo = fileName.EndsWith(".choreo.json", StringComparison.OrdinalIgnoreCase);
                    bool isVrma = string.Equals(ext, ".vrma", StringComparison.OrdinalIgnoreCase);
                    bool isVmd = string.Equals(ext, ".vmd", StringComparison.OrdinalIgnoreCase) &&
                                 !stem.EndsWith("_cam", StringComparison.OrdinalIgnoreCase) &&
                                 !stem.EndsWith("_camera", StringComparison.OrdinalIgnoreCase);
                    if (!isChoreo && !isVrma && !isVmd) continue;

                    if (isChoreo)
                    {
                        stem = fileName.Substring(0, fileName.Length - ".choreo.json".Length);
                    }

                    audioByStem.TryGetValue(stem, out string pairedAudio);
                    camByStem.TryGetValue(stem, out string pairedCam);

                    _discoveredDances.Add(new ExternalDanceEntry
                    {
                        Id = f,
                        DisplayName = BeautifyTitle(stem),
                        MotionPath = f,
                        Kind = isChoreo
                            ? DanceRoutineKind.CustomChoreography
                            : (isVrma ? DanceRoutineKind.ExternalVrma : DanceRoutineKind.ExternalVmd),
                        PairedAudioPath = pairedAudio,
                        PairedCameraVmdPath = pairedCam
                    });
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                Debug.LogWarning($"[MiyukiDanceController] Restricted access enumerating external dances: {ex.Message}");
            }
            catch (IOException ex)
            {
                Debug.LogWarning($"[MiyukiDanceController] I/O error enumerating external dances: {ex.Message}");
            }

            OnExternalDancesRefreshed?.Invoke(_discoveredDances);
            return _discoveredDances;
        }

        public void EnterDanceMode(string routineId = null, DanceStageMode? stageOverride = null, bool autoPlayMusic = true)
        {
            ResolveReferences();
            _context?.NotifyInteractivePlayBlocked();
            bool wasActive = isDanceActive;
            var poseHost = PoseHost;
            if (poseHost != null && !poseHost.IsSeatedMode && !wasActive)
            {
                poseHost.EvaluateClipPoseImmediate("Idle", 0f);
            }
            poseHost?.ResetOverlayFootPlantState();
            ResetMotionSmoothingState();
            BeginLiveDanceCrossFade();

            if (stageOverride.HasValue)
            {
                stageMode = stageOverride.Value;
            }

            if (!string.IsNullOrWhiteSpace(routineId))
            {
                SelectBuiltInOrDiscoveredRoutine(routineId, autoPlayMusic);
            }
            else if (string.IsNullOrWhiteSpace(activeRoutineId))
            {
                SelectBuiltInRoutine(CrystalIdolStepId, autoPlayMusic);
            }
            else if (_activeKind == DanceRoutineKind.BuiltIn && autoPlayMusic)
            {
                StartBuiltInDanceTrackIfNeeded();
            }

            ApplyDanceModeEntered(wasActive);
        }

        public async Task<bool> EnterDanceModeAsync(string routineId = null, DanceStageMode? stageOverride = null, bool autoPlayMusic = true)
        {
            ResolveReferences();
            if (!string.IsNullOrWhiteSpace(routineId) &&
                File.Exists(routineId) &&
                string.Equals(Path.GetExtension(routineId), ".vrma", StringComparison.OrdinalIgnoreCase))
            {
                if (stageOverride.HasValue)
                {
                    stageMode = stageOverride.Value;
                }

                bool loaded = await LoadExternalDanceFileAsync(routineId, enterDanceIfInactive: true);
                if (!loaded || _isDestroyed || this == null) return false;
                if (!autoPlayMusic && _audioSource != null)
                {
                    _usingPairedAudio = false;
                }
                return true;
            }

            EnterDanceMode(routineId, stageOverride, autoPlayMusic);
            return isDanceActive;
        }

        private void ApplyDanceModeEntered(bool wasActive)
        {
            if (cameraDirector != null)
            {
                cameraDirector.SetDanceMode(true, immediate: !Application.isPlaying);
            }
            isDanceActive = true;
            _danceTimeSec = 0f;
            _winkEnvelope = 0f;
            _lastWinkBeat = -1;

            ActivityHost?.SetDanceModeActive(true);
            var poseHost = PoseHost;
            if (poseHost != null)
            {
                poseHost.SetSeatedMode(false);
                poseHost.SetAsmrEyeGaze(0f, 0f);
                poseHost.SetSeatedDrapeWeights(0f, 0f);
            }
            if (backdropController != null)
            {
                backdropController.SetDanceStage(true, stageMode);
            }
            WardrobeHost?.NotifyDanceModeChanged(true, stageMode == DanceStageMode.CrystalHoloStage);

            if (!wasActive)
            {
                OnDanceModeChanged?.Invoke(true);
            }
        }

        public void ExitDanceMode()
        {
            if (!isDanceActive) return;
            ResolveReferences();
            CancelPendingExternalLoad();
            isDanceActive = false;
            _usingPairedAudio = false;
            (_audioSource as IMiyukiBuiltInDanceSyncAudioSource)?.ClearDanceTrackLoopOverride();
            _externalTimeDriveActive = false;
            _externalDriveTimeSec = 0f;
            _activeChoreographyBeatIndex = -1;
            _lastChoreographyMoveId = null;
            _lastChoreographyClipName = null;
            _activeChoreographyExpression = null;
            ResetMotionSmoothingState();
            CancelDanceCrossFade();

            var poseHost = PoseHost;
            if (poseHost != null)
            {
                poseHost.ResetOverlayFootPlantState();
                poseHost.ClearDanceFacialOverrides();
                poseHost.SyncSeatedStateToActivePresetPublic();
                if (!poseHost.IsSeatedMode)
                {
                    poseHost.EvaluateClipPoseImmediate("Idle", 0f);
                }
            }
            WardrobeHost?.NotifyDanceModeChanged(false, false);
            if (backdropController != null)
            {
                backdropController.SetDanceStage(false, stageMode);
            }
            if (cameraDirector != null)
            {
                cameraDirector.SetDanceMode(false, immediate: !Application.isPlaying);
            }
            ActivityHost?.SetDanceModeActive(false);

            OnDanceModeChanged?.Invoke(false);
        }

        public void ToggleDanceMode()
        {
            if (isDanceActive) ExitDanceMode();
            else EnterDanceMode(activeRoutineId, stageMode, autoPlayMusic: true);
        }

        public void SetStageMode(DanceStageMode mode)
        {
            stageMode = mode;
            if (isDanceActive)
            {
                backdropController?.SetDanceStage(true, stageMode);
                WardrobeHost?.NotifyDanceModeChanged(true, stageMode == DanceStageMode.CrystalHoloStage);
            }
        }

        public void ToggleStageMode()
        {
            SetStageMode(stageMode == DanceStageMode.CozyRoomOpenFloor
                ? DanceStageMode.CrystalHoloStage
                : DanceStageMode.CozyRoomOpenFloor);
        }

        public void PlayCustomChoreography(ChoreographySequenceDto sequence, bool autoPlayMusic = true)
        {
            ResolveReferences();
            ChoreographySequenceDto sanitized = ChoreographySequenceSerializer.Sanitize(sequence);
            bool wasActive = isDanceActive;
            var poseHost = PoseHost;
            if (poseHost != null && !poseHost.IsSeatedMode && !wasActive)
            {
                poseHost.EvaluateClipPoseImmediate("Idle", 0f);
            }
            poseHost?.ResetOverlayFootPlantState();
            ResetMotionSmoothingState();
            BeginLiveDanceCrossFade();

            CancelPendingExternalLoad();
            DisposeActiveVrma();
            _activeVmdData = null;
            _activeCameraVmdData = null;

            _activeChoreography = sanitized;
            _activeChoreographyBeatIndex = 0;
            _lastChoreographyMoveId = null;
            _lastChoreographyClipName = null;
            _activeChoreographyExpression = sanitized.slots.Count > 0 ? sanitized.slots[0].expression : "happy";
            _activeKind = DanceRoutineKind.CustomChoreography;
            _activeExternalDisplayName = sanitized.title;
            activeRoutineId = string.IsNullOrWhiteSpace(sanitized.id) ? sanitized.title : sanitized.id;
            stageMode = string.Equals(sanitized.stageMode, "CrystalHoloStage", StringComparison.OrdinalIgnoreCase)
                ? DanceStageMode.CrystalHoloStage
                : DanceStageMode.CozyRoomOpenFloor;
            _danceTimeSec = 0f;
            _usingPairedAudio = false;

            if (autoPlayMusic)
            {
                StartBuiltInDanceTrackIfNeeded();
            }

            ApplyDanceModeEntered(wasActive);
            OnRoutineChanged?.Invoke(activeRoutineId);
            OnChoreographyBeatChanged?.Invoke(0);
        }

        public bool LoadCustomChoreographyFile(string path, bool enterDanceIfInactive = true)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            string json;
            try
            {
                json = File.ReadAllText(path, System.Text.Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning($"[MiyukiDanceController] Could not read choreography '{path}': {ex.Message}");
                return false;
            }

            if (!ChoreographySequenceSerializer.TryFromJson(json, out ChoreographySequenceDto dto, out _))
            {
                return false;
            }

            if (enterDanceIfInactive)
            {
                PlayCustomChoreography(dto, autoPlayMusic: true);
                return true;
            }

            CancelPendingExternalLoad();
            ResetMotionSmoothingState();
            PoseHost?.ResetOverlayFootPlantState();
            if (isDanceActive)
            {
                BeginLiveDanceCrossFade();
            }
            DisposeActiveVrma();
            _activeVmdData = null;
            _activeCameraVmdData = null;

            _activeChoreography = dto;
            _activeChoreographyBeatIndex = 0;
            _lastChoreographyMoveId = null;
            _lastChoreographyClipName = null;
            _activeChoreographyExpression = dto.slots.Count > 0 ? dto.slots[0].expression : "happy";
            _activeKind = DanceRoutineKind.CustomChoreography;
            _activeExternalDisplayName = dto.title;
            activeRoutineId = string.IsNullOrWhiteSpace(dto.id) ? dto.title : dto.id;
            stageMode = string.Equals(dto.stageMode, "CrystalHoloStage", StringComparison.OrdinalIgnoreCase)
                ? DanceStageMode.CrystalHoloStage
                : DanceStageMode.CozyRoomOpenFloor;
            _danceTimeSec = 0f;
            _usingPairedAudio = false;

            if (isDanceActive)
            {
                backdropController?.SetDanceStage(true, stageMode);
                WardrobeHost?.NotifyDanceModeChanged(true, stageMode == DanceStageMode.CrystalHoloStage);
            }
            OnRoutineChanged?.Invoke(activeRoutineId);
            OnChoreographyBeatChanged?.Invoke(0);
            return true;
        }

        public void SelectBuiltInRoutine(string routineId, bool autoPlayMusic = true)
        {
            CancelPendingExternalLoad();
            string normalized = NormalizeBuiltInId(routineId);
            ResetMotionSmoothingState();
            PoseHost?.ResetOverlayFootPlantState();
            if (isDanceActive && (!string.Equals(activeRoutineId, normalized, StringComparison.OrdinalIgnoreCase)
                || _activeKind != DanceRoutineKind.BuiltIn
                || _danceTimeSec > 0.25f))
            {
                BeginLiveDanceCrossFade();
            }
            DisposeActiveVrma();
            _activeVmdData = null;
            _activeCameraVmdData = null;
            _activeChoreography = null;
            _activeChoreographyBeatIndex = -1;
            _lastChoreographyMoveId = null;
            _lastChoreographyClipName = null;
            _activeChoreographyExpression = null;
            _activeKind = DanceRoutineKind.BuiltIn;
            _activeExternalDisplayName = string.Empty;
            activeRoutineId = normalized;
            _danceTimeSec = 0f;
            _usingPairedAudio = false;

            if (autoPlayMusic)
            {
                StartBuiltInDanceTrackIfNeeded();
            }

            OnRoutineChanged?.Invoke(activeRoutineId);
        }

        public bool LoadExternalVmdFromBytes(string displayName, byte[] motionBytes, byte[] cameraBytes = null, string pairedAudioPath = null, bool autoPlay = true)
        {
            if (motionBytes == null || motionBytes.Length == 0) return false;
            VmdMotionData data;
            try
            {
                data = VmdMotionParser.Parse(motionBytes);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiDanceController] Failed to parse VMD motion '{displayName}': {ex.Message}");
                return false;
            }
            if (data == null || (data.BoneTracks.Count == 0 && data.MorphTracks.Count == 0))
            {
                return false;
            }

            CancelPendingExternalLoad();
            ResetMotionSmoothingState();
            PoseHost?.ResetOverlayFootPlantState();
            if (isDanceActive)
            {
                BeginLiveDanceCrossFade();
            }
            DisposeActiveVrma();
            _activeVmdData = data;
            _activeChoreography = null;
            _activeChoreographyBeatIndex = -1;
            _lastChoreographyMoveId = null;
            _lastChoreographyClipName = null;
            _activeChoreographyExpression = null;
            if (cameraBytes != null && cameraBytes.Length > 0)
            {
                try
                {
                    _activeCameraVmdData = VmdMotionParser.Parse(cameraBytes);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[MiyukiDanceController] Ignoring invalid camera VMD track: {ex.Message}");
                    _activeCameraVmdData = data.HasCameraTrack ? data : null;
                }
            }
            else
            {
                _activeCameraVmdData = data.HasCameraTrack ? data : null;
            }

            _activeKind = DanceRoutineKind.ExternalVmd;
            _activeExternalDisplayName = string.IsNullOrWhiteSpace(displayName) ? "Custom MMD Dance" : displayName.Trim();
            activeRoutineId = _activeExternalDisplayName;
            _danceTimeSec = 0f;

            StartPairedAudioIfAvailable(pairedAudioPath, autoPlay);
            OnRoutineChanged?.Invoke(activeRoutineId);
            return true;
        }

        public bool LoadExternalVmdFile(string filePath, bool autoPlay = true)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;
            byte[] bytes = File.ReadAllBytes(filePath);
            DiscoverCompanionFiles(filePath, out string pairedAudio, out string pairedCam);
            byte[] camBytes = !string.IsNullOrEmpty(pairedCam) && File.Exists(pairedCam) ? File.ReadAllBytes(pairedCam) : null;
            return LoadExternalVmdFromBytes(BeautifyTitle(Path.GetFileNameWithoutExtension(filePath)), bytes, camBytes, pairedAudio, autoPlay);
        }

        public async Task<bool> LoadExternalDanceFileAsync(
            string filePath,
            bool enterDanceIfInactive = true,
            CancellationToken externalToken = default)
        {
            if (_isDestroyed || this == null) return false;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;
            string ext = Path.GetExtension(filePath);
            DiscoverCompanionFiles(filePath, out string pairedAudio, out string pairedCam);

            if (string.Equals(ext, ".vmd", StringComparison.OrdinalIgnoreCase))
            {
                bool ok = LoadExternalVmdFile(filePath, autoPlay: true);
                if (ok && enterDanceIfInactive && !isDanceActive)
                {
                    EnterDanceMode(null, stageMode, autoPlayMusic: false);
                }
                return ok;
            }

            if (string.Equals(ext, ".vrma", StringComparison.OrdinalIgnoreCase))
            {
                CancelPendingExternalLoad();
                int requestGen = _externalLoadGeneration;
                _externalLoadCts = externalToken.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(externalToken)
                    : new CancellationTokenSource();
                CancellationToken ct = _externalLoadCts.Token;

                _isLoadingExternal = true;
                VrmaMotionClip clip = null;
                try
                {
                    clip = await VrmaMotionLoader.LoadAsync(filePath, ct);
                    if (clip == null) return false;
                    if (_isDestroyed || this == null || ct.IsCancellationRequested || requestGen != _externalLoadGeneration)
                    {
                        clip.Dispose();
                        clip = null;
                        return false;
                    }

                    VmdMotionData camData = null;
                    if (!string.IsNullOrEmpty(pairedCam) && File.Exists(pairedCam))
                    {
                        try
                        {
                            camData = VmdMotionParser.ParseFile(pairedCam);
                        }
                        catch (Exception camEx)
                        {
                            Debug.LogWarning($"[MiyukiDanceController] Ignoring malformed paired camera VMD '{pairedCam}': {camEx.Message}");
                        }
                    }

                    ResetMotionSmoothingState();
                    PoseHost?.ResetOverlayFootPlantState();
                    if (isDanceActive)
                    {
                        BeginLiveDanceCrossFade(allowInEditMode: true);
                    }
                    DisposeActiveVrma();
                    _activeVmdData = null;
                    _activeCameraVmdData = camData;
                    _activeVrmaClip = clip;
                    clip = null;
                    _activeChoreography = null;
                    _activeChoreographyBeatIndex = -1;
                    _lastChoreographyMoveId = null;
                    _lastChoreographyClipName = null;
                    _activeChoreographyExpression = null;
                    _activeKind = DanceRoutineKind.ExternalVrma;
                    _activeExternalDisplayName = BeautifyTitle(Path.GetFileNameWithoutExtension(filePath));
                    activeRoutineId = filePath;
                    _danceTimeSec = 0f;

                    StartPairedAudioIfAvailable(pairedAudio, autoPlay: true);
                    OnRoutineChanged?.Invoke(activeRoutineId);

                    if (enterDanceIfInactive && !isDanceActive)
                    {
                        EnterDanceMode(null, stageMode, autoPlayMusic: false);
                    }
                    return true;
                }
                catch (OperationCanceledException)
                {
                    clip?.Dispose();
                    return false;
                }
                catch (Exception ex)
                {
                    clip?.Dispose();
                    Debug.LogWarning($"[MiyukiDanceController] Failed loading VRMA '{filePath}': {ex.Message}");
                    return false;
                }
                finally
                {
                    if (requestGen == _externalLoadGeneration)
                    {
                        _isLoadingExternal = false;
                    }
                }
            }

            return false;
        }

        private void CancelPendingExternalLoad()
        {
            _externalLoadGeneration++;
            if (_externalLoadCts != null)
            {
                try
                {
                    _externalLoadCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // CTS may already be disposed during teardown.
                }
                _externalLoadCts.Dispose();
                _externalLoadCts = null;
            }
            _isLoadingExternal = false;
        }

        public static bool IsBuiltInRoutineId(string routineId)
        {
            if (string.IsNullOrWhiteSpace(routineId)) return false;
            string t = routineId.Trim();
            return string.Equals(t, CozyPopGrooveId, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(t, CrystalIdolStepId, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(t, MellowSwayId, StringComparison.OrdinalIgnoreCase);
        }

        public void SetExternalTimeDrive(bool enabled, float timeSeconds = 0f)
        {
            _externalTimeDriveActive = enabled;
            _hasAudioClockLock = false;
            if (enabled)
            {
                _externalDriveTimeSec = (!float.IsNaN(timeSeconds) && !float.IsInfinity(timeSeconds))
                    ? Mathf.Max(0f, timeSeconds)
                    : 0f;
                _danceTimeSec = _externalDriveTimeSec;
            }
        }

        public void SeekBoundAudioSeconds(float seconds)
        {
            float safeSec = (!float.IsNaN(seconds) && !float.IsInfinity(seconds)) ? Mathf.Max(0f, seconds) : 0f;
            _danceTimeSec = safeSec;
            ResetMotionSmoothingState();
            PoseHost?.ResetOverlayFootPlantState();
            if (_audioSource == null) return;
            _audioSource.SeekMusicSeconds(safeSec);
        }

        public void NotifyExternalLoopWrap(float loopStartSeconds)
        {
            float safeStart = (!float.IsNaN(loopStartSeconds) && !float.IsInfinity(loopStartSeconds))
                ? Mathf.Max(0f, loopStartSeconds)
                : 0f;
            ResetMotionSmoothingState();
            PoseHost?.ResetOverlayFootPlantState();
            BeginLiveDanceCrossFade(allowInEditMode: false);
            _externalDriveTimeSec = safeStart;
            _danceTimeSec = safeStart;
            _audioSource?.SeekMusicSeconds(safeStart);
        }

        public void SetForceOverlayRootClampForTesting(bool forceClamp)
        {
            _forceOverlayRootClamp = forceClamp;
        }

        private void ResetMotionSmoothingState()
        {
            _dancePoseFilter.Reset();
            _hasAudioClockLock = false;
            _lastEvaluatedDanceTimeSec = -1f;
            _lastEvaluatedLoopIndex = -1;
        }

        private void AdvanceSmoothAudioSyncedClock(float safeDt, float targetAudioTimeSec, float expectedRate = 1.0f)
        {
            float audioTime = Mathf.Max(0f, targetAudioTimeSec);
            float safeRate = Mathf.Clamp(expectedRate, 0.25f, 2.0f);
            if (!_hasAudioClockLock || safeDt <= 1e-5f)
            {
                _danceTimeSec = audioTime;
                _hasAudioClockLock = true;
                return;
            }

            float predicted = _danceTimeSec + safeDt * safeRate;
            float err = audioTime - predicted;
            if (Mathf.Abs(err) > 0.12f)
            {
                // Snap cleanly on seek or loop wrap (with cross-fade if audio wrapped on a non-harmonic boundary)
                _danceTimeSec = audioTime;
                _dancePoseFilter.Reset();
                _lastEvaluatedLoopIndex = -1;
                PoseHost?.ResetOverlayFootPlantState();
                return;
            }

            // Soft phase-locked loop eliminates 21ms audio DSP buffer quantization steps at 60+ fps
            // while guaranteeing strictly monotonic forward motion locked to the music beat grid.
            float pllAlpha = 1f - Mathf.Exp(-safeDt * 12f);
            float candidate = predicted + err * pllAlpha;
            float minStep = _danceTimeSec + safeDt * safeRate * 0.25f;
            float maxStep = _danceTimeSec + safeDt * safeRate * 1.75f;
            _danceTimeSec = Mathf.Max(0f, Mathf.Clamp(candidate, minStep, maxStep));
        }

        public void StepDancePose(float dt)
        {
            var poseHost = PoseHost;
            if (!isDanceActive || poseHost == null) return;

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            float beatPulse = SampleAudioBeat(safeDt, out float vocalEnergy, out int beatCount, out IReadOnlyList<float> eqBands);
            var syncAudio = _audioSource as IMiyukiBuiltInDanceSyncAudioSource;

            if (_externalTimeDriveActive)
            {
                _danceTimeSec = _externalDriveTimeSec;
                _hasAudioClockLock = false;
            }
            else if (_usingPairedAudio && _audioSource != null && _audioSource.IsMusicPlaying)
            {
                AdvanceSmoothAudioSyncedClock(safeDt, _audioSource.MusicPlaybackTimeSeconds, expectedRate: 1.0f);
            }
            else if (_activeKind == DanceRoutineKind.BuiltIn &&
                     _audioSource != null &&
                     _audioSource.IsMusicPlaying &&
                     syncAudio != null &&
                     syncAudio.ActiveTrackKnownBpm > 10f)
            {
                // Sample-accurate phase lock for built-in 120 BPM routines against bundled music tracks
                // (1:1 exact lock on the 3 dedicated 120 BPM dance tracks; exact beat ratio on 75/90 BPM study tracks).
                float rateScale = Mathf.Clamp(syncAudio.ActiveTrackKnownBpm / BuiltInDanceAuthoringBpm, 0.55f, 1.50f);
                AdvanceSmoothAudioSyncedClock(safeDt, _audioSource.MusicPlaybackTimeSeconds * rateScale, expectedRate: rateScale);
            }
            else if (syncAudio != null && syncAudio.IsMusicExplicitlyPaused)
            {
                // Hold dance pose cleanly when user pauses music so beat phase stays locked on unpause.
                _hasAudioClockLock = false;
            }
            else
            {
                _hasAudioClockLock = false;
                _danceTimeSec += safeDt * ActiveTempoScale;
            }

            bool willBlend = _isDanceCrossFading && _danceBlendFromRots.Count > 0;
            EvaluateCurrentMotionPose(safeDt, applyPostAdjustments: !willBlend);
            if (_isDanceCrossFading && _danceBlendFromRots.Count > 0)
            {
                ApplyLiveDanceCrossFade(safeDt);
            }
            StepDanceFacialAndLipMotion(safeDt, beatPulse, beatCount, vocalEnergy);
            backdropController?.SetDanceAudioVisuals(beatPulse, eqBands);
            if (cameraDirector != null)
            {
                Vector3? dancerFwd = TryComputeDancerWorldForward();
                cameraDirector.StepDanceCamera(safeDt, _danceTimeSec, beatPulse, poseHost.GetHipsWorldPosition(), _activeCameraVmdData, dancerFwd);
            }
        }

        private Vector3? TryComputeDancerWorldForward()
        {
            Animator anim = _context?.Animator;
            if (anim != _cachedForwardAnimator)
            {
                _cachedForwardAnimator = anim;
                if (anim != null && anim.isHuman)
                {
                    _cachedLeftUpperLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    _cachedRightUpperLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    _cachedHipsTransform = anim.GetBoneTransform(HumanBodyBones.Hips);
                }
                else
                {
                    _cachedLeftUpperLeg = null;
                    _cachedRightUpperLeg = null;
                    _cachedHipsTransform = _context?.PoseCompositor?.HipsBone;
                }
            }

            if (_cachedLeftUpperLeg != null && _cachedRightUpperLeg != null)
            {
                Vector3 right = _cachedRightUpperLeg.position - _cachedLeftUpperLeg.position;
                right.y = 0f;
                if (right.sqrMagnitude > 1e-5f)
                {
                    Vector3 fwd = Vector3.Cross(right, Vector3.up);
                    if (fwd.sqrMagnitude > 1e-5f) return fwd.normalized;
                }
            }
            Transform hips = _cachedHipsTransform != null ? _cachedHipsTransform : _context?.PoseCompositor?.HipsBone;
            return hips != null ? hips.forward : (Vector3?)null;
        }

        public void ApplySeatedMusicGrooveOverlay(float dt)
        {
            var poseHost = PoseHost;
            if (isDanceActive || poseHost == null) return;

            bool allowGroove = poseHost.IsSeatedMode && _audioSource != null && _audioSource.IsMusicPlaying;
            if (allowGroove && ActivityHost != null && ActivityHost.BlocksSeatedMusicGroove)
            {
                allowGroove = false;
            }

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            float goal = allowGroove ? 1f : 0f;
            float speed = allowGroove ? 3.5f : 5.5f;
            _seatedGrooveWeight = Mathf.MoveTowards(_seatedGrooveWeight, goal, safeDt * speed);
            if (_seatedGrooveWeight <= 0.002f) return;

            _seatedGrooveClockSec += safeDt;
            float bpm = _audioSource != null ? Mathf.Clamp(_audioSource.EstimatedBpm, 60f, 180f) : 90f;
            float beatHz = bpm / 60f;
            float pulse = _audioSource != null ? _audioSource.BeatPulse01 : 0f;
            float t = _seatedGrooveClockSec;

            float headNodDeg = (Mathf.Sin(t * beatHz * Mathf.PI * 2f) * 1.15f + pulse * 0.35f) * _seatedGrooveWeight;
            float headTiltDeg = Mathf.Sin(t * beatHz * Mathf.PI) * 1.10f * _seatedGrooveWeight;
            float chestSwayYaw = Mathf.Sin(t * beatHz * Mathf.PI) * 0.85f * _seatedGrooveWeight;
            float chestSwayRoll = Mathf.Sin(t * beatHz * Mathf.PI) * 0.65f * _seatedGrooveWeight;
            float shoulderBob = Mathf.Sin(t * beatHz * Mathf.PI * 2f) * 0.75f * _seatedGrooveWeight;

            // Clamped strictly within +/-1.5 deg for gentle seated desk music groove
            headNodDeg = Mathf.Clamp(headNodDeg, -1.5f, 1.5f);
            headTiltDeg = Mathf.Clamp(headTiltDeg, -1.5f, 1.5f);
            shoulderBob = Mathf.Clamp(shoulderBob, -1.2f, 1.2f);

            poseHost.ApplyCharacterSpaceAdditiveDelta(HumanBodyBones.UpperChest, shoulderBob * 0.35f, chestSwayYaw, chestSwayRoll);
            poseHost.ApplyCharacterSpaceAdditiveDelta(HumanBodyBones.LeftShoulder, shoulderBob, 0f, -shoulderBob * 0.4f);
            poseHost.ApplyCharacterSpaceAdditiveDelta(HumanBodyBones.RightShoulder, shoulderBob, 0f, shoulderBob * 0.4f);
            poseHost.ApplyCharacterSpaceAdditiveDelta(HumanBodyBones.Head, headNodDeg, 0f, headTiltDeg);
        }

        public void PreviewDanceAtTime(
            string routineId,
            float timeSeconds,
            DanceStageMode stage = DanceStageMode.CozyRoomOpenFloor,
            bool dynamicMvCam = false,
            int mvShotIndex = 0)
        {
            ResolveReferences();
            CancelDanceCrossFade();
            ResetMotionSmoothingState();
            stageMode = stage;
            if (!string.IsNullOrWhiteSpace(routineId) &&
                _activeKind == DanceRoutineKind.BuiltIn)
            {
                activeRoutineId = NormalizeBuiltInId(routineId);
            }
            if (cameraDirector != null)
            {
                cameraDirector.SetDynamicMvCamera(dynamicMvCam);
                cameraDirector.SetDanceMode(true, immediate: true);
            }
            isDanceActive = true;
            _danceTimeSec = Mathf.Max(0f, timeSeconds);
            // Reset transient auto-blink/wink timers so deterministic previews always show crisp open eyes
            _autoBlinkElapsed = -1f;
            _nextAutoBlinkTime = _danceTimeSec + 3.1f;
            _winkEnvelope = 0f;
            _lastWinkBeat = -1;

            ActivityHost?.SetDanceModeActive(true);
            var poseHost = PoseHost;
            if (poseHost != null)
            {
                poseHost.SetSeatedMode(false);
                poseHost.SetAsmrEyeGaze(0f, 0f);
                poseHost.SetSeatedDrapeWeights(0f, 0f);
                poseHost.ResetOverlayFootPlantState();
                poseHost.RestoreRestPosesPublic();
                EvaluateCurrentMotionPose(0f);
                StepDanceFacialAndLipMotion(0.016f, 0.55f, 1, 0.28f);
                poseHost.SettleSpringBonesForPreviewPublic();
            }

            backdropController?.SetDanceStage(true, stageMode);
            backdropController?.SetDanceAudioVisuals(0.75f, null);
            WardrobeHost?.NotifyDanceModeChanged(true, stageMode == DanceStageMode.CrystalHoloStage);

            if (cameraDirector != null && dynamicMvCam)
            {
                cameraDirector.PreviewMvShot(mvShotIndex, 0.5f, poseHost != null ? poseHost.GetHipsWorldPosition() : Vector3.zero);
            }
        }

        public void EvaluateDanceFrameAtTime(float elapsedSec)
        {
            ResolveReferences();
            CancelDanceCrossFade();
            ResetMotionSmoothingState();
            float safeTime = (!float.IsNaN(elapsedSec) && !float.IsInfinity(elapsedSec))
                ? Mathf.Max(0f, elapsedSec)
                : 0f;

            if (safeTime < _danceTimeSec - 0.05f)
            {
                _autoBlinkElapsed = -1f;
                _nextAutoBlinkTime = safeTime + 3.1f;
                _winkEnvelope = 0f;
                _lastWinkBeat = -1;
            }

            _danceTimeSec = safeTime;
            float bpm = EffectiveBpm;
            float beatFloat = Mathf.Max(0f, _danceTimeSec * (bpm / 60f) * ActiveTempoScale);
            float beatPhase = Mathf.Repeat(beatFloat, 1.0f);
            float beatPulse = Mathf.Exp(-beatPhase * 5.2f);
            int beatCount = Mathf.FloorToInt(beatFloat);

            var poseHost = PoseHost;
            if (poseHost != null)
            {
                poseHost.RestoreRestPosesPublic();
                EvaluateCurrentMotionPose(stepDt: 0f, applyPostAdjustments: true);
                StepDanceFacialAndLipMotion(0.016f, beatPulse, beatCount, vocalEnergy: 0f);
            }
            backdropController?.SetDanceAudioVisuals(beatPulse, _audioSource?.EqBands01);
        }

        private void BeginLiveDanceCrossFade(bool allowInEditMode = false)
        {
            var poseHost = PoseHost;
            if ((!Application.isPlaying && !allowInEditMode) || poseHost == null) return;
            if (poseHost.CaptureCurrentDancePoseSnapshot(_danceBlendFromRots, out _danceBlendFromHipsPos))
            {
                _danceBlendElapsed = 0f;
                _danceBlendDuration = DanceCrossFadeSeconds;
                _danceBlendDurationResolved = false;
                _isDanceCrossFading = true;
            }
        }

        private void CancelDanceCrossFade()
        {
            _isDanceCrossFading = false;
            _danceBlendElapsed = DanceCrossFadeSeconds;
            _danceBlendDuration = DanceCrossFadeSeconds;
            _danceBlendDurationResolved = true;
            _danceBlendFromRots.Clear();
        }

        private void ApplyLiveDanceCrossFade(float safeDt)
        {
            var poseHost = PoseHost;
            if (!_isDanceCrossFading || poseHost == null || _danceBlendFromRots.Count == 0) return;
            if (!_danceBlendDurationResolved)
            {
                float maxGapDeg = 0f;
                foreach (var kvp in _danceBlendFromRots)
                {
                    if (kvp.Key == null) continue;
                    float gap = Quaternion.Angle(kvp.Value, kvp.Key.localRotation);
                    if (gap > maxGapDeg) maxGapDeg = gap;
                }
                // Adaptive pose-distance crossfade: preserves 0.22s on mild switches while stretching
                // large expressive dance transitions up to 0.38s so peak angular speed stays smooth (<~5 deg/frame @ 60Hz).
                float adaptiveSec = (maxGapDeg * 1.31f) / 290f;
                _danceBlendDuration = Mathf.Clamp(adaptiveSec, DanceCrossFadeSeconds, MaxAdaptiveCrossFadeSeconds);
                _danceBlendDurationResolved = true;
            }
            _danceBlendElapsed += safeDt;
            float u = Mathf.Clamp01(_danceBlendElapsed / Mathf.Max(0.01f, _danceBlendDuration));
            bool clampOverlay = _forceOverlayRootClamp || poseHost.IsDesktopOverlayMode;
            poseHost.BlendCurrentDancePoseFromSnapshot(
                _danceBlendFromRots,
                _danceBlendFromHipsPos,
                u,
                clampOverlay,
                OverlayMaxRootDisplacementMeters);
            if (clampOverlay && safeDt > 0f)
            {
                poseHost.ApplyDanceFootGrounding(safeDt, isOverlayClamped: true, hasExplicitFootIk: false);
            }
            poseHost.EnsureDanceFeetAboveFloor(0.002f);
            if (u >= 1f)
            {
                _isDanceCrossFading = false;
                _dancePoseFilter.Reset();
                if (!clampOverlay)
                {
                    poseHost.ResetOverlayFootPlantState();
                }
            }
        }

        private void EvaluateCurrentMotionPose(float stepDt = 0f, bool applyPostAdjustments = true)
        {
            var poseHost = PoseHost;
            if (poseHost == null) return;
            bool clampOverlay = _forceOverlayRootClamp || poseHost.IsDesktopOverlayMode;
            _vrmaLookAt = null;

            if (stepDt > 1e-5f && _lastEvaluatedDanceTimeSec >= 0f && Mathf.Abs(_danceTimeSec - _lastEvaluatedDanceTimeSec) > 0.25f)
            {
                _dancePoseFilter.Reset();
                _lastEvaluatedLoopIndex = -1;
                poseHost.ResetOverlayFootPlantState();
            }
            float activeLoopDuration = _activeKind == DanceRoutineKind.ExternalVmd && _activeVmdData != null
                ? _activeVmdData.DurationSeconds
                : (_activeKind == DanceRoutineKind.ExternalVrma && _activeVrmaClip != null
                    ? _activeVrmaClip.DurationSeconds
                    : 0f);
            if (activeLoopDuration > 0.1f)
            {
                int loopIndex = Mathf.FloorToInt(Mathf.Max(0f, _danceTimeSec) / activeLoopDuration);
                if (stepDt > 1e-5f && _lastEvaluatedLoopIndex >= 0 && loopIndex != _lastEvaluatedLoopIndex)
                {
                    _dancePoseFilter.Reset();
                    poseHost.ResetOverlayFootPlantState();
                }
                _lastEvaluatedLoopIndex = loopIndex;
            }
            else
            {
                _lastEvaluatedLoopIndex = -1;
            }
            _lastEvaluatedDanceTimeSec = _danceTimeSec;

            bool isCrossFading = _isDanceCrossFading && _danceBlendFromRots.Count > 0;
            bool useSmoothFilter = Smooth60FpsFilterEnabled && stepDt > 1e-5f && !isCrossFading;

            if (_activeKind == DanceRoutineKind.ExternalVmd && _activeVmdData != null)
            {
                VmdMotionParser.EvaluateAtTime(_activeVmdData, _danceTimeSec, poseHost.RestHipsHeightMeters, ref _vmdPoseScratch);
                Vector3 rawHipsOffset = useSmoothFilter
                    ? _dancePoseFilter.StepPosition(DancePoseOneEuroFilter.SlotHips, _vmdPoseScratch.HipsOffsetUnity, stepDt)
                    : _vmdPoseScratch.HipsOffsetUnity;
                Vector3 hipsOffset = rawHipsOffset;
                if (clampOverlay)
                {
                    hipsOffset.x = Mathf.Clamp(hipsOffset.x, -OverlayMaxRootDisplacementMeters, OverlayMaxRootDisplacementMeters);
                    hipsOffset.z = Mathf.Clamp(hipsOffset.z, -OverlayMaxRootDisplacementMeters, OverlayMaxRootDisplacementMeters);
                }
                poseHost.ApplyDanceHipsOffset(hipsOffset);
                foreach (var kvp in _vmdPoseScratch.BoneLocalRotationsCharSpace)
                {
                    Quaternion rot = useSmoothFilter
                        ? _dancePoseFilter.StepBone(kvp.Key, kvp.Value, stepDt)
                        : kvp.Value;
                    poseHost.ApplyDanceBoneNormalizedRotation(kvp.Key, rot);
                }

                if (_vmdPoseScratch.HasAnyFootIk)
                {
                    VmdEvaluatedPose ikPose = _vmdPoseScratch;
                    if (useSmoothFilter)
                    {
                        ikPose.RootPositionCharSpace = _dancePoseFilter.StepPosition(
                            DancePoseOneEuroFilter.SlotRootPos, ikPose.RootPositionCharSpace, stepDt);
                        ikPose.RootRotationCharSpace = _dancePoseFilter.StepAuxRotation(
                            DancePoseOneEuroFilter.AuxRotRoot, ikPose.RootRotationCharSpace, stepDt);

                        if (ikPose.LeftFootIk.Active)
                        {
                            ikPose.LeftFootIk.AnkleOffsetCharSpace = _dancePoseFilter.StepPosition(
                                DancePoseOneEuroFilter.SlotLeftAnkleIk, ikPose.LeftFootIk.AnkleOffsetCharSpace, stepDt);
                            ikPose.LeftFootIk.AnkleRotationCharSpace = _dancePoseFilter.StepAuxRotation(
                                DancePoseOneEuroFilter.AuxRotLeftAnkleIk, ikPose.LeftFootIk.AnkleRotationCharSpace, stepDt);
                            if (ikPose.LeftFootIk.HasToeIk)
                            {
                                ikPose.LeftFootIk.ToeLocalOffsetCharSpace = _dancePoseFilter.StepPosition(
                                    DancePoseOneEuroFilter.SlotLeftToeIk, ikPose.LeftFootIk.ToeLocalOffsetCharSpace, stepDt);
                                ikPose.LeftFootIk.ToeRotationCharSpace = _dancePoseFilter.StepAuxRotation(
                                    DancePoseOneEuroFilter.AuxRotLeftToeIk, ikPose.LeftFootIk.ToeRotationCharSpace, stepDt);
                            }
                            else
                            {
                                _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotLeftToeIk);
                                _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotLeftToeIk);
                            }
                        }
                        else
                        {
                            _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotLeftAnkleIk);
                            _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotLeftAnkleIk);
                            _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotLeftToeIk);
                            _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotLeftToeIk);
                        }

                        if (ikPose.RightFootIk.Active)
                        {
                            ikPose.RightFootIk.AnkleOffsetCharSpace = _dancePoseFilter.StepPosition(
                                DancePoseOneEuroFilter.SlotRightAnkleIk, ikPose.RightFootIk.AnkleOffsetCharSpace, stepDt);
                            ikPose.RightFootIk.AnkleRotationCharSpace = _dancePoseFilter.StepAuxRotation(
                                DancePoseOneEuroFilter.AuxRotRightAnkleIk, ikPose.RightFootIk.AnkleRotationCharSpace, stepDt);
                            if (ikPose.RightFootIk.HasToeIk)
                            {
                                ikPose.RightFootIk.ToeLocalOffsetCharSpace = _dancePoseFilter.StepPosition(
                                    DancePoseOneEuroFilter.SlotRightToeIk, ikPose.RightFootIk.ToeLocalOffsetCharSpace, stepDt);
                                ikPose.RightFootIk.ToeRotationCharSpace = _dancePoseFilter.StepAuxRotation(
                                    DancePoseOneEuroFilter.AuxRotRightToeIk, ikPose.RightFootIk.ToeRotationCharSpace, stepDt);
                            }
                            else
                            {
                                _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotRightToeIk);
                                _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotRightToeIk);
                            }
                        }
                        else
                        {
                            _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotRightAnkleIk);
                            _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotRightAnkleIk);
                            _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotRightToeIk);
                            _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotRightToeIk);
                        }
                    }

                    if (clampOverlay)
                    {
                        Vector3 hipsClampShift = hipsOffset - rawHipsOffset;
                        ikPose.RootPositionCharSpace += new Vector3(hipsClampShift.x, 0f, hipsClampShift.z);
                    }

                    poseHost.ApplyVmdFootIk(in ikPose);
                }
                else if (useSmoothFilter)
                {
                    _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotRootPos);
                    _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotRoot);
                    _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotLeftAnkleIk);
                    _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotLeftAnkleIk);
                    _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotLeftToeIk);
                    _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotLeftToeIk);
                    _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotRightAnkleIk);
                    _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotRightAnkleIk);
                    _dancePoseFilter.ClearPositionSlot(DancePoseOneEuroFilter.SlotRightToeIk);
                    _dancePoseFilter.ClearAuxRotationSlot(DancePoseOneEuroFilter.AuxRotRightToeIk);
                }

                if (applyPostAdjustments && !isCrossFading)
                {
                    if (stepDt > 0f)
                    {
                        poseHost.ApplyDanceFootGrounding(stepDt, clampOverlay, hasExplicitFootIk: _vmdPoseScratch.HasAnyFootIk);
                    }
                    poseHost.EnsureDanceFeetAboveFloor(0.002f);
                }
                return;
            }

            if (_activeKind == DanceRoutineKind.ExternalVrma && _activeVrmaClip != null)
            {
                _activeVrmaClip.EvaluateAtTime(_danceTimeSec, poseHost.RestHipsHeightMeters, out Vector3 hipsOffset, _vrmaRotScratch, _vrmaExprScratch, out _vrmaLookAt);
                if (useSmoothFilter)
                {
                    hipsOffset = _dancePoseFilter.StepPosition(DancePoseOneEuroFilter.SlotHips, hipsOffset, stepDt);
                }
                if (clampOverlay)
                {
                    hipsOffset.x = Mathf.Clamp(hipsOffset.x, -OverlayMaxRootDisplacementMeters, OverlayMaxRootDisplacementMeters);
                    hipsOffset.z = Mathf.Clamp(hipsOffset.z, -OverlayMaxRootDisplacementMeters, OverlayMaxRootDisplacementMeters);
                }
                poseHost.ResetHumanoidNonFingerBonesToVrmaTPose();
                poseHost.ApplyVrmaHipsOffset(hipsOffset);
                foreach (var kvp in _vrmaRotScratch)
                {
                    Quaternion rot = useSmoothFilter
                        ? _dancePoseFilter.StepBone(kvp.Key, kvp.Value, stepDt)
                        : kvp.Value;
                    poseHost.ApplyVrmaBoneNormalizedRotation(kvp.Key, rot);
                }
                if (applyPostAdjustments && !isCrossFading)
                {
                    if (stepDt > 0f)
                    {
                        poseHost.ApplyDanceFootGrounding(stepDt, clampOverlay, hasExplicitFootIk: false);
                    }
                    poseHost.EnsureDanceFeetAboveFloor(0.002f);
                }
                return;
            }

            if (_activeKind == DanceRoutineKind.CustomChoreography &&
                _activeChoreography != null &&
                _activeChoreography.slots != null &&
                _activeChoreography.slots.Count > 0)
            {
                float bpm = Mathf.Clamp(_activeChoreography.bpm, ChoreographySequenceSerializer.MinBpm, ChoreographySequenceSerializer.MaxBpm);
                float beatSec = 60f / bpm;
                float beatFloat = Mathf.Max(0f, _danceTimeSec * (bpm / 60f) * ActiveTempoScale);
                int totalBeats = Math.Max(1, _activeChoreography.slots.Count);
                int beatIdx = Mathf.FloorToInt(beatFloat) % totalBeats;
                float beatFrac = beatFloat - Mathf.Floor(beatFloat);

                ChoreographyBeatSlot slot = _activeChoreography.slots[beatIdx] ?? new ChoreographyBeatSlot();
                ChoreographyMoveDefinition moveDef = ChoreographyMoveCatalog.GetByIdOrDefault(slot.moveId);

                if (stepDt > 0f &&
                    !string.IsNullOrEmpty(_lastChoreographyMoveId) &&
                    (!string.Equals(_lastChoreographyMoveId, moveDef.Id, StringComparison.OrdinalIgnoreCase) ||
                     !string.Equals(_lastChoreographyClipName, moveDef.ClipName, StringComparison.OrdinalIgnoreCase)))
                {
                    BeginLiveDanceCrossFade(allowInEditMode: true);
                }

                int runStartBeat = beatIdx;
                while (runStartBeat > 0)
                {
                    ChoreographyBeatSlot prevSlot = _activeChoreography.slots[runStartBeat - 1];
                    if (prevSlot == null || !string.Equals(prevSlot.moveId, moveDef.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                    runStartBeat--;
                }
                int runBeatOffset = beatIdx - runStartBeat;
                float energy = Mathf.Clamp(slot.energyScale > 0f ? slot.energyScale : moveDef.DefaultEnergyScale, 0.4f, 1.8f);
                float clipTime = moveDef.ClipStartOffsetSec + (runBeatOffset + beatFrac) * beatSec * energy;

                poseHost.EvaluateBuiltInDanceClipAtTime(
                    moveDef.ClipName,
                    clipTime,
                    clampOverlay,
                    OverlayMaxRootDisplacementMeters);

                _lastChoreographyMoveId = moveDef.Id;
                _lastChoreographyClipName = moveDef.ClipName;
                _activeChoreographyExpression = ChoreographySequenceSerializer.NormalizeExpression(slot.expression, moveDef.DefaultExpression);

                if (beatIdx != _activeChoreographyBeatIndex)
                {
                    _activeChoreographyBeatIndex = beatIdx;
                    OnChoreographyBeatChanged?.Invoke(beatIdx);
                }

                if (applyPostAdjustments && !(_isDanceCrossFading && _danceBlendFromRots.Count > 0))
                {
                    if (stepDt > 0f)
                    {
                        poseHost.ApplyDanceFootGrounding(stepDt, clampOverlay, hasExplicitFootIk: false);
                    }
                    poseHost.EnsureDanceFeetAboveFloor(0.002f);
                }
                return;
            }

            poseHost.EvaluateBuiltInDanceClipAtTime(
                activeRoutineId,
                _danceTimeSec,
                clampOverlay,
                OverlayMaxRootDisplacementMeters);
            if (applyPostAdjustments && !isCrossFading)
            {
                if (stepDt > 0f)
                {
                    poseHost.ApplyDanceFootGrounding(stepDt, clampOverlay, hasExplicitFootIk: false);
                }
                poseHost.EnsureDanceFeetAboveFloor(0.002f);
            }
        }

        private void StepDanceFacialAndLipMotion(float dt, float beatPulse, int beatCount, float vocalEnergy)
        {
            var poseHost = PoseHost;
            if (poseHost == null) return;

            bool clipHasEmotion = false;
            bool clipHasBlink = false;
            bool clipHasViseme = false;
            LookAtInput? clipLookAt = null;

            if (_activeKind == DanceRoutineKind.ExternalVmd && _activeVmdData != null && _activeVmdData.HasMorphTrack)
            {
                _vrmaExprScratch.Clear();
                foreach (var kvp in _vmdPoseScratch.VrmExpressionWeights)
                {
                    _vrmaExprScratch[kvp.Key] = kvp.Value;
                }
                clipHasEmotion = true;
                clipHasBlink = true;
                clipHasViseme = true;
            }
            else if (_activeKind == DanceRoutineKind.ExternalVrma && _activeVrmaClip != null)
            {
                clipHasEmotion = _activeVrmaClip.HasEmotionExpressions;
                clipHasBlink = _activeVrmaClip.HasBlinkExpressions;
                clipHasViseme = _activeVrmaClip.HasVisemeExpressions;
                clipLookAt = _vrmaLookAt;
            }
            else if (_activeKind == DanceRoutineKind.CustomChoreography && _activeChoreography != null)
            {
                _vrmaExprScratch.Clear();
                string slotExpr = ChoreographySequenceSerializer.NormalizeExpression(_activeChoreographyExpression, "happy");
                float exprWeight = Mathf.Clamp(0.45f + beatPulse * 0.25f, 0.35f, 0.78f);
                _vrmaExprScratch[slotExpr] = exprWeight;
                if (string.Equals(slotExpr, "happy", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(slotExpr, "neutral", StringComparison.OrdinalIgnoreCase))
                {
                    _vrmaExprScratch["softCatSmile"] = 0.38f;
                    _vrmaExprScratch["cheekBlush"] = 0.32f;
                }
                clipHasEmotion = true;
            }
            else
            {
                _vrmaExprScratch.Clear();
            }

            if (!clipHasEmotion)
            {
                // Beat-synced joyful idol expression when clip lacks emotion presets
                float smileWeight = Mathf.Clamp(0.18f + beatPulse * 0.14f, 0.14f, 0.34f);
                _vrmaExprScratch["happy"] = smileWeight;
                _vrmaExprScratch["softCatSmile"] = 0.42f;
                _vrmaExprScratch["cheekBlush"] = 0.38f;
            }

            if (!clipHasBlink)
            {
                if (beatCount > 0 && beatCount != _lastWinkBeat && (beatCount % 4) == 0)
                {
                    _lastWinkBeat = beatCount;
                    _winkEnvelope = 1.0f;
                }
                else
                {
                    _winkEnvelope = Mathf.MoveTowards(_winkEnvelope, 0f, dt * 4.2f);
                }

                float blinkWeight = 0f;
                if (_winkEnvelope <= 0.05f)
                {
                    if (_autoBlinkElapsed >= 0f)
                    {
                        _autoBlinkElapsed += dt;
                        float dur = 0.14f;
                        if (_autoBlinkElapsed >= dur)
                        {
                            _autoBlinkElapsed = -1f;
                            _nextAutoBlinkTime = _danceTimeSec + 3.1f;
                        }
                        else
                        {
                            blinkWeight = Mathf.Sin((_autoBlinkElapsed / dur) * Mathf.PI);
                        }
                    }
                    else if (_danceTimeSec >= _nextAutoBlinkTime)
                    {
                        _autoBlinkElapsed = 0f;
                    }
                }

                if (_winkEnvelope > 0.01f)
                {
                    _vrmaExprScratch["blinkLeft"] = Mathf.Clamp01(_winkEnvelope * 0.92f);
                }
                else if (blinkWeight > 0.01f)
                {
                    _vrmaExprScratch["blink"] = blinkWeight;
                }
            }

            // TTS speech visemes always override music lip-band (and clip visemes) during live dance speech
            if (poseHost.SampleActiveSpeechVisemesForDance(dt, _speechVisemeScratch))
            {
                _vrmaExprScratch["aa"] = _speechVisemeScratch.TryGetValue("aa", out float sAa) ? sAa : 0f;
                _vrmaExprScratch["ih"] = _speechVisemeScratch.TryGetValue("ih", out float sIh) ? sIh : 0f;
                _vrmaExprScratch["ou"] = _speechVisemeScratch.TryGetValue("ou", out float sOu) ? sOu : 0f;
                _vrmaExprScratch["ee"] = _speechVisemeScratch.TryGetValue("ee", out float sEe) ? sEe : 0f;
                _vrmaExprScratch["oh"] = _speechVisemeScratch.TryGetValue("oh", out float sOh) ? sOh : 0f;
            }
            else if (!clipHasViseme)
            {
                _currentVocalMouth = Mathf.Lerp(_currentVocalMouth, vocalEnergy, 1f - Mathf.Exp(-dt * 18f));
                float aa = Mathf.Clamp01(_currentVocalMouth * 0.85f);
                float oh = Mathf.Clamp01(_currentVocalMouth * 0.32f * (0.5f + 0.5f * Mathf.Sin(_danceTimeSec * 7.5f)));
                if (aa > 0.01f) _vrmaExprScratch["aa"] = aa;
                if (oh > 0.01f) _vrmaExprScratch["oh"] = oh;
            }

            poseHost.ApplyDanceFacialWeights(_vrmaExprScratch);
            poseHost.ApplyDanceVrmaLookAt(clipLookAt);
        }

        private float SampleAudioBeat(float dt, out float vocalEnergy, out int beatCount, out IReadOnlyList<float> eqBands)
        {
            if (_audioSource != null && _audioSource.IsMusicPlaying)
            {
                vocalEnergy = _audioSource.VocalBandEnergy01;
                beatCount = _audioSource.BeatCount;
                eqBands = _audioSource.EqBands01;
                return _audioSource.BeatPulse01;
            }

            _fallbackBeatClockSec += dt;
            float phase = Mathf.Repeat(_fallbackBeatClockSec * 2.0f, 1.0f); // 120 BPM
            float beatPulse = Mathf.Exp(-phase * 5.2f);
            vocalEnergy = 0f;
            beatCount = Mathf.FloorToInt(_fallbackBeatClockSec * 2.0f);
            eqBands = null;
            return beatPulse;
        }

        private void SelectBuiltInOrDiscoveredRoutine(string routineIdOrPath, bool autoPlayMusic)
        {
            if (File.Exists(routineIdOrPath))
            {
                if (routineIdOrPath.EndsWith(".choreo.json", StringComparison.OrdinalIgnoreCase))
                {
                    LoadCustomChoreographyFile(routineIdOrPath, enterDanceIfInactive: false);
                    return;
                }
                string ext = Path.GetExtension(routineIdOrPath);
                if (string.Equals(ext, ".vmd", StringComparison.OrdinalIgnoreCase))
                {
                    LoadExternalVmdFile(routineIdOrPath, autoPlayMusic);
                    return;
                }
                if (string.Equals(ext, ".vrma", StringComparison.OrdinalIgnoreCase))
                {
                    PendingExternalLoadTask = LoadExternalDanceFileAsync(routineIdOrPath, enterDanceIfInactive: false);
                    return;
                }
            }
            SelectBuiltInRoutine(routineIdOrPath, autoPlayMusic);
        }

        private void StartBuiltInDanceTrackIfNeeded()
        {
            if (_audioSource == null) return;
            if (_audioSource is IMiyukiBuiltInDanceSyncAudioSource syncAudio)
            {
                syncAudio.SelectDanceTrackForRoutine(activeRoutineId, autoPlay: true, startSeconds: 0f);
                return;
            }
            _audioSource.EnsureDanceIdolTrackInPlaylist();
            _audioSource.SelectDanceIdolTrack(autoPlay: true, startSeconds: 0f);
        }

        private void StartPairedAudioIfAvailable(string audioPath, bool autoPlay)
        {
            _usingPairedAudio = false;
            if (_audioSource == null) return;

            if (!string.IsNullOrEmpty(audioPath) && File.Exists(audioPath))
            {
                _usingPairedAudio = _audioSource.PlayExternalDanceAudio(audioPath, loop: true);
                if (_usingPairedAudio)
                {
                    _audioSource.SeekMusicSeconds(0f);
                }
            }
            else if (autoPlay)
            {
                StartBuiltInDanceTrackIfNeeded();
            }
        }

        private static void DiscoverCompanionFiles(string motionPath, out string pairedAudioPath, out string pairedCamVmdPath)
        {
            pairedAudioPath = null;
            pairedCamVmdPath = null;
            try
            {
                string dir = Path.GetDirectoryName(motionPath);
                string stem = Path.GetFileNameWithoutExtension(motionPath);
                if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem)) return;

                string[] exts = { ".ogg", ".wav", ".mp3" };
                for (int i = 0; i < exts.Length; i++)
                {
                    string candidate = Path.Combine(dir, stem + exts[i]);
                    if (File.Exists(candidate))
                    {
                        pairedAudioPath = candidate;
                        break;
                    }
                }

                string[] camSuffixes = { "_cam.vmd", "_camera.vmd" };
                for (int i = 0; i < camSuffixes.Length; i++)
                {
                    string candidate = Path.Combine(dir, stem + camSuffixes[i]);
                    if (File.Exists(candidate))
                    {
                        pairedCamVmdPath = candidate;
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Debug.LogWarning($"[MiyukiDanceController] Could not resolve paired dance files for '{motionPath}': {ex.Message}");
                pairedAudioPath = null;
                pairedCamVmdPath = null;
            }
        }

        public static string NormalizeBuiltInId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return CrystalIdolStepId;
            string n = raw.Trim().ToLowerInvariant().Replace(" ", "_").Replace("-", "_");
            if (n.Contains("cozy") || n.Contains("pop")) return CozyPopGrooveId;
            if (n.Contains("mellow") || n.Contains("sway")) return MellowSwayId;
            return CrystalIdolStepId;
        }

        public static string GetBuiltInDisplayName(string routineId)
        {
            return NormalizeBuiltInId(routineId) switch
            {
                CozyPopGrooveId => "Cozy Pop Groove",
                MellowSwayId => "Mellow Sway",
                _ => "Crystal Idol Step"
            };
        }

        private static string BeautifyTitle(string stem)
        {
            if (string.IsNullOrWhiteSpace(stem)) return "Custom Dance";
            return stem.Replace('_', ' ').Replace('-', ' ').Trim();
        }

        private void DisposeActiveVrma()
        {
            if (_activeVrmaClip != null)
            {
                _activeVrmaClip.Dispose();
                _activeVrmaClip = null;
            }
        }

        public void BindContext(MiyukiAvatarContext context)
        {
            _context = context;
            if (context == null) return;

            if (context.BridgeBehaviour != null || context.PoseHost != null)
            {
                bridge = context.BridgeBehaviour ?? (context.PoseHost as MonoBehaviour);
                _poseHost = context.PoseHost ?? (bridge as IMiyukiAvatarPoseHost);
            }
            if (context.BackdropController != null || !context.IsPrimaryAvatar)
            {
                backdropController = context.BackdropController;
            }
            if (context.CameraDirector != null || !context.IsPrimaryAvatar)
            {
                cameraDirector = context.CameraDirector;
            }
            if (context.WardrobeController != null)
            {
                wardrobeController = context.WardrobeController;
                _wardrobeHost = context.WardrobeController;
            }
            else if (wardrobeController != null && !IsInAvatarHierarchy(wardrobeController.transform, context.AvatarRoot))
            {
                wardrobeController = null;
                _wardrobeHost = null;
            }
            if (context.ActivityController != null)
            {
                activityController = context.ActivityController;
                _activityHost = context.ActivityController;
            }
            else if (activityController != null && !IsInAvatarHierarchy(activityController.transform, context.AvatarRoot))
            {
                activityController = null;
                _activityHost = null;
            }
            ResolveReferences();
        }

        private bool IsInAvatarHierarchy(Transform candidate, GameObject root)
        {
            if (candidate == null) return false;
            if (candidate == transform || candidate.IsChildOf(transform) || transform.IsChildOf(candidate)) return true;
            return root != null && (candidate == root.transform || candidate.IsChildOf(root.transform));
        }

        private void ResolveReferences()
        {
            if (_context != null)
            {
                if (bridge == null)
                {
                    bridge = _context.BridgeBehaviour
                        ?? (_context.PoseHost as MonoBehaviour)
                        ?? (GetComponent<IMiyukiAvatarPoseHost>() as MonoBehaviour)
                        ?? (GetComponentInParent<IMiyukiAvatarPoseHost>() as MonoBehaviour);
                }
                if (backdropController == null) backdropController = _context.BackdropController;
                if (cameraDirector == null)
                {
                    cameraDirector = _context.CameraDirector
                        ?? GetComponent<MiyukiCameraDirector>()
                        ?? GetComponentInParent<MiyukiCameraDirector>();
                }
                if (wardrobeController == null)
                {
                    wardrobeController = _context.WardrobeController
                        ?? (GetComponent<IMiyukiDanceWardrobeHost>() as MonoBehaviour)
                        ?? (GetComponentInParent<IMiyukiDanceWardrobeHost>() as MonoBehaviour);
                }
                if (activityController == null)
                {
                    activityController = _context.ActivityController
                        ?? (GetComponent<IMiyukiDanceActivityHost>() as MonoBehaviour)
                        ?? (GetComponentInParent<IMiyukiDanceActivityHost>() as MonoBehaviour);
                }
            }
            else
            {
                if (bridge == null)
                {
                    bridge = (GetComponent<IMiyukiAvatarPoseHost>() as MonoBehaviour)
                        ?? FindFirstByInterface<IMiyukiAvatarPoseHost>();
                }
                if (backdropController == null) backdropController = FindAnyObjectByType<MiyukiBackdropController>();
                if (cameraDirector == null) cameraDirector = FindAnyObjectByType<MiyukiCameraDirector>();
                if (wardrobeController == null)
                {
                    wardrobeController = (GetComponent<IMiyukiDanceWardrobeHost>() as MonoBehaviour)
                        ?? FindFirstByInterface<IMiyukiDanceWardrobeHost>();
                }
                if (activityController == null)
                {
                    activityController = (GetComponent<IMiyukiDanceActivityHost>() as MonoBehaviour)
                        ?? FindFirstByInterface<IMiyukiDanceActivityHost>();
                }
            }
            _poseHost = _context?.PoseHost ?? (bridge as IMiyukiAvatarPoseHost);
            _wardrobeHost = wardrobeController as IMiyukiDanceWardrobeHost;
            _activityHost = activityController as IMiyukiDanceActivityHost;
        }

        private static MonoBehaviour FindFirstByInterface<T>() where T : class
        {
            var behaviours = FindObjectsByType<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] is T)
                {
                    return behaviours[i];
                }
            }
            return null;
        }
    }
}
