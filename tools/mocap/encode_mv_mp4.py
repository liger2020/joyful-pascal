"""
Pure-Python H.264 + AAC .mp4 Video Encoder using PyAV (av 19.0.2)
(tools/mocap/encode_mv_mp4.py)

Encodes RGB24 frames (from `--frames-dir` or `--stdin-rgb24`) and optional PCM `.wav`
audio into a fast-start `yuv420p` + `aac` `.mp4` container with ZERO external `ffmpeg.exe`.

Usage:
    & "C:\\Users\\super\\Documents\\ComfyUI_3D_env\\Scripts\\python.exe" tools/mocap/encode_mv_mp4.py ^
      --output out.mp4 --width 1280 --height 720 --fps 30 --frames-dir frames/ --audio-wav track.wav
"""

from __future__ import annotations

import argparse
import os
import sys
from fractions import Fraction
from pathlib import Path
from typing import BinaryIO, Iterator, Optional, Sequence

import av
import numpy as np
from PIL import Image


IMAGE_EXTS = {".png", ".jpg", ".jpeg", ".bmp", ".tga", ".webp"}


def _read_exact(stream: BinaryIO, nbytes: int) -> bytes:
    chunks: list[bytes] = []
    remaining = nbytes
    while remaining > 0:
        chunk = stream.read(remaining)
        if not chunk:
            break
        chunks.append(chunk)
        remaining -= len(chunk)
    return b"".join(chunks)


def iter_stdin_rgb24_frames(
    stream: BinaryIO,
    width: int,
    height: int,
) -> Iterator[np.ndarray]:
    frame_bytes = int(width) * int(height) * 3
    while True:
        buf = _read_exact(stream, frame_bytes)
        if not buf:
            break
        if len(buf) < frame_bytes:
            print(
                f"[encode_mv_mp4] Warning: ignoring partial trailing stdin frame "
                f"({len(buf)}/{frame_bytes} bytes).",
                file=sys.stderr,
            )
            break
        arr = np.frombuffer(buf, dtype=np.uint8).reshape((height, width, 3))
        yield np.ascontiguousarray(arr)


def iter_frames_dir(
    frames_dir: Path,
    width: int,
    height: int,
) -> Iterator[np.ndarray]:
    if not frames_dir.is_dir():
        raise FileNotFoundError(f"Frames directory not found: {frames_dir}")
    files = sorted(
        p for p in frames_dir.iterdir()
        if p.is_file() and p.suffix.lower() in IMAGE_EXTS
    )
    if not files:
        raise FileNotFoundError(f"No image frames found in {frames_dir}")

    for img_path in files:
        with Image.open(img_path) as im:
            rgb = im.convert("RGB")
            if rgb.size != (width, height):
                rgb = rgb.resize((width, height), Image.Resampling.BILINEAR)
            arr = np.asarray(rgb, dtype=np.uint8)
            yield np.ascontiguousarray(arr)


def _probe_nvenc_runtime(width: int, height: int, fps_frac: Fraction) -> bool:
    """Probe h264_nvenc codec context initialization in an isolated in-memory container."""
    import io

    probe_container = None
    try:
        av.codec.Codec("h264_nvenc", "w")
        probe_container = av.open(io.BytesIO(), mode="w", format="mp4")
        probe_stream = probe_container.add_stream("h264_nvenc", rate=fps_frac)
        probe_stream.width = max(16, int(width))
        probe_stream.height = max(16, int(height))
        probe_stream.pix_fmt = "yuv420p"
        probe_stream.options = {"preset": "p4", "cq": "20"}
        probe_stream.codec_context.open()
        return True
    except Exception as exc:
        print(
            f"[encode_mv_mp4] h264_nvenc runtime probe failed ({exc}); falling back to libx264.",
            file=sys.stderr,
        )
        return False
    finally:
        if probe_container is not None:
            try:
                probe_container.close()
            except Exception:
                pass


def _select_video_codec(requested_codec: str, width: int = 640, height: int = 360, fps_frac: Fraction = Fraction(30, 1)) -> str:
    clean = (requested_codec or "libx264").strip().lower()
    if clean == "h264_nvenc":
        return "h264_nvenc" if _probe_nvenc_runtime(width, height, fps_frac) else "libx264"
    return clean


def _open_video_stream(container: av.container.OutputContainer, codec_name: str, width: int, height: int, fps_frac: Fraction):
    stream = container.add_stream(codec_name, rate=fps_frac)
    stream.width = width
    stream.height = height
    stream.pix_fmt = "yuv420p"
    if codec_name == "libx264":
        stream.options = {"crf": "18", "preset": "fast"}
    elif codec_name == "h264_nvenc":
        stream.options = {"preset": "p4", "cq": "20"}
    return stream


