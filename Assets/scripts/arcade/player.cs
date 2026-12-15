using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine.Serialization;

public class Player : MonoBehaviour
{
    private static readonly ProfilerMarker UpdateSample = new ProfilerMarker("Arcade.PlayerInput");
    private static int nextItemBossAttackId;
    // The effects from one attack share one hit per item boss.
    private int itemBossAttackId;

    // Virtual context preserves the arcade controller and all serialized tuning in race slots.
    protected virtual bool UsesArcadeSystems => true;
    public virtual int CharacterType => GameData.Instance != null ? GameData.Instance.selectedPlayerType : 1;
    protected virtual int CharacterLevel => GameData.Instance != null ? GameData.Instance.playerLevels[CharacterType] : 1;
    private bool HasCharacterContext => !UsesArcadeSystems || GameData.Instance != null;
    protected virtual bool ReadKey(KeyCode key) => UsesArcadeSystems ? ArcadeControlButton.GetKey(key) : Input.GetKey(key);
    protected virtual bool ReadKeyDown(KeyCode key) => UsesArcadeSystems ? ArcadeControlButton.GetKeyDown(key) : Input.GetKeyDown(key);
    protected virtual bool ReadKeyUp(KeyCode key) => UsesArcadeSystems ? ArcadeControlButton.GetKeyUp(key) : Input.GetKeyUp(key);
    internal bool IsJumpHeld => ReadKey(KeyCode.Space);
    protected virtual void OnPlayerDied() => GameData.Instance?.TriggerPlayerGameOver();
    protected virtual void OnStompStarted() { }
    protected virtual void OnObstacleContactStarted()
    {
        if (UsesArcadeSystems && GameData.Instance != null) GameData.Instance.BeginObstacleContact();
    }
    protected virtual void OnObstacleContactEnded()
    {
        if (UsesArcadeSystems && GameData.Instance != null) GameData.Instance.EndObstacleContact();
    }
    protected bool AttackInProgress => isAttacking;
    protected bool Grounded => isGrounded;

    protected void RefreshCharacterStats()
    {
        stats = StatsManager.GetPlayerStats(CharacterType, Mathf.Max(1, CharacterLevel));
        if (animOverride != null) animOverride.ApplyOverrides(true);
    }

    protected void InterruptForRaceKnockback()
    {
        StopAllCoroutines();
        StopGroundedAttackRoutine();
        StopLandingRoutine();
        EndP3AttackPhysicsLock();
        isAttacking = isLanding = hasLanded = attackQueued = p3NormalAttackQueued = false;
        isInvincible = false;
        rb.gravityScale = cachedGravity;
        foreach (var hitbox in GetComponentsInChildren<Hitbox>())
            if (hitbox.Owner == this) hitbox.DespawnNow();
        ChangeAnimation("Hurt");
    }

    private enum RageSmokeDirection
    {
        None,
        Normal,
        Up,
        Down
    }

    // 0=Player1, 1=Player2, 2=Player3, 3=Player4, 4=Player5
    private const int T0 = 0, T1 = 1, T2 = 2, T3 = 3, T4 = 4, T5 = 5;

    [Header("Bomb Launcher (Mana 5 trigger)")]
    public BombLauncher bombLauncher;   // 인스펙터 연결
    public int manaForLauncher = 7;

    private int manaCount = 0;



    [Header("Blood FX")]
    public GameObject bloodNormal;
    public GameObject bloodMissile;
    public GameObject bloodSaw;
    public GameObject bloodHill;

    [Header("Jump Settings")]
    public float jumpSpeed = 8f;

    [Header("Player Info")]

    private int level;
    private PlayerStats stats;

    [Header("Hitboxes")]
    public GameObject hitboxPrefabP1;
    public GameObject hitboxPrefabP3;
    public GameObject hitboxPrefabP5;

    [Header("Type5 (Stomp)")]
    public float stompSpeed = -18f;
    public float landDuration = 0f;
    // Jump 타임 기록
    private float lastJumpTime = -999f;

    [Header("Type3 (Dash Attack)")]
    private float p3NormalAttackDistance = 3.3f;
    private float p3NormalAttackDuration = 0.15f;
    public float p3NormalAttackHitDuration = 0.15f;

    [Header("Smoke Prefabs")]
    public GameObject smokeEffectPrefab;    // 기본
    public GameObject smokeEffectPrefabP3;  // Player3 전용
    public GameObject smokeEffectPrefabP4;  // Player4 전용
    public GameObject smokeEffectPrefabP5;  // Player5 전용

    [Header("Effect Pooling")]
    public bool useEffectPool = true;
    public string projectilePoolTag = "ProjectileBall";
    public string dummyProjectilePoolTag = "DummyBallP4";
    public string lightningPoolTag = "P4LightningNormal";
    public string p4RageLightningPoolTag = "P4LightningRage";
    public string p2ProjectileSmokePoolTag = "P2ProjectileSmoke";
    public string smokePoolTag = "Smoke";
    public string smokeP3PoolTag = "Smoke";
    public string smokeP4PoolTag = "Smoke";
    public string smokeP5PoolTag = "Smoke";
    public string floorSmokePoolTag = "Smoke";
    public string rage24SmokePoolTag = "p24ragesmoke";
    public string rage1SmokePoolTag = "p1ragesmoke";
    public string rage3SmokePoolTag = "p3ragesmoke";
    public string rageSmokePoolTag = "transformSmoke";
    public string rageSmokePoolTagSecondary = "transformSmoke";
    public string rageAttackSmokePoolTag = "p5ragesmoke";
    public string rageAttackSmokePoolTagSecondary = "p5ragesmoke_secondary";
    public string hitboxP1PoolTag = "PlayerHitboxP1";
    public string hitboxP3PoolTag = "PlayerHitboxP3";
    public string hitboxP5PoolTag = "PlayerHitboxP5";
    private const string p1RageHitboxPoolTag = "PlayerRageHitboxP1";
    private const string p3RageLandingHitboxPoolTag = "PlayerRageLandingHitboxP3";
    public string p2RageLaserPoolTag = "P2RageLaser";
    public string speedEffectPoolTag = "SpeedEffect";
    public string runningSmokePoolTag = "runningSmoke";

    [Header("Stats")]
    public int lives = 3;

    [Header("References")]
    public Rigidbody2D rb;
    public Animator anim;

    [Header("Walk Animation Speed")]
    public float baseWalkAnimSpeed = 1f;
    public bool useAbsoluteWalkSpeedMultiplier = true;
    public float walkAnimSpeedSmooth = 0f;

    [Header("Spawn Intro")]
    public float gameplayX = -3.25f;
    public Vector2 introAppearPosition = new Vector2(-1.8f, 1.1f);
    public float introTotalDuration = 1.5f;
    public float introStartDelay = 0.2f;
    public float introGateLeadTime = 0.15f;
    public float introDiagonalXSpeed = 3.5f;
    public float introClimbYSpeed = -2f;
    public float introMinDiagonalTime = 0.2f;
    public float introGroundProbeDistance = 3f;
    public bool closeGateAfterIntro = true;

    private bool isRageMode = false;
    private float rageEndTime = 0f;
    [Header("Rage Prefabs")]
    public GameObject p1RageHitboxPrefab;
    public GameObject p2RageLaserPrefab;   // Player2 분노 레이저
    public GameObject p3RageLandingHitboxPrefab;
    public GameObject rage24SmokePrefab;
    public GameObject p4RageLightningPrefab; // Player4 분노 번개
    public GameObject rage1SmokePrefab;
    public GameObject rage3SmokePrefab;
    public Vector2 p5RageBrickSpawnWorldPos = new Vector2(4.65f, -2.42f);
    public float p5RageBrickSpawnZ = -0.5f;

    private int originalAttack;
    private int originalHealth;

    [Header("Rage Settings")]
    public float rageDuration;
    public GameObject rageSmokePrefab;
    public GameObject rageSmokePrefabSecondary;
    public GameObject rageAttackSmokePrefab;
    public GameObject rageAttackSmokePrefabSecondary;
    public GameObject rageAttachedSmokePrimary;
    public GameObject rageAttachedSmokeSecondary;
    public Vector2 rageTransformHitboxSize = new Vector2(15f, 2f);
    public Vector2 rageTransformHitboxOffset = Vector2.zero;
    public Vector3 rageSmokeOffset = Vector3.zero;
    public Vector3 rageSmokeOffsetSecondary = Vector3.zero;
    public Vector2 rageAttachedSmokeLocalPosPrimary = Vector2.zero;
    public Vector2 rageAttachedSmokeLocalPosSecondary = Vector2.zero;

    [Header("Rage Speed Effect")]
    public GameObject speedEffectPrefab;
    public Vector2[] speedEffectSpawnWorldPositions = new Vector2[]
    {
        new Vector2(27f, -3.57f),
        new Vector2(27f, 4.27f)
    };
    public float speedEffectMoveSpeed = 10f;
    public float speedEffectSpawnInterval = 0.2f;
    public float speedEffectDespawnX = -20f;
    [Min(0f)]
    [Tooltip("분노 종료 시 이미 생성된 스피드 이펙트가 이동하면서 투명해지는 시간(초)입니다. 0이면 즉시 투명해집니다.")]
    public float speedEffectFadeDuration = 1f;

    [Header("Sonic Boom (index 0~4 = Player1~5)")]
    [Tooltip("각 플레이어가 스피드 모션 중 정상 속도로 이동할 때 표시할 프리팹입니다. 비워두면 표시하지 않습니다.")]
    public GameObject[] sonicBoomPrefabs = new GameObject[5];
    public Vector3 sonicBoomLocalOffset = Vector3.zero;

    private float lastStompTime = -999f;

    private string lastGroundTag = null;
    private Collider2D lastGroundCol = null;
    private readonly Collider2D[] groundOverlapResults = new Collider2D[8];
    private readonly ContactPoint2D[] groundContactPoints = new ContactPoint2D[16];
    private readonly RaycastHit2D[] introGroundHits = new RaycastHit2D[16];
    private readonly JumpParticleState normalJumpParticles = new JumpParticleState();
    private readonly JumpParticleState rageJumpParticles = new JumpParticleState();
    private readonly JumpParticleState speedJumpParticles = new JumpParticleState();
    private Animator parameterCacheAnimator;
    private RuntimeAnimatorController parameterCacheController;
    private readonly Dictionary<int, AnimatorControllerParameterType> animatorParameters = new Dictionary<int, AnimatorControllerParameterType>(16);
    bool attackQueued = false;
    private float attackQueuedTime = 0f;   // 공격키 예약 시각 기록
    private float attackQueueWindow = 0.2f;
    private bool p3NormalAttackQueued = false;
    private float p3ChainAttackWindow = 0.35f;
    private float p3LastAttackEndTime = -999f;
    private bool isTransformLock = false;
    private float transformLockEndTime = 0f;
    private bool blockJumpUntilReleaseAfterTransform = false;
    private bool blockJumpUntilReleaseAfterMachineGunTransfer = false;
    public float transformLockDuration = 0.9f;

    // ===== Ranged (Player2/Player4) =====
    [Header("P2/P4 Prefabs & VFX")]
    public ZigzagLightning lightningPrefab;       // P4 번개 프리팹 (ZigzagLightning)
    public ProjectileBall dummySmokeBallPrefab;   // P4 바닥 스모크용 더미 공 (데미지 0)
    public GameObject floorSmokePrefab;           // 바닥에 터질 때 쓸 스모크(없으면 기존 smokeEffectPrefab 사용)

    // 발사 각도/속도 공통 파라미터
    [Header("Ranged Tunables")]
    public float projectileSpeed = 20f; // P2 공 속도(요청: 20)
    public float dummyProjectileSpeed = 40f; 
    public float angle45Deg = 45f;      // 45도
    private float fireRecovery = 0.25f;
    



    // ===== Ranged (Player2/Player4) =====
    [Header("Ranged (Player2/4)")]
    public Transform p2Muzzle;                 // Player2 발사 위치
    public ProjectileBall projectilePrefab;     // Player2 발사체 프리팹
    public Transform p4Emitter;                // Player4 전기 시작점
    private int hp;     // 현재 체력
    private int maxHp;  // 최대 체력
    private bool rageWarningBlinkPlayed = false;
    private bool isLanding = false;
    private float lastGroundedTime = -999f;
    private float attackStateStartTime = -999f;
    private float flyattackProtectedUntil = -999f;
    private bool isSpawnIntroActive = false;
    private Coroutine spawnIntroRoutine;
    private bool spawnIntroPhysicsActive;
    private RigidbodyType2D spawnIntroOriginalBodyType;
    // A stopped intro coroutine must return its gate hold before another intro begins.
    private bool spawnIntroGateHoldActive;
    private bool isMachineGunTransferActive;
    private bool isMachineGunBoarded;
    public bool IsSpawnOrTransferActive => isSpawnIntroActive || isMachineGunTransferActive || isMachineGunBoarded;
    private readonly List<Renderer> hiddenMachineGunChildRenderers = new List<Renderer>();
    private bool jumpedThisAirborne = false;
    private Coroutine rangedFlyattackLatchRoutine;
    private Coroutine rageRangedGroundAttackRoutine;
    private Coroutine activeGroundAttackRoutine;
    private bool p1RageFloorAttackQueued;
    private const float rangedFlyattackDuration = 0.5f;
    private Coroutine activeLandingRoutine;
    private const float rageRangedAttackAnimDuration = 0.5f;
    private const float stompFlyattackProtectDuration = 0.1f;

    [Header("Running Smoke")]
    public GameObject runningSmokePrefab;
    public Vector3 runningSmokeLocalOffset = new Vector3(-0.4f, -0.55f, 0f);
    public float runningSmokeNormalSpeed = 1f;
    public float runningSmokeRageSpeed = 1.5f;

    [Header("Escalator Chewing Effects")]
    [Tooltip("접촉 지연 후 생성되며, 생성 즉시 설정된 감속 강도의 1/3을 적용합니다.")]
    public GameObject chewingEffect1Prefab;
    public Vector2 chewingEffect1LocalPosition;
    [Tooltip("접촉 중 두 번째 단계에 추가되며, 이펙트 2개가 있으면 설정된 감속 강도의 2/3을 적용합니다.")]
    public GameObject chewingEffect2Prefab;
    public Vector2 chewingEffect2LocalPosition;
    [Tooltip("접촉 중 세 번째 단계에 추가되며, 이펙트 3개가 있으면 설정된 감속 강도 전체를 적용합니다. 에스컬레이터에서 떨어지면 모두 제거하고 속도 복구를 시작합니다.")]
    public GameObject chewingEffect3Prefab;
    public Vector2 chewingEffect3LocalPosition;

    private readonly List<GameObject> chewingEffects = new List<GameObject>(3);
    private readonly HashSet<Collider2D> activeEscalatorContacts = new HashSet<Collider2D>();
    private int chewingEffectStage;


    [Header("Obstacle SlowMo Reposition")]
    public float slowToReverseDuration = 1f;   // 6 -> -2 (보간 1초)
    public float baseMoverSpeed = 6f;          // Mover.baseSpeed
    public float resumeDelay = 0f;
    public float holdDuration = 0.5f;            // ★ 고정 시간 1초

    private ObstacleType lastHitObstacleType = ObstacleType.Normal;


    

    // 상태
    private bool isGrounded = true;
    private bool isAttacking = false;
    public bool isDead = false;
    private bool hasLanded = false;
    private bool isInvincible = false;
    private const float HurtAnimationDuration = 0.5f;
    private const float DamageProtectionDuration = 3f;
    private Coroutine damageProtectionRoutine;
    private Coroutine deathSlideRoutine;
    private Vector3 positionBeforeDeath;

    private string currentAnim = "";
    private float cachedGravity = 1f;
    private float currentWalkAnimSpeed = 1f;
    private SpriteRenderer sr;
    private Collider2D normalBodyCollider;
    private Collider2D bodyCollider;
    private bool speedColliderObjectStartsInactive;
    [SerializeField, Tooltip("스피드 점프 전용 콜라이더. 비워 두면 speed collider라는 자식에서 찾습니다.")]
    private Collider2D speedCollider;
    internal Collider2D BodyCollider => bodyCollider != null ? bodyCollider : GetComponent<Collider2D>();
    private PlayerAnimOverride animOverride;
    private RigidbodyConstraints2D p3AttackOriginalConstraints;
    private bool p3AttackPhysicsLocked = false;
    private float p3AttackHazardIgnoreUntil = -999f;
    private const float p3AttackInvulnerabilityPortion = 4f / 5f;
    public HealthBarUI bar;

    [Header("Obstacle Bump")]
    public float bumpVelocityY = 4f;      // 위/아래로 확 튀기는 속도
    public float bumpDistance = 0.25f;     // 보장 이동 거리
    public float bumpDuration = 0.10f;    // 이 거리만큼 이동에 걸리는 시간
    private float lastBumpTime = -999f;
    private bool justRecoveredFromRage = false;
    [Header("Jump Particles")]
    [FormerlySerializedAs("jumpParticleObject")]
    public GameObject normalJumpParticleObject;
    [FormerlySerializedAs("jumpParticleObject2")]
    public GameObject rageJumpParticleObject;
    [Tooltip("스피드 페이즈에서 일반 점프 파티클 대신 사용할 오브젝트입니다. 비워두면 일반 점프 파티클을 유지합니다.")]
    public GameObject speedJumpParticleObject;
    private bool isInHurtWindow = false;
    private int obstacleTouchCount = 0;
    
    
    public static Player Instance { get; private set; }
    private bool effectPoolsPrewarmed = false;
    private GameObject rageTransformColliderObj;
    private BoxCollider2D rageTransformBox;
    private Hitbox rageTransformHitbox;
    private MachineGun activeMachineGun;
    private GameObject activeRageSmokePrimary;
    private GameObject activeRageSmokeSecondary;
    private GameObject runtimeAttachedRageSmokePrimary;
    private GameObject runtimeAttachedRageSmokeSecondary;
    private RageSmokeDirection currentRageSmokeDirection = RageSmokeDirection.None;
    private readonly HashSet<int> activeHazardContactIds = new HashSet<int>();
    private readonly Dictionary<int, ObstacleType> cachedObstacleTypes = new Dictionary<int, ObstacleType>(64);
    private float nextSpeedEffectSpawnTime = -1f;
    private readonly List<speedEffect> activeRageSpeedEffects = new List<speedEffect>();
    private float jumpObstacleJumpLockUntil = -1f;
    private bool resumeStompAttackAfterJumpObstacle = false;
    private GameObject activeRunningSmoke;
    private GameObject activeSonicBoom;
    private GameObject activeSonicBoomPrefab;
    private GameObject activeP2RageLaser;
    private GameObject activeP4RageLightning;
    private bool nextP4NormalAnimationIsSecond;
    private bool nextP2RageAnimationIsSecond;
    private bool nextP4RageAnimationIsSecond;
    private float groundProbeDistance = 0.28f;
    private float groundOverlapHeight = 0.12f;
    private float groundedLossGraceTime = 0.06f;
    private float ungroundedCandidateTime = -999f;
    private const float MinGroundContactNormalY = 0.2f;

    private void RefreshLivesUI()
    {
        if (bar != null)
            bar.SetHealth(lives);
    }

    protected virtual void Awake()
    {
        if (UsesArcadeSystems)
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        if (!rb) rb = GetComponent<Rigidbody2D>();
        if (UsesArcadeSystems && rb.interpolation == RigidbodyInterpolation2D.None)
            rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        if (!anim) anim = GetComponent<Animator>();
        sr = GetComponent<SpriteRenderer>();
        InitializeBodyColliders();
        animOverride = GetComponent<PlayerAnimOverride>();
        cachedGravity = rb.gravityScale;
        currentWalkAnimSpeed = baseWalkAnimSpeed;
        anim.speed = baseWalkAnimSpeed;
        if (UsesArcadeSystems) SetupRageTransformCollider();
        UpdateJumpParticleEmission(currentAnim);

        EnsureEffectPoolTagIsolation();
        PrewarmEffectPools();
    }

    protected virtual void Update()
    {
        using var sample = UpdateSample.Auto();
        if (isDead)
        {
            ClearRunningSmokeImmediate();
            return;
        }
        if (isSpawnIntroActive || isMachineGunTransferActive)
        {
            UpdateWalkAnimationSpeed();
            return;
        }
        if (isMachineGunBoarded)
        {
            // While hidden inside the gate, only the mounted machine gun may receive input.
            if (HandleMachineGunControlOverride())
                UpdateWalkAnimationSpeed();

            return;
        }
        if (isRageMode)
        {
            if (isTransformLock && Time.time >= transformLockEndTime)
            {
                EndRageTransform();
                ApplyLocomotionAnimation();
            }
            // ✅ 분노 끝나기 2초 전에만 1번 실행
            if (!rageWarningBlinkPlayed && rageEndTime - Time.time <= 1.2f)
            {
                StartCoroutine(BlinkRageWarningEffect());
                rageWarningBlinkPlayed = true;
            }

            // ✅ 분노 끝났을 때
            if (Time.time >= rageEndTime)
            {
                EndRageTransform();
                isRageMode = false;
                rageWarningBlinkPlayed = false;
                ClearP2RageLaserReference();
                StopRageSpeedEffect();
                SetAttachedRageSmokesActive(false);
                ClearRageTransformSmokes();
                UpdateJumpParticleEmission(currentAnim);

                stats.attack = originalAttack;
                RefreshLivesUI();

                if (animOverride != null)
                {
                    animOverride.SetRageMode(false);
                    animOverride.ApplyOverrides(force: true);
                }

                anim.ResetTrigger("Jump");
                anim.ResetTrigger("Attack");
                anim.ResetTrigger("Flyattack");
                anim.ResetTrigger("Land");
                anim.ResetTrigger("Walk");
                anim.ResetTrigger("Still");

                anim.Rebind();
                anim.Update(0f);
                currentAnim = "";

                justRecoveredFromRage = true;
                StopGroundedAttackRoutine();
                EndP3AttackPhysicsLock();
                isAttacking = false;
                isLanding = false;
                hasLanded = false;
                attackQueued = false;
                isInvincible = false;
            }
            else
            {
                TrySpawnRageSpeedEffect();
            }
        }

        if (isDead) return;
        SyncSpeedPhaseAirAnimation();
        SyncGroundedState();
        ResolveRageRangedGroundedFlyattack();
        ResolvePostRageAnimationRecovery();
        RecoverGroundedStompState();

        if (HandleMachineGunControlOverride())
        {
            UpdateWalkAnimationSpeed();
            return;
        }

        HandleMovement();
        HandleJump();
        HandleAttackInput();
        HandleLandSequencing();
        RecoverStuckGroundAttack();
        UpdateWalkAnimationSpeed();
        TrySpawnRunningSmoke();
    }

    private bool HandleMachineGunControlOverride()
    {
        if (activeMachineGun == null || !activeMachineGun.IsPlayerControlActive)
            return false;

        if (rb != null)
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

        if (!isTransformLock && currentAnim != "Still")
            ChangeAnimation("Still");

        activeMachineGun.HandlePlayerControl();
        return true;
    }

    protected virtual void LateUpdate()
    {
        SyncSpeedJumpCollider();
        normalJumpParticles.DeactivateIfFinished();
        rageJumpParticles.DeactivateIfFinished();
        speedJumpParticles.DeactivateIfFinished();
        SyncSonicBoom();
        SyncRunningSmoke();
        SyncRageTransformSmokes();
        SyncP2RageLaser();
        UpdateRageSmokeAnimationState();
    }

