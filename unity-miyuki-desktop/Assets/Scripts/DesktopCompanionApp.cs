using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Platform.Win32;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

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

            ISystemClock clock = new SystemClock();
            var eventBus = new CompanionEventBus();
            MiyukiUnityBridge[] sceneBridges = FindObjectsByType<MiyukiUnityBridge>();
            MiyukiUnityBridge bridge = sceneBridges != null && sceneBridges.Length > 0 ? sceneBridges[0] : null;
            if (!Application.isPlaying && sceneBridges != null && sceneBridges.Length > 1)
            {
                for (int i = sceneBridges.Length - 1; i >= 0; i--)
                {
                    if (sceneBridges[i] != null &&
                        !string.Equals(sceneBridges[i].gameObject.name, "MiyukiAvatarHost", StringComparison.Ordinal))
                    {
                        bridge = sceneBridges[i];
                        break;
                    }
                }
            }
            bridge?.ResolveReferences();

            string storageRoot = StorageRootOverrideForTests;
            ICryptoProvider cryptoProvider = CryptoProviderOverrideForTests ?? new DpapiCryptoProvider();
            var repository = new DesktopStateRepository(storageRoot, cryptoProvider: cryptoProvider, clock: clock, eventBus: eventBus);
            Storage = repository;

            _windowAdapter = WindowAdapterOverrideForTests ?? new Win32WindowNativeAdapter();
            _voiceProvider = VoiceProviderOverrideForTests ?? new WindowsSapiVoice();
            IStartupRegistryAdapter startupAdapter = StartupAdapterOverrideForTests;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            startupAdapter ??= new Win32StartupRegistryAdapter();
