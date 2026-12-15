using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

public class Train : MonoBehaviour, IReinitializeOnEnable
{
    [Header("MachineGun Path")]
    public Vector2 startLocalPos;
    public Vector2 endLocalPos;

    [Header("MachineGun")]
    public MachineGun machineGunPrefab;
    public GameObject machineGunExtraBodyPrefab;
    [SerializeField] private MachineGunObstacle defaultMachineGunObstacle;
    public float endDuration = 5f;
    public float bodyShiftX = 1.5f;
    public float bodyShiftDuration = 1f;

    [Header("Normal Movement")]
    public float normalRandomMinOffset = -0.5f;
    public float normalRandomMaxOffset = 0.5f;
    [Min(0.01f)] public float normalRandomMoveDuration = 1f;

    [Header("Speed-Scaled Particle Emission")]
    [Tooltip("등록한 파티클과 트레인 안에서 같은 부모를 가진 파티클의 방출량에 속도 배율을 적용합니다.")]
    [SerializeField] private ParticleSystem[] speedScaledParticles;

    [Header("Rage / Speed Phase Movement")]
    [Tooltip("분노 시 후퇴 거리입니다. 정상 속도의 스피드 구간에서는 이 거리와 랜덤 이동 오프셋의 절반을 사용합니다.")]
    [Min(0f)] public float ragePushBackDistance = 4f;
    [Min(0f)] public float ragePushBackDuration = 0.5f;
    [Tooltip("뒤로 밀린 위치를 기준으로 랜덤 이동할 X 오프셋 범위입니다.")]
    [Min(0f)] public float rageRandomMinOffset = 2.2f;
    [FormerlySerializedAs("rageRecoveryDistance")]
    [Min(0f)] public float rageRandomMaxOffset = 3.4f;
    [FormerlySerializedAs("rageRecoveryDuration")]
    [Min(0.01f)] public float rageRandomMoveDuration = 1f;
    [Min(0f)] public float rageReturnDuration = 1f;

    [Header("O2 Obstacle Hit Flash")]
    [Tooltip("산소를 깎는 장애물 충돌 시 빨간색 강도. 0 = 원래 색, 1 = 완전한 빨간색. 원래 투명도는 유지합니다.")]
    [Range(0f, 1f)] public float oxygenHitRedIntensity = 1f;
    [Tooltip("산소를 깎는 장애물 충돌 시 빨간색을 유지하는 시간(초)입니다.")]
    [Min(0f)] public float oxygenHitFlashDuration = 0.2f;

    [Header("Player Gate Transfer")]
    [Tooltip("머신건 탑승 시 플레이어가 빨려 들어갈 게이트 위치. 비어 있으면 GateHealth 게이트 위치를 사용합니다.")]
    public Transform playerBoardingPoint;
    [Min(0.01f)] public float playerBoardingDuration = 0.35f;
    [Min(0f)] public float playerExitDelay = 0.1f;
    [Min(0f)] public float playerGateOpenLeadTime = 0.2f;
    [Min(0f)] public float playerExitGateOpenDelay = 1.5f;
    [Min(0f)] public float playerExitGatePreOpenLeadTime = 1f;

    private const float moveDuration = 1f;

    private MachineGun machineGunInstance;
    private GameObject machineGunExtraBodyInstance;
    private Coroutine routine;
    private Coroutine rageMovementRoutine;
    private bool rageMovementRequested;
    private bool pushBackMovementActive;
    private float pushBackMovementScale;
    private float machineGunBodyOffsetX;
    private float rageBodyOffsetX;
    private float normalBodyOffsetX;
    private float normalMoveStartX;
    private float normalMoveTargetX;
    private float normalMoveElapsed;
    private bool normalMoveActive;
    private Vector3 initialTrainLocalPosition;
    private bool initialTrainLocalPositionCaptured;
    private MechaLeg[] mechaLegs = System.Array.Empty<MechaLeg>();
    private readonly List<(ParticleSystem system, float rateOverTime, float rateOverDistance)> particleEmissionRates = new(4);
    private bool machineGunSequenceNotified;
    private readonly Dictionary<SpriteRenderer, Color> oxygenHitColors = new Dictionary<SpriteRenderer, Color>();
    private float oxygenHitFlashUntil = -1f;

