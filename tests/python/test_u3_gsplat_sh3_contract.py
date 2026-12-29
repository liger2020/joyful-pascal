"""Cross-language contract & golden vector tests for Roadmap #8 (U3):
Compressed .spz SH1..3, KHR_gaussian_splatting GLB/glTF, 48-byte SplatShL3Packed,
and foreground mesh depth occlusion.
"""

from __future__ import annotations

import base64
import gzip
import json
import math
import struct
from pathlib import Path

import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "u3_gsplat_sh3_spz_glb_vectors.json"

SH_C0 = 0.28209479177387814
SH_C1 = 0.4886025119029199
SH_C2 = (
    1.0925484305920792,
    -1.0925484305920792,
    0.31539156525252005,
    -1.0925484305920792,
    0.5462742152960396,
)
SH_C3 = (
    -0.5900435899266435,
    2.890611442640554,
    -0.4570457994644658,
    0.3731763325901154,
    -0.4570457994644658,
    1.445305721320277,
    -0.5900435899266435,
)


def _sh_basis_15(dx: float, dy: float, dz: float) -> list[float]:
    length = math.sqrt(dx * dx + dy * dy + dz * dz)
    x, y, z = dx / length, dy / length, dz / length
    xx, yy, zz = x * x, y * y, z * z
    xy, yz, xz = x * y, y * z, x * z
    return [
        -SH_C1 * y,
        SH_C1 * z,
        -SH_C1 * x,
        SH_C2[0] * xy,
        SH_C2[1] * yz,
        SH_C2[2] * (2.0 * zz - xx - yy),
        SH_C2[3] * xz,
        SH_C2[4] * (xx - yy),
        SH_C3[0] * y * (3.0 * xx - yy),
        SH_C3[1] * (xy * z),
        SH_C3[2] * y * (4.0 * zz - xx - yy),
        SH_C3[3] * z * (2.0 * zz - 3.0 * xx - 3.0 * yy),
        SH_C3[4] * x * (4.0 * zz - xx - yy),
        SH_C3[5] * z * (xx - yy),
        SH_C3[6] * x * (xx - 3.0 * yy),
    ]


def _unpack_spz_v3_quat(packed: int) -> tuple[float, float, float, float]:
    largest = (packed >> 30) & 3
    inv_sqrt2 = 0.70710678
    comps = [0.0, 0.0, 0.0, 0.0]
    sum_sq = 0.0
    comp = packed
    for c in range(3, -1, -1):
        if c == largest:
            continue
        mag = comp & 0x1FF
        neg = (comp & 0x200) != 0
        comp >>= 10
        val = (mag / 511.0) * inv_sqrt2
        if neg:
            val = -val
        comps[c] = val
        sum_sq += val * val
    comps[largest] = math.sqrt(max(0.0, 1.0 - sum_sq))
    length = math.sqrt(sum(v * v for v in comps))
    return tuple(v / length for v in comps)  # type: ignore[return-value]


@pytest.fixture(scope="module")
def u3_golden() -> dict:
    assert GOLDEN_PATH.is_file(), f"Missing U3 golden vector file: {GOLDEN_PATH}"
    return json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))


def test_u3_golden_caps_and_vram_budgets(u3_golden: dict) -> None:
    caps = u3_golden["caps"]
    assert caps["splatGpuDataStrideBytes"] == 64
    assert caps["splatShL1PackedStrideBytes"] == 20
    assert caps["splatShL3PackedStrideBytes"] == 48
    assert caps["splatRenderQueue"] == 2950
    assert caps["maxLanAndMobileSpzPoints"] == 250000
    assert caps["maxSpzFileBytes"] == 64 * 1024 * 1024

    # Verify total GPU buffer budget fits 2026 hardware caps (<=360MB 12G, <=180MB 8G, <=220MB mobile)
    bytes_per_splat_desktop = caps["splatGpuDataStrideBytes"] + caps["splatShL3PackedStrideBytes"] + 20
    assert caps["desktop12GbMaxSplats"] * bytes_per_splat_desktop <= 360 * 1024 * 1024
    assert caps["laptop8GbMaxSplats"] * bytes_per_splat_desktop <= 180 * 1024 * 1024
    bytes_per_splat_mobile = 64 + 48
    assert caps["mobileMaxSplats"] * bytes_per_splat_mobile <= 220 * 1024 * 1024


