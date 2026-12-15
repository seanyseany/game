using UnityEngine;

[AddComponentMenu("Arcade/Obstacle Wiggling Control")]
[DisallowMultipleComponent]
[RequireComponent(typeof(obstacleWiggling))]
public sealed class ObstacleWigglingControl : MonoBehaviour
{
    [SerializeField, Tooltip("비워 두면 장애물의 상위 Mover를 자동으로 사용합니다.")]
    private Mover moverOverride;

    internal float GetSpeedMultiplier(Mover automaticMover)
    {
        if (!isActiveAndEnabled)
            return 1f;

        return CalculateSpeedMultiplier(moverOverride != null ? moverOverride : automaticMover);
    }

    internal static Mover FindMover(Transform obstacle)
    {
        for (Transform current = obstacle; current != null; current = current.parent)
        {
            if (current.TryGetComponent(out Mover mover) && !mover.inheritParentPhaseScroll)
                return mover;
        }

        return null;
    }

    internal static float CalculateSpeedMultiplier(Mover mover)
    {
        if (mover == null)
            return 1f;
        if (!mover.isActiveAndEnabled)
            return 0f;

        float currentSpeed = Mathf.Abs(mover.ScrollSpeed);
        if (currentSpeed == 0f)
            return 0f;

        float normalSpeed = Mathf.Abs(mover.NormalScrollSpeed);
        return normalSpeed > 0f ? currentSpeed / normalSpeed : 1f;
    }
}
