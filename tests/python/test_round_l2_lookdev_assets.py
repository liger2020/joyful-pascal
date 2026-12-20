"""Tests for Round L2 Look-Dev assets: Multi-Row Shadow Ramp LUT, 4-channel RGBA ILM SpecMasks, and CBUFFER parity."""

from __future__ import annotations

import hashlib
import re
import sys
from pathlib import Path

import numpy as np
from PIL import Image

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
LOOKDEV_DIR = REPO_ROOT / "tools" / "lookdev"
if str(LOOKDEV_DIR) not in sys.path:
    sys.path.insert(0, str(LOOKDEV_DIR))

import generate_anime_ramp_lut as ramp_gen
import generate_miyuki_ilm_masks as ilm_gen


def _sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()


def test_anime_ramp_lut_dimensions_determinism_and_time_of_day_separation():
    lut_path = ramp_gen.DEFAULT_OUTPUT
    assert lut_path.is_file(), f"Missing generated Ramp LUT: {lut_path}"
    assert lut_path.with_name(lut_path.name + ".meta").is_file(), "Missing Unity .meta for MiyukiAnimeRampLut.png"

    meta_text = lut_path.with_name(lut_path.name + ".meta").read_text(encoding="utf-8")
    assert "enableMipMap: 0" in meta_text
    assert "wrapU: 1" in meta_text and "wrapV: 1" in meta_text
    assert "textureCompression: 0" in meta_text

    im = Image.open(lut_path)
    assert im.size == (256, 32)
    arr = np.asarray(im.convert("RGB"), dtype=np.uint8)
    expected = ramp_gen.build_ramp_lut_array()
    assert np.array_equal(arr, expected), "Committed MiyukiAnimeRampLut.png drifted from deterministic generator."

    # Helper: read Unity row r (0=bottom -> PIL y=31-r) normalized [0..1]
    def unity_row(r: int) -> np.ndarray:
        return arr[31 - r, :, :].astype(np.float32) / 255.0

    for mat_row in range(8):
        day = unity_row(mat_row)
        sunset = unity_row(8 + mat_row)
        night = unity_row(16 + mat_row)

        # Lit endpoint (u=255) must stay luminous (>= 0.90 across all channels)
        assert float(day[-1].min()) >= 0.99
        assert float(sunset[-1].min()) >= 0.90
        assert float(night[-1].min()) >= 0.94

        # Lit endpoint must be brighter than deep shadow endpoint (u=0)
        assert float(day[-1].mean()) > float(day[0].mean()) + 0.15
        assert float(sunset[-1].mean()) > float(sunset[0].mean()) + 0.15
        assert float(night[-1].mean()) > float(night[0].mean()) + 0.15

        # Day / Sunset / Night shadows must be chromatically distinct
        assert float(np.linalg.norm(day[125] - sunset[125])) > 0.05
        assert float(np.linalg.norm(day[125] - night[125])) > 0.05
        assert float(np.linalg.norm(sunset[125] - night[125])) > 0.08

    # Skin Row 0: Day coral terminator has R > B; Sunset warmer than Night; Night cooler (B higher relative to R)
    skin_day_mid = unity_row(0)[125]
    skin_sunset_mid = unity_row(8)[125]
    skin_night_mid = unity_row(16)[125]
    assert skin_day_mid[0] > skin_day_mid[2] + 0.18
    assert (skin_sunset_mid[0] - skin_sunset_mid[2]) > (skin_night_mid[0] - skin_night_mid[2]) + 0.25

    # Linear-space anti-crush guards (since sRGBTexture: 1 hardware-decodes c^2.2 before multiplying litCol)
    def srgb_to_linear(v: float) -> float:
        return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4

    skin_sunset_shadow = unity_row(8)[0]
    assert srgb_to_linear(float(skin_sunset_shadow[1])) >= 0.40, (
        f"Sunset Skin shadow green crushes too dark in linear space: sRGB={skin_sunset_shadow[1]:.3f}"
    )
    hair_night_shadow = unity_row(16 + ramp_gen.ROW_HAIR_BANGS)[0]
    assert srgb_to_linear(float(hair_night_shadow[2])) >= 0.50, (
        f"Night Hair shadow blue crushes too dark in linear space: sRGB={hair_night_shadow[2]:.3f}"
    )

    # White fabric Row 2: Day shadow leans cool lavender-blue (B > R)
    white_day_shadow = unity_row(2)[10]
    assert white_day_shadow[2] > white_day_shadow[0] + 0.10


