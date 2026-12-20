"""Unit & asset regression tests for Round L1 Linear-HDR Cycles GI lightmap encoding."""

from __future__ import annotations

import hashlib
import struct
import sys
import zlib
from pathlib import Path

import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
if str(REPO_ROOT / "scripts") not in sys.path:
    sys.path.insert(0, str(REPO_ROOT / "scripts"))

import stage_art_utils as sau  # noqa: E402


def _read_png_rgb_u8(path: Path) -> np.ndarray:
    """Minimal pure-Python PNG reader for 8-bit RGB/RGBA non-interlaced PNGs (no PIL dependency)."""
    data = path.read_bytes()
    assert data[:8] == b"\x89PNG\r\n\x1a\n", f"Invalid PNG header: {path}"
    pos = 8
    w = h = color_type = 0
    idat_parts = []
    while pos < len(data):
        length = struct.unpack(">I", data[pos:pos + 4])[0]
        ctype = data[pos + 4:pos + 8]
        payload = data[pos + 8:pos + 8 + length]
        pos += 12 + length
        if ctype == b"IHDR":
            w, h, bit_depth, color_type, comp, flt, interlace = struct.unpack(">IIBBBBB", payload)
            assert bit_depth == 8 and interlace == 0
        elif ctype == b"IDAT":
            idat_parts.append(payload)
        elif ctype == b"IEND":
            break

    channels = 3 if color_type == 2 else 4
    raw = zlib.decompress(b"".join(idat_parts))
    stride = w * channels
    out = np.zeros((h, stride), dtype=np.uint8)
    prev = np.zeros(stride, dtype=np.uint8)
    for y in range(h):
        row_start = y * (1 + stride)
        ftype = raw[row_start]
        row = np.frombuffer(raw, dtype=np.uint8, count=stride, offset=row_start + 1).copy()
        if ftype == 0:
            recon = row
        elif ftype == 1:
            recon = row.copy()
            for i in range(channels, stride):
                recon[i] = (int(recon[i]) + int(recon[i - channels])) & 0xFF
        elif ftype == 2:
            recon = ((row.astype(np.int32) + prev.astype(np.int32)) & 0xFF).astype(np.uint8)
        elif ftype == 3:
            recon = row.copy()
            for i in range(stride):
                left = int(recon[i - channels]) if i >= channels else 0
                up = int(prev[i])
                recon[i] = (int(recon[i]) + ((left + up) >> 1)) & 0xFF
        elif ftype == 4:
            recon = row.copy()
            for i in range(stride):
                a = int(recon[i - channels]) if i >= channels else 0
                b = int(prev[i])
                c = int(prev[i - channels]) if i >= channels else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                pr = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                recon[i] = (int(recon[i]) + pr) & 0xFF
        else:
            raise AssertionError(f"Unsupported PNG filter {ftype} in {path}")
        out[y] = recon
        prev = recon
    return out.reshape(h, w, channels)[:, :, :3]


def test_linear_to_srgb_iec_reference_points() -> None:
    """Verifies exact IEC 61966-2-1 linear-to-sRGB OETF across linear segment, mid-grey, and peak."""
    vals = np.array([0.0, 0.001, 0.0031308, 0.18, 0.5, 1.0], dtype=np.float32)
    srgb = sau.linear_to_srgb(vals)
    np.testing.assert_allclose(srgb[0], 0.0, atol=1e-6)
    np.testing.assert_allclose(srgb[1], 0.01292, atol=1e-5)
    np.testing.assert_allclose(srgb[2], 0.04045, atol=1e-4)
    np.testing.assert_allclose(srgb[3], 0.461356, atol=1e-4)
    np.testing.assert_allclose(srgb[4], 0.735357, atol=1e-4)
    np.testing.assert_allclose(srgb[5], 1.0, atol=1e-6)


def test_encode_linear_gi_preserves_chroma_and_avoids_clipping() -> None:
    """High-dynamic-range linear spikes (up to 40.0) stay bounded (< 255) and keep warm R>G>B chroma."""
    h, w = 32, 32
    lin = np.zeros((h, w, 3), dtype=np.float32)
    lin[4:28, 4:28] = np.array([0.60, 0.42, 0.24], dtype=np.float32)
    # Simulate intense window/pendant linear spike
    lin[12:20, 12:20] = np.array([24.0, 16.0, 8.0], dtype=np.float32)

    u8 = sau.encode_linear_gi_to_srgb_u8(lin, "Sunset")
    assert u8.shape == (h, w, 3) and u8.dtype == np.uint8
    # Peak-preserving shoulder must prevent hard clipping to 255 and preserve warm hue ratio
    assert float(np.mean(np.max(u8, axis=2) < 255)) > 0.98
    spike_px = u8[16, 16].astype(np.float32)
    assert spike_px[0] > spike_px[1] > spike_px[2]
    # Dead gutter outside UV island must be median-filled (not black 0)
    assert int(np.min(u8[0, 0])) > 60


@pytest.mark.parametrize("stage", ["ModernLoft", "CafeWindow", "NightBalcony"])
@pytest.mark.parametrize("mode", ["Day", "Sunset", "Night"])
def test_baked_stage_gi_lightmaps_resolution_range_and_parity(stage: str, mode: str) -> None:
    """Verifies all 9 baked 1024px GI lightmaps have valid sRGB median, <2% clipping, and Desktop/Studio parity."""
    fname = f"GI_Lightmap_{mode}.png"
    d_path = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Art" / "Stages" / stage / fname
    s_path = REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Art" / "Stages" / stage / fname
    assert d_path.is_file(), f"Missing Desktop GI map: {d_path}"
    assert s_path.is_file(), f"Missing Studio GI map: {s_path}"
    assert hashlib.sha256(d_path.read_bytes()).hexdigest() == hashlib.sha256(s_path.read_bytes()).hexdigest()

    rgb_u8 = _read_png_rgb_u8(d_path)
    assert rgb_u8.shape == (1024, 1024, 3), f"Expected 1024x1024 GI map for {stage}/{mode}, got {rgb_u8.shape}"

    srgb_norm = rgb_u8.astype(np.float32) / 255.0
    median = float(np.median(srgb_norm))
    non_saturated_ratio = float(np.mean(np.max(rgb_u8, axis=2) < 255))
    assert 0.50 <= median <= 0.82, f"{stage}/{mode} GI median {median:.3f} outside [0.50, 0.82]"
    assert non_saturated_ratio > 0.98, f"{stage}/{mode} GI non-saturated ratio {non_saturated_ratio:.4f} <= 0.98"
