"""Contract tests for Round 3 #11 (U16) Non-Linear AI MV & Cinematic Photo Studio 2.0.

Validates:
1. Golden vectors in tests/golden/u16_cinema_mv_photo2_vectors.json:
   - Centripetal Catmull-Rom (alpha=0.5) multi-keyframe spline + hardCut shot-chain splitting.
   - Active mid-song CinemaCueEvent resolution (persistent + finite duration cues).
   - Rec.709 linear -> Rec.2020 linear -> ST.2084 PQ (203 nits diffuse white, rgb48le 16-bit LE).
   - Mertens well-exposedness + saturation + local contrast HDR bracket fusion.
   - Deterministic aspect-ratio center crops (16:9, 9:16, 1:1, 2.39:1).
2. Shared Core C# timeline contracts & evaluator structural parity.
"""

from __future__ import annotations

import json
import math
from pathlib import Path

import pytest


REPO_ROOT = Path(__file__).resolve().parent.parent.parent
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "u16_cinema_mv_photo2_vectors.json"


def _load_golden() -> dict:
    assert GOLDEN_PATH.exists(), f"Missing golden vector file: {GOLDEN_PATH}"
    return json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))


def _v_sub(a, b):
    return [a[0] - b[0], a[1] - b[1], a[2] - b[2]]


def _v_add(a, b):
    return [a[0] + b[0], a[1] + b[1], a[2] + b[2]]


def _v_lerp(a, b, w):
    return [a[i] * (1.0 - w) + b[i] * w for i in range(3)]


def _knot_step(a, b, alpha=0.5):
    d = _v_sub(b, a)
    dsq = d[0] * d[0] + d[1] * d[1] + d[2] * d[2]
    if dsq < 1e-10:
        return 1e-3
    return max(1e-4, dsq ** (alpha * 0.5))


def _safe_lerp(a, b, t_a, t_b, t):
    denom = t_b - t_a
    if abs(denom) < 1e-6:
        return list(a)
    return _v_lerp(a, b, (t - t_a) / denom)


def _eval_centripetal(p0, p1, p2, p3, t01, alpha=0.5):
    t01 = max(0.0, min(1.0, t01))
    t0 = 0.0
    t1 = t0 + _knot_step(p0, p1, alpha)
    t2 = t1 + _knot_step(p1, p2, alpha)
    t3 = t2 + _knot_step(p2, p3, alpha)
    t = t1 + (t2 - t1) * t01
    a1 = _safe_lerp(p0, p1, t0, t1, t)
    a2 = _safe_lerp(p1, p2, t1, t2, t)
    a3 = _safe_lerp(p2, p3, t2, t3, t)
    b1 = _safe_lerp(a1, a2, t0, t2, t)
    b2 = _safe_lerp(a2, a3, t1, t3, t)
    return _safe_lerp(b1, b2, t1, t2, t)


def _eval_timeline(keyframes, beat):
    kfs = sorted(keyframes, key=lambda k: k["beat"])
    chains = []
    cur = [kfs[0]]
    for k in kfs[1:]:
        if k.get("hardCut", False):
            chains.append(cur)
            cur = [k]
        else:
            cur.append(k)
    chains.append(cur)

    active_idx = 0
    for ci, ch in enumerate(chains):
        if beat >= ch[0]["beat"] - 1e-6:
            active_idx = ci
        else:
            break
    ch = chains[active_idx]
    is_hard_cut = active_idx > 0 and abs(beat - ch[0]["beat"]) <= 1e-4

    if len(ch) == 1 or beat <= ch[0]["beat"]:
        k = ch[0]
        return {**k, "shotChainIndex": active_idx, "isHardCutEntry": is_hard_cut}
    if beat >= ch[-1]["beat"]:
        k = ch[-1]
        return {**k, "shotChainIndex": active_idx, "isHardCutEntry": is_hard_cut}

    seg_idx = 0
    for i in range(len(ch) - 1):
        if ch[i]["beat"] <= beat <= ch[i + 1]["beat"]:
            seg_idx = i
            break
    k1, k2 = ch[seg_idx], ch[seg_idx + 1]
    span = k2["beat"] - k1["beat"]
    local_t = 0.0 if span <= 1e-6 else max(0.0, min(1.0, (beat - k1["beat"]) / span))

    if len(ch) == 2:
        pos = _v_lerp(k1["position"], k2["position"], local_t)
        tgt = _v_lerp(k1["target"], k2["target"], local_t)
    else:
        p1, p2 = k1["position"], k2["position"]
        p0 = ch[seg_idx - 1]["position"] if seg_idx > 0 else _v_add(p1, _v_sub(p1, p2))
        p3 = ch[seg_idx + 2]["position"] if seg_idx + 2 < len(ch) else _v_add(p2, _v_sub(p2, p1))
        pos = _eval_centripetal(p0, p1, p2, p3, local_t, 0.5)
        t1, t2 = k1["target"], k2["target"]
        t0 = ch[seg_idx - 1]["target"] if seg_idx > 0 else _v_add(t1, _v_sub(t1, t2))
        t3 = ch[seg_idx + 2]["target"] if seg_idx + 2 < len(ch) else _v_add(t2, _v_sub(t2, t1))
        tgt = _eval_centripetal(t0, t1, t2, t3, local_t, 0.5)

    s = local_t * local_t * (3.0 - 2.0 * local_t)
    return {
        "position": pos,
        "target": tgt,
        "fov": k1["fov"] + (k2["fov"] - k1["fov"]) * s,
        "rollDeg": k1["rollDeg"] + (k2["rollDeg"] - k1["rollDeg"]) * s,
        "aperture": k1["aperture"] + (k2["aperture"] - k1["aperture"]) * s,
        "focusDistance": k1["focusDistance"] + (k2["focusDistance"] - k1["focusDistance"]) * s,
        "focalLength": k1["focalLength"] + (k2["focalLength"] - k1["focalLength"]) * s,
        "bokehEnabled": k1["bokehEnabled"],
        "autoFocusEye": k1["autoFocusEye"],
        "shotChainIndex": active_idx,
        "isHardCutEntry": is_hard_cut,
    }


