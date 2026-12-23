using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

[DisallowMultipleComponent]
public sealed class SniperAim : MonoBehaviour
{
    private const float ImpactTriggerScale = 0.3f;
    private const float DestroyScale = 2f;

    private sealed class BulletVisual
    {
        public SpriteRenderer view;
        public double firedAt;
        public bool hit;
        public Pose pose;
    }

    private readonly struct AimLine
    {
        private readonly Transform line;
        private readonly Vector3 origin;
        private readonly Vector3 start;
        private readonly Vector3 end;
        public readonly float Distance;

        public AimLine(Transform line, Transform from, Transform to)
        {
            this.line = line;
            origin = line.localPosition;
            // Both markers move with the line. Cache their positions before the first shot.
            var local = Matrix4x4.TRS(origin, line.localRotation, line.localScale);
            start = local.MultiplyPoint3x4(from.localPosition);
            end = local.MultiplyPoint3x4(to.localPosition);
            Distance = Vector3.Distance(from.localPosition, to.localPosition);
        }

        public void Restore() => line.localPosition = origin;

        public bool Sample(float seconds, float outwardSpeed, float returnSpeed, out float progress)
        {
            float outwardTime = Distance / outwardSpeed;
            float travel = seconds < outwardTime ? seconds * outwardSpeed
                : Distance - (seconds - outwardTime) * returnSpeed;
            progress = Distance > 0f ? Mathf.Clamp01(travel / Distance) : 0f;
            line.localPosition = Vector3.Lerp(start, end, progress);
            return seconds < outwardTime || travel > 0f;
        }
    }

    [SerializeField] private Collider2D shotArea;
    internal Collider2D ShotArea => shotArea;

    [Header("Sniper Groups")]
    [SerializeField] private Transform sniper1;
    [SerializeField] private Transform sniper2;
    [SerializeField] private Transform sniper3;

    [Header("Aim Lines")]
    [SerializeField, Min(0.01f), Tooltip("start에서 end까지 초당 이동 거리")] private float startSpeed = 8f;
    [SerializeField, Min(0.01f), Tooltip("end에서 start까지 초당 이동 거리")] private float endSpeed = 5f;

    [Header("Bullet")]
    [SerializeField] private Sprite bulletSprite;
    [SerializeField, Min(0.01f), Tooltip("초당 줄어드는 원래 크기의 비율")] private float bulletShrinkSpeed = 7f;
    [SerializeField, InspectorName("Sniper Bullet Destroy"), Tooltip("명중한 총알이 30%로 줄어들면 파괴 스프라이트를 발사 전 총알 스케일의 2배로 재생합니다. 빈 칸은 건너뜁니다.")]
    private Sprite[] sniperBulletDestroySprites;
    [SerializeField, Min(0.01f), Tooltip("명중 스프라이트 한 장을 표시하는 시간(초)")]
    private float sniperBulletDestroyFrameSeconds = 0.04f;

    [Header("Drag Rotation")]
    [SerializeField, Min(0.01f)] private float rotationInterval = 0.8f;
    [SerializeField, Min(0f), Tooltip("초당 회전 각도")] private float rotationSpeed = 540f;

    [Header("Idle")]
    [SerializeField, Min(0f), Tooltip("초당 상하 왕복 횟수")] private float steadySpeed = 0.65f;
    [SerializeField, Min(0f)] private float steadyHeight = 0.065f;

    private readonly List<AimLine> aimLines = new List<AimLine>(4);
    private Transform activeGroup;
    private Transform aimBody;
    private Vector3 bodyScale;
    private SpriteRenderer bulletPos;
    private readonly List<BulletVisual> bullets = new List<BulletVisual>(4);
    private Pose bulletOrigin;
    private Vector3 restPosition;
    private Vector3 bulletScale;
    private bool held;
    private bool dragging;
    private double nextTurn;
    private float turnRemaining;
    private float idleTime;
    private double shotTime = double.NegativeInfinity;

    private void Awake()
    {
        restPosition = transform.localPosition;
        Attach(sniper1);
        Attach(sniper2);
        Attach(sniper3);
    }

    private void Attach(Transform group)
    {
        if (group == null) return;
        // Keep the prefab's sibling layout and inherit sway and rotation at runtime.
        group.SetParent(transform, true);
        group.gameObject.SetActive(false);
    }

    internal void SelectLevel(int level)
    {
        Transform next = level switch { 1 => sniper1, 2 => sniper2, 3 => sniper3, _ => null };
        if (activeGroup == next) return;

        shotTime = double.NegativeInfinity;
        foreach (AimLine line in aimLines) line.Restore();
        aimLines.Clear();
        if (aimBody != null) aimBody.localScale = bodyScale;
        aimBody = null;
        for (int i = 1; i < bullets.Count; i++)
        {
            bullets[i].view.enabled = false;
            Destroy(bullets[i].view.gameObject);
        }
        bullets.Clear();
        if (bulletPos != null)
        {
            bulletPos.enabled = false;
            bulletPos.sprite = bulletSprite;
            bulletPos.transform.SetLocalPositionAndRotation(bulletOrigin.position, bulletOrigin.rotation);
            bulletPos.transform.localScale = bulletScale;
            bulletPos = null;
        }
        if (activeGroup != null) activeGroup.gameObject.SetActive(false);
        activeGroup = next;
        if (activeGroup == null) return;

        foreach (Transform child in activeGroup)
        {
            if (child.name == "aimBody")
            {
                aimBody = child;
                bodyScale = child.localScale;
                continue;
            }
            if (child.name == "Bullet Pos")
            {
                bulletPos = child.GetComponent<SpriteRenderer>();
                continue;
            }
            Transform from = child.Find("start");
            Transform to = child.Find("end");
            if (from != null && to != null) aimLines.Add(new AimLine(child, from, to));
        }
        if (bulletPos != null)
        {
            bulletOrigin = new Pose(bulletPos.transform.localPosition, bulletPos.transform.localRotation);
            bulletScale = bulletPos.transform.localScale;
            bulletPos.sprite = bulletSprite;
            bulletPos.enabled = false;
            bullets.Add(new BulletVisual { view = bulletPos });
        }
        SampleLines(0f);
        activeGroup.gameObject.SetActive(true);
    }

