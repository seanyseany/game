using UnityEngine;

[RequireComponent(typeof(Collider2D))]
[RequireComponent(typeof(SpriteRenderer))]
public class O2 : MonoBehaviour, IReinitializable
{
    public enum O2Level
    {
        Level1 = 1,
        Level2 = 2,
        Level3 = 3
    }

    [Header("O2 Settings")]
    [SerializeField] private O2Level level = O2Level.Level1;
    [SerializeField] private string playerTag = "Player";

    [Header("Level Sprites")]
    [SerializeField] private Sprite level1Sprite;
    [SerializeField] private Sprite level2Sprite;
    [SerializeField] private Sprite level3Sprite;

    [Header("Destroy Animation")]
    [SerializeField] private Animator targetAnimator;
    [SerializeField] private string destroyTriggerName = "Die";
    [SerializeField] private AnimationClip destroyAnimationClip;
    [SerializeField] private float destroyAnimationDuration = 0.5f;

    private SpriteRenderer spriteRenderer;
    private Collider2D hitCollider;
    private AnimatorAutoDespawn.Playback playback;
    private int idleState;
    private float stallTimeout;
    private bool inOxygenGroup;
    private bool collected;
    private Color initialColor;
    private Sprite initialSprite;

    public int O2Amount => (int)level;

    internal bool OwnsCollectionAnimator(Animator animator) => targetAnimator == animator;

    private void Awake()
    {
        var group = GetComponentInParent<ItemBossDrop>(true);
        inOxygenGroup = group != null && group.IsOxygenGroup;
        spriteRenderer = GetComponent<SpriteRenderer>();
        hitCollider = GetComponent<Collider2D>();

        if (targetAnimator == null)
            targetAnimator = GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true);

        if (hitCollider != null)
            hitCollider.isTrigger = true;

