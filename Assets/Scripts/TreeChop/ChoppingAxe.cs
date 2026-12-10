using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Follows one VR controller and reports fast axe contacts with their cut plane.
/// Add one instance per controller, then assign that hand's controller anchor
/// and a trigger collider placed around the axe head.
/// </summary>
[RequireComponent(typeof(Rigidbody))] //lets physics affetc the component
public sealed class ChoppingAxe : MonoBehaviour
{
    [Header("Controller")]
    [SerializeField] private Transform controllerAnchor;
    [SerializeField] private bool isLeftController;

    [Header("Chop detection")]
    [SerializeField, Min(0.1f)] private float chopSpeedThreshold = 0.9f;
    [SerializeField] private Collider chopTrigger;
    [SerializeField] private Vector3 localCuttingEdgeDirection = Vector3.up;
    [Header("Hit haptics")]
    [SerializeField, Range(0f, 1f)] private float hitHapticAmplitude = 0.6f;
    [SerializeField, Min(0.01f)] private float hitHapticDuration = 0.10f;
    private bool warnedHapticsUnavailable;


    private Rigidbody axeBody;
    private Vector3 previousAnchorPosition;
    private Vector3 controllerVelocity;
    private bool hasPreviousAnchorPosition; //does it have a previous anchor position to compare against?
    private readonly HashSet<int> hitColliders = new HashSet<int>();
    private bool hitThisSwing; 

    /// <summary>Raised once per swing after the axe makes a valid fast contact.</summary>
    public event Action<ChoppingAxe, Collider, Vector3, Vector3, Vector3, Vector3> Hit;

    public bool IsLeftController => isLeftController;
    public Vector3 ControllerVelocity => controllerVelocity;
    public Vector3 CuttingEdgeDirection => transform.TransformDirection(localCuttingEdgeDirection).normalized;
    public float ControllerSpeed => controllerVelocity.magnitude;
    public bool IsSwinging => ControllerSpeed >= chopSpeedThreshold;

    public bool PulseHitHaptic()
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(isLeftController ? XRNode.LeftHand : XRNode.RightHand);
        if (!device.isValid || !device.TryGetHapticCapabilities(out HapticCapabilities capabilities) || !capabilities.supportsImpulse)
        {
            if (!warnedHapticsUnavailable)
            {
                Debug.LogWarning($"No impulse haptics available for the {(isLeftController ? "left" : "right")} controller.", this);
                warnedHapticsUnavailable = true;
            }
            return false;
        }
        return device.SendHapticImpulse(0u, Mathf.Clamp01(hitHapticAmplitude), Mathf.Max(0.01f, hitHapticDuration));
    }

    private void Awake()
    {
        axeBody = GetComponent<Rigidbody>();
        axeBody.isKinematic = true;
        axeBody.useGravity = false;
        axeBody.interpolation = RigidbodyInterpolation.Interpolate;

        if (chopTrigger == null)
            chopTrigger = GetComponent<Collider>();

        if (chopTrigger != null)
            chopTrigger.isTrigger = true;
        else
            Debug.LogError("ChoppingAxe needs a trigger collider around its axe head.", this);
    }

    private void LateUpdate()
    {
        if (controllerAnchor == null)
        {
            controllerVelocity = Vector3.zero;
            hasPreviousAnchorPosition = false;
            hitThisSwing = false;
            hitColliders.Clear();
            return;
        }

        Vector3 currentPosition = controllerAnchor.position;
        if (hasPreviousAnchorPosition && Time.deltaTime > 0f)
            controllerVelocity = (currentPosition - previousAnchorPosition) / Time.deltaTime;
        else
            controllerVelocity = Vector3.zero;

        previousAnchorPosition = currentPosition;
        hasPreviousAnchorPosition = true;
        if (ControllerSpeed < chopSpeedThreshold * 0.5f)
        {
            hitThisSwing = false;
            hitColliders.Clear();
        }
        transform.SetPositionAndRotation(currentPosition, controllerAnchor.rotation);
    }

    public void Configure(Transform anchor, bool leftController)
    {
        controllerAnchor = anchor;
        isLeftController = leftController;
        hasPreviousAnchorPosition = false;
        hitThisSwing = false;
        hitColliders.Clear();
    }

    private void OnTriggerEnter(Collider other) => TryReportHit(other);
    private void OnTriggerStay(Collider other) => TryReportHit(other);

    private void OnTriggerExit(Collider other)
    {
        if (other != null)
            hitColliders.Remove(other.GetInstanceID());
    }

    private void TryReportHit(Collider other)
    {
        if (other == null || !IsSwinging || hitThisSwing || other.GetComponentInParent<ChoppingAxe>() != null)
            return;

        int colliderId = other.GetInstanceID();
        if (hitColliders.Contains(colliderId))
            return;

        Vector3 rayOrigin = chopTrigger != null ? chopTrigger.bounds.center : transform.position;
        if (!TryGetSurfaceContact(other, rayOrigin, controllerVelocity.normalized, out Vector3 hitPoint, out Vector3 surfaceNormal))
        {
            Debug.LogWarning($"Axe overlapped {other.name}, but no surface ray could be found; hit was ignored.", other);
            return;
        }

        // Debounce only after a valid surface contact so OnTriggerStay can retry a missed ray.
        hitThisSwing = true;
        hitColliders.Add(colliderId);
        Vector3 edgeDirection = transform.TransformDirection(localCuttingEdgeDirection).normalized;
        Vector3 cutPlaneNormal = Vector3.Cross(edgeDirection, controllerVelocity).normalized;
        if (cutPlaneNormal.sqrMagnitude < 0.001f)
            cutPlaneNormal = surfaceNormal;

        Debug.DrawRay(hitPoint, surfaceNormal * 0.2f, Color.yellow, 8f);
        Hit?.Invoke(this, other, hitPoint, surfaceNormal, cutPlaneNormal, controllerVelocity);
        Debug.Log($"Axe surface hit {other.name} at {hitPoint:F3}, normal {surfaceNormal:F3}, speed {ControllerSpeed:F2} m/s", other);
    }

