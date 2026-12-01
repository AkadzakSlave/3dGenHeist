using UnityEngine;
using UnityEngine.Events;

public class PlayerHealth : MonoBehaviour, IInteractable
{
    [Header("Health")]
    public int maxHealth = 100;
    public int currentHealth = 100;
    public bool isDead = false;

    [Header("Revive Settings")]
    public float reviveDuration = 2.5f;
    private float currentReviveTimer = 0f;

    [Header("Events")]
    public UnityEvent onDamaged;
    public UnityEvent onDeath;
    public UnityEvent onRevived;
    public UnityEvent onHealed;

    private CharacterController characterController;
    private PlayerMovement playerMovement;
    private PlayerInteraction playerInteraction;
    private PlayerInventory playerInventory;

    private void Awake()
    {
        characterController = GetComponent<CharacterController>();
        playerMovement = GetComponent<PlayerMovement>();
        playerInteraction = GetComponent<PlayerInteraction>();
        playerInventory = GetComponent<PlayerInventory>();
        currentHealth = Mathf.Clamp(currentHealth, 0, maxHealth);
    }

    private void OnEnable()
    {
        RegisterWithGameManager();
    }

    private void Start()
    {
        RegisterWithGameManager();
        UpdateHealthUI();
    }

    private void RegisterWithGameManager()
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.RegisterPlayerHealth(this);
        }
    }

    private void OnDisable()
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.UnregisterPlayerHealth(this);
        }
    }

    public bool Heal(int amount)
    {
        if (isDead || currentHealth >= maxHealth || amount <= 0)
        {
            return false;
        }

        int prevHp = currentHealth;
        currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
        int healed = currentHealth - prevHp;
        onHealed?.Invoke();
        UpdateHealthUI();

        if (IsLocalPlayer() && HeistUI.Instance != null && healed > 0)
        {
            HeistUI.Instance.ShowNotification($"+{healed} HP", new Color(0.2f, 1.0f, 0.55f, 1f));
        }

        Debug.Log($"[PlayerHealth] Healed +{healed} HP. Current HP: {currentHealth}/{maxHealth}");
        return true;
    }

    public void TakeDamage(int damage)
    {
        if (isDead || damage <= 0)
        {
            return;
        }

        currentHealth = Mathf.Max(0, currentHealth - damage);
        onDamaged?.Invoke();
        UpdateHealthUI();

        // Синхронизация здоровья через NetworkPlayerIdentity
        var netPlayer = GetComponent<WildBunch.Networking.Players.NetworkPlayerIdentity>();
        if (netPlayer != null)
        {
            if (Mirror.NetworkServer.active)
            {
                netPlayer.ServerApplyHealth(currentHealth, currentHealth <= 0);
            }
            else if (Mirror.NetworkClient.active && IsLocalPlayer())
            {
                netPlayer.CmdRequestDamage(damage);
            }
        }

        if (currentHealth <= 0)
        {
            Die();
        }
    }

    public void Revive(bool restoreFullHealth = true)
    {
        isDead = false;

        if (restoreFullHealth)
        {
            currentHealth = maxHealth;
        }
        else
        {
            currentHealth = Mathf.Max(currentHealth, 40);
        }

        SetPlayerControlEnabled(true);
        onRevived?.Invoke();
        UpdateHealthUI();

        var netPlayer = GetComponent<WildBunch.Networking.Players.NetworkPlayerIdentity>();
        if (netPlayer != null && Mirror.NetworkServer.active)
        {
            netPlayer.ServerApplyHealth(currentHealth, false);
        }
    }

    public void Die()
    {
        if (isDead)
        {
            return;
        }

        isDead = true;
        currentHealth = 0;
        SetPlayerControlEnabled(false);
        onDeath?.Invoke();
        UpdateHealthUI();

        var netPlayer = GetComponent<WildBunch.Networking.Players.NetworkPlayerIdentity>();
        if (netPlayer != null && Mirror.NetworkServer.active)
        {
            netPlayer.ServerApplyHealth(0, true);
        }

        RegisterWithGameManager();
        if (GameManager.Instance != null)
        {
            GameManager.Instance.NotifyPlayerDied(this);
        }
    }

    public string GetInteractText()
    {
        if (isDead && !IsLocalPlayer())
        {
            var netIdentity = GetComponent<WildBunch.Networking.Players.NetworkPlayerIdentity>();
            string pName = netIdentity != null ? netIdentity.PlayerName : "напарника";
            return $"Поднять {pName} [Зажмите E]";
        }
        return "";
    }

    public void Interact()
    {
        if (isDead && !IsLocalPlayer())
        {
            ReviveTeammate();
        }
    }

    public void ProcessHoldRevive(float deltaTime, bool isHoldingE, Vector3 reviverPos)
    {
        if (!isDead)
        {
            CancelHoldRevive();
            return;
        }

        if (Vector3.Distance(transform.position, reviverPos) > 4.5f)
        {
            CancelHoldRevive();
            return;
        }

        if (isHoldingE)
        {
            currentReviveTimer += deltaTime;
            float progress = Mathf.Clamp01(currentReviveTimer / reviveDuration);
            if (HeistUI.Instance != null)
            {
                var netIdentity = GetComponent<WildBunch.Networking.Players.NetworkPlayerIdentity>();
                string pName = netIdentity != null ? netIdentity.PlayerName : "напарника";
                HeistUI.Instance.SetInteractionProgress(progress, $"Поднятие {pName}...");
            }

            if (currentReviveTimer >= reviveDuration)
            {
                currentReviveTimer = 0f;
                if (HeistUI.Instance != null)
                {
                    HeistUI.Instance.HideInteractionProgress();
                }
                ReviveTeammate();
            }
        }
        else
        {
            CancelHoldRevive();
        }
    }

    public void CancelHoldRevive()
    {
        if (currentReviveTimer > 0f)
        {
            currentReviveTimer = 0f;
            if (HeistUI.Instance != null)
            {
                HeistUI.Instance.HideInteractionProgress();
            }
        }
    }

    private void ReviveTeammate()
    {
        var netIdentity = GetComponent<Mirror.NetworkIdentity>();
        if (netIdentity != null)
        {
            var localPlayer = WildBunch.Networking.Players.NetworkPlayerIdentity.LocalPlayerInstance;
            if (localPlayer != null)
            {
                localPlayer.CmdRevivePlayer(netIdentity.netId);
                return;
            }
        }
        Revive(false);
    }

    private void SetPlayerControlEnabled(bool isEnabled)
    {
        if (playerMovement != null) playerMovement.enabled = isEnabled;
        if (playerInteraction != null) playerInteraction.enabled = isEnabled;
        if (playerInventory != null) playerInventory.enabled = isEnabled;
        if (characterController != null) characterController.enabled = isEnabled;
    }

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

    private void UpdateHealthUI()
    {
        if (!IsLocalPlayer()) return;

        if (GameManager.Instance != null && GameManager.Instance.heistUI != null)
        {
            GameManager.Instance.heistUI.UpdateHealth(currentHealth, maxHealth);
        }
    }
}
