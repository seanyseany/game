using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(Collider2D))]
[RequireComponent(typeof(Rigidbody2D))]
public class Villan : MonoBehaviour
{
    private static readonly Dictionary<int, Queue<Villan>> PoolsByPrefab = new Dictionary<int, Queue<Villan>>();
    private static readonly List<Villan> activeVillans = new List<Villan>();
    internal static IReadOnlyList<Villan> ActiveVillans => activeVillans;
    private const float ArriveDistance = 0.03f;
    private const float HitFlashDuration = 0.1f;
    private const float HitFlashStrength = 0.8f;
    private const int SortingOrderOffsetCycle = 20;
    private static int nextSortingOrderOffset;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetScenePools()
    {
        PoolsByPrefab.Clear();
        activeVillans.Clear();
        nextSortingOrderOffset = 0;
        SceneManager.sceneUnloaded -= ClearUnloadedScene;
        SceneManager.sceneUnloaded += ClearUnloadedScene;
    }

    private static void ClearUnloadedScene(Scene scene) => ScenePoolCleanup.RemoveUnloaded(PoolsByPrefab, scene);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void RebuildActiveVillans()
    {
        // Also restore registration when entering Play with scene reload disabled.
        activeVillans.Clear();
        foreach (Villan villan in FindObjectsByType<Villan>(FindObjectsSortMode.None))
        {
            if (villan.isActiveAndEnabled) activeVillans.Add(villan);
        }
    }

    [FormerlySerializedAs("baseMoveSpeed")]
    [SerializeField] private float moveSpeed = 2f;
    [SerializeField] private int hitCount = 1;
    [SerializeField, Min(1), Tooltip("일반 공격과 별도로 처치에 필요한 스나이퍼 명중 횟수")]
    private int sniperHitCount = 1;
    [SerializeField, Min(0), Tooltip("마을회관 충돌 시 감소시키는 마을 점수")]
    private int villageScoreDamage = 1;
    [SerializeField] private SpriteRenderer spriteRenderer;
    [HideInInspector] [SerializeField] private Transform aimTarget;
    [HideInInspector] [SerializeField] private Animator animator;

    private const string DestroyTrigger = "destroy";

    private VillanPath path;
    private Rigidbody2D body;
    private Villan sourcePrefab;
    private int currentHitCount;
    private int currentSniperHitCount;
    private float currentMoveSpeed;
    private int routeIndex;
    private bool dead;
    private bool facingLeft = true;
    private bool returningToPool;
    private Vector3 originalLocalScale = Vector3.one;
    private Vector3 originalLocalEulerAngles;
    private int prefabPoolKey;
    private int baseSortingOrder;
    private Color colorBeforeHit;
    private double hitFlashUntil;

    public Transform AimTarget => aimTarget != null ? aimTarget : transform;
    public int VillageScoreDamage => Mathf.Max(0, villageScoreDamage);

    private void OnEnable()
    {
        if (!activeVillans.Contains(this)) activeVillans.Add(this);
    }

