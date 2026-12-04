using UnityEngine;
using System.Collections.Generic;

[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(SpriteRenderer))]
public class ZigzagLightning : MonoBehaviour, IRageTransformPauseHandler
{
    private struct BossTargetRefs
    {
        public Boss boss;
        public BossSlime bossSlime;
        public MiniBoss miniBoss;
    }

    [Header("Settings")]
    public float life = 0.5f;
    [HideInInspector] public int damage;

    [SerializeField] private bool colliderEnabledOnSpawn = true;
    [SerializeField] private bool usePool = true;
    [SerializeField] private string poolTag = "";

    [Header("Attack Animations")]
    [Tooltip("첫 번째 공격 애니메이션. 비워 두면 Animator의 기존 클립을 사용합니다.")]
    [SerializeField] private AnimationClip firstAttackAnimation;
    [Tooltip("두 번째 공격 애니메이션. 비워 두면 첫 번째 애니메이션을 사용합니다.")]
    [SerializeField] private AnimationClip secondAttackAnimation;

    private Player owner;
    public Player Owner => owner;
    internal bool IsRageAttack { get; private set; }
    internal int ItemBossAttackId { get; set; }
    public void DespawnNow() => Despawn();
    public void SetOwner(Player value)
    {
        owner = value;
        IsRageAttack = value != null && value.IsRageModeActive();
    }

    internal bool TryRegisterItemBossContact(GameObject target) =>
        isActiveAndEnabled && owner != null && hitTargets.Add(target);

    private Animator animator;
    private AnimatorOverrideController attackAnimatorOverride;
    private AnimationClip originalAttackAnimation;
    private Collider2D hitCollider;
    private float despawnAtTime = -1f;
    private float pausedRemainingLife = -1f;
    private readonly HashSet<GameObject> hitTargets = new HashSet<GameObject>();
    private static readonly Dictionary<int, BossTargetRefs> bossTargetCache = new Dictionary<int, BossTargetRefs>(64);
    private Coroutine lifeCo;

    private void Awake()
    {
        animator = GetComponent<Animator>();

        var rb = GetComponent<Rigidbody2D>();
        rb.bodyType = RigidbodyType2D.Kinematic;
        rb.gravityScale = 0f;
        rb.simulated = true;

        hitCollider = GetComponent<Collider2D>();
        if (hitCollider != null)
            hitCollider.isTrigger = true;
    }

    private void OnEnable()
    {
        owner = null;
        IsRageAttack = false;
        ItemBossAttackId = 0;
        hitTargets.Clear();
        if (hitCollider != null)
            hitCollider.enabled = colliderEnabledOnSpawn;
        if (animator != null && animator.runtimeAnimatorController != null)
        {
            animator.Rebind();
            animator.Update(0f);
            animator.Play(0, 0, 0f);
            animator.Update(0f);
        }

        if (lifeCo != null) StopCoroutine(lifeCo);
        despawnAtTime = Time.time + Mathf.Max(0.01f, life);
        pausedRemainingLife = -1f;
        lifeCo = StartCoroutine(CoLife());
    }

    private void OnDisable()
    {
        if (lifeCo != null)
        {
            StopCoroutine(lifeCo);
            lifeCo = null;
        }
    }

    private void OnDestroy()
    {
        if (attackAnimatorOverride != null)
            Destroy(attackAnimatorOverride);
    }

    // 풀 준비 중에도 OnEnable이 호출되므로, 실제 공격 생성 후 플레이어가 호출한다.
    public void PlayAttackAnimation(bool useSecondAnimation)
    {
        if (animator == null || animator.runtimeAnimatorController == null)
            return;
        if (firstAttackAnimation == null && secondAttackAnimation == null)
            return;

        if (attackAnimatorOverride == null)
        {
            // RageLazer / RageLightning 컨트롤러는 단일 공격 클립을 사용한다.
            AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
            if (clips.Length == 0)
                return;

            originalAttackAnimation = clips[0];
            attackAnimatorOverride = new AnimatorOverrideController(animator.runtimeAnimatorController);
            animator.runtimeAnimatorController = attackAnimatorOverride;
        }

        AnimationClip clip = useSecondAnimation ? secondAttackAnimation : firstAttackAnimation;
        if (clip == null)
            clip = firstAttackAnimation != null ? firstAttackAnimation : originalAttackAnimation;

        attackAnimatorOverride[originalAttackAnimation] = clip;
        animator.Rebind();
        animator.Update(0f);
        animator.Play(0, 0, 0f);
        animator.Update(0f);
    }

    public void SetOrientation(Vector2 dir)
    {
        if (dir.sqrMagnitude < 0.0001f) return;
        float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
        transform.rotation = Quaternion.Euler(0f, 0f, ang);
    }

    public void ConfigurePooling(bool enablePool, string tag)
    {
        usePool = enablePool;
        poolTag = tag;
    }

    public void ActivateDamageHitbox(int damageValue, float lifeSeconds, bool enablePool, string tag)
    {
        damage = damageValue;
        life = Mathf.Max(0.01f, lifeSeconds);
        usePool = enablePool;
        poolTag = tag;

        if (hitCollider != null)
            hitCollider.enabled = true;

        if (!isActiveAndEnabled)
            return;

        if (lifeCo != null) StopCoroutine(lifeCo);
        despawnAtTime = Time.time + life;
        pausedRemainingLife = -1f;
        lifeCo = StartCoroutine(CoLife());
    }

    public void OnRageTransformPauseStarted()
    {
        if (!isActiveAndEnabled || despawnAtTime < 0f)
            return;

        pausedRemainingLife = Mathf.Max(0f, despawnAtTime - Time.time);
        if (lifeCo != null)
        {
            StopCoroutine(lifeCo);
            lifeCo = null;
        }
    }

