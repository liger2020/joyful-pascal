using System.Collections.Generic;
using JoyfulPascal.Companion;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    public class StudioSocraticDebateTests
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
        public void StudioBridge_SupportsHoloChalkBoard_PointingIK_DrawerShift_AndActivityAutoHide()
        {
            var root = new GameObject("TestStudioBridgeC1");
            _created.Add(root);

            var deskRoot = new GameObject("CozyStudyDeskRoot");
            deskRoot.transform.SetParent(root.transform, false);
            var monitorSub = new GameObject("HoloMonitor_Sub");
            monitorSub.transform.SetParent(deskRoot.transform, false);
            monitorSub.SetActive(true);

            var backdrop = root.AddComponent<MiyukiBackdropController>();
            backdrop.ConfigureCozyDeskReferences(deskRoot, null, null, null, null);
            var bridge = root.AddComponent<MiyukiUnityBridge>();
            bridge.BindContext(new MiyukiAvatarContext
            {
                AvatarRoot = root,
                BackdropController = backdrop
            });
            bridge.ResolveReferences();

            var renderData = new HoloChalkBoardRenderData
            {
                Topic = "Stylized Cel vs PBR",
                ProSpeakerName = "Miyuki",
                ConSpeakerName = "Prof. Aria",
                ProBullets = new[] { "SDF face shadows preserve crisp readability." },
                ConBullets = new[] { "Micro-weave roughness adds tactile cloth depth." },
                ActiveCitation = "[Built-In §LookDev]",
                HighlightSide = HoloChalkHighlightSide.Pro,
                HighlightBulletIndex = 0,
                StatusBadge = "ROUND 1/3",
                IsDuoLayout = false
            };

            Assert.That(bridge.SetHoloChalkBoardState(renderData), Is.True);
            Assert.That(bridge.IsHoloChalkBoardVisible, Is.True);
            Assert.That(monitorSub.activeSelf, Is.False, "HoloMonitor_Sub must hide during Seated Holo-Chalk Board.");

            HoloChalkBoardDiagnostics diag = bridge.GetHoloChalkBoardDiagnostics();
            Assert.That(diag.IsEffectivelyVisible, Is.True);
            Assert.That(diag.IsDuoLayout, Is.False);
            Assert.That(diag.TextureWidth, Is.EqualTo(1024));
            Assert.That(diag.TextureHeight, Is.EqualTo(640));
            Assert.That(diag.MaxEmissiveIntensity, Is.LessThan(1.06f));

            // Pointing at chalk board activates Point hand sign
            Assert.That(bridge.PointAtHoloChalk(HoloChalkHighlightSide.Pro, 0, holdSeconds: 2.5f, immediate: true), Is.True);
            Assert.That(bridge.ActivePresentedHandSign, Is.EqualTo(MiyukiHandSignKind.Point));

            // Drawer shift updates Seated X
            bridge.SetHoloChalkDrawerShift(true);
            Assert.That(bridge.GetHoloChalkBoardDiagnostics().IsDrawerShifted, Is.True);
            Assert.That(bridge.GetHoloChalkBoardDiagnostics().WorldPosition.x, Is.EqualTo(0.37f).Within(1e-3f));

            // Story suppression auto-hides board and restores HoloMonitor_Sub
            bridge.SetHoloChalkStorySuppressed(true);
            Assert.That(bridge.IsHoloChalkBoardVisible, Is.False);
            Assert.That(monitorSub.activeSelf, Is.True);

            bridge.SetHoloChalkStorySuppressed(false);
            Assert.That(bridge.IsHoloChalkBoardVisible, Is.True);
            Assert.That(monitorSub.activeSelf, Is.False);

            // Clear restores HoloMonitor_Sub and releases Point pose
            bridge.ClearHoloChalkBoard();
            Assert.That(bridge.IsHoloChalkBoardVisible, Is.False);
            Assert.That(monitorSub.activeSelf, Is.True);
        }
    }
}
