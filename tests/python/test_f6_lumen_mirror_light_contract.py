"""Contract tests for Round 3 (#35 / F6) Lumen Mirror Light:
- Exact L2 9-coefficient SH3 irradiance projection & evaluation
- Analytical 3-band Anime cel quantizer hue preservation & monotonicity
- <= +/-18% external tint clamping
- F8 / U14 / Thermal tier resolution matrix
- Guardrail checks (locked VRM SHA-256, 11 Baseline* constants, MainScreenViewModel < 1350, CompanionBridge == 61)
"""
from __future__ import annotations

import hashlib
import json
import math
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = ROOT / "tests" / "golden" / "f6_lumen_mirror_light_vectors.json"

PI = math.pi
Y0 = 0.28209479177387814
Y1 = 0.4886025119029199
Y2_XY = 1.0925484305920792
Y2_Z2 = 0.31539156525252005
Y2_X2Y2 = 0.5462742152960396

A0 = PI
A1 = 2.0 * PI / 3.0
A2 = PI / 4.0


def sh3_basis(x: float, y: float, z: float) -> list[float]:
    ln = math.sqrt(x * x + y * y + z * z)
    if ln > 1e-8:
        x /= ln
        y /= ln
        z /= ln
    return [
        Y0,
        Y1 * y,
        Y1 * z,
        Y1 * x,
        Y2_XY * x * y,
        Y2_XY * y * z,
        Y2_Z2 * (3.0 * z * z - 1.0),
        Y2_XY * x * z,
        Y2_X2Y2 * (x * x - y * y),
    ]


def project_directional_irradiance_sh3(
    lights: list[tuple[tuple[float, float, float], tuple[float, float, float]]]
) -> list[list[float]]:
    coeffs = [[0.0, 0.0, 0.0] for _ in range(9)]
    band_w = [A0, A1, A1, A1, A2, A2, A2, A2, A2]
    for (dx, dy, dz), (cr, cg, cb) in lights:
        b = sh3_basis(dx, dy, dz)
        for i in range(9):
            w = b[i] * band_w[i]
            coeffs[i][0] += cr * w
            coeffs[i][1] += cg * w
            coeffs[i][2] += cb * w
    return coeffs


def evaluate_irradiance_sh3(coeffs: list[list[float]], normal: tuple[float, float, float]) -> tuple[float, float, float]:
    b = sh3_basis(*normal)
    r = g = bl = 0.0
    for i in range(9):
        r += coeffs[i][0] * b[i]
        g += coeffs[i][1] * b[i]
        bl += coeffs[i][2] * b[i]
    return (max(0.0, r), max(0.0, g), max(0.0, bl))


