using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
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
    /// Controls the Hybrid Wardrobe &amp; External .vrm Closet modal, outfit switching,
    /// modular accessories, smart auto-attire, and cached slot thumbnail textures.
    /// </summary>
    internal sealed class WardrobeDrawerController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private readonly List<Texture2D> _wardrobeThumbnailTextures = new List<Texture2D>();
        private readonly WardrobeFabricAndLayersSection _fabricAndLayers = new WardrobeFabricAndLayersSection();

        public ActiveDrawer DrawerKind => ActiveDrawer.Wardrobe;
        public GameObject RootObject => _ctx?.View?.WardrobeModalRoot;

        /// <summary>
        /// Binds Wardrobe modal outfit, accessory, smart auto-attire, and external .vrm slot actions.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            view.WardrobeCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            DesktopUiControllerContext.BindButtonDictionary(view.WardrobeOutfitButtons, OnWardrobeOutfitClicked);
            view.WardrobeGlassesButton?.onClick.AddListener(OnToggleWardrobeGlassesClicked);
            view.WardrobeHeadphonesButton?.onClick.AddListener(OnToggleWardrobeHeadphonesClicked);
            view.WardrobeAutoAttireButton?.onClick.AddListener(OnToggleSmartAutoAttireClicked);
            view.WardrobeImportVrmButton?.onClick.AddListener(() => OnImportWardrobeSlotClickedAsync().SafeFireAndForget(nameof(OnImportWardrobeSlotClickedAsync)));
            view.WardrobeReturnBuiltInButton?.onClick.AddListener(OnReturnBuiltInWardrobeClicked);
            _fabricAndLayers.Bind(context);
        }

        public void OnActivated()
        {
            UpdateWardrobeControls();
            _fabricAndLayers.SyncControls();
            RebuildWardrobeSlotsList();
            _ctx?.View?.WardrobeModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState()
        {
            UpdateWardrobeControls();
            _fabricAndLayers.SyncControls();
        }
        public void Tick(float dt) => _fabricAndLayers.Tick(dt);

        /// <summary>
        /// Releases all dynamically loaded wardrobe slot thumbnail textures.
        /// </summary>
        public void Dispose()
        {
            _fabricAndLayers.Dispose();
            DisposeWardrobeThumbnailTextures();
        }

        public void HandleWardrobeChanged(WardrobeChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            if (_ctx.DesktopSettings != null && _ctx.Bridge?.WardrobeController != null)
            {
                _ctx.Bridge.WardrobeController.WriteToSettings(_ctx.DesktopSettings);
                _ctx.SaveDesktopSettings();
            }
            UpdateWardrobeControls();
        }

        public void HandleStudioAvatarChanged(AvatarChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            if (_ctx.DesktopSettings != null && _ctx.AvatarLoader is VrmRuntimeAvatarLoader slotLoader)
            {
                _ctx.DesktopSettings.activeWardrobeSlotId = slotLoader.IsCustomAvatarActive
                    ? slotLoader.ActiveWardrobeSlotId
                    : string.Empty;
                _ctx.SaveDesktopSettings();
            }
            UpdateWardrobeControls();
            if (_ctx.View.WardrobeModalRoot != null && _ctx.View.WardrobeModalRoot.activeSelf)
            {
                RebuildWardrobeSlotsList();
            }
        }

        public void UpdateWardrobeControls(bool preserveStatusText = false)
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            MiyukiWardrobeController wardrobe = _ctx.Bridge?.WardrobeController;
            MiyukiOutfitId outfit = wardrobe != null
                ? wardrobe.CurrentOutfit
                : MiyukiWardrobeController.ParseOutfitId(_ctx.DesktopSettings?.activeOutfitId);
            string activeKey = MiyukiWardrobeController.ToOutfitKey(outfit);
            bool customActive = _ctx.AvatarLoader != null && _ctx.AvatarLoader.IsCustomAvatarActive;

            foreach (var kvp in view.WardrobeOutfitButtons)
            {
                bool selected = !customActive && string.Equals(kvp.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = selected ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
                TextMeshProUGUI lbl = kvp.Value != null ? kvp.Value.GetComponentInChildren<TextMeshProUGUI>(true) : null;
                if (lbl != null) lbl.color = selected ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary;
            }

            bool glassesOn = wardrobe != null ? wardrobe.GlassesEnabled : (_ctx.DesktopSettings != null && _ctx.DesktopSettings.accessoryGlassesEnabled);
            bool phonesOn = wardrobe != null ? wardrobe.HeadphonesEnabled : (_ctx.DesktopSettings != null && _ctx.DesktopSettings.accessoryHeadphonesEnabled);
            bool autoOn = wardrobe != null ? wardrobe.SmartAutoAttireEnabled : (_ctx.DesktopSettings != null && _ctx.DesktopSettings.smartAutoAttireEnabled);

            ApplyAccessoryToggleVisual(view.WardrobeGlassesButton, view.WardrobeGlassesLabel, glassesOn, "Study Glasses: On", "Study Glasses: Off", DesktopUiTheme.TextPrimary);
            ApplyAccessoryToggleVisual(view.WardrobeHeadphonesButton, view.WardrobeHeadphonesLabel, phonesOn, "Headphones: On", "Headphones: Off", DesktopUiTheme.TextPrimary);
            ApplyAccessoryToggleVisual(view.WardrobeAutoAttireButton, view.WardrobeAutoAttireLabel, autoOn, "Smart Auto-Attire: On", "Smart Auto-Attire: Off", DesktopUiTheme.AccentCyan, DesktopUiTheme.AccentEmerald);

            if (!preserveStatusText && view.WardrobeStatusText != null)
            {
                if (customActive)
                {
                    string activeLabel = Path.GetFileName(_ctx.AvatarLoader.ActiveModelPath);
                    view.WardrobeStatusText.text = $"Active: External .vrm ({activeLabel})";
                }
                else
                {
                    view.WardrobeStatusText.text = $"Active: {MiyukiWardrobeController.ToOutfitDisplayName(outfit)} (Built-in)";
                }
            }
        }

        private static void ApplyAccessoryToggleVisual(
            Button button,
            TextMeshProUGUI label,
            bool isOn,
            string onText,
            string offText,
            Color offColor,
            Color? onColorOverride = null)
        {
            if (label != null)
            {
                label.text = isOn ? onText : offText;
                label.color = isOn ? (onColorOverride ?? DesktopUiTheme.AccentCyan) : offColor;
            }
            Image img = button != null ? button.GetComponent<Image>() : null;
            if (img != null) img.color = isOn ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
        }

        private void OnWardrobeOutfitClicked(string outfitKey)
        {
            _ctx.ResetPointerIdle();
            if (_ctx.AvatarLoader != null && _ctx.AvatarLoader.IsCustomAvatarActive)
            {
                if (_ctx.AvatarLoader is VrmRuntimeAvatarLoader slotLoader) slotLoader.ReturnToBuiltInWardrobe();
                else _ctx.AvatarLoader.ResetToDefaultAvatar();
            }

            if (_ctx.DesktopSettings != null) _ctx.DesktopSettings.activeWardrobeSlotId = string.Empty;

            MiyukiWardrobeController wardrobe = _ctx.Bridge?.WardrobeController;
            if (wardrobe != null)
            {
                wardrobe.SetOutfit(outfitKey, playShimmerFx: true);
                wardrobe.WriteToSettings(_ctx.DesktopSettings);
            }
            else if (_ctx.DesktopSettings != null)
            {
                _ctx.DesktopSettings.activeOutfitId = outfitKey;
            }
            _ctx.SaveDesktopSettings();
            UpdateWardrobeControls();
            if (_ctx.View?.WardrobeModalRoot != null && _ctx.View.WardrobeModalRoot.activeSelf)
            {
                RebuildWardrobeSlotsList();
            }
        }

        private void OnToggleWardrobeGlassesClicked()
        {
            _ctx.ResetPointerIdle();
            MiyukiWardrobeController wardrobe = _ctx.Bridge?.WardrobeController;
            bool next = wardrobe != null ? !wardrobe.GlassesEnabled : !(_ctx.DesktopSettings != null && _ctx.DesktopSettings.accessoryGlassesEnabled);
            if (wardrobe != null)
            {
                wardrobe.SetGlassesEnabled(next, playShimmerFx: false);
                wardrobe.WriteToSettings(_ctx.DesktopSettings);
            }
            else if (_ctx.DesktopSettings != null)
            {
                _ctx.DesktopSettings.accessoryGlassesEnabled = next;
            }
            _ctx.SaveDesktopSettings();
            UpdateWardrobeControls();
        }

        private void OnToggleWardrobeHeadphonesClicked()
        {
            _ctx.ResetPointerIdle();
            MiyukiWardrobeController wardrobe = _ctx.Bridge?.WardrobeController;
            bool next = wardrobe != null ? !wardrobe.HeadphonesEnabled : !(_ctx.DesktopSettings != null && _ctx.DesktopSettings.accessoryHeadphonesEnabled);
            if (wardrobe != null)
            {
                wardrobe.SetHeadphonesEnabled(next, playShimmerFx: false);
                wardrobe.WriteToSettings(_ctx.DesktopSettings);
            }
            else if (_ctx.DesktopSettings != null)
            {
                _ctx.DesktopSettings.accessoryHeadphonesEnabled = next;
            }
            _ctx.SaveDesktopSettings();
            UpdateWardrobeControls();
        }

        private void OnToggleSmartAutoAttireClicked()
        {
            _ctx.ResetPointerIdle();
            MiyukiWardrobeController wardrobe = _ctx.Bridge?.WardrobeController;
            bool next = wardrobe != null ? !wardrobe.SmartAutoAttireEnabled : !(_ctx.DesktopSettings != null && _ctx.DesktopSettings.smartAutoAttireEnabled);
            if (wardrobe != null)
            {
                wardrobe.SetSmartAutoAttireEnabled(next, evaluateNow: true);
                wardrobe.WriteToSettings(_ctx.DesktopSettings);
            }
            else if (_ctx.DesktopSettings != null)
            {
                _ctx.DesktopSettings.smartAutoAttireEnabled = next;
            }
            _ctx.SaveDesktopSettings();
            UpdateWardrobeControls();
        }

        private async Task OnImportWardrobeSlotClickedAsync()
        {
            _ctx.ResetPointerIdle();
            if (_ctx.IsShutdown || _ctx.WindowAdapter == null) return;
            if (!(_ctx.AvatarLoader is VrmRuntimeAvatarLoader slotLoader))
            {
                if (_ctx.View?.WardrobeStatusText != null) _ctx.View.WardrobeStatusText.text = "External .vrm slot storage unavailable.";
                return;
            }

            string path = _ctx.WindowAdapter.OpenFileDialog(
                "Import External .vrm Outfit",
                "VRM Models (*.vrm)|*.vrm|All Files (*.*)|*.*",
                "vrm");
            if (string.IsNullOrWhiteSpace(path)) return;

            if (_ctx.View?.WardrobeStatusText != null) _ctx.View.WardrobeStatusText.text = "Importing .vrm outfit slot...";

            bool statusSet = false;
            try
            {
                AvatarLoadResult result = await slotLoader.ImportWardrobeSlotAsync(path, displayName: null, activateImmediately: true, cancellationToken: _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return;
                if (result.Success)
                {
                    if (_ctx.DesktopSettings != null)
                    {
                        _ctx.DesktopSettings.activeWardrobeSlotId = slotLoader.ActiveWardrobeSlotId;
                        _ctx.SaveDesktopSettings();
                    }
                    _ctx.Bridge?.WardrobeController?.TriggerFrostShimmerFx();
                    if (_ctx.View.WardrobeStatusText != null)
                    {
                        _ctx.View.WardrobeStatusText.text = $"Equipped external .vrm: {Path.GetFileNameWithoutExtension(path)}";
                        statusSet = true;
                    }
                }
                else if (_ctx.View.WardrobeStatusText != null)
                {
                    _ctx.View.WardrobeStatusText.text = $"Import failed: {result.ErrorMessage}";
                    statusSet = true;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View?.WardrobeStatusText != null)
                {
                    _ctx.View.WardrobeStatusText.text = $"Import failed: {ex.Message}";
                    statusSet = true;
                }
            }

            if (_ctx.IsShutdown || _ctx.View == null) return;
            UpdateWardrobeControls(preserveStatusText: statusSet);
            if (_ctx.View.WardrobeModalRoot != null && _ctx.View.WardrobeModalRoot.activeSelf)
            {
                RebuildWardrobeSlotsList();
            }
        }

        private void OnReturnBuiltInWardrobeClicked()
        {
            _ctx.ResetPointerIdle();
            if (_ctx.AvatarLoader is VrmRuntimeAvatarLoader slotLoader) slotLoader.ReturnToBuiltInWardrobe();
            else _ctx.AvatarLoader?.ResetToDefaultAvatar();

            if (_ctx.DesktopSettings != null)
            {
                _ctx.DesktopSettings.activeWardrobeSlotId = string.Empty;
                _ctx.SaveDesktopSettings();
            }

            _ctx.Bridge?.WardrobeController?.ApplyWardrobeVisibilityImmediate();
            _ctx.Bridge?.WardrobeController?.TriggerFrostShimmerFx();
            UpdateWardrobeControls();
            if (_ctx.View?.WardrobeModalRoot != null && _ctx.View.WardrobeModalRoot.activeSelf)
            {
                RebuildWardrobeSlotsList();
            }
        }

        private void RebuildWardrobeSlotsList()
        {
            DesktopUiView view = _ctx?.View;
            if (view?.WardrobeSlotsContent == null) return;
            DisposeWardrobeThumbnailTextures();
            DesktopUiControllerContext.ClearChildren(view.WardrobeSlotsContent);

            VrmRuntimeAvatarLoader slotLoader = _ctx.AvatarLoader as VrmRuntimeAvatarLoader;
            if (slotLoader == null || slotLoader.WardrobeSlots.Count == 0)
            {
                TextMeshProUGUI emptyTxt = DesktopUiTheme.CreateText(
                    "EmptyWardrobeSlots",
                    view.WardrobeSlotsContent,
                    _ctx.Theme,
                    "No external .vrm slots saved yet. Click '+ Import .vrm' above.",
                    10f,
                    DesktopUiTheme.TextMuted,
                    TextAlignmentOptions.MidlineLeft);
                emptyTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
                return;
            }

            IReadOnlyList<WardrobeSlotEntry> slots = slotLoader.WardrobeSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                WardrobeSlotEntry slot = slots[i];
                string capturedSlotId = slot.slotId;
                bool isActive = slotLoader.IsCustomAvatarActive &&
                                string.Equals(slotLoader.ActiveWardrobeSlotId, capturedSlotId, StringComparison.OrdinalIgnoreCase);

                RectTransform row = DesktopUiTheme.CreateRow($"WardrobeSlot_{i}", view.WardrobeSlotsContent, 6f, 40f);
                Image rowBg = row.gameObject.AddComponent<Image>();
                rowBg.color = isActive ? DesktopUiTheme.ButtonActiveBg : new Color(0.08f, 0.11f, 0.20f, 0.72f);

                var rowLe = row.gameObject.AddComponent<LayoutElement>();
                rowLe.preferredHeight = 40f;
                rowLe.minHeight = 40f;

                var thumbGo = new GameObject("Thumb", typeof(RectTransform), typeof(RawImage));
                thumbGo.transform.SetParent(row, false);
                var thumbLe = thumbGo.AddComponent<LayoutElement>();
                thumbLe.preferredWidth = 34f;
                thumbLe.preferredHeight = 34f;
                RawImage thumbImg = thumbGo.GetComponent<RawImage>();
                Texture2D thumbTex = slotLoader.LoadSlotThumbnailTexture(slot);
                if (thumbTex != null)
                {
                    _wardrobeThumbnailTextures.Add(thumbTex);
                    thumbImg.texture = thumbTex;
                    thumbImg.color = Color.white;
                }
                else
                {
                    thumbImg.color = DesktopUiTheme.AccentCyanSoft;
                }

                TMP_InputField nameInput = DesktopUiTheme.CreateInputField($"SlotName_{i}", row, _ctx.Theme, "Slot name", 10f, false, 26f);
                nameInput.text = slot.displayName;
                nameInput.onEndEdit.AddListener(newName =>
                {
                    string trimmed = newName != null ? newName.Trim() : string.Empty;
                    if (!string.IsNullOrWhiteSpace(trimmed))
                    {
                        if (!string.Equals(trimmed, slot.displayName, StringComparison.Ordinal))
                        {
                            slotLoader.RenameWardrobeSlot(capturedSlotId, trimmed);
                        }
                        if (!string.Equals(nameInput.text, trimmed, StringComparison.Ordinal))
                        {
                            nameInput.SetTextWithoutNotify(trimmed);
                        }
                    }
                    else
                    {
                        nameInput.SetTextWithoutNotify(slot.displayName);
                    }
                });

                Button equipBtn = DesktopUiTheme.CreateButton(
                    $"EquipSlot_{i}",
                    row,
                    _ctx.Theme,
                    isActive ? "Active" : "Equip",
                    isActive ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    isActive ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentCyan,
                    10f,
                    50f,
                    26f,
                    false,
                    out _);
                equipBtn.onClick.AddListener(() => OnEquipWardrobeSlotClickedAsync(slotLoader, capturedSlotId).SafeFireAndForget(nameof(OnEquipWardrobeSlotClickedAsync)));

                Button delBtn = DesktopUiTheme.CreateButton($"DelSlot_{i}", row, _ctx.Theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 24f, 26f, true, out _);
                delBtn.onClick.AddListener(() =>
                {
                    _ctx.ResetPointerIdle();
                    slotLoader.DeleteWardrobeSlot(capturedSlotId);
                    if (_ctx.DesktopSettings != null &&
                        string.Equals(_ctx.DesktopSettings.activeWardrobeSlotId, capturedSlotId, StringComparison.OrdinalIgnoreCase))
                    {
                        _ctx.DesktopSettings.activeWardrobeSlotId = string.Empty;
                        _ctx.SaveDesktopSettings();
                    }
                    UpdateWardrobeControls();
                    RebuildWardrobeSlotsList();
                });
            }
        }

        private async Task OnEquipWardrobeSlotClickedAsync(VrmRuntimeAvatarLoader slotLoader, string slotId)
        {
            _ctx.ResetPointerIdle();
            if (_ctx.IsShutdown || slotLoader == null || string.IsNullOrWhiteSpace(slotId)) return;

            bool statusSet = false;
            try
            {
                AvatarLoadResult result = await slotLoader.ActivateWardrobeSlotAsync(slotId, _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return;
                if (result.Success)
                {
                    if (_ctx.DesktopSettings != null)
                    {
                        _ctx.DesktopSettings.activeWardrobeSlotId = slotId;
                        _ctx.SaveDesktopSettings();
                    }
                    _ctx.Bridge?.WardrobeController?.TriggerFrostShimmerFx();
                    if (_ctx.View.WardrobeStatusText != null)
                    {
                        _ctx.View.WardrobeStatusText.text = $"Equipped external .vrm: {Path.GetFileName(result.ActivePath)}";
                        statusSet = true;
                    }
                }
                else if (_ctx.View.WardrobeStatusText != null)
                {
                    _ctx.View.WardrobeStatusText.text = $"Load failed: {result.ErrorMessage}";
                    statusSet = true;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View?.WardrobeStatusText != null)
                {
                    _ctx.View.WardrobeStatusText.text = $"Load failed: {ex.Message}";
                    statusSet = true;
                }
            }

            if (_ctx.IsShutdown || _ctx.View == null) return;
            UpdateWardrobeControls(preserveStatusText: statusSet);
            RebuildWardrobeSlotsList();
        }

        private void DisposeWardrobeThumbnailTextures()
        {
            for (int i = 0; i < _wardrobeThumbnailTextures.Count; i++)
            {
                if (_wardrobeThumbnailTextures[i] != null)
                {
                    DesktopUiControllerContext.DestroyObjectSafe(_wardrobeThumbnailTextures[i]);
                }
            }
            _wardrobeThumbnailTextures.Clear();
        }
    }
}
