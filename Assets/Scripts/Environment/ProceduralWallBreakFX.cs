using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Procedural wall destruction rubble + dust cloud VFX.
/// Blasts chunky concrete/brick slabs along the hammer strike direction while ignoring player collisions.
/// </summary>
public class ProceduralWallBreakFX : MonoBehaviour
{
    private readonly List<Transform> m_Chunks = new List<Transform>();
    private static Material s_FallbackMat;
    private static Material s_DustMat;
    private static Texture2D s_SoftCircleTex;

    public static void Spawn(Vector3 center, Quaternion rotation, Vector3 wallSize, Material wallMaterial, Vector3 impactDirection)
    {
        GameObject root = new GameObject("ProceduralWallBreakFX");
        root.transform.position = center;
        root.transform.rotation = rotation;

        ProceduralWallBreakFX fx = root.AddComponent<ProceduralWallBreakFX>();
        fx.Initialize(center, wallSize, wallMaterial, impactDirection);
    }

    public static Texture2D GetSoftCircleTexture()
    {
        if (s_SoftCircleTex != null) return s_SoftCircleTex;
        const int size = 64;
        s_SoftCircleTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        s_SoftCircleTex.wrapMode = TextureWrapMode.Clamp;
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half + 0.5f) / half;
                float dy = (y - half + 0.5f) / half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(1f - d);
                alpha = alpha * alpha;
                s_SoftCircleTex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        s_SoftCircleTex.Apply();
        return s_SoftCircleTex;
    }

    private static Material GetFallbackMaterial()
    {
        if (s_FallbackMat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            s_FallbackMat = new Material(sh);
            s_FallbackMat.color = new Color(0.45f, 0.43f, 0.4f, 1f);
        }
        return s_FallbackMat;
    }

    private static Material GetDustMaterial()
    {
        if (s_DustMat == null)
        {
            Shader sh = Shader.Find("Sprites/Default");
            s_DustMat = new Material(sh);
            s_DustMat.mainTexture = GetSoftCircleTexture();
            s_DustMat.color = Color.white;
        }
        return s_DustMat;
    }

    private void Initialize(Vector3 worldCenter, Vector3 wallSize, Material wallMaterial, Vector3 impactDirection)
    {
        Material chunkMat = wallMaterial != null ? wallMaterial : GetFallbackMaterial();

        Vector3 safeSize = new Vector3(
            Mathf.Clamp(wallSize.x, 0.8f, 4.5f),
            Mathf.Clamp(wallSize.y, 1.2f, 4.0f),
            Mathf.Clamp(wallSize.z, 0.35f, 4.5f)
        );

        Vector3 pushDir = impactDirection.sqrMagnitude > 0.01f ? impactDirection.normalized : transform.forward;
        pushDir.y = 0f;
        if (pushDir.sqrMagnitude < 0.01f) pushDir = Vector3.forward;
        pushDir.Normalize();

        CharacterController[] controllers = FindObjectsByType<CharacterController>();
        PlayerMovement[] players = FindObjectsByType<PlayerMovement>();

        int chunkCount = 20;
        for (int i = 0; i < chunkCount; i++)
        {
            GameObject chunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
            chunk.name = $"WallDebris_{i}";
            chunk.transform.SetParent(transform, false);

            Vector3 localPos = new Vector3(
                Random.Range(-safeSize.x * 0.42f, safeSize.x * 0.42f),
                Random.Range(-safeSize.y * 0.42f, safeSize.y * 0.42f),
                Random.Range(-safeSize.z * 0.25f, safeSize.z * 0.25f)
            );
            chunk.transform.localPosition = localPos;
            chunk.transform.localRotation = Random.rotation;

            // Substantial wall slabs & brick chunks (2x larger for impactful feel)
            chunk.transform.localScale = new Vector3(
                Random.Range(0.38f, 0.88f),
                Random.Range(0.32f, 0.78f),
                Random.Range(0.24f, 0.56f)
            );

            Renderer rend = chunk.GetComponent<Renderer>();
            if (rend != null) rend.sharedMaterial = chunkMat;

            Collider col = chunk.GetComponent<Collider>();
            if (col != null)
            {
                foreach (var cc in controllers)
                {
                    if (cc != null) Physics.IgnoreCollision(col, cc, true);
                }
                foreach (var pm in players)
                {
                    if (pm == null) continue;
                    foreach (var pCol in pm.GetComponentsInChildren<Collider>(true))
                    {
                        if (pCol != null && !pCol.isTrigger) Physics.IgnoreCollision(col, pCol, true);
                    }
                }
            }

            Rigidbody rb = chunk.AddComponent<Rigidbody>();
            rb.mass = Random.Range(2.8f, 6.0f);
            rb.linearDamping = 0.35f;
            rb.angularDamping = 0.45f;

            // Тяжёлое каменное обрушение по направлению удара молота (без "деревянного" разлёта)
            Vector3 velocity = pushDir * Random.Range(2.2f, 4.8f)
                             + Vector3.up * Random.Range(0.5f, 1.6f)
                             + Random.insideUnitSphere * 1.1f;
            rb.linearVelocity = velocity;
            rb.angularVelocity = Random.insideUnitSphere * 3.8f;

            m_Chunks.Add(chunk.transform);
        }

        SpawnDustCloud(safeSize, pushDir);
        StartCoroutine(CleanupRoutine());
    }

    private void SpawnDustCloud(Vector3 size, Vector3 pushDir)
    {
        GameObject psObj = new GameObject("WallBreakDust");
        psObj.transform.SetParent(transform, false);
        psObj.transform.rotation = Quaternion.LookRotation(pushDir);

        ParticleSystem ps = psObj.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.duration = 0.4f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.7f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 5.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.75f, 1.85f);
        main.startColor = new Color(0.72f, 0.68f, 0.60f, 0.55f);
        main.gravityModifier = 0.12f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = ps.emission;
        emission.rateOverTime = 0;
        emission.SetBursts(new ParticleSystem.Burst[] { new ParticleSystem.Burst(0f, 32) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 32f;
        shape.radius = Mathf.Max(0.4f, Mathf.Min(size.x, size.y) * 0.35f);

        var colOverLife = ps.colorOverLifetime;
        colOverLife.enabled = true;
        Gradient g = new Gradient();
        g.SetKeys(
            new GradientColorKey[] { new GradientColorKey(new Color(0.75f, 0.72f, 0.65f), 0f), new GradientColorKey(new Color(0.45f, 0.43f, 0.40f), 1f) },
            new GradientAlphaKey[] { new GradientAlphaKey(0.6f, 0f), new GradientAlphaKey(0.35f, 0.5f), new GradientAlphaKey(0f, 1f) }
        );
        colOverLife.color = new ParticleSystem.MinMaxGradient(g);

        var renderer = psObj.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = GetDustMaterial();
        ps.Play();
    }

    private IEnumerator CleanupRoutine()
    {
        yield return new WaitForSeconds(2.8f);

        float shrinkTime = 0.9f;
        float elapsed = 0f;
        Vector3[] startScales = new Vector3[m_Chunks.Count];
        for (int i = 0; i < m_Chunks.Count; i++)
        {
            if (m_Chunks[i] != null) startScales[i] = m_Chunks[i].localScale;
        }

        while (elapsed < shrinkTime)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / shrinkTime);
            for (int i = 0; i < m_Chunks.Count; i++)
            {
                if (m_Chunks[i] != null)
                {
                    m_Chunks[i].localScale = Vector3.Lerp(startScales[i], Vector3.zero, t);
                }
            }
            yield return null;
        }

        Destroy(gameObject);
    }
}
