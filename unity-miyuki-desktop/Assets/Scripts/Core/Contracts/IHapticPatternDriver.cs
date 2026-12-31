using System;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Optional haptic pattern output driver for Roadmap #22 (F2) Quiet Pulse.
    /// </summary>
    public interface IHapticPatternDriver : IDisposable
    {
        bool IsAvailable { get; }
        bool TryEmitPattern(QuietPulsePatternKind pattern, float intensity01, float breathHz = 0f);
    }
}
