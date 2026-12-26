using System;
using System.Collections.Generic;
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
        [Tooltip("UI sprite 폴더의 상품 상자 프리팹입니다. txt pos에 상품 정보, button pos에 구매 버튼이 표시됩니다. 비우면 기본 상자와 상품 이미지를 사용합니다.")]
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
    [SerializeField] private BoxCollider2D boxRange;
    [SerializeField] private Transform leftPosition;
    [SerializeField] private Transform rightPosition;
    [SerializeField] private Sprite boxSprite;
    [SerializeField] private Color selectedTint = new Color(1f, 0.42f, 0.1f);
    [SerializeField] private BoxCollider2D scrollBar;
    [SerializeField] private BoxCollider2D scrollButton;
    [SerializeField] private SpriteRenderer buyButtonPrefab;
    [SerializeField] private SpriteRenderer unavailableButtonPrefab;
    [SerializeField] private Button listBoxPrefab;
    [SerializeField] private VillageShopItemInfo defaultInformationPrefab;
    [SerializeField] private Sprite[] playerSprites;

    private const float PixelsPerUnit = 100f;
    private const float RowSpacing = 12f;
    private const float ListVerticalPadding = 20f;

    private readonly List<(SpriteRenderer background, Color original, VillageShopItemInfo info)> cards = new();
    private readonly List<(int catalogIndex, ItemPresentation presentation)> rows = new();
    private SpriteRenderer[] iconSelections;
    private Sprite iconSelectionSprite;
    private Sprite maskSprite;
    private Color selectionColor;
    private float edgeSharpness;
    private Vector2 iconSelectionScale;
    private ShopSectionUI[] sections;
    private ScrollRect listScroll;
    private int selectedCategory;
    private int selectedRow = -1;
    private bool confirmingPurchase;

    internal void Bind(ShopSectionUI[] catalogSections)
    {
        sections = catalogSections;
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

        // RectMask2D clips canvas labels and input. SpriteMask clips the animated world sprites.
        var rangeGroup = boxRange.gameObject.AddComponent<SortingGroup>();
        rangeGroup.sortingOrder = GetComponent<SpriteRenderer>().sortingOrder + 1;
        Texture2D white = Texture2D.whiteTexture;
        maskSprite = Sprite.Create(white, new Rect(0, 0, white.width, white.height), Vector2.one * 0.5f,
            white.width, 0, SpriteMeshType.FullRect);
        var mask = new GameObject("Box Mask", typeof(SpriteMask)).GetComponent<SpriteMask>();
        mask.transform.SetParent(boxRange.transform, false);
        mask.transform.localPosition = boxRange.offset;
        mask.transform.localScale = new Vector3(boxRange.size.x, boxRange.size.y, 1f);
        mask.sprite = maskSprite;

        RectTransform listCanvas = CreateWorldCanvas(boxRange.transform, boxRange.offset, boxRange.size);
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

        DeliveryPointer.Bind(scrollBar.gameObject, (screen, finger) => BeginScrollBarDrag(screen, finger, false));
        DeliveryPointer.Bind(scrollButton.gameObject, (screen, finger) => BeginScrollBarDrag(screen, finger, true));
        DeliveryPointer.AddPressScale(scrollButton.gameObject);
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
        SelectRow(-1);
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
        RectTransform content = listScroll.content;
        // Destroy is deferred in play mode. Remove the previous category from the scroll content now.
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            Transform oldCard = content.GetChild(i);
            oldCard.gameObject.SetActive(false);
            oldCard.SetParent(null, false);
            DeliveryView.Remove(oldCard.gameObject);
        }
        cards.Clear();
        BindRows(section);

        Vector2 size = boxSprite.bounds.size * PixelsPerUnit;
        float stride = size.y + RowSpacing;
        int lines = (rows.Count + 1) / 2;
        float height = lines * size.y + Mathf.Max(0, lines - 1) * RowSpacing + ListVerticalPadding * 2f;
        content.sizeDelta = new Vector2(0f, height);
        listScroll.StopMovement();
        content.anchoredPosition = Vector2.zero;
        for (int i = 0; i < rows.Count; i++)
        {
            int index = i;
            Transform column = i % 2 == 0 ? leftPosition : rightPosition;
            float x = listScroll.viewport.InverseTransformPoint(column.position).x;
            var rect = CreateRect("Shop Box", content);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.sizeDelta = size;
            rect.anchoredPosition = new Vector2(x, -ListVerticalPadding - size.y * 0.5f - (i / 2) * stride);
            var hit = rect.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = hit;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => SelectRow(index));

            var (catalogIndex, presentation) = rows[i];
            SpriteRenderer background = CreateArtwork(rect, presentation?.showcasePrefab, section, catalogIndex,
                out Vector2 textPosition, out Transform buttonAnchor);
            var info = Instantiate(defaultInformationPrefab, rect, false);
            info.Bind(textPosition, size, buttonAnchor, () =>
            {
                if (selectedRow != index) SelectRow(index);
                BuySelectedItem();
            });
            cards.Add((background, background.color, info));
        }
        listScroll.verticalNormalizedPosition = 1f;
        UpdateScrollButton();
    }

    private SpriteRenderer CreateArtwork(RectTransform card, GameObject prefab, ShopSectionUI section,
        int catalogIndex, out Vector2 textPosition, out Transform buttonAnchor)
    {
        // Keep all cloned gameplay scripts inactive until Unity has removed them.
        var artwork = new GameObject("Artwork");
        artwork.SetActive(false);
        artwork.transform.SetParent(card, false);
        artwork.transform.localScale = Vector3.one * PixelsPerUnit;
        GameObject model = prefab != null ? Instantiate(prefab, artwork.transform, false) : null;
        bool waitForRemoval = false;
        if (model != null)
        {
            model.transform.localPosition = Vector3.zero;
            model.SetActive(true);
            foreach (var body in model.GetComponentsInChildren<Rigidbody2D>(true)) body.simulated = false;
            foreach (var hitbox in model.GetComponentsInChildren<Collider2D>(true)) hitbox.enabled = false;
            foreach (var animator in model.GetComponentsInChildren<Animator>(true)) animator.fireEvents = false;
            foreach (var group in model.GetComponentsInChildren<SortingGroup>(true)) group.enabled = false;
            foreach (var script in model.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (script == null) continue;
                if (Application.isPlaying)
                {
                    Destroy(script);
                    waitForRemoval = true;
                }
                else DestroyImmediate(script);
            }
        }

        Transform marker = model != null ? model.transform.Find("txt pos") : null;
        SpriteRenderer background = marker != null ? model.GetComponent<SpriteRenderer>() : null;
        if (background == null)
        {
            background = artwork.AddComponent<SpriteRenderer>();
            background.sprite = boxSprite;
            if (model == null)
            {
                var fallback = new GameObject("Product", typeof(SpriteRenderer)).GetComponent<SpriteRenderer>();
                fallback.transform.SetParent(artwork.transform, false);
                fallback.sprite = selectedCategory == 1 && catalogIndex < playerSprites.Length
                    ? playerSprites[catalogIndex] : section.GetShopItem(catalogIndex).Sprite;
                model = fallback.gameObject;
            }
            FitProduct(model, artwork.transform);
        }
        textPosition = marker != null ? (Vector2)card.InverseTransformPoint(marker.position) : new Vector2(62f, 0f);
        buttonAnchor = model.transform.Find("button pos");
        if (buttonAnchor == null)
        {
            buttonAnchor = new GameObject("button pos").transform;
            buttonAnchor.SetParent(artwork.transform, false);
            buttonAnchor.position = card.TransformPoint(new Vector2(card.rect.xMax - 47f, card.rect.yMin + 18f));
        }
        // Some authored child renderers use lower sorting orders than the box itself.
        background.sortingOrder = -1;
        foreach (var sprite in artwork.GetComponentsInChildren<SpriteRenderer>(true))
            sprite.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
        if (waitForRemoval) StartCoroutine(ShowAfterScriptsRemoved(artwork));
        else artwork.SetActive(true);
        return background;
    }

    private static void FitProduct(GameObject model, Transform parent)
    {
        Bounds? bounds = null;
        foreach (var part in model.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (!part.enabled || part.sprite == null) continue;
            Bounds combined = bounds ?? part.bounds;
            combined.Encapsulate(part.bounds);
            bounds = combined;
        }
        if (!bounds.HasValue) return;
        Vector3 size = parent.InverseTransformVector(bounds.Value.size);
        float fit = Mathf.Min(1.1f / Mathf.Max(size.x, 0.01f), 1.4f / Mathf.Max(size.y, 0.01f));
        model.transform.localPosition = Vector3.left * 0.53f - parent.InverseTransformPoint(bounds.Value.center) * fit;
        model.transform.localScale *= fit;
    }

    private static System.Collections.IEnumerator ShowAfterScriptsRemoved(GameObject artwork)
    {
        yield return null;
        if (artwork != null) artwork.SetActive(true);
    }

    private void SelectRow(int index)
    {
        selectedRow = index;
        confirmingPurchase = false;
        RefreshSelectedItem();
    }

    internal void RefreshSelectedItem()
    {
        ShopSectionUI section = sections[selectedCategory];
        bool canBuy = false;
        for (int i = 0; i < cards.Count; i++)
        {
            var (background, original, info) = cards[i];
            bool selected = i == selectedRow;
            background.color = selected ? original * selectedTint : original;
            ShopItem item = section.GetShopItem(rows[i].catalogIndex);
            if (selected) canBuy = item.CanBuy;
            info.Show(item, selected && item.CanBuy && confirmingPurchase,
                item.CanBuy ? buyButtonPrefab : unavailableButtonPrefab);
        }
        if (!canBuy) confirmingPurchase = false;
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
        if (DeliveryRuntime.Current != null)
            DeliveryRuntime.Current.CancelDrag(this);
    }

    private void OnDestroy()
    {
        DestroySelectionSprite(iconSelectionSprite);
        if (Application.isPlaying) Destroy(maskSprite);
        else DestroyImmediate(maskSprite);
    }

    private void RefreshSelectionStyle()
    {
        listBoxPrefab.TryGetComponent(out VillageShopSelectionStyle style);
        selectionColor = style != null ? style.SelectionColor : VillageShopSelectionStyle.DefaultColor;
        iconSelectionScale = style != null ? style.IconScale : VillageShopSelectionStyle.DefaultIconScale;
        float sharpness = style != null ? style.EdgeSharpness : VillageShopSelectionStyle.DefaultSharpness;
        bool sharpnessChanged = !Mathf.Approximately(edgeSharpness, sharpness);

        edgeSharpness = sharpness;
        float featherScale = Mathf.Lerp(1.75f, 0.25f, edgeSharpness);
        if (iconSelectionSprite == null || sharpnessChanged)
        {
            DestroySelectionSprite(iconSelectionSprite);
            iconSelectionSprite = CreateSelectionSprite(new Vector2(64f, 64f), featherScale);
        }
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

    private static Sprite CreateSelectionSprite(Vector2 size, float featherScale)
    {
        const float cornerRadius = 14f;
        float feather = 5f * featherScale;
        int width = Mathf.Clamp(Mathf.CeilToInt(size.x), 1, 1024);
        int height = Mathf.Clamp(Mathf.CeilToInt(size.y), 1, 1024);
        Vector2 outerHalf = (size - Vector2.one) * 0.5f;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var point = new Vector2(((x + 0.5f) / width - 0.5f) * size.x,
                    ((y + 0.5f) / height - 0.5f) * size.y);
                float alpha = Mathf.SmoothStep(0f, 1f, RoundedRectDepth(point, outerHalf, cornerRadius) / feather);
                pixels[y * width + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        Vector4 border = new Vector4(20, 20, 20, 20);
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
