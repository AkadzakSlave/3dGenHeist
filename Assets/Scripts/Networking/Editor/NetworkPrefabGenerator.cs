#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Mirror;
using WildBunch.Networking.Players;

namespace WildBunch.Networking.Editor
{
    public static class NetworkPrefabGenerator
    {
        private const string SourcePrefabPath = "Assets/Prefabs/PlayerModel 1.prefab";
        private const string TargetPrefabPath = "Assets/Resources/NetworkPlayer.prefab";
        private const string WorldStatePrefabPath = "Assets/Resources/NetworkWorldState.prefab";

        [MenuItem("Tools/Wild Bunch/Синхронизировать игрока со сцены в префабы (Sync Scene Player)")]
        public static void SyncScenePlayerToPrefabs()
        {
            // 1. Ищем игрока в текущей открытой сцене
            PlayerMovement scenePlayer = Object.FindAnyObjectByType<PlayerMovement>();
            if (scenePlayer == null)
            {
                if (!UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().isLoaded || 
                    UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().name != "SampleScene")
                {
                    UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
                    scenePlayer = Object.FindAnyObjectByType<PlayerMovement>();
                }
            }

            if (scenePlayer == null)
            {
                Debug.LogError("[NetworkPrefabGenerator] Не найден настроенный игрок (PlayerMovement) в сцене!");
                EditorUtility.DisplayDialog("Ошибка", "Игрок с компонентом PlayerMovement не найден в активной сцене!", "OK");
                return;
            }

            GameObject playerObj = scenePlayer.gameObject;
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(playerObj);
            if (root == null) root = playerObj;

            Vector3 sceneScale = playerObj.transform.localScale;

            // 2. Сохраняем все настройки и компоненты из сцены в PlayerModel 1.prefab
            PrefabUtility.ApplyPrefabInstance(root, InteractionMode.AutomatedAction);
            Debug.Log("[NetworkPrefabGenerator] 1/3: Все оверрайды сцены успешно сохранены в Assets/Prefabs/PlayerModel 1.prefab!");

            // 3. Сохраняем корневой трансформ префаба (сохраняя авторский масштаб со сцены, например 1.5, но сбрасывая позицию в 0)
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(SourcePrefabPath);
            try
            {
                prefabRoot.transform.localPosition = Vector3.zero;
                prefabRoot.transform.localRotation = Quaternion.identity;
                prefabRoot.transform.localScale = sceneScale;
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, SourcePrefabPath);
                Debug.Log($"[NetworkPrefabGenerator] 2/3: Исходный PlayerModel 1.prefab сохранен с авторским масштабом со сцены: {sceneScale}.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            // 4. Генерируем свежий NetworkPlayer.prefab на базе обновленного PlayerModel 1.prefab
            GenerateFreshNetworkPlayerPrefab();
            Debug.Log("[NetworkPrefabGenerator] 3/3: NetworkPlayer.prefab обновлен и полностью синхронизирован со сценой!");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            EditorUtility.DisplayDialog("Успешно!", "Игрок со сцены полностью синхронизирован:\n1. Assets/Prefabs/PlayerModel 1.prefab\n2. Assets/Resources/NetworkPlayer.prefab\n\nТеперь одиночная игра и мультиплеер используют идеально настроенного персонажа!", "Отлично");
        }

        [MenuItem("Tools/Wild Bunch/Generate Network World State Prefab")]
        public static void GenerateNetworkWorldStatePrefab()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            if (AssetDatabase.LoadAssetAtPath<GameObject>(WorldStatePrefabPath) != null)
            {
                AssetDatabase.DeleteAsset(WorldStatePrefabPath);
            }

            GameObject go = new GameObject("NetworkWorldState");
            go.AddComponent<NetworkIdentity>();
            go.AddComponent<WildBunch.Networking.World.NetworkWorldState>();

            PrefabUtility.SaveAsPrefabAsset(go, WorldStatePrefabPath);
            Object.DestroyImmediate(go);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[NetworkPrefabGenerator] Successfully generated {WorldStatePrefabPath} with NetworkIdentity and NetworkWorldState!");
        }

        [MenuItem("Tools/Wild Bunch/Generate Network Player Prefab")]
        public static void GenerateFreshNetworkPlayerPrefab()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            // 1. Delete old target if exists
            if (AssetDatabase.LoadAssetAtPath<GameObject>(TargetPrefabPath) != null)
            {
                AssetDatabase.DeleteAsset(TargetPrefabPath);
            }

            // 2. Copy source prefab to target
            bool copied = AssetDatabase.CopyAsset(SourcePrefabPath, TargetPrefabPath);
            if (!copied)
            {
                Debug.LogError($"[NetworkPrefabGenerator] Failed to copy {SourcePrefabPath} to {TargetPrefabPath}");
                return;
            }

            AssetDatabase.ImportAsset(TargetPrefabPath, ImportAssetOptions.ForceUpdate);

            // 3. Modify prefab contents using PrefabUtility.LoadPrefabContents
            GameObject root = PrefabUtility.LoadPrefabContents(TargetPrefabPath);
            try
            {
                root.name = "NetworkPlayer";

                // Preserve author's scale from PlayerModel 1.prefab (e.g. 1.5)
                GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
                Vector3 authorScale = sourcePrefab != null ? sourcePrefab.transform.localScale : Vector3.one;

                root.transform.localPosition = Vector3.zero;
                root.transform.localRotation = Quaternion.identity;
                root.transform.localScale = authorScale;

                // Add NetworkIdentity
                var netId = root.GetComponent<NetworkIdentity>();
                if (netId == null) netId = root.AddComponent<NetworkIdentity>();

                // Add NetworkTransformReliable
                var netTransform = root.GetComponent<NetworkTransformReliable>();
                if (netTransform == null) netTransform = root.AddComponent<NetworkTransformReliable>();
                netTransform.syncDirection = SyncDirection.ClientToServer;
                netTransform.target = root.transform;

                // Add NetworkPlayerIdentity
                var netPlayer = root.GetComponent<NetworkPlayerIdentity>();
                if (netPlayer == null) netPlayer = root.AddComponent<NetworkPlayerIdentity>();

                // Add NetworkItemSync
                var itemSync = root.GetComponent<NetworkItemSync>();
                if (itemSync == null) itemSync = root.AddComponent<NetworkItemSync>();

                // Ensure PlayerBodyVisibility exists
                var bodyVis = root.GetComponent<PlayerBodyVisibility>();
                if (bodyVis == null) bodyVis = root.AddComponent<PlayerBodyVisibility>();

                PrefabUtility.SaveAsPrefabAsset(root, TargetPrefabPath);
                Debug.Log($"[NetworkPrefabGenerator] Successfully generated {TargetPrefabPath} with normalized scale and full gangster model!");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        [MenuItem("Tools/Wild Bunch/Build Standalone")]
        public static void BuildStandalone()
        {
            GenerateNetworkWorldStatePrefab();
            GenerateFreshNetworkPlayerPrefab();

            string[] scenes = new string[] { "Assets/Scenes/SampleScene.unity" };
            string buildPath = "Builds/WildBunch.exe";

            BuildPlayerOptions buildPlayerOptions = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = buildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            var report = BuildPipeline.BuildPlayer(buildPlayerOptions);
            Debug.Log($"[Build] Result: {report.summary.result}, Total Errors: {report.summary.totalErrors}, Time: {report.summary.totalTime}");

            string appIdPath = System.IO.Path.Combine("Builds", "steam_appid.txt");
            System.IO.File.WriteAllText(appIdPath, "480\n");
        }
    }
}
#endif
