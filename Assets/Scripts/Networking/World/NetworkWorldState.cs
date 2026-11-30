using UnityEngine;
using Mirror;

namespace WildBunch.Networking.World
{
    /// <summary>
    /// Synchronizes global world state, including the procedural level seed
    /// and heist phase across all connected clients.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkWorldState : NetworkBehaviour
    {
        public static NetworkWorldState Instance { get; private set; }

        [SyncVar(hook = nameof(OnSeedChanged))]
        private int m_LevelSeed = 0;

        [SyncVar(hook = nameof(OnHeistActiveChanged))]
        private bool m_IsHeistActive = false;

        [SyncVar(hook = nameof(OnDayChanged))]
        private int m_CurrentDay = 1;

        [SyncVar(hook = nameof(OnQuotaChanged))]
        private int m_OperationTargetQuota = 3000;

        [SyncVar(hook = nameof(OnAccumulatedMoneyChanged))]
        private int m_AccumulatedMoney = 0;

        [SyncVar(hook = nameof(OnDepositedMoneyChanged))]
        private int m_DepositedMoney = 0;

        [SyncVar(hook = nameof(OnHeistTimerChanged))]
        private float m_NetworkHeistTimer = 300f;

        [SyncVar(hook = nameof(OnSelectedDossierIndexChanged))]
        private int m_SelectedDossierIndex = -1;

        public int LevelSeed => m_LevelSeed;
        public bool IsHeistActive => m_IsHeistActive;
        public int CurrentDay => m_CurrentDay;
        public int OperationTargetQuota => m_OperationTargetQuota;
        public int AccumulatedMoney => m_AccumulatedMoney;
        public int DepositedMoney => m_DepositedMoney;
        public float NetworkHeistTimer => m_NetworkHeistTimer;
        public int SelectedDossierIndex => m_SelectedDossierIndex;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            if (Instance == this) Instance = null;
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            if (Instance == this) Instance = null;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();

            // Generate authoritative seed for bank procedural generation
            m_LevelSeed = Random.Range(100000, 9999999);
            Debug.Log($"[NetworkWorldState] Server generated authoritative level seed: {m_LevelSeed}");

            if (LevelGenerator.Instance != null)
            {
                LevelGenerator.Instance.SetSeed(m_LevelSeed);
            }
        }

        public override void OnStartClient()
        {
            base.OnStartClient();

            // Client receives existing seed on connect
            if (m_LevelSeed != 0 && LevelGenerator.Instance != null)
            {
                LevelGenerator.Instance.SetSeed(m_LevelSeed);
            }
        }

        private void OnSeedChanged(int oldSeed, int newSeed)
        {
            m_LevelSeed = newSeed;
            Debug.Log($"[NetworkWorldState] Received synced bank seed: {newSeed}");

            if (LevelGenerator.Instance != null)
            {
                LevelGenerator.Instance.SetSeed(newSeed);
            }
        }

        private void OnHeistActiveChanged(bool oldVal, bool newVal)
        {
            m_IsHeistActive = newVal;
            Debug.Log($"[NetworkWorldState] Heist Active state changed: {newVal}");

            if (newVal && GameManager.Instance != null && !GameManager.Instance.isHeistActive)
            {
                GameManager.Instance.StartHeist();
            }
        }

        [Server]
        public void ServerNotifyHeistStarted()
        {
            m_IsHeistActive = true;
        }

        [Server]
        public void ServerRegenerateNewSeed()
        {
            m_LevelSeed = Random.Range(100000, 9999999);
            m_IsHeistActive = false;
            Debug.Log($"[NetworkWorldState] Server refreshed level seed for new day: {m_LevelSeed}");

            if (LevelGenerator.Instance != null)
            {
                LevelGenerator.Instance.SetSeed(m_LevelSeed);
            }
        }

