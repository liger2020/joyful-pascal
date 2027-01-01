#!/usr/bin/env python3
"""
Shiba Miyuki Local Offline Kokoro ONNX TTS Server.
Binds strictly to loopback (127.0.0.1 or ::1) using Python stdlib ThreadingHTTPServer
and serves blended Shiba Miyuki voice presets as 16-bit PCM 24kHz WAV audio.
"""

from __future__ import annotations

import argparse
import hmac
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

try:
    from kokoro_onnx import Kokoro
except ImportError:  # pragma: no cover - allows stdlib HTTP security tests without kokoro_onnx
    Kokoro = None  # type: ignore[assignment]

ALLOWED_LOOPBACK_HOSTS = frozenset({"127.0.0.1", "::1"})
ALLOWED_HTTP_HOSTNAMES = frozenset({"127.0.0.1", "localhost", "[::1]"})
DEFAULT_HOST = "127.0.0.1"
DEFAULT_PORT = 5002
TARGET_SAMPLE_RATE = 24000
MAX_REQUEST_BODY_BYTES = 1 * 1024 * 1024
MAX_INPUT_CHARS = 8000
MAX_CHUNK_CHARS = 360
DEFAULT_MAX_CONCURRENT_CONNECTIONS = 8
DEFAULT_CLIENT_SOCKET_TIMEOUT_SEC = 10.0
KOKORO_TOKEN_ENV_VAR = "MIYUKI_KOKORO_TOKEN"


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
        if Kokoro is None:
            raise RuntimeError("kokoro_onnx package is not installed in this Python environment.")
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


def is_allowed_loopback_host_header(host_header: str | None, bound_port: int) -> bool:
    """SEC-03: Validates HTTP Host header against strict loopback allowlist (DNS-rebinding defense)."""
    if not host_header:
        return False
    raw = host_header.strip()
    if not raw or any(ch.isspace() for ch in raw):
        return False

    lower = raw.lower()
    if lower.startswith("[::1]"):
        rest = lower[5:]
        if not rest:
            return True
        if rest.startswith(":") and rest[1:].isdigit():
            return int(rest[1:]) == int(bound_port)
        return False

    if ":" in lower:
        host_part, port_part = lower.rsplit(":", 1)
        if host_part not in ("127.0.0.1", "localhost"):
            return False
        if not port_part.isdigit():
            return False
        return int(port_part) == int(bound_port)

    return lower in ("127.0.0.1", "localhost")


def is_allowed_origin_headers(
    origin_headers: str | list[str] | None,
    sec_fetch_site_headers: str | list[str] | None,
) -> bool:
    """SEC-03: Rejects browser cross-origin requests across ALL Origin and Sec-Fetch-Site headers."""
    if origin_headers is not None:
        origins = [origin_headers] if isinstance(origin_headers, str) else list(origin_headers)
        if len(origins) > 1:
            return False
        for origin in origins:
            if origin is not None and str(origin).strip():
                return False

    if sec_fetch_site_headers is not None:
        sfs_list = [sec_fetch_site_headers] if isinstance(sec_fetch_site_headers, str) else list(sec_fetch_site_headers)
        if len(sfs_list) > 1:
            return False
        for raw_sfs in sfs_list:
            if raw_sfs is not None:
                sfs = str(raw_sfs).strip().lower()
                if sfs and sfs != "none":
                    return False
    return True


def is_json_content_type(content_type: str | None) -> bool:
    """SEC-03: Requires explicit application/json media type (blocks simple text/plain no-cors CSRF)."""
    if not content_type:
        return False
    media_type = content_type.split(";", 1)[0].strip().lower()
    return media_type == "application/json"


