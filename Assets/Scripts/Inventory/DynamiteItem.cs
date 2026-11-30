using UnityEngine;

public class DynamiteItem : EquipableItem
{
    [Header("References")]
    public Transform playerCamera;
    public GameObject handMesh;

    [Header("Prefabs")]
    [Tooltip("The actual placed dynamite prefab with PlacedDynamite script attached")]
    public GameObject placedDynamitePrefab;
    [Tooltip("A visual preview model (semi-transparent, no colliders)")]
    public GameObject previewDynamitePrefab;

    [Header("Settings")]
    public float attachDistance = 3.0f;
    public LayerMask interactLayer = ~0;

    private GameObject previewInstance;
    private DestructibleWall targetWall;
    private bool isEquipped = false;
    private Vector3 placePosition;
    private Quaternion placeRotation;

    private InputReader inputReader => PlayerInventory.Instance != null ? PlayerInventory.Instance.inputReader : null;

    private void Start()
    {
        if (handMesh != null) handMesh.SetActive(false);
    }

    private void Update()
    {
        if (!isEquipped) return;

        HandlePreviewProjection();
    }

    private bool IsPlayerCollider(Collider col)
    {
        if (col == null) return false;
        if (col.transform.IsChildOf(transform.root)) return true;
        if (col.GetComponentInParent<PlayerHealth>() != null) return true;
        if (col.GetComponentInParent<CharacterController>() != null) return true;
        return false;
    }

    private void HandlePreviewProjection()
    {
        if (inputReader == null) return;

        bool showPreview = false;
        Transform cam = playerCamera != null ? playerCamera : (Camera.main != null ? Camera.main.transform : null);

        if (cam != null && inputReader.IsSecondaryActionPressed)
        {
            RaycastHit[] hits = Physics.RaycastAll(cam.position, cam.forward, attachDistance, interactLayer, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (var hit in hits)
            {
                if (IsPlayerCollider(hit.collider)) continue;

                DestructibleWall wall = hit.collider.GetComponentInParent<DestructibleWall>();
                if (wall != null)
                {
                    targetWall = wall;
                    placePosition = hit.point + hit.normal * 0.04f;
                    placeRotation = Quaternion.LookRotation(hit.normal);
                    showPreview = true;
                    break;
                }
            }
        }

        if (showPreview)
        {
            if (previewInstance == null && previewDynamitePrefab != null)
            {
                previewInstance = Instantiate(previewDynamitePrefab);
                // Disable colliders on the preview to prevent raycast self-hits
                foreach (var col in previewInstance.GetComponentsInChildren<Collider>())
                {
                    col.enabled = false;
                }
            }

            if (previewInstance != null)
            {
                previewInstance.SetActive(true);
                previewInstance.transform.position = placePosition;
                previewInstance.transform.rotation = placeRotation;
            }
        }
        else
        {
            if (previewInstance != null && previewInstance.activeSelf)
            {
                previewInstance.SetActive(false);
            }
            targetWall = null;
        }
    }

    public override void Equip()
    {
        isEquipped = true;
        if (handMesh != null) handMesh.SetActive(true);
    }

    public override void Unequip()
    {
        isEquipped = false;
        if (handMesh != null) handMesh.SetActive(false);

        // Clean up preview instance
        if (previewInstance != null)
        {
            Destroy(previewInstance);
            previewInstance = null;
        }
        targetWall = null;
    }

    public override void PrimaryAction()
    {
        // Only allow placement when projecting on a target wall
        if (isEquipped && targetWall != null && placedDynamitePrefab != null)
        {
            if (Mirror.NetworkClient.active || Mirror.NetworkServer.active)
            {
                if (WildBunch.Networking.World.NetworkWorldState.Instance != null)
                {
                    uint localId = 0;
                    if (WildBunch.Networking.Players.NetworkPlayerIdentity.LocalPlayerInstance != null)
                    {
                        localId = WildBunch.Networking.Players.NetworkPlayerIdentity.LocalPlayerInstance.netId;
                    }
                    WildBunch.Networking.World.NetworkWorldState.Instance.CmdPlaceDynamite(localId, placePosition, placeRotation);
                }
            }
            else
            {
                // Spawn the real dynamite
                GameObject spawnedDynamite = Instantiate(placedDynamitePrefab, placePosition, placeRotation);
                // Parent it to the wall so it stays attached if the wall moves/is destroyed
                spawnedDynamite.transform.SetParent(targetWall.transform, true);

                IgnorePlayerCollisions(spawnedDynamite);

                PlacedDynamite placedScript = spawnedDynamite.GetComponent<PlacedDynamite>();
                if (placedScript != null)
                {
                    placedScript.Initialize(targetWall);
                }
            }

            // Cleanup preview
            if (previewInstance != null)
            {
                Destroy(previewInstance);
                previewInstance = null;
            }

            // Consume dynamite item from inventory
            ConsumeFromInventory();
        }
    }

    private void IgnorePlayerCollisions(GameObject placedObj)
    {
        if (placedObj == null) return;
        GameObject playerObj = PlayerInventory.Instance != null ? PlayerInventory.Instance.gameObject : transform.root.gameObject;
        Collider[] placedCols = placedObj.GetComponentsInChildren<Collider>();
        Collider[] playerCols = playerObj.GetComponentsInChildren<Collider>();
        foreach (var pCol in playerCols)
        {
            foreach (var objCol in placedCols)
            {
                if (pCol != null && objCol != null)
                {
                    Physics.IgnoreCollision(pCol, objCol, true);
                }
            }
        }
    }

    private void ConsumeFromInventory()
    {
        if (PlayerInventory.Instance == null) return;

        int activeIndex = PlayerInventory.Instance.activeSlotIndex;
        if (activeIndex >= 0 && activeIndex < PlayerInventory.Instance.slots.Length)
        {
            if (PlayerInventory.Instance.slots[activeIndex] == this)
            {
                PlayerInventory.Instance.slots[activeIndex] = null;
            }
        }

        Unequip();

        // Notify inventory changes
        PlayerInventory.Instance.onInventoryChanged?.Invoke();
        // Force UI/text refresh
        var heistUI = GameManager.Instance != null ? GameManager.Instance.heistUI : null;
        if (heistUI != null)
        {
            heistUI.SetInteractionText("");
        }
    }
}
