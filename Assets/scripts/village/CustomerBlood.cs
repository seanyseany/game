using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(Collider2D))]
public class CustomerBlood : MonoBehaviour
{
    private const float LiftUseBlockAfterSpawnSeconds = 5f;
    private const int MaxLiftUsesPerTrip = 2;
    private const float SatisfactionEmojiHoldDuration = 1f;
    private const float SatisfactionEmojiFadeDuration = 0.5f;
    private const float SurpriseDuration = 0.15f;
    private const int MinimumEmojiSortingOrder = 400;
    private const int MutantSortingOrder = 199;
    private const float MutantAimSpeedMultiplier1 = 1.9f;
    private const float MutantAimSpeedMultiplier2 = 2.2f;

    private static readonly System.Collections.Generic.HashSet<CustomerBlood> ActiveCustomers =
        new System.Collections.Generic.HashSet<CustomerBlood>();

    private enum VisualState
    {
        Walking,
        ReceivingItem,
        CarryingItem
    }

    [Header("Movement")]
    [SerializeField] private float moveSpeed = 2f;
    [SerializeField] private bool canVisitSpecialBuilding = true;
    private float walkStretchAmount = 0.03f;
    [SerializeField] private float walkStretchFrequency = 6f;
    [SerializeField] private Vector2 heldItemLocalPosition = new Vector2(0.2f, 0.2f);
    [SerializeField] private Vector2 receiveItemLocalPosition = new Vector2(0.1f, 0.2f);
    [SerializeField] private float roamPauseMin = 0f;
    [SerializeField] private float roamPauseMax = 0f;

