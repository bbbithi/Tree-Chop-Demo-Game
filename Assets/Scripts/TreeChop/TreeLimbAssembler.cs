using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Turns disconnected triangles in a combined tree mesh into independent limb objects.</summary>
public static class TreeLimbAssembler
{
    private struct Triangle
    {
        public int submesh;
        public int a;
        public int b;
        public int c;
    }

    public static void Assemble(TreeSliceTarget target, int detachAfterHits = 5, ChoppingAxe choppingAxe = null, Material cutMaterial = null)
    {
        if (target == null)
            return;

        bool assembledAny = false;

        MeshFilter[] filters = target.GetComponentsInChildren<MeshFilter>(true);
        foreach (MeshFilter filter in filters)
        {
            if (filter == null || filter.sharedMesh == null || filter.GetComponent<TreeLimbSegment>() != null)
                continue;

            MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
            MeshCollider sourceCollider = filter.GetComponent<MeshCollider>();
            if (renderer == null || !renderer.enabled || sourceCollider == null || !filter.sharedMesh.isReadable)
                continue;

            Mesh sourceMesh = filter.sharedMesh;
            List<List<Triangle>> components = FindTriangleComponents(sourceMesh);
            if (components.Count == 0)
                continue;

            float lowestWorldY = float.PositiveInfinity;
            int baseComponent = 0;
            List<Mesh> pieceMeshes = new List<Mesh>(components.Count);
            for (int i = 0; i < components.Count; i++)
            {
                Mesh piece = BuildPieceMesh(sourceMesh, components[i], i);
                pieceMeshes.Add(piece);
                Bounds localBounds = piece.bounds;
                float worldBottom = float.PositiveInfinity;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 local = localBounds.center + Vector3.Scale(localBounds.extents, new Vector3(
                        (corner & 1) == 0 ? -1f : 1f,
                        (corner & 2) == 0 ? -1f : 1f,
                        (corner & 4) == 0 ? -1f : 1f));
                    worldBottom = Mathf.Min(worldBottom, filter.transform.TransformPoint(local).y);
                }
                if (worldBottom < lowestWorldY)
                {
                    lowestWorldY = worldBottom;
                    baseComponent = i;
                }
            }
            for (int i = 0; i < pieceMeshes.Count; i++)
            {
                GameObject piece = new GameObject($"Tree Limb Segment {i + 1:00}");
                piece.layer = filter.gameObject.layer;
                piece.transform.SetParent(filter.transform, false);
                piece.transform.localPosition = Vector3.zero;
                piece.transform.localRotation = Quaternion.identity;
                piece.transform.localScale = Vector3.one;
                piece.AddComponent<MeshFilter>().sharedMesh = pieceMeshes[i];
                piece.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
                MeshCollider collider = piece.AddComponent<MeshCollider>();
                collider.sharedMesh = pieceMeshes[i];
                piece.AddComponent<TreeLimbSegment>().Configure(i != baseComponent, detachAfterHits, choppingAxe, cutMaterial, i != baseComponent);
            }

            renderer.enabled = false;
            sourceCollider.enabled = false;
            assembledAny = true;
        }

