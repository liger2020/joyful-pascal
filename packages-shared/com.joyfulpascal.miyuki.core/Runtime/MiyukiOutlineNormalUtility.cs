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
