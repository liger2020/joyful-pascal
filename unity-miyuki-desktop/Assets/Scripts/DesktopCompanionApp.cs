using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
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
        public static IStartupRegistryAdapter StartupAdapterOverrideForTests { get; set; }
        public static ILlmProvider LlmProviderOverrideForTests { get; set; }
        public static IVoiceSidecarManager SidecarManagerOverrideForTests { get; set; }
        public static ILmStudioProcessManager LmStudioManagerOverrideForTests { get; set; }
        public static ISttProvider SttProviderOverrideForTests { get; set; }

        private readonly List<ICompanionModule> _modules = new List<ICompanionModule>(8);
        private readonly List<ICompanionModule> _extensionModules = new List<ICompanionModule>(4);

        private IWindowNativeAdapter _windowAdapter;
        private IVoiceProvider _voiceProvider;
        private CancellationTokenSource _appCts;
        private bool _isShutDown;

        public bool IsInitialized { get; private set; }
        public CompanionContext Context { get; private set; }
        public ICompanionStorage Storage { get; private set; }
        public ILlmProvider LlmProvider { get; private set; }
        public IVoiceSidecarManager VoiceSidecarManager { get; private set; }
        public ILmStudioProcessManager LmStudioManager { get; private set; }
        public ISttProvider SttProvider { get; private set; }
        public IAvatarRuntimeLoader AvatarLoader { get; private set; }
        public DesktopWindowController WindowController { get; private set; }
        public DesktopVoiceManager VoiceManager { get; private set; }
        public DesktopPushToTalkController PushToTalkController { get; private set; }
        public MiyukiSoundscapeMixer SoundscapeMixer { get; private set; }
        public DesktopCursorAndTouchController CursorController { get; private set; }
        public IdleAutonomyController AutonomyController { get; private set; }
        public PomodoroFocusController PomodoroController { get; private set; }
        public ReminderAndTodoController ReminderController { get; private set; }
        public MiyukiStoryController StoryController { get; private set; }
        public MemoryDistillationService MemoryDistillationService { get; private set; }
        public LocalMcpBridgeService McpBridgeService { get; private set; }
        public LanQrSyncService LanQrSyncService { get; private set; }
        public TextToDanceService TextToDanceService { get; private set; }
        public MixamoFbxImportService MixamoFbxImportService { get; private set; }
        public DesktopCompanionUi CompanionUi { get; private set; }
        public WindowsStartupManager StartupManager { get; private set; }
        public IReadOnlyList<ICompanionModule> Modules => _modules;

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
            for (int i = 0; i < _extensionModules.Count; i++)
            {
                _extensionModules[i].Tick(dt);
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
        /// Initializes core services, registers all 7 modules in deterministic order,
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
            var repository = new DesktopStateRepository(storageRoot, clock: clock, eventBus: eventBus);
            Storage = repository;

            _windowAdapter = WindowAdapterOverrideForTests ?? new Win32WindowNativeAdapter();
            _voiceProvider = VoiceProviderOverrideForTests ?? new WindowsSapiVoice();
            StartupManager = new WindowsStartupManager(StartupAdapterOverrideForTests);

            string customModelsDir = !string.IsNullOrWhiteSpace(storageRoot)
                ? Path.Combine(storageRoot, "custom_models")
                : null;
            AvatarLoader = bridge != null
                ? new VrmRuntimeAvatarLoader(bridge, eventBus, customModelsDir)
                : null;

            CompanionSettingsDto startupCompanion = Storage.LoadCompanionSettings();
            DesktopSettingsDto startupDesktop = Storage.LoadDesktopSettings();

            LlmProvider = LlmProviderOverrideForTests ?? new LocalLlmClient(clock, new LocalPersonaFallback(clock), eventBus);
            VoiceSidecarManager = SidecarManagerOverrideForTests ?? new LocalVoiceSidecarManager();
            LmStudioManager = LmStudioManagerOverrideForTests ?? new LmStudioProcessManager(LlmProvider, startupDesktop.lmStudioUrl);
            SttProvider = SttProviderOverrideForTests ?? new LocalWhisperSttClient(eventBus);

            VoiceSidecarManager.Configure(
                VoiceProsodyMapper.ParseLanguage(startupDesktop.voiceLanguage),
                startupDesktop.autoManageVoiceEngines,
                startupDesktop.neuralTtsUrl,
                startupDesktop.voiceVoxUrl);

            Context = new CompanionContext(clock, eventBus, bridge, _windowAdapter, AvatarLoader);
            Context.RegisterService<ICompanionStorage>(Storage);
            Context.RegisterService<ILlmProvider>(LlmProvider);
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
            AutonomyController = new IdleAutonomyController();
            PomodoroController = new PomodoroFocusController(WindowController);
            ReminderController = new ReminderAndTodoController(Storage);
            StoryController = new MiyukiStoryController();
            MemoryDistillationService = new MemoryDistillationService();
            McpBridgeService = new LocalMcpBridgeService();
            LanQrSyncService = new LanQrSyncService();
            TextToDanceService = new TextToDanceService();
            MixamoFbxImportService = new MixamoFbxImportService(bridge?.DanceController);
            CompanionUi = new DesktopCompanionUi();

            Context.RegisterService(WindowController);
            Context.RegisterService(VoiceManager);
            Context.RegisterService(PushToTalkController);
            Context.RegisterService(SoundscapeMixer);
            Context.RegisterService(CursorController);
            Context.RegisterService(AutonomyController);
            Context.RegisterService(PomodoroController);
            Context.RegisterService(ReminderController);
            Context.RegisterService(StoryController);
            Context.RegisterService(MemoryDistillationService);
            Context.RegisterService(McpBridgeService);
            Context.RegisterService(LanQrSyncService);
            Context.RegisterService(TextToDanceService);
            Context.RegisterService(MixamoFbxImportService);
            Context.RegisterService(CompanionUi);

            _modules.Clear();
            _modules.Add(WindowController);
            _modules.Add(VoiceManager);
            _modules.Add(CursorController);
            _modules.Add(AutonomyController);
            _modules.Add(PomodoroController);
            _modules.Add(ReminderController);
            _modules.Add(CompanionUi);
            if (VoiceSidecarManager is ICompanionModule sidecarModule)
            {
                _modules.Add(sidecarModule);
            }

            _extensionModules.Clear();
            _extensionModules.Add(SoundscapeMixer);
            _extensionModules.Add(StoryController);
            _extensionModules.Add(PushToTalkController);
            _extensionModules.Add(MemoryDistillationService);
            _extensionModules.Add(McpBridgeService);
            _extensionModules.Add(LanQrSyncService);
            _extensionModules.Add(TextToDanceService);

            for (int i = 0; i < _extensionModules.Count; i++)
            {
                _extensionModules[i].Initialize(Context);
            }

            for (int i = 0; i < _modules.Count; i++)
            {
                _modules[i].Initialize(Context);
            }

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
            }

            eventBus.Subscribe<CompanionQuitRequestedEvent>(HandleQuitRequested);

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
            }

            if (IsInitialized)
            {
                for (int i = _modules.Count - 1; i >= 0; i--)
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

                for (int i = _extensionModules.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        _extensionModules[i].Shutdown();
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[DesktopCompanionApp] Extension '{_extensionModules[i].ModuleId}' shutdown warning: {ex.Message}");
                    }
                }
            }

            DisposeSafe(LanQrSyncService);
            DisposeSafe(SoundscapeMixer);
            DisposeSafe(PushToTalkController);
            DisposeSafe(_windowAdapter);
            DisposeSafe(_voiceProvider);
            ShutdownAndDisposeVoiceSidecar();
            DisposeSafe(SttProvider as IDisposable);
            DisposeSafe(LlmProvider as IDisposable);
            DisposeSafe(LmStudioManager as IDisposable);

            _modules.Clear();
            _extensionModules.Clear();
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

            DesktopSettingsDto desktop = Storage?.LoadDesktopSettings() ?? new DesktopSettingsDto();
            string targetModel = string.IsNullOrWhiteSpace(preferredModelId)
                ? desktop.preferredLmStudioModel
                : preferredModelId.Trim();

            (LmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(desktop.lmStudioUrl);

            using var linkedCts = _appCts != null
                ? CancellationTokenSource.CreateLinkedTokenSource(_appCts.Token, ct)
                : CancellationTokenSource.CreateLinkedTokenSource(ct);

            try
            {
                LmStudioConnectResult result = await LmStudioManager.StartServerAndLoadModelAsync(targetModel, linkedCts.Token);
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
        }

        private void ApplyPersistedStartupState()
        {
            CompanionSettingsDto companion = Storage.LoadCompanionSettings();
            DesktopSettingsDto desktop = Storage.LoadDesktopSettings();

            CompanionUi.RefreshAllFromStorage();
            CompanionUi.ApplyAllSettingsToServices();
            VoiceManager?.UpdateSettings(companion, desktop);
            PushToTalkController?.ApplySettings(desktop);
            SoundscapeMixer?.ApplySettings(desktop);
            Context?.Bridge?.WardrobeController?.ApplyFromSettings(desktop);
            if (Context?.Bridge?.BackdropController != null)
            {
                Context.Bridge.BackdropController.SetDeskKeepsake(desktop.deskKeepsakeSlot, desktop.totalFocusSessions);
                Context.Bridge.BackdropController.SetDeskTeacupStyle(desktop.deskTeacupStyle);
                Context.Bridge.BackdropController.SetDeskWallArt(desktop.deskWallArtPreset, desktop.deskWallArtCustomPath);
            }
            if (Context?.Bridge?.EnvironmentDirector != null)
            {
                Context.Bridge.EnvironmentDirector.QuietLateNightWarmthEnabled = desktop.quietCompanionReactionsEnabled;
            }
            Context?.Bridge?.SetAvatarRenderStyle(companion.avatarRenderStyle);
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
                File.Exists(companion.activeModelSource) &&
                VrmModelValidator.ValidateFile(companion.activeModelSource).IsValid)
            {
                _ = RestoreCustomAvatarAsync(companion.activeModelSource, _appCts.Token);
            }

            LlmBackendKind activeBackend = desktop.ResolveLlmBackendKind();
            string activeLlmUrl = desktop.ResolveActiveLlmUrl();
            string activeModel = desktop.ResolveActiveChatModel();

            if (desktop.autoStartLmStudio && activeBackend == LlmBackendKind.LmStudio)
            {
                _ = ConnectAndLoadLmStudioAsync(desktop.preferredLmStudioModel, _appCts.Token);
            }
            else
            {
                _ = ProbeAndWarmupLlmOnBootAsync(activeLlmUrl, activeBackend, activeModel, _appCts.Token);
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
            catch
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
