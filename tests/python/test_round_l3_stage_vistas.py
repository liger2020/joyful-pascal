"""Regression tests for Round L3: 3-depth layered anime stage vistas, <4 MB GLB parity,
stage texture parity, procedural vista fallback, and Cozy Study Desk value-hierarchy config."""

from __future__ import annotations

import hashlib
import json
import struct
import sys
from pathlib import Path

import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
if str(REPO_ROOT / "scripts") not in sys.path:
    sys.path.insert(0, str(REPO_ROOT / "scripts"))

import stage_art_utils as sau  # noqa: E402

MAX_STAGE_GLB_BYTES = 4 * 1024 * 1024


def _read_glb_json(path: Path) -> dict:
    raw = path.read_bytes()
    assert raw[:4] == b"glTF", f"Invalid GLB magic in {path}"
    version, total_len = struct.unpack("<II", raw[4:12])
    assert version == 2 and total_len == len(raw)
    chunk_len, chunk_type = struct.unpack("<II", raw[12:20])
    assert chunk_type == 0x4E4F534A, f"First GLB chunk not JSON in {path}"
    return json.loads(raw[20 : 20 + chunk_len].decode("utf-8"))


def _read_png_dimensions(path: Path) -> tuple[int, int, int]:
    raw = path.read_bytes()
    assert raw[:8] == b"\x89PNG\r\n\x1a\n", f"Invalid PNG signature: {path}"
    w, h, bit_depth, color_type = struct.unpack(">IIBB", raw[16:26])
    assert bit_depth == 8
    return w, h, color_type


@pytest.mark.parametrize(
    ("glb_name", "expected_nodes"),
    [
        (
            "miyuki_modern_loft.glb",
            [
                "Loft_FloorAndRug",
                "Loft_Architecture",
                "Loft_Furniture",
                "Loft_Window_Glass",
                "Loft_SheerCurtains",
                "Loft_Window_BloomVeil",
                "Loft_Exterior_Foreground",
                "Loft_Exterior_Skyline",
            ],
        ),
        (
            "miyuki_cafe_window.glb",
            [
                "Cafe_Floor",
                "Cafe_Architecture",
                "Cafe_Furniture",
                "Cafe_Window_Glass",
                "Cafe_SheerCurtains",
                "Cafe_Window_BloomVeil",
                "Cafe_Exterior_Foreground",
                "Cafe_Exterior_Street",
            ],
        ),
        (
            "miyuki_night_balcony.glb",
            [
                "Balcony_Deck",
                "Balcony_RailingAndPergola",
                "Balcony_GlassRail",
                "Balcony_FairyLights",
                "Balcony_FurnitureAndPlanters",
                "Balcony_Exterior_Foreground",
                "Balcony_Skyline",
                "Balcony_Horizon_Veil",
            ],
        ),
    ],
)
def test_authored_stage_glbs_under_4mb_parity_and_3depth_nodes(glb_name: str, expected_nodes: list[str]) -> None:
    d_glb = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / glb_name
    s_glb = REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Models" / glb_name
    assert d_glb.is_file(), f"Missing Desktop GLB: {d_glb}"
    assert s_glb.is_file(), f"Missing Studio GLB: {s_glb}"
    assert d_glb.stat().st_size < MAX_STAGE_GLB_BYTES, f"{glb_name} exceeds 4 MB ({d_glb.stat().st_size} bytes)"
    assert hashlib.sha256(d_glb.read_bytes()).hexdigest() == hashlib.sha256(s_glb.read_bytes()).hexdigest()

    gltf = _read_glb_json(d_glb)
    node_names = {n.get("name", "") for n in gltf.get("nodes", [])}
    for req in expected_nodes:
        assert req in node_names, f"{glb_name} missing Round L3 3-depth node '{req}'. Found: {sorted(node_names)}"


@pytest.mark.parametrize(
    ("stage", "prefix"),
    [
        ("ModernLoft", "Loft"),
        ("CafeWindow", "Cafe"),
        ("NightBalcony", "Balcony"),
    ],
)
def test_stage_art_textures_and_painted_vistas_desktop_studio_parity(stage: str, prefix: str) -> None:
    d_dir = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Art" / "Stages" / stage
    s_dir = REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Art" / "Stages" / stage
    assert d_dir.is_dir() and s_dir.is_dir()

    d_pngs = {p.name: p for p in sorted(d_dir.glob("*.png"))}
    s_pngs = {p.name: p for p in sorted(s_dir.glob("*.png"))}
    assert set(d_pngs) == set(s_pngs), f"Stage PNG list mismatch for {stage}: {set(d_pngs) ^ set(s_pngs)}"

    for name, dp in d_pngs.items():
        assert hashlib.sha256(dp.read_bytes()).hexdigest() == hashlib.sha256(s_pngs[name].read_bytes()).hexdigest(), (
            f"SHA-256 mismatch for {stage}/{name}"
        )

    for mode in ("Day", "Sunset", "Night"):
        vname = f"{prefix}_Vista_{mode}.png"
        assert vname in d_pngs, f"Missing painted panorama {stage}/{vname}"
        w, h, color_type = _read_png_dimensions(d_pngs[vname])
        assert (w, h) == (1536, 864), f"Expected 1536x864 panorama for {stage}/{vname}, got {w}x{h}"
        assert color_type in (2, 6)
        assert d_pngs[vname].stat().st_size > 200_000, f"Panorama {stage}/{vname} unexpectedly small/flat"