    private void OnDisable()
    {
        ClearHitFlash();
        activeVillans.Remove(this);
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        body.gravityScale = 0f;
        GetComponent<Collider2D>().isTrigger = true;
        if (spriteRenderer == null)
            spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer != null)
            baseSortingOrder = spriteRenderer.sortingOrder;
        if (animator == null)
            animator = GetComponentInChildren<Animator>();
        originalLocalScale = transform.localScale;
        originalLocalEulerAngles = transform.localEulerAngles;
    }

    private void Update()
    {
        if (hitFlashUntil > 0 && Time.timeAsDouble >= hitFlashUntil)
            ClearHitFlash();

        if (dead || returningToPool || path == null)
            return;

        MoveAlongRoute();
    }

    public static Villan Spawn(Villan prefab, VillanPath nextPath, int nextLevel)
    {
        if (prefab == null)
            return null;

        int poolKey = prefab.GetInstanceID();
        if (!PoolsByPrefab.TryGetValue(poolKey, out Queue<Villan> pool))
        {
            pool = new Queue<Villan>();
            PoolsByPrefab.Add(poolKey, pool);
        }

        Villan villan = null;
        while (pool.Count > 0 && villan == null)
            villan = pool.Dequeue();

        if (villan == null)
        {
            villan = Instantiate(prefab);
            villan.sourcePrefab = prefab;
            villan.prefabPoolKey = poolKey;
        }
        else
        {
            villan.gameObject.SetActive(true);
        }

        villan.Initialize(nextPath, nextLevel);
        return villan;
    }

    public void Initialize(VillanPath nextPath, int nextLevel)
    {
        ClearHitFlash();
        path = nextPath;
        dead = false;
        returningToPool = false;
        routeIndex = 0;
        StopAllCoroutines();
        ResetOrientation();
        transform.position = path != null ? path.EntranceWorldPosition : transform.position;
        if (body != null)
            body.position = transform.position;
        body.linearVelocity = Vector2.zero;

        transform.localScale = originalLocalScale;
        currentHitCount = Mathf.Max(1, hitCount);
        currentSniperHitCount = Mathf.Max(1, sniperHitCount);
        currentMoveSpeed = Mathf.Max(0.2f, moveSpeed);
        ApplySpawnSortingOrderOffset();
    }

    public bool TakeDamage(int amount) => ApplyDamage(ref currentHitCount, amount);

    internal bool TakeSniperHit() => ApplyDamage(ref currentSniperHitCount, 1);

    private bool ApplyDamage(ref int remaining, int amount)
    {
        if (dead || returningToPool || !isActiveAndEnabled)
            return false;

        ShowHitFlash();
        remaining = Mathf.Max(0, remaining - Mathf.Max(1, amount));
        if (remaining == 0)
            StartCoroutine(DieRoutine());
        return true;
    }

    private void ShowHitFlash()
    {
        if (spriteRenderer == null) return;
        if (hitFlashUntil == 0)
        {
            colorBeforeHit = spriteRenderer.color;
            var red = new Color(1f, 0f, 0f, colorBeforeHit.a);
            spriteRenderer.color = Color.Lerp(colorBeforeHit, red, HitFlashStrength);
        }
        hitFlashUntil = Time.timeAsDouble + HitFlashDuration;
    }

    private void ClearHitFlash()
    {
        if (hitFlashUntil > 0 && spriteRenderer != null)
            spriteRenderer.color = colorBeforeHit;
        hitFlashUntil = 0;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (dead || returningToPool || other == null)
            return;

        VillageTownHall townHall = other.GetComponentInParent<VillageTownHall>();
        if (townHall != null)
        {
            townHall.TakeDamage(VillageScoreDamage);
            StartCoroutine(DieRoutine());
            return;
        }

        Bank bank = other.GetComponentInParent<Bank>();
        if (bank != null)
        {
            bank.TakeDamage(VillageScoreDamage);
            StartCoroutine(DieRoutine());
        }
    }

    private IEnumerator DieRoutine()
    {
        if (dead)
            yield break;

        dead = true;
        returningToPool = true;
        body.linearVelocity = Vector2.zero;

        if (animator != null)
        {
            animator.SetTrigger(DestroyTrigger);
            yield return new WaitForSeconds(0.3f);
        }

        ReturnToPool();
    }

    private void UpdateFacing(bool shouldFaceLeft)
    {
        if (facingLeft == shouldFaceLeft)
            return;

        facingLeft = shouldFaceLeft;
        Vector3 angles = transform.localEulerAngles;
        angles.y = facingLeft ? 0f : 180f;
        transform.localEulerAngles = angles;
    }

    private void MoveAlongRoute()
    {
        if (path == null || routeIndex >= path.MovePoints.Count)
        {
            StartCoroutine(ReturnToPoolAtRouteEnd());
            return;
        }

        Vector3 target = path.GetMovePointPosition(routeIndex);
        Vector3 next = Vector3.MoveTowards(transform.position, target, currentMoveSpeed * Time.deltaTime);
        float deltaX = next.x - transform.position.x;
        if (Mathf.Abs(deltaX) > 0.0001f)
            UpdateFacing(deltaX < 0f);

        transform.position = next;
        if (body != null)
            body.position = next;

        if (Vector3.Distance(transform.position, target) > ArriveDistance)
            return;

        Transform reachedPoint = path.MovePoints[routeIndex];
        if (path.IsFlipPoint(reachedPoint))
            UpdateFacing(!facingLeft);

        routeIndex++;
    }

    private IEnumerator ReturnToPoolAtRouteEnd()
    {
        if (returningToPool)
            yield break;

        returningToPool = true;
        if (body != null)
            body.linearVelocity = Vector2.zero;

        yield return null;
        ReturnToPool();
    }

    private void ReturnToPool()
    {
        ResetOrientation();
        path = null;
        routeIndex = 0;
        dead = false;
        returningToPool = false;

        if (!PoolsByPrefab.TryGetValue(prefabPoolKey, out Queue<Villan> pool))
        {
            pool = new Queue<Villan>();
            PoolsByPrefab.Add(prefabPoolKey, pool);
        }

        gameObject.SetActive(false);
        pool.Enqueue(this);
    }

    private void ResetOrientation()
    {
        facingLeft = true;
        transform.localEulerAngles = originalLocalEulerAngles;
    }

    private void ApplySpawnSortingOrderOffset()
    {
        if (spriteRenderer == null)
            return;

        spriteRenderer.sortingOrder = baseSortingOrder + nextSortingOrderOffset;
        nextSortingOrderOffset = (nextSortingOrderOffset + 1) % SortingOrderOffsetCycle;
    }
}
