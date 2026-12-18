using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(MutantTrigger), typeof(CanvasGroup))]
public sealed class ContaminationUI : MonoBehaviour
{
    [SerializeField] private TMP_Text mutantNum;
    [SerializeField] private RectTransform timeGauge;

    [Header("Entrance and Exit")]
    [SerializeField, Min(0.01f), Tooltip("화면 위에서 내려오거나 화면 위로 빠져나가는 시간(초)")]
    private float dropDuration = 0.16f;
    [SerializeField, Min(0f), Tooltip("목표 지점을 지나 더 내려가는 거리")]
    private float overshoot = 18f;
    [SerializeField, Min(0.01f), Tooltip("등장할 때 제자리로 돌아오거나 퇴장 직전 살짝 내려가는 시간(초)")]
    private float settleDuration = 0.12f;

    private MutantTrigger source;
    private RectTransform panel;
    private CanvasGroup group;
    private Vector2 restPosition;
    private float motionTime;

    private void OnEnable()
    {
        panel = (RectTransform)transform;
        restPosition = panel.anchoredPosition;
        group = GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        source = GetComponent<MutantTrigger>();
        source.Changed += RefreshMutants;
        RefreshMutants();
        RefreshPanel(true);
    }

    private void OnDisable()
    {
        if (source != null) source.Changed -= RefreshMutants;
        panel.anchoredPosition = restPosition;
        group.alpha = 0f;
    }

    private void RefreshMutants()
    {
        int count = source.MutantsRemaining;
        mutantNum.SetText("{0}", count);
        mutantNum.gameObject.SetActive(count > 0);
    }

    private void LateUpdate() => RefreshPanel(false);

    private void RefreshPanel(bool initialize)
    {
        bool active = source.TryGetWaveTiming(out float elapsed, out float remaining);
        float duration = dropDuration + settleDuration;
        // Reverse the same motion in place, even if the next wave interrupts the exit.
        motionTime = initialize ? Mathf.Min(elapsed, duration)
            : Mathf.MoveTowards(motionTime, active ? duration : 0f, Time.deltaTime);
        if (!active && motionTime == 0f)
        {
            // MutantTrigger runs on this object even while the panel is hidden.
            if (!initialize && group.alpha == 0f) return;
            group.alpha = 0f;
            timeGauge.localScale = new Vector3(0f, 1f, 1f);
            panel.anchoredPosition = restPosition;
            return;
        }

        if (group.alpha == 0f) group.alpha = 1f;
        // The solid quad extends under guageLine. Keep its left edge fixed as time runs out.
        if (active) timeGauge.localScale = new Vector3(remaining, 1f, 1f);
        if (motionTime == duration && panel.anchoredPosition == restPosition) return;
        float y = restPosition.y;
        if (motionTime < dropDuration)
        {
            // The panel is anchored at the top of CanvasDynamic.
            float start = panel.rect.height;
            float t = motionTime / dropDuration;
            y = Mathf.Lerp(start, restPosition.y - overshoot, t * t);
        }
        else if (motionTime < duration)
        {
            float t = (motionTime - dropDuration) / settleDuration;
            y -= overshoot * (1f - t) * (1f - t);
        }
        panel.anchoredPosition = new Vector2(restPosition.x, y);
    }
}
