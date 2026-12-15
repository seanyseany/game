using System.Collections.Generic;
using UnityEngine;

namespace Tycoon
{
    internal sealed class BuildingDeliveryVisual
    {
        private readonly struct Artwork
        {
            internal readonly Transform transform;
            internal readonly Vector3 scale;
            internal readonly Vector3 position;
            internal readonly Vector3 pivot;

            internal Artwork(Transform transform, Vector3 worldPivot)
            {
                this.transform = transform;
                scale = transform.localScale;
                position = transform.localPosition;
                pivot = transform.parent != null ? transform.parent.InverseTransformPoint(worldPivot) : worldPivot;
            }
        }

        private readonly List<Artwork> artwork = new List<Artwork>(2);
        private readonly RewardOutline outline;

        internal BuildingDeliveryVisual(Vector3 pivot, GameObject levelOne, GameObject levelTwo)
        {
            var sprites = new List<SpriteRenderer>();
            AddArtwork(levelOne, pivot, sprites);
            if (levelTwo != null && (levelOne == null || !levelTwo.transform.IsChildOf(levelOne.transform)))
                AddArtwork(levelTwo, pivot, sprites);
            outline = new RewardOutline(sprites, "Delivery Outline");
        }

        private void AddArtwork(GameObject root, Vector3 pivot, List<SpriteRenderer> sprites)
        {
            if (root == null || !root.activeInHierarchy) return;
            artwork.Add(new Artwork(root.transform, pivot));
            foreach (SpriteRenderer sprite in root.GetComponentsInChildren<SpriteRenderer>())
                if (sprite.enabled && sprite.sprite != null && sprite.color.a > 0f) sprites.Add(sprite);
        }

        internal void Apply(float progress)
        {
            float stretch = Mathf.Sin(progress * Mathf.PI * 2f) * (1f - progress);
            var scale = new Vector3(1f - .09f * stretch, 1f + .19f * stretch, 1f);
            foreach (Artwork entry in artwork)
            {
                if (entry.transform == null) continue;
                entry.transform.localScale = Vector3.Scale(entry.scale, scale);
                entry.transform.localPosition = entry.pivot + Vector3.Scale(entry.position - entry.pivot, scale);
            }

            outline.Apply(progress);
        }

        internal void Clear()
        {
            foreach (Artwork entry in artwork)
            {
                if (entry.transform == null) continue;
                entry.transform.localScale = entry.scale;
                entry.transform.localPosition = entry.position;
            }

            outline.Clear();
        }
    }
}
