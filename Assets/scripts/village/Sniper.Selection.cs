using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class Sniper
{
    [System.Serializable]
    private sealed class Tier
    {
        [Range(1, VillageManagement.MaxVillageLevel)] public int requiredVillageLevel;
        [Min(0)] public int oxygenPrice;
        [Min(0.1f), Tooltip("연발 중 초당 발사 횟수. 새 터치는 즉시 처리합니다.")]
        public float shotsPerSecond;

        public Tier(int level, int price, float rate)
        {
            requiredVillageLevel = level;
            oxygenPrice = price;
            shotsPerSecond = rate;
        }
    }

    [Header("Sniper Levels")]
    [SerializeField, Tooltip("레벨 1~3 버튼의 중심 위치입니다. 비워두면 Sniper lev pos를 찾습니다.")]
    private Transform sniperLevPos;
    [SerializeField] private Tier level1 = new Tier(1, 0, 4f);
    [SerializeField] private Tier level2 = new Tier(2, 30, 6f);
    [SerializeField] private Tier level3 = new Tier(3, 60, 8f);
    [SerializeField] private TMP_FontAsset selectionFont;

    private readonly Button[] choices = new Button[3];
    private readonly TMP_Text[] captions = new TMP_Text[3];
    private RectTransform selector;
    private VillageManagement village;
    public int SelectedLevel { get; private set; }

    private Tier Settings(int level) => level == 1 ? level1 : level == 2 ? level2 : level3;

    private void ShowSelector()
    {
        if (selector == null) BuildSelector();
        if (sniperLevPos == null) sniperLevPos = FindLevelPosition();
        PositionSelector();
        selector.gameObject.SetActive(true);
        village = VillageManagement.EnsureInstance();
        village.SaveDataChanged += RefreshChoices;
        RefreshChoices(village.SaveData);
    }

    private Transform FindLevelPosition()
    {
        const string markerName = "Sniper lev pos";
        foreach (Transform candidate in transform.root.GetComponentsInChildren<Transform>(true))
            if (candidate.name == markerName) return candidate;
        return GameObject.Find(markerName)?.transform;
    }

    private void PositionSelector()
    {
        // Keep buttons under the sniper input surface, even if the marker is elsewhere on the canvas.
        if (sniperLevPos == null)
        {
            var fallback = new Vector2(0f, 84f);
            if (selector.anchoredPosition != fallback) selector.anchoredPosition = fallback;
            return;
        }
        Vector3 local = transform.InverseTransformPoint(sniperLevPos.position);
        local.z = 0f;
        if (selector.localPosition != local) selector.localPosition = local;
    }

    private void HideSelector()
    {
        if (village != null) village.SaveDataChanged -= RefreshChoices;
        village = null;
        if (selector != null) selector.gameObject.SetActive(false);
    }

    private void Choose(int level)
    {
        if (village == null || Active != this) return;
        Tier tier = Settings(level);
        village.TrySelectSniper(level, tier.requiredVillageLevel, tier.oxygenPrice);
    }

    private bool Available(int level)
    {
        Tier tier = Settings(level);
        return village.IsVillageLevelUnlocked(tier.requiredVillageLevel) &&
               (tier.oxygenPrice <= 0 || village.SaveData.purchasedSniperLevels.Contains(level));
    }

    private void RefreshChoices(VillageManagement.VillageSaveData data)
    {
        int selected = Available(data.selectedSniperLevel) ? data.selectedSniperLevel : Available(1) ? 1 : 0;
        if (SelectedLevel != selected) remainingShots = 0;
        SelectedLevel = selected;
        aimEffects?.SelectLevel(selected);
        for (int i = 0; i < choices.Length; i++)
        {
            int level = i + 1;
            Tier tier = Settings(level);
            bool unlocked = village.IsVillageLevelUnlocked(tier.requiredVillageLevel);
            bool owned = Available(level);
            bool current = level == selected;
            bool canSelect = unlocked && (owned || village.CurrentOxygen >= tier.oxygenPrice);
            string title = level == 1 ? "단발" : level == 2 ? "2~3연발" : "5연발";
            string status = current ? "사용 중" : !unlocked ? $"마을 Lv.{tier.requiredVillageLevel}" :
                owned ? "선택" : canSelect ? $"구매 · 산소 {tier.oxygenPrice}" : $"산소 {tier.oxygenPrice} 필요";
            choices[i].interactable = !current && canSelect;
            choices[i].image.color = current ? new Color32(160, 32, 56, 255) : new Color32(44, 23, 34, 245);
            captions[i].color = current || canSelect ? Color.white : new Color32(200, 181, 189, 255);
            captions[i].text = $"Lv.{level}  {title}\n<size=80%><color=#FFDA8D>{status}</color></size>";
        }
    }

    private void BuildSelector()
    {
        selector = new GameObject("Sniper Levels", typeof(RectTransform)).GetComponent<RectTransform>();
        selector.SetParent(transform, false);
        selector.anchorMin = selector.anchorMax = new Vector2(0.5f, 0f);
        selector.sizeDelta = new Vector2(580f, 88f);
        for (int i = 0; i < choices.Length; i++)
        {
            int level = i + 1;
            var view = new GameObject($"Level {level}", typeof(RectTransform), typeof(Image), typeof(Button));
            view.transform.SetParent(selector, false);
            var rect = (RectTransform)view.transform;
            rect.sizeDelta = new Vector2(184f, 88f);
            rect.anchoredPosition = new Vector2((i - 1) * 194f, 0f);
            var button = choices[i] = view.GetComponent<Button>();
            var background = view.GetComponent<Image>();
            background.sprite = sniperIcon.image.sprite;
            background.type = Image.Type.Sliced;
            button.targetGraphic = background;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => Choose(level));

            var text = captions[i] = new GameObject("Label", typeof(RectTransform))
                .AddComponent<TextMeshProUGUI>();
            text.transform.SetParent(rect, false);
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = new Vector2(6f, 3f);
            text.rectTransform.offsetMax = new Vector2(-6f, -3f);
            text.font = selectionFont;
            text.fontSize = 25f;
            text.enableAutoSizing = true;
            text.fontSizeMin = 14f;
            text.fontSizeMax = 25f;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
        }
    }
}
