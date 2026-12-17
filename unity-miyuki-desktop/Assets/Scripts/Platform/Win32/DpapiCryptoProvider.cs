using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Windows DPAPI provider implemented purely via Win32 P/Invoke (crypt32.dll & kernel32.dll)
    /// without referencing System.Security.Cryptography.ProtectedData.
    /// </summary>
    public sealed class DpapiCryptoProvider : ICryptoProvider
    {
        private const uint CryptProtectUiForbidden = 0x1u;
        private const byte PlaintextEnvelopeVersion = 0x01;
        private static readonly byte[] MagicHeader = { (byte)'M', (byte)'K', (byte)'D', (byte)'1' };
        private static readonly byte[] AppEntropy = Encoding.UTF8.GetBytes("JoyfulPascal.MiyukiDesktop.DPAPI.v1");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DataBlob
        {
            public uint cbData;
            public IntPtr pbData;
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            string szDataDescr,
            ref DataBlob pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            uint dwFlags,
            out DataBlob pDataOut);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            IntPtr ppszDataDescr,
            ref DataBlob pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            uint dwFlags,
            out DataBlob pDataOut);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);
#endif

        /// <summary>
        /// Encrypts <paramref name="plaintext"/> for the current Windows user account and prefixes MKD1 magic header.
        /// </summary>
        public byte[] Protect(byte[] plaintext)
        {
            if (plaintext == null) throw new ArgumentNullException(nameof(plaintext));

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            DataBlob inputBlob = default;
            DataBlob entropyBlob = default;
            DataBlob outputBlob = default;

            try
            {
                byte[] framed = new byte[1 + plaintext.Length];
                framed[0] = PlaintextEnvelopeVersion;
                if (plaintext.Length > 0)
                {
                    Buffer.BlockCopy(plaintext, 0, framed, 1, plaintext.Length);
                }

                inputBlob = AllocateBlob(framed);
                entropyBlob = AllocateBlob(AppEntropy);

                bool ok = CryptProtectData(
                    ref inputBlob,
                    "JoyfulPascal.MiyukiDesktop",
                    ref entropyBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out outputBlob);

                if (!ok)
                {
                    int win32Error = Marshal.GetLastWin32Error();
                    throw new CryptographicException($"DPAPI CryptProtectData failed (Win32 error 0x{win32Error:X8}).");
                }

                int cipherLen = checked((int)outputBlob.cbData);
                byte[] output = new byte[MagicHeader.Length + cipherLen];
                Buffer.BlockCopy(MagicHeader, 0, output, 0, MagicHeader.Length);
                if (cipherLen > 0)
                {
                    Marshal.Copy(outputBlob.pbData, output, MagicHeader.Length, cipherLen);
                }

                return output;
            }
            finally
            {
                FreeHGlobalBlob(ref inputBlob);
                FreeHGlobalBlob(ref entropyBlob);
                if (outputBlob.pbData != IntPtr.Zero)
                {
                    LocalFree(outputBlob.pbData);
                    outputBlob.pbData = IntPtr.Zero;
                }
            }
#else
            throw new PlatformNotSupportedException("DpapiCryptoProvider is supported on Windows platforms only.");
#endif
        }

        /// <summary>
        /// Validates the MKD1 header and decrypts DPAPI-protected ciphertext for the current Windows user.
        /// Throws <see cref="CryptographicException"/> if malformed or tampered.
        /// </summary>
        public byte[] Unprotect(byte[] protectedPayload)
        {
            if (protectedPayload == null) throw new ArgumentNullException(nameof(protectedPayload));

            if (protectedPayload.Length <= MagicHeader.Length)
            {
                throw new CryptographicException("Protected payload is truncated or missing magic header.");
            }

            for (int i = 0; i < MagicHeader.Length; i++)
            {
                if (protectedPayload[i] != MagicHeader[i])
                {
                    throw new CryptographicException("Protected payload header mismatch.");
                }
            }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            int cipherLen = protectedPayload.Length - MagicHeader.Length;
            byte[] cipherBytes = new byte[cipherLen];
            Buffer.BlockCopy(protectedPayload, MagicHeader.Length, cipherBytes, 0, cipherLen);

            DataBlob inputBlob = default;
            DataBlob entropyBlob = default;
            DataBlob outputBlob = default;

            try
            {
                inputBlob = AllocateBlob(cipherBytes);
                entropyBlob = AllocateBlob(AppEntropy);

                bool ok = CryptUnprotectData(
                    ref inputBlob,
                    IntPtr.Zero,
                    ref entropyBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out outputBlob);

                if (!ok)
                {
                    int win32Error = Marshal.GetLastWin32Error();
                    throw new CryptographicException($"DPAPI CryptUnprotectData failed (Win32 error 0x{win32Error:X8}).");
                }

                int plainLen = checked((int)outputBlob.cbData);
                if (plainLen < 1)
                {
                    throw new CryptographicException("Decrypted payload is missing version envelope.");
                }

                byte[] framed = new byte[plainLen];
                Marshal.Copy(outputBlob.pbData, framed, 0, plainLen);
                if (framed[0] != PlaintextEnvelopeVersion)
                {
                    throw new CryptographicException("Decrypted payload envelope version mismatch.");
                }

                if (plainLen == 1)
                {
                    return Array.Empty<byte>();
                }

                byte[] plaintext = new byte[plainLen - 1];
                Buffer.BlockCopy(framed, 1, plaintext, 0, plaintext.Length);
                return plaintext;
            }
            finally
            {
                FreeHGlobalBlob(ref inputBlob);
                FreeHGlobalBlob(ref entropyBlob);
                if (outputBlob.pbData != IntPtr.Zero)
                {
                    LocalFree(outputBlob.pbData);
                    outputBlob.pbData = IntPtr.Zero;
                }
            }
#else
            throw new PlatformNotSupportedException("DpapiCryptoProvider is supported on Windows platforms only.");
#endif
        }

        private static DataBlob AllocateBlob(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return new DataBlob { cbData = 0u, pbData = IntPtr.Zero };
            }

            IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            return new DataBlob
            {
                cbData = (uint)bytes.Length,
                pbData = ptr
            };
        }

        private static void FreeHGlobalBlob(ref DataBlob blob)
        {
            if (blob.pbData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(blob.pbData);
                blob.pbData = IntPtr.Zero;
                blob.cbData = 0u;
            }
        }
    }
}
