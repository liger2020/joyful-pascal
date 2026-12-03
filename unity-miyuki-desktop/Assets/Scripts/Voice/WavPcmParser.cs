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
    }
}
