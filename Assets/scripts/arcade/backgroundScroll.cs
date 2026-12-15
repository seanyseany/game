using UnityEngine;

public class BackgroundScroller : MonoBehaviour
{
    [Header("Settings")]
    [Tooltip("베이스 스크롤 속도(px/sec)")]
    public float baseScrollSpeed = 0.2f;

    private MeshRenderer mr;

    void Awake()
    {
        mr = GetComponent<MeshRenderer>();
        if (mr == null)
            enabled = false;
    }

    void Update()
    {
        if (mr == null)
        {
            enabled = false;
            return;
        }

        float mult = GameData.Instance ? GameData.Instance.GetStageSpeedMult() : 1f;

        // ✅ 분노 모드 포함해서 스크롤 속도 변경
        Material material = mr.material;
        Vector2 ofs = material.mainTextureOffset;
        ofs.x += baseScrollSpeed * mult * Time.deltaTime;
        ofs.x = Mathf.Repeat(ofs.x, 1f);
        material.mainTextureOffset = ofs;
    }
}
