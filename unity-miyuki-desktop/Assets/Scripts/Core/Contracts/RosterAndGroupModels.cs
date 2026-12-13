using System;
using System.Collections.Generic;

namespace JoyfulPascal.Desktop.Storage
{
    [Serializable]
    public sealed class CharacterRosterEntryDto
    {
        public string characterId = string.Empty;
        public string displayName = string.Empty;
        public string personaPrompt = string.Empty;
        public string vrmPath = string.Empty;
        public string renderStyleMode = "Auto";
        public string voiceLanguage = "en";
        public string voicePresetId = "miyuki_graceful";
        public string accentColorHex = "#60A5FA";
        public string outfitId = "HonorUniform";
        public float heightScale = 1.0f;
        public bool isDefault;
        public long updatedAtMs;

        public CharacterRosterEntryDto Clone()
        {
            return new CharacterRosterEntryDto
            {
                characterId = characterId ?? string.Empty,
                displayName = displayName ?? string.Empty,
                personaPrompt = personaPrompt ?? string.Empty,
                vrmPath = vrmPath ?? string.Empty,
                renderStyleMode = renderStyleMode ?? "Auto",
                voiceLanguage = voiceLanguage ?? "en",
                voicePresetId = voicePresetId ?? "miyuki_graceful",
                accentColorHex = accentColorHex ?? "#60A5FA",
                outfitId = outfitId ?? "HonorUniform",
                heightScale = heightScale,
                isDefault = isDefault,
                updatedAtMs = updatedAtMs
            };
        }
    }

    [Serializable]
    public sealed class GroupDanceConfigDto
    {
        public int squadCount = 2;
        public string formation = "Duo";
        public string syncPattern = "Unison";
        public float canonBeatLag = 0.5f;
        public string cameraMode = "WideFormation";
        public string stageMode = "CrystalHoloStage";
        public bool groupBanterEnabled = true;
        public List<string> rosterMemberIds = new List<string>();

        public GroupDanceConfigDto Clone()
        {
            return new GroupDanceConfigDto
            {
                squadCount = squadCount,
                formation = formation ?? "Duo",
                syncPattern = syncPattern ?? "Unison",
                canonBeatLag = canonBeatLag,
                cameraMode = cameraMode ?? "WideFormation",
                stageMode = stageMode ?? "CrystalHoloStage",
                groupBanterEnabled = groupBanterEnabled,
                rosterMemberIds = rosterMemberIds != null ? new List<string>(rosterMemberIds) : new List<string>()
            };
        }
    }

    [Serializable]
    public sealed class GroupChatTurnDto
    {
        public string turnId = string.Empty;
        public string speakerId = string.Empty;
        public string speakerName = string.Empty;
        public string accentColorHex = "#60A5FA";
        public string text = string.Empty;
        public string emotion = "neutral";
        public string gesture = "Idle";
        public string voicePresetId = string.Empty;
        public bool isBanterReply;
        public long timestampMs;

        public GroupChatTurnDto Clone()
        {
            return new GroupChatTurnDto
            {
                turnId = turnId ?? string.Empty,
                speakerId = speakerId ?? string.Empty,
                speakerName = speakerName ?? string.Empty,
                accentColorHex = accentColorHex ?? "#60A5FA",
                text = text ?? string.Empty,
                emotion = emotion ?? "neutral",
                gesture = gesture ?? "Idle",
                voicePresetId = voicePresetId ?? string.Empty,
                isBanterReply = isBanterReply,
                timestampMs = timestampMs
            };
        }
    }

    [Serializable]
    public sealed class CharacterRosterStoreDto
    {
        public int version = 1;
        public string activeCharacterId = "miyuki_primary";
        public List<CharacterRosterEntryDto> characters = new List<CharacterRosterEntryDto>();
        public GroupDanceConfigDto groupConfig = new GroupDanceConfigDto();
        public List<GroupChatTurnDto> recentGroupTurns = new List<GroupChatTurnDto>();

        public CharacterRosterStoreDto Clone()
        {
            var copy = new CharacterRosterStoreDto
            {
                version = version,
                activeCharacterId = activeCharacterId ?? "miyuki_primary",
                groupConfig = groupConfig != null ? groupConfig.Clone() : new GroupDanceConfigDto()
            };
            if (characters != null)
            {
                for (int i = 0; i < characters.Count; i++)
                {
                    if (characters[i] != null) copy.characters.Add(characters[i].Clone());
                }
            }
            if (recentGroupTurns != null)
            {
                for (int i = 0; i < recentGroupTurns.Count; i++)
                {
                    if (recentGroupTurns[i] != null) copy.recentGroupTurns.Add(recentGroupTurns[i].Clone());
                }
            }
            return copy;
        }
    }

    public readonly struct CharacterRosterUpdatedEvent
    {
        public readonly string ActiveCharacterId;
        public readonly int CharacterCount;

        public CharacterRosterUpdatedEvent(string activeCharacterId, int characterCount)
        {
            ActiveCharacterId = activeCharacterId ?? string.Empty;
            CharacterCount = characterCount;
        }
    }

    public readonly struct GroupRoomStateChangedEvent
    {
        public readonly bool IsGroupDanceActive;
        public readonly bool IsGroupRoomActive;
        public readonly int ActiveSpeakerCount;
        public readonly string StatusSummary;

        public GroupRoomStateChangedEvent(bool isGroupDanceActive, bool isGroupRoomActive, int activeSpeakerCount, string statusSummary)
        {
            IsGroupDanceActive = isGroupDanceActive;
            IsGroupRoomActive = isGroupRoomActive;
            ActiveSpeakerCount = activeSpeakerCount;
            StatusSummary = statusSummary ?? string.Empty;
        }
    }

    public readonly struct GroupChatTurnAddedEvent
    {
        public readonly GroupChatTurnDto Turn;

        public GroupChatTurnAddedEvent(GroupChatTurnDto turn)
        {
            Turn = turn;
        }
    }
}
