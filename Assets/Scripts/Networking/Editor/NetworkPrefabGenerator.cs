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

        [MenuItem("Tools/Wild Bunch/Sync Scene Player (Синхронизировать игрока)", false, 3)]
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

        [MenuItem("Tools/Wild Bunch/Network Setup/Generate Network World State Prefab", false, 102)]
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

        [MenuItem("Tools/Wild Bunch/Network Setup/Generate Network Player Prefab", false, 101)]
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

        [MenuItem("Tools/Wild Bunch/Network Setup/Setup Network Equipment & Prefabs", false, 100)]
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

                        // Remove NetworkAnimator if present; NetworkEnemySync drives the Humanoid Animator cleanly
                        var oldNetAnim = root.GetComponent<NetworkAnimator>();
                        if (oldNetAnim != null)
                        {
                            Object.DestroyImmediate(oldNetAnim, true);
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

            // 5c. Ensure PlayerModel 1.prefab and NetworkPlayer.prefab have ThirdPersonHandAnchor with 3p visual models
            SetupThirdPersonHandModels();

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

        [MenuItem("Tools/Wild Bunch/Network Setup/Fix 3p Animation Avatars (T-Pose)", false, 103)]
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

            // Also repair any broken/missing AnimationClip references inside PlayerAnim.controller (Colt/Shotgun/Base)
            FixPlayerAnimControllerClips();

            // Configure Walk_Start (0..30) -> Walk_Loop (30..end) and wire NewGenAnims/Colt_Gang.fbx
            SetupWalkStartLoopAndColtGang();
        }

        [MenuItem("Tools/Wild Bunch/Network Setup/Setup Walk Start-Loop & NewGenAnims", false, 106)]
        public static void SetupWalkStartLoopAndColtGang()
        {
            const string walkFbx = "Assets/fbx/Gangster/BottomAnimations/WalkJump 1.fbx";
            const string coltGangFbx = "Assets/fbx/NewGenAnims/Avatars/Colt_Gang.fbx";
            const string thompsonGangFbx = "Assets/fbx/NewGenAnims/Avatars/Thompson_Gang.fbx";
            const string stevensGangFbx = "Assets/fbx/NewGenAnims/Avatars/Stevens_Gang.fbx";
            const string controllerPath = "Assets/fbx/Anim/PlayerAnim.controller";

            var controller = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(controllerPath);
            if (controller == null) return;

            bool modified = false;

            // 1. Keep Base Layer Walk using full Armature|Walk from WalkJump 1.fbx (0..60 legs loop)
            AnimationClip fullBaseWalk = FindExactClip(walkFbx, "Armature|Walk");
            if (fullBaseWalk != null)
            {
                if (RestoreDirectWalkOnLayer(controller, "Base Layer", "Idle", "Walk_Start", "Walk", fullBaseWalk))
                {
                    modified = true;
                }
            }

            // 2. Wire all NewGenAnims weapon sets (Walk_Start 0..30 -> Walk_Loop 30..end + Idle/Fire/Reload)
            if (WireNewGenAnimWeapon(controller, coltGangFbx, "Colt Layer", "Colt", 30f))
            {
                modified = true;
            }
            if (WireNewGenAnimWeapon(controller, thompsonGangFbx, "Thompson Layer", "Thompson", 30f))
            {
                modified = true;
            }
            if (WireNewGenAnimWeapon(controller, stevensGangFbx, "Shotgun Layer", "Shotgun", 30f))
            {
                modified = true;
            }

            // 3. Remove dead/unused "Upper Layer" if it only holds empty Armature|FlyAnim
            var layers = new System.Collections.Generic.List<UnityEditor.Animations.AnimatorControllerLayer>(controller.layers);
            for (int i = layers.Count - 1; i >= 0; i--)
            {
                if (layers[i].name == "Upper Layer")
                {
                    bool allEmpty = true;
                    if (layers[i].stateMachine != null)
                    {
                        foreach (var cs in layers[i].stateMachine.states)
                        {
                            if (cs.state != null && cs.state.motion != null)
                            {
                                allEmpty = false;
                                break;
                            }
                        }
                    }
                    if (allEmpty)
                    {
                        layers.RemoveAt(i);
                        controller.layers = layers.ToArray();
                        modified = true;
                        Debug.Log("[NetworkPrefabGenerator] Removed unused empty 'Upper Layer' from PlayerAnim.controller.");
                    }
                }
            }

            // 4. Add Speed / Fire / Reload parameters & transitions to NewGenAnims paired weapon controllers
            ConfigurePairedWeaponController("Assets/fbx/NewGenAnims/Controllers/Colt.controller");
            ConfigurePairedWeaponController("Assets/fbx/NewGenAnims/Controllers/Thompson.controller");
            ConfigurePairedWeaponController("Assets/fbx/NewGenAnims/Controllers/Stevens.controller");

            if (modified)
            {
                EditorUtility.SetDirty(controller);
                AssetDatabase.SaveAssets();
                Debug.Log("[NetworkPrefabGenerator] Wired NewGenAnims (Colt + Thompson + Stevens) with Walk_Start -> Walk_Loop into PlayerAnim.controller!");
            }
        }

        private static bool WireNewGenAnimWeapon(
            UnityEditor.Animations.AnimatorController controller,
            string gangFbxPath,
            string layerName,
            string statePrefix,
            float walkSplitFrame)
        {
            if (!System.IO.File.Exists(gangFbxPath)) return false;

            SplitWalkTakeIntoStartAndLoop(gangFbxPath, walkSplitFrame);

            AnimationClip idleClip = FindBestClip(gangFbxPath, "Idle");
            AnimationClip walkStart = FindExactClip(gangFbxPath, "Walk_Start");
            AnimationClip walkLoop = FindExactClip(gangFbxPath, "Walk_Loop");
            AnimationClip fireClip = FindBestClip(gangFbxPath, "Fire");
            AnimationClip reloadClip = FindBestClip(gangFbxPath, "Reload");

            bool modified = false;
            foreach (var layer in controller.layers)
            {
                if (layer.name != layerName || layer.stateMachine == null) continue;
                foreach (var cs in layer.stateMachine.states)
                {
                    var st = cs.state;
                    if (st == null) continue;
                    if (st.name == $"{statePrefix}_Idle" && idleClip != null && st.motion != idleClip) { st.motion = idleClip; modified = true; }
                    else if (st.name == $"{statePrefix}_Fire" && fireClip != null && st.motion != fireClip) { st.motion = fireClip; modified = true; }
                    else if (st.name == $"{statePrefix}_Reload" && reloadClip != null && st.motion != reloadClip) { st.motion = reloadClip; modified = true; }
                }
            }

            if (walkStart != null && walkLoop != null)
            {
                if (WireWalkStartAndLoopOnLayer(controller, layerName, $"{statePrefix}_Idle", $"{statePrefix}_Walk_Start", $"{statePrefix}_Walk", walkStart, walkLoop))
                {
                    modified = true;
                }
            }

            return modified;
        }

        private static void ConfigurePairedWeaponController(string controllerPath)
        {
            if (!System.IO.File.Exists(controllerPath)) return;
            var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(controllerPath);
            if (ctrl == null || ctrl.layers.Length == 0 || ctrl.layers[0].stateMachine == null) return;

            bool hasSpeed = false, hasFire = false, hasReload = false;
            foreach (var p in ctrl.parameters)
            {
                if (p.name == "Speed") hasSpeed = true;
                if (p.name == "Fire") hasFire = true;
                if (p.name == "Reload") hasReload = true;
            }

            bool changed = false;
            if (!hasSpeed) { ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float); changed = true; }
            if (!hasFire) { ctrl.AddParameter("Fire", AnimatorControllerParameterType.Trigger); changed = true; }
            if (!hasReload) { ctrl.AddParameter("Reload", AnimatorControllerParameterType.Trigger); changed = true; }

            var sm = ctrl.layers[0].stateMachine;
            UnityEditor.Animations.AnimatorState idleSt = null, walkSt = null, fireSt = null, reloadSt = null;
            foreach (var cs in sm.states)
            {
                if (cs.state == null) continue;
                string n = cs.state.name;
                if (n.IndexOf("Idle", System.StringComparison.OrdinalIgnoreCase) >= 0) idleSt = cs.state;
                else if (n.IndexOf("Walk", System.StringComparison.OrdinalIgnoreCase) >= 0) walkSt = cs.state;
                else if (n.IndexOf("Fire", System.StringComparison.OrdinalIgnoreCase) >= 0) fireSt = cs.state;
                else if (n.IndexOf("Reload", System.StringComparison.OrdinalIgnoreCase) >= 0) reloadSt = cs.state;
            }

            if (idleSt != null && sm.defaultState != idleSt)
            {
                sm.defaultState = idleSt;
                changed = true;
            }

            if (idleSt != null && walkSt != null && idleSt.transitions.Length == 0)
            {
                var t1 = idleSt.AddTransition(walkSt);
                t1.hasExitTime = false;
                t1.duration = 0.1f;
                t1.AddCondition(UnityEditor.Animations.AnimatorConditionMode.Greater, 0.1f, "Speed");

                var t2 = walkSt.AddTransition(idleSt);
                t2.hasExitTime = false;
                t2.duration = 0.1f;
                t2.AddCondition(UnityEditor.Animations.AnimatorConditionMode.Less, 0.1f, "Speed");
                changed = true;
            }

            bool hasAnyFire = false, hasAnyReload = false;
            foreach (var tr in sm.anyStateTransitions)
            {
                if (fireSt != null && tr.destinationState == fireSt) hasAnyFire = true;
                if (reloadSt != null && tr.destinationState == reloadSt) hasAnyReload = true;
            }

            if (fireSt != null && !hasAnyFire)
            {
                var t = sm.AddAnyStateTransition(fireSt);
                t.hasExitTime = false;
                t.duration = 0.04f;
                t.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Fire");
                changed = true;
            }

            if (reloadSt != null && !hasAnyReload)
            {
                var t = sm.AddAnyStateTransition(reloadSt);
                t.hasExitTime = false;
                t.duration = 0.08f;
                t.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Reload");
                changed = true;
            }

            if (changed)
            {
                EditorUtility.SetDirty(ctrl);
                AssetDatabase.SaveAssets();
                Debug.Log($"[NetworkPrefabGenerator] Configured paired weapon controller parameters (Speed/Fire/Reload) on {controllerPath}!");
            }
        }

        private static bool RestoreDirectWalkOnLayer(
            UnityEditor.Animations.AnimatorController controller,
            string layerName,
            string idleStateName,
            string walkStartStateName,
            string walkStateName,
            AnimationClip fullWalkClip)
        {
            UnityEditor.Animations.AnimatorStateMachine sm = null;
            foreach (var layer in controller.layers)
            {
                if (layer.name == layerName)
                {
                    sm = layer.stateMachine;
                    break;
                }
            }
            if (sm == null) return false;

            UnityEditor.Animations.AnimatorState idleState = null;
            UnityEditor.Animations.AnimatorState walkStartState = null;
            UnityEditor.Animations.AnimatorState walkState = null;

            foreach (var cs in sm.states)
            {
                if (cs.state == null) continue;
                if (cs.state.name == idleStateName) idleState = cs.state;
                else if (cs.state.name == walkStartStateName) walkStartState = cs.state;
                else if (cs.state.name == walkStateName) walkState = cs.state;
            }

            if (idleState == null || walkState == null) return false;

            bool changed = false;
            if (walkState.motion != fullWalkClip)
            {
                walkState.motion = fullWalkClip;
                changed = true;
            }

            if (walkStartState != null)
            {
                foreach (var tr in idleState.transitions)
                {
                    if (tr.destinationState == walkStartState)
                    {
                        tr.destinationState = walkState;
                        changed = true;
                    }
                }
                sm.RemoveState(walkStartState);
                changed = true;
            }

            return changed;
        }

        private static AnimationClip FindExactClip(string fbxPath, string exactName)
        {
            if (!System.IO.File.Exists(fbxPath)) return null;
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (sub is AnimationClip c && !c.name.StartsWith("__preview__") && c.name == exactName)
                {
                    return c;
                }
            }
            return null;
        }

        private static void SplitWalkTakeIntoStartAndLoop(string fbxPath, float splitFrame)
        {
            if (!System.IO.File.Exists(fbxPath)) return;
            ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null) return;

            var clips = importer.clipAnimations != null && importer.clipAnimations.Length > 0
                ? new System.Collections.Generic.List<ModelImporterClipAnimation>(importer.clipAnimations)
                : new System.Collections.Generic.List<ModelImporterClipAnimation>(importer.defaultClipAnimations);

            if (clips.Count == 0) return;

            bool changed = false;
            ModelImporterClipAnimation walkSource = null;
            bool hasWalkStart = false;
            bool hasWalkLoop = false;

            for (int i = 0; i < clips.Count; i++)
            {
                var c = clips[i];
                if (c.name == "Walk_Start") hasWalkStart = true;
                if (c.name == "Walk_Loop") hasWalkLoop = true;

                // Ensure Idle clips loop smoothly
                if (c.name.IndexOf("Idle", System.StringComparison.OrdinalIgnoreCase) >= 0 && !c.loopTime)
                {
                    c.loopTime = true;
                    clips[i] = c;
                    changed = true;
                }

                if (walkSource == null &&
                    c.takeName.IndexOf("Walk", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
                    c.lastFrame > splitFrame + 5f)
                {
                    walkSource = c;
                }
            }

            if (walkSource != null)
            {
                if (!hasWalkStart)
                {
                    var startClip = new ModelImporterClipAnimation
                    {
                        name = "Walk_Start",
                        takeName = walkSource.takeName,
                        firstFrame = walkSource.firstFrame,
                        lastFrame = splitFrame,
                        loopTime = false,
                        lockRootHeightY = walkSource.lockRootHeightY,
                        keepOriginalPositionY = walkSource.keepOriginalPositionY,
                        keepOriginalOrientation = walkSource.keepOriginalOrientation,
                        keepOriginalPositionXZ = walkSource.keepOriginalPositionXZ
                    };
                    clips.Add(startClip);
                    changed = true;
                }

                if (!hasWalkLoop)
                {
                    var loopClip = new ModelImporterClipAnimation
                    {
                        name = "Walk_Loop",
                        takeName = walkSource.takeName,
                        firstFrame = splitFrame,
                        lastFrame = walkSource.lastFrame,
                        loopTime = true,
                        lockRootHeightY = walkSource.lockRootHeightY,
                        keepOriginalPositionY = walkSource.keepOriginalPositionY,
                        keepOriginalOrientation = walkSource.keepOriginalOrientation,
                        keepOriginalPositionXZ = walkSource.keepOriginalPositionXZ
                    };
                    clips.Add(loopClip);
                    changed = true;
                }
            }

            if (changed)
            {
                importer.clipAnimations = clips.ToArray();
                importer.SaveAndReimport();
                Debug.Log($"[NetworkPrefabGenerator] Split Walk into Walk_Start (0..{splitFrame}) + Walk_Loop ({splitFrame}..end) and enabled Idle Loop on {fbxPath}!");
            }
        }

        private static bool WireWalkStartAndLoopOnLayer(
            UnityEditor.Animations.AnimatorController controller,
            string layerName,
            string idleStateName,
            string walkStartStateName,
            string walkLoopStateName,
            AnimationClip walkStartClip,
            AnimationClip walkLoopClip)
        {
            UnityEditor.Animations.AnimatorStateMachine sm = null;
            foreach (var layer in controller.layers)
            {
                if (layer.name == layerName)
                {
                    sm = layer.stateMachine;
                    break;
                }
            }
            if (sm == null) return false;

            UnityEditor.Animations.AnimatorState idleState = null;
            UnityEditor.Animations.AnimatorState walkStartState = null;
            UnityEditor.Animations.AnimatorState walkLoopState = null;

            foreach (var cs in sm.states)
            {
                if (cs.state == null) continue;
                if (cs.state.name == idleStateName) idleState = cs.state;
                else if (cs.state.name == walkStartStateName) walkStartState = cs.state;
                else if (cs.state.name == walkLoopStateName) walkLoopState = cs.state;
            }

            if (idleState == null || walkLoopState == null) return false;

            bool changed = false;

            if (walkLoopState.motion != walkLoopClip)
            {
                walkLoopState.motion = walkLoopClip;
                changed = true;
            }

            if (walkStartState == null)
            {
                walkStartState = sm.AddState(walkStartStateName, new Vector3(430f, 150f, 0f));
                changed = true;
            }

            if (walkStartState.motion != walkStartClip)
            {
                walkStartState.motion = walkStartClip;
                changed = true;
            }

            // Redirect Idle -> Walk transitions to go to Walk_Start instead
            foreach (var tr in idleState.transitions)
            {
                if (tr.destinationState == walkLoopState)
                {
                    tr.destinationState = walkStartState;
                    tr.hasExitTime = false;
                    tr.duration = 0.08f;
                    changed = true;
                }
            }

            // Ensure Walk_Start -> Walk_Loop (seamless exit time transition)
            bool hasStartToLoop = false;
            bool hasStartToIdle = false;
            foreach (var tr in walkStartState.transitions)
            {
                if (tr.destinationState == walkLoopState) hasStartToLoop = true;
                if (tr.destinationState == idleState) hasStartToIdle = true;
            }

            if (!hasStartToLoop)
            {
                var tLoop = walkStartState.AddTransition(walkLoopState);
                tLoop.hasExitTime = true;
                tLoop.exitTime = 0.95f;
                tLoop.duration = 0.05f;
                tLoop.hasFixedDuration = true;
                changed = true;
            }

            if (!hasStartToIdle)
            {
                var tIdle = walkStartState.AddTransition(idleState);
                tIdle.hasExitTime = false;
                tIdle.duration = 0.12f;
                tIdle.AddCondition(UnityEditor.Animations.AnimatorConditionMode.Less, 0.1f, "Speed");
                changed = true;
            }

            return changed;
        }

        private static AnimationClip FindBestClip(string fbxPath, params string[] keywords)
        {
            if (!System.IO.File.Exists(fbxPath)) return null;
            var clips = new System.Collections.Generic.List<AnimationClip>();
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (sub is AnimationClip c && !c.name.StartsWith("__preview__"))
                {
                    clips.Add(c);
                }
            }
            if (clips.Count == 0) return null;

            foreach (var kw in keywords)
            {
                foreach (var c in clips)
                {
                    if (c.name.IndexOf(kw, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return c;
                    }
                }
            }
            return clips[0];
        }

        private static void FixPlayerAnimControllerClips()
        {
            const string controllerPath = "Assets/fbx/Anim/PlayerAnim.controller";
            var controller = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(controllerPath);
            if (controller == null) return;

            const string walkFbx = "Assets/fbx/Gangster/BottomAnimations/WalkJump 1.fbx";
            const string coltFbx = "Assets/fbx/Gangster/3pWeapon/3pColt.fbx";
            const string thompsonFbx = "Assets/fbx/Gangster/3pWeapon/3pThompsonM1.fbx";
            const string shotgunFbx = "Assets/fbx/Gangster/3pWeapon/3pStevenAlof.fbx";

            int fixedCount = 0;
            AvatarMask upperMask = AssetDatabase.LoadAssetAtPath<AvatarMask>("Assets/fbx/Anim/UpperBody.mask");

            var layersCopy = controller.layers;
            bool layersChanged = false;
            for (int li = 0; li < layersCopy.Length; li++)
            {
                if (layersCopy[li].name == "Hammer Layer" && layersCopy[li].avatarMask == null && upperMask != null)
                {
                    layersCopy[li].avatarMask = upperMask;
                    layersChanged = true;
                    fixedCount++;
                    Debug.Log("[NetworkPrefabGenerator] Assigned UpperBody.mask to Hammer Layer so legs keep walking while holding/swinging hammer.");
                }
            }
            if (layersChanged)
            {
                controller.layers = layersCopy;
            }

            foreach (var layer in controller.layers)
            {
                if (layer.stateMachine == null) continue;
                foreach (var childState in layer.stateMachine.states)
                {
                    var st = childState.state;
                    if (st == null || st.motion != null) continue;

                    AnimationClip replacement = null;
                    string sname = st.name;

                    if (layer.name == "Base Layer")
                    {
                        if (sname.Contains("Idle")) replacement = FindBestClip(walkFbx, "Idle", "Stand", "Walk");
                        else if (sname.Contains("Walk")) replacement = FindBestClip(walkFbx, "Walk", "Run");
                        else if (sname.Contains("Jump")) replacement = FindBestClip(walkFbx, "Jump");
                    }
                    else if (layer.name == "Colt Layer")
                    {
                        if (sname.Contains("Fire")) replacement = FindBestClip(coltFbx, "Fire", "Shoot");
                        else if (sname.Contains("Reload")) replacement = FindBestClip(coltFbx, "Reload");
                        else if (sname.Contains("Walk")) replacement = FindBestClip(coltFbx, "Walk", "Idle", "Up", "Aim");
                        else replacement = FindBestClip(coltFbx, "Idle", "Up", "Aim", "Down");
                    }
                    else if (layer.name == "Thompson Layer")
                    {
                        if (sname.Contains("Fire")) replacement = FindBestClip(thompsonFbx, "Fire", "Shoot");
                        else if (sname.Contains("Reload")) replacement = FindBestClip(thompsonFbx, "Reload");
                        else if (sname.Contains("Walk")) replacement = FindBestClip(thompsonFbx, "Walk", "Idle", "Up", "Aim");
                        else replacement = FindBestClip(thompsonFbx, "Idle", "Up", "Aim", "Down");
                    }
                    else if (layer.name == "Shotgun Layer")
                    {
                        if (sname.Contains("Fire")) replacement = FindBestClip(shotgunFbx, "Fire", "Shoot");
                        else if (sname.Contains("Reload")) replacement = FindBestClip(shotgunFbx, "Reload");
                        else if (sname.Contains("Walk")) replacement = FindBestClip(shotgunFbx, "Walk", "Idle", "Up", "Aim");
                        else replacement = FindBestClip(shotgunFbx, "Idle", "Up", "Aim", "Down");
                    }

                    if (replacement != null)
                    {
                        st.motion = replacement;
                        fixedCount++;
                        Debug.Log($"[NetworkPrefabGenerator] Repaired missing clip on {layer.name}/{st.name} -> {replacement.name}");
                    }
                }
            }

            if (fixedCount > 0)
            {
                EditorUtility.SetDirty(controller);
                AssetDatabase.SaveAssets();
                Debug.Log($"[NetworkPrefabGenerator] Repaired {fixedCount} missing AnimationClip references in PlayerAnim.controller!");
            }
        }

        [MenuItem("Tools/Wild Bunch/Network Setup/Setup New Enemy Model", false, 104)]
        public static void SetupNewEnemyModelAndAnimations()
        {
            string enemyFbxPath = System.IO.File.Exists("Assets/fbx/Gangster/enemy 1.fbx")
                ? "Assets/fbx/Gangster/enemy 1.fbx"
                : "Assets/fbx/Gangster/enemy.fbx";
            const string playerAnimControllerPath = "Assets/fbx/Anim/PlayerAnim.controller";
            const string sourceRigPath = "Assets/fbx/Gangster/NewRigGansta (2).fbx";

            if (!System.IO.File.Exists(enemyFbxPath))
            {
                Debug.LogWarning($"[NetworkPrefabGenerator] New enemy model not found at {enemyFbxPath}");
                return;
            }

            // 1. Configure enemy 1.fbx as Humanoid linked to NewRigGansta (2) Avatar (exact same 51 Rigify bones!)
            Avatar sourceAvatar = null;
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(sourceRigPath))
            {
                if (sub is Avatar av && av.isValid && av.isHuman)
                {
                    sourceAvatar = av;
                    break;
                }
            }

            ModelImporter importer = AssetImporter.GetAtPath(enemyFbxPath) as ModelImporter;
            if (importer != null)
            {
                bool changed = false;
                if (importer.animationType != ModelImporterAnimationType.Human)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    changed = true;
                }

                if (sourceAvatar != null)
                {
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
                }
                else if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
                {
                    importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    changed = true;
                }

                if (changed)
                {
                    importer.SaveAndReimport();
                    Debug.Log($"[NetworkPrefabGenerator] Configured {enemyFbxPath} as Humanoid ({(sourceAvatar != null ? "CopyFromOther: " + sourceAvatar.name : "CreateFromThisModel")}).");
                }
            }

            GameObject enemyFbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(enemyFbxPath);
            RuntimeAnimatorController playerController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(playerAnimControllerPath);
            if (enemyFbxAsset == null)
            {
                Debug.LogError($"[NetworkPrefabGenerator] Failed to load GameObject from {enemyFbxPath}");
                return;
            }

            // 2. Replace visual model on Guard.prefab, Assaulter.prefab, Elite.prefab
            foreach (var prefabPath in EnemyPrefabPaths)
            {
                if (!System.IO.File.Exists(prefabPath)) continue;

                GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    // Remove any root Animator or NetworkAnimator (child EnemyModel holds the Humanoid Animator)
                    var rootAnim = root.GetComponent<Animator>();
                    if (rootAnim != null) Object.DestroyImmediate(rootAnim, true);

                    var oldNetAnim = root.GetComponent<NetworkAnimator>();
                    if (oldNetAnim != null) Object.DestroyImmediate(oldNetAnim, true);

                    // Collect children to remove vs preserve
                    var toRemove = new System.Collections.Generic.List<GameObject>();
                    var weaponChildren = new System.Collections.Generic.List<Transform>();

                    for (int i = 0; i < root.transform.childCount; i++)
                    {
                        Transform child = root.transform.GetChild(i);
                        string cname = child.name;

                        // Always keep gameplay hitboxes, fire point, and existing EnemyWeaponSocket
                        if (cname == "BodyDamageHitbox" || cname == "HeadDamageHitbox" ||
                            cname == "FirePoint" || cname == "OverheadDebugText" ||
                            cname == "EnemyWeaponSocket")
                        {
                            continue;
                        }

                        // Keep weapon visual children (e.g. Revolver_remove, Colt, Thompson, Winchester, Shotgun)
                        string lower = cname.ToLowerInvariant();
                        bool isWeapon = lower.Contains("revolver") || lower.Contains("colt") ||
                                        lower.Contains("thompson") || lower.Contains("tompson") ||
                                        lower.Contains("winchester") || lower.Contains("win1887") ||
                                        lower.Contains("steven") || lower.Contains("shotgun") ||
                                        lower.Contains("gun") || lower.Contains("weapon") ||
                                        lower.Contains("rifle") || lower.Contains("pistol");
                        if (isWeapon)
                        {
                            weaponChildren.Add(child);
                            continue;
                        }

                        // Everything else is an old visual model or previous EnemyModel instance -> replace
                        toRemove.Add(child.gameObject);
                    }

                    foreach (var oldObj in toRemove)
                    {
                        Object.DestroyImmediate(oldObj);
                    }

                    // Instantiate new rigged enemy 1.fbx model as child "EnemyModel"
                    GameObject modelInstance = (GameObject)PrefabUtility.InstantiatePrefab(enemyFbxAsset);
                    modelInstance.name = "EnemyModel";
                    modelInstance.transform.SetParent(root.transform, false);
                    modelInstance.transform.localPosition = Vector3.zero;
                    modelInstance.transform.localRotation = Quaternion.identity;
                    modelInstance.transform.localScale = new Vector3(1f, 1.3f, 1f);
                    modelInstance.transform.SetAsFirstSibling();

                    Animator anim = modelInstance.GetComponent<Animator>();
                    if (anim == null) anim = modelInstance.AddComponent<Animator>();
                    if (playerController != null) anim.runtimeAnimatorController = playerController;
                    if (sourceAvatar != null) anim.avatar = sourceAvatar;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                    // Put weapon children inside unscaled EnemyWeaponSocket at root (so 100x Blender bone scale never blows them up!)
                    if (weaponChildren.Count > 0)
                    {
                        Transform weaponSocket = root.transform.Find("EnemyWeaponSocket");
                        if (weaponSocket == null)
                        {
                            GameObject wsObj = new GameObject("EnemyWeaponSocket");
                            weaponSocket = wsObj.transform;
                            weaponSocket.SetParent(root.transform, false);
                            weaponSocket.localPosition = new Vector3(0.35f, 1.15f, 0.35f);
                            weaponSocket.localRotation = Quaternion.identity;
                            weaponSocket.localScale = Vector3.one;
                        }

                        foreach (var w in weaponChildren)
                        {
                            w.SetParent(weaponSocket, true);
                            w.localPosition = Vector3.zero;
                        }
                    }

                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                    Debug.Log($"[NetworkPrefabGenerator] Updated {prefabPath} with rigged EnemyModel ({enemyFbxPath}) + PlayerAnim.controller!");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }

        private struct ThirdPersonModelSpec
        {
            public string ChildName;
            public string ItemName;
            public string[] Aliases;
            public string SourcePrefabPath;
            public Vector3 DefaultLocalPos;
            public Vector3 DefaultLocalEuler;
            public Vector3 DefaultLocalScale;

            public ThirdPersonModelSpec(string childName, string itemName, string[] aliases, string prefabPath,
                Vector3 pos, Vector3 euler, Vector3 scale)
            {
                ChildName = childName;
                ItemName = itemName;
                Aliases = aliases;
                SourcePrefabPath = prefabPath;
                DefaultLocalPos = pos;
                DefaultLocalEuler = euler;
                DefaultLocalScale = scale;
            }
        }

        private static readonly ThirdPersonModelSpec[] ThirdPersonItemSpecs = new ThirdPersonModelSpec[]
        {
            new ThirdPersonModelSpec("3p_Colt", "Кольт", new[] { "Colt" },
                "Assets/Prefabs/Weapon/Colt.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Pistol", "Пистолет", new[] { "Pistol", "Револьвер", "Revolver" },
                "Assets/Prefabs/Weapon/Pistol.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Thompson", "Томпсон", new[] { "Tompson", "Thompson" },
                "Assets/Prefabs/Weapon/Tompson.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Winchester", "Винчестер", new[] { "Win1887", "Winchester" },
                "Assets/Prefabs/Weapon/Win1887.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Stevens", "Стивенс", new[] { "Stevens", "Дробовик", "Shotgun" },
                "Assets/Prefabs/Weapon/Stevens.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Hammer", "Молот", new[] { "Hammer", "Кувалд" },
                "Assets/Prefabs/Hummer.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Bag", "Сумка", new[] { "Bag", "Мешок" },
                "Assets/Prefabs/Bagage.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Dynamite", "Динамит", new[] { "Dynamite" },
                "Assets/Prefabs/Utility/Dynamite_prefabs/DynamiteEqnt.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Mine", "Мина", new[] { "Mine" },
                "Assets/Prefabs/Utility/Mine/MineEqnt.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Barricade", "Баррикада", new[] { "Barricade" },
                "Assets/Prefabs/Utility/Barricade/BarricadeEqnt.prefab", Vector3.zero, Vector3.zero, Vector3.one),
            new ThirdPersonModelSpec("3p_Molotov", "Молотов", new[] { "Molotov" },
                "Assets/Prefabs/Utility/Molotov/MolotovEqnt.prefab", Vector3.zero, Vector3.zero, Vector3.one),
        };

        [MenuItem("Tools/Wild Bunch/Setup 3rd-Person Hand Models", false, 4)]
        public static void SetupThirdPersonHandModels()
        {
            SetupThirdPersonHandModelsOnPrefab(SourcePrefabPath);
            if (System.IO.File.Exists(TargetPrefabPath))
            {
                SetupThirdPersonHandModelsOnPrefab(TargetPrefabPath);
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[NetworkPrefabGenerator] SetupThirdPersonHandModels completed on PlayerModel 1.prefab and NetworkPlayer.prefab!");
        }

        private static void SetupThirdPersonHandModelsOnPrefab(string prefabPath)
        {
            if (!System.IO.File.Exists(prefabPath)) return;

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                ThirdPersonItemHolder holder = root.GetComponent<ThirdPersonItemHolder>();
                if (holder == null) holder = root.AddComponent<ThirdPersonItemHolder>();

                Transform anchor = root.transform.Find("ThirdPersonHandAnchor");
                if (anchor == null)
                {
                    GameObject anchorObj = new GameObject("ThirdPersonHandAnchor");
                    anchor = anchorObj.transform;
                    anchor.SetParent(root.transform, false);
                    anchor.localPosition = new Vector3(0.35f, 1.15f, 0.35f);
                    anchor.localRotation = Quaternion.identity;
                    anchor.localScale = Vector3.one;
                }
                holder.handAnchor = anchor;

                var newEntries = new System.Collections.Generic.List<ThirdPersonItemHolder.ItemVisualEntry>();

                foreach (var spec in ThirdPersonItemSpecs)
                {
                    Transform existingChild = anchor.Find(spec.ChildName);
                    GameObject visualObj = existingChild != null ? existingChild.gameObject : null;

                    if (visualObj == null && System.IO.File.Exists(spec.SourcePrefabPath))
                    {
                        GameObject srcAsset = AssetDatabase.LoadAssetAtPath<GameObject>(spec.SourcePrefabPath);
                        if (srcAsset != null)
                        {
                            visualObj = Object.Instantiate(srcAsset, anchor);
                            visualObj.name = spec.ChildName;
                            visualObj.transform.localPosition = spec.DefaultLocalPos;
                            visualObj.transform.localRotation = Quaternion.Euler(spec.DefaultLocalEuler);
                            visualObj.transform.localScale = spec.DefaultLocalScale;

                            // Strip components in dependency order (NetworkBehaviours -> NetworkIdentity -> Physics -> other scripts)
                            StripNonVisualComponents(visualObj);

                            visualObj.SetActive(false);
                        }
                    }
                    else if (visualObj != null)
                    {
                        // Also clean up any leftover NetworkIdentity / NetworkBehaviour on already-created 3p_* children
                        StripNonVisualComponents(visualObj);
                    }

                    if (visualObj != null)
                    {
                        newEntries.Add(new ThirdPersonItemHolder.ItemVisualEntry
                        {
                            itemName = spec.ItemName,
                            aliases = spec.Aliases,
                            visualModel = visualObj
                        });
                    }
                }

                holder.entries = newEntries;
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Debug.Log($"[NetworkPrefabGenerator] Configured ThirdPersonHandAnchor ({newEntries.Count} 3p models) on {prefabPath}.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void StripNonVisualComponents(GameObject visualObj)
        {
            if (visualObj == null) return;

            // Pass 1: Destroy all NetworkBehaviours first (they have [RequireComponent(typeof(NetworkIdentity))])
            foreach (var nb in visualObj.GetComponentsInChildren<NetworkBehaviour>(true))
            {
                if (nb != null) Object.DestroyImmediate(nb, true);
            }

            // Pass 2: Destroy all NetworkIdentities now that nothing depends on them
            foreach (var nid in visualObj.GetComponentsInChildren<NetworkIdentity>(true))
            {
                if (nid != null) Object.DestroyImmediate(nid, true);
            }

            // Pass 3: Destroy all other non-visual components (Colliders, Rigidbodies, Scripts, Animators)
            // Repeat up to 3 passes in case of remaining RequireComponent chains
            for (int pass = 0; pass < 3; pass++)
            {
                bool destroyedAny = false;
                foreach (var comp in visualObj.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null || comp is Transform || comp is MeshFilter ||
                        comp is MeshRenderer || comp is SkinnedMeshRenderer)
                    {
                        continue;
                    }
                    Object.DestroyImmediate(comp, true);
                    destroyedAny = true;
                }
                if (!destroyedAny) break;
            }
        }

        [MenuItem("Tools/Wild Bunch/Network Setup/Generate FX Prefabs (Wall & Explosion)", false, 105)]
        public static void GenerateFbxEffectPrefabs()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder("Assets/Resources/FX"))
                AssetDatabase.CreateFolder("Assets/Resources", "FX");

            if (System.IO.File.Exists("Assets/fbx/Wall.fbx"))
            {
                CreateFbxEffectPrefab("Assets/fbx/Wall.fbx", "Assets/Resources/FX/BreakDownFX.prefab", "Assets/Resources/FX/BreakDownFX.controller");
            }
            else if (System.IO.File.Exists("Assets/fbx/BreakDown.fbx"))
            {
                CreateFbxEffectPrefab("Assets/fbx/BreakDown.fbx", "Assets/Resources/FX/BreakDownFX.prefab", "Assets/Resources/FX/BreakDownFX.controller");
            }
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
            var breakFxController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Resources/FX/BreakDownFX.controller");
            bool breakFxNeedsUpdate = (breakFx == null) ||
                                      (System.IO.File.Exists("Assets/fbx/Wall.fbx") &&
                                       (breakFxController == null || breakFxController.animationClips == null || breakFxController.animationClips.Length == 0));

            uint coltId = colt != null && colt.GetComponent<NetworkIdentity>() != null ? colt.GetComponent<NetworkIdentity>().assetId : 0;
            uint guardId = guard != null && guard.GetComponent<NetworkIdentity>() != null ? guard.GetComponent<NetworkIdentity>().assetId : 0;

            var thompsonImporter = AssetImporter.GetAtPath("Assets/fbx/Gangster/3pWeapon/3pThompsonM1.fbx") as ModelImporter;
            bool animAvatarNeedsFix = thompsonImporter != null && thompsonImporter.avatarSetup != ModelImporterAvatarSetup.CopyFromOther;

            // Check if PlayerAnim.controller has any broken/missing weapon clips (e.g. Colt_Idle / Shotgun_Idle)
            bool animControllerNeedsFix = false;
            var playerAnimCtrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>("Assets/fbx/Anim/PlayerAnim.controller");
            if (playerAnimCtrl != null)
            {
                foreach (var layer in playerAnimCtrl.layers)
                {
                    if (layer.name != "Colt Layer" && layer.name != "Thompson Layer" && layer.name != "Shotgun Layer") continue;
                    if (layer.stateMachine == null) continue;
                    foreach (var cs in layer.stateMachine.states)
                    {
                        if (cs.state != null && cs.state.motion == null)
                        {
                            animControllerNeedsFix = true;
                            break;
                        }
                    }
                    if (animControllerNeedsFix) break;
                }
            }

            var sourcePlayerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
            var netPlayerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TargetPrefabPath);
            bool hasChildNetId = (sourcePlayerPrefab != null && sourcePlayerPrefab.GetComponentsInChildren<NetworkIdentity>(true).Length > 0) ||
                                 (netPlayerPrefab != null && netPlayerPrefab.GetComponentsInChildren<NetworkIdentity>(true).Length > 1);
            var sourceHolder = sourcePlayerPrefab != null ? sourcePlayerPrefab.GetComponent<ThirdPersonItemHolder>() : null;
            bool thirdPersonHolderNeedsSetup = (sourceHolder == null) || (sourceHolder.entries == null) || (sourceHolder.entries.Count < ThirdPersonItemSpecs.Length) || hasChildNetId;

            bool coltGangNeedsWalkSplit = (System.IO.File.Exists("Assets/fbx/NewGenAnims/Avatars/Colt_Gang.fbx") &&
                                           FindExactClip("Assets/fbx/NewGenAnims/Avatars/Colt_Gang.fbx", "Walk_Loop") == null) ||
                                          (System.IO.File.Exists("Assets/fbx/NewGenAnims/Avatars/Thompson_Gang.fbx") &&
                                           FindExactClip("Assets/fbx/NewGenAnims/Avatars/Thompson_Gang.fbx", "Walk_Loop") == null) ||
                                          (System.IO.File.Exists("Assets/fbx/NewGenAnims/Avatars/Stevens_Gang.fbx") &&
                                           FindExactClip("Assets/fbx/NewGenAnims/Avatars/Stevens_Gang.fbx", "Walk_Loop") == null);

            bool needsSetup = (coltId == 0) || (guardId == 0) || (coltId == guardId) || animAvatarNeedsFix || animControllerNeedsFix || coltGangNeedsWalkSplit || thirdPersonHolderNeedsSetup ||
                              (bag != null && bag.GetComponent<WildBunch.Networking.World.NetworkWorldEquipmentSync>() == null) ||
                              (guard != null && guard.GetComponent<WildBunch.Networking.World.NetworkEnemySync>() == null) ||
                              (molotov != null && molotov.GetComponent<NetworkIdentity>() == null) ||
                              breakFxNeedsUpdate;
            if (needsSetup)
            {
                EditorApplication.delayCall += () =>
                {
                    if (!EditorApplication.isPlayingOrWillChangePlaymode)
                    {
                        SetupNetworkEquipmentPrefabs();
                    }
                };
            }
        }

        [MenuItem("Tools/Wild Bunch/Build Standalone", false, 1)]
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
