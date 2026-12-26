using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class VillageShopItemInfo : MonoBehaviour
{
    [SerializeField] private Text details;
    [SerializeField, HideInInspector] private Button purchaseButton;
    private Transform buttonAnchor;
    private SpriteRenderer buttonArtwork;

    internal void Bind(Vector2 position, Vector2 boxSize, Transform anchor, UnityEngine.Events.UnityAction buy)
    {
        RectTransform panel = (RectTransform)transform;
        panel.anchorMin = panel.anchorMax = Vector2.one * 0.5f;
        panel.anchoredPosition = position;
        // The text sits beside buildings and players, and underneath oil equipment.
        Vector2 inset = new Vector2(Mathf.Abs(position.x) + 20f, Mathf.Abs(position.y) + 16f);
        panel.sizeDelta = Vector2.Max(boxSize - inset * 2f, Vector2.one * 40f);
        if (details == null)
            details = VillageShopPanel.AddLabel(VillageShopPanel.CreateRect("Details", transform), 17);
        details.rectTransform.anchorMin = Vector2.zero;
        details.rectTransform.anchorMax = Vector2.one;
        details.rectTransform.offsetMin = details.rectTransform.offsetMax = Vector2.zero;
        details.resizeTextMinSize = 10;
        details.resizeTextMaxSize = 18;
        details.resizeTextForBestFit = true;
        details.raycastTarget = false;
        buttonAnchor = anchor;
        purchaseButton.onClick.AddListener(buy);
        ButtonPressFeedback.Attach(purchaseButton);
        purchaseButton.gameObject.SetActive(true);
        VillageShopPanel.EnsureLabelFont(details);
    }

    private void LateUpdate()
    {
        if (buttonArtwork != null && buttonAnchor != null) SyncButtonLayout();
    }

    private void SyncButtonLayout()
    {
        // Convert the template's size at the authored anchor into the card canvas's units.
        var rect = purchaseButton.image.rectTransform;
        Matrix4x4 anchorToPanel = transform.worldToLocalMatrix * buttonAnchor.localToWorldMatrix;
        Vector3 size = Vector3.Scale(buttonArtwork.sprite.bounds.size, buttonArtwork.transform.localScale);
        Vector2 dimensions = new Vector2(anchorToPanel.MultiplyVector(Vector3.right * size.x).magnitude,
            anchorToPanel.MultiplyVector(Vector3.up * size.y).magnitude);
        Vector2 position = anchorToPanel.MultiplyPoint3x4(Vector3.zero);
        if (rect.anchoredPosition != position) rect.anchoredPosition = position;
        if (rect.sizeDelta != dimensions) rect.sizeDelta = dimensions;
    }

    internal void Show(ShopItem item, bool confirming, SpriteRenderer artwork)
    {
        buttonArtwork = artwork;
        purchaseButton.image.sprite = artwork.sprite;
        SyncButtonLayout();
        purchaseButton.interactable = item.CanBuy;
        string text = confirming
            ? $"{item.Title}\n{item.Price}\n한 번 더 눌러 구매 확인"
            : item.Details;
        if (details.text == text) return;

        // Leave status messages free to wrap, but keep names and prices together where possible.
        var settings = details.GetGenerationSettings(Vector2.zero);
        settings.resizeTextForBestFit = false;
        settings.fontSize = 18;
        float width = details.cachedTextGeneratorForLayout.GetPreferredWidth(item.Title + "\n" + item.Price, settings);
        float available = details.rectTransform.rect.width * details.pixelsPerUnit;
        details.resizeTextMaxSize = Mathf.Clamp(Mathf.FloorToInt(18f * available / Mathf.Max(width, 1f)), 10, 18);
        details.text = text;
    }
}
