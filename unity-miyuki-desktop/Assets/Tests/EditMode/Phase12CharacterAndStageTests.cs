using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Avatar;
using NUnit.Framework;
using UniVRM10;
using UnityEditor.SceneManagement;
using UnityEngine;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class Phase12CharacterAndStageTests
    {
        private static readonly string[] ExpectedMicroExpressions =
        {
            "cheekBlush",
            "softCatSmile",
            "sleepyHalfLid",
            "curiousPout",
            "yawnOpen"
        };

        private static readonly string[] ExpectedBodyMorphs =
        {
            "Body_Bust_Size",
            "Body_Waist_Slim",
            "Body_Hip_Width",
            "Body_Thigh_Full"
        };

        [Test]
        public void DesktopScene_VrmCharacter20_HasMicroExpressionsDrapesStencilShadersAndSpringBones()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/DesktopCompanion.unity", OpenSceneMode.Single);
            Assert.That(scene.IsValid(), Is.True);

            var vrm = UnityEngine.Object.FindAnyObjectByType<Vrm10Instance>();
            Assert.That(vrm, Is.Not.Null);
            Assert.That(vrm.Vrm, Is.Not.Null);
            Assert.That(vrm.Vrm.Expression, Is.Not.Null);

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
                Assert.That(customNames.Contains(expr), Is.True, $"Missing VRM10 custom micro-expression '{expr}'.");
            }
            Assert.That(customNames.Contains("Sit_Chair_Drape"), Is.True, "Missing VRM10 custom clip 'Sit_Chair_Drape'.");
            Assert.That(customNames.Contains("Lean_Desk_Drape"), Is.True, "Missing VRM10 custom clip 'Lean_Desk_Drape'.");

            var allShapeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var smrs = vrm.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in smrs)
            {
                if (smr.sharedMesh == null) continue;
                for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                {
                    allShapeNames.Add(smr.sharedMesh.GetBlendShapeName(i));
                }
            }

            foreach (string expr in ExpectedMicroExpressions)
            {
                Assert.That(allShapeNames.Contains(expr), Is.True, $"Missing mesh blendshape '{expr}'.");
            }
            foreach (string bodyMorph in ExpectedBodyMorphs)
            {
                Assert.That(allShapeNames.Contains(bodyMorph), Is.True, $"Missing body morph '{bodyMorph}'.");
            }
            Assert.That(allShapeNames.Contains("Sit_Chair_Drape"), Is.True, "Missing mesh blendshape 'Sit_Chair_Drape'.");
            Assert.That(allShapeNames.Contains("Lean_Desk_Drape"), Is.True, "Missing mesh blendshape 'Lean_Desk_Drape'.");

            Assert.That(vrm.SpringBone, Is.Not.Null);
            Assert.That(vrm.SpringBone.Springs.Count, Is.GreaterThanOrEqualTo(18), "Character 2.0 must include >= 18 SpringBone chains (original + wisps + ahoge).");
            Assert.That(vrm.SpringBone.ColliderGroups.Count, Is.GreaterThanOrEqualTo(13), "Character 2.0 must include chair/desk + body SpringBone collider groups.");

            MiyukiUnityBridge.ApplyAnimeMToonPolish(vrm.gameObject);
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
            Assert.That(foundBangsStencil, Is.True, "hair_bangs must use JoyfulPascal/MToon10Bangs stencil shader.");
            Assert.That(foundBrowThroughBangs, Is.True, "face_brow_lash must use JoyfulPascal/MToon10BrowThroughBangs shader.");
        }

        [Test]
        public void DesktopScene_CozyStudyDesk_UsesUnifiedAnimeCelToonWithZeroUrpLit_AndHasRequiredProps()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/DesktopCompanion.unity", OpenSceneMode.Single);
            Assert.That(scene.IsValid(), Is.True);

            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(backdrop, Is.Not.Null);

            Transform cozyRoot = backdrop.transform.Find("CozyStudyDeskRoot");
            Assert.That(cozyRoot, Is.Not.Null, "CozyStudyDeskRoot must exist in DesktopCompanion.unity.");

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
                Transform found = FindDescendant(cozyRoot, childName);
                Assert.That(found, Is.Not.Null, $"CozyStudyDeskRoot must contain '{childName}'.");
            }

            var lampLight = FindDescendant(cozyRoot, "DeskLampLight")?.GetComponent<Light>();
            Assert.That(lampLight, Is.Not.Null, "DeskLampLight must have a Light component.");

            var meshRenderers = cozyRoot.GetComponentsInChildren<MeshRenderer>(true);
            Assert.That(meshRenderers.Length, Is.GreaterThanOrEqualTo(10), "CozyStudyDeskRoot must contain 3D stage meshes.");
            foreach (var mr in meshRenderers)
            {
                foreach (var mat in mr.sharedMaterials)
                {
                    if (mat == null || mat.shader == null) continue;
                    Assert.That(mat.shader.name, Is.Not.EqualTo("Universal Render Pipeline/Lit"), $"URP/Lit found on stage object '{mr.name}'.");
                    Assert.That(mat.shader.name, Is.Not.EqualTo("Standard"), $"Standard PBR shader found on stage object '{mr.name}'.");
                    Assert.That(mat.shader.name, Is.EqualTo("JoyfulPascal/AnimeCelToon"), $"Unexpected stage shader '{mat.shader.name}' on '{mr.name}'.");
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
