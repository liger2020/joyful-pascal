"""
Pure-Python 4K60 10-bit HDR10 AV1 / HEVC / H.264 + AAC .mp4 Video Encoder using PyAV (av 19.0.2)
(tools/mocap/encode_mv_mp4.py)

Encodes RGB24 (8-bit SDR) or RGB48LE (16-bit ST.2084 PQ BT.2020 HDR10) frames
(from `--frames-dir`, `--stdin-rgb24`, or `--stdin-rgb48le`) and optional PCM `.wav`
audio into a fast-start `.mp4` container with ZERO external `ffmpeg.exe`.

Supports hardware NVENC / AMF / QSV and deterministic software fallback
(`av1_nvenc -> hevc_nvenc -> libsvtav1 -> libx265` for HDR10;
 `av1_nvenc -> hevc_nvenc -> h264_nvenc -> libx264` for SDR).

Usage:
    & "C:\\Users\\super\\Documents\\ComfyUI_3D_env\\Scripts\\python.exe" tools/mocap/encode_mv_mp4.py ^
      --output out.mp4 --width 3840 --height 2160 --fps 60 --codec auto --hdr10 --stdin-rgb48le
    & "C:\\Users\\super\\Documents\\ComfyUI_3D_env\\Scripts\\python.exe" tools/mocap/encode_mv_mp4.py ^
      --probe-encoders
"""

from __future__ import annotations

import argparse
import io
import json
import os
import sys
from fractions import Fraction
from pathlib import Path
from typing import BinaryIO, Iterator, List, Optional, Sequence, Union

import av
import numpy as np
from PIL import Image


IMAGE_EXTS = {".png", ".jpg", ".jpeg", ".bmp", ".tga", ".webp"}

SUPPORTED_CODEC_CHOICES = (
    "auto",
    "av1",
    "hevc",
    "h264",
    "av1_nvenc",
    "hevc_nvenc",
    "h264_nvenc",
    "av1_amf",
    "hevc_amf",
    "av1_qsv",
    "hevc_qsv",
    "libsvtav1",
    "libx265",
    "libx264",
)

HW_ENCODERS = {"av1_nvenc", "hevc_nvenc", "h264_nvenc", "av1_amf", "hevc_amf", "av1_qsv", "hevc_qsv"}
HDR10_CAPABLE_ENCODERS = ("av1_nvenc", "hevc_nvenc", "av1_amf", "hevc_amf", "av1_qsv", "hevc_qsv", "libsvtav1", "libx265")
SDR_PROBE_ORDER = ("av1_nvenc", "hevc_nvenc", "h264_nvenc", "av1_amf", "hevc_amf", "av1_qsv", "hevc_qsv", "libsvtav1", "libx265", "libx264")

# ITU-R BT.2020 + SMPTE ST.2084 PQ signaling constants (FFmpeg/libavcodec enums)
COLOR_PRIMARIES_BT2020 = 9
COLOR_TRC_SMPTE2084 = 16
COLORSPACE_BT2020_NCL = 9
COLOR_RANGE_MPEG = 1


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
                f"(rgb24, {len(buf)}/{frame_bytes} bytes).",
                file=sys.stderr,
            )
            break
        arr = np.frombuffer(buf, dtype=np.uint8).reshape((height, width, 3))
        yield np.ascontiguousarray(arr)


def iter_stdin_rgb48le_frames(
    stream: BinaryIO,
    width: int,
    height: int,
) -> Iterator[bytes]:
    frame_bytes = int(width) * int(height) * 6
    while True:
        buf = _read_exact(stream, frame_bytes)
        if not buf:
            break
        if len(buf) < frame_bytes:
            print(
                f"[encode_mv_mp4] Warning: ignoring partial trailing stdin frame "
                f"(rgb48le, {len(buf)}/{frame_bytes} bytes).",
                file=sys.stderr,
            )
            break
        yield buf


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


