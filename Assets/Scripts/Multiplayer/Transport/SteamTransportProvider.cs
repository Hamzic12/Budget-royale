using System;
using System.Threading;
using System.Threading.Tasks;
using Steamworks;
using Steamworks.Data;
using Unity.Netcode;
using UnityEngine;

namespace ClashRoyale.Multiplayer.Transport
{
    /// <summary>
    /// Steam transport provider (Spacewar / AppID 480 by default).
    /// Host creates a friends-only joinable Steam lobby; the join code is the lobby ID.
    /// Invites use the Steam overlay game invite dialog; accepting an invite
    /// (OnGameLobbyJoinRequested or the +connect_lobby launch argument) surfaces a pending
    /// lobby ID that the session manager consumes and joins automatically.
    /// Steam callbacks are pumped centrally from Tick() (called every frame by NetworkSessionManager).
    /// </summary>
    public sealed class SteamTransportProvider : ITransportProvider
    {
        private const string LobbyHostKey = "host";
        private const string LobbyNameKey = "name";
        private const string LobbyVersionKey = "version";

        private readonly FacepunchTransport _transport;
        private readonly uint _appId;

        private Lobby _lobby;
        private bool _hasLobby;
        private ulong _pendingLobbyId;
        private bool _callbacksRegistered;
        private bool _lazyInitAttempted;
        private bool _shutdownCalled;
        private bool _relayAccessInitialized;

        public SteamTransportProvider(FacepunchTransport transport, uint appId = 480)
        {
            _transport = transport;
            _appId = appId;
        }

        public MultiplayerTransportKind Kind => MultiplayerTransportKind.Steam;
        public string DisplayName => "STEAM";
        public bool SupportsInvites => true;
        public NetworkTransport Transport => _transport;

        /// <summary>
        /// Best-effort Steam init at menu start so the overlay/invite callbacks work before hosting.
        /// Failure is silent here; explicit Host/Join/Invite attempts retry and report the error.
        /// </summary>
        public void TryInitializeForMenu()
        {
            if (_lazyInitAttempted) return;
            _lazyInitAttempted = true;
            EnsureSteamInitialized(out _);
        }

        public void Tick()
        {
            if (!SteamClient.IsValid) return;

            try
            {
                SteamClient.RunCallbacks();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SteamTransport] RunCallbacks failed: " + e.Message);
            }
        }

        public async Task<TransportPrepareResult> PrepareHostAsync(NetworkManager networkManager, CancellationToken cancellationToken)
        {
            if (!EnsureSteamInitialized(out string initError))
            {
                return TransportPrepareResult.Failure(initError);
            }

            try
            {
                LeaveLobby();

                Lobby? created = await SteamMatchmaking.CreateLobbyAsync(2);
                await Task.Yield();

                if (cancellationToken.IsCancellationRequested)
                {
                    if (created.HasValue)
                    {
                        try { created.Value.Leave(); } catch { /* ignore */ }
                    }
                    return TransportPrepareResult.Failure(null);
                }

                if (!created.HasValue)
                {
                    return TransportPrepareResult.Failure("STEAM: COULD NOT CREATE LOBBY.");
                }

                Lobby lobby = created.Value;
                lobby.SetFriendsOnly();
                lobby.SetJoinable(true);
                lobby.SetData(LobbyHostKey, SteamClient.SteamId.Value.ToString());
                lobby.SetData(LobbyNameKey, PlayerProfile.GetLocalName(true));
                lobby.SetData(LobbyVersionKey, NetworkPlayerData.CurrentProtocolVersion.ToString());

                // Lets friends join through Steam rich presence / the friends list as well.
                try
                {
                    SteamFriends.SetRichPresence("connect", "+connect_lobby " + lobby.Id.Value);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[SteamTransport] SetRichPresence failed: " + e.Message);
                }

                _lobby = lobby;
                _hasLobby = true;

                return TransportPrepareResult.Host(lobby.Id.Value.ToString());
            }
            catch (OperationCanceledException)
            {
                return TransportPrepareResult.Failure(null);
            }
            catch (Exception ex)
            {
                LeaveLobby();
                return TransportPrepareResult.Failure("STEAM: " + ShortError(ex));
            }
        }

