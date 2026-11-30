using UnityEngine;

public class MotelTerminal : MonoBehaviour, IInteractable
{
    public void Interact()
    {
        if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            if (HeistUI.Instance != null)
            {
                HeistUI.Instance.ShowNotification("Только хост может отправить команду на дело!", new Color(1f, 0.75f, 0.2f, 1f));
            }
            return;
        }

        if (GameManager.Instance == null) return;

        if (GameManager.Instance.selectedDossier == null)
        {
            if (HeistUI.Instance != null)
            {
                HeistUI.Instance.ShowNotification("Сначала выберите банк на столе досье!", new Color(1f, 0.85f, 0.25f, 1f));
            }
            return;
        }

        if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
        {
            if (WildBunch.Networking.World.NetworkWorldState.Instance.IsDepartureCountdownActive)
            {
                if (HeistUI.Instance != null)
                {
                    HeistUI.Instance.ShowNotification("Выезд уже готовится...", new Color(1f, 0.88f, 0.35f, 1f));
                }
                return;
            }

            string bankName = GameManager.Instance.selectedDossier.bankName;
            Debug.Log($"[Motel] Хост запустил выезд на ограбление: {bankName}");
            WildBunch.Networking.World.NetworkWorldState.Instance.ServerStartDepartureCountdown(
                $"Выезд на дело: {bankName}",
                () =>
                {
                    if (GameManager.Instance != null)
                    {
                        GameManager.Instance.ProceedToHeist();
                    }
                },
                5f
            );
        }
        else
        {
            GameManager.Instance.ProceedToHeist();
        }
    }

    public string GetInteractText()
    {
        if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            if (GameManager.Instance != null && GameManager.Instance.selectedDossier != null)
            {
                return $"Выезд: {GameManager.Instance.selectedDossier.bankName} (Запуск хостом)";
            }
            return "Выезд на ограбление (Запуск хостом)";
        }

        if (GameManager.Instance != null)
        {
            if (GameManager.Instance.selectedDossier != null)
            {
                return $"Отправиться на ограбление: {GameManager.Instance.selectedDossier.bankName}";
            }
            return "Выберите банк на столе";
        }
        return "Отправиться на ограбление";
    }
}
