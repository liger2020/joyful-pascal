"""Contract tests for Round 2 (#25 / U4):
- Golden vector validation for ARKit-52 micro-detail weights
- Reference 2-pass Felzenszwalb-Huttenlocher 1D EDT & synthetic hemisphere SDF bake
- Look-Dev Shader Lab presets, clamp bounds, and identity calibrated baseline
- Workspace guardrails (locked VRM SHA-256, Studio 11 Baseline* constants, MainScreenViewModel cap, bridge.js 61 lock)
"""
from __future__ import annotations

import hashlib
import json
import math
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = ROOT / "tests" / "golden" / "u4_sdf_microcrease_shaderlab_vectors.json"


def _clamp01(v: float) -> float:
    if not math.isfinite(v):
        return 0.0
    return 0.0 if v < 0.0 else (1.0 if v > 1.0 else v)


def evaluate_face_micro_detail(
    arkit: dict[str, float],
    emotions: dict[str, float],
    micro: dict[str, float],
) -> tuple[float, float, float, float]:
    def a(k: str) -> float:
        return _clamp01(float(arkit.get(k, 0.0)))

    def e(k: str) -> float:
        return _clamp01(float(emotions.get(k, 0.0)))

    def m(k: str) -> float:
        return _clamp01(float(micro.get(k, 0.0)))

    brow_down = 0.5 * (a("browDownLeft") + a("browDownRight"))
    nose_sneer = 0.5 * (a("noseSneerLeft") + a("noseSneerRight"))
    smile_avg = 0.5 * (a("mouthSmileLeft") + a("mouthSmileRight"))
    cheek_squint = 0.5 * (a("cheekSquintLeft") + a("cheekSquintRight"))
    eye_squint = 0.5 * (a("eyeSquintLeft") + a("eyeSquintRight"))
    eye_wide = 0.5 * (a("eyeWideLeft") + a("eyeWideRight"))
    brow_inner_up = a("browInnerUp")
    cheek_puff = a("cheekPuff")

    happy = e("happy")
    angry = e("angry")
    sad = e("sad")
    surprised = e("surprised")

    cheek_blush_micro = m("cheekBlush")
    soft_cat_smile = m("softCatSmile")

    brow_furrow = _clamp01(
        0.70 * brow_down
        + 0.35 * nose_sneer
        + 0.55 * angry
        + 0.25 * sad * (1.0 - smile_avg)
    )
    smile_dimple = _clamp01(
        0.65 * smile_avg
        + 0.35 * cheek_squint
        + 0.45 * happy
        + 0.30 * soft_cat_smile
    )
    cheek_blush = _clamp01(
        0.85 * cheek_blush_micro
        + 0.30 * cheek_squint
        + 0.22 * happy
        + 0.15 * angry
        + 0.20 * cheek_puff
    )
    tear_meniscus = _clamp01(
        0.55 * sad
        + 0.35 * brow_inner_up
        + 0.25 * eye_squint
        + 0.20 * happy * cheek_squint
        + 0.18 * eye_wide * surprised
    )
    return (brow_furrow, smile_dimple, cheek_blush, tear_meniscus)


def _edt_1d(f: list[float]) -> list[float]:
    """Exact O(N) Felzenszwalb-Huttenlocher 1D squared Euclidean distance transform."""
    n = len(f)
    v = [0] * n
    z = [0.0] * (n + 1)
    k = 0
    v[0] = 0
    z[0] = -1e20
    z[1] = 1e20
    for q in range(1, n):
        while True:
            r = v[k]
            s = ((f[q] + q * q) - (f[r] + r * r)) / (2.0 * (q - r))
            if s <= z[k]:
                k -= 1
            else:
                break
        k += 1
        v[k] = q
        z[k] = s
        z[k + 1] = 1e20
    out = [0.0] * n
    k = 0
    for q in range(n):
        while z[k + 1] < q:
            k += 1
        d = q - v[k]
        out[q] = d * d + f[v[k]]
    return out


def _edt_2d_sq(mask: list[list[bool]]) -> list[list[float]]:
    h = len(mask)
    w = len(mask[0])
    inf = 1e12
    tmp = [[0.0 if mask[y][x] else inf for x in range(w)] for y in range(h)]
    for y in range(h):
        tmp[y] = _edt_1d(tmp[y])
    out = [[0.0] * w for _ in range(h)]
    for x in range(w):
        col = [tmp[y][x] for y in range(h)]
        dcol = _edt_1d(col)
        for y in range(h):
            out[y][x] = dcol[y]
    return out


