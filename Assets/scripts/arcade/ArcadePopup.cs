using TMPro;
using UnityEngine;

// Shared by the text and emoji prefabs. Scale 1 means the prefab's authored size.
[DisallowMultipleComponent]
public class ArcadePopup : MonoBehaviour
{
    public enum AnimationType { Text, Emoji, RageMode }

    [SerializeField] private AnimationType animationType;
    [SerializeField, Min(0.01f)] private float growDuration = 0.3f;
    [SerializeField, Min(0f)] private float holdDuration = 0.2f;
    [SerializeField, Min(0.01f)] private float disappearDuration = 0.5f;
    [SerializeField] private float riseDistance = 0.5f;

    private SpriteRenderer[] sprites;
    private Color[] colors;
    private TMP_Text textLabel;
    private float textAlpha;
    private Vector3 fullScale;
    private Vector3 origin;
    private Transform followTarget;
    private float elapsed;
    private float scaleMultiplier = 1f;
    private Camera bannerCamera;
    private float bannerWidth;

    public bool IsEmoji => animationType == AnimationType.Emoji;

    internal void SetTextLabel(TMP_Text label)
    {
        textLabel = label;
        textAlpha = label.alpha;
    }

    private void Awake()
    {
        fullScale = transform.localScale;
        sprites = GetComponentsInChildren<SpriteRenderer>(true);
        colors = new Color[sprites.Length];
        for (int i = 0; i < sprites.Length; i++)
            colors[i] = sprites[i].color;
    }

    public void Play(Vector3 position, Transform target = null, float sizeMultiplier = 1f)
    {
        bannerCamera = null;
        origin = position;
        followTarget = target;
        elapsed = 0f;
        scaleMultiplier = Mathf.Max(0f, sizeMultiplier);
        transform.position = position;
        transform.localScale = animationType == AnimationType.RageMode
            ? fullScale * scaleMultiplier
            : Vector3.zero;
        SetAlpha(1f);
    }

    internal void PlayRiseAndFade(float holdSeconds, float fadeSeconds, float distance)
    {
        holdDuration = holdSeconds;
        disappearDuration = fadeSeconds;
        riseDistance = distance;
        PlayRiseAndFade();
    }

    internal void PlayRiseAndFade()
    {
        animationType = AnimationType.Text;
        Play(transform.position);
        // Start at full size so an offset sprite stays at its authored position.
        elapsed = Mathf.Max(0.01f, growDuration);
        transform.localScale = fullScale;
    }

    internal void PlayScreenBanner(Camera camera)
    {
        Play(Vector3.zero);
        bannerCamera = camera;
        bannerWidth = sprites.Length > 0 ? sprites[0].bounds.size.x : 0f;
        UpdateRageMode();
    }

    private void LateUpdate()
    {
        // RageMode is part of the rage transformation presentation, so it must
        // keep playing while the transformation pauses gameplay.
        if (animationType == AnimationType.RageMode || !RageTransformFreezeController.IsGameplayPauseActive)
            elapsed += Time.deltaTime;

        if (animationType == AnimationType.RageMode)
        {
            UpdateRageMode();
            return;
        }

        Vector3 position = followTarget != null ? followTarget.position : origin;
        float grow = Mathf.Max(0.01f, growDuration);
        float disappear = Mathf.Max(0.01f, disappearDuration);
        float exitProgress = Mathf.Clamp01((elapsed - grow - holdDuration) / disappear);
        float scale = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / grow));

        if (animationType == AnimationType.Text)
        {
            position.y += riseDistance * exitProgress;
            SetAlpha(1f - exitProgress);
        }
        else
        {
            scale *= 1f - Mathf.SmoothStep(0f, 1f, exitProgress);
        }

        transform.position = position;
        transform.localScale = fullScale * scale * scaleMultiplier;
        if (elapsed >= grow + holdDuration + disappear)
            Destroy(gameObject);
    }

    private void UpdateRageMode()
    {
        float enterDuration = Mathf.Max(0.01f, growDuration);
        float exitDuration = Mathf.Max(0.01f, disappearDuration);
        float exitStart = enterDuration + holdDuration;
        float travel = 2f;
        if (bannerCamera != null)
        {
            // Fit the village banner inside the current view, including during camera zoom.
            float width = 2f * bannerCamera.orthographicSize * bannerCamera.aspect;
            scaleMultiplier = bannerWidth > 0f ? Mathf.Min(1f, 0.9f * width / bannerWidth) : 1f;
            travel = (width + bannerWidth * scaleMultiplier) * 0.5f;
            Vector3 center = bannerCamera.ViewportToWorldPoint(
                new Vector3(0.5f, 0.5f, bannerCamera.nearClipPlane + 1f));
            origin = center - Vector3.right * travel;
        }
        Vector3 middle = origin + Vector3.right * travel;
        Vector3 end = middle + Vector3.right * travel;

        if (elapsed < enterDuration)
        {
            float progress = Mathf.Clamp01(elapsed / enterDuration);
            float easedProgress = 1f - Mathf.Pow(1f - progress, 3f);
            transform.position = Vector3.Lerp(origin, middle, easedProgress);
            SetAlpha(1f);
        }
        else if (elapsed < exitStart)
        {
            transform.position = middle;
            SetAlpha(1f);
        }
        else
        {
            float progress = Mathf.Clamp01((elapsed - exitStart) / exitDuration);
            float easedProgress = progress * progress * progress;
            transform.position = Vector3.Lerp(middle, end, easedProgress);
            SetAlpha(1f - progress);
        }

        transform.localScale = fullScale * scaleMultiplier;
        if (elapsed >= exitStart + exitDuration)
            Destroy(gameObject);
    }

    private void SetAlpha(float alpha)
    {
        if (textLabel != null) textLabel.alpha = textAlpha * alpha;
        for (int i = 0; i < sprites.Length; i++)
        {
            if (sprites[i] == null) continue;
            Color color = colors[i];
            color.a *= alpha;
            sprites[i].color = color;
        }
    }
}
