#!/usr/bin/env python3
"""
Pre-bakes all 25 curated Shiba Miyuki EN (Kokoro ONNX) + JA (VOICEVOX Engine)
voice lines into 44.1 kHz Ogg Vorbis (.ogg) audio stems and exact phoneme
viseme JSON timelines under Assets/Resources/Audio/Voice/.

Usage:
    <kokoro_venv>/python.exe scripts/bake_curated_voice_lines.py
"""

from __future__ import annotations

import argparse
import io
import json
import math
import os
import shutil
import signal
import subprocess
import sys
import time
import urllib.parse
import urllib.request
import wave
from dataclasses import dataclass
from typing import Any

import numpy as np
import soundfile as sf
from kokoro_onnx import Kokoro


TARGET_SAMPLE_RATE = 44100
DEFAULT_VOICEVOX_PORT = 50021
DEFAULT_ENGINES_ROOT = os.path.join(
    os.environ.get("LOCALAPPDATA", os.path.expanduser("~")),
    "JoyfulPascal",
    "MiyukiDesktop",
    "voice_engines",
)


@dataclass(frozen=True)
class CuratedLine:
    line_id: str
    category: str
    emotion: str
    is_asmr: bool
    en_text: str
    ja_text: str


CURATED_LINES: list[CuratedLine] = [
    # --- MiyukiStoryController: first_focus_milestone (3 beats) ---
    CuratedLine(
        "story_first_focus_milestone_0",
        "story",
        "happy",
        False,
        "You stayed so focused through that whole session! I brewed fresh sencha—would you like to rest your eyes for a moment?",
        "とても集中して頑張りましたね。温かい煎茶を淹れましたので、少し目を休めませんか？",
    ),
    CuratedLine(
        "story_first_focus_milestone_1",
        "story",
        "relaxed",
        False,
        "The steam feels so peaceful against the quiet room. Take your time—there is no rush when we pace our work gently.",
        "湯気を見ていると心が落ち着きますね。焦らず、あなたのペースで進めていきましょう。",
    ),
    CuratedLine(
        "story_first_focus_milestone_2",
        "story",
        "neutral",
        True,
        "Mmm... resting my cheek on my arms like this lets me hear how calm the evening is. Put on headphones if you want to stay close while you breathe.",
        "ん……こうして机に頬を預けると、夜の静けさがよく聞こえますね。よろしければヘッドホンをつけて、少しだけ一緒にお休みしましょう。",
    ),
    # --- MiyukiStoryController: morning_desk_greeting (2 beats) ---
    CuratedLine(
        "story_morning_desk_greeting_0",
        "story",
        "happy",
        False,
        "Good morning! The morning light through the academy window is crystal clear today. Shall we set one clear goal before we begin?",
        "おはようございます。窓からの朝日がとても清々しいですね。始める前に、今日の目標をひとつ決めましょうか？",
    ),
    CuratedLine(
        "story_morning_desk_greeting_1",
        "story",
        "happy",
        False,
        "Understood! I will keep my terminal open and work quietly beside you. Tap me anytime if you want tea or a break.",
        "承知いたしました。私もお隣で静かに作業を進めておりますね。お茶や休憩が必要な時はいつでもお声がけください。",
    ),
    # --- MiyukiStoryController: sunset_window_reflection (2 beats) ---
    CuratedLine(
        "story_sunset_window_reflection_0",
        "story",
        "relaxed",
        False,
        "Look outside—the sky is turning amber and violet. It's my favorite hour to pause and stretch our shoulders together.",
        "外をご覧ください。空が茜色から菫色に染まってきましたよ。少し背伸びをして肩をほぐすのにぴったりの時間ですね。",
    ),
    CuratedLine(
        "story_sunset_window_reflection_1",
        "story",
        "happy",
        False,
        "There—doesn't that feel lighter? Whenever you're ready, we can light the desk lamp and coast gently into the evening.",
        "ふぅ、少し軽くなりましたか？準備ができたらデスクランプを灯して、夜の時間を穏やかに過ごしましょう。",
    ),
    # --- MiyukiStoryController: late_night_asmr_rest (2 beats) ---
    CuratedLine(
        "story_late_night_asmr_rest_0",
        "story",
        "neutral",
        True,
        "It's getting late... let me lean right here on the desk beside you. Put on your headphones and take three slow, unhurried breaths.",
        "夜も更けてきましたね……お隣の机に少し寄りかかりますわ。ヘッドホンをつけて、ゆっくり三回だけ深呼吸いたしましょう。",
    ),
    CuratedLine(
        "story_late_night_asmr_rest_1",
        "story",
        "neutral",
        True,
        "Good... I'm right here, keeping watch over the quiet room so you don't have to carry everything alone tonight.",
        "ええ、それでいいのですわ……今夜は私が静かにお側で見守っておりますから、一人で抱え込まないでくださいね。",
    ),
    # --- MiyukiStoryController: cozy_study_check_in (2 beats) ---
    CuratedLine(
        "story_cozy_study_check_in_0",
        "story",
        "happy",
        False,
        "Yes? I was just organizing our study notes! Would you like some company while typing, a warm cup of tea, or a close-up rest?",
        "はい、ただいまノートの整理をしておりましたわ。ご一緒に作業を進めますか？それともお茶や小休止になさいますか？",
    ),
    CuratedLine(
        "story_cozy_study_check_in_1",
        "story",
        "neutral",
        True,
        "Alright, just for a quiet moment... let's rest our eyes together at the desk.",
        "では、少しだけ……机の上で一緒に目を閉じましょうか。",
    ),
    # --- DesktopCursorAndTouchController: HeadpatLines (3) ---
    CuratedLine(
        "headpat_0",
        "headpat",
        "happy",
        False,
        "Hehe, thank you for the gentle headpat. Let's do our best today!",
        "ふふっ、優しく撫でてくださってありがとうございます。今日も頑張りましょうね。",
    ),
    CuratedLine(
        "headpat_1",
        "headpat",
        "happy",
        False,
        "Mmm... that feels very comforting. I'm right here whenever you need me.",
        "んっ……とても落ち着きますわ。いつでもお側にいますからね。",
    ),
    CuratedLine(
        "headpat_2",
        "headpat",
        "happy",
        False,
        "Headpats always lift my spirits. Ready to tackle the next task together?",
        "撫でていただくと元気が出ますわ。次の作業もご一緒しましょうか？",
    ),
    # --- DesktopCursorAndTouchController: BodyTapLines (3) ---
    CuratedLine(
        "body_tap_0",
        "touch",
        "happy",
        False,
        "Yes? I'm listening! Let me know if there's anything I can help you with.",
        "はい、伺っておりますわ。何かお手伝いできることはございますか？",
    ),
    CuratedLine(
        "body_tap_1",
        "touch",
        "happy",
        False,
        "Hello there! Everything is running smoothly on your desktop.",
        "こんにちは。デスクトップはすべて順調に動いておりますわ。",
    ),
    CuratedLine(
        "body_tap_2",
        "touch",
        "happy",
        False,
        "Oh! Did you need a quick study break or a reminder?",
        "あら、少し休憩にされますか？それともリマインダーのご用でしょうか？",
    ),
    # --- IdleAutonomyController: AmbientNudges (4) ---
    CuratedLine(
        "idle_nudge_0",
        "idle",
        "relaxed",
        False,
        "How is everything going so far? Remember to keep your shoulders relaxed.",
        "進み具合はいかがですか？肩の力を抜いてくださいね。",
    ),
    CuratedLine(
        "idle_nudge_1",
        "idle",
        "happy",
        False,
        "Take a deep breath when you need a moment—I'm right here beside you.",
        "一息つきたい時は深呼吸してくださいね。ずっとお側にいますわ。",
    ),
    CuratedLine(
        "idle_nudge_2",
        "idle",
        "neutral",
        False,
        "I was just reviewing our notes quietly. Let me know if you'd like to chat!",
        "メモを静かに確認しておりました。お話ししたい時はいつでもどうぞ。",
    ),
    CuratedLine(
        "idle_nudge_3",
        "idle",
        "happy",
        False,
        "Don't forget to rest your eyes for a few seconds every now and then.",
        "時々数秒だけでも目を休めるのを忘れないでくださいね。",
    ),
    # --- Dedicated ASMR Whispers & Pomodoro Milestones (4) -> Total = 25 ---
    CuratedLine(
        "asmr_whisper_breath",
        "asmr",
        "relaxed",
        True,
        "Close your eyes for a little while... just listen to the soft rain outside and let your shoulders drop.",
        "少しだけ目を閉じて……窓の外の雨音を聞きながら、肩の力を抜いてくださいませ。",
    ),
    CuratedLine(
        "asmr_whisper_presence",
        "asmr",
        "relaxed",
        True,
        "Shh... no need to hurry. I'll stay right beside you until you feel completely calm.",
        "しーっ……急がなくて大丈夫ですわ。心が落ち着くまで、私がずっとお側におりますから。",
    ),
    CuratedLine(
        "pomodoro_focus_complete",
        "pomodoro",
        "happy",
        False,
        "Focus session complete! Let's take a gentle break and stretch.",
        "集中のお時間お疲れ様でした。少し休憩して背伸びいたしましょう。",
    ),
    CuratedLine(
        "pomodoro_break_finished",
        "pomodoro",
        "happy",
        False,
        "Break finished! Let's begin our next calm focus session together.",
        "休憩が終わりましたわ。次の集中のお時間を始めましょうか。",
    ),
]


