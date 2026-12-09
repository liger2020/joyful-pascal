using System;
using System.Text;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Pure C# bounds-checked parser for uncompressed 16-bit PCM RIFF/WAVE audio streams.
    /// </summary>
    public static class WavPcmParser
    {
        public const int MaxWavBytes = 25 * 1024 * 1024;
        public const int MinSampleRate = 8000;
        public const int MaxSampleRate = 96000;
        public const int TargetWhisperSampleRate = 16000;
        private const int MinHeaderBytes = 44;
        private const ushort PcmAudioFormat = 1;
        private const ushort RequiredBitsPerSample = 16;

        /// <summary>
        /// Validates and decodes an uncompressed 16-bit mono/stereo PCM WAV byte array
        /// into interleaved normalized [-1, 1] float samples.
        /// </summary>
        public static bool TryParseWavPcm16(
            byte[] wavBytes,
            out float[] samples,
            out int channels,
            out int sampleRate,
            out string error)
        {
            samples = null;
            channels = 0;
            sampleRate = 0;

            if (wavBytes == null || wavBytes.Length < MinHeaderBytes)
            {
                error = "WAV buffer is null or smaller than minimum 44-byte RIFF header.";
                return false;
            }

            if (wavBytes.Length > MaxWavBytes)
            {
                error = $"WAV buffer exceeds maximum allowed size of {MaxWavBytes} bytes.";
                return false;
            }

            if (!MatchesFourCc(wavBytes, 0, "RIFF") || !MatchesFourCc(wavBytes, 8, "WAVE"))
            {
                error = "Invalid WAV header: expected RIFF/WAVE signature.";
                return false;
            }

            bool hasFmt = false;
            bool hasData = false;
            ushort audioFormat = 0;
            ushort blockAlign = 0;
            ushort bitsPerSample = 0;
            int dataOffset = 0;
            int dataSize = 0;

            int offset = 12;
            while (offset + 8 <= wavBytes.Length)
            {
                string chunkId = Encoding.ASCII.GetString(wavBytes, offset, 4);
                uint chunkSize = ReadUInt32LE(wavBytes, offset + 4);
                int payloadOffset = offset + 8;

                if (chunkSize > (uint)(wavBytes.Length - payloadOffset))
                {
                    error = $"Truncated WAV chunk '{chunkId}'.";
                    return false;
                }

                if (string.Equals(chunkId, "fmt ", StringComparison.Ordinal))
                {
                    if (chunkSize < 16u)
                    {
                        error = "WAV fmt chunk is smaller than 16 bytes.";
                        return false;
                    }

                    audioFormat = ReadUInt16LE(wavBytes, payloadOffset);
                    channels = ReadUInt16LE(wavBytes, payloadOffset + 2);
                    sampleRate = ReadInt32LE(wavBytes, payloadOffset + 4);
                    blockAlign = ReadUInt16LE(wavBytes, payloadOffset + 12);
                    bitsPerSample = ReadUInt16LE(wavBytes, payloadOffset + 14);
                    hasFmt = true;
                }
                else if (string.Equals(chunkId, "data", StringComparison.Ordinal))
                {
                    dataOffset = payloadOffset;
                    dataSize = (int)chunkSize;
                    hasData = true;
                }

                ulong nextOffset = (ulong)payloadOffset + chunkSize + (chunkSize & 1u);
                if (nextOffset >= (ulong)wavBytes.Length || nextOffset > int.MaxValue)
                {
                    break;
                }

                offset = (int)nextOffset;
            }

            if (!hasFmt)
            {
                error = "WAV stream is missing a fmt chunk.";
                return false;
            }

            if (!hasData)
            {
                error = "WAV stream is missing a data chunk.";
                return false;
            }

            if (audioFormat != PcmAudioFormat)
            {
                error = $"Unsupported WAV audioFormat {audioFormat}; only PCM (1) is supported.";
                return false;
            }

            if (bitsPerSample != RequiredBitsPerSample)
            {
                error = $"Unsupported bitsPerSample {bitsPerSample}; only 16-bit PCM is supported.";
                return false;
            }

            if (channels < 1 || channels > 2)
            {
                error = $"Unsupported WAV channel count {channels}; expected 1 or 2.";
                return false;
            }

            if (sampleRate < MinSampleRate || sampleRate > MaxSampleRate)
            {
                error = $"WAV sampleRate {sampleRate} Hz is outside allowed range {MinSampleRate}-{MaxSampleRate} Hz.";
                return false;
            }

            int expectedBlockAlign = channels * 2;
            if (blockAlign != 0 && blockAlign != expectedBlockAlign)
            {
                error = $"Invalid WAV blockAlign {blockAlign}; expected {expectedBlockAlign}.";
                return false;
            }

            if (dataSize < expectedBlockAlign || (dataSize % expectedBlockAlign) != 0)
            {
                error = "WAV data chunk is empty or misaligned for 16-bit PCM frames.";
                return false;
            }

            int sampleCount = dataSize / 2;
            samples = new float[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                int pos = dataOffset + i * 2;
                short pcm = (short)(wavBytes[pos] | (wavBytes[pos + 1] << 8));
                float normalized = pcm / 32768f;
                if (normalized > 1f) normalized = 1f;
                else if (normalized < -1f) normalized = -1f;
                samples[i] = normalized;
            }

            error = string.Empty;
            return true;
        }

        private static bool MatchesFourCc(byte[] bytes, int offset, string fourCc)
        {
            return bytes[offset] == (byte)fourCc[0] &&
                   bytes[offset + 1] == (byte)fourCc[1] &&
                   bytes[offset + 2] == (byte)fourCc[2] &&
                   bytes[offset + 3] == (byte)fourCc[3];
        }

        private static ushort ReadUInt16LE(byte[] bytes, int offset)
        {
            return (ushort)(bytes[offset] | (bytes[offset + 1] << 8));
        }

        private static uint ReadUInt32LE(byte[] bytes, int offset)
        {
            return (uint)(bytes[offset] |
                          (bytes[offset + 1] << 8) |
                          (bytes[offset + 2] << 16) |
                          (bytes[offset + 3] << 24));
        }

        private static int ReadInt32LE(byte[] bytes, int offset)
        {
            return unchecked((int)ReadUInt32LE(bytes, offset));
        }

        /// <summary>
        /// Encodes interleaved [-1, 1] float samples into a 16-bit PCM mono 16 kHz RIFF/WAVE buffer,
        /// downmixing multi-channel input and resampling linearly when needed.
        /// </summary>
        public static byte[] EncodeWavPcm16(float[] samples, int channels, int sampleRate)
        {
            int safeChannels = Math.Clamp(channels <= 0 ? 1 : channels, 1, 8);
            int safeSourceRate = sampleRate <= 0 ? TargetWhisperSampleRate : Math.Clamp(sampleRate, MinSampleRate, MaxSampleRate);

            float[] monoSource;
            if (samples == null || samples.Length == 0)
            {
                monoSource = Array.Empty<float>();
            }
            else if (safeChannels == 1)
            {
                monoSource = new float[samples.Length];
                for (int i = 0; i < samples.Length; i++)
                {
                    float s = samples[i];
                    monoSource[i] = float.IsNaN(s) || float.IsInfinity(s) ? 0f : Math.Clamp(s, -1f, 1f);
                }
            }
            else
            {
                int frameCount = samples.Length / safeChannels;
                monoSource = new float[frameCount];
                for (int f = 0; f < frameCount; f++)
                {
                    float sum = 0f;
                    int baseIdx = f * safeChannels;
                    for (int c = 0; c < safeChannels; c++)
                    {
                        float s = samples[baseIdx + c];
                        if (!float.IsNaN(s) && !float.IsInfinity(s))
                        {
                            sum += s;
                        }
                    }
                    monoSource[f] = Math.Clamp(sum / safeChannels, -1f, 1f);
                }
            }

            float[] resampled;
            if (monoSource.Length == 0)
            {
                resampled = Array.Empty<float>();
            }
            else if (safeSourceRate == TargetWhisperSampleRate)
            {
                resampled = monoSource;
            }
            else
            {
                int outLen = Math.Max(1, (int)Math.Round((double)monoSource.Length * TargetWhisperSampleRate / safeSourceRate));
                resampled = new float[outLen];
                double ratio = (double)safeSourceRate / TargetWhisperSampleRate;
                for (int i = 0; i < outLen; i++)
                {
                    double srcPos = i * ratio;
                    int idx0 = (int)Math.Floor(srcPos);
                    if (idx0 >= monoSource.Length - 1)
                    {
                        resampled[i] = monoSource[monoSource.Length - 1];
                    }
                    else
                    {
                        double frac = srcPos - idx0;
                        float a = monoSource[idx0];
                        float b = monoSource[idx0 + 1];
                        resampled[i] = Math.Clamp((float)(a + (b - a) * frac), -1f, 1f);
                    }
                }
            }

            int dataBytes = resampled.Length * 2;
            byte[] wav = new byte[MinHeaderBytes + dataBytes];

            WriteFourCc(wav, 0, "RIFF");
            WriteUInt32LE(wav, 4, (uint)(36 + dataBytes));
            WriteFourCc(wav, 8, "WAVE");
            WriteFourCc(wav, 12, "fmt ");
            WriteUInt32LE(wav, 16, 16u);
            WriteUInt16LE(wav, 20, PcmAudioFormat);
            WriteUInt16LE(wav, 22, 1);
            WriteUInt32LE(wav, 24, (uint)TargetWhisperSampleRate);
            WriteUInt32LE(wav, 28, (uint)(TargetWhisperSampleRate * 2));
            WriteUInt16LE(wav, 32, 2);
            WriteUInt16LE(wav, 34, RequiredBitsPerSample);
            WriteFourCc(wav, 36, "data");
            WriteUInt32LE(wav, 40, (uint)dataBytes);

            for (int i = 0; i < resampled.Length; i++)
            {
                float s = Math.Clamp(resampled[i], -1f, 1f);
                int scaled = (int)Math.Round(s * 32767f);
                short pcm = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
                int pos = MinHeaderBytes + i * 2;
                wav[pos] = (byte)(pcm & 0xFF);
                wav[pos + 1] = (byte)((pcm >> 8) & 0xFF);
            }

            return wav;
        }

        /// <summary>
        /// Computes root-mean-square energy of a sample slice, safely ignoring NaN/Infinity.
        /// </summary>
        public static float ComputeRms(float[] samples, int startIndex = 0, int count = -1)
        {
            if (samples == null || samples.Length == 0 || startIndex >= samples.Length)
            {
                return 0f;
            }

            int safeStart = Math.Max(0, startIndex);
            int available = samples.Length - safeStart;
            int safeCount = count < 0 ? available : Math.Min(available, count);
            if (safeCount <= 0)
            {
                return 0f;
            }

            double sumSq = 0.0;
            for (int i = 0; i < safeCount; i++)
            {
                float s = samples[safeStart + i];
                if (float.IsNaN(s) || float.IsInfinity(s)) continue;
                double d = s;
                sumSq += d * d;
            }

            return (float)Math.Sqrt(sumSq / safeCount);
        }

        /// <summary>
        /// Pure C# energy-based Voice Activity Detection across fixed-size sample windows.
        /// </summary>
        public static bool HasSpeechActivity(
            float[] samples,
            float rmsThreshold = 0.015f,
            int minActiveWindows = 1,
            int windowSize = 320)
        {
            if (samples == null || samples.Length == 0)
            {
                return false;
            }

            float threshold = float.IsNaN(rmsThreshold) || float.IsInfinity(rmsThreshold)
                ? 0.015f
                : Math.Max(0.0001f, rmsThreshold);
            int win = Math.Max(1, windowSize);
            int required = Math.Max(1, minActiveWindows);

            int active = 0;
            for (int offset = 0; offset < samples.Length; offset += win)
            {
                int len = Math.Min(win, samples.Length - offset);
                if (ComputeRms(samples, offset, len) >= threshold)
                {
                    active++;
                    if (active >= required)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Trims leading and trailing low-energy silence windows while preserving frame alignment and padding.
        /// Returns an empty array if no window exceeds <paramref name="rmsThreshold"/>.
        /// </summary>
        public static float[] TrimSilence(
            float[] samples,
            int channels = 1,
            float rmsThreshold = 0.01f,
            int windowFrames = 320,
            int padWindows = 2)
        {
            if (samples == null || samples.Length == 0)
            {
                return Array.Empty<float>();
            }

            int safeChannels = Math.Max(1, channels);
            int totalFrames = samples.Length / safeChannels;
            if (totalFrames <= 0)
            {
                return Array.Empty<float>();
            }

            int winSamples = Math.Max(1, windowFrames) * safeChannels;
            float threshold = float.IsNaN(rmsThreshold) || float.IsInfinity(rmsThreshold)
                ? 0.01f
                : Math.Max(0.0001f, rmsThreshold);
            int totalAlignedSamples = totalFrames * safeChannels;
            int numWindows = (totalAlignedSamples + winSamples - 1) / winSamples;

            int firstActive = -1;
            int lastActive = -1;
            for (int w = 0; w < numWindows; w++)
            {
                int start = w * winSamples;
                int len = Math.Min(winSamples, totalAlignedSamples - start);
                if (ComputeRms(samples, start, len) >= threshold)
                {
                    if (firstActive < 0) firstActive = w;
                    lastActive = w;
                }
            }

            if (firstActive < 0)
            {
                return Array.Empty<float>();
            }

            int safePad = Math.Max(0, padWindows);
            int startWin = Math.Max(0, firstActive - safePad);
            int endWin = Math.Min(numWindows - 1, lastActive + safePad);

            int copyStart = startWin * winSamples;
            int copyEnd = Math.Min(totalAlignedSamples, (endWin + 1) * winSamples);
            int copyLen = copyEnd - copyStart;
            if (copyLen <= 0)
            {
                return Array.Empty<float>();
            }

            var trimmed = new float[copyLen];
            Array.Copy(samples, copyStart, trimmed, 0, copyLen);
            return trimmed;
        }

        private static void WriteFourCc(byte[] bytes, int offset, string fourCc)
        {
            bytes[offset] = (byte)fourCc[0];
            bytes[offset + 1] = (byte)fourCc[1];
            bytes[offset + 2] = (byte)fourCc[2];
            bytes[offset + 3] = (byte)fourCc[3];
        }

        private static void WriteUInt16LE(byte[] bytes, int offset, ushort value)
        {
            bytes[offset] = (byte)(value & 0xFF);
            bytes[offset + 1] = (byte)((value >> 8) & 0xFF);
        }

        private static void WriteUInt32LE(byte[] bytes, int offset, uint value)
        {
            bytes[offset] = (byte)(value & 0xFF);
            bytes[offset + 1] = (byte)((value >> 8) & 0xFF);
            bytes[offset + 2] = (byte)((value >> 16) & 0xFF);
            bytes[offset + 3] = (byte)((value >> 24) & 0xFF);
        }
    }
}
