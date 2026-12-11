using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Runs the squirrel s'mores firewood quest in the tree-chopping scene.</summary>
public sealed class SquirrelSmoreQuest : MonoBehaviour
{
    [Header("Quest")]
    [SerializeField, Min(1)] private int firewoodGoal = 6;
    [SerializeField] private TreeSliceTarget treeTarget;
    [SerializeField] private ChoppingAxe choppingAxe;
    [SerializeField] private WoodPieceBasketCollector basket;

    [Header("Reward scene assets")]
    [SerializeField] private GameObject emptyFirePitPrefab;
    [SerializeField] private GameObject completedCampfirePrefab;
    [SerializeField] private GameObject completedFirePrefab;
    [SerializeField] private GameObject chairPrefab;
    [SerializeField] private GameObject squirrelPrefab;
    [SerializeField] private GameObject lighterPrefab;
    [SerializeField] private Material marshmallowMaterial;

    [Header("Lighter placement")]
    [SerializeField] private Vector3 lighterGroundOffset = Vector3.zero;

    private int collected;
    private bool started;
    private bool completed;
    private Canvas hudCanvas;
    private Text hudText;
    private GameObject spawnedCampfire;
    private GameObject spawnedChair;
    private GameObject spawnedSquirrel;
    private GameObject spawnedLighter;
    private bool deliveryReady;

    private void Start()
    {
        if (treeTarget == null) treeTarget = FindFirstObjectByType<TreeSliceTarget>();
        if (choppingAxe == null) choppingAxe = FindFirstObjectByType<ChoppingAxe>();
        if (basket == null) basket = FindFirstObjectByType<WoodPieceBasketCollector>();

        if (basket != null)
        {
            basket.PieceCollected += OnPieceCollected;
            basket.BasketActivated += OnBasketActivated;
            basket.CollectionGoalReached += OnCollectionGoalReached;
            basket.AllPiecesDelivered += OnAllPiecesDelivered;
            basket.LighterSelected += OnLighterSelected;
            basket.FireIgnited += OnFireIgnited;
        }

        if (choppingAxe != null)
            choppingAxe.Hit += OnAxeHit;

        SpawnStartingScene();
        // The physical signs provide all player-facing quest information.
        RefreshHud($"The squirrel wants s'mores! Cut down the tree for firewood.\nPick up the basket, or point and fire at it to select it. Then point and fire at loose wood.\nFirewood: {collected}/{firewoodGoal}");
    }

    private void OnDestroy()
    {
        if (basket != null)
        {
            basket.PieceCollected -= OnPieceCollected;
            basket.BasketActivated -= OnBasketActivated;
            basket.CollectionGoalReached -= OnCollectionGoalReached;
            basket.AllPiecesDelivered -= OnAllPiecesDelivered;
            basket.LighterSelected -= OnLighterSelected;
            basket.FireIgnited -= OnFireIgnited;
        }
        if (choppingAxe != null)
            choppingAxe.Hit -= OnAxeHit;
    }

    private void OnBasketActivated()
    {
        BeginQuest("basket");
        RefreshHud($"Basket selected! Point and fire at loose wood to collect it.\nFirewood: {collected}/{firewoodGoal}");
    }

    private void OnAxeHit(ChoppingAxe source, Collider hitCollider, Vector3 hitPoint, Vector3 surfaceNormal, Vector3 cutPlaneNormal, Vector3 swingVelocity)
    {
        BeginQuest("axe");
    }

    private void BeginQuest(string chosenTool)
    {
        if (started || completed)
            return;
        started = true;
        RefreshHud($"Quest started with the {chosenTool}!\nThe squirrel wants s'mores. Chop the tree, collect firewood, and bring 15 pieces to the basket.\nFirewood: {collected}/{firewoodGoal}");
    }

    private void OnPieceCollected(int total)
    {
        collected = total;
        if (!started)
            BeginQuest("basket");
    }

    private void OnCollectionGoalReached()
    {
        if (completed || deliveryReady)
            return;
        deliveryReady = true;
        ClearLooseWoodButKeepStump();
        if (basket != null)
            basket.BeginDeliveryPhase();
    }

    private void OnAllPiecesDelivered()
    {
        if (completed)
            return;
        StartCoroutine(SquirrelJump());
    }

