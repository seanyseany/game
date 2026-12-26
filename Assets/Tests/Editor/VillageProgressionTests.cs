#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class VillageProgressionTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<GameObject> roots = new List<GameObject>();
    private VillageManagement village;
    private VillageManagement previousInstance;

    [SetUp]
    public void SetUp()
    {
        previousInstance = VillageManagement.Instance;
        GameObject root = Root("ProgressionTest");
        root.SetActive(false);
        village = root.AddComponent<VillageManagement>();
        Set(village, "autoSaveOnChange", false);
        typeof(VillageManagement).GetProperty("Instance").SetValue(null, village);
        village.SaveData.currentOxygen = 100;
        village.SaveData.currentEnergy = 30;
    }

    [TearDown]
    public void TearDown()
    {
        typeof(VillageManagement).GetProperty("Instance").SetValue(null, previousInstance);
        foreach (GameObject root in roots) if (root != null) Object.DestroyImmediate(root);
        roots.Clear();
    }

    [Test]
    public void TradeAwardsVillageScoreWithoutSpendingOrAwardingResources()
    {
        Building building = Root("Fruit").AddComponent<Building>();
        Set(building, "villageScorePerTrade", 17);
        building.AwardTradeVillageScore();
        Assert.AreEqual(17, village.VillageScore);
        Assert.AreEqual(100, village.CurrentOxygen);
        Assert.AreEqual(30, village.CurrentEnergy);
    }

    [Test]
    public void ExactThresholdResetsGaugeAndRaisesEmergency()
    {
        village.AddVillageScore(100);
        Assert.AreEqual(2, village.VillageLevel);
        Assert.AreEqual(0, village.VillageScore);
        Assert.AreEqual(2, village.EmergencyDifficulty);
        Assert.AreEqual(200, village.ScoreToNextVillageLevel);
    }

    [Test]
    public void OverflowCarriesAcrossMultipleLevelsAndBroadcastsFinalState()
    {
        int broadcasts = 0;
        village.SaveDataChanged += _ => broadcasts++;
        village.AddVillageScore(650);
        Assert.AreEqual(4, village.VillageLevel);
        Assert.AreEqual(50, village.VillageScore);
        Assert.AreEqual(4, village.EmergencyDifficulty);
        Assert.AreEqual(1, broadcasts);
    }

    [Test]
    public void InspectorRequirementsAreUsedAndInvalidThresholdCannotLoopForever()
    {
        var requirements = new VillageManagement.VillageLevelRequirements { level1To2 = 7, level2To3 = 0 };
        Set(village, "villageLevelRequirements", requirements);
        village.AddVillageScore(8);
        Assert.AreEqual(3, village.VillageLevel);
        Assert.AreEqual(0, village.VillageScore);
    }

    [Test]
    public void InspectorCanSetCurrentProgressAndImmediatelyRefreshScoreUi()
    {
        VillageScoreUI ui = Root("ScoreUI").AddComponent<VillageScoreUI>();
        TMP_Text level = Root("Level", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        TMP_Text score = Root("Points", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        Set(ui, "levelText", level);
        Set(ui, "scoreText", score);
        Call(ui, "Bind", village);
        village.SetVillageProgress(4, 125);
        Assert.AreEqual(4, village.VillageLevel);
        Assert.AreEqual(125, village.VillageScore);
        Assert.AreEqual(4, village.EmergencyDifficulty);
        Assert.AreEqual("Village Lv. 4", level.text);
        Assert.AreEqual("125 / 400", score.text);
        village.SetVillageProgress(1, -10);
        Assert.AreEqual(0, village.VillageScore);
        Assert.AreEqual(1, village.EmergencyDifficulty);
        Assert.AreEqual("Village Lv. 1", level.text);
    }

    [Test]
    public void InspectorScoreOverflowAdvancesLevelsAndPreservesMaxLevelScore()
    {
        village.SetVillageProgress(2, 550);
        Assert.AreEqual(4, village.VillageLevel);
        Assert.AreEqual(50, village.VillageScore);
        village.SetVillageProgress(9, 5_000_000_000L);
        Assert.AreEqual(9, village.VillageLevel);
        Assert.AreEqual(5_000_000_000L, village.VillageScore);
    }

    [Test]
    public void InitialSettingsAreUsedForFreshProgressAndNormalizeExcessScore()
    {
        Set(village, "initialVillageLevel", 2);
        Set(village, "initialVillageScore", 250L);
        var initial = (VillageManagement.VillageSaveData)Call(village, "CreateInitialSaveData");
        Assert.AreEqual(3, initial.villageLevel);
        Assert.AreEqual(50, initial.villageScore);
        Assert.AreEqual(3, initial.emergencyDifficulty);
        Assert.AreEqual(1, village.VillageLevel, "Configuring a new save must leave the current save alone.");
    }

    [Test]
    public void InspectorSerializedPropertiesExposeEveryLevelTotalAndInitialValues()
    {
        var settings = new SerializedObject(village);
        Assert.IsNotNull(settings.FindProperty("initialVillageLevel"));
        Assert.IsNotNull(settings.FindProperty("initialVillageScore"));
        SerializedProperty requirements = settings.FindProperty("villageLevelRequirements");
        for (int level = 1; level < 9; level++)
            Assert.IsNotNull(requirements.FindPropertyRelative($"level{level}To{level + 1}"));
        requirements.FindPropertyRelative("level1To2").intValue = 15;
        settings.ApplyModifiedPropertiesWithoutUndo();
        village.AddVillageScore(15);
        Assert.AreEqual(2, village.VillageLevel);
        Assert.AreEqual(0, village.VillageScore);
    }

    [Test]
    public void MaxLevelKeepsAccumulatingAndDamageNeverLowersLevel()
    {
        village.AddVillageScore(3605);
        Assert.AreEqual(9, village.VillageLevel);
        Assert.AreEqual(5, village.VillageScore);
        Assert.AreEqual(0, village.ScoreToNextVillageLevel);
        village.AddVillageScore(int.MaxValue);
        village.AddVillageScore(int.MaxValue);
        Assert.AreEqual(4294967299L, village.VillageScore);
        village.RemoveVillageScore(int.MaxValue);
        Assert.AreEqual(2147483652L, village.VillageScore);
        Assert.AreEqual(9, village.VillageLevel);
    }

    [Test]
    public void DamageStopsAtZeroWithoutRevokingUnlocks()
    {
        village.AddVillageScore(303);
        village.RemoveVillageScore(20);
        Assert.AreEqual(0, village.VillageScore);
        Assert.AreEqual(3, village.VillageLevel);
        Assert.AreEqual(3, village.EmergencyDifficulty);
        village.AddVillageScore(-5);
        village.RemoveVillageScore(-5);
        Assert.AreEqual(0, village.VillageScore);
    }

    [Test]
    public void PlayerPurchaseRequiresVillageLevelAndFundsAndPersistsOwnership()
    {
        Assert.IsTrue(village.IsArcadePlayerAvailable(1));
        Assert.IsFalse(village.TryPurchasePlayer(2));
        village.AddVillageScore(100);
        Assert.IsFalse(village.IsArcadePlayerAvailable(2));
        village.SaveData.currentOxygen = 0;
        Assert.IsFalse(village.TryPurchasePlayer(2));
        village.SaveData.currentOxygen = 100;
        Assert.IsTrue(village.TryPurchasePlayer(2));
        Assert.IsTrue(village.IsArcadePlayerAvailable(2));
        Assert.AreEqual(90, village.CurrentOxygen);
        Assert.IsFalse(village.TryPurchasePlayer(2));
        var restored = JsonUtility.FromJson<VillageManagement.VillageSaveData>(JsonUtility.ToJson(village.SaveData));
        Assert.Contains(2, restored.purchasedPlayerTypes);
        Assert.AreEqual(2, restored.villageLevel);
        Assert.AreEqual(0, restored.villageScore);
    }

    [Test]
    public void LegacySaveStartsAtVillageOneAndRetainsExistingResources()
    {
        var restored = JsonUtility.FromJson<VillageManagement.VillageSaveData>("{\"currentOxygen\":57,\"bankLevel\":2}");
        Set(village, "saveData", restored);
        Call(village, "SanitizeSaveData");
        Assert.AreEqual(1, village.VillageLevel);
        Assert.AreEqual(0, village.VillageScore);
        Assert.AreEqual(57, village.CurrentOxygen);
        Assert.AreEqual(2, village.BankLevel);
        Assert.IsTrue(village.HasPurchasedPlayer(1));
    }

    [Test]
    public void ArcadeVillageScoreSurvivesRetriesAndReloadAndLevelsUpOnceOnArrival()
    {
        Call(village, "QueueArcadeResults", 0, 0, 20L);
        Call(village, "QueueArcadeResults", 0, 0, 300L);
        Assert.AreEqual(0L, village.VillageScore);
        var restored = JsonUtility.FromJson<VillageManagement.VillageSaveData>(JsonUtility.ToJson(village.SaveData));
        Set(village, "saveData", restored);
        Call(village, "SanitizeSaveData");
        Assert.AreEqual(320L, restored.pendingArcadeVillageScore);
        Call(village, "ClaimArcadeResults");
        Call(village, "ClaimArcadeResults");
        Assert.AreEqual(0L, restored.pendingArcadeVillageScore);
        Assert.AreEqual(3, village.VillageLevel);
        Assert.AreEqual(20L, village.VillageScore);
        Assert.AreEqual(3, village.EmergencyDifficulty);
    }

    [Test]
    public void OxygenRewardsAndSaveReloadPreserveBalanceAboveTankCapacity()
    {
        village.SetOxygenCapacity(1200);
        village.SetCurrentOxygen(1200);
        village.AddOxygen(80);
        Assert.AreEqual(1280, village.CurrentOxygen);

        Call(village, "QueueArcadeResults", 55, 200, 20L);
        Call(village, "ClaimArcadeResults");
        Assert.AreEqual(20L, village.VillageScore);
        Assert.AreEqual(1335, village.CurrentOxygen);
        Assert.AreEqual(100, village.CurrentEnergy);

        Call(village, "SaveBoxInventory", "inventory", Array.Empty<Tycoon.SavedBoxOrder>(), 7L);
        Assert.AreEqual(1342, village.CurrentOxygen);
        village.SetOxygenCapacity(100);
        Assert.IsTrue(village.TrySpendOxygen(42));
        Assert.AreEqual(1300, village.CurrentOxygen);

        string savePath = System.IO.Path.GetTempFileName();
        try
        {
            Set(village, "saveFileName", savePath);
            village.Save();
            Set(village, "loaded", false);
            Set(village, "saveData", new VillageManagement.VillageSaveData());
            village.Load();
            Assert.AreEqual(1300, village.CurrentOxygen);
            Assert.AreEqual(100, village.OxygenCapacity);
        }
        finally { System.IO.File.Delete(savePath); }
    }

    [Test]
    public void VillageResourceLabelsShowOxygenBalanceAndEnergyCapacity()
    {
        var snapshotMethod = typeof(VillageResourceUI).GetMethod("DisplaySnapshot", Private);
        var valueField = typeof(VillageResourceUI).GetField("valueText", Private);
        var oxygenText = Root("Oxygen", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        var oxygenUI = oxygenText.gameObject.AddComponent<OxygenUI>();
        valueField.SetValue(oxygenUI, oxygenText);
        snapshotMethod.Invoke(oxygenUI, new object[] { new VillageManagement.ResourceSnapshot(VillageManagement.ResourceType.Oxygen, 1250, 1200) });
        Assert.AreEqual("1250", oxygenText.text);

        var energyText = Root("Energy", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        var energyUI = energyText.gameObject.AddComponent<EnergyUI>();
        valueField.SetValue(energyUI, energyText);
        snapshotMethod.Invoke(energyUI, new object[] { new VillageManagement.ResourceSnapshot(VillageManagement.ResourceType.Energy, 30, 100) });
        Assert.AreEqual("30/100", energyText.text);
    }

    [TestCase("Fruit", 1)]
    [TestCase("Fish", 2)]
    [TestCase("Pharmacy", 3)]
    [TestCase("ChickenTruck", 4)]
    [TestCase("Icecream", 5)]
    [TestCase("Bread", 6)]
    [TestCase("Coffee", 7)]
    public void BuildingUnlocksMatchRequestedLevels(string name, int level)
    {
        Assert.AreEqual(level, VillageManagement.GetBuildingUnlockLevel(name));
        Building building = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Village/{name}.prefab").GetComponent<Building>();
        Assert.AreEqual(level, building.RequiredVillageLevel);
    }

    [TestCase("hotSpring", 3)]
    [TestCase("hotel", 6)]
    [TestCase("FutureSpecialBuilding", 8)]
    public void SpecialBuildingUnlocksMatchRequestedLevels(string name, int level)
    {
        Assert.AreEqual(level, VillageManagement.GetSpecialBuildingUnlockLevel(name));
    }

    [TestCase(0, 1)] [TestCase(1, 2)] [TestCase(2, 4)] [TestCase(3, 6)]
    public void OilUnlocksMatchRequestedLevels(int index, int level)
    {
        Assert.AreEqual(level, VillageManagement.GetOilUnlockLevel(index));
    }

    [Test]
    public void LockedPathPurchaseDoesNotSpendOxygenOrCreateConstruction()
    {
        Path path = Root("Path", typeof(BoxCollider2D)).AddComponent<Path>();
        Building bread = Root("Bread").AddComponent<Building>();
        path.TryBuildSelected(bread);
        Assert.AreEqual(100, village.CurrentOxygen);
        Assert.IsNull(path.Building);
        Assert.IsFalse(path.HasActiveConstruction);
    }

    [Test]
    public void ScoreUiHidesOnlyGaugeAtNineAndKeepsShowingScore()
    {
        VillageScoreUI ui = Root("ScoreUI").AddComponent<VillageScoreUI>();
        TMP_Text level = Root("Level", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        TMP_Text score = Root("Points", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        Slider slider = Root("Gauge", typeof(RectTransform)).AddComponent<Slider>();
        Set(ui, "levelText", level); Set(ui, "scoreText", score);
        Set(ui, "scoreSlider", slider); Set(ui, "gaugeRoot", slider.gameObject);
        Call(ui, "Bind", village);
        village.AddVillageScore(3607);
        Assert.AreEqual("Village Lv. 9", level.text);
        Assert.AreEqual("7", score.text);
        Assert.IsFalse(slider.gameObject.activeSelf);
        Assert.IsTrue(score.gameObject.activeSelf);
        village.AddVillageScore(3);
        Assert.AreEqual("10", score.text);
    }

    [Test]
    public void TownHallActivatesAssignedObjectsOnlyAtTheirLevel()
    {
        VillageTownHall hall = Root("Hall", typeof(BoxCollider2D)).AddComponent<VillageTownHall>();
        GameObject unlock = Root("Level3Object");
        Set(hall, "levelActivations", new List<VillageTownHall.LevelActivation>
        {
            new VillageTownHall.LevelActivation { requiredVillageLevel = 3, linkedPrefab = unlock }
        });
        Call(hall, "Bind", village);
        Assert.IsFalse(unlock.activeSelf);
        village.AddVillageScore(300);
        Assert.IsTrue(unlock.activeSelf);
        village.RemoveVillageScore(9999);
        Assert.IsTrue(unlock.activeSelf);
        village.AddVillageScore(300);
        Assert.AreEqual(4, village.VillageLevel);
        Assert.IsFalse(unlock.activeSelf, "The previous level must turn off on level-up.");
        village.SetVillageProgress(3, 0);
        Assert.IsTrue(unlock.activeSelf);
    }

    [TestCase(1)]
    [TestCase(9)]
    public void TownHallOnLoadActivatesOnlyTheSavedVillageLevel(int savedLevel)
    {
        village.SaveData.villageLevel = savedLevel;
        VillageTownHall hall = Root("Hall", typeof(BoxCollider2D)).AddComponent<VillageTownHall>();
        var entries = new List<VillageTownHall.LevelActivation>();
        for (int level = 1; level <= 9; level++)
            entries.Add(new VillageTownHall.LevelActivation { requiredVillageLevel = level, linkedPrefab = Root("Level" + level) });
        Set(hall, "levelActivations", entries);
        Call(hall, "Bind", village);
        foreach (var entry in entries)
            Assert.AreEqual(entry.requiredVillageLevel == savedLevel, entry.linkedPrefab.activeSelf,
                "Only the current saved level may remain visible, even when all scene objects initially start active.");
    }

    [Test]
    public void TownHallSwitchesPrefabInstancesAndReusesThePreviousLevelOnReset()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/Feedback/Emoji Happy.prefab");
        Assert.IsNotNull(prefab);
        VillageTownHall hall = Root("Hall", typeof(BoxCollider2D)).AddComponent<VillageTownHall>();
        var entries = new List<VillageTownHall.LevelActivation>();
        for (int level = 1; level <= 9; level++)
            entries.Add(new VillageTownHall.LevelActivation { requiredVillageLevel = level, linkedPrefab = prefab });
        Set(hall, "levelActivations", entries);
        Call(hall, "Bind", village);
        GameObject first = entries[0].instance;
        Assert.IsNotNull(first);
        Assert.AreEqual(1, hall.transform.childCount);
        village.SetVillageProgress(9, 0);
        Assert.IsFalse(first.activeSelf);
        Assert.IsNotNull(entries[8].instance);
        Assert.IsTrue(entries[8].instance.activeSelf);
        for (int i = 1; i < 8; i++) Assert.IsNull(entries[i].instance, "Skipped levels must not instantiate their prefabs.");
        village.SetVillageProgress(1, 0);
        Assert.AreSame(first, entries[0].instance);
        Assert.IsTrue(first.activeSelf);
        Assert.IsFalse(entries[8].instance.activeSelf);
        Assert.AreEqual(2, hall.transform.childCount, "Returning to an instantiated level must reuse its existing instance.");
    }

    [Test]
    public void VillageSceneHasConnectedGaugeAndUsableTownHallCollider()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/Village.unity", OpenSceneMode.Additive);
        try
        {
            VillageScoreUI score = null;
            VillageTownHall hall = null;
            VillanPath route = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (score == null) score = root.GetComponentInChildren<VillageScoreUI>(true);
                if (hall == null) hall = root.GetComponentInChildren<VillageTownHall>(true);
                if (route == null) route = root.GetComponentInChildren<VillanPath>(true);
            }
            Assert.IsNotNull(score);
            Assert.AreEqual("CanvasDynamic", score.transform.parent.name);
            Assert.IsNotNull(Get<Slider>(score, "scoreSlider").fillRect);
            Assert.IsNotNull(Get<TMP_Text>(score, "levelText"));
            Assert.IsNotNull(Get<TMP_Text>(score, "scoreText"));
            Assert.IsNotNull(hall);
            Assert.AreEqual(RigidbodyType2D.Static, hall.GetComponent<Rigidbody2D>().bodyType);
            Assert.Greater(hall.GetComponent<BoxCollider2D>().size.x, 0.5f);
            Assert.IsNotNull(route);
            Assert.Less(Vector3.Distance(hall.transform.position, route.GetMovePointPosition(route.MovePoints.Count - 1)), 0.1f);
        }
        finally { EditorSceneManager.CloseScene(scene, true); }
    }

    private GameObject Root(string name, params Type[] components)
    {
        var root = new GameObject(name, components); roots.Add(root); return root;
    }
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Private).SetValue(target, value);
    private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Private).GetValue(target);
    private static object Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Private).Invoke(target, args);
}

