using System;
using System.Collections.Generic;
using System.Linq;
using Parabox.CSG;
using UnityEngine;

/// <summary>
/// Applies cumulative, triangular-prism bites to the mesh on this object.
/// Attach to each mesh/collider that should be cuttable (trunk or branch).
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
public sealed class CuttableTreeLimb : MonoBehaviour
{
    [SerializeField, Min(0.02f)] private float depthPerHit = 0.075f;
    [SerializeField, Min(0.02f)] private float maximumDepth = 0.7f;
    [SerializeField, Min(0.02f)] private float biteHeight = 0.28f;
    [SerializeField, Min(0.02f)] private float biteWidth = 0.2f;
    [SerializeField, Min(0.03f)] private float hitClusterRadius = 0.22f;
    [SerializeField] private Material interiorMaterial;

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private MeshCollider meshCollider;
    private readonly List<BiteTrack> biteTracks = new List<BiteTrack>();
    private Mesh generatedMesh;

    private sealed class BiteTrack
    {
        public Vector3 point;
        public Vector3 normal;
        public int hits;
    }

    private void Awake()
    {
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();
        meshCollider = GetComponent<MeshCollider>();
    }

    public bool TryCarve(Vector3 hitPoint, Vector3 surfaceNormal, Vector3 axeEdge, Material cutMaterial)
    {
        if (meshFilter == null || meshRenderer == null || meshCollider == null)
            Awake();
        if (meshFilter == null || meshRenderer == null || meshCollider == null || meshFilter.sharedMesh == null)
            return false;

        surfaceNormal.Normalize();
        if (surfaceNormal.sqrMagnitude < 0.5f)
            return false;

        BiteTrack track = FindTrack(hitPoint, surfaceNormal);
        if (track == null)
        {
            track = new BiteTrack { point = hitPoint, normal = surfaceNormal, hits = 0 };
            biteTracks.Add(track);
        }
        int nextHitCount = track.hits + 1;
        float depth = Mathf.Min(depthPerHit * nextHitCount, maximumDepth);
        Material inside = cutMaterial != null ? cutMaterial : interiorMaterial;
        if (inside == null && meshRenderer.sharedMaterials.Length > 0)
            inside = meshRenderer.sharedMaterials[0];
        if (inside == null)
        {
            Debug.LogWarning("CuttableTreeLimb needs an interior cut material.", this);
            return false;
        }

        Vector3 tangent = Vector3.ProjectOnPlane(Vector3.up, surfaceNormal).normalized;
        if (tangent.sqrMagnitude < 0.001f)
            tangent = Vector3.ProjectOnPlane(axeEdge, surfaceNormal).normalized;
        if (tangent.sqrMagnitude < 0.001f)
            tangent = Vector3.Cross(surfaceNormal, Vector3.forward).normalized;
        if (tangent.sqrMagnitude < 0.001f)
            tangent = Vector3.Cross(surfaceNormal, Vector3.right).normalized;

        Vector3 extrusion = Vector3.Cross(surfaceNormal, tangent).normalized;
        if (axeEdge.sqrMagnitude > 0.001f)
        {
            Vector3 preferred = Vector3.ProjectOnPlane(axeEdge, surfaceNormal).normalized;
            if (preferred.sqrMagnitude > 0.001f)
                extrusion = preferred;
        }

        GameObject cutter = new GameObject("Temporary Wedge Cutter");
        Mesh cutterMesh = null;
        try
        {
            cutterMesh = BuildWedgeMesh(hitPoint, surfaceNormal, tangent, extrusion, depth, biteHeight * 0.5f, biteWidth * 0.5f);
            cutter.AddComponent<MeshFilter>().sharedMesh = cutterMesh;
            cutter.AddComponent<MeshRenderer>().sharedMaterial = inside;

            Model result = CSG.Subtract(gameObject, cutter);
            Mesh output = result != null ? result.mesh : null;
            if (output == null || output.vertexCount < 3)
            {
                Debug.LogWarning("Boolean wedge cut returned an empty mesh.", this);
                if (output != null) Destroy(output);
                return false;
            }
            Vector3[] vertices = output.vertices;
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = transform.InverseTransformPoint(vertices[i]);
            output.vertices = vertices;

            Vector3[] normals = output.normals;
            for (int i = 0; i < normals.Length; i++)
                normals[i] = transform.InverseTransformDirection(normals[i]).normalized;
            output.normals = normals;
            output.RecalculateBounds();

            Mesh oldGenerated = generatedMesh;
            generatedMesh = output;
            meshFilter.sharedMesh = output;
            meshRenderer.sharedMaterials = result.materials.ToArray();
            meshCollider.sharedMesh = null;
            meshCollider.sharedMesh = output;
            if (oldGenerated != null)
                Destroy(oldGenerated);
            track.hits = nextHitCount;
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError($"Wedge boolean failed: {exception.Message}", this);
            return false;
        }
        finally
        {
            if (cutterMesh != null) Destroy(cutterMesh);
            Destroy(cutter);
        }
    }

    private BiteTrack FindTrack(Vector3 point, Vector3 normal)
    {
        BiteTrack closest = null;
        float closestDistance = hitClusterRadius;
        foreach (BiteTrack track in biteTracks)
        {
            if (Vector3.Dot(track.normal, normal) < 0.55f)
                continue;
            float distance = Vector3.Distance(track.point, point);
            if (distance < closestDistance)
            {
                closest = track;
                closestDistance = distance;
            }
        }
        return closest;
    }

    private static Mesh BuildWedgeMesh(Vector3 center, Vector3 outward, Vector3 tangent, Vector3 extrusion, float depth, float halfHeight, float halfWidth)
    {
        Vector3[] v = new Vector3[6];
        Vector3 mouthCenter = center + outward * 0.035f;
        v[0] = mouthCenter - tangent * halfHeight - extrusion * halfWidth;
        v[1] = mouthCenter + tangent * halfHeight - extrusion * halfWidth;
        v[2] = center - outward * depth - extrusion * halfWidth;
        v[3] = mouthCenter - tangent * halfHeight + extrusion * halfWidth;
        v[4] = mouthCenter + tangent * halfHeight + extrusion * halfWidth;
        v[5] = center - outward * depth + extrusion * halfWidth;

        int[] triangles = {
            0,1,2, 5,4,3,
            0,4,1, 0,3,4,
            1,5,2, 1,4,5,
            2,3,0, 2,5,3
        };
        float signedVolume = 0f;
        for (int i = 0; i < triangles.Length; i += 3)
            signedVolume += Vector3.Dot(v[triangles[i]], Vector3.Cross(v[triangles[i + 1]], v[triangles[i + 2]]));
        if (signedVolume < 0f)
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int swap = triangles[i + 1];
                triangles[i + 1] = triangles[i + 2];
                triangles[i + 2] = swap;
            }

        Mesh mesh = new Mesh { name = "Closed Wedge Cutter" };
        mesh.vertices = v;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private void OnDestroy()
    {
        if (generatedMesh != null)
            Destroy(generatedMesh);
    }
}
