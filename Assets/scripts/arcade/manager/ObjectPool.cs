using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class Pool
{
    public string tag;
    public GameObject prefab;
    public int size;
}

public class ObjectPool : MonoBehaviour
{
    public static ObjectPool Instance;

    [Header("Pooling Settings")]
    public List<Pool> pools;
    [Min(1)] public int defaultExpandCount = 5;
    public bool allowRuntimeExpand = false;

    private Dictionary<string, Queue<GameObject>> poolDictionary;
    private Dictionary<string, HashSet<GameObject>> activeByTag;
    private Dictionary<string, GameObject> prefabByTag;
    private Dictionary<GameObject, CachedRefs> cacheByObject;
    private readonly Dictionary<GameObject, string> tagByObject = new Dictionary<GameObject, string>();
    private readonly HashSet<GameObject> availableObjects = new HashSet<GameObject>();
    private readonly List<GameObject> returnBuffer = new List<GameObject>();
    private bool initialized;

    private sealed class CachedRefs
    {
        public Rigidbody2D rb;
        public Collider2D[] colliders;
        public Renderer[] renderers;
        public SpriteRenderer[] spriteRenderers;
        public Sprite[] initialSprites;
        public Color[] initialColors;
        public Animator[] animators;
        public O2[] oxygenAnimatorOwners;
        public IReinitializable[] reinitializables;
        public Missile missile;
        public Vector3 initialScale;
    }

    private void EnsureInitialized()
    {
        if (initialized) return;

        poolDictionary = new Dictionary<string, Queue<GameObject>>();
        activeByTag = new Dictionary<string, HashSet<GameObject>>();
        prefabByTag = new Dictionary<string, GameObject>();
        cacheByObject = new Dictionary<GameObject, CachedRefs>();

        if (pools != null)
        {
            for (int i = 0; i < pools.Count; i++)
            {
                var def = pools[i];
                if (def == null || string.IsNullOrEmpty(def.tag) || def.prefab == null)
                    continue;
                if (poolDictionary.ContainsKey(def.tag))
                    continue;

                var q = new Queue<GameObject>();
                int create = Mathf.Max(0, def.size);
                for (int n = 0; n < create; n++)
                    q.Enqueue(CreatePooledObject(def.prefab, def.tag));

                poolDictionary[def.tag] = q;
                activeByTag[def.tag] = new HashSet<GameObject>();
                prefabByTag[def.tag] = def.prefab;
            }
        }

        initialized = true;
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        EnsureInitialized();
    }

    void Start()
    {
        EnsureInitialized();
    }

    // ========= UTILITIES =========
    public bool HasPool(string tag)
    {
        EnsureInitialized();
        return poolDictionary.ContainsKey(tag);
    }

    public GameObject GetRegisteredPrefab(string tag)
    {
        EnsureInitialized();

        if (string.IsNullOrEmpty(tag))
            return null;

        if (prefabByTag != null && prefabByTag.TryGetValue(tag, out var prefab))
            return prefab;

        return null;
    }

    public void RegisterPool(string tag, GameObject prefab, int size)
    {
        EnsureInitialized();
        if (string.IsNullOrEmpty(tag) || prefab == null) return;
        if (poolDictionary.ContainsKey(tag)) return;

        var q = new Queue<GameObject>();
        int create = Mathf.Max(0, size);
        for (int i = 0; i < create; i++)
            q.Enqueue(CreatePooledObject(prefab, tag));

        poolDictionary[tag] = q;
        activeByTag[tag] = new HashSet<GameObject>();
        prefabByTag[tag] = prefab;
    }

    public void EnsurePoolSize(string tag, GameObject prefab, int minTotalSize)
    {
        EnsureInitialized();
        if (string.IsNullOrEmpty(tag) || prefab == null) return;

        int targetSize = Mathf.Max(0, minTotalSize);
        if (!poolDictionary.ContainsKey(tag))
        {
            RegisterPool(tag, prefab, targetSize);
            return;
        }

        if (!prefabByTag.ContainsKey(tag) || prefabByTag[tag] == null)
            prefabByTag[tag] = prefab;

        if (!activeByTag.TryGetValue(tag, out var activeSet))
        {
            activeSet = new HashSet<GameObject>();
            activeByTag[tag] = activeSet;
        }

        var q = poolDictionary[tag];
        int currentTotal = q.Count + activeSet.Count;
        int addCount = targetSize - currentTotal;
        for (int i = 0; i < addCount; i++)
            q.Enqueue(CreatePooledObject(prefab, tag));
    }

    private bool EnsureCapacity(string tag, int addCount)
    {
        EnsureInitialized();
        if (!allowRuntimeExpand) return false;
        if (!poolDictionary.TryGetValue(tag, out var q)) return false;
        if (!prefabByTag.TryGetValue(tag, out var prefab) || prefab == null) return false;

        int count = Mathf.Max(1, addCount);
        for (int i = 0; i < count; i++)
            q.Enqueue(CreatePooledObject(prefab, tag));

        return true;
    }

