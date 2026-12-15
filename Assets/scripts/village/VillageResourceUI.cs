using TMPro;
using UnityEngine;
using UnityEngine.UI;

public abstract class VillageResourceUI : MonoBehaviour
{
    [SerializeField] private TMP_Text valueText;
    [SerializeField] private Slider resourceSlider;
    [SerializeField] private string prefix;

    private VillageManagement boundManager;
    private VillageManagement.ResourceSnapshot latestSnapshot;
    private Vector3 trainCountBaseScale;
    private bool showingTrainCount;

    protected abstract VillageManagement.ResourceType ResourceType { get; }
    internal VillageManagement.ResourceType DisplayedResource => ResourceType;

    protected virtual void Awake()
    {
        ResolveReferences();
    }

    protected virtual void OnEnable()
    {
        ResolveReferences();
        TryBind(VillageManagement.Instance);
        VillageManagement.InstanceReady += TryBind;
    }

    protected virtual void OnDisable()
    {
        FinishTrainCount();
        VillageManagement.InstanceReady -= TryBind;

        if (boundManager == null)
            return;

        boundManager.ResourceChanged -= HandleResourceChanged;
        boundManager = null;
    }

    private void TryBind(VillageManagement manager)
    {
        if (manager == null || boundManager == manager)
            return;

        if (boundManager != null)
            boundManager.ResourceChanged -= HandleResourceChanged;

        boundManager = manager;
        boundManager.ResourceChanged += HandleResourceChanged;
        HandleResourceChanged(boundManager.GetSnapshot(ResourceType));
    }

    private void HandleResourceChanged(VillageManagement.ResourceSnapshot snapshot)
    {
        if (snapshot.type != ResourceType)
            return;

        latestSnapshot = snapshot;
        if (!showingTrainCount) DisplaySnapshot(snapshot);
    }

    internal void ShowTrainCount(int remaining, float scale)
    {
        if (!isActiveAndEnabled || boundManager == null || (valueText == null && resourceSlider == null)) return;
        if (!showingTrainCount)
        {
            showingTrainCount = true;
            trainCountBaseScale = transform.localScale;
        }

        transform.localScale = new Vector3(trainCountBaseScale.x * scale, trainCountBaseScale.y * scale, trainCountBaseScale.z);
        VillageManagement.ResourceSnapshot visible = latestSnapshot;
        visible.current = Mathf.Max(0, visible.current - remaining);
        DisplaySnapshot(visible);
    }

    internal void FinishTrainCount()
    {
        if (!showingTrainCount) return;
        showingTrainCount = false;
        transform.localScale = trainCountBaseScale;
        DisplaySnapshot(latestSnapshot);
    }

    private void DisplaySnapshot(VillageManagement.ResourceSnapshot snapshot)
    {
        if (valueText != null)
        {
            valueText.text = snapshot.type == VillageManagement.ResourceType.Oxygen
                ? $"{prefix}{snapshot.current}"
                : $"{prefix}{snapshot.current}/{snapshot.capacity}";
        }

        if (resourceSlider != null)
        {
            int capacity = Mathf.Max(0, snapshot.capacity);
            resourceSlider.minValue = 0f;
            resourceSlider.maxValue = capacity > 0 ? capacity : 1f;
            resourceSlider.wholeNumbers = true;
            resourceSlider.interactable = false;
            resourceSlider.transition = Selectable.Transition.None;
            resourceSlider.value = Mathf.Clamp(snapshot.current, 0, capacity > 0 ? capacity : 1);
        }
    }

    private void ResolveReferences()
    {
        if (resourceSlider == null)
            resourceSlider = GetComponent<Slider>();

        if (valueText == null)
            valueText = GetComponentInChildren<TMP_Text>(true);
    }
}
