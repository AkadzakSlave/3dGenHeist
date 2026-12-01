using UnityEngine;
using Mirror;
using WildBunch.Networking.Steam;

namespace WildBunch.Networking.Players
{
    /// <summary>
    /// Handles network ownership, player separation (camera, input, audio listener),
    /// and Steam persona synchronization across the network.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkPlayerIdentity : NetworkBehaviour
    {
        public static NetworkPlayerIdentity LocalPlayerInstance { get; private set; }

        [SyncVar(hook = nameof(OnSteamIdChanged))]
        private ulong m_SteamId;

        [SyncVar(hook = nameof(OnPlayerNameChanged))]
        private string m_PlayerName = "Player";

        [SyncVar(hook = nameof(OnHealthChanged))]
        private int m_SyncHealth = 100;

        [SyncVar(hook = nameof(OnDeadChanged))]
        private bool m_SyncIsDead = false;

        public ulong SteamId => m_SteamId;
        public string PlayerName => m_PlayerName;
        public int CurrentHealth => m_SyncHealth;
        public bool IsDead => m_SyncIsDead;

        [Header("Components to isolate")]
        [SerializeField] private Camera playerCamera;
        [SerializeField] private AudioListener audioListener;
        [SerializeField] private MonoBehaviour playerMovement;
        [SerializeField] private MonoBehaviour playerCameraController;
        [SerializeField] private MonoBehaviour playerInteraction;
        [SerializeField] private GameObject remoteBodyMesh;

        private TextMesh m_Nameplate;

        private void Awake()
        {
            AutoDiscoverComponents();
        }

        private void AutoDiscoverComponents()
        {
            if (playerCamera == null)
            {
                playerCamera = GetComponentInChildren<Camera>(true);
            }

            if (audioListener == null && playerCamera != null)
            {
                audioListener = playerCamera.GetComponent<AudioListener>();
            }

            if (playerMovement == null)
            {
                playerMovement = GetComponent<PlayerMovement>();
            }

            if (playerCameraController == null)
            {
                playerCameraController = GetComponentInChildren<PlayerCamera>(true);
            }

            if (playerInteraction == null)
            {
                playerInteraction = GetComponent<PlayerInteraction>();
            }
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();
            LocalPlayerInstance = this;

            // Destroy any leftover offline player in the scene
            PlayerMovement[] existingPms = FindObjectsByType<PlayerMovement>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var pm in existingPms)
            {
                if (pm.gameObject != this.gameObject && pm.GetComponent<NetworkIdentity>() == null)
                {
                    Destroy(pm.gameObject);
                }
            }

            // Enable local control
            if (playerCamera != null) playerCamera.enabled = true;
            if (audioListener != null) audioListener.enabled = true;
            if (playerMovement != null) playerMovement.enabled = true;
            if (playerCameraController != null) playerCameraController.enabled = true;
            if (playerInteraction != null) playerInteraction.enabled = true;

            // Initialize local player inventory and interaction
            var inv = GetComponent<PlayerInventory>();
            if (inv != null)
            {
                inv.InitializeLocalPlayer();
            }

            var inter = playerInteraction as PlayerInteraction ?? GetComponent<PlayerInteraction>();
            if (inter != null)
            {
                inter.InitializeLocalPlayer();
            }

            // Ensure proper body shadow/mesh visibility (hide from own first-person camera)
            PlayerBodyVisibility bodyVis = GetComponent<PlayerBodyVisibility>();
            if (bodyVis != null)
            {
                bodyVis.SetLocalPlayer(true);
            }

            // Update GameManager references to local player
            if (GameManager.Instance != null)
            {
                GameManager.Instance.playerTransform = transform;
                GameManager.Instance.playerController = GetComponent<CharacterController>();
                PlayerHealth myHealth = GetComponent<PlayerHealth>();
                if (myHealth != null)
                {
                    GameManager.Instance.RegisterPlayerHealth(myHealth);
                }
            }

            // Send local identity to server
            ulong localId = SteamBootstrap.CurrentSteamId != Steamworks.CSteamID.Nil ? SteamBootstrap.CurrentSteamId.m_SteamID : 0;
            string localName = SteamBootstrap.CurrentPersonaName;
            CmdSetIdentity(localId, localName);

            Debug.Log($"[NetworkPlayerIdentity] Local player initialized: {localName} (SteamID: {localId})");
        }

