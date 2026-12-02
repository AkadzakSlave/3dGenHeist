using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using FMODUnity;
using FMOD.Studio;

public class DestructibleWall : MonoBehaviour
{
    public int maxHits = 3;
    private int currentHits = 0;
    private bool isDestroyed = false;
    
    [Header("FMOD")]
    public EventReference wallHitEvent;

    [Header("Visual Effects")]
    [Tooltip("Префаб анимации разрушения стены (если пусто, подгружается Resources/FX/BreakDownFX)")]
    public GameObject breakAnimationPrefab;

    [Tooltip("Локальная ось, в которую вылетают осколки в анимации Wall.fbx (обычно Forward (0,0,1) или Right (1,0,0)). При ударе с обратной стороны модель автоматически развернётся на 180°.")]
    public Vector3 animationBreakLocalDirection = Vector3.forward;

    [Tooltip("Оставлять раму стены с дыркой, убирая только упавшие осколки после анимации")]
    public bool keepWallFrameAfterBreak = true;

    [Tooltip("Задержка после окончания анимации перед исчезновением осколков (сек)")]
    public float debrisFadeDelay = 0.6f;

    [Tooltip("Длительность плавного исчезновения осколков (сек)")]
    public float debrisFadeDuration = 0.5f;
    
    [Header("Cooldown Settings")]
    [Tooltip("Минимальная задержка между ударами кувалды (синхронизировано со скоростью взмаха молота)")]
    public float hitCooldown = 0.5f;
    private float lastHitTime = -1f;

    private Animator embeddedAnimator;
    private readonly Dictionary<Transform, Vector3> initialBonePositions = new Dictionary<Transform, Vector3>();

    private void Awake()
    {
        InitEmbeddedAnimatorAtRest();
    }

    private void Start()
    {
        if (!isDestroyed)
        {
            InitEmbeddedAnimatorAtRest();
        }
    }

    private void InitEmbeddedAnimatorAtRest()
    {
        if (embeddedAnimator == null)
        {
            embeddedAnimator = GetComponentInChildren<Animator>(true);
        }
        if (embeddedAnimator == null) return;

        if (embeddedAnimator.runtimeAnimatorController == null)
        {
            RuntimeAnimatorController fallbackCtrl = Resources.Load<RuntimeAnimatorController>("FX/BreakDownFX");
            if (fallbackCtrl != null)
            {
                embeddedAnimator.runtimeAnimatorController = fallbackCtrl;
            }
        }

        embeddedAnimator.applyRootMotion = false;
        embeddedAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        if (embeddedAnimator.runtimeAnimatorController != null && embeddedAnimator.runtimeAnimatorController.animationClips.Length > 0)
        {
            // Принудительно сбрасываем кости на 0-й кадр (идеально ровная стена) и выключаем Animator до момента разрушения,
            // чтобы при лагах генерации уровня анимация гарантированно не успела прокрутиться вперёд
            embeddedAnimator.enabled = true;
            embeddedAnimator.Rebind();
            embeddedAnimator.Play(0, 0, 0f);
            embeddedAnimator.Update(0f);
            embeddedAnimator.speed = 0f;
            embeddedAnimator.enabled = false;

            if (initialBonePositions.Count == 0)
            {
                foreach (Transform t in embeddedAnimator.GetComponentsInChildren<Transform>(true))
                {
                    if (t != embeddedAnimator.transform)
                    {
                        initialBonePositions[t] = t.localPosition;
                    }
                }
            }
        }
    }

    public void TakeDamage(int damage)
    {
        // Защита от ударов после разрушения
        if (isDestroyed) return;

        // В мультиплеере клиент перенаправляет запрос на авторитетный сервер
        if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            if (WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.CmdDamageWallAtPosition(transform.position, damage);
            }
            return;
        }

        bool isExplosive = damage >= maxHits;
        
        // Защита от спама ударов кувалды (взрывы динамита проходят без кулдауна)
        if (!isExplosive && Time.time - lastHitTime < hitCooldown)
        {
            return;
        }
        
        lastHitTime = Time.time;
        int damageApplied = Mathf.Max(1, damage);
        currentHits += damageApplied;
        Debug.Log($"[Wall] Удар по стене (+{damageApplied} урона, всего {currentHits}/{maxHits}) в {Time.time:F2}");
        
        // Создаём и запускаем звук
        EventInstance hitInstance = RuntimeManager.CreateInstance(wallHitEvent);
        RuntimeManager.AttachInstanceToGameObject(hitInstance, gameObject);
        hitInstance.setParameterByName("HitNumber", currentHits);
        hitInstance.start();
        hitInstance.release();

