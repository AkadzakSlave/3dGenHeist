using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using FMODUnity;
using FMOD.Studio;
using Mirror;

public class PlacedMine : NetworkBehaviour
{
    [Header("Settings")]
    public float armingDelay = 1.5f;
    public float triggerRadius = 1.5f;
    public float explosionRadius = 4f;
    public int enemyDamage = 100;
    public int playerDamage = 40;
    public LayerMask triggerLayers = ~0;

    [Header("Effects")]
    public GameObject explosionEffectPrefab;
    public EventReference explosionSound;
    public GameObject armedIndicatorLight;

    [SyncVar(hook = nameof(OnArmedChanged))]
    private bool isArmed = false;
    private bool hasExploded = false;

    private void Start()
    {
        if (armedIndicatorLight != null) armedIndicatorLight.SetActive(false);

        // В сетевой игре таймер взвода запускается только на Сервере
        if (NetworkServer.active || (!NetworkClient.active && !NetworkServer.active))
        {
            StartCoroutine(ArmingRoutine());
        }
    }

    private void OnArmedChanged(bool oldVal, bool newVal)
    {
        if (armedIndicatorLight != null) armedIndicatorLight.SetActive(newVal);
    }

    private IEnumerator ArmingRoutine()
    {
        yield return new WaitForSeconds(armingDelay);
        isArmed = true;
        if (armedIndicatorLight != null) armedIndicatorLight.SetActive(true);
    }

    private void Update()
    {
        if (!isArmed || hasExploded) return;

        // В сетевой игре проверку триггера и урон вычисляет ТОЛЬКО Сервер (авторитет)
        if (NetworkClient.active || NetworkServer.active)
        {
            if (!isServer) return;
        }

        // Check for targets stepping into trigger radius
        Collider[] targets = Physics.OverlapSphere(transform.position, triggerRadius, triggerLayers, QueryTriggerInteraction.Ignore);
        foreach (var col in targets)
        {
            if (col == null) continue;

            EnemyHealth enemy = col.GetComponentInParent<EnemyHealth>();
            PlayerHealth player = col.GetComponentInParent<PlayerHealth>();

            if (enemy != null || player != null)
            {
                Explode();
                break;
            }
        }
    }

    public void Explode()
    {
        if (hasExploded) return;
        hasExploded = true;

        if (NetworkClient.active || NetworkServer.active)
        {
            if (isServer)
            {
                // Вызываем визуальные эффекты через постоянный NetworkWorldState (чтобы RPC не терялся при Destroy)
                if (WildBunch.Networking.World.NetworkWorldState.Instance != null)
                {
                    WildBunch.Networking.World.NetworkWorldState.Instance.RpcPlayExplosionFx(transform.position);
                }

                // Проигрываем звук взрыва и кастомный префаб (если назначен)
                PlaySoundOnly(transform.position);

                // Наносим серверный урон игрокам и врагам
                ApplyExplosionDamage();

                // Уничтожаем мину на всех машинах через Mirror
                NetworkServer.Destroy(gameObject);
            }
        }
        else
        {
            // Одиночный режим
            PlayLocalEffects(transform.position);
            ApplyExplosionDamage();
            Destroy(gameObject);
        }
    }

    private void ApplyExplosionDamage()
    {
        Collider[] hits = Physics.OverlapSphere(transform.position, explosionRadius);
        HashSet<PlayerHealth> damagedPlayers = new HashSet<PlayerHealth>();
        HashSet<EnemyHealth> damagedEnemies = new HashSet<EnemyHealth>();
        foreach (var hit in hits)
        {
            if (hit == null) continue;

            // Damage Player (reduced damage)
            PlayerHealth player = hit.GetComponentInParent<PlayerHealth>();
            if (player != null && damagedPlayers.Add(player))
            {
                player.TakeDamage(playerDamage);
                Debug.Log($"[Mine] 💥 Mine explosion dealt {playerDamage} DMG to Player '{player.name}'.");
            }

            // Damage Enemy (full damage)
            EnemyHealth enemy = hit.GetComponentInParent<EnemyHealth>();
            if (enemy != null && damagedEnemies.Add(enemy))
            {
                enemy.TakeDamage(enemyDamage);
                Debug.Log($"[Mine] 💥 Mine explosion dealt {enemyDamage} DMG to Enemy '{enemy.name}'.");
            }
        }
    }

    [ClientRpc]
    private void RpcPlayExplosionEffects(Vector3 pos)
    {
        PlayLocalEffects(pos);
    }

    private void PlaySoundOnly(Vector3 pos)
    {
        if (!explosionSound.IsNull)
        {
            EventInstance soundInst = RuntimeManager.CreateInstance(explosionSound);
            soundInst.set3DAttributes(RuntimeUtils.To3DAttributes(pos));
            soundInst.start();
            soundInst.release();
        }
    }

    private void PlayLocalEffects(Vector3 pos)
    {
        if (explosionEffectPrefab != null)
        {
            Instantiate(explosionEffectPrefab, pos, Quaternion.identity);
        }
        else
        {
            ProceduralExplosionFX.Spawn(pos, 1.5f);
        }

        PlaySoundOnly(pos);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, triggerRadius);
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, explosionRadius);
    }
}
