using NUnit.Framework;

namespace Prefably.Tests
{
    /// <summary>Realtime link address (Document 4, FIA-02): same transport rule as the HTTP calls.</summary>
    public class HubChannelTests
    {
        [Test]
        public void Https_BecomesWss()
        {
            Assert.AreEqual("wss://hub.example.com/api/unity/channel", HubChannel.ToChannelUrl("https://hub.example.com/"));
        }

        [Test]
        public void LocalHttp_BecomesWs()
        {
            Assert.AreEqual("ws://localhost:3000/api/unity/channel", HubChannel.ToChannelUrl("http://localhost:3000"));
            Assert.AreEqual("ws://127.0.0.1:41234/api/unity/channel", HubChannel.ToChannelUrl("http://127.0.0.1:41234"));
        }

        [Test]
        public void RemoteClearText_IsRefused()
        {
            Assert.IsNull(HubChannel.ToChannelUrl("http://hub.example.com"));
            Assert.IsNull(HubChannel.ToChannelUrl(""));
            Assert.IsNull(HubChannel.ToChannelUrl(null));
        }
    }
}