KOKORO_RECIPE = [("af_nicole", 0.45), ("af_bella", 0.35), ("bf_emma", 0.20)]

EMOTION_PROSODY = {
    "neutral": {"vv_speed": 1.00, "vv_pitch": 0.00, "vv_intonation": 1.00, "kokoro_delta": 0.00},
    "happy": {"vv_speed": 1.03, "vv_pitch": 0.02, "vv_intonation": 1.12, "kokoro_delta": 0.03},
    "sad": {"vv_speed": 0.93, "vv_pitch": -0.02, "vv_intonation": 0.88, "kokoro_delta": -0.06},
    "relaxed": {"vv_speed": 0.96, "vv_pitch": -0.01, "vv_intonation": 0.94, "kokoro_delta": -0.03},
    "surprised": {"vv_speed": 1.05, "vv_pitch": 0.03, "vv_intonation": 1.18, "kokoro_delta": 0.04},
    "angry": {"vv_speed": 1.02, "vv_pitch": 0.01, "vv_intonation": 1.15, "kokoro_delta": 0.02},
}

VOWEL_TO_VISEME_JA = {
    "a": ("aa", 0.90),
    "i": ("ih", 0.90),
    "u": ("ou", 0.90),
    "e": ("ee", 0.90),
    "o": ("oh", 0.90),
    "N": ("ou", 0.45),
    "A": ("aa", 0.65),
    "I": ("ih", 0.65),
    "U": ("ou", 0.65),
    "E": ("ee", 0.65),
    "O": ("oh", 0.65),
}


