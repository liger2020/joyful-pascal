"""
Stage B1 — Isolated Local GPU Video-to-Mocap Environment & Model Cache Setup
(tools/mocap/setup_mocap_env.py)

Sets up and validates:
  1. Existing CUDA ONNXRuntime Python 3.12 environment at
     `C:\\Users\\super\\Documents\\ComfyUI_3D_env`
     (explicitly leaving `C:\\Users\\super\\Documents\\ComfyUI\\.venv` untouched).
  2. Required packages (`rtmlib` via `--no-deps` so `onnxruntime-gpu` is preserved,
     `av`, `scipy`, `numpy`, `Pillow`, `cv2`, `onnxruntime`).
  3. Local open-weight model cache in `C:\\Users\\super\\Documents\\ComfyUI\\models\\mocap\\`:
     - Person detector: `yolox_m_humanart.onnx` (OpenMMLab HumanArt YOLOX-m)
     - 3D Whole-body pose: `rtmw3d-x_8xb64_cocktail14-384x288-b0a0eab7_20240626.onnx`
       (RTMW3D-x, 133 whole-body 3D keypoints: body + 42 hand landmarks + face)
  4. SHA-256 manifest + offline re-run support + live CUDAExecutionProvider smoke test.

Usage:
    & "C:\\Users\\super\\Documents\\ComfyUI_3D_env\\Scripts\\python.exe" tools/mocap/setup_mocap_env.py
    & "C:\\Users\\super\\Documents\\ComfyUI_3D_env\\Scripts\\python.exe" tools/mocap/setup_mocap_env.py --verify-only
"""

from __future__ import annotations

import argparse
import hashlib
import importlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import urllib.request
import zipfile
from pathlib import Path
from typing import Dict, Optional


DEFAULT_ENV_ROOT = Path(r"C:\Users\super\Documents\ComfyUI_3D_env")
DEFAULT_MOCAP_PYTHON = DEFAULT_ENV_ROOT / "Scripts" / "python.exe"
DEFAULT_BLENDER_EXE = Path(r"C:\Program Files\Blender Foundation\Blender 5.3\blender.exe")
PROTECTED_VENV_ROOT = Path(r"C:\Users\super\Documents\ComfyUI\.venv")
DEFAULT_MODEL_CACHE_DIR = Path(r"C:\Users\super\Documents\ComfyUI\models\mocap")
MOCAP_CONFIG_PATH = Path(__file__).resolve().parent / "mocap_config.json"

PINNED_MODEL_SHA256: Dict[str, str] = {
    "det": "3DEA6513388889F0FFF4B77BF7A26013600321B9EB9CEB0E9A400A82572F5F23",
    "pose": "4A289C0E99D47EB595E99679D9D4A2D1DEF1B4241F9ADCBAFBA44B9FF585EBCD",
}

MODEL_SPECS: Dict[str, Dict[str, object]] = {
    "det": {
        "filename": "yolox_m_humanart.onnx",
        "url": "https://download.openmmlab.com/mmpose/v1/projects/rtmposev1/onnx_sdk/yolox_m_8xb8-300e_humanart-c2c7a14a.zip",
        "is_zip": True,
        "min_bytes": 50_000_000,
        "input_size": [640, 640],
        "sha256": PINNED_MODEL_SHA256["det"],
        "description": "YOLOX-m HumanArt person detector (real + anime characters)",
    },
    "pose": {
        "filename": "rtmw3d-x_8xb64_cocktail14-384x288-b0a0eab7_20240626.onnx",
        "url": "https://huggingface.co/Soykaf/RTMW3D-x/resolve/main/onnx/rtmw3d-x_8xb64_cocktail14-384x288-b0a0eab7_20240626.onnx",
        "is_zip": False,
        "min_bytes": 150_000_000,
        "input_size": [288, 384],
        "sha256": PINNED_MODEL_SHA256["pose"],
        "description": "RTMW3D-x 133 whole-body 3D keypoint estimator",
    },
}


def load_mocap_config(config_path: Path = MOCAP_CONFIG_PATH) -> Dict[str, str]:
    if not config_path.exists():
        return {}
    try:
        data = json.loads(config_path.read_text(encoding="utf-8"))
        return data if isinstance(data, dict) else {}
    except Exception as exc:
        raise ValueError(f"Invalid mocap config JSON at {config_path}: {exc}") from exc


