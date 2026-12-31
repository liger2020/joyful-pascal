using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Optional local-only RFC-1918 HTTPS Ambient Hearth smart-bulb driver for C2 Flow Guardian
    /// (and reusable in C6 Sleep Sanctuary).
    ///
    /// Security &amp; Rate-Limit Guarantees:
    /// - Strictly opt-in (disabled by default).
    /// - Literal RFC-1918 / loopback / IPv6 ULA IP validation via <see cref="LanIpValidator"/> (zero DNS).
    /// - HTTPS ONLY, <c>redirectLimit = 0</c>, strict leaf SHA-256 certificate pin verification when
    ///   configured (never blindly accepts invalid certs!).
    /// - Hard rate cap &lt;= 10 Hz (<see cref="FlowGuardianSolver.MinAmbientHearthIntervalSeconds"/>).
    /// </summary>
    public sealed class LocalAmbientHearthClient : IDisposable
    {
        public delegate bool TransportOverrideDelegate(string httpsUrl, string jsonPayload, string pinnedCertSha256);

        private sealed class PinnedSha256CertHandler : CertificateHandler
        {
            private readonly string _expectedSha256Lower;

            public PinnedSha256CertHandler(string expectedSha256Lower)
            {
                _expectedSha256Lower = expectedSha256Lower ?? string.Empty;
            }

            protected override bool ValidateCertificate(byte[] certificateData)
            {
                if (certificateData == null || certificateData.Length == 0 || _expectedSha256Lower.Length != 64)
                {
                    return false;
                }
                using var sha = SHA256.Create();
                byte[] hash = sha.ComputeHash(certificateData);
                var sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return FixedTimeEquals(sb.ToString(), _expectedSha256Lower);
            }

            private static bool FixedTimeEquals(string a, string b)
            {
                if (a == null || b == null || a.Length != b.Length) return false;
                int diff = 0;
                for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
                return diff == 0;
            }
        }

        private readonly TransportOverrideDelegate _transportOverride;
        private double _lastSentEpochSec = double.NegativeInfinity;
        private UnityWebRequest _inFlightRequest;
        private bool _disposed;

        public double LastSentEpochSec => _lastSentEpochSec;
        public string LastStatus { get; private set; } = "Ambient Hearth Off";

        public LocalAmbientHearthClient(TransportOverrideDelegate transportOverride = null)
        {
            _transportOverride = transportOverride;
        }

        public static bool TryBuildValidatedHttpsUrl(string rawHost, int port, out string httpsUrl, out string error)
        {
            httpsUrl = string.Empty;
            error = string.Empty;
            if (!LanIpValidator.TryParseAllowedAddress(rawHost, out IPAddress addr))
            {
                error = "Ambient Hearth requires a literal private LAN IP (RFC-1918 / loopback / ULA); hostnames are blocked.";
                return false;
            }
            int safePort = Math.Clamp(port <= 0 ? 443 : port, 1, 65535);
            string hostPart = addr.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{addr}]" : addr.ToString();
            httpsUrl = $"https://{hostPart}:{safePort}/api/v1/ambient_hearth";
            return true;
        }

        /// <summary>
        /// Attempts to send a rate-limited (&lt;= 10 Hz) local HTTPS warmth command.
        /// Returns false cleanly when disabled, invalid host, rate-limited, or already in flight.
        /// </summary>
        public bool TrySendWarmth(
            bool enabled,
            string rawHost,
            int port,
            string pinnedCertSha256,
            int kelvin,
            float brightness01,
            double nowEpochSec,
            out string status)
        {
            if (_disposed || !enabled)
            {
                status = "Ambient Hearth Off";
                LastStatus = status;
                return false;
            }

            if (!FlowGuardianSolver.CanSendAmbientHearthUpdate(nowEpochSec, _lastSentEpochSec))
            {
                status = "Rate-limited (<= 10 Hz)";
                return false;
            }

            if (!TryBuildValidatedHttpsUrl(rawHost, port, out string url, out string err))
            {
                status = err;
                LastStatus = status;
                return false;
            }

            // Fail-closed TLS pin validation: non-empty malformed pin must be rejected rather than silently unpinned.
            if (!FlowGuardianPreferences.TryNormalizeSha256Pin(pinnedCertSha256, out string normPin))
            {
                status = "Blocked: malformed SHA-256 certificate pin (expected 64 hex chars).";
                LastStatus = status;
                return false;
            }

            int safeKelvin = Math.Clamp(kelvin, 2200, 5000);
            float safeBri = float.IsFinite(brightness01) ? Math.Clamp(brightness01, 0.05f, 1.0f) : 0.70f;
            string json = string.Format(
                CultureInfo.InvariantCulture,
                "{{\"kelvin\":{0},\"brightness\":{1:0.###}}}",
                safeKelvin,
                safeBri);

            if (_transportOverride != null)
            {
                bool ok = _transportOverride(url, json, normPin);
                if (ok) _lastSentEpochSec = nowEpochSec;
                status = ok ? $"Sent {safeKelvin}K / {Mathf.RoundToInt(safeBri * 100f)}%" : "Local bridge unreachable";
                LastStatus = status;
                return ok;
            }

            PollCompletedRequest();
            if (_inFlightRequest != null)
            {
                status = "Ambient Hearth request in flight";
                return false;
            }

            UnityWebRequest req = null;
            try
            {
                byte[] body = Encoding.UTF8.GetBytes(json);
                req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(body),
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = 2,
                    redirectLimit = 0
                };
                req.SetRequestHeader("Content-Type", "application/json");
                if (!string.IsNullOrEmpty(normPin))
                {
                    req.certificateHandler = new PinnedSha256CertHandler(normPin);
                    req.disposeCertificateHandlerOnDispose = true;
                }
                req.SendWebRequest();
                _inFlightRequest = req;
                req = null;
                _lastSentEpochSec = nowEpochSec;
                status = $"Sent {safeKelvin}K / {Mathf.RoundToInt(safeBri * 100f)}%";
                LastStatus = status;
                return true;
            }
            catch (Exception ex)
            {
                req?.Dispose();
                status = $"Ambient Hearth error: {ex.Message}";
                LastStatus = status;
                return false;
            }
        }

        /// <summary>
        /// Feature #15 (C3): Sends a beat-locked concert DMX pulse over the exact same
        /// RFC-1918 HTTPS, redirectLimit=0, SHA-256 certificate-pinned, &lt;= 10 Hz rate-limited
        /// channel shared with C2 Flow Guardian and C6 Sleep Sanctuary.
        /// </summary>
        public bool TrySendConcertDmxPulse(
            bool enabled,
            string rawHost,
            int port,
            string pinnedCertSha256,
            in LiveConcertDmxFrame frame,
            double nowEpochSec,
            out string status)
        {
            if (_disposed || !enabled)
            {
                status = "Concert DMX Off";
                LastStatus = status;
                return false;
            }

            if (!LiveConcertSolver.CanSendDmxPulse(nowEpochSec, _lastSentEpochSec))
            {
                status = "Rate-limited (<= 10 Hz)";
                return false;
            }

            if (!TryBuildValidatedHttpsUrl(rawHost, port, out string url, out string err))
            {
                status = err;
                LastStatus = status;
                return false;
            }

            if (!FlowGuardianPreferences.TryNormalizeSha256Pin(pinnedCertSha256, out string normPin))
            {
                status = "Blocked: malformed SHA-256 certificate pin (expected 64 hex chars).";
                LastStatus = status;
                return false;
            }

            int r = Math.Clamp(frame.Red255, 0, 255);
            int g = Math.Clamp(frame.Green255, 0, 255);
            int b = Math.Clamp(frame.Blue255, 0, 255);
            int kelvin = Math.Clamp(frame.Kelvin, LiveConcertSolver.MinKelvin, LiveConcertSolver.MaxKelvin);
            float bri = float.IsFinite(frame.Brightness01)
                ? Math.Clamp(frame.Brightness01, LiveConcertSolver.MinDmxBrightness, LiveConcertSolver.MaxDmxBrightness)
                : 0.70f;
            string json = string.Format(
                CultureInfo.InvariantCulture,
                "{{\"mode\":\"concert_dmx\",\"r\":{0},\"g\":{1},\"b\":{2},\"kelvin\":{3},\"brightness\":{4:0.###},\"bassDrop\":{5}}}",
                r, g, b, kelvin, bri, frame.IsBassDrop ? "true" : "false");

            if (_transportOverride != null)
            {
                bool ok = _transportOverride(url, json, normPin);
                if (ok) _lastSentEpochSec = nowEpochSec;
                status = ok ? $"DMX RGB({r},{g},{b}) {kelvin}K" : "Local DMX bridge unreachable";
                LastStatus = status;
                return ok;
            }

            PollCompletedRequest();
            if (_inFlightRequest != null)
            {
                status = "DMX request in flight";
                return false;
            }

            UnityWebRequest req = null;
            try
            {
                byte[] body = Encoding.UTF8.GetBytes(json);
                req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(body),
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = 2,
                    redirectLimit = 0
                };
                req.SetRequestHeader("Content-Type", "application/json");
                if (!string.IsNullOrEmpty(normPin))
                {
                    req.certificateHandler = new PinnedSha256CertHandler(normPin);
                    req.disposeCertificateHandlerOnDispose = true;
                }
                req.SendWebRequest();
                _inFlightRequest = req;
                req = null;
                _lastSentEpochSec = nowEpochSec;
                status = $"DMX RGB({r},{g},{b}) {kelvin}K";
                LastStatus = status;
                return true;
            }
            catch (Exception ex)
            {
                req?.Dispose();
                status = $"Concert DMX error: {ex.Message}";
                LastStatus = status;
                return false;
            }
        }

        /// <summary>
        /// Feature #16 (C5): Sends opt-in Digital Twin Reality Lock ambient color &amp; Kelvin sync
        /// over the exact same RFC-1918 HTTPS, redirectLimit=0, SHA-256 certificate-pinned,
        /// &lt;= 10 Hz rate-limited local bridge channel shared with C2, C6, and C3.
        /// </summary>
        public bool TrySendRealityLockAmbient(
            bool enabled,
            string rawHost,
            int port,
            string pinnedCertSha256,
            Color clampedTint,
            float kelvin,
            float brightness01,
            double nowEpochSec,
            out string status)
        {
            if (_disposed || !enabled)
            {
                status = "Reality Lock Hearth Off";
                LastStatus = status;
                return false;
            }

            if (!double.IsFinite(nowEpochSec))
            {
                status = "Invalid clock timestamp";
                return false;
            }

            if (double.IsFinite(_lastSentEpochSec) && nowEpochSec >= _lastSentEpochSec && nowEpochSec - _lastSentEpochSec < 0.15)
            {
                status = "Rate-limited (<= 6 Hz)";
                return false;
            }

            if (!TryBuildValidatedHttpsUrl(rawHost, port, out string url, out string err))
            {
                status = err;
                LastStatus = status;
                return false;
            }

            if (!FlowGuardianPreferences.TryNormalizeSha256Pin(pinnedCertSha256, out string normPin))
            {
                status = "Blocked: malformed SHA-256 certificate pin (expected 64 hex chars).";
                LastStatus = status;
                return false;
            }

            Color safe = LumenMirrorLightMath.ClampExternalBounceTint(clampedTint);
            int r = Math.Clamp((int)MathF.Round(safe.r / 1.18f * 255f), 0, 255);
            int g = Math.Clamp((int)MathF.Round(safe.g / 1.18f * 255f), 0, 255);
            int b = Math.Clamp((int)MathF.Round(safe.b / 1.18f * 255f), 0, 255);
            int k = Math.Clamp((int)MathF.Round(RealityLockSolver.SafeClamp(kelvin, RealityLockSolver.MinKelvin, RealityLockSolver.MaxKelvin, RealityLockSolver.NeutralKelvin)), 2400, 9000);
            float bri = RealityLockSolver.SafeClamp(brightness01, 0.12f, 0.95f, 0.55f);

            string json = string.Format(
                CultureInfo.InvariantCulture,
                "{{\"mode\":\"reality_lock\",\"r\":{0},\"g\":{1},\"b\":{2},\"kelvin\":{3},\"brightness\":{4:0.###}}}",
                r, g, b, k, bri);

            if (_transportOverride != null)
            {
                bool ok = _transportOverride(url, json, normPin);
                if (ok) _lastSentEpochSec = nowEpochSec;
                status = ok ? $"Hearth Reality Lock {k}K RGB({r},{g},{b})" : "Local Hearth bridge unreachable";
                LastStatus = status;
                return ok;
            }

            PollCompletedRequest();
            if (_inFlightRequest != null)
            {
                status = "Hearth request in flight";
                return false;
            }

            UnityWebRequest req = null;
            try
            {
                byte[] body = Encoding.UTF8.GetBytes(json);
                req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(body),
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = 2,
                    redirectLimit = 0
                };
                req.SetRequestHeader("Content-Type", "application/json");
                if (!string.IsNullOrEmpty(normPin))
                {
                    req.certificateHandler = new PinnedSha256CertHandler(normPin);
                    req.disposeCertificateHandlerOnDispose = true;
                }
                req.SendWebRequest();
                _inFlightRequest = req;
                req = null;
                _lastSentEpochSec = nowEpochSec;
                status = $"Hearth Reality Lock {k}K RGB({r},{g},{b})";
                LastStatus = status;
                return true;
            }
            catch (Exception ex)
            {
                req?.Dispose();
                status = $"Reality Lock Hearth error: {ex.Message}";
                LastStatus = status;
                return false;
            }
        }

        public void PollCompletedRequest()
        {
            if (_inFlightRequest != null && _inFlightRequest.isDone)
            {
                _inFlightRequest.Dispose();
                _inFlightRequest = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_inFlightRequest != null)
            {
                try { _inFlightRequest.Abort(); } catch (Exception) { }
                _inFlightRequest.Dispose();
                _inFlightRequest = null;
            }
        }
    }
}
