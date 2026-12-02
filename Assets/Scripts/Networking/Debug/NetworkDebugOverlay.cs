using System.Collections.Generic;
using UnityEngine;
using Mirror;
using Steamworks;
using WildBunch.Networking.Steam;
using WildBunch.Networking.Lobby;
using WildBunch.Networking.Config;
using WildBunch.Networking.Core;

namespace WildBunch.Networking.Debug_Overlay
{
    /// <summary>
    /// In-game diagnostic overlay toggled with F8.
    /// Provides live network telemetry, Steam lobby controls, and player list.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkDebugOverlay : MonoBehaviour
    {
        public static NetworkDebugOverlay Instance { get; private set; }
        public static bool IsOverlayOpen => Instance != null && Instance.showOverlay;

        [SerializeField] private bool showOverlay = false;
        private string m_InputLobbyId = "";

        private Rect m_WindowRect = new Rect(20, 20, 380, 560);
        private GUIStyle m_HeaderStyle;
        private GUIStyle m_BoxStyle;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Update()
        {
            // Поддержка исключительно New Input System без вызова устаревшего UnityEngine.Input
            if (UnityEngine.InputSystem.Keyboard.current != null)
            {
                if (UnityEngine.InputSystem.Keyboard.current.f9Key.wasPressedThisFrame)
                {
                    showOverlay = !showOverlay;
                    if (showOverlay)
                    {
                        Cursor.lockState = CursorLockMode.None;
                        Cursor.visible = true;
                    }
                }
            }
        }

        private void OnGUI()
        {
            if (PlayerCamera.IsHudHiddenForRecording) return;
            if (!showOverlay) return;

            InitStyles();
            m_WindowRect = GUI.Window(9999, m_WindowRect, DrawWindow, "Wild Bunch — Сетевое кооп-меню [F9]");
        }

        private Texture2D m_SolidTexture;

        private void InitStyles()
        {
            if (m_SolidTexture == null)
            {
                m_SolidTexture = new Texture2D(1, 1);
                m_SolidTexture.SetPixel(0, 0, new Color(0.12f, 0.11f, 0.10f, 0.98f));
                m_SolidTexture.Apply();
            }

            if (m_HeaderStyle == null)
            {
                m_HeaderStyle = new GUIStyle(GUI.skin.label)
                {
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = Color.yellow }
                };
            }

            if (m_BoxStyle == null)
            {
                m_BoxStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.UpperLeft
                };
            }
        }

        private void DrawWindow(int windowId)
        {
            // Отрисовываем плотный непрозрачный фон окна (полностью устраняет шлейфы при перетаскивании)
            if (m_SolidTexture != null)
            {
                GUI.DrawTexture(new Rect(0, 0, m_WindowRect.width, m_WindowRect.height), m_SolidTexture, ScaleMode.StretchToFill);
            }

            GUILayout.BeginVertical();

            // Status block
            string netMode = "Offline";
            if (NetworkServer.active && NetworkClient.isConnected) netMode = "Host (Listen Server)";
            else if (NetworkClient.isConnected) netMode = "Client";
            else if (NetworkServer.active) netMode = "Server Only";

            GUILayout.Label($"Mode: {netMode}", m_HeaderStyle);
            GUILayout.Label($"Steam Available: {SteamBootstrap.IsSteamAvailable}");
            GUILayout.Label($"Steam User: {SteamBootstrap.CurrentPersonaName} ({SteamBootstrap.CurrentSteamId})");
            GUILayout.Label($"App ID: {SteamBootstrap.ActiveAppId}");

            bool overlayActive = SteamBootstrap.IsSteamAvailable && Steamworks.SteamUtils.IsOverlayEnabled();
            GUILayout.Label($"Steam Overlay: {(overlayActive ? "Active" : "Disabled by Steam / D3D12")}");
            if (!overlayActive)
            {
                GUILayout.Label("<color=#ffcc66>Инвайт: используйте код лобби или чат Steam</color>");
            }

            if (SteamLobbyManager.IsInLobby)
            {
                GUILayout.Label($"Lobby ID: {SteamLobbyManager.CurrentLobbyId.m_SteamID}");
                if (GUILayout.Button("Copy Lobby ID to Clipboard"))
                {
                    GUIUtility.systemCopyBuffer = SteamLobbyManager.CurrentLobbyId.m_SteamID.ToString();
                }
            }
            else
            {
                GUILayout.Label("Lobby: None");
            }

            if (NetworkClient.isConnected)
            {
                GUILayout.Label($"Ping (RTT): {(NetworkTime.rtt * 1000):F0} ms");
            }

            GUILayout.Space(10);
            GUILayout.Label("--- Actions ---", m_HeaderStyle);

            if (!SteamLobbyManager.IsInLobby && !NetworkClient.isConnected && !NetworkServer.active)
            {
                // Быстрый локальный тест на 1 ПК
                GUILayout.Label("<b>Локальный тест (без Steam / 1 ПК):</b>", m_HeaderStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Local Host (127.0.0.1)"))
                {
                    if (NetworkSessionManager.Instance != null)
                    {
                        NetworkSessionManager.Instance.StartLocalHost();
                    }
                }
                if (GUILayout.Button("Подключиться (127.0.0.1)"))
                {
                    if (NetworkSessionManager.Instance != null)
                    {
                        NetworkSessionManager.Instance.ConnectLocalClient();
                    }
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(6);
                GUILayout.Label("<b>Сетевая игра через Steam (Spacewar):</b>", m_HeaderStyle);
                if (GUILayout.Button("Create Steam Lobby (Friends Only)"))
                {
                    if (NetworkSessionManager.Instance != null) NetworkSessionManager.Instance.SwitchToSteamMode();
                    SteamLobbyManager.Instance.CreateLobby(true);
                }

                if (GUILayout.Button("Create Steam Lobby (Public)"))
                {
                    if (NetworkSessionManager.Instance != null) NetworkSessionManager.Instance.SwitchToSteamMode();
                    SteamLobbyManager.Instance.CreateLobby(false);
                }

                GUILayout.Space(6);
                GUILayout.Label("Join by Steam Lobby ID:", m_HeaderStyle);
                GUILayout.BeginHorizontal();
                m_InputLobbyId = GUILayout.TextField(m_InputLobbyId);
                if (GUILayout.Button("Paste", GUILayout.Width(60)))
                {
                    m_InputLobbyId = GUIUtility.systemCopyBuffer;
                }
                if (GUILayout.Button("Join", GUILayout.Width(60)))
                {
                    if (ulong.TryParse(m_InputLobbyId, out ulong lobbyIdNum) && lobbyIdNum > 0)
                    {
                        if (NetworkSessionManager.Instance != null) NetworkSessionManager.Instance.SwitchToSteamMode();
                        SteamLobbyManager.Instance.JoinLobby(new CSteamID(lobbyIdNum));
                    }
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                if (SteamLobbyManager.IsInLobby)
                {
                    if (SteamLobbyManager.IsHost && !NetworkServer.active)
                    {
                        if (GUILayout.Button("Start Host Game Server"))
                        {
                            var mgr = NetworkSessionManager.Instance != null 
                                ? NetworkSessionManager.Instance 
                                : (NetworkManager.singleton as NetworkSessionManager);
                            if (mgr != null) mgr.StartHost();
                        }
                    }

                    if (GUILayout.Button("Invite Friends (Overlay)"))
                    {
                        SteamLobbyManager.Instance.OpenInviteOverlay();
                    }
                }

                if (GUILayout.Button("Disconnect / Отключиться"))
                {
                    if (SteamLobbyManager.IsInLobby)
                    {
                        SteamLobbyManager.Instance.LeaveLobby();
                    }
                    if (NetworkServer.active && NetworkClient.isConnected)
                    {
                        NetworkManager.singleton.StopHost();
                    }
                    else if (NetworkClient.isConnected)
                    {
                        NetworkManager.singleton.StopClient();
                    }
                    else if (NetworkServer.active)
                    {
                        NetworkManager.singleton.StopServer();
                    }
                }
            }

            GUILayout.Space(10);
            GUILayout.Label("--- Lobby Members ---", m_HeaderStyle);

            if (SteamLobbyManager.IsInLobby && SteamLobbyManager.Instance != null)
            {
                List<CSteamID> members = SteamLobbyManager.Instance.GetCurrentMembers();
                GUILayout.Label($"Total Members: {members.Count} / {NetworkSessionConfig.Instance.MaxPlayers}");

                foreach (CSteamID member in members)
                {
                    string memberName = SteamFriends.GetFriendPersonaName(member);
                    bool isHostMember = member == SteamBootstrap.CurrentSteamId && SteamLobbyManager.IsHost;
                    GUILayout.Label($"• {memberName} {(isHostMember ? "[HOST]" : "")}");
                }
            }
            else
            {
                GUILayout.Label("No active lobby.");
            }

            GUILayout.EndVertical();
            GUI.DragWindow();
        }
    }
}