def _eval_active_cues(events, beat):
    ordered = sorted(events, key=lambda e: e["beat"])
    active = {}
    for ev in ordered:
        if ev["beat"] > beat + 1e-6:
            break
        dur = ev.get("durationBeats", 0.0)
        if dur <= 0.0 or beat < ev["beat"] + dur - 1e-6:
            active[ev["kind"]] = ev["payload"]
    return active


def test_u16_golden_timeline_spline_and_hard_cut():
    doc = _load_golden()
    kfs = doc["timeline"]["keyframes"]
    for q in doc["timeline"]["queries"]:
        actual = _eval_timeline(kfs, q["beat"])
        exp = q["expected"]
        assert actual["shotChainIndex"] == exp["shotChainIndex"]
        assert actual["isHardCutEntry"] == exp["isHardCutEntry"]
        assert actual["bokehEnabled"] == exp["bokehEnabled"]
        assert actual["autoFocusEye"] == exp["autoFocusEye"]
        for i in range(3):
            assert math.isclose(actual["position"][i], exp["position"][i], abs_tol=1e-4)
            assert math.isclose(actual["target"][i], exp["target"][i], abs_tol=1e-4)
        for field in ("fov", "rollDeg", "aperture", "focusDistance", "focalLength"):
            assert math.isclose(actual[field], exp[field], abs_tol=1e-4)

    # Ensure hard cut at beat 8.0 splits chains cleanly (no bleed from shot 0 into shot 1)
    before = _eval_timeline(kfs, 7.95)
    at_cut = _eval_timeline(kfs, 8.0)
    assert before["shotChainIndex"] == 0
    assert at_cut["shotChainIndex"] == 1
    assert at_cut["isHardCutEntry"] is True
    assert abs(before["position"][0] - at_cut["position"][0]) > 1.0


def test_u16_golden_mid_song_cues():
    doc = _load_golden()
    events = doc["cues"]["events"]
    for q in doc["cues"]["queries"]:
        active = _eval_active_cues(events, q["beat"])
        assert active == q["expectedKinds"], f"Mismatch at beat {q['beat']}: {active} != {q['expectedKinds']}"


