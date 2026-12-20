using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion
{
    /// <summary>
    /// Lightweight Play Mode HUD pill allowing one-click switching between
    /// Option A (2.5D Anime Room) and Option B (Minimalist Studio Stage),
    /// mood lighting presets, and camera framing presets.
    /// Zero impact in Edit Mode.
    /// </summary>
    [DisallowMultipleComponent]
    public class MiyukiStudioPresetSwitcher : MonoBehaviour
    {
        [SerializeField] private MiyukiUnityBridge bridge;
        [SerializeField] private MiyukiBackdropController backdropController;

        private GameObject _canvasRoot;
        private Button _cozyBtn;
        private Button _roomBtn;
        private Button _stageBtn;
        private Image _cozyBtnBg;
        private Image _roomBtnBg;
        private Image _stageBtnBg;
        private Text _moodBtnLabel;
        private Text _camBtnLabel;
        private Text _periodBtnLabel;
        private Text _weatherBtnLabel;
        private Text _activityBtnLabel;
        private Text _angleBtnLabel;
        private int _moodIndex;
        private int _camIndex = 1; // "upper"
        private int _periodIndex = 4; // "Auto"
        private int _weatherIndex; // "Clear"
        private int _activityIndex; // "Idle"
        private int _angleIndex; // "Front Seated"

        private static readonly string[] Moods = { "Studio Dark", "Daylight Sun", "Sunset Warmth", "Midnight Neon" };
        private static readonly string[] Cameras = { "face", "upper", "full" };
        private static readonly string[] CameraAngles = { "Front Seated", "3/4 Side Work", "Desk Head-Rest ASMR Close-Up", "Standing" };
        private static readonly string[] Periods = { "Morning", "Noon", "Sunset", "Night", "Auto" };
        private static readonly string[] Weathers = { "Clear", "Light Rain", "Snowflakes", "Cherry Blossoms", "Shooting Stars", "Fireworks" };
        private static readonly string[] Activities = { "Idle", "TypingCad", "SipTea", "StretchYawn", "WaveAndSit", "ChatListen", "DeskHeadRestAsmr" };

        private static readonly Color ActiveBg = new Color(0.18f, 0.42f, 0.52f, 0.94f);
        private static readonly Color InactiveBg = new Color(0.10f, 0.14f, 0.22f, 0.86f);

        private void Start()
        {
            if (!Application.isPlaying) return;

            if (bridge == null) bridge = FindAnyObjectByType<MiyukiUnityBridge>();
            if (backdropController == null) backdropController = FindAnyObjectByType<MiyukiBackdropController>();

            SyncIndicesFromBridge();
            EnsureEventSystem();
            BuildRuntimeHud();
            RefreshButtonVisuals();

            if (backdropController != null)
            {
                backdropController.OnPresetChanged += HandleExternalPresetChanged;
                backdropController.OnMoodChanged += HandleExternalMoodChanged;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            var kb = Keyboard.current;
            if (kb != null && kb.bKey.wasPressedThisFrame)
            {
                ToggleBackdrop();
            }
        }

        private void OnDestroy()
        {
            if (backdropController != null)
            {
                backdropController.OnPresetChanged -= HandleExternalPresetChanged;
                backdropController.OnMoodChanged -= HandleExternalMoodChanged;
            }
            if (_canvasRoot != null)
            {
                Destroy(_canvasRoot);
                _canvasRoot = null;
            }
        }

        private void HandleExternalPresetChanged(StudioBackdropPreset _)
        {
            RefreshButtonVisuals();
        }

        private void HandleExternalMoodChanged(string mood)
        {
            int idx = Array.FindIndex(Moods, m => string.Equals(m, mood, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _moodIndex = idx;
            RefreshButtonVisuals();
        }

        private void SyncIndicesFromBridge()
        {
            if (bridge == null) return;
            int mIdx = Array.FindIndex(Moods, m => string.Equals(m, bridge.CurrentEnvironmentPreset, StringComparison.OrdinalIgnoreCase));
            if (mIdx >= 0) _moodIndex = mIdx;
            int cIdx = Array.FindIndex(Cameras, c => string.Equals(c, bridge.CurrentCameraPreset, StringComparison.OrdinalIgnoreCase));
            if (cIdx >= 0) _camIndex = cIdx;
            int pIdx = Array.FindIndex(Periods, p => string.Equals(p, bridge.CurrentWorkPeriod, StringComparison.OrdinalIgnoreCase));
            if (pIdx >= 0) _periodIndex = pIdx;
            int wIdx = Array.FindIndex(Weathers, w => string.Equals(w, bridge.CurrentWeatherPreset, StringComparison.OrdinalIgnoreCase));
            if (wIdx >= 0) _weatherIndex = wIdx;
        }

        public void SelectCozyStudyDesk()
        {
            if (bridge != null) bridge.SetBackdropPreset("Cozy Study Desk");
            else if (backdropController != null) backdropController.SetPreset(StudioBackdropPreset.CozyStudyDesk);
            RefreshButtonVisuals();
        }

        public void SelectAnimeRoom()
        {
            if (bridge != null) bridge.SetBackdropPreset("Anime Room");
            else if (backdropController != null) backdropController.SetPreset(StudioBackdropPreset.AnimeRoom);
            RefreshButtonVisuals();
        }

        public void SelectStudioStage()
        {
            if (bridge != null) bridge.SetBackdropPreset("Studio Stage");
            else if (backdropController != null) backdropController.SetPreset(StudioBackdropPreset.StudioStage);
            RefreshButtonVisuals();
        }

        public void ToggleBackdrop()
        {
            if (bridge != null) bridge.CycleBackdropPreset();
            else if (backdropController != null) backdropController.TogglePreset();
            RefreshButtonVisuals();
        }

        public void CycleMood()
        {
            _moodIndex = (_moodIndex + 1) % Moods.Length;
            string mood = Moods[_moodIndex];
            if (bridge != null) bridge.SetEnvironmentPreset(mood);
            else if (backdropController != null) backdropController.SetMoodPreset(mood);
            if (_moodBtnLabel != null) _moodBtnLabel.text = $"Mood: {mood}";
        }

        public void CycleCamera()
        {
            _camIndex = (_camIndex + 1) % Cameras.Length;
            string cam = Cameras[_camIndex];
            if (bridge != null) bridge.SetCameraPreset(cam);
            if (_camBtnLabel != null) _camBtnLabel.text = $"Cam: {cam}";
        }

        public void CycleWorkPeriod()
        {
            _periodIndex = (_periodIndex + 1) % Periods.Length;
            string period = Periods[_periodIndex];
            if (bridge != null) bridge.SetWorkPeriod(period);
            if (_periodBtnLabel != null) _periodBtnLabel.text = $"Time: {period}";
        }

        public void CycleWeather()
        {
            _weatherIndex = (_weatherIndex + 1) % Weathers.Length;
            string weather = Weathers[_weatherIndex];
            if (bridge != null) bridge.SetWeatherPreset(weather);
            if (_weatherBtnLabel != null) _weatherBtnLabel.text = $"Wx: {weather}";
        }

        public void CycleActivity()
        {
            _activityIndex = (_activityIndex + 1) % Activities.Length;
            string act = Activities[_activityIndex];
            if (bridge != null) bridge.SetActivity(act, syncCamera: true);
            if (_activityBtnLabel != null) _activityBtnLabel.text = $"Act: {act}";
        }

        public void CycleCameraAngle()
        {
            _angleIndex = (_angleIndex + 1) % CameraAngles.Length;
            string angle = CameraAngles[_angleIndex];
            if (bridge != null) bridge.SetCameraPreset(angle);
            if (_angleBtnLabel != null) _angleBtnLabel.text = $"Angle: {angle}";
        }

        private void RefreshButtonVisuals()
        {
            StudioBackdropPreset active = backdropController != null ? backdropController.ActivePreset : StudioBackdropPreset.CozyStudyDesk;
            if (_cozyBtnBg != null) _cozyBtnBg.color = active == StudioBackdropPreset.CozyStudyDesk ? ActiveBg : InactiveBg;
            if (_roomBtnBg != null) _roomBtnBg.color = active == StudioBackdropPreset.AnimeRoom ? ActiveBg : InactiveBg;
            if (_stageBtnBg != null) _stageBtnBg.color = active == StudioBackdropPreset.StudioStage ? ActiveBg : InactiveBg;
            if (_moodBtnLabel != null)
            {
                string mood = backdropController != null ? backdropController.CurrentMoodPreset : Moods[_moodIndex];
                _moodBtnLabel.text = $"Mood: {mood}";
            }
            if (_camBtnLabel != null)
            {
                string cam = bridge != null ? bridge.CurrentCameraPreset : Cameras[_camIndex];
                _camBtnLabel.text = $"Cam: {cam}";
            }
            if (_periodBtnLabel != null)
            {
                string period = bridge != null ? bridge.CurrentWorkPeriod : Periods[_periodIndex];
                _periodBtnLabel.text = $"Time: {period}";
            }
            if (_weatherBtnLabel != null)
            {
                string weather = bridge != null ? bridge.CurrentWeatherPreset : Weathers[_weatherIndex];
                _weatherBtnLabel.text = $"Wx: {weather}";
            }
            if (_activityBtnLabel != null)
            {
                string act = Activities[_activityIndex];
                _activityBtnLabel.text = $"Act: {act}";
            }
            if (_angleBtnLabel != null)
            {
                string angle = bridge != null && bridge.CameraDirector != null
                    ? bridge.CameraDirector.CurrentViewName
                    : CameraAngles[_angleIndex];
                _angleBtnLabel.text = $"Angle: {angle}";
            }
        }

        private static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            var inputMod = esGo.AddComponent<InputSystemUIInputModule>();
            inputMod.AssignDefaultActions();
        }

        private void BuildRuntimeHud()
        {
            _canvasRoot = new GameObject("MiyukiPresetSwitcherCanvas");
            var canvas = _canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 25;

            var scaler = _canvasRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            _canvasRoot.AddComponent<GraphicRaycaster>();

            var barGo = new GameObject("PresetPillBar", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
            barGo.transform.SetParent(_canvasRoot.transform, false);
            var barRt = barGo.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0f, 0f);
            barRt.anchorMax = new Vector2(0f, 0f);
            barRt.pivot = new Vector2(0f, 0f);
            barRt.anchoredPosition = new Vector2(18f, 18f);
            barRt.sizeDelta = new Vector2(1080f, 38f);

            var barImg = barGo.GetComponent<Image>();
            barImg.color = new Color(0.05f, 0.08f, 0.14f, 0.78f);

            var layout = barGo.GetComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(8, 8, 6, 6);
            layout.spacing = 6f;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = true;

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _cozyBtn = CreateButton(barGo.transform, font, "Cozy Study Desk", out _cozyBtnBg, out _);
            _cozyBtn.onClick.AddListener(SelectCozyStudyDesk);

            _roomBtn = CreateButton(barGo.transform, font, "2.5D Anime Room", out _roomBtnBg, out _);
            _roomBtn.onClick.AddListener(SelectAnimeRoom);

            _stageBtn = CreateButton(barGo.transform, font, "Studio Stage", out _stageBtnBg, out _);
            _stageBtn.onClick.AddListener(SelectStudioStage);

            var periodBtn = CreateButton(barGo.transform, font, "Time: Auto", out _, out _periodBtnLabel);
            periodBtn.onClick.AddListener(CycleWorkPeriod);

            var wxBtn = CreateButton(barGo.transform, font, "Wx: Clear", out _, out _weatherBtnLabel);
            wxBtn.onClick.AddListener(CycleWeather);

            var actBtn = CreateButton(barGo.transform, font, "Act: Idle", out _, out _activityBtnLabel);
            actBtn.onClick.AddListener(CycleActivity);

            var angleBtn = CreateButton(barGo.transform, font, "Angle: Front Seated", out _, out _angleBtnLabel);
            angleBtn.onClick.AddListener(CycleCameraAngle);

            var moodBtn = CreateButton(barGo.transform, font, "Mood: Studio Dark", out _, out _moodBtnLabel);
            moodBtn.onClick.AddListener(CycleMood);

            var camBtn = CreateButton(barGo.transform, font, "Cam: upper", out _, out _camBtnLabel);
            camBtn.onClick.AddListener(CycleCamera);
        }

        private static Button CreateButton(Transform parent, Font font, string text, out Image bg, out Text label)
        {
            var go = new GameObject(text, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            bg = go.GetComponent<Image>();
            bg.color = InactiveBg;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = bg;

            var lblGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            lblGo.transform.SetParent(go.transform, false);
            var lblRt = lblGo.GetComponent<RectTransform>();
            lblRt.anchorMin = Vector2.zero;
            lblRt.anchorMax = Vector2.one;
            lblRt.offsetMin = new Vector2(4f, 2f);
            lblRt.offsetMax = new Vector2(-4f, -2f);

            label = lblGo.GetComponent<Text>();
            label.font = font;
            label.text = text;
            label.fontSize = 12;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = new Color(0.92f, 0.96f, 1.0f, 1f);

            return btn;
        }
    }
}