@pytest.mark.parametrize("theme", ["loft", "cafe", "balcony"])
@pytest.mark.parametrize("mode", ["Day", "Sunset", "Night"])
def test_procedural_vista_panorama_fallback_is_finite_and_rich(theme: str, mode: str) -> None:
    arr = sau.generate_procedural_vista_panorama(mode=mode, stage_theme=theme, width=256, height=144)
    assert arr.shape == (144, 256, 3) and arr.dtype == np.uint8
    assert float(arr.std()) > 12.0, f"Procedural fallback {theme}/{mode} too flat (std={arr.std():.2f})"
    # Sky top and city horizon bottom must differ cleanly
    top_mean = arr[:24, :, :].mean(axis=(0, 1))
    bot_mean = arr[-24:, :, :].mean(axis=(0, 1))
    assert float(np.linalg.norm(top_mean - bot_mean)) > 15.0


@pytest.mark.parametrize(
    ("glb_name", "sil_mat_name", "warm_glow_mat"),
    [
        ("miyuki_modern_loft.glb", "Mat_Loft_ExteriorSilhouette", "Mat_Loft_ExteriorWarmGlow"),
        ("miyuki_cafe_window.glb", "Mat_Cafe_ExteriorSilhouette", None),
        ("miyuki_night_balcony.glb", "Mat_Balcony_ExteriorSilhouette", "Mat_Balcony_ExteriorWarmGlow"),
    ],
)
def test_exterior_silhouettes_calibrated_dark_and_ac_units_non_emissive(
    glb_name: str, sil_mat_name: str, warm_glow_mat: str | None
) -> None:
    d_glb = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / glb_name
    gltf = _read_glb_json(d_glb)
    mats = gltf.get("materials", [])
    mat_by_name = {m.get("name", ""): (idx, m) for idx, m in enumerate(mats)}
    assert sil_mat_name in mat_by_name, f"{glb_name} missing {sil_mat_name}"
    _, sil_mat = mat_by_name[sil_mat_name]
    bcf = sil_mat.get("pbrMetallicRoughness", {}).get("baseColorFactor", [1, 1, 1, 1])
    assert max(bcf[:3]) <= 0.08, (
        f"{glb_name} {sil_mat_name} linear baseColorFactor {bcf[:3]} too bright (washes out to flat grey in sRGB)."
    )

    if warm_glow_mat is not None:
        assert warm_glow_mat in mat_by_name, f"{glb_name} missing {warm_glow_mat}"
        glow_idx, _ = mat_by_name[warm_glow_mat]
        accessors = gltf.get("accessors", [])
        glow_verts = 0
        glow_max_y = float("-inf")
        for mesh in gltf.get("meshes", []):
            for prim in mesh.get("primitives", []):
                if prim.get("material") == glow_idx:
                    pos_acc = prim.get("attributes", {}).get("POSITION")
                    if pos_acc is not None:
                        acc = accessors[pos_acc]
                        glow_verts += int(acc.get("count", 0))
                        if "max" in acc:
                            glow_max_y = max(glow_max_y, float(acc["max"][1]))
        # Only the 2 low stairwell window accents should use ExteriorWarmGlow (never rooftop AC grilles sitting higher!)
        ac_base_y = 0.48 if "modern_loft" in glb_name else 0.20
        assert glow_verts > 0 and glow_max_y < ac_base_y, (
            f"{glb_name} {warm_glow_mat} extends to y={glow_max_y:.2f} >= {ac_base_y:.2f} (AC units may be misassigned to emissive)."
        )


def test_night_balcony_vista_arc_wide_orbit_and_veil_behind_foreground() -> None:
    d_glb = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / "miyuki_night_balcony.glb"
    gltf = _read_glb_json(d_glb)
    accessors = gltf.get("accessors", [])
    meshes = gltf.get("meshes", [])
    node_bounds: dict[str, tuple[list[float], list[float]]] = {}
    for node in gltf.get("nodes", []):
        name = node.get("name", "")
        mi = node.get("mesh")
        if mi is None:
            continue
        mins = [float("inf")] * 3
        maxs = [float("-inf")] * 3
        for prim in meshes[mi].get("primitives", []):
            pos_acc = prim.get("attributes", {}).get("POSITION")
            if pos_acc is None:
                continue
            acc = accessors[pos_acc]
            if "min" in acc and "max" in acc:
                for k in range(3):
                    mins[k] = min(mins[k], float(acc["min"][k]))
                    maxs[k] = max(maxs[k], float(acc["max"][k]))
        if mins[0] < float("inf"):
            node_bounds[name] = (mins, maxs)

    sky_min, sky_max = node_bounds["Balcony_Skyline"]
    # Wide >= 85deg half-angle arc spans > 17m in X so wide camera orbits never hit a vertical edge
    assert (sky_max[0] - sky_min[0]) >= 17.0, f"Balcony_Skyline X span too narrow: {sky_min[0]:.2f}..{sky_max[0]:.2f}"

    fg_min, fg_max = node_bounds["Balcony_Exterior_Foreground"]
    veil_min, veil_max = node_bounds["Balcony_Horizon_Veil"]
    # In glTF (-Z forward or +Z depending on export axis), veil center Z must sit deeper than foreground Z
    assert min(veil_min[2], veil_max[2]) < min(fg_min[2], fg_max[2]) or max(veil_min[2], veil_max[2]) > max(fg_min[2], fg_max[2]), (
        f"Balcony_Horizon_Veil Z {veil_min[2]:.2f}..{veil_max[2]:.2f} should sit deeper than foreground {fg_min[2]:.2f}..{fg_max[2]:.2f}"
    )
