#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class TurretRefillPlayTests
{
    private int previousFramerate;

    private static IEnumerator WaitForUi(float seconds)
    {
        double end = Time.unscaledTimeAsDouble + seconds;
        while (Time.unscaledTimeAsDouble < end) yield return null;
    }

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        if (!Application.isPlaying) yield break;
        Time.captureFramerate = previousFramerate;
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator TurretButtonChargesOnceAndFillsGaugeGraduallyWithinTwoSeconds()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        previousFramerate = Time.captureFramerate;
        Time.captureFramerate = 60;
        var root = new GameObject("Test village");
        root.SetActive(false);
        var village = root.AddComponent<VillageManagement>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(VillageManagement).GetField("loaded", flags).SetValue(village, true);
        typeof(VillageManagement).GetField("autoSaveOnChange", flags).SetValue(village, false);
        root.SetActive(true);
        yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/Village.unity",
            new LoadSceneParameters(LoadSceneMode.Single));
        var turret = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Village/TURRET1.prefab")).GetComponent<Turret>();
        turret.transform.position = (Vector2)Camera.main.transform.position;
        yield return null;
        var ui = TurretUI.Instance;
        var settings = new SerializedObject(ui);
        var panel = (GameObject)settings.FindProperty("panel").objectReferenceValue;
        Assert.IsFalse(panel.activeSelf);
        Vector3 fullScale = panel.transform.localScale;
        var slot = new GameObject("Turret slot", typeof(BoxCollider2D)).AddComponent<TurretImplementation>();
        turret.transform.SetParent(slot.transform);
        Assert.AreSame(turret, slot.CurrentTurret);
        var artwork = panel.transform.Find("button").GetComponent<SpriteRenderer>();
        Assert.IsNull(panel.GetComponentInChildren<Animator>(true));
        var restingArtwork = artwork.sprite;
        Assert.IsNotNull(restingArtwork);
        turret.ApplyLevel(1, false);
        var slider = turret.GetComponentInChildren<Slider>();
        foreach (float missing in new[] { .5f, 1f })
        {
            turret.ApplySavedState(1, Mathf.RoundToInt((1f - missing) * turret.AmmoCapacity), turret.AmmoCapacity);
            village.SetCurrentOxygen(0);
            typeof(TurretImplementation).GetMethod("OpenTurretUI", flags).Invoke(slot, null);
            float initialScale = panel.transform.localScale.x;
            yield return WaitForUi(.06f);
            Assert.Greater(panel.transform.localScale.x, initialScale);
            Assert.Less(panel.transform.localScale.x, fullScale.x);
            yield return WaitForUi(.15f);
            Assert.AreEqual(fullScale, panel.transform.localScale);
            var buttons = panel.GetComponentsInChildren<Button>();
            Assert.AreEqual(1, buttons.Length);
            Assert.IsTrue(buttons[0].interactable);
            Assert.IsTrue(artwork.enabled && artwork.gameObject.activeInHierarchy);
            Assert.IsTrue(panel.activeInHierarchy);
            Assert.AreSame(restingArtwork, artwork.sprite);
            var text = panel.GetComponentInChildren<TMP_Text>();
            int cost = turret.GetFullAmmoRefillPrice();
            text.ForceMeshUpdate();
            Assert.AreEqual($"O2 {cost}", text.GetParsedText());
            var characters = text.textInfo.characterInfo;
            Assert.AreEqual(text.fontSize, characters[0].pointSize, .01f);
            Assert.AreEqual(text.fontSize, characters[1].pointSize, .01f);
            for (int i = 3; i < text.textInfo.characterCount; i++)
                Assert.AreEqual(text.fontSize * .9f, characters[i].pointSize, .01f);
            if (missing < 1f) Assert.AreEqual(Color.white, text.color);
            Assert.IsFalse(text.raycastTarget);
            Assert.Less(Vector3.Distance(panel.transform.Find("txt pos").position, text.transform.position), .001f);

            int beforeAmmo = turret.AmmoCurrent;
            ui.Refresh();
            float restingX = panel.transform.position.x;
            buttons[0].OnPointerClick(new PointerEventData(EventSystem.current));
            Assert.AreNotEqual(restingX, panel.transform.position.x);
            Assert.IsTrue(panel.activeSelf);
            Assert.AreEqual(beforeAmmo, turret.AmmoCurrent);
            Assert.AreEqual(0, village.CurrentOxygen);
            yield return WaitForUi(.3f);
            // Compare against the unshaken placement at the current camera and anchor.
            Assert.IsTrue(panel.activeSelf);
            ui.Refresh();
            float settledX = panel.transform.position.x;
            ui.Open(slot, turret);
            Assert.AreEqual(settledX, panel.transform.position.x, .001f);

            // Reopening halfway through a close should reverse from the current size.
            ui.Close();
            yield return WaitForUi(.05f);
            Vector3 midway = panel.transform.localScale;
            Assert.Less(midway.x, fullScale.x);
            ui.Open(slot, turret);
            Assert.AreEqual(midway, panel.transform.localScale);
            yield return WaitForUi(.2f);
            Assert.AreEqual(fullScale, panel.transform.localScale);
            Assert.IsTrue(buttons[0].targetGraphic.raycastTarget);

            settings.FindProperty("priceFontSize").floatValue = 32f;
            settings.FindProperty("priceColor").colorValue = Color.red;
            settings.ApplyModifiedPropertiesWithoutUndo();
            village.SetCurrentOxygen(100);
            ui.Refresh();
            Assert.AreEqual(32f, text.fontSize);
            Assert.AreEqual(Color.red, text.color);
            Canvas.ForceUpdateCanvases();
            // The bullet is part of the left half of the button sprite.
            Vector3 bulletPosition = artwork.bounds.center - Vector3.right * (artwork.bounds.extents.x * 0.5f);
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = Camera.main.WorldToScreenPoint(missing < 1f ? bulletPosition : text.transform.position)
            };
            var hits = new List<RaycastResult>();
            typeof(Tycoon.DeliveryRuntime).GetMethod("Press", flags)
                .Invoke(Tycoon.DeliveryRuntime.Current, new object[] { pointer.position, -1 });
            Assert.IsTrue(panel.activeInHierarchy);
            EventSystem.current.RaycastAll(pointer, hits);
            Assert.IsNotEmpty(hits, $"Tap at {pointer.position}, button at {Camera.main.WorldToScreenPoint(buttons[0].transform.position)}, screen {Camera.main.pixelRect}");
            float initialFill = slider.value;
            double startedAt = Time.unscaledTimeAsDouble;
            Assert.AreSame(buttons[0].gameObject, ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, pointer,
                ExecuteEvents.pointerClickHandler));
            Assert.AreEqual(turret.AmmoCapacity, turret.AmmoCurrent);
            Assert.IsFalse(buttons[0].interactable);
            Assert.IsFalse(buttons[0].targetGraphic.raycastTarget);
            buttons[0].onClick.Invoke();
            Assert.AreEqual(100 - cost, village.CurrentOxygen);
            Assert.AreEqual(initialFill, slider.value);
            Assert.AreSame(restingArtwork, artwork.sprite);
            Assert.IsFalse(System.Array.Exists(turret.GetComponentsInChildren<Transform>(),
                child => child.name == "Refill Visual" || child.name == "Refill Outline"));
            yield return WaitForUi(.05f);
            Assert.IsTrue(panel.activeSelf);
            Assert.Less(panel.transform.localScale.x, fullScale.x);
            Assert.Greater(panel.transform.localScale.x, initialScale);
            yield return WaitForUi(.12f);
            Assert.IsFalse(panel.activeSelf);

            // Closing the button must not interrupt the gauge on the turret.
            double duration = 2.0 * missing;
            while (Time.unscaledTimeAsDouble - startedAt < duration / 2)
                yield return null;
            Assert.AreEqual(initialFill + missing / 2f, slider.value, .03f);
            while (Time.unscaledTimeAsDouble - startedAt < duration)
                yield return null;
            yield return null; // Let LateUpdate render the frame at the deadline.
            Assert.AreEqual(1f, slider.value);

            typeof(TurretImplementation).GetMethod("OpenTurretUI", flags).Invoke(slot, null);
            yield return WaitForUi(.2f);
            Assert.IsTrue(panel.activeInHierarchy);
            Assert.IsFalse(buttons[0].interactable);
            text.ForceMeshUpdate();
            Assert.AreEqual("O2 0", text.GetParsedText());
            buttons[0].OnPointerClick(new PointerEventData(EventSystem.current));
            Assert.AreEqual(100 - cost, village.CurrentOxygen);
            ui.Close();
            yield return WaitForUi(.15f);
        }
    }
}
#endif
