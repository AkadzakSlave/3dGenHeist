using System.IO;
using UnityEditor;
using UnityEngine;

namespace WildBunch.EditorTools
{
    public static class NoirPresetCreator
    {
        private const string PresetFolder = "Assets/Resources/VisualPresets";

        [MenuItem("Tools/Wild Bunch/Create Default Visual Presets", false, 26)]
        public static void CreateDefaultPresets()
        {
            if (!Directory.Exists(PresetFolder))
            {
                Directory.CreateDirectory(PresetFolder);
            }

            CreatePreset("00_Original_SubtleComic", p =>
            {
                p.presetDisplayName = "Оригинальный фильтр (По умолчанию)";
                p.description = "Твой исходный настроенный мягкий комикс-фильтр (1 в 1 как было).";
                p.enableOutline = true;
                p.outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
                p.depthSensitivity = 0.24f;
                p.outlineThickness = 0.85f;
                p.outlineColor = new Color(0.12f, 0.12f, 0.14f, 0.85f);
                p.enableACES = false;
                p.brightness = 1.08f;
                p.contrast = 1.02f;
                p.shadowCrush = 0.0f;
                p.saturation = 0.98f;
                p.splitToneStrength = 0.0f;
                p.enableRedAccent = false;
                p.enableCelBanding = false;
                p.celSteps = 8;
                p.grainIntensity = 0.0f;
                p.vignetteIntensity = 0.12f;
                p.vignetteSmoothness = 0.65f;
            });

            CreatePreset("01_Noir_1930s_CleanOutline", p =>
            {
                p.presetDisplayName = "1930s Noir (Чистая обводка + ACES)";
                p.description = "Чистая Depth+Normals обводка (не портит текст/дерево), ACES Tonemapping, холодные тени и тёплый свет.";
                p.enableOutline = true;
                p.outlineMode = NoirOutlineMode.CleanDepthAndNormals;
                p.depthSensitivity = 0.45f;
                p.normalSensitivity = 0.55f;
                p.outlineThickness = 1.0f;
                p.outlineMaxDistance = 0.45f;
                p.outlineColor = new Color(0.06f, 0.07f, 0.11f, 0.78f);
                p.enableACES = true;
                p.brightness = 1.15f;
                p.contrast = 1.08f;
                p.shadowCrush = 0.0f;
                p.saturation = 0.90f;
                p.splitToneStrength = 0.28f;
                p.shadowTint = new Color(0.14f, 0.22f, 0.36f, 1.0f);
                p.highlightTint = new Color(1.0f, 0.91f, 0.76f, 1.0f);
                p.enableRedAccent = false;
                p.enableCelBanding = false;
                p.grainIntensity = 0.024f;
                p.vignetteIntensity = 0.20f;
                p.vignetteSmoothness = 0.65f;
            });

            CreatePreset("02_HighContrast_Comic", p =>
            {
                p.presetDisplayName = "High Contrast Comic";
                p.description = "Более контрастный комикс со ступенчатым светом и плотной тушью.";
                p.enableOutline = true;
                p.outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
                p.depthSensitivity = 0.20f;
                p.outlineThickness = 1.0f;
                p.outlineColor = new Color(0.03f, 0.03f, 0.03f, 1.0f);
                p.enableACES = false;
                p.brightness = 1.15f;
                p.contrast = 1.18f;
                p.shadowCrush = 0.03f;
                p.saturation = 0.95f;
                p.splitToneStrength = 0.20f;
                p.shadowTint = new Color(0.10f, 0.16f, 0.32f, 1.0f);
                p.highlightTint = new Color(1.0f, 0.88f, 0.68f, 1.0f);
                p.enableRedAccent = false;
                p.enableCelBanding = true;
                p.celSteps = 6;
                p.grainIntensity = 0.015f;
                p.vignetteIntensity = 0.22f;
                p.vignetteSmoothness = 0.60f;
            });

            CreatePreset("03_Clean_PBR", p =>
            {
                p.presetDisplayName = "Clean PBR (Без обводки)";
                p.description = "Чистый кинематографичный рендер с ACES и мягким нуар-тонированием без контуров.";
                p.enableOutline = false;
                p.enableACES = true;
                p.brightness = 1.12f;
                p.contrast = 1.06f;
                p.shadowCrush = 0.0f;
                p.saturation = 0.95f;
                p.splitToneStrength = 0.22f;
                p.shadowTint = new Color(0.16f, 0.24f, 0.36f, 1.0f);
                p.highlightTint = new Color(1.0f, 0.93f, 0.82f, 1.0f);
                p.enableRedAccent = false;
                p.enableCelBanding = false;
                p.grainIntensity = 0.018f;
                p.vignetteIntensity = 0.16f;
                p.vignetteSmoothness = 0.70f;
            });

            CreatePreset("04_Classic_BW_Noir", p =>
            {
                p.presetDisplayName = "Classic Black & White (Ч/Б 1930-х)";
                p.description = "Аутентичный чёрно-белый гангстерский нуар с глубоким контрастом и зерном киноплёнки.";
                p.enableOutline = true;
                p.outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
                p.depthSensitivity = 0.22f;
                p.outlineThickness = 0.95f;
                p.outlineColor = new Color(0.03f, 0.03f, 0.03f, 1.0f);
                p.enableACES = true;
                p.brightness = 1.22f;
                p.contrast = 1.28f;
                p.shadowCrush = 0.04f;
                p.saturation = 0.0f;
                p.splitToneStrength = 0.0f;
                p.enableRedAccent = false;
                p.enableCelBanding = false;
                p.grainIntensity = 0.045f;
                p.vignetteIntensity = 0.32f;
                p.vignetteSmoothness = 0.58f;
            });

            CreatePreset("05_SinCity_RedAccent", p =>
            {
                p.presetDisplayName = "Sin City (Ч/Б + Красный акцент)";
                p.description = "Высококонтрастный чёрно-белый нуар, в котором ярко выделяется только алый цвет (кровь, штампы, огонь).";
                p.enableOutline = true;
                p.outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
                p.depthSensitivity = 0.18f;
                p.outlineThickness = 1.1f;
                p.outlineColor = Color.black;
                p.enableACES = true;
                p.brightness = 1.25f;
                p.contrast = 1.35f;
                p.shadowCrush = 0.06f;
                p.saturation = 0.0f;
                p.splitToneStrength = 0.0f;
                p.enableRedAccent = true;
                p.redAccentThreshold = 0.16f;
                p.enableCelBanding = false;
                p.grainIntensity = 0.04f;
                p.vignetteIntensity = 0.35f;
                p.vignetteSmoothness = 0.55f;
            });

            CreatePreset("06_Warm_Sepia_Vintage", p =>
            {
                p.presetDisplayName = "Warm Sepia Vintage";
                p.description = "Тёплый винтажный детектив в тонах старой фотографии и сепии.";
                p.enableOutline = true;
                p.outlineMode = NoirOutlineMode.OriginalDepthAndLuminance;
                p.depthSensitivity = 0.24f;
                p.outlineThickness = 0.85f;
                p.outlineColor = new Color(0.14f, 0.09f, 0.06f, 0.85f);
                p.enableACES = true;
                p.brightness = 1.15f;
                p.contrast = 1.12f;
                p.shadowCrush = 0.01f;
                p.saturation = 0.48f;
                p.splitToneStrength = 0.55f;
                p.shadowTint = new Color(0.24f, 0.16f, 0.10f, 1.0f);
                p.highlightTint = new Color(1.0f, 0.87f, 0.65f, 1.0f);
                p.enableRedAccent = false;
                p.enableCelBanding = false;
                p.grainIntensity = 0.04f;
                p.vignetteIntensity = 0.28f;
                p.vignetteSmoothness = 0.62f;
            });

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Object folderObj = AssetDatabase.LoadAssetAtPath<Object>(PresetFolder);
            if (folderObj != null)
            {
                EditorGUIUtility.PingObject(folderObj);
                Selection.activeObject = folderObj;
            }

            Debug.Log($"<color=green>[NoirPresetCreator]</color> Созданы 7 визуальных пресетов в {PresetFolder} (00 — твой оригинальный фильтр)!");
            EditorUtility.DisplayDialog(
                "Визуальные пресеты созданы",
                $"7 пресетов сохранены в {PresetFolder}.\n\n00_Original_SubtleComic — твой оригинальный фильтр (по умолчанию).\nПереключай их в игре по клавише [F11] или создавай свои через ПКМ → Create → Wild Bunch → Visual Style Preset!",
                "Отлично");
        }

        private static void CreatePreset(string fileName, System.Action<NoirVisualPreset> configure)
        {
            string path = $"{PresetFolder}/{fileName}.asset";
            NoirVisualPreset asset = AssetDatabase.LoadAssetAtPath<NoirVisualPreset>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<NoirVisualPreset>();
                configure(asset);
                AssetDatabase.CreateAsset(asset, path);
            }
            else
            {
                configure(asset);
                EditorUtility.SetDirty(asset);
            }
        }
    }
}
