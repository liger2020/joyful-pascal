using System;
using System.Collections.Generic;
using System.IO;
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
    /// Value container holding the composed adapters, services, and context created by
    /// <see cref="DesktopServiceCompositionRoot"/> during <see cref="DesktopCompanionApp.InitializeApp"/>.
    /// </summary>
    internal sealed class DesktopComposedServices
    {
        public ISystemClock Clock;
        public CompanionEventBus EventBus;
        public MiyukiUnityBridge Bridge;
        public IWindowNativeAdapter WindowAdapter;
        public IVoiceProvider VoiceProvider;
        public LocalAmbientHearthClient SharedAmbientHearth;

        public CompanionContext Context;
        public ICompanionStorage Storage;
        public ILlmProvider LlmProvider;
        public IGpuVramBudgetScheduler VramBudgetScheduler;
        public MiyukiLongevityService LongevityService;
        public McpActionUndoJournal McpUndoJournal;
        public IVoiceSidecarManager VoiceSidecarManager;
        public ILmStudioProcessManager LmStudioManager;
        public ISttProvider SttProvider;
        public IAvatarRuntimeLoader AvatarLoader;
        public DesktopWindowController WindowController;
        public DesktopVoiceManager VoiceManager;
        public DesktopPushToTalkController PushToTalkController;
        public MiyukiSoundscapeMixer SoundscapeMixer;
        public DesktopCursorAndTouchController CursorController;
        public TactileReactionService TactileReactionService;
        public InteractiveRoomAndPropService InteractiveRoomService;
        public CompanionBondAndRoutineService BondAndRoutineService;
        public IdleAutonomyController AutonomyController;
        public PomodoroFocusController PomodoroController;
        public ReminderAndTodoController ReminderController;
        public MiyukiStoryController StoryController;
        public MemoryDistillationService MemoryDistillationService;
        public LocalMcpBridgeService McpBridgeService;
        public LanQrSyncService LanQrSyncService;
        public LanContinuousMeshSyncService LanMeshSyncService;
        public WindowsWidgetSummaryService WindowsWidgetSummaryService;
        public TextToDanceService TextToDanceService;
        public MixamoFbxImportService MixamoFbxImportService;
        public CharacterRosterService CharacterRosterService;
        public GroupChatDirectorService GroupChatDirectorService;
        public IScreenCaptureProvider ScreenCaptureProvider;
        public LocalRagStudyService RagStudyService;
        public WatchAlongVlmService WatchAlongService;
        public MusicVideoDirectorService MusicVideoDirectorService;
        public WebcamPoseMirrorService WebcamPoseMirrorService;
        public ChoreographyCoachService ChoreographyCoachService;
        public PhotoModeDiaryService PhotoModeDiaryService;
        public LivingPhotoWallService LivingPhotoWallService;
        public LivingScrapbookService LivingScrapbookService;
        public WardrobeStudioService WardrobeStudioService;
        public FullDuplexVoiceService FullDuplexVoiceService;
        public MiyukiSingingService SingingService;
        public VirtualCameraOutputService VirtualCameraService;
        public AudioStemRoutingService AudioStemRoutingService;
        public CreatorModPackService CreatorModPackService;
        public LookDevShaderLabService LookDevShaderLabService;
        public MoodWeatherEngineService MoodWeatherService;
        public LanternGuardrailsService LanternGuardrailsService;
        public GentleSenseFatigueService GentleSenseService;
        public DeepWorkFlowGuardianService FlowGuardianService;
        public SleepSanctuaryService SleepSanctuaryService;
        public LiveConcertDirectorService LiveConcertService;
        public BilingualTheaterService BilingualTheaterService;
        public RealityLockService RealityLockService;
        public DeskWindow3DService DeskWindow3DService;
        public QuietPulseService QuietPulseService;
        public PersonalAssistantActionService PersonalAssistantService;
        public RpsMiniActivityService RpsActivityService;
        public DoodleGuessActivityService DoodleActivityService;
        public StudyTriviaActivityService StudyTriviaService;
        public SocraticDebateService SocraticDebateService;
        public DesktopCompanionUi CompanionUi;
        public WindowsStartupManager StartupManager;
    }

    /// <summary>
    /// Composition root helper responsible for wiring Desktop storage, Win32/SAPI/LLM/sidecar providers,
    /// domain services, cross-service callbacks, deterministic 15-module ordering, and longevity runtime hooks.
    /// Compiled in <c>JoyfulPascal.Desktop</c> so Win32, Services, Avatar, Core, and UI boundaries stay acyclic.
    /// </summary>
    internal static class DesktopServiceCompositionRoot
    {
        public static DesktopComposedServices BuildServiceGraph(MiyukiUnityBridge[] sceneBridges)
        {
            var g = new DesktopComposedServices
            {
                Clock = new SystemClock(),
                EventBus = new CompanionEventBus(),
                Bridge = ResolveSceneBridge(sceneBridges)
            };
            g.Bridge?.ResolveReferences();

            ComposeCoreInfrastructure(g, out CompanionSettingsDto startupCompanion, out DesktopSettingsDto startupDesktop, out string storageRoot);
            ComposeDomainServices(g, startupCompanion, startupDesktop, storageRoot);
            RegisterDomainServicesOnContext(g);
            return g;
        }

        public static void PopulateOrderedModules(DesktopComposedServices g, List<ICompanionModule> modules)
        {
            modules.Clear();
            modules.Add(g.WindowController);
            modules.Add(g.VoiceManager);
            if (g.VoiceSidecarManager is ICompanionModule sidecarModule)
            {
                modules.Add(sidecarModule);
            }
            modules.Add(g.PushToTalkController);
            modules.Add(g.SoundscapeMixer);
            modules.Add(g.CursorController);
            modules.Add(g.AutonomyController);
            modules.Add(g.PomodoroController);
            modules.Add(g.ReminderController);
            modules.Add(g.StoryController);
            modules.Add(g.MemoryDistillationService);
            modules.Add(g.McpBridgeService);
            modules.Add(g.LanQrSyncService);
            modules.Add(g.TextToDanceService);
            modules.Add(g.CompanionUi);
        }

        public static void BindPostInitRuntimeHooks(
            DesktopComposedServices g,
            Action<RhythmCheerSessionSummary> onRhythmCheerSessionCompleted)
        {
            g.AudioStemRoutingService?.AttachToHosts(g.VoiceManager, g.SingingService, g.SoundscapeMixer);

            MiyukiUnityBridge bridge = g.Bridge;
            if (bridge != null)
            {
                bridge.EnvironmentDirector?.SetClock(g.Clock);
                bridge.ActivityController?.BindEventBus(g.EventBus);
                bridge.WardrobeController?.BindEventBus(g.EventBus);
                if (bridge.DanceController != null)
                {
                    bridge.DanceController.BindAudioSource(g.SoundscapeMixer);
                    bridge.DanceController.RefreshExternalDances();
                }
                g.CharacterRosterService.AttachGroupDirector(bridge, g.SoundscapeMixer);
                bridge.BindExternalRhythmClockProvider(() =>
                    g.SingingService != null && g.SingingService.IsSinging
                        ? (true, g.SingingService.CurrentBeatFloat, g.SingingService.ActiveSongBpm)
                        : (false, 0f, 120f));
                bridge.RhythmCheerController.OnSessionCompleted -= onRhythmCheerSessionCompleted;
                bridge.RhythmCheerController.OnSessionCompleted += onRhythmCheerSessionCompleted;
            }

            BindLongevityRuntimeHooks(g);
        }

        private static MiyukiUnityBridge ResolveSceneBridge(MiyukiUnityBridge[] sceneBridges)
        {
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
            return bridge;
        }

        private static void ComposeCoreInfrastructure(
            DesktopComposedServices g,
            out CompanionSettingsDto startupCompanion,
            out DesktopSettingsDto startupDesktop,
            out string storageRoot)
        {
            storageRoot = DesktopCompanionApp.StorageRootOverrideForTests;
            ICryptoProvider cryptoProvider = DesktopCompanionApp.CryptoProviderOverrideForTests ?? new DpapiCryptoProvider();
            var repository = new DesktopStateRepository(storageRoot, cryptoProvider: cryptoProvider, clock: g.Clock, eventBus: g.EventBus);
            g.Storage = repository;

            g.WindowAdapter = DesktopCompanionApp.WindowAdapterOverrideForTests ?? new Win32WindowNativeAdapter();
            g.VoiceProvider = DesktopCompanionApp.VoiceProviderOverrideForTests ?? new WindowsSapiVoice();
            IStartupRegistryAdapter startupAdapter = DesktopCompanionApp.StartupAdapterOverrideForTests;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            startupAdapter ??= new Win32StartupRegistryAdapter();
#endif
            g.StartupManager = new WindowsStartupManager(startupAdapter);

            string customModelsDir = !string.IsNullOrWhiteSpace(storageRoot)
                ? Path.Combine(storageRoot, "custom_models")
                : null;
            g.AvatarLoader = g.Bridge != null
                ? new VrmRuntimeAvatarLoader(g.Bridge, g.EventBus, customModelsDir)
                : null;

            CreatorModPackService.PreRegisterInstalledVoicePresets(g.Storage);
            startupCompanion = g.Storage.LoadCompanionSettings();
            startupDesktop = g.Storage.LoadDesktopSettings();

            VramProfileKind startupVramProfile = VramProfileCatalog.ParseConfigString(startupDesktop.vramProfileMode);
            int detectedVramMb = SystemInfo.graphicsMemorySize;
            g.VramBudgetScheduler = new GpuVramBudgetScheduler(g.EventBus, g.Clock, startupVramProfile, detectedVramMb)
            {
                PromptPrefixCacheEnabled = startupDesktop.vramPromptPrefixCacheEnabled
            };

            g.LlmProvider = DesktopCompanionApp.LlmProviderOverrideForTests
                ?? new LocalLlmClient(g.Clock, new LocalPersonaFallback(g.Clock), g.EventBus, g.VramBudgetScheduler);
            (g.LlmProvider as LocalLlmClient)?.AttachVramScheduler(g.VramBudgetScheduler);
            g.VoiceSidecarManager = DesktopCompanionApp.SidecarManagerOverrideForTests ?? new LocalVoiceSidecarManager();
            g.LmStudioManager = DesktopCompanionApp.LmStudioManagerOverrideForTests ?? new LmStudioProcessManager(g.LlmProvider, startupDesktop.lmStudioUrl);
            g.SttProvider = DesktopCompanionApp.SttProviderOverrideForTests ?? new LocalWhisperSttClient(g.EventBus);

            g.VramBudgetScheduler.RegisterSlot2UnloadHandler(async (modelId, ct) =>
            {
                DesktopSettingsDto latest = g.Storage?.LoadDesktopSettings() ?? new DesktopSettingsDto();
                LlmBackendKind activeBackend = latest.ResolveLlmBackendKind();
                if (activeBackend == LlmBackendKind.Ollama && g.LlmProvider is LocalLlmClient localClient)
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
                if (activeBackend == LlmBackendKind.LmStudio && g.LmStudioManager is ILmStudioVramControl vramControl)
                {
                    LmStudioConnectResult unloadRes = await vramControl.UnloadModelAsync(modelId, ct);
                    return unloadRes != null && unloadRes.Success;
                }
                // llama.cpp manages single-slot eviction inline via server slots without external CLI unload.
                return true;
            });

            g.VoiceSidecarManager.Configure(
                VoiceProsodyMapper.ParseLanguage(startupDesktop.voiceLanguage),
                startupDesktop.autoManageVoiceEngines,
                startupDesktop.neuralTtsUrl,
                startupDesktop.voiceVoxUrl);

            g.Context = new CompanionContext(g.Clock, g.EventBus, g.Bridge, g.WindowAdapter, g.AvatarLoader);
            g.LongevityService = new MiyukiLongevityService(
                g.VramBudgetScheduler,
                g.WindowAdapter,
                g.Storage,
                g.LlmProvider,
                g.EventBus,
                g.Clock);

            g.Context.RegisterService<ICompanionStorage>(g.Storage);
            g.Context.RegisterService<ILlmProvider>(g.LlmProvider);
            g.Context.RegisterService<IGpuVramBudgetScheduler>(g.VramBudgetScheduler);
            g.Context.RegisterService(g.LongevityService);
            g.Context.RegisterService<IVoiceSidecarManager>(g.VoiceSidecarManager);
            g.Context.RegisterService<ILmStudioProcessManager>(g.LmStudioManager);
            g.Context.RegisterService<ISttProvider>(g.SttProvider);
            g.Context.RegisterService<WindowsStartupManager>(g.StartupManager);
        }

        private static void ComposeDomainServices(
            DesktopComposedServices g,
            CompanionSettingsDto startupCompanion,
            DesktopSettingsDto startupDesktop,
            string storageRoot)
        {
            MiyukiUnityBridge bridge = g.Bridge;
            CompanionEventBus eventBus = g.EventBus;
            ISystemClock clock = g.Clock;

            g.WindowController = new DesktopWindowController();
            g.VoiceManager = new DesktopVoiceManager(
                g.VoiceProvider,
                companionSettings: startupCompanion,
                desktopSettings: startupDesktop,
                sidecarManager: g.VoiceSidecarManager);
            g.PushToTalkController = new DesktopPushToTalkController();
            g.SoundscapeMixer = new MiyukiSoundscapeMixer();
            g.CursorController = new DesktopCursorAndTouchController(g.WindowController);
            g.TactileReactionService = new TactileReactionService(g.LlmProvider, g.Storage, eventBus, clock);
            g.InteractiveRoomService = new InteractiveRoomAndPropService(bridge, g.SoundscapeMixer, g.TactileReactionService, eventBus);
            g.BondAndRoutineService = new CompanionBondAndRoutineService(g.Storage, eventBus, clock, bridge, g.VoiceManager);
            g.TactileReactionService.SetCompanionStateContextProvider(() => g.BondAndRoutineService?.BuildLlmContextLine());
            g.AutonomyController = new IdleAutonomyController();
            g.PomodoroController = new PomodoroFocusController(g.WindowController);
            g.ReminderController = new ReminderAndTodoController(g.Storage);
            g.StoryController = new MiyukiStoryController();
            g.MemoryDistillationService = new MemoryDistillationService();
            g.McpBridgeService = new LocalMcpBridgeService();
            g.LanQrSyncService = new LanQrSyncService();
            g.LanMeshSyncService = new LanContinuousMeshSyncService(g.Storage, eventBus, clock);
            g.LanternGuardrailsService = new LanternGuardrailsService(
                g.Storage,
                g.LlmProvider,
                eventBus,
                clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => g.WindowController != null && g.WindowController.IsSuppressedByFullscreenDnd);
            g.LanMeshSyncService.WellbeingStateExportHandler = () => g.LanternGuardrailsService.ExportStateJson();
            g.LanMeshSyncService.WellbeingStateMergeHandler = remoteJson => g.LanternGuardrailsService.MergeRemoteStateJson(remoteJson, publishEvents: false);
            g.LanMeshSyncService.WellbeingStateChangedMainThreadCallback = () => g.LanternGuardrailsService.PublishLatestStateSnapshot();
            g.LanQrSyncService.QrUriEnricher = (baseUri, sid) => g.LanMeshSyncService.EnrichQrUriWithMeshHints(baseUri, sid);
            g.LanQrSyncService.OnPairingSyncSucceeded = (sid, masterKey, remoteIp) =>
                g.LanMeshSyncService.EnrollFromCompletedQrPairing(sid, masterKey, remoteIp, autoStartListener: true);
            g.WindowsWidgetSummaryService = new WindowsWidgetSummaryService(
                g.Storage, eventBus, clock, g.WindowAdapter as IWin32TrayNotificationHost, storageRoot);
            g.TextToDanceService = new TextToDanceService();
            g.MixamoFbxImportService = new MixamoFbxImportService(bridge?.DanceController);
            g.CharacterRosterService = new CharacterRosterService(g.Storage, eventBus, clock, storageRoot, g.AvatarLoader, g.SoundscapeMixer);
            g.GroupChatDirectorService = new GroupChatDirectorService(g.CharacterRosterService, g.Storage, g.LlmProvider, g.VoiceManager, eventBus, clock);
            g.GroupChatDirectorService.AttachLanternGuardrails(g.LanternGuardrailsService);
            g.ScreenCaptureProvider = DesktopCompanionApp.ScreenCaptureOverrideForTests ?? new Win32ScreenCaptureProvider();
            g.RagStudyService = new LocalRagStudyService(g.Storage, g.LlmProvider, eventBus, clock, g.VramBudgetScheduler);
            g.WatchAlongService = new WatchAlongVlmService(
                g.ScreenCaptureProvider,
                g.Storage,
                g.LlmProvider,
                g.GroupChatDirectorService,
                g.WindowController,
                bridge,
                eventBus,
                clock);
            g.MusicVideoDirectorService = new MusicVideoDirectorService(
                bridge, g.SoundscapeMixer, eventBus, vramScheduler: g.VramBudgetScheduler, storageRoot: storageRoot);
            g.WebcamPoseMirrorService = new WebcamPoseMirrorService(bridge, eventBus: eventBus, clock: clock, vramScheduler: g.VramBudgetScheduler);
            g.ChoreographyCoachService = new ChoreographyCoachService(bridge, g.WebcamPoseMirrorService, g.Storage, g.BondAndRoutineService, g.SoundscapeMixer, eventBus, clock, g.StoryController);
            g.PhotoModeDiaryService = new PhotoModeDiaryService(bridge, g.Storage, g.CharacterRosterService, eventBus, clock);
            g.LivingPhotoWallService = new LivingPhotoWallService(g.Storage, g.PhotoModeDiaryService, bridge, g.LlmProvider, g.BondAndRoutineService, eventBus, clock);
            g.LivingScrapbookService = new LivingScrapbookService(g.Storage, g.LivingPhotoWallService, g.StoryController, g.BondAndRoutineService, bridge, eventBus, clock);
            g.WardrobeStudioService = new WardrobeStudioService(g.Storage, bridge, eventBus, clock, storageRoot);
            g.CompanionUi = new DesktopCompanionUi();
            g.FullDuplexVoiceService = new FullDuplexVoiceService(
                bridge,
                g.VoiceManager,
                g.PushToTalkController,
                g.SttProvider,
                () => g.CompanionUi,
                eventBus);
            g.SingingService = new MiyukiSingingService(
                bridge,
                g.SoundscapeMixer,
                g.VoiceManager,
                eventBus,
                vramScheduler: g.VramBudgetScheduler,
                rosterService: g.CharacterRosterService,
                storage: g.Storage as ISingingV2Storage,
                clock: clock);
            g.VirtualCameraService = new VirtualCameraOutputService(
                bridge,
                eventBus,
                primaryTextureSinkOverride: new Win32SpoutDx11TextureSink(setAsActiveSender: true),
                closeupTextureSinkOverride: new Win32SpoutDx11TextureSink(setAsActiveSender: false),
                ownsTextureSinks: true);
            g.AudioStemRoutingService = new AudioStemRoutingService(
                audioSink: new Win32AudioStemSink(),
                eventBus: eventBus,
                sapiFallbackProbe: () => (g.VoiceManager != null && g.VoiceManager.LastPlaybackUsedSapiFallback) ||
                                         (g.VoiceProvider != null && g.VoiceProvider.IsSpeaking));
            g.CreatorModPackService = new CreatorModPackService(g.Storage, bridge, g.SingingService, eventBus, clock);
            g.LookDevShaderLabService = new LookDevShaderLabService(bridge, storageRoot);
            g.MoodWeatherService = new MoodWeatherEngineService(
                bridge,
                g.SoundscapeMixer,
                g.BondAndRoutineService,
                g.PomodoroController,
                g.AutonomyController,
                eventBus,
                clock,
                storageRoot,
                isHigherPriorityStageActive: () =>
                    (bridge != null && bridge.DanceController != null && bridge.DanceController.IsDanceActive) ||
                    (bridge != null && bridge.IsGroupDanceActive) ||
                    (g.StoryController != null && g.StoryController.IsStoryActive) ||
                    (g.LiveConcertService != null && g.LiveConcertService.IsConcertActive));

            ComposeWellbeingStageAndActivityServices(g, storageRoot);
        }

        private static void ComposeWellbeingStageAndActivityServices(DesktopComposedServices g, string storageRoot)
        {
            MiyukiUnityBridge bridge = g.Bridge;
            CompanionEventBus eventBus = g.EventBus;
            ISystemClock clock = g.Clock;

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
                float gCh = Mathf.Clamp((f4WarmActive ? f4WarmTint.g : 1f) * (c2WarmActive ? c2WarmTint.g : 1f) * (c6WarmActive ? c6WarmTint.g : 1f), 0.82f, 1.18f);
                float b = Mathf.Clamp((f4WarmActive ? f4WarmTint.b : 1f) * (c2WarmActive ? c2WarmTint.b : 1f) * (c6WarmActive ? c6WarmTint.b : 1f), 0.82f, 1.18f);
                bridge?.SetGentleWarmthTint(r, gCh, b, true);
            };

            g.GentleSenseService = new GentleSenseFatigueService(
                g.Storage,
                g.WindowAdapter,
                eventBus,
                clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => g.WindowController != null && g.WindowController.IsSuppressedByFullscreenDnd,
                onWarmthTintChanged: (r, gCh, b, active) =>
                {
                    f4WarmActive = active;
                    f4WarmTint = active ? new Color(r, gCh, b, 1f) : Color.white;
                    applyCoordinatedWarmth();
                });
            g.MoodWeatherService.SetOptionalBiometricSource(g.GentleSenseService);
            g.FullDuplexVoiceService.OnUtterancePcmCapturedForAnalysis = (pcm, sr) => g.GentleSenseService?.IngestVocalUtterancePcm(pcm, sr);
            g.FullDuplexVoiceService.OnMicWindowPcmForDuetCoach = (pcm, len, sr) => g.SingingService?.IngestLiveDuetMicPcm(pcm, len, sr);
            g.FullDuplexVoiceService.IsDuetCoachCaptureActiveProbe = () => g.SingingService != null && g.SingingService.IsSinging && g.SingingService.V2Preferences.duetCoachOptIn;
            g.PushToTalkController.OnUtterancePcmCapturedForAnalysis = (pcm, sr) => g.GentleSenseService?.IngestVocalUtterancePcm(pcm, sr);

            Func<bool> isPerformanceStageActive = () =>
                (bridge != null && bridge.DanceController != null && bridge.DanceController.IsDanceActive) ||
                (bridge != null && bridge.IsGroupDanceActive) ||
                (g.StoryController != null && g.StoryController.IsStoryActive) ||
                (g.SingingService != null && g.SingingService.IsSinging) ||
                (g.LiveConcertService != null && g.LiveConcertService.IsConcertActive);

            g.SharedAmbientHearth = new LocalAmbientHearthClient();
            g.FlowGuardianService = new DeepWorkFlowGuardianService(
                g.Storage,
                g.ScreenCaptureProvider as IForegroundWindowMetadataProvider,
                g.McpBridgeService,
                g.SoundscapeMixer,
                bridge,
                g.GentleSenseService,
                g.PomodoroController,
                g.WindowsWidgetSummaryService,
                ambientHearth: g.SharedAmbientHearth,
                eventBus: eventBus,
                clock: clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => g.WindowController != null && g.WindowController.IsSuppressedByFullscreenDnd,
                isDanceOrSpeechProbe: () => isPerformanceStageActive() || (g.VoiceManager != null && g.VoiceManager.IsSpeaking),
                isPerformanceStageProbe: isPerformanceStageActive,
                onWarmthTintChanged: (r, gCh, b, active) =>
                {
                    c2WarmActive = active;
                    c2WarmTint = active ? new Color(r, gCh, b, 1f) : Color.white;
                    applyCoordinatedWarmth();
                });
            g.LanMeshSyncService.FlowShieldExportHandler = () => g.FlowGuardianService.ExportFlowShieldJson();
            g.LanMeshSyncService.FlowShieldMergeHandler = remoteJson => g.FlowGuardianService.MergeRemoteFlowShieldJson(remoteJson, publishEvents: false);
            g.LanMeshSyncService.FlowShieldChangedMainThreadCallback = () => g.FlowGuardianService.PublishLatestStateSnapshot();

            g.SleepSanctuaryService = new SleepSanctuaryService(
                g.Storage as ISleepSanctuaryStorage,
                bridge,
                g.VoiceManager,
                g.SoundscapeMixer,
                ambientHearth: g.SharedAmbientHearth,
                ambientHearthConfigProbe: () =>
                {
                    FlowGuardianPreferences fp = g.FlowGuardianService != null ? g.FlowGuardianService.GetPreferencesSnapshot() : null;
                    return fp != null
                        ? (fp.ambientHearthEnabled, fp.ambientHearthHost, fp.ambientHearthPort, fp.ambientHearthPinnedCertSha256)
                        : (false, string.Empty, 443, string.Empty);
                },
                eventBus: eventBus,
                clock: clock,
                isDndProbe: () => g.WindowController != null && g.WindowController.IsSuppressedByFullscreenDnd,
                isPerformanceStageProbe: isPerformanceStageActive,
                onWarmthTintChanged: (r, gCh, b, active) =>
                {
                    c6WarmActive = active;
                    c6WarmTint = active ? new Color(r, gCh, b, 1f) : Color.white;
                    applyCoordinatedWarmth();
                });
            g.FullDuplexVoiceService.OnMicRmsSampleForSleepSanctuary = rms =>
            {
                g.SleepSanctuaryService?.IngestMicRmsSample(rms);
                g.BilingualTheaterService?.IngestMicBleedRms(rms);
            };
            g.LanMeshSyncService.SleepBioReceiveHandler = remoteJson => g.SleepSanctuaryService.ReceiveEphemeralLanBioJson(remoteJson);
            g.LanMeshSyncService.SleepBioChangedMainThreadCallback = () => g.SleepSanctuaryService.PublishLatestStateSnapshot();

            g.LiveConcertService = new LiveConcertDirectorService(
                bridge,
                g.CharacterRosterService,
                g.SoundscapeMixer,
                g.SingingService,
                g.MusicVideoDirectorService,
                g.VirtualCameraService,
                g.AudioStemRoutingService,
                g.VramBudgetScheduler,
                g.LongevityService,
                ambientHearth: g.SharedAmbientHearth,
                hearthConfigProvider: () => g.FlowGuardianService != null ? g.FlowGuardianService.GetPreferencesSnapshot() : null,
                eventBus: eventBus,
                clock: clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => g.WindowController != null && g.WindowController.IsSuppressedByFullscreenDnd);
            g.LanMeshSyncService.ConcertRemoteCommandHandler = (peerId, cmdJson) => g.LiveConcertService.HandleRemoteCommandJson(peerId, cmdJson);
            g.LanMeshSyncService.ConcertRemoteCommandMainThreadCallback = () => g.LiveConcertService.Tick(0f);

            g.RealityLockService = new RealityLockService(
                g.Storage as IRealityLockStorage,
                bridge,
                g.VoiceManager,
                g.ScreenCaptureProvider as IAmbientScreenColorProbe,
                ambientHearth: g.SharedAmbientHearth,
                hearthConfigProvider: () => g.FlowGuardianService != null ? g.FlowGuardianService.GetPreferencesSnapshot() : null,
                eventBus: eventBus,
                clock: clock,
                isAsmrProbe: () => bridge != null && bridge.IsAsmrHeadRestActive,
                isDndProbe: () => g.WindowController != null && g.WindowController.IsSuppressedByFullscreenDnd);
            g.LanMeshSyncService.RealityLockReceiveHandler = (peerId, rlJson) => g.RealityLockService.ReceiveEphemeralLanScalarJson(peerId, rlJson);
            g.LanMeshSyncService.RealityLockChangedMainThreadCallback = () => g.RealityLockService.Tick(0f);

            g.DeskWindow3DService = new DeskWindow3DService(
                g.Storage as IDeskWindow3DStorage,
                bridge,
                g.WindowAdapter,
                g.WindowAdapter as IWin32StereoDisplayProbe,
                g.WebcamPoseMirrorService,
                g.VramBudgetScheduler,
                clock,
                isDndProbe: () => g.WindowController != null && g.WindowController.IsSuppressedByFullscreenDnd);
            g.QuietPulseService = new QuietPulseService(
                g.Storage as IQuietPulseStorage,
                g.Storage,
                bridge,
                g.WebcamPoseMirrorService,
                g.PomodoroController,
                g.VoiceManager,
                eventBus,
                clock: clock,
                isDndProbe: () => g.WindowController != null && g.WindowController.IsSuppressedByFullscreenDnd);
            g.LanMeshSyncService.QuietPulseSignalReceiveHandler = (peerId, qpJson) => g.QuietPulseService.HandleIncomingLanSignalJson(peerId, qpJson);
            g.LanMeshSyncService.QuietPulseChangedMainThreadCallback = () => g.QuietPulseService.DrainPendingLanActionsOnMainThread();

            g.McpUndoJournal = new McpActionUndoJournal(g.Storage, eventBus, clock, g.ReminderController);
            g.PersonalAssistantService = new PersonalAssistantActionService(g.Storage, g.ReminderController, eventBus, clock, bridge, storageRoot, g.McpUndoJournal);
            g.RpsActivityService = new RpsMiniActivityService(bridge, g.BondAndRoutineService, eventBus);
            g.DoodleActivityService = new DoodleGuessActivityService(g.Storage, g.LlmProvider, bridge, g.BondAndRoutineService, eventBus);
            g.StudyTriviaService = new StudyTriviaActivityService(g.RagStudyService, bridge, g.BondAndRoutineService, eventBus);
            g.SocraticDebateService = new SocraticDebateService(
                g.Storage,
                g.RagStudyService,
                g.LlmProvider,
                bridge,
                g.VoiceManager,
                g.CharacterRosterService,
                g.BondAndRoutineService,
                eventBus,
                clock);

            Func<bool> isStoryBlocked = () => g.StoryController != null && g.StoryController.IsStoryActive;
            g.BilingualTheaterService = new BilingualTheaterService(
                g.Storage as IBilingualTheaterStorage,
                g.RagStudyService,
                bridge,
                g.VoiceManager,
                g.SingingService,
                g.FullDuplexVoiceService,
                g.LlmProvider,
                eventBus,
                clock,
                isBlockedByHigherPriority: () =>
                    (g.StoryController != null && g.StoryController.IsStoryActive) ||
                    (g.LiveConcertService != null && g.LiveConcertService.IsHoldingStageResources) ||
                    (g.WindowController != null && (g.WindowController.CurrentMode == DesktopWindowMode.Overlay || g.WindowController.IsSuppressedByFullscreenDnd)) ||
                    (g.LongevityService != null && g.LongevityService.GetSnapshot().IsColdHibernated),
                onYieldOtherActivities: () =>
                {
                    if (g.RpsActivityService.IsActive) g.RpsActivityService.CancelMatch();
                    if (g.DoodleActivityService.IsActive) g.DoodleActivityService.StopSession();
                    if (g.StudyTriviaService.IsActive) g.StudyTriviaService.StopBlitz();
                    if (g.SocraticDebateService.IsActive) g.SocraticDebateService.CloseDebate();
                });
            g.FullDuplexVoiceService.LanguageHintOverrideProvider = () => g.BilingualTheaterService?.GetActiveLanguageHintForMic();
            g.FullDuplexVoiceService.ShadowingUtteranceIntercept = (pcm, sr, text) =>
                g.BilingualTheaterService != null && g.BilingualTheaterService.TryHandleInterceptedShadowUtterance(pcm, sr, text);

            g.RpsActivityService.BindPriorityArbitration(isStoryBlocked, () => { if (g.DoodleActivityService.IsActive) g.DoodleActivityService.StopSession(); if (g.StudyTriviaService.IsActive) g.StudyTriviaService.StopBlitz(); if (g.SocraticDebateService.IsActive) g.SocraticDebateService.CloseDebate(); if (g.BilingualTheaterService.IsActive) g.BilingualTheaterService.CloseTheater("Yielded to RPS"); });
            g.DoodleActivityService.BindPriorityArbitration(isStoryBlocked, () => { if (g.RpsActivityService.IsActive) g.RpsActivityService.CancelMatch(); if (g.StudyTriviaService.IsActive) g.StudyTriviaService.StopBlitz(); if (g.SocraticDebateService.IsActive) g.SocraticDebateService.CloseDebate(); if (g.BilingualTheaterService.IsActive) g.BilingualTheaterService.CloseTheater("Yielded to Doodle"); });
            g.StudyTriviaService.BindPriorityArbitration(isStoryBlocked, () => { if (g.RpsActivityService.IsActive) g.RpsActivityService.CancelMatch(); if (g.DoodleActivityService.IsActive) g.DoodleActivityService.StopSession(); if (g.SocraticDebateService.IsActive) g.SocraticDebateService.CloseDebate(); if (g.BilingualTheaterService.IsActive) g.BilingualTheaterService.CloseTheater("Yielded to Trivia"); });
            g.SocraticDebateService.BindPriorityArbitration(isStoryBlocked, () => { if (g.RpsActivityService.IsActive) g.RpsActivityService.CancelMatch(); if (g.DoodleActivityService.IsActive) g.DoodleActivityService.StopSession(); if (g.StudyTriviaService.IsActive) g.StudyTriviaService.StopBlitz(); if (g.BilingualTheaterService.IsActive) g.BilingualTheaterService.CloseTheater("Yielded to Socratic Debate"); });
        }

        private static void RegisterDomainServicesOnContext(DesktopComposedServices g)
        {
            CompanionContext ctx = g.Context;
            ctx.RegisterService(g.WindowController);
            ctx.RegisterService(g.VoiceManager);
            ctx.RegisterService(g.PushToTalkController);
            ctx.RegisterService(g.SoundscapeMixer);
            ctx.RegisterService(g.CursorController);
            ctx.RegisterService(g.TactileReactionService);
            ctx.RegisterService(g.InteractiveRoomService);
            ctx.RegisterService(g.BondAndRoutineService);
            ctx.RegisterService(g.AutonomyController);
            ctx.RegisterService(g.PomodoroController);
            ctx.RegisterService(g.ReminderController);
            ctx.RegisterService(g.StoryController);
            ctx.RegisterService(g.MemoryDistillationService);
            ctx.RegisterService(g.McpBridgeService);
            ctx.RegisterService(g.LanQrSyncService);
            ctx.RegisterService(g.LanMeshSyncService);
            ctx.RegisterService(g.WindowsWidgetSummaryService);
            ctx.RegisterService(g.TextToDanceService);
            ctx.RegisterService(g.MixamoFbxImportService);
            ctx.RegisterService(g.CharacterRosterService);
            ctx.RegisterService(g.GroupChatDirectorService);
            ctx.RegisterService<IScreenCaptureProvider>(g.ScreenCaptureProvider);
            ctx.RegisterService(g.RagStudyService);
            ctx.RegisterService(g.WatchAlongService);
            ctx.RegisterService(g.MusicVideoDirectorService);
            ctx.RegisterService(g.WebcamPoseMirrorService);
            ctx.RegisterService(g.ChoreographyCoachService);
            ctx.RegisterService(g.PhotoModeDiaryService);
            ctx.RegisterService(g.LivingPhotoWallService);
            ctx.RegisterService(g.LookDevShaderLabService);
            ctx.RegisterService(g.MoodWeatherService);
            ctx.RegisterService(g.LanternGuardrailsService);
            ctx.RegisterService(g.GentleSenseService);
            ctx.RegisterService(g.FlowGuardianService);
            ctx.RegisterService(g.SleepSanctuaryService);
            ctx.RegisterService(g.LiveConcertService);
            ctx.RegisterService(g.BilingualTheaterService);
            ctx.RegisterService(g.RealityLockService);
            ctx.RegisterService(g.DeskWindow3DService);
            ctx.RegisterService(g.QuietPulseService);
            ctx.RegisterService(g.LivingScrapbookService);
            ctx.RegisterService(g.WardrobeStudioService);
            ctx.RegisterService(g.FullDuplexVoiceService);
            ctx.RegisterService(g.SingingService);
            ctx.RegisterService(g.VirtualCameraService);
            ctx.RegisterService(g.AudioStemRoutingService);
            ctx.RegisterService<IAudioStemRouter>(g.AudioStemRoutingService);
            ctx.RegisterService(g.CreatorModPackService);
            ctx.RegisterService(g.McpUndoJournal);
            ctx.RegisterService(g.PersonalAssistantService);
            ctx.RegisterService(g.RpsActivityService);
            ctx.RegisterService(g.DoodleActivityService);
            ctx.RegisterService(g.StudyTriviaService);
            ctx.RegisterService(g.SocraticDebateService);
            ctx.RegisterService<ICompanionChatDispatcher>(g.CompanionUi);
            ctx.RegisterService(g.CompanionUi);
        }

        private static void BindLongevityRuntimeHooks(DesktopComposedServices g)
        {
            MiyukiUnityBridge bridge = g.Bridge;
            var originalUrpScales = new Dictionary<UniversalRenderPipelineAsset, float>();
            if (Application.isPlaying && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset startupUrp)
            {
                originalUrpScales[startupUrp] = startupUrp.renderScale;
            }
            g.LongevityService?.BindRuntimeHooks(
                isInteractiveBusy: () =>
                {
                    VramBudgetSnapshot vramSnap = g.VramBudgetScheduler?.GetSnapshot();
                    bool hasActiveVramLease = vramSnap != null &&
                        ((vramSnap.Slot2 != null && vramSnap.Slot2.IsOccupied) ||
                         (vramSnap.Slot3 != null && vramSnap.Slot3.IsOccupied));
                    return hasActiveVramLease ||
                        (g.CompanionUi != null && g.CompanionUi.IsStreamingChat) ||
                        (g.VoiceManager != null && g.VoiceManager.IsSpeaking) ||
                        (g.PushToTalkController != null && g.PushToTalkController.IsRecording) ||
                        (g.FullDuplexVoiceService != null && (g.FullDuplexVoiceService.IsEnabled || g.FullDuplexVoiceService.IsUserSpeaking)) ||
                        (g.SingingService != null && g.SingingService.IsSinging) ||
                        (g.LiveConcertService != null && g.LiveConcertService.IsConcertActive) ||
                        (g.BilingualTheaterService != null && g.BilingualTheaterService.IsActive) ||
                        (g.MusicVideoDirectorService != null && (g.MusicVideoDirectorService.IsDirectorActive || g.MusicVideoDirectorService.IsExporting)) ||
                        (g.WebcamPoseMirrorService != null && (g.WebcamPoseMirrorService.IsMirrorEnabled || g.WebcamPoseMirrorService.IsLivePoseOverrideActive)) ||
                        (g.ChoreographyCoachService != null && g.ChoreographyCoachService.IsActive) ||
                        (g.StoryController != null && g.StoryController.IsStoryActive) ||
                        (g.SocraticDebateService != null && g.SocraticDebateService.IsActive) ||
                        (g.RpsActivityService != null && g.RpsActivityService.IsActive) ||
                        (g.DoodleActivityService != null && g.DoodleActivityService.IsActive) ||
                        (g.StudyTriviaService != null && g.StudyTriviaService.IsActive) ||
                        (g.WatchAlongService != null && g.WatchAlongService.IsWatching) ||
                        (g.VirtualCameraService != null && g.VirtualCameraService.IsRunning) ||
                        (g.LanQrSyncService != null && g.LanQrSyncService.IsListening) ||
                        (g.LanMeshSyncService != null && g.LanMeshSyncService.IsBinaryTransferInProgress) ||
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
        }
    }
}
