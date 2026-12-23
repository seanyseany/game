using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class MutantTrigger : MonoBehaviour
{
    private const double RiseSeconds = 2.0;
    private const int VillageScorePerCycle = 10;
    private const float DefaultCycleTimeLimit = 40f;

    private enum MutantPercent
    {
        [InspectorName("0%")] None = 0,
        [InspectorName("10%")] Ten = 10,
        [InspectorName("20%")] Twenty = 20,
        [InspectorName("30%")] Thirty = 30,
        [InspectorName("40%")] Forty = 40,
        [InspectorName("50%")] Fifty = 50,
        [InspectorName("60%")] Sixty = 60,
        [InspectorName("70%")] Seventy = 70,
        [InspectorName("80%")] Eighty = 80,
        [InspectorName("90%")] Ninety = 90,
        [InspectorName("100%")] All = 100
    }

    [Serializable]
    private sealed class ContaminationCycle
    {
        [Min(0.1f), Tooltip("첫 뮤턴트가 나타나기 전 대기 시간(초)")]
        public float intervalSeconds = 4f;
        [Tooltip("전체 혈액 정원에 이 비율을 곱해 반올림한 수만큼 한 주기에 출현합니다.")]
        public MutantPercent mutantPercent = MutantPercent.Twenty;
        [Tooltip("이번 주기의 뮤턴트 수에 이 비율을 곱해 반올림한 수만큼 보스로 출현합니다.")]
        public MutantPercent bossPercent;
        [Min(0f), Tooltip("첫 스폰부터 이 시간(초) 안에 보스를 포함한 모든 뮤턴트를 처치하면 보너스를 받습니다. 0이면 비활성화됩니다.")]
        public float mutantEliminationTime = 20f;
    }

    [Serializable]
    private sealed class VillageLevelCycles
    {
        [Range(1, VillageManagement.MaxVillageLevel)] public int villageLevel = 1;
        [Tooltip("주기가 끝나면 같은 레벨의 직전 항목을 제외하고 다음 주기를 무작위로 선택합니다.")]
        public List<ContaminationCycle> contaminationCycles = new List<ContaminationCycle>();
    }

    private sealed class ActiveWave
    {
        private readonly int scorePerKill;
        private readonly int extraScoreKills;
        private readonly float timeLimit;
        private readonly float eliminationTime;
        public readonly int total;
        public double startedAt = Time.timeAsDouble;
        public int spawned;
        public int bossesToSpawn;
        public int Defeated { get; private set; }
        public double Elapsed => Time.timeAsDouble - startedAt;
        public bool CanSpawn => Elapsed < timeLimit;
        public float EliminationTimeFraction => eliminationTime > 0f
            ? Mathf.Clamp01((float)(1.0 - Elapsed / eliminationTime)) : 0f;

        public ActiveWave(int total, int bosses, float timeLimit, float eliminationTime)
        {
            this.total = total;
            this.timeLimit = timeLimit;
            this.eliminationTime = eliminationTime;
            bossesToSpawn = bosses;
            scorePerKill = VillageScorePerCycle / total;
            extraScoreKills = VillageScorePerCycle % total;
        }

        public int RecordKill(int bonusVillageScore, out bool clearedInTime)
        {
            Defeated++;
            int score = scorePerKill + (Defeated <= extraScoreKills ? 1 : 0);
            clearedInTime = Defeated == total && eliminationTime > 0f && Elapsed <= eliminationTime;
            if (clearedInTime)
                score += Mathf.Clamp(bonusVillageScore, 0, int.MaxValue - VillageScorePerCycle);
            return score;
        }
    }

    private sealed class Target
    {
        // A trip through the customer pool must preserve both the variant and damage.
        public CustomerBlood prefab;
        public int hitCount;
        public Vector3? spawnPosition;
        public Vector3? exitPosition;
        public float retryAt;
        public CustomerBlood customer;
        public float revealAt;
        public bool revealed;
    }

    [SerializeField] private CustomerBlood mutantPrefab;
    [SerializeField] private CustomerBlood mutantBossPrefab;
    [SerializeField, Min(0.1f), Tooltip("첫 스폰부터 재스폰이 가능한 시간(초). 이후에는 남은 뮤턴트가 모두 퇴장하거나 처치되면 다음 주기를 선택합니다.")]
    private float mutantCycleTimeLimit = DefaultCycleTimeLimit;
    [SerializeField, Min(0), Tooltip("각 주기의 처치 제한 시간 안에 전부 처치하면 한 번 추가되는 공통 마을 점수")]
    private int bonusVillageScore = 20;
    [SerializeField] private List<VillageLevelCycles> villageLevelCycles = new List<VillageLevelCycles>();
    [SerializeField, Tooltip("스폰 후 뮤턴트 모습이 드러나기까지의 최소·최대 시간(초)")]
    private Vector2 spriteChangeSeconds = new Vector2(3f, 6f);

    [Header("Kill Feedback")]
    [SerializeField] private ArcadePopup goodFeedback;
    [SerializeField] private ArcadePopup perfectFeedback;
    [SerializeField] private ArcadePopup cleanFeedback;
    [SerializeField] private ArcadePopup allClearFeedback;
    [SerializeField] private TMP_FontAsset scoreFont;

    private readonly List<Target> targets = new List<Target>();
    private ActiveWave activeWave;
    private int lastCycleLevel;
    private int lastCycleIndex = -1;
    private static readonly ContaminationCycle DefaultCycle = new ContaminationCycle();

    public event Action Changed;
    public int MutantsRemaining => targets.Count;
    public int TotalBloodCount { get; private set; }
    public float Contamination => TotalBloodCount > 0 ? Mathf.Clamp01((float)MutantsRemaining / TotalBloodCount) : 0f;
    internal bool HasRevealedMutant => targets.Exists(target => target.revealed);

    internal bool TryGetWaveTiming(out float elapsed, out float remainingFraction)
    {
        // Keep the same clock during gaps between spawns, including when the first mutant dies early.
        if (activeWave == null || activeWave.spawned == 0 ||
            (targets.Count == 0 && (activeWave.spawned == activeWave.total || !activeWave.CanSpawn)))
        {
            elapsed = remainingFraction = 0f;
            return false;
        }
        elapsed = (float)activeWave.Elapsed;
        remainingFraction = activeWave.EliminationTimeFraction;
        return true;
    }

    private void Update()
    {
        var entrance = EntranceManagement.Instance;
        SetBloodCapacity(entrance != null ? entrance.BloodCapacity : 0);
        if (targets.Count > 0) UpdateTargets();
    }

    private void SetBloodCapacity(int capacity)
    {
        if (TotalBloodCount == capacity) return;
        TotalBloodCount = capacity;
        Changed?.Invoke();
    }

    private void OnEnable() => StartCoroutine(RunContaminationCycles());

    private void OnDisable() => StopAllCoroutines();

    private static int CurrentLevel => VillageManagement.Instance != null ? VillageManagement.Instance.VillageLevel : 1;

    private ContaminationCycle NextCycle()
    {
        int level = CurrentLevel;
        if (level != lastCycleLevel)
        {
            lastCycleLevel = level;
            lastCycleIndex = -1;
        }
        var group = villageLevelCycles.Find(entry => entry != null && entry.villageLevel == level);
        var contaminationCycles = group?.contaminationCycles;
        if (contaminationCycles == null || contaminationCycles.Count == 0) return DefaultCycle;
        int count = contaminationCycles.Count;
        bool skipLast = count > 1 && lastCycleIndex >= 0 && lastCycleIndex < count;
        int index = UnityEngine.Random.Range(0, skipLast ? count - 1 : count);
        if (skipLast && index >= lastCycleIndex) index++;
        lastCycleIndex = index;
        return contaminationCycles[index] ?? DefaultCycle;
    }

    private static float ValidSeconds(float seconds, float fallback) =>
        seconds >= 0.1f && !float.IsInfinity(seconds) ? seconds : fallback;

    private static int PercentOf(int total, MutantPercent percent) =>
        (int)(((long)total * Mathf.Clamp((int)percent, 0, 100) + 50) / 100);

    private IEnumerator RunContaminationCycles()
    {
        while (true)
        {
            if (activeWave == null)
            {
                ContaminationCycle cycle = NextCycle();
                double due = Time.timeAsDouble + ValidSeconds(cycle.intervalSeconds, DefaultCycle.intervalSeconds);
                while (Time.timeAsDouble < due && CurrentLevel == lastCycleLevel) yield return null;
                if (CurrentLevel != lastCycleLevel) continue;

                var entrance = EntranceManagement.Instance;
                if (entrance == null) continue;
                SetBloodCapacity(entrance.RefreshBloodCapacity());
                int count = PercentOf(TotalBloodCount, cycle.mutantPercent);
                if (count == 0) continue;
                int bosses = mutantBossPrefab != null ? PercentOf(count, cycle.bossPercent) : 0;
                float timeLimit = ValidSeconds(mutantCycleTimeLimit, DefaultCycleTimeLimit);
                activeWave = new ActiveWave(count, bosses, timeLimit, cycle.mutantEliminationTime);
            }

            // A temporarily empty village during the rise does not finish the wave.
            double spacing = activeWave.total > 1 ? RiseSeconds / (activeWave.total - 1) : 0;
            double retryAt = 0;
            while (activeWave.spawned < activeWave.total && activeWave.CanSpawn)
            {
                double due = activeWave.startedAt + activeWave.spawned * spacing;
                if (Time.timeAsDouble < due || Time.timeAsDouble < retryAt)
                {
                    yield return null;
                    continue;
                }
                UpdateTargets();
                // Draw without replacement so the wave contains exactly the configured number of bosses.
                int remaining = activeWave.total - activeWave.spawned;
                bool boss = activeWave.bossesToSpawn > 0 && UnityEngine.Random.Range(0, remaining) < activeWave.bossesToSpawn;
                var target = new Target { prefab = boss ? mutantBossPrefab : mutantPrefab };
                if (!TryPlaceMutant(target))
                {
                    retryAt = Time.timeAsDouble + 0.5;
                    continue;
                }

                if (activeWave.spawned == 0) activeWave.startedAt = Time.timeAsDouble;
                float minDelay = Mathf.Max(0f, Mathf.Min(spriteChangeSeconds.x, spriteChangeSeconds.y));
                float maxDelay = Mathf.Max(minDelay, Mathf.Max(spriteChangeSeconds.x, spriteChangeSeconds.y));
                target.revealAt = Time.time + UnityEngine.Random.Range(minDelay, maxDelay);
                if (boss) activeWave.bossesToSpawn--;
                activeWave.spawned++;
                targets.Add(target);
                Changed?.Invoke();
            }

            // After the spawn window closes, survivors can still leave or be shot.
            while (targets.Count > 0) yield return null;
            activeWave = null;
        }
    }

    private bool TryPlaceMutant(Target target)
    {
        var entrance = EntranceManagement.Instance;
        if (entrance == null || target.prefab == null) return false;
        target.customer = entrance.SpawnMutant(target.prefab, target.spawnPosition, target.exitPosition);
        if (target.customer == null) return false;
        target.spawnPosition = target.customer.transform.position;
        target.exitPosition = null;
        return true;
    }

    private void UpdateTargets()
    {
        // Detach every returned customer before the pool can reuse one for a different target.
        foreach (Target target in targets)
        {
            if (target.customer == null || target.customer.isActiveAndEnabled) continue;
            target.exitPosition = target.customer.transform.position;
            target.customer = null;
        }

        // Drop departures and pending retries without counting either as a kill.
        if (!activeWave.CanSpawn && targets.RemoveAll(target => target.customer == null) > 0)
            Changed?.Invoke();

        foreach (Target target in targets)
        {
            if (target.customer == null)
            {
                target.revealed = false;
                if (Time.time < target.retryAt) continue;
                if (!TryPlaceMutant(target))
                {
                    target.retryAt = Time.time + 0.5f;
                    continue;
                }
            }

            // Keep the original reveal deadline across natural departures.
            if (!target.revealed && Time.time >= target.revealAt)
                target.revealed = target.customer.RevealMutant();
        }
    }

    internal bool TryResolveShot(IReadOnlyList<Collider2D> overlaps)
    {
        if (activeWave == null) return false;
        UpdateTargets();
        if (!HasRevealedMutant) return false;
        int before = targets.Count;
        bool hitMutant = false;

        for (int i = targets.Count - 1; i >= 0; i--)
        {
            Target target = targets[i];
            if (!target.revealed || target.customer == null) continue;
            foreach (Collider2D hit in overlaps)
            {
                // The grounded capsule senses the aim even when the shot can pass below the mutant.
                if (hit == null || hit != target.customer.ShotCollider) continue;
                Vector3 position = hit.transform.position;
                int previousHits = target.hitCount;
                bool killed = target.customer.TryDestroyMutant(ref target.hitCount);
                hitMutant |= target.hitCount != previousHits;
                if (killed)
                {
                    targets.RemoveAt(i);
                    int score = activeWave.RecordKill(bonusVillageScore, out bool clearedInTime);
                    VillageManagement.EnsureInstance().AddVillageScore(score);
                    ShowKillFeedback(position, score, activeWave.Defeated);
                    if (clearedInTime && allClearFeedback != null && Camera.main is Camera camera)
                        Instantiate(allClearFeedback, camera.transform, false).PlayScreenBanner(camera);
                }
                break;
            }
        }

        if (targets.Count != before) Changed?.Invoke();
        return hitMutant;
    }

    private void ShowKillFeedback(Vector3 position, int score, int defeatedCount)
    {
        ArcadePopup prefab = defeatedCount switch
        {
            1 => goodFeedback,
            2 => perfectFeedback,
            _ => cleanFeedback
        };
        if (prefab == null && scoreFont == null) return;

        ArcadePopup popup = prefab != null ? Instantiate(prefab, position, Quaternion.identity)
            : new GameObject("Mutant Score Feedback").AddComponent<ArcadePopup>();
        popup.transform.position = position;
        SpriteRenderer[] sprites = popup.GetComponentsInChildren<SpriteRenderer>();
        Bounds bounds = sprites.Length > 0 ? sprites[0].bounds : new Bounds(position, Vector3.zero);
        int textSortingOrder = 401;
        foreach (SpriteRenderer sprite in sprites)
        {
            sprite.sortingOrder = Mathf.Max(400, sprite.sortingOrder);
            textSortingOrder = Mathf.Max(textSortingOrder, sprite.sortingOrder + 1);
            bounds.Encapsulate(sprite.bounds);
        }

        if (scoreFont != null)
        {
            var labelObject = new GameObject("Village Score", typeof(RectTransform));
            labelObject.transform.SetParent(popup.transform, false);
            var label = labelObject.AddComponent<TextMeshPro>();
            label.font = scoreFont;
            label.fontSize = 4.2f;
            label.color = new Color32(255, 243, 178, 255);
            label.alignment = TextAlignmentOptions.Bottom;
            label.rectTransform.pivot = new Vector2(0.5f, 0f);
            label.rectTransform.sizeDelta = new Vector2(8f, 1.5f);
            label.text = $"+{score}";
            label.transform.position = new Vector3(bounds.center.x, bounds.max.y + 0.06f, position.z);
            MeshRenderer textRenderer = label.GetComponent<MeshRenderer>();
            if (sprites.Length > 0) textRenderer.sortingLayerID = sprites[0].sortingLayerID;
            textRenderer.sortingOrder = textSortingOrder;
            popup.SetTextLabel(label);
        }
        popup.Play(position);
    }
}
