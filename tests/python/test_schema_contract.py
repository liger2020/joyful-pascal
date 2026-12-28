"""
Contract tests for schemas/companion_dto_v2.schema.json verifying:
1. Draft 2020-12 schema validity.
2. Full Desktop v2 bundle, Android v2 bundle (desktopSettings=null, tokensPerSec=null),
   and LanSyncEnvelope validation.
3. Zero field/enum drift between C# (CompanionBackupSerializer.cs, DesktopModels.cs, LanSyncCrypto.cs),
   Kotlin (CompanionModels.kt, LanSyncCrypto.kt, DataRepository.kt), and the canonical JSON schema.
4. Negative tests confirming malformed, missing-required, extra-field, and invalid-enum payloads fail.
"""

from __future__ import annotations

import json
import re
from pathlib import Path
from typing import Any, Dict, Set

import jsonschema
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
SCHEMA_PATH = REPO_ROOT / "schemas" / "companion_dto_v2.schema.json"

CS_SERIALIZER_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Services" / "Storage" / "CompanionBackupSerializer.cs"
)
CS_MODELS_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Core" / "Contracts" / "DesktopModels.cs"
)
CS_LAN_CRYPTO_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Services" / "Sync" / "LanSyncCrypto.cs"
)
CS_BACKDROP_PATH = (
    REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "MiyukiBackdropController.cs"
)
CS_MOTION_DYNAMICS_PATH = (
    REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "MiyukiMotionDynamics.cs"
)
CS_STYLE_PROFILE_PATH = (
    REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "MiyukiAvatarStyleProfile.cs"
)
CS_WINDOW_TYPES_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Core" / "Contracts" / "DesktopWindowTypes.cs"
)
CS_VOICE_PROSODY_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Services" / "Voice" / "VoiceProsodyMapper.cs"
)
CS_LLM_PROVIDER_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Core" / "Contracts" / "ILlmProvider.cs"
)
CS_ROSTER_MODELS_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Core" / "Contracts" / "RosterAndGroupModels.cs"
)
CS_GROUP_MODELS_PATH = (
    REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "GroupDance" / "GroupDanceModels.cs"
)
CS_RAG_MODELS_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Core" / "Contracts" / "WatchAlongAndRagModels.cs"
)
CS_CREATIVE_MODELS_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Core" / "Contracts" / "CreativeStudioModels.cs"
)
CS_RELEASE30D_MODELS_PATH = (
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Core" / "Contracts" / "Release30DModels.cs"
)

KT_MODELS_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "data"
    / "CompanionModels.kt"
)
KT_ASSISTANT_MODELS_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "ai"
    / "PersonalAssistantAction.kt"
)
KT_REPO_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "data"
    / "DataRepository.kt"
)
KT_LAN_CRYPTO_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "sync"
    / "LanSyncCrypto.kt"
)
KT_WEBVIEW_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "ui"
    / "components"
    / "VrmWebViewViewport.kt"
)
KT_ROSTER_STORE_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "data"
    / "RosterStore.kt"
)
KT_CREATOR_PACK_STORE_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "data"
    / "CreatorPackStoreManager.kt"
)
KT_RAG_STORE_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "data"
    / "RagKnowledgeStoreManager.kt"
)
KT_PHOTO_STORE_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "data"
    / "PhotoDiaryStoreManager.kt"
)
CS_DESK_SLOT_HELPER_PATH = (
    REPO_ROOT
    / "packages-shared"
    / "com.joyfulpascal.miyuki.core"
    / "Runtime"
    / "Stages"
    / "DeskSlotHelper.cs"
)
CS_WARDROBE_TYPES_PATH = (
    REPO_ROOT
    / "packages-shared"
    / "com.joyfulpascal.miyuki.core"
    / "Runtime"
    / "WardrobeStudioTypes.cs"
)


def _load_schema() -> Dict[str, Any]:
    return json.loads(SCHEMA_PATH.read_text(encoding="utf-8"))


def _extract_brace_block(text: str, anchor: str) -> str:
    idx = text.find(anchor)
    assert idx >= 0, f"Could not find anchor: {anchor}"
    start = text.find("{", idx)
    assert start >= 0, f"No opening brace after: {anchor}"
    depth = 0
    for pos in range(start, len(text)):
        ch = text[pos]
        if ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                return text[start : pos + 1]
    raise AssertionError(f"Unbalanced braces for anchor: {anchor}")


def _extract_paren_block(text: str, anchor: str) -> str:
    idx = text.find(anchor)
    assert idx >= 0, f"Could not find anchor: {anchor}"
    start = text.find("(", idx)
    assert start >= 0, f"No opening paren after: {anchor}"
    depth = 0
    for pos in range(start, len(text)):
        ch = text[pos]
        if ch == "(":
            depth += 1
        elif ch == ")":
            depth -= 1
            if depth == 0:
                return text[start : pos + 1]
    raise AssertionError(f"Unbalanced parens for anchor: {anchor}" )


def _extract_cs_dict_keys(method_body: str, exclude: Set[str] | None = None) -> Set[str]:
    keys = set(re.findall(r'\{\s*"([A-Za-z0-9_]+)"\s*,', method_body))
    keys |= set(re.findall(r'root\["([A-Za-z0-9_]+)"\]\s*=', method_body))
    if exclude:
        keys -= exclude
    return keys


def _extract_cs_public_fields(class_body: str) -> Set[str]:
    return set(_extract_cs_public_field_types(class_body).keys())


def _extract_cs_public_field_types(class_body: str) -> Dict[str, str]:
    matches = re.findall(
        r"^\s*public\s+(?!const\b|static\b|class\b|sealed\b)([A-Za-z0-9_<>\[\]?]+)\s+([A-Za-z0-9_]+)\s*(?:=|;)",
        class_body,
        flags=re.MULTILINE,
    )
    return {name: typ for typ, name in matches}


def _extract_kt_data_class_fields(kt_text: str, class_name: str) -> Set[str]:
    return set(_extract_kt_data_class_field_types(kt_text, class_name).keys())


def _extract_kt_data_class_field_types(kt_text: str, class_name: str) -> Dict[str, str]:
    block = _extract_paren_block(kt_text, f"data class {class_name}(")
    matches = re.findall(
        r"^\s*(?:val|var)\s+([A-Za-z0-9_]+)\s*:\s*([A-Za-z0-9_<>\?]+)",
        block,
        flags=re.MULTILINE,
    )
    return {name: typ for name, typ in matches}


def _extract_enum_members(text: str, anchor: str) -> Set[str]:
    block = _extract_brace_block(text, anchor)
    members: Set[str] = set()
    for raw_line in block.splitlines():
        line = raw_line.strip().rstrip(",")
        if not line or line in ("{", "}") or line.startswith("//"):
            continue
        m = re.match(r"^([A-Za-z_][A-Za-z0-9_]*)\b", line)
        if m:
            members.add(m.group(1))
    return members


def _schema_allowed_types(prop_schema: Dict[str, Any], defs: Dict[str, Any]) -> Set[str]:
    if "type" in prop_schema:
        t = prop_schema["type"]
        return set(t) if isinstance(t, list) else {t}
    if "$ref" in prop_schema:
        ref_name = prop_schema["$ref"].split("/")[-1]
        return _schema_allowed_types(defs[ref_name], defs)
    if "oneOf" in prop_schema:
        allowed: Set[str] = set()
        for sub in prop_schema["oneOf"]:
            allowed |= _schema_allowed_types(sub, defs)
        return allowed
    raise AssertionError(f"Unsupported schema type spec: {prop_schema}")


def _cs_type_to_schema_types(cs_type: str) -> Set[str]:
    if cs_type == "string":
        return {"string"}
    if cs_type in ("int", "long"):
        return {"integer"}
    if cs_type in ("float", "double"):
        return {"number"}
    if cs_type == "bool":
        return {"boolean"}
    if cs_type.startswith("List<"):
        return {"array"}
    if cs_type.endswith("Dto"):
        return {"object"}
    raise AssertionError(f"Unmapped C# field type: {cs_type}")


def _kt_type_to_schema_types(kt_type: str) -> Set[str]:
    nullable = kt_type.endswith("?")
    base = kt_type[:-1] if nullable else kt_type
    if base in ("String", "MessageRole", "MemoryCategory"):
        out = {"string"}
    elif base in ("Int", "Long"):
        out = {"integer"}
    elif base in ("Float", "Double"):
        out = {"number"}
    elif base == "Boolean":
        out = {"boolean"}
    elif base.startswith("List<"):
        out = {"array"}
    elif base in (
        "BodyProportions",
        "CompanionSettings",
        "DesktopFocusBridge",
        "CharacterRosterStore",
        "CharacterRosterEntry",
        "GroupDanceConfig",
        "GroupChatTurn",
        "RagDocumentSummary",
        "PhotoDiaryEntrySummary",
        "ModPackSummary",
        "CompanionBondState",
        "FsrsCardState",
        "PhotoWallState",
        "WardrobeStudioState",
        "SocraticDebateState",
        "SocraticDebateTakeaway",
        "ScrapbookState",
        "ScrapbookChapter",
        "ChoreographyCoachState",
        "ChoreographyCoachRecord",
        "CrdtSyncMeta",
        "CrdtDomainWatermark",
        "CrdtTombstone",
    ):
        out = {"object"}
    else:
        raise AssertionError(f"Unmapped Kotlin field type: {kt_type}")
    if nullable:
        out.add("null")
    return out


def _make_valid_companion_settings() -> Dict[str, Any]:
    return {
        "characterName": "Miyuki",
        "systemPrompt": "You are Shiba Miyuki.",
        "temperature": 0.65,
        "topK": 20,
        "maxOutputTokens": 256,
        "ttsEnabled": True,
        "speechRate": 1.04,
        "speechPitch": 1.10,
        "outlineEnabled": True,
        "backgroundTheme": "magic-academy",
        "backdropPreset": "Cozy Study Desk",
        "environmentPreset": "Studio Dark",
        "workPeriod": "Auto",
        "weatherPreset": "Clear",
        "activeModelSource": "shiba_miyuki.vrm",
        "interactionLiveliness": "natural",
        "avatarRenderStyle": "Auto",
        "avatarSeatHeightOffset": 0.0,
        "avatarEyeLevelOffset": 0.0,
        "avatarTeacupGripOffset": 0.0,
        "roomRealismBlend": 0.25,
        "bodyProportions": {
            "bustSize": 0.0,
            "waistSlim": 0.0,
            "hipWidth": 0.0,
            "thighFull": 0.0,
        },
    }


