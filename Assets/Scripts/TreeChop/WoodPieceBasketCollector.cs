
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// While the basket is held, controller trigger rays remove loose trunk and branch pieces.
/// Collected objects are hidden and removed from the scene on tree reset.
/// </summary>
public sealed class WoodPieceBasketCollector : MonoBehaviour
{
    [SerializeField] private Transform storedPiecesRoot;
    [SerializeField] private XRGrabInteractable basketGrabInteractable;
    [SerializeField] private Transform leftAimOrigin;
    [SerializeField] private Transform rightAimOrigin;
    [SerializeField] private CharacterController playerCharacterController;
    private Collider[] basketColliders;
    [SerializeField, Min(1f)] private float maxSelectionDistance = 15f;

    private readonly List<GameObject> collectedPieces = new List<GameObject>();
    private bool leftTriggerWasPressed;
    private bool rightTriggerWasPressed;
    private LineRenderer leftAimLine;
    private LineRenderer rightAimLine;
    private Material aimMaterial;

    public int CollectedCount => collectedPieces.Count;
    public event Action<int> PieceCollected;
    public event Action BasketActivated;
    public event Action CollectionGoalReached;
    public event Action<int> PieceDelivered;
    public event Action AllPiecesDelivered;
    public event Action LighterSelected;
    public event Action FireIgnited;
    public bool IsBasketModeActive => basketModeActive;
    public int CollectionGoal => collectionGoal;
    public bool IsDeliveryPhase => deliveryPhase;
    [SerializeField, Min(1)] private int collectionGoal = 6;
    private bool basketModeActive;
    private bool deliveryPhase;
    private bool lighterSelected;
    private bool fireIgnited;
    private int deliveredPieces;
    private GameObject noticeRoot;
    private Text noticeText;
    private Coroutine hideNoticeRoutine;

    public void Configure(Transform contentsRoot)
    {
        storedPiecesRoot = contentsRoot;
    }

    private void Awake()
    {
        if (basketGrabInteractable == null)
            basketGrabInteractable = GetComponent<XRGrabInteractable>();
        basketColliders = GetComponentsInChildren<Collider>(true);
        if (playerCharacterController == null)
            playerCharacterController = FindFirstObjectByType<CharacterController>();
        Rigidbody basketBody = GetComponent<Rigidbody>();
        if (basketBody != null)
        {
            basketBody.useGravity = true;
            basketBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            basketBody.interpolation = RigidbodyInterpolation.Interpolate;
        }
        if (basketGrabInteractable != null)
        {
            // The basket is a carried tool, not a throwable object. Prevent controller
            // motion from assigning it a large release velocity.
            basketGrabInteractable.throwOnDetach = false;
            basketGrabInteractable.trackPosition = false;
            basketGrabInteractable.trackRotation = false;
            basketGrabInteractable.selectEntered.AddListener(OnBasketPickedUp);
            basketGrabInteractable.selectExited.AddListener(OnBasketReleased);
        }

        if (leftAimOrigin == null)
        {
            GameObject hand = GameObject.Find("Left Controller");
            if (hand != null)
                leftAimOrigin = hand.transform;
        }

        if (rightAimOrigin == null)
        {
            GameObject hand = GameObject.Find("Right Controller");
            if (hand != null)
                rightAimOrigin = hand.transform;
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader != null)
        {
            aimMaterial = new Material(shader);
            aimMaterial.color = new Color(1f, 0.78f, 0.18f, 0.9f);
        }

        leftAimLine = CreateAimLine("Basket Aim Left");
        rightAimLine = CreateAimLine("Basket Aim Right");
    }

    private void Update()
    {
        UpdateHandAim(XRNode.LeftHand, leftAimOrigin, leftAimLine, basketModeActive, ref leftTriggerWasPressed);
        UpdateHandAim(XRNode.RightHand, rightAimOrigin, rightAimLine, basketModeActive, ref rightTriggerWasPressed);
    }

