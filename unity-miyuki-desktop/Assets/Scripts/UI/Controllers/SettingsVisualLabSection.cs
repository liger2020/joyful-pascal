using System;
using System.Globalization;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator owned by SettingsDrawerController binding the collapsible
    /// Live Dual-Style Shader Lab (U4) card inside Settings -> Avatar.
    /// </summary>
    internal sealed class SettingsVisualLabSection : IUiSectionController
    {
        private const float PersistDebounceSeconds = 0.15f;
        private readonly DesktopUiControllerContext _ctx;
        private readonly Action _onCycleStyle;
        private bool _isExpanded;
        private bool _suppressLocalEvents;
        private bool _hasPendingDiskSave;
        private float _persistCountdown;
        private LookDevShaderLabProfile _pendingDiskProfile;

        public SettingsVisualLabSection(DesktopUiControllerContext ctx, Action onCycleStyle)
        {
            _ctx = ctx;
            _onCycleStyle = onCycleStyle;
        }

        public void Bind(DesktopUiView view)
        {
            VisualLabUiView lab = view?.VisualLabView;
            if (lab == null) return;

            lab.ToggleBodyButton?.onClick.AddListener(ToggleExpanded);
            lab.StyleToggleButton?.onClick.AddListener(() =>
            {
                _onCycleStyle?.Invoke();
                SyncControls();
            });
            lab.RebakeSdfButton?.onClick.AddListener(OnRebakeSdfClicked);
            lab.ResetButton?.onClick.AddListener(OnResetClicked);

            DesktopUiControllerContext.BindButtonDictionary(lab.PresetButtons, OnPresetClicked);
            DesktopUiControllerContext.BindButtonDictionary(lab.LumenTierButtons, OnLumenTierClicked);

            lab.SdfSoftnessSlider?.onValueChanged.AddListener(_ => OnSliderChanged());
            lab.CoralSssSlider?.onValueChanged.AddListener(_ => OnSliderChanged());
            lab.PbrSkinSssSlider?.onValueChanged.AddListener(_ => OnSliderChanged());
            lab.RimScaleSlider?.onValueChanged.AddListener(_ => OnSliderChanged());
            lab.OutlineScaleSlider?.onValueChanged.AddListener(_ => OnSliderChanged());
            lab.HairAnisoSlider?.onValueChanged.AddListener(_ => OnSliderChanged());
            lab.MicroCreaseSlider?.onValueChanged.AddListener(_ => OnSliderChanged());
            lab.TearMeniscusSlider?.onValueChanged.AddListener(_ => OnSliderChanged());
            lab.BlushBoostSlider?.onValueChanged.AddListener(_ => OnSliderChanged());

            if (_ctx?.LookDevShaderLabService != null)
            {
                _ctx.LookDevShaderLabService.ProfileChanged += HandleServiceProfileChanged;
            }
            if (_ctx?.EventBus != null)
            {
                _ctx.EventBus.Subscribe<LongevityStateChangedEvent>(HandleLongevityStateChanged);
                _ctx.EventBus.Subscribe<VramBudgetChangedEvent>(HandleVramBudgetChanged);
            }

            SetExpanded(false);
            SyncControls();
        }

        private void HandleServiceProfileChanged(LookDevShaderLabProfile _)
        {
            SyncControls();
        }

        private void HandleLongevityStateChanged(LongevityStateChangedEvent _)
        {
            SyncControls();
        }

        private void HandleVramBudgetChanged(VramBudgetChangedEvent _)
        {
            SyncControls();
        }

        public void Tick(float dt)
        {
            if (!_hasPendingDiskSave) return;
            _persistCountdown -= Mathf.Max(0f, dt);
            if (_persistCountdown <= 0f)
            {
                FlushPendingDiskSave();
            }
        }

        public void Dispose()
        {
            if (_ctx?.LookDevShaderLabService != null)
            {
                _ctx.LookDevShaderLabService.ProfileChanged -= HandleServiceProfileChanged;
            }
            if (_ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<LongevityStateChangedEvent>(HandleLongevityStateChanged);
                _ctx.EventBus.Unsubscribe<VramBudgetChangedEvent>(HandleVramBudgetChanged);
            }
            FlushPendingDiskSave();
        }

        private void FlushPendingDiskSave()
        {
            if (!_hasPendingDiskSave) return;
            _hasPendingDiskSave = false;
            LookDevShaderLabProfile toSave = _pendingDiskProfile;
            _pendingDiskProfile = null;
            if (toSave != null && _ctx?.LookDevShaderLabService != null)
            {
                _ctx.LookDevShaderLabService.ApplyProfile(toSave, persist: true);
            }
        }

        public void SetExpanded(bool expanded)
        {
            _isExpanded = expanded;
            VisualLabUiView lab = _ctx?.View?.VisualLabView;
            if (lab == null) return;
            if (lab.BodyRoot != null) lab.BodyRoot.SetActive(_isExpanded);
            if (lab.ToggleBodyLabel != null) lab.ToggleBodyLabel.text = _isExpanded ? "Hide" : "Open";
        }

        public void SyncControls()
        {
            VisualLabUiView lab = _ctx?.View?.VisualLabView;
            if (lab == null) return;

            LookDevShaderLabService svc = _ctx?.LookDevShaderLabService;
            LookDevShaderLabProfile profile = svc != null
                ? svc.CurrentProfile
                : (_ctx?.Bridge != null ? _ctx.Bridge.ActiveLookDevProfile : LookDevShaderLabPresetCatalog.CreateCalibratedDefault());

            bool prevSuppress = _suppressLocalEvents;
            _suppressLocalEvents = true;
            try
            {
                SetSlider(lab.SdfSoftnessSlider, lab.SdfSoftnessValueText, profile.sdfSoftness, "0.000");
                SetSlider(lab.CoralSssSlider, lab.CoralSssValueText, profile.coralSssStrength, "0.00");
                SetSlider(lab.PbrSkinSssSlider, lab.PbrSkinSssValueText, profile.pbrSkinSssStrength, "0.00");
                SetSlider(lab.RimScaleSlider, lab.RimScaleValueText, profile.rimIntensityScale, "0.00");
                SetSlider(lab.OutlineScaleSlider, lab.OutlineScaleValueText, profile.outlineWidthScale, "0.00");
                SetSlider(lab.HairAnisoSlider, lab.HairAnisoValueText, profile.hairAnisoStrength, "0.00");
                SetSlider(lab.MicroCreaseSlider, lab.MicroCreaseValueText, profile.microCreaseStrength, "0.00");
                SetSlider(lab.TearMeniscusSlider, lab.TearMeniscusValueText, profile.tearMeniscusBoost, "0.00");
                SetSlider(lab.BlushBoostSlider, lab.BlushBoostValueText, profile.blushBoost, "0.00");

                string sdfBadge = svc != null ? svc.GetActiveFaceSdfBadge() : "SDF: Default";
                string presetLabel = LookDevShaderLabPresetCatalog.GetDisplayLabel(profile.presetId);
                if (lab.SdfBadgeText != null)
                {
                    lab.SdfBadgeText.text = $"{sdfBadge} • Preset: {presetLabel}";
                }

                if (lab.StyleToggleLabel != null)
                {
                    string rawStyle = (_ctx?.Bridge != null && !string.IsNullOrWhiteSpace(_ctx.Bridge.CurrentRenderStyle))
                        ? _ctx.Bridge.CurrentRenderStyle
                        : _ctx?.CompanionSettings?.avatarRenderStyle;
                    AvatarRenderStyleMode mode = AvatarStyleProfileHelper.ParseMode(rawStyle);
                    lab.StyleToggleLabel.text = $"Style: {AvatarStyleProfileHelper.ToDisplayLabel(mode)}";
                }

                foreach (var kv in lab.PresetButtons)
                {
                    if (kv.Value == null) continue;
                    bool active = string.Equals(kv.Key, profile.presetId, StringComparison.OrdinalIgnoreCase);
                    Image img = kv.Value.GetComponent<Image>();
                    if (img != null)
                    {
                        img.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                    }
                }

                foreach (var kv in lab.LumenTierButtons)
                {
                    if (kv.Value == null) continue;
                    bool active = string.Equals(kv.Key, profile.lumenMirrorTier, StringComparison.OrdinalIgnoreCase);
                    Image img = kv.Value.GetComponent<Image>();
                    if (img != null)
                    {
                        img.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                    }
                }

                if (lab.LumenStatusText != null)
                {
                    MiyukiSh3ProbeGridController probeCtrl = _ctx?.Bridge?.Sh3ProbeGridController;
                    if (probeCtrl != null)
                    {
                        LumenMirrorTierSpec spec = probeCtrl.ActiveSpec;
                        string ssgiLabel = spec.SsgiEnabled ? $"SSGI {spec.SsgiRayCount}t" : "No SSGI";
                        lab.LumenStatusText.text =
                            $"Lumen Mirror: {LumenMirrorLightMath.ToDisplayLabel(spec.EffectiveTier)} • {spec.ProbeCount} SH3 • {ssgiLabel}";
                    }
                    else
                    {
                        lab.LumenStatusText.text = $"Lumen Mirror: {profile.lumenMirrorTier}";
                    }
                }
            }
            finally
            {
                _suppressLocalEvents = prevSuppress;
            }
        }

        private void ToggleExpanded() => SetExpanded(!_isExpanded);

        private void OnPresetClicked(string presetId)
        {
            if (_ctx == null || _suppressLocalEvents) return;
            _hasPendingDiskSave = false;
            _pendingDiskProfile = null;
            LookDevShaderLabProfile applied;
            if (_ctx.LookDevShaderLabService != null)
            {
                applied = _ctx.LookDevShaderLabService.ApplyPreset(presetId, persist: true);
            }
            else
            {
                applied = LookDevShaderLabPresetCatalog.CreatePreset(presetId);
                _ctx.Bridge?.ApplyLookDevShaderLabProfile(applied);
            }
            SyncControls();
            SetStatus($"Applied preset: {LookDevShaderLabPresetCatalog.GetDisplayLabel(applied.presetId)}");
        }

        private void OnLumenTierClicked(string tierName)
        {
            if (_ctx == null || _suppressLocalEvents) return;
            if (_ctx.LookDevShaderLabService != null)
            {
                _ctx.LookDevShaderLabService.SetLumenMirrorTier(tierName, persist: true);
            }
            else
            {
                _ctx.Bridge?.SetLumenMirrorTier(tierName);
            }
            SyncControls();
            SetStatus($"Lumen Mirror Light tier: {tierName}");
        }

        private void OnResetClicked()
        {
            if (_ctx == null || _suppressLocalEvents) return;
            _hasPendingDiskSave = false;
            _pendingDiskProfile = null;
            if (_ctx.LookDevShaderLabService != null)
            {
                _ctx.LookDevShaderLabService.ResetToCalibrated(persist: true);
            }
            else
            {
                _ctx.Bridge?.ResetLookDevShaderLabToCalibrated();
            }
            SyncControls();
            SetStatus("Restored calibrated Miyuki defaults.");
        }

        private void OnRebakeSdfClicked()
        {
            if (_ctx == null) return;
            string hint = _ctx.AvatarLoader != null && _ctx.AvatarLoader.IsCustomAvatarActive
                ? _ctx.AvatarLoader.ActiveModelPath
                : "shiba_miyuki_active";
            bool ok;
            string msg;
            if (_ctx.LookDevShaderLabService != null)
            {
                ok = _ctx.LookDevShaderLabService.RebakeActiveFaceSdf(hint, out msg, forceRebake: true);
            }
            else if (_ctx.Bridge != null)
            {
                ok = _ctx.Bridge.RebakeActiveAvatarFaceSdf(hint, null, out msg, forceRebake: true);
            }
            else
            {
                ok = false;
                msg = "Avatar bridge unavailable.";
            }

            SyncControls();
            _ctx.SyncImportCalibrationControls();
            SetStatus(msg);
            _ctx.SetSettingsFeedback(msg, isError: !ok);
        }

        private void OnSliderChanged()
        {
            if (_ctx == null || _suppressLocalEvents || _ctx.SuppressUiEvents) return;
            VisualLabUiView lab = _ctx.View?.VisualLabView;
            if (lab == null) return;

            var profile = new LookDevShaderLabProfile
            {
                presetId = LookDevShaderLabPresetCatalog.PresetCustom,
                sdfSoftness = lab.SdfSoftnessSlider != null ? lab.SdfSoftnessSlider.value : 0.030f,
                coralSssStrength = lab.CoralSssSlider != null ? lab.CoralSssSlider.value : 0.40f,
                pbrSkinSssStrength = lab.PbrSkinSssSlider != null ? lab.PbrSkinSssSlider.value : 0.44f,
                rimIntensityScale = lab.RimScaleSlider != null ? lab.RimScaleSlider.value : 1.00f,
                outlineWidthScale = lab.OutlineScaleSlider != null ? lab.OutlineScaleSlider.value : 1.00f,
                hairAnisoStrength = lab.HairAnisoSlider != null ? lab.HairAnisoSlider.value : 1.00f,
                microCreaseStrength = lab.MicroCreaseSlider != null ? lab.MicroCreaseSlider.value : 0.45f,
                tearMeniscusBoost = lab.TearMeniscusSlider != null ? lab.TearMeniscusSlider.value : 0.35f,
                blushBoost = lab.BlushBoostSlider != null ? lab.BlushBoostSlider.value : 0.25f,
                lumenMirrorTier = _ctx.LookDevShaderLabService != null
                    ? _ctx.LookDevShaderLabService.CurrentProfile.lumenMirrorTier
                    : (_ctx.Bridge?.ActiveLookDevProfile?.lumenMirrorTier ?? "Auto")
            };

            if (_ctx.LookDevShaderLabService != null)
            {
                _ctx.LookDevShaderLabService.ApplyProfile(profile, persist: false);
                _pendingDiskProfile = profile;
                _hasPendingDiskSave = true;
                _persistCountdown = PersistDebounceSeconds;
            }
            else
            {
                _ctx.Bridge?.ApplyLookDevShaderLabProfile(profile);
            }
            SyncControls();
        }

        private void SetStatus(string msg)
        {
            VisualLabUiView lab = _ctx?.View?.VisualLabView;
            if (lab != null && lab.StatusText != null)
            {
                lab.StatusText.text = msg ?? string.Empty;
            }
        }

        private static void SetSlider(Slider slider, TMPro.TextMeshProUGUI label, float val, string fmt)
        {
            if (slider != null) slider.value = val;
            if (label != null) label.text = val.ToString(fmt, CultureInfo.InvariantCulture);
        }
    }
}
