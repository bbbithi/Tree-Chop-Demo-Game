#if false
// Previous target handler retained for reference.
using Unity.AppUI.Redux;
using UnityEngine;

public class TreeSliceTarget : MonoBehaviour 
{
    [SerializeField] private ChoppingAxe axe; // reference to axe script
    private float baseCutHeight = 2f; // how high the axe can hit the base and it still counts as a base aka height in world units

    [SerializeField] private Material cutMaterial;
    public Material CutMaterial => cutMaterial; //material provided for inside the cut
    private float baseCutTopY; // highest world-space Y position allowed for a base hit

    private void Awake() //called when tree object is initialized
    {
        Renderer treeRenderer = GetComponentInChildren<Renderer>(); ///Looking for a mesh renderer on the tree/its children

        if (treeRenderer == null)
        {
            Debug.LogError("TreeSliceTarget needs a Renderer on the tree or one of its children.", this);
            return;
        }

        baseCutTopY = treeRenderer.bounds.min.y + baseCutHeight; // calculating height in terms of world units ?
    }

    private void OnEnable()
    {
        // Axe hits are handled by TreeChopBase so bites can accumulate.
        // Keep the full-tree slice handler below for a later separation trigger.
        // if (axe != null)
        //     axe.Hit += HandleAxeHit;
        // else
        //     Debug.LogError("Assign the ChoppingAxe in the TreeSliceTarget Inspector.", this);
    }

    private void OnDisable()
    {
        // Matching unsubscribe for the disabled axe-hit subscription above.
        // if (axe != null)
        //     axe.Hit -= HandleAxeHit;
    }

    private void HandleAxeHit( 
        ChoppingAxe source, //fill the parameters below
        Collider hitCollider,
        Vector3 hitPoint,
        Vector3 cutPlaneNormal,
        Vector3 swingVelocity) 
    {
        //    bool validHit = true;
        //    if (hitCollider.GetComponentInParent<TreeSliceTarget>() != this) // this refers to this specifc treeslicetarget object
        //        validHit = false;
        //        return;

        //if (hitPoint.y > baseCutTopY) //if hit is too high, it doesn't count
            //validHit = false;
        //return;

        if (hitCollider.GetComponentInParent<TreeSliceTarget>() != this) //asks if it has hit this specific tree; if not, exit the method
            return;

        bool didSlice = TreeMeshSlicer.TrySlice( //calling this from the mesh slicer and feeding it info abot the cut
            gameObject,
            hitPoint,
            cutPlaneNormal,
            cutMaterial,
            swingVelocity);

        Vector3 planeNormal = cutPlaneNormal.normalized;
        float angleFromHorizontal = Mathf.Acos(
            Mathf.Clamp01(Mathf.Abs(Vector3.Dot(planeNormal, Vector3.up)))) * Mathf.Rad2Deg;

        Debug.Log(
            $"TREE HIT | Tilt: {angleFromHorizontal:F1} degrees from horizontal | Slice succeeded: {didSlice} | Hit: {hitPoint:F3} | Plane normal: {planeNormal:F3}",
            this);

        if (didSlice)
            Destroy(gameObject);


        //Debug.Log(
        //    $"Base hit at {hitPoint}; cut-plane normal {cutPlaneNormal}; swing velocity {swingVelocity}; is this a valid hit? {validHit}",
        //    this);
        //after this part is where you would take us to the mesh slicer code
    }

    public bool TrySliceAtGuideHeight(float height) //this is the method that we call to split the mesh. 
    {
        Collider treeCollider = GetComponent<Collider>();

        if (treeCollider == null)
        {
            Debug.LogError("Tree needs a collider to find the cut center.", this);
            return false;
        }

        Vector3 center = treeCollider.bounds.center;
        Vector3 planePoint = new Vector3(center.x, height, center.z);

        bool didSlice = TreeMeshSlicer.TrySlice(
            gameObject,
            planePoint,
            Vector3.up,
            cutMaterial,
            Vector3.zero);

        if (didSlice)
            Destroy(gameObject);

        return didSlice;
    }
}

