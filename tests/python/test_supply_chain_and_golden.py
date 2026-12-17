"""
Round S3 verification tests:
- SEC-11: tools/comfy3d/download_models.py pinned revisions & SHA-256 verification / tamper cleanup
- SEC-14: .github/workflows/ci.yml action SHA pinning, JDK 21, requirements-ci.txt, compileDebugAndroidTestKotlin, secret scan
- ARC-03: Shared cross-language golden vectors (tests/golden/) verified in V8 Chrome + schema parity
"""

from __future__ import annotations

import hashlib
import io
import json
import re
import sys
import urllib.request
from pathlib import Path

import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
COMFY3D_DIR = REPO_ROOT / "tools" / "comfy3d"
GOLDEN_DIR = REPO_ROOT / "tests" / "golden"

if str(COMFY3D_DIR) not in sys.path:
    sys.path.insert(0, str(COMFY3D_DIR))
if str(REPO_ROOT / "tests" / "python") not in sys.path:
    sys.path.insert(0, str(REPO_ROOT / "tests" / "python"))

import download_models  # noqa: E402
import test_android_viewer_js_modules as viewer_v8  # noqa: E402


class _FakeHttpResponse:
    def __init__(self, payload: bytes):
        self._buf = io.BytesIO(payload)

    def read(self, n: int = -1) -> bytes:
        return self._buf.read(n)

    def __enter__(self) -> "_FakeHttpResponse":
        return self

    def __exit__(self, exc_type, exc, tb) -> None:
        self._buf.close()


def test_download_models_verifies_sha256_and_rejects_mismatch(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    """SEC-11: Tampered payload fails SHA-256 check, raises RuntimeError, and deletes .part file."""
    valid_bytes = b"trusted-model-weights-payload-v1"
    valid_sha = hashlib.sha256(valid_bytes).hexdigest()
    tampered_bytes = b"tampered-malicious-weights-bytes"

    # 1. All pinned revisions in download_models.py must be immutable 40-char commit SHAs
    assert len(download_models.PINNED_REVISIONS) >= 6
    for repo_id, rev in download_models.PINNED_REVISIONS.items():
        assert re.fullmatch(r"[0-9a-f]{40}", rev), f"Unpinned revision for {repo_id}: {rev}"

    for key, digest in download_models.PINNED_FILE_SHA256.items():
        assert re.fullmatch(r"[0-9a-f]{64}", digest), f"Invalid SHA-256 for {key}: {digest}"

    # 2. Tampered download must raise RuntimeError and remove .part file
    dest = tmp_path / "model.safetensors"
    part = tmp_path / "model.safetensors.part"

    monkeypatch.setattr(
        urllib.request, "urlopen", lambda req, timeout=120: _FakeHttpResponse(tampered_bytes)
    )
    with pytest.raises(RuntimeError, match="SHA-256 mismatch"):
        download_models.download_hf_file(
            "1038lab/BiRefNet",
            "test.safetensors",
            str(dest),
            expected_size=len(valid_bytes),
            expected_sha256=valid_sha,
            use_curl=False,
        )
    assert not part.exists(), "Tampered .part file must be deleted on checksum failure"
    assert not dest.exists(), "Final destination must not be created on checksum failure"

    # 3. Valid download passes SHA-256 check and promotes .part -> dest cleanly
    monkeypatch.setattr(
        urllib.request, "urlopen", lambda req, timeout=120: _FakeHttpResponse(valid_bytes)
    )
    returned_sha = download_models.download_hf_file(
        "1038lab/BiRefNet",
        "test.safetensors",
        str(dest),
        expected_size=len(valid_bytes),
        expected_sha256=valid_sha,
        use_curl=False,
    )
    assert returned_sha == valid_sha
    assert dest.read_bytes() == valid_bytes
    assert not part.exists()


def test_ci_workflow_pins_actions_jdk21_requirements_and_android_test_compile() -> None:
    """SEC-14: CI pins GitHub Actions to 40-char commit SHAs, JDK 21, requirements-ci.txt, androidTest compile & secret scan."""
    ci_text = (REPO_ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8")
    uses_refs = re.findall(r"uses:\s*([^\s#]+)", ci_text)
    assert len(uses_refs) >= 4
    for ref in uses_refs:
        assert re.search(r"@[0-9a-f]{40}$", ref), f"GitHub Action not pinned to 40-char SHA: {ref}"

    assert 'java-version: "21"' in ci_text, "CI Android job must align with JDK 21"
    assert "requirements-ci.txt" in ci_text
    assert "compileDebugAndroidTestKotlin" in ci_text
    assert "PRIVATE KEY" in ci_text, "CI must include automated secret-scanning check"

    req_lines = [
        ln.strip()
        for ln in (REPO_ROOT / "requirements-ci.txt").read_text(encoding="utf-8").splitlines()
        if ln.strip() and not ln.strip().startswith("#")
    ]
    assert len(req_lines) >= 6
    for ln in req_lines:
        assert "==" in ln, f"Unpinned CI dependency in requirements-ci.txt: {ln}"


def test_shared_golden_vectors_match_in_v8_and_schema() -> None:
    """ARC-03: Shared tests/golden/ fixtures parse identically in Android Three.js/V8 and match golden_manifest.json."""
    manifest = json.loads((GOLDEN_DIR / "golden_manifest.json").read_text(encoding="utf-8"))
    splat_bytes = (GOLDEN_DIR / manifest["splat"]["file"]).read_bytes()
    ply_bytes = (GOLDEN_DIR / manifest["ply"]["file"]).read_bytes()
    pdf_bytes = (GOLDEN_DIR / manifest["pdf"]["file"]).read_bytes()
    lan_merge = json.loads((GOLDEN_DIR / manifest["lanMerge"]["file"]).read_text(encoding="utf-8"))

    assert pdf_bytes.startswith(b"%PDF-")
    assert lan_merge["expected"]["chatIdsOrdered"] == ["msg_1", "msg_2", "msg_3"]

    runner_html = """<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
    {
      "imports": {
        "three": "./lib/three.module.js",
        "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
        "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
        "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
      }
    }
  </script>
</head>
<body>
  <pre id="golden-v8"></pre>
  <script type="module">
    import { parseSplatBuffer, parsePlyBuffer } from './src/gaussianSplat.js';
    const splatBuf = await (await fetch('/__golden_room.splat')).arrayBuffer();
    const plyBuf = await (await fetch('/__golden_room.ply')).arrayBuffer();
    const s = parseSplatBuffer(splatBuf);
    const p = parsePlyBuffer(plyBuf);
    document.getElementById('golden-v8').textContent = JSON.stringify({
      splatCount: s.count,
      splatFirstX: s.positions[0],
      plyCount: p.count,
      plyFirstX: p.positions[0],
    });
  </script>
</body>
</html>
"""
    dom = viewer_v8._run_headless_dom(
        "/__golden_test.html",
        {
            "/__golden_test.html": runner_html.encode("utf-8"),
            "/__golden_room.splat": splat_bytes,
            "/__golden_room.ply": ply_bytes,
        },
    )
    res = viewer_v8._extract_pre_json(dom, "golden-v8")
    assert res["splatCount"] == manifest["splat"]["expectedCount"]
    assert res["plyCount"] == manifest["ply"]["expectedCount"]
    assert res["splatFirstX"] == pytest.approx(-1.25, abs=1e-4)
    assert res["plyFirstX"] == pytest.approx(-1.00, abs=1e-4)
