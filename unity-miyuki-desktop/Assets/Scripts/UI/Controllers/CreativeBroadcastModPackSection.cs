using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator owned by <see cref="CreativeStudioController"/> managing Tab 3
    /// ("OBS Virtual Camera Output" &amp; "Creator Mod Packs").
    /// </summary>
    internal sealed class CreativeBroadcastModPackSection : IUiSectionController
    {
        private static readonly AudioStemKind[] AllStems =
        {
            AudioStemKind.Voice,
            AudioStemKind.Singing,
            AudioStemKind.Music,
            AudioStemKind.Ambience
        };

        private readonly DesktopUiControllerContext _ctx;
        private readonly List<Action> _busUnsubs = new List<Action>(3);
        private bool _hasProbedDriver;
        private bool _disposed;
        private float _stemUiRefreshTimer;

        public CreativeBroadcastModPackSection(DesktopUiControllerContext context)
        {
            _ctx = context;
        }

        public void Bind(Release30DUiView v)
        {
            if (v == null || _ctx == null) return;

            v.VcamToggleButton?.onClick.AddListener(OnToggleVirtualCamClicked);
            v.VcamCopyUrlButton?.onClick.AddListener(OnCopyObsUrlClicked);
            v.VcamSpoutToggleButton?.onClick.AddListener(OnToggleSpoutZeroCopyClicked);
            v.VcamDualCamToggleButton?.onClick.AddListener(OnToggleDualCamClicked);
            v.ModPackImportButton?.onClick.AddListener(OnImportModPackClicked);

            foreach (var kvp in v.VcamBgButtons)
            {
                CleanCaptureBackgroundMode mode = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnSelectBackgroundMode(mode));
            }
            foreach (var kvp in v.VcamPresetButtons)
            {
                string presetId = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnSelectResolutionPreset(presetId));
            }
            foreach (var kvp in v.StemMuteButtons)
            {
                AudioStemKind kind = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnToggleStemMute(kind));
            }
            foreach (var kvp in v.StemSoloButtons)
            {
                AudioStemKind kind = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnToggleStemSolo(kind));
            }
            foreach (var kvp in v.StemDeviceButtons)
            {
                AudioStemKind kind = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnCycleStemDevice(kind));
            }

            UnsubscribeBusEvents();
            if (_ctx.EventBus != null)
            {
                Action<VirtualCameraStateChangedEvent> onVcam = _ =>
                {
                    if (!_disposed && _ctx != null && !_ctx.IsShutdown) SyncVirtualCameraControls();
                };
                Action<AudioStemStateChangedEvent> onStem = _ =>
                {
                    if (!_disposed && _ctx != null && !_ctx.IsShutdown) SyncAudioStemControls();
                };
                Action<CreatorModPacksChangedEvent> onPacks = _ =>
                {
                    if (!_disposed && _ctx != null && !_ctx.IsShutdown) SyncModPacks(rebuildList: true);
                };
                _ctx.EventBus.Subscribe(onVcam);
                _ctx.EventBus.Subscribe(onStem);
                _ctx.EventBus.Subscribe(onPacks);
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onVcam));
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onStem));
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onPacks));
            }
        }

        public void SyncAll(bool rebuildPacks)
        {
            SyncVirtualCameraControls();
            SyncAudioStemControls();
            SyncModPacks(rebuildPacks);
        }

        public void OnTabActivated()
        {
            if (!_hasProbedDriver && _ctx?.VirtualCameraService != null)
            {
                _hasProbedDriver = true;
                _ctx.VirtualCameraService.ProbeDeviceBridge();
            }
            SyncAll(rebuildPacks: true);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnsubscribeBusEvents();
        }

        private void UnsubscribeBusEvents()
        {
            for (int i = 0; i < _busUnsubs.Count; i++)
            {
                _busUnsubs[i]?.Invoke();
            }
            _busUnsubs.Clear();
        }

        public void SyncVirtualCameraControls()
        {
            Release30DUiView v = _ctx?.View?.Release30DView;
            VirtualCameraOutputService svc = _ctx?.VirtualCameraService;
            if (v == null) return;

            bool running = svc != null && svc.IsRunning;
            VirtualCameraStatus st = svc?.Status;
            CleanCaptureBackgroundMode activeMode = svc != null ? svc.Config.BackgroundMode : CleanCaptureBackgroundMode.Studio;

            if (v.VcamToggleLabel != null)
            {
                v.VcamToggleLabel.text = running ? "Stop Output" : "Start Output";
            }
            CreativeStudioController.SetButtonHighlight(
                v.VcamToggleButton,
                running,
                DesktopUiTheme.AccentDanger,
                DesktopUiTheme.AccentEmerald);

            foreach (var kvp in v.VcamBgButtons)
            {
                bool selected = kvp.Key == activeMode;
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                TextMeshProUGUI lbl = kvp.Value != null ? kvp.Value.GetComponentInChildren<TextMeshProUGUI>() : null;
                if (lbl != null) lbl.color = selected ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary;
            }

            string activePreset = svc != null ? svc.Config.ResolutionPresetId : "1080p60";
            foreach (var kvp in v.VcamPresetButtons)
            {
                bool selected = string.Equals(kvp.Key, activePreset, StringComparison.OrdinalIgnoreCase);
                CreativeStudioController.SetButtonHighlight(kvp.Value, selected, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            }

            bool preferSpout = svc != null && svc.Config.PreferZeroCopySpout;
            if (v.VcamSpoutToggleLabel != null)
            {
                v.VcamSpoutToggleLabel.text = preferSpout ? "Spout2 DX11: On" : "Spout2 DX11: Off";
            }
            CreativeStudioController.SetButtonHighlight(v.VcamSpoutToggleButton, preferSpout, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);

            bool dualCam = svc != null && svc.Config.EnableDualCameraCloseup;
            if (v.VcamDualCamToggleLabel != null)
            {
                v.VcamDualCamToggleLabel.text = dualCam ? "Dual-Cam Face: On" : "Dual-Cam Face: Off";
            }
            CreativeStudioController.SetButtonHighlight(v.VcamDualCamToggleButton, dualCam, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextPrimary);

            if (v.VcamSpoutBadgeText != null)
            {
                if (st != null && st.ZeroCopySpoutActive)
                {
                    string dualSuffix = st.DualCameraActive ? $" + {st.CloseupSenderName}" : string.Empty;
                    v.VcamSpoutBadgeText.text = $"Spout2 Live: {st.ZeroCopySenderName}{dualSuffix} ({st.Width}x{st.Height}@{st.TargetFps}, Zero-Copy: {st.ZeroCopyFramesPublished})";
                    v.VcamSpoutBadgeText.color = DesktopUiTheme.AccentEmerald;
                }
                else
                {
                    string detail = st != null && !string.IsNullOrEmpty(st.ZeroCopyBackendDetail)
                        ? st.ZeroCopyBackendDetail
                        : "Spout2 DX11 Standby (Loopback Fallback Ready)";
                    v.VcamSpoutBadgeText.text = $"Zero-Copy Spout2: {detail}";
                    v.VcamSpoutBadgeText.color = DesktopUiTheme.AccentCyan;
                }
            }

            if (v.VcamUrlInput != null)
            {
                string url = running && st != null ? st.ObsBrowserSourceUrl : string.Empty;
                if (!string.Equals(v.VcamUrlInput.text, url, StringComparison.Ordinal))
                {
                    v.VcamUrlInput.SetTextWithoutNotify(url);
                }
            }

            if (v.VcamCopyUrlButton != null)
            {
                v.VcamCopyUrlButton.interactable = running && st != null && !string.IsNullOrEmpty(st.ObsBrowserSourceUrl);
            }

            if (v.VcamDriverBadgeText != null)
            {
                if (st != null && st.DeviceBridgeAvailable)
                {
                    v.VcamDriverBadgeText.text = $"pyvirtualcam: {st.DeviceBridgeDetail}";
                    v.VcamDriverBadgeText.color = DesktopUiTheme.AccentEmerald;
                }
                else
                {
                    string detail = st != null && !string.IsNullOrEmpty(st.DeviceBridgeDetail)
                        ? st.DeviceBridgeDetail
                        : "OBS Browser Source Ready (Zero-Driver)";
                    v.VcamDriverBadgeText.text = $"Driver Bridge: {detail}";
                    v.VcamDriverBadgeText.color = DesktopUiTheme.AccentAmber;
                }
            }

            if (v.VcamStatusText != null)
            {
                v.VcamStatusText.text = st != null
                    ? $"{st.StatusMessage} • Mode: {activeMode} • Frames: {st.FramesPublished}"
                    : "Virtual Camera service unavailable.";
                v.VcamStatusText.color = running ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextMuted;
            }
        }

        public void SyncAudioStemControlsThrottled(float dt)
        {
            _stemUiRefreshTimer += dt;
            if (_stemUiRefreshTimer < 0.066f) return;
            _stemUiRefreshTimer = 0f;
            SyncAudioStemControls();
        }

        public void SyncAudioStemControls()
        {
            Release30DUiView v = _ctx?.View?.Release30DView;
            AudioStemRoutingService router = _ctx?.AudioStemRoutingService;
            if (v == null || router == null) return;

            for (int i = 0; i < AllStems.Length; i++)
            {
                AudioStemKind kind = AllStems[i];
                AudioStemChannelState st = router.GetChannelState(kind);
                if (v.StemMuteButtons.TryGetValue(kind, out Button mBtn))
                {
                    CreativeStudioController.SetButtonHighlight(mBtn, st.Muted, DesktopUiTheme.AccentDanger, DesktopUiTheme.TextPrimary);
                }
                if (v.StemSoloButtons.TryGetValue(kind, out Button sBtn))
                {
                    CreativeStudioController.SetButtonHighlight(sBtn, st.Solo, DesktopUiTheme.AccentAmber, DesktopUiTheme.TextPrimary);
                }
                if (v.StemDeviceLabels.TryGetValue(kind, out TextMeshProUGUI devLbl) && devLbl != null)
                {
                    devLbl.text = string.IsNullOrEmpty(st.OutputDeviceName) ? "Default Mix" : st.OutputDeviceName;
                }
                if (v.StemMeterFills.TryGetValue(kind, out Image fill) && fill != null)
                {
                    RectTransform rt = fill.rectTransform;
                    float level = Mathf.Clamp(st.PeakLevel01, 0.04f, 1.0f);
                    rt.anchorMax = new Vector2(level, 1f);
                    fill.color = st.Muted ? DesktopUiTheme.TextMuted : (level > 0.85f ? DesktopUiTheme.AccentAmber : DesktopUiTheme.AccentEmerald);
                }
            }

            if (v.StemStatusText != null)
            {
                v.StemStatusText.text = router.IsSapiFallbackActive
                    ? "SAPI 5 fallback active (routes to Windows default endpoint) • Kokoro/VOICEVOX/bundled audio routes per-stem."
                    : (router.IsRoutingActive
                        ? $"Split Audio Stems Active ({router.SinkStatusDetail}) • Post-ASMR taps locked."
                        : "Post-ASMR taps active • Click any stem device to route to VB-Cable / VoiceMeeter (SAPI 5 uses default endpoint).");
            }
        }

        public void SyncModPacks(bool rebuildList)
        {
            Release30DUiView v = _ctx?.View?.Release30DView;
            CreatorModPackService svc = _ctx?.CreatorModPackService;
            if (v == null) return;

            IReadOnlyList<ModPackSummaryDto> packs = svc != null ? svc.ListInstalledPacks() : Array.Empty<ModPackSummaryDto>();
            if (v.ModPackStatusText != null && string.IsNullOrWhiteSpace(v.ModPackStatusText.text))
            {
                v.ModPackStatusText.text = packs.Count > 0
                    ? $"{packs.Count} Creator Mod Pack(s) installed (DPAPI persisted)."
                    : "No Creator Mod Packs installed yet.";
            }

            if (!rebuildList || v.ModPackListContent == null || _ctx.Theme == null) return;

            DesktopUiControllerContext.ClearChildren(v.ModPackListContent);
            if (packs.Count == 0)
            {
                DesktopUiTheme.CreateText(
                    "EmptyPacksText", v.ModPackListContent, _ctx.Theme,
                    "Click '+ Import Mod Pack' to load a .miyukipack, .zip, or pack.json.",
                    9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.Center, FontStyles.Italic, wrap: true);
                return;
            }

            for (int i = 0; i < packs.Count; i++)
            {
                ModPackSummaryDto pack = packs[i];
                if (pack == null) continue;
                string pid = pack.packId;

                RectTransform row = DesktopUiTheme.CreateRow($"PackRow_{i}", v.ModPackListContent, 4f, 26f);
                string labelText = $"{pack.name} [{pack.kind}] v{pack.version}";
                TextMeshProUGUI nameLbl = DesktopUiTheme.CreateText(
                    $"PackLbl_{i}", row, _ctx.Theme, labelText,
                    9.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: false);
                nameLbl.overflowMode = TextOverflowModes.Truncate;
                nameLbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                Button applyBtn = DesktopUiTheme.CreateButton(
                    $"ApplyPack_{i}", row, _ctx.Theme, "Apply",
                    DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9f, 48f, 22f, pill: true, out _);
                applyBtn.onClick.AddListener(() => OnApplyPackClicked(pid));

                Button removeBtn = DesktopUiTheme.CreateButton(
                    $"RemovePack_{i}", row, _ctx.Theme, "Remove",
                    DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9f, 54f, 22f, pill: true, out _);
                removeBtn.onClick.AddListener(() => OnRemovePackClicked(pid));
            }
        }

        private void OnToggleVirtualCamClicked()
        {
            VirtualCameraOutputService svc = _ctx?.VirtualCameraService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();
            if (svc.IsRunning) svc.Stop();
            else svc.Start(probeDeviceBridge: !_hasProbedDriver);
            _hasProbedDriver = true;
            SyncVirtualCameraControls();
        }

        private void OnSelectBackgroundMode(CleanCaptureBackgroundMode mode)
        {
            VirtualCameraOutputService svc = _ctx?.VirtualCameraService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();
            svc.SetBackgroundMode(mode);
            SyncVirtualCameraControls();
        }

        private void OnSelectResolutionPreset(string presetId)
        {
            VirtualCameraOutputService svc = _ctx?.VirtualCameraService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();
            svc.SetResolutionPreset(presetId);
            SyncVirtualCameraControls();
        }

        private void OnToggleSpoutZeroCopyClicked()
        {
            VirtualCameraOutputService svc = _ctx?.VirtualCameraService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();
            svc.SetPreferZeroCopySpout(!svc.Config.PreferZeroCopySpout);
            SyncVirtualCameraControls();
        }

        private void OnToggleDualCamClicked()
        {
            VirtualCameraOutputService svc = _ctx?.VirtualCameraService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();
            svc.SetDualCameraCloseup(!svc.Config.EnableDualCameraCloseup);
            SyncVirtualCameraControls();
        }

        private void OnToggleStemMute(AudioStemKind kind)
        {
            AudioStemRoutingService router = _ctx?.AudioStemRoutingService;
            if (router == null) return;
            _ctx.ResetPointerIdle();
            AudioStemChannelState cur = router.GetChannelState(kind);
            router.SetStemMuted(kind, !cur.Muted);
            SyncAudioStemControls();
        }

        private void OnToggleStemSolo(AudioStemKind kind)
        {
            AudioStemRoutingService router = _ctx?.AudioStemRoutingService;
            if (router == null) return;
            _ctx.ResetPointerIdle();
            AudioStemChannelState cur = router.GetChannelState(kind);
            router.SetStemSolo(kind, !cur.Solo);
            SyncAudioStemControls();
        }

        private void OnCycleStemDevice(AudioStemKind kind)
        {
            AudioStemRoutingService router = _ctx?.AudioStemRoutingService;
            if (router == null) return;
            _ctx.ResetPointerIdle();
            IReadOnlyList<AudioDeviceDescriptor> devs = router.RefreshDevices();
            if (devs == null || devs.Count == 0) return;
            AudioStemChannelState cur = router.GetChannelState(kind);
            int curIdx = 0;
            for (int i = 0; i < devs.Count; i++)
            {
                if (devs[i].DeviceId == cur.OutputDeviceId) { curIdx = i; break; }
            }
            int nextIdx = (curIdx + 1) % devs.Count;
            router.SetStemOutputDevice(kind, devs[nextIdx].DeviceId);
            SyncAudioStemControls();
        }

        private void OnCopyObsUrlClicked()
        {
            VirtualCameraOutputService svc = _ctx?.VirtualCameraService;
            Release30DUiView v = _ctx?.View?.Release30DView;
            if (svc == null || !svc.IsRunning || string.IsNullOrEmpty(svc.Status.ObsBrowserSourceUrl)) return;
            _ctx.ResetPointerIdle();
            GUIUtility.systemCopyBuffer = svc.Status.ObsBrowserSourceUrl;
            if (v?.VcamStatusText != null)
            {
                v.VcamStatusText.text = "Copied OBS Browser Source URL to clipboard!";
                v.VcamStatusText.color = DesktopUiTheme.AccentCyan;
            }
        }

        private void OnImportModPackClicked()
        {
            CreatorModPackService svc = _ctx?.CreatorModPackService;
            Release30DUiView v = _ctx?.View?.Release30DView;
            if (svc == null || _ctx.WindowAdapter == null) return;
            _ctx.ResetPointerIdle();

            string path = _ctx.WindowAdapter.OpenFileDialog(
                "Import Creator Mod Pack",
                "Miyuki Mod Packs (*.miyukipack;*.zip;*.json)|*.miyukipack;*.zip;*.json|All Files (*.*)|*.*",
                "miyukipack");
            if (string.IsNullOrWhiteSpace(path)) return;

            if (svc.ImportPack(path, out ModPackSummaryDto summary, out string err))
            {
                if (v?.ModPackStatusText != null)
                {
                    v.ModPackStatusText.text = $"Imported '{summary.name}' ({summary.kind}, {summary.entryCount} files).";
                    v.ModPackStatusText.color = DesktopUiTheme.AccentEmerald;
                }
                _ctx.UpdateLanguageControls();
            }
            else if (v?.ModPackStatusText != null)
            {
                v.ModPackStatusText.text = $"Import rejected: {err}";
                v.ModPackStatusText.color = DesktopUiTheme.AccentDanger;
            }
            SyncModPacks(rebuildList: true);
        }

        private void OnApplyPackClicked(string packId)
        {
            CreatorModPackService svc = _ctx?.CreatorModPackService;
            Release30DUiView v = _ctx?.View?.Release30DView;
            if (svc == null) return;
            _ctx.ResetPointerIdle();

            bool ok = svc.ApplyPack(packId, out string msg);
            if (v?.ModPackStatusText != null)
            {
                v.ModPackStatusText.text = msg;
                v.ModPackStatusText.color = ok ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentDanger;
            }
            if (ok)
            {
                _ctx.RefreshAllFromStorage();
                _ctx.ApplyAllSettingsToServices();
            }
        }

        private void OnRemovePackClicked(string packId)
        {
            CreatorModPackService svc = _ctx?.CreatorModPackService;
            Release30DUiView v = _ctx?.View?.Release30DView;
            if (svc == null) return;
            _ctx.ResetPointerIdle();

            bool removed = svc.RemovePack(packId);
            if (v?.ModPackStatusText != null)
            {
                v.ModPackStatusText.text = removed ? $"Removed pack '{packId}'." : $"Could not remove '{packId}'.";
                v.ModPackStatusText.color = removed ? DesktopUiTheme.AccentAmber : DesktopUiTheme.AccentDanger;
            }
            if (removed)
            {
                _ctx.RefreshAllFromStorage();
                _ctx.ApplyAllSettingsToServices();
            }
            SyncModPacks(rebuildList: true);
        }
    }
}
