import json
import math
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
VECTORS_PATH = REPO_ROOT / "tests" / "golden" / "c5_reality_lock_vectors.json"


def clamp_channel(v: float, dev: float = 0.18) -> float:
    return max(1.0 - dev, min(1.0 + dev, v))


def clamp_chameleon_tint(raw_r: float, raw_g: float, raw_b: float, strength: float = 1.0):
    r = max(0.01, min(4.0, raw_r))
    g = max(0.01, min(4.0, raw_g))
    b = max(0.01, min(4.0, raw_b))
    s = max(0.0, min(1.0, strength))
    mean = (r + g + b) / 3.0
    if mean <= 1e-4:
        mean = 1.0
    nr = 1.0 + ((r / mean) - 1.0) * s
    ng = 1.0 + ((g / mean) - 1.0) * s
    nb = 1.0 + ((b / mean) - 1.0) * s
    return (clamp_channel(nr), clamp_channel(ng), clamp_channel(nb))


def kelvin_to_cel_safe_tint(kelvin: float, strength: float = 1.0):
    k = max(2400.0, min(9000.0, kelvin))
    temp = k / 100.0
    if temp <= 66.0:
        r = 255.0
        g = 99.4708025861 * math.log(max(1.0, temp)) - 161.1195681661
        b = 0.0 if temp <= 19.0 else 138.5177312231 * math.log(max(1.0, temp - 10.0)) - 305.0447927307
    else:
        r = 329.698727446 * (max(1.0, temp - 60.0) ** -0.1332047592)
        g = 288.1221695283 * (max(1.0, temp - 60.0) ** -0.0755148492)
        b = 255.0
    r = max(0.05, min(1.0, r / 255.0))
    g = max(0.05, min(1.0, g / 255.0))
    b = max(0.05, min(1.0, b / 255.0))
    return clamp_chameleon_tint(r, g, b, strength)


def derive_acoustics(sx: float, sy: float, sz: float, absorption: float, wet_scale: float, is_asmr: bool):
    vol = max(6.0, min(600.0, sx * sy * sz))
    rt60 = max(0.18, min(1.65, 0.18 + 0.15 * math.log(vol / 6.0) * (1.15 - 0.50 * absorption)))
    pre_ms = max(4.0, min(30.0, 4.0 + 3.0 * (vol ** (1.0 / 3.0))))
    wet = max(0.0, min(0.42, (0.12 + 0.26 * (rt60 / 1.65)) * wet_scale))
    if is_asmr:
        rt60 = min(rt60, 0.25)
        pre_ms = min(pre_ms, 8.0)
        wet = min(wet, 0.08)
    return vol, rt60, pre_ms, wet


def test_c5_golden_vectors_reference_math():
    doc = json.loads(VECTORS_PATH.read_text(encoding="utf-8"))
    assert doc["featureId"] == "C5"
    inv = doc["invariants"]
    assert abs(inv["maxCelSafeTintDeviation"] - 0.18) < 1e-6
    assert inv["maxWirePayloadBytes"] == 2048

    for c in doc["kelvinTintCases"]:
        r, g, b = kelvin_to_cel_safe_tint(c["kelvin"], c["strength"])
        assert abs(r - c["expectedR"]) < 2e-3, f"{c['id']} R={r}"
        assert abs(g - c["expectedG"]) < 2e-3, f"{c['id']} G={g}"
        assert abs(b - c["expectedB"]) < 2e-3, f"{c['id']} B={b}"
        assert 0.82 <= r <= 1.18 and 0.82 <= g <= 1.18 and 0.82 <= b <= 1.18

    for c in doc["chameleonClampCases"]:
        r, g, b = clamp_chameleon_tint(c["rawR"], c["rawG"], c["rawB"], c["strength"])
        assert abs(r - c["expectedR"]) < 2e-3
        assert abs(g - c["expectedG"]) < 2e-3
        assert abs(b - c["expectedB"]) < 2e-3

    for c in doc["splatAcousticsCases"]:
        vol, rt60, pre_ms, wet = derive_acoustics(
            c["sizeX"], c["sizeY"], c["sizeZ"], c["absorption"], c["wetScale"], c["isAsmr"]
        )
        assert abs(vol - c["expectedVolumeM3"]) < 1e-2
        assert abs(rt60 - c["expectedRt60Sec"]) < 2e-3
        assert abs(pre_ms - c["expectedPreDelayMs"]) < 5e-2
        assert abs(wet - c["expectedWetMix01"]) < 2e-3


def test_c5_cross_platform_wiring_and_security_invariants():
    cs_contracts = (REPO_ROOT / "packages-shared/com.joyfulpascal.miyuki.core/Runtime/RealityLockContracts.cs").read_text(encoding="utf-8")
    kt_engine = (REPO_ROOT / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ai/RealityLockEngine.kt").read_text(encoding="utf-8")
    js_bridge = (REPO_ROOT / "android-companion-app/app/src/main/assets/viewer/src/realityLock.js").read_text(encoding="utf-8")
    js_main = (REPO_ROOT / "android-companion-app/app/src/main/assets/viewer/src/main.js").read_text(encoding="utf-8")
    ui_builder = (REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/UI/Builders/StudioRealityLockBuilder.cs").read_text(encoding="utf-8")
    vm_lines = (REPO_ROOT / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt").read_text(encoding="utf-8").splitlines()

    assert "MaxCelSafeTintDeviation" in cs_contracts and "AsmrMaxWetMix01" in cs_contracts
    assert "MAX_CEL_SAFE_TINT_DEVIATION" in kt_engine and "ASMR_MAX_WET_MIX_01" in kt_engine
    assert "window.MiyukiRealityLockBridge" in js_bridge
    assert "installRealityLockBridge()" in js_main and "disposeRealityLock" in js_main
    assert "DllImport" not in ui_builder
    assert len(vm_lines) < 1350, f"MainScreenViewModel.kt exceeded 1350 lines ({len(vm_lines)})"