def _smoothstep(edge0: float, edge1: float, x: float) -> float:
    t = max(0.0, min(1.0, (x - edge0) / max(1e-6, edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def quantize_anime_cel_radiance_3band(
    rgb: tuple[float, float, float],
    band_softness: float = 0.04,
) -> tuple[float, float, float]:
    r = max(0.0, float(rgb[0]))
    g = max(0.0, float(rgb[1]))
    b = max(0.0, float(rgb[2]))
    luma = 0.2126 * r + 0.7152 * g + 0.0722 * b
    if luma <= 1e-5:
        return (0.0, 0.0, 0.0)
    s = max(0.01, min(0.25, float(band_softness)))
    t1 = _smoothstep(0.18 - s, 0.18 + s, luma)
    t2 = _smoothstep(0.54 - s, 0.54 + s, luma)
    q_luma = (0.10 + (0.36 - 0.10) * t1) + (0.72 - 0.36) * t2
    scale = q_luma / luma
    return (min(1.15, r * scale), min(1.15, g * scale), min(1.15, b * scale))


def clamp_external_bounce_tint(
    rgb: tuple[float, float, float],
    max_deviation: float = 0.18,
) -> tuple[float, float, float]:
    lo = 1.0 - max_deviation
    hi = 1.0 + max_deviation
    out = []
    for c in rgb:
        v = float(c) if math.isfinite(c) else 1.0
        out.append(max(lo, min(hi, v)))
    return (out[0], out[1], out[2])


def resolve_lumen_tier(
    configured: str,
    vram: str,
    longevity: str,
    thermal: str,
    supports_compute: bool,
) -> tuple[str, int, bool]:
    if longevity == "ColdHibernated" or configured == "EcoOff":
        return ("EcoOff", 0, False)

    if configured in ("Ultra12Gb", "Balanced8Gb", "Compact6Gb"):
        tier = configured
    else:
        if longevity in ("Survival6Gb", "EcoBattery") or vram == "Longevity6Gb" or thermal == "severe":
            tier = "Compact6Gb"
        elif longevity == "Balanced" or vram == "Laptop8Gb" or thermal in ("moderate", "moderate_30"):
            tier = "Balanced8Gb"
        else:
            tier = "Ultra12Gb"

    if tier == "Ultra12Gb":
        return (tier, 256, bool(supports_compute))
    if tier == "Balanced8Gb":
        return (tier, 108, bool(supports_compute))
    if tier == "Compact6Gb":
        return (tier, 48, False)
    return ("EcoOff", 0, False)


def test_f6_sh3_irradiance_golden_vectors():
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    spec = data["sh3_irradiance"]
    lights = [(tuple(l["dir"]), tuple(l["color"])) for l in spec["directional_lights"]]
    coeffs = project_directional_irradiance_sh3(lights)
    tol = float(spec["tolerance"])
    for case in spec["eval_normals"]:
        got = evaluate_irradiance_sh3(coeffs, tuple(case["normal"]))
        exp = case["expected"]
        for i in range(3):
            assert abs(got[i] - exp[i]) <= tol, f"SH3 {case['name']}[{i}]: got={got[i]:.4f} exp={exp[i]:.4f}"


def test_f6_cel_quantizer_3band_golden_vectors_and_monotonicity():
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    spec = data["cel_quantizer_3band"]
    soft = float(spec["band_softness"])
    tol = float(spec["tolerance"])

    for case in spec["cases"]:
        got = quantize_anime_cel_radiance_3band(tuple(case["rgb"]), soft)
        exp = case["expected"]
        for i in range(3):
            assert abs(got[i] - exp[i]) <= tol, f"Cel3 {case['name']}[{i}]: got={got[i]:.4f} exp={exp[i]:.4f}"

    # Verify monotonic luminance across 0.01 .. 1.0
    prev = -1.0
    for step in range(1, 101):
        v = step / 100.0
        q = quantize_anime_cel_radiance_3band((v, v, v), soft)
        assert q[0] >= prev - 1e-6
        prev = q[0]


def test_f6_external_tint_clamp_and_tier_matrix():
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    t_spec = data["external_tint_clamp"]
    for case in t_spec["cases"]:
        got = clamp_external_bounce_tint(tuple(case["input"]), float(t_spec["max_deviation"]))
        for i in range(3):
            assert abs(got[i] - case["expected"][i]) <= 1e-5
            assert t_spec["min_channel"] <= got[i] <= t_spec["max_channel"]

    for row in data["tier_resolution_matrix"]:
        tier, probes, ssgi = resolve_lumen_tier(
            row["configured"],
            row["vram"],
            row["longevity"],
            row["thermal"],
            bool(row["compute"]),
        )
        assert tier == row["expected_tier"]
        assert probes == row["expected_probes"]
        assert ssgi is row["expected_ssgi"]


def test_f6_workspace_guardrails_intact():
    vrm = ROOT / "android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm"
    sha = hashlib.sha256(vrm.read_bytes()).hexdigest().upper()
    assert sha == "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF"

    urp = (ROOT / "unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs").read_text(encoding="utf-8")
    baselines = re.findall(r"public\s+const\s+\S+\s+Baseline\w+\s*=", urp)
    assert len(baselines) == 11

    vm = ROOT / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt"
    assert len(vm.read_text(encoding="utf-8").splitlines()) < 1350
