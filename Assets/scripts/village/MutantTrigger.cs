using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class MutantTrigger : MonoBehaviour
{
    [Serializable]
    private sealed class Wave
    {
        [Min(1)] public int mutantCount = 1;
        [Min(1)] public int shots = 2;
        [Min(0), Tooltip("웨이브의 총 마을 점수. 각 뮤턴트를 처치할 때 나눠서 지급합니다.")]
        public int villageScore = 10;
    }

    private sealed class ActiveWave
    {
        public readonly int total;
        private readonly int scorePerKill;
        private readonly int extraScoreKills;
        public int remaining;
        public int shots;
        public int Defeated { get; private set; }

        public ActiveWave(Wave wave)
        {
            total = remaining = wave.mutantCount;
            shots = wave.shots;
            int score = Mathf.Max(0, wave.villageScore);
            scorePerKill = score / total;
            extraScoreKills = score % total;
        }

        public int RecordKill()
        {
            Defeated++;
            return scorePerKill + (Defeated <= extraScoreKills ? 1 : 0);
        }
    }

    private sealed class Target
    {
        public ActiveWave wave;
        public CustomerBlood customer;
        public float revealAt;
        public bool revealed;
    }

    [SerializeField] private CustomerBlood mutantPrefab;
    [SerializeField] private List<Wave> waves = new List<Wave>();
    [SerializeField, Min(0.1f), Tooltip("다음 웨이브까지 대기할 시간(초)을 매번 목록에서 무작위로 선택합니다.")]
    private List<float> spawnIntervals = new List<float> { 8f, 12f, 16f };
    [SerializeField, Tooltip("스폰 후 뮤턴트 모습이 드러나기까지의 최소·최대 시간(초)")]
    private Vector2 spriteChangeSeconds = new Vector2(3f, 6f);

    [Header("Kill Feedback")]
    [SerializeField] private ArcadePopup goodFeedback;
    [SerializeField] private ArcadePopup perfectFeedback;
    [SerializeField] private ArcadePopup cleanFeedback;
    [SerializeField] private TMP_FontAsset scoreFont;

    private readonly List<Target> targets = new List<Target>();

    public event Action Changed;
    public int ShotsRemaining { get; private set; }
    internal int TotalMutants { get; private set; }
    internal int MutantsRemaining => targets.Count;
    internal Sprite MutantSprite => mutantPrefab != null ? mutantPrefab.MutantSprite : null;
    public bool CanSnipe => ShotsRemaining > 0 && targets.Exists(target => target.revealed);

    private void Update()
    {
        if (targets.Count > 0) UpdateTargets();
    }

    internal float NextSpawnInterval()
    {
        if (spawnIntervals == null || spawnIntervals.Count == 0) return 12f;
        float seconds = spawnIntervals[UnityEngine.Random.Range(0, spawnIntervals.Count)];
        return seconds >= 0.1f && !float.IsInfinity(seconds) ? seconds : 12f;
    }

    public bool TryTrigger()
    {
        EntranceManagement entrance = EntranceManagement.Instance;
        if (!isActiveAndEnabled || entrance == null || mutantPrefab == null || waves.Count == 0)
            return false;

        Wave wave = waves[UnityEngine.Random.Range(0, waves.Count)];
        if (wave == null || wave.mutantCount < 1 || wave.shots < 1) return false;

        // Remove expired targets before the pool can reuse them for this wave.
        UpdateTargets();
        var spawned = new List<CustomerBlood>();
        if (!entrance.TrySpawnMutants(mutantPrefab, wave.mutantCount, spawned)) return false;

        var activeWave = new ActiveWave(wave);
        float minDelay = Mathf.Max(0f, Mathf.Min(spriteChangeSeconds.x, spriteChangeSeconds.y));
        float maxDelay = Mathf.Max(minDelay, Mathf.Max(spriteChangeSeconds.x, spriteChangeSeconds.y));
        foreach (CustomerBlood customer in spawned)
        {
            targets.Add(new Target
            {
                wave = activeWave,
                customer = customer,
                revealAt = Time.time + UnityEngine.Random.Range(minDelay, maxDelay)
            });
        }

        TotalMutants += spawned.Count;
        ShotsRemaining += wave.shots;
        Changed?.Invoke();
        return true;
    }

    private void RemoveTarget(int index)
    {
        ActiveWave wave = targets[index].wave;
        targets.RemoveAt(index);
        if (--wave.remaining > 0) return;

        TotalMutants -= wave.total;
        ShotsRemaining -= wave.shots;
    }

    private void UpdateTargets()
    {
        bool changed = false;
        for (int i = targets.Count - 1; i >= 0; i--)
        {
            Target target = targets[i];
            if (target.customer == null || !target.customer.isActiveAndEnabled)
            {
                RemoveTarget(i);
                changed = true;
            }
            else if (!target.revealed && Time.time >= target.revealAt && target.customer.RevealMutant())
            {
                target.revealed = true;
                changed = true;
            }
        }

        if (changed) Changed?.Invoke();
    }

    internal void Fire(IReadOnlyList<Collider2D> overlaps)
    {
        UpdateTargets();
        if (!CanSnipe) return;
        bool spentShot = false;

        for (int i = targets.Count - 1; i >= 0; i--)
        {
            Target target = targets[i];
            if (!target.revealed || target.customer == null) continue;
            foreach (Collider2D hit in overlaps)
            {
                if (hit == null || hit.GetComponentInParent<CustomerBlood>() != target.customer) continue;
                Vector3 position = target.customer.transform.position;
                if (target.customer.TryDestroyMutant())
                {
                    ActiveWave wave = target.wave;
                    if (!spentShot && wave.shots > 0)
                    {
                        wave.shots--;
                        spentShot = true;
                    }
                    RemoveTarget(i);
                    int score = wave.RecordKill();
                    VillageManagement.EnsureInstance().AddVillageScore(score);
                    ShowKillFeedback(position, score, wave.Defeated);
                }
                break;
            }
        }

        // Misses and hits on a depleted wave use the oldest available shot.
        if (!spentShot) targets.Find(target => target.wave.shots > 0).wave.shots--;
        ShotsRemaining--;
        Changed?.Invoke();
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
