using JetBrains.Annotations;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

/// <summary>Builds two capped meshes at runtime from the blade's cut plane.</summary>
public static class TreeMeshSlicer
{
    private struct CutVertex
    {
        public Vector3 position;
        public Vector3 normal;
        public Vector2 uv;

        public CutVertex(Vector3 position, Vector3 normal, Vector2 uv)
        {
            this.position = position;
            this.normal = normal;
            this.uv = uv;
        }

        public static CutVertex Lerp(CutVertex a, CutVertex b, float t)
        {
            return new CutVertex(Vector3.Lerp(a.position, b.position, t),
                Vector3.Slerp(a.normal, b.normal, t), Vector2.Lerp(a.uv, b.uv, t));
        }
    }

    private sealed class MeshData //class that creates new meshes after the slice
    {
        public readonly List<Vector3> vertices = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> exterior = new List<int>();
        public readonly List<int> cap = new List<int>();

        public int Add(CutVertex vertex, Vector3 rootPosition)
        {
            vertices.Add(vertex.position - rootPosition);
            normals.Add(vertex.normal);
            uvs.Add(vertex.uv);
            return vertices.Count - 1;
        }

        public void AddTriangle(CutVertex a, CutVertex b, CutVertex c, Vector3 rootPosition)
        {
            exterior.Add(Add(a, rootPosition));
            exterior.Add(Add(b, rootPosition));
            exterior.Add(Add(c, rootPosition));
        }
    }

    // Keep the original signature available to existing callers.
    public static bool TrySlice(
        GameObject tree,
        Vector3 planePoint,
        Vector3 planeNormal,
        Material cutMaterial,
        Vector3 sourceVelocity)
    {
        return TrySlice(tree, planePoint, planeNormal, cutMaterial, sourceVelocity, out _, out _);
    }

    public static bool TrySlice(
        GameObject tree,
        Vector3 planePoint,
        Vector3 planeNormal,
        Material cutMaterial,
        Vector3 sourceVelocity,
        out GameObject positiveHalf,
        out GameObject negativeHalf)
    {
        positiveHalf = null;
        negativeHalf = null;
        if (cutMaterial == null || planeNormal.sqrMagnitude < 0.0001f) // im guessing if there is no cut made, then dont do anything
            return false;

        planeNormal.Normalize(); //instead of fruit, we want source object
        Vector3 rootPosition = tree.transform.position;
        positiveHalf = new GameObject("Sliced Tree Half A"); //Split mesh into two game objects
        negativeHalf = new GameObject("Sliced Tree Half B");
        positiveHalf.transform.position = rootPosition + planeNormal * 0.01f; //puts a little gap along that cut
        negativeHalf.transform.position = rootPosition - planeNormal * 0.01f;

        bool hasPositive = false;
        bool hasNegative = false;
        bool hasSegmentedSources = false;

        MeshFilter[] filters = tree.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            MeshFilter filter = filters[i];
            MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
            if (renderer == null || !renderer.enabled || filter.sharedMesh == null || !filter.sharedMesh.isReadable)
                continue;
            Material outsideMaterial = renderer.sharedMaterial; //what does this do?
            Material capMaterial = outsideMaterial;
            if (cutMaterial != null) {
                capMaterial = cutMaterial; // defauting to the outside material being used fo rthe cap
            }


            TreeLimbSegment sourceSegment = filter.GetComponent<TreeLimbSegment>();
            if (sourceSegment != null)
                hasSegmentedSources = true;
            MeshData positive = new MeshData();
            MeshData negative = new MeshData();
            SliceMesh(filter, planePoint, planeNormal, rootPosition, positive, negative);
            if (positive.exterior.Count > 0)
            {
                GameObject positivePiece = CreatePiece("Positive Piece", positiveHalf.transform, positive, outsideMaterial, capMaterial);
                if (sourceSegment != null) sourceSegment.ConfigureSlicedPiece(positivePiece);
                hasPositive = true;
            }
            if (negative.exterior.Count > 0)
            {
                GameObject negativePiece = CreatePiece("Negative Piece", negativeHalf.transform, negative, outsideMaterial, capMaterial);
                if (sourceSegment != null) sourceSegment.ConfigureSlicedPiece(negativePiece);
                hasNegative = true;
            }
        }