def test_u3_sh3_48b_packing_and_evaluation_accuracy(u3_golden: dict) -> None:
    vec = u3_golden["sh3PackingVector"]
    max_band = float(u3_golden["caps"]["maxShBandCoeff"])
    max_err = float(u3_golden["caps"]["maxPackedQuantizationError"])

    words = vec["expectedPackedWords12"]
    assert len(words) == 12
    raw = struct.pack("<12I", *words)
    assert len(raw) == 48
    assert list(raw[45:48]) == vec["expectedScaleBytes"]

    s1 = (raw[45] / 255.0) * max_band
    s2 = (raw[46] / 255.0) * max_band
    s3 = (raw[47] / 255.0) * max_band
    unpacked = []
    for k in range(15):
        sc = s1 if k < 3 else (s2 if k < 8 else s3)
        rgb = [((raw[k * 3 + c] - 128.0) / 127.0) * sc for c in range(3)]
        unpacked.append(rgb)
        for c in range(3):
            assert abs(rgb[c] - vec["coeffs15x3"][k][c]) <= max_err

    dc = vec["dcRgb"]
    for item in vec["evalDirections"]:
        b = _sh_basis_15(*item["viewDir"])
        for degree, key, src in [
            (1, "rgbDegree1Exact", vec["coeffs15x3"]),
            (2, "rgbDegree2Exact", vec["coeffs15x3"]),
            (3, "rgbDegree3Exact", vec["coeffs15x3"]),
            (3, "rgbDegree3Packed48B", unpacked),
        ]:
            count = 3 if degree == 1 else (8 if degree == 2 else 15)
            rgb = [
                max(0.0, min(1.0, dc[c] + sum(b[k] * src[k][c] for k in range(count))))
                for c in range(3)
            ]
            for c in range(3):
                assert abs(rgb[c] - item[key][c]) <= 1e-4
        for c in range(3):
            assert abs(item["rgbDegree3Packed48B"][c] - item["rgbDegree3Exact"][c]) <= max_err


def test_u3_spz_v3_sh3_and_khr_glb_fixtures_well_formed(u3_golden: dict) -> None:
    fx = u3_golden["fixtures"]

    spz_raw = gzip.decompress(base64.b64decode(fx["spzV3Sh3AntialiasBase64"]))
    magic, version, num_pts, sh_deg, frac_bits, flags, reserved = struct.unpack_from("<IIIBBBB", spz_raw, 0)
    assert magic == 0x5053474E
    assert version == 3
    assert num_pts == fx["spzV3ExpectedPoints"] == 2
    assert sh_deg == fx["spzV3ExpectedShDegree"] == 3
    assert frac_bits == 12
    assert bool(flags & 1) is fx["spzV3ExpectedAntialiased"]
    assert reserved == 0
    expected_len = 16 + num_pts * (9 + 1 + 3 + 3 + 4 + 45)
    assert len(spz_raw) == expected_len

    rot_off = 16 + num_pts * (9 + 1 + 3 + 3)
    pt1_packed = struct.unpack_from("<I", spz_raw, rot_off + 4)[0]
    q = _unpack_spz_v3_quat(pt1_packed)
    for got, exp in zip(q, fx["spzV3ExpectedPt1QuatXYZW"]):
        assert abs(got - exp) <= 0.005

    for key, required_ext in [
        ("khrGsplatRawSh3GlbBase64", "KHR_gaussian_splatting"),
        ("khrGsplatSpz2GlbBase64", "KHR_gaussian_splatting_compression_spz_2"),
    ]:
        glb = base64.b64decode(fx[key])
        g_magic, g_ver, g_len = struct.unpack_from("<III", glb, 0)
        assert g_magic == 0x46546C67 and g_ver == 2 and g_len == len(glb)
        j_len, j_type = struct.unpack_from("<II", glb, 12)
        assert j_type == 0x4E4F534A
        gltf = json.loads(glb[20 : 20 + j_len].decode("utf-8"))
        assert required_ext in gltf.get("extensionsUsed", [])

    # Malicious external URI fixture must indeed contain an http URI trap
    mal = base64.b64decode(fx["maliciousExternalUriGlbBase64"])
    j_len, _ = struct.unpack_from("<II", mal, 12)
    mal_json = json.loads(mal[20 : 20 + j_len].decode("utf-8"))
    assert mal_json["buffers"][0]["uri"].startswith("http://")


def test_u3_shader_and_renderer_source_invariants() -> None:
    shader_path = REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Shaders" / "MiyukiGaussianSplat.shader"
    txt = shader_path.read_text(encoding="utf-8")
    assert '"Queue" = "Transparent-50"' in txt
    assert "DeclareDepthTexture.hlsl" in txt
    assert "SampleSceneDepth" in txt
    assert "UNITY_REVERSED_Z" in txt
    assert "_ShL3Buffer" in txt
    assert "_ShDegree" in txt
    assert "_SplatWorldToLocal" in txt