def resolve_mocap_paths(
    mocap_python: Optional[Path] = None,
    blender_exe: Optional[Path] = None,
    cache_dir: Optional[Path] = None,
    config_path: Path = MOCAP_CONFIG_PATH,
) -> Dict[str, Path]:
    """
    Resolves tool/model paths using precedence:
      CLI flag > env vars (JP_MOCAP_PYTHON, JP_BLENDER_EXE, JP_MOCAP_MODELS) >
      optional tools/mocap/mocap_config.json > defaults.
    """
    cfg = load_mocap_config(config_path)

    def _pick(cli_val: Optional[Path], env_key: str, cfg_keys: tuple[str, ...], default_val: Path) -> Path:
        if cli_val is not None:
            return Path(cli_val)
        env_val = os.environ.get(env_key, "").strip()
        if env_val:
            return Path(env_val)
        for ck in cfg_keys:
            raw = str(cfg.get(ck, "")).strip()
            if raw:
                return Path(raw)
        return default_val

    return {
        "mocap_python": _pick(mocap_python, "JP_MOCAP_PYTHON", ("mocap_python", "JP_MOCAP_PYTHON"), DEFAULT_MOCAP_PYTHON),
        "blender": _pick(blender_exe, "JP_BLENDER_EXE", ("blender", "blender_exe", "JP_BLENDER_EXE"), DEFAULT_BLENDER_EXE),
        "cache_dir": _pick(cache_dir, "JP_MOCAP_MODELS", ("cache_dir", "models_dir", "JP_MOCAP_MODELS"), DEFAULT_MODEL_CACHE_DIR),
    }

REQUIRED_PACKAGES = [
    ("numpy", "numpy", False),
    ("scipy", "scipy", False),
    ("PIL", "Pillow", False),
    ("cv2", "opencv-python", False),
    ("av", "av", False),
    ("onnxruntime", "onnxruntime-gpu==1.23.2", True),  # CUDA 12 + cuDNN 9 wheel matching torch cu128
    ("rtmlib", "rtmlib", True),  # --no-deps to protect onnxruntime-gpu!
]


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest().upper()


def assert_not_protected_venv() -> None:
    exe_resolved = Path(sys.executable).resolve()
    try:
        protected_resolved = PROTECTED_VENV_ROOT.resolve()
        if str(exe_resolved).lower().startswith(str(protected_resolved).lower()):
            raise RuntimeError(
                f"Refusing to run inside protected ComfyUI Desktop venv ({PROTECTED_VENV_ROOT}). "
                f"Use {DEFAULT_ENV_ROOT / 'Scripts' / 'python.exe'} instead."
            )
    except OSError:
        pass


def ensure_packages(install_missing: bool = True) -> Dict[str, str]:
    versions: Dict[str, str] = {}
    for import_name, pip_name, no_deps in REQUIRED_PACKAGES:
        try:
            mod = importlib.import_module(import_name)
            versions[import_name] = str(getattr(mod, "__version__", "installed"))
            continue
        except ImportError:
            if not install_missing:
                raise RuntimeError(f"Missing required Python package '{import_name}' ({pip_name}).")

        cmd = [sys.executable, "-m", "pip", "install"]
        if no_deps:
            cmd.append("--no-deps")
        cmd.append(pip_name)
        print(f"[mocap-setup] Installing {pip_name} ({' '.join(cmd)})...")
        subprocess.run(cmd, check=True)
        mod = importlib.import_module(import_name)
        versions[import_name] = str(getattr(mod, "__version__", "installed"))
    return versions


