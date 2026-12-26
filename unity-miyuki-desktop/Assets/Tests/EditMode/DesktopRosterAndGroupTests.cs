using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class DesktopRosterAndGroupTests
    {
        private sealed class FakeVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; private set; }
            public string ActiveVoiceName => "TestSapi";
            public readonly List<string> Spoken = new List<string>();
            public void Speak(string text, float rate = 1f, float volume = 1f) { IsSpeaking = true; Spoken.Add(text); }
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private sealed class FakeAvatarLoader : IAvatarRuntimeLoader
        {
            public bool IsCustomAvatarActive { get; private set; }
            public string ActiveModelPath { get; private set; } = string.Empty;
            public bool ShouldFailNextLoad { get; set; }
            public int ResetCalls { get; private set; }

            public Task<AvatarLoadResult> LoadCustomVrmAsync(string sourceFilePath, CancellationToken cancellationToken = default)
            {
                if (ShouldFailNextLoad) return Task.FromResult(new AvatarLoadResult(false, ActiveModelPath, "Simulated failure"));
                IsCustomAvatarActive = true;
                ActiveModelPath = sourceFilePath ?? string.Empty;
                return Task.FromResult(new AvatarLoadResult(true, ActiveModelPath));
            }

            public void ResetToDefaultAvatar()
            {
                IsCustomAvatarActive = false;
                ActiveModelPath = string.Empty;
                ResetCalls++;
            }
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiRosterTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }

        [Test]
        public void RosterStorage_SeedsDefaults_RoundTrips_AndPublishesEvents()
        {
            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);

            int updatedEvents = 0;
            bus.Subscribe<CharacterRosterUpdatedEvent>(_ => updatedEvents++);

            CharacterRosterStoreDto initial = repo.LoadCharacterRosterStore();
            Assert.That(initial.activeCharacterId, Is.EqualTo("miyuki_primary"));
            Assert.That(initial.characters.Count, Is.EqualTo(2));
            Assert.That(initial.characters[0].characterId, Is.EqualTo("miyuki_primary"));
            Assert.That(initial.characters[1].characterId, Is.EqualTo("aria_co"));
            Assert.That(initial.characters[1].renderStyleMode, Is.EqualTo("SemiRealisticPBR"));

            initial.groupConfig.squadCount = 3;
            initial.groupConfig.formation = "Triangle";
            repo.SaveCharacterRosterStore(initial);

            Assert.That(updatedEvents, Is.EqualTo(1));
            CharacterRosterStoreDto reloaded = repo.LoadCharacterRosterStore();
            Assert.That(reloaded.groupConfig.squadCount, Is.EqualTo(3));
            Assert.That(reloaded.groupConfig.formation, Is.EqualTo("Triangle"));
        }

        [Test]
        public void BackupSanitizer_AndLanSyncMerge_EnforceCaps_RejectPathTraversal_AndPreserveLocalPrimaryVrm()
        {
            var rawStore = new CharacterRosterStoreDto
            {
                activeCharacterId = "miyuki_primary",
                groupConfig = new GroupDanceConfigDto
                {
                    squadCount = 99,
                    formation = "BadFormation",
                    syncPattern = "BadSync",
                    cameraMode = "BadCam",
                    stageMode = "CozyRoomOpenFloor",
                    canonBeatLag = 12f,
                    rosterMemberIds = new List<string> { "a", "b", "c", "d", "e", "f", "g" }
                }
            };
            for (int i = 0; i < 30; i++)
            {
                rawStore.characters.Add(new CharacterRosterEntryDto
                {
                    characterId = $"c_{i}",
                    displayName = $"Char\0{i}",
                    vrmPath = i == 0 ? "..\\..\\secret.vrm" : "C:/safe/char.vrm",
                    heightScale = i == 0 ? 5.0f : 0.1f,
                    renderStyleMode = i % 2 == 0 ? "SemiRealisticPBR" : "InvalidMode"
                });
            }

            CharacterRosterStoreDto clean = CompanionBackupSerializer.SanitizeCharacterRosterStore(rawStore);
            Assert.That(clean.characters.Count, Is.EqualTo(24));
            Assert.That(clean.characters[0].vrmPath, Is.Empty, "Path traversal '..' must be stripped.");
            Assert.That(clean.characters[0].heightScale, Is.EqualTo(1.45f).Within(1e-4f));
            Assert.That(clean.characters[1].heightScale, Is.EqualTo(0.65f).Within(1e-4f));
            Assert.That(clean.characters[0].renderStyleMode, Is.EqualTo("SemiRealisticPBR"));
            Assert.That(clean.characters[1].renderStyleMode, Is.EqualTo("Auto"));
            Assert.That(clean.groupConfig.squadCount, Is.EqualTo(5));
            Assert.That(clean.groupConfig.rosterMemberIds.Count, Is.EqualTo(5));
            Assert.That(clean.groupConfig.formation, Is.EqualTo("Duo"));
            Assert.That(clean.groupConfig.syncPattern, Is.EqualTo("Unison"));
            Assert.That(clean.groupConfig.cameraMode, Is.EqualTo("WideFormation"));
            Assert.That(clean.groupConfig.stageMode, Is.EqualTo("CozyRoomOpenFloor"));
            Assert.That(clean.groupConfig.canonBeatLag, Is.EqualTo(2.0f).Within(1e-4f));

            var localBundle = new CompanionBackupBundleDto
            {
                characterRoster = new CharacterRosterStoreDto
                {
                    characters = new List<CharacterRosterEntryDto>
                    {
                        new CharacterRosterEntryDto { characterId = "miyuki_primary", vrmPath = "local_custom.vrm", updatedAtMs = 100 },
                        new CharacterRosterEntryDto { characterId = "aria_co", displayName = "Aria Old", updatedAtMs = 100 }
                    }
                }
            };
            var remoteBundle = new CompanionBackupBundleDto
            {
                characterRoster = new CharacterRosterStoreDto
                {
                    characters = new List<CharacterRosterEntryDto>
                    {
                        new CharacterRosterEntryDto { characterId = "miyuki_primary", displayName = "Miyuki Updated", vrmPath = "remote_override.vrm", updatedAtMs = 500 },
                        new CharacterRosterEntryDto { characterId = "aria_co", displayName = "Aria New", updatedAtMs = 500 },
                        new CharacterRosterEntryDto { characterId = "sora_co", displayName = "Sora", updatedAtMs = 500 }
                    }
                }
            };

            CompanionBackupBundleDto merged = LanSyncMergeEngine.MergeBundles(localBundle, remoteBundle, out _);
            Assert.That(merged.characterRoster.characters.Count, Is.EqualTo(3));
            Assert.That(merged.characterRoster.characters[0].vrmPath, Is.EqualTo("local_custom.vrm"));
            Assert.That(merged.characterRoster.characters[1].displayName, Is.EqualTo("Aria New"));
        }

        [Test]
        public async Task CharacterRosterService_Crud_MixedClone_AndValidatedVrmImport_WorkCleanly()
        {
            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var svc = new CharacterRosterService(repo, bus, clock, _tempDir);

            CharacterRosterEntryDto clone = svc.AddMixedStyleClone("Luna", "SemiRealisticPBR");
            Assert.That(clone, Is.Not.Null);
            Assert.That(clone.displayName, Is.EqualTo("Luna"));
            Assert.That(svc.RemoveCharacter("miyuki_primary"), Is.False, "Default primary must never be removed.");

            CharacterRosterEntryDto cycled = svc.CycleCharacterStyle(clone.characterId);
            Assert.That(cycled.renderStyleMode, Is.EqualTo("Auto"));

            // Create minimal valid glTF-magic .vrm fixture and an invalid .txt file
            string badFile = Path.Combine(_tempDir, "not_vrm.txt");
            File.WriteAllText(badFile, "hello");
            Assert.That(await svc.ImportExternalVrmEntryAsync(badFile), Is.Null);

            string vrmFile = Path.Combine(_tempDir, "test_companion.vrm");
            byte[] jsonPayload = Encoding.UTF8.GetBytes("{\"asset\":{\"version\":\"2.0\"}}");
            int paddedJsonLen = (jsonPayload.Length + 3) & ~3;
            uint totalLen = (uint)(12 + 8 + paddedJsonLen);
            using (var fs = new FileStream(vrmFile, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs, Encoding.UTF8))
            {
                bw.Write(VrmModelValidator.GltfBinaryMagic);
                bw.Write(2u);
                bw.Write(totalLen);
                bw.Write((uint)paddedJsonLen);
                bw.Write(0x4E4F534Au); // "JSON"
                bw.Write(jsonPayload);
                for (int i = jsonPayload.Length; i < paddedJsonLen; i++) bw.Write((byte)0x20);
            }

            CharacterRosterEntryDto imported = await svc.ImportExternalVrmEntryAsync(vrmFile, "Kira");
            Assert.That(imported, Is.Not.Null);
            Assert.That(imported.displayName, Is.EqualTo("Kira"));
            Assert.That(File.Exists(imported.vrmPath), Is.True);
            var avatarLoader = new FakeAvatarLoader();
            var svcWithLoader = new CharacterRosterService(repo, bus, clock, _tempDir, avatarLoader);
            CharacterRosterEntryDto reimported = await svcWithLoader.ImportExternalVrmEntryAsync(vrmFile, "Kira");
            Assert.That(await svcWithLoader.SetActiveSoloCompanionAsync(reimported.characterId), Is.True);
            Assert.That(avatarLoader.IsCustomAvatarActive, Is.True);
            Assert.That(svcWithLoader.ActiveCharacterId, Is.EqualTo(reimported.characterId));

            // Switching to non-default clone (aria_co) must reset custom VRM back to default rig
            Assert.That(await svcWithLoader.SetActiveSoloCompanionAsync("aria_co"), Is.True);
            Assert.That(avatarLoader.IsCustomAvatarActive, Is.False);
            Assert.That(avatarLoader.ResetCalls, Is.EqualTo(1));
            Assert.That(svcWithLoader.ActiveCharacterId, Is.EqualTo("aria_co"));

            // Failed custom VRM load must NOT change activeCharacterId
            avatarLoader.ShouldFailNextLoad = true;
            Assert.That(await svcWithLoader.SetActiveSoloCompanionAsync(reimported.characterId), Is.False);
            Assert.That(svcWithLoader.ActiveCharacterId, Is.EqualTo("aria_co"));

            Assert.That(svc.RemoveCharacter(imported.characterId), Is.True);
        }

        [Test]
        public void DesktopVoiceManager_VoicePresetOverride_BypassesCuratedCatalogAndUsesOverridePreset()
        {
            var voiceProvider = new FakeVoiceProvider();
            var vm = new DesktopVoiceManager(
                voiceProvider,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true },
                desktopSettings: new DesktopSettingsDto { englishVoicePreset = "miyuki_graceful", neuralTtsEnabled = false, autoManageVoiceEngines = false });

            Assert.That(vm.ShouldBypassCuratedCatalog(null), Is.False);
            Assert.That(vm.ShouldBypassCuratedCatalog("miyuki_graceful"), Is.False);
            Assert.That(vm.ShouldBypassCuratedCatalog("aria_natural"), Is.True);

            string payload = DesktopVoiceManager.BuildKokoroRequestPayloadJson(
                "Hello!",
                vm.ResolveEffectiveVoicePreset(VoiceLanguage.English, "aria_natural"),
                "happy",
                1.0f,
                true,
                false);
            Assert.That(payload, Does.Contain("\"voice\":\"aria_natural\""));

            vm.EnqueueUtterance("Good morning!", "happy", isAmbient: false, spokenJapaneseText: null, flushExisting: false, curatedLineId: null, voicePresetOverride: "aria_natural");
            Assert.That(vm.LastPlaybackUsedBundledClip, Is.False, "Secondary preset override must bypass Miyuki's bundled curated stems.");
            Assert.That(voiceProvider.Spoken.Count, Is.EqualTo(1));
            vm.Shutdown();
        }

        [Test]
        public async Task GroupChatDirectorService_EnforcesMaxBanterTurns1_PersistsTaggedHistory_AndComputesLookAt()
        {
            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var rosterSvc = new CharacterRosterService(repo, bus, clock, _tempDir);
            var voiceProvider = new FakeVoiceProvider();
            var vm = new DesktopVoiceManager(
                voiceProvider,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true },
                desktopSettings: new DesktopSettingsDto { neuralTtsEnabled = false });
            var groupChat = new GroupChatDirectorService(rosterSvc, repo, llmProvider: null, voiceManager: vm, eventBus: bus, clock: clock);
            groupChat.SetGroupRoomActiveForTesting(true);

            var turnEvents = new List<GroupChatTurnDto>();
            bus.Subscribe<GroupChatTurnAddedEvent>(e => turnEvents.Add(e.Turn));
            int beforeHistoryCount = repo.LoadChatHistory().Count;

            LlmChatResponse resp = await groupChat.SendGroupTurnAsync("How should we plan our evening study?", "How should we plan our evening study?", CancellationToken.None);
            Assert.That(resp, Is.Not.Null);
            Assert.That(groupChat.LastBanterTurnCount, Is.EqualTo(1));
            Assert.That(turnEvents.Count, Is.EqualTo(2));
            Assert.That(turnEvents[0].isBanterReply, Is.False);
            Assert.That(turnEvents[1].isBanterReply, Is.True);

            IReadOnlyList<ChatMessageDto> history = repo.LoadChatHistory();
            int userCount = 0;
            int assistantCount = 0;
            for (int i = beforeHistoryCount; i < history.Count; i++)
            {
                if (string.Equals(history[i].role, "USER", StringComparison.OrdinalIgnoreCase)) userCount++;
                else if (string.Equals(history[i].role, "ASSISTANT", StringComparison.OrdinalIgnoreCase)) assistantCount++;
            }
            Assert.That(userCount, Is.EqualTo(1));
            Assert.That(assistantCount, Is.EqualTo(2));
            Assert.That(history[history.Count - 2].text, Does.StartWith("[Shiba Miyuki]: "));
            Assert.That(history[history.Count - 1].text, Does.StartWith("[Aria]: "));

            // When Slot 1 speaks (index 1), Slot 1 faces user (0, 0) while Slot 0 looks toward +X toward Slot 1
            Assert.That(groupChat.GetLastLookAtForSlot(1), Is.EqualTo(Vector2.zero));
            Assert.That(groupChat.GetLastLookAtForSlot(0).x, Is.GreaterThan(0.5f));

            groupChat.Tick(5.0f);
            Assert.That(groupChat.GetLastLookAtForSlot(0), Is.EqualTo(Vector2.zero));

            vm.Shutdown();
            groupChat.Dispose();
        }

        [Test]
        public void RosterAndGroupUi_BindsCleanly_OpensInBounds_AndUpdatesSquadState()
        {
            var camGo = new GameObject("TestCamRosterUi");
            _created.Add(camGo);
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var rosterSvc = new CharacterRosterService(repo, bus, clock, _tempDir);
            var groupChat = new GroupChatDirectorService(rosterSvc, repo, null, null, bus, clock);

            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService(rosterSvc);
            ctx.RegisterService(groupChat);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                ui.OpenRosterAndGroupModal();
                Assert.That(ui.View.RosterGroupModalRoot.activeSelf, Is.True);
                Assert.That(ui.View.StudioSquadPillButton, Is.Not.Null);
                Assert.That(ui.View.SettingsSquadButton, Is.Not.Null);
                Assert.That(ui.View.StudioSquadPillRect.anchoredPosition.x, Is.EqualTo(142f).Within(0.1f));
                Assert.That(ui.View.StudioSquadPillRect.sizeDelta, Is.EqualTo(new Vector2(96f, 30f)));

                ui.View.RosterGroupView.AddCloneButton.onClick.Invoke();
                Assert.That(rosterSvc.Characters.Count, Is.EqualTo(3));

                ui.View.RosterGroupView.SquadPlusButton.onClick.Invoke();
                Assert.That(rosterSvc.GroupConfig.squadCount, Is.EqualTo(3));
            }
            finally
            {
                ui.Shutdown();
                groupChat.Dispose();
                rosterSvc.Dispose();
            }
        }

        [Test]
        public void GroupDanceDirector_SharedRoomHangout_SetSlotChatState_AndStopCleanup_WorkCleanly()
        {
            var root = new GameObject("HangoutPrimaryRoot");
            _created.Add(root);
            var arm = new GameObject("Armature");
            arm.transform.SetParent(root.transform, false);
            Transform Make(string n, Transform p, Vector3 pos) { var g = new GameObject(n); g.transform.SetParent(p, false); g.transform.localPosition = pos; return g.transform; }
            Transform hips = Make("J_Bip_C_Hips", arm.transform, new Vector3(0, 0.9f, 0));
            Transform spine = Make("J_Bip_C_Spine", hips, new Vector3(0, 0.12f, 0));
            Transform chest = Make("J_Bip_C_Chest", spine, new Vector3(0, 0.14f, 0));
            Transform upper = Make("J_Bip_C_UpperChest", chest, new Vector3(0, 0.12f, 0));
            Transform neck = Make("J_Bip_C_Neck", upper, new Vector3(0, 0.10f, 0));
            Transform head = Make("J_Bip_C_Head", neck, new Vector3(0, 0.10f, 0));
            Transform lFoot = Make("J_Bip_L_Foot", hips, new Vector3(-0.1f, -0.8f, 0));
            Transform rFoot = Make("J_Bip_R_Foot", hips, new Vector3(0.1f, -0.8f, 0));

            var comp = new MiyukiAvatarPoseCompositor();
            comp.RebindHumanoidBoneReferences(root.transform, null, null, null);
            comp.CaptureRestPoses(root.transform, null, null);
            var exprCtrl = new MiyukiFacialExpressionController();
            var primaryCtx = new MiyukiAvatarContext
            {
                AvatarId = "miyuki_primary",
                IsPrimaryAvatar = true,
                AvatarRoot = root,
                PoseCompositor = comp,
                ExpressionController = exprCtrl
            };

            var dirGo = new GameObject("HangoutDir");
            _created.Add(dirGo);
            var director = dirGo.AddComponent<GroupDanceDirector>();
            director.ConfigureReferences(primaryCtx);

            var cfg = new GroupDanceConfig
            {
                SquadCount = 3,
                Formation = GroupFormationPreset.Triangle,
                Slots = new List<GroupDancerSlot>
                {
                    new GroupDancerSlot { AvatarId = "miyuki_primary", DisplayName = "Miyuki" },
                    new GroupDancerSlot { AvatarId = "aria_co", DisplayName = "Aria" },
                    new GroupDancerSlot { AvatarId = "sora_co", DisplayName = "Sora" }
                }
            };

            Assert.That(director.StartSharedRoomHangout(cfg), Is.True);
            Assert.That(director.IsSharedRoomHangoutActive, Is.True);
            Assert.That(director.IsGroupDanceActive, Is.False);
            Assert.That(director.ActiveDancerCount, Is.EqualTo(3));

            director.SetSlotChatState(0, "happy", "aa", 0.9f, Vector2.zero);
            director.SetSlotChatState(1, "happy", string.Empty, 0f, new Vector2(-0.72f, 0.04f));
            director.StepSharedRoomHangout(0.1f);

            // Happy expression keeps eyes open (weight <= 0.40) and backup actor applies LookAt target
            Assert.That(director.Slots[1].Actor.CurrentChatLookAt.x, Is.EqualTo(-0.72f).Within(0.01f));
            Assert.That(Quaternion.Angle(Quaternion.identity, head.localRotation), Is.LessThan(1.0f), "Speaker facing (0,0) keeps head near forward.");
            Transform backup1Head = director.Slots[1].Actor.PoseCompositor.HeadBone;
            Assert.That(Quaternion.Angle(Quaternion.identity, backup1Head.localRotation), Is.GreaterThan(5.0f), "Listener turns head toward speaker.");

            director.StopSharedRoomHangout();
            Assert.That(director.IsSharedRoomHangoutActive, Is.False);
            Assert.That(director.ActiveDancerCount, Is.EqualTo(0));
            Assert.That(lFoot != null && rFoot != null, Is.True);
        }
    }
}
