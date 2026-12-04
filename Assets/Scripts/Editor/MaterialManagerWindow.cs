#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace WildBunch.EditorTools
{
    public class MaterialManagerWindow : EditorWindow
    {
        private enum Tab
        {
            Presets = 0,
            EmbeddedFbx = 1,
            AutoPbr = 2
        }

        private struct SurfacePreset
        {
            public string Name;
            public string Description;
            public float Metallic;
            public float Smoothness;
            public bool SpecularHighlights;

            public SurfacePreset(string name, string desc, float metallic, float smoothness, bool specular)
            {
                Name = name;
                Description = desc;
                Metallic = metallic;
                Smoothness = smoothness;
                SpecularHighlights = specular;
            }
        }

        private static readonly SurfacePreset[] Presets = new SurfacePreset[]
        {
            new SurfacePreset("Стена / Бетон / Штукатурка", "Матовые стены без бликов от жёлтых ламп", 0.0f, 0.08f, false),
            new SurfacePreset("Одежда / Ткань / Мешок", "Матовая ткань без эффекта клеёнки", 0.0f, 0.10f, true),
            new SurfacePreset("Дерево (столы, приклады, двери)", "Тёплое полуматовое дерево 30-х", 0.0f, 0.25f, true),
            new SurfacePreset("Оружейный металл (сталь)", "Воронёный металл, сейфы, стволы", 0.85f, 0.45f, true),
            new SurfacePreset("Золото / Латунь / Слитки", "Яркий металлический блеск под лампами", 0.98f, 0.78f, true),
            new SurfacePreset("Стекло / Лакированная мебель", "Сильный глянец и чёткие блики", 0.0f, 0.88f, true),
        };

        private class FbxEmbeddedInfo
        {
            public string AssetPath;
            public string FileName;
            public List<Material> EmbeddedMaterials = new List<Material>();
        }

        private Tab currentTab = Tab.Presets;
        private Vector2 scrollPos;

        // Custom slider values
        private float customMetallic = 0.0f;
        private float customSmoothness = 0.15f;
        private bool customSpecular = true;

        // FBX scan state
        private readonly List<FbxEmbeddedInfo> scannedFbxList = new List<FbxEmbeddedInfo>();
        private string extractTargetFolder = "Assets/Materials/Extracted";
        private string fbxSearchFilter = "";
        private Material sharedRemapMaterial;
        private bool hasScannedFbx = false;

        // Auto PBR state
        private string pbrTexturesFolder = "Assets/fbx/RoomsSB/Yard2";
        private string pbrOutputFolder = "Assets/Materials/Environment/Yard2";
        private string pbrLastStatus = "";

        [MenuItem("Tools/Wild Bunch/Material Manager", false, 2)]
        public static void OpenWindow()
        {
            var win = GetWindow<MaterialManagerWindow>("Material Manager");
            win.minSize = new Vector2(460f, 520f);
            win.Show();
        }

        private void OnSelectionChange()
        {
            Repaint();
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Wild Bunch — Material Manager (URP)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Управляйте материалами для стиля 30-х: применяйте PBR-пресеты к выделенным материалам/объектам или извлекайте «вшитые» материалы из FBX.",
                MessageType.Info);

            EditorGUILayout.Space(4);
            currentTab = (Tab)GUILayout.Toolbar((int)currentTab, new[] { "Пресеты материалов", "Вшитые в FBX", "Автосборка PBR" }, GUILayout.Height(28));
            EditorGUILayout.Space(8);

            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);
            if (currentTab == Tab.Presets)
            {
                DrawPresetsTab();
            }
            else if (currentTab == Tab.EmbeddedFbx)
            {
                DrawEmbeddedFbxTab();
            }
            else
            {
                DrawAutoPbrTab();
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawPresetsTab()
        {
            CollectSelectedMaterials(out List<Material> editableMats, out List<Material> embeddedMats);

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField($"Выделено редактируемых материалов (.mat): {editableMats.Count}", EditorStyles.boldLabel);
            if (embeddedMats.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    $"Найдено {embeddedMats.Count} вшитых (Read-Only) материалов внутри FBX. Их нельзя менять напрямую — перейдите во вкладку «Вшитые материалы в FBX» и извлеките их.",
                    MessageType.Warning);
                if (GUILayout.Button("Перейти к извлечению FBX материалов"))
                {
                    currentTab = Tab.EmbeddedFbx;
                    ScanEmbeddedFbxMaterials();
                }
            }

            if (editableMats.Count == 0 && embeddedMats.Count == 0)
            {
                EditorGUILayout.LabelField("Выделите один или несколько .mat файлов в Project или объектов/префабов в Scene/Project.", EditorStyles.wordWrappedMiniLabel);
            }
            else if (editableMats.Count > 0)
            {
                string preview = string.Join(", ", editableMats.Take(6).Select(m => m.name));
                if (editableMats.Count > 6) preview += $" ... (+{editableMats.Count - 6})";
                EditorGUILayout.LabelField("Материалы: " + preview, EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Быстрые PBR-пресеты (1 клик)", EditorStyles.boldLabel);

            using (new EditorGUI.DisabledScope(editableMats.Count == 0))
            {
                foreach (var preset in Presets)
                {
                    EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                    EditorGUILayout.BeginVertical();
                    EditorGUILayout.LabelField(preset.Name, EditorStyles.boldLabel);
                    string specStr = preset.SpecularHighlights ? "ON" : "OFF";
                    EditorGUILayout.LabelField(
                        $"{preset.Description}  |  Metallic: {preset.Metallic:0.00}, Smoothness: {preset.Smoothness:0.00}, Specular: {specStr}",
                        EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.EndVertical();

                    if (GUILayout.Button("Применить", GUILayout.Width(95), GUILayout.Height(34)))
                    {
                        ApplyPresetToMaterials(editableMats, preset.Metallic, preset.Smoothness, preset.SpecularHighlights, preset.Name);
                    }
                    EditorGUILayout.EndHorizontal();
                }

                EditorGUILayout.Space(10);
                EditorGUILayout.LabelField("Ручная настройка для всех выделенных", EditorStyles.boldLabel);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                customMetallic = EditorGUILayout.Slider("Metallic", customMetallic, 0f, 1f);
                customSmoothness = EditorGUILayout.Slider("Smoothness", customSmoothness, 0f, 1f);
                customSpecular = EditorGUILayout.Toggle("Specular Highlights", customSpecular);

                if (GUILayout.Button("Применить ручные значения к выделенным", GUILayout.Height(28)))
                {
                    ApplyPresetToMaterials(editableMats, customMetallic, customSmoothness, customSpecular, "Custom");
                }
                EditorGUILayout.EndVertical();
            }
        }

        private void DrawEmbeddedFbxTab()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Куда извлекать материалы из FBX:", EditorStyles.boldLabel);
            extractTargetFolder = EditorGUILayout.TextField("Папка назначения", extractTargetFolder);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Shared")) extractTargetFolder = "Assets/Materials/Shared";
            if (GUILayout.Button("Characters")) extractTargetFolder = "Assets/Materials/Characters";
            if (GUILayout.Button("Weapons")) extractTargetFolder = "Assets/Materials/Weapons";
            if (GUILayout.Button("Loot")) extractTargetFolder = "Assets/Materials/Loot";
            if (GUILayout.Button("Environment")) extractTargetFolder = "Assets/Materials/Environment";
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);
            sharedRemapMaterial = (Material)EditorGUILayout.ObjectField(
                new GUIContent("Общий материал (опц.)", "Если указать .mat здесь, появится кнопка переназначить все слоты FBX на этот общий материал."),
                sharedRemapMaterial,
                typeof(Material),
                false);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Сканировать все FBX со вшитыми материалами", GUILayout.Height(30)))
            {
                ScanEmbeddedFbxMaterials();
            }
            EditorGUILayout.EndHorizontal();

            if (!hasScannedFbx)
            {
                EditorGUILayout.HelpBox("Нажмите «Сканировать все FBX», чтобы увидеть все модели с нераспакованными вшитыми материалами.", MessageType.None);
                return;
            }

            EditorGUILayout.Space(4);
            fbxSearchFilter = EditorGUILayout.TextField("Поиск по имени FBX", fbxSearchFilter);
            EditorGUILayout.LabelField($"Найдено FBX со вшитыми материалами: {scannedFbxList.Count}", EditorStyles.boldLabel);

            if (scannedFbxList.Count == 0)
            {
                EditorGUILayout.HelpBox("Отлично! В проекте не осталось FBX со вшитыми материалами.", MessageType.Info);
                return;
            }

            string filterLower = fbxSearchFilter.Trim().ToLowerInvariant();
            for (int i = 0; i < scannedFbxList.Count; i++)
            {
                var info = scannedFbxList[i];
                if (!string.IsNullOrEmpty(filterLower) &&
                    !info.AssetPath.ToLowerInvariant().Contains(filterLower))
                {
                    continue;
                }

                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                EditorGUILayout.BeginVertical();
                EditorGUILayout.LabelField($"{info.FileName}  ({info.EmbeddedMaterials.Count} вшитых)", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(info.AssetPath, EditorStyles.miniLabel);
                string matNames = string.Join(", ", info.EmbeddedMaterials.Select(m => m.name));
                EditorGUILayout.LabelField("Материалы: " + matNames, EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical(GUILayout.Width(130));
                if (GUILayout.Button("Выбрать"))
                {
                    var obj = AssetDatabase.LoadAssetAtPath<Object>(info.AssetPath);
                    Selection.activeObject = obj;
                    EditorGUIUtility.PingObject(obj);
                }
                if (GUILayout.Button("Извлечь в папку"))
                {
                    ExtractMaterialsFromFbx(info.AssetPath, extractTargetFolder);
                    ScanEmbeddedFbxMaterials();
                    GUIUtility.ExitGUI();
                }
                if (sharedRemapMaterial != null && GUILayout.Button("Заменить на общий"))
                {
                    RemapFbxMaterialsToShared(info.AssetPath, sharedRemapMaterial);
                    ScanEmbeddedFbxMaterials();
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndHorizontal();
            }
        }

        private void DrawAutoPbrTab()
        {
            EditorGUILayout.HelpBox(
                "Автоматически собирает готовые URP/Lit материалы из папки с текстурами (*_BaseColor, *_Normal, *_Metallic), " +
                "переводит все Normal-карты в TextureType = NormalMap и выставляет матовый/деревянный/металлический Smoothness под стиль 30-х.",
                MessageType.Info);

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Быстрая сборка для новых локаций (1 клик):", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Собрать Yard2 (10 мат.)", GUILayout.Height(34)))
            {
                int count = BuildPbrMaterialsFromFolder("Assets/fbx/RoomsSB/Yard2", "Assets/Materials/Environment/Yard2");
                pbrLastStatus = $"Готово! Собрано/обновлено {count} материалов в Assets/Materials/Environment/Yard2";
            }
            if (GUILayout.Button("Собрать LevelChoose (13 мат.)", GUILayout.Height(34)))
            {
                int count = BuildPbrMaterialsFromFolder("Assets/fbx/RoomsSB/LevelChoose Room/LevelChoose_room_Texture", "Assets/Materials/Environment/LevelChoose");
                pbrLastStatus = $"Готово! Собрано/обновлено {count} материалов в Assets/Materials/Environment/LevelChoose";
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("Или соберите материалы из любой своей папки текстур:", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            pbrTexturesFolder = EditorGUILayout.TextField("Папка с PNG текстурами", pbrTexturesFolder);
            pbrOutputFolder = EditorGUILayout.TextField("Куда сохранить .mat", pbrOutputFolder);

            if (GUILayout.Button("Собрать URP-материалы из указанной папки", GUILayout.Height(30)))
            {
                int count = BuildPbrMaterialsFromFolder(pbrTexturesFolder, pbrOutputFolder);
                pbrLastStatus = $"Готово! Собрано/обновлено {count} материалов в {pbrOutputFolder}";
            }
            EditorGUILayout.EndVertical();

            if (!string.IsNullOrEmpty(pbrLastStatus))
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.HelpBox(pbrLastStatus, MessageType.Info);
            }
        }

        private static int BuildPbrMaterialsFromFolder(string texturesFolder, string outputFolder)
        {
            string cleanTexFolder = texturesFolder.Replace("\\", "/").TrimEnd('/');
            if (!AssetDatabase.IsValidFolder(cleanTexFolder))
            {
                Debug.LogError($"[MaterialManager] Папка текстур не найдена: {cleanTexFolder}");
                return 0;
            }

            EnsureFolderExists(outputFolder);
            bool isUrpActive = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;
            Shader targetShader = isUrpActive
                ? Shader.Find("Universal Render Pipeline/Lit")
                : Shader.Find("Standard");
            if (targetShader == null) targetShader = Shader.Find("Standard");
            if (targetShader == null)
            {
                Debug.LogError("[MaterialManager] Не удалось найти стандартный шейдер!");
                return 0;
            }

            string[] texGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { cleanTexFolder });
            var baseColorByPrefix = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            var normalByPrefix = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            var metallicByPrefix = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);

            foreach (string guid in texGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string fileName = Path.GetFileNameWithoutExtension(path);

                if (TryExtractPrefix(fileName, "_BaseColor", out string pBase) ||
                    TryExtractPrefix(fileName, "_Albedo", out pBase))
                {
                    baseColorByPrefix[pBase] = path;
                }
                else if (TryExtractPrefix(fileName, "_Normal", out string pNorm))
                {
                    normalByPrefix[pNorm] = path;
                }
                else if (TryExtractPrefix(fileName, "_Metallic", out string pMet))
                {
                    metallicByPrefix[pMet] = path;
                }
            }

            // 1. Ensure all Normal maps are imported as NormalMap
            foreach (var normPath in normalByPrefix.Values)
            {
                TextureImporter ti = AssetImporter.GetAtPath(normPath) as TextureImporter;
                if (ti != null && ti.textureType != TextureImporterType.NormalMap)
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.SaveAndReimport();
                }
            }

            int createdOrUpdated = 0;
            string cleanOut = outputFolder.Replace("\\", "/").TrimEnd('/');

            foreach (var kv in baseColorByPrefix)
            {
                string prefix = kv.Key;
                string basePath = kv.Value;
                string matPath = $"{cleanOut}/{prefix}.mat";

                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                bool isNew = mat == null;
                if (isNew)
                {
                    mat = new Material(targetShader);
                }
                else if (mat.shader != targetShader)
                {
                    mat.shader = targetShader;
                }

                Texture2D baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(basePath);
                if (baseTex != null)
                {
                    if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseTex);
                    if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", baseTex);
                }
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);

                if (normalByPrefix.TryGetValue(prefix, out string normPath))
                {
                    Texture2D normTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normPath);
                    if (normTex != null && mat.HasProperty("_BumpMap"))
                    {
                        mat.SetTexture("_BumpMap", normTex);
                        mat.SetFloat("_BumpScale", 1.0f);
                        mat.EnableKeyword("_NORMALMAP");
                    }
                }

                // Smart PBR Metallic/Smoothness by surface name (avoids raw Blender Roughness inversion!)
                GuessSurfacePresetByName(prefix, out float metallic, out float smoothness, out bool specular);

                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
                if (mat.HasProperty("_SpecularHighlights")) mat.SetFloat("_SpecularHighlights", specular ? 1f : 0f);
                if (specular) mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                else mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");

                if (isNew)
                {
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                else
                {
                    EditorUtility.SetDirty(mat);
                }

                createdOrUpdated++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[MaterialManager] Собрано/обновлено {createdOrUpdated} URP-материалов из {cleanTexFolder} → {cleanOut}");
            return createdOrUpdated;
        }

        private static bool TryExtractPrefix(string fileName, string suffix, out string prefix)
        {
            if (fileName.EndsWith(suffix, System.StringComparison.OrdinalIgnoreCase))
            {
                prefix = fileName.Substring(0, fileName.Length - suffix.Length);
                return !string.IsNullOrEmpty(prefix);
            }
            prefix = null;
            return false;
        }

        private static void GuessSurfacePresetByName(string name, out float metallic, out float smoothness, out bool specular)
        {
            string lower = name.ToLowerInvariant();
            if (lower.Contains("wall") || lower.Contains("floor") || lower.Contains("roof") ||
                lower.Contains("enter") || lower.Contains("curtain") || lower.Contains("gardine"))
            {
                metallic = 0.0f;
                smoothness = 0.10f;
                specular = false;
            }
            else if (lower.Contains("safe") || lower.Contains("gate") || lower.Contains("grid") ||
                     lower.Contains("handle") || lower.Contains("barrel") || lower.Contains("trash") ||
                     lower.Contains("smoke") || lower.Contains("boombox") || lower.Contains("light"))
            {
                metallic = 0.72f;
                smoothness = 0.42f;
                specular = true;
            }
            else
            {
                // Wood / props / boxes / tables / shelves / doors / wardrobes / fences
                metallic = 0.0f;
                smoothness = 0.24f;
                specular = true;
            }
        }

        private static void CollectSelectedMaterials(out List<Material> editable, out List<Material> embedded)
        {
            var editableList = new List<Material>();
            var embeddedList = new List<Material>();
            var seen = new HashSet<Material>();

            void Register(Material mat)
            {
                if (mat == null || !seen.Add(mat)) return;
                string path = AssetDatabase.GetAssetPath(mat);
                if (string.IsNullOrEmpty(path)) return;

                if (path.EndsWith(".mat", System.StringComparison.OrdinalIgnoreCase))
                {
                    editableList.Add(mat);
                }
                else
                {
                    embeddedList.Add(mat);
                }
            }

            foreach (var obj in Selection.objects)
            {
                if (obj is Material mat)
                {
                    Register(mat);
                }
                else if (obj is GameObject go)
                {
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        foreach (var sm in r.sharedMaterials)
                        {
                            Register(sm);
                        }
                    }
                }
            }

            editable = editableList;
            embedded = embeddedList;
        }

        private static void ApplyPresetToMaterials(List<Material> materials, float metallic, float smoothness, bool specularHighlights, string presetName)
        {
            if (materials == null || materials.Count == 0) return;

            Undo.RecordObjects(materials.ToArray(), $"Apply Material Preset ({presetName})");

            foreach (var mat in materials)
            {
                if (mat == null) continue;

                if (mat.HasProperty("_Metallic"))
                {
                    mat.SetFloat("_Metallic", metallic);
                }
                if (mat.HasProperty("_Smoothness"))
                {
                    mat.SetFloat("_Smoothness", smoothness);
                }
                if (mat.HasProperty("_Glossiness"))
                {
                    mat.SetFloat("_Glossiness", smoothness);
                }

                if (mat.HasProperty("_SpecularHighlights"))
                {
                    mat.SetFloat("_SpecularHighlights", specularHighlights ? 1f : 0f);
                }

                if (specularHighlights)
                {
                    mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                }
                else
                {
                    mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                }

                EditorUtility.SetDirty(mat);
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[MaterialManager] Применён пресет «{presetName}» к {materials.Count} материалам.");
        }

        private void ScanEmbeddedFbxMaterials()
        {
            scannedFbxList.Clear();
            hasScannedFbx = true;

            string[] modelGuids = AssetDatabase.FindAssets("t:Model", new[] { "Assets" });
            foreach (string guid in modelGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase)) continue;
                if (path.StartsWith("Assets/Mirror/", System.StringComparison.OrdinalIgnoreCase)) continue;

                ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) continue;

                var externalMap = importer.GetExternalObjectMap();
                var embeddedMats = new List<Material>();

                foreach (Object sub in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (sub is Material mat)
                    {
                        var id = new AssetImporter.SourceAssetIdentifier(mat);
                        if (!externalMap.ContainsKey(id))
                        {
                            embeddedMats.Add(mat);
                        }
                    }
                }

                if (embeddedMats.Count > 0)
                {
                    scannedFbxList.Add(new FbxEmbeddedInfo
                    {
                        AssetPath = path,
                        FileName = Path.GetFileName(path),
                        EmbeddedMaterials = embeddedMats
                    });
                }
            }
        }

        private static void EnsureFolderExists(string assetFolderPath)
        {
            string clean = assetFolderPath.Replace("\\", "/").TrimEnd('/');
            if (AssetDatabase.IsValidFolder(clean)) return;

            string[] parts = clean.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }

        private static void ExtractMaterialsFromFbx(string fbxPath, string destinationFolder)
        {
            EnsureFolderExists(destinationFolder);

            ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null) return;

            string fbxBaseName = Path.GetFileNameWithoutExtension(fbxPath);
            int extractedCount = 0;

            foreach (Object sub in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (sub is Material mat)
                {
                    var id = new AssetImporter.SourceAssetIdentifier(mat);
                    if (importer.GetExternalObjectMap().ContainsKey(id)) continue;

                    string safeMatName = string.Join("_", mat.name.Split(Path.GetInvalidFileNameChars()));
                    string targetPath = $"{destinationFolder.TrimEnd('/')}/{fbxBaseName}_{safeMatName}.mat";
                    targetPath = AssetDatabase.GenerateUniqueAssetPath(targetPath);

                    string err = AssetDatabase.ExtractAsset(mat, targetPath);
                    if (string.IsNullOrEmpty(err))
                    {
                        extractedCount++;
                    }
                    else
                    {
                        Debug.LogWarning($"[MaterialManager] Не удалось извлечь '{mat.name}' из {fbxPath}: {err}");
                    }
                }
            }

            if (extractedCount > 0)
            {
                AssetDatabase.WriteImportSettingsIfDirty(fbxPath);
                AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
                AssetDatabase.SaveAssets();
                Debug.Log($"[MaterialManager] Извлечено {extractedCount} материалов из {fbxPath} → {destinationFolder}");
            }
        }

        private static void RemapFbxMaterialsToShared(string fbxPath, Material sharedMat)
        {
            if (sharedMat == null) return;
            ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null) return;

            int remapped = 0;
            foreach (Object sub in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (sub is Material mat)
                {
                    var id = new AssetImporter.SourceAssetIdentifier(mat);
                    importer.AddRemap(id, sharedMat);
                    remapped++;
                }
            }

            if (remapped > 0)
            {
                importer.SaveAndReimport();
                AssetDatabase.SaveAssets();
                Debug.Log($"[MaterialManager] Переназначено {remapped} материалов у {fbxPath} на '{sharedMat.name}'.");
            }
        }
    }
}
#endif