        [ClientRpc]
        public void RpcStartHeistOperation(int seed, int dossierIndex, float timer)
        {
            Debug.Log($"[NetworkWorldState] RpcStartHeistOperation received. Seed={seed}, DossierIndex={dossierIndex}, Timer={timer}");

            if (GameManager.Instance == null) return;

            // 1. Устанавливаем таймер
            GameManager.Instance.heistTimer = timer;

            // 2. Устанавливаем досье на клиенте (если еще не выбрано)
            if (GameManager.Instance.bankDossiers != null && dossierIndex >= 0 && dossierIndex < GameManager.Instance.bankDossiers.Length)
            {
                GameManager.Instance.selectedDossier = GameManager.Instance.bankDossiers[dossierIndex];
            }

            // 3. Устанавливаем сид для детерминированной генерации банка
            if (LevelGenerator.Instance != null)
            {
                LevelGenerator.Instance.SetSeed(seed);
            }
            Random.InitState(seed);

            // 4. Если на клиенте activeOperationPreset еще не выставлен, берем fallback из LevelGenerator
            LevelPreset preset = GameManager.Instance.activeOperationPreset;
            if (preset == null && LevelGenerator.Instance != null)
            {
                preset = LevelGenerator.Instance.activePreset;
                GameManager.Instance.activeOperationPreset = preset;
            }

            if (preset != null)
            {
                GameManager.Instance.StartCoroutine(GameManager.Instance.HeistLoadingRoutine(preset));
            }
        }

        [ClientRpc]
        public void RpcClearLevel()
        {
            Debug.Log("[NetworkWorldState] RpcClearLevel received. Clearing procedural level...");
            if (LevelGenerator.Instance != null)
            {
                LevelGenerator.Instance.ClearLevel();
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdDamageWallAtPosition(Vector3 wallPos, int damage)
        {
            DestructibleWall closestWall = FindWallNear(wallPos);
            if (closestWall != null)
            {
                closestWall.TakeDamage(damage);
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdDamageEnemy(uint enemyNetId, int damage, Vector3 attackerPos)
        {
            if (NetworkServer.spawned.TryGetValue(enemyNetId, out NetworkIdentity identity) && identity != null)
            {
                EnemyHealth eh = identity.GetComponentInChildren<EnemyHealth>();
                if (eh != null)
                {
                    eh.TakeDamage(damage, attackerPos);
                }
            }
        }

        [ClientRpc]
        public void RpcBreakWallAtPosition(Vector3 wallPos)
        {
            DestructibleWall closestWall = FindWallNear(wallPos);
            if (closestWall != null)
            {
                closestWall.BreakWall();
            }
        }

        private void OnDayChanged(int oldDay, int newDay)
        {
            m_CurrentDay = newDay;
            if (GameManager.Instance != null) GameManager.Instance.currentDay = newDay;
        }

        private void OnQuotaChanged(int oldQuota, int newQuota)
        {
            m_OperationTargetQuota = newQuota;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.operationTargetQuota = newQuota;
                GameManager.Instance.onMoneyChanged?.Invoke();
            }
        }

        private void OnAccumulatedMoneyChanged(int oldVal, int newVal)
        {
            m_AccumulatedMoney = newVal;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.accumulatedOperationMoney = newVal;
                GameManager.Instance.onMoneyChanged?.Invoke();
            }
        }

        private void OnDepositedMoneyChanged(int oldVal, int newVal)
        {
            m_DepositedMoney = newVal;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.depositedMoney = newVal;
                GameManager.Instance.onMoneyChanged?.Invoke();
            }
        }

        [Server]
        public void ServerSyncEconomy(int day, int quota, int accumulated, int deposited)
        {
            m_CurrentDay = day;
            m_OperationTargetQuota = quota;
            m_AccumulatedMoney = accumulated;
            m_DepositedMoney = deposited;
        }

        [Server]
        public void ServerSyncTimer(float timer)
        {
            m_NetworkHeistTimer = timer;
        }

        [Server]
        public void ServerSyncDossier(int index)
        {
            m_SelectedDossierIndex = index;
        }

        private void OnHeistTimerChanged(float oldTimer, float newTimer)
        {
            m_NetworkHeistTimer = newTimer;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.heistTimer = newTimer;
                if (GameManager.Instance.heistUI != null)
                {
                    GameManager.Instance.heistUI.UpdateUI();
                }
            }
        }

