using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Coordinates Desktop Wardrobe 2.0 &amp; Live Fabric Studio persistence (DPAPI),
    /// LAN sync state reconciliation, and device-local validated .glb modular accessory imports.
    /// Registered on CompanionContext (preserving DesktopCompanionApp's 15-module architecture contract).
    /// </summary>
    public sealed class WardrobeStudioService : IDisposable
    {
        public const string CustomLayersFolderName = "wardrobe_layers";

        private readonly ICompanionStorage _storage;
        private readonly MiyukiUnityBridge _bridge;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly string _layersDirectory;
        private readonly Dictionary<WardrobeLayerSlot, string> _customLayerPaths =
            new Dictionary<WardrobeLayerSlot, string>();

        private WardrobeStudioStateDto _currentState;
        private bool _hasPendingFabricFlush;
        private bool _disposed;

        public string LayersDirectory => _layersDirectory;
        public WardrobeStudioStateDto CurrentState => _currentState.Clone();

        public WardrobeStudioService(
            ICompanionStorage storage,
            MiyukiUnityBridge bridge,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            string storageRootOverride = null)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _bridge = bridge;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();

            string root = !string.IsNullOrWhiteSpace(storageRootOverride)
                ? storageRootOverride
                : _storage.StorageDirectory;
            _layersDirectory = Path.Combine(root, CustomLayersFolderName);

            _currentState = _storage.LoadWardrobeStudioState() ?? WardrobeStudioStateDto.CreateDefault();
            _eventBus?.Subscribe<WardrobeStudioStateUpdatedEvent>(HandleExternalWardrobeSync);
        }

        public void ApplyPersistedStateToBridge()
        {
            if (_disposed) return;
            _currentState = _storage.LoadWardrobeStudioState() ?? WardrobeStudioStateDto.CreateDefault();
            ApplyStateToBridgeInternal(_currentState, playShimmerFx: false);
        }

        public void SelectFabricPreset(string presetId, bool playShimmerFx = true)
        {
            if (_disposed) return;
            FabricStudioProfile preset = WardrobeStudioCatalog.CreatePresetProfile(presetId);
            ApplyCustomFabricProfile(preset, playShimmerFx);
        }

        /// <summary>
        /// Applies a live slider edit directly to the 3D avatar without triggering synchronous DPAPI disk I/O
        /// at 60 Hz; pair with <see cref="FlushPendingFabricProfile"/> after drag settles.
        /// </summary>
        public void PreviewCustomFabricProfile(FabricStudioProfile profile)
        {
            if (_disposed) return;
            FabricStudioProfile clean = WardrobeStudioCatalog.SanitizeProfile(profile);
            WriteFabricProfileToState(_currentState, clean);
            _hasPendingFabricFlush = true;
            _bridge?.SetFabricProfile(clean, playShimmerFx: false);
        }

        public void FlushPendingFabricProfile()
        {
            if (_disposed || !_hasPendingFabricFlush) return;
            _hasPendingFabricFlush = false;
            _currentState.updatedAtUtcMs = NowUtcMs();
            PersistAndPublish($"Fabric updated: {_currentState.fabricPresetId} ({_currentState.weaveMode})");
        }

        public void ApplyCustomFabricProfile(FabricStudioProfile profile, bool playShimmerFx = false)
        {
            if (_disposed) return;
            FabricStudioProfile clean = WardrobeStudioCatalog.SanitizeProfile(profile);
            WriteFabricProfileToState(_currentState, clean);
            _currentState.updatedAtUtcMs = NowUtcMs();
            _hasPendingFabricFlush = false;

            PersistAndPublish($"Fabric updated: {clean.presetId} ({clean.weaveMode})");
            _bridge?.SetFabricProfile(clean, playShimmerFx);
        }

        public void ResetFabricProfile(bool playShimmerFx = false)
        {
            if (_disposed) return;
            FabricStudioProfile def = FabricStudioProfile.CreateDefault();
            WriteFabricProfileToState(_currentState, def);
            _currentState.updatedAtUtcMs = NowUtcMs();
            _hasPendingFabricFlush = false;

            PersistAndPublish("Fabric reset to Honor Academy default.");
            _bridge?.ResetFabricProfile(playShimmerFx);
        }

        public bool SelectBuiltInLayer(WardrobeLayerSlot slot, BuiltInAccessoryId accessoryId, bool playShimmerFx = false)
        {
            if (_disposed) return false;
            BuiltInAccessoryId normalized = accessoryId == BuiltInAccessoryId.None
                ? BuiltInAccessoryId.None
                : WardrobeStudioCatalog.NormalizeAccessoryForSlot(slot, WardrobeStudioCatalog.ToAccessoryIdString(accessoryId));

            _customLayerPaths.Remove(slot);
            SetSlotIdOnState(_currentState, slot, WardrobeStudioCatalog.ToAccessoryIdString(normalized));
            _currentState.updatedAtUtcMs = NowUtcMs();

            PersistAndPublish($"{slot}: {normalized}");
            if (_bridge != null)
            {
                return _bridge.SetModularAccessory(
                    WardrobeStudioCatalog.ToLayerSlotString(slot),
                    WardrobeStudioCatalog.ToAccessoryIdString(normalized),
                    playShimmerFx);
            }
            return true;
        }

        public async Task<ModularAccessoryLoadResult> ImportCustomGlbLayerAsync(
            WardrobeLayerSlot slot,
            string sourceGlbPath,
            CancellationToken ct = default)
        {
            if (_disposed)
            {
                return ModularAccessoryLoadResult.Fail(slot, "WardrobeStudioService is disposed.");
            }

            // Read & validate once to eliminate TOCTOU and redundant 16 MB allocations
            ModularGlbValidationResult validation = ModularGlbValidator.ValidateFileAndReadBytes(sourceGlbPath, out byte[] validatedBytes);
            if (!validation.IsValid || validatedBytes == null)
            {
                return ModularAccessoryLoadResult.Fail(slot, validation.ErrorMessage);
            }

            string tempPath = null;
            try
            {
                Directory.CreateDirectory(_layersDirectory);
                string baseName = SanitizeFileStem(Path.GetFileNameWithoutExtension(validation.NormalizedPath));
                string destFileName = $"{slot.ToString().ToLowerInvariant()}_{baseName}.glb";
                string destPath = Path.Combine(_layersDirectory, destFileName);
                bool sameFile = string.Equals(Path.GetFullPath(validation.NormalizedPath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase);

                if (!sameFile)
                {
                    tempPath = Path.Combine(_layersDirectory, $".tmp_{Guid.NewGuid():N}.glb");
                    File.WriteAllBytes(tempPath, validatedBytes);
                }

                ct.ThrowIfCancellationRequested();

                // Load & validate in UniGLTF BEFORE committing destPath so failed loads never destroy an existing file
                ModularAccessoryLoadResult loadRes = _bridge?.WardrobeController != null
                    ? await _bridge.WardrobeController.ImportValidatedModularGlbBytesAsync(slot, destPath, validatedBytes, baseName, ct)
                    : ModularAccessoryLoadResult.Ok(slot, baseName);

                if (!loadRes.Success)
                {
                    return loadRes;
                }

                if (!sameFile && tempPath != null && File.Exists(tempPath))
                {
                    if (File.Exists(destPath)) File.Delete(destPath);
                    File.Move(tempPath, destPath);
                    tempPath = null;
                }

                _customLayerPaths[slot] = destPath;
                SetSlotIdOnState(_currentState, slot, "None");
                _currentState.updatedAtUtcMs = NowUtcMs();
                PersistAndPublish($"Equipped custom .glb on {slot}: {loadRes.DisplayName}");
                return loadRes;
            }
            catch (OperationCanceledException)
            {
                return ModularAccessoryLoadResult.Fail(slot, "Custom .glb import cancelled.");
            }
            catch (Exception ex)
            {
                return ModularAccessoryLoadResult.Fail(slot, $"Custom .glb import failed: {ex.Message}");
            }
            finally
            {
                if (!string.IsNullOrEmpty(tempPath) && File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public void ClearLayer(WardrobeLayerSlot slot)
        {
            if (_disposed) return;
            _customLayerPaths.Remove(slot);
            SetSlotIdOnState(_currentState, slot, "None");
            _currentState.updatedAtUtcMs = NowUtcMs();
            PersistAndPublish($"Cleared {slot} layer.");
            _bridge?.ClearModularAccessory(WardrobeStudioCatalog.ToLayerSlotString(slot));
        }

        public void SetDeskChairCollidersEnabled(bool enabled)
        {
            if (_disposed) return;
            _currentState.deskChairCollidersEnabled = enabled;
            _currentState.updatedAtUtcMs = NowUtcMs();
            PersistAndPublish($"Desk & Chair SpringBone Colliders: {(enabled ? "On" : "Off")}");
            _bridge?.SetDeskChairCollidersEnabled(enabled);
        }

        public string GetCustomLayerDisplayName(WardrobeLayerSlot slot)
        {
            if (_customLayerPaths.TryGetValue(slot, out string p) && !string.IsNullOrWhiteSpace(p))
            {
                return Path.GetFileNameWithoutExtension(p);
            }
            return string.Empty;
        }

        public void Dispose()
        {
            if (_disposed) return;
            FlushPendingFabricProfile();
            _disposed = true;
            _eventBus?.Unsubscribe<WardrobeStudioStateUpdatedEvent>(HandleExternalWardrobeSync);
        }

        private void HandleExternalWardrobeSync(WardrobeStudioStateUpdatedEvent evt)
        {
            if (_disposed || !evt.IsExternalSync || evt.State == null) return;
            _hasPendingFabricFlush = false;
            _currentState = CompanionBackupSerializer.SanitizeWardrobeStudioState(evt.State);
            ApplyStateToBridgeInternal(_currentState, playShimmerFx: false);
        }

        private void ApplyStateToBridgeInternal(WardrobeStudioStateDto state, bool playShimmerFx)
        {
            if (_bridge == null || state == null) return;

            _bridge.SetDeskChairCollidersEnabled(state.deskChairCollidersEnabled);
            ApplySyncedSlotToBridge(WardrobeLayerSlot.Eyewear, state.eyewearId);
            ApplySyncedSlotToBridge(WardrobeLayerSlot.Headwear, state.headwearId);
            ApplySyncedSlotToBridge(WardrobeLayerSlot.Neckwear, state.neckwearId);
            ApplySyncedSlotToBridge(WardrobeLayerSlot.Shoulders, state.shouldersId);

            FabricStudioProfile profile = state.ToFabricProfile();
            if (profile.IsNeutralDefault)
            {
                _bridge.ResetFabricProfile(playShimmerFx: false);
            }
            else
            {
                _bridge.SetFabricProfile(profile, playShimmerFx);
            }
        }

        private void ApplySyncedSlotToBridge(WardrobeLayerSlot slot, string syncedBuiltInId)
        {
            BuiltInAccessoryId parsed = WardrobeStudioCatalog.NormalizeAccessoryForSlot(slot, syncedBuiltInId);
            if (parsed == BuiltInAccessoryId.None && _customLayerPaths.ContainsKey(slot))
            {
                // Preserve device-local custom .glb when remote sync carries "None" (device-local paths do not sync)
                return;
            }
            if (parsed != BuiltInAccessoryId.None)
            {
                _customLayerPaths.Remove(slot);
            }
            _bridge.SetModularAccessory(
                WardrobeStudioCatalog.ToLayerSlotString(slot),
                WardrobeStudioCatalog.ToAccessoryIdString(parsed),
                playShimmerFx: false);
        }

        private void PersistAndPublish(string note)
        {
            _currentState = CompanionBackupSerializer.SanitizeWardrobeStudioState(_currentState);
            _storage.SaveWardrobeStudioState(_currentState);
            _eventBus?.Publish(new WardrobeStudioStateUpdatedEvent(_currentState.Clone(), note, isExternalSync: false));
        }

        private long NowUtcMs() => _clock != null ? _clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        private static void WriteFabricProfileToState(WardrobeStudioStateDto state, FabricStudioProfile clean)
        {
            state.fabricPresetId = clean.presetId;
            state.weaveMode = clean.weaveMode;
            state.primaryTintHex = clean.primaryTintHex;
            state.accentTintHex = clean.accentTintHex;
            state.roughness01 = clean.roughness01;
            state.sheen01 = clean.sheen01;
            state.metallicTrim01 = clean.metallicTrim01;
        }

        private static void SetSlotIdOnState(WardrobeStudioStateDto state, WardrobeLayerSlot slot, string id)
        {
            switch (slot)
            {
                case WardrobeLayerSlot.Eyewear: state.eyewearId = id; break;
                case WardrobeLayerSlot.Headwear: state.headwearId = id; break;
                case WardrobeLayerSlot.Neckwear: state.neckwearId = id; break;
                case WardrobeLayerSlot.Shoulders: state.shouldersId = id; break;
            }
        }

        private static string SanitizeFileStem(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "accessory";
            var chars = new char[Math.Min(raw.Length, 40)];
            int len = 0;
            for (int i = 0; i < raw.Length && len < chars.Length; i++)
            {
                char ch = raw[i];
                if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-')
                {
                    chars[len++] = ch;
                }
            }
            return len > 0 ? new string(chars, 0, len) : "accessory";
        }
    }
}
