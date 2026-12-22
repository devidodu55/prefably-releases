using System;

namespace Prefably
{
    /// <summary>
    /// Rhythm of the HTTP fallback poll while the realtime link is NOT open. Quiet editors poll less often:
    /// the user's interval (2 s by default) for the first minute without any command, 10 s after one minute,
    /// 30 s after five minutes. Any activity (a command, a job, the user working in the Prefably window)
    /// brings the normal interval back. With the realtime link open nothing here applies (30 s safety poll).
    /// Pure functions: no editor state, covered by PollingScheduleTests.
    /// </summary>
    public static class PollingSchedule
    {
        public const double SlowAfterSeconds = 60;
        public const double SlowIntervalSeconds = 10;
        public const double IdleAfterSeconds = 300;
        public const double IdleIntervalSeconds = 30;

        /// <summary>Interval to wait before the next poll, for `idleSeconds` without activity.</summary>
        public static double Interval(double baseInterval, double idleSeconds)
        {
            if (idleSeconds >= IdleAfterSeconds) return Math.Max(baseInterval, IdleIntervalSeconds);
            if (idleSeconds >= SlowAfterSeconds) return Math.Max(baseInterval, SlowIntervalSeconds);
            return baseInterval;
        }
    }
}
