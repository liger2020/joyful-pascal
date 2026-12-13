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
    if exclude:
        keys -= exclude
    return keys


def _extract_cs_public_fields(class_body: str) -> Set[str]:
    return set(
        re.findall(
            r"^\s*public\s+(?!const\b|static\b|class\b|sealed\b)[A-Za-z0-9_<>\[\]?]+\s+([A-Za-z0-9_]+)\s*(?:=|;)",
            class_body,
            flags=re.MULTILINE,
        )
    )


def _extract_kt_data_class_fields(kt_text: str, class_name: str) -> Set[str]:
    block = _extract_paren_block(kt_text, f"data class {class_name}(")
    return set(re.findall(r"^\s*(?:val|var)\s+([A-Za-z0-9_]+)\s*:", block, flags=re.MULTILINE))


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
    assert len(desktop_bundle["desktopSettings"]) == 69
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

    kt_models = KT_MODELS_PATH.read_text(encoding="utf-8")
    kt_repo = KT_REPO_PATH.read_text(encoding="utf-8")
    kt_lan = KT_LAN_CRYPTO_PATH.read_text(encoding="utf-8")

    # 1. Top-level bundle fields
    cs_export_keys = _extract_cs_dict_keys(_extract_brace_block(cs_ser, "public static string ExportJson("))
    kt_bundle_keys = _extract_kt_data_class_fields(kt_models, "CompanionSyncBundle")
    schema_top_keys = set(schema["properties"].keys())
    assert cs_export_keys <= schema_top_keys
    assert kt_bundle_keys <= schema_top_keys
    assert cs_export_keys | kt_bundle_keys == schema_top_keys

    # 2. CompanionSettings (22 fields) & BodyProportions (4 fields)
    cs_comp_block = _extract_brace_block(cs_ser, "private static Dictionary<string, object> SerializeCompanionSettings(")
    cs_body_keys = _extract_cs_dict_keys(_extract_brace_block(cs_comp_block, '"bodyProportions"'))
    cs_comp_keys = _extract_cs_dict_keys(cs_comp_block, exclude=cs_body_keys)
    kt_comp_keys = _extract_kt_data_class_fields(kt_models, "CompanionSettings")
    kt_body_keys = _extract_kt_data_class_fields(kt_models, "BodyProportions")

    assert len(cs_comp_keys) == 22
    assert cs_comp_keys == set(defs["CompanionSettings"]["properties"].keys())
    assert kt_comp_keys == set(defs["CompanionSettings"]["properties"].keys())
    assert cs_body_keys == set(defs["BodyProportions"]["properties"].keys()) == kt_body_keys
    assert len(cs_body_keys) == 4

    # 3. DesktopSettings (69 fields)
    cs_desktop_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static Dictionary<string, object> SerializeDesktopSettings(")
    )
    assert len(cs_desktop_keys) == 69
    assert cs_desktop_keys == set(defs["DesktopSettings"]["properties"].keys())

    # 4. ChatMessage
    cs_chat_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeChatHistory(")
    )
    kt_chat_keys = _extract_kt_data_class_fields(kt_models, "ChatMessage")
    schema_chat_keys = set(defs["ChatMessage"]["properties"].keys())
    assert cs_chat_keys <= schema_chat_keys
    assert kt_chat_keys == schema_chat_keys
    assert schema_chat_keys - cs_chat_keys == {"isStreaming"}

    # 5. MemoryBlock
    cs_mem_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeMemoryBlocks(")
    )
    kt_mem_keys = _extract_kt_data_class_fields(kt_models, "MemoryBlock")
    assert cs_mem_keys == set(defs["MemoryBlock"]["properties"].keys()) == kt_mem_keys

    # 6. DailyFocusBucket
    cs_focus_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeDailyFocusHistory(")
    )
    kt_focus_keys = _extract_kt_data_class_fields(kt_models, "DailyFocusBucket")
    assert cs_focus_keys == set(defs["DailyFocusBucket"]["properties"].keys()) == kt_focus_keys

    # 7. StoryArcProgress
    cs_story_keys = _extract_cs_public_fields(_extract_brace_block(cs_models, "public sealed class StoryArcProgressDto"))
    kt_story_keys = _extract_kt_data_class_fields(kt_models, "StoryArcProgress")
    assert cs_story_keys == set(defs["StoryArcProgress"]["properties"].keys()) == kt_story_keys

    # 8. TodoItem & CompanionReminder
    cs_todo_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeTodos(")
    )
    cs_rem_keys = _extract_cs_dict_keys(
        _extract_brace_block(cs_ser, "private static List<object> SerializeReminders(")
    )
    assert cs_todo_keys == set(defs["TodoItem"]["properties"].keys())
    assert cs_rem_keys == set(defs["CompanionReminder"]["properties"].keys())

    # 9. LanSyncEnvelope (8 fields)
    cs_env_keys = _extract_cs_dict_keys(_extract_brace_block(cs_lan, "public sealed class LanSyncEnvelope"))
    kt_env_keys = _extract_kt_data_class_fields(kt_lan, "LanSyncEnvelope")
    assert len(cs_env_keys) == 8
    assert cs_env_keys == set(defs["LanSyncEnvelope"]["properties"].keys()) == kt_env_keys

    # 10. Canonical Enum parity (weatherPreset 9-form union, workPeriod, backdropPreset)
    cs_weather_fn = _extract_brace_block(cs_ser, "public static string NormalizeWeatherPreset(")
    kt_weather_fn = _extract_brace_block(kt_repo, "internal fun normalizeWeatherPreset(")
    cs_weather_vals = set(re.findall(r'return\s+"([^"]+)";', cs_weather_fn))
    kt_weather_vals = set(re.findall(r'->\s*"([^"]+)"', kt_weather_fn))
    schema_weather_vals = set(defs["CompanionSettings"]["properties"]["weatherPreset"]["enum"])
    assert len(schema_weather_vals) == 9
    assert cs_weather_vals | kt_weather_vals == schema_weather_vals

    cs_work_fn = _extract_brace_block(cs_ser, "public static string NormalizeWorkPeriod(")
    kt_work_fn = _extract_brace_block(kt_repo, "internal fun normalizeWorkPeriod(")
    cs_work_vals = set(re.findall(r'return\s+"([^"]+)";', cs_work_fn))
    kt_work_vals = set(re.findall(r'->\s*"([^"]+)"', kt_work_fn))
    schema_work_vals = set(defs["CompanionSettings"]["properties"]["workPeriod"]["enum"])
    assert cs_work_vals | kt_work_vals == schema_work_vals

    cs_backdrop_fn = _extract_brace_block(cs_backdrop, "public static string NormalizePresetName(")
    kt_backdrop_fn = _extract_brace_block(kt_repo, "normalizeBackdropPreset(")
    cs_backdrop_vals = set(re.findall(r'=>\s*"([^"]+)"', cs_backdrop_fn))
    kt_backdrop_vals = set(re.findall(r'->\s*"([^"]+)"', kt_backdrop_fn))
    schema_backdrop_vals = set(defs["CompanionSettings"]["properties"]["backdropPreset"]["enum"])
    assert len(schema_backdrop_vals) == 5
    assert cs_backdrop_vals == kt_backdrop_vals == schema_backdrop_vals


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
