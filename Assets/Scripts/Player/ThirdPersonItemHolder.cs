using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Holds separate, purely visual 3rd-person item models (WorldModels) attached to the player's
/// right hand bone via an unscaled anchor (immune to Blender 100x Armature scale).
/// - 1st-person ViewModels stay untouched on the Camera (zero jumping).
/// - Designers can freely Move / Rotate / Scale each 3p_* model inside ThirdPersonHandAnchor by hand.
/// - Works identically in Solo F5 Debug View AND in Co-op for remote teammates.
/// </summary>
[DisallowMultipleComponent]
public class ThirdPersonItemHolder : MonoBehaviour
{
    [Serializable]
    public class ItemVisualEntry
    {
        public string itemName;
        public string[] aliases;
        public GameObject visualModel;
    }

    [Header("Hand Anchor (follows DEF-hand.r in world space)")]
    public Transform handAnchor;
    [Tooltip("Общее смещение анкера относительно кости правой руки (в метрах)")]
    public Vector3 handOffset = new Vector3(0f, 0f, 0f);
    [Tooltip("Общий доворот анкера относительно направления тела (градусы)")]
    public Vector3 handEulerOffset = Vector3.zero;

    [Header("3rd-Person Visual Models (настраиваются руками внутри ThirdPersonHandAnchor)")]
    public List<ItemVisualEntry> entries = new List<ItemVisualEntry>();

    private Transform rightHandBone;
    private PlayerInventory localInventory;
    private PlayerMovement localMovement;
    private GameObject currentActiveVisual;
    private Animator currentActiveWeaponAnimator;
    private string lastSyncedItemName = null;
    private bool isThirdPersonVisible = false;
    private bool isRemoteControlled = false;

    public bool HasEntries => entries != null && entries.Count > 0;

    private void Awake()
    {
        localInventory = GetComponent<PlayerInventory>();
        localMovement = GetComponent<PlayerMovement>();
        if (handAnchor == null)
        {
            handAnchor = transform.Find("ThirdPersonHandAnchor");
        }

        ResolveRightHandBone();

        // By default hide all 3p items until an active slot is synced
        SetActiveItemByName("");
    }

    private void Start()
    {
        // Determine whether this is a remote player in co-op
        var netId = GetComponent<Mirror.NetworkIdentity>();
        if (netId != null && Mirror.NetworkClient.active && !netId.isLocalPlayer)
        {
            isRemoteControlled = true;
            SetThirdPersonVisible(true);
        }
        else
        {
            isRemoteControlled = false;
            var cam = GetComponentInChildren<PlayerCamera>(true);
            bool startThirdPerson = cam != null && cam.isThirdPerson;
            SetThirdPersonVisible(startThirdPerson);
        }
    }

    private void ResolveRightHandBone()
    {
        if (rightHandBone != null) return;

        PlayerCamera cam = GetComponentInChildren<PlayerCamera>(true);
        foreach (var anim in GetComponentsInChildren<Animator>(true))
        {
            if (anim == null || anim.GetComponentInParent<EquipableItem>() != null) continue;
            if (cam != null && anim.transform.IsChildOf(cam.transform)) continue;

            if (anim.isHuman)
            {
                rightHandBone = anim.GetBoneTransform(HumanBodyBones.RightHand);
                if (rightHandBone != null) return;
            }
        }

        rightHandBone = FindChildRecursive(transform, "DEF-hand.r");
        if (rightHandBone == null)
        {
            rightHandBone = FindChildRecursive(transform, "hand.r");
        }
    }

    private static Transform FindChildRecursive(Transform parent, string targetName)
    {
        if (parent == null) return null;
        foreach (Transform child in parent)
        {
            if (string.Equals(child.name, targetName, StringComparison.OrdinalIgnoreCase))
            {
                return child;
            }
            Transform found = FindChildRecursive(child, targetName);
            if (found != null) return found;
        }
        return null;
    }