#endif

using UnityEngine;

// Owns the repeated trunk slices after bite health reaches zero.
public sealed class TreeSliceTarget : MonoBehaviour
{
    [SerializeField] private ChoppingAxe axe;
    [SerializeField, Min(0.1f)] private float baseCutHeight = 1.2f;
    [SerializeField] private Material cutMaterial;

    public Material CutMaterial => cutMaterial;
    public float BaseCutHeight
    {
        get
        {
            Renderer treeRenderer = GetComponentInChildren<Renderer>();
            return treeRenderer != null ? treeRenderer.bounds.min.y + baseCutHeight : transform.position.y + baseCutHeight;
        }
    }

    private void ConfigureNextTrunkPiece(GameObject piece, TreeChopBase sourceChop, ChoppingAxe axeToUse)
    {
        piece.SetActive(false);
        TreeSliceTarget nextTarget = piece.AddComponent<TreeSliceTarget>();
        nextTarget.axe = axeToUse;
        nextTarget.baseCutHeight = baseCutHeight;
        nextTarget.cutMaterial = cutMaterial;

        TreeChopBase nextChop = piece.AddComponent<TreeChopBase>();
        nextChop.ConfigureForRecursiveSlice(axeToUse, sourceChop.HitsToFall, sourceChop.BiteMergeDistance);
        piece.SetActive(true);
    }





    private void ConfigureFallenTreePiece(GameObject piece, ChoppingAxe axeToUse)
    {
        piece.SetActive(false);
        MeshFilter[] filters = piece.GetComponentsInChildren<MeshFilter>(true);
        int chopTargets = 0;

        foreach (MeshFilter filter in filters)
        {
            Mesh sourceMesh = filter.sharedMesh;
            MeshRenderer sourceRenderer = filter.GetComponent<MeshRenderer>();
            if (sourceMesh == null || sourceRenderer == null)
                continue;

            System.Collections.Generic.List<Mesh> islands = SplitDisconnectedIslands(sourceMesh);
            Transform sourceParent = filter.transform.parent;
            Vector3 localPosition = filter.transform.localPosition;
            Quaternion localRotation = filter.transform.localRotation;
            Vector3 localScale = filter.transform.localScale;
            Material[] materials = sourceRenderer.sharedMaterials;

            foreach (Mesh island in islands)
            {
                GameObject target = new GameObject("Fallen Tree Piece");
                target.transform.SetParent(sourceParent != null ? sourceParent : piece.transform, false);
                if (sourceParent != null)
                {
                    target.transform.localPosition = localPosition;
                    target.transform.localRotation = localRotation;
                    target.transform.localScale = localScale;
                }
                else
                {
                    target.transform.localPosition = Vector3.zero;
                    target.transform.localRotation = Quaternion.identity;
                    target.transform.localScale = Vector3.one;
                }

                target.AddComponent<MeshFilter>().sharedMesh = island;
                target.AddComponent<MeshRenderer>().sharedMaterials = materials;
                TreeLimbSegment limb = target.AddComponent<TreeLimbSegment>();
                limb.ConfigureForFallenTree(axeToUse, cutMaterial);

                Bounds bounds = island.bounds;
                CapsuleCollider capsule = target.AddComponent<CapsuleCollider>();
                Vector3 size = bounds.size;
                int direction = size.y >= size.x && size.y >= size.z ? 1 : (size.x >= size.z ? 0 : 2);
                float axisLength = direction == 0 ? size.x : (direction == 1 ? size.y : size.z);
                float crossA = direction == 0 ? size.y : size.x;
                float crossB = direction == 2 ? size.y : size.z;
                capsule.direction = direction;
                capsule.center = bounds.center;
                capsule.height = Mathf.Max(axisLength, 0.1f);
                capsule.radius = Mathf.Max(0.025f, Mathf.Min(crossA, crossB) * 0.5f);
                chopTargets++;
            }

            if (filter.gameObject == piece)
            {
                Destroy(filter);
                Destroy(sourceRenderer);
            }
            else
            {
                Destroy(filter.gameObject);
            }
        }

        // Keep all disconnected-looking branch meshes on one body until a child is chopped.
        foreach (Collider rootCollider in piece.GetComponents<Collider>())
            rootCollider.enabled = chopTargets == 0;

        Rigidbody body = piece.GetComponent<Rigidbody>();
        if (body == null)
            body = piece.AddComponent<Rigidbody>();
        body.useGravity = true;
        body.isKinematic = false;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        Bounds totalBounds = new Bounds(piece.transform.position, Vector3.zero);
        foreach (Renderer renderer in piece.GetComponentsInChildren<Renderer>(true))
            totalBounds.Encapsulate(renderer.bounds);
        body.mass = Mathf.Clamp(totalBounds.size.magnitude * 0.5f, 2f, 60f);
        body.WakeUp();

        piece.SetActive(true);
        Debug.Log($"Fallen tree section has {chopTargets} child chop targets on one body.", piece);
    }