        private void OnSelectedDossierIndexChanged(int oldIdx, int newIdx)
        {
            m_SelectedDossierIndex = newIdx;
            if (GameManager.Instance != null && GameManager.Instance.bankDossiers != null)
            {
                if (newIdx >= 0 && newIdx < GameManager.Instance.bankDossiers.Length)
                {
                    var dossier = GameManager.Instance.bankDossiers[newIdx];
                    foreach (var d in GameManager.Instance.bankDossiers) d.Deselect();
                    dossier.Select();
                    GameManager.Instance.selectedDossier = dossier;
                    Debug.Log($"[NetworkWorldState] Synced chosen dossier from host: {dossier.bankName}");

                    if (HeistUI.Instance != null)
                    {
                        HeistUI.Instance.ShowNotification($"Хост выбрал банк: {dossier.bankName} (Сложность: {dossier.difficultyLevel})", new Color(1f, 0.85f, 0.2f, 1f));
                    }
                }
            }
        }

        private Coroutine m_DepartureCountdownCoroutine = null;
        public bool IsDepartureCountdownActive => m_DepartureCountdownCoroutine != null;

        [Server]
        public void ServerStartDepartureCountdown(string title, System.Action onComplete, float duration = 5f)
        {
            if (m_DepartureCountdownCoroutine != null)
            {
                Debug.LogWarning("[NetworkWorldState] Departure countdown already running!");
                return;
            }
            m_DepartureCountdownCoroutine = StartCoroutine(DepartureCountdownRoutine(title, onComplete, duration));
        }

        private System.Collections.IEnumerator DepartureCountdownRoutine(string title, System.Action onComplete, float duration)
        {
            int totalSeconds = Mathf.CeilToInt(duration);
            for (int s = totalSeconds; s > 0; s--)
            {
                RpcShowDepartureCountdown(title, s);
                yield return new WaitForSeconds(1.0f);
            }

            RpcShowDepartureCountdown(title, 0);
            yield return new WaitForSeconds(0.25f);
            m_DepartureCountdownCoroutine = null;
            onComplete?.Invoke();
        }

        [ClientRpc]
        public void RpcShowDepartureCountdown(string title, int secondsRemaining)
        {
            if (HeistUI.Instance != null)
            {
                if (secondsRemaining > 0)
                {
                    Color col = secondsRemaining <= 2 ? new Color(1f, 0.35f, 0.25f, 1f) : new Color(1f, 0.85f, 0.2f, 1f);
                    HeistUI.Instance.ShowNotification($"{title}\nОтправление через: {secondsRemaining}с", col);
                    if (GameManager.Instance != null && GameManager.Instance.heistUI != null)
                    {
                        GameManager.Instance.heistUI.SetInteractionText($"<color=yellow>{title} (Отправление через {secondsRemaining}с)</color>");
                    }
                }
                else
                {
                    HeistUI.Instance.ShowNotification($"{title}\nОтправление!", new Color(0.2f, 1f, 0.45f, 1f));
                    if (GameManager.Instance != null && GameManager.Instance.heistUI != null)
                    {
                        GameManager.Instance.heistUI.SetInteractionText("");
                    }
                }
            }
        }

