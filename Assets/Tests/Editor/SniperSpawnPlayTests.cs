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

    private void StartCycle(float interval = 0.3f, int percent = 10)
    {
        trigger.enabled = false;
        var settings = new SerializedObject(trigger);
        var cycles = settings.FindProperty("contaminationCycles");
        cycles.arraySize = 1;
        var cycle = cycles.GetArrayElementAtIndex(0);
        cycle.FindPropertyRelative("intervalSeconds").floatValue = interval;
        cycle.FindPropertyRelative("mutantPercent").intValue = percent;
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
        Assert.IsNull(typeof(Sniper).GetField("handle", Private).GetValue(sniper));
        sniper.OnPointerUp(pointer);

        var hits = new List<RaycastResult>();
        var shopPress = new PointerEventData(EventSystem.current) { position = position };
        EventSystem.current.RaycastAll(shopPress, hits);
        Assert.IsNotEmpty(hits);
        Assert.AreSame(shop.gameObject, ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, shopPress,
            ExecuteEvents.pointerClickHandler));
        Assert.IsNotNull(Object.FindFirstObjectByType<VillageShopPanel>());
        yield return null;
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
        yield return WaitForGameSeconds(0.15f);
        Assert.AreSame(jump, visual.sprite);
        Assert.That(WalkOneStep(mutant), Is.EqualTo(boosted).Within(0.00001f));
        Physics2D.SyncTransforms();
        Assert.AreEqual(groundY, mutant.transform.position.y);
        Assert.Greater(hitbox.bounds.center.y, body.bounds.center.y + 0.25f);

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
        var cycle = settings.FindProperty("contaminationCycles").GetArrayElementAtIndex(0);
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
        var cycles = (IList)typeof(MutantTrigger).GetField("contaminationCycles", Private).GetValue(trigger);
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
    public IEnumerator ContaminationRisesGraduallyWithSniperClosedAndTracksKillsAndDepartures()
    {
        var entrance = EntranceManagement.Instance;
        var panel = Object.FindFirstObjectByType<ContaminationUI>();
        Assert.IsNotNull(panel);
        foreach (var graphic in panel.GetComponentsInChildren<Graphic>(true))
            Assert.IsFalse(graphic.raycastTarget);
        Assert.AreEqual("CanvasDynamic", panel.transform.parent.name);
        Assert.AreEqual("Contamination UI", panel.name);
        Assert.AreEqual(4, panel.transform.childCount);
        var customerIcon = panel.transform.Find("Customer").gameObject;
        var mutantIcon = panel.transform.Find("mutant").gameObject;
        var iconScale = mutantIcon.transform.localScale;
        Assert.IsNotNull(customerIcon.GetComponent<Image>().sprite);
        Assert.IsNotNull(mutantIcon.GetComponent<Image>().sprite);
        var customerNum = panel.transform.Find("customer num").GetComponent<TMPro.TMP_Text>();
        var mutantNum = panel.transform.Find("mutant num").GetComponent<TMPro.TMP_Text>();
        Assert.AreEqual(2, panel.GetComponentsInChildren<TMPro.TMP_Text>(true).Length);

        void Check(int count)
        {
            Assert.AreEqual(count, trigger.MutantsRemaining);
            Assert.AreEqual(count, entrance.ActiveMutantCount);
            Assert.AreEqual(count / 17f, trigger.Contamination, 0.00001f);
            Assert.IsTrue(customerIcon.activeInHierarchy);
            Assert.IsTrue(customerNum.gameObject.activeInHierarchy);
            Assert.AreEqual(count > 0, mutantIcon.activeInHierarchy);
            Assert.AreEqual(count > 0, mutantNum.gameObject.activeInHierarchy);
            if (count > 0) Assert.AreEqual(count.ToString(), mutantNum.text);
            Assert.AreEqual(entrance.NormalCustomerCount.ToString(), customerNum.text);
        }

        StartCycle(0.3f, 70);
        icon.onClick.Invoke();
        Check(0);
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.2f);
        Check(0);
        yield return WaitForGameSeconds(0.16f);
        Check(1);
        Assert.That(mutantIcon.transform.localScale.magnitude, Is.GreaterThan(0f).And.LessThan(iconScale.magnitude));
        sniper.enabled = false;
        yield return WaitForGameSeconds(0.95f);
        Check(6);
        Assert.AreEqual(iconScale, mutantIcon.transform.localScale);
        yield return WaitForGameSeconds(1.2f);
        Check(12);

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
        Assert.IsTrue(mutantIcon.activeInHierarchy);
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
        var customerLabel = panel.transform.Find("customer num").GetComponent<TMPro.TMP_Text>();
        var mutantIcon = panel.transform.Find("mutant").gameObject;
        var iconRect = (RectTransform)mutantIcon.transform;
        var iconScale = new Vector3(0.7f, 1.2f, 1f);
        panel.enabled = false;
        countLabel.fontSize = 32f;
        customerLabel.fontSize = 25f;
        iconRect.localScale = iconScale;
        panel.enabled = true;
        Assert.AreEqual(iconScale, iconRect.localScale);
        var firstEntry = management.GetAvailableEntries()[0];

        firstEntry.count += 20 - management.GetMaxActiveCustomerCount();
        StartCycle(0.1f, 50);
        yield return WaitForGameSeconds(2.5f);
        Assert.AreEqual(10, EntranceManagement.Instance.ActiveMutantCount);
        Assert.AreEqual("10", countLabel.text);
        Assert.AreEqual(32f, countLabel.fontSize);
        Assert.AreEqual(25f, customerLabel.fontSize);
        Assert.AreEqual(iconScale, iconRect.localScale);
        Assert.AreEqual(0.5f, trigger.Contamination, 0.00001f);

        icon.onClick.Invoke();
        var hits = new List<Collider2D>();
        foreach (var customer in Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None))
            if (customer.IsMutant) hits.Add(Hitbox(customer));
        typeof(Sniper).GetMethod("TryFire", Private).Invoke(sniper, new object[] { hits });
        Assert.AreEqual(0, trigger.MutantsRemaining);
        Assert.IsFalse(countLabel.gameObject.activeInHierarchy);
        Assert.IsTrue(customerLabel.gameObject.activeInHierarchy);
        icon.onClick.Invoke();
        trigger.enabled = false;
        yield return WaitForGameSeconds(0.08f);
        Assert.IsTrue(mutantIcon.activeInHierarchy);
        Assert.That(iconRect.localScale.x, Is.GreaterThan(0f).And.LessThan(iconScale.x));
        yield return WaitForGameSeconds(0.15f);
        Assert.IsFalse(mutantIcon.activeInHierarchy);
        Assert.AreEqual(iconScale, iconRect.localScale);
        firstEntry.count += 10;
        StartCycle(0.1f, 90);
        yield return WaitForGameSeconds(2.5f);
        Assert.AreEqual(27, EntranceManagement.Instance.ActiveMutantCount);
        Assert.AreEqual("27", countLabel.text);
        Assert.IsTrue(mutantIcon.activeInHierarchy);
        Assert.IsTrue(countLabel.gameObject.activeInHierarchy);
        Assert.AreEqual(iconScale, iconRect.localScale);
        Assert.AreEqual(32f, countLabel.fontSize);
        Assert.AreEqual(25f, customerLabel.fontSize);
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
    public IEnumerator CycleSpansTwoSecondsAndAwardsTenPointsAcrossAllKills()
    {
        StartCycle(0.3f, 20);
        icon.onClick.Invoke();
        yield return WaitForGameSeconds(0.4f);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        yield return WaitForGameSeconds(1.8f);
        Assert.AreEqual(2, trigger.MutantsRemaining);
        yield return WaitForGameSeconds(0.2f);
        var first = new List<Collider2D>();
        foreach (var customer in Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None))
            if (customer.IsMutant) first.Add(Hitbox(customer));
        Assert.AreEqual(3, first.Count);
        StartCycle(0.3f, 30);
        yield return WaitForGameSeconds(0.4f);

        long before = VillageManagement.Instance.VillageScore;
        var fire = typeof(Sniper).GetMethod("TryFire", Private);
        fire.Invoke(sniper, new object[] { first });
        Assert.AreEqual(before + 10, VillageManagement.Instance.VillageScore);
        Assert.IsFalse(sniper.CanSnipe);
        yield return WaitForGameSeconds(0.2f);
        Assert.AreEqual(0, trigger.MutantsRemaining);
        yield return WaitForGameSeconds(0.2f);
        Assert.AreEqual(1, trigger.MutantsRemaining);
        Assert.IsTrue(sniper.CanSnipe);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator SniperHasNoCounterAndKeepsIconClicksSeparateFromDragging()
    {
        Assert.IsNull(sniper.GetComponentInChildren<MutantTrigger>(true));
        var reticle = icon.transform.Find("Reticle").GetComponentsInChildren<Image>();
        Assert.IsNotEmpty(reticle);
        foreach (var part in reticle)
        {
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
        foreach (var label in labels)
            Assert.IsTrue(label.transform.IsChildOf(sniper.transform.Find("Sniper Levels")));
        icon.onClick.Invoke();
    }

    private Button Choice(int level) =>
        sniper.transform.Find($"Sniper Levels/Level {level}").GetComponent<Button>();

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
        var colors = new HashSet<Color>();
        var starts = new Vector3[4];
        var ends = new Vector3[4];
        foreach (int level in new[] { 1, 2, 3, 1 })
        {
            if (sniper.SelectedLevel != level) Choice(level).onClick.Invoke();
            for (int i = 1; i <= 3; i++)
                Assert.AreEqual(i == level, aim.Find($"sniper{i}").gameObject.activeInHierarchy);

            var group = aim.Find($"sniper{level}");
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
                var renderer = line.GetComponent<SpriteRenderer>();
                colors.Add(renderer.color);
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
        Assert.AreEqual(3, colors.Count);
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
    public IEnumerator DeparturesKeepTheSameWaveUntilTheLastKillThenStartAnotherInterval()
    {
        StartCycle(0.3f, 10);
        var settings = new SerializedObject(trigger);
        var cycles = settings.FindProperty("contaminationCycles");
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
        icon.onClick.Invoke();
        fire.Invoke(sniper, new object[] { new[] { Hitbox(pair[0]) } });
        icon.onClick.Invoke();
        Assert.AreEqual(before + 5, VillageManagement.Instance.VillageScore);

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
        Assert.AreEqual(before + 5, VillageManagement.Instance.VillageScore);

        icon.onClick.Invoke();
        fire.Invoke(sniper, new object[] { new[] { Hitbox(returned) } });
        Assert.AreEqual(before + 10, VillageManagement.Instance.VillageScore);
        Assert.AreEqual(0, trigger.MutantsRemaining);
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
