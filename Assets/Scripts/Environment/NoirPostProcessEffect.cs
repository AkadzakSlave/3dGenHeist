using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Полноэкранный пост-процессинг эффект: сохраняет оригинальный настроенный фильтр по умолчанию
/// и добавляет ScriptableObject-пресеты (Ч/Б, Sin City, High Contrast, 1930s Noir, Clean PBR и т.д.)
/// с переключением на лету по [F11].
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(Camera))]
[AddComponentMenu("Heist/PostProcess/Noir Comic Effect")]
public class NoirPostProcessEffect : MonoBehaviour
{
    public const string PlayerFilterPrefKey = "WildBunch_VisualPresetIndex";

    [Header("Shader & Presets")]
    [Tooltip("Шейдер пост-процессинга (Heist/NoirComicPostProcess)")]
    public Shader noirShader;
    [Tooltip("Активный ScriptableObject-пресет (если задан, параметры синхронизируются с него)")]
    public NoirVisualPreset activePreset;
    [Tooltip("Список пресетов для переключения по [F11] и в настройках игрока. Если пуст — грузятся из Resources/VisualPresets или встроенные.")]
    public List<NoirVisualPreset> availablePresets = new List<NoirVisualPreset>();
    [Tooltip("Переключение пресетов стиля в игре по клавише [F11]")]
    public bool enableQuickPresetSwitch = true;

    [Header("Ink Outlines (Черный контур комикса)")]
    public bool enableOutline = true;
    [Tooltip("Original = ваш оригинальный фильтр; CleanDepthAndNormals = чистая обводка без шума на тексте/дереве")]
    public NoirOutlineMode outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
    [Range(0.01f, 2.0f), Tooltip("Чувствительность контура (меньше = больше линий)")]
    public float outlineSensitivity = 0.24f;
    [Range(0.1f, 2.0f), Tooltip("Чувствительность по нормалям (только в режиме CleanDepthAndNormals)")]
    public float normalSensitivity = 0.55f;
    [Range(0.5f, 3.0f), Tooltip("Толщина черных линий")]
    public float outlineThickness = 0.85f;
    [Range(0.02f, 1.0f), Tooltip("Дистанция затухания обводки (только в режиме CleanDepthAndNormals)")]
    public float outlineMaxDistance = 0.45f;
    [Tooltip("Цвет контурных линий")]
    public Color outlineColor = new Color(0.12f, 0.12f, 0.14f, 0.85f);

    [Header("Lighting & Contrast (Яркость и Контраст)")]
    public bool enableACES = false;
    [Range(0.5f, 2.5f), Tooltip("Общая яркость сцены")]
    public float brightness = 1.08f;
    [Range(0.5f, 1.8f), Tooltip("Контрастность изображения")]
    public float contrast = 1.02f;
    [Range(0.0f, 0.4f), Tooltip("Срезание глубоких теней")]
    public float shadowCrush = 0.0f;
    [Range(0.0f, 1.5f), Tooltip("Насыщенность (0 = черно-белый нуар)")]
    public float saturation = 0.98f;

    [Header("Noir Split-Toning (Света / Тени)")]
    [Range(0.0f, 1.0f)] public float splitToneStrength = 0.0f;
    public Color shadowTint = new Color(0.14f, 0.22f, 0.36f, 1.0f);
    public Color highlightTint = new Color(1.0f, 0.91f, 0.76f, 1.0f);

    [Header("Sin City Red Accent (для Ч/Б)")]
    public bool enableRedAccent = false;
    [Range(0.05f, 0.6f)] public float redAccentThreshold = 0.18f;

    [Header("Cel Shading Banding (Ступени освещения)")]
    public bool enableCelBanding = false;
    [Range(2, 16)] public int celSteps = 8;

    [Header("1930s Film Grain & Vignette")]
    [Range(0.0f, 0.15f)] public float grainIntensity = 0.0f;
    [Range(0.0f, 0.8f)] public float vignetteIntensity = 0.12f;
    [Range(0.1f, 1.0f)] public float vignetteSmoothness = 0.65f;

