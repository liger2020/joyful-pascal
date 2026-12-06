using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public class Phase1112StudioWardrobePlayModeTests
    {
        [UnityTest]
        public IEnumerator StudioWardrobeController_InstantSwaps_FrostShimmerFx_AndAsmrCozyKnit_WorkInPlayMode()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var wardrobe = UnityEngine.Object.FindAnyObjectByType<MiyukiWardrobeController>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(wardrobe, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            wardrobe.SetOutfit(MiyukiOutfitId.CrystalIdol, playShimmerFx: true);
            Assert.That(wardrobe.IsShimmerFxActive, Is.True);
            Assert.That(wardrobe.ShimmerParticles, Is.Not.Null);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_CrystalIdol"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_IdolLimbs"), Is.True);
            Assert.That(Shader.GetGlobalFloat("_MiyukiWardrobeShimmerPulse"), Is.GreaterThan(0.1f));

            yield return new WaitForSeconds(0.40f);
            Assert.That(wardrobe.IsShimmerFxActive, Is.False);

            wardrobe.SetSmartAutoAttireEnabled(true, evaluateNow: false);
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: true);
            yield return null;
            Assert.That(wardrobe.CurrentOutfit, Is.EqualTo(MiyukiOutfitId.CozyKnit));

            wardrobe.SetSmartAutoAttireEnabled(false, evaluateNow: false);
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe.SetAccessories(glasses: false, headphones: false);
        }
    }
}
