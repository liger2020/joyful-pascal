using System;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Sync;
using UnityEngine;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Encrypted LAN QR Sync modal, QR pairing session actions, and TTL countdown.
    /// </summary>
    internal sealed class LanSyncController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private int _lastAppliedLanSyncCount;

        public ActiveDrawer DrawerKind => ActiveDrawer.LanSync;
        public GameObject RootObject => _ctx?.View?.LanSyncModalRoot;

        /// <summary>
        /// Binds LAN Sync modal buttons.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            view.LanSyncCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.LanSyncStartRefreshButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.LanQrSyncService?.StartPairingSession();
                SyncLanSyncModalControls();
            });
            view.LanSyncStopButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.LanQrSyncService?.StopPairingSession();
                SyncLanSyncModalControls();
            });
            view.LanSyncCopyUriButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                string uri = _ctx.LanQrSyncService != null ? _ctx.LanQrSyncService.PairingUri : string.Empty;
                if (!string.IsNullOrEmpty(uri))
                {
                    GUIUtility.systemCopyBuffer = uri;
                    _ctx.SetSettingsFeedback("Copied pairing URI to clipboard.", isError: false);
                }
            });
        }

        public void OnActivated()
        {
            SyncLanSyncModalControls();
            _ctx?.View?.LanSyncModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState() => SyncLanSyncModalControls();
        public void Tick(float dt) => UpdateLanSyncExpiryCountdown();
        public void Dispose() { }

        public void HandleLanSyncStateChanged(LanSyncStateChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            if (evt.LastReport != null && evt.CompletedSyncCount > _lastAppliedLanSyncCount)
            {
                _lastAppliedLanSyncCount = evt.CompletedSyncCount;
                _ctx.RefreshAllFromStorage();
                _ctx.ApplyAllSettingsToServices();
            }
            if (_ctx.View.LanSyncModalRoot != null && _ctx.View.LanSyncModalRoot.activeSelf)
            {
                SyncLanSyncModalControls();
            }
        }

        public void SyncLanSyncModalControls()
        {
            DesktopUiView view = _ctx?.View;
            LanQrSyncService svc = _ctx?.LanQrSyncService;
            if (view == null) return;

            bool listening = svc != null && svc.IsListening;
            if (view.LanSyncStatusText != null)
            {
                view.LanSyncStatusText.text = svc != null ? svc.StatusText : "LAN Sync service unavailable.";
                view.LanSyncStatusText.color = listening ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentCyan;
            }
            if (view.LanSyncStartRefreshLabel != null)
            {
                view.LanSyncStartRefreshLabel.text = listening ? "Refresh QR" : "Start QR Session";
            }
            if (view.LanSyncStopButton != null)
            {
                view.LanSyncStopButton.interactable = listening;
            }
            if (view.LanSyncQrRawImage != null)
            {
                Texture2D qrTex = svc != null ? svc.QrTexture : null;
                view.LanSyncQrRawImage.texture = qrTex;
                view.LanSyncQrRawImage.color = qrTex != null ? Color.white : new Color(0.92f, 0.94f, 0.98f, 1f);
            }
            if (view.LanSyncUriInput != null)
            {
                view.LanSyncUriInput.SetTextWithoutNotify(svc != null ? svc.PairingUri : string.Empty);
            }
            if (view.LanSyncSummaryText != null)
            {
                LanSyncMergeReport r = svc?.LastReport;
                string counts = r != null ? r.ToSummaryString() : "Synced: 0 memories, 0 chat msgs, 0 focus days";
                view.LanSyncSummaryText.text = $"{counts}\nAES-256-CBC + HMAC-SHA256 • Private LAN Only";
            }
            UpdateLanSyncExpiryCountdown();
        }

        private void UpdateLanSyncExpiryCountdown()
        {
            DesktopUiView view = _ctx?.View;
            if (view?.LanSyncModalRoot == null || !view.LanSyncModalRoot.activeSelf || view.LanSyncExpiryText == null)
            {
                return;
            }
            if (_ctx.LanQrSyncService == null || !_ctx.LanQrSyncService.IsListening)
            {
                view.LanSyncExpiryText.text = "TTL: --:--";
                return;
            }
            long nowMs = _ctx.CompanionContext?.Clock != null
                ? _ctx.CompanionContext.Clock.UtcNowMs
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long remSec = Math.Max(0L, (_ctx.LanQrSyncService.ExpiresAtUtcMs - nowMs) / 1000L);
            view.LanSyncExpiryText.text = $"TTL: {remSec / 60:00}:{remSec % 60:00}";
        }
    }
}
