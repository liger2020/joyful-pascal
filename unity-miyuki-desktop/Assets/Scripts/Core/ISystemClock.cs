using System;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Abstraction over wall-clock and monotonic runtime timing for deterministic testing.
    /// </summary>
    public interface ISystemClock
    {
        /// <summary>
        /// Current UTC timestamp in Unix milliseconds.
        /// </summary>
        long UtcNowMs { get; }

        /// <summary>
        /// Current local wall-clock date and time.
        /// </summary>
        DateTime LocalNow { get; }

        /// <summary>
        /// Monotonic seconds elapsed since application startup.
        /// </summary>
        float RealtimeSinceStartup { get; }
    }

    /// <summary>
    /// Production clock backed by .NET DateTimeOffset and Unity Time.realtimeSinceStartup.
    /// </summary>
    public sealed class SystemClock : ISystemClock
    {
        public long UtcNowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public DateTime LocalNow => DateTime.Now;

        public float RealtimeSinceStartup => UnityEngine.Time.realtimeSinceStartup;
    }
}