    private Material postProcessMaterial;
    private Camera cam;
    private int currentPresetIndex = 0;
    private NoirVisualPreset lastAppliedAsset;

    private static readonly string[] BuiltInPresetNames =
    {
        "Оригинальный фильтр (По умолчанию)",
        "1930s Noir (Чистая обводка + ACES)",
        "High Contrast Comic",
        "Clean PBR (Без обводки)",
        "Classic Black & White (Ч/Б 1930-х)",
        "Sin City (Ч/Б + Красный акцент)",
        "Warm Sepia Vintage"
    };

    private void OnEnable()
    {
        cam = GetComponent<Camera>();
        if (cam != null)
        {
            cam.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.DepthNormals;
        }

        CheckInitMaterial();
        LoadPresetsFromResourcesIfNeeded();

        if (activePreset != null)
        {
            ApplyPreset(activePreset);
        }
    }

    private void Start()
    {
        if (!Application.isPlaying) return;
        LoadPresetsFromResourcesIfNeeded();
        int savedIdx = PlayerPrefs.GetInt(PlayerFilterPrefKey, -1);
        if (savedIdx >= 0)
        {
            ApplyPresetByIndex(savedIdx, showNotification: false);
        }
    }

    private void OnValidate()
    {
        if (activePreset != null && activePreset != lastAppliedAsset)
        {
            ApplyPreset(activePreset);
        }
    }

    private void Update()
    {
        if (!Application.isPlaying || !enableQuickPresetSwitch) return;

        if (Keyboard.current != null && Keyboard.current.f11Key.wasPressedThisFrame)
        {
            CycleNextPreset();
        }
    }

    private void OnDisable()
    {
        if (postProcessMaterial != null)
        {
            if (Application.isPlaying) Destroy(postProcessMaterial);
            else DestroyImmediate(postProcessMaterial);
            postProcessMaterial = null;
        }
    }

    private void LoadPresetsFromResourcesIfNeeded()
    {
        if (availablePresets != null && availablePresets.Count > 0) return;

        NoirVisualPreset[] loaded = Resources.LoadAll<NoirVisualPreset>("VisualPresets");
        if (loaded != null && loaded.Length > 0)
        {
            System.Array.Sort(loaded, (a, b) => string.CompareOrdinal(a.name, b.name));
            availablePresets = new List<NoirVisualPreset>(loaded);
        }
    }

    private bool CheckInitMaterial()
    {
        if (noirShader == null)
            noirShader = Shader.Find("Heist/NoirComicPostProcess");
        if (noirShader == null)
            noirShader = Shader.Find("Hidden/Heist/NoirComicPostProcess");
        if (noirShader == null)
        {
            Material resMat = Resources.Load<Material>("NoirPostProcessMaterial");
            if (resMat != null && resMat.shader != null)
                noirShader = resMat.shader;
        }

        if (noirShader == null)
        {
            Debug.LogWarning("[NoirPostProcessEffect] Шейдер Heist/NoirComicPostProcess не найден!");
            return false;
        }

        if (postProcessMaterial == null || postProcessMaterial.shader != noirShader)
        {
            postProcessMaterial = new Material(noirShader);
            postProcessMaterial.hideFlags = HideFlags.DontSave;
        }

        return true;
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (!CheckInitMaterial() || postProcessMaterial == null)
        {
            Graphics.Blit(source, destination);
            return;
        }

        postProcessMaterial.SetFloat("_EnableOutline", enableOutline ? 1.0f : 0.0f);
        postProcessMaterial.SetFloat("_OutlineMode", (float)outlineMode);
        postProcessMaterial.SetFloat("_EdgeThreshold", outlineSensitivity);
        postProcessMaterial.SetFloat("_NormalThreshold", normalSensitivity);
        postProcessMaterial.SetFloat("_EdgeThickness", outlineThickness);
        postProcessMaterial.SetFloat("_OutlineMaxDistance", outlineMaxDistance);
        postProcessMaterial.SetColor("_OutlineColor", outlineColor);

        postProcessMaterial.SetFloat("_EnableACES", enableACES ? 1.0f : 0.0f);
        postProcessMaterial.SetFloat("_Brightness", brightness);
        postProcessMaterial.SetFloat("_Contrast", contrast);
        postProcessMaterial.SetFloat("_ShadowCrush", shadowCrush);
        postProcessMaterial.SetFloat("_Saturation", saturation);

        postProcessMaterial.SetFloat("_SplitToneStrength", splitToneStrength);
        postProcessMaterial.SetColor("_ShadowTint", shadowTint);
        postProcessMaterial.SetColor("_HighlightTint", highlightTint);

        postProcessMaterial.SetFloat("_EnableRedAccent", enableRedAccent ? 1.0f : 0.0f);
        postProcessMaterial.SetFloat("_RedAccentThreshold", redAccentThreshold);

        postProcessMaterial.SetFloat("_EnableCelBanding", enableCelBanding ? 1.0f : 0.0f);
        postProcessMaterial.SetFloat("_PosterizeSteps", celSteps);

        postProcessMaterial.SetFloat("_GrainIntensity", grainIntensity);
        postProcessMaterial.SetFloat("_VignetteIntensity", vignetteIntensity);
        postProcessMaterial.SetFloat("_VignetteSmoothness", vignetteSmoothness);

        Graphics.Blit(source, destination, postProcessMaterial);
    }