def _download_with_progress(url: str, dst: Path) -> None:
    dst.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = dst.with_suffix(dst.suffix + ".part")
    req = urllib.request.Request(
        url,
        headers={"User-Agent": "JoyfulPascal-MocapSetup/1.0"},
    )
    print(f"[mocap-setup] Downloading {url} -> {dst.name}")
    with urllib.request.urlopen(req, timeout=180) as resp:
        total = int(resp.headers.get("Content-Length", "0") or "0")
        done = 0
        last_pct = -10
        with tmp_path.open("wb") as out:
            while True:
                buf = resp.read(1024 * 512)
                if not buf:
                    break
                out.write(buf)
                done += len(buf)
                if total > 0:
                    pct = int((done * 100) / total)
                    if pct >= last_pct + 10 or pct == 100:
                        last_pct = pct
                        print(f"  ... {pct:3d}% ({done / (1024 * 1024):.1f} / {total / (1024 * 1024):.1f} MB)")
    shutil.move(str(tmp_path), str(dst))


def ensure_model_weights(
    cache_dir: Path,
    offline: bool = False,
    verify_sha: bool = True,
) -> Dict[str, Dict[str, object]]:
    cache_dir.mkdir(parents=True, exist_ok=True)
    manifest_path = cache_dir / "mocap_models_manifest.json"
    existing_manifest: Dict[str, Dict[str, object]] = {}
    if manifest_path.exists():
        try:
            existing_manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        except Exception:
            existing_manifest = {}

    results: Dict[str, Dict[str, object]] = {}
    for key, spec in MODEL_SPECS.items():
        filename = str(spec["filename"])
        url = str(spec["url"])
        is_zip = bool(spec["is_zip"])
        min_bytes = int(spec["min_bytes"])
        target_path = cache_dir / filename

        needs_download = not target_path.exists() or target_path.stat().st_size < min_bytes
        if needs_download:
            if offline:
                raise FileNotFoundError(
                    f"Offline mode enabled, but cached weight is missing or truncated: {target_path}"
                )
            if is_zip:
                with tempfile.TemporaryDirectory(prefix="mocap_dl_") as tmp_dir:
                    zip_path = Path(tmp_dir) / "archive.zip"
                    _download_with_progress(url, zip_path)
                    with zipfile.ZipFile(zip_path, "r") as zf:
                        onnx_members = [m for m in zf.namelist() if m.lower().endswith(".onnx")]
                        if not onnx_members:
                            raise RuntimeError(f"No .onnx file found inside downloaded zip: {url}")
                        member = sorted(onnx_members, key=lambda m: zf.getinfo(m).file_size, reverse=True)[0]
                        print(f"[mocap-setup] Extracting {member} -> {target_path.name}")
                        extracted = Path(tmp_dir) / "extracted.onnx"
                        with zf.open(member, "r") as src, extracted.open("wb") as dst:
                            shutil.copyfileobj(src, dst)
                        shutil.move(str(extracted), str(target_path))
            else:
                _download_with_progress(url, target_path)

        size_bytes = target_path.stat().st_size
        if size_bytes < min_bytes:
            raise RuntimeError(f"Model weight '{target_path}' is smaller than expected ({size_bytes} < {min_bytes}).")

        sha = sha256_file(target_path) if verify_sha else str(spec.get("sha256") or existing_manifest.get(key, {}).get("sha256", ""))
        pinned_sha = str(spec.get("sha256", "")).upper()
        prev_sha = str(existing_manifest.get(key, {}).get("sha256", "")).upper()
        expected_sha = pinned_sha or prev_sha
        if verify_sha and expected_sha and expected_sha != sha:
            raise RuntimeError(
                f"SHA-256 mismatch for cached weight {target_path}: expected {expected_sha}, got {sha}."
            )

        results[key] = {
            "filename": filename,
            "path": str(target_path),
            "url": url,
            "size_bytes": size_bytes,
            "sha256": sha,
            "input_size": spec["input_size"],
            "description": spec["description"],
        }

    manifest_path.write_text(json.dumps(results, indent=2), encoding="utf-8")
    return results


def register_cuda_dll_paths() -> list[str]:
    """Ensure PyTorch's bundled CUDA 12 + cuDNN 9 DLL directory is visible to onnxruntime-gpu on Windows."""
    added: list[str] = []
    if os.name != "nt":
        return added
    try:
        import torch  # noqa: F401
        torch_lib = Path(torch.__file__).resolve().parent / "lib"
        if torch_lib.is_dir():
            s = str(torch_lib)
            if hasattr(os, "add_dll_directory"):
                os.add_dll_directory(s)
            cur_path = os.environ.get("PATH", "")
            if s.lower() not in cur_path.lower():
                os.environ["PATH"] = s + os.pathsep + cur_path
            added.append(s)
    except Exception:
        pass
    return added


