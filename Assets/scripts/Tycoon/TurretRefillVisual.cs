using System.Collections.Generic;
using UnityEngine;

namespace Tycoon
{
    internal sealed class TurretRefillVisual
    {
        private readonly Transform turret;
        private readonly Vector3 pivot;
        private readonly List<(SpriteRenderer source, SpriteRenderer view)> sprites =
            new List<(SpriteRenderer, SpriteRenderer)>();
        private readonly RewardOutline outline;

        internal TurretRefillVisual(Transform turret, Vector3 pivot)
        {
            this.turret = turret;
            this.pivot = pivot;
            var views = new List<SpriteRenderer>();
            foreach (var source in turret.GetComponentsInChildren<SpriteRenderer>())
            {
                if (!source.enabled || source.forceRenderingOff || source.sprite == null) continue;

                // Only the artwork scales. The aiming rig, bullet points, and collider stay in place.
                var obj = new GameObject("Refill Visual");
                obj.layer = source.gameObject.layer;
                obj.transform.SetParent(source.transform, false);
                var view = obj.AddComponent<SpriteRenderer>();
                view.sharedMaterial = source.sharedMaterial;
                view.sortingLayerID = source.sortingLayerID;
                view.sortingOrder = source.sortingOrder;
                view.maskInteraction = source.maskInteraction;
                view.spriteSortPoint = source.spriteSortPoint;
                CopySprite(source, view);
                source.forceRenderingOff = true;
                sprites.Add((source, view));
                views.Add(view);
            }
            outline = new RewardOutline(views, "Refill Outline");
        }

        internal void Apply(float progress, float size)
        {
            Vector3 worldPivot = turret.TransformPoint(pivot);
            var scale = new Vector3(size, size, 1f);
            foreach (var (source, view) in sprites)
            {
                if (source == null || view == null) continue;
                Vector3 localPivot = source.transform.InverseTransformPoint(worldPivot);
                view.transform.localPosition = localPivot - Vector3.Scale(localPivot, scale);
                view.transform.localScale = scale;
                CopySprite(source, view);
            }
            outline.Apply(progress);
        }

        internal void Clear()
        {
            outline.Clear();
            foreach (var (source, view) in sprites)
            {
                if (source != null) source.forceRenderingOff = false;
                if (view != null) DeliveryView.Remove(view.gameObject);
            }
        }

        private static void CopySprite(SpriteRenderer source, SpriteRenderer view)
        {
            view.enabled = source.enabled;
            view.sprite = source.sprite;
            view.color = source.color;
            view.flipX = source.flipX;
            view.flipY = source.flipY;
        }
    }
}