    // --- ПРЕСЕТЫ (SCRIPTABLE OBJECT + БЫСТРОЕ ПЕРЕКЛЮЧЕНИЕ F11 + НАСТРОЙКИ ИГРОКА) ---

    public void ApplyPreset(NoirVisualPreset preset)
    {
        if (preset == null) return;
        activePreset = preset;
        lastAppliedAsset = preset;

        enableOutline = preset.enableOutline;
        outlineMode = preset.outlineMode;
        outlineSensitivity = preset.depthSensitivity;
        normalSensitivity = preset.normalSensitivity;
        outlineThickness = preset.outlineThickness;
        outlineMaxDistance = preset.outlineMaxDistance;
        outlineColor = preset.outlineColor;

        enableACES = preset.enableACES;
        brightness = preset.brightness;
        contrast = preset.contrast;
        shadowCrush = preset.shadowCrush;
        saturation = preset.saturation;

        splitToneStrength = preset.splitToneStrength;
        shadowTint = preset.shadowTint;
        highlightTint = preset.highlightTint;

        enableRedAccent = preset.enableRedAccent;
        redAccentThreshold = preset.redAccentThreshold;

        enableCelBanding = preset.enableCelBanding;
        celSteps = preset.celSteps;

        grainIntensity = preset.grainIntensity;
        vignetteIntensity = preset.vignetteIntensity;
        vignetteSmoothness = preset.vignetteSmoothness;
    }

    public void CycleNextPreset()
    {
        int count = GetPresetCount();
        currentPresetIndex = (currentPresetIndex + 1) % count;
        ApplyPresetByIndex(currentPresetIndex, showNotification: true);
    }

    public void ApplyPresetByIndex(int index, bool showNotification = true, bool saveToPlayerPrefs = false)
    {
        string appliedName;

        if (availablePresets != null && availablePresets.Count > 0)
        {
            currentPresetIndex = Mathf.Clamp(index, 0, availablePresets.Count - 1);
            NoirVisualPreset preset = availablePresets[currentPresetIndex];
            ApplyPreset(preset);
            appliedName = string.IsNullOrEmpty(preset.presetDisplayName) ? preset.name : preset.presetDisplayName;
        }
        else
        {
            currentPresetIndex = Mathf.Clamp(index, 0, BuiltInPresetNames.Length - 1);
            switch (currentPresetIndex)
            {
                case 0: ApplyPresetSubtleComic(); break;
                case 1: ApplyPreset1930sNoir(); break;
                case 2: ApplyPresetNoirComic(); break;
                case 3: ApplyPresetCleanPBR(); break;
                case 4: ApplyPresetClassicBW(); break;
                case 5: ApplyPresetSinCity(); break;
                case 6: ApplyPresetWarmSepia(); break;
            }
            appliedName = BuiltInPresetNames[currentPresetIndex];
        }

        if (saveToPlayerPrefs)
        {
            PlayerPrefs.SetInt(PlayerFilterPrefKey, currentPresetIndex);
            PlayerPrefs.Save();
        }

        Debug.Log($"<color=cyan>[VisualStyle]</color> Применён пресет: {appliedName}");
        if (showNotification && HeistUI.Instance != null)
        {
            HeistUI.Instance.ShowNotification($"Стиль [F11]: {appliedName}", new Color(0.95f, 0.85f, 0.55f, 1f));
        }
    }