        if (assembledAny)
            foreach (Collider collider in target.GetComponents<Collider>())
                if (collider != null) collider.enabled = false;
    }

    private static List<List<Triangle>> FindTriangleComponents(Mesh mesh)
    {
        List<Triangle> triangles = new List<Triangle>();
        for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
        {
            if (mesh.GetTopology(submesh) != MeshTopology.Triangles)
                continue;
            int[] indices = mesh.GetTriangles(submesh);
            for (int i = 0; i + 2 < indices.Length; i += 3)
                triangles.Add(new Triangle { submesh = submesh, a = indices[i], b = indices[i + 1], c = indices[i + 2] });
        }
        if (triangles.Count == 0)
            return new List<List<Triangle>>();

        int[] welded = BuildWeldedMap(mesh.vertices, mesh.bounds.size);
        Dictionary<ulong, List<int>> trianglesByEdge = new Dictionary<ulong, List<int>>();
        for (int i = 0; i < triangles.Count; i++)
        {
            Triangle t = triangles[i];
            AddEdge(trianglesByEdge, welded[t.a], welded[t.b], i);
            AddEdge(trianglesByEdge, welded[t.b], welded[t.c], i);
            AddEdge(trianglesByEdge, welded[t.c], welded[t.a], i);
        }

        bool[] visited = new bool[triangles.Count];
        List<List<Triangle>> components = new List<List<Triangle>>();
        Queue<int> queue = new Queue<int>();
        for (int start = 0; start < triangles.Count; start++)
        {
            if (visited[start])
                continue;
            List<Triangle> component = new List<Triangle>();
            visited[start] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                Triangle t = triangles[current];
                component.Add(t);
                VisitEdge(welded[t.a], welded[t.b], current, trianglesByEdge, visited, queue);
                VisitEdge(welded[t.b], welded[t.c], current, trianglesByEdge, visited, queue);
                VisitEdge(welded[t.c], welded[t.a], current, trianglesByEdge, visited, queue);
            }
            components.Add(component);
        }
        return components;
    }

    private static Mesh BuildPieceMesh(Mesh source, List<Triangle> triangles, int index)
    {
        Vector3[] sourceVertices = source.vertices;
        Vector3[] sourceNormals = source.normals;
        Vector2[] sourceUvs = source.uv;
        Color[] sourceColors = source.colors;
        Dictionary<int, int> remap = new Dictionary<int, int>();
        List<Vector3> vertices = new List<Vector3>();
        List<Vector3> normals = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<Color> colors = new List<Color>();
        List<int>[] submeshTriangles = new List<int>[source.subMeshCount];
        for (int i = 0; i < submeshTriangles.Length; i++)
            submeshTriangles[i] = new List<int>();

        int MapVertex(int sourceIndex)
        {
            if (remap.TryGetValue(sourceIndex, out int mapped))
                return mapped;
            mapped = vertices.Count;
            remap.Add(sourceIndex, mapped);
            vertices.Add(sourceVertices[sourceIndex]);
            if (sourceNormals.Length == sourceVertices.Length) normals.Add(sourceNormals[sourceIndex]);
            if (sourceUvs.Length == sourceVertices.Length) uvs.Add(sourceUvs[sourceIndex]);
            if (sourceColors.Length == sourceVertices.Length) colors.Add(sourceColors[sourceIndex]);
            return mapped;
        }

        foreach (Triangle t in triangles)
        {
            List<int> output = submeshTriangles[t.submesh];
            output.Add(MapVertex(t.a));
            output.Add(MapVertex(t.b));
            output.Add(MapVertex(t.c));
        }

        Mesh piece = new Mesh { name = $"Tree Limb Mesh {index + 1:00}" };
        piece.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        piece.SetVertices(vertices);
        piece.subMeshCount = source.subMeshCount;
        for (int i = 0; i < submeshTriangles.Length; i++)
            piece.SetTriangles(submeshTriangles[i], i, false);
        if (normals.Count == vertices.Count) piece.SetNormals(normals);
        else piece.RecalculateNormals();
        if (uvs.Count == vertices.Count) piece.SetUVs(0, uvs);
        if (colors.Count == vertices.Count) piece.SetColors(colors);
        piece.RecalculateBounds();
        return piece;
    }

    private static int[] BuildWeldedMap(Vector3[] vertices, Vector3 size)
    {
        float epsilon = Mathf.Max(size.magnitude * 0.00001f, 0.000001f);
        float inverse = 1f / epsilon;
        Dictionary<Vector3Int, int> canonicalByPosition = new Dictionary<Vector3Int, int>();
        int[] canonical = new int[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = vertices[i];
            Vector3Int key = new Vector3Int(Mathf.RoundToInt(p.x * inverse), Mathf.RoundToInt(p.y * inverse), Mathf.RoundToInt(p.z * inverse));
            if (!canonicalByPosition.TryGetValue(key, out int id))
            {
                id = i;
                canonicalByPosition.Add(key, id);
            }
            canonical[i] = id;
        }
        return canonical;
    }

    private static void AddEdge(Dictionary<ulong, List<int>> map, int a, int b, int triangle)
    {
        uint low = (uint)Mathf.Min(a, b);
        uint high = (uint)Mathf.Max(a, b);
        ulong key = ((ulong)low << 32) | high;
        if (!map.TryGetValue(key, out List<int> list))
        {
            list = new List<int>();
            map.Add(key, list);
        }
        list.Add(triangle);
    }

    private static void VisitEdge(int a, int b, int current, Dictionary<ulong, List<int>> map, bool[] visited, Queue<int> queue)
    {
        uint low = (uint)Mathf.Min(a, b);
        uint high = (uint)Mathf.Max(a, b);
        ulong key = ((ulong)low << 32) | high;
        if (!map.TryGetValue(key, out List<int> list))
            return;
        foreach (int neighbor in list)
            if (neighbor != current && !visited[neighbor])
            {
                visited[neighbor] = true;
                queue.Enqueue(neighbor);
            }
    }
}