def _make_valid_desktop_settings() -> Dict[str, Any]:
    return {
        "windowMode": "Overlay",
        "scale": 1.0,
        "windowX": 120,
        "windowY": 80,
        "cornerAnchor": "BottomRight",
        "fullscreenDndEnabled": True,
        "clickThroughLocked": False,
        "lmStudioUrl": "http://127.0.0.1:1234",
        "selectedModel": "google/gemma-4-e2b",
        "autoStartLmStudio": False,
        "preferredLmStudioModel": "google/gemma-4-e2b",
        "neuralTtsEnabled": True,
        "neuralTtsUrl": "http://127.0.0.1:5002/v1/audio/speech",
        "voiceLanguage": "en",
        "englishVoicePreset": "miyuki_graceful",
        "japaneseVoicePreset": "whitecul",
        "emotionProsodyEnabled": True,
        "autoManageVoiceEngines": True,
        "voiceVoxUrl": "http://127.0.0.1:50021",
        "idleAutonomyEnabled": True,
        "idleThoughtIntervalMinutes": 12,
        "pomodoroWorkMinutes": 25,
        "pomodoroShortBreakMinutes": 5,
        "pomodoroLongBreakMinutes": 15,
        "pomodoroCyclesBeforeLongBreak": 4,
        "launchOnStartup": False,
        "autoHideSpeechSeconds": 12,
        "musicVolume": 0.48,
        "musicShuffle": False,
        "musicLoopMode": "Playlist",
        "favoriteMusicTracks": ["proc_lofi_rhodes"],
        "ambientRainVolume": 0.0,
        "ambientSnowVolume": 0.0,
        "ambientChimesVolume": 0.0,
        "ambientNightVolume": 0.0,
        "totalFocusMinutes": 150,
        "totalFocusSessions": 6,
        "todayFocusMinutes": 25,
        "lastFocusDateIso": "2026-12-13",
        "hudZenMode": False,
        "keepsakeSnowflakeUnlocked": True,
        "activeOutfitId": "honor",
        "accessoryGlassesEnabled": False,
        "accessoryHeadphonesEnabled": False,
        "smartAutoAttireEnabled": False,
        "activeWardrobeSlotId": "",
        "llmBackend": "LmStudio",
        "ollamaUrl": "http://127.0.0.1:11434",
        "llamaCppUrl": "http://127.0.0.1:8080",
        "useDeepModelMode": False,
        "fastChatModel": "",
        "deepStudyModel": "",
        "whisperUrl": "http://127.0.0.1:8178",
        "pushToTalkEnabled": False,
        "quietCompanionReactionsEnabled": False,
        "memoryDistillationEnabled": True,
        "mcpCalendarIcsPath": "",
        "mcpGitRepoPath": "",
        "mcpStudyNotesDir": "",
        "dailyBriefingEnabled": False,
        "dailyBriefingMorningHour": 8,
        "dailyBriefingEveningHour": 20,
        "lastMorningBriefingDateIso": "",
        "lastEveningBriefingDateIso": "",
        "deskKeepsakeSlot": "CrystalSnowflake",
        "deskTeacupStyle": "PorcelainSnowflake",
        "deskWallArtPreset": "AcademyCrestArt",
        "deskWallArtCustomPath": "",
        "dailyFocusHistory": [
            {"dateIso": "2026-12-13", "focusMinutes": 25, "sessions": 1}
        ],
        "fullDuplexMicDevice": "",
        "fullDuplexBargeInMultiplier": 3.0,
        "fullDuplexBackChannelEnabled": True,
        "vramProfileMode": "Auto",
        "vramPromptPrefixCacheEnabled": True,
    }


def _make_full_desktop_bundle() -> Dict[str, Any]:
    return {
        "schemaVersion": 2,
        "exportedAtMs": 1765600000000,
        "settings": _make_valid_companion_settings(),
        "desktopSettings": _make_valid_desktop_settings(),
        "pinnedMemories": ["Prefer calm, concise replies."],
        "memoryBlocks": [
            {
                "id": "mem-1",
                "category": "Preferences",
                "content": "Prefer calm, concise replies.",
                "confidence": 1.0,
                "createdAtMs": 1765500000000,
                "updatedAtMs": 1765500000000,
                "sourceSessionId": "pinned",
                "isPinned": True,
            }
        ],
        "chatHistory": [
            {
                "id": "msg-1",
                "role": "ASSISTANT",
                "text": "Good day! Shall we begin our study session?",
                "emotion": "happy",
                "gesture": "Wave",
                "timestampMs": 1765500001000,
                "tokensPerSec": 42.5,
            }
        ],
        "todos": [
            {
                "id": "todo-1",
                "title": "Review linear algebra notes",
                "completed": False,
                "createdAtMs": 1765500002000,
            }
        ],
        "reminders": [
            {
                "id": "rem-1",
                "title": "Stretch break",
                "dueAtMs": 1765603600000,
                "repeatIntervalMinutes": 60,
                "enabled": True,
            }
        ],
        "storyArcs": [
            {
                "arcId": "winter_library",
                "currentChapterIndex": 1,
                "completedChapterIds": ["ch1"],
                "lastChapterDateIso": "2026-12-13",
                "unlockedFlags": ["tea_ceremony"],
            }
        ],
        "characterRoster": {
            "version": 1,
            "activeCharacterId": "miyuki_primary",
            "characters": [
                {
                    "characterId": "miyuki_primary",
                    "displayName": "Shiba Miyuki",
                    "personaPrompt": "Warm companion",
                    "vrmPath": "shiba_miyuki.vrm",
                    "renderStyleMode": "AnimeToon",
                    "voiceLanguage": "en",
                    "voicePresetId": "miyuki_graceful",
                    "accentColorHex": "#60A5FA",
                    "outfitId": "HonorUniform",
                    "heightScale": 1.0,
                    "isDefault": True,
                    "updatedAtMs": 1765500000000,
                }
            ],
            "groupConfig": {
                "squadCount": 2,
                "formation": "Duo",
                "syncPattern": "Unison",
                "canonBeatLag": 0.5,
                "cameraMode": "WideFormation",
                "stageMode": "CrystalHoloStage",
                "groupBanterEnabled": True,
                "rosterMemberIds": ["miyuki_primary"],
            },
            "recentGroupTurns": [
                {
                    "turnId": "t1",
                    "speakerId": "miyuki_primary",
                    "speakerName": "Shiba Miyuki",
                    "accentColorHex": "#60A5FA",
                    "text": "Ready for our group dance!",
                    "emotion": "happy",
                    "gesture": "Wave",
                    "voicePresetId": "miyuki_graceful",
                    "isBanterReply": False,
                    "timestampMs": 1765500005000,
                }
            ],
        },
        "ragDocuments": [
            {
                "docId": "rag_0123456789ab",
                "fileName": "quantum_notes.md",
                "contentHash": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                "sourceKind": "md",
                "chunkCount": 4,
                "indexedAtMs": 1765500004000,
            }
        ],
        "photoDiaryEntries": [
            {
                "entryId": "pd_desktop_001",
                "title": "Night Balcony Study Break",
                "caption": "Starry city skyline with warm fairy lights.",
                "mood": "relaxed",
                "stagePreset": "Night Balcony",
                "weather": "Shooting Stars",
                "characterNames": "Shiba Miyuki",
                "contentHash": "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210",
                "capturedAtMs": 1765500008000,
                "sourceDevice": "Desktop",
            }
        ],
        "creatorPacks": [
            {
                "packId": "miyuki_lantern_room_v1",
                "name": "Cozy Lantern Alcove",
                "author": "JoyfulPascal",
                "version": "1.0.0",
                "kind": "SplatRoom",
                "voicePresetId": "miyuki_lantern_voice",
                "entryCount": 4,
                "contentHash": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                "installedAtMs": 1765500010000,
            }
        ],
        "fsrsCards": [
            {
                "cardKey": "rag_0123456789ab_c0",
                "docId": "rag_0123456789ab",
                "stabilityDays": 3.173,
                "difficulty": 5.28,
                "reps": 1,
                "lapses": 0,
                "state": "Review",
                "lastReviewUtcMs": 1765500004000,
                "dueUtcMs": 1765774147200,
                "updatedAtUtcMs": 1765500004000,
            }
        ],
        "photoWallState": {
            "framedPhotoEntryId": "pd_desktop_001",
            "framedMemoryBlockId": "mem-1",
            "framedMemoryQuote": "Prefer calm, concise replies.",
            "activeKeepsakeSlot": "MilestoneLantern",
            "activeTeacupStyle": "AuroraGlaze",
            "unlockedKeepsakeIds": ["AcademyCrest", "CrystalSnowflake", "MilestoneLantern", "SakuraPrism", "StarlightOrrery"],
            "unlockedTeacupIds": ["AuroraGlaze", "MatchaCeramic", "MidnightGold", "PorcelainSnowflake", "SakuraBlush"],
            "seenMilestoneMemoryIds": ["mem-1"],
            "pendingOfferMemoryId": "",
            "recollectionCount": 2,
            "updatedAtUtcMs": 1765500015000,
        },
        "wardrobeStudioState": {
            "fabricPresetId": "MidnightVelvet",
            "weaveMode": "VelvetSheen",
            "primaryTintHex": "#343B66",
            "accentTintHex": "#B898E8",
            "roughness01": 0.84,
            "sheen01": 0.78,
            "metallicTrim01": 0.45,
            "eyewearId": "ScholarGlasses",
            "headwearId": "WinterBeret",
            "neckwearId": "SilkScarf",
            "shouldersId": "FrostCapelet",
            "deskChairCollidersEnabled": True,
            "updatedAtUtcMs": 1765500020000,
        },
        "socraticDebateState": {
            "activePartnerPresetId": "AnimeClassmate",
            "activePartnerCharacterId": "aria_co",
            "boardVisibleOnDesk": True,
            "completedDebatesCount": 2,
            "savedTakeaways": [
                {
                    "takeawayId": "debate_tk_001",
                    "topic": "On-Device Privacy vs Cloud Model Scale",
                    "proSummary": "Local quantized models keep study vaults private.",
                    "conSummary": "Cloud models cover larger general knowledge graphs.",
                    "synthesis": "Run personal study vaults locally and opt in selectively.",
                    "citations": ["[quantum_notes.md §1]"],
                    "sourceDocId": "rag_0123456789ab",
                    "fsrsCardKey": "rag_0123456789ab_c0",
                    "createdAtUtcMs": 1765500019000,
                    "updatedAtUtcMs": 1765500019500,
                    "deleted": False,
                }
            ],
            "updatedAtUtcMs": 1765500019500,
        },
        "scrapbookState": {
            "firstCompanionDayIso": "2026-10-01",
            "chapters": [
                {
                    "chapterId": "chap_001",
                    "title": "First Week Focus Breakthrough",
                    "summary": "Completed our opening focus streak together beside the study lamp.",
                    "stagePreset": "Cozy Study Desk",
                    "sourceMemoryIds": ["mem-1"],
                    "sourcePhotoEntryId": "pd_desktop_001",
                    "focusSummary": "4 sessions • 100m focused",
                    "episodeId": "anniv_first_week",
                    "approvedForEpisodes": True,
                    "deleted": False,
                    "createdAtUtcMs": 1765500021000,
                    "updatedAtUtcMs": 1765500022000,
                }
            ],
            "watchedAnniversaryEpisodeIds": ["anniv_first_week"],
            "redactedMemoryIds": ["mem_private_redacted"],
            "updatedAtUtcMs": 1765500022000,
        },
    }