    public void OnRageTransformPauseEnded()
    {
        if (!isActiveAndEnabled || pausedRemainingLife < 0f)
            return;

        despawnAtTime = Time.time + pausedRemainingLife;
        if (lifeCo != null)
            StopCoroutine(lifeCo);
        lifeCo = StartCoroutine(CoLife(Mathf.Max(0.01f, pausedRemainingLife)));
        pausedRemainingLife = -1f;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        ResolveBossTargets(other, out var boss, out var bossSlime);
        MiniBoss miniBoss = ResolveMiniBossTarget(other);

        bool isBoss = (boss != null) || (bossSlime != null) || other.CompareTag("Boss");
        bool isEnemy = other.CompareTag("Enemy-Slime") || other.CompareTag("Enemy-Vacteria");
        bool isMiniBoss = miniBoss != null;
        if (!isEnemy && !isBoss && !isMiniBoss) return;

        GameObject hitRoot = miniBoss != null
            ? miniBoss.gameObject
            : (bossSlime != null
            ? bossSlime.gameObject
            : (boss != null ? boss.gameObject : other.gameObject));

        if (hitTargets.Contains(hitRoot)) return;
        hitTargets.Add(hitRoot);

        if (bossSlime != null)
        {
            // Boss/BossSlime은 공격 stat(damage)을 쓰지 않고
            // "기본 1타 * 플레이어 배율"만 적용한다.
            float finalDamage = GetBossDamageMultiplier();
            bossSlime.TakeDamage(finalDamage);
            return;
        }

        if (boss != null)
        {
            // Boss/BossSlime은 공격 stat(damage)을 쓰지 않고
            // "기본 1타 * 플레이어 배율"만 적용한다.
            float finalDamage = GetBossDamageMultiplier();
            boss.TakeDamage(finalDamage);
            return;
        }

        if (miniBoss != null)
        {
            miniBoss.RegisterHitFromPlayerAttack(4);
            return;
        }

        int finalDamageInt = damage;
        var monster = other.GetComponent<Monster>() ?? other.GetComponentInParent<Monster>();
        if (monster != null)
        {
            monster.Hit(finalDamageInt);
            return;
        }

        other.gameObject.SendMessage("Hit", finalDamageInt, SendMessageOptions.DontRequireReceiver);
    }

    public static void ClearBossTargetCache()
    {
        bossTargetCache.Clear();
    }

    private static void ResolveBossTargets(Collider2D other, out Boss boss, out BossSlime bossSlime)
    {
        boss = null;
        bossSlime = null;
        if (other == null) return;

        Transform root = other.transform.root;
        if (root != null)
        {
            int rootId = root.GetInstanceID();
            if (bossTargetCache.TryGetValue(rootId, out var cached))
            {
                boss = cached.boss;
                bossSlime = cached.bossSlime;
                return;
            }
        }

        boss = other.GetComponent<Boss>() ?? other.GetComponentInParent<Boss>();
        bossSlime = other.GetComponent<BossSlime>() ?? other.GetComponentInParent<BossSlime>();

        if (root != null)
        {
            if (boss == null) boss = root.GetComponent<Boss>() ?? root.GetComponentInChildren<Boss>(true);
            if (bossSlime == null) bossSlime = root.GetComponent<BossSlime>() ?? root.GetComponentInChildren<BossSlime>(true);
            MiniBoss miniBoss = root.GetComponent<MiniBoss>() ?? root.GetComponentInChildren<MiniBoss>(true);
            if (bossTargetCache.Count >= 256) bossTargetCache.Clear();
            bossTargetCache[root.GetInstanceID()] = new BossTargetRefs { boss = boss, bossSlime = bossSlime, miniBoss = miniBoss };
        }
    }

    private static MiniBoss ResolveMiniBossTarget(Collider2D other)
    {
        if (other == null) return null;

        Transform root = other.transform.root;
        if (root != null && bossTargetCache.TryGetValue(root.GetInstanceID(), out var cached))
            return cached.miniBoss;

        MiniBoss miniBoss = other.GetComponent<MiniBoss>() ?? other.GetComponentInParent<MiniBoss>();
        if (miniBoss == null && root != null)
            miniBoss = root.GetComponent<MiniBoss>() ?? root.GetComponentInChildren<MiniBoss>(true);

        if (root != null)
        {
            if (bossTargetCache.Count >= 256) bossTargetCache.Clear();
            bossTargetCache[root.GetInstanceID()] = new BossTargetRefs
            {
                boss = null,
                bossSlime = null,
                miniBoss = miniBoss
            };
        }

        return miniBoss;
    }

    private static float GetBossDamageMultiplier()
    {
        int t = (GameData.Instance != null) ? GameData.Instance.selectedPlayerType : 2;
        switch (t)
        {
            case 1: return 2.1f;
            case 2: return 4.9f;
            case 3: return 1.53f;
            case 4: return 5.5f;
            case 5: return 3.5f;
            default: return 1f;
        }
    }

    private System.Collections.IEnumerator CoLife()
    {
        yield return CoLife(life);
    }

    private System.Collections.IEnumerator CoLife(float duration)
    {
        yield return new WaitForSeconds(duration);
        lifeCo = null;
        Despawn();
    }

    private void Despawn()
    {
        if (usePool && ObjectPool.Instance != null && !string.IsNullOrEmpty(poolTag) && ObjectPool.Instance.HasPool(poolTag))
            ObjectPool.Instance.ReturnToPool(poolTag, gameObject);
        else
            Destroy(gameObject);
    }
}
