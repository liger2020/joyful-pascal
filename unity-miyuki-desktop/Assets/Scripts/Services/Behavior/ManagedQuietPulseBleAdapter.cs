using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Pure managed default adapter for Roadmap #22 (F2) optional wearable BLE micro-gestures
    /// and local haptic pattern feedback. Zero P/Invoke / DllImport (preserves win32DllImportFiles == 8).
    /// </summary>
    public sealed class ManagedQuietPulseBleAdapter : IEmgGestureProvider, IHapticPatternDriver
    {
        private const int MaxEmittedHistory = 16;
        private readonly object _gate = new object();
        private readonly Queue<(QuietPulsePatternKind Pattern, float Intensity, float BreathHz)> _recentPatterns =
            new Queue<(QuietPulsePatternKind, float, float)>(MaxEmittedHistory);
        private volatile bool _armed;
        private volatile bool _disposed;

        public bool IsConnected => !_disposed && _armed;
        public bool IsAvailable => !_disposed;
        public string DeviceLabel => _armed ? "Virtual BLE / Haptic Link (Ready)" : "No BLE Wearable (Optional)";
        public event Action<QuietPulseGestureKind, float> OnWearableGesture;

        public int EmittedPatternCount
        {
            get { lock (_gate) return _recentPatterns.Count; }
        }

        public bool TryArm()
        {
            if (_disposed) return false;
            _armed = true;
            return true;
        }

        public void Disarm()
        {
            _armed = false;
            lock (_gate) _recentPatterns.Clear();
        }

        public bool SimulateWearableGesture(QuietPulseGestureKind gesture, float confidence01 = 0.95f)
        {
            if (_disposed || !_armed) return false;
            QuietPulseGestureKind safe = QuietPulseProtocol.SanitizeGesture(gesture);
            if (safe == QuietPulseGestureKind.None) return false;
            float safeConf = float.IsNaN(confidence01) || float.IsInfinity(confidence01)
                ? 0.9f
                : Math.Clamp(confidence01, 0f, 1f);
            OnWearableGesture?.Invoke(safe, safeConf);
            return true;
        }

        public bool TryEmitPattern(QuietPulsePatternKind pattern, float intensity01, float breathHz = 0f)
        {
            if (_disposed) return false;
            QuietPulsePatternKind safe = QuietPulseProtocol.SanitizePattern(pattern);
            if (safe == QuietPulsePatternKind.None) return false;
            float safeInt = QuietPulseProtocol.SanitizeIntensity(intensity01);
            float safeHz = QuietPulseProtocol.SanitizeBreathHz(breathHz);
            lock (_gate)
            {
                while (_recentPatterns.Count >= MaxEmittedHistory) _recentPatterns.Dequeue();
                _recentPatterns.Enqueue((safe, safeInt, safeHz));
            }
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            OnWearableGesture = null;
            Disarm();
        }
    }
}