        if (!hasPositive || !hasNegative)
        {
            Object.Destroy(positiveHalf);
            Object.Destroy(negativeHalf);
            return false;
        }



      
//falling phsyics

        CapsuleCollider fallingCollider = positiveHalf.AddComponent<CapsuleCollider>();
        MeshCollider stumpCollider = negativeHalf.AddComponent<MeshCollider>();
        MeshFilter stumpMesh = negativeHalf.GetComponentInChildren<MeshFilter>();
        stumpCollider.sharedMesh = stumpMesh.sharedMesh;
        if (hasSegmentedSources)
        {
            // Segment colliders preserve separate trunk and branch hit routing.
            fallingCollider.enabled = false;
            stumpCollider.enabled = false;
        }

        MeshFilter meshFilter = positiveHalf.GetComponentInChildren<MeshFilter>();

        if (meshFilter != null && meshFilter.sharedMesh != null) //resizing the capsule around the falling piece
        {
            Bounds meshBounds = meshFilter.sharedMesh.bounds;
            fallingCollider.center = meshBounds.center;
            float capsuleRadius = Mathf.Min(meshBounds.size.x, meshBounds.size.z) * 0.12f;
            capsuleRadius = Mathf.Min(capsuleRadius, meshBounds.size.y * 0.45f);
            fallingCollider.radius = Mathf.Max(0.1f, capsuleRadius);
            fallingCollider.height = Mathf.Max(meshBounds.size.y, fallingCollider.radius * 2f);
        }

        Rigidbody fallingBody = positiveHalf.AddComponent<Rigidbody>();


      

