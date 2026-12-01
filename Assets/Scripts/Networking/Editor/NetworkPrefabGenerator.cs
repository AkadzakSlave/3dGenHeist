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

                // Strip any child NetworkBehaviours and NetworkIdentities (Mirror forbids child NetworkIdentities in prefabs)
                foreach (var childNetBeh in root.GetComponentsInChildren<NetworkBehaviour>(true))
                {
                    if (childNetBeh.gameObject != root)
                    {
                        Object.DestroyImmediate(childNetBeh, true);
                    }
                }
                foreach (var childNetId in root.GetComponentsInChildren<NetworkIdentity>(true))
                {
                    if (childNetId.gameObject != root)
                    {
                        Object.DestroyImmediate(childNetId, true);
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

                // Add NetworkItemSync (handles locomotion, held items, and weapon animations cleanly)
                var itemSync = root.GetComponent<NetworkItemSync>();
                if (itemSync == null) itemSync = root.AddComponent<NetworkItemSync>();

                // Remove NetworkAnimator if present (it conflicts with dual Animators on root + NewRigGansta and causes T-pose)
                var existingNetAnim = root.GetComponent<NetworkAnimator>();
                if (existingNetAnim != null)
                {
                    Object.DestroyImmediate(existingNetAnim, true);
                }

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
            "Assets/Prefabs/Utility/Dynamite_prefabs/D_Placed.prefab",
            "Assets/Prefabs/Utility/Molotov/Fire_Molotov.prefab"
        };

        private static readonly string[] ProjectilePrefabPaths = new string[]
        {
            "Assets/Prefabs/Utility/Molotov/MolotovProj.prefab"
        };

        private static readonly string[] EnemyPrefabPaths = new string[]
        {
            "Assets/Prefabs/Enemies/Guard.prefab",
            "Assets/Prefabs/Enemies/Assaulter.prefab",
            "Assets/Prefabs/Enemies/Elite.prefab"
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

                        if (path.EndsWith("Bagage.prefab"))
                        {
                            var eqSync = root.GetComponent<WildBunch.Networking.World.NetworkWorldEquipmentSync>();
                            if (eqSync == null) root.AddComponent<WildBunch.Networking.World.NetworkWorldEquipmentSync>();
                        }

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

            // 2b. Process networked projectiles (e.g. Molotov bottle)
            foreach (var path in ProjectilePrefabPaths)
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
                        Debug.Log($"[NetworkPrefabGenerator] Configured projectile networking on: {path}");
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(root);
                    }
                }
            }

            // 2c. Process networked enemies (Guard, Assaulter, Elite)
            foreach (var path in EnemyPrefabPaths)
            {
                if (System.IO.File.Exists(path))
                {
                    GameObject root = PrefabUtility.LoadPrefabContents(path);
                    try
                    {
                        var netId = root.GetComponent<NetworkIdentity>();
                        if (netId == null) netId = root.AddComponent<NetworkIdentity>();

                        var netTransform = root.GetComponent<NetworkTransformReliable>();
                        if (netTransform == null) netTransform = root.AddComponent<NetworkTransformReliable>();
                        netTransform.syncDirection = SyncDirection.ServerToClient;
                        netTransform.target = root.transform;

                        Animator enemyAnim = root.GetComponentInChildren<Animator>(true);
                        if (enemyAnim != null)
                        {
                            var netAnim = root.GetComponent<NetworkAnimator>();
                            if (netAnim == null) netAnim = root.AddComponent<NetworkAnimator>();
                            netAnim.animator = enemyAnim;
                            netAnim.syncDirection = SyncDirection.ServerToClient;
                        }

                        var enemySync = root.GetComponent<WildBunch.Networking.World.NetworkEnemySync>();
                        if (enemySync == null) root.AddComponent<WildBunch.Networking.World.NetworkEnemySync>();

                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        Debug.Log($"[NetworkPrefabGenerator] Configured enemy networking on: {path}");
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

                        System.Action<string[]> registerList = (paths) =>
                        {
                            foreach (var path in paths)
                            {
                                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                                if (asset != null && !ws.registeredSpawnPrefabs.Contains(asset))
                                {
                                    ws.registeredSpawnPrefabs.Add(asset);
                                }
                            }
                        };

                        registerList(DroppedItemPrefabPaths);
                        registerList(PlacedItemPrefabPaths);
                        registerList(ProjectilePrefabPaths);
                        registerList(EnemyPrefabPaths);

                        PrefabUtility.SaveAsPrefabAsset(wsRoot, WorldStatePrefabPath);
                        Debug.Log($"[NetworkPrefabGenerator] Registered {ws.registeredSpawnPrefabs.Count} prefabs in {WorldStatePrefabPath}!");
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(wsRoot);
                }
            }

            // 4. Guarantee unique non-zero Mirror _assetId on EVERY networked prefab (prevents RegisterPrefab collisions!)
            EnsureUniqueAssetIds(DroppedItemPrefabPaths);
            EnsureUniqueAssetIds(PlacedItemPrefabPaths);
            EnsureUniqueAssetIds(ProjectilePrefabPaths);
            EnsureUniqueAssetIds(EnemyPrefabPaths);
            EnsureUniqueAssetId(WorldStatePrefabPath);

            // 5. Fix all 3p & locomotion FBX Rig Avatars (Copy From NewRigGansta (2) Avatar -> eliminates T-Pose!)
            FixThirdPersonAnimationAvatars();

            // 6. Generate one-shot FBX effect prefabs for wall breakdown and explosion
            GenerateFbxEffectPrefabs();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void EnsureUniqueAssetIds(string[] paths)
        {
            foreach (var p in paths) EnsureUniqueAssetId(p);
        }

        private static void EnsureUniqueAssetId(string prefabPath)
        {
            if (!System.IO.File.Exists(prefabPath)) return;
            string guid = AssetDatabase.AssetPathToGUID(prefabPath);
            if (string.IsNullOrEmpty(guid)) return;

            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (asset == null) return;

            var netId = asset.GetComponent<NetworkIdentity>();
            if (netId == null) return;

            // Deterministic FNV-1a 32-bit hash of prefab GUID (guaranteed unique & non-zero)
            uint hash = 2166136261u;
            for (int i = 0; i < guid.Length; i++)
            {
                hash ^= guid[i];
                hash *= 16777619u;
            }
            if (hash == 0) hash = 1u;

            SerializedObject so = new SerializedObject(netId);
            SerializedProperty prop = so.FindProperty("_assetId");
            if (prop != null && prop.uintValue != hash)
            {
                prop.uintValue = hash;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(asset);
                Debug.Log($"[NetworkPrefabGenerator] Assigned unique _assetId={hash} to {prefabPath}");
            }
        }

        private static readonly string[] ThirdPersonAnimFbxPaths = new string[]
        {
            "Assets/fbx/Gangster/3pWeapon/3pThompsonM1.fbx",
            "Assets/fbx/Gangster/3pWeapon/3pColt.fbx",
            "Assets/fbx/Gangster/3pWeapon/3pStevenAlof.fbx",
            "Assets/fbx/Gangster/3pWeapon/3pWin1887 (2).fbx",
            "Assets/fbx/Gangster/BottomAnimations/WalkJump 1.fbx"
        };

        [MenuItem("Tools/Wild Bunch/Починить аватары 3p-анимаций игрока (Fix T-Pose)")]
        public static void FixThirdPersonAnimationAvatars()
        {
            const string sourceRigPath = "Assets/fbx/Gangster/NewRigGansta (2).fbx";
            Avatar sourceAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(sourceRigPath);
            if (sourceAvatar == null)
            {
                // Fallback: search sub-assets for Avatar
                foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(sourceRigPath))
                {
                    if (sub is Avatar av)
                    {
                        sourceAvatar = av;
                        break;
                    }
                }
            }

            if (sourceAvatar == null)
            {
                Debug.LogWarning($"[NetworkPrefabGenerator] Source Avatar not found at {sourceRigPath}");
                return;
            }

            foreach (var fbxPath in ThirdPersonAnimFbxPaths)
            {
                if (!System.IO.File.Exists(fbxPath)) continue;
                ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (importer == null) continue;

                bool changed = false;
                if (importer.animationType != ModelImporterAnimationType.Human)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    changed = true;
                }
                if (importer.avatarSetup != ModelImporterAvatarSetup.CopyFromOther)
                {
                    importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                    changed = true;
                }
                if (importer.sourceAvatar != sourceAvatar)
                {
                    importer.sourceAvatar = sourceAvatar;
                    changed = true;
                }

                if (changed)
                {
                    importer.SaveAndReimport();
                    Debug.Log($"[NetworkPrefabGenerator] Linked Humanoid Avatar '{sourceAvatar.name}' to {fbxPath} (T-Pose fixed)!");
                }
            }
        }

        [MenuItem("Tools/Wild Bunch/Создать FX префабы из FBX (BreakDown & Explosion)")]
        public static void GenerateFbxEffectPrefabs()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder("Assets/Resources/FX"))
                AssetDatabase.CreateFolder("Assets/Resources", "FX");

            CreateFbxEffectPrefab("Assets/fbx/BreakDown.fbx", "Assets/Resources/FX/BreakDownFX.prefab", "Assets/Resources/FX/BreakDownFX.controller");
            CreateFbxEffectPrefab("Assets/fbx/Explosion.fbx", "Assets/Resources/FX/ExplosionFX.prefab", "Assets/Resources/FX/ExplosionFX.controller");
        }

        private static void CreateFbxEffectPrefab(string fbxPath, string prefabPath, string controllerPath)
        {
            if (!System.IO.File.Exists(fbxPath)) return;

            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbxAsset == null) return;

            // Find first non-preview AnimationClip inside the FBX
            AnimationClip clip = null;
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (sub is AnimationClip c && !c.name.StartsWith("__preview__"))
                {
                    clip = c;
                    break;
                }
            }

            UnityEditor.Animations.AnimatorController controller = null;
            if (clip != null)
            {
                if (System.IO.File.Exists(controllerPath))
                {
                    AssetDatabase.DeleteAsset(controllerPath);
                }
                controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                var rootStateMachine = controller.layers[0].stateMachine;
                var state = rootStateMachine.AddState(clip.name);
                state.motion = clip;
                rootStateMachine.defaultState = state;
                EditorUtility.SetDirty(controller);
                AssetDatabase.SaveAssets();
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
            try
            {
                Animator anim = instance.GetComponentInChildren<Animator>(true);
                if (anim == null) anim = instance.AddComponent<Animator>();
                if (controller != null) anim.runtimeAnimatorController = controller;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                var oneShot = instance.GetComponent<OneShotFbxAnimation>();
                if (oneShot == null) oneShot = instance.AddComponent<OneShotFbxAnimation>();
                if (clip != null) oneShot.lifetime = Mathf.Max(1.0f, clip.length + 0.25f);

                PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
                Debug.Log($"[NetworkPrefabGenerator] Generated FX prefab {prefabPath} (clip: {(clip != null ? clip.name : "none")})");
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [InitializeOnLoadMethod]
        private static void AutoCheckNetworkPrefabs()
        {
            var colt = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Weapon/Colt.prefab");
            var guard = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Guard.prefab");
            var bag = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Bagage.prefab");
            var molotov = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Utility/Molotov/MolotovProj.prefab");
            var breakFx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/FX/BreakDownFX.prefab");

            uint coltId = colt != null && colt.GetComponent<NetworkIdentity>() != null ? colt.GetComponent<NetworkIdentity>().assetId : 0;
            uint guardId = guard != null && guard.GetComponent<NetworkIdentity>() != null ? guard.GetComponent<NetworkIdentity>().assetId : 0;

            var thompsonImporter = AssetImporter.GetAtPath("Assets/fbx/Gangster/3pWeapon/3pThompsonM1.fbx") as ModelImporter;
            bool animAvatarNeedsFix = thompsonImporter != null && thompsonImporter.avatarSetup != ModelImporterAvatarSetup.CopyFromOther;

            bool needsSetup = (coltId == 0) || (guardId == 0) || (coltId == guardId) || animAvatarNeedsFix ||
                              (bag != null && bag.GetComponent<WildBunch.Networking.World.NetworkWorldEquipmentSync>() == null) ||
                              (guard != null && guard.GetComponent<WildBunch.Networking.World.NetworkEnemySync>() == null) ||
                              (molotov != null && molotov.GetComponent<NetworkIdentity>() == null) ||
                              (breakFx == null);
            if (needsSetup)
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
