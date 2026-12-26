using UnityEngine;
using UnityEngine.UI;

// Route the prefab's collider through the same GraphicRaycaster as the aiming surface.
[AddComponentMenu("")]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class SniperChoiceGraphic : MaskableGraphic
{
    private BoxCollider2D hitBox;

    public void Bind(BoxCollider2D box)
    {
        hitBox = box;
        color = Color.clear;
        rectTransform.localPosition = box.offset;
        rectTransform.sizeDelta = box.size;
    }

    public override bool Raycast(Vector2 screenPoint, Camera eventCamera)
    {
        if (hitBox == null || !hitBox.isActiveAndEnabled ||
            !RectTransformUtility.ScreenPointToWorldPointInRectangle(rectTransform, screenPoint, eventCamera, out var point))
            return false;

        // The canvas can move before the next physics step, including on the opening frame.
        if (hitBox.transform.hasChanged)
        {
            Physics2D.SyncTransforms();
            hitBox.transform.hasChanged = false;
        }
        return hitBox.OverlapPoint(point) && base.Raycast(screenPoint, eventCamera);
    }
}
