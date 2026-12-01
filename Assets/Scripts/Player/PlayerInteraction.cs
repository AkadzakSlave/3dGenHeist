using UnityEngine;
using UnityEngine.InputSystem;

public enum ItemHoldingMode
{
    BodyBound,   // Режим 1: Предмет привязан к туловищу игрока
    CameraBound  // Режим 2: Предмет перемещается в пространстве вместе с камерой (Как в CS)
}

public class PlayerInteraction : MonoBehaviour
{
    public static PlayerInteraction Instance { get; private set; }
    private VaultDoor activeHoldingVault = null;
    [Header("Settings")]
    public Transform playerCamera;
    public Transform playerBody;
    public float interactDistance = 5.5f;
    public float sphereRadius = 0.22f; // Объемный луч для легкого подбора предметов
    public LayerMask interactLayer = ~0;

    [Header("Highlighter")]
    public InteractableHighlighter highlighter;

    [Header("Item Holding & Motion Settings")]
    public ItemHoldingMode holdingMode = ItemHoldingMode.CameraBound;
    public Transform itemHolderRoot; // Контейнер предметов в руках (ItemsInHand)
    public PlayerMovement playerMovement;

    [Header("Viewmodel Offset (Точная подстройка в инспекторе)")]
    [Tooltip("Дополнительное смещение предметов от 1-го лица (X: влево/вправо, Y: выше/ниже, Z: вперед/назад)")]
    public Vector3 viewmodelOffset = Vector3.zero;

    [Header("Mouse Sway (CS-Style)")]
    public bool enableCSStyleSway = true; // Плавный покачивающийся свей в стиле CS
    public float swayAmount = 0.025f;
    public float maxSwayClamp = 0.05f;

    [Header("Movement Bobbing (Покачивание при шагах)")]
    public bool enableBobbing = true;
    public float walkBobFrequency = 5.5f;
    public float walkBobAmountX = 0.035f;
    public float walkBobAmountY = 0.022f;
    public float sprintBobFrequency = 7.5f;
    public float sprintBobAmountX = 0.055f;
    public float sprintBobAmountY = 0.035f;
    public float stepRollAngle = 2.0f;
    public float idleBreathFrequency = 2.0f;
    public float idleBreathAmount = 0.003f;
    public float motionSmoothing = 12f;

    [Header("Obstacle Soft Pullback (Отвод у стен/столов)")]
    public bool enableSoftPullback = true;
    public float wallCheckDistance = 0.6f;
    public float maxPullbackAmount = 0.15f;
    public LayerMask obstacleMask = ~0;
    public float pullbackSmoothing = 8f;

    [Header("Input")]
    public InputReader inputReader;
    public string interactKey = "E"; // Будет использоваться в логах или UI

    private Collider lastHitCollider;
    private IInteractable cachedInteractable;
    private float bobTimer = 0f;
    private float currentPullback = 0f;

    // Кэш исходных локальных координат предметов (чтобы ничего не смещалось вверх/вбок)
    private readonly System.Collections.Generic.Dictionary<Transform, Vector3> baseItemPositions = new System.Collections.Generic.Dictionary<Transform, Vector3>();
    private readonly System.Collections.Generic.Dictionary<Transform, Quaternion> baseItemRotations = new System.Collections.Generic.Dictionary<Transform, Quaternion>();
    private Transform lastActiveItemTransform = null;

    public bool IsLocalPlayer()
    {
        if (!Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            return true;
        }
        var netIdentity = GetComponent<Mirror.NetworkIdentity>();
        if (netIdentity != null)
        {
            return netIdentity.isLocalPlayer;
        }
        return true;
    }

    private bool isInputBound = false;

    public void BindInput()
    {
        if (isInputBound) return;
        if (inputReader != null)
        {
            inputReader.InteractEvent += TryInteract;
            isInputBound = true;
        }
    }

    public void UnbindInput()
    {
        if (!isInputBound) return;
        if (inputReader != null)
        {
            inputReader.InteractEvent -= TryInteract;
            isInputBound = false;
        }
    }

