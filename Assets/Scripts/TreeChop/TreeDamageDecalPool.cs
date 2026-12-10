using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

[DisallowMultipleComponent]
public sealed class TreeDamageDecalPool : MonoBehaviour
{
    [SerializeField, Range(1, 50)] private int maximumMarks = 40;
    [SerializeField] private Vector2 firstBiteSize = new Vector2(0.90f, 0.62f);
    [SerializeField] private Vector2 growthPerHit = new Vector2(0.16f, 0.10f);
    [SerializeField] private Vector2 maximumBiteSize = new Vector2(2.15f, 1.10f);
    [SerializeField, Min(0.1f)] private float minimumDepth = 0.25f;
    [SerializeField, Min(0.1f)] private float maximumDepth = 0.70f;

    private sealed class BiteMark
    {
        public int id;
        public Vector3 point;
        public Vector3 outward;
        public int hits;
        public float widthScale;
        public float heightScale;
        public float roll;
        public DecalProjector projector;
    }

    private readonly List<BiteMark> marks = new List<BiteMark>();
    private int nextMarkId = 1;
    private Material decalMaterial;
    private Vector3 trunkAxisBase;
    private Vector3 trunkAxisDirection = Vector3.up;
    private bool hasTrunkAxis;
    private bool warnedMissingMaterial;

    public bool AddOrGrowBite(
        Vector3 hitPoint,
        Vector3 surfaceNormal,
        Vector3 axeDirection,
        Transform trunkAxis,
        float mergeDistance)
    {
        return AddOrGrowBite(hitPoint, surfaceNormal, axeDirection, trunkAxis, mergeDistance, out _);
    }

    public bool AddOrGrowBite(
        Vector3 hitPoint,
        Vector3 surfaceNormal,
        Vector3 axeDirection,
        Transform trunkAxis,
        float mergeDistance,
        out int markId)
    {
        markId = -1;
        if (trunkAxis == null)
            trunkAxis = transform;

        if (decalMaterial == null)
            decalMaterial = Resources.Load<Material>("TreeBiteDecal");

        if (decalMaterial == null)
        {
            if (!warnedMissingMaterial)
            {
                Debug.LogError("Missing Resources/TreeBiteDecal.mat. The decal material must be created in the Unity project.", this);
                warnedMissingMaterial = true;
            }
            return false;
        }

        ResolveTrunkAxis(trunkAxis);
        Vector3 axis = trunkAxisDirection;
        Vector3 radial = Vector3.ProjectOnPlane(hitPoint - trunkAxisBase, axis);
        float radius = radial.magnitude;
        if (radius < 0.001f)
        {
            radial = Vector3.ProjectOnPlane(surfaceNormal, axis);
            radius = 0.25f;
        }
        if (radial.sqrMagnitude < 0.001f)
            return false;

        Vector3 outward = radial.normalized;
        int matchingIndex = FindMatchingMark(hitPoint, outward, axis, mergeDistance);
        BiteMark mark;

        if (matchingIndex >= 0)
        {
            mark = marks[matchingIndex];
            mark.hits++;
            mark.outward = Vector3.Slerp(mark.outward, outward, 0.25f).normalized;
        }
        else
        {
            mark = new BiteMark
            {
                id = nextMarkId++,
                point = hitPoint,
                outward = outward,
                hits = 0,
                widthScale = Random.Range(0.85f, 1.15f),
                heightScale = Random.Range(0.90f, 1.20f),
                roll = Random.Range(-28f, 28f),
                projector = GetProjector()
            };
            marks.Add(mark);
            mark.hits = 1;
        }

        markId = mark.id;
        ConfigureProjector(mark, axis, radius, axeDirection);
        return true;
    }