    private GameObject CreatePooledObject(GameObject prefab, string tag)
    {
        var obj = Instantiate(prefab);
        obj.SetActive(false);
        obj.transform.SetParent(transform, false);
        tagByObject[obj] = tag;
        availableObjects.Add(obj);
        GetOrCreateRefs(obj);
        return obj;
    }

    private CachedRefs GetOrCreateRefs(GameObject obj)
    {
        if (obj == null) return null;
        if (cacheByObject.TryGetValue(obj, out var refs) && refs != null) return refs;

        // O2 resets its own visuals and triggers. ItemBossDrop restores the child bodies.
        // Do not build a second set of component arrays or toggle every collider on release.
        if (obj.TryGetComponent<ItemBossDrop>(out var drop) && drop.IsOxygenGroup)
        {
            refs = new CachedRefs { initialScale = obj.transform.localScale };
            cacheByObject[obj] = refs;
            return refs;
        }

        refs = new CachedRefs
        {
            rb = obj.GetComponent<Rigidbody2D>(),
            colliders = obj.GetComponentsInChildren<Collider2D>(true),
            renderers = obj.GetComponentsInChildren<Renderer>(true),
            spriteRenderers = obj.GetComponentsInChildren<SpriteRenderer>(true),
            animators = obj.GetComponentsInChildren<Animator>(true),
            reinitializables = obj.GetComponentsInChildren<IReinitializable>(true),
            missile = obj.GetComponent<Missile>(),
            initialScale = obj.transform.localScale
        };

        if (refs.spriteRenderers != null)
        {
            int count = refs.spriteRenderers.Length;
            refs.initialSprites = new Sprite[count];
            refs.initialColors = new Color[count];
            for (int i = 0; i < count; i++)
            {
                SpriteRenderer sr = refs.spriteRenderers[i];
                if (sr == null)
                    continue;

                refs.initialSprites[i] = sr.sprite;
                refs.initialColors[i] = sr.color;
            }
        }

        for (int i = 0; i < refs.animators.Length; i++)
        {
            Animator animator = refs.animators[i];
            var oxygen = animator.GetComponentInParent<O2>(true);
            if (oxygen == null || !oxygen.OwnsCollectionAnimator(animator))
                continue;

            refs.oxygenAnimatorOwners ??= new O2[refs.animators.Length];
            refs.oxygenAnimatorOwners[i] = oxygen;
        }

        cacheByObject[obj] = refs;
        return refs;
    }

    private GameObject DequeueAlive(Queue<GameObject> q)
    {
        while (q.Count > 0)
        {
            var obj = q.Dequeue();
            availableObjects.Remove(obj);
            if (obj != null) return obj;
            if (!ReferenceEquals(obj, null))
            {
                cacheByObject.Remove(obj);
                tagByObject.Remove(obj);
            }
        }
        return null;
    }

    private void ResetSpawned(GameObject obj, string tag)
    {
        var refs = GetOrCreateRefs(obj);
        if (refs != null) obj.transform.localScale = refs.initialScale;
        // Pool keys are independent of Unity gameplay tags; preserve the prefab tag.
        obj.SetActive(true);

        var rb = refs != null ? refs.rb : null;
        if (rb)
        {
            rb.simulated = true;
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
            rb.WakeUp();
        }

        if (refs != null && refs.colliders != null)
        {
            for (int i = 0; i < refs.colliders.Length; i++)
            {
                var c = refs.colliders[i];
                if (c != null) c.enabled = true;
            }
        }

        if (refs != null && refs.renderers != null)
        {
            for (int i = 0; i < refs.renderers.Length; i++)
            {
                var r = refs.renderers[i];
                if (r != null) r.enabled = true;
            }
        }

        if (refs != null && refs.spriteRenderers != null)
        {
            for (int i = 0; i < refs.spriteRenderers.Length; i++)
            {
                SpriteRenderer sr = refs.spriteRenderers[i];
                if (sr == null)
                    continue;

                sr.enabled = true;

                if (refs.initialSprites != null && i < refs.initialSprites.Length && refs.initialSprites[i] != null)
                    sr.sprite = refs.initialSprites[i];

                if (refs.initialColors != null && i < refs.initialColors.Length)
                    sr.color = refs.initialColors[i];
            }
        }

        if (refs != null && refs.animators != null)
        {
            for (int i = 0; i < refs.animators.Length; i++)
            {
                var a = refs.animators[i];
                if (a == null) continue;

                // Oxygen starts its collection animation from scratch when collected.
                var oxygen = refs.oxygenAnimatorOwners?[i];
                if (!a.enabled && oxygen != null && oxygen.isActiveAndEnabled)
                    continue;

                a.Rebind();
                a.Update(0f);
            }
        }

        if (refs != null && refs.reinitializables != null)
        {
            for (int i = 0; i < refs.reinitializables.Length; i++)
            {
                var r = refs.reinitializables[i];
                var behaviour = r as MonoBehaviour;
                if (behaviour == null || !behaviour.gameObject.activeInHierarchy)
                    continue;
                if (r is IReinitializeOnEnable && behaviour.enabled)
                    continue;
                r.Reinit();
            }
        }
    }