    private LineRenderer CreateAimLine(string lineName)
    {
        GameObject lineObject = new GameObject(lineName);
        lineObject.transform.SetParent(transform, false);
        LineRenderer line = lineObject.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.startWidth = 0.025f;
        line.endWidth = 0.008f;
        line.startColor = new Color(1f, 0.78f, 0.18f, 0.9f);
        line.endColor = new Color(1f, 0.78f, 0.18f, 0.35f);
        line.numCapVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        if (aimMaterial != null)
            line.material = aimMaterial;
        line.enabled = false;
        return line;
    }


    private void UpdateHandAim(XRNode handNode, Transform aimOrigin, LineRenderer line, bool basketIsHeld, ref bool triggerWasPressed)
    {
        bool triggerPressed = ReadTrigger(handNode);
        if (line != null)
        {
            line.enabled = basketIsHeld && aimOrigin != null;
            if (line.enabled)
            {
                Vector3 start = aimOrigin.position + aimOrigin.forward * 0.08f;
                line.SetPosition(0, start);
                line.SetPosition(1, start + aimOrigin.forward * maxSelectionDistance);
            }
        }

        if (aimOrigin != null && triggerPressed && !triggerWasPressed)
            TryShootAlongRay(aimOrigin);

        triggerWasPressed = triggerPressed;
    }

    private static bool ReadTrigger(XRNode handNode)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(handNode);
        if (!device.isValid)
            return false;

        if (device.TryGetFeatureValue(CommonUsages.triggerButton, out bool pressed))
            return pressed;

