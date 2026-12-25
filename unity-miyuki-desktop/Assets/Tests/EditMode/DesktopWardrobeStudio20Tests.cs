using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopWardrobeStudio20Tests
    {
        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiWardrobeU1_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [Test]
        public void GoldenVectors_MaterialProtection_Presets_AndAccessories_MatchContract1To1()
        {
            string goldenPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "tests", "golden", "u1_wardrobe_fabric_vectors.json"));
            Assert.That(File.Exists(goldenPath), Is.True, $"Missing golden vector file: {goldenPath}");

            string json = File.ReadAllText(goldenPath, Encoding.UTF8);
            Assert.That(MiniJson.TryDeserialize(json, out object raw, out string err), Is.True, err);
            var root = raw as Dictionary<string, object>;
            Assert.That(root, Is.Not.Null);

            // 1. Protected materials (12 shiba_miyuki.vrm + 4 third-party VRM)
            var protectedList = root["protectedMaterials"] as List<object>;
            Assert.That(protectedList, Is.Not.Null);
            Assert.That(protectedList.Count, Is.EqualTo(16));
            for (int i = 0; i < protectedList.Count; i++)
            {
                string matName = protectedList[i].ToString();
                Assert.That(
                    MiyukiMaterialSlotClassifier.Classify(matName),
                    Is.EqualTo(WardrobeMaterialSlotRole.Protected),
                    $"Material '{matName}' MUST be Protected.");
            }

            // 2. Customizable materials (14 shiba_miyuki.vrm + 2 generic/modular)
            var customList = root["customizableMaterials"] as List<object>;
            Assert.That(customList, Is.Not.Null);
            Assert.That(customList.Count, Is.EqualTo(16));
            for (int i = 0; i < customList.Count; i++)
            {
                var entry = customList[i] as Dictionary<string, object>;
                string matName = entry["name"].ToString();
                string expectedRole = entry["role"].ToString();
                Assert.That(
                    MiyukiMaterialSlotClassifier.Classify(matName).ToString(),
                    Is.EqualTo(expectedRole),
                    $"Material '{matName}' role mismatch.");
            }

            // 3. 6 Canonical Live Fabric Studio Presets
            var presets = root["fabricPresets"] as List<object>;
            Assert.That(presets, Is.Not.Null);
            Assert.That(presets.Count, Is.EqualTo(6));
            for (int i = 0; i < presets.Count; i++)
            {
                var entry = presets[i] as Dictionary<string, object>;
                string id = entry["presetId"].ToString();
                FabricStudioProfile actual = WardrobeStudioCatalog.CreatePresetProfile(id);
                Assert.That(actual.presetId, Is.EqualTo(id));
                Assert.That(actual.weaveMode, Is.EqualTo(entry["weaveMode"].ToString()));
                Assert.That(actual.primaryTintHex, Is.EqualTo(entry["primaryTintHex"].ToString()));
                Assert.That(actual.accentTintHex, Is.EqualTo(entry["accentTintHex"].ToString()));
                Assert.That(actual.roughness01, Is.EqualTo(Convert.ToSingle(entry["roughness01"])).Within(1e-3f));
                Assert.That(actual.sheen01, Is.EqualTo(Convert.ToSingle(entry["sheen01"])).Within(1e-3f));
                Assert.That(actual.metallicTrim01, Is.EqualTo(Convert.ToSingle(entry["metallicTrim01"])).Within(1e-3f));
                Assert.That(actual.IsNeutralDefault, Is.EqualTo(Convert.ToBoolean(entry["isNeutralDefault"])));
            }

            // 4. 7 Built-In Modular Accessories
            var accs = root["builtInAccessories"] as List<object>;
            Assert.That(accs, Is.Not.Null);
            Assert.That(accs.Count, Is.EqualTo(7));
            for (int i = 0; i < accs.Count; i++)
            {
                var entry = accs[i] as Dictionary<string, object>;
                BuiltInAccessoryId accId = WardrobeStudioCatalog.ParseAccessoryId(entry["id"].ToString());
                Assert.That(WardrobeStudioCatalog.TryGetAccessorySpec(accId, out BuiltInAccessorySpec spec), Is.True);
                Assert.That(spec.Slot.ToString(), Is.EqualTo(entry["slot"].ToString()));
                Assert.That(spec.DisplayName, Is.EqualTo(entry["displayName"].ToString()));
                Assert.That(spec.AttachBone.ToString(), Is.EqualTo(entry["bone"].ToString()));
                Assert.That(spec.HideInAsmr, Is.EqualTo(Convert.ToBoolean(entry["hideInAsmr"])));
            }
        }

        [Test]
        public void ModularGlbValidator_EnforcesSecurityBounds_AndAcceptsMinimalValidGlb()
        {
            Assert.That(ModularGlbValidator.ValidateFile(@"\\server\share\hat.glb").IsValid, Is.False);
            Assert.That(ModularGlbValidator.ValidateFile(@"//server/share/hat.glb").IsValid, Is.False);
            Assert.That(ModularGlbValidator.ValidateFile(@"..\evil.glb").IsValid, Is.False);
            Assert.That(ModularGlbValidator.ValidateFile(Path.Combine(_tempDir, "model.vrm")).IsValid, Is.False);
            Assert.That(ModularGlbValidator.ValidateFile(Path.Combine(_tempDir, "bad.exe")).IsValid, Is.False);

            // Bad magic
            byte[] badMagic = BuildGlbBytes("{\"asset\":{\"version\":\"2.0\"}}", Array.Empty<byte>());
            badMagic[0] = (byte)'X';
            Assert.That(ModularGlbValidator.ValidateBytes(badMagic).IsValid, Is.False);

            // Biological protection covers third-party VRM edge names (M4)
            Assert.That(MiyukiMaterialSlotClassifier.IsProtected("Mat_Eyebrow_Frame"), Is.True);
            Assert.That(MiyukiMaterialSlotClassifier.IsProtected("Mat_Brow_Ribbon"), Is.True);
            Assert.That(MiyukiMaterialSlotClassifier.IsProtected("Mat_Lash_Gold"), Is.True);
            Assert.That(MiyukiMaterialSlotClassifier.IsProtected("Mat_Gold_Teeth"), Is.True);
            Assert.That(MiyukiMaterialSlotClassifier.IsProtected("Mat_Lips_Sheer"), Is.True);
            Assert.That(MiyukiMaterialSlotClassifier.IsProtected("Mat_Sclera_Cloth"), Is.True);

            // External URI rejection (plain, RFC 8259 Unicode-escaped key, and uppercase DATA: bypass)
            byte[] extUri = BuildGlbBytes(
                "{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"byteLength\":12,\"uri\":\"http://evil.invalid/a.bin\"}]}",
                Array.Empty<byte>());
            Assert.That(ModularGlbValidator.ValidateBytes(extUri).IsValid, Is.False);

            byte[] unicodeEscapeUri = BuildGlbBytes(
                "{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"byteLength\":12,\"\\u0075ri\":\"\\\\\\\\attacker\\\\share\\\\exfil.bin\"}]}",
                Array.Empty<byte>());
            Assert.That(ModularGlbValidator.ValidateBytes(unicodeEscapeUri).IsValid, Is.False);

            byte[] upperDataUri = BuildGlbBytes(
                "{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"byteLength\":12,\"uri\":\"DATA:../../secret.bin\"}]}",
                Array.Empty<byte>());
            Assert.That(ModularGlbValidator.ValidateBytes(upperDataUri).IsValid, Is.False);

            // Valid minimal GLB v2 triangle
            byte[] validGlb = BuildMinimalTriangleGlbBytes();
            string validPath = Path.Combine(_tempDir, "star_clip.glb");
            File.WriteAllBytes(validPath, validGlb);
            ModularGlbValidationResult ok = ModularGlbValidator.ValidateFile(validPath);
            Assert.That(ok.IsValid, Is.True, ok.ErrorMessage);
            Assert.That(ok.FileLengthBytes, Is.EqualTo(validGlb.Length));
        }

        [Test]
        public void LiveFabricStudio_ProtectsSkinEyeHair_PreservesPbrClothBounce_AndRoundTripsLosslessly()
        {
            GameObject avatar = BuildMockAvatarWithProtectedAndClothingMaterials(
                out Material skinMat,
                out Material eyeMat,
                out Material hairMat,
                out Material uniformMat,
                out Material sheerMat,
                out Material crestMat);

            Color origSkin = skinMat.GetColor("_Color");
            Color origEye = eyeMat.GetColor("_Color");
            Color origHair = hairMat.GetColor("_Color");
            Color origUniform = uniformMat.GetColor("_Color");

            using var fabric = new LiveFabricStudioController();

            // 1. Apply MidnightVelvet in AnimeToon
            FabricStudioProfile velvet = WardrobeStudioCatalog.CreatePresetProfile(FabricPresetId.MidnightVelvet);
            fabric.ApplyProfile(avatar, velvet, ResolvedAvatarRenderProfile.AnimeToon, useSharedMaterials: true);

            Assert.That(fabric.LastProtectedMaterialCount, Is.EqualTo(3));
            Assert.That(fabric.LastCustomMaterialCount, Is.EqualTo(3));

            // Protected materials untouched
            Assert.That(skinMat.GetColor("_Color"), Is.EqualTo(origSkin));
            Assert.That(eyeMat.GetColor("_Color"), Is.EqualTo(origEye));
            Assert.That(hairMat.GetColor("_Color"), Is.EqualTo(origHair));

            // Customizable AAAAnimeToon materials receive _MiyukiFabric* overrides
            Color expectedPrimary = WardrobeStudioCatalog.ParseHexColor(velvet.primaryTintHex, Color.white);
            Assert.That(uniformMat.GetColor("_MiyukiFabricTint").r, Is.EqualTo(expectedPrimary.r).Within(0.01f));
            Assert.That(uniformMat.GetFloat("_MiyukiFabricWeaveMode"), Is.EqualTo((float)FabricWeaveMode.VelvetSheen).Within(0.01f));
            Assert.That(uniformMat.GetFloat("_MiyukiFabricSheen"), Is.EqualTo(velvet.sheen01).Within(0.01f));
            Assert.That(crestMat.GetFloat("_MiyukiFabricMetallicBoost"), Is.EqualTo(velvet.metallicTrim01).Within(0.01f));
            Assert.That(sheerMat.GetFloat("_MiyukiFabricSheen"), Is.EqualTo(velvet.sheen01).Within(0.01f));

            // 2. Switch AnimeToon -> SemiRealisticPBR and verify proportional cloth-bounce _EmissionColor scaling
            MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(avatar, useSharedMaterials: true);
            Color untintedPbrBounce = uniformMat.GetColor("_EmissionColor");
            Assert.That(untintedPbrBounce.maxColorComponent, Is.GreaterThan(0.15f), "URP/Lit cloth should have ACES hemisphere cloth bounce.");

            fabric.OnRenderStyleApplied(avatar, ResolvedAvatarRenderProfile.SemiRealisticPbr, useSharedMaterials: true);
            Color tintedPbrBase = uniformMat.GetColor("_BaseColor");
            Color tintedPbrBounce = uniformMat.GetColor("_EmissionColor");
            Assert.That(tintedPbrBase.r, Is.EqualTo(origUniform.r * expectedPrimary.r).Within(0.02f));
            Assert.That(tintedPbrBounce.r, Is.EqualTo(untintedPbrBounce.r * expectedPrimary.linear.r).Within(0.02f));
            Assert.That(uniformMat.GetTexture("_BumpMap"), Is.Not.Null, "PBR VelvetSheen should bind shared procedural weave normal map.");

            // 3. Switch SemiRealisticPBR -> AnimeToon -> ResetToDefault and verify 100% lossless restoration
            MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(avatar, useSharedMaterials: true);
            fabric.OnRenderStyleApplied(avatar, ResolvedAvatarRenderProfile.AnimeToon, useSharedMaterials: true);
            fabric.ResetToDefault(avatar, ResolvedAvatarRenderProfile.AnimeToon, useSharedMaterials: true);

            Assert.That(fabric.IsNeutralDefault, Is.True);
            Assert.That(uniformMat.GetColor("_Color"), Is.EqualTo(origUniform));
            Assert.That(uniformMat.GetColor("_MiyukiFabricTint"), Is.EqualTo(Color.white));
            Assert.That(uniformMat.GetFloat("_MiyukiFabricWeaveStrength"), Is.EqualTo(0f).Within(1e-4f));
            Assert.That(uniformMat.GetFloat("_MiyukiFabricSheen"), Is.EqualTo(0f).Within(1e-4f));
            Assert.That(skinMat.GetColor("_Color"), Is.EqualTo(origSkin));
        }

        [Test]
        public void ModularWardrobeLayers_EquipBuiltIns_AsmrHide_CustomGlbLoadAndDeterministicDispose()
        {
            GameObject avatar = BuildMockAvatarWithProtectedAndClothingMaterials(out _, out _, out _, out _, out _, out _);
            var head = new GameObject("J_Bip_C_Head");
            head.transform.SetParent(avatar.transform, false);
            var neck = new GameObject("J_Bip_C_Neck");
            neck.transform.SetParent(avatar.transform, false);
            var chest = new GameObject("J_Bip_C_UpperChest");
            chest.transform.SetParent(avatar.transform, false);

            var wardrobe = avatar.AddComponent<MiyukiWardrobeController>();
            wardrobe.RebindAvatarRoot(avatar);

            Assert.That(wardrobe.SetModularAccessory(WardrobeLayerSlot.Eyewear, BuiltInAccessoryId.ScholarGlasses), Is.True);
            Assert.That(wardrobe.SetModularAccessory(WardrobeLayerSlot.Headwear, BuiltInAccessoryId.WinterBeret), Is.True);
            Assert.That(wardrobe.SetModularAccessory(WardrobeLayerSlot.Neckwear, BuiltInAccessoryId.SilkScarf), Is.True);
            Assert.That(wardrobe.SetModularAccessory(WardrobeLayerSlot.Shoulders, BuiltInAccessoryId.FrostCapelet), Is.True);
            Assert.That(wardrobe.ModularLayers.ActiveLayerCount, Is.EqualTo(4));

            // Option 1 ASMR must hide obstructing layers (WinterBeret, SilkScarf, FrostCapelet) while keeping ScholarGlasses
            wardrobe.NotifyActivityChanged(MiyukiActivityState.AsmrHeadRest);
            Assert.That(wardrobe.ModularLayers.IsLayerVisible(WardrobeLayerSlot.Eyewear), Is.True);
            Assert.That(wardrobe.ModularLayers.IsLayerVisible(WardrobeLayerSlot.Headwear), Is.False);
            Assert.That(wardrobe.ModularLayers.IsLayerVisible(WardrobeLayerSlot.Neckwear), Is.False);
            Assert.That(wardrobe.ModularLayers.IsLayerVisible(WardrobeLayerSlot.Shoulders), Is.False);

            // Exiting ASMR restores all layers
            wardrobe.NotifyActivityChanged(MiyukiActivityState.SeatedIdle);
            Assert.That(wardrobe.ModularLayers.IsLayerVisible(WardrobeLayerSlot.Headwear), Is.True);
            Assert.That(wardrobe.ModularLayers.IsLayerVisible(WardrobeLayerSlot.Neckwear), Is.True);
            Assert.That(wardrobe.ModularLayers.IsLayerVisible(WardrobeLayerSlot.Shoulders), Is.True);

            // Verify modular layers do not hijack Auto PBR detection for a pure URP/Lit third-party avatar
            var pbrAvatar = new GameObject("MockPbrThirdPartyAvatar");
            _created.Add(pbrAvatar);
            var pbrQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            pbrQuad.transform.SetParent(pbrAvatar.transform, false);
            var urpLitMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { name = "PbrBodyCloth" };
            pbrQuad.GetComponent<MeshRenderer>().sharedMaterial = urpLitMat;
            _created.Add(urpLitMat);
            var pbrWardrobe = pbrAvatar.AddComponent<MiyukiWardrobeController>();
            pbrWardrobe.RebindAvatarRoot(pbrAvatar);
            pbrWardrobe.SetModularAccessory(WardrobeLayerSlot.Headwear, BuiltInAccessoryId.WinterBeret);
            AvatarStyleDetectionReport pbrDetect = AvatarStyleDetector.DetectRenderProfile(pbrAvatar, AvatarRenderStyleMode.Auto);
            Assert.That(pbrDetect.ResolvedProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));

            // Real UniGLTF custom .glb import on Headwear slot + deterministic disposal
            string glbPath = Path.Combine(_tempDir, "custom_crown.glb");
            File.WriteAllBytes(glbPath, BuildMinimalTriangleGlbBytes());
            int disposedBefore = wardrobe.ModularLayers.DisposedLayerCount;

            Task<ModularAccessoryLoadResult> loadTask = wardrobe.ImportModularGlbAccessoryAsync(WardrobeLayerSlot.Headwear, glbPath);
            Assert.That(loadTask.IsCompleted, Is.True, "ImmediateCaller in EditMode should finish synchronously.");
            Assert.That(loadTask.Result.Success, Is.True, loadTask.Result.ErrorMessage);
            Assert.That(wardrobe.ModularLayers.DisposedLayerCount, Is.EqualTo(disposedBefore + 1));
            Assert.That(wardrobe.ModularLayers.GetActiveCustomGlbPath(WardrobeLayerSlot.Headwear), Is.EqualTo(Path.GetFullPath(glbPath)));

            wardrobe.ClearModularAccessory(WardrobeLayerSlot.Headwear);
            Assert.That(wardrobe.ModularLayers.DisposedLayerCount, Is.EqualTo(disposedBefore + 2));
            Assert.That(wardrobe.ModularLayers.ActiveLayerCount, Is.EqualTo(3));
        }

        [Test]
        public void AnalyticalDeskChairSpringColliders_SatisfyGeometryBounds_Exclusions_AndToggle()
        {
            var root = new GameObject("TestSpringAvatar");
            _created.Add(root);
            var vrm = root.AddComponent<Vrm10Instance>();
            vrm.SpringBone = new Vrm10InstanceSpringBone();

            var skirtSpring = new Vrm10InstanceSpringBone.Spring("SkirtFront");
            var hairBackSpring = new Vrm10InstanceSpringBone.Spring("HairBack");
            var hairBangSpring = new Vrm10InstanceSpringBone.Spring("HairBang");
            var hairAhogeSpring = new Vrm10InstanceSpringBone.Spring("HairAhoge");
            vrm.SpringBone.Springs.Add(skirtSpring);
            vrm.SpringBone.Springs.Add(hairBackSpring);
            vrm.SpringBone.Springs.Add(hairBangSpring);
            vrm.SpringBone.Springs.Add(hairAhogeSpring);

            var compositor = new MiyukiAvatarPoseCompositor();
            compositor.EnsureTouchSpringCollider(vrm);
            compositor.StepSeatedStageColliders(root.transform, isSeatedMode: true);

            Assert.That(compositor.StageColliderGroupCount, Is.EqualTo(7));

            // Check exact Cozy Study Desk analytical bounds
            Assert.That(compositor.DeskTopPlaneColliderTransform.position.y, Is.EqualTo(0.715f).Within(1e-4f));

            var deskCols = compositor.DeskSpringColliderTransform.GetComponents<VRM10SpringBoneCollider>();
            Assert.That(deskCols.Length, Is.EqualTo(2));
            Assert.That(compositor.DeskSpringColliderTransform.position.y + deskCols[0].Radius, Is.LessThanOrEqualTo(0.7151f));

            var chairBackCols = compositor.ChairBackSpringColliderTransform.GetComponents<VRM10SpringBoneCollider>();
            Assert.That(chairBackCols.Length, Is.EqualTo(2));
            Assert.That(compositor.ChairBackSpringColliderTransform.position.z + chairBackCols[0].Radius, Is.LessThanOrEqualTo(-0.1869f));

            var chairSeatCols = compositor.ChairSeatSpringColliderTransform.GetComponents<VRM10SpringBoneCollider>();
            Assert.That(chairSeatCols.Length, Is.EqualTo(1));
            Assert.That(compositor.ChairSeatSpringColliderTransform.position.y + chairSeatCols[0].Radius, Is.LessThanOrEqualTo(0.4501f));

            var armrestCols = compositor.ChairArmrestsSpringColliderTransform.GetComponents<VRM10SpringBoneCollider>();
            Assert.That(armrestCols.Length, Is.EqualTo(2));
            Assert.That(Mathf.Abs(armrestCols[0].Offset.x), Is.InRange(0.220f, 0.312f));

            // Verify SpringBone group exclusions: HairBang & HairAhoge NEVER get chair colliders; HairBack NEVER gets wrist cuff guard
            Assert.That(HasGroup(skirtSpring, "CG_StageDeskSurface"), Is.True);
            Assert.That(HasGroup(skirtSpring, "CG_StageChairBack"), Is.True);
            Assert.That(HasGroup(skirtSpring, "CG_StageChairSeat"), Is.True);
            Assert.That(HasGroup(skirtSpring, "CG_StageChairArmrests"), Is.True);
            Assert.That(HasGroup(hairBackSpring, "CG_StageAsmrWristCuffGuard"), Is.False);
            Assert.That(HasGroup(hairBangSpring, "CG_StageChairBack"), Is.False);
            Assert.That(HasGroup(hairBangSpring, "CG_StageChairSeat"), Is.False);
            Assert.That(HasGroup(hairAhogeSpring, "CG_StageChairBack"), Is.False);

            // Toggle OFF parks desk/chair colliders out of bounds
            compositor.DeskChairCollidersEnabled = false;
            compositor.StepSeatedStageColliders(root.transform, isSeatedMode: true);
            Assert.That(compositor.DeskSpringColliderTransform.position.y, Is.GreaterThan(5f));
            Assert.That(compositor.ChairBackSpringColliderTransform.position.y, Is.GreaterThan(5f));
            Assert.That(compositor.ChairSeatSpringColliderTransform.position.y, Is.GreaterThan(5f));
            Assert.That(compositor.ChairArmrestsSpringColliderTransform.position.y, Is.GreaterThan(5f));
        }

        [Test]
        public void WardrobeStudioService_PersistsEncryptedState_AndLanSyncMergeIsCommutativeAndIdempotent()
        {
            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            using var svc = new WardrobeStudioService(repo, bridge: null, eventBus: bus, clock: clock, storageRootOverride: _tempDir);

            svc.SelectFabricPreset("SnowflakeSatin", playShimmerFx: false);
            svc.SelectBuiltInLayer(WardrobeLayerSlot.Headwear, BuiltInAccessoryId.WinterBeret, playShimmerFx: false);
            svc.SelectBuiltInLayer(WardrobeLayerSlot.Neckwear, BuiltInAccessoryId.SilkScarf, playShimmerFx: false);
            svc.SetDeskChairCollidersEnabled(false);

            WardrobeStudioStateDto reloaded = repo.LoadWardrobeStudioState();
            Assert.That(reloaded.fabricPresetId, Is.EqualTo("SnowflakeSatin"));
            Assert.That(reloaded.weaveMode, Is.EqualTo("SilkSatin"));
            Assert.That(reloaded.headwearId, Is.EqualTo("WinterBeret"));
            Assert.That(reloaded.neckwearId, Is.EqualTo("SilkScarf"));
            Assert.That(reloaded.deskChairCollidersEnabled, Is.False);

            // Backup bundle JSON round-trip
            CompanionBackupBundleDto exported = repo.ExportBackupBundle();
            string json = CompanionBackupSerializer.ExportJson(exported, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto imported, out string err), Is.True, err);
            Assert.That(imported.wardrobeStudioState.fabricPresetId, Is.EqualTo("SnowflakeSatin"));
            Assert.That(imported.wardrobeStudioState.headwearId, Is.EqualTo("WinterBeret"));

            // LAN sync merge commutativity, tie-breaking, and idempotency
            var stateA = new WardrobeStudioStateDto
            {
                fabricPresetId = "MidnightVelvet",
                weaveMode = "VelvetSheen",
                primaryTintHex = "#343B66",
                accentTintHex = "#B898E8",
                roughness01 = 0.84f,
                sheen01 = 0.78f,
                metallicTrim01 = 0.45f,
                headwearId = "WinterBeret",
                updatedAtUtcMs = 2000L
            };
            var stateB = new WardrobeStudioStateDto
            {
                fabricPresetId = "SakuraSilk",
                weaveMode = "SilkSatin",
                primaryTintHex = "#F7C8DA",
                accentTintHex = "#FFEAF2",
                roughness01 = 0.34f,
                sheen01 = 0.62f,
                metallicTrim01 = 0.25f,
                neckwearId = "SilkScarf",
                updatedAtUtcMs = 2000L
            };

            WardrobeStudioStateDto ab = LanSyncMergeEngine.MergeWardrobeStudioStates(stateA, stateB);
            WardrobeStudioStateDto ba = LanSyncMergeEngine.MergeWardrobeStudioStates(stateB, stateA);
            WardrobeStudioStateDto abIdem = LanSyncMergeEngine.MergeWardrobeStudioStates(ab, stateB);
            Assert.That(ab.fabricPresetId, Is.EqualTo(ba.fabricPresetId));
            Assert.That(ab.fabricPresetId, Is.EqualTo(abIdem.fabricPresetId));
            Assert.That(ab.fabricPresetId, Is.EqualTo("SakuraSilk"), "Equal timestamp tie-break must be deterministic.");
        }

        [Test]
        public void Wardrobe20Ui_WiresFabricPresets_Layers_AndCollidersToggle()
        {
            var camGo = new GameObject("TestWardrobe20UiCam");
            _created.Add(camGo);
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            using var wardrobeSvc = new WardrobeStudioService(repo, bridge: null, eventBus: bus, clock: clock, storageRootOverride: _tempDir);

            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService(wardrobeSvc);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                ui.OpenWardrobeModal();
                WardrobeStudioSubView sub = ui.View.WardrobeStudioView;
                Assert.That(sub, Is.Not.Null);
                Assert.That(sub.FabricPresetButtons.Count, Is.EqualTo(6));
                Assert.That(sub.LayerCycleButtons.Count, Is.EqualTo(4));

                sub.FabricPresetButtons["MidnightVelvet"].onClick.Invoke();
                Assert.That(wardrobeSvc.CurrentState.fabricPresetId, Is.EqualTo("MidnightVelvet"));
                Assert.That(sub.WeaveCycleLabel.text, Does.Contain("VelvetSheen"));

                sub.LayerCycleButtons[WardrobeLayerSlot.Headwear].onClick.Invoke();
                Assert.That(wardrobeSvc.CurrentState.headwearId, Is.EqualTo("VelvetRibbonBow"));

                sub.DeskChairCollidersButton.onClick.Invoke();
                Assert.That(wardrobeSvc.CurrentState.deskChairCollidersEnabled, Is.False);
                Assert.That(sub.DeskChairCollidersLabel.text, Does.Contain("Off"));
            }
            finally
            {
                ui.Shutdown();
            }
        }

        private GameObject BuildMockAvatarWithProtectedAndClothingMaterials(
            out Material skinMat,
            out Material eyeMat,
            out Material hairMat,
            out Material uniformMat,
            out Material sheerMat,
            out Material crestMat)
        {
            var root = new GameObject("MockWardrobeAvatar");
            _created.Add(root);

            Shader toon = Shader.Find("JoyfulPascal/AAAAnimeToon") ?? Shader.Find("Universal Render Pipeline/Lit");
            Shader sheer = Shader.Find("JoyfulPascal/AAAAnimeSheer") ?? toon;

            Material MakeChild(string goName, string matName, Shader sh, Color col)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = goName;
                go.transform.SetParent(root.transform, false);
                var mat = new Material(sh) { name = matName };
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
                go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                _created.Add(mat);
                return mat;
            }

            skinMat = MakeChild("Face", "miyuki.face_skin_iris", toon, new Color(0.99f, 0.90f, 0.85f, 1f));
            eyeMat = MakeChild("Eye", "miyuki.face_eye", toon, new Color(0.25f, 0.45f, 0.90f, 1f));
            hairMat = MakeChild("Hair", "miyuki.hair_main", toon, new Color(0.10f, 0.12f, 0.22f, 1f));
            uniformMat = MakeChild("Miyuki_Uniform", "miyuki.uniform", toon, new Color(0.92f, 0.96f, 0.95f, 1f));
            sheerMat = MakeChild("Miyuki_Sheer", "miyuki.sheer_gown", sheer, new Color(0.85f, 0.95f, 1.0f, 0.75f));
            crestMat = MakeChild("Miyuki_BloomCrests", "miyuki.crest_metallic", toon, new Color(0.95f, 0.85f, 0.45f, 1f));
            return root;
        }

        private static bool HasGroup(Vrm10InstanceSpringBone.Spring spring, string name)
        {
            if (spring?.ColliderGroups == null) return false;
            for (int i = 0; i < spring.ColliderGroups.Count; i++)
            {
                if (spring.ColliderGroups[i] != null && string.Equals(spring.ColliderGroups[i].Name, name, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static byte[] BuildMinimalTriangleGlbBytes()
        {
            // 3 vertices (36 bytes) + 3 ushort indices padded to 4-byte boundary (8 bytes) = 44 bytes BIN
            var bin = new byte[44];
            float[] verts = { 0f, 0f, 0f, 0.1f, 0f, 0f, 0.05f, 0.1f, 0f };
            Buffer.BlockCopy(verts, 0, bin, 0, 36);
            ushort[] idx = { 0, 1, 2, 0 };
            Buffer.BlockCopy(idx, 0, bin, 36, 8);

            const string json =
                "{\"asset\":{\"version\":\"2.0\"}," +
                "\"scene\":0,\"scenes\":[{\"nodes\":[0]}]," +
                "\"nodes\":[{\"mesh\":0,\"name\":\"CrownTri\"}]," +
                "\"meshes\":[{\"name\":\"CrownTriMesh\",\"primitives\":[{\"attributes\":{\"POSITION\":0},\"indices\":1,\"material\":0}]}]," +
                "\"materials\":[{\"name\":\"CrownGold\",\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.95,0.82,0.42,1.0],\"metallicFactor\":0.8,\"roughnessFactor\":0.25}}]," +
                "\"buffers\":[{\"byteLength\":44}]," +
                "\"bufferViews\":[" +
                "{\"buffer\":0,\"byteOffset\":0,\"byteLength\":36,\"target\":34962}," +
                "{\"buffer\":0,\"byteOffset\":36,\"byteLength\":6,\"target\":34963}]," +
                "\"accessors\":[" +
                "{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\",\"min\":[0,0,0],\"max\":[0.1,0.1,0]}," +
                "{\"bufferView\":1,\"componentType\":5123,\"count\":3,\"type\":\"SCALAR\"}]}";
            return BuildGlbBytes(json, bin);
        }

        private static byte[] BuildGlbBytes(string json, byte[] bin)
        {
            byte[] jsonRaw = Encoding.UTF8.GetBytes(json);
            int jsonPaddedLen = (jsonRaw.Length + 3) & ~3;
            int binPaddedLen = bin.Length > 0 ? ((bin.Length + 3) & ~3) : 0;
            int totalLen = 12 + 8 + jsonPaddedLen + (binPaddedLen > 0 ? 8 + binPaddedLen : 0);

            using var ms = new MemoryStream(totalLen);
            using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            bw.Write(ModularGlbValidator.GlbMagic);
            bw.Write(ModularGlbValidator.GlbVersion2);
            bw.Write((uint)totalLen);

            bw.Write((uint)jsonPaddedLen);
            bw.Write(ModularGlbValidator.ChunkTypeJson);
            bw.Write(jsonRaw);
            for (int i = jsonRaw.Length; i < jsonPaddedLen; i++) bw.Write((byte)0x20);

            if (binPaddedLen > 0)
            {
                bw.Write((uint)binPaddedLen);
                bw.Write(ModularGlbValidator.ChunkTypeBin);
                bw.Write(bin);
                for (int i = bin.Length; i < binPaddedLen; i++) bw.Write((byte)0x00);
            }

            return ms.ToArray();
        }
    }
}