def test_u16_golden_hdr10_pq_rec2020_rgb48le():
    doc = _load_golden()
    m = (
        (0.6274040, 0.3292820, 0.0433140),
        (0.0690970, 0.9195418, 0.0113612),
        (0.0163916, 0.0880134, 0.8955950),
    )
    m1 = 2610.0 / 16384.0
    m2 = (2523.0 / 4096.0) * 128.0
    c1 = 3424.0 / 4096.0
    c2 = (2413.0 / 4096.0) * 32.0
    c3 = (2392.0 / 4096.0) * 32.0

    # Matrix preserves achromatic white exactly
    for row in m:
        assert math.isclose(sum(row), 1.0, abs_tol=1e-7)

    for vec in doc["hdr10PqVectors"]:
        r7, g7, b7 = [max(0.0, c) for c in vec["linearRec709"]]
        scale = vec["diffuseWhiteNits"] / 10000.0
        rgb20 = [max(0.0, row[0] * r7 + row[1] * g7 + row[2] * b7) for row in m]
        for i in range(3):
            assert math.isclose(rgb20[i], vec["linearRec2020"][i], abs_tol=1e-4)
            y = max(0.0, min(1.0, rgb20[i] * scale))
            pq = 0.0 if y <= 0.0 else (((c1 + c2 * (y ** m1)) / (1.0 + c3 * (y ** m1))) ** m2)
            assert math.isclose(pq, vec["pqNormalized"][i], abs_tol=1e-4)
            u16 = max(0, min(65535, int(round(pq * 65535.0))))
            assert abs(u16 - vec["rgb48U16"][i]) <= 1
            assert vec["rgb48LeBytes"][i * 2] == (vec["rgb48U16"][i] & 0xFF)
            assert vec["rgb48LeBytes"][i * 2 + 1] == ((vec["rgb48U16"][i] >> 8) & 0xFF)

    # Sanity check reference white (203 nits -> PQ ~0.58068 -> ~38055) and 10000 nits ceiling (65535)
    white_vec = doc["hdr10PqVectors"][1]
    assert 37900 <= white_vec["rgb48U16"][0] <= 38200
    assert doc["hdr10PqVectors"][-1]["rgb48U16"] == [65535, 65535, 65535]


def test_u16_golden_mertens_hdr_fusion():
    doc = _load_golden()
    mf = doc["mertensFusion"]
    w, h = mf["width"], mf["height"]
    brackets = mf["brackets"]
    lumas = [[0.2126 * p[0] + 0.7152 * p[1] + 0.0722 * p[2] for p in fr] for fr in brackets]

    fused = []
    for y in range(h):
        for x in range(w):
            idx = y * w + x
            ws = []
            for k in range(len(brackets)):
                r, g, b = brackets[k][idx]
                we = math.exp(-0.5 * ((r - 0.5) / 0.2) ** 2) * math.exp(-0.5 * ((g - 0.5) / 0.2) ** 2) * math.exp(-0.5 * ((b - 0.5) / 0.2) ** 2)
                mu = (r + g + b) / 3.0
                sat = math.sqrt(((r - mu) ** 2 + (g - mu) ** 2 + (b - mu) ** 2) / 3.0)
                lum = lumas[k]
                c_val = lum[idx]
                l_val = lum[y * w + max(0, x - 1)]
                r_val = lum[y * w + min(w - 1, x + 1)]
                u_val = lum[max(0, y - 1) * w + x]
                d_val = lum[min(h - 1, y + 1) * w + x]
                contrast = abs(4.0 * c_val - l_val - r_val - u_val - d_val)
                wk = ((contrast + 1e-4) ** 0.35) * ((sat + 1e-4) ** 0.25) * ((we + 1e-4) ** 1.0) + 1e-6
                ws.append(wk)
            w_sum = sum(ws)
            fr = sum((ws[k] / w_sum) * brackets[k][idx][0] for k in range(len(brackets)))
            fg = sum((ws[k] / w_sum) * brackets[k][idx][1] for k in range(len(brackets)))
            fb = sum((ws[k] / w_sum) * brackets[k][idx][2] for k in range(len(brackets)))
            fused.append([fr, fg, fb])

    for i, exp in enumerate(mf["expectedFused"]):
        for ch in range(3):
            assert math.isclose(fused[i][ch], exp[ch], abs_tol=1e-4)

    # Shadow pixel (idx 0) lifted above EV0, blown highlight pixel (idx 2) recovered below EV0
    assert fused[0][0] > brackets[1][0][0] + 0.15
    assert fused[2][0] < brackets[1][2][0] - 0.15


def test_u16_golden_aspect_crop_rects():
    doc = _load_golden()
    for case in doc["aspectCropVectors"]:
        x, y, cw, ch = case["expectedRect"]
        assert x >= 0 and y >= 0
        assert x + cw <= case["srcWidth"]
        assert y + ch <= case["srcHeight"]
        assert cw % 2 == 0 and ch % 2 == 0
        assert abs((cw / float(ch)) - case["ratio"]) < 0.02


def test_u16_shared_core_files_present_and_meta_paired():
    core_rt = REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime"
    for name in (
        "MiyukiCinemaTimelineContracts.cs",
        "MiyukiCinemaTimelineEvaluator.cs",
        "BridgeCleanCaptureHelper.cs",
    ):
        assert (core_rt / name).exists(), f"Missing {name}"
        assert (core_rt / f"{name}.meta").exists(), f"Missing {name}.meta"
