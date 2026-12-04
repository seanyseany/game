using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(110)]
public class ItemBossDrop : MonoBehaviour
{
    private const float ReleaseDuration = 0.25f;
    private const float DropSpacing = 0.85f;
    private const float DefaultScrollSpeed = 3.5f;
    private const float ScrollStallDelay = 0.5f;

    private readonly List<MonoBehaviour> pickups = new List<MonoBehaviour>();
    private readonly List<MonoBehaviour> playingPickups = new List<MonoBehaviour>();
    private readonly List<GameObject> retiredChildren = new List<GameObject>();
    private readonly List<DropBody> physicsBodies = new List<DropBody>();
    private Collider2D[] pickupColliders;
    private Mover mover;
    private ObstacleMover obstacleMover;
    private float releaseRemaining;
    private float releaseSpeed;
    private float previousX;
    private float stalledFor;
    private int remainingPickups;

    private struct DropBody
    {
        public Rigidbody2D body;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public RigidbodyConstraints2D constraints;
    }

    private void Awake()
    {
        pickupColliders = GetComponentsInChildren<Collider2D>(true);
        mover = GetComponent<Mover>();
        obstacleMover = GetComponent<ObstacleMover>();

        foreach (Rigidbody2D body in GetComponentsInChildren<Rigidbody2D>(true))
        {
            if (body.bodyType != RigidbodyType2D.Dynamic)
                continue;

            physicsBodies.Add(new DropBody
            {
                body = body,
                localPosition = body.transform.localPosition,
                localRotation = body.transform.localRotation,
                constraints = body.constraints
            });
        }

        foreach (MonoBehaviour behaviour in GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour is O2 || behaviour is Mana || behaviour is holyMana)
                pickups.Add(behaviour);
        }
    }

    internal static void Place(GameObject item, Vector3 position, int dropIndex)
    {
        // Collectibles such as Holy Mana can deactivate themselves during pool reset.
        item.transform.position = position;
        item.SetActive(true);
        var drop = item.GetComponent<ItemBossDrop>() ?? item.AddComponent<ItemBossDrop>();
        drop.previousX = position.x;
        drop.stalledFor = 0f;
        drop.releaseRemaining = ReleaseDuration;
        drop.releaseSpeed = dropIndex * DropSpacing / ReleaseDuration;
        drop.ResetPickups();
        drop.ResetPhysicsBodies();
        drop.SetPickupEnabled(false);
    }

    private void ResetPhysicsBodies()
    {
        foreach (DropBody state in physicsBodies)
        {
            Rigidbody2D body = state.body;
            if (body == null)
                continue;

            Transform bodyTransform = body.transform;
            if (bodyTransform != transform)
                bodyTransform.SetLocalPositionAndRotation(state.localPosition, state.localRotation);

            body.position = bodyTransform.position;
            body.rotation = bodyTransform.eulerAngles.z;
            body.constraints = state.constraints;
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            body.WakeUp();
        }
    }

    private void ResetPickups()
    {
        remainingPickups = 0;
        playingPickups.Clear();
        foreach (MonoBehaviour pickup in pickups)
        {
            if (pickup != null && pickup.isActiveAndEnabled)
                remainingPickups++;
        }
    }

    internal static void BeginPickup(MonoBehaviour collectible)
    {
        ItemBossDrop drop = collectible.GetComponentInParent<ItemBossDrop>();
        if (drop == null)
            return;

        drop.playingPickups.Add(collectible);
        if (collectible is O2 && collectible.TryGetComponent<Rigidbody2D>(out var body) &&
            body.bodyType == RigidbodyType2D.Dynamic)
        {
            body.angularVelocity = 0f;
            body.rotation = 0f;
            body.freezeRotation = true;
        }
    }

    internal static bool TryReturnReward(MonoBehaviour collectible)
    {
        ItemBossDrop drop = collectible.GetComponentInParent<ItemBossDrop>();
        if (drop == null)
            return false;

        drop.playingPickups.Remove(collectible);
        drop.remainingPickups--;
        if (drop.remainingPickups <= 0)
            drop.ReturnToPool();
        else if (collectible.gameObject != drop.gameObject)
            drop.RetireChild(collectible.gameObject);
        else if (collectible.TryGetComponent<SpriteRenderer>(out var sprite))
        {
            sprite.enabled = false;
        }
        return true;
    }

    private void OnDisable()
    {
        if (gameObject.activeInHierarchy)
            return;

        // Restore the children's active flags while the whole group is still pooled.
        foreach (GameObject child in retiredChildren)
        {
            if (child != null)
                child.SetActive(true);
        }
        retiredChildren.Clear();
    }

    private void Update()
    {
        Vector3 position = transform.position;
        bool shouldReturn = physicsBodies.Count == 0 ? ItemBoss.IsOutsideDespawnBounds(position) : RetireEscapedBodies();
        if (shouldReturn)
        {
            playingPickups.RemoveAll(pickup => pickup == null || !pickup.isActiveAndEnabled);
            if (playingPickups.Count == 0)
                ReturnToPool();
            return;
        }

        if (physicsBodies.Count != 0 || RageTransformFreezeController.ShouldSkipGameplayFrame())
            return;

        float deltaTime = Time.deltaTime;
        float stageSpeed = GetStageSpeed();
        bool usesPrefabScroll = (obstacleMover != null && obstacleMover.isActiveAndEnabled &&
                                 obstacleMover.horizontalSpeed < 0f) ||
                                (mover != null && mover.isActiveAndEnabled && !mover.inheritParentPhaseScroll &&
                                 mover.baseSpeed > 0f && (!mover.applyStageSpeedMultiplier || stageSpeed > 0f));
        stalledFor = usesPrefabScroll && position.x >= previousX ? stalledFor + deltaTime : 0f;

        float x = position.x;
        if (!usesPrefabScroll || stalledFor >= ScrollStallDelay)
        {
            float scrollSpeed = DefaultScrollSpeed * (stageSpeed > 0f ? stageSpeed : 1f);
            x = Mathf.Min(x, previousX) - scrollSpeed * deltaTime;
        }

        x += AdvanceRelease(deltaTime);

        if (x != position.x)
        {
            position.x = x;
            transform.position = position;
        }
        previousX = x;
    }

    private void FixedUpdate()
    {
        if (physicsBodies.Count == 0 || RageTransformFreezeController.ShouldSkipGameplayFrame())
            return;

        float stageSpeed = GetStageSpeed();
        float scrollSpeed = DefaultScrollSpeed * (stageSpeed > 0f ? stageSpeed : 1f);
        float horizontalSpeed = AdvanceRelease(Time.fixedDeltaTime) / Time.fixedDeltaTime - scrollSpeed;
        foreach (DropBody state in physicsBodies)
        {
            Rigidbody2D body = state.body;
            if (body == null || !body.gameObject.activeInHierarchy)
                continue;

            Vector2 velocity = body.linearVelocity;
            if (velocity.x != horizontalSpeed)
            {
                velocity.x = horizontalSpeed;
                body.linearVelocity = velocity;
            }
        }
    }

    private float AdvanceRelease(float deltaTime)
    {
        if (releaseRemaining <= 0f)
            return 0f;

        float elapsed = Mathf.Min(deltaTime, releaseRemaining);
        releaseRemaining -= elapsed;
        if (releaseRemaining <= 0f)
            SetPickupEnabled(true);

        return releaseSpeed * elapsed;
    }

    private bool RetireEscapedBodies()
    {
        bool hasRemainingBody = false;
        foreach (DropBody state in physicsBodies)
        {
            Rigidbody2D body = state.body;
            if (body == null || !body.gameObject.activeInHierarchy)
                continue;

            Transform bodyTransform = body.transform;
            if (!ItemBoss.IsOutsideDespawnBounds(bodyTransform.position) || HasPlayingPickup(bodyTransform))
            {
                hasRemainingBody = true;
                continue;
            }

            if (bodyTransform == transform)
                continue;

            foreach (MonoBehaviour pickup in pickups)
            {
                if (pickup != null && pickup.isActiveAndEnabled && pickup.transform.IsChildOf(bodyTransform))
                    remainingPickups--;
            }
            RetireChild(body.gameObject);
        }
        return !hasRemainingBody;
    }

    private bool HasPlayingPickup(Transform bodyTransform)
    {
        foreach (MonoBehaviour pickup in playingPickups)
        {
            if (pickup != null && pickup.isActiveAndEnabled && pickup.transform.IsChildOf(bodyTransform))
                return true;
        }
        return false;
    }

    private void RetireChild(GameObject child)
    {
        retiredChildren.Add(child);
        child.SetActive(false);
    }

    private static float GetStageSpeed() => GameData.Instance != null ? GameData.Instance.GetStageSpeedMult() :
        StageManager.Instance != null ? StageManager.Instance.SpecialPhaseSpeedMultiplier : 1f;

    private void ReturnToPool()
    {
        ObjectPool pool = ObjectPool.Instance;
        if (pool == null || !pool.TryReturnActive(gameObject))
            gameObject.SetActive(false);
    }

    private void SetPickupEnabled(bool active)
    {
        foreach (Collider2D pickupCollider in pickupColliders)
        {
            if (pickupCollider != null && pickupCollider.isTrigger)
                pickupCollider.enabled = active;
        }
    }
}
