using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ClashRoyale.Core;
using ClashRoyale.Multiplayer.Transport;
using ClashRoyale.Units;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ClashRoyale.Multiplayer
{
    public enum SessionState
    {
        Offline = 0,
        StartingHost = 1,
        StartingClient = 2,
        InLobby = 3,
        InMatch = 4,
        Stopping = 5
    }

    /// <summary>
    /// Persistent host-authoritative session controller for 1v1 multiplayer.
    /// Phase 1: lobby, transport selection (Unity Relay / Steam), connection approval with deck validation,
    /// room code exchange, Steam invitations and START GAME hook.
    /// Host = teamId 0 (blue / bottom), Client = teamId 1 (red / top).
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkSessionManager : MonoBehaviour
    {
        public static NetworkSessionManager Instance { get; private set; }

        public const string LobbyInfoMessage = "BR_LobbyInfo";
        public const string StartMatchMessage = "BR_StartMatch";
        public const int MaxPlayers = 2;

        [Header("Scene References")]
        [SerializeField] private NetworkManager networkManager;
        [SerializeField] private UnityTransport relayTransport;
        [SerializeField] private FacepunchTransport steamTransport;
        [SerializeField] private CardDatabase cardDatabase;
        [SerializeField] private LevelData fallbackLevelData;
        [SerializeField] private MultiplayerTransportKind selectedTransport = MultiplayerTransportKind.Relay;
        [SerializeField] private uint steamAppId = 480;
        [SerializeField] private float clientConnectTimeoutSeconds = 20f;

        public SessionState State { get; private set; } = SessionState.Offline;
        public MultiplayerTransportKind SelectedTransport => selectedTransport;
        public bool SupportsInvites => selectedTransport == MultiplayerTransportKind.Steam;
        public bool IsHost => _isHostRole;
        public bool GuestConnected { get; private set; }
        public bool CanStartMatch => _isHostRole && State == SessionState.InLobby && GuestConnected;

        public string JoinCode { get; private set; }
        public string LocalPlayerName { get; private set; }
        public string HostName { get; private set; }
        public string GuestName { get; private set; }
        public string StatusMessage { get; private set; }
        public string LastError { get; private set; }

        /// <summary>Local player data (name + validated deck IDs) used for the current session.</summary>
        public NetworkPlayerData LocalPlayerData { get; private set; }

        public event Action StateChanged;

        /// <summary>Raised when a Steam invitation (or +connect_lobby launch arg) is received while offline.</summary>
        public event Action<string> InviteReceived;

        private RelayTransportProvider _relayProvider;
        private SteamTransportProvider _steamProvider;
        private ITransportProvider _activeProvider;

        private CancellationTokenSource _pendingOperationCts;
        private float _clientConnectStartTime;
        private string _pendingFailureReason;
        private bool _isHostRole;
        private bool _clientStartIssued;
        private bool _handlersSubscribed;
        private bool _namedMessageHandlersRegistered;
        private bool _shutdownDone;
        private bool _initialized;
        private readonly Dictionary<ulong, NetworkPlayerData> _clientData = new Dictionary<ulong, NetworkPlayerData>();

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                // Duplicate created by reloading MainMenu while the persistent session object survives.
                if (Instance.networkManager != null && NetworkManager.Singleton != Instance.networkManager)
                {
                    Instance.networkManager.SetSingleton();
                }
                Destroy(gameObject);
                return;
            }

            Instance = this;

            if (networkManager == null) networkManager = GetComponent<NetworkManager>();
            if (relayTransport == null) relayTransport = GetComponent<UnityTransport>();
            if (steamTransport == null) steamTransport = GetComponent<FacepunchTransport>();

            DontDestroyOnLoad(gameObject);

            if (cardDatabase == null)
            {
                CardDatabase[] databases = Resources.FindObjectsOfTypeAll<CardDatabase>();
                if (databases != null && databases.Length > 0) cardDatabase = databases[0];
            }

            _relayProvider = new RelayTransportProvider(relayTransport);
            _steamProvider = new SteamTransportProvider(steamTransport, steamAppId);

            ConfigureNetworkManager();
            SubscribeNetworkEvents();
            _initialized = true;
        }

        private void Start()
        {
            if (!_initialized) return;

            // Best-effort Steam init so the overlay / invites work while sitting in the main menu.
            _steamProvider.TryInitializeForMenu();
        }

        private void OnApplicationQuit()
        {
            if (Instance != this) return;
            ShutdownAll();
        }

        private void OnDestroy()
        {
            if (Instance != this) return;

            ShutdownAll();
            UnsubscribeNetworkEvents();
            Instance = null;
        }

        private void Update()
        {
            if (!_initialized || Instance != this) return;

            _steamProvider.Tick();

            if (_steamProvider.TryConsumePendingInvite(out string inviteCode))
            {
                if (State == SessionState.Offline)
                {
                    InviteReceived?.Invoke(inviteCode);
                }
            }

            if (State == SessionState.StartingClient
                && _clientStartIssued
                && _pendingOperationCts != null
                && !_pendingOperationCts.IsCancellationRequested
                && Time.realtimeSinceStartup - _clientConnectStartTime > Mathf.Max(1f, clientConnectTimeoutSeconds))
            {
                StopSession("CONNECTION TIMED OUT. CHECK THE CODE AND NETWORK.");
            }
        }

        #region Public API

        public void SetSelectedTransport(MultiplayerTransportKind kind)
        {
            if (State != SessionState.Offline || selectedTransport == kind) return;

            selectedTransport = kind;
            LastError = null;
            StatusMessage = null;
            NotifyStateChanged();
        }

        public async Task HostAsync()
        {
            if (State != SessionState.Offline || networkManager == null) return;

            LastError = null;
            if (!TryResolveLocalDeck(out _, out string deckError))
            {
                LastError = deckError;
                NotifyStateChanged();
                return;
            }

            ITransportProvider provider = GetProvider(selectedTransport);
            if (provider == null)
            {
                LastError = "TRANSPORT NOT AVAILABLE.";
                NotifyStateChanged();
                return;
            }

            _activeProvider = provider;
            _isHostRole = true;
            _namedMessageHandlersRegistered = false;
            ResetSessionFields(keepHostRole: true);

            CancelPendingOperation();
            _pendingOperationCts = new CancellationTokenSource();
            CancellationToken token = _pendingOperationCts.Token;

            SetState(SessionState.StartingHost, "CREATING ROOM...");

            TransportPrepareResult result;
            try
            {
                result = await provider.PrepareHostAsync(networkManager, token);
            }
            catch (OperationCanceledException)
            {
                result = TransportPrepareResult.Failure(null);
            }
            catch (Exception ex)
            {
                result = TransportPrepareResult.Failure("NETWORK ERROR: " + ex.Message);
            }

            if (Instance != this) return;

            if (token.IsCancellationRequested || State != SessionState.StartingHost)
            {
                if (result != null && result.Success)
                {
                    provider.OnSessionStopped();
                }
                return;
            }

            if (result == null || !result.Success)
            {
                provider.OnSessionStopped();
                FinishWithError(string.IsNullOrEmpty(result?.Error) ? "COULD NOT CREATE ROOM." : result.Error);
                return;
            }

            JoinCode = result.JoinCode;
            LocalPlayerName = provider.GetLocalPlayerName();
            HostName = LocalPlayerName;

            if (!TryResolveLocalDeck(out List<UnitStats> deck, out deckError)
                || !BuildLocalPayload(LocalPlayerName, deck, out byte[] payload, out NetworkPlayerData localData, out deckError))
            {
                provider.OnSessionStopped();
                FinishWithError(string.IsNullOrEmpty(deckError) ? "INVALID DECK." : deckError);
                return;
            }

            LocalPlayerData = localData;
            networkManager.NetworkConfig.NetworkTransport = provider.Transport;
            networkManager.NetworkConfig.ConnectionData = payload;

            _pendingFailureReason = "FAILED TO START HOST.";
            bool started;
            try
            {
                started = networkManager.StartHost();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                started = false;
            }

            if (!started)
            {
                provider.OnSessionStopped();
                if (State != SessionState.Offline)
                {
                    FinishWithError("FAILED TO START HOST.");
                }
                return;
            }

            RegisterNamedMessageHandlers();
            _pendingFailureReason = null;
            _clientData[networkManager.LocalClientId] = localData;

            GuestConnected = false;
            GuestName = null;
            SetState(SessionState.InLobby, "WAITING FOR OPPONENT...");
        }

        public async Task JoinAsync(string joinCode)
        {
            if (State != SessionState.Offline || networkManager == null) return;

            LastError = null;
            string code = (joinCode ?? string.Empty).Trim();
            if (code.Length == 0)
            {
                LastError = "ENTER A ROOM CODE.";
                NotifyStateChanged();
                return;
            }

            if (!TryResolveLocalDeck(out List<UnitStats> deck, out string deckError))
            {
                LastError = deckError;
                NotifyStateChanged();
                return;
            }

            ITransportProvider provider = GetProvider(selectedTransport);
            if (provider == null)
            {
                LastError = "TRANSPORT NOT AVAILABLE.";
                NotifyStateChanged();
                return;
            }

            _activeProvider = provider;
            _isHostRole = false;
            _namedMessageHandlersRegistered = false;
            ResetSessionFields(keepHostRole: false);

            CancelPendingOperation();
            _pendingOperationCts = new CancellationTokenSource();
            CancellationToken token = _pendingOperationCts.Token;

            SetState(SessionState.StartingClient, "CONNECTING...");

            TransportPrepareResult result;
            try
            {
                result = await provider.PrepareClientAsync(networkManager, code, token);
            }
            catch (OperationCanceledException)
            {
                result = TransportPrepareResult.Failure(null);
            }
            catch (Exception ex)
            {
                result = TransportPrepareResult.Failure("NETWORK ERROR: " + ex.Message);
            }

            if (Instance != this) return;

            if (token.IsCancellationRequested || State != SessionState.StartingClient)
            {
                if (result != null && result.Success)
                {
                    provider.OnSessionStopped();
                }
                return;
            }

            if (result == null || !result.Success)
            {
                provider.OnSessionStopped();
                FinishWithError(string.IsNullOrEmpty(result?.Error) ? "COULD NOT JOIN ROOM." : result.Error);
                return;
            }

            LocalPlayerName = provider.GetLocalPlayerName();
            HostName = NetworkDeckValidator.SanitizePlayerName(result.HostName ?? NetworkDeckValidator.FallbackHostName, NetworkDeckValidator.FallbackHostName);
            JoinCode = string.IsNullOrEmpty(result.JoinCode) ? code : result.JoinCode;

            if (!BuildLocalPayload(LocalPlayerName, deck, out byte[] payload, out NetworkPlayerData localData, out deckError))
            {
                provider.OnSessionStopped();
                FinishWithError(string.IsNullOrEmpty(deckError) ? "INVALID DECK." : deckError);
                return;
            }

            LocalPlayerData = localData;
            networkManager.NetworkConfig.NetworkTransport = provider.Transport;
            networkManager.NetworkConfig.ConnectionData = payload;

            _pendingFailureReason = "FAILED TO CONNECT TO HOST.";
            bool started;
            try
            {
                started = networkManager.StartClient();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                started = false;
            }

            if (!started)
            {
                provider.OnSessionStopped();
                if (State != SessionState.Offline)
                {
                    FinishWithError("FAILED TO CONNECT TO HOST.");
                }
                return;
            }

            _clientStartIssued = true;
            RegisterNamedMessageHandlers();
            _clientConnectStartTime = Time.realtimeSinceStartup;
            NotifyStateChanged();
        }

        /// <summary>
        /// Host-only: applies the host deck, tells the guest to start the match and loads the arena scene.
        /// </summary>
        public void StartMatch()
        {
            if (!CanStartMatch || networkManager == null) return;

            ulong guestId = FindGuestClientId();
            if (guestId == 0 || networkManager.CustomMessagingManager == null)
            {
                LastError = "OPPONENT IS NOT CONNECTED.";
                NotifyStateChanged();
                return;
            }

            if (!TryResolveLocalDeck(out List<UnitStats> localDeck, out string deckError))
            {
                LastError = string.IsNullOrEmpty(deckError) ? "INVALID DECK." : deckError;
                NotifyStateChanged();
                return;
            }

            string sceneName = fallbackLevelData != null && !string.IsNullOrEmpty(fallbackLevelData.arenaSceneName)
                ? fallbackLevelData.arenaSceneName
                : "SampleScene";
            int seed = unchecked((int)DateTime.UtcNow.Ticks);

            ApplyLocalDeck(localDeck);

            try
            {
                using (var writer = new FastBufferWriter(256, Allocator.Temp))
                {
                    writer.WriteValueSafe(sceneName, true);
                    writer.WriteValueSafe(seed);
                    networkManager.CustomMessagingManager.SendNamedMessage(StartMatchMessage, guestId, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send start match: " + ex.Message);
                LastError = "COULD NOT START MATCH.";
                NotifyStateChanged();
                return;
            }

            MatchSeed = seed;
            SetState(SessionState.InMatch, "MATCH STARTING...");
            LoadArenaScene(sceneName);
        }

        public CardDatabase GetCardDatabase()
        {
            return ResolveDatabase();
        }

        /// <summary>Host-only: validated data of the connected guest (deck ids + name).</summary>
        public bool TryGetGuestData(out NetworkPlayerData data)
        {
            data = null;
            if (!_isHostRole) return false;
            ulong guestId = FindGuestClientId();
            if (guestId == 0) return false;
            return _clientData.TryGetValue(guestId, out data) && data != null;
        }

        public int MatchSeed { get; private set; }

        private void ApplyLocalDeck(List<UnitStats> deck)
        {
            if (deck != null && deck.Count == 8)
            {
                GameSession.ActiveDeck = new List<UnitStats>(deck);
            }
            CardDatabase database = ResolveDatabase();
            if (database != null) GameSession.Database = database;
        }

        private static void LoadArenaScene(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) sceneName = "SampleScene";
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Time.timeScale = 1f;
            if (!SceneManager.GetSceneByName(sceneName).IsValid() && SceneManager.sceneCountInBuildSettings == 0)
            {
                Debug.LogWarning("[Multiplayer] Arena scene missing: " + sceneName);
            }
            SceneManager.LoadScene(sceneName);
        }

        public void LeaveSession()
        {
            StopSession(null);
        }

        /// <summary>Opens the Steam game invite overlay for the current Steam lobby.</summary>
        public bool OpenInviteUI(out string error)
        {
            error = null;
            ITransportProvider provider = GetProvider(selectedTransport);
            if (provider == null)
            {
                error = "TRANSPORT NOT AVAILABLE.";
                return false;
            }
            return provider.OpenInviteUI(out error);
        }

        public bool TryResolveLocalDeck(out List<UnitStats> cards, out string error)
        {
            cards = null;
            error = null;

            CardDatabase database = ResolveDatabase();
            if (database == null)
            {
                error = "CARD DATABASE MISSING.";
                return false;
            }

            List<UnitStats> source = null;
            bool hasExplicitDeck = GameSession.ActiveDeck != null && GameSession.ActiveDeck.Count > 0;

            if (hasExplicitDeck)
            {
                source = GameSession.ActiveDeck;
            }
            else if (fallbackLevelData != null && fallbackLevelData.playerDeck != null && fallbackLevelData.playerDeck.Count > 0)
            {
                source = fallbackLevelData.playerDeck;
            }
            else if (database.presets != null && database.presets.Count > 0 && database.presets[0] != null)
            {
                source = database.presets[0].cards;
            }

            if (source == null)
            {
                error = "NO DECK AVAILABLE.";
                return false;
            }

            string[] ids = NetworkDeckValidator.GetDeckIds(source);
            if (!NetworkDeckValidator.TryValidateDeckIds(ids, database, out error))
            {
                error = "INVALID DECK: " + error;
                return false;
            }

            cards = new List<UnitStats>(source);
            return true;
        }

        #endregion

        #region Network Events

        private void ConfigureNetworkManager()
        {
            if (networkManager == null)
            {
                Debug.LogError("[Multiplayer] NetworkManager reference is missing.");
                return;
            }

            if (networkManager.NetworkConfig == null)
            {
                networkManager.NetworkConfig = new NetworkConfig();
            }

            networkManager.NetworkConfig.ConnectionApproval = true;
            networkManager.NetworkConfig.EnableSceneManagement = false;
            networkManager.NetworkConfig.ForceSamePrefabs = false;
            networkManager.NetworkConfig.AutoSpawnPlayerPrefabClientSide = false;
            networkManager.NetworkConfig.ConnectionData = Array.Empty<byte>();

            if (relayTransport != null)
            {
                networkManager.NetworkConfig.NetworkTransport = relayTransport;
            }

            networkManager.ConnectionApprovalCallback = HandleConnectionApproval;
        }

        private void SubscribeNetworkEvents()
        {
            if (_handlersSubscribed || networkManager == null) return;
            _handlersSubscribed = true;

            networkManager.OnClientConnectedCallback += HandleClientConnected;
            networkManager.OnClientDisconnectCallback += HandleClientDisconnect;
            networkManager.OnClientStopped += HandleClientStopped;
            networkManager.OnServerStopped += HandleServerStopped;
            networkManager.OnTransportFailure += HandleTransportFailure;
        }

        private void UnsubscribeNetworkEvents()
        {
            if (!_handlersSubscribed || networkManager == null) return;
            _handlersSubscribed = false;

            networkManager.OnClientConnectedCallback -= HandleClientConnected;
            networkManager.OnClientDisconnectCallback -= HandleClientDisconnect;
            networkManager.OnClientStopped -= HandleClientStopped;
            networkManager.OnServerStopped -= HandleServerStopped;
            networkManager.OnTransportFailure -= HandleTransportFailure;
        }

        /// <summary>
        /// Server-side connection approval: host always approved; guests must send valid player data
        /// with a valid 8-card deck (no duplicates, known card IDs) and the lobby must have a free slot.
        /// </summary>
        private void HandleConnectionApproval(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = false;
            response.Approved = false;
            response.Reason = null;

            bool isHostConnection = request.ClientNetworkId == NetworkManager.ServerClientId && networkManager != null && networkManager.IsServer;

            if (isHostConnection)
            {
                if (NetworkPlayerData.TryFromPayload(request.Payload, out NetworkPlayerData hostData, out string hostError)
                    && ValidatePlayerData(hostData, out hostError))
                {
                    _clientData[NetworkManager.ServerClientId] = hostData;
                }
                else
                {
                    Debug.LogWarning("[Multiplayer] Host payload validation failed: " + hostError);
                }

                // Host connection can never be declined.
                response.Approved = true;
                return;
            }

            if (!NetworkPlayerData.TryFromPayload(request.Payload, out NetworkPlayerData data, out string error))
            {
                response.Reason = error;
                return;
            }

            if (!ValidatePlayerData(data, out error))
            {
                response.Reason = error;
                return;
            }

            int occupied = networkManager != null ? networkManager.ConnectedClientsIds.Count : 0;
            if (occupied >= MaxPlayers)
            {
                response.Reason = "ROOM IS FULL.";
                return;
            }

            _clientData[request.ClientNetworkId] = data;
            response.Approved = true;
        }

        private static bool ValidatePlayerData(NetworkPlayerData data, out string error)
        {
            error = null;
            if (data == null)
            {
                error = "MISSING PLAYER DATA.";
                return false;
            }

            data.playerName = NetworkDeckValidator.SanitizePlayerName(data.playerName, NetworkDeckValidator.FallbackPlayerName);

            CardDatabase database = Instance != null ? Instance.ResolveDatabase() : null;
            return NetworkDeckValidator.TryValidateDeckIds(data.deckCardIds, database, out error);
        }

        private void HandleClientConnected(ulong clientId)
        {
            if (networkManager == null) return;

            if (networkManager.IsServer)
            {
                if (clientId == networkManager.LocalClientId) return; // host itself
                if (State != SessionState.InLobby) return;

                _clientData.TryGetValue(clientId, out NetworkPlayerData data);
                GuestConnected = true;
                GuestName = data != null
                    ? NetworkDeckValidator.SanitizePlayerName(data.playerName, NetworkDeckValidator.FallbackGuestName)
                    : NetworkDeckValidator.FallbackGuestName;
                StatusMessage = "OPPONENT CONNECTED.";

                SendLobbyInfo(clientId);
                NotifyStateChanged();
            }
            else
            {
                if (State == SessionState.StartingClient || State == SessionState.InLobby)
                {
                    RegisterNamedMessageHandlers();
                    _pendingFailureReason = null;

                    if (State == SessionState.StartingClient)
                    {
                        SetState(SessionState.InLobby, "CONNECTED. WAITING FOR ROOM INFO...");
                    }
                    else
                    {
                        NotifyStateChanged();
                    }
                }
            }
        }

        private void HandleClientDisconnect(ulong clientId)
        {
            if (networkManager == null) return;
            if (State == SessionState.Offline || State == SessionState.Stopping) return;

            // Client-side disconnects are finalized in HandleClientStopped (OnClientStopped).
            if (!networkManager.IsServer) return;

            if (clientId == networkManager.LocalClientId) return;

            _clientData.Remove(clientId);

            if (!GuestConnected) return;

            GuestConnected = false;
            GuestName = null;

            if (State == SessionState.InMatch)
            {
                // Keep InMatch during the arena scene: NetworkMatchController detects the lost guest.
                StatusMessage = "OPPONENT LEFT THE MATCH.";
                NotifyStateChanged();
            }
            else
            {
                StatusMessage = "OPPONENT LEFT. WAITING FOR OPPONENT...";
                NotifyStateChanged();
            }
        }

        private void HandleClientStopped(bool wasServer)
        {
            if (State == SessionState.Offline || State == SessionState.Stopping) return;
            if (_isHostRole) return; // host shutdown is handled by HandleServerStopped
            if (!_clientStartIssued) return; // ignore stale stop callbacks from an earlier session

            string reason = ExtractDisconnectReason();
            if (string.IsNullOrEmpty(reason))
            {
                reason = !string.IsNullOrEmpty(_pendingFailureReason)
                    ? _pendingFailureReason
                    : (State == SessionState.StartingClient
                        ? "FAILED TO CONNECT TO HOST."
                        : "HOST LEFT THE ROOM.");
            }

            StopSession(reason);
        }

        private void HandleServerStopped(bool wasClient)
        {
            if (State == SessionState.Offline || State == SessionState.Stopping) return;
            if (!_isHostRole) return;
            // Only react once the host is actually in a session. StartHost() failures are handled
            // by its return value and stale callbacks from a previous shutdown can arrive meanwhile.
            if (State != SessionState.InLobby && State != SessionState.InMatch) return;

            string reason = !string.IsNullOrEmpty(_pendingFailureReason)
                ? _pendingFailureReason
                : "CONNECTION LOST.";

            StopSession(reason);
        }

        private void HandleTransportFailure()
        {
            if (State == SessionState.Offline || State == SessionState.Stopping) return;
            if (State == SessionState.StartingHost) return;
            if (State == SessionState.StartingClient && !_clientStartIssued) return;

            if (string.IsNullOrEmpty(_pendingFailureReason))
            {
                _pendingFailureReason = "NETWORK CONNECTION FAILED.";
            }
        }

        #endregion

        #region Named Messages

        private void RegisterNamedMessageHandlers()
        {
            if (_namedMessageHandlersRegistered || networkManager == null || networkManager.CustomMessagingManager == null) return;

            try
            {
                networkManager.CustomMessagingManager.RegisterNamedMessageHandler(LobbyInfoMessage, HandleLobbyInfoMessage);
                networkManager.CustomMessagingManager.RegisterNamedMessageHandler(StartMatchMessage, HandleStartMatchMessage);
                _namedMessageHandlersRegistered = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to register message handlers: " + ex.Message);
            }
        }

        private void SendLobbyInfo(ulong clientId)
        {
            if (networkManager == null || networkManager.CustomMessagingManager == null) return;

            try
            {
                using (var writer = new FastBufferWriter(256, Allocator.Temp))
                {
                    writer.WriteValueSafe(HostName ?? NetworkDeckValidator.FallbackHostName, true);
                    writer.WriteValueSafe(JoinCode ?? string.Empty, true);
                    networkManager.CustomMessagingManager.SendNamedMessage(LobbyInfoMessage, clientId, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send lobby info: " + ex.Message);
            }
        }

        private void HandleLobbyInfoMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (networkManager == null || networkManager.IsServer) return;

            try
            {
                reader.ReadValueSafe(out string hostName, true);
                reader.ReadValueSafe(out string joinCode, true);

                HostName = NetworkDeckValidator.SanitizePlayerName(hostName, NetworkDeckValidator.FallbackHostName);
                if (!string.IsNullOrEmpty(joinCode)) JoinCode = joinCode;

                if (State == SessionState.StartingClient || State == SessionState.InLobby)
                {
                    SetState(SessionState.InLobby, "CONNECTED TO ROOM.");
                }
                else
                {
                    NotifyStateChanged();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read lobby info: " + ex.Message);
            }
        }

        private void HandleStartMatchMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (networkManager == null || networkManager.IsServer) return;
            if (State != SessionState.InLobby) return;

            string sceneName = "SampleScene";
            int seed = 0;
            try
            {
                reader.ReadValueSafe(out sceneName, true);
                reader.ReadValueSafe(out seed);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read start payload: " + ex.Message);
            }

            if (string.IsNullOrEmpty(sceneName)) sceneName = "SampleScene";

            CardDatabase database = ResolveDatabase();
            List<UnitStats> localDeck = null;
            if (LocalPlayerData != null)
            {
                NetworkDeckValidator.TryResolveDeck(LocalPlayerData.deckCardIds, database, out localDeck, out string error);
                if (localDeck == null) Debug.LogWarning("[Multiplayer] Could not resolve local match deck: " + error);
            }
            if (localDeck == null && fallbackLevelData != null)
            {
                localDeck = new List<UnitStats>(fallbackLevelData.playerDeck);
            }

            MatchSeed = seed;
            ApplyLocalDeck(localDeck);
            SetState(SessionState.InMatch, "MATCH STARTING...");
            LoadArenaScene(sceneName);
        }

        #endregion

        #region Helpers

        private ITransportProvider GetProvider(MultiplayerTransportKind kind)
        {
            switch (kind)
            {
                case MultiplayerTransportKind.Steam:
                    return _steamProvider;
                case MultiplayerTransportKind.Relay:
                default:
                    return _relayProvider;
            }
        }

        private CardDatabase ResolveDatabase()
        {
            if (cardDatabase != null) return cardDatabase;
            if (GameSession.Database != null) return GameSession.Database;

            CardDatabase[] databases = Resources.FindObjectsOfTypeAll<CardDatabase>();
            if (databases != null && databases.Length > 0)
            {
                cardDatabase = databases[0];
                return cardDatabase;
            }

            return null;
        }

        private bool BuildLocalPayload(string playerName, List<UnitStats> deck, out byte[] payload, out NetworkPlayerData data, out string error)
        {
            payload = null;
            data = null;
            error = null;

            string[] ids = NetworkDeckValidator.GetDeckIds(deck);
            CardDatabase database = ResolveDatabase();
            if (!NetworkDeckValidator.TryValidateDeckIds(ids, database, out error)) return false;

            data = new NetworkPlayerData
            {
                protocolVersion = NetworkPlayerData.CurrentProtocolVersion,
                playerName = NetworkDeckValidator.SanitizePlayerName(playerName, NetworkDeckValidator.FallbackPlayerName),
                deckCardIds = ids
            };

            payload = NetworkPlayerData.ToPayload(data);
            return payload != null && payload.Length > 0;
        }

        private ulong FindGuestClientId()
        {
            if (networkManager == null) return 0;

            IReadOnlyList<ulong> ids = networkManager.ConnectedClientsIds;
            for (int i = 0; i < ids.Count; i++)
            {
                if (ids[i] != networkManager.LocalClientId) return ids[i];
            }
            return 0;
        }

        private string ExtractDisconnectReason()
        {
            if (networkManager == null) return null;

            string reason = networkManager.DisconnectReason;
            if (string.IsNullOrWhiteSpace(reason)) return null;
            reason = reason.Trim();
            if (reason.StartsWith("[Disconnect", StringComparison.Ordinal)) return null;

            return NetworkDeckValidator.SanitizeForDisplay(reason, 140);
        }

        private void CancelPendingOperation()
        {
            CancellationTokenSource cts = _pendingOperationCts;
            _pendingOperationCts = null;
            if (cts == null) return;

            try
            {
                cts.Cancel();
            }
            catch
            {
                // ignore
            }
            cts.Dispose();
        }

        private void FinishWithError(string error)
        {
            StopSession(error);
        }

        private void StopSession(string error)
        {
            if (State == SessionState.Stopping) return;

            CancelPendingOperation();

            State = SessionState.Stopping;
            _pendingFailureReason = null;

            if (networkManager != null
                && (networkManager.IsListening || networkManager.IsServer || networkManager.IsClient || networkManager.ShutdownInProgress))
            {
                try
                {
                    if (!networkManager.ShutdownInProgress)
                    {
                        networkManager.Shutdown(true);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[Multiplayer] Shutdown failed: " + ex.Message);
                }
            }

            ITransportProvider provider = _activeProvider;
            _activeProvider = null;
            if (provider != null)
            {
                try
                {
                    provider.OnSessionStopped();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[Multiplayer] Provider cleanup failed: " + ex.Message);
                }
            }

            ResetSessionFields(keepHostRole: false);
            LastError = string.IsNullOrEmpty(error) ? null : error;
            State = SessionState.Offline;
            NotifyStateChanged();
        }

        private void ResetSessionFields(bool keepHostRole)
        {
            if (!keepHostRole) _isHostRole = false;

            JoinCode = null;
            HostName = null;
            GuestName = null;
            LocalPlayerName = null;
            LocalPlayerData = null;
            StatusMessage = null;
            GuestConnected = false;
            _namedMessageHandlersRegistered = false;
            _pendingFailureReason = null;
            _clientStartIssued = false;
            _clientData.Clear();
        }

        private void SetState(SessionState newState, string statusMessage)
        {
            State = newState;
            StatusMessage = string.IsNullOrEmpty(statusMessage) ? null : statusMessage;
            NotifyStateChanged();
        }

        private void NotifyStateChanged()
        {
            try
            {
                StateChanged?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private void ShutdownAll()
        {
            if (_shutdownDone) return;
            _shutdownDone = true;

            CancelPendingOperation();

            if (State != SessionState.Offline)
            {
                StopSession(null);
            }

            if (_steamProvider != null)
            {
                try
                {
                    _steamProvider.Shutdown();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[Multiplayer] Steam shutdown failed: " + ex.Message);
                }
            }
        }

        #endregion
    }
}
