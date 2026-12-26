using System;
using System.IO;
using JoyfulPascal.Desktop.Desktop;
using NUnit.Framework;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class VrmModelValidatorTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiVrmValidatorTests_" + Guid.NewGuid().ToString("N"));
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

        private static byte[] BuildMinimalValidVrmGlbBytes()
        {
            byte[] jsonBytes = System.Text.Encoding.UTF8.GetBytes("{\"asset\":{\"version\":\"2.0\"}}");
            int paddedJsonLen = (jsonBytes.Length + 3) & ~3;
            int totalLen = 12 + 8 + paddedJsonLen;
            var glb = new byte[totalLen];
            glb[0] = (byte)'g'; glb[1] = (byte)'l'; glb[2] = (byte)'T'; glb[3] = (byte)'F';
            BitConverter.GetBytes(2u).CopyTo(glb, 4);
            BitConverter.GetBytes((uint)totalLen).CopyTo(glb, 8);
            BitConverter.GetBytes((uint)paddedJsonLen).CopyTo(glb, 12);
            glb[16] = (byte)'J'; glb[17] = (byte)'S'; glb[18] = (byte)'O'; glb[19] = (byte)'N';
            Buffer.BlockCopy(jsonBytes, 0, glb, 20, jsonBytes.Length);
            for (int i = jsonBytes.Length; i < paddedJsonLen; i++) glb[20 + i] = 0x20;
            return glb;
        }

        [Test]
        public void ValidateFile_AcceptsValidGltfMagicVrm()
        {
            string path = Path.Combine(_tempDir, "valid_avatar.vrm");
            byte[] data = BuildMinimalValidVrmGlbBytes();
            File.WriteAllBytes(path, data);

            VrmValidationResult result = VrmModelValidator.ValidateFile(path);

            Assert.That(result.IsValid, Is.True);
            Assert.That(result.ErrorMessage, Is.Empty);
        }

        [Test]
        public void ValidateFile_RejectsInvalidMagicHeader()
        {
            string path = Path.Combine(_tempDir, "bad_magic.vrm");
            File.WriteAllBytes(path, new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x00, 0x00 });

            VrmValidationResult result = VrmModelValidator.ValidateFile(path);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain("magic").IgnoreCase);
        }

        [Test]
        public void ValidateFile_RejectsTruncatedFileUnderFourBytes()
        {
            string path = Path.Combine(_tempDir, "tiny.vrm");
            File.WriteAllBytes(path, new byte[] { (byte)'g', (byte)'l', (byte)'T' });

            VrmValidationResult result = VrmModelValidator.ValidateFile(path);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain("small").IgnoreCase);
        }

        [Test]
        public void ValidateFile_RejectsNonVrmExtension()
        {
            string path = Path.Combine(_tempDir, "model.glb");
            File.WriteAllBytes(path, new byte[] { (byte)'g', (byte)'l', (byte)'T', (byte)'F', 2, 0, 0, 0 });

            VrmValidationResult result = VrmModelValidator.ValidateFile(path);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain(".vrm"));
        }

        [Test]
        public void ValidateFile_RejectsMissingFileAndEmptyPath()
        {
            Assert.That(VrmModelValidator.ValidateFile(null).IsValid, Is.False);
            Assert.That(VrmModelValidator.ValidateFile("   ").IsValid, Is.False);
            Assert.That(VrmModelValidator.ValidateFile(Path.Combine(_tempDir, "missing.vrm")).IsValid, Is.False);
        }

        [Test]
        public void ValidateSize_RejectsFilesOver100Mb()
        {
            VrmValidationResult ok = VrmModelValidator.ValidateSize(VrmModelValidator.MaxVrmFileSizeBytes);
            VrmValidationResult tooBig = VrmModelValidator.ValidateSize(VrmModelValidator.MaxVrmFileSizeBytes + 1L);

            Assert.That(ok.IsValid, Is.True);
            Assert.That(tooBig.IsValid, Is.False);
        }
    }
}
