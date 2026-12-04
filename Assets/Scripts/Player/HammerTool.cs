using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

public class HammerTool : EquipableItem
{
    [Header("References")]
    [Tooltip("Player camera for raycasting")]
    public Transform playerCamera;
    [Tooltip("The actual 3D model of the hammer in hand")]
    public GameObject hammerMesh;
    public Animator animator;

    [Header("Settings")]
    public float hitDistance = 4.0f;
    public int damage = 1;
    public float swingCooldown = 0.6f;
    
    [Header("Targeting")]
    [Tooltip("Layers to hit. EXCLUDE the player layer!")]
    public LayerMask hitMask = ~0;

    [Header("Animation Timings")]
    public float equipDelay = 0.1f;
    public float unequipDelay = 0.2f;

    [Header("Animator Layer Settings")]
    [Tooltip("Название слоя в Аниматоре, которым управляет этот предмет (например, Hammer Layer)")]
    public string animatorLayerName = "Hammer Layer";

    private float nextSwingTime = 0f;
    public bool isArmed { get; private set; } = false; 
    private bool isTransitioning = false;
    private Animator bodyAnimator;

    private Vector3 hammerRestLocalPos;
    private Quaternion hammerRestLocalRot;
    private bool hasSavedHammerRestPose = false;
    private Coroutine swingVisualCoroutine;