        public async Task<TransportPrepareResult> PrepareClientAsync(NetworkManager networkManager, string joinCode, CancellationToken cancellationToken)
        {
            if (!EnsureSteamInitialized(out string initError))
            {
                return TransportPrepareResult.Failure(initError);
            }

            if (!ulong.TryParse((joinCode ?? string.Empty).Trim(), out ulong lobbyId) || lobbyId == 0)
            {
                return TransportPrepareResult.Failure("INVALID STEAM ROOM CODE.");
            }

            try
            {
                LeaveLobby();

                Lobby? joined = await SteamMatchmaking.JoinLobbyAsync(lobbyId);
                await Task.Yield();

                if (cancellationToken.IsCancellationRequested)
                {
                    if (joined.HasValue)
                    {
                        try { joined.Value.Leave(); } catch { /* ignore */ }
                    }
                    return TransportPrepareResult.Failure(null);
                }

                if (!joined.HasValue)
                {
                    return TransportPrepareResult.Failure("STEAM LOBBY NOT FOUND. CHECK THE CODE.");
                }

                Lobby lobby = joined.Value;
                _lobby = lobby;
                _hasLobby = true;

                ulong hostSteamId = 0;
                try
                {
                    hostSteamId = lobby.Owner.Id.Value;
                }
                catch
                {
                    hostSteamId = 0;
                }

                if (hostSteamId == 0)
                {
                    string dataHost = lobby.GetData(LobbyHostKey);
                    if (!ulong.TryParse(dataHost, out hostSteamId)) hostSteamId = 0;
                }

                if (hostSteamId == 0)
                {
                    LeaveLobby();
                    return TransportPrepareResult.Failure("STEAM LOBBY HAS NO HOST.");
                }

                if (hostSteamId == SteamClient.SteamId.Value)
                {
                    LeaveLobby();
                    return TransportPrepareResult.Failure("CANNOT JOIN YOUR OWN STEAM LOBBY.");
                }

                _transport.targetSteamId = hostSteamId;

                string hostName = null;
                try
                {
                    hostName = lobby.GetData(LobbyNameKey);
                }
                catch
                {
                    hostName = null;
                }

                return TransportPrepareResult.Client(hostName);
            }
            catch (OperationCanceledException)
            {
                return TransportPrepareResult.Failure(null);
            }
            catch (Exception ex)
            {
                LeaveLobby();
                return TransportPrepareResult.Failure("STEAM: " + ShortError(ex));
            }
        }

        public void OnSessionStopped()
        {
            LeaveLobby();
        }

        public string GetLocalPlayerName()
        {
            EnsureSteamInitialized(out _);
            return PlayerProfile.GetLocalName(true);
        }

        public bool OpenInviteUI(out string error)
        {
            error = null;

            if (!EnsureSteamInitialized(out string initError))
            {
                error = initError;
                return false;
            }

            if (!_hasLobby || _lobby.Id.Value == 0)
            {
                error = "HOST A ROOM FIRST.";
                return false;
            }

            bool overlayEnabled;
            try
            {
                overlayEnabled = SteamUtils.IsOverlayEnabled;
            }
            catch (Exception ex)
            {
                error = "STEAM OVERLAY ERROR: " + ShortError(ex);
                return false;
            }

            if (!overlayEnabled)
            {
                error = "STEAM OVERLAY IS DISABLED IN STEAM SETTINGS.";
                return false;
            }

            try
            {
                SteamFriends.OpenGameInviteOverlay(_lobby.Id);
                return true;
            }
            catch (Exception ex)
            {
                error = "STEAM OVERLAY ERROR: " + ShortError(ex);
                return false;
            }
        }