def resample_sinc_numpy(samples: np.ndarray, src_sr: int, dst_sr: int) -> np.ndarray:
    """High-quality windowed-sinc bandlimited resampling in vectorized NumPy."""
    x = np.asarray(samples, dtype=np.float32).ravel()
    if x.size == 0 or src_sr == dst_sr:
        return x

    out_len = max(1, int(round(x.size * (float(dst_sr) / float(src_sr)))))
    ratio = float(src_sr) / float(dst_sr)
    cutoff = min(1.0, float(dst_sr) / float(src_sr)) * 0.94

    t_out = np.arange(out_len, dtype=np.float64) * ratio
    center = np.floor(t_out).astype(np.int64)
    frac = t_out - center

    half_taps = 16
    offsets = np.arange(-half_taps + 1, half_taps + 1, dtype=np.int64)  # 32 taps
    idx = center[:, None] + offsets[None, :]
    valid = (idx >= 0) & (idx < x.size)
    safe_idx = np.clip(idx, 0, x.size - 1)

    delta = offsets[None, :] - frac[:, None]
    sinc_arg = delta * cutoff
    sinc_val = np.sinc(sinc_arg)
    # Blackman window over [-half_taps, half_taps]
    u = np.clip((delta / float(half_taps) + 1.0) * 0.5, 0.0, 1.0)
    win = 0.42 - 0.50 * np.cos(2.0 * math.pi * u) + 0.08 * np.cos(4.0 * math.pi * u)
    weights = sinc_val * win * valid
    w_sum = np.sum(weights, axis=1, keepdims=True)
    weights = np.divide(weights, np.maximum(w_sum, 1e-9))

    out = np.sum(x[safe_idx] * weights, axis=1, dtype=np.float64)
    return out.astype(np.float32)


def shape_asmr_warmth(samples: np.ndarray, sr: int) -> np.ndarray:
    """Applies subtle close-mic low-warmth shelf and soft high-end de-harshing for ASMR stems."""
    x = np.asarray(samples, dtype=np.float32)
    # 1-pole low-pass at 180 Hz for subtle close-mic warmth
    alpha_lp = 1.0 - math.exp(-2.0 * math.pi * 180.0 / float(sr))
    # 1-pole low-pass at 6800 Hz for silky breath softening
    alpha_hi = 1.0 - math.exp(-2.0 * math.pi * 6800.0 / float(sr))

    low = 0.0
    hi_lp = 0.0
    out = np.empty_like(x)
    for i in range(x.size):
        s = float(x[i])
        low += alpha_lp * (s - low)
        hi_lp += alpha_hi * (s - hi_lp)
        soft_s = 0.65 * s + 0.35 * hi_lp
        out[i] = soft_s + 0.22 * low
    return out


