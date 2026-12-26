#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class GameOverContinueTestPlayer : Player
{
    protected override void Start() => RefreshCharacterStats();
}

public sealed class GameOverContinueTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameData data;
    private GameOverContinueTestPlayer player;
    private SpriteRenderer sprite;
    private Button adButton;
    private Button retryButton;
    private GameObject panel;
    private GameObject hud;
    private Image[] hearts;
    private float previousTimeScale;
    private int gameOverNotifications;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        previousTimeScale = Time.timeScale;
        Time.timeScale = 1f;
        gameOverNotifications = 0;
        data = new GameObject("Game data").AddComponent<GameData>();
        data.enabled = false;
        data.gameOverUiDelay = 0.01f;
        data.recoverTime = 0.2f;
        typeof(GameData).GetField("bestScoreClearedThisRun", Private).SetValue(data, true);
        GameData.OnGameOver += CountGameOver;

        var canvas = new GameObject("Game over UI");
        canvas.SetActive(false);
        panel = new GameObject("Panel", typeof(RectTransform));
        panel.transform.SetParent(canvas.transform);
        hud = new GameObject("Gameplay HUD");
        var healthBar = hud.AddComponent<HealthBarUI>();
        hearts = new Image[3];
        for (int i = 0; i < hearts.Length; i++)
        {
            hearts[i] = new GameObject("Heart " + i, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            hearts[i].transform.SetParent(hud.transform);
        }
        healthBar.hearts = hearts;
        var ui = canvas.AddComponent<GameOverUI>();
        ui.panel = panel;
        ui.gameplayHud = hud;
        retryButton = ui.retryButton = CreateButton("Retry");
        ui.quitButton = CreateButton("Quit");
        adButton = CreateButton("Ad");
        typeof(GameOverUI).GetField("adButton", Private).SetValue(ui, adButton);
        canvas.SetActive(true);

        var hero = new GameObject("Player", typeof(Rigidbody2D), typeof(BoxCollider2D), typeof(SpriteRenderer), typeof(Animator));
        hero.SetActive(false);
        hero.transform.position = new Vector3(-3.25f, 1f, 0f);
        hero.GetComponent<Rigidbody2D>().gravityScale = 0f;
        sprite = hero.GetComponent<SpriteRenderer>();
        var controller = new AnimatorController();
        controller.AddLayer("Base Layer");
        foreach (string name in new[] { "Walk", "Jump", "Still", "Die", "Hurt", "Attack", "Flyattack", "Land" })
        {
            controller.AddParameter(name, AnimatorControllerParameterType.Trigger);
            controller.layers[0].stateMachine.AddState("Base " + name);
        }
        hero.GetComponent<Animator>().runtimeAnimatorController = controller;
        player = hero.AddComponent<GameOverContinueTestPlayer>();
        player.bar = healthBar;
        data.playerRef = player;
        hero.SetActive(true);
        yield return null;
    }

    [UnityTest]
    public IEnumerator RetryDuringTheAdPreviewStartsAFreshRun()
    {
        SceneManager.SetActiveScene(SceneManager.CreateScene("arcade-continue-test"));
        typeof(GameData).GetField("arcadeRewardsGranted", Private).SetValue(data, true);
        data.AddEnergyScore(7);
        player.lives = 1;
        player.TakeDamage(1);
        yield return WaitForRealtime(() => panel.activeSelf);
        adButton.onClick.Invoke();

        retryButton.onClick.Invoke();
        yield return WaitForRealtime(() => !data.IsResetting);
        yield return new WaitForSecondsRealtime(0.4f);

        Assert.AreEqual(3, player.lives);
        Assert.AreEqual(0, data.GetCleanScore());
        Assert.AreEqual(1, gameOverNotifications);
        Assert.AreEqual(1f, Time.timeScale);
        Assert.IsFalse(panel.activeSelf || data.CanContinueWithAd);
    }

    [UnityTest]
    public IEnumerator RewardLabelsGrowRightFromTheirIconPositions()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/gameover UI.prefab");
        var ui = panel.GetComponentInParent<GameOverUI>(true);
        typeof(GameOverUI).GetField("panelPrefab", Private).SetValue(ui, prefab.GetComponent<ArcadeGameOverPanel>());
        ui.Show();
        var result = Object.FindFirstObjectByType<ArcadeGameOverPanel>();
        foreach (string name in new[] { "o2 pos", "energy pos", "village pos" })
        {
            var mesh = result.transform.Find(name).GetComponentInChildren<TextMesh>();
            Assert.AreEqual(TextAnchor.MiddleLeft, mesh.anchor, name);
            Assert.AreEqual(TextAlignment.Left, mesh.alignment, name);
            var renderer = mesh.GetComponent<MeshRenderer>();
            float left = renderer.bounds.min.x;
            mesh.text = ": 123456789";
            Assert.That(renderer.bounds.min.x, Is.EqualTo(left).Within(0.001f), name);
        }
        foreach (string name in new[] { "current score pos", "best score pos" })
            Assert.AreEqual(TextAnchor.MiddleCenter, result.transform.Find(name).GetComponentInChildren<TextMesh>().anchor);
        yield break;
    }

    [UnityTest]
    public IEnumerator ShowingGameOverPreservesThePanelAndButtonLayout()
    {
        var panelRect = (RectTransform)panel.transform;
        var buttonRect = (RectTransform)adButton.transform;
        var panelPosition = new Vector2(12f, 13f);
        var panelSize = new Vector2(600f, 300f);
        var buttonPosition = new Vector2(23f, -57f);
        var buttonSize = new Vector2(333f, 101f);
        panelRect.anchoredPosition = panelPosition;
        panelRect.sizeDelta = panelSize;
        buttonRect.anchoredPosition = buttonPosition;
        buttonRect.sizeDelta = buttonSize;

        player.lives = 1;
        player.TakeDamage(1);
        yield return WaitForRealtime(() => panel.activeSelf);
        Assert.That(panelRect.anchoredPosition, Is.EqualTo(panelPosition));
        Assert.That(panelRect.sizeDelta, Is.EqualTo(panelSize));
        Assert.That(buttonRect.anchoredPosition, Is.EqualTo(buttonPosition));
        Assert.That(buttonRect.sizeDelta, Is.EqualTo(buttonSize));
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        GameData.OnGameOver -= CountGameOver;
        if (data != null)
            Object.DestroyImmediate(data.gameObject);
        Time.timeScale = previousTimeScale;
        if (Application.isPlaying)
            yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator AdRestoresOneLifePerRunAndRetryRestoresTheOffer()
    {
        SceneManager.SetActiveScene(SceneManager.CreateScene("arcade-ad-limit-test"));
        player.lives = 1;
        data.AddEnergyScore(7);
        data.AddO2(3);
        new GameObject("Obstacle").AddComponent<Obstacle>().Hit(1);
        Assert.AreEqual(200L, data.ArcadeVillageScore);
        player.TakeDamage(1);

        Assert.AreEqual(1f, Time.timeScale);
        Assert.AreEqual(data.defaultStageSpeedMult, data.stageSpeedMult);
        Assert.AreEqual(0, player.lives);
        Assert.IsFalse(player.rb.simulated);
        Assert.IsFalse(data.TryContinueWithAd());
        yield return WaitForRealtime(() => data.stageSpeedMult < data.defaultStageSpeedMult * 0.75f);
        Assert.Greater(data.stageSpeedMult, 0f);
        Assert.AreEqual(1f, Time.timeScale);
        Assert.IsFalse(panel.activeSelf);

        yield return WaitForRealtime(() => panel.activeSelf);
        Assert.AreEqual(1f, Time.timeScale);
        Assert.AreEqual(0f, data.stageSpeedMult);
        Assert.IsTrue(adButton.gameObject.activeSelf);
        Assert.IsFalse(hud.activeSelf);

        adButton.onClick.Invoke();
        adButton.onClick.Invoke();
        yield return WaitForRealtime(() => !panel.activeSelf);

        Assert.AreEqual(1, player.lives);
        Assert.IsTrue(player.rb.simulated);
        Assert.IsTrue(player.GetComponent<Collider2D>().enabled);
        Assert.IsTrue(hud.activeSelf);
        Assert.IsTrue(hearts[2].enabled);
        Assert.IsFalse(hearts[1].enabled || hearts[0].enabled);
        Assert.AreEqual(1f, Time.timeScale);
        Assert.AreEqual(7, data.GetCleanScore());
        Assert.AreEqual(3, data.GetO2Score());
        Assert.AreEqual(200L, data.ArcadeVillageScore);
        Assert.AreEqual(0, gameOverNotifications);
        Assert.IsFalse(adButton.gameObject.activeSelf || adButton.interactable);
        Assert.IsFalse(data.TryContinueWithAd());
        Assert.Less(data.stageSpeedMult, data.defaultStageSpeedMult);
        Assert.IsTrue(data.IsObstacleSlowdownActive);
        Assert.AreEqual(0.3f, sprite.color.a, 0.001f);

        player.TakeDamage(1);
        Assert.AreEqual(1, player.lives);
        yield return WaitForRealtime(() => !data.IsObstacleSlowdownActive);
        Assert.AreEqual(data.defaultStageSpeedMult, data.stageSpeedMult, 0.001f);
        yield return WaitForRealtime(() => !(bool)typeof(Player).GetField("isInvincible", Private).GetValue(player), 5f);
        Assert.AreEqual(1f, sprite.color.a, 0.001f);

        typeof(GameData).GetField("arcadeRewardsGranted", Private).SetValue(data, true);
        player.TakeDamage(1);
        yield return WaitForRealtime(() => panel.activeSelf);
        Assert.IsTrue(data.gameOver);
        Assert.IsFalse(data.CanContinueWithAd || adButton.gameObject.activeSelf || adButton.interactable);
        Assert.IsFalse(data.TryContinueWithAd());

        retryButton.onClick.Invoke();
        yield return WaitForRealtime(() => !data.IsResetting && !player.IsSpawnOrTransferActive, 4f);
        Assert.AreEqual(0L, data.ArcadeVillageScore);
        player.lives = 1;
        player.TakeDamage(1);
        yield return WaitForRealtime(() => panel.activeSelf);
        Assert.IsTrue(data.CanContinueWithAd && adButton.gameObject.activeSelf && adButton.interactable);
    }

    [UnityTest]
    public IEnumerator ExistingEffectsKeepPlayingAtZeroStageSpeed()
    {
        var stage = new GameObject("Stage manager").AddComponent<StageManager>();
        var settings = new GameObject("Speed phase").AddComponent<speedPhases>();
        settings.speedEffectPrefab = new GameObject("Speed streak", typeof(SpriteRenderer), typeof(speedEffect));
        settings.speedEffectMoveSpeed = 10f;
        settings.speedEffectFadeDuration = 0.5f;
        player.speedEffectSpawnWorldPositions = new[] { new Vector2(100f, 2f) };
        player.speedEffectDespawnX = -1000f;
        typeof(StageManager).GetField("activeSpeedPhaseSettings", Private).SetValue(stage, settings);
        typeof(StageManager).GetMethod("StartSpeedPhaseEffects", Private).Invoke(stage, null);
        var effects = (List<speedEffect>)typeof(StageManager).GetField("activeSpeedPhaseEffects", Private).GetValue(stage);
        SpriteRenderer streak = effects[0].GetComponent<SpriteRenderer>();

        var particles = new GameObject("Particles").AddComponent<ParticleSystem>();
        var particleSettings = particles.main;
        particleSettings.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        particles.Play();
        var mover = new GameObject("Independent mover").AddComponent<Mover>();
        mover.applyStageSpeedMultiplier = false;
        var gate = new GameObject("Gate").AddComponent<GateHealth>();

        player.lives = 1;
        player.TakeDamage(1);
        yield return WaitForRealtime(() => panel.activeSelf);
        Assert.AreEqual(0f, data.GetStageSpeedMult());
        Assert.IsTrue(stage.IsSpeedPhaseSequenceActive);
        Assert.Greater(streak.color.a, 0f);
        int emittedCount = effects.Count;
        float particleTime = particles.time;
        float moverX = mover.transform.position.x;

        gate.TakeBossMissileHit();
        yield return WaitForRealtime(() => streak.color.a == 0f);

        Assert.Greater(particles.time, particleTime);
        Assert.Less(mover.transform.position.x, moverX);
        Assert.AreEqual(emittedCount, effects.Count);
        Assert.AreEqual(0, gate.CurrentHits);
        Assert.IsTrue(data.CanContinueWithAd);
    }

    [UnityTest]
    public IEnumerator TerminalGameOverClosesTheContinueOffer()
    {
        // Exercise the terminal path without granting persistent village rewards in the test.
        typeof(GameData).GetField("arcadeRewardsGranted", Private).SetValue(data, true);
        player.lives = 1;
        player.TakeDamage(1);
        yield return WaitForRealtime(() => panel.activeSelf);
        adButton.onClick.Invoke();

        data.TriggerGameOver();
        yield return new WaitForSecondsRealtime(0.5f);

        Assert.IsTrue(data.gameOver);
        Assert.AreEqual(1, gameOverNotifications);
        Assert.AreEqual(1f, Time.timeScale);
        Assert.IsTrue(panel.activeSelf);
        Assert.IsFalse(adButton.gameObject.activeSelf);
        Assert.AreEqual(0, player.lives);
    }

    [UnityTest]
    public IEnumerator TerminalGameOverDuringSlowdownFinishesWithoutPausingTime()
    {
        typeof(GameData).GetField("arcadeRewardsGranted", Private).SetValue(data, true);
        player.lives = 1;
        player.TakeDamage(1);
        yield return WaitForRealtime(() => data.stageSpeedMult < data.defaultStageSpeedMult * 0.75f);

        data.TriggerGameOver();
        yield return WaitForRealtime(() => data.stageSpeedMult == 0f);

        Assert.AreEqual(1f, Time.timeScale);
        Assert.AreEqual(1, gameOverNotifications);
        Assert.IsTrue(panel.activeSelf);
        Assert.IsFalse(adButton.gameObject.activeSelf);
    }

    private Button CreateButton(string name)
    {
        var button = new GameObject(name, typeof(RectTransform), typeof(Button)).GetComponent<Button>();
        button.transform.SetParent(panel.transform);
        return button;
    }

    private void CountGameOver() => gameOverNotifications++;

    private static IEnumerator WaitForRealtime(System.Func<bool> completed, float timeout = 2f)
    {
        float deadline = Time.realtimeSinceStartup + timeout;
        while (!completed() && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.IsTrue(completed());
    }
}
#endif