def encode_mp4(
    output_path: Path,
    width: int,
    height: int,
    fps: float,
    frames: Iterator[np.ndarray],
    audio_wav: Optional[Path] = None,
    codec: str = "libx264",
    audio_sample_rate: int = 48000,
) -> dict:
    if width < 2 or height < 2 or (width % 2) != 0 or (height % 2) != 0:
        raise ValueError(f"Video dimensions must be even >= 2 for yuv420p, got {width}x{height}.")
    if fps <= 0.0:
        raise ValueError(f"FPS must be positive, got {fps}.")
    if audio_sample_rate not in (44100, 48000):
        raise ValueError(f"Audio sample rate must be 44100 or 48000, got {audio_sample_rate}.")
    if audio_wav is not None and not audio_wav.exists():
        raise FileNotFoundError(f"Audio WAV file not found: {audio_wav}")

    output_path = Path(output_path)
    output_path.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = output_path.with_suffix(".tmp.mp4")

    fps_frac = Fraction(fps).limit_denominator(1001)
    chosen_codec = _select_video_codec(codec, width=width, height=height, fps_frac=fps_frac)

    out_container = None
    in_audio_container = None
    video_frames_encoded = 0
    audio_samples_encoded = 0

    try:
        out_container = av.open(str(tmp_path), mode="w", format="mp4", options={"movflags": "+faststart"})
        try:
            video_stream = _open_video_stream(out_container, chosen_codec, width, height, fps_frac)
        except Exception as exc:
            if chosen_codec == "libx264":
                raise
            print(
                f"[encode_mv_mp4] Codec '{chosen_codec}' failed ({exc}); reopening container with libx264.",
                file=sys.stderr,
            )
            try:
                out_container.close()
            except Exception:
                pass
            out_container = av.open(str(tmp_path), mode="w", format="mp4", options={"movflags": "+faststart"})
            chosen_codec = "libx264"
            video_stream = _open_video_stream(out_container, chosen_codec, width, height, fps_frac)

        audio_stream = None
        resampler = None
        audio_iter = None
        audio_pts = 0
        pending_audio: Optional[np.ndarray] = None
        if audio_wav is not None:
            in_audio_container = av.open(str(audio_wav), mode="r")
            if in_audio_container.streams.audio:
                src_audio = in_audio_container.streams.audio[0]
                audio_stream = out_container.add_stream("aac", rate=audio_sample_rate)
                audio_stream.layout = "stereo"
                resampler = av.AudioResampler(format="fltp", layout="stereo", rate=audio_sample_rate)
                audio_iter = in_audio_container.decode(src_audio)
            else:
                in_audio_container.close()
                in_audio_container = None

        def _emit_audio_array(arr: np.ndarray, target_samples: int) -> None:
            nonlocal audio_pts, audio_samples_encoded, pending_audio
            if audio_stream is None or arr is None or arr.shape[1] <= 0:
                return
            remaining = target_samples - audio_pts
            if remaining <= 0:
                pending_audio = arr if pending_audio is None else np.concatenate([pending_audio, arr], axis=1)
                return
            if arr.shape[1] > remaining:
                send_arr = np.ascontiguousarray(arr[:, :remaining], dtype=np.float32)
                tail = np.ascontiguousarray(arr[:, remaining:], dtype=np.float32)
                pending_audio = tail if pending_audio is None else np.concatenate([tail, pending_audio], axis=1)
            else:
                send_arr = np.ascontiguousarray(arr, dtype=np.float32)
            af = av.AudioFrame.from_ndarray(send_arr, format="fltp", layout="stereo")
            af.sample_rate = audio_sample_rate
            af.pts = audio_pts
            af.time_base = Fraction(1, audio_sample_rate)
            audio_pts += af.samples
            audio_samples_encoded += af.samples
            for pkt in audio_stream.encode(af):
                out_container.mux(pkt)

        def _drain_pending_audio(target_samples: int) -> None:
            nonlocal pending_audio
            if pending_audio is None or pending_audio.shape[1] <= 0 or audio_pts >= target_samples:
                return
            buf = pending_audio
            pending_audio = None
            _emit_audio_array(buf, target_samples)

        def _pump_audio_until(target_sec: float) -> None:
            if audio_stream is None or audio_iter is None or resampler is None:
                return
            target_samples = int(round(target_sec * audio_sample_rate))
            _drain_pending_audio(target_samples)
            while audio_pts < target_samples:
                try:
                    raw_af = next(audio_iter)
                except StopIteration:
                    break
                resampled = resampler.resample(raw_af)
                if not isinstance(resampled, list):
                    resampled = [resampled]
                for rf in resampled:
                    if rf is None or rf.samples <= 0:
                        continue
                    arr = rf.to_ndarray()
                    _emit_audio_array(arr, target_samples)
                    if audio_pts >= target_samples:
                        # Any remaining rf frames in this batch get queued in pending_audio
                        pass

        for idx, rgb in enumerate(frames):
            if rgb.shape != (height, width, 3):
                raise ValueError(f"Expected frame shape {(height, width, 3)}, got {rgb.shape} at frame {idx}.")
            vf = av.VideoFrame.from_ndarray(np.ascontiguousarray(rgb, dtype=np.uint8), format="rgb24")
            vf.pts = idx
            vf.time_base = Fraction(1, fps_frac) if isinstance(fps_frac, int) else (1 / fps_frac)
            for pkt in video_stream.encode(vf):
                out_container.mux(pkt)
            video_frames_encoded += 1
            if audio_stream is not None:
                _pump_audio_until((idx + 1) / float(fps_frac))

        if video_frames_encoded == 0:
            raise RuntimeError("No video frames were provided to encode_mv_mp4.py.")

        # Flush video encoder
        for pkt in video_stream.encode(None):
            out_container.mux(pkt)

        # Flush any buffered resampled audio up to exact video duration
        if audio_stream is not None and resampler is not None:
            target_samples = int(round((video_frames_encoded / float(fps_frac)) * audio_sample_rate))
            _drain_pending_audio(target_samples)
            if audio_pts < target_samples:
                flushed = resampler.resample(None)
                if flushed:
                    if not isinstance(flushed, list):
                        flushed = [flushed]
                    for rf in flushed:
                        if rf is None or rf.samples <= 0:
                            continue
                        _emit_audio_array(rf.to_ndarray(), target_samples)
                        if audio_pts >= target_samples:
                            break
            for pkt in audio_stream.encode(None):
                out_container.mux(pkt)

    except Exception:
        if in_audio_container is not None:
            try:
                in_audio_container.close()
            except Exception:
                pass
            in_audio_container = None
        if out_container is not None:
            try:
                out_container.close()
            except Exception:
                pass
            out_container = None
        if tmp_path.exists():
            tmp_path.unlink(missing_ok=True)
        raise
    finally:
        if in_audio_container is not None:
            in_audio_container.close()
        if out_container is not None:
            out_container.close()

    if tmp_path.exists():
        os.replace(str(tmp_path), str(output_path))

    return {
        "output": str(output_path),
        "width": int(width),
        "height": int(height),
        "fps": float(fps_frac),
        "codec": video_stream.codec.name if "video_stream" in locals() else chosen_codec,
        "video_frames": video_frames_encoded,
        "has_audio": audio_stream is not None,
        "audio_samples": audio_samples_encoded,
        "audio_sample_rate": audio_sample_rate if audio_stream is not None else 0,
    }


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Encode RGB24 frames + optional WAV into H.264/AAC MP4 via PyAV.")
    parser.add_argument("--output", type=Path, required=True, help="Destination .mp4 file path.")
    parser.add_argument("--width", type=int, required=True, help="Frame width (even >= 2).")
    parser.add_argument("--height", type=int, required=True, help="Frame height (even >= 2).")
    parser.add_argument("--fps", type=float, default=30.0, help="Output frame rate (default 30).")
    src_group = parser.add_mutually_exclusive_group(required=True)
    src_group.add_argument("--frames-dir", type=Path, default=None, help="Directory of ordered image frames.")
    src_group.add_argument("--stdin-rgb24", action="store_true", help="Read raw RGB24 frames from stdin.")
    parser.add_argument("--audio-wav", type=Path, default=None, help="Optional PCM .wav track to mux as AAC.")
    parser.add_argument("--codec", type=str, default="libx264", choices=["libx264", "h264_nvenc"], help="H.264 encoder.")
    parser.add_argument("--audio-rate", type=int, default=48000, choices=[44100, 48000], help="AAC sample rate.")
    args = parser.parse_args(argv)

    frame_iter = (
        iter_stdin_rgb24_frames(sys.stdin.buffer, args.width, args.height)
        if args.stdin_rgb24
        else iter_frames_dir(args.frames_dir, args.width, args.height)
    )
    summary = encode_mp4(
        output_path=args.output,
        width=args.width,
        height=args.height,
        fps=args.fps,
        frames=frame_iter,
        audio_wav=args.audio_wav,
        codec=args.codec,
        audio_sample_rate=args.audio_rate,
    )
    print(
        f"[encode_mv_mp4] Wrote {summary['output']} "
        f"({summary['width']}x{summary['height']} @ {summary['fps']:.2f}fps, "
        f"frames={summary['video_frames']}, codec={summary['codec']}, audio={summary['has_audio']})"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
