#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Tycoon;
using UnityEngine;

public sealed class RouletteJokerTests
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private Roulette roulette;
    private GameObject joker;
    private GameObject regular;
    private GameObject[] pending;
    private System.Array blocks;
    private Random.State previousRandom;

    [SetUp]
    public void SetUp()
    {
        previousRandom = Random.state;
        var root = new GameObject("Roulette");
        root.SetActive(false);
        roulette = root.AddComponent<Roulette>();
        joker = new GameObject("Joker");
        regular = new GameObject("Regular");
        joker.transform.SetParent(root.transform);
        regular.transform.SetParent(root.transform);
        Set("jokerPrefab", joker);
        Set("jokerPercent", 100f);
        Set("fullSpinMatchPercent", 0f);
        Get<List<GameObject>>("regularPool").AddRange(Enumerable.Repeat(regular, 7));
        pending = Get<GameObject[]>("pendingItems");
        blocks = Get<System.Array>("blocks");
        for (int i = 0; i < blocks.Length; i++)
            blocks.SetValue(System.Activator.CreateInstance(blocks.GetType().GetElementType()), i);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(roulette.gameObject);
        Random.state = previousRandom;
    }

    [Test]
    public void TwoStoredJokersBlockBothSpinTypesEvenWithOnlyOneRegularItem()
    {
        Store(joker);
        Store(joker);
        Call("DrawFullSpinItems");
        Assert.That(pending, Is.All.SameAs(regular));
        System.Array.Clear(pending, 0, pending.Length);
        Assert.AreSame(regular, Call("DrawDownSpinItem", 0));
    }

    [Test]
    public void FullSpinCapsJokersAndForcedTripleUsesOnlyRegularItems()
    {
        Store(joker);
        Store(regular);
        Call("DrawFullSpinItems");
        Assert.AreEqual(2, pending.Count(item => item == joker));
        Assert.Contains(regular, pending);
        Set("fullSpinMatchPercent", 100f);
        Call("DrawFullSpinItems");
        Assert.That(pending, Is.All.SameAs(regular));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void SingleSpinCountsVisibleAndPendingJokers(int index)
    {
        int first = (index + 1) % 3;
        int second = (index + 2) % 3;
        SetItem(first, joker);
        Assert.AreSame(joker, Call("DrawDownSpinItem", index));
        SetItem(second, joker);
        Assert.AreSame(regular, Call("DrawDownSpinItem", index));
        SetItem(second, null);
        pending[second] = joker;
        Assert.AreSame(regular, Call("DrawDownSpinItem", index));
        SetItem(first, null);
        pending[first] = joker;
        Assert.AreSame(regular, Call("DrawDownSpinItem", index));
    }

    [Test]
    public void StoringSecondJokerDuringSpinBlocksPendingJoker()
    {
        Store(joker);
        pending[0] = (GameObject)Call("DrawDownSpinItem", 0);
        Assert.AreSame(joker, pending[0]);
        Store(joker);
        Call("RevealPending", 1);
        object block = blocks.GetValue(0);
        Assert.AreSame(regular, block.GetType().GetField("item").GetValue(block));
    }

    [Test]
    public void DroppingStoredJokerCannotCreateThirdJoker()
    {
        object card = Store(joker);
        card.GetType().GetField("view").SetValue(card, joker);
        card.GetType().GetField("collider").SetValue(card, joker.AddComponent<BoxCollider2D>());
        for (int i = 0; i < blocks.Length; i++)
        {
            var surface = new GameObject("Slot").AddComponent<BoxCollider2D>();
            surface.transform.SetParent(roulette.transform);
            surface.transform.localPosition = Vector3.right * (i * 2);
            object block = blocks.GetValue(i);
            block.GetType().GetField("surface").SetValue(block, surface);
        }

        SetItem(1, joker);
        SetItem(2, regular);
        Assert.AreSame(blocks.GetValue(0), Call("FindDropBlock", card, Vector2.zero));
        SetItem(2, joker);
        Assert.IsNull(Call("FindDropBlock", card, Vector2.zero));
    }

    [Test]
    public void PackingRequiresAtLeastOneRegularItem()
    {
        for (int i = 0; i < 3; i++) SetItem(i, joker);
        Assert.IsNull(Call("GetMatch"));
        for (int i = 0; i < 3; i++)
        {
            SetItem(i, regular);
            Assert.AreSame(regular, Call("GetMatch"));
        }
    }

    private object Store(GameObject item)
    {
        IList cards = Get<IList>("storedCards");
        object card = System.Activator.CreateInstance(cards.GetType().GetGenericArguments()[0]);
        card.GetType().GetField("item").SetValue(card, item);
        cards.Add(card);
        return card;
    }

    private void SetItem(int index, GameObject item)
    {
        object block = blocks.GetValue(index);
        block.GetType().GetField("item").SetValue(block, item);
    }

    private T Get<T>(string name) => (T)typeof(Roulette).GetField(name, PrivateInstance).GetValue(roulette);
    private void Set(string name, object value) => typeof(Roulette).GetField(name, PrivateInstance).SetValue(roulette, value);
    private object Call(string name, params object[] args) => typeof(Roulette).GetMethod(name, PrivateInstance).Invoke(roulette, args);
}
#endif
