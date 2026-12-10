using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Draws a growing, flesh-colored bite overlay without modifying the imported tree mesh.
/// This is a stable visual prototype; it does not create a physical hole or split a limb.
/// </summary>
public sealed class TreeBiteOverlay : MonoBehaviour
{
    [Header("Bite proportions")]
    [SerializeField, Min(0.05f)] private float firstBiteWidth = 0.55f;
    [SerializeField, Min(0.05f)] private float firstBiteHeight = 1.05f;
    [SerializeField, Min(0f)] private float growthPerHit = 0.2f;
    [SerializeField, Min(0.05f)] private float maximumBiteSize = 2.0f;
    [SerializeField, Min(0.05f)] private float hitGroupingDistance = 0.65f;

    [Header("Shape variation")]
    [SerializeField, Range(0f, 0.4f)] private float shapeRandomness = 0.22f;
    [SerializeField, Range(0f, 90f)] private float rotationRandomnessDegrees = 32f;
    [SerializeField, Range(0f, 0.3f)] private float edgeJitter = 0.045f;

    private readonly List<BiteMark> marks = new List<BiteMark>();

    private sealed class BiteMark
    {
        public Vector3 point;
        public Vector3 normal;
        public int hits;
        public Material material;
        public GameObject gameObject;
        public Mesh mesh;
        public float widthScale;
        public float heightScale;
        public float rotationDegrees;
        public Vector2[] outline;
    }

    public bool AddBite(Vector3 hitPoint, Vector3 surfaceNormal, Material cutMaterial)
    {
        if (cutMaterial == null || surfaceNormal.sqrMagnitude < 0.001f)
            return false;

        surfaceNormal.Normalize();
        BiteMark mark = FindMark(hitPoint, surfaceNormal);
        if (mark == null)
        {
            mark = new BiteMark
            {
                point = hitPoint,
                normal = surfaceNormal,
                hits = 0,
                material = cutMaterial
            };
            RandomizeShape(mark);
            CreateMarkObject(mark);
            marks.Add(mark);
        }

        mark.hits++;
        mark.material = cutMaterial;
        RebuildMark(mark);
        return true;
    }

    // TODO: Add several distinct bite silhouettes; jittering one shared outline still looks repetitive.
    private void RandomizeShape(BiteMark mark)
    {
        mark.widthScale = Random.Range(1f - shapeRandomness, 1f + shapeRandomness);
        mark.heightScale = Random.Range(1f - shapeRandomness, 1f + shapeRandomness);
        mark.rotationDegrees = Random.Range(-rotationRandomnessDegrees, rotationRandomnessDegrees);

        // Tall, narrow V-shaped outline with softened corners; jitter is fixed per mark.
        Vector2[] baseOutline = {
            new Vector2(-0.42f, 0.30f), new Vector2(-0.27f, 0.46f),
            new Vector2( 0.00f, 0.49f), new Vector2( 0.30f, 0.42f),
            new Vector2( 0.45f, 0.28f), new Vector2( 0.38f, 0.07f),
            new Vector2( 0.22f,-0.18f), new Vector2( 0.08f,-0.38f),
            new Vector2( 0.00f,-0.50f), new Vector2(-0.10f,-0.39f),
            new Vector2(-0.26f,-0.16f), new Vector2(-0.40f, 0.06f)
        };
        mark.outline = new Vector2[baseOutline.Length];
        for (int i = 0; i < baseOutline.Length; i++)
        {
            Vector2 point = baseOutline[i];
            point.x += Random.Range(-edgeJitter, edgeJitter);
            point.y += Random.Range(-edgeJitter, edgeJitter);
            point.x = Mathf.Clamp(point.x, -0.5f, 0.5f);
            point.y = Mathf.Clamp(point.y, -0.55f, 0.55f);
            mark.outline[i] = point;
        }
    }

