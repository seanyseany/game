using UnityEngine;

[DisallowMultipleComponent]
public sealed class VillageShopSelectionStyle : MonoBehaviour
{
    internal static readonly Color DefaultColor = new Color(1f, 0.18f, 0.16f, 0.65f);
    internal const float DefaultSharpness = 0.5f;
    internal static readonly Vector2 DefaultIconScale = new Vector2(1.1f, 1.2f);
    internal static readonly Vector2 DefaultListBoxScale = new Vector2(1.05f, 1.1f);

    [SerializeField, Tooltip("Shop 아이콘과 목록 선택 테두리의 색입니다. A 값으로 불투명도를 조절합니다.")]
    private Color selectionColor = DefaultColor;
    [SerializeField, Range(0f, 1f), Tooltip("값이 높을수록 선택 테두리의 가장자리가 선명합니다.")]
    private float edgeSharpness = DefaultSharpness;
    [SerializeField, Tooltip("카테고리 아이콘 선택 테두리 배율입니다. X는 가로, Y는 세로입니다.")]
    private Vector2 iconScale = DefaultIconScale;
    [SerializeField, Tooltip("목록 항목 선택 테두리 배율입니다. X는 가로, Y는 세로입니다.")]
    private Vector2 listBoxScale = DefaultListBoxScale;

    internal Color SelectionColor => selectionColor;
    internal float EdgeSharpness => Mathf.Clamp01(edgeSharpness);
    internal Vector2 IconScale => Vector2.Max(iconScale, new Vector2(0.01f, 0.01f));
    internal Vector2 ListBoxScale => Vector2.Max(listBoxScale, new Vector2(0.01f, 0.01f));
}
