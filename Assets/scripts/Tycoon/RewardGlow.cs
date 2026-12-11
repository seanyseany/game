using UnityEngine;
using UnityEngine.Rendering;

namespace Tycoon
{
    internal static class RewardGlow
    {
        private static Material material;

        internal static Material Material
        {
            get
            {
                if (material == null)
                    material = new Material(UnityEngine.Resources.Load<Shader>("RewardGlow"))
                    {
                        hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild
                    };
                return material;
            }
        }
    }

    internal sealed class RouletteBlockGlow
    {
        private static readonly int ColorProperty = Shader.PropertyToID("_Color");
        private readonly LineRenderer halo;
        private readonly LineRenderer core;
        private readonly MaterialPropertyBlock tint = new MaterialPropertyBlock();
        private readonly Rect border;
        private readonly float perimeter;
        private readonly float[] corners;
        private readonly Vector3[] points = new Vector3[6];
        private float lastOpacity = 1f;

        internal RouletteBlockGlow(BoxCollider2D surface)
        {
            var root = new GameObject("Match Border Glow");
            root.layer = surface.gameObject.layer;
            root.transform.SetParent(surface.transform, false);
            var sprite = surface.GetComponent<SpriteRenderer>();
            int layer = sprite != null ? sprite.sortingLayerID : 0;
            int order = sprite != null ? sprite.sortingOrder + 1 : 0;
            var size = surface.size;
            float side = Mathf.Min(size.x, size.y);
            var inset = new Vector2(size.x * .095f, size.y * .117f);
            border = new Rect(surface.offset - size * .5f + inset, size - inset * 2f);
            perimeter = 2f * (border.width + border.height);
            float stroke = side * .028f;
            corners = new[] { 0f, border.width, border.width + border.height, border.width * 2f + border.height };
            halo = CreateLine(root.transform, "Halo", layer, order, new Color(1f, .49f, .08f), .55f);
            core = CreateLine(root.transform, "Core", layer, order + 1, new Color(1f, .92f, .43f), 1f);
            halo.widthMultiplier = stroke * 2.6f;
            core.widthMultiplier = stroke;
        }

        internal void Render(float lapProgress, float appearanceProgress)
        {
            // Brighten along the top edge and fade out along the final left edge.
            float fadeIn = Mathf.Min(lapProgress, appearanceProgress) * perimeter / border.width;
            float fadeOut = (1f - lapProgress) * perimeter / border.height;
            float opacity = Mathf.Clamp01(Mathf.Min(fadeIn, fadeOut));
            if (opacity <= 0f)
            {
                Hide();
                return;
            }
            if (opacity != lastOpacity)
            {
                lastOpacity = opacity;
                tint.SetColor(ColorProperty, new Color(1f, 1f, 1f, opacity));
                halo.SetPropertyBlock(tint);
                core.SetPropertyBlock(tint);
            }

            float head = perimeter * (1f + lapProgress);
            float tail = Mathf.Max(perimeter, head - perimeter * .23f);
            int count = 0;
            points[count++] = PointOnBorder(tail);
            for (int lap = 0; lap < 2; lap++)
            {
                foreach (float corner in corners)
                {
                    float distance = lap * perimeter + corner;
                    if (distance > tail && distance < head) points[count++] = PointOnBorder(distance);
                }
            }
            points[count++] = PointOnBorder(head);

            halo.positionCount = core.positionCount = count;
            for (int i = 0; i < count; i++)
            {
                halo.SetPosition(i, points[i]);
                core.SetPosition(i, points[i]);
            }
            halo.enabled = core.enabled = true;
        }

        internal void Hide() => halo.enabled = core.enabled = false;

        private Vector3 PointOnBorder(float distance)
        {
            float edge = Mathf.Repeat(distance, perimeter);
            if (edge < border.width) return new Vector3(border.xMin + edge, border.yMax);
            edge -= border.width;
            if (edge < border.height) return new Vector3(border.xMax, border.yMax - edge);
            edge -= border.height;
            if (edge < border.width) return new Vector3(border.xMax - edge, border.yMin);
            return new Vector3(border.xMin, border.yMin + edge - border.width);
        }

        private static LineRenderer CreateLine(Transform parent, string name, int layer, int order, Color color, float alpha)
        {
            var obj = new GameObject(name);
            obj.layer = parent.gameObject.layer;
            obj.transform.SetParent(parent, false);
            var line = obj.AddComponent<LineRenderer>();
            line.enabled = false;
            line.useWorldSpace = false;
            line.alignment = LineAlignment.TransformZ;
            line.numCapVertices = 3;
            line.numCornerVertices = 3;
            line.sharedMaterial = RewardGlow.Material;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.sortingLayerID = layer;
            line.sortingOrder = order;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, .7f),
                new GradientColorKey(Color.Lerp(color, Color.white, .55f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(alpha * .45f, .45f),
                    new GradientAlphaKey(alpha, 1f) });
            line.colorGradient = gradient;
            return line;
        }
    }
}
