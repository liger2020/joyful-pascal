using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;
using UnityEngine.Networking;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Voice
{
    public enum AmbientLayerKind
    {
        Rain = 0,
        SnowWind = 1,
        WindChimes = 2,
        NightAmbience = 3
    }

    public enum SoundscapeLoopMode
    {
        Playlist = 0,
        Single = 1,
        Off = 2
    }

    public enum FoleyCategory
    {
        SleeveRustle = 0,
        TeacupClink = 1,
        Keystroke = 2,
        UiHoverTick = 3,
        WardrobeShimmer = 4
    }

    public readonly struct FoleyRequestedEvent
    {
        public readonly FoleyCategory Category;
        public readonly float VolumeScale;

        public FoleyRequestedEvent(FoleyCategory category, float volumeScale = 1f)
        {
            Category = category;
            VolumeScale = volumeScale;
        }
    }

    public sealed class SoundscapeTrackInfo
    {
        public string Id { get; }
        public string Title { get; }
        public string Artist { get; }
        public string FilePath { get; }
        public bool IsProcedural { get; }
        public float DurationSeconds { get; }
        public bool IsFavorite { get; internal set; }

        public SoundscapeTrackInfo(
            string id,
            string title,
            string artist,
            string filePath,
            bool isProcedural,
            float durationSeconds,
            bool isFavorite = false)
        {
            Id = id ?? string.Empty;
            Title = string.IsNullOrWhiteSpace(title) ? Id : title;
            Artist = string.IsNullOrWhiteSpace(artist) ? "Miyuki Soundscape" : artist;
            FilePath = filePath ?? string.Empty;
            IsProcedural = isProcedural;
            DurationSeconds = Mathf.Max(0f, durationSeconds);
            IsFavorite = isFavorite;
        }
    }

    public readonly struct SoundscapeStateChangedEvent
    {
        public readonly string ActiveTrackId;
        public readonly string ActiveTrackTitle;
        public readonly bool IsPlaying;
        public readonly float MusicVolume;
        public readonly bool IsShuffle;
        public readonly SoundscapeLoopMode LoopMode;
        public readonly bool IsDucking;

        public SoundscapeStateChangedEvent(
            string activeTrackId,
            string activeTrackTitle,
            bool isPlaying,
            float musicVolume,
            bool isShuffle,
            SoundscapeLoopMode loopMode,
            bool isDucking)
        {
            ActiveTrackId = activeTrackId ?? string.Empty;
            ActiveTrackTitle = activeTrackTitle ?? string.Empty;
            IsPlaying = isPlaying;
            MusicVolume = musicVolume;
            IsShuffle = isShuffle;
            LoopMode = loopMode;
            IsDucking = isDucking;
        }
    }

    /// <summary>
    /// Cozy Lo-Fi & Ambient Soundscape Mixer providing procedural electric-piano / music-box loops,
    /// %USERPROFILE%/Music/MiyukiPlaylist local track loading (.wav/.ogg/.mp3), shuffle/loop/favorites,
    /// 4 independent ambient layers (Rain, SnowWind, WindChimes, NightAmbience), and automatic TTS ducking.
    /// </summary>
    public sealed class MiyukiSoundscapeMixer : ICompanionModule, IDisposable, IMiyukiDanceAudioSource, IMiyukiBuiltInDanceSyncAudioSource
    {
        public const int ProceduralSampleRate = 44100;
        public const float DuckGainDuringSpeech = 0.30f;
        public const string DanceIdolTrackId = "idol_crystal_groove";
        public const string DanceCozyPopTrackId = "dance_cozy_pop_groove";
        public const string DanceMellowSwayTrackId = "dance_mellow_sway";
        public const int FftSpectrumSize = 1024;
        public const float BaseDanceBpm = 120.0f;
        public const float MinDanceTempoScale = 0.75f;
        public const float MaxDanceTempoScale = 1.35f;
        private const int MaxLocalTracks = 100;
        private const long MaxLocalAudioFileBytes = 64L * 1024L * 1024L;
        private const int FoleyPoolSize = 4;

        private static readonly Dictionary<string, string> BundledMusicResources =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "proc_lofi_rhodes", "Audio/Music/track_01_moonlit_study_rhodes" },
                { "proc_music_box", "Audio/Music/track_02_first_high_music_box" },
                { "proc_midnight_keys", "Audio/Music/track_03_snowfall_warm_keys" },
                { DanceIdolTrackId, "Audio/Music/track_04_crystal_idol_groove" },
                { DanceCozyPopTrackId, "Audio/Music/track_05_cozy_pop_groove" },
                { DanceMellowSwayTrackId, "Audio/Music/track_06_mellow_sway_groove" }
            };

        private static readonly Dictionary<string, float> BundledMusicKnownBpm =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "proc_lofi_rhodes", 75.0f },
                { "proc_music_box", 90.0f },
                { "proc_midnight_keys", 75.0f },
                { DanceIdolTrackId, 120.0f },
                { DanceCozyPopTrackId, 120.0f },
                { DanceMellowSwayTrackId, 120.0f }
            };

        private static readonly Dictionary<AmbientLayerKind, string> BundledAmbienceResources =
            new Dictionary<AmbientLayerKind, string>
            {
                { AmbientLayerKind.Rain, "Audio/Ambience/amb_rain_on_glass" },
                { AmbientLayerKind.SnowWind, "Audio/Ambience/amb_winter_wind" },
                { AmbientLayerKind.WindChimes, "Audio/Ambience/amb_glass_furin_chimes" },
                { AmbientLayerKind.NightAmbience, "Audio/Ambience/amb_evening_crickets" }
            };

        private static readonly Dictionary<FoleyCategory, string[]> BundledFoleyResources =
            new Dictionary<FoleyCategory, string[]>
            {
                {
                    FoleyCategory.SleeveRustle,
                    new[]
                    {
                        "Audio/Foley/foley_sleeve_rustle_01",
                        "Audio/Foley/foley_sleeve_rustle_02",
                        "Audio/Foley/foley_sleeve_rustle_03",
                        "Audio/Foley/foley_sleeve_rustle_04"
                    }
                },
                {
                    FoleyCategory.TeacupClink,
                    new[]
                    {
                        "Audio/Foley/foley_teacup_clink_01",
                        "Audio/Foley/foley_teacup_clink_02",
                        "Audio/Foley/foley_teacup_clink_03",
                        "Audio/Foley/foley_teacup_clink_04"
                    }
                },
                {
                    FoleyCategory.Keystroke,
                    new[]
                    {
                        "Audio/Foley/foley_keystroke_01",
                        "Audio/Foley/foley_keystroke_02",
                        "Audio/Foley/foley_keystroke_03",
                        "Audio/Foley/foley_keystroke_04",
                        "Audio/Foley/foley_keystroke_05",
                        "Audio/Foley/foley_keystroke_06"
                    }
                },
                {
                    FoleyCategory.UiHoverTick,
                    new[]
                    {
                        "Audio/Foley/foley_ui_hover_01",
                        "Audio/Foley/foley_ui_hover_02",
                        "Audio/Foley/foley_ui_hover_03"
                    }
                },
                {
                    FoleyCategory.WardrobeShimmer,
                    new[]
                    {
                        "Audio/Foley/foley_wardrobe_shimmer_01",
                        "Audio/Foley/foley_wardrobe_shimmer_02",
                        "Audio/Foley/foley_wardrobe_shimmer_03",
                        "Audio/Foley/foley_wardrobe_shimmer_04"
                    }
                }
            };

        private readonly Func<bool> _voiceSpeakingProbe;
        private readonly System.Random _rng = new System.Random(20261129);
        private readonly List<SoundscapeTrackInfo> _tracks = new List<SoundscapeTrackInfo>();
        private readonly HashSet<string> _favorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AudioClip> _clipCache = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _ownedClipIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<AmbientLayerKind, AudioClip> _ambientClips = new Dictionary<AmbientLayerKind, AudioClip>();
        private readonly HashSet<AmbientLayerKind> _ownedAmbientLayers = new HashSet<AmbientLayerKind>();
        private readonly Dictionary<AmbientLayerKind, AudioSource> _ambientSources = new Dictionary<AmbientLayerKind, AudioSource>();
        private readonly Dictionary<AmbientLayerKind, MiyukiAmbientMuffleFilter> _ambientMuffleFilters = new Dictionary<AmbientLayerKind, MiyukiAmbientMuffleFilter>();
        private readonly Dictionary<FoleyCategory, AudioClip[]> _foleyClips = new Dictionary<FoleyCategory, AudioClip[]>();
        private readonly HashSet<FoleyCategory> _ownedProceduralFoleyCategories = new HashSet<FoleyCategory>();
        private AudioClip _roomSwitchClickClip;
        private readonly Dictionary<FoleyCategory, List<int>> _foleyShuffleBags = new Dictionary<FoleyCategory, List<int>>();
        private readonly Dictionary<FoleyCategory, int> _lastFoleyIndex = new Dictionary<FoleyCategory, int>();
        private readonly List<AudioSource> _foleyPool = new List<AudioSource>(FoleyPoolSize);
        private readonly float[] _ambientVolumes = new float[4];
        private readonly float[] _moodAmbientTargetOffsets = new float[4];
        private readonly float[] _moodAmbientCurrentOffsets = new float[4];
        private float _moodCrossfadeRate = 0.5f;
        private float _moodPadWarmthTarget01;
        private float _moodPadWarmthCurrent01;
        private float _flowDrumStripTarget01;
        private float _flowDrumStripCurrent01;
        private float _flowPadWarmthTarget01;
        private float _flowPadWarmthCurrent01;
        private float _flowCrossfadeRate = 0.5f;
        private bool _sleepSanctuaryAudioActive;
        private float _sleepLullabyWarmthTarget01;
        private float _sleepLullabyWarmthCurrent01;
        private float _sleepPinkBedTarget01;
        private float _sleepPinkBedCurrent01;
        private float _sleepFadeGainTarget01 = 1.0f;
        private float _sleepFadeGainCurrent01 = 1.0f;
        private float _sleepCrossfadeRate = 1.0f;
        private AudioSource _sleepPinkBedSource;
        private AudioClip _sleepPinkBedClip;
        private AudioLowPassFilter _musicLowPassFilter;

        private CompanionContext _context;
        private CompanionEventBus _eventBus;
        private DesktopVoiceManager _voiceManager;
        private GameObject _audioHostGo;
        private AudioSource _musicSource;
        private int _foleyPoolCursor;
        private bool _isAsmrMufflingActive;
        private bool _danceIdolTrackIncluded;
        private bool _danceCozyPopTrackIncluded;
        private bool _danceMellowSwayTrackIncluded;
        private bool _loopActiveTrackOverride;
        private bool _isExplicitlyPaused;
        private string _lastStartedTrackId;
        private float _foleyMasterVolume = 0.68f;
        private FoleyCategory _lastPlayedFoleyCategory;
        private int _lastPlayedFoleyIndex = -1;
        private float _lastPlayedFoleyPitch = 1f;
        private float _lastPlayedFoleyVolume = 1f;

        private UnityWebRequest _pendingAudioLoadReq;
        private UnityWebRequestAsyncOperation _pendingAudioLoadOp;
        private string _pendingAudioLoadTrackId;
        private float _pendingStartTimeSeconds;

        private readonly float[] _fftSpectrum = new float[FftSpectrumSize];
        private readonly float[] _eqBands = new float[8];
        private readonly Queue<float> _onsetIntervals = new Queue<float>(12);
        private float _prevBassEnergy;
        private float _emaBassFlux;
        private float _beatClockSeconds;
        private float _lastBeatOnsetTime = -10f;
        private float _estimatedBpm = BaseDanceBpm;
        private float _beatPulse01;
        private float _vocalBandEnergy01;
        private int _beatCount;

        private string _playlistFolderPath;
        private int _activeTrackIndex;
        private bool _isPlaying;
        private bool _isShuffle;
        private SoundscapeLoopMode _loopMode = SoundscapeLoopMode.Playlist;
        private float _musicVolume = 0.48f;
        private float _currentDuckGain = 1.0f;
        private bool _isDucking;
        private bool _initialized;
        private bool _disposed;
        private bool _isExternallyPaused;

        public string ModuleId => nameof(MiyukiSoundscapeMixer);
        public IReadOnlyList<SoundscapeTrackInfo> Tracks => _tracks;
        public int ActiveTrackIndex => _activeTrackIndex;
        public SoundscapeTrackInfo ActiveTrack => (_activeTrackIndex >= 0 && _activeTrackIndex < _tracks.Count) ? _tracks[_activeTrackIndex] : null;
        public bool IsPlaying => _isPlaying;
        public bool IsMusicPlaying => _isPlaying;
        public bool IsShuffleEnabled => _isShuffle;
        public SoundscapeLoopMode LoopMode => _loopMode;
        public float MusicVolume => _musicVolume;
        public float CurrentDuckGain => _currentDuckGain;
        public bool IsDucking => _isDucking;
        public string PlaylistFolderPath => _playlistFolderPath;
        public AudioSource MusicAudioSource => _musicSource;
        public IReadOnlyDictionary<AmbientLayerKind, AudioSource> AmbientAudioSources => _ambientSources;
        public IReadOnlyList<AudioSource> FoleyAudioSources => _foleyPool;
        public bool IsAsmrMufflingActive => _isAsmrMufflingActive;
        public FoleyCategory LastPlayedFoleyCategory => _lastPlayedFoleyCategory;
        public int LastPlayedFoleyIndex => _lastPlayedFoleyIndex;
        public float LastPlayedFoleyPitch => _lastPlayedFoleyPitch;
        public float LastPlayedFoleyVolume => _lastPlayedFoleyVolume;
        public float EstimatedBpm => _estimatedBpm;
        public float DanceTempoScale => Mathf.Clamp(_estimatedBpm / BaseDanceBpm, MinDanceTempoScale, MaxDanceTempoScale);
        public float BeatPulse01 => _beatPulse01;
        public float VocalBandEnergy01 => _vocalBandEnergy01;
        public int BeatCount => _beatCount;
        public IReadOnlyList<float> EqBands01 => _eqBands;
        public float MusicPlaybackTimeSeconds => _musicSource != null && _musicSource.clip != null ? _musicSource.time : 0f;
        public bool IsExternallyPaused => _isExternallyPaused;
        public bool IsMusicExplicitlyPaused => _isExplicitlyPaused && !_isPlaying;
        public float ActiveTrackKnownBpm
        {
            get
            {
                SoundscapeTrackInfo track = ActiveTrack;
                if (track != null && BundledMusicKnownBpm.TryGetValue(track.Id, out float bpm))
                {
                    return bpm;
                }
                return 0f;
            }
        }

        public MiyukiSoundscapeMixer(string playlistFolderOverride = null, Func<bool> voiceSpeakingProbe = null)
        {
            _playlistFolderPath = string.IsNullOrWhiteSpace(playlistFolderOverride)
                ? ResolveDefaultPlaylistFolder()
                : playlistFolderOverride.Trim();
            _voiceSpeakingProbe = voiceSpeakingProbe;
            SeedBundledTracks();
        }

        public static string ResolveDefaultPlaylistFolder()
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(userProfile))
            {
                userProfile = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            }
            else
            {
                string musicDir = Path.Combine(userProfile, "Music");
                return Path.Combine(musicDir, "MiyukiPlaylist");
            }
            return Path.Combine(userProfile ?? ".", "MiyukiPlaylist");
        }

        public void Initialize(CompanionContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _eventBus = context.EventBus;
            context.TryGetService(out _voiceManager);

            EnsureAudioHost();
            RefreshLocalTracks();
            _eventBus?.Subscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
            _eventBus?.Subscribe<FoleyRequestedEvent>(HandleFoleyRequested);
            _initialized = true;
            PublishStateChanged();
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _disposed) return;
            float dt = Mathf.Clamp(deltaTime, 0f, 0.25f);

            UpdateSpeechDucking(dt);
            UpdateMoodWeatherAudioOverlay(dt);
            PollPendingLocalAudioLoad();
            StepAudioBeatAnalysis(dt);

            if (_isPlaying &&
                !_isExternallyPaused &&
                _musicSource != null &&
                _pendingAudioLoadReq == null &&
                _musicSource.clip != null &&
                !_musicSource.isPlaying &&
                !_musicSource.loop)
            {
                HandleTrackEndedNaturally();
            }
        }

        public void Shutdown()
        {
            Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _initialized = false;
            _isPlaying = false;

            _eventBus?.Unsubscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
            _eventBus?.Unsubscribe<FoleyRequestedEvent>(HandleFoleyRequested);

            AbortPendingLocalLoad();

            if (_musicSource != null)
            {
                _musicSource.Stop();
                _musicSource.clip = null;
            }

            foreach (var kvp in _ambientSources)
            {
                if (kvp.Value != null)
                {
                    kvp.Value.Stop();
                    kvp.Value.clip = null;
                }
            }
            _ambientSources.Clear();
            _ambientMuffleFilters.Clear();
            _foleyPool.Clear();

            foreach (var kvp in _clipCache)
            {
                if (_ownedClipIds.Contains(kvp.Key))
                {
                    DestroyObjectSafe(kvp.Value);
                }
            }
            _clipCache.Clear();
            _ownedClipIds.Clear();

            foreach (var kvp in _ambientClips)
            {
                if (_ownedAmbientLayers.Contains(kvp.Key))
                {
                    DestroyObjectSafe(kvp.Value);
                }
            }
            _ambientClips.Clear();
            _ownedAmbientLayers.Clear();
            foreach (var kvp in _foleyClips)
            {
                if (_ownedProceduralFoleyCategories.Contains(kvp.Key) && kvp.Value != null)
                {
                    for (int i = 0; i < kvp.Value.Length; i++) DestroyObjectSafe(kvp.Value[i]);
                }
            }
            _ownedProceduralFoleyCategories.Clear();
            _foleyClips.Clear();
            if (_roomSwitchClickClip != null)
            {
                DestroyObjectSafe(_roomSwitchClickClip);
                _roomSwitchClickClip = null;
            }
            if (_sleepPinkBedSource != null)
            {
                _sleepPinkBedSource.Stop();
                _sleepPinkBedSource.clip = null;
                _sleepPinkBedSource = null;
            }
            if (_sleepPinkBedClip != null)
            {
                DestroyObjectSafe(_sleepPinkBedClip);
                _sleepPinkBedClip = null;
            }

            if (_audioHostGo != null)
            {
                DestroyObjectSafe(_audioHostGo);
                _audioHostGo = null;
                _musicSource = null;
                _musicLowPassFilter = null;
            }
        }

        public void ApplySettings(DesktopSettingsDto settings)
        {
            if (settings == null) return;

            _musicVolume = Sanitize01(settings.musicVolume, 0.48f);
            _isShuffle = settings.musicShuffle;
            _loopMode = ParseLoopMode(settings.musicLoopMode);

            _favorites.Clear();
            if (settings.favoriteMusicTracks != null)
            {
                for (int i = 0; i < settings.favoriteMusicTracks.Count; i++)
                {
                    string id = settings.favoriteMusicTracks[i];
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        _favorites.Add(id.Trim());
                    }
                }
            }
            SyncFavoriteFlagsOnTracks();

            SetAmbientLayerVolume(AmbientLayerKind.Rain, settings.ambientRainVolume);
            SetAmbientLayerVolume(AmbientLayerKind.SnowWind, settings.ambientSnowVolume);
            SetAmbientLayerVolume(AmbientLayerKind.WindChimes, settings.ambientChimesVolume);
            SetAmbientLayerVolume(AmbientLayerKind.NightAmbience, settings.ambientNightVolume);

            ApplyAudioVolumes();
            PublishStateChanged();
        }

        public void WriteToSettings(DesktopSettingsDto settings)
        {
            if (settings == null) return;
            settings.musicVolume = _musicVolume;
            settings.musicShuffle = _isShuffle;
            settings.musicLoopMode = _loopMode.ToString();
            settings.favoriteMusicTracks = new List<string>(_favorites);
            settings.ambientRainVolume = _ambientVolumes[(int)AmbientLayerKind.Rain];
            settings.ambientSnowVolume = _ambientVolumes[(int)AmbientLayerKind.SnowWind];
            settings.ambientChimesVolume = _ambientVolumes[(int)AmbientLayerKind.WindChimes];
            settings.ambientNightVolume = _ambientVolumes[(int)AmbientLayerKind.NightAmbience];
        }

        public void SetLocalPlaylistFolder(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath)) return;
            _playlistFolderPath = folderPath.Trim();
            RefreshLocalTracks();
        }

        public int RefreshLocalTracks()
        {
            string previousActiveId = ActiveTrack?.Id;
            SeedBundledTracks();

            if (!string.IsNullOrWhiteSpace(_playlistFolderPath) && Directory.Exists(_playlistFolderPath))
            {
                try
                {
                    string[] files = Directory.GetFiles(_playlistFolderPath);
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                    int added = 0;
                    for (int i = 0; i < files.Length && added < MaxLocalTracks; i++)
                    {
                        string path = files[i];
                        string ext = Path.GetExtension(path);
                        if (!IsSupportedAudioExtension(ext)) continue;

                        var fi = new FileInfo(path);
                        if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxLocalAudioFileBytes) continue;

                        string fileName = Path.GetFileName(path);
                        string title = Path.GetFileNameWithoutExtension(path);
                        string id = "file:" + fileName;
                        _tracks.Add(new SoundscapeTrackInfo(
                            id,
                            title,
                            "Local Playlist",
                            path,
                            isProcedural: false,
                            durationSeconds: 0f,
                            isFavorite: _favorites.Contains(id)));
                        added++;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[MiyukiSoundscapeMixer] Failed scanning playlist folder '{_playlistFolderPath}': {ex.Message}");
                }
            }

            if (!string.IsNullOrEmpty(previousActiveId))
            {
                int found = FindTrackIndexById(previousActiveId);
                _activeTrackIndex = found >= 0 ? found : 0;
            }
            else
            {
                _activeTrackIndex = 0;
            }

            PublishStateChanged();
            return _tracks.Count;
        }

        public void Play()
        {
            if (_disposed || _tracks.Count == 0) return;
            if (_activeTrackIndex < 0 || _activeTrackIndex >= _tracks.Count)
            {
                _activeTrackIndex = 0;
            }

            _isPlaying = true;
            _isExplicitlyPaused = false;
            _isExternallyPaused = false;
            StartActiveTrackPlayback();
            PublishStateChanged();
        }

        public void Pause()
        {
            if (_disposed) return;
            _isPlaying = false;
            _isExplicitlyPaused = true;
            _isExternallyPaused = false;
            if (_musicSource != null && _musicSource.isPlaying)
            {
                _musicSource.Pause();
            }
            PublishStateChanged();
        }

        public void SetExternalPause(bool paused)
        {
            if (_disposed || _isExternallyPaused == paused) return;
            _isExternallyPaused = paused;
            if (_musicSource != null)
            {
                if (paused)
                {
                    if (_musicSource.isPlaying)
                    {
                        _musicSource.Pause();
                    }
                }
                else if (_isPlaying && _musicSource.clip != null && !_musicSource.isPlaying)
                {
                    _musicSource.UnPause();
                }
            }
            PublishStateChanged();
        }

        public void TogglePlayPause()
        {
            if (_isPlaying) Pause();
            else Play();
        }

        public void SelectTrack(int index, bool autoPlay = true)
        {
            if (_disposed || _tracks.Count == 0) return;
            _loopActiveTrackOverride = false;
            _activeTrackIndex = ((index % _tracks.Count) + _tracks.Count) % _tracks.Count;
            if (autoPlay)
            {
                _isPlaying = true;
                _isExplicitlyPaused = false;
                StartActiveTrackPlayback();
            }
            PublishStateChanged();
        }

        public void NextTrack(bool autoPlay = true)
        {
            if (_disposed || _tracks.Count == 0) return;
            int nextIndex;
            if (_isShuffle && _tracks.Count > 1)
            {
                do
                {
                    nextIndex = _rng.Next(0, _tracks.Count);
                } while (nextIndex == _activeTrackIndex);
            }
            else
            {
                nextIndex = (_activeTrackIndex + 1) % _tracks.Count;
            }
            SelectTrack(nextIndex, autoPlay || _isPlaying);
        }

        public void PreviousTrack(bool autoPlay = true)
        {
            if (_disposed || _tracks.Count == 0) return;
            int prevIndex = (_activeTrackIndex - 1 + _tracks.Count) % _tracks.Count;
            SelectTrack(prevIndex, autoPlay || _isPlaying);
        }

        public void SetShuffle(bool shuffle)
        {
            _isShuffle = shuffle;
            PublishStateChanged();
        }

        public void SetLoopMode(SoundscapeLoopMode mode)
        {
            _loopMode = mode;
            if (_musicSource != null)
            {
                _musicSource.loop = (mode == SoundscapeLoopMode.Single) ||
                                      (mode == SoundscapeLoopMode.Playlist && _tracks.Count <= 1);
            }
            PublishStateChanged();
        }

        public void CycleLoopMode()
        {
            SoundscapeLoopMode next = _loopMode switch
            {
                SoundscapeLoopMode.Playlist => SoundscapeLoopMode.Single,
                SoundscapeLoopMode.Single => SoundscapeLoopMode.Off,
                _ => SoundscapeLoopMode.Playlist
            };
            SetLoopMode(next);
        }

        public bool ToggleFavorite(string trackId)
        {
            if (string.IsNullOrWhiteSpace(trackId)) return false;
            string clean = trackId.Trim();
            bool nowFav;
            if (_favorites.Contains(clean))
            {
                _favorites.Remove(clean);
                nowFav = false;
            }
            else
            {
                _favorites.Add(clean);
                nowFav = true;
            }
            SyncFavoriteFlagsOnTracks();
            PublishStateChanged();
            return nowFav;
        }

        public bool IsFavorite(string trackId)
        {
            return !string.IsNullOrWhiteSpace(trackId) && _favorites.Contains(trackId.Trim());
        }

        public void SetMusicVolume(float volume01)
        {
            _musicVolume = Sanitize01(volume01, _musicVolume);
            ApplyAudioVolumes();
            PublishStateChanged();
        }

        public void SetAmbientLayerVolume(AmbientLayerKind layer, float volume01)
        {
            int idx = (int)layer;
            if (idx < 0 || idx >= _ambientVolumes.Length) return;

            float safe = Sanitize01(volume01, 0f);
            _ambientVolumes[idx] = safe;

            if (_disposed) return;

            ApplyEffectiveAmbientLayer(layer);
            PublishStateChanged();
        }

        public float GetAmbientLayerVolume(AmbientLayerKind layer)
        {
            int idx = (int)layer;
            return (idx >= 0 && idx < _ambientVolumes.Length) ? _ambientVolumes[idx] : 0f;
        }

        /// <summary>
        /// Round 1 (#42 / C14): Non-destructive Mood Weather ambient overlay with smooth ramping.
        /// Never mutates user's persisted _ambientVolumes sliders; clearing restores the exact manual mix.
        /// </summary>
        public float CurrentMoodPadWarmth01 => _moodPadWarmthCurrent01;
        public float CurrentFlowDrumStrip01 => _flowDrumStripCurrent01;
        public float CurrentFlowPadWarmth01 => _flowPadWarmthCurrent01;
        public bool IsSleepSanctuaryAudioActive => _sleepSanctuaryAudioActive;
        public float CurrentSleepLullabyWarmth01 => _sleepLullabyWarmthCurrent01;
        public float CurrentSleepPinkBed01 => _sleepPinkBedCurrent01;
        public float CurrentSleepFadeGain01 => _sleepFadeGainCurrent01;

        /// <summary>
        /// Feature #17 (C6): Non-destructive Sleep Sanctuary audio profile. Softens music warmth,
        /// layers a gentle procedural 1/f pink-noise sleep bed, and applies smooth exponential fadeout
        /// down to true 0.0 silence without ever overwriting user volume sliders.
        /// </summary>
        public void SetSleepSanctuaryAudioProfile(
            float lullabyWarmth01,
            float pinkSleepBed01,
            float sleepFadeGain01,
            float crossfadeSeconds = 1.5f)
        {
            _sleepSanctuaryAudioActive = true;
            _sleepLullabyWarmthTarget01 = Sanitize01(lullabyWarmth01, 0f);
            _sleepPinkBedTarget01 = Sanitize01(pinkSleepBed01, 0f);
            _sleepFadeGainTarget01 = Sanitize01(sleepFadeGain01, 0f);
            float safeSec = (float.IsNaN(crossfadeSeconds) || float.IsInfinity(crossfadeSeconds)) ? 1.5f : Mathf.Max(0f, crossfadeSeconds);
            _sleepCrossfadeRate = safeSec <= 0.01f ? 100f : (1.0f / safeSec);
            if (safeSec <= 0.01f)
            {
                _sleepLullabyWarmthCurrent01 = _sleepLullabyWarmthTarget01;
                _sleepPinkBedCurrent01 = _sleepPinkBedTarget01;
                _sleepFadeGainCurrent01 = _sleepFadeGainTarget01;
                if (!_disposed)
                {
                    ApplySleepPinkBedSource();
                    ApplyAudioVolumes();
                }
            }
        }

        public void ClearSleepSanctuaryAudioProfile(float crossfadeSeconds = 1.2f)
        {
            _sleepSanctuaryAudioActive = false;
            _sleepLullabyWarmthTarget01 = 0f;
            _sleepPinkBedTarget01 = 0f;
            _sleepFadeGainTarget01 = 1f;
            float safeSec = (float.IsNaN(crossfadeSeconds) || float.IsInfinity(crossfadeSeconds)) ? 1.2f : Mathf.Max(0f, crossfadeSeconds);
            _sleepCrossfadeRate = safeSec <= 0.01f ? 100f : (1.0f / safeSec);
            if (safeSec <= 0.01f)
            {
                _sleepLullabyWarmthCurrent01 = 0f;
                _sleepPinkBedCurrent01 = 0f;
                _sleepFadeGainCurrent01 = 1f;
                if (!_disposed)
                {
                    ApplySleepPinkBedSource();
                    ApplyAudioVolumes();
                }
            }
        }

        /// <summary>
        /// Feature #14 (C2): Non-destructive Live Score stem softening. Attenuates harsh high-frequency
        /// percussion via a smooth low-pass filter on the music channel and warms the pad bed without
        /// overwriting user sliders.
        /// </summary>
        public void SetFlowGuardianStemProfile(float drumStrip01, float padWarmth01, float crossfadeSeconds = 2.0f)
        {
            _flowDrumStripTarget01 = Sanitize01(drumStrip01, 0f);
            _flowPadWarmthTarget01 = Sanitize01(padWarmth01, 0f);
            float safeSec = (float.IsNaN(crossfadeSeconds) || float.IsInfinity(crossfadeSeconds)) ? 2.0f : Mathf.Max(0f, crossfadeSeconds);
            _flowCrossfadeRate = safeSec <= 0.01f ? 100f : (1.0f / safeSec);
            if (safeSec <= 0.01f)
            {
                _flowDrumStripCurrent01 = _flowDrumStripTarget01;
                _flowPadWarmthCurrent01 = _flowPadWarmthTarget01;
                if (!_disposed)
                {
                    ApplyFlowStemFilter();
                    ApplyAudioVolumes();
                }
            }
        }

        public void ClearFlowGuardianStemProfile(float crossfadeSeconds = 1.5f)
        {
            SetFlowGuardianStemProfile(0f, 0f, crossfadeSeconds);
        }

        private void ApplyFlowStemFilter()
        {
            if (_musicSource == null) return;
            float effectiveSoftening = Mathf.Max(_flowDrumStripCurrent01, _sleepLullabyWarmthCurrent01 * 0.72f);
            if (effectiveSoftening > 0.01f)
            {
                if (_musicLowPassFilter == null)
                {
                    _musicLowPassFilter = _musicSource.GetComponent<AudioLowPassFilter>();
                    if (_musicLowPassFilter == null)
                    {
                        _musicLowPassFilter = _musicSource.gameObject.AddComponent<AudioLowPassFilter>();
                    }
                }
                if (_musicLowPassFilter != null)
                {
                    _musicLowPassFilter.enabled = true;
                    _musicLowPassFilter.cutoffFrequency = Mathf.Lerp(14000f, 1450f, effectiveSoftening);
                    _musicLowPassFilter.lowpassResonanceQ = 1.0f;
                }
            }
            else if (_musicLowPassFilter != null)
            {
                _musicLowPassFilter.cutoffFrequency = 22000f;
                _musicLowPassFilter.enabled = false;
            }
        }

        public float GetEffectiveAmbientLayerVolume(AmbientLayerKind layer)
        {
            int idx = (int)layer;
            if (idx < 0 || idx >= _ambientVolumes.Length) return 0f;
            return Mathf.Clamp01(_ambientVolumes[idx] + _moodAmbientCurrentOffsets[idx]);
        }

        public void SetMoodWeatherAudioOverlay(
            float rainOffset,
            float snowOffset,
            float chimesOffset,
            float nightOffset,
            float padWarmth01,
            float crossfadeSeconds = 3.0f)
        {
            _moodAmbientTargetOffsets[(int)AmbientLayerKind.Rain] = Sanitize01(rainOffset, 0f);
            _moodAmbientTargetOffsets[(int)AmbientLayerKind.SnowWind] = Sanitize01(snowOffset, 0f);
            _moodAmbientTargetOffsets[(int)AmbientLayerKind.WindChimes] = Sanitize01(chimesOffset, 0f);
            _moodAmbientTargetOffsets[(int)AmbientLayerKind.NightAmbience] = Sanitize01(nightOffset, 0f);
            _moodPadWarmthTarget01 = Sanitize01(padWarmth01, 0f);
            float safeSec = (float.IsNaN(crossfadeSeconds) || float.IsInfinity(crossfadeSeconds)) ? 3.0f : Mathf.Max(0f, crossfadeSeconds);
            _moodCrossfadeRate = safeSec <= 0.01f ? 100f : (1.0f / safeSec);
            if (safeSec <= 0.01f)
            {
                for (int i = 0; i < 4; i++) _moodAmbientCurrentOffsets[i] = _moodAmbientTargetOffsets[i];
                _moodPadWarmthCurrent01 = _moodPadWarmthTarget01;
                if (!_disposed)
                {
                    for (int i = 0; i < 4; i++) ApplyEffectiveAmbientLayer((AmbientLayerKind)i);
                    ApplyAudioVolumes();
                }
            }
        }

        public void ClearMoodWeatherAudioOverlay(float crossfadeSeconds = 2.0f)
        {
            SetMoodWeatherAudioOverlay(0f, 0f, 0f, 0f, 0f, crossfadeSeconds);
        }

        private void UpdateMoodWeatherAudioOverlay(float dt)
        {
            if (dt <= 0f) return;
            float step = dt * _moodCrossfadeRate;
            bool anyChanged = false;
            for (int i = 0; i < 4; i++)
            {
                float next = Mathf.MoveTowards(_moodAmbientCurrentOffsets[i], _moodAmbientTargetOffsets[i], step);
                if (!Mathf.Approximately(next, _moodAmbientCurrentOffsets[i]))
                {
                    _moodAmbientCurrentOffsets[i] = next;
                    ApplyEffectiveAmbientLayer((AmbientLayerKind)i);
                    anyChanged = true;
                }
            }
            float nextWarm = Mathf.MoveTowards(_moodPadWarmthCurrent01, _moodPadWarmthTarget01, step);
            if (!Mathf.Approximately(nextWarm, _moodPadWarmthCurrent01))
            {
                _moodPadWarmthCurrent01 = nextWarm;
                anyChanged = true;
            }
            float flowStep = dt * _flowCrossfadeRate;
            float nextStrip = Mathf.MoveTowards(_flowDrumStripCurrent01, _flowDrumStripTarget01, flowStep);
            if (!Mathf.Approximately(nextStrip, _flowDrumStripCurrent01))
            {
                _flowDrumStripCurrent01 = nextStrip;
                ApplyFlowStemFilter();
                anyChanged = true;
            }
            float nextFlowPad = Mathf.MoveTowards(_flowPadWarmthCurrent01, _flowPadWarmthTarget01, flowStep);
            if (!Mathf.Approximately(nextFlowPad, _flowPadWarmthCurrent01))
            {
                _flowPadWarmthCurrent01 = nextFlowPad;
                anyChanged = true;
            }
            float sleepStep = dt * _sleepCrossfadeRate;
            float nextSleepWarm = Mathf.MoveTowards(_sleepLullabyWarmthCurrent01, _sleepLullabyWarmthTarget01, sleepStep);
            if (!Mathf.Approximately(nextSleepWarm, _sleepLullabyWarmthCurrent01))
            {
                _sleepLullabyWarmthCurrent01 = nextSleepWarm;
                ApplyFlowStemFilter();
                anyChanged = true;
            }
            float nextSleepPink = Mathf.MoveTowards(_sleepPinkBedCurrent01, _sleepPinkBedTarget01, sleepStep);
            if (!Mathf.Approximately(nextSleepPink, _sleepPinkBedCurrent01))
            {
                _sleepPinkBedCurrent01 = nextSleepPink;
                ApplySleepPinkBedSource();
                anyChanged = true;
            }
            float nextSleepFade = Mathf.MoveTowards(_sleepFadeGainCurrent01, _sleepFadeGainTarget01, sleepStep);
            if (!Mathf.Approximately(nextSleepFade, _sleepFadeGainCurrent01))
            {
                _sleepFadeGainCurrent01 = nextSleepFade;
                ApplySleepPinkBedSource();
                anyChanged = true;
            }
            if (anyChanged)
            {
                ApplyAudioVolumes();
            }
        }

        private void ApplySleepPinkBedSource()
        {
            if (_disposed) return;
            // Pink bed follows the exact smooth fade curve once (never audioFadeGain^2) and ramps smoothly to 0 on Stop
            float effPink = _sleepPinkBedCurrent01 * _sleepFadeGainCurrent01;
            if (effPink > 0.004f)
            {
                EnsureAudioHost();
                if (_sleepPinkBedSource == null && _audioHostGo != null)
                {
                    var bedGo = new GameObject("SleepSanctuary_PinkBed");
                    bedGo.transform.SetParent(_audioHostGo.transform, false);
                    _sleepPinkBedSource = bedGo.AddComponent<AudioSource>();
                    _sleepPinkBedSource.playOnAwake = false;
                    _sleepPinkBedSource.loop = true;
                    _sleepPinkBedSource.spatialBlend = 0f;
                }
                if (_sleepPinkBedSource != null)
                {
                    if (_sleepPinkBedClip == null)
                    {
                        _sleepPinkBedClip = GenerateProceduralPinkSleepBedClip();
                    }
                    if (_sleepPinkBedSource.clip != _sleepPinkBedClip)
                    {
                        _sleepPinkBedSource.clip = _sleepPinkBedClip;
                    }
                    _sleepPinkBedSource.volume = effPink * 0.36f * _currentDuckGain;
                    if (!_sleepPinkBedSource.isPlaying && _sleepPinkBedSource.clip != null)
                    {
                        _sleepPinkBedSource.Play();
                    }
                }
            }
            else if (_sleepPinkBedSource != null)
            {
                _sleepPinkBedSource.volume = 0f;
                if (_sleepPinkBedSource.isPlaying)
                {
                    _sleepPinkBedSource.Stop();
                }
            }
        }

        private static AudioClip GenerateProceduralPinkSleepBedClip()
        {
            const int sr = ProceduralSampleRate;
            const int seconds = 4;
            int frames = sr * seconds;
            var stereo = new float[frames * 2];
            var rng = new System.Random(20261230);
            float b0L = 0f, b1L = 0f, b2L = 0f, lpL = 0f;
            float b0R = 0f, b1R = 0f, b2R = 0f, lpR = 0f;
            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                float wL = (float)(rng.NextDouble() * 2.0 - 1.0);
                float wR = (float)(rng.NextDouble() * 2.0 - 1.0);
                b0L = 0.99765f * b0L + wL * 0.0990460f;
                b1L = 0.96300f * b1L + wL * 0.2965164f;
                b2L = 0.57000f * b2L + wL * 1.0526913f;
                b0R = 0.99765f * b0R + wR * 0.0990460f;
                b1R = 0.96300f * b1R + wR * 0.2965164f;
                b2R = 0.57000f * b2R + wR * 1.0526913f;
                float pinkL = (b0L + b1L + b2L + wL * 0.1848f) * 0.14f;
                float pinkR = (b0R + b1R + b2R + wR * 0.1848f) * 0.14f;
                // Gentle low-pass pillow warmth (~650 Hz) + slow breath-swell amplitude contour
                lpL = lpL * 0.92f + pinkL * 0.08f;
                lpR = lpR * 0.92f + pinkR * 0.08f;
                float swell = 0.88f + 0.12f * Mathf.Sin(2f * Mathf.PI * 0.25f * t);
                stereo[i * 2] = Mathf.Clamp(lpL * swell, -0.65f, 0.65f);
                stereo[i * 2 + 1] = Mathf.Clamp(lpR * swell, -0.65f, 0.65f);
            }
            ApplyLoopBoundaryCrossfade(stereo, frames, Mathf.RoundToInt(sr * 0.12f));
            var clip = AudioClip.Create("SleepSanctuary_PinkBed", frames, 2, sr, stream: false);
            clip.SetData(stereo, 0);
            return clip;
        }

        private void ApplyEffectiveAmbientLayer(AmbientLayerKind layer)
        {
            if (_disposed) return;
            float eff = GetEffectiveAmbientLayerVolume(layer);
            EnsureAudioHost();
            if (eff > 0.005f)
            {
                AudioSource src = GetOrCreateAmbientSource(layer);
                if (src != null)
                {
                    if (src.clip == null)
                    {
                        src.clip = GetOrGenerateAmbientClip(layer);
                    }
                    src.volume = eff * _currentDuckGain * _sleepFadeGainCurrent01;
                    if (!src.isPlaying && src.clip != null)
                    {
                        src.Play();
                    }
                }
            }
            else if (_ambientSources.TryGetValue(layer, out AudioSource existing) && existing != null)
            {
                existing.volume = 0f;
                if (existing.isPlaying)
                {
                    existing.Pause();
                }
            }
        }

        public void EnsureDanceIdolTrackInPlaylist()
        {
            _danceIdolTrackIncluded = true;
            if (FindTrackIndexById(DanceIdolTrackId) >= 0) return;

            _tracks.Add(new SoundscapeTrackInfo(
                DanceIdolTrackId,
                "Crystal Idol Groove",
                "Miyuki Dance",
                string.Empty,
                isProcedural: false,
                durationSeconds: 64.0f,
                isFavorite: _favorites.Contains(DanceIdolTrackId)));
            PublishStateChanged();
        }

        public bool SelectTrackById(string trackId, bool autoPlay = true, float startTimeSec = -1f)
        {
            if (_disposed || string.IsNullOrWhiteSpace(trackId)) return false;
            int idx = FindTrackIndexById(trackId);
            if (idx < 0) return false;

            _loopActiveTrackOverride = false;
            _activeTrackIndex = idx;
            _pendingStartTimeSeconds = startTimeSec >= 0f ? startTimeSec : 0f;
            if (autoPlay)
            {
                _isPlaying = true;
                _isExplicitlyPaused = false;
                StartActiveTrackPlayback(forceRestart: startTimeSec >= 0f);
                if (startTimeSec >= 0f)
                {
                    SeekMusicSeconds(startTimeSec);
                }
            }
            PublishStateChanged();
            return true;
        }

        public bool SelectDanceIdolTrack(bool autoPlay, float startSeconds)
        {
            return SelectDanceTrackByIdWithLoop(DanceIdolTrackId, autoPlay, startSeconds);
        }

        public static string ResolveTrackIdForBuiltInRoutine(string builtInRoutineId)
        {
            string norm = MiyukiDanceController.NormalizeBuiltInId(builtInRoutineId);
            if (string.Equals(norm, MiyukiDanceController.CozyPopGrooveId, StringComparison.OrdinalIgnoreCase))
            {
                return DanceCozyPopTrackId;
            }
            if (string.Equals(norm, MiyukiDanceController.MellowSwayId, StringComparison.OrdinalIgnoreCase))
            {
                return DanceMellowSwayTrackId;
            }
            return DanceIdolTrackId;
        }

        public void EnsureDanceTrackForRoutineInPlaylist(string builtInRoutineId)
        {
            string trackId = ResolveTrackIdForBuiltInRoutine(builtInRoutineId);
            if (string.Equals(trackId, DanceIdolTrackId, StringComparison.OrdinalIgnoreCase))
            {
                EnsureDanceIdolTrackInPlaylist();
                return;
            }
            if (string.Equals(trackId, DanceCozyPopTrackId, StringComparison.OrdinalIgnoreCase))
            {
                _danceCozyPopTrackIncluded = true;
                if (FindTrackIndexById(DanceCozyPopTrackId) >= 0) return;
                _tracks.Add(new SoundscapeTrackInfo(
                    DanceCozyPopTrackId,
                    "Cozy Pop Groove",
                    "Miyuki Dance",
                    string.Empty,
                    isProcedural: false,
                    durationSeconds: 48.0f,
                    isFavorite: _favorites.Contains(DanceCozyPopTrackId)));
                PublishStateChanged();
                return;
            }
            if (string.Equals(trackId, DanceMellowSwayTrackId, StringComparison.OrdinalIgnoreCase))
            {
                _danceMellowSwayTrackIncluded = true;
                if (FindTrackIndexById(DanceMellowSwayTrackId) >= 0) return;
                _tracks.Add(new SoundscapeTrackInfo(
                    DanceMellowSwayTrackId,
                    "Mellow Sway Groove",
                    "Miyuki Dance",
                    string.Empty,
                    isProcedural: false,
                    durationSeconds: 48.0f,
                    isFavorite: _favorites.Contains(DanceMellowSwayTrackId)));
                PublishStateChanged();
            }
        }

        public bool SelectDanceTrackForRoutine(string builtInRoutineId, bool autoPlay, float startSeconds)
        {
            EnsureDanceTrackForRoutineInPlaylist(builtInRoutineId);
            string trackId = ResolveTrackIdForBuiltInRoutine(builtInRoutineId);
            return SelectDanceTrackByIdWithLoop(trackId, autoPlay, startSeconds);
        }

        public void ClearDanceTrackLoopOverride()
        {
            _loopActiveTrackOverride = false;
            if (_musicSource != null)
            {
                _musicSource.loop = (_loopMode == SoundscapeLoopMode.Single) ||
                                    (_loopMode == SoundscapeLoopMode.Playlist && _tracks.Count <= 1);
            }
        }

        private bool SelectDanceTrackByIdWithLoop(string trackId, bool autoPlay, float startSeconds)
        {
            if (_disposed || string.IsNullOrWhiteSpace(trackId)) return false;
            int idx = FindTrackIndexById(trackId);
            if (idx < 0) return false;

            _loopActiveTrackOverride = true;
            _activeTrackIndex = idx;
            _pendingStartTimeSeconds = startSeconds >= 0f ? startSeconds : 0f;
            if (autoPlay)
            {
                _isPlaying = true;
                _isExplicitlyPaused = false;
                StartActiveTrackPlayback(forceRestart: startSeconds >= 0f);
                if (startSeconds >= 0f)
                {
                    SeekMusicSeconds(startSeconds);
                }
            }
            PublishStateChanged();
            return true;
        }

        public bool PlayExternalDanceAudio(string audioFilePath, bool loop)
        {
            return PlayExternalDanceAudioInternal(audioFilePath, 0f, loop);
        }

        public bool PlayExternalDanceAudio(string audioFilePath, float startTimeSec = 0f)
        {
            return PlayExternalDanceAudioInternal(audioFilePath, startTimeSec, loop: true);
        }

        private bool PlayExternalDanceAudioInternal(string audioFilePath, float startTimeSec, bool loop)
        {
            if (_disposed || string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath)) return false;
            string ext = Path.GetExtension(audioFilePath);
            if (!IsSupportedAudioExtension(ext)) return false;

            string fileName = Path.GetFileName(audioFilePath);
            string id = "dance_pair:" + fileName;
            int existing = FindTrackIndexById(id);
            if (existing < 0)
            {
                _tracks.Add(new SoundscapeTrackInfo(
                    id,
                    Path.GetFileNameWithoutExtension(audioFilePath),
                    "Dance Pair",
                    audioFilePath,
                    isProcedural: false,
                    durationSeconds: 0f,
                    isFavorite: _favorites.Contains(id)));
                existing = _tracks.Count - 1;
            }

            _loopActiveTrackOverride = loop;
            _activeTrackIndex = existing;
            _pendingStartTimeSeconds = Mathf.Max(0f, startTimeSec);
            _isPlaying = true;
            _isExplicitlyPaused = false;
            ResetBeatTracker(BaseDanceBpm);
            StartActiveTrackPlayback(forceRestart: true);
            SeekMusicSeconds(_pendingStartTimeSeconds);
            PublishStateChanged();
            return true;
        }

        public void SeekMusicSeconds(float timeSec)
        {
            if (_musicSource == null || _musicSource.clip == null) return;
            float maxT = Mathf.Max(0f, _musicSource.clip.length - 0.01f);
            _musicSource.time = Mathf.Clamp(timeSec, 0f, maxT);
        }

        public void ResetBeatTracker(float initialBpm = BaseDanceBpm)
        {
            _estimatedBpm = Mathf.Clamp(initialBpm, 60f, 180f);
            _beatPulse01 = 0f;
            _vocalBandEnergy01 = 0f;
            _prevBassEnergy = 0f;
            _emaBassFlux = 0f;
            _lastBeatOnsetTime = -10f;
            _beatCount = 0;
            _onsetIntervals.Clear();
            Array.Clear(_eqBands, 0, _eqBands.Length);
        }

        public void AnalyzeSpectrumFrame(float[] spectrum, int sampleRate, float dt)
        {
            if (_isExternallyPaused) return;
            float safeDt = Mathf.Clamp(dt, 0f, 0.25f);
            _beatClockSeconds += safeDt;
            _beatPulse01 = Mathf.MoveTowards(_beatPulse01, 0f, safeDt * 3.4f);

            if (spectrum == null || spectrum.Length < 16 || sampleRate <= 0)
            {
                _vocalBandEnergy01 = Mathf.MoveTowards(_vocalBandEnergy01, 0f, safeDt * 5f);
                return;
            }

            float nyquist = sampleRate * 0.5f;
            float hzPerBin = nyquist / spectrum.Length;

            int bassStart = Mathf.Clamp(Mathf.FloorToInt(40f / hzPerBin), 1, spectrum.Length - 1);
            int bassEnd = Mathf.Clamp(Mathf.CeilToInt(140f / hzPerBin), bassStart, spectrum.Length - 1);
            float bassEnergy = 0f;
            for (int i = bassStart; i <= bassEnd; i++)
            {
                bassEnergy += Mathf.Max(0f, spectrum[i]);
            }

            float flux = Mathf.Max(0f, bassEnergy - _prevBassEnergy);
            _prevBassEnergy = bassEnergy;
            _emaBassFlux = Mathf.Lerp(_emaBassFlux, flux, 1f - Mathf.Exp(-Mathf.Max(0.005f, safeDt) * 4.5f));

            float onsetThreshold = Mathf.Max(0.012f, _emaBassFlux * 1.42f);
            if (flux > onsetThreshold && (_beatClockSeconds - _lastBeatOnsetTime) >= 0.24f)
            {
                float ioi = _beatClockSeconds - _lastBeatOnsetTime;
                _lastBeatOnsetTime = _beatClockSeconds;
                _beatPulse01 = 1.0f;
                _beatCount++;

                if (ioi >= 0.28f && ioi <= 1.35f)
                {
                    float instantBpm = 60f / ioi;
                    while (instantBpm < 75f) instantBpm *= 2f;
                    while (instantBpm > 155f) instantBpm *= 0.5f;
                    if (_onsetIntervals.Count >= 10) _onsetIntervals.Dequeue();
                    _onsetIntervals.Enqueue(instantBpm);

                    float sum = 0f;
                    foreach (float b in _onsetIntervals) sum += b;
                    float avgBpm = sum / _onsetIntervals.Count;
                    _estimatedBpm = Mathf.Lerp(_estimatedBpm, avgBpm, 0.35f);
                }
            }

            // Vocal-band 300-2500 Hz energy for tracks without .vmd facial keyframes
            UpdateVocalAndEqBands(spectrum, hzPerBin, safeDt);
        }

        private void UpdateVocalAndEqBands(float[] spectrum, float hzPerBin, float safeDt)
        {
            int vStart = Mathf.Clamp(Mathf.FloorToInt(300f / hzPerBin), 1, spectrum.Length - 1);
            int vEnd = Mathf.Clamp(Mathf.CeilToInt(2500f / hzPerBin), vStart, spectrum.Length - 1);
            float vocalEnergy = 0f;
            for (int i = vStart; i <= vEnd; i++)
            {
                vocalEnergy += Mathf.Max(0f, spectrum[i]);
            }
            float normVocal = Mathf.Clamp01(vocalEnergy * 10.5f);
            _vocalBandEnergy01 = Mathf.Lerp(_vocalBandEnergy01, normVocal, 1f - Mathf.Exp(-Mathf.Max(0.005f, safeDt) * 14f));

            // 8 logarithmic EQ bands for Crystal Holo-Stage equalizer pillars
            float[] bandEdges = { 40f, 90f, 180f, 360f, 750f, 1500f, 3200f, 6500f, 12000f };
            for (int b = 0; b < 8; b++)
            {
                int i0 = Mathf.Clamp(Mathf.FloorToInt(bandEdges[b] / hzPerBin), 1, spectrum.Length - 1);
                int i1 = Mathf.Clamp(Mathf.CeilToInt(bandEdges[b + 1] / hzPerBin), i0, spectrum.Length - 1);
                float bandSum = 0f;
                for (int k = i0; k <= i1; k++)
                {
                    bandSum += Mathf.Max(0f, spectrum[k]);
                }
                float target = Mathf.Clamp01(bandSum * (b < 2 ? 4.5f : (b < 5 ? 9.0f : 15.0f)));
                _eqBands[b] = Mathf.Lerp(_eqBands[b], target, 1f - Mathf.Exp(-Mathf.Max(0.005f, safeDt) * 16f));
            }
        }

        private void StepAudioBeatAnalysis(float dt)
        {
            if (_isExternallyPaused)
            {
                _beatPulse01 = Mathf.MoveTowards(_beatPulse01, 0f, dt * 3.4f);
                _vocalBandEnergy01 = Mathf.MoveTowards(_vocalBandEnergy01, 0f, dt * 5.0f);
                for (int b = 0; b < _eqBands.Length; b++)
                {
                    _eqBands[b] = Mathf.MoveTowards(_eqBands[b], 0f, dt * 4.0f);
                }
                return;
            }
            if (_isPlaying && _musicSource != null && _musicSource.isPlaying)
            {
                _musicSource.GetSpectrumData(_fftSpectrum, 0, FFTWindow.BlackmanHarris);
                float knownBpm = ActiveTrackKnownBpm;
                if (knownBpm > 10f)
                {
                    // Sample-accurate beat grid for bundled tracks with exact known BPM (zero FFT jitter/drift)
                    float safeDt = Mathf.Clamp(dt, 0f, 0.25f);
                    float musicTime = Mathf.Max(0f, _musicSource.time);
                    float beats = musicTime * (knownBpm / 60f);
                    _estimatedBpm = knownBpm;
                    _beatCount = Mathf.FloorToInt(beats);
                    _beatPulse01 = Mathf.Exp(-Mathf.Repeat(beats, 1.0f) * 5.2f);
                    int sr = AudioSettings.outputSampleRate;
                    if (sr > 0 && _fftSpectrum.Length >= 16)
                    {
                        UpdateVocalAndEqBands(_fftSpectrum, (sr * 0.5f) / _fftSpectrum.Length, safeDt);
                    }
                }
                else
                {
                    AnalyzeSpectrumFrame(_fftSpectrum, AudioSettings.outputSampleRate, dt);
                }
            }
            else
            {
                _beatPulse01 = Mathf.MoveTowards(_beatPulse01, 0f, dt * 3.4f);
                _vocalBandEnergy01 = Mathf.MoveTowards(_vocalBandEnergy01, 0f, dt * 5.0f);
                for (int b = 0; b < _eqBands.Length; b++)
                {
                    _eqBands[b] = Mathf.MoveTowards(_eqBands[b], 0f, dt * 4.0f);
                }
            }
        }

        public AudioClip EnsureTrackClipLoaded(string trackId)
        {
            if (string.IsNullOrWhiteSpace(trackId)) return null;
            if (_clipCache.TryGetValue(trackId, out AudioClip cached) && cached != null)
            {
                return cached;
            }

            if (BundledMusicResources.TryGetValue(trackId, out string resourcePath))
            {
                AudioClip bundled = Resources.Load<AudioClip>(resourcePath);
                if (bundled != null)
                {
                    _clipCache[trackId] = bundled;
                    return bundled;
                }
            }

            int idx = FindTrackIndexById(trackId);
            if (idx < 0) return null;
            SoundscapeTrackInfo info = _tracks[idx];
            if (_clipCache.TryGetValue(info.Id, out cached) && cached != null)
            {
                return cached;
            }

            if (info.IsProcedural || BundledMusicResources.ContainsKey(info.Id))
            {
                AudioClip generated = GenerateProceduralMusicClip(info.Id);
                if (generated != null)
                {
                    _clipCache[info.Id] = generated;
                    _ownedClipIds.Add(info.Id);
                }
                return generated;
            }

            string ext = Path.GetExtension(info.FilePath);
            if (string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase) &&
                TryValidateLocalAudioFilePath(info.FilePath, out string safeWavPath, out _))
            {
                byte[] wavBytes = File.ReadAllBytes(safeWavPath);
                if (WavPcmParser.TryParseWavPcm16(wavBytes, out float[] samples, out int channels, out int sampleRate, out _))
                {
                    int frames = samples.Length / Math.Max(1, channels);
                    AudioClip wavClip = AudioClip.Create($"Local_{info.Title}", frames, channels, sampleRate, stream: false);
                    wavClip.SetData(samples, 0);
                    _clipCache[info.Id] = wavClip;
                    _ownedClipIds.Add(info.Id);
                    return wavClip;
                }
            }

            return null;
        }

        public static bool TryValidateLocalAudioFilePath(string filePath, out string canonicalPath, out string error)
        {
            canonicalPath = string.Empty;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                error = "Audio file path is empty.";
                return false;
            }
            if (PathSecurityHelper.IsUncOrDevicePath(filePath))
            {
                error = "UNC and Windows device audio paths are blocked.";
                return false;
            }

            try
            {
                canonicalPath = Path.GetFullPath(filePath.Trim());
            }
            catch (Exception ex)
            {
                error = $"Invalid audio file path: {ex.Message}";
                return false;
            }

            if (PathSecurityHelper.IsUncOrDevicePath(canonicalPath) || !Path.IsPathRooted(canonicalPath))
            {
                error = "Audio file must reside on a local drive.";
                return false;
            }

            if (!File.Exists(canonicalPath))
            {
                error = "Audio file does not exist.";
                return false;
            }

            if (PathSecurityHelper.HasReparsePointInPath(canonicalPath))
            {
                error = "Symbolic links and junctions are blocked for local audio tracks.";
                return false;
            }

            var fileInfo = new FileInfo(canonicalPath);
            if (fileInfo.Length <= 0 || fileInfo.Length > WavPcmParser.MaxWavBytes)
            {
                error = $"Audio file size ({fileInfo.Length} bytes) exceeds {WavPcmParser.MaxWavBytes} bytes safety limit.";
                return false;
            }

            return true;
        }

        public static bool TryBuildSafeLocalFileUri(string canonicalPath, out Uri fileUri)
        {
            fileUri = null;
            if (string.IsNullOrWhiteSpace(canonicalPath) || PathSecurityHelper.IsUncOrDevicePath(canonicalPath))
            {
                return false;
            }
            if (!Uri.TryCreate(canonicalPath, UriKind.Absolute, out Uri parsed))
            {
                return false;
            }
            if (!parsed.IsFile || parsed.IsUnc || !string.IsNullOrEmpty(parsed.Host))
            {
                return false;
            }
            fileUri = parsed;
            return true;
        }

        public AudioClip EnsureAmbientClipLoaded(AmbientLayerKind layer)
        {
            return GetOrGenerateAmbientClip(layer);
        }

        public void SetSpatialAsmrMuffling(bool enabled)
        {
            _isAsmrMufflingActive = enabled;
            ApplyAmbientMuffleState();
        }

        public int GetFoleyClipCount(FoleyCategory category)
        {
            EnsureFoleyLoaded(category);
            return _foleyClips.TryGetValue(category, out AudioClip[] clips) && clips != null ? clips.Length : 0;
        }

        public AudioClip SelectNextFoleyClip(FoleyCategory category, out int selectedIndex, out float pitch, out float volume)
        {
            EnsureFoleyLoaded(category);
            pitch = 0.94f + (float)_rng.NextDouble() * 0.12f;
            volume = (0.84f + (float)_rng.NextDouble() * 0.16f) * _foleyMasterVolume;

            if (!_foleyClips.TryGetValue(category, out AudioClip[] clips) || clips == null || clips.Length == 0)
            {
                selectedIndex = -1;
                return null;
            }

            if (clips.Length == 1)
            {
                selectedIndex = 0;
                _lastFoleyIndex[category] = 0;
                return clips[0];
            }

            if (!_foleyShuffleBags.TryGetValue(category, out List<int> bag) || bag == null)
            {
                bag = new List<int>(clips.Length);
                _foleyShuffleBags[category] = bag;
            }

            if (bag.Count == 0)
            {
                for (int i = 0; i < clips.Length; i++)
                {
                    bag.Add(i);
                }
                for (int i = bag.Count - 1; i > 0; i--)
                {
                    int swap = _rng.Next(i + 1);
                    (bag[i], bag[swap]) = (bag[swap], bag[i]);
                }

                if (_lastFoleyIndex.TryGetValue(category, out int prevIdx) && bag.Count > 1 && bag[bag.Count - 1] == prevIdx)
                {
                    (bag[0], bag[bag.Count - 1]) = (bag[bag.Count - 1], bag[0]);
                }
            }

            int lastPos = bag.Count - 1;
            selectedIndex = bag[lastPos];
            bag.RemoveAt(lastPos);
            _lastFoleyIndex[category] = selectedIndex;
            return clips[selectedIndex];
        }

        public bool PlayFoley(string kind, float intensity01 = 1f)
        {
            string n = (kind ?? string.Empty).Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
            if (n is "lamp" or "desklamp" or "switch" or "click" or "radio" or "radioclick" or "roomswitchclick")
            {
                return PlayRoomSwitchClickFoley(intensity01);
            }
            FoleyCategory category = n switch
            {
                "curtain" or "curtains" or "cloth" or "rustle" or "sleeve" or "chair" or "balcony" => FoleyCategory.SleeveRustle,
                "tea" or "teacup" or "clink" or "cup" => FoleyCategory.TeacupClink,
                "chime" or "shimmer" or "wardrobe" or "sparkle" => FoleyCategory.WardrobeShimmer,
                "key" or "keystroke" or "type" => FoleyCategory.Keystroke,
                _ => FoleyCategory.UiHoverTick
            };
            return PlayFoley(category, intensity01);
        }

        public bool PlayRoomSwitchClickFoley(float intensity01 = 1f)
        {
            if (_disposed) return false;
            if (_roomSwitchClickClip == null)
            {
                _roomSwitchClickClip = GenerateProceduralFoleyClip(FoleyCategory.UiHoverTick);
            }
            if (_roomSwitchClickClip == null) return false;

            float pitch = 0.94f + (float)_rng.NextDouble() * 0.12f;
            float baseVol = (0.84f + (float)_rng.NextDouble() * 0.16f) * _foleyMasterVolume;
            float safeIntensity = Mathf.Clamp(intensity01, 0.1f, 1.25f);
            float finalVolume = Mathf.Clamp01(baseVol * safeIntensity * _currentDuckGain);
            _lastPlayedFoleyCategory = FoleyCategory.UiHoverTick;
            _lastPlayedFoleyIndex = 0;
            _lastPlayedFoleyPitch = pitch;
            _lastPlayedFoleyVolume = finalVolume;

            EnsureAudioHost();
            if (_foleyPool.Count > 0)
            {
                AudioSource src = _foleyPool[_foleyPoolCursor % _foleyPool.Count];
                _foleyPoolCursor = (_foleyPoolCursor + 1) % _foleyPool.Count;
                if (src != null)
                {
                    src.pitch = pitch;
                    src.PlayOneShot(_roomSwitchClickClip, finalVolume);
                }
            }
            return true;
        }

        public bool PlayFoley(FoleyCategory category, float intensity01 = 1f)
        {
            if (_disposed) return false;
            AudioClip clip = SelectNextFoleyClip(category, out int idx, out float pitch, out float baseVol);
            if (clip == null) return false;

            float safeIntensity = Mathf.Clamp(intensity01, 0.1f, 1.25f);
            float finalVolume = Mathf.Clamp01(baseVol * safeIntensity * _currentDuckGain);
            _lastPlayedFoleyCategory = category;
            _lastPlayedFoleyIndex = idx;
            _lastPlayedFoleyPitch = pitch;
            _lastPlayedFoleyVolume = finalVolume;

            EnsureAudioHost();
            if (_foleyPool.Count > 0)
            {
                AudioSource src = _foleyPool[_foleyPoolCursor % _foleyPool.Count];
                _foleyPoolCursor = (_foleyPoolCursor + 1) % _foleyPool.Count;
                if (src != null)
                {
                    src.pitch = pitch;
                    src.PlayOneShot(clip, finalVolume);
                }
            }
            return true;
        }

        public static SoundscapeLoopMode ParseLoopMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return SoundscapeLoopMode.Playlist;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "single":
                case "one":
                    return SoundscapeLoopMode.Single;
                case "off":
                case "none":
                    return SoundscapeLoopMode.Off;
                default:
                    return SoundscapeLoopMode.Playlist;
            }
        }

        private void UpdateSpeechDucking(float dt)
        {
            bool speaking = (_voiceSpeakingProbe != null && _voiceSpeakingProbe()) ||
                            (_voiceManager != null && _voiceManager.IsSpeaking);
            float goal = speaking ? DuckGainDuringSpeech : 1.0f;
            float rate = speaking ? 9.0f : 2.5f;
            float next = Mathf.MoveTowards(_currentDuckGain, goal, dt * rate);
            bool duckChanged = _isDucking != speaking;
            _isDucking = speaking;

            if (!Mathf.Approximately(next, _currentDuckGain))
            {
                _currentDuckGain = next;
                ApplyAudioVolumes();
            }
            if (duckChanged)
            {
                PublishStateChanged();
            }
        }

        private void ApplyAudioVolumes()
        {
            // Always multiply smoothly by _sleepFadeGainCurrent01 (1.0 normally, smooth 1->0->1 across Sleep Sanctuary)
            float sleepFade = _sleepFadeGainCurrent01;
            if (_musicSource != null)
            {
                float effectiveWarmth = Mathf.Max(_moodPadWarmthCurrent01, Mathf.Max(_flowPadWarmthCurrent01, _sleepLullabyWarmthCurrent01));
                _musicSource.volume = _musicVolume * _currentDuckGain * sleepFade * Mathf.Lerp(1.0f, 0.86f, effectiveWarmth);
                ApplyFlowStemFilter();
            }
            foreach (var kvp in _ambientSources)
            {
                if (kvp.Value == null) continue;
                kvp.Value.volume = GetEffectiveAmbientLayerVolume(kvp.Key) * _currentDuckGain * sleepFade;
            }
            if (_sleepPinkBedSource != null)
            {
                float effPink = _sleepPinkBedCurrent01 * sleepFade;
                _sleepPinkBedSource.volume = effPink * 0.36f * _currentDuckGain;
            }
        }

        private void StartActiveTrackPlayback(bool forceRestart = false)
        {
            EnsureAudioHost();
            AbortPendingLocalLoad();
            if (_musicSource == null) return;

            SoundscapeTrackInfo track = ActiveTrack;
            if (track == null) return;

            bool trackChanged = !string.Equals(_lastStartedTrackId, track.Id, StringComparison.OrdinalIgnoreCase);
            if (trackChanged || forceRestart)
            {
                float initialBpm = BundledMusicKnownBpm.TryGetValue(track.Id, out float knownBpm) ? knownBpm : BaseDanceBpm;
                ResetBeatTracker(initialBpm);
                _lastStartedTrackId = track.Id;
            }

            bool shouldLoopClip = _loopActiveTrackOverride ||
                                  _loopMode == SoundscapeLoopMode.Single ||
                                  (_loopMode == SoundscapeLoopMode.Playlist && _tracks.Count <= 1);
            _musicSource.loop = shouldLoopClip;

            AudioClip clip = EnsureTrackClipLoaded(track.Id);
            if (clip != null)
            {
                if (!forceRestart && _musicSource.clip == clip && !_musicSource.isPlaying && _musicSource.time > 0.05f)
                {
                    _musicSource.UnPause();
                }
                else
                {
                    _musicSource.clip = clip;
                    _musicSource.time = forceRestart ? Mathf.Clamp(_pendingStartTimeSeconds, 0f, Mathf.Max(0f, clip.length - 0.01f)) : 0f;
                    ApplyAudioVolumes();
                    _musicSource.Play();
                }
                _pendingStartTimeSeconds = 0f;
                return;
            }

            string ext = Path.GetExtension(track.FilePath);
            if (!track.IsProcedural &&
                (string.Equals(ext, ".ogg", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(ext, ".mp3", StringComparison.OrdinalIgnoreCase)) &&
                TryValidateLocalAudioFilePath(track.FilePath, out string safeAudioPath, out _) &&
                TryBuildSafeLocalFileUri(safeAudioPath, out Uri safeFileUri))
            {
                AudioType audioType = string.Equals(ext, ".ogg", StringComparison.OrdinalIgnoreCase)
                    ? AudioType.OGGVORBIS
                    : AudioType.MPEG;
                _pendingAudioLoadReq = UnityWebRequestMultimedia.GetAudioClip(safeFileUri.AbsoluteUri, audioType);
                _pendingAudioLoadReq.redirectLimit = 0;
                _pendingAudioLoadTrackId = track.Id;
                _pendingAudioLoadOp = _pendingAudioLoadReq.SendWebRequest();
            }
        }

        private void PollPendingLocalAudioLoad()
        {
            if (_pendingAudioLoadReq == null || _pendingAudioLoadOp == null || !_pendingAudioLoadOp.isDone)
            {
                return;
            }

            UnityWebRequest req = _pendingAudioLoadReq;
            string trackId = _pendingAudioLoadTrackId;
            float startSec = _pendingStartTimeSeconds;
            _pendingAudioLoadReq = null;
            _pendingAudioLoadOp = null;
            _pendingAudioLoadTrackId = null;
            _pendingStartTimeSeconds = 0f;

            bool ok = req.result == UnityWebRequest.Result.Success;
            AudioClip clip = ok ? DownloadHandlerAudioClip.GetContent(req) : null;
            req.Dispose();

            if (!ok || clip == null)
            {
                if (_isPlaying) NextTrack(autoPlay: true);
                return;
            }

            clip.name = $"Local_{trackId}";
            _clipCache[trackId] = clip;
            _ownedClipIds.Add(trackId);

            if (_isPlaying && ActiveTrack != null && string.Equals(ActiveTrack.Id, trackId, StringComparison.OrdinalIgnoreCase) && _musicSource != null)
            {
                _musicSource.clip = clip;
                _musicSource.time = Mathf.Clamp(startSec, 0f, Mathf.Max(0f, clip.length - 0.01f));
                ApplyAudioVolumes();
                _musicSource.Play();
            }
        }

        private void AbortPendingLocalLoad()
        {
            if (_pendingAudioLoadReq != null)
            {
                SafeExecution.SafeAbortAndDispose(_pendingAudioLoadReq);
                _pendingAudioLoadReq = null;
                _pendingAudioLoadOp = null;
                _pendingAudioLoadTrackId = null;
            }
        }

        private void HandleTrackEndedNaturally()
        {
            if (_loopActiveTrackOverride || _loopMode == SoundscapeLoopMode.Single)
            {
                StartActiveTrackPlayback(forceRestart: true);
                return;
            }

            if (_loopMode == SoundscapeLoopMode.Playlist)
            {
                NextTrack(autoPlay: true);
                return;
            }

            if (_activeTrackIndex + 1 < _tracks.Count)
            {
                NextTrack(autoPlay: true);
            }
            else
            {
                _isPlaying = false;
                PublishStateChanged();
            }
        }

        private void SeedBundledTracks()
        {
            _tracks.Clear();
            _tracks.Add(new SoundscapeTrackInfo(
                "proc_lofi_rhodes",
                "Moonlit Study Rhodes",
                "Miyuki Lo-Fi",
                string.Empty,
                isProcedural: false,
                durationSeconds: 64.0f,
                isFavorite: _favorites.Contains("proc_lofi_rhodes")));
            _tracks.Add(new SoundscapeTrackInfo(
                "proc_music_box",
                "First High Music Box",
                "Miyuki Music Box",
                string.Empty,
                isProcedural: false,
                durationSeconds: 64.0f,
                isFavorite: _favorites.Contains("proc_music_box")));
            _tracks.Add(new SoundscapeTrackInfo(
                "proc_midnight_keys",
                "Snowfall Warm Keys",
                "Miyuki Chill",
                string.Empty,
                isProcedural: false,
                durationSeconds: 64.0f,
                isFavorite: _favorites.Contains("proc_midnight_keys")));
            if (_danceIdolTrackIncluded)
            {
                _tracks.Add(new SoundscapeTrackInfo(
                    DanceIdolTrackId,
                    "Crystal Idol Groove",
                    "Miyuki Dance",
                    string.Empty,
                    isProcedural: false,
                    durationSeconds: 64.0f,
                    isFavorite: _favorites.Contains(DanceIdolTrackId)));
            }
            if (_danceCozyPopTrackIncluded)
            {
                _tracks.Add(new SoundscapeTrackInfo(
                    DanceCozyPopTrackId,
                    "Cozy Pop Groove",
                    "Miyuki Dance",
                    string.Empty,
                    isProcedural: false,
                    durationSeconds: 48.0f,
                    isFavorite: _favorites.Contains(DanceCozyPopTrackId)));
            }
            if (_danceMellowSwayTrackIncluded)
            {
                _tracks.Add(new SoundscapeTrackInfo(
                    DanceMellowSwayTrackId,
                    "Mellow Sway Groove",
                    "Miyuki Dance",
                    string.Empty,
                    isProcedural: false,
                    durationSeconds: 48.0f,
                    isFavorite: _favorites.Contains(DanceMellowSwayTrackId)));
            }
        }

        private void SyncFavoriteFlagsOnTracks()
        {
            for (int i = 0; i < _tracks.Count; i++)
            {
                _tracks[i].IsFavorite = _favorites.Contains(_tracks[i].Id);
            }
        }

        private int FindTrackIndexById(string trackId)
        {
            if (string.IsNullOrWhiteSpace(trackId)) return -1;
            for (int i = 0; i < _tracks.Count; i++)
            {
                if (string.Equals(_tracks[i].Id, trackId, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        private void EnsureAudioHost()
        {
            if (_audioHostGo == null)
            {
                _audioHostGo = new GameObject("MiyukiSoundscapeAudioHost");
                _audioHostGo.hideFlags = HideFlags.DontSave;
                _musicSource = _audioHostGo.AddComponent<AudioSource>();
                _musicSource.playOnAwake = false;
                _musicSource.spatialBlend = 0f;
                _musicSource.volume = _musicVolume * _currentDuckGain;
            }

            if (_foleyPool.Count == 0 && _audioHostGo != null)
            {
                for (int i = 0; i < FoleyPoolSize; i++)
                {
                    var foleyGo = new GameObject($"Foley_{i}");
                    foleyGo.transform.SetParent(_audioHostGo.transform, false);
                    var foleySrc = foleyGo.AddComponent<AudioSource>();
                    foleySrc.playOnAwake = false;
                    foleySrc.loop = false;
                    foleySrc.spatialBlend = 0f;
                    _foleyPool.Add(foleySrc);
                }
            }
        }

        private AudioSource GetOrCreateAmbientSource(AmbientLayerKind layer)
        {
            if (_ambientSources.TryGetValue(layer, out AudioSource existing) && existing != null)
            {
                return existing;
            }
            if (_audioHostGo == null) return null;

            var child = new GameObject($"Ambient_{layer}");
            child.transform.SetParent(_audioHostGo.transform, false);
            var src = child.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = true;
            src.spatialBlend = 0f;
            src.volume = _ambientVolumes[(int)layer] * _currentDuckGain * _sleepFadeGainCurrent01;

            if (layer == AmbientLayerKind.Rain || layer == AmbientLayerKind.SnowWind)
            {
                var muffle = child.AddComponent<MiyukiAmbientMuffleFilter>();
                muffle.SetMuffleImmediate(_isAsmrMufflingActive);
                _ambientMuffleFilters[layer] = muffle;
            }

            _ambientSources[layer] = src;
            return src;
        }

        private AudioClip GetOrGenerateAmbientClip(AmbientLayerKind layer)
        {
            if (_ambientClips.TryGetValue(layer, out AudioClip cached) && cached != null)
            {
                return cached;
            }

            if (BundledAmbienceResources.TryGetValue(layer, out string resourcePath))
            {
                AudioClip bundled = Resources.Load<AudioClip>(resourcePath);
                if (bundled != null)
                {
                    _ambientClips[layer] = bundled;
                    return bundled;
                }
            }

            AudioClip clip = GenerateProceduralAmbientClip(layer);
            if (clip != null)
            {
                _ambientClips[layer] = clip;
                _ownedAmbientLayers.Add(layer);
            }
            return clip;
        }

        private void EnsureFoleyLoaded(FoleyCategory category)
        {
            if (_foleyClips.ContainsKey(category)) return;
            var loaded = new List<AudioClip>(4);
            if (BundledFoleyResources.TryGetValue(category, out string[] paths) && paths != null)
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    AudioClip clip = Resources.Load<AudioClip>(paths[i]);
                    if (clip != null) loaded.Add(clip);
                }
            }
            if (loaded.Count == 0)
            {
                AudioClip procedural = GenerateProceduralFoleyClip(category);
                if (procedural != null)
                {
                    loaded.Add(procedural);
                    _ownedProceduralFoleyCategories.Add(category);
                }
            }
            _foleyClips[category] = loaded.ToArray();
        }

        private static AudioClip GenerateProceduralFoleyClip(FoleyCategory category)
        {
            const int sr = ProceduralSampleRate;
            float dur = category == FoleyCategory.SleeveRustle ? 0.14f : (category == FoleyCategory.WardrobeShimmer ? 0.22f : 0.065f);
            int samples = Mathf.Max(64, Mathf.RoundToInt(sr * dur));
            float[] mono = new float[samples];
            uint seed = 0x9E3779B9u ^ (uint)((int)category * 2654435761u);
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sr;
                float u = i / (float)(samples - 1);
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float noise = ((seed & 0xFFFFu) / 32768f) - 1f;
                if (category == FoleyCategory.SleeveRustle)
                {
                    float env = Mathf.Sin(u * Mathf.PI) * (1f - 0.35f * u);
                    mono[i] = noise * env * 0.22f;
                }
                else if (category == FoleyCategory.WardrobeShimmer || category == FoleyCategory.TeacupClink)
                {
                    float f1 = category == FoleyCategory.TeacupClink ? 2150f : 1560f;
                    float f2 = category == FoleyCategory.TeacupClink ? 3420f : 2340f;
                    float env = Mathf.Exp(-t * 24f);
                    mono[i] = (Mathf.Sin(2f * Mathf.PI * f1 * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * f2 * t) * 0.4f) * env * 0.28f;
                }
                else
                {
                    // Crisp tactile switch/lamp/radio mechanical click
                    float env = Mathf.Exp(-t * 85f);
                    float tone = Mathf.Sin(2f * Mathf.PI * 1240f * t) * 0.55f + noise * 0.45f;
                    mono[i] = tone * env * 0.36f;
                }
            }
            AudioClip clip = AudioClip.Create($"ProceduralFoley_{category}", samples, 1, sr, false);
            clip.SetData(mono, 0);
            return clip;
        }

        private void HandleAsmrSpatialModeChanged(AsmrSpatialModeChangedEvent evt)
        {
            SetSpatialAsmrMuffling(evt.Enabled);
        }

        private void HandleFoleyRequested(FoleyRequestedEvent evt)
        {
            PlayFoley(evt.Category, evt.VolumeScale);
        }

        private void ApplyAmbientMuffleState()
        {
            foreach (var kvp in _ambientMuffleFilters)
            {
                if (kvp.Value == null) continue;
                kvp.Value.MuffleEnabled = _isAsmrMufflingActive;
            }
        }

        private static AudioClip GenerateProceduralMusicClip(string trackId)
        {
            const int sr = ProceduralSampleRate;
            const float duration = 16.0f;
            int frames = Mathf.RoundToInt(sr * duration);
            float[] stereo = new float[frames * 2];

            if (string.Equals(trackId, "proc_music_box", StringComparison.OrdinalIgnoreCase))
            {
                // Music Box Lullaby: gentle pentatonic arpeggio with plucked tine decay
                float[] notes =
                {
                    523.25f, 659.25f, 783.99f, 987.77f, 783.99f, 659.25f, 523.25f, 659.25f,
                    440.00f, 523.25f, 659.25f, 783.99f, 659.25f, 523.25f, 440.00f, 523.25f,
                    349.23f, 440.00f, 523.25f, 659.25f, 523.25f, 440.00f, 349.23f, 440.00f,
                    392.00f, 493.88f, 587.33f, 783.99f, 659.25f, 587.33f, 493.88f, 392.00f
                };
                float stepDur = duration / notes.Length;
                for (int i = 0; i < frames; i++)
                {
                    float t = i / (float)sr;
                    float sampleL = 0f;
                    float sampleR = 0f;

                    for (int n = 0; n < notes.Length; n++)
                    {
                        float localT = t - n * stepDur;
                        if (localT < 0f) localT += duration;
                        if (localT > 2.2f) continue;

                        float f = notes[n];
                        float env = Mathf.Exp(-localT * 3.1f) * Mathf.Clamp01(localT * 90f);
                        float tone = Mathf.Sin(2f * Mathf.PI * f * localT) * 0.72f +
                                     Mathf.Sin(2f * Mathf.PI * f * 2f * localT) * 0.22f * Mathf.Exp(-localT * 4.5f) +
                                     Mathf.Sin(2f * Mathf.PI * f * 3f * localT) * 0.06f * Mathf.Exp(-localT * 8f);
                        float pan = (n % 2 == 0) ? 0.42f : 0.58f;
                        sampleL += tone * env * (1f - pan) * 0.34f;
                        sampleR += tone * env * pan * 0.34f;
                    }

                    stereo[i * 2] = Mathf.Clamp(sampleL, -0.85f, 0.85f);
                    stereo[i * 2 + 1] = Mathf.Clamp(sampleR, -0.85f, 0.85f);
                }
            }
            else
            {
                bool midnight = string.Equals(trackId, "proc_midnight_keys", StringComparison.OrdinalIgnoreCase);
                float[][] chords = midnight
                    ? new[]
                    {
                        new[] { 146.83f, 220.00f, 277.18f, 329.63f }, // Dmaj9
                        new[] { 123.47f, 185.00f, 220.00f, 293.66f }, // Bm7
                        new[] { 196.00f, 246.94f, 293.66f, 369.99f }, // Gmaj7
                        new[] { 110.00f, 164.81f, 220.00f, 277.18f }  // A6
                    }
                    : new[]
                    {
                        new[] { 174.61f, 220.00f, 261.63f, 329.63f }, // Fmaj7
                        new[] { 164.81f, 196.00f, 246.94f, 293.66f }, // Em7
                        new[] { 146.83f, 220.00f, 261.63f, 329.63f }, // Dm9
                        new[] { 130.81f, 196.00f, 246.94f, 329.63f }  // Cmaj7
                    };

                float chordDur = duration / chords.Length;
                float lpL = 0f;
                float lpR = 0f;
                for (int i = 0; i < frames; i++)
                {
                    float t = i / (float)sr;
                    int cIdx = Math.Min(chords.Length - 1, Mathf.FloorToInt(t / chordDur));
                    float localT = t - cIdx * chordDur;
                    float fadeIn = Mathf.Clamp01(localT / 0.08f);
                    float fadeOut = Mathf.Clamp01((chordDur - localT) / 0.25f);
                    float env = fadeIn * fadeOut * Mathf.Exp(-localT * 0.28f);

                    float[] chord = chords[cIdx];
                    float sumL = 0f;
                    float sumR = 0f;
                    float trem = 0.88f + 0.12f * Mathf.Sin(2f * Mathf.PI * 1.25f * t);

                    for (int v = 0; v < chord.Length; v++)
                    {
                        float f = chord[v];
                        float detune = (v - 1.5f) * 0.35f;
                        float tine = Mathf.Exp(-localT * 4.5f) * 0.16f * Mathf.Sin(2f * Mathf.PI * f * 3f * t);
                        float sigL = Mathf.Sin(2f * Mathf.PI * (f - detune) * t) + 0.25f * Mathf.Sin(2f * Mathf.PI * f * 2f * t) + tine;
                        float sigR = Mathf.Sin(2f * Mathf.PI * (f + detune) * t) + 0.25f * Mathf.Sin(2f * Mathf.PI * f * 2f * t) + tine;
                        sumL += sigL;
                        sumR += sigR;
                    }

                    // Gentle warm Rhodes lowpass
                    float rawL = (sumL / chord.Length) * env * trem * 0.42f;
                    float rawR = (sumR / chord.Length) * env * trem * 0.42f;
                    lpL = lpL * 0.72f + rawL * 0.28f;
                    lpR = lpR * 0.72f + rawR * 0.28f;

                    stereo[i * 2] = Mathf.Clamp(lpL, -0.85f, 0.85f);
                    stereo[i * 2 + 1] = Mathf.Clamp(lpR, -0.85f, 0.85f);
                }
            }

            ApplyLoopBoundaryCrossfade(stereo, frames, Mathf.RoundToInt(sr * 0.08f));
            var clip = AudioClip.Create($"Procedural_{trackId}", frames, 2, sr, stream: false);
            clip.SetData(stereo, 0);
            return clip;
        }

        private static AudioClip GenerateProceduralAmbientClip(AmbientLayerKind layer)
        {
            const int sr = ProceduralSampleRate;
            const float duration = 8.0f;
            int frames = Mathf.RoundToInt(sr * duration);
            float[] stereo = new float[frames * 2];
            var rng = new System.Random(1337 + (int)layer * 97);

            float pinkL = 0f;
            float pinkR = 0f;
            float lpL = 0f;
            float lpR = 0f;

            // Precompute sparse chime/droplet impulses for Rain / WindChimes
            float[] chimeFreqs = { 1046.5f, 1174.66f, 1318.51f, 1567.98f, 1760.0f };
            float[] dropTimes = new float[layer == AmbientLayerKind.WindChimes ? 7 : 18];
            float[] dropFreqs = new float[dropTimes.Length];
            for (int k = 0; k < dropTimes.Length; k++)
            {
                dropTimes[k] = (float)(rng.NextDouble() * (duration - 0.8f));
                dropFreqs[k] = chimeFreqs[rng.Next(0, chimeFreqs.Length)];
            }

            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                float whiteL = (float)(rng.NextDouble() * 2.0 - 1.0);
                float whiteR = (float)(rng.NextDouble() * 2.0 - 1.0);

                pinkL = pinkL * 0.92f + whiteL * 0.08f;
                pinkR = pinkR * 0.92f + whiteR * 0.08f;

                float outL = 0f;
                float outR = 0f;

                switch (layer)
                {
                    case AmbientLayerKind.Rain:
                        lpL = lpL * 0.55f + pinkL * 0.45f;
                        lpR = lpR * 0.55f + pinkR * 0.45f;
                        outL = lpL * 0.45f + whiteL * 0.03f;
                        outR = lpR * 0.45f + whiteR * 0.03f;
                        for (int k = 0; k < dropTimes.Length; k++)
                        {
                            float dt = t - dropTimes[k];
                            if (dt >= 0f && dt < 0.14f)
                            {
                                float ping = Mathf.Exp(-dt * 38f) * Mathf.Sin(2f * Mathf.PI * dropFreqs[k] * 1.4f * dt) * 0.06f;
                                if ((k & 1) == 0) outL += ping;
                                else outR += ping;
                            }
                        }
                        break;

                    case AmbientLayerKind.SnowWind:
                        float gust = 0.45f + 0.40f * Mathf.Sin(2f * Mathf.PI * 0.25f * t);
                        lpL = lpL * 0.94f + pinkL * 0.06f;
                        lpR = lpR * 0.94f + pinkR * 0.06f;
                        outL = lpL * gust * 0.85f;
                        outR = lpR * gust * 0.85f;
                        break;

                    case AmbientLayerKind.WindChimes:
                        lpL = lpL * 0.90f + pinkL * 0.10f;
                        lpR = lpR * 0.90f + pinkR * 0.10f;
                        outL = lpL * 0.18f;
                        outR = lpR * 0.18f;
                        for (int k = 0; k < dropTimes.Length; k++)
                        {
                            float dt = t - dropTimes[k];
                            if (dt >= 0f && dt < 1.8f)
                            {
                                float env = Mathf.Exp(-dt * 2.4f) * Mathf.Clamp01(dt * 80f);
                                float f = dropFreqs[k];
                                float bell = Mathf.Sin(2f * Mathf.PI * f * dt) * 0.7f +
                                             Mathf.Sin(2f * Mathf.PI * f * 2.01f * dt) * 0.3f;
                                float pan = (k % 2 == 0) ? 0.35f : 0.65f;
                                outL += bell * env * (1f - pan) * 0.24f;
                                outR += bell * env * pan * 0.24f;
                            }
                        }
                        break;

                    case AmbientLayerKind.NightAmbience:
                    default:
                        lpL = lpL * 0.88f + pinkL * 0.12f;
                        lpR = lpR * 0.88f + pinkR * 0.12f;
                        float pulse = Mathf.Pow(0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 1.5f * t), 6f);
                        float chirp = Mathf.Sin(2f * Mathf.PI * 3400f * t) *
                                      (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 18f * t)) *
                                      pulse * 0.025f;
                        outL = lpL * 0.22f + chirp * 0.7f;
                        outR = lpR * 0.22f + chirp * 1.0f;
                        break;
                }

                stereo[i * 2] = Mathf.Clamp(outL, -0.85f, 0.85f);
                stereo[i * 2 + 1] = Mathf.Clamp(outR, -0.85f, 0.85f);
            }

            ApplyLoopBoundaryCrossfade(stereo, frames, Mathf.RoundToInt(sr * 0.08f));
            var clip = AudioClip.Create($"Ambient_{layer}", frames, 2, sr, stream: false);
            clip.SetData(stereo, 0);
            return clip;
        }

        private static void ApplyLoopBoundaryCrossfade(float[] stereo, int frames, int fadeFrames)
        {
            int count = Math.Min(fadeFrames, frames / 4);
            for (int i = 0; i < count; i++)
            {
                float w = i / (float)Math.Max(1, count);
                int headIdx = i * 2;
                int tailIdx = (frames - count + i) * 2;
                stereo[headIdx] *= w;
                stereo[headIdx + 1] *= w;
                stereo[tailIdx] *= (1f - w);
                stereo[tailIdx + 1] *= (1f - w);
            }
        }

        private void PublishStateChanged()
        {
            SoundscapeTrackInfo active = ActiveTrack;
            _eventBus?.Publish(new SoundscapeStateChangedEvent(
                active != null ? active.Id : string.Empty,
                active != null ? active.Title : string.Empty,
                _isPlaying,
                _musicVolume,
                _isShuffle,
                _loopMode,
                _isDucking));
        }

        private static bool IsSupportedAudioExtension(string ext)
        {
            return string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(ext, ".ogg", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(ext, ".mp3", StringComparison.OrdinalIgnoreCase);
        }

        private static float Sanitize01(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return Mathf.Clamp01(value);
        }

        private static void DestroyObjectSafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
