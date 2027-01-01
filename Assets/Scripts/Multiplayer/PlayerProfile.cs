using Steamworks;
using UnityEngine;

namespace ClashRoyale.Multiplayer
{
    /// <summary>
    /// Resolves the local player's display name (Steam persona in Steam mode, OS user otherwise).
    /// </summary>
    public static class PlayerProfile
    {
        public static string GetLocalName(bool preferSteam)
        {
            string raw = null;

            if (preferSteam && SteamClient.IsValid)
            {
                try
                {
                    raw = SteamClient.Name;
                }
                catch
                {
                    raw = null;
                }
            }

            if (string.IsNullOrWhiteSpace(raw)) raw = System.Environment.UserName;
            if (string.IsNullOrWhiteSpace(raw)) raw = SystemInfo.deviceName;
            if (string.IsNullOrWhiteSpace(raw)) raw = NetworkDeckValidator.FallbackPlayerName;

            return NetworkDeckValidator.SanitizePlayerName(raw, NetworkDeckValidator.FallbackPlayerName);
        }
    }
}