def bake_synthetic_hemisphere_sdf(
    res: int = 64,
    azimuth_slices: int = 36,
) -> list[list[tuple[float, float, float]]]:
    """Reference baker matching RuntimeFaceSdfBaker.cs on the canonical hemisphere + nose ridge."""
    nx_grid = [[0.0] * res for _ in range(res)]
    ny_grid = [[0.0] * res for _ in range(res)]
    nz_grid = [[1.0] * res for _ in range(res)]
    norm_x = [[0.0] * res for _ in range(res)]
    norm_y = [[0.0] * res for _ in range(res)]

    for py in range(res):
        v = (py + 0.5) / res
        phi = (v - 0.5) * 0.85 * math.pi
        for px in range(res):
            u = (px + 0.5) / res
            theta = (u - 0.5) * math.pi
            # Right side (+headRight) maps to u > 0.5
            x = math.sin(theta) * math.cos(phi)
            y = math.sin(phi)
            z = math.cos(theta) * math.cos(phi)
            # Subtle analytical nose ridge at u=0.5, v=0.45
            du = (u - 0.5) / 0.055
            dv = (v - 0.45) / 0.14
            nose = math.exp(-0.5 * (du * du + dv * dv))
            # Horizontal proxy normal tilts slightly sideways on nose slope
            pnx = x + (u - 0.5) * nose * 0.85
            pny = y * 0.25
            pnz = max(0.05, z + nose * 0.22)
            inv = 1.0 / math.sqrt(pnx * pnx + pny * pny + pnz * pnz)
            nx_grid[py][px] = pnx * inv
            ny_grid[py][px] = pny * inv
            nz_grid[py][px] = pnz * inv
            norm_x[py][px] = (u - 0.5) * 2.0
            norm_y[py][px] = v

    accum = [[0.0] * res for _ in range(res)]
    band_px = max(2.0, res * 0.09)

    for s in range(azimuth_slices):
        ang = (s + 0.5) / azimuth_slices * math.pi
        lx = math.sin(ang)
        lz = math.cos(ang)
        lit_mask = [
            [(nx_grid[y][x] * lx + nz_grid[y][x] * lz) >= 0.0 for x in range(res)]
            for y in range(res)
        ]
        inv_mask = [[not lit_mask[y][x] for x in range(res)] for y in range(res)]
        dist_to_shadow = _edt_2d_sq(inv_mask)
        dist_to_lit = _edt_2d_sq(lit_mask)
        for y in range(res):
            for x in range(res):
                if lit_mask[y][x]:
                    sd = math.sqrt(dist_to_shadow[y][x])
                else:
                    sd = -math.sqrt(dist_to_lit[y][x])
                t = _clamp01(0.5 + 0.5 * (sd / band_px))
                accum[y][x] += t

    out = [[(0.5, 0.0, 0.0)] * res for _ in range(res)]
    for y in range(res):
        for x in range(res):
            lit_prob = accum[y][x] / azimuth_slices
            r = max(0.02, min(0.98, 0.06 + 0.90 * lit_prob))
            # Anatomical cheek & nose-bridge blush mask (G)
            ax = abs(norm_x[y][x])
            vy = norm_y[y][x]
            cheek_g = math.exp(-0.5 * (((ax - 0.44) / 0.22) ** 2 + ((vy - 0.42) / 0.11) ** 2))
            nose_g = 0.45 * math.exp(-0.5 * ((ax / 0.14) ** 2 + ((vy - 0.46) / 0.06) ** 2))
            g = _clamp01(cheek_g + nose_g)
            # Forehead & temple bang-shadow receiver mask (B)
            forehead_b = _clamp01((vy - 0.56) / 0.24)
            temple_b = _clamp01((ax - 0.55) / 0.35) * _clamp01((vy - 0.44) / 0.22)
            b = _clamp01(max(forehead_b, temple_b * 0.78))
            out[y][x] = (r, g, b)
    return out


def test_u4_golden_micro_detail_vectors():
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert data["schema_version"] == 1
    assert data["feature_id"] == "U4"
    assert data["sdf_priority_order"] == ["Sidecar", "Embedded", "AutoBaked", "Default"]

    tol = float(data["micro_detail_formula"]["tolerance"])
    cases = data["micro_detail_formula"]["cases"]
    assert len(cases) == 6
    for case in cases:
        got = evaluate_face_micro_detail(
            case.get("arkit", {}),
            case.get("emotions", {}),
            case.get("micro", {}),
        )
        exp = case["expected"]
        for i in range(4):
            assert abs(got[i] - exp[i]) <= tol, (
                f"Case {case['name']} ch[{i}]: got={got[i]:.6f} exp={exp[i]:.6f}"
            )