#endif
            StartupManager = new WindowsStartupManager(startupAdapter);

            string customModelsDir = !string.IsNullOrWhiteSpace(storageRoot)
                ? Path.Combine(storageRoot, "custom_models")
                : null;
            AvatarLoader = bridge != null
                ? new VrmRuntimeAvatarLoader(bridge, eventBus, customModelsDir)
                : null;

            CreatorModPackService.PreRegisterInstalledVoicePresets(Storage);
            CompanionSettingsDto startupCompanion = Storage.LoadCompanionSettings();
            DesktopSettingsDto startupDesktop = Storage.LoadDesktopSettings();

            VramProfileKind startupVramProfile = VramProfileCatalog.ParseConfigString(startupDesktop.vramProfileMode);
            int detectedVramMb = SystemInfo.graphicsMemorySize;
            VramBudgetScheduler = new GpuVramBudgetScheduler(eventBus, clock, startupVramProfile, detectedVramMb)
            {
                PromptPrefixCacheEnabled = startupDesktop.vramPromptPrefixCacheEnabled
            };

            LlmProvider = LlmProviderOverrideForTests ?? new LocalLlmClient(clock, new LocalPersonaFallback(clock), eventBus, VramBudgetScheduler);
            (LlmProvider as LocalLlmClient)?.AttachVramScheduler(VramBudgetScheduler);
            VoiceSidecarManager = SidecarManagerOverrideForTests ?? new LocalVoiceSidecarManager();
            LmStudioManager = LmStudioManagerOverrideForTests ?? new LmStudioProcessManager(LlmProvider, startupDesktop.lmStudioUrl);
            SttProvider = SttProviderOverrideForTests ?? new LocalWhisperSttClient(eventBus);

            VramBudgetScheduler.RegisterSlot2UnloadHandler(async (modelId, ct) =>
            {
                DesktopSettingsDto latest = Storage?.LoadDesktopSettings() ?? new DesktopSettingsDto();
                LlmBackendKind activeBackend = latest.ResolveLlmBackendKind();
                if (activeBackend == LlmBackendKind.Ollama && LlmProvider is LocalLlmClient localClient)
                {
                    string targetModel = !string.IsNullOrWhiteSpace(modelId)
                        ? modelId.Trim()
                        : (latest.useDeepModelMode && !string.IsNullOrWhiteSpace(latest.deepStudyModel)
                            ? latest.deepStudyModel.Trim()
                            : (!string.IsNullOrWhiteSpace(latest.fastChatModel)
                                ? latest.fastChatModel.Trim()
                                : (latest.selectedModel ?? string.Empty).Trim()));
                    if (string.IsNullOrWhiteSpace(targetModel)) return true;
                    return await localClient.UnloadOllamaModelAsync(latest.ResolveActiveLlmUrl(), targetModel, ct);
                }
                if (activeBackend == LlmBackendKind.LmStudio && LmStudioManager is ILmStudioVramControl vramControl)
                {
                    LmStudioConnectResult unloadRes = await vramControl.UnloadModelAsync(modelId, ct);
                    return unloadRes != null && unloadRes.Success;
                }
                // llama.cpp manages single-slot eviction inline via server slots without external CLI unload.
                return true;
            });

            VoiceSidecarManager.Configure(
                VoiceProsodyMapper.ParseLanguage(startupDesktop.voiceLanguage),
                startupDesktop.autoManageVoiceEngines,
                startupDesktop.neuralTtsUrl,
                startupDesktop.voiceVoxUrl);

            Context = new CompanionContext(clock, eventBus, bridge, _windowAdapter, AvatarLoader);
            LongevityService = new MiyukiLongevityService(
                VramBudgetScheduler,
                _windowAdapter,
                Storage,
                LlmProvider,
                eventBus,
                clock);
            Context.RegisterService<ICompanionStorage>(Storage);
            Context.RegisterService<ILlmProvider>(LlmProvider);
            Context.RegisterService<IGpuVramBudgetScheduler>(VramBudgetScheduler);
            Context.RegisterService(LongevityService);
            Context.RegisterService<IVoiceSidecarManager>(VoiceSidecarManager);
            Context.RegisterService<ILmStudioProcessManager>(LmStudioManager);
            Context.RegisterService<ISttProvider>(SttProvider);
            Context.RegisterService<WindowsStartupManager>(StartupManager);

            WindowController = new DesktopWindowController();
            VoiceManager = new DesktopVoiceManager(
                _voiceProvider,
                companionSettings: startupCompanion,
                desktopSettings: startupDesktop,
                sidecarManager: VoiceSidecarManager);
            PushToTalkController = new DesktopPushToTalkController();
            SoundscapeMixer = new MiyukiSoundscapeMixer();
            CursorController = new DesktopCursorAndTouchController(WindowController);
            TactileReactionService = new TactileReactionService(LlmProvider, Storage, eventBus, clock);
            InteractiveRoomService = new InteractiveRoomAndPropService(bridge, SoundscapeMixer, TactileReactionService, eventBus);
            BondAndRoutineService = new CompanionBondAndRoutineService(Storage, eventBus, clock, bridge, VoiceManager);
            TactileReactionService.SetCompanionStateContextProvider(() => BondAndRoutineService?.BuildLlmContextLine());
            AutonomyController = new IdleAutonomyController();
            PomodoroController = new PomodoroFocusController(WindowController);
            ReminderController = new ReminderAndTodoController(Storage);
            StoryController = new MiyukiStoryController();
            MemoryDistillationService = new MemoryDistillationService();
            McpBridgeService = new LocalMcpBridgeService();
            LanQrSyncService = new LanQrSyncService();
            LanMeshSyncService = new LanContinuousMeshSyncService(Storage, eventBus, clock);
            LanternGuardrailsService = new LanternGuardrailsService(
                Storage,
                LlmProvider,
                eventBus,
                clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => WindowController != null && WindowController.IsSuppressedByFullscreenDnd);
            LanMeshSyncService.WellbeingStateExportHandler = () => LanternGuardrailsService.ExportStateJson();
            LanMeshSyncService.WellbeingStateMergeHandler = remoteJson => LanternGuardrailsService.MergeRemoteStateJson(remoteJson, publishEvents: false);
            LanMeshSyncService.WellbeingStateChangedMainThreadCallback = () => LanternGuardrailsService.PublishLatestStateSnapshot();
            LanQrSyncService.QrUriEnricher = (baseUri, sid) => LanMeshSyncService.EnrichQrUriWithMeshHints(baseUri, sid);
            LanQrSyncService.OnPairingSyncSucceeded = (sid, masterKey, remoteIp) =>
                LanMeshSyncService.EnrollFromCompletedQrPairing(sid, masterKey, remoteIp, autoStartListener: true);
            WindowsWidgetSummaryService = new WindowsWidgetSummaryService(
                Storage, eventBus, clock, _windowAdapter as IWin32TrayNotificationHost, storageRoot);
            TextToDanceService = new TextToDanceService();
            MixamoFbxImportService = new MixamoFbxImportService(bridge?.DanceController);
            CharacterRosterService = new CharacterRosterService(Storage, eventBus, clock, storageRoot, AvatarLoader, SoundscapeMixer);
            GroupChatDirectorService = new GroupChatDirectorService(CharacterRosterService, Storage, LlmProvider, VoiceManager, eventBus, clock);
            GroupChatDirectorService.AttachLanternGuardrails(LanternGuardrailsService);
            ScreenCaptureProvider = ScreenCaptureOverrideForTests ?? new Win32ScreenCaptureProvider();
            RagStudyService = new LocalRagStudyService(Storage, LlmProvider, eventBus, clock, VramBudgetScheduler);
            WatchAlongService = new WatchAlongVlmService(
                ScreenCaptureProvider,
                Storage,
                LlmProvider,
                GroupChatDirectorService,
                WindowController,
                bridge,
                eventBus,
                clock);
            MusicVideoDirectorService = new MusicVideoDirectorService(
                bridge, SoundscapeMixer, eventBus, vramScheduler: VramBudgetScheduler, storageRoot: storageRoot);
            WebcamPoseMirrorService = new WebcamPoseMirrorService(bridge, eventBus: eventBus, clock: clock, vramScheduler: VramBudgetScheduler);
            ChoreographyCoachService = new ChoreographyCoachService(bridge, WebcamPoseMirrorService, Storage, BondAndRoutineService, SoundscapeMixer, eventBus, clock, StoryController);
            PhotoModeDiaryService = new PhotoModeDiaryService(bridge, Storage, CharacterRosterService, eventBus, clock);
            LivingPhotoWallService = new LivingPhotoWallService(Storage, PhotoModeDiaryService, bridge, LlmProvider, BondAndRoutineService, eventBus, clock);
            LivingScrapbookService = new LivingScrapbookService(Storage, LivingPhotoWallService, StoryController, BondAndRoutineService, bridge, eventBus, clock);
            WardrobeStudioService = new WardrobeStudioService(Storage, bridge, eventBus, clock, storageRoot);
            CompanionUi = new DesktopCompanionUi();
            FullDuplexVoiceService = new FullDuplexVoiceService(
                bridge,
                VoiceManager,
                PushToTalkController,
                SttProvider,
                () => CompanionUi,
                eventBus);
            SingingService = new MiyukiSingingService(
                bridge,
                SoundscapeMixer,
                VoiceManager,
                eventBus,
                vramScheduler: VramBudgetScheduler,
                rosterService: CharacterRosterService,
                storage: Storage as ISingingV2Storage,
                clock: clock);
            VirtualCameraService = new VirtualCameraOutputService(
                bridge,
                eventBus,
                primaryTextureSinkOverride: new Win32SpoutDx11TextureSink(setAsActiveSender: true),
                closeupTextureSinkOverride: new Win32SpoutDx11TextureSink(setAsActiveSender: false),
                ownsTextureSinks: true);
            AudioStemRoutingService = new AudioStemRoutingService(
                audioSink: new Win32AudioStemSink(),
                eventBus: eventBus,
                sapiFallbackProbe: () => (VoiceManager != null && VoiceManager.LastPlaybackUsedSapiFallback) ||
                                         (_voiceProvider != null && _voiceProvider.IsSpeaking));
            CreatorModPackService = new CreatorModPackService(Storage, bridge, SingingService, eventBus, clock);
            LookDevShaderLabService = new LookDevShaderLabService(bridge, storageRoot);
            MoodWeatherService = new MoodWeatherEngineService(
                bridge,
                SoundscapeMixer,
                BondAndRoutineService,
                PomodoroController,
                AutonomyController,
                eventBus,
                clock,
                storageRoot,
                isHigherPriorityStageActive: () =>
                    (bridge != null && bridge.DanceController != null && bridge.DanceController.IsDanceActive) ||
                    (bridge != null && bridge.IsGroupDanceActive) ||
                    (StoryController != null && StoryController.IsStoryActive) ||
                    (LiveConcertService != null && LiveConcertService.IsConcertActive));
            // Triple-slot desk warmth coordinator so F4 (Gentle Sense), C2 (Flow Guardian), and
            // C6 (Sleep Sanctuary) compose cleanly within cel-safe +/-18% bounds without clobbering.
            bool f4WarmActive = false;
            Color f4WarmTint = Color.white;
            bool c2WarmActive = false;
            Color c2WarmTint = Color.white;
            bool c6WarmActive = false;
            Color c6WarmTint = Color.white;
            Action applyCoordinatedWarmth = () =>
            {
                if (!f4WarmActive && !c2WarmActive && !c6WarmActive)
                {
                    bridge?.SetGentleWarmthTint(1f, 1f, 1f, false);
                    return;
                }
                float r = Mathf.Clamp((f4WarmActive ? f4WarmTint.r : 1f) * (c2WarmActive ? c2WarmTint.r : 1f) * (c6WarmActive ? c6WarmTint.r : 1f), 0.82f, 1.18f);
                float g = Mathf.Clamp((f4WarmActive ? f4WarmTint.g : 1f) * (c2WarmActive ? c2WarmTint.g : 1f) * (c6WarmActive ? c6WarmTint.g : 1f), 0.82f, 1.18f);
                float b = Mathf.Clamp((f4WarmActive ? f4WarmTint.b : 1f) * (c2WarmActive ? c2WarmTint.b : 1f) * (c6WarmActive ? c6WarmTint.b : 1f), 0.82f, 1.18f);
                bridge?.SetGentleWarmthTint(r, g, b, true);
            };
            GentleSenseService = new GentleSenseFatigueService(
                Storage,
                _windowAdapter,
                eventBus,
                clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => WindowController != null && WindowController.IsSuppressedByFullscreenDnd,
                onWarmthTintChanged: (r, g, b, active) =>
                {
                    f4WarmActive = active;
                    f4WarmTint = active ? new Color(r, g, b, 1f) : Color.white;
                    applyCoordinatedWarmth();
                });
            MoodWeatherService.SetOptionalBiometricSource(GentleSenseService);
            FullDuplexVoiceService.OnUtterancePcmCapturedForAnalysis = (pcm, sr) => GentleSenseService?.IngestVocalUtterancePcm(pcm, sr);
            FullDuplexVoiceService.OnMicWindowPcmForDuetCoach = (pcm, len, sr) => SingingService?.IngestLiveDuetMicPcm(pcm, len, sr);
            FullDuplexVoiceService.IsDuetCoachCaptureActiveProbe = () => SingingService != null && SingingService.IsSinging && SingingService.V2Preferences.duetCoachOptIn;
            PushToTalkController.OnUtterancePcmCapturedForAnalysis = (pcm, sr) => GentleSenseService?.IngestVocalUtterancePcm(pcm, sr);
            Func<bool> isPerformanceStageActive = () =>
                (bridge != null && bridge.DanceController != null && bridge.DanceController.IsDanceActive) ||
                (bridge != null && bridge.IsGroupDanceActive) ||
                (StoryController != null && StoryController.IsStoryActive) ||
                (SingingService != null && SingingService.IsSinging) ||
                (LiveConcertService != null && LiveConcertService.IsConcertActive);
            _sharedAmbientHearth = new LocalAmbientHearthClient();
            FlowGuardianService = new DeepWorkFlowGuardianService(
                Storage,
                ScreenCaptureProvider as IForegroundWindowMetadataProvider,
                McpBridgeService,
                SoundscapeMixer,
                bridge,
                GentleSenseService,
                PomodoroController,
                WindowsWidgetSummaryService,
                ambientHearth: _sharedAmbientHearth,
                eventBus: eventBus,
                clock: clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => WindowController != null && WindowController.IsSuppressedByFullscreenDnd,
                isDanceOrSpeechProbe: () => isPerformanceStageActive() || (VoiceManager != null && VoiceManager.IsSpeaking),
                isPerformanceStageProbe: isPerformanceStageActive,
                onWarmthTintChanged: (r, g, b, active) =>
                {
                    c2WarmActive = active;
                    c2WarmTint = active ? new Color(r, g, b, 1f) : Color.white;
                    applyCoordinatedWarmth();
                });
            LanMeshSyncService.FlowShieldExportHandler = () => FlowGuardianService.ExportFlowShieldJson();
            LanMeshSyncService.FlowShieldMergeHandler = remoteJson => FlowGuardianService.MergeRemoteFlowShieldJson(remoteJson, publishEvents: false);
            LanMeshSyncService.FlowShieldChangedMainThreadCallback = () => FlowGuardianService.PublishLatestStateSnapshot();
            SleepSanctuaryService = new SleepSanctuaryService(
                Storage as ISleepSanctuaryStorage,
                bridge,
                VoiceManager,
                SoundscapeMixer,
                ambientHearth: _sharedAmbientHearth,
                ambientHearthConfigProbe: () =>
                {
                    FlowGuardianPreferences fp = FlowGuardianService != null ? FlowGuardianService.GetPreferencesSnapshot() : null;
                    return fp != null
                        ? (fp.ambientHearthEnabled, fp.ambientHearthHost, fp.ambientHearthPort, fp.ambientHearthPinnedCertSha256)
                        : (false, string.Empty, 443, string.Empty);
                },
                eventBus: eventBus,
                clock: clock,
                isDndProbe: () => WindowController != null && WindowController.IsSuppressedByFullscreenDnd,
                isPerformanceStageProbe: isPerformanceStageActive,
                onWarmthTintChanged: (r, g, b, active) =>
                {
                    c6WarmActive = active;
                    c6WarmTint = active ? new Color(r, g, b, 1f) : Color.white;
                    applyCoordinatedWarmth();
                });
            FullDuplexVoiceService.OnMicRmsSampleForSleepSanctuary = rms =>
            {
                SleepSanctuaryService?.IngestMicRmsSample(rms);
                BilingualTheaterService?.IngestMicBleedRms(rms);
            };
            LanMeshSyncService.SleepBioReceiveHandler = remoteJson => SleepSanctuaryService.ReceiveEphemeralLanBioJson(remoteJson);
            LanMeshSyncService.SleepBioChangedMainThreadCallback = () => SleepSanctuaryService.PublishLatestStateSnapshot();
            LiveConcertService = new LiveConcertDirectorService(
                bridge,
                CharacterRosterService,
                SoundscapeMixer,
                SingingService,
                MusicVideoDirectorService,
                VirtualCameraService,
                AudioStemRoutingService,
                VramBudgetScheduler,
                LongevityService,
                ambientHearth: _sharedAmbientHearth,
                hearthConfigProvider: () => FlowGuardianService != null ? FlowGuardianService.GetPreferencesSnapshot() : null,
                eventBus: eventBus,
                clock: clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => WindowController != null && WindowController.IsSuppressedByFullscreenDnd);
            LanMeshSyncService.ConcertRemoteCommandHandler = (peerId, cmdJson) => LiveConcertService.HandleRemoteCommandJson(peerId, cmdJson);
            LanMeshSyncService.ConcertRemoteCommandMainThreadCallback = () => LiveConcertService.Tick(0f);
            RealityLockService = new RealityLockService(
                Storage as IRealityLockStorage,
                bridge,
                VoiceManager,
                ScreenCaptureProvider as IAmbientScreenColorProbe,
                ambientHearth: _sharedAmbientHearth,
                hearthConfigProvider: () => FlowGuardianService != null ? FlowGuardianService.GetPreferencesSnapshot() : null,
                eventBus: eventBus,
                clock: clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => WindowController != null && WindowController.IsSuppressedByFullscreenDnd);
            LanMeshSyncService.RealityLockReceiveHandler = (peerId, rlJson) => RealityLockService.ReceiveEphemeralLanScalarJson(peerId, rlJson);
            LanMeshSyncService.RealityLockChangedMainThreadCallback = () => RealityLockService.Tick(0f);
            DeskWindow3DService = new DeskWindow3DService(
                Storage as IDeskWindow3DStorage,
                bridge,
                _windowAdapter,
                _windowAdapter as IWin32StereoDisplayProbe,
                WebcamPoseMirrorService,
                VramBudgetScheduler,
                clock,
                isDndProbe: () => WindowController != null && WindowController.IsSuppressedByFullscreenDnd);
            QuietPulseService = new QuietPulseService(
                Storage as IQuietPulseStorage,
                Storage,
                bridge,
                WebcamPoseMirrorService,
                PomodoroController,
                VoiceManager,
                eventBus,
                clock: clock,
                isDndProbe: () => WindowController != null && WindowController.IsSuppressedByFullscreenDnd);
            LanMeshSyncService.QuietPulseSignalReceiveHandler = (peerId, qpJson) => QuietPulseService.HandleIncomingLanSignalJson(peerId, qpJson);
            LanMeshSyncService.QuietPulseChangedMainThreadCallback = () => QuietPulseService.DrainPendingLanActionsOnMainThread();
            McpUndoJournal = new McpActionUndoJournal(Storage, eventBus, clock, ReminderController);
            PersonalAssistantService = new PersonalAssistantActionService(Storage, ReminderController, eventBus, clock, bridge, storageRoot, McpUndoJournal);
            RpsActivityService = new RpsMiniActivityService(bridge, BondAndRoutineService, eventBus);
            DoodleActivityService = new DoodleGuessActivityService(Storage, LlmProvider, bridge, BondAndRoutineService, eventBus);
            StudyTriviaService = new StudyTriviaActivityService(RagStudyService, bridge, BondAndRoutineService, eventBus);
            SocraticDebateService = new SocraticDebateService(
                Storage,
                RagStudyService,
                LlmProvider,
                bridge,
                VoiceManager,
                CharacterRosterService,
                BondAndRoutineService,
                eventBus,
                clock);
            Func<bool> isStoryBlocked = () => StoryController != null && StoryController.IsStoryActive;
            BilingualTheaterService = new BilingualTheaterService(
                Storage as IBilingualTheaterStorage,
                RagStudyService,
                bridge,
                VoiceManager,
                SingingService,
                FullDuplexVoiceService,
                LlmProvider,
                eventBus,
                clock,
                isBlockedByHigherPriority: () =>
                    (StoryController != null && StoryController.IsStoryActive) ||
                    (LiveConcertService != null && LiveConcertService.IsHoldingStageResources) ||
                    (WindowController != null && (WindowController.CurrentMode == DesktopWindowMode.Overlay || WindowController.IsSuppressedByFullscreenDnd)) ||
                    (LongevityService != null && LongevityService.GetSnapshot().IsColdHibernated),
                onYieldOtherActivities: () =>
                {
                    if (RpsActivityService.IsActive) RpsActivityService.CancelMatch();
                    if (DoodleActivityService.IsActive) DoodleActivityService.StopSession();
                    if (StudyTriviaService.IsActive) StudyTriviaService.StopBlitz();
                    if (SocraticDebateService.IsActive) SocraticDebateService.CloseDebate();
                });
            FullDuplexVoiceService.LanguageHintOverrideProvider = () => BilingualTheaterService?.GetActiveLanguageHintForMic();
            FullDuplexVoiceService.ShadowingUtteranceIntercept = (pcm, sr, text) =>
                BilingualTheaterService != null && BilingualTheaterService.TryHandleInterceptedShadowUtterance(pcm, sr, text);
            RpsActivityService.BindPriorityArbitration(isStoryBlocked, () => { if (DoodleActivityService.IsActive) DoodleActivityService.StopSession(); if (StudyTriviaService.IsActive) StudyTriviaService.StopBlitz(); if (SocraticDebateService.IsActive) SocraticDebateService.CloseDebate(); if (BilingualTheaterService.IsActive) BilingualTheaterService.CloseTheater("Yielded to RPS"); });
            DoodleActivityService.BindPriorityArbitration(isStoryBlocked, () => { if (RpsActivityService.IsActive) RpsActivityService.CancelMatch(); if (StudyTriviaService.IsActive) StudyTriviaService.StopBlitz(); if (SocraticDebateService.IsActive) SocraticDebateService.CloseDebate(); if (BilingualTheaterService.IsActive) BilingualTheaterService.CloseTheater("Yielded to Doodle"); });
            StudyTriviaService.BindPriorityArbitration(isStoryBlocked, () => { if (RpsActivityService.IsActive) RpsActivityService.CancelMatch(); if (DoodleActivityService.IsActive) DoodleActivityService.StopSession(); if (SocraticDebateService.IsActive) SocraticDebateService.CloseDebate(); if (BilingualTheaterService.IsActive) BilingualTheaterService.CloseTheater("Yielded to Trivia"); });
            SocraticDebateService.BindPriorityArbitration(isStoryBlocked, () => { if (RpsActivityService.IsActive) RpsActivityService.CancelMatch(); if (DoodleActivityService.IsActive) DoodleActivityService.StopSession(); if (StudyTriviaService.IsActive) StudyTriviaService.StopBlitz(); if (BilingualTheaterService.IsActive) BilingualTheaterService.CloseTheater("Yielded to Socratic Debate"); });

            Context.RegisterService(WindowController);
            Context.RegisterService(VoiceManager);
            Context.RegisterService(PushToTalkController);
            Context.RegisterService(SoundscapeMixer);
            Context.RegisterService(CursorController);
            Context.RegisterService(TactileReactionService);
            Context.RegisterService(InteractiveRoomService);
            Context.RegisterService(BondAndRoutineService);
            Context.RegisterService(AutonomyController);
            Context.RegisterService(PomodoroController);
            Context.RegisterService(ReminderController);
            Context.RegisterService(StoryController);
            Context.RegisterService(MemoryDistillationService);
            Context.RegisterService(McpBridgeService);
            Context.RegisterService(LanQrSyncService);
            Context.RegisterService(LanMeshSyncService);
            Context.RegisterService(WindowsWidgetSummaryService);
            Context.RegisterService(TextToDanceService);
            Context.RegisterService(MixamoFbxImportService);
            Context.RegisterService(CharacterRosterService);
            Context.RegisterService(GroupChatDirectorService);
            Context.RegisterService<IScreenCaptureProvider>(ScreenCaptureProvider);
            Context.RegisterService(RagStudyService);
            Context.RegisterService(WatchAlongService);
            Context.RegisterService(MusicVideoDirectorService);
            Context.RegisterService(WebcamPoseMirrorService);
            Context.RegisterService(ChoreographyCoachService);
            Context.RegisterService(PhotoModeDiaryService);
            Context.RegisterService(LivingPhotoWallService);
            Context.RegisterService(LookDevShaderLabService);
            Context.RegisterService(MoodWeatherService);
            Context.RegisterService(LanternGuardrailsService);
            Context.RegisterService(GentleSenseService);
            Context.RegisterService(FlowGuardianService);
            Context.RegisterService(SleepSanctuaryService);
            Context.RegisterService(LiveConcertService);
            Context.RegisterService(BilingualTheaterService);
            Context.RegisterService(RealityLockService);
            Context.RegisterService(DeskWindow3DService);
            Context.RegisterService(QuietPulseService);
            Context.RegisterService(LivingScrapbookService);
            Context.RegisterService(WardrobeStudioService);
            Context.RegisterService(FullDuplexVoiceService);
            Context.RegisterService(SingingService);
            Context.RegisterService(VirtualCameraService);
            Context.RegisterService(AudioStemRoutingService);
            Context.RegisterService<IAudioStemRouter>(AudioStemRoutingService);
            Context.RegisterService(CreatorModPackService);
            Context.RegisterService(McpUndoJournal);
            Context.RegisterService(PersonalAssistantService);
            Context.RegisterService(RpsActivityService);
            Context.RegisterService(DoodleActivityService);
            Context.RegisterService(StudyTriviaService);
            Context.RegisterService(SocraticDebateService);
            Context.RegisterService<ICompanionChatDispatcher>(CompanionUi);
            Context.RegisterService(CompanionUi);

            _modules.Clear();
            _modules.Add(WindowController);
            _modules.Add(VoiceManager);
            if (VoiceSidecarManager is ICompanionModule sidecarModule)
            {
                _modules.Add(sidecarModule);
            }
            _modules.Add(PushToTalkController);
            _modules.Add(SoundscapeMixer);
            _modules.Add(CursorController);
            _modules.Add(AutonomyController);
            _modules.Add(PomodoroController);
            _modules.Add(ReminderController);
            _modules.Add(StoryController);
            _modules.Add(MemoryDistillationService);
            _modules.Add(McpBridgeService);
            _modules.Add(LanQrSyncService);
            _modules.Add(TextToDanceService);
            _modules.Add(CompanionUi);

            _initializedModuleCount = 0;
            for (int i = 0; i < _modules.Count; i++)
            {
                _modules[i].Initialize(Context);
                _initializedModuleCount = i + 1;
            }
            AudioStemRoutingService?.AttachToHosts(VoiceManager, SingingService, SoundscapeMixer);

            if (bridge != null)
            {
                bridge.EnvironmentDirector?.SetClock(clock);
                bridge.ActivityController?.BindEventBus(eventBus);
                bridge.WardrobeController?.BindEventBus(eventBus);
                if (bridge.DanceController != null)
                {
                    bridge.DanceController.BindAudioSource(SoundscapeMixer);
                    bridge.DanceController.RefreshExternalDances();
                }
                CharacterRosterService.AttachGroupDirector(bridge, SoundscapeMixer);
                bridge.BindExternalRhythmClockProvider(() =>
                    SingingService != null && SingingService.IsSinging
                        ? (true, SingingService.CurrentBeatFloat, SingingService.ActiveSongBpm)
                        : (false, 0f, 120f));
                bridge.RhythmCheerController.OnSessionCompleted -= HandleRhythmCheerSessionCompleted;
                bridge.RhythmCheerController.OnSessionCompleted += HandleRhythmCheerSessionCompleted;
            }

            eventBus.Subscribe<CompanionQuitRequestedEvent>(HandleQuitRequested);
            eventBus.Subscribe<LongevityStateChangedEvent>(HandleLongevityStateChanged);
            eventBus.Subscribe<VramBudgetChangedEvent>(HandleVramBudgetChanged);

            var originalUrpScales = new Dictionary<UniversalRenderPipelineAsset, float>();
            if (Application.isPlaying && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset startupUrp)
            {
                originalUrpScales[startupUrp] = startupUrp.renderScale;
            }
            LongevityService?.BindRuntimeHooks(
                isInteractiveBusy: () =>
                {
                    VramBudgetSnapshot vramSnap = VramBudgetScheduler?.GetSnapshot();
                    bool hasActiveVramLease = vramSnap != null &&
                        ((vramSnap.Slot2 != null && vramSnap.Slot2.IsOccupied) ||
                         (vramSnap.Slot3 != null && vramSnap.Slot3.IsOccupied));
                    return hasActiveVramLease ||
                        (CompanionUi != null && CompanionUi.IsStreamingChat) ||
                        (VoiceManager != null && VoiceManager.IsSpeaking) ||
                        (PushToTalkController != null && PushToTalkController.IsRecording) ||
                        (FullDuplexVoiceService != null && (FullDuplexVoiceService.IsEnabled || FullDuplexVoiceService.IsUserSpeaking)) ||
                        (SingingService != null && SingingService.IsSinging) ||
                        (LiveConcertService != null && LiveConcertService.IsConcertActive) ||
                        (BilingualTheaterService != null && BilingualTheaterService.IsActive) ||
                        (MusicVideoDirectorService != null && (MusicVideoDirectorService.IsDirectorActive || MusicVideoDirectorService.IsExporting)) ||
                        (WebcamPoseMirrorService != null && (WebcamPoseMirrorService.IsMirrorEnabled || WebcamPoseMirrorService.IsLivePoseOverrideActive)) ||
                        (ChoreographyCoachService != null && ChoreographyCoachService.IsActive) ||
                        (StoryController != null && StoryController.IsStoryActive) ||
                        (SocraticDebateService != null && SocraticDebateService.IsActive) ||
                        (RpsActivityService != null && RpsActivityService.IsActive) ||
                        (DoodleActivityService != null && DoodleActivityService.IsActive) ||
                        (StudyTriviaService != null && StudyTriviaService.IsActive) ||
                        (WatchAlongService != null && WatchAlongService.IsWatching) ||
                        (VirtualCameraService != null && VirtualCameraService.IsRunning) ||
                        (LanQrSyncService != null && LanQrSyncService.IsListening) ||
                        (LanMeshSyncService != null && LanMeshSyncService.IsBinaryTransferInProgress) ||
                        (bridge?.DanceController != null && bridge.DanceController.IsDanceActive);
                },
                applyRenderScale: scale =>
                {
                    if (!Application.isPlaying) return;
                    if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
                    {
                        if (!originalUrpScales.ContainsKey(urp))
                        {
                            originalUrpScales[urp] = urp.renderScale;
                        }
                        urp.renderScale = Mathf.Clamp(scale, 0.5f, 1.0f);
                    }
                },
                applySplatGovernor: (density, paused) =>
                {
                    GaussianSplatRenderer splat = bridge?.BackdropController?.ActiveGaussianSplatRenderer;
                    if (splat != null)
                    {
                        splat.SetDensityScale(density);
                        splat.SetPausedForHibernation(paused);
                    }
                },
                applySpringBoneTickInterval: interval =>
                {
                    bridge?.SetSpringBoneTickInterval(interval);
                },
                applyFramePacing: (fps, frameInterval) =>
                {
                    if (!Application.isPlaying) return;
                    Application.targetFrameRate = Mathf.Clamp(fps, 1, 120);
                    OnDemandRendering.renderFrameInterval = Mathf.Clamp(frameInterval, 1, 30);
                },
                restoreRenderScaleOnDispose: () =>
                {
                    foreach (var kvp in originalUrpScales)
                    {
                        if (kvp.Key != null)
                        {
                            kvp.Key.renderScale = kvp.Value;
                        }
                    }
                    originalUrpScales.Clear();
                    OnDemandRendering.renderFrameInterval = 1;
                });

            ApplyPersistedStartupState();
            IsInitialized = true;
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
