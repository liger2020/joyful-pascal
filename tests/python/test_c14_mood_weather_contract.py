import hashlib
import json
import math
import re
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "c14_mood_weather_engine_vectors.json"

THERMAL_DENSITY_MUL = {
    "nominal": 1.00,
    "moderate": 0.72,
    "moderate_30": 0.45,
    "severe": 0.20,
}


def _clamp01(v: float, fallback: float = 0.5) -> float:
    if v is None or math.isnan(v) or math.isinf(v):
        return fallback
    return max(0.0, min(1.0, float(v)))


def _clamp_tint(rgb, max_dev: float = 0.18):
    lo, hi = 1.0 - max_dev, 1.0 + max_dev
    return [max(lo, min(hi, float(c))) for c in rgb]


def _preset_table(doc):
    return {p["id"]: p for p in doc["preset_definitions"]}


def _build_spec(doc, preset_id: str, intensity_scale: float, thermal_tier: str, asmr_clamp: bool):
    inten = _clamp01(intensity_scale, 0.75)
    t_mul = THERMAL_DENSITY_MUL.get((thermal_tier or "nominal").strip().lower(), 1.0)
    if asmr_clamp:
        return {
            "preset": "StarlitQuietNight",
            "weather": "Clear",
            "density": max(0.0, min(1.0, 0.25 * t_mul)),
            "tint": _clamp_tint([0.95, 0.95, 1.06]),
            "rain_audio": 0.0,
        }
    p = _preset_table(doc)[preset_id]
    tint = [1.0 + (c - 1.0) * inten for c in p["tint"]]
    return {
        "preset": preset_id,
        "weather": p["weather"],
        "density": max(0.0, min(1.0, p["base_density"] * inten * t_mul)),
        "tint": _clamp_tint(tint),
        "rain_audio": max(0.0, min(1.0, p["rain_audio"] * inten)),
    }


def _evaluate(doc, inp: dict):
    energy = _clamp01(inp["energy01"], 0.55)
    focus_min = max(0.0, float(inp["uninterrupted_focus_min"]))
    sentiment = _clamp01(inp["recent_sentiment01"], 0.50)
    hrv = float(inp["hrv_relaxation01"])
    inten = _clamp01(inp["intensity_scale"], 0.75)
    mood = (inp["mood"] or "").strip().lower()
    slot = (inp["routine_slot"] or "").strip().lower()
    pomo = (inp["pomodoro_phase"] or "").strip().lower()
    thermal = inp["thermal_tier"]

    if inp["asmr_active"]:
        return _build_spec(doc, "StarlitQuietNight", inten, thermal, asmr_clamp=True)
    if inp["just_completed_focus"]:
        return _build_spec(doc, "GoldenSakuraFinish", inten, thermal, asmr_clamp=False)

    stress = 0.0
    if focus_min >= 40.0:
        stress += 0.45
    elif focus_min >= 25.0:
        stress += 0.25
    if sentiment < 0.38:
        stress += (0.38 - sentiment) * 1.4
    if hrv >= 0.0 and hrv < 0.38:
        stress += (0.38 - hrv) * 1.2
    if energy < 0.30:
        stress += 0.20
    stress = max(0.0, min(1.0, stress))

    is_focus_work = pomo == "focuswork"
    is_late = slot == "latenightsleepy"
    is_evening = slot == "eveningchill"
    is_break = pomo in ("shortbreak", "longbreak")

    if is_focus_work and (stress >= 0.40 or is_late or is_evening):
        return _build_spec(doc, "IndigoRainFocus", inten, thermal, asmr_clamp=False)
    if stress >= 0.48:
        return _build_spec(doc, "IndigoRainFocus", inten, thermal, asmr_clamp=False)
    if is_late or mood == "sleepy" or energy <= 0.28:
        return _build_spec(doc, "StarlitQuietNight", inten, thermal, asmr_clamp=False)
    if is_focus_work or mood == "focused":
        pid = "CrispSnowCalm" if focus_min >= 15.0 else "SereneClear"
        return _build_spec(doc, pid, inten, thermal, asmr_clamp=False)
    if is_evening or is_break or mood == "cozy":
        return _build_spec(doc, "WarmHearthUnwind", inten, thermal, asmr_clamp=False)
    if mood in ("joyful", "playful") or sentiment >= 0.72:
        return _build_spec(doc, "GoldenSakuraFinish", inten, thermal, asmr_clamp=False)
    return _build_spec(doc, "SereneClear", inten, thermal, asmr_clamp=False)


