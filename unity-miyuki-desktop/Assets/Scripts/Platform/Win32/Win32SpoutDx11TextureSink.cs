using System;
using System.Runtime.InteropServices;
using System.Text;
using JoyfulPascal.Desktop.Creative;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Desktop.Platform.Win32
{
    /// <summary>
    /// Zero-copy Windows Direct3D 11 / Spout2 straight-alpha texture sender isolated strictly under
    /// Assets/Scripts/Platform/Win32/ with zero unsafe code (Marshal + GetDelegateForFunctionPointer)
    /// and System32-only DLL search paths.
    ///
    /// Shares Unity's live RenderTexture GPU resource directly to OBS Studio (obs-spout2-plugin)
    /// via D3D11_RESOURCE_MISC_SHARED + Spout2 shared-memory registry ("SpoutSenderNames",
    /// "ActiveSenderName", 280-byte SharedTextureInfo, and timeout-bounded named mutexes) without any
    /// CPU GPU-readback, ReadPixels, or JPEG/PNG re-encoding.
    /// </summary>
    public sealed class Win32SpoutDx11TextureSink : IVirtualCameraTextureSink
    {
        public const int SharedTextureInfoBytes = 280;
        public const int SenderNameSlotBytes = 256;
        public const int MaxSpoutSenders = 256;
        public const int SpoutSenderNamesMapBytes = SenderNameSlotBytes * MaxSpoutSenders;
        public const uint MutexWaitTimeoutMs = 16u;
        public const uint RegistryMutexTimeoutMs = 100u;
        public const string SpoutSenderNamesMapName = "SpoutSenderNames";
        public const string SpoutSenderNamesMutexName = "SpoutSenderNames_mutex";
        public const string ActiveSenderMapName = "ActiveSenderName";
        public const string ActiveSenderMutexName = "ActiveSenderName_mutex";
        public const string SenderAccessMutexSuffix = "_SpoutAccessMutex";

        public const uint DxgiFormatR8G8B8A8Typeless = 27u;
        public const uint DxgiFormatR8G8B8A8Unorm = 28u;
        public const uint DxgiFormatR8G8B8A8UnormSrgb = 29u;
        public const uint DxgiFormatB8G8R8A8Unorm = 87u;
        public const uint DxgiFormatB8G8R8A8Typeless = 90u;
        public const uint DxgiFormatB8G8R8A8UnormSrgb = 91u;

        private const uint PageReadWrite = 0x04u;
        private const uint FileMapAllAccess = 0x000F001Fu;
        private const uint WaitObject0 = 0x00000000u;
        private const uint WaitAbandoned = 0x00000080u;
        private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);

        // Verified Windows SDK COM Interface IDs
        private static readonly Guid IidIdxgiResource = new Guid("035F3AB4-482E-4E50-B41F-8A7F8BD8960B");
        private static readonly Guid IidId3d11Multithread = new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0");

        // Verified Windows SDK d3d11.h / dxgi.h COM vtable indices
        private const int VtblIUnknownQueryInterface = 0;
        private const int VtblIUnknownRelease = 2;
        private const int VtblDeviceChildGetDevice = 3;
        private const int VtblTexture2DGetDesc = 10;
        private const int VtblDeviceCreateTexture2D = 5;
        private const int VtblDeviceGetImmediateContext = 40;
        private const int VtblDeviceContextCopyResource = 47;
        private const int VtblDeviceContextFlush = 111;
        private const int VtblMultithreadEnter = 3;
        private const int VtblMultithreadLeave = 4;
        private const int VtblMultithreadSetProtected = 5;
        private const int VtblDxgiResourceGetSharedHandle = 8;

        private const uint D3d11UsageDefault = 0u;
        private const uint D3d11BindShaderResource = 0x08u;
        private const uint D3d11BindRenderTarget = 0x20u;
        private const uint D3d11ResourceMiscShared = 0x02u;

        private readonly object _gate = new object();
        private readonly bool _setAsActiveSender;
        private bool _isActive;
        private bool _disposed;
        private string _senderName = string.Empty;
        private string _statusDetail = "Standby";
        private int _width;
        private int _height;
        private uint _sourceDxgiFormat;
        private uint _dxgiFormat;
        private bool _straightAlpha;
        private long _framesSubmitted;

        public Win32SpoutDx11TextureSink(bool setAsActiveSender = true)
        {
            _setAsActiveSender = setAsActiveSender;
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential)]
        private struct DxgiSampleDesc
        {
            public uint Count;
            public uint Quality;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3d11Texture2DDesc
        {
            public uint Width;
            public uint Height;
            public uint MipLevels;
            public uint ArraySize;
            public uint Format;
            public DxgiSampleDesc SampleDesc;
            public uint Usage;
            public uint BindFlags;
            public uint CpuAccessFlags;
            public uint MiscFlags;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryInterfaceDelegate(IntPtr self, ref Guid riid, out IntPtr ppvObject);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint ReleaseDelegate(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void GetDeviceDelegate(IntPtr self, out IntPtr ppDevice);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void GetTexture2DDescDelegate(IntPtr self, out D3d11Texture2DDesc pDesc);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTexture2DDelegate(IntPtr self, ref D3d11Texture2DDesc pDesc, IntPtr pInitialData, out IntPtr ppTexture2D);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void GetImmediateContextDelegate(IntPtr self, out IntPtr ppImmediateContext);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void CopyResourceDelegate(IntPtr self, IntPtr pDstResource, IntPtr pSrcResource);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void FlushDelegate(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void MultithreadVoidDelegate(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MultithreadSetProtectedDelegate(IntPtr self, int bMtProtect);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetSharedHandleDelegate(IntPtr self, out IntPtr pSharedHandle);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileMappingW(
            IntPtr hFile,
            IntPtr lpFileMappingAttributes,
            uint flProtect,
            uint dwMaximumSizeHigh,
            uint dwMaximumSizeLow,
            string lpName);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(
            IntPtr hFileMappingObject,
            uint dwDesiredAccess,
            uint dwFileOffsetHigh,
            uint dwFileOffsetLow,
            UIntPtr dwNumberOfBytesToMap);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateMutexW(IntPtr lpMutexAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInitialOwner, string lpName);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReleaseMutex(IntPtr hMutex);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();

        private IntPtr _d3dDevice;
        private IntPtr _d3dContext;
        private IntPtr _d3dMultithread;
        private IntPtr _sharedTexture;
        private IntPtr _sharedHandle;
        private IntPtr _senderInfoMapHandle;
        private IntPtr _senderInfoView;
        private IntPtr _senderAccessMutex;
        private bool _registeredInGlobalNames;

        // Cached COM delegates (zero per-frame Marshal.GetDelegateForFunctionPointer allocations)
        private CopyResourceDelegate _copyResourceFn;
        private FlushDelegate _flushFn;
        private MultithreadVoidDelegate _mtEnterFn;
        private MultithreadVoidDelegate _mtLeaveFn;
#endif

        public string SinkId => "Win32Spout2Dx11ZeroCopy";

        public bool IsAvailableOnPlatform
        {
            get
            {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                return SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11;
#else
                return false;
#endif
            }
        }

        public bool IsActive => _isActive;
        public string ActiveSenderName => _senderName;
        public string StatusDetail => _statusDetail;
        public long FramesSubmitted => _framesSubmitted;

        public bool Start(string senderName, int width, int height, bool straightAlpha)
        {
            lock (_gate)
            {
                if (_disposed) return false;
                ReleaseNativeResourcesLocked();

                _senderName = SanitizeSenderName(senderName);
                _width = Math.Clamp(width, 16, 3840);
                _height = Math.Clamp(height, 16, 2160);
                _straightAlpha = straightAlpha;
                _framesSubmitted = 0;

                if (!IsAvailableOnPlatform)
                {
                    _isActive = false;
                    _statusDetail = $"Spout2 DX11 unavailable on {SystemInfo.graphicsDeviceType}";
                    return false;
                }

                _isActive = true;
                _statusDetail = $"Spout2 DX11 Ready ({_senderName}, {_width}x{_height}{(straightAlpha ? ", Straight-Alpha" : string.Empty)})";
                return true;
            }
        }

        public bool PublishTexture(IntPtr nativeTexturePtr, int width, int height, bool straightAlpha)
        {
            lock (_gate)
            {
                if (_disposed || !_isActive || nativeTexturePtr == IntPtr.Zero) return false;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                {
                    _statusDetail = "Spout2 requires Direct3D11";
                    return false;
                }

                try
                {
                    if (!EnsureSharedTextureForSourceLocked(nativeTexturePtr, straightAlpha))
                    {
                        return false;
                    }

                    // Never write unlocked to the shared texture if OBS holds the access mutex
                    if (!AcquireMutexWithTimeout(_senderAccessMutex, MutexWaitTimeoutMs))
                    {
                        return true;
                    }

                    bool mtEntered = false;
                    try
                    {
                        if (_mtEnterFn != null)
                        {
                            _mtEnterFn(_d3dMultithread);
                            mtEntered = true;
                        }

                        _copyResourceFn(_d3dContext, _sharedTexture, nativeTexturePtr);
                        _flushFn(_d3dContext);
                    }
                    finally
                    {
                        if (mtEntered && _mtLeaveFn != null)
                        {
                            _mtLeaveFn(_d3dMultithread);
                        }
                        ReleaseMutex(_senderAccessMutex);
                    }

                    _framesSubmitted++;
                    return true;
                }
                catch (Exception ex) when (ex is ExternalException || ex is InvalidOperationException)
                {
                    _statusDetail = $"Spout2 DX11 fallback: {ex.Message}";
                    ReleaseNativeResourcesLocked();
                    _isActive = false;
                    return false;
                }
#else
                return false;
#endif
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                _isActive = false;
                ReleaseNativeResourcesLocked();
                _statusDetail = "Spout2 Stopped";
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _isActive = false;
                ReleaseNativeResourcesLocked();
            }
        }

        /// <summary>
        /// Normalizes Unity's Linear-space DXGI typeless / sRGB texture formats into Spout2-compatible
        /// UNORM formats within the exact same D3D11 typeless CopyResource group so OBS Spout2
        /// CreateShaderResourceView never fails with E_INVALIDARG.
        /// </summary>
        public static uint NormalizeDxgiFormatForSpout(uint sourceFormat)
        {
            switch (sourceFormat)
            {
                case 0u:
                case DxgiFormatR8G8B8A8Typeless:
                case DxgiFormatR8G8B8A8UnormSrgb:
                    return DxgiFormatR8G8B8A8Unorm;
                case DxgiFormatB8G8R8A8Typeless:
                case DxgiFormatB8G8R8A8UnormSrgb:
                    return DxgiFormatB8G8R8A8Unorm;
                default:
                    return sourceFormat;
            }
        }

        /// <summary>
        /// Sanitizes a Spout2 sender name to safe ASCII characters (max 255 chars, no path separators).
        /// </summary>
        public static string SanitizeSenderName(string rawName)
        {
            string fallback = "MiyukiCompanion_Primary";
            if (string.IsNullOrWhiteSpace(rawName)) return fallback;
            var sb = new StringBuilder(Math.Min(rawName.Length, SenderNameSlotBytes - 1));
            for (int i = 0; i < rawName.Length && sb.Length < SenderNameSlotBytes - 1; i++)
            {
                char c = rawName[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ||
                    c == '_' || c == '-' || c == ' ')
                {
                    sb.Append(c);
                }
            }
            string clean = sb.ToString().Trim();
            return string.IsNullOrEmpty(clean) ? fallback : clean;
        }

        /// <summary>
        /// Builds the exact 280-byte Spout2 SharedTextureInfo memory-mapped binary payload.
        /// </summary>
        public static byte[] BuildSharedTextureInfoBytes(
            uint shareHandleLow32,
            uint width,
            uint height,
            uint dxgiFormat,
            uint usage,
            string description,
            uint partnerId)
        {
            var buf = new byte[SharedTextureInfoBytes];
            WriteUInt32LE(buf, 0, shareHandleLow32);
            WriteUInt32LE(buf, 4, width);
            WriteUInt32LE(buf, 8, height);
            WriteUInt32LE(buf, 12, dxgiFormat);
            WriteUInt32LE(buf, 16, usage);
            if (!string.IsNullOrEmpty(description))
            {
                byte[] ascii = Encoding.ASCII.GetBytes(description);
                int copyLen = Math.Min(ascii.Length, 255);
                Buffer.BlockCopy(ascii, 0, buf, 20, copyLen);
            }
            WriteUInt32LE(buf, 276, partnerId);
            return buf;
        }

        public static bool TryParseSharedTextureInfoBytes(
            byte[] buf,
            out uint shareHandleLow32,
            out uint width,
            out uint height,
            out uint dxgiFormat,
            out uint usage,
            out string description,
            out uint partnerId)
        {
            shareHandleLow32 = width = height = dxgiFormat = usage = partnerId = 0;
            description = string.Empty;
            if (buf == null || buf.Length < SharedTextureInfoBytes) return false;
            shareHandleLow32 = ReadUInt32LE(buf, 0);
            width = ReadUInt32LE(buf, 4);
            height = ReadUInt32LE(buf, 8);
            dxgiFormat = ReadUInt32LE(buf, 12);
            usage = ReadUInt32LE(buf, 16);
            int nulIdx = Array.IndexOf(buf, (byte)0, 20, 256);
            int strLen = nulIdx >= 20 ? (nulIdx - 20) : 256;
            description = strLen > 0 ? Encoding.ASCII.GetString(buf, 20, strLen) : string.Empty;
            partnerId = ReadUInt32LE(buf, 276);
            return true;
        }

        public static bool InsertSenderNameIntoRegistryBuffer(byte[] registryBuffer, string senderName)
        {
            if (registryBuffer == null || registryBuffer.Length < SpoutSenderNamesMapBytes) return false;
            string clean = SanitizeSenderName(senderName);
            byte[] nameBytes = Encoding.ASCII.GetBytes(clean);
            int copyLen = Math.Min(nameBytes.Length, SenderNameSlotBytes - 1);

            int firstEmptySlot = -1;
            for (int slot = 0; slot < MaxSpoutSenders; slot++)
            {
                int offset = slot * SenderNameSlotBytes;
                if (registryBuffer[offset] == 0)
                {
                    if (firstEmptySlot < 0) firstEmptySlot = slot;
                    continue;
                }
                int nul = Array.IndexOf(registryBuffer, (byte)0, offset, SenderNameSlotBytes);
                int len = nul >= offset ? (nul - offset) : SenderNameSlotBytes;
                if (len == copyLen && string.Equals(Encoding.ASCII.GetString(registryBuffer, offset, len), clean, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            if (firstEmptySlot < 0) return false;
            int writeOff = firstEmptySlot * SenderNameSlotBytes;
            Array.Clear(registryBuffer, writeOff, SenderNameSlotBytes);
            Buffer.BlockCopy(nameBytes, 0, registryBuffer, writeOff, copyLen);
            return true;
        }

        public static bool RemoveSenderNameFromRegistryBuffer(byte[] registryBuffer, string senderName)
        {
            if (registryBuffer == null || registryBuffer.Length < SpoutSenderNamesMapBytes || string.IsNullOrWhiteSpace(senderName))
            {
                return false;
            }
            string clean = SanitizeSenderName(senderName);
            bool removed = false;
            for (int slot = 0; slot < MaxSpoutSenders; slot++)
            {
                int offset = slot * SenderNameSlotBytes;
                if (registryBuffer[offset] == 0) continue;
                int nul = Array.IndexOf(registryBuffer, (byte)0, offset, SenderNameSlotBytes);
                int len = nul >= offset ? (nul - offset) : SenderNameSlotBytes;
                if (len == clean.Length && string.Equals(Encoding.ASCII.GetString(registryBuffer, offset, len), clean, StringComparison.Ordinal))
                {
                    Array.Clear(registryBuffer, offset, SenderNameSlotBytes);
                    removed = true;
                }
            }
            return removed;
        }

        public static string FindFirstSenderNameInRegistryBuffer(byte[] registryBuffer)
        {
            if (registryBuffer == null || registryBuffer.Length < SpoutSenderNamesMapBytes) return string.Empty;
            for (int slot = 0; slot < MaxSpoutSenders; slot++)
            {
                int offset = slot * SenderNameSlotBytes;
                if (registryBuffer[offset] == 0) continue;
                int nul = Array.IndexOf(registryBuffer, (byte)0, offset, SenderNameSlotBytes);
                int len = nul >= offset ? (nul - offset) : SenderNameSlotBytes;
                if (len > 0) return Encoding.ASCII.GetString(registryBuffer, offset, len);
            }
            return string.Empty;
        }

        private static void WriteUInt32LE(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)(val & 0xFFu);
            buf[offset + 1] = (byte)((val >> 8) & 0xFFu);
            buf[offset + 2] = (byte)((val >> 16) & 0xFFu);
            buf[offset + 3] = (byte)((val >> 24) & 0xFFu);
        }

        private static uint ReadUInt32LE(byte[] buf, int offset)
        {
            return buf[offset]
                | ((uint)buf[offset + 1] << 8)
                | ((uint)buf[offset + 2] << 16)
                | ((uint)buf[offset + 3] << 24);
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        private bool EnsureSharedTextureForSourceLocked(IntPtr srcTexPtr, bool straightAlpha)
        {
            var getDesc = GetVtableDelegate<GetTexture2DDescDelegate>(srcTexPtr, VtblTexture2DGetDesc);
            getDesc(srcTexPtr, out D3d11Texture2DDesc srcDesc);
            if (srcDesc.Width == 0 || srcDesc.Height == 0)
            {
                _statusDetail = "Spout2 source RenderTexture has empty dimensions";
                return false;
            }
            if (srcDesc.SampleDesc.Count > 1u)
            {
                _statusDetail = "Spout2 requires non-MSAA RenderTexture (SampleDesc.Count == 1)";
                return false;
            }

            if (_sharedTexture != IntPtr.Zero &&
                _width == (int)srcDesc.Width &&
                _height == (int)srcDesc.Height &&
                _sourceDxgiFormat == srcDesc.Format)
            {
                if (_straightAlpha != straightAlpha && _senderInfoView != IntPtr.Zero)
                {
                    _straightAlpha = straightAlpha;
                    WriteSenderInfoMetadataLocked(straightAlpha);
                }
                return true;
            }

            ReleaseNativeResourcesLocked();

            var getDevice = GetVtableDelegate<GetDeviceDelegate>(srcTexPtr, VtblDeviceChildGetDevice);
            getDevice(srcTexPtr, out _d3dDevice);
            if (_d3dDevice == IntPtr.Zero)
            {
                _statusDetail = "Failed to query ID3D11Device from RenderTexture";
                return false;
            }

            var getCtx = GetVtableDelegate<GetImmediateContextDelegate>(_d3dDevice, VtblDeviceGetImmediateContext);
            getCtx(_d3dDevice, out _d3dContext);
            if (_d3dContext == IntPtr.Zero)
            {
                ReleaseNativeResourcesLocked();
                _statusDetail = "Failed to query ID3D11DeviceContext";
                return false;
            }

            // Query ID3D11Multithread on the immediate ID3D11DeviceContext first (canonical D3D11 spec),
            // falling back to ID3D11Device. Fail cleanly if multithread locking is unavailable so we never
            // race Unity's native render thread.
            Guid mtGuid = IidId3d11Multithread;
            IntPtr mtPtr = IntPtr.Zero;
            var qiCtx = GetVtableDelegate<QueryInterfaceDelegate>(_d3dContext, VtblIUnknownQueryInterface);
            if (qiCtx(_d3dContext, ref mtGuid, out mtPtr) < 0 || mtPtr == IntPtr.Zero)
            {
                Guid mtGuid2 = IidId3d11Multithread;
                var qiDev = GetVtableDelegate<QueryInterfaceDelegate>(_d3dDevice, VtblIUnknownQueryInterface);
                qiDev(_d3dDevice, ref mtGuid2, out mtPtr);
            }
            if (mtPtr == IntPtr.Zero)
            {
                ReleaseNativeResourcesLocked();
                _statusDetail = "ID3D11Multithread unavailable; using Loopback fallback";
                return false;
            }
            _d3dMultithread = mtPtr;
            var setProtected = GetVtableDelegate<MultithreadSetProtectedDelegate>(_d3dMultithread, VtblMultithreadSetProtected);
            setProtected(_d3dMultithread, 1);

            uint targetFormat = NormalizeDxgiFormatForSpout(srcDesc.Format);
            var sharedDesc = new D3d11Texture2DDesc
            {
                Width = srcDesc.Width,
                Height = srcDesc.Height,
                MipLevels = 1u,
                ArraySize = 1u,
                Format = targetFormat,
                SampleDesc = new DxgiSampleDesc { Count = 1u, Quality = 0u },
                Usage = D3d11UsageDefault,
                BindFlags = D3d11BindShaderResource | D3d11BindRenderTarget,
                CpuAccessFlags = 0u,
                MiscFlags = D3d11ResourceMiscShared
            };

            var createTex = GetVtableDelegate<CreateTexture2DDelegate>(_d3dDevice, VtblDeviceCreateTexture2D);
            int hrTex = createTex(_d3dDevice, ref sharedDesc, IntPtr.Zero, out _sharedTexture);
            if (hrTex < 0 || _sharedTexture == IntPtr.Zero)
            {
                ReleaseNativeResourcesLocked();
                _statusDetail = $"CreateTexture2D(MISC_SHARED) failed (0x{hrTex:X8})";
                return false;
            }

            Guid dxgiGuid = IidIdxgiResource;
            var qiTex = GetVtableDelegate<QueryInterfaceDelegate>(_sharedTexture, VtblIUnknownQueryInterface);
            int hrQi = qiTex(_sharedTexture, ref dxgiGuid, out IntPtr dxgiResPtr);
            if (hrQi < 0 || dxgiResPtr == IntPtr.Zero)
            {
                ReleaseNativeResourcesLocked();
                _statusDetail = $"QueryInterface(IDXGIResource) failed (0x{hrQi:X8})";
                return false;
            }
            try
            {
                var getHandle = GetVtableDelegate<GetSharedHandleDelegate>(dxgiResPtr, VtblDxgiResourceGetSharedHandle);
                int hrHandle = getHandle(dxgiResPtr, out _sharedHandle);
                if (hrHandle < 0 || _sharedHandle == IntPtr.Zero)
                {
                    ReleaseNativeResourcesLocked();
                    _statusDetail = $"IDXGIResource::GetSharedHandle failed (0x{hrHandle:X8})";
                    return false;
                }
            }
            finally
            {
                ReleaseCom(dxgiResPtr);
            }

            _senderAccessMutex = CreateMutexW(IntPtr.Zero, false, _senderName + SenderAccessMutexSuffix);
            if (_senderAccessMutex == IntPtr.Zero)
            {
                ReleaseNativeResourcesLocked();
                _statusDetail = "Spout2 CreateMutexW failed";
                return false;
            }

            _senderInfoMapHandle = CreateFileMappingW(InvalidHandleValue, IntPtr.Zero, PageReadWrite, 0u, (uint)SharedTextureInfoBytes, _senderName);
            if (_senderInfoMapHandle == IntPtr.Zero)
            {
                ReleaseNativeResourcesLocked();
                _statusDetail = "Spout2 CreateFileMappingW failed";
                return false;
            }
            _senderInfoView = MapViewOfFile(_senderInfoMapHandle, FileMapAllAccess, 0u, 0u, (UIntPtr)SharedTextureInfoBytes);
            if (_senderInfoView == IntPtr.Zero)
            {
                ReleaseNativeResourcesLocked();
                _statusDetail = "Spout2 MapViewOfFile failed";
                return false;
            }

            _width = (int)srcDesc.Width;
            _height = (int)srcDesc.Height;
            _sourceDxgiFormat = srcDesc.Format;
            _dxgiFormat = targetFormat;
            _straightAlpha = straightAlpha;

            // Cache hot-path COM delegates once per texture allocation
            _copyResourceFn = GetVtableDelegate<CopyResourceDelegate>(_d3dContext, VtblDeviceContextCopyResource);
            _flushFn = GetVtableDelegate<FlushDelegate>(_d3dContext, VtblDeviceContextFlush);
            _mtEnterFn = GetVtableDelegate<MultithreadVoidDelegate>(_d3dMultithread, VtblMultithreadEnter);
            _mtLeaveFn = GetVtableDelegate<MultithreadVoidDelegate>(_d3dMultithread, VtblMultithreadLeave);

            WriteSenderInfoMetadataLocked(straightAlpha);
            UpdateGlobalSpoutSenderRegistry(_senderName, register: true, setAsActiveSender: _setAsActiveSender);
            _registeredInGlobalNames = true;
            return true;
        }

        private void WriteSenderInfoMetadataLocked(bool straightAlpha)
        {
            uint handleLow32 = unchecked((uint)_sharedHandle.ToInt64());
            string desc = straightAlpha ? "Shiba Miyuki Spout2 Straight-Alpha" : "Shiba Miyuki Spout2 Studio";
            byte[] infoBytes = BuildSharedTextureInfoBytes(handleLow32, (uint)_width, (uint)_height, _dxgiFormat, 0u, desc, GetCurrentProcessId());
            Marshal.Copy(infoBytes, 0, _senderInfoView, SharedTextureInfoBytes);
            _statusDetail = $"Spout2 DX11 Live • {_senderName} ({_width}x{_height}{(straightAlpha ? " Straight-Alpha" : string.Empty)})";
        }

        private static void UpdateGlobalSpoutSenderRegistry(string senderName, bool register, bool setAsActiveSender)
        {
            IntPtr mutex = CreateMutexW(IntPtr.Zero, false, SpoutSenderNamesMutexName);
            if (mutex == IntPtr.Zero) return;
            bool acquired = AcquireMutexWithTimeout(mutex, RegistryMutexTimeoutMs);
            if (!acquired)
            {
                CloseHandle(mutex);
                return;
            }

            IntPtr mapHandle = IntPtr.Zero;
            IntPtr viewPtr = IntPtr.Zero;
            string remainingFirstSender = string.Empty;
            try
            {
                mapHandle = CreateFileMappingW(InvalidHandleValue, IntPtr.Zero, PageReadWrite, 0u, (uint)SpoutSenderNamesMapBytes, SpoutSenderNamesMapName);
                if (mapHandle != IntPtr.Zero)
                {
                    viewPtr = MapViewOfFile(mapHandle, FileMapAllAccess, 0u, 0u, (UIntPtr)SpoutSenderNamesMapBytes);
                    if (viewPtr != IntPtr.Zero)
                    {
                        var buf = new byte[SpoutSenderNamesMapBytes];
                        Marshal.Copy(viewPtr, buf, 0, buf.Length);
                        bool changed = register
                            ? InsertSenderNameIntoRegistryBuffer(buf, senderName)
                            : RemoveSenderNameFromRegistryBuffer(buf, senderName);
                        if (changed)
                        {
                            Marshal.Copy(buf, 0, viewPtr, buf.Length);
                        }
                        if (!register)
                        {
                            remainingFirstSender = FindFirstSenderNameInRegistryBuffer(buf);
                        }
                    }
                }

                if (register && setAsActiveSender)
                {
                    WriteActiveSenderName(senderName, onlyIfCurrentMatches: null);
                }
                else if (!register)
                {
                    WriteActiveSenderName(remainingFirstSender, onlyIfCurrentMatches: senderName);
                }
            }
            finally
            {
                if (viewPtr != IntPtr.Zero) UnmapViewOfFile(viewPtr);
                if (mapHandle != IntPtr.Zero) CloseHandle(mapHandle);
                ReleaseMutex(mutex);
                CloseHandle(mutex);
            }
        }

        private static void WriteActiveSenderName(string newActiveSender, string onlyIfCurrentMatches)
        {
            IntPtr mutex = CreateMutexW(IntPtr.Zero, false, ActiveSenderMutexName);
            if (mutex == IntPtr.Zero) return;
            if (!AcquireMutexWithTimeout(mutex, RegistryMutexTimeoutMs))
            {
                CloseHandle(mutex);
                return;
            }

            IntPtr mapHandle = IntPtr.Zero;
            IntPtr viewPtr = IntPtr.Zero;
            try
            {
                mapHandle = CreateFileMappingW(InvalidHandleValue, IntPtr.Zero, PageReadWrite, 0u, (uint)SenderNameSlotBytes, ActiveSenderMapName);
                if (mapHandle == IntPtr.Zero) return;
                viewPtr = MapViewOfFile(mapHandle, FileMapAllAccess, 0u, 0u, (UIntPtr)SenderNameSlotBytes);
                if (viewPtr == IntPtr.Zero) return;

                if (!string.IsNullOrEmpty(onlyIfCurrentMatches))
                {
                    var currentBuf = new byte[SenderNameSlotBytes];
                    Marshal.Copy(viewPtr, currentBuf, 0, currentBuf.Length);
                    int nul = Array.IndexOf(currentBuf, (byte)0);
                    int len = nul >= 0 ? nul : currentBuf.Length;
                    string currentName = len > 0 ? Encoding.ASCII.GetString(currentBuf, 0, len) : string.Empty;
                    if (!string.Equals(currentName, SanitizeSenderName(onlyIfCurrentMatches), StringComparison.Ordinal))
                    {
                        return;
                    }
                }

                var slot = new byte[SenderNameSlotBytes];
                if (!string.IsNullOrWhiteSpace(newActiveSender))
                {
                    byte[] ascii = Encoding.ASCII.GetBytes(SanitizeSenderName(newActiveSender));
                    Buffer.BlockCopy(ascii, 0, slot, 0, Math.Min(ascii.Length, SenderNameSlotBytes - 1));
                }
                Marshal.Copy(slot, 0, viewPtr, slot.Length);
            }
            finally
            {
                if (viewPtr != IntPtr.Zero) UnmapViewOfFile(viewPtr);
                if (mapHandle != IntPtr.Zero) CloseHandle(mapHandle);
                ReleaseMutex(mutex);
                CloseHandle(mutex);
            }
        }

        private static bool AcquireMutexWithTimeout(IntPtr mutexHandle, uint timeoutMs)
        {
            if (mutexHandle == IntPtr.Zero) return false;
            uint res = WaitForSingleObject(mutexHandle, timeoutMs);
            return res == WaitObject0 || res == WaitAbandoned;
        }

        private static TDelegate GetVtableDelegate<TDelegate>(IntPtr comObject, int vtableIndex) where TDelegate : Delegate
        {
            IntPtr vtablePtr = Marshal.ReadIntPtr(comObject);
            IntPtr fnPtr = Marshal.ReadIntPtr(vtablePtr, vtableIndex * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer<TDelegate>(fnPtr);
        }

        private static void ReleaseCom(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero) return;
            try
            {
                var rel = GetVtableDelegate<ReleaseDelegate>(ptr, VtblIUnknownRelease);
                rel(ptr);
            }
            catch (Exception)
            {
                // Best-effort COM release during teardown
            }
        }
#endif

        private void ReleaseNativeResourcesLocked()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            _copyResourceFn = null;
            _flushFn = null;
            _mtEnterFn = null;
            _mtLeaveFn = null;
            if (_registeredInGlobalNames && !string.IsNullOrEmpty(_senderName))
            {
                UpdateGlobalSpoutSenderRegistry(_senderName, register: false, setAsActiveSender: _setAsActiveSender);
                _registeredInGlobalNames = false;
            }
            if (_senderInfoView != IntPtr.Zero)
            {
                UnmapViewOfFile(_senderInfoView);
                _senderInfoView = IntPtr.Zero;
            }
            if (_senderInfoMapHandle != IntPtr.Zero)
            {
                CloseHandle(_senderInfoMapHandle);
                _senderInfoMapHandle = IntPtr.Zero;
            }
            if (_senderAccessMutex != IntPtr.Zero)
            {
                CloseHandle(_senderAccessMutex);
                _senderAccessMutex = IntPtr.Zero;
            }
            _sharedHandle = IntPtr.Zero;
            if (_sharedTexture != IntPtr.Zero) { ReleaseCom(_sharedTexture); _sharedTexture = IntPtr.Zero; }
            if (_d3dMultithread != IntPtr.Zero) { ReleaseCom(_d3dMultithread); _d3dMultithread = IntPtr.Zero; }
            if (_d3dContext != IntPtr.Zero) { ReleaseCom(_d3dContext); _d3dContext = IntPtr.Zero; }
            if (_d3dDevice != IntPtr.Zero) { ReleaseCom(_d3dDevice); _d3dDevice = IntPtr.Zero; }
#endif
            _sourceDxgiFormat = 0u;
            _dxgiFormat = 0u;
        }
    }
}
