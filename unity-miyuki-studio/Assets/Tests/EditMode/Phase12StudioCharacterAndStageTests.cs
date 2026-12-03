using System;
using System.Collections.Generic;
using JoyfulPascal.Companion;
using NUnit.Framework;
using UniVRM10;
using UnityEditor.SceneManagement;
using UnityEngine;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class Phase12StudioCharacterAndStageTests
    {
        private static readonly string[] ExpectedMicroExpressions =
        {
            "cheekBlush",
            "softCatSmile",
            "sleepyHalfLid",
            "curiousPout",
            "yawnOpen"
        };

        [Test]
        public void SampleScene_VrmCharacter20_HasMicroExpressionsDrapesStencilShadersAndSpringBones()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
            Assert.That(scene.IsValid(), Is.True);

            var vrm = UnityEngine.Object.FindAnyObjectByType<Vrm10Instance>();
            Assert.That(vrm, Is.Not.Null);
            Assert.That(vrm.Vrm, Is.Not.Null);

            var customNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var clip in vrm.Vrm.Expression.CustomClips)
            {
                if (clip != null && !string.IsNullOrWhiteSpace(clip.name))
                {
                    customNames.Add(clip.name);
                }
            }

            foreach (string expr in ExpectedMicroExpressions)
            {
                Assert.That(customNames.Contains(expr), Is.True, $"Missing Studio VRM10 custom micro-expression '{expr}'.");
            }
            Assert.That(customNames.Contains("Sit_Chair_Drape"), Is.True);
            Assert.That(customNames.Contains("Lean_Desk_Drape"), Is.True);

            Assert.That(vrm.SpringBone, Is.Not.Null);
            Assert.That(vrm.SpringBone.Springs.Count, Is.GreaterThanOrEqualTo(18));
            Assert.That(vrm.SpringBone.ColliderGroups.Count, Is.GreaterThanOrEqualTo(13));

            MiyukiUnityBridge.ApplyAnimeMToonPolish(vrm.gameObject);
            var smrs = vrm.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            bool foundBangsStencil = false;
            bool foundBrowThroughBangs = false;
            foreach (var smr in smrs)
            {
                foreach (var mat in smr.sharedMaterials)
                {
                    if (mat == null || mat.shader == null) continue;
                    if (mat.shader.name == "JoyfulPascal/MToon10Bangs") foundBangsStencil = true;
                    if (mat.shader.name == "JoyfulPascal/MToon10BrowThroughBangs") foundBrowThroughBangs = true;
                }
            }
            Assert.That(foundBangsStencil, Is.True);
            Assert.That(foundBrowThroughBangs, Is.True);
        }

        [Test]
        public void SampleScene_CozyStudyDesk_HasZeroUrpLitShaders_AndAllRequiredProps()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
            Assert.That(scene.IsValid(), Is.True);

            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(backdrop, Is.Not.Null);

            Transform cozyRoot = backdrop.transform.Find("CozyStudyDeskRoot");
            Assert.That(cozyRoot, Is.Not.Null);

            string[] requiredChildren =
            {
                "Desk_Chair",
                "Desk_Body",
                "HoloMonitor_Main",
                "HoloMonitor_Sub",
                "HoloKeyboard",
                "Prop_Saucer",
                "Prop_Teacup",
                "Prop_DeskLamp",
                "Prop_Plushie",
                "DeskLampLight"
            };
            foreach (string childName in requiredChildren)
            {
                Assert.That(FindDescendant(cozyRoot, childName), Is.Not.Null, $"Studio CozyStudyDeskRoot missing '{childName}'.");
            }

            var meshRenderers = cozyRoot.GetComponentsInChildren<MeshRenderer>(true);
            Assert.That(meshRenderers.Length, Is.GreaterThanOrEqualTo(10));
            foreach (var mr in meshRenderers)
            {
                foreach (var mat in mr.sharedMaterials)
                {
                    if (mat == null || mat.shader == null) continue;
                    Assert.That(mat.shader.name, Is.Not.EqualTo("Universal Render Pipeline/Lit"), $"URP/Lit found on Studio '{mr.name}'.");
                    Assert.That(mat.shader.name, Is.Not.EqualTo("Standard"));
                    Assert.That(mat.shader.name, Is.EqualTo("JoyfulPascal/AnimeCelToon"));
                }
            }
        }

        private static Transform FindDescendant(Transform parent, string name)
        {
            if (parent == null) return null;
            if (string.Equals(parent.name, name, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform hit = FindDescendant(parent.GetChild(i), name);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
