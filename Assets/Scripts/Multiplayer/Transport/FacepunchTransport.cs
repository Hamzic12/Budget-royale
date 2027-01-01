using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Steamworks;
using Steamworks.Data;
using Unity.Netcode;
using UnityEngine;

namespace ClashRoyale.Multiplayer.Transport
{
    using SocketConnection = Connection;

    /// <summary>
    /// Netcode for GameObjects transport over SteamNetworkingSockets (Facepunch.Steamworks).
    /// Adapted from the MIT-licensed Unity community FacepunchTransport
    /// (Unity-Technologies/multiplayer-community-contributions):
    ///  - Steam client lifetime is owned by <see cref="SteamTransportProvider"/> (lazy init, keep alive across sessions)
    ///  - Steam callbacks are pumped centrally by the provider, not by the transport
    ///  - no unsafe code (Marshal.Copy instead of UnsafeUtility.MemCpy)
    /// </summary>
    [DisallowMultipleComponent]
    public class FacepunchTransport : NetworkTransport, IConnectionManager, ISocketManager
    {
        private ConnectionManager connectionManager;
        private SocketManager socketManager;
        private Dictionary<ulong, Client> connectedClients;
        private byte[] payloadCache = new byte[4096];

        [Tooltip("The Steam ID of the host targeted when joining as a client.")]
        [SerializeField] public ulong targetSteamId;

        [Header("Info")]
        [Tooltip("When in play mode, this will display your Steam ID.")]
        [SerializeField] private ulong userSteamId;

        /// <summary>User-facing reason the last StartServer/StartClient call failed, if any.</summary>
        public string LastStartError { get; private set; }

        private class Client
        {
            public SteamId steamId;
            public SocketConnection connection;
        }

        #region NetworkTransport Overrides

        public override ulong ServerClientId => 0;

        protected override void OnEarlyUpdate()
        {
            if (SteamClient.IsValid)
            {
                userSteamId = SteamClient.SteamId.Value;
            }
        }

        public override void Initialize(NetworkManager networkManager = null)
        {
            connectedClients = new Dictionary<ulong, Client>();
            userSteamId = SteamClient.IsValid ? SteamClient.SteamId.Value : 0;
        }

        public override bool StartServer()
        {
            LastStartError = null;

            if (!SteamClient.IsValid)
            {
                LastStartError = "STEAM IS NOT RUNNING.";
                Debug.LogError("[FacepunchTransport] Steam is not initialized. Cannot start server.");
                return false;
            }

            try
            {
                socketManager = SteamNetworkingSockets.CreateRelaySocket<SocketManager>();
            }
            catch (Exception e)
            {
                socketManager = null;
                LastStartError = "STEAM: COULD NOT CREATE LOBBY.";
                Debug.LogError("[FacepunchTransport] Failed to create Steam relay socket: " + e);
                return false;
            }

            if (socketManager == null)
            {
                LastStartError = "STEAM: COULD NOT CREATE LOBBY.";
                Debug.LogError("[FacepunchTransport] Failed to create Steam relay socket.");
                return false;
            }

            socketManager.Interface = this;
            return true;
        }

        public override bool StartClient()
        {
            LastStartError = null;

            if (!SteamClient.IsValid)
            {
                LastStartError = "STEAM IS NOT RUNNING.";
                Debug.LogError("[FacepunchTransport] Steam is not initialized. Cannot start client.");
                return false;
            }

            userSteamId = SteamClient.SteamId.Value;

            if (targetSteamId == 0)
            {
                LastStartError = "STEAM LOBBY HAS NO HOST.";
                Debug.LogError("[FacepunchTransport] Target Steam ID is not set.");
                return false;
            }

            if (targetSteamId == userSteamId)
            {
                LastStartError = "CANNOT JOIN YOUR OWN STEAM LOBBY.";
                Debug.LogWarning("[FacepunchTransport] Refusing to connect to the local Steam ID.");
                return false;
            }

            try
            {
                connectionManager = SteamNetworkingSockets.ConnectRelay<ConnectionManager>(targetSteamId);
            }
            catch (Exception e)
            {
                connectionManager = null;
                LastStartError = "STEAM CONNECTION FAILED.";
                Debug.LogError("[FacepunchTransport] Failed to connect to Steam relay host: " + e);
                return false;
            }

            if (connectionManager == null)
            {
                LastStartError = "STEAM CONNECTION FAILED.";
                Debug.LogError("[FacepunchTransport] Failed to connect to Steam relay host.");
                return false;
            }

            connectionManager.Interface = this;
            return true;
        }

        public override void Shutdown()
        {
            try
            {
                connectionManager?.Close();
                socketManager?.Close();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[FacepunchTransport] Exception while shutting down: {e.Message}");
            }
            finally
            {
                connectionManager = null;
                socketManager = null;
                connectedClients?.Clear();
            }
            // Steam itself stays initialized: SteamTransportProvider owns its lifetime.
        }

