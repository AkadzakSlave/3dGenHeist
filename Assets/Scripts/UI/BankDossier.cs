using UnityEngine;
using TMPro;
using System.Collections.Generic;

public class BankDossier : MonoBehaviour, IInteractable
{
    [Header("Data")]
    public int dossierNumber = 1;
    public string bankName;
    public int difficultyLevel;
    public int timeLimit;
    public int minRooms;
    public int maxRooms;
    public int estimatedMinLoot;
    public int estimatedMaxLoot;

    [Header("UI Display (Legacy & World-Space Paper)")]
    public TextMeshProUGUI headerText;       // "ДОСЬЕ №1"
    public TextMeshProUGUI nameText;         // Название банка
    public TextMeshProUGUI infoText;         // Сводный текст (legacy fallback)
    public TextMeshProUGUI difficultyText;   // "СЛОЖНОСТЬ: ★★★☆☆"
    public TextMeshProUGUI timeText;         // "ВРЕМЯ: 05:00"
    public TextMeshProUGUI roomsText;        // "КОМНАТ: 4-6"
    public TextMeshProUGUI lootText;         // "КУШ: ~$4,500 - $9,500"

    [Header("Physical Visuals (MIMESIS Style)")]
    public Transform paperVisualRoot;        // Дочерний визуал листа (поднимается при наведении)
    public GameObject selectionVisual;       // Подсветка / рамка выбора
    public GameObject stampVisual;           // Красный штамп "ВЫБРАНО"
    public GameObject hoverHighlight;        // Подсветка при наведении прицела

    [Header("Hover & Stamp Animation")]
    public float hoverLiftHeight = 0.028f;
    public float selectedLiftHeight = 0.012f;
    public float hoverTiltAngle = 6f;
    public float animSmoothSpeed = 12f;
    [Tooltip("Показывать чёткую 2D-карточку досье сбоку экрана при наведении (не зависит от 3D-шейдера/обводки)")]
    public bool showHoverInspectCard = true;

    [Header("Optional Audio")]
    public AudioSource audioSource;
    public AudioClip hoverClip;
    public AudioClip selectClip;

    private bool isSelected = false;
    private float lastHoverTime = -10f;
    private bool wasHovered = false;
    private Vector3 baseVisualLocalPos;
    private Quaternion baseVisualLocalRot;
    private bool baseTransformCaptured = false;
    private Vector3 stampBaseScale = Vector3.one;
    private float stampPunchProgress = 1f;

    // Кэш стилей для чёткой Hover-карточки (OnGUI)
    private static Texture2D s_PaperBgTex;
    private static Texture2D s_BorderTex;
    private static Texture2D s_StampBgTex;
    private static GUIStyle s_HeaderStyle;
    private static GUIStyle s_TitleStyle;
    private static GUIStyle s_RowStyle;
    private static GUIStyle s_LootStyle;
    private static GUIStyle s_StampStyle;
    private static GUIStyle s_HintStyle;

    private void Awake()
    {
        CaptureBaseTransforms();
        if (hoverHighlight != null) hoverHighlight.SetActive(false);
        if (stampVisual != null) stampVisual.SetActive(isSelected);
        if (selectionVisual != null) selectionVisual.SetActive(isSelected);
    }

    private void CaptureBaseTransforms()
    {
        if (baseTransformCaptured) return;
        if (paperVisualRoot != null)
        {
            baseVisualLocalPos = paperVisualRoot.localPosition;
            baseVisualLocalRot = paperVisualRoot.localRotation;
        }
        if (stampVisual != null)
        {
            stampBaseScale = stampVisual.transform.localScale;
        }
        baseTransformCaptured = true;
    }

    private void Update()
    {
        bool isHovered = (Time.time - lastHoverTime) < 0.12f;

        if (isHovered != wasHovered)
        {
            wasHovered = isHovered;
            if (hoverHighlight != null) hoverHighlight.SetActive(isHovered);
            if (isHovered && audioSource != null && hoverClip != null)
            {
                audioSource.PlayOneShot(hoverClip, 0.45f);
            }
        }

        if (paperVisualRoot != null && baseTransformCaptured)
        {
            float targetLift = isHovered ? hoverLiftHeight : (isSelected ? selectedLiftHeight : 0f);
            Vector3 targetPos = baseVisualLocalPos + Vector3.up * targetLift;
            Quaternion targetRot = isHovered
                ? baseVisualLocalRot * Quaternion.Euler(-hoverTiltAngle, 0f, 0f)
                : baseVisualLocalRot;

            float t = 1f - Mathf.Exp(-animSmoothSpeed * Time.deltaTime);
            paperVisualRoot.localPosition = Vector3.Lerp(paperVisualRoot.localPosition, targetPos, t);
            paperVisualRoot.localRotation = Quaternion.Slerp(paperVisualRoot.localRotation, targetRot, t);
        }

        if (stampVisual != null && stampVisual.activeSelf && stampPunchProgress < 1f)
        {
            stampPunchProgress = Mathf.Min(1f, stampPunchProgress + Time.deltaTime * 7f);
            // Эффект удара печати: сначала чуть крупнее (1.45x), затем резко садится в 1.0x
            float easeOut = 1f - Mathf.Pow(1f - stampPunchProgress, 3f);
            float scaleMult = Mathf.Lerp(1.45f, 1f, easeOut);
            stampVisual.transform.localScale = stampBaseScale * scaleMult;
        }
    }

