using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop
{
    /// <summary>
    /// Thin composition root MonoBehaviour placed on MiyukiDesktopRoot in DesktopCompanion.unity.
    /// Wires storage, native Win32/SAPI/LLM/sidecar providers, all ICompanionModules, persisted state,
    /// and deterministic cleanup without polluting domain modules.
    /// </summary>
    [DefaultExecutionOrder(200)]
    [DisallowMultipleComponent]
    public sealed class DesktopCompanionApp : MonoBehaviour
    {
        public static bool AutoInitializeOnAwake { get; set; } = true;
        public static string StorageRootOverrideForTests { get; set; }
        public static IWindowNativeAdapter WindowAdapterOverrideForTests { get; set; }
        public static IVoiceProvider VoiceProviderOverrideForTests { get; set; }
        public static ICryptoProvider CryptoProviderOverrideForTests { get; set; }
        public static IStartupRegistryAdapter StartupAdapterOverrideForTests { get; set; }
        public static ILlmProvider LlmProviderOverrideForTests { get; set; }
        public static IVoiceSidecarManager SidecarManagerOverrideForTests { get; set; }
        public static ILmStudioProcessManager LmStudioManagerOverrideForTests { get; set; }
        public static ISttProvider SttProviderOverrideForTests { get; set; }
        public static IScreenCaptureProvider ScreenCaptureOverrideForTests { get; set; }

        private readonly List<ICompanionModule> _modules = new List<ICompanionModule>(15);

        private IWindowNativeAdapter _windowAdapter;
        private IVoiceProvider _voiceProvider;
        private LocalAmbientHearthClient _sharedAmbientHearth;
        private CancellationTokenSource _appCts;
        private int _initializedModuleCount;
        private bool _isShutDown;

        public bool IsInitialized { get; private set; }
        public CompanionContext Context { get; private set; }
        public ICompanionStorage Storage { get; private set; }
        public ILlmProvider LlmProvider { get; private set; }
        public IGpuVramBudgetScheduler VramBudgetScheduler { get; private set; }
        public MiyukiLongevityService LongevityService { get; private set; }
        public McpActionUndoJournal McpUndoJournal { get; private set; }
        public IVoiceSidecarManager VoiceSidecarManager { get; private set; }
        public ILmStudioProcessManager LmStudioManager { get; private set; }
        public ISttProvider SttProvider { get; private set; }
        public IAvatarRuntimeLoader AvatarLoader { get; private set; }
        public DesktopWindowController WindowController { get; private set; }
        public DesktopVoiceManager VoiceManager { get; private set; }
        public DesktopPushToTalkController PushToTalkController { get; private set; }
        public MiyukiSoundscapeMixer SoundscapeMixer { get; private set; }
        public DesktopCursorAndTouchController CursorController { get; private set; }
        public TactileReactionService TactileReactionService { get; private set; }
        public InteractiveRoomAndPropService InteractiveRoomService { get; private set; }
        public CompanionBondAndRoutineService BondAndRoutineService { get; private set; }
        public IdleAutonomyController AutonomyController { get; private set; }
        public PomodoroFocusController PomodoroController { get; private set; }
        public ReminderAndTodoController ReminderController { get; private set; }
        public MiyukiStoryController StoryController { get; private set; }
        public MemoryDistillationService MemoryDistillationService { get; private set; }
        public LocalMcpBridgeService McpBridgeService { get; private set; }
        public LanQrSyncService LanQrSyncService { get; private set; }
        public LanContinuousMeshSyncService LanMeshSyncService { get; private set; }
        public WindowsWidgetSummaryService WindowsWidgetSummaryService { get; private set; }
        public TextToDanceService TextToDanceService { get; private set; }
        public MixamoFbxImportService MixamoFbxImportService { get; private set; }
        public CharacterRosterService CharacterRosterService { get; private set; }
        public GroupChatDirectorService GroupChatDirectorService { get; private set; }
        public IScreenCaptureProvider ScreenCaptureProvider { get; private set; }
        public LocalRagStudyService RagStudyService { get; private set; }
        public WatchAlongVlmService WatchAlongService { get; private set; }
        public MusicVideoDirectorService MusicVideoDirectorService { get; private set; }
        public WebcamPoseMirrorService WebcamPoseMirrorService { get; private set; }
        public ChoreographyCoachService ChoreographyCoachService { get; private set; }
        public PhotoModeDiaryService PhotoModeDiaryService { get; private set; }
        public LivingPhotoWallService LivingPhotoWallService { get; private set; }
        public LivingScrapbookService LivingScrapbookService { get; private set; }
        public WardrobeStudioService WardrobeStudioService { get; private set; }
        public FullDuplexVoiceService FullDuplexVoiceService { get; private set; }
        public MiyukiSingingService SingingService { get; private set; }
        public VirtualCameraOutputService VirtualCameraService { get; private set; }
        public AudioStemRoutingService AudioStemRoutingService { get; private set; }
        public CreatorModPackService CreatorModPackService { get; private set; }
        public LookDevShaderLabService LookDevShaderLabService { get; private set; }
        public MoodWeatherEngineService MoodWeatherService { get; private set; }
        public LanternGuardrailsService LanternGuardrailsService { get; private set; }
        public GentleSenseFatigueService GentleSenseService { get; private set; }
        public DeepWorkFlowGuardianService FlowGuardianService { get; private set; }
        public SleepSanctuaryService SleepSanctuaryService { get; private set; }
        public LiveConcertDirectorService LiveConcertService { get; private set; }
        public BilingualTheaterService BilingualTheaterService { get; private set; }
        public RealityLockService RealityLockService { get; private set; }
        public DeskWindow3DService DeskWindow3DService { get; private set; }
        public QuietPulseService QuietPulseService { get; private set; }
        public PersonalAssistantActionService PersonalAssistantService { get; private set; }
        public RpsMiniActivityService RpsActivityService { get; private set; }
        public DoodleGuessActivityService DoodleActivityService { get; private set; }
        public StudyTriviaActivityService StudyTriviaService { get; private set; }
        public SocraticDebateService SocraticDebateService { get; private set; }
        public DesktopCompanionUi CompanionUi { get; private set; }
        public WindowsStartupManager StartupManager { get; private set; }
        public IReadOnlyList<ICompanionModule> Modules => _modules;

        /// <summary>
        /// Resolves a registered <see cref="ICompanionModule"/> instance by concrete or interface type.
        /// </summary>
        public T GetModule<T>() where T : class, ICompanionModule
        {
            for (int i = 0; i < _modules.Count; i++)
            {
                if (_modules[i] is T match)
                {
                    return match;
                }
            }
            return null;
        }

        private void Start()
        {
            if (!AutoInitializeOnAwake) return;
            InitializeApp();
        }

        private void Update()
        {
            if (!IsInitialized || _isShutDown) return;

            float dt = Time.deltaTime;
            for (int i = 0; i < _modules.Count; i++)
            {
                _modules[i].Tick(dt);
            }
            GroupChatDirectorService?.Tick(dt);
            WatchAlongService?.Tick(dt);
            MusicVideoDirectorService?.Tick(dt);
            WebcamPoseMirrorService?.Tick(dt);
            ChoreographyCoachService?.Tick(dt);
            FullDuplexVoiceService?.Tick(dt);
            SingingService?.Tick(dt);
            VirtualCameraService?.Tick(dt);
            AudioStemRoutingService?.Tick(dt);
            PersonalAssistantService?.Tick(dt);
            BondAndRoutineService?.Tick(dt);
            RpsActivityService?.Tick(dt);
            DoodleActivityService?.Tick(dt);
            StudyTriviaService?.Tick(dt);
            LanMeshSyncService?.Tick(dt);
            LongevityService?.Tick(dt);
            MoodWeatherService?.Tick(dt);
            LanternGuardrailsService?.Tick(dt);
            GentleSenseService?.Tick(dt);
            FlowGuardianService?.Tick(dt);
            SleepSanctuaryService?.Tick(dt);
            LiveConcertService?.Tick(dt);
            BilingualTheaterService?.Tick(dt);
            RealityLockService?.Tick(dt);
            DeskWindow3DService?.Tick(dt);
            QuietPulseService?.Tick(dt);
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                SleepSanctuaryService?.OnHostPaused();
                RealityLockService?.OnHostPaused();
                DeskWindow3DService?.OnHostPaused();
                QuietPulseService?.OnHostPaused();
            }
            else
            {
                DeskWindow3DService?.OnHostResumed();
                QuietPulseService?.OnHostResumed();
            }
        }

        private void OnApplicationQuit()
        {
            ShutdownApp();
        }

        private void OnDestroy()
        {
            ShutdownApp();
        }

        /// <summary>
        /// Initializes core services, registers all 15 modules in deterministic order,
        /// applies persisted settings, and schedules optional custom VRM restoration.
        /// </summary>
        public void InitializeApp()
        {
            if (IsInitialized || _isShutDown) return;

            if (Application.isPlaying)
            {
                QualitySettings.vSyncCount = 0;
                if (Application.targetFrameRate <= 0) Application.targetFrameRate = 60;
            }

            _appCts = new CancellationTokenSource();

            MiyukiUnityBridge[] sceneBridges = FindObjectsByType<MiyukiUnityBridge>();
            DesktopComposedServices composed = DesktopServiceCompositionRoot.BuildServiceGraph(sceneBridges);
            ApplyComposedServices(composed);

            DesktopServiceCompositionRoot.PopulateOrderedModules(composed, _modules);
            _initializedModuleCount = 0;
            for (int i = 0; i < _modules.Count; i++)
            {
                _modules[i].Initialize(Context);
                _initializedModuleCount = i + 1;
            }

            DesktopServiceCompositionRoot.BindPostInitRuntimeHooks(composed, HandleRhythmCheerSessionCompleted);
            composed.EventBus.Subscribe<CompanionQuitRequestedEvent>(HandleQuitRequested);
            composed.EventBus.Subscribe<LongevityStateChangedEvent>(HandleLongevityStateChanged);
            composed.EventBus.Subscribe<VramBudgetChangedEvent>(HandleVramBudgetChanged);

            ApplyPersistedStartupState();
            IsInitialized = true;
        }

        private void ApplyComposedServices(DesktopComposedServices g)
        {
            _windowAdapter = g.WindowAdapter;
            _voiceProvider = g.VoiceProvider;
            _sharedAmbientHearth = g.SharedAmbientHearth;

            Context = g.Context;
            Storage = g.Storage;
            LlmProvider = g.LlmProvider;
            VramBudgetScheduler = g.VramBudgetScheduler;
            LongevityService = g.LongevityService;
            McpUndoJournal = g.McpUndoJournal;
            VoiceSidecarManager = g.VoiceSidecarManager;
            LmStudioManager = g.LmStudioManager;
            SttProvider = g.SttProvider;
            AvatarLoader = g.AvatarLoader;
            WindowController = g.WindowController;
            VoiceManager = g.VoiceManager;
            PushToTalkController = g.PushToTalkController;
            SoundscapeMixer = g.SoundscapeMixer;
            CursorController = g.CursorController;
            TactileReactionService = g.TactileReactionService;
            InteractiveRoomService = g.InteractiveRoomService;
            BondAndRoutineService = g.BondAndRoutineService;
            AutonomyController = g.AutonomyController;
            PomodoroController = g.PomodoroController;
            ReminderController = g.ReminderController;
            StoryController = g.StoryController;
            MemoryDistillationService = g.MemoryDistillationService;
            McpBridgeService = g.McpBridgeService;
            LanQrSyncService = g.LanQrSyncService;
            LanMeshSyncService = g.LanMeshSyncService;
            WindowsWidgetSummaryService = g.WindowsWidgetSummaryService;
            TextToDanceService = g.TextToDanceService;
            MixamoFbxImportService = g.MixamoFbxImportService;
            CharacterRosterService = g.CharacterRosterService;
            GroupChatDirectorService = g.GroupChatDirectorService;
            ScreenCaptureProvider = g.ScreenCaptureProvider;
            RagStudyService = g.RagStudyService;
            WatchAlongService = g.WatchAlongService;
            MusicVideoDirectorService = g.MusicVideoDirectorService;
            WebcamPoseMirrorService = g.WebcamPoseMirrorService;
            ChoreographyCoachService = g.ChoreographyCoachService;
            PhotoModeDiaryService = g.PhotoModeDiaryService;
            LivingPhotoWallService = g.LivingPhotoWallService;
            LivingScrapbookService = g.LivingScrapbookService;
            WardrobeStudioService = g.WardrobeStudioService;
            FullDuplexVoiceService = g.FullDuplexVoiceService;
            SingingService = g.SingingService;
            VirtualCameraService = g.VirtualCameraService;
            AudioStemRoutingService = g.AudioStemRoutingService;
            CreatorModPackService = g.CreatorModPackService;
            LookDevShaderLabService = g.LookDevShaderLabService;
            MoodWeatherService = g.MoodWeatherService;
            LanternGuardrailsService = g.LanternGuardrailsService;
            GentleSenseService = g.GentleSenseService;
            FlowGuardianService = g.FlowGuardianService;
            SleepSanctuaryService = g.SleepSanctuaryService;
            LiveConcertService = g.LiveConcertService;
            BilingualTheaterService = g.BilingualTheaterService;
            RealityLockService = g.RealityLockService;
            DeskWindow3DService = g.DeskWindow3DService;
            QuietPulseService = g.QuietPulseService;
            PersonalAssistantService = g.PersonalAssistantService;
            RpsActivityService = g.RpsActivityService;
            DoodleActivityService = g.DoodleActivityService;
            StudyTriviaService = g.StudyTriviaService;
            SocraticDebateService = g.SocraticDebateService;
            CompanionUi = g.CompanionUi;
            StartupManager = g.StartupManager;
        }

        /// <summary>
        /// Deterministically shuts down all modules in reverse order and disposes native adapters.
        /// </summary>
        public void ShutdownApp()
        {
            if (_isShutDown) return;
            _isShutDown = true;

            if (_appCts != null)
            {
                _appCts.Cancel();
                _appCts.Dispose();
                _appCts = null;
            }

            if (Context?.EventBus != null)
            {
                Context.EventBus.Unsubscribe<CompanionQuitRequestedEvent>(HandleQuitRequested);
                Context.EventBus.Unsubscribe<LongevityStateChangedEvent>(HandleLongevityStateChanged);
                Context.EventBus.Unsubscribe<VramBudgetChangedEvent>(HandleVramBudgetChanged);
            }

            // Dispose SleepSanctuaryService BEFORE modules teardown so VoiceManager never spawns
            // a leaked emitter GameObject during shutdown cleanup.
            DisposeSafe(SleepSanctuaryService);

            if (IsInitialized || _initializedModuleCount > 0)
            {
                int count = IsInitialized ? _modules.Count : Math.Min(_initializedModuleCount, _modules.Count);
                for (int i = count - 1; i >= 0; i--)
                {
                    try
                    {
                        _modules[i].Shutdown();
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[DesktopCompanionApp] Module '{_modules[i].ModuleId}' shutdown warning: {ex.Message}");
                    }
                }
            }
            _initializedModuleCount = 0;
            IsInitialized = false;

            if (Context?.Bridge != null)
            {
                Context.Bridge.RhythmCheerController.OnSessionCompleted -= HandleRhythmCheerSessionCompleted;
                Context.Bridge.BindExternalRhythmClockProvider(null);
            }

            if (LanMeshSyncService != null)
            {
                LanMeshSyncService.WellbeingStateExportHandler = null;
                LanMeshSyncService.WellbeingStateMergeHandler = null;
                LanMeshSyncService.WellbeingStateChangedMainThreadCallback = null;
                LanMeshSyncService.FlowShieldExportHandler = null;
                LanMeshSyncService.FlowShieldMergeHandler = null;
                LanMeshSyncService.FlowShieldChangedMainThreadCallback = null;
                LanMeshSyncService.SleepBioReceiveHandler = null;
                LanMeshSyncService.SleepBioChangedMainThreadCallback = null;
                LanMeshSyncService.ConcertRemoteCommandHandler = null;
                LanMeshSyncService.ConcertRemoteCommandMainThreadCallback = null;
                LanMeshSyncService.RealityLockReceiveHandler = null;
                LanMeshSyncService.RealityLockChangedMainThreadCallback = null;
                LanMeshSyncService.QuietPulseSignalReceiveHandler = null;
                LanMeshSyncService.QuietPulseChangedMainThreadCallback = null;
            }
            if (FullDuplexVoiceService != null)
            {
                FullDuplexVoiceService.OnUtterancePcmCapturedForAnalysis = null;
                FullDuplexVoiceService.OnMicRmsSampleForSleepSanctuary = null;
                FullDuplexVoiceService.OnMicWindowPcmForDuetCoach = null;
                FullDuplexVoiceService.IsDuetCoachCaptureActiveProbe = null;
                FullDuplexVoiceService.LanguageHintOverrideProvider = null;
                FullDuplexVoiceService.ShadowingUtteranceIntercept = null;
            }
            if (PushToTalkController != null) PushToTalkController.OnUtterancePcmCapturedForAnalysis = null;
            MoodWeatherService?.SetOptionalBiometricSource(null);
            DisposeSafe(LanMeshSyncService);
            DisposeSafe(LongevityService);
            DisposeSafe(LanternGuardrailsService);
            DisposeSafe(FlowGuardianService);
            DisposeSafe(GentleSenseService);
            DisposeSafe(MoodWeatherService);
            DisposeSafe(SocraticDebateService);
            DisposeSafe(StudyTriviaService);
            DisposeSafe(DoodleActivityService);
            DisposeSafe(RpsActivityService);
            DisposeSafe(WardrobeStudioService);
            DisposeSafe(LivingScrapbookService);
            DisposeSafe(LivingPhotoWallService);
            DisposeSafe(BondAndRoutineService);
            DisposeSafe(InteractiveRoomService);
            DisposeSafe(TactileReactionService);
            DisposeSafe(AudioStemRoutingService);
            DisposeSafe(BilingualTheaterService);
            DisposeSafe(RealityLockService);
            DisposeSafe(DeskWindow3DService);
            DisposeSafe(QuietPulseService);
            DisposeSafe(LiveConcertService);
            DisposeSafe(_sharedAmbientHearth);
            _sharedAmbientHearth = null;
            DisposeSafe(VirtualCameraService);
            DisposeSafe(SingingService);
            DisposeSafe(FullDuplexVoiceService);
            DisposeSafe(CreatorModPackService);
            DisposeSafe(PhotoModeDiaryService);
            DisposeSafe(ChoreographyCoachService);
            DisposeSafe(WebcamPoseMirrorService);
            DisposeSafe(MusicVideoDirectorService);
            DisposeSafe(WatchAlongService);
            DisposeSafe(RagStudyService);
            DisposeSafe(ScreenCaptureProvider);
            DisposeSafe(GroupChatDirectorService);
            DisposeSafe(CharacterRosterService);
            DisposeSafe(WindowsWidgetSummaryService);
            DisposeSafe(LanQrSyncService);
            DisposeSafe(SoundscapeMixer);
            DisposeSafe(PushToTalkController);
            DisposeSafe(_windowAdapter);
            DisposeSafe(_voiceProvider);
            ShutdownAndDisposeVoiceSidecar();
            DisposeSafe(SttProvider as IDisposable);
            DisposeSafe(LlmProvider as IDisposable);
            DisposeSafe(LmStudioManager as IDisposable);
            DisposeSafe(VramBudgetScheduler);
            (Storage as ICoalescedStorageControl)?.FlushPendingWrites(forceAll: true);

            _modules.Clear();
            IsInitialized = false;
        }

        /// <summary>
        /// Connects to LM Studio, optionally starting the local server and loading the preferred model.
        /// </summary>
        public async Task<LmStudioConnectResult> ConnectAndLoadLmStudioAsync(
            string preferredModelId = null,
            CancellationToken ct = default)
        {
            if (_isShutDown || LmStudioManager == null)
            {
                return new LmStudioConnectResult(false, string.Empty, "LM Studio manager is not initialized.");
            }

            CancellationTokenSource linkedCts = null;
            try
            {
                DesktopSettingsDto desktop = Storage?.LoadDesktopSettings() ?? new DesktopSettingsDto();
                string targetModel = string.IsNullOrWhiteSpace(preferredModelId)
                    ? desktop.preferredLmStudioModel
                    : preferredModelId.Trim();

                (LmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(desktop.lmStudioUrl);

                linkedCts = _appCts != null
                    ? CancellationTokenSource.CreateLinkedTokenSource(_appCts.Token, ct)
                    : CancellationTokenSource.CreateLinkedTokenSource(ct);

                LmStudioConnectResult result;
                if (LmStudioManager is ILmStudioVramControl vramCtrl && VramBudgetScheduler != null)
                {
                    VramLoadOptions loadOpts = LongevityService != null
                        ? LongevityService.BuildActiveVramLoadOptions()
                        : new VramLoadOptions { ContextLength = VramBudgetScheduler.ActiveProfile.DefaultContextLength };
                    result = await vramCtrl.StartServerAndLoadModelAsync(targetModel, loadOpts, linkedCts.Token);
                }
                else
                {
                    result = await LmStudioManager.StartServerAndLoadModelAsync(targetModel, linkedCts.Token);
                }
                if (_isShutDown || linkedCts.IsCancellationRequested)
                {
                    return result;
                }

                if (result.Success && !string.IsNullOrWhiteSpace(result.LoadedModelId))
                {
                    if (Storage != null)
                    {
                        DesktopSettingsDto latest = Storage.LoadDesktopSettings();
                        latest.selectedModel = result.LoadedModelId;
                        Storage.SaveDesktopSettings(latest);
                    }

                    if (LlmProvider == null || LlmProvider.LastConnectionState != LlmConnectionState.Connected)
                    {
                        Context?.EventBus?.Publish(new LlmStatusChangedEvent(
                            LlmConnectionState.Connected,
                            $"LM Studio ({result.LoadedModelId})",
                            result.Message));
                    }
                }

                return result;
            }
            catch (OperationCanceledException)
            {
                return new LmStudioConnectResult(false, string.Empty, "LM Studio connection cancelled.");
            }
            catch (Exception ex)
            {
                if (!_isShutDown)
                {
                    Debug.LogWarning($"[DesktopCompanionApp] LM Studio connect failed: {ex.Message}");
                }
                return new LmStudioConnectResult(false, string.Empty, ex.Message);
            }
            finally
            {
                linkedCts?.Dispose();
            }
        }

        private void ApplyPersistedStartupState()
        {
            CreatorModPackService?.LoadAndRegisterInstalledPacks();
            CompanionSettingsDto companion = Storage.LoadCompanionSettings();
            DesktopSettingsDto desktop = Storage.LoadDesktopSettings();

            CompanionUi.RefreshAllFromStorage();
            CompanionUi.ApplyAllSettingsToServices();
            VoiceManager?.UpdateSettings(companion, desktop);
            PushToTalkController?.ApplySettings(desktop);
            FullDuplexVoiceService?.ApplySettings(desktop);
            SoundscapeMixer?.ApplySettings(desktop);
            Context?.Bridge?.WardrobeController?.ApplyFromSettings(desktop);
            if (Context?.Bridge?.BackdropController != null)
            {
                Context.Bridge.BackdropController.SetDeskKeepsake(desktop.deskKeepsakeSlot, desktop.totalFocusSessions);
                Context.Bridge.BackdropController.SetDeskTeacupStyle(desktop.deskTeacupStyle);
                if (DeskSlotHelper.ParseWallArtPreset(desktop.deskWallArtPreset) != DeskWallArtPreset.PhotoDiaryMemory)
                {
                    Context.Bridge.BackdropController.SetDeskWallArt(desktop.deskWallArtPreset, desktop.deskWallArtCustomPath);
                }
            }
            LivingPhotoWallService?.ApplyPersistedStateToDeskAsync().SafeFireAndForget(nameof(LivingPhotoWallService.ApplyPersistedStateToDeskAsync));
            if (Context?.Bridge?.EnvironmentDirector != null)
            {
                Context.Bridge.EnvironmentDirector.QuietLateNightWarmthEnabled = desktop.quietCompanionReactionsEnabled;
            }
            Context?.Bridge?.SetAvatarRenderStyle(companion.avatarRenderStyle);
            WardrobeStudioService?.ApplyPersistedStateToBridge();
            LookDevShaderLabService?.ReapplyToBridge();
            LongevityService?.ApplySettings(desktop);
            SyncLumenMirrorHardwareHints();
            MoodWeatherService?.ReapplyPersistedStateToStage();
            VoiceSidecarManager?.Configure(
                VoiceProsodyMapper.ParseLanguage(desktop.voiceLanguage),
                desktop.autoManageVoiceEngines,
                desktop.neuralTtsUrl,
                desktop.voiceVoxUrl);
            (LmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(desktop.lmStudioUrl);

            if (WindowController != null && _windowAdapter != null)
            {
                if (desktop.windowX != 0 || desktop.windowY != 0)
                {
                    int w = Mathf.RoundToInt(DesktopWindowController.BaseOverlayWidth * WindowController.CurrentScale);
                    int h = Mathf.RoundToInt(DesktopWindowController.BaseOverlayHeight * WindowController.CurrentScale);
                    _windowAdapter.SetWindowRect(desktop.windowX, desktop.windowY, w, h);
                    WindowController.EnsureWindowOnVisibleMonitor();
                }
                else if (Enum.TryParse(desktop.cornerAnchor, true, out DesktopCornerAnchor anchor))
                {
                    WindowController.SnapToAnchor(anchor);
                }
                else
                {
                    WindowController.SnapToAnchor(DesktopCornerAnchor.BottomRight);
                }

                if (string.Equals(desktop.windowMode, "Studio", StringComparison.OrdinalIgnoreCase))
                {
                    WindowController.SetMode(DesktopWindowMode.Studio);
                }
            }

            if (AvatarLoader is VrmRuntimeAvatarLoader vrmSlotLoader &&
                !string.IsNullOrWhiteSpace(desktop.activeWardrobeSlotId))
            {
                _ = RestoreWardrobeSlotAsync(vrmSlotLoader, desktop.activeWardrobeSlotId, _appCts.Token);
            }
            else if (AvatarLoader != null &&
                !string.IsNullOrWhiteSpace(companion.activeModelSource) &&
                !string.Equals(companion.activeModelSource, "shiba_miyuki.vrm", StringComparison.OrdinalIgnoreCase) &&
                VrmModelValidator.ValidateFile(companion.activeModelSource).IsValid)
            {
                _ = RestoreCustomAvatarAsync(companion.activeModelSource, _appCts.Token);
            }

            LlmBackendKind activeBackend = desktop.ResolveLlmBackendKind();
            string activeLlmUrl = desktop.ResolveActiveLlmUrl();
            string activeModel = desktop.ResolveActiveChatModel();

            if (desktop.autoStartLmStudio && activeBackend == LlmBackendKind.LmStudio)
            {
                ConnectAndLoadLmStudioAsync(desktop.preferredLmStudioModel, _appCts.Token)
                    .SafeFireAndForget("DesktopCompanionApp.ConnectAndLoadLmStudio");
            }
            else
            {
                ProbeAndWarmupLlmOnBootAsync(activeLlmUrl, activeBackend, activeModel, _appCts.Token)
                    .SafeFireAndForget("DesktopCompanionApp.ProbeAndWarmupLlmOnBoot");
            }
        }

        private async Task ProbeAndWarmupLlmOnBootAsync(
            string baseUrl,
            LlmBackendKind backend,
            string model,
            CancellationToken ct)
        {
            if (_isShutDown || LlmProvider == null || !LoopbackUrlValidator.IsValidLoopbackUrl(baseUrl))
            {
                return;
            }

            try
            {
                await LlmProvider.DiscoverModelsAsync(baseUrl, backend, ct);
                await LlmProvider.WarmupAsync(baseUrl, backend, model, ct);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown
            }
            catch (Exception)
            {
                // Passive startup probe fails silently when local LLM is offline
            }
        }

        private async Task RestoreWardrobeSlotAsync(VrmRuntimeAvatarLoader loader, string slotId, CancellationToken ct)
        {
            try
            {
                AvatarLoadResult result = await loader.ActivateWardrobeSlotAsync(slotId, ct);
                if (!result.Success && !_isShutDown)
                {
                    Debug.LogWarning($"[DesktopCompanionApp] Could not restore wardrobe slot '{slotId}': {result.ErrorMessage}. Using built-in Miyuki wardrobe.");
                }
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutDown)
                {
                    Debug.LogWarning($"[DesktopCompanionApp] Wardrobe slot restore error: {ex.Message}");
                }
            }
        }

        private async Task RestoreCustomAvatarAsync(string modelPath, CancellationToken ct)
        {
            try
            {
                AvatarLoadResult result = await AvatarLoader.LoadCustomVrmAsync(modelPath, ct);
                if (!result.Success && !_isShutDown)
                {
                    Debug.LogWarning($"[DesktopCompanionApp] Could not restore custom VRM '{modelPath}': {result.ErrorMessage}. Using default avatar.");
                }
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutDown)
                {
                    Debug.LogWarning($"[DesktopCompanionApp] Custom VRM restore error: {ex.Message}");
                }
            }
        }

        private void HandleRhythmCheerSessionCompleted(JoyfulPascal.Miyuki.Core.RhythmCheerSessionSummary summary)
        {
            if (_isShutDown || summary.BondXpAwarded <= 0) return;
            BondAndRoutineService?.RecordInteraction("rhythm_cheer", xpOverride: summary.BondXpAwarded, persistImmediately: true);
        }

        private void HandleLongevityStateChanged(LongevityStateChangedEvent evt)
        {
            SyncLumenMirrorHardwareHints(longevityOverride: evt.Snapshot?.ActiveTier.ToString());
        }

        private void HandleVramBudgetChanged(VramBudgetChangedEvent evt)
        {
            SyncLumenMirrorHardwareHints(vramOverride: evt.Snapshot?.ActiveProfile?.ProfileKind.ToString());
        }

        private void SyncLumenMirrorHardwareHints(string vramOverride = null, string longevityOverride = null)
        {
            if (Context?.Bridge == null) return;
            string vramName = !string.IsNullOrWhiteSpace(vramOverride)
                ? vramOverride
                : (VramBudgetScheduler?.ActiveProfile?.ProfileKind.ToString() ?? "Desktop12Gb");
            string longevityName = !string.IsNullOrWhiteSpace(longevityOverride)
                ? longevityOverride
                : (LongevityService?.GetSnapshot()?.ActiveTier.ToString() ?? "Performance");
            Context.Bridge.SetLumenMirrorBudgetHints(vramName, longevityName);
        }

        private void HandleQuitRequested(CompanionQuitRequestedEvent _)
        {
            ShutdownApp();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void ShutdownAndDisposeVoiceSidecar()
        {
            if (VoiceSidecarManager == null) return;
            try
            {
                VoiceSidecarManager.ShutdownEngines();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DesktopCompanionApp] Voice sidecar shutdown warning: {ex.Message}");
            }

            DisposeSafe(VoiceSidecarManager);
        }

        private static void DisposeSafe(IDisposable resource)
        {
            if (resource == null) return;
            try
            {
                resource.Dispose();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DesktopCompanionApp] Resource dispose warning: {ex.Message}");
            }
        }
    }
}
