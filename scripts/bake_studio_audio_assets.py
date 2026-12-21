#!/usr/bin/env python3
"""
Synthesizes and exports studio-grade 44.1 kHz Ogg Vorbis (.ogg) audio assets into
Assets/Resources/Audio/{Music,Ambience,Foley}/ for both Desktop and Studio projects:
  - 6 seamless 44.1 kHz stereo music tracks (3 Cozy Study + 3 phrase-matched 120 BPM Dance tracks)
  - 4 seamless 32-36s 44.1 kHz stereo field ambience loops
  - 21 close-mic 44.1 kHz round-robin foley micro-clips (sleeve, teacup, keystrokes, UI ticks, wardrobe chimes)

Usage:
    <python_with_soundfile_or_pyav> scripts/bake_studio_audio_assets.py
    <python_with_soundfile_or_pyav> scripts/bake_studio_audio_assets.py --dance-only
"""

from __future__ import annotations

import argparse
import math
import os
import shutil

import numpy as np

try:
    import soundfile as sf
except ImportError:
    sf = None  # type: ignore[assignment]


SR = 44100


def write_ogg_vorbis(path: str, samples: np.ndarray, sr: int = SR) -> None:
    arr = np.asarray(samples, dtype=np.float32)
    if arr.ndim == 1:
        arr = arr[:, None]
    channels = arr.shape[1]
    if sf is not None:
        with sf.SoundFile(path, mode="w", samplerate=sr, channels=channels, format="OGG", subtype="VORBIS") as f:
            for i in range(0, arr.shape[0], 4096):
                f.write(arr[i : i + 4096])
        return

    import av
    from fractions import Fraction

    layout = "mono" if channels == 1 else "stereo"
    codec_name = "libvorbis" if "libvorbis" in av.codecs_available else "vorbis"
    with av.open(path, mode="w", format="ogg") as container:
        opts = {"strict": "experimental"} if codec_name == "vorbis" else {}
        stream = container.add_stream(codec_name, rate=sr, options=opts)
        stream.layout = layout
        stream.bit_rate = 160000
        planar = np.ascontiguousarray(arr.T, dtype=np.float32)
        frame_size = int(stream.codec_context.frame_size or 1024)
        if frame_size <= 0:
            frame_size = 1024
        pts = 0
        for start in range(0, planar.shape[1], frame_size):
            block = np.ascontiguousarray(planar[:, start : start + frame_size], dtype=np.float32)
            frame = av.AudioFrame.from_ndarray(block, format="fltp", layout=layout)
            frame.sample_rate = sr
            frame.time_base = Fraction(1, sr)
            frame.pts = pts
            pts += block.shape[1]
            for packet in stream.encode(frame):
                container.mux(packet)
        for packet in stream.encode(None):
            container.mux(packet)


def biquad_lowpass(x: np.ndarray, cutoff_hz: float, q: float = 0.707) -> np.ndarray:
    """Fast vectorized-friendly 2nd-order lowpass for offline Python synthesis."""
    w0 = 2.0 * math.pi * cutoff_hz / float(SR)
    cos_w0 = math.cos(w0)
    alpha = math.sin(w0) / (2.0 * q)
    b0 = (1.0 - cos_w0) * 0.5
    b1 = 1.0 - cos_w0
    b2 = b0
    a0 = 1.0 + alpha
    a1 = -2.0 * cos_w0
    a2 = 1.0 - alpha
    b0 /= a0; b1 /= a0; b2 /= a0; a1 /= a0; a2 /= a0

    y = np.empty_like(x, dtype=np.float32)
    x1 = x2 = y1 = y2 = 0.0
    for i in range(x.size):
        xi = float(x[i])
        yi = b0 * xi + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
        x2, x1 = x1, xi
        y2, y1 = y1, yi
        y[i] = yi
    return y


def onepole_lp(x: np.ndarray, cutoff_hz: float) -> np.ndarray:
    alpha = 1.0 - math.exp(-2.0 * math.pi * cutoff_hz / float(SR))
    y = np.empty_like(x, dtype=np.float32)
    acc = 0.0
    for i in range(x.size):
        acc += alpha * (float(x[i]) - acc)
        y[i] = acc
    return y


def onepole_hp(x: np.ndarray, cutoff_hz: float) -> np.ndarray:
    return x - onepole_lp(x, cutoff_hz)


def apply_stereo_room_reverb(stereo: np.ndarray, wet: float = 0.20) -> np.ndarray:
    """Lightweight multi-tap Schroeder-inspired stereo diffuse reverb (sample-accurate)."""
    n = stereo.shape[0]
    dry_l = stereo[:, 0]
    dry_r = stereo[:, 1]
    wet_l = np.zeros(n, dtype=np.float32)
    wet_r = np.zeros(n, dtype=np.float32)
    taps_l = [(1323, 0.34), (2117, 0.25), (3419, 0.18), (5281, 0.12), (7919, 0.08)]
    taps_r = [(1489, 0.34), (2347, 0.25), (3733, 0.18), (5641, 0.12), (8291, 0.08)]
    for d, g in taps_l:
        wet_l[d:] += dry_r[:-d] * g + dry_l[:-d] * (g * 0.5)
        wet_l[:d] += dry_r[-d:] * (g * 0.7)  # wrap for seamless loop tail!
    for d, g in taps_r:
        wet_r[d:] += dry_l[:-d] * g + dry_r[:-d] * (g * 0.5)
        wet_r[:d] += dry_l[-d:] * (g * 0.7)

    wet_l = onepole_lp(wet_l, 4200.0)
    wet_r = onepole_lp(wet_r, 4200.0)
    out = np.empty_like(stereo)
    out[:, 0] = dry_l * (1.0 - wet * 0.3) + wet_l * wet
    out[:, 1] = dry_r * (1.0 - wet * 0.3) + wet_r * wet
    return out