    [Header("Sprites")]
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField] private Sprite receiveItemSprite;
    [SerializeField] private Sprite carryingWalkSprite;
    [SerializeField] private Sprite walkingSprite;
    [SerializeField] private float receiveItemSpawnDelay = 0.2f;
    [SerializeField] private float receiveToCarryDelay = 0.3f;
    [SerializeField] private float purchasePassDistance = 0.35f;
    [SerializeField] private int sortingBaseOrder = 145;
    [SerializeField] private float sortingOrderScale = 10f;
    [SerializeField] private int minimumBodySortingOrder = 100;
    [SerializeField] private int maximumBodySortingOrder = 190;

    [Header("Surprise Sprite")]
    [SerializeField, Tooltip("스나이퍼 명중 시 표시할 놀람 스프라이트입니다. 이동 중에는 잠시 멈춥니다.")]
    private Sprite surpriseSprite;
    [Header("Sniper Hit Emoji")]
    [SerializeField, InspectorName("Hit Emoji Prefab"), Tooltip("스나이퍼 명중 시 생성할 이모지입니다. 표시 시간은 프리팹의 Arcade Popup 설정을 따릅니다.")]
    private GameObject clickEmojiPrefab;

    [Header("Mutant")]
    [SerializeField] private bool mutant;
    [SerializeField] private Sprite mutantSprite;
    [SerializeField, Min(1)] private int mutantHitsToKill = 1;
    [SerializeField] private Animator mutantHitEffect;
    [SerializeField] private Sprite mutantHitSprite;
    [SerializeField, Min(0.01f)] private float mutantHitSpriteSeconds = 0.08f;
    [SerializeField] private bool mutantDestroy = true;
    [SerializeField] private Sprite[] mutantDestroySprites;
    [SerializeField, Min(0.01f)] private float mutantDestroyFrameSeconds = 0.08f;

    [Header("Mutant Jump")]
    [SerializeField, Tooltip("Visual에 있는 스나이퍼 피격 전용 콜라이더")] private Collider2D mutantHitbox;
    [SerializeField, Tooltip("점프 중 사용할 이미지 한 장. 비워 두면 기본 뮤턴트 이미지를 사용합니다.")] private Sprite jumpSprite;
    [SerializeField, Min(0f), Tooltip("Visual의 로컬 좌표 기준 최고 높이")] private float jumpHeight = 1.2f;
    [SerializeField, Min(0.01f), Tooltip("이륙부터 착지까지 걸리는 시간(초)")] private float jumpDuration = 0.3f;
    [SerializeField, Min(0f), Tooltip("가속 시작 또는 착지 후 다음 점프까지 최소 대기 시간(초)")] private float jumpIntervalMin = 0.15f;
    [SerializeField, Min(0f), Tooltip("가속 시작 또는 착지 후 다음 점프까지 최대 대기 시간(초)")] private float jumpIntervalMax = 0.45f;

    private Rigidbody2D body;
    private SortingGroup sortingGroup;
    private bool defaultSortAtRoot;
    private Coroutine lifeRoutine;
    private Coroutine moveRoutine;
    private Coroutine satisfactionEmojiRoutine;
    private GameObject satisfactionEmojiInstance;
    private Coroutine clickEmojiRoutine;
    private GameObject clickEmojiInstance;
    private Coroutine surpriseRoutine;
    private bool surprisePendingAfterTrade;
    private Sprite normalSprite;
    private EntranceManagement ownerEntranceManagement;
    private Entrance sourceEntrance;
    private Way currentWay;
    private Path currentPath;
    private Building targetBuilding;
    private SpecialBuilding targetSpecialBuilding;
    private Building pendingPurchaseBuilding;
    private Vector3? purchaseBranchPoint;
    private int purchaseBuildingRelocationVersion;
    private Dictionary<Building, int> cancelledPurchaseLocations;
    private CustomerBlood sourcePrefab;
    private Building.QueueSlot currentQueueSlot = Building.QueueSlot.None;
    private GameObject heldItemInstance;
    private SpriteRenderer heldItemSpriteRenderer;
    private SpriteRenderer[] heldItemRenderers;
    private bool facingLeft = true;
    private bool waitingAtCounter;
    private bool purchaseFinished;
    private bool transitioningToCarry;
    private bool purchaseSequenceRunning;
    private bool hasVisitedSpecialBuildingThisTrip;
    private bool specialBuildingRelocatedDuringVisit;
    private bool specialBuildingVisitEndedWithDespawn;
    private bool liftTravelEndedWithDespawn;
    private int liftUseCountThisTrip;
    private Lift lastUsedLiftThisTrip;
    private Path enteredSpecialBuildingPath;
    private int purchaseReceiveRoutineVersion;
    private string spawnEntryId;
    private float fixedZ;
    private float lifeEndTime;
    private float spawnedAtTime;
    private float surpriseWalkPauseTime;
    private int routeSequenceIndex = int.MinValue;
    private int currentRouteNodeIndex = -1;
    private int routeTravelDirection = 1;
    private Vector3 visualBaseScale = Vector3.one;
    private readonly WaitForFixedUpdate waitForFixedUpdate = new WaitForFixedUpdate();
    private Transform activeMoveTargetTransform;
    private Vector3 activeMoveTargetPosition;
    private Collider2D bodyCollider;
    private Lift transportLift;
    private bool isCarried;
    private bool usesCarriedMutantPhysics;
    private RigidbodyType2D bodyTypeBeforeRide;
    private RigidbodyInterpolation2D interpolationBeforeRide;
    private SpriteRenderer[] allSpriteRenderers;
    private bool spawnedAsMutant;
    private bool mutantRevealed;
    private bool mutantBeingDestroyed;
    private float? mutantHitSpriteUntil;
    private float? aimSpeedMultiplier;
    private Vector3 visualBasePosition;
    private float? jumpWaitRemaining;
    private float? jumpStartedAt;
    internal Collider2D ShotCollider => mutantHitbox != null ? mutantHitbox : bodyCollider;
    private Sprite CurrentMutantSprite => mutantHitSpriteUntil.HasValue ? mutantHitSprite :
        jumpStartedAt.HasValue && jumpSprite != null ? jumpSprite : mutantSprite;
    public string SpawnEntryId => spawnEntryId;
    public CustomerBlood SourcePrefab => sourcePrefab;
    public float ReceiveItemSpawnDelay => receiveItemSpawnDelay;
    public bool IsMutant => mutant || spawnedAsMutant;
    private bool IsShowingTradeSprite => transitioningToCarry && spriteRenderer != null && receiveItemSprite != null;
    private bool HasSurpriseFeedback => surpriseSprite != null || clickEmojiPrefab != null;
    private float TripTime => Time.time - surpriseWalkPauseTime;

    private float GetWalkStep()
    {
        float step = moveSpeed * Time.fixedDeltaTime;
        if (!mutantRevealed || mutantSprite == null || spriteRenderer == null || !Sniper.TouchesAim(bodyCollider))
        {
            aimSpeedMultiplier = null;
            jumpWaitRemaining = null;
            return step;
        }

        aimSpeedMultiplier ??= Random.Range(0, 2) == 0 ? MutantAimSpeedMultiplier1 : MutantAimSpeedMultiplier2;
        if (step > 0f) AdvanceJumpWait();
        return step * aimSpeedMultiplier.Value;
    }

    // Count only boosted walking steps. Lift boarding also uses the walking routine.
    private void AdvanceJumpWait()
    {
        if (jumpStartedAt.HasValue || isCarried || transportLift != null || jumpHeight <= 0f ||
            mutantHitbox == null || spriteRenderer.transform == transform)
            return;

        jumpWaitRemaining ??= Random.Range(Mathf.Min(jumpIntervalMin, jumpIntervalMax),
                                          Mathf.Max(jumpIntervalMin, jumpIntervalMax));
        jumpWaitRemaining -= Time.fixedDeltaTime;
        if (jumpWaitRemaining > 0f) return;

        jumpStartedAt = Time.time;
        ResetWalkStretch();
    }

    private void UpdateMutantJump()
    {
        float t = (Time.time - jumpStartedAt.Value) / Mathf.Max(0.01f, jumpDuration);
        if (t >= 1f)
        {
            ResetMutantJump();
            return;
        }

        spriteRenderer.transform.localPosition = visualBasePosition + Vector3.up * (4f * jumpHeight * t * (1f - t));
    }

    private void ResetMutantJump()
    {
        jumpWaitRemaining = null;
        if (!jumpStartedAt.HasValue) return;
        jumpStartedAt = null;
        spriteRenderer.transform.localPosition = visualBasePosition;
        spriteRenderer.sprite = CurrentMutantSprite;
    }

    private void Awake()
    {
        if (spriteRenderer == null)
            spriteRenderer = GetComponentInChildren<SpriteRenderer>();

        EnsureSortingGroup();

        body = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<Collider2D>();
        body.interpolation = RigidbodyInterpolation2D.Interpolate;
        body.gravityScale = 0f;
        body.linearVelocity = Vector2.zero;
        fixedZ = transform.position.z;

        if (spriteRenderer != null)
        {
            visualBasePosition = spriteRenderer.transform.localPosition;
            visualBaseScale = spriteRenderer.transform.localScale;
        }

        RefreshSpriteRendererCache();

        UpdateSortingOrders();
    }

    private void OnEnable()
    {
        ActiveCustomers.Add(this);
    }

    private void OnDisable()
    {
        ResetMutantJump();
        aimSpeedMultiplier = null;
        ActiveCustomers.Remove(this);
        Sniper.Active?.ForgetCustomer(this);
        CancelLiftTransport();
        if (ownerEntranceManagement != null) ownerEntranceManagement.NotifyCustomerDespawned(this);
        ClearSatisfactionEmoji();
        ClearSurprise();
    }

    private void Update()
    {
        // Finish an airborne jump even after the aim moves away or walking stops.
        if (jumpStartedAt.HasValue) UpdateMutantJump();
        if (mutantHitSpriteUntil.HasValue && Time.time >= mutantHitSpriteUntil.Value)
        {
            mutantHitSpriteUntil = null;
            spriteRenderer.sprite = CurrentMutantSprite;
        }
    }

    internal void TryShowSurprise()
    {
        if (!isActiveAndEnabled || isCarried || mutantBeingDestroyed || !HasSurpriseFeedback) return;
        if (IsShowingTradeSprite)
        {
            surprisePendingAfterTrade = true;
            return;
        }

        PlaySurprise();
    }

    private void PlaySurprise()
    {
        if (!mutantRevealed && surpriseRoutine == null && spriteRenderer != null) normalSprite = spriteRenderer.sprite;
        if (surpriseRoutine != null) StopCoroutine(surpriseRoutine);
        surpriseRoutine = StartCoroutine(SurpriseRoutine());
        ShowClickEmoji();
    }

    private void PlayPendingSurprise()
    {
        if (!surprisePendingAfterTrade) return;
        surprisePendingAfterTrade = false;
        if (isActiveAndEnabled && HasSurpriseFeedback)
            PlaySurprise();
    }

    internal static bool HasCustomerAtScreenPoint(Vector2 screenPoint)
    {
        Camera cameraRef = Camera.main;
        if (cameraRef == null) return false;

        foreach (CustomerBlood customer in ActiveCustomers)
        {
            if (customer.OverlapsScreenPoint(screenPoint, cameraRef))
                return true;
        }

        return false;
    }

    private bool OverlapsScreenPoint(Vector2 screenPoint, Camera cameraRef)
    {
        if (isCarried || bodyCollider == null || !bodyCollider.enabled) return false;

        Vector3 worldPoint = cameraRef.ScreenToWorldPoint(new Vector3(screenPoint.x, screenPoint.y,
            Mathf.Abs(cameraRef.transform.position.z - transform.position.z)));
        return ShotCollider.OverlapPoint(worldPoint);
    }

    private IEnumerator SurpriseRoutine()
    {
        if (!mutantRevealed && spriteRenderer != null && surpriseSprite != null) spriteRenderer.sprite = surpriseSprite;
        ResetWalkStretch();
        if (body != null)
        {
            body.position = transform.position;
            body.linearVelocity = Vector2.zero;
        }
        yield return new WaitForSeconds(SurpriseDuration);
        surpriseRoutine = null;
        RestoreSurpriseSprite();
    }

    private bool TryPauseWalkingForSurprise()
    {
        if (surpriseRoutine == null)
            return false;

        surpriseWalkPauseTime += Time.fixedDeltaTime;
        return true;
    }

    private void ClearSurprise(bool replayAfterTrade = false)
    {
        surprisePendingAfterTrade = replayAfterTrade && (surprisePendingAfterTrade || surpriseRoutine != null);
        ClearClickEmoji();
        if (surpriseRoutine == null) return;
        StopCoroutine(surpriseRoutine);
        surpriseRoutine = null;
        RestoreSurpriseSprite();
    }

    private void RestoreSurpriseSprite()
    {
        if (spriteRenderer != null)
            spriteRenderer.sprite = mutantRevealed && mutantSprite != null ? CurrentMutantSprite : normalSprite;
    }

    private void ShowClickEmoji()
    {
        if (clickEmojiPrefab == null) return;
        ClearClickEmoji();
        clickEmojiInstance = Instantiate(clickEmojiPrefab, transform.position, Quaternion.identity);
        ArcadePopup popup = clickEmojiInstance.GetComponent<ArcadePopup>();
        if (popup != null) popup.Play(transform.position, transform);
        clickEmojiRoutine = StartCoroutine(ClickEmojiRoutine(popup != null));
    }

    private IEnumerator ClickEmojiRoutine(bool usesPopupLifetime)
    {
        SortingGroup emojiSorting = EnsureEmojiSorting(clickEmojiInstance);
        float elapsed = 0f;
        while (clickEmojiInstance != null && (usesPopupLifetime || elapsed < SurpriseDuration))
        {
            FollowEmoji(clickEmojiInstance, emojiSorting);
            yield return null;
            elapsed += Time.deltaTime;
        }
        clickEmojiRoutine = null;
        ClearClickEmoji();
    }

    private void ClearClickEmoji()
    {
        if (clickEmojiRoutine != null) StopCoroutine(clickEmojiRoutine);
        clickEmojiRoutine = null;
        if (clickEmojiInstance != null)
        {
            clickEmojiInstance.SetActive(false);
            Destroy(clickEmojiInstance);
        }
        clickEmojiInstance = null;
    }

    public void ShowSatisfactionEmoji(GameObject prefab)
    {
        if (!isActiveAndEnabled || prefab == null) return;
        ClearSatisfactionEmoji();
        satisfactionEmojiInstance = Instantiate(prefab, transform.position, Quaternion.identity);
        // Transaction feedback has its own hold and fade, independent of the sniper hit popup.
        foreach (ArcadePopup popup in satisfactionEmojiInstance.GetComponentsInChildren<ArcadePopup>(true))
            popup.enabled = false;
        satisfactionEmojiRoutine = StartCoroutine(SatisfactionEmojiRoutine());
    }

    private IEnumerator SatisfactionEmojiRoutine()
    {
        SortingGroup emojiSorting = EnsureEmojiSorting(satisfactionEmojiInstance);
        SpriteRenderer[] sprites = satisfactionEmojiInstance.GetComponentsInChildren<SpriteRenderer>(true);
        Color[] colors = new Color[sprites.Length];
        for (int i = 0; i < sprites.Length; i++) colors[i] = sprites[i].color;
        float elapsed = 0f;
        while (satisfactionEmojiInstance != null && elapsed < SatisfactionEmojiHoldDuration + SatisfactionEmojiFadeDuration)
        {
            FollowEmoji(satisfactionEmojiInstance, emojiSorting);
            float alpha = 1f - Mathf.Clamp01((elapsed - SatisfactionEmojiHoldDuration) / SatisfactionEmojiFadeDuration);
            for (int i = 0; i < sprites.Length; i++)
            {
                if (sprites[i] == null) continue;
                Color color = colors[i];
                color.a *= alpha;
                sprites[i].color = color;
            }
            yield return null;
            elapsed += Time.deltaTime;
        }
        satisfactionEmojiRoutine = null;
        ClearSatisfactionEmoji();
    }

    private SortingGroup EnsureEmojiSorting(GameObject emoji)
    {
        SortingGroup group = emoji.GetComponent<SortingGroup>();
        if (group == null) group = emoji.AddComponent<SortingGroup>();
        // The outer group controls world sorting; child sprite orders alone cannot raise it.
        int order = Mathf.Max(MinimumEmojiSortingOrder, group.sortingOrder);
        foreach (SpriteRenderer sprite in emoji.GetComponentsInChildren<SpriteRenderer>(true))
            order = Mathf.Max(order, sprite.sortingOrder);
        group.sortingOrder = order;
        return group;
    }

    private void FollowEmoji(GameObject emoji, SortingGroup group)
    {
        emoji.transform.position = transform.position;
        group.sortingLayerID = sortingGroup.sortingLayerID;
        group.sortingOrder = Mathf.Max(group.sortingOrder, sortingGroup.sortingOrder + 1);
    }

    private void ClearSatisfactionEmoji()
    {
        if (satisfactionEmojiRoutine != null) StopCoroutine(satisfactionEmojiRoutine);
        satisfactionEmojiRoutine = null;
        if (satisfactionEmojiInstance != null)
        {
            satisfactionEmojiInstance.SetActive(false);
            Destroy(satisfactionEmojiInstance);
        }
        satisfactionEmojiInstance = null;
    }

    public static void CancelBuildingInteractions(Building building)
    {
        if (building == null || ActiveCustomers.Count == 0)
            return;

        CustomerBlood[] customers = new CustomerBlood[ActiveCustomers.Count];
        ActiveCustomers.CopyTo(customers);
        for (int i = 0; i < customers.Length; i++)
        {
            if (customers[i] != null)
                customers[i].CancelBuildingWaitAndResumeWay(building);
        }
    }

    public void InitializeSpawn(
        string entryId,
        EntranceManagement entranceManagement,
        Entrance entrance,
        Way way,
        Path path,
        CustomerBlood prefabSource,
        int selectedRouteSequenceIndex,
        bool forceMutant = false,
        Vector3? spawnWorldPosition = null,
        int spawnRouteNodeIndex = -1)
    {
        ResetState();
        spawnedAsMutant = forceMutant;

        spawnEntryId = entryId;
        ownerEntranceManagement = entranceManagement;
        sourceEntrance = entrance;
        currentWay = way;
        currentPath = path;
        sourcePrefab = prefabSource;
        routeSequenceIndex = selectedRouteSequenceIndex;
        currentRouteNodeIndex = spawnRouteNodeIndex;
        targetBuilding = !IsMutant && path != null ? path.Building : null;
        hasVisitedSpecialBuildingThisTrip = false;
        liftUseCountThisTrip = 0;
        lastUsedLiftThisTrip = null;
        spawnedAtTime = Time.time;
        enteredSpecialBuildingPath = null;

        Vector3 spawnPosition = spawnWorldPosition ?? (entrance != null ? entrance.SpawnWorldPosition : transform.position);
        transform.SetParent(null, true);

        transform.position = WithFixedZ(spawnPosition);
        if (body != null)
            body.position = transform.position;
        UpdateSortingOrders();

        if (lifeRoutine != null)
            StopCoroutine(lifeRoutine);

        lifeRoutine = StartCoroutine(LifeCycleRoutine());
    }

    internal bool RevealMutant()
    {
        if (!IsMutant || !isActiveAndEnabled || mutantRevealed) return false;
        mutantRevealed = true;
        ApplyVisualState(VisualState.Walking);
        return true;
    }

    internal bool TryDestroyMutant(ref int hitCount)
    {
        if (!IsMutant || !mutantRevealed || mutantBeingDestroyed || !isActiveAndEnabled ||
            bodyCollider == null || !bodyCollider.enabled)
            return false;

        if (mutantHitEffect != null)
        {
            Animator effect = Instantiate(mutantHitEffect, ShotCollider.transform.position, Quaternion.identity);
            var clips = effect.runtimeAnimatorController?.animationClips;
            Destroy(effect.gameObject, clips != null && clips.Length > 0 ? clips[0].length : 0.25f);
        }
        if (++hitCount < mutantHitsToKill)
        {
            if (mutantHitSprite != null && spriteRenderer != null)
            {
                mutantHitSpriteUntil = Time.time + mutantHitSpriteSeconds;
                spriteRenderer.sprite = mutantHitSprite;
            }
            return false;
        }

        mutantHitSpriteUntil = null;
        mutantBeingDestroyed = true;
        ResetMutantJump();
        // Release the village slot immediately, before the destruction animation finishes.
        ownerEntranceManagement?.NotifyCustomerDespawned(this);
        ClearSurprise();
        StopAllCoroutines();
        lifeRoutine = null;
        moveRoutine = null;
        bodyCollider.enabled = false;
        if (mutantHitbox != null) mutantHitbox.enabled = false;
        body.linearVelocity = Vector2.zero;
        body.simulated = false;
        if (isCarried) transform.SetParent(null, true);
        RestoreCarriedPhysics();
        CancelLiftTransport();
        ResetWalkStretch();
        StartCoroutine(DestroyMutantRoutine());
        return true;
    }

    private IEnumerator DestroyMutantRoutine()
    {
        if (mutantDestroy && spriteRenderer != null && mutantDestroySprites != null)
        {
            var frameDuration = new WaitForSeconds(Mathf.Max(0.01f, mutantDestroyFrameSeconds));
            foreach (Sprite frame in mutantDestroySprites)
            {
                if (frame == null) continue;
                spriteRenderer.sprite = frame;
                yield return frameDuration;
            }
        }

        if (ownerEntranceManagement != null) ownerEntranceManagement.RecycleCustomer(this);
        else Destroy(gameObject);
    }

    public bool IsWaitingAtCounter(Building building)
    {
        return !IsMutant && building != null && targetBuilding == building && waitingAtCounter && currentQueueSlot == Building.QueueSlot.Counter;
    }

    public bool IsReadyToReceiveAtCounter(Building building)
    {
        if (!IsWaitingAtCounter(building) || building == null)
            return false;

        Vector3 targetPosition = building.CustomerPoint.position;
        targetPosition.z = transform.position.z;
        if (Vector3.Distance(transform.position, targetPosition) <= 0.2f)
            return true;

        return activeMoveTargetTransform == null;
    }

    internal bool HasReceivedPurchaseFrom(Building building)
    {
        return targetBuilding == building && purchaseFinished;
    }

    public void CancelBuildingWaitAndResumeWay(Building building)
    {
        if (building == null || !IsInteractingWithBuilding(building))
            return;

        if (!purchaseFinished)
            (cancelledPurchaseLocations ??= new Dictionary<Building, int>())[building] = purchaseBuildingRelocationVersion;
        Vector3? returnPoint = purchaseBranchPoint;
        purchaseBranchPoint = null;

        if (moveRoutine != null)
        {
            StopCoroutine(moveRoutine);
            moveRoutine = null;
        }

        if (lifeRoutine != null)
        {
            StopCoroutine(lifeRoutine);
            lifeRoutine = null;
        }

        waitingAtCounter = false;
        currentQueueSlot = Building.QueueSlot.None;
        targetBuilding = null;
        targetSpecialBuilding = null;
        pendingPurchaseBuilding = null;
        purchaseSequenceRunning = false;
        transitioningToCarry = false;
        purchaseReceiveRoutineVersion++;
        if (!purchaseFinished)
        {
            ClearHeldItem();
            ApplyVisualState(VisualState.Walking);
        }
        else
        {
            ApplyVisualState(VisualState.CarryingItem);
            UpdateHeldItemPosition(heldItemLocalPosition);
        }
        ClearActiveMoveTarget();
        building.NotifyCustomerLeaving(this);
        PlayPendingSurprise();

        if (!isActiveAndEnabled)
            return;

        lifeRoutine = StartCoroutine(ResumeAfterBuildingCancelRoutine(returnPoint));
    }

    public void MoveToQueueSlot(Building building, Building.QueueSlot slot, Vector3 worldTarget)
    {
        if (IsMutant) return;
        if (moveRoutine != null)
            StopCoroutine(moveRoutine);

        targetBuilding = building;
        purchaseBuildingRelocationVersion = building != null ? building.RelocationVersion : 0;
        currentQueueSlot = slot;
        Transform queueTarget = GetQueueSlotTransform(building, slot);
        moveRoutine = queueTarget != null
            ? StartCoroutine(MoveToTransformRoutine(
                queueTarget,
                worldTarget,
                slot == Building.QueueSlot.Counter,
                building,
                building,
                slot))
            : StartCoroutine(MoveToRoutine(
                worldTarget,
                slot == Building.QueueSlot.Counter,
                building,
                building,
                slot));
    }

    public IEnumerator ReceivePurchasedItemRoutine(
        GameObject itemPrefab,
        System.Action onItemSpawned = null,
        Building purchaseBuilding = null)
    {
        if (IsMutant) yield break;
        int routineVersion = ++purchaseReceiveRoutineVersion;
        waitingAtCounter = false;
        transitioningToCarry = true;
        if (IsShowingTradeSprite)
            ClearSurprise(replayAfterTrade: true);
        ApplyVisualState(VisualState.ReceivingItem);

        yield return new WaitForSeconds(receiveItemSpawnDelay);

        if (routineVersion != purchaseReceiveRoutineVersion)
            yield break;

        if (purchaseBuilding != null &&
            (targetBuilding != purchaseBuilding ||
             purchaseBuilding.RelocationVersion != purchaseBuildingRelocationVersion ||
             !purchaseBuilding.IsServingCustomer(this)))
        {
            CancelBuildingWaitAndResumeWay(purchaseBuilding);
            yield break;
        }

        if (itemPrefab != null && heldItemInstance == null)
        {
            heldItemInstance = VillageItemPool.Spawn(itemPrefab, transform);
            heldItemInstance.transform.localPosition = receiveItemLocalPosition;
            heldItemInstance.transform.localRotation = Quaternion.identity;
            heldItemSpriteRenderer = heldItemInstance.GetComponentInChildren<SpriteRenderer>(true);
            heldItemRenderers = heldItemInstance.GetComponentsInChildren<SpriteRenderer>(true);
        }

        purchaseFinished = true;
        UpdateHeldItemPosition(receiveItemLocalPosition);
        UpdateSortingOrders();
        onItemSpawned?.Invoke();

        yield return new WaitForSeconds(receiveToCarryDelay);

        if (routineVersion != purchaseReceiveRoutineVersion)
        {
            if (!purchaseFinished)
                ClearHeldItem();
            yield break;
        }

        transitioningToCarry = false;
        ApplyVisualState(VisualState.CarryingItem);
        UpdateHeldItemPosition(heldItemLocalPosition);
        if (purchaseBuilding != null)
            purchaseBuilding.CompleteService(this);
        PlayPendingSurprise();
    }

    public void NotifySpecialBuildingRelocationStarted(SpecialBuilding specialBuilding)
    {
        if (specialBuilding == null || targetSpecialBuilding != specialBuilding)
            return;

        specialBuildingRelocatedDuringVisit = true;
    }

    private IEnumerator LifeCycleRoutine()
    {
        float lifetime = Random.Range(15f, 20f);
        lifeEndTime = TripTime + lifetime;

        ApplyVisualState(VisualState.Walking);

        while (TripTime < lifeEndTime)
        {
            yield return RoamUntilLifetimeEnds();

            if (liftTravelEndedWithDespawn)
                yield break;
        }

        yield return ReturnToEntranceAndDespawn();
    }

    private IEnumerator ResumeAfterBuildingCancelRoutine(Vector3? returnPoint)
    {
        yield return ReturnToWayAndResumeRoutine(returnPoint);

        if (liftTravelEndedWithDespawn)
            yield break;

        while (TripTime < lifeEndTime)
        {
            yield return RoamUntilLifetimeEnds();

            if (liftTravelEndedWithDespawn)
                yield break;
        }

        yield return ReturnToEntranceAndDespawn();
    }

    private IEnumerator RoamUntilLifetimeEnds()
    {
        if (currentPath == null)
        {
            if (currentWay == null)
            {
                yield return null;
                yield break;
            }
        }

        if (currentWay != null)
        {
            int nextRouteNodeIndex = GetNextWayNodeIndex();
            if (nextRouteNodeIndex >= 0)
                yield return MoveToRouteNodeRoutine(nextRouteNodeIndex);
            else
                yield return TravelWaySegmentRoutine(currentWay.GetRandomRoamWorldPoint());
        }
        else
        {
            yield return MoveToRoutine(currentPath.GetRandomWorldPointOnPath(), false, null);
        }

        if (liftTravelEndedWithDespawn)
            yield break;

        if (TripTime < lifeEndTime)
        {
            float pauseDuration = GetRoamPauseDuration();
            if (pauseDuration > 0f)
                yield return new WaitForSeconds(pauseDuration);
        }
    }

    private IEnumerator ReturnToEntranceAndDespawn()
    {
        if (targetBuilding != null)
            targetBuilding.NotifyCustomerLeaving(this);

        yield return ReturnAlongRouteSequence();

        if (sourceEntrance != null)
            yield return MoveToRoutine(sourceEntrance.DespawnWorldPosition, false, null);
        else
            yield return MoveToRoutine(transform.position, false, null);

        ownerEntranceManagement?.RecycleCustomer(this);
    }

    private IEnumerator ReturnToWayAndResumeRoutine(Vector3? returnPoint)
    {
        if (returnPoint.HasValue)
        {
            yield return MoveToRoutine(returnPoint.Value, false, null);
        }
        else if (currentWay != null && routeSequenceIndex != int.MinValue)
        {
            int closestNodeIndex = currentWay.GetClosestRouteNodeIndex(routeSequenceIndex, transform.position);
            if (closestNodeIndex >= 0 && currentWay.TryGetRouteNode(routeSequenceIndex, closestNodeIndex, out Vector3 worldPoint))
            {
                yield return MoveToRoutine(worldPoint, false, null);
                currentRouteNodeIndex = closestNodeIndex;
            }
        }
        else if (currentPath != null)
        {
            yield return MoveToRoutine(currentPath.GetRandomWorldPointOnPath(), false, null);
        }

        moveRoutine = null;
    }

    private IEnumerator MoveToRoutine(
        Vector3 targetPosition,
        bool idleAtEnd,
        Building notifyBuilding,
        Building expectedBuilding = null,
        Building.QueueSlot expectedSlot = Building.QueueSlot.None)
    {
        waitingAtCounter = false;
        activeMoveTargetTransform = null;
        activeMoveTargetPosition = WithFixedZ(targetPosition);

        while (true)
        {
            if (expectedBuilding != null &&
                (targetBuilding != expectedBuilding || currentQueueSlot != expectedSlot))
            {
                ClearActiveMoveTarget();
                ResetWalkStretch();
                UpdateSortingOrders();
                yield break;
            }

            if (TryPauseWalkingForSurprise())
            {
                yield return waitForFixedUpdate;
                continue;
            }

            if (Vector3.Distance(transform.position, activeMoveTargetPosition) <= 0.03f)
                break;

            Vector3 next = Vector3.MoveTowards(transform.position, activeMoveTargetPosition, GetWalkStep());
            next.z = fixedZ;
            UpdateFacing(next.x - transform.position.x);
            transform.position = next;
            if (body != null)
                body.position = next;
            ApplyWalkStretch();
            UpdateSortingOrders();
            ApplyMovementVisualState();
            yield return waitForFixedUpdate;
        }

        Vector3 finalPosition = WithFixedZ(activeMoveTargetPosition);
        transform.position = finalPosition;
        if (body != null)
            body.position = finalPosition;
        ClearActiveMoveTarget();
        ResetWalkStretch();
        UpdateSortingOrders();

        if (expectedBuilding != null &&
            (targetBuilding != expectedBuilding || currentQueueSlot != expectedSlot))
            yield break;

        if (idleAtEnd)
        {
            waitingAtCounter = true;
            ApplyBuildingFacingPreference();
            if (!purchaseFinished)
                ApplyVisualState(VisualState.Walking);
        }

        if (notifyBuilding != null)
            notifyBuilding.NotifyCustomerReachedSlot(this);
    }

    private IEnumerator MoveToTransformRoutine(
        Transform targetTransform,
        Vector3 fallbackWorldPosition,
        bool idleAtEnd,
        Building notifyBuilding,
        Building expectedBuilding = null,
        Building.QueueSlot expectedSlot = Building.QueueSlot.None)
    {
        waitingAtCounter = false;
        activeMoveTargetTransform = targetTransform;
        activeMoveTargetPosition = WithFixedZ(targetTransform != null ? targetTransform.position : fallbackWorldPosition);

        while (true)
        {
            if (expectedBuilding != null &&
                (targetBuilding != expectedBuilding || currentQueueSlot != expectedSlot))
            {
                ClearActiveMoveTarget();
                ResetWalkStretch();
                UpdateSortingOrders();
                yield break;
            }

            if (TryPauseWalkingForSurprise())
            {
                yield return waitForFixedUpdate;
                continue;
            }

            Vector3 moveTarget = GetCurrentMoveTargetPosition(fallbackWorldPosition);
            if (Vector3.Distance(transform.position, moveTarget) <= 0.03f)
                break;

            Vector3 next = Vector3.MoveTowards(transform.position, moveTarget, GetWalkStep());
            next.z = fixedZ;
            UpdateFacing(next.x - transform.position.x);
            transform.position = next;
            if (body != null)
                body.position = next;
            ApplyWalkStretch();
            UpdateSortingOrders();
            ApplyMovementVisualState();
            yield return waitForFixedUpdate;
        }

        Vector3 finalPosition = GetCurrentMoveTargetPosition(fallbackWorldPosition);
        transform.position = finalPosition;
        if (body != null)
            body.position = finalPosition;
        bool keepTrackingQueueTarget = expectedBuilding != null && expectedSlot != Building.QueueSlot.None;
        if (!keepTrackingQueueTarget)
            ClearActiveMoveTarget();
        ResetWalkStretch();
        UpdateSortingOrders();

        if (expectedBuilding != null &&
            (targetBuilding != expectedBuilding || currentQueueSlot != expectedSlot))
            yield break;

        if (idleAtEnd)
        {
            waitingAtCounter = true;
            ApplyBuildingFacingPreference();
            if (!purchaseFinished)
                ApplyVisualState(VisualState.Walking);
        }

        if (notifyBuilding != null)
            notifyBuilding.NotifyCustomerReachedSlot(this);
    }

    private void ResetState()
    {
        mutantHitSpriteUntil = null;
        ResetMutantJump();
        CancelLiftTransport();
        RestoreCarriedPhysics();
        spawnedAsMutant = false;
        mutantRevealed = false;
        mutantBeingDestroyed = false;
        aimSpeedMultiplier = null;
        ClearSatisfactionEmoji();
        ClearSurprise();
        if (moveRoutine != null)
        {
            StopCoroutine(moveRoutine);
            moveRoutine = null;
        }

        if (lifeRoutine != null)
        {
            StopCoroutine(lifeRoutine);
            lifeRoutine = null;
        }

        if (heldItemInstance != null)
            ClearHeldItem();

        if (targetBuilding != null)
            targetBuilding.NotifyCustomerLeaving(this);

        targetSpecialBuilding = null;

        targetBuilding = null;
        pendingPurchaseBuilding = null;
        purchaseBranchPoint = null;
        purchaseBuildingRelocationVersion = 0;
        cancelledPurchaseLocations?.Clear();
        currentWay = null;
        currentPath = null;
        sourceEntrance = null;
        ownerEntranceManagement = null;
        currentQueueSlot = Building.QueueSlot.None;
        waitingAtCounter = false;
        purchaseFinished = false;
        transitioningToCarry = false;
        purchaseSequenceRunning = false;
        purchaseReceiveRoutineVersion++;
        spawnEntryId = string.Empty;
        routeSequenceIndex = int.MinValue;
        currentRouteNodeIndex = -1;
        routeTravelDirection = 1;
        lifeEndTime = 0f;
        hasVisitedSpecialBuildingThisTrip = false;
        specialBuildingRelocatedDuringVisit = false;
        specialBuildingVisitEndedWithDespawn = false;
        liftTravelEndedWithDespawn = false;
        liftUseCountThisTrip = 0;
        lastUsedLiftThisTrip = null;
        spawnedAtTime = 0f;
        surpriseWalkPauseTime = 0f;
        enteredSpecialBuildingPath = null;
        ClearActiveMoveTarget();
        body.linearVelocity = Vector2.zero;
        facingLeft = true;
        Vector3 angles = transform.localEulerAngles;
        angles.y = 0f;
        transform.localEulerAngles = angles;
        ResetWalkStretch();
        UpdateSortingOrders();
        ApplyVisualState(VisualState.Walking);
        SetTemporaryVisibility(true);
    }

    private Vector3 WithFixedZ(Vector3 position)
    {
        position.z = fixedZ;
        return position;
    }

    private int GetNextWayNodeIndex()
    {
        if (currentWay == null)
            return -1;

        if (currentRouteNodeIndex < 0)
            return currentWay.GetFirstRouteNodeIndex(routeSequenceIndex);

        if (routeTravelDirection >= 0)
        {
            int nextIndex = currentWay.GetNextRouteNodeIndexNoLoop(routeSequenceIndex, currentRouteNodeIndex);
            if (nextIndex >= 0)
                return nextIndex;

            routeTravelDirection = -1;
            int previousIndex = currentWay.GetPreviousRouteNodeIndexNoLoop(routeSequenceIndex, currentRouteNodeIndex);
            return previousIndex >= 0 ? previousIndex : currentRouteNodeIndex;
        }

        int reverseIndex = currentWay.GetPreviousRouteNodeIndexNoLoop(routeSequenceIndex, currentRouteNodeIndex);
        if (reverseIndex >= 0)
            return reverseIndex;

        routeTravelDirection = 1;
        int forwardIndex = currentWay.GetNextRouteNodeIndexNoLoop(routeSequenceIndex, currentRouteNodeIndex);
        return forwardIndex >= 0 ? forwardIndex : currentRouteNodeIndex;
    }

    private IEnumerator ReturnAlongRouteSequence()
    {
        if (currentWay == null || routeSequenceIndex == int.MinValue)
            yield break;

        int returnNodeIndex = currentRouteNodeIndex >= 0
            ? currentRouteNodeIndex
            : currentWay.GetClosestRouteNodeIndex(routeSequenceIndex, transform.position);

        while (returnNodeIndex >= 0)
        {
            if (currentWay.TryGetRouteNode(routeSequenceIndex, returnNodeIndex, out Vector3 worldPoint))
                yield return MoveToRoutine(worldPoint, false, null);

            returnNodeIndex = currentWay.GetPreviousRouteNodeIndexNoLoop(routeSequenceIndex, returnNodeIndex);
        }
    }

    private IEnumerator MoveToRouteNodeRoutine(int routeNodeIndex)
    {
        if (currentWay == null || routeNodeIndex < 0)
            yield break;

        Way originalWay = currentWay;
        int originalRouteSequenceIndex = routeSequenceIndex;
        Vector3 worldPoint = transform.position;
        Transform routeNode = currentWay.GetRouteNodeTransform(routeSequenceIndex, routeNodeIndex);
        if (routeNode == null && !currentWay.TryGetRouteNode(routeSequenceIndex, routeNodeIndex, out worldPoint))
            yield break;

        Vector3 targetPoint = routeNode != null ? routeNode.position : worldPoint;
        yield return TravelWaySegmentRoutine(targetPoint);

        if (liftTravelEndedWithDespawn)
            yield break;

        if (currentWay == originalWay && routeSequenceIndex == originalRouteSequenceIndex)
            currentRouteNodeIndex = routeNodeIndex;
    }

    private void UpdateFacing(float deltaX)
    {
        if (Mathf.Abs(deltaX) < 0.001f)
            return;

        bool shouldFaceLeft = deltaX < 0f;
        if (facingLeft == shouldFaceLeft)
            return;

        facingLeft = shouldFaceLeft;
        Vector3 angles = transform.localEulerAngles;
        angles.y = facingLeft ? 0f : 180f;
        transform.localEulerAngles = angles;
    }

    private void ApplyBuildingFacingPreference()
    {
        if (targetBuilding == null || currentQueueSlot != Building.QueueSlot.Counter)
            return;

        facingLeft = !targetBuilding.CustomerDefaultFacesRight;
        Vector3 angles = transform.localEulerAngles;
        angles.y = facingLeft ? 0f : 180f;
        transform.localEulerAngles = angles;
    }

    private void UpdateHeldItemPosition(Vector2 localPosition)
    {
        if (heldItemInstance == null)
            return;

        heldItemInstance.transform.localPosition = localPosition;
        UpdateSortingOrders();
    }

    private void ClearHeldItem()
    {
        if (heldItemInstance != null)
        {
            VillageItemPool.Release(heldItemInstance);
            heldItemInstance = null;
        }

        heldItemSpriteRenderer = null;
        heldItemRenderers = null;
        RefreshSpriteRendererCache();
    }

    private void ApplyMovementVisualState()
    {
        VisualState walkingState = purchaseFinished ? VisualState.CarryingItem : VisualState.Walking;
        ApplyVisualState(transitioningToCarry ? VisualState.ReceivingItem : walkingState);
    }

    private void ApplyVisualState(VisualState state)
    {
        if (spriteRenderer == null || mutantBeingDestroyed)
            return;

        if (mutantRevealed && mutantSprite != null)
        {
            spriteRenderer.sprite = CurrentMutantSprite;
            return;
        }

        switch (state)
        {
            case VisualState.ReceivingItem:
                if (receiveItemSprite != null)
                    normalSprite = receiveItemSprite;
                break;
            case VisualState.CarryingItem:
                if (carryingWalkSprite != null)
                    normalSprite = carryingWalkSprite;
                break;
            default:
                if (walkingSprite != null)
                    normalSprite = walkingSprite;
                break;
        }
        if (surpriseRoutine == null && normalSprite != null)
            spriteRenderer.sprite = normalSprite;
    }

    private void ApplyWalkStretch()
    {
        if (spriteRenderer == null || jumpStartedAt.HasValue)
            return;

        float stretch = Mathf.Sin(Time.time * walkStretchFrequency) * walkStretchAmount;
        spriteRenderer.transform.localScale = new Vector3(
            visualBaseScale.x * (1f - stretch),
            visualBaseScale.y * (1f + stretch),
            visualBaseScale.z);
    }

    private void ResetWalkStretch()
    {
        if (spriteRenderer == null)
            return;

        spriteRenderer.transform.localScale = visualBaseScale;
    }

    private void UpdateSortingOrders()
    {
        int bodyOrder = sortingBaseOrder - Mathf.RoundToInt(transform.position.y * sortingOrderScale);
        bodyOrder = Mathf.Clamp(bodyOrder, minimumBodySortingOrder, maximumBodySortingOrder);

        if (sortingGroup != null)
        {
            if (spriteRenderer != null)
            {
                sortingGroup.sortingLayerID = spriteRenderer.sortingLayerID;
                sortingGroup.sortingLayerName = spriteRenderer.sortingLayerName;
            }

            sortingGroup.sortAtRoot = IsMutant || defaultSortAtRoot;
            sortingGroup.sortingOrder = IsMutant ? MutantSortingOrder : bodyOrder;
        }

        if (spriteRenderer != null)
            spriteRenderer.sortingOrder = 0;

        if (heldItemRenderers != null)
        {
            for (int i = 0; i < heldItemRenderers.Length; i++)
            {
                if (heldItemRenderers[i] != null)
                    heldItemRenderers[i].sortingOrder = 1;
            }
        }
        else if (heldItemSpriteRenderer != null)
        {
            heldItemSpriteRenderer.sortingOrder = 1;
        }
    }

    private void EnsureSortingGroup()
    {
        if (sortingGroup == null)
            sortingGroup = GetComponent<SortingGroup>();

        if (sortingGroup == null)
            sortingGroup = gameObject.AddComponent<SortingGroup>();

        defaultSortAtRoot = sortingGroup.sortAtRoot;
        if (spriteRenderer != null)
            sortingGroup.sortingLayerID = spriteRenderer.sortingLayerID;
    }

    private float GetRoamPauseDuration()
    {
        float minPause = Mathf.Max(0f, roamPauseMin);
        float maxPause = Mathf.Max(minPause, roamPauseMax);
        return maxPause <= 0f ? 0f : Random.Range(minPause, maxPause);
    }

    private IEnumerator TravelWaySegmentRoutine(Vector3 targetPoint)
    {
        Vector3 segmentStart = transform.position;
        targetPoint = WithFixedZ(targetPoint);
        liftTravelEndedWithDespawn = false;

        if (!IsMutant && !purchaseFinished &&
            !transitioningToCarry &&
            !purchaseSequenceRunning &&
            TryChoosePurchaseTargetAlongSegment(segmentStart, targetPoint, out Building building, out Path path, out Vector3 branchPoint))
        {
            pendingPurchaseBuilding = building;
            purchaseBranchPoint = branchPoint;
            purchaseBuildingRelocationVersion = building.RelocationVersion;
            yield return MoveToRoutine(branchPoint, false, null);

            if (pendingPurchaseBuilding != building)
            {
                yield return MoveToRoutine(targetPoint, false, null);
                yield break;
            }

            if (building != null && path != null && path.Building == building &&
                building.RelocationVersion == purchaseBuildingRelocationVersion &&
                building.TryEnterQueue(this, out Building.QueueSlot slot, out _))
            {
                purchaseSequenceRunning = true;
                targetBuilding = building;
                pendingPurchaseBuilding = null;
                currentPath = path;
                currentQueueSlot = slot;

                while (targetBuilding == building && !purchaseFinished)
                {
                    Vector3 queueTargetPosition = GetQueueSlotWorldPosition(building, currentQueueSlot);
                    Transform queueTargetTransform = GetQueueSlotTransform(building, currentQueueSlot);
                    bool isCounterSlot = currentQueueSlot == Building.QueueSlot.Counter;

                    if (queueTargetTransform != null)
                    {
                        yield return MoveToTransformRoutine(
                            queueTargetTransform,
                            queueTargetPosition,
                            isCounterSlot,
                            isCounterSlot ? building : null,
                            building,
                            currentQueueSlot);
                    }
                    else
                    {
                        yield return MoveToRoutine(
                            queueTargetPosition,
                            isCounterSlot,
                            isCounterSlot ? building : null,
                            building,
                            currentQueueSlot);
                    }

                    if (targetBuilding != building || purchaseFinished)
                        break;

                    if (currentQueueSlot != Building.QueueSlot.Counter)
                    {
                        while (targetBuilding == building &&
                               currentQueueSlot != Building.QueueSlot.Counter &&
                               !purchaseFinished)
                            yield return null;

                        continue;
                    }

                    while (targetBuilding == building &&
                           currentQueueSlot == Building.QueueSlot.Counter &&
                           !purchaseFinished)
                        yield return null;
                }

                while (transitioningToCarry)
                    yield return null;

                currentQueueSlot = Building.QueueSlot.None;

                yield return MoveToRoutine(branchPoint, false, null);

                if (targetBuilding == building)
                    targetBuilding = null;
                if (pendingPurchaseBuilding == building)
                    pendingPurchaseBuilding = null;
                purchaseSequenceRunning = false;
            }
            else if (pendingPurchaseBuilding == building)
            {
                pendingPurchaseBuilding = null;
            }
            purchaseBranchPoint = null;
        }

        if (canVisitSpecialBuilding &&
            !transitioningToCarry &&
            !purchaseSequenceRunning &&
            !hasVisitedSpecialBuildingThisTrip &&
            TryChooseSpecialBuildingTargetAlongSegment(segmentStart, targetPoint, out SpecialBuilding specialBuilding, out Path specialPath, out Vector3 specialBranchPoint))
        {
            targetSpecialBuilding = specialBuilding;
            currentPath = specialPath;

            yield return MoveToRoutine(specialBranchPoint, false, null);

            bool reachedSpecialEntrance = false;
            if (IsSpecialBuildingVisitApproachValid(specialBuilding, specialPath))
            {
                yield return MoveToSpecialBuildingEntranceRoutine(
                    specialBuilding,
                    specialPath,
                    success => reachedSpecialEntrance = success);
            }

            if (reachedSpecialEntrance && IsSpecialBuildingVisitApproachValid(specialBuilding, specialPath))
            {
                if (targetSpecialBuilding == specialBuilding)
                {
                    yield return VisitSpecialBuildingRoutine(specialBuilding);
                    if (specialBuildingVisitEndedWithDespawn)
                        yield break;
                    yield return MoveToRoutine(specialBranchPoint, false, null);
                }
            }
            else if (targetSpecialBuilding == specialBuilding)
            {
                targetSpecialBuilding = null;
                currentPath = null;
                yield return MoveToRoutine(specialBranchPoint, false, null);
            }

            if (targetSpecialBuilding == specialBuilding)
                targetSpecialBuilding = null;
        }

        if (!transitioningToCarry &&
            !purchaseSequenceRunning &&
            CanUseLift() &&
            currentWay != null &&
            Lift.TryChooseLiftAlongSegment(currentWay, segmentStart, targetPoint, lastUsedLiftThisTrip, out Lift lift, out int liftSide, out Vector3 liftBranchPoint))
        {
            yield return MoveToRoutine(liftBranchPoint, false, null);

            // TransportCustomer can wait for a platform before setting transportLift.
            ResetMutantJump();
            bool liftSucceeded = false;
            int destinationSide = liftSide;
            yield return lift.TransportCustomer(this, liftSide, transform.position, (success, arrivedSide) =>
            {
                liftSucceeded = success;
                destinationSide = arrivedSide;
            });
            if (liftSucceeded)
            {
                liftUseCountThisTrip++;
                lastUsedLiftThisTrip = lift;
                yield return ExitLiftWayRoutine(lift, destinationSide);
                yield break;
            }
        }

        yield return MoveToRoutine(targetPoint, false, null);
    }

    private bool IsInteractingWithBuilding(Building building)
    {
        return pendingPurchaseBuilding == building ||
            (targetBuilding == building && (purchaseSequenceRunning || currentQueueSlot != Building.QueueSlot.None));
    }

    private bool IsSpecialBuildingVisitApproachValid(SpecialBuilding specialBuilding, Path expectedPath)
    {
        if (specialBuilding == null || expectedPath == null)
            return false;

        if (targetSpecialBuilding != specialBuilding)
            return false;

        if (specialBuilding.IsRelocating || !specialBuilding.CanAcceptCustomers())
            return false;

        return specialBuilding.CurrentPath == expectedPath;
    }

    private IEnumerator MoveToSpecialBuildingEntranceRoutine(
        SpecialBuilding specialBuilding,
        Path expectedPath,
        System.Action<bool> onCompleted)
    {
        bool reachedDestination = false;
        if (specialBuilding != null)
        {
            Transform entranceTransform = specialBuilding.CustomerEntrance;
            Vector3 fallbackWorldPosition = entranceTransform != null ? entranceTransform.position : specialBuilding.transform.position;
            waitingAtCounter = false;
            activeMoveTargetTransform = entranceTransform;
            activeMoveTargetPosition = WithFixedZ(fallbackWorldPosition);

            while (true)
            {
                if (!IsSpecialBuildingVisitApproachValid(specialBuilding, expectedPath))
                    break;

                if (TryPauseWalkingForSurprise())
                {
                    yield return waitForFixedUpdate;
                    continue;
                }

                Vector3 moveTarget = GetCurrentMoveTargetPosition(fallbackWorldPosition);
                if (Vector3.Distance(transform.position, moveTarget) <= 0.03f)
                {
                    reachedDestination = true;
                    break;
                }

                Vector3 next = Vector3.MoveTowards(transform.position, moveTarget, GetWalkStep());
                next.z = fixedZ;
                UpdateFacing(next.x - transform.position.x);
                transform.position = next;
                if (body != null)
                    body.position = next;
                ApplyWalkStretch();
                UpdateSortingOrders();
                ApplyMovementVisualState();
                yield return waitForFixedUpdate;
            }

            if (reachedDestination)
            {
                Vector3 finalPosition = GetCurrentMoveTargetPosition(fallbackWorldPosition);
                transform.position = finalPosition;
                if (body != null)
                    body.position = finalPosition;
            }
        }

        ClearActiveMoveTarget();
        ResetWalkStretch();
        UpdateSortingOrders();
        onCompleted?.Invoke(reachedDestination);
    }

    private Vector3 GetQueueSlotWorldPosition(Building building, Building.QueueSlot slot)
    {
        if (building == null)
            return transform.position;

        switch (slot)
        {
            case Building.QueueSlot.Counter:
                return building.CustomerPoint.position;
            case Building.QueueSlot.Line1:
                return building.Line1Point.position;
            case Building.QueueSlot.Line2:
                return building.Line2Point.position;
            default:
                return transform.position;
        }
    }

    private Transform GetQueueSlotTransform(Building building, Building.QueueSlot slot)
    {
        if (building == null)
            return null;

        switch (slot)
        {
            case Building.QueueSlot.Counter:
                return building.CustomerPoint;
            case Building.QueueSlot.Line1:
                return building.Line1Point;
            case Building.QueueSlot.Line2:
                return building.Line2Point;
            default:
                return null;
        }
    }

    private Vector3 GetCurrentMoveTargetPosition(Vector3 fallbackWorldPosition)
    {
        if (activeMoveTargetTransform != null)
            activeMoveTargetPosition = WithFixedZ(activeMoveTargetTransform.position);
        else
            activeMoveTargetPosition = WithFixedZ(activeMoveTargetPosition == Vector3.zero ? fallbackWorldPosition : activeMoveTargetPosition);

        return activeMoveTargetPosition;
    }

    private void ClearActiveMoveTarget()
    {
        activeMoveTargetTransform = null;
    }

    private bool TryChoosePurchaseTargetAlongSegment(Vector3 start, Vector3 end, out Building building, out Path path, out Vector3 branchPoint)
    {
        building = null;
        path = null;
        branchPoint = end;

        if (currentWay == null)
            return false;

        float detectionDistance = Mathf.Max(0.6f, purchasePassDistance);
        float detectionSqrDistance = detectionDistance * detectionDistance;
        float bestT = float.MaxValue;
        var connectedPaths = currentWay.ConnectedPaths;
        for (int i = 0; i < connectedPaths.Count; i++)
        {
            Path candidatePath = connectedPaths[i];
            if (!IsValidPurchasePath(candidatePath))
                continue;

            Building candidateBuilding = candidatePath.Building;
            if (candidateBuilding == null)
                continue;
            if (cancelledPurchaseLocations != null &&
                cancelledPurchaseLocations.TryGetValue(candidateBuilding, out int cancelledVersion) &&
                cancelledVersion != candidateBuilding.RelocationVersion)
                continue;
            if (Random.value > candidateBuilding.GetPurchaseChance())
                continue;

            Vector3 pathPoint = WithFixedZ(candidatePath.transform.position);
            Vector3 customerPoint = WithFixedZ(candidateBuilding.CustomerPoint.position);
            Vector3 pathProjectedPoint = GetClosestPointOnSegment(start, end, pathPoint, out float pathT);
            Vector3 customerProjectedPoint = GetClosestPointOnSegment(start, end, customerPoint, out float customerT);

            float pathDistance = (pathPoint - pathProjectedPoint).sqrMagnitude;
            float customerDistance = (customerPoint - customerProjectedPoint).sqrMagnitude;
            float candidateDistance = Mathf.Min(pathDistance, customerDistance);
            if (candidateDistance > detectionSqrDistance)
                continue;

            float t = pathDistance <= customerDistance ? pathT : customerT;
            if (t >= bestT)
                continue;

            bestT = t;
            building = candidateBuilding;
            path = candidatePath;
            branchPoint = pathDistance <= customerDistance ? pathProjectedPoint : customerProjectedPoint;
        }

        return building != null && path != null;
    }

    private static bool IsValidPurchasePath(Path path)
    {
        if (path == null || path.Building == null)
            return false;

        Building building = path.Building;
        return building.IsAvailableForCustomerPurchases();
    }

    private bool TryChooseSpecialBuildingTargetAlongSegment(Vector3 start, Vector3 end, out SpecialBuilding specialBuilding, out Path path, out Vector3 branchPoint)
    {
        specialBuilding = null;
        path = null;
        branchPoint = end;

        if (currentWay == null)
            return false;

        float detectionDistance = Mathf.Max(0.6f, purchasePassDistance);
        float detectionSqrDistance = detectionDistance * detectionDistance;
        float bestT = float.MaxValue;
        var connectedPaths = currentWay.ConnectedPaths;
        for (int i = 0; i < connectedPaths.Count; i++)
        {
            Path candidatePath = connectedPaths[i];
            if (candidatePath == null)
                continue;

            SpecialBuilding candidate = candidatePath.SpecialBuilding;
            if (candidate == null || !candidate.CanAcceptCustomers() || Random.value > candidate.VisitChance)
                continue;

            Vector3 pathPoint = WithFixedZ(candidatePath.transform.position);
            Vector3 entrancePoint = WithFixedZ(candidate.CustomerEntrance.position);
            Vector3 pathProjectedPoint = GetClosestPointOnSegment(start, end, pathPoint, out float pathT);
            Vector3 entranceProjectedPoint = GetClosestPointOnSegment(start, end, entrancePoint, out float entranceT);

            float pathDistance = (pathPoint - pathProjectedPoint).sqrMagnitude;
            float entranceDistance = (entrancePoint - entranceProjectedPoint).sqrMagnitude;
            float candidateDistance = Mathf.Min(pathDistance, entranceDistance);
            if (candidateDistance > detectionSqrDistance)
                continue;

            float t = pathDistance <= entranceDistance ? pathT : entranceT;
            if (t >= bestT)
                continue;

            bestT = t;
            specialBuilding = candidate;
            path = candidatePath;
            branchPoint = pathDistance <= entranceDistance ? pathProjectedPoint : entranceProjectedPoint;
        }

        return specialBuilding != null && path != null;
    }

    public IEnumerator MoveDirectToPointRoutine(Vector3 worldPoint)
    {
        yield return MoveToRoutine(worldPoint, false, null);
    }

    public void AttachToCarrier(Transform carrier, Vector3 localPosition)
    {
        ResetMutantJump();
        ClearSurprise();
        ClearActiveMoveTarget();
        waitingAtCounter = false;
        isCarried = true;

        if (body != null)
        {
            body.linearVelocity = Vector2.zero;
            body.simulated = IsMutant;
            if (IsMutant)
            {
                bodyTypeBeforeRide = body.bodyType;
                interpolationBeforeRide = body.interpolation;
                usesCarriedMutantPhysics = true;
                body.bodyType = RigidbodyType2D.Kinematic;
                body.interpolation = RigidbodyInterpolation2D.None;
            }
        }

        if (bodyCollider != null)
            bodyCollider.enabled = IsMutant;

        transform.SetParent(carrier, true);
        transform.localPosition = new Vector3(localPosition.x, localPosition.y, 0f);
        ResetWalkStretch();
        UpdateSortingOrders();
    }

    public void DetachFromCarrier(Vector3 worldPosition)
    {
        transform.SetParent(null, true);
        Vector3 detachedPosition = WithFixedZ(worldPosition);
        transform.position = detachedPosition;
        RestoreCarriedPhysics();

        if (body != null)
        {
            body.simulated = true;
            body.position = detachedPosition;
            body.linearVelocity = Vector2.zero;
        }

        if (bodyCollider != null)
            bodyCollider.enabled = true;

        ResetWalkStretch();
        UpdateSortingOrders();
    }

    internal void SetTransportLift(Lift lift) => transportLift = lift;

    private void CancelLiftTransport()
    {
        Lift lift = transportLift;
        transportLift = null;
        if (lift != null) lift.CancelCustomerTransport(this);
    }

    private void RestoreCarriedPhysics()
    {
        isCarried = false;
        if (!usesCarriedMutantPhysics) return;
        usesCarriedMutantPhysics = false;
        body.bodyType = bodyTypeBeforeRide;
        body.interpolation = interpolationBeforeRide;
    }

    private IEnumerator ExitLiftWayRoutine(Lift lift, int destinationSide)
    {
        if (lift == null || !lift.TryGetConnectedWay(destinationSide, out Way destinationWay) || destinationWay == null)
            yield break;

        currentWay = destinationWay;
        currentPath = null;
        targetBuilding = null;
        pendingPurchaseBuilding = null;
        targetSpecialBuilding = null;

        destinationWay.TryGetSpawnEntrance(out Entrance destinationEntrance);
        sourceEntrance = destinationEntrance;

        if (!TryGetClosestRouteNode(destinationWay, transform.position, out int destinationSequenceIndex, out int closestNodeIndex))
        {
            if (destinationEntrance != null)
                yield return MoveToRoutine(destinationEntrance.DespawnWorldPosition, false, null);

            liftTravelEndedWithDespawn = true;
            ownerEntranceManagement?.RecycleCustomer(this);
            yield break;
        }

        routeSequenceIndex = destinationSequenceIndex;
        currentRouteNodeIndex = closestNodeIndex;
        routeTravelDirection = -1;

        Vector3 closestPoint = transform.position;
        if (destinationWay.TryGetRouteNode(destinationSequenceIndex, closestNodeIndex, out closestPoint))
            yield return TravelWaySegmentRoutine(closestPoint);

        if (liftTravelEndedWithDespawn)
            yield break;

        int exitNodeIndex = destinationWay.GetPreviousRouteNodeIndexNoLoop(destinationSequenceIndex, closestNodeIndex);
        while (exitNodeIndex >= 0)
        {
            Vector3 nodePoint = transform.position;
            if (destinationWay.TryGetRouteNode(destinationSequenceIndex, exitNodeIndex, out nodePoint))
                yield return TravelWaySegmentRoutine(nodePoint);

            if (liftTravelEndedWithDespawn)
                yield break;

            currentRouteNodeIndex = exitNodeIndex;
            exitNodeIndex = destinationWay.GetPreviousRouteNodeIndexNoLoop(destinationSequenceIndex, exitNodeIndex);
        }

        if (destinationEntrance != null)
            yield return MoveToRoutine(destinationEntrance.DespawnWorldPosition, false, null);

        liftTravelEndedWithDespawn = true;
        ownerEntranceManagement?.RecycleCustomer(this);
    }

    private static bool TryGetClosestRouteNode(Way way, Vector3 worldPosition, out int sequenceIndex, out int nodeIndex)
    {
        sequenceIndex = int.MinValue;
        nodeIndex = -1;
        if (way == null)
            return false;

        float bestDistance = float.MaxValue;
        IReadOnlyList<Way.RouteSequence> sequences = way.RouteSequences;
        for (int i = 0; i < sequences.Count; i++)
        {
            int candidateNodeIndex = way.GetClosestRouteNodeIndex(i, worldPosition);
            if (candidateNodeIndex < 0 || !way.TryGetRouteNode(i, candidateNodeIndex, out Vector3 nodePoint))
                continue;

            float distance = (nodePoint - worldPosition).sqrMagnitude;
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            sequenceIndex = i;
            nodeIndex = candidateNodeIndex;
        }

        return sequenceIndex != int.MinValue && nodeIndex >= 0;
    }

    private bool CanUseLift()
    {
        if (liftUseCountThisTrip >= MaxLiftUsesPerTrip)
            return false;

        return TripTime >= spawnedAtTime + LiftUseBlockAfterSpawnSeconds;
    }

    private IEnumerator VisitSpecialBuildingRoutine(SpecialBuilding specialBuilding)
    {
        if (specialBuilding == null)
            yield break;

        const float visitSeconds = 20f;
        ClearSurprise();
        ClearHeldItem();
        purchaseFinished = false;
        transitioningToCarry = false;
        purchaseSequenceRunning = false;
        purchaseReceiveRoutineVersion++;
        ApplyVisualState(VisualState.Walking);
        hasVisitedSpecialBuildingThisTrip = true;
        specialBuildingRelocatedDuringVisit = false;
        specialBuildingVisitEndedWithDespawn = false;
        enteredSpecialBuildingPath = specialBuilding.CurrentPath;
        specialBuilding.RegisterInsideCustomer(this);
        SetTemporaryVisibility(false);
        lifeEndTime += visitSeconds;
        yield return new WaitForSeconds(visitSeconds);

        if (targetSpecialBuilding != specialBuilding)
        {
            RestoreAfterSpecialBuildingVisit(specialBuilding);
            specialBuilding.UnregisterInsideCustomer(this);
            yield break;
        }

        while (specialBuilding != null && specialBuilding.IsRelocating)
            yield return null;

        if (specialBuilding != null && specialBuilding.CurrentPath == null && specialBuildingRelocatedDuringVisit)
        {
            float waitDeadline = Time.time + 1f;
            while (specialBuilding != null &&
                   specialBuilding.CurrentPath == null &&
                   Time.time < waitDeadline)
            {
                yield return null;
            }
        }

        if (targetSpecialBuilding != specialBuilding)
        {
            RestoreAfterSpecialBuildingVisit(specialBuilding);
            specialBuilding.UnregisterInsideCustomer(this);
            yield break;
        }

        bool exitViaInstalledWay = ShouldExitSpecialBuildingViaInstalledWay(specialBuilding);
        if (exitViaInstalledWay)
        {
            specialBuilding.UnregisterInsideCustomer(this);
            SetTemporaryVisibility(true);
            Vector3 exitStartPosition = WithFixedZ(specialBuilding.CustomerEntrance.position);
            transform.position = exitStartPosition;
            if (body != null)
                body.position = exitStartPosition;
            yield return ExitSpecialBuildingViaInstalledWayAndDespawn(specialBuilding);
            yield break;
        }

        Vector3 respawnPosition = WithFixedZ(specialBuilding.CustomerEntrance.position);
        transform.position = respawnPosition;
        if (body != null)
            body.position = respawnPosition;
        SetTemporaryVisibility(true);
        specialBuilding.UnregisterInsideCustomer(this);
        enteredSpecialBuildingPath = null;
    }

    private void RestoreAfterSpecialBuildingVisit(SpecialBuilding specialBuilding)
    {
        if (specialBuilding != null)
        {
            Vector3 restorePosition = WithFixedZ(specialBuilding.CustomerEntrance.position);
            transform.position = restorePosition;
            if (body != null)
                body.position = restorePosition;
        }

        SetTemporaryVisibility(true);
        enteredSpecialBuildingPath = null;
    }

    private void SetTemporaryVisibility(bool visible)
    {
        RefreshSpriteRendererCache();
        if (satisfactionEmojiInstance != null) satisfactionEmojiInstance.SetActive(visible);
        if (clickEmojiInstance != null) clickEmojiInstance.SetActive(visible);

        if (bodyCollider != null)
            bodyCollider.enabled = visible;
        if (mutantHitbox != null)
            mutantHitbox.enabled = visible;

        if (body != null)
            body.simulated = visible;

        for (int i = 0; i < allSpriteRenderers.Length; i++)
        {
            if (allSpriteRenderers[i] != null)
                allSpriteRenderers[i].enabled = visible;
        }

        if (spriteRenderer != null)
            spriteRenderer.enabled = visible;
    }

    private void RefreshSpriteRendererCache()
    {
        allSpriteRenderers = GetComponentsInChildren<SpriteRenderer>(true);
    }

    private bool ShouldExitSpecialBuildingViaInstalledWay(SpecialBuilding specialBuilding)
    {
        if (specialBuilding == null)
            return false;

        if (specialBuildingRelocatedDuringVisit || specialBuilding.IsRelocating)
            return true;

        Path installedPath = specialBuilding.CurrentPath;
        if (installedPath == null)
            return false;

        return installedPath != enteredSpecialBuildingPath;
    }

    private IEnumerator ExitSpecialBuildingViaInstalledWayAndDespawn(SpecialBuilding specialBuilding)
    {
        if (specialBuilding == null || specialBuilding.CurrentPath == null)
        {
            targetSpecialBuilding = null;
            enteredSpecialBuildingPath = null;
            specialBuildingVisitEndedWithDespawn = true;
            ownerEntranceManagement?.RecycleCustomer(this);
            yield break;
        }

        Path installedPath = specialBuilding.CurrentPath;
        if (!TryResolveInstalledWayExit(installedPath, transform.position, out Way exitWay, out Entrance exitEntrance, out int exitRouteSequenceIndex))
        {
            targetSpecialBuilding = null;
            enteredSpecialBuildingPath = null;
            specialBuildingVisitEndedWithDespawn = true;
            ownerEntranceManagement?.RecycleCustomer(this);
            yield break;
        }

        if (exitRouteSequenceIndex != int.MinValue)
        {
            int closestNodeIndex = exitWay.GetClosestRouteNodeIndex(exitRouteSequenceIndex, transform.position);
            while (closestNodeIndex >= 0)
            {
                Vector3 nodePoint = transform.position;
                if (exitWay.TryGetRouteNode(exitRouteSequenceIndex, closestNodeIndex, out nodePoint))
                    yield return MoveToRoutine(nodePoint, false, null);

                closestNodeIndex = exitWay.GetPreviousRouteNodeIndexNoLoop(exitRouteSequenceIndex, closestNodeIndex);
            }
        }

        if (exitEntrance != null)
            yield return MoveToRoutine(exitEntrance.DespawnWorldPosition, false, null);

        currentWay = exitWay;
        currentPath = installedPath;
        sourceEntrance = exitEntrance;
        routeSequenceIndex = exitRouteSequenceIndex;
        currentRouteNodeIndex = -1;
        targetSpecialBuilding = null;
        enteredSpecialBuildingPath = null;
        specialBuildingVisitEndedWithDespawn = true;
        ownerEntranceManagement?.RecycleCustomer(this);
    }

    private bool TryResolveInstalledWayExit(Path installedPath, Vector3 worldPosition, out Way exitWay, out Entrance exitEntrance, out int exitRouteSequenceIndex)
    {
        exitWay = null;
        exitEntrance = null;
        exitRouteSequenceIndex = int.MinValue;
        if (installedPath == null)
            return false;

        Way[] allWays = FindObjectsByType<Way>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        float bestScore = float.MaxValue;

        for (int i = 0; i < allWays.Length; i++)
        {
            Way candidateWay = allWays[i];
            if (candidateWay == null || !IsWayConnectedToPath(candidateWay, installedPath))
                continue;

            Entrance candidateEntrance = GetClosestConnectedEntrance(candidateWay, worldPosition);
            if (candidateEntrance == null)
                continue;

            int candidateSequenceIndex = GetBestExitRouteSequenceIndex(candidateWay, worldPosition, candidateEntrance.SpawnWorldPosition);
            float score = GetInstalledWayExitScore(candidateWay, candidateSequenceIndex, worldPosition, candidateEntrance.SpawnWorldPosition);
            if (score >= bestScore)
                continue;

            bestScore = score;
            exitWay = candidateWay;
            exitEntrance = candidateEntrance;
            exitRouteSequenceIndex = candidateSequenceIndex;
        }

        return exitWay != null && exitEntrance != null;
    }

    private static bool IsWayConnectedToPath(Way way, Path path)
    {
        if (way == null || path == null)
            return false;

        IReadOnlyList<Path> connectedPaths = way.ConnectedPaths;
        for (int i = 0; i < connectedPaths.Count; i++)
        {
            if (connectedPaths[i] == path)
                return true;
        }

        return false;
    }

    private static Entrance GetClosestConnectedEntrance(Way way, Vector3 worldPosition)
    {
        if (way == null)
            return null;

        Entrance closestEntrance = null;
        float bestDistance = float.MaxValue;
        IReadOnlyList<Entrance> entrances = way.ConnectedEntrances;
        for (int i = 0; i < entrances.Count; i++)
        {
            Entrance candidate = entrances[i];
            if (candidate == null)
                continue;

            float distance = (candidate.SpawnWorldPosition - worldPosition).sqrMagnitude;
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            closestEntrance = candidate;
        }

        return closestEntrance;
    }

    private static int GetBestExitRouteSequenceIndex(Way way, Vector3 worldPosition, Vector3 entrancePosition)
    {
        if (way == null)
            return int.MinValue;

        float bestScore = float.MaxValue;
        int bestSequenceIndex = int.MinValue;
        IReadOnlyList<Way.RouteSequence> sequences = way.RouteSequences;
        for (int i = 0; i < sequences.Count; i++)
        {
            int firstNodeIndex = way.GetFirstRouteNodeIndex(i);
            if (firstNodeIndex < 0 || !way.TryGetRouteNode(i, firstNodeIndex, out Vector3 firstNodePosition))
                continue;

            int closestNodeIndex = way.GetClosestRouteNodeIndex(i, worldPosition);
            if (closestNodeIndex < 0 || !way.TryGetRouteNode(i, closestNodeIndex, out Vector3 closestNodePosition))
                continue;

            float score =
                (closestNodePosition - worldPosition).sqrMagnitude +
                (firstNodePosition - entrancePosition).sqrMagnitude;

            if (score >= bestScore)
                continue;

            bestScore = score;
            bestSequenceIndex = i;
        }

        return bestSequenceIndex;
    }

    private static float GetInstalledWayExitScore(Way way, int routeSequenceIndex, Vector3 worldPosition, Vector3 entrancePosition)
    {
        if (way == null)
            return float.MaxValue;

        if (routeSequenceIndex == int.MinValue)
            return (way.transform.position - worldPosition).sqrMagnitude + (entrancePosition - worldPosition).sqrMagnitude;

        int closestNodeIndex = way.GetClosestRouteNodeIndex(routeSequenceIndex, worldPosition);
        int firstNodeIndex = way.GetFirstRouteNodeIndex(routeSequenceIndex);

        float score = 0f;
        if (closestNodeIndex >= 0 && way.TryGetRouteNode(routeSequenceIndex, closestNodeIndex, out Vector3 closestNodePosition))
            score += (closestNodePosition - worldPosition).sqrMagnitude;

        if (firstNodeIndex >= 0 && way.TryGetRouteNode(routeSequenceIndex, firstNodeIndex, out Vector3 firstNodePosition))
            score += (firstNodePosition - entrancePosition).sqrMagnitude;

        return score;
    }

    private static Vector3 GetClosestPointOnSegment(Vector3 start, Vector3 end, Vector3 point, out float t)
    {
        Vector3 segment = end - start;
        float lengthSqr = segment.sqrMagnitude;
        if (lengthSqr <= Mathf.Epsilon)
        {
            t = 0f;
            return start;
        }

        t = Mathf.Clamp01(Vector3.Dot(point - start, segment) / lengthSqr);
        return start + segment * t;
    }
}

