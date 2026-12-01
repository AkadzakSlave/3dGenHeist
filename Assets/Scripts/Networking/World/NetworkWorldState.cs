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

        [SyncVar(hook = nameof(OnSessionMoneyChanged))]
        private int m_SessionMoney = 0;

        [SyncVar(hook = nameof(OnHeistTimerChanged))]
        private float m_NetworkHeistTimer = 300f;

        [SyncVar(hook = nameof(OnSelectedDossierIndexChanged))]
        private int m_SelectedDossierIndex = -1;

        [SyncVar(hook = nameof(OnTeamStorageChanged))]
        private string m_SyncedTeamStorage = "";

        [Header("Network Spawnable Prefabs")]
        public System.Collections.Generic.List<GameObject> registeredSpawnPrefabs = new System.Collections.Generic.List<GameObject>();

        public int LevelSeed => m_LevelSeed;
        public bool IsHeistActive => m_IsHeistActive;
        public int CurrentDay => m_CurrentDay;
        public int OperationTargetQuota => m_OperationTargetQuota;
        public int AccumulatedMoney => m_AccumulatedMoney;
        public int DepositedMoney => m_DepositedMoney;
        public int SessionMoney => m_SessionMoney;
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

            if (TeamStorageManager.Instance != null)
            {
                m_SyncedTeamStorage = TeamStorageManager.Instance.SerializeStorage();
            }

            if (GameManager.Instance != null)
            {
                m_CurrentDay = GameManager.Instance.currentDay;
                m_OperationTargetQuota = GameManager.Instance.operationTargetQuota;
                m_AccumulatedMoney = GameManager.Instance.accumulatedOperationMoney;
                m_DepositedMoney = GameManager.Instance.depositedMoney;
                m_SessionMoney = GameManager.Instance.sessionMoney;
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

            if (!string.IsNullOrEmpty(m_SyncedTeamStorage) && TeamStorageManager.Instance != null && !isServer)
            {
                TeamStorageManager.Instance.DeserializeStorage(m_SyncedTeamStorage);
            }

            if (!isServer && GameManager.Instance != null)
            {
                GameManager.Instance.currentDay = m_CurrentDay;
                GameManager.Instance.operationTargetQuota = m_OperationTargetQuota;
                GameManager.Instance.accumulatedOperationMoney = m_AccumulatedMoney;
                GameManager.Instance.depositedMoney = m_DepositedMoney;
                GameManager.Instance.sessionMoney = m_SessionMoney;
                GameManager.Instance.onMoneyChanged?.Invoke();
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

        private void OnSessionMoneyChanged(int oldVal, int newVal)
        {
            m_SessionMoney = newVal;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.sessionMoney = newVal;
                GameManager.Instance.onMoneyChanged?.Invoke();
            }
            if (StoreUI.Instance != null && StoreUI.Instance.IsStoreOpen)
            {
                StoreUI.Instance.RefreshUI();
            }
        }

        [Server]
        public void ServerSyncEconomy(int day, int quota, int accumulated, int deposited, int session = -1)
        {
            m_CurrentDay = day;
            m_OperationTargetQuota = quota;
            m_AccumulatedMoney = accumulated;
            m_DepositedMoney = deposited;
            if (session >= 0)
            {
                m_SessionMoney = session;
            }
        }

        [Server]
        public void ServerSyncSessionMoney(int session)
        {
            m_SessionMoney = session;
        }

        [Server]
        public void ServerDepositMoney(int amount, bool thrownBag)
        {
            if (amount <= 0 || GameManager.Instance == null) return;
            GameManager.Instance.depositedMoney += amount;
            m_DepositedMoney = GameManager.Instance.depositedMoney;
            GameManager.Instance.onMoneyChanged?.Invoke();
            RpcNotifyBagDeposited(amount, thrownBag);
        }

        [Command(requiresAuthority = false)]
        public void CmdDepositBagMoney(int amount, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active || amount <= 0 || amount > 1000000) return;
            ServerDepositMoney(amount, false);
        }

        [ClientRpc]
        public void RpcNotifyBagDeposited(int amount, bool thrownBag)
        {
            if (GameManager.Instance != null && GameManager.Instance.audioSource != null && GameManager.Instance.depositSound != null)
            {
                GameManager.Instance.audioSource.PlayOneShot(GameManager.Instance.depositSound);
            }

            if (HeistUI.Instance != null && amount > 0)
            {
                string msg = thrownBag ? $"+${amount} Брошено в фургон!" : $"+${amount}";
                Color col = thrownBag ? new Color(0.35f, 0.95f, 0.45f, 1f) : new Color(0.2f, 1f, 0.4f, 1f);
                HeistUI.Instance.ShowNotification(msg, col);
            }

            if (HeistExtractionZone.ActiveTrunkZone != null)
            {
                HeistExtractionZone.ActiveTrunkZone.UpdateCargoDisplay();
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdPurchaseCart(string serializedCart, int totalCost, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active || string.IsNullOrEmpty(serializedCart) || totalCost < 0) return;
            if (TeamStorageManager.Instance == null || GameManager.Instance == null) return;

            var itemsToBuy = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ItemData, int>>();
            int verifiedCost = 0;

            string[] pairs = serializedCart.Split(';', System.StringSplitOptions.RemoveEmptyEntries);
            foreach (var pair in pairs)
            {
                string[] parts = pair.Split(':');
                if (parts.Length == 2 && int.TryParse(parts[1], out int count) && count > 0)
                {
                    ItemData item = TeamStorageManager.Instance.catalog != null
                        ? TeamStorageManager.Instance.catalog.GetItemByName(parts[0])
                        : null;
                    if (item == null && PlayerInventory.Instance != null)
                    {
                        item = PlayerInventory.Instance.FindItemDataByName(parts[0]);
                    }
                    if (item == null) continue;

                    itemsToBuy.Add(new System.Collections.Generic.KeyValuePair<ItemData, int>(item, count));
                    if (TeamStorageManager.Instance.catalog != null)
                    {
                        var entry = TeamStorageManager.Instance.catalog.GetEntry(item);
                        if (entry != null) verifiedCost += entry.price * count;
                    }
                }
            }

            int finalCost = verifiedCost > 0 ? verifiedCost : totalCost;
            if (itemsToBuy.Count == 0) return;

            if (TeamStorageManager.Instance.PurchaseCart(itemsToBuy, finalCost))
            {
                m_SessionMoney = GameManager.Instance.sessionMoney;
                m_SyncedTeamStorage = TeamStorageManager.Instance.SerializeStorage();
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdBuyDirectItem(string itemName, int price, bool wantsAutoEquip, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active || string.IsNullOrEmpty(itemName) || price < 0) return;
            if (GameManager.Instance == null || TeamStorageManager.Instance == null) return;

            ItemData item = TeamStorageManager.Instance.catalog != null
                ? TeamStorageManager.Instance.catalog.GetItemByName(itemName)
                : null;
            if (item == null && PlayerInventory.Instance != null)
            {
                item = PlayerInventory.Instance.FindItemDataByName(itemName);
            }
            if (item == null) return;

            int verifiedPrice = price;
            if (TeamStorageManager.Instance.catalog != null)
            {
                var entry = TeamStorageManager.Instance.catalog.GetEntry(item);
                if (entry != null) verifiedPrice = entry.price;
            }

            if (GameManager.Instance.sessionMoney < verifiedPrice) return;
            if (!wantsAutoEquip && !TeamStorageManager.Instance.CanAddItem(item, 1)) return;

            GameManager.Instance.sessionMoney -= verifiedPrice;
            m_SessionMoney = GameManager.Instance.sessionMoney;
            GameManager.Instance.onMoneyChanged?.Invoke();

            if (wantsAutoEquip && sender != null)
            {
                TargetRpcGiveEquipment(sender, item.itemName, 0, 0);
            }
            else
            {
                TeamStorageManager.Instance.AddItem(item, 1);
                m_SyncedTeamStorage = TeamStorageManager.Instance.SerializeStorage();
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdBuyAmmo(int ammoTypeInt, int amount, int cost, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active || amount <= 0 || cost < 0 || sender == null) return;
            if (GameManager.Instance == null) return;
            if (GameManager.Instance.sessionMoney < cost) return;

            GameManager.Instance.sessionMoney -= cost;
            m_SessionMoney = GameManager.Instance.sessionMoney;
            GameManager.Instance.onMoneyChanged?.Invoke();

            TargetRpcGiveAmmo(sender, ammoTypeInt, amount);
        }

        [TargetRpc]
        public void TargetRpcGiveAmmo(NetworkConnectionToClient target, int ammoTypeInt, int amount)
        {
            if (PlayerInventory.Instance != null)
            {
                PlayerInventory.Instance.AddAmmo((AmmoType)ammoTypeInt, amount);
            }
            if (StoreUI.Instance != null && StoreUI.Instance.IsStoreOpen)
            {
                StoreUI.Instance.RefreshUI();
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdCheatAddMoney(int amount, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active || GameManager.Instance == null) return;
            GameManager.Instance.sessionMoney += amount;
            m_SessionMoney = GameManager.Instance.sessionMoney;
            GameManager.Instance.onMoneyChanged?.Invoke();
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
        public void CmdCollectLootAtPosition(Vector3 pos, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active || sender == null) return;

            LootItem loot = FindLootNear(pos);
            if (loot == null)
            {
                // Already collected by another player — reject duplicate pickup
                return;
            }

            int val = loot.value;
            int wt = loot.weight;
            string itemName = loot.data != null ? loot.data.itemName : "Loot";

            Destroy(loot.gameObject);
            if (GameManager.Instance != null)
            {
                GameManager.Instance.RecalculateMapLoot();
            }

            RpcDestroyLootAtPosition(pos);
            TargetRpcGrantLoot(sender, val, wt, itemName);
        }

        [TargetRpc]
        public void TargetRpcGrantLoot(NetworkConnectionToClient target, int value, int weight, string itemName)
        {
            if (PlayerInventory.Instance == null) return;

            BagTool bag = PlayerInventory.Instance.GetActiveItem() as BagTool;
            if (bag == null && GameManager.Instance != null)
            {
                bag = GameManager.Instance.GetHeldBag();
            }

            if (bag != null && bag.AddLoot(value, weight))
            {
                if (HeistUI.Instance != null)
                {
                    HeistUI.Instance.ShowNotification($"+${value} ({itemName})", new Color(0.2f, 1f, 0.45f, 1f));
                }

                if (GameManager.Instance != null)
                {
                    GameManager.Instance.onMoneyChanged?.Invoke();
                    GameManager.Instance.RecalculateMapLoot();
                }

                PlayerInventory.Instance.RefreshActiveItemUI();
                PlayerInventory.Instance.onInventoryChanged?.Invoke();
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdThrowMolotov(Vector3 spawnPos, Quaternion rot, Vector3 throwVel, Vector3 angularVel, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active) return;

            GameObject prefab = FindRegisteredPrefab("MolotovProj");
            if (prefab == null) prefab = Resources.Load<GameObject>("NetworkSpawnable/MolotovProj");
            if (prefab != null)
            {
                GameObject obj = Instantiate(prefab, spawnPos, rot);

                if (sender != null && sender.identity != null)
                {
                    Collider[] bottleCols = obj.GetComponentsInChildren<Collider>();
                    Collider[] playerCols = sender.identity.GetComponentsInChildren<Collider>();
                    foreach (var bCol in bottleCols)
                    {
                        foreach (var pCol in playerCols)
                        {
                            if (bCol != null && pCol != null) Physics.IgnoreCollision(bCol, pCol, true);
                        }
                    }
                }

                Rigidbody rb = obj.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.AddForce(throwVel, ForceMode.VelocityChange);
                    rb.angularDamping = 1.0f;
                    rb.maxAngularVelocity = 5.0f;
                    rb.angularVelocity = angularVel;
                }

                NetworkServer.Spawn(obj);
            }
            else
            {
                Debug.LogError("[NetworkWorldState] MolotovProj prefab not found for CmdThrowMolotov!");
            }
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

        [Server]
        public void ServerSyncTeamStorage(string storageData)
        {
            m_SyncedTeamStorage = storageData;
        }

        private void OnTeamStorageChanged(string oldVal, string newVal)
        {
            if (!isServer && TeamStorageManager.Instance != null && !string.IsNullOrEmpty(newVal))
            {
                TeamStorageManager.Instance.DeserializeStorage(newVal);
            }
        }

        public GameObject FindRegisteredPrefab(string lookupName)
        {
            if (string.IsNullOrEmpty(lookupName) || registeredSpawnPrefabs == null) return null;

            // 1. Exact match by WorldEquipment.itemData.itemName (handles localized names like "Кольт")
            foreach (var p in registeredSpawnPrefabs)
            {
                if (p == null) continue;
                var we = p.GetComponent<WorldEquipment>();
                if (we != null && we.itemData != null)
                {
                    if (string.Equals(we.itemData.itemName, lookupName, System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(we.itemData.name, lookupName, System.StringComparison.OrdinalIgnoreCase))
                    {
                        return p;
                    }
                }
            }

            // 2. Fallback match by prefab asset name (for placed utilities like M_Placed, B_Placed, D_Placed)
            var found = registeredSpawnPrefabs.Find(p => p != null &&
                (string.Equals(p.name, lookupName, System.StringComparison.OrdinalIgnoreCase) ||
                 p.name.StartsWith(lookupName, System.StringComparison.OrdinalIgnoreCase)));
            return found;
        }

        [Command(requiresAuthority = false)]
        public void CmdSpawnDroppedEquipment(string itemName, Vector3 pos, Quaternion rot, Vector3 linearVel, Vector3 angularVel, int money, int weight, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active) return;

            GameObject prefab = FindRegisteredPrefab(itemName);
            if (prefab == null) prefab = FindDropPrefabByName(itemName);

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

                // Authoritative Mirror Spawn across all clients and future late-joiners
                NetworkServer.Spawn(obj);

                var eqSync = obj.GetComponent<NetworkWorldEquipmentSync>();
                if (eqSync != null)
                {
                    eqSync.ServerSetBagData(money, weight);
                }
            }
            else
            {
                Debug.LogWarning($"[NetworkWorldState] Could not find spawn prefab for '{itemName}'.");
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdPickupWorldEquipment(uint equipmentNetId, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active) return;

            if (!NetworkServer.spawned.TryGetValue(equipmentNetId, out NetworkIdentity equipIdentity) || equipIdentity == null)
            {
                Debug.Log($"[NetworkWorldState] Pickup rejected: Item netId {equipmentNetId} does not exist or was already picked up.");
                return;
            }

            WorldEquipment we = equipIdentity.GetComponent<WorldEquipment>();
            if (we == null || we.itemData == null || !we.CanPickup)
            {
                return;
            }

            NetworkIdentity playerIdentity = sender != null ? sender.identity : null;
            if (playerIdentity == null)
            {
                return;
            }

            // Distance verification
            float dist = Vector3.Distance(playerIdentity.transform.position, equipIdentity.transform.position);
            if (dist > 5.5f)
            {
                Debug.LogWarning($"[NetworkWorldState] Pickup rejected: Player {playerIdentity.netId} is too far ({dist:F1}m) from {equipIdentity.name}.");
                return;
            }

            string itemName = we.itemData.itemName;
            int money = we.storedMoney;
            int weight = we.storedWeight;

            // Destroy across network first (authoritative despawn)
            NetworkServer.Destroy(equipIdentity.gameObject);

            // Give to the requesting player
            TargetRpcGiveEquipment(sender, itemName, money, weight);
        }

        [TargetRpc]
        public void TargetRpcGiveEquipment(NetworkConnectionToClient target, string itemName, int money, int weight)
        {
            if (PlayerInventory.Instance == null) return;
            ItemData data = PlayerInventory.Instance.FindItemDataByName(itemName);
            if (data == null)
            {
                if (TeamStorageManager.Instance != null && TeamStorageManager.Instance.catalog != null)
                {
                    data = TeamStorageManager.Instance.catalog.GetItemByName(itemName);
                }
            }

            if (data != null && PlayerInventory.Instance.PickupItem(data))
            {
                BagTool bag = GameManager.Instance != null ? GameManager.Instance.GetHeldBag() : null;
                if (bag != null && data.itemType == ItemType.Tool)
                {
                    bag.storedMoney = money;
                    bag.storedWeight = weight;
                    Debug.Log($"[NetworkWorldState] Bag loaded with money: ${money}");
                }
            }

            if (StoreUI.Instance != null && StoreUI.Instance.IsStoreOpen)
            {
                StoreUI.Instance.RefreshUI();
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdTakeItemFromStorage(string itemName, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active || sender == null) return;

            if (TeamStorageManager.Instance == null) return;
            ItemData itemData = TeamStorageManager.Instance.catalog != null ? TeamStorageManager.Instance.catalog.GetItemByName(itemName) : null;
            if (itemData == null && PlayerInventory.Instance != null)
            {
                itemData = PlayerInventory.Instance.FindItemDataByName(itemName);
            }

            if (itemData == null) return;

            if (TeamStorageManager.Instance.GetItemCount(itemData) <= 0)
            {
                Debug.LogWarning($"[NetworkWorldState] Storage pickup rejected: {itemName} is out of stock.");
                return;
            }

            TeamStorageManager.Instance.RemoveItem(itemData, 1);
            ServerSyncTeamStorage(TeamStorageManager.Instance.SerializeStorage());

            TargetRpcGiveEquipment(sender, itemData.itemName, 0, 0);
        }

        [Command(requiresAuthority = false)]
        public void CmdPlaceMine(Vector3 pos, Quaternion rot, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active) return;

            GameObject prefab = FindRegisteredPrefab("M_Placed");
            if (prefab == null) prefab = Resources.Load<GameObject>("NetworkSpawnable/M_Placed");
            if (prefab != null)
            {
                GameObject obj = Instantiate(prefab, pos, rot);
                NetworkServer.Spawn(obj);
            }
            else
            {
                Debug.LogError("[NetworkWorldState] PlacedMine prefab 'M_Placed' not found for CmdPlaceMine!");
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdPlaceBarricade(Vector3 pos, Quaternion rot, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active) return;

            GameObject prefab = FindRegisteredPrefab("B_Placed");
            if (prefab == null) prefab = Resources.Load<GameObject>("NetworkSpawnable/B_Placed");
            if (prefab != null)
            {
                GameObject obj = Instantiate(prefab, pos, rot);
                NetworkServer.Spawn(obj);
            }
            else
            {
                Debug.LogError("[NetworkWorldState] PlacedBarricade prefab 'B_Placed' not found for CmdPlaceBarricade!");
            }
        }

        [Command(requiresAuthority = false)]
        public void CmdPlaceDynamite(Vector3 pos, Quaternion rot, NetworkConnectionToClient sender = null)
        {
            if (!NetworkServer.active) return;

            GameObject prefab = FindRegisteredPrefab("D_Placed");
            if (prefab == null) prefab = Resources.Load<GameObject>("NetworkSpawnable/D_Placed");
            if (prefab != null)
            {
                GameObject obj = Instantiate(prefab, pos, rot);
                NetworkServer.Spawn(obj);
            }
            else
            {
                Debug.LogError("[NetworkWorldState] PlacedDynamite prefab 'D_Placed' not found for CmdPlaceDynamite!");
            }
        }

        private static GameObject FindDropPrefabByName(string itemName)
        {
            if (PlayerInventory.Instance != null && PlayerInventory.Instance.allPossibleItems != null)
            {
                var found = PlayerInventory.Instance.allPossibleItems.Find(i => i != null && i.itemData != null && 
                    (string.Equals(i.itemData.itemName, itemName, System.StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(i.name, itemName, System.StringComparison.OrdinalIgnoreCase)));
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

        [ClientRpc]
        public void RpcPlayExplosionFx(Vector3 pos)
        {
            ProceduralExplosionFX.Spawn(pos, 1.65f);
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