def test_schema_is_valid_draft_2020_12() -> None:
    assert SCHEMA_PATH.exists(), f"Missing schema file: {SCHEMA_PATH}"
    schema = _load_schema()
    assert schema["$schema"] == "https://json-schema.org/draft/2020-12/schema"
    jsonschema.Draft202012Validator.check_schema(schema)


def test_valid_desktop_android_and_lan_envelope_samples() -> None:
    schema = _load_schema()
    validator = jsonschema.Draft202012Validator(schema)

    desktop_bundle = _make_full_desktop_bundle()
    assert len(desktop_bundle["settings"]) == 22
    assert len(desktop_bundle["desktopSettings"]) == 74
    validator.validate(desktop_bundle)

    android_bundle = {
        "schemaVersion": 2,
        "exportedAtMs": 1765600000000,
        "settings": {
            **_make_valid_companion_settings(),
            "weatherPreset": "CherryBlossoms",
            "backdropPreset": "Modern Loft",
        },
        "desktopSettings": None,
        "pinnedMemories": ["Loves matcha tea."],
        "memoryBlocks": [
            {
                "id": "mem-a1",
                "category": "Identity",
                "content": "Uses Pixel 10 Pro XL.",
                "confidence": 0.9,
                "createdAtMs": 1765500000000,
                "updatedAtMs": 1765500000000,
                "sourceSessionId": "session-a",
                "isPinned": False,
            }
        ],
        "chatHistory": [
            {
                "id": "msg-a1",
                "role": "USER",
                "text": "Hello Miyuki!",
                "emotion": "neutral",
                "gesture": "Idle",
                "timestampMs": 1765500001000,
                "isStreaming": False,
                "tokensPerSec": None,
            }
        ],
        "dailyFocusHistory": [
            {"dateIso": "2026-12-13", "focusMinutes": 50, "sessions": 2}
        ],
        "storyArcs": [
            {
                "arcId": "winter_library",
                "currentChapterIndex": 1,
                "completedChapterIds": ["ch1"],
                "lastChapterDateIso": "2026-12-13",
                "unlockedFlags": ["tea_ceremony"],
            }
        ],
        "characterRoster": None,
        "ragDocuments": [
            {
                "docId": "rag_abcdef123456",
                "fileName": "study_guide.pdf",
                "contentHash": "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789",
                "sourceKind": "pdf",
                "chunkCount": 6,
                "indexedAtMs": 1765500006000,
            }
        ],
        "photoDiaryEntries": [
            {
                "entryId": "pd_android_001",
                "title": "Balcony Snapshot",
                "caption": "Captured on Pixel 10 Pro XL.",
                "mood": "happy",
                "stagePreset": "Night Balcony",
                "weather": "Clear",
                "characterNames": "Shiba Miyuki",
                "contentHash": "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789",
                "capturedAtMs": 1765500009000,
                "sourceDevice": "Android",
            }
        ],
        "creatorPacks": [
            {
                "packId": "android_voice_pack_01",
                "name": "Starlight Soprano Pack",
                "author": "Miyuki Club",
                "version": "1.2.0",
                "kind": "VoicePack",
                "voicePresetId": "starlight_soprano",
                "entryCount": 2,
                "contentHash": "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210",
                "installedAtMs": 1765500012000,
            }
        ],
        "fsrsCards": [
            {
                "cardKey": "rag_abcdef123456_c0",
                "docId": "rag_abcdef123456",
                "stabilityDays": 1.18,
                "difficulty": 6.41,
                "reps": 1,
                "lapses": 0,
                "state": "Learning",
                "lastReviewUtcMs": 1765500006000,
                "dueUtcMs": 1765543206000,
                "updatedAtUtcMs": 1765500006000,
            }
        ],
        "photoWallState": {
            "framedPhotoEntryId": "pd_android_001",
            "framedMemoryBlockId": "",
            "framedMemoryQuote": "",
            "activeKeepsakeSlot": "CrystalSnowflake",
            "activeTeacupStyle": "PorcelainSnowflake",
            "unlockedKeepsakeIds": ["AcademyCrest", "CrystalSnowflake", "SakuraPrism", "StarlightOrrery"],
            "unlockedTeacupIds": ["MatchaCeramic", "MidnightGold", "PorcelainSnowflake", "SakuraBlush"],
            "seenMilestoneMemoryIds": [],
            "pendingOfferMemoryId": "",
            "recollectionCount": 0,
            "updatedAtUtcMs": 1765500012000,
        },
        "wardrobeStudioState": {
            "fabricPresetId": "HonorAcademy",
            "weaveMode": "Smooth",
            "primaryTintHex": "#FFFFFF",
            "accentTintHex": "#FFFFFF",
            "roughness01": 0.72,
            "sheen01": 0.0,
            "metallicTrim01": 0.0,
            "eyewearId": "None",
            "headwearId": "None",
            "neckwearId": "None",
            "shouldersId": "None",
            "deskChairCollidersEnabled": True,
            "updatedAtUtcMs": 1765500012000,
        },
        "socraticDebateState": {
            "activePartnerPresetId": "SemiRealProfessor",
            "activePartnerCharacterId": "",
            "boardVisibleOnDesk": True,
            "completedDebatesCount": 1,
            "savedTakeaways": [
                {
                    "takeawayId": "debate_tk_android_01",
                    "topic": "FSRS Spaced Repetition vs Intensive Cramming",
                    "proSummary": "Retrieving near the forgetting curve multiplies retention.",
                    "conSummary": "Short immersion builds an initial mental map quickly.",
                    "synthesis": "Map concepts briefly, then lock in with FSRS reviews.",
                    "citations": ["[Built-In §LearningScience]"],
                    "sourceDocId": "",
                    "fsrsCardKey": "debate_spaced_repetition_vs_cramming",
                    "createdAtUtcMs": 1765500013000,
                    "updatedAtUtcMs": 1765500013000,
                    "deleted": False,
                }
            ],
            "updatedAtUtcMs": 1765500013000,
        },
    }
    validator.validate(android_bundle)

    envelope_schema = {
        "$schema": schema["$schema"],
        "$defs": schema["$defs"],
        "$ref": "#/$defs/LanSyncEnvelope",
    }
    env_validator = jsonschema.Draft202012Validator(envelope_schema)
    sample_envelope = {
        "v": 2,
        "sessionId": "sync_session_01",
        "direction": "client_to_desktop",
        "nonce": "nonce_abc123",
        "timestampMs": 1765600000000,
        "ivB64": "AQIDBAUGBwgJCgsMDQ4PEA==",
        "ciphertextB64": "Y2lwaGVydGV4dA==",
        "macB64": "bWFjMzJieXRlc2Jhc2U2NA==",
    }
    env_validator.validate(sample_envelope)


