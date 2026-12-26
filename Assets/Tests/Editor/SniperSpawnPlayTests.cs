#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class SniperSpawnPlayTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private MutantTrigger trigger;
    private Sniper sniper;
    private Button icon;
    private int previousCaptureFramerate;

    private static IEnumerator WaitForGameSeconds(float seconds)
    {
        float deadline = Time.time + seconds;
        while (Time.time < deadline) yield return null;
    }

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        previousCaptureFramerate = Time.captureFramerate;
        Time.captureFramerate = 60;

        var root = new GameObject("Test village");
        root.SetActive(false);
        var village = root.AddComponent<VillageManagement>();
        typeof(VillageManagement).GetField("loaded", Private).SetValue(village, true);
        typeof(VillageManagement).GetField("autoSaveOnChange", Private).SetValue(village, false);
        root.SetActive(true);
        yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/Village.unity",
            new LoadSceneParameters(LoadSceneMode.Single));
        yield return null;

        sniper = Object.FindFirstObjectByType<Sniper>();
        trigger = Object.FindFirstObjectByType<MutantTrigger>();
        icon = (Button)typeof(Sniper).GetField("sniperIcon", Private).GetValue(sniper);
        typeof(MutantTrigger).GetField("spriteChangeSeconds", Private).SetValue(trigger, Vector2.zero);
    }

    private static SerializedProperty LevelCycles(SerializedObject settings, int level)
    {
        var groups = settings.FindProperty("villageLevelCycles");
        for (int i = 0; i < groups.arraySize; i++)
        {
            var group = groups.GetArrayElementAtIndex(i);
            if (group.FindPropertyRelative("villageLevel").intValue == level)
                return group.FindPropertyRelative("contaminationCycles");
        }
        Assert.Fail($"Missing cycles for village level {level}");
        return null;
    }

    private static void ConfigureCycle(SerializedObject settings, int level, float interval, int percent, int bossPercent)
    {
        var cycles = LevelCycles(settings, level);
        cycles.arraySize = 1;
        var cycle = cycles.GetArrayElementAtIndex(0);
        cycle.FindPropertyRelative("intervalSeconds").floatValue = interval;
        cycle.FindPropertyRelative("mutantPercent").intValue = percent;
        cycle.FindPropertyRelative("bossPercent").intValue = bossPercent;
        settings.ApplyModifiedPropertiesWithoutUndo();
    }

    private void StartCycle(float interval = 0.3f, int percent = 10, int bossPercent = 0,
        float? timeLimit = null, float? eliminationTime = null)
    {
        trigger.enabled = false;
        var settings = new SerializedObject(trigger);
        int level = VillageManagement.Instance.VillageLevel;
        ConfigureCycle(settings, level, interval, percent, bossPercent);
        if (timeLimit.HasValue) settings.FindProperty("mutantCycleTimeLimit").floatValue = timeLimit.Value;
        if (eliminationTime.HasValue)
            LevelCycles(settings, level).GetArrayElementAtIndex(0).FindPropertyRelative("mutantEliminationTime").floatValue = eliminationTime.Value;
        settings.ApplyModifiedPropertiesWithoutUndo();
        trigger.enabled = true;
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (!Application.isPlaying) yield break;
        Time.captureFramerate = previousCaptureFramerate;
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator DragWorksBeforeRevealAndContinuesWhenAMutantRespawns()
    {
        typeof(MutantTrigger).GetField("spriteChangeSeconds", Private).SetValue(trigger, new Vector2(5f, 5f));
        icon.onClick.Invoke();
        Assert.IsFalse(sniper.CanSnipe);
        Assert.AreEqual(0, EntranceManagement.Instance.ActiveMutantCount);

        var handle = (GameObject)typeof(Sniper).GetField("handle", Private).GetValue(sniper);
        var pointer = new PointerEventData(EventSystem.current)
        {
            button = PointerEventData.InputButton.Left,
            position = Camera.main.pixelRect.center
        };
        sniper.OnPointerDown(pointer);
        float startX = handle.transform.position.x;
        pointer.position += Vector2.right * 20f;
        sniper.OnDrag(pointer);
        Assert.Greater(handle.transform.position.x, startX);
        sniper.OnPointerUp(pointer);

        sniper.OnPointerDown(pointer);
        float beforeExit = handle.transform.position.x;
        StartCycle();
        yield return WaitForGameSeconds(0.4f);
        Assert.AreEqual(1, EntranceManagement.Instance.ActiveMutantCount);
        foreach (var customer in Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None))
            if (customer.IsMutant) EntranceManagement.Instance.RecycleCustomer(customer);
        yield return null;
        Assert.AreEqual(1, EntranceManagement.Instance.ActiveMutantCount);
        Assert.IsFalse(sniper.CanSnipe);
        pointer.position += Vector2.right * 20f;
        sniper.OnDrag(pointer);
        Assert.Greater(handle.transform.position.x, beforeExit);
        sniper.OnPointerUp(pointer);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator SniperHidesStoreAndBoxUntilClosed()
    {
        var store = Object.FindFirstObjectByType<Tycoon.Store>().gameObject;
        var box = Object.FindFirstObjectByType<Tycoon.Box>().gameObject;
        var shop = Object.FindFirstObjectByType<Shop>().gameObject;
        icon.onClick.Invoke();
        yield return null;
        Assert.IsFalse(store.activeInHierarchy);
        Assert.IsFalse(box.activeInHierarchy);
        Assert.IsTrue(shop.activeInHierarchy);
        Assert.IsTrue(icon.gameObject.activeInHierarchy);

        icon.onClick.Invoke();
        Assert.IsTrue(store.activeInHierarchy);
        Assert.IsTrue(box.activeInHierarchy);

        store.SetActive(false);
        icon.onClick.Invoke();
        Assert.IsFalse(box.activeInHierarchy);
        sniper.OnCancel(new BaseEventData(EventSystem.current));
        Assert.IsFalse(store.activeSelf);
        Assert.IsTrue(box.activeInHierarchy);

        store.SetActive(true);
        icon.onClick.Invoke();
        sniper.enabled = false;
        Assert.IsTrue(store.activeInHierarchy);
        Assert.IsTrue(box.activeInHierarchy);
    }

    [UnityTest]
    public IEnumerator PressingAnotherButtonClosesAimAndLetsTheSamePressReachTheButton()
    {
        icon.onClick.Invoke();
        yield return null;
        var runtime = Tycoon.DeliveryRuntime.Current;
        var press = typeof(Tycoon.DeliveryRuntime).GetMethod("Press", Private);
        var surface = sniper.GetComponent<Image>();
        var pointer = new PointerEventData(EventSystem.current) { position = Camera.main.pixelRect.center };
        press.Invoke(runtime, new object[] { pointer.position, -1 });
        Assert.IsTrue(surface.raycastTarget);
        sniper.OnPointerDown(pointer);

        var shop = Object.FindFirstObjectByType<Shop>().GetComponent<Button>();
        var rect = (RectTransform)shop.transform;
        rect.anchoredPosition = new Vector2(160f, 0f);
        Canvas.ForceUpdateCanvases();
        Vector2 position = RectTransformUtility.WorldToScreenPoint(Camera.main, rect.TransformPoint(rect.rect.center));
        press.Invoke(runtime, new object[] { position, 1 });
        Assert.IsFalse(surface.raycastTarget);
        Assert.IsNotNull(Object.FindFirstObjectByType<Tycoon.Store>());
        Assert.IsNotNull(Object.FindFirstObjectByType<Tycoon.Box>());
        Assert.IsNull(typeof(Sniper).GetField("handle", Private).GetValue(sniper));
        sniper.OnPointerUp(pointer);

        var hits = new List<RaycastResult>();
        var shopPress = new PointerEventData(EventSystem.current) { position = position };
        EventSystem.current.RaycastAll(shopPress, hits);
        Assert.IsNotEmpty(hits);
        Assert.AreSame(shop.gameObject, ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, shopPress,
            ExecuteEvents.pointerClickHandler));
        Assert.IsNotNull(Object.FindFirstObjectByType<VillageShopPanel>());
        int releaseFrame = Time.frameCount;
        while (Time.frameCount == releaseFrame) yield return null;
        Assert.IsFalse(Sniper.BlocksVillageInput);
    }

    // Advance one walking step at a time so render frame timing cannot affect the ratio.
    private static float WalkOneStep(CustomerBlood customer)
    {
        Physics2D.SyncTransforms();
        Vector3 start = customer.transform.position;
        IEnumerator route = customer.MoveDirectToPointRoutine(start + Vector3.right * 5f);
        Assert.IsTrue(route.MoveNext());
        Assert.IsTrue(((IEnumerator)route.Current).MoveNext());
        return customer.transform.position.x - start.x;
    }

    private static Collider2D Hitbox(CustomerBlood customer) =>
        customer.transform.Find("Visual").GetComponent<Collider2D>();

    private static int PrefabKillScore(CustomerBlood mutant) =>
        new SerializedObject(mutant.SourcePrefab).FindProperty("villageScorePerKill").intValue;

    private static ArcadePopup[] AllClearBanners() =>
        System.Array.FindAll(Object.FindObjectsByType<ArcadePopup>(FindObjectsSortMode.None),
            popup => popup.name == "All clear(Clone)");

    [UnityTest]
    public IEnumerator JumpMovesOnlyTheShotTargetAndKeepsTheBoostWithADifferentSprite()
    {
        StartCycle();
        yield return WaitForGameSeconds(0.5f);
        var mutant = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None), c => c.IsMutant);
        mutant.StopAllCoroutines();
        var body = mutant.GetComponent<Collider2D>();
        var hitbox = Hitbox(mutant);
        var visual = hitbox.GetComponent<SpriteRenderer>();
        var settings = new SerializedObject(mutant);
        var jump = (Sprite)settings.FindProperty("walkingSprite").objectReferenceValue;
        settings.FindProperty("jumpSprite").objectReferenceValue = jump;
        settings.FindProperty("jumpIntervalMin").floatValue = 0f;
        settings.FindProperty("jumpIntervalMax").floatValue = 0f;
        settings.ApplyModifiedPropertiesWithoutUndo();
        float baseline = WalkOneStep(mutant);
        float groundY = mutant.transform.position.y;
        icon.onClick.Invoke();
        var handle = (GameObject)typeof(Sniper).GetField("handle", Private).GetValue(sniper);
        var shot = handle.transform.Find("Sniper aim/Sniper").GetComponent<Collider2D>();
        Physics2D.SyncTransforms();
        handle.transform.position += body.bounds.center - shot.bounds.center;
        float boosted = WalkOneStep(mutant);
        Assert.Greater(boosted, baseline);
        yield return WaitForGameSeconds(settings.FindProperty("jumpDuration").floatValue * 0.5f);
        Assert.AreSame(jump, visual.sprite);
        Assert.That(WalkOneStep(mutant), Is.EqualTo(boosted).Within(0.00001f));
        Physics2D.SyncTransforms();
        Assert.AreEqual(groundY, mutant.transform.position.y);
        // At the apex a shot centered on the ground must clear the airborne hitbox.
        Assert.Greater(hitbox.bounds.min.y, body.bounds.center.y + shot.bounds.extents.y);

        void FireAt(Collider2D target)
        {
            handle.transform.position += target.bounds.center - shot.bounds.center;
            Physics2D.SyncTransforms();
            Assert.IsTrue(shot.Distance(target).isOverlapped);
            typeof(Sniper).GetMethod("FireNext", Private).Invoke(sniper, null);
        }

        FireAt(body);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        FireAt(hitbox);
        Assert.AreEqual(0, trigger.MutantsRemaining);
        Assert.IsFalse(hitbox.enabled);
        Assert.AreEqual(Vector3.zero, visual.transform.localPosition);
    }

    [UnityTest]
    public IEnumerator JumpWaitUsesBoostedStepsAndLandingOrBoardingResetsTheVisual()
    {
        StartCycle();
        yield return WaitForGameSeconds(0.5f);
        var mutant = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None), c => c.IsMutant);
        mutant.StopAllCoroutines();
        var visual = Hitbox(mutant).GetComponent<SpriteRenderer>();
        Sprite original = visual.sprite;
        var settings = new SerializedObject(mutant);
        settings.FindProperty("jumpIntervalMin").floatValue = 2.1f * Time.fixedDeltaTime;
        settings.FindProperty("jumpIntervalMax").floatValue = 2.9f * Time.fixedDeltaTime;
        settings.ApplyModifiedPropertiesWithoutUndo();
        icon.onClick.Invoke();
        var handle = (GameObject)typeof(Sniper).GetField("handle", Private).GetValue(sniper);
        var aim = handle.transform.Find("Sniper aim").GetComponent<Collider2D>();
        for (int i = 0; i < 2; i++)
        {
            Physics2D.SyncTransforms();
            handle.transform.position += mutant.GetComponent<Collider2D>().bounds.center - aim.bounds.center;
            WalkOneStep(mutant);
            WalkOneStep(mutant);
            yield return WaitForGameSeconds(0.06f);
            Assert.AreEqual(Vector3.zero, visual.transform.localPosition);
            WalkOneStep(mutant);
            yield return WaitForGameSeconds(0.08f);
            Assert.Greater(visual.transform.localPosition.y, 0f);
            Assert.AreSame(original, visual.sprite);
            if (i == 0)
            {
                handle.transform.position += Vector3.up * 10f;
                WalkOneStep(mutant);
                Assert.Greater(visual.transform.localPosition.y, 0f);
                yield return WaitForGameSeconds(0.3f);
                Assert.AreEqual(Vector3.zero, visual.transform.localPosition);
            }
        }

        var carrier = new GameObject("Test platform").transform;
        carrier.position = mutant.transform.position;
        mutant.AttachToCarrier(carrier, Vector3.zero);
        Assert.AreEqual(Vector3.zero, visual.transform.localPosition);
        Assert.IsTrue(Hitbox(mutant).enabled);
        yield return WaitForGameSeconds(0.1f);
        Assert.AreEqual(Vector3.zero, visual.transform.localPosition);
        mutant.DetachFromCarrier(carrier.position);
        Object.Destroy(carrier.gameObject);
    }

    [UnityTest]
    public IEnumerator AimBoxBoostsOnlyRevealedMutantsAndRestoresSpeedOnExitOrClose()
    {
        icon.onClick.Invoke();
        var handle = (GameObject)typeof(Sniper).GetField("handle", Private).GetValue(sniper);
        var aim = handle.transform.Find("Sniper aim").GetComponent<BoxCollider2D>();
        typeof(MutantTrigger).GetField("spriteChangeSeconds", Private).SetValue(trigger, new Vector2(0.2f, 0.2f));
        StartCycle();
        yield return WaitForGameSeconds(0.4f);
        var mutant = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant);
        Assert.IsNotNull(mutant);
        mutant.StopAllCoroutines();
        var body = mutant.GetComponent<Collider2D>();
        var normal = new GameObject("Normal customer", typeof(BoxCollider2D)).AddComponent<CustomerBlood>();

        handle.transform.position = mutant.transform.position + Vector3.up * 10f;
        float baseline = WalkOneStep(mutant);
        Assert.Greater(baseline, 0f);
        Physics2D.SyncTransforms();
        // Only the edge of the capsule overlaps the aim box, well outside the smaller shot area.
        handle.transform.position += body.bounds.center - aim.bounds.center +
            Vector3.right * (aim.bounds.extents.x + body.bounds.extents.x * 0.5f);
        var visual = mutant.GetComponentInChildren<SpriteRenderer>();
        var mutantSprite = (Sprite)typeof(CustomerBlood).GetField("mutantSprite", Private).GetValue(mutant);
        Assert.AreNotSame(mutantSprite, visual.sprite);
        Assert.That(WalkOneStep(mutant), Is.EqualTo(baseline).Within(0.00001f));
        yield return WaitForGameSeconds(0.2f);
        Assert.AreSame(mutantSprite, visual.sprite);
        float boosted = WalkOneStep(mutant);
        Assert.That(boosted, Is.EqualTo(baseline * 1.9f).Within(0.00001f)
            .Or.EqualTo(baseline * 2.2f).Within(0.00001f));
        Assert.That(WalkOneStep(mutant), Is.EqualTo(boosted).Within(0.00001f));
        normal.transform.position = (Vector2)aim.bounds.center;
        float normalInside = WalkOneStep(normal);

        handle.transform.position += Vector3.up * 10f;
        Assert.That(WalkOneStep(mutant), Is.EqualTo(baseline).Within(0.00001f));
        Assert.That(WalkOneStep(normal), Is.EqualTo(normalInside).Within(0.00001f));
        var picked = new HashSet<float>();
        var state = Random.state;
        try
        {
            Random.InitState(42);
            for (int i = 0; i < 24; i++)
            {
                handle.transform.position += body.bounds.center - aim.bounds.center;
                float inside = WalkOneStep(mutant);
                float multiplier = inside < baseline * 2.05f ? 1.9f : 2.2f;
                Assert.That(inside, Is.EqualTo(baseline * multiplier).Within(0.00001f));
                Assert.That(WalkOneStep(mutant), Is.EqualTo(inside).Within(0.00001f));
                picked.Add(multiplier);
                handle.transform.position += Vector3.up * 10f;
                Assert.That(WalkOneStep(mutant), Is.EqualTo(baseline).Within(0.00001f));
            }
        }
        finally
        {
            Random.state = state;
        }
        CollectionAssert.AreEquivalent(new[] { 1.9f, 2.2f }, picked);
        handle.transform.position -= Vector3.up * 10f;
        Assert.Greater(WalkOneStep(mutant), baseline);
        icon.onClick.Invoke();
        Assert.That(WalkOneStep(mutant), Is.EqualTo(baseline).Within(0.00001f));
    }

    [UnityTest]
    public IEnumerator CyclesArePickedFromInspectorWithASafeFallback()
    {
        var settings = new SerializedObject(trigger);
        int level = VillageManagement.Instance.VillageLevel;
        for (int i = 1; i <= VillageManagement.MaxVillageLevel; i++)
            Assert.Greater(LevelCycles(settings, i).arraySize, 0);
        var cycle = LevelCycles(settings, level).GetArrayElementAtIndex(0);
        Assert.IsNull(cycle.FindPropertyRelative("mutantCount"));
        var percentages = cycle.FindPropertyRelative("mutantPercent");
        Assert.AreEqual(SerializedPropertyType.Enum, percentages.propertyType);
        for (int i = 0; i <= 10; i++)
        {
            percentages.enumValueIndex = i;
            Assert.AreEqual(i * 10, percentages.intValue);
        }
        Assert.IsNull(cycle.FindPropertyRelative("riseSeconds"));
        Assert.IsNull(cycle.FindPropertyRelative("villageScore"));
        var groups = (IList)typeof(MutantTrigger).GetField("villageLevelCycles", Private).GetValue(trigger);
        var group = groups[level - 1];
        var cycles = (IList)group.GetType().GetField("contaminationCycles").GetValue(group);
        var next = typeof(MutantTrigger).GetMethod("NextCycle", Private);
        var picked = new HashSet<object>();
        var state = Random.state;
        try
        {
            Random.InitState(42);
            object previous = null;
            for (int i = 0; i < 64; i++)
            {
                object cycleChoice = next.Invoke(trigger, null);
                Assert.AreNotSame(previous, cycleChoice);
                picked.Add(cycleChoice);
                previous = cycleChoice;
            }
        }
        finally
        {
            Random.state = state;
        }
        CollectionAssert.AreEquivalent(cycles, picked);
        cycles.Clear();
        Assert.IsNotNull(next.Invoke(trigger, null));
        yield return null;
    }

    [UnityTest]
    public IEnumerator LevelChangeDuringWaitUsesBossPercentageOfTheNewMutantCount()
    {
        var management = Object.FindFirstObjectByType<CustomerBloodManagement>();
        management.GetAvailableEntries()[0].count += 20 - management.GetMaxActiveCustomerCount();
        VillageManagement.Instance.SetVillageProgress(1, 0);
        StartCycle(15f);
        var settings = new SerializedObject(trigger);
        ConfigureCycle(settings, 2, 0.1f, 50, 20);
        var boss = settings.FindProperty("mutantBossPrefab").objectReferenceValue;
        Assert.IsNotNull(boss);
        VillageManagement.Instance.SetVillageProgress(2, 0);
        yield return WaitForGameSeconds(2.5f);

        var mutants = System.Array.FindAll(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant);
        Assert.AreEqual(10, mutants.Length);
        Assert.AreEqual(2, System.Array.FindAll(mutants, customer => customer.SourcePrefab == boss).Length);
        Assert.AreEqual(0.5f, trigger.Contamination);
    }

    [UnityTest]
    public IEnumerator BossKeepsDamageOnReentryAndSpawnsAnEffectOnAllFourHits()
    {
        StartCycle(bossPercent: 100);
        yield return WaitForGameSeconds(0.4f);
        var entrance = EntranceManagement.Instance;
        var prefab = new SerializedObject(trigger).FindProperty("mutantBossPrefab").objectReferenceValue;
        CustomerBlood Boss() => System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.SourcePrefab == prefab && Hitbox(customer).enabled);
        int Effects() => System.Array.FindAll(Object.FindObjectsByType<Animator>(FindObjectsSortMode.None),
            animator => animator.name == "Customer mutant boss shots(Clone)").Length;
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        var boss = Boss();
        Assert.IsNotNull(boss);
        var settings = new SerializedObject(boss);
        var hitSprite = settings.FindProperty("mutantHitSprite").objectReferenceValue;
        float hitSeconds = settings.FindProperty("mutantHitSpriteSeconds").floatValue;
        var normal = settings.FindProperty("mutantSprite").objectReferenceValue;
        var death = settings.FindProperty("mutantDestroySprites").GetArrayElementAtIndex(0).objectReferenceValue;
        Assert.IsNotNull(hitSprite);
        Assert.AreNotSame(normal, hitSprite);
        long before = VillageManagement.Instance.VillageScore;
        fire.Invoke(sniper, new object[] { new[] { boss.GetComponent<Collider2D>() } });
        Assert.AreEqual(0, Effects());
        for (int hit = 1; hit <= 4; hit++)
        {
            if (hit == 3)
            {
                entrance.RecycleCustomer(boss);
                yield return null;
                boss = Boss();
                Assert.IsNotNull(boss);
                Assert.AreSame(normal, Hitbox(boss).GetComponent<SpriteRenderer>().sprite);
            }
            var collider = Hitbox(boss);
            int effectsBefore = Effects();
            fire.Invoke(sniper, new object[] { new[] { collider, collider } });
            Assert.AreEqual(effectsBefore + 1, Effects());
            var visual = collider.GetComponent<SpriteRenderer>();
            Assert.AreSame(hit == 4 ? death : hitSprite, visual.sprite);
            if (hit == 1)
            {
                yield return WaitForGameSeconds(hitSeconds * 0.5f);
                Assert.AreSame(hitSprite, visual.sprite);
                yield return WaitForGameSeconds(hitSeconds * 0.5f + 0.04f);
                Assert.AreSame(normal, visual.sprite);
            }
            Assert.AreEqual(hit == 4 ? 0 : 1, trigger.MutantsRemaining);
            Assert.AreEqual(hit == 4 ? 0 : 1, entrance.ActiveMutantCount);
            if (hit < 4) Assert.AreEqual(before, VillageManagement.Instance.VillageScore);
        }
        Assert.Greater(VillageManagement.Instance.VillageScore, before);
        yield return WaitForGameSeconds(0.35f);
        Assert.AreNotSame(normal, Hitbox(boss).GetComponent<SpriteRenderer>().sprite);
        Assert.AreEqual(0, Effects());
    }

    [UnityTest]
    public IEnumerator BossHitSpriteRestoresJumpAndSurvivesLanding()
    {
        StartCycle(bossPercent: 100);
        yield return WaitForGameSeconds(0.4f);
        var boss = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None), c => c.IsMutant);
        var visual = Hitbox(boss).GetComponent<SpriteRenderer>();
        var settings = new SerializedObject(boss);
        var hitSprite = settings.FindProperty("mutantHitSprite").objectReferenceValue;
        float recoverySeconds = settings.FindProperty("mutantHitSpriteSeconds").floatValue + 0.04f;
        var jump = settings.FindProperty("jumpSprite").objectReferenceValue;
        var normal = settings.FindProperty("mutantSprite").objectReferenceValue;
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        void Hit() => fire.Invoke(sniper, new object[] { new[] { Hitbox(boss) } });

        typeof(CustomerBlood).GetField("jumpStartedAt", Private).SetValue(boss, Time.time);
        Hit();
        yield return WaitForGameSeconds(recoverySeconds);
        Assert.AreSame(jump, visual.sprite);
        Hit();
        typeof(CustomerBlood).GetMethod("ResetMutantJump", Private).Invoke(boss, null);
        Assert.AreSame(hitSprite, visual.sprite);
        yield return WaitForGameSeconds(recoverySeconds);
        Assert.AreSame(normal, visual.sprite);
    }

    [UnityTest]
    public IEnumerator ContaminationRisesGraduallyWithSniperClosedAndTracksKillsAndDepartures()
    {
        var entrance = EntranceManagement.Instance;
        var panel = Object.FindFirstObjectByType<ContaminationUI>();
        Assert.IsNotNull(panel);
        Assert.AreEqual("CanvasDynamic", panel.transform.parent.name);
        Assert.AreEqual("Contamination UI", panel.name);
        var rect = (RectTransform)panel.transform;
        var rest = rect.anchoredPosition;
        var group = panel.GetComponent<CanvasGroup>();
        Assert.IsFalse(group.blocksRaycasts);
        var gauge = panel.transform.Find("Time Gauge").GetComponent<RectTransform>();
        var background = (RectTransform)panel.transform.Find("Background");
        Assert.Less(background.GetSiblingIndex(), gauge.GetSiblingIndex());
        var fill = gauge.GetComponent<Image>();
        Assert.IsNull(fill.sprite, "The fill must be a solid quad without sprite padding.");
        Assert.AreEqual(1f, fill.color.a);
        Assert.AreEqual(0f, gauge.pivot.x);
        Vector2 gaugeCenter = gauge.anchoredPosition + gauge.rect.center;
        Assert.IsTrue(background.rect.Contains(gaugeCenter - background.anchoredPosition));
        var mutantNum = panel.transform.Find("mutant num").GetComponent<TMPro.TMP_Text>();

        void Check(int count)
        {
            Assert.AreEqual(count, trigger.MutantsRemaining);
            Assert.AreEqual(count, entrance.ActiveMutantCount);
            Assert.AreEqual(count / 17f, trigger.Contamination, 0.00001f);
            Assert.AreEqual(count > 0 ? 1f : 0f, group.alpha);
            Assert.AreEqual(count > 0, mutantNum.gameObject.activeInHierarchy);
            if (count > 0) Assert.AreEqual(count.ToString(), mutantNum.text);
        }

        StartCycle(0.3f, 70, eliminationTime: 2f);
        icon.onClick.Invoke();
        Check(0);
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.2f);
        Check(0);
        yield return WaitForGameSeconds(0.16f);
        Check(1);
        Assert.AreEqual(rest.x, rect.anchoredPosition.x, 0.001f);
        Assert.Greater(rect.anchoredPosition.y, rest.y);
        Assert.That(gauge.localScale.x, Is.InRange(0.93f, 1f));
        sniper.enabled = false;
        yield return WaitForGameSeconds(0.12f);
        Assert.AreEqual(rest.x, rect.anchoredPosition.x, 0.001f);
        Assert.Less(rect.anchoredPosition.y, rest.y);
        yield return WaitForGameSeconds(0.83f);
        Check(6);
        Assert.AreEqual(rest, rect.anchoredPosition);
        Assert.That(gauge.localScale.x, Is.EqualTo(0.5f).Within(0.05f));
        yield return WaitForGameSeconds(1.2f);
        Check(12);
        Assert.AreEqual(0f, gauge.localScale.x);

        sniper.enabled = true;
        icon.onClick.Invoke();
        var customers = Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None);
        var mutant = System.Array.Find(customers, c => c.IsMutant);
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        fire.Invoke(sniper, new object[] { new[] { Hitbox(mutant) } });
        Check(11);
        foreach (var customer in customers)
            if (customer.IsMutant && customer != mutant) entrance.RecycleCustomer(customer);
        // Recycled mutants still count while waiting for the next spawn update.
        Assert.AreEqual("11", mutantNum.text);
        Assert.AreEqual(1f, group.alpha);
        yield return WaitForGameSeconds(0.05f);
        Check(11);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator PercentageTargetsUseTotalBloodCapacityWithoutStacking()
    {
        var management = Object.FindFirstObjectByType<CustomerBloodManagement>();
        var panel = Object.FindFirstObjectByType<ContaminationUI>();
        var countLabel = panel.transform.Find("mutant num").GetComponent<TMPro.TMP_Text>();
        var group = panel.GetComponent<CanvasGroup>();
        var gauge = panel.transform.Find("Time Gauge").GetComponent<RectTransform>();
        var mutantIcon = panel.transform.Find("Mutant sprite").gameObject;
        var iconRect = (RectTransform)mutantIcon.transform;
        var iconScale = new Vector3(0.7f, 1.2f, 1f);
        panel.enabled = false;
        countLabel.fontSize = 32f;
        iconRect.localScale = iconScale;
        panel.enabled = true;
        Assert.AreEqual(iconScale, iconRect.localScale);
        var firstEntry = management.GetAvailableEntries()[0];

        firstEntry.count += 20 - management.GetMaxActiveCustomerCount();
        StartCycle(0.1f, 50, eliminationTime: 0f);
        yield return WaitForGameSeconds(2.5f);
        Assert.AreEqual(1f, group.alpha);
        Assert.AreEqual(0f, gauge.localScale.x);
        Assert.AreEqual(10, EntranceManagement.Instance.ActiveMutantCount);
        Assert.AreEqual("10", countLabel.text);
        Assert.AreEqual(32f, countLabel.fontSize);
        Assert.AreEqual(iconScale, iconRect.localScale);
        Assert.AreEqual(0.5f, trigger.Contamination, 0.00001f);

        icon.onClick.Invoke();
        var hits = new List<Collider2D>();
        foreach (var customer in Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None))
            if (customer.IsMutant) hits.Add(Hitbox(customer));
        typeof(Sniper).GetMethod("TryFire", Private).Invoke(sniper, new object[] { hits });
        Assert.AreEqual(0, trigger.MutantsRemaining);
        Assert.IsEmpty(AllClearBanners(), "A zero elimination time disables the timed clear.");
        Assert.IsFalse(countLabel.gameObject.activeInHierarchy);
        icon.onClick.Invoke();
        var rect = (RectTransform)panel.transform;
        var rest = rect.anchoredPosition;
        yield return WaitForGameSeconds(0.05f);
        Assert.AreEqual(1f, group.alpha);
        Assert.AreEqual(rest.x, rect.anchoredPosition.x, 0.001f);
        Assert.Less(rect.anchoredPosition.y, rest.y);
        Assert.AreEqual(iconScale, iconRect.localScale);
        firstEntry.count += 10;
        StartCycle(0.1f, 90, eliminationTime: 4.8f);
        // A short interval reverses the exit without hiding or jumping to the top edge.
        yield return WaitForGameSeconds(0.2f);
        Assert.AreEqual(1f, group.alpha);
        Assert.AreEqual(rest.x, rect.anchoredPosition.x, 0.001f);
        Assert.LessOrEqual(rect.anchoredPosition.y, rest.y);
        yield return WaitForGameSeconds(2.3f);
        Assert.AreEqual(rest, rect.anchoredPosition);
        Assert.AreEqual(1f, group.alpha);
        Assert.That(gauge.localScale.x, Is.EqualTo(0.5f).Within(0.03f));
        Assert.AreEqual(27, EntranceManagement.Instance.ActiveMutantCount);
        Assert.AreEqual("27", countLabel.text);
        Assert.IsTrue(mutantIcon.activeInHierarchy);
        Assert.IsTrue(countLabel.gameObject.activeInHierarchy);
        Assert.AreEqual(iconScale, iconRect.localScale);
        Assert.AreEqual(32f, countLabel.fontSize);
        Assert.AreEqual(0.9f, trigger.Contamination, 0.00001f);
    }

    [UnityTest]
    public IEnumerator EachMutantUsesOneCustomerSlotUntilDefeated()
    {
        var entrance = EntranceManagement.Instance;
        int capacity = Object.FindFirstObjectByType<CustomerBloodManagement>().GetMaxActiveCustomerCount();
        typeof(EntranceManagement).GetField("spawnInterval", Private).SetValue(entrance, 0.3f);
        StartCycle(0.1f, 70);
        yield return WaitForGameSeconds(3f);
        Assert.AreEqual(12, entrance.ActiveMutantCount);
        Assert.AreEqual(capacity - 12, entrance.NormalCustomerCount);

        icon.onClick.Invoke();
        var mutant = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant);
        entrance.RecycleCustomer(mutant);
        yield return WaitForGameSeconds(0.4f);
        Assert.AreEqual(12, entrance.ActiveMutantCount);
        Assert.AreEqual(capacity - 12, entrance.NormalCustomerCount);
        typeof(Sniper).GetMethod("TryFire", Private).Invoke(sniper,
            new object[] { new[] { Hitbox(mutant) } });
        yield return WaitForGameSeconds(0.4f);
        Assert.AreEqual(11, entrance.ActiveMutantCount);
        Assert.AreEqual(capacity - 11, entrance.NormalCustomerCount);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator MutantAndBossScoresKeepPointNumPositionAndRotationWhenFacingChanges()
    {
        var management = Object.FindFirstObjectByType<CustomerBloodManagement>();
        management.GetAvailableEntries()[0].count += 20 - management.GetMaxActiveCustomerCount();
        StartCycle(percent: 10, bossPercent: 50, eliminationTime: 0f);
        yield return WaitForGameSeconds(2.5f);
        var mutants = System.Array.FindAll(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant && Hitbox(customer).enabled);
        Assert.AreEqual(2, mutants.Length);
        Assert.AreNotSame(mutants[0].SourcePrefab, mutants[1].SourcePrefab);
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        var face = typeof(CustomerBlood).GetMethod("UpdateFacing", Private);
        foreach (var mutant in mutants)
        {
            face.Invoke(mutant, new object[] { -1f });
            var marker = mutant.transform.Find("point num");
            Assert.IsNotNull(marker);
            marker.localPosition += Vector3.left + Vector3.forward;
            Vector3 origin = marker.position;
            var settings = new SerializedObject(mutant);
            int hits = settings.FindProperty("mutantHitsToKill").intValue;
            marker.localRotation = Quaternion.Euler(0f, 0f, hits == 1 ? -30f : 15f);
            Quaternion rotation = marker.rotation;
            face.Invoke(mutant, new object[] { 1f });
            Assert.AreNotEqual(origin, marker.position, "The root must actually turn for this test.");
            Assert.Greater(Quaternion.Angle(rotation, marker.rotation), 170f);
            var color = hits == 1 ? Color.cyan : new Color(1f, 0f, 1f, 0.5f);
            int reward = hits == 1 ? 7 : 13;
            settings.FindProperty("villageScorePerKill").intValue = reward;
            settings.FindProperty("scoreTextColor").colorValue = color;
            settings.ApplyModifiedPropertiesWithoutUndo();
            var shot = new object[] { new[] { Hitbox(mutant) } };
            for (int i = 1; i < hits; i++)
            {
                fire.Invoke(sniper, shot);
                Assert.IsNull(GameObject.Find("Village Score"));
            }
            fire.Invoke(sniper, shot);
            var label = GameObject.Find("Village Score").GetComponent<TMPro.TextMeshPro>();
            Assert.AreEqual($"+{reward}", label.text);
            Assert.Less(Vector3.Distance(origin, label.transform.position), 0.001f);
            Assert.Less(Quaternion.Angle(rotation, label.transform.rotation), 0.01f);
            Assert.AreEqual(color, label.color);
            marker.localPosition += Vector3.right;
            marker.localRotation = Quaternion.identity;
            yield return WaitForGameSeconds(0.15f);
            Assert.Less(Vector3.Distance(origin, label.transform.position), 0.001f);
            Assert.Less(Quaternion.Angle(rotation, label.transform.rotation), 0.01f);
            yield return WaitForGameSeconds(1f);
            Assert.IsTrue(label == null);
        }
    }

    [UnityTest]
    public IEnumerator TimedClearSlidesInOnceAfterTheLastBossThenFadesRight()
    {
        var camera = Camera.main;
        camera.aspect = 9f / 16f;
        StartCycle(0.3f, 10, bossPercent: 100, eliminationTime: 5f);
        yield return WaitForGameSeconds(0.4f);
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        void KillBoss()
        {
            var boss = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
                customer => customer.IsMutant && Hitbox(customer).enabled);
            var hits = new[] { Hitbox(boss) };
            for (int i = 0; i < 4; i++) fire.Invoke(sniper, new object[] { hits });
        }

        KillBoss();
        Assert.AreEqual(0, trigger.MutantsRemaining);
        Assert.IsEmpty(AllClearBanners(), "The next boss has not spawned yet.");
        yield return WaitForGameSeconds(2f);
        KillBoss();
        fire.Invoke(sniper, new object[] { new Collider2D[0] });
        var banners = AllClearBanners();
        Assert.AreEqual(1, banners.Length);
        var banner = banners[0];
        var sprite = banner.GetComponentInChildren<SpriteRenderer>();
        Assert.IsNotNull(sprite.sprite);
        Vector3 ViewPosition() => camera.WorldToViewportPoint(sprite.bounds.center);
        Assert.LessOrEqual(camera.WorldToViewportPoint(sprite.bounds.max).x, 0.001f);
        yield return WaitForGameSeconds(0.1f);
        Assert.That(ViewPosition().x, Is.InRange(0f, 0.49f));
        yield return WaitForGameSeconds(0.3f);
        camera.transform.position += Vector3.left;
        camera.orthographicSize *= 0.8f;
        yield return WaitForGameSeconds(0.1f);
        Assert.That(ViewPosition().x, Is.EqualTo(0.5f).Within(0.001f));
        Assert.That(ViewPosition().y, Is.EqualTo(0.5f).Within(0.001f));
        Assert.Less(camera.WorldToViewportPoint(sprite.bounds.max).x, 1f);
        Assert.AreEqual(1f, sprite.color.a);
        yield return WaitForGameSeconds(0.43f);
        Assert.Greater(ViewPosition().x, 0.5f);
        Assert.That(sprite.color.a, Is.GreaterThan(0f).And.LessThan(1f));
        yield return WaitForGameSeconds(0.3f);
        Assert.IsTrue(banner == null);
    }

    [UnityTest]
    public IEnumerator CycleSpansTwoSecondsAndAwardsBaseScorePlusOneEarlyClearBonus()
    {
        StartCycle(0.3f, 20);
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.4f);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        yield return WaitForGameSeconds(1.8f);
        Assert.AreEqual(2, trigger.MutantsRemaining);
        yield return WaitForGameSeconds(0.2f);
        var first = new List<Collider2D>();
        int expected = new SerializedObject(trigger).FindProperty("bonusVillageScore").intValue;
        foreach (var customer in Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None))
        {
            if (!customer.IsMutant) continue;
            first.Add(Hitbox(customer));
            expected += PrefabKillScore(customer);
        }
        Assert.AreEqual(3, first.Count);
        StartCycle(0.5f, 30);
        yield return WaitForGameSeconds(0.4f);

        var rect = (RectTransform)trigger.transform;
        var group = trigger.GetComponent<CanvasGroup>();
        var gauge = rect.Find("Time Gauge");
        var rest = rect.anchoredPosition;
        float beforeExit = gauge.localScale.x;
        long before = VillageManagement.Instance.VillageScore;
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        fire.Invoke(sniper, new object[] { first });
        Assert.AreEqual(before + expected, VillageManagement.Instance.VillageScore);
        fire.Invoke(sniper, new object[] { first });
        Assert.AreEqual(before + expected, VillageManagement.Instance.VillageScore);
        Assert.IsFalse(sniper.CanSnipe);
        Assert.AreEqual(1, AllClearBanners().Length);
        yield return WaitForGameSeconds(0.08f);
        Assert.AreEqual(rest.x, rect.anchoredPosition.x, 0.001f);
        Assert.Less(rect.anchoredPosition.y, rest.y);
        Assert.AreEqual(1f, group.alpha);
        Assert.AreEqual(beforeExit, gauge.localScale.x);
        yield return WaitForGameSeconds(0.1f);
        Assert.AreEqual(rest.x, rect.anchoredPosition.x, 0.001f);
        Assert.Greater(rect.anchoredPosition.y, rest.y);
        Assert.AreEqual(1f, group.alpha);
        yield return WaitForGameSeconds(0.16f);
        Assert.AreEqual(0f, group.alpha);
        Assert.AreEqual(rest, rect.anchoredPosition);
        Assert.AreEqual(0, trigger.MutantsRemaining);
        yield return WaitForGameSeconds(0.25f);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        Assert.AreEqual(1f, group.alpha);
        Assert.IsTrue(sniper.CanSnipe);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator SniperHasNoCounterAndKeepsIconClicksSeparateFromDragging()
    {
        Assert.IsNull(sniper.GetComponentInChildren<MutantTrigger>(true));
        // The scene uses a single icon sprite. Only the button itself should capture taps.
        Assert.IsNotNull(icon.image.sprite);
        Assert.IsTrue(icon.image.raycastTarget);
        foreach (var part in icon.GetComponentsInChildren<Image>())
        {
            if (part == icon.image) continue;
            Assert.IsNotNull(part.sprite, part.name);
            Assert.IsFalse(part.raycastTarget, part.name);
        }
        var press = new PointerEventData(EventSystem.current)
        {
            pointerPress = icon.gameObject,
            pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(icon.gameObject)
        };
        sniper.OnInitializePotentialDrag(press);
        Assert.IsNull(press.pointerDrag);
        press.pointerPress = press.pointerDrag = sniper.gameObject;
        sniper.OnInitializePotentialDrag(press);
        Assert.AreSame(sniper.gameObject, press.pointerDrag);
        Assert.IsFalse(press.useDragThreshold);
        icon.onClick.Invoke();
        yield return null;
        var labels = sniper.GetComponentsInChildren<TMPro.TMP_Text>(true);
        Assert.AreEqual(3, labels.Length);
        var collection = sniper.transform.Find("Sniper lev pos/sniper collection");
        Assert.IsNotNull(collection);
        Assert.AreEqual(Vector3.zero, collection.localPosition);
        for (int level = 1; level <= 3; level++)
        {
            var item = collection.Find($"sniper {level}");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/UI/sniper {level}.prefab");
            Assert.AreSame(prefab.GetComponent<SpriteRenderer>().sprite, item.GetComponent<SpriteRenderer>().sprite);
            var marker = item.Find("txt pos");
            var label = marker.GetComponentInChildren<TMPro.TMP_Text>(true);
            Assert.AreEqual(marker.position, label.transform.position);
            StringAssert.Contains($"Lv.{level}", label.text);
            Assert.IsFalse(label.raycastTarget);
            Assert.AreEqual(Color.clear, Choice(level).targetGraphic.color);
            var outline = item.Find("outline").GetComponent<SpriteRenderer>();
            var border = Border(level);
            Assert.AreEqual(level == sniper.SelectedLevel, border.enabled);
            Assert.AreSame(outline.sprite, border.sprite);
            Assert.AreEqual(outline.sortingLayerID, border.sortingLayerID);
            Assert.AreEqual(outline.sortingOrder - 1, border.sortingOrder);
            var panel = outline.transform.Find("Panel").GetComponent<SpriteRenderer>();
            Assert.AreSame(outline.sprite, panel.sprite);
            Assert.Less(panel.sortingOrder, border.sortingOrder);
            Assert.Less(Vector3.Distance(outline.bounds.center, border.bounds.center), 0.001f);
            Vector3 inset = outline.bounds.extents - border.bounds.extents;
            Assert.Greater(inset.x, 0f);
            Assert.AreEqual(inset.x, inset.y, 0.001f);
        }
        var settings = new SerializedObject(sniper);
        settings.FindProperty("selectedBorderColor").colorValue = Color.cyan;
        settings.ApplyModifiedPropertiesWithoutUndo();
        yield return null;
        Assert.AreEqual(Color.cyan, Border(sniper.SelectedLevel).color);
        icon.onClick.Invoke();
    }

    private Transform Collection => (Transform)typeof(Sniper).GetField("selector", Private).GetValue(sniper);

    private Button Choice(int level) =>
        Collection.Find($"sniper {level}").GetComponentInChildren<Button>(true);

    private SpriteRenderer Border(int level) =>
        Collection.Find($"sniper {level}/outline/Selection Border").GetComponent<SpriteRenderer>();

    [UnityTest]
    public IEnumerator CollectionRisesInLevelOrderAndRestartsOnReopen()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/sniper collection.prefab");
        Transform Item(int level) => Collection.Find($"sniper {level}");
        Vector3 Rest(int level) => prefab.transform.Find($"sniper {level}").localPosition;
        icon.onClick.Invoke();
        Vector3 start = Item(1).localPosition;
        Assert.Less(start.y, Rest(1).y);
        Assert.IsTrue(Item(1).gameObject.activeInHierarchy);
        Assert.IsFalse(Item(2).gameObject.activeInHierarchy);
        Assert.IsFalse(Item(3).gameObject.activeInHierarchy);
        yield return WaitForGameSeconds(0.115f);
        Assert.Greater(Item(1).localPosition.y, start.y);
        Assert.IsTrue(Item(2).gameObject.activeInHierarchy);
        Assert.Less(Item(2).localPosition.y, Rest(2).y);
        Assert.IsFalse(Item(3).gameObject.activeInHierarchy);

        icon.onClick.Invoke();
        for (int i = 1; i <= 3; i++)
            Assert.AreEqual(Rest(i), Item(i).localPosition);
        icon.onClick.Invoke();
        Assert.AreEqual(start, Item(1).localPosition);
        Assert.IsFalse(Item(2).gameObject.activeInHierarchy);
        yield return WaitForGameSeconds(0.2f);
        Assert.IsTrue(Item(3).gameObject.activeInHierarchy);
        Assert.Less(Item(3).localPosition.y, Rest(3).y);
        yield return WaitForGameSeconds(0.22f);
        for (int i = 1; i <= 3; i++)
            Assert.AreEqual(Rest(i), Item(i).localPosition);
    }

    [UnityTest]
    public IEnumerator CollectionCollidersCaptureTapsWithoutAiming()
    {
        var village = VillageManagement.Instance;
        village.SetCurrentOxygen(100);
        icon.onClick.Invoke();
        // All three choices are visible and still moving.
        yield return WaitForGameSeconds(0.2f);
        Canvas.ForceUpdateCanvases();
        var hits = new List<RaycastResult>();
        var pointer = new PointerEventData(EventSystem.current) { pointerId = 1 };
        void Tap(int level, bool onCaption)
        {
            var button = Choice(level);
            var box = button.GetComponentInParent<BoxCollider2D>();
            Vector3 point = onCaption ? box.transform.Find("txt pos").position : box.transform.TransformPoint(box.offset);
            pointer.position = RectTransformUtility.WorldToScreenPoint(Camera.main, point);
            EventSystem.current.RaycastAll(pointer, hits);
            Assert.IsNotEmpty(hits);
            var target = hits[0].gameObject;
            Assert.AreSame(button.gameObject, ExecuteEvents.ExecuteHierarchy(target, pointer, ExecuteEvents.pointerDownHandler));
            ExecuteEvents.ExecuteHierarchy(target, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(target, pointer, ExecuteEvents.pointerClickHandler);
            Assert.IsNull(typeof(Sniper).GetField("pointerId", Private).GetValue(sniper));
        }

        Tap(2, false);
        Assert.AreEqual(1, sniper.SelectedLevel);
        Assert.AreEqual(100, village.CurrentOxygen);
        village.SetVillageProgress(3, 0);
        village.SetCurrentOxygen(100);
        foreach (int level in new[] { 2, 3, 1 })
        {
            Tap(level, true);
            Assert.AreEqual(level, sniper.SelectedLevel);
            for (int i = 1; i <= 3; i++)
                Assert.AreEqual(i == level, Border(i).enabled);
            Tap(level, false);
            Assert.AreEqual(level, sniper.SelectedLevel);
        }
        Assert.AreEqual(10, village.CurrentOxygen);
        var first = Choice(1);
        var box = first.GetComponentInParent<BoxCollider2D>();
        box.enabled = false;
        EventSystem.current.RaycastAll(pointer, hits);
        Assert.IsFalse(hits.Exists(hit => hit.gameObject == first.gameObject));
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator LevelButtonsFollowSniperLevPosWhileOpenAndAfterReopening()
    {
        var marker = new GameObject("Sniper lev pos", typeof(RectTransform)).GetComponent<RectTransform>();
        marker.SetParent(sniper.transform.parent, false);
        marker.SetAsFirstSibling();
        marker.anchoredPosition = new Vector2(125f, -95f);
        var settings = new SerializedObject(sniper);
        settings.FindProperty("sniperLevPos").objectReferenceValue = null;
        settings.ApplyModifiedPropertiesWithoutUndo();
        icon.onClick.Invoke();

        void AssertCentered(Transform point)
        {
            Assert.Less(Vector2.Distance(point.position, Collection.position), 0.01f);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/sniper collection.prefab");
            Assert.AreEqual(prefab.transform.localScale * 140f, Collection.localScale);
        }

        AssertCentered(marker);
        marker.anchoredPosition += new Vector2(-60f, 40f);
        int movedFrame = Time.frameCount;
        while (Time.frameCount < movedFrame + 2) yield return null;
        AssertCentered(marker);
        icon.onClick.Invoke();
        Assert.IsFalse(Choice(2).gameObject.activeInHierarchy);

        var custom = new GameObject("Custom position", typeof(RectTransform)).GetComponent<RectTransform>();
        custom.SetParent(sniper.transform, false);
        custom.anchoredPosition = new Vector2(-25f, 75f);
        settings.Update();
        settings.FindProperty("sniperLevPos").objectReferenceValue = custom;
        settings.ApplyModifiedPropertiesWithoutUndo();
        icon.onClick.Invoke();
        AssertCentered(custom);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator SelectionRequiresLevelAndOxygenAndSurvivesSaveAndSceneReload()
    {
        var village = VillageManagement.Instance;
        village.SetCurrentOxygen(100);
        icon.onClick.Invoke();
        Assert.AreEqual(1, sniper.SelectedLevel);
        Assert.IsFalse(Choice(2).interactable);
        Choice(2).onClick.Invoke();
        Assert.AreEqual(100, village.CurrentOxygen);
        village.SetVillageProgress(3, 0);
        village.SetCurrentOxygen(29);
        Assert.IsFalse(Choice(2).interactable);
        Choice(2).onClick.Invoke();
        Assert.AreEqual(1, sniper.SelectedLevel);
        village.SetCurrentOxygen(100);
        Assert.IsTrue(Choice(2).interactable);

        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.Guid.NewGuid() + ".json");
        var fileName = typeof(VillageManagement).GetField("saveFileName", Private);
        var autoSave = typeof(VillageManagement).GetField("autoSaveOnChange", Private);
        object original = fileName.GetValue(village);
        try
        {
            fileName.SetValue(village, path);
            autoSave.SetValue(village, true);
            Choice(2).onClick.Invoke();
            Assert.IsFalse(Border(1).enabled);
            Assert.IsTrue(Border(2).enabled);
            Assert.AreEqual(70, village.CurrentOxygen);
            Choice(1).onClick.Invoke();
            Choice(2).onClick.Invoke();
            Assert.AreEqual(70, village.CurrentOxygen);
            Choice(3).onClick.Invoke();
            Assert.AreEqual(10, village.CurrentOxygen);
            Assert.IsTrue(System.IO.File.Exists(path));
            village.SaveData.selectedSniperLevel = 1;
            village.SaveData.purchasedSniperLevels.Clear();
            typeof(VillageManagement).GetField("loaded", Private).SetValue(village, false);
            village.Load();
            Assert.AreEqual(3, sniper.SelectedLevel);
            Assert.IsTrue(Choice(2).interactable);
        }
        finally
        {
            autoSave.SetValue(village, false);
            fileName.SetValue(village, original);
            System.IO.File.Delete(path);
        }

        yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/Village.unity",
            new LoadSceneParameters(LoadSceneMode.Single));
        yield return null;
        sniper = Object.FindFirstObjectByType<Sniper>();
        icon = (Button)typeof(Sniper).GetField("sniperIcon", Private).GetValue(sniper);
        icon.onClick.Invoke();
        Assert.AreEqual(3, sniper.SelectedLevel);
        Assert.IsTrue(Object.FindFirstObjectByType<SniperAim>().transform.Find("sniper3").gameObject.activeInHierarchy);
        Choice(2).onClick.Invoke();
        Assert.AreEqual(2, sniper.SelectedLevel);
        Assert.AreEqual(10, village.CurrentOxygen);
    }

    [UnityTest]
    public IEnumerator EachShotSpawnsOneUiBulletAtTheSelectedSniper()
    {
        VillageManagement.Instance.SetVillageProgress(3, 0);
        VillageManagement.Instance.SetCurrentOxygen(100);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/sniper ui bullet.prefab");
        var sprite = prefab.GetComponent<SpriteRenderer>().sprite;
        var pointer = new PointerEventData(EventSystem.current) { position = new Vector2(-500f, -500f) };
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.4f);
        var characters = new Transform[3];
        var origins = new Vector3[3];
        for (int i = 0; i < characters.Length; i++)
        {
            characters[i] = Collection.Find($"sniper {i + 1}/char");
            origins[i] = characters[i].localPosition;
        }
        for (int level = 1; level <= 3; level++)
        {
            if (level > 1) Choice(level).onClick.Invoke();
            if (level == 3)
            {
                // Fire immediately on reopening, while level 3 would still be hidden.
                icon.onClick.Invoke();
                icon.onClick.Invoke();
            }
            Assert.AreEqual(level, sniper.SelectedLevel);
            var item = Collection.Find($"sniper {level}");
            var point = item.Find("bullet point");
            var character = characters[level - 1].GetComponent<SpriteRenderer>();
            var origin = origins[level - 1];
            var pointPosition = point.localPosition;
            sniper.OnPointerDown(pointer);
            sniper.OnPointerUp(pointer);
            int expected = 1 + (int)typeof(Sniper).GetField("remainingShots", Private).GetValue(sniper);
            if (level == 2) Assert.That(expected, Is.InRange(2, 3));
            else Assert.AreEqual(level == 1 ? 1 : 5, expected);

            var seen = new HashSet<Transform>();
            int kicks = 0;
            bool wasRecoiling = false;
            float deadline = Time.time + 0.8f;
            while (Time.time < deadline)
            {
                bool recoiling = character.transform.localPosition.x < origin.x;
                if (recoiling && !wasRecoiling) kicks++;
                wasRecoiling = recoiling;
                Assert.AreEqual(pointPosition, point.localPosition);
                for (int i = 1; i <= 3; i++)
                {
                    if (i != level) Assert.AreEqual(origins[i - 1], characters[i - 1].localPosition);
                    var marker = Collection.Find($"sniper {i}/bullet point");
                    if (marker.childCount == 0) continue;
                    Assert.AreSame(point, marker);
                    Assert.AreEqual(1, marker.childCount);
                    var bullet = marker.GetChild(0);
                    if (!seen.Add(bullet)) continue;
                    Assert.IsTrue(recoiling);
                    Assert.IsTrue(bullet.gameObject.activeInHierarchy);
                    Assert.AreEqual(Vector3.zero, bullet.localPosition);
                    var renderer = bullet.GetComponent<SpriteRenderer>();
                    Assert.AreSame(sprite, renderer.sprite);
                    Assert.Greater(renderer.sortingOrder, character.sortingOrder);
                }
                yield return null;
            }
            Assert.AreEqual(expected, seen.Count);
            Assert.AreEqual(expected, kicks);
            Assert.AreEqual(origin, character.transform.localPosition);
            Assert.AreEqual(0, point.childCount);
        }
    }

    [UnityTest]
    public IEnumerator NewPressInterruptsQueuedShotsAndRestartsTheEntireBurst()
    {
        VillageManagement.Instance.SetVillageProgress(3, 0);
        VillageManagement.Instance.SetCurrentOxygen(100);
        StartCycle();
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.4f);
        var pointer = new PointerEventData(EventSystem.current) { position = new Vector2(-500f, -500f) };
        int Remaining() => (int)typeof(Sniper).GetField("remainingShots", Private).GetValue(sniper);
        void Tap()
        {
            sniper.OnPointerDown(pointer);
            sniper.OnPointerUp(pointer);
        }

        Canvas.ForceUpdateCanvases();
        var screen = RectTransformUtility.WorldToScreenPoint(Camera.main, Choice(3).transform.position);
        typeof(Tycoon.DeliveryRuntime).GetMethod("Press", Private)
            .Invoke(Tycoon.DeliveryRuntime.Current, new object[] { screen, -1 });
        var hits = new List<RaycastResult>();
        var click = new PointerEventData(EventSystem.current) { position = screen };
        EventSystem.current.RaycastAll(click, hits);
        Assert.IsNotEmpty(hits);
        Assert.AreSame(Choice(3).gameObject, ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, click,
            ExecuteEvents.pointerClickHandler));
        Tap();
        Assert.AreEqual(4, Remaining());
        yield return WaitForGameSeconds(0.17f);
        Assert.AreEqual(3, Remaining());
        sniper.OnPointerDown(pointer);
        Assert.AreEqual(0, Remaining());
        yield return WaitForGameSeconds(0.2f);
        sniper.OnPointerUp(pointer);
        Assert.AreEqual(4, Remaining());
        yield return WaitForGameSeconds(0.17f);
        Tap();
        Assert.AreEqual(4, Remaining());
        yield return WaitForGameSeconds(0.65f);
        Assert.AreEqual(0, Remaining());
        Choice(2).onClick.Invoke();
        Tap();
        Assert.That(Remaining(), Is.InRange(1, 2));
        Choice(1).onClick.Invoke();
        Tap();
        Assert.AreEqual(0, Remaining());
        Choice(3).onClick.Invoke();
        var mutant = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant);
        sniper.OnPointerDown(pointer);
        Physics2D.SyncTransforms();
        var handle = (GameObject)typeof(Sniper).GetField("handle", Private).GetValue(sniper);
        var shot = handle.transform.Find("Sniper aim/Sniper").GetComponent<Collider2D>();
        var offset = shot.bounds.center - handle.GetComponent<Collider2D>().bounds.center;
        pointer.position = Camera.main.WorldToScreenPoint(Hitbox(mutant).bounds.center - offset);
        sniper.OnPointerUp(pointer);
        Assert.IsFalse(sniper.CanSnipe);
        Assert.AreEqual(4, Remaining());
        yield return WaitForGameSeconds(0.17f);
        Assert.AreEqual(3, Remaining());
        Tap();
        Assert.AreEqual(4, Remaining());
        icon.onClick.Invoke();
        Assert.AreEqual(0, Remaining());
    }

    [UnityTest]
    public IEnumerator LevelSwitchUsesOnlyItsOwnLinesAndBulletAndRestoresTheirPositions()
    {
        VillageManagement.Instance.SetVillageProgress(3, 0);
        VillageManagement.Instance.SetCurrentOxygen(100);
        StartCycle();
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.4f);
        for (int i = 1; i <= 3; i++)
            Assert.IsTrue(Choice(i).gameObject.activeInHierarchy);
        var aim = Object.FindFirstObjectByType<SniperAim>().transform;
        var pointer = new PointerEventData(EventSystem.current) { position = new Vector2(-500f, -500f) };
        var aimSprites = new HashSet<Sprite>();
        var starts = new Vector3[4];
        var ends = new Vector3[4];
        foreach (int level in new[] { 1, 2, 3, 1 })
        {
            if (sniper.SelectedLevel != level) Choice(level).onClick.Invoke();
            for (int i = 1; i <= 3; i++)
                Assert.AreEqual(i == level, aim.Find($"sniper{i}").gameObject.activeInHierarchy);

            var group = aim.Find($"sniper{level}");
            aimSprites.Add(group.Find("aimBody").GetComponent<SpriteRenderer>().sprite);
            var bullet = group.Find("Bullet Pos").GetComponent<SpriteRenderer>();
            Assert.IsFalse(bullet.enabled);
            Assert.IsNotNull(bullet.sprite);
            foreach (var renderer in group.GetComponentsInChildren<SpriteRenderer>())
            {
                if (renderer == bullet) continue;
                Assert.IsTrue(renderer.enabled, renderer.name);
                Assert.IsNotNull(renderer.sprite, renderer.name);
                Assert.Greater(renderer.bounds.size.sqrMagnitude, 0f, renderer.name);
            }
            var directions = new HashSet<Vector2Int>();
            for (int i = 0; i < 4; i++)
            {
                var line = group.Find($"aimLine{i + 1}");
                Assert.IsNull(line.Find("Line"));
                starts[i] = line.localPosition;
                ends[i] = group.InverseTransformPoint(line.Find("end").position);
                directions.Add(Vector2Int.RoundToInt((ends[i] - starts[i]).normalized));
            }
            Assert.AreEqual(4, directions.Count);
            sniper.OnPointerDown(pointer);
            sniper.OnPointerUp(pointer);
            Assert.IsTrue(bullet.enabled);
            yield return WaitForGameSeconds(0.05f);
            for (int i = 0; i < 4; i++)
            {
                var line = group.Find($"aimLine{i + 1}");
                Assert.Less(Vector3.Distance(line.localPosition, ends[i]), Vector3.Distance(starts[i], ends[i]));
            }
            sniper.OnPointerDown(pointer);
            sniper.OnPointerUp(pointer);
            for (int i = 0; i < 4; i++)
                Assert.AreEqual(starts[i], group.Find($"aimLine{i + 1}").localPosition);
        }
        Assert.AreEqual(3, aimSprites.Count);
    }

    [UnityTest]
    public IEnumerator AimBodyFollowsMainLinesAtEveryLevel()
    {
        VillageManagement.Instance.SetVillageProgress(3, 0);
        VillageManagement.Instance.SetCurrentOxygen(100);
        StartCycle();
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.4f);
        var aim = Object.FindFirstObjectByType<SniperAim>();
        var settings = new SerializedObject(aim);
        var sample = typeof(SniperAim).GetMethod("SampleLines", Private);
        for (int level = 1; level <= 3; level++)
        {
            if (sniper.SelectedLevel != level) Choice(level).onClick.Invoke();
            var group = aim.transform.Find($"sniper{level}");
            var body = group.Find("aimBody");
            var scale = body.localScale;
            var line = group.Find("aimLine1");
            float distance = Vector3.Distance(line.Find("start").localPosition, line.Find("end").localPosition);
            float outward = distance / settings.FindProperty("startSpeed").floatValue;
            float inward = distance / settings.FindProperty("endSpeed").floatValue;

            // Sample the turnaround exactly, even when it falls between frames.
            void CheckScale(float elapsed, float factor)
            {
                sample.Invoke(aim, new object[] { elapsed });
                Assert.That(Vector3.Distance(scale * factor, body.localScale), Is.LessThan(0.0001f), group.name);
            }
            CheckScale(outward * 0.5f, 1.025f);
            CheckScale(outward, 1.05f);
            CheckScale(outward + inward * 0.5f, 1.025f);
            CheckScale(outward + inward, 1f);
        }
    }

    [UnityTest]
    public IEnumerator BulletPlaysDestroyFramesAtDoubleScaleAfterShrinkingToThirtyPercentOnHit()
    {
        StartCycle(bossPercent: 100);
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.4f);
        var boss = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None), c => c.IsMutant);
        var aim = Object.FindFirstObjectByType<SniperAim>();
        var bullet = aim.transform.Find("sniper1/Bullet Pos").GetComponent<SpriteRenderer>();
        var original = bullet.sprite;
        var scale = bullet.transform.localScale;
        var settings = new SerializedObject(aim);
        var frames = settings.FindProperty("sniperBulletDestroySprites");
        var expected = new List<Sprite>();
        for (int i = 0; i < frames.arraySize; i++)
            if (frames.GetArrayElementAtIndex(i).objectReferenceValue is Sprite sprite) expected.Add(sprite);
        Assert.IsNotEmpty(expected);
        float impactTime = 0.7f / settings.FindProperty("bulletShrinkSpeed").floatValue;
        var fire = typeof(Sniper).GetMethod("TryFire", Private);

        // The grounded collider alone is a miss, even with a revealed boss.
        fire.Invoke(sniper, new object[] { new[] { boss.GetComponent<Collider2D>() } });
        yield return WaitForGameSeconds(0.2f);
        Assert.IsFalse(bullet.enabled);
        Assert.AreSame(original, bullet.sprite);

        float start = Time.time;
        fire.Invoke(sniper, new object[] { new[] { Hitbox(boss) } });
        Assert.AreEqual(1, trigger.MutantsRemaining, "The first hit must not kill the boss.");
        Assert.AreEqual(scale, bullet.transform.localScale);
        var shown = new List<Sprite>();
        while (bullet.enabled && Time.time - start < 2f)
        {
            if (bullet.sprite != original)
            {
                Assert.GreaterOrEqual(Time.time - start, impactTime - 0.001f);
                Assert.AreEqual(scale * 2f, bullet.transform.localScale);
                if (shown.Count == 0 || shown[shown.Count - 1] != bullet.sprite) shown.Add(bullet.sprite);
            }
            yield return null;
        }
        CollectionAssert.AreEqual(expected, shown);
        Assert.IsFalse(bullet.enabled);
        Assert.AreSame(original, bullet.sprite);
        Assert.AreEqual(scale, bullet.transform.localScale);
    }

    [UnityTest]
    public IEnumerator BulletSkipsEmptyFramesAndFallsBackToShrinkingWithoutSprites()
    {
        StartCycle(10f);
        icon.onClick.Invoke();
        var aim = Object.FindFirstObjectByType<SniperAim>();
        var bullet = aim.transform.Find("sniper1/Bullet Pos").GetComponent<SpriteRenderer>();
        var original = bullet.sprite;
        var settings = new SerializedObject(aim);
        var frames = settings.FindProperty("sniperBulletDestroySprites");
        frames.arraySize = 2;
        frames.GetArrayElementAtIndex(0).objectReferenceValue = null;
        var frame = frames.GetArrayElementAtIndex(1).objectReferenceValue;
        settings.FindProperty("sniperBulletDestroyFrameSeconds").floatValue = 0.1f;
        settings.ApplyModifiedPropertiesWithoutUndo();
        var customer = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Village/Customer0001_0.prefab"));
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        var hits = new object[] { new[] { customer.GetComponent<Collider2D>() } };
        fire.Invoke(sniper, hits);
        yield return WaitForGameSeconds(0.15f);
        Assert.IsTrue(bullet.enabled);
        Assert.AreSame(frame, bullet.sprite);
        yield return WaitForGameSeconds(0.1f);
        Assert.IsFalse(bullet.enabled);

        frames.ClearArray();
        settings.ApplyModifiedPropertiesWithoutUndo();
        fire.Invoke(sniper, hits);
        Assert.IsTrue(bullet.enabled);
        Assert.AreSame(original, bullet.sprite);
        yield return WaitForGameSeconds(0.2f);
        Assert.IsFalse(bullet.enabled);
    }

    [UnityTest]
    public IEnumerator BurstLeavesEarlierImpactsAtTheirHitPositionAndResetsOnLevelChange()
    {
        VillageManagement.Instance.SetVillageProgress(3, 0);
        VillageManagement.Instance.SetCurrentOxygen(100);
        StartCycle(10f);
        icon.onClick.Invoke();
        Choice(3).onClick.Invoke();
        var pointer = new PointerEventData(EventSystem.current) { position = Camera.main.pixelRect.center };
        sniper.OnPointerDown(pointer);
        var aim = Object.FindFirstObjectByType<SniperAim>();
        var group = aim.transform.Find("sniper3");
        var bullet = group.Find("Bullet Pos").GetComponent<SpriteRenderer>();
        var original = bullet.sprite;
        var scale = bullet.transform.localScale;
        Vector3 point = bullet.transform.position;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Village/Villan.prefab").GetComponent<Villan>();
        Villan.Spawn(prefab, null, 1).transform.position = point;
        sniper.OnPointerUp(pointer);
        yield return WaitForGameSeconds(0.18f);
        Assert.IsTrue(bullet.enabled);
        Assert.AreNotSame(original, bullet.sprite);
        Assert.IsTrue(System.Array.Exists(group.GetComponentsInChildren<SpriteRenderer>(),
            r => r != bullet && r.enabled && r.sprite == original), "The next bullet must be visible during the first impact.");

        pointer.position += Vector2.right * 100f;
        sniper.OnPointerDown(pointer);
        yield return null;
        Assert.Less(Vector3.Distance(point, bullet.transform.position), 0.001f);
        Choice(1).onClick.Invoke();
        Assert.IsFalse(bullet.enabled);
        Assert.AreSame(original, bullet.sprite);
        Assert.AreEqual(scale, bullet.transform.localScale);
    }

    [UnityTest]
    public IEnumerator VillanHitsRefreshRedTintWithoutStackingOrChangingAlpha()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Village/Villan.prefab").GetComponent<Villan>();
        var target = Villan.Spawn(prefab, null, 1);
        var view = target.GetComponent<SpriteRenderer>();
        var original = new Color(0.5f, 1f, 0.5f, 0.75f);
        var tinted = Color.Lerp(original, new Color(1f, 0f, 0f, original.a), 0.8f);
        view.color = original;
        Assert.IsTrue(target.TakeDamage(1));
        Assert.AreEqual(tinted, view.color);
        yield return WaitForGameSeconds(0.06f);
        Assert.IsTrue(target.TakeDamage(1));
        yield return WaitForGameSeconds(0.07f);
        Assert.AreEqual(tinted, view.color);
        yield return WaitForGameSeconds(0.05f);
        Assert.AreEqual(original, view.color);

        Assert.IsTrue(target.TakeDamage(1));
        target.gameObject.SetActive(false);
        Assert.AreEqual(original, view.color);
    }

    [UnityTest]
    public IEnumerator EnergyUsesLevelTotalIndependentlyOfCustomerCapacity()
    {
        var management = Object.FindFirstObjectByType<CustomerBloodManagement>();
        int capacity = management.GetMaxActiveCustomerCount();
        for (int i = 1; i <= VillageManagement.MaxVillageLevel; i++)
            Assert.IsNotNull(management.GetEnergyLevel(i).PickPrefab(), $"Energy prefab for level {i}");

        int Count() => Object.FindObjectsByType<VillageEnergy>(FindObjectsSortMode.None).Length;
        management.GetEnergyLevel(2).totalCount = 3;
        management.GetEnergyLevel(3).totalCount = 1;
        management.GetEnergyLevel(4).totalCount = 0;
        VillageManagement.Instance.SetVillageProgress(2, 0);
        yield return WaitForGameSeconds(1.1f);
        Assert.AreEqual(3, Count());
        VillageManagement.Instance.SetVillageProgress(3, 0);
        yield return WaitForGameSeconds(1.1f);
        Assert.AreEqual(1, Count());
        VillageManagement.Instance.SetVillageProgress(4, 0);
        yield return WaitForGameSeconds(1.1f);
        Assert.AreEqual(0, Count());
        Assert.AreEqual(capacity, EntranceManagement.Instance.BloodCapacity);
        Assert.AreEqual(0, VillageManagement.Instance.CurrentEnergy);
    }

    [UnityTest]
    public IEnumerator EnergyRollsAlongWayAndReturnsWithoutReward()
    {
        var target = Object.FindFirstObjectByType<VillageEnergy>();
        Assert.IsNotNull(target);
        Assert.IsNull(target.GetComponent<CustomerBlood>());
        Transform child = target.transform.Find("energy child");
        Assert.IsNotNull(child);
        Vector3 offset = child.localPosition;
        Quaternion orientation = target.transform.rotation;
        typeof(VillageEnergy).GetField("moveSpeed", Private).SetValue(target, 3f);
        var origin = (Entrance)typeof(VillageEnergy).GetField("entrance", Private).GetValue(target);
        Vector3 start = target.transform.position;
        Assert.Less(Vector2.Distance(start, origin.SpawnWorldPosition), 0.2f);
        float angle = child.localEulerAngles.z;
        bool rolled = false;
        for (int i = 0; i < 300; i++)
        {
            yield return null;
            float dx = target.transform.position.x - start.x;
            Assert.AreEqual(orientation, target.transform.rotation);
            Assert.AreEqual(offset, child.localPosition);
            float rotation = Mathf.DeltaAngle(angle, child.localEulerAngles.z);
            if (Mathf.Abs(dx) > 0.0001f)
            {
                Assert.Less(rotation * dx, 0f);
                rolled = true;
                break;
            }
            start = target.transform.position;
            angle = child.localEulerAngles.z;
        }
        Assert.IsTrue(rolled);
        typeof(VillageEnergy).GetField("returnAt", Private).SetValue(target, Time.time);
        typeof(VillageEnergy).GetField("moveSpeed", Private).SetValue(target, 100f);
        Vector3 last = target.transform.position;
        for (int i = 0; i < 120 && target != null; i++)
        {
            last = target.transform.position;
            yield return null;
        }
        Assert.IsTrue(target == null);
        Assert.LessOrEqual(Vector2.Distance(last, origin.DespawnWorldPosition), 100f / 60f + 0.01f);
        yield return WaitForGameSeconds(1.1f);
        Assert.IsNotNull(Object.FindFirstObjectByType<VillageEnergy>());
        Assert.AreEqual(0, VillageManagement.Instance.CurrentEnergy);
    }

    [UnityTest]
    public IEnumerator EnergyCountsEachBulletOnceAndRewardsOnlyTheKillingShot()
    {
        var target = Object.FindFirstObjectByType<VillageEnergy>();
        Assert.IsNotNull(target);
        var settings = new SerializedObject(target);
        settings.FindProperty("hitCount").intValue = 3;
        settings.FindProperty("energyAmount").intValue = 7;
        settings.FindProperty("rotationSpeed").floatValue = 0f;
        settings.ApplyModifiedPropertiesWithoutUndo();
        Transform child = target.transform.Find("energy child");
        var collider = child.GetComponent<Collider2D>();
        var sprite = child.GetComponent<SpriteRenderer>();
        var original = new Color(0.6f, 0.8f, 0.7f, 0.45f);
        var flash = Color.Lerp(original, new Color(1f, 0f, 0f, original.a), 0.8f);
        sprite.color = original;
        Vector3 scale = target.transform.localScale;
        Vector3 childScale = child.localScale;
        Quaternion orientation = target.transform.rotation;
        var otherCollider = target.gameObject.AddComponent<BoxCollider2D>();
        otherCollider.isTrigger = true;
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        fire.Invoke(sniper, new object[] { new Collider2D[] { otherCollider } });
        Assert.AreEqual(original, sprite.color, "Only the energy child's collider should receive hits.");
        icon.onClick.Invoke();
        var pointer = new PointerEventData(EventSystem.current) { position = Camera.main.pixelRect.center };
        var aim = Object.FindFirstObjectByType<SniperAim>();
        var area = (Collider2D)new SerializedObject(aim).FindProperty("shotArea").objectReferenceValue;
        void Shoot()
        {
            sniper.OnPointerDown(pointer);
            Physics2D.SyncTransforms();
            target.transform.position += area.bounds.center - collider.bounds.center;
            sniper.OnPointerUp(pointer);
        }

        Shoot();
        Assert.AreEqual(0, VillageManagement.Instance.CurrentEnergy);
        Assert.IsNull(GameObject.Find("Energy Reward"));
        Assert.IsTrue(collider.enabled);
        Assert.AreEqual(flash, sprite.color);
        float angle = child.localEulerAngles.z;
        yield return null;
        Assert.AreNotEqual(angle, child.localEulerAngles.z);
        Assert.AreEqual(orientation, target.transform.rotation);
        yield return WaitForGameSeconds(0.04f);
        Shoot();
        Assert.AreEqual(flash, sprite.color);
        yield return WaitForGameSeconds(0.06f);
        Assert.AreEqual(flash, sprite.color);
        yield return WaitForGameSeconds(0.07f);
        Assert.AreEqual(original, sprite.color);
        Shoot();
        Assert.IsFalse(collider.enabled);
        Assert.AreEqual(flash, sprite.color);
        Assert.AreEqual(scale, target.transform.localScale);
        Assert.AreEqual(childScale * 0.5f, child.localScale);
        Assert.AreEqual(7, VillageManagement.Instance.CurrentEnergy);
        Assert.AreEqual("+7", GameObject.Find("Energy Reward").GetComponent<TMPro.TextMeshPro>().text);
        Shoot();
        Assert.AreEqual(7, VillageManagement.Instance.CurrentEnergy);
        yield return WaitForGameSeconds(0.13f);
        Assert.AreEqual(original, sprite.color);
        Assert.IsTrue(child.GetComponent<Animator>().GetCurrentAnimatorStateInfo(0).IsName("energyDestroy"));
        yield return WaitForGameSeconds(1.1f);
        Assert.IsTrue(target == null);
        Assert.IsNotNull(Object.FindFirstObjectByType<VillageEnergy>());
    }

    [UnityTest]
    public IEnumerator EnergyRewardRisesAndFadesFromPointNumForHalfASecond()
    {
        var village = VillageManagement.Instance;
        village.SetCurrentEnergy(village.EnergyCapacity - 2);
        var target = Object.FindFirstObjectByType<VillageEnergy>();
        var child = target.transform.Find("energy child");
        var pointNum = target.transform.Find("point num");
        Assert.IsNotNull(pointNum);
        Vector3 rewardPosition = pointNum.position;
        Color color = new Color(0.25f, 0.75f, 1f, 0.5f);
        var settings = new SerializedObject(target);
        settings.FindProperty("hitCount").intValue = 1;
        settings.FindProperty("energyAmount").intValue = 7;
        settings.FindProperty("rewardTextColor").colorValue = color;
        settings.FindProperty("rewardTextSize").floatValue = 6f;
        settings.ApplyModifiedPropertiesWithoutUndo();

        var hits = new[] { child.GetComponent<Collider2D>() };
        typeof(Sniper).GetMethod("TryFire", Private).Invoke(sniper, new object[] { hits });
        var label = GameObject.Find("Energy Reward").GetComponent<TMPro.TextMeshPro>();
        Assert.AreEqual("+2", label.text);
        Assert.AreEqual(color, label.color);
        Assert.AreEqual(6f, label.fontSize);
        Assert.AreEqual(rewardPosition, label.transform.position);
        Assert.AreEqual(-30f, Mathf.DeltaAngle(0f, label.transform.eulerAngles.z), 0.01f);
        yield return WaitForGameSeconds(0.25f);
        Vector3 halfway = label.transform.position;
        float halfwayAlpha = label.alpha;
        Assert.AreEqual(rewardPosition.x, halfway.x, 0.001f);
        Assert.AreEqual(rewardPosition.z, halfway.z, 0.001f);
        Assert.Greater(halfway.y, rewardPosition.y);
        Assert.AreEqual(color.a * 0.5f, halfwayAlpha, 0.04f);
        yield return WaitForGameSeconds(0.18f);
        Assert.IsTrue(target == null);
        Assert.IsTrue(label != null);
        Assert.Greater(label.transform.position.y, halfway.y);
        Assert.Less(label.alpha, halfwayAlpha);
        yield return WaitForGameSeconds(0.12f);
        Assert.IsTrue(label == null);
    }

    [UnityTest]
    public IEnumerator EachSniperBulletDamagesEachVillanInRangeOnceBetweenMutantWaves()
    {
        VillageManagement.Instance.SetVillageProgress(3, 0);
        VillageManagement.Instance.SetCurrentOxygen(100);
        StartCycle(10f);
        icon.onClick.Invoke();
        var pointer = new PointerEventData(EventSystem.current) { position = Camera.main.pixelRect.center };
        sniper.OnPointerDown(pointer);
        var aim = Object.FindFirstObjectByType<SniperAim>();
        var area = (Collider2D)new SerializedObject(aim).FindProperty("shotArea").objectReferenceValue;
        Physics2D.SyncTransforms();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Village/Villan.prefab").GetComponent<Villan>();
        var otherPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Village/villan1.prefab").GetComponent<Villan>();
        // Keep the burst test independent of prefab balance changes.
        Villan SpawnTarget(Villan template, int sniperHits)
        {
            var target = Villan.Spawn(template, null, 1);
            var settings = new SerializedObject(target);
            settings.FindProperty("hitCount").intValue = 2;
            settings.FindProperty("sniperHitCount").intValue = sniperHits;
            settings.ApplyModifiedPropertiesWithoutUndo();
            target.Initialize(null, 1);
            return target;
        }
        var first = SpawnTarget(prefab, 7);
        var second = SpawnTarget(otherPrefab, 10);
        var missed = SpawnTarget(prefab, 7);
        first.transform.position = second.transform.position = area.bounds.center;
        missed.transform.position = area.bounds.center + Vector3.right * 10f;
        first.gameObject.AddComponent<BoxCollider2D>().isTrigger = true;

        int Remaining(Villan target) => (int)typeof(Villan).GetField("currentSniperHitCount", Private).GetValue(target);
        var firstView = first.GetComponent<SpriteRenderer>();
        var originalColor = firstView.color;
        long score = VillageManagement.Instance.VillageScore;
        sniper.OnPointerUp(pointer);
        Assert.AreEqual(Color.Lerp(originalColor, Color.red, 0.8f), firstView.color);
        Assert.AreEqual(6, Remaining(first), "Two colliders must count as a single sniper hit.");
        Assert.AreEqual(9, Remaining(second));
        Assert.AreEqual(7, Remaining(missed));
        Assert.IsTrue(first.TakeDamage(1));
        Assert.AreEqual(6, Remaining(first), "Regular damage must leave sniper hits unchanged.");

        Choice(3).onClick.Invoke();
        sniper.OnPointerDown(pointer);
        sniper.OnPointerUp(pointer);
        yield return WaitForGameSeconds(0.7f);
        Assert.AreEqual(1, Remaining(first));
        Assert.AreEqual(4, Remaining(second));
        Assert.AreEqual(7, Remaining(missed));
        Assert.AreEqual(1, typeof(Villan).GetField("currentHitCount", Private).GetValue(first));

        Choice(1).onClick.Invoke();
        sniper.OnPointerDown(pointer);
        sniper.OnPointerUp(pointer);
        Assert.AreEqual(0, Remaining(first));
        yield return WaitForGameSeconds(0.4f);
        Assert.IsFalse(first.gameObject.activeSelf);
        Assert.AreEqual(3, Remaining(second));
        Assert.AreEqual(score, VillageManagement.Instance.VillageScore);
        Assert.AreSame(first, Villan.Spawn(prefab, null, 1));
        Assert.AreEqual(7, Remaining(first));
        Assert.AreEqual(2, typeof(Villan).GetField("currentHitCount", Private).GetValue(first));
        Assert.AreEqual(originalColor, firstView.color);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator ShotSurprisesOnlyCustomersInsideTheShotAreaEvenBeforeAWave()
    {
        StartCycle(10f);
        icon.onClick.Invoke();
        var pointer = new PointerEventData(EventSystem.current) { position = Camera.main.pixelRect.center };
        sniper.OnPointerDown(pointer);
        var aim = Object.FindFirstObjectByType<SniperAim>();
        var area = (Collider2D)new SerializedObject(aim).FindProperty("shotArea").objectReferenceValue;
        Physics2D.SyncTransforms();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Village/Customer0001_0.prefab")
            .GetComponent<CustomerBlood>();
        var customer = Object.Instantiate(prefab, area.bounds.center, Quaternion.identity);
        var missed = Object.Instantiate(prefab, area.bounds.center + Vector3.right * 10f, Quaternion.identity);
        var renderer = customer.GetComponent<SpriteRenderer>();
        var original = renderer.sprite;
        var surprise = new SerializedObject(customer).FindProperty("surpriseSprite").objectReferenceValue;
        var missedRenderer = missed.GetComponent<SpriteRenderer>();
        long score = VillageManagement.Instance.VillageScore;
        Assert.IsFalse(sniper.CanSnipe);
        Assert.IsNotNull(surprise);
        Assert.AreNotSame(original, surprise);
        sniper.OnPointerUp(pointer);
        Assert.AreSame(surprise, renderer.sprite);
        Assert.AreSame(original, missedRenderer.sprite);
        Assert.AreEqual(score, VillageManagement.Instance.VillageScore);
        yield return WaitForGameSeconds(0.2f);
        Assert.AreSame(original, renderer.sprite);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator FixedAimSurprisesEachCustomerOnceUntilTheNextAimPosition()
    {
        VillageManagement.Instance.SetVillageProgress(3, 0);
        VillageManagement.Instance.SetCurrentOxygen(100);
        StartCycle(10f);
        icon.onClick.Invoke();
        Choice(3).onClick.Invoke();
        Assert.AreEqual(3, sniper.SelectedLevel);
        var camera = Camera.main;
        var pointer = new PointerEventData(EventSystem.current) { position = camera.pixelRect.center };
        sniper.OnPointerDown(pointer);
        var aim = Object.FindFirstObjectByType<SniperAim>();
        var area = (Collider2D)new SerializedObject(aim).FindProperty("shotArea").objectReferenceValue;
        Physics2D.SyncTransforms();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Village/Customer0001_0.prefab")
            .GetComponent<CustomerBlood>();
        CustomerBlood Spawn()
        {
            var customer = Object.Instantiate(prefab, area.bounds.center, Quaternion.identity);
            customer.GetComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
            return customer;
        }
        var first = Spawn();
        var renderer = first.GetComponent<SpriteRenderer>();
        var original = renderer.sprite;
        var surprise = new SerializedObject(first).FindProperty("surpriseSprite").objectReferenceValue;
        Assert.IsNotNull(surprise);
        sniper.OnPointerUp(pointer);
        Assert.AreSame(surprise, renderer.sprite);
        var lateRenderer = Spawn().GetComponent<SpriteRenderer>();
        yield return WaitForGameSeconds(0.2f);
        Assert.AreSame(original, renderer.sprite, "The second bullet must not extend the pause.");
        Assert.AreSame(surprise, lateRenderer.sprite);
        yield return WaitForGameSeconds(0.5f);
        Assert.AreSame(original, renderer.sprite);
        Assert.AreSame(original, lateRenderer.sprite);

        void Tap()
        {
            sniper.OnPointerDown(pointer);
            sniper.OnPointerUp(pointer);
        }
        Tap();
        Assert.AreSame(original, renderer.sprite, "Another burst at the same position must stay suppressed.");
        first.gameObject.SetActive(false);
        first.gameObject.SetActive(true);
        Tap();
        Assert.AreSame(surprise, renderer.sprite, "Reusing a pooled customer must clear its previous hit.");
        Assert.AreSame(original, lateRenderer.sprite);

        pointer.position += (Vector2)camera.WorldToScreenPoint(Vector3.right * 0.1f)
            - (Vector2)camera.WorldToScreenPoint(Vector3.zero);
        Tap();
        Assert.AreSame(surprise, lateRenderer.sprite, "Moving the aim must immediately allow another reaction.");
        icon.onClick.Invoke();
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.2f);
        Assert.AreSame(original, lateRenderer.sprite);
        Tap();
        Assert.AreSame(surprise, lateRenderer.sprite, "Reopening the sniper must allow a new reaction.");
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator SingleShotAndBurstShakeTheCameraBeforeAnyMutantSpawns()
    {
        VillageManagement.Instance.SetVillageProgress(3, 0);
        VillageManagement.Instance.SetCurrentOxygen(100);
        StartCycle(10f);
        icon.onClick.Invoke();
        yield return null;
        var camera = Camera.main;
        var pointer = new PointerEventData(EventSystem.current) { position = camera.pixelRect.center };
        float center = camera.transform.position.x;
        long score = VillageManagement.Instance.VillageScore;

        foreach (int level in new[] { 1, 3 })
        {
            if (level != sniper.SelectedLevel) Choice(level).onClick.Invoke();
            Assert.AreEqual(0, EntranceManagement.Instance.ActiveMutantCount);
            sniper.OnPointerDown(pointer);
            sniper.OnPointerUp(pointer);
            yield return WaitForGameSeconds(0.05f);
            Assert.Greater(Mathf.Abs(camera.transform.position.x - center), 0.001f);
            if (level == 3)
            {
                // The first shake has expired. A follow-up shot must have restarted it.
                yield return WaitForGameSeconds(0.15f);
                Assert.Greater(Mathf.Abs(camera.transform.position.x - center), 0.001f);
            }
            yield return WaitForGameSeconds(0.7f);
            Assert.That(camera.transform.position.x, Is.EqualTo(center).Within(0.001f));
            Assert.AreEqual(0, trigger.MutantsRemaining);
            Assert.AreEqual(score, VillageManagement.Instance.VillageScore);
        }
    }

    [UnityTest]
    public IEnumerator AimSwaysRotatesAndRestartsVisualsOnEachShot()
    {
        StartCycle();
        icon.onClick.Invoke();
        var effects = Object.FindFirstObjectByType<SniperAim>();
        var aim = effects.transform;
        var settings = new SerializedObject(effects);
        float turnInterval = settings.FindProperty("rotationInterval").floatValue;
        float turnSpeed = settings.FindProperty("rotationSpeed").floatValue;
        Assert.Greater(turnSpeed, 0f);
        float turnDuration = 180f / turnSpeed;
        var rest = aim.localPosition;
        var line = aim.Find("sniper1/aimLine1");
        var start = line.localPosition;
        var body = aim.Find("sniper1/aimBody");
        var bodyScale = body.localScale;
        var bullet = aim.Find("sniper1/Bullet Pos").GetComponent<SpriteRenderer>();
        var scale = bullet.transform.localScale;
        Assert.IsNotNull(line.GetComponent<SpriteRenderer>().sprite);
        Assert.IsNotNull(bullet.sprite);
        Assert.IsFalse(bullet.enabled);
        yield return WaitForGameSeconds(0.4f);
        Assert.Greater(aim.localPosition.y, rest.y);
        var pointer = new PointerEventData(EventSystem.current) { position = new Vector2(-500f, -500f) };
        sniper.OnPointerDown(pointer);
        sniper.OnDrag(pointer);
        yield return WaitForGameSeconds(turnInterval + turnDuration + 0.1f);
        Assert.AreEqual(rest, aim.localPosition);
        float angle = Quaternion.Angle(Quaternion.identity, aim.localRotation);
        Assert.That(angle, Is.EqualTo(90f).Within(0.01f).Or.EqualTo(180f).Within(0.01f));

        var camera = Camera.main.transform;
        Vector3 center = camera.position;
        sniper.OnPointerUp(pointer);
        Assert.AreEqual(start, line.localPosition);
        Assert.IsTrue(bullet.enabled);
        Assert.AreEqual(scale, bullet.transform.localScale);
        yield return WaitForGameSeconds(0.05f);
        Assert.Greater(line.localPosition.y, start.y);
        Assert.Greater(body.localScale.x, bodyScale.x);
        Assert.Less(bullet.transform.localScale.x, scale.x);
        Assert.That(Mathf.Abs(camera.position.x - center.x), Is.InRange(0.001f, 0.0651f));
        sniper.OnPointerDown(pointer);
        sniper.OnPointerUp(pointer);
        Assert.AreEqual(start, line.localPosition);
        Assert.AreEqual(bodyScale, body.localScale);
        Assert.AreEqual(scale, bullet.transform.localScale);
        yield return WaitForGameSeconds(0.25f);
        Assert.AreEqual(start, line.localPosition);
        Assert.AreEqual(bodyScale, body.localScale);
        Assert.IsFalse(bullet.enabled);
        Assert.That(camera.position.x, Is.EqualTo(center.x).Within(0.001f));
    }

    [UnityTest]
    public IEnumerator RepeatedMissesAllowAnImmediateHitWithoutWaiting()
    {
        StartCycle();
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.4f);
        var pointer = new PointerEventData(EventSystem.current)
        {
            button = PointerEventData.InputButton.Left,
            position = new Vector2(-500f, -500f)
        };

        for (int i = 0; i < 20; i++)
        {
            Assert.IsTrue(sniper.CanSnipe);
            sniper.OnPointerDown(pointer);
            sniper.OnPointerUp(pointer);
        }

        Assert.AreEqual(1, trigger.MutantsRemaining);
        var mutant = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant);
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        fire.Invoke(sniper, new object[] { new[] { Hitbox(mutant) } });
        Assert.AreEqual(0, trigger.MutantsRemaining);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator TimeoutStopsRespawnsAndWaitsForTheLastDepartureBeforeChoosingAnotherCycle()
    {
        StartCycle(0.1f, 10, timeLimit: 2.8f);
        var settings = new SerializedObject(trigger);
        var cycles = LevelCycles(settings, VillageManagement.Instance.VillageLevel);
        cycles.arraySize = 2;
        var second = cycles.GetArrayElementAtIndex(1);
        second.FindPropertyRelative("intervalSeconds").floatValue = 0.5f;
        second.FindPropertyRelative("bossPercent").intValue = 100;
        settings.ApplyModifiedPropertiesWithoutUndo();
        var entrance = EntranceManagement.Instance;
        yield return WaitForGameSeconds(2.3f);
        var pair = System.Array.FindAll(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant);
        Assert.AreEqual(2, pair.Length);
        long before = VillageManagement.Instance.VillageScore;
        yield return WaitForGameSeconds(0.8f);
        Assert.AreEqual(2, trigger.MutantsRemaining);
        Assert.IsTrue(pair[0].isActiveAndEnabled);
        Assert.IsTrue(pair[1].isActiveAndEnabled);
        entrance.RecycleCustomer(pair[0]);
        yield return WaitForGameSeconds(0.7f);
        Assert.IsFalse(pair[0].gameObject.activeSelf);
        Assert.IsTrue(pair[1].isActiveAndEnabled);
        Assert.AreEqual(1, entrance.ActiveMutantCount);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        Assert.AreEqual(1f / trigger.TotalBloodCount, trigger.Contamination);
        Assert.IsTrue(sniper.CanSnipe);
        entrance.RecycleCustomer(pair[1]);
        yield return WaitForGameSeconds(0.2f);
        Assert.AreEqual(0, trigger.MutantsRemaining);
        Assert.AreEqual(0, entrance.ActiveMutantCount);
        Assert.AreEqual(0f, trigger.Contamination);
        Assert.IsFalse(sniper.CanSnipe);
        Assert.AreEqual(before, VillageManagement.Instance.VillageScore);
        Assert.IsEmpty(AllClearBanners());
        yield return WaitForGameSeconds(0.4f);
        Assert.AreEqual(1, entrance.ActiveMutantCount);
        var boss = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant);
        Assert.AreSame(settings.FindProperty("mutantBossPrefab").objectReferenceValue, boss.SourcePrefab);
    }

    [UnityTest]
    public IEnumerator TimeoutDuringRiseStillRevealsSurvivingBossAndAllowsSniperKills()
    {
        typeof(MutantTrigger).GetField("spriteChangeSeconds", Private).SetValue(trigger, new Vector2(0.6f, 0.6f));
        var gauge = trigger.transform.Find("Time Gauge").GetComponent<RectTransform>();
        StartCycle(0.5f, 10, 100, timeLimit: 0.3f, eliminationTime: 1f);
        long before = VillageManagement.Instance.VillageScore;
        yield return WaitForGameSeconds(0.95f);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        Assert.That(gauge.localScale.x, Is.EqualTo(0.55f).Within(0.05f));
        Assert.IsFalse(sniper.CanSnipe);
        var boss = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant);
        yield return WaitForGameSeconds(1.8f);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        Assert.AreEqual(0f, gauge.localScale.x);
        Assert.IsTrue(sniper.CanSnipe);
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        for (int i = 0; i < 4; i++)
        {
            Assert.AreEqual(before, VillageManagement.Instance.VillageScore);
            fire.Invoke(sniper, new object[] { new[] { Hitbox(boss) } });
        }
        Assert.AreEqual(0, trigger.MutantsRemaining);
        Assert.AreEqual(0, EntranceManagement.Instance.ActiveMutantCount);
        Assert.AreEqual(before + PrefabKillScore(boss), VillageManagement.Instance.VillageScore);
        yield return WaitForGameSeconds(0.65f);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        Assert.That(gauge.localScale.x, Is.InRange(0.8f, 1f));
    }

    [UnityTest]
    public IEnumerator EveryKillInALargeWaveAwardsAndDisplaysItsPrefabScoreAfterTimeout()
    {
        var management = Object.FindFirstObjectByType<CustomerBloodManagement>();
        management.GetAvailableEntries()[0].count += 20 - management.GetMaxActiveCustomerCount();
        StartCycle(0.1f, 60, bossPercent: 50, eliminationTime: 1f);
        yield return WaitForGameSeconds(2.5f);
        Assert.AreEqual(0f, trigger.transform.Find("Time Gauge").localScale.x);
        Assert.AreEqual(12, trigger.MutantsRemaining);

        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        var village = VillageManagement.Instance;
        long expected = village.VillageScore;
        var expectedLabels = new List<string>();
        foreach (var mutant in Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None))
        {
            if (!mutant.IsMutant) continue;
            int reward = PrefabKillScore(mutant);
            Assert.Greater(reward, 0);
            var shot = new object[] { new[] { Hitbox(mutant) } };
            int hits = new SerializedObject(mutant).FindProperty("mutantHitsToKill").intValue;
            for (int i = 0; i < hits; i++) fire.Invoke(sniper, shot);
            expected += reward;
            expectedLabels.Add($"+{reward}");
            Assert.AreEqual(expected, village.VillageScore, $"Kill {expectedLabels.Count}");
        }
        Assert.AreEqual(12, expectedLabels.Count);
        Assert.AreEqual(0, trigger.MutantsRemaining);
        Assert.IsEmpty(AllClearBanners());
        var scores = System.Array.FindAll(Object.FindObjectsByType<TMPro.TextMeshPro>(FindObjectsSortMode.None),
            label => label.name == "Village Score");
        CollectionAssert.AreEquivalent(expectedLabels, System.Array.ConvertAll(scores, score => score.text));
    }

    [UnityTest]
    public IEnumerator DeparturesKeepTheSameWaveAndLateClearOnlyAwardsBaseScore()
    {
        StartCycle(0.3f, 10, eliminationTime: 4f);
        var settings = new SerializedObject(trigger);
        var cycles = LevelCycles(settings, VillageManagement.Instance.VillageLevel);
        cycles.arraySize = 2;
        var second = cycles.GetArrayElementAtIndex(1);
        second.FindPropertyRelative("intervalSeconds").floatValue = 0.6f;
        second.FindPropertyRelative("mutantPercent").intValue = 20;
        settings.ApplyModifiedPropertiesWithoutUndo();

        yield return WaitForGameSeconds(2.5f);
        var entrance = EntranceManagement.Instance;
        Assert.AreEqual(2, entrance.ActiveMutantCount);
        var pair = System.Array.FindAll(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant);
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        long before = VillageManagement.Instance.VillageScore;
        int firstScore = PrefabKillScore(pair[0]);
        icon.onClick.Invoke();
        fire.Invoke(sniper, new object[] { new[] { Hitbox(pair[0]) } });
        icon.onClick.Invoke();
        Assert.AreEqual(before + firstScore, VillageManagement.Instance.VillageScore);

        var survivor = pair[1];
        Vector3 exit = survivor.transform.position;
        entrance.RecycleCustomer(survivor);
        yield return null;
        Assert.AreEqual(1, entrance.ActiveMutantCount);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        var returned = System.Array.Find(Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None),
            customer => customer.IsMutant && Hitbox(customer).enabled);
        Assert.IsNotNull(returned);
        Assert.Greater(Vector2.Distance(returned.transform.position, exit), 0.5f);
        Assert.IsTrue(sniper.CanSnipe);
        yield return WaitForGameSeconds(3f);
        Assert.AreEqual(1, entrance.ActiveMutantCount);
        Assert.AreEqual(before + firstScore, VillageManagement.Instance.VillageScore);

        icon.onClick.Invoke();
        fire.Invoke(sniper, new object[] { new[] { Hitbox(returned) } });
        Assert.AreEqual(before + firstScore + PrefabKillScore(returned), VillageManagement.Instance.VillageScore);
        Assert.AreEqual(0, trigger.MutantsRemaining);
        Assert.IsEmpty(AllClearBanners());
        yield return WaitForGameSeconds(0.45f);
        Assert.AreEqual(0, entrance.ActiveMutantCount);
        yield return WaitForGameSeconds(0.25f);
        Assert.AreEqual(1, entrance.ActiveMutantCount);
        yield return WaitForGameSeconds(2f);
        Assert.AreEqual(3, entrance.ActiveMutantCount);
        icon.onClick.Invoke();
    }
}
#endif