    public void Setup(CityConfig city, DifficultyDatabase db, List<string> namesPool)
    {
        // 1. Рандомим сложность из диапазона города
        difficultyLevel = Random.Range(city.minDifficulty, city.maxDifficulty + 1);
        
        // 2. Получаем данные из базы сложностей
        DifficultyPreset preset = db.GetDifficulty(difficultyLevel);
        
        // 3. Рандомим имя и статы
        bankName = namesPool[Random.Range(0, namesPool.Count)];
        timeLimit = preset.GetRandomTimer();
        minRooms = preset.minRooms;
        maxRooms = preset.maxRooms;

        // Расчет предварительной стоимости лута до генерации (с учетом ~8-11 предметов на комнату)
        int avgLootVal = 250;
        int minItemsPerRoom = 8;
        int maxItemsPerRoom = 11;
        estimatedMinLoot = Mathf.RoundToInt(minRooms * minItemsPerRoom * avgLootVal * 0.85f);
        estimatedMaxLoot = Mathf.RoundToInt(maxRooms * maxItemsPerRoom * avgLootVal * 1.15f);

        RefreshVisuals();
        Deselect();
    }

    public void RefreshVisuals()
    {
        string formattedTime = $"{(timeLimit / 60):00}:{(timeLimit % 60):00}";

        if (headerText != null)
            headerText.text = $"ДОСЬЕ №{dossierNumber}";

        if (nameText != null)
            nameText.text = string.IsNullOrEmpty(bankName) ? "ОЖИДАНИЕ КОНТРАКТА..." : bankName.ToUpperInvariant();

        if (difficultyText != null)
            difficultyText.text = $"Сложность: {difficultyLevel} / 10";

        if (timeText != null)
            timeText.text = $"Время: {formattedTime}";

        if (roomsText != null)
            roomsText.text = $"Комнаты: {minRooms}-{maxRooms}";

        if (lootText != null)
            lootText.text = $"Оценка куша: ~${estimatedMinLoot:N0} - ${estimatedMaxLoot:N0}";

        if (infoText != null)
        {
            infoText.text = $"Сложность: {difficultyLevel}\nВремя: {formattedTime}\nКомнаты: {minRooms}-{maxRooms}\nКуш: ~${estimatedMinLoot}-${estimatedMaxLoot}";
        }
    }

    public void Interact()
    {
        if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            if (HeistUI.Instance != null)
            {
                HeistUI.Instance.ShowNotification("Только хост может выбирать досье!", new Color(1f, 0.75f, 0.2f, 1f));
            }
            return;
        }

