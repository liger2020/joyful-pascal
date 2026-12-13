using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioArchitectureHardeningTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        [Test]
        public void MiyukiAvatarContext_TwoIndependentAvatars_IsolateControllersAndGuardGlobals()
        {
            var rootA = new GameObject("StudioAvatarA");
            _created.Add(rootA);
            var bridgeA = rootA.AddComponent<MiyukiUnityBridge>();
            var wardrobeA = rootA.AddComponent<MiyukiWardrobeController>();
            var activityA = rootA.AddComponent<MiyukiActivityController>();
            var danceA = rootA.AddComponent<MiyukiDanceController>();
            var ikA = rootA.AddComponent<MiyukiIkController>();

            var rootB = new GameObject("StudioAvatarB");
            _created.Add(rootB);
            var bridgeB = rootB.AddComponent<MiyukiUnityBridge>();
            var wardrobeB = rootB.AddComponent<MiyukiWardrobeController>();
            var activityB = rootB.AddComponent<MiyukiActivityController>();
            var danceB = rootB.AddComponent<MiyukiDanceController>();
            var ikB = rootB.AddComponent<MiyukiIkController>();

            var ctxA = new MiyukiAvatarContext
            {
                AvatarId = "StudioAvatarA",
                IsPrimaryAvatar = true,
                AvatarRoot = rootA
            };
            var ctxB = new MiyukiAvatarContext
            {
                AvatarId = "StudioAvatarB",
                IsPrimaryAvatar = false,
                AvatarRoot = rootB
            };

            bridgeA.BindContext(ctxA);
            bridgeB.BindContext(ctxB);

            Assert.That(ctxA.PoseCompositor, Is.Not.Null);
            Assert.That(ctxB.PoseCompositor, Is.Not.Null);
            Assert.That(ctxA.PoseCompositor, Is.Not.SameAs(ctxB.PoseCompositor));
            Assert.That(ctxA.ExpressionController, Is.Not.Null);
            Assert.That(ctxB.ExpressionController, Is.Not.Null);
            Assert.That(ctxA.ExpressionController, Is.Not.SameAs(ctxB.ExpressionController));
            Assert.That(ctxA.WardrobeController, Is.SameAs(wardrobeA));
            Assert.That(ctxB.WardrobeController, Is.SameAs(wardrobeB));
            Assert.That(ctxA.WardrobeController, Is.Not.SameAs(ctxB.WardrobeController));
            Assert.That(ctxA.ActivityController, Is.SameAs(activityA));
            Assert.That(ctxB.ActivityController, Is.SameAs(activityB));
            Assert.That(ctxA.ActivityController, Is.Not.SameAs(ctxB.ActivityController));
            Assert.That(ctxA.DanceController, Is.SameAs(danceA));
            Assert.That(ctxB.DanceController, Is.SameAs(danceB));
            Assert.That(ctxA.DanceController, Is.Not.SameAs(ctxB.DanceController));
            Assert.That(ctxA.IkController, Is.SameAs(ikA));
            Assert.That(ctxB.IkController, Is.SameAs(ikB));

            // Mutate Avatar A state and verify Avatar B context & state remain untouched
            bridgeA.SetExpression("happy");
            bridgeA.SetSpeaking(true);
            ctxA.WardrobeController.SetOutfit(MiyukiOutfitId.CozyKnit, playShimmerFx: false);
            ctxA.ActivityController.SetActivity(MiyukiActivityState.WorkingFocus);
            bridgeA.SetRoomRealismBlend(0.55f);

            Assert.That(ctxB.IsPrimaryAvatar, Is.False);
            Assert.That(ctxB.AvatarRoot, Is.SameAs(rootB));
            Assert.That(bridgeB.CurrentEmotion, Is.EqualTo("neutral"));
            Assert.That(bridgeB.IsSpeaking, Is.False);
            Assert.That(ctxB.WardrobeController.CurrentOutfit, Is.EqualTo(MiyukiOutfitId.HonorUniform));
            Assert.That(ctxB.ActivityController.CurrentActivity, Is.EqualTo(MiyukiActivityState.SeatedIdle));
            Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0.55f).Within(1e-4f));

            // Secondary avatar must NOT overwrite global shader / outline suppression state
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            bridgeB.SetRoomRealismBlend(0.95f);
            bridgeB.SetAvatarRenderStyle("SemiRealisticPBR");
            Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0.55f).Within(1e-4f));
            Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
        }

        [Test]
        public void SharedCoreRuntime_ZeroSceneFindCallsInsideUpdateOrLateUpdate()
        {
            string runtimeDir = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "packages-shared", "com.joyfulpascal.miyuki.core", "Runtime"));
            Assert.That(Directory.Exists(runtimeDir), Is.True, $"Missing core Runtime dir: {runtimeDir}");

            string[] csFiles = Directory.GetFiles(runtimeDir, "*.cs", SearchOption.AllDirectories);
            Assert.That(csFiles.Length, Is.GreaterThan(0));

            var methodRegex = new Regex(@"\b(?:private|protected|public|internal)?\s*void\s+(Update|LateUpdate)\s*\(\s*\)\s*\{", RegexOptions.Compiled);
            foreach (string file in csFiles)
            {
                string text = File.ReadAllText(file);
                MatchCollection matches = methodRegex.Matches(text);
                foreach (Match match in matches)
                {
                    int openBrace = text.IndexOf('{', match.Index);
                    Assert.That(openBrace, Is.GreaterThanOrEqualTo(0));
                    int depth = 0;
                    int closeBrace = openBrace;
                    for (int pos = openBrace; pos < text.Length; pos++)
                    {
                        if (text[pos] == '{') depth++;
                        else if (text[pos] == '}')
                        {
                            depth--;
                            if (depth == 0)
                            {
                                closeBrace = pos;
                                break;
                            }
                        }
                    }

                    string body = text.Substring(openBrace, closeBrace - openBrace + 1);
                    Assert.That(body, Does.Not.Contain("FindAnyObjectByType"), $"Forbidden FindAnyObjectByType inside {match.Groups[1].Value} of {file}");
                    Assert.That(body, Does.Not.Contain("FindObjectsByType"), $"Forbidden FindObjectsByType inside {match.Groups[1].Value} of {file}");
                    Assert.That(body, Does.Not.Contain("GameObject.Find"), $"Forbidden GameObject.Find inside {match.Groups[1].Value} of {file}");
                }
            }
        }
    }
}
