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
    internal static Sniper Active { get; private set; }
    private static int lastReleaseFrame = -1;

    [SerializeField] private Button sniperIcon;
    [SerializeField] private GameObject sniperHandlePrefab;
    [SerializeField] private GameObject[] hideWhileSniping = System.Array.Empty<GameObject>();

    [Header("Screen Shake")]
    [SerializeField, Min(0f), Tooltip("좌우 최대 이동 거리")] private float shakeRange = 0.05f;
    [SerializeField, Min(0f), Tooltip("초당 좌우 진동 횟수")] private float shakeSpeed = 12f;
    [SerializeField, Min(0f)] private float shakeDuration = 0.12f;

    private readonly List<Collider2D> overlaps = new List<Collider2D>(16);
    private readonly List<GameObject> hiddenButtons = new List<GameObject>(2);
    private readonly HashSet<Villan> villansHitThisShot = new HashSet<Villan>();
    private readonly HashSet<VillageEnergy> energyHitThisShot = new HashSet<VillageEnergy>();
    private readonly HashSet<CustomerBlood> surprisedAtAim = new HashSet<CustomerBlood>();
    private Vector2 lastShotPosition;
    private readonly ContactFilter2D shotFilter = new ContactFilter2D { useTriggers = true };
    private MutantTrigger mutantTrigger;
    private Image inputSurface;
    private GameObject handle;
    private Collider2D handleSurface;
    private BoxCollider2D aimArea;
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
        aimEffects = handle.GetComponentInChildren<SniperAim>();
        if (handleSurface == null || aimEffects == null || aimEffects.ShotArea == null)
        {
            Debug.LogError("Sniper handle requires a collider and a SniperAim with a shot area.", sniperHandlePrefab);
            EndSniper();
            return;
        }
        aimArea = aimEffects.GetComponent<BoxCollider2D>();

        MoveHandle(worldCamera.pixelRect.center);
        DeliveryRuntime.Ensure();
        Active = this;
        inputSurface.raycastTarget = true;
        foreach (var button in hideWhileSniping)
        {
            if (button == null || !button.activeSelf) continue;
            hiddenButtons.Add(button);
            button.SetActive(false);
        }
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

        // Compare the fixed handle at release, independent of the reticle's idle sway.
        Vector2 position = handle.transform.position;
        if (position != lastShotPosition)
        {
            surprisedAtAim.Clear();
            lastShotPosition = position;
        }

        remainingShots = SelectedLevel == 1 ? 1 : SelectedLevel == 2 ? Random.Range(2, 4) : 5;
        FireNext();
    }

    internal void ForgetCustomer(CustomerBlood customer) => surprisedAtAim.Remove(customer);

    private void FireNext()
    {
        remainingShots--;
        nextShotAt = Time.timeAsDouble + 1.0 / Mathf.Max(0.1f, Settings(SelectedLevel).shotsPerSecond);
        PlaySelectorShot();
        Physics2D.SyncTransforms();
        aimEffects.ShotArea.Overlap(shotFilter, overlaps);
        TryFire(overlaps);
        overlaps.Clear();
    }

    private void TryFire(IReadOnlyList<Collider2D> hits)
    {
        bool hitTarget = false;
        // Multiple colliders count once per bullet, including each shot in a burst.
        villansHitThisShot.Clear();
        energyHitThisShot.Clear();
        for (int i = 0; i < hits.Count; i++)
        {
            Collider2D hit = hits[i];
            if (hit == null) continue;
            if (hit.GetComponentInParent<VillageEnergy>() is VillageEnergy energy && hit == energy.ShotCollider)
            {
                if (energyHitThisShot.Add(energy)) hitTarget |= energy.TakeSniperHit();
                continue;
            }
            Rigidbody2D body = hit.attachedRigidbody;
            if (body == null) continue;
            if (body.TryGetComponent(out Villan villan))
            {
                if (villansHitThisShot.Add(villan)) hitTarget |= villan.TakeSniperHit();
                continue;
            }
            if (body.TryGetComponent(out CustomerBlood customer) && customer.isActiveAndEnabled &&
                !customer.IsMutant && hit == customer.ShotCollider)
            {
                hitTarget = true;
                if (surprisedAtAim.Add(customer)) customer.TryShowSurprise();
            }
        }
        hitTarget |= mutantTrigger.TryResolveShot(hits);
        aimEffects?.PlayShot(hitTarget);
        shakeStartedAt = Time.timeAsDouble;
    }

    // Undo only our previous offset before camera controls and pointer conversion run.
    private void Update() => RestoreCamera();

    private void LateUpdate()
    {
        if (Active != this) return;
        UpdateSelectorView();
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
        surprisedAtAim.Clear();
        shakeStartedAt = double.NegativeInfinity;
        RestoreCamera();
        HideSelector();
        pointerId = null;
        if (inputSurface != null) inputSurface.raycastTarget = false;
        if (Active == this)
        {
            Active = null;
            lastReleaseFrame = Time.frameCount;
            foreach (var button in hiddenButtons)
                if (button != null) button.SetActive(true);
            hiddenButtons.Clear();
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
    }
}
