using UnityEngine;
using Mirror;

namespace WildBunch.Networking.Players
{
    /// <summary>
    /// Synchronizes active equipped item (3rd-person visible mesh & weapon layer),
    /// locomotion animations across ALL child Animators (fixes T-pose on rigged child meshes),
    /// remote weapon firing FX/audio, crouching, and head/aim pitch.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkItemSync : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private PlayerInventory inventory;
        [SerializeField] private PlayerMovement movement;
        [SerializeField] private PlayerCamera playerCam;
        [SerializeField] private Animator characterAnimator;
        [SerializeField] private Transform thirdPersonHammer;
        [SerializeField] private Transform spineOrHeadBone;

        [SyncVar(hook = nameof(OnSlotChanged))]
        private int m_ActiveSlotIndex = -1;

        [SyncVar(hook = nameof(OnActiveItemNameChanged))]
        private string m_ActiveItemName = "";

        [SyncVar]
        private bool m_IsCrouching = false;

        [SyncVar]
        private float m_LookPitch = 0f;

        [SyncVar]
        private float m_AnimSpeed = 0f;

        [SyncVar]
        private bool m_IsGrounded = true;

        private Animator[] m_AllAnimators;
        private ThirdPersonItemHolder m_ThirdPersonHolder;
        private Transform m_RightHandBone;
        private Transform m_RightHandSocket;
        private float m_LastPitchSent = 0f;
        private float m_PitchSendTimer = 0f;
        private float m_LastSpeedSent = -1f;
        private bool m_LastGroundedSent = true;
        private float m_AnimSendTimer = 0f;

