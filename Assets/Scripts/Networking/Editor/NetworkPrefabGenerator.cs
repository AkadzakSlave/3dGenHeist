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

                // Strip any child NetworkIdentities (Mirror forbids child NetworkIdentities in prefabs)
                foreach (var childNetId in root.GetComponentsInChildren<NetworkIdentity>(true))
                {
                    if (childNetId.gameObject != root)
                    {
                        Object.DestroyImmediate(childNetId, true);
                    }
                }
                foreach (var childNetRb in root.GetComponentsInChildren<NetworkRigidbodyReliable>(true))
                {
                    if (childNetRb.gameObject != root)
                    {
                        Object.DestroyImmediate(childNetRb, true);
                    }
                }

                // Add NetworkIdentity to root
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

        private static readonly string[] DroppedItemPrefabPaths = new string[]
        {
            "Assets/Prefabs/Bagage.prefab",
            "Assets/Prefabs/Hummer.prefab",
            "Assets/Prefabs/Utility/Barricade/BarricadeEqnt.prefab",
            "Assets/Prefabs/Utility/Dynamite_prefabs/DynamiteEqnt.prefab",
            "Assets/Prefabs/Utility/Mine/MineEqnt.prefab",
            "Assets/Prefabs/Utility/Molotov/MolotovEqnt.prefab",
            "Assets/Prefabs/Weapon/Colt.prefab",
            "Assets/Prefabs/Weapon/Pistol.prefab",
            "Assets/Prefabs/Weapon/Stevens.prefab",
            "Assets/Prefabs/Weapon/Tompson.prefab",
            "Assets/Prefabs/Weapon/Win1887.prefab"
        };

        private static readonly string[] PlacedItemPrefabPaths = new string[]
        {
            "Assets/Prefabs/Utility/Mine/M_Placed.prefab",
            "Assets/Prefabs/Utility/Barricade/B_Placed.prefab",
            "Assets/Prefabs/Utility/Dynamite_prefabs/D_Placed.prefab"
        };

        [MenuItem("Tools/Wild Bunch/Настроить сетевые префабы снаряжения (Setup Network Equipment)")]
        public static void SetupNetworkEquipmentPrefabs()
        {
            // 1. Process dropped items
            foreach (var path in DroppedItemPrefabPaths)
            {
                if (System.IO.File.Exists(path))
                {
                    GameObject root = PrefabUtility.LoadPrefabContents(path);
                    try
                    {
                        var netId = root.GetComponent<NetworkIdentity>();
                        if (netId == null) netId = root.AddComponent<NetworkIdentity>();

                        var netRb = root.GetComponent<NetworkRigidbodyReliable>();
                        if (netRb == null) netRb = root.AddComponent<NetworkRigidbodyReliable>();

                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        Debug.Log($"[NetworkPrefabGenerator] Configured NetworkIdentity & NetworkRigidbodyReliable on: {path}");
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(root);
                    }
                }
            }

            // 2. Process placed items
            foreach (var path in PlacedItemPrefabPaths)
            {
                if (System.IO.File.Exists(path))
                {
                    GameObject root = PrefabUtility.LoadPrefabContents(path);
                    try
                    {
                        var netId = root.GetComponent<NetworkIdentity>();
                        if (netId == null) netId = root.AddComponent<NetworkIdentity>();

                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        Debug.Log($"[NetworkPrefabGenerator] Configured NetworkIdentity on: {path}");
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(root);
                    }
                }
            }

            // 3. Register all prefabs into NetworkWorldState.prefab
            if (System.IO.File.Exists(WorldStatePrefabPath))
            {
                GameObject wsRoot = PrefabUtility.LoadPrefabContents(WorldStatePrefabPath);
                try
                {
                    var ws = wsRoot.GetComponent<WildBunch.Networking.World.NetworkWorldState>();
                    if (ws != null)
                    {
                        ws.registeredSpawnPrefabs.Clear();

                        foreach (var path in DroppedItemPrefabPaths)
                        {
                            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                            if (asset != null && !ws.registeredSpawnPrefabs.Contains(asset))
                            {
                                ws.registeredSpawnPrefabs.Add(asset);
                            }
                        }

                        foreach (var path in PlacedItemPrefabPaths)
                        {
                            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                            if (asset != null && !ws.registeredSpawnPrefabs.Contains(asset))
                            {
                                ws.registeredSpawnPrefabs.Add(asset);
                            }
                        }

                        PrefabUtility.SaveAsPrefabAsset(wsRoot, WorldStatePrefabPath);
                        Debug.Log($"[NetworkPrefabGenerator] Registered {ws.registeredSpawnPrefabs.Count} prefabs in {WorldStatePrefabPath}!");
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(wsRoot);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        [InitializeOnLoadMethod]
        private static void AutoCheckNetworkPrefabs()
        {
            var colt = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Weapon/Colt.prefab");
            if (colt != null && colt.GetComponent<NetworkIdentity>() == null)
            {
                SetupNetworkEquipmentPrefabs();
            }
        }

        [MenuItem("Tools/Wild Bunch/Build Standalone")]
        public static void BuildStandalone()
        {
            SetupNetworkEquipmentPrefabs();
            GenerateNetworkWorldStatePrefab();
            SetupNetworkEquipmentPrefabs(); // Re-populate registered prefabs after WorldState regen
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
