#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class ExpressionFeedbackTestPlayer : Player
{
    protected override bool UsesArcadeSystems => false;
    protected override void Awake() { }
    protected override void Start() { }
    protected override void Update() { }
    protected override void LateUpdate() { }
}

public sealed class ExpressionFeedbackTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private Player player;
    private ArcadeFeedback feedback;
    private ArcadePopup ordinary;
    private ArcadePopup damage;
    private Expression expression;
    private Random.State randomState;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        randomState = Random.state;
        player = new GameObject("Expression test player").AddComponent<ExpressionFeedbackTestPlayer>();
        player.lives = 3;
        feedback = player.gameObject.AddComponent<ArcadeFeedback>();
        ordinary = LoadPopup("Emoji Happy");
        damage = LoadPopup("Emoji Crying");
        SetField(feedback, "damageEmojiPrefabs", new[] { damage });
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/Feedback/Expression(!).prefab");
        expression = Object.Instantiate(prefab).GetComponent<Expression>();
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        Random.state = randomState;
        if (feedback != null) feedback.ResetFeedback();
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator SingleConfiguredEmojiReplacesPreviousExpressionEmoji()
    {
        feedback.ShowRandomEmoji(new[] { ordinary }, true);
        ArcadePopup previous = ActiveEmoji;
        CompleteExpression();
        Assert.IsFalse(previous.gameObject.activeSelf);
        Assert.AreEqual("Emoji ExclaimationMark(Clone)", ActiveEmoji.name);
        Assert.AreEqual(1, ActiveEmoji.transform.parent.GetComponentsInChildren<ArcadePopup>().Length);
        ArcadePopup current = ActiveEmoji;
        expression.EnterEnd(player);
        Assert.AreSame(current, ActiveEmoji, "Repeated End contacts must not recreate the emoji.");
        yield return null;
    }

    [UnityTest]
    public IEnumerator SingleConfiguredEmojiIsSelectedForEveryRandomSeed()
    {
        for (int seed = 0; seed < 16; seed++)
        {
            feedback.ResetFeedback();
            expression.gameObject.SetActive(false);
            expression.gameObject.SetActive(true);
            Random.InitState(seed);
            CompleteExpression();
            Assert.AreEqual("Emoji ExclaimationMark(Clone)", ActiveEmoji.name);
        }
        yield return null;
    }

    [UnityTest]
    public IEnumerator DamageEmojiTakesPriorityUntilItExpires()
    {
        feedback.ShowRandomEmoji(new[] { ordinary }, true);
        ArcadePopup previous = ActiveEmoji;
        feedback.NotifyLifeLost();
        Assert.IsFalse(previous.gameObject.activeSelf);
        ArcadePopup hurt = ActiveEmoji;
        Assert.AreEqual(damage.name + "(Clone)", hurt.name);
        CompleteExpression();
        Assert.AreSame(hurt, ActiveEmoji);
        Object.Destroy(hurt.gameObject);
        yield return null;
        expression.gameObject.SetActive(false);
        expression.gameObject.SetActive(true);
        CompleteExpression();
        Assert.AreEqual("Emoji ExclaimationMark(Clone)", ActiveEmoji.name);
    }

    [UnityTest]
    public IEnumerator DamageInsideExpressionPreventsItsSuccessEmoji()
    {
        expression.EnterStart(player);
        feedback.NotifyLifeLost();
        ArcadePopup hurt = ActiveEmoji;
        expression.EnterEnd(player);
        Assert.AreSame(hurt, ActiveEmoji);
        yield return null;
    }

    [UnityTest]
    public IEnumerator PooledPhaseRequiresAFreshBodyStartAndOnlyShowsOneEmojiPerUse()
    {
        var managerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/StageManagerHard.prefab");
        CollectionAssert.AllItemsAreUnique(managerPrefab.GetComponent<StageManager>().stage3PhasePrefabs);
        var phasePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/stage 3/stage 3-11.prefab");
        var manager = new GameObject("Expression test phase pool").AddComponent<StageManager>();
        Call(manager, "InitPools");
        Vector3 spawnPosition = new Vector3(50f, 0f, 0f);
        var phase = (GameObject)Call(manager, "GetFromPool", phasePrefab, spawnPosition);
        Expression pooledExpression = phase.GetComponentInChildren<Expression>();
        Assert.IsNotNull(pooledExpression);
        Collider2D body = player.gameObject.AddComponent<BoxCollider2D>();
        var hitbox = new GameObject("Attack hitbox").AddComponent<BoxCollider2D>();
        hitbox.transform.SetParent(player.transform, false);

        TouchBoundary(pooledExpression, "Start", hitbox);
        TouchBoundary(pooledExpression, "End", body);
        Assert.IsNull(ActiveEmoji, "An attack hitbox cannot arm the Expression.");
        TouchBoundary(pooledExpression, "Start", body);
        Assert.IsNull(ActiveEmoji);
        Call(manager, "ReturnToPool", phasePrefab, phase);
        Assert.AreSame(phase, Call(manager, "GetFromPool", phasePrefab, spawnPosition));
        TouchBoundary(pooledExpression, "End", body);
        Assert.IsNull(ActiveEmoji, "An unfinished attempt must not carry over to the next use.");

        TouchBoundary(pooledExpression, "Start", body);
        TouchBoundary(pooledExpression, "End", body);
        ArcadePopup first = ActiveEmoji;
        Assert.IsNotNull(first);
        TouchBoundary(pooledExpression, "Start", body);
        TouchBoundary(pooledExpression, "End", body);
        Assert.AreSame(first, ActiveEmoji);

        Call(manager, "ReturnToPool", phasePrefab, phase);
        Assert.AreSame(phase, Call(manager, "GetFromPool", phasePrefab, spawnPosition));
        TouchBoundary(pooledExpression, "End", body);
        Assert.AreSame(first, ActiveEmoji);
        TouchBoundary(pooledExpression, "Start", body);
        TouchBoundary(pooledExpression, "End", body);
        Assert.AreNotSame(first, ActiveEmoji);
        Assert.IsFalse(first.gameObject.activeSelf);
        yield return null;
    }

    [UnityTest]
    public IEnumerator SpawnIntroTransferAndGameOverDoNotAwardExpressionEmojis()
    {
        Collider2D body = player.gameObject.AddComponent<BoxCollider2D>();
        FieldInfo spawnIntro = typeof(Player).GetField("isSpawnIntroActive", Private);
        FieldInfo machineGunTransfer = typeof(Player).GetField("isMachineGunTransferActive", Private);

        spawnIntro.SetValue(player, true);
        TouchBoundary(expression, "Start", body);
        spawnIntro.SetValue(player, false);
        TouchBoundary(expression, "End", body);
        Assert.IsNull(ActiveEmoji);

        TouchBoundary(expression, "Start", body);
        machineGunTransfer.SetValue(player, true);
        TouchBoundary(expression, "End", body);
        machineGunTransfer.SetValue(player, false);
        TouchBoundary(expression, "End", body);
        Assert.IsNull(ActiveEmoji);

        expression.gameObject.SetActive(false);
        expression.gameObject.SetActive(true);
        GameData data = new GameObject("Expression test game data").AddComponent<GameData>();
        data.enabled = false;
        TouchBoundary(expression, "Start", body);
        data.gameOver = true;
        TouchBoundary(expression, "End", body);
        Assert.IsNull(ActiveEmoji);
        Object.Destroy(data.gameObject);
        yield return null;
    }

    private ArcadePopup ActiveEmoji => (ArcadePopup)typeof(ArcadeFeedback)
        .GetField("activePlayerEmoji", Private).GetValue(feedback);

    private void CompleteExpression()
    {
        expression.EnterStart(player);
        expression.EnterEnd(player);
    }

    private static ArcadePopup LoadPopup(string name) => AssetDatabase
        .LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/Feedback/" + name + ".prefab")
        .GetComponent<ArcadePopup>();

    private static void SetField(object target, string name, object value) => target.GetType()
        .GetField(name, Private).SetValue(target, value);

    private static void TouchBoundary(Expression zone, string boundary, Collider2D collider) =>
        Call(zone.transform.Find(boundary).GetComponent<ExpressionTrigger>(), "OnTriggerEnter2D", collider);

    private static object Call(object target, string name, params object[] args) =>
        target.GetType().GetMethod(name, Private).Invoke(target, args);
}
#endif
