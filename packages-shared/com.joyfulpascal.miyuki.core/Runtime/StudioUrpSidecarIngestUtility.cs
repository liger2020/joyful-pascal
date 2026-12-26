using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    [Serializable]
    public sealed class StudioUrpSidecarFaceSdfInfo
    {
        public string face_sdf_map_8bit;
        public string face_sdf_map_16bit;
        public string face_sdf_map_path;
        public string face_sdf_map_16bit_path;
        public string face_sdf_meta_json;
        public string face_bang_shadow_2k;
        public string face_sdf_uv_mode;
        public float left_sdf_mean;
        public float midline_sdf_mean;
        public float right_sdf_mean;
        public float horizontal_monotonic_pct;
    }

    [Serializable]
    public sealed class StudioUrpSidecarStencilInfo
    {
        public bool enabled;
        public int stencil_ref = 1;
        public float bang_over_brow_alpha = 0.72f;
        public bool single_blend_stencil_clear = true;
    }

    [Serializable]
    public sealed class StudioUrpSidecarShadersInfo
    {
        public string anime_face;
        public string anime_brow_lash;
        public string anime_hair;
    }

    [Serializable]
    public sealed class StudioUrpSidecarManifest
    {
        public string schema;
        public string character_name;
        public string unity_target;
        public float bloom_threshold = 1.0f;
        public int face_uv_mode_shader_param = -1;
        public string sidecar_dir;
        public string sidecar_relative_dir;
        public StudioUrpSidecarStencilInfo stencil_brow_over_bang;
        public StudioUrpSidecarFaceSdfInfo face_sdf;
        public StudioUrpSidecarShadersInfo shaders;

        public bool ResolveUsesFullFaceUv(bool fallbackFullUv)
        {
            if (face_uv_mode_shader_param == 1) return true;
            if (face_uv_mode_shader_param == 0) return false;
            if (face_sdf != null && !string.IsNullOrWhiteSpace(face_sdf.face_sdf_uv_mode))
            {
                string mode = face_sdf.face_sdf_uv_mode.Trim().ToLowerInvariant();
                if (mode == "full_uv") return true;
                if (mode == "vroid_quadrant") return false;
            }
            return fallbackFullUv;
        }
    }

    /// <summary>
    /// Attached to a runtime-loaded VRM avatar root whenever a co-located
    /// `unity_urp_sidecar_manifest.json` from local-3d-studio is discovered alongside the `.vrm`.
    /// Owns loaded external linear textures so GPU memory is released cleanly on Destroy.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StudioUrpSidecarBinding : MonoBehaviour
    {
        public string ManifestPath { get; private set; }
        public string SidecarRootDir { get; private set; }
        public StudioUrpSidecarManifest Manifest { get; private set; }
        public Texture2D FaceSdfTexture { get; private set; }
        public Texture2D FaceBangShadowTexture { get; private set; }
        public string FaceSdfSourcePath { get; private set; }
        public string FaceBangShadowSourcePath { get; private set; }
        public bool Used16BitFaceSdf { get; private set; }

        public bool HasFaceSdf => FaceSdfTexture != null;
        public bool HasBangShadow => FaceBangShadowTexture != null;
        public bool StencilBrowOverBangEnabled =>
            Manifest != null &&
            Manifest.stencil_brow_over_bang != null &&
            Manifest.stencil_brow_over_bang.enabled;

        public float BangOverBrowAlpha =>
            Manifest != null && Manifest.stencil_brow_over_bang != null
                ? Mathf.Clamp(Manifest.stencil_brow_over_bang.bang_over_brow_alpha, 0.25f, 1.0f)
                : 0.72f;

        /// <summary>
        /// Optical equivalent opacity for JoyfulPascal/MToon10BrowThroughBangs when front bangs blend at
        /// `BangOverBrowAlpha` over brows (`C_out = (1 - alpha_bang) * C_brow + alpha_bang * C_bang`).
        /// </summary>
        public float ResolvedThroughBangsAlpha =>
            StencilBrowOverBangEnabled ? Mathf.Clamp(1.0f - BangOverBrowAlpha, 0.18f, 0.75f) : 0.0f;

        public bool ResolveUsesFullFaceUv(bool fallbackFullUv)
        {
            return Manifest != null ? Manifest.ResolveUsesFullFaceUv(fallbackFullUv) : fallbackFullUv;
        }

        internal void Configure(
            string manifestPath,
            string sidecarRootDir,
            StudioUrpSidecarManifest manifest,
            Texture2D faceSdfTex,
            string faceSdfSourcePath,
            bool used16BitSdf,
            Texture2D faceBangShadowTex,
            string faceBangShadowSourcePath)
        {
            ReleaseOwnedTextures();
            ManifestPath = manifestPath;
            SidecarRootDir = sidecarRootDir;
            Manifest = manifest;
            FaceSdfTexture = faceSdfTex;
            FaceSdfSourcePath = faceSdfSourcePath;
            Used16BitFaceSdf = used16BitSdf;
            FaceBangShadowTexture = faceBangShadowTex;
            FaceBangShadowSourcePath = faceBangShadowSourcePath;
        }

        private void ReleaseOwnedTextures()
        {
            DestroyOwnedTexture(FaceSdfTexture);
            DestroyOwnedTexture(FaceBangShadowTexture);
            FaceSdfTexture = null;
            FaceBangShadowTexture = null;
        }

        private static void DestroyOwnedTexture(Texture2D tex)
        {
            if (tex == null) return;
            if (Application.isPlaying)
            {
                Destroy(tex);
            }
            else
            {
                DestroyImmediate(tex);
            }
        }

        private void OnDestroy()
        {
            ReleaseOwnedTextures();
        }
    }

    /// <summary>
    /// Discovers, validates (with strict path-traversal sandboxing), loads, and applies external
    /// `unity_urp_sidecar_manifest.json` assets (16-bit/8-bit linear Face SDF, 2K raytraced forehead
    /// bang shadow, and stencil brow-over-bang parameters) co-located with local-3d-studio v8 VRMs.
    /// </summary>
    public static class StudioUrpSidecarIngestUtility
    {
        public const string ManifestFileName = "unity_urp_sidecar_manifest.json";
        public const string DefaultSidecarSubdirName = "unity_urp_sidecar";
        public const int MaxManifestBytes = 256 * 1024;
        public const int MaxSidecarTextureBytes = 32 * 1024 * 1024;
        public const int MaxSidecarTextureDimension = 4096;
        public const int MaxSidecarCopyDepth = 4;
        public const int MaxSidecarCopyFileCount = 64;
        public const int MaxSidecarCopyDirCount = 64;
        public const long MaxSidecarCopyTotalBytes = 64L * 1024L * 1024L;

        private static readonly HashSet<string> AllowedSidecarCopyExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".json", ".png", ".tga" };

        public static bool TryFindManifestForVrmPath(
            string vrmFilePath,
            out string manifestPath,
            out string sidecarRootDir)
        {
            manifestPath = null;
            sidecarRootDir = null;
            if (string.IsNullOrWhiteSpace(vrmFilePath)) return false;
            if (PathSecurityHelper.IsUncOrDevicePath(vrmFilePath)) return false;

            string vrmDir;
            try
            {
                string fullVrm = Path.GetFullPath(vrmFilePath);
                if (PathSecurityHelper.IsUncOrDevicePath(fullVrm) || PathSecurityHelper.HasReparsePointInPath(fullVrm))
                {
                    return false;
                }
                vrmDir = Directory.Exists(fullVrm) ? fullVrm : Path.GetDirectoryName(fullVrm);
            }
            catch (Exception)
            {
                return false;
            }

            if (string.IsNullOrEmpty(vrmDir) ||
                PathSecurityHelper.HasReparsePointInPath(vrmDir) ||
                !Directory.Exists(vrmDir))
            {
                return false;
            }

            string colocated = Path.Combine(vrmDir, ManifestFileName);
            string nestedDir = Path.Combine(vrmDir, DefaultSidecarSubdirName);
            string nested = Path.Combine(nestedDir, ManifestFileName);

            if (!PathSecurityHelper.HasReparsePointInPath(colocated) && File.Exists(colocated))
            {
                manifestPath = Path.GetFullPath(colocated);
                bool safeNestedDir = !PathSecurityHelper.HasReparsePointInPath(nestedDir) && Directory.Exists(nestedDir);
                sidecarRootDir = safeNestedDir ? Path.GetFullPath(nestedDir) : Path.GetFullPath(vrmDir);
                return true;
            }

            if (!PathSecurityHelper.HasReparsePointInPath(nestedDir) &&
                !PathSecurityHelper.HasReparsePointInPath(nested) &&
                File.Exists(nested))
            {
                manifestPath = Path.GetFullPath(nested);
                sidecarRootDir = Path.GetFullPath(nestedDir);
                return true;
            }

            return false;
        }

        public static bool TryParseManifestJson(string jsonText, out StudioUrpSidecarManifest manifest)
        {
            manifest = null;
            if (string.IsNullOrWhiteSpace(jsonText)) return false;
            try
            {
                StudioUrpSidecarManifest parsed = JsonUtility.FromJson<StudioUrpSidecarManifest>(jsonText);
                if (parsed == null) return false;
                // Distinguish explicit absent face_uv_mode_shader_param vs explicit 0
                if (jsonText.IndexOf("\"face_uv_mode_shader_param\"", StringComparison.Ordinal) < 0)
                {
                    parsed.face_uv_mode_shader_param = -1;
                }
                manifest = parsed;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[StudioUrpSidecar] Failed to parse {ManifestFileName}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Safely resolves a manifest asset path strictly inside `allowedRoots` (blocking `..` traversal
        /// and arbitrary out-of-tree paths). Falls back to portable filename lookup under `sidecarRootDir/subFolder/`
        /// when a VRM + sidecar bundle has been moved or copied to a different folder/machine.
        /// </summary>
        public static bool TryResolveSafeAssetPath(
            string rawPath,
            string manifestDir,
            string sidecarRootDir,
            string portableSubdir,
            string defaultFileName,
            out string resolvedPath)
        {
            resolvedPath = null;
            var allowedRoots = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(manifestDir)) allowedRoots.Add(NormalizeDirPrefix(manifestDir));
            if (!string.IsNullOrWhiteSpace(sidecarRootDir))
            {
                string normSidecar = NormalizeDirPrefix(sidecarRootDir);
                if (!allowedRoots.Contains(normSidecar)) allowedRoots.Add(normSidecar);
            }
            if (allowedRoots.Count == 0) return false;

            // 1. Direct candidate path (relative to manifestDir/sidecarRootDir, or absolute ONLY if inside allowedRoots)
            if (!string.IsNullOrWhiteSpace(rawPath))
            {
                string trimmed = rawPath.Trim();
                // Reject explicit relative path traversal segments before attempting any resolution
                if (ContainsParentTraversalSegment(trimmed))
                {
                    return false;
                }

                if (Path.IsPathRooted(trimmed))
                {
                    if (TryValidateInsideAllowedRoots(trimmed, allowedRoots, out string safeAbs) && File.Exists(safeAbs))
                    {
                        resolvedPath = safeAbs;
                        return true;
                    }
                    // If an exported manifest carries an absolute path from another directory/machine, fall through
                    // to portable same-filename lookup ONLY inside the local sidecar directory.
                }
                else
                {
                    string[] bases = { sidecarRootDir, manifestDir };
                    for (int i = 0; i < bases.Length; i++)
                    {
                        if (string.IsNullOrWhiteSpace(bases[i])) continue;
                        string combined = Path.Combine(bases[i], trimmed);
                        if (TryValidateInsideAllowedRoots(combined, allowedRoots, out string safeRel) && File.Exists(safeRel))
                        {
                            resolvedPath = safeRel;
                            return true;
                        }
                    }
                }

                // 2. Portable basename fallback inside local sidecarRootDir/<portableSubdir>/<fileName>
                string fileName = Path.GetFileName(trimmed);
                if (!string.IsNullOrWhiteSpace(fileName) && !ContainsParentTraversalSegment(fileName))
                {
                    if (TryLookupPortable(manifestDir, sidecarRootDir, portableSubdir, fileName, allowedRoots, out string portHit))
                    {
                        resolvedPath = portHit;
                        return true;
                    }
                }
            }

            // 3. Default conventional filename inside local sidecarRootDir/<portableSubdir>/<defaultFileName>
            if (!string.IsNullOrWhiteSpace(defaultFileName))
            {
                if (TryLookupPortable(manifestDir, sidecarRootDir, portableSubdir, defaultFileName, allowedRoots, out string defHit))
                {
                    resolvedPath = defHit;
                    return true;
                }
            }

            return false;
        }

        private static bool TryLookupPortable(
            string manifestDir,
            string sidecarRootDir,
            string portableSubdir,
            string fileName,
            List<string> allowedRoots,
            out string resolvedPath)
        {
            resolvedPath = null;
            string[] roots = { sidecarRootDir, manifestDir };
            for (int i = 0; i < roots.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(roots[i])) continue;
                string cand = string.IsNullOrWhiteSpace(portableSubdir)
                    ? Path.Combine(roots[i], fileName)
                    : Path.Combine(roots[i], portableSubdir, fileName);
                if (TryValidateInsideAllowedRoots(cand, allowedRoots, out string safeCand) && File.Exists(safeCand))
                {
                    resolvedPath = safeCand;
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsParentTraversalSegment(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string[] parts = path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == "..") return true;
            }
            return false;
        }

        private static string NormalizeDirPrefix(string dirPath)
        {
            string full = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full + Path.DirectorySeparatorChar;
        }

        private static bool TryValidateInsideAllowedRoots(string candidatePath, List<string> allowedRoots, out string fullPath)
        {
            fullPath = null;
            if (string.IsNullOrWhiteSpace(candidatePath) || PathSecurityHelper.IsUncOrDevicePath(candidatePath))
            {
                return false;
            }
            try
            {
                string resolved = Path.GetFullPath(candidatePath);
                if (PathSecurityHelper.IsUncOrDevicePath(resolved))
                {
                    return false;
                }
                for (int i = 0; i < allowedRoots.Count; i++)
                {
                    if (resolved.StartsWith(allowedRoots[i], StringComparison.OrdinalIgnoreCase))
                    {
                        if (PathSecurityHelper.HasReparsePointInPath(resolved))
                        {
                            return false;
                        }
                        fullPath = resolved;
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                return false;
            }
            return false;
        }

        /// <summary>
        /// Reads PNG IHDR or JPEG SOF dimensions directly from header bytes before GPU decode
        /// so compressed image bombs exceeding <see cref="MaxSidecarTextureDimension"/> are rejected pre-OOM.
        /// </summary>
        public static bool TryReadImageHeaderDimensions(byte[] bytes, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (bytes == null || bytes.Length < 24) return false;

            // PNG signature (8 bytes) + IHDR length == 13 (4 bytes) + "IHDR" (4 bytes) + width (4) + height (4)
            if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
                bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A &&
                bytes[8] == 0x00 && bytes[9] == 0x00 && bytes[10] == 0x00 && bytes[11] == 0x0D &&
                bytes[12] == (byte)'I' && bytes[13] == (byte)'H' && bytes[14] == (byte)'D' && bytes[15] == (byte)'R')
            {
                uint w = ((uint)bytes[16] << 24) | ((uint)bytes[17] << 16) | ((uint)bytes[18] << 8) | bytes[19];
                uint h = ((uint)bytes[20] << 24) | ((uint)bytes[21] << 16) | ((uint)bytes[22] << 8) | bytes[23];
                if (w == 0u || h == 0u || w > int.MaxValue || h > int.MaxValue) return false;
                width = (int)w;
                height = (int)h;
                return true;
            }

            // JPEG SOI + SOF marker scan
            if (bytes[0] == 0xFF && bytes[1] == 0xD8)
            {
                int pos = 2;
                while (pos + 4 <= bytes.Length)
                {
                    if (bytes[pos] != 0xFF) return false;
                    while (pos < bytes.Length && bytes[pos] == 0xFF) pos++;
                    if (pos >= bytes.Length) return false;
                    byte marker = bytes[pos++];
                    if (marker == 0xD9 || marker == 0xDA) break;
                    if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) continue;
                    if (pos + 2 > bytes.Length) return false;
                    int segLen = (bytes[pos] << 8) | bytes[pos + 1];
                    if (segLen < 2 || pos + segLen > bytes.Length) return false;
                    bool isSof = (marker >= 0xC0 && marker <= 0xC3) ||
                                 (marker >= 0xC5 && marker <= 0xC7) ||
                                 (marker >= 0xC9 && marker <= 0xCB) ||
                                 (marker >= 0xCD && marker <= 0xCF);
                    if (isSof)
                    {
                        if (segLen < 7) return false;
                        height = (bytes[pos + 3] << 8) | bytes[pos + 4];
                        width = (bytes[pos + 5] << 8) | bytes[pos + 6];
                        return width > 0 && height > 0;
                    }
                    pos += segLen;
                }
            }

            return false;
        }

        private static byte[] ReadFileBounded(string filePath, int maxBytes)
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var ms = new MemoryStream();
            byte[] buf = new byte[8192];
            int total = 0;
            while (true)
            {
                int remaining = (maxBytes + 1) - total;
                int toRead = Math.Min(buf.Length, remaining);
                int read = fs.Read(buf, 0, toRead);
                if (read <= 0) break;
                total += read;
                if (total > maxBytes) return null;
                ms.Write(buf, 0, read);
            }
            return ms.ToArray();
        }

        /// <summary>
        /// Loads a linear, uncompressed, non-mipmapped, clamped PNG texture (matching Unity Face SDF
        /// and 2K forehead bang shadow TextureImporter rules: sRGB=false, MipMaps=false, WrapMode=Clamp).
        /// Enforces UNC/reparse rejection, 32 MB bounded stream cap, and 4096x4096 pre-decode header dimension bounds.
        /// </summary>
        public static Texture2D LoadLinearSidecarTexture(string pngPath, string textureName)
        {
            if (string.IsNullOrWhiteSpace(pngPath)) return null;
            if (PathSecurityHelper.IsUncOrDevicePath(pngPath) || PathSecurityHelper.HasReparsePointInPath(pngPath))
            {
                Debug.LogWarning($"[StudioUrpSidecar] Blocked unsafe sidecar texture path '{pngPath}'.");
                return null;
            }
            if (!File.Exists(pngPath)) return null;
            try
            {
                byte[] bytes = ReadFileBounded(pngPath, MaxSidecarTextureBytes);
                if (bytes == null || bytes.Length < 24 || bytes.Length > MaxSidecarTextureBytes)
                {
                    Debug.LogWarning($"[StudioUrpSidecar] Rejected sidecar texture '{pngPath}' exceeding size limit ({MaxSidecarTextureBytes} bytes) or too small.");
                    return null;
                }

                if (!TryReadImageHeaderDimensions(bytes, out int imgW, out int imgH) ||
                    imgW <= 0 || imgH <= 0 ||
                    imgW > MaxSidecarTextureDimension || imgH > MaxSidecarTextureDimension)
                {
                    Debug.LogWarning($"[StudioUrpSidecar] Rejected sidecar texture '{pngPath}' with unsupported or oversized header dimensions ({imgW}x{imgH}, max {MaxSidecarTextureDimension}x{MaxSidecarTextureDimension}).");
                    return null;
                }

                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: true)
                {
                    name = string.IsNullOrWhiteSpace(textureName) ? Path.GetFileNameWithoutExtension(pngPath) : textureName,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 1
                };
                if (!ImageConversion.LoadImage(tex, bytes, markNonReadable: false))
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(tex);
                    else UnityEngine.Object.DestroyImmediate(tex);
                    return null;
                }
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                return tex;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[StudioUrpSidecar] Failed to load texture '{pngPath}': {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Discovers a co-located `unity_urp_sidecar_manifest.json` next to `vrmFilePath`, loads its
        /// linear 16-bit/8-bit Face SDF & 2K forehead bang shadow maps, and attaches a lifecycle-managed
        /// `StudioUrpSidecarBinding` component to `avatarRoot`. Returns null cleanly when no sidecar exists.
        /// </summary>
        public static StudioUrpSidecarBinding AttachFromVrmPath(GameObject avatarRoot, string vrmFilePath)
        {
            if (avatarRoot == null || string.IsNullOrWhiteSpace(vrmFilePath)) return null;
            if (!TryFindManifestForVrmPath(vrmFilePath, out string manifestPath, out string sidecarRootDir))
            {
                return null;
            }

            string jsonText;
            try
            {
                if (PathSecurityHelper.IsUncOrDevicePath(manifestPath) || PathSecurityHelper.HasReparsePointInPath(manifestPath))
                {
                    return null;
                }
                byte[] manifestBytes = ReadFileBounded(manifestPath, MaxManifestBytes);
                if (manifestBytes == null || manifestBytes.Length == 0)
                {
                    Debug.LogWarning($"[StudioUrpSidecar] Rejected empty or oversized manifest '{manifestPath}' (max {MaxManifestBytes} bytes).");
                    return null;
                }
                jsonText = System.Text.Encoding.UTF8.GetString(manifestBytes);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[StudioUrpSidecar] Failed to read '{manifestPath}': {ex.Message}");
                return null;
            }

            if (!TryParseManifestJson(jsonText, out StudioUrpSidecarManifest manifest))
            {
                return null;
            }

            string manifestDir = Path.GetDirectoryName(manifestPath);
            // Respect explicit safe `sidecar_relative_dir` if present inside the co-located manifest
            if (!string.IsNullOrWhiteSpace(manifest.sidecar_relative_dir) &&
                !ContainsParentTraversalSegment(manifest.sidecar_relative_dir) &&
                !Path.IsPathRooted(manifest.sidecar_relative_dir))
            {
                string relSidecar = Path.Combine(manifestDir, manifest.sidecar_relative_dir);
                var baseRoots = new List<string> { NormalizeDirPrefix(manifestDir) };
                if (TryValidateInsideAllowedRoots(relSidecar, baseRoots, out string safeSidecar) && Directory.Exists(safeSidecar))
                {
                    sidecarRootDir = safeSidecar;
                }
            }

            // 1. Prefer 16-bit linear Face SDF, falling back cleanly to 8-bit Face SDF
            string sdfPath = null;
            bool used16Bit = false;
            if (manifest.face_sdf != null)
            {
                string raw16 = !string.IsNullOrWhiteSpace(manifest.face_sdf.face_sdf_map_16bit)
                    ? manifest.face_sdf.face_sdf_map_16bit
                    : manifest.face_sdf.face_sdf_map_16bit_path;
                if (!string.IsNullOrWhiteSpace(raw16) &&
                    TryResolveSafeAssetPath(raw16, manifestDir, sidecarRootDir, "face_sdf", "face_sdf_map_16bit.png", out string hit16))
                {
                    sdfPath = hit16;
                    used16Bit = true;
                }
                else
                {
                    string raw8 = !string.IsNullOrWhiteSpace(manifest.face_sdf.face_sdf_map_8bit)
                        ? manifest.face_sdf.face_sdf_map_8bit
                        : manifest.face_sdf.face_sdf_map_path;
                    if (TryResolveSafeAssetPath(raw8, manifestDir, sidecarRootDir, "face_sdf", "face_sdf_map.png", out string hit8))
                    {
                        sdfPath = hit8;
                        used16Bit = false;
                    }
                }
            }

            Texture2D faceSdfTex = sdfPath != null
                ? LoadLinearSidecarTexture(sdfPath, used16Bit ? "v8_sidecar_face_sdf_16bit" : "v8_sidecar_face_sdf_8bit")
                : null;

            // 2. Optional 2K raytraced forehead bang shadow map
            string bangPath = null;
            if (manifest.face_sdf != null && !string.IsNullOrWhiteSpace(manifest.face_sdf.face_bang_shadow_2k))
            {
                TryResolveSafeAssetPath(
                    manifest.face_sdf.face_bang_shadow_2k,
                    manifestDir,
                    sidecarRootDir,
                    "face_sdf",
                    "face_bang_shadow_2k.png",
                    out bangPath);
            }
            Texture2D bangTex = bangPath != null
                ? LoadLinearSidecarTexture(bangPath, "v8_sidecar_face_bang_shadow_2k")
                : null;

            StudioUrpSidecarBinding binding = avatarRoot.GetComponent<StudioUrpSidecarBinding>();
            if (binding == null)
            {
                binding = avatarRoot.AddComponent<StudioUrpSidecarBinding>();
            }
            binding.Configure(manifestPath, sidecarRootDir, manifest, faceSdfTex, sdfPath, used16Bit, bangTex, bangPath);
            return binding;
        }

        /// <summary>
        /// Applies sidecar properties directly to `Local3DStudio/AAA_Anime*` URP shaders if assigned on a material.
        /// (Used alongside `MiyukiMToonPolishUtility.ApplyAnimeMToonPolish` so both `JoyfulPascal/AAAAnime*`
        /// and `Local3DStudio/AAA_Anime*` shaders receive full sidecar fidelity.)
        /// </summary>
        public static bool ApplyToLocal3DStudioUrpMaterial(Material mat, StudioUrpSidecarBinding binding, bool fallbackFullUv)
        {
            if (mat == null || mat.shader == null || binding == null) return false;
            string sName = mat.shader.name ?? string.Empty;
            bool changed = false;

            if (sName.Equals("Local3DStudio/AAA_AnimeFace_URP", StringComparison.OrdinalIgnoreCase))
            {
                if (binding.FaceSdfTexture != null && mat.HasProperty("_FaceSDFMap") && mat.GetTexture("_FaceSDFMap") != binding.FaceSdfTexture)
                {
                    mat.SetTexture("_FaceSDFMap", binding.FaceSdfTexture);
                    changed = true;
                }
                if (mat.HasProperty("_FaceUVMode"))
                {
                    float modeVal = binding.ResolveUsesFullFaceUv(fallbackFullUv) ? 1f : 0f;
                    if (!Mathf.Approximately(mat.GetFloat("_FaceUVMode"), modeVal))
                    {
                        mat.SetFloat("_FaceUVMode", modeVal);
                        changed = true;
                    }
                }
            }
            else if (sName.Equals("Local3DStudio/AAA_AnimeHair_URP", StringComparison.OrdinalIgnoreCase))
            {
                if (mat.HasProperty("_EnableBrowOverBang"))
                {
                    float en = binding.StencilBrowOverBangEnabled ? 1f : 0f;
                    if (!Mathf.Approximately(mat.GetFloat("_EnableBrowOverBang"), en))
                    {
                        mat.SetFloat("_EnableBrowOverBang", en);
                        changed = true;
                    }
                }
                if (mat.HasProperty("_BangOverBrowAlpha"))
                {
                    float alpha = binding.BangOverBrowAlpha;
                    if (!Mathf.Approximately(mat.GetFloat("_BangOverBrowAlpha"), alpha))
                    {
                        mat.SetFloat("_BangOverBrowAlpha", alpha);
                        changed = true;
                    }
                }
            }
            return changed;
        }

        /// <summary>
        /// Copies co-located `unity_urp_sidecar_manifest.json` and `unity_urp_sidecar/` folder beside `destVrmPath`
        /// when importing or caching a `.vrm` into another directory (e.g. wardrobe slots or custom avatar cache).
        /// </summary>
        public static bool CopySidecarAlongsideVrm(string sourceVrmPath, string destVrmPath)
        {
            if (string.IsNullOrWhiteSpace(sourceVrmPath) || string.IsNullOrWhiteSpace(destVrmPath)) return false;
            if (PathSecurityHelper.IsUncOrDevicePath(sourceVrmPath) || PathSecurityHelper.IsUncOrDevicePath(destVrmPath))
            {
                return false;
            }
            if (!TryFindManifestForVrmPath(sourceVrmPath, out string srcManifest, out string srcSidecarDir))
            {
                return false;
            }

            try
            {
                string srcVrmDir = Path.GetFullPath(Path.GetDirectoryName(Path.GetFullPath(sourceVrmPath)));
                string dstVrmDir = Path.GetFullPath(Path.GetDirectoryName(Path.GetFullPath(destVrmPath)));
                if (PathSecurityHelper.HasReparsePointInPath(srcVrmDir) ||
                    PathSecurityHelper.HasReparsePointInPath(dstVrmDir) ||
                    PathSecurityHelper.HasReparsePointInPath(srcManifest))
                {
                    return false;
                }

                if (string.Equals(srcVrmDir, dstVrmDir, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                var manifestInfo = new FileInfo(srcManifest);
                if (manifestInfo.Length <= 0L || manifestInfo.Length > MaxManifestBytes)
                {
                    Debug.LogWarning($"[StudioUrpSidecar] Refused to copy oversized sidecar manifest '{srcManifest}' ({manifestInfo.Length} bytes).");
                    return false;
                }

                Directory.CreateDirectory(dstVrmDir);
                string dstManifest = Path.Combine(dstVrmDir, ManifestFileName);
                if (PathSecurityHelper.HasReparsePointInPath(dstManifest))
                {
                    return false;
                }
                File.Copy(srcManifest, dstManifest, overwrite: true);

                if (Directory.Exists(srcSidecarDir) &&
                    !string.Equals(srcSidecarDir.TrimEnd(Path.DirectorySeparatorChar), srcVrmDir.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                {
                    if (PathSecurityHelper.HasReparsePointInPath(srcSidecarDir))
                    {
                        return false;
                    }
                    string dstSidecarDir = Path.Combine(dstVrmDir, DefaultSidecarSubdirName);
                    if (PathSecurityHelper.HasReparsePointInPath(dstSidecarDir))
                    {
                        return false;
                    }
                    int copiedFiles = 0;
                    int copiedDirs = 0;
                    long copiedBytes = manifestInfo.Length;
                    CopyDirectoryRecursiveBounded(
                        srcSidecarDir,
                        dstSidecarDir,
                        depth: 0,
                        ref copiedFiles,
                        ref copiedDirs,
                        ref copiedBytes);
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[StudioUrpSidecar] Could not copy sidecar alongside '{destVrmPath}': {ex.Message}");
                return false;
            }
        }

        private static void CopyDirectoryRecursiveBounded(
            string srcDir,
            string dstDir,
            int depth,
            ref int copiedFiles,
            ref int copiedDirs,
            ref long copiedBytes)
        {
            if (depth > MaxSidecarCopyDepth || copiedDirs >= MaxSidecarCopyDirCount) return;
            if (PathSecurityHelper.IsUncOrDevicePath(srcDir) || PathSecurityHelper.HasReparsePointInPath(srcDir))
            {
                return;
            }
            var srcDirInfo = new DirectoryInfo(srcDir);
            if (!srcDirInfo.Exists || (srcDirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return;
            }
            if (PathSecurityHelper.HasReparsePointInPath(dstDir))
            {
                return;
            }

            copiedDirs++;
            Directory.CreateDirectory(dstDir);
            string[] files = Directory.GetFiles(srcDir);
            for (int i = 0; i < files.Length; i++)
            {
                if (copiedFiles >= MaxSidecarCopyFileCount) break;
                string srcFile = files[i];
                if (PathSecurityHelper.HasReparsePointInPath(srcFile)) continue;

                string ext = Path.GetExtension(srcFile);
                if (string.IsNullOrEmpty(ext) || !AllowedSidecarCopyExtensions.Contains(ext))
                {
                    continue;
                }

                var fi = new FileInfo(srcFile);
                if (!fi.Exists || (fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (fi.Length < 0L || fi.Length > MaxSidecarCopyTotalBytes || copiedBytes + fi.Length > MaxSidecarCopyTotalBytes)
                {
                    continue;
                }

                string dstFile = Path.Combine(dstDir, Path.GetFileName(srcFile));
                if (PathSecurityHelper.HasReparsePointInPath(dstFile)) continue;

                File.Copy(srcFile, dstFile, overwrite: true);
                copiedFiles++;
                copiedBytes += fi.Length;
            }

            if (depth >= MaxSidecarCopyDepth || copiedDirs >= MaxSidecarCopyDirCount) return;
            string[] subdirs = Directory.GetDirectories(srcDir);
            for (int i = 0; i < subdirs.Length; i++)
            {
                if (copiedFiles >= MaxSidecarCopyFileCount ||
                    copiedDirs >= MaxSidecarCopyDirCount ||
                    copiedBytes >= MaxSidecarCopyTotalBytes)
                {
                    break;
                }
                string sub = subdirs[i];
                var subInfo = new DirectoryInfo(sub);
                if (!subInfo.Exists || (subInfo.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (PathSecurityHelper.HasReparsePointInPath(sub)) continue;

                CopyDirectoryRecursiveBounded(
                    sub,
                    Path.Combine(dstDir, Path.GetFileName(sub)),
                    depth + 1,
                    ref copiedFiles,
                    ref copiedDirs,
                    ref copiedBytes);
            }
        }
    }
}