        public bool TryConsumePendingInvite(out string joinCode)
        {
            if (_pendingLobbyId == 0)
            {
                joinCode = null;
                return false;
            }

            joinCode = _pendingLobbyId.ToString();
            _pendingLobbyId = 0;
            return true;
        }

        public void Shutdown()
        {
            if (_shutdownCalled) return;
            _shutdownCalled = true;

            UnregisterCallbacks();
            LeaveLobby();

            if (SteamClient.IsValid)
            {
                try
                {
                    SteamClient.Shutdown();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[SteamTransport] Shutdown failed: " + e.Message);
                }
            }
        }

        private bool EnsureSteamInitialized(out string error)
        {
            error = null;

            if (SteamClient.IsValid)
            {
                EnsureRelayAccess();
                RegisterCallbacks();
                return true;
            }

            try
            {
                SteamClient.Init(_appId, false);
            }
            catch (Exception ex)
            {
                error = "STEAM NOT AVAILABLE (" + ShortError(ex) + ").";
                return false;
            }

            if (!SteamClient.IsValid)
            {
                error = "STEAM IS NOT RUNNING.";
                return false;
            }

            EnsureRelayAccess();
            RegisterCallbacks();
            ParseCommandLineForInvite();
            return true;
        }

        private void EnsureRelayAccess()
        {
            if (_relayAccessInitialized) return;
            _relayAccessInitialized = true;

            try
            {
                SteamNetworkingUtils.InitRelayNetworkAccess();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SteamTransport] InitRelayNetworkAccess failed: " + e.Message);
            }
        }

        private void RegisterCallbacks()
        {
            if (_callbacksRegistered) return;
            _callbacksRegistered = true;
            SteamFriends.OnGameLobbyJoinRequested += HandleGameLobbyJoinRequested;
        }

        private void UnregisterCallbacks()
        {
            if (!_callbacksRegistered) return;
            _callbacksRegistered = false;

            try
            {
                SteamFriends.OnGameLobbyJoinRequested -= HandleGameLobbyJoinRequested;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SteamTransport] UnregisterCallbacks failed: " + e.Message);
            }
        }

        private void HandleGameLobbyJoinRequested(Lobby lobby, SteamId friendId)
        {
            ulong lobbyId = 0;
            try
            {
                lobbyId = lobby.Id.Value;
            }
            catch
            {
                lobbyId = 0;
            }

            if (lobbyId != 0)
            {
                _pendingLobbyId = lobbyId;
            }
        }

        private void ParseCommandLineForInvite()
        {
            if (_pendingLobbyId != 0) return;

            string[] args;
            try
            {
                args = Environment.GetCommandLineArgs();
            }
            catch
            {
                return;
            }

            if (args == null) return;

            for (int i = 0; i < args.Length - 1; i++)
            {
                if (!string.Equals(args[i], "+connect_lobby", StringComparison.OrdinalIgnoreCase)) continue;

                if (ulong.TryParse(args[i + 1], out ulong lobbyId) && lobbyId != 0)
                {
                    _pendingLobbyId = lobbyId;
                }
                return;
            }
        }

        private void LeaveLobby()
        {
            if (_hasLobby)
            {
                try
                {
                    _lobby.Leave();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[SteamTransport] Leave lobby failed: " + e.Message);
                }
            }

            _hasLobby = false;
            _lobby = default;
        }

        private static string ShortError(Exception ex)
        {
            string message = ex != null ? ex.Message : "UNKNOWN ERROR";
            if (string.IsNullOrWhiteSpace(message)) message = ex != null ? ex.GetType().Name : "UNKNOWN ERROR";

            int newLine = message.IndexOfAny(new[] { '\r', '\n' });
            if (newLine >= 0) message = message.Substring(0, newLine);

            message = message.Trim();
            if (message.Length > 120) message = message.Substring(0, 120) + "...";
            return NetworkDeckValidator.SanitizeForDisplay(message, 140);
        }
    }
}
