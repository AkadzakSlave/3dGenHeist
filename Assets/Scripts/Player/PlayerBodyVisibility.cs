using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class PlayerBodyVisibility : MonoBehaviour
{
    [Header("Perspective Settings")]
    [Tooltip("Если true — локальный игрок: тело отбрасывает тень, но скрыто из вида камеры. Если false — сторонний игрок: тело видно со всеми анимациями.")]
    public bool isLocalPlayer = true;

    [Header("Exclusions")]
    [Tooltip("Контейнер предметов в руках (от первого лица), которые всегда должны быть видимы локальному игроку")]
    public Transform itemsInHandRoot;

    private readonly List<Renderer> bodyRenderers = new List<Renderer>();

    private void Awake()
    {
        CacheAndApply();
    }

    private void Start()
    {
        CacheAndApply();
    }

    public void SetLocalPlayer(bool isLocal)
    {
        isLocalPlayer = isLocal;
        ApplyVisibility();
    }

    public void CacheAndApply()
    {
        if (itemsInHandRoot == null)
        {
            var pi = GetComponent<PlayerInteraction>();
            if (pi != null && pi.itemHolderRoot != null)
            {
                itemsInHandRoot = pi.itemHolderRoot;
            }
            if (itemsInHandRoot == null)
            {
                itemsInHandRoot = transform.Find("ItemsInHand");
            }
        }

        bodyRenderers.Clear();
        Renderer[] allRenderers = GetComponentsInChildren<Renderer>(true);

        PlayerInventory inv = GetComponent<PlayerInventory>();
        if (inv == null) inv = PlayerInventory.Instance;

        foreach (var rend in allRenderers)
        {
            if (rend == null) continue;

            bool isItem = false;

            // Исключаем предметы от 1-го лица
            if (itemsInHandRoot != null && rend.transform.IsChildOf(itemsInHandRoot))
            {
                isItem = true;
            }

            // Исключаем любые предметы из инвентаря
            if (!isItem && inv != null && inv.allPossibleItems != null)
            {
                foreach (var item in inv.allPossibleItems)
                {
                    if (item != null && rend.transform.IsChildOf(item.transform))
                    {
                        isItem = true;
                        break;
                    }
                }
            }

            if (isItem)
            {
                // Предметы от первого лица ВСЕГДА должны быть видимы камере и отбрасывать тени
                rend.shadowCastingMode = ShadowCastingMode.On;
                continue;
            }

            bodyRenderers.Add(rend);
        }

        ApplyVisibility();
    }

    public void ApplyVisibility()
    {
        ShadowCastingMode targetMode = isLocalPlayer ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;

        foreach (var rend in bodyRenderers)
        {
            if (rend != null)
            {
                rend.shadowCastingMode = targetMode;
            }
        }
    }
}
