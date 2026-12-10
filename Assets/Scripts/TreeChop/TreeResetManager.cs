using UnityEngine;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using UnityEngine.SceneManagement;

public class TreeResetManager : MonoBehaviour
{
    [SerializeField] private KeyCode resetKey = KeyCode.R;

    private TreeSliceTarget startingTree;
    private GameObject backupTree;
    private GameObject currentTree;
    private string originalTreeName;
    private bool wasResetButtonPressed;

    private void Awake()
    {
        startingTree = FindFirstObjectByType<TreeSliceTarget>();
        if (startingTree == null)
        {
            Debug.LogError("TreeResetManager could not find a TreeSliceTarget in the scene.", this);
            enabled = false;
            return;
        }

        currentTree = startingTree.gameObject;
        originalTreeName = currentTree.name;
        backupTree = Instantiate(currentTree);
        backupTree.name = originalTreeName + " [Reset Backup]";
        backupTree.SetActive(false);
    }

    private void Update()
    {
        bool resetPressed = false;
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
            resetPressed = true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(resetKey))
            resetPressed = true;
#endif
        UnityEngine.XR.InputDevice rightController = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool isPressed = false;
        bool bButtonPressed = rightController.isValid &&
            rightController.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out isPressed) && isPressed;
        if (bButtonPressed && !wasResetButtonPressed)
            resetPressed = true;
        wasResetButtonPressed = bButtonPressed;

        if (resetPressed)
            ResetTree();
    }

    public void ResetTree()
    {
        if (backupTree == null)
        {
            Debug.LogError("Tree reset backup is missing. Restart Play mode to create it again.", this);
            return;
        }

        WoodPieceBasketCollector[] baskets = FindObjectsByType<WoodPieceBasketCollector>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (WoodPieceBasketCollector basket in baskets)
            basket.ClearCollectedPieces();

        GameObject[] sceneObjects = GameObject.FindObjectsOfType<GameObject>();
        foreach (GameObject sceneObject in sceneObjects)
        {
            if (sceneObject != null && sceneObject.scene == SceneManager.GetActiveScene() &&
                (sceneObject.name.StartsWith("Sliced Tree Half") || sceneObject.name == "Cut Guide Ring"))
                Destroy(sceneObject);
        }

        // Detached runtime limb objects are outside the tree hierarchy; remove them during reset too.
        TreeLimbSegment[] detachedSegments = FindObjectsByType<TreeLimbSegment>(FindObjectsSortMode.None);
        foreach (TreeLimbSegment segment in detachedSegments)
            if (segment != null && segment.IsDetached)
                Destroy(segment.gameObject);

        if (currentTree != null)
            Destroy(currentTree);

        currentTree = Instantiate(backupTree);
        currentTree.name = originalTreeName;
        currentTree.SetActive(true);
        Debug.Log("Tree reset. Press R to reset it again.", this);
    }

    private void OnDestroy()
    {
        if (backupTree != null)
            Destroy(backupTree);
    }
}
