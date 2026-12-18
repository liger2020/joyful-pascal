using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Layout helpers for Studio HUD corner stacks, bottom-center overlay stacking,
    /// and canvas-clamped hover tooltips. Strictly free of Win32 P/Invoke.
    /// </summary>
    internal static class StudioHudLayoutHelper
    {
        internal static void BuildHudLayoutStacks(
            RectTransform contentRoot,
            DesktopUiView view,
            out RectTransform pomoSlot,
            out RectTransform quickPillsRow,
            out RectTransform topCenterBadgeStack)
        {
            RectTransform topLeftStack = DesktopUiTheme.CreateRect("StudioTopLeftStack", contentRoot);
            topLeftStack.anchorMin = new Vector2(0f, 1f);
            topLeftStack.anchorMax = new Vector2(0f, 1f);
            topLeftStack.pivot = new Vector2(0f, 1f);
            topLeftStack.anchoredPosition = new Vector2(0f, -18f);
            topLeftStack.sizeDelta = new Vector2(468f, 160f);
            var topLeftVlg = topLeftStack.gameObject.AddComponent<VerticalLayoutGroup>();
            topLeftVlg.padding = new RectOffset(0, 0, 0, 0);
            topLeftVlg.spacing = 10f;
            topLeftVlg.childAlignment = TextAnchor.UpperLeft;
            topLeftVlg.childControlWidth = false;
            topLeftVlg.childControlHeight = true;
            topLeftVlg.childForceExpandWidth = false;
            topLeftVlg.childForceExpandHeight = false;
            var topLeftFitter = topLeftStack.gameObject.AddComponent<ContentSizeFitter>();
            topLeftFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            topLeftFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            view.StudioTopLeftStackRect = topLeftStack;

            pomoSlot = DesktopUiTheme.CreateRect("StudioPomodoroSlot", topLeftStack);
            pomoSlot.anchorMin = new Vector2(0f, 1f);
            pomoSlot.anchorMax = new Vector2(0f, 1f);
            pomoSlot.pivot = new Vector2(0f, 1f);
            pomoSlot.sizeDelta = new Vector2(394f, 98f);
            var pomoSlotHlg = pomoSlot.gameObject.AddComponent<HorizontalLayoutGroup>();
            pomoSlotHlg.padding = new RectOffset(18, 0, 0, 0);
            pomoSlotHlg.spacing = 0f;
            pomoSlotHlg.childAlignment = TextAnchor.UpperLeft;
            pomoSlotHlg.childControlWidth = false;
            pomoSlotHlg.childControlHeight = true;
            pomoSlotHlg.childForceExpandWidth = false;
            pomoSlotHlg.childForceExpandHeight = false;
            var pomoSlotFitter = pomoSlot.gameObject.AddComponent<ContentSizeFitter>();
            pomoSlotFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            pomoSlotFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            view.StudioTopLeftPomodoroSlotRect = pomoSlot;

            quickPillsRow = DesktopUiTheme.CreateRect("StudioTopLeftQuickPillsRow", topLeftStack);
            quickPillsRow.anchorMin = new Vector2(0f, 1f);
            quickPillsRow.anchorMax = new Vector2(0f, 1f);
            quickPillsRow.pivot = new Vector2(0f, 1f);
            quickPillsRow.sizeDelta = new Vector2(468f, 30f);
            var quickPillsLe = quickPillsRow.gameObject.AddComponent<LayoutElement>();
            quickPillsLe.minHeight = 30f;
            quickPillsLe.preferredHeight = 30f;
            view.StudioTopLeftQuickPillsRect = quickPillsRow;

            topCenterBadgeStack = DesktopUiTheme.CreateRect("StudioTopCenterBadgeStack", contentRoot);
            topCenterBadgeStack.anchorMin = new Vector2(0.5f, 1f);
            topCenterBadgeStack.anchorMax = new Vector2(0.5f, 1f);
            topCenterBadgeStack.pivot = new Vector2(0.5f, 1f);
            topCenterBadgeStack.anchoredPosition = new Vector2(0f, -12f);
            topCenterBadgeStack.sizeDelta = new Vector2(360f, 100f);
            var badgeVlg = topCenterBadgeStack.gameObject.AddComponent<VerticalLayoutGroup>();
            badgeVlg.padding = new RectOffset(0, 0, 0, 0);
            badgeVlg.spacing = 6f;
            badgeVlg.childAlignment = TextAnchor.UpperCenter;
            badgeVlg.childControlWidth = false;
            badgeVlg.childControlHeight = false;
            badgeVlg.childForceExpandWidth = false;
            badgeVlg.childForceExpandHeight = false;
            var badgeFitter = topCenterBadgeStack.gameObject.AddComponent<ContentSizeFitter>();
            badgeFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            badgeFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            view.StudioTopCenterBadgeStackRect = topCenterBadgeStack;
        }

        internal static void RefreshStudioTopLeftLayout(DesktopUiView view)
        {
            if (view == null) return;
            if (view.StudioPomodoroRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(view.StudioPomodoroRect);
            if (view.StudioTopLeftPomodoroSlotRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(view.StudioTopLeftPomodoroSlotRect);
            if (view.StudioTopLeftStackRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(view.StudioTopLeftStackRect);
            if (view.StudioTopCenterBadgeStackRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(view.StudioTopCenterBadgeStackRect);
        }

        internal static void SyncStudioBottomOverlaysLayout(DesktopUiView view)
        {
            if (view == null) return;
            bool danceVisible = view.StudioDanceBarRoot != null && view.StudioDanceBarRoot.activeSelf;
            GameObject photoRoot = view.CreativeStudioView?.PhotoToolbarRoot;
            bool photoVisible = photoRoot != null && photoRoot.activeSelf;
            if (photoRoot != null)
            {
                var photoRt = photoRoot.transform as RectTransform;
                if (photoRt != null)
                {
                    float targetY = danceVisible ? 122f : 76f;
                    if (Mathf.Abs(photoRt.anchoredPosition.y - targetY) > 0.1f)
                    {
                        photoRt.anchoredPosition = new Vector2(photoRt.anchoredPosition.x, targetY);
                    }
                }
            }

            GameObject countInRoot = view.CreativeStudioView?.CountInBannerRoot;
            if (countInRoot != null)
            {
                var countRt = countInRoot.transform as RectTransform;
                if (countRt != null)
                {
                    float targetY = (danceVisible && photoVisible) ? 164f : ((danceVisible || photoVisible) ? 122f : 84f);
                    if (Mathf.Abs(countRt.anchoredPosition.y - targetY) > 0.1f)
                    {
                        countRt.anchoredPosition = new Vector2(countRt.anchoredPosition.x, targetY);
                    }
                }
            }
        }

        internal static void ShowClampedTooltip(DesktopUiView view, string text, RectTransform anchor)
        {
            if (view == null || view.TooltipRoot == null || view.TooltipRect == null ||
                view.TooltipText == null || anchor == null || view.Canvas == null)
            {
                return;
            }

            view.TooltipText.text = text ?? string.Empty;
            Vector2 pref = view.TooltipText.GetPreferredValues(view.TooltipText.text);
            float width = Mathf.Clamp(Mathf.Max(view.TooltipText.preferredWidth, pref.x) + 18f, 52f, 196f);
            const float height = 24f;
            view.TooltipRect.sizeDelta = new Vector2(width, height);

            RectTransform canvasRt = view.Canvas.transform as RectTransform;
            if (canvasRt != null)
            {
                Rect anchorRect = anchor.rect;
                Vector3 worldTop = anchor.TransformPoint(new Vector3(anchorRect.center.x, anchorRect.yMax + 14f, 0f));
                Vector2 localPos = canvasRt.InverseTransformPoint(worldTop);

                Rect cRect = canvasRt.rect;
                const float margin = 8f;
                float halfW = width * 0.5f;
                float halfH = height * 0.5f;
                if (cRect.width > width + margin * 2f)
                {
                    localPos.x = Mathf.Clamp(localPos.x, cRect.xMin + halfW + margin, cRect.xMax - halfW - margin);
                }
                if (cRect.height > height + margin * 2f)
                {
                    if (localPos.y + halfH + margin > cRect.yMax)
                    {
                        Vector3 worldBottom = anchor.TransformPoint(new Vector3(anchorRect.center.x, anchorRect.yMin - 14f, 0f));
                        localPos.y = canvasRt.InverseTransformPoint(worldBottom).y;
                    }
                    localPos.y = Mathf.Clamp(localPos.y, cRect.yMin + halfH + margin, cRect.yMax - halfH - margin);
                }
                view.TooltipRect.anchoredPosition = localPos;
            }

            view.TooltipRoot.transform.SetAsLastSibling();
            view.TooltipRoot.SetActive(true);
        }
    }
}