    public void InitializeLocalPlayer()
    {
        Instance = this;
        if (playerCamera == null)
        {
            Camera ownCam = GetComponentInChildren<Camera>(true);
            playerCamera = ownCam != null ? ownCam.transform : (Camera.main != null ? Camera.main.transform : null);
        }

        if (playerMovement == null)
        {
            playerMovement = GetComponentInParent<PlayerMovement>();
        }

        ApplyHoldingMode();

        UnbindInput();
        BindInput();

        PlayerBodyVisibility bodyVis = GetComponent<PlayerBodyVisibility>();
        if (bodyVis != null)
        {
            bodyVis.itemsInHandRoot = itemHolderRoot;
            bodyVis.CacheAndApply();
            bodyVis.SetLocalPlayer(true);
        }

        Debug.Log("[PlayerInteraction] Local player interaction successfully initialized and bound.");
    }

    private void Awake()
    {
        if (IsLocalPlayer())
        {
            Instance = this;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        UnbindInput();
    }

    private void Start()
    {
        // Удалённые игроки в мультиплеере НИКОГДА не должны трогать Camera.main или перепривязывать оружие!
        if (!IsLocalPlayer())
        {
            return;
        }

        if (playerCamera == null)
        {
            Camera ownCam = GetComponentInChildren<Camera>(true);
            playerCamera = ownCam != null ? ownCam.transform : (Camera.main != null ? Camera.main.transform : null);
        }

        if (playerMovement == null)
        {
            playerMovement = GetComponentInParent<PlayerMovement>();
        }

        ApplyHoldingMode();

        if (highlighter == null)
        {
            highlighter = GetComponent<InteractableHighlighter>();
            if (highlighter == null)
            {
                highlighter = gameObject.AddComponent<InteractableHighlighter>();
            }
        }

        // Автоматически настраиваем видимость тела (локальный игрок не видит своё тело, но отбрасывает тень)
        PlayerBodyVisibility bodyVis = GetComponent<PlayerBodyVisibility>();
        if (bodyVis == null)
        {
            bodyVis = gameObject.AddComponent<PlayerBodyVisibility>();
        }
        bodyVis.itemsInHandRoot = itemHolderRoot;
        bodyVis.CacheAndApply();
    }

    private void OnEnable()
    {
        if (IsLocalPlayer())
        {
            BindInput();
        }
    }

    private void OnDisable()
    {
        UnbindInput();

        if (highlighter != null)
        {
            highlighter.ClearHighlight();
        }

        if (GameManager.Instance != null && GameManager.Instance.heistUI != null)
        {
            GameManager.Instance.heistUI.SetInteractionText("");
            GameManager.Instance.heistUI.SetReticleFocus(false);
        }
    }

    void Update()
    {
        if ((StoreUI.Instance != null && StoreUI.Instance.IsStoreOpen) ||
            (DonResultUI.Instance != null && DonResultUI.Instance.isOpen))
        {
            if (highlighter != null) highlighter.ClearHighlight();
            if (GameManager.Instance != null && GameManager.Instance.heistUI != null)
            {
                GameManager.Instance.heistUI.SetInteractionText("");
                GameManager.Instance.heistUI.SetReticleFocus(false);
            }
            return;
        }

        UpdateInteractionUI();
        HandleHoldInteraction();

        // Переключение режимов по горячей клавише V для удобства теста
        if (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.vKey.wasPressedThisFrame)
        {
            ToggleHoldingMode();
        }
    }

    private void HandleHoldInteraction()
    {
        bool isEKeyPressed = (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.eKey.isPressed) ||
                             (inputReader != null && inputReader.IsInteractPressed);

        // 1. Если игрок удерживает [E] на сейфе — продолжаем взлом без срывов от микродвижений взгляда
        if (activeHoldingVault != null)
        {
            if (!isEKeyPressed || Vector3.Distance(transform.position, activeHoldingVault.transform.position) > 5.0f || !activeHoldingVault.isLocked || activeHoldingVault.isOpen)
            {
                activeHoldingVault.CancelHoldInteraction();
                activeHoldingVault = null;
            }
            else
            {
                activeHoldingVault.ProcessHoldInteraction(Time.deltaTime, true, transform.position);
                return;
            }
        }

        // 2. Старт удержания, если смотрим на закрытый сейф
        if (cachedInteractable is VaultDoor vaultDoor)
        {
            if (isEKeyPressed && vaultDoor.isLocked && !vaultDoor.isOpen)
            {
                activeHoldingVault = vaultDoor;
            }
            vaultDoor.ProcessHoldInteraction(Time.deltaTime, isEKeyPressed, transform.position);
        }
        else if (cachedInteractable is HeistExtractionZone extractionZone)
        {
            extractionZone.ProcessHoldInteraction(Time.deltaTime, isEKeyPressed);
        }
        else if (cachedInteractable is PlayerHealth deadTeammate)
        {
            deadTeammate.ProcessHoldRevive(Time.deltaTime, isEKeyPressed, transform.position);
        }
    }

    private void LateUpdate()
    {
        UpdateViewmodelMotion();
    }

    public void ToggleHoldingMode()
    {
        holdingMode = holdingMode == ItemHoldingMode.BodyBound ? ItemHoldingMode.CameraBound : ItemHoldingMode.BodyBound;
        ApplyHoldingMode();
        Debug.Log($"<color=cyan>[PlayerInteraction] Режим удержания предметов изменен на: {holdingMode}</color>");
    }

    public void SetHoldingMode(ItemHoldingMode mode)
    {
        holdingMode = mode;
        ApplyHoldingMode();
        Debug.Log($"<color=cyan>[PlayerInteraction] Режим удержания предметов установлен: {holdingMode}</color>");
    }

    public void ApplyHoldingMode()
    {
        // Защита: удалённый игрок не имеет права перепривязывать предметы локального игрока!
        if (!IsLocalPlayer()) return;

        Transform targetParent = null;

        if (holdingMode == ItemHoldingMode.CameraBound)
        {
            targetParent = playerCamera;
        }
        else
        {
            targetParent = playerBody != null ? playerBody : transform;
        }

        if (itemHolderRoot != null && targetParent != null)
        {
            itemHolderRoot.SetParent(targetParent, true);
        }

        // Переключаем родительский объект ТОЛЬКО для собственного инвентаря этого игрока
        PlayerInventory ownInventory = GetComponent<PlayerInventory>();
        if (ownInventory != null && ownInventory.allPossibleItems != null)
        {
            foreach (var item in ownInventory.allPossibleItems)
            {
                if (item == null) continue;
                if (targetParent != null && item.transform.parent != targetParent)
                {
                    item.transform.SetParent(targetParent, true);
                }

                // Кэшируем исходную позицию и поворот под камерой
                baseItemPositions[item.transform] = item.transform.localPosition;
                baseItemRotations[item.transform] = item.transform.localRotation;
            }
        }
    }

    private void UpdateViewmodelMotion()
    {
        if (holdingMode != ItemHoldingMode.CameraBound) return;

        EquipableItem activeItem = PlayerInventory.Instance != null ? PlayerInventory.Instance.GetActiveItem() : null;
        Transform activeT = activeItem != null ? activeItem.transform : null;

        // Если сменился предмет — восстанавливаем позицию предыдущего
        if (lastActiveItemTransform != null && lastActiveItemTransform != activeT)
        {
            if (baseItemPositions.TryGetValue(lastActiveItemTransform, out Vector3 prevBasePos))
            {
                lastActiveItemTransform.localPosition = prevBasePos;
            }
            if (baseItemRotations.TryGetValue(lastActiveItemTransform, out Quaternion prevBaseRot))
            {
                lastActiveItemTransform.localRotation = prevBaseRot;
            }
        }
        lastActiveItemTransform = activeT;

        if (activeT == null) return;

        if (!baseItemPositions.ContainsKey(activeT))
        {
            baseItemPositions[activeT] = activeT.localPosition;
            baseItemRotations[activeT] = activeT.localRotation;
        }

        Vector3 basePos = baseItemPositions[activeT];
        Quaternion baseRot = baseItemRotations[activeT];

        // 1. Мышиный свей (Sway)
        Vector3 swayOffset = Vector3.zero;
        if (enableCSStyleSway && inputReader != null)
        {
            Vector2 lookDelta = inputReader.LookInput;
            float moveX = Mathf.Clamp(-lookDelta.x * swayAmount, -maxSwayClamp, maxSwayClamp);
            float moveY = Mathf.Clamp(-lookDelta.y * swayAmount, -maxSwayClamp, maxSwayClamp);
            swayOffset = new Vector3(moveX, moveY, 0f);
        }

        // 2. Покачивание при шагах (Bobbing)
        Vector3 bobOffset = Vector3.zero;
        float rollAngle = 0f;
        if (enableBobbing)
        {
            bool isMoving = playerMovement != null && playerMovement.IsMoving && playerMovement.IsGrounded;
            if (isMoving)
            {
                bool isSprinting = playerMovement.IsSprinting;
                float freq = isSprinting ? sprintBobFrequency : walkBobFrequency;
                float ampX = isSprinting ? sprintBobAmountX : walkBobAmountX;
                float ampY = isSprinting ? sprintBobAmountY : walkBobAmountY;

                bobTimer += Time.deltaTime * freq;
                float x = Mathf.Sin(bobTimer) * ampX;
                float y = (Mathf.Cos(bobTimer * 2f) * 0.5f + 0.5f) * ampY;
                bobOffset = new Vector3(x, -y, 0f);
                rollAngle = Mathf.Sin(bobTimer) * (isSprinting ? stepRollAngle * 1.5f : stepRollAngle);
            }
            else
            {
                // Плавное дыхание в покое (Idle breath)
                bobTimer += Time.deltaTime * idleBreathFrequency;
                float x = Mathf.Sin(bobTimer * 0.5f) * idleBreathAmount;
                float y = Mathf.Sin(bobTimer) * idleBreathAmount;
                bobOffset = new Vector3(x, y, 0f);
            }
        }

        // 3. Мягкий отвод предмета при приближении к стене/столу (Soft Pullback)
        Vector3 pullbackOffset = Vector3.zero;
        if (enableSoftPullback && playerCamera != null)
        {
            if (Physics.Raycast(playerCamera.position, playerCamera.forward, out RaycastHit hit, wallCheckDistance, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                if (!hit.collider.transform.IsChildOf(transform))
                {
                    float factor = Mathf.Clamp01(1f - (hit.distance / wallCheckDistance));
                    currentPullback = Mathf.Lerp(currentPullback, factor * maxPullbackAmount, Time.deltaTime * pullbackSmoothing);
                }
                else
                {
                    currentPullback = Mathf.Lerp(currentPullback, 0f, Time.deltaTime * pullbackSmoothing);
                }
            }
            else
            {
                currentPullback = Mathf.Lerp(currentPullback, 0f, Time.deltaTime * pullbackSmoothing);
            }

            pullbackOffset = new Vector3(0f, -currentPullback * 0.35f, -currentPullback);
        }

        Vector3 targetPos = basePos + viewmodelOffset + swayOffset + bobOffset + pullbackOffset;
        Quaternion targetRot = baseRot * Quaternion.Euler(0f, 0f, rollAngle);

        activeT.localPosition = Vector3.Lerp(activeT.localPosition, targetPos, Time.deltaTime * motionSmoothing);
        activeT.localRotation = Quaternion.Slerp(activeT.localRotation, targetRot, Time.deltaTime * motionSmoothing);
    }

    private void UpdateInteractionUI()
    {
        if (playerCamera == null) return;
        if (GameManager.Instance == null || GameManager.Instance.heistUI == null) return;

        if (activeHoldingVault != null)
        {
            cachedInteractable = activeHoldingVault;
        }
        else
        {
            cachedInteractable = FindBestInteractable(out lastHitCollider);
            if (cachedInteractable == null && HeistExtractionZone.ActiveTrunkZone != null)
            {
                cachedInteractable = HeistExtractionZone.ActiveTrunkZone;
            }
        }

        string prompt = "";
        if ((StoreUI.Instance != null && StoreUI.Instance.IsStoreOpen) ||
            (DonResultUI.Instance != null && DonResultUI.Instance.isOpen))
        {
            return;
        }

        if (cachedInteractable != null)
        {
            string raw = cachedInteractable.GetInteractText();
            if (!string.IsNullOrEmpty(raw))
            {
                if (raw.StartsWith($"[{interactKey}]") || raw.StartsWith("[E]") || raw.Contains($"[{interactKey}]") || raw.Contains("[E]") || raw.StartsWith("<color=") || raw.StartsWith("Удерживайте"))
                {
                    prompt = raw;
                }
                else
                {
                    prompt = $"[{interactKey}] {raw}";
                }
            }
        }

        GameManager.Instance.heistUI.SetInteractionText(prompt);

        // Highlight focused interactable (Variant B - subtle outline)
        if (highlighter != null)
        {
            if (cachedInteractable != null && cachedInteractable is Component comp)
            {
                highlighter.SetHighlight(comp.gameObject);
            }
            else
            {
                highlighter.ClearHighlight();
            }
        }
    }

    private IInteractable FindBestInteractable(out Collider bestCollider)
    {
        bestCollider = null;
        if (playerCamera == null) return null;

        Vector3 origin = playerCamera.position;
        Vector3 forward = playerCamera.forward;

        // 1. Прямой точный луч имеет наивысший приоритет
        RaycastHit[] hits = Physics.RaycastAll(origin, forward, interactDistance, interactLayer, QueryTriggerInteraction.Collide);
        if (hits != null && hits.Length > 0)
        {
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var hit in hits)
            {
                if (hit.collider == null || hit.collider.transform.IsChildOf(transform)) continue;
                IInteractable direct = GetInteractableFromCollider(hit.collider);
                if (direct != null && IsInteractableAvailable(direct))
                {
                    bestCollider = hit.collider;
                    return direct;
                }
                if (!hit.collider.isTrigger)
                {
                    break;
                }
            }
        }

        // 2. Узкий SphereCast вокруг луча прицела (радиус 10 см) для тонких предметов (стволы, рукоятки)
        RaycastHit[] sphereHits = Physics.SphereCastAll(origin, 0.10f, forward, interactDistance, interactLayer, QueryTriggerInteraction.Collide);
        if (sphereHits != null && sphereHits.Length > 0)
        {
            System.Array.Sort(sphereHits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var hit in sphereHits)
            {
                if (hit.collider == null || hit.collider.transform.IsChildOf(transform)) continue;
                IInteractable direct = GetInteractableFromCollider(hit.collider);
                if (direct != null && IsInteractableAvailable(direct))
                {
                    bestCollider = hit.collider;
                    return direct;
                }
                if (!hit.collider.isTrigger)
                {
                    break;
                }
            }
        }

        // 3. Узкий конусный поиск только если луч не попал никуда (макс угол ~18 градусов)
        float maxSearchDist = Mathf.Min(interactDistance, 3.2f);
        Collider[] overlapCols = Physics.OverlapSphere(origin, maxSearchDist, interactLayer, QueryTriggerInteraction.Collide);
        if (overlapCols == null || overlapCols.Length == 0) return null;

        var evaluated = new System.Collections.Generic.HashSet<IInteractable>();
        IInteractable bestCandidate = null;
        float bestScore = -1f;
        Collider bestCol = null;

        foreach (var col in overlapCols)
        {
            if (col == null) continue;
            if (col.transform.IsChildOf(transform)) continue;

            IInteractable candidate = GetInteractableFromCollider(col);
            if (candidate == null || !IsInteractableAvailable(candidate)) continue;
            if (evaluated.Contains(candidate)) continue;
            evaluated.Add(candidate);

            Vector3 targetPoint = col.bounds.center;
            Vector3 toTarget = targetPoint - origin;
            float dist = toTarget.magnitude;
            if (dist > maxSearchDist || dist < 0.001f) continue;

            Vector3 dir = toTarget / dist;
            float dot = Vector3.Dot(forward, dir);

            // Строгий конус: предмет должен быть почти точно по центру (~18 градусов)
            if (dot < 0.95f) continue;

            // Проверка прямой видимости (включая триггеры сейфов — чтобы сейф никогда не подсвечивался сквозь стену!)
            if (Physics.Raycast(origin, dir, out RaycastHit losHit, dist, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                if (losHit.collider != col && !losHit.collider.transform.IsChildOf(((Component)candidate).transform))
                {
                    continue;
                }
            }

            // Экстремальный приоритет центру прицела (dot^18) исключает выбор соседних предметов
            float angleScore = Mathf.Pow(Mathf.Clamp01(dot), 18f);
            float distScore = 1f / Mathf.Max(0.5f, dist);
            float score = angleScore * distScore;

            if (score > bestScore)
            {
                bestScore = score;
                bestCandidate = candidate;
                bestCol = col;
            }
        }

        bestCollider = bestCol;
        return bestCandidate;
    }

    private IInteractable GetInteractableFromCollider(Collider col)
    {
        if (col == null) return null;
        IInteractable interactable = col.GetComponentInParent<IInteractable>();
        if (interactable == null) interactable = col.GetComponentInChildren<IInteractable>();
        if (interactable == null)
        {
            Transform cur = col.transform;
            for (int lvl = 0; lvl < 4 && cur != null; lvl++)
            {
                interactable = cur.GetComponentInChildren<VaultDoor>();
                if (interactable != null) break;
                cur = cur.parent;
            }
        }
        return interactable;
    }

    private bool IsInteractableAvailable(IInteractable interactable)
    {
        if (interactable is WorldEquipment we && !we.CanPickup)
        {
            return false;
        }
        return true;
    }

    private void TryInteract()
    {
        if ((StoreUI.Instance != null && StoreUI.Instance.IsStoreOpen) ||
            (DonResultUI.Instance != null && DonResultUI.Instance.isOpen))
        {
            return;
        }

        if (cachedInteractable != null)
        {
            cachedInteractable.Interact();
        }
    }
}