    // ========= MAIN API =========
    public GameObject SpawnFromPool(string tag, Vector3 pos, Quaternion rot)
    {
        EnsureInitialized();
        if (!poolDictionary.ContainsKey(tag))
        {
            return null;
        }

        var q = poolDictionary[tag];
        var obj = DequeueAlive(q);

        if (obj == null)
        {
            EnsureCapacity(tag, defaultExpandCount);
            obj = DequeueAlive(q);
        }

        if (obj == null)
        {
            return null;
        }

        obj.transform.SetParent(null, false);
        obj.transform.SetPositionAndRotation(pos, rot);
        ResetSpawned(obj, tag);

        activeByTag[tag].Add(obj);
        return obj;
    }

    internal GameObject SpawnWithCapacity(string tag, GameObject prefab, Vector3 pos, Quaternion rot)
    {
        if (prefab == null || string.IsNullOrEmpty(tag))
            return null;

        RegisterPool(tag, prefab, 0);
        GameObject obj = SpawnFromPool(tag, pos, rot);
        if (obj != null)
            return obj;

        poolDictionary[tag].Enqueue(CreatePooledObject(prefabByTag[tag], tag));
        return SpawnFromPool(tag, pos, rot);
    }

    public void ReturnToPool(string tag, GameObject obj)
    {
        EnsureInitialized();
        if (obj == null) return;
        // A caller can supply an alias or stale tag. Never enqueue the same
        // instance into two pools or add it twice after a duplicate return.
        if (tagByObject.TryGetValue(obj, out string registeredTag)) tag = registeredTag;
        if (availableObjects.Contains(obj)) return;

        bool isPhaseOwned = obj.GetComponentInParent<PhaseLayoutSnapshot>(true) != null;

        if (!poolDictionary.ContainsKey(tag))
        {
            // 태그 불일치여도 현재 active 집합에서 찾아 복귀를 시도한다.
            if (TryReturnActive(obj))
                return;
            obj.SetActive(false);
            return;
        }

        bool wasTrackedActive = activeByTag.TryGetValue(tag, out var activeSet) && activeSet.Contains(obj);
        if (!wasTrackedActive && !obj.activeSelf)
            return;

        if (isPhaseOwned)
        {
            if (activeSet != null)
                activeSet.Remove(obj);

            obj.SetActive(false);
            return;
        }

        var refs = GetOrCreateRefs(obj);
        var missile = refs != null ? refs.missile : null;
        if (missile != null)
            missile.NotifyReturnedByPool();

        var rb = refs != null ? refs.rb : null;
        if (rb)
        {
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
            rb.simulated = false;
            rb.Sleep();
        }

        if (refs != null && refs.colliders != null)
        {
            for (int i = 0; i < refs.colliders.Length; i++)
            {
                var c = refs.colliders[i];
                if (c != null) c.enabled = false;
            }
        }

        obj.SetActive(false);
        obj.transform.SetParent(transform, false);
        obj.transform.position = Vector3.zero;
        obj.transform.rotation = Quaternion.identity;

        if (activeSet != null)
            activeSet.Remove(obj);

        tagByObject[obj] = tag;
        availableObjects.Add(obj);
        poolDictionary[tag].Enqueue(obj);
    }

    public bool TryReturnActive(GameObject obj)
    {
        EnsureInitialized();
        if (obj == null) return false;

        if (!tagByObject.TryGetValue(obj, out string tag) ||
            !activeByTag.TryGetValue(tag, out var set) || !set.Contains(obj)) return false;
        ReturnToPool(tag, obj);
        return true;
    }

    public void ReturnAllActive(params string[] tags)
    {
        EnsureInitialized();
        for (int t = 0; t < tags.Length; t++)
        {
            var tag = tags[t];
            if (!activeByTag.TryGetValue(tag, out var set)) continue;
            returnBuffer.Clear();
            returnBuffer.AddRange(set);
            for (int i = 0; i < returnBuffer.Count; i++)
            {
                var o = returnBuffer[i];
                if (o) ReturnToPool(tag, o);
            }
            set.Clear();
        }
        returnBuffer.Clear();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (cacheByObject == null) return;
        foreach (var entry in cacheByObject)
        {
            if (entry.Key == null || entry.Key.transform.IsChildOf(transform)) continue;
            if (Application.isPlaying) Destroy(entry.Key);
            else DestroyImmediate(entry.Key);
        }
        cacheByObject.Clear();
        tagByObject.Clear();
        availableObjects.Clear();
    }
}
