using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class DesktopArkit52LipSyncTests
    {
        private sealed class FakeVisemeSapiProvider : IVisemeVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakeSapiVisemeVoice";
            public int CurrentVisemeId { get; set; } = -1;

            public void Speak(string text, float rate, float volume)
            {
                IsSpeaking = true;
            }

            public void Stop()
            {
                IsSpeaking = false;
                CurrentVisemeId = -1;
            }

            public void Dispose() => Stop();
        }

        private sealed class FakeLivePoseProvider : ILivePoseOverrideProvider
        {
            public bool IsLivePoseOverrideActive { get; set; } = true;
            public LivePoseFrame Frame { get; set; } = new LivePoseFrame();

            public bool TrySampleLivePose(out LivePoseFrame frame)
            {
                frame = Frame;
                return IsLivePoseOverrideActive && frame != null;
            }
        }

        private static string LocateGoldenVectorsPath()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "tests", "golden", "u8_arkit52_lipsync_vectors.json"));
            Assert.That(File.Exists(path), Is.True, $"Missing U8 golden vectors file at {path}");
            return path;
        }

        private static float[] SynthesizeSineSum(int sampleRate, int count, float[] freqs, float[] amps)
        {
            var buf = new float[count];
            for (int i = 0; i < count; i++)
            {
                double sum = 0d;
                double t = i / (double)sampleRate;
                for (int k = 0; k < freqs.Length; k++)
                {
                    sum += amps[k] * Math.Sin(2d * Math.PI * freqs[k] * t);
                }
                buf[i] = (float)sum;
            }
            return buf;
        }

        private static SkinnedMeshRenderer CreateTestMeshWithBlendShapes(string name, params string[] shapeNames)
        {
            var go = new GameObject(name);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            var mesh = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 }
            };
            var delta = new[] { Vector3.zero, Vector3.up * 0.01f, Vector3.zero };
            for (int i = 0; i < shapeNames.Length; i++)
            {
                mesh.AddBlendShapeFrame(shapeNames[i], 100f, delta, null, null);
            }
            smr.sharedMesh = mesh;
            return smr;
        }

        [Test]
        public void GoldenVectors_AcousticsPhonemesSapiVoiceVoxAndScaling_MatchContract()
        {
            string rawJson = File.ReadAllText(LocateGoldenVectorsPath());
            Assert.That(MiniJson.TryDeserialize(rawJson, out object rootRaw, out string err), Is.True, err);
            var root = (Dictionary<string, object>)rootRaw;

            // 1. Acoustic spectral vectors
            var acousticList = (List<object>)root["acousticVectors"];
            Assert.That(acousticList.Count, Is.GreaterThanOrEqualTo(5));
            for (int i = 0; i < acousticList.Count; i++)
            {
                var vec = (Dictionary<string, object>)acousticList[i];
                string id = (string)vec["id"];
                int sr = Convert.ToInt32(vec["sampleRate"]);
                string kind = (string)vec["kind"];
                float[] pcm;
                if (kind == "silence")
                {
                    pcm = new float[512];
                }
                else
                {
                    var fRaw = (List<object>)vec["freqsHz"];
                    var aRaw = (List<object>)vec["amps"];
                    var freqs = new float[fRaw.Count];
                    var amps = new float[aRaw.Count];
                    for (int k = 0; k < fRaw.Count; k++)
                    {
                        freqs[k] = Convert.ToSingle(fRaw[k]);
                        amps[k] = Convert.ToSingle(aRaw[k]);
                    }
                    pcm = SynthesizeSineSum(sr, 512, freqs, amps);
                }

                AcousticSpeechFeatures feat = AcousticFeatureExtractor.ExtractFromPcm(pcm, 0, 1, sr);
                SpeechArticulationFrame frame = AcousticFeatureExtractor.EvaluateFrameFromAcoustics(in feat, prevRms: 0f, "happy");

                if (vec.TryGetValue("expectMaxJawOpen", out object maxJaw))
                    Assert.That(frame.JawOpen, Is.LessThanOrEqualTo(Convert.ToSingle(maxJaw)), $"[{id}] JawOpen");
                if (vec.TryGetValue("expectMinJawOpen", out object minJaw))
                    Assert.That(frame.JawOpen, Is.GreaterThanOrEqualTo(Convert.ToSingle(minJaw)), $"[{id}] JawOpen");
                if (vec.TryGetValue("expectMaxAa", out object maxAa))
                    Assert.That(frame.Aa, Is.LessThanOrEqualTo(Convert.ToSingle(maxAa)), $"[{id}] Aa");
                if (vec.TryGetValue("expectMinAa", out object minAa))
                    Assert.That(frame.Aa, Is.GreaterThanOrEqualTo(Convert.ToSingle(minAa)), $"[{id}] Aa");
                if (vec.TryGetValue("expectMaxAudioRms", out object maxRms))
                    Assert.That(frame.AudioRms, Is.LessThanOrEqualTo(Convert.ToSingle(maxRms)), $"[{id}] AudioRms");
                if (vec.TryGetValue("expectMaxMouthClose", out object maxClose))
                    Assert.That(frame.MouthClose, Is.LessThanOrEqualTo(Convert.ToSingle(maxClose)), $"[{id}] MouthClose");
                if (vec.TryGetValue("expectMinMouthPucker", out object minPuck))
                    Assert.That(frame.MouthPucker, Is.GreaterThanOrEqualTo(Convert.ToSingle(minPuck)), $"[{id}] MouthPucker");
                if (vec.TryGetValue("expectMinOuOrOh", out object minOuOh))
                    Assert.That(Mathf.Max(frame.Ou, frame.Oh), Is.GreaterThanOrEqualTo(Convert.ToSingle(minOuOh)), $"[{id}] Ou/Oh");
                if (vec.TryGetValue("expectMinMouthStretch", out object minStr))
                    Assert.That(frame.MouthStretch, Is.GreaterThanOrEqualTo(Convert.ToSingle(minStr)), $"[{id}] MouthStretch");
                if (vec.TryGetValue("expectMinIhOrEe", out object minIhEe))
                    Assert.That(Mathf.Max(frame.Ih, frame.Ee), Is.GreaterThanOrEqualTo(Convert.ToSingle(minIhEe)), $"[{id}] Ih/Ee");
            }

            // 2. EN/JA phoneme co-articulation text vectors
            var textList = (List<object>)root["phonemeTextVectors"];
            var cues = new List<CoarticulationCue>(64);
            for (int i = 0; i < textList.Count; i++)
            {
                var vec = (Dictionary<string, object>)textList[i];
                string id = (string)vec["id"];
                string text = (string)vec["text"];
                SpeechPhonemeCoarticulator.ExtractTextCoarticulationSequence(text, cues);
                Assert.That(cues.Count, Is.GreaterThan(0), $"[{id}] expected cues");

                if (vec.TryGetValue("expectClassesPresent", out object expRaw))
                {
                    var expectedClasses = (List<object>)expRaw;
                    for (int k = 0; k < expectedClasses.Count; k++)
                    {
                        string expectedName = (string)expectedClasses[k];
                        bool found = false;
                        for (int c = 0; c < cues.Count; c++)
                        {
                            if (string.Equals(cues[c].Class.ToString(), expectedName, StringComparison.Ordinal))
                            {
                                found = true;
                                break;
                            }
                        }
                        Assert.That(found, Is.True, $"[{id}] missing expected phoneme class {expectedName}");
                    }
                }

                float peakBrow = 0f;
                float peakCheek = 0f;
                bool anyQ = false;
                bool anyEx = false;
                for (int c = 0; c < cues.Count; c++)
                {
                    CoarticulationCue cue = cues[c];
                    anyQ |= cue.IsQuestion;
                    anyEx |= cue.IsExclamation;
                    SpeechArticulationFrame f = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(
                        cue.Class, cue.Intensity, 0f, 0f, cue.ProsodyBoost, cue.IsQuestion, cue.IsExclamation);
                    peakBrow = Mathf.Max(peakBrow, f.BrowInnerUp);
                    peakCheek = Mathf.Max(peakCheek, f.CheekSquint);
                }

                if (vec.TryGetValue("expectHasQuestion", out object eq) && Convert.ToBoolean(eq))
                    Assert.That(anyQ, Is.True, $"[{id}] question flag");
                if (vec.TryGetValue("expectHasExclamation", out object ex) && Convert.ToBoolean(ex))
                    Assert.That(anyEx, Is.True, $"[{id}] exclamation flag");
                if (vec.TryGetValue("expectMinPeakBrowInnerUp", out object minBrow))
                    Assert.That(peakBrow, Is.GreaterThanOrEqualTo(Convert.ToSingle(minBrow)), $"[{id}] peak BrowInnerUp");
                if (vec.TryGetValue("expectMinPeakCheekSquint", out object minCheek))
                    Assert.That(peakCheek, Is.GreaterThanOrEqualTo(Convert.ToSingle(minCheek)), $"[{id}] peak CheekSquint");
            }

            // 3. SAPI 5 viseme vectors
            var sapiList = (List<object>)root["sapiVisemeVectors"];
            for (int i = 0; i < sapiList.Count; i++)
            {
                var vec = (Dictionary<string, object>)sapiList[i];
                int visemeId = Convert.ToInt32(vec["visemeId"]);
                string expectedCls = (string)vec["expectedClass"];
                Assert.That(SpeechPhonemeCoarticulator.MapSapiVisemeId(visemeId).ToString(), Is.EqualTo(expectedCls), $"SAPI viseme {visemeId}");
            }

            // 4. VOICEVOX consonant vectors
            var vvList = (List<object>)root["voiceVoxConsonantVectors"];
            for (int i = 0; i < vvList.Count; i++)
            {
                var vec = (Dictionary<string, object>)vvList[i];
                string consonant = (string)vec["consonant"];
                string expectedCls = (string)vec["expectedClass"];
                Assert.That(SpeechPhonemeCoarticulator.MapVoiceVoxConsonant(consonant).ToString(), Is.EqualTo(expectedCls), $"VOICEVOX consonant '{consonant}'");
            }

            // 5. AnimeToon vs SemiRealisticPBR vs ASMR Whisper profile scaling
            var scaleObj = (Dictionary<string, object>)root["profileScalingExpectations"];
            SpeechArticulationFrame fullFrame = new SpeechArticulationFrame { JawOpen = 1f, BrowInnerUp = 1f, Aa = 1f };
            SpeechArticulationFrame animeScaled = SpeechArticulationFrame.ScaleForProfile(in fullFrame, ResolvedAvatarRenderProfile.AnimeToon, isAsmrWhisper: false, "happy");
            SpeechArticulationFrame pbrScaled = SpeechArticulationFrame.ScaleForProfile(in fullFrame, ResolvedAvatarRenderProfile.SemiRealisticPbr, isAsmrWhisper: false, "happy");
            SpeechArticulationFrame asmrScaled = SpeechArticulationFrame.ScaleForProfile(in fullFrame, ResolvedAvatarRenderProfile.AnimeToon, isAsmrWhisper: true, "relaxed");

            Assert.That(animeScaled.JawOpen, Is.LessThanOrEqualTo(Convert.ToSingle(scaleObj["animeJawScaleMax"])));
            Assert.That(pbrScaled.JawOpen, Is.GreaterThanOrEqualTo(Convert.ToSingle(scaleObj["pbrJawScaleMin"])));
            Assert.That(asmrScaled.JawOpen, Is.LessThanOrEqualTo(Convert.ToSingle(scaleObj["asmrWhisperJawScaleMax"])));
            Assert.That(asmrScaled.BrowInnerUp, Is.LessThanOrEqualTo(Convert.ToSingle(scaleObj["asmrWhisperBrowMax"])));
        }

        [Test]
        public void ThreeTierRetargeting_PureArkit_HybridNonDoubleDrive_AndVrm10BilabialClosure_WorkCleanly()
        {
            // Tier 1: Pure ARKit-52 mesh (no VRM1 / Fcl_* shapes)
            SkinnedMeshRenderer pureSmr = CreateTestMeshWithBlendShapes(
                "PureArkitFace",
                "jawOpen", "mouthClose", "mouthPressLeft", "mouthPressRight", "mouthRollLower",
                "mouthFunnel", "mouthPucker", "mouthStretchLeft", "mouthStretchRight",
                "browInnerUp", "cheekSquintLeft", "cheekSquintRight", "tongueOut", "eyeBlinkLeft", "eyeBlinkRight");
            // Tier 2: Hybrid VRM10 Fcl_* + ARKit-52 mesh
            SkinnedMeshRenderer hybridSmr = CreateTestMeshWithBlendShapes(
                "HybridVrmArkitFace",
                "Face.M_F00_000_00_Fcl_MTH_A", "Face.M_F00_000_00_Fcl_MTH_U", "Face.M_F00_000_00_Fcl_ALL_Joy",
                "jawOpen", "mouthClose", "mouthPressLeft", "mouthPressRight", "mouthRollLower",
                "browInnerUp", "cheekSquintLeft", "cheekSquintRight", "eyeBlinkLeft");
            // Tier 3: VRM10 + Micro-Expressions mesh (shiba_miyuki.vrm topology)
            SkinnedMeshRenderer vrm10Smr = CreateTestMeshWithBlendShapes(
                "Vrm10MiyukiFace",
                "Face.M_F00_000_00_Fcl_MTH_A", "Face.M_F00_000_00_Fcl_MTH_I", "Face.M_F00_000_00_Fcl_MTH_U",
                "Face.M_F00_000_00_Fcl_MTH_E", "Face.M_F00_000_00_Fcl_MTH_O",
                "Face.M_F00_000_00_Fcl_ALL_Surprised", "softCatSmile", "curiousPout", "yawnOpen");

            try
            {
                // --- Tier 1 Pure ARKit-52: bilabial & open vowel direct drive without unwanted yawnOpen eyeBlink ---
                var pureCtrl = new MiyukiFacialExpressionController();
                pureCtrl.SetRenderProfile(ResolvedAvatarRenderProfile.SemiRealisticPbr);
                SpeechArticulationFrame bilabial = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.Bilabial, 0.95f);
                pureCtrl.SetSpeechArticulationTarget(in bilabial);
                for (int i = 0; i < 10; i++)
                {
                    pureCtrl.StepVisemeCoarticulation(0.02f, "happy", true, null, pureSmr, new[] { pureSmr });
                    pureCtrl.StepMicroAndDrapeExpressions(isSeatedMode: true, headpatDynamicsWeight: 0f, default, null, pureSmr, new[] { pureSmr });
                }

                Assert.That(pureCtrl.HasArkit52Fallback, Is.True);
                Assert.That(pureSmr.GetBlendShapeWeight(pureSmr.sharedMesh.GetBlendShapeIndex("mouthClose")), Is.GreaterThan(55f));
                Assert.That(pureSmr.GetBlendShapeWeight(pureSmr.sharedMesh.GetBlendShapeIndex("mouthPressLeft")), Is.GreaterThan(45f));
                Assert.That(pureSmr.GetBlendShapeWeight(pureSmr.sharedMesh.GetBlendShapeIndex("jawOpen")), Is.LessThan(2f));

                SpeechArticulationFrame openAa = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 0.95f, 0f, 0f, 0.4f, isQuestion: true);
                pureCtrl.SetSpeechArticulationTarget(in openAa);
                for (int i = 0; i < 10; i++)
                {
                    pureCtrl.StepVisemeCoarticulation(0.02f, "happy", true, null, pureSmr, new[] { pureSmr });
                    pureCtrl.StepMicroAndDrapeExpressions(isSeatedMode: true, headpatDynamicsWeight: 0f, default, null, pureSmr, new[] { pureSmr });
                }
                Assert.That(pureSmr.GetBlendShapeWeight(pureSmr.sharedMesh.GetBlendShapeIndex("jawOpen")), Is.GreaterThan(50f));
                Assert.That(pureSmr.GetBlendShapeWeight(pureSmr.sharedMesh.GetBlendShapeIndex("eyeBlinkLeft")), Is.LessThan(0.5f),
                    "Tier 1 direct ARKit speech must not inject unwanted yawnOpen eyeBlink on open vowels.");

                pureCtrl.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                for (int i = 0; i < 40; i++)
                {
                    pureCtrl.StepVisemeCoarticulation(0.025f, "happy", false, null, pureSmr, new[] { pureSmr });
                    pureCtrl.StepMicroAndDrapeExpressions(isSeatedMode: true, headpatDynamicsWeight: 0f, default, null, pureSmr, new[] { pureSmr });
                }
                Assert.That(pureSmr.GetBlendShapeWeight(pureSmr.sharedMesh.GetBlendShapeIndex("jawOpen")), Is.LessThan(0.5f),
                    "Tier 1 Pure ARKit-52 jawOpen must cleanly decay to 0 after speech ends.");

                // --- Tier 2 Hybrid VRM10 + ARKit-52: direct ARKit mouth without double-driving Fcl_MTH_A or blinking eyes ---
                var hybridCtrl = new MiyukiFacialExpressionController();
                hybridCtrl.SetRenderProfile(ResolvedAvatarRenderProfile.SemiRealisticPbr);
                hybridCtrl.SetSpeechArticulationTarget(in openAa);
                for (int i = 0; i < 10; i++)
                {
                    hybridCtrl.StepVisemeCoarticulation(0.02f, "happy", true, null, hybridSmr, new[] { hybridSmr });
                    hybridCtrl.StepMicroAndDrapeExpressions(isSeatedMode: true, headpatDynamicsWeight: 0f, default, null, hybridSmr, new[] { hybridSmr });
                }

                Assert.That(hybridCtrl.HasArkit52Fallback, Is.False);
                Assert.That(hybridCtrl.DetectedArkit52Count, Is.GreaterThan(0));
                Assert.That(hybridSmr.GetBlendShapeWeight(hybridSmr.sharedMesh.GetBlendShapeIndex("jawOpen")), Is.GreaterThan(50f));
                Assert.That(hybridSmr.GetBlendShapeWeight(hybridSmr.sharedMesh.GetBlendShapeIndex("browInnerUp")), Is.GreaterThan(20f));
                Assert.That(hybridSmr.GetBlendShapeWeight(hybridSmr.sharedMesh.GetBlendShapeIndex("Face.M_F00_000_00_Fcl_MTH_A")), Is.EqualTo(0f).Within(0.01f),
                    "Hybrid VRM10+ARKit52 must zero VRM10 vowels when driving ARKit speech shapes directly.");

                // Tier 2 stops cleanly to 0 when speech ends
                hybridCtrl.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                for (int i = 0; i < 40; i++)
                {
                    hybridCtrl.StepVisemeCoarticulation(0.025f, "happy", false, null, hybridSmr, new[] { hybridSmr });
                    hybridCtrl.StepMicroAndDrapeExpressions(isSeatedMode: true, headpatDynamicsWeight: 0f, default, null, hybridSmr, new[] { hybridSmr });
                }
                Assert.That(hybridSmr.GetBlendShapeWeight(hybridSmr.sharedMesh.GetBlendShapeIndex("jawOpen")), Is.LessThan(0.5f),
                    "Hybrid VRM10+ARKit52 jawOpen must return to 0 after speech ends.");

                // --- Tier 3 VRM10 + Micro-Expressions: multi-vowel chord then crisp bilabial closure dip, then clean zero ---
                var vrmCtrl = new MiyukiFacialExpressionController();
                vrmCtrl.SetRenderProfile(ResolvedAvatarRenderProfile.AnimeToon);
                vrmCtrl.SetSpeechArticulationTarget(in openAa);
                for (int i = 0; i < 10; i++)
                {
                    vrmCtrl.StepVisemeCoarticulation(0.02f, "happy", true, null, vrm10Smr, new[] { vrm10Smr });
                    vrmCtrl.StepMicroAndDrapeExpressions(isSeatedMode: true, headpatDynamicsWeight: 0f, default, null, vrm10Smr, new[] { vrm10Smr });
                }
                float openA = vrm10Smr.GetBlendShapeWeight(vrm10Smr.sharedMesh.GetBlendShapeIndex("Face.M_F00_000_00_Fcl_MTH_A"));
                float openO = vrm10Smr.GetBlendShapeWeight(vrm10Smr.sharedMesh.GetBlendShapeIndex("Face.M_F00_000_00_Fcl_MTH_O"));
                float browBoost = vrm10Smr.GetBlendShapeWeight(vrm10Smr.sharedMesh.GetBlendShapeIndex("Face.M_F00_000_00_Fcl_ALL_Surprised"));
                Assert.That(openA, Is.GreaterThan(55f));
                Assert.That(openO, Is.GreaterThan(5f), "Tier 3 should project simultaneous multi-vowel chord.");
                Assert.That(browBoost, Is.GreaterThan(5f).And.LessThanOrEqualTo(16.5f), "Stressed question should add subtle bounded brow lift.");

                // Crisp bilabial closure suppresses open vowels rapidly
                vrmCtrl.SetSpeechArticulationTarget(in bilabial);
                for (int i = 0; i < 6; i++)
                {
                    vrmCtrl.StepVisemeCoarticulation(0.02f, "happy", true, null, vrm10Smr, new[] { vrm10Smr });
                    vrmCtrl.StepMicroAndDrapeExpressions(isSeatedMode: true, headpatDynamicsWeight: 0f, default, null, vrm10Smr, new[] { vrm10Smr });
                }
                float closedA = vrm10Smr.GetBlendShapeWeight(vrm10Smr.sharedMesh.GetBlendShapeIndex("Face.M_F00_000_00_Fcl_MTH_A"));
                Assert.That(closedA, Is.LessThan(12f), "Bilabial p/b/m must rapidly close VRM10 mouth.");
                Assert.That(vrm10Smr.GetBlendShapeWeight(vrm10Smr.sharedMesh.GetBlendShapeIndex("curiousPout")), Is.GreaterThan(5f));

                // Tier 3 custom micro-expressions and surprised accent must return cleanly to 0 when speech stops
                vrmCtrl.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                for (int i = 0; i < 45; i++)
                {
                    vrmCtrl.StepVisemeCoarticulation(0.025f, "happy", false, null, vrm10Smr, new[] { vrm10Smr });
                    vrmCtrl.StepMicroAndDrapeExpressions(isSeatedMode: true, headpatDynamicsWeight: 0f, default, null, vrm10Smr, new[] { vrm10Smr });
                }
                Assert.That(vrm10Smr.GetBlendShapeWeight(vrm10Smr.sharedMesh.GetBlendShapeIndex("curiousPout")), Is.LessThan(0.5f),
                    "Tier 3 curiousPout must not latch after speech ends.");
                Assert.That(vrm10Smr.GetBlendShapeWeight(vrm10Smr.sharedMesh.GetBlendShapeIndex("softCatSmile")), Is.LessThan(0.5f),
                    "Tier 3 softCatSmile must not latch after speech ends.");
                Assert.That(vrm10Smr.GetBlendShapeWeight(vrm10Smr.sharedMesh.GetBlendShapeIndex("yawnOpen")), Is.LessThan(0.5f),
                    "Tier 3 yawnOpen must not latch after speech ends.");
                Assert.That(vrm10Smr.GetBlendShapeWeight(vrm10Smr.sharedMesh.GetBlendShapeIndex("Face.M_F00_000_00_Fcl_ALL_Surprised")), Is.LessThan(0.5f),
                    "Tier 3 surprised prosody boost must return to 0 after speech ends.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(pureSmr.sharedMesh);
                UnityEngine.Object.DestroyImmediate(pureSmr.gameObject);
                UnityEngine.Object.DestroyImmediate(hybridSmr.sharedMesh);
                UnityEngine.Object.DestroyImmediate(hybridSmr.gameObject);
                UnityEngine.Object.DestroyImmediate(vrm10Smr.sharedMesh);
                UnityEngine.Object.DestroyImmediate(vrm10Smr.gameObject);
            }
        }

        [Test]
        public void FacialBlendArbiter_GivesSpeechMouthOwnershipWhilePreservingWebcamBlinks()
        {
            var arbiter = new FacialBlendArbiter();
            var webcam = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "aa", 0.05f },
                { "oh", 0.90f },
                { "blinkLeft", 0.85f },
                { "blinkRight", 0.80f }
            };
            SpeechArticulationFrame speech = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 0.95f);
            var blended = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            // Step across 150ms (>120ms cross-fade) while speaking
            for (int i = 0; i < 10; i++)
            {
                arbiter.ArbitrateWebcamWithSpeech(webcam, in speech, 0.02f, isSpeechActive: true, blended);
            }
            Assert.That(arbiter.SpeechDominance01, Is.EqualTo(1f).Within(0.01f));
            Assert.That(blended["aa"], Is.GreaterThan(0.75f), "Live speech must own mouth aa.");
            Assert.That(blended["oh"], Is.LessThan(0.25f), "Webcam oh must yield to live speech.");
            Assert.That(blended["blinkLeft"], Is.EqualTo(0.85f).Within(0.01f), "Webcam eye blinkLeft must remain intact.");
            Assert.That(blended["blinkRight"], Is.EqualTo(0.80f).Within(0.01f), "Webcam eye blinkRight must remain intact.");

            // Speech stops -> cross-fades cleanly back to webcam
            SpeechArticulationFrame zero = SpeechArticulationFrame.Zero;
            for (int i = 0; i < 10; i++)
            {
                arbiter.ArbitrateWebcamWithSpeech(webcam, in zero, 0.02f, isSpeechActive: false, blended);
            }
            Assert.That(arbiter.SpeechDominance01, Is.EqualTo(0f).Within(0.01f));
            Assert.That(blended["oh"], Is.EqualTo(0.90f).Within(0.01f));
        }

        [Test]
        public void Option1AsmrGuard_DampsWhisperMouthAndHeadSyllablePitch()
        {
            var rootGo = new GameObject("TestAsmrRoot");
            var headGo = new GameObject("J_Bip_C_Head");
            var jawGo = new GameObject("J_Bip_C_Jaw");
            headGo.transform.SetParent(rootGo.transform, false);
            jawGo.transform.SetParent(headGo.transform, false);
            try
            {
                var compositor = new MiyukiAvatarPoseCompositor();
                compositor.RebindHumanoidBoneReferences(rootGo.transform, null, null, null);
                Assert.That(compositor.HeadBone, Is.EqualTo(headGo.transform));
                Assert.That(compositor.JawBone, Is.EqualTo(jawGo.transform));

                var ctrl = new MiyukiFacialExpressionController();
                SpeechArticulationFrame openAa = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 1.0f, 0f, 0f, 0.5f, isQuestion: true);

                // Upright speech head pitch
                ctrl.SetSpeechArticulationTarget(in openAa);
                for (int i = 0; i < 10; i++) ctrl.StepVisemeCoarticulation(0.02f, "happy", true, null, null, null, isAsmrHeadRest: false);
                headGo.transform.localRotation = Quaternion.identity;
                ctrl.ApplyCoupledJawAndHeadSyllableMotion(compositor, isAsmrHeadRest: false);
                float uprightHeadDeg = Quaternion.Angle(Quaternion.identity, headGo.transform.localRotation);

                // ASMR Head-Rest whisper head pitch
                for (int i = 0; i < 15; i++) ctrl.StepVisemeCoarticulation(0.02f, "relaxed", true, null, null, null, isAsmrHeadRest: true);
                headGo.transform.localRotation = Quaternion.identity;
                ctrl.ApplyCoupledJawAndHeadSyllableMotion(compositor, isAsmrHeadRest: true);
                float asmrHeadDeg = Quaternion.Angle(Quaternion.identity, headGo.transform.localRotation);

                Assert.That(uprightHeadDeg, Is.GreaterThan(0.4f));
                Assert.That(asmrHeadDeg, Is.LessThan(uprightHeadDeg * 0.20f),
                    "Option 1 ASMR must strongly damp speech head-pitch so Miyuki's cheek stays planted on her visible hands.");
                Assert.That(ctrl.CurrentSpeechArticulationFrame.BrowInnerUp, Is.LessThanOrEqualTo(0.141f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void VoiceVoxTimeline_PreservesConsonants_AndSapiVisemeProviderDrivesBilabials()
        {
            const string sampleQuery = "{\"speedScale\":1.0,\"prePhonemeLength\":0.02,\"postPhonemeLength\":0.02,\"accent_phrases\":[{\"moras\":[{\"consonant\":\"m\",\"consonant_length\":0.08,\"vowel\":\"a\",\"vowel_length\":0.14},{\"consonant\":\"f\",\"consonant_length\":0.07,\"vowel\":\"u\",\"vowel_length\":0.12}]}]}";
            PhonemeVisemeTimeline tl = VoiceVoxClient.BuildTimelineFromAudioQueryJson(sampleQuery);

            Assert.That(tl.SampleAtWithConsonant(0.05f, out string v1, out string c1, out float w1, out string next1), Is.True);
            Assert.That(c1, Is.EqualTo("m"));
            Assert.That(v1, Is.Empty);
            Assert.That(w1, Is.EqualTo(0f));
            Assert.That(next1, Is.EqualTo("aa"));

            // Legacy SampleAt remains false during consonant silence slice (100% backward compatible!)
            Assert.That(tl.SampleAt(0.05f, out _, out _), Is.False);
            Assert.That(tl.SampleAt(0.15f, out string v2, out float w2), Is.True);
            Assert.That(v2, Is.EqualTo("aa"));
            Assert.That(w2, Is.GreaterThan(0.5f));

            // SAPI IVisemeVoiceProvider live viseme polling -> DesktopVoiceManager -> MiyukiUnityBridge
            var bridgeGo = new GameObject("TestBridgeU8");
            var smr = CreateTestMeshWithBlendShapes("BridgeArkitMesh", "jawOpen", "mouthClose", "eyeBlinkLeft", "mouthFunnel");
            smr.transform.SetParent(bridgeGo.transform, false);
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            bridge.ResolveReferences();
            var fakeSapi = new FakeVisemeSapiProvider { CurrentVisemeId = 21 }; // bilabial p/b/m
            var vm = new DesktopVoiceManager(
                voiceProvider: fakeSapi,
                audioSource: null,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true, speechRate = 1.0f },
                desktopSettings: new DesktopSettingsDto { neuralTtsEnabled = false, autoManageVoiceEngines = false });
            var ctx = new CompanionContext(clock: null, eventBus: new CompanionEventBus(), bridge: bridge);
            try
            {
                vm.Initialize(ctx);
                vm.Speak("Please remember");
                fakeSapi.CurrentVisemeId = 21; // SAPI emits bilabial viseme 21 (p/b/m) once utterance starts speaking
                for (int i = 0; i < 8; i++)
                {
                    vm.Tick(0.02f);
                    bridge.StepSpeechAndLivePoseForTest(0.02f);
                }
                Assert.That(bridge.CurrentSpeechArticulationFrame.MouthClose, Is.GreaterThan(0.35f),
                    "SAPI viseme 21 (p/b/m) must drive bilabial MouthClose on MiyukiUnityBridge.");

                // Live webcam + speech arbitration on Desktop bridge preserves webcam blink while speech owns mouth
                var liveProvider = new FakeLivePoseProvider
                {
                    Frame = new LivePoseFrame { BlinkLeft = 0.88f, Oh = 0.90f }
                };
                bridge.SetLivePoseOverrideProvider(liveProvider);
                fakeSapi.CurrentVisemeId = 2; // open AA
                for (int i = 0; i < 10; i++)
                {
                    vm.Tick(0.02f);
                    bridge.StepSpeechAndLivePoseForTest(0.02f);
                }
                Assert.That(bridge.WebcamSpeechDominance, Is.GreaterThan(0.75f));
                Assert.That(smr.GetBlendShapeWeight(smr.sharedMesh.GetBlendShapeIndex("eyeBlinkLeft")), Is.GreaterThan(60f));
                Assert.That(smr.GetBlendShapeWeight(smr.sharedMesh.GetBlendShapeIndex("jawOpen")), Is.GreaterThan(35f));

                // SAPI voice stuck at VisemeId == 0 falls back cleanly to text co-articulation cues
                bridge.SetLivePoseOverrideProvider(null);
                bridge.StepSpeechAndLivePoseForTest(0.02f);
                vm.Speak("Hello world!");
                fakeSapi.CurrentVisemeId = 0;
                bool observedAnyNonZero = false;
                for (int i = 0; i < 12; i++)
                {
                    vm.Tick(0.05f);
                    bridge.StepSpeechAndLivePoseForTest(0.02f);
                    if (!bridge.CurrentSpeechArticulationFrame.IsNearZero()) observedAnyNonZero = true;
                }
                Assert.That(observedAnyNonZero, Is.True,
                    "SAPI voice reporting permanent VisemeId == 0 must gracefully fall back to text co-articulation.");
            }
            finally
            {
                vm.Shutdown();
                UnityEngine.Object.DestroyImmediate(smr.sharedMesh);
                UnityEngine.Object.DestroyImmediate(bridgeGo);
            }
        }

        [Test]
        public void HotPathDspAndDamper_AllocateZeroHeapBytesPerFrame()
        {
            float[] pcm = SynthesizeSineSum(24000, 1024, new[] { 780f, 1220f }, new[] { 0.4f, 0.2f });
            var damper = new SpeechArticulationDamper();
            var arbiter = new FacialBlendArbiter();
            var webcam = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "aa", 0.1f }, { "blinkLeft", 0.5f } };
            var blended = new Dictionary<string, float>(16, StringComparer.OrdinalIgnoreCase);

            // Warm up JIT + static caches
            for (int i = 0; i < 8; i++)
            {
                AcousticSpeechFeatures warmFeat = AcousticFeatureExtractor.ExtractFromPcm(pcm, 0, 1, 24000);
                SpeechArticulationFrame warmFrame = AcousticFeatureExtractor.EvaluateFrameFromAcoustics(in warmFeat, 0f, "happy");
                damper.SetTarget(in warmFrame);
                damper.Step(0.016f);
                arbiter.ArbitrateWebcamWithSpeech(webcam, in warmFrame, 0.016f, true, blended);
                SpeechPhonemeCoarticulator.MapVoiceVoxConsonant("SH");
                SpeechPhonemeCoarticulator.MapVisemeToken("AA");
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++)
            {
                AcousticSpeechFeatures feat = AcousticFeatureExtractor.ExtractFromPcm(pcm, i % 128, 1, 24000);
                SpeechArticulationFrame frame = AcousticFeatureExtractor.EvaluateFrameFromAcoustics(in feat, 0.1f, "happy");
                damper.SetTarget(in frame);
                SpeechArticulationFrame stepped = damper.Step(0.016f);
                arbiter.ArbitrateWebcamWithSpeech(webcam, in stepped, 0.016f, true, blended);
                SpeechPhonemeCoarticulator.MapVoiceVoxConsonant("M");
                SpeechPhonemeCoarticulator.MapVisemeToken("AA");
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.EqualTo(0L),
                $"U8 hot-path DSP/damper/arbiter must allocate 0 managed bytes per frame (allocated {allocated} bytes over 200 iterations).");
        }
    }
}
