using System.Collections;
using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class VillageEnergy : MonoBehaviour
{
    [SerializeField] private Animator energyChild;
    [SerializeField, Min(1)] private int hitCount = 3;
    [SerializeField, Min(0)] private int energyAmount = 1;
    [SerializeField, Min(0.01f)] private float moveSpeed = 2f;
    [SerializeField, Min(0f), Tooltip("피격 시 흔들리는 최대 각도")]
    private float wiggleAmount = 25f;
    [SerializeField, Min(0f), Tooltip("초당 회전 각도")]
    private float rotationSpeed = 180f;
    [SerializeField] private AnimationClip destroyAnimationClip;

    [Header("Energy Reward Text")]
    [SerializeField] private Transform pointNum;
    [SerializeField] private TMP_FontAsset rewardFont;
    [SerializeField] private Color rewardTextColor = new Color32(255, 243, 178, 255);
    [SerializeField, Min(0.01f)] private float rewardTextSize = 4.2f;

    private const float WiggleSeconds = 0.25f;
    private const double HitFlashSeconds = 0.1;
    private SpriteRenderer sprite;
    private Color colorBeforeHit;
    private double flashUntil;
    private Way way;
    private Entrance entrance;
    private int route;
    private int node;
    private int direction = 1;
    private float returnAt;
    private float spin;
    private float spinDirection = -1f;
    private float wiggleRemaining;
    private int hits;

    internal VillageEnergy SourcePrefab { get; private set; }
    internal bool IsDying { get; private set; }
    internal Collider2D ShotCollider { get; private set; }

    internal void Initialize(VillageEnergy prefab, Way spawnWay, Entrance origin, int sequence)
    {
        SourcePrefab = prefab;
        way = spawnWay;
        entrance = origin;
        route = sequence;
        node = way.GetFirstRouteNodeIndex(route);
        returnAt = Time.time + Way.RandomTripDuration();
        ShotCollider = energyChild.GetComponent<Collider2D>();
        sprite = energyChild.GetComponent<SpriteRenderer>();
        spin = energyChild.transform.localEulerAngles.z;
        Vector3 position = entrance.SpawnWorldPosition;
        position.z = transform.position.z;
        transform.position = position;
    }

    private void Update()
    {
        if (flashUntil > 0 && Time.timeAsDouble >= flashUntil)
        {
            sprite.color = colorBeforeHit;
            flashUntil = 0;
        }
        if (IsDying) return;
        if (way == null || entrance == null)
        {
            Despawn();
            return;
        }

        Vector3 target = entrance.DespawnWorldPosition;
        if (node >= 0 && !way.TryGetRouteNode(route, node, out target))
        {
            Despawn();
            return;
        }

        Vector3 position = transform.position;
        target.z = position.z;
        Vector3 next = Vector3.MoveTowards(position, target, moveSpeed * Time.deltaTime);
        transform.position = next;
        if (next.x != position.x) spinDirection = next.x > position.x ? -1f : 1f;
        if (next != position) spin += spinDirection * rotationSpeed * Time.deltaTime;

        // Add a damped offset so rapid shots never change the underlying roll.
        wiggleRemaining = Mathf.Max(0f, wiggleRemaining - Time.deltaTime);
        float t = wiggleRemaining / WiggleSeconds;
        float wiggle = wiggleAmount * t * Mathf.Sin((1f - t) * 6f * Mathf.PI);
        energyChild.transform.localRotation = Quaternion.Euler(0f, 0f, spin + wiggle);

        if (next != target) return;
        if (node < 0)
        {
            Despawn();
            return;
        }
        node = Time.time < returnAt
            ? way.GetRoamNodeIndex(route, node, ref direction)
            : way.GetPreviousRouteNodeIndexNoLoop(route, node);
    }

    internal bool TakeSniperHit()
    {
        if (!isActiveAndEnabled || IsDying) return false;
        if (flashUntil == 0) colorBeforeHit = sprite.color;
        Color red = new Color(1f, 0f, 0f, colorBeforeHit.a);
        sprite.color = Color.Lerp(colorBeforeHit, red, 0.8f);
        flashUntil = Time.timeAsDouble + HitFlashSeconds;

        if (++hits < hitCount)
        {
            wiggleRemaining = WiggleSeconds;
            return true;
        }

        IsDying = true;
        ShotCollider.enabled = false;
        energyChild.transform.localScale *= 0.5f;
        energyChild.SetTrigger("die");
        Destroy(gameObject, destroyAnimationClip != null ? destroyAnimationClip.length : 0.35f);
        VillageManagement village = VillageManagement.EnsureInstance();
        int before = village.CurrentEnergy;
        village.AddEnergy(energyAmount);
        ShowReward(village.CurrentEnergy - before);
        return true;
    }

    private void ShowReward(int gained)
    {
        Vector3 position = pointNum != null ? pointNum.position : energyChild.transform.position;
        var label = new GameObject("Energy Reward", typeof(RectTransform)).AddComponent<TextMeshPro>();
        label.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, 0f, -30f));
        if (rewardFont != null) label.font = rewardFont;
        label.color = rewardTextColor;
        label.fontSize = rewardTextSize;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.text = $"+{gained}";
        label.sortingLayerID = sprite.sortingLayerID;
        label.sortingOrder = 1003; // Above the sniper reticle and bullet.
        // Run on the label so the animation outlives the energy's destruction clip.
        label.StartCoroutine(RiseAndFade(label, position));
    }

    private static IEnumerator RiseAndFade(TextMeshPro label, Vector3 origin)
    {
        const float duration = 0.5f;
        const float distance = 0.5f;
        float initialAlpha = label.alpha;
        for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
        {
            float progress = elapsed / duration;
            label.transform.position = origin + Vector3.up * (distance * progress);
            label.alpha = initialAlpha * (1f - progress);
            yield return null;
        }
        Destroy(label.gameObject);
    }

    internal void Despawn()
    {
        gameObject.SetActive(false);
        Destroy(gameObject);
    }
}