        private void Awake()
        {
            if (inventory == null) inventory = GetComponent<PlayerInventory>();
            if (movement == null) movement = GetComponent<PlayerMovement>();
            if (playerCam == null) playerCam = GetComponentInChildren<PlayerCamera>(true);

            m_AllAnimators = GetComponentsInChildren<Animator>(true);
            Animator rootAnim = GetComponent<Animator>();

            if (m_AllAnimators != null)
            {
                // 1. First pass: find the true 3rd-person Humanoid body Animator (never a weapon/camera Animator!)
                foreach (var a in m_AllAnimators)
                {
                    if (a == null) continue;
                    bool isWeaponOrCamera = a.GetComponentInParent<EquipableItem>() != null ||
                                            (playerCam != null && a.transform.IsChildOf(playerCam.transform));
                    if (isWeaponOrCamera) continue;

                    a.applyRootMotion = false;
                    a.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                    bool looksLikeBodyRig = a.runtimeAnimatorController != null && (a.isHuman ||
                                            a.gameObject.name.IndexOf("Gansta", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            a.runtimeAnimatorController.name.Contains("PlayerAnim"));

                    if (a.gameObject != gameObject && looksLikeBodyRig)
                    {
                        characterAnimator = a;
                        break;
                    }
                }

                // 2. Fallback: any non-weapon, non-camera child Animator that has a Controller
                if (characterAnimator == null)
                {
                    foreach (var a in m_AllAnimators)
                    {
                        if (a == null || a.gameObject == gameObject || a.runtimeAnimatorController == null) continue;
                        bool isWeaponOrCamera = a.GetComponentInParent<EquipableItem>() != null ||
                                                (playerCam != null && a.transform.IsChildOf(playerCam.transform));
                        if (!isWeaponOrCamera)
                        {
                            characterAnimator = a;
                            break;
                        }
                    }
                }

                // If a dedicated child rig Animator exists (e.g. NewRigGansta (3)), disable the duplicate root Animator
                // so the two Animators never fight over the same Humanoid skeleton and freeze into T-Pose!
                if (characterAnimator != null && rootAnim != null && rootAnim != characterAnimator)
                {
                    rootAnim.enabled = false;
                }
                else if (characterAnimator == null && rootAnim != null)
                {
                    characterAnimator = rootAnim;
                }

                if (characterAnimator != null)
                {
                    characterAnimator.applyRootMotion = false;
                    characterAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    m_AllAnimators = new Animator[] { characterAnimator };
                }
            }

            if (characterAnimator != null)
            {
                characterAnimator.enabled = true;
                characterAnimator.Rebind();
                characterAnimator.Update(0f);
            }

            if (thirdPersonHammer == null)
            {
                Transform t = transform.Find("Hammer (1)");
                if (t != null) thirdPersonHammer = t;
            }
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();

            if (inventory != null)
            {
                CmdSetSlot(inventory.activeSlotIndex);
                CmdSetActiveItem(GetLocalActiveItemName());
            }
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (m_ThirdPersonHolder == null) m_ThirdPersonHolder = GetComponent<ThirdPersonItemHolder>();

            if (!isLocalPlayer)
            {
                if (m_ThirdPersonHolder != null && m_ThirdPersonHolder.HasEntries)
                {
                    m_ThirdPersonHolder.SetRemoteControlled(true);
                    // Hide all 1st-person Camera ViewModels on remote players (3p WorldModels handle visuals cleanly)
                    if (inventory != null && inventory.allPossibleItems != null)
                    {
                        foreach (var item in inventory.allPossibleItems)
                        {
                            if (item != null) SetChildRenderersEnabled(item.gameObject, false);
                        }
                    }
                }
                else
                {
                    SetupThirdPersonHandSocket();
                }

                ApplyRemoteVisualItem(m_ActiveItemName);
            }
        }

        private void SetupThirdPersonHandSocket()
        {
            Transform rightHand = null;
            if (characterAnimator != null && characterAnimator.isHuman)
            {
                rightHand = characterAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            }
            if (rightHand == null)
            {
                rightHand = FindChildRecursive(transform, "DEF-hand.r");
            }
            if (rightHand == null)
            {
                rightHand = FindChildRecursive(transform, "hand.r");
            }

            if (rightHand != null)
            {
                m_RightHandBone = rightHand;

                // Parent socket to player root (NOT inside Blender 100x-scaled DEF-hand.r) and follow bone in LateUpdate!
                Transform existing = transform.Find("ThirdPersonWeaponSocket");
                if (existing != null)
                {
                    m_RightHandSocket = existing;
                }
                else
                {
                    GameObject socketObj = new GameObject("ThirdPersonWeaponSocket");
                    m_RightHandSocket = socketObj.transform;
                    m_RightHandSocket.SetParent(transform, false);
                    m_RightHandSocket.localScale = Vector3.one;
                }

                // Reparent all remote player's inventory items cleanly into the unscaled hand socket (preserving world scale!)
                if (inventory != null && inventory.allPossibleItems != null)
                {
                    foreach (var item in inventory.allPossibleItems)
                    {
                        if (item == null) continue;
                        Quaternion savedLocalRot = item.transform.localRotation;
                        item.transform.SetParent(m_RightHandSocket, true);
                        item.transform.localPosition = Vector3.zero;
                        item.transform.localRotation = savedLocalRot;
                    }
                }
            }
            else
            {
                // Fallback: attach to disabled camera if hand bone not found
                var interaction = GetComponent<PlayerInteraction>();
                if (interaction != null && interaction.itemHolderRoot != null && playerCam != null)
                {
                    interaction.itemHolderRoot.SetParent(playerCam.transform, true);
                }
            }
        }

        private static Transform FindChildRecursive(Transform parent, string targetName)
        {
            if (parent == null) return null;
            foreach (Transform child in parent)
            {
                if (string.Equals(child.name, targetName, System.StringComparison.OrdinalIgnoreCase))
                {
                    return child;
                }
                Transform found = FindChildRecursive(child, targetName);
                if (found != null) return found;
            }
            return null;
        }

        private string GetLocalActiveItemName()
        {
            if (inventory == null) return "";
            EquipableItem active = inventory.GetActiveItem();
            if (active != null && active.itemData != null)
            {
                return active.itemData.itemName;
            }
            return "";
        }

        private void Update()
        {
            if (isLocalPlayer)
            {
                UpdateLocalPlayerSync();
            }
            else
            {
                UpdateRemoteAnimations();
            }
        }

        private void UpdateLocalPlayerSync()
        {
            if (inventory != null)
            {
                if (inventory.activeSlotIndex != m_ActiveSlotIndex)
                {
                    CmdSetSlot(inventory.activeSlotIndex);
                }

                string currentItemName = GetLocalActiveItemName();
                if (currentItemName != m_ActiveItemName)
                {
                    CmdSetActiveItem(currentItemName);
                }
            }

            if (movement != null)
            {
                if (movement.IsCrouching != m_IsCrouching)
                {
                    CmdSetCrouching(movement.IsCrouching);
                }

                float targetAnimSpeed = movement.IsMoving ? (movement.IsSprinting ? 2f : (movement.IsCrouching ? 0.5f : 1f)) : 0f;
                bool grounded = movement.IsGrounded;

                // Also drive any child rig Animator locally (for accurate first-person shadow)
                ApplyLocomotionToAllAnimators(targetAnimSpeed, grounded);

                m_AnimSendTimer += Time.deltaTime;
                if (m_AnimSendTimer >= 0.08f) // ~12 Hz rate limit
                {
                    m_AnimSendTimer = 0f;
                    if (Mathf.Abs(targetAnimSpeed - m_LastSpeedSent) > 0.05f || grounded != m_LastGroundedSent)
                    {
                        m_LastSpeedSent = targetAnimSpeed;
                        m_LastGroundedSent = grounded;
                        CmdSetAnimLocomotion(targetAnimSpeed, grounded);
                    }
                }
            }

            if (playerCam != null)
            {
                m_PitchSendTimer += Time.deltaTime;
                if (m_PitchSendTimer >= 0.1f) // 10 Hz rate limit
                {
                    m_PitchSendTimer = 0f;
                    float currentPitch = playerCam.transform.localEulerAngles.x;
                    if (Mathf.Abs(Mathf.DeltaAngle(currentPitch, m_LastPitchSent)) > 1.5f)
                    {
                        m_LastPitchSent = currentPitch;
                        CmdSetLookPitch(currentPitch);
                    }
                }
            }
        }

        private void UpdateRemoteAnimations()
        {
            ApplyLocomotionToAllAnimators(m_AnimSpeed, m_IsGrounded);
            if (m_ThirdPersonHolder != null)
            {
                m_ThirdPersonHolder.SetActiveWeaponAnimSpeed(m_AnimSpeed);
            }
        }

        private void ApplyLocomotionToAllAnimators(float speed, bool grounded)
        {
            if (m_AllAnimators == null) return;
            foreach (var anim in m_AllAnimators)
            {
                if (anim == null || !anim.isActiveAndEnabled || anim.runtimeAnimatorController == null) continue;
                SetAnimatorFloatSafe(anim, "Speed", speed, 0.1f, Time.deltaTime);
                SetAnimatorBoolSafe(anim, "IsGrounded", grounded);
            }
        }

        private static void SetAnimatorFloatSafe(Animator anim, string param, float val, float dampTime, float deltaTime)
        {
            foreach (var p in anim.parameters)
            {
                if (p.name == param && p.type == AnimatorControllerParameterType.Float)
                {
                    anim.SetFloat(param, val, dampTime, deltaTime);
                    return;
                }
            }
        }

        private static void SetAnimatorBoolSafe(Animator anim, string param, bool val)
        {
            foreach (var p in anim.parameters)
            {
                if (p.name == param && p.type == AnimatorControllerParameterType.Bool)
                {
                    anim.SetBool(param, val);
                    return;
                }
            }
        }

        private static void SetAnimatorTriggerSafe(Animator anim, string param)
        {
            foreach (var p in anim.parameters)
            {
                if (p.name == param && p.type == AnimatorControllerParameterType.Trigger)
                {
                    anim.SetTrigger(param);
                    return;
                }
            }
        }

        [Command]
        private void CmdSetSlot(int slotIndex)
        {
            m_ActiveSlotIndex = slotIndex;
        }

        [Command]
        private void CmdSetActiveItem(string itemName)
        {
            m_ActiveItemName = itemName ?? "";
        }

        [Command]
        private void CmdSetCrouching(bool crouching)
        {
            m_IsCrouching = crouching;
        }

        [Command]
        private void CmdSetLookPitch(float pitch)
        {
            m_LookPitch = pitch;
        }

        [Command]
        private void CmdSetAnimLocomotion(float speed, bool grounded)
        {
            m_AnimSpeed = speed;
            m_IsGrounded = grounded;
        }

        public void NotifyWeaponFired(Vector3 origin, Vector3 hitPoint)
        {
            if (!isLocalPlayer) return;
            CmdNotifyWeaponFired(origin, hitPoint);
        }

        [Command]
        private void CmdNotifyWeaponFired(Vector3 origin, Vector3 hitPoint)
        {
            RpcPlayRemoteFireEffects(origin, hitPoint);
        }

        [ClientRpc]
        private void RpcPlayRemoteFireEffects(Vector3 origin, Vector3 hitPoint)
        {
            if (isLocalPlayer) return;
            if (m_ThirdPersonHolder != null) m_ThirdPersonHolder.TriggerActiveWeaponAnim("Fire");

            WeaponItem activeWeapon = FindRemoteWeapon(m_ActiveItemName);
            if (activeWeapon != null)
            {
                activeWeapon.PlayRemoteFireEffects(origin, hitPoint);
            }

            if (m_AllAnimators != null)
            {
                foreach (var anim in m_AllAnimators)
                {
                    if (anim != null && anim.isActiveAndEnabled && anim.runtimeAnimatorController != null)
                    {
                        SetAnimatorTriggerSafe(anim, "Fire");
                    }
                }
            }
        }

        private WeaponItem FindRemoteWeapon(string itemName)
        {
            if (inventory == null || inventory.allPossibleItems == null || string.IsNullOrEmpty(itemName)) return null;
            foreach (var item in inventory.allPossibleItems)
            {
                if (item is WeaponItem w && w.itemData != null &&
                    string.Equals(w.itemData.itemName, itemName, System.StringComparison.OrdinalIgnoreCase))
                {
                    return w;
                }
            }
            return null;
        }

        private void OnSlotChanged(int oldSlot, int newSlot)
        {
            m_ActiveSlotIndex = newSlot;
        }

        private void OnActiveItemNameChanged(string oldName, string newName)
        {
            m_ActiveItemName = newName;
            if (isLocalPlayer) return;
            ApplyRemoteVisualItem(newName);
        }

        private void ApplyRemoteVisualItem(string activeName)
        {
            bool isHammer = !string.IsNullOrEmpty(activeName) &&
                (activeName.IndexOf("Молот", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                 activeName.IndexOf("Hammer", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                 activeName.IndexOf("Кувалд", System.StringComparison.OrdinalIgnoreCase) >= 0);

            if (m_ThirdPersonHolder == null) m_ThirdPersonHolder = GetComponent<ThirdPersonItemHolder>();
            bool useDedicated3pHolder = (m_ThirdPersonHolder != null && m_ThirdPersonHolder.HasEntries);

            if (useDedicated3pHolder)
            {
                m_ThirdPersonHolder.SetActiveItemByName(activeName);
                if (thirdPersonHammer != null) thirdPersonHammer.gameObject.SetActive(false);
            }
            else if (thirdPersonHammer != null)
            {
                thirdPersonHammer.gameObject.SetActive(isHammer);
            }

            if (inventory == null || inventory.allPossibleItems == null) return;

            string activeWeaponLayer = null;
            bool hasWeaponEquipped = false;

            foreach (var item in inventory.allPossibleItems)
            {
                if (item == null) continue;

                bool isMatch = !string.IsNullOrEmpty(activeName) && item.itemData != null &&
                    string.Equals(item.itemData.itemName, activeName, System.StringComparison.OrdinalIgnoreCase);

                if (item is WeaponItem w && isMatch)
                {
                    hasWeaponEquipped = true;
                    activeWeaponLayer = w.GetTargetLayerName();
                }

                // When dedicated 3p models exist, keep all 1st-person ViewModel renderers hidden on remote players
                if (useDedicated3pHolder)
                {
                    SetChildRenderersEnabled(item.gameObject, false);
                    continue;
                }

                if (item is WeaponItem wMesh)
                {
                    if (!wMesh.gameObject.activeSelf) wMesh.gameObject.SetActive(true);
                    if (wMesh.weaponMesh != null)
                    {
                        wMesh.weaponMesh.SetActive(isMatch);
                    }
                    else
                    {
                        wMesh.gameObject.SetActive(isMatch);
                    }
                }
                else if (item is BagTool bag)
                {
                    if (!bag.gameObject.activeSelf) bag.gameObject.SetActive(true);
                    if (bag.bagMesh != null) bag.bagMesh.SetActive(isMatch);
                    else SetChildRenderersEnabled(bag.gameObject, isMatch);
                }
                else if (item is HammerTool hammer)
                {
                    if (!hammer.gameObject.activeSelf) hammer.gameObject.SetActive(true);
                    if (hammer.hammerMesh != null) hammer.hammerMesh.SetActive(isMatch);
                    else SetChildRenderersEnabled(hammer.gameObject, isMatch);
                }
                else if (item is MineItem mine)
                {
                    if (!mine.gameObject.activeSelf) mine.gameObject.SetActive(true);
                    if (mine.handMesh != null) mine.handMesh.SetActive(isMatch);
                    else SetChildRenderersEnabled(mine.gameObject, isMatch);
                }
                else if (item is DynamiteItem dyn)
                {
                    if (!dyn.gameObject.activeSelf) dyn.gameObject.SetActive(true);
                    if (dyn.handMesh != null) dyn.handMesh.SetActive(isMatch);
                    else SetChildRenderersEnabled(dyn.gameObject, isMatch);
                }
                else if (item is BarricadeItem bar)
                {
                    if (!bar.gameObject.activeSelf) bar.gameObject.SetActive(true);
                    if (bar.handMesh != null) bar.handMesh.SetActive(isMatch);
                    else SetChildRenderersEnabled(bar.gameObject, isMatch);
                }
                else if (item is MolotovItem mol)
                {
                    if (!mol.gameObject.activeSelf) mol.gameObject.SetActive(true);
                    if (mol.handMesh != null) mol.handMesh.SetActive(isMatch);
                    else SetChildRenderersEnabled(mol.gameObject, isMatch);
                }
                else
                {
                    SetChildRenderersEnabled(item.gameObject, isMatch);
                }
            }

            // Update ALL character Animators (including child rigged model NewRigGansta)
            if (m_AllAnimators != null)
            {
                string[] weaponLayers = { "Weapon Layer", "Colt Layer", "Thompson Layer", "Shotgun Layer", "Upper Layer", "Hammer Layer" };
                foreach (var anim in m_AllAnimators)
                {
                    if (anim == null || anim.runtimeAnimatorController == null) continue;
                    SetAnimatorBoolSafe(anim, "IsEquipped", hasWeaponEquipped);
                    SetAnimatorBoolSafe(anim, "IsArmed", isHammer);

                    foreach (var layerName in weaponLayers)
                    {
                        int idx = anim.GetLayerIndex(layerName);
                        if (idx != -1)
                        {
                            float weight = 0f;
                            if (isHammer && layerName == "Hammer Layer") weight = 1f;
                            else if (!string.IsNullOrEmpty(activeWeaponLayer) && layerName == activeWeaponLayer) weight = 1f;
                            anim.SetLayerWeight(idx, weight);
                        }
                    }
                }
            }
        }

        private static void SetChildRenderersEnabled(GameObject go, bool enabled)
        {
            if (go == null) return;
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                if (r != null) r.enabled = enabled;
            }
        }

        public void NotifyLocalHammerSwing(bool isHit)
        {
            if (!isLocalPlayer) return;
            CmdPlayHammerSwing(isHit);
        }

        [Command]
        private void CmdPlayHammerSwing(bool isHit)
        {
            RpcPlayHammerSwing(isHit);
        }

        [ClientRpc(includeOwner = false)]
        private void RpcPlayHammerSwing(bool isHit)
        {
            if (m_AllAnimators == null) return;
            string trig = isHit ? "Hit" : "Miss";
            foreach (var anim in m_AllAnimators)
            {
                if (anim != null && anim.isActiveAndEnabled && anim.runtimeAnimatorController != null)
                {
                    anim.SetTrigger(trig);
                }
            }
        }

        private void LateUpdate()
        {
            // Keep child 3D model strictly anchored to player root (prevents drift behind nameplate/weapon)
            if (characterAnimator != null && characterAnimator.transform != transform)
            {
                characterAnimator.transform.localPosition = Vector3.zero;
                characterAnimator.transform.localRotation = Quaternion.identity;
            }

            if (isLocalPlayer) return;

            if (m_RightHandSocket != null && m_RightHandBone != null)
            {
                m_RightHandSocket.position = m_RightHandBone.position + transform.rotation * new Vector3(0f, 0.02f, 0.04f);
                m_RightHandSocket.rotation = transform.rotation;
            }

            if (spineOrHeadBone != null)
            {
                spineOrHeadBone.localEulerAngles = new Vector3(m_LookPitch, spineOrHeadBone.localEulerAngles.y, spineOrHeadBone.localEulerAngles.z);
            }

            if (playerCam != null)
            {
                playerCam.transform.localEulerAngles = new Vector3(m_LookPitch, 0f, 0f);
            }
        }
    }
}
