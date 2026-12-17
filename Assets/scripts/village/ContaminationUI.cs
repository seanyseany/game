using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(MutantTrigger))]
public sealed class ContaminationUI : MonoBehaviour
{
    [SerializeField] private RectTransform mutantIcon;
    [SerializeField] private TMP_Text customerNum;
    [SerializeField] private TMP_Text mutantNum;
    [SerializeField, Min(0.01f), Tooltip("뮤턴트 아이콘이 나타나거나 사라지는 시간(초)")]
    private float iconDuration = 0.18f;

    private MutantTrigger source;
    private int displayedCustomers = -1;
    private Vector3 fullScale;
    private float iconProgress;

    private void OnEnable()
    {
        source = GetComponent<MutantTrigger>();
        iconProgress = source.MutantsRemaining > 0 ? 1f : 0f;
        source.Changed += RefreshMutants;
        RefreshMutants();
        RefreshCustomers();
    }

    private void OnDisable()
    {
        if (source != null) source.Changed -= RefreshMutants;
        if (iconProgress > 0f && iconProgress < 1f) mutantIcon.localScale = fullScale;
    }

    private void RefreshMutants()
    {
        int count = source.MutantsRemaining;
        mutantNum.SetText("{0}", count);
        mutantNum.gameObject.SetActive(count > 0);
        mutantIcon.gameObject.SetActive(iconProgress > 0f);
    }

    private void LateUpdate()
    {
        RefreshCustomers();

        float target = source.MutantsRemaining > 0 ? 1f : 0f;
        if (iconProgress == target) return;
        // Capture the authored scale once per transition, including non-uniform scales.
        if (iconProgress == 0f || iconProgress == 1f) fullScale = mutantIcon.localScale;
        iconProgress = Mathf.MoveTowards(iconProgress, target, Time.deltaTime / iconDuration);
        if (iconProgress == 0f)
        {
            mutantIcon.gameObject.SetActive(false);
            mutantIcon.localScale = fullScale;
            return;
        }
        mutantIcon.localScale = fullScale * Mathf.SmoothStep(0f, 1f, iconProgress);
        if (!mutantIcon.gameObject.activeSelf) mutantIcon.gameObject.SetActive(true);
    }

    private void RefreshCustomers()
    {
        // Customers can enter or leave without changing the mutant count.
        var entrance = EntranceManagement.Instance;
        int count = entrance != null ? entrance.NormalCustomerCount : 0;
        if (count == displayedCustomers) return;
        displayedCustomers = count;
        customerNum.SetText("{0}", count);
    }
}