    public int GetPresetCount()
    {
        return (availablePresets != null && availablePresets.Count > 0)
            ? availablePresets.Count
            : BuiltInPresetNames.Length;
    }

    public string GetPresetName(int index)
    {
        if (availablePresets != null && index >= 0 && index < availablePresets.Count)
            return string.IsNullOrEmpty(availablePresets[index].presetDisplayName) ? availablePresets[index].name : availablePresets[index].presetDisplayName;
        if (index >= 0 && index < BuiltInPresetNames.Length)
            return BuiltInPresetNames[index];
        return "Default";
    }

    // --- ВСТРОЕННЫЕ ПРЕСЕТЫ ---

    [ContextMenu("Preset 0: Оригинальный фильтр (Subtle Comic — по умолчанию)")]
    public void ApplyPresetSubtleComic()
    {
        activePreset = null; lastAppliedAsset = null;
        enableOutline = true;
        outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
        outlineSensitivity = 0.24f;
        outlineThickness = 0.85f;
        outlineColor = new Color(0.12f, 0.12f, 0.14f, 0.85f);

        enableACES = false;
        brightness = 1.08f;
        contrast = 1.02f;
        shadowCrush = 0.0f;
        saturation = 0.98f;

        splitToneStrength = 0.0f;
        enableRedAccent = false;
        enableCelBanding = false;
        celSteps = 8;

        grainIntensity = 0.0f;
        vignetteIntensity = 0.12f;
        vignetteSmoothness = 0.65f;
    }

    [ContextMenu("Preset 1: 1930s Noir (Чистая Depth+Normals обводка + ACES)")]
    public void ApplyPreset1930sNoir()
    {
        activePreset = null; lastAppliedAsset = null;
        enableOutline = true;
        outlineMode = NoirOutlineMode.CleanDepthAndNormals;
        outlineSensitivity = 0.45f;
        normalSensitivity = 0.55f;
        outlineThickness = 1.0f;
        outlineMaxDistance = 0.45f;
        outlineColor = new Color(0.06f, 0.07f, 0.11f, 0.78f);

        enableACES = true;
        brightness = 1.15f;
        contrast = 1.08f;
        shadowCrush = 0.0f;
        saturation = 0.90f;

        splitToneStrength = 0.28f;
        shadowTint = new Color(0.14f, 0.22f, 0.36f, 1.0f);
        highlightTint = new Color(1.0f, 0.91f, 0.76f, 1.0f);

        enableRedAccent = false;
        enableCelBanding = false;
        celSteps = 8;

        grainIntensity = 0.024f;
        vignetteIntensity = 0.20f;
        vignetteSmoothness = 0.65f;
    }

    [ContextMenu("Preset 2: High Contrast Comic (Выразительный комикс)")]
    public void ApplyPresetNoirComic()
    {
        activePreset = null; lastAppliedAsset = null;
        enableOutline = true;
        outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
        outlineSensitivity = 0.20f;
        outlineThickness = 1.0f;
        outlineColor = new Color(0.03f, 0.03f, 0.03f, 1f);

        enableACES = false;
        brightness = 1.15f;
        contrast = 1.18f;
        shadowCrush = 0.03f;
        saturation = 0.95f;

        splitToneStrength = 0.20f;
        shadowTint = new Color(0.10f, 0.16f, 0.32f, 1.0f);
        highlightTint = new Color(1.0f, 0.88f, 0.68f, 1.0f);

        enableRedAccent = false;
        enableCelBanding = true;
        celSteps = 6;

        grainIntensity = 0.015f;
        vignetteIntensity = 0.22f;
        vignetteSmoothness = 0.60f;
    }