        // Оповещаем охрану поблизости об ударах кувалдой по стене
        if (EnemyManager.Instance != null)
        {
            EnemyManager.Instance.NotifyNoise(transform.position, 20f);
        }
        
        if (currentHits >= maxHits)
        {
            BreakWall();

            if (Mirror.NetworkServer.active && WildBunch.Networking.World.NetworkWorldState.Instance != null)
            {
                WildBunch.Networking.World.NetworkWorldState.Instance.RpcBreakWallAtPosition(transform.position);
            }
        }
    }
    
    public void BreakWall()
    {
        if (isDestroyed) return;
        isDestroyed = true;

        // Громкий грохот разрушения стены поднимает тревогу у всех охранников сектора
        if (EnemyManager.Instance != null)
        {
            EnemyManager.Instance.NotifyNoise(transform.position, 35f);
        }
        
        // ЗАПУСК ОГРАБЛЕНИЯ: Таймер, Сирены, Полиция
        if (GameManager.Instance != null)
        {
            GameManager.Instance.StartHeist();
        }

        // Если внутри префаба стены уже есть встроенная анимированная модель (Wall.fbx) — запускаем её анимацию на месте
        if (embeddedAnimator == null)
        {
            embeddedAnimator = GetComponentInChildren<Animator>(true);
            if (embeddedAnimator != null && embeddedAnimator.runtimeAnimatorController == null)
            {
                embeddedAnimator.runtimeAnimatorController = Resources.Load<RuntimeAnimatorController>("FX/BreakDownFX");
            }
        }

        if (embeddedAnimator != null &&
            embeddedAnimator.runtimeAnimatorController != null &&
            embeddedAnimator.runtimeAnimatorController.animationClips.Length > 0)
        {
            // Сразу отключаем коллайдеры, чтобы игроки и враги могли проходить сквозь пролом
            foreach (var col in GetComponentsInChildren<Collider>(true))
            {
                col.enabled = false;
            }

            foreach (var navObs in GetComponentsInChildren<UnityEngine.AI.NavMeshObstacle>(true))
            {
                navObs.enabled = false;
            }

            // Автоматически разворачиваем модель стены на 180° вокруг Y, если игрок ударил с обратной стороны,
            // чтобы осколки всегда вылетали ОТ удара, а не в лицо игроку
            OrientWallAwayFromImpact(embeddedAnimator.transform);

            embeddedAnimator.gameObject.SetActive(true);
            embeddedAnimator.enabled = true;
            embeddedAnimator.applyRootMotion = false;
            embeddedAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            embeddedAnimator.speed = 1f;
            embeddedAnimator.Play(0, 0, 0f);

            float clipLen = embeddedAnimator.runtimeAnimatorController.animationClips[0].length;
            if (keepWallFrameAfterBreak)
            {
                StartCoroutine(FreezeFrameAndVanishDebrisRoutine(Mathf.Max(0.2f, clipLen)));
            }
            else
            {
                Destroy(gameObject, Mathf.Max(1.0f, clipLen) + 0.35f);
            }
            return;
        }

        // Запасной вариант: спавним внешний префаб FX/BreakDownFX или процедурные обломки
        GameObject fxPrefab = breakAnimationPrefab != null ? breakAnimationPrefab : Resources.Load<GameObject>("FX/BreakDownFX");
        bool hasValidFbxAnim = false;
        if (fxPrefab != null)
        {
            Animator fxAnim = fxPrefab.GetComponentInChildren<Animator>(true);
            if (fxAnim != null && fxAnim.runtimeAnimatorController != null && fxAnim.runtimeAnimatorController.animationClips.Length > 0)
            {
                hasValidFbxAnim = true;
            }
        }

        if (hasValidFbxAnim)
        {
            GameObject fxObj = Instantiate(fxPrefab, transform.position, transform.rotation);
            // Отключаем коллайдеры на анимации разрушения, чтобы игроки сразу могли пройти сквозь пролом
            foreach (var col in fxObj.GetComponentsInChildren<Collider>(true))
            {
                col.enabled = false;
            }
        }
        else
        {
            Renderer wallRend = GetComponentInChildren<Renderer>();
            Material wallMat = wallRend != null ? wallRend.sharedMaterial : null;
            Vector3 wallSize = wallRend != null ? wallRend.bounds.size : new Vector3(2.2f, 2.6f, 0.5f);
            Vector3 wallCenter = wallRend != null ? wallRend.bounds.center : transform.position;

            // Вычисляем направление удара от ближайшего игрока/камеры в сторону стены
            Vector3 impactDir = transform.forward;
            PlayerMovement[] players = FindObjectsByType<PlayerMovement>();
            float minDist = float.MaxValue;
            foreach (var pm in players)
            {
                if (pm == null) continue;
                float d = Vector3.Distance(pm.transform.position, wallCenter);
                if (d < minDist)
                {
                    minDist = d;
                    impactDir = (wallCenter - pm.transform.position).normalized;
                }
            }
            if (minDist == float.MaxValue && Camera.main != null)
            {
                impactDir = (wallCenter - Camera.main.transform.position).normalized;
            }

            ProceduralWallBreakFX.Spawn(wallCenter, transform.rotation, wallSize, wallMat, impactDir);
        }

        Destroy(gameObject);
    }

    private Vector3 ComputeImpactDirection()
    {
        Vector3 wallCenter = transform.position;
        Vector3 impactDir = transform.forward;
        PlayerMovement[] players = FindObjectsByType<PlayerMovement>();
        float minDist = float.MaxValue;
        foreach (var pm in players)
        {
            if (pm == null) continue;
            float d = Vector3.Distance(pm.transform.position, wallCenter);
            if (d < minDist)
            {
                minDist = d;
                impactDir = wallCenter - pm.transform.position;
            }
        }

        if (minDist == float.MaxValue && Camera.main != null)
        {
            impactDir = wallCenter - Camera.main.transform.position;
        }

        impactDir.y = 0f;
        return impactDir.sqrMagnitude > 0.0001f ? impactDir.normalized : transform.forward;
    }

    private void OrientWallAwayFromImpact(Transform visualRoot)
    {
        if (visualRoot == null || animationBreakLocalDirection.sqrMagnitude < 0.0001f) return;

        Vector3 impactDir = ComputeImpactDirection();
        Vector3 animWorldDir = visualRoot.TransformDirection(animationBreakLocalDirection);
        animWorldDir.y = 0f;
        if (animWorldDir.sqrMagnitude < 0.0001f) return;

        if (Vector3.Dot(animWorldDir.normalized, impactDir) < 0f)
        {
            visualRoot.Rotate(0f, 180f, 0f, Space.Self);
        }
    }

    private IEnumerator FreezeFrameAndVanishDebrisRoutine(float clipLength)
    {
        // Ждём до самого конца клипа (чуть меньше 100%, чтобы не успел перескочить на 0-й кадр при Loop)
        float waitTime = Mathf.Max(0.05f, clipLength - 0.03f);
        yield return new WaitForSeconds(waitTime);

        if (embeddedAnimator == null) yield break;

        // Фиксируем анимацию на последнем кадре, чтобы стена с дыркой осталась навсегда
        embeddedAnimator.Play(0, 0, 0.99f);
        embeddedAnimator.Update(0f);
        embeddedAnimator.speed = 0f;
        embeddedAnimator.enabled = false;

        if (debrisFadeDelay > 0f)
        {
            yield return new WaitForSeconds(debrisFadeDelay);
        }

        // Определяем все кости/части, которые сдвинулись за время анимации (это и есть вылетевшие осколки)
        var movedParts = new List<Transform>();
        var startScales = new List<Vector3>();

        foreach (var kv in initialBonePositions)
        {
            Transform t = kv.Key;
            if (t == null) continue;

            // Пропускаем корневую арматуру/объекты с SkinnedMeshRenderer (у них смещаются кости, а не сам меш)
            if (t.GetComponent<SkinnedMeshRenderer>() != null) continue;

            float movedDist = Vector3.Distance(kv.Value, t.localPosition);
            if (movedDist > 0.05f)
            {
                movedParts.Add(t);
                startScales.Add(t.localScale);
            }
        }

        // Плавно уменьшаем только осколки до 0 — рама стены с проходом остаётся нетронутой
        float duration = Mathf.Max(0.05f, debrisFadeDuration);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float k = 1f - Mathf.Clamp01(elapsed / duration);
            for (int i = 0; i < movedParts.Count; i++)
            {
                if (movedParts[i] != null)
                {
                    movedParts[i].localScale = startScales[i] * k;
                }
            }
            yield return null;
        }

        for (int i = 0; i < movedParts.Count; i++)
        {
            if (movedParts[i] != null)
            {
                movedParts[i].localScale = Vector3.zero;
            }
        }
    }

    private void OnDrawGizmosSelected()
    {
        Transform visual = embeddedAnimator != null ? embeddedAnimator.transform : transform;
        Vector3 dir = visual.TransformDirection(animationBreakLocalDirection);
        if (dir.sqrMagnitude < 0.0001f) dir = transform.forward;
        dir.Normalize();

        Vector3 start = transform.position + Vector3.up * 1.2f;
        Vector3 end = start + dir * 2.0f;

        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(start, end);
        Gizmos.DrawSphere(end, 0.12f);
    }
}
