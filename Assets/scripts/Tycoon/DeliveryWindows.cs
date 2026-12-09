using UnityEngine;
using System;
using System.Collections.Generic;

namespace Tycoon
{
    // Opening a window is explicit: preparing a hidden BoxIn for packing must not
    // close the store. Internal resource/receipt clicks keep their own window open.
    public static class DeliveryWindows
    {
        private static readonly List<DeliveryModal> windows = new List<DeliveryModal>();

        public static void Register(GameObject panel, Action close, BoxCollider2D outsideBoundary = null,
            GameObject opener = null)
        {
            DeliveryModal window = DeliveryModal.Track(panel);
            if (window == null) return;
            window.CloseWindow = close;
            window.OutsideBoundary = outsideBoundary;
            window.Opener = opener;
            if (!windows.Contains(window)) windows.Add(window);
        }

        internal static void Unregister(DeliveryModal window) { windows.Remove(window); }

        internal static void Open(GameObject panel)
        {
            CloseOthers(panel);
            if (panel.TryGetComponent(out DeliveryModal window))
                window.OpenedFrame = Time.frameCount;
            panel.SetActive(true);
        }

        internal static bool OpenedThisFrame(GameObject panel) =>
            panel.TryGetComponent(out DeliveryModal window) && window.OpenedFrame == Time.frameCount;

        public static void CloseAll() { CloseOthers(null); }

        public static void NotifyUiPressed(GameObject pressed) => NotifyPointerPressed(pressed, null);

        internal static void NotifyPointerPressed(GameObject pressed, Vector2? screen)
        {
            bool hasTarget = pressed != null;
            bool toolbar = hasTarget && IsToolbarButton(pressed);
            DeliveryModal pressedWindow = hasTarget ? pressed.GetComponentInParent<DeliveryModal>() : null;
            for (int i = windows.Count - 1; i >= 0; i--)
            {
                DeliveryModal window = windows[i];
                if (window == null) { windows.RemoveAt(i); continue; }

                BoxCollider2D boundary = window.OutsideBoundary;
                if (screen.HasValue && boundary != null && boundary.isActiveAndEnabled)
                {
                    bool pressedOpener = hasTarget && window.Opener != null &&
                        pressed.transform.IsChildOf(window.Opener.transform);
                    // The opening tap can still be reported by the other input path this frame.
                    if (!pressedOpener && window.OpenedFrame != Time.frameCount && !Contains(boundary, screen.Value))
                        window.CloseWindow?.Invoke();
                }
                else if (hasTarget && !toolbar && window != pressedWindow)
                {
                    window.CloseWindow?.Invoke();
                }
            }
        }

        private static bool IsToolbarButton(GameObject pressed)
        {
            // Toolbar buttons toggle on release, so their own panel handles the closing.
            return pressed.GetComponentInParent<Store>() != null || pressed.GetComponentInParent<Box>() != null ||
                pressed.GetComponentInParent<Play>() != null || pressed.GetComponentInParent<Shop>() != null;
        }

        private static bool Contains(BoxCollider2D boundary, Vector2 screen)
        {
            // Use the current transform even before the first physics step after opening.
            Transform box = boundary.transform;
            Vector2 point = box.InverseTransformPoint(DeliveryView.WorldPoint(screen, box.position.z));
            Vector2 offset = point - boundary.offset;
            Vector2 halfSize = boundary.size * 0.5f;
            return Mathf.Abs(offset.x) <= halfSize.x && Mathf.Abs(offset.y) <= halfSize.y;
        }

        private static void CloseOthers(GameObject keep)
        {
            for (int i = windows.Count - 1; i >= 0; i--)
            {
                DeliveryModal window = windows[i];
                if (window == null) { windows.RemoveAt(i); continue; }
                if (window.gameObject != keep) window.CloseWindow?.Invoke();
            }
        }
    }
}
