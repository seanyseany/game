using UnityEngine;
using UnityEngine.UI;

public sealed class OvalImage : Image
{
    private const int Segments = 48;

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        if (overrideSprite != null)
        {
            base.OnPopulateMesh(mesh);
            return;
        }

        mesh.Clear();
        Rect rect = GetPixelAdjustedRect();
        Vector2 center = rect.center;
        Vector2 radii = rect.size * 0.5f;
        Color32 tint = color;
        mesh.AddVert(center, tint, Vector2.zero);

        for (int i = 0; i < Segments; i++)
        {
            float angle = -2f * Mathf.PI * i / Segments;
            var offset = new Vector2(Mathf.Cos(angle) * radii.x, Mathf.Sin(angle) * radii.y);
            mesh.AddVert(center + offset, tint, Vector2.zero);
            mesh.AddTriangle(0, i + 1, (i + 1) % Segments + 1);
        }
    }
}