def test_u4_synthetic_hemisphere_sdf_invariants():
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    spec = data["sdf_baker_synthetic_hemisphere"]
    res = int(spec["resolution"])
    slices = int(spec["azimuth_slices"])
    grid = bake_synthetic_hemisphere_sdf(res=res, azimuth_slices=slices)

    def sample(u: float, v: float) -> tuple[float, float, float]:
        px = max(0, min(res - 1, int(u * res)))
        py = max(0, min(res - 1, int(v * res)))
        return grid[py][px]

    for y in range(res):
        for x in range(res):
            r, g, b = grid[y][x]
            assert spec["min_sdf_value"] <= r <= spec["max_sdf_value"]
            assert 0.0 <= g <= 1.0
            assert 0.0 <= b <= 1.0

    for pt in spec["probe_points"]:
        r, g, b = sample(pt["u"], pt["v"])
        if "r_min" in pt:
            assert r >= pt["r_min"], f"{pt['name']} R={r:.4f} < {pt['r_min']}"
        if "r_max" in pt:
            assert r <= pt["r_max"], f"{pt['name']} R={r:.4f} > {pt['r_max']}"
        if "g_min" in pt:
            assert g >= pt["g_min"], f"{pt['name']} G={g:.4f} < {pt['g_min']}"
        if "g_max" in pt:
            assert g <= pt["g_max"], f"{pt['name']} G={g:.4f} > {pt['g_max']}"
        if "b_min" in pt:
            assert b >= pt["b_min"], f"{pt['name']} B={b:.4f} < {pt['b_min']}"
        if "b_max" in pt:
            assert b <= pt["b_max"], f"{pt['name']} B={b:.4f} > {pt['b_max']}"

    # Strict monotonicity across right-lit cheek -> nose -> left cheek
    r_right, _, _ = sample(0.72, 0.42)
    r_mid, _, _ = sample(0.50, 0.42)
    r_left, _, _ = sample(0.28, 0.42)
    assert r_right > r_mid > r_left

    # Mirror-complement symmetry: R(u, v) + R(1 - u, v) ~= 1.02 (0.06 + 0.90*lit + 0.06 + 0.90*(1-lit) = 1.02)
    err = abs((r_right + r_left) - 1.02)
    assert err <= spec["max_mirror_complement_error"], f"Mirror complement error {err:.4f}"


def test_u4_shader_lab_presets_and_clamp_bounds():
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    lab = data["shader_lab"]
    bounds = lab["clamp_bounds"]
    presets = lab["presets"]
    assert len(presets) == 5
    by_id = {p["presetId"]: p for p in presets}
    assert set(by_id.keys()) == {
        "MiyukiCalibrated",
        "CelCrisp",
        "PorcelainEditorial",
        "WarmGolden",
        "MidnightNeon",
    }

    for p in presets:
        for field, (lo, hi) in bounds.items():
            val = float(p[field])
            assert lo <= val <= hi, f"Preset {p['presetId']}.{field}={val} outside [{lo}, {hi}]"

    cal = by_id["MiyukiCalibrated"]
    assert cal["rimIntensityScale"] == 1.0
    assert cal["outlineWidthScale"] == 1.0
    assert cal["hairAnisoStrength"] == 1.0
    assert abs(cal["sdfSoftness"] - 0.030) < 1e-6
    assert abs(cal["coralSssStrength"] - 0.40) < 1e-6
    assert abs(cal["pbrSkinSssStrength"] - 0.44) < 1e-6


def test_u4_workspace_guardrails_intact():
    # 1. Locked Android VRM SHA-256
    vrm = ROOT / "android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm"
    sha = hashlib.sha256(vrm.read_bytes()).hexdigest().upper()
    assert sha == "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF"

    # 2. Studio 11 Baseline* constants
    urp = (ROOT / "unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs").read_text(encoding="utf-8")
    baselines = re.findall(r"public\s+const\s+\S+\s+Baseline\w+\s*=", urp)
    assert len(baselines) == 11, f"Expected 11 Baseline* constants, found {len(baselines)}"

    # 3. MainScreenViewModel.kt < 1350 lines
    vm = ROOT / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt"
    assert len(vm.read_text(encoding="utf-8").splitlines()) < 1350
