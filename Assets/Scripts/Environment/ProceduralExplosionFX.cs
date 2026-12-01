using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Stylish comic-noir shader-driven explosion VFX (URP compatible, zero pink textures, zero ParticleSystem warnings).
/// </summary>
public class ProceduralExplosionFX : MonoBehaviour
{
    private static Shader s_ExplosionShader;
    private static Material s_ParticleMat;
    private static Texture2D s_RingTex;

    private struct FireballLayer
    {
        public Transform transform;
        public Material material;
        public bool usesCustomShader;
        public float delay;
        public float duration;
        public float startScale;
        public float endScale;
        public Vector3 driftVelocity;
    }

    private readonly List<FireballLayer> m_Fireballs = new List<FireballLayer>();
    private Transform m_ShockwaveRing;
    private Material m_ShockwaveMat;
    private Light m_FlashLight;
    private float m_Elapsed = 0f;
    private float m_TotalLifetime = 2.2f;

    public static ProceduralExplosionFX Spawn(Vector3 position, float scale = 1.0f)
    {
        GameObject root = new GameObject("ProceduralExplosionFX");
        root.transform.position = position;
        root.transform.localScale = Vector3.one * Mathf.Max(0.25f, scale);

        ProceduralExplosionFX fx = root.AddComponent<ProceduralExplosionFX>();
        fx.Initialize(position, scale);
        return fx;
    }

    private static Shader GetExplosionShader(out bool isCustom)
    {
        if (s_ExplosionShader == null)
        {
            s_ExplosionShader = Resources.Load<Shader>("Shaders/ComicExplosion");
            if (s_ExplosionShader == null)
            {
                s_ExplosionShader = Shader.Find("WildBunch/ComicExplosion");
            }
        }

        if (s_ExplosionShader != null && s_ExplosionShader.isSupported)
        {
            isCustom = true;
            return s_ExplosionShader;
        }

        isCustom = false;
        Shader fallback = Shader.Find("Universal Render Pipeline/Unlit");
        if (fallback == null) fallback = Shader.Find("Sprites/Default");
        return fallback;
    }

    private static Material GetParticleMaterial()
    {
        if (s_ParticleMat == null)
        {
            Shader sh = Shader.Find("Sprites/Default");
            s_ParticleMat = new Material(sh);
            s_ParticleMat.mainTexture = ProceduralWallBreakFX.GetSoftCircleTexture();
            s_ParticleMat.color = Color.white;
        }
        return s_ParticleMat;
    }

