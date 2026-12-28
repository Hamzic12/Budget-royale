using UnityEngine;

namespace ClashRoyale.Core
{
    /// <summary>
    /// Player-persisted settings (PlayerPrefs). One place for values read across
    /// scenes (menu -> match). Currently only mouse sensitivity multiplier for
    /// first-person look; more settings can be added here.
    /// </summary>
    public static class GameSettings
    {
        private const string SensitivityKey = "BR_MouseSensitivityMultiplier";

        public static float MouseSensitivityMultiplier
        {
            get => Mathf.Clamp(PlayerPrefs.GetFloat(SensitivityKey, 1f), 0.1f, 5f);
            set
            {
                PlayerPrefs.SetFloat(SensitivityKey, Mathf.Clamp(value, 0.1f, 5f));
                PlayerPrefs.Save();
            }
        }
    }
}
