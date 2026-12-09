using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class VillageShopItemInfo : MonoBehaviour
{
    [SerializeField] private Text details;
    [SerializeField, HideInInspector] private Button purchaseButton;

    internal void Bind()
    {
        if (details == null)
        {
            RectTransform rect = VillageShopPanel.CreateRect("Details", transform);
            rect.anchorMin = new Vector2(0f, 0.3f);
            rect.anchorMax = Vector2.one;
            details = VillageShopPanel.AddLabel(rect, 17);
        }
        if (purchaseButton != null)
            purchaseButton.gameObject.SetActive(false);
        VillageShopPanel.EnsureLabelFont(details);
    }

    internal void Show(ShopItem item, bool confirming)
    {
        details.text = confirming
            ? $"{item.Title}\n{item.Prices}\n한 번 더 눌러 구매 확인"
            : string.IsNullOrEmpty(item.Prices) ? item.Status : item.Status + "\n" + item.Prices;
    }
}