    private static Texture2D GetShockwaveRingTexture()
    {
        if (s_RingTex != null) return s_RingTex;
        const int size = 64;
        s_RingTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        s_RingTex.wrapMode = TextureWrapMode.Clamp;
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half + 0.5f) / half;
                float dy = (y - half + 0.5f) / half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float ring = Mathf.Clamp01(1f - Mathf.Abs(d - 0.78f) / 0.22f);
                s_RingTex.SetPixel(x, y, new Color(1f, 1f, 1f, ring * ring));
            }
        }
        s_RingTex.Apply();
        return s_RingTex;
    }

    private void Initialize(Vector3 worldPos, float scale)
    {
        Shader expShader = GetExplosionShader(out bool isCustom);

        // 1. Main central fireball + 4 turbulent secondary puffs
        AddFireball(expShader, isCustom, Vector3.up * 0.25f, 0.0f, 0.85f, 0.45f, 3.6f, new Vector3(0f, 1.3f, 0f));
        AddFireball(expShader, isCustom, new Vector3(0.55f, 0.35f, 0.35f), 0.04f, 0.95f, 0.3f, 2.5f, new Vector3(0.9f, 1.8f, 0.6f));
        AddFireball(expShader, isCustom, new Vector3(-0.5f, 0.4f, -0.35f), 0.07f, 0.95f, 0.3f, 2.4f, new Vector3(-0.8f, 1.6f, -0.5f));
        AddFireball(expShader, isCustom, new Vector3(0.25f, 0.7f, -0.5f), 0.10f, 1.05f, 0.25f, 2.2f, new Vector3(0.4f, 2.3f, -0.7f));
        AddFireball(expShader, isCustom, new Vector3(-0.35f, 0.65f, 0.45f), 0.12f, 1.05f, 0.25f, 2.1f, new Vector3(-0.5f, 2.1f, 0.8f));

        // 2. Ground shockwave ring (Quad facing up with soft ring texture on Sprites/Default)
        GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Quad);
        ring.name = "ShockwaveRing";
        Destroy(ring.GetComponent<Collider>());
        ring.transform.SetParent(transform, false);
        ring.transform.localPosition = new Vector3(0f, 0.08f, 0f);
        ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        ring.transform.localScale = Vector3.one * 0.8f;
        m_ShockwaveRing = ring.transform;

        m_ShockwaveMat = new Material(Shader.Find("Sprites/Default"));
        m_ShockwaveMat.mainTexture = GetShockwaveRingTexture();
        m_ShockwaveMat.color = new Color(1f, 0.78f, 0.25f, 0.9f);
        ring.GetComponent<Renderer>().sharedMaterial = m_ShockwaveMat;

        // 3. Dynamic point light flash
        GameObject lightObj = new GameObject("ExplosionFlashLight");
        lightObj.transform.SetParent(transform, false);
        lightObj.transform.localPosition = Vector3.up * 0.6f;
        m_FlashLight = lightObj.AddComponent<Light>();
        m_FlashLight.type = LightType.Point;
        m_FlashLight.color = new Color(1f, 0.62f, 0.18f);
        m_FlashLight.range = 14f * scale;
        m_FlashLight.intensity = 12f;
        m_FlashLight.shadows = LightShadows.None;

        // 4. Sparks + Smoke particle bursts (using Sprites/Default + soft circle texture)
        CreateSparksAndSmoke();

        // 5. Camera shake for nearby local player
        if (PlayerCamera.Instance != null)
        {
            float dist = Vector3.Distance(PlayerCamera.Instance.transform.position, worldPos);
            if (dist < 14f)
            {
                float strength = Mathf.Clamp01(1f - (dist / 14f)) * 4.5f;
                PlayerCamera.Instance.AddRecoil(strength, Random.Range(-strength * 0.5f, strength * 0.5f));
            }
        }
    }

    private void AddFireball(Shader sh, bool isCustom, Vector3 localOffset, float delay, float duration, float startScale, float endScale, Vector3 driftVel)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "Fireball";
        Destroy(sphere.GetComponent<Collider>());
        sphere.transform.SetParent(transform, false);
        sphere.transform.localPosition = localOffset;
        sphere.transform.localRotation = Random.rotation;
        sphere.transform.localScale = Vector3.one * startScale;

        Material mat = new Material(sh);
        if (isCustom)
        {
            mat.SetFloat("_Progress", 0f);
            mat.SetFloat("_NoiseScale", Random.Range(2.6f, 4.0f));
        }
        else
        {
            mat.color = new Color(1f, 0.82f, 0.25f, 1f);
        }
        sphere.GetComponent<Renderer>().sharedMaterial = mat;

        if (delay > 0f) sphere.SetActive(false);

        m_Fireballs.Add(new FireballLayer
        {
            transform = sphere.transform,
            material = mat,
            usesCustomShader = isCustom,
            delay = delay,
            duration = duration,
            startScale = startScale,
            endScale = endScale,
            driftVelocity = driftVel
        });
    }

    private void CreateSparksAndSmoke()
    {
        // Hot sparks
        GameObject psObj = new GameObject("ExplosionSparks");
        psObj.transform.SetParent(transform, false);
        psObj.transform.localPosition = Vector3.up * 0.3f;

        ParticleSystem ps = psObj.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.duration = 0.5f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.15f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.32f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.4f), new Color(1f, 0.35f, 0.05f));
        main.gravityModifier = 1.4f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = ps.emission;
        emission.rateOverTime = 0;
        emission.SetBursts(new ParticleSystem.Burst[] { new ParticleSystem.Burst(0f, 40) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.35f;

        var renderer = psObj.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = GetParticleMaterial();
        ps.Play();

        // Dark smoke cloud
        GameObject smokeObj = new GameObject("ExplosionSmoke");
        smokeObj.transform.SetParent(transform, false);
        smokeObj.transform.localPosition = Vector3.up * 0.5f;

        ParticleSystem smokePs = smokeObj.AddComponent<ParticleSystem>();
        smokePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var smMain = smokePs.main;
        smMain.playOnAwake = false;
        smMain.duration = 0.6f;
        smMain.loop = false;
        smMain.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 2.0f);
        smMain.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 3.6f);
        smMain.startSize = new ParticleSystem.MinMaxCurve(1.1f, 2.4f);
        smMain.startColor = new Color(0.16f, 0.15f, 0.14f, 0.72f);
        smMain.gravityModifier = -0.25f;
        smMain.simulationSpace = ParticleSystemSimulationSpace.World;

        var smEm = smokePs.emission;
        smEm.rateOverTime = 0;
        smEm.SetBursts(new ParticleSystem.Burst[] { new ParticleSystem.Burst(0.05f, 18) });

        var smShape = smokePs.shape;
        smShape.shapeType = ParticleSystemShapeType.Sphere;
        smShape.radius = 0.7f;

        var smCol = smokePs.colorOverLifetime;
        smCol.enabled = true;
        Gradient sg = new Gradient();
        sg.SetKeys(
            new GradientColorKey[] { new GradientColorKey(new Color(0.25f, 0.22f, 0.2f), 0f), new GradientColorKey(new Color(0.1f, 0.1f, 0.1f), 1f) },
            new GradientAlphaKey[] { new GradientAlphaKey(0.75f, 0f), new GradientAlphaKey(0.45f, 0.5f), new GradientAlphaKey(0f, 1f) }
        );
        smCol.color = new ParticleSystem.MinMaxGradient(sg);

        var smRend = smokeObj.GetComponent<ParticleSystemRenderer>();
        smRend.sharedMaterial = GetParticleMaterial();
        smokePs.Play();
    }

    private void Update()
    {
        m_Elapsed += Time.deltaTime;

        for (int i = 0; i < m_Fireballs.Count; i++)
        {
            var fb = m_Fireballs[i];
            if (fb.transform == null) continue;

            float localTime = m_Elapsed - fb.delay;
            if (localTime < 0f) continue;

            if (!fb.transform.gameObject.activeSelf && localTime < fb.duration)
            {
                fb.transform.gameObject.SetActive(true);
            }

            float t = Mathf.Clamp01(localTime / fb.duration);
            if (t >= 1f)
            {
                fb.transform.gameObject.SetActive(false);
                continue;
            }

            float easeOut = 1f - Mathf.Pow(1f - t, 3f);
            float currentScale = Mathf.Lerp(fb.startScale, fb.endScale, easeOut);
            fb.transform.localScale = Vector3.one * currentScale;
            fb.transform.localPosition += fb.driftVelocity * (Time.deltaTime * (1f - t * 0.7f));

            if (fb.material != null)
            {
                if (fb.usesCustomShader)
                {
                    fb.material.SetFloat("_Progress", t);
                }
                else
                {
                    Color c = t < 0.4f
                        ? Color.Lerp(new Color(1f, 0.95f, 0.6f), new Color(1f, 0.38f, 0.05f), t / 0.4f)
                        : Color.Lerp(new Color(1f, 0.38f, 0.05f), new Color(0.14f, 0.12f, 0.12f), (t - 0.4f) / 0.6f);
                    fb.material.color = c;
                }
            }
        }

        if (m_ShockwaveRing != null)
        {
            float ringT = Mathf.Clamp01(m_Elapsed / 0.38f);
            if (ringT >= 1f)
            {
                m_ShockwaveRing.gameObject.SetActive(false);
            }
            else
            {
                float r = Mathf.Lerp(0.8f, 8.5f, 1f - Mathf.Pow(1f - ringT, 2f));
                m_ShockwaveRing.localScale = new Vector3(r, r, 1f);
                if (m_ShockwaveMat != null)
                {
                    m_ShockwaveMat.color = new Color(1f, 0.78f, 0.25f, (1f - ringT) * 0.85f);
                }
            }
        }

        if (m_FlashLight != null)
        {
            float lightT = Mathf.Clamp01(m_Elapsed / 0.42f);
            m_FlashLight.intensity = Mathf.Lerp(12f, 0f, lightT * lightT);
        }

        if (m_Elapsed >= m_TotalLifetime)
        {
            Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        foreach (var fb in m_Fireballs)
        {
            if (fb.material != null) Destroy(fb.material);
        }
        if (m_ShockwaveMat != null) Destroy(m_ShockwaveMat);
    }
}
