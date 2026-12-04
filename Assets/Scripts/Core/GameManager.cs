using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    [Header("Global Progression")]
    public int globalBankBalance = 0;
    public int completedQuotas = 0;

    [Header("Operation Settings (Campaign)")]
    [SerializeField] private int _curDay = 1; public int currentDay { get => _curDay; set => _curDay = value; }
    public int operationTargetQuota = 3000;
    public int accumulatedOperationMoney = 0;
    public int sessionMoney = 0; // Деньги для закупки внутри текущего забега
    public LevelPreset activeOperationPreset;
    public List<LevelPreset> unlockedPresets = new List<LevelPreset>();
    
    [Header("Current Heist Session (Live)")]
    public int depositedMoney = 0;
    public int maxWeight = 80;
    public int allPlayersDeadPenalty = 100;

    [Header("Players")]
    public List<PlayerHealth> activePlayers = new List<PlayerHealth>();

    public int bagMoney
    {
        get
        {
            BagTool bag = GetHeldBag();
            return bag != null ? bag.storedMoney : 0;
        }
    }

    public int currentWeight
    {
        get
        {
            return PlayerInventory.Instance != null ? PlayerInventory.Instance.GetTotalWeight() : 0;
        }
    }

    public BagTool GetHeldBag()
    {
        if (PlayerInventory.Instance == null) return null;
        foreach (var item in PlayerInventory.Instance.slots)
        {
            if (item is BagTool bag) return bag;
        }
        return null;
    }

    [Header("UI References")]
    public HeistUI heistUI;
    public DonResultUI donResultUI;

    [Header("Difficulty & Dossiers")]
    public DifficultyDatabase difficultyDatabase;
    public BankDossier[] bankDossiers; // 2 объекта в грузовике
    public BankDossier selectedDossier;

    [Header("Timer Settings")]
    public float heistTimer = 300f; // 5 минут
    public bool isHeistActive = false;
    private int reinforcementCount = 0;

    [Header("Audio")]
    public AudioSource audioSource;
    public AudioClip depositSound;

    [Header("Events")]
    public UnityEvent onMoneyChanged;
    public UnityEvent onHeistStarted;
    public UnityEvent onGlobalBalanceChanged;

    [Header("State & Teleportation")]
    public bool isInLobby = true;
    public Transform playerTransform;
    public CharacterController playerController;
    public LevelGenerator levelGenerator;
    
    [Header("Spawn Points")]
    public Transform lobbySpawnPoint;
    public Transform motelSpawnPoint;
    public Transform bossRoomSpawnPoint;

    private float zeroTimerDelay = 3f;
    private float currentZeroDelay = 0f;
    private bool isProcessingPlayerWipe = false;
    private bool isSurrendering = false;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }
    }

    private void Start()
    {
        // Guard against duplicate instances running Start before Unity finishes Destroy
        if (Instance != null && Instance != this) return;

        // Register all players present in scene
        PlayerHealth[] players = FindObjectsByType<PlayerHealth>(FindObjectsInactive.Include);
        foreach (var p in players)
        {
            RegisterPlayerHealth(p);
        }

        if (donResultUI == null)
        {
            donResultUI = FindAnyObjectByType<DonResultUI>(FindObjectsInactive.Include);
        }

        onGlobalBalanceChanged?.Invoke();
        onMoneyChanged?.Invoke();

        // В оффлайн-запуске Mirror автоматически скрывает сценовые объекты с NetworkIdentity.
        // Включаем их обратно, чтобы предметы в лобби были видны сразу при запуске сцены!
        if (!Mirror.NetworkServer.active && !Mirror.NetworkClient.active)
        {
            WorldEquipment[] sceneEquipment = FindObjectsByType<WorldEquipment>(FindObjectsInactive.Include);
            foreach (var eq in sceneEquipment)
            {
                if (eq != null && !eq.gameObject.activeSelf && eq.GetComponent<Mirror.NetworkIdentity>() != null)
                {
                    eq.gameObject.SetActive(true);
                }
            }
        }

        if (isInLobby && lobbySpawnPoint != null)
        {
            StartCoroutine(TeleportPlayer(lobbySpawnPoint.position, lobbySpawnPoint.rotation));
        }
        else if (!isInLobby && levelGenerator != null && levelGenerator.activePreset != null)
        {
            // Для удобства тестов
            activeOperationPreset = levelGenerator.activePreset;
            if (EnemyManager.Instance != null) EnemyManager.Instance.ResetForNewHeist();
        if (HeistMinimap.Instance != null) HeistMinimap.Instance.ClearMinimap();
            levelGenerator.GenerateAsync(levelGenerator.activePreset, null);
        }
    }

    private float m_LastTimerSyncTime = 0f;

    private void Update()
    {
        if (isHeistActive && !isInLobby)
        {
            if (heistTimer > 0)
            {
                heistTimer -= Time.deltaTime;

                if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
                {
                    if (Time.time - m_LastTimerSyncTime >= 1.0f)
                    {
                        m_LastTimerSyncTime = Time.time;
                        WildBunch.Networking.World.NetworkWorldState.Instance.ServerSyncTimer(heistTimer);
                    }
                }
            }
            else
            {
                heistTimer = 0;
                currentZeroDelay += Time.deltaTime;
                
                if (currentZeroDelay >= zeroTimerDelay)
                {
                    currentZeroDelay = 0;
                    OnTimerReachZero();
                }
            }
        }
    }

    // ============================================
    // ЦИКЛ ОПЕРАЦИИ (КАМПАНИЯ 3 ДНЯ)
    // ============================================

    public void StartOperation(LevelPreset preset)
    {
        // ПРОВЕРКА ДЕНЕГ (Входной билет)
        if (globalBankBalance < preset.entryFee)
        {
            Debug.LogError($"[Economy] Недостаточно денег для перелета! Нужно: ${preset.entryFee}, у вас: ${globalBankBalance}");
            return;
        }

        globalBankBalance -= preset.entryFee;
        activeOperationPreset = preset;
        currentDay = 1;
        accumulatedOperationMoney = 0;
        
        // Масштабирование сложности
        operationTargetQuota = 3000 + (completedQuotas * 1500); 
        
        Debug.Log($"<color=cyan>[GameManager] Операция начата! Штат: {preset.levelName}. Платный вход: ${preset.entryFee}. Квота: {operationTargetQuota}</color>");
        
        int seed = Random.Range(100000, 9999999);
        Random.InitState(seed);
        isInLobby = false;
        SetupDossiers();

        onGlobalBalanceChanged?.Invoke();
        onMoneyChanged?.Invoke();

        if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
        {
            WildBunch.Networking.World.NetworkWorldState.Instance.RpcSyncOperationStarted(preset.levelName, currentDay, operationTargetQuota, seed);
        }

        if (motelSpawnPoint != null)
        {
            StartCoroutine(TeleportPlayer(motelSpawnPoint.position, motelSpawnPoint.rotation));
        }
    }

    public void EnsureBankDossiersBound(BankDossier interactingDossier = null)
    {
        bool needsRebind = bankDossiers == null || bankDossiers.Length == 0;
        if (!needsRebind)
        {
            for (int i = 0; i < bankDossiers.Length; i++)
            {
                if (bankDossiers[i] == null) { needsRebind = true; break; }
            }
        }
        if (!needsRebind && interactingDossier != null && System.Array.IndexOf(bankDossiers, interactingDossier) < 0)
        {
            needsRebind = true;
        }

        if (needsRebind)
        {
            BankDossier[] found = FindObjectsByType<BankDossier>();
            if (found != null && found.Length > 0)
            {
                System.Array.Sort(found, (a, b) =>
                {
                    int cmp = a.dossierNumber.CompareTo(b.dossierNumber);
                    return cmp != 0 ? cmp : string.CompareOrdinal(a.name, b.name);
                });
                bankDossiers = found;
                Debug.Log($"<color=cyan>[GameManager] Автопривязано физических досье на сцене: {bankDossiers.Length}</color>");
            }
        }
    }

    public void SetupDossiers()
    {
        EnsureBankDossiersBound();
        if (activeOperationPreset == null || bankDossiers == null || bankDossiers.Length == 0) return;

        // Определяем город по текущему дню
        int cityIndex = Mathf.Clamp(currentDay - 1, 0, activeOperationPreset.cities.Count - 1);
        CityConfig currentCity = activeOperationPreset.cities[cityIndex];

        for (int i = 0; i < bankDossiers.Length; i++)
        {
            var dossier = bankDossiers[i];
            if (dossier == null) continue;
            dossier.dossierNumber = i + 1;
            dossier.Setup(currentCity, difficultyDatabase, activeOperationPreset.bankNamesPool);
        }
        selectedDossier = null;
    }

    public void SelectDossier(BankDossier dossier)
    {
        if (dossier == null) return;
        EnsureBankDossiersBound(dossier);

        if (selectedDossier != null && selectedDossier != dossier)
        {
            selectedDossier.Deselect();
        }
        if (bankDossiers != null)
        {
            foreach (var d in bankDossiers)
            {
                if (d != null) d.Deselect();
            }
        }
        // Страховка: снимаем выбор со всех остальных BankDossier на сцене
        foreach (var d in FindObjectsByType<BankDossier>())
        {
            if (d != null && d != dossier) d.Deselect();
        }

        dossier.Select();
        selectedDossier = dossier;
        Debug.Log($"<color=cyan>[Truck] Выбран банк: {selectedDossier.bankName} (Сложность: {selectedDossier.difficultyLevel})</color>");
        onMoneyChanged?.Invoke();

        if (HeistUI.Instance != null)
        {
            HeistUI.Instance.ShowNotification($"Выбран банк: {selectedDossier.bankName} (Сложность: {selectedDossier.difficultyLevel})", new Color(1f, 0.85f, 0.2f, 1f));
        }

        if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null && bankDossiers != null)
        {
            int idx = System.Array.IndexOf(bankDossiers, dossier);
            if (idx >= 0)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.ServerSyncDossier(idx);
            }
        }
    }

    public void ProceedToHeist()
    {
        if (selectedDossier == null)
        {
            Debug.LogWarning("[Truck] Сначала выберите досье!");
            return;
        }

        // Применяем параметры из досье
        heistTimer = Mathf.Max(300, selectedDossier.timeLimit);
        
        // В сетевом режиме хост рассылает синхронизацию всем клиентам
        if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
        {
            int dossierIndex = 0;
            if (bankDossiers != null)
            {
                for (int i = 0; i < bankDossiers.Length; i++)
                {
                    if (bankDossiers[i] == selectedDossier)
                    {
                        dossierIndex = i;
                        break;
                    }
                }
            }
            int seed = Random.Range(100000, 9999999);
            WildBunch.Networking.World.NetworkWorldState.Instance.RpcStartHeistOperation(seed, dossierIndex, heistTimer);
            return;
        }

        // Запускаем генерацию и телепортацию (одиночный режим)
        if (activeOperationPreset != null)
        {
            StartCoroutine(HeistLoadingRoutine(activeOperationPreset));
        }
    }

    public void StartNextDay()
    {
        if (activeOperationPreset != null)
        {
            currentDay++;
            SetupDossiers(); // Готовим новые досье для нового дня
            
            if (motelSpawnPoint != null)
            {
                StartCoroutine(TeleportPlayer(motelSpawnPoint.position, motelSpawnPoint.rotation));
            }
        }
    }

    public IEnumerator HeistLoadingRoutine(LevelPreset preset)
    {
        if (heistUI != null) heistUI.ShowLoadingScreen();

        BagTool bag = GetHeldBag();
        if (bag != null)
        {
            bag.storedMoney = 0;
            bag.storedWeight = 0;
        }
        depositedMoney = 0;
        // heistTimer теперь устанавливается в ProceedToHeist() перед запуском этой рутины
        isHeistActive = false;
        reinforcementCount = 0;
        currentZeroDelay = 0f;
        if (EnemyManager.Instance != null) EnemyManager.Instance.ResetForNewHeist();
        if (HeistMinimap.Instance != null) HeistMinimap.Instance.ClearMinimap();
        ReviveAllPlayers();
        onMoneyChanged?.Invoke();

        if (heistUI != null) heistUI.UpdateUI();

        if (levelGenerator != null)
        {
            levelGenerator.ClearLevel();
            yield return new WaitForEndOfFrame();
            
            bool isGenerationDone = false;
            levelGenerator.GenerateAsync(preset, () => { isGenerationDone = true; });

            yield return new WaitUntil(() => isGenerationDone);
        }

        Vector3 targetPos = new Vector3(0, 1, 0);
        if (levelGenerator != null && levelGenerator.vanSpawnPoint != null)
        {
            targetPos = levelGenerator.vanSpawnPoint.position + Vector3.up * 1.5f;
        }
        
        yield return StartCoroutine(TeleportPlayer(targetPos, Quaternion.identity));

        RecalculateMapLoot();

        isInLobby = false;
        if (heistUI != null) heistUI.HideLoadingScreen();
    }

    [Header("Loot Scan Info")]
    public int totalMapLootValue;
    public int totalMapLootCount;

    public void RecalculateMapLoot()
    {
        LootItem[] items = FindObjectsByType<LootItem>(FindObjectsInactive.Exclude);
        totalMapLootValue = 0;
        totalMapLootCount = items != null ? items.Length : 0;

        foreach (var item in items)
        {
            if (item != null)
            {
                totalMapLootValue += item.value;
            }
        }

        Debug.Log($"<color=yellow>[LootScan] Всего предметов на локации: {totalMapLootCount} шт. На сумму: ${totalMapLootValue}</color>");

        if (heistUI != null)
        {
            heistUI.UpdateMapLootInfo(totalMapLootValue, totalMapLootCount);
        }
    }

    public void ExtractFromHeist()
    {
        if (isInLobby) return;
        StartCoroutine(ExtractionRoutine());
    }

    public void RegisterPlayerHealth(PlayerHealth playerHealth)
    {
        if (playerHealth != null && !activePlayers.Contains(playerHealth))
        {
            activePlayers.Add(playerHealth);
        }
    }

    public void UnregisterPlayerHealth(PlayerHealth playerHealth)
    {
        if (playerHealth != null && activePlayers.Contains(playerHealth))
        {
            activePlayers.Remove(playerHealth);
        }
    }

    public void NotifyPlayerDied(PlayerHealth deadPlayer)
    {
        if (isSurrendering || isProcessingPlayerWipe)
        {
            return;
        }

        if (deadPlayer != null && !activePlayers.Contains(deadPlayer))
        {
            activePlayers.Add(deadPlayer);
        }

        activePlayers.RemoveAll(player => player == null);
        if (activePlayers.Count == 0)
        {
            return;
        }

        foreach (var player in activePlayers)
        {
            if (player != null && !player.isDead)
            {
                return;
            }
        }

        if (isInLobby)
        {
            StartCoroutine(LobbyRespawnRoutine());
            return;
        }

        StartCoroutine(AllPlayersDeadRoutine());
    }

    private IEnumerator LobbyRespawnRoutine()
    {
        isProcessingPlayerWipe = true;
        if (heistUI != null) heistUI.ShowLoadingScreen();
        yield return new WaitForSecondsRealtime(0.5f);
        isInLobby = true;
        if (lobbySpawnPoint != null)
        {
            yield return StartCoroutine(TeleportPlayer(lobbySpawnPoint.position, lobbySpawnPoint.rotation));
        }
        ReviveAllPlayers();
        if (heistUI != null) heistUI.HideLoadingScreen();
        isProcessingPlayerWipe = false;
    }

    public void SurrenderToLobby()
    {
        StartCoroutine(SurrenderToLobbyRoutine());
    }

    private IEnumerator SurrenderToLobbyRoutine()
    {
        isSurrendering = true;
        Time.timeScale = 1f;

        // Player dies
        PlayerHealth health = FindAnyObjectByType<PlayerHealth>();
        if (health != null && !health.isDead)
        {
            health.Die();
        }

        yield return new WaitForSecondsRealtime(0.8f);

        if (heistUI != null) heistUI.ShowLoadingScreen();

        isHeistActive = false;
        isInLobby = true;
        isProcessingPlayerWipe = false;

        ApplyPlayerWipePenalty();
        accumulatedOperationMoney = 0;
        depositedMoney = 0;
        currentDay = 1;
        activeOperationPreset = null;
        selectedDossier = null;
        onMoneyChanged?.Invoke();

        if (PlayerInventory.Instance != null)
        {
            PlayerInventory.Instance.ClearInventory();
        }

        if (EnemyManager.Instance != null)
        {
            EnemyManager.Instance.ResetForNewHeist();
        }

        if (levelGenerator != null)
        {
            levelGenerator.ClearLevel();
            if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.RpcClearLevel();
            }
        }

        isInLobby = true;
        if (lobbySpawnPoint != null)
        {
            yield return StartCoroutine(TeleportPlayer(lobbySpawnPoint.position, lobbySpawnPoint.rotation));
        }

        ReviveAllPlayers();

        yield return new WaitForSecondsRealtime(0.2f);

        if (heistUI != null)
        {
            heistUI.HideLoadingScreen();
            heistUI.UpdateUI();
        }

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        isSurrendering = false;
    }

    private IEnumerator ExtractionRoutine()
    {
        if (heistUI != null) heistUI.ShowLoadingScreen();

        accumulatedOperationMoney += depositedMoney;
        depositedMoney = 0;
        onMoneyChanged?.Invoke();

        if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
        {
            WildBunch.Networking.World.NetworkWorldState.Instance.ServerSyncEconomy(currentDay, operationTargetQuota, accumulatedOperationMoney, depositedMoney, sessionMoney);
            WildBunch.Networking.World.NetworkWorldState.Instance.ServerRegenerateNewSeed();
            WildBunch.Networking.World.NetworkWorldState.Instance.RpcShowLoadingScreen(true);
        }

        Debug.Log($"<color=orange>[Economy] День {currentDay} завершен. Накоплено: ${accumulatedOperationMoney} / ${operationTargetQuota}</color>");

        if (EnemyManager.Instance != null) EnemyManager.Instance.ResetForNewHeist();
        if (HeistMinimap.Instance != null) HeistMinimap.Instance.ClearMinimap();

        // Спасение снаряжения, оставленного в зоне улицы / фургона
        RecoverStreetEquipmentToStorage();

        if (levelGenerator != null)
        {
            levelGenerator.ClearLevel();
            if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.RpcClearLevel();
            }
        }

        BagTool bag = GetHeldBag();
        if (bag != null)
        {
            bag.storedMoney = 0;
            bag.storedWeight = 0;
        }

        isHeistActive = false;
        ReviveAllPlayers();

        if (currentDay < 3)
        {
            // Переход на следующий день (отдых в мотеле/грузовике)
            currentDay++;
            SetupDossiers(); // Генерируем досье для нового дня/города

            if (motelSpawnPoint != null)
            {
                yield return StartCoroutine(TeleportPlayer(motelSpawnPoint.position, motelSpawnPoint.rotation));
            }
            isInLobby = false;
            if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.ServerSyncEconomy(currentDay, operationTargetQuota, accumulatedOperationMoney, depositedMoney, sessionMoney);
                WildBunch.Networking.World.NetworkWorldState.Instance.RpcShowLoadingScreen(false);
            }
            if (heistUI != null) heistUI.HideLoadingScreen();
        }
        else
        {
            // Переход к боссу (День 3 завершен — переносим оставшееся снаряжение вылазки в Общий склад банды)
            if (HeistLoadoutStorage.Instance != null)
            {
                HeistLoadoutStorage.Instance.ReturnAllToMainStorage();
            }

            // Переход к боссу
            if (bossRoomSpawnPoint != null)
            {
                yield return StartCoroutine(TeleportPlayer(bossRoomSpawnPoint.position, bossRoomSpawnPoint.rotation));
            }
            isInLobby = false;
            if (heistUI != null) heistUI.HideLoadingScreen();
        }
    }

    private IEnumerator AllPlayersDeadRoutine()
    {
        isProcessingPlayerWipe = true;

        if (heistUI != null) heistUI.ShowLoadingScreen();

        ApplyPlayerWipePenalty();
        accumulatedOperationMoney += depositedMoney;
        depositedMoney = 0;

        Debug.Log($"<color=red>[Heist] All players died. Day {currentDay} ended. Penalty: ${allPlayersDeadPenalty}. Total: ${accumulatedOperationMoney} / ${operationTargetQuota}</color>");

        if (EnemyManager.Instance != null) EnemyManager.Instance.ResetForNewHeist();
        if (HeistMinimap.Instance != null) HeistMinimap.Instance.ClearMinimap();

        // Спасение снаряжения, оставленного в зоне улицы / фургона
        RecoverStreetEquipmentToStorage();

        if (levelGenerator != null)
        {
            levelGenerator.ClearLevel();
            if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.RpcClearLevel();
            }
        }
        if (PlayerInventory.Instance != null)
        {
            // Если игрок умер на улице (возле фургона), его инвентарь спасается в Хранилище вылазки (машину)
            if (IsInStreetZone(PlayerInventory.Instance.transform.position))
            {
                if (PlayerInventory.Instance.slots != null)
                {
                    var hStorage = HeistLoadoutStorage.EnsureInstance();
                    foreach (var slot in PlayerInventory.Instance.slots)
                    {
                        if (slot != null && slot.itemData != null)
                        {
                            hStorage.AddItem(slot.itemData, 1);
                            Debug.Log($"<color=green>[HeistStorage] Игрок погиб на улице — снаряжение '{slot.itemData.itemName}' спасено в машину!</color>");
                        }
                    }
                }
            }
            PlayerInventory.Instance.ClearInventory();
            if (PlayerInventory.Instance.autoEquipDefaultLoadout)
            {
                PlayerInventory.Instance.EnsureDefaultLoadout();
            }
        }

        isHeistActive = false;

        yield return new WaitForSecondsRealtime(1.0f);

        if (currentDay < 3)
        {
            // Начинаем следующий день заезда!
            currentDay++;
            SetupDossiers();

            if (motelSpawnPoint != null)
            {
                yield return StartCoroutine(TeleportPlayer(motelSpawnPoint.position, motelSpawnPoint.rotation));
            }

            ReviveAllPlayers();
            isInLobby = false; // Игрок в мотеле планирует следующий день
        }
        else
        {
            // День 3 завершен — возвращаем всё уцелевшее снаряжение в Общий склад банды
            if (HeistLoadoutStorage.Instance != null)
            {
                HeistLoadoutStorage.Instance.ReturnAllToMainStorage();
            }

            if (bossRoomSpawnPoint != null)
            {
                yield return StartCoroutine(TeleportPlayer(bossRoomSpawnPoint.position, bossRoomSpawnPoint.rotation));
                ReviveAllPlayers();
                isInLobby = false;
            }
            else if (lobbySpawnPoint != null)
            {
                yield return StartCoroutine(TeleportPlayer(lobbySpawnPoint.position, lobbySpawnPoint.rotation));
                ReviveAllPlayers();
                isInLobby = true;
            }
            else
            {
                isInLobby = true;
            }
        }

        if (heistUI != null)
        {
            heistUI.HideLoadingScreen();
            heistUI.UpdateUI();
        }

        isProcessingPlayerWipe = false;
    }

    private void ApplyPlayerWipePenalty()
    {
        int penaltyLeft = allPlayersDeadPenalty;
        int depositedPenalty = Mathf.Min(depositedMoney, penaltyLeft);
        depositedMoney -= depositedPenalty;
        penaltyLeft -= depositedPenalty;

        if (penaltyLeft > 0)
        {
            accumulatedOperationMoney = Mathf.Max(0, accumulatedOperationMoney - penaltyLeft);
        }

        onMoneyChanged?.Invoke();
    }

    private void ReviveAllPlayers()
    {
        activePlayers.RemoveAll(player => player == null);
        foreach (var player in activePlayers)
        {
            player.Revive(true);
        }
    }

    // ============================================
    // СНАРЯЖЕНИЕ: СПАСЕНИЕ С УЛИЦЫ И ПОТЕРИ В БАНКЕ
    // ============================================

    public void RecoverStreetEquipmentToStorage()
    {
        HeistLoadoutStorage heistStorage = HeistLoadoutStorage.EnsureInstance();

        WorldEquipment[] allEquip = FindObjectsByType<WorldEquipment>(FindObjectsInactive.Exclude);
        if (allEquip == null || allEquip.Length == 0) return;

        foreach (var we in allEquip)
        {
            if (we == null || we.itemData == null) continue;
            if (we.GetComponentInParent<EquipmentBoard>() != null) continue;

            if (IsInStreetZone(we.transform.position))
            {
                heistStorage.AddItem(we.itemData, 1);
                Debug.Log($"<color=green>[HeistStorage] Предмет '{we.itemData.itemName}' спасён из зоны улицы в Хранилище вылазки (машину)!</color>");
            }
            else
            {
                Debug.Log($"<color=red>[HeistStorage] Предмет '{we.itemData.itemName}' оставлен в банке и потерян!</color>");
            }
        }
    }

    public bool IsInStreetZone(Vector3 position)
    {
        if (levelGenerator != null && levelGenerator.vanSpawnPoint != null)
        {
            float distToVan = Vector3.Distance(position, levelGenerator.vanSpawnPoint.position);
            if (distToVan <= 35f) return true;
        }

        foreach (var rt in RoomTracker.All)
        {
            if (rt != null && rt.isStartOrVan)
            {
                if (rt.worldBounds.Contains(position) || Vector3.Distance(position, rt.transform.position) <= 25f)
                {
                    return true;
                }
            }
        }

        if (HeistExtractionZone.ActiveTrunkZone != null)
        {
            if (Vector3.Distance(position, HeistExtractionZone.ActiveTrunkZone.transform.position) <= 20f)
            {
                return true;
            }
        }

        return false;
    }

    // ============================================
    // БОСС И ОПЛАТА
    // ============================================

    public void ProcessBossResult(bool isSuccess)
    {
        StartCoroutine(ProcessBossResultRoutine(isSuccess));
    }

    private IEnumerator ProcessBossResultRoutine(bool isSuccess)
    {
        if (HeistLoadoutStorage.Instance != null)
        {
            HeistLoadoutStorage.Instance.ReturnAllToMainStorage();
        }

        if (isSuccess)
        {
            int totalEarned = accumulatedOperationMoney;
            int profit = totalEarned - operationTargetQuota;
            int cleanMoney = 0;
            int sessionShare = 0;

            if (profit > 0)
            {
                cleanMoney = Mathf.FloorToInt(profit * 0.1f);
                sessionShare = profit - cleanMoney;

                globalBankBalance += cleanMoney;
                sessionMoney += sessionShare;
            }

            completedQuotas++;
            Debug.Log($"<color=green>[Don] Profit: ${profit}. Bank: ${cleanMoney}. Session: ${sessionShare}</color>");
            onGlobalBalanceChanged?.Invoke();

            // РАЗБЛОКИРОВКА НОВЫХ ШТАТОВ
            if (activeOperationPreset != null && activeOperationPreset.unlockPresets != null)
            {
                foreach (var nextPreset in activeOperationPreset.unlockPresets)
                {
                    if (!unlockedPresets.Contains(nextPreset))
                    {
                        unlockedPresets.Add(nextPreset);
                        Debug.Log($"<color=yellow>[Progression] Unlocked: {nextPreset.levelName}!</color>");
                    }
                }
            }
            
            // ПОКАЗЫВАЕМ ЭКРАН РЕЗУЛЬТАТОВ
            if (donResultUI != null)
            {
                int nextTargetQuota = 3000 + (completedQuotas * 1500);

                if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
                {
                    WildBunch.Networking.World.NetworkWorldState.Instance.RpcShowDonResults(totalEarned, operationTargetQuota, cleanMoney, sessionShare, nextTargetQuota, completedQuotas, true);
                }

                try { donResultUI.ShowResults(totalEarned, operationTargetQuota, cleanMoney, sessionShare, nextTargetQuota, completedQuotas, true); } catch (System.Exception ex) { Debug.LogError(ex); }
                while (donResultUI.isOpen)
                {
                    yield return null;
                }
                operationTargetQuota = nextTargetQuota;
                accumulatedOperationMoney = 0;
                currentDay = 1;
            }

            if (heistUI != null) heistUI.ShowLoadingScreen();
            if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.RpcShowLoadingScreen(true);
            }
        }
        else
        {
            int totalEarned = accumulatedOperationMoney;
            globalBankBalance = 0;
            sessionMoney = 0;
            completedQuotas = 0;
            operationTargetQuota = 3000;
            accumulatedOperationMoney = 0;
            currentDay = 1;
            onGlobalBalanceChanged?.Invoke();

            if (donResultUI != null)
            {
                if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
                {
                    WildBunch.Networking.World.NetworkWorldState.Instance.RpcShowDonResults(totalEarned, operationTargetQuota, 0, 0, 3000, 1, false);
                }

                try { donResultUI.ShowResults(totalEarned, operationTargetQuota, 0, 0, 3000, 1, false); } catch (System.Exception ex) { Debug.LogError(ex); }
                while (donResultUI.isOpen)
                {
                    yield return null;
                }
            }
        }

        // Возвращаемся в Лобби
        isInLobby = true;
        if (lobbySpawnPoint != null)
        {
            yield return StartCoroutine(TeleportPlayer(lobbySpawnPoint.position, lobbySpawnPoint.rotation));
        }

        if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
        {
            WildBunch.Networking.World.NetworkWorldState.Instance.ServerSyncEconomy(currentDay, operationTargetQuota, accumulatedOperationMoney, depositedMoney, sessionMoney);
            WildBunch.Networking.World.NetworkWorldState.Instance.RpcShowLoadingScreen(false);
        }

        if (heistUI != null) heistUI.HideLoadingScreen();
    }


    // ============================================
    // ИГРОВАЯ МЕХАНИКА ОГРАБЛЕНИЯ
    // ============================================

    public void StartHeist()
    {
        if (!isHeistActive && !isInLobby)
        {
            isHeistActive = true;
            Debug.Log("<color=red>[Alarm] Тишина закончилась! Таймер запущен.</color>");

            if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.ServerNotifyHeistStarted();
            }

            if (EnemyManager.Instance != null) EnemyManager.Instance.BeginHeist();
            onHeistStarted?.Invoke();
        }
    }

    private void OnTimerReachZero()
    {
        reinforcementCount++;
        Debug.Log($"<color=red>[Backup] Прибыло подкрепление полиции! (#{reinforcementCount})</color>");
        
        if (EnemyManager.Instance != null)
        {
            EnemyManager.Instance.TriggerPoliceAssaultWave(reinforcementCount);
        }

        if (heistUI != null)
        {
            string msg = reinforcementCount == 1 
                ? "⚠ ТРЕВОГА! В ЗДАНИЕ ВОШЛА ПОЛИЦИЯ! УХОДИТЕ К ФУРГОНУ!" 
                : $"⚠ ШТУРМ: ВОЛНА ПОДКРЕПЛЕНИЯ #{reinforcementCount}!";
            heistUI.ShowNotification(msg, new Color(1f, 0.25f, 0.25f, 1f));
        }

        // Таймер следующей волны подкреплений (45 секунд между волнами)
        heistTimer = 30f;
    }

    public void DepositBag()
    {
        BagTool bag = GetHeldBag();
        if (bag == null || bag.storedMoney <= 0) return;

        int added = bag.storedMoney;
        depositedMoney += added;
        bag.storedMoney = 0;
        bag.storedWeight = 0;
        
        if (audioSource != null && depositSound != null)
        {
            audioSource.PlayOneShot(depositSound);
        }

        onMoneyChanged?.Invoke();

        if (HeistUI.Instance != null && added > 0)
        {
            HeistUI.Instance.ShowNotification($"+${added}", new Color(0.35f, 0.95f, 0.45f, 1f));
        }
    }

    public void ReturnToMainMenu()
    {
        Time.timeScale = 1f;

        // Reset session money & operation run
        sessionMoney = 0;
        depositedMoney = 0;
        accumulatedOperationMoney = 0;
        currentDay = 1;
        activeOperationPreset = null;
        selectedDossier = null;
        isHeistActive = false;
        isInLobby = true;
        isProcessingPlayerWipe = false;

        // Cleanly reload the scene to reset all game state, entities, and rooms
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    public IEnumerator TeleportPlayer(Vector3 pos, Quaternion rot)
    {
        if (Instance != null && Instance != this) yield break;

        // Если в сетевой сессии есть список игроков — телепортируем всю команду с небольшим смещением
        if (activePlayers != null && activePlayers.Count > 0)
        {
            activePlayers.RemoveAll(p => p == null);
            for (int i = 0; i < activePlayers.Count; i++)
            {
                var player = activePlayers[i];
                if (player == null) continue;

                var cc = player.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;

                Vector3 offset = new Vector3((i % 2 == 0 ? 1f : -1f) * (i * 0.75f), 0, (i > 1 ? -0.8f : 0f));
                player.transform.position = pos + offset;
                player.transform.rotation = rot;

                var pm = player.GetComponent<PlayerMovement>();
                if (pm != null) pm.ResetVelocity();

                if (cc != null) cc.enabled = true;
            }

            // В сетевом режиме хост рассылает команду телепортации локальных контроллеров клиентам
            if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.RpcTeleportTeam(pos, rot);
            }

            yield return new WaitForEndOfFrame();
            yield break;
        }

        // Одиночный режим: fallback
        if (playerTransform == null && playerController != null)
        {
            playerTransform = playerController.transform;
        }

        if (playerController == null && playerTransform != null)
        {
            playerController = playerTransform.GetComponent<CharacterController>();
        }

        if (playerController == null)
        {
            playerController = FindAnyObjectByType<CharacterController>();
            if (playerController != null && playerTransform == null)
            {
                playerTransform = playerController.transform;
            }
        }

        if (playerController != null)
        {
            playerController.enabled = false;
        }

        if (playerTransform != null)
        {
            playerTransform.position = pos;
            playerTransform.rotation = rot;
        }

        yield return new WaitForEndOfFrame();

        if (playerController != null)
        {
            playerController.enabled = true;
        }
        else
        {
            CharacterController cc = FindAnyObjectByType<CharacterController>();
            if (cc != null)
            {
                cc.enabled = true;
                playerController = cc;
                playerTransform = cc.transform;
            }
        }

        PlayerMovement pmSingle = FindAnyObjectByType<PlayerMovement>();
        if (pmSingle != null)
        {
            pmSingle.ResetVelocity();
        }
    }
}
