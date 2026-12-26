#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class ItemBossTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string PrefabPath = "Assets/Prefabs/Arcade/itemBoss.prefab";
    private static readonly Vector3[] Positions = { new Vector3(10f, 3f), new Vector3(10f, 0f), new Vector3(10f, -3f) };
    private GameData data;
    private SimulationMode2D previousSimulationMode;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        previousSimulationMode = Physics2D.simulationMode;
        data = new GameObject("Game data").AddComponent<GameData>();
        data.enabled = false;
        new GameObject("Object pool").AddComponent<ObjectPool>();
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        Physics2D.simulationMode = previousSimulationMode;
        if (Application.isPlaying)
            yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator WavesFollowTheConfiguredIntervalAndStopBeforeRageEnds()
    {
        const float interval = 2.5f;
        const float stopBeforeEnd = 5f;
        ItemBossSpawner spawner = CreateSpawner(LoadPrefab());
        typeof(ItemBossSpawner).GetField("spawnInterval", Private).SetValue(spawner, interval);
        typeof(ItemBossSpawner).GetField("stopBeforeRageEnd", Private).SetValue(spawner, stopBeforeEnd);
        FieldInfo nextSpawnTime = typeof(ItemBossSpawner).GetField("nextSpawnTime", Private);
        MethodInfo update = typeof(ItemBossSpawner).GetMethod("Update", Private);
        yield return null;
        Assert.That(Bosses(), Is.Empty);

        data.ActivateRageMode(15f);
        update.Invoke(spawner, null);
        ItemBoss[] firstWave = Bosses();
        Assert.That(firstWave.Length, Is.InRange(2, 3));
        Assert.That(firstWave.Select(boss => boss.transform.position), Is.Unique.And.SubsetOf(Positions));
        Assert.That(nextSpawnTime.GetValue(spawner), Is.EqualTo(Time.time + interval));

        update.Invoke(spawner, null);
        Assert.That(Bosses(), Is.EquivalentTo(firstWave));

        nextSpawnTime.SetValue(spawner, Time.time);
        update.Invoke(spawner, null);
        ItemBoss[] activeBosses = Bosses();
        Assert.That(firstWave, Is.SubsetOf(activeBosses));
        Assert.That(activeBosses.Length - firstWave.Length, Is.InRange(2, 3));
        Assert.That(activeBosses.Except(firstWave).Select(boss => boss.transform.position), Is.Unique.And.SubsetOf(Positions));

        typeof(GameData).GetField("rageEndTime", Private).SetValue(data, Time.time + stopBeforeEnd - 0.1f);
        nextSpawnTime.SetValue(spawner, Time.time);
        update.Invoke(spawner, null);
        Assert.That(Bosses(), Is.EquivalentTo(activeBosses));

        typeof(GameData).GetMethod("ResetUIAndObjects", Private).Invoke(data, null);
        update.Invoke(spawner, null);
        Assert.That(Bosses(), Is.Empty);

        data.ActivateRageMode(15f);
        update.Invoke(spawner, null);
        Assert.That(Bosses().Length, Is.InRange(2, 3));
    }

    [UnityTest]
    public IEnumerator StageBossBlocksTheCurrentRageFromSpawningAnyWaves()
    {
        var manager = new GameObject("Stage manager").AddComponent<StageManager>();
        var stageBoss = new GameObject("Active stage boss");
        typeof(StageManager).GetField("activeBoss", Private).SetValue(manager, stageBoss);
        CreateSpawner(LoadPrefab());
        yield return null;

        Assert.That(manager.HasActiveBoss, Is.True);
        data.ActivateRageMode(15f);
        yield return null;
        Assert.That(Bosses(), Is.Empty);

        stageBoss.SetActive(false);
        yield return null;
        Assert.That(Bosses(), Is.Empty, "Defeating the stage boss should not start the suppressed rage's waves.");

        data.ActivateRageMode(15f);
        stageBoss.SetActive(true);
        yield return null;
        Assert.That(Bosses(), Is.Empty, "A stage boss that appears before the first wave must also block it.");

        stageBoss.SetActive(false);
        data.ActivateRageMode(15f);
        yield return null;
        Assert.That(Bosses().Length, Is.InRange(2, 3));
    }

    [UnityTest]
    public IEnumerator RepeatedSurfaceContactsKeepTheBossMovingAtABoundedSpeed()
    {
        ItemBoss boss = Object.Instantiate(LoadPrefab());
        boss.verticalSpeed = 3f;
        boss.bounceFactor = 2f;
        boss.Reinit();
        var floor = new GameObject("Floor", typeof(BoxCollider2D)) { tag = "floor" };
        var ceiling = new GameObject("Ceiling", typeof(BoxCollider2D)) { tag = "ceiling" };
        floor.transform.position = Vector3.down * 4f;
        ceiling.transform.position = Vector3.up * 4f;
        Physics2D.SyncTransforms();
        FieldInfo movement = typeof(ObstacleMover).GetField("moveDir", Private);

        for (int i = 0; i < 150; i++)
        {
            GameObject surface = i % 2 == 0 ? ceiling : floor;
            boss.SendMessage("OnTriggerEnter2D", surface.GetComponent<Collider2D>());
        }

        Vector2 velocity = (Vector2)movement.GetValue(boss);
        Assert.That(velocity.y, Is.EqualTo(6f));
        Assert.That(velocity.x, Is.EqualTo(boss.horizontalSpeed));
        FieldInfo stretch = typeof(ObstacleMover).GetField("stretchRoutine", Private);
        object upBounce = stretch.GetValue(boss);
        Assert.That(upBounce, Is.Not.Null);
        boss.SendMessage("OnTriggerEnter2D", floor.GetComponent<Collider2D>());
        Assert.That(stretch.GetValue(boss), Is.SameAs(upBounce));

        float startX = boss.transform.position.x;
        float deadline = Time.time + 0.05f;
        while (Time.time < deadline)
            yield return null;
        Assert.That(boss.transform.position.x, Is.LessThan(startX));
    }

    [UnityTest]
    public IEnumerator CollectedOxygenReusesTheSamePooledInstance()
    {
        var template = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/O2-3.prefab");
        Assert.That(template, Is.Not.Null);
        ObjectPool pool = ObjectPool.Instance;
        const string poolTag = "Oxygen drop";
        pool.RegisterPool(poolTag, template, 1);
        GameObject first = pool.SpawnFromPool(poolTag, Vector3.zero, Quaternion.identity);
        GameObject active = first;
        Sprite idleSprite = template.GetComponent<SpriteRenderer>().sprite;

        for (int i = 0; i < 5; i++)
        {
            Animator animator = active.GetComponent<Animator>();
            O2 oxygen = active.GetComponent<O2>();
            Assert.That(animator.enabled, Is.False);
            Assert.That(active.GetComponent<SpriteRenderer>().sprite, Is.SameAs(idleSprite));
            if (i == 0)
            {
                foreach (string field in new[] { "level1Sprite", "level2Sprite", "level3Sprite" })
                    typeof(O2).GetField(field, Private).SetValue(oxygen, null);
            }
            oxygen.Collect();
            Assert.That(animator.enabled, Is.True);
            Assert.That(active.activeSelf, Is.True);
            if (i == 0)
            {
                animator.speed = 0.25f;
                float originalClipDeadline = Time.time + 0.45f;
                while (Time.time < originalClipDeadline)
                    yield return null;
                Assert.That(active.activeSelf, Is.True, "A slow destruction animation must finish before pool return.");
                animator.speed = 1f;
            }
            float deadline = Time.time + 1f;
            while (active.activeSelf && Time.time < deadline)
                yield return null;
            Assert.That(active.activeSelf, Is.False);
            active = pool.SpawnFromPool(poolTag, Vector3.one, Quaternion.identity);
            Assert.That(active, Is.SameAs(first));
        }
    }

    [UnityTest]
    public IEnumerator BackgroundWithNoMeshRendererDoesNotKeepUpdating()
    {
        var background = new GameObject("Background", typeof(SpriteRenderer), typeof(BackgroundScroller));
        yield return null;
        Assert.That(background.GetComponent<BackgroundScroller>().enabled, Is.False);
    }

    [UnityTest]
    public IEnumerator PlayerFiveRageSmokeHitsOncePerAttackAndDefeatReleasesAllOxygenDrops()
    {
        const int lives = 15;
        const int dropCount = 10;
        data.selectedPlayerType = 5;
        Physics2D.simulationMode = SimulationMode2D.Script;
        Vector3 defeatPosition = new Vector3(11f, 1f, 0f);
        ItemBoss boss = Object.Instantiate(LoadPrefab(), defeatPosition, Quaternion.identity);
        typeof(ItemBoss).GetField("livesByPlayer", Private).SetValue(boss, new[] { 25, 10, 8, 6, lives });
        GameObject oxygen = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/O2-3.prefab");
        typeof(ItemBoss).GetField("itemPrefabs", Private).SetValue(boss, Enumerable.Repeat(oxygen, dropCount).ToArray());
        boss.Reinit();

        Player hero = CreateRagePlayer(5);
        FieldInfo remainingLives = typeof(ItemBoss).GetField("remainingLives", Private);
        MethodInfo groundAttack = typeof(Player).GetMethod("P5_GroundAttack", Private);
        MethodInfo land = typeof(Player).GetMethod("P5_Land", Private);
        Assert.That(remainingLives.GetValue(boss), Is.EqualTo(lives));

        for (int attack = 1; attack <= lives; attack++)
        {
            Assert.That(((IEnumerator)groundAttack.Invoke(hero, null)).MoveNext(), Is.True);
            Hitbox smoke = Object.FindObjectsByType<Hitbox>(FindObjectsSortMode.None).Single(hitbox => hitbox.Owner == hero);
            var area = smoke.GetComponent<PolygonCollider2D>();
            Assert.That(area, Is.Not.Null);
            boss.SendMessage("OnTriggerEnter2D", area);

            Assert.That(((IEnumerator)land.Invoke(hero, new object[] { false, false })).MoveNext(), Is.True);
            Assert.That(Object.FindObjectsByType<Hitbox>(FindObjectsSortMode.None).Where(hitbox => hitbox.Owner == hero),
                Is.EquivalentTo(new[] { smoke }));
            if (boss.gameObject.activeSelf)
                boss.SendMessage("OnTriggerEnter2D", area);
            Assert.That(remainingLives.GetValue(boss), Is.EqualTo(lives - attack), $"Attack {attack}");
            Assert.That(boss.gameObject.activeSelf, Is.EqualTo(attack < lives));

            hero.StopAllCoroutines();
            Assert.That(ObjectPool.Instance.TryReturnActive(smoke.gameObject), Is.True);
        }

        ItemBossDrop[] drops = Object.FindObjectsByType<ItemBossDrop>(FindObjectsSortMode.None);
        Assert.That(drops, Has.Length.EqualTo(dropCount));
        Assert.That(drops.Select(drop => drop.transform.position), Is.All.EqualTo(defeatPosition));
        Collider2D[] pickups = drops.Select(drop => drop.GetComponent<Collider2D>()).ToArray();
        Assert.That(pickups.All(collider => !collider.enabled), Is.True);
        GameData.OnRageStart?.Invoke();

        float deadline = Time.time + 0.7f;
        while (Time.time < deadline && pickups.Any(collider => !collider.enabled))
            yield return null;

        Assert.That(drops.All(drop => drop.gameObject.activeSelf), Is.True);
        Assert.That(pickups.All(collider => collider.enabled), Is.True);
        float[] dropX = drops.Select(drop => drop.transform.position.x).OrderBy(x => x).ToArray();
        for (int i = 1; i < dropX.Length; i++)
            Assert.That(dropX[i] - dropX[i - 1], Is.GreaterThan(0.75f));
    }

    [UnityTest]
    public IEnumerator PlayerOneThroughFourUseOneDamagePerAttackAcrossTheirEffects()
    {
        Physics2D.simulationMode = SimulationMode2D.Script;
        var template = new GameObject("Rage effect template", typeof(BoxCollider2D), typeof(ZigzagLightning));
        template.transform.position = Vector3.up * 100f;
        string[] routines = { "P1_GroundAttack", "P2_RageAttack", "P3_RageAttack", "P4_RageAttack" };
        FieldInfo remainingLives = typeof(ItemBoss).GetField("remainingLives", Private);

        for (int playerType = 1; playerType <= routines.Length; playerType++)
        {
            data.selectedPlayerType = playerType;
            Player hero = CreateRagePlayer(playerType);
            hero.p2RageLaserPrefab = hero.p4RageLightningPrefab = template;
            hero.p4Emitter = hero.transform;
            typeof(Player).GetField("lastGroundTag", Private).SetValue(hero, "floor");
            var boss = Object.Instantiate(LoadPrefab(), Vector3.right * 11f, Quaternion.identity);
            int initialLives = (int)remainingLives.GetValue(boss);
            MethodInfo attackRoutine = typeof(Player).GetMethod(routines[playerType - 1], Private);
            int previousAttackId = 0;

            for (int attack = 1; attack <= 2; attack++)
            {
                ((IEnumerator)attackRoutine.Invoke(hero, null)).MoveNext();
                if (playerType == 3)
                    ((IEnumerator)typeof(Player).GetMethod("P3_Land", Private).Invoke(hero, null)).MoveNext();

                Hitbox[] hitboxes = Object.FindObjectsByType<Hitbox>(FindObjectsSortMode.None)
                    .Where(hitbox => hitbox.Owner == hero).ToArray();
                ZigzagLightning[] effects = Object.FindObjectsByType<ZigzagLightning>(FindObjectsSortMode.None)
                    .Where(effect => effect.Owner == hero).ToArray();
                var sources = hitboxes.Cast<MonoBehaviour>().Concat(effects).ToArray();
                Assert.That(sources, Is.Not.Empty, $"Player {playerType}");
                int[] attackIds = sources.Select(source => (int)source.GetType()
                    .GetProperty("ItemBossAttackId", Private).GetValue(source)).Distinct().ToArray();
                Assert.That(attackIds, Has.Length.EqualTo(1));
                Assert.That(attackIds[0], Is.GreaterThan(previousAttackId));
                previousAttackId = attackIds[0];
                foreach (MonoBehaviour source in sources)
                    boss.SendMessage("OnTriggerEnter2D", source.GetComponent<Collider2D>());
                Assert.That(remainingLives.GetValue(boss), Is.EqualTo(initialLives - attack), $"Player {playerType}");

                hero.StopAllCoroutines();
                foreach (Hitbox hitbox in hitboxes)
                    hitbox.DespawnNow();
                foreach (ZigzagLightning effect in effects)
                {
                    effect.DespawnNow();
                    effect.gameObject.SetActive(false);
                }
            }

            Object.DestroyImmediate(hero.gameObject);
            Object.DestroyImmediate(boss.gameObject);
        }

        yield break;
    }

    [UnityTest]
    public IEnumerator PlayerThreeRageEdgeColliderHitsInsideItsPrefabRange()
    {
        Physics2D.simulationMode = SimulationMode2D.Script;
        FieldInfo remainingLives = typeof(ItemBoss).GetField("remainingLives", Private);
        data.selectedPlayerType = 3;
        Player hero = CreateRagePlayer(3);
        var inside = Object.Instantiate(LoadPrefab(), new Vector3(7f, 0.5f), Quaternion.identity);
        var outside = Object.Instantiate(LoadPrefab(), Vector3.right * 22f, Quaternion.identity);
        int initialLives = (int)remainingLives.GetValue(inside);
        ((IEnumerator)typeof(Player).GetMethod("P3_RageAttack", Private).Invoke(hero, null)).MoveNext();

        EdgeCollider2D edge = Object.FindObjectsByType<ZigzagLightning>(FindObjectsSortMode.None)
            .Single(effect => effect.Owner == hero).GetComponent<EdgeCollider2D>();
        Assert.That(edge, Is.Not.Null);
        Assert.That(edge.enabled, Is.True);
        SimulateContact();
        Assert.That(remainingLives.GetValue(inside), Is.EqualTo(initialLives - 1));
        Assert.That(remainingLives.GetValue(outside), Is.EqualTo(initialLives));
        yield break;
    }

    [UnityTest]
    public IEnumerator PlayerOneGroundAndStompOnlyHitWithinTheRageSmokeArea()
    {
        Physics2D.simulationMode = SimulationMode2D.Script;
        data.selectedPlayerType = 1;
        Player hero = CreateRagePlayer(1);
        ObjectPool.Instance.RegisterPool(hero.rage1SmokePoolTag, hero.rage1SmokePrefab, 1);
        FieldInfo remainingLives = typeof(ItemBoss).GetField("remainingLives", Private);
        FieldInfo grounded = typeof(Player).GetField("isGrounded", Private);
        var prefab = LoadPrefab();
        var inside = Object.Instantiate(prefab);
        var above = Object.Instantiate(prefab);
        var beyond = Object.Instantiate(prefab);
        foreach (ItemBoss boss in new[] { inside, above, beyond })
            boss.GetComponent<CircleCollider2D>().radius = 0.1f;
        int initialLives = (int)remainingLives.GetValue(inside);
        Hitbox previousSmoke = null;

        foreach (bool stomp in new[] { false, true })
        {
            if (stomp)
            {
                grounded.SetValue(hero, false);
                ((IEnumerator)typeof(Player).GetMethod("P1_AirStomp", Private).Invoke(hero, null)).MoveNext();
                grounded.SetValue(hero, true);
                ((IEnumerator)typeof(Player).GetMethod("P1_Land", Private).Invoke(hero, new object[] { true })).MoveNext();
            }
            else
            {
                ((IEnumerator)typeof(Player).GetMethod("P1_GroundAttack", Private).Invoke(hero, null)).MoveNext();
            }

            Hitbox smoke = Object.FindObjectsByType<Hitbox>(FindObjectsSortMode.None).Single(hitbox => hitbox.Owner == hero);
            if (stomp)
                Assert.That(smoke, Is.SameAs(previousSmoke));
            var area = smoke.GetComponent<PolygonCollider2D>();
            Assert.That(smoke.name, Is.EqualTo("rage1Smoke(Clone)"));
            Assert.That(area, Is.Not.Null);
            Assert.That(area.isTrigger, Is.True);
            var authoredArea = hero.rage1SmokePrefab.GetComponent<PolygonCollider2D>();
            Assert.That(area.GetPath(0), Is.EqualTo(authoredArea.GetPath(0)));
            Assert.That(area.transform.localScale, Is.EqualTo(authoredArea.transform.localScale));

            inside.transform.position = area.transform.TransformPoint(new Vector2(8.65f, 2.5f));
            above.transform.position = area.transform.TransformPoint(new Vector2(6.0f, 2.5f));
            beyond.transform.position = area.transform.TransformPoint(new Vector2(10.1f, 1f));
            var step = new GameObject("Escalator inside the smoke", typeof(BoxCollider2D), typeof(Escalator));
            step.GetComponent<BoxCollider2D>().size = Vector2.one * 0.15f;
            step.GetComponent<Escalator>().breakSprites = System.Array.Empty<Sprite>();
            step.transform.position = area.transform.TransformPoint(new Vector2(5.1f, 0.9f));

            SimulateContact();
            SimulateContact();
            Assert.That(remainingLives.GetValue(inside), Is.EqualTo(initialLives - (stomp ? 2 : 1)));
            Assert.That(remainingLives.GetValue(above), Is.EqualTo(initialLives));
            Assert.That(remainingLives.GetValue(beyond), Is.EqualTo(initialLives));
            Assert.That(step.GetComponent<Escalator>().IsBreaking, Is.True);

            float deadline = Time.realtimeSinceStartup + 0.5f;
            while (area.enabled && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(smoke.gameObject.activeInHierarchy, Is.True);
            Assert.That(area.enabled, Is.False);
            Assert.That(ObjectPool.Instance.TryReturnActive(smoke.gameObject), Is.True);
            previousSmoke = smoke;
        }
    }

    [UnityTest]
    public IEnumerator PlayerFiveGroundAndStompDamageInsideTheAuthoredRageSmokeOutline()
    {
        Physics2D.simulationMode = SimulationMode2D.Script;
        data.selectedPlayerType = 5;
        Player hero = CreateRagePlayer(5);
        ItemBoss prefab = LoadPrefab();
        var target = Object.Instantiate(prefab);
        var boundary = Object.Instantiate(prefab);
        var outside = Object.Instantiate(prefab);
        target.GetComponent<CircleCollider2D>().radius = 0.15f;
        boundary.GetComponent<CircleCollider2D>().radius = 0.15f;
        outside.GetComponent<CircleCollider2D>().radius = 0.15f;
        FieldInfo remainingLives = typeof(ItemBoss).GetField("remainingLives", Private);
        int initialLives = (int)remainingLives.GetValue(target);
        var authoredArea = hero.rageAttackSmokePrefab.GetComponent<PolygonCollider2D>();

        foreach (bool stomp in new[] { false, true })
        {
            if (stomp)
            {
                var grounded = typeof(Player).GetField("isGrounded", Private);
                grounded.SetValue(hero, false);
                ((IEnumerator)typeof(Player).GetMethod("P5_AirStomp", Private).Invoke(hero, null)).MoveNext();
                grounded.SetValue(hero, true);
                ((IEnumerator)typeof(Player).GetMethod("P5_Land", Private)
                    .Invoke(hero, new object[] { true, true })).MoveNext();
            }
            else
            {
                ((IEnumerator)typeof(Player).GetMethod("P5_GroundAttack", Private).Invoke(hero, null)).MoveNext();
            }

            Hitbox smoke = Object.FindObjectsByType<Hitbox>(FindObjectsSortMode.None).Single(hitbox => hitbox.Owner == hero);
            var area = smoke.GetComponent<PolygonCollider2D>();
            Assert.That(smoke.name, Is.EqualTo("RageAttackSmoke(Clone)"));
            Assert.That(area, Is.Not.Null);
            Assert.That(area.isTrigger, Is.True);
            Assert.That(area.transform.localScale, Is.EqualTo(authoredArea.transform.localScale));
            Assert.That(area.points, Is.EqualTo(authoredArea.points));
            Assert.That(area.offset, Is.EqualTo(authoredArea.offset));

            target.transform.position = area.transform.TransformPoint(new Vector2(1.4f, 1.2f));
            Vector2[] points = authoredArea.GetPath(0);
            boundary.transform.position = area.transform.TransformPoint((points[0] + points[1]) * 0.5f + area.offset);
            outside.transform.position = area.transform.TransformPoint(new Vector2(0f, 2.4f));
            SimulateContact();
            Assert.That(remainingLives.GetValue(target), Is.EqualTo(initialLives - (stomp ? 2 : 1)));
            Assert.That(remainingLives.GetValue(boundary), Is.EqualTo(initialLives - (stomp ? 2 : 1)));
            Assert.That(remainingLives.GetValue(outside), Is.EqualTo(initialLives));
            Assert.That(ObjectPool.Instance.TryReturnActive(smoke.gameObject), Is.True);
        }

        yield break;
    }

    [UnityTest]
    public IEnumerator MixedDropListSpawnsEachEntryAndRewardsScrollWhenTheStageStops()
    {
        const string arcadePrefabs = "Assets/Prefabs/Arcade/";
        GameObject oxygen = AssetDatabase.LoadAssetAtPath<GameObject>(arcadePrefabs + "O2-3.prefab");
        GameObject mana = AssetDatabase.LoadAssetAtPath<GameObject>(arcadePrefabs + "itemBossMana.prefab");
        GameObject holyManaPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(arcadePrefabs + "holyMana.prefab");
        Assert.That(new[] { oxygen, mana, holyManaPrefab }, Is.All.Not.Null);

        data.selectedPlayerType = 1;
        Vector3 defeatPosition = new Vector3(4f, 1f, 0f);
        ItemBoss boss = Object.Instantiate(LoadPrefab(), defeatPosition, Quaternion.identity);
        typeof(ItemBoss).GetField("livesByPlayer", Private).SetValue(boss, new[] { 1 });
        typeof(ItemBoss).GetField("itemPrefabs", Private).SetValue(boss, new[] { oxygen, mana, null, holyManaPrefab, oxygen });
        boss.Reinit();

        var playerObject = new GameObject("Attack owner");
        playerObject.SetActive(false);
        Player owner = playerObject.AddComponent<Player>();
        typeof(Player).GetField("isRageMode", Private).SetValue(owner, true);
        Hitbox hitbox = CreateHitbox(owner, defeatPosition);
        boss.SendMessage("OnTriggerEnter2D", hitbox.GetComponent<Collider2D>());

        ItemBossDrop[] drops = Object.FindObjectsByType<ItemBossDrop>(FindObjectsSortMode.None);
        Assert.That(drops, Has.Length.EqualTo(4));
        Assert.That(drops.Count(drop => drop.GetComponent<O2>() != null), Is.EqualTo(2));
        Assert.That(drops.Count(drop => drop.GetComponent<Mana>() != null), Is.EqualTo(1));
        Assert.That(drops.Count(drop => drop.GetComponent<holyMana>() != null), Is.EqualTo(1));
        Assert.That(drops.Select(drop => drop.transform.position), Is.All.EqualTo(defeatPosition));

        data.stageSpeedMult = 0f;
        float releaseEnd = Time.time + 0.35f;
        while (Time.time < releaseEnd)
            yield return null;

        float[] xPositions = drops.Select(drop => drop.transform.position.x).ToArray();
        float sampleEnd = Time.time + 0.1f;
        while (Time.time < sampleEnd)
            yield return null;

        for (int i = 0; i < drops.Length; i++)
            Assert.That(drops[i].transform.position.x, Is.LessThan(xPositions[i]));

        drops.Select(drop => drop.GetComponent<Mana>()).Single(item => item != null).Collect();
        drops.Select(drop => drop.GetComponent<holyMana>()).Single(item => item != null).Collect();
        foreach (ItemBossDrop drop in drops.Where(drop => drop.GetComponent<O2>() != null))
            drop.transform.position = Vector3.left * 24f;

        float returnDeadline = Time.time + 1f;
        while (drops.Any(drop => drop.gameObject.activeSelf) && Time.time < returnDeadline)
            yield return null;
        Assert.That(drops.All(drop => !drop.gameObject.activeSelf), Is.True);
        Assert.That(drops.All(drop => drop.transform.parent == ObjectPool.Instance.transform), Is.True);
    }

    [UnityTest]
    public IEnumerator TwoWavesReusePrewarmedOxygenWithoutRageSubscriptions()
    {
        var template = LoadPrefab();
        var pool = ObjectPool.Instance;
        typeof(ItemBoss).GetMethod("PreparePools", Private).Invoke(template, new object[] { pool });
        var available = pool.GetComponentsInChildren<ItemBossDrop>(true);
        var parts = pool.GetComponentsInChildren<AnimatorAutoDespawn>(true);
        var half = typeof(ItemBoss).GetMethod("SpawnDestroyParts", Private);
        var defeat = typeof(ItemBoss).GetMethod("Defeat", Private);
        var handlers = GameData.OnRageStart;

        for (int wave = 0; wave < 2; wave++)
        {
            foreach (Vector3 position in Positions)
            {
                var boss = Object.Instantiate(template, position, Quaternion.identity);
                half.Invoke(boss, new object[] { pool, true });
                defeat.Invoke(boss, null);
            }
            var activeParts = Object.FindObjectsByType<AnimatorAutoDespawn>(FindObjectsSortMode.None);
            Assert.That(activeParts, Is.SubsetOf(parts));
            foreach (var part in activeParts) Assert.IsTrue(pool.TryReturnActive(part.gameObject));
        }

        var drops = Object.FindObjectsByType<ItemBossDrop>(FindObjectsSortMode.None);
        Assert.That(drops.Length, Is.EqualTo(2 * Positions.Length));
        Assert.That(drops, Is.SubsetOf(available));
        Assert.That(GameData.OnRageStart, Is.SameAs(handlers));
        var pickups = drops.SelectMany(drop => drop.GetComponentsInChildren<O2>()).ToArray();
        Assert.IsNotEmpty(pickups);
        GameData.OnRageStart?.Invoke();
        Assert.That(pickups.All(pickup => !pickup.GetComponent<Animator>().enabled), Is.True);
        foreach (var drop in drops) Assert.IsTrue(pool.TryReturnActive(drop.gameObject));
        yield break;
    }

    [UnityTest]
    public IEnumerator OxygenGroupWaitsForEachPickupAndRestoresEverySpriteWhenReused()
    {
        const string arcadePrefabs = "Assets/Prefabs/Arcade/";
        GameObject groupPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(arcadePrefabs + "O2s.prefab");
        int pickupCount = groupPrefab.GetComponentsInChildren<O2>().Length;
        GameObject oxygenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(arcadePrefabs + "O2-3.prefab");
        Sprite idleSprite = oxygenPrefab.GetComponent<SpriteRenderer>().sprite;
        Assert.That(idleSprite, Is.Not.Null);
        foreach (string field in new[] { "level1Sprite", "level2Sprite", "level3Sprite" })
            Assert.That(typeof(O2).GetField(field, Private).GetValue(oxygenPrefab.GetComponent<O2>()), Is.SameAs(idleSprite));

        ItemBossDrop firstGroup = null;
        for (int spawn = 0; spawn < 2; spawn++)
        {
            ItemBoss boss = Object.Instantiate(LoadPrefab(), new Vector3(5f, 0f, 0f), Quaternion.identity);
            typeof(ItemBoss).GetField("itemPrefabs", Private).SetValue(boss, new[] { groupPrefab });
            typeof(ItemBoss).GetMethod("Defeat", Private).Invoke(boss, null);

            ItemBossDrop group = Object.FindFirstObjectByType<ItemBossDrop>();
            Assert.That(group, Is.Not.Null);
            if (spawn == 0)
                firstGroup = group;
            else
                Assert.That(group, Is.SameAs(firstGroup));

            O2[] oxygen = group.GetComponentsInChildren<O2>();
            Assert.That(oxygen, Has.Length.EqualTo(pickupCount));
            foreach (O2 pickup in oxygen)
            {
                var sprite = pickup.GetComponent<SpriteRenderer>();
                Assert.That(sprite.enabled, Is.True);
                Assert.That(sprite.sprite, Is.SameAs(idleSprite));
                Assert.That(sprite.color.a, Is.EqualTo(1f));
                Assert.That(pickup.GetComponent<Animator>().enabled, Is.False);
            }

            Rigidbody2D spinningBody = oxygen[1].GetComponent<Rigidbody2D>();
            Assert.That(spinningBody.freezeRotation, Is.False);
            spinningBody.rotation = 120f;
            spinningBody.angularVelocity = 360f;

            oxygen[0].Collect();
            oxygen[1].Collect();
            Assert.That(spinningBody.rotation, Is.Zero);
            Assert.That(spinningBody.angularVelocity, Is.Zero);
            Assert.That(spinningBody.freezeRotation, Is.True);
            Animator slowAnimator = oxygen[1].GetComponent<Animator>();
            slowAnimator.speed = 0.25f;
            float firstDeadline = Time.time + 0.9f;
            while (oxygen[0].gameObject.activeInHierarchy && Time.time < firstDeadline)
                yield return null;

            Assert.That(oxygen[0].gameObject.activeSelf, Is.False);
            Assert.That(group.gameObject.activeSelf, Is.True);
            Assert.That(oxygen[1].gameObject.activeInHierarchy, Is.True);
            Assert.That(Quaternion.Angle(spinningBody.transform.rotation, Quaternion.identity), Is.LessThan(0.01f));
            Assert.That(oxygen.Skip(2).All(item => item.GetComponent<SpriteRenderer>().sprite == idleSprite &&
                item.gameObject.activeInHierarchy), Is.True);

            slowAnimator.speed = 1f;
            foreach (O2 pickup in oxygen.Skip(2))
                pickup.Collect();
            group.transform.position = Vector3.left * 24f;
            yield return null;
            Assert.That(group.gameObject.activeSelf, Is.True, "Offscreen cleanup must let the active animations finish.");

            float returnDeadline = Time.time + 1f;
            while (group.gameObject.activeSelf && Time.time < returnDeadline)
                yield return null;

            Assert.That(group.gameObject.activeSelf, Is.False);
            Assert.That(group.transform.parent, Is.EqualTo(ObjectPool.Instance.transform));
        }
    }

    [UnityTest]
    public IEnumerator OxygenBodiesBounceOnTheFloorAndResetTheirPosesWhenReused()
    {
        Physics2D.simulationMode = SimulationMode2D.Script;
        var floor = new GameObject("Floor", typeof(BoxCollider2D)) { tag = "floor" };
        floor.transform.position = new Vector3(0f, -1.5f, 0f);
        floor.GetComponent<BoxCollider2D>().size = new Vector2(40f, 1f);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/O2s.prefab");
        int bodyCount = prefab.GetComponentsInChildren<Rigidbody2D>().Length;
        MethodInfo defeat = typeof(ItemBoss).GetMethod("Defeat", Private);
        ItemBossDrop firstDrop = null;
        Vector3[] initialPositions = null;

        for (int spawn = 0; spawn < 2; spawn++)
        {
            Vector3 position = Vector3.up * (3f + spawn);
            ItemBoss boss = Object.Instantiate(LoadPrefab(), position, Quaternion.identity);
            typeof(ItemBoss).GetField("itemPrefabs", Private).SetValue(boss, new[] { prefab });
            defeat.Invoke(boss, null);

            ItemBossDrop drop = Object.FindFirstObjectByType<ItemBossDrop>();
            Rigidbody2D[] bodies = drop.GetComponentsInChildren<Rigidbody2D>();
            Assert.That(bodies, Has.Length.EqualTo(bodyCount));
            Assert.That(bodies.All(body => body.linearVelocity == Vector2.zero), Is.True);
            int oxygenLayer = LayerMask.NameToLayer("ItemBossOxygen");
            Assert.That(oxygenLayer, Is.GreaterThanOrEqualTo(0));
            Assert.That(bodies.All(body => body.gameObject.layer == oxygenLayer), Is.True);
            Assert.That(Physics2D.GetIgnoreLayerCollision(oxygenLayer, oxygenLayer), Is.True);
            Assert.That(Physics2D.GetIgnoreLayerCollision(oxygenLayer, floor.layer), Is.False);
            Assert.That(LoadPrefab().GetComponent<Collider2D>().excludeLayers.value & (1 << oxygenLayer),
                Is.EqualTo(1 << oxygenLayer));

            if (spawn == 1)
            {
                Assert.That(drop, Is.SameAs(firstDrop));
                Assert.That(bodies.Select(body => body.transform.localPosition), Is.EqualTo(initialPositions));
                SimulateContact();
                Assert.That(bodies.All(body => body.linearVelocity.y < 0f), Is.True);
                break;
            }

            firstDrop = drop;
            initialPositions = bodies.Select(body => body.transform.localPosition).ToArray();
            Collider2D[] colliders = drop.GetComponentsInChildren<Collider2D>();
            Assert.That(colliders.Count(collider => collider.isTrigger && !collider.enabled), Is.EqualTo(bodyCount));
            var bounce = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>("Assets/Prefabs/Arcade/O2sBounce.physicsMaterial2D");
            Assert.That(bounce.bounciness, Is.GreaterThan(0f));
            Assert.That(colliders.Count(collider => !collider.isTrigger && collider.enabled &&
                collider.sharedMaterial == bounce), Is.EqualTo(bodyCount));

            Rigidbody2D lowest = bodies.OrderBy(body => body.position.y).First();
            bool bounced = false;
            for (int step = 0; step < 100; step++)
            {
                drop.SendMessage("FixedUpdate");
                SimulateContact();
                bounced |= lowest.linearVelocity.y > 0.5f;
            }
            Assert.That(bounced, Is.True, "The floor must reverse a falling oxygen body's vertical velocity.");
            Assert.That(bodies.All(body => body.position.y > -1f), Is.True);
            Assert.That(colliders.Where(collider => collider.isTrigger).All(collider => collider.enabled), Is.True);
            Assert.That(ObjectPool.Instance.TryReturnActive(drop.gameObject), Is.True);
        }

        yield break;
    }

    [UnityTest]
    public IEnumerator BossAndStandaloneRewardsReturnToPoolAtEachDespawnBoundary()
    {
        ObjectPool pool = ObjectPool.Instance;
        ItemBoss prefab = LoadPrefab();
        const string bossTag = "Boundary test bosses";
        pool.RegisterPool(bossTag, prefab.gameObject, 1);
        GameObject liveBoss = pool.SpawnFromPool(bossTag, Vector3.left * 13f, Quaternion.identity);
        liveBoss.GetComponent<ItemBoss>().Reinit();
        liveBoss.SendMessage("Update");
        Assert.IsTrue(liveBoss.activeSelf);
        Assert.IsTrue(pool.TryReturnActive(liveBoss));

        var positions = new[] { Vector3.left * 24f, Vector3.down * 10f, Vector3.up * 10f };
        foreach (Vector3 position in positions)
        {
            GameObject boss = pool.SpawnFromPool(bossTag, position, Quaternion.identity);
            boss.GetComponent<ItemBoss>().Reinit();
            boss.SendMessage("Update");
            Assert.That(boss.activeSelf, Is.False, $"Boss spawned at {position}");
            Assert.That(boss.transform.parent, Is.EqualTo(pool.transform));
        }

        ItemBoss source = Object.Instantiate(prefab);
        var mana = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/itemBossMana.prefab");
        typeof(ItemBoss).GetField("itemPrefabs", Private).SetValue(source, new[] { mana, mana, mana });
        typeof(ItemBoss).GetMethod("Defeat", Private).Invoke(source, null);
        ItemBossDrop[] drops = Object.FindObjectsByType<ItemBossDrop>(FindObjectsSortMode.None);
        Assert.That(drops, Has.Length.EqualTo(positions.Length));
        drops[0].transform.position = Vector3.left * 12f;
        drops[0].SendMessage("Update");
        Assert.IsTrue(drops[0].gameObject.activeSelf);
        positions[0] = Vector3.left * 13f;
        for (int i = 0; i < drops.Length; i++)
        {
            drops[i].transform.position = positions[i];
            drops[i].SendMessage("Update");
            Assert.That(drops[i].gameObject.activeSelf, Is.False);
            Assert.That(drops[i].transform.parent, Is.EqualTo(pool.transform));
        }

        yield break;
    }

    [UnityTest]
    public IEnumerator OxygenGroupHidesOnlyMembersThatLeaveTheDespawnBounds()
    {
        ItemBoss boss = Object.Instantiate(LoadPrefab(), Vector3.right * 4f, Quaternion.identity);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/O2s.prefab");
        typeof(ItemBoss).GetField("itemPrefabs", Private).SetValue(boss, new[] { prefab });
        typeof(ItemBoss).GetMethod("Defeat", Private).Invoke(boss, null);
        var drop = Object.FindFirstObjectByType<ItemBossDrop>();
        Rigidbody2D[] bodies = drop.GetComponentsInChildren<Rigidbody2D>();
        Assert.That(bodies.Length, Is.GreaterThan(3));

        bodies[0].transform.position = Vector3.left * 13f;
        bodies[1].transform.position = Vector3.down * 9f;
        bodies[2].transform.position = Vector3.up * 9f;
        bodies[3].transform.position = Vector3.left * 12.99f;
        drop.SendMessage("Update");

        Assert.That(bodies.Take(3).All(body => !body.gameObject.activeSelf), Is.True);
        Assert.That(bodies.Skip(3).All(body => body.gameObject.activeInHierarchy), Is.True);
        foreach (Rigidbody2D body in bodies.Skip(3))
            body.transform.position = Vector3.left * 13.01f;
        drop.SendMessage("Update");
        Assert.That(drop.gameObject.activeSelf, Is.False);
        Assert.That(drop.transform.parent, Is.EqualTo(ObjectPool.Instance.transform));

        yield break;
    }

    [UnityTest]
    public IEnumerator StalledPartAnimationReturnsToThePool()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/itemBossDestroyParts.prefab");
        ObjectPool pool = ObjectPool.Instance;
        const string poolTag = "Stalled part";
        pool.RegisterPool(poolTag, prefab, 1);
        GameObject part = pool.SpawnFromPool(poolTag, Vector3.zero, Quaternion.identity);
        Animator animator = part.GetComponent<Animator>();
        var despawn = part.GetComponent<AnimatorAutoDespawn>();
        despawn.ConfigurePooling(true, poolTag);
        typeof(AnimatorAutoDespawn).GetField("fallbackLifetime", Private).SetValue(despawn, 0.5f);
        MethodInfo waitForPlayback = typeof(AnimatorAutoDespawn).GetMethod("WaitForPlaybackCompletion", Private);
        waitForPlayback.Invoke(despawn, null);
        animator.speed = 0f;

        float deadline = Time.time + 0.9f;
        while (part.activeSelf && Time.time < deadline)
            yield return null;

        Assert.That(part.activeSelf, Is.False);
        Assert.That(pool.SpawnFromPool(poolTag, Vector3.zero, Quaternion.identity), Is.SameAs(part));
        waitForPlayback.Invoke(despawn, null);
        Assert.That(animator.speed, Is.EqualTo(1f));
    }

    [UnityTest]
    public IEnumerator RageHitsDamageAndBounceAndPoolTheBodyPartsAndDrops()
    {
        ItemBoss prefab = LoadPrefab();
        ItemBoss configured = Object.Instantiate(prefab, Vector3.up * 100f, Quaternion.identity);
        configured.gameObject.SetActive(false);
        typeof(ItemBoss).GetField("livesByPlayer", Private).SetValue(configured, new[] { 7, 3, 5, 6, 8 });
        GameObject dropPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/itemBossMana.prefab");
        typeof(ItemBoss).GetField("itemPrefabs", Private).SetValue(configured, new[] { dropPrefab, dropPrefab, dropPrefab });
        data.selectedPlayerType = 2;
        CreateSpawner(configured);
        data.ActivateRageMode(15f);
        float spawnDeadline = Time.time + 1f;
        while (Bosses().Length == 0 && Time.time < spawnDeadline)
            yield return null;

        ItemBoss[] bosses = Bosses();
        Assert.That(bosses, Is.Not.Empty);
        ItemBoss boss = bosses[0];
        FieldInfo remainingLives = typeof(ItemBoss).GetField("remainingLives", Private);
        Assert.That(remainingLives.GetValue(boss), Is.EqualTo(3));
        var body = boss.GetComponent<SpriteRenderer>();
        Sprite fullSprite = body.sprite;
        Sprite halfSprite = (Sprite)typeof(ItemBoss).GetField("halfHealthSprite", Private).GetValue(boss);
        Assert.That(fullSprite, Is.Not.Null);
        Assert.That(halfSprite, Is.Not.Null);
        Assert.That(boss.ReactToMachineGunBullet(), Is.False);

        var playerObject = new GameObject("Attack owner");
        playerObject.SetActive(false);
        Player owner = playerObject.AddComponent<Player>();
        var rage = typeof(Player).GetField("isRageMode", Private);
        Physics2D.simulationMode = SimulationMode2D.Script;

        FieldInfo movement = typeof(ObstacleMover).GetField("moveDir", Private);
        FieldInfo bounce = typeof(ObstacleMover).GetField("stretchRoutine", Private);
        Hitbox normal = CreateHitbox(owner, boss.transform.position);
        SimulateContact();
        Assert.That(remainingLives.GetValue(boss), Is.EqualTo(3));
        Assert.That(bounce.GetValue(boss), Is.Not.Null);
        normal.gameObject.SetActive(false);
        boss.Reinit();

        rage.SetValue(owner, true);
        var markers = (Transform[])typeof(ItemBoss).GetField("destroyPartsPositions", Private).GetValue(boss);
        Vector3[] defeatPartsPositions = markers.Select(marker => marker.position).ToArray();
        float bounceSpeed = Mathf.Abs(boss.verticalSpeed) * boss.bounceFactor;
        Hitbox firstHit = CreateHitbox(owner, boss.transform.position + Vector3.up * 0.5f);
        SimulateContact();
        Assert.That(remainingLives.GetValue(boss), Is.EqualTo(2));
        Assert.That(body.sprite, Is.SameAs(fullSprite));
        Assert.That(body.color.g, Is.LessThan(1f));
        Assert.That(Object.FindObjectsByType<AnimatorAutoDespawn>(FindObjectsSortMode.None), Is.Empty);
        Vector2 downwardBounce = new Vector2(boss.horizontalSpeed, -bounceSpeed);
        Assert.That(movement.GetValue(boss), Is.EqualTo(downwardBounce));
        var firstStretch = (Coroutine)bounce.GetValue(boss);
        Assert.That(firstStretch, Is.Not.Null);
        boss.SendMessage("OnTriggerEnter2D", firstHit.GetComponent<Collider2D>());
        Assert.That(remainingLives.GetValue(boss), Is.EqualTo(2));
        Assert.That(movement.GetValue(boss), Is.EqualTo(downwardBounce));
        Assert.That(bounce.GetValue(boss), Is.SameAs(firstStretch));
        firstHit.gameObject.SetActive(false);

        var lightning = new GameObject("Rage attack", typeof(BoxCollider2D), typeof(ZigzagLightning)).GetComponent<ZigzagLightning>();
        lightning.transform.position = boss.transform.position + Vector3.down * 0.5f;
        lightning.SetOwner(owner);
        Vector3[] halfHealthPositions = markers.Select(marker => marker.position).ToArray();
        SimulateContact();
        Assert.That(remainingLives.GetValue(boss), Is.EqualTo(1));
        Assert.That(body.sprite, Is.SameAs(halfSprite));
        AnimatorAutoDespawn[] halfHealthParts = Object.FindObjectsByType<AnimatorAutoDespawn>(FindObjectsSortMode.None);
        Vector3[] spawnedPositions = halfHealthParts.Select(part => part.transform.position).ToArray();
        Assert.That(spawnedPositions.Length, Is.EqualTo(2));
        Assert.That(spawnedPositions, Is.Unique);
        Assert.That(spawnedPositions, Is.SubsetOf(halfHealthPositions));
        Assert.That(Object.FindObjectsByType<ItemBossDrop>(FindObjectsSortMode.None), Is.Empty);
        Assert.That(movement.GetValue(boss), Is.EqualTo(new Vector2(boss.horizontalSpeed, bounceSpeed)));
        Assert.That(bounce.GetValue(boss), Is.Not.Null.And.Not.SameAs(firstStretch));
        lightning.gameObject.SetActive(false);

        Vector3 defeatPosition = boss.transform.position;
        CreateHitbox(owner, defeatPosition);
        float contactTime = Time.time;
        SimulateContact();
        Assert.That(boss.GetComponent<Collider2D>().enabled, Is.False);
        Assert.That(boss.gameObject.activeSelf, Is.False);
        Assert.That(boss.transform.parent, Is.EqualTo(ObjectPool.Instance.transform));
        var defeatParts = Object.FindObjectsByType<AnimatorAutoDespawn>(FindObjectsSortMode.None).Except(halfHealthParts);
        Assert.That(defeatParts.Select(part => part.transform.position), Is.EquivalentTo(defeatPartsPositions));
        Assert.That(defeatPartsPositions.Length, Is.EqualTo(5));
        ItemBossDrop[] items = Object.FindObjectsByType<ItemBossDrop>(FindObjectsSortMode.None);
        Assert.That(items.Length, Is.EqualTo(3));
        foreach (ItemBossDrop item in items)
        {
            Assert.That(item.GetComponent<Mana>(), Is.Not.Null);
            Assert.That(item.transform.position, Is.EqualTo(defeatPosition));
            item.transform.position = Vector3.left * 24f;
        }

        while (Time.time < contactTime + 0.6f)
            yield return null;
        Assert.That(items.All(item => !item.gameObject.activeSelf), Is.True);
        Assert.That(Object.FindObjectsByType<AnimatorAutoDespawn>(FindObjectsSortMode.None), Is.Empty);
    }

    private static ItemBoss LoadPrefab()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        Assert.That(prefab, Is.Not.Null);
        Assert.That(prefab.GetComponent<ItemBoss>(), Is.Not.Null);
        return prefab.GetComponent<ItemBoss>();
    }

    private static Player CreateRagePlayer(int playerType)
    {
        var go = new GameObject($"Player {playerType}", typeof(Rigidbody2D), typeof(BoxCollider2D), typeof(Animator));
        go.GetComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
        var controller = new AnimatorController();
        controller.AddLayer("Base Layer");
        foreach (string state in new[] { "Walk", "Jump", "Still", "Die", "Hurt", "Attack", "Flyattack", "Land" })
        {
            controller.AddParameter(state, AnimatorControllerParameterType.Trigger);
            controller.layers[0].stateMachine.AddState("Base " + state);
        }
        go.GetComponent<Animator>().runtimeAnimatorController = controller;
        var hero = go.AddComponent<Player>();
        hero.enabled = false;
        if (playerType == 1)
        {
            hero.p1RageHitboxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/Rage Hitbox P1.prefab");
            hero.rage1SmokePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/rage1Smoke.prefab");
            typeof(Player).GetField("lastGroundTag", Private).SetValue(hero, "floor");
        }
        if (playerType == 3)
        {
            hero.p3RageLandingHitboxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/Rage Landing Hitbox P3.prefab");
            hero.rage3SmokePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/rage3Smoke.prefab");
        }
        if (playerType == 5)
        {
            hero.rageAttackSmokePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Arcade/RageAttackSmoke.prefab");
            typeof(Player).GetField("lastGroundTag", Private).SetValue(hero, "floor");
        }
        typeof(Player).GetField("isGrounded", Private).SetValue(hero, true);
        typeof(Player).GetField("isRageMode", Private).SetValue(hero, true);
        typeof(Player).GetField("stats", Private).SetValue(hero, StatsManager.GetPlayerStats(playerType, 1));
        return hero;
    }

    private static ItemBossSpawner CreateSpawner(ItemBoss prefab)
    {
        var spawner = new GameObject("Item boss spawner").AddComponent<ItemBossSpawner>();
        typeof(ItemBossSpawner).GetField("itemBossPrefab", Private).SetValue(spawner, prefab);
        typeof(ItemBossSpawner).GetField("worldPositions", Private).SetValue(spawner, Positions);
        return spawner;
    }

    private static ItemBoss[] Bosses() => Object.FindObjectsByType<ItemBoss>(FindObjectsSortMode.None);

    private static void SimulateContact()
    {
        Physics2D.SyncTransforms();
        Assert.That(Physics2D.Simulate(Time.fixedDeltaTime), Is.True);
    }

    private static Hitbox CreateHitbox(Player owner, Vector3 position)
    {
        var target = new GameObject("Player attack", typeof(BoxCollider2D), typeof(Hitbox));
        target.transform.position = position;
        target.GetComponent<BoxCollider2D>().isTrigger = true;
        var attack = target.GetComponent<Hitbox>();
        attack.SetAutoDespawnOnEnable(false);
        attack.SetOwner(owner);
        return attack;
    }
}
#endif