    private void ResolveTrunkAxis(Transform fallback)
    {
        if (hasTrunkAxis)
            return;
        TreeLimbSegment[] limbSegments = GetComponentsInChildren<TreeLimbSegment>(true);
        TreeLimbSegment trunkSegment = null;
        for (int i = 0; i < limbSegments.Length; i++)
            if (!limbSegments[i].IsBranchPiece && limbSegments[i].GetComponent<MeshFilter>() != null)
            {
                trunkSegment = limbSegments[i];
                break;
            }

        MeshCollider meshCollider = GetComponent<MeshCollider>();
        if (meshCollider == null)
            meshCollider = GetComponentInChildren<MeshCollider>();
        MeshFilter trunkFilter = trunkSegment != null ? trunkSegment.GetComponent<MeshFilter>() : null;
        Mesh mesh = trunkFilter != null ? trunkFilter.sharedMesh : (meshCollider != null ? meshCollider.sharedMesh : null);
        Transform axisMeshTransform = trunkFilter != null ? trunkFilter.transform : (meshCollider != null ? meshCollider.transform : null);
        if (mesh != null && mesh.vertexCount > 0)
        {
            Vector3[] vertices = mesh.vertices;
            Bounds bounds = mesh.bounds;
            float cutoff = bounds.min.y + bounds.size.y * 0.05f;
            Vector3 sum = Vector3.zero;
            int count = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                if (vertices[i].y <= cutoff)
                {
                    sum += vertices[i];
                    count++;
                }
            }
            if (count >= 3)
            {
                Vector3 localBase = sum / count;
                localBase.y = bounds.min.y;
                trunkAxisBase = axisMeshTransform.TransformPoint(localBase);
                trunkAxisDirection = axisMeshTransform.TransformVector(Vector3.up).normalized;
                hasTrunkAxis = trunkAxisDirection.sqrMagnitude > 0.5f;
                if (hasTrunkAxis)
                {
                    Debug.Log($"Tree decal axis from lower trunk mesh: base={trunkAxisBase:F3}, up={trunkAxisDirection:F3}", this);
                    return;
                }
            }
        }
        trunkAxisBase = fallback != null ? fallback.position : transform.position;
        trunkAxisDirection = fallback != null ? fallback.up.normalized : Vector3.up;
        hasTrunkAxis = true;
        Debug.LogWarning($"Tree decal axis fallback: base={trunkAxisBase:F3}, up={trunkAxisDirection:F3}", this);
    }


    private int FindMatchingMark(Vector3 point, Vector3 outward, Vector3 axis, float mergeDistance)
    {
        int nearestIndex = -1;
        float nearestScore = float.PositiveInfinity;
        float extraTolerance = Mathf.Max(0.05f, mergeDistance * 0.5f);

        for (int i = 0; i < marks.Count; i++)
        {
            BiteMark mark = marks[i];
            if (Vector3.Dot(mark.outward, outward) < 0.55f)
                continue;

            Vector3 offset = point - mark.point;
            float verticalDistance = Mathf.Abs(Vector3.Dot(offset, axis));
            float aroundTrunkDistance = Vector3.ProjectOnPlane(offset, axis).magnitude;

            // Hits anywhere within an existing decal's footprint grow that mark.
            float width = Mathf.Min(maximumBiteSize.x, firstBiteSize.x * mark.widthScale + growthPerHit.x * (mark.hits - 1));
            float height = Mathf.Min(maximumBiteSize.y, firstBiteSize.y * mark.heightScale + growthPerHit.y * (mark.hits - 1));
            float allowedAround = Mathf.Max(mergeDistance, width * 0.5f + extraTolerance);
            float allowedVertical = Mathf.Max(mergeDistance, height * 0.5f + extraTolerance);

            float aroundRatio = aroundTrunkDistance / allowedAround;
            float verticalRatio = verticalDistance / allowedVertical;
            float score = aroundRatio * aroundRatio + verticalRatio * verticalRatio;
            if (score <= 1f && score < nearestScore)
            {
                nearestScore = score;
                nearestIndex = i;
            }
        }

        return nearestIndex;
    }

    private DecalProjector GetProjector()
    {
        if (marks.Count >= Mathf.Max(1, maximumMarks))
        {
            DecalProjector oldest = marks[0].projector;
            marks.RemoveAt(0);
            return oldest;
        }

        GameObject decalObject = new GameObject("Pooled Tree Bite Decal");
        decalObject.layer = gameObject.layer;
        decalObject.transform.SetParent(transform, false);

        DecalProjector projector = decalObject.AddComponent<DecalProjector>();
        projector.material = decalMaterial;
        projector.scaleMode = DecalScaleMode.ScaleInvariant;
        projector.pivot = Vector3.zero; // Keep the decal centered on the axe contact point.
        projector.drawDistance = 80f;
        return projector;
    }

    private void ConfigureProjector(BiteMark mark, Vector3 axis, float radius, Vector3 axeDirection)
    {
        Vector3 inward = -mark.outward;
        // URP projects along local forward, so point forward radially into the trunk.
        Quaternion rotation = Quaternion.LookRotation(inward, axis);
        Vector3 swingTangent = Vector3.ProjectOnPlane(axeDirection, inward);
        float swingRoll = swingTangent.sqrMagnitude > 0.001f
            ? Vector3.SignedAngle(axis, swingTangent.normalized, inward) * 0.25f
            : 0f;
        rotation *= Quaternion.AngleAxis(mark.roll + swingRoll, Vector3.forward);

        float width = Mathf.Min(maximumBiteSize.x, firstBiteSize.x * mark.widthScale + growthPerHit.x * (mark.hits - 1));
        float height = Mathf.Min(maximumBiteSize.y, firstBiteSize.y * mark.heightScale + growthPerHit.y * (mark.hits - 1));
        float depth = Mathf.Clamp(radius * 1.3f, minimumDepth, maximumDepth);

        // Center the projector halfway into the trunk so its near face starts at the bark.
        Vector3 projectorCenter = mark.point + inward * (depth * 0.5f - 0.006f);
        mark.projector.transform.SetPositionAndRotation(projectorCenter, rotation);
        // URP size order is width, projection depth, then vertical height.
        mark.projector.size = new Vector3(width, depth, height);
        mark.projector.material = decalMaterial;
        Debug.DrawRay(mark.point, mark.outward * 0.45f, Color.cyan, 8f);
        Debug.DrawRay(mark.point, inward * depth, Color.magenta, 8f);
        Debug.Log($"Tree decal surface={mark.point:F3}; projectorCenter={projectorCenter:F3}; inward={inward:F3}; size={mark.projector.size}", this);
    }

    public void ReparentMarksForSlice(
        Transform upperHalf,
        Transform stump,
        Vector3 planePoint,
        Vector3 planeNormal)
    {
        foreach (BiteMark mark in marks)
        {
            if (mark.projector == null)
                continue;

            Transform piece = Vector3.Dot(mark.point - planePoint, planeNormal) >= 0f
                ? upperHalf
                : stump;
            mark.projector.transform.SetParent(piece, true);
        }
    }
}