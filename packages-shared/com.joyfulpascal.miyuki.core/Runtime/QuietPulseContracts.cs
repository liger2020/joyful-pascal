using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum QuietPulseGestureKind
    {
        None = 0,
        AirPinch = 1,
        DoublePinch = 2,
        PeaceSign = 3,
        OpenPalmHold = 4,
        VolumeDoubleTap = 5,
        BlePinch = 6
    }

    public enum QuietPulsePatternKind
    {
        None = 0,
        SoftHeartbeat = 1,
        PomodoroFocusStart = 2,
        PomodoroBreakWave = 3,
        GentleCheckIn = 4,
        QuietBookmarkAck = 5,
        AsmrBreathPulse = 6
    }

    public enum QuietPulseActionKind
    {
        None = 0,
        TogglePomodoro = 1,
        SilentCheckIn = 2,
        SaveQuietBookmark = 3,
        ToggleVoiceMute = 4,
        SendWarmPulse = 5
    }

    [Serializable]
    public sealed class QuietPulsePreferences
    {
        public bool enabled;
        public bool desktopWebcamMicroGesturesEnabled;
        public bool pomodoroHapticSyncEnabled = true;
        public bool asmrBreathHapticEnabled = true;
        public bool volumeDoubleTapEnabled;
        public bool bleWearableEnabled;
        public int airPinchAction = (int)QuietPulseActionKind.TogglePomodoro;
        public int doublePinchAction = (int)QuietPulseActionKind.SaveQuietBookmark;
        public int peaceSignAction = (int)QuietPulseActionKind.SilentCheckIn;
        public int openPalmHoldAction = (int)QuietPulseActionKind.ToggleVoiceMute;
        public float hapticIntensity01 = 0.75f;

        public QuietPulseActionKind AirPinchActionEnum
        {
            get => QuietPulseProtocol.SanitizeAction((QuietPulseActionKind)airPinchAction);
            set => airPinchAction = (int)QuietPulseProtocol.SanitizeAction(value);
        }

        public QuietPulseActionKind DoublePinchActionEnum
        {
            get => QuietPulseProtocol.SanitizeAction((QuietPulseActionKind)doublePinchAction);
            set => doublePinchAction = (int)QuietPulseProtocol.SanitizeAction(value);
        }

        public QuietPulseActionKind PeaceSignActionEnum
        {
            get => QuietPulseProtocol.SanitizeAction((QuietPulseActionKind)peaceSignAction);
            set => peaceSignAction = (int)QuietPulseProtocol.SanitizeAction(value);
        }

        public QuietPulseActionKind OpenPalmHoldActionEnum
        {
            get => QuietPulseProtocol.SanitizeAction((QuietPulseActionKind)openPalmHoldAction);
            set => openPalmHoldAction = (int)QuietPulseProtocol.SanitizeAction(value);
        }

        public QuietPulsePreferences Clone() => new QuietPulsePreferences
        {
            enabled = enabled,
            desktopWebcamMicroGesturesEnabled = desktopWebcamMicroGesturesEnabled,
            pomodoroHapticSyncEnabled = pomodoroHapticSyncEnabled,
            asmrBreathHapticEnabled = asmrBreathHapticEnabled,
            volumeDoubleTapEnabled = volumeDoubleTapEnabled,
            bleWearableEnabled = bleWearableEnabled,
            airPinchAction = (int)AirPinchActionEnum,
            doublePinchAction = (int)DoublePinchActionEnum,
            peaceSignAction = (int)PeaceSignActionEnum,
            openPalmHoldAction = (int)OpenPalmHoldActionEnum,
            hapticIntensity01 = QuietPulseProtocol.SanitizeIntensity(hapticIntensity01)
        };

        public static QuietPulsePreferences Sanitize(QuietPulsePreferences src) =>
            src == null ? new QuietPulsePreferences() : src.Clone();

        public QuietPulseActionKind ResolveActionForGesture(QuietPulseGestureKind gesture) => gesture switch
        {
            QuietPulseGestureKind.AirPinch => AirPinchActionEnum,
            QuietPulseGestureKind.BlePinch => AirPinchActionEnum,
            QuietPulseGestureKind.DoublePinch => DoublePinchActionEnum,
            QuietPulseGestureKind.PeaceSign => PeaceSignActionEnum,
            QuietPulseGestureKind.OpenPalmHold => OpenPalmHoldActionEnum,
            QuietPulseGestureKind.VolumeDoubleTap => QuietPulseActionKind.SaveQuietBookmark,
            _ => QuietPulseActionKind.None
        };
    }

    public struct QuietPulseSignalPayload
    {
        public string Direction;
        public QuietPulsePatternKind Pattern;
        public QuietPulseGestureKind Gesture;
        public QuietPulseActionKind Action;
        public float Intensity01;
        public float BreathHz;
        public long TimestampMs;
    }

    public struct QuietPulseIndicatorEntry
    {
        public long TimestampMs;
        public string Source;
        public QuietPulseGestureKind Gesture;
        public QuietPulsePatternKind Pattern;
        public QuietPulseActionKind Action;
        public string Summary;
    }

    public struct HandFingerFeatures
    {
        public bool HasValidBones;
        public float ThumbCurl;
        public float IndexCurl;
        public float MiddleCurl;
        public float RingCurl;
        public float LittleCurl;
        public float ThumbOpposition;
        public float IndexSplay;
        public float MiddleSplay;
        public float AirPinchScore01;
        public float PeaceSignScore01;
        public float OpenPalmScore01;
    }

    public struct DualHandMicroGestureMetrics
    {
        public HandFingerFeatures Left;
        public HandFingerFeatures Right;
        public float AirPinchScore01 => Mathf.Max(Left.AirPinchScore01, Right.AirPinchScore01);
        public float PeaceSignScore01 => Mathf.Max(Left.PeaceSignScore01, Right.PeaceSignScore01);
        public float OpenPalmScore01 => Mathf.Max(Left.OpenPalmScore01, Right.OpenPalmScore01);
        public bool HasAnyValidHand => Left.HasValidBones || Right.HasValidBones;
    }

    /// <summary>
    /// Strict zero-PII allowlisted wire contract &amp; sanitizer for Roadmap #22 (F2) Quiet Pulse.
    /// Rejects nested JSON, arrays, unknown keys, Unicode escape smuggling, and all free-text fields.
    /// </summary>
    public static class QuietPulseProtocol
    {
        public const int MaxSignalJsonBytes = 2 * 1024;
        public const int MaxResponseJsonBytes = 4 * 1024;
        public const int MaxLanCommandsPerSec = 5;
        public const int MaxPendingOutboundPulses = 16;
        public const long OutboundPulseTtlMs = 30_000L;
        public const int MaxRingBufferIndicators = 64;

        public const string DirectionPhoneToDesktop = "phone_to_desktop";
        public const string DirectionDesktopToPhone = "desktop_to_phone";
        public const string DirectionPoll = "poll";

        private static readonly HashSet<string> AllowedSignalKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "schemaVersion",
            "direction",
            "pattern",
            "gesture",
            "action",
            "intensity",
            "breathHz",
            "tsMs"
        };

        public static QuietPulseGestureKind SanitizeGesture(QuietPulseGestureKind g) =>
            g >= QuietPulseGestureKind.None && g <= QuietPulseGestureKind.BlePinch ? g : QuietPulseGestureKind.None;

        public static QuietPulsePatternKind SanitizePattern(QuietPulsePatternKind p) =>
            p >= QuietPulsePatternKind.None && p <= QuietPulsePatternKind.AsmrBreathPulse ? p : QuietPulsePatternKind.None;

        public static QuietPulseActionKind SanitizeAction(QuietPulseActionKind a) =>
            a >= QuietPulseActionKind.None && a <= QuietPulseActionKind.SendWarmPulse ? a : QuietPulseActionKind.None;

        public static float SanitizeIntensity(float v) =>
            float.IsNaN(v) || float.IsInfinity(v) ? 0.75f : Mathf.Clamp(v, 0.15f, 1.0f);

        public static float SanitizeBreathHz(float v) =>
            float.IsNaN(v) || float.IsInfinity(v) ? 0f : Mathf.Clamp(v, 0f, 0.50f);

        public static string SanitizeDirection(string dir)
        {
            if (string.Equals(dir, DirectionPhoneToDesktop, StringComparison.Ordinal)) return DirectionPhoneToDesktop;
            if (string.Equals(dir, DirectionDesktopToPhone, StringComparison.Ordinal)) return DirectionDesktopToPhone;
            if (string.Equals(dir, DirectionPoll, StringComparison.Ordinal)) return DirectionPoll;
            return DirectionPoll;
        }

        public static string SerializeSignalWireJson(in QuietPulseSignalPayload p)
        {
            string dir = SanitizeDirection(p.Direction);
            int pat = (int)SanitizePattern(p.Pattern);
            int gest = (int)SanitizeGesture(p.Gesture);
            int act = (int)SanitizeAction(p.Action);
            float inten = SanitizeIntensity(p.Intensity01);
            float bhz = SanitizeBreathHz(p.BreathHz);
            long ts = p.TimestampMs > 0L ? p.TimestampMs : 0L;
            return string.Format(
                CultureInfo.InvariantCulture,
                "{{\"schemaVersion\":1,\"direction\":\"{0}\",\"pattern\":{1},\"gesture\":{2},\"action\":{3},\"intensity\":{4:0.000},\"breathHz\":{5:0.000},\"tsMs\":{6}}}",
                dir, pat, gest, act, inten, bhz, ts);
        }

        public static string SerializeOutboundQueueResponseJson(bool accepted, IReadOnlyList<QuietPulseSignalPayload> outboundPulses, string status = "ok")
        {
            string safeStatus = SanitizeStatusToken(status);
            var sb = new StringBuilder(512);
            sb.Append("{\"accepted\":");
            sb.Append(accepted ? "true" : "false");
            sb.Append(",\"status\":\"");
            sb.Append(safeStatus);
            sb.Append("\",\"pulses\":[");
            if (outboundPulses != null)
            {
                int limit = Math.Min(outboundPulses.Count, MaxPendingOutboundPulses);
                for (int i = 0; i < limit; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(SerializeSignalWireJson(outboundPulses[i]));
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string SanitizeStatusToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "ok";
            var sb = new StringBuilder(Math.Min(raw.Length, 40));
            for (int i = 0; i < raw.Length && sb.Length < 40; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
            }
            return sb.Length > 0 ? sb.ToString() : "ok";
        }

        /// <summary>
        /// Strict flat-JSON allowlist parser (8 keys only, no duplicate keys, requires schemaVersion=1
        /// and direction, decodes \uXXXX escapes on keys/strings, enforces strict JSON integer grammar
        /// on integer fields and finite float grammar on intensity/breathHz, rejects nested objects/arrays,
        /// unknown keys, overflow, and > 2 KB payloads).
        /// Mirrored 1:1 in Android Kotlin QuietPulseEngine.parseSignalWireJson.
        /// </summary>
        public static bool TryParseSignalWireJson(string rawJson, out QuietPulseSignalPayload payload)
        {
            payload = default;
            if (string.IsNullOrWhiteSpace(rawJson)) return false;
            if (Encoding.UTF8.GetByteCount(rawJson) > MaxSignalJsonBytes) return false;
            if (rawJson.IndexOf('<') >= 0 || rawJson.IndexOf('>') >= 0) return false;

            int idx = 0;
            SkipWs(rawJson, ref idx);
            if (idx >= rawJson.Length || rawJson[idx] != '{') return false;
            idx++;

            var parsed = new QuietPulseSignalPayload
            {
                Direction = DirectionPoll,
                Pattern = QuietPulsePatternKind.None,
                Gesture = QuietPulseGestureKind.None,
                Action = QuietPulseActionKind.None,
                Intensity01 = 0.75f,
                BreathHz = 0f,
                TimestampMs = 0L
            };
            bool sawDirection = false;
            bool sawSchemaVersion = false;
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);

            SkipWs(rawJson, ref idx);
            if (idx < rawJson.Length && rawJson[idx] == '}') return false; // empty object rejected

            while (idx < rawJson.Length)
            {
                SkipWs(rawJson, ref idx);
                if (!TryReadJsonString(rawJson, ref idx, out string key)) return false;
                if (!AllowedSignalKeys.Contains(key)) return false;
                if (!seenKeys.Add(key)) return false; // duplicate key rejected

                SkipWs(rawJson, ref idx);
                if (idx >= rawJson.Length || rawJson[idx] != ':') return false;
                idx++;
                SkipWs(rawJson, ref idx);
                if (idx >= rawJson.Length) return false;

                char ch = rawJson[idx];
                if (ch == '{' || ch == '[') return false; // strictly flat JSON

                if (key == "direction")
                {
                    if (!TryReadJsonString(rawJson, ref idx, out string dirVal)) return false;
                    if (dirVal != DirectionPhoneToDesktop && dirVal != DirectionDesktopToPhone && dirVal != DirectionPoll)
                    {
                        return false;
                    }
                    parsed.Direction = dirVal;
                    sawDirection = true;
                }
                else if (key == "intensity" || key == "breathHz")
                {
                    if (!TryReadStrictFiniteFloat(rawJson, ref idx, out float fval)) return false;
                    if (key == "intensity") parsed.Intensity01 = SanitizeIntensity(fval);
                    else parsed.BreathHz = SanitizeBreathHz(fval);
                }
                else
                {
                    if (!TryReadStrictLong(rawJson, ref idx, out long ival)) return false;
                    switch (key)
                    {
                        case "schemaVersion":
                            if (ival != 1L) return false;
                            sawSchemaVersion = true;
                            break;
                        case "pattern":
                            if (ival < (long)QuietPulsePatternKind.None || ival > (long)QuietPulsePatternKind.AsmrBreathPulse) return false;
                            parsed.Pattern = (QuietPulsePatternKind)ival;
                            break;
                        case "gesture":
                            if (ival < (long)QuietPulseGestureKind.None || ival > (long)QuietPulseGestureKind.BlePinch) return false;
                            parsed.Gesture = (QuietPulseGestureKind)ival;
                            break;
                        case "action":
                            if (ival < (long)QuietPulseActionKind.None || ival > (long)QuietPulseActionKind.SendWarmPulse) return false;
                            parsed.Action = (QuietPulseActionKind)ival;
                            break;
                        case "tsMs":
                            if (ival < 0L) return false;
                            parsed.TimestampMs = ival;
                            break;
                        default:
                            return false;
                    }
                }

                SkipWs(rawJson, ref idx);
                if (idx >= rawJson.Length) return false;
                if (rawJson[idx] == ',')
                {
                    idx++;
                    continue;
                }
                if (rawJson[idx] == '}')
                {
                    idx++;
                    break;
                }
                return false;
            }

            SkipWs(rawJson, ref idx);
            if (idx != rawJson.Length || !sawDirection || !sawSchemaVersion) return false;
            payload = parsed;
            return true;
        }

        private static void SkipWs(string s, ref int idx)
        {
            while (idx < s.Length && char.IsWhiteSpace(s[idx])) idx++;
        }

        private static bool TryReadJsonString(string s, ref int idx, out string value)
        {
            value = string.Empty;
            if (idx >= s.Length || s[idx] != '"') return false;
            idx++;
            var sb = new StringBuilder(32);
            while (idx < s.Length)
            {
                char c = s[idx++];
                if (c == '"')
                {
                    value = sb.ToString();
                    return true;
                }
                if (c == '\\')
                {
                    if (idx >= s.Length) return false;
                    char esc = s[idx++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (idx + 4 > s.Length) return false;
                            string hex = s.Substring(idx, 4);
                            if (!ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code)) return false;
                            sb.Append((char)code);
                            idx += 4;
                            break;
                        default:
                            return false;
                    }
                }
                else if (c < 0x20)
                {
                    return false;
                }
                else
                {
                    sb.Append(c);
                }
            }
            return false;
        }

        private static bool TryReadStrictLong(string s, ref int idx, out long value)
        {
            value = 0L;
            int start = idx;
            if (idx < s.Length && s[idx] == '-') idx++;
            int digitsStart = idx;
            if (idx >= s.Length) return false;
            if (s[idx] == '0')
            {
                idx++;
                if (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') return false; // leading zero rejected
            }
            else if (s[idx] >= '1' && s[idx] <= '9')
            {
                while (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') idx++;
            }
            else
            {
                return false;
            }
            if (idx == digitsStart) return false;
            // Reject fractional / exponent suffixes on integer fields
            if (idx < s.Length && (s[idx] == '.' || s[idx] == 'e' || s[idx] == 'E')) return false;
            string token = s.Substring(start, idx - start);
            return long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryReadStrictFiniteFloat(string s, ref int idx, out float value)
        {
            value = 0f;
            int start = idx;
            if (idx < s.Length && s[idx] == '-') idx++;
            if (idx >= s.Length) return false;
            if (s[idx] == '0')
            {
                idx++;
                if (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') return false;
            }
            else if (s[idx] >= '1' && s[idx] <= '9')
            {
                while (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') idx++;
            }
            else
            {
                return false;
            }
            if (idx < s.Length && s[idx] == '.')
            {
                idx++;
                int fracStart = idx;
                while (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') idx++;
                if (idx == fracStart) return false;
            }
            if (idx < s.Length && (s[idx] == 'e' || s[idx] == 'E'))
            {
                idx++;
                if (idx < s.Length && (s[idx] == '+' || s[idx] == '-')) idx++;
                int expStart = idx;
                while (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') idx++;
                if (idx == expStart) return false;
            }
            string token = s.Substring(start, idx - start);
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return false;
            if (double.IsNaN(d) || double.IsInfinity(d)) return false;
            float f = (float)d;
            if (float.IsNaN(f) || float.IsInfinity(f)) return false;
            value = f;
            return true;
        }
    }

    /// <summary>
    /// Analytically recovers all 10 finger curls, thumb opposition, and MCP splays directly from
    /// <see cref="LivePoseFrame.BoneLocalRotations"/> (matching <c>webcam_pose_streamer.py</c>'s
    /// <c>_solve_hand_finger_local_quats</c> encoding with zero Python wire-format changes).
    /// </summary>
    public static class QuietPulseFingerExtractor
    {
        public static DualHandMicroGestureMetrics ExtractFromLivePose(LivePoseFrame frame)
        {
            var result = new DualHandMicroGestureMetrics();
            if (frame == null || frame.BoneLocalRotations == null || frame.BoneLocalRotations.Count == 0)
            {
                return result;
            }
            result.Left = ExtractHand(frame.BoneLocalRotations, isLeft: true);
            result.Right = ExtractHand(frame.BoneLocalRotations, isLeft: false);
            return result;
        }

        public static HandFingerFeatures ExtractHand(Dictionary<HumanBodyBones, Quaternion> bones, bool isLeft)
        {
            var feat = new HandFingerFeatures();
            if (bones == null) return feat;

            float sign = isLeft ? 1f : -1f;
            HumanBodyBones tProx = isLeft ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal;
            HumanBodyBones tInt = isLeft ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate;
            HumanBodyBones tDist = isLeft ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal;

            HumanBodyBones iProx = isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal;
            HumanBodyBones iInt = isLeft ? HumanBodyBones.LeftIndexIntermediate : HumanBodyBones.RightIndexIntermediate;
            HumanBodyBones iDist = isLeft ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal;

            HumanBodyBones mProx = isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal;
            HumanBodyBones mInt = isLeft ? HumanBodyBones.LeftMiddleIntermediate : HumanBodyBones.RightMiddleIntermediate;
            HumanBodyBones mDist = isLeft ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal;

            HumanBodyBones rInt = isLeft ? HumanBodyBones.LeftRingIntermediate : HumanBodyBones.RightRingIntermediate;
            HumanBodyBones rDist = isLeft ? HumanBodyBones.LeftRingDistal : HumanBodyBones.RightRingDistal;

            HumanBodyBones lInt = isLeft ? HumanBodyBones.LeftLittleIntermediate : HumanBodyBones.RightLittleIntermediate;
            HumanBodyBones lDist = isLeft ? HumanBodyBones.LeftLittleDistal : HumanBodyBones.RightLittleDistal;

            if (!bones.TryGetValue(tInt, out Quaternion qTInt) || !bones.TryGetValue(tDist, out Quaternion qTDist) ||
                !bones.TryGetValue(iInt, out Quaternion qIInt) || !bones.TryGetValue(iDist, out Quaternion qIDist) ||
                !bones.TryGetValue(mInt, out Quaternion qMInt) || !bones.TryGetValue(mDist, out Quaternion qMDist) ||
                !bones.TryGetValue(rInt, out Quaternion qRInt) || !bones.TryGetValue(rDist, out Quaternion qRDist) ||
                !bones.TryGetValue(lInt, out Quaternion qLInt) || !bones.TryGetValue(lDist, out Quaternion qLDist))
            {
                return feat;
            }

            feat.HasValidBones = true;
            feat.ThumbCurl = Mathf.Clamp(
                0.5f * (ExtractSignedZAngleRad(qTInt) / (sign * 0.62f) + ExtractSignedZAngleRad(qTDist) / (sign * 0.58f)),
                0f, 1.15f);
            feat.IndexCurl = RecoverFingerCurl(qIInt, qIDist, sign);
            feat.MiddleCurl = RecoverFingerCurl(qMInt, qMDist, sign);
            feat.RingCurl = RecoverFingerCurl(qRInt, qRDist, sign);
            feat.LittleCurl = RecoverFingerCurl(qLInt, qLDist, sign);

            if (bones.TryGetValue(tProx, out Quaternion qTProx))
            {
                Quaternion qTzInv = AxisAngleQuat(Vector3.forward, -sign * 0.48f * feat.ThumbCurl);
                Quaternion qOpp = NormalizeSafe(qTProx * qTzInv);
                float oppX = ExtractSignedXAngleRad(qOpp) / 0.42f;
                float oppY = ExtractSignedYAngleRad(qOpp) / (sign * 0.52f);
                feat.ThumbOpposition = Mathf.Clamp(0.5f * (oppX + oppY), 0f, 0.70f);
            }

            if (bones.TryGetValue(iProx, out Quaternion qIProx))
            {
                feat.IndexSplay = RecoverFingerSplay(qIProx, feat.IndexCurl, sign);
            }
            if (bones.TryGetValue(mProx, out Quaternion qMProx))
            {
                feat.MiddleSplay = RecoverFingerSplay(qMProx, feat.MiddleCurl, sign);
            }

            EvaluateGestureScores(ref feat);
            return feat;
        }

        public static HandFingerFeatures ScoreFromRawCurls(
            float thumbCurl,
            float indexCurl,
            float middleCurl,
            float ringCurl,
            float littleCurl,
            float thumbOpposition,
            float indexSplay = 0f,
            float middleSplay = 0f)
        {
            var feat = new HandFingerFeatures
            {
                HasValidBones = true,
                ThumbCurl = Mathf.Clamp(FiniteOrZero(thumbCurl), 0f, 1.15f),
                IndexCurl = Mathf.Clamp(FiniteOrZero(indexCurl), 0f, 1.15f),
                MiddleCurl = Mathf.Clamp(FiniteOrZero(middleCurl), 0f, 1.15f),
                RingCurl = Mathf.Clamp(FiniteOrZero(ringCurl), 0f, 1.15f),
                LittleCurl = Mathf.Clamp(FiniteOrZero(littleCurl), 0f, 1.15f),
                ThumbOpposition = Mathf.Clamp(FiniteOrZero(thumbOpposition), 0f, 0.70f),
                IndexSplay = Mathf.Clamp(FiniteOrZero(indexSplay), -0.28f, 0.28f),
                MiddleSplay = Mathf.Clamp(FiniteOrZero(middleSplay), -0.28f, 0.28f)
            };
            EvaluateGestureScores(ref feat);
            return feat;
        }

        public static void EvaluateGestureScores(ref HandFingerFeatures f)
        {
            if (!f.HasValidBones)
            {
                f.AirPinchScore01 = 0f;
                f.PeaceSignScore01 = 0f;
                f.OpenPalmScore01 = 0f;
                return;
            }

            // 1. Air-Pinch: thumb + index touching/curled with thumb opposition, middle/ring/little open-to-relaxed
            float thumbPinch = SmoothRamp(f.ThumbCurl, 0.30f, 0.62f);
            float oppPinch = SmoothRamp(f.ThumbOpposition, 0.22f, 0.48f);
            float indexPinch = SmoothRamp(f.IndexCurl, 0.38f, 0.70f);
            float otherMaxCurl = Mathf.Max(f.MiddleCurl, Mathf.Max(f.RingCurl, f.LittleCurl));
            float otherRelaxed = 1f - SmoothRamp(otherMaxCurl, 0.42f, 0.76f);
            f.AirPinchScore01 = Mathf.Clamp01(Mathf.Min(Mathf.Min(thumbPinch, oppPinch), Mathf.Min(indexPinch, otherRelaxed)));

            // 2. Peace Sign: index & middle extended, ring & little strongly curled
            float idxOpen = 1f - SmoothRamp(f.IndexCurl, 0.16f, 0.40f);
            float midOpen = 1f - SmoothRamp(f.MiddleCurl, 0.16f, 0.40f);
            float ringClosed = SmoothRamp(f.RingCurl, 0.58f, 0.85f);
            float littleClosed = SmoothRamp(f.LittleCurl, 0.58f, 0.85f);
            float thumbClosed = SmoothRamp(f.ThumbCurl, 0.40f, 0.72f);
            f.PeaceSignScore01 = Mathf.Clamp01(Mathf.Min(Mathf.Min(idxOpen, midOpen), Mathf.Min(ringClosed, Mathf.Min(littleClosed, thumbClosed))));

            // 3. Open Palm: all five fingers clearly extended
            float maxAll = Mathf.Max(
                f.ThumbCurl,
                Mathf.Max(Mathf.Max(f.IndexCurl, f.MiddleCurl), Mathf.Max(f.RingCurl, f.LittleCurl)));
            f.OpenPalmScore01 = Mathf.Clamp01(1f - SmoothRamp(maxAll, 0.18f, 0.38f));
        }

        private static float RecoverFingerCurl(Quaternion qInt, Quaternion qDist, float sign)
        {
            float cInt = ExtractSignedZAngleRad(qInt) / (sign * 1.05f);
            float cDist = ExtractSignedZAngleRad(qDist) / (sign * 0.72f);
            return Mathf.Clamp(0.5f * (cInt + cDist), 0f, 1.15f);
        }

        private static float RecoverFingerSplay(Quaternion qProx, float curl, float sign)
        {
            Quaternion qZInv = AxisAngleQuat(Vector3.forward, -sign * 0.85f * curl);
            Quaternion qY = NormalizeSafe(qProx * qZInv);
            float angY = ExtractSignedYAngleRad(qY);
            return Mathf.Clamp(-angY / sign, -0.28f, 0.28f);
        }

        private static Quaternion NormalizeSafe(Quaternion q)
        {
            float magSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (float.IsNaN(magSq) || float.IsInfinity(magSq) || magSq < 1e-8f) return Quaternion.identity;
            float inv = 1f / Mathf.Sqrt(magSq);
            float flip = q.w < 0f ? -inv : inv;
            return new Quaternion(q.x * flip, q.y * flip, q.z * flip, q.w * flip);
        }

        private static Quaternion AxisAngleQuat(Vector3 axis, float rad)
        {
            float half = 0.5f * rad;
            float s = Mathf.Sin(half);
            float c = Mathf.Cos(half);
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, c);
        }

        private static float ExtractSignedXAngleRad(Quaternion q)
        {
            Quaternion n = NormalizeSafe(q);
            return 2f * Mathf.Atan2(n.x, n.w);
        }

        private static float ExtractSignedYAngleRad(Quaternion q)
        {
            Quaternion n = NormalizeSafe(q);
            return 2f * Mathf.Atan2(n.y, n.w);
        }

        private static float ExtractSignedZAngleRad(Quaternion q)
        {
            Quaternion n = NormalizeSafe(q);
            return 2f * Mathf.Atan2(n.z, n.w);
        }

        private static float SmoothRamp(float x, float edge0, float edge1)
        {
            if (edge1 <= edge0) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float FiniteOrZero(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
    }

    /// <summary>
    /// Deterministic Schmitt-trigger hysteresis micro-gesture state machine
    /// (enter >= 0.72, exit <= 0.45, double-pinch <= 450 ms, open-palm hold >= 700 ms, cooldown >= 800 ms).
    /// Mirrored 1:1 in Android Kotlin QuietPulseGestureStateMachine.
    /// </summary>
    public sealed class QuietPulseGestureStateMachine
    {
        public const float EnterThreshold = 0.72f;
        public const float ExitThreshold = 0.45f;
        public const long DoublePinchWindowMs = 450L;
        public const long OpenPalmHoldDurationMs = 700L;
        public const long GestureCooldownMs = 800L;

        private bool _pinchLatched;
        private bool _peaceLatched;
        private bool _palmLatched;
        private bool _palmFiredForCurrentHold;
        private long _palmHoldStartMs;

        private bool _pendingSinglePinch;
        private bool _pinchReleasedSinceFirst;
        private long _firstPinchEdgeMs;
        private long _cooldownUntilMs;

        public void Reset()
        {
            _pinchLatched = false;
            _peaceLatched = false;
            _palmLatched = false;
            _palmFiredForCurrentHold = false;
            _palmHoldStartMs = 0L;
            _pendingSinglePinch = false;
            _pinchReleasedSinceFirst = false;
            _firstPinchEdgeMs = 0L;
            _cooldownUntilMs = 0L;
        }

        public QuietPulseGestureKind Step(
            float airPinchScore01,
            float peaceSignScore01,
            float openPalmScore01,
            long nowMs)
        {
            float pinch = ClampScore(airPinchScore01);
            float peace = ClampScore(peaceSignScore01);
            float palm = ClampScore(openPalmScore01);

            // Update Schmitt latches
            bool pinchRise = false;
            if (!_pinchLatched && pinch >= EnterThreshold)
            {
                _pinchLatched = true;
                pinchRise = true;
            }
            else if (_pinchLatched && pinch <= ExitThreshold)
            {
                _pinchLatched = false;
                if (_pendingSinglePinch) _pinchReleasedSinceFirst = true;
            }

            bool peaceRise = false;
            if (!_peaceLatched && peace >= EnterThreshold)
            {
                _peaceLatched = true;
                peaceRise = true;
            }
            else if (_peaceLatched && peace <= ExitThreshold)
            {
                _peaceLatched = false;
            }

            if (!_palmLatched && palm >= EnterThreshold)
            {
                _palmLatched = true;
                _palmFiredForCurrentHold = false;
                _palmHoldStartMs = nowMs;
            }
            else if (_palmLatched && palm <= ExitThreshold)
            {
                _palmLatched = false;
                _palmFiredForCurrentHold = false;
                _palmHoldStartMs = 0L;
            }

            // Respect cooldown (still allow latches to clear naturally above)
            if (nowMs < _cooldownUntilMs)
            {
                return QuietPulseGestureKind.None;
            }

            // 1. Pinch / Double-Pinch resolution
            if (pinchRise)
            {
                if (_pendingSinglePinch && _pinchReleasedSinceFirst &&
                    nowMs >= _firstPinchEdgeMs && (nowMs - _firstPinchEdgeMs) <= DoublePinchWindowMs)
                {
                    _pendingSinglePinch = false;
                    _pinchReleasedSinceFirst = false;
                    _cooldownUntilMs = nowMs + GestureCooldownMs;
                    return QuietPulseGestureKind.DoublePinch;
                }
                _pendingSinglePinch = true;
                _pinchReleasedSinceFirst = false;
                _firstPinchEdgeMs = nowMs;
            }
            else if (_pendingSinglePinch && nowMs >= _firstPinchEdgeMs && (nowMs - _firstPinchEdgeMs) > DoublePinchWindowMs)
            {
                _pendingSinglePinch = false;
                _pinchReleasedSinceFirst = false;
                _cooldownUntilMs = nowMs + GestureCooldownMs;
                return QuietPulseGestureKind.AirPinch;
            }

            // 2. Peace sign edge (cancels any pending single pinch ambiguity)
            if (peaceRise)
            {
                _pendingSinglePinch = false;
                _pinchReleasedSinceFirst = false;
                _cooldownUntilMs = nowMs + GestureCooldownMs;
                return QuietPulseGestureKind.PeaceSign;
            }

            // 3. Open Palm hold >= 700ms
            if (_palmLatched && !_palmFiredForCurrentHold &&
                nowMs >= _palmHoldStartMs && (nowMs - _palmHoldStartMs) >= OpenPalmHoldDurationMs)
            {
                _palmFiredForCurrentHold = true;
                _pendingSinglePinch = false;
                _pinchReleasedSinceFirst = false;
                _cooldownUntilMs = nowMs + GestureCooldownMs;
                return QuietPulseGestureKind.OpenPalmHold;
            }

            return QuietPulseGestureKind.None;
        }

        private static float ClampScore(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : Mathf.Clamp01(v);
    }
}