class LoopbackKokoroHttpServer(ThreadingHTTPServer):
    """ThreadingHTTPServer supporting IPv4 (127.0.0.1) and IPv6 (::1) loopback binding
    with bounded concurrency, per-client timeouts, and optional env bearer token auth."""

    daemon_threads = True
    allow_reuse_address = True

    def __init__(
        self,
        server_address: tuple[str, int],
        handler_cls: type[BaseHTTPRequestHandler],
        synthesizer: Any,
        *,
        auth_token: str | None = None,
        max_concurrent_connections: int = DEFAULT_MAX_CONCURRENT_CONNECTIONS,
        client_timeout_sec: float = DEFAULT_CLIENT_SOCKET_TIMEOUT_SEC,
    ) -> None:
        self.address_family = socket.AF_INET6 if ":" in server_address[0] else socket.AF_INET
        self.synthesizer = synthesizer
        if auth_token is None:
            self.auth_token = os.environ.get(KOKORO_TOKEN_ENV_VAR, "").strip()
        else:
            self.auth_token = str(auth_token).strip()
        self.max_concurrent_connections = max(1, int(max_concurrent_connections))
        self.client_timeout_sec = max(0.25, float(client_timeout_sec))
        self._conn_gate = threading.BoundedSemaphore(self.max_concurrent_connections)
        super().__init__(server_address, handler_cls)

    def process_request(self, request: Any, client_address: Any) -> None:
        if not self._conn_gate.acquire(blocking=False):
            # SEC-03 / BP-20: Fail closed with 503 + Connection: close when concurrency cap is reached.
            try:
                body = b'{"error":"Server busy; concurrent connection limit reached."}'
                resp = (
                    b"HTTP/1.1 503 Service Unavailable\r\n"
                    b"Content-Type: application/json; charset=utf-8\r\n"
                    + f"Content-Length: {len(body)}\r\n".encode("ascii")
                    + b"Cache-Control: no-store\r\n"
                    b"X-Content-Type-Options: nosniff\r\n"
                    b"Referrer-Policy: no-referrer\r\n"
                    b"Connection: close\r\n\r\n"
                    + body
                )
                # Drain any queued request bytes briefly so Windows TCP delivers FIN instead of RST.
                request.settimeout(0.05)
                try:
                    request.recv(4096)
                except OSError:
                    pass
                request.settimeout(1.0)
                request.sendall(resp)
                try:
                    request.shutdown(socket.SHUT_WR)
                except OSError:
                    pass
            except OSError:
                pass
            finally:
                self.shutdown_request(request)
            return

        try:
            super().process_request(request, client_address)
        except Exception:
            self._conn_gate.release()
            raise

    def process_request_thread(self, request: Any, client_address: Any) -> None:
        try:
            super().process_request_thread(request, client_address)
        finally:
            self._conn_gate.release()


