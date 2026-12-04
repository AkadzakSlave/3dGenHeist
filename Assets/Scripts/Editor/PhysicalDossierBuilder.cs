using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using TMPro;

namespace WildBunch.EditorTools
{
    public static class PhysicalDossierBuilder
    {
        private const string MatFolder = "Assets/Materials/Environment/Dossier";

        [MenuItem("Tools/Wild Bunch/Setup Physical Dossiers", false, 25)]
        public static void BuildPhysicalDossiers()
        {
            var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
            Transform parentTransform = null;
            Vector3 spawnPos = Vector3.zero;
            Quaternion spawnRot = Quaternion.identity;

            if (Selection.activeTransform != null)
            {
                Transform sel = Selection.activeTransform;
                parentTransform = sel.parent != null ? sel.parent : sel;
                spawnRot = Quaternion.Euler(0f, sel.eulerAngles.y, 0f);

                Renderer rend = sel.GetComponentInChildren<Renderer>();
                if (rend != null)
                {
                    Bounds b = rend.bounds;
                    spawnPos = new Vector3(b.center.x, b.max.y + 0.004f, b.center.z);
                }
                else
                {
                    spawnPos = sel.position + Vector3.up * 0.01f;
                }
            }
            else if (prefabStage != null)
            {
                parentTransform = prefabStage.prefabContentsRoot.transform;
                Transform table = FindChildByNameContains(parentTransform, "table");
                if (table != null)
                {
                    Renderer rend = table.GetComponentInChildren<Renderer>();
                    if (rend != null)
                    {
                        Bounds b = rend.bounds;
                        spawnPos = new Vector3(b.center.x, b.max.y + 0.004f, b.center.z);
                    }
                    else
                    {
                        spawnPos = table.position + Vector3.up * 0.8f;
                    }
                }
            }
            else
            {
                // Ищем стол на сцене
                GameObject tableObj = GameObject.Find("table");
                if (tableObj != null)
                {
                    Renderer rend = tableObj.GetComponentInChildren<Renderer>();
                    if (rend != null)
                    {
                        Bounds b = rend.bounds;
                        spawnPos = new Vector3(b.center.x, b.max.y + 0.004f, b.center.z);
                    }
                    else
                    {
                        spawnPos = tableObj.transform.position + Vector3.up * 0.8f;
                    }
                }
            }

            // Создаём или пересоздаём контейнер
            string containerName = "PhysicalDossiers_Table";
            Transform existing = parentTransform != null
                ? parentTransform.Find(containerName)
                : GameObject.Find(containerName)?.transform;

            if (existing != null)
            {
                Undo.DestroyObjectImmediate(existing.gameObject);
            }

            GameObject container = new GameObject(containerName);
            Undo.RegisterCreatedObjectUndo(container, "Create Physical Dossiers");
            if (parentTransform != null)
            {
                container.transform.SetParent(parentTransform, true);
            }
            container.transform.position = spawnPos;
            container.transform.rotation = spawnRot;

            // Материалы (Built-in Standard или URP Lit автоматически)
            Material folderMat = GetOrCreateMaterial("Dossier_Folder_Manila", new Color(0.68f, 0.56f, 0.36f, 1f), 0.12f, false);
            Material paperMat = GetOrCreateMaterial("Dossier_Paper_Aged", new Color(0.92f, 0.87f, 0.75f, 1f), 0.08f, false);
            Material hoverMat = GetOrCreateMaterial("Dossier_Hover_Gold", new Color(0.96f, 0.78f, 0.25f, 1f), 0.2f, true);
            Material selectMat = GetOrCreateMaterial("Dossier_Selected_Red", new Color(0.82f, 0.16f, 0.16f, 1f), 0.2f, true);

            TMP_FontAsset font = ResolveTmpFont();

            BankDossier d1 = CreateDossierPaper(
                container.transform, "PhysicalDossier_1", 1,
                new Vector3(-0.26f, 0f, 0f), Quaternion.Euler(0f, -6f, 0f),
                folderMat, paperMat, hoverMat, selectMat, font);

            BankDossier d2 = CreateDossierPaper(
                container.transform, "PhysicalDossier_2", 2,
                new Vector3(0.26f, 0f, 0.01f), Quaternion.Euler(0f, 5f, 0f),
                folderMat, paperMat, hoverMat, selectMat, font);

            bool wiredToGameManager = false;
            if (prefabStage == null)
            {
                GameManager gm = Object.FindFirstObjectByType<GameManager>();
                if (gm != null)
                {
                    Undo.RecordObject(gm, "Assign Physical Dossiers to GameManager");
                    gm.bankDossiers = new BankDossier[] { d1, d2 };
                    EditorUtility.SetDirty(gm);
                    wiredToGameManager = true;
                }
            }

            Selection.activeGameObject = container;
            EditorGUIUtility.PingObject(container);

            string msg = wiredToGameManager
                ? "Созданы 2 физические бумажки досье (PhysicalDossier_1 и PhysicalDossier_2) и автоматически привязаны в GameManager.bankDossiers!\n\nПодвинь контейнер PhysicalDossiers_Table точно на стол.\nЕсли на столе остался старый DossierTableTerminal, отключи его коллайдер, чтобы прицел попадал прямо в бумажки."
                : "Созданы 2 физические бумажки досье (PhysicalDossier_1 и PhysicalDossier_2)!\n\nПодвинь контейнер PhysicalDossiers_Table на стол, сохрани префаб и проверь, что оба досье указаны в GameManager → Bank Dossiers на сцене.";

            Debug.Log($"<color=green>[PhysicalDossierBuilder]</color> {msg}");
            EditorUtility.DisplayDialog("Физические досье готовы", msg, "Ок");
        }