    private void Awake()
    {
        CaptureInitialTrainLocalPosition();
        CacheMechaLegsIfNeeded();
        CacheParticleEmissionRates();
        Reinit();
    }

    private void OnEnable()
    {
        GameData.OnMachineGunTrigger += HandleMachineGunTrigger;
        GameData.OnRageStart += HandleRageStart;
        GameData.OnRageEnd += HandleRageEnd;
        GateHealth.OnGateBroken += HandleGateBroken;
        Reinit();
    }

    private void OnDisable()
    {
        RestoreOxygenHitColors();
        GameData.OnMachineGunTrigger -= HandleMachineGunTrigger;
        GameData.OnRageStart -= HandleRageStart;
        GameData.OnRageEnd -= HandleRageEnd;
        GateHealth.OnGateBroken -= HandleGateBroken;
        ResetRageMovement();

        if (routine != null)
        {
            StopCoroutine(routine);
            routine = null;
        }

        EndMachineGunSequenceIfNeeded();

        SetMechaLegSpeedMultiplier(1f);
        transform.localPosition = initialTrainLocalPosition;

        SetMachineGunPartsPosition(startLocalPos);
        if (machineGunInstance != null)
            machineGunInstance.ReinitMountedState();

        GateHealth.Instance?.SetMachineGunReturnGateLocked(false);
        GateHealth.Instance?.CloseGate();
        ResolvePlayer()?.CancelMachineGunTransfer();
    }

    public void Reinit()
    {
        RestoreOxygenHitColors();
        ResetRageMovement();

        if (routine != null)
        {
            StopCoroutine(routine);
            routine = null;
        }

        EndMachineGunSequenceIfNeeded();

        CaptureInitialTrainLocalPosition();
        CacheMechaLegsIfNeeded();
        transform.localPosition = initialTrainLocalPosition;
        SetMechaLegSpeedMultiplier(1f);
        UpdateParticleEmission(GetBodyMovementSpeedMultiplier());

        EnsureMachineGunInstance();
        EnsureMachineGunExtraBodyInstance(instantiatePrefab: false);
        SetMachineGunPartsPosition(startLocalPos);
        if (machineGunInstance != null)
            machineGunInstance.ReinitMountedState();

        GateHealth.Instance?.SetMachineGunReturnGateLocked(false);
        GateHealth.Instance?.CloseGate();
        ResolvePlayer()?.CancelMachineGunTransfer();
    }

    public void FlashOxygenLoss()
    {
        if (oxygenHitFlashDuration <= 0f || oxygenHitRedIntensity <= 0f)
        {
            RestoreOxygenHitColors();
            return;
        }
        foreach (SpriteRenderer sprite in GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (sprite.GetComponentInParent<Player>() != null)
                continue;
            if (!oxygenHitColors.ContainsKey(sprite))
                oxygenHitColors.Add(sprite, sprite.color);
            Color original = oxygenHitColors[sprite];
            sprite.color = GetOxygenHitColor(original);
        }
        oxygenHitFlashUntil = Time.unscaledTime + oxygenHitFlashDuration;
    }

    private Color GetOxygenHitColor(Color original) => Color.Lerp(
        original, new Color(1f, 0f, 0f, original.a), Mathf.Clamp01(oxygenHitRedIntensity));

    private void LateUpdate()
    {
        if (oxygenHitFlashUntil < 0f)
            return;
        if (Time.unscaledTime >= oxygenHitFlashUntil)
        {
            RestoreOxygenHitColors();
            return;
        }
        foreach (var entry in oxygenHitColors)
            if (entry.Key != null)
                entry.Key.color = GetOxygenHitColor(entry.Value);
    }

    private void RestoreOxygenHitColors()
    {
        foreach (var entry in oxygenHitColors)
            if (entry.Key != null)
                entry.Key.color = entry.Value;
        oxygenHitColors.Clear();
        oxygenHitFlashUntil = -1f;
    }

