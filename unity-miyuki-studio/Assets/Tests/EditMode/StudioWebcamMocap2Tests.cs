using System;
using System.Collections.Generic;
using JoyfulPascal.Companion;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    public class StudioWebcamMocap2Tests
    {
        private sealed class FakeStudioU5Provider : ILivePoseOverrideProvider
        {
            public bool IsLivePoseOverrideActive { get; set; } = true;
            public LivePoseFrame Frame { get; set; }

            public bool TrySampleLivePose(out LivePoseFrame frame)
            {
                frame = Frame;
                return IsLivePoseOverrideActive && Frame != null;
            }
        }

        [Test]
        public void StudioBridge_DrivesLiveArkit52_ArbitratesWithSpeech_AndClearsOnExit()
        {
            var go = new GameObject("TestStudioBridgeU5");
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            var mesh = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 }
            };
            var delta = new[] { Vector3.zero, Vector3.up * 0.01f, Vector3.zero };
            mesh.AddBlendShapeFrame("eyeBlinkLeft", 100f, delta, null, null);
            mesh.AddBlendShapeFrame("eyeBlinkRight", 100f, delta, null, null);
            mesh.AddBlendShapeFrame("mouthSmileLeft", 100f, delta, null, null);
            mesh.AddBlendShapeFrame("jawOpen", 100f, delta, null, null);
            mesh.AddBlendShapeFrame("mouthClose", 100f, delta, null, null);
            mesh.AddBlendShapeFrame("browOuterUpLeft", 100f, delta, null, null);
            smr.sharedMesh = mesh;

            var bridge = go.AddComponent<MiyukiUnityBridge>();
            try
            {
                bridge.ResolveReferences();
                var liveFrame = new LivePoseFrame
                {
                    SchemaVersion = 2,
                    LeftFootStance = true,
                    RightFootStance = true,
                    Arkit52Weights = new Dictionary<string, float>(StringComparer.Ordinal)
                    {
                        ["eyeBlinkLeft"] = 0.90f,
                        ["eyeBlinkRight"] = 0.05f,
                        ["mouthSmileLeft"] = 0.80f,
                        ["jawOpen"] = 0.15f,
                        ["browOuterUpLeft"] = 0.72f
                    }
                };
                var provider = new FakeStudioU5Provider { Frame = liveFrame };
                bridge.SetLivePoseOverrideProvider(provider);

                // Step 1: Pure webcam ARKit-52 (not speaking)
                bridge.StepSpeechAndLivePoseForTest(0.02f);
                Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("eyeBlinkLeft")), Is.GreaterThan(80f));
                Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("mouthSmileLeft")), Is.GreaterThan(70f));
                Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("browOuterUpLeft")), Is.GreaterThan(65f));

                // Step 2: Live TTS speech takes over lower-face jawOpen while webcam keeps eyeBlinkLeft & browOuterUpLeft
                bridge.SetSpeaking(true);
                SpeechArticulationFrame vowelAa = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 0.95f);
                bridge.SetSpeechArticulationTarget(in vowelAa);
                for (int i = 0; i < 10; i++)
                {
                    bridge.StepSpeechAndLivePoseForTest(0.02f);
                }
                Assert.That(bridge.WebcamSpeechDominance, Is.GreaterThan(0.8f));
                Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("eyeBlinkLeft")), Is.GreaterThan(80f));
                Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("jawOpen")), Is.GreaterThan(45f));

                // Step 3: Exit webcam mirror clears live ARKit-52 shapes cleanly
                bridge.SetSpeaking(false);
                bridge.SetLivePoseOverrideProvider(null);
                bridge.StepSpeechAndLivePoseForTest(0.02f);
                Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("browOuterUpLeft")), Is.LessThan(1f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
