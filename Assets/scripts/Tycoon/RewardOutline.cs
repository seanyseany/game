using System.Collections.Generic;
using UnityEngine;

namespace Tycoon
{
    internal sealed class RewardOutline
    {
        private readonly List<(SpriteRenderer source, SpriteRenderer outline)> outlines =
            new List<(SpriteRenderer, SpriteRenderer)>();

        internal RewardOutline(IReadOnlyList<SpriteRenderer> sprites, string name)
        {
            if (sprites.Count == 0) return;

            var sortingOrders = new Dictionary<int, int>();
            Bounds bounds = sprites[0].bounds;
            foreach (SpriteRenderer sprite in sprites)
            {
                bounds.Encapsulate(sprite.bounds);
                int layer = sprite.sortingLayerID;
                if (!sortingOrders.TryGetValue(layer, out int order) || sprite.sortingOrder < order)
                    sortingOrders[layer] = sprite.sortingOrder;
            }

            var expansion = new Vector3(1.065f, 1.065f, 1f);
            foreach (SpriteRenderer sprite in sprites)
            {
                var glow = new GameObject(name);
                glow.layer = sprite.gameObject.layer;
                glow.transform.SetParent(sprite.transform, false);
                Vector3 center = sprite.transform.InverseTransformPoint(bounds.center);
                glow.transform.localPosition = center - Vector3.Scale(center, expansion);
                glow.transform.localScale = expansion;

                var outline = glow.AddComponent<SpriteRenderer>();
                outline.sharedMaterial = RewardGlow.Material;
                outline.sortingLayerID = sprite.sortingLayerID;
                outline.sortingOrder = sortingOrders[sprite.sortingLayerID] - 1;
                outlines.Add((sprite, outline));
            }
        }

        internal void Apply(float progress)
        {
            float glow = 1f - Mathf.SmoothStep(0f, 1f, progress);
            foreach (var (source, outline) in outlines)
            {
                if (source == null || outline == null) continue;
                outline.enabled = source.enabled;
                outline.sprite = source.sprite;
                outline.flipX = source.flipX;
                outline.flipY = source.flipY;
                outline.color = new Color(1f, .79f, .27f, glow * source.color.a);
            }
        }

        internal void Clear()
        {
            foreach (var (_, outline) in outlines)
                if (outline != null) DeliveryView.Remove(outline.gameObject);
        }
    }
}
