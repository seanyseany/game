using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class AnimatorAutoDespawn : MonoBehaviour
{
    private static readonly List<AnimatorClipInfo> CurrentClips = new List<AnimatorClipInfo>(2);

    [SerializeField] private Animator targetAnimator;
    [SerializeField] private bool usePool = true;
    [SerializeField] private string poolTag = "";
    [SerializeField] private float fallbackLifetime = 1f;

    private Coroutine despawnRoutine;
    private bool waitForPlayback;

    private void Awake()
    {
        if (targetAnimator == null)
            targetAnimator = GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true);
    }

    private void OnEnable()
    {
        if (despawnRoutine != null)
            StopCoroutine(despawnRoutine);

        despawnRoutine = StartCoroutine(CoDespawnAfterAnimation());
    }

    private void OnDisable()
    {
        if (despawnRoutine != null)
        {
            StopCoroutine(despawnRoutine);
            despawnRoutine = null;
        }
    }

    public void ConfigurePooling(bool enablePool, string tag)
    {
        usePool = enablePool;
        poolTag = tag;
    }

    internal void WaitForPlaybackCompletion()
    {
        waitForPlayback = true;
        ResumeIfStalled(targetAnimator);
    }

    internal static void ResumeIfStalled(Animator animator)
    {
        if (animator != null && animator.speed <= 0f && !RageTransformFreezeController.IsGameplayPauseActive)
            animator.speed = 1f;
    }

    private IEnumerator CoDespawnAfterAnimation()
    {
        yield return null;

        if (waitForPlayback && targetAnimator != null && targetAnimator.runtimeAnimatorController != null)
            yield return WaitForAnimationToFinish(targetAnimator, fallbackLifetime);
        else
        {
            yield return new WaitForSeconds(Mathf.Max(0.01f, GetAnimationDuration()));
        }

        despawnRoutine = null;
        Despawn();
    }

    internal static IEnumerator WaitForAnimationToFinish(Animator animator, float fallbackLifetime,
        AnimationClip expectedClip = null, int idleStateHash = 0)
    {
        float stallLimit = Mathf.Max(0.5f, fallbackLifetime);
        float stalledFor = 0f;
        float lastProgress = -1f;
        int playbackState = 0;

        while (stalledFor < stallLimit)
        {
            yield return null;
            if (RageTransformFreezeController.IsGameplayPauseActive)
                continue;

            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
                yield break;

            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
            if (playbackState == 0 && state.length > 0f && state.fullPathHash != idleStateHash &&
                (expectedClip == null || IsPlayingClip(animator, expectedClip)))
                playbackState = state.fullPathHash;

            if (playbackState != 0)
            {
                if (state.fullPathHash != playbackState || state.normalizedTime >= 1f)
                    yield break;

                if (state.normalizedTime > lastProgress)
                {
                    lastProgress = state.normalizedTime;
                    stalledFor = 0f;
                    continue;
                }
            }

            stalledFor += Time.deltaTime;
        }
    }

    private static bool IsPlayingClip(Animator animator, AnimationClip expectedClip)
    {
        animator.GetCurrentAnimatorClipInfo(0, CurrentClips);
        bool found = false;
        foreach (AnimatorClipInfo clip in CurrentClips)
        {
            if (clip.clip == expectedClip)
            {
                found = true;
                break;
            }
        }
        CurrentClips.Clear();
        return found;
    }

    private float GetAnimationDuration()
    {
        if (targetAnimator == null)
            return fallbackLifetime;

        AnimatorClipInfo[] clips = targetAnimator.GetCurrentAnimatorClipInfo(0);
        if (clips != null && clips.Length > 0 && clips[0].clip != null)
            return clips[0].clip.length;

        return fallbackLifetime;
    }

    private void Despawn()
    {
        if (usePool && ObjectPool.Instance != null && !string.IsNullOrEmpty(poolTag) && ObjectPool.Instance.HasPool(poolTag))
        {
            ObjectPool.Instance.ReturnToPool(poolTag, gameObject);
            return;
        }

        gameObject.SetActive(false);
    }
}
