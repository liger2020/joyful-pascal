using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Desktop;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    public sealed partial class DesktopUiView
    {
        // 3-Tab Settings Drawer
        public GameObject SettingsDrawerRoot;
        public RectTransform SettingsDrawerRect;
        public Button SettingsCloseButton;
        public Button TabAvatarButton;
        public Image TabAvatarBg;
        public Button TabAiButton;
        public Image TabAiBg;
        public Button TabDesktopButton;
        public Image TabDesktopBg;
        public GameObject TabAvatarBody;
        public GameObject TabAiBody;
        public GameObject TabDesktopBody;

        // Settings - Avatar Tab
        public TextMeshProUGUI ActiveAvatarLabel;
        public Button LoadCustomVrmButton;
        public Button ResetDefaultVrmButton;
        public Button RenderStyleCycleButton;
        public TextMeshProUGUI RenderStyleCycleLabel;
        public Button OpenImportCalibrationButton;
        public Slider BustSlider;
        public TextMeshProUGUI BustValueText;
        public Slider WaistSlider;
        public TextMeshProUGUI WaistValueText;
        public Slider HipSlider;
        public TextMeshProUGUI HipValueText;
        public Slider ThighSlider;
        public TextMeshProUGUI ThighValueText;
        public readonly Dictionary<string, Button> CameraPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> BackdropPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> WorkPeriodButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> WeatherPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> ActivityButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> LightingPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> LivelinessPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> ExpressionButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> SettingsGestureButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        // Settings - AI & Memory Tab
        public TextMeshProUGUI AiTabLlmStatusText;
        public Button ConnectLmStudioButton;
        public TextMeshProUGUI ConnectLmStudioLabel;
        public Toggle AutoStartLmStudioToggle;
        public TMP_InputField PreferredModelInput;
        public Button CyclePreferredModelButton;
        public TMP_InputField LmStudioUrlInput;
        public TextMeshProUGUI LmStudioUrlStatusText;
        public Button RefreshModelsButton;
        public TextMeshProUGUI SelectedModelLabel;
        public RectTransform ModelsListContent;
        public TMP_InputField SystemPromptInput;
        public Button ApplySystemPromptButton;
        public Slider TemperatureSlider;
        public TextMeshProUGUI TemperatureValueText;
        public TMP_InputField MemoryInputField;
        public Button AddMemoryButton;
        public RectTransform MemoriesListContent;
        public Button ExportBackupButton;
        public Button ImportBackupButton;
        public Button ClearChatButton;
        public Button OpenSetupWizardAiButton;
        public Button OpenMemoryMapAiButton;
        public Button OpenMcpBridgeAiButton;
        public Button OpenLanSyncAiButton;

        // Settings - Voice & Desktop Tab
        public Button VoiceLanguageButton;
        public TextMeshProUGUI VoiceLanguageLabel;
        public Button VoicePresetButton;
        public TextMeshProUGUI VoicePresetLabel;
        public TextMeshProUGUI VoiceEngineStatusText;
        public Toggle TtsEnabledToggle;
        public Toggle EmotionProsodyToggle;
        public Toggle AutoManageVoiceEnginesToggle;
        public Slider SpeechRateSlider;
        public TextMeshProUGUI SpeechRateValueText;
        public Slider SpeechVolumeSlider;
        public TextMeshProUGUI SpeechVolumeValueText;
        public Button TestVoiceButton;
        public Toggle NeuralTtsEnabledToggle;
        public TMP_InputField NeuralTtsUrlInput;
        public TextMeshProUGUI NeuralTtsUrlStatusText;
        public TMP_InputField VoiceVoxUrlInput;
        public TextMeshProUGUI VoiceVoxUrlStatusText;
        public Toggle IdleAutonomyToggle;
        public Button PomoWorkMinusButton;
        public TextMeshProUGUI PomoWorkValueText;
        public Button PomoWorkPlusButton;
        public Button PomoShortMinusButton;
        public TextMeshProUGUI PomoShortValueText;
        public Button PomoShortPlusButton;
        public Button PomoLongMinusButton;
        public TextMeshProUGUI PomoLongValueText;
        public Button PomoLongPlusButton;
        public Toggle FullscreenDndToggle;
        public readonly Dictionary<DesktopCornerAnchor, Button> SnapAnchorButtons = new Dictionary<DesktopCornerAnchor, Button>();
        public Button CycleMonitorButton;
        public Toggle ClickThroughLockToggle;
        public Toggle StartupToggle;
        public Button OpenSetupWizardDesktopButton;
        public TextMeshProUGUI SettingsFeedbackText;

        // Round 2.3-B Frosted-Glass Setup & Health Wizard Modal
        public GameObject SetupWizardRoot;
        public RectTransform SetupWizardRect;
        public Button SetupWizardCloseButton;
        public readonly Dictionary<LlmBackendKind, Button> WizardBackendButtons = new Dictionary<LlmBackendKind, Button>();
        public Button WizardModelModeButton;
        public TextMeshProUGUI WizardModelModeLabel;
        public TextMeshProUGUI WizardLlmStatusText;
        public TMP_InputField WizardLlmUrlInput;
        public TextMeshProUGUI WizardLlmUrlStatusText;
        public Button WizardDiscoverWarmupButton;
        public TextMeshProUGUI WizardVoiceStatusText;
        public Button WizardTestVoiceButton;
        public TextMeshProUGUI WizardWhisperStatusText;
        public TMP_InputField WizardWhisperUrlInput;
        public TextMeshProUGUI WizardWhisperUrlStatusText;
        public Button WizardCheckWhisperButton;
        public Toggle WizardPushToTalkToggle;
        public Toggle WizardQuietReactionsToggle;

        // Release 2.4-E Import Calibration Wizard Drawer (ActiveDrawer.ImportCalibration = 14)
        public GameObject ImportCalibrationModalRoot;
        public RectTransform ImportCalibrationModalRect;
        public Button ImportCalibCloseButton;
        public TextMeshProUGUI ImportCalibSummaryText;
        public Slider ImportCalibSeatSlider;
        public TextMeshProUGUI ImportCalibSeatValueText;
        public Slider ImportCalibEyeSlider;
        public TextMeshProUGUI ImportCalibEyeValueText;
        public Slider ImportCalibGripSlider;
        public TextMeshProUGUI ImportCalibGripValueText;
        public Button ImportCalibRenderStyleButton;
        public TextMeshProUGUI ImportCalibRenderStyleLabel;
        public Button ImportCalibVoicePresetButton;
        public TextMeshProUGUI ImportCalibVoicePresetLabel;
        public Button ImportCalibVoiceTestButton;
        public Button ImportCalibAutoDetectButton;
        public Button ImportCalibResetButton;
        public Button ImportCalibSaveCloseButton;

        public VisualLabUiView VisualLabView;
        public U14InfraUiView U14InfraView;
    }
}
