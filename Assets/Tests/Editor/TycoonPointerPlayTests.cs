#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Tycoon;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;
using ResourceItem = Tycoon.Resources;

public sealed class TycoonPointerPlayTests
{
    private static string BoxSaveTestPath => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TycoonBoxPersistenceTest.json");

    [UnityTearDown] public IEnumerator Cleanup()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
        if (System.IO.File.Exists(BoxSaveTestPath)) System.IO.File.Delete(BoxSaveTestPath);
    }
    private static IEnumerator OpenVillageShop()
    {
        var root = new GameObject("Test village");
        root.SetActive(false);
        var template = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/VillageManagement.prefab");
        var village = Object.Instantiate(template, root.transform).GetComponent<VillageManagement>();
        Set(village, "loaded", true);
        Set(village, "autoSaveOnChange", false);
        village.transform.SetParent(null);
        yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/Village.unity",
            new LoadSceneParameters(LoadSceneMode.Single));
        village.SetCurrentOxygen(100);
        Object.FindFirstObjectByType<Shop>().OpenShop();
    }

    [UnityTest]
    public IEnumerator ShopShowsBuildingAndOilPrefabsWithoutRunningTheirGameplay()
    {
        yield return new EnterPlayMode();
        yield return OpenVillageShop();
        var panel = Object.FindFirstObjectByType<VillageShopPanel>();
        var settings = new SerializedObject(panel);
        var content = panel.GetComponentInChildren<UnityEngine.UI.ScrollRect>().content;
        // Clear one preview on the panel instance to exercise the automatic sprite fallback.
        foreach (int category in new[] { 0, 2 })
        {
            settings.Update();
            var items = settings.FindProperty("categories").GetArrayElementAtIndex(category).FindPropertyRelative("items");
            var first = items.GetArrayElementAtIndex(0);
            first.FindPropertyRelative("showcasePrefab").objectReferenceValue =
                first.FindPropertyRelative("informationPrefab").objectReferenceValue;
            items.GetArrayElementAtIndex(1).FindPropertyRelative("showcasePrefab").objectReferenceValue = null;
            settings.ApplyModifiedPropertiesWithoutUndo();
            Call(panel, "SelectCategory", category);
            var preview = content.GetChild(0).Find("Artwork");
            // ShowAfterScriptsRemoved resumes on a game frame, not an editor test tick.
            int deadline = Time.frameCount + 5;
            while (!preview.gameObject.activeInHierarchy && Time.frameCount < deadline)
                yield return null;
            Assert.IsTrue(preview.gameObject.activeInHierarchy);
            Assert.Greater(preview.GetComponentsInChildren<SpriteRenderer>().Length, 1);
            Assert.IsNull(preview.GetComponentInChildren<Building>());
            Assert.IsNull(preview.GetComponentInChildren<Oxygen>());
            foreach (var collider in preview.GetComponentsInChildren<Collider2D>()) Assert.IsFalse(collider.enabled);
            Call(panel, "RefreshSelectedItem");
            Assert.AreSame(preview, content.GetChild(0).Find("Artwork"));
            var fallback = content.GetChild(1).Find("Artwork/Product").GetComponent<SpriteRenderer>();
            Assert.IsNotNull(fallback.sprite);
            Assert.AreEqual(SpriteMaskInteraction.VisibleInsideMask, fallback.maskInteraction);
        }
        Shop.CloseAllShops();
        Assert.IsFalse(panel.gameObject.activeInHierarchy);
    }

    [UnityTest]
    public IEnumerator ShopDragScrollsBothColumnsAndClipsInputOutsideTheRange()
    {
        yield return new EnterPlayMode();
        yield return OpenVillageShop();
        yield return null;
        yield return null;
        var panel = Object.FindFirstObjectByType<VillageShopPanel>();
        var scroll = panel.GetComponentInChildren<UnityEngine.UI.ScrollRect>();
        var first = scroll.content.GetChild(0);
        var second = scroll.content.GetChild(1);
        var camera = Camera.main;
        Vector2 start = camera.WorldToScreenPoint(first.position);
        var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
        {
            position = start,
            pressPosition = start,
            pointerPressRaycast = new UnityEngine.EventSystems.RaycastResult
            {
                module = scroll.GetComponentInParent<UnityEngine.UI.GraphicRaycaster>()
            }
        };
        var left = first.position;
        var right = second.position;
        scroll.OnBeginDrag(pointer);
        pointer.position = camera.WorldToScreenPoint(first.position + scroll.viewport.TransformVector(Vector3.up * 250f));
        scroll.OnDrag(pointer);
        scroll.OnEndDrag(pointer);
        Assert.Greater(first.position.y, left.y);
        Assert.AreEqual(left.x, first.position.x, 0.001f);
        Assert.AreEqual(first.position.y - left.y, second.position.y - right.y, 0.001f);
        Assert.IsFalse(scroll.viewport.GetComponent<UnityEngine.UI.RectMask2D>().IsRaycastLocationValid(
            camera.WorldToScreenPoint(first.position), camera));
        Assert.IsNull(panel.transform.Find("buy button"));
        Assert.IsNull(panel.transform.Find("x button"));
        Call(panel, "SelectCategory", 1);
        yield return null;
        Assert.AreEqual(1f, scroll.verticalNormalizedPosition, 0.001f);
    }

    private static SpriteRenderer ShopButtonPrefab(bool canBuy) =>
        AssetDatabase.LoadAssetAtPath<GameObject>(canBuy ? "Assets/Prefabs/UI/buy button.prefab" :
            "Assets/Prefabs/UI/x button.prefab").GetComponent<SpriteRenderer>();

    [UnityTest]
    public IEnumerator ShopButtonsFollowSourcePrefabAndMarkerScale()
    {
        yield return new EnterPlayMode();
        yield return OpenVillageShop();
        var panel = Object.FindFirstObjectByType<VillageShopPanel>();
        var card = panel.GetComponentInChildren<UnityEngine.UI.ScrollRect>().content.GetChild(0);
        var anchor = card.Find("Artwork").GetChild(0).Find("button pos");
        var button = card.GetComponentInChildren<VillageShopItemInfo>().GetComponentInChildren<UnityEngine.UI.Button>();
        var buy = ShopButtonPrefab(true);
        var unavailable = ShopButtonPrefab(false);
        var settings = new SerializedObject(panel);
        Assert.AreSame(buy, settings.FindProperty("buyButtonPrefab").objectReferenceValue);
        Assert.AreSame(unavailable, settings.FindProperty("unavailableButtonPrefab").objectReferenceValue);

        void AssertSize(SpriteRenderer template)
        {
            var rect = button.image.rectTransform;
            Vector2 expected = Vector3.Scale(template.sprite.bounds.size, template.transform.localScale);
            Assert.AreEqual(expected.x, anchor.InverseTransformVector(rect.TransformVector(Vector3.right * rect.rect.width)).magnitude, .001f);
            Assert.AreEqual(expected.y, anchor.InverseTransformVector(rect.TransformVector(Vector3.up * rect.rect.height)).magnitude, .001f);
        }

        Assert.IsTrue(button.interactable);
        AssertSize(buy);
        anchor.localScale = new Vector3(.8f, 1.3f, 1f);
        int frame = Time.frameCount;
        while (Time.frameCount == frame) yield return null;
        AssertSize(buy);
        VillageManagement.Instance.SetCurrentOxygen(0);
        Assert.IsFalse(button.interactable);
        AssertSize(unavailable);
    }

    [UnityTest]
    public IEnumerator ShopPairsAuthoredPreviewsWithCatalogDetailsAndPurchase()
    {
        yield return new EnterPlayMode();
        yield return OpenVillageShop();
        var village = VillageManagement.Instance;
        var panel = Object.FindFirstObjectByType<VillageShopPanel>();
        var settings = new SerializedObject(panel);
        UnityEngine.UI.Text details;
        var scroll = panel.GetComponentInChildren<UnityEngine.UI.ScrollRect>();
        string[][] titles = {
            new[] { "Fruit", "Fish", "Pharmacy", "Icecream", "Chicken", "Bread", "Coffee", "Lift", "hotSpring", "hotel" },
            new[] { "Player 1", "Player 2", "Player 3", "Player 4", "Player 5" },
            new[] { "Oil", "Oil", "Oil", "Oil" },
            new[] { "TURRET1 1", "TURRET1 2", "TURRET1 3" }
        };
        for (int category = 0; category < titles.Length; category++)
        {
            Call(panel, "SelectCategory", category);
            yield return null;
            var items = settings.FindProperty("categories").GetArrayElementAtIndex(category).FindPropertyRelative("items");
            Assert.AreEqual(titles[category].Length, scroll.content.childCount);
            for (int i = 0; i < titles[category].Length; i++)
            {
                var row = scroll.content.GetChild(i);
                var action = row.GetComponentInChildren<VillageShopItemInfo>().GetComponentInChildren<UnityEngine.UI.Button>();
                Assert.IsTrue(action.gameObject.activeInHierarchy);
                row.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
                yield return null;
                yield return null;
                var item = items.GetArrayElementAtIndex(i);
                var source = (GameObject)item.FindPropertyRelative("informationPrefab").objectReferenceValue;
                var preview = (GameObject)item.FindPropertyRelative("showcasePrefab").objectReferenceValue;
                Assert.IsNotNull(source);
                Assert.IsNotNull(preview);
                details = row.GetComponentInChildren<VillageShopItemInfo>().GetComponentInChildren<UnityEngine.UI.Text>();
                var model = row.Find("Artwork").GetChild(0);
                Assert.AreEqual(preview.name + "(Clone)", model.name);
                Assert.IsTrue(model.gameObject.activeInHierarchy);
                Assert.That(Vector3.Distance(details.transform.position, model.Find("txt pos").position), Is.LessThan(0.001f));
                foreach (var sprite in model.GetComponentsInChildren<SpriteRenderer>())
                    Assert.AreEqual(SpriteMaskInteraction.VisibleInsideMask, sprite.maskInteraction);
                Assert.That(Vector3.Distance(action.transform.position, model.Find("button pos").position), Is.LessThan(0.001f));
                Assert.AreSame(ShopButtonPrefab(action.interactable).sprite, action.image.sprite);
                StringAssert.Contains(titles[category][i], details.text);
                if (source.TryGetComponent(out Building building))
                    StringAssert.Contains($"1렙 O2 {building.GetPurchasePriceForLevel(1)}", details.text);
                else if (source.TryGetComponent(out SpecialBuilding special))
                    StringAssert.Contains($"O2 {special.SpecialBuildingValue}", details.text);
                else if (source.TryGetComponent(out Oxygen oil))
                    StringAssert.Contains($"1렙 O2 {oil.CurrentOxygenPrice}", details.text);
                else if (source.TryGetComponent(out BaseTurret _))
                {
                    var firstTurret = (GameObject)items.GetArrayElementAtIndex(0)
                        .FindPropertyRelative("informationPrefab").objectReferenceValue;
                    StringAssert.Contains($"1렙 O2 {firstTurret.GetComponent<BaseTurret>().CurrentOxygenPrice}", details.text);
                }
                else if (source.TryGetComponent(out VillageManagement players))
                {
                    Assert.IsTrue(players.TryGetArcadePlayer(i + 1, out var player));
                    if (village.HasPurchasedPlayer(i + 1)) StringAssert.DoesNotContain("O2", details.text);
                    else StringAssert.Contains($"O2 {player.purchaseOxygenCost}", details.text);
                }
                else
                {
                    Assert.IsTrue(source.TryGetComponent<Lift>(out _));
                    var spot = Object.FindFirstObjectByType<LiftSpot>();
                    int installed = spot.GetActiveLiftCount();
                    if (installed >= spot.TotalLiftCount) StringAssert.DoesNotContain("O2", details.text);
                    else StringAssert.Contains($"O2 {spot.GetLiftPrice(installed)}", details.text);
                }
                Assert.AreEqual(details.text.IndexOf("O2", System.StringComparison.Ordinal),
                    details.text.LastIndexOf("O2", System.StringComparison.Ordinal), details.text);
            }
        }
        Call(panel, "SelectCategory", 0);
        yield return null;
        Call(panel, "SelectRow", 1);
        details = scroll.content.GetChild(0).GetComponentInChildren<UnityEngine.UI.Text>();
        var purchase = scroll.content.GetChild(0).GetComponentInChildren<VillageShopItemInfo>()
            .GetComponentInChildren<UnityEngine.UI.Button>();
        Assert.IsTrue(purchase.interactable);
        int before = village.CurrentOxygen;
        village.SetCurrentOxygen(0);
        Assert.IsFalse(purchase.interactable);
        Assert.AreSame(ShopButtonPrefab(false).sprite, purchase.image.sprite);
        village.SetCurrentOxygen(before);
        Assert.IsTrue(purchase.interactable);
        Assert.AreSame(ShopButtonPrefab(true).sprite, purchase.image.sprite);
        var fruitSource = (GameObject)settings.FindProperty("categories").GetArrayElementAtIndex(0)
            .FindPropertyRelative("items").GetArrayElementAtIndex(0).FindPropertyRelative("informationPrefab").objectReferenceValue;
        Assert.IsNotNull(fruitSource);
        Assert.IsTrue(fruitSource.TryGetComponent(out Building fruit));
        Assert.AreEqual("Fruit", fruit.DisplayName);
        // The GraphicRaycaster skips newly created images until their first rendered frame.
        int deadline = Time.frameCount + 5;
        while (purchase.image.depth < 0 && Time.frameCount < deadline)
            yield return null;
        var pointer = new PointerEventData(EventSystem.current)
        {
            position = Camera.main.WorldToScreenPoint(purchase.transform.position)
        };
        var hits = new System.Collections.Generic.List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        Assert.IsNotEmpty(hits);
        Assert.AreSame(purchase.gameObject, ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, pointer,
            ExecuteEvents.pointerClickHandler));
        StringAssert.Contains("구매 확인", details.text);
        StringAssert.Contains("Fruit", details.text);
        StringAssert.Contains($"1렙 O2 {fruit.GetPurchasePriceForLevel(1)}", details.text);
        StringAssert.DoesNotContain("2렙", details.text);
        Assert.AreEqual(before, village.CurrentOxygen);
        purchase.onClick.Invoke();
        Assert.AreEqual(before - fruit.GetPurchasePriceForLevel(1), village.CurrentOxygen);
        bool placed = false;
        foreach (var path in Object.FindObjectsByType<global::Path>(FindObjectsSortMode.None))
            placed |= path.ActiveConstructionBuildingId == fruit.BuildingId || path.Building?.BuildingId == fruit.BuildingId;
        Assert.IsTrue(placed, "Purchasing the first row should place Fruit or start its construction.");
        Assert.IsFalse(panel.gameObject.activeSelf);
    }

    [UnityTest]
    public IEnumerator ShopPricesFollowTheNextLevelAndDisappearWhenComplete()
    {
        yield return new EnterPlayMode();
        yield return OpenVillageShop();
        var village = VillageManagement.Instance;
        var shop = Object.FindFirstObjectByType<Shop>();
        var panel = Object.FindFirstObjectByType<VillageShopPanel>();
        var info = panel.GetComponentInChildren<VillageShopItemInfo>().GetComponentInChildren<UnityEngine.UI.Text>();
        var fruit = new VillageManagement.BuildingState { buildingId = "fruit", level = 1, isPlaced = true };
        village.SaveData.buildings.Add(fruit);
        Call(panel, "RefreshSelectedItem");
        StringAssert.Contains("2렙 O2", info.text);
        StringAssert.DoesNotContain("1렙", info.text);
        fruit.level = 2;
        fruit.underConstruction = true;
        Call(panel, "RefreshSelectedItem");
        StringAssert.Contains("건설 중", info.text);
        StringAssert.DoesNotContain("O2", info.text);
        fruit.underConstruction = false;
        Call(panel, "RefreshSelectedItem");
        StringAssert.Contains("구매 완료", info.text);
        StringAssert.DoesNotContain("O2", info.text);

        foreach (int category in new[] { 2, 3 })
        {
            int maxLevel = category == 2 ? 2 : 3;
            Call(panel, "SelectCategory", category);
            yield return null;
            info = panel.GetComponentInChildren<VillageShopItemInfo>().GetComponentInChildren<UnityEngine.UI.Text>();
            for (int level = 1; level <= maxLevel; level++)
            {
                StringAssert.Contains($"{level}렙 O2", info.text);
                Assert.AreEqual(info.text.IndexOf("O2", System.StringComparison.Ordinal),
                    info.text.LastIndexOf("O2", System.StringComparison.Ordinal), info.text);
                Call(panel, "SelectRow", 0);
                Call(panel, "BuySelectedItem");
                Assert.IsFalse(panel.gameObject.activeSelf, info.text);
                // Destruction of the previous turret completes at the end of the game frame.
                int purchaseFrame = Time.frameCount;
                while (Time.frameCount == purchaseFrame) yield return null;
                shop.OpenShop();
                Call(panel, "SelectCategory", category);
                yield return null;
                info = panel.GetComponentInChildren<VillageShopItemInfo>().GetComponentInChildren<UnityEngine.UI.Text>();
            }
            StringAssert.Contains("완료", info.text);
            StringAssert.DoesNotContain("O2", info.text);
        }
    }

    [UnityTest] public IEnumerator NativeResourceAndBoxesReceivePointerPresses()
    {
        yield return new EnterPlayMode();
        var check=PrepareNativePointerFlow(false);
        yield return null;
        yield return null;
        check(0);
        yield return new WaitForSecondsRealtime(1.1f);
        check(1);
        yield return null;
        yield return null;
        check(2);
    }

    [UnityTest] public IEnumerator LevelTwoGaugesStayUnchangedAfterTenSecondsAndStillRefillByDelivery()
    {
        yield return new EnterPlayMode();
        System.Action check = PrepareNoAutomaticGaugeRefill();
        yield return new WaitForSeconds(10.2f);
        check();
    }

    private static System.Action PrepareNoAutomaticGaugeRefill()
    {
        PrepareNativePointerFlow(false);
        Object.FindFirstObjectByType<StoreIn>().Close();
        Building[] buildings = Object.FindObjectsByType<Building>(FindObjectsSortMode.None);
        Assert.GreaterOrEqual(buildings.Length, 2);
        Building empty = buildings[0];
        Building partial = buildings[1];
        foreach (Building building in new[] { empty, partial })
        {
            Set(building, "level2StockConsumptionIntervalSeconds", 0f);
            Set(building, "stockConsumedPerCustomer", 0);
            building.SetLevel(2);
        }
        empty.SetSalary(0f, 300);
        partial.SetSalary(75f, 300);
        return () =>
        {
            Assert.AreEqual(0f, empty.CurrentSalary, "An empty level-two gauge must not refill automatically");
            Assert.AreEqual(75f, partial.CurrentSalary, "A partially filled gauge must not refill automatically");
            Assert.IsFalse(empty.IsWorking);
            Assert.IsTrue(empty.TryReceiveDelivery());
            Assert.That(empty.CurrentSalary, Is.EqualTo(150f).Within(0.0001f));
            Assert.IsTrue(empty.IsWorking);
        };
    }

    [UnityTest] public IEnumerator ReceiptRestoresPartialAndFullContentsAcrossSceneUnloadsWithoutChargingAgain()
    {
        yield return new EnterPlayMode();
        Scene original = SceneManager.GetActiveScene();
        Scene villageScene = SceneManager.CreateScene("ReceiptSessionVillage");
        SceneManager.SetActiveScene(villageScene);
        StoreIn store = PrepareReceiptSessionStore();
        var definition = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/BreadResource.prefab").GetComponent<ResourceItem>();
        Assert.IsTrue(store.CurrentReceipt.TryAdd(definition, VillageManagement.Instance));
        Assert.IsTrue(store.CurrentReceipt.TryAdd(definition, VillageManagement.Instance));
        AssertReceiptSessionContents(store, 2, false);
        store.Close();
        SceneManager.SetActiveScene(original);
        yield return SceneManager.UnloadSceneAsync(villageScene);

        Scene otherScene = SceneManager.CreateScene("ReceiptSessionOther");
        SceneManager.SetActiveScene(otherScene);
        StoreIn otherStore = PrepareReceiptSessionStore();
        AssertReceiptSessionContents(otherStore, 0, false);
        SceneManager.SetActiveScene(original);
        yield return SceneManager.UnloadSceneAsync(otherScene);

        villageScene = SceneManager.CreateScene("ReceiptSessionVillage");
        SceneManager.SetActiveScene(villageScene);
        store = PrepareReceiptSessionStore();
        AssertReceiptSessionContents(store, 2, false);
        Assert.AreEqual(1000, VillageManagement.Instance.CurrentEnergy, "Restoring paid items must not charge again");
        for (int i = 2; i < definition.RequiredQuantity; i++)
            Assert.IsTrue(store.CurrentReceipt.TryAdd(definition, VillageManagement.Instance));
        AssertReceiptSessionContents(store, definition.RequiredQuantity, true);
        SceneManager.SetActiveScene(original);
        yield return SceneManager.UnloadSceneAsync(villageScene);

        villageScene = SceneManager.CreateScene("ReceiptSessionVillage");
        SceneManager.SetActiveScene(villageScene);
        store = PrepareReceiptSessionStore();
        AssertReceiptSessionContents(store, definition.RequiredQuantity, true);
        Assert.AreEqual(1000, VillageManagement.Instance.CurrentEnergy);
        store.CurrentReceipt.Clear();
        SceneManager.SetActiveScene(original);
        yield return SceneManager.UnloadSceneAsync(villageScene);

        villageScene = SceneManager.CreateScene("ReceiptSessionVillage");
        SceneManager.SetActiveScene(villageScene);
        store = PrepareReceiptSessionStore();
        AssertReceiptSessionContents(store, 0, false);
        SceneManager.SetActiveScene(original);
        yield return SceneManager.UnloadSceneAsync(villageScene);
    }

    [UnityTest] public IEnumerator PackedBoxesSurviveSceneChangesAndRestartWhileUnpackedReceiptResetsOnRestart()
    {
        if (System.IO.File.Exists(BoxSaveTestPath)) System.IO.File.Delete(BoxSaveTestPath);
        yield return new EnterPlayMode();
        Scene original = SceneManager.GetActiveScene();
        StoreIn store = PreparePersistentBoxStore(false);
        Scene villageScene = SceneManager.GetActiveScene();
        BoxIn inventory = Object.FindFirstObjectByType<BoxIn>(FindObjectsInactive.Include);
        foreach (string resource in new[] { "BreadResource", "CoffeeResource" })
        {
            ResourceItem definition = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/" + resource + ".prefab").GetComponent<ResourceItem>();
            for (int i = 0; i < definition.RequiredQuantity; i++) Assert.IsTrue(store.CurrentReceipt.TryAdd(definition, VillageManagement.Instance));
            Assert.IsTrue(inventory.TryReserve(out object token));
            Assert.IsTrue(inventory.CommitReservation(token, store.CurrentReceipt.Snapshot()));
            store.CurrentReceipt.Clear();
        }
        ResourceItem bread = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/BreadResource.prefab").GetComponent<ResourceItem>();
        Assert.IsTrue(store.CurrentReceipt.TryAdd(bread, VillageManagement.Instance));
        Assert.IsTrue(store.CurrentReceipt.TryAdd(bread, VillageManagement.Instance));
        int energy = VillageManagement.Instance.CurrentEnergy;
        store.Close(); store.Show();
        AssertReceiptSessionContents(store, 2, false);
        AssertSavedBoxOrder(inventory, "BreadResource", "CoffeeResource");
        SceneManager.SetActiveScene(original);
        yield return SceneManager.UnloadSceneAsync(villageScene);

        store = PreparePersistentBoxStore(true);
        villageScene = SceneManager.GetActiveScene();
        inventory = Object.FindFirstObjectByType<BoxIn>(FindObjectsInactive.Include);
        AssertReceiptSessionContents(store, 2, false);
        Assert.AreEqual(energy, VillageManagement.Instance.CurrentEnergy, "Restoring a receipt must not charge energy again");
        AssertSavedBoxOrder(inventory, "BreadResource", "CoffeeResource");
        Building interruptedTarget = BeginFirstSavedDelivery(inventory);
        interruptedTarget.GetComponentInChildren<DeliveryArrival>().enabled = false;
        Assert.AreEqual(1, inventory.Count);
        Assert.AreEqual(2, ReadSavedBoxCount(), "Keep the backup until the building has actually received its stock");
        SceneManager.SetActiveScene(original);
        yield return SceneManager.UnloadSceneAsync(villageScene);

        store = PreparePersistentBoxStore(true);
        inventory = Object.FindFirstObjectByType<BoxIn>(FindObjectsInactive.Include);
        AssertSavedBoxOrder(inventory, "BreadResource", "CoffeeResource");
        store.Show();
        AssertReceiptSessionContents(store, 2, false);
        yield return new ExitPlayMode();
        yield return new EnterPlayMode();

        store = PreparePersistentBoxStore(true);
        inventory = Object.FindFirstObjectByType<BoxIn>(FindObjectsInactive.Include);
        AssertSavedBoxOrder(inventory, "BreadResource", "CoffeeResource");
        AssertReceiptSessionContents(store, 0, false);
        Building target = BeginFirstSavedDelivery(inventory);
        Call(target.GetComponentInChildren<DeliveryArrival>(), "Advance", 0.25f);
        Assert.That(target.CurrentSalary, Is.EqualTo(100f).Within(0.0001f), "A level-one delivery fills one third of the 300-stock gauge.");
        Assert.AreEqual(1, ReadSavedBoxCount(), "A completed delivery must also be removed from the save file");
        Set(VillageManagement.Instance, "loaded", false);
        VillageManagement.Instance.Load();
        AssertSavedBoxOrder(inventory, "CoffeeResource");
        VillageManagement.Instance.ResetSaveData();
        Assert.AreEqual(0, inventory.Count, "Resetting village progress must clear saved boxes and their visuals");
        Assert.AreEqual(0, ReadSavedBoxCount());
        System.IO.File.WriteAllText(BoxSaveTestPath, "{\"currentEnergy\":1000,\"energyCapacity\":1000}");
        Set(VillageManagement.Instance, "loaded", false);
        VillageManagement.Instance.Load();
        Assert.AreEqual(0, inventory.Count, "Older save files without box inventories must still load");
        LogAssert.NoUnexpectedReceived();
    }

    private static StoreIn PreparePersistentBoxStore(bool load)
    {
        SceneManager.SetActiveScene(SceneManager.CreateScene("BoxPersistenceVillage"));
        PrepareNativePointerFlow(false);
        VillageManagement village = VillageManagement.Instance;
        Set(village, "saveFileName", BoxSaveTestPath);
        Set(village, "autoSaveOnChange", true);
        if (load) { Set(village, "loaded", false); village.Load(); }
        else village.Save();
        return Object.FindFirstObjectByType<StoreIn>();
    }

    private static void AssertSavedBoxOrder(BoxIn inventory, params string[] resources)
    {
        Assert.AreEqual(resources.Length, inventory.Count);
        inventory.Show();
        boxComplete[] boxes = inventory.GetComponentsInChildren<boxComplete>();
        Assert.AreEqual(resources.Length, boxes.Length, "Restoring must not create duplicate boxes");
        var positions = (System.Collections.Generic.List<Transform>)typeof(BoxIn).GetField("boxCompletePositions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(inventory);
        for (int i = 0; i < resources.Length; i++)
        {
            ResourceItem definition = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/" + resources[i] + ".prefab").GetComponent<ResourceItem>();
            Assert.AreEqual(definition.ResourceId, boxes[i].Data.Lines[0].resourceId);
            Assert.AreEqual(definition.BuildingPrefab.BuildingId, boxes[i].Data.Lines[0].buildingId);
            Assert.AreEqual(definition.RequiredQuantity, boxes[i].Data.Lines[0].quantity);
            Assert.AreSame(positions[i], boxes[i].transform.parent);
            var photos = (System.Collections.Generic.List<GameObject>)typeof(boxComplete).GetField("spawnedPhotos", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(boxes[i]);
            Assert.AreEqual(1, photos.Count, "The restored box must include its receipt photo");
            var mappings = (System.Collections.Generic.List<boxComplete.PhotoMapping>)typeof(boxComplete).GetField("receiptPhotos", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(boxes[i]);
            var mapping = mappings.Find(entry => entry.BuildingPrefab.BuildingId == definition.BuildingPrefab.BuildingId);
            Assert.AreEqual(mapping.receiptPhotoPrefab.GetComponent<SpriteRenderer>().sprite, photos[0].GetComponent<SpriteRenderer>().sprite);
        }
    }

    private static Building BeginFirstSavedDelivery(BoxIn inventory)
    {
        inventory.Show();
        boxComplete source = inventory.GetComponentInChildren<boxComplete>();
        Building target = System.Array.Find(Object.FindObjectsByType<Building>(FindObjectsSortMode.None), building => source.Data.CanDeliverTo(building));
        Assert.IsNotNull(target);
        Set(target, "level1StockConsumptionIntervalSeconds", 0f); target.SetLevel(1); target.SetSalary(0f, 300);
        Vector2 screen = Camera.main.WorldToScreenPoint(target.GetComponentInChildren<SpriteRenderer>().bounds.center);
        Assert.IsTrue(inventory.BeginDelivery(source, screen, 7));
        Call(DeliveryRuntime.Ensure(), "End", false);
        Assert.IsNotNull(target.GetComponentInChildren<DeliveryArrival>());
        return target;
    }

    private static int ReadSavedBoxCount()
    {
        var data = JsonUtility.FromJson<VillageManagement.VillageSaveData>(System.IO.File.ReadAllText(BoxSaveTestPath));
        int count = 0;
        foreach (BoxInventoryState state in data.boxInventories) count += state.boxes.Count;
        return count;
    }

    private static StoreIn PrepareReceiptSessionStore()
    {
        PrepareNativePointerFlow(false);
        return Object.FindFirstObjectByType<StoreIn>();
    }

    private static void AssertReceiptSessionContents(StoreIn store, int quantity, bool full)
    {
        Receipt receipt = store.CurrentReceipt;
        Assert.AreEqual(quantity, receipt.Quantity);
        Assert.AreEqual(full, receipt.IsFull);
        var photos = (System.Collections.IList)typeof(Receipt).GetField("photos", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(receipt);
        Assert.AreEqual(quantity == 0 ? 0 : 1, photos.Count);
        if (quantity > 0) Assert.IsTrue(((GameObject)photos[0]).activeInHierarchy);
        GameObject label = (GameObject)typeof(Receipt).GetField("quantityLabel", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(receipt);
        Assert.AreEqual(quantity == 0 ? "0" : quantity + "/" + receipt.RequiredQuantity, label.GetComponent<SpriteNumberLabel>().Value);
        GameObject box = (GameObject)typeof(StoreIn).GetField("packingBox", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(store);
        DeliveryMotion motion = box.GetComponent<DeliveryMotion>();
        Assert.AreEqual(full, motion != null && motion.IsFullBoxShaking);
    }

    [UnityTest] public IEnumerator StoreReplaysBackgroundEntranceAndRandomOwnerTriggerOnEveryShow()
    {
        yield return new EnterPlayMode();
        VerifyBackgroundEntrances();
        yield return null;
    }

    private static void VerifyBackgroundEntrances()
    {
        PrepareNativePointerFlow(false);
        StoreIn store = Object.FindFirstObjectByType<StoreIn>();
        GameObject up = (GameObject)typeof(StoreIn).GetField("backgroundUp", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(store);
        GameObject owner = (GameObject)typeof(StoreIn).GetField("backgroundOwner", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(store);
        Assert.IsNotNull(up, "The supplied prefab registers BackgroundUp");
        Assert.IsNotNull(owner, "The supplied prefab registers BackgroundOwner");
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/StoreIn.prefab");
        Vector3 rest = prefab.transform.Find("BackgroundUp").localPosition;
        Animator animator = owner.GetComponentInChildren<Animator>();
        var seen = new System.Collections.Generic.HashSet<int>();
        Random.State previous = Random.state;
        string[] states = { "StoreOwnerStanding", "StoreOwnerNapping", "StoreOwnerSleeping" };
        try
        {
            for (int seed = 1; seed <= 24; seed++)
            {
                Random.InitState(seed);
                int expected = Random.Range(0, 3);
                Random.InitState(seed);
                store.Show();
                seen.Add(expected);
                Assert.AreEqual(rest + Vector3.down * 0.5f, up.transform.localPosition);
                animator.Update(0f); animator.Update(0f);
                Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName(states[expected]), "Wrong owner state for seed " + seed + "; expected=" + states[expected] + "; state=" + animator.GetCurrentAnimatorStateInfo(0).shortNameHash + "; parameters=" + string.Join(",", System.Array.ConvertAll(animator.parameters, parameter => parameter.name)));
                animator.Update(0.25f);
                Random.InitState(seed);
                store.Show();
                animator.Update(0f); animator.Update(0f);
                Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName(states[expected]));
                Assert.Less(animator.GetCurrentAnimatorStateInfo(0).normalizedTime, 0.1f, "Choosing the same trigger restarts the animation");
                store.Close();
                Assert.AreEqual(rest, up.transform.localPosition);
            }
            Assert.AreEqual(3, seen.Count);
        }
        finally { Random.state = previous; }
    }

    [UnityTest] public IEnumerator StoreReplaysBoxOpenOnEveryShowWithoutReplacingBoxOrReceipt()
    {
        yield return new EnterPlayMode();
        var check = PrepareStoreReopen();
        yield return null;
        yield return null;
        check(0);
        yield return null;
        yield return null;
        check(1);
        yield return null;
        yield return null;
        check(2);
    }

    [UnityTest] public IEnumerator DeliveryCreditsOnPlacementThenHoldsAndFadesTheDecorativeBox()
    {
        yield return new EnterPlayMode();
        var check = PrepareArrivalTimeline();
        DeliveryArrival arrival = Object.FindFirstObjectByType<DeliveryArrival>();
        arrival.enabled = false;
        float[] steps = { 0.1f, 0.25f, 2.5f, 0.65f, 0.95f };
        for (int phase = 0; phase < steps.Length; phase++)
        {
            Call(arrival, "Advance", steps[phase]);
            yield return null;
            check(phase);
        }
    }

    private static System.Action<int> PrepareArrivalTimeline()
    {
        PrepareNativePointerFlow(false);
        StoreIn store = Object.FindFirstObjectByType<StoreIn>();
        var definition = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/BreadResource.prefab").GetComponent<ResourceItem>();
        var inventory = Object.FindFirstObjectByType<BoxIn>(FindObjectsInactive.Include);
        for (int i = 0; i < definition.RequiredQuantity; i++) Assert.IsTrue(store.CurrentReceipt.TryAdd(definition, VillageManagement.Instance));
        ReceiptData data = store.CurrentReceipt.Snapshot(); store.CurrentReceipt.Clear();
        var target = System.Array.Find(Object.FindObjectsByType<Building>(FindObjectsSortMode.None), building => data.CanDeliverTo(building));
        Set(target, "level1StockConsumptionIntervalSeconds", 0f); target.SetLevel(1); target.SetSalary(0f, 300);
        var visual = new GameObject("CustomDeliveredBox", typeof(SpriteRenderer), typeof(BoxCollider2D));
        visual.GetComponent<SpriteRenderer>().sprite = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/Box.prefab").GetComponent<SpriteRenderer>().sprite;
        visual.GetComponent<SpriteRenderer>().color = new Color(0.7f, 0.8f, 0.9f, 0.8f);
        visual.transform.localScale = new Vector3(0.4f, 0.45f, 1f); visual.SetActive(false);
        Set(inventory, "deliveredBoxPrefab", visual);
        inventory.TryReserve(out object token); Assert.IsTrue(inventory.CommitReservation(token, data)); inventory.Show();
        boxComplete source = inventory.GetComponentInChildren<boxComplete>();
        Transform photo = source.GetComponentsInChildren<SpriteRenderer>()[1].transform;
        int deliveries = 0; inventory.Delivered += (_, building) => { Assert.AreSame(target, building); deliveries++; };
        Vector2 screen = Camera.main.WorldToScreenPoint(target.GetComponentInChildren<SpriteRenderer>().bounds.center);
        Assert.IsTrue(inventory.BeginDelivery(source, screen, 7));
        Call(DeliveryRuntime.Ensure(), "End", false);
        Assert.AreEqual(0, inventory.Count); Assert.IsFalse(inventory.gameObject.activeSelf);
        DeliveryArrival arrival = target.GetComponentInChildren<DeliveryArrival>(); Assert.IsNotNull(arrival);
        Vector3 originalScale = source.transform.localScale;
        return phase =>
        {
            if (phase == 0)
            {
                Assert.IsTrue(source.gameObject.activeInHierarchy); Assert.IsTrue(photo.gameObject.activeInHierarchy);
                Assert.Less(source.transform.localScale.x, originalScale.x); Assert.Greater(source.transform.localScale.x, 0f);
            }
            else if (phase < 4)
            {
                Assert.IsTrue(source == null);
                GameObject delivered = (GameObject)typeof(DeliveryArrival).GetField("delivered", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(arrival);
                Assert.IsNotNull(delivered); Assert.AreEqual("CustomDeliveredBox(Clone)", delivered.name);
                Assert.AreSame(target.Line2Point, delivered.transform.parent); Assert.AreEqual(Vector3.zero, delivered.transform.localPosition);
                Assert.IsNull(delivered.GetComponent<boxComplete>()); Assert.IsFalse(delivered.GetComponent<BoxCollider2D>().enabled);
                Assert.AreEqual(visual.transform.localScale, delivered.transform.localScale);
                float alpha = delivered.GetComponent<SpriteRenderer>().color.a;
                if (phase < 3) Assert.AreEqual(0.8f, alpha, 0.0001f);
                else { Assert.Greater(alpha, 0f); Assert.Less(alpha, 0.8f); }
                if (phase == 1) target.transform.position += new Vector3(0.2f, 0.1f, 0f);
            }
            if (phase == 0) { Assert.AreEqual(0f, target.CurrentSalary); Assert.AreEqual(0, deliveries); }
            else
            {
                Assert.AreEqual(1, deliveries, "Placement completes delivery; later visual frames must not credit it again.");
                Assert.That(target.CurrentSalary, Is.EqualTo(100f).Within(0.0001f), "A level-one delivery fills one third of the 300-stock gauge.");
                if (phase == 4) Assert.IsTrue(arrival == null);
            }
            Assert.IsFalse(inventory.gameObject.activeSelf, "Arrival continues after BoxIn closes");
        };
    }

    private static System.Action<int> PrepareStoreReopen()
    {
        PrepareNativePointerFlow(false);
        StoreIn store = Object.FindFirstObjectByType<StoreIn>();
        GameObject box = (GameObject)typeof(StoreIn).GetField("packingBox", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(store);
        Animator animator = box.GetComponent<Animator>();
        var definition = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/BreadResource.prefab").GetComponent<ResourceItem>();
        Assert.IsTrue(store.CurrentReceipt.TryAdd(definition, VillageManagement.Instance));
        return phase =>
        {
            Assert.AreSame(box, typeof(StoreIn).GetField("packingBox", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(store));
            Assert.AreEqual(1, store.CurrentReceipt.Quantity);
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
            Assert.IsTrue(state.IsName("Open"), "First show and each later show enter the opening animation");
            Assert.Less(state.normalizedTime, 0.75f, "Opening animation restarts rather than staying on its final frame");
            if (phase == 2) return;
            animator.Play("Open", 0, 1f);
            animator.Update(0f);
            if (phase == 0) store.Close();
            store.Show();
        };
    }

    [UnityTest] public IEnumerator DesktopFrameLimitPreservesExplicitSettingsAndRestoresUncappedDefault()
    {
        yield return new EnterPlayMode();
        int originalLimit = Application.targetFrameRate;
        int originalVSync = QualitySettings.vSyncCount;
        try
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            DeliveryRuntime runtime = DeliveryRuntime.Ensure();
            Assert.AreEqual(60, Application.targetFrameRate);
            Object.DestroyImmediate(runtime.gameObject);
            Assert.AreEqual(-1, Application.targetFrameRate);

            Application.targetFrameRate = 30;
            runtime = DeliveryRuntime.Ensure();
            Assert.AreEqual(30, Application.targetFrameRate);
            Object.DestroyImmediate(runtime.gameObject);
            Assert.AreEqual(30, Application.targetFrameRate);

            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 1;
            runtime = DeliveryRuntime.Ensure();
            Assert.AreEqual(-1, Application.targetFrameRate);
            Object.DestroyImmediate(runtime.gameObject);
        }
        finally
        {
            Application.targetFrameRate = originalLimit;
            QualitySettings.vSyncCount = originalVSync;
        }
    }

    [UnityTest] public IEnumerator DecorationsDoNotBlockResourcesPackingOrCompletedBoxes()
    {
        yield return new EnterPlayMode();
        var check=PrepareNativePointerFlow(true);
        yield return null;
        yield return null;
        check(0);
        yield return new WaitForSecondsRealtime(1.1f);
        check(1);
        yield return null;
        yield return null;
        check(2);
    }
    static System.Action<int> PrepareNativePointerFlow(bool decorated)
    {
        foreach(var existing in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) if(existing.CompareTag("MainCamera")) existing.tag="Untagged";
        var camera=new GameObject("Camera",typeof(Camera)).GetComponent<Camera>();
        camera.tag="MainCamera"; camera.orthographic=true; camera.orthographicSize=8; camera.transform.position=new Vector3(0,0,-10);
        var villageRoot=new GameObject("Village"); villageRoot.SetActive(false);
        var village=villageRoot.AddComponent<VillageManagement>();
        Set(village,"dontDestroyOnLoad",false); Set(village,"autoSaveOnChange",false); Set(village,"loaded",true);
        village.SaveData.energyCapacity=1000; village.SaveData.currentEnergy=1000; villageRoot.SetActive(true);
        new GameObject("EventSystem",typeof(UnityEngine.EventSystems.EventSystem));
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/StoreIn.prefab");
        var definitions=(System.Collections.Generic.List<StoreIn.ResourceSlot>)typeof(StoreIn).GetField("resources",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(prefab.GetComponent<StoreIn>());
        foreach(var slot in definitions)
        {
            var definition=slot.resourcePrefab.GetComponent<ResourceItem>();
            var root=new GameObject(definition.BuildingPrefab.name+"Path",typeof(BoxCollider2D)); root.transform.position=new Vector3(50,0,0);
            var path=root.AddComponent<global::Path>();
            var building=Object.Instantiate(definition.BuildingPrefab,path.transform,false);
            building.AssignSlot(path.PathId); building.MarkPlaced(true);
        }
        var inventory=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tycoon/BoxIn.prefab")).GetComponent<BoxIn>(); inventory.Initialize(); inventory.Close();
        var store=Object.Instantiate(prefab).GetComponent<StoreIn>(); Set(store,"boxIn",inventory); store.Show();
        GameObject decorationCanvas=null;
        if (decorated)
        {
            decorationCanvas=new GameObject("PanelDecorations",typeof(RectTransform),typeof(Canvas),typeof(UnityEngine.UI.GraphicRaycaster));
            decorationCanvas.transform.SetParent(store.transform,false); decorationCanvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
            decorationCanvas.GetComponent<Canvas>().sortingOrder=31000;
            var decoration=new GameObject("DecorationOverResources",typeof(RectTransform),typeof(UnityEngine.UI.Image)); decoration.transform.SetParent(decorationCanvas.transform,false);
            var rect=decoration.GetComponent<RectTransform>(); rect.anchorMin=Vector2.zero; rect.anchorMax=Vector2.one; rect.sizeDelta=Vector2.zero;
        }
        var slots=(System.Collections.Generic.List<StoreIn.ResourceSlot>)typeof(StoreIn).GetField("resources",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(store);
        var runtime=DeliveryRuntime.Ensure();
        UnityEngine.UI.Button otherButton=null;
        int otherClicks=0;
        return phase =>
        {
            if(phase==0)
            {
                DeliveryMotion.Reset(store.CurrentReceipt.transform);
                foreach(int finger in new[] { -1, 7 })
                foreach(var slot in slots)
                {
                    var resource=(GameObject)typeof(StoreIn.ResourceSlot).GetField("resource",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(slot);
                    var definition=slot.resourcePrefab.GetComponent<ResourceItem>();
                    Assert.IsTrue(store.CanBuy(definition),definition.name+" available: energy="+village.CurrentEnergy+", instance="+(VillageManagement.Instance==village)+", active="+store.isActiveAndEnabled+", full="+store.CurrentReceipt.IsFull);
                    Vector2 screen=camera.WorldToScreenPoint(resource.transform.position);
                    var found=(DeliveryPointer)typeof(DeliveryPointer).GetMethod("Find",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{screen});
                    var ui=(GameObject)typeof(DeliveryPointer).GetMethod("FindUiTarget",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{screen});
                    Assert.IsNotNull(found,definition.name+" blocked by UI "+(ui!=null?ui.name:"none"));
                    Assert.AreSame(resource,found.gameObject,definition.name+" should receive the pointer");
                    Call(runtime,"Press",screen,finger);
                    Assert.IsNotNull(typeof(ResourceItem).GetField("dragVisual",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(resource.GetComponent<ResourceItem>()));
                    Assert.IsTrue(store.gameObject.activeSelf,"Decorations must not close StoreIn");
                    int energy=village.CurrentEnergy;
                    Set(runtime,"lastPosition",(Vector2)camera.WorldToScreenPoint(store.CurrentReceipt.transform.position));
                    Call(runtime,"End",false);
                    Assert.AreEqual(1,store.CurrentReceipt.Quantity,definition.name+" drag reaches receipt");
                    Assert.AreEqual(energy-definition.EnergyPrice,village.CurrentEnergy);
                    store.CurrentReceipt.Clear();
                }
                var first=slots[0]; var firstDefinition=first.resourcePrefab.GetComponent<ResourceItem>();
                var firstResource=(GameObject)typeof(StoreIn.ResourceSlot).GetField("resource",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(first);
                foreach(int finger in new[] { -1, 7 })
                {
                    Transform prepared=((GameObject)typeof(ResourceItem).GetField("preparedDragVisual",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(firstResource.GetComponent<ResourceItem>())).transform;
                    Assert.IsNotNull(prepared);
                    Call(runtime,"Press",(Vector2)camera.WorldToScreenPoint(firstResource.transform.position),finger);
                    Assert.IsTrue(prepared.gameObject.activeInHierarchy);
                    store.Close();
                    Assert.IsFalse(prepared.gameObject.activeSelf,"Closing StoreIn cancels and parks the drag visual");
                    Assert.AreSame(firstResource.transform.parent,prepared.parent);
                    Assert.IsFalse((bool)typeof(DeliveryRuntime).GetField("captured",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(runtime));
                    store.Show();
                    DeliveryMotion.Reset(store.CurrentReceipt.transform);
                }
                for(int i=0;i<firstDefinition.RequiredQuantity;i++) Assert.IsTrue(store.CurrentReceipt.TryAdd(firstDefinition,village));
                var box=(GameObject)typeof(StoreIn).GetField("packingBox",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(store);
                DeliveryMotion fullMotion=box.GetComponent<DeliveryMotion>();
                Assert.IsTrue(fullMotion.IsFullBoxShaking);
                store.Close();
                Assert.IsFalse(fullMotion.IsPlaying);
                store.Show();
                DeliveryMotion.Reset(store.CurrentReceipt.transform);
                Assert.IsTrue(fullMotion.IsFullBoxShaking,"Reopening a full receipt resumes its box reminder");
                Vector2 boxScreen=camera.WorldToScreenPoint(box.transform.position);
                var foundBox=(DeliveryPointer)typeof(DeliveryPointer).GetMethod("Find",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{boxScreen});
                Assert.IsNotNull(foundBox,"Packing box receives input"); Assert.AreSame(box,foundBox.gameObject);
                Call(runtime,"Press",boxScreen,decorated ? 7 : -1); Assert.IsTrue(store.IsPacking,"Clicking the full box starts packing"); Call(runtime,"End",false);
                Assert.IsFalse(fullMotion.IsPlaying,"Packing stops the full-state shake before the animation");
            }
            else if(phase==1)
            {
                if(decorationCanvas!=null) { decorationCanvas.transform.SetParent(inventory.transform,false); decorationCanvas.SetActive(true); }
                Assert.AreEqual(1,inventory.Count,"Click packed a box into inventory"); inventory.Show();
                var complete=inventory.GetComponentInChildren<boxComplete>();
                Vector2 screen=camera.WorldToScreenPoint(complete.transform.position);
                var found=(DeliveryPointer)typeof(DeliveryPointer).GetMethod("Find",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{screen});
                Assert.IsNotNull(found); Assert.AreSame(complete.gameObject,found.gameObject,"Completed box receives input");
                foreach(int finger in new[] { -1, 7 })
                {
                    Transform photo=complete.GetComponentsInChildren<SpriteRenderer>()[1].transform;
                    Vector3 photoScale=photo.lossyScale;
                    Call(runtime,"Press",screen,finger); Assert.IsTrue(inventory.IsDelivering,"Mouse/touch begins box delivery"); Assert.IsFalse(inventory.gameObject.activeSelf);
                    Assert.IsTrue(photo.gameObject.activeInHierarchy);
                    Assert.That(Vector3.Distance(photo.lossyScale,photoScale*1.1f),Is.LessThan(0.0001f));
                    Call(runtime,"End",true); Assert.IsTrue(inventory.gameObject.activeSelf); Assert.AreEqual(1,inventory.Count);
                }
                var buttonCanvas=new GameObject("OtherButtons",typeof(RectTransform),typeof(Canvas),typeof(UnityEngine.UI.GraphicRaycaster));
                buttonCanvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                buttonCanvas.GetComponent<Canvas>().sortingOrder=32000;
                var buttonRoot=new GameObject("OtherButtonOverBox",typeof(RectTransform),typeof(UnityEngine.UI.Image),typeof(UnityEngine.UI.Button));
                buttonRoot.transform.SetParent(buttonCanvas.transform,false);
                var buttonRect=buttonRoot.GetComponent<RectTransform>(); buttonRect.anchorMin=Vector2.zero; buttonRect.anchorMax=Vector2.one; buttonRect.sizeDelta=Vector2.zero;
                otherButton=buttonRoot.GetComponent<UnityEngine.UI.Button>(); otherButton.onClick.AddListener(()=>otherClicks++);
            }
            else
            {
                var complete=inventory.GetComponentInChildren<boxComplete>();
                Vector2 screen=camera.WorldToScreenPoint(complete.transform.position);
                Call(runtime,"Press",screen,-1);
                Assert.IsFalse(inventory.IsDelivering,"Real UI button keeps priority over completed box");
                UnityEngine.EventSystems.ExecuteEvents.Execute(otherButton.gameObject,new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current){button=UnityEngine.EventSystems.PointerEventData.InputButton.Left},UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(1,otherClicks); Assert.IsFalse(inventory.gameObject.activeSelf);
                Call(runtime,"End",false); otherButton.gameObject.SetActive(false);
                inventory.Show();
                Call(runtime,"Press",screen,7); Assert.IsTrue(inventory.IsDelivering);
                var target=System.Array.Find(Object.FindObjectsByType<Building>(FindObjectsSortMode.None),building=>complete.Data.CanDeliverTo(building));
                Assert.IsNotNull(target);
                Set(runtime,"lastPosition",(Vector2)camera.WorldToScreenPoint(target.GetComponentInChildren<SpriteRenderer>().bounds.center));
                Call(runtime,"End",false);
                Assert.AreEqual(0,inventory.Count,"Touch delivery removes completed box");
                Assert.IsFalse(inventory.gameObject.activeSelf,"Delivering the final box keeps the empty inventory closed");
            }
        };
    }
    private static void Set(object target,string field,object value) => target.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(target,value);
    private static object Call(object target,string method,params object[] args) => target.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(target,args);
}
#endif