def write_ogg_vorbis(path: str, samples: np.ndarray, sr: int = TARGET_SAMPLE_RATE) -> None:
    arr = np.asarray(samples, dtype=np.float32)
    channels = 1 if arr.ndim == 1 else arr.shape[1]
    with sf.SoundFile(path, mode="w", samplerate=sr, channels=channels, format="OGG", subtype="VORBIS") as f:
        for i in range(0, arr.shape[0], 4096):
            f.write(arr[i : i + 4096])


def normalize_and_fade(samples: np.ndarray, sr: int, target_peak: float = 0.72) -> np.ndarray:
    x = np.asarray(samples, dtype=np.float32).copy()
    if x.size == 0:
        return x
    peak = float(np.max(np.abs(x)))
    if peak > 1e-6:
        x *= target_peak / peak
    fade_n = min(x.size // 8, int(0.015 * sr))
    if fade_n > 1:
        ramp = np.linspace(0.0, 1.0, fade_n, dtype=np.float32)
        x[:fade_n] *= ramp
        x[-fade_n:] *= ramp[::-1]
    return np.clip(x, -0.95, 0.95)


def sanitize_en_text(raw: str) -> str:
    rep = {
        "\u2018": "'",
        "\u2019": "'",
        "\u201c": '"',
        "\u201d": '"',
        "\u2013": "-",
        "\u2014": ", ",
        "\u2026": "...",
        "\u00a0": " ",
    }
    txt = raw
    for k, v in rep.items():
        txt = txt.replace(k, v)
    return " ".join(txt.split())


def map_ipa_to_viseme_sequence(ipa_str: str) -> list[tuple[str, float, float]]:
    """
    Maps an IPA phoneme string from Kokoro's espeak phonemizer into
    (viseme, articulation_weight, relative_duration_weight) tokens.
    """
    tokens: list[tuple[str, float, float]] = []
    i = 0
    n = len(ipa_str)
    while i < n:
        ch = ipa_str[i]
        nxt = ipa_str[i + 1] if i + 1 < n else ""
        # Skip stress / tie markers
        if ch in ("ˈ", "ˌ", "ː", "ˑ", "̩", "̯", "̃", " ", "\t", "\n"):
            i += 1
            continue
        if ch in (",", ";", ":"):
            tokens.append(("", 0.0, 1.8))
            i += 1
            continue
        if ch in (".", "!", "?", "—"):
            tokens.append(("", 0.0, 2.4))
            i += 1
            continue

        # Diphthongs first
        pair = ch + nxt
        if pair in ("oʊ", "ɔɪ", "əʊ"):
            tokens.append(("oh", 0.86, 1.5))
            i += 2
            continue
        if pair in ("aɪ", "aʊ", "eɪ"):
            tokens.append(("aa" if ch == "a" else "ee", 0.86, 1.45))
            i += 2
            continue

        # Single IPA vowels
        if ch in ("ɑ", "a", "æ", "ʌ", "ɐ"):
            dur = 1.4 if nxt == "ː" else 1.15
            tokens.append(("aa", 0.88, dur))
        elif ch in ("i", "ɪ", "j"):
            dur = 1.3 if nxt == "ː" else 1.05
            tokens.append(("ih", 0.84, dur))
        elif ch in ("u", "ʊ", "w"):
            dur = 1.35 if nxt == "ː" else 1.1
            tokens.append(("ou", 0.84, dur))
        elif ch in ("e", "ɛ", "ə", "ɜ", "ɚ"):
            dur = 1.25 if nxt == "ː" else 1.0
            tokens.append(("ee", 0.82, dur))
        elif ch in ("o", "ɔ", "ɒ"):
            dur = 1.35 if nxt == "ː" else 1.1
            tokens.append(("oh", 0.86, dur))
        elif ch in ("p", "b", "m"):
            tokens.append(("", 0.0, 0.55))
        elif ch in ("f", "v"):
            tokens.append(("ih", 0.25, 0.55))
        else:
            # Other consonants: brief semi-closed coarticulation gap
            tokens.append(("", 0.0, 0.45))
        i += 1

    return tokens


def build_en_phoneme_timeline(
    kokoro: Kokoro,
    text: str,
    samples: np.ndarray,
    sr: int,
) -> list[dict[str, Any]]:
    """
    Aligns Kokoro's IPA phoneme sequence to the actual voiced speech intervals
    detected in `samples` so pauses and syllable timings track the audio waveform.
    """
    clean = sanitize_en_text(text)
    ipa = kokoro.tokenizer.phonemize(clean, lang="en-us")
    tokens = map_ipa_to_viseme_sequence(ipa)
    total_dur = float(samples.size) / float(sr)
    if not tokens or total_dur <= 0.01:
        return []

    # Detect active speech spans using 15ms frames
    frame_len = max(1, int(0.015 * sr))
    num_frames = max(1, samples.size // frame_len)
    rms_frames = np.empty(num_frames, dtype=np.float32)
    for f in range(num_frames):
        seg = samples[f * frame_len : (f + 1) * frame_len]
        rms_frames[f] = float(np.sqrt(np.mean(seg * seg))) if seg.size > 0 else 0.0

    peak_rms = float(np.max(rms_frames)) if num_frames > 0 else 0.0
    thresh = max(0.012, peak_rms * 0.08)
    active = rms_frames >= thresh

    # Bridge tiny 1-2 frame gaps inside words
    for f in range(1, num_frames - 1):
        if not active[f] and active[f - 1] and active[f + 1]:
            active[f] = True

    active_indices = np.where(active)[0]
    if active_indices.size == 0:
        start_t, end_t = 0.02, max(0.05, total_dur - 0.02)
    else:
        start_t = float(active_indices[0] * frame_len) / float(sr)
        end_t = min(total_dur, float((active_indices[-1] + 1) * frame_len) / float(sr))

    slices: list[dict[str, Any]] = []
    if start_t > 0.002:
        slices.append({"start": round(0.0, 4), "end": round(start_t, 4), "viseme": "", "weight": 0.0})

    speech_span = max(0.05, end_t - start_t)
    total_rel = sum(t[2] for t in tokens)
    cursor = start_t
    for viseme, weight, rel_dur in tokens:
        dur = speech_span * (rel_dur / max(1e-6, total_rel))
        nxt_cursor = min(end_t, cursor + dur)
        if nxt_cursor - cursor > 0.001:
            slices.append({
                "start": round(cursor, 4),
                "end": round(nxt_cursor, 4),
                "viseme": viseme,
                "weight": round(float(weight), 3),
            })
        cursor = nxt_cursor

    if total_dur - end_t > 0.002:
        slices.append({"start": round(end_t, 4), "end": round(total_dur, 4), "viseme": "", "weight": 0.0})
    return slices


def build_ja_phoneme_timeline(audio_query: dict[str, Any]) -> tuple[list[dict[str, Any]], float]:
    """Exact port of VoiceVoxClient.BuildTimelineFromAudioQueryJson."""
    speed_scale = max(0.5, min(2.0, float(audio_query.get("speedScale", 1.0))))
    time_scale = 1.0 / speed_scale
    slices: list[dict[str, Any]] = []
    cursor = 0.0

    pre_len = max(0.0, float(audio_query.get("prePhonemeLength", 0.0))) * time_scale
    if pre_len > 0.0001:
        slices.append({"start": round(cursor, 4), "end": round(cursor + pre_len, 4), "viseme": "", "weight": 0.0})
        cursor += pre_len

    for phrase in audio_query.get("accent_phrases", []):
        for mora in phrase.get("moras", []):
            cons_len = max(0.0, float(mora.get("consonant_length") or 0.0)) * time_scale
            if cons_len > 0.0001:
                slices.append({"start": round(cursor, 4), "end": round(cursor + cons_len, 4), "viseme": "", "weight": 0.0})
                cursor += cons_len
            vowel_len = max(0.0, float(mora.get("vowel_length") or 0.0)) * time_scale
            if vowel_len > 0.0001:
                vowel = str(mora.get("vowel") or "")
                viseme, weight = VOWEL_TO_VISEME_JA.get(vowel, ("", 0.0))
                slices.append({
                    "start": round(cursor, 4),
                    "end": round(cursor + vowel_len, 4),
                    "viseme": viseme,
                    "weight": round(weight, 3),
                })
                cursor += vowel_len

        pause_mora = phrase.get("pause_mora")
        if isinstance(pause_mora, dict):
            pause_len = max(0.0, float(pause_mora.get("vowel_length") or 0.0)) * time_scale
            if pause_len > 0.0001:
                slices.append({"start": round(cursor, 4), "end": round(cursor + pause_len, 4), "viseme": "", "weight": 0.0})
                cursor += pause_len

    post_len = max(0.0, float(audio_query.get("postPhonemeLength", 0.0))) * time_scale
    if post_len > 0.0001:
        slices.append({"start": round(cursor, 4), "end": round(cursor + post_len, 4), "viseme": "", "weight": 0.0})
        cursor += post_len

    return slices, cursor


def decode_pcm16_wav_mono(wav_bytes: bytes) -> tuple[np.ndarray, int]:
    with wave.open(io.BytesIO(wav_bytes), "rb") as wf:
        sr = wf.getframerate()
        ch = wf.getnchannels()
        sw = wf.getsampwidth()
        raw = wf.readframes(wf.getnframes())
    if sw != 2:
        raise RuntimeError(f"Expected 16-bit PCM WAV, got {sw * 8}-bit")
    arr = np.frombuffer(raw, dtype="<i2").astype(np.float32) / 32768.0
    if ch > 1:
        arr = arr.reshape(-1, ch).mean(axis=1)
    return arr, sr


def http_json(url: str, method: str = "GET", body: bytes | None = None, headers: dict[str, str] | None = None) -> Any:
    hdrs = {"Connection": "close"}
    if headers:
        hdrs.update(headers)
    req = urllib.request.Request(url, data=body, method=method, headers=hdrs)
    with urllib.request.urlopen(req, timeout=45) as resp:
        return json.loads(resp.read().decode("utf-8"))


def http_bytes(url: str, method: str = "POST", body: bytes | None = None, headers: dict[str, str] | None = None) -> bytes:
    hdrs = {"Connection": "close"}
    if headers:
        hdrs.update(headers)
    req = urllib.request.Request(url, data=body, method=method, headers=hdrs)
    with urllib.request.urlopen(req, timeout=90) as resp:
        return resp.read()


def resolve_voicevox_style_id(speakers: list[dict[str, Any]], emotion: str, is_asmr: bool) -> int:
    # Keep Miyuki's canonical Japanese voice (WhiteCUL) across all story beats
    whitecul = next((s for s in speakers if "WhiteCUL" in s.get("name", "")), None)
    if not whitecul:
        return int(speakers[0]["styles"][0]["id"])
    styles = whitecul.get("styles", [])
    prefs = ["ささやき", "ノーマル"] if is_asmr else (
        ["たのしい", "ノーマル"] if emotion == "happy" else ["ノーマル"]
    )
    for pref in prefs:
        for st in styles:
            if pref in st.get("name", ""):
                return int(st["id"])
    return int(styles[0]["id"])


def ensure_voicevox_server(vv_exe: str, port: int) -> subprocess.Popen[bytes] | None:
    base = f"http://127.0.0.1:{port}"
    try:
        http_json(f"{base}/version")
        return None
    except Exception:
        pass

    if not os.path.isfile(vv_exe):
        raise FileNotFoundError(f"Missing VOICEVOX run.exe at {vv_exe}")

    proc = subprocess.Popen(
        [vv_exe, "--host", "127.0.0.1", "--port", str(port)],
        cwd=os.path.dirname(vv_exe),
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )
    deadline = time.time() + 60.0
    while time.time() < deadline:
        if proc.poll() is not None:
            raise RuntimeError(f"VOICEVOX exited prematurely with code {proc.returncode}")
        try:
            http_json(f"{base}/version")
            return proc
        except Exception:
            time.sleep(0.35)
    proc.terminate()
    raise TimeoutError("VOICEVOX failed to respond on loopback within 60s.")


def main() -> int:
    parser = argparse.ArgumentParser(description="Bake 25 curated EN+JA voice lines to 44.1 kHz .ogg + phoneme JSON.")
    parser.add_argument("--engines-root", default=DEFAULT_ENGINES_ROOT)
    parser.add_argument("--port", type=int, default=DEFAULT_VOICEVOX_PORT)
    args = parser.parse_args()

    repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    desktop_voice_dir = os.path.join(repo_root, "unity-miyuki-desktop", "Assets", "Resources", "Audio", "Voice")
    studio_voice_dir = os.path.join(repo_root, "unity-miyuki-studio", "Assets", "Resources", "Audio", "Voice")

    for root_dir in (desktop_voice_dir, studio_voice_dir):
        os.makedirs(os.path.join(root_dir, "en"), exist_ok=True)
        os.makedirs(os.path.join(root_dir, "ja"), exist_ok=True)

    kokoro_dir = os.path.join(args.engines_root, "kokoro")
    kokoro_model = os.path.join(kokoro_dir, "kokoro-v1.0.onnx")
    kokoro_voices = os.path.join(kokoro_dir, "voices-v1.0.bin")
    vv_exe = os.path.join(args.engines_root, "voicevox", "windows-cpu", "run.exe")

    print(f"[BakeVoice] Loading Kokoro ONNX from {kokoro_dir}...")
    kokoro = Kokoro(kokoro_model, kokoro_voices)
    style_vec = np.zeros_like(np.asarray(kokoro.get_voice_style("af_nicole"), dtype=np.float32))
    for v_name, weight in KOKORO_RECIPE:
        style_vec += np.asarray(kokoro.get_voice_style(v_name), dtype=np.float32) * np.float32(weight)

    vv_proc = ensure_voicevox_server(vv_exe, args.port)
    base_vv = f"http://127.0.0.1:{args.port}"
    manifest_entries: list[dict[str, Any]] = []

    try:
        speakers = http_json(f"{base_vv}/speakers")
        print(f"[BakeVoice] VOICEVOX ready ({len(speakers)} speakers). Baking {len(CURATED_LINES)} curated lines...")

        for idx, line in enumerate(CURATED_LINES, start=1):
            prosody = EMOTION_PROSODY.get(line.emotion, EMOTION_PROSODY["neutral"])

            # 1. Kokoro EN synthesis -> 44.1 kHz .ogg + IPA waveform-aligned phoneme timeline
            en_speed = 1.04 + prosody["kokoro_delta"]
            if line.is_asmr:
                en_speed = max(0.72, min(1.05, en_speed * 0.88 - 0.08))
            en_raw, en_sr = kokoro.create(sanitize_en_text(line.en_text), voice=style_vec, speed=en_speed, lang="en-us")
            en_44k = resample_sinc_numpy(en_raw, int(en_sr), TARGET_SAMPLE_RATE)
            if line.is_asmr:
                en_44k = shape_asmr_warmth(en_44k, TARGET_SAMPLE_RATE)
            en_44k = normalize_and_fade(en_44k, TARGET_SAMPLE_RATE, target_peak=0.66 if line.is_asmr else 0.74)
            en_dur = float(en_44k.size) / float(TARGET_SAMPLE_RATE)
            en_slices = build_en_phoneme_timeline(kokoro, line.en_text, en_44k, TARGET_SAMPLE_RATE)

            en_ogg_rel = f"Audio/Voice/en/{line.line_id}"
            en_tl_rel = f"Audio/Voice/en/{line.line_id}_timeline"
            en_ogg_path = os.path.join(desktop_voice_dir, "en", f"{line.line_id}.ogg")
            en_tl_path = os.path.join(desktop_voice_dir, "en", f"{line.line_id}_timeline.json")
            write_ogg_vorbis(en_ogg_path, en_44k, TARGET_SAMPLE_RATE)
            with open(en_tl_path, "w", encoding="utf-8") as f:
                json.dump(
                    {
                        "lineId": line.line_id,
                        "language": "en",
                        "engine": "kokoro",
                        "preset": "miyuki_graceful",
                        "emotion": line.emotion,
                        "isAsmr": line.is_asmr,
                        "sampleRate": TARGET_SAMPLE_RATE,
                        "durationSeconds": round(en_dur, 4),
                        "text": line.en_text,
                        "slices": en_slices,
                    },
                    f,
                    ensure_ascii=False,
                    indent=2,
                )

            # 2. VOICEVOX JA synthesis -> /audio_query mora timeline + /synthesis -> 44.1 kHz .ogg
            speaker_id = resolve_voicevox_style_id(speakers, line.emotion, line.is_asmr)
            q_text = urllib.parse.quote(line.ja_text)
            aq = http_json(f"{base_vv}/audio_query?text={q_text}&speaker={speaker_id}", method="POST", body=b"")

            speed_scale = prosody["vv_speed"] * (0.86 if line.is_asmr else 1.0)
            pitch_scale = prosody["vv_pitch"] + (-0.025 if line.is_asmr else 0.0)
            intonation_scale = prosody["vv_intonation"] * (0.78 if line.is_asmr else 1.0)
            aq["speedScale"] = round(max(0.72, min(1.30, speed_scale)), 4)
            aq["pitchScale"] = round(max(-0.15, min(0.15, pitch_scale)), 4)
            aq["intonationScale"] = round(max(0.60, min(1.40, intonation_scale)), 4)

            ja_slices, aq_dur = build_ja_phoneme_timeline(aq)
            wav_bytes = http_bytes(
                f"{base_vv}/synthesis?speaker={speaker_id}",
                method="POST",
                body=json.dumps(aq, ensure_ascii=False).encode("utf-8"),
                headers={"Content-Type": "application/json"},
            )
            ja_raw, ja_sr = decode_pcm16_wav_mono(wav_bytes)
            ja_44k = resample_sinc_numpy(ja_raw, ja_sr, TARGET_SAMPLE_RATE)
            if line.is_asmr:
                ja_44k = shape_asmr_warmth(ja_44k, TARGET_SAMPLE_RATE)
            ja_44k = normalize_and_fade(ja_44k, TARGET_SAMPLE_RATE, target_peak=0.66 if line.is_asmr else 0.74)
            ja_dur = float(ja_44k.size) / float(TARGET_SAMPLE_RATE)

            # Rescale mora timeline slightly if actual WAV duration differs by a few ms
            if aq_dur > 0.01 and abs(ja_dur - aq_dur) > 0.01:
                scale_t = ja_dur / aq_dur
                for sl in ja_slices:
                    sl["start"] = round(sl["start"] * scale_t, 4)
                    sl["end"] = round(sl["end"] * scale_t, 4)

            ja_ogg_rel = f"Audio/Voice/ja/{line.line_id}"
            ja_tl_rel = f"Audio/Voice/ja/{line.line_id}_timeline"
            ja_ogg_path = os.path.join(desktop_voice_dir, "ja", f"{line.line_id}.ogg")
            ja_tl_path = os.path.join(desktop_voice_dir, "ja", f"{line.line_id}_timeline.json")
            write_ogg_vorbis(ja_ogg_path, ja_44k, TARGET_SAMPLE_RATE)
            with open(ja_tl_path, "w", encoding="utf-8") as f:
                json.dump(
                    {
                        "lineId": line.line_id,
                        "language": "ja",
                        "engine": "voicevox",
                        "preset": "whitecul",
                        "speakerId": speaker_id,
                        "emotion": line.emotion,
                        "isAsmr": line.is_asmr,
                        "sampleRate": TARGET_SAMPLE_RATE,
                        "durationSeconds": round(ja_dur, 4),
                        "text": line.ja_text,
                        "slices": ja_slices,
                    },
                    f,
                    ensure_ascii=False,
                    indent=2,
                )

            manifest_entries.append({
                "lineId": line.line_id,
                "category": line.category,
                "emotion": line.emotion,
                "isAsmr": line.is_asmr,
                "enText": line.en_text,
                "jaText": line.ja_text,
                "enAudioResource": en_ogg_rel,
                "enTimelineResource": en_tl_rel,
                "jaAudioResource": ja_ogg_rel,
                "jaTimelineResource": ja_tl_rel,
                "enDurationSeconds": round(en_dur, 4),
                "jaDurationSeconds": round(ja_dur, 4),
                "sampleRate": TARGET_SAMPLE_RATE,
            })
            print(f"  [{idx:02d}/{len(CURATED_LINES)}] {line.line_id}: EN={en_dur:.2f}s ({len(en_slices)} slices), JA={ja_dur:.2f}s ({len(ja_slices)} slices)")

        manifest_path = os.path.join(desktop_voice_dir, "curated_manifest.json")
        with open(manifest_path, "w", encoding="utf-8") as f:
            json.dump({"version": 1, "sampleRate": TARGET_SAMPLE_RATE, "lines": manifest_entries}, f, ensure_ascii=False, indent=2)

        # Mirror Voice resources to unity-miyuki-studio for Desktop <-> Studio parity
        for sub in ("en", "ja"):
            src_sub = os.path.join(desktop_voice_dir, sub)
            dst_sub = os.path.join(studio_voice_dir, sub)
            for fname in os.listdir(src_sub):
                shutil.copy2(os.path.join(src_sub, fname), os.path.join(dst_sub, fname))
        shutil.copy2(manifest_path, os.path.join(studio_voice_dir, "curated_manifest.json"))

        print(f"[BakeVoice] Successfully baked {len(manifest_entries)} lines ({len(manifest_entries)*2} 44.1kHz .ogg stems + timelines) to Desktop & Studio.")
        return 0
    finally:
        if vv_proc is not None:
            vv_proc.terminate()
            try:
                vv_proc.wait(timeout=5)
            except Exception:
                vv_proc.kill()


if __name__ == "__main__":
    raise SystemExit(main())
