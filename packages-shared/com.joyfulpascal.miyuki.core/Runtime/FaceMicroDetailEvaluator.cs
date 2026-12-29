using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// 4-channel dynamic facial micro-detail shader driver:
    /// X = browFurrow (glabella crease), Y = smileDimple (nasolabial/cheek fold),
    /// Z = cheekBlush (capillary blush boost), W = tearMeniscus (lower-lid wet sheen).
    /// </summary>
    public readonly struct FaceMicroDetailWeights
    {
        public readonly float BrowFurrow;
        public readonly float SmileDimple;
        public readonly float CheekBlush;
        public readonly float TearMeniscus;

        public FaceMicroDetailWeights(float browFurrow, float smileDimple, float cheekBlush, float tearMeniscus)
        {
            BrowFurrow = SafeClamp01(browFurrow);
            SmileDimple = SafeClamp01(smileDimple);
            CheekBlush = SafeClamp01(cheekBlush);
            TearMeniscus = SafeClamp01(tearMeniscus);
        }

        public Vector4 ToVector4() => new Vector4(BrowFurrow, SmileDimple, CheekBlush, TearMeniscus);

        public static readonly FaceMicroDetailWeights Zero = new FaceMicroDetailWeights(0f, 0f, 0f, 0f);

        private static float SafeClamp01(float v) =>
            (float.IsNaN(v) || float.IsInfinity(v)) ? 0f : Mathf.Clamp01(v);
    }

    /// <summary>
    /// Pure-managed deterministic evaluator mapping ARKit-52 blendshapes, emotion weights,
    /// and micro-expression biases to 4-channel shader micro-detail weights matching
    /// tests/golden/u4_sdf_microcrease_shaderlab_vectors.json.
    /// </summary>
    public static class FaceMicroDetailEvaluator
    {
        public const float DefaultMicroCreaseStrength = 0.45f;
        public const float DefaultTearMeniscusBoost = 0.35f;
        public const float DefaultBlushBoost = 0.25f;

        public static FaceMicroDetailWeights Evaluate(
            IReadOnlyDictionary<string, float> arkitWeights,
            IReadOnlyDictionary<string, float> emotionWeights,
            IReadOnlyDictionary<string, float> microWeights)
        {
            float browDown = 0.5f * (Read(arkitWeights, "browDownLeft") + Read(arkitWeights, "browDownRight"));
            float noseSneer = 0.5f * (Read(arkitWeights, "noseSneerLeft") + Read(arkitWeights, "noseSneerRight"));
            float smileAvg = 0.5f * (Read(arkitWeights, "mouthSmileLeft") + Read(arkitWeights, "mouthSmileRight"));
            float cheekSquint = 0.5f * (Read(arkitWeights, "cheekSquintLeft") + Read(arkitWeights, "cheekSquintRight"));
            float eyeSquint = 0.5f * (Read(arkitWeights, "eyeSquintLeft") + Read(arkitWeights, "eyeSquintRight"));
            float eyeWide = 0.5f * (Read(arkitWeights, "eyeWideLeft") + Read(arkitWeights, "eyeWideRight"));
            float browInnerUp = Read(arkitWeights, "browInnerUp");
            float cheekPuff = Read(arkitWeights, "cheekPuff");

            float happy = Read(emotionWeights, "happy");
            float angry = Read(emotionWeights, "angry");
            float sad = Read(emotionWeights, "sad");
            float surprised = Read(emotionWeights, "surprised");

            float cheekBlushMicro = Read(microWeights, "cheekBlush");
            float softCatSmile = Read(microWeights, "softCatSmile");

            return EvaluateRaw(
                browDown,
                noseSneer,
                smileAvg,
                cheekSquint,
                eyeSquint,
                eyeWide,
                browInnerUp,
                cheekPuff,
                happy,
                angry,
                sad,
                surprised,
                cheekBlushMicro,
                softCatSmile);
        }

        public static FaceMicroDetailWeights EvaluateRaw(
            float browDownAvg,
            float noseSneerAvg,
            float smileAvg,
            float cheekSquintAvg,
            float eyeSquintAvg,
            float eyeWideAvg,
            float browInnerUp,
            float cheekPuff,
            float happy,
            float angry,
            float sad,
            float surprised,
            float cheekBlushMicro,
            float softCatSmile)
        {
            browDownAvg = Safe01(browDownAvg);
            noseSneerAvg = Safe01(noseSneerAvg);
            smileAvg = Safe01(smileAvg);
            cheekSquintAvg = Safe01(cheekSquintAvg);
            eyeSquintAvg = Safe01(eyeSquintAvg);
            eyeWideAvg = Safe01(eyeWideAvg);
            browInnerUp = Safe01(browInnerUp);
            cheekPuff = Safe01(cheekPuff);
            happy = Safe01(happy);
            angry = Safe01(angry);
            sad = Safe01(sad);
            surprised = Safe01(surprised);
            cheekBlushMicro = Safe01(cheekBlushMicro);
            softCatSmile = Safe01(softCatSmile);

            float browFurrow = Mathf.Clamp01(
                0.70f * browDownAvg +
                0.35f * noseSneerAvg +
                0.55f * angry +
                0.25f * sad * (1f - smileAvg));

            float smileDimple = Mathf.Clamp01(
                0.65f * smileAvg +
                0.35f * cheekSquintAvg +
                0.45f * happy +
                0.30f * softCatSmile);

            float cheekBlush = Mathf.Clamp01(
                0.85f * cheekBlushMicro +
                0.30f * cheekSquintAvg +
                0.22f * happy +
                0.15f * angry +
                0.20f * cheekPuff);

            float tearMeniscus = Mathf.Clamp01(
                0.55f * sad +
                0.35f * browInnerUp +
                0.25f * eyeSquintAvg +
                0.20f * happy * cheekSquintAvg +
                0.18f * eyeWideAvg * surprised);

            return new FaceMicroDetailWeights(browFurrow, smileDimple, cheekBlush, tearMeniscus);
        }

        public static Vector4 DampToward(Vector4 current, Vector4 target, float dt, float responseRate = 12f)
        {
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)) return target;
            float t = 1f - Mathf.Exp(-Mathf.Max(1f, responseRate) * dt);
            return Vector4.Lerp(current, target, Mathf.Clamp01(t));
        }

        private static float Read(IReadOnlyDictionary<string, float> dict, string key)
        {
            if (dict == null || !dict.TryGetValue(key, out float v)) return 0f;
            return Safe01(v);
        }

        private static float Safe01(float v) =>
            (float.IsNaN(v) || float.IsInfinity(v)) ? 0f : Mathf.Clamp01(v);
    }
}