        return device.TryGetFeatureValue(CommonUsages.trigger, out float triggerValue) && triggerValue > 0.75f;
    }


    private void OnBasketPickedUp(UnityEngine.XR.Interaction.Toolkit.SelectEnterEventArgs args)
    {
        ActivateBasketMode();
        SetPlayerCollisionIgnored(false);

        Rigidbody basketBody = GetComponent<Rigidbody>();
        if (basketBody != null)
        {
            basketBody.linearVelocity = Vector3.zero;
            basketBody.angularVelocity = Vector3.zero;
            basketBody.useGravity = false;
            basketBody.isKinematic = true;
        }

        // Grip is a one-time selection. Keep the basket in place and release it next frame.
        StartCoroutine(DisableBasketGrabAfterActivation());
    }

    private void OnBasketReleased(UnityEngine.XR.Interaction.Toolkit.SelectExitEventArgs args)
    {
        SetPlayerCollisionIgnored(false);
        Rigidbody basketBody = GetComponent<Rigidbody>();
        if (basketBody != null && !basketBody.isKinematic)
        {
            basketBody.linearVelocity = Vector3.zero;
            basketBody.angularVelocity = Vector3.zero;
            basketBody.WakeUp();
        }
    }

    private System.Collections.IEnumerator DisableBasketGrabAfterActivation()
    {
        yield return null;
        if (basketGrabInteractable != null)
            basketGrabInteractable.enabled = false;
    }
    private void SetPlayerCollisionIgnored(bool ignore)
    {
        if (playerCharacterController == null || basketColliders == null)
            return;
        foreach (Collider basketCollider in basketColliders)
        {
            if (basketCollider != null)
                Physics.IgnoreCollision(basketCollider, playerCharacterController, ignore);
        }
    }

    private void ActivateBasketMode()
    {
        if (basketModeActive)
            return;
        basketModeActive = true;
        BasketActivated?.Invoke();
        Debug.Log("Basket selected. Aim and fire at loose wood to collect it.", this);
    }

    private void TryShootAlongRay(Transform aimOrigin)
    {
        RaycastHit[] hits = Physics.RaycastAll(
            aimOrigin.position,
            aimOrigin.forward,
            maxSelectionDistance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Collide);

        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null)
                continue;

            Transform hitTransform = hit.collider.transform;
            if (hitTransform == aimOrigin || hitTransform.IsChildOf(aimOrigin))
                continue;
            if (IsBasketCollider(hitTransform))
            {
                if (!basketModeActive)
                {
                    ActivateBasketMode();
                }
                return;
            }

            if (!basketModeActive)
                return;

            if (IsNamedDescendant(hitTransform, "Quest Lighter"))
            {
                TrySelectLighter();
                return;
            }

            Transform firePit = FindFirePitRoot(hitTransform);
            if (firePit != null)
            {
                TryUseFirePit(firePit);
                return;
            }

            // A delivered piece may be between the controller and the pit.
            // Ignore it so subsequent pit clicks still reach the fire pit.
            if (IsDeliveredPiece(hit.collider))
                continue;

            GameObject piece = ResolveWoodPiece(hit.collider);
            if (piece != null)
                CollectPiece(piece);

            // The first non-basket object blocks the shot.
            return;
        }
    }

    private bool IsBasketCollider(Transform hitTransform)
    {
        return hitTransform == transform || hitTransform.IsChildOf(transform);
    }

    private static GameObject ResolveWoodPiece(Collider hitCollider)
    {
        TreeLimbSegment hitSegment = hitCollider.GetComponentInParent<TreeLimbSegment>();
        if (hitSegment != null && hitSegment.IsDetached)
            return hitSegment.gameObject;

        Rigidbody body = hitCollider.attachedRigidbody;
        if (body != null)
        {
            GameObject bodyObject = body.gameObject;
            if (bodyObject.name.StartsWith("Sliced Tree Half", StringComparison.Ordinal))
                return bodyObject;

            TreeLimbSegment bodySegment = bodyObject.GetComponent<TreeLimbSegment>();
            if (bodySegment != null && bodySegment.IsDetached)
                return bodySegment.gameObject;
        }

        return null;
    }

    private void CollectPiece(GameObject piece)
    {
        if (piece == null || collectedPieces.Contains(piece))
            return;
        if (deliveryPhase || collectedPieces.Count >= collectionGoal)
        {
            ShowNotice("The basket is full. Aim at the fire pit to deliver the collected wood.");
            return;
        }

        float maximumSide = 1.2192f * GetWorldUnitsPerMeter(); // 4 ft in the player's scaled world.
        float pieceSide = GetLargestPieceDimension(piece);
        if (pieceSide > maximumSide)
        {
            ShowNotice("That piece is too big. Cut it to 4 × 4 × 4 feet or smaller.");
            return;
        }

        Rigidbody body = piece.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.detectCollisions = false;
        }

        piece.transform.SetParent(storedPiecesRoot != null ? storedPiecesRoot : transform, true);
        piece.SetActive(true);
        collectedPieces.Add(piece);
        ArrangeCarriedPieces();
        PieceCollected?.Invoke(collectedPieces.Count);

        if (collectedPieces.Count >= collectionGoal)
        {
            CollectionGoalReached?.Invoke();
            ShowNotice("All 6 pieces collected. Aim at the empty fire pit to deliver them.");
        }
        else
        {
            ShowNotice("Wood collected: " + collectedPieces.Count + " / " + collectionGoal);
        }
    }

    private void ArrangeCarriedPieces()
    {
        for (int index = 0; index < collectedPieces.Count; index++)
        {
            GameObject carried = collectedPieces[index];
            if (carried == null || index < deliveredPieces)
                continue;
            int column = index % 2;
            int row = (index / 2) % 2;
            int layer = index / 4;
            carried.transform.localPosition = new Vector3((column - 0.5f) * 0.18f, 0.08f + layer * 0.16f, (row - 0.5f) * 0.18f);
            carried.transform.localRotation = Quaternion.Euler(0f, index * 37f, 90f);
        }
    }

    public bool IsCollectedPiece(GameObject candidate)
    {
        if (candidate == null)
            return false;

        foreach (GameObject collected in collectedPieces)
        {
            if (collected == null)
                continue;
            Transform collectedTransform = collected.transform;
            if (candidate == collected || candidate.transform.IsChildOf(collectedTransform))
                return true;
        }
        return false;
    }

    private bool IsDeliveredPiece(Collider candidate)
    {
        if (candidate == null)
            return false;

        for (int i = 0; i < deliveredPieces && i < collectedPieces.Count; i++)
        {
            GameObject delivered = collectedPieces[i];
            if (delivered == null)
                continue;
            Transform deliveredTransform = delivered.transform;
            if (candidate.transform == deliveredTransform || candidate.transform.IsChildOf(deliveredTransform))
                return true;
        }
        return false;
    }

    public void BeginDeliveryPhase()
    {
        if (deliveryPhase || collectedPieces.Count < collectionGoal)
            return;
        deliveryPhase = true;
        deliveredPieces = 0;
        ShowNotice("Basket ready. Aim at the empty fire pit and press the trigger to drop each piece.");
    }

    private void TryUseFirePit(Transform firePit)
    {
        if (!deliveryPhase)
        {
            ShowNotice("Collect all 6 pieces of wood first.");
            return;
        }

        if (deliveredPieces < collectedPieces.Count)
        {
            DepositNextPiece(firePit);
            return;
        }

        if (!fireIgnited)
        {
            fireIgnited = true;
            FireIgnited?.Invoke();
        }
    }

    private void DepositNextPiece(Transform firePit)
    {
        GameObject piece = collectedPieces[deliveredPieces];
        int placementIndex = deliveredPieces;
        deliveredPieces++;

        if (piece != null)
        {
            piece.transform.SetParent(null, true);
            piece.SetActive(true);

            float worldUnitsPerMeter = GetWorldUnitsPerMeter();
            float angle = (placementIndex + 1) * 57f;
            Vector3 offset = Quaternion.Euler(0f, angle, 0f) * Vector3.right * (0.22f * worldUnitsPerMeter);
            piece.transform.rotation = Quaternion.Euler(0f, angle, 90f);

            Vector3 visibleCenter = GetWorldBounds(piece).center;
            Vector3 dropCenter = firePit.position + offset + Vector3.up * (1.2f * worldUnitsPerMeter);
            piece.transform.position += dropCenter - visibleCenter;

            Rigidbody body = piece.GetComponent<Rigidbody>();
            if (body == null)
                body = piece.AddComponent<Rigidbody>();
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = false;
            body.useGravity = true;
            body.detectCollisions = true;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.WakeUp();

            StartCoroutine(RevealFirePitLogAfterLanding(piece, firePit, placementIndex));
        }

        PieceDelivered?.Invoke(deliveredPieces);
        if (deliveredPieces >= collectedPieces.Count)
        {
            AllPiecesDelivered?.Invoke();
            ShowNotice("All wood delivered. Point at the fire pit to light it.");
        }
        else
        {
            ShowNotice("Wood delivered: " + deliveredPieces + " / " + collectionGoal);
        }
    }

    private IEnumerator RevealFirePitLogAfterLanding(GameObject fallingPiece, Transform firePit, int placementIndex)
    {
        yield return new WaitForSeconds(0.15f);

        Rigidbody body = fallingPiece != null ? fallingPiece.GetComponent<Rigidbody>() : null;
        float landingHeight = firePit.position.y + 0.25f * GetWorldUnitsPerMeter();
        const float timeout = 3f;
        float elapsed = 0f;

        while (fallingPiece != null && elapsed < timeout)
        {
            bool isStillFalling = body != null &&
                (body.linearVelocity.sqrMagnitude > 0.04f || fallingPiece.transform.position.y > landingHeight);
            if (!isStillFalling)
                break;

            elapsed += Time.deltaTime;
            yield return null;
        }

        if (fallingPiece != null)
            fallingPiece.SetActive(false);

        Transform log = FindFirePitLog(firePit, placementIndex + 1);
        if (log != null)
            yield return StartCoroutine(ScaleInFirePitLog(log));
    }

    private static Transform FindFirePitLog(Transform firePit, int logNumber)
    {
        string expectedName = "Firewood_Log_" + logNumber.ToString("00");
        foreach (Transform child in firePit.GetComponentsInChildren<Transform>(true))
            if (child.name == expectedName)
                return child;
        return null;
    }

    private IEnumerator ScaleInFirePitLog(Transform log)
    {
        Vector3 finalScale = log.localScale;
        log.gameObject.SetActive(true);
        log.localScale = Vector3.zero;

        const float duration = 0.28f;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float eased = 1f - Mathf.Pow(1f - progress, 3f);
            log.localScale = Vector3.LerpUnclamped(Vector3.zero, finalScale, eased);
            yield return null;
        }
        log.localScale = finalScale;
    }

    private static Bounds GetWorldBounds(GameObject target)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return new Bounds(target.transform.position, Vector3.zero);

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    private void TrySelectLighter()
    {
        if (!deliveryPhase || deliveredPieces < collectedPieces.Count)
        {
            ShowNotice("Put all collected wood into the fire pit first.");
            return;
        }
        if (lighterSelected)
            return;
        lighterSelected = true;
        LighterSelected?.Invoke();
        ShowNotice("Lighter selected. Now point at the fire pit to light it.");
    }

    private static bool IsNamedDescendant(Transform transform, string rootName)
    {
        for (Transform current = transform; current != null; current = current.parent)
            if (current.name == rootName)
                return true;
        return false;
    }

    private static Transform FindFirePitRoot(Transform transform)
    {
        for (Transform current = transform; current != null; current = current.parent)
            if (current.name == "Squirrel S'mores Fire Pit")
                return current;
        return null;
    }

    private static float GetLargestPieceDimension(GameObject piece)
    {
        Renderer[] renderers = piece.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length > 0)
        {
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            return Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        }
        Collider[] colliders = piece.GetComponentsInChildren<Collider>(true);
        if (colliders.Length > 0)
        {
            Bounds bounds = colliders[0].bounds;
            for (int i = 1; i < colliders.Length; i++)
                bounds.Encapsulate(colliders[i].bounds);
            return Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        }
        return 0f;
    }

    private static float GetWorldUnitsPerMeter()
    {
        CharacterController player = FindFirstObjectByType<CharacterController>();
        const float averageHumanHeightMeters = 1.7f;
        return player == null ? 1f : (player.height * player.transform.lossyScale.y) / averageHumanHeightMeters;
    }

    private void ShowNotice(string message)
    {
        Camera view = Camera.main;
        if (view == null)
            return;
        if (noticeRoot == null)
        {
            noticeRoot = new GameObject("Wood Collection Notice", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            Canvas canvas = noticeRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = view;
            RectTransform canvasRect = noticeRoot.GetComponent<RectTransform>();
            canvasRect.SetParent(view.transform, false);
            canvasRect.localPosition = new Vector3(0f, -0.18f, 1.35f);
            canvasRect.localScale = Vector3.one * 0.0012f;
            canvasRect.sizeDelta = new Vector2(560f, 90f);
            GameObject panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(noticeRoot.transform, false);
            RectTransform panelRect = panel.GetComponent<RectTransform>();
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
            panel.GetComponent<Image>().color = new Color(0.20f, 0.07f, 0.04f, 0.88f);
            GameObject label = new GameObject("Text", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(panel.transform, false);
            RectTransform labelRect = label.GetComponent<RectTransform>();
            labelRect.anchorMin = new Vector2(0.04f, 0.08f);
            labelRect.anchorMax = new Vector2(0.96f, 0.92f);
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;
            noticeText = label.GetComponent<Text>();
            noticeText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            noticeText.fontSize = 32;
            noticeText.alignment = TextAnchor.MiddleCenter;
            noticeText.color = Color.white;
        }
        noticeText.text = message;
        noticeRoot.SetActive(true);
        if (hideNoticeRoutine != null)
            StopCoroutine(hideNoticeRoutine);
        hideNoticeRoutine = StartCoroutine(HideNoticeAfterDelay());
    }

    private IEnumerator HideNoticeAfterDelay()
    {
        yield return new WaitForSeconds(2.5f);
        if (noticeRoot != null)
            noticeRoot.SetActive(false);
    }

    public void ClearCollectedPieces()
    {
        foreach (GameObject piece in collectedPieces)
            if (piece != null)
                Destroy(piece);
        collectedPieces.Clear();
    }

    private void OnDestroy()
    {
        SetPlayerCollisionIgnored(false);
        if (basketGrabInteractable != null)
        {
            basketGrabInteractable.selectEntered.RemoveListener(OnBasketPickedUp);
            basketGrabInteractable.selectExited.RemoveListener(OnBasketReleased);
        }
        if (aimMaterial != null)
            Destroy(aimMaterial);
    }

    /*
    Previous behavior auto-collected pieces that fell through a trigger volume.
    It is intentionally left commented out: pieces are now removed only when
    the held basket is aimed at them and the controller trigger is pressed.

    private void OnTriggerEnter(Collider other)
    {
        Rigidbody body = other != null ? other.attachedRigidbody : null;
        if (body != null && body.gameObject.name.StartsWith("Sliced Tree Half"))
            CollectPiece(body.gameObject);
    }
    */
}
