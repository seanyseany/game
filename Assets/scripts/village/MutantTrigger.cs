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
    }

    private sealed class ActiveWave
    {
        private readonly int scorePerKill;
        private readonly int extraScoreKills;
        public readonly int total;
        public readonly double startedAt = Time.timeAsDouble;
        public int spawned;
        public int Defeated { get; private set; }

        public ActiveWave(int total)
        {
            this.total = total;
            scorePerKill = VillageScorePerCycle / total;
            extraScoreKills = VillageScorePerCycle % total;
        }

        public int RecordKill()
        {
            Defeated++;
            return scorePerKill + (Defeated <= extraScoreKills ? 1 : 0);
        }
    }

    private sealed class Target
    {
        public Vector3? spawnPosition;
        public Vector3? exitPosition;
        public float retryAt;
        public CustomerBlood customer;
        public float revealAt;
        public bool revealed;
    }

    [SerializeField] private CustomerBlood mutantPrefab;
    [SerializeField, Tooltip("모두 처치하면 직전 항목을 제외하고 다음 주기를 무작위로 선택합니다. 시간은 초 단위입니다.")]
    private List<ContaminationCycle> contaminationCycles = new List<ContaminationCycle>();
    [SerializeField, Tooltip("스폰 후 뮤턴트 모습이 드러나기까지의 최소·최대 시간(초)")]
    private Vector2 spriteChangeSeconds = new Vector2(3f, 6f);

    [Header("Kill Feedback")]
    [SerializeField] private ArcadePopup goodFeedback;
    [SerializeField] private ArcadePopup perfectFeedback;
    [SerializeField] private ArcadePopup cleanFeedback;
    [SerializeField] private TMP_FontAsset scoreFont;

    private readonly List<Target> targets = new List<Target>();
    private ActiveWave activeWave;
    private int lastCycleIndex = -1;
    private static readonly ContaminationCycle DefaultCycle = new ContaminationCycle();

    public event Action Changed;
    public int MutantsRemaining => targets.Count;
    public int TotalBloodCount { get; private set; }
    public float Contamination => TotalBloodCount > 0 ? Mathf.Clamp01((float)MutantsRemaining / TotalBloodCount) : 0f;
    internal bool HasRevealedMutant => targets.Exists(target => target.revealed);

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

    private ContaminationCycle NextCycle()
    {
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

    private IEnumerator RunContaminationCycles()
    {
        while (true)
        {
            if (activeWave == null)
            {
                ContaminationCycle cycle = NextCycle();
                yield return new WaitForSeconds(ValidSeconds(cycle.intervalSeconds, DefaultCycle.intervalSeconds));

                var entrance = EntranceManagement.Instance;
                if (entrance == null) continue;
                SetBloodCapacity(entrance.RefreshBloodCapacity());
                int percent = Mathf.Clamp((int)cycle.mutantPercent, 0, 100);
                int count = (int)(((long)TotalBloodCount * percent + 50) / 100);
                if (count == 0) continue;
                activeWave = new ActiveWave(count);
            }

            // A temporarily empty village during the rise does not finish the wave.
            double spacing = activeWave.total > 1 ? RiseSeconds / (activeWave.total - 1) : 0;
            while (activeWave.spawned < activeWave.total)
            {
                double due = activeWave.startedAt + activeWave.spawned * spacing;
                while (Time.timeAsDouble < due) yield return null;
                UpdateTargets();
                var target = new Target();
                if (!TryPlaceMutant(target))
                {
                    yield return new WaitForSeconds(0.5f);
                    continue;
                }

                float minDelay = Mathf.Max(0f, Mathf.Min(spriteChangeSeconds.x, spriteChangeSeconds.y));
                float maxDelay = Mathf.Max(minDelay, Mathf.Max(spriteChangeSeconds.x, spriteChangeSeconds.y));
                target.revealAt = Time.time + UnityEngine.Random.Range(minDelay, maxDelay);
                activeWave.spawned++;
                targets.Add(target);
                Changed?.Invoke();
            }

            while (activeWave.Defeated < activeWave.total) yield return null;
            activeWave = null;
        }
    }

    private bool TryPlaceMutant(Target target)
    {
        var entrance = EntranceManagement.Instance;
        if (entrance == null || mutantPrefab == null) return false;
        target.customer = entrance.SpawnMutant(mutantPrefab, target.spawnPosition, target.exitPosition);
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
        UpdateTargets();
        if (!HasRevealedMutant) return false;
        int before = targets.Count;

        for (int i = targets.Count - 1; i >= 0; i--)
        {
            Target target = targets[i];
            if (!target.revealed || target.customer == null) continue;
            foreach (Collider2D hit in overlaps)
            {
                // The grounded capsule senses the aim even when the shot can pass below the mutant.
                if (hit == null || hit != target.customer.ShotCollider) continue;
                Vector3 position = hit.transform.position;
                if (target.customer.TryDestroyMutant())
                {
                    targets.RemoveAt(i);
                    int score = activeWave.RecordKill();
                    VillageManagement.EnsureInstance().AddVillageScore(score);
                    ShowKillFeedback(position, score, activeWave.Defeated);
                }
                break;
            }
        }

        if (targets.Count != before) Changed?.Invoke();
        return true;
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
