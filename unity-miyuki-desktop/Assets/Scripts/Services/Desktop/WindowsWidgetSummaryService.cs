using System;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using UnityEngine;

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Roadmap #12 (U18): Maintains the strictly non-sensitive Windows widget_summary.json sidecar,
    /// drives the dockable Windows Live Mini-Widget HUD state, and emits Win32 tray balloon toasts
    /// via optional <see cref="IWin32TrayNotificationHost"/> without exposing any chat/memory/diary PII.
    /// </summary>
    public sealed class WindowsWidgetSummaryService : IDisposable
    {
        public const string WidgetSummaryFileName = "widget_summary.json";

        private readonly ICompanionStorage _storage;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly IWin32TrayNotificationHost _trayHost;
        private readonly string _summaryFilePath;
        private readonly object _gate = new object();

        private WindowsWidgetSummaryDto _latestSummary = new WindowsWidgetSummaryDto();
        private bool _miniWidgetVisible;
        private bool _disposed;

        public bool IsMiniWidgetVisible { get { lock (_gate) return _miniWidgetVisible; } }
        public string SummaryFilePath => _summaryFilePath;

        public WindowsWidgetSummaryService(
            ICompanionStorage storage,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            IWin32TrayNotificationHost trayHost = null,
            string storageDirOverride = null)
        {
            _storage = storage;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _trayHost = trayHost;

            string root = !string.IsNullOrWhiteSpace(storageDirOverride)
                ? storageDirOverride
                : (_storage != null && !string.IsNullOrWhiteSpace(_storage.StorageDirectory)
                    ? _storage.StorageDirectory
                    : CompanionStoragePaths.GetDefaultStorageDirectory());
            _summaryFilePath = Path.Combine(Path.GetFullPath(root), WidgetSummaryFileName);
        }

        public WindowsWidgetSummaryDto GetLatestSummarySnapshot()
        {
            lock (_gate) return _latestSummary.Clone();
        }

        public void SetMiniWidgetVisible(bool visible)
        {
            WindowsWidgetSummaryDto snap;
            lock (_gate)
            {
                _miniWidgetVisible = visible;
                snap = _latestSummary.Clone();
            }
            _eventBus?.Publish(new WindowsMiniWidgetStateEvent(visible, snap));
        }

        public void ToggleMiniWidgetVisible()
        {
            bool next;
            lock (_gate) next = !_miniWidgetVisible;
            SetMiniWidgetVisible(next);
        }

        /// <summary>
        /// Scrubs all fields strictly free of PII/secrets/newlines and writes widget_summary.json atomically.
        /// </summary>
        public WindowsWidgetSummaryDto RefreshAndPersist(
            string companionName,
            string mood,
            string stage,
            int focusMinutes,
            int focusRemainingSec,
            int dueCardCount,
            string rawFlashcardPrompt,
            bool soundscapePlaying,
            string lanMeshStatus,
            int pairedPeerCount,
            bool? flowShieldActive = null,
            int? flowShieldMinutes = null,
            string flowShieldLabel = null)
        {
            WindowsWidgetSummaryDto summary;
            bool vis;
            lock (_gate)
            {
                bool effShieldActive = flowShieldActive ?? _latestSummary.flowShieldActive;
                int effShieldMins = Math.Clamp(flowShieldMinutes ?? _latestSummary.flowShieldMinutes, 0, 1440);
                string effShieldLabel = SanitizeFlowShieldLabel(flowShieldLabel ?? _latestSummary.flowShieldLabel);

                summary = new WindowsWidgetSummaryDto
                {
                    schemaVersion = 1,
                    companionName = CleanShort(companionName, "Miyuki", 32),
                    mood = CleanShort(mood, "Cozy", 24),
                    stage = CleanShort(stage, "Cozy Study Desk", 48),
                    focusMinutes = Math.Clamp(focusMinutes, 0, 1440),
                    focusRemainingSec = Math.Clamp(focusRemainingSec, 0, 24 * 3600),
                    dueCardCount = Math.Clamp(dueCardCount, 0, 25000),
                    safeFlashcardFrontPrompt = WidgetPromptScrubber.ScrubSafeFlashcardPrompt(rawFlashcardPrompt),
                    soundscapePlaying = soundscapePlaying,
                    lanMeshStatus = CleanShort(lanMeshStatus, "Idle", 48),
                    pairedPeerCount = Math.Clamp(pairedPeerCount, 0, LanMeshCaps.MaxPairedPeers),
                    flowShieldActive = effShieldActive,
                    flowShieldMinutes = effShieldMins,
                    flowShieldLabel = effShieldLabel,
                    updatedAtUtcMs = _clock.UtcNowMs
                };

                _latestSummary = summary.Clone();
                vis = _miniWidgetVisible;
                PersistAtomicallyLocked(summary);
            }

            _eventBus?.Publish(new WindowsMiniWidgetStateEvent(vis, summary.Clone()));
            return summary;
        }

        private static string SanitizeFlowShieldLabel(string raw)
        {
            return (raw ?? string.Empty).Trim() switch
            {
                "Flow Shield Active" => "Flow Shield Active",
                "Calm Tea Recovery" => "Calm Tea Recovery",
                "Monitoring Focus" => "Monitoring Focus",
                _ => "Disarmed"
            };
        }

        public bool NotifyTrayBalloon(string title, string message, bool isWarning = false)
        {
            if (_disposed || _trayHost == null) return false;
            string safeTitle = CleanShort(title, "Shiba Miyuki", 63);
            string safeMsg = WidgetPromptScrubber.ScrubSafeFlashcardPrompt(message);
            if (safeMsg.Length == 0) safeMsg = "Companion update ready.";
            return _trayHost.ShowTrayBalloonToast(safeTitle, safeMsg, isWarning);
        }

        private void PersistAtomicallyLocked(WindowsWidgetSummaryDto summary)
        {
            try
            {
                string dir = Path.GetDirectoryName(_summaryFilePath);
                if (string.IsNullOrEmpty(dir)) return;
                Directory.CreateDirectory(dir);
                if (ManagedPdfTextExtractor.HasReparsePointInPath(dir) ||
                    (File.Exists(_summaryFilePath) && ManagedPdfTextExtractor.HasReparsePointInPath(_summaryFilePath)))
                {
                    return;
                }

                string json = JsonUtility.ToJson(summary, prettyPrint: true);
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                string tmp = _summaryFilePath + ".tmp." + Guid.NewGuid().ToString("N");
                try
                {
                    using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(flushToDisk: true);
                    }
                    if (File.Exists(_summaryFilePath))
                    {
                        File.Replace(tmp, _summaryFilePath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                    }
                    else
                    {
                        File.Move(tmp, _summaryFilePath);
                    }
                }
                finally
                {
                    if (File.Exists(tmp)) SafeExecution.TryBestEffort(() => File.Delete(tmp));
                }
            }
            catch (Exception)
            {
                // Best-effort sidecar write; never crash main companion loop.
            }
        }

        private static string CleanShort(string raw, string fallback, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string s = raw.Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length == 0) return fallback;
            return s.Length > maxLen ? s.Substring(0, maxLen) : s;
        }

        public void Dispose()
        {
            _disposed = true;
        }
    }
}
