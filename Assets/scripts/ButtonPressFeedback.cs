using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class ButtonPressFeedback : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
{
    private Button button;
    private ButtonPressScale effect;
    private int? pointer;

    internal static void Attach(Button button)
    {
        if (button.TryGetComponent<ButtonPressFeedback>(out _))
            return;

        var feedback = button.gameObject.AddComponent<ButtonPressFeedback>();
        feedback.button = button;
        feedback.effect = new ButtonPressScale(button.transform, hitGraphic: button.targetGraphic);
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || pointer.HasValue ||
            button == null || !button.isActiveAndEnabled || !button.IsInteractable())
            return;

        pointer = eventData.pointerId;
        effect.Begin();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && pointer == eventData.pointerId)
            Release();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (pointer == eventData.pointerId)
            Release();
    }

    private void OnDisable() => Release();
    private void OnApplicationFocus(bool focused) { if (!focused) Release(); }

    private void Release()
    {
        pointer = null;
        effect?.End();
    }
}

internal sealed class ButtonPressScale
{
    private const float PressedScale = 0.95f;

    private readonly Transform button;
    private readonly Transform[] visuals;
    private readonly Vector3[] originalPositions;
    private readonly Vector3[] originalScales;
    private readonly BoxCollider2D hitBox;
    private readonly Graphic hitGraphic;
    private Vector2 originalBoxSize;
    private Vector2 originalBoxOffset;
    private Vector4 originalPadding;
    private bool pressed;

    internal ButtonPressScale(Transform button, Transform artwork = null, Transform secondaryArtwork = null,
        Graphic hitGraphic = null)
    {
        this.button = button;
        Transform primary = artwork != null ? artwork : button;
        visuals = secondaryArtwork == null ? new[] { primary } : new[] { primary, secondaryArtwork };
        originalPositions = new Vector3[visuals.Length];
        originalScales = new Vector3[visuals.Length];
        hitBox = primary == button ? button.GetComponent<BoxCollider2D>() : null;
        this.hitGraphic = hitGraphic;
    }

    internal void Begin()
    {
        if (pressed || button == null)
            return;

        pressed = true;
        if (hitBox != null)
        {
            originalBoxSize = hitBox.size;
            originalBoxOffset = hitBox.offset;
            hitBox.size = originalBoxSize / PressedScale;
            hitBox.offset = originalBoxOffset / PressedScale;
        }
        if (hitGraphic != null)
            KeepGraphicHitArea();

        for (int i = 0; i < visuals.Length; i++)
        {
            Transform visual = visuals[i];
            if (visual == null)
                continue;

            originalPositions[i] = visual.localPosition;
            originalScales[i] = visual.localScale;
            if (visuals.Length > 1 && visual.parent != null)
            {
                Vector3 pivot = visual.parent.InverseTransformPoint(button.position);
                visual.localPosition = Vector3.LerpUnclamped(pivot, originalPositions[i], PressedScale);
            }
            visual.localScale = Vector3.Scale(originalScales[i], new Vector3(PressedScale, PressedScale, 1f));
        }
    }

    internal void End()
    {
        if (!pressed)
            return;

        pressed = false;
        if (hitBox != null)
        {
            hitBox.size = originalBoxSize;
            hitBox.offset = originalBoxOffset;
        }
        if (hitGraphic != null)
            hitGraphic.raycastPadding = originalPadding;

        for (int i = 0; i < visuals.Length; i++)
        {
            if (visuals[i] == null)
                continue;
            if (visuals.Length > 1)
                visuals[i].localPosition = originalPositions[i];
            visuals[i].localScale = originalScales[i];
        }
    }

    private void KeepGraphicHitArea()
    {
        originalPadding = hitGraphic.raycastPadding;
        Rect rect = hitGraphic.rectTransform.rect;
        Vector2 pivot = hitGraphic.rectTransform.InverseTransformPoint(button.position);
        float expansion = 1f / PressedScale - 1f;
        var distances = new Vector4(rect.xMin + originalPadding.x - pivot.x, rect.yMin + originalPadding.y - pivot.y,
            pivot.x - rect.xMax + originalPadding.z, pivot.y - rect.yMax + originalPadding.w);
        hitGraphic.raycastPadding = originalPadding + distances * expansion;
    }
}
