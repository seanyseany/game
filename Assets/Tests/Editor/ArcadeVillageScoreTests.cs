#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class ArcadeVillageScoreTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [UnityTest]
    public IEnumerator MovingObstaclesAwardOneSpriteAndTwoHundredPointsPerDestruction()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/GameData.prefab");
        var data = Object.Instantiate(prefab).GetComponent<GameData>();
        data.enabled = false;
        string[] names = { "BigOfastMoving", "BigOslowMoving", "SmallOfastMoving", "SmallOslowMoving" };
        for (int i = 0; i < names.Length; i++)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Arcade/movingO/{names[i]}.prefab");
            var target = Object.Instantiate(source, Vector3.right * i, Quaternion.identity).GetComponent<BulletObstacle>();
            target.gameObject.SetActive(true);
            for (int hit = 1; hit < target.bulletHitCount; hit++) target.RegisterBulletHit();
            Assert.AreEqual(200L * i, data.ArcadeVillageScore, names[i]);
            target.RegisterBulletHit();
            target.ForceDestroyImmediate();
            Assert.AreEqual(200L * (i + 1), data.ArcadeVillageScore, names[i]);
            var popup = AssertPopup("V obstacle", target.transform.position);
            popup.SetActive(false);
            Assert.IsNull(GameObject.Find("V obstacle(Clone)"), names[i]);

            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            target.GetComponent<ObstacleMover>().SendMessage("TriggerDestroyOrDespawn");
            Assert.AreEqual(200L * (i + 1), data.ArcadeVillageScore, names[i]);
            Assert.IsNull(GameObject.Find("V obstacle(Clone)"), names[i]);
        }

        var bombTarget = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/movingO/BigOfastMoving.prefab");
        Object.Instantiate(bombTarget).GetComponent<BulletObstacle>().ForceDestroyImmediate();
        Assert.AreEqual(1000L, data.ArcadeVillageScore);
        Assert.IsNotNull(GameObject.Find("V obstacle(Clone)"));
    }

    [UnityTest]
    public IEnumerator DestructionShowsMatchingRewardsAndQueuesTheDisplayedTotalOnce()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/GameData.prefab");
        GameData data = Object.Instantiate(prefab).GetComponent<GameData>();
        data.enabled = false;
        var villageRoot = new GameObject("Village");
        villageRoot.SetActive(false);
        var village = villageRoot.AddComponent<VillageManagement>();
        typeof(VillageManagement).GetField("autoSaveOnChange", Private).SetValue(village, false);
        typeof(VillageManagement).GetProperty("Instance").SetValue(null, village);

        var missed = new GameObject("Missed").AddComponent<Obstacle>();
        missed.TriggerDestroySequence(awardVillageScore: false);
        var gate = new GameObject("Gate", typeof(BoxCollider2D)) { tag = "Gate" };
        var collision = new GameObject("Collision", typeof(BoxCollider2D)).AddComponent<Monster>();
        collision.SendMessage("OnTriggerEnter2D", gate.GetComponent<Collider2D>());
        Assert.AreEqual(0L, data.ArcadeVillageScore);

        var escalator = new GameObject("Escalator", typeof(SpriteRenderer)).AddComponent<Escalator>();
        escalator.breakSprites = new Sprite[1];
        escalator.hitCount = 2;
        escalator.transform.position = Vector3.left;
        var hit = new GameObject("Attack", typeof(BoxCollider2D), typeof(Hitbox)).GetComponent<Collider2D>();
        escalator.SendMessage("OnTriggerEnter2D", hit);
        Assert.AreEqual(0L, data.ArcadeVillageScore);
        escalator.SendMessage("OnTriggerEnter2D", hit);
        escalator.SendMessage("OnTriggerEnter2D", hit);
        var escalatorPopup = AssertPopup("V escalator", Vector3.left);

        var monster = new GameObject("Monster", typeof(BoxCollider2D)).AddComponent<Monster>();
        monster.Hit(1, false);
        monster.Hit(1);
        var monsterPopup = AssertPopup("V monster", Vector3.zero);

        var obstacle = new GameObject("Obstacle").AddComponent<Obstacle>();
        obstacle.transform.position = Vector3.right;
        obstacle.Hit(1);
        obstacle.Hit(1);
        var obstaclePopup = AssertPopup("V obstacle", Vector3.right);
        Assert.AreEqual(320L, data.ArcadeVillageScore);
        var popups = new[] { escalatorPopup, monsterPopup, obstaclePopup };
        float started = Time.time;
        while (Time.time < started + 0.35f) yield return null;
        foreach (var popup in popups)
        {
            Assert.IsTrue(popup != null);
            Assert.Greater(popup.transform.position.y, 0f);
            Assert.That(popup.GetComponentInChildren<SpriteRenderer>().color.a, Is.InRange(0.01f, 0.99f));
        }
        while (Time.time < started + 0.55f) yield return null;
        foreach (var popup in popups) Assert.IsTrue(popup == null);

        var ui = new GameObject("Game over").AddComponent<GameOverUI>();
        var panel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/gameover UI.prefab");
        typeof(GameOverUI).GetField("panelPrefab", Private).SetValue(ui, panel.GetComponent<ArcadeGameOverPanel>());
        ui.Show();
        var result = Object.FindFirstObjectByType<ArcadeGameOverPanel>().transform.Find("village pos");
        Assert.AreEqual(": 320", result.GetComponentInChildren<TextMesh>().text);
        Assert.Greater(result.GetComponentInChildren<MeshRenderer>().bounds.min.x,
            result.parent.Find("village").GetComponent<SpriteRenderer>().bounds.max.x);
        var commit = typeof(GameData).GetMethod("AwardVillageArcadeRewardsOnce", Private);
        commit.Invoke(data, null);
        commit.Invoke(data, null);
        Assert.AreEqual(320L, village.SaveData.pendingArcadeVillageScore);
        Assert.AreEqual(0L, village.VillageScore);
    }

    private static GameObject AssertPopup(string name, Vector3 position)
    {
        var popup = GameObject.Find(name + "(Clone)");
        Assert.IsNotNull(popup, name);
        var sprite = popup.GetComponentInChildren<SpriteRenderer>();
        Assert.IsNotNull(sprite.sprite);
        Assert.AreEqual(position, sprite.transform.position);
        Assert.IsNull(popup.GetComponentInChildren<TMP_Text>(true));
        Assert.IsNull(popup.GetComponentInChildren<TextMesh>(true));
        return popup;
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        yield return new ExitPlayMode();
    }
}
#endif