    private BiteMark FindMark(Vector3 point, Vector3 normal)
    {
        BiteMark nearest = null;
        float nearestDistance = hitGroupingDistance;
        foreach (BiteMark mark in marks)
        {
            if (Vector3.Dot(mark.normal, normal) < 0.2f)
                continue;
            float distance = Vector3.Distance(mark.point, point);
            if (distance < nearestDistance)
            {
                nearest = mark;
                nearestDistance = distance;
            }
        }
        return nearest;
    }

    private void CreateMarkObject(BiteMark mark)
    {
        mark.gameObject = new GameObject("Wood Bite Overlay");
        mark.gameObject.layer = gameObject.layer;
        mark.gameObject.transform.SetParent(transform, false);
        mark.gameObject.transform.localPosition = Vector3.zero;
        mark.gameObject.transform.localRotation = Quaternion.identity;
        mark.gameObject.transform.localScale = Vector3.one;
        mark.mesh = new Mesh { name = "Wood Bite Overlay Mesh" };
        mark.gameObject.AddComponent<MeshFilter>().sharedMesh = mark.mesh;
        MeshRenderer renderer = mark.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = mark.material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    private void RebuildMark(BiteMark mark)
    {
        Vector3 normal = mark.normal.normalized;
        Vector3 tangent = Vector3.ProjectOnPlane(Vector3.up, normal).normalized;
        if (tangent.sqrMagnitude < 0.001f)
            tangent = Vector3.ProjectOnPlane(Vector3.right, normal).normalized;
        Vector3 across = Vector3.Cross(normal, tangent).normalized;

        float rotation = mark.rotationDegrees * Mathf.Deg2Rad;
        Vector3 rotatedAcross = across * Mathf.Cos(rotation) + tangent * Mathf.Sin(rotation);
        Vector3 rotatedTangent = tangent * Mathf.Cos(rotation) - across * Mathf.Sin(rotation);

        float growth = Mathf.Min((mark.hits - 1) * growthPerHit, maximumBiteSize - Mathf.Max(firstBiteWidth, firstBiteHeight));
        float width = Mathf.Min(firstBiteWidth * mark.widthScale + growth * 0.45f, maximumBiteSize);
        float height = Mathf.Min(firstBiteHeight * mark.heightScale + growth, maximumBiteSize);
        float rimOffset = 0.025f;
        float centerOffset = Mathf.Max(0.004f, rimOffset - 0.004f * (mark.hits - 1));

        Vector3[] worldVertices = new Vector3[mark.outline.Length + 1];
        worldVertices[0] = mark.point + normal * centerOffset;
        for (int i = 0; i < mark.outline.Length; i++)
            worldVertices[i + 1] = mark.point + rotatedAcross * (mark.outline[i].x * width) + rotatedTangent * (mark.outline[i].y * height) + normal * rimOffset;

        Vector3[] localVertices = new Vector3[worldVertices.Length];
        Vector3 localNormal = transform.localToWorldMatrix.transpose.MultiplyVector(normal).normalized;
        Vector3[] normals = new Vector3[worldVertices.Length];
        for (int i = 0; i < worldVertices.Length; i++)
        {
            localVertices[i] = transform.InverseTransformPoint(worldVertices[i]);
            normals[i] = localNormal;
        }

        int[] triangles = new int[mark.outline.Length * 3];
        for (int i = 0; i < mark.outline.Length; i++)
        {
            int next = (i + 1) % mark.outline.Length;
            Vector3 winding = Vector3.Cross(worldVertices[i + 1] - worldVertices[0], worldVertices[next + 1] - worldVertices[0]);
            int offset = i * 3;
            triangles[offset] = 0;
            if (Vector3.Dot(winding, normal) >= 0f)
            {
                triangles[offset + 1] = i + 1;
                triangles[offset + 2] = next + 1;
            }
            else
            {
                triangles[offset + 1] = next + 1;
                triangles[offset + 2] = i + 1;
            }
        }

        mark.mesh.Clear();
        mark.mesh.vertices = localVertices;
        mark.mesh.normals = normals;
        mark.mesh.triangles = triangles;
        mark.mesh.RecalculateBounds();
        MeshRenderer renderer = mark.gameObject.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = mark.material;
    }
}