    private void Update()
    {
        // For local player (Solo or Host/Client local), automatically mirror active inventory slot & speed to 3p hand model
        if (!isRemoteControlled)
        {
            if (localInventory != null)
            {
                EquipableItem active = localInventory.GetActiveItem();
                string activeName = (active != null && active.itemData != null) ? active.itemData.itemName : "";
                if (activeName != lastSyncedItemName)
                {
                    SetActiveItemByName(activeName);
                }
            }

            if (localMovement != null && currentActiveWeaponAnimator != null)
            {
                float animSpeed = localMovement.IsMoving ? (localMovement.IsSprinting ? 2f : (localMovement.IsCrouching ? 0.5f : 1f)) : 0f;
                SetActiveWeaponAnimSpeed(animSpeed);
            }
        }
    }

    private void LateUpdate()
    {
        if (handAnchor == null) return;
        if (rightHandBone == null) ResolveRightHandBone();

        if (rightHandBone != null)
        {
            handAnchor.position = rightHandBone.position + transform.rotation * handOffset;
            handAnchor.rotation = transform.rotation * Quaternion.Euler(handEulerOffset);
        }
    }

    public void SetRemoteControlled(bool remote)
    {
        isRemoteControlled = remote;
        if (remote)
        {
            SetThirdPersonVisible(true);
        }
    }

    public void SetActiveItemByName(string activeItemName)
    {
        lastSyncedItemName = activeItemName ?? "";
        currentActiveVisual = null;
        currentActiveWeaponAnimator = null;

        if (entries == null) return;
        string target = lastSyncedItemName.Trim();

        foreach (var entry in entries)
        {
            if (entry == null || entry.visualModel == null) continue;
            bool match = !string.IsNullOrEmpty(target) && MatchesEntry(entry, target);
            if (entry.visualModel.activeSelf != match)
            {
                entry.visualModel.SetActive(match);
            }

            if (match)
            {
                currentActiveVisual = entry.visualModel;
                currentActiveWeaponAnimator = entry.visualModel.GetComponentInChildren<Animator>(true);
            }
        }

        // Re-apply shadow/visibility mode so newly activated model respects 1p vs 3p visibility
        ApplyVisibilityMode();
    }

    public void SetActiveWeaponAnimSpeed(float speed)
    {
        if (currentActiveWeaponAnimator == null || !currentActiveWeaponAnimator.isActiveAndEnabled || currentActiveWeaponAnimator.runtimeAnimatorController == null) return;
        foreach (var p in currentActiveWeaponAnimator.parameters)
        {
            if (p.name == "Speed" && p.type == AnimatorControllerParameterType.Float)
            {
                currentActiveWeaponAnimator.SetFloat("Speed", speed, 0.1f, Time.deltaTime);
                return;
            }
        }
    }

    public void TriggerActiveWeaponAnim(string triggerName)
    {
        if (string.IsNullOrEmpty(triggerName)) return;
        if (currentActiveWeaponAnimator == null || !currentActiveWeaponAnimator.isActiveAndEnabled || currentActiveWeaponAnimator.runtimeAnimatorController == null) return;
        foreach (var p in currentActiveWeaponAnimator.parameters)
        {
            if (p.name == triggerName && p.type == AnimatorControllerParameterType.Trigger)
            {
                currentActiveWeaponAnimator.SetTrigger(triggerName);
                return;
            }
        }
    }

    public void SetThirdPersonVisible(bool visible)
    {
        isThirdPersonVisible = visible;
        ApplyVisibilityMode();
    }

    private void ApplyVisibilityMode()
    {
        if (handAnchor == null) return;

        ShadowCastingMode mode = isThirdPersonVisible ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly;
        foreach (var rend in handAnchor.GetComponentsInChildren<Renderer>(true))
        {
            if (rend == null) continue;
            rend.shadowCastingMode = mode;
        }
    }

    private static bool MatchesEntry(ItemVisualEntry entry, string target)
    {
        if (!string.IsNullOrEmpty(entry.itemName))
        {
            if (string.Equals(entry.itemName, target, StringComparison.OrdinalIgnoreCase) ||
                target.IndexOf(entry.itemName, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }

        if (entry.aliases != null)
        {
            foreach (var alias in entry.aliases)
            {
                if (!string.IsNullOrEmpty(alias) &&
                    target.IndexOf(alias, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