        if (spriteRenderer != null)
        {
            initialColor = spriteRenderer.color;
            initialSprite = spriteRenderer.sprite;
        }
    }

    private void OnEnable()
    {
        if (!inOxygenGroup) GameData.OnRageStart += HandleRageStart;
        Reinit();
    }

    private void OnDisable()
    {
        if (!inOxygenGroup) GameData.OnRageStart -= HandleRageStart;
        if (collected && targetAnimator != null) targetAnimator.enabled = false;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (collected || !IsPlayerBodyCollider(other))
            return;

        Collect();
    }

    public void Collect()
    {
        StartDestroySequence(grantReward: true);
    }

    public void Reinit()
    {
        collected = false;

        // The group unlocks its triggers together after the release animation.
        if (hitCollider != null) hitCollider.enabled = !inOxygenGroup;

        RestoreIdleVisualState();
    }

    private void LateUpdate()
    {
        if (collected)
        {
            if (playback.Finished(targetAnimator, stallTimeout, destroyAnimationClip, idleState))
                ReturnCollected();
            return;
        }

        if (inOxygenGroup) return;
        Sprite expectedSprite = GetIdleSprite();
        bool needsRestore =
            (targetAnimator != null && targetAnimator.enabled) ||
            (spriteRenderer != null && !spriteRenderer.enabled) ||
            (spriteRenderer != null && spriteRenderer.sprite != expectedSprite) ||
            (spriteRenderer != null && spriteRenderer.color.a < 0.999f);

        if (needsRestore)
            RestoreIdleVisualState();
    }

    private void RestoreIdleVisualState()
    {
        if (targetAnimator != null)
            targetAnimator.enabled = false;

        if (spriteRenderer != null)
        {
            spriteRenderer.enabled = true;
            ApplyLevelSprite();

            Color restoredColor = initialColor;
            restoredColor.a = 1f;
            spriteRenderer.color = restoredColor;
        }
    }

    private void ReturnCollected()
    {
        if (ItemBossDrop.TryReturnReward(this)) return;

        ObjectPool pool = ObjectPool.Instance;
        if (pool == null || !pool.TryReturnActive(gameObject))
            gameObject.SetActive(false);
    }

    private void HandleRageStart()
    {
        if (!isActiveAndEnabled || collected || GetComponentInParent<ItemBossDrop>() != null)
            return;

        StartDestroySequence(grantReward: false);
    }

    private void StartDestroySequence(bool grantReward)
    {
        if (collected)
            return;

        collected = true;
        ItemBossDrop.BeginPickup(this);

        if (grantReward && GameData.Instance != null)
            GameData.Instance.AddEnergyScore(O2Amount);

        if (hitCollider != null)
            hitCollider.enabled = false;

        if (targetAnimator == null || targetAnimator.runtimeAnimatorController == null ||
            string.IsNullOrEmpty(destroyTriggerName))
        {
            ReturnCollected();
            return;
        }

        playback = default;
        stallTimeout = GetDestroyAnimationDuration();
        targetAnimator.enabled = true;
        AnimatorAutoDespawn.ResumeIfStalled(targetAnimator);
        // Group animators reset on disable and have an authored collection clip.
        // Let Unity evaluate them together in its normal animation pass.
        idleState = 0;
        if (!inOxygenGroup || destroyAnimationClip == null || targetAnimator.keepAnimatorStateOnDisable)
        {
            targetAnimator.Rebind();
            targetAnimator.Update(0f);
            idleState = targetAnimator.GetCurrentAnimatorStateInfo(0).fullPathHash;
        }
        targetAnimator.SetTrigger(destroyTriggerName);
    }

    private float GetDestroyAnimationDuration()
    {
        if (destroyAnimationClip != null)
            return Mathf.Max(0f, destroyAnimationClip.length);

        return Mathf.Max(0f, destroyAnimationDuration);
    }

    public void SetLevel(O2Level newLevel)
    {
        level = newLevel;
        ApplyLevelSprite();
    }

    public void SetLevel(int newLevel)
    {
        SetLevel((O2Level)Mathf.Clamp(newLevel, (int)O2Level.Level1, (int)O2Level.Level3));
    }

    private void ApplyLevelSprite()
    {
        if (spriteRenderer != null)
            spriteRenderer.sprite = GetIdleSprite();
    }

    private Sprite GetIdleSprite()
    {
        Sprite levelSprite = GetSpriteForLevel(level);
        return levelSprite != null ? levelSprite : initialSprite;
    }

    private Sprite GetSpriteForLevel(O2Level targetLevel)
    {
        switch (targetLevel)
        {
            case O2Level.Level3:
                return level3Sprite != null ? level3Sprite : level2Sprite != null ? level2Sprite : level1Sprite;
            case O2Level.Level2:
                return level2Sprite != null ? level2Sprite : level1Sprite;
            default:
                return level1Sprite != null ? level1Sprite : level2Sprite != null ? level2Sprite : level3Sprite;
        }
    }

    private bool IsPlayerBodyCollider(Collider2D other)
    {
        if (other == null)
            return false;

        if (other.GetComponent<Hitbox>() != null ||
            other.GetComponent<ProjectileBall>() != null ||
            other.GetComponent<ZigzagLightning>() != null ||
            other.GetComponent<BombHitBox>() != null)
            return false;

        Player player = other.GetComponent<Player>() ?? other.GetComponentInParent<Player>();
        if (player == null)
            return !string.IsNullOrEmpty(playerTag) && other.CompareTag(playerTag);

        Collider2D playerBodyCollider = player.BodyCollider;
        return playerBodyCollider != null && other == playerBodyCollider;
    }

    private void Reset()
    {
        hitCollider = GetComponent<Collider2D>();
        spriteRenderer = GetComponent<SpriteRenderer>();
        targetAnimator = GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true);

        if (hitCollider != null)
            hitCollider.isTrigger = true;

        if (spriteRenderer != null)
            ApplyLevelSprite();

        if (spriteRenderer != null && initialSprite == null)
            initialSprite = spriteRenderer.sprite;
    }
}
