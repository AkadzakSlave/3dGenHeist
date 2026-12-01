using UnityEngine;

public class HeistExtractionZone : MonoBehaviour, IInteractable
{
    [Header("Settings")]
    public string zoneName = "Truck Cargo Area";
    public Color debugColor = Color.green;

    [Header("Hold Unload Settings")]
    [Tooltip("Длительность удержания кнопки E для разгрузки сумки в фургон (в секундах)")]
    public float holdDuration = 2.5f;
    private float currentHoldTimer = 0f;
    private bool isPlayerInside = false;
    public bool IsPlayerInside => isPlayerInside;

    public static HeistExtractionZone ActiveTrunkZone { get; private set; }

    [Header("3D World Display")]
    [Tooltip("3D надпись на багажнике фургона с суммой загруженного лута")]
    public TextMesh cargo3DText;
    public Vector3 textOffset = new Vector3(0f, 1.2f, -0.6f);
    [Tooltip("Максимальная дистанция видимости текста фургона")]
    public float maxVisibleDistance = 9f;

    [Header("Audio (FMOD)")]
    public FMODUnity.EventReference ambienceEvent;
    private FMOD.Studio.EventInstance ambienceInstance;

    private void Start()
    {
        Ensure3DText();
        UpdateCargoDisplay();

        // Фоновый уличный эмбиент возле фургона (на улице)
        try
        {
            if (!ambienceEvent.IsNull)
            {
                ambienceInstance = FMODUnity.RuntimeManager.CreateInstance(ambienceEvent);
            }
            else
            {
                ambienceInstance = FMODUnity.RuntimeManager.CreateInstance("event:/Environment/Ambience_Street");
            }
            Camera cam = Camera.main;
            Vector3 listenerPos = cam != null ? cam.transform.position : transform.position;
            ambienceInstance.set3DAttributes(FMODUnity.RuntimeUtils.To3DAttributes(listenerPos));
            ambienceInstance.setVolume(0.25f);
            ambienceInstance.start();
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[ExtractionZone] Ambience start warning: {ex.Message}");
        }

        if (GameManager.Instance != null && GameManager.Instance.onMoneyChanged != null)
        {
            GameManager.Instance.onMoneyChanged.AddListener(UpdateCargoDisplay);
        }
    }

    private void OnDisable()
    {
        if (ActiveTrunkZone == this)
        {
            ActiveTrunkZone = null;
        }
    }

    private void OnDestroy()
    {
        if (ActiveTrunkZone == this)
        {
            ActiveTrunkZone = null;
        }

        if (ambienceInstance.isValid())
        {
            ambienceInstance.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
            ambienceInstance.release();
        }

        if (GameManager.Instance != null && GameManager.Instance.onMoneyChanged != null)
        {
            GameManager.Instance.onMoneyChanged.RemoveListener(UpdateCargoDisplay);
        }
    }

