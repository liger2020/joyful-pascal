#!/usr/bin/env python3
"""
Shiba Miyuki Local Offline Kokoro ONNX TTS Server.
Binds strictly to loopback (127.0.0.1 or ::1) using Python stdlib ThreadingHTTPServer
and serves blended Shiba Miyuki voice presets as 16-bit PCM 24kHz WAV audio.
"""

from __future__ import annotations

import argparse
import io
import json
import os
import re
import signal
import socket
import sys
import threading
import unicodedata
import wave
from http import HTTPStatus
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import Any

import numpy as np
from kokoro_onnx import Kokoro

ALLOWED_LOOPBACK_HOSTS = frozenset({"127.0.0.1", "::1"})
DEFAULT_HOST = "127.0.0.1"
DEFAULT_PORT = 5002
TARGET_SAMPLE_RATE = 24000
MAX_REQUEST_BODY_BYTES = 1 * 1024 * 1024
MAX_INPUT_CHARS = 8000
MAX_CHUNK_CHARS = 360


class UnprocessableSpeechError(Exception):
    """Raised when text contains no speakable English/Latin characters after sanitization."""
    pass

PRESET_RECIPES: dict[str, list[tuple[str, float]]] = {
    "miyuki_graceful": [
        ("af_nicole", 0.45),
        ("af_bella", 0.35),
        ("bf_emma", 0.20),
    ],
    "miyuki_warm": [
        ("af_heart", 0.60),
        ("af_nicole", 0.40),
    ],
    "miyuki_cool": [
        ("bf_emma", 0.55),
        ("af_sky", 0.45),
    ],
    "aria_natural": [
        ("af_bella", 0.65),
        ("af_heart", 0.35),
    ],
    "claire_studio": [
        ("af_nicole", 0.60),
        ("af_sky", 0.40),
    ],
    "elena_warm": [
        ("bf_emma", 0.60),
        ("af_bella", 0.40),
    ],
}

PRESET_METADATA: dict[str, dict[str, str]] = {
    "miyuki_graceful": {
        "id": "miyuki_graceful",
        "name": "Miyuki Graceful",
        "description": "Poised, clear blend (0.45 af_nicole + 0.35 af_bella + 0.20 bf_emma)",
    },
    "miyuki_warm": {
        "id": "miyuki_warm",
        "name": "Miyuki Warm",
        "description": "Gentle, affectionate blend (0.60 af_heart + 0.40 af_nicole)",
    },
    "miyuki_cool": {
        "id": "miyuki_cool",
        "name": "Miyuki Cool",
        "description": "Composed, crisp blend (0.55 bf_emma + 0.45 af_sky)",
    },
    "aria_natural": {
        "id": "aria_natural",
        "name": "Aria Natural (Realistic)",
        "description": "Natural warm Kokoro blend (0.65 af_bella + 0.35 af_heart)",
    },
    "claire_studio": {
        "id": "claire_studio",
        "name": "Claire Studio (Realistic)",
        "description": "Poised studio Kokoro blend (0.60 af_nicole + 0.40 af_sky)",
    },
    "elena_warm": {
        "id": "elena_warm",
        "name": "Elena Warm (Realistic)",
        "description": "Warm documentary Kokoro blend (0.60 bf_emma + 0.40 af_bella)",
    },
}

EMOTION_SPEED_DELTAS: dict[str, float] = {
    "neutral": 0.00,
    "happy": 0.03,
    "sad": -0.06,
    "relaxed": -0.03,
    "surprised": 0.04,
    "angry": 0.02,
}

TEXT_REPLACEMENTS: dict[str, str] = {
    "\u2018": "'",
    "\u2019": "'",
    "\u201c": '"',
    "\u201d": '"',
    "\u2013": "-",
    "\u2014": ", ",
    "\u2026": "...",
    "\u00a0": " ",
}

SENTENCE_SPLIT_RE = re.compile(r"(?<=[.!?])\s+")


def sanitize_spoken_text(raw_text: str) -> str:
    """Normalizes punctuation and safely strips unsupported characters/emojis."""
    if not raw_text:
        return ""

    text = unicodedata.normalize("NFKC", str(raw_text))
    for src, dst in TEXT_REPLACEMENTS.items():
        text = text.replace(src, dst)

    cleaned_chars: list[str] = []
    for ch in text:
        code = ord(ch)
        if ch in ("\n", "\r", "\t"):
            cleaned_chars.append(" ")
        elif 0x20 <= code <= 0x7E:
            cleaned_chars.append(ch)
        elif ch in ("é", "è", "ê", "à", "á", "ô", "û", "ü", "ñ"):
            cleaned_chars.append(ch)
        # Drop unsupported emojis / CJK / symbol codepoints safely so phonemizer never fails.

    collapsed = re.sub(r"\s+", " ", "".join(cleaned_chars)).strip()
    return collapsed


