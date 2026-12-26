using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(SpriteRenderer))]
public class ItemBoss : ObstacleMover
{
    private const float DespawnX = -23f;
    private const float DespawnY = 8f;
    private const int HalfHealthPartCount = 2;
    private const int PrewarmedBosses = 12;
    internal const int MaxWaveSize = 3;
    private const int PrewarmedDropGroups = 2 * MaxWaveSize;

    [Header("Item Boss Health")]
    [SerializeField] private int[] livesByPlayer = { 4, 4, 4, 4, 4 };
    [SerializeField] private Sprite halfHealthSprite;
    [Min(0f)] [SerializeField] private float hitFlashDuration = 0.15f;
    [Range(0f, 1f)] [SerializeField] private float hitRedIntensity = 0.75f;

    [Header("Defeat Effects")]
    [SerializeField] private GameObject destroyPartsPrefab;
    [SerializeField] private Transform[] destroyPartsPositions;

    [Header("Item Drop")]
    [Tooltip("Each entry spawns one reward. Repeat a prefab to drop several of that item.")]
    [SerializeField] private GameObject[] itemPrefabs;

    private SpriteRenderer bodySprite;
    private Collider2D bodyCollider;
    private Color originalColor;
    private int playerType;
    private int startingLives;
    private int remainingLives;
    private float flashRemaining;
    private bool defeated;
    private HashSet<int> processedRageAttacks;

    internal string PoolKey => $"ItemBoss_{gameObject.GetInstanceID()}";
    private string PartsPoolKey => $"ItemBossParts_{(destroyPartsPrefab != null ? destroyPartsPrefab.GetInstanceID() : 0)}";
    private static string ItemPoolKey(GameObject prefab) => $"ItemBossItems_{prefab.GetInstanceID()}";

    protected override void Awake()
    {
        base.Awake();
        bodySprite = GetComponent<SpriteRenderer>();
        originalColor = bodySprite.color;
        bodyCollider = GetComponent<Collider2D>();
        bodyCollider.isTrigger = true;
        Reinit();
    }

    // Spawners reset the life when borrowing from the pool. A rage transform can also
    // temporarily disable this movement component while the same boss is still alive.
    protected override void OnEnable() { }

    public override void Reinit()
    {
        base.Reinit();
        playerType = Mathf.Clamp(GameData.Instance != null ? GameData.Instance.selectedPlayerType : 1, 1, 5);
        startingLives = livesByPlayer != null && playerType <= livesByPlayer.Length
            ? Mathf.Max(1, livesByPlayer[playerType - 1])
            : 4;
        remainingLives = startingLives;
        defeated = false;
        flashRemaining = 0f;
        processedRageAttacks?.Clear();
        bodyCollider.enabled = true;
    }

    internal void PreparePools(ObjectPool pool)
    {
        pool.EnsurePoolSize(PoolKey, gameObject, PrewarmedBosses);
        int partCount = destroyPartsPositions?.Length ?? 0;
        // A single attack can defeat the whole wave while the half-health effects are still playing.
        pool.EnsurePoolSize(PartsPoolKey, destroyPartsPrefab,
            MaxWaveSize * (partCount + Mathf.Min(partCount, HalfHealthPartCount)));
        if (itemPrefabs == null)
            return;

        var countsByPrefab = new Dictionary<GameObject, int>();
        foreach (GameObject prefab in itemPrefabs)
        {
            if (prefab == null)
                continue;

            countsByPrefab.TryGetValue(prefab, out int count);
            countsByPrefab[prefab] = count + 1;
        }

        foreach (var entry in countsByPrefab)
        {
            int prewarmedDrops = entry.Key.TryGetComponent<ItemBossDrop>(out _) ? PrewarmedDropGroups : 2;
            pool.EnsurePoolSize(ItemPoolKey(entry.Key), entry.Key, prewarmedDrops * entry.Value);
        }
    }

    internal void ReturnSpawnedObjects(ObjectPool pool)
    {
        pool.ReturnAllActive(PoolKey, PartsPoolKey);
        if (itemPrefabs == null)
            return;

        foreach (GameObject prefab in new HashSet<GameObject>(itemPrefabs))
        {
            if (prefab != null)
                pool.ReturnAllActive(ItemPoolKey(prefab));
        }
    }

    protected override void Update()
    {
        if (RageTransformFreezeController.ShouldSkipGameplayFrame())
            return;

        if (flashRemaining > 0f)
        {
            flashRemaining -= Time.deltaTime;
            if (flashRemaining <= 0f)
                bodySprite.color = originalColor;
        }

        base.Update();
    }

    internal static bool IsOutsideVerticalBounds(float y) => y < -DespawnY || y > DespawnY;

    protected override bool ShouldReturnToPool()
    {
        Vector3 position = transform.position;
        return position.x < DespawnX || IsOutsideVerticalBounds(position.y);
    }

    protected override bool ShouldBounceFrom(Collider2D other) =>
        other != null && ((VerticalVelocity < 0f && other.CompareTag("floor")) ||
                          (VerticalVelocity > 0f && other.CompareTag("ceiling")));

