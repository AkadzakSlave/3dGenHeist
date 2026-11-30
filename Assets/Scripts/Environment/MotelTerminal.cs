using UnityEngine;

public class MotelTerminal : MonoBehaviour, IInteractable
{
    public void Interact()
    {
        if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            if (WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.CmdRequestProceedToHeist();
                return;
            }
        }

        if (GameManager.Instance != null)
        {
            GameManager.Instance.ProceedToHeist();
        }
    }

    public string GetInteractText()
    {
        if (GameManager.Instance != null)
        {
            return $"Travel to City {GameManager.Instance.currentDay + 1}/3";
        }
        return "Travel to Next City";
    }
}