        if (GameManager.Instance != null)
        {
            GameManager.Instance.SelectDossier(this);
        }
    }

    public string GetInteractText()
    {
        lastHoverTime = Time.time;

        string displayName = string.IsNullOrEmpty(bankName) ? $"Досье №{dossierNumber}" : bankName;
        if (Mirror.NetworkClient.active && !Mirror.NetworkServer.active)
        {
            return isSelected
                ? $"[ВЫБРАНО ХОСТОМ] {displayName}"
                : $"{displayName} | Сложн. {difficultyLevel} (Выбирает хост)";
        }

        return isSelected
            ? $"[ВЫБРАНО] {displayName} — идите к двери выезда"
            : $"Выбрать досье: {displayName} (Сложн. {difficultyLevel}, ~${estimatedMinLoot}-${estimatedMaxLoot})";
    }

    public void Select()
    {
        CaptureBaseTransforms();
        isSelected = true;
        if (selectionVisual != null) selectionVisual.SetActive(true);
        if (stampVisual != null)
        {
            stampVisual.SetActive(true);
            stampPunchProgress = 0f;
            stampVisual.transform.localScale = stampBaseScale * 1.45f;
        }
        if (audioSource != null && selectClip != null)
        {
            audioSource.PlayOneShot(selectClip, 0.8f);
        }
    }

    public void Deselect()
    {
        isSelected = false;
        if (selectionVisual != null) selectionVisual.SetActive(false);
        if (stampVisual != null) stampVisual.SetActive(false);
    }

    private void OnGUI()
    {
        if (!showHoverInspectCard || !wasHovered) return;
        if (PlayerCamera.IsHudHiddenForRecording) return;
        if (DossierSelectionUI.Instance != null && DossierSelectionUI.Instance.IsDossierOpen) return;

        EnsureHoverCardStyles();

        float cardW = Mathf.Clamp(Screen.width * 0.23f, 290f, 380f);
        float cardH = isSelected ? 275f : 245f;
        float x = Screen.width - cardW - 36f;
        float y = (Screen.height - cardH) * 0.5f;

        Rect borderRect = new Rect(x - 3f, y - 3f, cardW + 6f, cardH + 6f);
        Rect cardRect = new Rect(x, y, cardW, cardH);

        GUI.DrawTexture(borderRect, s_BorderTex);
        GUI.DrawTexture(cardRect, s_PaperBgTex);

        float pad = 18f;
        float curY = y + 14f;
        float innerW = cardW - pad * 2f;

        GUI.Label(new Rect(x + pad, curY, innerW, 24f), $"ДОСЬЕ №{dossierNumber}", s_HeaderStyle);
        curY += 26f;

        string title = string.IsNullOrEmpty(bankName) ? "ОЖИДАНИЕ КОНТРАКТА" : bankName.ToUpperInvariant();
        GUI.Label(new Rect(x + pad, curY, innerW, 44f), title, s_TitleStyle);
        curY += 48f;

        string formattedTime = $"{(timeLimit / 60):00}:{(timeLimit % 60):00}";
        GUI.Label(new Rect(x + pad, curY, innerW, 24f), $"Сложность:  {difficultyLevel} / 10", s_RowStyle);
        curY += 26f;
        GUI.Label(new Rect(x + pad, curY, innerW, 24f), $"Время на дело:  {formattedTime}", s_RowStyle);
        curY += 26f;
        GUI.Label(new Rect(x + pad, curY, innerW, 24f), $"Комнаты:  {minRooms} – {maxRooms}", s_RowStyle);
        curY += 26f;
        GUI.Label(new Rect(x + pad, curY, innerW, 26f), $"Оценка куша:  ~${estimatedMinLoot:N0} – ${estimatedMaxLoot:N0}", s_LootStyle);
        curY += 32f;

        if (isSelected)
        {
            Rect stampRect = new Rect(x + pad + 20f, curY, innerW - 40f, 32f);
            GUI.DrawTexture(stampRect, s_StampBgTex);
            GUI.Label(stampRect, "ВЫБРАНО", s_StampStyle);
            curY += 38f;
        }

        bool isClientOnly = Mirror.NetworkClient.active && !Mirror.NetworkServer.active;
        string hint = isClientOnly
            ? "Выбор цели доступен только хосту"
            : (isSelected ? "Цель подтверждена — идите к двери выезда" : "[E] Поставить штамп и выбрать досье");
        GUI.Label(new Rect(x + pad, y + cardH - 28f, innerW, 22f), hint, s_HintStyle);
    }

    private static void EnsureHoverCardStyles()
    {
        if (s_PaperBgTex == null)
        {
            s_PaperBgTex = MakeSolidTex(new Color(0.93f, 0.88f, 0.76f, 0.96f));
            s_BorderTex = MakeSolidTex(new Color(0.28f, 0.18f, 0.10f, 0.98f));
            s_StampBgTex = MakeSolidTex(new Color(0.78f, 0.12f, 0.12f, 0.18f));
        }
        if (s_HeaderStyle == null)
        {
            s_HeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            s_HeaderStyle.normal.textColor = new Color(0.36f, 0.22f, 0.12f, 1f);

            s_TitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 19,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true
            };
            s_TitleStyle.normal.textColor = new Color(0.10f, 0.07f, 0.05f, 1f);

            s_RowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft
            };
            s_RowStyle.normal.textColor = new Color(0.14f, 0.10f, 0.07f, 1f);

            s_LootStyle = new GUIStyle(s_RowStyle) { fontStyle = FontStyle.Bold };
            s_LootStyle.normal.textColor = new Color(0.10f, 0.38f, 0.16f, 1f);

            s_StampStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            s_StampStyle.normal.textColor = new Color(0.76f, 0.10f, 0.10f, 1f);

            s_HintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Italic,
                alignment = TextAnchor.MiddleCenter
            };
            s_HintStyle.normal.textColor = new Color(0.32f, 0.24f, 0.16f, 1f);
        }
    }

    private static Texture2D MakeSolidTex(Color c)
    {
        Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        tex.SetPixel(0, 0, c);
        tex.Apply();
        return tex;
    }
}