        [ClientRpc]
        public void RpcSyncOperationStarted(string presetName, int day, int quota, int seed)
        {
            if (Mirror.NetworkServer.active) return; // Host already initialized locally

            if (GameManager.Instance != null)
            {
                GameManager.Instance.isInLobby = false;
                GameManager.Instance.currentDay = day;
                GameManager.Instance.operationTargetQuota = quota;

                if (LevelGenerator.Instance != null && LevelGenerator.Instance.activePreset != null && LevelGenerator.Instance.activePreset.levelName == presetName)
                {
                    GameManager.Instance.activeOperationPreset = LevelGenerator.Instance.activePreset;
                }
                else
                {
                    LevelPreset[] presets = Resources.FindObjectsOfTypeAll<LevelPreset>();
                    foreach (var p in presets)
                    {
                        if (p != null && p.levelName == presetName)
                        {
                            GameManager.Instance.activeOperationPreset = p;
                            break;
                        }
                    }
                }

                Random.InitState(seed);
                GameManager.Instance.SetupDossiers();
                GameManager.Instance.onMoneyChanged?.Invoke();
                Debug.Log($"[NetworkWorldState] Client synchronized operation started: {presetName}, Day {day}, Quota ${quota}, Seed {seed}");
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdRequestProceedToHeist()
        {
            if (GameManager.Instance != null && GameManager.Instance.selectedDossier != null)
            {
                Debug.Log("[NetworkWorldState] Host received ProceedToHeist request from client.");
                GameManager.Instance.ProceedToHeist();
            }
            else
            {
                Debug.LogWarning("[NetworkWorldState] Client requested heist, but host has not selected a dossier yet!");
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdRequestStartOperation()
        {
            if (GameManager.Instance != null && GameManager.Instance.isInLobby)
            {
                Debug.Log("[NetworkWorldState] Host received StartOperation request from client.");
                LevelPreset defaultPreset = GameManager.Instance.activeOperationPreset;
                if (defaultPreset == null && LevelGenerator.Instance != null)
                {
                    defaultPreset = LevelGenerator.Instance.activePreset;
                }
                if (defaultPreset != null)
                {
                    GameManager.Instance.StartOperation(defaultPreset);
                }
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdUnlockVaultAtPosition(Vector3 pos)
        {
            VaultDoor vault = FindVaultNear(pos);
            if (vault != null)
            {
                vault.isLocked = false;
                vault.isOpen = true;
            }
            RpcUnlockVaultAtPosition(pos);
        }

        [ClientRpc]
        public void RpcUnlockVaultAtPosition(Vector3 pos)
        {
            VaultDoor vault = FindVaultNear(pos);
            if (vault != null)
            {
                vault.RemoteSetState(false, true);
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdToggleVaultAtPosition(Vector3 pos, bool open)
        {
            VaultDoor vault = FindVaultNear(pos);
            if (vault != null)
            {
                vault.isOpen = open;
            }
            RpcToggleVaultAtPosition(pos, open);
        }

        [ClientRpc]
        public void RpcToggleVaultAtPosition(Vector3 pos, bool open)
        {
            VaultDoor vault = FindVaultNear(pos);
            if (vault != null)
            {
                vault.RemoteSetState(false, open);
            }
        }

        private VaultDoor FindVaultNear(Vector3 pos)
        {
            VaultDoor[] vaults = FindObjectsByType<VaultDoor>(FindObjectsSortMode.None);
            VaultDoor best = null;
            float minD = 3.5f;

            foreach (var v in vaults)
            {
                if (v == null) continue;
                float d = Vector3.Distance(v.transform.position, pos);
                if (d < minD)
                {
                    minD = d;
                    best = v;
                }
            }

            return best;
        }

        [Command(requiresAuthority = false)]
        public void CmdCollectLootAtPosition(Vector3 pos)
        {
            LootItem loot = FindLootNear(pos);
            if (loot != null)
            {
                Destroy(loot.gameObject);
                if (GameManager.Instance != null)
                {
                    GameManager.Instance.RecalculateMapLoot();
                }
            }
            RpcDestroyLootAtPosition(pos);
        }

        [ClientRpc]
        public void RpcDestroyLootAtPosition(Vector3 pos)
        {
            LootItem loot = FindLootNear(pos);
            if (loot != null)
            {
                Destroy(loot.gameObject);
                if (GameManager.Instance != null)
                {
                    GameManager.Instance.RecalculateMapLoot();
                }
            }
        }

        private LootItem FindLootNear(Vector3 pos)
        {
            LootItem[] items = FindObjectsByType<LootItem>(FindObjectsSortMode.None);
            LootItem best = null;
            float minD = 2.5f;

            foreach (var item in items)
            {
                if (item == null) continue;
                float d = Vector3.Distance(item.transform.position, pos);
                if (d < minD)
                {
                    minD = d;
                    best = item;
                }
            }

            return best;
        }

        [Command(requiresAuthority = false)]
        public void CmdPickupWorldEquipmentAtPosition(Vector3 pos)
        {
            WorldEquipment we = FindWorldEquipmentNear(pos);
            if (we != null)
            {
                Destroy(we.gameObject);
            }
            RpcDestroyWorldEquipmentAtPosition(pos);
        }

        [ClientRpc]
        public void RpcDestroyWorldEquipmentAtPosition(Vector3 pos)
        {
            WorldEquipment we = FindWorldEquipmentNear(pos);
            if (we != null)
            {
                Destroy(we.gameObject);
            }
        }

        private WorldEquipment FindWorldEquipmentNear(Vector3 pos)
        {
            WorldEquipment[] items = FindObjectsByType<WorldEquipment>(FindObjectsSortMode.None);
            WorldEquipment best = null;
            float minD = 2.5f;

            foreach (var item in items)
            {
                if (item == null) continue;
                float d = Vector3.Distance(item.transform.position, pos);
                if (d < minD)
                {
                    minD = d;
                    best = item;
                }
            }

            return best;
        }

        [Command(requiresAuthority = false)]
        public void CmdSpawnDroppedEquipment(string itemName, Vector3 pos, Quaternion rot, Vector3 linearVel, Vector3 angularVel, int money, int weight)
        {
            RpcSpawnDroppedEquipment(itemName, pos, rot, linearVel, angularVel, money, weight);
        }

        [ClientRpc(includeOwner = false)]
        public void RpcSpawnDroppedEquipment(string itemName, Vector3 pos, Quaternion rot, Vector3 linearVel, Vector3 angularVel, int money, int weight)
        {
            GameObject prefab = FindDropPrefabByName(itemName);
            if (prefab != null)
            {
                GameObject obj = Instantiate(prefab, pos, rot);
                WorldEquipment we = obj.GetComponent<WorldEquipment>();
                if (we != null)
                {
                    we.storedMoney = money;
                    we.storedWeight = weight;
                    we.SetPickupCooldown(0.4f);
                }

                Rigidbody rb = obj.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.isKinematic = false;
                    rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    rb.interpolation = RigidbodyInterpolation.Interpolate;
                    rb.linearVelocity = linearVel;
                    rb.angularVelocity = angularVel;
                }
            }
        }

        private static GameObject FindDropPrefabByName(string itemName)
        {
            if (PlayerInventory.Instance != null && PlayerInventory.Instance.allPossibleItems != null)
            {
                var found = PlayerInventory.Instance.allPossibleItems.Find(i => i != null && i.itemData != null && i.itemData.itemName == itemName);
                if (found != null && found.itemData.dropPrefab != null)
                {
                    return found.itemData.dropPrefab;
                }
            }
            return null;
        }

        [Command(requiresAuthority = false)]
        public void CmdRequestExtraction()
        {
            if (GameManager.Instance != null && !GameManager.Instance.isInLobby)
            {
                Debug.Log("[NetworkWorldState] Server received extraction request from client. Triggering ExtractFromHeist...");
                GameManager.Instance.ExtractFromHeist();
            }
        }

        [ClientRpc]
        public void RpcTeleportTeam(Vector3 pos, Quaternion rot)
        {
            // На клиенте находим локального персонажа и телепортируем его CharacterController
            var localNetPlayer = Players.NetworkPlayerIdentity.LocalPlayerInstance;
            if (localNetPlayer != null)
            {
                var cc = localNetPlayer.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                localNetPlayer.transform.position = pos;
                localNetPlayer.transform.rotation = rot;
                var pm = localNetPlayer.GetComponent<PlayerMovement>();
                if (pm != null) pm.ResetVelocity();
                if (cc != null) cc.enabled = true;
            }
        }

        [ClientRpc]
        public void RpcShowDonResults(int total, int quota, int clean, int session, int nextQuota, int quotaNumber, bool isSuccess)
        {
            if (DonResultUI.Instance != null)
            {
                DonResultUI.Instance.ShowResults(total, quota, clean, session, nextQuota, quotaNumber, isSuccess);
            }
        }

        [ClientRpc]
        public void RpcShowLoadingScreen(bool show)
        {
            if (HeistUI.Instance != null)
            {
                if (show) HeistUI.Instance.ShowLoadingScreen();
                else HeistUI.Instance.HideLoadingScreen();
            }
        }

        private DestructibleWall FindWallNear(Vector3 pos)
        {
            DestructibleWall[] walls = FindObjectsByType<DestructibleWall>(FindObjectsSortMode.None);
            DestructibleWall best = null;
            float minD = 2.5f;

            foreach (var w in walls)
            {
                if (w == null) continue;
                float d = Vector3.Distance(w.transform.position, pos);
                if (d < minD)
                {
                    minD = d;
                    best = w;
                }
            }

            return best;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }
    }
}
