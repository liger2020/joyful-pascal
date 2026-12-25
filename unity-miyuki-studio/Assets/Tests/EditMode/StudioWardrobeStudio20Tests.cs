using System.Collections.Generic;
using JoyfulPascal.Companion;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    public class StudioWardrobeStudio20Tests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        [Test]
        public void StudioBridge_SupportsWardrobe20_FabricPresets_ModularLayers_PbrRoundTrip_AndColliders()
        {
            var root = new GameObject("TestStudioBridgeU1");
            _created.Add(root);

            var head = new GameObject("J_Bip_C_Head");
            head.transform.SetParent(root.transform, false);
            var neck = new GameObject("J_Bip_C_Neck");
            neck.transform.SetParent(root.transform, false);
            var chest = new GameObject("J_Bip_C_UpperChest");
            chest.transform.SetParent(root.transform, false);

            Shader toon = Shader.Find("JoyfulPascal/AAAAnimeToon") ?? Shader.Find("Universal Render Pipeline/Lit");

            var skinGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            skinGo.name = "Face";
            skinGo.transform.SetParent(root.transform, false);
            var skinMat = new Material(toon) { name = "miyuki.face_skin_iris" };
            skinMat.SetColor("_Color", new Color(0.99f, 0.90f, 0.85f, 1f));
            skinGo.GetComponent<MeshRenderer>().sharedMaterial = skinMat;
            _created.Add(skinMat);

            var clothGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            clothGo.name = "Miyuki_Uniform";
            clothGo.transform.SetParent(root.transform, false);
            var clothMat = new Material(toon) { name = "miyuki.uniform" };
            clothMat.SetColor("_Color", new Color(0.95f, 0.98f, 0.96f, 1f));
            clothGo.GetComponent<MeshRenderer>().sharedMaterial = clothMat;
            _created.Add(clothMat);

            var wardrobe = root.AddComponent<MiyukiWardrobeController>();
            var bridge = root.AddComponent<MiyukiUnityBridge>();
            bridge.ResolveReferences();

            // 1. Equip layered modular accessories and apply SakuraSilk fabric preset
            Assert.That(bridge.SetModularAccessory("Headwear", "WinterBeret", playShimmerFx: false), Is.True);
            Assert.That(bridge.SetModularAccessory("Neckwear", "SilkScarf", playShimmerFx: false), Is.True);
            bridge.SetFabricPreset("SakuraSilk", playShimmerFx: false);

            WardrobeStudioDiagnostics diag = bridge.GetWardrobeStudioDiagnostics();
            Assert.That(diag.ActiveFabricPresetId, Is.EqualTo("SakuraSilk"));
            Assert.That(diag.ActiveWeaveMode, Is.EqualTo("SilkSatin"));
            Assert.That(diag.IsFabricNeutral, Is.False);
            Assert.That(diag.ActiveModularLayerCount, Is.EqualTo(2));
            Assert.That(diag.ProtectedMaterialCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(diag.CustomMaterialCount, Is.GreaterThanOrEqualTo(1));

            // Skin must remain untouched
            Assert.That(skinMat.GetColor("_Color").r, Is.EqualTo(0.99f).Within(1e-3f));

            // 2. Round-trip AnimeToon -> SemiRealisticPBR -> AnimeToon -> Reset
            bridge.SetAvatarRenderStyle("SemiRealisticPBR");
            Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));
            Assert.That(bridge.GetWardrobeStudioDiagnostics().ActiveFabricPresetId, Is.EqualTo("SakuraSilk"));

            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.ResetFabricProfile(playShimmerFx: false);
            Assert.That(bridge.GetWardrobeStudioDiagnostics().IsFabricNeutral, Is.True);
            Assert.That(clothMat.GetColor("_Color").r, Is.EqualTo(0.95f).Within(1e-2f));
            Assert.That(clothMat.GetColor("_MiyukiFabricTint"), Is.EqualTo(Color.white));
            Assert.That(skinMat.GetColor("_Color").r, Is.EqualTo(0.99f).Within(1e-3f));

            // 3. Desk/Chair SpringBone Colliders toggle
            bridge.SetDeskChairCollidersEnabled(false);
            Assert.That(bridge.GetWardrobeStudioDiagnostics().DeskChairCollidersEnabled, Is.False);
            Assert.That(bridge.AvatarContext.PoseCompositor.DeskChairCollidersEnabled, Is.False);

            bridge.ClearModularAccessory("Headwear");
            bridge.ClearModularAccessory("Neckwear");
            Assert.That(bridge.GetWardrobeStudioDiagnostics().ActiveModularLayerCount, Is.EqualTo(0));
            Assert.That(wardrobe.ModularLayers.DisposedLayerCount, Is.GreaterThanOrEqualTo(2));
        }
    }
}
