using UnityEngine;

public enum NoirOutlineMode
{
    OriginalDepthAndLuminance = 0,
    CleanDepthAndNormals = 1
}

[CreateAssetMenu(fileName = "NoirPreset_New", menuName = "Wild Bunch/Visual Style Preset", order = 10)]
public class NoirVisualPreset : ScriptableObject
{
    [Header("Info")]
    public string presetDisplayName = "Новый фильтр";
    [TextArea(2, 3)]
    public string description = "Пресет визуального фильтра.";

    [Header("Ink Outlines")]
    public bool enableOutline = true;
    public NoirOutlineMode outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
    [Range(0.01f, 2.0f)] public float depthSensitivity = 0.24f;
    [Range(0.1f, 2.0f)] public float normalSensitivity = 0.55f;
    [Range(0.5f, 3.0f)] public float outlineThickness = 0.85f;
    [Range(0.02f, 1.0f)] public float outlineMaxDistance = 0.45f;
    public Color outlineColor = new Color(0.12f, 0.12f, 0.14f, 0.85f);

    [Header("Tone Mapping & Color Grading")]
    public bool enableACES = false;
    [Range(0.5f, 2.5f)] public float brightness = 1.08f;
    [Range(0.5f, 1.8f)] public float contrast = 1.02f;
    [Range(0.0f, 0.4f)] public float shadowCrush = 0.0f;
    [Range(0.0f, 1.5f)] public float saturation = 0.98f;

    [Header("Noir Split-Toning (Света / Тени)")]
    [Range(0.0f, 1.0f)] public float splitToneStrength = 0.0f;
    public Color shadowTint = new Color(0.14f, 0.22f, 0.36f, 1.0f);
    public Color highlightTint = new Color(1.0f, 0.91f, 0.76f, 1.0f);

    [Header("Sin City Red Accent (для Ч/Б)")]
    public bool enableRedAccent = false;
    [Range(0.05f, 0.6f)] public float redAccentThreshold = 0.18f;

    [Header("Cel Shading Banding (Опционально)")]
    public bool enableCelBanding = false;
    [Range(2, 16)] public int celSteps = 8;

    [Header("1930s Film Grain & Vignette")]
    [Range(0.0f, 0.15f)] public float grainIntensity = 0.0f;
    [Range(0.0f, 0.8f)] public float vignetteIntensity = 0.12f;
    [Range(0.1f, 1.0f)] public float vignetteSmoothness = 0.65f;
}
