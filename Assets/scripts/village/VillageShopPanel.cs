using System;
using System.Collections.Generic;
using TMPro;
using Tycoon;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class VillageShopPanel : MonoBehaviour
{
    [Serializable]
    private sealed class ItemPresentation
    {
        [Tooltip("상품 원본 프리팹을 등록하면 해당 상품의 정보와 구매 상태를 연결합니다. 플레이어는 VillageManagement, 리프트는 Lift 원본을 사용합니다.")]
        public GameObject informationPrefab;
        [Tooltip("상점 미리보기용 프리팹. 자식 스프라이트와 애니메이션을 표시하며 게임 로직은 실행하지 않습니다. 비워 두면 기존 상품 이미지를 사용합니다.")]
        public GameObject showcasePrefab;
    }

    [Serializable]
    private sealed class Category
    {
        public BoxCollider2D icon;
        [Tooltip("쇼케이스와 상품 원본을 한 쌍으로 등록합니다. 오일, 터렛, 플레이어는 구매 슬롯 순서에 맞추세요.")]
        public ItemPresentation[] items = Array.Empty<ItemPresentation>();
    }

    [SerializeField, Tooltip("Building, Player, Oil, Turret 순서입니다.")]
    private Category[] categories = new Category[4];
    [SerializeField] private BoxCollider2D listScreen;
    [SerializeField] private BoxCollider2D scrollBar;
    [SerializeField] private BoxCollider2D scrollButton;
    [SerializeField] private BoxCollider2D buyButton;
    [SerializeField] private GameObject unavailableButton;
    [SerializeField] private SpriteRenderer showcase;
    [SerializeField] private Transform informationPosition;
    [SerializeField] private Button listBoxPrefab;
    [SerializeField] private VillageShopItemInfo defaultInformationPrefab;
    [SerializeField] private Sprite[] playerSprites;

    private const float PixelsPerUnit = 100f;
    private const float RowSpacing = 12f;
    private const float ListHorizontalPadding = 20f;
    private const float ListVerticalPadding = 10f;

    private readonly List<Image> rowSelections = new List<Image>();
    private readonly List<(int catalogIndex, ItemPresentation presentation)> rows = new();
    private SpriteRenderer[] iconSelections;
    private Sprite iconSelectionSprite;
    private Sprite rowSelectionSprite;
    private Color selectionColor;
    private float edgeSharpness;
    private Vector2 iconSelectionScale;
    private Vector2 rowSelectionScale;
    private ShopSectionUI[] sections;
    private ScrollRect listScroll;
    private RectTransform informationCanvas;
    private VillageShopItemInfo currentInfo;
    private int selectedCategory;
    private int selectedRow = -1;
    private bool confirmingPurchase;
    private Vector3 showcaseScale;
    private GameObject currentShowcasePrefab;
    private GameObject showcaseRoot;

    private Vector2 RowSize => new Vector2(listScreen.size.x * PixelsPerUnit - 2f * ListHorizontalPadding,
        ((RectTransform)listBoxPrefab.transform).sizeDelta.y);

    internal void Bind(ShopSectionUI[] catalogSections)
    {
        sections = catalogSections;
        showcaseScale = showcase.transform.localScale;
        RefreshSelectionStyle();
        iconSelections = new SpriteRenderer[categories.Length];
        for (int i = 0; i < categories.Length; i++)
        {
            int index = i;
            BoxCollider2D icon = categories[i].icon;
            if (icon == null)
                continue;
            DeliveryView.BindScaledClick(icon.gameObject, () => SelectCategory(index));
            iconSelections[i] = CreateIconSelection(icon);
        }

        RectTransform listCanvas = CreateWorldCanvas(listScreen.transform, listScreen.offset, listScreen.size);
        RectTransform viewport = CreateRect("Viewport", listCanvas);
        Image inputSurface = viewport.gameObject.AddComponent<Image>();
        inputSurface.color = Color.clear;
        viewport.gameObject.AddComponent<RectMask2D>();
        RectTransform content = CreateRect("Rows", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f);
        listScroll = viewport.gameObject.AddComponent<ScrollRect>();
        listScroll.viewport = viewport;
        listScroll.content = content;
        listScroll.horizontal = false;
        listScroll.movementType = ScrollRect.MovementType.Clamped;
        listScroll.scrollSensitivity = 35f;
        listScroll.onValueChanged.AddListener(_ => UpdateScrollButton());

        informationCanvas = CreateWorldCanvas(informationPosition, Vector2.zero, new Vector2(3.1f, 1.35f));
        DeliveryPointer.Bind(scrollBar.gameObject, (screen, finger) => BeginScrollBarDrag(screen, finger, false));
        DeliveryPointer.Bind(scrollButton.gameObject, (screen, finger) => BeginScrollBarDrag(screen, finger, true));
        DeliveryPointer.AddPressScale(scrollButton.gameObject);
        DeliveryView.BindScaledRelease(buyButton, this, BuySelectedItem);
        SetPurchaseButtons(false);
    }

    internal void SelectCategory(int index)
    {
        RefreshSelectionStyle();
        selectedCategory = index;
        for (int i = 0; i < iconSelections.Length; i++)
        {
            SpriteRenderer selection = iconSelections[i];
            if (selection == null)
                continue;

            SpriteRenderer artwork = categories[i].icon.GetComponent<SpriteRenderer>();
            selection.sprite = iconSelectionSprite;
            selection.size = Vector2.Scale(artwork.localBounds.size, iconSelectionScale);
            selection.color = selectionColor;
            selection.enabled = i == selectedCategory;
        }

        ShopSectionUI section = sections[index];
        if (section != null)
            section.RefreshShopCatalog();
        RebuildRows(section);
        SelectRow(rowSelections.Count > 0 ? 0 : -1);
    }

    private void BindRows(ShopSectionUI section)
    {
        rows.Clear();
        if (section == null) return;

        var items = categories[selectedCategory].items;
        var used = new bool[section.ShopItemCount];
        for (int slot = 0; slot < items.Length; slot++)
        {
            ItemPresentation presentation = items[slot];
            GameObject source = presentation?.informationPrefab;
            if (source == null) continue;
            int index = section.ResolveShopIndex(slot, source);
            if (index < 0 || used[index]) continue;
            used[index] = true;
            rows.Add((index, presentation));
        }

        // Unassigned or unavailable references must never put another product under a preview.
        for (int index = 0; index < used.Length; index++)
        {
            if (used[index]) continue;
            ItemPresentation fallback = index < items.Length ? items[index] : null;
            rows.Add((index, fallback?.informationPrefab == null ? fallback : null));
        }
    }

    private void RebuildRows(ShopSectionUI section)
    {
        for (int i = listScroll.content.childCount - 1; i >= 0; i--)
            DeliveryView.Remove(listScroll.content.GetChild(i).gameObject);
        rowSelections.Clear();

        BindRows(section);
        int count = rows.Count;
        Vector2 rowSize = RowSize;
        float rowStride = rowSize.y + RowSpacing;
        for (int i = 0; i < count; i++)
        {
            int index = i;
            Button row = Instantiate(listBoxPrefab, listScroll.content, false);
            RectTransform rect = (RectTransform)row.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = rowSize;
            rect.anchoredPosition = new Vector2(0f, -ListVerticalPadding - index * rowStride);
            row.onClick.AddListener(() => SelectRow(index));
            ButtonPressFeedback.Attach(row);
            string title = section.GetShopItem(rows[index].catalogIndex).Title;
            TMP_Text label = row.GetComponentInChildren<TMP_Text>();
            if (label != null)
            {
                label.text = title;
            }
            else
            {
                Text legacyLabel = row.GetComponentInChildren<Text>() ?? AddLabel(CreateRect("Label", rect), 24);
                EnsureLabelFont(legacyLabel);
                legacyLabel.text = title;
            }
            RectTransform selectionRect = CreateRect("Selection", rect);
            selectionRect.SetAsFirstSibling();
            selectionRect.localScale = new Vector3(rowSelectionScale.x, rowSelectionScale.y, 1f);
            Image selection = selectionRect.gameObject.AddComponent<Image>();
            selection.sprite = rowSelectionSprite;
            selection.color = selectionColor;
            selection.raycastTarget = false;
            selection.enabled = false;
            rowSelections.Add(selection);
        }

        float height = count == 0 ? 0f : count * rowStride - RowSpacing + ListVerticalPadding * 2f;
        listScroll.content.sizeDelta = new Vector2(0f, height);
        listScroll.StopMovement();
        listScroll.content.anchoredPosition = Vector2.zero;
        listScroll.verticalNormalizedPosition = 1f;
        UpdateScrollButton();
    }

    private void SelectRow(int index)
    {
        selectedRow = index;
        confirmingPurchase = false;
        for (int i = 0; i < rowSelections.Count; i++)
            rowSelections[i].enabled = i == index;
        RefreshSelectedItem();
    }

    internal void RefreshSelectedItem()
    {
        bool hasItem = TryGetSelectedItem(out _, out ShopItem item);
        bool canBuy = hasItem && item.CanBuy;
        SetPurchaseButtons(canBuy);
        if (!canBuy)
            confirmingPurchase = false;

        if (!hasItem)
        {
            ShowPreview(null, null);
            if (currentInfo != null)
                currentInfo.gameObject.SetActive(false);
            return;
        }

        var (catalogIndex, presentation) = rows[selectedRow];
        Sprite fallback = selectedCategory == 1 && catalogIndex < playerSprites.Length ? playerSprites[catalogIndex] : item.Sprite;
        ShowPreview(presentation?.showcasePrefab, fallback);

        if (currentInfo == null)
        {
            if (defaultInformationPrefab == null) return;
            currentInfo = Instantiate(defaultInformationPrefab, informationCanvas, false);
            currentInfo.Bind();
        }
        currentInfo.gameObject.SetActive(true);
        currentInfo.Show(item, confirmingPurchase);
    }

    private static float PreviewFit(Vector3 size) =>
        Mathf.Min(2.45f / Mathf.Max(size.x, 0.01f), 1.5f / Mathf.Max(size.y, 0.01f));

    private void ShowPreview(GameObject prefab, Sprite fallback)
    {
        if (showcaseRoot != null && prefab != null && prefab == currentShowcasePrefab)
            return;

        ClearPreview();
        showcase.sprite = prefab == null ? fallback : null;
        showcase.transform.localScale = showcaseScale;
        if (prefab == null)
        {
            if (fallback != null)
                showcase.transform.localScale *= PreviewFit(fallback.bounds.size);
            return;
        }

        currentShowcasePrefab = prefab;
        showcaseRoot = new GameObject("Shop Preview", typeof(SortingGroup));
        showcaseRoot.SetActive(false);
        showcaseRoot.transform.SetParent(showcase.transform, false);
        var group = showcaseRoot.GetComponent<SortingGroup>();
        group.sortingLayerID = showcase.sortingLayerID;
        group.sortingOrder = showcase.sortingOrder;

        // Keep the clone inactive until gameplay components are gone, including Awake handlers.
        GameObject model = Instantiate(prefab, showcaseRoot.transform, false);
        model.transform.localPosition = Vector3.zero;
        model.SetActive(true);
        foreach (var body in model.GetComponentsInChildren<Rigidbody2D>(true)) body.simulated = false;
        foreach (var hitbox in model.GetComponentsInChildren<Collider2D>(true)) hitbox.enabled = false;
        foreach (var canvas in model.GetComponentsInChildren<Canvas>(true)) canvas.enabled = false;
        foreach (var animator in model.GetComponentsInChildren<Animator>(true)) animator.fireEvents = false;
        var scripts = model.GetComponentsInChildren<MonoBehaviour>(true);
        foreach (var script in scripts)
        {
            if (script == null) continue;
            if (Application.isPlaying) Destroy(script);
            else DestroyImmediate(script);
        }
        if (Application.isPlaying && scripts.Length > 0)
            StartCoroutine(ShowAfterScriptsRemoved(showcaseRoot));
        else
            FitPreview(showcaseRoot);
    }

    private System.Collections.IEnumerator ShowAfterScriptsRemoved(GameObject root)
    {
        yield return null;
        if (root != null && root == showcaseRoot)
            FitPreview(root);
    }

    private void FitPreview(GameObject root)
    {
        root.SetActive(true);
        Bounds? bounds = null;
        foreach (var part in root.GetComponentsInChildren<SpriteRenderer>())
        {
            if (!part.enabled || part.sprite == null) continue;
            Bounds combined = bounds ?? part.bounds;
            combined.Encapsulate(part.bounds);
            bounds = combined;
        }
        if (!bounds.HasValue) return;

        Transform anchor = showcase.transform;
        float fit = PreviewFit(anchor.InverseTransformVector(bounds.Value.size));
        root.transform.localScale = Vector3.one * fit;
        root.transform.localPosition = -anchor.InverseTransformPoint(bounds.Value.center) * fit;
    }

    private void ClearPreview()
    {
        DeliveryView.Remove(showcaseRoot);
        showcaseRoot = null;
        currentShowcasePrefab = null;
    }

    private void BuySelectedItem()
    {
        if (!TryGetSelectedItem(out ShopSectionUI section, out ShopItem item) || !item.CanBuy)
        {
            RefreshSelectedItem();
            return;
        }
        if (section is BuildingListUI && !confirmingPurchase)
        {
            confirmingPurchase = true;
            RefreshSelectedItem();
            return;
        }

        confirmingPurchase = false;
        section.BuyShopItem(rows[selectedRow].catalogIndex);
        if (isActiveAndEnabled)
            RefreshSelectedItem();
    }

    private bool TryGetSelectedItem(out ShopSectionUI section, out ShopItem item)
    {
        section = sections[selectedCategory];
        if (section != null && selectedRow >= 0 && selectedRow < rows.Count &&
            rows[selectedRow].catalogIndex < section.ShopItemCount)
        {
            item = section.GetShopItem(rows[selectedRow].catalogIndex);
            return true;
        }

        item = default;
        return false;
    }

    private void SetPurchaseButtons(bool canBuy)
    {
        if (buyButton != null)
            buyButton.gameObject.SetActive(canBuy);
        if (unavailableButton != null)
            unavailableButton.SetActive(!canBuy);
    }

    private bool CanScroll => listScroll.content.rect.height > listScroll.viewport.rect.height;

    private void GetScrollBounds(out float bottom, out float top)
    {
        float halfThumb = scrollButton.size.y * Mathf.Abs(scrollButton.transform.localScale.y) * 0.5f;
        float thumbOffset = scrollButton.offset.y * scrollButton.transform.localScale.y;
        float travel = Mathf.Max(0f, scrollBar.size.y * 0.5f - halfThumb);
        bottom = scrollBar.offset.y - travel - thumbOffset;
        top = scrollBar.offset.y + travel - thumbOffset;
    }

    private void UpdateScrollButton()
    {
        GetScrollBounds(out float bottom, out float top);
        Vector3 position = scrollButton.transform.localPosition;
        position.y = CanScroll ? Mathf.Lerp(bottom, top, listScroll.verticalNormalizedPosition) : top;
        scrollButton.transform.localPosition = position;
        scrollButton.enabled = CanScroll;
    }

    private void BeginScrollBarDrag(Vector2 screen, int finger, bool keepThumbOffset)
    {
        if (!CanScroll)
            return;

        float grabOffset = keepThumbOffset ? ScreenToBarY(screen) - scrollButton.transform.localPosition.y : 0f;
        DeliveryRuntime.Ensure().BeginDrag(this, screen, finger, point =>
        {
            GetScrollBounds(out float bottom, out float top);
            listScroll.StopMovement();
            listScroll.verticalNormalizedPosition = Mathf.InverseLerp(bottom, top, ScreenToBarY(point) - grabOffset);
            UpdateScrollButton();
        }, (_, cancelled) => { });
    }

    private float ScreenToBarY(Vector2 screen) => scrollBar.transform.InverseTransformPoint(
        DeliveryView.WorldPoint(screen, scrollBar.transform.position.z)).y;

    private void OnDisable()
    {
        ClearPreview();
        if (DeliveryRuntime.Current != null)
            DeliveryRuntime.Current.CancelDrag(this);
    }

    private void OnDestroy()
    {
        DestroySelectionSprite(iconSelectionSprite);
        DestroySelectionSprite(rowSelectionSprite);
    }

    private void RefreshSelectionStyle()
    {
        listBoxPrefab.TryGetComponent(out VillageShopSelectionStyle style);
        selectionColor = style != null ? style.SelectionColor : VillageShopSelectionStyle.DefaultColor;
        iconSelectionScale = style != null ? style.IconScale : VillageShopSelectionStyle.DefaultIconScale;
        Vector2 rowScale = style != null ? style.ListBoxScale : VillageShopSelectionStyle.DefaultListBoxScale;
        float sharpness = style != null ? style.EdgeSharpness : VillageShopSelectionStyle.DefaultSharpness;
        bool sharpnessChanged = !Mathf.Approximately(edgeSharpness, sharpness);

        edgeSharpness = sharpness;
        float featherScale = Mathf.Lerp(1.75f, 0.25f, edgeSharpness);
        if (iconSelectionSprite == null || sharpnessChanged)
        {
            DestroySelectionSprite(iconSelectionSprite);
            iconSelectionSprite = CreateSelectionSprite(new Vector2(64f, 64f), Vector2.zero, featherScale);
        }
        if (rowSelectionSprite == null || sharpnessChanged || rowSelectionScale != rowScale)
        {
            DestroySelectionSprite(rowSelectionSprite);
            // Cut out the center so the translucent row background keeps its original color.
            rowSelectionSprite = CreateSelectionSprite(Vector2.Scale(RowSize, rowScale), RowSize, featherScale);
        }
        rowSelectionScale = rowScale;
    }

    private static void DestroySelectionSprite(Sprite sprite)
    {
        if (sprite == null)
            return;
        Texture2D texture = sprite.texture;
        if (Application.isPlaying)
        {
            Destroy(sprite);
            Destroy(texture);
        }
        else
        {
            DestroyImmediate(sprite);
            DestroyImmediate(texture);
        }
    }

    private SpriteRenderer CreateIconSelection(BoxCollider2D icon)
    {
        SpriteRenderer artwork = icon.GetComponent<SpriteRenderer>();
        var effect = new GameObject("Selection", typeof(SpriteRenderer)).GetComponent<SpriteRenderer>();
        effect.transform.SetParent(icon.transform, false);
        Bounds artworkBounds = artwork.localBounds;
        effect.transform.localPosition = artworkBounds.center;
        effect.sprite = iconSelectionSprite;
        effect.drawMode = SpriteDrawMode.Sliced;
        effect.size = Vector2.Scale(artworkBounds.size, iconSelectionScale);
        effect.sortingLayerID = artwork.sortingLayerID;
        effect.sortingOrder = artwork.sortingOrder - 1;
        effect.color = selectionColor;
        effect.enabled = false;
        return effect;
    }

    private RectTransform CreateWorldCanvas(Transform parent, Vector2 center, Vector2 size)
    {
        RectTransform rect = CreateRect(DeliveryView.LabelCanvasName, parent);
        rect.localPosition = center;
        rect.localScale = Vector3.one / PixelsPerUnit;
        rect.sizeDelta = size * PixelsPerUnit;
        Canvas canvas = rect.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        canvas.overrideSorting = true;
        SortingGroup sorting = GetComponent<SortingGroup>();
        if (sorting != null)
        {
            canvas.sortingLayerID = sorting.sortingLayerID;
            canvas.sortingOrder = sorting.sortingOrder + 1;
        }
        rect.gameObject.AddComponent<GraphicRaycaster>();
        return rect;
    }

    internal static RectTransform CreateRect(string name, Transform parent)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        return rect;
    }

    internal static Text AddLabel(RectTransform rect, int size)
    {
        var label = rect.gameObject.AddComponent<Text>();
        label.font = GameTextFont.ForLegacyText;
        label.fontSize = size;
        label.color = new Color(1f, 0.94f, 0.91f);
        label.alignment = TextAnchor.MiddleCenter;
        label.raycastTarget = false;
        return label;
    }

    internal static void EnsureLabelFont(Text label)
    {
        if (label.font == null)
            label.font = GameTextFont.ForLegacyText;
    }

    private static Sprite CreateSelectionSprite(Vector2 size, Vector2 cutoutSize, float featherScale)
    {
        const float cornerRadius = 14f;
        const float cutoutRadius = 11f;
        bool hasCutout = cutoutSize != Vector2.zero;
        float feather = (hasCutout ? 2.5f : 5f) * featherScale;
        int width = Mathf.Clamp(Mathf.CeilToInt(size.x), 1, 1024);
        int height = Mathf.Clamp(Mathf.CeilToInt(size.y), 1, 1024);
        Vector2 outerHalf = (size - Vector2.one) * 0.5f;
        Vector2 cutoutHalf = (cutoutSize + Vector2.one) * 0.5f;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var point = new Vector2(((x + 0.5f) / width - 0.5f) * size.x,
                    ((y + 0.5f) / height - 0.5f) * size.y);
                float alpha = Mathf.SmoothStep(0f, 1f, RoundedRectDepth(point, outerHalf, cornerRadius) / feather);
                if (hasCutout)
                    alpha *= Mathf.Clamp01(-RoundedRectDepth(point, cutoutHalf, cutoutRadius) / featherScale);
                pixels[y * width + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        Vector4 border = hasCutout ? Vector4.zero : new Vector4(20, 20, 20, 20);
        return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), PixelsPerUnit,
            0, SpriteMeshType.FullRect, border);
    }

    private static float RoundedRectDepth(Vector2 point, Vector2 halfExtent, float radius)
    {
        var corner = new Vector2(Mathf.Abs(point.x), Mathf.Abs(point.y)) - halfExtent + Vector2.one * radius;
        float outside = Vector2.Max(corner, Vector2.zero).magnitude;
        float inside = Mathf.Min(0f, Mathf.Max(corner.x, corner.y));
        return radius - outside - inside;
    }
}
