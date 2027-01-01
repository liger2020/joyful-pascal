using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Owns the multi-character Roster Vault (CRUD, validated .vrm import, mixed-style clone helper),
    /// active solo switching, and Group Dance / Shared-Room Co-Presence orchestration.
    /// </summary>
    public sealed class CharacterRosterService : IDisposable
    {
        public const int MaxRosterCount = CompanionBackupSerializer.MaxRosterCharacters;
        private static readonly string[] PaletteColors = { "#60A5FA", "#F472B6", "#34D399", "#FBBF24", "#A78BFA" };
        private static readonly string[] CloneNames = { "Aria", "Sora", "Luna", "Kira", "Ren" };
        private static readonly string[] RealisticVoicePresets = { "aria_natural", "claire_studio", "elena_warm", "miyuki_warm", "miyuki_cool" };

        private readonly ICompanionStorage _storage;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly string _rosterVrmsDir;
        private readonly IAvatarRuntimeLoader _avatarLoader;
        private IMiyukiDanceAudioSource _audioSource;
        private MiyukiUnityBridge _bridge;
        private GroupDanceDirector _director;
        private CharacterRosterStoreDto _cache;
        private bool _disposed;

        public GroupDanceDirector Director => _director;
        public string ActiveCharacterId => EnsureLoaded().activeCharacterId;
        public IReadOnlyList<CharacterRosterEntryDto> Characters => EnsureLoaded().characters;
        public GroupDanceConfigDto GroupConfig => EnsureLoaded().groupConfig;
        public IReadOnlyList<GroupChatTurnDto> RecentGroupTurns => EnsureLoaded().recentGroupTurns;
        public bool IsGroupDanceActive => _director != null && _director.IsGroupDanceActive;
        public bool IsSharedRoomActive => _director != null && _director.IsSharedRoomHangoutActive;
        public int ActiveSquadCount => _director != null && (_director.IsGroupDanceActive || _director.IsSharedRoomHangoutActive)
            ? _director.ActiveDancerCount
            : (EnsureLoaded().groupConfig?.squadCount ?? 2);

        public CharacterRosterService(
            ICompanionStorage storage,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            string storageRoot = null,
            IAvatarRuntimeLoader avatarLoader = null,
            IMiyukiDanceAudioSource audioSource = null)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _avatarLoader = avatarLoader;
            _audioSource = audioSource;

            string rootDir = !string.IsNullOrWhiteSpace(storageRoot)
                ? storageRoot
                : (_storage as DesktopStateRepository)?.StorageDirectory ?? CompanionStoragePaths.GetDefaultStorageDirectory();
            _rosterVrmsDir = Path.Combine(rootDir, "roster_vrms");
        }

        public CharacterRosterStoreDto GetSnapshot() => EnsureLoaded().Clone();

        public CharacterRosterEntryDto GetCharacter(string characterId)
        {
            if (string.IsNullOrWhiteSpace(characterId)) return null;
            CharacterRosterStoreDto store = EnsureLoaded();
            for (int i = 0; i < store.characters.Count; i++)
            {
                if (string.Equals(store.characters[i].characterId, characterId.Trim(), StringComparison.OrdinalIgnoreCase))
                    return store.characters[i];
            }
            return null;
        }

        public void AttachGroupDirector(MiyukiUnityBridge bridge, IMiyukiDanceAudioSource audioSource = null)
        {
            if (audioSource != null) _audioSource = audioSource;
            if (bridge == null) return;
            _bridge = bridge;
            _bridge.ResolveReferences();

            GroupDanceDirector existing = _bridge.GetComponent<GroupDanceDirector>();
            if (existing == null) existing = _bridge.gameObject.AddComponent<GroupDanceDirector>();
            AttachExistingDirector(existing, _bridge.AvatarContext, _audioSource);
        }

        public void AttachExistingDirector(GroupDanceDirector director, MiyukiAvatarContext primaryCtx, IMiyukiDanceAudioSource audioSource = null)
        {
            if (audioSource != null) _audioSource = audioSource;
            if (_director != null && !ReferenceEquals(_director, director))
            {
                _director.OnGroupDanceStateChanged -= HandleDirectorStateChanged;
                _director.OnSharedRoomHangoutStateChanged -= HandleDirectorStateChanged;
            }
            _director = director;
            if (_director == null) return;
            _director.ConfigureReferences(primaryCtx, _audioSource, primaryCtx?.UrpSetup, VrmRuntimeAvatarLoader.LoadExternalVrmRootAsync);
            _director.OnGroupDanceStateChanged -= HandleDirectorStateChanged;
            _director.OnGroupDanceStateChanged += HandleDirectorStateChanged;
            _director.OnSharedRoomHangoutStateChanged -= HandleDirectorStateChanged;
            _director.OnSharedRoomHangoutStateChanged += HandleDirectorStateChanged;
        }

        public CharacterRosterEntryDto UpsertCharacter(CharacterRosterEntryDto entry)
        {
            if (entry == null) return null;
            CharacterRosterStoreDto store = EnsureLoaded().Clone();
            CharacterRosterEntryDto incoming = entry.Clone();
            if (string.IsNullOrWhiteSpace(incoming.characterId))
                incoming.characterId = "char_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            if (!string.IsNullOrWhiteSpace(incoming.vrmPath))
            {
                string trimmedVrm = incoming.vrmPath.Trim();
                if (trimmedVrm.Contains("..", StringComparison.Ordinal) ||
                    PathSecurityHelper.IsUncOrDevicePath(trimmedVrm) ||
                    (Path.IsPathRooted(trimmedVrm) && PathSecurityHelper.HasReparsePointInPath(trimmedVrm)))
                {
                    incoming.vrmPath = string.Empty;
                }
                else
                {
                    incoming.vrmPath = trimmedVrm;
                }
            }
            incoming.heightScale = Mathf.Clamp(incoming.heightScale > 0.01f ? incoming.heightScale : 1.0f, 0.65f, 1.45f);
            incoming.updatedAtMs = _clock.UtcNowMs;

            int idx = store.characters.FindIndex(c => string.Equals(c.characterId, incoming.characterId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) store.characters[idx] = incoming;
            else if (store.characters.Count < MaxRosterCount) store.characters.Add(incoming);
            else return null;

            PersistStore(store);
            return GetCharacter(incoming.characterId);
        }

        public bool RemoveCharacter(string characterId)
        {
            if (string.IsNullOrWhiteSpace(characterId)) return false;
            CharacterRosterStoreDto store = EnsureLoaded().Clone();
            int idx = store.characters.FindIndex(c => string.Equals(c.characterId, characterId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (idx < 0 || store.characters[idx].isDefault ||
                string.Equals(store.characters[idx].characterId, "miyuki_primary", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            CharacterRosterEntryDto removed = store.characters[idx];
            string removedId = removed.characterId;
            string removedVrmPath = removed.vrmPath;
            bool wasActive = string.Equals(store.activeCharacterId, removedId, StringComparison.OrdinalIgnoreCase);
            store.characters.RemoveAt(idx);
            store.groupConfig.rosterMemberIds.RemoveAll(id => string.Equals(id, removedId, StringComparison.OrdinalIgnoreCase));
            if (wasActive)
            {
                store.activeCharacterId = store.characters.Count > 0 ? store.characters[0].characterId : "miyuki_primary";
                if (!string.IsNullOrWhiteSpace(removedVrmPath) && _avatarLoader != null && _avatarLoader.IsCustomAvatarActive)
                {
                    _avatarLoader.ResetToDefaultAvatar();
                }
            }
            if (store.groupConfig.rosterMemberIds.Count > 0)
            {
                store.groupConfig.squadCount = Math.Clamp(Math.Max(2, store.groupConfig.squadCount), 2, 5);
            }

            PersistStore(store);
            TryDeleteOrphanedRosterVrm(removedVrmPath, store.characters);
            return true;
        }

        private void TryDeleteOrphanedRosterVrm(string vrmPath, List<CharacterRosterEntryDto> remaining)
        {
            if (string.IsNullOrWhiteSpace(vrmPath)) return;
            if (PathSecurityHelper.IsUncOrDevicePath(vrmPath) || vrmPath.Contains("..", StringComparison.Ordinal)) return;
            try
            {
                string fullCandidate = Path.GetFullPath(vrmPath);
                string fullRoot = Path.GetFullPath(_rosterVrmsDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) ||
                    PathSecurityHelper.HasReparsePointInPath(fullCandidate) ||
                    !File.Exists(fullCandidate))
                {
                    return;
                }
                for (int i = 0; i < remaining.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(remaining[i].vrmPath) &&
                        string.Equals(Path.GetFullPath(remaining[i].vrmPath), fullCandidate, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
                File.Delete(fullCandidate);
            }
            catch (IOException ex) { Debug.LogWarning($"[CharacterRosterService] Orphan VRM cleanup skipped: {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { Debug.LogWarning($"[CharacterRosterService] Orphan VRM cleanup denied: {ex.Message}"); }
        }

        public CharacterRosterEntryDto CycleCharacterStyle(string characterId)
        {
            CharacterRosterEntryDto existing = GetCharacter(characterId);
            if (existing == null) return null;
            CharacterRosterEntryDto copy = existing.Clone();
            copy.renderStyleMode = copy.renderStyleMode switch
            {
                "Auto" => "AnimeToon",
                "AnimeToon" => "SemiRealisticPBR",
                _ => "Auto"
            };
            CharacterRosterEntryDto updated = UpsertCharacter(copy);
            if (updated != null && string.Equals(updated.characterId, ActiveCharacterId, StringComparison.OrdinalIgnoreCase))
            {
                _bridge?.SetAvatarRenderStyle(updated.renderStyleMode);
            }
            return updated;
        }

        public CharacterRosterEntryDto AddMixedStyleClone(string displayName = null, string renderStyleMode = "SemiRealisticPBR")
        {
            CharacterRosterStoreDto store = EnsureLoaded().Clone();
            if (store.characters.Count >= MaxRosterCount) return null;

            int n = store.characters.Count;
            string name = !string.IsNullOrWhiteSpace(displayName)
                ? displayName.Trim()
                : $"{CloneNames[n % CloneNames.Length]} {(n >= CloneNames.Length ? (n + 1).ToString() : string.Empty)}".Trim();
            string style = string.Equals(renderStyleMode, "AnimeToon", StringComparison.OrdinalIgnoreCase)
                ? "AnimeToon"
                : (string.Equals(renderStyleMode, "Auto", StringComparison.OrdinalIgnoreCase) ? "Auto" : "SemiRealisticPBR");
            string preset = RealisticVoicePresets[n % RealisticVoicePresets.Length];
            string color = PaletteColors[n % PaletteColors.Length];
            string outfit = style == "SemiRealisticPBR" ? "CrystalIdol" : "CozyLounge";

            var clone = new CharacterRosterEntryDto
            {
                characterId = "clone_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                displayName = name,
                personaPrompt = $"Friendly companion {name} hanging out in the shared study room.",
                vrmPath = string.Empty,
                renderStyleMode = style,
                voiceLanguage = "en",
                voicePresetId = preset,
                accentColorHex = color,
                outfitId = outfit,
                heightScale = n % 2 == 0 ? 1.0f : 0.97f,
                isDefault = false,
                updatedAtMs = _clock.UtcNowMs
            };

            store.characters.Add(clone);
            if (store.groupConfig.rosterMemberIds.Count < 5) store.groupConfig.rosterMemberIds.Add(clone.characterId);
            PersistStore(store);
            return GetCharacter(clone.characterId);
        }

        public async Task<CharacterRosterEntryDto> ImportExternalVrmEntryAsync(
            string sourceFilePath,
            string displayName = null,
            string renderStyleMode = "Auto",
            CancellationToken ct = default)
        {
            VrmValidationResult validation = VrmModelValidator.ValidateFileAndReadBytes(sourceFilePath, out byte[] validatedBytes);
            if (!validation.IsValid || validatedBytes == null)
            {
                Debug.LogWarning($"[CharacterRosterService] Invalid .vrm import: {validation.ErrorMessage}");
                return null;
            }

            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(_rosterVrmsDir);
            string id = "vrm_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string safeBase = Path.GetFileNameWithoutExtension(sourceFilePath) ?? id;
            foreach (char invalid in Path.GetInvalidFileNameChars()) safeBase = safeBase.Replace(invalid, '_');
            string destPath = Path.GetFullPath(Path.Combine(_rosterVrmsDir, $"{id}_{safeBase}.vrm"));
            string fullRoot = Path.GetFullPath(_rosterVrmsDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) ||
                PathSecurityHelper.HasReparsePointInPath(destPath))
            {
                return null;
            }

            await Task.Run(() => AtomicFileHelper.WriteAllBytesAtomic(destPath, validatedBytes, writeThrough: false), ct);
            string resolvedName = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim() : safeBase;
            return UpsertCharacter(new CharacterRosterEntryDto
            {
                characterId = id,
                displayName = resolvedName,
                personaPrompt = $"Expressive companion {resolvedName} chatting and dancing alongside Miyuki.",
                vrmPath = destPath,
                renderStyleMode = renderStyleMode ?? "Auto",
                voiceLanguage = "en",
                voicePresetId = "aria_natural",
                accentColorHex = "#34D399",
                outfitId = "HonorUniform",
                heightScale = 1.0f,
                isDefault = false,
                updatedAtMs = _clock.UtcNowMs
            });
        }

        public async Task<bool> SetActiveSoloCompanionAsync(string characterId, CancellationToken ct = default)
        {
            CharacterRosterEntryDto entry = GetCharacter(characterId);
            if (entry == null) return false;

            if (_avatarLoader != null)
            {
                string candidateVrm = entry.vrmPath;
                bool hasSafeLocalVrm = !string.IsNullOrWhiteSpace(candidateVrm) &&
                    !candidateVrm.Contains("..", StringComparison.Ordinal) &&
                    !PathSecurityHelper.IsUncOrDevicePath(candidateVrm) &&
                    !PathSecurityHelper.HasReparsePointInPath(candidateVrm) &&
                    File.Exists(candidateVrm);
                if (hasSafeLocalVrm)
                {
                    AvatarLoadResult loadRes = await _avatarLoader.LoadCustomVrmAsync(candidateVrm, ct);
                    if (!loadRes.Success) return false;
                }
                else if (_avatarLoader.IsCustomAvatarActive)
                {
                    _avatarLoader.ResetToDefaultAvatar();
                }
            }

            CharacterRosterStoreDto store = EnsureLoaded().Clone();
            store.activeCharacterId = entry.characterId;
            PersistStore(store);
            _bridge?.SetAvatarRenderStyle(entry.renderStyleMode);
            return true;
        }

        public void UpdateGroupConfig(GroupDanceConfigDto config)
        {
            if (config == null) return;
            CharacterRosterStoreDto store = EnsureLoaded().Clone();
            store.groupConfig = config.Clone();
            PersistStore(store);
        }

        public void SetGroupBanterEnabled(bool enabled)
        {
            GroupDanceConfigDto cfg = EnsureLoaded().groupConfig.Clone();
            cfg.groupBanterEnabled = enabled;
            UpdateGroupConfig(cfg);
            PublishRoomStateChanged();
        }

        public void RecordGroupTurn(GroupChatTurnDto turn)
        {
            if (turn == null || string.IsNullOrWhiteSpace(turn.text)) return;
            CharacterRosterStoreDto store = EnsureLoaded().Clone();
            store.recentGroupTurns.Add(turn.Clone());
            if (store.recentGroupTurns.Count > CompanionBackupSerializer.MaxRecentGroupTurns)
            {
                store.recentGroupTurns.RemoveRange(0, store.recentGroupTurns.Count - CompanionBackupSerializer.MaxRecentGroupTurns);
            }
            PersistStore(store);
        }

        public List<GroupDancerSlot> BuildGroupSlots(int requestedCount)
        {
            CharacterRosterStoreDto store = EnsureLoaded();
            int count = Math.Clamp(requestedCount, 2, 5);
            var selected = new List<CharacterRosterEntryDto>(count);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (store.groupConfig?.rosterMemberIds != null)
            {
                for (int i = 0; i < store.groupConfig.rosterMemberIds.Count && selected.Count < count; i++)
                {
                    CharacterRosterEntryDto member = GetCharacter(store.groupConfig.rosterMemberIds[i]);
                    if (member != null && used.Add(member.characterId)) selected.Add(member);
                }
            }
            for (int i = 0; i < store.characters.Count && selected.Count < count; i++)
            {
                CharacterRosterEntryDto member = store.characters[i];
                if (member != null && used.Add(member.characterId)) selected.Add(member);
            }

            var slots = new List<GroupDancerSlot>(count);
            for (int i = 0; i < count; i++)
            {
                CharacterRosterEntryDto src = i < selected.Count ? selected[i] : (selected.Count > 0 ? selected[i % selected.Count] : null);
                slots.Add(new GroupDancerSlot
                {
                    SlotIndex = i,
                    AvatarId = src != null ? src.characterId : (i == 0 ? "miyuki_primary" : $"Backup_{i}"),
                    DisplayName = src != null ? src.displayName : (i == 0 ? "Shiba Miyuki" : $"Companion {i + 1}"),
                    RenderStyleMode = ParseRenderStyleMode(src?.renderStyleMode),
                    OutfitId = ParseOutfitId(src?.outfitId),
                    HeightScale = src != null ? Mathf.Clamp(src.heightScale, 0.65f, 1.45f) : 1.0f,
                    VrmPath = i == 0 ? string.Empty : (src?.vrmPath ?? string.Empty)
                });
            }
            return slots;
        }

        public async Task<bool> StartGroupDanceAsync(string routineId = null, CancellationToken ct = default)
        {
            if (_director == null) return false;
            CharacterRosterStoreDto store = EnsureLoaded();
            GroupDanceConfigDto cfg = store.groupConfig ?? new GroupDanceConfigDto();
            int count = Math.Clamp(cfg.squadCount, 2, 5);
            List<GroupDancerSlot> slots = BuildGroupSlots(count);
            var opts = new GroupDanceLaunchOptions
            {
                SquadCount = count,
                Formation = ParseFormation(cfg.formation, count),
                SyncPattern = ParseSyncPattern(cfg.syncPattern),
                CanonBeatLag = Mathf.Clamp(cfg.canonBeatLag, 0f, 2f),
                CameraMode = ParseCameraMode(cfg.cameraMode),
                StageMode = ParseStageMode(cfg.stageMode),
                RoutineId = string.IsNullOrWhiteSpace(routineId) ? MiyukiDanceController.CrystalIdolStepId : routineId
            }.Sanitize();

            bool ok = await _director.StartGroupDanceAsync(opts, slots, ct);
            if (ok && _audioSource != null)
            {
                if (_audioSource is IMiyukiBuiltInDanceSyncAudioSource syncAudio)
                {
                    syncAudio.SelectDanceTrackForRoutine(opts.RoutineId, autoPlay: true, startSeconds: 0f);
                }
                else
                {
                    _audioSource.EnsureDanceIdolTrackInPlaylist();
                    _audioSource.SelectDanceIdolTrack(autoPlay: true, startSeconds: 0f);
                }
            }
            PublishRoomStateChanged();
            return ok;
        }

        public void StopGroupDance()
        {
            _director?.StopGroupDance();
            (_audioSource as IMiyukiBuiltInDanceSyncAudioSource)?.ClearDanceTrackLoopOverride();
            PublishRoomStateChanged();
        }

        public async Task<bool> StartSharedRoomAsync(CancellationToken ct = default)
        {
            if (_director == null) return false;
            GroupDanceConfigDto cfg = EnsureLoaded().groupConfig ?? new GroupDanceConfigDto();
            int count = Math.Clamp(cfg.squadCount, 2, 3);
            var hangoutCfg = new GroupDanceConfig
            {
                SquadCount = count,
                Formation = count >= 3 ? GroupFormationPreset.Triangle : GroupFormationPreset.Duo,
                StageMode = DanceStageMode.CozyRoomOpenFloor,
                CameraMode = GroupCameraMode.WideFormation,
                Slots = BuildGroupSlots(count)
            };
            bool ok = await _director.StartSharedRoomHangoutAsync(hangoutCfg, ct);
            PublishRoomStateChanged();
            return ok;
        }

        public void StopSharedRoom()
        {
            _director?.StopSharedRoomHangout();
            PublishRoomStateChanged();
        }

        public static AvatarRenderStyleMode ParseRenderStyleMode(string raw)
        {
            if (string.Equals(raw, "AnimeToon", StringComparison.OrdinalIgnoreCase)) return AvatarRenderStyleMode.AnimeToon;
            if (string.Equals(raw, "SemiRealisticPBR", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(raw, "SemiRealisticPbr", StringComparison.OrdinalIgnoreCase)) return AvatarRenderStyleMode.SemiRealisticPbr;
            return AvatarRenderStyleMode.Auto;
        }

        public static MiyukiOutfitId ParseOutfitId(string raw) =>
            Enum.TryParse(raw, ignoreCase: true, out MiyukiOutfitId parsed) ? parsed : MiyukiOutfitId.HonorUniform;

        public static GroupFormationPreset ParseFormation(string raw, int squadCount)
        {
            if (Enum.TryParse(raw, ignoreCase: true, out GroupFormationPreset parsed)) return parsed;
            return squadCount >= 5 ? GroupFormationPreset.VShape : (squadCount >= 3 ? GroupFormationPreset.Triangle : GroupFormationPreset.Duo);
        }

        public static GroupSyncPattern ParseSyncPattern(string raw) =>
            Enum.TryParse(raw, ignoreCase: true, out GroupSyncPattern parsed) ? parsed : GroupSyncPattern.Unison;

        public static GroupCameraMode ParseCameraMode(string raw) =>
            Enum.TryParse(raw, ignoreCase: true, out GroupCameraMode parsed) ? parsed : GroupCameraMode.WideFormation;

        public static DanceStageMode ParseStageMode(string raw)
        {
            if (string.Equals(raw, "CozyRoomOpenFloor", StringComparison.OrdinalIgnoreCase))
                return DanceStageMode.CozyRoomOpenFloor;
            if (string.Equals(raw, "NightBalcony", StringComparison.OrdinalIgnoreCase))
                return DanceStageMode.NightBalcony;
            if (string.Equals(raw, "GaussianSplatRoom", StringComparison.OrdinalIgnoreCase))
                return DanceStageMode.GaussianSplatRoom;
            return DanceStageMode.CrystalHoloStage;
        }

        private CharacterRosterStoreDto EnsureLoaded() => _cache ??= _storage.LoadCharacterRosterStore();

        private void PersistStore(CharacterRosterStoreDto store)
        {
            _storage.SaveCharacterRosterStore(store);
            _cache = _storage.LoadCharacterRosterStore();
        }

        private void HandleDirectorStateChanged(bool _) => PublishRoomStateChanged();

        private void PublishRoomStateChanged()
        {
            string summary = IsGroupDanceActive
                ? $"Dancing ({ActiveSquadCount})"
                : (IsSharedRoomActive ? $"Shared Room ({ActiveSquadCount})" : "Solo");
            _eventBus?.Publish(new GroupRoomStateChangedEvent(IsGroupDanceActive, IsSharedRoomActive, ActiveSquadCount, summary));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_director != null)
            {
                _director.OnGroupDanceStateChanged -= HandleDirectorStateChanged;
                _director.OnSharedRoomHangoutStateChanged -= HandleDirectorStateChanged;
                _director.StopGroupDance();
                _director.StopSharedRoomHangout();
            }
        }
    }
}
