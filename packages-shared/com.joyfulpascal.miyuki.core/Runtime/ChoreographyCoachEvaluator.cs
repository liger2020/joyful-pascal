using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum ChoreographyCoachJudgment
    {
        None = 0,
        Perfect = 1,
        Great = 2,
        Good = 3,
        Miss = 4
    }

    public enum ChoreographyCoachLimbGroup
    {
        None = 0,
        LeftArm = 1,
        RightArm = 2,
        Torso = 3,
        Head = 4
    }

    public readonly struct ChoreographyPoseScoreResult
    {
        public readonly float Similarity01;
        public readonly ChoreographyCoachJudgment Judgment;
        public readonly ChoreographyCoachLimbGroup WeakestLimb;
        public readonly float WeakestLimbSimilarity01;
        public readonly string CoachingHint;
        public readonly int MatchedBoneCount;

        public ChoreographyPoseScoreResult(
            float similarity01,
            ChoreographyCoachJudgment judgment,
            ChoreographyCoachLimbGroup weakestLimb,
            float weakestLimbSimilarity01,
            string coachingHint,
            int matchedBoneCount)
        {
            Similarity01 = Mathf.Clamp01(similarity01);
            Judgment = judgment;
            WeakestLimb = weakestLimb;
            WeakestLimbSimilarity01 = Mathf.Clamp01(weakestLimbSimilarity01);
            CoachingHint = coachingHint ?? string.Empty;
            MatchedBoneCount = Math.Max(0, matchedBoneCount);
        }
    }

    public readonly struct ChoreographyCoachBeatResult
    {
        public readonly int BeatIndex;
        public readonly ChoreographyPoseScoreResult PoseScore;
        public readonly int ScoreDelta;
        public readonly int TotalScore;
        public readonly int CurrentCombo;
        public readonly int MaxCombo;
        public readonly float SessionAccuracy01;
        public readonly int ComboMilestoneTier;

        public ChoreographyCoachBeatResult(
            int beatIndex,
            ChoreographyPoseScoreResult poseScore,
            int scoreDelta,
            int totalScore,
            int currentCombo,
            int maxCombo,
            float sessionAccuracy01,
            int comboMilestoneTier)
        {
            BeatIndex = beatIndex;
            PoseScore = poseScore;
            ScoreDelta = scoreDelta;
            TotalScore = totalScore;
            CurrentCombo = currentCombo;
            MaxCombo = maxCombo;
            SessionAccuracy01 = Mathf.Clamp01(sessionAccuracy01);
            ComboMilestoneTier = comboMilestoneTier;
        }
    }

    public readonly struct ChoreographyCoachSessionSummary
    {
        public readonly string RoutineId;
        public readonly string RoutineDisplayName;
        public readonly int TotalScore;
        public readonly int MaxCombo;
        public readonly float Accuracy01;
        public readonly int PerfectCount;
        public readonly int GreatCount;
        public readonly int GoodCount;
        public readonly int MissCount;
        public readonly float DurationSeconds;
        public readonly int BondXpAwarded;
        public readonly bool IsNewPersonalBest;

        public ChoreographyCoachSessionSummary(
            string routineId,
            string routineDisplayName,
            int totalScore,
            int maxCombo,
            float accuracy01,
            int perfectCount,
            int greatCount,
            int goodCount,
            int missCount,
            float durationSeconds,
            int bondXpAwarded,
            bool isNewPersonalBest)
        {
            RoutineId = routineId ?? string.Empty;
            RoutineDisplayName = routineDisplayName ?? string.Empty;
            TotalScore = Math.Max(0, totalScore);
            MaxCombo = Math.Max(0, maxCombo);
            Accuracy01 = Mathf.Clamp01(accuracy01);
            PerfectCount = Math.Max(0, perfectCount);
            GreatCount = Math.Max(0, greatCount);
            GoodCount = Math.Max(0, goodCount);
            MissCount = Math.Max(0, missCount);
            DurationSeconds = Math.Max(0f, durationSeconds);
            BondXpAwarded = Math.Max(0, bondXpAwarded);
            IsNewPersonalBest = isNewPersonalBest;
        }
    }

    /// <summary>
    /// Pure, zero-allocation upper-body joint-angle cosine similarity scorer for
    /// Roadmap #18 (C7) Live Webcam Choreography Coach &amp; Rhythm Showdown.
    /// Matches <c>tests/golden/c7_choreography_coach_vectors.json</c> and Android
    /// <c>ChoreographyCoachEngine.kt</c> 1:1.
    /// </summary>
    public static class ChoreographyCoachEvaluator
    {
        public const float PerfectMinSimilarity = 0.88f;
        public const float GreatMinSimilarity = 0.74f;
        public const float GoodMinSimilarity = 0.58f;
        public const float LimbHintThreshold = 0.78f;

        public const int MinLatencyOffsetMs = -250;
        public const int MaxLatencyOffsetMs = 250;
        public const float DefaultSessionDurationSec = 60f;
        public const float MinSessionDurationSec = 20f;
        public const float MaxSessionDurationSec = 180f;

        public const int ComboTier1Threshold = 5;
        public const int ComboTier2Threshold = 10;
        public const int ComboTier3Threshold = 20;

        public readonly struct WeightedCoachBone
        {
            public readonly HumanBodyBones Bone;
            public readonly float Weight;
            public readonly ChoreographyCoachLimbGroup Group;

            public WeightedCoachBone(HumanBodyBones bone, float weight, ChoreographyCoachLimbGroup group)
            {
                Bone = bone;
                Weight = weight;
                Group = group;
            }
        }

        // Fixed 9-bone upper-body layout (weight sum == 1.00) so seated/desk users are never
        // penalized for occluded legs or ankles.
        public static readonly WeightedCoachBone[] UpperBodyBones =
        {
            new WeightedCoachBone(HumanBodyBones.LeftUpperArm,  0.20f, ChoreographyCoachLimbGroup.LeftArm),
            new WeightedCoachBone(HumanBodyBones.RightUpperArm, 0.20f, ChoreographyCoachLimbGroup.RightArm),
            new WeightedCoachBone(HumanBodyBones.LeftLowerArm,  0.14f, ChoreographyCoachLimbGroup.LeftArm),
            new WeightedCoachBone(HumanBodyBones.RightLowerArm, 0.14f, ChoreographyCoachLimbGroup.RightArm),
            new WeightedCoachBone(HumanBodyBones.Spine,         0.10f, ChoreographyCoachLimbGroup.Torso),
            new WeightedCoachBone(HumanBodyBones.Chest,         0.10f, ChoreographyCoachLimbGroup.Torso),
            new WeightedCoachBone(HumanBodyBones.Head,          0.06f, ChoreographyCoachLimbGroup.Head),
            new WeightedCoachBone(HumanBodyBones.LeftHand,      0.03f, ChoreographyCoachLimbGroup.LeftArm),
            new WeightedCoachBone(HumanBodyBones.RightHand,     0.03f, ChoreographyCoachLimbGroup.RightArm)
        };

        /// <summary>
        /// Sanitizes a quaternion against NaN/Infinity/zero-norm into a unit quaternion.
        /// </summary>
        public static Quaternion SanitizeQuaternion(Quaternion q)
        {
            if (float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) || float.IsNaN(q.w) ||
                float.IsInfinity(q.x) || float.IsInfinity(q.y) || float.IsInfinity(q.z) || float.IsInfinity(q.w))
            {
                return Quaternion.identity;
            }
            float sqrMag = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (sqrMag < 1e-8f || float.IsNaN(sqrMag) || float.IsInfinity(sqrMag))
            {
                return Quaternion.identity;
            }
            float inv = 1.0f / Mathf.Sqrt(sqrMag);
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }

        /// <summary>
        /// Computes clamped geodesic cosine similarity cos(theta) = max(0, 2 * |dot(u, r)|^2 - 1) in [0, 1].
        /// Antipodal quaternions (q and -q) produce 1.0; >= 90 deg rotation difference clamps cleanly to 0.0.
        /// </summary>
        public static float ComputeBoneAngleCosine(Quaternion userQuat, Quaternion refQuat)
        {
            Quaternion u = SanitizeQuaternion(userQuat);
            Quaternion r = SanitizeQuaternion(refQuat);
            float absDot = Mathf.Abs(u.x * r.x + u.y * r.y + u.z * r.z + u.w * r.w);
            if (absDot > 1f) absDot = 1f;
            float cosTheta = 2.0f * absDot * absDot - 1.0f;
            return Mathf.Clamp01(cosTheta);
        }

        public static ChoreographyCoachJudgment ClassifySimilarity(float similarity01)
        {
            if (float.IsNaN(similarity01) || float.IsInfinity(similarity01)) return ChoreographyCoachJudgment.Miss;
            if (similarity01 >= PerfectMinSimilarity) return ChoreographyCoachJudgment.Perfect;
            if (similarity01 >= GreatMinSimilarity) return ChoreographyCoachJudgment.Great;
            if (similarity01 >= GoodMinSimilarity) return ChoreographyCoachJudgment.Good;
            return ChoreographyCoachJudgment.Miss;
        }

        public static int ClampLatencyOffsetMs(int offsetMs)
        {
            return Math.Clamp(offsetMs, MinLatencyOffsetMs, MaxLatencyOffsetMs);
        }

        /// <summary>
        /// Applies user-calibrated webcam latency offset (ms) to the active beat clock so visual capture
        /// delay (positive offset) shifts the beat window backward by the exact beat fraction.
        /// </summary>
        public static float ApplyLatencyOffsetToBeat(float rawBeatFloat, float bpm, int latencyOffsetMs)
        {
            if (float.IsNaN(rawBeatFloat) || float.IsInfinity(rawBeatFloat)) return 0f;
            float safeBpm = (float.IsNaN(bpm) || float.IsInfinity(bpm)) ? 120f : Mathf.Clamp(bpm, 40f, 220f);
            int clampedMs = ClampLatencyOffsetMs(latencyOffsetMs);
            float beatShift = (clampedMs / 1000f) * (safeBpm / 60f);
            return Mathf.Max(0f, rawBeatFloat - beatShift);
        }

        public static int ComputeScoreDelta(ChoreographyCoachJudgment judgment, int currentComboAfterHit)
        {
            int combo = Math.Max(0, currentComboAfterHit);
            return judgment switch
            {
                ChoreographyCoachJudgment.Perfect => Mathf.RoundToInt(100f * (1f + Math.Min(combo, 30) * 0.05f)),
                ChoreographyCoachJudgment.Great => Mathf.RoundToInt(70f * (1f + Math.Min(combo, 30) * 0.04f)),
                ChoreographyCoachJudgment.Good => 40,
                _ => 0
            };
        }

        public static int ResolveComboMilestoneTier(int combo)
        {
            if (combo >= ComboTier3Threshold) return 3;
            if (combo >= ComboTier2Threshold) return 2;
            if (combo >= ComboTier1Threshold) return 1;
            return 0;
        }

        public static float ComputeSessionAccuracy01(int perfect, int great, int good, int miss)
        {
            int total = perfect + great + good + miss;
            if (total <= 0) return 0f;
            float weighted = perfect * 1.0f + great * 0.75f + good * 0.45f;
            return Mathf.Clamp01(weighted / total);
        }

        public static int ComputeBondXpPayout(int totalScore, int maxCombo, float accuracy01, int totalBeats)
        {
            if (totalBeats <= 0) return 0;
            float safeAcc = (float.IsNaN(accuracy01) || float.IsInfinity(accuracy01)) ? 0f : Mathf.Clamp01(accuracy01);
            int baseXp = 10;
            int comboBonus = maxCombo >= ComboTier3Threshold
                ? 16
                : (maxCombo >= ComboTier2Threshold ? 10 : (maxCombo >= ComboTier1Threshold ? 5 : 0));
            int accBonus = Mathf.RoundToInt(safeAcc * 12f);
            int scoreBonus = Math.Clamp(Math.Max(0, totalScore) / 800, 0, 7);
            return Math.Clamp(baseXp + comboBonus + accBonus + scoreBonus, 10, 45);
        }

        public static string BuildLimbHint(ChoreographyCoachLimbGroup weakestLimb)
        {
            return weakestLimb switch
            {
                ChoreographyCoachLimbGroup.LeftArm => "Match left arm angle & height",
                ChoreographyCoachLimbGroup.RightArm => "Match right arm angle & height",
                ChoreographyCoachLimbGroup.Torso => "Follow Miyuki's torso sway",
                ChoreographyCoachLimbGroup.Head => "Sync head tilt with the beat",
                _ => "Clean form! Keep the groove!"
            };
        }

        public static RhythmHitJudgment ToRhythmHitJudgment(ChoreographyCoachJudgment judgment)
        {
            return judgment switch
            {
                ChoreographyCoachJudgment.Perfect => RhythmHitJudgment.Perfect,
                ChoreographyCoachJudgment.Great => RhythmHitJudgment.Great,
                ChoreographyCoachJudgment.Good => RhythmHitJudgment.Good,
                ChoreographyCoachJudgment.Miss => RhythmHitJudgment.Miss,
                _ => RhythmHitJudgment.None
            };
        }

        /// <summary>
        /// Zero-allocation upper-body pose evaluation comparing user webcam rotations against Miyuki's reference dance pose.
        /// Bones absent from either map are gracefully skipped and remaining weights re-normalized so partial tracking stays fair.
        /// </summary>
        public static ChoreographyPoseScoreResult EvaluateUpperBodyPose(
            IReadOnlyDictionary<HumanBodyBones, Quaternion> userBones,
            IReadOnlyDictionary<HumanBodyBones, Quaternion> refBones)
        {
            if (userBones == null || refBones == null || userBones.Count == 0 || refBones.Count == 0)
            {
                return new ChoreographyPoseScoreResult(
                    similarity01: 0f,
                    judgment: ChoreographyCoachJudgment.Miss,
                    weakestLimb: ChoreographyCoachLimbGroup.None,
                    weakestLimbSimilarity01: 0f,
                    coachingHint: "Step into webcam view so Miyuki can score your pose.",
                    matchedBoneCount: 0);
            }

            float totalWeight = 0f;
            float weightedSimSum = 0f;
            int matchedCount = 0;

            float leftArmSum = 0f, leftArmW = 0f;
            float rightArmSum = 0f, rightArmW = 0f;
            float torsoSum = 0f, torsoW = 0f;
            float headSum = 0f, headW = 0f;

            for (int i = 0; i < UpperBodyBones.Length; i++)
            {
                WeightedCoachBone entry = UpperBodyBones[i];
                if (!userBones.TryGetValue(entry.Bone, out Quaternion uq) ||
                    !refBones.TryGetValue(entry.Bone, out Quaternion rq))
                {
                    continue;
                }

                float sim = ComputeBoneAngleCosine(uq, rq);
                weightedSimSum += sim * entry.Weight;
                totalWeight += entry.Weight;
                matchedCount++;

                switch (entry.Group)
                {
                    case ChoreographyCoachLimbGroup.LeftArm:
                        leftArmSum += sim * entry.Weight;
                        leftArmW += entry.Weight;
                        break;
                    case ChoreographyCoachLimbGroup.RightArm:
                        rightArmSum += sim * entry.Weight;
                        rightArmW += entry.Weight;
                        break;
                    case ChoreographyCoachLimbGroup.Torso:
                        torsoSum += sim * entry.Weight;
                        torsoW += entry.Weight;
                        break;
                    case ChoreographyCoachLimbGroup.Head:
                        headSum += sim * entry.Weight;
                        headW += entry.Weight;
                        break;
                }
            }

            if (matchedCount == 0 || totalWeight <= 1e-5f)
            {
                return new ChoreographyPoseScoreResult(
                    similarity01: 0f,
                    judgment: ChoreographyCoachJudgment.Miss,
                    weakestLimb: ChoreographyCoachLimbGroup.None,
                    weakestLimbSimilarity01: 0f,
                    coachingHint: "Step into webcam view so Miyuki can score your pose.",
                    matchedBoneCount: 0);
            }

            float overallSim = Mathf.Clamp01(weightedSimSum / totalWeight);
            ChoreographyCoachJudgment judgment = ClassifySimilarity(overallSim);

            // Deterministic tie-break priority: LeftArm -> RightArm -> Torso -> Head
            ChoreographyCoachLimbGroup weakest = ChoreographyCoachLimbGroup.None;
            float weakestSim = 1.0f;

            void ConsiderLimb(ChoreographyCoachLimbGroup group, float sum, float w)
            {
                if (w <= 1e-5f) return;
                float avg = Mathf.Clamp01(sum / w);
                if (avg < LimbHintThreshold && avg + 1e-5f < weakestSim)
                {
                    weakestSim = avg;
                    weakest = group;
                }
            }

            ConsiderLimb(ChoreographyCoachLimbGroup.LeftArm, leftArmSum, leftArmW);
            ConsiderLimb(ChoreographyCoachLimbGroup.RightArm, rightArmSum, rightArmW);
            ConsiderLimb(ChoreographyCoachLimbGroup.Torso, torsoSum, torsoW);
            ConsiderLimb(ChoreographyCoachLimbGroup.Head, headSum, headW);

            return new ChoreographyPoseScoreResult(
                similarity01: overallSim,
                judgment: judgment,
                weakestLimb: weakest,
                weakestLimbSimilarity01: weakest == ChoreographyCoachLimbGroup.None ? overallSim : weakestSim,
                coachingHint: BuildLimbHint(weakest),
                matchedBoneCount: matchedCount);
        }

        /// <summary>
        /// Deterministic synthetic reference pose for built-in routines (used as fallback when a live
        /// avatar rig is absent in headless tests and shared 1:1 with Android Kotlin ChoreographyCoachEngine).
        /// </summary>
        public static void SampleBuiltInBeatReferencePose(
            string routineId,
            int beatIndex,
            Dictionary<HumanBodyBones, Quaternion> dst)
        {
            if (dst == null) return;
            dst.Clear();

            int phase = ((beatIndex % 8) + 8) % 8;
            float sign = (phase % 2 == 0) ? 1f : -1f;
            float wave = Mathf.Sin(phase * Mathf.PI * 0.25f);
            float lift = 0.5f + 0.5f * Mathf.Cos(phase * Mathf.PI * 0.25f);

            string id = (routineId ?? string.Empty).Trim();
            bool isCrystal = id.IndexOf("Crystal", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isMellow = id.IndexOf("Mellow", StringComparison.OrdinalIgnoreCase) >= 0;

            float armAmp = isCrystal ? 0.85f : (isMellow ? 0.42f : 0.65f);
            float swayAmp = isCrystal ? 0.14f : (isMellow ? 0.18f : 0.12f);

            float lArmZ = -0.85f + (phase < 4 ? lift : 1f - lift) * 1.45f * armAmp;
            float rArmZ = 0.85f - (phase < 4 ? 1f - lift : lift) * 1.45f * armAmp;
            float lElbY = 0.25f + lift * 0.85f * armAmp;
            float rElbY = -0.25f - (1f - lift) * 0.85f * armAmp;

            dst[HumanBodyBones.LeftUpperArm] = QuaternionFromEulerRad(-0.14f * lift, 0f, lArmZ);
            dst[HumanBodyBones.RightUpperArm] = QuaternionFromEulerRad(-0.14f * (1f - lift), 0f, rArmZ);
            dst[HumanBodyBones.LeftLowerArm] = QuaternionFromEulerRad(0f, lElbY, 0.15f * lift);
            dst[HumanBodyBones.RightLowerArm] = QuaternionFromEulerRad(0f, rElbY, -0.15f * (1f - lift));
            dst[HumanBodyBones.Spine] = QuaternionFromEulerRad(0f, wave * 0.08f, sign * swayAmp * 0.5f);
            dst[HumanBodyBones.Chest] = QuaternionFromEulerRad(0f, wave * 0.10f, sign * swayAmp * 0.5f);
            dst[HumanBodyBones.Head] = QuaternionFromEulerRad(0.05f * sign, wave * 0.14f, -sign * swayAmp * 0.6f);
            dst[HumanBodyBones.LeftHand] = QuaternionFromEulerRad(0f, 0f, 0.06f * lift);
            dst[HumanBodyBones.RightHand] = QuaternionFromEulerRad(0f, 0f, -0.06f * (1f - lift));
        }

        private static Quaternion QuaternionFromEulerRad(float rx, float ry, float rz)
        {
            float cx = Mathf.Cos(rx * 0.5f);
            float sx = Mathf.Sin(rx * 0.5f);
            float cy = Mathf.Cos(ry * 0.5f);
            float sy = Mathf.Sin(ry * 0.5f);
            float cz = Mathf.Cos(rz * 0.5f);
            float sz = Mathf.Sin(rz * 0.5f);
            return SanitizeQuaternion(new Quaternion(
                sx * cy * cz + cx * sy * sz,
                cx * sy * cz - sx * cy * sz,
                cx * cy * sz + sx * sy * cz,
                cx * cy * cz - sx * sy * sz));
        }
    }
}
