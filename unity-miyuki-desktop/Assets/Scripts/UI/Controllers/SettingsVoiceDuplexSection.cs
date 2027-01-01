using System;
using System.Collections.Generic;
using System.Globalization;
using JoyfulPascal.Desktop.Voice;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator owned by <see cref="SettingsDrawerController"/> managing the Full-Duplex Voice
    /// VAD toggle, microphone selector, echo-gate barge-in sensitivity slider, and back-channel toggle.
    /// </summary>
    internal sealed class SettingsVoiceDuplexSection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private Action<FullDuplexStateChangedEvent> _stateHandler;

        public SettingsVoiceDuplexSection(DesktopUiControllerContext context)
        {
            _ctx = context;
        }

        public void Bind(DesktopUiView view)
        {
            Release30DUiView v = view?.Release30DView;
            if (v == null || _ctx == null) return;

            v.FullDuplexToggle?.onValueChanged.AddListener(OnFullDuplexToggled);
            v.FullDuplexMicCycleButton?.onClick.AddListener(OnCycleMicrophoneClicked);
            v.FullDuplexBargeInSlider?.onValueChanged.AddListener(OnBargeInSensitivityChanged);
            v.FullDuplexBackChannelToggle?.onValueChanged.AddListener(OnBackChannelToggled);

            if (_ctx.EventBus != null)
            {
                _stateHandler = _ =>
                {
                    if (_ctx != null && !_ctx.IsShutdown) SyncControls();
                };
                _ctx.EventBus.Subscribe(_stateHandler);
            }
        }

        public void SyncControls()
        {
            Release30DUiView v = _ctx?.View?.Release30DView;
            FullDuplexVoiceService svc = _ctx?.FullDuplexVoiceService;
            if (v == null) return;

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                FullDuplexState st = svc?.State;
                bool enabled = st != null && st.IsEnabled;
                if (v.FullDuplexToggle != null) v.FullDuplexToggle.SetIsOnWithoutNotify(enabled);

                float mult = st != null ? st.BargeInMultiplier : 3.0f;
                if (v.FullDuplexBargeInSlider != null) v.FullDuplexBargeInSlider.SetValueWithoutNotify(mult);
                if (v.FullDuplexBargeInValueText != null)
                {
                    v.FullDuplexBargeInValueText.text = $"{mult.ToString("0.0", CultureInfo.InvariantCulture)}x";
                }

                bool backChannel = st == null || st.BackChannelEnabled;
                if (v.FullDuplexBackChannelToggle != null)
                {
                    v.FullDuplexBackChannelToggle.SetIsOnWithoutNotify(backChannel);
                }

                if (v.FullDuplexMicLabel != null)
                {
                    string dev = st != null && !string.IsNullOrWhiteSpace(st.SelectedDeviceName)
                        ? st.SelectedDeviceName
                        : ResolveFirstAvailableDeviceName(svc);
                    v.FullDuplexMicLabel.text = $"Mic: {(string.IsNullOrEmpty(dev) ? "System Default" : ShortenMicName(dev))}";
                }

                if (v.FullDuplexStatusText != null)
                {
                    if (st == null)
                    {
                        v.FullDuplexStatusText.text = "Full-Duplex service unavailable";
                        v.FullDuplexStatusText.color = DesktopUiTheme.TextMuted;
                    }
                    else
                    {
                        v.FullDuplexStatusText.text = $"{st.StatusMessage} • Echo-Gate {st.BargeInMultiplier.ToString("0.0", CultureInfo.InvariantCulture)}x";
                        v.FullDuplexStatusText.color = st.IsSuppressedByAsmr
                            ? DesktopUiTheme.AccentAmber
                            : (st.IsEnabled ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentAmber);
                    }
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        public void Dispose()
        {
            if (_stateHandler != null && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe(_stateHandler);
            }
            _stateHandler = null;
        }

        private void OnFullDuplexToggled(bool enabled)
        {
            if (_ctx == null || _ctx.SuppressUiEvents) return;
            FullDuplexVoiceService svc = _ctx.FullDuplexVoiceService;
            if (svc == null) return;

            bool started = svc.SetEnabled(enabled);
            if (enabled && !started)
            {
                _ctx.SetSettingsFeedback("Could not start Full-Duplex microphone capture.", isError: true);
            }
            else
            {
                _ctx.SetSettingsFeedback(started ? "Full-Duplex VAD listening active." : "Full-Duplex VAD stopped.", isError: false);
            }
            SyncControls();
        }

        private void OnCycleMicrophoneClicked()
        {
            FullDuplexVoiceService svc = _ctx?.FullDuplexVoiceService;
            if (svc == null) return;

            IReadOnlyList<string> devices = svc.GetAvailableMicrophoneDevices();
            if (devices == null || devices.Count == 0)
            {
                _ctx.SetSettingsFeedback("No microphone devices detected.", isError: true);
                SyncControls();
                return;
            }

            string current = svc.State.SelectedDeviceName;
            int nextIdx = 0;
            for (int i = 0; i < devices.Count; i++)
            {
                if (string.Equals(devices[i], current, StringComparison.OrdinalIgnoreCase))
                {
                    nextIdx = (i + 1) % devices.Count;
                    break;
                }
            }
            svc.SelectMicrophoneDevice(devices[nextIdx]);
            if (_ctx.DesktopSettings != null)
            {
                _ctx.DesktopSettings.fullDuplexMicDevice = devices[nextIdx];
                _ctx.SaveDesktopSettings();
            }
            _ctx.SetSettingsFeedback($"Selected microphone: {ShortenMicName(devices[nextIdx])}", isError: false);
            SyncControls();
        }

        private void OnBargeInSensitivityChanged(float value)
        {
            Release30DUiView v = _ctx?.View?.Release30DView;
            if (v?.FullDuplexBargeInValueText != null)
            {
                v.FullDuplexBargeInValueText.text = $"{value.ToString("0.0", CultureInfo.InvariantCulture)}x";
            }
            if (_ctx == null || _ctx.SuppressUiEvents || _ctx.FullDuplexVoiceService == null) return;

            FullDuplexState st = _ctx.FullDuplexVoiceService.State;
            _ctx.FullDuplexVoiceService.ConfigureVad(st.VadThreshold, value, st.HangoverMs);
            if (_ctx.DesktopSettings != null)
            {
                _ctx.DesktopSettings.fullDuplexBargeInMultiplier = _ctx.FullDuplexVoiceService.State.BargeInMultiplier;
                _ctx.SaveDesktopSettings();
            }
            SyncControls();
        }

        private void OnBackChannelToggled(bool enabled)
        {
            if (_ctx == null || _ctx.SuppressUiEvents || _ctx.FullDuplexVoiceService == null) return;
            _ctx.FullDuplexVoiceService.SetBackChannelEnabled(enabled);
            if (_ctx.DesktopSettings != null)
            {
                _ctx.DesktopSettings.fullDuplexBackChannelEnabled = enabled;
                _ctx.SaveDesktopSettings();
            }
            SyncControls();
        }

        private static string ResolveFirstAvailableDeviceName(FullDuplexVoiceService svc)
        {
            if (svc == null) return string.Empty;
            IReadOnlyList<string> devs = svc.GetAvailableMicrophoneDevices();
            return devs != null && devs.Count > 0 ? devs[0] : string.Empty;
        }

        private static string ShortenMicName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Default";
            string trimmed = raw.Trim();
            return trimmed.Length > 28 ? trimmed.Substring(0, 28) + "..." : trimmed;
        }
    }
}