def chunk_text(text: str, max_chars: int = MAX_CHUNK_CHARS) -> list[str]:
    """Splits long input cleanly along sentence and word boundaries."""
    if not text:
        return []
    if len(text) <= max_chars:
        return [text]

    sentences = SENTENCE_SPLIT_RE.split(text)
    chunks: list[str] = []
    current = ""

    for sentence in sentences:
        sentence = sentence.strip()
        if not sentence:
            continue

        if len(sentence) > max_chars:
            if current:
                chunks.append(current)
                current = ""
            words = sentence.split(" ")
            part = ""
            for word in words:
                candidate = f"{part} {word}".strip() if part else word
                if len(candidate) <= max_chars:
                    part = candidate
                else:
                    if part:
                        chunks.append(part)
                    part = word[:max_chars]
            if part:
                chunks.append(part)
            continue

        candidate = f"{current} {sentence}".strip() if current else sentence
        if len(candidate) <= max_chars:
            current = candidate
        else:
            if current:
                chunks.append(current)
            current = sentence

    if current:
        chunks.append(current)
    return chunks


def encode_pcm16_wav(samples: np.ndarray, sample_rate: int = TARGET_SAMPLE_RATE) -> bytes:
    """Encodes normalized [-1, 1] mono float samples into 16-bit PCM RIFF/WAVE bytes."""
    clipped = np.clip(np.asarray(samples, dtype=np.float32).ravel(), -1.0, 1.0)
    pcm16 = (clipped * 32767.0).astype("<i2")

    buf = io.BytesIO()
    with wave.open(buf, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(int(sample_rate))
        wf.writeframes(pcm16.tobytes())
    return buf.getvalue()


def build_blended_voices(kokoro: Kokoro) -> tuple[dict[str, np.ndarray], list[str]]:
    """Builds normalized float32 blended voice style vectors from loaded voice embeddings."""
    available = kokoro.get_voices()
    if not available:
        raise RuntimeError("Loaded voices-v1.0.bin contains zero voice styles.")

    available_set = set(available)
    fallback_style = np.asarray(kokoro.get_voice_style(available[0]), dtype=np.float32)

    blended: dict[str, np.ndarray] = {}
    for preset_id, recipe in PRESET_RECIPES.items():
        terms: list[tuple[np.ndarray, float]] = []
        total_weight = 0.0
        for voice_name, weight in recipe:
            if voice_name in available_set and weight > 0.0:
                vec = np.asarray(kokoro.get_voice_style(voice_name), dtype=np.float32)
                terms.append((vec, float(weight)))
                total_weight += float(weight)

        if not terms or total_weight <= 0.0:
            print(
                f"[MiyukiKokoro] Warning: recipe voices missing for '{preset_id}'; falling back to '{available[0]}'.",
                file=sys.stderr,
            )
            blended[preset_id] = fallback_style.copy()
            continue

        accum = np.zeros_like(terms[0][0], dtype=np.float32)
        for vec, weight in terms:
            accum += vec * np.float32(weight / total_weight)
        blended[preset_id] = accum.astype(np.float32)

    return blended, available


def compute_effective_speed(raw_speed: Any, emotion: Any, apply_emotion_prosody: Any = True) -> float:
    """Optionally applies emotion prosody nuance and clamps speed safely into [0.65, 1.50]."""
    try:
        base_speed = float(raw_speed) if raw_speed is not None else 1.0
    except (TypeError, ValueError):
        base_speed = 1.0

    if not np.isfinite(base_speed):
        base_speed = 1.0

    apply_flag = True if apply_emotion_prosody is None else bool(apply_emotion_prosody)
    if apply_flag:
        emo_key = str(emotion or "neutral").strip().lower()
        delta = EMOTION_SPEED_DELTAS.get(emo_key, 0.0)
    else:
        delta = 0.0

    return float(max(0.65, min(1.50, base_speed + delta)))


class KokoroSynthesizer:
    """Thread-safe wrapper around Kokoro ONNX and blended Miyuki voice styles."""

    def __init__(self, models_dir: str) -> None:
        model_path = os.path.join(models_dir, "kokoro-v1.0.onnx")
        voices_path = os.path.join(models_dir, "voices-v1.0.bin")

        if not os.path.isfile(model_path):
            raise FileNotFoundError(f"Missing Kokoro ONNX model: {model_path}")
        if not os.path.isfile(voices_path):
            raise FileNotFoundError(f"Missing Kokoro voices file: {voices_path}")

        self._lock = threading.Lock()
        self._kokoro = Kokoro(model_path, voices_path)
        self._blended_voices, self._raw_voices = build_blended_voices(self._kokoro)
        self._raw_voice_set = set(self._raw_voices)

    @property
    def preset_names(self) -> list[str]:
        return list(PRESET_RECIPES.keys())

    def resolve_voice_style(self, voice_name: Any) -> tuple[str, np.ndarray]:
        requested = str(voice_name or "miyuki_graceful").strip()
        if requested in self._blended_voices:
            return requested, self._blended_voices[requested]
        if requested in self._raw_voice_set:
            return requested, np.asarray(self._kokoro.get_voice_style(requested), dtype=np.float32)
        return "miyuki_graceful", self._blended_voices["miyuki_graceful"]

    def synthesize_wav(
        self,
        text: str,
        voice: Any = "miyuki_graceful",
        speed: Any = 1.0,
        emotion: Any = "neutral",
        apply_emotion_prosody: Any = True,
    ) -> bytes:
        if len(text) > MAX_INPUT_CHARS:
            raise ValueError(f"Input text exceeds maximum length of {MAX_INPUT_CHARS} characters.")

        clean_text = sanitize_spoken_text(text)
        if len(clean_text) > MAX_INPUT_CHARS:
            raise ValueError(f"Sanitized text exceeds maximum length of {MAX_INPUT_CHARS} characters.")
        if not clean_text or not any(ch.isalnum() for ch in clean_text):
            raise UnprocessableSpeechError("No speakable English/Latin characters after sanitization.")

        effective_speed = compute_effective_speed(speed, emotion, apply_emotion_prosody)
        chunks = chunk_text(clean_text, MAX_CHUNK_CHARS)

        audio_parts: list[np.ndarray] = []
        sample_rate = TARGET_SAMPLE_RATE
        pause_samples = np.zeros(int(0.08 * TARGET_SAMPLE_RATE), dtype=np.float32)

        with self._lock:
            _, style_vec = self.resolve_voice_style(voice)
            for idx, chunk in enumerate(chunks):
                try:
                    samples, sr = self._kokoro.create(
                        chunk,
                        voice=style_vec,
                        speed=effective_speed,
                        lang="en-us",
                    )
                    sample_rate = int(sr) if sr else TARGET_SAMPLE_RATE
                    arr = np.asarray(samples, dtype=np.float32).ravel()
                    if arr.size > 0:
                        if audio_parts:
                            audio_parts.append(pause_samples)
                        audio_parts.append(arr)
                except ValueError as err:
                    # Gracefully ignore punctuation-only or non-phonemizable chunks
                    print(f"[MiyukiKokoro] Skipping non-phonemizable chunk {idx}: {err}", file=sys.stderr)

        if not audio_parts:
            raise UnprocessableSpeechError("Input text produced no synthesizable speech audio.")

        combined = audio_parts[0] if len(audio_parts) == 1 else np.concatenate(audio_parts)
        return encode_pcm16_wav(combined, sample_rate)


class LoopbackKokoroHttpServer(ThreadingHTTPServer):
    """ThreadingHTTPServer supporting IPv4 (127.0.0.1) and IPv6 (::1) loopback binding."""

    daemon_threads = True
    allow_reuse_address = True

    def __init__(self, server_address: tuple[str, int], handler_cls: type[BaseHTTPRequestHandler], synthesizer: KokoroSynthesizer) -> None:
        self.address_family = socket.AF_INET6 if ":" in server_address[0] else socket.AF_INET
        self.synthesizer = synthesizer
        super().__init__(server_address, handler_cls)


class KokoroRequestHandler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, format: str, *args: Any) -> None:
        # Suppress verbose per-request stdout spam while keeping errors on stderr.
        pass

    def _send_json(self, status: HTTPStatus, payload: dict[str, Any]) -> None:
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        self.send_response(int(status))
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def _send_wav(self, wav_bytes: bytes) -> None:
        self.send_response(int(HTTPStatus.OK))
        self.send_header("Content-Type", "audio/wav")
        self.send_header("Content-Length", str(len(wav_bytes)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(wav_bytes)

    def do_GET(self) -> None:
        path = self.path.split("?", 1)[0]
        synth: KokoroSynthesizer = self.server.synthesizer  # type: ignore[attr-defined]

        if path == "/health":
            self._send_json(
                HTTPStatus.OK,
                {
                    "status": "ok",
                    "engine": "kokoro",
                    "voices": synth.preset_names,
                },
            )
            return

        if path == "/v1/voices":
            voices_list = [PRESET_METADATA[v] for v in synth.preset_names]
            self._send_json(HTTPStatus.OK, {"voices": voices_list})
            return

        self._send_json(HTTPStatus.NOT_FOUND, {"error": f"Unknown route: {path}"})

    def do_POST(self) -> None:
        path = self.path.split("?", 1)[0]
        if path != "/v1/audio/speech":
            self._send_json(HTTPStatus.NOT_FOUND, {"error": f"Unknown route: {path}"})
            return

        try:
            content_length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "Invalid Content-Length header."})
            return

        if content_length <= 0 or content_length > MAX_REQUEST_BODY_BYTES:
            self._send_json(
                HTTPStatus.BAD_REQUEST,
                {"error": f"Request body size must be between 1 and {MAX_REQUEST_BODY_BYTES} bytes."},
            )
            return

        raw_body = self.rfile.read(content_length)
        try:
            payload = json.loads(raw_body.decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError) as err:
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": f"Malformed JSON payload: {err}"})
            return

        if not isinstance(payload, dict):
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "JSON payload must be an object."})
            return

        text = payload.get("input", "")
        if not isinstance(text, str) or not text.strip():
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "Field 'input' must be a non-empty string."})
            return

        response_format = str(payload.get("response_format", "wav") or "wav").strip().lower()
        if response_format != "wav":
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "Only response_format='wav' is supported."})
            return

        voice = payload.get("voice", "miyuki_graceful")
        speed = payload.get("speed", 1.0)
        emotion = payload.get("emotion", "neutral")
        apply_emotion_prosody = payload.get("apply_emotion_prosody", True)

        synth: KokoroSynthesizer = self.server.synthesizer  # type: ignore[attr-defined]
        try:
            wav_bytes = synth.synthesize_wav(
                text=text,
                voice=voice,
                speed=speed,
                emotion=emotion,
                apply_emotion_prosody=apply_emotion_prosody,
            )
        except UnprocessableSpeechError as err:
            self._send_json(HTTPStatus.UNPROCESSABLE_ENTITY, {"error": str(err)})
            return
        except ValueError as err:
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(err)})
            return
        except Exception as err:
            print(f"[MiyukiKokoro] Synthesis error: {err}", file=sys.stderr)
            self._send_json(HTTPStatus.INTERNAL_SERVER_ERROR, {"error": "Speech synthesis failed."})
            return

        self._send_wav(wav_bytes)


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    script_dir = os.path.dirname(os.path.abspath(__file__))
    parser = argparse.ArgumentParser(description="Shiba Miyuki Local Kokoro TTS Server (Loopback Only)")
    parser.add_argument("--host", default=DEFAULT_HOST, help="Loopback bind host (127.0.0.1 or ::1)")
    parser.add_argument("--port", type=int, default=DEFAULT_PORT, help="Loopback bind port (default 5002)")
    parser.add_argument("--models-dir", default=script_dir, help="Directory containing kokoro-v1.0.onnx and voices-v1.0.bin")
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    host = str(args.host).strip()
    if host not in ALLOWED_LOOPBACK_HOSTS:
        print(
            f"[MiyukiKokoro] Refusing non-loopback bind host '{host}'. Allowed hosts: {sorted(ALLOWED_LOOPBACK_HOSTS)}",
            file=sys.stderr,
        )
        return 2

    if not (1 <= args.port <= 65535):
        print(f"[MiyukiKokoro] Invalid port {args.port}; must be 1..65535.", file=sys.stderr)
        return 2

    models_dir = os.path.abspath(args.models_dir)
    print(f"[MiyukiKokoro] Loading Kokoro ONNX from '{models_dir}'...", flush=True)
    synthesizer = KokoroSynthesizer(models_dir)
    server = LoopbackKokoroHttpServer((host, args.port), KokoroRequestHandler, synthesizer)

    def handle_shutdown(_signum: int, _frame: Any) -> None:
        threading.Thread(target=server.shutdown, daemon=True).start()

    signal.signal(signal.SIGINT, handle_shutdown)
    if hasattr(signal, "SIGTERM"):
        signal.signal(signal.SIGTERM, handle_shutdown)

    print(
        f"[MiyukiKokoro] Listening on http://{host}:{args.port} (voices={synthesizer.preset_names})",
        flush=True,
    )
    try:
        server.serve_forever()
    finally:
        server.server_close()
        print("[MiyukiKokoro] Server stopped cleanly.", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