        public override void DisconnectLocalClient()
        {
            connectionManager?.Close();
        }

        public override void DisconnectRemoteClient(ulong clientId)
        {
            if (connectedClients != null && connectedClients.TryGetValue(clientId, out Client user))
            {
                try
                {
                    user.connection.Flush();
                    user.connection.Close();
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[FacepunchTransport] Failed to close connection {clientId}: {e.Message}");
                }
                connectedClients.Remove(clientId);
            }
        }

        public override ulong GetCurrentRtt(ulong clientId)
        {
            return 0;
        }

        public override void Send(ulong clientId, ArraySegment<byte> data, NetworkDelivery delivery)
        {
            SendType sendType = NetworkDeliveryToSendType(delivery);

            if (clientId == ServerClientId)
            {
                if (connectionManager == null)
                {
                    Debug.LogWarning("[FacepunchTransport] Cannot send to server: no connection.");
                    return;
                }
                connectionManager.Connection.SendMessage(data.Array, data.Offset, data.Count, sendType);
            }
            else if (connectedClients != null && connectedClients.TryGetValue(clientId, out Client user))
            {
                user.connection.SendMessage(data.Array, data.Offset, data.Count, sendType);
            }
            else
            {
                Debug.LogWarning($"[FacepunchTransport] Failed to send packet to client {clientId}: not connected.");
            }
        }

        public override NetworkEvent PollEvent(out ulong clientId, out ArraySegment<byte> payload, out float receiveTime)
        {
            connectionManager?.Receive();
            socketManager?.Receive();

            clientId = 0;
            receiveTime = Time.realtimeSinceStartup;
            payload = default;
            return NetworkEvent.Nothing;
        }

        private static SendType NetworkDeliveryToSendType(NetworkDelivery delivery)
        {
            switch (delivery)
            {
                case NetworkDelivery.Unreliable:
                case NetworkDelivery.UnreliableSequenced:
                    return SendType.Unreliable;
                case NetworkDelivery.Reliable:
                case NetworkDelivery.ReliableSequenced:
                case NetworkDelivery.ReliableFragmentedSequenced:
                default:
                    return SendType.Reliable;
            }
        }

        #endregion

        #region ConnectionManager Implementation

        private void EnsurePayloadCapacity(int size)
        {
            if (payloadCache.Length >= size) return;
            payloadCache = new byte[Math.Max(payloadCache.Length * 2, size)];
        }

        void IConnectionManager.OnConnecting(ConnectionInfo info)
        {
        }

        void IConnectionManager.OnConnected(ConnectionInfo info)
        {
            InvokeOnTransportEvent(NetworkEvent.Connect, ServerClientId, default, Time.realtimeSinceStartup);
        }

        void IConnectionManager.OnDisconnected(ConnectionInfo info)
        {
            InvokeOnTransportEvent(NetworkEvent.Disconnect, ServerClientId, default, Time.realtimeSinceStartup);
        }

        void IConnectionManager.OnMessage(IntPtr data, int size, long messageNum, long recvTime, int channel)
        {
            EnsurePayloadCapacity(size);
            Marshal.Copy(data, payloadCache, 0, size);
            InvokeOnTransportEvent(NetworkEvent.Data, ServerClientId, new ArraySegment<byte>(payloadCache, 0, size), Time.realtimeSinceStartup);
        }

        #endregion

        #region SocketManager Implementation

        void ISocketManager.OnConnecting(SocketConnection connection, ConnectionInfo info)
        {
            connection.Accept();
        }

        void ISocketManager.OnConnected(SocketConnection connection, ConnectionInfo info)
        {
            if (connectedClients == null)
            {
                connectedClients = new Dictionary<ulong, Client>();
            }

            if (!connectedClients.ContainsKey(connection.Id))
            {
                connectedClients.Add(connection.Id, new Client
                {
                    connection = connection,
                    steamId = info.Identity.SteamId
                });

                InvokeOnTransportEvent(NetworkEvent.Connect, connection.Id, default, Time.realtimeSinceStartup);
            }
        }

        void ISocketManager.OnDisconnected(SocketConnection connection, ConnectionInfo info)
        {
            if (connectedClients != null && connectedClients.Remove(connection.Id))
            {
                InvokeOnTransportEvent(NetworkEvent.Disconnect, connection.Id, default, Time.realtimeSinceStartup);
            }
        }

        void ISocketManager.OnMessage(SocketConnection connection, NetIdentity identity, IntPtr data, int size, long messageNum, long recvTime, int channel)
        {
            EnsurePayloadCapacity(size);
            Marshal.Copy(data, payloadCache, 0, size);
            InvokeOnTransportEvent(NetworkEvent.Data, connection.Id, new ArraySegment<byte>(payloadCache, 0, size), Time.realtimeSinceStartup);
        }

        #endregion
    }
}
