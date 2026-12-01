using System.Collections;
using UnityEngine;
using UnityEngine.Events;

public class EnemyHealth : MonoBehaviour
{
    [Header("Health")]
    public bool useEnemyDataHealth = true;
    public int maxHealth = 100;
    public int currentHealth = 100;
    public bool isDead = false;
    public bool destroyOnDeath = true;
    public float destroyDelay = 0f;

    [Header("Events")]
    public UnityEvent onDamaged;
    public UnityEvent onDeath;

    private EnemyController enemyController;
    private Renderer[] renderers;
    private Color[] originalColors;
    private Coroutine flashCoroutine;
    private MaterialPropertyBlock propBlock;
    private static readonly int ColorShaderID = Shader.PropertyToID("_Color");
    private static readonly int DieTriggerHash = Animator.StringToHash("Die");

    private void Awake()
    {
        enemyController = GetComponent<EnemyController>();
        if (enemyController == null)
        {
            enemyController = GetComponentInParent<EnemyController>();
        }
    }

    private void Start()
    {
        if (useEnemyDataHealth && enemyController != null && enemyController.data != null)
        {
            maxHealth = enemyController.data.maxHealth;
        }

        currentHealth = maxHealth;
        propBlock = new MaterialPropertyBlock();

        // Cache all child renderers and their original colors
        renderers = GetComponentsInChildren<Renderer>(true);
        originalColors = new Color[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].sharedMaterial != null && renderers[i].sharedMaterial.HasProperty(ColorShaderID))
            {
                originalColors[i] = renderers[i].sharedMaterial.color;
            }
        }
    }

    public void TakeDamage(int damage)
    {
        Vector3 alertPos = (GameManager.Instance != null && GameManager.Instance.playerTransform != null)
            ? GameManager.Instance.playerTransform.position
            : transform.position;
        TakeDamage(damage, alertPos);
    }

    public void TakeDamage(int damage, Vector3 attackerPosition)
    {
        if (isDead || damage <= 0)
        {
            return;
        }

        if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            var netId = GetComponentInParent<Mirror.NetworkIdentity>();
            if (netId != null && WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.CmdDamageEnemy(netId.netId, damage, attackerPosition);
            }
            return;
        }

        currentHealth = Mathf.Max(0, currentHealth - damage);
        
        // Trigger red flash visual feedback
        FlashRed();

        // Play hurt voice sound if assigned
        if (enemyController != null && enemyController.data != null && !enemyController.data.hurtVoiceEvent.IsNull)
        {
            FMODUnity.RuntimeManager.PlayOneShot(enemyController.data.hurtVoiceEvent, transform.position);
        }

        // Alert enemy AI of attacker position
        if (enemyController != null)
        {
            enemyController.OnDamagedAlert(attackerPosition);
        }

        onDamaged?.Invoke();

        // Sync damage to clients via NetworkEnemySync
        var netSync = GetComponentInParent<WildBunch.Networking.World.NetworkEnemySync>();
        if (Mirror.NetworkServer.active && netSync != null)
        {
            netSync.ServerNotifyDamaged(currentHealth);
        }

        Debug.Log($"[EnemyHealth] {name} took {damage} damage. HP: {currentHealth}/{maxHealth}");

        if (currentHealth <= 0)
        {
            Die();
        }
    }

    public void PlayRemoteDamagedFeedback()
    {
        FlashRed();
        if (enemyController != null && enemyController.data != null && !enemyController.data.hurtVoiceEvent.IsNull)
        {
            FMODUnity.RuntimeManager.PlayOneShot(enemyController.data.hurtVoiceEvent, transform.position);
        }
        onDamaged?.Invoke();
    }

    public void PlayRemoteDeathFeedback()
    {
        if (isDead) return;
        isDead = true;
        onDeath?.Invoke();

        if (enemyController != null && enemyController.data != null && !enemyController.data.deathVoiceEvent.IsNull)
        {
            FMODUnity.RuntimeManager.PlayOneShot(enemyController.data.deathVoiceEvent, transform.position);
        }

        Animator anim = GetComponentInChildren<Animator>();
        if (anim != null && anim.enabled)
        {
            anim.SetTrigger(DieTriggerHash);
        }

        var agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (agent != null) agent.enabled = false;

        var colliders = GetComponentsInChildren<Collider>();
        foreach (var c in colliders) c.enabled = false;
    }

    private void FlashRed()
    {
        if (flashCoroutine != null)
        {
            StopCoroutine(flashCoroutine);
        }
        
        if (gameObject.activeInHierarchy)
        {
            flashCoroutine = StartCoroutine(FlashRoutine());
        }
    }

    private IEnumerator FlashRoutine()
    {
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].sharedMaterial != null && renderers[i].sharedMaterial.HasProperty(ColorShaderID))
            {
                renderers[i].GetPropertyBlock(propBlock);
                propBlock.SetColor(ColorShaderID, Color.red);
                renderers[i].SetPropertyBlock(propBlock);
            }
        }

        yield return new WaitForSeconds(0.15f);

        // Restore original colors
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].sharedMaterial != null && renderers[i].sharedMaterial.HasProperty(ColorShaderID))
            {
                renderers[i].GetPropertyBlock(propBlock);
                propBlock.SetColor(ColorShaderID, originalColors[i]);
                renderers[i].SetPropertyBlock(propBlock);
            }
        }

        flashCoroutine = null;
    }

    private void Die()
    {
        if (isDead)
        {
            return;
        }

        isDead = true;
        onDeath?.Invoke();

        // Play death voice sound if assigned
        if (enemyController != null && enemyController.data != null && !enemyController.data.deathVoiceEvent.IsNull)
        {
            FMODUnity.RuntimeManager.PlayOneShot(enemyController.data.deathVoiceEvent, transform.position);
        }

        // Trigger Death Animation
        Animator anim = GetComponentInChildren<Animator>();
        if (anim != null && anim.enabled)
        {
            anim.SetTrigger(DieTriggerHash);
        }

        // Disable NavMeshAgent immediately so dead body doesn't block pathfinding
        var agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (agent != null)
        {
            agent.enabled = false;
        }

        // Disable colliders so other enemies can pass through
        var colliders = GetComponentsInChildren<Collider>();
        foreach (var c in colliders)
        {
            c.enabled = false;
        }

        if (enemyController != null)
        {
            enemyController.ReleaseCover();
        }

        if (EnemyManager.Instance != null && enemyController != null)
        {
            EnemyManager.Instance.UnregisterEnemy(enemyController);
        }

        var netSync = GetComponentInParent<WildBunch.Networking.World.NetworkEnemySync>();
        if (Mirror.NetworkServer.active && netSync != null)
        {
            netSync.ServerNotifyDied();
        }

        if (destroyOnDeath)
        {
            GameObject rootObj = enemyController != null ? enemyController.gameObject : gameObject;
            var netId = rootObj.GetComponent<Mirror.NetworkIdentity>();
            if (Mirror.NetworkServer.active && netId != null && netId.netId != 0)
            {
                StartCoroutine(ServerDestroyAfterDelay(rootObj, destroyDelay));
            }
            else
            {
                Destroy(rootObj, destroyDelay);
            }
        }
    }

    private IEnumerator ServerDestroyAfterDelay(GameObject obj, float delay)
    {
        yield return new WaitForSeconds(delay);
        if (obj != null && Mirror.NetworkServer.active)
        {
            Mirror.NetworkServer.Destroy(obj);
        }
    }
}
