using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Orchestrates 2-5 dancer synchronized group performances using a single DSP master clock,
    /// formation placement, Unison/Mirror/CanonWave timing, mixed AnimeToon/PBR URP arbitration,
    /// and WideFormation / AutoSoloistCuts camera direction (execution order 105).
    /// </summary>
    [DefaultExecutionOrder(105)]
    [DisallowMultipleComponent]
    public sealed class GroupDanceDirector : MonoBehaviour
    {
        private readonly List<GroupDancerSlot> _slots = new List<GroupDancerSlot>(5);
        private readonly List<Vector3> _slotPositionsScratch = new List<Vector3>(5);
        private readonly Dictionary<HumanBodyBones, Quaternion> _vrmaRotScratch = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly Dictionary<string, float> _exprScratch = new Dictionary<string, float>(32, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _speechVisemeScratch = new Dictionary<string, float>(8, StringComparer.OrdinalIgnoreCase);
        private VmdEvaluatedPose _vmdPoseScratch = new VmdEvaluatedPose(true);

        private MiyukiAvatarContext _primaryContext;
        private IMiyukiDanceAudioSource _audioSource;
        private IMiyukiUrpRig _urpRig;
        private Func<string, CancellationToken, Task<GameObject>> _externalVrmLoader;
        private GroupDanceLaunchOptions _activeOptions = new GroupDanceLaunchOptions();
        private DanceRoutineKind _activeKind = DanceRoutineKind.BuiltIn;
        private VmdMotionData _activeVmdData;
        private VmdMotionData _activeCameraVmdData;
        private VrmaMotionClip _activeVrmaClip;
        private VrmaMotionClip _partnerVrmaClip;
        private ChoreographySequenceDto _activeChoreography;

        private bool _isGroupDanceActive, _isSharedRoomHangoutActive, _isDestroyed, _hasDspOrigin, _wasUsingDspClock, _hasPendingExternalRoutineOverride;
        private double _dspOriginSec;
        private float _fallbackElapsedSec, _masterElapsedSec, _hangoutElapsedSec;
        private int _currentSoloistSlotIndex;
        private Vector2 _slot0LookAtCurrent;

        private bool _hasSavedPrimaryState, _savedPrimarySeatedMode, _savedSuppressOutlines, _changedPrimaryRenderStyle, _enteredCameraDanceMode;
        private Vector3 _savedPrimaryPos, _frozenPrimaryHipsLocalPos;
        private Quaternion _savedPrimaryRot = Quaternion.identity;
        private Vector3 _savedPrimaryScale = Vector3.one;
        private CancellationTokenSource _startCts;
        private int _startGeneration;
        private Transform _backupSquadContainer;
        private bool _isPoseFrozen;
        private readonly Dictionary<Transform, Quaternion> _frozenPrimaryBoneLocalRots = new Dictionary<Transform, Quaternion>(64);

        public event Action<bool> OnGroupDanceStateChanged;
        public event Action<bool> OnSharedRoomHangoutStateChanged;
        public event Action<int> OnSoloistChanged;

        public bool IsGroupDanceActive => _isGroupDanceActive;
        public bool IsSharedRoomHangoutActive => _isSharedRoomHangoutActive;
        public bool IsPoseFrozen => _isPoseFrozen;
        public GroupDanceLaunchOptions ActiveOptions => _activeOptions;
        public DanceRoutineKind ActiveKind => _activeKind;
        public IReadOnlyList<GroupDancerSlot> Slots => _slots;
        public int ActiveDancerCount => _slots.Count;
        public double DspOriginSeconds => _dspOriginSec;
        public float MasterElapsedSeconds => _masterElapsedSec;
        public int CurrentSoloistSlotIndex => _currentSoloistSlotIndex;
        public float EffectiveBpm => ResolveEffectiveBpm();

        public void ConfigureReferences(
            MiyukiAvatarContext primaryContext, IMiyukiDanceAudioSource audioSource = null,
            IMiyukiUrpRig urpRig = null, Func<string, CancellationToken, Task<GameObject>> externalVrmLoader = null)
        {
            _primaryContext = primaryContext;
            if (_primaryContext != null) _primaryContext.GroupDanceDirector = this;
            if (audioSource != null) _audioSource = audioSource;
            if (urpRig != null) _urpRig = urpRig;
            else if (_urpRig == null && primaryContext?.UrpSetup != null) _urpRig = primaryContext.UrpSetup;
            if (externalVrmLoader != null) _externalVrmLoader = externalVrmLoader;
        }

        public void SetAudioSource(IMiyukiDanceAudioSource audioSource) => _audioSource = audioSource;
        public void SetUrpRig(IMiyukiUrpRig urpRig) => _urpRig = urpRig;
        public void SetVrmLoader(Func<string, CancellationToken, Task<GameObject>> externalVrmLoader) => _externalVrmLoader = externalVrmLoader;

        public void SetExternalRoutineData(VmdMotionData vmdData, VmdMotionData cameraVmd = null)
        {
            DisposeOwnedVrma();
            _activeVmdData = vmdData;
            _activeCameraVmdData = cameraVmd ?? (vmdData != null && vmdData.HasCameraTrack ? vmdData : null);
            _activeChoreography = null;
            _activeKind = vmdData != null ? DanceRoutineKind.ExternalVmd : DanceRoutineKind.BuiltIn;
            _hasPendingExternalRoutineOverride = vmdData != null;
        }

        public void SetCustomChoreography(ChoreographySequenceDto sequence)
        {
            DisposeOwnedVrma();
            _activeVmdData = null;
            _activeCameraVmdData = null;
            _activeChoreography = sequence != null ? ChoreographySequenceSerializer.Sanitize(sequence) : null;
            _activeKind = _activeChoreography != null ? DanceRoutineKind.CustomChoreography : DanceRoutineKind.BuiltIn;
            _hasPendingExternalRoutineOverride = _activeChoreography != null;
        }

        public bool StartGroupDance(GroupDanceLaunchOptions options, IReadOnlyList<GroupDancerSlot> slotConfigs = null)
        {
            if (_isDestroyed || _primaryContext == null || _primaryContext.AvatarRoot == null) return false;
            _primaryContext.NotifyInteractivePlayBlocked(includeRhythmCheer: true, stopSoloDance: true);
            StopSharedRoomHangout();
            CancelPendingStart();
            CleanupBackupsOnly();
            _activeOptions = (options ?? new GroupDanceLaunchOptions()).Sanitize();
            ResolveRoutineSync(_activeOptions.RoutineId);
            BuildSquadAndActivateSync(slotConfigs, isDanceMode: true);
            return _isGroupDanceActive;
        }

        public async Task<bool> StartGroupDanceAsync(
            GroupDanceLaunchOptions options, IReadOnlyList<GroupDancerSlot> slotConfigs = null, CancellationToken cancellationToken = default)
        {
            if (_isDestroyed || _primaryContext == null || _primaryContext.AvatarRoot == null) return false;
            _primaryContext.NotifyInteractivePlayBlocked(includeRhythmCheer: true, stopSoloDance: true);
            StopSharedRoomHangout();
            CancellationToken ct = BeginPendingStart(cancellationToken, out int gen);
            GroupDanceLaunchOptions sanitized = (options ?? new GroupDanceLaunchOptions()).Sanitize();
            VrmaMotionClip loadedVrma = await TryLoadExternalVrmaAsync(sanitized.RoutineId, ct);
            if (!IsPendingStartValid(ct, gen)) { loadedVrma?.Dispose(); return false; }
            VrmaMotionClip loadedPartnerVrma = loadedVrma != null ? await TryLoadExternalVrmaAsync(sanitized.PartnerVrmaPath, ct) : null;
            if (!IsPendingStartValid(ct, gen)) { loadedPartnerVrma?.Dispose(); loadedVrma?.Dispose(); return false; }
            Dictionary<int, GameObject> externalRoots = await PreloadExternalRootsAsync(sanitized.SquadCount, slotConfigs, ct, gen);
            if (externalRoots == null) { loadedPartnerVrma?.Dispose(); loadedVrma?.Dispose(); return false; }

            CleanupBackupsOnly();
            _activeOptions = sanitized;
            if (loadedVrma != null)
            {
                DisposeOwnedVrma();
                _activeVrmaClip = loadedVrma; _partnerVrmaClip = loadedPartnerVrma;
                _activeVmdData = _activeCameraVmdData = null; _activeChoreography = null;
                _activeKind = DanceRoutineKind.ExternalVrma; _hasPendingExternalRoutineOverride = false;
            }
            else { loadedPartnerVrma?.Dispose(); ResolveRoutineSync(_activeOptions.RoutineId); }

            _primaryContext.NotifyInteractivePlayBlocked(includeRhythmCheer: true, stopSoloDance: true);
            BuildSquadAndActivateSync(slotConfigs, isDanceMode: true, externalRoots);
            return _isGroupDanceActive;
        }

        private static Task<VrmaMotionClip> TryLoadExternalVrmaAsync(string path, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) ||
                !string.Equals(Path.GetExtension(path), ".vrma", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult<VrmaMotionClip>(null);
            return VrmaMotionLoader.LoadAsync(path, ct);
        }

        public bool StartSharedRoomHangout(GroupDanceConfig config)
        {
            if (_isDestroyed || _primaryContext == null || _primaryContext.AvatarRoot == null) return false;
            StopGroupDance(); CancelPendingStart(); CleanupBackupsOnly();
            GroupDanceConfig safeCfg = config ?? new GroupDanceConfig();
            _activeOptions = safeCfg.ToHangoutLaunchOptions();
            BuildSquadAndActivateSync(safeCfg.Slots, isDanceMode: false);
            return _isSharedRoomHangoutActive;
        }

        public async Task<bool> StartSharedRoomHangoutAsync(GroupDanceConfig config, CancellationToken cancellationToken = default)
        {
            if (_isDestroyed || _primaryContext == null || _primaryContext.AvatarRoot == null) return false;
            StopGroupDance();
            CancellationToken ct = BeginPendingStart(cancellationToken, out int gen);
            GroupDanceConfig safeCfg = config ?? new GroupDanceConfig();
            GroupDanceLaunchOptions hangoutOpts = safeCfg.ToHangoutLaunchOptions();
            Dictionary<int, GameObject> externalRoots = await PreloadExternalRootsAsync(hangoutOpts.SquadCount, safeCfg.Slots, ct, gen);
            if (externalRoots == null) return false;

            CleanupBackupsOnly();
            _activeOptions = hangoutOpts;
            BuildSquadAndActivateSync(safeCfg.Slots, isDanceMode: false, externalRoots);
            return _isSharedRoomHangoutActive;
        }

        public void StopSharedRoomHangout() => StopInternal(stopDance: false, stopHangout: true);
        public void StopGroupDance() => StopInternal(stopDance: true, stopHangout: false);

        public void SetPoseFrozen(bool frozen)
        {
            if (frozen)
            {
                if (!_isPoseFrozen && _primaryContext?.PoseHost != null) _primaryContext.PoseHost.CaptureCurrentDancePoseSnapshot(_frozenPrimaryBoneLocalRots, out _frozenPrimaryHipsLocalPos);
                else if (!_isPoseFrozen) _primaryContext?.PoseCompositor?.CaptureCurrentDancePoseSnapshot(_frozenPrimaryBoneLocalRots, out _frozenPrimaryHipsLocalPos, _primaryContext.Animator, _primaryContext.Vrm10Instance);
                _isPoseFrozen = true;
            }
            else { _isPoseFrozen = false; _wasUsingDspClock = false; _frozenPrimaryBoneLocalRots.Clear(); }
            GroupDanceLaunchOptions.SetVrmSpringBoneWritebackStop(_primaryContext?.Vrm10Instance, frozen);
            for (int i = 0; i < _slots.Count; i++) _slots[i]?.Actor?.SetPoseFrozen(frozen);
        }

        private void RestoreFrozenPoseState()
        {
            GroupDanceLaunchOptions.RestoreFrozenBoneSnapshot(_frozenPrimaryBoneLocalRots, _primaryContext?.PoseCompositor?.HipsBone, _frozenPrimaryHipsLocalPos);
            for (int i = 1; i < _slots.Count; i++) _slots[i]?.Actor?.RestoreFrozenPoseIfNeeded();
        }

        private void StopInternal(bool stopDance, bool stopHangout)
        {
            CancelPendingStart();
            bool wasDance = _isGroupDanceActive && stopDance;
            bool wasHangout = _isSharedRoomHangoutActive && stopHangout;
            if (stopDance) _isGroupDanceActive = false;
            if (stopHangout) _isSharedRoomHangoutActive = false;
            if (_isGroupDanceActive || _isSharedRoomHangoutActive) return;

            if (_isPoseFrozen) SetPoseFrozen(false);

            _hasPendingExternalRoutineOverride = false; _slot0LookAtCurrent = Vector2.zero;
            CleanupBackupsOnly(); RestorePrimaryState(); DisposeOwnedVrma();
            _activeVmdData = _activeCameraVmdData = null; _activeChoreography = null;
            _activeKind = DanceRoutineKind.BuiltIn; _slots.Clear();
            if (wasDance) OnGroupDanceStateChanged?.Invoke(false);
            if (wasHangout) OnSharedRoomHangoutStateChanged?.Invoke(false);
        }

        public void SetSlotChatState(int slotIndex, string emotion, string viseme, float speakingWeight01, Vector2 lookAtTarget)
        {
            if (slotIndex < 0 || slotIndex >= _slots.Count || _slots[slotIndex] == null) return;
            GroupDancerSlot slot = _slots[slotIndex];
            slot.ChatEmotion = MiyukiFacialExpressionController.NormalizeEmotionName(emotion);
            slot.ChatViseme = MiyukiFacialExpressionController.NormalizeVisemeName(viseme) ?? string.Empty;
            slot.SpeakingWeight01 = float.IsNaN(speakingWeight01) || float.IsInfinity(speakingWeight01) ? 0f : Mathf.Clamp01(speakingWeight01);
            slot.LookAtTarget = new Vector2(
                float.IsNaN(lookAtTarget.x) || float.IsInfinity(lookAtTarget.x) ? 0f : Mathf.Clamp(lookAtTarget.x, -1f, 1f),
                float.IsNaN(lookAtTarget.y) || float.IsInfinity(lookAtTarget.y) ? 0f : Mathf.Clamp(lookAtTarget.y, -1f, 1f));
            if (slotIndex == 0 && _primaryContext?.BridgeBehaviour is IMiyukiBridgeCommandTarget cmd)
            {
                cmd.SetLookAtTarget(0f, 0f, false); cmd.SetExpression(slot.ChatEmotion); cmd.SetSpeaking(slot.SpeakingWeight01 > 0.01f);
                if (!string.IsNullOrEmpty(slot.ChatViseme) && slot.SpeakingWeight01 > 0.01f) cmd.SetViseme(slot.ChatViseme);
                else if (slot.SpeakingWeight01 <= 0.01f) cmd.SetViseme(null, 0f);
            }
            slot.Actor?.SetChatState(slot.ChatEmotion, slot.ChatViseme, slot.SpeakingWeight01, slot.LookAtTarget);
        }

        public void StepSharedRoomHangout(float dt = 0.016f)
        {
            if (!_isSharedRoomHangoutActive || _slots.Count == 0) return;
            if (_isPoseFrozen) { RestoreFrozenPoseState(); return; }
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            _hangoutElapsedSec += safeDt;
            GroupDanceLaunchOptions.StepPrimaryHangoutSlot(
                _primaryContext, _slots[0], _hangoutElapsedSec, safeDt, ref _slot0LookAtCurrent, _exprScratch, _speechVisemeScratch);
            for (int i = 1; i < _slots.Count; i++) _slots[i]?.Actor?.EvaluateHangoutPose(_hangoutElapsedSec, safeDt);
            MiyukiCameraDirector camDir = _primaryContext?.CameraDirector;
            if (camDir != null && camDir.IsDanceMode && !camDir.DynamicMvCameraEnabled && Application.isPlaying)
                camDir.StepDanceCamera(safeDt, _hangoutElapsedSec, 0f, GetSlotHipsWorldPosition(0), null);
        }

        public void ApplyMixedStyleUrpArbitration() =>
            GroupDanceLaunchOptions.ApplyMixedStyleArbitration(_slots, _primaryContext, _urpRig);

        /// <summary>Feature #15 (C3): Live mid-performance formation/sync transition without restarting music.</summary>
        public bool UpdateLiveFormationAndSync(
            GroupFormationPreset? formationOverride = null, GroupSyncPattern? syncPatternOverride = null,
            float? canonBeatLagOverride = null, string routineIdOverride = null)
        {
            if (_isDestroyed || !_isGroupDanceActive || _slots.Count < 2 || _primaryContext == null) return false;
            if (formationOverride.HasValue) _activeOptions.Formation = formationOverride.Value;
            if (syncPatternOverride.HasValue) _activeOptions.SyncPattern = syncPatternOverride.Value;
            if (canonBeatLagOverride.HasValue && float.IsFinite(canonBeatLagOverride.Value))
                _activeOptions.CanonBeatLag = Mathf.Clamp(canonBeatLagOverride.Value, 0f, 2f);
            if (!string.IsNullOrWhiteSpace(routineIdOverride)) ResolveRoutineSync(routineIdOverride);
            GroupDanceLaunchOptions.ApplyLiveFormationTransition(
                _slots, _activeOptions, _primaryContext, _savedPrimaryPos, _savedPrimaryRot,
                _slotPositionsScratch, GetSlotHipsWorldPosition(_currentSoloistSlotIndex));
            return true;
        }

        public static float ComputeDancerTimeSeconds(
            float masterElapsedSec, GroupSyncPattern syncPattern, int rankFromCenter, float canonBeatLag, float bpm)
        {
            float safeMaster = Mathf.Max(0f, masterElapsedSec);
            if (syncPattern != GroupSyncPattern.CanonWave) return safeMaster;
            float safeBpm = Mathf.Clamp(bpm > 1f ? bpm : 120f, 60f, 180f);
            return Mathf.Max(0f, safeMaster - Mathf.Max(0, rankFromCenter) * Mathf.Max(0f, canonBeatLag) * (60f / safeBpm));
        }

        public void StepGroupDanceAtTime(float elapsedSec, float dt = 0f)
        {
            if (!_isGroupDanceActive || _slots.Count == 0) return;
            _masterElapsedSec = Mathf.Max(0f, elapsedSec); _fallbackElapsedSec = _masterElapsedSec; _wasUsingDspClock = false;
            StepInternal(_masterElapsedSec, Mathf.Clamp(dt, 0f, 0.1f), driveCamera: true, immediateCamera: false);
        }

        public void PreviewGroupDanceAtTime(float elapsedSec, GroupCameraMode? cameraModeOverride = null, int? mvShotIndex = null)
        {
            if (!_isGroupDanceActive || _slots.Count == 0) return;
            if (cameraModeOverride.HasValue) _activeOptions.CameraMode = cameraModeOverride.Value;
            _masterElapsedSec = Mathf.Max(0f, elapsedSec); _fallbackElapsedSec = _masterElapsedSec; _wasUsingDspClock = false;
            StepInternal(_masterElapsedSec, 0.016f, driveCamera: true, immediateCamera: true);
            _primaryContext?.PoseHost?.SettleSpringBonesForPreviewPublic();
            for (int i = 1; i < _slots.Count; i++) _slots[i].Actor?.SettleSpringBonesForPreview();
            MiyukiCameraDirector camDir = _primaryContext?.CameraDirector;
            if (camDir != null)
            {
                if (mvShotIndex.HasValue) { camDir.SetDynamicMvCamera(true); camDir.PreviewMvShot(mvShotIndex.Value, 0.5f, GetSlotHipsWorldPosition(_currentSoloistSlotIndex)); }
                else if (cameraModeOverride.HasValue) camDir.PreviewMvShot(0, 0f, GetSlotHipsWorldPosition(_currentSoloistSlotIndex));
            }
        }

        private void LateUpdate()
        {
            if (_slots.Count == 0) return;
            float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
            if (_isPoseFrozen)
            {
                RestoreFrozenPoseState();
                MiyukiCameraDirector camDir = _primaryContext?.CameraDirector;
                if (camDir != null && !(_primaryContext?.DanceController != null && _primaryContext.DanceController.IsDanceActive)) camDir.Step(dt);
                return;
            }
            if (_isGroupDanceActive)
            {
                _masterElapsedSec = ComputeMasterClockSeconds(dt);
                StepInternal(_masterElapsedSec, dt, driveCamera: !(_primaryContext?.DanceController != null && _primaryContext.DanceController.IsDanceActive), immediateCamera: false);
            }
            else if (_isSharedRoomHangoutActive) StepSharedRoomHangout(dt);
        }

        private void OnDestroy() { _isDestroyed = true; StopInternal(stopDance: true, stopHangout: true); }
        private float ComputeMasterClockSeconds(float dt) => GroupDanceLaunchOptions.AdvanceMasterClock(dt, Application.isPlaying, _hasDspOrigin, _audioSource != null && _audioSource.IsMusicPlaying, AudioSettings.dspTime, ref _dspOriginSec, ref _wasUsingDspClock, ref _fallbackElapsedSec);

        private float ResolveEffectiveBpm()
        {
            if (_activeOptions.BpmOverride > 1f) return Mathf.Clamp(_activeOptions.BpmOverride, 60f, 180f);
            if (_activeKind == DanceRoutineKind.CustomChoreography && _activeChoreography != null && _activeChoreography.bpm > 1f)
                return Mathf.Clamp(_activeChoreography.bpm, 60f, 180f);
            if (_audioSource != null && _audioSource.EstimatedBpm > 10f) return Mathf.Clamp(_audioSource.EstimatedBpm, 60f, 180f);
            return 120f;
        }

        private void ResolveRoutineSync(string routineId)
        {
            if (!string.IsNullOrWhiteSpace(routineId) && File.Exists(routineId))
            {
                try
                {
                    if (routineId.EndsWith(".choreo.json", StringComparison.OrdinalIgnoreCase) &&
                        ChoreographySequenceSerializer.TryFromJson(File.ReadAllText(routineId, System.Text.Encoding.UTF8), out ChoreographySequenceDto dto, out _)) { SetCustomChoreography(dto); return; }
                    if (string.Equals(Path.GetExtension(routineId), ".vmd", StringComparison.OrdinalIgnoreCase)) { SetExternalRoutineData(VmdMotionParser.ParseFile(routineId)); return; }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                { Debug.LogWarning($"[GroupDanceDirector] Failed to load '{routineId}': {ex.Message}"); }
            }
            if (_hasPendingExternalRoutineOverride) return;
            DisposeOwnedVrma(); _activeVmdData = _activeCameraVmdData = null; _activeChoreography = null;
            _activeKind = DanceRoutineKind.BuiltIn; _activeOptions.RoutineId = MiyukiDanceController.NormalizeBuiltInId(routineId);
        }

        private CancellationToken BeginPendingStart(CancellationToken ct, out int gen)
        {
            CancelPendingStart();
            gen = _startGeneration;
            _startCts = ct.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(ct) : new CancellationTokenSource();
            return _startCts.Token;
        }

        private bool IsPendingStartValid(CancellationToken ct, int gen) => !_isDestroyed && !ct.IsCancellationRequested && gen == _startGeneration;

        private async Task<Dictionary<int, GameObject>> PreloadExternalRootsAsync(
            int squadCount, IReadOnlyList<GroupDancerSlot> slotConfigs, CancellationToken ct, int gen)
        {
            var externalRoots = new Dictionary<int, GameObject>();
            int count = Mathf.Clamp(squadCount, 2, 5);
            try
            {
                if (_externalVrmLoader != null && slotConfigs != null)
                {
                    for (int i = 1; i < count && i < slotConfigs.Count; i++)
                    {
                        GroupDancerSlot cfg = slotConfigs[i];
                        if (cfg == null || string.IsNullOrWhiteSpace(cfg.VrmPath)) continue;
                        GameObject extRoot = null;
                        try { extRoot = await _externalVrmLoader(cfg.VrmPath, ct); }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) { Debug.LogWarning($"[GroupDanceDirector] Failed external VRM slot {i} '{cfg.VrmPath}': {ex.Message}"); DestroySafe(extRoot); extRoot = null; }
                        if (!IsPendingStartValid(ct, gen)) { DestroySafe(extRoot); foreach (var kvp in externalRoots) DestroySafe(kvp.Value); return null; }
                        if (extRoot != null) externalRoots[i] = extRoot;
                    }
                }
                return externalRoots;
            }
            catch (OperationCanceledException) { foreach (var kvp in externalRoots) DestroySafe(kvp.Value); return null; }
        }

        private void BuildSquadAndActivateSync(IReadOnlyList<GroupDancerSlot> slotConfigs, bool isDanceMode, Dictionary<int, GameObject> externalRoots = null)
        {
            SavePrimaryState();
            int count = Mathf.Clamp(_activeOptions.SquadCount, 2, 5);
            float maxHeightScale = 1.0f;
            for (int i = 0; i < count; i++)
            {
                GroupDancerSlot cfg = slotConfigs != null && i < slotConfigs.Count ? slotConfigs[i] : null;
                if (cfg != null && cfg.HeightScale > 0.01f) maxHeightScale = Mathf.Max(maxHeightScale, Mathf.Clamp(cfg.HeightScale, 0.65f, 1.45f));
            }
            GroupFormationPlacement[] placements = GroupFormationLibrary.SolveFormation(_activeOptions.Formation, count, _activeOptions.StageMode, maxHeightScale);
            EnsureBackupContainer();
            _slots.Clear();
            _slotPositionsScratch.Clear();

            GameObject primaryRoot = _primaryContext.AvatarRoot;
            Transform primaryTf = primaryRoot.transform;
            MiyukiAvatarPoseCompositor primaryComp = _primaryContext.PoseCompositor;
            if ((primaryComp == null || primaryComp.RestPoseCount == 0 || primaryComp.GestureLookupCount == 0) && _primaryContext.PoseHost != null)
            {
                _primaryContext.PoseHost.EvaluateClipPoseImmediate("Idle", 0f);
                primaryComp = _primaryContext.PoseCompositor;
            }

            for (int i = 0; i < count; i++)
            {
                GroupDancerSlot cfg = slotConfigs != null && i < slotConfigs.Count && slotConfigs[i] != null ? slotConfigs[i].CloneConfig() : new GroupDancerSlot();
                GroupFormationPlacement p = placements[i];
                cfg.SlotIndex = i;
                cfg.Role = p.Role;
                cfg.RankFromCenter = p.RankFromCenter;
                cfg.MirrorPose = _activeOptions.SyncPattern == GroupSyncPattern.Mirror
                    ? (p.Role == GroupDancerRole.BackupRight || p.Role == GroupDancerRole.WingRight) : cfg.MirrorPose;
                if (string.IsNullOrWhiteSpace(cfg.AvatarId)) cfg.AvatarId = i == 0 ? (_primaryContext.AvatarId ?? "Miyuki_Primary") : $"Backup_{i}";
                if (string.IsNullOrWhiteSpace(cfg.DisplayName)) cfg.DisplayName = i == 0 ? "Miyuki" : $"Dancer {i + 1}";

                Vector3 worldPos = _savedPrimaryPos + p.Offset;
                Quaternion worldRot = _savedPrimaryRot * Quaternion.Euler(0f, p.FacingYawDeg, 0f);
                if (i == 0)
                {
                    _slotPositionsScratch.Add(worldPos);
                    cfg.Context = _primaryContext; cfg.RootTransform = primaryTf;
                    primaryTf.position = worldPos; primaryTf.rotation = worldRot; primaryTf.localScale = Vector3.one * cfg.HeightScale;
                    if (_primaryContext.BridgeBehaviour is IMiyukiBridgeCommandTarget cmd && cfg.RenderStyleMode != AvatarRenderStyleMode.Auto)
                    { _changedPrimaryRenderStyle = true; cmd.SetAvatarRenderStyle(AvatarStyleProfileHelper.ToConfigString(cfg.RenderStyleMode)); }
                    cfg.ResolvedProfile = AvatarStyleDetector.DetectRenderProfile(primaryRoot, cfg.RenderStyleMode).ResolvedProfile;
                    _primaryContext.PoseHost?.SetSeatedMode(false);
                    _primaryContext.PoseHost?.SetAsmrEyeGaze(0f, 0f);
                    _primaryContext.PoseHost?.SetSeatedDrapeWeights(0f, 0f);
                    _slots.Add(cfg);
                }
                else
                {
                    GroupDancerActor actor = (externalRoots != null && externalRoots.TryGetValue(i, out GameObject extRoot) && extRoot != null)
                        ? GroupDancerActor.CreateFromExternalRoot(extRoot, _backupSquadContainer, cfg, primaryComp, primaryTf, _primaryContext.Animator, _primaryContext.Vrm10Instance)
                        : GroupDancerActor.CreateFromPrimaryClone(primaryRoot, _backupSquadContainer, cfg, primaryComp, primaryTf, _primaryContext.Animator, _primaryContext.Vrm10Instance);
                    if (actor != null) { actor.transform.position = worldPos; actor.transform.rotation = worldRot; _slotPositionsScratch.Add(worldPos); _slots.Add(cfg); }
                }
            }
            _hasPendingExternalRoutineOverride = false;
            ApplyMixedStyleUrpArbitration();
            _primaryContext.BackdropController?.SetDanceStage(true, isDanceMode ? _activeOptions.StageMode : DanceStageMode.CozyRoomOpenFloor);

            var framing = GroupFormationLibrary.ComputeRecommendedCameraFraming(_slotPositionsScratch, 32f, maxHeightScale);
            MiyukiCameraDirector camDir = _primaryContext.CameraDirector;
            if (camDir != null)
            {
                if (!isDanceMode && camDir.DynamicMvCameraEnabled) camDir.SetDynamicMvCamera(false);
                camDir.SetGroupDanceFraming(framing.lookCenter, framing.distanceMeters, framing.fovDeg, immediate: !Application.isPlaying);
                camDir.SetGroupSoloistTarget(isDanceMode && _activeOptions.CameraMode == GroupCameraMode.AutoSoloistCuts ? GetSlotHipsWorldPosition(0) : (Vector3?)null);
                if (!camDir.IsDanceMode) { camDir.SetDanceMode(true, immediate: !Application.isPlaying); _enteredCameraDanceMode = true; }
            }

            if (isDanceMode)
            {
                _dspOriginSec = AudioSettings.dspTime; _hasDspOrigin = true; _wasUsingDspClock = false; _fallbackElapsedSec = _masterElapsedSec = 0f;
                _currentSoloistSlotIndex = 0; _isGroupDanceActive = true;
                StepInternal(0f, 0f, driveCamera: true, immediateCamera: !Application.isPlaying);
                OnGroupDanceStateChanged?.Invoke(true);
            }
            else
            {
                _hangoutElapsedSec = 0f; _slot0LookAtCurrent = _slots.Count > 0 ? _slots[0].LookAtTarget : Vector2.zero;
                _isSharedRoomHangoutActive = true; StepSharedRoomHangout(0f);
                OnSharedRoomHangoutStateChanged?.Invoke(true);
            }
        }

        private void StepInternal(float masterElapsedSec, float dt, bool driveCamera, bool immediateCamera)
        {
            if (_isPoseFrozen) { RestoreFrozenPoseState(); return; }
            float bpm = ResolveEffectiveBpm();
            float beatPulse = SampleBeatPulse(masterElapsedSec, bpm, out float vocalEnergy, out int beatCount, out IReadOnlyList<float> eqBands);
            float tempoScale = (_activeKind == DanceRoutineKind.BuiltIn && _audioSource != null && _audioSource.IsMusicPlaying)
                ? Mathf.Clamp(_audioSource.DanceTempoScale, 0.75f, 1.35f) : 1.0f;

            for (int i = 0; i < _slots.Count; i++)
            {
                GroupDancerSlot slot = _slots[i];
                if (slot == null) continue;
                float dancerTime = ComputeDancerTimeSeconds(
                    masterElapsedSec, _activeOptions.SyncPattern, slot.RankFromCenter, _activeOptions.CanonBeatLag, bpm);
                if (i == 0) EvaluatePrimarySlot(slot, dancerTime, dt, tempoScale, beatPulse, vocalEnergy);
                else slot.Actor?.EvaluatePoseAtTime(
                    _activeKind, _activeOptions.RoutineId, dancerTime, dt, _activeVmdData,
                    (i == 1 && _partnerVrmaClip != null) ? _partnerVrmaClip : _activeVrmaClip,
                    _activeChoreography, tempoScale, slot.MirrorPose, beatPulse, vocalEnergy, beatCount);
            }

            _primaryContext?.BackdropController?.SetDanceAudioVisuals(beatPulse, eqBands);

            MiyukiCameraDirector camDir = _primaryContext?.CameraDirector;
            if (camDir == null) return;
            if (_activeOptions.CameraMode == GroupCameraMode.AutoSoloistCuts && _slots.Count > 0)
            {
                int nextSoloist = (Mathf.Max(0, Mathf.FloorToInt(masterElapsedSec * (bpm / 60f))) / 8) % _slots.Count;
                if (nextSoloist != _currentSoloistSlotIndex)
                {
                    _currentSoloistSlotIndex = nextSoloist;
                    OnSoloistChanged?.Invoke(_currentSoloistSlotIndex);
                }
                camDir.SetGroupSoloistTarget(GetSlotHipsWorldPosition(_currentSoloistSlotIndex));
            }
            else camDir.SetGroupSoloistTarget(null);

            if (driveCamera && !immediateCamera)
                camDir.StepDanceCamera(dt, masterElapsedSec, beatPulse, GetSlotHipsWorldPosition(_currentSoloistSlotIndex), _activeCameraVmdData);
        }

        private void EvaluatePrimarySlot(GroupDancerSlot slot, float dancerTime, float dt, float tempoScale, float beatPulse, float vocalEnergy)
        {
            IMiyukiAvatarPoseHost poseHost = _primaryContext?.PoseHost;
            MiyukiAvatarPoseCompositor comp = _primaryContext?.PoseCompositor;
            if (poseHost == null && comp == null) return;
            poseHost?.RestoreRestPosesPublic();
            if (poseHost == null) comp.RestoreRestPoses();

            LookAtInput? clipLookAt = null;
            string choreoExpr = null;
            if (_activeKind == DanceRoutineKind.ExternalVmd && _activeVmdData != null)
            {
                float hipsH = poseHost != null ? poseHost.RestHipsHeightMeters : comp.RestHipsHeightMeters;
                VmdMotionParser.EvaluateAtTime(_activeVmdData, dancerTime, hipsH, ref _vmdPoseScratch);
                GroupDanceLaunchOptions.ApplyEvaluatedVmdToRig(comp, poseHost, slot.RootTransform, _primaryContext.Animator, _primaryContext.Vrm10Instance, in _vmdPoseScratch);
            }
            else if (_activeKind == DanceRoutineKind.ExternalVrma && _activeVrmaClip != null)
            {
                float hipsH = poseHost != null ? poseHost.RestHipsHeightMeters : comp.RestHipsHeightMeters;
                _activeVrmaClip.EvaluateAtTime(dancerTime, hipsH, out Vector3 hipsOffset, _vrmaRotScratch, _exprScratch, out clipLookAt);
                GroupDanceLaunchOptions.ApplyEvaluatedVrmaToRig(comp, poseHost, slot.RootTransform, _primaryContext.Animator, _primaryContext.Vrm10Instance, hipsOffset, _vrmaRotScratch);
            }
            else
            {
                string clip = _activeOptions.RoutineId;
                float t = dancerTime;
                if (_activeKind == DanceRoutineKind.CustomChoreography && _activeChoreography?.slots != null && _activeChoreography.slots.Count > 0)
                {
                    ChoreographyMoveDefinition moveDef = GroupDanceLaunchOptions.EvaluateChoreographyAtTime(_activeChoreography, dancerTime, tempoScale, out t, out choreoExpr);
                    clip = moveDef.ClipName;
                }
                if (poseHost != null) poseHost.EvaluateBuiltInDanceClipAtTime(clip, t, false, 0f);
                else comp.EvaluateBuiltInDanceClipAtTime(clip, t, false, 0f);
            }

            if (slot.MirrorPose && comp != null)
                comp.MirrorCurrentPoseAcrossSagittalPlane(slot.RootTransform, _primaryContext.Animator, _primaryContext.Vrm10Instance, _activeKind == DanceRoutineKind.ExternalVrma);
            GroupDanceLaunchOptions.ApplyDanceFootGroundingAndFloorGuard(comp, poseHost, slot.RootTransform, _primaryContext.Vrm10Instance, dt, _activeKind == DanceRoutineKind.ExternalVmd && _vmdPoseScratch.HasAnyFootIk, stepTurnDamping: false);
            if (poseHost != null) ApplyPrimaryFacialForDance(poseHost, dt, dancerTime, beatPulse, vocalEnergy, clipLookAt, choreoExpr);

            if (comp != null && slot.RootTransform != null)
                _primaryContext?.ContactShadow?.UpdateContactShadows(slot.RootTransform, comp.LeftFootBone, comp.RightFootBone, comp.LeftToesBone, comp.RightToesBone,
                    poseHost != null && poseHost.IsDesktopOverlayMode, isSeated: false, comp.RestFootMinLocalY * comp.CurrentFootScaleRatio(slot.RootTransform));
        }

        private void ApplyPrimaryFacialForDance(
            IMiyukiAvatarPoseHost poseHost, float dt, float dancerTime, float beatPulse, float vocalEnergy, LookAtInput? clipLookAt, string choreoExpr)
        {
            GroupDanceLaunchOptions.PopulateBaseDanceFacialWeights(_activeKind, _activeVmdData, in _vmdPoseScratch, _activeVrmaClip, choreoExpr, beatPulse, 0.42f, 0.38f, _exprScratch, out _, out bool clipHasViseme);
            if (poseHost.SampleActiveSpeechVisemesForDance(dt, _speechVisemeScratch))
                foreach (var kvp in _speechVisemeScratch) _exprScratch[kvp.Key] = kvp.Value;
            else if (!clipHasViseme && vocalEnergy > 0.01f)
            { _exprScratch["aa"] = Mathf.Clamp01(vocalEnergy * 0.85f); _exprScratch["oh"] = Mathf.Clamp01(vocalEnergy * 0.30f * (0.5f + 0.5f * Mathf.Sin(dancerTime * 7.5f))); }
            poseHost.ApplyDanceFacialWeights(_exprScratch);
            poseHost.ApplyDanceVrmaLookAt(clipLookAt);
        }

        private float SampleBeatPulse(float masterElapsedSec, float bpm, out float vocalEnergy, out int beatCount, out IReadOnlyList<float> eqBands)
        {
            if (_audioSource != null && _audioSource.IsMusicPlaying)
            { vocalEnergy = _audioSource.VocalBandEnergy01; beatCount = _audioSource.BeatCount; eqBands = _audioSource.EqBands01; return _audioSource.BeatPulse01; }
            float beats = masterElapsedSec * (bpm / 60f);
            vocalEnergy = 0f; beatCount = Mathf.FloorToInt(beats); eqBands = null;
            return Mathf.Exp(-Mathf.Repeat(beats, 1.0f) * 5.2f);
        }

        private Vector3 GetSlotHipsWorldPosition(int slotIndex) =>
            GroupDanceLaunchOptions.ResolveSlotHipsWorldPosition(_slots, _primaryContext, slotIndex);

        private void EnsureBackupContainer()
        {
            if (_backupSquadContainer != null) return;
            var go = new GameObject("GroupDanceSquadBackups");
            go.transform.SetParent(transform, false); _backupSquadContainer = go.transform;
        }

        private void CleanupBackupsOnly() =>
            GroupDanceLaunchOptions.CleanupBackupSlots(_slots, _primaryContext, _backupSquadContainer, DestroySafe);

        private void SavePrimaryState()
        {
            if (_hasSavedPrimaryState || _primaryContext?.AvatarRoot == null) return;
            Transform tf = _primaryContext.AvatarRoot.transform;
            _savedPrimaryPos = tf.position; _savedPrimaryRot = tf.rotation; _savedPrimaryScale = tf.localScale;
            _savedPrimarySeatedMode = _primaryContext.PoseHost != null && _primaryContext.PoseHost.IsSeatedMode;
            _savedSuppressOutlines = MiyukiOutlineRenderFeature.SuppressOutlines;
            _changedPrimaryRenderStyle = false; _hasSavedPrimaryState = true;
        }

        private void RestorePrimaryState()
        {
            if (!_hasSavedPrimaryState) return;
            if (_primaryContext?.AvatarRoot != null) { Transform tf = _primaryContext.AvatarRoot.transform; tf.position = _savedPrimaryPos; tf.rotation = _savedPrimaryRot; tf.localScale = _savedPrimaryScale; }
            if (_primaryContext?.BridgeBehaviour is IMiyukiBridgeCommandTarget cmd)
            {
                cmd.SetLookAtTarget(0f, 0f, false); cmd.SetSpeaking(false); cmd.SetExpression("neutral"); cmd.SetViseme(null, 0f);
                if (_changedPrimaryRenderStyle) { cmd.SetAvatarRenderStyle(AvatarStyleProfileHelper.ModeAuto); _changedPrimaryRenderStyle = false; }
            }
            _primaryContext?.PoseHost?.ClearDanceFacialOverrides(); _primaryContext?.PoseHost?.RestoreRestPosesPublic();
            if (_savedPrimarySeatedMode) _primaryContext?.PoseHost?.SetSeatedMode(true);
            _primaryContext?.BackdropController?.SetDanceStage(false, _activeOptions.StageMode);
            MiyukiCameraDirector camDir = _primaryContext?.CameraDirector;
            if (camDir != null) { camDir.ClearGroupDanceFraming(); if (_enteredCameraDanceMode) { camDir.SetDanceMode(false, immediate: !Application.isPlaying); _enteredCameraDanceMode = false; } }
            GroupDanceLaunchOptions.RestorePrimaryStyleArbitration(_primaryContext, _urpRig, _savedSuppressOutlines);
            _hasSavedPrimaryState = false;
        }

        private void CancelPendingStart()
        {
            _startGeneration++;
            if (_startCts == null) return;
            try { _startCts.Cancel(); } catch (ObjectDisposedException) { /* Already disposed on shutdown. */ }
            _startCts.Dispose(); _startCts = null;
        }
        private void DisposeOwnedVrma() { if (_activeVrmaClip != null) { _activeVrmaClip.Dispose(); _activeVrmaClip = null; } if (_partnerVrmaClip != null) { _partnerVrmaClip.Dispose(); _partnerVrmaClip = null; } }
        private static void DestroySafe(GameObject go) { if (go != null) { if (Application.isPlaying) Destroy(go); else DestroyImmediate(go); } }
    }
}