public sealed class VillageTownHallPlayTests
{
    [UnityTest]
    public IEnumerator MonsterCollisionFlashesHallForPointTwoSecondsThenFadesBorderForHalfASecond()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        VillageManagement village = VillageManagement.EnsureInstance();
        typeof(VillageManagement).GetField("autoSaveOnChange", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(village, false);
        village.SaveData.villageLevel = 1;
        village.SaveData.villageScore = 55;
        village.SaveData.currentOxygen = 77;
        village.SaveData.currentEnergy = 33;
        var hallRoot = new GameObject("Hall", typeof(BoxCollider2D));
        var visual = new GameObject("Visual", typeof(SpriteRenderer));
        visual.transform.SetParent(hallRoot.transform, false);
        SpriteRenderer sprite = visual.GetComponent<SpriteRenderer>();
        Color originalColor = new Color(0.3f, 0.8f, 0.4f, 0.7f);
        sprite.color = originalColor;
        VillageTownHall hall = hallRoot.AddComponent<VillageTownHall>();
        typeof(VillageTownHall).GetField("visualRoot", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(hall, visual.transform);
        var enemyRoot = new GameObject("Enemy", typeof(BoxCollider2D), typeof(Rigidbody2D));
        Villan enemy = enemyRoot.AddComponent<Villan>();
        typeof(Villan).GetField("villageScoreDamage", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(enemy, 7);
        float deadline = Time.time + 0.5f;
        while (village.VillageScore == 55 && Time.time < deadline) yield return null;
        Assert.AreEqual(48, village.VillageScore);
        Assert.AreEqual(new Color(1, 0, 0, originalColor.a), sprite.color);
        Canvas border = hallRoot.GetComponentInChildren<Canvas>();
        Assert.IsNotNull(border);
        Assert.AreEqual(RenderMode.ScreenSpaceOverlay, border.renderMode);
        CanvasGroup borderGroup = border.GetComponent<CanvasGroup>();
        Assert.IsNotNull(borderGroup);
        Assert.AreEqual(1f, borderGroup.alpha);
        Assert.IsFalse(borderGroup.blocksRaycasts);
        Assert.AreEqual(0, border.GetComponentsInChildren<Image>().Length);
        VillageHitScreenBorder edge = border.GetComponentInChildren<VillageHitScreenBorder>();
        Assert.IsNotNull(edge);
        Assert.AreEqual(1f, edge.color.r);
        Assert.AreEqual(0f, edge.color.g);
        Assert.AreEqual(0f, edge.color.b);
        Assert.IsFalse(edge.raycastTarget);
        Assert.AreEqual(77, village.CurrentOxygen);
        Assert.AreEqual(33, village.CurrentEnergy);
        deadline = Time.time + 0.06f;
        while (Time.time < deadline) yield return null;
        Assert.Greater(Mathf.Abs(visual.transform.localPosition.x), 0.001f);
        hall.TakeDamage(2); // Restarting feedback must restore the original color and position first.
        deadline = Time.time + 0.25f;
        while (Time.time < deadline) yield return null;
        Assert.AreEqual(46, village.VillageScore);
        Assert.AreEqual(originalColor, sprite.color);
        Assert.AreEqual(Vector3.zero, visual.transform.localPosition);
        Assert.IsTrue(border.gameObject.activeSelf, "The border must keep fading after the hall has recovered.");
        Assert.That(borderGroup.alpha, Is.InRange(0.7f, 1f));
        deadline = Time.time + 0.2f;
        while (Time.time < deadline) yield return null;
        Assert.That(borderGroup.alpha, Is.InRange(0.3f, 0.7f));
        hall.TakeDamage(0); // A hit during the fade must immediately restore full border opacity.
        Assert.AreEqual(1f, borderGroup.alpha);
        deadline = Time.time + 0.25f;
        while (Time.time < deadline) yield return null;
        Assert.AreEqual(originalColor, sprite.color);
        Assert.AreEqual(Vector3.zero, visual.transform.localPosition);
        Assert.IsTrue(border.gameObject.activeSelf);
        deadline = Time.time + 0.5f;
        while (Time.time < deadline) yield return null;
        Assert.IsFalse(border.gameObject.activeSelf);
        Assert.AreEqual(0f, borderGroup.alpha);
        hall.TakeDamage(0);
        Assert.IsTrue(border.gameObject.activeSelf);
        Assert.AreEqual(1f, borderGroup.alpha);
        hall.enabled = false;
        Assert.IsFalse(border.gameObject.activeSelf);
        Assert.AreEqual(0f, borderGroup.alpha);
        Assert.AreEqual(originalColor, sprite.color);
        Assert.AreEqual(Vector3.zero, visual.transform.localPosition);
        Object.Destroy(hallRoot); Object.Destroy(enemyRoot); Object.Destroy(village.gameObject);
        yield return null;
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator TradeScoreAndEmojiRiseTogetherAtEachTradeEvenAfterCustomerReuse()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        VillageManagement village = PrepareVillage();
        var hall = new GameObject("Hall").AddComponent<VillageTownHall>();
        hall.GetComponent<BoxCollider2D>().enabled = false;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/Feedback/BloodCustomerHappy.prefab");
        Assert.IsNotNull(prefab);
        Set(hall, "customerEmojiPrefab", prefab);
        Set(hall, "scoreFont", AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/Paperlogy-8ExtraBold SDF.asset"));
        var color = new Color(0f, 1f, 1f, 0.6f);
        Set(hall, "scoreTextColor", color);
        Set(hall, "scoreTextSize", 6f);
        var customer = new GameObject("Customer", typeof(BoxCollider2D)).AddComponent<CustomerBlood>();
        var building = new GameObject("Fruit").AddComponent<Building>();
        Set(building, "villageScorePerTrade", 17);
        yield return WaitForGameSeconds(0.05f);
        building.AwardTradeVillageScore(customer);
        Assert.AreEqual(17, village.VillageScore);
        var scoreObject = GameObject.Find("Village Score");
        Assert.IsNotNull(scoreObject, "A completed trade should spawn its score.");
        var label = scoreObject.GetComponent<TextMeshPro>();
        Assert.IsNotNull(label);
        var first = label.GetComponentInParent<ArcadePopup>();
        Assert.IsNotNull(first);
        var sprite = first.GetComponentInChildren<SpriteRenderer>();
        Assert.IsNotNull(sprite);
        Assert.AreEqual("+17", label.text);
        Assert.AreEqual(6f, label.fontSize);
        Assert.AreEqual(color, label.color);
        Assert.AreEqual(-30f, Mathf.DeltaAngle(0f, label.transform.eulerAngles.z), 0.001f);
        Assert.AreEqual(Quaternion.identity, first.transform.rotation);
        Assert.AreEqual(1f, label.transform.lossyScale.x, 0.001f);
        Assert.Greater(label.transform.position.y, sprite.bounds.max.y);
        Vector3 origin = customer.transform.position;
        Vector3 labelOrigin = label.transform.position;
        Assert.AreEqual(origin, first.transform.position);
        customer.transform.position = new Vector3(3f, 4f, 0f);
        yield return WaitForGameSeconds(0.05f);
        Assert.Greater(first.transform.position.y, origin.y);
        Assert.Greater(label.transform.position.y, labelOrigin.y);
        Assert.Less(sprite.color.a, 1f);
        building.AwardTradeVillageScore(customer);
        Assert.AreEqual(34, village.VillageScore);
        var popups = Object.FindObjectsByType<ArcadePopup>(FindObjectsSortMode.None);
        Assert.AreEqual(2, popups.Length);
        var second = popups[0] == first ? popups[1] : popups[0];
        Assert.AreNotSame(first, second);
        Assert.AreEqual(customer.transform.position, second.transform.position);
        customer.gameObject.SetActive(false);
        customer.gameObject.SetActive(true);
        yield return WaitForGameSeconds(0.15f);
        Assert.AreEqual(origin.x, first.transform.position.x);
        float rise = first.transform.position.y - origin.y;
        Assert.Greater(rise, 0f);
        Assert.AreEqual(rise, label.transform.position.y - labelOrigin.y, 0.001f);
        Assert.That(sprite.color.a, Is.GreaterThan(0f).And.LessThan(1f));
        Assert.AreEqual(color.a * sprite.color.a, label.alpha, 0.001f);
        Assert.Greater(second.GetComponentInChildren<SpriteRenderer>().color.a, sprite.color.a);
        yield return WaitForGameSeconds(0.45f);
        Assert.IsTrue(first == null && label == null);
        Assert.IsTrue(second == null);
        Assert.AreEqual(77, village.CurrentOxygen);
        Assert.AreEqual(33, village.CurrentEnergy);
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator CompletedLiftRideRewardsOnlyRegularCustomers()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        yield return CheckLiftRideFeedback();
        yield return new ExitPlayMode();
    }

    private static IEnumerator CheckLiftRideFeedback()
    {
        VillageManagement village = PrepareVillage();
        var hall = new GameObject("Hall").AddComponent<VillageTownHall>();
        Set(hall, "customerEmojiPrefab", AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/Feedback/Emoji Happy.prefab"));
        var customer = new GameObject("Customer", typeof(BoxCollider2D)).AddComponent<CustomerBlood>();
        var liftRoot = new GameObject("Lift");
        liftRoot.SetActive(false);
        Lift lift = liftRoot.AddComponent<Lift>();
        var pickup = new GameObject("Pickup").transform;
        var dropoff = new GameObject("Dropoff").transform;
        dropoff.position = Vector3.right;
        var ways = new[] { new GameObject("Way1").AddComponent<Way>(), new GameObject("Way2").AddComponent<Way>() };
        Set(lift, "platformPrefab", new GameObject("PlatformPrefab"));
        Set(lift, "platformMoveSpeed", 100f);
        Set(lift, "villageScorePerRide", 9);
        Set(lift, "connectedWays", ways);
        Type routeType = typeof(Lift).GetNestedType("PlatformRoute", BindingFlags.NonPublic);
        Array routes = Array.CreateInstance(routeType, 2);
        for (int i = 0; i < 2; i++)
        {
            object route = Activator.CreateInstance(routeType, true);
            routeType.GetField("dropPoints").SetValue(route, new[] { pickup, dropoff });
            routes.SetValue(route, i);
        }
        Set(lift, "platformRoutes", routes);
        bool success = true;
        yield return lift.TransportCustomer(customer, 0, Vector3.zero, (completed, _) => success = completed);
        Assert.IsFalse(success);
        Assert.AreEqual(0, village.VillageScore);
        Assert.IsNull(Object.FindFirstObjectByType<ArcadePopup>());
        liftRoot.SetActive(true);

        var mutant = new GameObject("Mutant", typeof(BoxCollider2D)).AddComponent<CustomerBlood>();
        Set(mutant, "spawnedAsMutant", true);
        yield return lift.TransportCustomer(mutant, 0, pickup.position, (completed, side) =>
        {
            success = completed;
            Assert.AreEqual(1, side);
        });
        Assert.IsTrue(success);
        Assert.AreEqual(dropoff.position, mutant.transform.position);
        Assert.AreEqual(0, village.VillageScore);
        Assert.IsNull(Object.FindFirstObjectByType<ArcadePopup>());

        int completions = 0;
        yield return lift.TransportCustomer(customer, 0, Vector3.zero, (completed, side) =>
        {
            Assert.IsTrue(completed);
            Assert.AreEqual(1, side);
            completions++;
        });
        Assert.AreEqual(1, completions);
        Assert.AreEqual(9, village.VillageScore);
        var popup = Object.FindFirstObjectByType<ArcadePopup>();
        Assert.IsNotNull(popup);
        var label = popup.GetComponentInChildren<TextMeshPro>();
        Assert.AreEqual("+9", label.text);
        Assert.AreEqual(-30f, Mathf.DeltaAngle(0f, label.transform.eulerAngles.z), 0.001f);
        Assert.AreEqual(dropoff.position, customer.transform.position);
        customer.transform.position += Vector3.right;
        Assert.AreEqual(77, village.CurrentOxygen);
        Assert.AreEqual(33, village.CurrentEnergy);
        yield return WaitForGameSeconds(0.1f);
        Assert.AreEqual(9, village.VillageScore);
        Assert.AreEqual(dropoff.position.x, popup.transform.position.x);
        Assert.Greater(popup.transform.position.y, dropoff.position.y);
        Assert.Less(label.alpha, 1f);
    }

    private static VillageManagement PrepareVillage()
    {
        VillageManagement village = VillageManagement.EnsureInstance();
        Set(village, "autoSaveOnChange", false);
        village.SaveData.villageLevel = 1;
        village.SaveData.villageScore = 0;
        village.SaveData.currentOxygen = 77;
        village.SaveData.currentEnergy = 33;
        return village;
    }

    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

    private static IEnumerator WaitForGameSeconds(float seconds)
    {
        float deadline = Time.time + seconds;
        while (Time.time < deadline) yield return null;
    }

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }
}
#endif