        public override void OnStartClient()
        {
            base.OnStartClient();

            CreateNameplate();

            // Игнорируем физические коллизии игрока со всеми выброшенными предметами в мире
            WorldEquipment[] allItems = FindObjectsByType<WorldEquipment>();
            foreach (var we in allItems)
            {
                if (we != null) we.IgnoreAllPlayerCollisions();
            }

            if (!isLocalPlayer)
            {
                // Disable remote player local sensory and input components
                if (playerCamera != null) playerCamera.enabled = false;
                if (audioListener != null) audioListener.enabled = false;
                if (playerMovement != null) playerMovement.enabled = false;
                if (playerCameraController != null) playerCameraController.enabled = false;
                if (playerInteraction != null) playerInteraction.enabled = false;

                var remoteInv = GetComponent<PlayerInventory>();
                if (remoteInv != null) remoteInv.UnbindInput();

                var remoteInter = GetComponent<PlayerInteraction>();
                if (remoteInter != null) remoteInter.UnbindInput();

                // Disable CharacterController on remote proxy to avoid collision fights with local controller
                CharacterController cc = GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;

                // Ensure remote body mesh is fully visible with all animations
                PlayerBodyVisibility remoteBodyVis = GetComponent<PlayerBodyVisibility>();
                if (remoteBodyVis != null)
                {
                    remoteBodyVis.SetLocalPlayer(false);
                }
                else if (remoteBodyMesh != null)
                {
                    remoteBodyMesh.SetActive(true);
                }
            }
        }

        private void CreateNameplate()
        {
            if (isLocalPlayer) return; // Local player doesn't need to see their own nameplate

            GameObject nameplateObj = new GameObject("Nameplate");
            nameplateObj.transform.SetParent(transform);
            nameplateObj.transform.localPosition = new Vector3(0, 2.1f, 0);

            m_Nameplate = nameplateObj.AddComponent<TextMesh>();
            m_Nameplate.fontSize = 28;
            m_Nameplate.characterSize = 0.05f;
            m_Nameplate.alignment = TextAlignment.Center;
            m_Nameplate.anchor = TextAnchor.MiddleCenter;
            m_Nameplate.color = Color.white;
            UpdateNameplateText();
        }

        private void UpdateNameplateText()
        {
            if (m_Nameplate == null) return;
            if (m_SyncIsDead)
            {
                m_Nameplate.text = $"[DOWN] {m_PlayerName}";
                m_Nameplate.color = new Color(1f, 0.25f, 0.25f, 1f);
            }
            else
            {
                m_Nameplate.text = $"{m_PlayerName} ({m_SyncHealth} HP)";
                m_Nameplate.color = Color.white;
            }
        }

        private void LateUpdate()
        {
            // Face nameplate towards the local player camera
            if (m_Nameplate != null && Camera.main != null)
            {
                m_Nameplate.transform.rotation = Quaternion.LookRotation(m_Nameplate.transform.position - Camera.main.transform.position);
            }
        }

        [Command]
        private void CmdSetIdentity(ulong id, string name)
        {
            m_SteamId = id;
            m_PlayerName = string.IsNullOrEmpty(name) ? "Player" : name;
        }

        [Server]
        public void ServerApplyHealth(int hp, bool isDead)
        {
            m_SyncHealth = hp;
            m_SyncIsDead = isDead;
        }

        [Command]
        public void CmdRequestDamage(int damage)
        {
            PlayerHealth health = GetComponent<PlayerHealth>();
            if (health != null && !health.isDead)
            {
                health.TakeDamage(damage);
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdRevivePlayer(uint targetNetId)
        {
            if (NetworkServer.spawned.TryGetValue(targetNetId, out NetworkIdentity targetIdentity) && targetIdentity != null)
            {
                PlayerHealth health = targetIdentity.GetComponent<PlayerHealth>();
                if (health != null)
                {
                    health.Revive(false);
                    NetworkPlayerIdentity netPlayer = targetIdentity.GetComponent<NetworkPlayerIdentity>();
                    if (netPlayer != null)
                    {
                        netPlayer.ServerApplyHealth(health.currentHealth, false);
                    }
                }
            }
        }

        private void OnHealthChanged(int oldHp, int newHp)
        {
            UpdateNameplateText();
            PlayerHealth health = GetComponent<PlayerHealth>();
            if (health != null)
            {
                health.currentHealth = newHp;
                if (isLocalPlayer && GameManager.Instance != null && GameManager.Instance.heistUI != null)
                {
                    GameManager.Instance.heistUI.UpdateHealth(newHp, health.maxHealth);
                }
                if (newHp < oldHp)
                {
                    health.onDamaged?.Invoke();
                }
            }
        }

        private void OnDeadChanged(bool oldDead, bool newDead)
        {
            UpdateNameplateText();
            PlayerHealth health = GetComponent<PlayerHealth>();
            if (health != null)
            {
                if (newDead && !health.isDead)
                {
                    health.Die();
                }
                else if (!newDead && health.isDead)
                {
                    health.Revive(false);
                }
            }
        }

        private void OnSteamIdChanged(ulong oldId, ulong newId)
        {
            m_SteamId = newId;
        }

        private void OnPlayerNameChanged(string oldName, string newName)
        {
            m_PlayerName = newName;
            UpdateNameplateText();
        }

        private void OnDestroy()
        {
            if (LocalPlayerInstance == this)
            {
                LocalPlayerInstance = null;
            }
        }
    }
}
