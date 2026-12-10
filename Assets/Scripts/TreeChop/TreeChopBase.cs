#if false
// Previous same-spot overlay implementation retained for reference.
using System.Collections.Generic;
using UnityEngine;

// Repeated hits at one trunk location grow a bite and eventually request a horizontal trunk slice.
public class TreeChopBase : MonoBehaviour
{
    [SerializeField, Min(2)] private int hitsToSliceAtSameSpot = 5;
    [SerializeField, Min(0.05f)] private float spotGroupingRadius = 0.65f;
    [SerializeField] private ChoppingAxe choppingAxe;

    private TreeSliceTarget treeTarget;
    private readonly List<HitSpot> hitSpots = new List<HitSpot>();

    private sealed class HitSpot
    {
        public Vector3 point;
        public Vector3 normal;
        public int hitCount;
    }

    private void Awake()
    {
        treeTarget = GetComponent<TreeSliceTarget>();
    }

    private void OnEnable()
    {
        if (choppingAxe != null)
            choppingAxe.Hit += OnAxeHit;
    }

    private void OnDisable()
    {
        if (choppingAxe != null)
            choppingAxe.Hit -= OnAxeHit;
    }

    private void OnAxeHit(
        ChoppingAxe source,
        Collider hitCollider,
        Vector3 hitPoint,
        Vector3 surfaceNormal,
        Vector3 cutPlaneNormal,
        Vector3 swingVelocity)
    {
        if (treeTarget == null || hitCollider == null || hitCollider.GetComponentInParent<TreeSliceTarget>() != treeTarget)
            return;

        TreeBiteOverlay overlay = treeTarget.GetComponent<TreeBiteOverlay>();
        if (overlay == null)
            overlay = treeTarget.gameObject.AddComponent<TreeBiteOverlay>();
        if (!overlay.AddBite(hitPoint, surfaceNormal, treeTarget.CutMaterial))
        {
            Debug.LogWarning($"Axe contact was rejected: point={hitPoint:F3}, normal={surfaceNormal:F3}, cutMaterial={treeTarget.CutMaterial}", this);
            return;
        }

        HitSpot spot = FindOrCreateHitSpot(hitPoint, surfaceNormal);
        spot.hitCount++;
        Debug.Log($"Trunk bite at {hitPoint:F3}: {spot.hitCount}/{hitsToSliceAtSameSpot} hits at this spot", this);
        if (spot.hitCount < hitsToSliceAtSameSpot)
            return;

        Vector3 cutPoint = new Vector3(treeTarget.transform.position.x, spot.point.y, treeTarget.transform.position.z);
        bool didSlice = TreeMeshSlicer.TrySlice(treeTarget.gameObject, cutPoint, Vector3.up, treeTarget.CutMaterial, swingVelocity);
        Debug.Log($"Same-spot hit threshold reached. Trunk slice succeeded: {didSlice}", this);
        if (didSlice)
            Destroy(treeTarget.gameObject);
    }

    private HitSpot FindOrCreateHitSpot(Vector3 point, Vector3 normal)
    {
        foreach (HitSpot spot in hitSpots)
        {
            if (Vector3.Distance(spot.point, point) <= spotGroupingRadius && Vector3.Dot(spot.normal, normal) >= 0.1f)
                return spot;
        }

        HitSpot created = new HitSpot { point = point, normal = normal.normalized, hitCount = 0 };
        hitSpots.Add(created);
        return created;
    }

    /*
     * Previous ring-sector tracker was disabled: it required chopping all around the trunk
     * and could never trigger from repeated hits at one location.
     */
}
#endif

using UnityEngine;

// The bite visuals are pooled URP decals. Mesh slicing happens once, after tree health runs out.
public sealed class TreeChopBase : MonoBehaviour
{
    [Header("Axe")]
    [SerializeField] private ChoppingAxe choppingAxe;