    private Animator ResolveBodyAnimator()
    {
        if (bodyAnimator != null && bodyAnimator.enabled && bodyAnimator.runtimeAnimatorController != null) return bodyAnimator;

        Transform root = transform.root;
        PlayerCamera cam = root.GetComponentInChildren<PlayerCamera>(true);
        Animator fallback = null;
        foreach (var a in root.GetComponentsInChildren<Animator>(true))
        {
            if (a == null || !a.enabled || a.runtimeAnimatorController == null) continue;
            if (a.GetComponentInParent<EquipableItem>() != null) continue;
            if (cam != null && a.transform.IsChildOf(cam.transform)) continue;
            if (a.isHuman || a.gameObject.name.IndexOf("Gansta", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                fallback = a;
                if (a.gameObject != root.gameObject)
                {
                    bodyAnimator = a;
                    return bodyAnimator;
                }
            }
        }
        bodyAnimator = fallback;
        return bodyAnimator;
    }

    private void SetHammerAnimatorState(bool armed)
    {
        if (animator != null && animator.enabled)
        {
            animator.SetBool("IsArmed", armed);
            int idx = animator.GetLayerIndex(animatorLayerName);
            if (idx != -1) animator.SetLayerWeight(idx, armed ? 1f : 0f);
        }

        Animator body = ResolveBodyAnimator();
        if (body != null && body != animator && body.enabled)
        {
            body.SetBool("IsArmed", armed);
            int idx = body.GetLayerIndex(animatorLayerName);
            if (idx != -1) body.SetLayerWeight(idx, armed ? 1f : 0f);
        }
    }

    private void TriggerHammerSwingAnimator(string triggerName)
    {
        if (animator != null && animator.enabled) animator.SetTrigger(triggerName);

        Animator body = ResolveBodyAnimator();
        if (body != null && body != animator && body.enabled)
        {
            body.SetTrigger(triggerName);
        }

        var netSync = GetComponentInParent<WildBunch.Networking.Players.NetworkItemSync>();
        if (netSync != null && netSync.isLocalPlayer)
        {
            netSync.NotifyLocalHammerSwing(triggerName == "Hit");
        }
    }

    private void Awake()
    {
        isArmed = false;
        if (hammerMesh != null)
        {
            hammerRestLocalPos = hammerMesh.transform.localPosition;
            hammerRestLocalRot = hammerMesh.transform.localRotation;
            hasSavedHammerRestPose = true;
            hammerMesh.SetActive(false);
        }
        SetHammerAnimatorState(false);
    }

    void Start()
    {
        if (!isArmed)
        {
            if (hammerMesh != null) hammerMesh.SetActive(false);
            SetHammerAnimatorState(false);
        }
        isTransitioning = false;
    }

    void ResetTransition() { isTransitioning = false; }

    void Update()
    {
        // Убрали старую логику Q и ЛКМ. Инвентарь теперь рулит!
    }

    public override void Equip()
    {
        isTransitioning = true;
        isArmed = true;
        
        SetHammerAnimatorState(true);
        
        if (hammerMesh != null) hammerMesh.SetActive(true); 
        
        StopAllCoroutines();
        if (isActiveAndEnabled) StartCoroutine(EquipRoutine());
        else isTransitioning = false;
    }

    public override void Unequip()
    {
        isArmed = false;
        isTransitioning = false;
        StopAllCoroutines();
        swingVisualCoroutine = null;
        if (hammerMesh != null)
        {
            if (hasSavedHammerRestPose)
            {
                hammerMesh.transform.localPosition = hammerRestLocalPos;
                hammerMesh.transform.localRotation = hammerRestLocalRot;
            }
            hammerMesh.SetActive(false);
        }
        SetHammerAnimatorState(false);
    }

    public override void PrimaryAction()
    {
        if (!isTransitioning && Time.time >= nextSwingTime)
        {
            Swing();
            nextSwingTime = Time.time + swingCooldown;
        }
    }

    IEnumerator EquipRoutine()
    {
        yield return new WaitForSeconds(equipDelay);
        isTransitioning = false;
        Debug.Log("[Hammer] Молот экипирован.");
    }

    IEnumerator UnequipRoutine()
    {
        yield return new WaitForSeconds(unequipDelay);
        if (hammerMesh != null) hammerMesh.SetActive(false); 
        
        if (animator != null)
        {
            int layerIndex = animator.GetLayerIndex(animatorLayerName);
            if (layerIndex != -1) animator.SetLayerWeight(layerIndex, 0f);
        }

        isTransitioning = false;
        Debug.Log("[Hammer] Молот убран.");
    }

    void Swing()
    {
        Transform cam = playerCamera != null ? playerCamera : (Camera.main != null ? Camera.main.transform : null);
        if (cam == null) return;

        RaycastHit hit;
        bool hasHit = Physics.Raycast(cam.position, cam.forward, out hit, hitDistance, hitMask);

        if (hammerMesh != null && hasSavedHammerRestPose && isActiveAndEnabled)
        {
            if (swingVisualCoroutine != null) StopCoroutine(swingVisualCoroutine);
            swingVisualCoroutine = StartCoroutine(ProceduralSwingRoutine(hasHit));
        }

        if (hasHit)
        {
            TriggerHammerSwingAnimator("Hit");

            DestructibleWall wall = hit.collider.GetComponentInParent<DestructibleWall>();
            if (wall != null)
            {
                wall.TakeDamage(damage);
                Debug.Log($"[Hammer] Нанесен урон {damage} по стене!");
            }

            VaultDoor vault = hit.collider.GetComponentInParent<VaultDoor>();
            if (vault != null)
            {
                vault.TakeDamage(damage);
                Debug.Log($"[Hammer] Нанесен силовой урон {damage} по сейфу!");
            }

            BreakableLight bulb = hit.collider.GetComponentInParent<BreakableLight>();
            if (bulb == null) bulb = hit.collider.GetComponentInChildren<BreakableLight>();

            if (bulb == null)
            {
                Collider[] nearby = Physics.OverlapSphere(hit.point, 0.75f);
                foreach (var c in nearby)
                {
                    BreakableLight cand = c.GetComponentInParent<BreakableLight>();
                    if (cand == null) cand = c.GetComponentInChildren<BreakableLight>();
                    if (cand != null && !cand.isBroken)
                    {
                        bulb = cand;
                        break;
                    }
                }
            }

            if (bulb == null)
            {
                for (int lIdx = 0; lIdx < BreakableLight.ActiveLights.Count; lIdx++)
                {
                    var bl = BreakableLight.ActiveLights[lIdx];
                    if (bl != null && !bl.isBroken && Vector3.Distance(bl.transform.position, hit.point) <= 0.85f)
                    {
                        bulb = bl;
                        break;
                    }
                }
            }

            if (bulb != null && !bulb.isBroken)
            {
                bulb.Break();
            }
        }
        else
        {
            TriggerHammerSwingAnimator("Miss");
        }
    }

    private IEnumerator ProceduralSwingRoutine(bool isHit)
    {
        Transform t = hammerMesh.transform;

        // 1. Замах назад и вверх (0.08с)
        Vector3 windupPos = hammerRestLocalPos + new Vector3(0.08f, 0.12f, -0.10f);
        Quaternion windupRot = hammerRestLocalRot * Quaternion.Euler(-38f, 18f, -15f);

        // 2. Резкий удар вперёд-вниз (0.09с)
        Vector3 strikePos = hammerRestLocalPos + new Vector3(-0.14f, -0.08f, isHit ? 0.22f : 0.30f);
        Quaternion strikeRot = hammerRestLocalRot * Quaternion.Euler(58f, -24f, 18f);

        float elapsed = 0f;
        float windupDur = 0.08f;
        while (elapsed < windupDur)
        {
            elapsed += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, elapsed / windupDur);
            t.localPosition = Vector3.Lerp(hammerRestLocalPos, windupPos, k);
            t.localRotation = Quaternion.Slerp(hammerRestLocalRot, windupRot, k);
            yield return null;
        }

        elapsed = 0f;
        float strikeDur = 0.09f;
        while (elapsed < strikeDur)
        {
            elapsed += Time.deltaTime;
            float k = elapsed / strikeDur;
            k = k * k; // ускорение к моменту удара
            t.localPosition = Vector3.Lerp(windupPos, strikePos, k);
            t.localRotation = Quaternion.Slerp(windupRot, strikeRot, k);
            yield return null;
        }

        // Небольшая пауза на ударе о стену для ощущения веса кувалды
        if (isHit)
        {
            yield return new WaitForSeconds(0.05f);
        }

        // 3. Плавный возврат в исходное положение (0.24с)
        elapsed = 0f;
        float recoverDur = 0.24f;
        while (elapsed < recoverDur)
        {
            elapsed += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, elapsed / recoverDur);
            t.localPosition = Vector3.Lerp(strikePos, hammerRestLocalPos, k);
            t.localRotation = Quaternion.Slerp(strikeRot, hammerRestLocalRot, k);
            yield return null;
        }

        t.localPosition = hammerRestLocalPos;
        t.localRotation = hammerRestLocalRot;
        swingVisualCoroutine = null;
    }
}