    private void OnLighterSelected()
    {
        if (spawnedLighter != null)
            spawnedLighter.SetActive(false);
    }

    private void OnFireIgnited()
    {
        CompleteQuest();
    }

    private IEnumerator SquirrelJump()
    {
        if (spawnedSquirrel == null)
            yield break;

        Vector3 start = spawnedSquirrel.transform.position;
        float height = 0.55f * GetWorldUnitsPerMeter();
        const float duration = 2.0f;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float bounce = Mathf.Abs(Mathf.Sin(progress * Mathf.PI * 2f));
            spawnedSquirrel.transform.position = start + Vector3.up * (bounce * height);
            yield return null;
        }
        if (spawnedSquirrel != null)
            spawnedSquirrel.transform.position = start;
    }

    private void SpawnLighter()
    {
        if (lighterPrefab == null || spawnedCampfire == null || spawnedLighter != null)
            return;

        float worldUnitsPerMeter = GetWorldUnitsPerMeter();
        float campsiteScale = (1.8288f * worldUnitsPerMeter) / 1.47f;
        GameObject sign = GameObject.Find("Signpost");
        Vector3 towardSign = sign != null
            ? (sign.transform.position - spawnedCampfire.transform.position).normalized
            : -spawnedCampfire.transform.right;
        Vector3 groundPosition = spawnedCampfire.transform.position + towardSign * (0.62f * campsiteScale);

        spawnedLighter = Instantiate(lighterPrefab, groundPosition, Quaternion.identity);
        spawnedLighter.name = "Quest Lighter";
        ScaleToWorldHeight(spawnedLighter, 0.26f * worldUnitsPerMeter);
        PlaceOnGround(spawnedLighter);
        spawnedLighter.transform.position += lighterGroundOffset;

        if (spawnedLighter.GetComponentInChildren<Collider>() == null)
            spawnedLighter.AddComponent<BoxCollider>();

        Rigidbody lighterBody = spawnedLighter.GetComponent<Rigidbody>();
        if (lighterBody == null)
            lighterBody = spawnedLighter.AddComponent<Rigidbody>();
        lighterBody.useGravity = false;
        lighterBody.isKinematic = true;
    }

    private static void PlaceOnGround(GameObject target)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return;

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        target.transform.position += Vector3.up * (GetGroundY() - bounds.min.y + 0.01f);
    }

    private void AddFirePitCenterSelector(GameObject firePit)
    {
        GameObject target = new GameObject("Fire Pit Center Target");
        target.transform.SetParent(firePit.transform, false);
        target.transform.localPosition = new Vector3(0f, 0.10f, 0f);
        SphereCollider selector = target.AddComponent<SphereCollider>();
        selector.isTrigger = true;
        selector.radius = 0.32f;
    }

    private static void ScaleToWorldHeight(GameObject target, float desiredHeight)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return;
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        if (bounds.size.y > 0.0001f)
            target.transform.localScale *= desiredHeight / bounds.size.y;
    }

    private void CompleteQuest()
    {
        if (completed)
            return;
        completed = true;
        if (spawnedLighter != null)
            Destroy(spawnedLighter);
        SpawnCampsite();
        Debug.Log("S'mores quest complete: campfire, chair, and squirrel spawned.", this);
    }

    private void ClearLooseWoodButKeepStump()
    {
        GameObject[] objects = FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (GameObject item in objects)
        {
            if (item == null || item == gameObject)
                continue;

            bool isStump = item.GetComponent<TreeSliceTarget>() != null &&
                           item.GetComponent<Rigidbody>() == null;
            if (isStump)
                continue;

            bool slicedHalf = item.name.StartsWith("Sliced Tree Half");
            TreeLimbSegment limb = item.GetComponent<TreeLimbSegment>();
            bool detachedLimb = item.name == "Detached Tree Limb" ||
                                (limb != null && limb.IsDetached);
            if (!slicedHalf && !detachedLimb)
                continue;

            if (basket != null && basket.IsCollectedPiece(item))
                continue;

            bool belongsToStump = false;
            Transform ancestor = item.transform.parent;
            while (ancestor != null)
            {
                if (ancestor.GetComponent<TreeSliceTarget>() != null &&
                    ancestor.GetComponent<Rigidbody>() == null)
                {
                    belongsToStump = true;
                    break;
                }
                ancestor = ancestor.parent;
            }

            if (!belongsToStump)
                Destroy(item);
        }
    }

    private void SpawnStartingScene()
    {
        if (emptyFirePitPrefab == null || squirrelPrefab == null)
        {
            Debug.LogError("Assign the empty fire pit and squirrel prefabs on SquirrelSmoreQuest.", this);
            return;
        }

        float worldUnitsPerMeter = GetWorldUnitsPerMeter();
        float campsiteScale = (1.8288f * worldUnitsPerMeter) / 1.47f;
        GameObject sign = GameObject.Find("Signpost");
        Vector3 signPosition = sign != null ? sign.transform.position : transform.position;
        Vector3 signRight = sign != null ? sign.transform.right : Vector3.right;
        float groundY = GetGroundY();

        Vector3 pitPosition = new Vector3(
            signPosition.x + signRight.x * (2.2f * campsiteScale),
            groundY + 0.02f,
            signPosition.z + signRight.z * (2.2f * campsiteScale));
        spawnedCampfire = Instantiate(emptyFirePitPrefab, pitPosition, Quaternion.identity);
        spawnedCampfire.name = "Squirrel S'mores Fire Pit";
        spawnedCampfire.transform.localScale *= campsiteScale;

        AddFirePitCenterSelector(spawnedCampfire);

        Vector3 signForward = sign != null ? sign.transform.forward : Vector3.forward;
        Vector3 squirrelPosition = signPosition + signForward * (0.55f * campsiteScale) + Vector3.up * 0.02f;
        Quaternion faceSign = Quaternion.LookRotation(signForward, Vector3.up);
        spawnedSquirrel = Instantiate(squirrelPrefab, squirrelPosition, faceSign);
        spawnedSquirrel.name = "S'mores Squirrel";
        spawnedSquirrel.transform.localScale *= worldUnitsPerMeter;
    }

    private void SpawnCampsite()
    {
        if (completedCampfirePrefab == null || chairPrefab == null || squirrelPrefab == null)
        {
            Debug.LogError("Assign the completed campfire, chair, and squirrel prefabs on SquirrelSmoreQuest.", this);
            return;
        }

        if (spawnedCampfire == null)
            SpawnStartingScene();
        if (spawnedCampfire == null)
            return;

        float worldUnitsPerMeter = GetWorldUnitsPerMeter();
        float campsiteScale = (1.8288f * worldUnitsPerMeter) / 1.47f;
        Vector3 firePosition = spawnedCampfire.transform.position;
        Quaternion fireRotation = spawnedCampfire.transform.rotation;
        Vector3 fireScale = spawnedCampfire.transform.localScale;
        Destroy(spawnedCampfire);

        spawnedCampfire = Instantiate(completedCampfirePrefab, firePosition, fireRotation);
        spawnedCampfire.name = "Squirrel S'mores Campfire";
        spawnedCampfire.transform.localScale = fireScale;

        Vector3 chairPosition = firePosition + new Vector3(0f, 0f, -1.6f * campsiteScale);
        Quaternion facingFire = Quaternion.LookRotation(firePosition - chairPosition, Vector3.up);
        spawnedChair = Instantiate(chairPrefab, chairPosition, facingFire);
        spawnedChair.name = "Squirrel's Camp Chair";
        spawnedChair.transform.localScale *= campsiteScale;

        Vector3 squirrelPosition = chairPosition + Vector3.up * (0.55f * campsiteScale);
        if (spawnedSquirrel == null)
        {
            spawnedSquirrel = Instantiate(squirrelPrefab, squirrelPosition, facingFire);
            spawnedSquirrel.name = "S'mores Squirrel";
            spawnedSquirrel.transform.localScale *= worldUnitsPerMeter;
        }
        else
        {
            spawnedSquirrel.transform.position = squirrelPosition;
            spawnedSquirrel.transform.rotation = facingFire;
        }

        CreateMarshmallowSkewer(spawnedSquirrel.transform, firePosition, campsiteScale, worldUnitsPerMeter);
    }

    private static float GetGroundY()
    {
        GameObject ground = GameObject.Find("Plane");
        if (ground == null)
            return 0f;
        Renderer renderer = ground.GetComponent<Renderer>();
        return renderer != null ? renderer.bounds.max.y : ground.transform.position.y;
    }

    private static float GetWorldUnitsPerMeter()
    {
        CharacterController player = FindFirstObjectByType<CharacterController>();
        const float averageHumanHeightMeters = 1.7f;
        if (player == null)
            return 1f;
        return (player.height * player.transform.lossyScale.y) / averageHumanHeightMeters;
    }

    private static Transform FindDescendant(Transform root, string targetName)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name == targetName)
                return child;
        return null;
    }

    private void CreateMarshmallowSkewer(Transform squirrel, Vector3 firePosition, float campsiteScale, float squirrelScale)
    {
        Transform hand = FindDescendant(squirrel, "Hand_R");
        GameObject props = new GameObject("S'mores Props");
        props.transform.SetParent(hand != null ? hand : squirrel, true);

        Vector3 handPoint = hand != null
            ? hand.position
            : squirrel.position + squirrel.forward * (0.22f * squirrelScale) + Vector3.up * (0.27f * squirrelScale);
        Vector3 towardFire = (firePosition - handPoint).normalized;
        GameObject stick = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        stick.name = "Marshmallow Roasting Stick";
        stick.transform.SetParent(props.transform, true);
        stick.transform.position = handPoint + towardFire * (0.24f * campsiteScale);
        stick.transform.rotation = Quaternion.FromToRotation(Vector3.up, towardFire);
        stick.transform.localScale = new Vector3(0.018f, 0.28f, 0.018f) * campsiteScale;
        Collider stickCollider = stick.GetComponent<Collider>();
        if (stickCollider != null) Destroy(stickCollider);
        stick.GetComponent<Renderer>().material.color = new Color(0.35f, 0.20f, 0.10f);

        for (int i = 0; i < 2; i++)
        {
            GameObject marshmallow = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marshmallow.name = "Toasting Marshmallow " + (i + 1);
            marshmallow.transform.SetParent(props.transform, true);
            marshmallow.transform.position = stick.transform.position + towardFire * ((0.16f + i * 0.12f) * campsiteScale);
            marshmallow.transform.localScale = Vector3.one * (0.11f * campsiteScale);
            Collider marshmallowCollider = marshmallow.GetComponent<Collider>();
            if (marshmallowCollider != null) Destroy(marshmallowCollider);
            Renderer marshmallowRenderer = marshmallow.GetComponent<Renderer>();
            if (marshmallowMaterial != null)
                marshmallowRenderer.sharedMaterial = marshmallowMaterial;
            else
                marshmallowRenderer.material.color = new Color(1f, 0.92f, 0.72f);
        }
    }

    private void BuildHud()
    {
        Camera view = Camera.main;
        if (view == null)
        {
            Debug.LogWarning("SquirrelSmoreQuest could not find Main Camera; quest HUD will be unavailable.", this);
            return;
        }

        GameObject canvasObject = new GameObject("S'mores Quest HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        hudCanvas = canvasObject.GetComponent<Canvas>();
        hudCanvas.renderMode = RenderMode.WorldSpace;
        hudCanvas.worldCamera = view;
        RectTransform canvasRect = canvasObject.GetComponent<RectTransform>();
        canvasRect.SetParent(view.transform, false);
        canvasRect.localPosition = new Vector3(0f, 0.28f, 1.6f);
        canvasRect.localRotation = Quaternion.identity;
        canvasRect.localScale = Vector3.one * 0.0012f;
        canvasRect.sizeDelta = new Vector2(900f, 190f);

        GameObject panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvasObject.transform, false);
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = new Color(0.08f, 0.06f, 0.04f, 0.82f);

        GameObject label = new GameObject("Quest Text", typeof(RectTransform), typeof(Text));
        label.transform.SetParent(panel.transform, false);
        RectTransform textRect = label.GetComponent<RectTransform>();
        textRect.anchorMin = new Vector2(0.04f, 0.05f);
        textRect.anchorMax = new Vector2(0.96f, 0.95f);
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        hudText = label.GetComponent<Text>();
        hudText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        hudText.fontSize = 34;
        hudText.alignment = TextAnchor.MiddleCenter;
        hudText.horizontalOverflow = HorizontalWrapMode.Wrap;
        hudText.verticalOverflow = VerticalWrapMode.Overflow;
        hudText.color = Color.white;
    }

    private void RefreshHud(string message)
    {
        if (hudText != null)
            hudText.text = message;
    }
}