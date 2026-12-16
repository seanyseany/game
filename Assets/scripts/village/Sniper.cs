using System.Collections.Generic;
using Tycoon;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-600)]
[RequireComponent(typeof(Image))]
public sealed partial class Sniper : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler,
    IInitializePotentialDragHandler, ICancelHandler
{
    private static readonly int Aim = Animator.StringToHash("aim");
    private static readonly int Fire = Animator.StringToHash("fire");
    internal static Sniper Active { get; private set; }
    private static int lastReleaseFrame = -1;

    [SerializeField] private Button sniperIcon;
    [SerializeField] private GameObject sniperHandlePrefab;

    [Header("Screen Shake")]
    [SerializeField, Min(0f), Tooltip("좌우 최대 이동 거리")] private float shakeRange = 0.065f;
    [SerializeField, Min(0f), Tooltip("초당 좌우 진동 횟수")] private float shakeSpeed = 12f;
    [SerializeField, Min(0f)] private float shakeDuration = 0.16f;

    private readonly List<Collider2D> overlaps = new List<Collider2D>(16);
    private readonly ContactFilter2D shotFilter = new ContactFilter2D { useTriggers = true };
    private MutantTrigger mutantTrigger;
    private Image inputSurface;
    private GameObject handle;
    private Collider2D handleSurface;
    private BoxCollider2D aimArea;
    private Collider2D shotArea;
    private Animator animator;
    private Camera worldCamera;
    private int? pointerId;
    private SniperAim aimEffects;
    private int remainingShots;
    private double nextShotAt;
    private double shakeStartedAt = double.NegativeInfinity;
    private float cameraOffset;

    public bool CanSnipe => mutantTrigger != null && mutantTrigger.HasRevealedMutant;
    public static bool BlocksVillageInput => Active != null || lastReleaseFrame == Time.frameCount;

    internal bool CloseForUiPress(GameObject pressed)
    {
        if (pressed == null || pressed.transform.IsChildOf(transform)) return false;
        EndSniper();
        return true;
    }

    internal static bool TouchesAim(Collider2D body)
    {
        if (Active == null || body == null || !body.isActiveAndEnabled) return false;
        BoxCollider2D area = Active.aimArea;
        if (area == null || !area.isActiveAndEnabled) return false;

        ColliderDistance2D contact = area.Distance(body);
        return contact.isValid && contact.distance <= 0f;
    }

    private void Awake()
    {
        mutantTrigger = FindFirstObjectByType<MutantTrigger>();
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
    }

    private void OnDisable()
    {
        if (sniperIcon != null)
        {
            sniperIcon.onClick.RemoveListener(ToggleSniper);
            sniperIcon.gameObject.SetActive(false);
        }
        EndSniper();
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus && Active == this) EndSniper();
    }

    private void ToggleSniper()
    {
        if (Active == this)
        {
            EndSniper();
            return;
        }
        if (Active != null || mutantTrigger == null || sniperHandlePrefab == null)
            return;

        worldCamera = Camera.main;
        if (worldCamera == null) return;

        handle = Instantiate(sniperHandlePrefab);
        handleSurface = handle.GetComponent<Collider2D>();
        aimArea = handle.transform.Find("Sniper aim")?.GetComponent<BoxCollider2D>();
        aimEffects = handle.GetComponentInChildren<SniperAim>();
        animator = handle.GetComponentInChildren<Animator>();
        shotArea = animator != null ? animator.GetComponent<Collider2D>() : null;
        if (handleSurface == null || shotArea == null)
        {
            EndSniper();
            return;
        }

        MoveHandle(worldCamera.pixelRect.center);
        DeliveryRuntime.Ensure();
        Active = this;
        inputSurface.raycastTarget = true;
        ShowSelector();
    }

    public void OnInitializePotentialDrag(PointerEventData eventData)
    {
        // The icon is a child of this surface. Finger movement on it must not cancel its click.
        if (eventData.pointerPress == gameObject) eventData.useDragThreshold = false;
        else eventData.pointerDrag = null;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || handle == null || pointerId.HasValue)
            return;

        pointerId = eventData.pointerId;
        remainingShots = 0;
        aimEffects?.BeginHold();
        MoveHandle(eventData.position);
        animator.ResetTrigger(Fire);
        animator.SetTrigger(Aim);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (pointerId != eventData.pointerId || handle == null) return;
        aimEffects?.BeginDrag();
        MoveHandle(eventData.position);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || pointerId != eventData.pointerId)
            return;

        pointerId = null;
        if (handle == null) return;
        aimEffects?.EndHold();
        MoveHandle(eventData.position);
        if (SelectedLevel == 0) return;

        remainingShots = SelectedLevel == 1 ? 1 : SelectedLevel == 2 ? Random.Range(2, 4) : 5;
        FireNext();
    }

    private void FireNext()
    {
        remainingShots--;
        nextShotAt = Time.timeAsDouble + 1.0 / Mathf.Max(0.1f, Settings(SelectedLevel).shotsPerSecond);
        Physics2D.SyncTransforms();
        shotArea.Overlap(shotFilter, overlaps);
        TryFire(overlaps);
        overlaps.Clear();
    }

    private void TryFire(IReadOnlyList<Collider2D> hits)
    {
        mutantTrigger.TryResolveShot(hits);
        animator.ResetTrigger(Aim);
        animator.SetTrigger(Fire);
        aimEffects?.PlayShot();
        shakeStartedAt = Time.timeAsDouble;
    }

    // Undo only our previous offset before camera controls and pointer conversion run.
    private void Update() => RestoreCamera();

    private void LateUpdate()
    {
        if (Active != this) return;
        // Process the queued shot after EventSystem so a new press always takes priority.
        if (remainingShots > 0 && Time.timeAsDouble >= nextShotAt) FireNext();
        float elapsed = (float)(Time.timeAsDouble - shakeStartedAt);
        if (worldCamera == null || elapsed >= shakeDuration || shakeSpeed <= 0f || shakeRange <= 0f) return;
        cameraOffset = Mathf.Cos(elapsed * shakeSpeed * Mathf.PI * 2f) * shakeRange * (1f - elapsed / shakeDuration);
        worldCamera.transform.position += Vector3.right * cameraOffset;
    }

    private void RestoreCamera()
    {
        if (cameraOffset != 0f && worldCamera != null)
            worldCamera.transform.position -= Vector3.right * cameraOffset;
        cameraOffset = 0f;
    }

    public void OnCancel(BaseEventData eventData) => EndSniper();

    private void MoveHandle(Vector2 screenPoint)
    {
        Vector3 worldPoint = DeliveryView.WorldPoint(screenPoint, handle.transform.position.z, worldCamera);
        Vector3 centerOffset = handleSurface.transform.TransformVector(handleSurface.offset);
        handle.transform.position = worldPoint - centerOffset;
    }

    private void EndSniper()
    {
        remainingShots = 0;
        shakeStartedAt = double.NegativeInfinity;
        RestoreCamera();
        HideSelector();
        pointerId = null;
        if (inputSurface != null) inputSurface.raycastTarget = false;
        if (Active == this)
        {
            Active = null;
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
        aimArea = null;
        aimEffects = null;
        shotArea = null;
        animator = null;
    }
}
