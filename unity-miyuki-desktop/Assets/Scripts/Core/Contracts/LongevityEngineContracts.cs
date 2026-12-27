using System;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// F8 Longevity Engine KV-cache quantization and survival memory profile.
    /// Matches tests/golden/f8_longevity_engine_vectors.json.
    /// </summary>
    public enum KvCacheQuantMode
    {
        Auto = 0,
        F16 = 1,
        Q8_0 = 2,
        Q4_0 = 3,
        Ternary158 = 4
    }

    /// <summary>
    /// Desktop rendering, physics, and power scaling tier for the F8 Miyuki Longevity Engine.
    /// </summary>
    public enum LongevityPowerTier
    {
        Performance = 0,
        Balanced = 1,
        EcoBattery = 2,
        Survival6Gb = 3,
        ColdHibernated = 4
    }

    /// <summary>
    /// Reason why the F8 Longevity Engine entered Zero-VRAM Cold Hibernation.
    /// </summary>
    public enum ColdHibernationReason
    {
        None = 0,
        Manual = 1,
        FullscreenGame = 2,
        IdleTimeout = 3
    }

    /// <summary>
    /// Immutable specification for an F8 KV-cache quantization / survival profile.
    /// </summary>
    public sealed class KvQuantProfileSpec
    {
        public KvCacheQuantMode Mode { get; }
        public string ConfigKey { get; }
        public string KvQuantToken { get; }
        public float ContextScale { get; }
        public int KeepAliveSeconds { get; }
        public bool FlashAttention { get; }
        public int MaxTokensCap { get; }
        public bool PreferBitNet158 { get; }

        public KvQuantProfileSpec(
            KvCacheQuantMode mode,
            string configKey,
            string kvQuantToken,
            float contextScale,
            int keepAliveSeconds,
            bool flashAttention,
            int maxTokensCap,
            bool preferBitNet158)
        {
            Mode = mode;
            ConfigKey = configKey;
            KvQuantToken = kvQuantToken;
            ContextScale = contextScale;
            KeepAliveSeconds = keepAliveSeconds;
            FlashAttention = flashAttention;
            MaxTokensCap = maxTokensCap;
            PreferBitNet158 = preferBitNet158;
        }
    }

    /// <summary>
    /// Immutable rendering/physics/pacing target for a Desktop <see cref="LongevityPowerTier"/>.
    /// </summary>
    public sealed class LongevityPowerTierSpec
    {
        public LongevityPowerTier Tier { get; }
        public string ConfigKey { get; }
        public float RenderScale { get; }
        public float SplatDensityScale { get; }
        public int SpringBoneTickInterval { get; }
        public int TargetFps { get; }
        public int RenderFrameInterval { get; }
        public bool SplatsPaused { get; }

        public LongevityPowerTierSpec(
            LongevityPowerTier tier,
            string configKey,
            float renderScale,
            float splatDensityScale,
            int springBoneTickInterval,
            int targetFps,
            int renderFrameInterval,
            bool splatsPaused)
        {
            Tier = tier;
            ConfigKey = configKey;
            RenderScale = renderScale;
            SplatDensityScale = splatDensityScale;
            SpringBoneTickInterval = springBoneTickInterval;
            TargetFps = targetFps;
            RenderFrameInterval = renderFrameInterval;
            SplatsPaused = splatsPaused;
        }
    }

    /// <summary>
    /// Canonical golden-vector catalog for F8 Miyuki Longevity Engine profiles and hibernation rules.
    /// </summary>
    public static class LongevityProfileCatalog
    {
        public const int MinCoalesceWindowMs = 0;
        public const int MaxCoalesceWindowMs = 30000;
        public const int DefaultEcoCoalesceWindowMs = 2500;
        public const int MinIdleHibernateMinutes = 0;
        public const int MaxIdleHibernateMinutes = 240;
        public const int DefaultIdleHibernateMinutes = 15;

        public static readonly KvQuantProfileSpec KvAuto = new KvQuantProfileSpec(
            KvCacheQuantMode.Auto, "Auto", "auto", 1.0f, 300, false, 2048, false);
        public static readonly KvQuantProfileSpec KvF16 = new KvQuantProfileSpec(
            KvCacheQuantMode.F16, "F16", "f16", 1.0f, 300, false, 2048, false);
        public static readonly KvQuantProfileSpec KvQ8_0 = new KvQuantProfileSpec(
            KvCacheQuantMode.Q8_0, "Q8_0", "q8_0", 1.0f, 240, true, 1536, false);
        public static readonly KvQuantProfileSpec KvQ4_0 = new KvQuantProfileSpec(
            KvCacheQuantMode.Q4_0, "Q4_0", "q4_0", 0.75f, 180, true, 1024, false);
        public static readonly KvQuantProfileSpec KvTernary158 = new KvQuantProfileSpec(
            KvCacheQuantMode.Ternary158, "Ternary158", "q4_0", 0.50f, 120, true, 512, true);

        public static readonly LongevityPowerTierSpec TierPerformance = new LongevityPowerTierSpec(
            LongevityPowerTier.Performance, "Performance", 1.00f, 1.00f, 1, 60, 1, false);
        public static readonly LongevityPowerTierSpec TierBalanced = new LongevityPowerTierSpec(
            LongevityPowerTier.Balanced, "Balanced", 0.90f, 0.80f, 1, 60, 1, false);
        public static readonly LongevityPowerTierSpec TierEcoBattery = new LongevityPowerTierSpec(
            LongevityPowerTier.EcoBattery, "EcoBattery", 0.85f, 0.60f, 2, 45, 1, false);
        public static readonly LongevityPowerTierSpec TierSurvival6Gb = new LongevityPowerTierSpec(
            LongevityPowerTier.Survival6Gb, "Survival6Gb", 0.75f, 0.45f, 2, 30, 1, false);
        public static readonly LongevityPowerTierSpec TierColdHibernated = new LongevityPowerTierSpec(
            LongevityPowerTier.ColdHibernated, "ColdHibernated", 0.75f, 0.25f, 4, 6, 10, true);

        public static KvQuantProfileSpec GetKvQuantSpec(KvCacheQuantMode mode) => mode switch
        {
            KvCacheQuantMode.F16 => KvF16,
            KvCacheQuantMode.Q8_0 => KvQ8_0,
            KvCacheQuantMode.Q4_0 => KvQ4_0,
            KvCacheQuantMode.Ternary158 => KvTernary158,
            _ => KvAuto
        };

        public static LongevityPowerTierSpec GetPowerTierSpec(LongevityPowerTier tier) => tier switch
        {
            LongevityPowerTier.Balanced => TierBalanced,
            LongevityPowerTier.EcoBattery => TierEcoBattery,
            LongevityPowerTier.Survival6Gb => TierSurvival6Gb,
            LongevityPowerTier.ColdHibernated => TierColdHibernated,
            _ => TierPerformance
        };

        public static KvCacheQuantMode ParseKvQuantMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return KvCacheQuantMode.Auto;
            string n = raw.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", "");
            return n switch
            {
                "f16" or "fp16" => KvCacheQuantMode.F16,
                "q80" or "q8" or "8bit" => KvCacheQuantMode.Q8_0,
                "q40" or "q4" or "4bit" => KvCacheQuantMode.Q4_0,
                "ternary158" or "bitnet" or "bitnet158" or "158bit" or "1.58bit" => KvCacheQuantMode.Ternary158,
                _ => KvCacheQuantMode.Auto
            };
        }

        public static string ToConfigString(KvCacheQuantMode mode) => GetKvQuantSpec(mode).ConfigKey;

        public static LongevityPowerTier ParsePowerTier(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return LongevityPowerTier.Balanced;
            string n = raw.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", "");
            return n switch
            {
                "performance" or "perf" or "high" => LongevityPowerTier.Performance,
                "ecobattery" or "eco" or "battery" => LongevityPowerTier.EcoBattery,
                "survival6gb" or "survival" or "6gb" => LongevityPowerTier.Survival6Gb,
                "coldhibernated" or "hibernate" or "hibernated" => LongevityPowerTier.ColdHibernated,
                _ => LongevityPowerTier.Balanced
            };
        }

        public static string ToConfigString(LongevityPowerTier tier)
        {
            if (tier == LongevityPowerTier.ColdHibernated) return "Balanced";
            return GetPowerTierSpec(tier).ConfigKey;
        }

        public static int ScaleContextLength(int baseContextLength, KvCacheQuantMode mode)
        {
            if (baseContextLength <= 0) return 0;
            KvQuantProfileSpec spec = GetKvQuantSpec(mode);
            int scaled = (int)Math.Round(baseContextLength * spec.ContextScale, MidpointRounding.AwayFromZero);
            return Math.Clamp(scaled, 512, 65536);
        }

        public static (bool ShouldHibernate, ColdHibernationReason Reason) EvaluateColdHibernationTrigger(
            bool longevityEnabled,
            bool hibernateOnFullscreenGame,
            bool fullscreenAppActive,
            double idleMinutes,
            int idleThresholdMinutes,
            bool isInteractiveBusy)
        {
            if (!longevityEnabled || isInteractiveBusy)
            {
                return (false, ColdHibernationReason.None);
            }

            if (hibernateOnFullscreenGame && fullscreenAppActive)
            {
                return (true, ColdHibernationReason.FullscreenGame);
            }

            if (idleThresholdMinutes > 0 &&
                !double.IsNaN(idleMinutes) &&
                !double.IsInfinity(idleMinutes) &&
                idleMinutes >= idleThresholdMinutes)
            {
                return (true, ColdHibernationReason.IdleTimeout);
            }

            return (false, ColdHibernationReason.None);
        }
    }

    /// <summary>
    /// Optional Win32 hardware idle, battery/AC, and physical memory probe implemented by
    /// <c>Win32WindowNativeAdapter</c> without breaking existing <c>IWindowNativeAdapter</c> mocks.
    /// </summary>
    public interface IWin32LongevityProbe
    {
        bool TryGetSystemIdleSeconds(out double idleSeconds);
        bool TryGetPowerStatus(out bool onAcPower, out int batteryPercent);
        bool TryGetMemoryStatus(out float memoryLoadPercent, out ulong availablePhysicalMb);
    }

    /// <summary>
    /// Optional write-coalescing control interface implemented by <c>DesktopStateRepository</c>
    /// without breaking existing <c>ICompanionStorage</c> mocks.
    /// </summary>
    public interface ICoalescedStorageControl
    {
        int WriteCoalesceWindowMs { get; set; }
        int PendingWriteCount { get; }
        long TotalCoalescedFlushes { get; }
        long TotalWritesAvoided { get; }
        int FlushPendingWrites(bool forceAll = true);
    }

    /// <summary>
    /// Immutable runtime telemetry snapshot emitted by <c>MiyukiLongevityService</c>.
    /// </summary>
    public sealed class LongevityStatusSnapshot
    {
        public bool LongevityModeEnabled { get; }
        public LongevityPowerTier PreferredTier { get; }
        public LongevityPowerTier ActiveTier { get; }
        public bool IsColdHibernated { get; }
        public ColdHibernationReason HibernationReason { get; }
        public KvCacheQuantMode KvQuantMode { get; }
        public float EffectiveRenderScale { get; }
        public float EffectiveSplatDensityScale { get; }
        public int SpringBoneTickInterval { get; }
        public int TargetFps { get; }
        public int RenderFrameInterval { get; }
        public bool SplatsPaused { get; }
        public bool OnAcPower { get; }
        public int BatteryPercent { get; }
        public double SystemIdleSeconds { get; }
        public float RamUsedPercent { get; }
        public ulong AvailableRamMb { get; }
        public int CoalesceWindowMs { get; }
        public int PendingCoalescedWrites { get; }
        public long TotalCoalescedFlushes { get; }
        public long TotalWritesAvoided { get; }
        public int ColdHibernateCount { get; }
        public string LastStatusNote { get; }

        public LongevityStatusSnapshot(
            bool longevityModeEnabled,
            LongevityPowerTier preferredTier,
            LongevityPowerTier activeTier,
            bool isColdHibernated,
            ColdHibernationReason hibernationReason,
            KvCacheQuantMode kvQuantMode,
            float effectiveRenderScale,
            float effectiveSplatDensityScale,
            int springBoneTickInterval,
            int targetFps,
            int renderFrameInterval,
            bool splatsPaused,
            bool onAcPower,
            int batteryPercent,
            double systemIdleSeconds,
            float ramUsedPercent,
            ulong availableRamMb,
            int coalesceWindowMs,
            int pendingCoalescedWrites,
            long totalCoalescedFlushes,
            long totalWritesAvoided,
            int coldHibernateCount,
            string lastStatusNote)
        {
            LongevityModeEnabled = longevityModeEnabled;
            PreferredTier = preferredTier;
            ActiveTier = activeTier;
            IsColdHibernated = isColdHibernated;
            HibernationReason = hibernationReason;
            KvQuantMode = kvQuantMode;
            EffectiveRenderScale = effectiveRenderScale;
            EffectiveSplatDensityScale = effectiveSplatDensityScale;
            SpringBoneTickInterval = Math.Max(1, springBoneTickInterval);
            TargetFps = Math.Max(1, targetFps);
            RenderFrameInterval = Math.Max(1, renderFrameInterval);
            SplatsPaused = splatsPaused;
            OnAcPower = onAcPower;
            BatteryPercent = Math.Clamp(batteryPercent, -1, 100);
            SystemIdleSeconds = Math.Max(0.0, systemIdleSeconds);
            RamUsedPercent = Math.Clamp(ramUsedPercent, 0f, 100f);
            AvailableRamMb = availableRamMb;
            CoalesceWindowMs = Math.Clamp(coalesceWindowMs, LongevityProfileCatalog.MinCoalesceWindowMs, LongevityProfileCatalog.MaxCoalesceWindowMs);
            PendingCoalescedWrites = Math.Max(0, pendingCoalescedWrites);
            TotalCoalescedFlushes = Math.Max(0L, totalCoalescedFlushes);
            TotalWritesAvoided = Math.Max(0L, totalWritesAvoided);
            ColdHibernateCount = Math.Max(0, coldHibernateCount);
            LastStatusNote = lastStatusNote ?? string.Empty;
        }
    }

    public readonly struct LongevityStateChangedEvent
    {
        public LongevityStatusSnapshot Snapshot { get; }

        public LongevityStateChangedEvent(LongevityStatusSnapshot snapshot)
        {
            Snapshot = snapshot;
        }
    }
}