def resolve_codec_candidates(requested_codec: str, hdr10: bool) -> List[str]:
    clean = (requested_codec or ("auto" if hdr10 else "libx264")).strip().lower()
    if hdr10:
        if clean == "auto":
            return ["av1_nvenc", "hevc_nvenc", "av1_amf", "hevc_amf", "av1_qsv", "hevc_qsv", "libsvtav1", "libx265"]
        if clean == "av1":
            return ["av1_nvenc", "av1_amf", "av1_qsv", "libsvtav1", "libx265"]
        if clean in ("hevc", "h264", "libx264", "h264_nvenc"):
            return ["hevc_nvenc", "hevc_amf", "hevc_qsv", "libx265"]
        chain = [clean]
        for fb in ("libsvtav1", "libx265"):
            if fb not in chain:
                chain.append(fb)
        return chain

    if clean == "auto":
        return ["av1_nvenc", "hevc_nvenc", "h264_nvenc", "av1_amf", "hevc_amf", "av1_qsv", "hevc_qsv", "libx264"]
    if clean == "av1":
        return ["av1_nvenc", "av1_amf", "av1_qsv", "libsvtav1", "libx264"]
    if clean == "hevc":
        return ["hevc_nvenc", "hevc_amf", "hevc_qsv", "libx265", "libx264"]
    if clean == "h264":
        return ["h264_nvenc", "libx264"]
    if clean == "libx264":
        return ["libx264"]
    return [clean, "libx264"]


def _pix_fmt_for_codec(codec_name: str, hdr10: bool) -> str:
    if not hdr10:
        return "yuv420p"
    if codec_name in HW_ENCODERS:
        return "p010le"
    return "yuv420p10le"


def _options_for_codec(codec_name: str, hdr10: bool) -> dict[str, str]:
    if codec_name == "libx264":
        return {"crf": "18", "preset": "fast"}
    if codec_name == "h264_nvenc":
        return {"preset": "p4", "cq": "20"}
    if codec_name == "hevc_nvenc":
        opts = {"preset": "p4", "cq": "20"}
        if hdr10:
            opts["profile"] = "main10"
        return opts
    if codec_name == "av1_nvenc":
        return {"preset": "p4", "cq": "24"}
    if codec_name == "libsvtav1":
        return {"crf": "28", "preset": "8"}
    if codec_name == "libx265":
        opts = {"crf": "20", "preset": "fast"}
        if hdr10:
            opts["x265-params"] = (
                "log-level=error:hdr-opt=1:repeat-headers=1:colorprim=bt2020:"
                "transfer=smpte2084:colormatrix=bt2020nc"
            )
        else:
            opts["x265-params"] = "log-level=error"
        return opts
    return {}


def _apply_hdr10_color_metadata(stream_or_frame) -> None:
    try:
        stream_or_frame.color_primaries = COLOR_PRIMARIES_BT2020
        stream_or_frame.color_trc = COLOR_TRC_SMPTE2084
        stream_or_frame.colorspace = COLORSPACE_BT2020_NCL
        stream_or_frame.color_range = COLOR_RANGE_MPEG
    except Exception:
        pass


def _open_video_stream(
    container: av.container.OutputContainer,
    codec_name: str,
    width: int,
    height: int,
    fps_frac: Fraction,
    hdr10: bool = False,
):
    stream = container.add_stream(codec_name, rate=fps_frac)
    stream.width = width
    stream.height = height
    stream.pix_fmt = _pix_fmt_for_codec(codec_name, hdr10)
    opts = _options_for_codec(codec_name, hdr10)
    if opts:
        stream.options = opts
    if hdr10:
        _apply_hdr10_color_metadata(stream.codec_context)
    return stream


