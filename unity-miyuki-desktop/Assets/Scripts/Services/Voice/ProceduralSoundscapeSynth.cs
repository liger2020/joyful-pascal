using System;
using UnityEngine;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Procedural PCM synthesis and loop-safe AudioClip generators used as zero-asset fallbacks
    /// by <see cref="MiyukiSoundscapeMixer"/> (Lo-Fi Rhodes/Music-Box tracks, 4 ambient layers,
    /// Sleep Sanctuary 1/f pink-noise bed, and tactile foley clips).
    /// </summary>
    public static class ProceduralSoundscapeSynth
    {
        public static AudioClip GenerateProceduralPinkSleepBedClip()
        {
            const int sr = MiyukiSoundscapeMixer.ProceduralSampleRate;
            const int seconds = 4;
            int frames = sr * seconds;
            var stereo = new float[frames * 2];
            var rng = new System.Random(20261230);
            float b0L = 0f, b1L = 0f, b2L = 0f, lpL = 0f;
            float b0R = 0f, b1R = 0f, b2R = 0f, lpR = 0f;
            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                float wL = (float)(rng.NextDouble() * 2.0 - 1.0);
                float wR = (float)(rng.NextDouble() * 2.0 - 1.0);
                b0L = 0.99765f * b0L + wL * 0.0990460f;
                b1L = 0.96300f * b1L + wL * 0.2965164f;
                b2L = 0.57000f * b2L + wL * 1.0526913f;
                b0R = 0.99765f * b0R + wR * 0.0990460f;
                b1R = 0.96300f * b1R + wR * 0.2965164f;
                b2R = 0.57000f * b2R + wR * 1.0526913f;
                float pinkL = (b0L + b1L + b2L + wL * 0.1848f) * 0.14f;
                float pinkR = (b0R + b1R + b2R + wR * 0.1848f) * 0.14f;
                // Gentle low-pass pillow warmth (~650 Hz) + slow breath-swell amplitude contour
                lpL = lpL * 0.92f + pinkL * 0.08f;
                lpR = lpR * 0.92f + pinkR * 0.08f;
                float swell = 0.88f + 0.12f * Mathf.Sin(2f * Mathf.PI * 0.25f * t);
                stereo[i * 2] = Mathf.Clamp(lpL * swell, -0.65f, 0.65f);
                stereo[i * 2 + 1] = Mathf.Clamp(lpR * swell, -0.65f, 0.65f);
            }
            ApplyLoopBoundaryCrossfade(stereo, frames, Mathf.RoundToInt(sr * 0.12f));
            var clip = AudioClip.Create("SleepSanctuary_PinkBed", frames, 2, sr, stream: false);
            clip.SetData(stereo, 0);
            return clip;
        }

        public static AudioClip GenerateProceduralFoleyClip(FoleyCategory category)
        {
            const int sr = MiyukiSoundscapeMixer.ProceduralSampleRate;
            float dur = category == FoleyCategory.SleeveRustle ? 0.14f : (category == FoleyCategory.WardrobeShimmer ? 0.22f : 0.065f);
            int samples = Mathf.Max(64, Mathf.RoundToInt(sr * dur));
            float[] mono = new float[samples];
            uint seed = 0x9E3779B9u ^ (uint)((int)category * 2654435761u);
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sr;
                float u = i / (float)(samples - 1);
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float noise = ((seed & 0xFFFFu) / 32768f) - 1f;
                if (category == FoleyCategory.SleeveRustle)
                {
                    float env = Mathf.Sin(u * Mathf.PI) * (1f - 0.35f * u);
                    mono[i] = noise * env * 0.22f;
                }
                else if (category == FoleyCategory.WardrobeShimmer || category == FoleyCategory.TeacupClink)
                {
                    float f1 = category == FoleyCategory.TeacupClink ? 2150f : 1560f;
                    float f2 = category == FoleyCategory.TeacupClink ? 3420f : 2340f;
                    float env = Mathf.Exp(-t * 24f);
                    mono[i] = (Mathf.Sin(2f * Mathf.PI * f1 * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * f2 * t) * 0.4f) * env * 0.28f;
                }
                else
                {
                    // Crisp tactile switch/lamp/radio mechanical click
                    float env = Mathf.Exp(-t * 85f);
                    float tone = Mathf.Sin(2f * Mathf.PI * 1240f * t) * 0.55f + noise * 0.45f;
                    mono[i] = tone * env * 0.36f;
                }
            }
            AudioClip clip = AudioClip.Create($"ProceduralFoley_{category}", samples, 1, sr, false);
            clip.SetData(mono, 0);
            return clip;
        }

        public static AudioClip GenerateProceduralMusicClip(string trackId)
        {
            const int sr = MiyukiSoundscapeMixer.ProceduralSampleRate;
            const float duration = 16.0f;
            int frames = Mathf.RoundToInt(sr * duration);
            float[] stereo = new float[frames * 2];

            if (string.Equals(trackId, "proc_music_box", StringComparison.OrdinalIgnoreCase))
            {
                // Music Box Lullaby: gentle pentatonic arpeggio with plucked tine decay
                float[] notes =
                {
                    523.25f, 659.25f, 783.99f, 987.77f, 783.99f, 659.25f, 523.25f, 659.25f,
                    440.00f, 523.25f, 659.25f, 783.99f, 659.25f, 523.25f, 440.00f, 523.25f,
                    349.23f, 440.00f, 523.25f, 659.25f, 523.25f, 440.00f, 349.23f, 440.00f,
                    392.00f, 493.88f, 587.33f, 783.99f, 659.25f, 587.33f, 493.88f, 392.00f
                };
                float stepDur = duration / notes.Length;
                for (int i = 0; i < frames; i++)
                {
                    float t = i / (float)sr;
                    float sampleL = 0f;
                    float sampleR = 0f;

                    for (int n = 0; n < notes.Length; n++)
                    {
                        float localT = t - n * stepDur;
                        if (localT < 0f) localT += duration;
                        if (localT > 2.2f) continue;

                        float f = notes[n];
                        float env = Mathf.Exp(-localT * 3.1f) * Mathf.Clamp01(localT * 90f);
                        float tone = Mathf.Sin(2f * Mathf.PI * f * localT) * 0.72f +
                                     Mathf.Sin(2f * Mathf.PI * f * 2f * localT) * 0.22f * Mathf.Exp(-localT * 4.5f) +
                                     Mathf.Sin(2f * Mathf.PI * f * 3f * localT) * 0.06f * Mathf.Exp(-localT * 8f);
                        float pan = (n % 2 == 0) ? 0.42f : 0.58f;
                        sampleL += tone * env * (1f - pan) * 0.34f;
                        sampleR += tone * env * pan * 0.34f;
                    }

                    stereo[i * 2] = Mathf.Clamp(sampleL, -0.85f, 0.85f);
                    stereo[i * 2 + 1] = Mathf.Clamp(sampleR, -0.85f, 0.85f);
                }
            }
            else
            {
                bool midnight = string.Equals(trackId, "proc_midnight_keys", StringComparison.OrdinalIgnoreCase);
                float[][] chords = midnight
                    ? new[]
                    {
                        new[] { 146.83f, 220.00f, 277.18f, 329.63f }, // Dmaj9
                        new[] { 123.47f, 185.00f, 220.00f, 293.66f }, // Bm7
                        new[] { 196.00f, 246.94f, 293.66f, 369.99f }, // Gmaj7
                        new[] { 110.00f, 164.81f, 220.00f, 277.18f }  // A6
                    }
                    : new[]
                    {
                        new[] { 174.61f, 220.00f, 261.63f, 329.63f }, // Fmaj7
                        new[] { 164.81f, 196.00f, 246.94f, 293.66f }, // Em7
                        new[] { 146.83f, 220.00f, 261.63f, 329.63f }, // Dm9
                        new[] { 130.81f, 196.00f, 246.94f, 329.63f }  // Cmaj7
                    };

                float chordDur = duration / chords.Length;
                float lpL = 0f;
                float lpR = 0f;
                for (int i = 0; i < frames; i++)
                {
                    float t = i / (float)sr;
                    int cIdx = Math.Min(chords.Length - 1, Mathf.FloorToInt(t / chordDur));
                    float localT = t - cIdx * chordDur;
                    float fadeIn = Mathf.Clamp01(localT / 0.08f);
                    float fadeOut = Mathf.Clamp01((chordDur - localT) / 0.25f);
                    float env = fadeIn * fadeOut * Mathf.Exp(-localT * 0.28f);

                    float[] chord = chords[cIdx];
                    float sumL = 0f;
                    float sumR = 0f;
                    float trem = 0.88f + 0.12f * Mathf.Sin(2f * Mathf.PI * 1.25f * t);

                    for (int v = 0; v < chord.Length; v++)
                    {
                        float f = chord[v];
                        float detune = (v - 1.5f) * 0.35f;
                        float tine = Mathf.Exp(-localT * 4.5f) * 0.16f * Mathf.Sin(2f * Mathf.PI * f * 3f * t);
                        float sigL = Mathf.Sin(2f * Mathf.PI * (f - detune) * t) + 0.25f * Mathf.Sin(2f * Mathf.PI * f * 2f * t) + tine;
                        float sigR = Mathf.Sin(2f * Mathf.PI * (f + detune) * t) + 0.25f * Mathf.Sin(2f * Mathf.PI * f * 2f * t) + tine;
                        sumL += sigL;
                        sumR += sigR;
                    }

                    // Gentle warm Rhodes lowpass
                    float rawL = (sumL / chord.Length) * env * trem * 0.42f;
                    float rawR = (sumR / chord.Length) * env * trem * 0.42f;
                    lpL = lpL * 0.72f + rawL * 0.28f;
                    lpR = lpR * 0.72f + rawR * 0.28f;

                    stereo[i * 2] = Mathf.Clamp(lpL, -0.85f, 0.85f);
                    stereo[i * 2 + 1] = Mathf.Clamp(lpR, -0.85f, 0.85f);
                }
            }

            ApplyLoopBoundaryCrossfade(stereo, frames, Mathf.RoundToInt(sr * 0.08f));
            var clip = AudioClip.Create($"Procedural_{trackId}", frames, 2, sr, stream: false);
            clip.SetData(stereo, 0);
            return clip;
        }

        public static AudioClip GenerateProceduralAmbientClip(AmbientLayerKind layer)
        {
            const int sr = MiyukiSoundscapeMixer.ProceduralSampleRate;
            const float duration = 8.0f;
            int frames = Mathf.RoundToInt(sr * duration);
            float[] stereo = new float[frames * 2];
            var rng = new System.Random(1337 + (int)layer * 97);

            float pinkL = 0f;
            float pinkR = 0f;
            float lpL = 0f;
            float lpR = 0f;

            // Precompute sparse chime/droplet impulses for Rain / WindChimes
            float[] chimeFreqs = { 1046.5f, 1174.66f, 1318.51f, 1567.98f, 1760.0f };
            float[] dropTimes = new float[layer == AmbientLayerKind.WindChimes ? 7 : 18];
            float[] dropFreqs = new float[dropTimes.Length];
            for (int k = 0; k < dropTimes.Length; k++)
            {
                dropTimes[k] = (float)(rng.NextDouble() * (duration - 0.8f));
                dropFreqs[k] = chimeFreqs[rng.Next(0, chimeFreqs.Length)];
            }

            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)sr;
                float whiteL = (float)(rng.NextDouble() * 2.0 - 1.0);
                float whiteR = (float)(rng.NextDouble() * 2.0 - 1.0);

                pinkL = pinkL * 0.92f + whiteL * 0.08f;
                pinkR = pinkR * 0.92f + whiteR * 0.08f;

                float outL = 0f;
                float outR = 0f;

                switch (layer)
                {
                    case AmbientLayerKind.Rain:
                        lpL = lpL * 0.55f + pinkL * 0.45f;
                        lpR = lpR * 0.55f + pinkR * 0.45f;
                        outL = lpL * 0.45f + whiteL * 0.03f;
                        outR = lpR * 0.45f + whiteR * 0.03f;
                        for (int k = 0; k < dropTimes.Length; k++)
                        {
                            float dt = t - dropTimes[k];
                            if (dt >= 0f && dt < 0.14f)
                            {
                                float ping = Mathf.Exp(-dt * 38f) * Mathf.Sin(2f * Mathf.PI * dropFreqs[k] * 1.4f * dt) * 0.06f;
                                if ((k & 1) == 0) outL += ping;
                                else outR += ping;
                            }
                        }
                        break;

                    case AmbientLayerKind.SnowWind:
                        float gust = 0.45f + 0.40f * Mathf.Sin(2f * Mathf.PI * 0.25f * t);
                        lpL = lpL * 0.94f + pinkL * 0.06f;
                        lpR = lpR * 0.94f + pinkR * 0.06f;
                        outL = lpL * gust * 0.85f;
                        outR = lpR * gust * 0.85f;
                        break;

                    case AmbientLayerKind.WindChimes:
                        lpL = lpL * 0.90f + pinkL * 0.10f;
                        lpR = lpR * 0.90f + pinkR * 0.10f;
                        outL = lpL * 0.18f;
                        outR = lpR * 0.18f;
                        for (int k = 0; k < dropTimes.Length; k++)
                        {
                            float dt = t - dropTimes[k];
                            if (dt >= 0f && dt < 1.8f)
                            {
                                float env = Mathf.Exp(-dt * 2.4f) * Mathf.Clamp01(dt * 80f);
                                float f = dropFreqs[k];
                                float bell = Mathf.Sin(2f * Mathf.PI * f * dt) * 0.7f +
                                             Mathf.Sin(2f * Mathf.PI * f * 2.01f * dt) * 0.3f;
                                float pan = (k % 2 == 0) ? 0.35f : 0.65f;
                                outL += bell * env * (1f - pan) * 0.24f;
                                outR += bell * env * pan * 0.24f;
                            }
                        }
                        break;

                    case AmbientLayerKind.NightAmbience:
                    default:
                        lpL = lpL * 0.88f + pinkL * 0.12f;
                        lpR = lpR * 0.88f + pinkR * 0.12f;
                        float pulse = Mathf.Pow(0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 1.5f * t), 6f);
                        float chirp = Mathf.Sin(2f * Mathf.PI * 3400f * t) *
                                      (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 18f * t)) *
                                      pulse * 0.025f;
                        outL = lpL * 0.22f + chirp * 0.7f;
                        outR = lpR * 0.22f + chirp * 1.0f;
                        break;
                }

                stereo[i * 2] = Mathf.Clamp(outL, -0.85f, 0.85f);
                stereo[i * 2 + 1] = Mathf.Clamp(outR, -0.85f, 0.85f);
            }

            ApplyLoopBoundaryCrossfade(stereo, frames, Mathf.RoundToInt(sr * 0.08f));
            var clip = AudioClip.Create($"Ambient_{layer}", frames, 2, sr, stream: false);
            clip.SetData(stereo, 0);
            return clip;
        }

        public static void ApplyLoopBoundaryCrossfade(float[] stereo, int frames, int fadeFrames)
        {
            int count = Math.Min(fadeFrames, frames / 4);
            for (int i = 0; i < count; i++)
            {
                float w = i / (float)Math.Max(1, count);
                int headIdx = i * 2;
                int tailIdx = (frames - count + i) * 2;
                stereo[headIdx] *= w;
                stereo[headIdx + 1] *= w;
                stereo[tailIdx] *= (1f - w);
                stereo[tailIdx + 1] *= (1f - w);
            }
        }
    }
}
