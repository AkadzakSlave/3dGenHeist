using UnityEngine;
using UnityEngine.AI;
using Mirror;

namespace WildBunch.Networking.World
{
    /// <summary>
    /// Synchronizes Enemy health, damage feedback (red flash + hurt voice), death, and Humanoid animations
    /// across clients, while disabling client-side NavMeshAgent so Server's NetworkTransform is authoritative.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkIdentity))]
    public class NetworkEnemySync : NetworkBehaviour
    {
        private static readonly int SpeedHash = Animator.StringToHash("Speed");
        private static readonly int IsGroundedHash = Animator.StringToHash("IsGrounded");
        private static readonly int IsEquippedHash = Animator.StringToHash("IsEquipped");
        private static readonly int FireTriggerHash = Animator.StringToHash("Fire");
        private static readonly int ShootTriggerHash = Animator.StringToHash("Shoot");

        [SyncVar(hook = nameof(OnHealthChanged))]
        private int m_SyncedHealth = 100;

        [SyncVar(hook = nameof(OnDeadChanged))]
        private bool m_SyncedIsDead = false;

        [SyncVar]
        private float m_SyncedSpeed = 0f;

        private EnemyHealth m_EnemyHealth;
        private EnemyController m_EnemyController;
        private Animator m_Animator;
        private float m_ClientSmoothedSpeed = 0f;

        private void Awake()
        {
            m_EnemyHealth = GetComponentInChildren<EnemyHealth>();
            m_EnemyController = GetComponent<EnemyController>();
            ConfigureAnimator();
        }

        private void ConfigureAnimator()
        {
            Animator[] allAnims = GetComponentsInChildren<Animator>(true);
            m_Animator = null;
            foreach (var a in allAnims)
            {
                if (a.transform != transform)
                {
                    m_Animator = a;
                    break;
                }
            }
            if (m_Animator == null && allAnims.Length > 0)
            {
                m_Animator = allAnims[0];
            }

            if (m_Animator == null) return;

            m_Animator.applyRootMotion = false;
            m_Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            if (HasParam(IsGroundedHash)) m_Animator.SetBool(IsGroundedHash, true);
            if (HasParam(IsEquippedHash)) m_Animator.SetBool(IsEquippedHash, true);

            string targetLayer = "Colt Layer";
            if (m_EnemyController != null && m_EnemyController.data != null)
            {
                switch (m_EnemyController.data.type)
                {
                    case EnemyType.Assaulter: targetLayer = "Thompson Layer"; break;
                    case EnemyType.Elite: targetLayer = "Shotgun Layer"; break;
                    default: targetLayer = "Colt Layer"; break;
                }
            }

            for (int i = 1; i < m_Animator.layerCount; i++)
            {
                string layerName = m_Animator.GetLayerName(i);
                m_Animator.SetLayerWeight(i, layerName == targetLayer ? 1f : 0f);
            }
        }

        private bool HasParam(int hash)
        {
            if (m_Animator == null || m_Animator.runtimeAnimatorController == null) return false;
            foreach (var p in m_Animator.parameters)
            {
                if (p.nameHash == hash) return true;
            }
            return false;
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
            ConfigureAnimator();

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

        private void Update()
        {
            if (!isServer && isClient && m_Animator != null && m_Animator.enabled)
            {
                m_ClientSmoothedSpeed = Mathf.Lerp(m_ClientSmoothedSpeed, m_SyncedSpeed, Time.deltaTime * 12f);
                if (HasParam(SpeedHash)) m_Animator.SetFloat(SpeedHash, m_ClientSmoothedSpeed);
                if (HasParam(IsGroundedHash)) m_Animator.SetBool(IsGroundedHash, true);
                if (HasParam(IsEquippedHash)) m_Animator.SetBool(IsEquippedHash, true);
            }
        }

        private void LateUpdate()
        {
            if (m_Animator != null && m_Animator.transform != transform)
            {
                m_Animator.transform.localPosition = Vector3.zero;
            }
        }

        [Server]
        public void ServerSetAnimSpeed(float normalizedSpeed)
        {
            if (Mathf.Abs(m_SyncedSpeed - normalizedSpeed) > 0.04f)
            {
                m_SyncedSpeed = normalizedSpeed;
            }
        }

        [Server]
        public void ServerNotifyShot()
        {
            RpcPlayShotAnimation();
        }

        [ClientRpc]
        private void RpcPlayShotAnimation()
        {
            if (isServer) return; // Host already triggered locally
            if (m_Animator == null) ConfigureAnimator();
            if (m_Animator != null && m_Animator.enabled)
            {
                if (HasParam(FireTriggerHash)) m_Animator.SetTrigger(FireTriggerHash);
                if (HasParam(ShootTriggerHash)) m_Animator.SetTrigger(ShootTriggerHash);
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
