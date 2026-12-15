#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class SniperSpawnPlayTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private MutantTrigger trigger;
    private Sniper sniper;
    private Button icon;
    private List<float> intervals;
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
        trigger = sniper.GetComponentInParent<MutantTrigger>();
        icon = (Button)typeof(Sniper).GetField("sniperIcon", Private).GetValue(sniper);
        intervals = (List<float>)typeof(MutantTrigger).GetField("spawnIntervals", Private).GetValue(trigger);
        intervals.Clear();
        intervals.Add(0.3f);
        typeof(MutantTrigger).GetField("spriteChangeSeconds", Private).SetValue(trigger, Vector2.zero);
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (!Application.isPlaying) yield break;
        Time.captureFramerate = previousCaptureFramerate;
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator IntervalsAreDrawnFromTheListWithASafeFallback()
    {
        var next = (System.Func<float>)typeof(MutantTrigger).GetMethod("NextSpawnInterval", Private)
            .CreateDelegate(typeof(System.Func<float>), trigger);
        intervals.Add(1.75f);
        intervals.Add(4f);
        var picked = new HashSet<float>();
        var state = Random.state;
        try
        {
            Random.InitState(42);
            for (int i = 0; i < 64; i++) picked.Add(next());
        }
        finally
        {
            Random.state = state;
        }
        CollectionAssert.AreEquivalent(intervals, picked);
        intervals.Clear();
        Assert.Greater(next(), 0f);
        intervals.Add(0f);
        Assert.Greater(next(), 0f);
        yield return null;
    }

    [UnityTest]
    public IEnumerator ToggleRepeatsWithFreshIntervalsAndCancelsPendingSpawns()
    {
        var entrance = EntranceManagement.Instance;
        icon.onClick.Invoke();
        int first = entrance.ActiveMutantCount;
        Assert.Greater(first, 0);
        int firstShots = trigger.ShotsRemaining;
        intervals[0] = 0.8f;
        yield return WaitForGameSeconds(0.4f);
        int second = entrance.ActiveMutantCount;
        Assert.Greater(second, first);
        Assert.Greater(trigger.ShotsRemaining, firstShots);
        yield return WaitForGameSeconds(0.4f);
        Assert.AreEqual(second, entrance.ActiveMutantCount);
        yield return WaitForGameSeconds(0.4f);
        int third = entrance.ActiveMutantCount;
        Assert.Greater(third, second);

        icon.onClick.Invoke();
        Assert.IsFalse(sniper.GetComponent<Image>().raycastTarget);
        yield return WaitForGameSeconds(1f);
        Assert.IsFalse(Sniper.BlocksVillageInput);
        Assert.AreEqual(third, entrance.ActiveMutantCount);

        icon.onClick.Invoke();
        Assert.AreEqual(third, entrance.ActiveMutantCount);
        sniper.enabled = false;
        yield return WaitForGameSeconds(1f);
        Assert.AreEqual(third, entrance.ActiveMutantCount);
        Assert.IsFalse(Sniper.BlocksVillageInput);
    }

    [UnityTest]
    public IEnumerator OverlappingWavesRetainTheirOwnScoreAndRemainingShots()
    {
        var settings = new SerializedObject(trigger);
        var waves = settings.FindProperty("waves");
        waves.arraySize = 1;
        var wave = waves.GetArrayElementAtIndex(0);
        wave.FindPropertyRelative("mutantCount").intValue = 2;
        wave.FindPropertyRelative("shots").intValue = 3;
        wave.FindPropertyRelative("villageScore").intValue = 11;
        settings.ApplyModifiedPropertiesWithoutUndo();
        icon.onClick.Invoke();
        var first = new List<Collider2D>();
        foreach (var customer in Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None))
            if (customer.IsMutant) first.Add(customer.GetComponent<Collider2D>());
        Assert.AreEqual(2, first.Count);
        wave.FindPropertyRelative("villageScore").intValue = 30;
        settings.ApplyModifiedPropertiesWithoutUndo();
        yield return WaitForGameSeconds(0.4f);
        Assert.AreEqual(6, trigger.ShotsRemaining);

        long before = VillageManagement.Instance.VillageScore;
        var fire = typeof(MutantTrigger).GetMethod("Fire", Private);
        fire.Invoke(trigger, new object[] { first });
        Assert.AreEqual(before + 11, VillageManagement.Instance.VillageScore);
        Assert.AreEqual(3, trigger.ShotsRemaining);
        Assert.IsTrue(trigger.CanSnipe);
        icon.onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator EmptyAmmoAndDepartedMutantsKeepTheScheduleRunning()
    {
        icon.onClick.Invoke();
        yield return null;
        Assert.IsTrue(trigger.CanSnipe);
        var fire = typeof(MutantTrigger).GetMethod("Fire", Private);
        int shots = trigger.ShotsRemaining;
        for (int i = 0; i < shots; i++)
            fire.Invoke(trigger, new object[] { System.Array.Empty<Collider2D>() });
        Assert.AreEqual(0, trigger.ShotsRemaining);
        Assert.IsTrue(Sniper.BlocksVillageInput);
        yield return WaitForGameSeconds(0.4f);
        Assert.IsTrue(trigger.CanSnipe);

        var entrance = EntranceManagement.Instance;
        foreach (var customer in Object.FindObjectsByType<CustomerBlood>(FindObjectsSortMode.None))
            if (customer.IsMutant) entrance.RecycleCustomer(customer);
        yield return null;
        Assert.AreEqual(0, entrance.ActiveMutantCount);
        Assert.AreEqual(0, trigger.ShotsRemaining);
        Assert.IsTrue(Sniper.BlocksVillageInput);
        yield return WaitForGameSeconds(0.4f);
        Assert.Greater(entrance.ActiveMutantCount, 0);
        Assert.IsTrue(trigger.CanSnipe);
        icon.onClick.Invoke();
    }
}
#endif
