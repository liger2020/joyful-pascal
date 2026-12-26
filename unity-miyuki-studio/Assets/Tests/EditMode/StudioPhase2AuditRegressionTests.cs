using System;
using System.IO;
using System.Text;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Studio.Tests.EditMode
{
    /// <summary>
    /// Studio EditMode regression checks for shared core security fixes (F-03 VRMA/GLB &amp; F-04 Sidecar Ingest).
    /// </summary>
    [TestFixture]
    public sealed class StudioPhase2AuditRegressionTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiStudioP2Reg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (Exception) { /* Best-effort cleanup */ }
            }
        }

        private static byte[] BuildGlb(string jsonText)
        {
            byte[] jsonBytes = Encoding.UTF8.GetBytes(jsonText);
            int paddedLen = (jsonBytes.Length + 3) & ~3;
            int totalLen = 12 + 8 + paddedLen;
            var glb = new byte[totalLen];
            glb[0] = (byte)'g'; glb[1] = (byte)'l'; glb[2] = (byte)'T'; glb[3] = (byte)'F';
            BitConverter.GetBytes(2u).CopyTo(glb, 4);
            BitConverter.GetBytes((uint)totalLen).CopyTo(glb, 8);
            BitConverter.GetBytes((uint)paddedLen).CopyTo(glb, 12);
            glb[16] = (byte)'J'; glb[17] = (byte)'S'; glb[18] = (byte)'O'; glb[19] = (byte)'N';
            Buffer.BlockCopy(jsonBytes, 0, glb, 20, jsonBytes.Length);
            for (int i = jsonBytes.Length; i < paddedLen; i++) glb[20 + i] = 0x20;
            return glb;
        }

        [Test]
        public void SharedCore_F03_VrmaAndModularGlbValidator_RejectExternalUris()
        {
            string badVrma = Path.Combine(_tempDir, "ext_uri.vrma");
            File.WriteAllBytes(badVrma, BuildGlb("{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"uri\":\"../secret.bin\"}]}"));

            Assert.Throws<InvalidDataException>(() => VrmaMotionLoader.LoadAsync(badVrma).GetAwaiter().GetResult());
            Assert.That(ModularGlbValidator.ValidateBytes(File.ReadAllBytes(badVrma), 64 * 1024 * 1024, "VRMA").IsValid, Is.False);
            Assert.That(
                ModularGlbValidator.ValidateBytes(BuildGlb("{\"asset\":{\"version\":\"2.0\"},\"images\":[{\"uri\":\" data:image/png;base64,AA==\"}]}"), 1024 * 1024, "GLB").IsValid,
                Is.False,
                "Leading whitespace before data: URI must be rejected.");
            byte[] badUtf8 = BuildGlb("{\"asset\":{\"version\":\"2.0\"}}");
            badUtf8[21] = 0xFE;
            Assert.That(ModularGlbValidator.ValidateBytes(badUtf8, 1024 * 1024, "GLB").IsValid, Is.False,
                "Malformed UTF-8 bytes in GLB JSON chunk must be rejected.");
        }

        [Test]
        public void SharedCore_F04_SidecarIngest_EnforcesAllowlistAndPreDecodeImageDimensionCaps()
        {
            string srcDir = Path.Combine(_tempDir, "src");
            string scDir = Path.Combine(srcDir, StudioUrpSidecarIngestUtility.DefaultSidecarSubdirName);
            Directory.CreateDirectory(scDir);
            string srcVrm = Path.Combine(srcDir, "char.vrm");
            File.WriteAllBytes(srcVrm, BuildGlb("{\"asset\":{\"version\":\"2.0\"}}"));
            File.WriteAllText(Path.Combine(srcDir, StudioUrpSidecarIngestUtility.ManifestFileName), "{\"schema\":\"v2\"}");
            File.WriteAllText(Path.Combine(scDir, "allowed.json"), "{}");
            File.WriteAllText(Path.Combine(scDir, "blocked.bat"), "echo bad");

            string dstDir = Path.Combine(_tempDir, "dst");
            Assert.That(StudioUrpSidecarIngestUtility.CopySidecarAlongsideVrm(srcVrm, Path.Combine(dstDir, "char.vrm")), Is.True);
            Assert.That(File.Exists(Path.Combine(dstDir, StudioUrpSidecarIngestUtility.DefaultSidecarSubdirName, "allowed.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(dstDir, StudioUrpSidecarIngestUtility.DefaultSidecarSubdirName, "blocked.bat")), Is.False);

            // Reject 8192x8192 PNG header pre-decode
            var png = new byte[33];
            png[0] = 0x89; png[1] = 0x50; png[2] = 0x4E; png[3] = 0x47;
            png[4] = 0x0D; png[5] = 0x0A; png[6] = 0x1A; png[7] = 0x0A;
            png[11] = 13;
            png[12] = (byte)'I'; png[13] = (byte)'H'; png[14] = (byte)'D'; png[15] = (byte)'R';
            png[18] = 0x20; png[22] = 0x20; // 8192 x 8192
            string bombPath = Path.Combine(_tempDir, "bomb.png");
            File.WriteAllBytes(bombPath, png);
            Assert.That(StudioUrpSidecarIngestUtility.LoadLinearSidecarTexture(bombPath, "bomb"), Is.Null);

            // Reject invalid PNG IHDR chunk length (!= 13)
            png[11] = 12;
            Assert.That(StudioUrpSidecarIngestUtility.TryReadImageHeaderDimensions(png, out _, out _), Is.False);
        }
    }
}