    private static System.Collections.Generic.List<Mesh> SplitDisconnectedIslands(Mesh source)
    {
        var submeshTriangles = new System.Collections.Generic.List<int[]>();
        int triangleCount = 0;
        for (int submesh = 0; submesh < source.subMeshCount; submesh++)
        {
            int[] triangles = source.GetTriangles(submesh);
            submeshTriangles.Add(triangles);
            triangleCount += triangles.Length / 3;
        }

        if (triangleCount == 0)
            return new System.Collections.Generic.List<Mesh> { source };

        int[] parents = new int[triangleCount];
        for (int i = 0; i < parents.Length; i++)
            parents[i] = i;

        Vector3[] vertices = source.vertices;
        var firstTriangleAtPosition = new System.Collections.Generic.Dictionary<Vector3Int, int>();
        int globalTriangle = 0;
        for (int submesh = 0; submesh < submeshTriangles.Count; submesh++)
        {
            int[] triangles = submeshTriangles[submesh];
            for (int i = 0; i < triangles.Length; i += 3, globalTriangle++)
            {
                for (int corner = 0; corner < 3; corner++)
                {
                    Vector3 vertex = vertices[triangles[i + corner]];
                    Vector3Int key = new Vector3Int(
                        Mathf.RoundToInt(vertex.x * 10000f),
                        Mathf.RoundToInt(vertex.y * 10000f),
                        Mathf.RoundToInt(vertex.z * 10000f));
                    int existing;
                    if (firstTriangleAtPosition.TryGetValue(key, out existing))
                        UnionTriangles(parents, globalTriangle, existing);
                    else
                        firstTriangleAtPosition.Add(key, globalTriangle);
                }
            }
        }

        var groups = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<int>>();
        for (int triangle = 0; triangle < triangleCount; triangle++)
        {
            int root = FindTriangleRoot(parents, triangle);
            System.Collections.Generic.List<int> group;
            if (!groups.TryGetValue(root, out group))
            {
                group = new System.Collections.Generic.List<int>();
                groups.Add(root, group);
            }
            group.Add(triangle);
        }

        if (groups.Count <= 1)
            return new System.Collections.Generic.List<Mesh> { source };

        Vector3[] normals = source.normals;
        Vector2[] uvs = source.uv;
        var islands = new System.Collections.Generic.List<Mesh>(groups.Count);
        foreach (var group in groups)
        {
            var vertexMap = new System.Collections.Generic.Dictionary<int, int>();
            var islandVertices = new System.Collections.Generic.List<Vector3>();
            var islandNormals = new System.Collections.Generic.List<Vector3>();
            var islandUvs = new System.Collections.Generic.List<Vector2>();
            var islandTriangles = new System.Collections.Generic.List<int>[source.subMeshCount];
            for (int i = 0; i < islandTriangles.Length; i++)
                islandTriangles[i] = new System.Collections.Generic.List<int>();

            globalTriangle = 0;
            for (int submesh = 0; submesh < submeshTriangles.Count; submesh++)
            {
                int[] triangles = submeshTriangles[submesh];
                for (int i = 0; i < triangles.Length; i += 3, globalTriangle++)
                {
                    if (FindTriangleRoot(parents, globalTriangle) != group.Key)
                        continue;

                    for (int corner = 0; corner < 3; corner++)
                    {
                        int sourceIndex = triangles[i + corner];
                        int islandIndex;
                        if (!vertexMap.TryGetValue(sourceIndex, out islandIndex))
                        {
                            islandIndex = islandVertices.Count;
                            vertexMap.Add(sourceIndex, islandIndex);
                            islandVertices.Add(vertices[sourceIndex]);
                            if (normals.Length == vertices.Length)
                                islandNormals.Add(normals[sourceIndex]);
                            if (uvs.Length == vertices.Length)
                                islandUvs.Add(uvs[sourceIndex]);
                        }
                        islandTriangles[submesh].Add(islandIndex);
                    }
                }
            }

            Mesh island = new Mesh { name = source.name + " Chop Island" };
            island.indexFormat = islandVertices.Count > 65535
                ? UnityEngine.Rendering.IndexFormat.UInt32
                : UnityEngine.Rendering.IndexFormat.UInt16;
            island.SetVertices(islandVertices);
            island.subMeshCount = source.subMeshCount;
            for (int submesh = 0; submesh < islandTriangles.Length; submesh++)
                island.SetTriangles(islandTriangles[submesh], submesh, false);
            if (islandNormals.Count == islandVertices.Count)
                island.SetNormals(islandNormals);
            else
                island.RecalculateNormals();
            if (islandUvs.Count == islandVertices.Count)
                island.SetUVs(0, islandUvs);
            island.RecalculateBounds();
            islands.Add(island);
        }

        return islands;
    }

