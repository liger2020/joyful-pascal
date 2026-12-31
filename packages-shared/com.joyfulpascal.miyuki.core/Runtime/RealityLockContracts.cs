using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum ChameleonLightSource
    {
        Off = 0,
        SplatRoomDerived = 1,
        MonitorBorderAmbient = 2,
        AndroidLightSensorLan = 3,
        ManualKelvin = 4
    }

    public enum RoomAcousticPreset
    {
        Off = 0,
        IntimateDesk = 1,
        CozyBedroom = 2,
        CafeLounge = 3,
        OpenHall = 4,
        SplatAutoDerived = 5
    }

    public readonly struct RoomAcousticProfile
    {
        public readonly RoomAcousticPreset Preset;
        public readonly float RoomVolumeM3;
        public readonly float Rt60Sec;
        public readonly float EarlyReflectionGain01;
        public readonly float PreDelayMs;
        public readonly float HighFreqDamping01;
        public readonly float WetMix01;
        public readonly bool IsAsmrClamped;

        public bool IsActive => Preset != RoomAcousticPreset.Off && WetMix01 > 0.001f;

        public RoomAcousticProfile(
            RoomAcousticPreset preset,
            float roomVolumeM3,
            float rt60Sec,
            float earlyReflectionGain01,
            float preDelayMs,
            float highFreqDamping01,
            float wetMix01,
            bool isAsmrClamped)
        {
            Preset = preset;
            RoomVolumeM3 = roomVolumeM3;
            Rt60Sec = rt60Sec;
            EarlyReflectionGain01 = earlyReflectionGain01;
            PreDelayMs = preDelayMs;
            HighFreqDamping01 = highFreqDamping01;
            WetMix01 = wetMix01;
            IsAsmrClamped = isAsmrClamped;
        }

        public static RoomAcousticProfile DryOff => new RoomAcousticProfile(
            RoomAcousticPreset.Off, 18f, 0.18f, 0f, 4f, 0.5f, 0f, false);
    }

    public readonly struct RealityLockScalarSample
    {
        public readonly float LuxNormalized01;
        public readonly float RawTintR;
        public readonly float RawTintG;
        public readonly float RawTintB;
        public readonly float Kelvin;
        public readonly float RoomVolumeM3;
        public readonly ChameleonLightSource Source;
        public readonly long UtcTimestampMs;

        public RealityLockScalarSample(
            float luxNormalized01,
            float rawTintR,
            float rawTintG,
            float rawTintB,
            float kelvin,
            float roomVolumeM3,
            ChameleonLightSource source,
            long utcTimestampMs)
        {
            LuxNormalized01 = luxNormalized01;
            RawTintR = rawTintR;
            RawTintG = rawTintG;
            RawTintB = rawTintB;
            Kelvin = kelvin;
            RoomVolumeM3 = roomVolumeM3;
            Source = source;
            UtcTimestampMs = utcTimestampMs;
        }
    }

    /// <summary>
    /// Persisted preferences ONLY for Feature #16 (C5) Digital Twin Reality Lock.
    /// Zero camera frames, zero monitor pixels, and zero raw audio PCM are ever stored.
    /// </summary>
    [Serializable]
    public sealed class RealityLockPreferences
    {
        public int schemaVersion = 1;
        public bool masterEnabled = false;
        public string chameleonLightSource = "SplatRoomDerived";
        public float chameleonStrength01 = 0.75f;
        public float manualKelvin = 5200f;
        public string acousticsPreset = "SplatAutoDerived";
        public float acousticsWetScale01 = 0.65f;
        public bool lanScalarSyncEnabled = true;
        public bool ambientHearthSyncEnabled = false;
        public long updatedAtUtcMs = 0L;

        public RealityLockPreferences Clone()
        {
            return new RealityLockPreferences
            {
                schemaVersion = schemaVersion,
                masterEnabled = masterEnabled,
                chameleonLightSource = chameleonLightSource,
                chameleonStrength01 = chameleonStrength01,
                manualKelvin = manualKelvin,
                acousticsPreset = acousticsPreset,
                acousticsWetScale01 = acousticsWetScale01,
                lanScalarSyncEnabled = lanScalarSyncEnabled,
                ambientHearthSyncEnabled = ambientHearthSyncEnabled,
                updatedAtUtcMs = updatedAtUtcMs
            };
        }

        public void Sanitize()
        {
            schemaVersion = 1;
            chameleonLightSource = RealityLockSolver.ToSourceString(RealityLockSolver.ParseLightSource(chameleonLightSource));
            chameleonStrength01 = RealityLockSolver.SafeClamp(chameleonStrength01, 0f, 1f, 0.75f);
            manualKelvin = RealityLockSolver.SafeClamp(manualKelvin, RealityLockSolver.MinKelvin, RealityLockSolver.MaxKelvin, 5200f);
            acousticsPreset = RealityLockSolver.ToAcousticPresetString(RealityLockSolver.ParseAcousticPreset(acousticsPreset));
            acousticsWetScale01 = RealityLockSolver.SafeClamp(acousticsWetScale01, 0f, 1f, 0.65f);
            if (updatedAtUtcMs < 0L) updatedAtUtcMs = 0L;
        }
    }

    public readonly struct RealityLockEffectiveState
    {
        public readonly bool IsActive;
        public readonly Color ClampedTint;
        public readonly float LightWeight01;
        public readonly float LuxNormalized01;
        public readonly float EstimatedKelvin;
        public readonly RoomAcousticProfile Acoustics;
        public readonly ChameleonLightSource ActiveSource;
        public readonly bool IsAsmrSafeClamped;
        public readonly string GlassBoxSummary;

        public RealityLockEffectiveState(
            bool isActive,
            Color clampedTint,
            float lightWeight01,
            float luxNormalized01,
            float estimatedKelvin,
            RoomAcousticProfile acoustics,
            ChameleonLightSource activeSource,
            bool isAsmrSafeClamped,
            string glassBoxSummary)
        {
            IsActive = isActive;
            ClampedTint = clampedTint;
            LightWeight01 = lightWeight01;
            LuxNormalized01 = luxNormalized01;
            EstimatedKelvin = estimatedKelvin;
            Acoustics = acoustics;
            ActiveSource = activeSource;
            IsAsmrSafeClamped = isAsmrSafeClamped;
            GlassBoxSummary = glassBoxSummary ?? string.Empty;
        }

        public static RealityLockEffectiveState Inactive => new RealityLockEffectiveState(
            isActive: false,
            clampedTint: Color.white,
            lightWeight01: 0f,
            luxNormalized01: 0.5f,
            estimatedKelvin: RealityLockSolver.NeutralKelvin,
            acoustics: RoomAcousticProfile.DryOff,
            activeSource: ChameleonLightSource.Off,
            isAsmrSafeClamped: false,
            glassBoxSummary: "Reality Lock OFF (default opt-in).");
    }

    /// <summary>
    /// Pure-managed deterministic solver for Feature #16 (C5) Digital Twin Reality Lock,
    /// Wave 3.1 Chameleon Light (&lt;= +/-18% cel-safe gamut), and Wave 3.1 Whisper-to-Room Acoustics.
    /// Verified 1:1 against Kotlin RealityLockEngine.kt and tests/golden/c5_reality_lock_vectors.json.
    /// </summary>
    public static class RealityLockSolver
    {
        public const float MaxCelSafeTintDeviation = LumenMirrorLightMath.MaxExternalTintDeviation; // 0.18f -> [0.82, 1.18]
        public const float MinKelvin = 2400f;
        public const float MaxKelvin = 9000f;
        public const float NeutralKelvin = 6500f;

        public const float MinRoomVolumeM3 = 6.0f;
        public const float MaxRoomVolumeM3 = 600.0f;
        public const float MaxNormalWetMix01 = 0.42f;

        // Option 1 Visible-Hands ASMR acoustic ceiling so binaural ITD/head-shadow cues stay razor-sharp.
        public const float AsmrMaxWetMix01 = 0.08f;
        public const float AsmrMaxRt60Sec = 0.25f;
        public const float AsmrMaxPreDelayMs = 8.0f;
        public const float AsmrMaxEarlyReflGain01 = 0.14f;

        // Scalar-only LAN wire budget (zero pixels / zero audio blobs allowed).
        public const int MaxWirePayloadBytes = 2048;
        public const int MaxLanSyncCommandsPerSec = 5;

        private static readonly System.Collections.Generic.HashSet<string> AllowedWireKeys =
            new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)
            {
                "schemaVersion", "isActive", "luxNorm", "tintR", "tintG", "tintB",
                "kelvin", "roomVolumeM3", "rt60Sec", "wetMix01", "source", "timestampMs"
            };

        public static float SafeClamp(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return Math.Clamp(value, min, max);
        }

        public static ChameleonLightSource ParseLightSource(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return ChameleonLightSource.SplatRoomDerived;
            string n = raw.Trim().Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant();
            return n switch
            {
                "off" => ChameleonLightSource.Off,
                "monitorborderambient" or "monitor" or "screen" => ChameleonLightSource.MonitorBorderAmbient,
                "androidlightsensorlan" or "androidlan" or "arlight" or "lan" => ChameleonLightSource.AndroidLightSensorLan,
                "manualkelvin" or "manual" or "kelvin" => ChameleonLightSource.ManualKelvin,
                _ => ChameleonLightSource.SplatRoomDerived
            };
        }

        public static string ToSourceString(ChameleonLightSource source) => source switch
        {
            ChameleonLightSource.Off => "Off",
            ChameleonLightSource.MonitorBorderAmbient => "MonitorBorderAmbient",
            ChameleonLightSource.AndroidLightSensorLan => "AndroidLightSensorLan",
            ChameleonLightSource.ManualKelvin => "ManualKelvin",
            _ => "SplatRoomDerived"
        };

        public static RoomAcousticPreset ParseAcousticPreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return RoomAcousticPreset.SplatAutoDerived;
            string n = raw.Trim().Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant();
            return n switch
            {
                "off" or "dry" => RoomAcousticPreset.Off,
                "intimatedesk" or "desk" => RoomAcousticPreset.IntimateDesk,
                "cozybedroom" or "bedroom" => RoomAcousticPreset.CozyBedroom,
                "cafelounge" or "cafe" => RoomAcousticPreset.CafeLounge,
                "openhall" or "hall" => RoomAcousticPreset.OpenHall,
                _ => RoomAcousticPreset.SplatAutoDerived
            };
        }

        public static string ToAcousticPresetString(RoomAcousticPreset preset) => preset switch
        {
            RoomAcousticPreset.Off => "Off",
            RoomAcousticPreset.IntimateDesk => "IntimateDesk",
            RoomAcousticPreset.CozyBedroom => "CozyBedroom",
            RoomAcousticPreset.CafeLounge => "CafeLounge",
            RoomAcousticPreset.OpenHall => "OpenHall",
            _ => "SplatAutoDerived"
        };

        /// <summary>
        /// Converts correlated color temperature (2400K-9000K) to mean-normalized RGB tint,
        /// then strictly clamps to the cel-safe +/-18% gamut [0.82, 1.18].
        /// </summary>
        public static Color KelvinToCelSafeTint(float kelvin, float strength01 = 1f)
        {
            float k = SafeClamp(kelvin, MinKelvin, MaxKelvin, NeutralKelvin);
            float temp = k / 100f;

            float r;
            float g;
            float b;

            if (temp <= 66f)
            {
                r = 255f;
                g = 99.4708025861f * MathF.Log(Math.Max(1f, temp)) - 161.1195681661f;
                b = temp <= 19f ? 0f : 138.5177312231f * MathF.Log(Math.Max(1f, temp - 10f)) - 305.0447927307f;
            }
            else
            {
                r = 329.698727446f * MathF.Pow(Math.Max(1f, temp - 60f), -0.1332047592f);
                g = 288.1221695283f * MathF.Pow(Math.Max(1f, temp - 60f), -0.0755148492f);
                b = 255f;
            }

            r = Math.Clamp(r / 255f, 0.05f, 1f);
            g = Math.Clamp(g / 255f, 0.05f, 1f);
            b = Math.Clamp(b / 255f, 0.05f, 1f);

            return ClampChameleonTint(r, g, b, strength01);
        }

        /// <summary>
        /// Normalizes any raw ambient RGB sample (monitor border, .spz room, or Android AR AWB)
        /// around its channel mean, blends by strength01, and strictly clamps to [0.82, 1.18].
        /// </summary>
        public static Color ClampChameleonTint(float rawR, float rawG, float rawB, float strength01 = 1f)
        {
            float r = SafeClamp(rawR, 0.01f, 4f, 1f);
            float g = SafeClamp(rawG, 0.01f, 4f, 1f);
            float b = SafeClamp(rawB, 0.01f, 4f, 1f);
            float s = SafeClamp(strength01, 0f, 1f, 1f);

            float mean = (r + g + b) / 3f;
            if (mean <= 1e-4f) mean = 1f;

            float nr = 1f + ((r / mean) - 1f) * s;
            float ng = 1f + ((g / mean) - 1f) * s;
            float nb = 1f + ((b / mean) - 1f) * s;

            return LumenMirrorLightMath.ClampExternalBounceTint(new Color(nr, ng, nb, 1f), MaxCelSafeTintDeviation);
        }

        /// <summary>
        /// Monotonic RGB-ratio Kelvin estimator for glass-box HUD and optional Ambient Hearth Kelvin sync.
        /// </summary>
        public static float EstimateKelvinFromTint(float r, float g, float b)
        {
            float sr = SafeClamp(r, 0.1f, 2f, 1f);
            float sb = SafeClamp(b, 0.1f, 2f, 1f);
            float warmthBias = (sr - sb) / Math.Max(0.2f, sr + sb); // positive = warm, negative = cool
            // Neutral (0) -> 6500K; warm (+0.18) -> ~3050K; cool (-0.18) -> ~8800K
            float kelvin = NeutralKelvin - warmthBias * 16500f;
            return Math.Clamp(kelvin, MinKelvin, MaxKelvin);
        }

        /// <summary>
        /// Composes up to two cel-safe bounce tints multiplicatively (e.g., C14 Mood Weather + C5 Chameleon Light)
        /// and re-clamps strictly to [0.82, 1.18] so stacked systems never break MToon Anime cel gamut.
        /// </summary>
        public static Color ComposeCelSafeTints(Color tintA, float weightA, Color tintB, float weightB)
        {
            float wa = SafeClamp(weightA, 0f, 1f, 0f);
            float wb = SafeClamp(weightB, 0f, 1f, 0f);
            Color a = Color.Lerp(Color.white, LumenMirrorLightMath.ClampExternalBounceTint(tintA, MaxCelSafeTintDeviation), wa);
            Color b = Color.Lerp(Color.white, LumenMirrorLightMath.ClampExternalBounceTint(tintB, MaxCelSafeTintDeviation), wb);
            return LumenMirrorLightMath.ClampExternalBounceTint(new Color(a.r * b.r, a.g * b.g, a.b * b.b, 1f), MaxCelSafeTintDeviation);
        }

        /// <summary>
        /// Derives deterministic Wave 3.1 Whisper-to-Room acoustic parameters from a Digital Twin .spz room's
        /// AABB dimensions and average splat density/absorption, strictly clamped in Option 1 ASMR mode.
        /// </summary>
        public static RoomAcousticProfile DeriveAcousticsFromSplatBounds(
            float sizeX,
            float sizeY,
            float sizeZ,
            float absorption01,
            float wetScale01,
            bool isAsmrActive)
        {
            float dx = SafeClamp(sizeX, 1.5f, 30f, 3.6f);
            float dy = SafeClamp(sizeY, 1.8f, 12f, 2.7f);
            float dz = SafeClamp(sizeZ, 1.5f, 30f, 3.8f);
            float abs = SafeClamp(absorption01, 0.1f, 0.95f, 0.55f);
            float wetScale = SafeClamp(wetScale01, 0f, 1f, 0.65f);

            float volume = Math.Clamp(dx * dy * dz, MinRoomVolumeM3, MaxRoomVolumeM3);
            float logRatio = MathF.Log(volume / MinRoomVolumeM3);
            float rt60 = Math.Clamp(0.18f + 0.15f * logRatio * (1.15f - 0.50f * abs), 0.18f, 1.65f);
            float preDelayMs = Math.Clamp(4.0f + 3.0f * MathF.Cbrt(volume), 4.0f, 30.0f);
            float earlyGain = Math.Clamp(0.18f + 0.22f * (1f - 0.45f * abs), 0.12f, 0.42f);
            float hfDamp = Math.Clamp(0.32f + 0.48f * abs, 0.20f, 0.88f);
            float wet = Math.Clamp((0.12f + 0.26f * (rt60 / 1.65f)) * wetScale, 0f, MaxNormalWetMix01);

            return ApplyAsmrSafetyClamp(
                new RoomAcousticProfile(RoomAcousticPreset.SplatAutoDerived, volume, rt60, earlyGain, preDelayMs, hfDamp, wet, false),
                isAsmrActive);
        }

        public static RoomAcousticProfile ResolvePresetAcoustics(
            RoomAcousticPreset preset,
            float wetScale01,
            bool isAsmrActive)
        {
            float wetScale = SafeClamp(wetScale01, 0f, 1f, 0.65f);
            RoomAcousticProfile raw = preset switch
            {
                RoomAcousticPreset.Off => RoomAcousticProfile.DryOff,
                RoomAcousticPreset.IntimateDesk => new RoomAcousticProfile(
                    preset, 14f, 0.26f, 0.16f, 6.0f, 0.72f, 0.15f * wetScale, false),
                RoomAcousticPreset.CozyBedroom => new RoomAcousticProfile(
                    preset, 32f, 0.42f, 0.22f, 9.5f, 0.64f, 0.22f * wetScale, false),
                RoomAcousticPreset.CafeLounge => new RoomAcousticProfile(
                    preset, 95f, 0.68f, 0.28f, 14.0f, 0.50f, 0.29f * wetScale, false),
                RoomAcousticPreset.OpenHall => new RoomAcousticProfile(
                    preset, 280f, 1.18f, 0.34f, 21.0f, 0.38f, 0.36f * wetScale, false),
                _ => new RoomAcousticProfile(
                    RoomAcousticPreset.CozyBedroom, 32f, 0.42f, 0.22f, 9.5f, 0.64f, 0.22f * wetScale, false)
            };
            return ApplyAsmrSafetyClamp(raw, isAsmrActive);
        }

        public static RoomAcousticProfile ApplyAsmrSafetyClamp(in RoomAcousticProfile raw, bool isAsmrActive)
        {
            if (raw.Preset == RoomAcousticPreset.Off) return RoomAcousticProfile.DryOff;
            if (!isAsmrActive) return raw;
            return new RoomAcousticProfile(
                raw.Preset,
                raw.RoomVolumeM3,
                Math.Min(raw.Rt60Sec, AsmrMaxRt60Sec),
                Math.Min(raw.EarlyReflectionGain01, AsmrMaxEarlyReflGain01),
                Math.Min(raw.PreDelayMs, AsmrMaxPreDelayMs),
                Math.Max(raw.HighFreqDamping01, 0.75f),
                Math.Min(raw.WetMix01, AsmrMaxWetMix01),
                isAsmrClamped: true);
        }

        public static RealityLockEffectiveState Evaluate(
            RealityLockPreferences prefs,
            RealityLockScalarSample? externalSample,
            bool hasSplatRoom,
            Vector3 splatSizeMeters,
            Color splatAmbientTint,
            Color splatKeyTint,
            float splatAbsorption01,
            bool isAsmrActive)
        {
            if (prefs == null || !prefs.masterEnabled)
            {
                return RealityLockEffectiveState.Inactive;
            }

            RealityLockPreferences clean = prefs.Clone();
            clean.Sanitize();

            ChameleonLightSource reqSource = ParseLightSource(clean.chameleonLightSource);
            RoomAcousticPreset reqAcoustic = ParseAcousticPreset(clean.acousticsPreset);

            // Resolve lighting tint (strictly cel-safe +/-18%)
            ChameleonLightSource activeSource = reqSource;
            Color clampedTint = Color.white;
            float lightWeight = 0f;
            float luxNorm = 0.5f;
            float estKelvin = NeutralKelvin;

            if (reqSource == ChameleonLightSource.ManualKelvin)
            {
                clampedTint = KelvinToCelSafeTint(clean.manualKelvin, clean.chameleonStrength01);
                lightWeight = clean.chameleonStrength01;
                estKelvin = clean.manualKelvin;
            }
            else if ((reqSource == ChameleonLightSource.MonitorBorderAmbient ||
                      reqSource == ChameleonLightSource.AndroidLightSensorLan) &&
                     externalSample.HasValue &&
                     externalSample.Value.Source == reqSource)
            {
                RealityLockScalarSample s = externalSample.Value;
                clampedTint = ClampChameleonTint(s.RawTintR, s.RawTintG, s.RawTintB, clean.chameleonStrength01);
                luxNorm = SafeClamp(s.LuxNormalized01, 0f, 1f, 0.5f);
                lightWeight = Math.Clamp(clean.chameleonStrength01 * (0.45f + 0.55f * luxNorm), 0f, 1f);
                estKelvin = s.Kelvin >= MinKelvin && s.Kelvin <= MaxKelvin
                    ? s.Kelvin
                    : EstimateKelvinFromTint(clampedTint.r, clampedTint.g, clampedTint.b);
            }
            else if (hasSplatRoom && reqSource != ChameleonLightSource.Off)
            {
                activeSource = ChameleonLightSource.SplatRoomDerived;
                float r = 0.55f * splatKeyTint.r + 0.45f * splatAmbientTint.r;
                float g = 0.55f * splatKeyTint.g + 0.45f * splatAmbientTint.g;
                float b = 0.55f * splatKeyTint.b + 0.45f * splatAmbientTint.b;
                clampedTint = ClampChameleonTint(r, g, b, clean.chameleonStrength01);
                luxNorm = Math.Clamp(0.2126f * r + 0.7152f * g + 0.0722f * b, 0.15f, 1f);
                lightWeight = clean.chameleonStrength01 * 0.80f;
                estKelvin = EstimateKelvinFromTint(clampedTint.r, clampedTint.g, clampedTint.b);
            }
            else if (reqSource != ChameleonLightSource.Off)
            {
                // Graceful fallback to manual Kelvin tint when live sensor/splat is not yet active
                clampedTint = KelvinToCelSafeTint(clean.manualKelvin, clean.chameleonStrength01 * 0.65f);
                lightWeight = clean.chameleonStrength01 * 0.50f;
                estKelvin = clean.manualKelvin;
            }

            // Resolve Wave 3.1 Whisper-to-Room Acoustics
            RoomAcousticProfile acoustics;
            if (reqAcoustic == RoomAcousticPreset.SplatAutoDerived)
            {
                if (hasSplatRoom)
                {
                    acoustics = DeriveAcousticsFromSplatBounds(
                        splatSizeMeters.x, splatSizeMeters.y, splatSizeMeters.z,
                        splatAbsorption01, clean.acousticsWetScale01, isAsmrActive);
                }
                else if (externalSample.HasValue && externalSample.Value.RoomVolumeM3 >= MinRoomVolumeM3)
                {
                    float side = MathF.Cbrt(externalSample.Value.RoomVolumeM3);
                    acoustics = DeriveAcousticsFromSplatBounds(
                        side, Math.Clamp(side * 0.85f, 2.2f, 8f), side,
                        0.55f, clean.acousticsWetScale01, isAsmrActive);
                }
                else
                {
                    acoustics = ResolvePresetAcoustics(RoomAcousticPreset.IntimateDesk, clean.acousticsWetScale01, isAsmrActive);
                }
            }
            else
            {
                acoustics = ResolvePresetAcoustics(reqAcoustic, clean.acousticsWetScale01, isAsmrActive);
            }

            string summary = string.Format(
                CultureInfo.InvariantCulture,
                "Reality Lock ({0}): {1:0}K tint [{2:0.00},{3:0.00},{4:0.00}] | RT60 {5:0.00}s wet {6:0}%{7}",
                ToSourceString(activeSource),
                estKelvin,
                clampedTint.r, clampedTint.g, clampedTint.b,
                acoustics.Rt60Sec,
                acoustics.WetMix01 * 100f,
                acoustics.IsAsmrClamped ? " (ASMR intimate clamp)" : string.Empty);

            return new RealityLockEffectiveState(
                isActive: true,
                clampedTint: clampedTint,
                lightWeight01: lightWeight,
                luxNormalized01: luxNorm,
                estimatedKelvin: estKelvin,
                acoustics: acoustics,
                activeSource: activeSource,
                isAsmrSafeClamped: acoustics.IsAsmrClamped,
                glassBoxSummary: summary);
        }

        /// <summary>
        /// Serializes strictly scalar Reality Lock telemetry for encrypted LAN v3 sync (zero pixels/audio).
        /// </summary>
        public static string BuildScalarWireJson(in RealityLockEffectiveState state, long utcNowMs)
        {
            var sb = new StringBuilder(256);
            sb.Append('{');
            sb.Append("\"schemaVersion\":1,");
            sb.Append("\"isActive\":").Append(state.IsActive ? "true" : "false").Append(',');
            sb.Append("\"luxNorm\":").Append(SafeClamp(state.LuxNormalized01, 0f, 1f, 0.5f).ToString("0.####", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"tintR\":").Append(SafeClamp(state.ClampedTint.r, 0.82f, 1.18f, 1f).ToString("0.####", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"tintG\":").Append(SafeClamp(state.ClampedTint.g, 0.82f, 1.18f, 1f).ToString("0.####", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"tintB\":").Append(SafeClamp(state.ClampedTint.b, 0.82f, 1.18f, 1f).ToString("0.####", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"kelvin\":").Append(SafeClamp(state.EstimatedKelvin, MinKelvin, MaxKelvin, NeutralKelvin).ToString("0.#", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"roomVolumeM3\":").Append(SafeClamp(state.Acoustics.RoomVolumeM3, MinRoomVolumeM3, MaxRoomVolumeM3, 18f).ToString("0.##", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"rt60Sec\":").Append(SafeClamp(state.Acoustics.Rt60Sec, 0.12f, 1.65f, 0.26f).ToString("0.###", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"wetMix01\":").Append(SafeClamp(state.Acoustics.WetMix01, 0f, MaxNormalWetMix01, 0f).ToString("0.###", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"source\":\"").Append(ToSourceString(state.ActiveSource)).Append("\",");
            sb.Append("\"timestampMs\":").Append(Math.Max(0L, utcNowMs).ToString(CultureInfo.InvariantCulture));
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>
        /// Fail-closed strict flat-JSON scalar wire validator. Decodes JSON Unicode escapes, rejects nested
        /// objects/arrays, enforces the 12-key scalar allowlist, and requires finite required light scalars.
        /// </summary>
        public static bool TryParseScalarWireJson(
            string rawJson,
            out RealityLockScalarSample sample,
            out string error)
        {
            sample = default;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                error = "Empty Reality Lock wire payload.";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(rawJson) > MaxWirePayloadBytes)
            {
                error = "Reality Lock wire payload exceeds 2 KB scalar cap.";
                return false;
            }

            if (!TryParseStrictFlatJsonObject(rawJson, out var fields, out error))
            {
                return false;
            }

            foreach (string key in fields.Keys)
            {
                if (!AllowedWireKeys.Contains(key))
                {
                    error = $"Rejected non-allowlisted key '{key}' in Reality Lock scalar payload.";
                    return false;
                }
            }

            if (!TryGetRequiredInt(fields, "schemaVersion", out int schemaVer, out error) || schemaVer != 1)
            {
                if (string.IsNullOrEmpty(error)) error = "Unsupported Reality Lock wire schemaVersion.";
                return false;
            }

            if (!TryGetRequiredFiniteFloat(fields, "luxNorm", out float rawLux, out error) ||
                !TryGetRequiredFiniteFloat(fields, "tintR", out float rawR, out error) ||
                !TryGetRequiredFiniteFloat(fields, "tintG", out float rawG, out error) ||
                !TryGetRequiredFiniteFloat(fields, "tintB", out float rawB, out error))
            {
                return false;
            }

            if (rawLux < 0f || rawLux > 1.5f || rawR <= 0f || rawR > 4f || rawG <= 0f || rawG > 4f || rawB <= 0f || rawB > 4f)
            {
                error = "Reality Lock light scalars out of valid physical bounds.";
                return false;
            }

            float lux = Math.Clamp(rawLux, 0f, 1f);
            Color clamped = ClampChameleonTint(rawR, rawG, rawB, 1f);

            float kelvin = EstimateKelvinFromTint(clamped.r, clamped.g, clamped.b);
            if (fields.ContainsKey("kelvin"))
            {
                if (!TryGetRequiredFiniteFloat(fields, "kelvin", out float parsedK, out error)) return false;
                kelvin = Math.Clamp(parsedK, MinKelvin, MaxKelvin);
            }

            float vol = 18f;
            if (fields.ContainsKey("roomVolumeM3"))
            {
                if (!TryGetRequiredFiniteFloat(fields, "roomVolumeM3", out float parsedVol, out error)) return false;
                vol = Math.Clamp(parsedVol, MinRoomVolumeM3, MaxRoomVolumeM3);
            }

            if (fields.ContainsKey("rt60Sec") && !TryGetRequiredFiniteFloat(fields, "rt60Sec", out _, out error)) return false;
            if (fields.ContainsKey("wetMix01") && !TryGetRequiredFiniteFloat(fields, "wetMix01", out _, out error)) return false;

            ChameleonLightSource src = ChameleonLightSource.AndroidLightSensorLan;
            if (fields.TryGetValue("source", out JsonFlatValue srcVal))
            {
                if (!srcVal.IsString || srcVal.StringValue.Length > 32 || !TryParseExactSourceString(srcVal.StringValue, out src))
                {
                    error = "Invalid or unknown Reality Lock light source token.";
                    return false;
                }
            }

            long tsMs = 0L;
            if (fields.TryGetValue("timestampMs", out JsonFlatValue tsVal))
            {
                if (!tsVal.IsNumber || !long.TryParse(tsVal.RawToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out tsMs) || tsMs < 0L)
                {
                    error = "Invalid timestampMs in Reality Lock payload.";
                    return false;
                }
            }

            sample = new RealityLockScalarSample(
                luxNormalized01: lux,
                rawTintR: clamped.r,
                rawTintG: clamped.g,
                rawTintB: clamped.b,
                kelvin: kelvin,
                roomVolumeM3: vol,
                source: src == ChameleonLightSource.Off ? ChameleonLightSource.AndroidLightSensorLan : src,
                utcTimestampMs: tsMs);
            return true;
        }

        private static bool TryParseExactSourceString(string raw, out ChameleonLightSource src)
        {
            switch (raw)
            {
                case "Off": src = ChameleonLightSource.Off; return true;
                case "SplatRoomDerived": src = ChameleonLightSource.SplatRoomDerived; return true;
                case "MonitorBorderAmbient": src = ChameleonLightSource.MonitorBorderAmbient; return true;
                case "AndroidLightSensorLan": src = ChameleonLightSource.AndroidLightSensorLan; return true;
                case "ManualKelvin": src = ChameleonLightSource.ManualKelvin; return true;
                default: src = ChameleonLightSource.Off; return false;
            }
        }

        private static bool TryGetRequiredInt(
            System.Collections.Generic.Dictionary<string, JsonFlatValue> fields,
            string key,
            out int value,
            out string error)
        {
            value = 0;
            error = string.Empty;
            if (!fields.TryGetValue(key, out JsonFlatValue v) || !v.IsNumber ||
                !int.TryParse(v.RawToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                error = $"Missing or invalid integer field '{key}'.";
                return false;
            }
            return true;
        }

        private static bool TryGetRequiredFiniteFloat(
            System.Collections.Generic.Dictionary<string, JsonFlatValue> fields,
            string key,
            out float value,
            out string error)
        {
            value = 0f;
            error = string.Empty;
            if (!fields.TryGetValue(key, out JsonFlatValue v) || !v.IsNumber ||
                !float.TryParse(v.RawToken, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                !float.IsFinite(value))
            {
                error = $"Missing or non-finite scalar field '{key}'.";
                return false;
            }
            return true;
        }

        private readonly struct JsonFlatValue
        {
            public readonly bool IsString;
            public readonly bool IsNumber;
            public readonly string StringValue;
            public readonly string RawToken;

            public JsonFlatValue(bool isString, bool isNumber, string strVal, string rawToken)
            {
                IsString = isString;
                IsNumber = isNumber;
                StringValue = strVal ?? string.Empty;
                RawToken = rawToken ?? string.Empty;
            }
        }

        private static bool TryParseStrictFlatJsonObject(
            string json,
            out System.Collections.Generic.Dictionary<string, JsonFlatValue> result,
            out string error)
        {
            result = new System.Collections.Generic.Dictionary<string, JsonFlatValue>(StringComparer.Ordinal);
            error = string.Empty;
            int idx = 0;
            int len = json.Length;

            SkipWs(json, ref idx, len);
            if (idx >= len || json[idx] != '{')
            {
                error = "Expected JSON object.";
                return false;
            }
            idx++;
            SkipWs(json, ref idx, len);
            if (idx < len && json[idx] == '}')
            {
                idx++;
                SkipWs(json, ref idx, len);
                return idx == len;
            }

            while (idx < len)
            {
                SkipWs(json, ref idx, len);
                if (!TryReadJsonString(json, ref idx, len, out string key, out error)) return false;
                if (result.ContainsKey(key))
                {
                    error = $"Duplicate JSON key '{key}'.";
                    return false;
                }
                SkipWs(json, ref idx, len);
                if (idx >= len || json[idx] != ':')
                {
                    error = "Expected ':' after JSON key.";
                    return false;
                }
                idx++;
                SkipWs(json, ref idx, len);
                if (idx >= len)
                {
                    error = "Unexpected end of JSON value.";
                    return false;
                }

                char c = json[idx];
                if (c == '{' || c == '[')
                {
                    error = "Nested JSON objects/arrays are forbidden in scalar Reality Lock payload.";
                    return false;
                }
                if (c == '"')
                {
                    if (!TryReadJsonString(json, ref idx, len, out string sval, out error)) return false;
                    result[key] = new JsonFlatValue(isString: true, isNumber: false, sval, sval);
                }
                else if (c == 't' || c == 'f')
                {
                    if (idx + 4 <= len && string.CompareOrdinal(json, idx, "true", 0, 4) == 0)
                    {
                        idx += 4;
                        result[key] = new JsonFlatValue(false, false, "true", "true");
                    }
                    else if (idx + 5 <= len && string.CompareOrdinal(json, idx, "false", 0, 5) == 0)
                    {
                        idx += 5;
                        result[key] = new JsonFlatValue(false, false, "false", "false");
                    }
                    else
                    {
                        error = "Malformed boolean token.";
                        return false;
                    }
                }
                else if (c == '-' || (c >= '0' && c <= '9'))
                {
                    int start = idx;
                    while (idx < len)
                    {
                        char ch = json[idx];
                        if ((ch >= '0' && ch <= '9') || ch == '-' || ch == '+' || ch == '.' || ch == 'e' || ch == 'E')
                        {
                            idx++;
                        }
                        else break;
                    }
                    string tok = json.Substring(start, idx - start);
                    result[key] = new JsonFlatValue(false, true, tok, tok);
                }
                else
                {
                    error = "Unsupported JSON value type in scalar payload.";
                    return false;
                }

                SkipWs(json, ref idx, len);
                if (idx < len && json[idx] == ',')
                {
                    idx++;
                    continue;
                }
                if (idx < len && json[idx] == '}')
                {
                    idx++;
                    SkipWs(json, ref idx, len);
                    if (idx != len)
                    {
                        error = "Trailing tokens after JSON object.";
                        return false;
                    }
                    return true;
                }
                error = "Expected ',' or '}' in JSON object.";
                return false;
            }

            error = "Unterminated JSON object.";
            return false;
        }

        private static void SkipWs(string s, ref int idx, int len)
        {
            while (idx < len && (s[idx] == ' ' || s[idx] == '\t' || s[idx] == '\r' || s[idx] == '\n')) idx++;
        }

        private static bool TryReadJsonString(string s, ref int idx, int len, out string value, out string error)
        {
            value = string.Empty;
            error = string.Empty;
            if (idx >= len || s[idx] != '"')
            {
                error = "Expected JSON string.";
                return false;
            }
            idx++;
            var sb = new StringBuilder(32);
            while (idx < len)
            {
                char ch = s[idx++];
                if (ch == '"')
                {
                    value = sb.ToString();
                    return true;
                }
                if (ch == '\\')
                {
                    if (idx >= len) { error = "Unterminated JSON escape."; return false; }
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
                            if (idx + 4 > len || !ushort.TryParse(s.Substring(idx, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code))
                            {
                                error = "Malformed \\uXXXX JSON escape.";
                                return false;
                            }
                            sb.Append((char)code);
                            idx += 4;
                            break;
                        default:
                            error = "Unsupported JSON escape sequence.";
                            return false;
                    }
                }
                else if (ch < 0x20)
                {
                    error = "Unescaped control char in JSON string.";
                    return false;
                }
                else
                {
                    sb.Append(ch);
                }
            }
            error = "Unterminated JSON string.";
            return false;
        }
    }
}
