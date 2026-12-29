using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UniJSON;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Pure managed C# parser (zero unsafe code) for Khronos KHR_gaussian_splatting and
    /// KHR_gaussian_splatting_compression_spz_2 glTF 2.0 (.glb / self-contained .gltf) assets.
    /// Enforces strict ModularGlbValidator security checks (zero external URIs, 64 MiB cap,
    /// overflow-safe bufferView/accessor bounds) and extracts optional opaque foreground occluder bounds.
    /// </summary>
    public static class GaussianSplatGltfParser
    {
        public const string ExtGaussianSplatting = "KHR_gaussian_splatting";
        public const string ExtSpz2Compression = "KHR_gaussian_splatting_compression_spz_2";
        private const int MaxJsonBytes = 8 * 1024 * 1024;
        private const int MaxForegroundOccluders = 64;

        private const int CompByte = 5120;
        private const int CompUByte = 5121;
        private const int CompShort = 5122;
        private const int CompUShort = 5123;
        private const int CompUInt = 5125;
        private const int CompFloat = 5126;

        private readonly struct BufferSlice
        {
            public readonly byte[] Array;
            public readonly int Offset;
            public readonly int Length;

            public BufferSlice(byte[] array, int offset, int length)
            {
                Array = array;
                Offset = offset;
                Length = length;
            }
        }

        private readonly struct AccessorView
        {
            public readonly byte[] Buffer;
            public readonly int BaseOffset;
            public readonly int ByteStride;
            public readonly int ComponentType;
            public readonly int ComponentCount;
            public readonly int Count;
            public readonly bool Normalized;

            public AccessorView(
                byte[] buffer,
                int baseOffset,
                int byteStride,
                int componentType,
                int componentCount,
                int count,
                bool normalized)
            {
                Buffer = buffer;
                BaseOffset = baseOffset;
                ByteStride = byteStride;
                ComponentType = componentType;
                ComponentCount = componentCount;
                Count = count;
                Normalized = normalized;
            }
        }

        public static bool TryValidateGlbSplatFile(string path, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(path) || PathSecurityHelper.IsUncOrDevicePath(path))
            {
                error = "Invalid or UNC KHR_gaussian_splatting file path.";
                return false;
            }
            if (!File.Exists(path) || PathSecurityHelper.HasReparsePointInPath(path))
            {
                error = "Missing or reparse-point KHR_gaussian_splatting file.";
                return false;
            }
            var info = new FileInfo(path);
            if (info.Length < ModularGlbValidator.GlbHeaderBytes + ModularGlbValidator.ChunkHeaderBytes ||
                info.Length > GaussianSplatParser.MaxFileBytes)
            {
                error = $"KHR_gaussian_splatting file size ({info.Length}) out of allowed bounds.";
                return false;
            }
            byte[] bytes = File.ReadAllBytes(path);
            return TryValidateGlbSplatBytes(bytes, out error);
        }

        public static bool TryValidateGlbSplatBytes(byte[] bytes, out string error)
        {
            return TryParseGlbBytes(bytes, out _, out error, "glb", GaussianSplatParser.MaxSplatCount);
        }

        public static bool TryParseGlbBytes(
            byte[] bytes,
            out GaussianSplatAsset asset,
            out string error,
            string sourceName = "glb",
            int maxSplatCount = GaussianSplatParser.MaxSplatCount)
        {
            asset = null;
            error = string.Empty;

            ModularGlbValidationResult val = ModularGlbValidator.ValidateBytes(
                bytes,
                GaussianSplatParser.MaxFileBytes,
                "KHR_gaussian_splatting GLB");
            if (!val.IsValid)
            {
                error = val.ErrorMessage;
                return false;
            }

            if (!TryExtractGlbChunks(bytes, out string jsonText, out BufferSlice binSlice, out error))
            {
                return false;
            }

            return TryParseGltfDocument(jsonText, binSlice, out asset, out error, sourceName, maxSplatCount);
        }

        public static bool TryParseGltfJsonBytes(
            byte[] jsonBytes,
            out GaussianSplatAsset asset,
            out string error,
            string sourceName = "gltf",
            int maxSplatCount = GaussianSplatParser.MaxSplatCount)
        {
            asset = null;
            error = string.Empty;

            if (jsonBytes == null || jsonBytes.Length == 0 || jsonBytes.Length > GaussianSplatParser.MaxFileBytes)
            {
                error = ".gltf payload is empty or exceeds 64 MiB limit.";
                return false;
            }

            string jsonText;
            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                jsonText = strictUtf8.GetString(jsonBytes).TrimEnd('\0', ' ', '\t', '\r', '\n');
            }
            catch (DecoderFallbackException)
            {
                error = ".gltf JSON contains malformed UTF-8 sequences.";
                return false;
            }

            return TryParseGltfDocument(jsonText, default, out asset, out error, sourceName, maxSplatCount);
        }

        private static bool TryExtractGlbChunks(
            byte[] bytes,
            out string jsonText,
            out BufferSlice binSlice,
            out string error)
        {
            jsonText = string.Empty;
            binSlice = default;
            error = string.Empty;

            uint declaredLen = ReadUInt32LE(bytes, 8);
            int offset = ModularGlbValidator.GlbHeaderBytes;
            bool sawJson = false;
            bool sawBin = false;

            while (offset < (int)declaredLen)
            {
                if (offset + ModularGlbValidator.ChunkHeaderBytes > (int)declaredLen)
                {
                    error = "GLB chunk header truncated.";
                    return false;
                }
                uint chunkLen = ReadUInt32LE(bytes, offset);
                uint chunkType = ReadUInt32LE(bytes, offset + 4);
                offset += ModularGlbValidator.ChunkHeaderBytes;
                if (chunkLen > (uint)((int)declaredLen - offset))
                {
                    error = "GLB chunk extends past declared length.";
                    return false;
                }

                if (chunkType == ModularGlbValidator.ChunkTypeJson)
                {
                    if (chunkLen > MaxJsonBytes)
                    {
                        error = $"GLB JSON chunk ({chunkLen} B) exceeds {MaxJsonBytes} byte safety limit.";
                        return false;
                    }
                    jsonText = Encoding.UTF8.GetString(bytes, offset, (int)chunkLen).TrimEnd('\0', ' ', '\t', '\r', '\n');
                    sawJson = true;
                }
                else if (chunkType == ModularGlbValidator.ChunkTypeBin && !sawBin)
                {
                    binSlice = new BufferSlice(bytes, offset, (int)chunkLen);
                    sawBin = true;
                }

                offset += (int)chunkLen;
            }

            if (!sawJson)
            {
                error = "GLB missing JSON chunk.";
                return false;
            }
            return true;
        }

        private static bool TryParseGltfDocument(
            string jsonText,
            BufferSlice binSlice,
            out GaussianSplatAsset asset,
            out string error,
            string sourceName,
            int maxSplatCount)
        {
            asset = null;
            error = string.Empty;

            if (!ModularGlbValidator.ValidateJsonDepthAndStructuralCap(jsonText, out error, 64, MaxJsonBytes))
            {
                return false;
            }

            JsonNode root;
            try
            {
                root = JsonParser.Parse(jsonText);
            }
            catch (Exception ex)
            {
                error = $"Failed parsing glTF JSON: {ex.Message}";
                return false;
            }

            if (!root.IsMap())
            {
                error = "glTF JSON root must be an object.";
                return false;
            }

            if (!ValidateNoExternalUris(root, 0, out error))
            {
                return false;
            }

            // Decode buffers (buffer 0 may be GLB BIN chunk zero-copy slice or embedded lowercase data: base64 URI only)
            if (!TryLoadBuffers(root, binSlice, out List<BufferSlice> buffers, out error))
            {
                return false;
            }

            List<JsonNode> bufferViews = GetArrayItems(root, "bufferViews");
            List<JsonNode> accessors = GetArrayItems(root, "accessors");
            List<JsonNode> meshes = GetArrayItems(root, "meshes");
            if (meshes.Count == 0)
            {
                error = "glTF contains no meshes for KHR_gaussian_splatting.";
                return false;
            }

            bool hasSplatExtensionDeclared = ArrayContainsString(root, "extensionsUsed", ExtGaussianSplatting) ||
                                             ArrayContainsString(root, "extensionsRequired", ExtGaussianSplatting);

            // Locate first KHR_gaussian_splatting primitive + collect optional foreground opaque occluder bounds
            JsonNode splatPrim = default;
            bool foundSplatPrim = false;
            int spzBufferViewIdx = -1;
            var occluders = new List<SplatForegroundOccluder>();

            for (int m = 0; m < meshes.Count; m++)
            {
                List<JsonNode> prims = GetArrayItems(meshes[m], "primitives");
                for (int p = 0; p < prims.Count; p++)
                {
                    JsonNode prim = prims[p];
                    bool isSplatPrim = TryInspectSplatPrimitive(prim, out int candidateSpzBv);
                    if (isSplatPrim && !foundSplatPrim)
                    {
                        foundSplatPrim = true;
                        splatPrim = prim;
                        spzBufferViewIdx = candidateSpzBv;
                    }
                    else if (!isSplatPrim && occluders.Count < MaxForegroundOccluders)
                    {
                        TryExtractOccluderBounds(prim, accessors, occluders);
                    }
                }
            }

            if (!foundSplatPrim)
            {
                error = hasSplatExtensionDeclared
                    ? "glTF declares KHR_gaussian_splatting but contains no Gaussian splat primitive."
                    : "glTF does not contain a KHR_gaussian_splatting primitive (standard triangle meshes are not splat rooms).";
                return false;
            }

            string cleanName = string.IsNullOrWhiteSpace(sourceName) ? "glb" : sourceName.Trim();
            int safeCap = maxSplatCount > 0 ? Math.Min(maxSplatCount, GaussianSplatParser.MaxDesktopSplatCount) : GaussianSplatParser.MaxSplatCount;

            // Path 1: KHR_gaussian_splatting_compression_spz_2 embedded SPZ stream
            if (spzBufferViewIdx >= 0)
            {
                if (!TrySliceBufferView(bufferViews, buffers, spzBufferViewIdx, out byte[] spzSlice, out error))
                {
                    return false;
                }
                if (!GaussianSplatParser.TryParseSpzBytes(spzSlice, out asset, out error, cleanName, safeCap))
                {
                    return false;
                }
                if (occluders.Count > 0)
                {
                    var shifted = new SplatForegroundOccluder[occluders.Count];
                    for (int i = 0; i < occluders.Count; i++)
                    {
                        Vector3 c = occluders[i].Center;
                        shifted[i] = new SplatForegroundOccluder(
                            new Vector3(c.x, c.y + asset.FloorShiftY, c.z),
                            occluders[i].Size);
                    }
                    asset.ForegroundOccluders = shifted;
                }
                return true;
            }

            // Path 2: Raw KHR_gaussian_splatting primitive attributes
            if (!TryGetChild(splatPrim, "attributes", out JsonNode attrs) || !attrs.IsMap())
            {
                error = "KHR_gaussian_splatting primitive is missing attributes map.";
                return false;
            }

            if (!TryResolveAccessor(attrs, "POSITION", accessors, bufferViews, buffers, expectedComponents: 3, out AccessorView posAcc, out error))
            {
                return false;
            }

            int rawCount = posAcc.Count;
            if (rawCount <= 0 || rawCount > GaussianSplatParser.MaxDesktopSplatCount * 8)
            {
                error = $"KHR_gaussian_splatting vertex count {rawCount} out of allowed bounds.";
                return false;
            }

            bool hasScale = TryResolveOptionalAccessor(attrs, "KHR_gaussian_splatting:SCALE", accessors, bufferViews, buffers, 3, rawCount, out AccessorView scaleAcc, out error);
            if (!string.IsNullOrEmpty(error)) return false;

            bool hasRot = TryResolveOptionalAccessor(attrs, "KHR_gaussian_splatting:ROTATION", accessors, bufferViews, buffers, 4, rawCount, out AccessorView rotAcc, out error);
            if (!string.IsNullOrEmpty(error)) return false;

            bool hasOpacity = TryResolveOptionalAccessor(attrs, "KHR_gaussian_splatting:OPACITY", accessors, bufferViews, buffers, 1, rawCount, out AccessorView opacityAcc, out error);
            if (!string.IsNullOrEmpty(error)) return false;

            bool hasDc = TryResolveOptionalAccessor(attrs, "KHR_gaussian_splatting:SH_DEGREE_0_COEF_0", accessors, bufferViews, buffers, 3, rawCount, out AccessorView dcAcc, out error);
            if (!string.IsNullOrEmpty(error)) return false;

            // Resolve SH degree 1..3 attributes (3 L1 + 5 L2 + 7 L3 = 15 VEC3 attributes)
            var shAccessors = new AccessorView[15];
            var shPresent = new bool[15];
            int shDegree = 0;

            bool l1Complete = true;
            for (int k = 0; k < 3; k++)
            {
                bool ok = TryResolveOptionalAccessor(attrs, $"KHR_gaussian_splatting:SH_DEGREE_1_COEF_{k}", accessors, bufferViews, buffers, 3, rawCount, out shAccessors[k], out error);
                if (!string.IsNullOrEmpty(error)) return false;
                shPresent[k] = ok;
                if (!ok) l1Complete = false;
            }
            if (l1Complete)
            {
                shDegree = 1;
                bool l2Complete = true;
                for (int k = 0; k < 5; k++)
                {
                    bool ok = TryResolveOptionalAccessor(attrs, $"KHR_gaussian_splatting:SH_DEGREE_2_COEF_{k}", accessors, bufferViews, buffers, 3, rawCount, out shAccessors[3 + k], out error);
                    if (!string.IsNullOrEmpty(error)) return false;
                    shPresent[3 + k] = ok;
                    if (!ok) l2Complete = false;
                }
                if (l2Complete)
                {
                    shDegree = 2;
                    bool l3Complete = true;
                    for (int k = 0; k < 7; k++)
                    {
                        bool ok = TryResolveOptionalAccessor(attrs, $"KHR_gaussian_splatting:SH_DEGREE_3_COEF_{k}", accessors, bufferViews, buffers, 3, rawCount, out shAccessors[8 + k], out error);
                        if (!string.IsNullOrEmpty(error)) return false;
                        shPresent[8 + k] = ok;
                        if (!ok) l3Complete = false;
                    }
                    if (l3Complete)
                    {
                        shDegree = 3;
                    }
                }
            }

            // Determine whether opacity attribute uses linear [0..1] (Khronos spec) or logit encoding
            bool opacityIsLogit = false;
            if (hasOpacity)
            {
                int probe = Math.Min(rawCount, 256);
                for (int i = 0; i < probe; i++)
                {
                    float opVal = ReadComponent(opacityAcc, i, 0);
                    if (!float.IsNaN(opVal) && !float.IsInfinity(opVal) && (opVal < -0.001f || opVal > 1.001f))
                    {
                        opacityIsLogit = true;
                        break;
                    }
                }
            }

            int stride = rawCount <= safeCap ? 1 : (rawCount + safeCap - 1) / safeCap;
            int estCap = (rawCount + stride - 1) / stride;
            var kept = new List<SplatGpuData>(estCap);
            List<SplatShL1Packed> keptShL1 = shDegree >= 1 ? new List<SplatShL1Packed>(estCap) : null;
            List<SplatShL3Packed> keptShL3 = shDegree >= 1 ? new List<SplatShL3Packed>(estCap) : null;
            float[] shScratch = shDegree >= 1 ? new float[45] : null;
            int shBasisCount = shDegree == 1 ? 3 : (shDegree == 2 ? 8 : (shDegree == 3 ? 15 : 0));

            for (int i = 0; i < rawCount; i += stride)
            {
                float px = ReadComponent(posAcc, i, 0);
                float py = ReadComponent(posAcc, i, 1);
                float pz = ReadComponent(posAcc, i, 2);
                if (!GaussianSplatParser.IsFiniteCoordPublic(px) ||
                    !GaussianSplatParser.IsFiniteCoordPublic(py) ||
                    !GaussianSplatParser.IsFiniteCoordPublic(pz))
                {
                    continue;
                }

                float sx = 0.04f, sy = 0.04f, sz = 0.04f;
                if (hasScale)
                {
                    sx = GaussianSplatParser.SanitizeExpScalePublic(ReadComponent(scaleAcc, i, 0));
                    sy = GaussianSplatParser.SanitizeExpScalePublic(ReadComponent(scaleAcc, i, 1));
                    sz = GaussianSplatParser.SanitizeExpScalePublic(ReadComponent(scaleAcc, i, 2));
                }

                Vector4 rot = new Vector4(0f, 0f, 0f, 1f);
                if (hasRot)
                {
                    float rx = ReadComponent(rotAcc, i, 0);
                    float ry = ReadComponent(rotAcc, i, 1);
                    float rz = ReadComponent(rotAcc, i, 2);
                    float rw = ReadComponent(rotAcc, i, 3);
                    rot = GaussianSplatParser.NormalizeQuaternionXYZWPublic(rx, ry, rz, rw);
                }

                float r = 0.72f, g = 0.72f, b = 0.72f;
                if (hasDc)
                {
                    r = GaussianSplatParser.ShDcToColor(ReadComponent(dcAcc, i, 0));
                    g = GaussianSplatParser.ShDcToColor(ReadComponent(dcAcc, i, 1));
                    b = GaussianSplatParser.ShDcToColor(ReadComponent(dcAcc, i, 2));
                }

                float opacity = 0.90f;
                if (hasOpacity)
                {
                    float rawOp = ReadComponent(opacityAcc, i, 0);
                    opacity = opacityIsLogit
                        ? GaussianSplatParser.SigmoidOpacity(rawOp)
                        : (float.IsNaN(rawOp) || float.IsInfinity(rawOp) ? 0.5f : Mathf.Clamp01(rawOp));
                }
                if (opacity <= 0.002f)
                {
                    continue;
                }

                kept.Add(new SplatGpuData
                {
                    Position = new Vector3(px, py, pz),
                    Opacity = opacity,
                    Scale = new Vector3(sx, sy, sz),
                    Pad0 = 0f,
                    Rotation = rot,
                    Color = new Vector4(r, g, b, opacity)
                });

                if (shDegree >= 1)
                {
                    Array.Clear(shScratch, 0, 45);
                    for (int k = 0; k < shBasisCount; k++)
                    {
                        if (!shPresent[k]) continue;
                        shScratch[k * 3] = SanitizeShScalar(ReadComponent(shAccessors[k], i, 0));
                        shScratch[k * 3 + 1] = SanitizeShScalar(ReadComponent(shAccessors[k], i, 1));
                        shScratch[k * 3 + 2] = SanitizeShScalar(ReadComponent(shAccessors[k], i, 2));
                    }
                    SplatShL3Packed packedL3 = SplatShL3Packed.Pack(shScratch);
                    keptShL3.Add(packedL3);
                    keptShL1.Add(SplatShL1Packed.Pack(
                        shScratch[0], shScratch[3], shScratch[6],
                        shScratch[1], shScratch[4], shScratch[7],
                        shScratch[2], shScratch[5], shScratch[8]));
                }
            }

            if (kept.Count == 0)
            {
                error = "KHR_gaussian_splatting primitive contained zero valid finite splats.";
                return false;
            }

            asset = GaussianSplatParser.FinalizeAssetInternal(
                kept.ToArray(),
                rawCount,
                stride,
                cleanName,
                isProceduralFallback: false,
                shL1: keptShL1 != null ? keptShL1.ToArray() : null,
                shL3: keptShL3 != null ? keptShL3.ToArray() : null,
                shDegree: shDegree,
                antialiased: false,
                foregroundOccluders: occluders.Count > 0 ? occluders.ToArray() : null);
            return true;
        }

        private static bool TryInspectSplatPrimitive(JsonNode prim, out int spzBufferViewIdx)
        {
            spzBufferViewIdx = -1;
            if (!prim.IsMap()) return false;

            if (TryGetChild(prim, "extensions", out JsonNode exts) && exts.IsMap())
            {
                if (TryGetChild(exts, ExtSpz2Compression, out JsonNode directSpz) && directSpz.IsMap())
                {
                    if (TryGetInt(directSpz, "bufferView", out int bv) && bv >= 0)
                    {
                        spzBufferViewIdx = bv;
                        return true;
                    }
                }
                if (TryGetChild(exts, ExtGaussianSplatting, out JsonNode khr) && khr.IsMap())
                {
                    if (TryGetChild(khr, "extensions", out JsonNode khrExts) && khrExts.IsMap() &&
                        TryGetChild(khrExts, ExtSpz2Compression, out JsonNode nestedSpz) && nestedSpz.IsMap() &&
                        TryGetInt(nestedSpz, "bufferView", out int bv) && bv >= 0)
                    {
                        spzBufferViewIdx = bv;
                    }
                    return true;
                }
            }

            // Fallback: primitive attributes explicitly carrying KHR_gaussian_splatting:* keys
            if (TryGetChild(prim, "attributes", out JsonNode attrs) && attrs.IsMap())
            {
                if (TryGetChild(attrs, "KHR_gaussian_splatting:SCALE", out _) &&
                    TryGetChild(attrs, "KHR_gaussian_splatting:ROTATION", out _))
                {
                    return true;
                }
            }
            return false;
        }

        private static void TryExtractOccluderBounds(
            JsonNode prim,
            List<JsonNode> accessors,
            List<SplatForegroundOccluder> occluders)
        {
            if (!TryGetChild(prim, "attributes", out JsonNode attrs) || !attrs.IsMap()) return;
            if (!TryGetInt(attrs, "POSITION", out int posIdx) || posIdx < 0 || posIdx >= accessors.Count) return;
            JsonNode acc = accessors[posIdx];
            if (!TryReadVec3Array(acc, "min", out Vector3 minV) || !TryReadVec3Array(acc, "max", out Vector3 maxV)) return;
            Vector3 size = maxV - minV;
            if (size.x <= 1e-4f && size.y <= 1e-4f && size.z <= 1e-4f) return;
            occluders.Add(new SplatForegroundOccluder((minV + maxV) * 0.5f, size));
        }

        private static bool TryLoadBuffers(JsonNode root, BufferSlice binSlice, out List<BufferSlice> buffers, out string error)
        {
            buffers = new List<BufferSlice>();
            error = string.Empty;
            List<JsonNode> nodes = GetArrayItems(root, "buffers");
            if (nodes.Count == 0)
            {
                if (binSlice.Array != null && binSlice.Length > 0)
                {
                    buffers.Add(binSlice);
                    return true;
                }
                error = "glTF contains no buffers.";
                return false;
            }

            long totalBufferBytes = 0;
            for (int i = 0; i < nodes.Count; i++)
            {
                JsonNode bNode = nodes[i];
                if (!bNode.IsMap())
                {
                    error = $"glTF buffers[{i}] is not an object.";
                    return false;
                }
                if (!TryGetInt(bNode, "byteLength", out int declaredLen) || declaredLen <= 0 || declaredLen > GaussianSplatParser.MaxFileBytes)
                {
                    error = $"glTF buffers[{i}] byteLength out of bounds.";
                    return false;
                }
                totalBufferBytes += declaredLen;
                if (totalBufferBytes > GaussianSplatParser.MaxFileBytes)
                {
                    error = $"glTF total buffer size exceeds {GaussianSplatParser.MaxFileBytes} byte safety cap.";
                    return false;
                }

                if (TryGetChild(bNode, "uri", out JsonNode uriNode))
                {
                    if (!uriNode.IsString())
                    {
                        error = "glTF buffer uri must be a string.";
                        return false;
                    }
                    string uri = uriNode.GetString() ?? string.Empty;
                    if (!TryDecodeEmbeddedDataUri(uri, out byte[] decoded, out error))
                    {
                        return false;
                    }
                    if (decoded.Length < declaredLen)
                    {
                        error = $"glTF buffers[{i}] embedded data URI shorter than byteLength.";
                        return false;
                    }
                    buffers.Add(new BufferSlice(decoded, 0, decoded.Length));
                }
                else
                {
                    if (i != 0 || binSlice.Array == null || binSlice.Length < declaredLen)
                    {
                        error = $"glTF buffers[{i}] missing BIN chunk or shorter than byteLength.";
                        return false;
                    }
                    buffers.Add(binSlice);
                }
            }
            return true;
        }

        private static bool TryDecodeEmbeddedDataUri(string uri, out byte[] bytes, out string error)
        {
            bytes = null;
            error = string.Empty;
            if (string.IsNullOrEmpty(uri) || char.IsWhiteSpace(uri[0]) || !uri.StartsWith("data:", StringComparison.Ordinal))
            {
                error = $"External or malformed glTF buffer URI '{uri}' is forbidden.";
                return false;
            }
            int comma = uri.IndexOf(',');
            if (comma < 5)
            {
                error = "Malformed data: URI in glTF buffer.";
                return false;
            }
            string meta = uri.Substring(5, comma - 5);
            if (!meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            {
                error = "Embedded glTF buffer data: URI must use base64 encoding.";
                return false;
            }
            string payload = uri.Substring(comma + 1);
            if (payload.Length > (GaussianSplatParser.MaxFileBytes / 3) * 4 + 16)
            {
                error = "Embedded base64 glTF buffer exceeds 64 MiB safety cap.";
                return false;
            }
            try
            {
                bytes = Convert.FromBase64String(payload);
                if (bytes.Length > GaussianSplatParser.MaxFileBytes)
                {
                    error = "Decoded glTF buffer exceeds 64 MiB safety cap.";
                    return false;
                }
                return true;
            }
            catch (FormatException ex)
            {
                error = $"Invalid base64 payload in glTF buffer: {ex.Message}";
                return false;
            }
        }

        private static bool TrySliceBufferView(
            List<JsonNode> bufferViews,
            List<BufferSlice> buffers,
            int bvIndex,
            out byte[] slice,
            out string error)
        {
            slice = null;
            error = string.Empty;
            if (bvIndex < 0 || bvIndex >= bufferViews.Count)
            {
                error = $"glTF bufferView index {bvIndex} out of range.";
                return false;
            }
            JsonNode bv = bufferViews[bvIndex];
            if (!TryGetInt(bv, "buffer", out int bufIdx) || bufIdx < 0 || bufIdx >= buffers.Count)
            {
                error = $"glTF bufferView[{bvIndex}] references invalid buffer.";
                return false;
            }
            int byteOffset = 0;
            if (TryGetChild(bv, "byteOffset", out _))
            {
                if (!TryGetInt(bv, "byteOffset", out byteOffset) || byteOffset < 0)
                {
                    error = $"glTF bufferView[{bvIndex}] has invalid byteOffset.";
                    return false;
                }
            }
            if (!TryGetInt(bv, "byteLength", out int byteLength) || byteLength <= 0)
            {
                error = $"glTF bufferView[{bvIndex}] has invalid byteLength.";
                return false;
            }
            BufferSlice src = buffers[bufIdx];
            long end = (long)byteOffset + (long)byteLength;
            if (end > src.Length || byteLength > GaussianSplatParser.MaxFileBytes)
            {
                error = $"glTF bufferView[{bvIndex}] exceeds backing buffer bounds.";
                return false;
            }
            slice = new byte[byteLength];
            Buffer.BlockCopy(src.Array, src.Offset + byteOffset, slice, 0, byteLength);
            return true;
        }

        private static bool TryResolveOptionalAccessor(
            JsonNode attrs,
            string attrName,
            List<JsonNode> accessors,
            List<JsonNode> bufferViews,
            List<BufferSlice> buffers,
            int expectedComponents,
            int expectedCount,
            out AccessorView view,
            out string error)
        {
            view = default;
            error = string.Empty;
            if (!TryGetChild(attrs, attrName, out _))
            {
                return false;
            }
            if (!TryResolveAccessor(attrs, attrName, accessors, bufferViews, buffers, expectedComponents, out view, out error))
            {
                return false;
            }
            if (view.Count != expectedCount)
            {
                error = $"glTF attribute '{attrName}' count ({view.Count}) mismatches POSITION count ({expectedCount}).";
                return false;
            }
            return true;
        }

        private static bool TryResolveAccessor(
            JsonNode attrs,
            string attrName,
            List<JsonNode> accessors,
            List<JsonNode> bufferViews,
            List<BufferSlice> buffers,
            int expectedComponents,
            out AccessorView view,
            out string error)
        {
            view = default;
            error = string.Empty;

            if (!TryGetInt(attrs, attrName, out int accIdx) || accIdx < 0 || accIdx >= accessors.Count)
            {
                error = $"Missing or out-of-range glTF accessor for '{attrName}'.";
                return false;
            }
            JsonNode acc = accessors[accIdx];
            if (!TryGetInt(acc, "bufferView", out int bvIdx) || bvIdx < 0 || bvIdx >= bufferViews.Count)
            {
                error = $"glTF accessor[{accIdx}] ('{attrName}') missing valid bufferView.";
                return false;
            }
            if (!TryGetInt(acc, "componentType", out int compType))
            {
                error = $"glTF accessor[{accIdx}] missing componentType.";
                return false;
            }
            int compBytes = GetComponentByteSize(compType);
            if (compBytes <= 0)
            {
                error = $"Unsupported glTF componentType {compType} on '{attrName}'.";
                return false;
            }
            if (!TryGetString(acc, "type", out string accType))
            {
                error = $"glTF accessor[{accIdx}] missing type.";
                return false;
            }
            int compCount = GetTypeComponentCount(accType);
            if (compCount != expectedComponents)
            {
                error = $"glTF accessor '{attrName}' type '{accType}' has {compCount} components (expected {expectedComponents}).";
                return false;
            }
            if (!TryGetInt(acc, "count", out int count) || count <= 0)
            {
                error = $"glTF accessor '{attrName}' has invalid count.";
                return false;
            }
            int accOffset = 0;
            if (TryGetChild(acc, "byteOffset", out _))
            {
                if (!TryGetInt(acc, "byteOffset", out accOffset) || accOffset < 0)
                {
                    error = $"glTF accessor '{attrName}' has invalid byteOffset.";
                    return false;
                }
            }
            bool normalized = TryGetBool(acc, "normalized", out bool norm) && norm;

            JsonNode bv = bufferViews[bvIdx];
            if (!TryGetInt(bv, "buffer", out int bufIdx) || bufIdx < 0 || bufIdx >= buffers.Count)
            {
                error = $"glTF bufferView[{bvIdx}] references invalid buffer.";
                return false;
            }
            int bvOffset = 0;
            if (TryGetChild(bv, "byteOffset", out _))
            {
                if (!TryGetInt(bv, "byteOffset", out bvOffset) || bvOffset < 0)
                {
                    error = $"glTF bufferView[{bvIdx}] has invalid byteOffset.";
                    return false;
                }
            }
            if (!TryGetInt(bv, "byteLength", out int bvLen) || bvLen <= 0)
            {
                error = $"glTF bufferView[{bvIdx}] has invalid byteLength.";
                return false;
            }
            int elemBytes = compBytes * compCount;
            int stride = elemBytes;
            if (TryGetChild(bv, "byteStride", out _))
            {
                if (!TryGetInt(bv, "byteStride", out stride) || stride < elemBytes || stride > 4096)
                {
                    error = $"glTF bufferView[{bvIdx}] has invalid byteStride.";
                    return false;
                }
            }

            BufferSlice src = buffers[bufIdx];
            long bvEnd = (long)bvOffset + (long)bvLen;
            if (bvEnd > src.Length)
            {
                error = $"glTF bufferView[{bvIdx}] exceeds buffer bounds.";
                return false;
            }
            long totalAccSpan = (long)accOffset + (long)(count - 1) * (long)stride + (long)elemBytes;
            if (totalAccSpan > bvLen || (long)bvOffset + totalAccSpan > src.Length)
            {
                error = $"glTF accessor '{attrName}' overflows bufferView[{bvIdx}] bounds.";
                return false;
            }

            view = new AccessorView(src.Array, src.Offset + bvOffset + accOffset, stride, compType, compCount, count, normalized);
            return true;
        }

        private static float ReadComponent(in AccessorView acc, int elementIndex, int componentIndex)
        {
            int compBytes = GetComponentByteSize(acc.ComponentType);
            int off = acc.BaseOffset + elementIndex * acc.ByteStride + componentIndex * compBytes;
            switch (acc.ComponentType)
            {
                case CompFloat:
                    return BitConverter.IsLittleEndian
                        ? BitConverter.ToSingle(acc.Buffer, off)
                        : BitConverter.ToSingle(new[] { acc.Buffer[off + 3], acc.Buffer[off + 2], acc.Buffer[off + 1], acc.Buffer[off] }, 0);
                case CompByte:
                {
                    sbyte v = (sbyte)acc.Buffer[off];
                    return acc.Normalized ? Math.Max(-1f, v / 127f) : v;
                }
                case CompUByte:
                {
                    byte v = acc.Buffer[off];
                    return acc.Normalized ? (v / 255f) : v;
                }
                case CompShort:
                {
                    short v = (short)(acc.Buffer[off] | (acc.Buffer[off + 1] << 8));
                    return acc.Normalized ? Math.Max(-1f, v / 32767f) : v;
                }
                case CompUShort:
                {
                    ushort v = (ushort)(acc.Buffer[off] | (acc.Buffer[off + 1] << 8));
                    return acc.Normalized ? (v / 65535f) : v;
                }
                case CompUInt:
                {
                    uint v = ReadUInt32LE(acc.Buffer, off);
                    return v;
                }
                default:
                    return 0f;
            }
        }

        private static float SanitizeShScalar(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return 0f;
            return Mathf.Clamp(v, -SplatShL3Packed.MaxBandCoeff, SplatShL3Packed.MaxBandCoeff);
        }

        private static int GetComponentByteSize(int compType) => compType switch
        {
            CompByte or CompUByte => 1,
            CompShort or CompUShort => 2,
            CompUInt or CompFloat => 4,
            _ => 0
        };

        private static int GetTypeComponentCount(string type) => type switch
        {
            "SCALAR" => 1,
            "VEC2" => 2,
            "VEC3" => 3,
            "VEC4" => 4,
            _ => 0
        };

        private static bool ValidateNoExternalUris(JsonNode node, int depth, out string error)
        {
            error = string.Empty;
            if (depth > 64)
            {
                error = "glTF JSON nesting depth exceeds security limit.";
                return false;
            }
            if (node.IsMap())
            {
                foreach (var kv in node.ObjectItems())
                {
                    string key = kv.Key.IsString() ? (kv.Key.GetString() ?? string.Empty) : string.Empty;
                    if (string.Equals(key, "uri", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!kv.Value.IsString())
                        {
                            error = "Non-string glTF uri field is forbidden.";
                            return false;
                        }
                        string uri = kv.Value.GetString() ?? string.Empty;
                        if (uri.Length > 0 && (char.IsWhiteSpace(uri[0]) || !uri.StartsWith("data:", StringComparison.Ordinal) || uri.IndexOf(',') < 5))
                        {
                            error = $"External or malformed glTF URI '{uri}' is forbidden.";
                            return false;
                        }
                    }
                    if (!ValidateNoExternalUris(kv.Value, depth + 1, out error)) return false;
                }
            }
            else if (node.IsArray())
            {
                foreach (var item in node.ArrayItems())
                {
                    if (!ValidateNoExternalUris(item, depth + 1, out error)) return false;
                }
            }
            return true;
        }

        private static bool TryGetChild(JsonNode map, string key, out JsonNode value)
        {
            value = default;
            if (!map.IsMap()) return false;
            foreach (var kv in map.ObjectItems())
            {
                if (kv.Key.IsString() && string.Equals(kv.Key.GetString(), key, StringComparison.Ordinal))
                {
                    value = kv.Value;
                    return true;
                }
            }
            return false;
        }

        private static List<JsonNode> GetArrayItems(JsonNode map, string key)
        {
            var list = new List<JsonNode>();
            if (TryGetChild(map, key, out JsonNode arr) && arr.IsArray())
            {
                foreach (var item in arr.ArrayItems())
                {
                    list.Add(item);
                }
            }
            return list;
        }

        private static bool ArrayContainsString(JsonNode map, string key, string target)
        {
            if (TryGetChild(map, key, out JsonNode arr) && arr.IsArray())
            {
                foreach (var item in arr.ArrayItems())
                {
                    if (item.IsString() && string.Equals(item.GetString(), target, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool TryGetInt(JsonNode map, string key, out int value)
        {
            value = 0;
            if (!TryGetChild(map, key, out JsonNode node)) return false;
            try
            {
                if (node.IsInteger())
                {
                    long v = node.GetInt64();
                    if (v < int.MinValue || v > int.MaxValue) return false;
                    value = (int)v;
                    return true;
                }
                if (node.IsFloat())
                {
                    double d = node.GetDouble();
                    if (double.IsNaN(d) || double.IsInfinity(d) || d != Math.Truncate(d) || d < int.MinValue || d > int.MaxValue) return false;
                    value = (int)d;
                    return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
            return false;
        }

        private static bool TryGetString(JsonNode map, string key, out string value)
        {
            value = string.Empty;
            if (!TryGetChild(map, key, out JsonNode node) || !node.IsString()) return false;
            value = node.GetString() ?? string.Empty;
            return true;
        }

        private static bool TryGetBool(JsonNode map, string key, out bool value)
        {
            value = false;
            if (!TryGetChild(map, key, out JsonNode node) || !node.IsBoolean()) return false;
            value = node.GetBoolean();
            return true;
        }

        private static bool TryReadVec3Array(JsonNode map, string key, out Vector3 vec)
        {
            vec = Vector3.zero;
            List<JsonNode> items = GetArrayItems(map, key);
            if (items.Count != 3) return false;
            try
            {
                float x = (float)items[0].GetDouble();
                float y = (float)items[1].GetDouble();
                float z = (float)items[2].GetDouble();
                if (!GaussianSplatParser.IsFiniteCoordPublic(x) ||
                    !GaussianSplatParser.IsFiniteCoordPublic(y) ||
                    !GaussianSplatParser.IsFiniteCoordPublic(z))
                {
                    return false;
                }
                vec = new Vector3(x, y, z);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static uint ReadUInt32LE(byte[] data, int offset)
        {
            return (uint)data[offset] |
                   ((uint)data[offset + 1] << 8) |
                   ((uint)data[offset + 2] << 16) |
                   ((uint)data[offset + 3] << 24);
        }
    }
}
