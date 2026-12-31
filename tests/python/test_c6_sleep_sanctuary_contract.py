"""Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary contract & golden-vector verification."""

from __future__ import annotations

import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = ROOT / "tests" / "golden" / "c6_sleep_sanctuary_vectors.json"
CS_CONTRACTS = ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "SleepSanctuaryContracts.cs"
CS_MOTION = ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "MiyukiMotionDynamics.cs"
CS_POSE = ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "MiyukiAvatarPoseCompositor.cs"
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
    / "SleepSanctuaryEngine.kt"
)
JS_BRIDGE = (
    ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "assets"
    / "viewer"
    / "src"
    / "sleepSanctuary.js"
)


def _compute_exp_fade(progress01: float) -> float:
    if progress01 <= 0.0:
        return 1.0
    if progress01 >= 1.0:
        return 0.0
    exp_neg_k = math.exp(-4.0)
    return max(0.0, min(1.0, (math.exp(-4.0 * progress01) - exp_neg_k) / (1.0 - exp_neg_k)))


def _compute_adaptive_hz(relax: float, measured: float) -> float:
    has_relax = relax >= 0.0
    has_measured = measured > 0.0
    if not has_relax and not has_measured:
        return 0.0917
    relax_hz = 0.0917
    if has_relax:
        r = max(0.0, min(1.0, relax))
        relax_hz = 0.15 + (0.075 - 0.15) * r
    if has_measured:
        clamped = max(0.0526, min(0.30, measured))
        paced = max(0.06, min(0.24, clamped * 0.88))
        if not has_relax:
            return paced
        return max(0.06, min(0.24, 0.55 * relax_hz + 0.45 * paced))
    return max(0.06, min(0.24, relax_hz))


def test_c6_golden_vectors_math_and_bounds() -> None:
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert data["featureId"] == "C6"
    assert data["invariants"]["persistedBiometricFieldsAllowed"] == 0

    for case in data["presetHzCases"]:
        assert 0.05 <= case["expectedHz"] <= 0.30

    for case in data["adaptiveBioSyncCases"]:
        got = _compute_adaptive_hz(case["relaxationIndex01"], case["measuredBreathHz"])
        assert abs(got - case["expectedHz"]) <= case["tolerance"], (
            f"Adaptive case {case['id']} mismatch: got={got} expected={case['expectedHz']}"
        )

    for case in data["exponentialFadeCases"]:
        got = _compute_exp_fade(case["progress01"])
        assert abs(got - case["expectedGain"]) <= case["tolerance"], (
            f"Fade case progress={case['progress01']} mismatch: got={got} expected={case['expectedGain']}"
        )


def test_c6_shared_cs_and_option1_asmr_invariants() -> None:
    contracts = CS_CONTRACTS.read_text(encoding="utf-8")
    assert "NonMedicalWellnessNotice" in contracts
    assert "not a medical device" in contracts
    assert "never saved to disk" in contracts
    assert "SleepSanctuaryPreferences" in contracts
    assert "ComputeExponentialFadeGain" in contracts
    assert "ShouldAllowAmbientHearthUpdate" in contracts

    motion = CS_MOTION.read_text(encoding="utf-8")
    assert "BreathRateHzOverride" in motion
    assert "t * 1.76f" in motion, "Legacy 1.76 rad/s breathing curve must remain default when override <= 0"

    pose = CS_POSE.read_text(encoding="utf-8")
    assert "bool lockRestingLimb = (isAsmrHeadRest || isSeatedDeskClip) && activeTrack.isLimbBone;" in pose
    assert "SleepBreathRateHzOverride" in pose


def test_c6_cross_platform_android_and_webgl_parity() -> None:
    assert KT_ENGINE.exists(), "Missing Android Kotlin SleepSanctuaryEngine.kt"
    kt_src = KT_ENGINE.read_text(encoding="utf-8")
    for token in (
        "enum class SleepBreathPreset",
        "enum class SleepSanctuaryStage",
        "NON_MEDICAL_WELLNESS_NOTICE",
        "computeAdaptiveBreathRateHz",
        "computeExponentialFadeGain",
        "normalizeHrvAndHrToRelaxationScalar",
    ):
        assert token in kt_src, f"SleepSanctuaryEngine.kt missing required parity symbol: {token}"

    assert JS_BRIDGE.exists(), "Missing Android WebGL2 sibling sleepSanctuary.js"
    js_src = JS_BRIDGE.read_text(encoding="utf-8")
    assert "MiyukiSleepSanctuaryBridge" in js_src
    assert "setSleepSanctuaryState" in js_src