        return true;
    }

    private sealed class BiteEdgeUse
    {
        public int removed;
        public int kept;
    }

    private static readonly HashSet<Mesh> refinedBiteMeshes = new HashSet<Mesh>();

    private static Mesh GetRuntimeMeshForBite(MeshCollider hitCollider)
    {
        if (hitCollider == null)
            return null;

        MeshFilter meshFilter = hitCollider.GetComponent<MeshFilter>();
        if (meshFilter == null || meshFilter.sharedMesh == null || !meshFilter.sharedMesh.isReadable)
            return null;

        Mesh sourceMesh = meshFilter.sharedMesh;
        if (refinedBiteMeshes.Contains(sourceMesh))
            return sourceMesh;

        Mesh runtimeCopy = Object.Instantiate(sourceMesh);
        Mesh refinedMesh = SubdivideMesh(runtimeCopy, 1);
        Object.Destroy(runtimeCopy);
        if (refinedMesh == null)
            return null;

        meshFilter.sharedMesh = refinedMesh;
        hitCollider.sharedMesh = null;
        hitCollider.sharedMesh = refinedMesh;
        refinedBiteMeshes.Add(refinedMesh);
        return refinedMesh;
    }

    private static Mesh SubdivideMesh(Mesh source, int passes)
    {
        Vector3[] sourceVertices = source.vertices;
        Vector2[] sourceUvs = source.uv;
        Color[] sourceColors = source.colors;
        if (sourceVertices.Length == 0)
            return null;

        List<Vector3> vertices = new List<Vector3>(sourceVertices);
        List<Vector2> uvs = sourceUvs.Length == sourceVertices.Length
            ? new List<Vector2>(sourceUvs)
            : new List<Vector2>();
        List<Color> colors = sourceColors.Length == sourceVertices.Length
            ? new List<Color>(sourceColors)
            : new List<Color>();
        int submeshCount = source.subMeshCount;
        List<int[]> trianglesBySubmesh = new List<int[]>(submeshCount);
        for (int submesh = 0; submesh < submeshCount; submesh++)
            trianglesBySubmesh.Add(source.GetTriangles(submesh));

        for (int pass = 0; pass < passes; pass++)
        {
            Dictionary<ulong, int> midpointIndices = new Dictionary<ulong, int>();

            int GetMidpoint(int first, int second)
            {
                int low = Mathf.Min(first, second);
                int high = Mathf.Max(first, second);
                ulong key = ((ulong)(uint)low << 32) | (uint)high;
                if (midpointIndices.TryGetValue(key, out int existing))
                    return existing;

                int index = vertices.Count;
                vertices.Add((vertices[first] + vertices[second]) * 0.5f);
                if (uvs.Count > 0)
                    uvs.Add((uvs[first] + uvs[second]) * 0.5f);
                if (colors.Count > 0)
                    colors.Add((colors[first] + colors[second]) * 0.5f);
                midpointIndices.Add(key, index);
                return index;
            }

            for (int submesh = 0; submesh < submeshCount; submesh++)
            {
                int[] oldTriangles = trianglesBySubmesh[submesh];
                List<int> refinedTriangles = new List<int>(oldTriangles.Length * 4);

                for (int i = 0; i < oldTriangles.Length; i += 3)
                {
                    int a = oldTriangles[i];
                    int b = oldTriangles[i + 1];
                    int c = oldTriangles[i + 2];
                    int ab = GetMidpoint(a, b);
                    int bc = GetMidpoint(b, c);
                    int ca = GetMidpoint(c, a);

                    refinedTriangles.Add(a); refinedTriangles.Add(ab); refinedTriangles.Add(ca);
                    refinedTriangles.Add(ab); refinedTriangles.Add(b); refinedTriangles.Add(bc);
                    refinedTriangles.Add(ca); refinedTriangles.Add(bc); refinedTriangles.Add(c);
                    refinedTriangles.Add(ab); refinedTriangles.Add(bc); refinedTriangles.Add(ca);
                }

                trianglesBySubmesh[submesh] = refinedTriangles.ToArray();
            }
        }

        Mesh refined = new Mesh { name = source.name + " Bite Detail" };
        refined.indexFormat = vertices.Count > 65535
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        refined.SetVertices(vertices);
        refined.subMeshCount = submeshCount;
        for (int submesh = 0; submesh < submeshCount; submesh++)
            refined.SetTriangles(trianglesBySubmesh[submesh], submesh, false);
        if (uvs.Count == vertices.Count)
            refined.SetUVs(0, uvs);
        if (colors.Count == vertices.Count)
            refined.SetColors(colors);
        refined.RecalculateNormals();
        if (uvs.Count == vertices.Count)
            refined.RecalculateTangents();
        refined.RecalculateBounds();
        return refined;
    }

    public static bool TryCarveBite(
        MeshCollider hitCollider,
        Vector3 hitPoint,
        Vector3 outward,
        float biteRadius,
        float biteDepth,
        Material cutMaterial)
    {
        if (hitCollider == null || outward.sqrMagnitude < 0.0001f || biteRadius <= 0f || biteDepth <= 0f)
            return false;

        Mesh mesh = GetRuntimeMeshForBite(hitCollider);
        if (mesh == null)
            return false;

        Transform meshTransform = hitCollider.transform;
        Vector3[] vertices = mesh.vertices;
        int[] weldedVertices = BuildWeldedVertexMap(vertices, mesh.bounds.size);
        int submeshCount = mesh.subMeshCount;
        List<int[]> submeshTriangles = new List<int[]>(submeshCount);
        List<int> allTriangles = new List<int>();

        for (int submesh = 0; submesh < submeshCount; submesh++)
        {
            int[] triangles = mesh.GetTriangles(submesh);
            submeshTriangles.Add(triangles);
            allTriangles.AddRange(triangles);
        }

        if (allTriangles.Count < 3)
            return false;

        outward.Normalize();
        Vector3 axisX = Vector3.Cross(Vector3.up, outward);
        if (axisX.sqrMagnitude < 0.0001f)
            axisX = Vector3.Cross(Vector3.right, outward);
        axisX.Normalize();
        Vector3 axisY = Vector3.Cross(outward, axisX).normalized;

        int triangleCount = allTriangles.Count / 3;
        bool[] removeTriangle = new bool[triangleCount];
        int nearestFrontTriangle = -1;
        float nearestDistance = float.MaxValue;
        float maxInwardDepth = Mathf.Max(biteDepth * 1.5f, 0.08f);
        float maxOutwardOffset = Mathf.Min(biteRadius * 0.15f, 0.12f);

        for (int triangle = 0; triangle < triangleCount; triangle++)
        {
            Vector3 a = meshTransform.TransformPoint(vertices[allTriangles[triangle * 3]]);
            Vector3 b = meshTransform.TransformPoint(vertices[allTriangles[triangle * 3 + 1]]);
            Vector3 c = meshTransform.TransformPoint(vertices[allTriangles[triangle * 3 + 2]]);
            Vector3 triangleCenter = (a + b + c) / 3f;
            Vector3 offset = triangleCenter - hitPoint;
            float x = Vector3.Dot(offset, axisX);
            float y = Vector3.Dot(offset, axisY);
            float distanceSquared = x * x + y * y;
            float depthFromStruckSurface = Vector3.Dot(offset, outward);
            bool nearStruckSurface =
                depthFromStruckSurface >= -maxInwardDepth &&
                depthFromStruckSurface <= maxOutwardOffset;

            if (nearStruckSurface && distanceSquared < nearestDistance)
            {
                nearestDistance = distanceSquared;
                nearestFrontTriangle = triangle;
            }

            removeTriangle[triangle] =
                nearStruckSurface && distanceSquared <= biteRadius * biteRadius;
        }

        // Keep the cut local to the front surface; never select a triangle on the far side.
        if (nearestFrontTriangle < 0)
            return false;
        removeTriangle[nearestFrontTriangle] = true;

        Dictionary<ulong, BiteEdgeUse> edges = new Dictionary<ulong, BiteEdgeUse>();
        for (int triangle = 0; triangle < triangleCount; triangle++)
        {
            int a = allTriangles[triangle * 3];
            int b = allTriangles[triangle * 3 + 1];
            int c = allTriangles[triangle * 3 + 2];
            // Previous index-only edge: //             AddBiteEdge(edges, a, b, removeTriangle[triangle]);
            AddBiteEdge(edges, weldedVertices[a], weldedVertices[b], removeTriangle[triangle]);
            // Previous index-only edge: //             AddBiteEdge(edges, b, c, removeTriangle[triangle]);
            AddBiteEdge(edges, weldedVertices[b], weldedVertices[c], removeTriangle[triangle]);
            // Previous index-only edge: //             AddBiteEdge(edges, c, a, removeTriangle[triangle]);
            AddBiteEdge(edges, weldedVertices[c], weldedVertices[a], removeTriangle[triangle]);
        }

        Dictionary<int, List<int>> boundaryNeighbors = new Dictionary<int, List<int>>();
        foreach (KeyValuePair<ulong, BiteEdgeUse> pair in edges)
        {
            BiteEdgeUse use = pair.Value;
            if (use.removed == 0 || use.kept == 0)
                continue;

            int first = (int)(pair.Key >> 32);
            int second = (int)(uint)pair.Key;
            AddBoundaryNeighbor(boundaryNeighbors, first, second);
            AddBoundaryNeighbor(boundaryNeighbors, second, first);
        }

        if (boundaryNeighbors.Count < 3)
            return false;

        foreach (KeyValuePair<int, List<int>> pair in boundaryNeighbors)
        {
            if (pair.Value.Count != 2)
            {
                Debug.LogWarning("Bite boundary is not a single clean loop; no triangles were removed.", hitCollider);
                return false;
            }
        }

        List<int> rim = new List<int>();
        int startVertex = -1;
        foreach (int vertexIndex in boundaryNeighbors.Keys)
        {
            startVertex = vertexIndex;
            break;
        }

        int previousVertex = -1;
        int currentVertex = startVertex;
        for (int i = 0; i <= boundaryNeighbors.Count; i++)
        {
            if (rim.Contains(currentVertex))
                break;

            rim.Add(currentVertex);
            List<int> neighbors = boundaryNeighbors[currentVertex];
            int nextVertex = neighbors[0] == previousVertex ? neighbors[1] : neighbors[0];
            previousVertex = currentVertex;
            currentVertex = nextVertex;
        }

        if (currentVertex != startVertex || rim.Count != boundaryNeighbors.Count)
        {
            Debug.LogWarning("Could not trace the entire bite boundary; no triangles were removed.", hitCollider);
            return false;
        }

        Vector3 rimCenter = Vector3.zero;
        for (int i = 0; i < rim.Count; i++)
            rimCenter += meshTransform.TransformPoint(vertices[rim[i]]);
        rimCenter /= rim.Count;

        List<Vector3> capVertices = new List<Vector3>();
        List<int> capTriangles = new List<int>();
        capVertices.Add(meshTransform.InverseTransformPoint(rimCenter - outward * biteDepth));

        for (int i = 0; i < rim.Count; i++)
            capVertices.Add(meshTransform.InverseTransformPoint(meshTransform.TransformPoint(vertices[rim[i]]) - outward * 0.002f));

        for (int i = 0; i < rim.Count; i++)
        {
            int next = (i + 1) % rim.Count;
            int second = i + 1;
            int third = next + 1;
            Vector3 p0 = meshTransform.TransformPoint(capVertices[0]);
            Vector3 p1 = meshTransform.TransformPoint(capVertices[second]);
            Vector3 p2 = meshTransform.TransformPoint(capVertices[third]);

            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), outward) < 0f)
            {
                int swap = second;
                second = third;
                third = swap;
            }

            capTriangles.Add(0);
            capTriangles.Add(second);
            capTriangles.Add(third);
        }

        int globalTriangle = 0;
        for (int submesh = 0; submesh < submeshCount; submesh++)
        {
            int[] oldTriangles = submeshTriangles[submesh];
            List<int> keptTriangles = new List<int>(oldTriangles.Length);
            for (int i = 0; i < oldTriangles.Length; i += 3, globalTriangle++)
            {
                if (removeTriangle[globalTriangle])
                    continue;
                keptTriangles.Add(oldTriangles[i]);
                keptTriangles.Add(oldTriangles[i + 1]);
                keptTriangles.Add(oldTriangles[i + 2]);
            }
            mesh.SetTriangles(keptTriangles, submesh, false);
        }

        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        hitCollider.sharedMesh = null;
        hitCollider.sharedMesh = mesh;

        Mesh biteMesh = new Mesh { name = "Wood Bite Interior Mesh" };
        biteMesh.SetVertices(capVertices);
        biteMesh.SetTriangles(capTriangles, 0);
        biteMesh.RecalculateNormals();
        biteMesh.RecalculateBounds();

        GameObject interior = new GameObject("Wood Bite Interior");
        interior.transform.SetParent(meshTransform, false);
        interior.AddComponent<MeshFilter>().sharedMesh = biteMesh;

        MeshRenderer sourceRenderer = hitCollider.GetComponent<MeshRenderer>();
        MeshRenderer interiorRenderer = interior.AddComponent<MeshRenderer>();
        if (cutMaterial == null && sourceRenderer != null)
            cutMaterial = sourceRenderer.sharedMaterial;
        interiorRenderer.sharedMaterial = cutMaterial;

        return true;
    }

    private static int[] BuildWeldedVertexMap(Vector3[] vertices, Vector3 meshSize)
    {
        // Imported meshes often duplicate coincident vertices at UV and normal seams.
        // Use quantized positions for boundary connectivity while preserving the original mesh vertices.
        float epsilon = Mathf.Max(meshSize.magnitude * 0.00001f, 0.000001f);
        float inverseEpsilon = 1f / epsilon;
        Dictionary<Vector3Int, int> representativeByPosition = new Dictionary<Vector3Int, int>();
        int[] canonical = new int[vertices.Length];

        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 vertex = vertices[i];
            Vector3Int key = new Vector3Int(
                Mathf.RoundToInt(vertex.x * inverseEpsilon),
                Mathf.RoundToInt(vertex.y * inverseEpsilon),
                Mathf.RoundToInt(vertex.z * inverseEpsilon));
            if (!representativeByPosition.TryGetValue(key, out int representative))
            {
                representative = i;
                representativeByPosition.Add(key, representative);
            }
            canonical[i] = representative;
        }

        return canonical;
    }
    private static void AddBiteEdge(Dictionary<ulong, BiteEdgeUse> edges, int first, int second, bool removed)
    {
        uint low = (uint)Mathf.Min(first, second);
        uint high = (uint)Mathf.Max(first, second);
        ulong key = ((ulong)low << 32) | high;

        if (!edges.TryGetValue(key, out BiteEdgeUse use))
        {
            use = new BiteEdgeUse();
            edges.Add(key, use);
        }

        if (removed)
            use.removed++;
        else
            use.kept++;
    }

    private static void AddBoundaryNeighbor(Dictionary<int, List<int>> neighbors, int vertex, int neighbor)
    {
        if (!neighbors.TryGetValue(vertex, out List<int> list))
        {
            list = new List<int>();
            neighbors.Add(vertex, list);
        }
        if (!list.Contains(neighbor))
            list.Add(neighbor);
    }

    private static void SliceMesh(MeshFilter filter, Vector3 planePoint, Vector3 planeNormal, Vector3 rootPosition,
        MeshData positive, MeshData negative)
    {
        Mesh mesh = filter.sharedMesh;
        Vector3[] positions = mesh.vertices;
        Vector3[] meshNormals = mesh.normals;
        Vector2[] meshUvs = mesh.uv;
        int[] triangles = mesh.triangles;
        List<CutVertex> capPoints = new List<CutVertex>();

        for (int i = 0; i < triangles.Length; i += 3)
        {
            CutVertex a = CreateVertex(filter.transform, positions[triangles[i]], meshNormals, meshUvs, triangles[i]);
            CutVertex b = CreateVertex(filter.transform, positions[triangles[i + 1]], meshNormals, meshUvs, triangles[i + 1]);
            CutVertex c = CreateVertex(filter.transform, positions[triangles[i + 2]], meshNormals, meshUvs, triangles[i + 2]);
            AddIntersections(a, b, c, planePoint, planeNormal, capPoints);
            AddClippedTriangle(a, b, c, planePoint, planeNormal, true, positive, rootPosition);
            AddClippedTriangle(a, b, c, planePoint, planeNormal, false, negative, rootPosition);
        }

        AddCap(capPoints, planeNormal, positive, negative, rootPosition);
    }

    private static CutVertex CreateVertex(Transform transform, Vector3 position, Vector3[] normals, Vector2[] uvs, int index)
    {
        Vector3 normal = normals != null && normals.Length > index ? transform.TransformDirection(normals[index]).normalized : Vector3.up;
        Vector2 uv = uvs != null && uvs.Length > index ? uvs[index] : Vector2.zero;
        return new CutVertex(transform.TransformPoint(position), normal, uv);
    }

    private static void AddIntersections(CutVertex a, CutVertex b, CutVertex c, Vector3 point, Vector3 normal,
        List<CutVertex> intersections)
    {
        AddIntersection(a, b, point, normal, intersections);
        AddIntersection(b, c, point, normal, intersections);
        AddIntersection(c, a, point, normal, intersections);
    }

    private static void AddIntersection(CutVertex a, CutVertex b, Vector3 point, Vector3 normal, List<CutVertex> intersections)
    {
        float da = Vector3.Dot(a.position - point, normal);
        float db = Vector3.Dot(b.position - point, normal);
        if ((da > 0f && db < 0f) || (da < 0f && db > 0f))
            intersections.Add(CutVertex.Lerp(a, b, da / (da - db)));
    }

    private static void AddClippedTriangle(CutVertex a, CutVertex b, CutVertex c, Vector3 point, Vector3 normal,
        bool keepPositive, MeshData output, Vector3 rootPosition)
    {
        List<CutVertex> input = new List<CutVertex>(3) { a, b, c };
        List<CutVertex> clipped = new List<CutVertex>(4);
        for (int i = 0; i < input.Count; i++)
        {
            CutVertex current = input[i];
            CutVertex next = input[(i + 1) % input.Count];
            float currentDistance = Vector3.Dot(current.position - point, normal);
            float nextDistance = Vector3.Dot(next.position - point, normal);
            bool currentInside = keepPositive ? currentDistance >= 0f : currentDistance <= 0f;
            bool nextInside = keepPositive ? nextDistance >= 0f : nextDistance <= 0f;

            if (currentInside)
                clipped.Add(current);
            if (currentInside != nextInside)
                clipped.Add(CutVertex.Lerp(current, next, currentDistance / (currentDistance - nextDistance)));
        }

        for (int i = 1; i < clipped.Count - 1; i++)
            output.AddTriangle(clipped[0], clipped[i], clipped[i + 1], rootPosition);
    }

    private static void AddCap(List<CutVertex> points, Vector3 normal, MeshData positive, MeshData negative, Vector3 rootPosition)
    {
        List<CutVertex> unique = new List<CutVertex>();
        for (int i = 0; i < points.Count; i++)
        {
            bool duplicate = false;
            for (int j = 0; j < unique.Count; j++)
                if ((unique[j].position - points[i].position).sqrMagnitude < 0.000001f)
                    duplicate = true;
            if (!duplicate)
                unique.Add(points[i]);
        }
        if (unique.Count < 3)
            return;

        Vector3 center = Vector3.zero;
        for (int i = 0; i < unique.Count; i++) center += unique[i].position;
        center /= unique.Count;
        Vector3 axisX = Vector3.Cross(normal, Mathf.Abs(normal.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
        Vector3 axisY = Vector3.Cross(normal, axisX);
        unique.Sort((left, right) => Mathf.Atan2(Vector3.Dot(left.position - center, axisY), Vector3.Dot(left.position - center, axisX))
            .CompareTo(Mathf.Atan2(Vector3.Dot(right.position - center, axisY), Vector3.Dot(right.position - center, axisX))));

        int positiveCenter = positive.Add(new CutVertex(center, -normal, Vector2.zero), rootPosition);
        int negativeCenter = negative.Add(new CutVertex(center, normal, Vector2.zero), rootPosition);
        int[] positiveRing = new int[unique.Count];
        int[] negativeRing = new int[unique.Count];
        for (int i = 0; i < unique.Count; i++)
        {
            positiveRing[i] = positive.Add(new CutVertex(unique[i].position, -normal, Vector2.zero), rootPosition);
            negativeRing[i] = negative.Add(new CutVertex(unique[i].position, normal, Vector2.zero), rootPosition);
        }
        for (int i = 0; i < unique.Count; i++)
        {
            int next = (i + 1) % unique.Count;
            positive.cap.Add(positiveCenter); positive.cap.Add(positiveRing[next]); positive.cap.Add(positiveRing[i]);
            negative.cap.Add(negativeCenter); negative.cap.Add(negativeRing[i]); negative.cap.Add(negativeRing[next]);
        }
    }

    private static GameObject CreatePiece(string name, Transform parent, MeshData data, Material exterior, Material cutMaterial)
    {
        GameObject piece = new GameObject(name);
        piece.transform.SetParent(parent, false);
        Mesh mesh = new Mesh { name = name + " Mesh" };
        mesh.SetVertices(data.vertices);
        mesh.SetNormals(data.normals);
        mesh.SetUVs(0, data.uvs);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(data.exterior, 0);
        mesh.SetTriangles(data.cap, 1);
        mesh.RecalculateBounds();

        piece.AddComponent<MeshFilter>().sharedMesh = mesh;
        piece.AddComponent<MeshRenderer>().sharedMaterials = new[] { exterior, cutMaterial };
        return piece;
    }

    private static void AddCapsuleCollider(GameObject half)
    {
      
        CapsuleCollider capsule = half.AddComponent<CapsuleCollider>();
    }
}