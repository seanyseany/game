using UnityEngine;

public class ItemBossSpawner : MonoBehaviour
{
    [SerializeField] private ItemBoss itemBossPrefab;
    [SerializeField] private Vector3[] worldPositions;
    [Tooltip("분노 시작 후 아이템 보스를 추가로 생성하는 간격(초)")]
    [Min(0.01f)] [SerializeField] private float spawnInterval = 3f;
    [Tooltip("분노가 끝나기 몇 초 전부터 아이템 보스 생성을 멈출지 설정합니다.")]
    [Min(0f)] [SerializeField] private float stopBeforeRageEnd = 3f;

    private bool spawning;
    private float nextSpawnTime;

    private static bool HasActiveStageBoss => StageManager.Instance != null && StageManager.Instance.HasActiveBoss;

    private void Awake() => GameData.OnRunReset += ResetSpawner;

    private void OnEnable()
    {
        GameData.OnRageStart += BeginSpawning;
        GameData.OnRageEnd += StopSpawning;
        GameData.OnGameOver += StopSpawning;
    }

    private void Start()
    {
        if (itemBossPrefab != null && ObjectPool.Instance != null)
            itemBossPrefab.PreparePools(ObjectPool.Instance);
    }

    private void OnDisable()
    {
        GameData.OnRageStart -= BeginSpawning;
        GameData.OnRageEnd -= StopSpawning;
        GameData.OnGameOver -= StopSpawning;
        StopSpawning();
    }

    private void OnDestroy() => GameData.OnRunReset -= ResetSpawner;

    private void BeginSpawning()
    {
        nextSpawnTime = Time.time;
        spawning = !HasActiveStageBoss;
    }

    private void StopSpawning() => spawning = false;

    private void Update()
    {
        if (!spawning)
            return;

        GameData data = GameData.Instance;
        if (data == null || data.gameOver || data.IsResetting || HasActiveStageBoss ||
            data.GetRageTimeLeft() <= Mathf.Max(0f, stopBeforeRageEnd))
        {
            StopSpawning();
            return;
        }

        ObjectPool pool = ObjectPool.Instance;
        if (pool == null || itemBossPrefab == null || worldPositions == null || worldPositions.Length == 0 ||
            Time.time < nextSpawnTime || RageTransformFreezeController.ShouldSkipGameplayFrame())
            return;

        nextSpawnTime = Time.time + Mathf.Max(0.01f, spawnInterval);
        int spawnCount = Mathf.Min(Random.Range(2, ItemBoss.MaxWaveSize + 1), worldPositions.Length);
        int firstIndex = Random.Range(0, worldPositions.Length);
        Spawn(pool, worldPositions[firstIndex]);

        if (spawnCount < 2)
            return;

        int secondIndex = Random.Range(0, worldPositions.Length - 1);
        if (secondIndex >= firstIndex)
            secondIndex++;
        Spawn(pool, worldPositions[secondIndex]);

        if (spawnCount < 3)
            return;

        int thirdIndex = Random.Range(0, worldPositions.Length - 2);
        if (thirdIndex >= Mathf.Min(firstIndex, secondIndex))
            thirdIndex++;
        if (thirdIndex >= Mathf.Max(firstIndex, secondIndex))
            thirdIndex++;
        Spawn(pool, worldPositions[thirdIndex]);
    }

    private void Spawn(ObjectPool pool, Vector3 position)
    {
        GameObject instance = pool.SpawnWithCapacity(itemBossPrefab.PoolKey, itemBossPrefab.gameObject,
            position, itemBossPrefab.transform.rotation);
        if (instance != null)
            instance.GetComponent<ItemBoss>().Reinit();
    }

    private void ResetSpawner()
    {
        StopSpawning();
        if (itemBossPrefab != null && ObjectPool.Instance != null)
            itemBossPrefab.ReturnSpawnedObjects(ObjectPool.Instance);
    }
}
