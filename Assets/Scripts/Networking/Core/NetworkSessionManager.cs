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

        public static FizzySteamworks SteamTransport { get; private set; }
        public static kcp2k.KcpTransport LocalTransport { get; private set; }

        private readonly List<NetworkPlayerIdentity> m_RegisteredPlayers = new List<NetworkPlayerIdentity>();
        public IReadOnlyList<NetworkPlayerIdentity> RegisteredPlayers => m_RegisteredPlayers;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInitialize()
        {
            if (singleton != null) return;

            GameObject mgrObj = new GameObject("[NetworkSessionManager]");
            DontDestroyOnLoad(mgrObj);

            // Attach FizzySteamworks (for Steam P2P) and KcpTransport (for local 127.0.0.1 testing)
            SteamTransport = mgrObj.AddComponent<FizzySteamworks>();
            LocalTransport = mgrObj.AddComponent<kcp2k.KcpTransport>();
            LocalTransport.Port = 7777;

            Transport.active = SteamTransport;

            NetworkSessionManager netMgr = mgrObj.AddComponent<NetworkSessionManager>();
            netMgr.transport = SteamTransport;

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

            // Register NetworkWorldState prefab in spawnPrefabs so clients replicate it
            GameObject worldStatePrefab = Resources.Load<GameObject>("NetworkWorldState");
            if (worldStatePrefab != null && !netMgr.spawnPrefabs.Contains(worldStatePrefab))
            {
                netMgr.spawnPrefabs.Add(worldStatePrefab);
                var worldState = worldStatePrefab.GetComponent<WildBunch.Networking.World.NetworkWorldState>();
                if (worldState != null && worldState.registeredSpawnPrefabs != null)
                {
                    foreach (var sp in worldState.registeredSpawnPrefabs)
                    {
                        if (sp != null && !netMgr.spawnPrefabs.Contains(sp))
                        {
                            netMgr.spawnPrefabs.Add(sp);
                        }
                    }
                }
            }

            // Also attach SteamLobbyManager
            if (Lobby.SteamLobbyManager.Instance == null)
            {
                mgrObj.AddComponent<Lobby.SteamLobbyManager>();
            }

            // Also attach NetworkDebugOverlay
            if (Debug_Overlay.NetworkDebugOverlay.Instance == null)
            {
                mgrObj.AddComponent<Debug_Overlay.NetworkDebugOverlay>();
            }
        }

        public void StartLocalHost(ushort port = 7777)
        {
            if (NetworkServer.active || NetworkClient.active)
            {
                StopHost();
            }

            if (LocalTransport != null)
            {
                LocalTransport.Port = port;
                transport = LocalTransport;
                Transport.active = LocalTransport;
            }
            networkAddress = "127.0.0.1";
            StartHost();
            Debug.Log($"[NetworkSessionManager] Started Local Host on 127.0.0.1:{port}");
        }

        public void ConnectLocalClient(string host = "127.0.0.1", ushort port = 7777)
        {
            if (NetworkServer.active || NetworkClient.active)
            {
                StopClient();
            }

            if (LocalTransport != null)
            {
                LocalTransport.Port = port;
                transport = LocalTransport;
                Transport.active = LocalTransport;
            }
            networkAddress = host;
            StartClient();
            Debug.Log($"[NetworkSessionManager] Connecting to Local Host on {host}:{port}...");
        }

        public void SwitchToSteamMode()
        {
            if (SteamTransport != null)
            {
                transport = SteamTransport;
                Transport.active = SteamTransport;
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

            // Spawn authoritative NetworkWorldState
            if (World.NetworkWorldState.Instance == null)
            {
                GameObject worldStatePrefab = Resources.Load<GameObject>("NetworkWorldState");
                if (worldStatePrefab != null)
                {
                    GameObject wsObj = Instantiate(worldStatePrefab);
                    NetworkServer.Spawn(wsObj);
                    Debug.Log("[NetworkSessionManager] Authoritative NetworkWorldState spawned.");
                }
                else
                {
                    Debug.LogWarning("[NetworkSessionManager] NetworkWorldState prefab not found in Resources. Will be spawned when available.");
                }
            }
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            Debug.Log("[NetworkSessionManager] Network Server stopped.");
            m_RegisteredPlayers.Clear();
            ConnectedPlayerCount = 0;

            if (World.NetworkWorldState.Instance != null)
            {
                NetworkServer.Destroy(World.NetworkWorldState.Instance.gameObject);
            }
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
            Vector3 spawnPosition = Vector3.zero;
            Quaternion spawnRotation = Quaternion.identity;

            if (conn.connectionId == 0)
            {
                // Для ХОСТА: заменяем оффлайн-игрока на полноценный сетевой префаб с сохранением точной позиции
                PlayerMovement existingPlayer = FindAnyObjectByType<PlayerMovement>();
                if (existingPlayer != null)
                {
                    spawnPosition = existingPlayer.transform.position;
                    spawnRotation = existingPlayer.transform.rotation;
                    Destroy(existingPlayer.gameObject);
                }
                else if (GameManager.Instance != null && GameManager.Instance.motelSpawnPoint != null)
                {
                    spawnPosition = GameManager.Instance.motelSpawnPoint.position;
                    spawnRotation = GameManager.Instance.motelSpawnPoint.rotation;
                }
            }
            else
            {
                // Для КЛИЕНТОВ: спавним около точки спавна мотеля/лобби/банка со смещением
                if (GameManager.Instance != null)
                {
                    if (GameManager.Instance.isHeistActive && LevelGenerator.Instance != null && LevelGenerator.Instance.vanSpawnPoint != null)
                    {
                        spawnPosition = LevelGenerator.Instance.vanSpawnPoint.position + Vector3.up * 1.5f;
                        spawnRotation = LevelGenerator.Instance.vanSpawnPoint.rotation;
                    }
                    else if (GameManager.Instance.isInLobby && GameManager.Instance.lobbySpawnPoint != null)
                    {
                        spawnPosition = GameManager.Instance.lobbySpawnPoint.position;
                        spawnRotation = GameManager.Instance.lobbySpawnPoint.rotation;
                    }
                    else if (GameManager.Instance.motelSpawnPoint != null)
                    {
                        spawnPosition = GameManager.Instance.motelSpawnPoint.position;
                        spawnRotation = GameManager.Instance.motelSpawnPoint.rotation;
                    }
                    else if (GameManager.Instance.playerTransform != null)
                    {
                        spawnPosition = GameManager.Instance.playerTransform.position;
                        spawnRotation = GameManager.Instance.playerTransform.rotation;
                    }
                }

                int clientIndex = numPlayers;
                Vector3 offset = new Vector3((clientIndex % 2 == 0 ? 1.5f : -1.5f) * ((clientIndex + 1) / 2), 0.1f, -1.0f);
                spawnPosition += offset;

                // Защита от спавна под полом: лучом вниз корректируем Y
                if (Physics.Raycast(spawnPosition + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 10f, LayerMask.GetMask("Default", "Ground", "Room"), QueryTriggerInteraction.Ignore))
                {
                    spawnPosition.y = hit.point.y + 0.1f;
                }
            }

            if (playerPrefab == null)
            {
                playerPrefab = Resources.Load<GameObject>("NetworkPlayer");
            }

            GameObject playerObj = Instantiate(playerPrefab, spawnPosition, spawnRotation);
            playerObj.transform.localScale = Vector3.one;

            CharacterController cc = playerObj.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            playerObj.transform.position = spawnPosition;
            playerObj.transform.rotation = spawnRotation;
            if (cc != null) cc.enabled = true;

            NetworkServer.AddPlayerForConnection(conn, playerObj);

            NetworkPlayerIdentity netPlayer = playerObj.GetComponent<NetworkPlayerIdentity>();
            if (netPlayer != null && !m_RegisteredPlayers.Contains(netPlayer))
            {
                m_RegisteredPlayers.Add(netPlayer);
            }

            Debug.Log($"[NetworkSessionManager] Player spawned for connId={conn.connectionId} at {spawnPosition}");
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
