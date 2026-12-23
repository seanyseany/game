using UnityEngine;

public abstract class ShopSectionUI : MonoBehaviour
{
    internal abstract void RefreshShopCatalog();
    internal abstract int ShopItemCount { get; }
    internal abstract int ResolveShopIndex(int slot, GameObject source);
    internal abstract ShopItem GetShopItem(int index);
    internal abstract void BuyShopItem(int index);

    public abstract string SectionTitle { get; }

    public abstract void ShowSection(RectTransform contentRoot);

    public abstract void HideSection();
}

internal readonly struct ShopItem
{
    internal readonly string Title;
    internal readonly string Details;
    internal readonly string Price;
    internal readonly Sprite Sprite;
    internal readonly bool CanBuy;

    internal ShopItem(string title, string status, string price, Sprite sprite, bool canBuy)
    {
        Title = title;
        Details = string.IsNullOrEmpty(price) ? status : status + "\n" + price;
        Price = price;
        Sprite = sprite;
        CanBuy = canBuy;
    }

    internal static string LevelPrice(int level, int price) => $"{level}렙 O2 {price}";
}
