"""Contract tests for Round 4 (#19 / C8 — Living Memory Scrapbook & Anniversary Episodes)."""

import json
import pathlib
import re

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "c8_scrapbook_anniversary_vectors.json"
SCHEMA_PATH = REPO_ROOT / "schemas" / "companion_dto_v2.schema.json"


def _load_golden():
    return json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))


def test_c8_golden_vectors_match_schema_and_episodes():
    golden = _load_golden()
    schema = json.loads(SCHEMA_PATH.read_text(encoding="utf-8"))
    defs = schema["$defs"]

    assert golden["schema"]["topLevelField"] == "scrapbookState"
    assert "scrapbookState" in schema["properties"]
    assert set(golden["schema"]["scrapbookStateFields"]) == set(defs["ScrapbookState"]["properties"].keys())
    assert set(golden["schema"]["scrapbookChapterFields"]) == set(defs["ScrapbookChapter"]["properties"].keys())
    assert defs["ScrapbookState"]["properties"]["chapters"]["maxItems"] == golden["schema"]["maxChapters"]
    assert defs["ScrapbookState"]["properties"]["watchedAnniversaryEpisodeIds"]["maxItems"] == golden["schema"]["maxWatchedEpisodes"]
    assert defs["ScrapbookState"]["properties"]["redactedMemoryIds"]["maxItems"] == golden["schema"]["maxRedactedMemoryIds"]
    assert defs["ScrapbookChapter"]["properties"]["sourceMemoryIds"]["maxItems"] == golden["schema"]["maxSourceMemoryIdsPerChapter"]
    assert defs["ScrapbookChapter"]["properties"]["stagePreset"]["enum"] == golden["schema"]["validStagePresets"]

    ep_ids = [ep["episodeId"] for ep in golden["anniversaryEpisodes"]]
    assert ep_ids == [
        "anniv_first_week",
        "anniv_30_day_streak",
        "anniv_100_focus_hours",
        "anniv_season_finale",
    ]
    for ep in golden["anniversaryEpisodes"]:
        assert ep["triggerKind"] == "AnniversaryMilestone"
        assert ep["soundscapeTrackId"] == "proc_music_box"
        assert ep["nextArcId"] == "arc_academy_research_week"
        assert ep["stagePreset"] in golden["schema"]["validStagePresets"]


def test_c8_desktop_and_android_redaction_and_episode_symbols():
    golden = _load_golden()
    desktop_svc = (REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/Services/Creative/LivingScrapbookService.cs").read_text(encoding="utf-8")
    desktop_story = (REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/Services/AI/MiyukiStoryController.cs").read_text(encoding="utf-8")
    desktop_wall = (REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/Services/Creative/LivingPhotoWallService.cs").read_text(encoding="utf-8")

    for ep in golden["anniversaryEpisodes"]:
        assert ep["episodeId"] in desktop_svc, f"Missing {ep['episodeId']} in LivingScrapbookService.cs"
    assert "AnniversaryMilestone" in desktop_story
    assert "StartDynamicEpisode" in desktop_story
    assert "redactedMemoryIds" in desktop_story, "BuildEnrichedContinuationPrompt must filter redactedMemoryIds"
    assert "ClearFramedMemoryQuoteIfRedacted" in desktop_wall
    assert "IsMemoryRedacted" in desktop_wall


def test_c8_ui_line_caps_and_zero_pinvoke():
    ui_dir = REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/UI"
    for p in ui_dir.rglob("*.cs"):
        txt = p.read_text(encoding="utf-8")
        lines = len(txt.splitlines())
        assert "DllImport" not in txt, f"DllImport forbidden in UI file: {p.name}"
        if p.name != "DesktopUiTheme.cs":
            assert lines < 700, f"UI file exceeds 700 lines: {p.name} ({lines})"
        if p.parent.name == "Controllers" or p.name == "DesktopCompanionUi.cs":
            assert lines < 650, f"Controller exceeds 650 lines: {p.name} ({lines})"
        assert not re.search(r"\basync\s+void\b", txt), f"async void forbidden in UI: {p.name}"
