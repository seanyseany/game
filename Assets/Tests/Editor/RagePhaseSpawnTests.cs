#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class RagePhaseSpawnTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private StageManager manager;
    private GameData data;
    private Collider2D detector;
    private float previousTimeScale;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        previousTimeScale = Time.timeScale;
        data = new GameObject("Game data").AddComponent<GameData>();
        data.enabled = false;
        typeof(GameData).GetField("arcadeSceneActive", Private).SetValue(data, true);
        manager = new GameObject("Phase manager").AddComponent<StageManager>();
        manager.initialPoolSizePerPrefab = 0;
        manager.phaseBaseSpeed = 0f;
        manager.speedUp1 = 100;
        var phase = new GameObject("Normal phase template");
        phase.SetActive(false);
        var end = new GameObject("End", typeof(BoxCollider2D), typeof(PhaseEndTrigger));
        end.transform.SetParent(phase.transform, false);
        manager.stage1PhasePrefabs = new[] { phase };
        Call("InitPools");
        manager.ResetState();
        var sensor = new GameObject("Detector", typeof(BoxCollider2D), typeof(Rigidbody2D), typeof(PhaseDetector));
        sensor.transform.position = Vector3.left * 1000f;
        sensor.GetComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
        detector = sensor.GetComponent<Collider2D>();
        Call("SpawnPhase");
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        Time.timeScale = previousTimeScale;
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator DuplicateTriggersQueueOnlyOneSuccessorDuringRage()
    {
        Time.timeScale = 20f;
        PhaseEndTrigger first = Latest;
        Contact(first);
        data.ActivateRageMode(1000f);
        float deadline = Time.time + 11f;
        while (Time.time < deadline) yield return null;
        yield return null;
        int before = Active.Count;
        Contact(Latest);
        Contact(first);
        Assert.AreEqual(before, Active.Count);
        FinishRage();
        Assert.AreEqual(before + 1, Active.Count,
            "An old phase and the current phase must not both queue a successor.");
        Assert.IsFalse(first.GetComponent<Collider2D>().enabled, "A phase end must stay consumed until pool reactivation.");
    }

    [UnityTest]
    public IEnumerator RageDefersTheSuccessorEvenIfThePreviousPhaseDespawns()
    {
        PhaseEndTrigger current = Latest;
        data.ActivateRageMode(15f);
        Assert.IsTrue(data.rageMode);
        Assert.IsTrue(manager.IsStageLoopStopped());
        Assert.AreSame(current, Latest);
        Assert.AreEqual(1, manager.GetPhaseSpawnCount());

        manager.SetGameplayPause(true);
        manager.OnPhasePassed(current);
        Assert.AreEqual(1, manager.GetPhaseSpawnCount());
        manager.SetGameplayPause(false);
        Assert.AreSame(current, Latest);

        Contact(current);
        manager.OnPhasePassed(current);
        Assert.AreEqual(1, manager.GetPhaseSpawnCount());
        Despawn(current);
        Assert.AreEqual(0, Active.Count);

        FinishRage();
        Assert.IsFalse(manager.IsStageLoopStopped());
        Assert.AreEqual(2, manager.GetPhaseSpawnCount());
        Contact(Latest);
        Assert.AreEqual(3, manager.GetPhaseSpawnCount());
        yield break;
    }

    [UnityTest]
    public IEnumerator RageEndWaitsForTheCurrentPhaseIfItsDetectorHasNotPassed()
    {
        PhaseEndTrigger current = Latest;
        data.ActivateRageMode(15f);
        FinishRage();
        Assert.AreSame(current, Latest);
        Assert.AreEqual(1, manager.GetPhaseSpawnCount());
        Contact(current);
        Assert.AreEqual(2, manager.GetPhaseSpawnCount());
        yield break;
    }

    [UnityTest]
    public IEnumerator MachineGunEndDefersTheNextPhaseWhileRageIsActive()
    {
        Call("HandleMachineGunSequenceStart");
        data.ActivateRageMode(15f);
        Contact(Latest);
        Assert.AreEqual(1, manager.GetPhaseSpawnCount());
        Call("HandleMachineGunSequenceEnd");
        Assert.AreEqual(1, manager.GetPhaseSpawnCount());
        FinishRage();
        Assert.AreEqual(2, manager.GetPhaseSpawnCount());
        Contact(Latest);
        Assert.AreEqual(3, manager.GetPhaseSpawnCount());
        yield break;
    }

    [UnityTest]
    public IEnumerator ExtraPhaseBeforeBossWaitsForRageToEnd()
    {
        manager.stage3PhasePrefabs = manager.stage1PhasePrefabs;
        Latest.transform.parent.tag = "MachineGunStage";
        manager.TriggerBossEncounter(3);
        data.NotifyMachineGunSequenceStarted();
        data.ActivateRageMode(15f);
        Contact(Latest);
        data.NotifyMachineGunSequenceEnded();

        Assert.AreEqual(1, Active.Count);
        FinishRage();
        Assert.AreEqual(2, Active.Count);
        Assert.AreEqual(1, manager.GetPhaseSpawnCount());
        Contact(Latest);
        Assert.IsTrue((bool)typeof(StageManager).GetField("bossRunning", Private).GetValue(manager));
        yield break;
    }

    [UnityTest]
    public IEnumerator SkippedMachineGunDoesNotBlockAQueuedBossDuringRage()
    {
        Latest.transform.parent.tag = "MachineGunStage";
        manager.TriggerBossEncounter(3);
        data.ActivateRageMode(15f);
        Assert.IsFalse(data.TriggerMachineGun());

        Contact(Latest);

        Assert.IsTrue((bool)typeof(StageManager).GetField("bossRunning", Private).GetValue(manager));
        yield break;
    }

    [UnityTest]
    public IEnumerator ReturnedPhaseEndWorksAgainAfterRageWhenItsPoolObjectIsReused()
    {
        PhaseEndTrigger first = Latest;
        GameObject firstRoot = first.transform.parent.gameObject;
        Contact(first);
        data.ActivateRageMode(15f);
        Despawn(first);
        Assert.IsFalse(firstRoot.activeSelf);
        Contact(Latest);
        Assert.IsFalse(firstRoot.activeSelf);
        FinishRage();
        Assert.AreSame(firstRoot, Latest.transform.parent.gameObject);
        Assert.IsTrue(Latest.GetComponent<Collider2D>().enabled, "Pool activation must reset the consumed detector.");
        int before = Active.Count;
        Contact(Latest);
        Assert.AreEqual(before + 1, Active.Count);
        yield break;
    }

    private void Despawn(PhaseEndTrigger trigger)
    {
        trigger.transform.parent.position = Vector3.left * 100f;
        typeof(StageManager).GetField("despawnCheckTimer", Private).SetValue(manager, 1f);
        Call("Update");
    }

    private void FinishRage()
    {
        typeof(GameData).GetField("rageEndTime", Private).SetValue(data, Time.time);
        typeof(GameData).GetMethod("Update", Private).Invoke(data, null);
        Assert.IsFalse(data.rageMode);
        Call("Update");
    }

    private void Contact(PhaseEndTrigger trigger) => trigger.SendMessage("OnTriggerEnter2D", detector);
    private IList Active => (IList)typeof(StageManager).GetField("activePhases", Private).GetValue(manager);
    private PhaseEndTrigger Latest => ((GameObject)Active[Active.Count - 1].GetType().GetField("obj").GetValue(Active[Active.Count - 1])).GetComponentInChildren<PhaseEndTrigger>();
    private object Call(string method) => typeof(StageManager).GetMethod(method, Private).Invoke(manager, null);
}
#endif