def _probe_codec_runtime(
    codec_name: str,
    width: int = 320,
    height: int = 180,
    fps_frac: Fraction = Fraction(30, 1),
    hdr10: bool = False,
) -> bool:
    """Probe codec initialization in an isolated in-memory MP4 container."""
    probe_container = None
    try:
        av.codec.Codec(codec_name, "w")
        probe_container = av.open(io.BytesIO(), mode="w", format="mp4")
        probe_stream = _open_video_stream(
            probe_container,
            codec_name,
            max(160, int(width)),
            max(90, int(height)),
            fps_frac,
            hdr10=hdr10,
        )
        probe_stream.codec_context.open()
        return True
    except Exception:
        return False
    finally:
        if probe_container is not None:
            try:
                probe_container.close()
            except Exception:
                pass


def _probe_nvenc_runtime(width: int, height: int, fps_frac: Fraction) -> bool:
    """Backward-compatible wrapper probing h264_nvenc."""
    ok = _probe_codec_runtime("h264_nvenc", width=width, height=height, fps_frac=fps_frac, hdr10=False)
    if not ok:
        print(
            "[encode_mv_mp4] h264_nvenc runtime probe failed; falling back to libx264.",
            file=sys.stderr,
        )
    return ok


def probe_available_encoders(width: int = 320, height: int = 180, fps: float = 60.0) -> dict:
    fps_frac = Fraction(fps).limit_denominator(1001)
    sdr_ok = [c for c in SDR_PROBE_ORDER if _probe_codec_runtime(c, width=width, height=height, fps_frac=fps_frac, hdr10=False)]
    hdr10_ok = [c for c in HDR10_CAPABLE_ENCODERS if _probe_codec_runtime(c, width=width, height=height, fps_frac=fps_frac, hdr10=True)]
    return {
        "sdr": sdr_ok,
        "hdr10": hdr10_ok,
        "recommended_sdr": sdr_ok[0] if sdr_ok else "libx264",
        "recommended_hdr10": hdr10_ok[0] if hdr10_ok else "libx265",
    }


def _select_video_codec(
    requested_codec: str,
    width: int = 640,
    height: int = 360,
    fps_frac: Fraction = Fraction(30, 1),
    hdr10: bool = False,
) -> str:
    candidates = resolve_codec_candidates(requested_codec, hdr10=hdr10)
    # Fast path for explicit libx264 SDR
    if not hdr10 and candidates == ["libx264"]:
        return "libx264"
    for cand in candidates:
        if _probe_codec_runtime(cand, width=width, height=height, fps_frac=fps_frac, hdr10=hdr10):
            return cand
    return candidates[-1]


def _make_video_frame(
    frame_data: Union[np.ndarray, bytes, bytearray, memoryview],
    width: int,
    height: int,
    input_format: str,
    target_pix_fmt: str,
    hdr10: bool,
) -> av.VideoFrame:
    if input_format == "rgb48le":
        if isinstance(frame_data, np.ndarray):
            if frame_data.shape != (height, width, 3):
                raise ValueError(f"Expected rgb48le frame shape {(height, width, 3)}, got {frame_data.shape}.")
            raw_bytes = np.ascontiguousarray(frame_data, dtype="<u2").tobytes()
        else:
            raw_bytes = bytes(frame_data)
            expected_len = width * height * 6
            if len(raw_bytes) != expected_len:
                raise ValueError(f"Expected {expected_len} bytes for rgb48le frame, got {len(raw_bytes)}.")
        vf = av.VideoFrame(width, height, "rgb48le")
        row_bytes = width * 6
        line_size = vf.planes[0].line_size
        if line_size == row_bytes:
            vf.planes[0].update(raw_bytes)
        else:
            # Handle FFmpeg/PyAV 16/32-byte row stride padding for widths whose width*6 is not stride-aligned
            src_2d = np.frombuffer(raw_bytes, dtype=np.uint8).reshape((height, row_bytes))
            padded = np.zeros((height, line_size), dtype=np.uint8)
            padded[:, :row_bytes] = src_2d
            vf.planes[0].update(padded.tobytes())
        if hdr10:
            vf = vf.reformat(
                format=target_pix_fmt,
                dst_colorspace=COLORSPACE_BT2020_NCL,
                dst_color_range=COLOR_RANGE_MPEG,
            )
            _apply_hdr10_color_metadata(vf)
        else:
            vf = vf.reformat(format=target_pix_fmt)
        return vf

    if not isinstance(frame_data, np.ndarray):
        arr = np.frombuffer(frame_data, dtype=np.uint8).reshape((height, width, 3))
    else:
        arr = frame_data
    if arr.shape != (height, width, 3):
        raise ValueError(f"Expected frame shape {(height, width, 3)}, got {arr.shape}.")
    vf = av.VideoFrame.from_ndarray(np.ascontiguousarray(arr, dtype=np.uint8), format="rgb24")
    if hdr10:
        vf = vf.reformat(
            format=target_pix_fmt,
            dst_colorspace=COLORSPACE_BT2020_NCL,
            dst_color_range=COLOR_RANGE_MPEG,
        )
        _apply_hdr10_color_metadata(vf)
    return vf