def test_zero_field_drift_between_csharp_kotlin_and_schema() -> None:
    schema = _load_schema()
    defs = schema["$defs"]

    cs_ser = CS_SERIALIZER_PATH.read_text(encoding="utf-8")
    cs_models = CS_MODELS_PATH.read_text(encoding="utf-8")
    cs_lan = CS_LAN_CRYPTO_PATH.read_text(encoding="utf-8")
    cs_backdrop = CS_BACKDROP_PATH.read_text(encoding="utf-8")
    cs_motion = CS_MOTION_DYNAMICS_PATH.read_text(encoding="utf-8")
    cs_style = CS_STYLE_PROFILE_PATH.read_text(encoding="utf-8")
    cs_window = CS_WINDOW_TYPES_PATH.read_text(encoding="utf-8")
    cs_voice = CS_VOICE_PROSODY_PATH.read_text(encoding="utf-8")
    cs_llm = CS_LLM_PROVIDER_PATH.read_text(encoding="utf-8")
    cs_roster_models = CS_ROSTER_MODELS_PATH.read_text(encoding="utf-8")
    cs_group_models = CS_GROUP_MODELS_PATH.read_text(encoding="utf-8")
    cs_rag_models = CS_RAG_MODELS_PATH.read_text(encoding="utf-8")
    cs_creative_models = CS_CREATIVE_MODELS_PATH.read_text(encoding="utf-8")
    cs_release30d_models = CS_RELEASE30D_MODELS_PATH.read_text(encoding="utf-8")

    kt_models = KT_MODELS_PATH.read_text(encoding="utf-8")
    kt_assistant = KT_ASSISTANT_MODELS_PATH.read_text(encoding="utf-8")
    kt_repo = KT_REPO_PATH.read_text(encoding="utf-8")
    kt_lan = KT_LAN_CRYPTO_PATH.read_text(encoding="utf-8")
    kt_webview = KT_WEBVIEW_PATH.read_text(encoding="utf-8")
    kt_roster = KT_ROSTER_STORE_PATH.read_text(encoding="utf-8")
    kt_creator_packs = KT_CREATOR_PACK_STORE_PATH.read_text(encoding="utf-8")
    kt_rag_store = KT_RAG_STORE_PATH.read_text(encoding="utf-8")
    kt_photo_store = KT_PHOTO_STORE_PATH.read_text(encoding="utf-8")
    cs_desk_helper = CS_DESK_SLOT_HELPER_PATH.read_text(encoding="utf-8")
    cs_wardrobe_types = CS_WARDROBE_TYPES_PATH.read_text(encoding="utf-8")

    # 1. Top-level bundle fields (CompanionBackupSerializer + DesktopModels.cs + CompanionModels.kt)
    cs_export_keys = _extract_cs_dict_keys(_extract_brace_block(cs_ser, "public static string ExportJson("))
    cs_dto_bundle_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class CompanionBackupBundleDto"))
    kt_bundle_types = _extract_kt_data_class_field_types(kt_models, "CompanionSyncBundle")
    schema_top_keys = set(schema["properties"].keys())
    assert set(cs_dto_bundle_types.keys()) == cs_export_keys
    assert cs_export_keys <= schema_top_keys
    assert set(kt_bundle_types.keys()) <= schema_top_keys
    assert cs_export_keys | set(kt_bundle_types.keys()) == schema_top_keys

    # 2. CompanionSettings (24 fields), BodyProportions (4 fields), & AvatarCalibrationEntry (5 fields)
    cs_comp_block = _extract_brace_block(cs_ser, "private static Dictionary<string, object> SerializeCompanionSettings(")
    cs_body_keys = _extract_cs_dict_keys(_extract_brace_block(cs_comp_block, '"bodyProportions"'))
    cs_comp_keys = _extract_cs_dict_keys(cs_comp_block, exclude=cs_body_keys)
    cs_dto_comp_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class CompanionSettingsDto"))
    cs_dto_body_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class BodyProportionsDto"))
    cs_dto_calib_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class AvatarCalibrationEntryDto"))
    cs_calib_ser_keys = _extract_cs_dict_keys(_extract_brace_block(cs_ser, "private static List<object> SerializeAvatarCalibrations("))
    kt_comp_types = _extract_kt_data_class_field_types(kt_models, "CompanionSettings")
    kt_body_types = _extract_kt_data_class_field_types(kt_models, "BodyProportions")
    kt_calib_types = _extract_kt_data_class_field_types(kt_models, "AvatarCalibrationEntry")

    assert len(cs_comp_keys) == 24
    assert cs_comp_keys == set(cs_dto_comp_types.keys()) == set(defs["CompanionSettings"]["properties"].keys()) == set(kt_comp_types.keys())
    assert cs_body_keys == set(cs_dto_body_types.keys()) == set(defs["BodyProportions"]["properties"].keys()) == set(kt_body_types.keys())
    assert len(cs_body_keys) == 4
    assert cs_calib_ser_keys == set(cs_dto_calib_types.keys()) == set(defs["AvatarCalibrationEntry"]["properties"].keys()) == set(kt_calib_types.keys())
    assert len(cs_calib_ser_keys) == 5

    # 3. DesktopSettings (82 fields)
    cs_desktop_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static Dictionary<string, object> SerializeDesktopSettings(")
    )
    cs_dto_desktop_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class DesktopSettingsDto"))
    assert len(cs_desktop_keys) == 82
    assert cs_desktop_keys == set(cs_dto_desktop_types.keys()) == set(defs["DesktopSettings"]["properties"].keys())

    # 4. ChatMessage
    cs_chat_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeChatHistory(")
    )
    cs_dto_chat_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class ChatMessageDto"))
    kt_chat_types = _extract_kt_data_class_field_types(kt_models, "ChatMessage")
    schema_chat_keys = set(defs["ChatMessage"]["properties"].keys())
    assert cs_chat_keys == set(cs_dto_chat_types.keys())
    assert cs_chat_keys <= schema_chat_keys
    assert set(kt_chat_types.keys()) == schema_chat_keys
    assert schema_chat_keys - cs_chat_keys == {"isStreaming"}

    # 5. MemoryBlock
    cs_mem_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeMemoryBlocks(")
    )
    cs_dto_mem_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class MemoryBlockDto"))
    kt_mem_types = _extract_kt_data_class_field_types(kt_models, "MemoryBlock")
    assert cs_mem_keys == set(cs_dto_mem_types.keys()) == set(defs["MemoryBlock"]["properties"].keys()) == set(kt_mem_types.keys())

    # 6. DailyFocusBucket
    cs_focus_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeDailyFocusHistory(")
    )
    cs_dto_focus_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class DailyFocusBucketDto"))
    kt_focus_types = _extract_kt_data_class_field_types(kt_models, "DailyFocusBucket")
    assert cs_focus_keys == set(cs_dto_focus_types.keys()) == set(defs["DailyFocusBucket"]["properties"].keys()) == set(kt_focus_types.keys())

    # 7. StoryArcProgress (exported by both Desktop C# and Android Kotlin)
    cs_story_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeStoryArcProgress(")
    )
    cs_dto_story_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class StoryArcProgressDto"))
    kt_story_types = _extract_kt_data_class_field_types(kt_models, "StoryArcProgress")
    assert "storyArcs" in cs_export_keys, "Desktop ExportJson must include storyArcs for cross-platform sync parity."
    assert cs_story_ser_keys == set(cs_dto_story_types.keys()) == set(defs["StoryArcProgress"]["properties"].keys()) == set(kt_story_types.keys())

    # 8. TodoItem, CompanionReminder & QuickNoteItem
    cs_todo_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeTodos(")
    )
    cs_dto_todo_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class TodoItemDto"))
    cs_rem_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeReminders(")
    )
    cs_dto_rem_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class CompanionReminderDto"))
    kt_rem_types = _extract_kt_data_class_field_types(kt_assistant, "CompanionReminder")
    cs_note_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeQuickNotes(")
    )
    cs_dto_note_types = _extract_cs_public_field_types(_extract_brace_block(cs_models, "public sealed class QuickNoteDto"))
    kt_note_types = _extract_kt_data_class_field_types(kt_assistant, "QuickNoteItem")
    assert cs_todo_keys == set(cs_dto_todo_types.keys()) == set(defs["TodoItem"]["properties"].keys())
    assert cs_rem_keys == set(cs_dto_rem_types.keys()) == set(defs["CompanionReminder"]["properties"].keys()) == set(kt_rem_types.keys())
    assert cs_note_keys == set(cs_dto_note_types.keys()) == set(defs["QuickNoteItem"]["properties"].keys()) == set(kt_note_types.keys())

    # 9. LanSyncEnvelope (8 fields)
    cs_env_block = _extract_brace_block(cs_lan, "public sealed class LanSyncEnvelope")
    cs_env_keys = _extract_cs_dict_keys(cs_env_block)
    cs_dto_env_types = _extract_cs_public_field_types(cs_env_block)
    kt_env_types = _extract_kt_data_class_field_types(kt_lan, "LanSyncEnvelope")
    assert len(cs_env_keys) == 8
    assert cs_env_keys == set(cs_dto_env_types.keys()) == set(defs["LanSyncEnvelope"]["properties"].keys()) == set(kt_env_types.keys())

    # 9b. CharacterRosterEntry (12), GroupDanceConfig (8), GroupChatTurn (10), CharacterRosterStore (5)
    cs_dto_entry_types = _extract_cs_public_field_types(_extract_brace_block(cs_roster_models, "public sealed class CharacterRosterEntryDto"))
    cs_dto_group_types = _extract_cs_public_field_types(_extract_brace_block(cs_roster_models, "public sealed class GroupDanceConfigDto"))
    cs_dto_turn_types = _extract_cs_public_field_types(_extract_brace_block(cs_roster_models, "public sealed class GroupChatTurnDto"))
    cs_dto_roster_types = _extract_cs_public_field_types(_extract_brace_block(cs_roster_models, "public sealed class CharacterRosterStoreDto"))

    kt_entry_types = _extract_kt_data_class_field_types(kt_models, "CharacterRosterEntry")
    kt_group_types = _extract_kt_data_class_field_types(kt_models, "GroupDanceConfig")
    kt_turn_types = _extract_kt_data_class_field_types(kt_models, "GroupChatTurn")
    kt_roster_types = _extract_kt_data_class_field_types(kt_models, "CharacterRosterStore")

    assert len(cs_dto_entry_types) == 12
    assert set(cs_dto_entry_types.keys()) == set(defs["CharacterRosterEntry"]["properties"].keys()) == set(kt_entry_types.keys())
    assert len(cs_dto_group_types) == 8
    assert set(cs_dto_group_types.keys()) == set(defs["GroupDanceConfig"]["properties"].keys()) == set(kt_group_types.keys())
    assert len(cs_dto_turn_types) == 10
    assert set(cs_dto_turn_types.keys()) == set(defs["GroupChatTurn"]["properties"].keys()) == set(kt_turn_types.keys())
    assert len(cs_dto_roster_types) == 5
    assert set(cs_dto_roster_types.keys()) == set(defs["CharacterRosterStore"]["properties"].keys()) == set(kt_roster_types.keys())

    # 9c. RagDocumentSummary (6 fields)
    cs_rag_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeRagDocumentSummaries(")
    )
    cs_dto_rag_types = _extract_cs_public_field_types(_extract_brace_block(cs_rag_models, "public sealed class RagDocumentSummaryDto"))
    kt_rag_types = _extract_kt_data_class_field_types(kt_models, "RagDocumentSummary")
    assert len(cs_dto_rag_types) == 6
    assert cs_rag_ser_keys == set(cs_dto_rag_types.keys()) == set(defs["RagDocumentSummary"]["properties"].keys()) == set(kt_rag_types.keys())

    # 9d. PhotoDiaryEntrySummary (10 fields)
    cs_photo_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static List<object> SerializePhotoDiaryEntries(")
    )
    cs_dto_photo_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_creative_models, "public sealed class PhotoDiaryEntrySummaryDto")
    )
    kt_photo_types = _extract_kt_data_class_field_types(kt_models, "PhotoDiaryEntrySummary")
    assert len(cs_dto_photo_types) == 10
    assert (
        cs_photo_ser_keys
        == set(cs_dto_photo_types.keys())
        == set(defs["PhotoDiaryEntrySummary"]["properties"].keys())
        == set(kt_photo_types.keys())
    )

    # 9e. ModPackSummary (9 fields)
    cs_modpack_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static List<object> SerializeModPacks(")
    )
    cs_dto_modpack_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_release30d_models, "public sealed class ModPackSummaryDto")
    )
    kt_modpack_types = _extract_kt_data_class_field_types(kt_models, "ModPackSummary")
    assert len(cs_dto_modpack_types) == 9
    assert (
        cs_modpack_ser_keys
        == set(cs_dto_modpack_types.keys())
        == set(defs["ModPackSummary"]["properties"].keys())
        == set(kt_modpack_types.keys())
    )

    # 9f. CompanionBondState (10 fields)
    cs_bond_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeCompanionBondState(")
    )
    cs_dto_bond_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class CompanionBondStateDto")
    )
    kt_bond_types = _extract_kt_data_class_field_types(kt_models, "CompanionBondState")
    assert len(cs_dto_bond_types) == 10
    assert (
        cs_bond_ser_keys
        == set(cs_dto_bond_types.keys())
        == set(defs["CompanionBondState"]["properties"].keys())
        == set(kt_bond_types.keys())
    )

    # 9g. FsrsCardState (10 fields)
    cs_fsrs_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static List<object> SerializeFsrsCards(")
    )
    cs_dto_fsrs_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_rag_models, "public sealed class FsrsCardStateDto")
    )
    kt_fsrs_types = _extract_kt_data_class_field_types(kt_models, "FsrsCardState")
    assert len(cs_dto_fsrs_types) == 10
    assert (
        cs_fsrs_ser_keys
        == set(cs_dto_fsrs_types.keys())
        == set(defs["FsrsCardState"]["properties"].keys())
        == set(kt_fsrs_types.keys())
    )

    # 9h. PhotoWallState (11 fields — C4 Living Photo-Wall & Keepsakes)
    cs_pw_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializePhotoWallState(")
    )
    cs_dto_pw_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_creative_models, "public sealed class PhotoWallStateDto")
    )
    kt_pw_types = _extract_kt_data_class_field_types(kt_models, "PhotoWallState")
    assert len(cs_dto_pw_types) == 11
    assert (
        cs_pw_ser_keys
        == set(cs_dto_pw_types.keys())
        == set(defs["PhotoWallState"]["properties"].keys())
        == set(kt_pw_types.keys())
    )

    # 9i. WardrobeStudioState (13 fields — U1 Layered Modular glTF Wardrobe 2.0 & Live Fabric Studio)
    cs_ws_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeWardrobeStudioState(")
    )
    cs_dto_ws_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class WardrobeStudioStateDto")
    )
    kt_ws_types = _extract_kt_data_class_field_types(kt_models, "WardrobeStudioState")
    assert len(cs_dto_ws_types) == 13
    assert (
        cs_ws_ser_keys
        == set(cs_dto_ws_types.keys())
        == set(defs["WardrobeStudioState"]["properties"].keys())
        == set(kt_ws_types.keys())
    )

    # 9j. SocraticDebateState (6 fields) & SocraticDebateTakeaway (11 fields — C1 Socratic Chalkboard Debate Team)
    cs_sd_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeSocraticDebateState(")
    )
    cs_dto_sd_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class SocraticDebateStateDto")
    )
    kt_sd_types = _extract_kt_data_class_field_types(kt_models, "SocraticDebateState")
    assert len(cs_dto_sd_types) == 6
    assert (
        cs_sd_ser_keys
        == set(cs_dto_sd_types.keys())
        == set(defs["SocraticDebateState"]["properties"].keys())
        == set(kt_sd_types.keys())
    )

    cs_sdt_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeSocraticDebateTakeaway(")
    )
    cs_dto_sdt_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class SocraticDebateTakeawayDto")
    )
    kt_sdt_types = _extract_kt_data_class_field_types(kt_models, "SocraticDebateTakeaway")
    assert len(cs_dto_sdt_types) == 11
    assert (
        cs_sdt_ser_keys
        == set(cs_dto_sdt_types.keys())
        == set(defs["SocraticDebateTakeaway"]["properties"].keys())
        == set(kt_sdt_types.keys())
    )

    # 9k. ScrapbookState (5 fields) & ScrapbookChapter (12 fields — C8 Living Memory Scrapbook & Anniversary Episodes)
    cs_sb_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeScrapbookState(")
    )
    cs_dto_sb_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class ScrapbookStateDto")
    )
    kt_sb_types = _extract_kt_data_class_field_types(kt_models, "ScrapbookState")
    assert len(cs_dto_sb_types) == 5
    assert (
        cs_sb_ser_keys
        == set(cs_dto_sb_types.keys())
        == set(defs["ScrapbookState"]["properties"].keys())
        == set(kt_sb_types.keys())
    )

    cs_sbc_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeScrapbookChapter(")
    )
    cs_dto_sbc_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class ScrapbookChapterDto")
    )
    kt_sbc_types = _extract_kt_data_class_field_types(kt_models, "ScrapbookChapter")
    assert len(cs_dto_sbc_types) == 12
    assert (
        cs_sbc_ser_keys
        == set(cs_dto_sbc_types.keys())
        == set(defs["ScrapbookChapter"]["properties"].keys())
        == set(kt_sbc_types.keys())
    )

    # 9l. ChoreographyCoachState (5 fields) & ChoreographyCoachRecord (8 fields — C7 Live Webcam Choreography Coach)
    cs_cc_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeChoreographyCoachState(")
    )
    cs_dto_cc_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class ChoreographyCoachStateDto")
    )
    kt_cc_types = _extract_kt_data_class_field_types(kt_models, "ChoreographyCoachState")
    assert len(cs_dto_cc_types) == 5
    assert (
        cs_cc_ser_keys
        == set(cs_dto_cc_types.keys())
        == set(defs["ChoreographyCoachState"]["properties"].keys())
        == set(kt_cc_types.keys())
    )

    cs_ccr_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeChoreographyCoachRecord(")
    )
    cs_dto_ccr_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class ChoreographyCoachRecordDto")
    )
    kt_ccr_types = _extract_kt_data_class_field_types(kt_models, "ChoreographyCoachRecord")
    assert len(cs_dto_ccr_types) == 8
    assert (
        cs_ccr_ser_keys
        == set(cs_dto_ccr_types.keys())
        == set(defs["ChoreographyCoachRecord"]["properties"].keys())
        == set(kt_ccr_types.keys())
    )

    # 9m. CrdtSyncMeta (4 fields), CrdtDomainWatermark (2 fields), CrdtTombstone (3 fields — U18 LAN CRDT Mesh)
    cs_crdt_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeCrdtSyncMeta(")
    )
    cs_dto_crdt_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class CrdtSyncMetaDto")
    )
    kt_crdt_types = _extract_kt_data_class_field_types(kt_models, "CrdtSyncMeta")
    assert len(cs_dto_crdt_types) == 4
    assert (
        cs_crdt_ser_keys
        == set(cs_dto_crdt_types.keys())
        == set(defs["CrdtSyncMeta"]["properties"].keys())
        == set(kt_crdt_types.keys())
    )

    cs_crdt_wm_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeCrdtDomainWatermark(")
    )
    cs_dto_crdt_wm_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class CrdtDomainWatermarkDto")
    )
    kt_crdt_wm_types = _extract_kt_data_class_field_types(kt_models, "CrdtDomainWatermark")
    assert len(cs_dto_crdt_wm_types) == 2
    assert (
        cs_crdt_wm_ser_keys
        == set(cs_dto_crdt_wm_types.keys())
        == set(defs["CrdtDomainWatermark"]["properties"].keys())
        == set(kt_crdt_wm_types.keys())
    )

    cs_crdt_tomb_ser_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "public static Dictionary<string, object> SerializeCrdtTombstone(")
    )
    cs_dto_crdt_tomb_types = _extract_cs_public_field_types(
        _extract_brace_block(cs_models, "public sealed class CrdtTombstoneDto")
    )
    kt_crdt_tomb_types = _extract_kt_data_class_field_types(kt_models, "CrdtTombstone")
    assert len(cs_dto_crdt_tomb_types) == 3
    assert (
        cs_crdt_tomb_ser_keys
        == set(cs_dto_crdt_tomb_types.keys())
        == set(defs["CrdtTombstone"]["properties"].keys())
        == set(kt_crdt_tomb_types.keys())
    )

    # 10. Type & Nullability compatibility across C#, Kotlin, and Schema
    type_checks = [
        (schema["properties"], cs_dto_bundle_types, kt_bundle_types),
        (defs["CompanionSettings"]["properties"], cs_dto_comp_types, kt_comp_types),
        (defs["BodyProportions"]["properties"], cs_dto_body_types, kt_body_types),
        (defs["AvatarCalibrationEntry"]["properties"], cs_dto_calib_types, kt_calib_types),
        (defs["DesktopSettings"]["properties"], cs_dto_desktop_types, None),
        (defs["ChatMessage"]["properties"], cs_dto_chat_types, kt_chat_types),
        (defs["MemoryBlock"]["properties"], cs_dto_mem_types, kt_mem_types),
        (defs["DailyFocusBucket"]["properties"], cs_dto_focus_types, kt_focus_types),
        (defs["StoryArcProgress"]["properties"], cs_dto_story_types, kt_story_types),
        (defs["TodoItem"]["properties"], cs_dto_todo_types, None),
        (defs["CompanionReminder"]["properties"], cs_dto_rem_types, kt_rem_types),
        (defs["QuickNoteItem"]["properties"], cs_dto_note_types, kt_note_types),
        (defs["LanSyncEnvelope"]["properties"], cs_dto_env_types, kt_env_types),
        (defs["CharacterRosterEntry"]["properties"], cs_dto_entry_types, kt_entry_types),
        (defs["GroupDanceConfig"]["properties"], cs_dto_group_types, kt_group_types),
        (defs["GroupChatTurn"]["properties"], cs_dto_turn_types, kt_turn_types),
        (defs["CharacterRosterStore"]["properties"], cs_dto_roster_types, kt_roster_types),
        (defs["RagDocumentSummary"]["properties"], cs_dto_rag_types, kt_rag_types),
        (defs["PhotoDiaryEntrySummary"]["properties"], cs_dto_photo_types, kt_photo_types),
        (defs["ModPackSummary"]["properties"], cs_dto_modpack_types, kt_modpack_types),
        (defs["CompanionBondState"]["properties"], cs_dto_bond_types, kt_bond_types),
        (defs["FsrsCardState"]["properties"], cs_dto_fsrs_types, kt_fsrs_types),
        (defs["PhotoWallState"]["properties"], cs_dto_pw_types, kt_pw_types),
        (defs["WardrobeStudioState"]["properties"], cs_dto_ws_types, kt_ws_types),
        (defs["SocraticDebateState"]["properties"], cs_dto_sd_types, kt_sd_types),
        (defs["SocraticDebateTakeaway"]["properties"], cs_dto_sdt_types, kt_sdt_types),
        (defs["ScrapbookState"]["properties"], cs_dto_sb_types, kt_sb_types),
        (defs["ScrapbookChapter"]["properties"], cs_dto_sbc_types, kt_sbc_types),
        (defs["ChoreographyCoachState"]["properties"], cs_dto_cc_types, kt_cc_types),
        (defs["ChoreographyCoachRecord"]["properties"], cs_dto_ccr_types, kt_ccr_types),
        (defs["CrdtSyncMeta"]["properties"], cs_dto_crdt_types, kt_crdt_types),
        (defs["CrdtDomainWatermark"]["properties"], cs_dto_crdt_wm_types, kt_crdt_wm_types),
        (defs["CrdtTombstone"]["properties"], cs_dto_crdt_tomb_types, kt_crdt_tomb_types),
    ]
    for schema_props, cs_fields, kt_fields in type_checks:
        for prop_name, prop_schema in schema_props.items():
            allowed = _schema_allowed_types(prop_schema, defs)
            if prop_name in cs_fields:
                cs_t = _cs_type_to_schema_types(cs_fields[prop_name])
                assert cs_t <= allowed, f"C# field {prop_name} ({cs_fields[prop_name]} -> {cs_t}) incompatible with schema {allowed}"
            if kt_fields is not None and prop_name in kt_fields:
                kt_t = _kt_type_to_schema_types(kt_fields[prop_name])
                assert kt_t <= allowed, f"Kotlin field {prop_name} ({kt_fields[prop_name]} -> {kt_t}) incompatible with schema {allowed}"

    # Verify nullable fields explicitly match schema nullability
    assert kt_bundle_types["desktopSettings"].endswith("?")
    assert "null" in _schema_allowed_types(schema["properties"]["desktopSettings"], defs)
    assert kt_chat_types["tokensPerSec"].endswith("?")
    assert "null" in _schema_allowed_types(defs["ChatMessage"]["properties"]["tokensPerSec"], defs)
    assert kt_bundle_types["characterRoster"].endswith("?")
    assert "null" in _schema_allowed_types(schema["properties"]["characterRoster"], defs)
    assert kt_bundle_types["companionBondState"].endswith("?")
    assert "null" in _schema_allowed_types(schema["properties"]["companionBondState"], defs)
    assert kt_bundle_types["photoWallState"].endswith("?")
    assert "null" in _schema_allowed_types(schema["properties"]["photoWallState"], defs)
    assert kt_bundle_types["wardrobeStudioState"].endswith("?")
    assert "null" in _schema_allowed_types(schema["properties"]["wardrobeStudioState"], defs)
    assert kt_bundle_types["socraticDebateState"].endswith("?")
    assert "null" in _schema_allowed_types(schema["properties"]["socraticDebateState"], defs)
    assert kt_bundle_types["scrapbookState"].endswith("?")
    assert kt_bundle_types["choreographyCoachState"].endswith("?")
    assert "null" in _schema_allowed_types(schema["properties"]["choreographyCoachState"], defs)
    assert kt_bundle_types["crdtSyncMeta"].endswith("?")
    assert "null" in _schema_allowed_types(schema["properties"]["crdtSyncMeta"], defs)
    assert "null" in _schema_allowed_types(schema["properties"]["scrapbookState"], defs)

    # 11. Canonical Enum parity across ALL 14 schema enums (C#, Kotlin, and JSON Schema)
    # 11a. weatherPreset (9-form union)
    cs_weather_fn = _extract_brace_block(cs_ser, "public static string NormalizeWeatherPreset(")
    kt_weather_fn = _extract_brace_block(kt_repo, "internal fun normalizeWeatherPreset(")
    cs_weather_vals = set(re.findall(r'return\s+"([^"]+)";', cs_weather_fn))
    kt_weather_vals = set(re.findall(r'->\s*"([^"]+)"', kt_weather_fn))
    schema_weather_vals = set(defs["CompanionSettings"]["properties"]["weatherPreset"]["enum"])
    assert len(schema_weather_vals) == 9
    assert cs_weather_vals | kt_weather_vals == schema_weather_vals

    # 11b. workPeriod
    cs_work_fn = _extract_brace_block(cs_ser, "public static string NormalizeWorkPeriod(")
    kt_work_fn = _extract_brace_block(kt_repo, "internal fun normalizeWorkPeriod(")
    cs_work_vals = set(re.findall(r'return\s+"([^"]+)";', cs_work_fn))
    kt_work_vals = set(re.findall(r'->\s*"([^"]+)"', kt_work_fn))
    schema_work_vals = set(defs["CompanionSettings"]["properties"]["workPeriod"]["enum"])
    assert cs_work_vals == kt_work_vals == schema_work_vals

    # 11c. backdropPreset
    cs_backdrop_fn = _extract_brace_block(cs_backdrop, "public static string NormalizePresetName(")
    kt_backdrop_fn = _extract_brace_block(kt_repo, "internal fun normalizeBackdropPreset(")
    cs_backdrop_vals = set(re.findall(r'=>\s*"([^"]+)"', cs_backdrop_fn))
    kt_backdrop_vals = set(re.findall(r'->\s*"([^"]+)"', kt_backdrop_fn))
    schema_backdrop_vals = set(defs["CompanionSettings"]["properties"]["backdropPreset"]["enum"])
    assert len(schema_backdrop_vals) == 7
    assert cs_backdrop_vals == kt_backdrop_vals == schema_backdrop_vals

    # 11d. environmentPreset
    cs_env_fn = _extract_brace_block(cs_ser, "public static string NormalizeEnvironmentPreset(")
    cs_env_vals = set(re.findall(r'return\s+"([^"]+)";', cs_env_fn))
    kt_env_line = re.search(r"val\s+VALID_ENVIRONMENT_PRESETS\s*=\s*setOf\(([^)]+)\)", kt_webview)
    assert kt_env_line is not None
    kt_env_vals = set(re.findall(r'"([^"]+)"', kt_env_line.group(1)))
    schema_env_vals = set(defs["CompanionSettings"]["properties"]["environmentPreset"]["enum"])
    assert len(schema_env_vals) == 5
    assert cs_env_vals == kt_env_vals == schema_env_vals

    # 11e. interactionLiveliness
    cs_live_fn = _extract_brace_block(cs_motion, "public static string Normalize(string raw)")
    cs_live_vals = set(re.findall(r'return\s+"([^"]+)";', cs_live_fn))
    kt_live_line = re.search(r"val\s+VALID_LIVELINESS\s*=\s*setOf\(([^)]+)\)", kt_webview)
    assert kt_live_line is not None
    kt_live_vals = set(re.findall(r'"([^"]+)"', kt_live_line.group(1)))
    schema_live_vals = set(defs["CompanionSettings"]["properties"]["interactionLiveliness"]["enum"])
    assert cs_live_vals == kt_live_vals == schema_live_vals

    # 11f. avatarRenderStyle
    cs_style_consts = dict(re.findall(r'public\s+const\s+string\s+(Mode[A-Za-z0-9_]+)\s*=\s*"([^"]+)";', cs_style))
    cs_style_vals = set(cs_style_consts.values())
    assert len(cs_style_vals) == 3
    kt_style_line = re.search(r"val\s+VALID_RENDER_STYLES\s*=\s*setOf\(([^)]+)\)", kt_webview)
    assert kt_style_line is not None
    kt_style_vals = set(re.findall(r'"([^"]+)"', kt_style_line.group(1)))
    schema_style_vals = set(defs["CompanionSettings"]["properties"]["avatarRenderStyle"]["enum"])
    assert cs_style_vals == kt_style_vals == schema_style_vals

    # 11g. ChatMessage.role
    cs_roles_block = _extract_brace_block(cs_ser, "ValidRoles = new HashSet<string>")
    cs_role_vals = set(re.findall(r'"([^"]+)"', cs_roles_block))
    kt_role_vals = _extract_enum_members(kt_models, "enum class MessageRole")
    schema_role_vals = set(defs["ChatMessage"]["properties"]["role"]["enum"])
    assert cs_role_vals == kt_role_vals == schema_role_vals

    # 11h. MemoryBlock.category
    cs_mem_enum_vals = _extract_enum_members(cs_models, "public enum MemoryCategory")
    kt_mem_enum_vals = _extract_enum_members(kt_models, "enum class MemoryCategory")
    schema_mem_vals = set(defs["MemoryBlock"]["properties"]["category"]["enum"])
    assert cs_mem_enum_vals == kt_mem_enum_vals == schema_mem_vals

    # 11i. LanSyncEnvelope.direction
    cs_dir_vals = set(re.findall(r'public\s+const\s+string\s+Direction[A-Za-z0-9_]+\s*=\s*"([^"]+)";', cs_lan))
    kt_dir_vals = set(re.findall(r'const\s+val\s+DIRECTION_[A-Z0-9_]+\s*=\s*"([^"]+)"', kt_lan))
    schema_dir_vals = set(defs["LanSyncEnvelope"]["properties"]["direction"]["enum"])
    assert cs_dir_vals == kt_dir_vals == schema_dir_vals

    # 11j. DesktopSettings.windowMode
    cs_wmode_enum = _extract_enum_members(cs_window, "public enum DesktopWindowMode")
    cs_wmode_valid = set(re.findall(r'"([^"]+)"', _extract_brace_block(cs_ser, "ValidWindowModes = new HashSet<string>")))
    schema_wmode_vals = set(defs["DesktopSettings"]["properties"]["windowMode"]["enum"])
    assert cs_wmode_enum == cs_wmode_valid == schema_wmode_vals

    # 11k. DesktopSettings.cornerAnchor
    cs_anchor_enum = _extract_enum_members(cs_window, "public enum DesktopCornerAnchor")
    cs_anchor_dict = set(re.findall(r'\{\s*"([^"]+)"\s*,', _extract_brace_block(cs_ser, "CanonicalCornerAnchors =")))
    schema_anchor_vals = set(defs["DesktopSettings"]["properties"]["cornerAnchor"]["enum"])
    assert cs_anchor_enum == cs_anchor_dict == schema_anchor_vals

    # 11l. DesktopSettings.voiceLanguage
    cs_lang_fn = _extract_brace_block(cs_voice, "public static string ToLanguageCode(")
    cs_lang_vals = set(re.findall(r'"([^"]+)"', cs_lang_fn))
    schema_lang_vals = set(defs["DesktopSettings"]["properties"]["voiceLanguage"]["enum"])
    assert cs_lang_vals == schema_lang_vals

    # 11m. DesktopSettings.musicLoopMode
    cs_loop_fn = _extract_brace_block(cs_ser, "public static string NormalizeMusicLoopMode(")
    cs_loop_vals = set(re.findall(r'return\s+"([^"]+)";', cs_loop_fn))
    schema_loop_vals = set(defs["DesktopSettings"]["properties"]["musicLoopMode"]["enum"])
    assert cs_loop_vals == schema_loop_vals

    # 11n. DesktopSettings.llmBackend
    cs_llm_fn = _extract_brace_block(cs_llm, "public static string ToConfigString(")
    cs_llm_vals = set(re.findall(r'=>\s*"([^"]+)"', cs_llm_fn))
    schema_llm_vals = set(defs["DesktopSettings"]["properties"]["llmBackend"]["enum"])
    assert cs_llm_vals == schema_llm_vals

    # 11o. CharacterRosterEntry.renderStyleMode
    kt_roster_style_line = re.search(r"val\s+VALID_RENDER_STYLES\s*=\s*setOf\(([^)]+)\)", kt_roster)
    assert kt_roster_style_line is not None
    kt_roster_style_vals = set(re.findall(r'"([^"]+)"', kt_roster_style_line.group(1)))
    schema_roster_style_vals = set(defs["CharacterRosterEntry"]["properties"]["renderStyleMode"]["enum"])
    assert cs_style_vals == kt_roster_style_vals == schema_roster_style_vals

    # 11p. GroupDanceConfig.formation
    cs_form_vals = _extract_enum_members(cs_group_models, "public enum GroupFormationPreset")
    kt_form_line = re.search(r"val\s+VALID_FORMATIONS\s*=\s*setOf\(([^)]+)\)", kt_roster)
    assert kt_form_line is not None
    kt_form_vals = set(re.findall(r'"([^"]+)"', kt_form_line.group(1)))
    schema_form_vals = set(defs["GroupDanceConfig"]["properties"]["formation"]["enum"])
    assert cs_form_vals == kt_form_vals == schema_form_vals
    kt_wv_form_line = re.search(r"val\s+VALID_GROUP_FORMATIONS\s*=\s*setOf\(([^)]+)\)", kt_webview)
    assert kt_wv_form_line is not None
    assert set(re.findall(r'"([^"]+)"', kt_wv_form_line.group(1))) <= schema_form_vals

    # 11q. GroupDanceConfig.syncPattern
    cs_sync_vals = _extract_enum_members(cs_group_models, "public enum GroupSyncPattern")
    kt_sync_line = re.search(r"val\s+VALID_SYNC_PATTERNS\s*=\s*setOf\(([^)]+)\)", kt_roster)
    kt_wv_sync_line = re.search(r"val\s+VALID_GROUP_SYNC_PATTERNS\s*=\s*setOf\(([^)]+)\)", kt_webview)
    assert kt_sync_line is not None and kt_wv_sync_line is not None
    kt_sync_vals = set(re.findall(r'"([^"]+)"', kt_sync_line.group(1)))
    kt_wv_sync_vals = set(re.findall(r'"([^"]+)"', kt_wv_sync_line.group(1)))
    schema_sync_vals = set(defs["GroupDanceConfig"]["properties"]["syncPattern"]["enum"])
    assert cs_sync_vals == kt_sync_vals == kt_wv_sync_vals == schema_sync_vals

    # 11r. GroupDanceConfig.cameraMode
    cs_cam_vals = _extract_enum_members(cs_group_models, "public enum GroupCameraMode")
    kt_cam_line = re.search(r"val\s+VALID_CAMERA_MODES\s*=\s*setOf\(([^)]+)\)", kt_roster)
    assert kt_cam_line is not None
    kt_cam_vals = set(re.findall(r'"([^"]+)"', kt_cam_line.group(1)))
    schema_cam_vals = set(defs["GroupDanceConfig"]["properties"]["cameraMode"]["enum"])
    assert cs_cam_vals == kt_cam_vals == schema_cam_vals

    # 11s. GroupDanceConfig.stageMode
    cs_stage_vals = _extract_enum_members(cs_backdrop, "public enum DanceStageMode")
    kt_stage_line = re.search(r"val\s+VALID_STAGE_MODES\s*=\s*setOf\(([^)]+)\)", kt_roster)
    assert kt_stage_line is not None
    kt_stage_vals = set(re.findall(r'"([^"]+)"', kt_stage_line.group(1)))
    schema_stage_vals = set(defs["GroupDanceConfig"]["properties"]["stageMode"]["enum"])
    assert len(schema_stage_vals) == 4
    assert cs_stage_vals == kt_stage_vals == schema_stage_vals

    # 11t. ModPackSummary.kind
    cs_modkind_block = _extract_brace_block(cs_release30d_models, "ValidKinds = new HashSet<string>")
    cs_modkind_vals = set(re.findall(r'"([^"]+)"', cs_modkind_block))
    kt_modkind_line = re.search(r"val\s+VALID_KINDS\s*=\s*setOf\(([^)]+)\)", kt_creator_packs)
    assert kt_modkind_line is not None
    kt_modkind_vals = set(re.findall(r'"([^"]+)"', kt_modkind_line.group(1)))
    schema_modkind_vals = set(defs["ModPackSummary"]["properties"]["kind"]["enum"])
    assert len(schema_modkind_vals) == 5
    assert cs_modkind_vals == kt_modkind_vals == schema_modkind_vals

    # 11u. CompanionBondState.mood & CompanionBondState.routineOverride (Phase 2A)
    cs_circadian = (REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "CircadianRoutineSchedule.cs").read_text(encoding="utf-8")
    kt_circadian = (REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "kotlin" / "com" / "joyfulpascal" / "companion" / "ai" / "CompanionBondAndRoutineEngine.kt").read_text(encoding="utf-8")
    cs_mood_vals = _extract_enum_members(cs_circadian, "public enum CompanionMoodKind")
    kt_mood_vals = _extract_enum_members(kt_circadian, "enum class CompanionMoodKind")
    schema_mood_vals = set(defs["CompanionBondState"]["properties"]["mood"]["enum"])
    assert len(schema_mood_vals) == 6
    assert cs_mood_vals == kt_mood_vals == schema_mood_vals

    cs_routine_vals = _extract_enum_members(cs_circadian, "public enum CircadianRoutineOverride")
    kt_routine_vals = _extract_enum_members(kt_circadian, "enum class CircadianRoutineOverride")
    schema_routine_vals = set(defs["CompanionBondState"]["properties"]["routineOverride"]["enum"])
    assert len(schema_routine_vals) == 5
    assert cs_routine_vals == kt_routine_vals == schema_routine_vals

    # 11v. FsrsCardState.state (U11 FSRS LAN Sync)
    cs_fsrs_state_fn = _extract_brace_block(cs_ser, "public static string NormalizeFsrsState(")
    kt_fsrs_state_fn = _extract_brace_block(kt_rag_store, "internal fun normalizeFsrsState(")
    cs_fsrs_state_vals = set(re.findall(r'return\s+"([^"]+)";', cs_fsrs_state_fn))
    kt_fsrs_state_vals = set(re.findall(r'->\s*"([^"]+)"', kt_fsrs_state_fn))
    schema_fsrs_state_vals = set(defs["FsrsCardState"]["properties"]["state"]["enum"])
    assert len(schema_fsrs_state_vals) == 4
    assert cs_fsrs_state_vals == kt_fsrs_state_vals == schema_fsrs_state_vals

    # 11w. PhotoWallState.activeKeepsakeSlot & activeTeacupStyle (C4 Living Photo-Wall)
    cs_keepsake_vals = _extract_enum_members(cs_desk_helper, "public enum DeskKeepsakeKind")
    kt_keepsake_line = re.search(r"val\s+VALID_KEEPSAKE_SLOTS\s*=\s*setOf\(([^)]+)\)", kt_photo_store)
    assert kt_keepsake_line is not None
    kt_keepsake_vals = set(re.findall(r'"([^"]+)"', kt_keepsake_line.group(1)))
    schema_keepsake_vals = set(defs["PhotoWallState"]["properties"]["activeKeepsakeSlot"]["enum"])
    assert len(schema_keepsake_vals) == 6
    assert cs_keepsake_vals == kt_keepsake_vals == schema_keepsake_vals

    cs_teacup_vals = _extract_enum_members(cs_desk_helper, "public enum DeskTeacupStyle")
    kt_teacup_line = re.search(r"val\s+VALID_TEACUP_STYLES\s*=\s*setOf\(([^)]+)\)", kt_photo_store)
    assert kt_teacup_line is not None
    kt_teacup_vals = set(re.findall(r'"([^"]+)"', kt_teacup_line.group(1)))
    schema_teacup_vals = set(defs["PhotoWallState"]["properties"]["activeTeacupStyle"]["enum"])
    assert len(schema_teacup_vals) == 6
    assert cs_teacup_vals == kt_teacup_vals == schema_teacup_vals

    # 11x. WardrobeStudioState enums (U1 Wardrobe 2.0 & Live Fabric Studio)
    cs_fabric_preset_vals = _extract_enum_members(cs_wardrobe_types, "public enum FabricPresetId")
    kt_fabric_preset_line = re.search(r"val\s+VALID_FABRIC_PRESETS\s*=\s*setOf\(([^)]+)\)", kt_models)
    assert kt_fabric_preset_line is not None
    kt_fabric_preset_vals = set(re.findall(r'"([^"]+)"', kt_fabric_preset_line.group(1)))
    schema_fabric_preset_vals = set(defs["WardrobeStudioState"]["properties"]["fabricPresetId"]["enum"])
    assert len(schema_fabric_preset_vals) == 7
    assert cs_fabric_preset_vals == kt_fabric_preset_vals == schema_fabric_preset_vals

    cs_weave_vals = _extract_enum_members(cs_wardrobe_types, "public enum FabricWeaveMode")
    kt_weave_line = re.search(r"val\s+VALID_WEAVE_MODES\s*=\s*setOf\(([^)]+)\)", kt_models)
    assert kt_weave_line is not None
    kt_weave_vals = set(re.findall(r'"([^"]+)"', kt_weave_line.group(1)))
    schema_weave_vals = set(defs["WardrobeStudioState"]["properties"]["weaveMode"]["enum"])
    assert len(schema_weave_vals) == 5
    assert cs_weave_vals == kt_weave_vals == schema_weave_vals

    cs_acc_vals = _extract_enum_members(cs_wardrobe_types, "public enum BuiltInAccessoryId")
    kt_acc_union = set()
    for const_name in ("VALID_EYEWEAR_IDS", "VALID_HEADWEAR_IDS", "VALID_NECKWEAR_IDS", "VALID_SHOULDERS_IDS"):
        m = re.search(rf"val\s+{const_name}\s*=\s*setOf\(([^)]+)\)", kt_models)
        assert m is not None
        kt_acc_union |= set(re.findall(r'"([^"]+)"', m.group(1)))
    schema_acc_union = (
        set(defs["WardrobeStudioState"]["properties"]["eyewearId"]["enum"])
        | set(defs["WardrobeStudioState"]["properties"]["headwearId"]["enum"])
        | set(defs["WardrobeStudioState"]["properties"]["neckwearId"]["enum"])
        | set(defs["WardrobeStudioState"]["properties"]["shouldersId"]["enum"])
    )
    assert len(schema_acc_union) == 8
    assert cs_acc_vals == kt_acc_union == schema_acc_union

    # 11w. SocraticDebateState.activePartnerPresetId
    cs_partner_vals = set(
        re.findall(
            r'public\s+const\s+string\s+Partner[A-Za-z0-9_]+\s*=\s*"([^"]+)";',
            _extract_brace_block(cs_models, "public sealed class SocraticDebateStateDto"),
        )
    )
    kt_partner_match = re.search(r"val\s+VALID_PARTNER_PRESETS\s*=\s*setOf\(([^)]+)\)", kt_models)
    assert kt_partner_match is not None
    kt_partner_vals = set(re.findall(r'"([^"]+)"', kt_partner_match.group(1)))
    schema_partner_vals = set(defs["SocraticDebateState"]["properties"]["activePartnerPresetId"]["enum"])
    assert len(schema_partner_vals) == 3
    assert cs_partner_vals == kt_partner_vals == schema_partner_vals


