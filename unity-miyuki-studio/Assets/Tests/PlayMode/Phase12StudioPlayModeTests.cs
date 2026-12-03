using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public sealed class Phase12StudioPlayModeTests
    {
        [UnityTest]
        public IEnumerator SampleScene_Phase12_StartsSeatedInCozyStudyDesk_AndDrivesMicroExpressions()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var backdrop = Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);

            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
            Assert.That(bridge.IsSeatedMode, Is.True);
            Assert.That(FindBlendShapeWeight(bridge, "Sit_Chair_Drape"), Is.GreaterThanOrEqualTo(99f));

            Animator anim = bridge.GetComponentInChildren<Animator>(true);
            Transform hips = anim != null ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
            Transform leftHand = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            Transform leftFoot = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
            Assert.That(hips, Is.Not.Null);
            Assert.That(hips.position.y, Is.LessThan(0.65f));
            Assert.That(leftHand, Is.Not.Null);
            Assert.That(leftHand.position.y, Is.GreaterThanOrEqualTo(0.72f));
            Assert.That(leftFoot, Is.Not.Null);
            Assert.That(leftFoot.position.y, Is.LessThanOrEqualTo(0.16f));

            bridge.SetMicroExpression("cheekBlush", 0.7f);
            bridge.SetMicroExpression("yawnOpen", 0.5f);
            yield return null;
            Assert.That(FindBlendShapeWeight(bridge, "cheekBlush"), Is.EqualTo(70f).Within(1f));
            Assert.That(FindBlendShapeWeight(bridge, "yawnOpen"), Is.EqualTo(50f).Within(1f));

            bridge.ClearMicroExpressions();
            yield return null;
            Assert.That(FindBlendShapeWeight(bridge, "cheekBlush"), Is.EqualTo(0f).Within(0.1f));
            Assert.That(FindBlendShapeWeight(bridge, "yawnOpen"), Is.EqualTo(0f).Within(0.1f));

            bridge.SetBackdropPreset("Studio Stage");
            yield return null;
            Assert.That(bridge.IsSeatedMode, Is.False);
            Assert.That(FindBlendShapeWeight(bridge, "Sit_Chair_Drape"), Is.EqualTo(0f).Within(0.1f));
            Assert.That(hips.position.y, Is.GreaterThan(0.80f));

            LogAssert.NoUnexpectedReceived();
        }

        private static float FindBlendShapeWeight(MiyukiUnityBridge bridge, string shapeName)
        {
            if (bridge == null) return -1f;
            var smrs = bridge.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in smrs)
            {
                if (smr == null || smr.sharedMesh == null) continue;
                int idx = smr.sharedMesh.GetBlendShapeIndex(shapeName);
                if (idx >= 0)
                {
                    return smr.GetBlendShapeWeight(idx);
                }
            }
            return -1f;
        }
    }
}