    private void Update()
    {
        // Проверяем удержание кнопки E, когда игрок рядом с багажником
        HandleHoldInteraction();
        UpdateCargoTextVisibility();

        if (ambienceInstance.isValid())
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                // Привязываем позицию к камере: окружает в обоих ушах одинаково при любом повороте
                ambienceInstance.set3DAttributes(FMODUnity.RuntimeUtils.To3DAttributes(cam.transform.position));

                // Плавное затухание по мере удаления от фургона вглубь здания (тихий атмосферный фон)
                float maxStreetVolume = 0.25f;
                float dist = Vector3.Distance(cam.transform.position, transform.position);
                float volume = maxStreetVolume;
                if (dist > 10f)
                {
                    volume = Mathf.Clamp01(1f - ((dist - 10f) / 16f)) * maxStreetVolume; // затухает от 10м до 26м
                }
                ambienceInstance.setVolume(volume);
            }
        }
    }

    private void HandleHoldInteraction()
    {
        // Если игрок внутри триггера багажника
        if (!isPlayerInside) return;

        bool isEKeyPressed = false;
        var inputReader = FindAnyObjectByType<InputReader>();
        if (inputReader != null && inputReader.IsInteractPressed)
        {
            isEKeyPressed = true;
        }
        else if (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.eKey.isPressed)
        {
            isEKeyPressed = true;
        }

        ProcessHoldInteraction(Time.deltaTime, isEKeyPressed);
    }

    public void ProcessHoldInteraction(float deltaTime, bool isHoldingE)
    {
        if (GameManager.Instance == null) return;

        BagTool heldBag = GameManager.Instance.GetHeldBag();
        bool hasBag = heldBag != null;
        bool hasMoney = hasBag && heldBag.storedMoney > 0;

        if (isHoldingE)
        {
            if (!hasBag)
            {
                CancelHoldInteraction();
                return;
            }

            if (!hasMoney)
            {
                CancelHoldInteraction();
                return;
            }

            currentHoldTimer += deltaTime;
            float progress = Mathf.Clamp01(currentHoldTimer / holdDuration);

            if (HeistUI.Instance != null)
            {
                HeistUI.Instance.SetInteractionProgress(progress, $"Выгрузка лута (${heldBag.storedMoney})");
            }

            if (currentHoldTimer >= holdDuration)
            {
                currentHoldTimer = 0f;
                UnloadHeldBag(heldBag);
                if (HeistUI.Instance != null)
                {
                    HeistUI.Instance.HideInteractionProgress();
                }
            }
        }
        else
        {
            CancelHoldInteraction();
        }
    }

    public void CancelHoldInteraction()
    {
        if (currentHoldTimer > 0f)
        {
            currentHoldTimer = 0f;
            if (HeistUI.Instance != null)
            {
                HeistUI.Instance.HideInteractionProgress();
            }
        }
    }

    public void Interact()
    {
        // Одиночное нажатие [E] не спамит длинными подсказками в плашки уведомлений
    }

    public string GetInteractText()
    {
        if (GameManager.Instance == null) return "Багажник машины";

        BagTool heldBag = GameManager.Instance.GetHeldBag();
        if (heldBag == null)
        {
            return "Багажник машины (<color=#FF8888>Возьмите сумку в руки [1]</color>)";
        }
        if (heldBag.storedMoney <= 0)
        {
            return "Багажник машины (<color=#CCCCCC>Сумка пуста</color>)";
        }

        return "Удерживайте [E] чтобы опустошить сумку";
    }

    private void UnloadHeldBag(BagTool bag)
    {
        if (bag == null || bag.storedMoney <= 0) return;

        int moneyExtracted = bag.storedMoney;
        bag.storedMoney = 0;
        bag.storedWeight = 0;

        if (Mirror.NetworkClient.active || Mirror.NetworkServer.active)
        {
            if (WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.CmdDepositBagMoney(moneyExtracted);
            }
            GameManager.Instance.onMoneyChanged?.Invoke();
            Debug.Log($"<color=green>[Van] Отправлен запрос на разгрузку сумки: +${moneyExtracted}</color>");
            return;
        }

        GameManager.Instance.depositedMoney += moneyExtracted;
        GameManager.Instance.onMoneyChanged?.Invoke();

        if (GameManager.Instance.audioSource != null && GameManager.Instance.depositSound != null)
        {
            GameManager.Instance.audioSource.PlayOneShot(GameManager.Instance.depositSound);
        }

        if (HeistUI.Instance != null)
        {
            HeistUI.Instance.ShowNotification($"+${moneyExtracted}", new Color(0.2f, 1f, 0.4f, 1f));
        }

        UpdateCargoDisplay();
        Debug.Log($"<color=green>[Van] Сумка успешно разгружена! Загружено: +${moneyExtracted}</color>");
    }

    private void OnTriggerEnter(Collider other)
    {
        // 1. Физическая сумка, брошенная в багажник
        WorldEquipment droppedItem = other.GetComponent<WorldEquipment>();
        if (droppedItem != null && droppedItem.itemData != null)
        {
            if (droppedItem.itemData.itemType == ItemType.Tool && droppedItem.storedMoney > 0)
            {
                // В сети физическую сумку в кузове обрабатывает ТОЛЬКО Сервер
                if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
                {
                    return;
                }
                ExtractBag(droppedItem);
                return;
            }
        }

        // 2. Игрок зашел в зону кузова/багажника
        if (other.CompareTag("Player") || other.GetComponent<CharacterController>() != null || other.GetComponentInParent<PlayerMovement>() != null)
        {
            // В сети реагируем только на локального игрока
            var netIdentity = other.GetComponentInParent<Mirror.NetworkIdentity>();
            if (netIdentity != null && (Mirror.NetworkClient.active || Mirror.NetworkServer.active) && !netIdentity.isLocalPlayer)
            {
                return;
            }
            isPlayerInside = true;
            ActiveTrunkZone = this;
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player") || other.GetComponent<CharacterController>() != null || other.GetComponentInParent<PlayerMovement>() != null)
        {
            var netIdentity = other.GetComponentInParent<Mirror.NetworkIdentity>();
            if (netIdentity != null && (Mirror.NetworkClient.active || Mirror.NetworkServer.active) && !netIdentity.isLocalPlayer)
            {
                return;
            }
            isPlayerInside = false;
            if (ActiveTrunkZone == this)
            {
                ActiveTrunkZone = null;
            }
            currentHoldTimer = 0f;
            if (HeistUI.Instance != null)
            {
                HeistUI.Instance.HideInteractionProgress();
            }
        }
    }

    private void ExtractBag(WorldEquipment bagOnFloor)
    {
        if (GameManager.Instance == null || bagOnFloor == null || bagOnFloor.storedMoney <= 0) return;

        int moneyExtracted = bagOnFloor.storedMoney;

        var eqSync = bagOnFloor.GetComponent<WildBunch.Networking.World.NetworkWorldEquipmentSync>();
        if (Mirror.NetworkServer.active && eqSync != null)
        {
            eqSync.ServerSetBagData(0, 0);
        }
        else
        {
            bagOnFloor.storedMoney = 0;
            bagOnFloor.storedWeight = 0;
        }

        if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
        {
            WildBunch.Networking.World.NetworkWorldState.Instance.ServerDepositMoney(moneyExtracted, true);
            return;
        }

        GameManager.Instance.depositedMoney += moneyExtracted;
        GameManager.Instance.onMoneyChanged?.Invoke();

        if (GameManager.Instance.audioSource != null && GameManager.Instance.depositSound != null)
        {
            GameManager.Instance.audioSource.PlayOneShot(GameManager.Instance.depositSound);
        }

        if (HeistUI.Instance != null && moneyExtracted > 0)
        {
            HeistUI.Instance.ShowNotification($"+${moneyExtracted} Брошено в фургон!", new Color(0.35f, 0.95f, 0.45f, 1f));
        }

        UpdateCargoDisplay();
    }

    public void UpdateCargoDisplay()
    {
        if (cargo3DText == null) return;

        int deposited = GameManager.Instance != null ? GameManager.Instance.depositedMoney : 0;
        int quota = GameManager.Instance != null ? GameManager.Instance.operationTargetQuota : 3000;

        bool quotaMet = deposited >= quota;
        string colorTag = quotaMet ? "#55FF55" : "#FFD700";

        cargo3DText.text = $"<color={colorTag}>ГРУЗ: ${deposited}</color>\n<size=20>Квота: ${quota}</size>";
    }

    private void Ensure3DText()
    {
        if (cargo3DText == null)
        {
            cargo3DText = GetComponentInChildren<TextMesh>();
        }

        if (cargo3DText == null)
        {
            GameObject textObj = new GameObject("Cargo3DDisplay");
            textObj.transform.SetParent(transform, false);
            textObj.transform.localPosition = textOffset;
            textObj.transform.localRotation = Quaternion.Euler(0, 180, 0); // Лицом назад к подходящему игроку

            cargo3DText = textObj.AddComponent<TextMesh>();
            cargo3DText.characterSize = 0.08f;
            cargo3DText.fontSize = 32;
            cargo3DText.alignment = TextAlignment.Center;
            cargo3DText.anchor = TextAnchor.MiddleCenter;
            cargo3DText.fontStyle = FontStyle.Bold;
            cargo3DText.color = new Color(1f, 0.85f, 0.1f, 1f);
        }
    }

    private void UpdateCargoTextVisibility()
    {
        if (cargo3DText == null) return;

        Camera cam = Camera.main;
        if (cam == null)
        {
            if (cargo3DText.gameObject.activeSelf) cargo3DText.gameObject.SetActive(false);
            return;
        }

        Vector3 textPos = cargo3DText.transform.position;
        Vector3 camPos = cam.transform.position;
        float dist = Vector3.Distance(camPos, textPos);

        // Простая проверка дистанции: виден строго в пределах 9 метров
        if (dist > maxVisibleDistance)
        {
            if (cargo3DText.gameObject.activeSelf) cargo3DText.gameObject.SetActive(false);
            return;
        }

        if (!cargo3DText.gameObject.activeSelf) cargo3DText.gameObject.SetActive(true);

        // Поворачиваем текст лицом к игроку
        Vector3 lookDir = textPos - camPos;
        lookDir.y = 0;
        if (lookDir.sqrMagnitude > 0.01f)
        {
            cargo3DText.transform.rotation = Quaternion.LookRotation(lookDir);
        }
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = debugColor;
        Gizmos.DrawWireCube(transform.position, transform.localScale);
    }
}