def test_negative_validation_rejects_malformed_and_drifted_payloads() -> None:
    schema = _load_schema()
    validator = jsonschema.Draft202012Validator(schema)

    # Missing required top-level field
    missing_settings = _make_full_desktop_bundle()
    del missing_settings["settings"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(missing_settings)

    # Wrong schemaVersion
    bad_ver = _make_full_desktop_bundle()
    bad_ver["schemaVersion"] = 1
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_ver)

    # Unknown extra field in CompanionSettings (additionalProperties: false)
    extra_prop = _make_full_desktop_bundle()
    extra_prop["settings"]["unexpectedField"] = 123
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(extra_prop)

    # Invalid weatherPreset outside 9-form union
    bad_weather = _make_full_desktop_bundle()
    bad_weather["settings"]["weatherPreset"] = "Blizzard"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_weather)

    # Invalid backdropPreset
    bad_backdrop = _make_full_desktop_bundle()
    bad_backdrop["settings"]["backdropPreset"] = "Moon Base"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_backdrop)

    # Invalid enum values for all remaining schema enums
    for comp_key, bad_val in [
        ("environmentPreset", "Volcano Lair"),
        ("workPeriod", "MidnightSnack"),
        ("interactionLiveliness", "hyper"),
        ("avatarRenderStyle", "PixelArt"),
    ]:
        bad = _make_full_desktop_bundle()
        bad["settings"][comp_key] = bad_val
        with pytest.raises(jsonschema.ValidationError):
            validator.validate(bad)

    for desk_key, bad_val in [
        ("windowMode", "Fullscreen"),
        ("cornerAnchor", "MiddleLeft"),
        ("voiceLanguage", "fr"),
        ("musicLoopMode", "ShuffleAll"),
        ("llmBackend", "OpenAI"),
    ]:
        bad = _make_full_desktop_bundle()
        bad["desktopSettings"][desk_key] = bad_val
        with pytest.raises(jsonschema.ValidationError):
            validator.validate(bad)

    bad_role = _make_full_desktop_bundle()
    bad_role["chatHistory"][0]["role"] = "ADMIN"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_role)

    bad_cat = _make_full_desktop_bundle()
    bad_cat["memoryBlocks"][0]["category"] = "Secrets"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_cat)

    # Missing required field in DesktopSettings when non-null
    bad_desktop = _make_full_desktop_bundle()
    del bad_desktop["desktopSettings"]["llmBackend"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_desktop)

    # Invalid LanSyncEnvelope
    envelope_schema = {
        "$schema": schema["$schema"],
        "$defs": schema["$defs"],
        "$ref": "#/$defs/LanSyncEnvelope",
    }
    env_validator = jsonschema.Draft202012Validator(envelope_schema)
    with pytest.raises(jsonschema.ValidationError):
        env_validator.validate(
            {
                "v": 1,
                "sessionId": "s1",
                "direction": "client_to_desktop",
                "nonce": "n",
                "timestampMs": 1,
                "ivB64": "a",
                "ciphertextB64": "b",
                "macB64": "c",
            }
        )
    with pytest.raises(jsonschema.ValidationError):
        env_validator.validate(
            {
                "v": 2,
                "sessionId": "s1",
                "direction": "unknown_dir",
                "nonce": "n",
                "timestampMs": 1,
                "ivB64": "a",
                "ciphertextB64": "b",
                "macB64": "c",
            }
        )

    # Invalid CharacterRosterStore enums, bounds, and additionalProperties
    for roster_key, bad_val in [
        ("formation", "Hexagon"),
        ("syncPattern", "RandomShuffle"),
        ("cameraMode", "DroneOrbit"),
        ("stageMode", "SpaceStation"),
        ("squadCount", 9),
        ("canonBeatLag", 5.5),
    ]:
        bad_roster = _make_full_desktop_bundle()
        bad_roster["characterRoster"]["groupConfig"][roster_key] = bad_val
        with pytest.raises(jsonschema.ValidationError):
            validator.validate(bad_roster)

    bad_roster_style = _make_full_desktop_bundle()
    bad_roster_style["characterRoster"]["characters"][0]["renderStyleMode"] = "Voxel"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_roster_style)

    bad_roster_extra = _make_full_desktop_bundle()
    bad_roster_extra["characterRoster"]["groupConfig"]["extraField"] = True
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_roster_extra)

    # Invalid RagDocumentSummary bounds, extra property, maxLength, and missing required field
    bad_rag_neg_chunks = _make_full_desktop_bundle()
    bad_rag_neg_chunks["ragDocuments"][0]["chunkCount"] = -1
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_rag_neg_chunks)

    bad_rag_extra = _make_full_desktop_bundle()
    bad_rag_extra["ragDocuments"][0]["extraField"] = "nope"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_rag_extra)

    bad_rag_long_name = _make_full_desktop_bundle()
    bad_rag_long_name["ragDocuments"][0]["fileName"] = "a" * 201
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_rag_long_name)

    bad_rag_missing_ts = _make_full_desktop_bundle()
    del bad_rag_missing_ts["ragDocuments"][0]["indexedAtMs"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_rag_missing_ts)

    # Invalid PhotoDiaryEntrySummary bounds, extra property, empty entryId, and missing required field
    bad_photo_neg_ts = _make_full_desktop_bundle()
    bad_photo_neg_ts["photoDiaryEntries"][0]["capturedAtMs"] = -1
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_photo_neg_ts)

    bad_photo_extra = _make_full_desktop_bundle()
    bad_photo_extra["photoDiaryEntries"][0]["extraField"] = "nope"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_photo_extra)

    bad_photo_empty_id = _make_full_desktop_bundle()
    bad_photo_empty_id["photoDiaryEntries"][0]["entryId"] = ""
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_photo_empty_id)

    bad_photo_missing_req = _make_full_desktop_bundle()
    del bad_photo_missing_req["photoDiaryEntries"][0]["sourceDevice"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_photo_missing_req)

    # Invalid ModPackSummary kind, extra field, entryCount > 256, empty packId, negative installedAtMs, missing required field
    bad_pack_kind = _make_full_desktop_bundle()
    bad_pack_kind["creatorPacks"][0]["kind"] = "ShaderPack"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pack_kind)

    bad_pack_extra = _make_full_desktop_bundle()
    bad_pack_extra["creatorPacks"][0]["extraField"] = True
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pack_extra)

    bad_pack_entries = _make_full_desktop_bundle()
    bad_pack_entries["creatorPacks"][0]["entryCount"] = 257
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pack_entries)

    bad_pack_empty_id = _make_full_desktop_bundle()
    bad_pack_empty_id["creatorPacks"][0]["packId"] = ""
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pack_empty_id)

    bad_pack_neg_ts = _make_full_desktop_bundle()
    bad_pack_neg_ts["creatorPacks"][0]["installedAtMs"] = -1
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pack_neg_ts)

    bad_pack_missing_req = _make_full_desktop_bundle()
    del bad_pack_missing_req["creatorPacks"][0]["contentHash"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pack_missing_req)

    # Invalid FsrsCardState enum, bounds, extra property, empty cardKey, missing required field
    bad_fsrs_state = _make_full_desktop_bundle()
    bad_fsrs_state["fsrsCards"][0]["state"] = "Mastered"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_fsrs_state)

    bad_fsrs_diff = _make_full_desktop_bundle()
    bad_fsrs_diff["fsrsCards"][0]["difficulty"] = 12.5
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_fsrs_diff)

    bad_fsrs_stab = _make_full_desktop_bundle()
    bad_fsrs_stab["fsrsCards"][0]["stabilityDays"] = -0.1
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_fsrs_stab)

    bad_fsrs_extra = _make_full_desktop_bundle()
    bad_fsrs_extra["fsrsCards"][0]["extraField"] = 1
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_fsrs_extra)

    bad_fsrs_empty_key = _make_full_desktop_bundle()
    bad_fsrs_empty_key["fsrsCards"][0]["cardKey"] = ""
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_fsrs_empty_key)

    bad_fsrs_missing_due = _make_full_desktop_bundle()
    del bad_fsrs_missing_due["fsrsCards"][0]["dueUtcMs"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_fsrs_missing_due)

    # Legacy v2 bundle omitting optional fsrsCards, photoWallState, wardrobeStudioState, socraticDebateState & scrapbookState remains valid
    legacy_no_fsrs = _make_full_desktop_bundle()
    del legacy_no_fsrs["fsrsCards"]
    del legacy_no_fsrs["photoWallState"]
    del legacy_no_fsrs["wardrobeStudioState"]
    del legacy_no_fsrs["socraticDebateState"]
    del legacy_no_fsrs["scrapbookState"]
    validator.validate(legacy_no_fsrs)

    # Invalid PhotoWallState enum, extra property, negative recollectionCount, missing required field
    bad_pw_keepsake = _make_full_desktop_bundle()
    bad_pw_keepsake["photoWallState"]["activeKeepsakeSlot"] = "DiamondTrophy"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pw_keepsake)

    bad_pw_teacup = _make_full_desktop_bundle()
    bad_pw_teacup["photoWallState"]["activeTeacupStyle"] = "PlasticCup"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pw_teacup)

    bad_pw_extra = _make_full_desktop_bundle()
    bad_pw_extra["photoWallState"]["unexpectedKey"] = True
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pw_extra)

    bad_pw_neg_count = _make_full_desktop_bundle()
    bad_pw_neg_count["photoWallState"]["recollectionCount"] = -1
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pw_neg_count)

    bad_pw_missing_req = _make_full_desktop_bundle()
    del bad_pw_missing_req["photoWallState"]["updatedAtUtcMs"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_pw_missing_req)

    # Invalid WardrobeStudioState enums, hex pattern, bounds, extra property, missing required field
    bad_ws_preset = _make_full_desktop_bundle()
    bad_ws_preset["wardrobeStudioState"]["fabricPresetId"] = "GoldenArmor"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_ws_preset)

    bad_ws_weave = _make_full_desktop_bundle()
    bad_ws_weave["wardrobeStudioState"]["weaveMode"] = "Chainmail"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_ws_weave)

    bad_ws_hex = _make_full_desktop_bundle()
    bad_ws_hex["wardrobeStudioState"]["primaryTintHex"] = "red"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_ws_hex)

    bad_ws_slot = _make_full_desktop_bundle()
    bad_ws_slot["wardrobeStudioState"]["eyewearId"] = "FrostCapelet"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_ws_slot)

    bad_ws_extra = _make_full_desktop_bundle()
    bad_ws_extra["wardrobeStudioState"]["customGlbPath"] = "C:\\secret\\hat.glb"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_ws_extra)

    bad_ws_missing_req = _make_full_desktop_bundle()
    del bad_ws_missing_req["wardrobeStudioState"]["deskChairCollidersEnabled"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_ws_missing_req)

    # Invalid SocraticDebateState enum, bounds, extra property, takeaway constraints, missing required field
    bad_sd_preset = _make_full_desktop_bundle()
    bad_sd_preset["socraticDebateState"]["activePartnerPresetId"] = "AlienOverlord"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sd_preset)

    bad_sd_neg_count = _make_full_desktop_bundle()
    bad_sd_neg_count["socraticDebateState"]["completedDebatesCount"] = -1
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sd_neg_count)

    bad_sd_extra = _make_full_desktop_bundle()
    bad_sd_extra["socraticDebateState"]["localTranscriptPath"] = "C:\\secret.txt"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sd_extra)

    bad_sd_takeaway_id = _make_full_desktop_bundle()
    bad_sd_takeaway_id["socraticDebateState"]["savedTakeaways"][0]["takeawayId"] = "../bad id"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sd_takeaway_id)

    bad_sd_too_many_cites = _make_full_desktop_bundle()
    bad_sd_too_many_cites["socraticDebateState"]["savedTakeaways"][0]["citations"] = [f"[c{i}]" for i in range(7)]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sd_too_many_cites)

    bad_sd_missing_req = _make_full_desktop_bundle()
    del bad_sd_missing_req["socraticDebateState"]["boardVisibleOnDesk"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sd_missing_req)

    # Invalid ScrapbookState date format, extra property, bad chapterId/stagePreset/bounds, missing required field
    bad_sb_date = _make_full_desktop_bundle()
    bad_sb_date["scrapbookState"]["firstCompanionDayIso"] = "2026/10/01"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sb_date)

    bad_sb_extra = _make_full_desktop_bundle()
    bad_sb_extra["scrapbookState"]["rawPhotoBlobPath"] = "C:\\secret.jpg"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sb_extra)

    bad_sb_stage = _make_full_desktop_bundle()
    bad_sb_stage["scrapbookState"]["chapters"][0]["stagePreset"] = "VolcanoLair"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sb_stage)

    bad_sb_chap_id = _make_full_desktop_bundle()
    bad_sb_chap_id["scrapbookState"]["chapters"][0]["chapterId"] = "../escape"
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sb_chap_id)

    bad_sb_too_many_sources = _make_full_desktop_bundle()
    bad_sb_too_many_sources["scrapbookState"]["chapters"][0]["sourceMemoryIds"] = [f"m{i}" for i in range(13)]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sb_too_many_sources)

    bad_sb_missing_req = _make_full_desktop_bundle()
    del bad_sb_missing_req["scrapbookState"]["redactedMemoryIds"]
    with pytest.raises(jsonschema.ValidationError):
        validator.validate(bad_sb_missing_req)
