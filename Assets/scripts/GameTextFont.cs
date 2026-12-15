using TMPro;
using UnityEngine;

internal static class GameTextFont
{
    internal static Font ForLegacyText
    {
        get
        {
            Font font = TMP_Settings.instance != null ? TMP_Settings.defaultFontAsset?.sourceFontFile : null;
            return font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }
}
