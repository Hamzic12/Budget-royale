using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace ClashRoyale.Multiplayer.Transport
{
    /// <summary>
    /// Unity Relay transport provider (primary MVP transport).
    /// Host creates a Relay allocation and shares the 6-character join code;
    /// the client joins the allocation with that code. Both sides then use UnityTransport.
    /// Prefers the WSS (WebSocket) Relay endpoint because it traverses restrictive
    /// networks/UDP-blocking routers far more reliably than UDP/DTLS.
    /// </summary>
    public sealed class RelayTransportProvider : ITransportProvider
    {
        private readonly UnityTransport _transport;
        private Task _servicesReadyTask;

        public RelayTransportProvider(UnityTransport transport)
        {
            _transport = transport;
        }

        public MultiplayerTransportKind Kind => MultiplayerTransportKind.Relay;
        public string DisplayName => "RELAY";
        public bool SupportsInvites => false;
        public NetworkTransport Transport => _transport;

        /// <summary>
        /// Starts Unity Services init + anonymous sign-in early so it is already done
        /// when the player clicks HOST or JOIN (removes the cold-start delay).
        /// </summary>
        public void Prewarm()
        {
            if (_servicesReadyTask != null && !_servicesReadyTask.IsCompleted) return;
            _ = PrewarmAsync();
        }

        private async Task PrewarmAsync()
        {
            try
            {
                await EnsureServicesReadyAsync();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[RelayTransport] Prewarm failed: " + ShortError(ex));
            }
        }

        public void Tick()
        {
        }

        public async Task<TransportPrepareResult> PrepareHostAsync(NetworkManager networkManager, CancellationToken cancellationToken)
        {
            try
            {
                await EnsureServicesReadyAsync();
                if (cancellationToken.IsCancellationRequested) return TransportPrepareResult.Failure(null);

                Allocation allocation = await RelayService.Instance.CreateAllocationAsync(1);
                if (cancellationToken.IsCancellationRequested) return TransportPrepareResult.Failure(null);

                string joinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
                if (cancellationToken.IsCancellationRequested) return TransportPrepareResult.Failure(null);

                if (!TryGetEndpoint(allocation.ServerEndpoints, out RelayEndpointChoice endpoint, out string endpointError))
                {
                    return TransportPrepareResult.Failure(endpointError);
                }

                RelayServerData serverData = new RelayServerData(
                    endpoint.Host,
                    endpoint.Port,
                    allocation.AllocationIdBytes,
                    allocation.ConnectionData,
                    allocation.ConnectionData,
                    allocation.Key,
                    endpoint.IsSecure,
                    endpoint.IsWebSocket);
                _transport.UseWebSockets = endpoint.IsWebSocket;
                _transport.SetRelayServerData(serverData);
                return TransportPrepareResult.Host(joinCode);
            }
            catch (OperationCanceledException)
            {
                return TransportPrepareResult.Failure(null);
            }
            catch (Exception ex)
            {
                return TransportPrepareResult.Failure("RELAY: " + ShortError(ex));
            }
        }

        public async Task<TransportPrepareResult> PrepareClientAsync(NetworkManager networkManager, string joinCode, CancellationToken cancellationToken)
        {
            try
            {
                await EnsureServicesReadyAsync();
                if (cancellationToken.IsCancellationRequested) return TransportPrepareResult.Failure(null);

                JoinAllocation joinAllocation = await RelayService.Instance.JoinAllocationAsync(joinCode);
                if (cancellationToken.IsCancellationRequested) return TransportPrepareResult.Failure(null);

                if (!TryGetEndpoint(joinAllocation.ServerEndpoints, out RelayEndpointChoice endpoint, out string endpointError))
                {
                    return TransportPrepareResult.Failure(endpointError);
                }

                RelayServerData serverData = new RelayServerData(
                    endpoint.Host,
                    endpoint.Port,
                    joinAllocation.AllocationIdBytes,
                    joinAllocation.ConnectionData,
                    joinAllocation.HostConnectionData,
                    joinAllocation.Key,
                    endpoint.IsSecure,
                    endpoint.IsWebSocket);
                _transport.UseWebSockets = endpoint.IsWebSocket;
                _transport.SetRelayServerData(serverData);

                return TransportPrepareResult.Client();
            }
            catch (OperationCanceledException)
            {
                return TransportPrepareResult.Failure(null);
            }
            catch (Exception ex)
            {
                return TransportPrepareResult.Failure("RELAY: " + ShortError(ex));
            }
        }

        public void OnSessionStopped()
        {
        }

        public string GetLocalPlayerName()
        {
            return PlayerProfile.GetLocalName(false);
        }

        public bool OpenInviteUI(out string error)
        {
            error = "STEAM INVITES ARE ONLY AVAILABLE IN STEAM MODE.";
            return false;
        }

        public bool TryConsumePendingInvite(out string joinCode)
        {
            joinCode = null;
            return false;
        }

        public void Shutdown()
        {
        }

        private Task EnsureServicesReadyAsync()
        {
            if (_servicesReadyTask == null || _servicesReadyTask.IsFaulted || _servicesReadyTask.IsCanceled)
            {
                _servicesReadyTask = InitializeServicesAsync();
            }
            return _servicesReadyTask;
        }

        private static async Task InitializeServicesAsync()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                await UnityServices.InitializeAsync();
            }

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }
        }

        private struct RelayEndpointChoice
        {
            public string Host;
            public ushort Port;
            public bool IsSecure;
            public bool IsWebSocket;
        }

        private static bool TryGetEndpoint(List<RelayServerEndpoint> endpoints, out RelayEndpointChoice choice, out string error)
        {
            choice = default;
            error = null;

            if (endpoints == null || endpoints.Count == 0)
            {
                error = "RELAY: NO SERVER ENDPOINT.";
                return false;
            }

            // WSS first (best traversal), then plain UDP, then DTLS, then any valid endpoint.
            RelayServerEndpoint selected =
                FindEndpoint(endpoints, RelayServerEndpoint.ConnectionTypeWss) ??
                FindEndpoint(endpoints, RelayServerEndpoint.ConnectionTypeUdp) ??
                FindEndpoint(endpoints, RelayServerEndpoint.ConnectionTypeDtls) ??
                FindFirstValidEndpoint(endpoints);

            if (!IsValidEndpoint(selected))
            {
                error = "RELAY: INVALID SERVER ENDPOINT.";
                return false;
            }

            bool isWebSocket = string.Equals(
                selected.ConnectionType,
                RelayServerEndpoint.ConnectionTypeWss,
                StringComparison.OrdinalIgnoreCase);

            choice = new RelayEndpointChoice
            {
                Host = selected.Host,
                Port = (ushort)selected.Port,
                IsSecure = selected.Secure || isWebSocket,
                IsWebSocket = isWebSocket
            };
            return true;
        }

        private static RelayServerEndpoint FindEndpoint(List<RelayServerEndpoint> endpoints, string connectionType)
        {
            for (int i = 0; i < endpoints.Count; i++)
            {
                RelayServerEndpoint endpoint = endpoints[i];
                if (!IsValidEndpoint(endpoint)) continue;
                if (string.Equals(endpoint.ConnectionType, connectionType, StringComparison.OrdinalIgnoreCase))
                {
                    return endpoint;
                }
            }
            return null;
        }

        private static RelayServerEndpoint FindFirstValidEndpoint(List<RelayServerEndpoint> endpoints)
        {
            for (int i = 0; i < endpoints.Count; i++)
            {
                if (IsValidEndpoint(endpoints[i])) return endpoints[i];
            }
            return null;
        }

        private static bool IsValidEndpoint(RelayServerEndpoint endpoint)
        {
            return endpoint != null
                && !string.IsNullOrEmpty(endpoint.Host)
                && endpoint.Port > 0
                && endpoint.Port <= ushort.MaxValue;
        }

        private static string ShortError(Exception ex)
        {
            string message = ex != null ? ex.Message : "UNKNOWN ERROR";
            if (string.IsNullOrWhiteSpace(message)) message = ex != null ? ex.GetType().Name : "UNKNOWN ERROR";

            int newLine = message.IndexOfAny(new[] { '\r', '\n' });
            if (newLine >= 0) message = message.Substring(0, newLine);

            message = message.Trim();
            if (message.Length > 140) message = message.Substring(0, 140) + "...";
            return NetworkDeckValidator.SanitizeForDisplay(message, 160);
        }
    }
}
