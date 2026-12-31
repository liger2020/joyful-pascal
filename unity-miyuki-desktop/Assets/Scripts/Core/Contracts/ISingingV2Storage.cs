using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Persistence boundary for Feature #9 (U9) On-Device Neural SVS 2.0 &amp; Sequential Squad Harmony.
    /// STRICT PRIVACY &amp; SAFETY INVARIANT: Persists user harmony/timbre/duet-coach preferences and
    /// validated loopback endpoint URL ONLY — zero microphone PCM, zero audio recordings, and
    /// zero arbitrary voice-cloning reference paths.
    /// </summary>
    public interface ISingingV2Storage
    {
        SingingV2Preferences LoadSingingV2Preferences();
        void SaveSingingV2Preferences(SingingV2Preferences preferences);
    }

    public readonly struct SingingV2StateChangedEvent
    {
        public readonly SingingV2Preferences Preferences;
        public readonly VocalDuetCoachFeedback DuetFeedback;
        public readonly int SequentialVoicesRendered;
        public readonly bool IsUsingLoopbackNeural;
        public readonly bool IsSynthesizing;
        public readonly string EngineBadge;

        public SingingV2StateChangedEvent(
            SingingV2Preferences preferences,
            VocalDuetCoachFeedback duetFeedback,
            int sequentialVoicesRendered,
            bool isUsingLoopbackNeural,
            bool isSynthesizing,
            string engineBadge)
        {
            Preferences = preferences;
            DuetFeedback = duetFeedback;
            SequentialVoicesRendered = sequentialVoicesRendered;
            IsUsingLoopbackNeural = isUsingLoopbackNeural;
            IsSynthesizing = isSynthesizing;
            EngineBadge = engineBadge ?? string.Empty;
        }
    }
}
