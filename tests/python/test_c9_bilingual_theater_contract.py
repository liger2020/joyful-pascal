"""Feature #20 (C9) Bilingual EN-JA Roleplay & Lyric-Shadowing Theater contract verification."""

from __future__ import annotations

import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = ROOT / "tests" / "golden" / "c9_bilingual_theater_vectors.json"
CS_CONTRACTS = ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "BilingualTheaterContracts.cs"
CS_ARTIC = ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "SpeechArticulationEngine.cs"
KT_ENGINE = (
    ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "ai"
    / "BilingualTheaterEngine.kt"
)
KT_ARTIC = (
    ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "voice"
    / "SpeechArticulationEngine.kt"
)


def _compute_boost(speed: float, is_asmr: bool) -> float:
    if is_asmr or speed >= 0.95:
        return 1.0
    clamped = max(0.65, min(1.0, speed))
    return 1.0 + ((1.0 - clamped) / 0.35) * 0.30


def _compute_timing(obs: float, base_expected: float, speed: float) -> int:
    s = max(0.65, min(1.0, speed))
    expected = max(0.4, base_expected) / s
    ratio = obs / expected
    raw = math.exp(-abs(ratio - 1.0) * 2.2) * 100.0
    return max(0, min(100, int(math.floor(raw + 0.5))))


def test_c9_golden_vectors_math_and_invariants() -> None:
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert data["featureId"] == "C9"
    inv = data["invariants"]
    assert inv["roleplayScenarioCount"] == 3
    assert inv["lyricShadowScenarioCount"] == 2
    assert inv["totalScenarioCount"] == 5
    assert inv["minReplaySpeed"] == 0.65
    assert inv["maxReplaySpeed"] == 1.00
    assert inv["halfDuplexRoomTailSec"] == 0.18
    assert inv["pitchHysteresisSemitones"] == 1.2
    assert inv["fsrsKeyPrefix"] == "c9_"

    for case in data["slowReplayBoostCases"]:
        b = _compute_boost(case["speed"], case["isAsmr"])
        assert abs(b - case["expectedBoost"]) < 1e-4, f"Boost mismatch: {case}"
        jaw = min(1.0, max(0.0, case["baseJaw"] * b))
        assert abs(jaw - case["expectedJaw"]) < 1e-4, f"Jaw clamp mismatch: {case}"

    for case in data["timingScoreCases"]:
        got = _compute_timing(case["observedSec"], case["baseExpectedSec"], case["replaySpeed"])
        assert got == case["expectedScore"], f"Timing mismatch: {case}"

    for case in data["echoAdvisoryCases"]:
        got = case["bleedRms01"] >= inv["echoBleedRmsThreshold"]
        assert got == case["expectedEchoRisk"], f"Echo advisory mismatch: {case}"

    for case in data["fsrsKeyCases"]:
        pid = case["phraseId"].lower()
        key = pid if pid.startswith("c9_") else f"c9_{pid}"
        assert key == case["expectedKey"]


def test_c9_shared_cs_and_android_kotlin_parity() -> None:
    cs = CS_CONTRACTS.read_text(encoding="utf-8")
    for sym in (
        "enum BilingualTheaterMode",
        "enum PitchAccentPattern",
        "class BilingualTheaterCatalog",
        "struct BilingualShadowingScore",
        "class BilingualTheaterStateDto",
        "class BilingualTheaterSolver",
        "EvaluateUtterance",
        "BuildHoloChalkRenderData",
        "BuildFsrsCardKey",
        "LanternGuardrailsSolver.AuditCompanionReply",
        "GentleSenseSolver.AnalyzeVocalPcmFrame",
        "shibuya_cafe",
        "moonlit_balcony",
        "study_library",
        "lyric_crystal_idol",
        "lyric_moonlit_lullaby",
    ):
        assert sym in cs, f"BilingualTheaterContracts.cs missing symbol: {sym}"
    assert "MathF.Log2" not in cs, ".NET Standard 2.1 forbids MathF.Log2"

    artic_cs = CS_ARTIC.read_text(encoding="utf-8")
    assert "ApplySlowReplayBoost" in artic_cs
    assert "ComputeSlowReplayBoostForSpeed" in artic_cs

    assert KT_ENGINE.exists(), "Missing Android BilingualTheaterEngine.kt"
    kt = KT_ENGINE.read_text(encoding="utf-8")
    for sym in (
        "enum class BilingualTheaterMode",
        "enum class PitchAccentPattern",
        "object BilingualTheaterCatalog",
        "data class BilingualShadowingScore",
        "data class BilingualTheaterStateDto",
        "object BilingualTheaterSolver",
        "evaluateUtterance",
        "buildHoloChalkBoardJson",
        "buildFsrsCardKey",
        "LanternGuardrailsSolver.auditCompanionReply",
        "GentleSenseSolver.analyzeVocalPcmFrame",
        "shibuya_cafe",
        "moonlit_balcony",
        "study_library",
        "lyric_crystal_idol",
        "lyric_moonlit_lullaby",
    ):
        assert sym in kt, f"BilingualTheaterEngine.kt missing parity symbol: {sym}"

    artic_kt = KT_ARTIC.read_text(encoding="utf-8")
    assert "applySlowReplayBoost" in artic_kt
    assert "computeSlowReplayBoostForSpeed" in artic_kt
