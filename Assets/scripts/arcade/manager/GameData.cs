using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.SceneManagement;

public class GameData : MonoBehaviour
{
    private const string ArcadeScenePrefix = "arcade";
    private const string BestScoreKey = "Arcade.BestScore";
    private const float SpeedPhaseObstacleMinimumRatio = 0.5f;
    private static int pendingSelectedPlayerType = 1;
    private static int pendingSelectedPlayerLevel = 1;
    private static bool hasPendingSelectedPlayer;
    private static int pendingStageManagerIndex = -1;

    public static GameData Instance;

    [Header("References")]
    public Player playerRef;

    [System.Serializable]
    public sealed class StageManagerEntry
    {
        public StageManager prefab;
        public bool use;
    }

    [Header("Stage Managers")]
    [Tooltip("Village Play 선택 순서는 Element 0 = Easy, 1 = Normal, 2 = Hard입니다. 아케이드 씬에서 직접 실행할 때는 사용 체크가 켜진 프리팹을 적용합니다.")]
    public List<StageManagerEntry> stageManagers = new List<StageManagerEntry>();
    private StageManager configuredStageManager;
    private StageManager configuredStageManagerPrefab;
    private int selectedStageManagerIndex = -1;

    [Header("Player (compat)")]
    [Range(1, 5)] public int selectedPlayerType = 1;
    public int[] playerLevels = new int[6];

    [Header("Stage Speed")]
    public float stageSpeedMult = 1f;

    [Header("Speed Settings")]
    public float defaultStageSpeedMult = 1f;
    public float rageSpeedFactor = 1.5f;

    [Header("Rage")]
    public bool rageMode = false;
    public float rageDuration = 15f;
    public bool debugForceRage = false;
    public bool debugForceMachineGunTrigger = false;
    public bool rageReady = false;
    private float rageEndTime = -1f;
    public float rageStartTime = -1f;

    [Header("Score")]
    public int score = 0;
    private int runScore = 0;
    private float runScoreElapsed;
    private int o2Score = 0;
    public long ArcadeVillageScore { get; private set; }
    private int bestScore;
    private bool bestScoreClearedThisRun;

    internal enum VillageScoreSource { Escalator, Monster, Obstacle }

    [Header("Village Score Feedback")]
    [SerializeField] private ArcadePopup escalatorScorePrefab;
    [SerializeField] private ArcadePopup monsterScorePrefab;
    [SerializeField] private ArcadePopup obstacleScorePrefab;

    public static System.Action OnRageStart;
    public static System.Action OnRageEnd;
    public static System.Action OnMachineGunTrigger;
    public static System.Action OnMachineGunSequenceStart;
    public static System.Action OnMachineGunObstacleSpawnStop;
    public static System.Action OnMachineGunSequenceEnd;
    public static System.Action OnGameOver;
    internal static event System.Action OnRunReset;

    public bool gameOver = false;
    private Coroutine restartRoutine;
    private Coroutine speedTween;
    private float lastObstacleTouchTime = -999f;

    private const string POOL_MISSILE = "missile";
    private const string POOL_WARNING = "Warning";
    private const string POOL_SMOKE = "Smoke";
    private const string POOL_GATE_SMOKE = "GateSmoke";
    private const string POOL_GATE_SMOKE_BACK = "GateSmokeBack";
    private const string POOL_SPEED_EFFECT = "SpeedEffect";

    [Header("Obstacle Contact Tunables")]
    public float decelerateTime = 0.5f;
    public float pushSpeed = 1.2f;
    public float stopTime = 0.5f;
    [Tooltip("장애물 접촉 후 속도 복구 시간(초). 스피드 모드에서는 절반으로 적용됩니다.")]
    public float recoverTime = 1.0f;

    [Header("Escalator Contact")]
    [Tooltip("지연 후 접촉 중이면 이펙트를 생성하고, 활성 이펙트 수에 따라 감속 강도의 1/3씩 즉시 적용합니다. 0 = 감속 없음, 1 = 이펙트 3개일 때 완전 정지. decelerateTime 동안 3단계로 추가하며 접촉 중 유지합니다. 떨어지면 이펙트를 제거하고 recoverTime × 실제 감속 강도 동안 복구합니다.")]
    [Range(0f, 1f)] public float escalatorSlowdownStrength = 1f;
    [Tooltip("에스컬레이터에 닿은 뒤 첫 이펙트 생성까지의 시간(초). 실제 생성된 순간 감속을 시작하며 0이면 즉시 시도합니다.")]
    [Min(0f)] public float escalatorSlowdownDelay = 0.5f;

    public enum ObstacleContactState
    {
        None,
        Decelerating,
        Pushing,
        Stopped,
        Recovering
    }

    private ObstacleContactState obstacleState = ObstacleContactState.None;
    public bool IsObstacleSlowdownActive => obstacleState != ObstacleContactState.None;
    private Coroutine obstacleRoutine;
    private int obstacleContactCount = 0;
    private bool forceStopStage = false;
    private Coroutine gameOverSpeedRoutine;
    private Coroutine gameOverUiRoutine;
    private bool awaitingAdContinue;
    private bool adContinueUsedThisRun;
    private bool arcadeRewardsGranted;
    private bool machineGunTriggerPending;
    private bool machineGunSequenceActive;
    private bool protectNextPostMachineGunPhaseObstacles;
    private BombLauncher bombLauncherRef;
    private Train trainRef;
    private RageUIController rageUiRef;
    private GateHealth gateHealthRef;
    private ScoreUI scoreUiRef;
    private GameOverUI gameOverUiRef;

