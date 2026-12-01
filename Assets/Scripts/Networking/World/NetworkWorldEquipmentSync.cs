using UnityEngine;
using Mirror;

namespace WildBunch.Networking.World
{
    /// <summary>
    /// Synchronizes dynamic WorldEquipment data (such as bag storedMoney and storedWeight)
    /// exclusively on networked dropped prefabs, keeping WorldEquipment itself a plain MonoBehaviour
    /// so decorative/storage rack instances never require a NetworkIdentity.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkIdentity))]
    [RequireComponent(typeof(WorldEquipment))]
    public class NetworkWorldEquipmentSync : NetworkBehaviour
    {
        [SyncVar(hook = nameof(OnStoredMoneyChanged))]
        private int m_SyncedStoredMoney = 0;

        [SyncVar(hook = nameof(OnStoredWeightChanged))]
        private int m_SyncedStoredWeight = 0;

        private WorldEquipment m_Equipment;

        private void Awake()
        {
            m_Equipment = GetComponent<WorldEquipment>();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            if (m_Equipment == null) m_Equipment = GetComponent<WorldEquipment>();
            if (m_Equipment != null)
            {
                m_SyncedStoredMoney = m_Equipment.storedMoney;
                m_SyncedStoredWeight = m_Equipment.storedWeight;
            }
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (m_Equipment == null) m_Equipment = GetComponent<WorldEquipment>();
            if (m_Equipment != null)
            {
                m_Equipment.storedMoney = m_SyncedStoredMoney;
                m_Equipment.storedWeight = m_SyncedStoredWeight;
            }
        }

        [Server]
        public void ServerSetBagData(int money, int weight)
        {
            m_SyncedStoredMoney = money;
            m_SyncedStoredWeight = weight;
            if (m_Equipment == null) m_Equipment = GetComponent<WorldEquipment>();
            if (m_Equipment != null)
            {
                m_Equipment.storedMoney = money;
                m_Equipment.storedWeight = weight;
            }
        }

        private void OnStoredMoneyChanged(int oldVal, int newVal)
        {
            if (m_Equipment == null) m_Equipment = GetComponent<WorldEquipment>();
            if (m_Equipment != null)
            {
                m_Equipment.storedMoney = newVal;
            }
        }

        private void OnStoredWeightChanged(int oldVal, int newVal)
        {
            if (m_Equipment == null) m_Equipment = GetComponent<WorldEquipment>();
            if (m_Equipment != null)
            {
                m_Equipment.storedWeight = newVal;
            }
        }
    }
}
