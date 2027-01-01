using UnityEngine;

namespace ClashRoyale.Core
{
    public enum GameDisplayMode
    {
        Windowed = 0,
        FullscreenWindowed = 1,
        Fullscreen = 2
    }

    /// <summary>
    /// Player-persisted settings (PlayerPrefs). One place for values read across
    /// scenes (menu -> match).
    /// </summary>
    public static class GameSettings
    {
        private const string SensitivityKey = "BR_MouseSensitivityMultiplier";
        private const string DisplayModeKey = "BR_DisplayMode";

        private const int WindowedWidth = 1600;
        private const int WindowedHeight = 900;

        public static float MouseSensitivityMultiplier
        {
            get => Mathf.Clamp(PlayerPrefs.GetFloat(SensitivityKey, 1f), 0.1f, 5f);
            set
            {
                PlayerPrefs.SetFloat(SensitivityKey, Mathf.Clamp(value, 0.1f, 5f));
                PlayerPrefs.Save();
            }
        }

        /// <summary>
        /// Display mode used by the standalone build. Defaults to borderless
        /// fullscreen-windowed, matching the previous project setting.
        /// </summary>
        public static GameDisplayMode DisplayMode
        {
            get => (GameDisplayMode)Mathf.Clamp(PlayerPrefs.GetInt(DisplayModeKey, (int)GameDisplayMode.FullscreenWindowed), 0, 2);
            set
            {
                PlayerPrefs.SetInt(DisplayModeKey, Mathf.Clamp((int)value, 0, 2));
                PlayerPrefs.Save();
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplySavedDisplayModeOnStartup()
        {
            ApplyDisplayMode();
        }

        public static void ApplyDisplayMode()
        {
            switch (DisplayMode)
            {
                case GameDisplayMode.Windowed:
                    Screen.SetResolution(WindowedWidth, WindowedHeight, FullScreenMode.Windowed);
                    break;
                case GameDisplayMode.Fullscreen:
                    Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.ExclusiveFullScreen);
                    break;
                default:
                    Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
                    break;
            }
        }

    }
}