    [Header("Game Over")]
    public float gameOverUiDelay = 1.5f;

    // ===================== BOSS TRIGGER =====================
    [Header("Boss Trigger (Debug)")]
    public bool debugForceBossStage3 = false;

    private bool bossStage3Triggered = false;
    private bool arcadeSceneActive;
    private int initializedSceneHandle = int.MinValue;
    public bool IsResetting { get; private set; }
    public bool CanContinueWithAd => awaitingAdContinue && !adContinueUsedThisRun && !gameOver && !IsResetting;
    internal bool IsStageStoppedForAdContinue => CanContinueWithAd && gameOverSpeedRoutine == null;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            if (pendingStageManagerIndex >= 0 && IsArcadeScene(gameObject.scene))
                Instance.stageManagers = stageManagers;
            Destroy(gameObject);
            return;
        }
        Instance = this;
        bestScore = Mathf.Max(0, PlayerPrefs.GetInt(BestScoreKey));
        DontDestroyOnLoad(gameObject);
        ApplyPendingSelectedPlayer();
        SceneManager.sceneLoaded += HandleSceneLoaded;
        gameOver = false;
    }

    void Start()
    {
        InitializeForScene(SceneManager.GetActiveScene());
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            GameplayFramePacing.Release(this);
            Instance = null;
        }
    }

    void Update()
    {
        if (!arcadeSceneActive)
            return;

        if (gameOver || awaitingAdContinue) return;

        UpdateRunScore(Time.deltaTime);

        if (debugForceRage)
        {
            debugForceRage = false;
            ActivateRageMode(rageDuration);
        }

        if (debugForceMachineGunTrigger)
        {
            debugForceMachineGunTrigger = false;
            TriggerMachineGun();
        }

        // ✅ 디버그 보스 트리거
        if (debugForceBossStage3)
        {
            debugForceBossStage3 = false;
            bossStage3Triggered = true;
            if (StageManager.Instance != null)
                StageManager.Instance.TriggerBossEncounter(3);
        }

        if (rageMode && Time.time >= rageEndTime)
        {
            stageSpeedMult = defaultStageSpeedMult;
            rageMode = false;

            if (speedTween != null) { StopCoroutine(speedTween); speedTween = null; }

            OnRageEnd?.Invoke();
        }
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive && scene != SceneManager.GetActiveScene())
            return;

        InitializeForScene(scene);
    }

    private void InitializeForScene(Scene scene)
    {
        if (initializedSceneHandle == scene.handle)
            return;

        initializedSceneHandle = scene.handle;
        StopRuntimeCoroutines();
        arcadeSceneActive = IsArcadeScene(scene);
        ClearSceneReferences();
        ApplyPendingSelectedPlayer();

        if (arcadeSceneActive)
        {
            selectedStageManagerIndex = pendingStageManagerIndex;
            pendingStageManagerIndex = -1;
            GameplayFramePacing.Acquire(this);
            ResetGame();
        }
        else
            SuspendForNonArcadeScene();
    }

    // ✅ StageManager가 마지막 페이즈를 스폰한 직후 호출하는 훅
    public void CheckBossTriggerBeforeSpeedUp(StageManager sm, int currentPhaseSpawnCount)
    {
        if (gameOver) return;
        if (sm == null) return;

        // 지정된 누적 스폰 수에 도달한 "마지막 페이즈"가 지나간 뒤 보스가 나와야 하므로
        // 마지막 페이즈를 스폰한 직후 예약을 걸고, 실제 시작은 해당 페이즈의 PhaseEndTrigger에서 한다.
        if (!bossStage3Triggered && currentPhaseSpawnCount == sm.speedUp3)
        {
            bossStage3Triggered = true;
            sm.TriggerBossEncounter(3);
        }
    }

    // ------------------ RAGE ------------------
    public void ActivateRageMode(float seconds)
    {
        if (awaitingAdContinue)
            return;

        if (speedTween != null) { StopCoroutine(speedTween); speedTween = null; }

        // 분노 진입 시 장애물 감속/밀림 시퀀스를 끊고 정상 분노 속도로 복귀시킨다.
        if (obstacleRoutine != null)
        {
            StopCoroutine(obstacleRoutine);
            obstacleRoutine = null;
        }
        obstacleContactCount = 0;
        obstacleState = ObstacleContactState.None;
        forceStopStage = false;

        rageMode = true;
        rageStartTime = Time.time;
        rageEndTime = Time.time + seconds;
        rageReady = false;

        stageSpeedMult = defaultStageSpeedMult * rageSpeedFactor;

        var player = ResolvePlayer();
        if (player != null)
        {
            player.ClearChewingEffects();
            player.ActivateRageMode(seconds);
        }

        OnRageStart?.Invoke();
    }

    public float GetRageTimeLeft() => rageMode ? Mathf.Max(0f, rageEndTime - Time.time) : 0f;

    public bool IsMachineGunSequenceActive()
    {
        return machineGunTriggerPending || machineGunSequenceActive;
    }

    public bool TriggerMachineGun()
    {
        if (gameOver || awaitingAdContinue || rageMode || machineGunTriggerPending || machineGunSequenceActive)
            return false;

        if (OnMachineGunTrigger == null)
            return false;

        machineGunTriggerPending = true;
        protectNextPostMachineGunPhaseObstacles = true;
        OnMachineGunTrigger?.Invoke();
        return true;
    }

    public bool ConsumeNextPostMachineGunPhaseObstacleProtection()
    {
        if (!protectNextPostMachineGunPhaseObstacles)
            return false;

        protectNextPostMachineGunPhaseObstacles = false;
        return true;
    }

    public void NotifyMachineGunSequenceStarted()
    {
        machineGunTriggerPending = false;

        if (machineGunSequenceActive)
            return;

        machineGunSequenceActive = true;
        OnMachineGunSequenceStart?.Invoke();
    }

    public void NotifyMachineGunObstacleSpawnStop()
    {
        if (!machineGunSequenceActive)
            return;

        OnMachineGunObstacleSpawnStop?.Invoke();
    }

    public void NotifyMachineGunSequenceEnded()
    {
        bool wasActive = machineGunTriggerPending || machineGunSequenceActive;
        machineGunTriggerPending = false;
        machineGunSequenceActive = false;

        if (wasActive)
            OnMachineGunSequenceEnd?.Invoke();
    }

    private void ForceStopMachineGunSequence()
    {
        protectNextPostMachineGunPhaseObstacles = false;
        NotifyMachineGunSequenceEnded();
    }

    private float SpecialPhaseSpeedMultiplier => StageManager.Instance != null
        ? StageManager.Instance.SpecialPhaseSpeedMultiplier : 1f;

    private bool UseSpeedPhaseObstacleMinimum => !gameOver && !IsResetting &&
        StageManager.Instance != null && StageManager.Instance.IsSpeedPhaseSpeedActive;

    private float ObstacleRecoveryTime => recoverTime * (UseSpeedPhaseObstacleMinimum ? 0.5f : 1f);

    public float GetStageSpeedMult()
    {
        float effectiveMult = stageSpeedMult;
        // Also cover a speed phase starting in the middle of an existing contact slowdown.
        if (UseSpeedPhaseObstacleMinimum && obstacleState != ObstacleContactState.None)
        {
            float normalMult = rageMode ? defaultStageSpeedMult * rageSpeedFactor : defaultStageSpeedMult;
            effectiveMult = Mathf.Max(effectiveMult, normalMult * SpeedPhaseObstacleMinimumRatio);
        }
        return effectiveMult * SpecialPhaseSpeedMultiplier;
    }

    public bool CanSpawnSpeedEffects()
    {
        if (gameOver || IsResetting)
            return false;

        float currentMult = GetStageSpeedMult();
        float normalMult = GetStageSpeedMultIgnoringObstacleSlowdown();
        StageManager phases = StageManager.Instance;
        if (phases != null && phases.IsSpeedPhaseSpeedActive)
        {
            // Entry bursts may exceed the sustained speed; only falling below that baseline fades effects.
            normalMult = normalMult / phases.SpecialPhaseSpeedMultiplier * phases.SpecialPhaseSteadySpeedMultiplier;
        }
        return currentMult > 0f && normalMult > 0f && currentMult >= normalMult - 0.01f;
    }

    public float GetStageSpeedMultIgnoringObstacleSlowdown()
    {
        if (obstacleState == ObstacleContactState.Decelerating ||
            obstacleState == ObstacleContactState.Pushing ||
            obstacleState == ObstacleContactState.Stopped ||
            obstacleState == ObstacleContactState.Recovering)
        {
            return (rageMode
                ? defaultStageSpeedMult * rageSpeedFactor
                : defaultStageSpeedMult) * SpecialPhaseSpeedMultiplier;
        }

        return stageSpeedMult * SpecialPhaseSpeedMultiplier;
    }

    public void ConfigureSelectedPlayer(int playerType, int playerLevel)
    {
        playerType = Mathf.Clamp(playerType, 1, 5);
        playerLevel = Mathf.Max(1, playerLevel);
        selectedPlayerType = playerType;

        if (playerLevels == null || playerLevels.Length < 6)
            playerLevels = new int[6];

        playerLevels[playerType] = playerLevel;
    }

    public static void SetPendingSelectedPlayer(int playerType, int playerLevel)
    {
        pendingSelectedPlayerType = Mathf.Clamp(playerType, 1, 5);
        pendingSelectedPlayerLevel = Mathf.Max(1, playerLevel);
        hasPendingSelectedPlayer = true;

        if (Instance != null)
            Instance.ApplyPendingSelectedPlayer();
    }

    public static void SetPendingArcadeSelection(int playerType, int playerLevel, int stageManagerIndex)
    {
        pendingStageManagerIndex = stageManagerIndex;
        SetPendingSelectedPlayer(playerType, playerLevel);
    }

    public void OnEscalatorContact(Escalator source)
    {
        if (source == null || source.IsBreaking || !source.isActiveAndEnabled)
            return;

        float strength = Mathf.Clamp01(escalatorSlowdownStrength);
        if (strength <= 0f || rageMode || gameOver || awaitingAdContinue || IsResetting)
            return;

        // 생성 대기/감속/복구 중에는 새 시퀀스를 중복 시작하지 않는다.
        if (obstacleContactCount > 0 || obstacleRoutine != null)
            return;

        obstacleRoutine = StartCoroutine(EscalatorContactSequence(source, strength));
    }

    private IEnumerator EscalatorContactSequence(Escalator source, float strength)
    {
        int sourceVersion = source.InitializationVersion;
        float delayEndTime = Time.time + Mathf.Max(0f, escalatorSlowdownDelay);
        while (true)
        {
            // 접촉 종료는 무시하지만, 파괴/비활성화/풀 재사용된 블럭의 예약은 취소한다.
            if (source == null || source.IsBreaking || !source.isActiveAndEnabled ||
                source.InitializationVersion != sourceVersion)
            {
                obstacleRoutine = null;
                yield break;
            }

            if (Time.time >= delayEndTime)
                break;

            yield return null;
        }

        var player = ResolvePlayer();
        if (player != null)
            player.ShowEscalatorChewingStage(1);

        if (player == null || player.ActiveChewingEffectCount == 0)
        {
            // 지연 0에서도 StartCoroutine의 핸들이 저장된 뒤 예약을 해제한다.
            yield return null;
            if (player != null)
                player.ClearChewingEffects();
            obstacleRoutine = null;
            yield break;
        }

        if (speedTween != null)
        {
            StopCoroutine(speedTween);
            speedTween = null;
        }

        float baseMult = stageSpeedMult;
        float stageDuration = Mathf.Max(0f, decelerateTime);
        float elapsed = 0f;
        while (player != null && player.IsTouchingIntactEscalator() && player.ActiveChewingEffectCount > 0)
        {
            // 속도에서 생성 단계를 계산하지 않는다. 생성된 이펙트 수가 속도를 결정한다.
            int stage = stageDuration > 0f
                ? 1 + Mathf.FloorToInt(Mathf.Clamp01(elapsed / stageDuration) * 2f)
                : 3;
            player.ShowEscalatorChewingStage(stage);
            float activeStrength = strength * player.ActiveChewingEffectCount / 3f;
            if (UseSpeedPhaseObstacleMinimum)
                activeStrength = Mathf.Min(activeStrength, 1f - SpeedPhaseObstacleMinimumRatio);
            stageSpeedMult = baseMult * (1f - activeStrength);
            obstacleState = elapsed < stageDuration
                ? ObstacleContactState.Decelerating
                : ObstacleContactState.Stopped;

            elapsed += Time.deltaTime;
            yield return null;
        }

        if (player != null)
            player.ClearChewingEffects();

        float recoveryStrength = baseMult > 0f ? Mathf.Clamp01(1f - stageSpeedMult / baseMult) : strength;
        yield return RecoverStageSpeed(baseMult, ObstacleRecoveryTime * recoveryStrength);
    }

    // ===== Obstacle contact control =====
    public void BeginObstacleContact()
    {
        if (rageMode) return;
        if (gameOver || awaitingAdContinue) return;

        obstacleContactCount++;
        lastObstacleTouchTime = Time.time;

        if (obstacleContactCount > 1)
            return;

        if (obstacleRoutine != null)
            StopCoroutine(obstacleRoutine);

        // 일반 장애물 감속으로 전환되면 에스컬레이터 이펙트의 수명도 끝낸다.
        var player = ResolvePlayer();
        if (player != null)
            player.ClearChewingEffects();
        obstacleRoutine = StartCoroutine(ObstacleContactSequence());
    }

    public void EndObstacleContact()
    {
        if (rageMode) return;

        obstacleContactCount--;
        if (obstacleContactCount < 0)
            obstacleContactCount = 0;

        if (obstacleContactCount > 0)
            return;

        // Keep the speed-phase slowdown state through recovery so effects cannot resume at half speed.
        if (obstacleState == ObstacleContactState.Pushing && !UseSpeedPhaseObstacleMinimum)
            obstacleState = ObstacleContactState.None;
    }

    private IEnumerator ObstacleContactSequence()
    {
        float baseMult =
            rageMode
            ? defaultStageSpeedMult * rageSpeedFactor
            : defaultStageSpeedMult;

        obstacleState = ObstacleContactState.Decelerating;
        bool speedPhaseContact = UseSpeedPhaseObstacleMinimum;
        float minimumMult = baseMult * SpeedPhaseObstacleMinimumRatio;
        yield return TweenStageSpeedMultCoroutine(stageSpeedMult, speedPhaseContact ? minimumMult : 0.2f, decelerateTime);

        obstacleState = ObstacleContactState.Pushing;

        float pushRemain = 0.5f;
        float pushMult = speedPhaseContact ? minimumMult : pushSpeed / StageManager.Instance.phaseBaseSpeed;

        if (rageMode)
            pushMult *= rageSpeedFactor;

        stageSpeedMult = pushMult;

        while (pushRemain > 0f)
        {
            pushRemain -= Time.deltaTime;

            if (Time.time - lastObstacleTouchTime < 0.1f)
                pushRemain += 0.2f;

            yield return null;
        }

        yield return RecoverStageSpeed(baseMult, ObstacleRecoveryTime);
    }

    private IEnumerator RecoverStageSpeed(float targetMult, float duration)
    {
        obstacleState = ObstacleContactState.Recovering;
        yield return TweenStageSpeedMultCoroutine(stageSpeedMult, targetMult, duration);

        obstacleState = ObstacleContactState.None;
        obstacleRoutine = null;
    }

    // ------------------ RESET ------------------
    public void ResetGame()
    {
        if (IsResetting || !IsArcadeScene(SceneManager.GetActiveScene()))
            return;

        if (awaitingAdContinue)
            CommitGameOver();

        IsResetting = true;
        gameOver = true;
        restartRoutine = StartCoroutine(ResetGameAfterSceneReady());
    }

    private IEnumerator ResetGameAfterSceneReady()
    {
        // Scene-loaded callbacks precede Start. Let scene components finish binding first.
        yield return null;

        var stageManager = ResolveConfiguredStageManager();
        if (stageManager != null)
            stageManager.StartStageLoop();
        ResetGameState();
        ClearMiniBossEntities();
        IsResetting = false;
        restartRoutine = null;
    }

    private StageManager ResolveConfiguredStageManager()
    {
        if (stageManagers == null || stageManagers.Count == 0)
            return StageManager.Instance;

        StageManager prefab = null;
        if (selectedStageManagerIndex >= 0)
        {
            if (selectedStageManagerIndex < stageManagers.Count)
                prefab = stageManagers[selectedStageManagerIndex]?.prefab;
            if (prefab == null)
                Debug.LogWarning($"Stage Managers Element {selectedStageManagerIndex}에 프리팹을 등록하세요.", this);
        }
        else
        {
            foreach (StageManagerEntry entry in stageManagers)
            {
                if (entry == null || !entry.use) continue;
                prefab = entry.prefab;
                break;
            }
        }

        StageManager current = StageManager.Instance;
        if (current != null && current == configuredStageManager && prefab == configuredStageManagerPrefab)
            return current;

        // Release the previous singleton before the selected prefab's Awake runs.
        if (current != null) current.Retire();
        configuredStageManager = null;
        configuredStageManagerPrefab = prefab;
        if (prefab == null) return null;

        configuredStageManager = Instantiate(prefab);
        configuredStageManager.name = prefab.name;
        // Keep the runtime manager in the arcade scene, outside persistent GameData.
        Scene scene = SceneManager.GetActiveScene();
        if (configuredStageManager.gameObject.scene != scene)
            SceneManager.MoveGameObjectToScene(configuredStageManager.gameObject, scene);
        configuredStageManager.enabled = true;
        configuredStageManager.gameObject.SetActive(true);
        return configuredStageManager;
    }

    private void OnValidate()
    {
        if (stageManagers == null) return;
        bool selected = false;
        foreach (StageManagerEntry entry in stageManagers)
        {
            if (entry == null || !entry.use) continue;
            if (selected) entry.use = false;
            else selected = true;
        }
    }

    private void ResetGameState()
    {
        arcadeSceneActive = true;
        arcadeRewardsGranted = false;
        adContinueUsedThisRun = false;
        ForceStopRage();
        Hitbox.ClearBossTargetCache();
        ZigzagLightning.ClearBossTargetCache();

        ClearBossAndBombObjectsNow();

        // ✅ 보스 트리거 리셋
        bossStage3Triggered = false;
        debugForceBossStage3 = false;

        if (obstacleRoutine != null)
        {
            StopCoroutine(obstacleRoutine);
            obstacleRoutine = null;
        }
        obstacleContactCount = 0;
        obstacleState = ObstacleContactState.None;
        forceStopStage = false;

        if (gameOverSpeedRoutine != null)
        {
            StopCoroutine(gameOverSpeedRoutine);
            gameOverSpeedRoutine = null;
        }
        if (gameOverUiRoutine != null)
        {
            StopCoroutine(gameOverUiRoutine);
            gameOverUiRoutine = null;
        }

        var launcher = ResolveBombLauncher();
        if (launcher != null)
        {
            launcher.ResetLauncherState();
        }

        var train = ResolveTrain();
        if (train != null)
            train.Reinit();

        stageSpeedMult = defaultStageSpeedMult;

        gameOver = false;
        rageMode = false;
        rageEndTime = -1f;
        rageReady = false;
        debugForceRage = false;
        debugForceMachineGunTrigger = false;
        ForceStopMachineGunSequence();

        if (speedTween != null) { StopCoroutine(speedTween); speedTween = null; }
        stageSpeedMult = defaultStageSpeedMult;

        score = 0;
        runScore = 0;
        runScoreElapsed = 0f;
        o2Score = 0;
        ArcadeVillageScore = 0;
        bestScoreClearedThisRun = false;

        MachineGunObstacle.ClearAllSpawnedObstacles();

        ResetUIAndObjects();

        var player = ResolvePlayer();
        if (player != null)
        {
            player.OnRageModeChanged(false);
            player.ResetPlayer();
        }

    }

    public void PrepareForSceneTransition()
    {
        SuspendForNonArcadeScene();
    }

    private void ClearMiniBossEntities()
    {
        MiniBoss[] activeMiniBosses = FindObjectsByType<MiniBoss>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < activeMiniBosses.Length; i++)
        {
            if (activeMiniBosses[i] != null)
                Destroy(activeMiniBosses[i].gameObject);
        }

        MiniBossBomb[] activeMiniBossBombs = FindObjectsByType<MiniBossBomb>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < activeMiniBossBombs.Length; i++)
        {
            if (activeMiniBossBombs[i] != null)
                Destroy(activeMiniBossBombs[i].gameObject);
        }
    }

    private void ResetUIAndObjects()
    {
        var rageUI = ResolveRageUi();
        var gate = ResolveGateHealth();
        var scoreUI = ResolveScoreUi();

        gate?.ResetGate();
        rageUI?.ResetRageUI();

        if (ObjectPool.Instance != null)
        {
            ObjectPool.Instance.ReturnAllActive(
                POOL_MISSILE,
                POOL_WARNING,
                POOL_SMOKE,
                POOL_GATE_SMOKE,
                POOL_GATE_SMOKE_BACK,
                POOL_SPEED_EFFECT
            );
        }

        var missileSpawners = Object.FindObjectsByType<MissileSpawner>(FindObjectsSortMode.None);
        for (int i = 0; i < missileSpawners.Length; i++)
        {
            var s = missileSpawners[i];
            if (s && s.gameObject.scene.IsValid())
                s.ResetSpawner();
        }

        var stage2Spawners = Object.FindObjectsByType<stage2prefabSpawner>(FindObjectsSortMode.None);
        for (int i = 0; i < stage2Spawners.Length; i++)
        {
            var s = stage2Spawners[i];
            if (s && s.gameObject.scene.IsValid())
                s.ResetSpawner();
        }

        OnRunReset?.Invoke();

        ReturnAllSceneObjectsOfType<Monster>();
        ReturnAllSceneObjectsOfType<speedEffect>();
        ReturnAllSceneObjectsOfType<Blood>();

        if (scoreUI != null)
        {
            scoreUI.scoreText.text = $"ENERGY: {GetCleanScore()}";
            scoreUI.o2Text.text = $"O2: {GetO2Score()}";
        }
    }

    private void ClearBossAndBombObjectsNow()
    {
        if (ObjectPool.Instance != null)
        {
            ObjectPool.Instance.ReturnAllActive(
                "BossMissile",
                "BossRageMissile",
                "BossSlimeArm",
                "BossSlimeCanon",
                "BossSlimeJelly",
                "BossSlimeCanonBall",
                "BossSlimeDamaging",
                "BombHead",
                "Bomb",
                "BombHitBox",
                "BombLaunchSmoke",
                "MachineGunBullet"
            );
        }

        ReturnAllSceneObjectsOfType<BossMissile>();
        ReturnAllSceneObjectsOfType<BossRageMissile>();
        ReturnAllSceneObjectsOfType<BossSlimeArm>();
        ReturnAllSceneObjectsOfType<BossSlimeCanon>();
        ReturnAllSceneObjectsOfType<BossSlimeJelly>();
        ReturnAllSceneObjectsOfType<BossSlimeCanonBall>();
        ReturnAllSceneObjectsOfType<Bomb>();
        ReturnAllSceneObjectsOfType<BombHitBox>();
        ReturnAllSceneObjectsOfType<BombLaunchSmoke>();
        ReturnAllSceneObjectsOfType<MachineGunBullet>();
    }

    private void ReturnAllSceneObjectsOfType<T>() where T : Component
    {
        var items = Object.FindObjectsByType<T>(FindObjectsSortMode.None);
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            if (item == null || !item.gameObject.scene.IsValid())
                continue;

            // Phase 내부 자식은 StageManager의 스냅샷/페이즈 풀로 복구해야 한다.
            // 여기서 Destroy해 버리면 pooled phase clone에서 해당 오브젝트가 영구 소실될 수 있다.
            if (item.GetComponentInParent<PhaseLayoutSnapshot>(true) != null)
                continue;

            if (ObjectPool.Instance != null && ObjectPool.Instance.TryReturnActive(item.gameObject))
                continue;

            Object.Destroy(item.gameObject);
        }
    }

    public void TriggerPlayerGameOver()
    {
        if (gameOver || awaitingAdContinue || IsResetting)
            return;

        if (adContinueUsedThisRun || ResolveGameOverUi()?.SupportsAdContinue != true || ResolveGateHealth()?.IsBroken == true)
        {
            TriggerGameOver();
            return;
        }

        RecordBestScore();
        StopObstacleSpeedChanges();
        awaitingAdContinue = true;
        gameOverSpeedRoutine = StartCoroutine(GameOverSlowStop());
        ScheduleGameOverUi();
    }

    public bool TryContinueWithAd()
    {
        if (!IsStageStoppedForAdContinue || ResolveGateHealth()?.IsBroken == true ||
            ResolvePlayer()?.TryReviveAfterDeath() != true)
            return false;

        adContinueUsedThisRun = true;
        ClearAdContinueOffer();
        // Start at the obstacle slowdown speed. A live encounter can then continue at its normal pace.
        stageSpeedMult = defaultStageSpeedMult * 0.2f;
        obstacleRoutine = StartCoroutine(RecoverStageSpeed(defaultStageSpeedMult, ObstacleRecoveryTime));
        return true;
    }

    private void ClearAdContinueOffer()
    {
        if (!awaitingAdContinue)
            return;

        if (gameOverSpeedRoutine != null)
        {
            StopCoroutine(gameOverSpeedRoutine);
            gameOverSpeedRoutine = null;
        }
        awaitingAdContinue = false;
    }

    public void TriggerGameOver()
    {
        if (gameOver) return;

        CommitGameOver();
        gameOverSpeedRoutine = StartCoroutine(GameOverSlowStop());
        ScheduleGameOverUi();
    }

    private void CommitGameOver()
    {
        ClearAdContinueOffer();
        gameOver = true;
        RecordBestScore();
        AwardVillageArcadeRewardsOnce();
        OnGameOver?.Invoke();
        StopObstacleSpeedChanges();
    }

    private void StopObstacleSpeedChanges()
    {
        ResolvePlayer()?.ClearChewingEffects();

        if (obstacleRoutine != null)
        {
            StopCoroutine(obstacleRoutine);
            obstacleRoutine = null;
        }
        obstacleContactCount = 0;
        obstacleState = ObstacleContactState.None;

        if (speedTween != null)
        {
            StopCoroutine(speedTween);
            speedTween = null;
        }
    }

    private void ScheduleGameOverUi()
    {
        if (gameOverUiRoutine != null)
            StopCoroutine(gameOverUiRoutine);
        gameOverUiRoutine = StartCoroutine(CoShowGameOverUIAfterDelay());
    }

    private void AwardVillageArcadeRewardsOnce()
    {
        if (arcadeRewardsGranted)
            return;

        arcadeRewardsGranted = true;

        VillageManagement villageManagement = VillageManagement.EnsureInstance();
        if (villageManagement == null)
            return;

        villageManagement.QueueArcadeResults(GetO2Score(), GetCleanScore(), ArcadeVillageScore);
    }

    private IEnumerator GameOverSlowStop()
    {
        float start = stageSpeedMult;
        float t = 0f;
        float duration = 1f;

        while (t < duration)
        {
            stageSpeedMult = Mathf.Lerp(start, 0f, t / duration);
            t += Time.deltaTime;
            yield return null;
        }

        stageSpeedMult = 0f;
        gameOverSpeedRoutine = null;
    }

    private IEnumerator CoShowGameOverUIAfterDelay()
    {
        float delay = Mathf.Max(0f, gameOverUiDelay);
        if (delay > 0f)
            yield return new WaitForSecondsRealtime(delay);
        while (awaitingAdContinue && gameOverSpeedRoutine != null)
            yield return null;

        var ui = ResolveGameOverUi();
        if (ui != null && (gameOver || awaitingAdContinue))
            ui.Show();

        gameOverUiRoutine = null;
    }

    internal static void AwardVillageScore(VillageScoreSource source, int amount, Vector3 position)
    {
        GameData data = Instance;
        if (data == null || amount <= 0 || data.gameOver || data.IsResetting ||
            data.awaitingAdContinue || data.arcadeRewardsGranted)
            return;

        data.ArcadeVillageScore += amount;
        ArcadePopup prefab = source switch
        {
            VillageScoreSource.Escalator => data.escalatorScorePrefab,
            VillageScoreSource.Monster => data.monsterScorePrefab,
            VillageScoreSource.Obstacle => data.obstacleScorePrefab,
            _ => null
        };
        if (prefab != null)
            Instantiate(prefab, position, Quaternion.identity).PlayRiseAndFade();
    }

    public void AddO2(int amount = 1) => o2Score = Mathf.Max(0, o2Score + amount);

    public void AddEnergyScore(int amount = 1)
    {
        if (amount <= 0)
            return;

        score = Mathf.Max(0, score + amount);
    }

    public void SpendO2(int amount = 1)
    {
        if (amount <= 0)
            return;

        o2Score = Mathf.Max(0, o2Score - amount);
    }

    public void HandleTrainObstacleHit(int oxygenPenalty = 1)
    {
        if (oxygenPenalty <= 0 || IsStageStoppedForAdContinue)
            return;

        SpendO2(oxygenPenalty);
        ResolveTrain()?.FlashOxygenLoss();
        ResolveScoreUi()?.FlashOxygenLoss();
        CameraShakeManager.Shake(CameraShakeManager.ShakeEvent.TrainHit);
    }

    public int GetCleanScore()
    {
        return score;
    }

    public int GetRunScore() => runScore;

    public int GetBestScore() => bestScore;

    public int GetO2Score() => o2Score;

    [ContextMenu("Clear Arcade Best Score")]
    public void ClearBestScore()
    {
        PlayerPrefs.DeleteKey(BestScoreKey);
        PlayerPrefs.Save();

        if (Instance != null)
        {
            Instance.bestScore = 0;
            Instance.bestScoreClearedThisRun = true;
            Instance.ResolveGameOverUi()?.RefreshBestScore(0);
        }
    }

    private void RecordBestScore()
    {
        if (bestScoreClearedThisRun || runScore <= bestScore)
            return;

        bestScore = runScore;
        PlayerPrefs.SetInt(BestScoreKey, bestScore);
        PlayerPrefs.Save();
    }

    private void UpdateRunScore(float deltaTime)
    {
        const float normalInterval = 0.4f;
        const float fastInterval = 0.2f;
        const float speedTolerance = 0.0001f;

        if (RageTransformFreezeController.IsGameplayPauseActive)
            return;

        if (stageSpeedMult < defaultStageSpeedMult - speedTolerance)
        {
            runScoreElapsed = 0f;
            return;
        }

        float interval = stageSpeedMult > defaultStageSpeedMult + speedTolerance
            ? fastInterval
            : normalInterval;

        float scoreMultiplier = StageManager.Instance != null && StageManager.Instance.IsSpeedPhaseSpeedActive ? 1.5f : 1f;
        runScoreElapsed += Mathf.Max(0f, deltaTime) * scoreMultiplier;
        while (runScoreElapsed >= interval)
        {
            runScore++;
            runScoreElapsed -= interval;
        }
    }

    public Coroutine TweenStageSpeedMult(float targetMult, float duration)
    {
        if (speedTween != null) StopCoroutine(speedTween);
        speedTween = StartCoroutine(_TweenStageSpeedMult(targetMult, duration));
        return speedTween;
    }

    private IEnumerator _TweenStageSpeedMult(float targetMult, float duration)
    {
        float start = stageSpeedMult;
        float t = 0f;
        duration = Mathf.Max(0.0001f, duration);

        while (t < duration)
        {
            float k = t / duration;
            stageSpeedMult = Mathf.Lerp(start, targetMult, k);
            t += Time.deltaTime;
            yield return null;
        }
        stageSpeedMult = targetMult;
        speedTween = null;
    }

    private IEnumerator TweenStageSpeedMultCoroutine(float from, float to, float duration)
    {
        if (forceStopStage) yield break;

        float t = 0f;
        duration = Mathf.Max(0.0001f, duration);

        while (t < duration)
        {
            stageSpeedMult = Mathf.Lerp(from, to, t / duration);
            t += Time.deltaTime;
            yield return null;
        }
        stageSpeedMult = to;
    }

    private void ForceStopRage()
    {
        rageMode = false;
        rageEndTime = -1f;
        rageReady = false;
        debugForceRage = false;
        debugForceMachineGunTrigger = false;
        ForceStopMachineGunSequence();

        if (speedTween != null)
        {
            StopCoroutine(speedTween);
            speedTween = null;
        }

        stageSpeedMult = defaultStageSpeedMult;

        MachineGunObstacle.ClearAllSpawnedObstacles();

        OnRageEnd?.Invoke();
    }

    private Player ResolvePlayer()
    {
        if (playerRef == null)
            playerRef = Object.FindFirstObjectByType<Player>();

        return playerRef;
    }

    private BombLauncher ResolveBombLauncher()
    {
        if (bombLauncherRef == null)
            bombLauncherRef = Object.FindFirstObjectByType<BombLauncher>();

        return bombLauncherRef;
    }

    private Train ResolveTrain()
    {
        if (trainRef == null)
            trainRef = Object.FindFirstObjectByType<Train>();

        return trainRef;
    }

    private RageUIController ResolveRageUi()
    {
        if (rageUiRef == null)
            rageUiRef = Object.FindFirstObjectByType<RageUIController>();

        return rageUiRef;
    }

    private GateHealth ResolveGateHealth()
    {
        if (gateHealthRef == null)
            gateHealthRef = Object.FindFirstObjectByType<GateHealth>();

        return gateHealthRef;
    }

    private ScoreUI ResolveScoreUi()
    {
        if (scoreUiRef == null)
            scoreUiRef = Object.FindFirstObjectByType<ScoreUI>();

        return scoreUiRef;
    }

    private GameOverUI ResolveGameOverUi()
    {
        if (gameOverUiRef == null)
            gameOverUiRef = Object.FindFirstObjectByType<GameOverUI>();

        return gameOverUiRef;
    }

    private void SuspendForNonArcadeScene()
    {
        if (awaitingAdContinue)
            CommitGameOver();

        adContinueUsedThisRun = false;
        GameplayFramePacing.Release(this);
        arcadeSceneActive = false;
        gameOver = true;
        StopRuntimeCoroutines();
        RageTransformFreezeController.EndActivePause();
        ForceStopRage();
        Hitbox.ClearBossTargetCache();
        ZigzagLightning.ClearBossTargetCache();
        ClearSceneReferences();
    }

    private void ApplyPendingSelectedPlayer()
    {
        if (!hasPendingSelectedPlayer)
            return;

        ConfigureSelectedPlayer(pendingSelectedPlayerType, pendingSelectedPlayerLevel);
        hasPendingSelectedPlayer = false;
    }

    private void StopRuntimeCoroutines()
    {
        IsResetting = false;
        if (restartRoutine != null)
        {
            StopCoroutine(restartRoutine);
            restartRoutine = null;
        }

        if (speedTween != null)
        {
            StopCoroutine(speedTween);
            speedTween = null;
        }

        if (obstacleRoutine != null)
        {
            StopCoroutine(obstacleRoutine);
            obstacleRoutine = null;
        }

        if (gameOverSpeedRoutine != null)
        {
            StopCoroutine(gameOverSpeedRoutine);
            gameOverSpeedRoutine = null;
        }

        if (gameOverUiRoutine != null)
        {
            StopCoroutine(gameOverUiRoutine);
            gameOverUiRoutine = null;
        }
    }

    private void ClearSceneReferences()
    {
        playerRef = null;
        bombLauncherRef = null;
        trainRef = null;
        rageUiRef = null;
        gateHealthRef = null;
        scoreUiRef = null;
        gameOverUiRef = null;
    }

    internal static bool IsArcadeScene(Scene scene)
    {
        if (!scene.IsValid() || string.IsNullOrEmpty(scene.name))
            return false;

        return scene.name.ToLowerInvariant().StartsWith(ArcadeScenePrefix);
    }
}
