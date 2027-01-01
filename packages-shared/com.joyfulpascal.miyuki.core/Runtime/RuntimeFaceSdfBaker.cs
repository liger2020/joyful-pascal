using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum FaceSdfSourceKind
    {
        Default = 0,
        AutoBaked = 1,
        Embedded = 2,
        Sidecar = 3
    }

    /// <summary>
    /// Tracks a runtime auto-baked Face SDF Texture2D attached to an imported VRM root
    /// and guarantees deterministic GPU texture cleanup when the avatar is swapped or destroyed.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class RuntimeBakedFaceSdfBinding : MonoBehaviour
    {
        public Texture2D BakedSdfTexture { get; private set; }
        public bool UsesFullFaceUv { get; private set; }
        public string SourceHashKey { get; private set; } = string.Empty;
        public string CachedPngPath { get; private set; } = string.Empty;
        public int Resolution { get; private set; }
        public double BakeMilliseconds { get; private set; }
        public bool LoadedFromDiskCache { get; private set; }
        public bool HasBakedSdf => BakedSdfTexture != null;

        internal void Configure(
            Texture2D bakedTexture,
            bool usesFullFaceUv,
            string sourceHashKey,
            string cachedPngPath,
            int resolution,
            double bakeMilliseconds,
            bool loadedFromDiskCache)
        {
            if (BakedSdfTexture != null && BakedSdfTexture != bakedTexture)
            {
                DestroyOwnedTexture(BakedSdfTexture);
            }

            BakedSdfTexture = bakedTexture;
            UsesFullFaceUv = usesFullFaceUv;
            SourceHashKey = sourceHashKey ?? string.Empty;
            CachedPngPath = cachedPngPath ?? string.Empty;
            Resolution = resolution;
            BakeMilliseconds = bakeMilliseconds;
            LoadedFromDiskCache = loadedFromDiskCache;
        }

        public void ClearOwnedTexture()
        {
            if (BakedSdfTexture != null)
            {
                DestroyOwnedTexture(BakedSdfTexture);
                BakedSdfTexture = null;
            }
        }

        private void OnDestroy()
        {
            ClearOwnedTexture();
        }

        private static void DestroyOwnedTexture(Texture2D tex)
        {
            if (tex == null) return;
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(tex);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }
    }

    /// <summary>
    /// Pure-managed runtime Face SDF baker for arbitrary imported VRMs.
    /// Rasterizes head-local face triangles into UV space, applies a 2-pass O(W*H)
    /// Felzenszwalb-Huttenlocher squared Euclidean Distance Transform across horizontal
    /// light azimuth sweeps, generates cheek/nose blush (G) and forehead bang-shadow (B) masks,
    /// and caches the resulting linear PNG under %LOCALAPPDATA% without ever mutating any VRM file.
    /// </summary>
    public static class RuntimeFaceSdfBaker
    {
        public const int DefaultResolution = 256;
        public const int MinResolution = 32;
        public const int MaxResolution = 512;
        public const int DefaultAzimuthSlices = 36;
        public const int DefaultGutterDilationPx = 4;
        public const int MaxCachedFiles = 64;
        public const long MaxCachedPngBytes = 4L * 1024L * 1024L;
        public const string CacheSubdirName = "vrm_sdf_cache";
        public const string BakedTextureName = "MiyukiRuntimeBakedFaceSdf";

        private const float InfSq = 1e12f;

        /// <summary>
        /// Exact O(N) Felzenszwalb-Huttenlocher 1D squared Euclidean distance transform.
        /// </summary>
        public static void Edt1D(float[] f, float[] outDist, int[] v, float[] z, int n)
        {
            if (n <= 0) return;
            int k = 0;
            v[0] = 0;
            z[0] = float.NegativeInfinity;
            z[1] = float.PositiveInfinity;

            for (int q = 1; q < n; q++)
            {
                float fq = (float.IsNaN(f[q]) || float.IsInfinity(f[q])) ? InfSq : f[q];
                float s;
                while (true)
                {
                    int r = v[k];
                    float fr = (float.IsNaN(f[r]) || float.IsInfinity(f[r])) ? InfSq : f[r];
                    s = ((fq + (float)q * q) - (fr + (float)r * r)) / (2f * (q - r));
                    if (k > 0 && s <= z[k])
                    {
                        k--;
                    }
                    else
                    {
                        break;
                    }
                }
                k++;
                v[k] = q;
                z[k] = s;
                z[k + 1] = float.PositiveInfinity;
            }

            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q)
                {
                    k++;
                }
                float d = q - v[k];
                float fvk = (float.IsNaN(f[v[k]]) || float.IsInfinity(f[v[k]])) ? InfSq : f[v[k]];
                outDist[q] = d * d + fvk;
            }
        }

        private static void ComputeEdt2DSquared(
            bool[] mask,
            bool invertMask,
            int res,
            float[] tmpRow,
            float[] tmpOut,
            float[] intermediate,
            float[] outSq,
            int[] vBuf,
            float[] zBuf)
        {
            for (int y = 0; y < res; y++)
            {
                int rowOff = y * res;
                for (int x = 0; x < res; x++)
                {
                    bool inside = mask[rowOff + x] ^ invertMask;
                    tmpRow[x] = inside ? 0f : InfSq;
                }
                Edt1D(tmpRow, tmpOut, vBuf, zBuf, res);
                Array.Copy(tmpOut, 0, intermediate, rowOff, res);
            }

            for (int x = 0; x < res; x++)
            {
                for (int y = 0; y < res; y++)
                {
                    tmpRow[y] = intermediate[y * res + x];
                }
                Edt1D(tmpRow, tmpOut, vBuf, zBuf, res);
                for (int y = 0; y < res; y++)
                {
                    outSq[y * res + x] = tmpOut[y];
                }
            }
        }

        /// <summary>
        /// Deterministic synthetic hemisphere + nose ridge bake matching
        /// tests/golden/u4_sdf_microcrease_shaderlab_vectors.json.
        /// </summary>
        public static Color32[] BakeSyntheticHemisphere(
            int resolution = 64,
            int azimuthSlices = DefaultAzimuthSlices)
        {
            int res = Mathf.Clamp(resolution, MinResolution, MaxResolution);
            int slices = Mathf.Clamp(azimuthSlices, 8, 72);
            int total = res * res;

            var nxGrid = new float[total];
            var nyGrid = new float[total];
            var nzGrid = new float[total];
            var normX = new float[total];
            var normY = new float[total];

            for (int py = 0; py < res; py++)
            {
                float v = (py + 0.5f) / res;
                float phi = (v - 0.5f) * 0.85f * Mathf.PI;
                float cosPhi = Mathf.Cos(phi);
                float sinPhi = Mathf.Sin(phi);
                int rowOff = py * res;

                for (int px = 0; px < res; px++)
                {
                    float u = (px + 0.5f) / res;
                    float theta = (u - 0.5f) * Mathf.PI;
                    float x = Mathf.Sin(theta) * cosPhi;
                    float y = sinPhi;
                    float z = Mathf.Cos(theta) * cosPhi;

                    float du = (u - 0.5f) / 0.055f;
                    float dv = (v - 0.45f) / 0.14f;
                    float nose = Mathf.Exp(-0.5f * (du * du + dv * dv));

                    float pnx = x + (u - 0.5f) * nose * 0.85f;
                    float pny = y * 0.25f;
                    float pnz = Mathf.Max(0.05f, z + nose * 0.22f);
                    float inv = 1f / Mathf.Sqrt(pnx * pnx + pny * pny + pnz * pnz);

                    int idx = rowOff + px;
                    nxGrid[idx] = pnx * inv;
                    nyGrid[idx] = pny * inv;
                    nzGrid[idx] = pnz * inv;
                    normX[idx] = (u - 0.5f) * 2f;
                    normY[idx] = v;
                }
            }

            return IntegrateAzimuthSdf(nxGrid, nyGrid, nzGrid, normX, normY, res, slices);
        }

        /// <summary>
        /// Pure-CPU triangle-mesh Face SDF baker in head-local coordinates (+X = headRight, +Y = headUp, +Z = headFwd).
        /// </summary>
        public static Color32[] BakeFromTriangles(
            Vector3[] headLocalPositions,
            Vector3[] headLocalNormals,
            Vector2[] faceUvs,
            int[] triangleIndices,
            int resolution = DefaultResolution,
            int azimuthSlices = DefaultAzimuthSlices,
            int gutterDilationPx = DefaultGutterDilationPx)
        {
            int res = Mathf.Clamp(resolution, MinResolution, MaxResolution);
            int slices = Mathf.Clamp(azimuthSlices, 8, 72);
            int dilate = Mathf.Clamp(gutterDilationPx, 0, 12);

            if (headLocalPositions == null || headLocalNormals == null || faceUvs == null ||
                triangleIndices == null || triangleIndices.Length < 3 ||
                headLocalPositions.Length != headLocalNormals.Length ||
                headLocalPositions.Length != faceUvs.Length)
            {
                return BakeSyntheticHemisphere(res, slices);
            }

            int total = res * res;
            var nxGrid = new float[total];
            var nyGrid = new float[total];
            var nzGrid = new float[total];
            var posX = new float[total];
            var posY = new float[total];
            var bestZ = new float[total];
            var covered = new bool[total];
            for (int i = 0; i < total; i++) bestZ[i] = float.NegativeInfinity;

            int validTexels = 0;
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            int vertCount = headLocalPositions.Length;

            for (int t = 0; t + 2 < triangleIndices.Length; t += 3)
            {
                int i0 = triangleIndices[t];
                int i1 = triangleIndices[t + 1];
                int i2 = triangleIndices[t + 2];
                if ((uint)i0 >= (uint)vertCount || (uint)i1 >= (uint)vertCount || (uint)i2 >= (uint)vertCount)
                {
                    continue;
                }

                Vector2 uv0 = faceUvs[i0];
                Vector2 uv1 = faceUvs[i1];
                Vector2 uv2 = faceUvs[i2];

                float x0 = uv0.x * res, y0 = uv0.y * res;
                float x1 = uv1.x * res, y1 = uv1.y * res;
                float x2 = uv2.x * res, y2 = uv2.y * res;

                float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
                if (Mathf.Abs(area) < 1e-6f) continue;
                float invArea = 1f / area;

                int bbMinX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, Mathf.Min(x1, x2))));
                int bbMaxX = Mathf.Min(res - 1, Mathf.CeilToInt(Mathf.Max(x0, Mathf.Max(x1, x2))));
                int bbMinY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, Mathf.Min(y1, y2))));
                int bbMaxY = Mathf.Min(res - 1, Mathf.CeilToInt(Mathf.Max(y0, Mathf.Max(y1, y2))));

                Vector3 p0 = headLocalPositions[i0], p1 = headLocalPositions[i1], p2 = headLocalPositions[i2];
                Vector3 n0 = headLocalNormals[i0], n1 = headLocalNormals[i1], n2 = headLocalNormals[i2];

                for (int py = bbMinY; py <= bbMaxY; py++)
                {
                    float cy = py + 0.5f;
                    int rowOff = py * res;
                    for (int px = bbMinX; px <= bbMaxX; px++)
                    {
                        float cx = px + 0.5f;
                        float w0 = ((x1 - cx) * (y2 - cy) - (x2 - cx) * (y1 - cy)) * invArea;
                        float w1 = ((x2 - cx) * (y0 - cy) - (x0 - cx) * (y2 - cy)) * invArea;
                        float w2 = 1f - w0 - w1;
                        if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f) continue;

                        Vector3 p = p0 * w0 + p1 * w1 + p2 * w2;
                        int idx = rowOff + px;
                        if (covered[idx] && p.z <= bestZ[idx]) continue;

                        Vector3 n = n0 * w0 + n1 * w1 + n2 * w2;
                        float pnx = n.x;
                        float pny = n.y * 0.25f;
                        float pnz = n.z;
                        float lenSq = pnx * pnx + pny * pny + pnz * pnz;
                        if (lenSq < 1e-8f)
                        {
                            pnx = 0f;
                            pny = 0f;
                            pnz = 1f;
                        }
                        else
                        {
                            float inv = 1f / Mathf.Sqrt(lenSq);
                            pnx *= inv;
                            pny *= inv;
                            pnz *= inv;
                        }

                        if (!covered[idx]) validTexels++;
                        covered[idx] = true;
                        bestZ[idx] = p.z;
                        nxGrid[idx] = pnx;
                        nyGrid[idx] = pny;
                        nzGrid[idx] = pnz;
                        posX[idx] = p.x;
                        posY[idx] = p.y;

                        if (p.x < minX) minX = p.x;
                        if (p.x > maxX) maxX = p.x;
                        if (p.y < minY) minY = p.y;
                        if (p.y > maxY) maxY = p.y;
                    }
                }
            }

            if (validTexels < Mathf.Max(16, total / 64))
            {
                return BakeSyntheticHemisphere(res, slices);
            }

            // Gutter dilation eliminates UV island boundary dark halos
            if (dilate > 0)
            {
                var nextCovered = new bool[total];
                var nextNx = new float[total];
                var nextNy = new float[total];
                var nextNz = new float[total];
                var nextPx = new float[total];
                var nextPy = new float[total];

                for (int pass = 0; pass < dilate; pass++)
                {
                    Array.Copy(covered, nextCovered, total);
                    Array.Copy(nxGrid, nextNx, total);
                    Array.Copy(nyGrid, nextNy, total);
                    Array.Copy(nzGrid, nextNz, total);
                    Array.Copy(posX, nextPx, total);
                    Array.Copy(posY, nextPy, total);

                    for (int y = 0; y < res; y++)
                    {
                        int rowOff = y * res;
                        for (int x = 0; x < res; x++)
                        {
                            int idx = rowOff + x;
                            if (covered[idx]) continue;

                            float sumNx = 0f, sumNy = 0f, sumNz = 0f, sumPx = 0f, sumPy = 0f;
                            int count = 0;
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                int nyIdx = y + dy;
                                if ((uint)nyIdx >= (uint)res) continue;
                                int nRow = nyIdx * res;
                                for (int dx = -1; dx <= 1; dx++)
                                {
                                    int nxIdx = x + dx;
                                    if ((uint)nxIdx >= (uint)res) continue;
                                    int nb = nRow + nxIdx;
                                    if (!covered[nb]) continue;
                                    sumNx += nxGrid[nb];
                                    sumNy += nyGrid[nb];
                                    sumNz += nzGrid[nb];
                                    sumPx += posX[nb];
                                    sumPy += posY[nb];
                                    count++;
                                }
                            }
                            if (count > 0)
                            {
                                float invC = 1f / count;
                                float ax = sumNx * invC;
                                float ay = sumNy * invC;
                                float az = sumNz * invC;
                                float l = Mathf.Sqrt(ax * ax + ay * ay + az * az);
                                if (l > 1e-5f) { ax /= l; ay /= l; az /= l; }
                                else { ax = 0f; ay = 0f; az = 1f; }
                                nextCovered[idx] = true;
                                nextNx[idx] = ax;
                                nextNy[idx] = ay;
                                nextNz[idx] = az;
                                nextPx[idx] = sumPx * invC;
                                nextPy[idx] = sumPy * invC;
                            }
                        }
                    }

                    Array.Copy(nextCovered, covered, total);
                    Array.Copy(nextNx, nxGrid, total);
                    Array.Copy(nextNy, nyGrid, total);
                    Array.Copy(nextNz, nzGrid, total);
                    Array.Copy(nextPx, posX, total);
                    Array.Copy(nextPy, posY, total);
                }
            }

            // Fill remaining uncovered background pixels with clean hemisphere fallback normal
            float halfSpanX = Mathf.Max(1e-4f, Mathf.Max(Mathf.Abs(minX), Mathf.Abs(maxX)));
            float spanY = Mathf.Max(1e-4f, maxY - minY);
            var normX = new float[total];
            var normY = new float[total];

            for (int y = 0; y < res; y++)
            {
                float v = (y + 0.5f) / res;
                int rowOff = y * res;
                for (int x = 0; x < res; x++)
                {
                    float u = (x + 0.5f) / res;
                    int idx = rowOff + x;
                    if (covered[idx])
                    {
                        normX[idx] = Mathf.Clamp(posX[idx] / halfSpanX, -1f, 1f);
                        normY[idx] = Mathf.Clamp01((posY[idx] - minY) / spanY);
                    }
                    else
                    {
                        float theta = (u - 0.5f) * Mathf.PI;
                        nxGrid[idx] = Mathf.Sin(theta);
                        nyGrid[idx] = 0f;
                        nzGrid[idx] = Mathf.Cos(theta);
                        normX[idx] = (u - 0.5f) * 2f;
                        normY[idx] = v;
                    }
                }
            }

            return IntegrateAzimuthSdf(nxGrid, nyGrid, nzGrid, normX, normY, res, slices);
        }

        private static Color32[] IntegrateAzimuthSdf(
            float[] nxGrid,
            float[] nyGrid,
            float[] nzGrid,
            float[] normX,
            float[] normY,
            int res,
            int slices)
        {
            int total = res * res;
            var accum = new float[total];
            var litMask = new bool[total];
            var distToShadowSq = new float[total];
            var distToLitSq = new float[total];
            var intermediate = new float[total];
            var tmpRow = new float[res];
            var tmpOut = new float[res];
            var vBuf = new int[res];
            var zBuf = new float[res + 1];

            float bandPx = Mathf.Max(2f, res * 0.09f);
            float invBand = 0.5f / bandPx;

            for (int s = 0; s < slices; s++)
            {
                float ang = (s + 0.5f) / slices * Mathf.PI;
                float lx = Mathf.Sin(ang);
                float lz = Mathf.Cos(ang);

                for (int i = 0; i < total; i++)
                {
                    litMask[i] = (nxGrid[i] * lx + nzGrid[i] * lz) >= 0f;
                }

                // Distance from lit pixel to nearest shadow pixel (invertMask = true marks shadow as 0)
                ComputeEdt2DSquared(litMask, true, res, tmpRow, tmpOut, intermediate, distToShadowSq, vBuf, zBuf);
                // Distance from shadow pixel to nearest lit pixel (invertMask = false marks lit as 0)
                ComputeEdt2DSquared(litMask, false, res, tmpRow, tmpOut, intermediate, distToLitSq, vBuf, zBuf);

                for (int i = 0; i < total; i++)
                {
                    float sd = litMask[i]
                        ? Mathf.Sqrt(distToShadowSq[i])
                        : -Mathf.Sqrt(distToLitSq[i]);
                    accum[i] += Mathf.Clamp01(0.5f + sd * invBand);
                }
            }

            float invSlices = 1f / slices;
            var pixels = new Color32[total];
            for (int i = 0; i < total; i++)
            {
                float litProb = accum[i] * invSlices;
                float r = Mathf.Clamp(0.06f + 0.90f * litProb, 0.02f, 0.98f);

                float ax = Mathf.Abs(normX[i]);
                float vy = normY[i];
                float dxCheek = (ax - 0.44f) / 0.22f;
                float dyCheek = (vy - 0.42f) / 0.11f;
                float cheekG = Mathf.Exp(-0.5f * (dxCheek * dxCheek + dyCheek * dyCheek));
                float dxNose = ax / 0.14f;
                float dyNose = (vy - 0.46f) / 0.06f;
                float noseG = 0.45f * Mathf.Exp(-0.5f * (dxNose * dxNose + dyNose * dyNose));
                float g = Mathf.Clamp01(cheekG + noseG);

                float foreheadB = Mathf.Clamp01((vy - 0.56f) / 0.24f);
                float templeB = Mathf.Clamp01((ax - 0.55f) / 0.35f) * Mathf.Clamp01((vy - 0.44f) / 0.22f);
                float b = Mathf.Clamp01(Mathf.Max(foreheadB, templeB * 0.78f));

                pixels[i] = new Color32(
                    (byte)Mathf.RoundToInt(r * 255f),
                    (byte)Mathf.RoundToInt(g * 255f),
                    (byte)Mathf.RoundToInt(b * 255f),
                    255);
            }

            return pixels;
        }

        /// <summary>
        /// Bakes (or loads from %LOCALAPPDATA% cache) a linear Face SDF map for an imported custom VRM
        /// and attaches RuntimeBakedFaceSdfBinding to avatarRoot. Never mutates any VRM file.
        /// </summary>
        public static bool TryBakeFaceSdfForAvatar(
            GameObject avatarRoot,
            string cacheKeyHint,
            string storageRootOverride,
            out RuntimeBakedFaceSdfBinding binding,
            out string statusMessage,
            int resolution = DefaultResolution,
            bool forceRebake = false)
        {
            binding = null;
            statusMessage = string.Empty;
            if (avatarRoot == null)
            {
                statusMessage = "Avatar root is null.";
                return false;
            }

            int res = Mathf.Clamp(resolution, MinResolution, MaxResolution);
            var sw = Stopwatch.StartNew();

            if (!TryLocateFaceMesh(avatarRoot, out Renderer faceRenderer, out Mesh faceMesh, out int faceSubMeshIndex))
            {
                statusMessage = "No face mesh found on avatar.";
                return false;
            }

            Vector4 uvSO = MiyukiMToonPolishUtility.DetectFaceUvScaleOffset(faceMesh, faceSubMeshIndex);
            bool usesFullUv = Mathf.Approximately(uvSO.x, 1f) && Mathf.Approximately(uvSO.y, 1f);
            string hashKey = ComputeSafeHashKey(cacheKeyHint, faceMesh, faceSubMeshIndex, res);

            string cachePngPath = TryResolveSafeCachePngPath(storageRootOverride, hashKey);
            if (!forceRebake && !string.IsNullOrEmpty(cachePngPath) && TryLoadCachedSdfPng(cachePngPath, res, out Texture2D cachedTex))
            {
                sw.Stop();
                binding = GetOrAttachBinding(avatarRoot);
                binding.Configure(cachedTex, usesFullUv, hashKey, cachePngPath, res, sw.Elapsed.TotalMilliseconds, loadedFromDiskCache: true);
                statusMessage = $"Loaded cached Face SDF ({res}px) in {sw.Elapsed.TotalMilliseconds:F0} ms.";
                return true;
            }

            Color32[] pixels = BakeFaceMeshPixels(avatarRoot, faceRenderer, faceMesh, faceSubMeshIndex, uvSO, res);
            var tex = new Texture2D(res, res, TextureFormat.RGBA32, mipChain: false, linear: true)
            {
                name = BakedTextureName,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

            if (!string.IsNullOrEmpty(cachePngPath))
            {
                TrySaveCachedSdfPng(cachePngPath, tex);
            }
            // Free duplicate CPU pixel copy now that optional PNG export has completed
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);

            sw.Stop();
            binding = GetOrAttachBinding(avatarRoot);
            binding.Configure(tex, usesFullUv, hashKey, cachePngPath ?? string.Empty, res, sw.Elapsed.TotalMilliseconds, loadedFromDiskCache: false);
            statusMessage = $"Auto-baked Face SDF ({res}px) in {sw.Elapsed.TotalMilliseconds:F0} ms.";
            return true;
        }

        /// <summary>
        /// Resolves the active Face SDF source priority: Sidecar -> Embedded -> AutoBaked -> Default.
        /// </summary>
        public static FaceSdfSourceKind ResolveActiveFaceSdfSource(GameObject avatarRoot, out string sourceLabel)
        {
            sourceLabel = "Default";
            if (avatarRoot == null) return FaceSdfSourceKind.Default;

            var sidecar = avatarRoot.GetComponent<StudioUrpSidecarBinding>();
            if (sidecar != null && sidecar.FaceSdfTexture != null)
            {
                sourceLabel = sidecar.Used16BitFaceSdf ? "Sidecar (16-bit)" : "Sidecar";
                return FaceSdfSourceKind.Sidecar;
            }

            if (TryLocateFaceMesh(avatarRoot, out Renderer faceRenderer, out Mesh faceMesh, out int faceSubMeshIndex))
            {
                var mats = faceRenderer.sharedMaterials;
                Material faceMat = (mats != null && faceSubMeshIndex >= 0 && faceSubMeshIndex < mats.Length) ? mats[faceSubMeshIndex] : null;
                Vector4 uvSO = MiyukiMToonPolishUtility.DetectFaceUvScaleOffset(faceMesh, faceSubMeshIndex);
                bool fullUv = Mathf.Approximately(uvSO.x, 1f) && Mathf.Approximately(uvSO.y, 1f);
                if (faceMat != null)
                {
                    Texture curSdf = faceMat.HasProperty("_FaceSdfMap") ? faceMat.GetTexture("_FaceSdfMap") : null;
                    if (curSdf != null &&
                        !string.Equals(curSdf.name, "MiyukiFaceSdfMap", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(curSdf.name, BakedTextureName, StringComparison.OrdinalIgnoreCase))
                    {
                        sourceLabel = "Embedded";
                        return FaceSdfSourceKind.Embedded;
                    }
                    Texture embedded = MiyukiMToonPolishUtility.FindEmbeddedFaceSdfTexture(
                        faceMat,
                        MiyukiMToonPolishUtility.FindAvatarRuntimeGltfTextures(avatarRoot),
                        fullUv);
                    if (embedded != null && !string.Equals(embedded.name, BakedTextureName, StringComparison.OrdinalIgnoreCase))
                    {
                        sourceLabel = "Embedded";
                        return FaceSdfSourceKind.Embedded;
                    }
                }
            }

            var baked = avatarRoot.GetComponent<RuntimeBakedFaceSdfBinding>();
            if (baked != null && baked.HasBakedSdf)
            {
                sourceLabel = $"Auto-Baked ({baked.Resolution}px)";
                return FaceSdfSourceKind.AutoBaked;
            }

            sourceLabel = "Default";
            return FaceSdfSourceKind.Default;
        }

        private static Color32[] BakeFaceMeshPixels(
            GameObject avatarRoot,
            Renderer faceRenderer,
            Mesh faceMesh,
            int faceSubMeshIndex,
            Vector4 uvSO,
            int res)
        {
            if (faceMesh == null || !faceMesh.isReadable)
            {
                return BakeSyntheticHemisphere(res, DefaultAzimuthSlices);
            }

            var verts = faceMesh.vertices;
            var norms = faceMesh.normals;
            var uvs = faceMesh.uv;
            if (verts == null || norms == null || uvs == null ||
                verts.Length == 0 || norms.Length != verts.Length || uvs.Length != verts.Length)
            {
                return BakeSyntheticHemisphere(res, DefaultAzimuthSlices);
            }

            int[] tris = (faceSubMeshIndex >= 0 && faceSubMeshIndex < faceMesh.subMeshCount)
                ? faceMesh.GetTriangles(faceSubMeshIndex)
                : faceMesh.triangles;
            if (tris == null || tris.Length < 3)
            {
                return BakeSyntheticHemisphere(res, DefaultAzimuthSlices);
            }

            Transform headTf = ResolveHeadTransform(avatarRoot);
            Matrix4x4 meshToHead = ResolveBindPoseMeshToHeadMatrix(avatarRoot, faceRenderer, faceMesh, headTf);

            var localPos = new Vector3[verts.Length];
            var localNorm = new Vector3[verts.Length];
            var faceUvs = new Vector2[verts.Length];

            for (int i = 0; i < verts.Length; i++)
            {
                localPos[i] = meshToHead.MultiplyPoint3x4(verts[i]);
                Vector3 n = meshToHead.MultiplyVector(norms[i]);
                localNorm[i] = n.sqrMagnitude > 1e-8f ? n.normalized : Vector3.forward;
                faceUvs[i] = new Vector2(
                    Mathf.Clamp01(uvs[i].x * uvSO.x + uvSO.z),
                    Mathf.Clamp01(uvs[i].y * uvSO.y + uvSO.w));
            }

            return BakeFromTriangles(localPos, localNorm, faceUvs, tris, res, DefaultAzimuthSlices, DefaultGutterDilationPx);
        }

        private static Matrix4x4 ResolveBindPoseMeshToHeadMatrix(
            GameObject avatarRoot,
            Renderer faceRenderer,
            Mesh faceMesh,
            Transform headTf)
        {
            // For SkinnedMeshRenderer, sharedMesh vertices live in bind pose, NOT animated world pose.
            // Use mesh.bindposes[headBoneIndex] directly so re-baking during seated/ASMR/dance animations stays undistorted.
            if (faceRenderer is SkinnedMeshRenderer smr && headTf != null && faceMesh != null)
            {
                Transform[] bones = smr.bones;
                Matrix4x4[] bindposes = faceMesh.bindposes;
                if (bones != null && bindposes != null && bones.Length == bindposes.Length)
                {
                    for (int i = 0; i < bones.Length; i++)
                    {
                        if (bones[i] == headTf)
                        {
                            return bindposes[i];
                        }
                    }
                }
                // Bind-pose fallback without live animated head rotation
                Bounds b = faceMesh.bounds;
                return Matrix4x4.Translate(-b.center);
            }

            Matrix4x4 meshToWorld = faceRenderer != null ? faceRenderer.transform.localToWorldMatrix : avatarRoot.transform.localToWorldMatrix;
            Matrix4x4 worldToHead = headTf != null ? headTf.worldToLocalMatrix : avatarRoot.transform.worldToLocalMatrix;
            return worldToHead * meshToWorld;
        }

        private static bool TryLocateFaceMesh(GameObject avatarRoot, out Renderer faceRenderer, out Mesh faceMesh, out int faceSubMeshIndex)
        {
            faceRenderer = null;
            faceMesh = null;
            faceSubMeshIndex = 0;

            Renderer fallbackRend = null;
            Mesh fallbackMesh = null;
            int fallbackSub = 0;

            var renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null || ModularWardrobeLayerManager.IsInsideModularLayerSubtree(rend.transform, avatarRoot.transform)) continue;

                Mesh m = null;
                if (rend is SkinnedMeshRenderer smr) m = smr.sharedMesh;
                else if (rend.TryGetComponent(out MeshFilter mf)) m = mf.sharedMesh;
                if (m == null) continue;

                string rName = (rend.name ?? string.Empty).ToLowerInvariant();
                var mats = rend.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null) continue;
                    string mName = (mat.name ?? string.Empty).ToLowerInvariant();
                    bool isExcluded =
                        mName.Contains("hair") || mName.Contains("eye") || mName.Contains("lash") ||
                        mName.Contains("brow") || mName.Contains("mouth") || mName.Contains("blush") ||
                        mName.Contains("highlight") || mName.Contains("teeth") || mName.Contains("tooth") ||
                        mName.Contains("tongue") || mName.Contains("sclera") || mName.Contains("cornea") ||
                        mName.Contains("tear") || mName.Contains("lip");
                    if (isExcluded) continue;

                    if (mName.Contains("face") || (rName.Contains("face") && mName.Contains("skin")))
                    {
                        faceRenderer = rend;
                        faceMesh = m;
                        faceSubMeshIndex = i;
                        return true;
                    }
                    if (fallbackRend == null && rName.Contains("face"))
                    {
                        fallbackRend = rend;
                        fallbackMesh = m;
                        fallbackSub = i;
                    }
                }
            }

            if (fallbackRend != null)
            {
                faceRenderer = fallbackRend;
                faceMesh = fallbackMesh;
                faceSubMeshIndex = fallbackSub;
                return true;
            }
            return false;
        }

        private static Transform ResolveHeadTransform(GameObject avatarRoot)
        {
            var anim = avatarRoot.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.isHuman)
            {
                Transform h = anim.GetBoneTransform(HumanBodyBones.Head);
                if (h != null) return h;
            }
            var transforms = avatarRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                if (transforms[i] != null &&
                    string.Equals(transforms[i].name, "Head", StringComparison.OrdinalIgnoreCase))
                {
                    return transforms[i];
                }
            }
            return avatarRoot.transform;
        }

        private static RuntimeBakedFaceSdfBinding GetOrAttachBinding(GameObject avatarRoot)
        {
            var binding = avatarRoot.GetComponent<RuntimeBakedFaceSdfBinding>();
            return binding != null ? binding : avatarRoot.AddComponent<RuntimeBakedFaceSdfBinding>();
        }

        public static string ComputeSafeHashKey(string cacheKeyHint, Mesh mesh, int subMeshIndex, int resolution)
        {
            var sb = new StringBuilder(128);
            sb.Append("u4sdf_v1|");
            sb.Append(cacheKeyHint ?? string.Empty);
            sb.Append('|');
            if (mesh != null)
            {
                sb.Append(mesh.name ?? string.Empty);
                sb.Append('|');
                sb.Append(mesh.vertexCount);
                sb.Append('|');
                sb.Append(mesh.subMeshCount);
                sb.Append('|');
                Bounds b = mesh.bounds;
                sb.AppendFormat(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "{0:F4},{1:F4},{2:F4}",
                    b.size.x, b.size.y, b.size.z);
            }
            sb.Append('|').Append(subMeshIndex).Append('|').Append(resolution);

            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
            var hex = new StringBuilder(16);
            for (int i = 0; i < 8; i++)
            {
                hex.Append(hash[i].ToString("x2"));
            }
            return hex.ToString();
        }

        public static string TryResolveSafeCachePngPath(string storageRootOverride, string safeHashKey)
        {
            if (string.IsNullOrWhiteSpace(safeHashKey)) return null;
            for (int i = 0; i < safeHashKey.Length; i++)
            {
                char c = safeHashKey[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!ok) return null;
            }

            string baseRoot = !string.IsNullOrWhiteSpace(storageRootOverride)
                ? storageRootOverride
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "JoyfulPascal",
                    "MiyukiDesktop");

            if (string.IsNullOrWhiteSpace(baseRoot) || !Path.IsPathRooted(baseRoot) || PathSecurityHelper.IsUncOrDevicePath(baseRoot))
            {
                return null;
            }

            try
            {
                string fullRoot = Path.GetFullPath(baseRoot);
                string normRoot = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (PathSecurityHelper.HasReparsePointInPath(fullRoot)) return null;

                string cacheDir = Path.Combine(fullRoot, CacheSubdirName);
                string fullCacheDir = Path.GetFullPath(cacheDir);
                string normCacheDir = fullCacheDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!normCacheDir.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase)) return null;
                if (PathSecurityHelper.HasReparsePointInPath(fullCacheDir)) return null;

                string filePath = Path.GetFullPath(Path.Combine(fullCacheDir, safeHashKey + ".png"));
                if (!filePath.StartsWith(normCacheDir, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                if (PathSecurityHelper.HasReparsePointInPath(filePath)) return null;
                return filePath;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool TryLoadCachedSdfPng(string pngPath, int expectedRes, out Texture2D tex)
        {
            tex = null;
            try
            {
                if (!File.Exists(pngPath) || PathSecurityHelper.HasReparsePointInPath(pngPath)) return false;
                var info = new FileInfo(pngPath);
                if (info.Length <= 24 || info.Length > MaxCachedPngBytes) return false;
                byte[] bytes = File.ReadAllBytes(pngPath);
                if (!StudioUrpSidecarIngestUtility.TryReadImageHeaderDimensions(bytes, out int w, out int h)) return false;
                if (w != expectedRes || h != expectedRes) return false;

                var loaded = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: true)
                {
                    name = BakedTextureName,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                if (!loaded.LoadImage(bytes, markNonReadable: true))
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(loaded);
                    else UnityEngine.Object.DestroyImmediate(loaded);
                    return false;
                }
                tex = loaded;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void TrySaveCachedSdfPng(string pngPath, Texture2D tex)
        {
            if (string.IsNullOrEmpty(pngPath) || tex == null) return;
            string tmp = pngPath + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                string dir = Path.GetDirectoryName(pngPath);
                if (string.IsNullOrEmpty(dir)) return;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (PathSecurityHelper.HasReparsePointInPath(dir) ||
                    PathSecurityHelper.HasReparsePointInPath(pngPath) ||
                    PathSecurityHelper.HasReparsePointInPath(tmp))
                {
                    return;
                }

                byte[] png = tex.EncodeToPNG();
                if (png == null || png.Length == 0 || png.Length > MaxCachedPngBytes) return;

                File.WriteAllBytes(tmp, png);
                if (PathSecurityHelper.HasReparsePointInPath(pngPath)) return;
                if (File.Exists(pngPath))
                {
                    File.Replace(tmp, pngPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tmp, pngPath);
                }

                PruneCacheDirectory(dir);
            }
            catch (Exception ex)
            {
                // Disk cache is strictly optional; runtime texture remains valid in memory.
                UnityEngine.Debug.LogWarning($"[RuntimeFaceSdfBaker] SDF PNG cache write skipped: {ex.Message}");
            }
            finally
            {
                try
                {
                    if (File.Exists(tmp) && !PathSecurityHelper.HasReparsePointInPath(tmp))
                    {
                        File.Delete(tmp);
                    }
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogWarning($"[RuntimeFaceSdfBaker] SDF temp cleanup skipped: {ex.Message}");
                }
            }
        }

        private static void PruneCacheDirectory(string dir)
        {
            try
            {
                var files = new DirectoryInfo(dir).GetFiles("*.png");
                if (files.Length <= MaxCachedFiles) return;
                Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                int toDelete = files.Length - MaxCachedFiles;
                for (int i = 0; i < toDelete; i++)
                {
                    try { files[i].Delete(); } catch (Exception) { }
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
