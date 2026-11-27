using System.Collections.Generic;
using UnityEngine;
using Mirror;
using Mirror.FizzySteam;
using WildBunch.Networking.Config;
using WildBunch.Networking.Players;

namespace WildBunch.Networking.Core
{
    /// <summary>
    /// Custom NetworkManager managing co-op lifecycle, FizzySteamworks transport,
    /// player spawning and session state.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkSessionManager : NetworkManager
    {
        public static new NetworkSessionManager Instance { get; private set; }

        public static int ConnectedPlayerCount { get; private set; }

        private readonly List<NetworkPlayerIdentity> m_RegisteredPlayers = new List<NetworkPlayerIdentity>();
        public IReadOnlyList<NetworkPlayerIdentity> RegisteredPlayers => m_RegisteredPlayers;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInitialize()
        {
            if (singleton != null) return;

            GameObject mgrObj = new GameObject("[NetworkSessionManager]");
            DontDestroyOnLoad(mgrObj);

            // Attach FizzySteamworks transport
            FizzySteamworks transport = mgrObj.AddComponent<FizzySteamworks>();
            Transport.active = transport;

            NetworkSessionManager netMgr = mgrObj.AddComponent<NetworkSessionManager>();
            netMgr.transport = transport;

            // Load default network player prefab from Resources
            GameObject playerPrefab = Resources.Load<GameObject>("NetworkPlayer");
            if (playerPrefab == null)
            {
                playerPrefab = Resources.Load<GameObject>("Player");
            }
            if (playerPrefab != null)
            {
                netMgr.playerPrefab = playerPrefab;
            }

            netMgr.autoCreatePlayer = true;
            netMgr.dontDestroyOnLoad = true;

            // Also attach SteamLobbyManager
            if (Lobby.SteamLobbyManager.Instance == null)
            {
                mgrObj.AddComponent<Lobby.SteamLobbyManager>();
            }

            // Also attach NetworkWorldState
            if (World.NetworkWorldState.Instance == null)
            {
                mgrObj.AddComponent<World.NetworkWorldState>();
            }

            // Also attach NetworkDebugOverlay
            if (Debug_Overlay.NetworkDebugOverlay.Instance == null)
            {
                mgrObj.AddComponent<Debug_Overlay.NetworkDebugOverlay>();
            }
        }

        public override void Awake()
        {
            base.Awake();

            if (Instance != null && Instance != this)
            {
                return;
            }
            Instance = this;

            NetworkSessionConfig config = NetworkSessionConfig.Instance;
            maxConnections = config != null ? config.MaxPlayers : 4;
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            Debug.Log("[NetworkSessionManager] Network Server started on host.");
            m_RegisteredPlayers.Clear();
            ConnectedPlayerCount = 0;
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            Debug.Log("[NetworkSessionManager] Network Server stopped.");
            m_RegisteredPlayers.Clear();
            ConnectedPlayerCount = 0;
        }

        public override void OnServerConnect(NetworkConnectionToClient conn)
        {
            base.OnServerConnect(conn);
            ConnectedPlayerCount++;
            Debug.Log($"[NetworkSessionManager] Client connected. ID={conn.connectionId}, Total={ConnectedPlayerCount}");
        }

        public override void OnServerDisconnect(NetworkConnectionToClient conn)
        {
            ConnectedPlayerCount = Mathf.Max(0, ConnectedPlayerCount - 1);
            Debug.Log($"[NetworkSessionManager] Client disconnected. ID={conn.connectionId}, Remaining={ConnectedPlayerCount}");

            if (conn.identity != null)
            {
                NetworkPlayerIdentity playerIdentity = conn.identity.GetComponent<NetworkPlayerIdentity>();
                if (playerIdentity != null)
                {
                    m_RegisteredPlayers.Remove(playerIdentity);
                }
            }

            base.OnServerDisconnect(conn);
        }

        public override void OnServerAddPlayer(NetworkConnectionToClient conn)
        {
            // 1. ДЛЯ ХОСТА (conn.connectionId == 0) — СОХРАНЯЕМ ТЕКУЩЕГО ИГРОКА, НИКУДА НЕ ТЕЛЕПОРТИРУЕМ!
            if (conn.connectionId == 0)
            {
                PlayerMovement existingPlayer = FindAnyObjectByType<PlayerMovement>();
                if (existingPlayer != null)
                {
                    NetworkIdentity netId = existingPlayer.GetComponent<NetworkIdentity>();
                    if (netId == null)
                    {
                        netId = existingPlayer.gameObject.AddComponent<NetworkIdentity>();
                    }

                    if (existingPlayer.GetComponent<NetworkTransformReliable>() == null)
                    {
                        var nt = existingPlayer.gameObject.AddComponent<NetworkTransformReliable>();
                        nt.syncDirection = SyncDirection.ClientToServer;
                    }

                    if (existingPlayer.GetComponent<NetworkPlayerIdentity>() == null)
                    {
                        existingPlayer.gameObject.AddComponent<NetworkPlayerIdentity>();
                    }

                    if (existingPlayer.GetComponent<NetworkItemSync>() == null)
                    {
                        existingPlayer.gameObject.AddComponent<NetworkItemSync>();
                    }

                    NetworkServer.AddPlayerForConnection(conn, existingPlayer.gameObject);

                    NetworkPlayerIdentity hostIdentity = existingPlayer.GetComponent<NetworkPlayerIdentity>();
                    if (hostIdentity != null && !m_RegisteredPlayers.Contains(hostIdentity))
                    {
                        m_RegisteredPlayers.Add(hostIdentity);
                    }

                    Debug.Log($"[NetworkSessionManager] Host player attached to existing scene object at {existingPlayer.transform.position}. Position preserved!");
                    return;
                }
            }

            // 2. ДЛЯ КЛИЕНТОВ (conn.connectionId != 0) — СПАВНИМ НА ТОЧКЕ СПАВНА СО СМЕЩЕНИЕМ!
            Transform startPos = GetStartPosition();
            Vector3 spawnPosition = Vector3.zero;
            Quaternion spawnRotation = Quaternion.identity;
            bool foundSpawn = false;

            if (startPos != null)
            {
                spawnPosition = startPos.position;
                spawnRotation = startPos.rotation;
                foundSpawn = true;
            }

            if (!foundSpawn && GameManager.Instance != null)
            {
                if (GameManager.Instance.isInLobby && GameManager.Instance.lobbySpawnPoint != null)
                {
                    spawnPosition = GameManager.Instance.lobbySpawnPoint.position;
                    spawnRotation = GameManager.Instance.lobbySpawnPoint.rotation;
                    foundSpawn = true;
                }
                else if (GameManager.Instance.motelSpawnPoint != null)
                {
                    spawnPosition = GameManager.Instance.motelSpawnPoint.position;
                    spawnRotation = GameManager.Instance.motelSpawnPoint.rotation;
                    foundSpawn = true;
                }
                else if (GameManager.Instance.playerTransform != null)
                {
                    spawnPosition = GameManager.Instance.playerTransform.position;
                    spawnRotation = GameManager.Instance.playerTransform.rotation;
                    foundSpawn = true;
                }
            }

            // Смещение для подключающихся тиммейтов вокруг точки спавна (+1.5м в сторону и чуть приподнято на 0.1м над полом)
            int clientIndex = numPlayers;
            Vector3 offset = new Vector3((clientIndex % 2 == 0 ? 1.5f : -1.5f) * ((clientIndex + 1) / 2), 0.15f, -1.0f);
            spawnPosition += offset;

            GameObject playerObj = Instantiate(playerPrefab, spawnPosition, spawnRotation);

            CharacterController cc = playerObj.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            playerObj.transform.position = spawnPosition;
            playerObj.transform.rotation = spawnRotation;
            if (cc != null) cc.enabled = true;

            NetworkServer.AddPlayerForConnection(conn, playerObj);

            NetworkPlayerIdentity netPlayer = playerObj.GetComponent<NetworkPlayerIdentity>();
            if (netPlayer != null)
            {
                m_RegisteredPlayers.Add(netPlayer);
            }

            Debug.Log($"[NetworkSessionManager] Client player spawned for connId={conn.connectionId} at {spawnPosition}");
        }

        public override void OnClientConnect()
        {
            base.OnClientConnect();
            Debug.Log("[NetworkSessionManager] Local client connected to server successfully.");
        }

        public override void OnClientDisconnect()
        {
            base.OnClientDisconnect();
            Debug.Log("[NetworkSessionManager] Local client disconnected from server.");
        }
    }
}