    private void Update()
    {
        float movementMultiplier = GetBodyMovementSpeedMultiplier();
        UpdateParticleEmission(movementMultiplier);
        SyncPushBackMovement();

        GameData gameData = GameData.Instance;
        Player player = Player.Instance;
        if (gameData == null || gameData.IsResetting || gameData.gameOver || IsGateBroken() || gameData.rageMode ||
            gameData.IsMachineGunSequenceActive() || routine != null || machineGunSequenceNotified ||
            rageMovementRoutine != null || RageTransformFreezeController.ShouldSkipGameplayFrame() ||
            player == null || !player.isActiveAndEnabled || player.IsSpawnOrTransferActive || player.IsRageModeActive())
        {
            return;
        }

        float movementDelta = Time.deltaTime * movementMultiplier;
        if (movementDelta <= 0f)
            return;

        if (!normalMoveActive)
        {
            float minOffset = Mathf.Min(normalRandomMinOffset, normalRandomMaxOffset);
            float maxOffset = Mathf.Max(normalRandomMinOffset, normalRandomMaxOffset);
            normalMoveStartX = normalBodyOffsetX;
            normalMoveTargetX = Random.Range(minOffset, maxOffset);
            normalMoveElapsed = 0f;
            normalMoveActive = true;
        }

        float duration = Mathf.Max(0.01f, normalRandomMoveDuration);
        normalMoveElapsed = Mathf.Min(normalMoveElapsed + movementDelta, duration);
        normalBodyOffsetX = Mathf.Lerp(normalMoveStartX, normalMoveTargetX, normalMoveElapsed / duration);
        ApplyTrainBodyPosition();
        if (normalMoveElapsed >= duration)
            normalMoveActive = false;
    }

    private void HandleRageStart()
    {
        rageMovementRequested = true;
        SyncPushBackMovement();
    }

    private void HandleRageEnd()
    {
        rageMovementRequested = false;
        SyncPushBackMovement();
    }

    private void SyncPushBackMovement()
    {
        if (!isActiveAndEnabled || IsGateBroken() || GetBodyMovementSpeedMultiplier() <= 0f)
            return;

        GameData gameData = GameData.Instance;
        bool speedPhaseMovementRequested = StageManager.Instance != null &&
            StageManager.Instance.IsSpeedPhaseSpeedActive && gameData != null && gameData.CanSpawnSpeedEffects();
        float requestedScale = rageMovementRequested ? 1f : speedPhaseMovementRequested ? 0.5f : 0f;
        bool shouldPushBack = requestedScale > 0f;
        if (pushBackMovementActive == shouldPushBack && Mathf.Approximately(pushBackMovementScale, requestedScale))
            return;

        pushBackMovementActive = shouldPushBack;
        pushBackMovementScale = requestedScale;
        StopRageMovement();
        if (shouldPushBack)
        {
            // Start at the visible position, including any unfinished normal movement.
            rageBodyOffsetX += normalBodyOffsetX;
            normalBodyOffsetX = 0f;
            normalMoveActive = false;
            rageMovementRoutine = StartCoroutine(CoRagePushBack());
        }
        else
        {
            rageMovementRoutine = StartCoroutine(CoRageReturn());
        }
    }

    private void HandleGateBroken()
    {
        normalMoveActive = false;
        pushBackMovementActive = false;
        pushBackMovementScale = 0f;
        StopRageMovement();
    }

    private static bool IsGateBroken()
    {
        return GateHealth.Instance != null && GateHealth.Instance.IsBroken;
    }

    private static float GetBodyMovementSpeedMultiplier()
    {
        if (GameData.Instance != null)
            return Mathf.Abs(GameData.Instance.GetStageSpeedMult());

        return StageManager.Instance != null ? StageManager.Instance.SpecialPhaseSpeedMultiplier : 1f;
    }

