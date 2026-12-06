using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UniVRM10;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class Phase1112WardrobeTests
    {
        private const string DesktopScenePath = "Assets/Scenes/DesktopCompanion.unity";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase1112Edit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void DesktopScene_HasAll4WardrobeOutfits_2Accessories_BodyOcclusion_AndCorrectiveDrapeMorphs()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var wardrobe = UnityEngine.Object.FindAnyObjectByType<MiyukiWardrobeController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(wardrobe, Is.Not.Null, "DesktopCompanion scene must include MiyukiWardrobeController.");
            Assert.That(bridge.WardrobeController, Is.EqualTo(wardrobe));

            SkinnedMeshRenderer[] renderers = bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var byName = new Dictionary<string, SkinnedMeshRenderer>(StringComparer.OrdinalIgnoreCase);
            foreach (SkinnedMeshRenderer smr in renderers)
            {
                byName[smr.gameObject.name] = smr;
            }

            string[] requiredMeshes =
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
            foreach (string meshName in requiredMeshes)
            {
                Assert.That(byName.ContainsKey(meshName), Is.True, $"Missing Wardrobe 3.0 mesh '{meshName}' in Desktop VRM.");
                Assert.That(byName[meshName].sharedMesh, Is.Not.Null);
            }

            // Every outfit mesh must support Sit_Chair_Drape and Lean_Desk_Drape corrective morphs
            string[] outfitMeshes =
            {
                "Miyuki_Uniform",
                "Miyuki_Sheer",
                "Miyuki_Outfit_DressShirt",
                "Miyuki_Outfit_CozyKnit",
                "Miyuki_Outfit_CrystalIdol"
            };
            foreach (string outfitMesh in outfitMeshes)
            {
                Mesh m = byName[outfitMesh].sharedMesh;
                Assert.That(m.GetBlendShapeIndex("Sit_Chair_Drape"), Is.GreaterThanOrEqualTo(0), $"{outfitMesh} missing Sit_Chair_Drape");
                Assert.That(m.GetBlendShapeIndex("Lean_Desk_Drape"), Is.GreaterThanOrEqualTo(0), $"{outfitMesh} missing Lean_Desk_Drape");
            }

            // Glasses use MiyukiGlassLens shader; Headphones emit cyan snowflake glow
            Assert.That(byName["Miyuki_Acc_Glasses"].sharedMaterial.shader.name, Does.Contain("MiyukiGlassLens").Or.Contain("MToon").Or.Contain("AAAAnime"));
            bool hasLensMat = false;
            foreach (Material mat in byName["Miyuki_Acc_Glasses"].sharedMaterials)
            {
                if (mat != null && mat.shader != null && mat.shader.name.IndexOf("MiyukiGlassLens", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hasLensMat = true;
                }
            }
            Assert.That(hasLensMat, Is.True, "Miyuki_Acc_Glasses must assign JoyfulPascal/MiyukiGlassLens to lens material.");

            // Check SpringBone chains include Crystal Idol ribbon/skirt dynamics
            var vrm = bridge.AvatarRoot.GetComponentInChildren<Vrm10Instance>(true);
            Assert.That(vrm, Is.Not.Null);
            Assert.That(vrm.SpringBone.Springs.Count, Is.GreaterThanOrEqualTo(22),
                "Expected Hair + Scarf + Skirt + Crystal Idol ribbons/skirt SpringBone chains.");
        }

        [Test]
        public void WardrobeController_InstantSwap_BodyOcclusion_AndOption1AsmrCozyKnitDrape_WorkCleanly()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var wardrobe = bridge.WardrobeController;
            var activity = bridge.ActivityController;
            Assert.That(wardrobe, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            // 1. Honor Uniform
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Uniform"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Sheer"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Boots_Honor"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_Calves"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_DressShirt"), Is.False);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_CozyKnit"), Is.False);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_CrystalIdol"), Is.False);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_KnitThighs"), Is.False);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_IdolLimbs"), Is.False);

            // 2. Jacket-Off Dress Shirt + Study Glasses
            wardrobe.SetOutfit(MiyukiOutfitId.DressShirt, playShimmerFx: false);
            wardrobe.SetGlassesEnabled(true, playShimmerFx: false);
            wardrobe.SetHeadphonesEnabled(false, playShimmerFx: false);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_DressShirt"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Boots_Honor"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_Calves"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Uniform"), Is.False);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Sheer"), Is.False);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Acc_Glasses"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Acc_Headphones"), Is.False);

            // 3. Cozy Knit Loungewear + Headphones + AsmrHeadRest Lean_Desk_Drape + Option 1 hands
            wardrobe.SetOutfit(MiyukiOutfitId.CozyKnit, playShimmerFx: false);
            wardrobe.SetGlassesEnabled(false, playShimmerFx: false);
            wardrobe.SetHeadphonesEnabled(true, playShimmerFx: false);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_CozyKnit"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_KnitThighs"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_Calves"), Is.False);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Boots_Honor"), Is.False);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Acc_Headphones"), Is.True);

            activity.PreviewActivityAtTime(MiyukiActivityState.AsmrHeadRest, 1.5f);
            SkinnedMeshRenderer cozySmr = null;
            foreach (SkinnedMeshRenderer smr in bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (string.Equals(smr.gameObject.name, "Miyuki_Outfit_CozyKnit", StringComparison.OrdinalIgnoreCase))
                {
                    cozySmr = smr;
                    break;
                }
            }
            Assert.That(cozySmr, Is.Not.Null);
            int cozyLeanIdx = cozySmr.sharedMesh.GetBlendShapeIndex("Lean_Desk_Drape");
            Assert.That(cozySmr.GetBlendShapeWeight(cozyLeanIdx), Is.GreaterThanOrEqualTo(80f),
                "Cozy Knit must apply Lean_Desk_Drape >= 80 during AsmrHeadRest.");

            // 4. Crystal Idol Stage Dress
            wardrobe.SetOutfit(MiyukiOutfitId.CrystalIdol, playShimmerFx: false);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_CrystalIdol"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_IdolLimbs"), Is.True);
            Assert.That(wardrobe.IsMeshObjectActive("Body_Skin_KnitThighs"), Is.False);
            Assert.That(wardrobe.IsMeshObjectActive("Miyuki_Outfit_CozyKnit"), Is.False);

            // Restore default Honor Uniform
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe.SetAccessories(false, false);
        }

        [Test]
        public void DesktopSettingsDto_PersistsWardrobeState_AndSmartAutoAttireRulesEvaluateCorrectly()
        {
            var storage = new DesktopStateRepository(_tempDir);
            var settings = storage.LoadDesktopSettings();
            settings.activeOutfitId = "crystal_idol";
            settings.accessoryGlassesEnabled = true;
            settings.accessoryHeadphonesEnabled = true;
            settings.smartAutoAttireEnabled = true;
            settings.activeWardrobeSlotId = "slot_abc123";
            storage.SaveDesktopSettings(settings);

            DesktopSettingsDto reloaded = storage.LoadDesktopSettings();
            Assert.That(reloaded.activeOutfitId, Is.EqualTo("crystal_idol"));
            Assert.That(reloaded.accessoryGlassesEnabled, Is.True);
            Assert.That(reloaded.accessoryHeadphonesEnabled, Is.True);
            Assert.That(reloaded.smartAutoAttireEnabled, Is.True);
            Assert.That(reloaded.activeWardrobeSlotId, Is.EqualTo("slot_abc123"));

            // Test Smart Auto-Attire state machine
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var wardrobe = bridge.WardrobeController;
            var bus = new CompanionEventBus();
            var foleyEvents = new List<FoleyRequestedEvent>();
            bus.Subscribe<FoleyRequestedEvent>(e => foleyEvents.Add(e));
            wardrobe.BindEventBus(bus);

            try
            {
                wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
                wardrobe.SetAccessories(false, false);
                wardrobe.SetSmartAutoAttireEnabled(true, evaluateNow: false);

                // Pomodoro Focus -> Study Glasses ON
                bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.FocusWork, 1500f, 0, isPaused: false));
                Assert.That(wardrobe.GlassesEnabled, Is.True);

                // Spatial ASMR -> Studio Headphones ON + Cozy Knit if AsmrHeadRest
                bus.Publish(new AsmrSpatialModeChangedEvent(true));
                Assert.That(wardrobe.HeadphonesEnabled, Is.True);

                wardrobe.NotifyActivityChanged(MiyukiActivityState.AsmrHeadRest);
                Assert.That(wardrobe.CurrentOutfit, Is.EqualTo(MiyukiOutfitId.CozyKnit));

                // Crystal Holo-Stage Dance -> Crystal Idol Stage Dress
                wardrobe.NotifyDanceModeChanged(active: true, isCrystalHoloStage: true);
                Assert.That(wardrobe.CurrentOutfit, Is.EqualTo(MiyukiOutfitId.CrystalIdol));
                Assert.That(foleyEvents.Exists(e => e.Category == FoleyCategory.WardrobeShimmer), Is.True,
                    "Auto outfit swaps should trigger FoleyCategory.WardrobeShimmer audio.");
            }
            finally
            {
                wardrobe.UnbindEventBus();
                wardrobe.SetSmartAutoAttireEnabled(false, evaluateNow: false);
                wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
                wardrobe.SetAccessories(false, false);
            }
        }

        [Test]
        public async Task VrmRuntimeAvatarLoader_WardrobeSlots_ImportRenameThumbnailSwitchDeleteAndReturnToBuiltIn()
        {
            string vrmAssetPath = Path.GetFullPath(Path.Combine(Application.dataPath, "Models", "shiba_miyuki.vrm"));
            Assert.That(File.Exists(vrmAssetPath), Is.True);

            var rootGo = new GameObject("WardrobeSlotHost");
            var defaultAvatar = new GameObject("DefaultMiyuki");
            defaultAvatar.transform.SetParent(rootGo.transform, false);
            var bridge = rootGo.AddComponent<MiyukiUnityBridge>();
            var bus = new CompanionEventBus();

            try
            {
                var loader = new VrmRuntimeAvatarLoader(
                    bridge,
                    bus,
                    customStorageDirectory: Path.Combine(_tempDir, "custom_models"),
                    defaultAvatarRoot: defaultAvatar,
                    customVrmLoader: (path, ct) =>
                    {
                        var dummy = new GameObject("ImportedSlot_" + Path.GetFileNameWithoutExtension(path));
                        var vrm = dummy.AddComponent<Vrm10Instance>();
                        return Task.FromResult(vrm);
                    });

                // 1. Import into persistent wardrobe_slots directory without activating
                AvatarLoadResult importRes = await loader.ImportWardrobeSlotAsync(vrmAssetPath, "Winter Concert", activateImmediately: false);
                Assert.That(importRes.Success, Is.True, importRes.ErrorMessage);
                Assert.That(loader.WardrobeSlots.Count, Is.EqualTo(1));

                WardrobeSlotEntry slot = loader.WardrobeSlots[0];
                Assert.That(slot.displayName, Is.EqualTo("Winter Concert"));
                Assert.That(File.Exists(Path.Combine(loader.WardrobeSlotsDirectory, slot.vrmFileName)), Is.True);
                Assert.That(File.Exists(Path.Combine(loader.WardrobeSlotsDirectory, slot.thumbnailFileName)), Is.True);

                Texture2D thumb = loader.LoadSlotThumbnailTexture(slot);
                Assert.That(thumb, Is.Not.Null);
                UnityEngine.Object.DestroyImmediate(thumb);

                // 2. Rename persists across loader instances
                Assert.That(loader.RenameWardrobeSlot(slot.slotId, "Snow Miku Fan Outfit"), Is.True);
                var reloadedLoader = new VrmRuntimeAvatarLoader(
                    bridge,
                    bus,
                    customStorageDirectory: Path.Combine(_tempDir, "custom_models"),
                    defaultAvatarRoot: defaultAvatar);
                Assert.That(reloadedLoader.WardrobeSlots.Count, Is.EqualTo(1));
                Assert.That(reloadedLoader.WardrobeSlots[0].displayName, Is.EqualTo("Snow Miku Fan Outfit"));

                // 3. Activating slot must populate ActiveWardrobeSlotId BEFORE AvatarChangedEvent fires
                EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
                var sceneBridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
                var sceneDefaultAvatar = sceneBridge.AvatarRoot;
                var templateVrm = sceneDefaultAvatar.GetComponentInChildren<Vrm10Instance>(true);

                string eventSlotIdAtPublish = null;
                string eventDisplayName = null;
                var humanoidLoader = new VrmRuntimeAvatarLoader(
                    sceneBridge,
                    bus,
                    customStorageDirectory: Path.Combine(_tempDir, "custom_models"),
                    defaultAvatarRoot: sceneDefaultAvatar,
                    customVrmLoader: (path, ct) =>
                    {
                        var clone = UnityEngine.Object.Instantiate(templateVrm.gameObject);
                        return Task.FromResult(clone.GetComponent<Vrm10Instance>());
                    });
                bus.Subscribe<AvatarChangedEvent>(e =>
                {
                    if (e.IsCustomAvatar)
                    {
                        eventSlotIdAtPublish = humanoidLoader.ActiveWardrobeSlotId;
                        eventDisplayName = e.DisplayName;
                    }
                });
                AvatarLoadResult actRes = await humanoidLoader.ActivateWardrobeSlotAsync(slot.slotId);
                Assert.That(actRes.Success, Is.True, actRes.ErrorMessage);
                Assert.That(humanoidLoader.ActiveWardrobeSlotId, Is.EqualTo(slot.slotId));
                Assert.That(eventSlotIdAtPublish, Is.EqualTo(slot.slotId), "ActiveWardrobeSlotId must be set BEFORE AvatarChangedEvent fires.");
                Assert.That(eventDisplayName, Is.EqualTo("Snow Miku Fan Outfit"));
                Assert.That(UiVectorIconFactory.HasIcon("honor"), Is.False);
                Assert.That(UiVectorIconFactory.HasIcon("Wardrobe"), Is.True);

                // 4. 1-click return to built-in wardrobe
                humanoidLoader.ReturnToBuiltInWardrobe();
                Assert.That(humanoidLoader.IsCustomAvatarActive, Is.False);
                Assert.That(humanoidLoader.ActiveWardrobeSlotId, Is.Empty);

                // 5. Delete cleans up index + files
                Assert.That(humanoidLoader.DeleteWardrobeSlot(slot.slotId), Is.True);
                Assert.That(humanoidLoader.WardrobeSlots.Count, Is.EqualTo(0));
                Assert.That(File.Exists(Path.Combine(humanoidLoader.WardrobeSlotsDirectory, slot.vrmFileName)), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