    public void SetMachineGunController(MachineGun machineGun)
    {
        activeMachineGun = machineGun;
        // Arcade 1 can reach machine-gun control before its boarding coroutine completes.
        // Mark it boarded here as well so hidden player input never reaches normal movement.
        isMachineGunBoarded = machineGun != null;
        StopGroundedAttackRoutine();
        StopLandingRoutine();
        StopRageRangedGroundAttackTimer();
        EndP3AttackPhysicsLock();
        isAttacking = false;
        isLanding = false;
        hasLanded = false;
        attackQueued = false;
        p3NormalAttackQueued = false;
    }

    public void ClearMachineGunController(MachineGun machineGun)
    {
        if (activeMachineGun != machineGun)
            return;

        activeMachineGun = null;
    }
    private enum SpeedPhaseTransition { None, Start }
    private SpeedPhaseTransition speedPhaseTransition;
    private bool observedSpeedPhaseActive;
    private bool speedStartRequired;
    private bool speedStartWaitsForJump;
    private enum SpeedAirPose { Level, Up, Down }
    private const float SpeedAirVelocityThreshold = 0.5f;
    private const float SpeedAirBridgeDuration = 0.3f;
    private bool speedAirBridgeActive;
    private SpeedAirPose speedAirBridgeTarget;
    private float speedAirBridgeEndTime;

    private bool IsSpeedPhaseAnimationActive => UsesArcadeSystems && !isDead && !isRageMode &&
        StageManager.Instance != null && StageManager.Instance.IsSpeedPhaseAnimationActive;

    private bool CanUseSpeedPhaseJumpAnimation => IsSpeedPhaseAnimationActive &&
        (GameData.Instance == null || !GameData.Instance.IsObstacleSlowdownActive);

    private bool CanPresentSpeedPhaseTransition => !isDead && !isRageMode && !isTransformLock &&
        !isSpawnIntroActive && !isMachineGunTransferActive && !isMachineGunBoarded &&
        !isInHurtWindow && currentAnim != "Hurt" && currentAnim != "Die" && currentAnim != "Transform";

    private void ObserveSpeedPhaseWindow()
    {
        bool active = IsSpeedPhaseAnimationActive;
        if (active != observedSpeedPhaseActive)
        {
            observedSpeedPhaseActive = active;
            speedPhaseTransition = SpeedPhaseTransition.None;
            speedAirBridgeActive = false;
            ResetSpeedAnimationTrigger();
            speedStartRequired = active;
            speedStartWaitsForJump = false;
            UpdateJumpParticleEmission(currentAnim);
        }

        if (active && !CanUseSpeedPhaseJumpAnimation)
        {
            speedPhaseTransition = SpeedPhaseTransition.None;
            speedAirBridgeActive = false;
            speedStartRequired = true;
            speedStartWaitsForJump = true;
            ResetSpeedAnimationTrigger();
            return;
        }

        if (active && HasParam(anim, "Steady"))
            anim.ResetTrigger("Steady");

        if (!CanPresentSpeedPhaseTransition || isAttacking || isLanding)
            return;
        if (active && speedStartRequired && (!speedStartWaitsForJump || currentAnim == "Jump"))
            BeginSpeedPhaseTransition();
    }

    public void NotifySpeedPhaseCompleted()
    {
        ObserveSpeedPhaseWindow();
        if (!UsesArcadeSystems || IsSpeedPhaseAnimationActive || !CanPresentSpeedPhaseTransition ||
            isAttacking || isLanding || speedPhaseTransition != SpeedPhaseTransition.None)
            return;
        if (currentAnim != "Walk" && currentAnim != "Jump" && currentAnim != "Still")
            return;

        BeginSpeedPhaseTransition();
        if (speedPhaseTransition == SpeedPhaseTransition.None)
        {
            ChangeAnimation(currentAnim);
            return;
        }

        // Consume the self-transition before locomotion can finish the previous intro.
        if (anim.GetCurrentAnimatorStateInfo(0).IsName("Base Speed Start"))
            anim.Update(0f);
    }

    private void BeginSpeedPhaseTransition()
    {
        if (GameData.Instance != null && GameData.Instance.IsObstacleSlowdownActive)
            return;

        speedAirBridgeActive = false;
        const string trigger = "Speed Start";
        speedStartRequired = false;
        speedStartWaitsForJump = false;
        if (!HasParam(anim, trigger))
            return;

        speedPhaseTransition = SpeedPhaseTransition.Start;
        ResetWalkAnimationSpeedImmediate();
        ResetSpeedAnimationTrigger();
        foreach (string other in SpeedPhaseInterruptedTriggers)
            if (HasParam(anim, other)) anim.ResetTrigger(other);
        anim.SetTrigger(trigger);
    }

    private static readonly string[] SpeedPhaseInterruptedTriggers =
        { "Walk", "Jump", "Still", "Steady", "Attack", "Flyattack", "Land" };

    private bool HandleSpeedPhaseAnimationRequest(ref string logicalTrigger)
    {
        ObserveSpeedPhaseWindow();
        bool active = CanUseSpeedPhaseJumpAnimation;
        if (active && (logicalTrigger == "Still" || logicalTrigger == "Steady"))
            logicalTrigger = isGrounded ? "Walk" : "Jump";

        if (logicalTrigger == "Hurt" || logicalTrigger == "Die" || logicalTrigger == "Transform")
        {
            speedAirBridgeActive = false;
            speedPhaseTransition = SpeedPhaseTransition.None;
            speedStartRequired = active && logicalTrigger == "Hurt";
            speedStartWaitsForJump = speedStartRequired;
            ResetSpeedAnimationTrigger();
            return false;
        }

        if (logicalTrigger != "Jump")
            speedAirBridgeActive = false;

        bool locomotion = logicalTrigger == "Walk" || logicalTrigger == "Jump" || logicalTrigger == "Still" || logicalTrigger == "Steady";
        // Each new jump plays its intro once; per-frame Jump synchronization must not restart it.
        bool enteringSpeedJump = logicalTrigger == "Jump" && currentAnim != "Jump";
        if (active && speedPhaseTransition == SpeedPhaseTransition.None &&
            (speedStartRequired || enteringSpeedJump) && logicalTrigger == "Jump" && !isTransformLock &&
            !isMachineGunBoarded && !isMachineGunTransferActive && !isSpawnIntroActive)
            BeginSpeedPhaseTransition();

        if (speedPhaseTransition == SpeedPhaseTransition.None)
            return false;
        if (!locomotion)
        {
            speedPhaseTransition = SpeedPhaseTransition.None;
            ResetSpeedAnimationTrigger();
            return false;
        }

        // Locomotion keeps its gameplay meaning without cutting the one-shot clip short.
        currentAnim = logicalTrigger;
        UpdateJumpParticleEmission(logicalTrigger);
        return true;
    }

    private void UpdateSpeedPhasePresentation()
    {
        bool finishing = observedSpeedPhaseActive && !IsSpeedPhaseAnimationActive;
        ObserveSpeedPhaseWindow();
        if (finishing && CanPresentSpeedPhaseTransition && !isAttacking && !isLanding)
        {
            string restoredTrigger = currentAnim;
            if (restoredTrigger == "Walk" || restoredTrigger == "Jump" || restoredTrigger == "Still")
                ChangeAnimation(restoredTrigger);
        }
        if (speedPhaseTransition == SpeedPhaseTransition.None || anim == null ||
            RageTransformFreezeController.ShouldSkipGameplayFrame())
            return;

        AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(0);
        if (!state.IsName("Base Speed Start") || state.normalizedTime < 1f)
            return;

        speedPhaseTransition = SpeedPhaseTransition.None;
        string next = currentAnim;
        if (next != "Walk" && next != "Jump" && next != "Still")
            next = isGrounded ? "Walk" : GetAirborneAnimationTrigger();
        ChangeAnimation(next);
    }

    private void ResetSpeedPhasePresentation()
    {
        SetSpeedJumpColliderActive(false);
        HideSonicBoom();
        speedPhaseTransition = SpeedPhaseTransition.None;
        observedSpeedPhaseActive = false;
        speedStartRequired = false;
        speedStartWaitsForJump = false;
        speedAirBridgeActive = false;
        ResetSpeedAnimationTrigger();
        if (speedJumpParticleObject != null)
            speedJumpParticles.Apply(speedJumpParticleObject, false, false);
    }

    private string ResolveSpeedPhaseAnimationTrigger(string triggerName)
    {
        if (triggerName != "Jump" && triggerName != "Speed")
            return triggerName;

        return CanUseSpeedPhaseJumpAnimation && HasParam(anim, "Speed") ? "Speed" : "Jump";
    }

    private void SyncSpeedPhaseAirAnimation()
    {
        UpdateSpeedPhasePresentation();
        if (currentAnim == "Jump" && !isLanding)
            ChangeAnimation("Jump");
        UpdateSpeedAirAnimation();
    }

    private static bool IsSpeedAirState(AnimatorStateInfo state)
    {
        return state.IsName("Base Speed") || state.IsName("Base Speed Up") || state.IsName("Base Speed Down");
    }

    private void InitializeBodyColliders()
    {
        if (speedCollider != null && !speedCollider.transform.IsChildOf(transform))
            speedCollider = null;
        foreach (Collider2D candidate in GetComponents<Collider2D>())
        {
            if (candidate == speedCollider) continue;
            normalBodyCollider = candidate;
            break;
        }
        bodyCollider = normalBodyCollider;
        if (!UsesArcadeSystems || normalBodyCollider == null) return;

        Collider2D namedSpeedCollider = null;
        foreach (Collider2D candidate in GetComponentsInChildren<Collider2D>(true))
        {
            if (candidate == normalBodyCollider) continue;
            string name = candidate.name.Replace(" ", "").Replace("_", "").Replace("-", "");
            if (!string.Equals(name, "speedcollider", System.StringComparison.OrdinalIgnoreCase)) continue;
            candidate.enabled = false;
            namedSpeedCollider = candidate;
        }

        if (speedCollider == null) speedCollider = namedSpeedCollider;
        if (speedCollider == null) return;
        speedColliderObjectStartsInactive = !speedCollider.gameObject.activeSelf;
        speedCollider.gameObject.tag = gameObject.tag;
        speedCollider.isTrigger = normalBodyCollider.isTrigger;
        speedCollider.enabled = false;
    }

    internal static Player FindByBodyCollider(Collider2D collider)
    {
        if (collider == null) return null;
        Player player = collider.GetComponent<Player>() ?? collider.GetComponentInParent<Player>();
        if (player == null) return null;
        if (player.bodyCollider == null) return collider.gameObject == player.gameObject ? player : null;
        return player.bodyCollider == collider ? player : null;
    }

    private void SyncSpeedJumpCollider()
    {
        if (speedCollider == null) return;
        bool useSpeed = false;
        if (CanUseSpeedPhaseJumpAnimation && CanPresentSpeedPhaseTransition && anim != null &&
            anim.isActiveAndEnabled && anim.runtimeAnimatorController != null)
        {
            AnimatorStateInfo state = anim.IsInTransition(0)
                ? anim.GetNextAnimatorStateInfo(0) : anim.GetCurrentAnimatorStateInfo(0);
            useSpeed = state.IsName("Base Speed Start") || IsSpeedAirState(state);
        }
        SetSpeedJumpColliderActive(useSpeed);
    }

    private void SetSpeedJumpColliderActive(bool useSpeed)
    {
        if (speedCollider == null || normalBodyCollider == null || bodyCollider == null) return;
        Collider2D next = useSpeed ? speedCollider : normalBodyCollider;
        if (bodyCollider == next) return;

        if (useSpeed && speedColliderObjectStartsInactive) speedCollider.gameObject.SetActive(true);
        if (useSpeed && !speedCollider.gameObject.activeInHierarchy) return;
        bool wasEnabled = bodyCollider.enabled;
        bodyCollider.enabled = false;
        bodyCollider = next;
        bodyCollider.enabled = wasEnabled;
        if (!useSpeed && speedColliderObjectStartsInactive) speedCollider.gameObject.SetActive(false);
    }

    private void UpdateSpeedAirAnimation()
    {
        if (!CanUseSpeedPhaseJumpAnimation || !CanPresentSpeedPhaseTransition || currentAnim != "Jump" ||
            isGrounded || isAttacking || isLanding || speedPhaseTransition != SpeedPhaseTransition.None ||
            anim == null || rb == null)
        {
            speedAirBridgeActive = false;
            return;
        }
        if (Time.timeScale <= 0f || RageTransformFreezeController.ShouldSkipGameplayFrame())
            return;

        // Never interrupt the intro or a pending action with a directional speed pose.
        if (anim.IsInTransition(0))
            return;
        AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(0);
        if (!IsSpeedAirState(state))
            return;

        float velocityY = rb.linearVelocity.y;
        SpeedAirPose target = velocityY >= SpeedAirVelocityThreshold ? SpeedAirPose.Up :
            velocityY <= -SpeedAirVelocityThreshold ? SpeedAirPose.Down : SpeedAirPose.Level;
        SpeedAirPose current = state.IsName("Base Speed Up") ? SpeedAirPose.Up :
            state.IsName("Base Speed Down") ? SpeedAirPose.Down : SpeedAirPose.Level;

        if (speedAirBridgeActive)
        {
            // Re-evaluate velocity while waiting so a landing, apex or new jump cannot leave a stale request.
            if (target != speedAirBridgeTarget)
                speedAirBridgeActive = false;
            else if (Time.time < speedAirBridgeEndTime)
                return;
            else
                speedAirBridgeActive = false;
        }

        if (current == target)
            return;
        if (current != SpeedAirPose.Level && target != SpeedAirPose.Level)
        {
            speedAirBridgeActive = true;
            speedAirBridgeTarget = target;
            speedAirBridgeEndTime = Time.time + SpeedAirBridgeDuration;
            target = SpeedAirPose.Level;
        }

        string stateName = target == SpeedAirPose.Up ? "Base Speed Up" :
            target == SpeedAirPose.Down ? "Base Speed Down" : "Base Speed";
        if (!anim.HasState(0, Animator.StringToHash("Base Layer." + stateName)))
            return;

        ResetSpeedAnimationTrigger();
        // The clips share a timeline: carry the current loop position across instead of restarting frame 0.
        anim.Play(stateName, 0, Mathf.Repeat(state.normalizedTime, 1f));
    }

    private void ResetSpeedAnimationTrigger()
    {
        if (HasParam(anim, "Speed"))
            anim.ResetTrigger("Speed");
        if (HasParam(anim, "Speed Up"))
            anim.ResetTrigger("Speed Up");
        if (HasParam(anim, "Speed Down"))
            anim.ResetTrigger("Speed Down");
        if (HasParam(anim, "Speed Start"))
            anim.ResetTrigger("Speed Start");
    }

    private void ChangeAnimation(string triggerName)
    {
        // Keep Jump as the gameplay state so jump physics, particles and landing routines remain intact.
        if (triggerName == "Speed" || triggerName == "Speed Up" || triggerName == "Speed Down")
            triggerName = "Jump";
        if (isTransformLock && triggerName != "Die" && triggerName != "Transform")
            return;
        if (isDead && triggerName != "Die") return;

        if (isInHurtWindow && currentAnim == "Hurt" && !CanInterruptHurtWindow(triggerName))
            return;

        // The speed intro may consume this request and change currentAnim to Jump.
        // Release the previous attack while its Flyattack state is still available.
        ReleaseRangedFlyattackState(triggerName);

        if (HandleSpeedPhaseAnimationRequest(ref triggerName))
            return;

        if (currentAnim == triggerName && currentAnim != "Hurt" && IsAnimatorInLogicalState(triggerName))
            return;

        if (triggerName != "Walk")
            ResetWalkAnimationSpeedImmediate();

        string animatorTrigger = ResolveSpeedPhaseAnimationTrigger(triggerName);

        if (HasParam(anim, animatorTrigger))
        {
            if (animatorTrigger != "Attack")
                anim.ResetTrigger("Attack");
            if (animatorTrigger != "Flyattack")
                anim.ResetTrigger("Flyattack");

            anim.ResetTrigger("Die");
            anim.ResetTrigger("Jump");
            anim.ResetTrigger("Land");
            anim.ResetTrigger("Walk");
            anim.ResetTrigger("Still");
            anim.ResetTrigger("Hurt");
            ResetSpeedAnimationTrigger();

            anim.SetTrigger(animatorTrigger);
            currentAnim = triggerName;
        }

        UpdateJumpParticleEmission(triggerName);
    }

    private bool CanInterruptHurtWindow(string triggerName)
    {
        return triggerName == "Die" ||
               triggerName == "Jump" ||
               triggerName == "Attack" ||
               triggerName == "Flyattack";
    }

