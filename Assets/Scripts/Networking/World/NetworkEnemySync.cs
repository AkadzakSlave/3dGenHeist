using UnityEngine;
using UnityEngine.AI;
using Mirror;

namespace WildBunch.Networking.World
{
    /// <summary>
    /// Synchronizes Enemy health, damage feedback (red flash + hurt voice), and death across clients,
    /// while disabling client-side NavMeshAgent so Server's NetworkTransform is authoritative.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkIdentity))]
    public class NetworkEnemySync : NetworkBehaviour
    {
        [SyncVar(hook = nameof(OnHealthChanged))]
        private int m_SyncedHealth = 100;

        [SyncVar(hook = nameof(OnDeadChanged))]
        private bool m_SyncedIsDead = false;

        private EnemyHealth m_EnemyHealth;

        private void Awake()
        {
            m_EnemyHealth = GetComponentInChildren<EnemyHealth>();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            if (m_EnemyHealth == null) m_EnemyHealth = GetComponentInChildren<EnemyHealth>();
            if (m_EnemyHealth != null)
            {
                m_SyncedHealth = m_EnemyHealth.currentHealth;
                m_SyncedIsDead = m_EnemyHealth.isDead;
            }
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (m_EnemyHealth == null) m_EnemyHealth = GetComponentInChildren<EnemyHealth>();

            if (!isServer)
            {
                // Disable client-side NavMeshAgent so it never fights server NetworkTransform
                NavMeshAgent agent = GetComponent<NavMeshAgent>();
                if (agent != null) agent.enabled = false;

                if (m_EnemyHealth != null)
                {
                    m_EnemyHealth.currentHealth = m_SyncedHealth;
                    if (m_SyncedIsDead && !m_EnemyHealth.isDead)
                    {
                        m_EnemyHealth.PlayRemoteDeathFeedback();
                    }
                }
            }
        }

        [Server]
        public void ServerNotifyDamaged(int newHealth)
        {
            m_SyncedHealth = newHealth;
            RpcPlayDamagedEffects();
        }

        [Server]
        public void ServerNotifyDied()
        {
            m_SyncedHealth = 0;
            m_SyncedIsDead = true;
            RpcPlayDeathEffects();
        }

        [ClientRpc]
        private void RpcPlayDamagedEffects()
        {
            if (isServer) return; // Host already played locally
            if (m_EnemyHealth == null) m_EnemyHealth = GetComponentInChildren<EnemyHealth>();
            if (m_EnemyHealth != null)
            {
                m_EnemyHealth.PlayRemoteDamagedFeedback();
            }
        }

        [ClientRpc]
        private void RpcPlayDeathEffects()
        {
            if (isServer) return; // Host already played locally
            if (m_EnemyHealth == null) m_EnemyHealth = GetComponentInChildren<EnemyHealth>();
            if (m_EnemyHealth != null)
            {
                m_EnemyHealth.PlayRemoteDeathFeedback();
            }
        }

        private void OnHealthChanged(int oldHp, int newHp)
        {
            if (isServer) return;
            if (m_EnemyHealth == null) m_EnemyHealth = GetComponentInChildren<EnemyHealth>();
            if (m_EnemyHealth != null)
            {
                m_EnemyHealth.currentHealth = newHp;
            }
        }

        private void OnDeadChanged(bool oldVal, bool newVal)
        {
            if (isServer || !newVal) return;
            if (m_EnemyHealth == null) m_EnemyHealth = GetComponentInChildren<EnemyHealth>();
            if (m_EnemyHealth != null && !m_EnemyHealth.isDead)
            {
                m_EnemyHealth.PlayRemoteDeathFeedback();
            }
        }
    }
}
