"""Feature #9 (U9) On-Device Neural SVS 2.0 & Sequential Squad Harmony contract verification."""

from __future__ import annotations

import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = ROOT / "tests" / "golden" / "u9_svs2_harmony_vectors.json"
CS_CONTRACTS = ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "SingingV2Contracts.cs"
DESKTOP_SERVICE = ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Services" / "Voice" / "MiyukiSingingService.cs"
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
    / "SingingV2Engine.kt"
)
KT_SYNTH = (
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
    / "MiyukiSingingSynthesizer.kt"
)

DIATONIC_UPPER_THIRD = [4, 3, 3, 4, 3, 4, 3, 4, 4, 3, 4, 3]
DIATONIC_LOWER_THIRD = [-3, -3, -3, -4, -4, -3, -3, -3, -4, -4, -3, -4]


def _midi_to_hz(midi: float) -> float:
    return 440.0 * (2.0 ** ((midi - 69.0) / 12.0))


def _harmony_midi(lead: int, interval: str, role: str) -> int:
    clamped = max(48, min(88, lead))
    pc = clamped % 12
    if role == "mezzo":
        shift = -7 if interval == "fifth" else (-12 if interval == "octave" else DIATONIC_LOWER_THIRD[pc])
    else:
        shift = 7 if interval == "fifth" else (12 if interval == "octave" else DIATONIC_UPPER_THIRD[pc])
    return max(48, min(88, clamped + shift))


def _instant_pitch_hz(
    target_midi: int,
    prev_midi: int,
    is_legato: bool,
    local_t: float,
    vib_depth_cents: float,
    vib_rate_hz: float,
    vib_phase_rad: float,
) -> tuple[float, float]:
    target_f0 = _midi_to_hz(target_midi)
    if is_legato and prev_midi != target_midi:
        start_f0 = _midi_to_hz(prev_midi)
        u = max(0.0, min(1.0, local_t / 0.038))
        smooth = u * u * (3.0 - 2.0 * u)
        base_f0 = start_f0 + (target_f0 - start_f0) * smooth
    else:
        scoop_cents = -30.0 * math.exp(-local_t / 0.022)
        base_f0 = target_f0 * (2.0 ** (scoop_cents / 1200.0))

    vib_env = max(0.0, min(1.0, (local_t - 0.11) / 0.22))
    vib_sig = math.sin(2.0 * math.pi * vib_rate_hz * local_t + vib_phase_rad)
    vib_cents = vib_depth_cents * vib_env * vib_sig
    return base_f0 * (2.0 ** (vib_cents / 1200.0)), vib_env


def test_u9_golden_vectors_math_and_invariants() -> None:
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert data["featureId"] == "U9"
    inv = data["invariants"]
    assert inv["persistedAudioRecordingsAllowed"] == 0
    assert inv["offlineVramMb"] == 0
    assert inv["loopbackSlot3LeaseGb"] == 0.55
    assert inv["maxSequentialHarmonyVoices"] == 3
    assert inv["voiceCloningAllowed"] is False
    assert inv["desktopSoundscapeDuckingDuringSinging"] is False

    for case in data["harmonyMidiCases"]:
        mezzo = _harmony_midi(case["leadMidi"], case["interval"], "mezzo")
        high = _harmony_midi(case["leadMidi"], case["interval"], "high")
        assert mezzo == case["expectedMezzoMidi"], f"Mezzo mismatch for {case}"
        assert high == case["expectedHighMidi"], f"High mismatch for {case}"

    for case in data["pitchContourCases"]:
        hz, vib_env = _instant_pitch_hz(
            case["targetMidi"],
            case["prevMidi"],
            case["isLegato"],
            case["localTimeSec"],
            case["vibratoDepthCents"],
            case["vibratoRateHz"],
            case["vibratoPhaseRad"],
        )
        assert abs(vib_env - case["expectedVibEnv"]) <= 1e-4
        if "expectedHz" in case:
            assert abs(hz - case["expectedHz"]) <= case["toleranceHz"], (
                f"Pitch case {case['id']} mismatch: got={hz:.4f} expected={case['expectedHz']}"
            )
        else:
            assert case["expectedHzMin"] <= hz <= case["expectedHzMax"]


def test_u9_shared_cs_and_desktop_security_contracts() -> None:
    cs = CS_CONTRACTS.read_text(encoding="utf-8")
    for symbol in (
        "enum SingingHarmonyMode",
        "enum SingingHarmonyInterval",
        "enum SingingTimbrePreset",
        "class SingingV2Preferences",
        "class SingingVoiceProfileGuard",
        "class SingingScoreCompiler",
        "class SingingV2Solver",
        "class SingingV2Synthesizer",
        "class SingingArticulationCoupler",
        "class VocalDuetCoachEvaluator",
        "ValidateSynthesisRequest",
        "SynthesizeSequentialHarmony",
    ):
        assert symbol in cs, f"SingingV2Contracts.cs missing required symbol: {symbol}"

    svc = DESKTOP_SERVICE.read_text(encoding="utf-8")
    assert "AcquireSlot3BurstAsync" in svc, "Desktop MiyukiSingingService must gate loopback neural SVS behind Slot-3 lease"
    assert "SingingVoiceProfileGuard.ValidateSynthesisRequest" in svc, (
        "Desktop MiyukiSingingService must validate every synthesis request against unauthorized voice cloning"
    )
    assert "public static SingingSynthesisResult SynthesizeOfflineFormantVocal" in svc, (
        "Legacy FormantSingingSynthesisBackend.SynthesizeOfflineFormantVocal must remain intact"
    )


def test_u9_android_kotlin_parity_and_legacy_preservation() -> None:
    assert KT_ENGINE.exists(), "Missing Android Kotlin SingingV2Engine.kt"
    kt = KT_ENGINE.read_text(encoding="utf-8")
    for symbol in (
        "enum class SingingHarmonyMode",
        "enum class SingingHarmonyInterval",
        "enum class SingingTimbrePreset",
        "data class SingingV2Preferences",
        "object SingingVoiceProfileGuard",
        "object SingingScoreCompiler",
        "object SingingV2Solver",
        "object SingingV2Synthesizer",
        "object SingingArticulationCoupler",
        "object VocalDuetCoachEvaluator",
    ):
        assert symbol in kt, f"SingingV2Engine.kt missing required parity symbol: {symbol}"

    synth = KT_SYNTH.read_text(encoding="utf-8")
    assert "SONG_CRYSTAL_IDOL" in synth and "SONG_MOONLIT_LULLABY" in synth
    assert "onDuckSoundscape(true)" in synth and "onDuckSoundscape(false)" in synth
