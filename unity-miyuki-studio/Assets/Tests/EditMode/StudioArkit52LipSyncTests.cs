using System;
using System.Collections.Generic;
using JoyfulPascal.Companion;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    public class StudioArkit52LipSyncTests
    {
        private sealed class FakeStudioLivePoseProvider : ILivePoseOverrideProvider
        {
            public bool IsLivePoseOverrideActive { get; set; } = true;
            public LivePoseFrame Frame { get; set; } = new LivePoseFrame { BlinkLeft = 0.9f, Oh = 0.85f };

            public bool TrySampleLivePose(out LivePoseFrame frame)
            {
                frame = Frame;
                return IsLivePoseOverrideActive;
            }
        }

        [Test]
        public void StudioBridge_SupportsU8SpeechArticulation_RenderProfileSync_AndWebcamArbiter()
        {
            var go = new GameObject("TestStudioBridgeU8");
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            var mesh = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 }
            };
            var delta = new[] { Vector3.zero, Vector3.up * 0.01f, Vector3.zero };
            mesh.AddBlendShapeFrame("jawOpen", 100f, delta, null, null);
            mesh.AddBlendShapeFrame("mouthClose", 100f, delta, null, null);
            mesh.AddBlendShapeFrame("mouthPressLeft", 100f, delta, null, null);
            mesh.AddBlendShapeFrame("eyeBlinkLeft", 100f, delta, null, null);
            smr.sharedMesh = mesh;

            var bridge = go.AddComponent<MiyukiUnityBridge>();
            try
            {
                bridge.ResolveReferences();
                bridge.SetAvatarRenderStyle("SemiRealisticPBR");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));

                bridge.SetSpeaking(true);
                SpeechArticulationFrame bilabial = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.Bilabial, 0.95f);
                bridge.SetSpeechArticulationTarget(in bilabial);
                for (int i = 0; i < 8; i++)
                {
                    bridge.StepSpeechAndLivePoseForTest(0.02f);
                }

                Assert.That(bridge.CurrentSpeechArticulationFrame.MouthClose, Is.GreaterThan(0.55f));
                Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("mouthClose")), Is.GreaterThan(50f));

                // Live Webcam + TTS Speech overlap via FacialBlendArbiter
                var provider = new FakeStudioLivePoseProvider();
                bridge.SetLivePoseOverrideProvider(provider);
                SpeechArticulationFrame openAa = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 0.95f);
                bridge.SetSpeechArticulationTarget(in openAa);
                for (int i = 0; i < 10; i++)
                {
                    bridge.StepSpeechAndLivePoseForTest(0.02f);
                }
                Assert.That(bridge.WebcamSpeechDominance, Is.GreaterThan(0.5f));
                Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("eyeBlinkLeft")), Is.GreaterThan(60f));
                Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("jawOpen")), Is.GreaterThan(40f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
