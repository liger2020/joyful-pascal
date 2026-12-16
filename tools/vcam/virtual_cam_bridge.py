"""Virtual Camera Bridge CLI for Shiba Miyuki Companion (Release 3.0-D).

Streams raw RGB24 video frames from Unity (via stdin pipe) to a virtual webcam device
using pyvirtualcam (OBS Virtual Camera / UnityCapture / v4l2loopback), and provides:
  --probe           Emit JSON availability & backend report (always exits 0 cleanly).
  --stdin-rgb24     Read raw RGB24 frames (width * height * 3 bytes each) from stdin.
  --synthetic-test  Run deterministic RGB24 frame round-trip without kernel drivers.
"""

from __future__ import annotations

import argparse
import hashlib
import importlib.util
import io
import json
import sys
from typing import BinaryIO, Dict, Iterator, List, Optional, Tuple

import numpy as np

MIN_DIM = 16
MAX_DIM = 4096
MIN_FPS = 1.0
MAX_FPS = 120.0


def _find_pyvirtualcam_spec() -> Optional[object]:
    try:
        return importlib.util.find_spec("pyvirtualcam")
    except (ValueError, ModuleNotFoundError):
        return sys.modules.get("pyvirtualcam")


def probe_virtual_camera() -> Dict[str, object]:
    """Inspect pyvirtualcam installation & available backends without throwing."""
    spec = _find_pyvirtualcam_spec()
    if spec is None:
        return {
            "pyvirtualcamInstalled": False,
            "backends": [],
            "available": False,
            "detail": "pyvirtualcam is not installed in this Python environment.",
        }

    try:
        import pyvirtualcam  # type: ignore
    except Exception as exc:  # pragma: no cover - defensive import guard
        return {
            "pyvirtualcamInstalled": False,
            "backends": [],
            "available": False,
            "detail": f"pyvirtualcam import failed: {exc}",
        }

    candidate_backends: List[str]
    if sys.platform.startswith("win"):
        candidate_backends = ["obs", "unitycapture"]
    elif sys.platform == "darwin":
        candidate_backends = ["obs"]
    else:
        candidate_backends = ["v4l2loopback"]

    available_backends: List[str] = []
    errors: List[str] = []
    for backend_name in candidate_backends:
        try:
            with pyvirtualcam.Camera(
                width=64,
                height=64,
                fps=30,
                fmt=pyvirtualcam.PixelFormat.RGB,
                backend=backend_name,
            ):
                available_backends.append(backend_name)
        except Exception as exc:
            errors.append(f"{backend_name}: {exc}")

    return {
        "pyvirtualcamInstalled": True,
        "backends": available_backends,
        "available": len(available_backends) > 0,
        "detail": (
            f"Found {len(available_backends)} virtual camera backend(s)."
            if available_backends
            else ("; ".join(errors) if errors else "No virtual camera backend active.")
        ),
    }


def _read_exact(stream: BinaryIO, num_bytes: int) -> bytes:
    chunks: List[bytes] = []
    remaining = num_bytes
    while remaining > 0:
        chunk = stream.read(remaining)
        if not chunk:
            break
        chunks.append(chunk)
        remaining -= len(chunk)
    return b"".join(chunks)


def iter_rgb24_frames(
    stream: BinaryIO,
    width: int,
    height: int,
    stats: Optional[Dict[str, int]] = None,
) -> Iterator[Tuple[int, np.ndarray]]:
    """Yield (frame_index, uint8[H, W, 3]) from a binary RGB24 stream with partial-frame guard."""
    frame_bytes = width * height * 3
    frame_idx = 0
    while True:
        buf = _read_exact(stream, frame_bytes)
        if not buf:
            break
        if len(buf) < frame_bytes:
            if stats is not None:
                stats["partial_trailing_bytes"] = len(buf)
            print(
                f"[virtual_cam_bridge] Discarding partial trailing stdin frame "
                f"({len(buf)}/{frame_bytes} bytes).",
                file=sys.stderr,
            )
            break
        arr = np.frombuffer(buf, dtype=np.uint8).reshape((height, width, 3))
        yield frame_idx, arr
        frame_idx += 1


def generate_synthetic_rgb24_frame(width: int, height: int, frame_idx: int) -> np.ndarray:
    """Generate a deterministic RGB24 gradient + animated bar frame for CI tests."""
    xs = np.linspace(0, 255, width, dtype=np.uint8)
    ys = np.linspace(0, 255, height, dtype=np.uint8)
    frame = np.empty((height, width, 3), dtype=np.uint8)
    frame[:, :, 0] = (xs[None, :].astype(np.uint16) + frame_idx * 17) % 256
    frame[:, :, 1] = (ys[:, None].astype(np.uint16) + frame_idx * 11) % 256
    frame[:, :, 2] = np.uint8((frame_idx * 29 + 64) % 256)
    return frame


def run_synthetic_test(width: int, height: int, fps: float, frames: int) -> Dict[str, object]:
    """Pipe N synthetic RGB24 frames through the exact stdin binary framing path."""
    raw_chunks = [generate_synthetic_rgb24_frame(width, height, i).tobytes() for i in range(frames)]
    buf = io.BytesIO(b"".join(raw_chunks))
    return stream_stdin_rgb24(
        width=width,
        height=height,
        fps=fps,
        dry_run=True,
        stream=buf,
        mode_label="synthetic-test",
    )


