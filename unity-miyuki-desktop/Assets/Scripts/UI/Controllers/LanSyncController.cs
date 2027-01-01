using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Sync;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Encrypted LAN QR Sync modal (QR Pair + U18 Continuous Mesh Peers sub-tabs)
    /// and the dockable Windows Live Mini-Widget HUD card.
    /// </summary>
    internal sealed class LanSyncController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private LanContinuousMeshSyncService _meshSvc;
        private WindowsWidgetSummaryService _widgetSvc;
        private LanQuietPulseSection _quietPulseSection;
        private int _lastAppliedLanSyncCount;
        private int _activeSubTab; // 0 = QR Pair, 1 = Mesh Peers & Widget
        private float _miniWidgetRefreshAccum;
        private bool _suppressMeshEvents;
        private bool _subscribed;
        private bool _disposed;

        public ActiveDrawer DrawerKind => ActiveDrawer.LanSync;
        public GameObject RootObject => _ctx?.View?.LanSyncModalRoot;

        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            _meshSvc = null;
            _widgetSvc = null;
            _ctx.CompanionContext?.TryGetService(out _meshSvc);
            _ctx.CompanionContext?.TryGetService(out _widgetSvc);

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
                string rawUri = _ctx.LanQrSyncService != null ? _ctx.LanQrSyncService.PairingUri : string.Empty;
                string uri = _meshSvc != null && !string.IsNullOrEmpty(rawUri)
                    ? _meshSvc.EnrichQrUriWithMeshHints(rawUri)
                    : rawUri;
                if (!string.IsNullOrEmpty(uri))
                {
                    GUIUtility.systemCopyBuffer = uri;
                    _ctx.SetSettingsFeedback("Copied pairing URI to clipboard.", isError: false);
                }
            });

            LanMeshSyncUiView mesh = view.U14InfraView?.LanMeshView;
            if (mesh != null)
            {
                mesh.TabQrButton?.onClick.AddListener(() => SelectSubTab(0));
                mesh.TabMeshButton?.onClick.AddListener(() => SelectSubTab(1));

                mesh.AutoMeshToggle?.onValueChanged.AddListener(on =>
                {
                    if (_suppressMeshEvents || _meshSvc == null) return;
                    _ctx.ResetPointerIdle();
                    _meshSvc.SetAutoMeshEnabled(on);
                    SyncMeshControls();
                    RefreshWindowsWidgetSummary();
                });

                mesh.ToggleMiniWidgetButton?.onClick.AddListener(() =>
                {
                    _ctx.ResetPointerIdle();
                    _widgetSvc?.ToggleMiniWidgetVisible();
                    SyncMeshControls();
                });

                mesh.SyncNowButton?.onClick.AddListener(() =>
                {
                    _ctx.ResetPointerIdle();
                    TriggerManualMeshSync();
                });

                mesh.EnrollLocalPeerButton?.onClick.AddListener(() =>
                {
                    _ctx.ResetPointerIdle();
                    if (_meshSvc != null)
                    {
                        string pid = "pixel10_" + Guid.NewGuid().ToString("N").Substring(0, 6);
                        _meshSvc.EnrollPeer(pid, "Pixel 10 Pro XL", LanSyncCrypto.GenerateRandomBytes(32), "127.0.0.1", _meshSvc.BoundPort);
                        SyncMeshControls();
                        RefreshWindowsWidgetSummary();
                    }
                });

                mesh.MiniWidgetCloseBtn?.onClick.AddListener(() => _widgetSvc?.SetMiniWidgetVisible(false));
                mesh.MiniWidgetPomodoroBtn?.onClick.AddListener(() =>
                {
                    _ctx.ResetPointerIdle();
                    if (_ctx.PomodoroController != null)
                    {
                        if (_ctx.PomodoroController.IsRunning) _ctx.PomodoroController.Pause();
                        else _ctx.PomodoroController.StartFocus();
                    }
                    RefreshWindowsWidgetSummary();
                });
                mesh.MiniWidgetDrillBtn?.onClick.AddListener(() =>
                {
                    _ctx.ResetPointerIdle();
                    _ctx.SetActiveDrawer(ActiveDrawer.WatchAlongAndRag);
                });
                mesh.MiniWidgetVoiceBtn?.onClick.AddListener(() =>
                {
                    _ctx.ResetPointerIdle();
                    _ctx.PushToTalkController?.TriggerPushToTalkToggle();
                });
                mesh.MiniWidgetSyncBtn?.onClick.AddListener(() =>
                {
                    _ctx.ResetPointerIdle();
                    TriggerManualMeshSync();
                });
            }

            if (!_subscribed && _ctx.EventBus != null)
            {
                _ctx.EventBus.Subscribe<LanMeshStateChangedEvent>(HandleLanMeshStateChanged);
                _ctx.EventBus.Subscribe<WindowsMiniWidgetStateEvent>(HandleMiniWidgetStateChanged);
                _ctx.EventBus.Subscribe<TrayQuickActionRequestedEvent>(HandleTrayQuickAction);
                _subscribed = true;
            }

            _quietPulseSection = new LanQuietPulseSection(_ctx);
            _quietPulseSection.Bind(view);

            SelectSubTab(0);
            RefreshWindowsWidgetSummary();
        }

        public void SelectSubTab(int subTabIndex)
        {
            _activeSubTab = subTabIndex == 1 ? 1 : 0;
            LanMeshSyncUiView mesh = _ctx?.View?.U14InfraView?.LanMeshView;
            if (mesh == null) return;

            bool isMesh = _activeSubTab == 1;
            if (mesh.QrSubBody != null) mesh.QrSubBody.SetActive(!isMesh);
            if (mesh.MeshSubBody != null) mesh.MeshSubBody.SetActive(isMesh);

            if (mesh.TabQrBg != null) mesh.TabQrBg.color = !isMesh ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            if (mesh.TabQrLabel != null) mesh.TabQrLabel.color = !isMesh ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextMuted;
            if (mesh.TabMeshBg != null) mesh.TabMeshBg.color = isMesh ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            if (mesh.TabMeshLabel != null) mesh.TabMeshLabel.color = isMesh ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextMuted;

            if (isMesh)
            {
                SyncMeshControls();
                _quietPulseSection?.SyncControls();
            }
        }

        public void OnActivated()
        {
            SyncLanSyncModalControls();
            SyncMeshControls();
            _quietPulseSection?.SyncControls();
            _ctx?.View?.LanSyncModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState()
        {
            SyncLanSyncModalControls();
            SyncMeshControls();
            _quietPulseSection?.SyncControls();
            RefreshWindowsWidgetSummary();
        }

        public void Tick(float dt)
        {
            UpdateLanSyncExpiryCountdown();
            _quietPulseSection?.Tick();
            _miniWidgetRefreshAccum += Math.Max(0f, dt);
            if (_miniWidgetRefreshAccum >= 1.0f)
            {
                _miniWidgetRefreshAccum = 0f;
                if (_widgetSvc != null && _widgetSvc.IsMiniWidgetVisible)
                {
                    RefreshWindowsWidgetSummary();
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _quietPulseSection?.Dispose();
            _quietPulseSection = null;
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<LanMeshStateChangedEvent>(HandleLanMeshStateChanged);
                _ctx.EventBus.Unsubscribe<WindowsMiniWidgetStateEvent>(HandleMiniWidgetStateChanged);
                _ctx.EventBus.Unsubscribe<TrayQuickActionRequestedEvent>(HandleTrayQuickAction);
                _subscribed = false;
            }
        }

        public void HandleLanSyncStateChanged(LanSyncStateChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            if (evt.LastReport != null && evt.CompletedSyncCount > _lastAppliedLanSyncCount)
            {
                _lastAppliedLanSyncCount = evt.CompletedSyncCount;
                _ctx.RefreshAllFromStorage();
                _ctx.ApplyAllSettingsToServices();
                _widgetSvc?.NotifyTrayBalloon("Miyuki LAN Sync", evt.LastReport.ToSummaryString());
            }
            if (_ctx.View.LanSyncModalRoot != null && _ctx.View.LanSyncModalRoot.activeSelf)
            {
                SyncLanSyncModalControls();
            }
            RefreshWindowsWidgetSummary();
        }

        private void HandleLanMeshStateChanged(LanMeshStateChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown) return;
            SyncMeshControls();
            RefreshWindowsWidgetSummary();
        }

        private void HandleMiniWidgetStateChanged(WindowsMiniWidgetStateEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown) return;
            ApplyMiniWidgetView(evt.Visible, evt.Summary);
        }

        private void HandleTrayQuickAction(TrayQuickActionRequestedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown) return;
            switch (evt.Command)
            {
                case TrayMenuCommand.SyncLanNow:
                    TriggerManualMeshSync();
                    break;
                case TrayMenuCommand.QuickDueCard:
                    _ctx.SetActiveDrawer(ActiveDrawer.WatchAlongAndRag);
                    break;
                case TrayMenuCommand.ToggleHibernate:
                    if (_ctx.LongevityService != null)
                    {
                        if (_ctx.LongevityService.IsColdHibernated) _ctx.LongevityService.WakeFromColdHibernation("TrayToggle");
                        else _ctx.LongevityService.EnterColdHibernationAsync(ColdHibernationReason.Manual).SafeFireAndForget("TrayHibernate");
                    }
                    break;
                case TrayMenuCommand.ToggleMiniWidget:
                    _widgetSvc?.ToggleMiniWidgetVisible();
                    SyncMeshControls();
                    break;
            }
        }

        private void TriggerManualMeshSync()
        {
            if (_meshSvc == null) return;
            if (!_meshSvc.IsListening && _meshSvc.ActivePeerCount > 0)
            {
                _meshSvc.StartMeshListener();
            }
            _widgetSvc?.NotifyTrayBalloon(
                "Miyuki LAN Mesh",
                _meshSvc.IsListening ? $"Mesh ready on {_meshSvc.BoundEndpoint}." : _meshSvc.StatusText);
            SyncMeshControls();
            RefreshWindowsWidgetSummary();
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
                string rawUri = svc != null ? svc.PairingUri : string.Empty;
                string displayUri = _meshSvc != null && !string.IsNullOrEmpty(rawUri)
                    ? _meshSvc.EnrichQrUriWithMeshHints(rawUri)
                    : rawUri;
                view.LanSyncUriInput.SetTextWithoutNotify(displayUri);
            }
            if (view.LanSyncSummaryText != null)
            {
                LanSyncMergeReport r = svc?.LastReport;
                string counts = r != null ? r.ToSummaryString() : "Synced: 0 memories, 0 chat msgs, 0 focus days";
                view.LanSyncSummaryText.text = $"{counts}\nAES-256-CBC + HMAC-SHA256 • Private LAN Only";
            }
            UpdateLanSyncExpiryCountdown();
        }

        public void SyncMeshControls()
        {
            LanMeshSyncUiView mesh = _ctx?.View?.U14InfraView?.LanMeshView;
            if (mesh == null) return;

            _suppressMeshEvents = true;
            try
            {
                bool autoOn = _meshSvc != null && _meshSvc.AutoMeshEnabled;
                bool listening = _meshSvc != null && _meshSvc.IsListening;
                int peersCount = _meshSvc != null ? _meshSvc.ActivePeerCount : 0;
                int syncs = _meshSvc != null ? _meshSvc.CompletedMeshSyncs : 0;
                int chunks = _meshSvc != null ? _meshSvc.BinaryChunksTransferred : 0;

                if (mesh.AutoMeshToggle != null) mesh.AutoMeshToggle.SetIsOnWithoutNotify(autoOn);
                if (mesh.MeshStatusText != null)
                {
                    mesh.MeshStatusText.text = _meshSvc != null ? _meshSvc.StatusText : "Mesh service unavailable.";
                    mesh.MeshStatusText.color = listening ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentCyan;
                }
                if (mesh.MeshStatsText != null)
                {
                    string transfer = _meshSvc != null && !string.IsNullOrEmpty(_meshSvc.ActiveTransferSummary)
                        ? $" • {_meshSvc.ActiveTransferSummary}"
                        : string.Empty;
                    mesh.MeshStatsText.text = $"Peers: {peersCount} active • CRDT syncs: {syncs} • Chunks: {chunks}{transfer}";
                }
                if (mesh.ToggleMiniWidgetLabel != null)
                {
                    bool vis = _widgetSvc != null && _widgetSvc.IsMiniWidgetVisible;
                    mesh.ToggleMiniWidgetLabel.text = vis ? "Live Widget: On" : "Live Widget: Off";
                }
            }
            finally
            {
                _suppressMeshEvents = false;
            }

            RebuildPeersList(mesh);
        }

        private void RebuildPeersList(LanMeshSyncUiView mesh)
        {
            if (mesh?.PeersListContent == null || _ctx?.Theme == null) return;

            for (int i = mesh.PeersListContent.childCount - 1; i >= 0; i--)
            {
                Transform child = mesh.PeersListContent.GetChild(i);
                if (mesh.PeersEmptyText != null && child == mesh.PeersEmptyText.transform) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(child.gameObject);
                else UnityEngine.Object.DestroyImmediate(child.gameObject);
            }

            IReadOnlyList<PairedLanPeerRecordDto> peers = _meshSvc?.GetPeersSnapshot();
            bool hasAny = peers != null && peers.Count > 0;
            if (mesh.PeersEmptyText != null) mesh.PeersEmptyText.gameObject.SetActive(!hasAny);
            if (!hasAny) return;

            for (int i = 0; i < peers.Count; i++)
            {
                PairedLanPeerRecordDto p = peers[i];
                if (p == null) continue;
                string peerId = p.peerId;
                Color border = p.revoked ? DesktopUiTheme.BorderSubtle : DesktopUiTheme.BorderCyan;
                Image rowCard = DesktopUiTheme.CreatePanel(
                    $"PeerRow_{i}", mesh.PeersListContent, _ctx.Theme.RoundedPanelSprite,
                    DesktopUiTheme.PanelCardBg, _ctx.Theme.RoundedBorderSprite, border, raycastTarget: false);
                var rowLe = rowCard.gameObject.AddComponent<LayoutElement>();
                rowLe.preferredHeight = 32f;
                var hlg = rowCard.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(8, 6, 4, 4);
                hlg.spacing = 4f;
                hlg.childAlignment = TextAnchor.MiddleLeft;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;

                string stateTag = p.revoked ? "Revoked" : (p.binarySyncEnabled ? "CRDT+Bin" : "CRDT");
                TextMeshProUGUI label = DesktopUiTheme.CreateText(
                    "PeerLabel", rowCard.transform, _ctx.Theme,
                    $"{p.deviceName} • {stateTag}",
                    9.5f, p.revoked ? DesktopUiTheme.TextMuted : DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                if (!p.revoked)
                {
                    Button rotBtn = DesktopUiTheme.CreateButton(
                        "RotateBtn", rowCard.transform, _ctx.Theme, "Rotate",
                        DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9f, 50f, 22f, true, out _);
                    rotBtn.onClick.AddListener(() =>
                    {
                        _meshSvc?.RotatePeerKey(peerId);
                        SyncMeshControls();
                    });

                    Button revBtn = DesktopUiTheme.CreateButton(
                        "RevokeBtn", rowCard.transform, _ctx.Theme, "Revoke",
                        DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9f, 52f, 22f, true, out _);
                    revBtn.onClick.AddListener(() =>
                    {
                        _meshSvc?.RevokePeer(peerId);
                        SyncMeshControls();
                        RefreshWindowsWidgetSummary();
                    });
                }
            }
        }

        public void RefreshWindowsWidgetSummary()
        {
            if (_widgetSvc == null || _ctx == null) return;

            string name = _ctx.CompanionSettings?.characterName ?? "Miyuki";
            string mood = _ctx.BondAndRoutine?.CurrentStateSnapshot?.mood ?? "Cozy";
            string stage = _ctx.CompanionSettings?.backdropPreset ?? "Cozy Study Desk";
            int focusMins = _ctx.DesktopSettings?.todayFocusMinutes ?? 0;
            int focusRemSec = _ctx.PomodoroController != null ? Mathf.RoundToInt(_ctx.PomodoroController.RemainingSeconds) : 0;
            int dueCards = _ctx.RagStudyService != null ? _ctx.RagStudyService.GetDueCardCount() : 0;
            string prompt = dueCards > 0 ? $"Review {dueCards} due flashcard(s) in Study Coach" : "All caught up on FSRS study cards.";
            bool soundPlaying = _ctx.SoundscapeMixer != null && _ctx.SoundscapeMixer.IsPlaying;
            string meshBadge = _meshSvc != null && _meshSvc.IsListening
                ? $"Mesh ({_meshSvc.ActivePeerCount})"
                : (_meshSvc != null && _meshSvc.ActivePeerCount > 0 ? "Paired" : "Idle");
            int peerCount = _meshSvc != null ? _meshSvc.ActivePeerCount : 0;

            WindowsWidgetSummaryDto dto = _widgetSvc.RefreshAndPersist(
                name, mood, stage, focusMins, focusRemSec, dueCards, prompt, soundPlaying, meshBadge, peerCount);
            ApplyMiniWidgetView(_widgetSvc.IsMiniWidgetVisible, dto);
        }

        private void ApplyMiniWidgetView(bool visible, WindowsWidgetSummaryDto dto)
        {
            LanMeshSyncUiView mesh = _ctx?.View?.U14InfraView?.LanMeshView;
            if (mesh?.MiniWidgetRoot == null) return;

            mesh.MiniWidgetRoot.SetActive(visible);
            if (mesh.ToggleMiniWidgetLabel != null)
            {
                mesh.ToggleMiniWidgetLabel.text = visible ? "Live Widget: On" : "Live Widget: Off";
            }
            if (!visible || dto == null) return;

            if (mesh.MiniWidgetHeaderText != null) mesh.MiniWidgetHeaderText.text = $"{dto.companionName} • {dto.mood}";
            if (mesh.MiniWidgetMeshBadgeText != null) mesh.MiniWidgetMeshBadgeText.text = $"LAN: {dto.lanMeshStatus}";
            if (mesh.MiniWidgetFocusText != null)
            {
                int mm = dto.focusRemainingSec / 60;
                int ss = dto.focusRemainingSec % 60;
                mesh.MiniWidgetFocusText.text = $"Focus: {mm:00}:{ss:00} • {dto.focusMinutes}m today";
            }
            if (mesh.MiniWidgetPomodoroLabel != null)
            {
                bool running = _ctx?.PomodoroController != null && _ctx.PomodoroController.IsRunning;
                mesh.MiniWidgetPomodoroLabel.text = running ? "Pause" : "Play";
            }
            if (mesh.MiniWidgetDueText != null) mesh.MiniWidgetDueText.text = $"FSRS Due Today: {dto.dueCardCount} cards";
            if (mesh.MiniWidgetPromptText != null)
            {
                mesh.MiniWidgetPromptText.text = !string.IsNullOrEmpty(dto.safeFlashcardFrontPrompt)
                    ? dto.safeFlashcardFrontPrompt
                    : "Tap Drill to review your next due flashcard.";
            }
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
