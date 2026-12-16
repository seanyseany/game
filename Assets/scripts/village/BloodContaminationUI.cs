using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class BloodContaminationUI : MonoBehaviour
{
    [SerializeField] private MutantTrigger source;
    [SerializeField] private RectTransform contaminationFill;
    [SerializeField] private RectTransform purityFill;
    [SerializeField] private TMP_Text contaminationLabel;
    [SerializeField] private TMP_Text purityLabel;
    [SerializeField] private TMP_Text mutantCountLabel;

    private void OnEnable()
    {
        if (source == null) return;
        source.Changed += Refresh;
        Refresh();
    }

    private void OnDisable()
    {
        if (source != null) source.Changed -= Refresh;
    }

    private void Refresh()
    {
        int count = source.MutantsRemaining;
        float fraction = source.Contamination;
        float boundary = 1f - fraction;
        purityFill.anchorMax = new Vector2(boundary, 1f);
        contaminationFill.anchorMin = new Vector2(boundary, 0f);

        int percent = Mathf.FloorToInt(fraction * 100f + 0.5f);
        contaminationLabel.SetText("오염도 {0}%", percent);
        purityLabel.SetText("순수도 {0}%", 100 - percent);
        mutantCountLabel.SetText("{0}/{1}", count, source.TotalBloodCount);
    }
}