    private void CacheParticleEmissionRates()
    {
        if (speedScaledParticles == null)
            return;

        foreach (ParticleSystem system in speedScaledParticles)
        {
            if (system == null)
                continue;

            CacheParticleEmissionRate(system);
            Transform parent = system.transform.parent;
            if (parent == null || !parent.IsChildOf(transform))
                continue;

            foreach (Transform child in parent)
            {
                if (child.TryGetComponent<ParticleSystem>(out var sibling))
                    CacheParticleEmissionRate(sibling);
            }
        }
    }

    private void CacheParticleEmissionRate(ParticleSystem system)
    {
        foreach (var rate in particleEmissionRates)
        {
            if (rate.system == system)
                return;
        }

        var emission = system.emission;
        particleEmissionRates.Add((system, emission.rateOverTimeMultiplier, emission.rateOverDistanceMultiplier));
    }

    private void UpdateParticleEmission(float multiplier)
    {
        foreach (var rate in particleEmissionRates)
        {
            if (rate.system == null)
                continue;

            var emission = rate.system.emission;
            emission.rateOverTimeMultiplier = rate.rateOverTime * multiplier;
            emission.rateOverDistanceMultiplier = rate.rateOverDistance * multiplier;
        }
    }

    private IEnumerator CoRageReturn()
    {
        yield return MoveRageBodyX(0f, rageReturnDuration);
        rageMovementRoutine = null;
    }

    private IEnumerator CoRagePushBack()
    {
        // Let all rage-start handlers finish starting the transform freeze first.
        yield return null;
        yield return MoveRageBodyX(-ragePushBackDistance * pushBackMovementScale, ragePushBackDuration);

        // Targets stay relative to the pushed-back position, so movement never accumulates.
        // Return from the current position once neither rage nor the speed phase needs it.
        while (true)
        {
            float minOffset = Mathf.Max(0f, Mathf.Min(rageRandomMinOffset, rageRandomMaxOffset));
            float maxOffset = Mathf.Max(minOffset, Mathf.Max(rageRandomMinOffset, rageRandomMaxOffset));
            float targetOffset = (-ragePushBackDistance + Random.Range(minOffset, maxOffset)) * pushBackMovementScale;
            yield return MoveRageBodyX(targetOffset, Mathf.Max(0.01f, rageRandomMoveDuration));
        }
    }

    private IEnumerator MoveRageBodyX(float targetOffset, float duration)
    {
        float startOffset = rageBodyOffsetX;
        float elapsed = 0f;
        float safeDuration = Mathf.Max(0.0001f, duration);

        while (elapsed < safeDuration)
        {
            float movementDelta = Time.deltaTime * GetBodyMovementSpeedMultiplier();
            if (movementDelta <= 0f || RageTransformFreezeController.ShouldSkipGameplayFrame())
            {
                yield return null;
                continue;
            }

            elapsed = Mathf.Min(elapsed + movementDelta, safeDuration);
            rageBodyOffsetX = Mathf.Lerp(startOffset, targetOffset, elapsed / safeDuration);
            ApplyTrainBodyPosition();
            yield return null;
        }
    }

    private void StopRageMovement()
    {
        if (rageMovementRoutine == null)
            return;

        StopCoroutine(rageMovementRoutine);
        rageMovementRoutine = null;
    }

    private void ResetRageMovement()
    {
        StopRageMovement();
        rageMovementRequested = false;
        pushBackMovementActive = false;
        pushBackMovementScale = 0f;
        rageBodyOffsetX = 0f;
        machineGunBodyOffsetX = 0f;
        normalBodyOffsetX = 0f;
        normalMoveActive = false;
    }

    private void HandleMachineGunTrigger()
    {
        if (!isActiveAndEnabled)
            return;

        if (routine != null)
            return;

        // Let the machine-gun movement take over without snapping back to the origin.
        machineGunBodyOffsetX += normalBodyOffsetX;
        normalBodyOffsetX = 0f;
        normalMoveActive = false;
        routine = StartCoroutine(CoRunMachineGunSequence());
    }