def crossfade_loop_stereo(stereo: np.ndarray, fade_sec: float = 0.06) -> np.ndarray:
    n = stereo.shape[0]
    fade = min(n // 8, int(fade_sec * SR))
    if fade <= 1:
        return stereo
    out = stereo.copy()
    w = np.linspace(0.0, 1.0, fade, dtype=np.float32)[:, None]
    # Overlap-add end tail into start for zero-click seamless loop
    head = out[:fade].copy()
    tail = out[-fade:].copy()
    out[:fade] = head * w + tail * (1.0 - w)
    out[-fade:] = tail * w + head * (1.0 - w)
    return np.clip(out, -0.95, 0.95)


def normalize_stereo(stereo: np.ndarray, target_peak: float = 0.76) -> np.ndarray:
    peak = float(np.max(np.abs(stereo)))
    if peak > 1e-6:
        stereo = stereo * (target_peak / peak)
    return np.clip(stereo, -0.95, 0.95).astype(np.float32)


def add_note_stereo(
    buf: np.ndarray,
    start_sec: float,
    dur_sec: float,
    freq: float,
    amp: float,
    pan: float,
    timbre: str = "rhodes",
) -> None:
    n_total = buf.shape[0]
    i0 = int(round(start_sec * SR))
    n_len = int(round(dur_sec * SR))
    if n_len <= 4:
        return
    t = np.arange(n_len, dtype=np.float32) / float(SR)

    if timbre == "rhodes":
        atk = np.minimum(1.0, t / 0.012)
        env = atk * np.exp(-t * 1.45)
        tine = np.exp(-t * 9.5) * 0.28 * np.sin(2.0 * math.pi * freq * 4.0 * t)
        sig = (
            0.76 * np.sin(2.0 * math.pi * freq * t)
            + 0.20 * np.sin(2.0 * math.pi * freq * 2.0 * t)
            + 0.05 * np.sin(2.0 * math.pi * freq * 3.0 * t)
            + tine
        ) * env
    elif timbre == "celesta":
        atk = np.minimum(1.0, t / 0.005)
        env = atk * np.exp(-t * 2.8)
        sig = (
            0.74 * np.sin(2.0 * math.pi * freq * t)
            + 0.22 * np.sin(2.0 * math.pi * freq * 2.0 * t) * np.exp(-t * 4.2)
            + 0.07 * np.sin(2.0 * math.pi * freq * 3.98 * t) * np.exp(-t * 9.0)
        ) * env
    elif timbre == "felt_piano":
        atk = np.minimum(1.0, t / 0.016)
        env = atk * np.exp(-t * 1.25)
        # Warm coupled strings with subtle detune
        sig = (
            0.55 * np.sin(2.0 * math.pi * freq * t)
            + 0.25 * np.sin(2.0 * math.pi * (freq * 1.0018) * t)
            + 0.14 * np.sin(2.0 * math.pi * freq * 2.0 * t) * np.exp(-t * 2.4)
            + 0.06 * np.sin(2.0 * math.pi * freq * 3.0 * t) * np.exp(-t * 4.5)
        ) * env
    elif timbre == "bass":
        atk = np.minimum(1.0, t / 0.015)
        env = atk * np.exp(-t * 2.1)
        sig = (
            0.82 * np.sin(2.0 * math.pi * freq * t)
            + 0.18 * np.sin(2.0 * math.pi * freq * 2.0 * t) * np.exp(-t * 5.0)
        ) * env
    elif timbre == "funk_bass":
        atk = np.minimum(1.0, t / 0.006)
        env = atk * np.exp(-t * 4.8)
        bright = np.exp(-t * 14.0)
        sig = (
            0.66 * np.sin(2.0 * math.pi * freq * t)
            + 0.24 * np.sin(2.0 * math.pi * freq * 2.0 * t) * (0.45 + 0.55 * bright)
            + 0.14 * np.sin(2.0 * math.pi * freq * 3.0 * t) * bright
            + 0.08 * np.sin(2.0 * math.pi * freq * 4.0 * t) * bright
        ) * env
    elif timbre == "sub_bass":
        atk = np.minimum(1.0, t / 0.010)
        env = atk * np.exp(-t * 2.6)
        sig = (
            0.88 * np.sin(2.0 * math.pi * freq * t)
            + 0.14 * np.sin(2.0 * math.pi * freq * 2.0 * t) * np.exp(-t * 6.5)
        ) * env
    elif timbre == "supersaw":
        atk = np.minimum(1.0, t / 0.014)
        env = atk * np.exp(-t * 1.9)
        sig = np.zeros_like(t)
        for det in (0.994, 0.9985, 1.0, 1.0015, 1.006):
            f_d = freq * det
            sig += (
                0.56 * np.sin(2.0 * math.pi * f_d * t)
                + 0.26 * np.sin(2.0 * math.pi * f_d * 2.0 * t)
                + 0.14 * np.sin(2.0 * math.pi * f_d * 3.0 * t)
                + 0.08 * np.sin(2.0 * math.pi * f_d * 4.0 * t) * np.exp(-t * 3.5)
            ) * 0.22
        sig = sig * env
    elif timbre == "lead_synth":
        atk = np.minimum(1.0, t / 0.008)
        env = atk * np.exp(-t * 3.1)
        vib = 1.0 + 0.0035 * np.sin(2.0 * math.pi * 5.6 * t) * np.minimum(1.0, t / 0.12)
        ph = np.cumsum(2.0 * math.pi * (freq * vib) / float(SR))
        sig = (
            0.62 * np.sin(ph)
            + 0.26 * np.sin(2.0 * ph) * np.exp(-t * 2.2)
            + 0.14 * np.sin(3.0 * ph) * np.exp(-t * 4.5)
            + 0.07 * np.sin(4.0 * ph) * np.exp(-t * 7.5)
        ) * env
    elif timbre == "pluck":
        atk = np.minimum(1.0, t / 0.003)
        env = atk * np.exp(-t * 9.5)
        sig = (
            0.55 * np.sin(2.0 * math.pi * freq * t)
            + 0.30 * np.sin(2.0 * math.pi * freq * 2.0 * t) * np.exp(-t * 12.0)
            + 0.18 * np.sin(2.0 * math.pi * freq * 3.0 * t) * np.exp(-t * 18.0)
            + 0.10 * np.sin(2.0 * math.pi * freq * 5.0 * t) * np.exp(-t * 26.0)
        ) * env
    elif timbre == "flute_lead":
        atk = np.minimum(1.0, t / 0.032)
        env = atk * np.exp(-t * 1.55)
        vib = 1.0 + 0.004 * np.sin(2.0 * math.pi * 5.0 * t) * np.minimum(1.0, t / 0.18)
        ph = np.cumsum(2.0 * math.pi * (freq * vib) / float(SR))
        sig = (
            0.80 * np.sin(ph)
            + 0.18 * np.sin(2.0 * ph) * np.exp(-t * 1.8)
            + 0.05 * np.sin(3.0 * ph) * np.exp(-t * 3.5)
        ) * env
    else:  # bell_synth
        atk = np.minimum(1.0, t / 0.006)
        env = atk * np.exp(-t * 4.2)
        sig = (
            0.68 * np.sin(2.0 * math.pi * freq * t)
            + 0.24 * np.sin(2.0 * math.pi * freq * 2.0 * t)
            + 0.08 * np.sin(2.0 * math.pi * freq * 3.0 * t)
        ) * env

    # Fade end cleanly
    tail = min(n_len // 4, int(0.06 * SR))
    if tail > 1:
        sig[-tail:] *= np.linspace(1.0, 0.0, tail, dtype=np.float32)

    g_l = amp * math.sqrt(max(0.0, min(1.0, 0.5 * (1.0 - pan))))
    g_r = amp * math.sqrt(max(0.0, min(1.0, 0.5 * (1.0 + pan))))

    # Wrap cleanly around loop boundary for seamless tail carry!
    idx = (np.arange(n_len) + i0) % n_total
    buf[idx, 0] += sig * g_l
    buf[idx, 1] += sig * g_r


def add_drum_hit(buf: np.ndarray, start_sec: float, kind: str, amp: float, rng: np.random.Generator) -> None:
    n_total = buf.shape[0]
    i0 = int(round(start_sec * SR))
    if kind == "kick":
        n_len = int(0.28 * SR)
        t = np.arange(n_len, dtype=np.float32) / float(SR)
        f_inst = 48.0 + 115.0 * np.exp(-t * 36.0)
        phase = np.cumsum(2.0 * math.pi * f_inst / float(SR))
        sig = np.sin(phase) * np.exp(-t * 11.5) * np.minimum(1.0, t / 0.003)
        pan_l = pan_r = amp * 0.72
    elif kind == "punch_kick":
        n_len = int(0.30 * SR)
        t = np.arange(n_len, dtype=np.float32) / float(SR)
        f_inst = 46.0 + 150.0 * np.exp(-t * 44.0)
        phase = np.cumsum(2.0 * math.pi * f_inst / float(SR))
        click = onepole_hp(rng.uniform(-1.0, 1.0, n_len).astype(np.float32), 1800.0) * np.exp(-t * 260.0) * 0.24
        sig = (np.sin(phase) * np.exp(-t * 10.0) + click) * np.minimum(1.0, t / 0.0015)
        pan_l = pan_r = amp * 0.78
    elif kind == "clap":
        n_len = int(0.24 * SR)
        t = np.arange(n_len, dtype=np.float32) / float(SR)
        noise = onepole_hp(rng.uniform(-1.0, 1.0, n_len).astype(np.float32), 1050.0)
        bursts = (
            np.exp(-np.maximum(0.0, t) * 140.0)
            + 0.85 * (t >= 0.011) * np.exp(-np.maximum(0.0, t - 0.011) * 130.0)
            + 0.90 * (t >= 0.022) * np.exp(-np.maximum(0.0, t - 0.022) * 19.0)
        ).astype(np.float32)
        sig = noise * bursts * 0.55
        pan_l = amp * 0.74
        pan_r = amp * 0.70
    elif kind == "snap":
        n_len = int(0.11 * SR)
        t = np.arange(n_len, dtype=np.float32) / float(SR)
        body = np.sin(2.0 * math.pi * 1650.0 * t) * np.exp(-t * 68.0) * 0.42
        noise = onepole_hp(rng.uniform(-1.0, 1.0, n_len).astype(np.float32), 2200.0) * np.exp(-t * 48.0) * 0.58
        sig = (body + noise) * np.minimum(1.0, t / 0.001)
        pan_l = amp * 0.64
        pan_r = amp * 0.76
    elif kind == "open_hat":
        n_len = int(0.24 * SR)
        t = np.arange(n_len, dtype=np.float32) / float(SR)
        noise = onepole_hp(rng.uniform(-1.0, 1.0, n_len).astype(np.float32), 5400.0)
        sig = noise * np.exp(-t * 13.5) * np.minimum(1.0, t / 0.002)
        pan_l = amp * 0.76
        pan_r = amp * 0.64
    elif kind == "crash":
        n_len = int(0.95 * SR)
        t = np.arange(n_len, dtype=np.float32) / float(SR)
        noise = onepole_hp(rng.uniform(-1.0, 1.0, n_len).astype(np.float32), 3600.0)
        sig = noise * np.exp(-t * 3.8) * np.minimum(1.0, t / 0.004)
        pan_l = amp * 0.72
        pan_r = amp * 0.72
    elif kind == "snare":
        n_len = int(0.20 * SR)
        t = np.arange(n_len, dtype=np.float32) / float(SR)
        body = np.sin(2.0 * math.pi * 195.0 * t) * np.exp(-t * 22.0) * 0.45
        noise = onepole_hp(rng.uniform(-1.0, 1.0, n_len).astype(np.float32), 1400.0) * np.exp(-t * 16.0) * 0.55
        sig = (body + noise) * np.minimum(1.0, t / 0.002)
        pan_l = amp * 0.68
        pan_r = amp * 0.74
    else:  # hat
        n_len = int(0.075 * SR)
        t = np.arange(n_len, dtype=np.float32) / float(SR)
        noise = onepole_hp(rng.uniform(-1.0, 1.0, n_len).astype(np.float32), 5800.0)
        sig = noise * np.exp(-t * 58.0) * np.minimum(1.0, t / 0.001)
        pan_l = amp * 0.78
        pan_r = amp * 0.62

    idx = (np.arange(n_len) + i0) % n_total
    buf[idx, 0] += sig * pan_l
    buf[idx, 1] += sig * pan_r


def generate_music_tracks(music_dir: str) -> list[str]:
    rng = np.random.default_rng(20261130)
    paths: list[str] = []

    # --- Track 1: Moonlit Study Rhodes (64s, 75 BPM, 20 bars = 64.0s) ---
    dur1 = 64.0
    beat1 = 60.0 / 75.0  # 0.8s per beat, 3.2s per bar -> 20 bars = 64.0s
    buf1 = np.zeros((int(dur1 * SR), 2), dtype=np.float32)
    chords1 = [
        ([174.61, 220.00, 261.63, 329.63, 392.00], 87.31),  # Fmaj9
        ([164.81, 196.00, 246.94, 293.66, 392.00], 82.41),  # Em7(11)
        ([146.83, 220.00, 261.63, 329.63, 349.23], 73.42),  # Dm9
        ([130.81, 196.00, 246.94, 293.66, 329.63], 65.41),  # Cmaj9
    ]
    melody1 = [659.25, 783.99, 698.46, 659.25, 587.33, 523.25, 587.33, 659.25]
    for bar in range(20):
        t0 = bar * 4.0 * beat1
        voicing, bass_f = chords1[bar % 4]
        for j, freq in enumerate(voicing):
            add_note_stereo(buf1, t0 + j * 0.035, 2.9, freq, 0.14, -0.22 + j * 0.11, "rhodes")
        add_note_stereo(buf1, t0 + 2.5 * beat1, 1.3, voicing[2], 0.08, 0.20, "rhodes")
        add_note_stereo(buf1, t0, 1.8, bass_f, 0.24, 0.0, "bass")
        add_note_stereo(buf1, t0 + 2.5 * beat1, 1.0, bass_f * 1.5, 0.16, 0.0, "bass")
        if bar >= 4:
            add_drum_hit(buf1, t0, "kick", 0.26, rng)
            add_drum_hit(buf1, t0 + 1.5 * beat1, "kick", 0.18, rng)
            add_drum_hit(buf1, t0 + 1.0 * beat1, "snare", 0.15, rng)
            add_drum_hit(buf1, t0 + 3.0 * beat1, "snare", 0.16, rng)
            for h in range(8):
                add_drum_hit(buf1, t0 + h * 0.5 * beat1, "hat", 0.06 if h % 2 == 0 else 0.035, rng)
        if bar % 2 == 1:
            m_f = melody1[(bar // 2) % len(melody1)]
            add_note_stereo(buf1, t0 + 0.5 * beat1, 1.5, m_f, 0.09, 0.24, "rhodes")
            add_note_stereo(buf1, t0 + 2.0 * beat1, 1.4, m_f * 0.8909, 0.08, -0.18, "rhodes")

    # Gentle warm vinyl dust
    dust = onepole_lp(rng.uniform(-1.0, 1.0, (buf1.shape[0],)).astype(np.float32), 2400.0) * 0.005
    buf1[:, 0] += dust
    buf1[:, 1] += dust * 0.9
    buf1 = apply_stereo_room_reverb(buf1, wet=0.22)
    buf1 = crossfade_loop_stereo(normalize_stereo(buf1, 0.74), 0.08)
    p1 = os.path.join(music_dir, "track_01_moonlit_study_rhodes.ogg")
    write_ogg_vorbis(p1, buf1, SR)
    paths.append(p1)

    # --- Track 2: First High Music Box (64.0s, 84 BPM -> 22.4 bars -> adjust to 84.375 BPM = 24 bars = 68.266s -> 64.0s at 90 BPM = 24 bars!) ---
    dur2 = 64.0
    beat2 = 60.0 / 90.0  # 24 bars * 4 beats = 96 beats * 2/3s = 64.0s exact!
    buf2 = np.zeros((int(dur2 * SR), 2), dtype=np.float32)
    arp_chords = [
        [261.63, 329.63, 392.00, 493.88, 523.25, 659.25],  # Cmaj7
        [220.00, 261.63, 329.63, 392.00, 440.00, 523.25],  # Am7
        [174.61, 220.00, 261.63, 329.63, 349.23, 440.00],  # Fmaj7
        [196.00, 246.94, 293.66, 349.23, 392.00, 493.88],  # G6/G7
    ]
    tine_mel = [1046.50, 987.77, 783.99, 659.25, 880.00, 783.99, 659.25, 587.33]
    for bar in range(24):
        t0 = bar * 4.0 * beat2
        ch = arp_chords[bar % 4]
        for step in range(8):
            freq = ch[step % len(ch)]
            add_note_stereo(buf2, t0 + step * 0.5 * beat2, 1.4, freq, 0.14, -0.3 + (step % 4) * 0.2, "felt_piano")
            if bar >= 2:
                cel_f = ch[(step + 2) % len(ch)] * 2.0
                add_note_stereo(buf2, t0 + step * 0.5 * beat2, 1.1, cel_f, 0.085, 0.28 - (step % 3) * 0.22, "celesta")
        if bar % 2 == 0:
            mf = tine_mel[(bar // 2) % len(tine_mel)]
            add_note_stereo(buf2, t0, 1.8, mf, 0.095, 0.15, "celesta")
            add_note_stereo(buf2, t0 + 2.0 * beat2, 1.5, mf * 0.75, 0.08, -0.15, "celesta")

    buf2 = apply_stereo_room_reverb(buf2, wet=0.28)
    buf2 = crossfade_loop_stereo(normalize_stereo(buf2, 0.72), 0.08)
    p2 = os.path.join(music_dir, "track_02_first_high_music_box.ogg")
    write_ogg_vorbis(p2, buf2, SR)
    paths.append(p2)

    # --- Track 3: Snowfall Warm Keys (64.0s, 75 BPM, 20 bars, intimate upright acoustic piano) ---
    dur3 = 64.0
    beat3 = 60.0 / 75.0
    buf3 = np.zeros((int(dur3 * SR), 2), dtype=np.float32)
    chords3 = [
        ([146.83, 220.00, 277.18, 329.63], 73.42),  # Dmaj9
        ([123.47, 185.00, 220.00, 293.66], 61.74),  # Bm7
        ([196.00, 246.94, 293.66, 369.99], 98.00),  # Gmaj7
        ([110.00, 164.81, 220.00, 277.18], 55.00),  # A6
    ]
    top3 = [587.33, 659.25, 739.99, 659.25, 554.37, 493.88, 554.37, 587.33]
    for bar in range(20):
        t0 = bar * 4.0 * beat3
        voic, bass_f = chords3[bar % 4]
        add_note_stereo(buf3, t0, 3.1, bass_f, 0.22, -0.1, "felt_piano")
        for k, f in enumerate(voic):
            add_note_stereo(buf3, t0 + k * 0.045, 2.8, f, 0.14, -0.25 + k * 0.16, "felt_piano")
        # Flowing acoustic piano 8th notes
        for s in range(4):
            tf = top3[(bar * 2 + s) % len(top3)]
            add_note_stereo(buf3, t0 + (0.5 + s * 0.85) * beat3, 1.5, tf, 0.095, 0.18 - s * 0.10, "felt_piano")

    buf3 = apply_stereo_room_reverb(buf3, wet=0.25)
    buf3 = crossfade_loop_stereo(normalize_stereo(buf3, 0.74), 0.08)
    p3 = os.path.join(music_dir, "track_03_snowfall_warm_keys.ogg")
    write_ogg_vorbis(p3, buf3, SR)
    paths.append(p3)

    # --- Phrase-matched 120.00 BPM Dance Tracks (Tracks 4, 5, 6) ---
    paths.extend(generate_dance_music_tracks(music_dir))
    return paths


def _apply_beat_sidechain(buf: np.ndarray, beat_sec: float, depth: float = 0.28) -> np.ndarray:
    """Subtle 4-on-the-floor kick pump ducking on synth beds so the 120 BPM downbeat hits cleanly."""
    n = buf.shape[0]
    t = np.arange(n, dtype=np.float32) / float(SR)
    phase = np.mod(t, beat_sec) / beat_sec
    duck = 1.0 - depth * np.exp(-phase * 11.0)
    return buf * duck[:, None]


def _add_noise_riser(buf: np.ndarray, start_sec: float, dur_sec: float, amp: float, rng: np.random.Generator) -> None:
    n_total = buf.shape[0]
    i0 = int(round(start_sec * SR))
    n_len = int(round(dur_sec * SR))
    if n_len <= 16:
        return
    t = np.linspace(0.0, 1.0, n_len, dtype=np.float32)
    raw = onepole_hp(rng.uniform(-1.0, 1.0, n_len).astype(np.float32), 1200.0)
    env = (t ** 2.1) * np.minimum(1.0, (1.0 - t) / 0.03)
    sig = raw * env * amp
    idx = (np.arange(n_len) + i0) % n_total
    buf[idx, 0] += sig * 0.72
    buf[idx, 1] += sig * 0.68


def generate_dance_music_tracks(music_dir: str) -> list[str]:
    """Generates 3 distinct, phrase-matched 120.00 BPM dance tracks aligned to Miyuki's AIST++ routines."""
    rng = np.random.default_rng(20261221)
    beat = 60.0 / 120.0  # Exact 0.5000s per beat, 2.0000s per bar
    paths: list[str] = []

    # ------------------------------------------------------------------
    # Track 4: Crystal Idol Groove (64.0s = 2 x 32.0s @ 120.00 BPM)
    # Aligned to Dance_Crystal_Idol_Step (32.0s = 5 Waacking segments):
    #   Beats  0- 6 ( 0- 3s): Waack Idol Opener
    #   Beats  6-20 ( 3-10s): 360 Waack Runway Turn (spin peak t=5.45s, crash t=6s, riser -> t=10s)
    #   Beats 20-32 (10-16s): Idol Waack Chorus A (euphoric K-pop supersaw drop)
    #   Beats 32-48 (16-24s): Waack Dance Break (percussive slap bass + staccato hits)
    #   Beats 48-64 (24-32s): Starlight Idol Finale (full-energy chorus + octave harmony)
    # ------------------------------------------------------------------
    dur4 = 64.0
    n4 = int(round(dur4 * SR))
    drums4 = np.zeros((n4, 2), dtype=np.float32)
    music4 = np.zeros((n4, 2), dtype=np.float32)

    # Key: D major / B minor bright K-pop idol progression (Gmaj7 -> A -> F#m7 -> Bm7)
    chords4 = [
        ([392.00, 493.88, 587.33, 739.99], 98.00),   # Gmaj7
        ([440.00, 554.37, 659.25, 783.99], 110.00),  # A7/add6
        ([369.99, 440.00, 554.37, 659.25], 92.50),   # F#m7
        ([493.88, 587.33, 739.99, 880.00], 123.47),  # Bm7
    ]
    hook4 = [
        1174.66, 1108.73, 987.77, 739.99, 880.00, 987.77, 1174.66, 1318.51,
        1479.98, 1318.51, 1174.66, 987.77, 880.00, 987.77, 1108.73, 1174.66,
    ]
    break_riff4 = [587.33, 0.0, 739.99, 880.00, 987.77, 0.0, 880.00, 739.99]

    for cycle in range(2):
        cyc_t = cycle * 32.0
        # Transition accents aligned to exact choreography segment boundaries
        add_drum_hit(drums4, cyc_t + 0.0, "crash", 0.24, rng)
        _add_noise_riser(drums4, cyc_t + 3.0, 3.0, 0.11, rng)   # Build into 360 spin
        add_drum_hit(drums4, cyc_t + 6.0, "crash", 0.20, rng)   # Spin-complete accent
        _add_noise_riser(drums4, cyc_t + 8.0, 2.0, 0.16, rng)   # Pre-chorus riser -> t=10s
        add_drum_hit(drums4, cyc_t + 10.0, "crash", 0.30, rng)  # Chorus drop
        add_drum_hit(drums4, cyc_t + 16.0, "crash", 0.24, rng)  # Dance break entry
        _add_noise_riser(drums4, cyc_t + 22.0, 2.0, 0.18, rng)  # Break riser -> Finale t=24s
        add_drum_hit(drums4, cyc_t + 24.0, "crash", 0.32, rng)  # Starlight Finale drop

        for local_bar in range(16):
            bar_t = cyc_t + local_bar * 2.0
            voic, bass_f = chords4[local_bar % 4]
            # Section classification by choreography phrase (exact 2s bars)
            # 0-1: Opener/Spin start, 2-4: Spin/Lift, 5-7: Chorus A, 8-11: Dance Break, 12-15: Starlight Finale
            is_break = 8 <= local_bar <= 11
            is_chorus = (5 <= local_bar <= 7) or (12 <= local_bar <= 15)
            is_finale = 12 <= local_bar <= 15

            # Drums: unmistakable 4-on-the-floor kick + layered clap/snare + crisp 16th hats
            for b in range(4):
                bt = bar_t + b * beat
                add_drum_hit(drums4, bt, "punch_kick", 0.44 if is_chorus else 0.38, rng)
                add_drum_hit(drums4, bt + 0.5 * beat, "open_hat" if (is_chorus and b % 2 == 1) else "hat", 0.11 if is_chorus else 0.085, rng)
                if is_chorus or is_break:
                    add_drum_hit(drums4, bt + 0.25 * beat, "hat", 0.05, rng)
                    add_drum_hit(drums4, bt + 0.75 * beat, "hat", 0.055, rng)
            add_drum_hit(drums4, bar_t + 1.0 * beat, "clap", 0.30 if is_chorus else 0.24, rng)
            add_drum_hit(drums4, bar_t + 3.0 * beat, "clap", 0.32 if is_chorus else 0.26, rng)
            add_drum_hit(drums4, bar_t + 1.0 * beat, "snare", 0.16, rng)
            add_drum_hit(drums4, bar_t + 3.0 * beat, "snare", 0.18, rng)
            # Snare fill on pre-drop bars (bar 4 into Chorus t=10s, bar 11 into Finale t=24s)
            if local_bar in (4, 11):
                for s in range(4):
                    add_drum_hit(drums4, bar_t + (2.0 + s * 0.5) * beat, "snare", 0.18 + s * 0.04, rng)

            # Driving octave bass (staccato funk slap in Dance Break, pumping 8th octaves in Chorus)
            if is_break:
                for step, (ofs, oct_m) in enumerate([(0.0, 1.0), (0.75, 2.0), (1.5, 1.0), (2.0, 1.0), (2.5, 2.0), (3.25, 1.5)]):
                    add_note_stereo(music4, bar_t + ofs * beat, 0.22, bass_f * oct_m, 0.28, 0.0, "funk_bass")
            else:
                for s in range(8):
                    oct_m = 1.0 if s % 2 == 0 else 2.0
                    add_note_stereo(music4, bar_t + s * 0.5 * beat, 0.22, bass_f * oct_m, 0.25 if is_chorus else 0.21, 0.0, "funk_bass")

            # Harmony & lead per phrase
            if is_break:
                # Crisp Waacking stabs on beats 0, 1.5, 2.5, 3.0
                for stab_b in (0.0, 1.5, 2.5):
                    for k, f in enumerate(voic):
                        add_note_stereo(music4, bar_t + stab_b * beat, 0.20, f, 0.12, -0.35 + k * 0.23, "pluck")
                for s, rf in enumerate(break_riff4):
                    if rf > 0.0:
                        add_note_stereo(music4, bar_t + s * 0.5 * beat, 0.22, rf * (1.0 if cycle == 0 else 1.5), 0.13, -0.25 + (s % 2) * 0.5, "lead_synth")
            elif is_chorus:
                # Full euphoric supersaw K-pop chords + soaring hook
                for k, f in enumerate(voic):
                    add_note_stereo(music4, bar_t, 1.85, f, 0.14 if is_finale else 0.12, -0.38 + k * 0.25, "supersaw")
                    add_note_stereo(music4, bar_t + 2.0 * beat, 0.95, f, 0.10, 0.35 - k * 0.23, "supersaw")
                for s in range(4):
                    hf = hook4[(local_bar * 4 + s) % len(hook4)]
                    add_note_stereo(music4, bar_t + s * beat, 0.42, hf, 0.15 if is_finale else 0.13, 0.14 if s % 2 == 0 else -0.14, "lead_synth")
                    if is_finale and (cycle == 1 or s % 2 == 0):
                        add_note_stereo(music4, bar_t + (s + 0.5) * beat, 0.24, hf * 0.5, 0.09, -0.22, "bell_synth")
            else:
                # Opener & 360 Runway Turn: crisp K-pop synth plucks + rising bell arpeggio
                for stab_b in (0.0, 1.5, 2.5, 3.5):
                    for k, f in enumerate(voic):
                        add_note_stereo(music4, bar_t + stab_b * beat, 0.30, f, 0.10, -0.28 + k * 0.18, "pluck")
                for s in range(8):
                    af = voic[s % len(voic)] * 2.0
                    add_note_stereo(music4, bar_t + s * 0.5 * beat, 0.24, af, 0.075, -0.32 + (s % 4) * 0.21, "bell_synth")

    music4 = _apply_beat_sidechain(music4, beat, depth=0.30)
    buf4 = apply_stereo_room_reverb(music4, wet=0.18) + drums4
    buf4 = crossfade_loop_stereo(normalize_stereo(buf4, 0.82), 0.04)
    p4 = os.path.join(music_dir, "track_04_crystal_idol_groove.ogg")
    write_ogg_vorbis(p4, buf4, SR)
    paths.append(p4)

    # ------------------------------------------------------------------
    # Track 5: Cozy Pop Groove (48.0s = 2 x 24.0s @ 120.00 BPM)
    # Aligned to Dance_Cozy_Pop_Groove (24.0s = 3 x 8.0s phrases):
    #   Bars 0- 3 ( 0- 8s): Pop-Lock Opener (funky muted plucks + slap-bass lock)
    #   Bars 4- 7 ( 8-16s): Pop Groove Chorus (bouncy bright disco-pop + glossy hook)
    #   Bars 8-11 (16-24s): K-Pop Street Finale (LA Hip-Hop sub-bounce + brass stabs)
    # ------------------------------------------------------------------
    dur5 = 48.0
    n5 = int(round(dur5 * SR))
    drums5 = np.zeros((n5, 2), dtype=np.float32)
    music5 = np.zeros((n5, 2), dtype=np.float32)

    # Key: F major / D minor upbeat Pop-Funk progression (Bbmaj7 -> C9 -> Am7 -> Dm9)
    chords5 = [
        ([233.08, 293.66, 349.23, 440.00], 116.54),  # Bbmaj7
        ([261.63, 329.63, 392.00, 466.16], 130.81),  # C7
        ([220.00, 261.63, 329.63, 392.00], 110.00),  # Am7
        ([293.66, 349.23, 440.00, 523.25], 146.83),  # Dm7
    ]
    pop_hook5 = [880.00, 1046.50, 932.33, 880.00, 783.99, 698.46, 783.99, 880.00]

    for cycle in range(2):
        cyc_t = cycle * 24.0
        add_drum_hit(drums5, cyc_t + 0.0, "crash", 0.22, rng)
        _add_noise_riser(drums5, cyc_t + 6.5, 1.5, 0.14, rng)   # Lift -> Chorus t=8s
        add_drum_hit(drums5, cyc_t + 8.0, "crash", 0.26, rng)   # Pop Chorus drop
        _add_noise_riser(drums5, cyc_t + 14.5, 1.5, 0.15, rng)  # Lift -> Hip-Hop Finale t=16s
        add_drum_hit(drums5, cyc_t + 16.0, "crash", 0.28, rng)  # Street Finale drop

        for local_bar in range(12):
            bar_t = cyc_t + local_bar * 2.0
            voic, bass_f = chords5[local_bar % 4]
            phrase = local_bar // 4  # 0: Pop-Lock, 1: Pop Chorus, 2: Street Hip-Hop Finale

            if phrase == 0:
                # Funky Pop-Lock pocket: tight kick on 0, 1.5, 2.0, 3.5 + snappy clap on 1, 3
                for kb in (0.0, 1.5, 2.0, 3.0):
                    add_drum_hit(drums5, bar_t + kb * beat, "punch_kick", 0.38, rng)
                add_drum_hit(drums5, bar_t + 1.0 * beat, "clap", 0.26, rng)
                add_drum_hit(drums5, bar_t + 3.0 * beat, "clap", 0.28, rng)
                for h in range(8):
                    add_drum_hit(drums5, bar_t + h * 0.5 * beat, "hat", 0.09 if h % 2 == 0 else 0.055, rng)
                # Funk slap-bass + rhythmic guitar-style chord plucks
                for ofs, om in [(0.0, 1.0), (0.75, 2.0), (1.5, 1.0), (2.0, 1.0), (2.75, 1.5), (3.5, 2.0)]:
                    add_note_stereo(music5, bar_t + ofs * beat, 0.22, bass_f * om * 0.5, 0.28, 0.0, "funk_bass")
                for stab_b in (0.0, 0.75, 1.5, 2.5, 3.25):
                    for k, f in enumerate(voic):
                        add_note_stereo(music5, bar_t + stab_b * beat, 0.18, f * 1.0, 0.11, -0.32 + k * 0.21, "pluck")
            elif phrase == 1:
                # Pop Groove Chorus: 4-on-the-floor disco-pop kick + open hats + glossy lead hook
                for b in range(4):
                    bt = bar_t + b * beat
                    add_drum_hit(drums5, bt, "punch_kick", 0.42, rng)
                    add_drum_hit(drums5, bt + 0.5 * beat, "open_hat" if b % 2 == 1 else "hat", 0.10, rng)
                add_drum_hit(drums5, bar_t + 1.0 * beat, "clap", 0.28, rng)
                add_drum_hit(drums5, bar_t + 3.0 * beat, "clap", 0.30, rng)
                for s in range(8):
                    add_note_stereo(music5, bar_t + s * 0.5 * beat, 0.23, bass_f * (0.5 if s % 2 == 0 else 1.0), 0.25, 0.0, "funk_bass")
                for k, f in enumerate(voic):
                    add_note_stereo(music5, bar_t, 1.75, f, 0.13, -0.30 + k * 0.20, "rhodes")
                    add_note_stereo(music5, bar_t + 1.5 * beat, 0.55, f, 0.09, 0.28 - k * 0.18, "supersaw")
                for s in range(4):
                    hf = pop_hook5[((local_bar - 4) * 2 + s) % len(pop_hook5)]
                    add_note_stereo(music5, bar_t + (s + (0.5 if cycle == 1 and s % 2 == 1 else 0.0)) * beat, 0.38, hf, 0.14, 0.18 if s % 2 == 0 else -0.18, "lead_synth")
            else:
                # K-Pop Street Hip-Hop Finale: bouncy sub-bass + crisp syncopated kick-snare + synth stabs
                for kb in (0.0, 0.75, 2.0, 2.5):
                    add_drum_hit(drums5, bar_t + kb * beat, "punch_kick", 0.44, rng)
                add_drum_hit(drums5, bar_t + 1.0 * beat, "snare", 0.24, rng)
                add_drum_hit(drums5, bar_t + 1.0 * beat, "clap", 0.26, rng)
                add_drum_hit(drums5, bar_t + 3.0 * beat, "snare", 0.26, rng)
                add_drum_hit(drums5, bar_t + 3.0 * beat, "clap", 0.28, rng)
                for h in range(16):
                    add_drum_hit(drums5, bar_t + h * 0.25 * beat, "hat", 0.08 if h % 4 == 0 else 0.045, rng)
                for ofs, dur_b in [(0.0, 0.7), (0.75, 1.1), (2.0, 0.45), (2.5, 1.3)]:
                    add_note_stereo(music5, bar_t + ofs * beat, dur_b * beat, bass_f * 0.5, 0.32, 0.0, "sub_bass")
                for stab_b in (0.0, 2.0, 3.5):
                    for k, f in enumerate(voic):
                        add_note_stereo(music5, bar_t + stab_b * beat, 0.36, f * 1.0, 0.13, -0.35 + k * 0.23, "supersaw")
                for s in range(4):
                    hf = pop_hook5[(s * 2 + cycle) % len(pop_hook5)]
                    add_note_stereo(music5, bar_t + s * beat, 0.30, hf, 0.12, -0.16 + (s % 2) * 0.32, "pluck")

    music5 = _apply_beat_sidechain(music5, beat, depth=0.26)
    buf5 = apply_stereo_room_reverb(music5, wet=0.19) + drums5
    buf5 = crossfade_loop_stereo(normalize_stereo(buf5, 0.82), 0.04)
    p5 = os.path.join(music_dir, "track_05_cozy_pop_groove.ogg")
    write_ogg_vorbis(p5, buf5, SR)
    paths.append(p5)

    # ------------------------------------------------------------------
    # Track 6: Mellow Sway Groove (48.0s = 2 x 24.0s @ 120.00 BPM)
    # Aligned to Dance_Mellow_Sway (24.0s = 3 x 8.0s Street-Jazz phrases):
    #   Bars 0- 3 ( 0- 8s): Lyrical Street-Jazz Sway (warm maj9 Rhodes + finger snaps)
    #   Bars 4- 7 ( 8-16s): Fluid Ribbon Transfer (silky flute lead + flowing city-pop bass)
    #   Bars 8-11 (16-24s): Melodic Lo-Fi Flow (smooth R&B pocket + celesta shimmer)
    # ------------------------------------------------------------------
    dur6 = 48.0
    n6 = int(round(dur6 * SR))
    drums6 = np.zeros((n6, 2), dtype=np.float32)
    music6 = np.zeros((n6, 2), dtype=np.float32)

    # Key: Eb major / C minor smooth City-Pop / R&B Street-Jazz progression (Abmaj9 -> Gm7 -> Fm9 -> Bb13)
    chords6 = [
        ([207.65, 261.63, 311.13, 392.00, 466.16], 103.83),  # Abmaj9
        ([196.00, 233.08, 293.66, 349.23, 440.00], 98.00),   # Gm9
        ([174.61, 207.65, 261.63, 311.13, 392.00], 87.31),   # Fm9
        ([233.08, 293.66, 349.23, 415.30, 523.25], 116.54),  # Bb9
    ]
    jazz_mel6 = [622.25, 698.46, 783.99, 932.33, 783.99, 698.46, 622.25, 587.33]

    for cycle in range(2):
        cyc_t = cycle * 24.0
        for local_bar in range(12):
            bar_t = cyc_t + local_bar * 2.0
            voic, bass_f = chords6[local_bar % 4]
            phrase = local_bar // 4  # 0: Jazz Sway, 1: Ribbon Transfer, 2: Melodic Flow

            # Smooth 120 BPM R&B / Street-Jazz groove (warm kick + crisp snaps on beats 1 & 3)
            add_drum_hit(drums6, bar_t + 0.0 * beat, "kick", 0.34, rng)
            add_drum_hit(drums6, bar_t + 2.0 * beat, "kick", 0.28, rng)
            if phrase >= 1:
                add_drum_hit(drums6, bar_t + 1.5 * beat, "kick", 0.22, rng)
                add_drum_hit(drums6, bar_t + 3.5 * beat, "kick", 0.20, rng)
            add_drum_hit(drums6, bar_t + 1.0 * beat, "snap", 0.24, rng)
            add_drum_hit(drums6, bar_t + 3.0 * beat, "snap", 0.26, rng)
            if phrase == 1:
                add_drum_hit(drums6, bar_t + 1.0 * beat, "snare", 0.12, rng)
                add_drum_hit(drums6, bar_t + 3.0 * beat, "snare", 0.14, rng)
            for h in range(8):
                add_drum_hit(drums6, bar_t + h * 0.5 * beat, "hat", 0.065 if h % 2 == 0 else 0.038, rng)

            # Warm silky bassline locked to the 120 BPM pocket
            add_note_stereo(music6, bar_t + 0.0 * beat, 0.90, bass_f * 0.5, 0.26, 0.0, "bass")
            add_note_stereo(music6, bar_t + 2.0 * beat, 0.72, bass_f * 0.5, 0.22, 0.0, "bass")
            add_note_stereo(music6, bar_t + 3.5 * beat, 0.24, bass_f * 0.75, 0.18, 0.0, "bass")

            # Lush strummed Rhodes maj9 voicings
            for k, f in enumerate(voic):
                add_note_stereo(music6, bar_t + k * 0.025, 1.85, f, 0.115, -0.32 + k * 0.16, "rhodes")
            add_note_stereo(music6, bar_t + 2.5 * beat, 0.65, voic[2], 0.085, 0.22, "rhodes")
            add_note_stereo(music6, bar_t + 2.5 * beat, 0.65, voic[3], 0.080, -0.20, "rhodes")

            if phrase == 1:
                # Fluid Ribbon Transfer: expressive warm flute-lead phrases
                m0 = jazz_mel6[((local_bar - 4) * 2) % len(jazz_mel6)]
                m1 = jazz_mel6[((local_bar - 4) * 2 + 1) % len(jazz_mel6)]
                add_note_stereo(music6, bar_t + 0.0 * beat, 0.92, m0, 0.14, 0.16, "flute_lead")
                add_note_stereo(music6, bar_t + 2.0 * beat, 0.92, m1, 0.13, -0.16, "flute_lead")
            elif phrase == 2:
                # Melodic Lo-Fi Flow: delicate celesta & Rhodes bell arpeggios
                for s in range(4):
                    cf = voic[s % len(voic)] * 2.0
                    add_note_stereo(music6, bar_t + (s + 0.5) * beat, 0.52, cf, 0.085 if cycle == 0 else 0.10, -0.26 + s * 0.18, "celesta")
            elif cycle == 1:
                # Subtle top Rhodes answer on second pass of Phrase 0
                m0 = jazz_mel6[(local_bar * 2) % len(jazz_mel6)]
                add_note_stereo(music6, bar_t + 1.5 * beat, 0.85, m0, 0.095, 0.24, "rhodes")

    music6 = _apply_beat_sidechain(music6, beat, depth=0.16)
    buf6 = apply_stereo_room_reverb(music6, wet=0.24) + drums6
    buf6 = crossfade_loop_stereo(normalize_stereo(buf6, 0.78), 0.04)
    p6 = os.path.join(music_dir, "track_06_mellow_sway_groove.ogg")
    write_ogg_vorbis(p6, buf6, SR)
    paths.append(p6)
    return paths


def generate_ambience_loops(amb_dir: str) -> list[str]:
    rng = np.random.default_rng(778899)
    paths: list[str] = []

    # 1. Rain on Glass (36s)
    dur = 36.0
    n = int(dur * SR)
    w_l = rng.uniform(-1.0, 1.0, n).astype(np.float32)
    w_r = rng.uniform(-1.0, 1.0, n).astype(np.float32)
    bed_l = biquad_lowpass(onepole_hp(w_l, 160.0), 3400.0) * 0.32
    bed_r = biquad_lowpass(onepole_hp(w_r, 160.0), 3400.0) * 0.32
    # Add low warm outdoor rain wash
    wash_l = onepole_lp(w_l, 420.0) * 0.25
    wash_r = onepole_lp(w_r, 420.0) * 0.25
    rain = np.stack([bed_l + wash_l, bed_r + wash_r], axis=1)
    # Sparse resonant droplet taps on glass
    for _ in range(380):
        t0 = float(rng.uniform(0.0, dur - 0.15))
        f = float(rng.uniform(950.0, 3100.0))
        pan = float(rng.uniform(-0.85, 0.85))
        amp = float(rng.uniform(0.025, 0.085))
        dn = int(0.09 * SR)
        tt = np.arange(dn, dtype=np.float32) / float(SR)
        tap = np.sin(2.0 * math.pi * f * tt) * np.exp(-tt * 55.0) * np.minimum(1.0, tt / 0.0015)
        i0 = int(t0 * SR)
        idx = (np.arange(dn) + i0) % n
        rain[idx, 0] += tap * amp * (1.0 - pan * 0.5)
        rain[idx, 1] += tap * amp * (1.0 + pan * 0.5)
    rain = crossfade_loop_stereo(normalize_stereo(rain, 0.55), 0.25)
    p_rain = os.path.join(amb_dir, "amb_rain_on_glass.ogg")
    write_ogg_vorbis(p_rain, rain, SR)
    paths.append(p_rain)

    # 2. Winter Wind (36s)
    w_l = rng.uniform(-1.0, 1.0, n).astype(np.float32)
    w_r = rng.uniform(-1.0, 1.0, n).astype(np.float32)
    t_arr = np.arange(n, dtype=np.float32) / float(SR)
    gust_l = 0.40 + 0.35 * np.sin(2.0 * math.pi * (1.0 / 9.0) * t_arr) + 0.18 * np.sin(2.0 * math.pi * (2.0 / 9.0) * t_arr + 0.8)
    gust_r = 0.40 + 0.35 * np.sin(2.0 * math.pi * (1.0 / 9.0) * t_arr + 1.1) + 0.18 * np.sin(2.0 * math.pi * (3.0 / 18.0) * t_arr)
    low_l = biquad_lowpass(onepole_hp(w_l, 90.0), 460.0, q=1.8) * gust_l
    low_r = biquad_lowpass(onepole_hp(w_r, 90.0), 520.0, q=1.8) * gust_r
    howl = biquad_lowpass(onepole_hp(w_l * 0.5 + w_r * 0.5, 310.0), 680.0, q=3.2) * (0.35 + 0.45 * np.maximum(0.0, np.sin(2.0 * math.pi * (1.0 / 12.0) * t_arr)))
    wind = np.stack([low_l + howl * 0.45, low_r + howl * 0.50], axis=1)
    wind = crossfade_loop_stereo(normalize_stereo(wind, 0.52), 0.35)
    p_wind = os.path.join(amb_dir, "amb_winter_wind.ogg")
    write_ogg_vorbis(p_wind, wind, SR)
    paths.append(p_wind)

    # 3. Glass Furin Chimes (36s)
    breeze_l = onepole_lp(rng.uniform(-1.0, 1.0, n).astype(np.float32), 700.0) * 0.07
    breeze_r = onepole_lp(rng.uniform(-1.0, 1.0, n).astype(np.float32), 700.0) * 0.07
    chimes = np.stack([breeze_l, breeze_r], axis=1)
    furin_freqs = [1174.66, 1318.51, 1567.98, 1760.0, 2093.0]
    for k in range(28):
        t0 = float(rng.uniform(0.4, dur - 2.2))
        f = float(rng.choice(furin_freqs)) * float(rng.uniform(0.992, 1.008))
        pan = float(rng.uniform(-0.55, 0.55))
        amp = float(rng.uniform(0.14, 0.28))
        cn = int(2.2 * SR)
        tt = np.arange(cn, dtype=np.float32) / float(SR)
        # Authentic Edo glass modes (1.0, 2.756, 5.404)
        bell = (
            0.70 * np.sin(2.0 * math.pi * f * tt) * np.exp(-tt * 2.1)
            + 0.22 * np.sin(2.0 * math.pi * f * 2.756 * tt) * np.exp(-tt * 5.2)
            + 0.08 * np.sin(2.0 * math.pi * f * 5.404 * tt) * np.exp(-tt * 9.5)
        ) * np.minimum(1.0, tt / 0.002)
        i0 = int(t0 * SR)
        idx = (np.arange(cn) + i0) % n
        chimes[idx, 0] += bell * amp * math.sqrt(0.5 * (1.0 - pan))
        chimes[idx, 1] += bell * amp * math.sqrt(0.5 * (1.0 + pan))
    chimes = apply_stereo_room_reverb(chimes, wet=0.22)
    chimes = crossfade_loop_stereo(normalize_stereo(chimes, 0.56), 0.25)
    p_chimes = os.path.join(amb_dir, "amb_glass_furin_chimes.ogg")
    write_ogg_vorbis(p_chimes, chimes, SR)
    paths.append(p_chimes)

    # 4. Evening Crickets (32s)
    dur_c = 32.0
    nc = int(dur_c * SR)
    air_l = onepole_lp(rng.uniform(-1.0, 1.0, nc).astype(np.float32), 650.0) * 0.09
    air_r = onepole_lp(rng.uniform(-1.0, 1.0, nc).astype(np.float32), 650.0) * 0.09
    crickets = np.stack([air_l, air_r], axis=1)
    callers = [
        (4250.0, 29.0, 0.72, -0.58, 0.14),
        (4580.0, 33.0, 0.85, 0.52, 0.12),
        (4080.0, 26.0, 1.15, -0.15, 0.09),
    ]
    for carrier, pulse_hz, period, pan, amp in callers:
        t_pos = 0.2
        while t_pos < dur_c - 0.5:
            chirp_dur = float(rng.uniform(0.24, 0.36))
            cn = int(chirp_dur * SR)
            tt = np.arange(cn, dtype=np.float32) / float(SR)
            # 3-4 rapid stridulation syllables per chirp
            env = np.sin(math.pi * tt / chirp_dur) ** 1.3 * np.maximum(0.0, np.sin(2.0 * math.pi * pulse_hz * tt))
            sig = np.sin(2.0 * math.pi * carrier * tt) * env
            i0 = int(t_pos * SR)
            idx = (np.arange(cn) + i0) % nc
            crickets[idx, 0] += sig * amp * math.sqrt(0.5 * (1.0 - pan))
            crickets[idx, 1] += sig * amp * math.sqrt(0.5 * (1.0 + pan))
            t_pos += period * float(rng.uniform(0.88, 1.12))
    crickets = crossfade_loop_stereo(normalize_stereo(crickets, 0.50), 0.25)
    p_crickets = os.path.join(amb_dir, "amb_evening_crickets.ogg")
    write_ogg_vorbis(p_crickets, crickets, SR)
    paths.append(p_crickets)
    return paths


def generate_foley_clips(foley_dir: str) -> list[str]:
    rng = np.random.default_rng(44100)
    paths: list[str] = []

    def write_clip(name: str, samples: np.ndarray) -> None:
        arr = np.asarray(samples, dtype=np.float32)
        fade = min(arr.shape[0] // 6, int(0.01 * SR))
        if fade > 1:
            ramp = np.linspace(0.0, 1.0, fade, dtype=np.float32)
            if arr.ndim == 2:
                arr[:fade] *= ramp[:, None]
                arr[-fade:] *= ramp[::-1, None]
            else:
                arr[:fade] *= ramp
                arr[-fade:] *= ramp[::-1]
        peak = float(np.max(np.abs(arr)))
        if peak > 1e-6:
            arr = arr * (0.70 / peak)
        out_path = os.path.join(foley_dir, f"{name}.ogg")
        write_ogg_vorbis(out_path, np.clip(arr, -0.95, 0.95), SR)
        paths.append(out_path)

    # 1. 4x Fabric sleeve-on-wood rustles (0.38s - 0.50s)
    for k in range(1, 5):
        dur = 0.36 + k * 0.035
        n = int(dur * SR)
        t = np.arange(n, dtype=np.float32) / float(SR)
        noise = rng.uniform(-1.0, 1.0, n).astype(np.float32)
        cloth = biquad_lowpass(onepole_hp(noise, 680.0 + k * 90.0), 3200.0 - k * 140.0)
        wood = biquad_lowpass(onepole_hp(noise, 110.0), 260.0, q=2.4) * 0.45
        env = np.sin(math.pi * t / dur) ** 1.4 * (0.7 + 0.3 * np.sin(2.0 * math.pi * (4.5 + k) * t))
        write_clip(f"foley_sleeve_rustle_{k:02d}", (cloth * 0.72 + wood) * env)

    # 2. 4x Porcelain teacup clinks (0.30s - 0.40s)
    for k in range(1, 5):
        dur = 0.34
        n = int(dur * SR)
        t = np.arange(n, dtype=np.float32) / float(SR)
        f0 = 1820.0 + k * 95.0
        sig = (
            0.55 * np.sin(2.0 * math.pi * f0 * t) * np.exp(-t * 16.0)
            + 0.32 * np.sin(2.0 * math.pi * (f0 * 1.84) * t) * np.exp(-t * 24.0)
            + 0.18 * np.sin(2.0 * math.pi * (f0 * 2.86) * t) * np.exp(-t * 36.0)
            + 0.25 * rng.uniform(-1.0, 1.0, n).astype(np.float32) * np.exp(-t * 180.0)
        ) * np.minimum(1.0, t / 0.001)
        write_clip(f"foley_teacup_clink_{k:02d}", sig)

    # 3. 6x Soft thocky keystrokes (0.16s)
    for k in range(1, 7):
        dur = 0.16
        n = int(dur * SR)
        t = np.arange(n, dtype=np.float32) / float(SR)
        thock_f = 155.0 + k * 14.0
        click_f = 1900.0 + k * 130.0
        down = (
            0.70 * np.sin(2.0 * math.pi * thock_f * t) * np.exp(-t * 34.0)
            + 0.22 * np.sin(2.0 * math.pi * click_f * t) * np.exp(-t * 140.0)
            + 0.16 * onepole_lp(rng.uniform(-1.0, 1.0, n).astype(np.float32), 2600.0) * np.exp(-t * 95.0)
        ) * np.minimum(1.0, t / 0.001)
        # Subtle upstroke at 55ms
        t_up = np.maximum(0.0, t - 0.055)
        up_mask = (t >= 0.055).astype(np.float32)
        up = 0.26 * np.sin(2.0 * math.pi * (thock_f * 1.35) * t_up) * np.exp(-t_up * 55.0) * up_mask
        write_clip(f"foley_keystroke_{k:02d}", down + up)

    # 4. 3x UI glass hover ticks (0.09s)
    for k in range(1, 4):
        dur = 0.09
        n = int(dur * SR)
        t = np.arange(n, dtype=np.float32) / float(SR)
        f0 = 2350.0 + k * 240.0
        sig = (
            0.78 * np.sin(2.0 * math.pi * f0 * t) * np.exp(-t * 48.0)
            + 0.22 * np.sin(2.0 * math.pi * (f0 * 1.5) * t) * np.exp(-t * 68.0)
        ) * np.minimum(1.0, t / 0.0012)
        write_clip(f"foley_ui_hover_{k:02d}", sig)

    # 5. 4x Crystal wardrobe shimmer chimes (0.55s stereo)
    chord_sets = [
        [1567.98, 2093.00, 2637.02, 3135.96],
        [1760.00, 2217.46, 2637.02, 3520.00],
        [1396.91, 1760.00, 2093.00, 2793.83],
        [1479.98, 1975.53, 2349.32, 2959.96],
    ]
    for k, freqs in enumerate(chord_sets, start=1):
        dur = 0.56
        buf = np.zeros((int(dur * SR), 2), dtype=np.float32)
        for j, f in enumerate(freqs):
            add_note_stereo(buf, j * 0.045, 0.38, f, 0.22, -0.45 + j * 0.30, "celesta")
        write_clip(f"foley_wardrobe_shimmer_{k:02d}", buf)

    return paths


def main() -> int:
    parser = argparse.ArgumentParser(description="Bake 44.1 kHz studio Ogg Vorbis audio assets.")
    parser.add_argument("--dance-only", action="store_true", help="Regenerate only the 3 phrase-matched 120 BPM dance tracks.")
    args = parser.parse_args()

    repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    desktop_audio = os.path.join(repo_root, "unity-miyuki-desktop", "Assets", "Resources", "Audio")
    studio_audio = os.path.join(repo_root, "unity-miyuki-studio", "Assets", "Resources", "Audio")

    for sub in ("Music", "Ambience", "Foley"):
        os.makedirs(os.path.join(desktop_audio, sub), exist_ok=True)
        os.makedirs(os.path.join(studio_audio, sub), exist_ok=True)

    if args.dance_only:
        print("[BakeStudioAudio] Generating 3 phrase-matched 120 BPM Dance tracks...")
        dance_paths = generate_dance_music_tracks(os.path.join(desktop_audio, "Music"))
        print(f"  Generated {len(dance_paths)} dance music tracks.")
        for p in dance_paths:
            shutil.copy2(p, os.path.join(studio_audio, "Music", os.path.basename(p)))
        print("[BakeStudioAudio] Mirrored dance tracks to Studio!")
        return 0

    print("[BakeStudioAudio] Generating 6 seamless 44.1 kHz stereo Music tracks...")
    music_paths = generate_music_tracks(os.path.join(desktop_audio, "Music"))
    print(f"  Generated {len(music_paths)} music tracks.")

    print("[BakeStudioAudio] Generating 4 seamless 44.1 kHz stereo Field Ambience loops...")
    amb_paths = generate_ambience_loops(os.path.join(desktop_audio, "Ambience"))
    print(f"  Generated {len(amb_paths)} ambience loops.")

    print("[BakeStudioAudio] Generating 21 round-robin 44.1 kHz Foley micro-clips...")
    foley_paths = generate_foley_clips(os.path.join(desktop_audio, "Foley"))
    print(f"  Generated {len(foley_paths)} foley clips.")

    for sub in ("Music", "Ambience", "Foley"):
        src = os.path.join(desktop_audio, sub)
        dst = os.path.join(studio_audio, sub)
        for fname in os.listdir(src):
            shutil.copy2(os.path.join(src, fname), os.path.join(dst, fname))

    print("[BakeStudioAudio] Mirroring to Studio complete!")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
