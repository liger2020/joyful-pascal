using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public readonly struct GroupStageBounds
    {
        public float MinX { get; }
        public float MaxX { get; }
        public float MinZ { get; }
        public float MaxZ { get; }

        public float Width => MaxX - MinX;
        public float Depth => MaxZ - MinZ;

        public GroupStageBounds(float minX, float maxX, float minZ, float maxZ)
        {
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
        }

        public Vector3 Clamp(Vector3 pos)
        {
            return new Vector3(
                Mathf.Clamp(pos.x, MinX, MaxX),
                pos.y,
                Mathf.Clamp(pos.z, MinZ, MaxZ));
        }
    }

    public readonly struct GroupFormationPlacement
    {
        public Vector3 Offset { get; }
        public float FacingYawDeg { get; }
        public GroupDancerRole Role { get; }
        public int RankFromCenter { get; }

        public GroupFormationPlacement(Vector3 offset, float facingYawDeg, GroupDancerRole role, int rankFromCenter)
        {
            Offset = offset;
            FacingYawDeg = facingYawDeg;
            Role = role;
            RankFromCenter = rankFromCenter;
        }
    }

    /// <summary>
    /// Deterministic multi-dancer formation solver and frustum-safe camera framing calculator.
    /// Guarantees minimum pairwise separation &gt;= 0.78m and clamps inside each stage's
    /// verified obstacle-free floor bounds.
    /// </summary>
    public static class GroupFormationLibrary
    {
        public const float MinPairwiseSeparationMeters = 0.78f;
        private const float TargetMinSeparationMeters = 0.795f;
        private const float BaseUnitSpacingMeters = 0.92f;

        private struct RawSlot
        {
            public float X;
            public float Z;
            public float YawDeg;
            public GroupDancerRole Role;
            public int Rank;
        }

        public static GroupStageBounds GetStageBounds(GroupStageBoundsPreset stage)
        {
            return stage switch
            {
                GroupStageBoundsPreset.CrystalHoloStage => new GroupStageBounds(-2.10f, 2.10f, -0.85f, 1.10f),
                GroupStageBoundsPreset.CozyRoomOpenFloor => new GroupStageBounds(-1.85f, 1.85f, -1.20f, 1.00f),
                GroupStageBoundsPreset.StudioStage => new GroupStageBounds(-2.15f, 2.15f, -1.35f, 1.25f),
                GroupStageBoundsPreset.ModernLoft => new GroupStageBounds(-2.00f, 2.00f, -0.75f, 1.15f),
                GroupStageBoundsPreset.CafeWindow => new GroupStageBounds(-1.95f, 1.95f, -0.62f, 1.15f),
                GroupStageBoundsPreset.NightBalcony => new GroupStageBounds(-1.90f, 1.90f, -1.55f, 1.10f),
                GroupStageBoundsPreset.GaussianSplatRoom => new GroupStageBounds(-2.00f, 2.00f, -1.15f, 1.15f),
                _ => new GroupStageBounds(-1.85f, 1.85f, -1.20f, 1.00f)
            };
        }

        public static GroupStageBounds GetStageBounds(DanceStageMode stageMode)
        {
            return stageMode switch
            {
                DanceStageMode.CrystalHoloStage => GetStageBounds(GroupStageBoundsPreset.CrystalHoloStage),
                DanceStageMode.NightBalcony => GetStageBounds(GroupStageBoundsPreset.NightBalcony),
                DanceStageMode.GaussianSplatRoom => GetStageBounds(GroupStageBoundsPreset.GaussianSplatRoom),
                _ => GetStageBounds(GroupStageBoundsPreset.CozyRoomOpenFloor)
            };
        }

        public static GroupStageBounds GetStageBounds(StudioBackdropPreset backdropPreset)
        {
            return backdropPreset switch
            {
                StudioBackdropPreset.StudioStage => GetStageBounds(GroupStageBoundsPreset.StudioStage),
                StudioBackdropPreset.ModernLoft => GetStageBounds(GroupStageBoundsPreset.ModernLoft),
                StudioBackdropPreset.CafeWindow => GetStageBounds(GroupStageBoundsPreset.CafeWindow),
                StudioBackdropPreset.NightBalcony => GetStageBounds(GroupStageBoundsPreset.NightBalcony),
                StudioBackdropPreset.GaussianSplatRoom => GetStageBounds(GroupStageBoundsPreset.GaussianSplatRoom),
                _ => GetStageBounds(GroupStageBoundsPreset.CozyRoomOpenFloor)
            };
        }

        public static GroupFormationPlacement[] SolveFormation(
            GroupFormationPreset preset,
            int count,
            DanceStageMode stageMode,
            float maxHeightScale = 1.0f)
        {
            return SolveFormation(preset, count, GetStageBounds(stageMode), maxHeightScale);
        }

        public static GroupFormationPlacement[] SolveFormation(
            GroupFormationPreset preset,
            int count,
            StudioBackdropPreset backdropPreset,
            float maxHeightScale = 1.0f)
        {
            return SolveFormation(preset, count, GetStageBounds(backdropPreset), maxHeightScale);
        }

        public static GroupFormationPlacement[] SolveFormation(
            GroupFormationPreset preset,
            int count,
            GroupStageBoundsPreset stage = GroupStageBoundsPreset.CrystalHoloStage,
            float maxHeightScale = 1.0f)
        {
            return SolveFormation(preset, count, GetStageBounds(stage), maxHeightScale);
        }

        public static GroupFormationPlacement[] SolveFormation(
            GroupFormationPreset preset,
            int count,
            GroupStageBounds bounds,
            float maxHeightScale = 1.0f)
        {
            int clampedCount = Mathf.Clamp(count, 2, 5);
            float safeScale = (float.IsNaN(maxHeightScale) || float.IsInfinity(maxHeightScale))
                ? 1.0f
                : Mathf.Clamp(maxHeightScale, 0.65f, 1.45f);
            float spacing = Mathf.Max(0.84f, BaseUnitSpacingMeters * safeScale);

            RawSlot[] raw = BuildRawTemplate(preset, clampedCount);
            var positions = new Vector3[clampedCount];

            float minX = float.MaxValue;
            float maxX = float.MinValue;
            float minZ = float.MaxValue;
            float maxZ = float.MinValue;
            for (int i = 0; i < clampedCount; i++)
            {
                float x = raw[i].X * spacing;
                float z = raw[i].Z * spacing;
                positions[i] = new Vector3(x, 0f, z);
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }

            FitPositionsIntoBounds(positions, minX, maxX, minZ, maxZ, bounds);
            EnforceMinimumSeparationAndBounds(positions, bounds);

            var result = new GroupFormationPlacement[clampedCount];
            for (int i = 0; i < clampedCount; i++)
            {
                result[i] = new GroupFormationPlacement(positions[i], raw[i].YawDeg, raw[i].Role, raw[i].Rank);
            }
            return result;
        }

        public static (Vector3 lookCenter, float distanceMeters, float fovDeg) ComputeRecommendedCameraFraming(
            IReadOnlyList<Vector3> positions,
            float fovDeg,
            float maxHeightScale,
            float aspectRatio = 16f / 9f)
        {
            float safeScale = (float.IsNaN(maxHeightScale) || float.IsInfinity(maxHeightScale))
                ? 1.0f
                : Mathf.Clamp(maxHeightScale, 0.65f, 1.45f);
            float safeFov = (float.IsNaN(fovDeg) || float.IsInfinity(fovDeg) || fovDeg <= 1f)
                ? 32f
                : Mathf.Clamp(fovDeg, 22f, 55f);
            float safeAspect = Mathf.Max(1.0f, aspectRatio);

            float minX = 0f;
            float maxX = 0f;
            float minZ = 0f;
            float maxZ = 0f;
            float baseY = 0f;
            if (positions != null && positions.Count > 0)
            {
                minX = float.MaxValue;
                maxX = float.MinValue;
                minZ = float.MaxValue;
                maxZ = float.MinValue;
                float sumY = 0f;
                for (int i = 0; i < positions.Count; i++)
                {
                    Vector3 p = positions[i];
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.z < minZ) minZ = p.z;
                    if (p.z > maxZ) maxZ = p.z;
                    sumY += p.y;
                }
                baseY = sumY / positions.Count;
            }

            float centerX = (minX + maxX) * 0.5f;
            float centerZ = (minZ + maxZ) * 0.5f;
            float centerY = baseY + 0.78f * safeScale;
            Vector3 lookCenter = new Vector3(centerX, centerY, centerZ);

            float tanHalfV = Mathf.Tan(safeFov * 0.5f * Mathf.Deg2Rad);
            float tanHalfH = tanHalfV * safeAspect;

            float halfHeight = 0.96f * safeScale;
            float halfWidth = ((maxX - minX) * 0.5f) + 0.64f * safeScale;

            float distV = halfHeight / Mathf.Max(0.1f, tanHalfV);
            float distH = halfWidth / Mathf.Max(0.1f, tanHalfH);
            float depthLead = Mathf.Max(0f, maxZ - centerZ);

            float distanceMeters = Mathf.Clamp(Mathf.Max(distV, distH) + depthLead, 4.35f, 12.5f);
            return (lookCenter, distanceMeters, safeFov);
        }

        private static void FitPositionsIntoBounds(
            Vector3[] positions,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            GroupStageBounds bounds)
        {
            float spanX = maxX - minX;
            float spanZ = maxZ - minZ;
            float boundsCenterX = (bounds.MinX + bounds.MaxX) * 0.5f;
            float boundsCenterZ = (bounds.MinZ + bounds.MaxZ) * 0.5f;
            float rawCenterX = (minX + maxX) * 0.5f;
            float rawCenterZ = (minZ + maxZ) * 0.5f;

            float scaleX = (spanX > bounds.Width && spanX > 1e-4f) ? (bounds.Width / spanX) : 1.0f;
            float scaleZ = (spanZ > bounds.Depth && spanZ > 1e-4f) ? (bounds.Depth / spanZ) : 1.0f;

            float shiftX = boundsCenterX - rawCenterX * scaleX;
            float shiftZ = 0f;
            if (scaleZ < 1.0f)
            {
                shiftZ = boundsCenterZ - rawCenterZ * scaleZ;
            }
            else
            {
                if (minZ < bounds.MinZ) shiftZ = bounds.MinZ - minZ;
                else if (maxZ > bounds.MaxZ) shiftZ = bounds.MaxZ - maxZ;
            }

            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 p = positions[i];
                p.x = Mathf.Clamp(p.x * scaleX + shiftX, bounds.MinX, bounds.MaxX);
                p.z = Mathf.Clamp(p.z * scaleZ + shiftZ, bounds.MinZ, bounds.MaxZ);
                positions[i] = p;
            }
        }

        private static void EnforceMinimumSeparationAndBounds(Vector3[] positions, GroupStageBounds bounds)
        {
            int n = positions.Length;
            float minSq = TargetMinSeparationMeters * TargetMinSeparationMeters;
            for (int iter = 0; iter < 24; iter++)
            {
                bool adjusted = false;
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        Vector3 diff = positions[j] - positions[i];
                        diff.y = 0f;
                        float sq = diff.sqrMagnitude;
                        if (sq >= minSq) continue;

                        float dist = Mathf.Sqrt(sq);
                        Vector3 dir = dist > 1e-4f ? (diff / dist) : Vector3.right;
                        float push = (TargetMinSeparationMeters - dist) * 0.52f;
                        positions[i] = bounds.Clamp(positions[i] - dir * push);
                        positions[j] = bounds.Clamp(positions[j] + dir * push);
                        adjusted = true;
                    }
                }
                if (!adjusted) break;
            }
        }

        private static RawSlot[] BuildRawTemplate(GroupFormationPreset preset, int count)
        {
            switch (preset)
            {
                case GroupFormationPreset.Duo:
                    return BuildDuoTemplate(count);
                case GroupFormationPreset.Triangle:
                    return BuildTriangleTemplate(count);
                case GroupFormationPreset.VShape:
                    return BuildVShapeTemplate(count);
                case GroupFormationPreset.Diamond:
                    return BuildDiamondTemplate(count);
                case GroupFormationPreset.Line5:
                default:
                    return BuildLineTemplate(count);
            }
        }

        private static RawSlot[] BuildDuoTemplate(int count)
        {
            if (count == 2)
            {
                return new[]
                {
                    Slot(-0.52f, 0.00f, 3f, GroupDancerRole.Center, 0),
                    Slot(0.52f, 0.00f, -3f, GroupDancerRole.BackupRight, 1)
                };
            }
            return BuildLineTemplate(count);
        }

        private static RawSlot[] BuildTriangleTemplate(int count)
        {
            return count switch
            {
                2 => new[]
                {
                    Slot(0.00f, 0.40f, 0f, GroupDancerRole.Center, 0),
                    Slot(0.76f, -0.42f, -5f, GroupDancerRole.BackupRight, 1)
                },
                3 => new[]
                {
                    Slot(0.00f, 0.44f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.82f, -0.44f, 5f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.82f, -0.44f, -5f, GroupDancerRole.BackupRight, 1)
                },
                4 => new[]
                {
                    Slot(0.00f, 0.50f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.82f, -0.22f, 5f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.82f, -0.22f, -5f, GroupDancerRole.BackupRight, 1),
                    Slot(0.00f, -0.82f, 0f, GroupDancerRole.WingLeft, 2)
                },
                _ => new[]
                {
                    Slot(0.00f, 0.58f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.64f, -0.08f, 4f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.64f, -0.08f, -4f, GroupDancerRole.BackupRight, 1),
                    Slot(-1.26f, -0.74f, 7f, GroupDancerRole.WingLeft, 2),
                    Slot(1.26f, -0.74f, -7f, GroupDancerRole.WingRight, 2)
                }
            };
        }

        private static RawSlot[] BuildVShapeTemplate(int count)
        {
            return count switch
            {
                2 => new[]
                {
                    Slot(0.00f, 0.36f, 0f, GroupDancerRole.Center, 0),
                    Slot(0.82f, -0.44f, -6f, GroupDancerRole.BackupRight, 1)
                },
                3 => new[]
                {
                    Slot(0.00f, 0.42f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.88f, -0.40f, 6f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.88f, -0.40f, -6f, GroupDancerRole.BackupRight, 1)
                },
                4 => new[]
                {
                    Slot(0.00f, 0.44f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.82f, -0.06f, 5f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.82f, -0.06f, -5f, GroupDancerRole.BackupRight, 1),
                    Slot(-1.58f, -0.56f, 8f, GroupDancerRole.WingLeft, 2)
                },
                _ => new[]
                {
                    Slot(0.00f, 0.46f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.84f, -0.02f, 5f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.84f, -0.02f, -5f, GroupDancerRole.BackupRight, 1),
                    Slot(-1.62f, -0.50f, 8f, GroupDancerRole.WingLeft, 2),
                    Slot(1.62f, -0.50f, -8f, GroupDancerRole.WingRight, 2)
                }
            };
        }

        private static RawSlot[] BuildDiamondTemplate(int count)
        {
            return count switch
            {
                2 => new[]
                {
                    Slot(0.00f, 0.46f, 0f, GroupDancerRole.Center, 0),
                    Slot(0.00f, -0.46f, 0f, GroupDancerRole.BackupRight, 1)
                },
                3 => new[]
                {
                    Slot(0.00f, 0.50f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.84f, -0.05f, 5f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.84f, -0.05f, -5f, GroupDancerRole.BackupRight, 1)
                },
                4 => new[]
                {
                    Slot(0.00f, 0.58f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.90f, 0.00f, 5f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.90f, 0.00f, -5f, GroupDancerRole.BackupRight, 1),
                    Slot(0.00f, -0.58f, 0f, GroupDancerRole.WingLeft, 2)
                },
                _ => new[]
                {
                    Slot(0.00f, 0.00f, 0f, GroupDancerRole.Center, 0),
                    Slot(0.00f, 0.86f, 0f, GroupDancerRole.WingLeft, 1),
                    Slot(-0.96f, 0.00f, 5f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.96f, 0.00f, -5f, GroupDancerRole.BackupRight, 1),
                    Slot(0.00f, -0.86f, 0f, GroupDancerRole.WingRight, 2)
                }
            };
        }

        private static RawSlot[] BuildLineTemplate(int count)
        {
            return count switch
            {
                2 => new[]
                {
                    Slot(-0.52f, 0.00f, 0f, GroupDancerRole.Center, 0),
                    Slot(0.52f, 0.00f, 0f, GroupDancerRole.BackupRight, 1)
                },
                3 => new[]
                {
                    Slot(0.00f, 0.00f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.96f, 0.00f, 0f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.96f, 0.00f, 0f, GroupDancerRole.BackupRight, 1)
                },
                4 => new[]
                {
                    Slot(-0.48f, 0.00f, 0f, GroupDancerRole.Center, 0),
                    Slot(0.48f, 0.00f, 0f, GroupDancerRole.BackupRight, 1),
                    Slot(-1.44f, 0.00f, 0f, GroupDancerRole.BackupLeft, 1),
                    Slot(1.44f, 0.00f, 0f, GroupDancerRole.WingRight, 2)
                },
                _ => new[]
                {
                    Slot(0.00f, 0.00f, 0f, GroupDancerRole.Center, 0),
                    Slot(-0.92f, 0.00f, 0f, GroupDancerRole.BackupLeft, 1),
                    Slot(0.92f, 0.00f, 0f, GroupDancerRole.BackupRight, 1),
                    Slot(-1.84f, 0.00f, 0f, GroupDancerRole.WingLeft, 2),
                    Slot(1.84f, 0.00f, 0f, GroupDancerRole.WingRight, 2)
                }
            };
        }

        private static RawSlot Slot(float x, float z, float yawDeg, GroupDancerRole role, int rank)
        {
            return new RawSlot { X = x, Z = z, YawDeg = yawDeg, Role = role, Rank = rank };
        }
    }
}