    internal void BeginHold()
    {
        held = true;
        idleTime = 0f;
        transform.localPosition = restPosition;
    }

    internal void BeginDrag()
    {
        if (dragging) return;
        dragging = true;
        nextTurn = Time.timeAsDouble + rotationInterval;
    }

    internal void EndHold()
    {
        held = false;
        dragging = false;
    }

    internal void PlayShot(bool hitTarget)
    {
        shotTime = Time.timeAsDouble;
        SampleLines(0f);
        if (bulletPos == null || bulletSprite == null) return;

        // Reuse renderers across bursts without interrupting a previous hit.
        BulletVisual bullet = bullets.Find(b => !b.view.enabled || !b.hit);
        if (bullet == null)
        {
            bullet = new BulletVisual { view = Instantiate(bulletPos, activeGroup) };
            bullets.Add(bullet);
        }
        Transform t = bullet.view.transform;
        t.SetLocalPositionAndRotation(bulletOrigin.position, bulletOrigin.rotation);
        t.localScale = bulletScale;
        bullet.pose = new Pose(t.position, t.rotation);
        bullet.firedAt = shotTime;
        bullet.hit = hitTarget && sniperBulletDestroySprites != null &&
            System.Array.Exists(sniperBulletDestroySprites, sprite => sprite != null);
        bullet.view.sprite = bulletSprite;
        bullet.view.enabled = true;
    }

    private bool SampleBullet(BulletVisual bullet, double now)
    {
        SpriteRenderer view = bullet.view;
        if (!view.enabled) return false;
        float elapsed = (float)(now - bullet.firedAt);
        float speed = Mathf.Max(0.01f, bulletShrinkSpeed);
        float impactTime = (1f - ImpactTriggerScale) / speed;
        if (bullet.hit)
            view.transform.SetPositionAndRotation(bullet.pose.position, bullet.pose.rotation);
        if (!bullet.hit || elapsed < impactTime)
        {
            float scale = Mathf.Max(0f, 1f - elapsed * speed);
            view.transform.localScale = bulletScale * scale;
            view.enabled = scale > 0f;
            return view.enabled;
        }

        int frame = Mathf.FloorToInt((elapsed - impactTime) / Mathf.Max(0.01f, sniperBulletDestroyFrameSeconds));
        foreach (Sprite sprite in sniperBulletDestroySprites)
        {
            if (sprite == null) continue;
            if (frame-- > 0) continue;
            view.transform.localScale = bulletScale * DestroyScale;
            view.sprite = sprite;
            return true;
        }
        view.enabled = false;
        view.transform.localScale = bulletScale;
        view.sprite = bulletSprite;
        return false;
    }

    private bool SampleLines(float elapsed)
    {
        bool moving = false;
        float outward = Mathf.Max(0.01f, startSpeed);
        float inward = Mathf.Max(0.01f, endSpeed);
        // Follow the main lines through the full stroke, even when shorter accents finish early.
        float longest = 0f;
        float bodyProgress = 0f;
        foreach (AimLine line in aimLines)
        {
            moving |= line.Sample(elapsed, outward, inward, out float progress);
            if (line.Distance <= longest) continue;
            longest = line.Distance;
            bodyProgress = progress;
        }
        if (aimBody != null) aimBody.localScale = bodyScale * Mathf.Lerp(1f, 1.05f, bodyProgress);
        return moving;
    }

    private void Update()
    {
        if (!held)
        {
            idleTime += Time.deltaTime;
            float offset = steadyHeight * Mathf.Sin(idleTime * steadySpeed * Mathf.PI * 2f);
            transform.localPosition = restPosition + Vector3.up * offset;
        }

        if (dragging && turnRemaining == 0f && rotationSpeed > 0f && Time.timeAsDouble >= nextTurn)
        {
            turnRemaining = (Random.value < 0.5f ? 90f : 180f) * (Random.value < 0.5f ? -1 : 1);
            nextTurn = Time.timeAsDouble + rotationInterval;
        }
        if (turnRemaining != 0f)
        {
            float step = Mathf.MoveTowards(0f, turnRemaining, rotationSpeed * Time.deltaTime);
            transform.Rotate(0f, 0f, step);
            turnRemaining -= step;
        }
    }

    private void LateUpdate()
    {
        // Apply world-space impact poses after pointer movement and queued shots.
        if (double.IsNegativeInfinity(shotTime)) return;
        double now = Time.timeAsDouble;
        bool moving = SampleLines((float)(now - shotTime));
        foreach (BulletVisual bullet in bullets) moving |= SampleBullet(bullet, now);
        if (!moving) shotTime = double.NegativeInfinity;
    }
}
