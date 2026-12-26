using System.Collections.Generic;
using UnityEngine;

public class AnimatorAutoDespawn : MonoBehaviour
{
    private static readonly List<AnimatorClipInfo> CurrentClips = new List<AnimatorClipInfo>(2);

    [SerializeField] private Animator targetAnimator;
    [SerializeField] private bool usePool = true;
    [SerializeField] private string poolTag = "";
    [SerializeField] private float fallbackLifetime = 1f;

    private Playback playback;
    private int startFrame;
    private float despawnAt;
    private bool waitForPlayback;

    private void Awake()
    {
        if (targetAnimator == null)
            targetAnimator = GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true);
    }

    private void OnEnable()
    {
        startFrame = Time.frameCount;
        despawnAt = -1f;
        playback = default;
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

    private void LateUpdate()
    {
        if (Time.frameCount == startFrame) return;

        if (waitForPlayback && targetAnimator != null && targetAnimator.runtimeAnimatorController != null)
        {
            if (playback.Finished(targetAnimator, fallbackLifetime)) Despawn();
            return;
        }

        if (despawnAt < 0f)
            despawnAt = Time.time + Mathf.Max(0.01f, GetAnimationDuration());
        else if (Time.time >= despawnAt)
            Despawn();
    }

    // Keep progress on the pooled object instead of starting a pair of coroutines per effect.
    internal struct Playback
    {
        private float stalledFor;
        private float lastProgress;
        private int playbackState;

        internal bool Finished(Animator animator, float fallbackLifetime,
            AnimationClip expectedClip = null, int idleStateHash = 0)
        {
            if (RageTransformFreezeController.IsGameplayPauseActive) return false;
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
                return true;

            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
            if (playbackState == 0 && state.length > 0f && state.fullPathHash != idleStateHash &&
                (expectedClip == null || IsPlayingClip(animator, expectedClip)))
            {
                playbackState = state.fullPathHash;
                lastProgress = -1f;
            }

            if (playbackState != 0)
            {
                if (state.fullPathHash != playbackState || state.normalizedTime >= 1f)
                    return true;

                if (state.normalizedTime > lastProgress)
                {
                    lastProgress = state.normalizedTime;
                    stalledFor = 0f;
                    return false;
                }
            }

            stalledFor += Time.deltaTime;
            return stalledFor >= Mathf.Max(0.5f, fallbackLifetime);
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

        targetAnimator.GetCurrentAnimatorClipInfo(0, CurrentClips);
        AnimationClip clip = CurrentClips.Count > 0 ? CurrentClips[0].clip : null;
        CurrentClips.Clear();
        return clip != null ? clip.length : fallbackLifetime;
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
