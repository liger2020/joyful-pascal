using System;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class BackdropPresetTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiBackdropEditTests_" + Guid.NewGuid().ToString("N"));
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
        public void CompanionSettingsDto_BackdropPreset_DefaultsClonesAndPersists()
        {
            var dto = new CompanionSettingsDto();
            Assert.That(dto.backdropPreset, Is.EqualTo("Cozy Study Desk"));

            dto.backdropPreset = "Studio Stage";
            CompanionSettingsDto cloned = dto.Clone();
            Assert.That(cloned.backdropPreset, Is.EqualTo("Studio Stage"));

            var repo = new DesktopStateRepository(_tempDir, eventBus: new CompanionEventBus());
            repo.SaveCompanionSettings(dto);
            CompanionSettingsDto loaded = repo.LoadCompanionSettings();
            Assert.That(loaded.backdropPreset, Is.EqualTo("Studio Stage"));
        }

        [Test]
        public void DesktopUi_BackdropPresetButtons_SwitchBridgePresetAndPersist()
        {
            var camGo = new GameObject("TestBackdropUiCam");
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var bridgeHost = new GameObject("BridgeHost");
            var backdropGo = new GameObject("MiyukiStudioRoom");
            var cozyRoot = new GameObject("CozyStudyDeskRoot");
            var roomRoot = new GameObject("AnimeRoomRoot");
            var stageRoot = new GameObject("StudioStageRoot");
            cozyRoot.transform.SetParent(backdropGo.transform);
            roomRoot.transform.SetParent(backdropGo.transform);
            stageRoot.transform.SetParent(backdropGo.transform);

            var ctrl = backdropGo.AddComponent<MiyukiBackdropController>();
            ctrl.ConfigureCozyDeskReferences(cozyRoot, null, null, null, null);
            ctrl.ConfigureReferences(roomRoot, null, null, null, null, null, null, null, stageRoot, null, null, null, cam);

            var bridge = bridgeHost.AddComponent<MiyukiUnityBridge>();
            var so = new SerializedObject(bridge);
            so.FindProperty("backdropController").objectReferenceValue = ctrl;
            so.FindProperty("studioBackdrop").objectReferenceValue = backdropGo;
            so.FindProperty("mainCamera").objectReferenceValue = cam;
            so.ApplyModifiedPropertiesWithoutUndo();

            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, eventBus: bus);
            var context = new CompanionContext(new SystemClock(), bus, bridge);
            context.RegisterService<ICompanionStorage>(repo);

            var ui = new DesktopCompanionUi();
            try
            {
                ui.Initialize(context);
                ui.OpenSettingsDrawer(0);

                Assert.That(ui.View.BackdropPresetButtons.ContainsKey("Cozy Study Desk"), Is.True);
                Assert.That(ui.View.BackdropPresetButtons.ContainsKey("Anime Room"), Is.True);
                Assert.That(ui.View.BackdropPresetButtons.ContainsKey("Studio Stage"), Is.True);

                ui.View.BackdropPresetButtons["Studio Stage"].onClick.Invoke();
                Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Studio Stage"));
                Assert.That(stageRoot.activeSelf, Is.True);
                Assert.That(roomRoot.activeSelf, Is.False);
                Assert.That(cozyRoot.activeSelf, Is.False);
                Assert.That(repo.LoadCompanionSettings().backdropPreset, Is.EqualTo("Studio Stage"));

                ui.View.BackdropPresetButtons["Anime Room"].onClick.Invoke();
                Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Anime Room"));
                Assert.That(roomRoot.activeSelf, Is.True);
                Assert.That(stageRoot.activeSelf, Is.False);
                Assert.That(cozyRoot.activeSelf, Is.False);
                Assert.That(repo.LoadCompanionSettings().backdropPreset, Is.EqualTo("Anime Room"));

                ui.View.BackdropPresetButtons["Cozy Study Desk"].onClick.Invoke();
                Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Cozy Study Desk"));
                Assert.That(cozyRoot.activeSelf, Is.True);
                Assert.That(roomRoot.activeSelf, Is.False);
                Assert.That(stageRoot.activeSelf, Is.False);
                Assert.That(repo.LoadCompanionSettings().backdropPreset, Is.EqualTo("Cozy Study Desk"));
            }
            finally
            {
                ui.Shutdown();
                UnityEngine.Object.DestroyImmediate(bridgeHost);
                UnityEngine.Object.DestroyImmediate(backdropGo);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void DesktopUrpSetup_HasCalibratedNonBlownOutDefaults_AndNoDoF()
        {
            var go = new GameObject("TestDesktopUrp");
            try
            {
                var urp = go.AddComponent<MiyukiUrpSetup>();
                Assert.That(urp.dofMode, Is.EqualTo(DepthOfFieldMode.Off));
                Assert.That(urp.bloomThreshold, Is.GreaterThanOrEqualTo(1.05f));
                Assert.That(urp.bloomIntensity, Is.LessThanOrEqualTo(0.30f));
                Assert.That(urp.keyIntensity, Is.LessThanOrEqualTo(1.0f));
                Assert.That(urp.ambientSkyIntensity, Is.LessThanOrEqualTo(0.70f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
