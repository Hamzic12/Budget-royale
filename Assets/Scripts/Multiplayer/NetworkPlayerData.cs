using System;
using System.Text;
using UnityEngine;

namespace ClashRoyale.Multiplayer
{
    /// <summary>
    /// Player handshake payload sent in the Netcode connection request:
    /// protocol version, sanitized display name and the 8 card IDs of the active deck.
    /// </summary>
    [Serializable]
    public class NetworkPlayerData
    {
        public const int CurrentProtocolVersion = 1;
        public const int MaxPayloadBytes = 8 * 1024;

        public int protocolVersion = CurrentProtocolVersion;
        public string playerName = string.Empty;
        public string[] deckCardIds = Array.Empty<string>();

        public static byte[] ToPayload(NetworkPlayerData data)
        {
            if (data == null) return Array.Empty<byte>();
            string json = JsonUtility.ToJson(data);
            return Encoding.UTF8.GetBytes(json);
        }

        public static bool TryFromPayload(byte[] payload, out NetworkPlayerData data, out string error)
        {
            data = null;
            error = null;

            if (payload == null || payload.Length == 0)
            {
                error = "MISSING PLAYER DATA.";
                return false;
            }

            if (payload.Length > MaxPayloadBytes)
            {
                error = "PLAYER DATA TOO LARGE.";
                return false;
            }

            string json;
            try
            {
                json = Encoding.UTF8.GetString(payload);
            }
            catch (Exception)
            {
                error = "INVALID PLAYER DATA.";
                return false;
            }

            try
            {
                data = JsonUtility.FromJson<NetworkPlayerData>(json);
            }
            catch (Exception)
            {
                data = null;
            }

            if (data == null)
            {
                error = "INVALID PLAYER DATA.";
                return false;
            }

            if (data.protocolVersion != CurrentProtocolVersion)
            {
                data = null;
                error = "INCOMPATIBLE GAME VERSION.";
                return false;
            }

            return true;
        }
    }
}