    public override bool ReactToMachineGunBullet() => false;

    protected override void HandleContact(Collider2D other)
    {
        if (!isActiveAndEnabled || defeated || other == null || RageTransformFreezeController.ShouldSkipGameplayFrame())
            return;

        if (other.GetComponentInParent<Hitbox>() is Hitbox hitbox)
        {
            if (hitbox.TryRegisterItemBossContact(gameObject))
                ReactToPlayerAttack(other, hitbox.Owner, hitbox.IsRageAttack, hitbox.ItemBossAttackId);
            return;
        }

        if (other.GetComponentInParent<ZigzagLightning>() is ZigzagLightning lightning)
        {
            if (lightning.TryRegisterItemBossContact(gameObject))
                ReactToPlayerAttack(other, lightning.Owner, lightning.IsRageAttack, lightning.ItemBossAttackId);
            return;
        }

        ProjectileBall projectile = other.GetComponentInParent<ProjectileBall>();
        if (ShouldBounceFrom(other) || other.CompareTag("player") || (projectile != null && projectile.Owner != null))
            BounceAwayFrom(other);
    }

    private void ReactToPlayerAttack(Collider2D source, Player owner, bool isRageAttack, int attackId)
    {
        if (!isRageAttack)
        {
            BounceAwayFrom(source);
            return;
        }

        if (!owner.IsRageModeActive() || owner.CharacterType != playerType)
            return;

        if (attackId != 0 && !(processedRageAttacks ??= new HashSet<int>()).Add(attackId))
            return;

        remainingLives--;
        if (remainingLives == 0)
        {
            Defeat();
            return;
        }

        if (hitFlashDuration > 0f)
        {
            flashRemaining = hitFlashDuration;
            bodySprite.color = Color.Lerp(originalColor, new Color(1f, 0f, 0f, originalColor.a), hitRedIntensity);
        }

        if (halfHealthSprite != null && bodySprite.sprite != halfHealthSprite && remainingLives <= startingLives / 2)
        {
            bodySprite.sprite = halfHealthSprite;
            SpawnDestroyParts(ObjectPool.Instance, pickTwo: true);
        }

        BounceAwayFrom(source);
    }

    protected override void BounceAwayFrom(Collider2D other)
    {
        base.BounceAwayFrom(other);
        PlayStretchReaction();
    }

    private void Defeat()
    {
        defeated = true;
        NotifyDeathStarted();
        bodyCollider.enabled = false;

        ObjectPool pool = ObjectPool.Instance;
        if (pool != null)
            SpawnDefeatEffects(pool);

        if (!TryReturnToObjectPool())
            gameObject.SetActive(false);
    }

    private void SpawnDefeatEffects(ObjectPool pool)
    {
        SpawnDestroyParts(pool, pickTwo: false);

        if (itemPrefabs == null)
            return;

        Vector3 dropPosition = transform.position;
        GameObject previousPrefab = null;
        string itemTag = null;
        int dropIndex = 0;
        foreach (GameObject prefab in itemPrefabs)
        {
            if (prefab == null)
                continue;

            if (prefab != previousPrefab)
            {
                previousPrefab = prefab;
                itemTag = ItemPoolKey(prefab);
            }
            GameObject item = pool.SpawnWithCapacity(itemTag, prefab, dropPosition, Quaternion.identity);
            if (item != null)
                ItemBossDrop.Place(item, dropPosition, dropIndex++);
        }
    }

    private void SpawnDestroyParts(ObjectPool pool, bool pickTwo)
    {
        if (pool == null || destroyPartsPrefab == null || destroyPartsPositions == null)
            return;

        string partsTag = PartsPoolKey;
        if (!pickTwo)
        {
            foreach (Transform marker in destroyPartsPositions)
                SpawnDestroyPartAt(pool, partsTag, marker);
            return;
        }

        // Sample two valid markers without shuffling or allocating a temporary list.
        Transform first = null;
        Transform second = null;
        int seen = 0;
        foreach (Transform marker in destroyPartsPositions)
        {
            if (marker == null)
                continue;

            seen++;
            int slot = seen <= HalfHealthPartCount ? seen - 1 : Random.Range(0, seen);
            if (slot == 0)
                first = marker;
            else if (slot == 1)
                second = marker;
        }

        SpawnDestroyPartAt(pool, partsTag, first);
        SpawnDestroyPartAt(pool, partsTag, second);
    }

    private void SpawnDestroyPartAt(ObjectPool pool, string partsTag, Transform marker)
    {
        if (marker == null)
            return;

        GameObject part = pool.SpawnWithCapacity(partsTag, destroyPartsPrefab, marker.position, marker.rotation);
        if (part == null)
            return;

        var despawn = part.GetComponent<AnimatorAutoDespawn>() ?? part.AddComponent<AnimatorAutoDespawn>();
        despawn.ConfigurePooling(true, partsTag);
        despawn.WaitForPlaybackCompletion();
    }
}
