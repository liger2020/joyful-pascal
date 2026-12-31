using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Creative
{
    public readonly struct LiveConcertStateChangedEvent
    {
        public readonly ConcertRemoteAckSnapshot Snapshot;
        public readonly string StatusMessage;

        public LiveConcertStateChangedEvent(ConcertRemoteAckSnapshot snapshot, string statusMessage = null)
        {
            Snapshot = snapshot;
            StatusMessage = statusMessage ?? string.Empty;
        }
    }

    /// <summary>
    /// Feature #15 (C3) — Autonomous Live Concert Broadcast &amp; Room-Sync Stage Director.
    /// Registered as a non-module service via CompanionContext.RegisterService (preserving Modules.Count == 15).
    /// Orchestrates 3-song + Encore setlist, VRAM-capped GroupDanceDirector (12GB:5 / 8GB:3 / 6GB:2),
    /// U9 Squad Harmony backing vocals, MusicVideoDirectorService beat cuts, Spout2 + 4-stem broadcast health,
    /// rate-limited (&lt;= 10 Hz) local HTTPS DMX pulses shared with C2/C6, and encrypted v3 Android remote commands.
    /// Yields immediately to Option 1 ASMR Head-Rest, Fullscreen DND, and Longevity ColdHibernated.
    /// </summary>
    public sealed class LiveConcertDirectorService : IDisposable
    {
        private readonly MiyukiUnityBridge _bridge;
        private readonly CharacterRosterService _rosterService;
        private readonly MiyukiSoundscapeMixer _soundscapeMixer;
        private readonly MiyukiSingingService _singingService;
        private readonly MusicVideoDirectorService _mvDirector;
        private readonly VirtualCameraOutputService _vcamService;
        private readonly AudioStemRoutingService _stemRouter;
        private readonly IGpuVramBudgetScheduler _vramScheduler;
        private readonly MiyukiLongevityService _longevityService;
        private readonly LocalAmbientHearthClient _ambientHearth;
        private readonly bool _ownsAmbientHearth;
        private readonly Func<FlowGuardianPreferences> _hearthConfigProvider;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _isAsmrProbe;
        private readonly Func<bool> _isDndProbe;

        private readonly object _stateGate = new object();
        private readonly ConcurrentQueue<ConcertRemoteCommand> _remoteQueue = new ConcurrentQueue<ConcertRemoteCommand>();

        private LiveConcertPhase _phase = LiveConcertPhase.Idle;
        private LiveConcertPhase _pausedFromPhase = LiveConcertPhase.Performing;
        private int _setlistIndex;
        private float _countdownRemainingSec;
        private float _trackElapsedSec;
        private float _hypeMeter01;
        private string _activeFormation = "VShape";
        private string _activeSyncPattern = "Unison";
        private int _activeDancerCount = 3;
        private int _maxDancersForVram = 5;
        private bool _vocalsEnabled = true;
        private bool _dmxEnabled;
        private bool _stageActivatedForCurrentShow;
        private bool _concertStartedAudio;
        private bool _sentExternalDmxPulse;
        private bool _pendingVramReclamp;
        private double _lastDmxCheckEpochSec = double.NegativeInfinity;
        private double _lastBassBurstEpochSec = double.NegativeInfinity;
        private string _lastDmxStatus = "DMX Off";
        private string _lastRemoteSummary = "Remote Standby";
        private string _statusMessage = "Live Concert Ready";
        private LiveConcertDmxFrame _lastDmxFrame;
        private bool _disposed;

        private readonly List<Action> _busUnsubs = new List<Action>(4);

        public LiveConcertDirectorService(
            MiyukiUnityBridge bridge,
            CharacterRosterService rosterService,
            MiyukiSoundscapeMixer soundscapeMixer,
            MiyukiSingingService singingService = null,
            MusicVideoDirectorService mvDirector = null,
            VirtualCameraOutputService vcamService = null,
            AudioStemRoutingService stemRouter = null,
            IGpuVramBudgetScheduler vramScheduler = null,
            MiyukiLongevityService longevityService = null,
            LocalAmbientHearthClient ambientHearth = null,
            Func<FlowGuardianPreferences> hearthConfigProvider = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            Func<bool> isAsmrProbe = null,
            Func<bool> isDndProbe = null)
        {
            _bridge = bridge;
            _rosterService = rosterService;
            _soundscapeMixer = soundscapeMixer;
            _singingService = singingService;
            _mvDirector = mvDirector;
            _vcamService = vcamService;
            _stemRouter = stemRouter;
            _vramScheduler = vramScheduler;
            _longevityService = longevityService;
            _ambientHearth = ambientHearth ?? new LocalAmbientHearthClient();
            _ownsAmbientHearth = ambientHearth == null;
            _hearthConfigProvider = hearthConfigProvider;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _isAsmrProbe = isAsmrProbe ?? (() => _bridge != null && _bridge.IsAsmrHeadRestActive);
            _isDndProbe = isDndProbe ?? (() => false);

            int initialCap = QueryCurrentMaxDancersOutsideLock(out _);
            lock (_stateGate)
            {
                _maxDancersForVram = initialCap;
                if (_activeDancerCount > _maxDancersForVram)
                {
                    LiveConcertSolver.ClampFormationAndSquadCount(
                        _activeFormation, _activeDancerCount, _maxDancersForVram,
                        out _activeFormation, out _activeDancerCount);
                }
            }

            if (_eventBus != null)
            {
                Action<VramBudgetChangedEvent> onVram = _ => HandleHardwareCapChanged();
                Action<LongevityStateChangedEvent> onLon = _ => HandleHardwareCapChanged();
                Action<FullscreenDndChangedEvent> onDnd = evt => { if (evt.IsSuppressed) HandleFullscreenDndEntered(); };
                _eventBus.Subscribe(onVram);
                _eventBus.Subscribe(onLon);
                _eventBus.Subscribe(onDnd);
                _busUnsubs.Add(() => _eventBus?.Unsubscribe(onVram));
                _busUnsubs.Add(() => _eventBus?.Unsubscribe(onLon));
                _busUnsubs.Add(() => _eventBus?.Unsubscribe(onDnd));
            }
        }

        public LiveConcertPhase Phase { get { lock (_stateGate) return _phase; } }

        public bool IsConcertActive
        {
            get
            {
                lock (_stateGate)
                {
                    return _phase == LiveConcertPhase.Countdown ||
                           _phase == LiveConcertPhase.Performing ||
                           _phase == LiveConcertPhase.Encore;
                }
            }
        }

        public bool IsHoldingStageResources
        {
            get
            {
                lock (_stateGate)
                {
                    return _phase == LiveConcertPhase.Countdown ||
                           _phase == LiveConcertPhase.Performing ||
                           _phase == LiveConcertPhase.Encore ||
                           _phase == LiveConcertPhase.Paused;
                }
            }
        }

        public int ActiveSetlistIndex { get { lock (_stateGate) return _setlistIndex; } }
        public int MaxDancersForVram { get { lock (_stateGate) return _maxDancersForVram; } }
        public int ActiveDancerCount { get { lock (_stateGate) return _activeDancerCount; } }
        public string ActiveFormation { get { lock (_stateGate) return _activeFormation; } }
        public string ActiveSyncPattern { get { lock (_stateGate) return _activeSyncPattern; } }
        public bool VocalsEnabled { get { lock (_stateGate) return _vocalsEnabled; } }
        public bool DmxEnabled { get { lock (_stateGate) return _dmxEnabled; } }
        public float HypeMeter01 { get { lock (_stateGate) return _hypeMeter01; } }
        public string StatusMessage { get { lock (_stateGate) return _statusMessage; } }
        public string LastDmxStatus { get { lock (_stateGate) return _lastDmxStatus; } }
        public string LastRemoteSummary { get { lock (_stateGate) return _lastRemoteSummary; } }
        public LiveConcertDmxFrame LastDmxFrame { get { lock (_stateGate) return _lastDmxFrame; } }

        public LiveConcertSetlistEntry CurrentEntry
        {
            get
            {
                lock (_stateGate)
                {
                    return LiveConcertCatalog.GetSetlistEntry(_setlistIndex, _phase == LiveConcertPhase.Encore);
                }
            }
        }

        public ConcertRemoteAckSnapshot BuildAckSnapshot(bool accepted = true, string error = "")
        {
            // Keep _stateGate strictly a leaf lock: probe sibling services outside _stateGate.
            bool spoutActive = _vcamService != null && (_vcamService.Status.ZeroCopySpoutActive || _vcamService.Status.IsRunning);
            bool stemsActive = _stemRouter != null && _stemRouter.IsRoutingActive;
            long nowUtcMs = _clock.UtcNowMs;

            lock (_stateGate)
            {
                bool isEncore = _phase == LiveConcertPhase.Encore ||
                                (_phase == LiveConcertPhase.Paused && _pausedFromPhase == LiveConcertPhase.Encore);
                LiveConcertSetlistEntry entry = LiveConcertCatalog.GetSetlistEntry(_setlistIndex, isEncore);
                return new ConcertRemoteAckSnapshot
                {
                    accepted = accepted,
                    error = error ?? string.Empty,
                    phase = _phase.ToString(),
                    setlistIndex = _setlistIndex,
                    trackTitle = entry.Title,
                    bpm = entry.Bpm,
                    activeFormation = _activeFormation,
                    activeSyncPattern = _activeSyncPattern,
                    activeDancerCount = _activeDancerCount,
                    maxDancersForVram = _maxDancersForVram,
                    vramTierLabel = LiveConcertSolver.FormatVramCapBadge(_maxDancersForVram),
                    vocalsEnabled = _vocalsEnabled,
                    spoutActive = spoutActive,
                    stemsActive = stemsActive,
                    dmxEnabled = _dmxEnabled,
                    hypeMeter01 = _hypeMeter01,
                    serverUtcMs = nowUtcMs
                };
            }
        }

        public bool StartConcert(int setlistIndex = 0, bool skipCountdown = false)
        {
            if (_disposed) return false;
            int cap = QueryCurrentMaxDancersOutsideLock(out bool coldHibernated);
            if (_isAsmrProbe() || _isDndProbe() || coldHibernated)
            {
                lock (_stateGate)
                {
                    _phase = LiveConcertPhase.Yielded;
                    _statusMessage = _isAsmrProbe()
                        ? "Live Concert yielded to ASMR Head-Rest"
                        : (coldHibernated ? "Live Concert yielded to Cold Hibernation" : "Live Concert yielded to Fullscreen DND");
                }
                PublishStateChanged();
                return false;
            }

            LiveConcertSetlistEntry entry;
            string clampedFormation;
            string syncPattern;
            int clampedCount;
            bool vocalsOn;
            lock (_stateGate)
            {
                _maxDancersForVram = cap;
                _setlistIndex = ((setlistIndex % LiveConcertCatalog.MainSetlist.Length) + LiveConcertCatalog.MainSetlist.Length) % LiveConcertCatalog.MainSetlist.Length;
                entry = LiveConcertCatalog.GetSetlistEntry(_setlistIndex, isEncore: false);
                LiveConcertSolver.ClampFormationAndSquadCount(
                    entry.DefaultFormation,
                    _maxDancersForVram,
                    _maxDancersForVram,
                    out clampedFormation,
                    out clampedCount);
                _activeFormation = clampedFormation;
                _activeSyncPattern = entry.DefaultSyncPattern;
                syncPattern = _activeSyncPattern;
                _activeDancerCount = clampedCount;
                _trackElapsedSec = 0f;
                _hypeMeter01 = 0.25f;
                _stageActivatedForCurrentShow = skipCountdown;
                _pausedFromPhase = LiveConcertPhase.Performing;
                _countdownRemainingSec = skipCountdown ? 0f : LiveConcertSolver.CountdownDurationSec;
                _phase = skipCountdown ? LiveConcertPhase.Performing : LiveConcertPhase.Countdown;
                vocalsOn = _vocalsEnabled;
                _statusMessage = skipCountdown
                    ? $"LIVE: {entry.Title} ({_activeDancerCount}D · {_activeFormation})"
                    : $"Countdown (3s) -> {entry.Title}";
            }

            if (skipCountdown)
            {
                ActivateCurrentStageTrack(entry, clampedFormation, clampedCount, syncPattern, vocalsOn);
            }
            PublishStateChanged();
            return true;
        }

        public bool PauseConcert()
        {
            bool changed;
            lock (_stateGate)
            {
                if (_phase != LiveConcertPhase.Performing && _phase != LiveConcertPhase.Encore && _phase != LiveConcertPhase.Countdown)
                    return false;
                _pausedFromPhase = _phase;
                _phase = LiveConcertPhase.Paused;
                _statusMessage = "Live Concert Paused";
                changed = true;
            }
            if (changed)
            {
                _mvDirector?.StopDirector();
                _singingService?.StopSinging("Concert paused");
                if (_soundscapeMixer != null && _soundscapeMixer.IsPlaying) _soundscapeMixer.TogglePlayPause();
                _rosterService?.Director?.SetPoseFrozen(true);
                RevertExternalDmxIfSent();
                PublishStateChanged();
            }
            return changed;
        }

        public bool ResumeConcert()
        {
            if (_disposed) return false;
            QueryCurrentMaxDancersOutsideLock(out bool coldHibernated);
            if (_isAsmrProbe() || _isDndProbe() || coldHibernated) return false;

            LiveConcertSetlistEntry entry;
            bool vocals;
            bool needsFullActivation;
            string formation;
            int dancerCount;
            string syncPattern;
            lock (_stateGate)
            {
                if (_phase != LiveConcertPhase.Paused) return false;
                LiveConcertPhase targetPhase = _pausedFromPhase == LiveConcertPhase.Encore
                    ? LiveConcertPhase.Encore
                    : LiveConcertPhase.Performing;
                _phase = targetPhase;
                entry = LiveConcertCatalog.GetSetlistEntry(_setlistIndex, isEncore: targetPhase == LiveConcertPhase.Encore);
                vocals = _vocalsEnabled;
                needsFullActivation = !_stageActivatedForCurrentShow;
                if (needsFullActivation) _stageActivatedForCurrentShow = true;
                formation = _activeFormation;
                dancerCount = _activeDancerCount;
                syncPattern = _activeSyncPattern;
                _statusMessage = targetPhase == LiveConcertPhase.Encore
                    ? $"ENCORE: {entry.Title} ({_activeDancerCount}D · {_activeFormation})"
                    : $"LIVE: {entry.Title} ({_activeDancerCount}D · {_activeFormation})";
            }

            if (needsFullActivation)
            {
                ActivateCurrentStageTrack(entry, formation, dancerCount, syncPattern, vocals);
            }
            else
            {
                _rosterService?.Director?.SetPoseFrozen(false);
                if (_soundscapeMixer != null && !_soundscapeMixer.IsPlaying) _soundscapeMixer.TogglePlayPause();
                _mvDirector?.SetTimelineMode(false);
                _mvDirector?.StartDirector(entry.MvPresetId, startSoloDanceIfInactive: false);
                if (vocals && _singingService != null && !_singingService.IsSinging)
                {
                    _singingService.StartSinging(entry.SingingSongId, syncBackingTrack: false);
                }
            }
            PublishStateChanged();
            return true;
        }

        public void StopConcert(string reason = null)
        {
            bool wasHolding;
            bool startedAudio;
            lock (_stateGate)
            {
                wasHolding = _phase != LiveConcertPhase.Idle;
                startedAudio = _concertStartedAudio;
                _phase = LiveConcertPhase.Idle;
                _pausedFromPhase = LiveConcertPhase.Performing;
                _countdownRemainingSec = 0f;
                _trackElapsedSec = 0f;
                _hypeMeter01 = 0f;
                _stageActivatedForCurrentShow = false;
                _concertStartedAudio = false;
                _pendingVramReclamp = false;
                _statusMessage = string.IsNullOrWhiteSpace(reason) ? "Live Concert Ready" : reason;
            }

            if (wasHolding)
            {
                _mvDirector?.StopDirector();
                _singingService?.StopSinging(reason ?? "Concert ended");
                if (_soundscapeMixer != null)
                {
                    _soundscapeMixer.ClearDanceTrackLoopOverride();
                    if (startedAudio && _soundscapeMixer.IsPlaying)
                    {
                        _soundscapeMixer.TogglePlayPause();
                    }
                }
                if (_rosterService != null && _rosterService.IsGroupDanceActive)
                {
                    _rosterService.Director?.SetPoseFrozen(false);
                    _rosterService.StopGroupDance();
                }
                RevertExternalDmxIfSent();
            }
            PublishStateChanged();
        }

        public bool NextTrack(int? explicitSetlistIndex = null)
        {
            if (_disposed) return false;
            int cap = QueryCurrentMaxDancersOutsideLock(out bool coldHibernated);
            if (_isAsmrProbe() || _isDndProbe() || coldHibernated) return false;

            LiveConcertSetlistEntry nextEntry;
            string clampedFormation;
            string syncPattern;
            int clampedCount;
            bool vocalsOn;
            lock (_stateGate)
            {
                _maxDancersForVram = cap;
                _setlistIndex = explicitSetlistIndex.HasValue
                    ? ((explicitSetlistIndex.Value % LiveConcertCatalog.MainSetlist.Length) + LiveConcertCatalog.MainSetlist.Length) % LiveConcertCatalog.MainSetlist.Length
                    : (_setlistIndex + 1) % LiveConcertCatalog.MainSetlist.Length;
                nextEntry = LiveConcertCatalog.GetSetlistEntry(_setlistIndex, isEncore: false);
                LiveConcertSolver.ClampFormationAndSquadCount(
                    nextEntry.DefaultFormation, _maxDancersForVram, _maxDancersForVram,
                    out clampedFormation, out clampedCount);
                _activeFormation = clampedFormation;
                _activeSyncPattern = nextEntry.DefaultSyncPattern;
                syncPattern = _activeSyncPattern;
                _activeDancerCount = clampedCount;
                _trackElapsedSec = 0f;
                _stageActivatedForCurrentShow = true;
                _pausedFromPhase = LiveConcertPhase.Performing;
                _phase = LiveConcertPhase.Performing;
                vocalsOn = _vocalsEnabled;
                _statusMessage = $"LIVE: {nextEntry.Title} ({_activeDancerCount}D · {_activeFormation})";
            }

            TransitionActiveStageToTrack(nextEntry, clampedFormation, clampedCount, syncPattern, vocalsOn);
            PublishStateChanged();
            return true;
        }

        public bool TriggerEncore()
        {
            if (_disposed) return false;
            int cap = QueryCurrentMaxDancersOutsideLock(out bool coldHibernated);
            if (_isAsmrProbe() || _isDndProbe() || coldHibernated) return false;

            LiveConcertSetlistEntry encore = LiveConcertCatalog.EncoreEntry;
            string clampedFormation;
            string syncPattern;
            int clampedCount;
            bool vocalsOn;
            lock (_stateGate)
            {
                _maxDancersForVram = cap;
                LiveConcertSolver.ClampFormationAndSquadCount(
                    encore.DefaultFormation, _maxDancersForVram, _maxDancersForVram,
                    out clampedFormation, out clampedCount);
                _activeFormation = clampedFormation;
                _activeSyncPattern = encore.DefaultSyncPattern;
                syncPattern = _activeSyncPattern;
                _activeDancerCount = clampedCount;
                _trackElapsedSec = 0f;
                _hypeMeter01 = 1.0f;
                _stageActivatedForCurrentShow = true;
                _pausedFromPhase = LiveConcertPhase.Encore;
                _phase = LiveConcertPhase.Encore;
                vocalsOn = _vocalsEnabled;
                _statusMessage = $"ENCORE: {encore.Title} ({_activeDancerCount}D · {_activeFormation})";
            }

            TransitionActiveStageToTrack(encore, clampedFormation, clampedCount, syncPattern, vocalsOn);
            TriggerStageBurstIfAllowed(1.0f, 3);
            PublishStateChanged();
            return true;
        }

        public bool SetLiveFormation(string requestedFormation)
        {
            int cap = QueryCurrentMaxDancersOutsideLock(out _);
            string clampedFormation;
            string syncPattern;
            int clampedCount;
            bool needSquadResize;
            bool active;
            LiveConcertSetlistEntry entry;
            lock (_stateGate)
            {
                _maxDancersForVram = cap;
                LiveConcertSolver.ClampFormationAndSquadCount(
                    requestedFormation,
                    _activeDancerCount,
                    _maxDancersForVram,
                    out clampedFormation,
                    out clampedCount);
                needSquadResize = clampedCount != _activeDancerCount;
                _activeFormation = clampedFormation;
                _activeDancerCount = clampedCount;
                syncPattern = _activeSyncPattern;
                active = _phase == LiveConcertPhase.Performing || _phase == LiveConcertPhase.Encore;
                entry = LiveConcertCatalog.GetSetlistEntry(_setlistIndex, _phase == LiveConcertPhase.Encore);
                _statusMessage = $"Formation -> {clampedFormation} ({clampedCount}D · {LiveConcertSolver.FormatVramCapBadge(_maxDancersForVram)})";
            }

            if (active && _rosterService?.Director != null && _rosterService.IsGroupDanceActive)
            {
                bool directorCountMatches = _rosterService.Director.ActiveDancerCount == clampedCount;
                if (!needSquadResize && directorCountMatches && Enum.TryParse(clampedFormation, true, out GroupFormationPreset preset))
                {
                    _rosterService.Director.UpdateLiveFormationAndSync(formationOverride: preset);
                }
                else
                {
                    // Resize dancer squad cleanly WITHOUT restarting music or vocals!
                    RebuildSquadOnly(entry, clampedFormation, clampedCount, syncPattern);
                }
            }
            PublishStateChanged();
            return true;
        }

        public bool SetLiveSyncPattern(string requestedSync)
        {
            string canonical = LiveConcertSolver.NormalizeSyncPattern(requestedSync);
            bool active;
            lock (_stateGate)
            {
                _activeSyncPattern = canonical;
                active = _phase == LiveConcertPhase.Performing || _phase == LiveConcertPhase.Encore;
                _statusMessage = $"Sync Pattern -> {canonical}";
            }

            if (active && _rosterService?.Director != null && _rosterService.IsGroupDanceActive &&
                Enum.TryParse(canonical, true, out GroupSyncPattern parsed))
            {
                _rosterService.Director.UpdateLiveFormationAndSync(syncPatternOverride: parsed);
            }
            PublishStateChanged();
            return true;
        }

        public bool TriggerCameraCut()
        {
            if (_disposed || _isAsmrProbe()) return false;
            bool cut = _mvDirector != null && _mvDirector.ForceNextCameraCut();
            if (!cut && _mvDirector != null && IsConcertActive)
            {
                _mvDirector.CyclePreset();
                cut = true;
            }
            lock (_stateGate)
            {
                _statusMessage = cut ? "Manual Beat Camera Cut!" : "Camera Cut (director standby)";
            }
            PublishStateChanged();
            return cut;
        }

        public void TriggerHypePulse()
        {
            if (_disposed || _isAsmrProbe()) return;
            lock (_stateGate)
            {
                _hypeMeter01 = Mathf.Clamp01(_hypeMeter01 + 0.45f);
                _statusMessage = "Hype Pulse! Stage Burst Active";
            }
            TriggerStageBurstIfAllowed(0.95f, 3);
            PublishStateChanged();
        }

        public void SetVocalsEnabled(bool enabled)
        {
            bool active;
            LiveConcertSetlistEntry entry;
            lock (_stateGate)
            {
                _vocalsEnabled = enabled;
                active = _phase == LiveConcertPhase.Performing || _phase == LiveConcertPhase.Encore;
                entry = LiveConcertCatalog.GetSetlistEntry(_setlistIndex, _phase == LiveConcertPhase.Encore);
            }

            if (active && _singingService != null)
            {
                if (enabled && !_singingService.IsSinging) _singingService.StartSinging(entry.SingingSongId, syncBackingTrack: false);
                else if (!enabled && _singingService.IsSinging) _singingService.StopSinging("Concert vocals muted");
            }
            PublishStateChanged();
        }

        public void SetDmxEnabled(bool enabled)
        {
            lock (_stateGate)
            {
                _dmxEnabled = enabled;
                _lastDmxStatus = enabled ? "DMX Armed (<= 10 Hz)" : "DMX Off";
            }
            if (!enabled) RevertExternalDmxIfSent();
            PublishStateChanged();
        }

        /// <summary>
        /// Thread-safe network entry point invoked by <see cref="LanContinuousMeshSyncService"/>.
        /// Validates strictly against the fail-closed remote command allowlist (&lt;= 4 KB), enqueues
        /// Unity mutations for main-thread execution inside <see cref="Tick"/>, and returns an immediate
        /// projected post-command ACK snapshot so the Android backstage remote updates on the first tap.
        /// Never calls Unity APIs on socket threads.
        /// </summary>
        public string HandleRemoteCommandJson(string peerId, string rawJson)
        {
            if (_disposed)
            {
                return SerializeAck(BuildAckSnapshot(accepted: false, error: "Live Concert service disposed."));
            }

            string safePeer = LiveConcertSolver.IsSafeAsciiToken(peerId, 64) ? peerId : "paired-peer";
            int byteCount = Encoding.UTF8.GetByteCount(rawJson ?? string.Empty);
            if (byteCount > LiveConcertSolver.MaxRemoteCommandJsonBytes)
            {
                return SerializeAck(BuildAckSnapshot(accepted: false, error: "Payload exceeds 4 KB cap."));
            }

            if (!MiniJson.TryDeserialize(rawJson ?? string.Empty, out object parsed, out _) ||
                parsed is not Dictionary<string, object> dict)
            {
                return SerializeAck(BuildAckSnapshot(accepted: false, error: "Malformed concert remote JSON."));
            }

            string verb = dict.TryGetValue("verb", out object vObj) ? vObj?.ToString() : string.Empty;
            string arg = dict.TryGetValue("arg", out object aObj) ? aObj?.ToString() : string.Empty;

            if (!LiveConcertSolver.TryValidateRemoteCommand(verb, arg, byteCount, out ConcertRemoteCommand cmd, out string err))
            {
                return SerializeAck(BuildAckSnapshot(accepted: false, error: err));
            }

            bool isStartOrStageVerb = cmd.Verb != ConcertRemoteCommandVerb.StatusPoll &&
                                      cmd.Verb != ConcertRemoteCommandVerb.Stop &&
                                      cmd.Verb != ConcertRemoteCommandVerb.Pause;
            if (isStartOrStageVerb && (_isAsmrProbe() || _isDndProbe()))
            {
                return SerializeAck(BuildAckSnapshot(accepted: false, error: "Concert yielded to ASMR or Fullscreen DND."));
            }

            ConcertRemoteAckSnapshot projected = ProjectAckSnapshotForCommand(cmd);
            if (cmd.Verb != ConcertRemoteCommandVerb.StatusPoll)
            {
                _remoteQueue.Enqueue(cmd);
                lock (_stateGate)
                {
                    _lastRemoteSummary = $"Remote [{safePeer}]: {cmd.Verb}{(string.IsNullOrEmpty(cmd.Arg) ? "" : " " + cmd.Arg)}";
                }
            }
            else
            {
                lock (_stateGate)
                {
                    _lastRemoteSummary = $"Remote [{safePeer}]: Connected";
                }
            }

            return SerializeAck(projected);
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;

            // 1. Drain authenticated remote commands strictly on Unity's main thread
            int processed = 0;
            while (processed < 8 && _remoteQueue.TryDequeue(out ConcertRemoteCommand cmd))
            {
                processed++;
                ExecuteRemoteCommandOnMainThread(cmd);
            }

            // 2. Yield immediately to Option 1 ASMR Head-Rest, Fullscreen DND, or Cold Hibernation
            //    even if currently Paused (frozen dancers/stage still hold resources!)
            QueryCurrentMaxDancersOutsideLock(out bool coldHibernated);
            if (IsHoldingStageResources && (_isAsmrProbe() || _isDndProbe() || coldHibernated))
            {
                string reason = _isAsmrProbe()
                    ? "Yielded to Option 1 ASMR Head-Rest"
                    : (coldHibernated ? "Yielded to Cold Hibernation" : "Yielded to Fullscreen DND");
                StopConcert(reason);
                lock (_stateGate) { _phase = LiveConcertPhase.Yielded; }
                PublishStateChanged();
                return;
            }

            // 3. Apply live VRAM/Longevity dancer cap reduction if triggered mid-show WITHOUT restarting audio
            bool doReclamp = false;
            string reclampForm = "Duo";
            string reclampSync = "Unison";
            int reclampCount = 2;
            LiveConcertSetlistEntry reclampEntry = null;
            int currentDirectorDancers = _rosterService?.Director != null && _rosterService.IsGroupDanceActive
                ? _rosterService.Director.ActiveDancerCount
                : -1;
            lock (_stateGate)
            {
                if (_pendingVramReclamp)
                {
                    _pendingVramReclamp = false;
                    if (_phase == LiveConcertPhase.Performing || _phase == LiveConcertPhase.Encore)
                    {
                        LiveConcertSolver.ClampFormationAndSquadCount(
                            _activeFormation, _activeDancerCount, _maxDancersForVram,
                            out reclampForm, out reclampCount);
                        bool countDiff = reclampCount != _activeDancerCount ||
                                         (currentDirectorDancers > 0 && currentDirectorDancers != reclampCount);
                        if (countDiff || !string.Equals(reclampForm, _activeFormation, StringComparison.OrdinalIgnoreCase))
                        {
                            _activeFormation = reclampForm;
                            _activeDancerCount = reclampCount;
                            reclampSync = _activeSyncPattern;
                            reclampEntry = LiveConcertCatalog.GetSetlistEntry(_setlistIndex, _phase == LiveConcertPhase.Encore);
                            _statusMessage = $"VRAM Cap -> {reclampForm} ({reclampCount}D · {LiveConcertSolver.FormatVramCapBadge(_maxDancersForVram)})";
                            doReclamp = true;
                        }
                    }
                }
            }
            if (doReclamp && reclampEntry != null)
            {
                RebuildSquadOnly(reclampEntry, reclampForm, reclampCount, reclampSync);
                PublishStateChanged();
            }

            float dt = Mathf.Clamp(deltaTime, 0f, 0.25f);
            LiveConcertPhase curPhase;
            LiveConcertSetlistEntry entry;
            bool advanceToPerforming = false;
            bool autoNextTrack = false;
            bool autoFinale = false;
            float hypeNow;
            bool dmxOn;
            float elapsedSnap;
            string snapFormation;
            string snapSync;
            int snapDancers;
            bool snapVocals;

            lock (_stateGate)
            {
                curPhase = _phase;
                entry = LiveConcertCatalog.GetSetlistEntry(_setlistIndex, curPhase == LiveConcertPhase.Encore);
                _hypeMeter01 = Mathf.Max(0f, _hypeMeter01 - dt * 0.14f);
                hypeNow = _hypeMeter01;
                dmxOn = _dmxEnabled;

                if (curPhase == LiveConcertPhase.Countdown)
                {
                    _countdownRemainingSec -= dt;
                    if (_countdownRemainingSec <= 0f)
                    {
                        _countdownRemainingSec = 0f;
                        _phase = LiveConcertPhase.Performing;
                        _stageActivatedForCurrentShow = true;
                        _statusMessage = $"LIVE: {entry.Title} ({_activeDancerCount}D · {_activeFormation})";
                        advanceToPerforming = true;
                    }
                }
                else if (curPhase == LiveConcertPhase.Performing || curPhase == LiveConcertPhase.Encore)
                {
                    _trackElapsedSec += dt;
                    if (_trackElapsedSec >= entry.DurationSeconds)
                    {
                        if (curPhase == LiveConcertPhase.Encore || _setlistIndex + 1 >= LiveConcertCatalog.MainSetlist.Length)
                        {
                            autoFinale = true;
                        }
                        else
                        {
                            autoNextTrack = true;
                        }
                    }
                }

                elapsedSnap = _trackElapsedSec;
                snapFormation = _activeFormation;
                snapSync = _activeSyncPattern;
                snapDancers = _activeDancerCount;
                snapVocals = _vocalsEnabled;
            }

            if (advanceToPerforming)
            {
                ActivateCurrentStageTrack(entry, snapFormation, snapDancers, snapSync, snapVocals);
                PublishStateChanged();
                return;
            }
            if (autoNextTrack)
            {
                NextTrack();
                return;
            }
            if (autoFinale)
            {
                StopConcert("Concert Finale Complete!");
                lock (_stateGate) { _phase = LiveConcertPhase.Finale; }
                PublishStateChanged();
                return;
            }

            if (curPhase != LiveConcertPhase.Performing && curPhase != LiveConcertPhase.Encore)
            {
                _ambientHearth?.PollCompletedRequest();
                return;
            }

            // 4. Beat-locked DMX & cel-safe virtual stage lighting pulse (<= 10 Hz, UTC epoch shared with C2 & C6)
            double nowEpochSec = _clock.UtcNowMs / 1000.0;
            float beatFloat = Mathf.Max(0f, elapsedSnap) * (entry.Bpm / 60f);
            float beatFrac = beatFloat - Mathf.Floor(beatFloat);
            float beatPulse01 = Mathf.Exp(-beatFrac * 4.5f);

            bool canWriteGlobals = MiyukiAvatarContext.CanWriteGlobals(_bridge?.AvatarContext);
            bool baselineLocked = _bridge?.EnvironmentDirector != null && _bridge.EnvironmentDirector.IsStudioBaselineLockedPublic;
            bool extLighting = _bridge?.EnvironmentDirector != null && _bridge.EnvironmentDirector.ExternalLightingOverrideActive;

            LiveConcertDmxFrame dmxFrame = LiveConcertSolver.ComputeBeatDmxFrame(
                entry, beatFloat, beatPulse01, hypeNow,
                isEncore: curPhase == LiveConcertPhase.Encore,
                canWriteGlobals: canWriteGlobals,
                isStudioBaselineLocked: baselineLocked,
                externalLightingOverrideActive: extLighting);

            lock (_stateGate) { _lastDmxFrame = dmxFrame; }

            if (dmxFrame.IsBassDrop && (nowEpochSec - _lastBassBurstEpochSec) >= 0.45)
            {
                _lastBassBurstEpochSec = nowEpochSec;
                TriggerStageBurstIfAllowed(dmxFrame.StageBurstIntensity01, curPhase == LiveConcertPhase.Encore ? 3 : 2);
            }

            if (dmxOn && LiveConcertSolver.CanSendDmxPulse(nowEpochSec, _lastDmxCheckEpochSec))
            {
                _lastDmxCheckEpochSec = nowEpochSec;
                FlowGuardianPreferences hearthCfg = _hearthConfigProvider?.Invoke();
                if (hearthCfg != null && hearthCfg.ambientHearthEnabled && !string.IsNullOrWhiteSpace(hearthCfg.ambientHearthHost))
                {
                    bool sent = _ambientHearth.TrySendConcertDmxPulse(
                        enabled: true,
                        rawHost: hearthCfg.ambientHearthHost,
                        port: hearthCfg.ambientHearthPort,
                        pinnedCertSha256: hearthCfg.ambientHearthPinnedCertSha256,
                        frame: in dmxFrame,
                        nowEpochSec: nowEpochSec,
                        out string dmxStatus);
                    lock (_stateGate)
                    {
                        if (sent) _sentExternalDmxPulse = true;
                        _lastDmxStatus = dmxStatus;
                    }
                }
                else
                {
                    lock (_stateGate)
                    {
                        _lastDmxStatus = $"Virtual Stage RGB({dmxFrame.Red255},{dmxFrame.Green255},{dmxFrame.Blue255}) <=10Hz";
                    }
                }
            }
            _ambientHearth?.PollCompletedRequest();
        }

        private ConcertRemoteAckSnapshot ProjectAckSnapshotForCommand(ConcertRemoteCommand cmd)
        {
            ConcertRemoteAckSnapshot snap = BuildAckSnapshot(accepted: true, error: string.Empty);
            switch (cmd.Verb)
            {
                case ConcertRemoteCommandVerb.Play:
                    if (string.Equals(snap.phase, "Paused", StringComparison.OrdinalIgnoreCase))
                    {
                        LiveConcertPhase target;
                        lock (_stateGate) target = _pausedFromPhase == LiveConcertPhase.Encore ? LiveConcertPhase.Encore : LiveConcertPhase.Performing;
                        snap.phase = target.ToString();
                    }
                    else
                    {
                        int idx = ResolveSetlistIndexArg(cmd.Arg, 0);
                        LiveConcertSetlistEntry entry = LiveConcertCatalog.GetSetlistEntry(idx, isEncore: false);
                        LiveConcertSolver.ClampFormationAndSquadCount(entry.DefaultFormation, snap.maxDancersForVram, snap.maxDancersForVram, out string f, out int c);
                        snap.phase = LiveConcertPhase.Performing.ToString();
                        snap.setlistIndex = idx;
                        snap.trackTitle = entry.Title;
                        snap.bpm = entry.Bpm;
                        snap.activeFormation = f;
                        snap.activeSyncPattern = entry.DefaultSyncPattern;
                        snap.activeDancerCount = c;
                        snap.hypeMeter01 = 0.25f;
                    }
                    break;
                case ConcertRemoteCommandVerb.Pause:
                    if (string.Equals(snap.phase, "Performing", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(snap.phase, "Encore", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(snap.phase, "Countdown", StringComparison.OrdinalIgnoreCase))
                    {
                        snap.phase = LiveConcertPhase.Paused.ToString();
                    }
                    break;
                case ConcertRemoteCommandVerb.Stop:
                    snap.phase = LiveConcertPhase.Idle.ToString();
                    snap.hypeMeter01 = 0f;
                    break;
                case ConcertRemoteCommandVerb.NextTrack:
                    {
                        int nextIdx = string.IsNullOrEmpty(cmd.Arg)
                            ? (snap.setlistIndex + 1) % LiveConcertCatalog.MainSetlist.Length
                            : ResolveSetlistIndexArg(cmd.Arg, (snap.setlistIndex + 1) % LiveConcertCatalog.MainSetlist.Length);
                        LiveConcertSetlistEntry entry = LiveConcertCatalog.GetSetlistEntry(nextIdx, isEncore: false);
                        LiveConcertSolver.ClampFormationAndSquadCount(entry.DefaultFormation, snap.maxDancersForVram, snap.maxDancersForVram, out string f, out int c);
                        snap.phase = LiveConcertPhase.Performing.ToString();
                        snap.setlistIndex = nextIdx;
                        snap.trackTitle = entry.Title;
                        snap.bpm = entry.Bpm;
                        snap.activeFormation = f;
                        snap.activeSyncPattern = entry.DefaultSyncPattern;
                        snap.activeDancerCount = c;
                    }
                    break;
                case ConcertRemoteCommandVerb.Encore:
                    {
                        LiveConcertSetlistEntry enc = LiveConcertCatalog.EncoreEntry;
                        LiveConcertSolver.ClampFormationAndSquadCount(enc.DefaultFormation, snap.maxDancersForVram, snap.maxDancersForVram, out string f, out int c);
                        snap.phase = LiveConcertPhase.Encore.ToString();
                        snap.trackTitle = enc.Title;
                        snap.bpm = enc.Bpm;
                        snap.activeFormation = f;
                        snap.activeSyncPattern = enc.DefaultSyncPattern;
                        snap.activeDancerCount = c;
                        snap.hypeMeter01 = 1.0f;
                    }
                    break;
                case ConcertRemoteCommandVerb.SetFormation:
                    {
                        LiveConcertSolver.ClampFormationAndSquadCount(cmd.Arg, snap.activeDancerCount, snap.maxDancersForVram, out string f, out int c);
                        snap.activeFormation = f;
                        snap.activeDancerCount = c;
                    }
                    break;
                case ConcertRemoteCommandVerb.SetSyncPattern:
                    snap.activeSyncPattern = LiveConcertSolver.NormalizeSyncPattern(cmd.Arg);
                    break;
                case ConcertRemoteCommandVerb.HypePulse:
                    snap.hypeMeter01 = Mathf.Clamp01(snap.hypeMeter01 + 0.45f);
                    break;
            }
            return snap;
        }

        private static int ResolveSetlistIndexArg(string arg, int fallback)
        {
            if (string.IsNullOrEmpty(arg)) return fallback;
            if (int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out int idx))
            {
                return ((idx % LiveConcertCatalog.MainSetlist.Length) + LiveConcertCatalog.MainSetlist.Length) % LiveConcertCatalog.MainSetlist.Length;
            }
            int found = LiveConcertCatalog.FindMainSetlistIndex(arg);
            return found >= 0 ? found : fallback;
        }

        private void ExecuteRemoteCommandOnMainThread(ConcertRemoteCommand cmd)
        {
            switch (cmd.Verb)
            {
                case ConcertRemoteCommandVerb.Play:
                    if (Phase == LiveConcertPhase.Paused) ResumeConcert();
                    else StartConcert(ResolveSetlistIndexArg(cmd.Arg, 0), skipCountdown: true);
                    break;
                case ConcertRemoteCommandVerb.Pause:
                    PauseConcert();
                    break;
                case ConcertRemoteCommandVerb.Stop:
                    StopConcert("Stopped by Android Remote");
                    break;
                case ConcertRemoteCommandVerb.NextTrack:
                    int? targetIdx = string.IsNullOrEmpty(cmd.Arg) ? (int?)null : ResolveSetlistIndexArg(cmd.Arg, 0);
                    NextTrack(targetIdx);
                    break;
                case ConcertRemoteCommandVerb.Encore:
                    TriggerEncore();
                    break;
                case ConcertRemoteCommandVerb.SetFormation:
                    SetLiveFormation(cmd.Arg);
                    break;
                case ConcertRemoteCommandVerb.SetSyncPattern:
                    SetLiveSyncPattern(cmd.Arg);
                    break;
                case ConcertRemoteCommandVerb.CameraCut:
                    TriggerCameraCut();
                    break;
                case ConcertRemoteCommandVerb.HypePulse:
                    TriggerHypePulse();
                    break;
            }
        }

        private void RebuildSquadOnly(LiveConcertSetlistEntry entry, string formation, int dancerCount, string syncPattern)
        {
            if (_rosterService == null || entry == null) return;
            GroupDanceConfigDto cfg = _rosterService.GroupConfig != null
                ? _rosterService.GroupConfig.Clone()
                : new GroupDanceConfigDto();
            cfg.squadCount = Math.Clamp(dancerCount, 2, 5);
            cfg.formation = formation;
            cfg.syncPattern = syncPattern;
            cfg.stageMode = "CrystalHoloStage";
            _rosterService.UpdateGroupConfig(cfg);

            GroupDanceDirector director = _rosterService.Director;
            if (director != null)
            {
                var opts = new GroupDanceLaunchOptions
                {
                    SquadCount = cfg.squadCount,
                    Formation = Enum.TryParse(formation, true, out GroupFormationPreset fPreset) ? fPreset : GroupFormationPreset.VShape,
                    SyncPattern = Enum.TryParse(syncPattern, true, out GroupSyncPattern sPat) ? sPat : GroupSyncPattern.Unison,
                    CanonBeatLag = cfg.canonBeatLag,
                    CameraMode = GroupCameraMode.AutoSoloistCuts,
                    StageMode = DanceStageMode.CrystalHoloStage,
                    RoutineId = entry.RoutineId,
                    BpmOverride = entry.Bpm
                };
                List<GroupDancerSlot> slots = _rosterService.BuildGroupSlots(cfg.squadCount);
                director.StartGroupDance(opts, slots);
            }
        }

        private void ActivateCurrentStageTrack(LiveConcertSetlistEntry entry, string formation, int dancerCount, string syncPattern, bool vocalsOn)
        {
            RebuildSquadOnly(entry, formation, dancerCount, syncPattern);
            SelectConcertTrack(entry.RoutineId, entry.TrackId);
            _mvDirector?.SetTimelineMode(false);
            _mvDirector?.StartDirector(entry.MvPresetId, startSoloDanceIfInactive: false);
            if (vocalsOn && _singingService != null)
            {
                _singingService.StartSinging(entry.SingingSongId, syncBackingTrack: false);
            }
        }

        private void TransitionActiveStageToTrack(LiveConcertSetlistEntry entry, string formation, int dancerCount, string syncPattern, bool vocalsOn)
        {
            GroupDanceDirector director = _rosterService?.Director;
            if (director != null && director.IsGroupDanceActive && director.ActiveDancerCount == dancerCount)
            {
                GroupFormationPreset? fPreset = Enum.TryParse(formation, true, out GroupFormationPreset fp) ? fp : (GroupFormationPreset?)null;
                GroupSyncPattern? sPat = Enum.TryParse(syncPattern, true, out GroupSyncPattern sp) ? sp : (GroupSyncPattern?)null;
                director.UpdateLiveFormationAndSync(fPreset, sPat, routineIdOverride: entry.RoutineId);
                SelectConcertTrack(entry.RoutineId, entry.TrackId);
                _mvDirector?.SetTimelineMode(false);
                _mvDirector?.SelectPreset(entry.MvPresetId);
                if (vocalsOn && _singingService != null)
                {
                    _singingService.StartSinging(entry.SingingSongId, syncBackingTrack: false);
                }
                return;
            }
            ActivateCurrentStageTrack(entry, formation, dancerCount, syncPattern, vocalsOn);
        }

        private void SelectConcertTrack(string routineId, string trackId)
        {
            if (_soundscapeMixer == null) return;
            bool started = false;
            if (!string.IsNullOrWhiteSpace(routineId))
            {
                _soundscapeMixer.EnsureDanceTrackForRoutineInPlaylist(routineId);
                started = _soundscapeMixer.SelectDanceTrackForRoutine(routineId, autoPlay: true, startSeconds: 0f);
            }
            if (!started && !string.IsNullOrWhiteSpace(trackId))
            {
                started = _soundscapeMixer.SelectTrackById(trackId, autoPlay: true);
            }
            if (started)
            {
                lock (_stateGate) _concertStartedAudio = true;
            }
        }

        private void RevertExternalDmxIfSent()
        {
            bool shouldRevert;
            lock (_stateGate)
            {
                shouldRevert = _sentExternalDmxPulse;
                _sentExternalDmxPulse = false;
            }
            if (!shouldRevert || _ambientHearth == null) return;
            FlowGuardianPreferences hearthCfg = _hearthConfigProvider?.Invoke();
            if (hearthCfg != null && hearthCfg.ambientHearthEnabled && !string.IsNullOrWhiteSpace(hearthCfg.ambientHearthHost))
            {
                double nowEpoch = _clock.UtcNowMs / 1000.0;
                _ambientHearth.TrySendWarmth(
                    enabled: true,
                    rawHost: hearthCfg.ambientHearthHost,
                    port: hearthCfg.ambientHearthPort,
                    pinnedCertSha256: hearthCfg.ambientHearthPinnedCertSha256,
                    kelvin: 3200,
                    brightness01: 0.72f,
                    nowEpochSec: nowEpoch,
                    out _);
                lock (_stateGate) _lastDmxStatus = "DMX Reverted (3200K Neutral)";
            }
        }

        private void TriggerStageBurstIfAllowed(float intensity01, int comboTier)
        {
            if (!MiyukiAvatarContext.CanWriteGlobals(_bridge?.AvatarContext)) return;
            if (_bridge?.EnvironmentDirector != null &&
                (_bridge.EnvironmentDirector.IsStudioBaselineLockedPublic || _bridge.EnvironmentDirector.ExternalLightingOverrideActive))
            {
                return;
            }
            _bridge?.BackdropController?.TriggerRhythmCheerStageBurst(Mathf.Clamp01(intensity01), Math.Clamp(comboTier, 1, 3));
        }

        private int QueryCurrentMaxDancersOutsideLock(out bool isColdHibernated)
        {
            string vramName = _vramScheduler?.ActiveProfile?.ProfileKind.ToString() ?? "Desktop12Gb";
            LongevityStatusSnapshot lonSnap = _longevityService?.GetSnapshot();
            string lonName = lonSnap?.ActiveTier.ToString();
            isColdHibernated = lonSnap != null &&
                               (lonSnap.IsColdHibernated || lonSnap.ActiveTier == LongevityPowerTier.ColdHibernated);
            return LiveConcertSolver.ResolveMaxDancersForVramProfile(vramName, lonName);
        }

        private void HandleHardwareCapChanged()
        {
            if (_disposed) return;
            int nextCap = QueryCurrentMaxDancersOutsideLock(out bool coldHibernated);
            if (coldHibernated && IsHoldingStageResources)
            {
                StopConcert("Yielded to Cold Hibernation");
                lock (_stateGate)
                {
                    _maxDancersForVram = nextCap;
                    _phase = LiveConcertPhase.Yielded;
                }
                PublishStateChanged();
                return;
            }

            lock (_stateGate)
            {
                _maxDancersForVram = nextCap;
                if (_phase == LiveConcertPhase.Performing || _phase == LiveConcertPhase.Encore)
                {
                    // Do NOT mutate _activeDancerCount here — let Tick() detect the mismatch and rebuild the squad!
                    if (_activeDancerCount > _maxDancersForVram)
                    {
                        _pendingVramReclamp = true;
                    }
                }
                else if (_activeDancerCount > _maxDancersForVram)
                {
                    LiveConcertSolver.ClampFormationAndSquadCount(
                        _activeFormation, _activeDancerCount, _maxDancersForVram,
                        out _activeFormation, out _activeDancerCount);
                }
            }
            PublishStateChanged();
        }

        private void HandleFullscreenDndEntered()
        {
            if (IsHoldingStageResources)
            {
                StopConcert("Yielded to Fullscreen DND");
                lock (_stateGate) { _phase = LiveConcertPhase.Yielded; }
                PublishStateChanged();
            }
        }

        private void PublishStateChanged()
        {
            ConcertRemoteAckSnapshot snap = BuildAckSnapshot(accepted: true);
            _eventBus?.Publish(new LiveConcertStateChangedEvent(snap, StatusMessage));
        }

        private static string SerializeAck(ConcertRemoteAckSnapshot snap)
        {
            return MiniJson.Serialize(new Dictionary<string, object>
            {
                { "accepted", snap.accepted },
                { "error", snap.error ?? string.Empty },
                { "phase", snap.phase ?? "Idle" },
                { "setlistIndex", snap.setlistIndex },
                { "trackTitle", snap.trackTitle ?? string.Empty },
                { "bpm", Math.Round(snap.bpm, 1) },
                { "activeFormation", snap.activeFormation ?? "VShape" },
                { "activeSyncPattern", snap.activeSyncPattern ?? "Unison" },
                { "activeDancerCount", snap.activeDancerCount },
                { "maxDancersForVram", snap.maxDancersForVram },
                { "vramTierLabel", snap.vramTierLabel ?? string.Empty },
                { "vocalsEnabled", snap.vocalsEnabled },
                { "spoutActive", snap.spoutActive },
                { "stemsActive", snap.stemsActive },
                { "dmxEnabled", snap.dmxEnabled },
                { "hypeMeter01", Math.Round(snap.hypeMeter01, 3) },
                { "serverUtcMs", snap.serverUtcMs }
            }, prettyPrint: false);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < _busUnsubs.Count; i++) _busUnsubs[i]?.Invoke();
            _busUnsubs.Clear();
            StopConcert("Disposed");
            if (_ownsAmbientHearth) _ambientHearth?.Dispose();
        }
    }
}
