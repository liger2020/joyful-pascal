using System;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Optional BLE/EMG wearable micro-gesture provider contract for Roadmap #22 (F2) Quiet Pulse.
    /// Zero mandatory hardware or native BLE permissions; managed virtual/stub adapter is default.
    /// </summary>
    public interface IEmgGestureProvider : IDisposable
    {
        bool IsConnected { get; }
        string DeviceLabel { get; }
        event Action<QuietPulseGestureKind, float> OnWearableGesture;
        bool TryArm();
        void Disarm();
    }
}
