"""Round 3 (#10 / U11) Study Vault, Dense Vector, Concept Graph & PDF OCR Contract Tests."""

import json
import math
import re
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "u11_study_vault_kg_ocr_vectors.json"
SCHEMA_PATH = REPO_ROOT / "schemas" / "companion_dto_v2.schema.json"


def _fnv1a_32(text: str) -> int:
    h = 2166136261
    for b in text.encode("utf-8"):
        h = ((h ^ b) * 16777619) & 0xFFFFFFFF
    return h


def _round_half_away(x: float) -> int:
    return math.floor(x + 0.5) if x >= 0.0 else math.ceil(x - 0.5)


def _project_dense_256(text: str, dim: int = 256) -> list[float]:
    vec = [0.0] * dim
    lower = text.lower()
    words = [w for w in re.findall(r"[a-z0-9_]+", lower) if len(w) >= 2][:128]
    compact = re.sub(r"[^a-z0-9]+", " ", lower).strip()
    trigrams: list[str] = []
    if len(compact) >= 3:
        for i in range(min(len(compact) - 2, 256)):
            tri = compact[i : i + 3]
            if tri.strip():
                trigrams.append(tri)
    for w in words:
        h = _fnv1a_32("w:" + w)
        vec[h & 255] += (1.0 if ((h >> 8) & 1) == 0 else -1.0) * 2.0
    for tri in trigrams:
        h = _fnv1a_32("t:" + tri)
        vec[h & 255] += (1.0 if ((h >> 8) & 1) == 0 else -1.0) * 1.0
    norm = math.sqrt(sum(v * v for v in vec))
    if norm > 1e-6:
        vec = [v / norm for v in vec]
    return vec


def _quantize_int8(vec: list[float]) -> tuple[float, list[int]]:
    clean = [v if math.isfinite(v) else 0.0 for v in vec]
    max_abs = max((abs(v) for v in clean), default=0.0)
    if max_abs <= 1e-8:
        return 0.0, [0] * len(clean)
    scale = max_abs / 127.0
    q = [max(-127, min(127, _round_half_away(v / scale))) for v in clean]
    return scale, q


def _cosine_int8(qa: list[int], sa: float, qb: list[int], sb: float) -> float:
    if len(qa) != len(qb) or len(qa) == 0 or sa <= 0.0 or sb <= 0.0:
        return 0.0
    dot = sum(a * b for a, b in zip(qa, qb))
    na = sum(a * a for a in qa)
    nb = sum(b * b for b in qb)
    if na <= 0 or nb <= 0:
        return 0.0
    return max(-1.0, min(1.0, dot / (math.sqrt(na) * math.sqrt(nb))))


def test_u11_golden_vectors_and_schema_cap_contract():
    assert GOLDEN_PATH.is_file(), f"Missing U11 golden vectors: {GOLDEN_PATH}"
    golden = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    caps = golden["caps"]
    assert caps["maxDocuments"] == 1000
    assert caps["maxTotalChunks"] == 25000
    assert caps["maxChunksPerDocument"] == 256
    assert caps["offlineVectorDim"] == 256
    assert caps["maxExtractedImagesPerPdf"] == 8
    assert caps["maxImageStreamBytes"] == 4 * 1024 * 1024
    assert caps["maxImageDimensionPx"] == 4096
    assert caps["maxImagePixels"] == 4096 * 4096
    assert caps["maxTotalImageBytesPerPdf"] == 16 * 1024 * 1024

    schema = json.loads(SCHEMA_PATH.read_text(encoding="utf-8"))
    assert schema["properties"]["fsrsCards"]["maxItems"] == 25000

    for row in golden["quantizationVectors"]:
        sa, qa = _quantize_int8(row["vecA"])
        sb, qb = _quantize_int8(row["vecB"])
        assert abs(sa - row["expectedScaleA"]) <= 1e-5, row["id"]
        assert qa == row["expectedQVecA"], row["id"]
        assert abs(sb - row["expectedScaleB"]) <= 1e-5, row["id"]
        assert qb == row["expectedQVecB"], row["id"]
        cos = _cosine_int8(qa, sa, qb, sb)
        assert abs(cos - row["expectedCosine"]) <= 0.002, row["id"]

    for row in golden["denseProjectionVectors"]:
        sa, qa = _quantize_int8(_project_dense_256(row["textA"]))
        sb, qb = _quantize_int8(_project_dense_256(row["textB"]))
        assert qa[:8] == row["expectedFirst8A"], row["id"]
        cos = _cosine_int8(qa, sa, qb, sb)
        assert abs(cos - row["expectedCosine"]) <= 0.002, row["id"]

    for row in golden["hybridFusionVectors"]:
        d = max(0.0, min(1.0, row["denseCosine"]))
        b = max(0.0, row["bm25"]) / (max(0.0, row["bm25"]) + 1.5)
        t = max(0.0, min(1.0, row["trigramSim"]))
        g = max(0.0, min(0.25, row["graphBoost"]))
        got = 0.45 * d + 0.35 * b + 0.20 * t + g
        assert abs(got - row["expectedScore"]) <= 1e-5, row["id"]

    for row in golden["conceptMasteryVectors"]:
        if row["reps"] <= 0:
            got = 0.15
        else:
            s = max(0.0, row["stabilityDays"])
            got = max(0.05, min(1.0, 0.25 + 0.75 * (s / (s + 14.0)) - max(0, row["lapses"]) * 0.08))
        assert abs(got - row["expectedMastery01"]) <= 1e-5, row["id"]
