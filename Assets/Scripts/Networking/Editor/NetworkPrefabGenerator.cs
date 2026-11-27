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
                Debug.Log($"[NetworkPrefabGenerator] Successfully generated {TargetPrefabPath} with full gangster model!");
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
