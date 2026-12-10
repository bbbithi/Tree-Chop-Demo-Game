#if false
// Previous branch detach-only behavior retained for reference.
using UnityEngine;

/// <summary>Tracks hits on one disconnected piece of the tree and can release it.</summary>
public sealed class TreeLimbSegment : MonoBehaviour
{
    [SerializeField, Min(1)] private int hitsToDetach = 5;
    private MeshCollider meshCollider;
    private MeshFilter meshFilter;
    private bool canDetach;
    private int hitCount;

    public bool IsDetached { get; private set; }
    public int HitCount => hitCount;

    public void Configure(bool detachable, int detachThreshold)
    {
        canDetach = detachable;
        hitsToDetach = Mathf.Max(1, detachThreshold);
        meshCollider = GetComponent<MeshCollider>();
        meshFilter = GetComponent<MeshFilter>();
    }

    public bool RegisterHit(Vector3 swingVelocity)
    {
        if (IsDetached)
            return false;

        hitCount++;
        if (!canDetach || hitCount < hitsToDetach)
            return false;

        Detach(swingVelocity);
        return true;
    }

    private void Detach(Vector3 swingVelocity)
    {
        if (meshFilter == null)
            meshFilter = GetComponent<MeshFilter>();
        if (meshCollider == null)
            meshCollider = GetComponent<MeshCollider>();
        if (meshFilter == null || meshFilter.sharedMesh == null)
            return;

        IsDetached = true;
        transform.SetParent(null, true);
        gameObject.name = "Detached Tree Limb";

        if (meshCollider != null)
            meshCollider.enabled = false;

        Bounds bounds = meshFilter.sharedMesh.bounds;
        Vector3 size = bounds.size;
        int direction = size.y >= size.x && size.y >= size.z ? 1 : (size.x >= size.z ? 0 : 2);
        float axisLength = direction == 0 ? size.x : (direction == 1 ? size.y : size.z);
        float crossA = direction == 0 ? size.y : size.x;
        float crossB = direction == 2 ? size.y : size.z;
        CapsuleCollider capsule = gameObject.AddComponent<CapsuleCollider>();
        capsule.direction = direction;
        capsule.center = bounds.center;
        capsule.height = Mathf.Max(axisLength, 0.1f);
        capsule.radius = Mathf.Max(0.05f, Mathf.Min(crossA, crossB) * 0.5f);

        Rigidbody body = gameObject.AddComponent<Rigidbody>();
        body.mass = Mathf.Max(0.25f, bounds.size.magnitude * 0.25f);
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        if (swingVelocity.sqrMagnitude > 0.01f)
            body.AddForce(swingVelocity * 0.08f, ForceMode.Impulse);
    }
}

#endif
using UnityEngine;

/// <summary>Handles immediate repeatable slicing for a disconnected branch piece.</summary>
public sealed class TreeLimbSegment : MonoBehaviour
{
    [SerializeField, Min(1)] private int hitsToDetach = 5;
    private MeshCollider meshCollider;
    private MeshFilter meshFilter;
    private bool canDetach;
    private bool sliceOnEveryHit;
    private int hitCount;
    private ChoppingAxe choppingAxe;
    private Material cutMaterial;
    private bool subscribed;

    public bool IsDetached { get; private set; }
    public int HitCount => hitCount;
    public bool SlicesOnHit => sliceOnEveryHit;
    public bool IsBranchPiece => canDetach;

    public void Configure(bool detachable, int detachThreshold, ChoppingAxe axe = null, Material interiorMaterial = null, bool sliceImmediately = false)
    {
        canDetach = detachable;
        hitsToDetach = Mathf.Max(1, detachThreshold);
        choppingAxe = axe;
        cutMaterial = interiorMaterial;
        sliceOnEveryHit = detachable && sliceImmediately && axe != null;
        meshCollider = GetComponent<MeshCollider>();
        meshFilter = GetComponent<MeshFilter>();
        Subscribe();
    }

    private void OnEnable() => Subscribe();

    private void OnDisable()
    {
        if (subscribed && choppingAxe != null)
            choppingAxe.Hit -= OnAxeHit;
        subscribed = false;
    }

    private void Subscribe()
    {
        if (isActiveAndEnabled && !subscribed && sliceOnEveryHit && choppingAxe != null)
        {
            choppingAxe.Hit += OnAxeHit;
            subscribed = true;
        }
    }

    public void ConfigureForFallenTree(ChoppingAxe axe, Material interiorMaterial)
    {
        if (subscribed && choppingAxe != null)
            choppingAxe.Hit -= OnAxeHit;
        subscribed = false;
        canDetach = true;
        IsDetached = true;
        hitsToDetach = 1;
        choppingAxe = axe;
        cutMaterial = interiorMaterial;
        sliceOnEveryHit = choppingAxe != null;
        Subscribe();
    }
    private void OnAxeHit(ChoppingAxe source, Collider hitCollider, Vector3 hitPoint, Vector3 surfaceNormal, Vector3 cutPlaneNormal, Vector3 swingVelocity)
    {
        if (!sliceOnEveryHit || source != choppingAxe || hitCollider == null || hitCollider.GetComponentInParent<TreeLimbSegment>() != this)
            return;

        Vector3 planeNormal = cutPlaneNormal.sqrMagnitude > 0.001f ? cutPlaneNormal.normalized : surfaceNormal.normalized;
        if (planeNormal.sqrMagnitude < 0.001f)
            return;

        source.PulseHitHaptic();
        bool sliced = TreeMeshSlicer.TrySlice(gameObject, hitPoint, planeNormal, cutMaterial, swingVelocity, out GameObject positiveHalf, out GameObject negativeHalf);
        if (!sliced)
        {
            Debug.LogWarning($"Branch slice failed at {hitPoint:F3}; check that the branch mesh is readable.", this);
            return;
        }

        MakeBranchHalfFall(positiveHalf);
        MakeBranchHalfFall(negativeHalf);
        Destroy(gameObject);
    }

    private static void MakeBranchHalfFall(GameObject half)
    {
        if (half == null)
            return;

        Rigidbody body = half.GetComponent<Rigidbody>();
        if (body == null)
            body = half.AddComponent<Rigidbody>();

        body.isKinematic = false;
        body.useGravity = true;
    }

    // Copy branch/trunk identity to the generated mesh so both new pieces keep the right hit behavior.
    public void ConfigureSlicedPiece(GameObject piece)
    {
        if (piece == null)
            return;

        MeshFilter filter = piece.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null)
            return;

        Bounds bounds = filter.sharedMesh.bounds;
        Vector3 size = bounds.size;
        int direction = size.y >= size.x && size.y >= size.z ? 1 : (size.x >= size.z ? 0 : 2);
        float axisLength = direction == 0 ? size.x : (direction == 1 ? size.y : size.z);
        float crossA = direction == 0 ? size.y : size.x;
        float crossB = direction == 2 ? size.y : size.z;

        CapsuleCollider capsule = piece.AddComponent<CapsuleCollider>();
        capsule.direction = direction;
        capsule.center = bounds.center;
        capsule.height = Mathf.Max(axisLength, 0.1f);
        capsule.radius = Mathf.Max(0.025f, Mathf.Min(crossA, crossB) * 0.5f);

        TreeLimbSegment copy = piece.AddComponent<TreeLimbSegment>();
        copy.Configure(canDetach, hitsToDetach, choppingAxe, cutMaterial, sliceOnEveryHit);
    }
}