    private IEnumerator CoRunMachineGunSequence()
    {
        MachineGunObstacle source = MachineGunObstacle.CurrentSource;
        if (source == null)
            source = defaultMachineGunObstacle;
        MachineGunObstacleRuntime.Config? spawnConfig = source != null ? source.CreateRuntimeConfig() : null;

        EnsureMachineGunInstance();
        EnsureMachineGunExtraBodyInstance(instantiatePrefab: true);
        CacheMechaLegsIfNeeded();
        BeginMachineGunSequence();

        yield return MoveTrainBodyX(machineGunBodyOffsetX, bodyShiftX, bodyShiftDuration, 1.5f);
        yield return MoveLocal(startLocalPos, endLocalPos, moveDuration);

        Player player = ResolvePlayer();
        GateHealth.Instance?.BeginOpenHold();
        if (playerGateOpenLeadTime > 0f)
            yield return new WaitForSeconds(playerGateOpenLeadTime);
        if (player != null)
            yield return player.CoBoardMachineGun(ResolveBoardingPoint(), playerBoardingDuration);
        GateHealth.Instance?.EndOpenHold();

        MachineGunObstacleRuntime obstacleRuntime = spawnConfig.HasValue
            ? MachineGunObstacle.StartSpawnRuntime(spawnConfig.Value)
            : null;

        if (machineGunInstance != null)
        {
            machineGunInstance.BeginActivation();
            machineGunInstance.BeginPlayerControlImmediate();
        }

        if (obstacleRuntime != null)
            yield return new WaitUntil(() => obstacleRuntime == null || obstacleRuntime.IsSpawnSequenceResolved);

        if (machineGunInstance != null)
            machineGunInstance.BeginDeactivation();

        yield return MoveTrainBodyX(bodyShiftX, 0f, bodyShiftDuration, 1f);
        yield return MoveLocal(endLocalPos, startLocalPos, moveDuration);

        float preOpenLeadTime = Mathf.Min(playerExitGatePreOpenLeadTime, playerExitGateOpenDelay);
        float waitBeforePreOpen = Mathf.Max(0f, playerExitGateOpenDelay - preOpenLeadTime);
        if (waitBeforePreOpen > 0f)
            yield return new WaitForSeconds(waitBeforePreOpen);

        // Keep the player gate open before the exit intro begins. An O2 suction hold can share it.
        GateHealth.Instance?.BeginOpenHold();
        if (preOpenLeadTime > 0f)
            yield return new WaitForSeconds(preOpenLeadTime);
        if (playerGateOpenLeadTime > 0f)
            yield return new WaitForSeconds(playerGateOpenLeadTime);
        if (player != null)
            yield return player.CoExitMachineGun(playerExitDelay);
        GateHealth.Instance?.EndOpenHold();
        MachineGunObstacle.SetCurrentSource(null);
        EndMachineGunSequenceIfNeeded();
        routine = null;
    }

    private void BeginMachineGunSequence()
    {
        if (machineGunSequenceNotified)
            return;

        machineGunSequenceNotified = true;
        GameData.Instance?.NotifyMachineGunSequenceStarted();
    }

    private void EndMachineGunSequenceIfNeeded()
    {
        if (!machineGunSequenceNotified)
            return;

        MachineGunObstacle.StopActiveMachineGunSpawn();
        MachineGunObstacle.SetCurrentSource(null);
        machineGunSequenceNotified = false;
        GameData.Instance?.NotifyMachineGunSequenceEnded();
    }

    private IEnumerator MoveLocal(Vector2 from, Vector2 to, float duration)
    {
        if (machineGunInstance == null && machineGunExtraBodyInstance == null)
            yield break;

        float elapsed = 0f;
        float safeDuration = Mathf.Max(0.0001f, duration);

        while (elapsed < safeDuration)
        {
            SetMachineGunPartsPosition(Vector2.Lerp(from, to, elapsed / safeDuration));
            elapsed += Time.deltaTime;
            yield return null;
        }

        SetMachineGunPartsPosition(to);
    }

    private void EnsureMachineGunInstance()
    {
        if (machineGunInstance != null)
            return;

        if (machineGunPrefab == null)
            return;

        if (machineGunPrefab.transform.IsChildOf(transform))
        {
            machineGunInstance = machineGunPrefab;
            return;
        }

        machineGunInstance = Instantiate(machineGunPrefab, transform);
        machineGunInstance.name = machineGunPrefab.name;
    }