    [ContextMenu("Preset 3: Clean PBR (Кино без обводки)")]
    public void ApplyPresetCleanPBR()
    {
        activePreset = null; lastAppliedAsset = null;
        enableOutline = false;

        enableACES = true;
        brightness = 1.12f;
        contrast = 1.06f;
        shadowCrush = 0.0f;
        saturation = 0.95f;

        splitToneStrength = 0.22f;
        shadowTint = new Color(0.16f, 0.24f, 0.36f, 1.0f);
        highlightTint = new Color(1.0f, 0.93f, 0.82f, 1.0f);

        enableRedAccent = false;
        enableCelBanding = false;

        grainIntensity = 0.018f;
        vignetteIntensity = 0.16f;
        vignetteSmoothness = 0.70f;
    }

    [ContextMenu("Preset 4: Classic Black & White (Ч/Б фильм 1930-х)")]
    public void ApplyPresetClassicBW()
    {
        activePreset = null; lastAppliedAsset = null;
        enableOutline = true;
        outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
        outlineSensitivity = 0.22f;
        outlineThickness = 0.95f;
        outlineColor = new Color(0.03f, 0.03f, 0.03f, 1f);

        enableACES = true;
        brightness = 1.22f;
        contrast = 1.28f;
        shadowCrush = 0.04f;
        saturation = 0.0f;

        splitToneStrength = 0.0f;
        enableRedAccent = false;
        enableCelBanding = false;

        grainIntensity = 0.045f;
        vignetteIntensity = 0.32f;
        vignetteSmoothness = 0.58f;
    }

    [ContextMenu("Preset 5: Sin City (Ч/Б + Красный акцент)")]
    public void ApplyPresetSinCity()
    {
        activePreset = null; lastAppliedAsset = null;
        enableOutline = true;
        outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
        outlineSensitivity = 0.18f;
        outlineThickness = 1.1f;
        outlineColor = Color.black;

        enableACES = true;
        brightness = 1.25f;
        contrast = 1.35f;
        shadowCrush = 0.06f;
        saturation = 0.0f;

        splitToneStrength = 0.0f;
        enableRedAccent = true;
        redAccentThreshold = 0.16f;

        enableCelBanding = false;
        celSteps = 5;

        grainIntensity = 0.04f;
        vignetteIntensity = 0.35f;
        vignetteSmoothness = 0.55f;
    }

    [ContextMenu("Preset 6: Warm Sepia Vintage (Тёплый винтаж)")]
    public void ApplyPresetWarmSepia()
    {
        activePreset = null; lastAppliedAsset = null;
        enableOutline = true;
        outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
        outlineSensitivity = 0.24f;
        outlineThickness = 0.85f;
        outlineColor = new Color(0.14f, 0.09f, 0.06f, 0.85f);

        enableACES = true;
        brightness = 1.15f;
        contrast = 1.12f;
        shadowCrush = 0.01f;
        saturation = 0.48f;

        splitToneStrength = 0.55f;
        shadowTint = new Color(0.24f, 0.16f, 0.10f, 1.0f);
        highlightTint = new Color(1.0f, 0.87f, 0.65f, 1.0f);

        enableRedAccent = false;
        enableCelBanding = false;

        grainIntensity = 0.04f;
        vignetteIntensity = 0.28f;
        vignetteSmoothness = 0.62f;
    }

    // Legacy compatibility aliases
    public void ApplyPresetBrightComic() => ApplyPresetSubtleComic();
    public void ApplyPresetLethalCompany() => ApplyPresetNoirComic();
}