    private static int FindTriangleRoot(int[] parents, int index)
    {
        if (parents[index] != index)
            parents[index] = FindTriangleRoot(parents, parents[index]);
        return parents[index];
    }

    private static void UnionTriangles(int[] parents, int first, int second)
    {
        int firstRoot = FindTriangleRoot(parents, first);
        int secondRoot = FindTriangleRoot(parents, second);
        if (firstRoot != secondRoot)
            parents[secondRoot] = firstRoot;
    }

    public bool TrySliceAtGuideHeight(float height)
    {
        return TrySliceAtGuideHeight(height, Vector3.zero);
    }

    public bool TrySliceAtGuideHeight(float height, Vector3 sourceVelocity)
    {
        Vector3 planePoint = new Vector3(transform.position.x, height, transform.position.z);
        bool didSlice = TreeMeshSlicer.TrySlice(
            gameObject,
            planePoint,
            Vector3.up,
            cutMaterial,
            sourceVelocity,
            out GameObject upperHalf,
            out GameObject stump);

        if (didSlice)
        {
            TreeDamageDecalPool decals = GetComponent<TreeDamageDecalPool>();
            if (decals != null)
                decals.ReparentMarksForSlice(upperHalf.transform, stump.transform, planePoint, Vector3.up);

            TreeChopBase sourceChop = GetComponent<TreeChopBase>();
            ChoppingAxe axeToUse = sourceChop != null && sourceChop.Axe != null ? sourceChop.Axe : axe;
            if (sourceChop != null && axeToUse != null)
            {
                ConfigureFallenTreePiece(upperHalf, axeToUse);
                ConfigureNextTrunkPiece(stump, sourceChop, axeToUse);
            }
            else
            {
                Debug.LogWarning("Sliced trunk pieces cannot be chopped again because their ChoppingAxe is not assigned.", this);
            }

            Destroy(gameObject);
        }

        return didSlice;
    }
}