        private static BankDossier CreateDossierPaper(
            Transform parent,
            string objName,
            int dossierNum,
            Vector3 localPos,
            Quaternion localRot,
            Material folderMat,
            Material paperMat,
            Material hoverMat,
            Material selectMat,
            TMP_FontAsset font)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPos;
            root.transform.localRotation = localRot;

            // Коллайдер для луча PlayerInteraction (не двигается вместе с hover, чтобы прицел не дрожал)
            BoxCollider col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.016f, 0f);
            col.size = new Vector3(0.38f, 0.032f, 0.50f);

            AudioSource audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.maxDistance = 8f;

            BankDossier dossier = root.AddComponent<BankDossier>();
            dossier.dossierNumber = dossierNum;
            dossier.audioSource = audio;
            dossier.bankName = dossierNum == 1 ? "FIRST NATIONAL BANK" : "UNION TRUST VAULT";
            dossier.difficultyLevel = dossierNum == 1 ? 2 : 4;
            dossier.timeLimit = dossierNum == 1 ? 300 : 360;
            dossier.minRooms = dossierNum == 1 ? 4 : 6;
            dossier.maxRooms = dossierNum == 1 ? 6 : 9;
            dossier.estimatedMinLoot = dossierNum == 1 ? 6800 : 10200;
            dossier.estimatedMaxLoot = dossierNum == 1 ? 12400 : 18600;

            // Визуальный корень (плавно приподнимается при наведении)
            GameObject visualRoot = new GameObject("VisualRoot");
            visualRoot.transform.SetParent(root.transform, false);
            dossier.paperVisualRoot = visualRoot.transform;

            // 1. Папка-подложка (Manila)
            CreateFlatBox("FolderBack", visualRoot.transform,
                new Vector3(0f, 0.002f, 0f), Quaternion.identity,
                new Vector3(0.36f, 0.004f, 0.48f), folderMat);

            // 2. Бумажный лист (чуть повёрнут для живости)
            CreateFlatBox("PaperSheet", visualRoot.transform,
                new Vector3(0f, 0.0055f, 0f), Quaternion.Euler(0f, dossierNum == 1 ? 1.5f : -1.5f, 0f),
                new Vector3(0.336f, 0.003f, 0.456f), paperMat);

            // 3. Подсветка наведения (золотая рамка снизу)
            GameObject hoverObj = CreateFlatBox("HoverHighlight", visualRoot.transform,
                new Vector3(0f, 0.001f, 0f), Quaternion.identity,
                new Vector3(0.384f, 0.002f, 0.504f), hoverMat);
            hoverObj.SetActive(false);
            dossier.hoverHighlight = hoverObj;

            // 4. Рамка выбора (красная)
            GameObject selectObj = CreateFlatBox("SelectionBorder", visualRoot.transform,
                new Vector3(0f, 0.0015f, 0f), Quaternion.identity,
                new Vector3(0.376f, 0.0022f, 0.496f), selectMat);
            selectObj.SetActive(false);
            dossier.selectionVisual = selectObj;

            // 5. World-Space Canvas прямо на бумаге (крупнее и с разрядкой букв под toon-обводку)
            GameObject canvasObj = new GameObject("DossierCanvas");
            canvasObj.transform.SetParent(visualRoot.transform, false);
            canvasObj.transform.localPosition = new Vector3(0f, 0.0085f, 0f);
            canvasObj.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            canvasObj.transform.localScale = Vector3.one * 0.00086f;

            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            RectTransform canvasRect = canvasObj.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(380f, 520f);

            Color inkDark = new Color(0.11f, 0.08f, 0.06f, 1f);
            Color inkSepia = new Color(0.32f, 0.20f, 0.12f, 1f);
            Color inkGreen = new Color(0.11f, 0.36f, 0.16f, 1f);
            Color stampRed = new Color(0.75f, 0.10f, 0.10f, 0.95f);

            dossier.headerText = CreateTmpLabel(
                canvasRect, "HeaderText", $"ДОСЬЕ №{dossierNum}", font, 28f, FontStyles.Normal,
                TextAlignmentOptions.Center, inkSepia,
                new Vector2(0f, 214f), new Vector2(340f, 40f), charSpacing: 6f);

