using System.IO;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Studio.Tests.EditMode
{
    /// <summary>
    /// Studio EditMode parity verification for Round 4 (#19 / C8):
    /// ensures Studio's shared backdrop presets and desk wall-art slots support all 4
    /// Anniversary Episode stages while preserving all 11 Studio URP Baseline* constants.
    /// </summary>
    public sealed class StudioScrapbookTests
    {
        [Test]
        public void StudioBackdrop_NormalizesAllAnniversaryStages_AndPreserves11UrpBaselines()
        {
            Assert.That(MiyukiBackdropController.NormalizePresetName("Cozy Study Desk"), Is.EqualTo("Cozy Study Desk"));
            Assert.That(MiyukiBackdropController.NormalizePresetName("Night Balcony"), Is.EqualTo("Night Balcony"));
            Assert.That(MiyukiBackdropController.NormalizePresetName("Modern Loft"), Is.EqualTo("Modern Loft"));
            Assert.That(MiyukiBackdropController.NormalizePresetName("Cafe Window"), Is.EqualTo("Cafe Window"));
            Assert.That(DeskSlotHelper.ToWallArtPresetId(DeskWallArtPreset.PhotoDiaryMemory), Is.EqualTo("PhotoDiaryMemory"));

            string urpPath = Path.Combine(Application.dataPath, "Scripts", "MiyukiUrpSetup.cs");
            string src = File.ReadAllText(urpPath);
            string[] baselines =
            {
                "BaselineTonemappingMode",
                "BaselineBloomThreshold",
                "BaselineBloomIntensity",
                "BaselineBloomScatter",
                "BaselineVignetteIntensity",
                "BaselineDofMode",
                "BaselineDofGaussianStart",
                "BaselineDofGaussianEnd",
                "BaselineKeyIntensity",
                "BaselineFillIntensity",
                "BaselineRimIntensity"
            };
            for (int i = 0; i < baselines.Length; i++)
            {
                Assert.That(src, Does.Contain(baselines[i]), $"Missing Studio Baseline constant: {baselines[i]}");
            }
        }
    }
}
