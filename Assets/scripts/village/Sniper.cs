using System.Collections;
using System.Collections.Generic;
using TMPro;
using Tycoon;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Image))]
public sealed class Sniper : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler,
    IInitializePotentialDragHandler, ICancelHandler
{
    private static readonly int Aim = Animator.StringToHash("aim");
    private static readonly int Fire = Animator.StringToHash("fire");
    private static Sniper activeSniper;
    private static int lastReleaseFrame = -1;

    [SerializeField] private MutantTrigger mutantTrigger;
    [SerializeField] private Button sniperIcon;
    [SerializeField] private GameObject huntStatus;
    [SerializeField] private Image mutantIcon;
    [SerializeField] private TMP_Text mutantCountLabel;
    [SerializeField] private TMP_Text ammoLabel;
    [SerializeField] private GameObject sniperHandlePrefab;

    private readonly List<Collider2D> overlaps = new List<Collider2D>(16);
    private readonly ContactFilter2D shotFilter = new ContactFilter2D { useTriggers = true };
    private Image inputSurface;
    private GameObject handle;
    private Collider2D handleSurface;
    private Collider2D shotArea;
    private Animator animator;
    private Camera worldCamera;
    private int? pointerId;
    private bool firing;
    private Coroutine closing;

    public static bool BlocksVillageInput => activeSniper != null || lastReleaseFrame == Time.frameCount;

    private void Awake()
    {
        inputSurface = GetComponent<Image>();
        inputSurface.raycastTarget = false;
    }

    private void OnEnable()
    {
        if (sniperIcon != null)
        {
            sniperIcon.onClick.AddListener(ToggleSniper);
            sniperIcon.gameObject.SetActive(true);
        }
        if (mutantTrigger != null)
        {
            mutantTrigger.Changed += RefreshHuntStatus;
            if (mutantIcon != null && mutantTrigger.MutantSprite != null)
                mutantIcon.sprite = mutantTrigger.MutantSprite;
        }
        RefreshHuntStatus();
    }

    private void OnDisable()
    {
        if (sniperIcon != null)
        {
            sniperIcon.onClick.RemoveListener(ToggleSniper);
            sniperIcon.gameObject.SetActive(false);
        }
        if (mutantTrigger != null) mutantTrigger.Changed -= RefreshHuntStatus;
        EndSniper();
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus && pointerId.HasValue) EndSniper();
    }

    private void RefreshHuntStatus()
    {
        if (mutantTrigger == null) return;
        if (mutantCountLabel != null)
            mutantCountLabel.SetText("{0}/{1}", mutantTrigger.MutantsRemaining, mutantTrigger.TotalMutants);
        if (ammoLabel != null)
            ammoLabel.SetText("AMMO {0}", mutantTrigger.ShotsRemaining);

        if (!mutantTrigger.CanContinueHunt && activeSniper == this && !firing && closing == null)
        {
            if (pointerId.HasValue) RemoveHandle();
            else EndSniper();
        }
    }

    private void ToggleSniper()
    {
        if (activeSniper == this)
        {
            EndSniper();
            return;
        }
        if (activeSniper != null || mutantTrigger == null || sniperHandlePrefab == null)
            return;

        worldCamera = Camera.main;
        if (worldCamera == null) return;
        if (!mutantTrigger.CanContinueHunt && !mutantTrigger.TryTrigger()) return;

        handle = Instantiate(sniperHandlePrefab);
        handleSurface = handle.GetComponent<Collider2D>();
        animator = handle.GetComponentInChildren<Animator>();
        shotArea = animator != null ? animator.GetComponent<Collider2D>() : null;
        if (handleSurface == null || shotArea == null)
        {
            EndSniper();
            return;
        }

        MoveHandle(worldCamera.pixelRect.center);
        activeSniper = this;
        inputSurface.raycastTarget = true;
        if (huntStatus != null) huntStatus.SetActive(true);
        RefreshHuntStatus();
    }

    public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || handle == null || closing != null ||
            pointerId.HasValue || !mutantTrigger.CanSnipe)
            return;

        pointerId = eventData.pointerId;
        MoveHandle(eventData.position);
        animator.ResetTrigger(Fire);
        animator.SetTrigger(Aim);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (pointerId == eventData.pointerId && handle != null) MoveHandle(eventData.position);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || pointerId != eventData.pointerId)
            return;

        pointerId = null;
        if (handle == null || !mutantTrigger.CanSnipe)
        {
            EndSniper();
            return;
        }
        MoveHandle(eventData.position);
        animator.ResetTrigger(Aim);
        animator.SetTrigger(Fire);
        Physics2D.SyncTransforms();
        shotArea.Overlap(shotFilter, overlaps);
        firing = true;
        mutantTrigger.Fire(overlaps);
        firing = false;
        overlaps.Clear();

        if (!mutantTrigger.CanContinueHunt) closing = StartCoroutine(CloseAfterFire());
    }

    public void OnCancel(BaseEventData eventData) => EndSniper();

    private void MoveHandle(Vector2 screenPoint)
    {
        Vector3 worldPoint = DeliveryView.WorldPoint(screenPoint, handle.transform.position.z, worldCamera);
        Vector3 centerOffset = handleSurface.transform.TransformVector(handleSurface.offset);
        handle.transform.position = worldPoint - centerOffset;
    }

    private IEnumerator CloseAfterFire()
    {
        yield return null;
        yield return new WaitForSecondsRealtime(animator.GetCurrentAnimatorStateInfo(0).length);
        closing = null;
        EndSniper();
    }

    private void EndSniper()
    {
        if (closing != null) StopCoroutine(closing);
        closing = null;
        pointerId = null;
        if (inputSurface != null) inputSurface.raycastTarget = false;
        if (huntStatus != null) huntStatus.SetActive(false);
        if (activeSniper == this)
        {
            activeSniper = null;
            lastReleaseFrame = Time.frameCount;
        }
        RemoveHandle();
    }

    private void RemoveHandle()
    {
        if (handle != null)
        {
            handle.SetActive(false);
            Destroy(handle);
        }
        handle = null;
        handleSurface = null;
        shotArea = null;
        animator = null;
    }
}
