using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

[AddComponentMenu("")]
public sealed class VillageTrainArrival : MonoBehaviour
{
    private const float TravelSpeed = 4f;
    private const float BrakingDistance = 1f;
    private const float UiRiseSeconds = .12f;
    private const float UiSettleSeconds = .16f;
    private Animator[] animators;
    private float[] animatorSpeeds;
    private ParticleSystem[] particles;
    private float[] particleSpeeds;
    private readonly List<(AnimationState state, float speed)> legacyAnimations = new List<(AnimationState, float)>();
    private readonly List<VillageResourceUI> resourceDisplays = new List<VillageResourceUI>();

    internal static bool PrepareScene(Scene scene, GameObject prefab, VillageManagement village, bool playArrival)
    {
        Transform start = null;
        Transform station = null;
        Transform end = null;
        var objects = new List<Transform>();
        GameObject[] roots = scene.GetRootGameObjects();
        foreach (GameObject root in roots)
        {
            root.GetComponentsInChildren(true, objects);
            foreach (Transform marker in objects)
            {
                string name = marker.name;
                if (!name.StartsWith("Village TRAIN", StringComparison.OrdinalIgnoreCase)) continue;
                name = name.Replace(" ", string.Empty);
                if (string.Equals(name, "VillageTRAINVariant", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "VillageTRAIN", StringComparison.OrdinalIgnoreCase)) marker.gameObject.SetActive(false);
                else if (string.Equals(name, "VillageTRAINstart", StringComparison.OrdinalIgnoreCase)) start = marker;
                else if (string.Equals(name, "VillageTRAINstation", StringComparison.OrdinalIgnoreCase)) station = marker;
                else if (string.Equals(name, "VillageTRAINend", StringComparison.OrdinalIgnoreCase)) end = marker;
            }
        }
        if (!playArrival) return true;
        if (prefab == null || start == null || station == null || end == null) return false;

        GameObject train = Instantiate(prefab, start.position, prefab.transform.rotation);
        SceneManager.MoveGameObjectToScene(train, scene);
        var arrival = train.AddComponent<VillageTrainArrival>();
        var rootDisplays = new List<VillageResourceUI>();
        foreach (GameObject root in roots)
        {
            root.GetComponentsInChildren(true, rootDisplays);
            arrival.resourceDisplays.AddRange(rootDisplays);
        }
        arrival.CacheAnimations();
        arrival.StartCoroutine(arrival.Run(station, end, village));
        return true;
    }

    private IEnumerator Run(Transform station, Transform end, VillageManagement village)
    {
        yield return TravelTo(station.position, true);
        SetAnimationSpeed(0f);
        yield return null;

        int oxygenBefore = village.CurrentOxygen;
        int energyBefore = village.CurrentEnergy;
        foreach (VillageResourceUI display in resourceDisplays)
            if (display != null) display.ShowTrainCount(0, 1f);
        village.ClaimArcadeResults();
        yield return CountResources(village.CurrentOxygen - oxygenBefore, village.CurrentEnergy - energyBefore);
        RestoreDisplays();

        SetAnimationSpeed(1f);
        yield return TravelTo(end.position, false);
        Destroy(gameObject);
    }

    private IEnumerator TravelTo(Vector3 destination, bool stopAtDestination)
    {
        bool horizontal = Mathf.Abs(transform.position.x - destination.x) > .001f;
        float updatedAt = Time.unscaledTime;
        while ((transform.position - destination).sqrMagnitude > .000001f)
        {
            float distance = horizontal
                ? Mathf.Abs(transform.position.x - destination.x)
                : Vector3.Distance(transform.position, destination);
            if (distance == 0f) distance = Vector3.Distance(transform.position, destination);
            float speedFactor = stopAtDestination ? Mathf.Sqrt(Mathf.Clamp01(distance / BrakingDistance)) : 1f;
            SetAnimationSpeed(speedFactor);
            float now = Time.unscaledTime;
            transform.position = Vector3.MoveTowards(transform.position, destination, TravelSpeed * speedFactor * (now - updatedAt));
            updatedAt = now;
            yield return null;
        }
        transform.position = destination;
    }

    private IEnumerator CountResources(int oxygen, int energy)
    {
        float oxygenSeconds = CountSeconds(oxygen);
        float energySeconds = CountSeconds(energy);
        float duration = Mathf.Max(oxygenSeconds, energySeconds);
        if (duration <= 0f) yield break;

        float started = Time.unscaledTime;
        for (float elapsed = 0f; elapsed < duration + UiSettleSeconds; elapsed = Time.unscaledTime - started)
        {
            foreach (VillageResourceUI display in resourceDisplays)
            {
                if (display == null) continue;
                bool isEnergy = display.DisplayedResource == VillageManagement.ResourceType.Energy;
                int amount = isEnergy ? energy : oxygen;
                float seconds = isEnergy ? energySeconds : oxygenSeconds;
                if (amount <= 0 || elapsed >= seconds + UiSettleSeconds)
                {
                    display.FinishTrainCount();
                    continue;
                }

                float progress = Mathf.Clamp01(elapsed / seconds);
                int remaining = amount - (int)Math.Floor(amount * (double)progress);
                float grow = Mathf.SmoothStep(0f, 1f, elapsed / UiRiseSeconds);
                float shrink = Mathf.SmoothStep(0f, 1f, (seconds + UiSettleSeconds - elapsed) / UiSettleSeconds);
                display.ShowTrainCount(remaining, 1f + .1f * Mathf.Min(grow, shrink));
            }
            yield return null;
        }
    }

    private static float CountSeconds(int amount)
    {
        if (amount <= 0) return 0f;
        if (amount <= 100) return 1f;
        return amount <= 200 ? 2f : 3f;
    }

    private void CacheAnimations()
    {
        animators = GetComponentsInChildren<Animator>(true);
        animatorSpeeds = new float[animators.Length];
        for (int i = 0; i < animators.Length; i++)
        {
            animatorSpeeds[i] = animators[i].speed;
            animators[i].updateMode = AnimatorUpdateMode.UnscaledTime;
        }

        particles = GetComponentsInChildren<ParticleSystem>(true);
        particleSpeeds = new float[particles.Length];
        for (int i = 0; i < particles.Length; i++)
        {
            var main = particles[i].main;
            particleSpeeds[i] = main.simulationSpeed;
            main.useUnscaledTime = true;
        }

        foreach (Animation animation in GetComponentsInChildren<Animation>(true))
            foreach (AnimationState state in animation) legacyAnimations.Add((state, state.speed));
    }

    private void SetAnimationSpeed(float speed)
    {
        for (int i = 0; i < animators.Length; i++)
            if (animators[i] != null) animators[i].speed = animatorSpeeds[i] * speed;
        for (int i = 0; i < particles.Length; i++)
        {
            if (particles[i] == null) continue;
            var main = particles[i].main;
            main.simulationSpeed = particleSpeeds[i] * speed;
        }
        foreach (var (state, originalSpeed) in legacyAnimations)
            if (state != null) state.speed = originalSpeed * speed;
    }

    private void OnDisable() => RestoreDisplays();

    private void RestoreDisplays()
    {
        foreach (VillageResourceUI display in resourceDisplays)
            if (display != null) display.FinishTrainCount();
    }
}
