#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using UnityEngine.Rendering;

internal static class RuntimeRenderingDebugger
{
    // Stop URP from registering its touch and keyboard shortcuts after the first scene loads.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void DisableOverlay()
    {
        DebugManager.instance.enableRuntimeUI = false;
    }
}
#endif
