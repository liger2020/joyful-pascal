using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    internal struct BackdropMoodPalette
    {
        public Color RoomTint;
        public float RoomExposure;
        public Color WinGlow;
        public float WinGlowInt;
        public Color ShaftCol;
        public Color RoomFloorGlow;
        public Color StageCenter;
        public Color StageMid;
        public Color StageOuter;
        public Color StageAccent;
        public Color FloorSpot;
        public Color FloorGrid;
        public Color LampCol;
        public float LampInt;
        public Color SkylineEm;
    }

    /// <summary>
    /// Shared asset ownership, material creation, primitive construction, procedural geometry/art,
    /// mood palette, and hierarchy lookup helpers used by procedural Studio stage builders.
    /// </summary>
    internal static class StageBuilderUtilities
    {
        public static void RegisterOwnedAsset(List<UnityEngine.Object> ownedAssets, UnityEngine.Object asset)
        {
            if (ownedAssets != null && asset != null && !ownedAssets.Contains(asset))
            {
                ownedAssets.Add(asset);
            }
        }

        public static void DestroyObjectSafe(UnityEngine.Object asset)
        {
            if (asset == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
            else UnityEngine.Object.DestroyImmediate(asset);
        }

        public static void ReleaseAssets(List<UnityEngine.Object> ownedAssets)
        {
            if (ownedAssets == null) return;
            for (int i = ownedAssets.Count - 1; i >= 0; i--)
            {
                DestroyObjectSafe(ownedAssets[i]);
            }
            ownedAssets.Clear();
        }

        public static void SetMatColor(Material mat, Color col)
        {
            if (mat == null) return;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", col * 0.65f);
        }

        public static Material CreateStageMaterial(
            List<UnityEngine.Object> ownedAssets,
            string name,
            Color baseCol,
            Color shadeCol,
            Color emCol,
            float spec = 0.25f,
            bool unlit = false)
        {
            Shader shader = unlit
                ? (Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard"))
                : (Shader.Find("JoyfulPascal/AnimeCelToon") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            if (shader == null) return null;

            var mat = new Material(shader)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseCol);
            if (mat.HasProperty("_ShadeColor")) mat.SetColor("_ShadeColor", shadeCol);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emCol);
            if (mat.HasProperty("_SpecIntensity")) mat.SetFloat("_SpecIntensity", spec);
            if (mat.HasProperty("_OutlineWidth")) mat.SetFloat("_OutlineWidth", 0.0014f);
            RegisterOwnedAsset(ownedAssets, mat);
            return mat;
        }

        private static MaterialPropertyBlock s_ExcludeGpuResidentDrawerMpb;
        private static readonly int ShaderIdExcludeGpuResidentDrawer = Shader.PropertyToID("_MiyukiExcludeGrd");

        /// <summary>
        /// Excludes a room/backdrop MeshRenderer from Unity 6's deferred GPU Resident Drawer
        /// via a shared lightweight MaterialPropertyBlock so synchronous mid-frame Camera.Render()
        /// calls (TransparentAlpha / ChromaKey Virtual Camera &amp; Spout2 captures) immediately observe
        /// SetActive(false) without single-frame GPU instance ghosting.
        /// </summary>
        public static void ExcludeFromGpuResidentDrawer(MeshRenderer mr)
        {
            if (mr == null || mr.HasPropertyBlock()) return;
            if (s_ExcludeGpuResidentDrawerMpb == null)
            {
                s_ExcludeGpuResidentDrawerMpb = new MaterialPropertyBlock();
                s_ExcludeGpuResidentDrawerMpb.SetFloat(ShaderIdExcludeGpuResidentDrawer, 1f);
            }
            mr.SetPropertyBlock(s_ExcludeGpuResidentDrawerMpb);
        }

        public static void ExcludeHierarchyFromGpuResidentDrawer(GameObject root)
        {
            if (root == null) return;
            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
            for (int i = 0; i < renderers.Length; i++)
            {
                ExcludeFromGpuResidentDrawer(renderers[i]);
            }
        }

        public static GameObject CreateStagePrimitive(
            List<UnityEngine.Object> ownedAssets,
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            Vector3? euler = null,
            bool receiveShadows = true)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = euler.HasValue ? Quaternion.Euler(euler.Value) : Quaternion.identity;
            go.transform.localScale = localScale;
            StripCollider(go);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                ExcludeFromGpuResidentDrawer(mr);
                if (mat != null)
                {
                    mr.sharedMaterial = mat;
                    mr.receiveShadows = receiveShadows;
                }
            }
            RegisterOwnedAsset(ownedAssets, go);
            return go;
        }

        public static GameObject CreateStageBox(
            List<UnityEngine.Object> ownedAssets,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            Vector3? euler = null)
        {
            return CreateStagePrimitive(ownedAssets, PrimitiveType.Cube, name, parent, localPos, localScale, mat, euler);
        }

        public static void CreateOrbitTorus(
            List<UnityEngine.Object> ownedAssets,
            string name,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            float majorRadius,
            float minorRadius,
            Material mat)
        {
            const int majorSegs = 28;
            const int minorSegs = 10;
            var vertices = new Vector3[(majorSegs + 1) * (minorSegs + 1)];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[majorSegs * minorSegs * 6];

            for (int i = 0; i <= majorSegs; i++)
            {
                float u = (i / (float)majorSegs) * Mathf.PI * 2f;
                float cu = Mathf.Cos(u);
                float su = Mathf.Sin(u);
                var ringCenter = new Vector3(cu * majorRadius, 0f, su * majorRadius);

                for (int j = 0; j <= minorSegs; j++)
                {
                    float v = (j / (float)minorSegs) * Mathf.PI * 2f;
                    float cv = Mathf.Cos(v);
                    float sv = Mathf.Sin(v);
                    int idx = i * (minorSegs + 1) + j;
                    var normal = new Vector3(cu * cv, sv, su * cv).normalized;
                    normals[idx] = normal;
                    vertices[idx] = ringCenter + normal * minorRadius;
                }
            }

            int t = 0;
            for (int i = 0; i < majorSegs; i++)
            {
                for (int j = 0; j < minorSegs; j++)
                {
                    int a = i * (minorSegs + 1) + j;
                    int b = (i + 1) * (minorSegs + 1) + j;
                    int c = (i + 1) * (minorSegs + 1) + (j + 1);
                    int d = i * (minorSegs + 1) + (j + 1);
                    triangles[t++] = a;
                    triangles[t++] = b;
                    triangles[t++] = d;
                    triangles[t++] = b;
                    triangles[t++] = c;
                    triangles[t++] = d;
                }
            }

            var mesh = new Mesh
            {
                name = $"{name}_Mesh",
                hideFlags = HideFlags.HideAndDontSave
            };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            RegisterOwnedAsset(ownedAssets, mesh);

            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            ExcludeFromGpuResidentDrawer(mr);
            if (mat != null) mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        public static Texture2D GenerateProceduralWallArtTexture(DeskWallArtPreset preset)
        {
            const int w = 128;
            const int h = 160;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float ny = y / (float)(h - 1);
                for (int x = 0; x < w; x++)
                {
                    float nx = x / (float)(w - 1);
                    float dx = (nx - 0.5f) * 2f;
                    float dy = (ny - 0.5f) * 2f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c;

                    if (preset == DeskWallArtPreset.WinterGardenArt)
                    {
                        c = Color.Lerp(new Color(0.10f, 0.24f, 0.34f), new Color(0.76f, 0.90f, 0.98f), ny * 0.85f);
                        float petal = Mathf.Sin(nx * 14f) * Mathf.Cos(ny * 12f);
                        if (r < 0.55f && petal > 0.35f) c = Color.Lerp(c, new Color(0.98f, 0.76f, 0.86f), 0.85f);
                        if (ny < 0.26f) c = Color.Lerp(c, new Color(0.92f, 0.97f, 1.0f), 0.7f);
                    }
                    else if (preset == DeskWallArtPreset.StarlightChartArt)
                    {
                        c = Color.Lerp(new Color(0.04f, 0.06f, 0.18f), new Color(0.14f, 0.20f, 0.44f), ny);
                        float ring = Mathf.Abs(r - 0.58f);
                        float innerRing = Mathf.Abs(r - 0.32f);
                        if (ring < 0.03f || innerRing < 0.025f) c = new Color(0.45f, 0.90f, 1.0f);
                        else if (Mathf.Abs(dx) < 0.025f || Mathf.Abs(dy) < 0.025f) c = Color.Lerp(c, new Color(0.95f, 0.82f, 0.48f), 0.65f);
                    }
                    else
                    {
                        c = Color.Lerp(new Color(0.07f, 0.16f, 0.28f), new Color(0.14f, 0.38f, 0.52f), ny);
                        float diamond = Mathf.Abs(dx) + Mathf.Abs(dy);
                        if (diamond < 0.62f && diamond > 0.52f) c = new Color(0.94f, 0.78f, 0.38f);
                        else if (diamond <= 0.52f)
                        {
                            c = Color.Lerp(new Color(0.16f, 0.54f, 0.72f), new Color(0.38f, 0.88f, 0.96f), 1f - diamond);
                            if (Mathf.Abs(dx) < 0.04f || Mathf.Abs(dy) < 0.04f) c = new Color(0.95f, 0.98f, 1.0f);
                        }
                    }

                    pixels[y * w + x] = (Color32)c;
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return tex;
        }

        public static BackdropMoodPalette GetMoodPalette(string lowerMood)
        {
            if (lowerMood.Contains("daylight"))
            {
                return new BackdropMoodPalette
                {
                    RoomTint = new Color(1.06f, 1.02f, 0.95f, 1f),
                    RoomExposure = 1.06f,
                    WinGlow = new Color(1.00f, 0.96f, 0.82f, 1f),
                    WinGlowInt = 0.18f,
                    ShaftCol = new Color(1.00f, 0.96f, 0.82f, 0.17f),
                    RoomFloorGlow = new Color(1.00f, 0.95f, 0.84f, 0.16f),
                    StageCenter = new Color(0.180f, 0.340f, 0.520f, 1f),
                    StageMid = new Color(0.090f, 0.180f, 0.300f, 1f),
                    StageOuter = new Color(0.045f, 0.090f, 0.165f, 1f),
                    StageAccent = new Color(0.729f, 0.902f, 0.992f, 0.15f),
                    FloorSpot = new Color(0.240f, 0.420f, 0.620f, 0.55f),
                    FloorGrid = new Color(0.729f, 0.902f, 0.992f, 0.52f),
                    LampCol = new Color(1.0f, 0.88f, 0.65f),
                    LampInt = 0.10f,
                    SkylineEm = new Color(0.95f, 0.96f, 1.05f, 1f)
                };
            }
            if (lowerMood.Contains("sunset"))
            {
                return new BackdropMoodPalette
                {
                    RoomTint = new Color(1.08f, 0.88f, 0.76f, 1f),
                    RoomExposure = 0.96f,
                    WinGlow = new Color(1.00f, 0.72f, 0.42f, 1f),
                    WinGlowInt = 0.20f,
                    ShaftCol = new Color(1.00f, 0.74f, 0.42f, 0.18f),
                    RoomFloorGlow = new Color(1.00f, 0.76f, 0.48f, 0.16f),
                    StageCenter = new Color(0.353f, 0.141f, 0.267f, 1f),
                    StageMid = new Color(0.169f, 0.075f, 0.157f, 1f),
                    StageOuter = new Color(0.071f, 0.031f, 0.078f, 1f),
                    StageAccent = new Color(0.984f, 0.749f, 0.141f, 0.14f),
                    FloorSpot = new Color(0.450f, 0.200f, 0.220f, 0.55f),
                    FloorGrid = new Color(0.984f, 0.749f, 0.141f, 0.50f),
                    LampCol = new Color(1.0f, 0.72f, 0.34f),
                    LampInt = 0.18f,
                    SkylineEm = new Color(1.02f, 0.66f, 0.48f, 1f)
                };
            }
            if (lowerMood.Contains("midnight") || lowerMood.Contains("neon"))
            {
                return new BackdropMoodPalette
                {
                    RoomTint = new Color(0.76f, 0.84f, 1.06f, 1f),
                    RoomExposure = 0.86f,
                    WinGlow = new Color(0.35f, 0.90f, 1.00f, 1f),
                    WinGlowInt = 0.17f,
                    ShaftCol = new Color(0.42f, 0.86f, 1.00f, 0.14f),
                    RoomFloorGlow = new Color(0.45f, 0.82f, 1.00f, 0.14f),
                    StageCenter = new Color(0.180f, 0.102f, 0.369f, 1f),
                    StageMid = new Color(0.071f, 0.082f, 0.188f, 1f),
                    StageOuter = new Color(0.020f, 0.027f, 0.071f, 1f),
                    StageAccent = new Color(0.220f, 0.741f, 0.973f, 0.18f),
                    FloorSpot = new Color(0.240f, 0.180f, 0.480f, 0.60f),
                    FloorGrid = new Color(0.220f, 0.741f, 0.973f, 0.58f),
                    LampCol = new Color(0.55f, 0.82f, 1.0f),
                    LampInt = 0.16f,
                    SkylineEm = new Color(0.40f, 0.52f, 0.85f, 1f)
                };
            }
            return new BackdropMoodPalette
            {
                RoomTint = new Color(0.95f, 0.97f, 1.00f, 1f),
                RoomExposure = 0.94f,
                WinGlow = new Color(0.68f, 0.85f, 1.0f, 1f),
                WinGlowInt = 0.09f,
                ShaftCol = new Color(0.76f, 0.88f, 1.0f, 0.13f),
                RoomFloorGlow = new Color(0.72f, 0.84f, 1.0f, 0.12f),
                StageCenter = new Color(0.137f, 0.192f, 0.322f, 1f),
                StageMid = new Color(0.067f, 0.094f, 0.161f, 1f),
                StageOuter = new Color(0.031f, 0.047f, 0.082f, 1f),
                StageAccent = new Color(0.431f, 0.906f, 0.718f, 0.06f),
                FloorSpot = new Color(0.165f, 0.275f, 0.425f, 0.55f),
                FloorGrid = new Color(0.431f, 0.906f, 0.718f, 0.50f),
                LampCol = new Color(1.0f, 0.78f, 0.44f),
                LampInt = 0.12f,
                SkylineEm = new Color(0.55f, 0.62f, 0.82f, 1f)
            };
        }

        public static Transform FindDescendantRecursive(Transform parent, string targetName)
        {
            if (parent == null || string.IsNullOrEmpty(targetName)) return null;
            if (string.Equals(parent.name, targetName, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindDescendantRecursive(parent.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        public static void StripCollider(GameObject go)
        {
            if (go == null) return;
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                DestroyObjectSafe(col);
            }
        }
    }
}
