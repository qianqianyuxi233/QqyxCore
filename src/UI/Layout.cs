using UnityEngine;
using UnityEngine.EventSystems;

namespace QqyxCore.UI;

internal sealed partial class PanelHost {
    private float Scale {
        get {
            float bottomReserve = Mathf.Clamp(root.rect.height * 0.14f, 82f, 152f);
            return Mathf.Clamp(Mathf.Min(
                (root.rect.width - Padding * 2f) / Width,
                (root.rect.height - bottomReserve - Padding * 2f) / WindowHeight), .42f, 1f);
        }
    }

    private void Layout() {
        float scale = Scale;
        float w = root.rect.width, h = root.rect.height;
        float bottomReserve = Mathf.Clamp(h * 0.14f, 82f, 152f);
        float safeMaxY = Mathf.Max(Padding, h - bottomReserve - WindowHeight * scale);
        float left = Padding + (w - BadgeW * scale - Padding * 2f) * Mathf.Clamp01(normalized.x);
        float top = Padding + (h - BadgeH * scale - Padding * 2f) * Mathf.Clamp01(normalized.y);
        float below = top + BadgeH * scale + 8f;
        float popY = below + WindowHeight * scale <= h - bottomReserve
            ? below
            : Mathf.Max(Padding, top - 8f - WindowHeight * scale);
        if (popY > safeMaxY)
            popY = Mathf.Clamp((h - bottomReserve - WindowHeight * scale) * 0.5f, Padding, safeMaxY);
        float popX = left + (BadgeW - Width) * scale * 0.5f;
        if (hasPanelPosition) {
            popX = Padding + Mathf.Max(0f, w - Width * scale - 2f * Padding) * Mathf.Clamp01(panelPosition.x);
            popY = Padding + Mathf.Max(0f, h - WindowHeight * scale - 2f * Padding) * Mathf.Clamp01(panelPosition.y);
        }
        PanelSkin.At(badge, left, top, BadgeW, BadgeH);
        PanelSkin.At(panel, Mathf.Clamp(popX, Padding, Mathf.Max(Padding, w - Width * scale - Padding)),
            Mathf.Clamp(popY, Padding, Mathf.Max(Padding, h - WindowHeight * scale - Padding)), Width, WindowHeight);
        badge.localScale = panel.localScale = new Vector3(scale, scale, 1);
    }

    private void AddDragTarget(RectTransform hit, RectTransform window) {
        var drag = hit.gameObject.AddComponent<PanelDrag>();
        drag.Begin = e => BeginDrag(window, e);
        drag.Move = MoveDrag;
        drag.End = EndDrag;
    }

    private bool BeginDrag(RectTransform window, PointerEventData e) {
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(root, e.pressPosition, e.pressEventCamera, out dragPress))
            return false;
        dragWindow = window;
        dragStart = window.anchoredPosition;
        return true;
    }

    private void MoveDrag(PointerEventData e) {
        if (dragWindow == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(root, e.position, e.pressEventCamera, out var local))
            return;
        Vector2 desired = dragStart + local - dragPress;
        var rect = root.rect;
        float s = Scale;
        bool movingPanel = dragWindow == panel;
        float travelX = Mathf.Max(1, rect.width - (movingPanel ? Width : BadgeW) * s - 2 * Padding);
        float travelY = Mathf.Max(1, rect.height - (movingPanel ? WindowHeight : BadgeH) * s - 2 * Padding);
        var position = new Vector2(Mathf.Clamp01((desired.x - Padding) / travelX), Mathf.Clamp01((-desired.y - Padding) / travelY));
        if (movingPanel) { hasPanelPosition = true; panelPosition = position; } else
            normalized = position;
        Layout();
    }

    private void EndDrag() {
        if (dragWindow == panel && hasPanelPosition) {
            PlayerPrefs.SetFloat(PanelX, panelPosition.x);
            PlayerPrefs.SetFloat(PanelY, panelPosition.y);
        } else if (dragWindow == badge) {
            badgeDragReleaseFrame = Time.frameCount;
            PlayerPrefs.SetFloat(PositionX, normalized.x);
            PlayerPrefs.SetFloat(PositionY, normalized.y);
        }
        PlayerPrefs.Save();
        dragWindow = null;
    }

}
