using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Cross-platform safety caps &amp; protocol constants for Roadmap #12 (U18):
    /// Continuous Encrypted LAN CRDT Mesh Sync, Resumable Binary Sync, .spz validation, &amp; Live Widgets.
    /// </summary>
    public static class LanMeshCaps
    {
        public const int MeshProtocolVersion = 3;
        public const int ChunkSizeBytes = 256 * 1024;
        public const int MaxBinaryAssetBytes = 64 * 1024 * 1024;
        public const int MaxSpzDecompressedBytes = 64 * 1024 * 1024;
        public const int MaxSpzPoints = 250_000;
        public const int MaxPairedPeers = 16;
        public const int MaxWidgetFlashcardPromptChars = 96;
        public const long HandshakeSkewMs = 5L * 60L * 1000L;

        public const string AssetKindPhotoDiary = "photo_diary";
        public const string AssetKindVrmaDance = "vrma_dance";
        public const string AssetKindSplatRoom = "splat_room";

        public static bool IsAllowedAssetKind(string assetKind)
        {
            return string.Equals(assetKind, AssetKindPhotoDiary, StringComparison.Ordinal) ||
                   string.Equals(assetKind, AssetKindVrmaDance, StringComparison.Ordinal) ||
                   string.Equals(assetKind, AssetKindSplatRoom, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Encrypted persistent trust record for a paired LAN companion device (stored in DPAPI lan_mesh_peers.dat).
    /// </summary>
    [Serializable]
    public sealed class PairedLanPeerRecordDto
    {
        public string peerId = string.Empty;
        public string deviceName = "Pixel 10 Pro XL";
        public string longTermKeyB64 = string.Empty;
        public string lastKnownHost = string.Empty;
        public int lastKnownPort;
        public long lastSyncWatermarkUtcMs;
        public bool binarySyncEnabled = true;
        public bool revoked;
        public long pairedAtUtcMs;
        public long lastSyncedAtUtcMs;

        public PairedLanPeerRecordDto Clone()
        {
            return new PairedLanPeerRecordDto
            {
                peerId = peerId,
                deviceName = deviceName,
                longTermKeyB64 = longTermKeyB64,
                lastKnownHost = lastKnownHost,
                lastKnownPort = lastKnownPort,
                lastSyncWatermarkUtcMs = lastSyncWatermarkUtcMs,
                binarySyncEnabled = binarySyncEnabled,
                revoked = revoked,
                pairedAtUtcMs = pairedAtUtcMs,
                lastSyncedAtUtcMs = lastSyncedAtUtcMs
            };
        }
    }

    [Serializable]
    public sealed class PairedLanPeerStoreDto
    {
        public int version = 1;
        public string localPeerId = string.Empty;
        public bool autoMeshEnabled;
        public int preferredPort;
        public List<PairedLanPeerRecordDto> peers = new List<PairedLanPeerRecordDto>();
        public CrdtSyncMetaDto localCrdtMeta = CrdtSyncMetaDto.CreateDefault();

        public PairedLanPeerStoreDto Clone()
        {
            var copy = new PairedLanPeerStoreDto
            {
                version = version,
                localPeerId = localPeerId,
                autoMeshEnabled = autoMeshEnabled,
                preferredPort = preferredPort,
                peers = new List<PairedLanPeerRecordDto>(peers != null ? peers.Count : 0),
                localCrdtMeta = localCrdtMeta != null ? localCrdtMeta.Clone() : CrdtSyncMetaDto.CreateDefault()
            };
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    if (peers[i] != null) copy.peers.Add(peers[i].Clone());
                }
            }
            return copy;
        }
    }

    /// <summary>
    /// Secondary storage interface implemented by DesktopStateRepository for U18 paired LAN peers
    /// without altering ICompanionStorage (zero breaking test mocks).
    /// </summary>
    public interface ILanMeshPeerStorage
    {
        PairedLanPeerStoreDto LoadPairedLanPeers();
        void SavePairedLanPeers(PairedLanPeerStoreDto store);
        string StorageDirectory { get; }
    }

    /// <summary>
    /// Optional Win32 tray balloon notification host implemented directly inside existing
    /// Win32WindowNativeAdapter.cs so win32DllImportFiles remains == 8.
    /// </summary>
    public interface IWin32TrayNotificationHost
    {
        bool ShowTrayBalloonToast(string title, string message, bool isWarning = false);
    }

    /// <summary>
    /// Strictly non-sensitive summary persisted to widget_summary.json (ZERO chat/memory/diary/token PII).
    /// Mirrors Android WidgetSummaryCache &amp; WearOS tile summary contract.
    /// </summary>
    [Serializable]
    public sealed class WindowsWidgetSummaryDto
    {
        public int schemaVersion = 1;
        public string companionName = "Miyuki";
        public string mood = "Cozy";
        public string stage = "Cozy Study Desk";
        public int focusMinutes;
        public int focusRemainingSec;
        public int dueCardCount;
        public string safeFlashcardFrontPrompt = string.Empty;
        public bool soundscapePlaying;
        public string lanMeshStatus = "Idle";
        public int pairedPeerCount;
        public bool flowShieldActive;
        public int flowShieldMinutes;
        public string flowShieldLabel = "Disarmed";
        public long updatedAtUtcMs;

        public WindowsWidgetSummaryDto Clone()
        {
            return new WindowsWidgetSummaryDto
            {
                schemaVersion = schemaVersion,
                companionName = companionName,
                mood = mood,
                stage = stage,
                focusMinutes = focusMinutes,
                focusRemainingSec = focusRemainingSec,
                dueCardCount = dueCardCount,
                safeFlashcardFrontPrompt = safeFlashcardFrontPrompt,
                soundscapePlaying = soundscapePlaying,
                lanMeshStatus = lanMeshStatus,
                pairedPeerCount = pairedPeerCount,
                flowShieldActive = flowShieldActive,
                flowShieldMinutes = flowShieldMinutes,
                flowShieldLabel = flowShieldLabel,
                updatedAtUtcMs = updatedAtUtcMs
            };
        }
    }

    /// <summary>
    /// Deterministic PII/secret scrubber shared across Windows widget_summary.json and live mini-widget HUD.
    /// Matches Android WidgetSummaryCache.scrubSafeFlashcardPrompt 1:1.
    /// </summary>
    public static class WidgetPromptScrubber
    {
        private static readonly Regex EmailRegex = new Regex(
            @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
            RegexOptions.Compiled);

        private static readonly Regex UrlRegex = new Regex(
            @"(?:[a-z][a-z0-9+.\-]*://\S+|www\.\S+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex SecretTokenRegex = new Regex(
            @"(?:bearer\s+\S+|(?:sk|pk|ghp|gho|pat|api[_-]?key|key)[-_:=]?[A-Za-z0-9_\-+/=]{8,}|(?<![A-Za-z0-9])[A-Za-z0-9+/=_\-]{32,}(?![A-Za-z0-9]))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex MultiWhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled);

        public static string ScrubSafeFlashcardPrompt(string rawPrompt)
        {
            if (string.IsNullOrWhiteSpace(rawPrompt)) return string.Empty;
            var sb = new System.Text.StringBuilder(rawPrompt.Length);
            for (int i = 0; i < rawPrompt.Length; i++)
            {
                char c = rawPrompt[i];
                if (c == '\r' || c == '\n' || c == '\t') sb.Append(' ');
                else if (c < 0x20 || c == 0x7F) continue;
                else sb.Append(c);
            }
            string s = sb.ToString();
            s = UrlRegex.Replace(s, string.Empty);
            s = EmailRegex.Replace(s, string.Empty);
            s = SecretTokenRegex.Replace(s, string.Empty);
            s = MultiWhitespaceRegex.Replace(s, " ").Trim();
            if (s.Length > LanMeshCaps.MaxWidgetFlashcardPromptChars)
            {
                s = s.Substring(0, LanMeshCaps.MaxWidgetFlashcardPromptChars - 1).TrimEnd() + "…";
            }
            return s;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when the Continuous Encrypted LAN CRDT Mesh status changes.
    /// </summary>
    public readonly struct LanMeshStateChangedEvent
    {
        public readonly bool IsListening;
        public readonly bool AutoMeshEnabled;
        public readonly int ActivePeerCount;
        public readonly string BoundEndpoint;
        public readonly string StatusText;
        public readonly int CompletedMeshSyncs;
        public readonly int BinaryChunksTransferred;
        public readonly string ActiveTransferSummary;

        public LanMeshStateChangedEvent(
            bool isListening,
            bool autoMeshEnabled,
            int activePeerCount,
            string boundEndpoint,
            string statusText,
            int completedMeshSyncs,
            int binaryChunksTransferred,
            string activeTransferSummary = null)
        {
            IsListening = isListening;
            AutoMeshEnabled = autoMeshEnabled;
            ActivePeerCount = activePeerCount;
            BoundEndpoint = boundEndpoint ?? string.Empty;
            StatusText = statusText ?? string.Empty;
            CompletedMeshSyncs = completedMeshSyncs;
            BinaryChunksTransferred = binaryChunksTransferred;
            ActiveTransferSummary = activeTransferSummary ?? string.Empty;
        }
    }

    /// <summary>
    /// Published when the Windows Live Mini-Widget HUD card is toggled or refreshed.
    /// </summary>
    public readonly struct WindowsMiniWidgetStateEvent
    {
        public readonly bool Visible;
        public readonly WindowsWidgetSummaryDto Summary;

        public WindowsMiniWidgetStateEvent(bool visible, WindowsWidgetSummaryDto summary)
        {
            Visible = visible;
            Summary = summary;
        }
    }
}
