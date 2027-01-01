using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Sub-controller owned by <see cref="WardrobeDrawerController"/> driving Wardrobe 2.0
    /// Live Fabric Studio, Layered Modular Accessories (procedural + .glb), and Desk/Chair
    /// SpringBone Colliders without adding a 16th top-level drawer controller.
    /// </summary>
    internal sealed class WardrobeFabricAndLayersSection : IUiSectionController
    {
        private static readonly Dictionary<WardrobeLayerSlot, BuiltInAccessoryId[]> SlotOptions =
            new Dictionary<WardrobeLayerSlot, BuiltInAccessoryId[]>
            {
                { WardrobeLayerSlot.Eyewear, new[] { BuiltInAccessoryId.None, BuiltInAccessoryId.ScholarGlasses, BuiltInAccessoryId.StarlightVisor } },
                { WardrobeLayerSlot.Headwear, new[] { BuiltInAccessoryId.None, BuiltInAccessoryId.VelvetRibbonBow, BuiltInAccessoryId.WinterBeret } },
                { WardrobeLayerSlot.Neckwear, new[] { BuiltInAccessoryId.None, BuiltInAccessoryId.SilkScarf, BuiltInAccessoryId.CrystalChoker } },
                { WardrobeLayerSlot.Shoulders, new[] { BuiltInAccessoryId.None, BuiltInAccessoryId.FrostCapelet } }
            };

        private DesktopUiControllerContext _ctx;
        private bool _suppressSliderEvents;
        private float _pendingSliderFlushSeconds;
        private const float SliderSaveDebounceSeconds = 0.25f;

        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            WardrobeStudioSubView sub = _ctx?.View?.WardrobeStudioView;
            if (sub == null) return;

            DesktopUiControllerContext.BindButtonDictionary(sub.FabricPresetButtons, OnFabricPresetClicked);
            DesktopUiControllerContext.BindButtonDictionary(sub.PrimaryTintButtons, hex => OnTintChipClicked(isPrimary: true, hex));
            DesktopUiControllerContext.BindButtonDictionary(sub.AccentTintButtons, hex => OnTintChipClicked(isPrimary: false, hex));

            sub.WeaveCycleButton?.onClick.AddListener(OnWeaveCycleClicked);
            sub.ResetFabricButton?.onClick.AddListener(OnResetFabricClicked);

            sub.RoughnessSlider?.onValueChanged.AddListener(v => OnFabricSliderChanged(roughness: v));
            sub.SheenSlider?.onValueChanged.AddListener(v => OnFabricSliderChanged(sheen: v));
            sub.MetallicTrimSlider?.onValueChanged.AddListener(v => OnFabricSliderChanged(metallic: v));

            foreach (KeyValuePair<WardrobeLayerSlot, Button> kvp in sub.LayerCycleButtons)
            {
                WardrobeLayerSlot slot = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnLayerCycleClicked(slot));
            }
            foreach (KeyValuePair<WardrobeLayerSlot, Button> kvp in sub.LayerImportGlbButtons)
            {
                WardrobeLayerSlot slot = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnImportLayerGlbClickedAsync(slot).SafeFireAndForget(nameof(OnImportLayerGlbClickedAsync)));
            }
            foreach (KeyValuePair<WardrobeLayerSlot, Button> kvp in sub.LayerClearButtons)
            {
                WardrobeLayerSlot slot = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnClearLayerClicked(slot));
            }

            sub.DeskChairCollidersButton?.onClick.AddListener(OnToggleDeskChairCollidersClicked);
            _ctx.EventBus?.Subscribe<WardrobeStudioStateUpdatedEvent>(HandleWardrobeStudioUpdated);
        }

        public void Tick(float dt)
        {
            if (_pendingSliderFlushSeconds > 0f)
            {
                _pendingSliderFlushSeconds -= Mathf.Max(0f, dt);
                if (_pendingSliderFlushSeconds <= 0f)
                {
                    _pendingSliderFlushSeconds = 0f;
                    _ctx?.WardrobeStudioService?.FlushPendingFabricProfile();
                }
            }
        }

        public void Dispose()
        {
            if (_pendingSliderFlushSeconds > 0f)
            {
                _pendingSliderFlushSeconds = 0f;
                _ctx?.WardrobeStudioService?.FlushPendingFabricProfile();
            }
            _ctx?.EventBus?.Unsubscribe<WardrobeStudioStateUpdatedEvent>(HandleWardrobeStudioUpdated);
        }

        public void SyncControls(string statusOverride = null)
        {
            WardrobeStudioSubView sub = _ctx?.View?.WardrobeStudioView;
            if (sub == null) return;

            WardrobeStudioStateDto state = ResolveCurrentState();

            foreach (KeyValuePair<string, Button> kvp in sub.FabricPresetButtons)
            {
                bool selected = string.Equals(kvp.Key, state.fabricPresetId, StringComparison.OrdinalIgnoreCase);
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = selected ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
                TextMeshProUGUI lbl = kvp.Value != null ? kvp.Value.GetComponentInChildren<TextMeshProUGUI>(true) : null;
                if (lbl != null) lbl.color = selected ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary;
            }

            HighlightTintSwatches(sub.PrimaryTintButtons, state.primaryTintHex);
            HighlightTintSwatches(sub.AccentTintButtons, state.accentTintHex);

            if (sub.WeaveCycleLabel != null)
            {
                sub.WeaveCycleLabel.text = $"Weave: {state.weaveMode}";
            }

            _suppressSliderEvents = true;
            try
            {
                if (sub.RoughnessSlider != null) sub.RoughnessSlider.SetValueWithoutNotify(state.roughness01);
                if (sub.RoughnessValueText != null) sub.RoughnessValueText.text = state.roughness01.ToString("0.00");
                if (sub.SheenSlider != null) sub.SheenSlider.SetValueWithoutNotify(state.sheen01);
                if (sub.SheenValueText != null) sub.SheenValueText.text = state.sheen01.ToString("0.00");
                if (sub.MetallicTrimSlider != null) sub.MetallicTrimSlider.SetValueWithoutNotify(state.metallicTrim01);
                if (sub.MetallicTrimValueText != null) sub.MetallicTrimValueText.text = state.metallicTrim01.ToString("0.00");
            }
            finally
            {
                _suppressSliderEvents = false;
            }

            int activeLayerCount = 0;
            foreach (KeyValuePair<WardrobeLayerSlot, TextMeshProUGUI> kvp in sub.LayerCycleLabels)
            {
                WardrobeLayerSlot slot = kvp.Key;
                string customName = _ctx.WardrobeStudioService?.GetCustomLayerDisplayName(slot);
                BuiltInAccessoryId builtIn = GetSlotBuiltInId(state, slot);
                bool hasLayer = !string.IsNullOrWhiteSpace(customName) || builtIn != BuiltInAccessoryId.None;
                if (hasLayer) activeLayerCount++;

                string valLabel = !string.IsNullOrWhiteSpace(customName)
                    ? $"{customName} (.glb)"
                    : (WardrobeStudioCatalog.TryGetAccessorySpec(builtIn, out BuiltInAccessorySpec spec) ? spec.DisplayName : "None");

                if (kvp.Value != null)
                {
                    kvp.Value.text = $"{slot}: {valLabel}";
                    kvp.Value.color = hasLayer ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary;
                }
                if (sub.LayerCycleButtons.TryGetValue(slot, out Button btn) && btn != null)
                {
                    Image bg = btn.GetComponent<Image>();
                    if (bg != null) bg.color = hasLayer ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
                }
            }

            bool collidersOn = state.deskChairCollidersEnabled;
            if (sub.DeskChairCollidersLabel != null)
            {
                sub.DeskChairCollidersLabel.text = collidersOn
                    ? "Desk & Chair SpringBone Colliders: On"
                    : "Desk & Chair SpringBone Colliders: Off";
                sub.DeskChairCollidersLabel.color = collidersOn ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextMuted;
            }
            Image colBg = sub.DeskChairCollidersButton != null ? sub.DeskChairCollidersButton.GetComponent<Image>() : null;
            if (colBg != null) colBg.color = collidersOn ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;

            if (sub.StudioStatusText != null)
            {
                sub.StudioStatusText.text = !string.IsNullOrWhiteSpace(statusOverride)
                    ? statusOverride
                    : $"Fabric: {state.fabricPresetId} ({state.weaveMode}) • {activeLayerCount} layer(s) • Colliders {(collidersOn ? "On" : "Off")}";
            }
        }

        private void HandleWardrobeStudioUpdated(WardrobeStudioStateUpdatedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            SyncControls(evt.StatusNote);
        }

        private void OnFabricPresetClicked(string presetId)
        {
            _ctx.ResetPointerIdle();
            _pendingSliderFlushSeconds = 0f;
            if (_ctx.WardrobeStudioService != null)
            {
                _ctx.WardrobeStudioService.SelectFabricPreset(presetId, playShimmerFx: true);
            }
            else
            {
                _ctx.Bridge?.SetFabricPreset(presetId, playShimmerFx: true);
                SyncControls();
            }
        }

        private void OnTintChipClicked(bool isPrimary, string hex)
        {
            _ctx.ResetPointerIdle();
            _pendingSliderFlushSeconds = 0f;
            FabricStudioProfile profile = ResolveCurrentState().ToFabricProfile();
            profile.presetId = "Custom";
            if (isPrimary) profile.primaryTintHex = hex;
            else profile.accentTintHex = hex;
            ApplyProfile(profile);
        }

        private void OnWeaveCycleClicked()
        {
            _ctx.ResetPointerIdle();
            _pendingSliderFlushSeconds = 0f;
            FabricStudioProfile profile = ResolveCurrentState().ToFabricProfile();
            string[] modes = WardrobeStudioCatalog.CanonicalWeaveModes;
            int idx = Array.FindIndex(modes, m => string.Equals(m, profile.weaveMode, StringComparison.OrdinalIgnoreCase));
            string next = modes[(idx + 1) % modes.Length];
            profile.presetId = "Custom";
            profile.weaveMode = next;
            ApplyProfile(profile);
        }

        private void OnResetFabricClicked()
        {
            _ctx.ResetPointerIdle();
            _pendingSliderFlushSeconds = 0f;
            if (_ctx.WardrobeStudioService != null)
            {
                _ctx.WardrobeStudioService.ResetFabricProfile(playShimmerFx: false);
            }
            else
            {
                _ctx.Bridge?.ResetFabricProfile(playShimmerFx: false);
                SyncControls("Fabric reset to Honor Academy default.");
            }
        }

        private void OnFabricSliderChanged(float? roughness = null, float? sheen = null, float? metallic = null)
        {
            if (_suppressSliderEvents || _ctx == null || _ctx.SuppressUiEvents) return;
            _ctx.ResetPointerIdle();
            FabricStudioProfile profile = ResolveCurrentState().ToFabricProfile();
            profile.presetId = "Custom";
            if (roughness.HasValue) profile.roughness01 = roughness.Value;
            if (sheen.HasValue) profile.sheen01 = sheen.Value;
            if (metallic.HasValue) profile.metallicTrim01 = metallic.Value;

            if (_ctx.WardrobeStudioService != null)
            {
                _ctx.WardrobeStudioService.PreviewCustomFabricProfile(profile);
                _pendingSliderFlushSeconds = SliderSaveDebounceSeconds;
            }
            else
            {
                _ctx.Bridge?.SetFabricProfile(profile, playShimmerFx: false);
            }
            SyncControls();
        }

        private void OnLayerCycleClicked(WardrobeLayerSlot slot)
        {
            _ctx.ResetPointerIdle();
            BuiltInAccessoryId[] options = SlotOptions[slot];
            BuiltInAccessoryId current = GetSlotBuiltInId(ResolveCurrentState(), slot);
            int idx = Array.IndexOf(options, current);
            BuiltInAccessoryId next = options[(idx + 1) % options.Length];

            if (_ctx.WardrobeStudioService != null)
            {
                _ctx.WardrobeStudioService.SelectBuiltInLayer(slot, next, playShimmerFx: next != BuiltInAccessoryId.None);
            }
            else
            {
                _ctx.Bridge?.SetModularAccessory(
                    WardrobeStudioCatalog.ToLayerSlotString(slot),
                    WardrobeStudioCatalog.ToAccessoryIdString(next),
                    playShimmerFx: next != BuiltInAccessoryId.None);
                SyncControls();
            }
        }

        private async Task OnImportLayerGlbClickedAsync(WardrobeLayerSlot slot)
        {
            _ctx.ResetPointerIdle();
            if (_ctx.IsShutdown || _ctx.WindowAdapter == null) return;

            string path = _ctx.WindowAdapter.OpenFileDialog(
                $"Import {slot} Modular Accessory (.glb)",
                "glTF Binary (*.glb)|*.glb",
                "glb");
            if (string.IsNullOrWhiteSpace(path)) return;

            SyncControls($"Importing {slot} .glb...");
            try
            {
                ModularAccessoryLoadResult res = _ctx.WardrobeStudioService != null
                    ? await _ctx.WardrobeStudioService.ImportCustomGlbLayerAsync(slot, path, _ctx.ShutdownToken)
                    : (_ctx.Bridge != null
                        ? await _ctx.Bridge.ImportModularGlbAccessoryAsync(slot, path, _ctx.ShutdownToken)
                        : ModularAccessoryLoadResult.Fail(slot, "Wardrobe bridge unavailable."));

                if (_ctx.IsShutdown || _ctx.View == null) return;
                SyncControls(res.Success ? $"Equipped {slot}: {res.DisplayName}" : $"Import failed: {res.ErrorMessage}");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View != null)
                {
                    SyncControls($"Import failed: {ex.Message}");
                }
            }
        }

        private void OnClearLayerClicked(WardrobeLayerSlot slot)
        {
            _ctx.ResetPointerIdle();
            if (_ctx.WardrobeStudioService != null)
            {
                _ctx.WardrobeStudioService.ClearLayer(slot);
            }
            else
            {
                _ctx.Bridge?.ClearModularAccessory(WardrobeStudioCatalog.ToLayerSlotString(slot));
                SyncControls($"Cleared {slot} layer.");
            }
        }

        private void OnToggleDeskChairCollidersClicked()
        {
            _ctx.ResetPointerIdle();
            bool next = !ResolveCurrentState().deskChairCollidersEnabled;
            if (_ctx.WardrobeStudioService != null)
            {
                _ctx.WardrobeStudioService.SetDeskChairCollidersEnabled(next);
            }
            else
            {
                _ctx.Bridge?.SetDeskChairCollidersEnabled(next);
                SyncControls();
            }
        }

        private void ApplyProfile(FabricStudioProfile profile)
        {
            if (_ctx.WardrobeStudioService != null)
            {
                _ctx.WardrobeStudioService.ApplyCustomFabricProfile(profile, playShimmerFx: false);
            }
            else
            {
                _ctx.Bridge?.SetFabricProfile(profile, playShimmerFx: false);
                SyncControls();
            }
        }

        private static void HighlightTintSwatches(Dictionary<string, Button> swatches, string activeHex)
        {
            if (swatches == null) return;
            foreach (KeyValuePair<string, Button> kvp in swatches)
            {
                if (kvp.Value == null) continue;
                bool selected = string.Equals(kvp.Key, activeHex, StringComparison.OrdinalIgnoreCase);
                TextMeshProUGUI lbl = kvp.Value.GetComponentInChildren<TextMeshProUGUI>(true);
                if (lbl != null)
                {
                    lbl.fontStyle = selected ? FontStyles.Bold | FontStyles.Underline : FontStyles.Bold;
                }
            }
        }

        private WardrobeStudioStateDto ResolveCurrentState()
        {
            if (_ctx?.WardrobeStudioService != null)
            {
                return _ctx.WardrobeStudioService.CurrentState;
            }
            MiyukiWardrobeController w = _ctx?.Bridge?.WardrobeController;
            if (w != null)
            {
                FabricStudioProfile fp = w.ActiveFabricProfile;
                return new WardrobeStudioStateDto
                {
                    fabricPresetId = fp.presetId,
                    weaveMode = fp.weaveMode,
                    primaryTintHex = fp.primaryTintHex,
                    accentTintHex = fp.accentTintHex,
                    roughness01 = fp.roughness01,
                    sheen01 = fp.sheen01,
                    metallicTrim01 = fp.metallicTrim01,
                    eyewearId = WardrobeStudioCatalog.ToAccessoryIdString(w.ModularLayers.GetActiveBuiltIn(WardrobeLayerSlot.Eyewear)),
                    headwearId = WardrobeStudioCatalog.ToAccessoryIdString(w.ModularLayers.GetActiveBuiltIn(WardrobeLayerSlot.Headwear)),
                    neckwearId = WardrobeStudioCatalog.ToAccessoryIdString(w.ModularLayers.GetActiveBuiltIn(WardrobeLayerSlot.Neckwear)),
                    shouldersId = WardrobeStudioCatalog.ToAccessoryIdString(w.ModularLayers.GetActiveBuiltIn(WardrobeLayerSlot.Shoulders)),
                    deskChairCollidersEnabled = w.DeskChairCollidersEnabled
                };
            }
            return WardrobeStudioStateDto.CreateDefault();
        }

        private static BuiltInAccessoryId GetSlotBuiltInId(WardrobeStudioStateDto state, WardrobeLayerSlot slot)
        {
            if (state == null) return BuiltInAccessoryId.None;
            string raw = slot switch
            {
                WardrobeLayerSlot.Eyewear => state.eyewearId,
                WardrobeLayerSlot.Headwear => state.headwearId,
                WardrobeLayerSlot.Neckwear => state.neckwearId,
                _ => state.shouldersId
            };
            return WardrobeStudioCatalog.NormalizeAccessoryForSlot(slot, raw);
        }
    }
}
