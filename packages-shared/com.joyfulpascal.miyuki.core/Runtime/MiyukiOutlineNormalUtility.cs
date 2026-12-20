using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Computes weld-averaged smooth outline normals in Unity's actual MikkTSpace tangent frame
    /// (preserving COLOR_0.a anatomical width weights baked into shiba_miyuki.vrm).
    /// </summary>
    public static class MiyukiOutlineNormalUtility
    {
        private static readonly ConditionalWeakTable<Mesh, object> ProcessedMeshes = new ConditionalWeakTable<Mesh, object>();
        private static readonly ConditionalWeakTable<Mesh, object> PreservedAuthoredMeshes = new ConditionalWeakTable<Mesh, object>();
        private static readonly object Marker = new object();

        private readonly struct WeldKey : System.IEquatable<WeldKey>
        {
            private readonly int _x;
            private readonly int _y;
            private readonly int _z;

            public WeldKey(Vector3 p)
            {
                _x = Mathf.RoundToInt(p.x * 10000f);
                _y = Mathf.RoundToInt(p.y * 10000f);
                _z = Mathf.RoundToInt(p.z * 10000f);
            }

            public bool Equals(WeldKey other) => _x == other._x && _y == other._y && _z == other._z;
            public override bool Equals(object obj) => obj is WeldKey other && Equals(other);
            public override int GetHashCode() => (_x * 73856093) ^ (_y * 19349663) ^ (_z * 83492791);
        }

        /// <summary>
        /// Returns true when <paramref name="mesh"/> already carries pre-authored tangent-space smooth
        /// outline normals in COLOR_0.rgb (non-uniform near-unit positive-Z tangent vectors) alongside
        /// COLOR_0.a width weights (e.g. local-3d-studio v7 VRMs or pre-baked character meshes).
        /// </summary>
        public static bool HasPreAuthoredSmoothOutlineNormals(Mesh mesh)
        {
            if (mesh == null) return false;
            if (ProcessedMeshes.TryGetValue(mesh, out _))
            {
                return PreservedAuthoredMeshes.TryGetValue(mesh, out _);
            }
            if (!mesh.isReadable) return false;
            int n = mesh.vertexCount;
            if (n <= 0) return false;

            Color[] cols = mesh.colors;
            if (cols == null || cols.Length != n) return false;

            int maxSamples = Mathf.Min(n, 512);
            int step = Mathf.Max(1, n / maxSamples);
            int sampled = 0;
            int unitCount = 0;
            int posZCount = 0;
            int nonUniformRgb = 0;
            int nonGreyscaleRgb = 0;
            float sumTz = 0f;
            Color first = cols[0];

            for (int i = 0; i < n && sampled < maxSamples; i += step)
            {
                Color c = cols[i];
                float tx = c.r * 2f - 1f;
                float ty = c.g * 2f - 1f;
                float tz = c.b * 2f - 1f;
                float len = Mathf.Sqrt(tx * tx + ty * ty + tz * tz);
                if (len >= 0.78f && len <= 1.22f) unitCount++;
                if (tz > 0.05f) posZCount++;
                sumTz += tz;
                if (Mathf.Abs(c.r - first.r) > 0.025f ||
                    Mathf.Abs(c.g - first.g) > 0.025f ||
                    Mathf.Abs(c.b - first.b) > 0.025f)
                {
                    nonUniformRgb++;
                }
                if (Mathf.Abs(c.r - c.b) > 0.05f || Mathf.Abs(c.g - c.b) > 0.05f)
                {
                    nonGreyscaleRgb++;
                }
                sampled++;
            }

            if (sampled == 0) return false;
            int minNonUniform = sampled < 16 ? 1 : Mathf.CeilToInt(sampled * 0.08f);
            float meanTz = sumTz / sampled;
            return unitCount >= sampled * 0.80f &&
                   posZCount >= sampled * 0.60f &&
                   meanTz >= 0.35f &&
                   nonUniformRgb >= minNonUniform &&
                   nonGreyscaleRgb >= minNonUniform;
        }

        public static bool WasPreservedAsAuthored(Mesh mesh)
        {
            return mesh != null && PreservedAuthoredMeshes.TryGetValue(mesh, out _);
        }

        public static void EnsureTangentSpaceSmoothNormals(Mesh mesh)
        {
            if (mesh == null || !mesh.isReadable) return;
            if (ProcessedMeshes.TryGetValue(mesh, out _)) return;

            Vector3[] verts = mesh.vertices;
            Vector3[] norms = mesh.normals;
            Vector4[] tans = mesh.tangents;
            int n = verts != null ? verts.Length : 0;
            if (n == 0 || norms == null || norms.Length != n) return;

            if (tans == null || tans.Length != n)
            {
                mesh.RecalculateTangents();
                tans = mesh.tangents;
                if (tans == null || tans.Length != n) return;
            }

            // Preserve pre-authored smooth normals (COLOR_0.rgb) and width weights (COLOR_0.a) on v7 VRMs
            if (HasPreAuthoredSmoothOutlineNormals(mesh))
            {
                PreservedAuthoredMeshes.Add(mesh, Marker);
                ProcessedMeshes.Add(mesh, Marker);
                return;
            }

            Color[] existingCols = mesh.colors;
            bool hasCols = existingCols != null && existingCols.Length == n;

            var accum = new Dictionary<WeldKey, Vector3>(n);
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                int[] tris = mesh.GetTriangles(sm);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t];
                    int i1 = tris[t + 1];
                    int i2 = tris[t + 2];
                    Vector3 fn = Vector3.Cross(verts[i1] - verts[i0], verts[i2] - verts[i0]);
                    AddWeldNormal(accum, verts[i0], fn);
                    AddWeldNormal(accum, verts[i1], fn);
                    AddWeldNormal(accum, verts[i2], fn);
                }
            }

            var outColors = new Color[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 N = norms[i].sqrMagnitude > 1e-8f ? norms[i].normalized : Vector3.up;
                Vector4 t4 = tans[i];
                Vector3 T = new Vector3(t4.x, t4.y, t4.z);
                if (T.sqrMagnitude < 1e-8f)
                {
                    T = Vector3.Cross(Mathf.Abs(N.x) < 0.9f ? Vector3.right : Vector3.up, N).normalized;
                }
                else
                {
                    T = (T - N * Vector3.Dot(N, T)).normalized;
                }
                Vector3 B = Vector3.Cross(N, T) * (t4.w < 0f ? -1f : 1f);

                var wk = new WeldKey(verts[i]);
                Vector3 nSmooth = accum.TryGetValue(wk, out Vector3 sum) && sum.sqrMagnitude > 1e-10f
                    ? sum.normalized
                    : N;

                float tsX = Vector3.Dot(nSmooth, T);
                float tsY = Vector3.Dot(nSmooth, B);
                float tsZ = Vector3.Dot(nSmooth, N);
                Vector3 ts = new Vector3(tsX, tsY, tsZ);
                if (ts.sqrMagnitude > 1e-8f) ts.Normalize();
                else ts = Vector3.forward;

                float alpha = hasCols ? existingCols[i].a : 1f;
                outColors[i] = new Color(
                    Mathf.Clamp01(ts.x * 0.5f + 0.5f),
                    Mathf.Clamp01(ts.y * 0.5f + 0.5f),
                    Mathf.Clamp01(ts.z * 0.5f + 0.5f),
                    alpha);
            }

            mesh.colors = outColors;
            ProcessedMeshes.Add(mesh, Marker);
        }

        private static void AddWeldNormal(Dictionary<WeldKey, Vector3> accum, Vector3 p, Vector3 fn)
        {
            var key = new WeldKey(p);
            if (accum.TryGetValue(key, out Vector3 cur))
            {
                accum[key] = cur + fn;
            }
            else
            {
                accum[key] = fn;
            }
        }
    }
}
