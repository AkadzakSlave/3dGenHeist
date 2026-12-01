using UnityEngine;
using FMODUnity;
using FMOD.Studio;
using Mirror;

public class WorldEquipment : MonoBehaviour, IInteractable
{
    [Header("Audio (FMOD)")]
    public EventReference dropSound;

    [Tooltip("Какие данные добавить к игроку в слоты при поднятии")]
    public ItemData itemData;

    [Header("Persistent Bag Data (For Drops)")]
    public int storedMoney = 0;
    public int storedWeight = 0;

    [Header("Storage Rack Association")]
    public bool isFromTeamStorage = false;

    private float lastSoundTime = 0f;
    private float pickupCooldownUntil = 0f;

    public bool CanPickup => Time.time >= pickupCooldownUntil;

    public void SetPickupCooldown(float duration = 0.4f)
    {
        pickupCooldownUntil = Time.time + duration;
    }

    private void Start()
    {
        IgnoreAllPlayerCollisions();
    }

    private void OnEnable()
    {
        IgnoreAllPlayerCollisions();
    }

    /// <summary>
    /// Делает выброшенный предмет «прозрачным» для всех игроков (как в Lethal Company / MIMESIS):
    /// предмет физически падает на пол и отскакивает от стен, но никогда не толкает игроков и не мешает ходьбе.
    /// </summary>
    public void IgnoreAllPlayerCollisions()
    {
        Collider[] myCols = GetComponentsInChildren<Collider>(true);
        if (myCols == null || myCols.Length == 0) return;

        // Игнорируем все CharacterController
        CharacterController[] controllers = FindObjectsByType<CharacterController>();
        foreach (var cc in controllers)
        {
            if (cc == null) continue;
            foreach (var col in myCols)
            {
                if (col != null && !col.isTrigger) Physics.IgnoreCollision(col, cc, true);
            }
        }

        // Игнорируем все коллайдеры на телах игроков
        PlayerMovement[] players = FindObjectsByType<PlayerMovement>();
        foreach (var pm in players)
        {
            if (pm == null) continue;
            Collider[] pCols = pm.GetComponentsInChildren<Collider>(true);
            foreach (var pCol in pCols)
            {
                if (pCol == null || pCol.isTrigger) continue;
                foreach (var col in myCols)
                {
                    if (col != null && !col.isTrigger) Physics.IgnoreCollision(col, pCol, true);
                }
            }
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        // Если всё-таки коснулись нового игрока — мгновенно отключаем коллизию с ним
        if (collision.collider != null && (collision.collider is CharacterController || collision.collider.GetComponentInParent<PlayerMovement>() != null))
        {
            Collider[] myCols = GetComponentsInChildren<Collider>(true);
            foreach (var col in myCols)
            {
                if (col != null && !col.isTrigger) Physics.IgnoreCollision(col, collision.collider, true);
            }
            return;
        }

        if (dropSound.IsNull) return;
        
        // Защита от спама звуком (задержка 0.5с между ударами)
        if (Time.time - lastSoundTime < 0.5f) return;
        
        // Звук играет только при достаточно сильном ударе
        float impactForce = collision.relativeVelocity.magnitude;
        if (impactForce < 1.0f) return;

        lastSoundTime = Time.time;

        EventInstance drop = RuntimeManager.CreateInstance(dropSound);
        
        if (itemData != null)
        {
            // 1. Тип предмета
            drop.setParameterByName("MainType", (float)itemData.fmodMainType);
            
            // 2. Вес предмета (Базовый вес + вес лута внутри)
            float totalWeight = itemData.baseWeight + storedWeight;
            drop.setParameterByName("ItemWeight", totalWeight);
        }

        // 3. Сила удара
        drop.setParameterByName("ImpactForce", impactForce);
        
        RuntimeManager.AttachInstanceToGameObject(drop, gameObject, GetComponent<Rigidbody>());
        drop.start();
        drop.release();
    }

    public void Interact()
    {
        if (!CanPickup) return;

        // 1. Стойка со снаряжением в Лобби
        if (isFromTeamStorage)
        {
            if (NetworkClient.active || NetworkServer.active)
            {
                if (WildBunch.Networking.World.NetworkWorldState.Instance != null && itemData != null)
                {
                    WildBunch.Networking.World.NetworkWorldState.Instance.CmdTakeItemFromStorage(itemData.itemName);
                }
            }
            else
            {
                if (PlayerInventory.Instance != null && itemData != null && PlayerInventory.Instance.PickupItem(itemData))
                {
                    if (TeamStorageManager.Instance != null)
                    {
                        TeamStorageManager.Instance.RemoveItem(itemData, 1);
                    }
                }
            }
            return;
        }

        // 2. Сетевой предмет в мире (Server-Authoritative Pickup)
        var netIdentity = GetComponent<NetworkIdentity>();
        if ((NetworkClient.active || NetworkServer.active) && netIdentity != null && netIdentity.netId != 0)
        {
            if (WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.CmdPickupWorldEquipment(netIdentity.netId);
            }
            return;
        }

        // 3. Одиночный режим / Оффлайн подбор
        if (PlayerInventory.Instance != null && itemData != null)
        {
            if (PlayerInventory.Instance.PickupItem(itemData))
            {
                BagTool bag = GameManager.Instance != null ? GameManager.Instance.GetHeldBag() : null;
                if (bag != null && itemData.itemType == ItemType.Tool)
                {
                    bag.storedMoney = storedMoney;
                    bag.storedWeight = storedWeight;
                    Debug.Log($"[Persistent] Из сумки с пола извлечено: ${storedMoney}");
                }

                Destroy(gameObject);
            }
            else
            {
                Debug.Log($"[WorldEquipment] Слот для {itemData.itemName} уже занят!");
            }
        }
    }

    public string GetInteractText()
    {
        if (!CanPickup) return "";
        return itemData != null ? $"Pick up {itemData.itemName}" : "Pick up";
    }
}