    [Header("Tree health")]
    [SerializeField, Min(1)] private int hitsToFall = 12;
    [SerializeField, Min(0.05f)] private float biteMergeDistance = 0.50f;

    private TreeSliceTarget treeTarget;
    private int remainingHits;
    private int lastHitMarkId = -1;
    private int consecutiveHitsAtMark;
    private bool sliceTriggered;

    public int RemainingHits => remainingHits;
    public ChoppingAxe Axe => choppingAxe;
    public int HitsToFall => Mathf.Max(1, hitsToFall);
    public float BiteMergeDistance => biteMergeDistance;

    public void ConfigureForRecursiveSlice(ChoppingAxe axe, int healthHits, float mergeDistance)
    {
        choppingAxe = axe;
        hitsToFall = Mathf.Max(1, healthHits);
        biteMergeDistance = Mathf.Max(0.05f, mergeDistance);
        remainingHits = hitsToFall;
        lastHitMarkId = -1;
        consecutiveHitsAtMark = 0;
        sliceTriggered = false;
    }

    private void Awake()
    {
        treeTarget = GetComponent<TreeSliceTarget>();
        remainingHits = Mathf.Max(1, hitsToFall);

        if (treeTarget == null)
            Debug.LogError("TreeChopBase needs a TreeSliceTarget on the same GameObject.", this);
        else
            TreeLimbAssembler.Assemble(treeTarget, 5, choppingAxe, treeTarget.CutMaterial);
    }

    private void OnEnable()
    {
        if (choppingAxe != null)
            choppingAxe.Hit += OnAxeHit;
        else
            Debug.LogError("Assign the chopping axe in TreeChopBase.", this);
    }

    private void OnDisable()
    {
        if (choppingAxe != null)
            choppingAxe.Hit -= OnAxeHit;
    }

    private void OnAxeHit(
        ChoppingAxe source,
        Collider hitCollider,
        Vector3 hitPoint,
        Vector3 surfaceNormal,
        Vector3 cutPlaneNormal,
        Vector3 swingVelocity)
    {
        if (sliceTriggered || treeTarget == null || hitCollider == null)
            return;

        if (hitCollider.GetComponentInParent<TreeSliceTarget>() != treeTarget)
            return;

        TreeLimbSegment limb = hitCollider.GetComponentInParent<TreeLimbSegment>();
        if (limb != null && limb.SlicesOnHit)
            return;

        source?.PulseHitHaptic();

        TreeDamageDecalPool decals = treeTarget.GetComponent<TreeDamageDecalPool>();
        if (decals == null)
            decals = treeTarget.gameObject.AddComponent<TreeDamageDecalPool>();

        Vector3 axeDirection = source != null ? source.CuttingEdgeDirection : Vector3.zero;
        if (!decals.AddOrGrowBite(hitPoint, surfaceNormal, axeDirection, treeTarget.transform, biteMergeDistance, out int markId))
            return;

        if (markId == lastHitMarkId)
            consecutiveHitsAtMark++;
        else
        {
            lastHitMarkId = markId;
            consecutiveHitsAtMark = 1;
        }

        remainingHits = Mathf.Max(0, hitsToFall - consecutiveHitsAtMark);
        Debug.Log($"Consecutive hits at bite {markId}: {consecutiveHitsAtMark}/{hitsToFall}; {remainingHits} hits remain before the fall slice.", this);

        if (remainingHits > 0)
            return;

        sliceTriggered = true;
        // Keep the cut horizontal, but place it at the hit that exhausted this bite.
        bool sliced = treeTarget.TrySliceAtGuideHeight(hitPoint.y, swingVelocity);
        if (!sliced)
        {
            Debug.LogError("Tree health reached zero, but the final mesh slice failed. Check the tree mesh readability and cut material.", this);
            sliceTriggered = false;
            remainingHits = 1;
        }
    }

    /*
     * The previous same-spot TreeBiteOverlay implementation is kept in the
     * disabled block at the top of this file for reference.
     */
}