def verify_onnx_runtime_sessions(
    models: Dict[str, Dict[str, object]],
    require_cuda: bool = True,
) -> Dict[str, object]:
    register_cuda_dll_paths()
    import numpy as np
    import onnxruntime as ort
    from rtmlib import Wholebody3d

    available = ort.get_available_providers()
    has_cuda = "CUDAExecutionProvider" in available
    if require_cuda and not has_cuda:
        raise RuntimeError(
            f"CUDAExecutionProvider is not available in onnxruntime (found: {available}). "
            f"Ensure onnxruntime-gpu is intact in {DEFAULT_ENV_ROOT}."
        )

    device = "cuda" if has_cuda and require_cuda else "cpu"
    det_path = str(models["det"]["path"])
    pose_path = str(models["pose"]["path"])

    print(f"[mocap-setup] Loading Wholebody3d (RTMW3D-x) on device='{device}'...")
    wb = Wholebody3d(
        det=det_path,
        det_input_size=tuple(models["det"]["input_size"]),
        pose=pose_path,
        pose_input_size=tuple(models["pose"]["input_size"]),
        backend="onnxruntime",
        device=device,
    )

    det_providers = wb.det_model.session.get_providers()
    pose_providers = wb.pose_model.session.get_providers()
    if require_cuda:
        if "CUDAExecutionProvider" not in det_providers or "CUDAExecutionProvider" not in pose_providers:
            raise RuntimeError(
                f"Expected CUDAExecutionProvider active on both sessions, got det={det_providers}, pose={pose_providers}"
            )

    # Dry-run single synthetic frame to verify CUDA kernels initialize cleanly
    dummy = np.zeros((384, 288, 3), dtype=np.uint8)
    kpts, scores, _, kpts2d = wb(dummy)
    if kpts.shape[-2:] != (133, 3):
        raise RuntimeError(f"Unexpected 3D keypoint shape: {kpts.shape}")
    if scores.shape[-1] != 133:
        raise RuntimeError(f"Unexpected score shape: {scores.shape}")
    if kpts2d.shape[-2:] != (133, 2):
        raise RuntimeError(f"Unexpected 2D keypoint shape: {kpts2d.shape}")

    return {
        "device": device,
        "available_providers": available,
        "det_providers": det_providers,
        "pose_providers": pose_providers,
        "smoke_kpts_shape": list(kpts.shape),
    }


def resolve_cached_model_paths(cache_dir: Optional[Path] = None) -> Dict[str, Path]:
    base = Path(cache_dir) if cache_dir is not None else DEFAULT_MODEL_CACHE_DIR
    return {
        key: base / str(spec["filename"])
        for key, spec in MODEL_SPECS.items()
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Setup & verify local GPU RTMW3D-x mocap environment.")
    parser.add_argument("--cache-dir", type=Path, default=None, help="Directory for cached ONNX weights.")
    parser.add_argument("--verify-only", action="store_true", help="Verify packages and cached weights offline without downloading/installing.")
    parser.add_argument("--cpu", action="store_true", help="Allow CPU-only verification instead of requiring CUDAExecutionProvider.")
    parser.add_argument("--skip-session-test", action="store_true", help="Skip ONNXRuntime inference session load check.")
    args = parser.parse_args()

    cache_dir = resolve_mocap_paths(cache_dir=args.cache_dir)["cache_dir"]
    assert_not_protected_venv()
    print(f"[mocap-setup] Python: {sys.executable}")
    print(f"[mocap-setup] Model cache: {cache_dir}")

    pkg_versions = ensure_packages(install_missing=not args.verify_only)
    models = ensure_model_weights(cache_dir, offline=args.verify_only, verify_sha=True)

    ort_summary: Dict[str, object] = {}
    if not args.skip_session_test:
        ort_summary = verify_onnx_runtime_sessions(models, require_cuda=not args.cpu)

    summary = {
        "python": sys.executable,
        "packages": pkg_versions,
        "models": models,
        "onnxruntime": ort_summary,
    }
    print("[mocap-setup] READY:")
    print(json.dumps(summary, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