def encode_mp4(
    output_path: Path,
    width: int,
    height: int,
    fps: float,
    frames: Iterator[Union[np.ndarray, bytes]],
    audio_wav: Optional[Path] = None,
    codec: str = "libx264",
    audio_sample_rate: int = 48000,
    hdr10: bool = False,
    input_format: str = "rgb24",
) -> dict:
    if width < 2 or height < 2 or (width % 2) != 0 or (height % 2) != 0:
        raise ValueError(f"Video dimensions must be even >= 2, got {width}x{height}.")
    if fps <= 0.0:
        raise ValueError(f"FPS must be positive, got {fps}.")
    if audio_sample_rate not in (44100, 48000):
        raise ValueError(f"Audio sample rate must be 44100 or 48000, got {audio_sample_rate}.")
    if input_format not in ("rgb24", "rgb48le"):
        raise ValueError(f"Unsupported input_format '{input_format}', expected 'rgb24' or 'rgb48le'.")
    if audio_wav is not None and not audio_wav.exists():
        raise FileNotFoundError(f"Audio WAV file not found: {audio_wav}")

    output_path = Path(output_path)
    output_path.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = output_path.with_suffix(".tmp.mp4")

    fps_frac = Fraction(fps).limit_denominator(1001)
    chosen_codec = _select_video_codec(codec, width=width, height=height, fps_frac=fps_frac, hdr10=hdr10)
    fallback_codec = "libx265" if hdr10 else "libx264"

    out_container = None
    in_audio_container = None
    video_frames_encoded = 0
    audio_samples_encoded = 0

    try:
        out_container = av.open(str(tmp_path), mode="w", format="mp4", options={"movflags": "+faststart"})
        try:
            video_stream = _open_video_stream(out_container, chosen_codec, width, height, fps_frac, hdr10=hdr10)
        except Exception as exc:
            if chosen_codec == fallback_codec:
                raise
            print(
                f"[encode_mv_mp4] Codec '{chosen_codec}' failed ({exc}); reopening container with {fallback_codec}.",
                file=sys.stderr,
            )
            try:
                out_container.close()
            except Exception:
                pass
            out_container = av.open(str(tmp_path), mode="w", format="mp4", options={"movflags": "+faststart"})
            chosen_codec = fallback_codec
            video_stream = _open_video_stream(out_container, chosen_codec, width, height, fps_frac, hdr10=hdr10)

        target_pix_fmt = video_stream.pix_fmt or _pix_fmt_for_codec(chosen_codec, hdr10)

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

        frame_time_base = Fraction(1, fps_frac) if isinstance(fps_frac, int) else (1 / fps_frac)
        for idx, frame_data in enumerate(frames):
            vf = _make_video_frame(frame_data, width, height, input_format, target_pix_fmt, hdr10=hdr10)
            vf.pts = idx
            vf.time_base = frame_time_base
            for pkt in video_stream.encode(vf):
                out_container.mux(pkt)
            video_frames_encoded += 1
            if audio_stream is not None:
                _pump_audio_until((idx + 1) / float(fps_frac))

        if video_frames_encoded == 0:
            raise RuntimeError("No video frames were provided to encode_mv_mp4.py.")

        for pkt in video_stream.encode(None):
            out_container.mux(pkt)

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
        "pix_fmt": target_pix_fmt,
        "hdr10": bool(hdr10),
        "video_frames": video_frames_encoded,
        "has_audio": audio_stream is not None,
        "audio_samples": audio_samples_encoded,
        "audio_sample_rate": audio_sample_rate if audio_stream is not None else 0,
    }


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(
        description="Encode RGB24/RGB48LE frames + optional WAV into 8-bit SDR or 10-bit HDR10 AV1/HEVC/H.264 MP4 via PyAV."
    )
    parser.add_argument("--probe-encoders", action="store_true", help="Print JSON of working SDR & HDR10 encoders and exit.")
    parser.add_argument("--output", type=Path, default=None, help="Destination .mp4 file path.")
    parser.add_argument("--width", type=int, default=0, help="Frame width (even >= 2).")
    parser.add_argument("--height", type=int, default=0, help="Frame height (even >= 2).")
    parser.add_argument("--fps", type=float, default=30.0, help="Output frame rate (default 30).")
    src_group = parser.add_mutually_exclusive_group(required=False)
    src_group.add_argument("--frames-dir", type=Path, default=None, help="Directory of ordered image frames.")
    src_group.add_argument("--stdin-rgb24", action="store_true", help="Read raw RGB24 frames from stdin.")
    src_group.add_argument("--stdin-rgb48le", action="store_true", help="Read raw 16-bit LE RGB48LE frames from stdin.")
    parser.add_argument("--audio-wav", type=Path, default=None, help="Optional PCM .wav track to mux as AAC.")
    parser.add_argument(
        "--codec",
        type=str,
        default="libx264",
        choices=list(SUPPORTED_CODEC_CHOICES),
        help="Video encoder or auto/av1/hevc/h264 family selector.",
    )
    parser.add_argument("--hdr10", action="store_true", help="Enable 10-bit HDR10 PQ BT.2020 signaling & p010le/yuv420p10le.")
    parser.add_argument("--audio-rate", type=int, default=48000, choices=[44100, 48000], help="AAC sample rate.")
    args = parser.parse_args(argv)

    if args.probe_encoders:
        report = probe_available_encoders(
            width=args.width if args.width >= 160 else 320,
            height=args.height if args.height >= 90 else 180,
            fps=args.fps if args.fps > 0 else 60.0,
        )
        print(json.dumps(report))
        return 0

    if args.output is None or args.width <= 0 or args.height <= 0:
        parser.error("--output, --width, and --height are required unless --probe-encoders is set.")
    if not (args.frames_dir is not None or args.stdin_rgb24 or args.stdin_rgb48le):
        parser.error("One of --frames-dir, --stdin-rgb24, or --stdin-rgb48le is required.")

    if args.stdin_rgb48le:
        frame_iter = iter_stdin_rgb48le_frames(sys.stdin.buffer, args.width, args.height)
        in_fmt = "rgb48le"
    elif args.stdin_rgb24:
        frame_iter = iter_stdin_rgb24_frames(sys.stdin.buffer, args.width, args.height)
        in_fmt = "rgb24"
    else:
        frame_iter = iter_frames_dir(args.frames_dir, args.width, args.height)
        in_fmt = "rgb24"

    summary = encode_mp4(
        output_path=args.output,
        width=args.width,
        height=args.height,
        fps=args.fps,
        frames=frame_iter,
        audio_wav=args.audio_wav,
        codec=args.codec,
        audio_sample_rate=args.audio_rate,
        hdr10=args.hdr10,
        input_format=in_fmt,
    )
    print(
        f"[encode_mv_mp4] Wrote {summary['output']} "
        f"({summary['width']}x{summary['height']} @ {summary['fps']:.2f}fps, "
        f"frames={summary['video_frames']}, codec={summary['codec']}, "
        f"pix_fmt={summary['pix_fmt']}, hdr10={summary['hdr10']}, audio={summary['has_audio']})"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