public static class VillageItemPool
{
    private sealed class PoolMarker : MonoBehaviour
    {
        public GameObject sourcePrefab;
    }

    private static readonly System.Collections.Generic.Dictionary<int, System.Collections.Generic.Queue<GameObject>> Pools =
        new System.Collections.Generic.Dictionary<int, System.Collections.Generic.Queue<GameObject>>();

    public static GameObject Spawn(GameObject prefab, Transform parent)
    {
        if (prefab == null)
            return null;

        int key = prefab.GetInstanceID();
        if (!Pools.TryGetValue(key, out System.Collections.Generic.Queue<GameObject> pool))
        {
            pool = new System.Collections.Generic.Queue<GameObject>();
            Pools.Add(key, pool);
        }

        GameObject instance = null;
        while (pool.Count > 0 && instance == null)
            instance = pool.Dequeue();

        if (instance == null)
        {
            instance = Object.Instantiate(prefab);
            PoolMarker marker = instance.GetComponent<PoolMarker>();
            if (marker == null)
                marker = instance.AddComponent<PoolMarker>();

            marker.sourcePrefab = prefab;
        }

        instance.transform.SetParent(parent, false);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.SetActive(true);
        return instance;
    }

    public static void Release(GameObject instance)
    {
        if (instance == null)
            return;

        PoolMarker marker = instance.GetComponent<PoolMarker>();
        if (marker == null || marker.sourcePrefab == null)
        {
            Object.Destroy(instance);
            return;
        }

        int key = marker.sourcePrefab.GetInstanceID();
        if (!Pools.TryGetValue(key, out System.Collections.Generic.Queue<GameObject> pool))
        {
            pool = new System.Collections.Generic.Queue<GameObject>();
            Pools.Add(key, pool);
        }

        instance.SetActive(false);
        instance.transform.SetParent(null, false);
        pool.Enqueue(instance);
    }
}
