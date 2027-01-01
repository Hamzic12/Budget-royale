using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;

namespace ClashRoyale.Multiplayer.Transport
{
    /// <summary>
    /// Unity Relay transport provider (primary MVP transport).
    /// Host creates a Relay allocation and shares the 6-character join code;
    /// the client joins the allocation with that code. Both sides then use UnityTransport.
    /// </summary>
    public sealed class RelayTransportProvider : ITransportProvider
    {
        private readonly UnityTransport _transport;

        public RelayTransportProvider(UnityTransport transport)
        {
            _transport = transport;
        }

        public MultiplayerTransportKind Kind => MultiplayerTransportKind.Relay;
        public string DisplayName => "RELAY";
        public bool SupportsInvites => false;
        public NetworkTransport Transport => _transport;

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

                if (!TryGetUdpEndpoint(allocation.ServerEndpoints, out string host, out ushort port, out string endpointError))
                {
                    return TransportPrepareResult.Failure(endpointError);
                }

                _transport.SetHostRelayData(host, port, allocation.AllocationIdBytes, allocation.Key, allocation.ConnectionData);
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

                if (!TryGetUdpEndpoint(joinAllocation.ServerEndpoints, out string host, out ushort port, out string endpointError))
                {
                    return TransportPrepareResult.Failure(endpointError);
                }

                _transport.SetClientRelayData(
                    host,
                    port,
                    joinAllocation.AllocationIdBytes,
                    joinAllocation.Key,
                    joinAllocation.ConnectionData,
                    joinAllocation.HostConnectionData);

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

        private static async Task EnsureServicesReadyAsync()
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

        private static bool TryGetUdpEndpoint(List<RelayServerEndpoint> endpoints, out string host, out ushort port, out string error)
        {
            host = null;
            port = 0;
            error = null;

            if (endpoints == null || endpoints.Count == 0)
            {
                error = "RELAY: NO SERVER ENDPOINT.";
                return false;
            }

            RelayServerEndpoint selected = null;
            for (int i = 0; i < endpoints.Count; i++)
            {
                RelayServerEndpoint endpoint = endpoints[i];
                if (endpoint == null) continue;
                if (string.Equals(endpoint.ConnectionType, "udp", StringComparison.OrdinalIgnoreCase))
                {
                    selected = endpoint;
                    break;
                }
            }

            if (selected == null)
            {
                for (int i = 0; i < endpoints.Count; i++)
                {
                    if (endpoints[i] != null)
                    {
                        selected = endpoints[i];
                        break;
                    }
                }
            }

            if (selected == null || string.IsNullOrEmpty(selected.Host) || selected.Port <= 0 || selected.Port > ushort.MaxValue)
            {
                error = "RELAY: INVALID SERVER ENDPOINT.";
                return false;
            }

            host = selected.Host;
            port = (ushort)selected.Port;
            return true;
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
