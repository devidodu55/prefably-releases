using System.IO;
using NUnit.Framework;

namespace Prefably.Tests
{
    /// <summary>Discovery of the desktop app's server (Document 4, ELE-02).</summary>
    public class BackendDiscoveryTests
    {
        private static bool Alive(int pid) => true;
        private static bool Dead(int pid) => false;

        [Test]
        public void LoopbackAddressOfRunningProcess_IsAccepted()
        {
            Assert.AreEqual("http://127.0.0.1:52341", BackendDiscovery.Validate("http://127.0.0.1:52341", 1234, Alive));
        }

        [Test]
        public void StaleFile_IsIgnored()
        {
            Assert.IsNull(BackendDiscovery.Validate("http://127.0.0.1:52341", 1234, Dead));
            Assert.IsNull(BackendDiscovery.Validate("http://127.0.0.1:52341", 0, Alive));
        }

        [Test]
        public void NonLoopbackAddress_NeverReceivesTheToken()
        {
            Assert.IsNull(BackendDiscovery.Validate("http://evil.example.com:80", 1234, Alive));
            Assert.IsNull(BackendDiscovery.Validate("https://127.0.0.1.evil.com:443", 1234, Alive));
            Assert.IsNull(BackendDiscovery.Validate("http://192.168.1.10:52341", 1234, Alive));
            Assert.IsNull(BackendDiscovery.Validate("http://127.0.0.1:80", 1234, Alive), "privileged port");
            Assert.IsNull(BackendDiscovery.Validate("http://127.0.0.1:52341/path", 1234, Alive));
        }

        [Test]
        public void FileIsParsed_AndBrokenFileIgnored()
        {
            string path = Path.Combine(Path.GetTempPath(), "ash-discovery-" + System.Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, "{\"url\":\"http://127.0.0.1:41000\",\"pid\":42,\"startedAt\":\"2026-10-19T00:00:00Z\"}");
                Assert.AreEqual("http://127.0.0.1:41000", BackendDiscovery.Read(path, Alive));
                File.WriteAllText(path, "{not json");
                Assert.IsNull(BackendDiscovery.Read(path, Alive));
                Assert.IsNull(BackendDiscovery.Read(path + ".missing", Alive));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void OfficialRemoteAddress_IsAccepted_WithoutPid()
        {
            Assert.AreEqual("https://app.prefably.app", InstallationTokenProvider.DefaultBackendUrl);
            Assert.AreEqual("https://app.prefably.app", BackendDiscovery.Validate("https://app.prefably.app", 0, Dead, true));
            Assert.IsNull(BackendDiscovery.Validate("https://app.prefably.app", 1234, Alive), "only with remote: true");
        }

        [Test]
        public void AnyOtherRemoteAddress_NeverReceivesTheToken()
        {
            string[] refused =
            {
                "http://app.prefably.app", "https://app.prefably.app.evil.com", "https://app.prefably.app:8443",
                "https://app.prefably.app:443", "https://app.prefably.app/", "https://app.prefably.app/path",
                "https://app.prefably.app?x=1", "https://app.prefably.app@evil.com", "https://user@app.prefably.app",
                "https://APP.prefably.app", " https://app.prefably.app", "https://prefably.app", "https://evil.example.com",
                "http://192.168.1.10", "http://127.0.0.1:52341", "",
            };
            foreach (string url in refused) Assert.IsNull(BackendDiscovery.Validate(url, 0, Alive, true), url);
        }

        [Test]
        public void DesktopAppFile_OfTheHostedServer_IsParsed()
        {
            string path = Path.Combine(Path.GetTempPath(), "ash-discovery-" + System.Guid.NewGuid().ToString("N") + ".json");
            try
            {
                // Exactly what desktop/main.js (launchRemote) writes: no pid.
                File.WriteAllText(path, "{\"url\":\"https://app.prefably.app\",\"remote\":true,\"app\":\"Prefably\"}");
                Assert.AreEqual("https://app.prefably.app", BackendDiscovery.Read(path, Dead));
                File.WriteAllText(path, "{\"url\":\"https://evil.example.com\",\"remote\":true}");
                Assert.IsNull(BackendDiscovery.Read(path, Alive));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void ServerAddress_Order()
        {
            const string official = "https://app.prefably.app", local = "http://127.0.0.1:41000", dev = "http://localhost:3000";
            // New installation: the hosted server, with or without the desktop app.
            Assert.AreEqual(official, InstallationTokenProvider.ResolveBackendUrl(null, false, null, () => false));
            Assert.AreEqual(official, InstallationTokenProvider.ResolveBackendUrl(null, false, official, () => false));
            // A detected local server wins over the default; an address typed by the user wins over everything.
            Assert.AreEqual(local, InstallationTokenProvider.ResolveBackendUrl(null, false, local, () => false));
            Assert.AreEqual(dev, InstallationTokenProvider.ResolveBackendUrl(dev, true, local, () => false));
            Assert.AreEqual(dev, InstallationTokenProvider.ResolveBackendUrl(dev, true, official, () => false));
            Assert.AreEqual("https://hub.example.com", InstallationTokenProvider.ResolveBackendUrl("https://hub.example.com", false, local, () => true));
            // The token of a local server is never sent to the hosted one.
            Assert.AreEqual(dev, InstallationTokenProvider.ResolveBackendUrl(dev, false, official, () => true));
            Assert.AreEqual(official, InstallationTokenProvider.ResolveBackendUrl(dev, false, official, () => false));
            Assert.AreEqual(local, InstallationTokenProvider.ResolveBackendUrl(dev, false, local, () => true));
        }

        [Test]
        public void LoopbackDetection()
        {
            Assert.IsTrue(BackendDiscovery.IsLoopback("http://localhost:3000"));
            Assert.IsTrue(BackendDiscovery.IsLoopback("http://127.0.0.1:41000"));
            Assert.IsFalse(BackendDiscovery.IsLoopback("https://hub.example.com"));
        }
    }
}