#if false
    // Previous bounds-sized multi-ray contact sampler kept for reference.
    private static bool TryGetSurfaceContact(Collider collider, Vector3 origin, Vector3 preferredDirection, out Vector3 hitPoint, out Vector3 surfaceNormal)
    {
        hitPoint = Vector3.zero;
        surfaceNormal = Vector3.zero;
        if (collider == null)
            return false;

        Bounds bounds = collider.bounds;
        float boundsRadius = bounds.extents.magnitude + 0.25f;
        float bestDistance = float.PositiveInfinity;
        RaycastHit bestHit = default;
        bool found = false;

        void TryRay(Vector3 direction, bool throughOrigin)
        {
            if (direction.sqrMagnitude < 0.0001f)
                return;
            direction.Normalize();
            float travel = boundsRadius + (throughOrigin ? Vector3.Distance(origin, bounds.center) : 0f);
            Vector3 start = throughOrigin ? origin - direction * travel : bounds.center - direction * travel;
            Ray ray = new Ray(start, direction);
            if (!collider.Raycast(ray, out RaycastHit candidate, travel * 2f + 0.5f))
                return;

            float distance = (candidate.point - origin).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestHit = candidate;
                found = true;
            }
        }

        // First use the axe's motion path, then aim toward the collider center.
        TryRay(preferredDirection, true);
        TryRay(bounds.center - origin, true);

        // The fallback rays start outside the bounds and sample the nearest surface from six axes.
        TryRay(Vector3.right, false);
        TryRay(Vector3.left, false);
        TryRay(Vector3.up, false);
        TryRay(Vector3.down, false);
        TryRay(Vector3.forward, false);
        TryRay(Vector3.back, false);

        if (!found || bestHit.normal.sqrMagnitude < 0.001f)
            return false;

        hitPoint = bestHit.point;
        surfaceNormal = bestHit.normal.normalized;
        Vector3 towardAxe = origin - hitPoint;
        if (towardAxe.sqrMagnitude > 0.001f && Vector3.Dot(surfaceNormal, towardAxe) < 0f)
            surfaceNormal = -surfaceNormal;
        return surfaceNormal.sqrMagnitude > 0.5f;
    }
#endif

    private bool TryGetSurfaceContact(Collider collider, Vector3 origin, Vector3 preferredDirection, out Vector3 hitPoint, out Vector3 surfaceNormal)
    {
        hitPoint = Vector3.zero;
        surfaceNormal = Vector3.zero;
        if (collider == null)
            return false;

        // Keep contact rays local to the axe head. The tree collider includes its
        // branches and can have huge bounds, so bounds-sized rays can hit elsewhere.
        float rayRadius = chopTrigger != null
            ? Mathf.Clamp(chopTrigger.bounds.extents.magnitude + 0.20f, 0.45f, 1.50f)
            : 0.75f;
        float rayLength = rayRadius * 2f + 0.20f;
        float bestDistance = float.PositiveInfinity;
        RaycastHit bestHit = default;
        bool found = false;

        void TryLocalRay(Vector3 direction)
        {
            if (direction.sqrMagnitude < 0.0001f)
                return;

            direction.Normalize();
            Ray ray = new Ray(origin - direction * rayRadius, direction);
            if (!collider.Raycast(ray, out RaycastHit candidate, rayLength))
                return;

            float distance = (candidate.point - origin).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestHit = candidate;
                found = true;
            }
        }

        // Prefer the incoming swing path so repeated hits land on the surface in front of the axe.
        TryLocalRay(preferredDirection);

        // If the swing ray misses, sample only nearby surfaces around the axe head.
        if (!found)
        {
            TryLocalRay(collider.bounds.center - origin);
            TryLocalRay(Vector3.right);
            TryLocalRay(Vector3.left);
            TryLocalRay(Vector3.up);
            TryLocalRay(Vector3.down);
            TryLocalRay(Vector3.forward);
            TryLocalRay(Vector3.back);
        }

        if (!found || bestHit.normal.sqrMagnitude < 0.001f)
            return false;

        hitPoint = bestHit.point;
        surfaceNormal = bestHit.normal.normalized;
        Vector3 towardAxe = origin - hitPoint;
        if (towardAxe.sqrMagnitude > 0.001f && Vector3.Dot(surfaceNormal, towardAxe) < 0f)
            surfaceNormal = -surfaceNormal;
        return surfaceNormal.sqrMagnitude > 0.5f;
    }
}
