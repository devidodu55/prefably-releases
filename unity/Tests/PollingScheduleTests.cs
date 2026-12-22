using NUnit.Framework;

namespace Prefably.Tests
{
    /// <summary>Fallback poll rhythm: 2 s, then 10 s after a quiet minute, then 30 s after five quiet minutes.</summary>
    public class PollingScheduleTests
    {
        [Test]
        public void FirstMinute_UsesTheNormalInterval()
        {
            Assert.AreEqual(2.0, PollingSchedule.Interval(2, 0));
            Assert.AreEqual(2.0, PollingSchedule.Interval(2, 59.9));
        }

        [Test]
        public void AfterOneQuietMinute_TenSeconds()
        {
            Assert.AreEqual(10.0, PollingSchedule.Interval(2, 60));
            Assert.AreEqual(10.0, PollingSchedule.Interval(2, 299.9));
        }

        [Test]
        public void AfterFiveQuietMinutes_ThirtySeconds()
        {
            Assert.AreEqual(30.0, PollingSchedule.Interval(2, 300));
            Assert.AreEqual(30.0, PollingSchedule.Interval(2, 3600));
        }

        [Test]
        public void ActivityBringsTheNormalIntervalBack()
        {
            Assert.AreEqual(30.0, PollingSchedule.Interval(2, 400));
            Assert.AreEqual(2.0, PollingSchedule.Interval(2, 0));
        }

        [Test]
        public void ASlowerUserSetting_IsNeverShortened()
        {
            Assert.AreEqual(10.0, PollingSchedule.Interval(10, 0));
            Assert.AreEqual(10.0, PollingSchedule.Interval(10, 120));
            Assert.AreEqual(30.0, PollingSchedule.Interval(10, 400));
        }
    }
}
