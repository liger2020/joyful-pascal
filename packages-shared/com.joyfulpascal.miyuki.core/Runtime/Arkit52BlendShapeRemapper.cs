using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Maps VRM 1.0 preset expressions, visemes, blinks, and eye gaze onto standard Apple ARKit 52
    /// blendshapes for third-party glTF/VRM avatars that lack native VRM1 ExpressionKey or VRoid Fcl_* shapes.
    /// </summary>
    public static class Arkit52BlendShapeRemapper
    {
        public static readonly string[] CanonicalArkit52ShapeNames =
        {
            // Eyes (14)
            "eyeBlinkLeft", "eyeLookDownLeft", "eyeLookInLeft", "eyeLookOutLeft", "eyeLookUpLeft", "eyeSquintLeft", "eyeWideLeft",
            "eyeBlinkRight", "eyeLookDownRight", "eyeLookInRight", "eyeLookOutRight", "eyeLookUpRight", "eyeSquintRight", "eyeWideRight",
            // Jaw (4)
            "jawForward", "jawLeft", "jawRight", "jawOpen",
            // Mouth (23)
            "mouthClose", "mouthFunnel", "mouthPucker", "mouthLeft", "mouthRight",
            "mouthSmileLeft", "mouthSmileRight", "mouthFrownLeft", "mouthFrownRight",
            "mouthDimpleLeft", "mouthDimpleRight", "mouthStretchLeft", "mouthStretchRight",
            "mouthRollLower", "mouthRollUpper", "mouthShrugLower", "mouthShrugUpper",
            "mouthPressLeft", "mouthPressRight", "mouthLowerDownLeft", "mouthLowerDownRight",
            "mouthUpperUpLeft", "mouthUpperUpRight",
            // Brows (5)
            "browDownLeft", "browDownRight", "browInnerUp", "browOuterUpLeft", "browOuterUpRight",
            // Cheeks (3)
            "cheekPuff", "cheekSquintLeft", "cheekSquintRight",
            // Nose (2)
            "noseSneerLeft", "noseSneerRight",
            // Tongue (1)
            "tongueOut"
        };

        public static readonly string[] RemappableMicroExpressionNames =
        {
            "softCatSmile", "sleepyHalfLid", "curiousPout", "yawnOpen"
        };

        public static readonly string[] MicroExpressionArkit52ShapeNames =
        {
            "mouthSmileLeft", "mouthSmileRight",
            "cheekSquintLeft", "cheekSquintRight",
            "eyeBlinkLeft", "eyeBlinkRight",
            "eyeSquintLeft", "eyeSquintRight",
            "mouthPucker", "mouthFunnel",
            "browInnerUp", "jawOpen"
        };

        public static readonly string[] SpeechArkit52ShapeNames =
        {
            "jawOpen",
            "mouthClose",
            "mouthFunnel",
            "mouthPucker",
            "mouthRollLower",
            "mouthRollUpper",
            "mouthPressLeft",
            "mouthPressRight",
            "mouthStretchLeft",
            "mouthStretchRight",
            "mouthSmileLeft",
            "mouthSmileRight",
            "mouthLowerDownLeft",
            "mouthLowerDownRight",
            "mouthUpperUpLeft",
            "mouthUpperUpRight",
            "mouthShrugUpper",
            "tongueOut",
            "browInnerUp",
            "browOuterUpLeft",
            "browOuterUpRight",
            "cheekSquintLeft",
            "cheekSquintRight"
        };

        public static readonly (string left, string right)[] Arkit52MirrorPairs =
        {
            ("eyeBlinkLeft", "eyeBlinkRight"),
            ("eyeLookDownLeft", "eyeLookDownRight"),
            ("eyeLookInLeft", "eyeLookInRight"),
            ("eyeLookOutLeft", "eyeLookOutRight"),
            ("eyeLookUpLeft", "eyeLookUpRight"),
            ("eyeSquintLeft", "eyeSquintRight"),
            ("eyeWideLeft", "eyeWideRight"),
            ("jawLeft", "jawRight"),
            ("mouthLeft", "mouthRight"),
            ("mouthSmileLeft", "mouthSmileRight"),
            ("mouthFrownLeft", "mouthFrownRight"),
            ("mouthDimpleLeft", "mouthDimpleRight"),
            ("mouthStretchLeft", "mouthStretchRight"),
            ("mouthPressLeft", "mouthPressRight"),
            ("mouthLowerDownLeft", "mouthLowerDownRight"),
            ("mouthUpperUpLeft", "mouthUpperUpRight"),
            ("browDownLeft", "browDownRight"),
            ("browOuterUpLeft", "browOuterUpRight"),
            ("cheekSquintLeft", "cheekSquintRight"),
            ("noseSneerLeft", "noseSneerRight")
        };

        private static readonly Dictionary<string, string> NormalizedToCanonicalMap = BuildNormalizedLookup();
        private static readonly Dictionary<string, string> Arkit52MirrorLookup = BuildArkitMirrorLookup();

        private static Dictionary<string, string> BuildArkitMirrorLookup()
        {
            var map = new Dictionary<string, string>(Arkit52MirrorPairs.Length * 2, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Arkit52MirrorPairs.Length; i++)
            {
                var (l, r) = Arkit52MirrorPairs[i];
                map[l] = r;
                map[r] = l;
            }
            return map;
        }

        public static bool TryGetMirroredArkit52Key(string key, out string mirrored)
        {
            if (!string.IsNullOrEmpty(key) && Arkit52MirrorLookup.TryGetValue(key, out mirrored))
            {
                return true;
            }
            mirrored = key;
            return false;
        }

        /// <summary>
        /// Synthesizes VRM 1.0 preset and Character 2.0 micro-expression weights from incoming
        /// live ARKit-52 blendshape weights for Tier 3 avatars (such as shiba_miyuki.vrm) that
        /// do not carry native ARKit-52 mesh morphs.
        /// </summary>
        public static void SynthesizeVrmPresetsFromArkit52(
            IReadOnlyDictionary<string, float> arkit52,
            Dictionary<string, float> outVrmWeights)
        {
            if (outVrmWeights == null) return;
            outVrmWeights.Clear();
            if (arkit52 == null || arkit52.Count == 0) return;

            float R(string key)
            {
                if (!arkit52.TryGetValue(key, out float val)) return 0f;
                return (!float.IsNaN(val) && !float.IsInfinity(val)) ? Mathf.Clamp01(val) : 0f;
            }

            float blinkL = R("eyeBlinkLeft");
            float blinkR = R("eyeBlinkRight");
            float blinkCommon = Mathf.Min(blinkL, blinkR);
            if (blinkCommon > 0.001f) outVrmWeights["blink"] = blinkCommon;
            if (blinkL > 0.001f) outVrmWeights["blinkLeft"] = blinkL;
            if (blinkR > 0.001f) outVrmWeights["blinkRight"] = blinkR;

            float lookUp = 0.5f * (R("eyeLookUpLeft") + R("eyeLookUpRight"));
            float lookDown = 0.5f * (R("eyeLookDownLeft") + R("eyeLookDownRight"));
            float lookLeft = 0.5f * (R("eyeLookOutLeft") + R("eyeLookInRight"));
            float lookRight = 0.5f * (R("eyeLookInLeft") + R("eyeLookOutRight"));
            if (lookUp > 0.005f) outVrmWeights["lookUp"] = lookUp;
            if (lookDown > 0.005f) outVrmWeights["lookDown"] = lookDown;
            if (lookLeft > 0.005f) outVrmWeights["lookLeft"] = lookLeft;
            if (lookRight > 0.005f) outVrmWeights["lookRight"] = lookRight;

            float jawOpen = R("jawOpen");
            float mouthClose = R("mouthClose");
            float mouthFunnel = R("mouthFunnel");
            float mouthPucker = R("mouthPucker");
            float stretch = 0.5f * (R("mouthStretchLeft") + R("mouthStretchRight"));
            float smile = 0.5f * (R("mouthSmileLeft") + R("mouthSmileRight"));
            float frown = 0.5f * (R("mouthFrownLeft") + R("mouthFrownRight"));
            float cheekSquint = 0.5f * (R("cheekSquintLeft") + R("cheekSquintRight"));
            float eyeWide = 0.5f * (R("eyeWideLeft") + R("eyeWideRight"));
            float browInnerUp = R("browInnerUp");
            float browOuterUp = 0.5f * (R("browOuterUpLeft") + R("browOuterUpRight"));
            float browDown = 0.5f * (R("browDownLeft") + R("browDownRight"));
            float noseSneer = 0.5f * (R("noseSneerLeft") + R("noseSneerRight"));
            float eyeSquint = 0.5f * (R("eyeSquintLeft") + R("eyeSquintRight"));

            float openSuppress = 1f - mouthClose * 0.85f;
            float oh = Mathf.Clamp01((mouthFunnel * 0.85f + jawOpen * mouthPucker * 0.45f) * openSuppress);
            float ou = Mathf.Clamp01((mouthPucker * 0.88f - oh * 0.30f) * openSuppress);
            float aa = Mathf.Clamp01((jawOpen * 0.95f - oh * 0.55f - ou * 0.35f) * openSuppress);
            float ee = Mathf.Clamp01((stretch * 0.72f + smile * 0.30f) * Mathf.Clamp01(0.35f + jawOpen) * openSuppress);
            float ih = Mathf.Clamp01((stretch * 0.65f * (1f - jawOpen * 0.55f)) * openSuppress);

            if (aa > 0.005f) outVrmWeights["aa"] = aa;
            if (oh > 0.005f) outVrmWeights["oh"] = oh;
            if (ou > 0.005f) outVrmWeights["ou"] = ou;
            if (ee > 0.005f) outVrmWeights["ee"] = ee;
            if (ih > 0.005f) outVrmWeights["ih"] = ih;

            float happy = Mathf.Clamp01(smile * 0.75f + cheekSquint * 0.35f);
            float surprised = Mathf.Clamp01(eyeWide * 0.65f + browInnerUp * 0.35f + browOuterUp * 0.30f);
            float angry = Mathf.Clamp01(browDown * 0.75f + noseSneer * 0.40f);
            float sad = Mathf.Clamp01(frown * 0.75f + browInnerUp * 0.35f * (1f - eyeWide));
            if (happy > 0.02f) outVrmWeights["happy"] = Mathf.Min(0.75f, happy);
            if (surprised > 0.02f) outVrmWeights["surprised"] = Mathf.Min(0.85f, surprised);
            if (angry > 0.02f) outVrmWeights["angry"] = Mathf.Min(0.85f, angry);
            if (sad > 0.02f) outVrmWeights["sad"] = Mathf.Min(0.85f, sad);

            if (smile > 0.05f) outVrmWeights["softCatSmile"] = Mathf.Clamp01(smile * 0.85f);
            if (mouthPucker > 0.20f && jawOpen < 0.25f) outVrmWeights["curiousPout"] = Mathf.Clamp01(mouthPucker * 0.80f);
            if (eyeSquint > 0.25f && blinkCommon < 0.50f) outVrmWeights["sleepyHalfLid"] = Mathf.Clamp01(eyeSquint * 0.65f);
        }

        private static Dictionary<string, string> BuildNormalizedLookup()
        {
            var map = new Dictionary<string, string>(CanonicalArkit52ShapeNames.Length, StringComparer.Ordinal);
            for (int i = 0; i < CanonicalArkit52ShapeNames.Length; i++)
            {
                string canonical = CanonicalArkit52ShapeNames[i];
                map[canonical.ToLowerInvariant()] = canonical;
            }
            return map;
        }

        /// <summary>
        /// Normalizes a raw mesh blendshape name by stripping common vendor prefixes
        /// (e.g. ARKit., blendShape1., Face.), removing underscores/spaces/hyphens, and lowercasing.
        /// Returns empty string when null/whitespace.
        /// </summary>
        public static string NormalizeShapeToken(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return string.Empty;

            string s = rawName.Trim();
            while (true)
            {
                if (s.StartsWith("ARKit.", StringComparison.OrdinalIgnoreCase))
                {
                    s = s.Substring(6);
                    continue;
                }
                if (s.StartsWith("blendShape1.", StringComparison.OrdinalIgnoreCase))
                {
                    s = s.Substring(12);
                    continue;
                }
                if (s.StartsWith("Face.", StringComparison.OrdinalIgnoreCase))
                {
                    s = s.Substring(5);
                    continue;
                }
                int dotIdx = s.IndexOf('.');
                if (dotIdx >= 0 && dotIdx < s.Length - 1)
                {
                    string prefix = s.Substring(0, dotIdx);
                    if (prefix.StartsWith("blendShape", StringComparison.OrdinalIgnoreCase) ||
                        prefix.Equals("arkit", StringComparison.OrdinalIgnoreCase) ||
                        prefix.Equals("face", StringComparison.OrdinalIgnoreCase) ||
                        prefix.Equals("bs", StringComparison.OrdinalIgnoreCase) ||
                        prefix.Equals("morph", StringComparison.OrdinalIgnoreCase))
                    {
                        s = s.Substring(dotIdx + 1);
                        continue;
                    }
                }
                break;
            }

            if (s.Length == 0) return string.Empty;

            Span<char> buf = s.Length <= 128 ? stackalloc char[s.Length] : new char[s.Length];
            int count = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '_' || c == '-' || c == ' ') continue;
                buf[count++] = char.ToLowerInvariant(c);
            }
            return count == 0 ? string.Empty : new string(buf.Slice(0, count));
        }

        /// <summary>
        /// Attempts to match a raw blendshape name to one of the 52 canonical Apple ARKit blendshape names.
        /// </summary>
        public static bool TryMatchCanonicalArkit52Name(string rawName, out string canonicalName)
        {
            string token = NormalizeShapeToken(rawName);
            if (token.Length > 0 && NormalizedToCanonicalMap.TryGetValue(token, out canonicalName))
            {
                return true;
            }

            canonicalName = string.Empty;
            return false;
        }

        /// <summary>
        /// Builds a lookup from canonical ARKit 52 name to blendshape index on a SkinnedMeshRenderer.
        /// </summary>
        public static Dictionary<string, int> BuildMeshArkitIndexMap(SkinnedMeshRenderer smr)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            if (smr == null || smr.sharedMesh == null) return result;

            Mesh mesh = smr.sharedMesh;
            int count = mesh.blendShapeCount;
            for (int i = 0; i < count; i++)
            {
                string shapeName = mesh.GetBlendShapeName(i);
                if (TryMatchCanonicalArkit52Name(shapeName, out string canonical) && !result.ContainsKey(canonical))
                {
                    result[canonical] = i;
                }
            }
            return result;
        }

        /// <summary>
        /// Counts distinct canonical Apple ARKit 52 blendshapes across all SkinnedMeshRenderers under <paramref name="root"/>.
        /// </summary>
        public static int DetectArkit52Count(GameObject root)
        {
            if (root == null) return 0;
            SkinnedMeshRenderer[] renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            return DetectArkit52Count(null, renderers);
        }

        /// <summary>
        /// Counts distinct canonical Apple ARKit 52 blendshapes across the provided renderers.
        /// </summary>
        public static int DetectArkit52Count(SkinnedMeshRenderer primary, SkinnedMeshRenderer[] renderers)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            void Scan(SkinnedMeshRenderer smr)
            {
                if (smr == null || smr.sharedMesh == null) return;
                Mesh mesh = smr.sharedMesh;
                int count = mesh.blendShapeCount;
                for (int i = 0; i < count; i++)
                {
                    if (TryMatchCanonicalArkit52Name(mesh.GetBlendShapeName(i), out string canonical))
                    {
                        found.Add(canonical);
                    }
                }
            }

            if (renderers != null)
            {
                for (int i = 0; i < renderers.Length; i++)
                {
                    Scan(renderers[i]);
                }
            }
            if (primary != null)
            {
                Scan(primary);
            }

            return found.Count;
        }

        /// <summary>
        /// Evaluates composite Apple ARKit 52 blendshape weights [0..1] from VRM1 emotion, viseme,
        /// blink, and eye-look inputs, zeroing previously active shapes that are no longer driven.
        /// </summary>
        public static void EvaluateCompositeArkit52Weights(
            IReadOnlyDictionary<string, float> emotionWeights,
            IReadOnlyDictionary<string, float> visemeWeights,
            float blinkWeight,
            float blinkLeftExtra,
            float blinkRightExtra,
            float lookUpWeight,
            float lookDownWeight,
            float lookLeftWeight,
            float lookRightWeight,
            Dictionary<string, float> outWeights)
        {
            EvaluateCompositeArkit52Weights(
                emotionWeights,
                visemeWeights,
                blinkWeight,
                blinkLeftExtra,
                blinkRightExtra,
                lookUpWeight,
                lookDownWeight,
                lookLeftWeight,
                lookRightWeight,
                microExpressionWeights: null,
                outWeights);
        }

        /// <summary>
        /// Evaluates composite Apple ARKit 52 blendshape weights [0..1] from VRM1 emotion, viseme,
        /// blink, eye-look, and Character 2.0 micro-expression inputs (softCatSmile, sleepyHalfLid,
        /// curiousPout, yawnOpen), zeroing previously active shapes that are no longer driven.
        /// </summary>
        public static void EvaluateCompositeArkit52Weights(
            IReadOnlyDictionary<string, float> emotionWeights,
            IReadOnlyDictionary<string, float> visemeWeights,
            float blinkWeight,
            float blinkLeftExtra,
            float blinkRightExtra,
            float lookUpWeight,
            float lookDownWeight,
            float lookLeftWeight,
            float lookRightWeight,
            IReadOnlyDictionary<string, float> microExpressionWeights,
            Dictionary<string, float> outWeights)
        {
            EvaluateCompositeArkit52Weights(
                emotionWeights,
                visemeWeights,
                blinkWeight,
                blinkLeftExtra,
                blinkRightExtra,
                lookUpWeight,
                lookDownWeight,
                lookLeftWeight,
                lookRightWeight,
                microExpressionWeights,
                hasDirectSpeechArticulation: false,
                speechArticulation: default,
                outWeights);
        }

        /// <summary>
        /// Evaluates composite Apple ARKit 52 blendshape weights [0..1] with optional direct 23-channel
        /// audio-driven speech &amp; micro-expression co-articulation (U8), avoiding double-driving VRM vowels.
        /// </summary>
        public static void EvaluateCompositeArkit52Weights(
            IReadOnlyDictionary<string, float> emotionWeights,
            IReadOnlyDictionary<string, float> visemeWeights,
            float blinkWeight,
            float blinkLeftExtra,
            float blinkRightExtra,
            float lookUpWeight,
            float lookDownWeight,
            float lookLeftWeight,
            float lookRightWeight,
            IReadOnlyDictionary<string, float> microExpressionWeights,
            bool hasDirectSpeechArticulation,
            in SpeechArticulationFrame speechArticulation,
            Dictionary<string, float> outWeights,
            float directSpeechBlend01 = 1f)
        {
            if (outWeights == null) return;

            for (int i = 0; i < CanonicalArkit52ShapeNames.Length; i++)
            {
                outWeights[CanonicalArkit52ShapeNames[i]] = 0f;
            }

            void Add(string shape, float delta)
            {
                if (delta <= 0f) return;
                outWeights.TryGetValue(shape, out float cur);
                outWeights[shape] = Mathf.Clamp01(cur + delta);
            }

            float Read(IReadOnlyDictionary<string, float> dict, string key)
            {
                if (dict == null || !dict.TryGetValue(key, out float val)) return 0f;
                return (!float.IsNaN(val) && !float.IsInfinity(val)) ? Mathf.Clamp01(val) : 0f;
            }

            // 1. Emotions
            float happy = Read(emotionWeights, "happy");
            if (happy > 0f)
            {
                Add("mouthSmileLeft", happy * 0.85f);
                Add("mouthSmileRight", happy * 0.85f);
                Add("cheekSquintLeft", happy * 0.55f);
                Add("cheekSquintRight", happy * 0.55f);
                Add("eyeSquintLeft", happy * 0.35f);
                Add("eyeSquintRight", happy * 0.35f);
                Add("browOuterUpLeft", happy * 0.15f);
                Add("browOuterUpRight", happy * 0.15f);
            }

            float relaxed = Read(emotionWeights, "relaxed");
            if (relaxed > 0f)
            {
                Add("mouthSmileLeft", relaxed * 0.42f);
                Add("mouthSmileRight", relaxed * 0.42f);
                Add("eyeSquintLeft", relaxed * 0.28f);
                Add("eyeSquintRight", relaxed * 0.28f);
                Add("browInnerUp", relaxed * 0.14f);
            }

            float sad = Read(emotionWeights, "sad");
            if (sad > 0f)
            {
                Add("mouthFrownLeft", sad * 0.72f);
                Add("mouthFrownRight", sad * 0.72f);
                Add("browInnerUp", sad * 0.75f);
                Add("browDownLeft", sad * 0.20f);
                Add("browDownRight", sad * 0.20f);
                Add("mouthShrugLower", sad * 0.25f);
            }

            float angry = Read(emotionWeights, "angry");
            if (angry > 0f)
            {
                Add("browDownLeft", angry * 0.85f);
                Add("browDownRight", angry * 0.85f);
                Add("noseSneerLeft", angry * 0.45f);
                Add("noseSneerRight", angry * 0.45f);
                Add("mouthFrownLeft", angry * 0.45f);
                Add("mouthFrownRight", angry * 0.45f);
                Add("mouthPressLeft", angry * 0.35f);
                Add("mouthPressRight", angry * 0.35f);
                Add("jawForward", angry * 0.20f);
            }

            float surprised = Read(emotionWeights, "surprised");
            if (surprised > 0f)
            {
                Add("eyeWideLeft", surprised * 0.80f);
                Add("eyeWideRight", surprised * 0.80f);
                Add("browInnerUp", surprised * 0.70f);
                Add("browOuterUpLeft", surprised * 0.65f);
                Add("browOuterUpRight", surprised * 0.65f);
                Add("jawOpen", surprised * 0.38f);
            }

            // 2. Lip-sync visemes (or direct U8 23-channel ARKit-52 co-articulation with smooth cross-fade blend)
            float speechBlend = hasDirectSpeechArticulation ? SpeechArticulationFrame.ClampSafe01(directSpeechBlend01) : 0f;
            float visemeScale = 1f - speechBlend;
            if (speechBlend > 0.001f)
            {
                SpeechArticulationFrame scaledSpeech = SpeechArticulationFrame.ScaleAll(in speechArticulation, speechBlend);
                AccumulateSpeechArticulationWeights(in scaledSpeech, outWeights);
            }
            if (visemeScale > 0.001f)
            {
                float aa = Read(visemeWeights, "aa") * visemeScale;
                if (aa > 0f)
                {
                    Add("jawOpen", aa * 0.78f);
                    Add("mouthLowerDownLeft", aa * 0.35f);
                    Add("mouthLowerDownRight", aa * 0.35f);
                }

                float ih = Read(visemeWeights, "ih") * visemeScale;
                if (ih > 0f)
                {
                    Add("mouthStretchLeft", ih * 0.55f);
                    Add("mouthStretchRight", ih * 0.55f);
                    Add("mouthUpperUpLeft", ih * 0.25f);
                    Add("mouthUpperUpRight", ih * 0.25f);
                    Add("jawOpen", ih * 0.22f);
                }

                float ou = Read(visemeWeights, "ou") * visemeScale;
                if (ou > 0f)
                {
                    Add("mouthPucker", ou * 0.82f);
                    Add("mouthFunnel", ou * 0.45f);
                    Add("jawOpen", ou * 0.25f);
                }

                float ee = Read(visemeWeights, "ee") * visemeScale;
                if (ee > 0f)
                {
                    Add("mouthStretchLeft", ee * 0.65f);
                    Add("mouthStretchRight", ee * 0.65f);
                    Add("mouthSmileLeft", ee * 0.30f);
                    Add("mouthSmileRight", ee * 0.30f);
                    Add("jawOpen", ee * 0.20f);
                }

                float oh = Read(visemeWeights, "oh") * visemeScale;
                if (oh > 0f)
                {
                    Add("mouthFunnel", oh * 0.82f);
                    Add("jawOpen", oh * 0.52f);
                    Add("mouthPucker", oh * 0.35f);
                }
            }

            // 3. Blink
            float safeBlink = (!float.IsNaN(blinkWeight) && !float.IsInfinity(blinkWeight)) ? Mathf.Clamp01(blinkWeight) : 0f;
            float safeBlinkL = (!float.IsNaN(blinkLeftExtra) && !float.IsInfinity(blinkLeftExtra)) ? Mathf.Clamp01(blinkLeftExtra) : 0f;
            float safeBlinkR = (!float.IsNaN(blinkRightExtra) && !float.IsInfinity(blinkRightExtra)) ? Mathf.Clamp01(blinkRightExtra) : 0f;
            Add("eyeBlinkLeft", Mathf.Max(safeBlink, safeBlinkL));
            Add("eyeBlinkRight", Mathf.Max(safeBlink, safeBlinkR));

            // 4. Eye gaze
            float safeUp = (!float.IsNaN(lookUpWeight) && !float.IsInfinity(lookUpWeight)) ? Mathf.Clamp01(lookUpWeight) : 0f;
            float safeDown = (!float.IsNaN(lookDownWeight) && !float.IsInfinity(lookDownWeight)) ? Mathf.Clamp01(lookDownWeight) : 0f;
            float safeLeft = (!float.IsNaN(lookLeftWeight) && !float.IsInfinity(lookLeftWeight)) ? Mathf.Clamp01(lookLeftWeight) : 0f;
            float safeRight = (!float.IsNaN(lookRightWeight) && !float.IsInfinity(lookRightWeight)) ? Mathf.Clamp01(lookRightWeight) : 0f;

            if (safeUp > 0f)
            {
                Add("eyeLookUpLeft", safeUp);
                Add("eyeLookUpRight", safeUp);
            }
            if (safeDown > 0f)
            {
                Add("eyeLookDownLeft", safeDown);
                Add("eyeLookDownRight", safeDown);
            }
            if (safeLeft > 0f)
            {
                Add("eyeLookOutLeft", safeLeft);
                Add("eyeLookInRight", safeLeft);
            }
            if (safeRight > 0f)
            {
                Add("eyeLookInLeft", safeRight);
                Add("eyeLookOutRight", safeRight);
            }

            // 5. Micro-expressions (softCatSmile, sleepyHalfLid, curiousPout, yawnOpen)
            AccumulateMicroExpressionWeights(microExpressionWeights, outWeights);
        }

        /// <summary>
        /// Evaluates ONLY the ARKit 52 shapes driven by micro-expressions (for hybrid VRM1+ARKit52
        /// avatars where VRM1 Runtime drives standard emotions/visemes while ARKit 52 handles missing
        /// custom micro-expression shapes).
        /// </summary>
        public static void EvaluateMicroExpressionArkit52Weights(
            IReadOnlyDictionary<string, float> microExpressionWeights,
            Dictionary<string, float> outWeights)
        {
            if (outWeights == null) return;
            for (int i = 0; i < MicroExpressionArkit52ShapeNames.Length; i++)
            {
                outWeights[MicroExpressionArkit52ShapeNames[i]] = 0f;
            }
            AccumulateMicroExpressionWeights(microExpressionWeights, outWeights);
        }

        /// <summary>
        /// Evaluates ONLY the 23 ARKit 52 speech &amp; prosody shapes for hybrid VRM10+ARKit52 avatars.
        /// </summary>
        public static void EvaluateSpeechCoarticulationArkit52Weights(
            in SpeechArticulationFrame frame,
            Dictionary<string, float> outWeights)
        {
            if (outWeights == null) return;
            for (int i = 0; i < SpeechArkit52ShapeNames.Length; i++)
            {
                outWeights[SpeechArkit52ShapeNames[i]] = 0f;
            }
            AccumulateSpeechArticulationWeights(in frame, outWeights);
        }

        private static void AccumulateSpeechArticulationWeights(
            in SpeechArticulationFrame frame,
            Dictionary<string, float> outWeights)
        {
            if (outWeights == null) return;

            void Add(string shape, float delta)
            {
                if (delta <= 0.0001f || float.IsNaN(delta) || float.IsInfinity(delta)) return;
                outWeights.TryGetValue(shape, out float cur);
                outWeights[shape] = Mathf.Clamp01(cur + delta);
            }

            Add("jawOpen", frame.JawOpen);
            Add("mouthClose", frame.MouthClose);
            Add("mouthFunnel", frame.MouthFunnel);
            Add("mouthPucker", frame.MouthPucker);
            Add("mouthRollLower", frame.MouthRollLower);
            Add("mouthRollUpper", frame.MouthRollUpper);
            Add("mouthPressLeft", frame.MouthPress);
            Add("mouthPressRight", frame.MouthPress);
            Add("mouthStretchLeft", frame.MouthStretch);
            Add("mouthStretchRight", frame.MouthStretch);
            Add("mouthSmileLeft", frame.MouthSmile);
            Add("mouthSmileRight", frame.MouthSmile);
            Add("mouthLowerDownLeft", frame.MouthLowerDown);
            Add("mouthLowerDownRight", frame.MouthLowerDown);
            Add("mouthUpperUpLeft", frame.MouthUpperUp);
            Add("mouthUpperUpRight", frame.MouthUpperUp);
            Add("mouthShrugUpper", frame.MouthShrugUpper);
            Add("tongueOut", frame.TongueOut);
            Add("browInnerUp", frame.BrowInnerUp);
            Add("browOuterUpLeft", frame.BrowOuterUp);
            Add("browOuterUpRight", frame.BrowOuterUp);
            Add("cheekSquintLeft", frame.CheekSquint);
            Add("cheekSquintRight", frame.CheekSquint);
        }

        private static void AccumulateMicroExpressionWeights(
            IReadOnlyDictionary<string, float> microExpressionWeights,
            Dictionary<string, float> outWeights)
        {
            if (microExpressionWeights == null || outWeights == null) return;

            void Add(string shape, float delta)
            {
                if (delta <= 0f) return;
                outWeights.TryGetValue(shape, out float cur);
                outWeights[shape] = Mathf.Clamp01(cur + delta);
            }

            float softCatSmile = 0f;
            float sleepyHalfLid = 0f;
            float curiousPout = 0f;
            float yawnOpen = 0f;

            void AccumulateEntry(string key, float rawVal)
            {
                if (string.IsNullOrEmpty(key)) return;
                float val = (!float.IsNaN(rawVal) && !float.IsInfinity(rawVal)) ? Mathf.Clamp01(rawVal) : 0f;
                if (val <= 0f) return;

                if (string.Equals(key, "softCatSmile", StringComparison.OrdinalIgnoreCase))
                {
                    softCatSmile = Mathf.Max(softCatSmile, val);
                }
                else if (string.Equals(key, "sleepyHalfLid", StringComparison.OrdinalIgnoreCase))
                {
                    sleepyHalfLid = Mathf.Max(sleepyHalfLid, val);
                }
                else if (string.Equals(key, "curiousPout", StringComparison.OrdinalIgnoreCase))
                {
                    curiousPout = Mathf.Max(curiousPout, val);
                }
                else if (string.Equals(key, "yawnOpen", StringComparison.OrdinalIgnoreCase))
                {
                    yawnOpen = Mathf.Max(yawnOpen, val);
                }
            }

            if (microExpressionWeights is Dictionary<string, float> concreteMicro)
            {
                foreach (var kvp in concreteMicro)
                {
                    AccumulateEntry(kvp.Key, kvp.Value);
                }
            }
            else
            {
                foreach (var kvp in microExpressionWeights)
                {
                    AccumulateEntry(kvp.Key, kvp.Value);
                }
            }

            if (softCatSmile > 0f)
            {
                Add("mouthSmileLeft", softCatSmile * 0.42f);
                Add("mouthSmileRight", softCatSmile * 0.42f);
                Add("cheekSquintLeft", softCatSmile * 0.28f);
                Add("cheekSquintRight", softCatSmile * 0.28f);
            }

            if (sleepyHalfLid > 0f)
            {
                Add("eyeBlinkLeft", sleepyHalfLid * 0.48f);
                Add("eyeBlinkRight", sleepyHalfLid * 0.48f);
                Add("eyeSquintLeft", sleepyHalfLid * 0.36f);
                Add("eyeSquintRight", sleepyHalfLid * 0.36f);
            }

            if (curiousPout > 0f)
            {
                Add("mouthPucker", curiousPout * 0.68f);
                Add("mouthFunnel", curiousPout * 0.26f);
                Add("browInnerUp", curiousPout * 0.38f);
            }

            if (yawnOpen > 0f)
            {
                Add("jawOpen", yawnOpen * 0.85f);
                Add("mouthFunnel", yawnOpen * 0.42f);
                Add("eyeBlinkLeft", yawnOpen * 0.45f);
                Add("eyeBlinkRight", yawnOpen * 0.45f);
            }
        }
    }
}
