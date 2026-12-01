using UnityEngine;

public class LobbyTerminal : MonoBehaviour, IInteractable
{
    [Header("Map Configuration")]
    [Tooltip("The map preset to load when interacting with this console.")]
    public LevelPreset targetPreset;

    public void Interact()
    {
        if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            if (HeistUI.Instance != null)
            {
                HeistUI.Instance.ShowNotification("Только хост может начать операцию!", new Color(1f, 0.75f, 0.2f, 1f));
            }
            return;
        }

        if (GameManager.Instance == null || targetPreset == null)
        {
            Debug.LogError("[Lobby] GameManager или TargetPreset не назначены!");
            return;
        }

        if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
        {
            if (WildBunch.Networking.World.NetworkWorldState.Instance.IsDepartureCountdownActive)
            {
                if (HeistUI.Instance != null)
                {
                    HeistUI.Instance.ShowNotification("Отправление уже готовится...", new Color(1f, 0.88f, 0.35f, 1f));
                }
                return;
            }

            Debug.Log($"[Lobby] Хост запустил обратный отсчёт операции: {targetPreset.levelName}");
            WildBunch.Networking.World.NetworkWorldState.Instance.ServerStartDepartureCountdown(
                $"Операция: {targetPreset.levelName}",
                () =>
                {
                    if (GameManager.Instance != null)
                    {
                        GameManager.Instance.StartOperation(targetPreset);
                    }
                },
                5f
            );
        }
        else
        {
            GameManager.Instance.StartOperation(targetPreset);
        }
    }

    public string GetInteractText()
    {
        if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            return targetPreset != null ? $"{targetPreset.levelName} (Запуск хостом)" : "Запуск (Запуск хостом)";
        }
        return targetPreset != null ? $"Начать операцию: {targetPreset.levelName}" : "Начать операцию";
    }
}