def _step_hysteresis(state, candidate, now_epoch, dt, auto_enabled, manual_lock, hyst=300.0, dwell=20.0):
    safe_hyst = max(300.0, hyst)
    if not auto_enabled or manual_lock:
        state["pending"] = state["active"]
        state["dwell"] = 0.0
        return False
    if candidate == state["active"]:
        state["pending"] = state["active"]
        state["dwell"] = 0.0
        return False
    if candidate != state["pending"]:
        state["pending"] = candidate
        state["dwell"] = max(0.0, dt)
    else:
        state["dwell"] += max(0.0, dt)
    if (now_epoch - state["last_epoch"]) >= safe_hyst and state["dwell"] >= dwell:
        state["active"] = candidate
        state["pending"] = candidate
        state["dwell"] = 0.0
        state["last_epoch"] = now_epoch
        return True
    return False


def test_c14_preset_tints_within_18pct_and_solver_golden_vectors():
    doc = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert doc["feature_id"] == "C14"
    assert doc["hysteresis_min_seconds"] == 300.0
    assert len(doc["preset_definitions"]) == 6

    for p in doc["preset_definitions"]:
        for ch in p["tint"]:
            assert 0.82 <= ch <= 1.18, f"Preset {p['id']} tint channel {ch} exceeds +/-18% clamp"

    assert len(doc["solver_cases"]) == 8
    for case in doc["solver_cases"]:
        got = _evaluate(doc, case["input"])
        assert got["preset"] == case["expected_preset"], case["name"]
        assert got["weather"] == case["expected_weather"], case["name"]
        assert abs(got["density"] - case["expected_density"]) < 1e-4, f"{case['name']} density={got['density']}"
        assert abs(got["rain_audio"] - case["expected_rain_audio"]) < 1e-4, f"{case['name']} rain_audio={got['rain_audio']}"
        for ch in got["tint"]:
            assert 0.82 <= ch <= 1.18


def test_c14_hysteresis_300s_dwell_and_manual_lock_sequence():
    doc = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    seq = doc["hysteresis_sequence"]
    state = {
        "active": seq["initial_preset"],
        "pending": seq["initial_preset"],
        "dwell": 0.0,
        "last_epoch": seq["initial_transition_epoch"],
    }
    for i, step in enumerate(seq["steps"]):
        switched = _step_hysteresis(
            state,
            step["candidate"],
            step["now_epoch"],
            step["dt"],
            step["auto_enabled"],
            step["manual_lock"],
            hyst=doc["hysteresis_min_seconds"],
            dwell=doc["dwell_seconds"],
        )
        assert switched is step["expected_switched"], f"Step {i} ({step['note']}): switched={switched}"
        assert state["active"] == step["expected_active"], f"Step {i} ({step['note']}): active={state['active']}"


def test_c14_workspace_guardrails_intact():
    vrm = REPO_ROOT / "android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm"
    sha = hashlib.sha256(vrm.read_bytes()).hexdigest().upper()
    assert sha == "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF"

    urp = (REPO_ROOT / "unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs").read_text(encoding="utf-8")
    baselines = re.findall(r"public const .*? (Baseline\w+)\s*=", urp)
    assert len(baselines) == 11

    vm_lines = len(
        (REPO_ROOT / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
        .read_text(encoding="utf-8")
        .splitlines()
    )
    assert vm_lines < 1350, f"MainScreenViewModel.kt exceeded 1350 lines ({vm_lines})"

    ui_root = REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/UI"
    for cs in ui_root.rglob("*.cs"):
        assert "DllImport" not in cs.read_text(encoding="utf-8"), f"DllImport forbidden in {cs}"

    ui_main_lines = len((ui_root / "DesktopCompanionUi.cs").read_text(encoding="utf-8").splitlines())
    assert ui_main_lines < 650, f"DesktopCompanionUi.cs exceeded 650 lines ({ui_main_lines})"
