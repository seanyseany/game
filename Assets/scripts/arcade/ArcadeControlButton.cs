using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class ArcadeControlButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    private static readonly Dictionary<KeyCode, ArcadeControlButton> ActiveButtons = new Dictionary<KeyCode, ArcadeControlButton>(2);

    [SerializeField] private KeyCode key = KeyCode.Space;

    private Button button;
    private ButtonPressScale feedback;
    private int? pointerId;
    private bool touchPressPending;
    private int inputFrame = -1;
    private bool previousKeyboardHeld;
    private bool touchHeld;
    private bool held;
    private bool pressed;
    private bool released;

    private void Awake()
    {
        button = GetComponent<Button>();
        feedback = new ButtonPressScale(transform, hitGraphic: button.targetGraphic);
    }

    private void OnEnable() => ActiveButtons[key] = this;

    private void OnDisable()
    {
        if (ActiveButtons.TryGetValue(key, out ArcadeControlButton active) && active == this)
            ActiveButtons.Remove(key);
        CancelTouch();
        inputFrame = -1;
        previousKeyboardHeld = touchHeld = held = pressed = released = false;
    }

    private void LateUpdate()
    {
        if (button.IsInteractable() && (pointerId.HasValue || Input.GetKey(key))) feedback.Begin();
        else feedback.End();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!isActiveAndEnabled || !button.IsInteractable() || pointerId.HasValue ||
            eventData.button != PointerEventData.InputButton.Left) return;

        pointerId = eventData.pointerId;
        touchPressPending = true;
        feedback.Begin();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || pointerId != eventData.pointerId) return;
        pointerId = null;
        if (!Input.GetKey(key)) feedback.End();
    }

    private void OnApplicationFocus(bool focused) { if (!focused) CancelTouch(); }

    private void OnApplicationPause(bool paused) { if (paused) CancelTouch(); }

    private void CancelTouch()
    {
        pointerId = null;
        touchPressPending = false;
        feedback?.End();
    }

    internal static bool GetKey(KeyCode key) => ReadFrame(key)?.held ?? Input.GetKey(key);

    internal static bool GetKeyDown(KeyCode key) => ReadFrame(key)?.pressed ?? Input.GetKeyDown(key);

    internal static bool GetKeyUp(KeyCode key) => ReadFrame(key)?.released ?? Input.GetKeyUp(key);

    private static ArcadeControlButton ReadFrame(KeyCode key)
    {
        if (!ActiveButtons.TryGetValue(key, out ArcadeControlButton button) || button == null) return null;
        button.SampleInput();
        return button;
    }

    private void SampleInput()
    {
        if (inputFrame == Time.frameCount) return;
        inputFrame = Time.frameCount;

        bool previousTouchHeld = touchHeld;
        bool keyboardHeld = Input.GetKey(key);
        // Keep a tap visible to gameplay even if both pointer events arrived in a single update.
        touchHeld = pointerId.HasValue || touchPressPending;
        held = keyboardHeld || touchHeld;
        pressed = (Input.GetKeyDown(key) && !previousTouchHeld) || (touchPressPending && !previousKeyboardHeld);
        released = !held && (previousTouchHeld || Input.GetKeyUp(key));

        touchPressPending = false;
        previousKeyboardHeld = keyboardHeld;
    }
}