class KokoroRequestHandler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def setup(self) -> None:
        timeout_sec = getattr(self.server, "client_timeout_sec", DEFAULT_CLIENT_SOCKET_TIMEOUT_SEC)
        try:
            self.request.settimeout(timeout_sec)
        except OSError:
            pass
        super().setup()

    def log_message(self, format: str, *args: Any) -> None:
        # Suppress verbose per-request stdout spam while keeping errors on stderr.
        pass

    def send_error(self, code: int, message: str | None = None, explain: str | None = None) -> None:
        """BP-20: Always close connection on HTTP errors (including 501 PUT/DELETE) to prevent keep-alive desync."""
        self.close_connection = True
        try:
            status = HTTPStatus(code)
        except ValueError:
            status = HTTPStatus.BAD_REQUEST
        self._send_json(status, {"error": message or status.phrase}, force_close=True)

    def _send_json(
        self,
        status: HTTPStatus,
        payload: dict[str, Any],
        *,
        force_close: bool = False,
        extra_headers: dict[str, str] | None = None,
    ) -> None:
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        should_close = force_close or int(status) >= 400
        if should_close:
            self.close_connection = True
        self.send_response(int(status))
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        if extra_headers:
            for k, v in extra_headers.items():
                self.send_header(k, v)
        if should_close:
            self.send_header("Connection", "close")
        self.end_headers()
        if getattr(self, "command", None) != "HEAD":
            self.wfile.write(body)

    def _send_wav(self, wav_bytes: bytes) -> None:
        self.send_response(int(HTTPStatus.OK))
        self.send_header("Content-Type", "audio/wav")
        self.send_header("Content-Length", str(len(wav_bytes)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        self.end_headers()
        self.wfile.write(wav_bytes)

    def _validate_security_headers(self) -> bool:
        """SEC-03: Enforces loopback Host allowlist, cross-origin rejection, and optional bearer token."""
        host_values = self.headers.get_all("Host") or []
        if len(host_values) != 1 or not is_allowed_loopback_host_header(host_values[0], self.server.server_port):
            self._send_json(HTTPStatus.FORBIDDEN, {"error": "Forbidden: disallowed Host header."}, force_close=True)
            return False

        origin_values = self.headers.get_all("Origin") or []
        sfs_values = self.headers.get_all("Sec-Fetch-Site") or []
        if not is_allowed_origin_headers(origin_values, sfs_values):
            self._send_json(HTTPStatus.FORBIDDEN, {"error": "Forbidden: cross-origin browser requests are blocked."}, force_close=True)
            return False

        if self.headers.get_all("Transfer-Encoding"):
            self._send_json(
                HTTPStatus.BAD_REQUEST,
                {"error": "Transfer-Encoding is not supported."},
                force_close=True,
            )
            return False

        expected_token: str = getattr(self.server, "auth_token", "")
        if expected_token:
            auth_values = self.headers.get_all("Authorization") or []
            if len(auth_values) != 1:
                self._send_json(
                    HTTPStatus.UNAUTHORIZED,
                    {"error": "Unauthorized: missing or duplicate Bearer token."},
                    force_close=True,
                    extra_headers={"WWW-Authenticate": "Bearer"},
                )
                return False
            auth_header = auth_values[0].strip()
            prefix = "Bearer "
            if not auth_header.startswith(prefix):
                self._send_json(
                    HTTPStatus.UNAUTHORIZED,
                    {"error": "Unauthorized: missing Bearer token."},
                    force_close=True,
                    extra_headers={"WWW-Authenticate": "Bearer"},
                )
                return False
            provided = auth_header[len(prefix):].strip()
            if not hmac.compare_digest(provided, expected_token):
                self._send_json(
                    HTTPStatus.UNAUTHORIZED,
                    {"error": "Unauthorized: invalid Bearer token."},
                    force_close=True,
                    extra_headers={"WWW-Authenticate": "Bearer"},
                )
                return False
        return True

    def do_GET(self) -> None:
        if not self._validate_security_headers():
            return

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

        self._send_json(HTTPStatus.NOT_FOUND, {"error": f"Unknown route: {path}"}, force_close=True)

    def do_POST(self) -> None:
        if not self._validate_security_headers():
            return

        path = self.path.split("?", 1)[0]
        if path != "/v1/audio/speech":
            self._send_json(HTTPStatus.NOT_FOUND, {"error": f"Unknown route: {path}"}, force_close=True)
            return

        ct_values = self.headers.get_all("Content-Type") or []
        if len(ct_values) != 1 or not is_json_content_type(ct_values[0]):
            self._send_json(
                HTTPStatus.UNSUPPORTED_MEDIA_TYPE,
                {"error": "Content-Type must be application/json."},
                force_close=True,
            )
            return

        cl_values = self.headers.get_all("Content-Length") or []
        if len(cl_values) != 1:
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "Missing or duplicate Content-Length header."}, force_close=True)
            return

        raw_cl = cl_values[0].strip()
        if not raw_cl or not raw_cl.isascii() or not raw_cl.isdigit():
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "Invalid Content-Length header."}, force_close=True)
            return
        content_length = int(raw_cl)

        if content_length <= 0:
            self._send_json(
                HTTPStatus.BAD_REQUEST,
                {"error": f"Request body size must be between 1 and {MAX_REQUEST_BODY_BYTES} bytes."},
                force_close=True,
            )
            return

        if content_length > MAX_REQUEST_BODY_BYTES:
            self._send_json(
                HTTPStatus.REQUEST_ENTITY_TOO_LARGE,
                {"error": f"Request body exceeds maximum size of {MAX_REQUEST_BODY_BYTES} bytes."},
                force_close=True,
            )
            return

        raw_body = self.rfile.read(content_length)
        if len(raw_body) != content_length:
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "Truncated request body."}, force_close=True)
            return

        try:
            payload = json.loads(raw_body.decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError) as err:
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": f"Malformed JSON payload: {err}"}, force_close=True)
            return

        if not isinstance(payload, dict):
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "JSON payload must be an object."}, force_close=True)
            return

        text = payload.get("input", "")
        if not isinstance(text, str) or not text.strip():
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "Field 'input' must be a non-empty string."}, force_close=True)
            return

        response_format = str(payload.get("response_format", "wav") or "wav").strip().lower()
        if response_format != "wav":
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": "Only response_format='wav' is supported."}, force_close=True)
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
            self._send_json(HTTPStatus.UNPROCESSABLE_ENTITY, {"error": str(err)}, force_close=True)
            return
        except ValueError as err:
            self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(err)}, force_close=True)
            return
        except Exception as err:
            print(f"[MiyukiKokoro] Synthesis error: {err}", file=sys.stderr)
            self._send_json(HTTPStatus.INTERNAL_SERVER_ERROR, {"error": "Speech synthesis failed."}, force_close=True)
            return

        self._send_wav(wav_bytes)


def serve_until_stopped(
    server: LoopbackKokoroHttpServer,
    stop_flag: list[bool],
    poll_interval_sec: float = 0.25,
) -> None:
    """BP-20: Lock-free poll loop so signal handlers only flip a boolean flag (zero threads in signal handlers)."""
    server.timeout = max(0.05, float(poll_interval_sec))
    while not stop_flag[0]:
        server.handle_request()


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
    stop_flag = [False]

    def handle_shutdown(_signum: int, _frame: Any) -> None:
        # BP-20: Never spawn threads or acquire locks inside a Python signal handler.
        stop_flag[0] = True

    signal.signal(signal.SIGINT, handle_shutdown)
    if hasattr(signal, "SIGTERM"):
        signal.signal(signal.SIGTERM, handle_shutdown)

    print(
        f"[MiyukiKokoro] Listening on http://{host}:{args.port} (voices={synthesizer.preset_names})",
        flush=True,
    )
    try:
        serve_until_stopped(server, stop_flag)
    finally:
        server.server_close()
        print("[MiyukiKokoro] Server stopped cleanly.", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
