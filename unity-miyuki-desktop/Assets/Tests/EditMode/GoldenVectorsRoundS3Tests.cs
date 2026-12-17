using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class GoldenVectorsRoundS3Tests
    {
        private static string ResolveGoldenDir()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            return Path.Combine(repoRoot, "tests", "golden");
        }

        [Test]
        public void TestSharedGoldenVectors_SplatPlyPdfAndLanMergeMatchManifest()
        {
            string goldenDir = ResolveGoldenDir();
            Assert.That(Directory.Exists(goldenDir), Is.True, $"Missing shared golden directory: {goldenDir}");

            string manifestJson = File.ReadAllText(Path.Combine(goldenDir, "golden_manifest.json"));
            Assert.That(MiniJson.TryDeserialize(manifestJson, out object manifestObj, out _), Is.True);
            var manifest = (Dictionary<string, object>)manifestObj;

            // 1. Shared .splat fixture
            var splatSpec = (Dictionary<string, object>)manifest["splat"];
            int expectedSplatCount = Convert.ToInt32(splatSpec["expectedCount"]);
            string splatPath = Path.Combine(goldenDir, (string)splatSpec["file"]);
            Assert.That(GaussianSplatParser.TryLoadFromFile(splatPath, out GaussianSplatAsset splatAsset, out string splatErr), Is.True, splatErr);
            Assert.That(splatAsset.Splats.Length, Is.EqualTo(expectedSplatCount));

            // 2. Shared .ply fixture (includes comment-injected "end_header" trap)
            var plySpec = (Dictionary<string, object>)manifest["ply"];
            int expectedPlyCount = Convert.ToInt32(plySpec["expectedCount"]);
            string plyPath = Path.Combine(goldenDir, (string)plySpec["file"]);
            Assert.That(GaussianSplatParser.TryLoadFromFile(plyPath, out GaussianSplatAsset plyAsset, out string plyErr), Is.True, plyErr);
            Assert.That(plyAsset.Splats.Length, Is.EqualTo(expectedPlyCount));

            // 3. Shared .pdf fixture (uncompressed + FlateDecode streams)
            var pdfSpec = (Dictionary<string, object>)manifest["pdf"];
            string pdfPath = Path.Combine(goldenDir, (string)pdfSpec["file"]);
            Assert.That(ManagedPdfTextExtractor.TryExtractText(pdfPath, out string extractedPdf, out string pdfErr), Is.True, pdfErr);
            var expectedSubstrings = (List<object>)pdfSpec["expectedSubstrings"];
            for (int i = 0; i < expectedSubstrings.Count; i++)
            {
                string sub = (string)expectedSubstrings[i];
                Assert.That(extractedPdf, Does.Contain(sub), $"Missing expected PDF substring '{sub}'");
            }

            // 4. Shared LAN merge fixture
            var lanSpec = (Dictionary<string, object>)manifest["lanMerge"];
            string lanJson = File.ReadAllText(Path.Combine(goldenDir, (string)lanSpec["file"]));
            Assert.That(MiniJson.TryDeserialize(lanJson, out object lanObj, out _), Is.True);
            var lanDict = (Dictionary<string, object>)lanObj;

            string localJson = MiniJson.Serialize(lanDict["local"]);
            string remoteJson = MiniJson.Serialize(lanDict["remote"]);
            Assert.That(CompanionBackupSerializer.TryImportJson(localJson, out CompanionBackupBundleDto localDto, out string localErr), Is.True, localErr);
            Assert.That(CompanionBackupSerializer.TryImportJson(remoteJson, out CompanionBackupBundleDto remoteDto, out string remoteErr), Is.True, remoteErr);

            CompanionBackupBundleDto merged = LanSyncMergeEngine.MergeBundles(localDto, remoteDto, out LanSyncMergeReport report);
            var expected = (Dictionary<string, object>)lanDict["expected"];

            Assert.That(report.AdoptedRemoteSettings, Is.EqualTo((bool)expected["adoptedRemoteSettings"]));
            Assert.That(merged.exportedAtMs, Is.EqualTo(Convert.ToInt64(expected["exportedAtMs"])));
            Assert.That(merged.settings.weatherPreset, Is.EqualTo((string)expected["weatherPreset"]));
            // Desktop model source must NEVER be clobbered by mobile model name during sync
            Assert.That(merged.settings.activeModelSource, Is.EqualTo("shiba_miyuki.vrm"));
            Assert.That(merged.memoryBlocks.Count, Is.EqualTo(Convert.ToInt32(expected["memoryBlockCount"])));
            Assert.That(merged.pinnedMemories.Count, Is.EqualTo(Convert.ToInt32(expected["pinnedCount"])));

            var expectedChatIds = (List<object>)expected["chatIdsOrdered"];
            Assert.That(merged.chatHistory.Count, Is.EqualTo(expectedChatIds.Count));
            for (int i = 0; i < expectedChatIds.Count; i++)
            {
                Assert.That(merged.chatHistory[i].id, Is.EqualTo((string)expectedChatIds[i]));
            }

            var expectedFocus = (Dictionary<string, object>)expected["focusByDate"];
            var actualFocus = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (DailyFocusBucketDto b in merged.desktopSettings.dailyFocusHistory)
            {
                actualFocus[b.dateIso] = b.focusMinutes;
            }
            Assert.That(actualFocus.Count, Is.EqualTo(expectedFocus.Count));
            foreach (var kvp in expectedFocus)
            {
                Assert.That(actualFocus[kvp.Key], Is.EqualTo(Convert.ToInt32(kvp.Value)));
            }
        }
    }
}
