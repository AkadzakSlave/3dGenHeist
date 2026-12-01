using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using FMODUnity;
using FMOD.Studio;
using Mirror;

public class PlacedDynamite : NetworkBehaviour
{
    [Header("Settings")]
    public float countdownDuration = 3f;
    public float explosionRadius = 5f;
    public int explosionDamage = 50;

    [Header("Effects")]
    public GameObject explosionEffectPrefab;
    public EventReference explosionSound;

    private DestructibleWall targetWall;
    private bool hasExploded = false;

    public void Initialize(DestructibleWall wall)
    {
        targetWall = wall;
    }

    private void Start()
    {
        if (NetworkServer.active || (!NetworkClient.active && !NetworkServer.active))
        {
            StartCoroutine(CountdownRoutine());
        }
    }

    private IEnumerator CountdownRoutine()
    {
        yield return new WaitForSeconds(countdownDuration);
        Explode();
    }

    private void Explode()
    {
        if (hasExploded) return;
        hasExploded = true;

        if (NetworkClient.active || NetworkServer.active)
        {
            if (isServer)
            {
                if (WildBunch.Networking.World.NetworkWorldState.Instance != null)
                {
                    WildBunch.Networking.World.NetworkWorldState.Instance.RpcPlayExplosionFx(transform.position);
                }
                if (!explosionSound.IsNull)
                {
                    EventInstance explosionInstance = RuntimeManager.CreateInstance(explosionSound);
                    explosionInstance.set3DAttributes(RuntimeUtils.To3DAttributes(transform.position));
                    explosionInstance.start();
                    explosionInstance.release();
                }
                ApplyExplosionDamage();
                NetworkServer.Destroy(gameObject);
            }
        }
        else
        {
            PlayLocalEffects(transform.position);
            ApplyExplosionDamage();
            Destroy(gameObject);
        }
    }

    private void ApplyExplosionDamage()
    {
        // Destroy wall
        if (targetWall == null)
        {
            // Try to find wall nearby if targetWall wasn't set
            Collider[] wallCols = Physics.OverlapSphere(transform.position, 2.5f);
            foreach (var col in wallCols)
            {
                if (col == null) continue;
                var wall = col.GetComponentInParent<DestructibleWall>();
                if (wall != null)
                {
                    targetWall = wall;
                    break;
                }
            }
        }

        if (targetWall != null)
        {
            targetWall.TakeDamage(targetWall.maxHits);
        }

        // Damage nearby players and enemies
        Collider[] colliders = Physics.OverlapSphere(transform.position, explosionRadius);
        HashSet<PlayerHealth> damagedPlayers = new HashSet<PlayerHealth>();
        HashSet<EnemyHealth> damagedEnemies = new HashSet<EnemyHealth>();
        foreach (Collider hit in colliders)
        {
            if (hit == null) continue;

            PlayerHealth player = hit.GetComponentInParent<PlayerHealth>();
            if (player != null && damagedPlayers.Add(player))
            {
                player.TakeDamage(explosionDamage);
            }

            EnemyHealth enemy = hit.GetComponentInParent<EnemyHealth>();
            if (enemy != null && damagedEnemies.Add(enemy))
            {
                enemy.TakeDamage(explosionDamage);
            }
        }
    }

    [ClientRpc]
    private void RpcPlayExplosionEffects(Vector3 pos)
    {
        PlayLocalEffects(pos);
    }

    private void PlayLocalEffects(Vector3 pos)
    {
        if (explosionEffectPrefab != null)
        {
            Instantiate(explosionEffectPrefab, pos, Quaternion.identity);
        }
        else
        {
            ProceduralExplosionFX.Spawn(pos, 1.75f);
        }

        if (!explosionSound.IsNull)
        {
            EventInstance explosionInstance = RuntimeManager.CreateInstance(explosionSound);
            explosionInstance.set3DAttributes(RuntimeUtils.To3DAttributes(gameObject));
            explosionInstance.start();
            explosionInstance.release();
        }
    }
}
