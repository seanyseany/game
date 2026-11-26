#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Random = UnityEngine.Random;

public sealed class VillageTradeRelocationTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Vector3 routeEnd = Vector3.right * 4f;
    private Path origin;
    private Path destination;
    private Way way;
    private Building shop;
    private VillageManagement village;
    private Random.State previousRandomState;
    private int previousCaptureFramerate;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        previousRandomState = Random.state;
        previousCaptureFramerate = Time.captureFramerate;
        Time.captureFramerate = 60;

        village = VillageManagement.EnsureInstance();
        Set(village, "autoSaveOnChange", false);
        origin = CreatePath("Original shop path", Vector3.zero);
        destination = CreatePath("Destination shop path", Vector3.right * 2f);
        way = new GameObject("Original customer route").AddComponent<Way>();
        var route = new Way.RouteSequence();
        foreach (Vector3 position in new[] { Vector3.left * 2f, routeEnd })
        {
            Transform node = new GameObject("Route node").transform;
            node.SetParent(way.transform);
            node.position = position;
            route.nodes.Add(node);
        }
        Set(way, "routeSequences", new List<Way.RouteSequence> { route });
        Set(way, "connectedPaths", new List<Path> { origin, destination });

        var root = new GameObject("Shop");
        root.SetActive(false);
        new GameObject("BottomAnchor").transform.SetParent(root.transform, false);
        shop = root.AddComponent<Building>();
        root.transform.SetParent(origin.transform, false);
        var owner = new GameObject("Shop owner").AddComponent<OwnerBlood>();
        owner.transform.SetParent(root.transform, false);
        var item = new GameObject("Trade item");
        item.SetActive(false);
        Set(shop, "level1BossPrefab", owner.gameObject);
        Set(shop, "itemPrefab", item);
        Set(shop, "currentBoxStock", 4f);
        Set(shop, "level1StockConsumptionIntervalSeconds", 0f);
        Set(owner, "itemPickupPause", 0.9f);
        root.SetActive(true);
        shop.CustomerPoint.localPosition = Vector3.up * 0.8f;
        yield return null;
        Assert.AreSame(shop, origin.Building);
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (!Application.isPlaying)
            yield break;

        Random.state = previousRandomState;
        Time.captureFramerate = previousCaptureFramerate;
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator DragBeforeHandoffCancelsTheTradeAndTheCustomerDoesNotBuyAgainAtTheNewPath()
    {
        long scoreBefore = village.VillageScore;
        CustomerBlood customer = BeginPurchase(0.5f);
        yield return WaitUntil(() => Get<bool>(customer, "transitioningToCarry"), "customer started receiving");
        Assert.IsNull(Get<GameObject>(customer, "heldItemInstance"));
        Assert.IsTrue(Get<bool>(shop, "serviceRunning"));

        Set(shop, "dragOriginPath", origin);
        Call(shop, "BeginDragPreparation");
        Call(shop, "BeginDrag");
        shop.SnapBottomAnchorToWorld(destination.transform.position);
        Call(shop, "FinishDrag");

        Assert.AreSame(shop, destination.Building);
        Assert.IsNull(Get<CustomerBlood>(shop, "counterCustomer"));
        Assert.IsNull(Get<Building>(customer, "targetBuilding"));
        Assert.IsFalse(Get<bool>(customer, "transitioningToCarry"));

        yield return WaitUntil(() => shop.IsAvailableForCustomerPurchases(), "the moved shop reopened");
        Assert.That(customer.transform.position.y, Is.EqualTo(0f).Within(0.04f));
        Assert.IsNull(Get<GameObject>(customer, "heldItemInstance"));
        Assert.AreEqual(scoreBefore, village.VillageScore);
        Assert.AreEqual(4f, shop.CurrentSalary);
        ChooseNextPurchase();
        Assert.IsFalse((bool)Call(customer, "TryChoosePurchaseTargetAlongSegment",
            Vector3.zero, routeEnd, null, null, Vector3.zero));

        CustomerBlood nextCustomer = BeginPurchase(0.2f);
        yield return WaitUntil(() => village.VillageScore > scoreBefore, "a different customer completed the trade");
        Assert.IsNotNull(Get<GameObject>(nextCustomer, "heldItemInstance"));
        Assert.AreEqual(scoreBefore + shop.VillageScorePerTrade, village.VillageScore);
        Assert.AreEqual(3f, shop.CurrentSalary);
    }

    [UnityTest]
    public IEnumerator SlotChangeAfterHandoffPreservesTheItemAndSettlesExactlyOnce()
    {
        long scoreBefore = village.VillageScore;
        CustomerBlood customer = BeginPurchase(0.2f);
        yield return WaitUntil(() => Get<GameObject>(customer, "heldItemInstance") != null, "item was handed off");
        GameObject receivedItem = Get<GameObject>(customer, "heldItemInstance");
        Assert.IsTrue(Get<bool>(customer, "transitioningToCarry"));

        Assert.AreSame(shop, origin.DetachCurrentBuilding(false));
        destination.AcceptMovedBuilding(shop, null, false, false);

        Assert.AreSame(receivedItem, Get<GameObject>(customer, "heldItemInstance"));
        Assert.IsFalse(Get<bool>(customer, "transitioningToCarry"));
        Assert.AreEqual(scoreBefore + shop.VillageScorePerTrade, village.VillageScore);
        Assert.AreEqual(3f, shop.CurrentSalary);
        yield return WaitUntil(() => shop.IsAvailableForCustomerPurchases(), "the original receive delay elapsed");
        Assert.AreSame(receivedItem, Get<GameObject>(customer, "heldItemInstance"));
        Assert.AreEqual(scoreBefore + shop.VillageScorePerTrade, village.VillageScore);
        Assert.AreEqual(3f, shop.CurrentSalary);
    }

    private CustomerBlood BeginPurchase(float spawnDelay)
    {
        var root = new GameObject("Customer", typeof(BoxCollider2D));
        root.transform.position = Vector3.left;
        root.GetComponent<BoxCollider2D>().isTrigger = true;
        var customer = root.AddComponent<CustomerBlood>();
        Set(customer, "currentWay", way);
        Set(customer, "routeSequenceIndex", 0);
        Set(customer, "currentRouteNodeIndex", 0);
        Set(customer, "lifeEndTime", Time.time + 15f);
        Set(customer, "moveSpeed", 4f);
        Set(customer, "receiveItemSpawnDelay", spawnDelay);
        Set(customer, "receiveToCarryDelay", 0.3f);
        ChooseNextPurchase();
        Set(customer, "lifeRoutine", customer.StartCoroutine((IEnumerator)Call(customer, "TravelWaySegmentRoutine", routeEnd)));
        return customer;
    }

    private void ChooseNextPurchase()
    {
        for (int seed = 0; seed < 100; seed++)
        {
            Random.InitState(seed);
            if (Random.value <= shop.GetPurchaseChance())
            {
                Random.InitState(seed);
                return;
            }
        }
        Assert.Fail("Could not initialize a seed that selects the shop.");
    }

    private static Path CreatePath(string name, Vector3 position)
    {
        var root = new GameObject(name, typeof(BoxCollider2D));
        root.transform.position = position;
        return root.AddComponent<Path>();
    }

    private static IEnumerator WaitUntil(Func<bool> condition, string description)
    {
        float deadline = Time.time + 4f;
        while (!condition() && Time.time < deadline)
            yield return null;
        Assert.IsTrue(condition(), description);
    }

    private static void Set(object target, string field, object value) => target.GetType().GetField(field, Private).SetValue(target, value);
    private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Private).GetValue(target);
    private static object Call(object target, string method, params object[] args) => target.GetType().GetMethod(method, Private).Invoke(target, args);
}
#endif
