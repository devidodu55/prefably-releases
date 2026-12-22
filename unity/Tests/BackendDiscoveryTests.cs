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
        public void LoopbackDetection()
        {
            Assert.IsTrue(BackendDiscovery.IsLoopback("http://localhost:3000"));
            Assert.IsTrue(BackendDiscovery.IsLoopback("http://127.0.0.1:41000"));
            Assert.IsFalse(BackendDiscovery.IsLoopback("https://hub.example.com"));
        }
    }
}