def stream_stdin_rgb24(
    width: int,
    height: int,
    fps: float,
    backend: Optional[str] = None,
    device: Optional[str] = None,
    dry_run: bool = False,
    stream: Optional[BinaryIO] = None,
    mode_label: str = "stdin-rgb24",
) -> Dict[str, object]:
    """Stream raw RGB24 frames from stream to pyvirtualcam (or validate in dry_run mode)."""
    src = stream if stream is not None else sys.stdin.buffer
    stats: Dict[str, int] = {"partial_trailing_bytes": 0}
    checksums: List[str] = []
    frames_sent = 0
    frame_bytes = width * height * 3

    if dry_run:
        for _idx, frame in iter_rgb24_frames(src, width, height, stats=stats):
            if frame.shape != (height, width, 3) or frame.dtype != np.uint8:
                raise RuntimeError(f"Unexpected frame layout: shape={frame.shape}, dtype={frame.dtype}")
            checksums.append(hashlib.sha256(frame.tobytes()).hexdigest()[:16])
            frames_sent += 1
        return {
            "mode": mode_label,
            "ok": True,
            "width": width,
            "height": height,
            "fps": fps,
            "framesSent": frames_sent,
            "bytesProcessed": frames_sent * frame_bytes,
            "partialTrailingBytes": stats["partial_trailing_bytes"],
            "checksums": checksums,
        }

    spec = _find_pyvirtualcam_spec()
    if spec is None:
        raise RuntimeError(
            "pyvirtualcam is not installed. Install pyvirtualcam and OBS Virtual Camera / UnityCapture to stream."
        )

    import pyvirtualcam  # type: ignore

    cam_kwargs: Dict[str, object] = {
        "width": width,
        "height": height,
        "fps": fps,
        "fmt": pyvirtualcam.PixelFormat.RGB,
    }
    if backend and backend.lower() != "auto":
        cam_kwargs["backend"] = backend
    if device:
        cam_kwargs["device"] = device

    with pyvirtualcam.Camera(**cam_kwargs) as cam:
        active_device = getattr(cam, "device", "")
        active_backend = getattr(cam, "backend", backend or "")
        for _idx, frame in iter_rgb24_frames(src, width, height, stats=stats):
            cam.send(np.ascontiguousarray(frame, dtype=np.uint8))
            cam.sleep_until_next_frame()
            frames_sent += 1

    return {
        "mode": mode_label,
        "ok": True,
        "width": width,
        "height": height,
        "fps": fps,
        "device": str(active_device),
        "backend": str(active_backend),
        "framesSent": frames_sent,
        "bytesProcessed": frames_sent * frame_bytes,
        "partialTrailingBytes": stats["partial_trailing_bytes"],
    }


def _parse_args(argv: Optional[List[str]] = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Shiba Miyuki Virtual Camera Bridge (RGB24 -> pyvirtualcam).")
    parser.add_argument("--probe", action="store_true", help="Probe pyvirtualcam and available virtual cam backends.")
    parser.add_argument("--stdin-rgb24", action="store_true", help="Read raw RGB24 frames from stdin.")
    parser.add_argument("--dry-run", action="store_true", help="Validate stdin RGB24 framing without opening a virtual camera.")
    parser.add_argument("--synthetic-test", action="store_true", help="Run deterministic synthetic RGB24 round-trip test.")
    parser.add_argument("--width", type=int, default=1280, help="Frame width in pixels (16..4096).")
    parser.add_argument("--height", type=int, default=720, help="Frame height in pixels (16..4096).")
    parser.add_argument("--fps", type=float, default=30.0, help="Target output FPS (1..120).")
    parser.add_argument("--frames", type=int, default=10, help="Number of frames for --synthetic-test.")
    parser.add_argument("--backend", type=str, default=None, help="Optional pyvirtualcam backend (obs, unitycapture, auto).")
    parser.add_argument("--device", type=str, default=None, help="Optional virtual camera device name.")
    return parser.parse_args(argv)


def main(argv: Optional[List[str]] = None) -> int:
    args = _parse_args(argv)

    if args.probe:
        report = probe_virtual_camera()
        print(json.dumps(report))
        return 0

    if not (MIN_DIM <= args.width <= MAX_DIM) or not (MIN_DIM <= args.height <= MAX_DIM):
        print(
            json.dumps({"ok": False, "error": f"Invalid dimensions {args.width}x{args.height}; expected {MIN_DIM}..{MAX_DIM}."}),
            file=sys.stderr,
        )
        return 2

    if not (MIN_FPS <= args.fps <= MAX_FPS):
        print(
            json.dumps({"ok": False, "error": f"Invalid fps {args.fps}; expected {MIN_FPS}..{MAX_FPS}."}),
            file=sys.stderr,
        )
        return 2

    if args.synthetic_test:
        if args.frames <= 0 or args.frames > 10000:
            print(json.dumps({"ok": False, "error": f"Invalid --frames {args.frames}; expected 1..10000."}), file=sys.stderr)
            return 2
        summary = run_synthetic_test(args.width, args.height, args.fps, args.frames)
        print(json.dumps(summary))
        return 0

    if args.stdin_rgb24:
        try:
            summary = stream_stdin_rgb24(
                width=args.width,
                height=args.height,
                fps=args.fps,
                backend=args.backend,
                device=args.device,
                dry_run=args.dry_run,
            )
            print(json.dumps(summary))
            return 0
        except KeyboardInterrupt:
            print(json.dumps({"ok": True, "interrupted": True}), file=sys.stderr)
            return 0
        except Exception as exc:
            print(json.dumps({"ok": False, "error": str(exc)}), file=sys.stderr)
            return 1

    print(
        json.dumps({"ok": False, "error": "Specify one of --probe, --synthetic-test, or --stdin-rgb24."}),
        file=sys.stderr,
    )
    return 2


if __name__ == "__main__":
    raise SystemExit(main())