    private bool IsAnimatorInLogicalState(string logicalName)
    {
        if (anim == null) return false;

        AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);
        return logicalName switch
        {
            "Walk" => st.IsName("Base Walk"),
            "Speed" => IsSpeedAirState(st),
            "Jump" => ResolveSpeedPhaseAnimationTrigger("Jump") == "Speed" ? IsSpeedAirState(st) : st.IsName("Base Jump"),
            "Still" => st.IsName("Base Still"),
            "Attack" => st.IsName("Base Attack"),
            "Flyattack" => st.IsName("Base Flyattack"),
            "Land" => st.IsName("Base Land"),
            "Transform" => st.IsName("Base Transform"),
            "Die" => st.IsName("Base Die"),
            "Hurt" => st.IsName("Base Hurt"),
            _ => false,
        };
    }

    private bool IsAnimatorShowingLogicalState(string logicalName)
    {
        if (anim == null) return false;
        if (IsAnimatorStateLogical(anim.GetCurrentAnimatorStateInfo(0), logicalName))
            return true;

        return anim.IsInTransition(0) &&
               IsAnimatorStateLogical(anim.GetNextAnimatorStateInfo(0), logicalName);
    }

    private bool IsAnimatorStateLogical(AnimatorStateInfo st, string logicalName)
    {
        return logicalName switch
        {
            "Walk" => st.IsName("Base Walk"),
            "Speed" => IsSpeedAirState(st),
            "Jump" => st.IsName("Base Jump") || IsSpeedAirState(st),
            "Still" => st.IsName("Base Still"),
            "Attack" => st.IsName("Base Attack"),
            "Flyattack" => st.IsName("Base Flyattack"),
            "Land" => st.IsName("Base Land"),
            "Transform" => st.IsName("Base Transform"),
            "Die" => st.IsName("Base Die"),
            "Hurt" => st.IsName("Base Hurt"),
            _ => false,
        };
    }

    private void ForceAnimationState(string stateName, string logicalName)
    {
        if (anim == null) return;

        if (logicalName == "Speed") logicalName = "Jump";
        ReleaseRangedFlyattackState(logicalName);
        if (HandleSpeedPhaseAnimationRequest(ref logicalName))
            return;

        if (logicalName == "Jump" || logicalName == "Speed")
        {
            logicalName = "Jump";
            stateName = ResolveSpeedPhaseAnimationTrigger(logicalName) == "Speed" ? "Base Speed" : "Base Jump";
        }

        if (logicalName != "Walk")
            ResetWalkAnimationSpeedImmediate();

        anim.ResetTrigger("Jump");
        anim.ResetTrigger("Attack");
        anim.ResetTrigger("Flyattack");
        anim.ResetTrigger("Land");
        anim.ResetTrigger("Walk");
        anim.ResetTrigger("Still");
        anim.ResetTrigger("Hurt");
        ResetSpeedAnimationTrigger();

        anim.Play(stateName, 0, 0f);
        currentAnim = logicalName;
        UpdateJumpParticleEmission(logicalName);
    }

    private bool IsGroundAttackAnimationPlaying()
    {
        return isGrounded &&
               (currentAnim == "Attack" || IsAnimatorShowingLogicalState("Attack"));
    }

    private bool IsP1RageOnFloor => isRageMode && CharacterType == T1 && lastGroundTag == "floor";

    private bool IsFlyattackStateActive()
    {
        return currentAnim == "Flyattack" || IsAnimatorShowingLogicalState("Flyattack");
    }

    private IEnumerator WaitForGroundAttackAnimationToFinish()
    {
        if (anim == null)
            yield break;

        bool sawAttackState = false;

        while (!isDead)
        {
            if (IsAnimatorShowingLogicalState("Attack"))
                sawAttackState = true;
            else if (sawAttackState)
                yield break;

            AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);
            if (st.IsName("Base Attack") && !anim.IsInTransition(0) && st.normalizedTime >= 0.98f)
                yield break;

            yield return null;
        }
    }

    private IEnumerator WaitForAnimationStateToFinish(string logicalName, string stateName)
    {
        if (anim == null)
            yield break;

        bool sawState = false;

        while (!isDead)
        {
            if (IsAnimatorShowingLogicalState(logicalName))
                sawState = true;
            else if (sawState)
                yield break;

            AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);
            if (st.IsName(stateName) && !anim.IsInTransition(0) && st.normalizedTime >= 0.98f)
                yield break;

            yield return null;
        }
    }

    private bool RefreshGroundSurfaceFromProbe()
    {
        if (!TryGetGroundSurface(out var groundCol, out var groundTag, out _))
            return false;

        isGrounded = true;
        lastGroundCol = groundCol;
        lastGroundTag = !string.IsNullOrEmpty(groundTag)
            ? groundTag
            : groundCol != null ? groundCol.tag : null;
        lastGroundedTime = Time.time;
        return true;
    }

    private IEnumerator TransitionToWalkAfterLand(int playerType)
    {
        if (isTransformLock || currentAnim == "Transform")
            yield break;

        bool foundGround = RefreshGroundSurfaceFromProbe();

        isAttacking = false;
        attackStateStartTime = -999f;
        hasLanded = false;

        if (isDead)
            yield break;

        if (!foundGround)
        {
            isGrounded = false;
            ForceAnimationState("Base Jump", "Jump");
            yield break;
        }

        isGrounded = true;
        lastStompTime = Time.time;

        ForceAnimationState("Base Walk", "Walk");
    }

    private IEnumerator ResolveGroundAttackEndTransition(int playerType)
    {
        if (isTransformLock || currentAnim == "Transform")
            yield break;

        bool foundGround = RefreshGroundSurfaceFromProbe();

        isAttacking = false;
        attackStateStartTime = -999f;

        if (isDead)
            yield break;

        if (playerType == T1 || playerType == T5)
        {
            // P1/P5 지상 공격은 접지 probe가 흔들려도 Attack 다음에 반드시 Land를 거치게 한다.
            isGrounded = true;
            isLanding = true;
            hasLanded = false;

            if (playerType == T1)
                yield return P1_Land(spawnLandingSmoke: false);
            else
                yield return P5_Land(spawnLandingSmoke: !isRageMode, shakeOnFloor: false);

            isLanding = false;
            yield break;
        }

        if (!foundGround)
            yield break;

        ForceAnimationState("Base Walk", "Walk");
    }

    private void StartGroundedAttackRoutine(IEnumerator routine)
    {
        if (activeGroundAttackRoutine != null)
        {
            StopGroundedAttackRoutine();
            EndP3AttackPhysicsLock();
            isAttacking = false;
            attackStateStartTime = -999f;
        }

        activeGroundAttackRoutine = StartCoroutine(RunGroundedAttackRoutine(routine));
    }

    private IEnumerator RunGroundedAttackRoutine(IEnumerator routine)
    {
        yield return routine;
        activeGroundAttackRoutine = null;
    }

    private void StopGroundedAttackRoutine()
    {
        p1RageFloorAttackQueued = false;
        if (activeGroundAttackRoutine == null)
            return;

        StopCoroutine(activeGroundAttackRoutine);
        activeGroundAttackRoutine = null;
    }

    private void StartLandingRoutine(IEnumerator routine)
    {
        StopLandingRoutine();
        activeLandingRoutine = StartCoroutine(RunLandingRoutine(routine));
    }

    private IEnumerator RunLandingRoutine(IEnumerator routine)
    {
        yield return routine;
        activeLandingRoutine = null;
    }

    private void StopLandingRoutine()
    {
        if (activeLandingRoutine == null)
            return;

        StopCoroutine(activeLandingRoutine);
        activeLandingRoutine = null;
    }

    private void UpdateJumpParticleEmission(string triggerName)
    {
        bool normalP3Attack = HasCharacterContext &&
                              CharacterType == T3 &&
                              !isRageMode &&
                              (triggerName == "Attack" || triggerName == "Flyattack");
        bool emitting = !normalP3Attack && (triggerName == "Jump" || triggerName == "Flyattack");

        bool useSpeedParticles = triggerName == "Jump" && CanUseSpeedPhaseJumpAnimation && speedJumpParticleObject != null;
        normalJumpParticles.Apply(normalJumpParticleObject, !isRageMode && !useSpeedParticles, emitting);
        rageJumpParticles.Apply(rageJumpParticleObject, isRageMode, emitting);
        speedJumpParticles.Apply(speedJumpParticleObject, useSpeedParticles, emitting);
    }

    private sealed class JumpParticleState
    {
        private GameObject root;
        private ParticleSystem[] particles;
        private bool selected;

        public void Apply(GameObject particleObject, bool active, bool emitting)
        {
            if (root != particleObject)
            {
                root = particleObject;
                particles = root != null ? root.GetComponentsInChildren<ParticleSystem>(true) : null;
            }
            if (root == null)
                return;

            selected = active;
            bool enableEmission = active && emitting;
            foreach (ParticleSystem particle in particles)
            {
                if (particle == null) continue;
                var emission = particle.emission;
                if (emission.enabled != enableEmission)
                    emission.enabled = enableEmission;
                if (!enableEmission && !particle.isStopped)
                    particle.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            if (active && !root.activeSelf)
                root.SetActive(true);

            DeactivateIfFinished();

            if (!enableEmission) return;
            foreach (ParticleSystem particle in particles)
            {
                // StopEmitting keeps isPlaying true while old particles are still alive.
                if (particle != null && particle.gameObject.activeInHierarchy && !particle.isEmitting)
                    particle.Play(false);
            }
        }

        public void DeactivateIfFinished()
        {
            if (selected || root == null || !root.activeSelf)
                return;

            // Keep the old system visible until its last particles have finished.
            foreach (ParticleSystem particle in particles)
                if (particle != null && particle.IsAlive(false))
                    return;

            root.SetActive(false);
        }
    }

    private void UpdateWalkAnimationSpeed()
    {
        if (anim == null) return;

        if (currentAnim != "Walk" || isDead)
        {
            ResetWalkAnimationSpeedImmediate();
            return;
        }

        float mult = 1f;
        if (UsesArcadeSystems && GameData.Instance != null)
            mult = GameData.Instance.GetStageSpeedMult();

        if (useAbsoluteWalkSpeedMultiplier)
            mult = Mathf.Abs(mult);

        float targetSpeed = baseWalkAnimSpeed * mult;

        if (walkAnimSpeedSmooth > 0f)
            currentWalkAnimSpeed = Mathf.Lerp(currentWalkAnimSpeed, targetSpeed, 1f - Mathf.Exp(-walkAnimSpeedSmooth * Time.deltaTime));
        else
            currentWalkAnimSpeed = targetSpeed;

        anim.speed = currentWalkAnimSpeed;
    }

    private void ResetWalkAnimationSpeedImmediate()
    {
        if (anim == null) return;
        if (Mathf.Approximately(currentWalkAnimSpeed, baseWalkAnimSpeed) && Mathf.Approximately(anim.speed, baseWalkAnimSpeed))
            return;

        currentWalkAnimSpeed = baseWalkAnimSpeed;
        anim.speed = baseWalkAnimSpeed;
    }

    private bool HasParam(Animator a, string name,
        AnimatorControllerParameterType t = AnimatorControllerParameterType.Trigger)
    {
        if (a == null || a.runtimeAnimatorController == null) return false;
        if (parameterCacheAnimator != a || parameterCacheController != a.runtimeAnimatorController)
        {
            parameterCacheAnimator = a;
            parameterCacheController = a.runtimeAnimatorController;
            animatorParameters.Clear();
            foreach (var parameter in a.parameters)
                animatorParameters[parameter.nameHash] = parameter.type;
        }
        return animatorParameters.TryGetValue(Animator.StringToHash(name), out var type) && type == t;
    }

    private bool IsRangedPlayerType()
    {
        if (!HasCharacterContext)
            return false;

        int t = CharacterType;
        return t == T2 || t == T4;
    }

    private bool IsRageRangedPlayerType()
    {
        return isRageMode && IsRangedPlayerType();
    }

    private bool IsRageTimedAttackPlayerType()
    {
        if (!isRageMode || !HasCharacterContext)
            return false;

        int t = CharacterType;
        return t == T2 || t == T3 || t == T4;
    }

    private bool IsGroundedForRangedAttackNow()
    {
        bool risingFromJump = rb != null &&
                              Time.time - lastJumpTime < 0.08f &&
                              rb.linearVelocity.y > 0.05f;
        if (risingFromJump)
            return false;

        if (isGrounded)
            return true;

        if (!TryGetGroundSurface(out var groundCol, out var groundTag, out _))
            return false;

        isGrounded = true;
        jumpedThisAirborne = false;
        lastGroundedTime = Time.time;
        if (groundCol != null)
        {
            lastGroundCol = groundCol;
            lastGroundTag = !string.IsNullOrEmpty(groundTag) ? groundTag : groundCol.tag;
        }

        return true;
    }

    private bool ShouldUseRageRangedGroundAttack()
    {
        return isGrounded ||
               currentAnim == "Attack" ||
               IsAnimatorShowingLogicalState("Attack") ||
               IsGroundedForRangedAttackNow();
    }

    private void PlayRageRangedAttackAnimation(bool groundedAttack)
    {
        StopRangedFlyattackLatch();

        if (rageRangedGroundAttackRoutine != null)
            StopCoroutine(rageRangedGroundAttackRoutine);

        isAttacking = true;
        attackStateStartTime = Time.time;
        UpdateP3AttackHazardIgnoreWindow(rageRangedAttackAnimDuration);

        if (groundedAttack)
            ForceAnimationState("Base Attack", "Attack");
        else
            ForceAnimationState("Base Flyattack", "Flyattack");

        rageRangedGroundAttackRoutine = StartCoroutine(FinishRageRangedAttackAnimation());
    }

    private void StopRageRangedGroundAttackTimer()
    {
        if (rageRangedGroundAttackRoutine == null)
            return;

        StopCoroutine(rageRangedGroundAttackRoutine);
        rageRangedGroundAttackRoutine = null;
    }

    private IEnumerator FinishRageRangedAttackAnimation()
    {
        yield return new WaitForSeconds(rageRangedAttackAnimDuration);
        rageRangedGroundAttackRoutine = null;

        if (isDead || !IsRageTimedAttackPlayerType())
            yield break;

        isAttacking = false;
        attackStateStartTime = -999f;

        if (IsGroundedForRangedAttackNow())
            ChangeAnimation("Walk");
        else
            ChangeAnimation("Jump");
    }

    private void ResolveRageRangedGroundedFlyattack()
    {
        if (!IsRageRangedPlayerType() || !IsGroundedForRangedAttackNow())
            return;

        bool showingFlyattack = currentAnim == "Flyattack" || IsAnimatorShowingLogicalState("Flyattack");
        if (!showingFlyattack)
            return;

        StopRangedFlyattackLatch();

        if (isAttacking || ReadKey(KeyCode.DownArrow))
        {
            PlayRageRangedAttackAnimation(true);
            return;
        }

        StopRageRangedGroundAttackTimer();
        isAttacking = false;
        attackStateStartTime = -999f;
        ForceAnimationState("Base Walk", "Walk");
    }

    private void BeginRangedFlyattackLatch()
    {
        if (!IsRangedPlayerType())
            return;

        if (rangedFlyattackLatchRoutine != null)
            return;

        rangedFlyattackLatchRoutine = StartCoroutine(HoldRangedFlyattack());
    }

    private void StopRangedFlyattackLatch()
    {
        if (rangedFlyattackLatchRoutine == null)
            return;

        StopCoroutine(rangedFlyattackLatchRoutine);
        rangedFlyattackLatchRoutine = null;
    }

    private void ReleaseRangedFlyattackState(string nextTriggerName)
    {
        if (nextTriggerName == "Flyattack")
            return;

        bool leavingRangedFlyattack =
            IsRangedPlayerType() &&
            isAttacking &&
            currentAnim == "Flyattack";

        StopRangedFlyattackLatch();

        if (!leavingRangedFlyattack)
            return;

        if (nextTriggerName == "Attack")
            return;

        isAttacking = false;
        attackStateStartTime = -999f;
    }

    private IEnumerator HoldRangedFlyattack()
    {
        float airborneFlyattackStartTime = Time.time;

        while (!isDead && isAttacking && !isGrounded && currentAnim == "Flyattack" && IsRangedPlayerType())
        {
            if (Time.time - airborneFlyattackStartTime >= rangedFlyattackDuration)
            {
                isAttacking = false;
                attackStateStartTime = -999f;
                ChangeAnimation(GetAirborneAnimationTrigger());
                rangedFlyattackLatchRoutine = null;
                yield break;
            }

            yield return null;
        }

        rangedFlyattackLatchRoutine = null;

        if (isDead || !isAttacking || !IsRangedPlayerType())
            yield break;

        if (!isGrounded || currentAnim != "Attack")
            yield break;

        yield return new WaitForSeconds(fireRecovery);

        if (!isDead && isAttacking && isGrounded && currentAnim == "Attack" && IsRangedPlayerType())
        {
            isAttacking = false;
            attackStateStartTime = -999f;
            ChangeAnimation("Walk");
        }
    }

    private void HandleMovement()
    {
        if (isTransformLock) return;
        if (justRecoveredFromRage) return;
        if (isDead) return;
        if (CharacterType == T3 && isAttacking) return;

        // Keep physics Y intact. Writing the rendered Transform every Update
        // teleports the body and invalidates Rigidbody interpolation each frame.
        if (UsesArcadeSystems && !Mathf.Approximately(rb.position.x, gameplayX))
            rb.position = new Vector2(gameplayX, rb.position.y);

        if (!isGrounded)
        {
            if (!isAttacking && !isLanding && currentAnim != "Hurt" && currentAnim != "Land")
                ChangeAnimation(GetAirborneAnimationTrigger());
            return;
        }

        if (IsGroundAttackAnimationPlaying())
            return;

        if (isAttacking)
            return;

        if (isGrounded && !isAttacking && !isLanding)
        {
            ChangeAnimation("Walk");
        }

        if (!isGrounded) return;
        if (isLanding) return;
        if (currentAnim == "Hurt") return;
        if (currentAnim == "Land") return;

        // T2/T4는 공격 중에는 Walk로 덮어쓰지 않음
        if (CharacterType == T2 || CharacterType == T4)
        {
            if (isAttacking || currentAnim == "Attack" || currentAnim == "Flyattack")
                return;

            ChangeAnimation("Walk");
            return;
        }

        // T3는 기존처럼 착지 후 바로 Walk 복귀 유지
        if (CharacterType == T3)
        {
            ChangeAnimation("Walk");
            return;
        }

        // 🎯 나머지 플레이어는 착지 직후 0.1초 슬라이드 보호
        //if (Time.time - lastGroundedTime < 0.01f) return;

        if (currentAnim == "Jump") return;
        if (currentAnim == "Attack") return;
        if (currentAnim == "Flyattack") return;
        if (currentAnim == "Land") return;
        ChangeAnimation("Walk");
    }

    private void ResolvePostRageAnimationRecovery()
    {
        if (!justRecoveredFromRage || anim == null) return;
        ApplyLocomotionAnimation();

        justRecoveredFromRage = false;
    }

    private void ApplyLocomotionAnimation()
    {
        if (anim == null) return;

        if (isLanding)
            return;

        if (isAttacking)
        {
            if (!isGrounded)
            {
                if (currentAnim == "Flyattack" || IsAnimatorShowingLogicalState("Flyattack"))
                    ForceAnimationState("Base Flyattack", "Flyattack");
                else
                    ForceAnimationState("Base Jump", "Jump");
                return;
            }

            if (currentAnim == "Attack" || IsAnimatorShowingLogicalState("Attack"))
            {
                ForceAnimationState("Base Attack", "Attack");
                return;
            }

            return;
        }

        if (TryGetGroundSurface(out var groundCol, out var groundTag, out var touchingFloorAndPlatform) &&
            touchingFloorAndPlatform)
        {
            isGrounded = true;
            lastGroundCol = groundCol;
            lastGroundTag = groundTag;
            ForceAnimationState("Base Walk", "Walk");
            return;
        }

        if (!isGrounded)
        {
            string airborneTrigger = GetAirborneAnimationTrigger();
            if (airborneTrigger == "Still")
                ForceAnimationState("Base Still", "Still");
            else
                ForceAnimationState("Base Jump", "Jump");
            return;
        }

        ForceAnimationState("Base Walk", "Walk");
    }

    private bool CanProcessAirJumpWhileAttackHeld(int playerType)
    {
        if (isGrounded || !ReadKey(KeyCode.DownArrow))
            return true;

        // Airborne input cases that should still allow jump:
        // 1) attack held -> jump pressed
        // 2) rapid attack taps overlap the jump frame
        // 3) attack + jump are pressed on the same frame
        // 4) a previous ranged flyattack is still latched when jump is held
        return playerType == T2 || playerType == T4 || (playerType == T3 && isRageMode);
    }

    // ---------- 점프 ----------
    private void HandleJump()
    {
        if (isTransformLock)
        {
            attackQueued = false;

            if (ReadKey(KeyCode.Space))
                blockJumpUntilReleaseAfterTransform = true;
            else if (ReadKeyUp(KeyCode.Space))
                blockJumpUntilReleaseAfterTransform = false;

            return;
        }

        if (blockJumpUntilReleaseAfterTransform)
        {
            rb.gravityScale = cachedGravity;
            attackQueued = false;

            if (!ReadKey(KeyCode.Space))
                blockJumpUntilReleaseAfterTransform = false;

            return;
        }

        // Space controls machine-gun aim too, so consume a held aim input first.
        if (blockJumpUntilReleaseAfterMachineGunTransfer)
        {
            rb.gravityScale = cachedGravity;
            attackQueued = false;

            if (!ReadKey(KeyCode.Space))
                blockJumpUntilReleaseAfterMachineGunTransfer = false;

            return;
        }

        if (Time.time < jumpObstacleJumpLockUntil && ReadKey(KeyCode.Space))
        {
            rb.gravityScale = cachedGravity;
            return;
        }

        int t = CharacterType;

        if (!CanProcessAirJumpWhileAttackHeld(t))
            return;

        if (ReadKey(KeyCode.Space))
        {
            justRecoveredFromRage = false;
            bool overridingJumpObstacleStomp =
                resumeStompAttackAfterJumpObstacle &&
                isAttacking &&
                !isGrounded &&
                !isLanding &&
                Time.time >= jumpObstacleJumpLockUntil;

            if (overridingJumpObstacleStomp)
            {
                // JumpObstacle rebound after a stomp should let jump input take over.
                resumeStompAttackAfterJumpObstacle = false;
                isAttacking = false;
                hasLanded = false;
                attackStateStartTime = -999f;
            }

            // Player3 노멀 공격 중에는 Space 유지로 점프가 다시 걸리지 않게 막는다.
            // Rage 상태에서는 P2/P4처럼 공격 중 점프를 허용한다.
            if (t == T3 && isAttacking && !isRageMode)
                return;

            if (isAttacking && !isLanding)
            {
                // Player2,4 + Player3(Rage)는 공격 중에도 점프 허용
                if (t != T2 && t != T4 && !(isRageMode && t == T3))
                    return;
            }

            bool preserveAirAttackAnimation =
                !isGrounded &&
                isAttacking &&
                // A previous ranged attack must not keep its pose when only jump is held.
                (((t == T2 || t == T4) && ReadKey(KeyCode.DownArrow)) || (isRageMode && t == T3)) &&
                (currentAnim == "Flyattack" || IsAnimatorShowingLogicalState("Flyattack"));

            if (!isTransformLock && currentAnim != "Jump" && !preserveAirAttackAnimation)
                ChangeAnimation("Jump");

            rb.gravityScale = 0.5f;
            int x = CharacterType;

            float js = jumpSpeed;
            if (isRageMode && (x == T1 || x == T5))
                js *= 1.2f;

            rb.linearVelocity = new Vector2(rb.linearVelocity.x, js);

            isGrounded = false;
            lastJumpTime = Time.time;
            jumpedThisAirborne = true;
        }
        else
        {
            rb.gravityScale = cachedGravity;

            if (Time.time < jumpObstacleJumpLockUntil)
            {
                attackQueued = false;
                return;
            }

            // 스페이스 키를 뗄 때 예약 공격 실행
            if (ReadKeyUp(KeyCode.Space) && attackQueued)
            {
                if (Time.time - attackQueuedTime <= attackQueueWindow)
                {
                    attackQueued = false;

                    // ✅ 1️⃣ 분노 모드 공격을 최우선으로 실행
                    if (isRageMode)
                    {
                        switch (t)
                        {
                            case T2: StartCoroutine(P2_RageAttack()); return;
                            case T3: StartCoroutine(P3_RageAttack()); return; // 🔹 스톰프 대신 제자리 공격
                            case T4: StartCoroutine(P4_RageAttack()); return;
                        }
                    }

                    // ✅ 2️⃣ 일반 공격 (P2/P4는 원거리, 나머지는 공중 공격)
                    if (t == T2) { StartCoroutine(P2_FireRanged()); return; }
                    if (t == T4) { StartCoroutine(P4_FireLightning()); return; }

                    // ✅ 3️⃣ 나머지 (1,3,5): 공중 스톰프
                    if (!isGrounded)
                    {
                        switch (t)
                        {
                            case T1: StartCoroutine(P1_AirStomp()); break;
                            case T3: StartCoroutine(P3_AirStomp()); break;
                            case T5: StartCoroutine(P5_AirStomp()); break;
                        }
                    }
                }
                else attackQueued = false;
            }
        }
    }

    public void ApplyJumpObstacleBoost(float yVelocity, float jumpInputLockSeconds)
    {
        if (rb == null || isDead)
            return;

        bool shouldResumeAttack =
            isAttacking &&
            HasCharacterContext &&
            (CharacterType == T1 || CharacterType == T5);

        rb.gravityScale = cachedGravity;
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, yVelocity);

        isGrounded = false;
        jumpedThisAirborne = true;
        lastJumpTime = Time.time;
        lastGroundCol = null;
        lastGroundTag = null;

        jumpObstacleJumpLockUntil = Time.time + Mathf.Max(0f, jumpInputLockSeconds);
        resumeStompAttackAfterJumpObstacle = shouldResumeAttack;

        if (!isTransformLock && currentAnim != "Jump")
            ChangeAnimation("Jump");
    }

    private void ResumeJumpObstacleStompAttackIfNeeded()
    {
        if (!resumeStompAttackAfterJumpObstacle)
            return;

        if (isDead || rb == null || !HasCharacterContext)
        {
            resumeStompAttackAfterJumpObstacle = false;
            return;
        }

        int t = CharacterType;
        if (t != T1 && t != T5)
        {
            resumeStompAttackAfterJumpObstacle = false;
            return;
        }

        if (!isAttacking || isGrounded || isLanding || hasLanded)
        {
            resumeStompAttackAfterJumpObstacle = false;
            return;
        }

        if (currentAnim != "Jump")
            return;

        if (rb.linearVelocity.y > 0.05f)
            return;

        resumeStompAttackAfterJumpObstacle = false;
        ChangeAnimation("Flyattack");
    }

    // ===================== Player2: 공 발사(45°, 속도 20) =====================
    private IEnumerator P2_FireRanged()
    {
        isAttacking = true;
        bool airborneAttack = !isGrounded;

        // 애니: 지상=Attack, 공중=Flyattack
        if (airborneAttack)
            ChangeAnimation("Flyattack");
        else
            ForceAnimationState("Base Attack", "Attack");

        // 진행 방향 기준 45° 하향
        float dirX = (sr != null && sr.flipX) ? -1f : +1f;
        Vector2 shootDir = Quaternion.Euler(0, 0, -angle45Deg) * new Vector2(dirX, 0f);
        shootDir.Normalize();

        if (projectilePrefab && p2Muzzle)
        {
            bool fromPool;
            var proj = SpawnWithPool(projectilePrefab.gameObject, projectilePoolTag, p2Muzzle.position, Quaternion.identity, out fromPool, 10)
                ?.GetComponent<ProjectileBall>();
            if (proj != null)
            {
                proj.ConfigurePooling(fromPool, projectilePoolTag);
                proj.SetSpawnSeparateHitbox(false);
                proj.damage = 1;
                proj.smokePrefab = smokeEffectPrefab; // 바닥 충돌 시 스모크
                proj.ConfigureSmokePooling(p2ProjectileSmokePoolTag);
                proj.SetOwner(this);
                proj.ConfigureFloorImpactShake(!isRageMode);
                proj.Fire(p2Muzzle.position, shootDir, projectileSpeed); // 20
            }
        }

        if (airborneAttack)
        {
            BeginRangedFlyattackLatch();
            yield break;
        }

        yield return new WaitForSeconds(fireRecovery);
        yield return StartCoroutine(WaitForGroundAttackAnimationToFinish());
        yield return StartCoroutine(ResolveGroundAttackEndTransition(T2));
    }


    // ===================== Player4: 번개(정지 + 45° 회전) + 더미공(45° 빠르게) =====================
    private IEnumerator P4_FireLightning()
    {
        isAttacking = true;
        bool airborneAttack = !isGrounded;
        if (airborneAttack)
            ChangeAnimation("Flyattack");
        else
            ForceAnimationState("Base Attack", "Attack");

        bool left = (sr != null && sr.flipX);
        Vector2 down45 = Aim45(left, down: true); // 보이는 각도 45°(아래 대각선)

        // 1) 번개: "그 자리"에 생성 + 각도만 45° 로테이션
        if (lightningPrefab && p4Emitter)
        {
            bool fromPool;
            var zig = SpawnWithPool(lightningPrefab.gameObject, lightningPoolTag, p4Emitter.position, Quaternion.identity, out fromPool, 8)
                ?.GetComponent<ZigzagLightning>();
            if (zig != null)
            {
                zig.ConfigurePooling(fromPool, lightningPoolTag);
                zig.SetOwner(this);
                zig.damage = stats.attack;
                zig.PlayAttackAnimation(nextP4NormalAnimationIsSecond);
                nextP4NormalAnimationIsSecond = !nextP4NormalAnimationIsSecond;
                zig.SetOrientation(down45);   // ← 각도만 설정, 이동 없음
            }
        }

        // 2) 바닥 스모크용 더미공: 45°로 "빠르게" 날아감
        if (dummySmokeBallPrefab && p4Emitter)
        {
            bool fromPool;
            var dummy = SpawnWithPool(dummySmokeBallPrefab.gameObject, dummyProjectilePoolTag, p4Emitter.position, Quaternion.identity, out fromPool, 10)
                ?.GetComponent<ProjectileBall>();
            if (dummy != null)
            {
                dummy.ConfigurePooling(fromPool, dummyProjectilePoolTag);
                dummy.SetSpawnSeparateHitbox(false);
                dummy.damage = 0; // 데미지 없음(스모크용)
                // P4 노멀 공격 바닥 스모크는 전용 스모크를 우선 사용
                GameObject p4Smoke = smokeEffectPrefabP4 ? smokeEffectPrefabP4 : smokeEffectPrefab;
                string p4SmokeTag = smokeEffectPrefabP4 ? smokeP4PoolTag : smokePoolTag;
                dummy.smokePrefab = p4Smoke;
                dummy.ConfigureSmokePooling(p4SmokeTag);
                dummy.SetOwner(this);
                dummy.ConfigureFloorImpactShake(!isRageMode);
                dummy.Fire(p4Emitter.position, down45, dummyProjectileSpeed); // ← 더 빠르게(예: 28~32)
            }
        }

        if (airborneAttack)
        {
            BeginRangedFlyattackLatch();
            yield break;
        }

        yield return new WaitForSeconds(fireRecovery);
        yield return StartCoroutine(WaitForGroundAttackAnimationToFinish());
        yield return StartCoroutine(ResolveGroundAttackEndTransition(T4));
    }

    // 클래스 내부 아무 곳(예: 다른 메서드들 위/아래)에 추가
    private Vector2 Aim45(bool left, bool down)
    {
        const float s = 0.70710678f; // √0.5
        float x = left ? -s : s;
        float y = down ? -s : s;
        return new Vector2(x, y);
    }

    private IEnumerator P1_GroundAttack()
    {
        if (!isGrounded) yield break;

        do
        {
            p1RageFloorAttackQueued = false;
            BeginItemBossAttack();
            isAttacking = true;
            isLanding = false;
            hasLanded = false;
            attackStateStartTime = Time.time;
            ForceAnimationState("Base Attack", "Attack");
            TriggerNormalFloorAttackShake();

            var smoke = SpawnSmokeEffect();
            if (!isRageMode || smoke == null || !smoke.TryGetComponent<Hitbox>(out _))
            {
                var hb = SpawnMeleeHitbox(hitboxPrefabP1, hitboxP1PoolTag, p1RageHitboxPrefab, p1RageHitboxPoolTag);
                if (hb != null)
                {
                    hb.transform.parent = transform;
                    var hbComp = hb.GetComponent<Hitbox>();
                    if (hbComp) hbComp.damage = isRageMode ? 1 : stats.attack;
                    StartCoroutine(ActivateAndDestroyCollider(hb, 0f, Mathf.Max(0.05f, fireRecovery)));
                }
            }

            if (!IsP1RageOnFloor)
                yield return new WaitForSeconds(fireRecovery);

            yield return WaitForGroundAttackAnimationToFinish();
            yield return ResolveGroundAttackEndTransition(T1);
        }
        while (p1RageFloorAttackQueued && IsP1RageOnFloor && isGrounded && !isDead && !isTransformLock);

        p1RageFloorAttackQueued = false;
    }

    private IEnumerator P5_GroundAttack()
    {
        if (!isGrounded) yield break;

        BeginItemBossAttack();
        isAttacking = true;
        isLanding = false;
        hasLanded = false;
        attackStateStartTime = Time.time;
        ForceAnimationState("Base Attack", "Attack");
        TriggerNormalFloorAttackShake();

        if (isRageMode)
        {
            SpawnSmokeEffect();
        }
        else
        {
            var hb = SpawnHitboxFromPool(hitboxPrefabP5, hitboxP5PoolTag, transform.position);
            if (hb != null)
            {
                hb.transform.parent = transform;
                var hbComp = hb.GetComponent<Hitbox>();
                if (hbComp) hbComp.damage = stats.attack;
                StartCoroutine(ActivateAndDestroyCollider(hb, 0f, Mathf.Max(0.05f, fireRecovery)));
            }
        }

        yield return WaitForGroundAttackAnimationToFinish();
        yield return ResolveGroundAttackEndTransition(T5);
    }

    private void HandleAttackInput()
    {
        if (!ReadKeyDown(KeyCode.DownArrow)) return;
        int t = CharacterType;
        if (isRageMode && (t == T2 || t == T3 || t == T4))
            CameraShakeManager.ShakePlayerAttack(t, rage: true);

        if (isTransformLock)
            return;

        if (Time.time < jumpObstacleJumpLockUntil)
            return;

        // 1) Rage 우선 처리
        if (isRageMode)
        {
            switch (t)
            {
                case T2:
                    if (currentAnim == "Flyattack")
                        ResolveRageRangedGroundedFlyattack();
                    StartCoroutine(P2_RageAttack());
                    return;
                case T3:
                    StartCoroutine(P3_RageAttack());
                    return;
                case T4:
                    if (currentAnim == "Flyattack")
                        ResolveRageRangedGroundedFlyattack();
                    StartCoroutine(P4_RageAttack());
                    return;
            }
        }

        // 2) P2/P3/P4는 Space 눌러도 상관없이 즉시 공격 (중요)
        if (t == T2)
        {
            if (isGrounded) StartGroundedAttackRoutine(P2_FireRanged());
            else StartCoroutine(P2_FireRanged());
            return;
        }
        if (t == T3)
        {
            if (isGrounded)
            {
                StartGroundedAttackRoutine(P3_AirStomp(false));
                return;
            }

            if (isAttacking)
            {
                p3NormalAttackQueued = true;
                return;
            }
            bool chainedAttack = !isGrounded && Time.time - p3LastAttackEndTime <= p3ChainAttackWindow;
            StartCoroutine(P3_AirStomp(chainedAttack));
            return;
        }
        if (t == T4)
        {
            if (isGrounded) StartGroundedAttackRoutine(P4_FireLightning());
            else StartCoroutine(P4_FireLightning());
            return;
        }

        if (t == T1)
        {
            if (isGrounded)
            {
                if (IsP1RageOnFloor && activeGroundAttackRoutine != null)
                {
                    p1RageFloorAttackQueued = true;
                    return;
                }

                StopLandingRoutine();
                isLanding = false;
                hasLanded = false;
                StartGroundedAttackRoutine(P1_GroundAttack());
            }
            else StartCoroutine(P1_AirStomp());
            return;
        }

        if (t == T5)
        {
            if (isGrounded)
            {
                StopLandingRoutine();
                isLanding = false;
                hasLanded = false;
                StartGroundedAttackRoutine(P5_GroundAttack());
            }
            else StartCoroutine(P5_AirStomp());
        }
    }



    // ---------- Player1 전용: 공중 스톰프 ----------
    private IEnumerator P1_AirStomp()
    {
        if (isGrounded) yield break;
        BeginItemBossAttack();
        StopGroundedAttackRoutine();
        StopLandingRoutine();
        isLanding = false;
        hasLanded = false;
        isAttacking = true;
        attackStateStartTime = Time.time;
        flyattackProtectedUntil = Time.time + stompFlyattackProtectDuration;

        rb.gravityScale = cachedGravity;
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, stompSpeed);
        OnStompStarted();
        ChangeAnimation("Flyattack");

        yield return null; // 착지 시 HandleLandSequencing에서 처리
    }

    // ---------- Player5 전용: 공중 스톰프(하강), 착지 후 Attack 유지 -> Land 지연 ----------
    private IEnumerator P5_AirStomp()
    {
        if (isGrounded) yield break;
        BeginItemBossAttack();
        StopGroundedAttackRoutine();
        StopLandingRoutine();
        isLanding = false;
        hasLanded = false;
        isAttacking = true;
        attackStateStartTime = Time.time;
        flyattackProtectedUntil = Time.time + stompFlyattackProtectDuration;

        rb.gravityScale = cachedGravity;
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, stompSpeed*1.5f);
        OnStompStarted();
        ChangeAnimation("Flyattack");

        yield return null; // 착지 시 HandleLandSequencing에서 P5_DelayedLand 호출
    }


    // ---------- 착지 처리: P1 & P5(지연 Land) ----------
    private void HandleLandSequencing()
    {
        if (!isAttacking || !isGrounded || hasLanded || isLanding) return;  // isLanding 추가
        if (!HasCharacterContext) return;
        if (!IsFlyattackStateActive()) return;
        if (IsStompFlyattackProtected()) return;

        hasLanded = true;
        isLanding = true;   // 추가

        switch (CharacterType)
        {
            case T1: StartLandingRoutine(P1_Land_Wrap()); break;
            case T5: StartLandingRoutine(P5_Land_Wrap()); break;
            default:
                hasLanded = false;
                isLanding = false;
                break;
        }
    }

    private GameObject SpawnSmokeEffect()
    {
        GameObject prefab = null;
        string tag = smokePoolTag;

        bool hasGround = TryGetAttackSmokeGroundSurface(out _, out string resolvedGroundTag);
        string groundTag = hasGround ? resolvedGroundTag : lastGroundTag;
        bool onPlatform = groundTag == "platform";
        bool onFloor = groundTag == "floor";

        int selectedType = CharacterType;

        if (isRageMode)
        {
            switch (selectedType)
            {
                case T1:
                    if (onFloor && rage1SmokePrefab != null)
                        return SpawnP1RageAttackSmoke(GetAttackSmokeSpawnPosition());
                    break;
                case T5:
                    if (onFloor && (rageAttackSmokePrefab != null || rageAttackSmokePrefabSecondary != null))
                        return SpawnP5RageAttackSmokes(GetAttackSmokeSpawnPosition());
                    break;
            }
        }

        if (prefab == null)
        {
            switch (selectedType)
            {
                case T3: // P3 전용
                    prefab = smokeEffectPrefabP3;
                    tag = smokeP3PoolTag;
                    break;
                case T4: // P4 전용
                    prefab = smokeEffectPrefabP4;
                    tag = smokeP4PoolTag;
                    break;
                case T5: // P5 전용
                    prefab = smokeEffectPrefabP5;
                    tag = smokeP5PoolTag;
                    break;
                default: // P1, P2
                    prefab = smokeEffectPrefab;
                    tag = smokePoolTag;
                    break;
            }
        }

        return SpawnSmokeFromPrefab(prefab, GetAttackSmokeSpawnPosition(), tag);
    }

    private Vector3 GetAttackSmokeSpawnPosition()
    {
        Vector3 pos = new Vector3(transform.position.x, transform.position.y - 0.5f, -0.5f);
        if (!IsStompPlayerType(CharacterType) || bodyCollider == null)
            return pos;

        if (TryGetAttackSmokeGroundSurface(out var groundCol, out var groundTag) && groundTag == "floor")
        {
            // Preserve the existing art offset at rest, but remove the current fall height
            // and Rigidbody interpolation from the smoke's world Y coordinate.
            float bodyBottomOffset = bodyCollider.bounds.extents.y -
                bodyCollider.transform.TransformVector(bodyCollider.offset).y;
            pos.y = groundCol.bounds.max.y + bodyBottomOffset - 0.5f;
        }

        return pos;
    }

    private bool TryGetAttackSmokeGroundSurface(out Collider2D groundCol, out string groundTag)
    {
        if (TryGetGroundSurface(out groundCol, out groundTag, out _))
            return true;

        // A confirmed landing can outlive the short probe while the rendered player
        // is still interpolating or already re-jumping. Keep its smoke on that floor.
        if (bodyCollider == null || !IsStompPlayerType(CharacterType) || (!isGrounded && !isLanding) ||
            lastGroundTag != "floor" || lastGroundCol == null ||
            !lastGroundCol.isActiveAndEnabled || lastGroundCol.isTrigger ||
            !TryResolveGroundSurface(lastGroundCol, out _, out var cachedTag) || cachedTag != "floor")
            return false;

        Bounds floorBounds = lastGroundCol.bounds;
        Bounds playerBounds = bodyCollider.bounds;
        if (playerBounds.max.x < floorBounds.min.x || playerBounds.min.x > floorBounds.max.x)
            return false;

        groundCol = lastGroundCol;
        groundTag = "floor";
        return true;
    }

    private IEnumerator MoveToWorldPosition(Vector3 worldStart, Vector3 worldTarget, float duration)
    {
        float safeDuration = Mathf.Max(0.01f, duration);
        float elapsed = 0f;

        while (elapsed < safeDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / safeDuration);
            Vector3 next = Vector3.Lerp(worldStart, worldTarget, t);
            transform.position = new Vector3(next.x, next.y, transform.position.z);
            yield return null;
        }

        transform.position = new Vector3(worldTarget.x, worldTarget.y, transform.position.z);
    }

    private IEnumerator MoveToXPosition(float startX, float targetX, float duration)
    {
        float safeDuration = Mathf.Max(0.01f, duration);
        float elapsed = 0f;

        while (elapsed < safeDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / safeDuration);
            float nextX = Mathf.Lerp(startX, targetX, t);
            Vector3 current = transform.position;
            transform.position = new Vector3(nextX, current.y, current.z);
            yield return null;
        }

        Vector3 final = transform.position;
        transform.position = new Vector3(targetX, final.y, final.z);
    }

    private IEnumerator P3_AirStomp(bool chainedAttack = false)
    {
        if (isRageMode || isAttacking) yield break;
        BeginItemBossAttack();
        CameraShakeManager.ShakePlayerAttack(T3, rage: false);
        p3NormalAttackQueued = false;
        isAttacking = true;
        UpdateP3AttackHazardIgnoreWindow(p3NormalAttackDuration);
        BeginP3AttackPhysicsLock();
        isLanding = false;
        hasLanded = false;
        attackStateStartTime = Time.time;

        Vector3 startPos = transform.position;
        Vector3 attackPos = startPos + Vector3.right * p3NormalAttackDistance;
        Vector2 storedVelocity = rb.linearVelocity;
        float dashHalfDuration = Mathf.Max(0.01f, p3NormalAttackDuration * 0.5f);

        if (chainedAttack)
        {
            rb.gravityScale = cachedGravity;
        }
        else
        {
            rb.gravityScale = 0f;
            rb.linearVelocity = Vector2.zero;
        }

        if (isGrounded)
            ForceAnimationState("Base Attack", "Attack");
        else
            ChangeAnimation("Flyattack");
        SpawnP3NormalAttackSmoke();

        if (chainedAttack)
            yield return StartCoroutine(MoveToXPosition(startPos.x, attackPos.x, dashHalfDuration));
        else
            yield return StartCoroutine(MoveToWorldPosition(startPos, attackPos, dashHalfDuration));

        var hb = SpawnHitboxFromPool(hitboxPrefabP3, hitboxP3PoolTag, attackPos);
        if (hb != null)
        {
            var hbComp = hb.GetComponent<Hitbox>();
            if (hbComp) hbComp.damage = stats.attack;
            StartCoroutine(ActivateAndDestroyCollider(hb, 0f, Mathf.Max(0.05f, p3NormalAttackHitDuration)));
        }

        if (chainedAttack)
            yield return StartCoroutine(MoveToXPosition(attackPos.x, startPos.x, dashHalfDuration));
        else
            yield return StartCoroutine(MoveToWorldPosition(attackPos, startPos, dashHalfDuration));

        rb.gravityScale = cachedGravity;
        float restoredY = chainedAttack ? rb.linearVelocity.y : 0f;
        rb.linearVelocity = new Vector2(storedVelocity.x, restoredY);
        EndP3AttackPhysicsLock();

        isAttacking = false;
        isLanding = false;
        attackStateStartTime = -999f;
        p3LastAttackEndTime = Time.time;

        if (p3NormalAttackQueued && !isRageMode)
        {
            p3NormalAttackQueued = false;
            StartCoroutine(P3_AirStomp(true));
            yield break;
        }

        if (isGrounded)
        {
            yield return StartCoroutine(WaitForGroundAttackAnimationToFinish());
            yield return StartCoroutine(ResolveGroundAttackEndTransition(T3));
        }
        else ChangeAnimation(GetAirborneAnimationTrigger());
    }

    private void BeginP3AttackPhysicsLock()
    {
        if (rb == null || p3AttackPhysicsLocked) return;

        p3AttackOriginalConstraints = rb.constraints;
        rb.constraints = p3AttackOriginalConstraints | RigidbodyConstraints2D.FreezePositionX;
        p3AttackPhysicsLocked = true;
    }

    private void EndP3AttackPhysicsLock()
    {
        if (rb == null || !p3AttackPhysicsLocked) return;

        rb.constraints = p3AttackOriginalConstraints;
        p3AttackPhysicsLocked = false;
    }

    private void SpawnP3NormalAttackSmoke()
    {
        GameObject prefab = smokeEffectPrefabP3 ? smokeEffectPrefabP3 : smokeEffectPrefab;
        if (prefab == null) return;

        string tag = smokeEffectPrefabP3 ? smokeP3PoolTag : smokePoolTag;
        Vector3 pos = new Vector3(transform.position.x, transform.position.y - 0.5f, -0.5f);
        SpawnSmokeFromPrefab(prefab, pos, tag);
    }

    private void TriggerReducedRageSmokeShake()
    {
        int selectedType = HasCharacterContext ? CharacterType : 0;
        if (selectedType != T1 && selectedType != T3 && selectedType != T5)
            return;

        if (selectedType == T3)
            CameraShakeManager.Shake(CameraShakeManager.ShakeEvent.RagePlayer3Landing);
        else
            CameraShakeManager.ShakePlayerAttack(selectedType, rage: true);
    }

    private void TriggerNormalFloorAttackShake()
    {
        if (!isRageMode && lastGroundTag == "floor")
            CameraShakeManager.ShakePlayerAttack(CharacterType, rage: false);
    }


    // ---------- Player1 전용: 착지 처리 ----------
    private IEnumerator P1_Land(bool spawnLandingSmoke = true)
    {
        if (isTransformLock || currentAnim == "Transform")
        {
            isLanding = false;
            hasLanded = false;
            yield break;
        }

        if (!spawnLandingSmoke && IsP1RageOnFloor)
            ForceAnimationState("Base Land", "Land");
        else
            ChangeAnimation("Land");
        bool landedOnFloor = (lastGroundTag == "floor");
        bool landedOnPlatform = (lastGroundTag == "platform");

        if (spawnLandingSmoke) TriggerNormalFloorAttackShake();

        if (spawnLandingSmoke && isRageMode)
        {
            Vector3 pos = GetAttackSmokeSpawnPosition();
            GameObject smoke = landedOnFloor ? SpawnP1RageAttackSmoke(pos) : null;
            if (smoke == null || !smoke.TryGetComponent<Hitbox>(out _))
            {
                var hb = SpawnHitboxFromPool(p1RageHitboxPrefab, p1RageHitboxPoolTag, transform.position);
                if (hb != null)
                {
                    hb.transform.parent = transform;
                    var hbComp = hb.GetComponent<Hitbox>();
                    if (hbComp) hbComp.damage = 1;
                    StartCoroutine(ActivateAndDestroyCollider(hb, 0f, 0.2f));
                }
            }
            if (landedOnPlatform && smokeEffectPrefab != null)
            {
                SpawnSmokeFromPrefab(smokeEffectPrefab, pos, smokePoolTag);
            }
        }
        else if (spawnLandingSmoke)
        {
            var hb0 = SpawnHitboxFromPool(hitboxPrefabP1, hitboxP1PoolTag, transform.position);
            if (hb0 != null)
            {
                hb0.transform.parent = transform;
                var hbComp0 = hb0.GetComponent<Hitbox>();
                if (hbComp0) hbComp0.damage = stats.attack;
            }
            SpawnSmokeEffect();
        }

        // 🔹 P2/P3처럼 더 여유 있게 대기
        yield return new WaitForSeconds(landDuration * 1.5f);
        if (isTransformLock || currentAnim == "Transform")
        {
            isLanding = false;
            hasLanded = false;
            yield break;
        }

        if (!isGrounded)
        {
            // 이미 Jump 애니 실행 중 → 착지 처리 스킵
            isAttacking = false;
            hasLanded = false;
            isLanding = false;
            yield break;
        }
        yield return TransitionToWalkAfterLand(T1);
        isLanding = false;
    }


    // ---------- P3 Land ----------
    private IEnumerator P3_Land()
    {
        if (isTransformLock || currentAnim == "Transform")
        {
            isLanding = false;
            hasLanded = false;
            yield break;
        }

        ChangeAnimation("Land");
        bool landedOnFloor = (lastGroundTag == "floor");

        var hb = SpawnMeleeHitbox(hitboxPrefabP3, hitboxP3PoolTag, p3RageLandingHitboxPrefab, p3RageLandingHitboxPoolTag);
        if (hb != null)
        {
            hb.transform.parent = transform;

            var hbComp = hb.GetComponent<Hitbox>();
            if (hbComp) hbComp.damage = stats.attack;

            StartCoroutine(ActivateAndDestroyCollider(hb, 0f, landDuration));
        }

        if (isRageMode && landedOnFloor && rage3SmokePrefab != null)
        {
            // Rage 전용 (floor에서만)
            Vector3 pos = new Vector3(transform.position.x, transform.position.y - 0.5f, -0.5f);
            SpawnP3RageSmokeInstance(pos);
            TriggerReducedRageSmokeShake();
        }
        yield return new WaitForSeconds(landDuration * 1.5f);
        if (isTransformLock || currentAnim == "Transform")
        {
            isLanding = false;
            hasLanded = false;
            yield break;
        }

        if (!isGrounded)
        {
            // 이미 Jump 애니 실행 중 → 착지 처리 스킵
            isAttacking = false;
            hasLanded = false;
            isLanding = false;
            yield break;
        }

        isAttacking = false;
        attackStateStartTime = -999f;
        hasLanded = false;
        isGrounded = true;
        lastStompTime = Time.time;
        ChangeAnimation("Walk");
        isLanding = false;
    }


    private IEnumerator P5_Land(bool spawnLandingSmoke = true, bool shakeOnFloor = true)
    {
        if (isTransformLock || currentAnim == "Transform")
        {
            isLanding = false;
            hasLanded = false;
            yield break;
        }

        ChangeAnimation("Land");
        if (shakeOnFloor) TriggerNormalFloorAttackShake();

        if (!isRageMode)
        {
            var hb = SpawnHitboxFromPool(hitboxPrefabP5, hitboxP5PoolTag, transform.position);
            if (hb != null)
            {
                hb.transform.parent = transform;
                var hbComp = hb.GetComponent<Hitbox>();
                if (hbComp) hbComp.damage = stats.attack;
            }
        }

        if (spawnLandingSmoke)
            SpawnSmokeEffect();

        yield return new WaitForSeconds(landDuration * 2f);
        if (isTransformLock || currentAnim == "Transform")
        {
            isLanding = false;
            hasLanded = false;
            yield break;
        }

        if (!isGrounded)
        {
            // 이미 Jump 애니 실행 중 → 착지 처리 스킵
            isAttacking = false;
            hasLanded = false;
            isLanding = false;
            yield break;
        }
        yield return TransitionToWalkAfterLand(T5);
        isLanding = false;
    }

    private void OnCollisionEnter2D(Collision2D c)
    {
        HandleEscalatorContact(c.collider);

        bool isJumpObstacleContact = IsJumpObstacleSource(c.gameObject) || IsJumpObstacleSource(c.collider != null ? c.collider.gameObject : null);
        bool isStompingIntoJumpObstacle =
            isJumpObstacleContact &&
            isAttacking &&
            HasCharacterContext &&
            IsStompPlayerType(CharacterType);

        if (HasSupportGroundContact(c) &&
            TryResolveGroundSurface(c.collider, out var resolvedGroundCol, out var resolvedGroundTag))
        {
            if (isStompingIntoJumpObstacle)
                return;

            isGrounded = true;
            ungroundedCandidateTime = -999f;
            jumpedThisAirborne = false;
            lastGroundedTime = Time.time;
            lastGroundTag = resolvedGroundTag;
            lastGroundCol = resolvedGroundCol;

            int t = CharacterType;
            if (t == T3 && isAttacking && currentAnim == "Flyattack" &&
                (lastGroundTag == "floor" || lastGroundTag == "platform"))
            {
                ChangeAnimation("Attack");
            }

            if ((t == T2 || t == T4) && currentAnim == "Flyattack" &&
                (lastGroundTag == "floor" || lastGroundTag == "platform"))
            {
                if (isRageMode)
                {
                    ResolveRageRangedGroundedFlyattack();
                    return;
                }

                ChangeAnimation("Walk");
            }

            if ((t == T2 || t == T4) &&
                (lastGroundTag == "floor" || lastGroundTag == "platform") &&
                !isAttacking)
                ChangeAnimation("Walk");
        }

        if (c.gameObject.CompareTag("Obstacle"))
        {
            HandleHazardEnter(c.collider, c.gameObject);
        }
    }

    private void OnCollisionStay2D(Collision2D c)
    {
        HandleEscalatorContact(c.collider);

        if (!HasSupportGroundContact(c) ||
            !TryResolveGroundSurface(c.collider, out var resolvedGroundCol, out var resolvedGroundTag))
            return;

        bool wasGrounded = isGrounded;
        isGrounded = true;
        ungroundedCandidateTime = -999f;
        jumpedThisAirborne = false;
        if (!wasGrounded)
            lastGroundedTime = Time.time;
        lastGroundTag = resolvedGroundTag;
        lastGroundCol = resolvedGroundCol;
    }


    private void OnTriggerEnter2D(Collider2D other)
    {
        HandleEscalatorContact(other);

        if (UsesArcadeSystems && other.CompareTag("Mana"))
        {
            AddManaForLauncher(1);

            if (HasCharacterContext)
                GameData.Instance.AddEnergyScore(1);

            Mana mana = other.GetComponent<Mana>();
            if (mana != null)
                mana.Collect();

            return;
        }

        if (UsesArcadeSystems && other.CompareTag("holyMana"))
        {
            var hm = other.GetComponent<holyMana>();
            if (hm != null) hm.Collect();

            return;
        }



        if (other.CompareTag("Obstacle") || other.CompareTag("missile"))
        {
            HandleHazardEnter(other, other.gameObject);
        }
    }

    private void HandleEscalatorContact(Collider2D other)
    {
        if (!UsesArcadeSystems || isDead || other == null || GameData.Instance == null)
            return;

        var escalator = other.GetComponentInParent<Escalator>();
        if (escalator != null && !escalator.IsBreaking && escalator.isActiveAndEnabled)
        {
            activeEscalatorContacts.Add(other);
            GameData.Instance.OnEscalatorContact(escalator);
        }
    }

    private void OnTriggerStay2D(Collider2D other)
    {
        HandleEscalatorContact(other);
    }

    public int ActiveChewingEffectCount
    {
        get
        {
            int count = 0;
            foreach (var effect in chewingEffects)
            {
                if (effect != null && effect.activeInHierarchy)
                    count++;
            }
            return count;
        }
    }

    public void ShowEscalatorChewingStage(int stage)
    {
        if (!UsesArcadeSystems || isDead || !isActiveAndEnabled || !IsTouchingIntactEscalator())
            return;

        // 한 프레임에 여러 기준점을 넘어도 각 단계를 한 번씩 생성한다.
        int targetStage = Mathf.Clamp(stage, 0, 3);
        while (chewingEffectStage < targetStage)
        {
            chewingEffectStage++;
            switch (chewingEffectStage)
            {
                case 1: SpawnChewingEffect(chewingEffect1Prefab, chewingEffect1LocalPosition); break;
                case 2: SpawnChewingEffect(chewingEffect2Prefab, chewingEffect2LocalPosition); break;
                case 3: SpawnChewingEffect(chewingEffect3Prefab, chewingEffect3LocalPosition); break;
            }
        }
    }

    public bool IsTouchingIntactEscalator()
    {
        if (rb == null || !rb.simulated)
            return false;

        // Exit 콜백이 누락되거나 블럭이 풀에서 재사용되어도 실제 접촉만 인정한다.
        activeEscalatorContacts.RemoveWhere(contact => contact == null || !contact.enabled ||
            !contact.gameObject.activeInHierarchy || !rb.IsTouching(contact));
        foreach (var contact in activeEscalatorContacts)
        {
            var escalator = contact.GetComponentInParent<Escalator>();
            if (escalator != null && !escalator.IsBreaking && escalator.isActiveAndEnabled)
                return true;
        }
        return false;
    }

    private void SpawnChewingEffect(GameObject prefab, Vector2 localPosition)
    {
        if (prefab == null)
            return;

        var effect = Instantiate(prefab, transform, false);
        effect.transform.localPosition = new Vector3(localPosition.x, localPosition.y, 0f);
        effect.SetActive(true);
        chewingEffects.Add(effect);
    }

    public void ClearChewingEffects()
    {
        foreach (var effect in chewingEffects)
        {
            if (effect != null)
            {
                effect.SetActive(false);
                Destroy(effect);
            }
        }
        chewingEffects.Clear();
        chewingEffectStage = 0;
    }

    private void OnDisable()
    {
        StopGroundedAttackRoutine();
        if (isTransformLock) EndRageTransform();
        StopDeathSlide();
        StopDamageProtection();
        RestoreSpawnIntroBodyType();
        ResetSpeedPhasePresentation();
        StopRageSpeedEffect(despawnExisting: true);
        activeEscalatorContacts.Clear();
        ClearChewingEffects();
    }

    private void CacheObstacleType(GameObject obj)
    {
        if (obj == null)
        {
            lastHitObstacleType = ObstacleType.Normal;
            return;
        }

        lastHitObstacleType = GetCachedObstacleType(obj);
    }


    private void OnTriggerExit2D(Collider2D other)
    {
        activeEscalatorContacts.Remove(other);
        if (other.CompareTag("Obstacle") || other.CompareTag("missile"))
        {
            HandleHazardExit(other);
        }
    }

    private void OnCollisionExit2D(Collision2D c)
    {
        activeEscalatorContacts.Remove(c.collider);
        if (TryResolveGroundSurface(c.collider, out _, out _) &&
            c.collider == lastGroundCol)
        {
            if (TryGetGroundSurface(out var fallbackGround))
            {
                isGrounded = true;
                ungroundedCandidateTime = -999f;
                lastGroundCol = fallbackGround;
                lastGroundTag = fallbackGround != null && TryResolveGroundSurface(fallbackGround, out _, out var resolvedTag)
                    ? resolvedTag
                    : fallbackGround != null ? fallbackGround.tag : null;
            }
            else
            {
                lastGroundTag = null;
                lastGroundCol = null;
                ungroundedCandidateTime = Time.time;
            }
        }

        if (c.gameObject.CompareTag("Obstacle"))
        {
            HandleHazardExit(c.collider);
        }
    }

    private void HandleHazardEnter(Collider2D hazardCollider, GameObject hazardObject)
    {
        if (hazardCollider == null && hazardObject == null) return;

        GameObject source = hazardObject != null ? hazardObject : hazardCollider.gameObject;
        if (IsJumpObstacleSource(source))
            return;

        int contactId = GetHazardContactId(hazardCollider, hazardObject);
        if (contactId != 0 && !activeHazardContactIds.Add(contactId))
            return;

        lastHitObstacleType = GetCachedObstacleType(source);

        if (IsP3AttackInvulnerable())
            return;

        if (hazardCollider != null && !(hazardCollider is PolygonCollider2D))
            DoObstacleBump(hazardCollider.transform.position.y);

        if (!isInvincible && !isRageMode)
        {
            TakeDamageFromSource(1, lastHitObstacleType);
            if (isAttacking) ForceLandFromHit();
        }

        obstacleTouchCount++;
        if (obstacleTouchCount == 1)
            OnObstacleContactStarted();
    }

    private void HandleHazardExit(Collider2D hazardCollider)
    {
        int contactId = GetHazardContactId(hazardCollider, hazardCollider != null ? hazardCollider.gameObject : null);
        if (contactId != 0)
            activeHazardContactIds.Remove(contactId);

        obstacleTouchCount--;
        if (obstacleTouchCount <= 0)
        {
            obstacleTouchCount = 0;
            OnObstacleContactEnded();
        }
    }

    private int GetHazardContactId(Collider2D hazardCollider, GameObject hazardObject)
    {
        if (hazardCollider != null && hazardCollider.attachedRigidbody != null)
            return hazardCollider.attachedRigidbody.GetInstanceID();
        if (hazardObject != null)
            return hazardObject.GetInstanceID();
        if (hazardCollider != null)
            return hazardCollider.GetInstanceID();
        return 0;
    }

    private bool IsJumpObstacleSource(GameObject obj)
    {
        if (obj == null)
            return false;

        return obj.GetComponent<JumpObstacle>() != null ||
               obj.GetComponentInParent<JumpObstacle>() != null ||
               obj.GetComponentInChildren<JumpObstacle>(true) != null;
    }

    private ObstacleType GetCachedObstacleType(GameObject obj)
    {
        if (obj == null) return ObstacleType.Normal;

        int key = obj.GetInstanceID();
        if (cachedObstacleTypes.TryGetValue(key, out var cachedType))
            return cachedType;

        ObstacleType type = ObstacleType.Normal;
        var info = obj.GetComponent<ObstacleInfo>();
        if (info == null)
            info = obj.GetComponentInParent<ObstacleInfo>();
        if (info == null)
            info = obj.GetComponentInChildren<ObstacleInfo>(true);
        if (info != null)
            type = info.type;
        else if (obj.CompareTag("missile"))
            type = ObstacleType.Missile;

        // Transient missiles and hazards must not grow this cache for the entire run.
        if (cachedObstacleTypes.Count >= 256)
            cachedObstacleTypes.Clear();
        cachedObstacleTypes[key] = type;
        return type;
    }


    private void Hit()
    {
        if (isDead || lives <= 0) return;
        lives -= 1;
        GetComponent<ArcadeFeedback>()?.NotifyLifeLost(showEmoji: lives > 0);
        if (lives <= 0) Die();
    }
    private bool IsP3AttackInvulnerable()
    {
        return HasCharacterContext &&
               CharacterType == T3 &&
               isAttacking &&
               Time.time <= p3AttackHazardIgnoreUntil;
    }

    private void UpdateP3AttackHazardIgnoreWindow(float totalAttackDuration)
    {
        if (!HasCharacterContext || CharacterType != T3)
        {
            p3AttackHazardIgnoreUntil = -999f;
            return;
        }

        p3AttackHazardIgnoreUntil = Time.time + Mathf.Max(0f, totalAttackDuration) * p3AttackInvulnerabilityPortion;
    }
    private void Die()
    {
        if (isDead) return;
        isDead = true;
        positionBeforeDeath = transform.position;
        if (isTransformLock) EndRageTransform();
        EndP3AttackPhysicsLock();
        ClearP2RageLaserReference();
        ClearRageTransformSmokes();
        SpawnBloodFx();
        
        ChangeAnimation("Die");
        OnPlayerDied();

        if (UsesArcadeSystems && GameData.Instance != null && GameData.Instance.CanContinueWithAd)
        {
            StopAllCoroutines();
            isAttacking = false;
        }

        rb.simulated = false;

        SetSpeedJumpColliderActive(false);
        if (bodyCollider != null) bodyCollider.enabled = false;

        deathSlideRoutine = StartCoroutine(SlideToDeathY());
    }

    private IEnumerator SlideToDeathY()
    {
        float duration = 0.7f;
        float elapsed = 0f;

        Vector3 start = transform.position;
        Vector3 end = new Vector3(start.x, -3.25f, start.z);

        while (elapsed < duration)
        {
            float t = elapsed / duration;
            transform.position = Vector3.Lerp(start, end, t);
            elapsed += Time.deltaTime;
            yield return null;
        }
        transform.position = end;
        deathSlideRoutine = null;
    }

    private void StopDeathSlide()
    {
        if (deathSlideRoutine != null)
        {
            StopCoroutine(deathSlideRoutine);
            deathSlideRoutine = null;
        }
    }

    internal bool TryReviveAfterDeath()
    {
        if (!UsesArcadeSystems || !isActiveAndEnabled || !isDead || lives > 0)
            return false;

        StopDeathSlide();
        StopGroundedAttackRoutine();
        StopLandingRoutine();
        StopRangedFlyattackLatch();
        StopRageRangedGroundAttackTimer();
        ResetSpeedPhasePresentation();
        isAttacking = isLanding = hasLanded = attackQueued = p3NormalAttackQueued = false;
        isInHurtWindow = false;
        resumeStompAttackAfterJumpObstacle = false;
        obstacleTouchCount = 0;
        activeHazardContactIds.Clear();
        activeEscalatorContacts.Clear();

        isDead = false;
        lives = 1;
        StartDamageProtection(0f);
        RefreshLivesUI();

        transform.position = new Vector3(gameplayX, positionBeforeDeath.y, positionBeforeDeath.z);
        rb.simulated = true;
        rb.gravityScale = cachedGravity;
        rb.linearVelocity = Vector2.zero;
        if (bodyCollider != null) bodyCollider.enabled = true;
        Physics2D.SyncTransforms();

        lastGroundCol = null;
        lastGroundTag = null;
        ungroundedCandidateTime = -999f;
        isGrounded = RefreshGroundSurfaceFromProbe();
        jumpedThisAirborne = !isGrounded;
        ApplyLocomotionAnimation();
        return true;
    }


    protected virtual void Start()
    {
        SetAttachedRageSmokesActive(false);
        int playerType = Mathf.Clamp(CharacterType, 1, 5);
        PrewarmEffectPools();
        int playerLevel = CharacterLevel;
        if (playerLevel <= 0) playerLevel = 1;

        stats = StatsManager.GetPlayerStats(playerType, playerLevel);

        // ✅ 체력은 무조건 3으로 시작
        lives = 3;


        if (bar != null)
        {
            RefreshLivesUI(); // 하트 3개 다 켜짐
        }
        if (animOverride != null)
            animOverride.PreWarm();
        anim.Rebind();
        anim.Update(0f);
        if (UsesArcadeSystems) StartSpawnIntro();

    }

    public void TakeDamage(int dmg)
    {
        TakeDamageFromSource(dmg, ObstacleType.Normal);
    }

    public void TakeDamageFromSource(int dmg, ObstacleType damageSource)
    {
        if (isDead || lives <= 0 || dmg <= 0) return;
        if (isSpawnIntroActive || isMachineGunTransferActive || isMachineGunBoarded) return;
        if (isInvincible || isRageMode || IsP3AttackInvulnerable()) return;  // 🔹 Hurt 중엔 무시

        lives = Mathf.Max(0, lives - dmg);
        GetComponent<ArcadeFeedback>()?.NotifyLifeLost(
            showEmoji: lives > 0 && damageSource != ObstacleType.Missile);
        RefreshLivesUI();

        if (lives <= 0)
        {
            Die();
        }
        else
        {
            StartCoroutine(PlayHurtAnimation()); // 🔹 Hurt 1회만 실행
        }
    }

    public bool TakeExternalObstacleDamage(int dmg, ObstacleType obstacleType, Collider2D hazardCollider = null)
    {
        if (isSpawnIntroActive || isMachineGunTransferActive || isMachineGunBoarded) return false;

        lastHitObstacleType = obstacleType;

        if (IsP3AttackInvulnerable())
            return false;

        if (hazardCollider != null && !(hazardCollider is PolygonCollider2D))
            DoObstacleBump(hazardCollider.transform.position.y);

        if (isInvincible || isRageMode)
            return false;

        TakeDamageFromSource(dmg, obstacleType);

        if (isAttacking)
            ForceLandFromHit();

        return true;
    }

    // Player2 Rage 전용
    private IEnumerator P2_RageAttack()
    {
        BeginItemBossAttack();
        bool airborneAttack = !isGrounded;
        isAttacking = true;
        attackStateStartTime = Time.time;

        // 공중 입력 흐름은 노멀 P2와 동일하게 유지한다.
        if (airborneAttack)
        {
            StopRageRangedGroundAttackTimer();
            ChangeAnimation("Flyattack");
        }
        else
        {
            PlayRageRangedAttackAnimation(true);
        }

        bool spawnedLaser = false;
        if (p2RageLaserPrefab != null)
        {
            spawnedLaser = TrySpawnRageOneShotEffect(
                ref activeP2RageLaser,
                p2RageLaserPrefab,
                p2RageLaserPoolTag,
                p2Muzzle != null ? p2Muzzle.position : transform.position,
                6,
                ref nextP2RageAnimationIsSecond);
        }

        // ✅ 분노 상태 + 지면일 때 태그별로 연기 생성
        if (!airborneAttack && spawnedLaser)
        {
            if (lastGroundTag == "floor" && rage24SmokePrefab != null)
            {
                Vector3 pos = new Vector3(transform.position.x, transform.position.y - 0.5f, -0.5f);
                SpawnSmokeFromPrefab(rage24SmokePrefab, pos, rage24SmokePoolTag);
            }
            else if (lastGroundTag == "platform" && smokeEffectPrefab != null)
            {
                Vector3 pos = new Vector3(transform.position.x, transform.position.y - 0.5f, -0.5f);
                SpawnSmokeFromPrefab(smokeEffectPrefab, pos, smokePoolTag);
            }
        }

        if (airborneAttack)
        {
            BeginRangedFlyattackLatch();
            yield break;
        }

        yield break;
    }
    
    private IEnumerator P3_RageAttack()
    {
        BeginItemBossAttack();
        bool groundedAttack = ShouldUseRageRangedGroundAttack();
        PlayRageRangedAttackAnimation(groundedAttack);

        if (isRageMode && rage3SmokePrefab != null)
        {
            Vector3 pos = new Vector3(transform.position.x, transform.position.y - 0.5f, -0.5f);
            var go = SpawnP3RageSmokeInstance(pos);
            var zig = go != null ? go.GetComponent<ZigzagLightning>() : null;
            if (zig)
            {
                zig.damage = stats.attack;
            }
        }

        yield break;
    }


    // ===================== Player4 Rage: 직선 =====================
    private IEnumerator P4_RageAttack()
    {
        BeginItemBossAttack();
        bool groundedAttack = ShouldUseRageRangedGroundAttack();
        PlayRageRangedAttackAnimation(groundedAttack);

        bool spawnedLightning = false;
        if (p4RageLightningPrefab != null && p4Emitter != null)
        {
            spawnedLightning = TrySpawnRageOneShotEffect(
                ref activeP4RageLightning,
                p4RageLightningPrefab,
                p4RageLightningPoolTag,
                p4Emitter.position,
                8,
                ref nextP4RageAnimationIsSecond,
                (go, fromPool) =>
                {
                    var zig = go != null ? go.GetComponent<ZigzagLightning>() : null;
                    if (zig == null)
                        return;

                    zig.ConfigurePooling(fromPool, p4RageLightningPoolTag);
                    zig.damage = stats.attack;
                });
        }

        // ✅ 분노 상태 + 지면일 때 태그별로 연기 생성
        if (groundedAttack && spawnedLightning)
        {
            if (lastGroundTag == "floor" && rage24SmokePrefab != null)
            {
                Vector3 pos = new Vector3(transform.position.x, transform.position.y - 0.5f, -0.5f);
                SpawnSmokeFromPrefab(rage24SmokePrefab, pos, rage24SmokePoolTag);
            }
            else if (lastGroundTag == "platform" && smokeEffectPrefab != null)
            {
                Vector3 pos = new Vector3(transform.position.x, transform.position.y - 0.5f, -0.5f);
                SpawnSmokeFromPrefab(smokeEffectPrefab, pos, smokePoolTag);
            }
        }

        yield break;
    }


    // Rage 끝나기 전 경고용 깜빡임 (0.2초 간격, 총 5번)
    private IEnumerator BlinkRageWarningEffect()
    {
        int count = 12; // 5번 반복 → 0.2초 * 6 = 1.2초
        for (int i = 0; i < count; i++)
        {
            sr.enabled = false;
            yield return new WaitForSeconds(0.05f); // 꺼짐 0.2초
            sr.enabled = true;
            yield return new WaitForSeconds(0.05f); // 켜짐 0.2초
        }
    }


    public void ActivateRageMode(float duration = -1f)
    {
        if (!UsesArcadeSystems) return;
        if (isRageMode) return;

        if (duration <= 0f) duration = rageDuration;
        isRageMode = true;
        rageEndTime = Time.time + duration;
        StopGroundedAttackRoutine();
        StopLandingRoutine();
        EndP3AttackPhysicsLock();
        isAttacking = false;
        isLanding = false;
        hasLanded = false;
        attackQueued = false;
        p3NormalAttackQueued = false;
        p3LastAttackEndTime = -999f;
        attackStateStartTime = -999f;
        StopRangedFlyattackLatch();
        StopRageRangedGroundAttackTimer();
        blockJumpUntilReleaseAfterTransform = ReadKey(KeyCode.Space);

        // 원래 값 저장
        originalAttack = stats.attack;
        originalHealth = maxHp;

        // Rage 능력치
        stats.attack = 1;
        maxHp = 1000;
        hp = maxHp;
        lives = Mathf.Min(3, lives + 1);

        RefreshLivesUI();

        UpdateJumpParticleEmission(currentAnim);

        // Rage 애니 적용
        AnimationClip rageTransformClip = null;
        if (animOverride != null)
        {
            animOverride.SetRageMode(true);
            animOverride.ApplyOverrides(force: true);
            rageTransformClip = animOverride.GetCurrentRageTransformClip();
            anim.Rebind();
            anim.Update(0f);
            currentAnim = "";
        }

        
        PlayRageTransformAnimation();

        isTransformLock = true;
        float clipDuration = rageTransformClip != null ? rageTransformClip.length : 0f;
        transformLockEndTime = Time.time + Mathf.Max(transformLockDuration, clipDuration);

        SetAttachedRageSmokesActive(true);
        SpawnRageTransformSmokes();

        StartRageSpeedEffect();

        StartCoroutine(SpawnRageTransformCollider());
        RageTransformFreezeController.Instance.Begin(this, transformLockEndTime - Time.time, 0.15f, 0.15f);

    }

    private void EndRageTransform()
    {
        isTransformLock = false;
        blockJumpUntilReleaseAfterTransform = false;
        RageTransformFreezeController.EndActivePause(this);
    }

    internal float GetGravityAfterRageTransform(float previousGravity)
    {
        return IsSpawnOrTransferActive ? previousGravity : cachedGravity;
    }

    private void PlayRageTransformAnimation()
    {
        if (anim == null) return;

        ResetWalkAnimationSpeedImmediate();
        anim.ResetTrigger("Jump");
        anim.ResetTrigger("Attack");
        anim.ResetTrigger("Flyattack");
        anim.ResetTrigger("Land");
        anim.ResetTrigger("Walk");
        anim.ResetTrigger("Still");
        anim.ResetTrigger("Hurt");
        anim.ResetTrigger("Die");

        anim.Play("Base Transform", 0, 0f);
        ResetSpeedAnimationTrigger();
        anim.Update(0f);
        currentAnim = "Transform";
        UpdateJumpParticleEmission("Transform");
    }



    public bool IsRageModeActive()
    {
        return isRageMode;
    }


    private IEnumerator ActivateAndDestroyCollider(GameObject hb, float delay, float duration)
    {
        if (hb == null) yield break;
        var col = hb.GetComponent<Collider2D>();
        if (col) col.enabled = false;         // 처음엔 꺼둠
        yield return new WaitForSeconds(delay);
        if (col) col.enabled = true;          // 0.2초 뒤 켬
        yield return new WaitForSeconds(duration);
        var pooledHitbox = hb.GetComponent<Hitbox>();
        if (pooledHitbox != null)
            pooledHitbox.DespawnNow();
        else
            Destroy(hb);
    }
    private IEnumerator SpawnRageTransformCollider()
    {
        if (rageTransformColliderObj == null)
            yield break;

        ApplyRageTransformColliderShape();
        rageTransformColliderObj.transform.position = transform.position;
        rageTransformColliderObj.transform.localPosition = Vector3.zero;
        if (rageTransformHitbox != null)
        {
            rageTransformHitbox.damage = stats.attack;
            rageTransformHitbox.SetOwner(this, countsAsAttack: false);
        }
        rageTransformColliderObj.SetActive(true);

        yield return new WaitForSeconds(0.5f);

        if (rageTransformColliderObj != null)
            rageTransformColliderObj.SetActive(false);
    }

    private void SpawnRageTransformSmokes()
    {
        ClearRageTransformSmokes();

        activeRageSmokePrimary = SpawnTrackedRageSmoke(
            rageSmokePrefab,
            string.IsNullOrEmpty(rageSmokePoolTag) ? "transformSmoke" : rageSmokePoolTag,
            rageSmokeOffset);

        GameObject secondaryPrefab = rageSmokePrefabSecondary != null ? rageSmokePrefabSecondary : rageSmokePrefab;
        string secondaryTag = string.IsNullOrEmpty(rageSmokePoolTagSecondary) ? rageSmokePoolTag : rageSmokePoolTagSecondary;
        activeRageSmokeSecondary = SpawnTrackedRageSmoke(
            secondaryPrefab,
            secondaryTag,
            rageSmokeOffsetSecondary);

        ApplyRageSmokeDirectionToAll(force: true);

        if ((activeRageSmokePrimary != null || activeRageSmokeSecondary != null) &&
            (CharacterType == T1 || CharacterType == T3 || CharacterType == T5))
            CameraShakeManager.Shake(CameraShakeManager.ShakeEvent.RageTransform);
    }

    private GameObject SpawnTrackedRageSmoke(GameObject prefab, string poolTag, Vector3 offset)
    {
        if (prefab == null)
            return null;

        return SpawnSmokeFromPrefab(prefab, transform.position + offset, poolTag);
    }

    private void SyncRageTransformSmokes()
    {
        SyncTrackedRageSmoke(activeRageSmokePrimary, rageSmokeOffset);
        SyncTrackedRageSmoke(activeRageSmokeSecondary, rageSmokeOffsetSecondary);
    }

    private void SyncP2RageLaser()
    {
        if (activeP2RageLaser == null)
            return;

        if (!activeP2RageLaser.activeInHierarchy)
        {
            activeP2RageLaser = null;
            return;
        }

        Vector3 anchorPosition = p2Muzzle != null ? p2Muzzle.position : transform.position;
        Vector3 currentPosition = activeP2RageLaser.transform.position;
        activeP2RageLaser.transform.position = new Vector3(anchorPosition.x, anchorPosition.y, currentPosition.z);
    }

    private void SyncTrackedRageSmoke(GameObject smoke, Vector3 offset)
    {
        if (smoke == null || !smoke.activeInHierarchy)
            return;

        smoke.transform.position = transform.position + offset;
    }

    private void ClearRageTransformSmokes()
    {
        activeRageSmokePrimary = ReturnRageTransformSmoke(activeRageSmokePrimary, rageSmokePoolTag);

        string secondaryTag = string.IsNullOrEmpty(rageSmokePoolTagSecondary) ? rageSmokePoolTag : rageSmokePoolTagSecondary;
        activeRageSmokeSecondary = ReturnRageTransformSmoke(activeRageSmokeSecondary, secondaryTag);
        currentRageSmokeDirection = RageSmokeDirection.None;
    }

    private void ClearP2RageLaserReference()
    {
        activeP2RageLaser = null;
    }

    private void SetAttachedRageSmokesActive(bool active)
    {
        runtimeAttachedRageSmokePrimary = ResolveAttachedRageSmoke(runtimeAttachedRageSmokePrimary, rageAttachedSmokePrimary);
        runtimeAttachedRageSmokeSecondary = ResolveAttachedRageSmoke(runtimeAttachedRageSmokeSecondary, rageAttachedSmokeSecondary);

        ApplyAttachedRageSmokeState(runtimeAttachedRageSmokePrimary, rageAttachedSmokeLocalPosPrimary, active);
        ApplyAttachedRageSmokeState(runtimeAttachedRageSmokeSecondary, rageAttachedSmokeLocalPosSecondary, active);
    }

    private GameObject ResolveAttachedRageSmoke(GameObject runtimeSmoke, GameObject configuredSmoke)
    {
        if (runtimeSmoke != null)
            return runtimeSmoke;

        if (configuredSmoke == null)
            return null;

        if (configuredSmoke.scene.IsValid())
            return configuredSmoke;

        GameObject spawnedSmoke = Instantiate(configuredSmoke, transform);
        spawnedSmoke.name = configuredSmoke.name;
        return spawnedSmoke;
    }

    private void ApplyAttachedRageSmokeState(GameObject smoke, Vector2 localPos, bool active)
    {
        if (smoke == null)
            return;

        Transform smokeTransform = smoke.transform;
        if (smokeTransform.parent != transform)
            smokeTransform.SetParent(transform, false);

        Vector3 currentLocalPos = smokeTransform.localPosition;
        smokeTransform.localPosition = new Vector3(localPos.x, localPos.y, currentLocalPos.z);
        smokeTransform.localRotation = Quaternion.identity;

        if (smoke.activeSelf != active)
            smoke.SetActive(active);

        if (active)
        {
            RestartAnimatorFromBeginning(smoke);
            ApplyRageSmokeDirection(smoke, ResolveRageSmokeDirection());
        }
    }

    private void UpdateRageSmokeAnimationState()
    {
        if (!isRageMode)
            return;

        ApplyRageSmokeDirectionToAll(force: false);
    }

    private void ApplyRageSmokeDirectionToAll(bool force)
    {
        RageSmokeDirection nextDirection = ResolveRageSmokeDirection();
        if (!force && currentRageSmokeDirection == nextDirection)
            return;

        currentRageSmokeDirection = nextDirection;

        ApplyRageSmokeDirection(activeRageSmokePrimary, nextDirection);
        ApplyRageSmokeDirection(activeRageSmokeSecondary, nextDirection);
        ApplyRageSmokeDirection(runtimeAttachedRageSmokePrimary, nextDirection);
        ApplyRageSmokeDirection(runtimeAttachedRageSmokeSecondary, nextDirection);
    }

    private RageSmokeDirection ResolveRageSmokeDirection()
    {
        float yVelocity = rb != null ? rb.linearVelocity.y : 0f;

        if (yVelocity < -1f)
            return RageSmokeDirection.Down;
        if (yVelocity > 1f)
            return RageSmokeDirection.Up;
        return RageSmokeDirection.Normal;
    }

    private void ApplyRageSmokeDirection(GameObject smoke, RageSmokeDirection direction)
    {
        if (smoke == null || !smoke.activeInHierarchy)
            return;

        Animator smokeAnimator = smoke.GetComponent<Animator>();
        if (smokeAnimator == null)
            return;

        smokeAnimator.ResetTrigger("normal");
        smokeAnimator.ResetTrigger("up");
        smokeAnimator.ResetTrigger("down");

        switch (direction)
        {
            case RageSmokeDirection.Up:
                smokeAnimator.SetTrigger("up");
                break;
            case RageSmokeDirection.Down:
                smokeAnimator.SetTrigger("down");
                break;
            default:
                smokeAnimator.SetTrigger("normal");
                break;
        }
    }

    private GameObject ReturnRageTransformSmoke(GameObject smoke, string poolTag)
    {
        if (smoke == null)
            return null;

        if (smoke.activeInHierarchy)
        {
            if (ObjectPool.Instance != null && !string.IsNullOrEmpty(poolTag) && ObjectPool.Instance.HasPool(poolTag))
                ObjectPool.Instance.ReturnToPool(poolTag, smoke);
            else
                Destroy(smoke);
        }

        return null;
    }

    private IEnumerator NudgeY(float deltaY, float duration)
    {
        float startY = transform.position.y;
        float endY = startY + deltaY;
        float t = 0f;

        while (t < duration)
        {
            float y = Mathf.Lerp(startY, endY, t / duration);
            transform.position = new Vector3(transform.position.x, y, transform.position.z);
            t += Time.deltaTime;
            yield return null;
        }
        // 스냅 보정
        transform.position = new Vector3(transform.position.x, endY, transform.position.z);
    }

    private void DoObstacleBump(float obstacleCenterY)
    {
        lastBumpTime = Time.time;

        float playerY = transform.position.y;
        int dir = (obstacleCenterY > playerY) ? -1 : +1; // 위쪽→아래로 / 아래쪽→위로

        // 즉시 위/아래로 튕김 + 최소 이동 보장
        rb.gravityScale = cachedGravity;
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, dir * bumpVelocityY);
        StartCoroutine(NudgeY(dir * bumpDistance, bumpDuration));
    }

    public void ResetPlayer()
    {
        StopDeathSlide();
        StopDamageProtection();
        EndRageTransform();
        ResetSpeedPhasePresentation();
        activeEscalatorContacts.Clear();
        ClearChewingEffects();
        GetComponent<ArcadeFeedback>()?.ResetFeedback();
        StopSpawnIntroRoutine();

        manaCount = 0;
        isDead = false;
        lives = 3;
        hp = maxHp;
        isRageMode = false;
        nextP4NormalAnimationIsSecond = false;
        ClearP2RageLaserReference();
        StopRageSpeedEffect(despawnExisting: true);
        SetAttachedRageSmokesActive(false);
        ClearRageTransformSmokes();
        if (ObjectPool.Instance != null && !string.IsNullOrEmpty(rageAttackSmokePoolTag))
            ObjectPool.Instance.ReturnAllActive(rageAttackSmokePoolTag);
        UpdateJumpParticleEmission("Walk");
        EndP3AttackPhysicsLock();
        StopGroundedAttackRoutine();
        StopLandingRoutine();
        isAttacking = false;
        isLanding = false;
        hasLanded = false;
        justRecoveredFromRage = false;
        attackQueued = false;
        p3NormalAttackQueued = false;
        blockJumpUntilReleaseAfterMachineGunTransfer = false;
        obstacleTouchCount = 0;
        activeHazardContactIds.Clear();
        cachedObstacleTypes.Clear();
        jumpObstacleJumpLockUntil = -1f;

        rb.simulated = true;
        Collider2D col = BodyCollider;
        if (col != null) col.enabled = true;
        if (sr != null) sr.enabled = true;

        rb.gravityScale = cachedGravity;
        rb.linearVelocity = Vector2.zero;
        transform.position = new Vector3(gameplayX, introAppearPosition.y, transform.position.z);
        lastGroundTag = null;
        lastGroundCol = null;
        isGrounded = false;
        jumpedThisAirborne = false;
        lastGroundedTime = -999f;

        if (bar != null)
        {
            RefreshLivesUI();
        }
        
        anim.ResetTrigger("Jump");
        anim.ResetTrigger("Attack");
        anim.ResetTrigger("Flyattack");
        anim.ResetTrigger("Land");
        anim.ResetTrigger("Walk");
        anim.ResetTrigger("Still");
        
        anim.Rebind();
        anim.Update(0f);
        ForceAnimationState("Base Walk", "Walk");
        if (UsesArcadeSystems) StartSpawnIntro();
    }
    private void StartSpawnIntro()
    {
        StopSpawnIntroRoutine();
        spawnIntroRoutine = StartCoroutine(CoPlaySpawnIntro());
    }

    private void StopSpawnIntroRoutine()
    {
        if (spawnIntroRoutine != null)
        {
            StopCoroutine(spawnIntroRoutine);
            spawnIntroRoutine = null;
        }

        RestoreSpawnIntroBodyType();
        isSpawnIntroActive = false;
        EndSpawnIntroGateHold();
    }

    private void RestoreSpawnIntroBodyType()
    {
        if (!spawnIntroPhysicsActive) return;
        spawnIntroPhysicsActive = false;
        if (rb != null) rb.bodyType = spawnIntroOriginalBodyType;
    }

    private void BeginSpawnIntroGateHold()
    {
        if (spawnIntroGateHoldActive || GateHealth.Instance == null)
            return;

        GateHealth.Instance.BeginOpenHold();
        spawnIntroGateHoldActive = true;
    }

    private void EndSpawnIntroGateHold()
    {
        if (!spawnIntroGateHoldActive)
            return;

        spawnIntroGateHoldActive = false;
        GateHealth.Instance?.EndOpenHold();
    }

    public IEnumerator CoBoardMachineGun(Transform gatePoint, float duration)
    {
        if (gatePoint == null)
            yield break;

        isMachineGunTransferActive = true;
        isMachineGunBoarded = false;
        PrepareForMachineGunTransfer();

        Vector3 startPosition = transform.position;
        float elapsed = 0f;
        float safeDuration = Mathf.Max(0.01f, duration);
        while (elapsed < safeDuration)
        {
            elapsed += Time.deltaTime;
            transform.position = Vector3.Lerp(startPosition, gatePoint.position, Mathf.Clamp01(elapsed / safeDuration));
            yield return null;
        }

        transform.position = gatePoint.position;
        if (sr != null)
            sr.enabled = false;
        HideMachineGunChildVisuals();

        isMachineGunTransferActive = false;
        isMachineGunBoarded = true;
    }

    public IEnumerator CoExitMachineGun(float startDelay)
    {
        isMachineGunTransferActive = true;
        isMachineGunBoarded = false;

        if (startDelay > 0f)
            yield return new WaitForSeconds(startDelay);

        // Reuse the complete spawn intro so player and attached visuals share its timing.
        yield return CoPlaySpawnIntro();
        blockJumpUntilReleaseAfterMachineGunTransfer = ReadKey(KeyCode.Space);
        isMachineGunTransferActive = false;
    }

    public void CancelMachineGunTransfer()
    {
        bool hadMachineGunTransfer = isMachineGunTransferActive || isMachineGunBoarded;
        isMachineGunTransferActive = false;
        isMachineGunBoarded = false;
        blockJumpUntilReleaseAfterMachineGunTransfer = false;

        // Train initializes before Player.Awake in Arcade 1. Do not restore physics
        // before Player has cached the Rigidbody2D values from the scene.
        if (!hadMachineGunTransfer)
            return;

        EndSpawnIntroGateHold();
        RestoreAfterMachineGunTransfer();
        RestoreMachineGunChildVisuals();
    }

    private void PrepareForMachineGunTransfer()
    {
        SetSpeedJumpColliderActive(false);
        StopGroundedAttackRoutine();
        StopLandingRoutine();
        StopRageRangedGroundAttackTimer();
        EndP3AttackPhysicsLock();
        isAttacking = false;
        isLanding = false;
        hasLanded = false;
        attackQueued = false;
        p3NormalAttackQueued = false;

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.gravityScale = 0f;
        }

        Collider2D col = bodyCollider != null ? bodyCollider : GetComponent<Collider2D>();
        if (col != null)
            col.enabled = false;
    }

    private void RestoreAfterMachineGunTransfer()
    {
        RestoreSpawnIntroBodyType();
        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.gravityScale = cachedGravity;
        }

        Collider2D col = bodyCollider != null ? bodyCollider : GetComponent<Collider2D>();
        if (col != null)
            col.enabled = true;
        if (sr != null)
            sr.enabled = true;
    }

    private void HideMachineGunChildVisuals()
    {
        hiddenMachineGunChildRenderers.Clear();

        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer childRenderer = renderers[i];
            if (childRenderer == null || childRenderer.gameObject == gameObject || !childRenderer.enabled)
                continue;

            hiddenMachineGunChildRenderers.Add(childRenderer);
            childRenderer.enabled = false;
        }
    }

    private void RestoreMachineGunChildVisuals()
    {
        for (int i = 0; i < hiddenMachineGunChildRenderers.Count; i++)
        {
            Renderer childRenderer = hiddenMachineGunChildRenderers[i];
            if (childRenderer != null)
                childRenderer.enabled = true;
        }

        hiddenMachineGunChildRenderers.Clear();
    }

    private IEnumerator CoPlaySpawnIntro()
    {
        isSpawnIntroActive = true;
        SetSpeedJumpColliderActive(false);

        Collider2D col = bodyCollider != null ? bodyCollider : GetComponent<Collider2D>();
        if (rb != null)
        {
            if (!spawnIntroPhysicsActive)
            {
                spawnIntroOriginalBodyType = rb.bodyType;
                spawnIntroPhysicsActive = true;
            }
            // The intro follows collision surfaces explicitly; the solver must not push
            // a body being moved by the script through the shovel between render frames.
            rb.bodyType = RigidbodyType2D.Kinematic;
            rb.simulated = true;
            rb.linearVelocity = Vector2.zero;
            rb.gravityScale = 0f;
        }

        if (col != null)
            col.enabled = false;
        if (sr != null)
            sr.enabled = false;

        BeginSpawnIntroGateHold();

        float totalDuration = Mathf.Max(0.05f, introTotalDuration);
        float startDelay = Mathf.Max(0f, introStartDelay);
        if (startDelay > 0f)
            yield return new WaitForSeconds(startDelay);

        float gateLead = Mathf.Clamp(introGateLeadTime, 0f, totalDuration);
        if (gateLead > 0f)
            yield return new WaitForSeconds(gateLead);

        transform.position = GetSpawnIntroAppearPosition();
        if (col != null)
            col.enabled = true;
        Physics2D.SyncTransforms();
        // The gate marker is inside the train. Put the feet on its shovel before revealing the player.
        if (TryGetIntroSurfaceSnapY(Mathf.Max(0f, introGroundProbeDistance), true, out float appearY, out _))
            transform.position = new Vector3(transform.position.x, appearY, transform.position.z);
        if (sr != null)
            sr.enabled = true;
        RestoreMachineGunChildVisuals();

        ForceAnimationState("Base Walk", "Walk");

        float elapsed = gateLead;
        float travelDuration = Mathf.Max(0.01f, totalDuration - gateLead);
        float moveSpeed = Mathf.Max(Mathf.Abs(introDiagonalXSpeed),
            Mathf.Abs(gameplayX - transform.position.x) / travelDuration);
        float travelElapsed = 0f;
        float minDiagonalTime = Mathf.Max(0f, introMinDiagonalTime);
        // If the route leaves the shovel late, finish the short descent before handing back control.
        float maxDuration = totalDuration + Mathf.Max(0.25f,
            introGroundProbeDistance / Mathf.Max(1f, -introClimbYSpeed));

        while (elapsed < totalDuration || (!isGrounded && elapsed < maxDuration))
        {
            float phaseEnd = elapsed < totalDuration ? totalDuration : maxDuration;
            float dt = Mathf.Min(Time.deltaTime, phaseEnd - elapsed);
            Vector3 position = transform.position;
            position.x = Mathf.MoveTowards(position.x, gameplayX, moveSpeed * dt);
            position.y += introClimbYSpeed * dt;
            transform.position = position;
            // Ground queries must see this frame's scripted position, not the previous physics pose.
            Physics2D.SyncTransforms();
            elapsed += dt;
            travelElapsed += dt;

            bool foundSupport = TryGetIntroGroundSnapY(out float snapY, out var groundCol);
            if (foundSupport && (travelElapsed >= minDiagonalTime || groundCol.GetComponentInParent<GateShovel>() != null))
            {
                transform.position = new Vector3(transform.position.x, snapY, transform.position.z);
                Physics2D.SyncTransforms();
                isGrounded = true;
                lastGroundedTime = Time.time;
                lastGroundCol = groundCol;
                lastGroundTag = groundCol != null && TryResolveGroundSurface(groundCol, out _, out var resolvedTag)
                    ? resolvedTag
                    : groundCol != null ? groundCol.tag : null;
            }
            else
            {
                isGrounded = false;
            }

            yield return null;
        }

        transform.position = new Vector3(gameplayX, transform.position.y, transform.position.z);
        Physics2D.SyncTransforms();
        RestoreSpawnIntroBodyType();
        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.gravityScale = cachedGravity;
        }

        if (!isGrounded && TryGetGroundSurface(out var fallbackGround))
        {
            isGrounded = true;
            lastGroundedTime = Time.time;
            lastGroundCol = fallbackGround;
            lastGroundTag = fallbackGround != null ? fallbackGround.tag : null;
        }

        if (closeGateAfterIntro)
            EndSpawnIntroGateHold();

        ForceAnimationState("Base Walk", "Walk");
        isSpawnIntroActive = false;
        spawnIntroRoutine = null;
    }

    private Vector3 GetSpawnIntroAppearPosition()
    {
        GateHealth gate = GateHealth.Instance;
        if (gate != null)
        {
            Train train = gate.GetComponentInParent<Train>();
            Transform exit = train != null && train.playerBoardingPoint != null
                ? train.playerBoardingPoint
                : gate.transform;
            return new Vector3(exit.position.x, exit.position.y, transform.position.z);
        }

        return new Vector3(introAppearPosition.x, introAppearPosition.y, transform.position.z);
    }

    private bool TryGetIntroGroundSnapY(out float snappedY, out Collider2D groundCol)
    {
        // A long search may find the floor far below the shovel; it is not a walkable step.
        float stepDown = Mathf.Min(Mathf.Max(0f, introGroundProbeDistance), groundProbeDistance);
        return TryGetIntroSurfaceSnapY(stepDown, false, out snappedY, out groundCol);
    }

    private bool TryGetIntroSurfaceSnapY(float stepDown, bool shovelOnly, out float snappedY, out Collider2D groundCol)
    {
        snappedY = transform.position.y;
        groundCol = null;

        if (bodyCollider == null)
            return false;

        Bounds bounds = bodyCollider.bounds;
        const float stepUp = 0.2f;
        float startY = bounds.min.y + stepUp;
        float inset = Mathf.Min(bounds.extents.x * 0.8f, 0.2f);
        float bestTop = float.NegativeInfinity;
        bool found = false;
        var filter = new ContactFilter2D
        {
            useLayerMask = true,
            layerMask = Physics2D.DefaultRaycastLayers,
            useTriggers = false
        };

        for (int i = 0; i < 3; i++)
        {
            float x = bounds.center.x + (i == 1 ? -inset : i == 2 ? inset : 0f);
            int count = Physics2D.Raycast(new Vector2(x, startY), Vector2.down, filter,
                introGroundHits, stepUp + stepDown);
            for (int j = 0; j < count; j++)
            {
                RaycastHit2D hit = introGroundHits[j];
                introGroundHits[j] = default;
                if (hit.collider == null || hit.collider.attachedRigidbody == rb) continue;
                if (hit.distance <= 0f || hit.normal.y < MinGroundContactNormalY) continue;
                bool isShovel = hit.collider.GetComponentInParent<GateShovel>() != null;
                if (shovelOnly ? !isShovel : !isShovel && !TryResolveGroundSurface(hit.collider, out _, out _)) continue;

                // The shovel is sloped: its bounding-box top is not the surface under the feet.
                float top = hit.point.y;
                if (!found || top > bestTop)
                {
                    bestTop = top;
                    groundCol = hit.collider;
                    found = true;
                }
            }
        }

        if (!found)
            return false;

        float delta = bestTop - bounds.min.y;
        snappedY = transform.position.y + delta + Physics2D.defaultContactOffset;
        return true;
    }


    public void OnRageModeChanged(bool active)
    {
        if (!UsesArcadeSystems) return;
        isRageMode = active;
        UpdateJumpParticleEmission(currentAnim);
        if (active)
        {
            obstacleTouchCount = 0;
            activeHazardContactIds.Clear();
            StartRageSpeedEffect();
            SetAttachedRageSmokesActive(true);
        }
        else
        {
            StopRageSpeedEffect();
            SetAttachedRageSmokesActive(false);
        }

        if (animOverride != null)
            animOverride.SetRageMode(active);

        if (!active)
        {
            EndRageTransform();
            anim.Rebind();      // 🔥 애니메이터 리셋
            anim.Update(0f);
            currentAnim = "";
            ApplyLocomotionAnimation();
        }
    }
    // Flyattack만 Land로 강제 연결
    private void ForceLandFromHit()
    {
        if (isLanding) return;

        int type = CharacterType;
        bool shouldForceLand =
            (type == T1 || type == T5) &&
            currentAnim == "Flyattack";

        if (!shouldForceLand)
        {
            CancelAttackToWalk();
            return;
        }

        isLanding = true;
        isGrounded = true;
        hasLanded = false;

        switch (type)
        {
            case T1: StartLandingRoutine(P1_Land_Wrap()); break;
            case T5: StartLandingRoutine(P5_Land_Wrap()); break;
            case T2:
            case T3:
            case T4:
                CancelAttackToWalk();
                isLanding = false;
                break;
        }
    }


    private void CancelAttackToWalk()
    {
        StopGroundedAttackRoutine();
        EndP3AttackPhysicsLock();
        isAttacking = false;
        attackStateStartTime = -999f;
        hasLanded = false;
        isLanding = false;
        attackQueued = false;
        p3NormalAttackQueued = false;
        p3LastAttackEndTime = -999f;

        rb.gravityScale = cachedGravity;
        ChangeAnimation("Walk");
    }
    private IEnumerator PlayHurtAnimation()
    {
        if (isRageMode || isInvincible) yield break;

        StartDamageProtection(HurtAnimationDuration);
        

        isInHurtWindow = true;
        // 2) Hurt 재생
        ChangeAnimation("Hurt");
        SpawnBloodFx();

        // 3) Hurt 애니메이션을 0.5초 동안만 유지
        yield return new WaitForSeconds(HurtAnimationDuration);
        isInHurtWindow = false;

        if (currentAnim != "Hurt" && !IsAnimatorShowingLogicalState("Hurt"))
            yield break;

        // 4) 이후에 Walk/Jump로 정상 전환
        if (isGrounded)
        {
            ChangeAnimation("Walk");
        }
        else
        {
            // Hurt 중 접촉 흔들림으로 jumpedThisAirborne가 false로 남으면 Still에 고정될 수 있다.
            jumpedThisAirborne = true;
            ChangeAnimation("Jump");
        }
    }
    private void SpawnBloodFx()
    {
        // Do not show the hill hit effect when that hit consumes the final life.
        if (lastHitObstacleType == ObstacleType.Hill && lives <= 0)
            return;

        GameObject prefab = bloodNormal;

        switch (lastHitObstacleType)
        {
            case ObstacleType.Missile: prefab = bloodMissile; break;
            case ObstacleType.Saw:     prefab = bloodSaw; break;
            case ObstacleType.Hill:    prefab = bloodHill; break;
        }

        if (!prefab) return;

        Vector3 localPos = Vector3.zero;
        localPos.z = 0.1f;
        
        var fx = Instantiate(prefab, transform);
        fx.transform.localPosition = new Vector3(0f, 0f, -1f);

        Destroy(fx, 1.5f);
    }

    private void StartDamageProtection(float blinkDelay)
    {
        StopDamageProtection();
        isInvincible = true;
        damageProtectionRoutine = StartCoroutine(CoDamageProtection(blinkDelay));
    }

    private void StopDamageProtection()
    {
        if (damageProtectionRoutine != null)
        {
            StopCoroutine(damageProtectionRoutine);
            damageProtectionRoutine = null;
        }
        isInvincible = false;
        SetTransparent(false);
    }

    private IEnumerator CoDamageProtection(float blinkDelay)
    {
        float endTime = Time.time + DamageProtectionDuration;
        if (blinkDelay > 0f)
            yield return new WaitForSeconds(blinkDelay);

        bool transparent = true;
        while (Time.time < endTime)
        {
            SetTransparent(transparent);
            transparent = !transparent;
            yield return new WaitForSeconds(Mathf.Min(0.1f, endTime - Time.time));
        }

        SetTransparent(false);
        isInvincible = false;
        damageProtectionRoutine = null;
    }
    private void SetTransparent(bool enable)
    {
        if (sr == null) return;

        Color c = sr.color;
        c.a = enable ? 0.3f : 1f;   // 🔥 반투명 0.5
        sr.color = c;
    }

    private void AddManaForLauncher(int amount = 1)
    {
        manaCount += amount;

        if (manaCount >= manaForLauncher)
        {
            manaCount = 0;

            if (bombLauncher != null)
            {
                bombLauncher.ActivateLauncher();
            }
        }

        if (bombLauncher != null)
        {


        }
    }



    private IEnumerator P1_Land_Wrap() { yield return P1_Land(); isLanding = false; }
    private IEnumerator P3_Land_Wrap() { yield return StartCoroutine(P3_Land()); isLanding = false; }
    private IEnumerator P5_Land_Wrap() { yield return P5_Land(); isLanding = false; }

    private bool IsStompPlayerType(int type)
    {
        return type == T1 || type == T5;
    }

    private bool IsGroundSurfaceTag(string tag)
    {
        return tag == "floor" || tag == "platform" || tag == "Obstacle";
    }

    private static int GetGroundSurfacePriority(string tag)
    {
        return tag switch
        {
            "floor" => 0,
            "platform" => 1,
            "Obstacle" => 2,
            _ => int.MaxValue
        };
    }

    private bool TryResolveGroundSurface(Collider2D sourceCollider, out Collider2D resolvedCollider, out string resolvedTag)
    {
        resolvedCollider = null;
        resolvedTag = null;

        if (sourceCollider == null)
            return false;

        Transform current = sourceCollider.transform;
        while (current != null)
        {
            if (current.CompareTag("floor")) resolvedTag = "floor";
            else if (current.CompareTag("platform")) resolvedTag = "platform";
            else if (current.CompareTag("Obstacle")) resolvedTag = "Obstacle";
            if (resolvedTag != null)
            {
                resolvedCollider = sourceCollider;
                return true;
            }

            current = current.parent;
        }

        return false;
    }

    private bool RegisterGroundSurfaceCandidate(
        Collider2D sourceCollider,
        ref Collider2D bestCollider,
        ref string bestTag,
        ref bool foundFloor,
        ref bool foundPlatform)
    {
        if (!TryResolveGroundSurface(sourceCollider, out var resolvedCollider, out var resolvedTag))
            return false;

        if (resolvedTag == "floor")
            foundFloor = true;
        else if (resolvedTag == "platform")
            foundPlatform = true;

        if (bestCollider == null || GetGroundSurfacePriority(resolvedTag) < GetGroundSurfacePriority(bestTag))
        {
            bestCollider = resolvedCollider;
            bestTag = resolvedTag;
        }

        return true;
    }

    private bool TryGetGroundSurfaceFromContacts(out Collider2D groundCol, out string groundTag)
    {
        groundCol = null;
        groundTag = null;

        if (bodyCollider == null)
            return false;

        bool foundFloor = false;
        bool foundPlatform = false;

        int contactCount = bodyCollider.GetContacts(groundContactPoints);
        for (int i = 0; i < contactCount; i++)
        {
            ContactPoint2D contactPoint = groundContactPoints[i];
            groundContactPoints[i] = default;

            if (contactPoint.normal.y < MinGroundContactNormalY)
                continue;

            Collider2D contact = contactPoint.collider;
            if (contact == null || contact == bodyCollider)
                continue;

            RegisterGroundSurfaceCandidate(contact, ref groundCol, ref groundTag, ref foundFloor, ref foundPlatform);
        }

        return groundCol != null;
    }

    private bool HasSupportGroundContact(Collision2D collision)
    {
        if (collision == null)
            return false;

        int contactCount = collision.contactCount;
        for (int i = 0; i < contactCount; i++)
        {
            ContactPoint2D contact = collision.GetContact(i);
            if (contact.normal.y >= MinGroundContactNormalY)
                return true;
        }

        return false;
    }

    private bool IsStandingOnGround()
    {
        return TryGetGroundSurface(out _);
    }

    private bool TryGetGroundSurface(out Collider2D groundCol)
    {
        return TryGetGroundSurface(out groundCol, out _, out _);
    }

    private bool TryGetGroundSurface(out Collider2D groundCol, out string groundTag, out bool touchingFloorAndPlatform)
    {
        groundCol = null;
        groundTag = null;
        touchingFloorAndPlatform = false;
        if (bodyCollider == null) return false;

        Bounds bounds = bodyCollider.bounds;
        float y = bounds.min.y + 0.02f;
        float inset = Mathf.Min(bounds.extents.x * 0.8f, 0.2f);
        bool foundFloor = false;
        bool foundPlatform = false;

        for (int i = 0; i < 3; i++)
        {
            float x = bounds.center.x + (i == 1 ? -inset : i == 2 ? inset : 0f);
            RaycastHit2D hit = Physics2D.Raycast(new Vector2(x, y), Vector2.down, groundProbeDistance);
            if (hit.collider == null || hit.collider == bodyCollider) continue;
            RegisterGroundSurfaceCandidate(hit.collider, ref groundCol, ref groundTag, ref foundFloor, ref foundPlatform);
        }

        Vector2 overlapSize = new Vector2(Mathf.Max(0.05f, bounds.size.x - 0.04f), groundOverlapHeight);
        Vector2 overlapCenter = new Vector2(bounds.center.x, bounds.min.y - overlapSize.y * 0.5f);
        ContactFilter2D groundFilter = new ContactFilter2D
        {
            useLayerMask = true,
            layerMask = Physics2D.DefaultRaycastLayers,
            useTriggers = Physics2D.queriesHitTriggers
        };
        int overlapCount = Physics2D.OverlapBox(overlapCenter, overlapSize, 0f, groundFilter, groundOverlapResults);
        for (int i = 0; i < overlapCount; i++)
        {
            Collider2D overlap = groundOverlapResults[i];
            groundOverlapResults[i] = null;

            if (overlap == null || overlap == bodyCollider) continue;
            RegisterGroundSurfaceCandidate(overlap, ref groundCol, ref groundTag, ref foundFloor, ref foundPlatform);
        }

        if (TryGetGroundSurfaceFromContacts(out var contactGroundCol, out var contactGroundTag))
        {
            RegisterGroundSurfaceCandidate(contactGroundCol, ref groundCol, ref groundTag, ref foundFloor, ref foundPlatform);
            if (contactGroundTag == "floor")
                foundFloor = true;
            else if (contactGroundTag == "platform")
                foundPlatform = true;
        }

        touchingFloorAndPlatform = foundFloor && foundPlatform;
        return groundCol != null;
    }

    private void SyncGroundedState()
    {
        if (bodyCollider == null || rb == null || isDead) return;

        bool risingFromJump = Time.time - lastJumpTime < 0.08f && rb.linearVelocity.y > 0.05f;
        if (risingFromJump) return;

        bool wasGrounded = isGrounded;
        bool groundedNow = TryGetGroundSurface(out var groundCol, out var groundTag, out var touchingFloorAndPlatform);
        if (groundedNow)
        {
            if (!wasGrounded)
                lastGroundedTime = Time.time;
            isGrounded = true;
            ungroundedCandidateTime = -999f;
            jumpedThisAirborne = false;
            if (groundCol != null)
            {
                lastGroundCol = groundCol;
                lastGroundTag = !string.IsNullOrEmpty(groundTag)
                    ? groundTag
                    : TryResolveGroundSurface(groundCol, out _, out var resolvedTag) ? resolvedTag : groundCol.tag;
            }
        }
        else
        {
            bool canUseGroundGrace =
                wasGrounded &&
                !jumpedThisAirborne &&
                rb.linearVelocity.y <= 0.05f;

            if (canUseGroundGrace)
            {
                if (ungroundedCandidateTime < 0f)
                    ungroundedCandidateTime = Time.time;

                if (Time.time - ungroundedCandidateTime < groundedLossGraceTime)
                    return;
            }

            isGrounded = false;
        }
    }

    private string GetAirborneAnimationTrigger()
    {
        if (isRageMode)
            return "Jump";

        if (IsSpeedPhaseAnimationActive)
            return "Jump";

        if (!isGrounded && !jumpedThisAirborne)
            return "Still";

        return "Jump";
    }

    private void RecoverStuckGroundAttack()
    {
        if (!HasCharacterContext || rb == null) return;

        int t = CharacterType;
        if (!IsStompPlayerType(t)) return;
        if (!isAttacking || !IsFlyattackStateActive()) return;
        if (IsStompFlyattackProtected()) return;

        bool groundedNow = isGrounded || IsStandingOnGround();
        if (!groundedNow) return;

        float groundedFor = Time.time - lastGroundedTime;
        float attackFor = Time.time - attackStateStartTime;

        if (!isLanding && !hasLanded && groundedFor >= 0.02f && attackFor >= 0.05f)
        {
            HandleLandSequencing();
            return;
        }

        if (groundedFor >= 0.35f && Mathf.Abs(rb.linearVelocity.y) <= 0.05f)
        {
            CancelAttackToWalk();
        }
    }

    private void RecoverGroundedStompState()
    {
        if (!HasCharacterContext || rb == null) return;

        int t = CharacterType;
        if (!IsStompPlayerType(t)) return;
        if (IsStompFlyattackProtected()) return;

        bool groundedNow = isGrounded || IsStandingOnGround();
        if (!groundedNow) return;

        // Resolve an unhandled stomp impact before the stuck-pose fallback clears it.
        if (isAttacking && !isLanding && !hasLanded && IsFlyattackStateActive())
        {
            isGrounded = true;
            HandleLandSequencing();
            return;
        }

        float groundedFor = Time.time - lastGroundedTime;
        float verticalSpeed = Mathf.Abs(rb.linearVelocity.y);
        float attackFor = attackStateStartTime > -999f
            ? Time.time - attackStateStartTime
            : 0f;

        bool stuckLanding =
            isLanding &&
            groundedFor >= 0.2f &&
            verticalSpeed <= 0.05f;

        bool stuckAirAttack =
            isAttacking &&
            (currentAnim == "Jump" || currentAnim == "Flyattack") &&
            groundedFor >= 0.12f &&
            verticalSpeed <= 0.05f;

        bool groundedJumpPoseOnly =
            !isAttacking &&
            !isLanding &&
            currentAnim == "Jump" &&
            groundedFor >= 0.12f &&
            verticalSpeed <= 0.05f;

        bool groundedFlyattackPoseOnly =
            !isAttacking &&
            !isLanding &&
            IsFlyattackStateActive() &&
            groundedFor >= 0.12f &&
            verticalSpeed <= 0.05f;

        bool stuckGroundAttack =
            currentAnim == "Attack" &&
            groundedFor >= 0.12f &&
            verticalSpeed <= 0.05f &&
            attackFor >= fireRecovery + 0.05f;

        if (!stuckLanding && !stuckAirAttack && !groundedJumpPoseOnly && !groundedFlyattackPoseOnly && !stuckGroundAttack)
            return;

        StopGroundedAttackRoutine();
        StopRangedFlyattackLatch();
        StopRageRangedGroundAttackTimer();
        EndP3AttackPhysicsLock();

        isGrounded = true;
        isAttacking = false;
        isLanding = false;
        hasLanded = false;
        attackQueued = false;
        p3NormalAttackQueued = false;
        resumeStompAttackAfterJumpObstacle = false;
        attackStateStartTime = -999f;

        ForceAnimationState("Base Walk", "Walk");
    }

    private bool IsStompFlyattackProtected()
    {
        if (Time.time > flyattackProtectedUntil)
            return false;

        if (!HasCharacterContext)
            return false;

        int t = CharacterType;
        if (!IsStompPlayerType(t))
            return false;

        return IsFlyattackStateActive() || currentAnim == "Jump";
    }

    private GameObject SpawnWithPool(GameObject prefab, string tag, Vector3 pos, Quaternion rot, out bool spawnedFromPool, int initialSize = 0)
    {
        spawnedFromPool = false;
        if (prefab == null) return null;

        string resolvedTag = tag;
        if (useEffectPool && ObjectPool.Instance != null && !string.IsNullOrEmpty(tag))
        {
            resolvedTag = ResolvePoolTag(tag);
            if (!ObjectPool.Instance.HasPool(resolvedTag))
                ObjectPool.Instance.RegisterPool(resolvedTag, prefab, initialSize);

            if (ObjectPool.Instance.HasPool(resolvedTag))
            {
                var pooled = ObjectPool.Instance.SpawnFromPool(resolvedTag, pos, rot);
                if (pooled != null)
                {
                    spawnedFromPool = true;
                    return pooled;
                }
            }
        }

        return Instantiate(prefab, pos, rot);
    }

    private string ResolvePoolTag(string tag)
    {
        if (ObjectPool.Instance == null || string.IsNullOrEmpty(tag)) return tag;
        if (ObjectPool.Instance.HasPool(tag)) return tag;

        // 흔한 오탈자 보정
        if (tag == "Lightning" && ObjectPool.Instance.HasPool("Lightening")) return "Lightening";
        if (tag == "Lightening" && ObjectPool.Instance.HasPool("Lightning")) return "Lightning";

        var defs = ObjectPool.Instance.pools;
        if (defs == null) return tag;

        for (int i = 0; i < defs.Count; i++)
        {
            var p = defs[i];
            if (p == null || string.IsNullOrEmpty(p.tag)) continue;
            if (string.Equals(p.tag, tag, System.StringComparison.OrdinalIgnoreCase))
                return p.tag;
        }
        return tag;
    }

    private GameObject SpawnP1RageAttackSmoke(Vector3 pos)
    {
        GameObject smoke = SpawnSmokeFromPrefab(rage1SmokePrefab, pos, rage1SmokePoolTag);
        if (smoke != null)
        {
            ConfigureRageSmokeHitbox(smoke, 1);
            TriggerReducedRageSmokeShake();
        }

        return smoke;
    }

    private GameObject SpawnP5RageAttackSmokes(Vector3 pos)
    {
        GameObject primary = SpawnSmokeFromPrefab(rageAttackSmokePrefab, pos, rageAttackSmokePoolTag);
        ConfigureRageSmokeHitbox(primary, stats.attack);

        GameObject secondary = rageAttackSmokePrefabSecondary != rageAttackSmokePrefab
            ? SpawnSmokeFromPrefab(rageAttackSmokePrefabSecondary, pos, rageAttackSmokePoolTagSecondary)
            : null;

        if (primary != null || secondary != null)
            TriggerReducedRageSmokeShake();

        return primary;
    }

    private void ConfigureRageSmokeHitbox(GameObject smoke, int damage)
    {
        if (smoke == null || !smoke.TryGetComponent<Hitbox>(out var hitbox)) return;

        hitbox.damage = damage;
        hitbox.SetOwner(this);
        hitbox.ItemBossAttackId = itemBossAttackId;
    }

    private GameObject SpawnSmokeFromPrefab(GameObject prefab, Vector3 pos, string poolTag)
    {
        bool fromPool;
        var go = SpawnWithPool(prefab, poolTag, pos, Quaternion.identity, out fromPool, 8);
        if (go == null) return null;

        go.transform.position = new Vector3(pos.x, pos.y, -0.5f);
        go.transform.rotation = Quaternion.identity;
        go.transform.localScale = prefab.transform.localScale;

        var mover = go.GetComponent<SmokeMover>();
        if (mover != null)
            mover.ConfigurePooling(fromPool, poolTag);

        // ObjectPool already rebinds and evaluates its cached Animators once.
        if (!fromPool) RestartAnimatorFromBeginning(go);

        return go;
    }

    private bool TrySpawnRageOneShotEffect(
        ref GameObject activeEffect,
        GameObject prefab,
        string poolTag,
        Vector3 position,
        int initialSize,
        ref bool nextAnimationIsSecond,
        System.Action<GameObject, bool> onSpawned = null)
    {
        if (prefab == null)
            return false;

        if (activeEffect != null)
        {
            if (activeEffect.activeInHierarchy)
                return false;

            activeEffect = null;
        }

        bool fromPool;
        GameObject spawned = SpawnWithPool(prefab, poolTag, position, Quaternion.identity, out fromPool, initialSize);
        if (spawned == null)
            return false;

        activeEffect = spawned;
        onSpawned?.Invoke(spawned, fromPool);
        var lightning = spawned.GetComponent<ZigzagLightning>();
        if (lightning != null)
        {
            lightning.SetOwner(this);
            lightning.ItemBossAttackId = itemBossAttackId;
            lightning.PlayAttackAnimation(nextAnimationIsSecond);
        }
        nextAnimationIsSecond = !nextAnimationIsSecond;
        return true;
    }

    private GameObject SpawnP3RageSmokeInstance(Vector3 pos)
    {
        if (rage3SmokePrefab == null)
            return null;

        var go = Instantiate(rage3SmokePrefab, pos, Quaternion.identity);
        if (go == null)
            return null;

        var mover = go.GetComponent<SmokeMover>();
        if (mover != null)
            mover.ConfigurePooling(false, string.Empty);

        RestartAnimatorFromBeginning(go);

        var zig = go.GetComponent<ZigzagLightning>();
        if (zig != null)
        {
            zig.ConfigurePooling(false, string.Empty);
            zig.SetOwner(this);
            zig.ItemBossAttackId = itemBossAttackId;

            float clipLength = GetPrimaryAnimatorClipLength(go);
            if (clipLength > zig.life)
                zig.ActivateDamageHitbox(zig.damage, clipLength, false, string.Empty);
        }

        return go;
    }

    private float GetPrimaryAnimatorClipLength(GameObject target)
    {
        if (target == null)
            return 0f;

        var animator = target.GetComponent<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null)
            return 0f;

        var clips = animator.runtimeAnimatorController.animationClips;
        if (clips == null || clips.Length == 0)
            return 0f;

        float maxLength = 0f;
        for (int i = 0; i < clips.Length; i++)
        {
            var clip = clips[i];
            if (clip != null && clip.length > maxLength)
                maxLength = clip.length;
        }

        return maxLength;
    }

    private void RestartAnimatorFromBeginning(GameObject target)
    {
        if (target == null)
            return;

        var animator = target.GetComponent<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        animator.Rebind();
        animator.Update(0f);
        animator.Play(0, 0, 0f);
        animator.Update(0f);
    }

    private void StartRageSpeedEffect()
    {
        if (speedEffectPrefab == null) return;
        nextSpeedEffectSpawnTime = Time.time;
    }

    private void SyncSonicBoom()
    {
        int index = Mathf.Clamp(CharacterType, 1, 5) - 1;
        GameObject prefab = sonicBoomPrefabs != null && index < sonicBoomPrefabs.Length
            ? sonicBoomPrefabs[index] : null;
        if (prefab == null || !CanUseSpeedPhaseJumpAnimation || !CanPresentSpeedPhaseTransition ||
            currentAnim != "Jump" || isAttacking || isLanding || anim == null || !anim.isActiveAndEnabled ||
            speedPhaseTransition != SpeedPhaseTransition.None || Time.timeScale <= 0f ||
            RageTransformFreezeController.ShouldSkipGameplayFrame() ||
            (GameData.Instance != null && !GameData.Instance.CanSpawnSpeedEffects()))
        {
            HideSonicBoom();
            return;
        }

        // Use the destination during blends so leaving the speed pose hides the effect immediately.
        AnimatorStateInfo state = anim.IsInTransition(0)
            ? anim.GetNextAnimatorStateInfo(0) : anim.GetCurrentAnimatorStateInfo(0);
        if (!IsSpeedAirState(state))
        {
            HideSonicBoom();
            return;
        }

        if (activeSonicBoom == null || activeSonicBoomPrefab != prefab)
        {
            if (activeSonicBoom != null)
            {
                activeSonicBoom.SetActive(false);
                Destroy(activeSonicBoom);
            }
            // Keep one child instance per player and reuse it across jumps and obstacle recovery.
            activeSonicBoom = Instantiate(prefab, transform, false);
            activeSonicBoomPrefab = prefab;
        }

        activeSonicBoom.transform.localPosition = sonicBoomLocalOffset;
        if (!activeSonicBoom.activeSelf)
            activeSonicBoom.SetActive(true);
    }

    private void HideSonicBoom()
    {
        if (activeSonicBoom != null && activeSonicBoom.activeSelf)
            activeSonicBoom.SetActive(false);
    }

    private void TrySpawnRunningSmoke()
    {
        if (!CanSpawnRunningSmoke())
        {
            ClearRunningSmokeImmediate();
            return;
        }

        if (activeRunningSmoke != null && activeRunningSmoke.activeInHierarchy)
            return;

        activeRunningSmoke = SpawnRunningSmokeOnce();
    }

    private bool CanSpawnRunningSmoke()
    {
        if (isDead || runningSmokePrefab == null || !isGrounded)
            return false;

        if (lastGroundTag != "floor" && lastGroundTag != "platform")
            return false;

        if (!UsesArcadeSystems || GameData.Instance == null)
            return true;

        float currentMult = GameData.Instance.GetStageSpeedMult();
        float normalMult = GameData.Instance.GetStageSpeedMultIgnoringObstacleSlowdown();
        if (currentMult <= 0f || normalMult <= 0f)
            return false;

        return currentMult >= normalMult - 0.01f;
    }

    private GameObject SpawnRunningSmokeOnce()
    {
        Vector3 spawnPos = transform.TransformPoint(runningSmokeLocalOffset);
        GameObject smoke = SpawnSmokeFromPrefab(runningSmokePrefab, spawnPos, runningSmokePoolTag);
        ApplyRunningSmokePlayback(smoke);
        return smoke;
    }

    private void SyncRunningSmoke()
    {
        if (activeRunningSmoke == null || !activeRunningSmoke.activeInHierarchy)
        {
            activeRunningSmoke = null;
            return;
        }

        activeRunningSmoke.transform.position = transform.TransformPoint(runningSmokeLocalOffset);
        ApplyRunningSmokePlayback(activeRunningSmoke);
    }

    private void ApplyRunningSmokePlayback(GameObject smoke)
    {
        if (smoke == null)
            return;

        Animator smokeAnimator = smoke.GetComponent<Animator>();
        if (smokeAnimator == null)
            return;

        smokeAnimator.speed = isRageMode
            ? Mathf.Max(0f, runningSmokeRageSpeed)
            : Mathf.Max(0f, runningSmokeNormalSpeed);
    }

    private void ClearRunningSmokeImmediate()
    {
        if (activeRunningSmoke == null)
            return;

        if (activeRunningSmoke.activeInHierarchy)
        {
            if (ObjectPool.Instance != null &&
                !string.IsNullOrEmpty(runningSmokePoolTag) &&
                ObjectPool.Instance.HasPool(runningSmokePoolTag))
            {
                ObjectPool.Instance.ReturnToPool(runningSmokePoolTag, activeRunningSmoke);
            }
            else
            {
                Destroy(activeRunningSmoke);
            }
        }

        activeRunningSmoke = null;
    }

    private void TrySpawnRageSpeedEffect()
    {
        if (!isRageMode || speedEffectPrefab == null) return;
        if (GameData.Instance != null && !GameData.Instance.CanSpawnSpeedEffects()) return;

        if (nextSpeedEffectSpawnTime < 0f)
            nextSpeedEffectSpawnTime = Time.time;

        if (Time.time < nextSpeedEffectSpawnTime)
            return;

        nextSpeedEffectSpawnTime = Time.time + Mathf.Max(0.01f, speedEffectSpawnInterval);
        SpawnRageSpeedEffectOnce();
    }

    private void SpawnRageSpeedEffectOnce()
    {
        for (int i = activeRageSpeedEffects.Count - 1; i >= 0; i--)
            if (activeRageSpeedEffects[i] == null || !activeRageSpeedEffects[i].gameObject.activeInHierarchy)
                activeRageSpeedEffects.RemoveAt(i);

        SpawnSpeedEffectWave(speedEffectPrefab, speedEffectPoolTag, activeRageSpeedEffects);
    }

    internal void PrepareSpeedEffectPool(GameObject prefab, string poolTag, float moveSpeed, float? waveSpacing = null)
    {
        if (!useEffectPool || ObjectPool.Instance == null || prefab == null || speedEffectSpawnWorldPositions == null)
            return;

        float normalMultiplier = GameData.Instance != null
            ? GameData.Instance.GetStageSpeedMultIgnoringObstacleSlowdown() : 1f;
        if (!(normalMultiplier > 0f) || float.IsInfinity(normalMultiplier))
            normalMultiplier = 1f;
        // Preparing against the unaccelerated speed also covers the longer travel after rage ends.
        float velocity = Mathf.Max(0.01f, moveSpeed * Mathf.Min(1f, normalMultiplier));
        float interval = Mathf.Max(0.01f, speedEffectSpawnInterval);
        float spacing = Mathf.Max(0.01f, waveSpacing ?? velocity * interval);
        int size = 0;
        foreach (Vector2 position in speedEffectSpawnWorldPositions)
        {
            float distance = Mathf.Max(0f, position.x - speedEffectDespawnX);
            size += Mathf.CeilToInt(Mathf.Min(128f, distance / spacing)) + 2;
        }
        PrewarmPool(poolTag, prefab, Mathf.Clamp(size, 4, 128));
    }

    // Speed-phase effects use the same positions, movement settings and pooling path as rage effects.
    public void SpawnSpeedEffectWave(GameObject effectPrefab, string effectPoolTag, List<speedEffect> spawnedEffects = null,
        float? moveSpeedOverride = null)
    {
        if (effectPrefab == null || speedEffectSpawnWorldPositions == null || speedEffectSpawnWorldPositions.Length == 0)
            return;

        for (int i = 0; i < speedEffectSpawnWorldPositions.Length; i++)
        {
            Vector2 spawnWorldPos = speedEffectSpawnWorldPositions[i];
            Vector3 spawnPos = new Vector3(spawnWorldPos.x, spawnWorldPos.y, effectPrefab.transform.position.z);

            bool fromPool;
            var go = SpawnWithPool(effectPrefab, effectPoolTag, spawnPos, Quaternion.identity, out fromPool, 4);
            if (go == null) continue;

            Vector3 pos = go.transform.position;
            pos.x = spawnWorldPos.x;
            pos.y = spawnWorldPos.y;
            go.transform.position = pos;
            go.transform.rotation = Quaternion.identity;
            go.transform.localScale = effectPrefab.transform.localScale;

            var effect = go.GetComponent<speedEffect>();
            if (effect == null)
                effect = go.AddComponent<speedEffect>();

            effect.Configure(moveSpeedOverride ?? speedEffectMoveSpeed, spawnWorldPos, speedEffectDespawnX, fromPool, effectPoolTag);
            if (spawnedEffects != null && !spawnedEffects.Contains(effect))
                spawnedEffects.Add(effect);
        }
    }

    private void StopRageSpeedEffect(bool despawnExisting = false)
    {
        nextSpeedEffectSpawnTime = -1f;

        foreach (speedEffect effect in activeRageSpeedEffects)
        {
            if (effect == null || !effect.gameObject.activeInHierarchy)
                continue;
            if (despawnExisting)
            {
                effect.gameObject.SetActive(false);
                effect.DespawnNow();
            }
            else
            {
                effect.FadeOut(speedEffectFadeDuration);
            }
        }

        if (!despawnExisting)
            return;

        activeRageSpeedEffects.Clear();
        if (ObjectPool.Instance != null && !string.IsNullOrEmpty(speedEffectPoolTag) && ObjectPool.Instance.HasPool(speedEffectPoolTag))
        {
            ObjectPool.Instance.ReturnAllActive(speedEffectPoolTag);
        }
    }

    private void BeginItemBossAttack() => itemBossAttackId = isRageMode ? ++nextItemBossAttackId : 0;

    private GameObject SpawnMeleeHitbox(GameObject normalPrefab, string normalTag, GameObject ragePrefab, string rageTag)
    {
        return isRageMode
            ? SpawnHitboxFromPool(ragePrefab, rageTag, transform.position)
            : SpawnHitboxFromPool(normalPrefab, normalTag, transform.position);
    }

    protected GameObject SpawnHitboxFromPool(GameObject prefab, string tag, Vector3 pos)
    {
        bool fromPool;
        var go = SpawnWithPool(prefab, tag, pos, Quaternion.identity, out fromPool, 8);
        if (go == null) return null;

        go.transform.position = pos;
        go.transform.rotation = Quaternion.identity;
        go.transform.localScale = prefab.transform.localScale;
        var collider = go.GetComponent<Collider2D>();
        if (collider != null && prefab.TryGetComponent<Collider2D>(out var prefabCollider))
            collider.enabled = prefabCollider.enabled;

        var hb = go.GetComponent<Hitbox>();
        if (hb != null)
        {
            hb.ConfigurePooling(fromPool, tag);
            hb.SetOwner(this);
            hb.ItemBossAttackId = itemBossAttackId;
        }

        return go;
    }

    private void SetupRageTransformCollider()
    {
        if (rageTransformColliderObj != null) return;

        rageTransformColliderObj = new GameObject("RageTransformCollider");
        rageTransformColliderObj.transform.SetParent(transform, false);
        rageTransformColliderObj.transform.localPosition = Vector3.zero;

        rageTransformBox = rageTransformColliderObj.AddComponent<BoxCollider2D>();
        rageTransformBox.isTrigger = true;
        ApplyRageTransformColliderShape();

        rageTransformHitbox = rageTransformColliderObj.AddComponent<Hitbox>();
        rageTransformHitbox.lifeTime = 0.5f;
        rageTransformHitbox.ConfigurePooling(false, "");
        rageTransformHitbox.SetAutoDespawnOnEnable(false);
        rageTransformHitbox.SetOwner(this, countsAsAttack: false);

        rageTransformColliderObj.SetActive(false);
    }

    private void ApplyRageTransformColliderShape()
    {
        if (rageTransformBox == null)
            return;

        rageTransformBox.size = rageTransformHitboxSize;
        rageTransformBox.offset = rageTransformHitboxOffset;
    }

    private void EnsureEffectPoolTagIsolation()
    {
        if (string.IsNullOrEmpty(lightningPoolTag))
            lightningPoolTag = "P4LightningNormal";
        if (string.IsNullOrEmpty(p4RageLightningPoolTag))
            p4RageLightningPoolTag = "P4LightningRage";
        if (string.IsNullOrEmpty(p2ProjectileSmokePoolTag))
            p2ProjectileSmokePoolTag = "P2ProjectileSmoke";
        if (string.IsNullOrEmpty(rage24SmokePoolTag))
            rage24SmokePoolTag = "P24RageSmoke";
        if (string.IsNullOrEmpty(rage1SmokePoolTag))
            rage1SmokePoolTag = "P1RageSmoke";
        if (string.IsNullOrEmpty(rage3SmokePoolTag))
            rage3SmokePoolTag = "P3RageSmoke";
        if (string.IsNullOrEmpty(rageSmokePoolTag))
            rageSmokePoolTag = "TransformRageSmoke";
        if (string.IsNullOrEmpty(rageSmokePoolTagSecondary))
            rageSmokePoolTagSecondary = rageSmokePoolTag;
        if (rageSmokePrefabSecondary != null &&
            rageSmokePrefabSecondary != rageSmokePrefab &&
            rageSmokePoolTagSecondary == rageSmokePoolTag)
        {
            rageSmokePoolTagSecondary = rageSmokePoolTag + "_Secondary";
        }
        if (string.IsNullOrEmpty(rageAttackSmokePoolTag))
            rageAttackSmokePoolTag = "P5RageAttackSmoke";
        if (string.IsNullOrEmpty(rageAttackSmokePoolTagSecondary))
            rageAttackSmokePoolTagSecondary = rageAttackSmokePoolTag;
        if (rageAttackSmokePrefabSecondary != null &&
            rageAttackSmokePrefabSecondary != rageAttackSmokePrefab &&
            rageAttackSmokePoolTagSecondary == rageAttackSmokePoolTag)
        {
            rageAttackSmokePoolTagSecondary = rageAttackSmokePoolTag + "_Secondary";
        }
        if (string.IsNullOrEmpty(floorSmokePoolTag))
            floorSmokePoolTag = "FloorSmoke";
        if (string.IsNullOrEmpty(speedEffectPoolTag))
            speedEffectPoolTag = "SpeedEffect";
        if (string.IsNullOrEmpty(runningSmokePoolTag))
            runningSmokePoolTag = "RunningSmoke";

        // 기본 스모크(P1/P2 일반)가 미사일과 같은 "Smoke" 풀을 쓰면 잘못된 프리팹이 재사용될 수 있다.
        if (smokeEffectPrefab != null)
        {
            var mover = smokeEffectPrefab.GetComponent<SmokeMover>();
            if (mover != null && !string.IsNullOrEmpty(mover.PoolTag) && mover.PoolTag != "Smoke")
                smokePoolTag = mover.PoolTag;
            else if (string.IsNullOrEmpty(smokePoolTag) || smokePoolTag == "Smoke")
                smokePoolTag = "Smoke_P1";
        }

        // 노멀/분노 번개가 같은 풀 태그를 쓰면 프리팹이 섞여서 오동작한다.
        if (lightningPoolTag == p4RageLightningPoolTag)
            p4RageLightningPoolTag = lightningPoolTag + "_Rage";

        // P4 더미공이 일반 ProjectileBall 풀 태그를 쓰면 실제 프리팹이 섞일 수 있다.
        if (dummyProjectilePoolTag == projectilePoolTag)
            dummyProjectilePoolTag = projectilePoolTag + "_DummyP4";

        // P2 바닥 스모크는 기본 Smoke 풀과 분리해 미사일 스모크 오염을 방지한다.
        if (p2ProjectileSmokePoolTag == smokePoolTag)
            p2ProjectileSmokePoolTag = smokePoolTag + "_P2Ball";

        // P3 스모크는 프리팹에 지정된 전용 poolTag를 우선 사용
        if (smokeEffectPrefabP3 != null)
        {
            var mover = smokeEffectPrefabP3.GetComponent<SmokeMover>();
            if (mover != null && !string.IsNullOrEmpty(mover.PoolTag))
                smokeP3PoolTag = mover.PoolTag;
            else if (smokeP3PoolTag == smokePoolTag)
                smokeP3PoolTag = smokePoolTag + "_P3";
        }

        // P4 스모크는 프리팹에 지정된 전용 poolTag를 우선 사용
        if (smokeEffectPrefabP4 != null)
        {
            var mover = smokeEffectPrefabP4.GetComponent<SmokeMover>();
            if (mover != null && !string.IsNullOrEmpty(mover.PoolTag))
                smokeP4PoolTag = mover.PoolTag;
            else if (smokeP4PoolTag == smokePoolTag)
                smokeP4PoolTag = smokePoolTag + "_P4";
        }

        // P5 스모크도 기본 Smoke 풀과 분리해 미사일 스모크 오염을 방지한다.
        if (smokeEffectPrefabP5 != null)
        {
            var mover = smokeEffectPrefabP5.GetComponent<SmokeMover>();
            if (mover != null && !string.IsNullOrEmpty(mover.PoolTag))
                smokeP5PoolTag = mover.PoolTag;
            else if (smokeP5PoolTag == smokePoolTag)
                smokeP5PoolTag = smokePoolTag + "_P5";
        }

        if (rageAttackSmokePrefab != null)
        {
            var mover = rageAttackSmokePrefab.GetComponent<SmokeMover>();
            if (mover != null && !string.IsNullOrEmpty(mover.PoolTag))
                rageAttackSmokePoolTag = mover.PoolTag;
        }

        if (rageAttackSmokePrefabSecondary != null)
        {
            var mover = rageAttackSmokePrefabSecondary.GetComponent<SmokeMover>();
            if (mover != null && !string.IsNullOrEmpty(mover.PoolTag))
                rageAttackSmokePoolTagSecondary = mover.PoolTag;
            else if (rageAttackSmokePoolTagSecondary == rageAttackSmokePoolTag)
                rageAttackSmokePoolTagSecondary = rageAttackSmokePoolTag + "_Secondary";
        }

        if (floorSmokePrefab != null)
        {
            var mover = floorSmokePrefab.GetComponent<SmokeMover>();
            if (mover != null && !string.IsNullOrEmpty(mover.PoolTag))
                floorSmokePoolTag = mover.PoolTag;
        }
    }

    private void PrewarmEffectPools()
    {
        if (effectPoolsPrewarmed) return;
        if (!useEffectPool || ObjectPool.Instance == null) return;

        EnsureEffectPoolTagIsolation();

        PrewarmPool(projectilePoolTag, projectilePrefab ? projectilePrefab.gameObject : null, 24);

        GameObject projectileHitbox = projectilePrefab != null ? projectilePrefab.hitboxPrefab : null;
        PrewarmPool("ProjectileHitbox", projectileHitbox, 24);

        PrewarmPool(lightningPoolTag, lightningPrefab ? lightningPrefab.gameObject : null, 16);
        PrewarmPool(p4RageLightningPoolTag, p4RageLightningPrefab, 12);
        PrewarmPool(dummyProjectilePoolTag, dummySmokeBallPrefab ? dummySmokeBallPrefab.gameObject : null, 12);
        PrewarmPool(hitboxP1PoolTag, hitboxPrefabP1, 12);
        PrewarmPool(hitboxP3PoolTag, hitboxPrefabP3, 12);
        PrewarmPool(hitboxP5PoolTag, hitboxPrefabP5, 12);
        PrewarmPool(p1RageHitboxPoolTag, p1RageHitboxPrefab, 8);
        PrewarmPool(p3RageLandingHitboxPoolTag, p3RageLandingHitboxPrefab, 8);
        PrewarmPool(p2RageLaserPoolTag, p2RageLaserPrefab, 6);

        PrewarmPool(p2ProjectileSmokePoolTag, smokeEffectPrefab, 12);
        PrewarmPool(smokePoolTag, smokeEffectPrefab, 12);
        PrewarmPool(smokeP3PoolTag, smokeEffectPrefabP3, 12);
        PrewarmPool(smokeP4PoolTag, smokeEffectPrefabP4, 12);
        PrewarmPool(smokeP5PoolTag, smokeEffectPrefabP5, 12);
        PrewarmPool(floorSmokePoolTag, floorSmokePrefab, 12);
        PrewarmPool(rage24SmokePoolTag, rage24SmokePrefab, 12);
        PrewarmPool(rage1SmokePoolTag, rage1SmokePrefab, 12);
        PrewarmPool(rage3SmokePoolTag, rage3SmokePrefab, 12);
        int rageTransformSmokePoolSize = rageSmokePrefabSecondary == null && rageSmokePoolTagSecondary == rageSmokePoolTag
            ? 16
            : 8;
        PrewarmPool(rageSmokePoolTag, rageSmokePrefab, rageTransformSmokePoolSize);
        if (rageSmokePrefabSecondary != null || rageSmokePoolTagSecondary != rageSmokePoolTag)
        {
            GameObject secondaryPrefab = rageSmokePrefabSecondary != null ? rageSmokePrefabSecondary : rageSmokePrefab;
            PrewarmPool(rageSmokePoolTagSecondary, secondaryPrefab, 8);
        }
        PrewarmPool(rageAttackSmokePoolTag, rageAttackSmokePrefab, 8);
        if (rageAttackSmokePrefabSecondary != null || rageAttackSmokePoolTagSecondary != rageAttackSmokePoolTag)
        {
            GameObject secondaryPrefab = rageAttackSmokePrefabSecondary != null ? rageAttackSmokePrefabSecondary : rageAttackSmokePrefab;
            PrewarmPool(rageAttackSmokePoolTagSecondary, secondaryPrefab, 8);
        }
        PrewarmPool(runningSmokePoolTag, runningSmokePrefab, 12);
        PrepareSpeedEffectPool(speedEffectPrefab, speedEffectPoolTag, speedEffectMoveSpeed);

        effectPoolsPrewarmed = true;
    }

    private void PrewarmPool(string tag, GameObject prefab, int size)
    {
        if (!UsesArcadeSystems && (tag == p4RageLightningPoolTag || tag == p2RageLaserPoolTag ||
            tag == p1RageHitboxPoolTag || tag == p3RageLandingHitboxPoolTag ||
            tag == rage24SmokePoolTag || tag == rage1SmokePoolTag || tag == rage3SmokePoolTag ||
            tag == rageSmokePoolTag || tag == rageSmokePoolTagSecondary ||
            tag == rageAttackSmokePoolTag || tag == rageAttackSmokePoolTagSecondary || tag == speedEffectPoolTag)) return;
        if (ObjectPool.Instance == null || prefab == null || string.IsNullOrEmpty(tag)) return;
        ObjectPool.Instance.EnsurePoolSize(tag, prefab, size);
    }

}
