using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="SettingsDrawerController"/> managing the F8
    /// Miyuki Longevity Engine UI card (Zero-VRAM Cold Hibernation, Power Tier, Survival KV Quant,
    /// Dynamic Render/Splat/SpringBone scaling, and Coalesced Storage Flush).
    /// Zero Win32 P/Invoke; keeps SettingsDrawerController and DesktopCompanionUi safely under 650 lines.
    /// </summary>
    internal sealed class SettingsLongevitySection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private readonly Action _onSettingsChanged;
        private volatile LongevityStatusSnapshot _pendingSnapshot;
        private bool _subscribed;
        private bool _disposed;

        public SettingsLongevitySection(DesktopUiControllerContext ctx, Action onSettingsChanged)
        {
            _ctx = ctx;
            _onSettingsChanged = onSettingsChanged;
        }

        public void Bind(DesktopUiView view)
        {
            U14InfraUiView u14 = view?.U14InfraView;
            if (u14 == null) return;

            if (_ctx?.EventBus != null && !_subscribed)
            {
                _ctx.EventBus.Subscribe<LongevityStateChangedEvent>(HandleLongevityStateChanged);
                _subscribed = true;
            }

            u14.LongevityEnabledToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null) return;
                _ctx.DesktopSettings.longevityModeEnabled = enabled;
                if (enabled && _ctx.DesktopSettings.storageWriteCoalesceMs <= 0)
                {
                    _ctx.DesktopSettings.storageWriteCoalesceMs = LongevityProfileCatalog.DefaultEcoCoalesceWindowMs;
                }
                else if (!enabled)
                {
                    _ctx.DesktopSettings.storageWriteCoalesceMs = 0;
                }
                _ctx.SaveDesktopSettings();
                _ctx.LongevityService?.ApplySettings(_ctx.DesktopSettings);
                SyncControls();
                _onSettingsChanged?.Invoke();
                _ctx.SetSettingsFeedback(
                    enabled ? "F8 Longevity Engine enabled (Eco scaling + write coalescing)." : "F8 Longevity Engine disabled (Full Performance).",
                    isError: false);
            });

            u14.LongevityHibernateButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown || _ctx.LongevityService == null) return;
                if (_ctx.LongevityService.IsColdHibernated)
                {
                    _ctx.LongevityService.WakeFromColdHibernation("User clicked Wake");
                    SyncControls();
                    _ctx.SetSettingsFeedback("Awoke Miyuki from Zero-VRAM Cold Hibernation.", isError: false);
                }
                else
                {
                    _ctx.LongevityService.EnterColdHibernationAsync(ColdHibernationReason.Manual, _ctx.ShutdownToken)
                        .SafeFireAndForget(nameof(MiyukiLongevityService.EnterColdHibernationAsync));
                    _ctx.SetSettingsFeedback("Entering Zero-VRAM Cold Hibernation (unloading AI brain)...", isError: false);
                }
            });

            foreach (KeyValuePair<LongevityPowerTier, Button> kvp in u14.LongevityTierButtons)
            {
                LongevityPowerTier chosenTier = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null) return;
                    _ctx.DesktopSettings.longevityPowerTier = LongevityProfileCatalog.ToConfigString(chosenTier);
                    if (!_ctx.DesktopSettings.longevityModeEnabled && chosenTier != LongevityPowerTier.Performance)
                    {
                        _ctx.DesktopSettings.longevityModeEnabled = true;
                        if (_ctx.DesktopSettings.storageWriteCoalesceMs <= 0)
                        {
                            _ctx.DesktopSettings.storageWriteCoalesceMs = LongevityProfileCatalog.DefaultEcoCoalesceWindowMs;
                        }
                    }
                    _ctx.SaveDesktopSettings();
                    _ctx.LongevityService?.ApplySettings(_ctx.DesktopSettings);
                    SyncControls();
                    _ctx.SetSettingsFeedback($"Longevity power tier set to {chosenTier}.", isError: false);
                });
            }

            foreach (KeyValuePair<KvCacheQuantMode, Button> kvp in u14.LongevityKvButtons)
            {
                KvCacheQuantMode chosenMode = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null) return;
                    _ctx.DesktopSettings.survivalKvQuantMode = LongevityProfileCatalog.ToConfigString(chosenMode);
                    _ctx.SaveDesktopSettings();
                    _ctx.LongevityService?.ApplySettings(_ctx.DesktopSettings);
                    SyncControls();
                    _ctx.SetSettingsFeedback($"Survival KV-Cache profile set to {chosenMode}.", isError: false);
                });
            }

            u14.LongevityFullscreenHibernateToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null) return;
                _ctx.DesktopSettings.coldHibernateOnFullscreenGame = enabled;
                _ctx.SaveDesktopSettings();
                _ctx.LongevityService?.ApplySettings(_ctx.DesktopSettings);
                SyncControls();
            });

            u14.LongevityDynamicScaleToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null) return;
                _ctx.DesktopSettings.dynamicRenderScaleEnabled = enabled;
                _ctx.SaveDesktopSettings();
                _ctx.LongevityService?.ApplySettings(_ctx.DesktopSettings);
                SyncControls();
            });

            u14.LongevitySpringBoneThrottleToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null) return;
                _ctx.DesktopSettings.springBoneThrottleEnabled = enabled;
                _ctx.SaveDesktopSettings();
                _ctx.LongevityService?.ApplySettings(_ctx.DesktopSettings);
                SyncControls();
            });

            u14.LongevityFlushWritesButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown || _ctx.LongevityService == null) return;
                int flushed = _ctx.LongevityService.ForceFlushStorageWrites();
                SyncControls();
                _ctx.SetSettingsFeedback(
                    flushed > 0 ? $"Flushed {flushed} coalesced encrypted store(s) to disk." : "All encrypted stores already flushed.",
                    isError: false);
            });
        }

        public void Tick()
        {
            LongevityStatusSnapshot pending = _pendingSnapshot;
            if (pending != null)
            {
                _pendingSnapshot = null;
                SyncControls(pending);
            }
        }

        public void SyncControls(LongevityStatusSnapshot snapshotOverride = null)
        {
            if (_disposed) return;
            U14InfraUiView u14 = _ctx?.View?.U14InfraView;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (u14 == null || ds == null) return;

            LongevityStatusSnapshot snap = snapshotOverride ?? _ctx.LongevityService?.GetSnapshot();
            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (u14.LongevityEnabledToggle != null) u14.LongevityEnabledToggle.SetIsOnWithoutNotify(ds.longevityModeEnabled);
                if (u14.LongevityFullscreenHibernateToggle != null) u14.LongevityFullscreenHibernateToggle.SetIsOnWithoutNotify(ds.coldHibernateOnFullscreenGame);
                if (u14.LongevityDynamicScaleToggle != null) u14.LongevityDynamicScaleToggle.SetIsOnWithoutNotify(ds.dynamicRenderScaleEnabled);
                if (u14.LongevitySpringBoneThrottleToggle != null) u14.LongevitySpringBoneThrottleToggle.SetIsOnWithoutNotify(ds.springBoneThrottleEnabled);

                LongevityPowerTier activeTier = snap != null
                    ? snap.ActiveTier
                    : LongevityProfileCatalog.ParsePowerTier(ds.longevityPowerTier);
                LongevityPowerTier preferredTier = snap != null
                    ? snap.PreferredTier
                    : LongevityProfileCatalog.ParsePowerTier(ds.longevityPowerTier);
                KvCacheQuantMode kvMode = snap != null
                    ? snap.KvQuantMode
                    : LongevityProfileCatalog.ParseKvQuantMode(ds.survivalKvQuantMode);
                bool hibernated = snap != null && snap.IsColdHibernated;

                foreach (KeyValuePair<LongevityPowerTier, Button> kvp in u14.LongevityTierButtons)
                {
                    if (kvp.Value?.targetGraphic is Image img)
                    {
                        img.color = kvp.Key == preferredTier ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                    }
                }

                foreach (KeyValuePair<KvCacheQuantMode, Button> kvp in u14.LongevityKvButtons)
                {
                    if (kvp.Value?.targetGraphic is Image img)
                    {
                        img.color = kvp.Key == kvMode ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                    }
                }

                if (u14.LongevityHibernateLabel != null)
                {
                    u14.LongevityHibernateLabel.text = hibernated ? "Wake Now" : "Hibernate";
                }

                if (u14.LongevityStatusText != null)
                {
                    int scalePct = Mathf.RoundToInt((snap != null ? snap.EffectiveRenderScale : 1f) * 100f);
                    int splatPct = Mathf.RoundToInt((snap != null ? snap.EffectiveSplatDensityScale : 1f) * 100f);
                    int fps = snap != null ? snap.TargetFps : 60;
                    bool aiBusyDeferred = hibernated && snap != null &&
                        snap.LastStatusNote.IndexOf("deferred", StringComparison.OrdinalIgnoreCase) >= 0;
                    string stateLabel = hibernated
                        ? (aiBusyDeferred ? "COLD HIBERNATED (AI BUSY)" : "COLD HIBERNATED (0 MB AI)")
                        : $"{activeTier}";
                    u14.LongevityStatusText.text = $"Tier: {stateLabel} • Scale: {scalePct}% • Splats: {splatPct}% • {fps} FPS";
                    u14.LongevityStatusText.color = hibernated ? DesktopUiTheme.AccentAmber : DesktopUiTheme.TextPrimary;
                }

                if (u14.LongevityHardwareText != null)
                {
                    string powerStr = snap == null || snap.OnAcPower
                        ? "AC"
                        : (snap.BatteryPercent >= 0 ? $"Battery {snap.BatteryPercent}%" : "Battery");
                    string coalesceStr = snap != null && snap.CoalesceWindowMs > 0
                        ? $"{snap.CoalesceWindowMs}ms ({snap.TotalWritesAvoided} saved, {snap.PendingCoalescedWrites} pending)"
                        : "Immediate";
                    u14.LongevityHardwareText.text = $"Power: {powerStr} • KV: {kvMode} • Disk Coalesce: {coalesceStr}";
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        private void HandleLongevityStateChanged(LongevityStateChangedEvent evt)
        {
            if (!_disposed)
            {
                _pendingSnapshot = evt.Snapshot;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<LongevityStateChangedEvent>(HandleLongevityStateChanged);
                _subscribed = false;
            }
        }
    }
}