    private void EnsureMachineGunExtraBodyInstance(bool instantiatePrefab)
    {
        if (machineGunExtraBodyInstance != null)
            return;

        if (machineGunExtraBodyPrefab == null)
            return;

        if (machineGunExtraBodyPrefab.transform.IsChildOf(transform))
        {
            machineGunExtraBodyInstance = machineGunExtraBodyPrefab;
            if (machineGunExtraBodyInstance.transform.parent != transform)
                machineGunExtraBodyInstance.transform.SetParent(transform, true);
            return;
        }

        if (!instantiatePrefab)
            return;

        machineGunExtraBodyInstance = Instantiate(machineGunExtraBodyPrefab, transform);
        machineGunExtraBodyInstance.name = machineGunExtraBodyPrefab.name;
        SetPartPosition(machineGunExtraBodyInstance.transform, startLocalPos);
    }

    private Transform ResolveBoardingPoint()
    {
        return playerBoardingPoint != null
            ? playerBoardingPoint
            : GateHealth.Instance != null ? GateHealth.Instance.transform
            : machineGunInstance != null ? machineGunInstance.transform : null;
    }

    private static Player ResolvePlayer()
    {
        return Player.Instance != null ? Player.Instance : Object.FindFirstObjectByType<Player>();
    }

    private IEnumerator MoveTrainBodyX(float fromOffset, float toOffset, float duration, float legSpeedMultiplier)
    {
        SetMechaLegSpeedMultiplier(legSpeedMultiplier);

        float elapsed = 0f;
        float safeDuration = Mathf.Max(0.0001f, duration);

        while (elapsed < safeDuration)
        {
            if (RageTransformFreezeController.ShouldSkipGameplayFrame())
            {
                yield return null;
                continue;
            }

            float x = Mathf.Lerp(fromOffset, toOffset, elapsed / safeDuration);
            SetTrainBodyLocalX(x);
            elapsed += Time.deltaTime;
            yield return null;
        }

        SetTrainBodyLocalX(toOffset);
        SetMechaLegSpeedMultiplier(1f);
    }

    private void SetTrainBodyLocalX(float xOffset)
    {
        machineGunBodyOffsetX = xOffset;
        ApplyTrainBodyPosition();
    }

    private void ApplyTrainBodyPosition()
    {
        transform.localPosition = new Vector3(
            initialTrainLocalPosition.x + machineGunBodyOffsetX + rageBodyOffsetX + normalBodyOffsetX,
            initialTrainLocalPosition.y,
            initialTrainLocalPosition.z
        );
    }

    private void CaptureInitialTrainLocalPosition()
    {
        if (initialTrainLocalPositionCaptured)
            return;

        initialTrainLocalPosition = transform.localPosition;
        initialTrainLocalPositionCaptured = true;
    }

    private void CacheMechaLegsIfNeeded()
    {
        mechaLegs = GetComponentsInChildren<MechaLeg>(true);
    }

    private void SetMechaLegSpeedMultiplier(float multiplier)
    {
        if (mechaLegs == null)
            return;

        for (int i = 0; i < mechaLegs.Length; i++)
        {
            if (mechaLegs[i] == null)
                continue;

            mechaLegs[i].SetExternalSpeedMultiplier(multiplier);
        }
    }

    private void SetMachineGunPartsPosition(Vector2 trainLocalPosition)
    {
        if (machineGunInstance != null)
            SetPartPosition(machineGunInstance.transform, trainLocalPosition);
        if (machineGunExtraBodyInstance != null)
            SetPartPosition(machineGunExtraBodyInstance.transform, trainLocalPosition);
    }

    private void SetPartPosition(Transform part, Vector2 trainLocalPosition)
    {
        Vector3 localPosition = trainLocalPosition;
        Transform parent = part.parent;
        if (parent != transform)
            localPosition = parent.InverseTransformPoint(transform.TransformPoint(localPosition));
        localPosition.z = part.localPosition.z;
        part.localPosition = localPosition;
    }
}
