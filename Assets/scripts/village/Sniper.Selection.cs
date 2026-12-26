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
    [SerializeField, Tooltip("스나이퍼 컬렉션의 중심 위치입니다. 비워두면 Sniper lev pos를 찾습니다.")]
    private Transform sniperLevPos;
    [SerializeField] private GameObject sniperCollectionPrefab;
    [SerializeField] private GameObject sniperUiBulletPrefab;
    [SerializeField] private Tier level1 = new Tier(1, 0, 4f);
    [SerializeField] private Tier level2 = new Tier(2, 30, 6f);
    [SerializeField] private Tier level3 = new Tier(3, 60, 8f);
    [SerializeField] private TMP_FontAsset selectionFont;
    [SerializeField] private Color selectedBorderColor = new Color32(255, 140, 24, 255);

    private const float RiseDistance = 0.26f;
    private const float RiseDuration = 0.22f;
    private const float RiseInterval = 0.075f;
    private const float EntranceDuration = RiseDuration + 2f * RiseInterval;
    private const float RecoilDistance = 0.075f;
    private const float RecoilDuration = 0.09f;
    private readonly Vector3[] restingPositions = new Vector3[3];
    private double? selectorOpenedAt;
    private readonly Button[] choices = new Button[3];
    private readonly Transform[] bulletPoints = new Transform[3];
    private readonly Transform[] characters = new Transform[3];
    private Transform recoilingCharacter;
    private Vector3 recoilOrigin;
    private double recoilStartedAt;
    private readonly SpriteRenderer[] borders = new SpriteRenderer[3];
    private readonly TMP_Text[] captions = new TMP_Text[3];
    private Transform selector;
    private VillageManagement village;
    public int SelectedLevel { get; private set; }

    private Tier Settings(int level) => level == 1 ? level1 : level == 2 ? level2 : level3;

    private void ShowSelector()
    {
        if (sniperLevPos == null) sniperLevPos = FindLevelPosition();
        if (selector == null) BuildSelector();
        // Keep clicks inside the sniper input hierarchy even for an external marker.
        bool underSniper = sniperLevPos != null && sniperLevPos.IsChildOf(transform);
        selector.SetParent(underSniper ? sniperLevPos : transform, false);
        selector.localPosition = Vector3.zero;
        selector.gameObject.SetActive(true);
        village = VillageManagement.EnsureInstance();
        village.SaveDataChanged += RefreshChoices;
        RefreshChoices(village.SaveData);
        selectorOpenedAt = Time.timeAsDouble;
        UpdateSelectorView();
    }

    private Transform FindLevelPosition()
    {
        const string markerName = "Sniper lev pos";
        foreach (Transform candidate in transform.root.GetComponentsInChildren<Transform>(true))
            if (candidate.name == markerName) return candidate;
        return GameObject.Find(markerName)?.transform;
    }

    private void UpdateSelectorView()
    {
        if (recoilingCharacter != null)
        {
            float progress = (float)(Time.timeAsDouble - recoilStartedAt) / RecoilDuration;
            if (progress >= 1f) ResetRecoil();
            else
            {
                float remaining = 1f - progress;
                recoilingCharacter.localPosition = recoilOrigin + Vector3.left * (RecoilDistance * remaining * remaining);
            }
        }

        if (selectorOpenedAt.HasValue)
            AnimateChoices((float)(Time.timeAsDouble - selectorOpenedAt.Value));

        if (SelectedLevel > 0 && borders[SelectedLevel - 1].color != selectedBorderColor)
            borders[SelectedLevel - 1].color = selectedBorderColor;

        if (selector.parent == sniperLevPos) return;
        Vector3 local = sniperLevPos != null
            ? transform.InverseTransformPoint(sniperLevPos.position)
            : new Vector3(0f, inputSurface.rectTransform.rect.yMin + 140f, 0f);
        local.z = 0f;
        if (selector.localPosition != local) selector.localPosition = local;
    }

    private void AnimateChoices(float elapsed)
    {
        for (int i = 0; i < choices.Length; i++)
        {
            // The item root carries the artwork, caption, border and touch collider together.
            Transform item = choices[i].transform.parent;
            float age = elapsed - i * RiseInterval;
            float remaining = 1f - Mathf.Clamp01(age / RiseDuration);
            item.localPosition = restingPositions[i] - Vector3.up * (RiseDistance * remaining * remaining);
            if (item.gameObject.activeSelf != (age >= 0f))
                item.gameObject.SetActive(age >= 0f);
        }
        if (elapsed >= EntranceDuration)
            selectorOpenedAt = null;
    }

    private void HideSelector()
    {
        ResetRecoil();
        if (village != null) village.SaveDataChanged -= RefreshChoices;
        village = null;
        if (selector == null) return;
        selector.gameObject.SetActive(false);
        if (selectorOpenedAt.HasValue) AnimateChoices(EntranceDuration);
    }

    private void ResetRecoil()
    {
        if (recoilingCharacter == null) return;
        recoilingCharacter.localPosition = recoilOrigin;
        recoilingCharacter = null;
    }

    private void PlaySelectorShot()
    {
        if (SelectedLevel == 0) return;
        ResetRecoil();
        recoilingCharacter = characters[SelectedLevel - 1];
        if (recoilingCharacter != null)
        {
            recoilOrigin = recoilingCharacter.localPosition;
            recoilStartedAt = Time.timeAsDouble;
            recoilingCharacter.localPosition = recoilOrigin + Vector3.left * RecoilDistance;
        }

        Transform point = bulletPoints[SelectedLevel - 1];
        if (point == null || sniperUiBulletPrefab == null) return;

        // A saved level can fire before its item has started rising.
        if (!point.gameObject.activeInHierarchy && selectorOpenedAt.HasValue)
            AnimateChoices(EntranceDuration);

        var bullet = Instantiate(sniperUiBulletPrefab, point, false);
        bullet.transform.localPosition = Vector3.zero;
        Destroy(bullet, 0.075f);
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
        if (SelectedLevel != selected)
        {
            remainingShots = 0;
            ResetRecoil();
        }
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
            borders[i].enabled = current;
            if (current) borders[i].color = selectedBorderColor;
            captions[i].color = current || canSelect ? Color.white : new Color32(200, 181, 189, 255);
            captions[i].text = $"Lv.{level}  {title}\n<size=80%><color=#FFDA8D>{status}</color></size>";
        }
    }

    private static SpriteRenderer AddFrameLayer(SpriteRenderer outline, string name, int order)
    {
        var layer = new GameObject(name).AddComponent<SpriteRenderer>();
        layer.gameObject.layer = outline.gameObject.layer;
        layer.transform.SetParent(outline.transform, false);
        layer.sprite = outline.sprite;
        layer.flipX = outline.flipX;
        layer.flipY = outline.flipY;
        layer.sortingLayerID = outline.sortingLayerID;
        layer.sortingOrder = order;
        return layer;
    }

    private static SpriteRenderer CreateBorder(SpriteRenderer outline)
    {
        // Separate the translucent backdrop from the opaque black rim so the highlight
        // sits behind the rim without being darkened by the panel's 80% alpha fill.
        var panel = AddFrameLayer(outline, "Panel", outline.sortingOrder - 2);
        panel.sharedMaterial = outline.sharedMaterial;
        panel.color = outline.color;
        var border = AddFrameLayer(outline, "Selection Border", outline.sortingOrder - 1);
        border.sharedMaterial = outline.sharedMaterial = Tycoon.RewardGlow.Material;
        outline.color = Color.black;

        var properties = new MaterialPropertyBlock();
        properties.SetFloat("_AlphaThreshold", 0.9f);
        outline.SetPropertyBlock(properties);
        border.SetPropertyBlock(properties);

        // Inset the highlight under the original frame, including its rounded corners.
        const float inset = 0.075f;
        Bounds bounds = outline.localBounds;
        Vector3 size = Vector3.Scale(bounds.size, outline.transform.localScale);
        var scale = new Vector3(1f - 2f * inset / size.x, 1f - 2f * inset / size.y, 1f);
        border.transform.localScale = scale;
        border.transform.localPosition = bounds.center - Vector3.Scale(bounds.center, scale);
        return border;
    }

    private void BuildSelector()
    {
        // The collection is authored in sprite units. Scale it once for the HUD canvas.
        selector = Instantiate(sniperCollectionPrefab, transform, false).transform;
        selector.name = sniperCollectionPrefab.name;
        selector.localScale *= 140f;
        for (int i = 0; i < choices.Length; i++)
        {
            int level = i + 1;
            Transform item = selector.Find($"sniper {level}");
            restingPositions[i] = item.localPosition;
            bulletPoints[i] = item.Find("bullet point");
            characters[i] = item.Find("char");
            borders[i] = CreateBorder(item.Find("outline").GetComponent<SpriteRenderer>());
            var box = item.GetComponent<BoxCollider2D>();
            var view = new GameObject("Select", typeof(RectTransform), typeof(SniperChoiceGraphic), typeof(Button));
            view.transform.SetParent(item, false);
            var graphic = view.GetComponent<SniperChoiceGraphic>();
            graphic.Bind(box);
            var button = choices[i] = view.GetComponent<Button>();
            button.targetGraphic = graphic;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => Choose(level));

            const float pixelsPerUnit = 64f;
            Transform marker = item.Find("txt pos");
            var text = captions[i] = new GameObject("Label", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            text.rectTransform.SetParent(marker, false);
            text.rectTransform.localPosition = Vector3.zero;
            text.rectTransform.localScale = new Vector3(1f, 1f / marker.localScale.y, 1f) / pixelsPerUnit;
            text.rectTransform.sizeDelta = new Vector2(box.size.x - 0.2f, 1.05f) * pixelsPerUnit;
            text.font = selectionFont;
            text.fontSize = 25f;
            text.enableAutoSizing = true;
            text.fontSizeMin = 14f;
            text.fontSizeMax = 25f;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            text.outlineWidth = 0.28f;
            text.fontMaterial.EnableKeyword("OUTLINE_ON");
        }
    }
}
