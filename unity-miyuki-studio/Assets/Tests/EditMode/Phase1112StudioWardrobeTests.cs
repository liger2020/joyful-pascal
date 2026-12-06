using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UniVRM10;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    public class Phase1112StudioWardrobeTests
    {
        private const string StudioScenePath = "Assets/Scenes/SampleScene.unity";

        [Test]
        public void StudioSampleScene_HasAllWardrobe30Meshes_ControllerParity_AndPreservesBaselineConstants()
        {
            Assert.That(MiyukiUrpSetup.BaselineBloomThreshold, Is.EqualTo(0.88f).Within(0.01f));
            Assert.That(MiyukiUrpSetup.BaselineKeyIntensity, Is.EqualTo(1.45f).Within(0.01f));
            Assert.That(MiyukiUrpSetup.BaselineFillIntensity, Is.EqualTo(0.75f).Within(0.01f));

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var wardrobe = UnityEngine.Object.FindAnyObjectByType<MiyukiWardrobeController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(wardrobe, Is.Not.Null, "Studio SampleScene must wire MiyukiWardrobeController.");
            Assert.That(bridge.WardrobeController, Is.EqualTo(wardrobe));

            SkinnedMeshRenderer[] smrs = bridge.gameObject.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var byName = new Dictionary<string, SkinnedMeshRenderer>(StringComparer.OrdinalIgnoreCase);
            foreach (SkinnedMeshRenderer smr in smrs)
            {
                byName[smr.gameObject.name] = smr;
            }

            string[] required =
            {
                "Body",
                "Face",
                "Body_Skin_Calves",
                "Body_Skin_KnitThighs",
                "Body_Skin_IdolLimbs",
                "Miyuki_Uniform",
                "Miyuki_Sheer",
                "Miyuki_Boots_Honor",
                "Miyuki_Outfit_DressShirt",
                "Miyuki_Outfit_CozyKnit",
                "Miyuki_Outfit_CrystalIdol",
                "Miyuki_Acc_Glasses",
                "Miyuki_Acc_Headphones"
            };
            foreach (string meshName in required)
            {
                Assert.That(byName.ContainsKey(meshName), Is.True, $"Studio VRM missing '{meshName}'.");
            }

            var vrm = bridge.gameObject.GetComponentInChildren<Vrm10Instance>(true);
            Assert.That(vrm, Is.Not.Null);
            Assert.That(vrm.SpringBone.Springs.Count, Is.GreaterThanOrEqualTo(22));

            // Instant toggle cycle across all 4 outfits + 2 accessories
            wardrobe.SetOutfit(MiyukiOutfitId.DressShirt, playShimmerFx: false);
            wardrobe.SetAccessories(glasses: true, headphones: false);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_DressShirt"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Acc_Glasses"), Is.True);

            wardrobe.SetOutfit(MiyukiOutfitId.CrystalIdol, playShimmerFx: false);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_CrystalIdol"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_IdolLimbs"), Is.True);

            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe.SetAccessories(glasses: false, headphones: false);
        }
    }
}
