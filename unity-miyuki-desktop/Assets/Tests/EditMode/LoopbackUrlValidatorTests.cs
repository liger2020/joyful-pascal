using System;
using JoyfulPascal.Desktop.AI;
using NUnit.Framework;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class LoopbackUrlValidatorTests
    {
        [TestCase("http://127.0.0.1:1234")]
        [TestCase("http://127.0.0.1:1234/v1/models")]
        [TestCase("http://localhost:8080/v1/chat/completions")]
        [TestCase("http://LOCALHOST:1234")]
        [TestCase("http://[::1]:1234/v1/models")]
        [TestCase("http://localhost")]
        [TestCase("http://127.0.0.1:1")]
        [TestCase("http://127.0.0.1:65535")]
        [TestCase("  http://127.0.0.1:5002/v1/audio/speech  ")]
        public void TryValidate_AcceptsValidLoopbackHttpUrls(string url)
        {
            bool valid = LoopbackUrlValidator.TryValidate(url, out Uri uri, out string error);

            Assert.That(valid, Is.True, $"Expected valid URL '{url}', got error: {error}");
            Assert.That(uri, Is.Not.Null);
            Assert.That(uri.Scheme, Is.EqualTo(Uri.UriSchemeHttp));
            Assert.That(uri.IsLoopback, Is.True);
            Assert.That(LoopbackUrlValidator.IsValidLoopbackUrl(url), Is.True);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("https://127.0.0.1:1234")]
        [TestCase("https://localhost:1234/v1/models")]
        [TestCase("file:///C:/Windows/System32/drivers/etc/hosts")]
        [TestCase("ftp://127.0.0.1:21")]
        [TestCase("javascript://127.0.0.1/%0aalert(1)")]
        [TestCase("http://user:pass@127.0.0.1:1234")]
        [TestCase("http://127.0.0.1@evil.com:1234")]
        [TestCase("http://localhost@evil.com")]
        [TestCase("http://127.0.0.1:1234#fragment")]
        [TestCase("http://127.0.0.1:1234#@evil.com")]
        [TestCase("http://127.0.0.1.evil.com:1234")]
        [TestCase("http://localhost.evil.com:1234")]
        [TestCase("http://169.254.169.254/latest/meta-data")]
        [TestCase("http://0.0.0.0:1234")]
        [TestCase("http://192.168.1.50:1234")]
        [TestCase("http://2130706433:1234")]
        [TestCase("http://0177.0.0.1:1234")]
        [TestCase("http://0x7f000001:1234")]
        [TestCase("http://127.1:1234")]
        [TestCase("http://127.0.1:1234")]
        [TestCase("http://127.0.0.2:1234")]
        [TestCase("http://[::ffff:127.0.0.1]:1234")]
        [TestCase("http://[0:0:0:0:0:0:0:1]:1234")]
        [TestCase("http://localhost.:1234")]
        [TestCase("http://127.0.0.1:0")]
        [TestCase("http://127.0.0.1:65536")]
        [TestCase("http://127.0.0.1:70000")]
        [TestCase("http://127.0.0.1:")]
        [TestCase("http://127.0.0.1:abc")]
        [TestCase("http://127.0.0.1:080")]
        [TestCase("http://127.0.0.1\\@evil.com")]
        [TestCase("http://127.0.0.1:1234\nHost: evil.com")]
        [TestCase("127.0.0.1:1234")]
        public void TryValidate_RejectsNonHttpAndSsrfBypassUrls(string url)
        {
            bool valid = LoopbackUrlValidator.TryValidate(url, out Uri uri, out string error);

            Assert.That(valid, Is.False, $"Expected rejection for URL '{url}'");
            Assert.That(uri, Is.Null);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Assert.That(LoopbackUrlValidator.IsValidLoopbackUrl(url), Is.False);
        }

        [Test]
        public void BuildEndpointUri_CombinesValidBaseAndRelativePathSafely()
        {
            Uri models = LoopbackUrlValidator.BuildEndpointUri("http://127.0.0.1:1234/", "/v1/models");
            Uri chat = LoopbackUrlValidator.BuildEndpointUri("http://localhost:1234", "v1/chat/completions");
            Uri ipv6 = LoopbackUrlValidator.BuildEndpointUri("http://[::1]:1234", "/v1/models");

            Assert.That(models.AbsoluteUri, Is.EqualTo("http://127.0.0.1:1234/v1/models"));
            Assert.That(chat.AbsoluteUri, Is.EqualTo("http://localhost:1234/v1/chat/completions"));
            Assert.That(ipv6.AbsoluteUri, Is.EqualTo("http://[::1]:1234/v1/models"));
        }

        [Test]
        public void BuildEndpointUri_ThrowsOnInvalidBaseOrBypassRelativePath()
        {
            Assert.Throws<ArgumentException>(() =>
                LoopbackUrlValidator.BuildEndpointUri("https://127.0.0.1:1234", "/v1/models"));

            Assert.Throws<ArgumentException>(() =>
                LoopbackUrlValidator.BuildEndpointUri("http://127.0.0.1:1234", "//evil.com/v1/models"));

            Assert.Throws<ArgumentException>(() =>
                LoopbackUrlValidator.BuildEndpointUri("http://127.0.0.1:1234", "http://evil.com/v1/models"));

            Assert.Throws<ArgumentException>(() =>
                LoopbackUrlValidator.BuildEndpointUri("http://127.0.0.1:1234", "/v1/models#frag"));
        }
    }
}
