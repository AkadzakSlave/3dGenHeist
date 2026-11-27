#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Mirror;
using WildBunch.Networking.Players;

namespace WildBunch.Networking.Editor
{
    [InitializeOnLoad]
    public static class NetworkPrefabGenerator
    {
        private const string SourcePrefabPath = "Assets/Prefabs/PlayerModel 1.prefab";
        private const string TargetPrefabPath = "Assets/Resources/NetworkPlayer.prefab";

        static NetworkPrefabGenerator()
        {
            EditorApplication.delayCall += EnsureNetworkPlayerPrefab;
        }

        [MenuItem("Tools/Wild Bunch/Generate Network Player Prefab")]
        public static void EnsureNetworkPlayerPrefab()
        {
            GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            if (sourcePrefab == null)
            {
                Debug.LogWarning($"[NetworkPrefabGenerator] Source prefab not found at {SourcePrefabPath}");
                return;
            }

            // Ensure source prefab has network components as well so scene instance has them
            string sourcePath = AssetDatabase.GetAssetPath(sourcePrefab);
            GameObject sourceContents = PrefabUtility.LoadPrefabContents(sourcePath);
            bool sourceModified = false;

            if (sourceContents.GetComponent<NetworkIdentity>() == null)
            {
                sourceContents.AddComponent<NetworkIdentity>();
                sourceModified = true;
            }

            if (sourceContents.GetComponent<NetworkTransformReliable>() == null)
            {
                NetworkTransformReliable netTransform = sourceContents.AddComponent<NetworkTransformReliable>();
                netTransform.syncDirection = SyncDirection.ClientToServer;
                sourceModified = true;
            }

            if (sourceContents.GetComponent<NetworkPlayerIdentity>() == null)
            {
                sourceContents.AddComponent<NetworkPlayerIdentity>();
                sourceModified = true;
            }

            if (sourceContents.GetComponent<NetworkItemSync>() == null)
            {
                sourceContents.AddComponent<NetworkItemSync>();
                sourceModified = true;
            }

            if (sourceModified)
            {
                PrefabUtility.SaveAsPrefabAsset(sourceContents, sourcePath);
            }
            PrefabUtility.UnloadPrefabContents(sourceContents);

            // Re-instantiate to create clean TargetPrefab in Resources
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(sourcePrefab);
            instance.name = "NetworkPlayer";

            if (instance.GetComponent<NetworkIdentity>() == null)
            {
                instance.AddComponent<NetworkIdentity>();
            }

            if (instance.GetComponent<NetworkTransformReliable>() == null)
            {
                NetworkTransformReliable netTransform = instance.AddComponent<NetworkTransformReliable>();
                netTransform.syncDirection = SyncDirection.ClientToServer;
            }

            if (instance.GetComponent<NetworkPlayerIdentity>() == null)
            {
                instance.AddComponent<NetworkPlayerIdentity>();
            }

            if (instance.GetComponent<NetworkItemSync>() == null)
            {
                instance.AddComponent<NetworkItemSync>();
            }

            // Save as new prefab in Resources
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            PrefabUtility.SaveAsPrefabAsset(instance, TargetPrefabPath);
            Object.DestroyImmediate(instance);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[NetworkPrefabGenerator] Successfully generated {TargetPrefabPath} based on {SourcePrefabPath}!");
        }
    }
}
#endif
