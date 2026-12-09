using System.Collections.Generic;
using Tycoon;
using UnityEngine;
using UnityEngine.UI;

public class Shop : MonoBehaviour
{
    private static readonly List<Shop> AllShops = new List<Shop>();

    [SerializeField] private BuildingListUI buildingSectionUI;
    [SerializeField] private ShopSectionUI playerSectionUI;
    [SerializeField] private ShopSectionUI turretSectionUI;
    [SerializeField] private ShopSectionUI oilSectionUI;
    [SerializeField] private Button openButton;
    [SerializeField] private GameObject shopUiPrefab;
    [SerializeField] private Transform panelPosition;

    private GameObject panelRoot;
    private VillageShopPanel panel;
    private VillageManagement village;
    private bool ownsPanel;

    private void Awake()
    {
        if (openButton != null)
        {
            openButton.onClick.AddListener(Toggle);
            ButtonPressFeedback.Attach(openButton);
        }
        else
            DeliveryView.BindScaledClick(gameObject, Toggle);
    }

    private void OnEnable()
    {
        AllShops.Add(this);
        VillageManagement.InstanceReady += AttachVillage;
        AttachVillage(VillageManagement.Instance);
    }

    private void OnDisable()
    {
        AllShops.Remove(this);
        VillageManagement.InstanceReady -= AttachVillage;
        AttachVillage(null);
        CloseShop();
    }

    private void OnDestroy()
    {
        if (openButton != null)
            openButton.onClick.RemoveListener(Toggle);
        if (ownsPanel)
            DeliveryView.Remove(panelRoot);
    }

    private void Toggle()
    {
        if (panelRoot != null && panelRoot.activeSelf)
        {
            if (!DeliveryWindows.OpenedThisFrame(panelRoot))
                CloseShop();
        }
        else
            OpenShop();
    }

    public void OpenShop()
    {
        if (!EnsurePanel())
            return;

        AttachVillage(VillageManagement.EnsureInstance());
        DeliveryWindows.Open(panelRoot);
        panel.SelectCategory(0);
    }

    public void CloseShop()
    {
        if (panelRoot != null)
            panelRoot.SetActive(false);
    }

    public static void CloseAllShops()
    {
        foreach (Shop shop in AllShops)
            if (shop != null)
                shop.CloseShop();
    }

    private bool EnsurePanel()
    {
        if (panelRoot != null)
            return panel != null;
        if (shopUiPrefab == null)
        {
            Debug.LogWarning("Shop: shop UI 프리팹을 등록하세요.", this);
            return false;
        }

        ownsPanel = !shopUiPrefab.scene.IsValid();
        panelRoot = DeliveryView.ResolvePanel(shopUiPrefab, panelPosition);
        panelRoot.SetActive(false);
        panel = panelRoot.GetComponent<VillageShopPanel>();
        if (panel == null)
        {
            Debug.LogWarning("shop UI 프리팹에 VillageShopPanel이 필요합니다.", this);
            return false;
        }

        panel.Bind(new ShopSectionUI[]
        {
            ResolveSceneSection(buildingSectionUI),
            ResolveSceneSection(playerSectionUI),
            ResolveSceneSection(oilSectionUI),
            ResolveSceneSection(turretSectionUI)
        });
        DeliveryPointer.Bind(panelRoot, (screen, finger) => { });
        DeliveryWindows.Register(panelRoot, CloseShop, panelRoot.GetComponent<BoxCollider2D>(),
            openButton != null ? openButton.gameObject : gameObject);
        return true;
    }

    private static ShopSectionUI ResolveSceneSection(ShopSectionUI section)
    {
        if (section == null || section.gameObject.scene.IsValid())
            return section;

        foreach (ShopSectionUI candidate in FindObjectsByType<ShopSectionUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (candidate.gameObject.scene.isLoaded && candidate.name == section.name && candidate.GetType() == section.GetType())
                return candidate;

        return section;
    }

    private void AttachVillage(VillageManagement instance)
    {
        if (village == instance)
            return;
        if (village != null)
        {
            village.SaveDataChanged -= OnSaveChanged;
            village.ResourceChanged -= OnResourceChanged;
        }
        village = instance;
        if (village != null)
        {
            village.SaveDataChanged += OnSaveChanged;
            village.ResourceChanged += OnResourceChanged;
        }
        RefreshOpenPanel();
    }

    private void OnSaveChanged(VillageManagement.VillageSaveData _) => RefreshOpenPanel();

    private void OnResourceChanged(VillageManagement.ResourceSnapshot state)
    {
        if (state.type == VillageManagement.ResourceType.Oxygen)
            RefreshOpenPanel();
    }

    private void RefreshOpenPanel()
    {
        if (panel != null && panelRoot.activeInHierarchy)
            panel.RefreshSelectedItem();
    }
}