def test_four_channel_specmasks_rgba_parity_and_row_encoding():
    src_dir = ilm_gen.SPECMASK_SRC_DIR
    desktop_dir = ilm_gen.DESKTOP_SPECMASK_DIR
    studio_dir = ilm_gen.STUDIO_SPECMASK_DIR

    # Alpha encoding round-trip check for rows 0..7 + RGB-only fallback (>= 0.95)
    for r in range(8):
        a = ilm_gen.encode_ramp_row_alpha(r)
        assert a < 240
        assert ilm_gen.decode_ramp_row_alpha(a) == r
    assert ilm_gen.decode_ramp_row_alpha(255) is None

    for fname in ilm_gen.EXPECTED_SPECMASK_FILES:
        sp = src_dir / fname
        dp = desktop_dir / fname
        stp = studio_dir / fname
        assert sp.is_file() and dp.is_file() and stp.is_file(), f"Missing SpecMask {fname}"
        assert _sha256(sp) == _sha256(dp) == _sha256(stp), f"SpecMask SHA-256 mismatch across src/Desktop/Studio for {fname}"

        with Image.open(sp) as im:
            assert im.mode == "RGBA", f"{fname} must be 4-channel RGBA (found {im.mode})"
            rgba = np.asarray(im, dtype=np.uint8)
            alpha = rgba[:, :, 3]
            unique_rows = {ilm_gen.decode_ramp_row_alpha(int(v)) for v in np.unique(alpha)}
            assert None not in unique_rows
            assert all(0 <= r <= 7 for r in unique_rows)

            if fname == "miyuki_uniform_specmask.png":
                # Must distinguish white blouse/skirt (Row 2) and emerald uniform (Row 3) while keeping R/G/B intact
                assert ramp_gen.ROW_WHITE_FABRIC in unique_rows
                assert ramp_gen.ROW_EMERALD_UNIFORM in unique_rows
                assert int(rgba[:, :, 0].max()) > 150
                assert int(rgba[:, :, 1].max()) > 150
                assert int(rgba[:, :, 2].min()) < 220


def test_all_four_outline_shaders_have_identical_unity_per_material_cbuffers_and_tinted_outlines():
    shaders_dir = REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Shaders"
    outline_shaders = (
        "MiyukiAAAAnimeFace.shader",
        "MiyukiAAAAnimeToon.shader",
        "MiyukiAAAAnimeHair.shader",
        "MiyukiMToonBangs.shader",
    )
    for name in outline_shaders:
        txt = (shaders_dir / name).read_text(encoding="utf-8")
        blocks = re.findall(r"CBUFFER_START\(UnityPerMaterial\)(.*?)CBUFFER_END", txt, flags=re.S)
        assert len(blocks) == 2, f"{name}: expected 2 UnityPerMaterial CBUFFER blocks, found {len(blocks)}"
        assert blocks[0] == blocks[1], f"{name}: UniversalForward and MToonOutline CBUFFER_START(UnityPerMaterial) differ!"
        assert "_OutlineAlbedoTint" in blocks[0]
        assert "_OutlineTintPower" in blocks[0]
        assert "_UseRampLut" in blocks[0]
        assert "_RampRowId" in blocks[0]
        assert "ComputeTintedMiyukiOutlineColor" in txt
        assert "EvaluateMiyukiAnimeRamp" in txt

    toon_txt = (shaders_dir / "MiyukiAAAAnimeToon.shader").read_text(encoding="utf-8")
    assert "_SHADOWS_SOFT" in toon_txt
    assert "TransformWorldToShadowCoord" in toon_txt
    assert "_SpecMaskLayout" in toon_txt
    assert "SAMPLE_TEXTURE2D_LOD(_SpecMaskMap" in toon_txt
    assert "castShadowPull" in toon_txt

    face_txt = (shaders_dir / "MiyukiAAAAnimeFace.shader").read_text(encoding="utf-8")
    assert "_FaceUvScaleOffset" in face_txt
