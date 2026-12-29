using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Security-hardened Creator Mod Pack importer (.miyukipack, .zip, or standalone pack.json).
    /// Enforces packId regex, canonical zip-slip containment inside mod_packs/{packId}/,
    /// reparse-point symlink rejection, 150 MB decompressed byte cap, 256-entry cap, and strict extension allowlist.
    /// Hooks custom voice presets into VoiceProsodyMapper and .splat/.ply rooms into MiyukiUnityBridge.
    /// </summary>
    public sealed class CreatorModPackService : IDisposable
    {
        public const string ModPacksDirectoryName = "mod_packs";
        public const long MaxDecompressedBytes = 150L * 1024L * 1024L;
        public const int MaxEntries = 256;
        public const int MaxManifestBytes = 2 * 1024 * 1024;
        public const int MaxInstalledPacks = 32;

        public static readonly Regex ValidPackIdRegex = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);

        public static readonly HashSet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".json", ".wav", ".ogg", ".mp3", ".vrm", ".vrma", ".vmd", ".splat", ".ply", ".spz", ".glb", ".gltf", ".png", ".jpg", ".lrc"
        };

        private readonly ICompanionStorage _storage;
        private readonly MiyukiUnityBridge _bridge;
        private readonly MiyukiSingingService _singingService;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly string _modPacksRootDir;
        private readonly Dictionary<string, string> _registeredSplatRooms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _registeredVoicePresetsByPack = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private bool _disposed;

        public CreatorModPackService(
            ICompanionStorage storage,
            MiyukiUnityBridge bridge = null,
            MiyukiSingingService singingService = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            string modPacksRootOverride = null)
        {
            _storage = storage;
            _bridge = bridge;
            _singingService = singingService;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();

            string baseRoot = !string.IsNullOrWhiteSpace(modPacksRootOverride)
                ? modPacksRootOverride
                : (_storage != null && !string.IsNullOrWhiteSpace(_storage.StorageDirectory)
                    ? Path.Combine(_storage.StorageDirectory, ModPacksDirectoryName)
                    : Path.Combine(CompanionStoragePaths.GetDefaultStorageDirectory(), ModPacksDirectoryName));
            _modPacksRootDir = Path.GetFullPath(baseRoot);
        }

        public string ModPacksRootDirectory => _modPacksRootDir;
        public IReadOnlyDictionary<string, string> RegisteredSplatRooms => _registeredSplatRooms;

        /// <summary>
        /// Pre-registers custom voice presets from persisted DPAPI mod_packs.dat before startup settings load
        /// so saved custom voicePresetIds are preserved across Desktop restarts.
        /// </summary>
        public static void PreRegisterInstalledVoicePresets(ICompanionStorage storage)
        {
            if (storage == null) return;
            ModPackStoreDto store = storage.LoadModPackStore();
            List<ModPackSummaryDto> packs = store?.packs;
            if (packs == null || packs.Count == 0) return;

            string rootDir = !string.IsNullOrWhiteSpace(storage.StorageDirectory)
                ? Path.GetFullPath(Path.Combine(storage.StorageDirectory, ModPacksDirectoryName))
                : Path.GetFullPath(Path.Combine(CompanionStoragePaths.GetDefaultStorageDirectory(), ModPacksDirectoryName));
            if (!Directory.Exists(rootDir) || HasReparsePointInPath(rootDir)) return;
            string rootPrefix = EnsureTrailingSeparator(rootDir);

            for (int i = 0; i < packs.Count; i++)
            {
                ModPackSummaryDto summary = packs[i];
                if (summary == null || !IsValidPackId(summary.packId) || string.IsNullOrWhiteSpace(summary.voicePresetId))
                {
                    continue;
                }
                string packDir = Path.GetFullPath(Path.Combine(rootDir, summary.packId));
                if (!packDir.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ||
                    !Directory.Exists(packDir) ||
                    HasReparsePointInPath(packDir))
                {
                    continue;
                }

                ModPackManifestDto manifest = null;
                string manifestPath = Path.Combine(packDir, "pack.json");
                if (File.Exists(manifestPath) && !HasReparsePointInPath(manifestPath))
                {
                    var mfi = new FileInfo(manifestPath);
                    if (mfi.Length > 0 && mfi.Length <= MaxManifestBytes)
                    {
                        TryParseManifestJson(File.ReadAllText(manifestPath, Encoding.UTF8), out manifest, out _, out _);
                    }
                }

                VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(manifest?.voiceLanguage);
                string displayName = !string.IsNullOrWhiteSpace(manifest?.voicePresetDisplayName)
                    ? manifest.voicePresetDisplayName.Trim()
                    : $"{summary.name} Voice";
                VoiceProsodyMapper.RegisterCustomVoicePreset(new VoicePresetDescriptor(
                    presetId: summary.voicePresetId.Trim(),
                    displayName: displayName,
                    language: lang,
                    description: $"Creator Pack: {summary.name}",
                    sourcePackId: summary.packId));
            }
        }

        /// <summary>
        /// Loads persisted mod packs from DPAPI storage and re-registers any locally extracted runtime hooks.
        /// </summary>
        public IReadOnlyList<ModPackSummaryDto> LoadAndRegisterInstalledPacks()
        {
            if (_storage == null) return Array.Empty<ModPackSummaryDto>();
            ModPackStoreDto store = _storage.LoadModPackStore();
            List<ModPackSummaryDto> packs = store?.packs ?? new List<ModPackSummaryDto>();
            for (int i = 0; i < packs.Count; i++)
            {
                ModPackSummaryDto summary = packs[i];
                if (summary == null || !IsValidPackId(summary.packId)) continue;
                if (TryGetContainedPackDirectory(summary.packId, out string packDir) && Directory.Exists(packDir))
                {
                    RegisterExtractedPackHooks(summary, packDir, autoLoadSplatOnBridge: false);
                }
            }
            return packs;
        }

        public IReadOnlyList<ModPackSummaryDto> ListInstalledPacks()
        {
            if (_storage == null) return Array.Empty<ModPackSummaryDto>();
            ModPackStoreDto store = _storage.LoadModPackStore();
            return store?.packs ?? new List<ModPackSummaryDto>();
        }

        public bool TryGetPackDirectory(string packId, out string directoryPath)
        {
            return TryGetContainedPackDirectory(packId, out directoryPath) && Directory.Exists(directoryPath);
        }

        public bool TryGetRegisteredSplatRoomPath(string packId, out string splatFilePath)
        {
            splatFilePath = string.Empty;
            if (string.IsNullOrWhiteSpace(packId)) return false;
            return _registeredSplatRooms.TryGetValue(packId.Trim(), out splatFilePath) && File.Exists(splatFilePath);
        }

        /// <summary>
        /// Validates and imports a Creator Mod Pack from .miyukipack, .zip, or standalone pack.json.
        /// </summary>
        public bool ImportPack(
            string sourcePath,
            out ModPackSummaryDto summary,
            out string error,
            bool autoApplySplatRoom = true)
        {
            summary = null;
            error = string.Empty;

            if (_disposed)
            {
                error = "CreatorModPackService is disposed.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                error = "Mod pack path is empty.";
                return false;
            }
            if (!File.Exists(sourcePath))
            {
                error = $"Mod pack file not found: {sourcePath}";
                return false;
            }
            if (HasReparsePointInPath(sourcePath))
            {
                error = "Refused reparse point / symlink mod pack path.";
                return false;
            }

            string ext = Path.GetExtension(sourcePath);
            if (string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase))
            {
                return ImportStandaloneManifest(sourcePath, out summary, out error, autoApplySplatRoom);
            }
            if (string.Equals(ext, ".miyukipack", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
            {
                return ImportZipArchive(sourcePath, out summary, out error, autoApplySplatRoom);
            }

            error = $"Unsupported mod pack extension '{ext}'. Expected .miyukipack, .zip, or pack.json.";
            return false;
        }

        /// <summary>
        /// Activates an installed mod pack's assets live (voice preset, Gaussian Splat Room, lyrics).
        /// </summary>
        public bool ApplyPack(string packId, out string statusMessage)
        {
            statusMessage = string.Empty;
            if (!IsValidPackId(packId))
            {
                statusMessage = "Invalid packId.";
                return false;
            }

            IReadOnlyList<ModPackSummaryDto> packs = ListInstalledPacks();
            ModPackSummaryDto target = null;
            for (int i = 0; i < packs.Count; i++)
            {
                if (string.Equals(packs[i].packId, packId, StringComparison.OrdinalIgnoreCase))
                {
                    target = packs[i];
                    break;
                }
            }

            if (target == null)
            {
                statusMessage = $"Pack '{packId}' is not installed.";
                return false;
            }

            if (!TryGetContainedPackDirectory(target.packId, out string packDir) || !Directory.Exists(packDir))
            {
                statusMessage = $"Pack '{target.name}' is metadata-only on this device (import local files to apply).";
                return false;
            }

            var appliedParts = new List<string>(3);
            RegisterExtractedPackHooks(target, packDir, autoLoadSplatOnBridge: false);

            if (!string.IsNullOrWhiteSpace(target.voicePresetId) &&
                VoiceProsodyMapper.TryGetCustomVoicePreset(target.voicePresetId, out VoicePresetDescriptor voiceDesc))
            {
                if (_storage != null)
                {
                    DesktopSettingsDto ds = _storage.LoadDesktopSettings();
                    if (voiceDesc.Language == VoiceLanguage.Japanese) ds.japaneseVoicePreset = voiceDesc.PresetId;
                    else ds.englishVoicePreset = voiceDesc.PresetId;
                    ds.voiceLanguage = VoiceProsodyMapper.ToLanguageCode(voiceDesc.Language);
                    _storage.SaveDesktopSettings(ds);
                }
                appliedParts.Add($"Voice: {voiceDesc.DisplayName}");
            }

            if (_registeredSplatRooms.TryGetValue(target.packId, out string splatPath) && File.Exists(splatPath))
            {
                string splatErr = string.Empty;
                if (_bridge != null && _bridge.LoadGaussianSplatRoom(splatPath, out splatErr))
                {
                    if (_storage != null)
                    {
                        CompanionSettingsDto cs = _storage.LoadCompanionSettings();
                        cs.backdropPreset = "Gaussian Splat Room";
                        _storage.SaveCompanionSettings(cs);
                    }
                    appliedParts.Add($"Splat Room: {Path.GetFileName(splatPath)}");
                }
                else if (_bridge == null)
                {
                    appliedParts.Add($"Splat Ready: {Path.GetFileName(splatPath)}");
                }
                else
                {
                    statusMessage = $"Failed to load splat room: {splatErr}";
                    return false;
                }
            }

            if (_singingService != null)
            {
                string packSongId = $"pack_{target.packId}";
                if (_singingService.SelectSong(packSongId))
                {
                    appliedParts.Add($"Lyrics: {target.name}");
                }
            }

            statusMessage = appliedParts.Count > 0
                ? $"Applied {target.name} ({string.Join(", ", appliedParts)})"
                : $"Verified {target.name}";
            _eventBus?.Publish(new CreatorModPacksChangedEvent(packs.Count, target.packId, statusMessage));
            return true;
        }

        /// <summary>
        /// Uninstalls a mod pack, unregistering dynamic voice presets and deleting extracted files safely.
        /// </summary>
        public bool RemovePack(string packId)
        {
            if (!IsValidPackId(packId) || _storage == null) return false;

            ModPackStoreDto store = _storage.LoadModPackStore();
            var list = new List<ModPackSummaryDto>(store?.packs ?? new List<ModPackSummaryDto>());
            ModPackSummaryDto removed = null;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (string.Equals(list[i].packId, packId, StringComparison.OrdinalIgnoreCase))
                {
                    removed = list[i];
                    list.RemoveAt(i);
                }
            }
            if (removed == null) return false;

            string removedVoiceId = !string.IsNullOrWhiteSpace(removed.voicePresetId) ? removed.voicePresetId.Trim() : string.Empty;
            if (string.IsNullOrEmpty(removedVoiceId) && _registeredVoicePresetsByPack.TryGetValue(packId, out string trackedVoice))
            {
                removedVoiceId = trackedVoice;
            }

            bool removedVoiceWasActive = false;
            DesktopSettingsDto currentSettings = null;
            if (!string.IsNullOrEmpty(removedVoiceId))
            {
                currentSettings = _storage.LoadDesktopSettings();
                removedVoiceWasActive =
                    string.Equals(currentSettings.englishVoicePreset, removedVoiceId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(currentSettings.japaneseVoicePreset, removedVoiceId, StringComparison.OrdinalIgnoreCase);
            }

            if (!string.IsNullOrEmpty(removedVoiceId))
            {
                VoiceProsodyMapper.UnregisterCustomVoicePreset(removedVoiceId);
            }
            if (_registeredVoicePresetsByPack.TryGetValue(packId, out string regVoice))
            {
                VoiceProsodyMapper.UnregisterCustomVoicePreset(regVoice);
                _registeredVoicePresetsByPack.Remove(packId);
            }
            _registeredSplatRooms.Remove(packId);

            if (removedVoiceWasActive && currentSettings != null)
            {
                _storage.SaveDesktopSettings(currentSettings);
            }

            if (TryGetContainedPackDirectory(packId, out string packDir) &&
                Directory.Exists(packDir) &&
                !HasReparsePointInPath(packDir))
            {
                SafeExecution.TryBestEffort(() => Directory.Delete(packDir, recursive: true));
            }

            _storage.SaveModPackStore(new ModPackStoreDto { version = 1, packs = list });
            _eventBus?.Publish(new CreatorModPacksChangedEvent(list.Count, packId, $"Removed {removed.name}"));
            return true;
        }

        public static bool IsValidPackId(string packId)
        {
            return !string.IsNullOrEmpty(packId) && ValidPackIdRegex.IsMatch(packId);
        }

        public static bool HasReparsePointInPath(string path)
        {
            return ManagedPdfTextExtractor.HasReparsePointInPath(path);
        }

        private bool ImportZipArchive(string archivePath, out ModPackSummaryDto summary, out string error, bool autoApplySplatRoom)
        {
            summary = null;
            error = string.Empty;

            Directory.CreateDirectory(_modPacksRootDir);
            if (HasReparsePointInPath(_modPacksRootDir))
            {
                error = "Refused reparse point in mod_packs root directory.";
                return false;
            }

            string stagingDir = Path.Combine(_modPacksRootDir, "_staging_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(stagingDir);
                string stagingPrefix = EnsureTrailingSeparator(Path.GetFullPath(stagingDir));

                var extractedRelPaths = new List<string>();
                var seenRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long totalDecompressed = 0;

                using (var fs = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false))
                {
                    if (archive.Entries.Count == 0)
                    {
                        error = "Mod pack archive is empty.";
                        return false;
                    }
                    if (archive.Entries.Count > MaxEntries)
                    {
                        error = $"Mod pack contains {archive.Entries.Count} entries (max allowed: {MaxEntries}).";
                        return false;
                    }

                    var copyBuf = new byte[65536];
                    for (int i = 0; i < archive.Entries.Count; i++)
                    {
                        ZipArchiveEntry entry = archive.Entries[i];
                        string rawName = entry.FullName ?? string.Empty;
                        if (rawName.Length == 0 || rawName.IndexOf('\0') >= 0)
                        {
                            error = "Mod pack contains an invalid entry name.";
                            return false;
                        }

                        // Reject rooted paths, drive letters, and parent traversal tokens upfront
                        if (rawName.StartsWith("/", StringComparison.Ordinal) ||
                            rawName.StartsWith("\\", StringComparison.Ordinal) ||
                            rawName.Contains(":", StringComparison.Ordinal))
                        {
                            error = $"Zip-slip path rejected: '{rawName}'.";
                            return false;
                        }

                        string normalizedRel = rawName.Replace('\\', '/').TrimStart('/');
                        string[] segments = normalizedRel.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int s = 0; s < segments.Length; s++)
                        {
                            if (segments[s] == "." || segments[s] == "..")
                            {
                                error = $"Zip-slip traversal segment rejected: '{rawName}'.";
                                return false;
                            }
                        }

                        // Skip pure directory entries
                        if (rawName.EndsWith("/", StringComparison.Ordinal) || rawName.EndsWith("\\", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (!seenRelPaths.Add(normalizedRel))
                        {
                            error = $"Duplicate entry rejected in mod pack: '{rawName}'.";
                            return false;
                        }

                        string entryExt = Path.GetExtension(normalizedRel);
                        if (string.IsNullOrEmpty(entryExt) || !AllowedExtensions.Contains(entryExt))
                        {
                            error = $"Disallowed file extension '{entryExt}' in entry '{rawName}'.";
                            return false;
                        }

                        string destFull = Path.GetFullPath(Path.Combine(stagingDir, normalizedRel.Replace('/', Path.DirectorySeparatorChar)));
                        if (!destFull.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            error = $"Zip-slip canonical path escape rejected: '{rawName}'.";
                            return false;
                        }
                        if (HasReparsePointInPath(destFull))
                        {
                            error = $"Refused reparse point destination for '{rawName}'.";
                            return false;
                        }

                        if (entry.Length < 0 || entry.Length > MaxDecompressedBytes - totalDecompressed)
                        {
                            error = $"Mod pack exceeds maximum decompressed size of {MaxDecompressedBytes} bytes.";
                            return false;
                        }

                        string destDir = Path.GetDirectoryName(destFull);
                        if (!string.IsNullOrEmpty(destDir))
                        {
                            Directory.CreateDirectory(destDir);
                        }

                        using (Stream entryStream = entry.Open())
                        using (var outFs = new FileStream(destFull, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            int read;
                            while ((read = entryStream.Read(copyBuf, 0, copyBuf.Length)) > 0)
                            {
                                totalDecompressed += read;
                                if (totalDecompressed > MaxDecompressedBytes)
                                {
                                    error = $"Mod pack decompressed stream exceeded {MaxDecompressedBytes} bytes.";
                                    return false;
                                }
                                outFs.Write(copyBuf, 0, read);
                            }
                        }

                        if (string.Equals(entryExt, ".spz", StringComparison.OrdinalIgnoreCase) &&
                            !GaussianSplatParser.TryValidateSpzFile(destFull, out string spzErr))
                        {
                            error = $"Invalid .spz Gaussian splat entry '{rawName}': {spzErr}";
                            return false;
                        }
                        if ((string.Equals(entryExt, ".glb", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(entryExt, ".gltf", StringComparison.OrdinalIgnoreCase)) &&
                            !GaussianSplatParser.TryValidateAssetFileByExtension(destFull, entryExt, out string glbErr))
                        {
                            error = $"Invalid KHR_gaussian_splatting entry '{rawName}': {glbErr}";
                            return false;
                        }

                        extractedRelPaths.Add(normalizedRel);
                    }
                }

                if (extractedRelPaths.Count == 0)
                {
                    error = "Mod pack archive contains no extractable files.";
                    return false;
                }

                return FinalizeStagedPack(stagingDir, extractedRelPaths, Path.GetFileNameWithoutExtension(archivePath), out summary, out error, autoApplySplatRoom);
            }
            catch (InvalidDataException ex)
            {
                error = $"Corrupt zip archive: {ex.Message}";
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                error = $"Mod pack import I/O error: {ex.Message}";
                return false;
            }
            finally
            {
                if (Directory.Exists(stagingDir))
                {
                    SafeExecution.TryBestEffort(() => Directory.Delete(stagingDir, recursive: true));
                }
            }
        }

        private bool ImportStandaloneManifest(string manifestPath, out ModPackSummaryDto summary, out string error, bool autoApplySplatRoom)
        {
            summary = null;
            error = string.Empty;

            var fi = new FileInfo(manifestPath);
            if (fi.Length <= 0 || fi.Length > MaxManifestBytes)
            {
                error = "pack.json manifest is empty or exceeds 2 MB limit.";
                return false;
            }

            string jsonText = File.ReadAllText(manifestPath, Encoding.UTF8);
            if (!TryParseManifestJson(jsonText, out ModPackManifestDto manifest, out _, out error))
            {
                return false;
            }

            if (!IsValidPackId(manifest.packId))
            {
                error = $"Invalid packId '{manifest.packId}'. Must match ^[A-Za-z0-9_-]{{1,64}}$.";
                return false;
            }

            Directory.CreateDirectory(_modPacksRootDir);
            if (HasReparsePointInPath(_modPacksRootDir))
            {
                error = "Refused reparse point in mod_packs root directory.";
                return false;
            }
            string stagingDir = Path.Combine(_modPacksRootDir, "_staging_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(stagingDir);
                string stagingPrefix = EnsureTrailingSeparator(Path.GetFullPath(stagingDir));
                string sourceDir = Path.GetFullPath(Path.GetDirectoryName(manifestPath) ?? string.Empty);
                string sourcePrefix = EnsureTrailingSeparator(sourceDir);

                File.Copy(manifestPath, Path.Combine(stagingDir, "pack.json"), overwrite: true);
                var copiedRelPaths = new List<string> { "pack.json" };
                var seenRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "pack.json" };
                long totalBytes = fi.Length;

                var referenced = new List<string>();
                if (!string.IsNullOrWhiteSpace(manifest.voiceReferenceAudio)) referenced.Add(manifest.voiceReferenceAudio);
                if (!string.IsNullOrWhiteSpace(manifest.splatRoomFile)) referenced.Add(manifest.splatRoomFile);
                if (!string.IsNullOrWhiteSpace(manifest.avatarVrmFile)) referenced.Add(manifest.avatarVrmFile);
                if (manifest.danceFiles != null) referenced.AddRange(manifest.danceFiles);
                if (manifest.lyricFiles != null) referenced.AddRange(manifest.lyricFiles);

                for (int i = 0; i < referenced.Count; i++)
                {
                    if (copiedRelPaths.Count >= MaxEntries)
                    {
                        error = $"Manifest references exceed {MaxEntries} entries.";
                        return false;
                    }

                    string rel = referenced[i].Trim().Replace('\\', '/').TrimStart('/');
                    if (rel.Length == 0 || rel.Contains("..", StringComparison.Ordinal) || rel.Contains(":", StringComparison.Ordinal))
                    {
                        error = $"Invalid referenced asset path '{referenced[i]}'.";
                        return false;
                    }

                    if (!seenRelPaths.Add(rel))
                    {
                        continue; // Skip duplicate asset references and never overwrite pack.json
                    }

                    string assetExt = Path.GetExtension(rel);
                    if (string.IsNullOrEmpty(assetExt) || !AllowedExtensions.Contains(assetExt))
                    {
                        error = $"Disallowed referenced asset extension '{assetExt}'.";
                        return false;
                    }

                    string srcAsset = Path.GetFullPath(Path.Combine(sourceDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!srcAsset.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(srcAsset))
                    {
                        continue; // Optional asset not present beside standalone pack.json
                    }
                    if (HasReparsePointInPath(srcAsset))
                    {
                        error = $"Refused reparse point asset '{rel}'.";
                        return false;
                    }

                    var afi = new FileInfo(srcAsset);
                    totalBytes += afi.Length;
                    if (totalBytes > MaxDecompressedBytes)
                    {
                        error = $"Referenced assets exceed {MaxDecompressedBytes} byte limit.";
                        return false;
                    }

                    string dstAsset = Path.GetFullPath(Path.Combine(stagingDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!dstAsset.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase) || HasReparsePointInPath(dstAsset))
                    {
                        error = $"Invalid staged destination path for '{rel}'.";
                        return false;
                    }
                    string dstDir = Path.GetDirectoryName(dstAsset);
                    if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                    File.Copy(srcAsset, dstAsset, overwrite: true);
                    if (string.Equals(assetExt, ".spz", StringComparison.OrdinalIgnoreCase) &&
                        !GaussianSplatParser.TryValidateSpzFile(dstAsset, out string spzErr))
                    {
                        error = $"Invalid .spz Gaussian splat asset '{rel}': {spzErr}";
                        return false;
                    }
                    if ((string.Equals(assetExt, ".glb", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(assetExt, ".gltf", StringComparison.OrdinalIgnoreCase)) &&
                        !GaussianSplatParser.TryValidateAssetFileByExtension(dstAsset, assetExt, out string glbErr))
                    {
                        error = $"Invalid KHR_gaussian_splatting asset '{rel}': {glbErr}";
                        return false;
                    }
                    copiedRelPaths.Add(rel);
                }

                return FinalizeStagedPack(stagingDir, copiedRelPaths, manifest.packId, out summary, out error, autoApplySplatRoom);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                error = $"Failed to import standalone pack manifest: {ex.Message}";
                return false;
            }
            finally
            {
                if (Directory.Exists(stagingDir))
                {
                    SafeExecution.TryBestEffort(() => Directory.Delete(stagingDir, recursive: true));
                }
            }
        }

        private bool FinalizeStagedPack(
            string stagingDir,
            List<string> extractedRelPaths,
            string fallbackBaseName,
            out ModPackSummaryDto summary,
            out string error,
            bool autoApplySplatRoom)
        {
            summary = null;
            error = string.Empty;

            ModPackManifestDto manifest = null;
            bool kindExplicitlySet = false;
            string manifestFile = Path.Combine(stagingDir, "pack.json");
            if (File.Exists(manifestFile))
            {
                var manifestInfo = new FileInfo(manifestFile);
                if (manifestInfo.Length <= 0 || manifestInfo.Length > MaxManifestBytes)
                {
                    error = $"pack.json is empty or exceeds {MaxManifestBytes} byte limit.";
                    return false;
                }
                if (!TryParseManifestJson(File.ReadAllText(manifestFile, Encoding.UTF8), out manifest, out kindExplicitlySet, out error))
                {
                    return false;
                }
            }
            else
            {
                manifest = SynthesizeFallbackManifest(fallbackBaseName, extractedRelPaths);
            }

            if (!IsValidPackId(manifest.packId))
            {
                error = $"Invalid packId '{manifest.packId}'. Must match ^[A-Za-z0-9_-]{{1,64}}$.";
                return false;
            }

            if (!TryGetContainedPackDirectory(manifest.packId, out string finalPackDir))
            {
                error = $"Pack destination path rejected for '{manifest.packId}'.";
                return false;
            }

            string contentHash = ComputeDirectoryContentHash(stagingDir, extractedRelPaths);

            if (Directory.Exists(finalPackDir))
            {
                if (HasReparsePointInPath(finalPackDir))
                {
                    error = "Refused reparse point at destination pack directory.";
                    return false;
                }
                Directory.Delete(finalPackDir, recursive: true);
            }

            Directory.Move(stagingDir, finalPackDir);

            string resolvedKind = InferKindIfNeeded(manifest, kindExplicitlySet, extractedRelPaths);
            var rawSummary = new ModPackSummaryDto
            {
                packId = manifest.packId,
                name = string.IsNullOrWhiteSpace(manifest.name) ? manifest.packId : manifest.name,
                author = string.IsNullOrWhiteSpace(manifest.author) ? "Community Creator" : manifest.author,
                version = string.IsNullOrWhiteSpace(manifest.version) ? "1.0.0" : manifest.version,
                kind = resolvedKind,
                voicePresetId = manifest.voicePresetId ?? string.Empty,
                entryCount = Math.Clamp(extractedRelPaths.Count, 0, MaxEntries),
                contentHash = contentHash,
                installedAtMs = _clock.UtcNowMs
            };

            List<ModPackSummaryDto> sanitizedOne = CompanionBackupSerializer.SanitizeModPacks(new[] { rawSummary });
            if (sanitizedOne.Count == 0)
            {
                error = "Failed to sanitize mod pack summary.";
                return false;
            }
            summary = sanitizedOne[0];

            RegisterExtractedPackHooks(summary, finalPackDir, autoLoadSplatOnBridge: autoApplySplatRoom, parsedManifest: manifest);

            if (_storage != null)
            {
                string importedPackId = summary.packId;
                ModPackStoreDto store = _storage.LoadModPackStore();
                var list = new List<ModPackSummaryDto>(store?.packs ?? new List<ModPackSummaryDto>());
                list.RemoveAll(p => p != null && string.Equals(p.packId, importedPackId, StringComparison.OrdinalIgnoreCase));
                list.Insert(0, summary.Clone());
                List<ModPackSummaryDto> cleanList = CompanionBackupSerializer.SanitizeModPacks(list);
                _storage.SaveModPackStore(new ModPackStoreDto { version = 1, packs = cleanList });
                _eventBus?.Publish(new CreatorModPacksChangedEvent(cleanList.Count, summary.packId, $"Imported {summary.name}"));
            }
            else
            {
                _eventBus?.Publish(new CreatorModPacksChangedEvent(1, summary.packId, $"Imported {summary.name}"));
            }

            return true;
        }

        private void RegisterExtractedPackHooks(
            ModPackSummaryDto summary,
            string packDir,
            bool autoLoadSplatOnBridge,
            ModPackManifestDto parsedManifest = null)
        {
            ModPackManifestDto manifest = parsedManifest;
            if (manifest == null)
            {
                string manifestPath = Path.Combine(packDir, "pack.json");
                if (File.Exists(manifestPath) && !HasReparsePointInPath(manifestPath))
                {
                    var mfi = new FileInfo(manifestPath);
                    if (mfi.Length > 0 && mfi.Length <= MaxManifestBytes)
                    {
                        TryParseManifestJson(File.ReadAllText(manifestPath, Encoding.UTF8), out manifest, out _, out _);
                    }
                }
            }

            // 1. Register dynamic custom voice preset (never touching static VoiceProsodyMapper tables)
            string voiceId = !string.IsNullOrWhiteSpace(summary.voicePresetId)
                ? summary.voicePresetId.Trim()
                : (manifest?.voicePresetId?.Trim() ?? string.Empty);
            if (!string.IsNullOrEmpty(voiceId))
            {
                VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(manifest?.voiceLanguage);
                string displayName = !string.IsNullOrWhiteSpace(manifest?.voicePresetDisplayName)
                    ? manifest.voicePresetDisplayName.Trim()
                    : $"{summary.name} Voice";
                string refAudio = ResolvePackAssetPath(packDir, manifest?.voiceReferenceAudio, ".wav", ".ogg", ".mp3");

                var descriptor = new VoicePresetDescriptor(
                    presetId: voiceId,
                    displayName: displayName,
                    language: lang,
                    description: $"Creator Pack: {summary.name}",
                    referenceAudioPath: refAudio,
                    sourcePackId: summary.packId);

                if (VoiceProsodyMapper.RegisterCustomVoicePreset(descriptor))
                {
                    _registeredVoicePresetsByPack[summary.packId] = voiceId;
                }
            }

            // 2. Register Gaussian Splat room (.splat / .ply / .spz / .glb / .gltf)
            string splatPath = ResolvePackAssetPath(packDir, manifest?.splatRoomFile, ".splat", ".ply", ".spz", ".glb", ".gltf");
            if (!string.IsNullOrEmpty(splatPath) && File.Exists(splatPath))
            {
                _registeredSplatRooms[summary.packId] = splatPath;
                if (autoLoadSplatOnBridge && _bridge != null && _bridge.LoadGaussianSplatRoom(splatPath, out _))
                {
                    if (_storage != null)
                    {
                        CompanionSettingsDto cs = _storage.LoadCompanionSettings();
                        cs.backdropPreset = "Gaussian Splat Room";
                        _storage.SaveCompanionSettings(cs);
                    }
                }
            }

            // 3. Register karaoke lyrics (.lrc) if singing service is wired
            if (_singingService != null)
            {
                string lrcPath = ResolvePackAssetPath(packDir, manifest?.lyricFiles?.Count > 0 ? manifest.lyricFiles[0] : null, ".lrc");
                if (!string.IsNullOrEmpty(lrcPath) && File.Exists(lrcPath))
                {
                    _singingService.LoadCustomLyricOrTimelineFile(lrcPath, $"pack_{summary.packId}", summary.name);
                }
            }
        }

        private string ResolvePackAssetPath(string packDir, string manifestRelativeHint, params string[] extensions)
        {
            if (string.IsNullOrWhiteSpace(packDir) || !Directory.Exists(packDir) || HasReparsePointInPath(packDir))
            {
                return string.Empty;
            }
            string packPrefix = EnsureTrailingSeparator(Path.GetFullPath(packDir));
            if (!string.IsNullOrWhiteSpace(manifestRelativeHint))
            {
                string candidate = Path.GetFullPath(Path.Combine(packDir, manifestRelativeHint.Trim().Replace('/', Path.DirectorySeparatorChar)));
                if (candidate.StartsWith(packPrefix, StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(candidate) &&
                    !HasReparsePointInPath(candidate))
                {
                    return candidate;
                }
            }

            if (extensions == null || extensions.Length == 0) return string.Empty;
            string[] allFiles = Directory.GetFiles(packDir, "*", SearchOption.AllDirectories);
            Array.Sort(allFiles, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < allFiles.Length; i++)
            {
                if (HasReparsePointInPath(allFiles[i])) continue;
                string ext = Path.GetExtension(allFiles[i]);
                for (int e = 0; e < extensions.Length; e++)
                {
                    if (string.Equals(ext, extensions[e], StringComparison.OrdinalIgnoreCase))
                    {
                        return allFiles[i];
                    }
                }
            }
            return string.Empty;
        }

        private bool TryGetContainedPackDirectory(string packId, out string fullDir)
        {
            fullDir = string.Empty;
            if (!IsValidPackId(packId)) return false;

            string rootFull = Path.GetFullPath(_modPacksRootDir);
            string rootPrefix = EnsureTrailingSeparator(rootFull);
            string candidate = Path.GetFullPath(Path.Combine(rootFull, packId));
            if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            fullDir = candidate;
            return true;
        }

        private static bool TryParseManifestJson(
            string jsonText,
            out ModPackManifestDto manifest,
            out bool kindExplicitlySet,
            out string error)
        {
            manifest = null;
            kindExplicitlySet = false;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                error = "pack.json is empty.";
                return false;
            }
            if (!MiniJson.TryDeserialize(jsonText, out object rootObj, out string parseErr) ||
                rootObj is not Dictionary<string, object> root)
            {
                error = $"Invalid pack.json: {parseErr}";
                return false;
            }

            string rawKind = ReadStr(root, "kind", string.Empty);
            kindExplicitlySet = !string.IsNullOrWhiteSpace(rawKind) && ModPackKindHelper.ValidKinds.Contains(ModPackKindHelper.Normalize(rawKind));

            manifest = new ModPackManifestDto
            {
                packId = ReadStr(root, "packId"),
                name = ReadStr(root, "name"),
                author = ReadStr(root, "author"),
                version = ReadStr(root, "version", "1.0.0"),
                kind = ModPackKindHelper.Normalize(rawKind),
                description = ReadStr(root, "description"),
                voicePresetId = ReadStr(root, "voicePresetId"),
                voicePresetDisplayName = ReadStr(root, "voicePresetDisplayName"),
                voiceLanguage = ReadStr(root, "voiceLanguage", "en"),
                voiceReferenceAudio = ReadStr(root, "voiceReferenceAudio"),
                splatRoomFile = ReadStr(root, "splatRoomFile"),
                avatarVrmFile = ReadStr(root, "avatarVrmFile"),
                danceFiles = ReadStrList(root, "danceFiles"),
                lyricFiles = ReadStrList(root, "lyricFiles")
            };
            return true;
        }

        private static ModPackManifestDto SynthesizeFallbackManifest(string baseName, List<string> relPaths)
        {
            var sb = new StringBuilder(64);
            string raw = string.IsNullOrWhiteSpace(baseName) ? "creator_pack" : baseName;
            for (int i = 0; i < raw.Length && sb.Length < 64; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
                else if (c == ' ') sb.Append('_');
            }
            string safeId = sb.Length > 0 ? sb.ToString() : "creator_pack";
            return new ModPackManifestDto
            {
                packId = safeId,
                name = string.IsNullOrWhiteSpace(baseName) ? safeId : baseName,
                author = "Community Creator",
                version = "1.0.0",
                kind = InferKindFromFiles(relPaths)
            };
        }

        private static string InferKindIfNeeded(ModPackManifestDto manifest, bool kindExplicitlySet, List<string> relPaths)
        {
            if (manifest != null && kindExplicitlySet)
            {
                return ModPackKindHelper.Normalize(manifest.kind);
            }
            if (manifest != null && !string.IsNullOrWhiteSpace(manifest.voicePresetId))
            {
                bool hasOther = !string.IsNullOrWhiteSpace(manifest.splatRoomFile) ||
                                !string.IsNullOrWhiteSpace(manifest.avatarVrmFile) ||
                                (manifest.danceFiles != null && manifest.danceFiles.Count > 0) ||
                                (manifest.lyricFiles != null && manifest.lyricFiles.Count > 0);
                if (hasOther) return "Bundle";
                string inferredFromFiles = InferKindFromFiles(relPaths);
                return (inferredFromFiles == "Bundle" || inferredFromFiles == "VoicePack") ? "VoicePack" : "Bundle";
            }
            return InferKindFromFiles(relPaths);
        }

        private static string InferKindFromFiles(List<string> relPaths)
        {
            bool hasSplat = false, hasVoice = false, hasDance = false, hasAvatar = false;
            for (int i = 0; i < relPaths.Count; i++)
            {
                string ext = Path.GetExtension(relPaths[i]).ToLowerInvariant();
                if (ext == ".splat" || ext == ".ply" || ext == ".spz" || ext == ".glb" || ext == ".gltf") hasSplat = true;
                else if (ext == ".wav" || ext == ".ogg" || ext == ".mp3") hasVoice = true;
                else if (ext == ".vrma" || ext == ".vmd") hasDance = true;
                else if (ext == ".vrm") hasAvatar = true;
            }
            int count = (hasSplat ? 1 : 0) + (hasVoice ? 1 : 0) + (hasDance ? 1 : 0) + (hasAvatar ? 1 : 0);
            if (count == 1)
            {
                if (hasSplat) return "SplatRoom";
                if (hasVoice) return "VoicePack";
                if (hasDance) return "DancePack";
                if (hasAvatar) return "AvatarPack";
            }
            return "Bundle";
        }

        private static string ComputeDirectoryContentHash(string rootDir, List<string> relPaths)
        {
            var sorted = new List<string>(relPaths);
            sorted.Sort(StringComparer.OrdinalIgnoreCase);

            using var sha = SHA256.Create();
            using var ms = new MemoryStream();
            for (int i = 0; i < sorted.Count; i++)
            {
                byte[] pathBytes = Encoding.UTF8.GetBytes(sorted[i] + "\n");
                ms.Write(pathBytes, 0, pathBytes.Length);
                string full = Path.Combine(rootDir, sorted[i].Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(full))
                {
                    byte[] fileHash;
                    using (var innerSha = SHA256.Create())
                    using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        fileHash = innerSha.ComputeHash(fs);
                    }
                    ms.Write(fileHash, 0, fileHash.Length);
                }
            }
            byte[] finalHash = sha.ComputeHash(ms.ToArray());
            var sb = new StringBuilder(finalHash.Length * 2);
            for (int i = 0; i < finalHash.Length; i++) sb.Append(finalHash[i].ToString("x2"));
            return sb.ToString();
        }

        private static string EnsureTrailingSeparator(string path)
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        }

        private static string ReadStr(Dictionary<string, object> dict, string key, string fallback = "")
        {
            return dict.TryGetValue(key, out object v) && v != null ? v.ToString().Trim() : fallback;
        }

        private static List<string> ReadStrList(Dictionary<string, object> dict, string key)
        {
            var list = new List<string>();
            if (dict.TryGetValue(key, out object raw) && raw is List<object> arr)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i] != null)
                    {
                        string s = arr[i].ToString().Trim();
                        if (s.Length > 0) list.Add(s);
                    }
                }
            }
            return list;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var kvp in _registeredVoicePresetsByPack)
            {
                VoiceProsodyMapper.UnregisterCustomVoicePreset(kvp.Value);
            }
            _registeredVoicePresetsByPack.Clear();
            _registeredSplatRooms.Clear();
        }
    }
}
