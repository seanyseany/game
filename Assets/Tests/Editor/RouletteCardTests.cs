#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Tycoon;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class RouletteCardTests
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private Roulette roulette;
    private DeliveryRuntime runtime;
    private GameObject bread, iceCream, joker;
    private Vector2 first, second, leftSlot, rightSlot;
    private IList cards;

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    private void Prepare()
    {
        roulette = Object.Instantiate(Load("roulette")).GetComponent<Roulette>();
        runtime = DeliveryRuntime.Ensure();
        bread = Load("bread");
        iceCream = Load("icecream");
        joker = Load("joker");
        cards = Get<IList>("storedCards");
        var slots = Get<Transform[]>("itemCardPositions");
        leftSlot = ScreenPoint(slots[0]);
        rightSlot = ScreenPoint(slots[1]);
        first = ScreenPoint(roulette.transform.Find("block1"));
        second = ScreenPoint(roulette.transform.Find("block2"));
    }

    private void PrepareTwoBreadBlocksAndTwoStoredIceCreams()
    {
        Prepare();
        Reveal(iceCream, iceCream, bread);
        Drag(first, leftSlot);
        Drag(second, rightSlot);
        Assert.AreEqual(2, cards.Count);
        Reveal(bread, bread, iceCream);
    }

    [UnityTest]
    public IEnumerator IdenticalDropKeepsTheCardAndDoesNotSpillOntoTheNextBlock()
    {
        yield return new EnterPlayMode();
        PrepareTwoBreadBlocksAndTwoStoredIceCreams();
        Drag(leftSlot, first);
        Assert.AreEqual(1, cards.Count);
        // The card edge reaches block 2, but the pointer is only on the identical item.
        Drag(leftSlot, Vector2.Lerp(first, second, .3f));
        Assert.AreEqual(1, cards.Count);
        Drag(leftSlot, second);
        Assert.AreSame(iceCream, Call("GetMatch"));
        Assert.AreEqual(0, cards.Count);
    }

    [UnityTest]
    public IEnumerator SharedBoundaryPrefersTheNearestBlockWhenBothAreAvailable()
    {
        yield return new EnterPlayMode();
        PrepareTwoBreadBlocksAndTwoStoredIceCreams();
        Drag(leftSlot, Vector2.Lerp(first, second, .53f));
        Drag(leftSlot, first);
        Assert.AreSame(iceCream, Call("GetMatch"));
        Assert.AreEqual(0, cards.Count);
    }

    [UnityTest]
    public IEnumerator SharedBoundaryStillAcceptsTheSecondCardWhenFirstBlockAlreadyMatches()
    {
        yield return new EnterPlayMode();
        PrepareTwoBreadBlocksAndTwoStoredIceCreams();
        Drag(leftSlot, first);
        Drag(leftSlot, Vector2.Lerp(first, second, .47f));
        Assert.AreSame(iceCream, Call("GetMatch"));
        Assert.AreEqual(0, cards.Count);
    }

    [UnityTest]
    public IEnumerator FullStorageCanReplaceAPreviouslyPlacedCardWithZeroOneOrTwoJokers()
    {
        yield return new EnterPlayMode();
        for (int mask = 0; mask < 4; mask++)
        for (int slot = 0; slot < 2; slot++)
        {
            Prepare();
            GameObject left = (mask & 1) == 0 ? iceCream : joker;
            GameObject right = (mask & 2) == 0 ? iceCream : joker;
            Reveal(bread, left, iceCream);
            Drag(first, leftSlot);
            Drag(second, rightSlot);

            Reveal(iceCream, right, iceCream);
            Drag(leftSlot, first);
            Drag(second, rightSlot);
            Reveal(null, iceCream, null); // Spin only the emptied block.
            Assert.AreEqual(2, cards.Count);
            Assert.IsNull(Call("GetMatch"));

            Drag(slot == 0 ? leftSlot : rightSlot, first);
            Assert.AreEqual(1, cards.Count, $"Joker mask {mask}, slot {slot}");
            Assert.AreSame(iceCream, Call("GetMatch"));
            Assert.AreSame(slot == 0 ? left : right, BlockItem(0));
            roulette.gameObject.SetActive(false);
            Object.Destroy(roulette.gameObject);
        }
    }

    [UnityTest]
    public IEnumerator IdenticalItemKeepsBothBonusesAndReturnsTheCardToStorage()
    {
        yield return new EnterPlayMode();
        Prepare();
        Get<int[]>("pendingOxygenBonuses")[0] = 50;
        Reveal(bread, iceCream, iceCream);
        Drag(first, leftSlot);
        Get<int[]>("pendingOxygenBonuses")[0] = 10;
        Reveal(bread, null, null);
        Drag(leftSlot, first);
        Assert.AreEqual(1, cards.Count);
        Assert.AreSame(bread, BlockItem(0));
        Assert.AreEqual(10L, Call("GetPackingOxygenBonus"));

        Drag(leftSlot, second);
        Assert.AreEqual(0, cards.Count);
        Assert.AreSame(bread, BlockItem(1));
        Assert.AreEqual(60L, Call("GetPackingOxygenBonus"));
    }

    [UnityTest]
    public IEnumerator ThirdJokerAndPendingBlockRejectDropsWithoutConsumingCards()
    {
        yield return new EnterPlayMode();
        Prepare();
        Reveal(joker, iceCream, bread);
        Drag(first, leftSlot);
        Drag(second, rightSlot);
        Reveal(bread, joker, joker);
        Drag(leftSlot, first);
        Assert.AreEqual(2, cards.Count);
        Assert.AreSame(bread, BlockItem(0));
        Get<GameObject[]>("pendingItems")[1] = joker;
        Drag(rightSlot, second);
        Drag(leftSlot, first);
        Assert.AreEqual(2, cards.Count);
        Call("RevealPending", 2);
        Drag(rightSlot, second);
        Drag(leftSlot, first);
        Assert.AreEqual(0, cards.Count);
        Assert.AreSame(iceCream, Call("GetMatch"));
    }

    private GameObject BlockItem(int index)
    {
        object block = Get<System.Array>("blocks").GetValue(index);
        return (GameObject)block.GetType().GetField("item").GetValue(block);
    }

    [UnityTest]
    public IEnumerator VacatedBlockAcceptsItsOwnCardOrADifferentStoredCard()
    {
        yield return new EnterPlayMode();
        PrepareTwoBreadBlocksAndTwoStoredIceCreams();
        Drag(leftSlot, first);
        Drag(second, rightSlot);
        Assert.AreEqual(2, cards.Count);
        Drag(rightSlot, second);
        Assert.AreEqual(1, cards.Count);
        Drag(second, rightSlot);
        Drag(rightSlot, second);
        Assert.AreEqual(1, cards.Count);
        Drag(second, rightSlot);
        Assert.AreEqual(2, cards.Count);
        Drag(leftSlot, second);
        Assert.AreSame(iceCream, Call("GetMatch"));
        Assert.AreEqual(1, cards.Count);
    }

    private void Reveal(params GameObject[] items)
    {
        items.CopyTo(Get<GameObject[]>("pendingItems"), 0);
        Call("RevealPending", 7);
    }

    private void Drag(Vector2 from, Vector2 to)
    {
        Physics2D.SyncTransforms();
        typeof(DeliveryRuntime).GetMethod("Press", PrivateInstance).Invoke(runtime, new object[] { from, -1 });
        Assert.IsNotNull(Get<object>("draggedCard"), "No drag at " + from);
        typeof(DeliveryRuntime).GetMethod("ProcessPointerSample", PrivateInstance).Invoke(runtime,
            new object[] { to, true, true, false, Time.unscaledTime });
    }

    private static GameObject Load(string name) => AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/" + name + ".prefab");
    private static Vector2 ScreenPoint(Transform t) => Camera.main == null ? t.position : Camera.main.WorldToScreenPoint(t.position);
    private T Get<T>(string name) => (T)typeof(Roulette).GetField(name, PrivateInstance).GetValue(roulette);
    private object Call(string name, params object[] args) => typeof(Roulette).GetMethod(name, PrivateInstance).Invoke(roulette, args);
}
#endif