            dossier.nameText = CreateTmpLabel(
                canvasRect, "BankNameText", dossier.bankName, font, 34f, FontStyles.Normal,
                TextAlignmentOptions.Center, inkDark,
                new Vector2(0f, 142f), new Vector2(340f, 84f), enableAutoSize: true, charSpacing: 4f);

            dossier.difficultyText = CreateTmpLabel(
                canvasRect, "DifficultyText", "Сложность: 3 / 10", font, 26f, FontStyles.Normal,
                TextAlignmentOptions.Left, inkDark,
                new Vector2(0f, 48f), new Vector2(330f, 40f), charSpacing: 4f);

            dossier.timeText = CreateTmpLabel(
                canvasRect, "TimeText", "Время: 05:00", font, 26f, FontStyles.Normal,
                TextAlignmentOptions.Left, inkDark,
                new Vector2(0f, 0f), new Vector2(330f, 40f), charSpacing: 4f);

            dossier.roomsText = CreateTmpLabel(
                canvasRect, "RoomsText", "Комнаты: 4-6", font, 26f, FontStyles.Normal,
                TextAlignmentOptions.Left, inkDark,
                new Vector2(0f, -48f), new Vector2(330f, 40f), charSpacing: 4f);

            dossier.lootText = CreateTmpLabel(
                canvasRect, "LootText", "Куш: ~$6,800 - $12,400", font, 25f, FontStyles.Normal,
                TextAlignmentOptions.Left, inkGreen,
                new Vector2(0f, -100f), new Vector2(330f, 52f), enableAutoSize: true, charSpacing: 3f);

            // 6. Красный штамп "ВЫБРАНО"
            GameObject stampObj = new GameObject("Stamp_SELECTED");
            stampObj.transform.SetParent(canvasRect, false);
            RectTransform stampRect = stampObj.AddComponent<RectTransform>();
            stampRect.anchoredPosition = new Vector2(0f, -182f);
            stampRect.sizeDelta = new Vector2(250f, 64f);
            stampRect.localRotation = Quaternion.Euler(0f, 0f, 9f);

            Image stampBg = stampObj.AddComponent<Image>();
            stampBg.color = new Color(0.78f, 0.10f, 0.10f, 0.18f);

            Outline stampOutline = stampObj.AddComponent<Outline>();
            stampOutline.effectColor = stampRed;
            stampOutline.effectDistance = new Vector2(4f, -4f);

            CreateTmpLabel(
                stampRect, "StampLabel", "ВЫБРАНО", font, 34f, FontStyles.Normal,
                TextAlignmentOptions.Center, stampRed,
                Vector2.zero, new Vector2(240f, 54f), charSpacing: 6f);

            stampObj.SetActive(false);
            dossier.stampVisual = stampObj;

            dossier.RefreshVisuals();
            return dossier;
        }

        private static GameObject CreateFlatBox(string name, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = scale;

            Collider c = go.GetComponent<Collider>();
            if (c != null) Object.DestroyImmediate(c);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            return go;
        }

        private static TextMeshProUGUI CreateTmpLabel(
            RectTransform parent,
            string name,
            string text,
            TMP_FontAsset font,
            float fontSize,
            FontStyles style,
            TextAlignmentOptions alignment,
            Color color,
            Vector2 anchoredPos,
            Vector2 size,
            bool enableAutoSize = false,
            float charSpacing = 0f)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.alignment = alignment;
            tmp.color = color;
            tmp.characterSpacing = charSpacing;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.raycastTarget = false;
            if (enableAutoSize)
            {
                tmp.enableAutoSizing = true;
                tmp.fontSizeMin = 14f;
                tmp.fontSizeMax = fontSize;
            }
            return tmp;
        }

        private static void CreateUiLine(RectTransform parent, string name, Vector2 anchoredPos, Vector2 size, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        private static Material GetOrCreateMaterial(string matName, Color color, float smoothness, bool emissive)
        {
            if (!Directory.Exists(MatFolder))
            {
                Directory.CreateDirectory(MatFolder);
            }

            string path = $"{MatFolder}/{matName}.mat";
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            bool isUrp = GraphicsSettings.currentRenderPipeline != null;
            Shader shader = isUrp
                ? (Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"))
                : Shader.Find("Standard");

            Material mat = new Material(shader);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);

            if (emissive && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * 0.45f);
            }

            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static TMP_FontAsset ResolveTmpFont()
        {
            if (TMP_Settings.defaultFontAsset != null)
                return TMP_Settings.defaultFontAsset;

            string[] guids = AssetDatabase.FindAssets("t:TMP_FontAsset");
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.Contains("LiberationSans"))
                {
                    var asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                    if (asset != null) return asset;
                }
            }
            if (guids.Length > 0)
            {
                return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }
            return null;
        }

        private static Transform FindChildByNameContains(Transform root, string keyword)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.ToLowerInvariant().Contains(keyword)) return t;
            }
            return null;
        }
    }
}
