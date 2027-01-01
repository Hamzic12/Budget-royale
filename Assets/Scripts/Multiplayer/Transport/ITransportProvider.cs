using System.Threading;
using System.Threading.Tasks;
using Unity.Netcode;

namespace ClashRoyale.Multiplayer.Transport
{
    public enum MultiplayerTransportKind
    {
        Relay = 0,
        Steam = 1
    }

    public sealed class TransportPrepareResult
    {
        public bool Success;
        public string Error;
        public string JoinCode;
        public string HostName;

        public static TransportPrepareResult Host(string joinCode)
        {
            return new TransportPrepareResult
            {
                Success = true,
                JoinCode = joinCode ?? string.Empty
            };
        }

        public static TransportPrepareResult Client(string hostName = null)
        {
            return new TransportPrepareResult
            {
                Success = true,
                HostName = hostName
            };
        }

        public static TransportPrepareResult Failure(string error)
        {
            return new TransportPrepareResult
            {
                Success = false,
                Error = error
            };
        }
    }

    /// <summary>
    /// Transport abstraction for the lobby: Unity Relay (primary) or Steam (Spacewar / AppID 480).
    /// A provider prepares the concrete NGO NetworkTransport before StartHost / StartClient,
    /// owns its lobby/invite UI and pumps any per-frame callbacks.
    /// </summary>
    public interface ITransportProvider
    {
        MultiplayerTransportKind Kind { get; }
        string DisplayName { get; }
        bool SupportsInvites { get; }
        NetworkTransport Transport { get; }

        /// <summary>Pumps provider callbacks every frame (Steam callbacks in Steam mode).</summary>
        void Tick();

        Task<TransportPrepareResult> PrepareHostAsync(NetworkManager networkManager, CancellationToken cancellationToken);
        Task<TransportPrepareResult> PrepareClientAsync(NetworkManager networkManager, string joinCode, CancellationToken cancellationToken);

        /// <summary>Called when the session stops (leave lobby, keep provider usable for a next session).</summary>
        void OnSessionStopped();

        string GetLocalPlayerName();

        /// <summary>Opens the provider's invite UI (Steam friends / game invite overlay).</summary>
        bool OpenInviteUI(out string error);

        /// <summary>Consumes a pending invitation received through the provider (Steam lobby invite / +connect_lobby).</summary>
        bool TryConsumePendingInvite(out string joinCode);

        /// <summary>Final shutdown on application quit / destroy.</summary>
        void Shutdown();
    }
}
