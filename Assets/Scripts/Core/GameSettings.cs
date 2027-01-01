using System.Runtime.InteropServices;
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

        private static int _pendingFullscreenWindowedFrames;
        private static DisplayModeApplier _runner;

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
        /// Display mode used by the standalone build. Defaults to Fullscreen Windowed:
        /// a bordered window filling the screen above the taskbar (title bar with
        /// minimize / maximize / close stays visible, taskbar stays visible).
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

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void ApplySavedDisplayModeOnStartup()
        {
            EnsureRunner();
            ApplyDisplayMode();
        }

        private static void EnsureRunner()
        {
            if (_runner != null) return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            var go = new GameObject("DisplayModeApplier");
            Object.DontDestroyOnLoad(go);
            _runner = go.AddComponent<DisplayModeApplier>();
#endif
        }

        public static void ApplyDisplayMode()
        {
            _pendingFullscreenWindowedFrames = 0;
            switch (DisplayMode)
            {
                case GameDisplayMode.Windowed:
                    Screen.SetResolution(WindowedWidth, WindowedHeight, FullScreenMode.Windowed);
                    break;
                case GameDisplayMode.Fullscreen:
                    Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.ExclusiveFullScreen);
                    break;
                default:
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                    // Switch to a plain windowed window first; DisplayModeApplier then
                    // places it over the desktop work area (excluding the taskbar) a few
                    // frames later, once Unity has applied the mode change.
                    EnsureRunner();
                    Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.Windowed);
                    _pendingFullscreenWindowedFrames = 3;
#else
                    Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.MaximizedWindow);
#endif
                    break;
            }
        }

        internal static bool ConsumeFullscreenWindowedRequest()
        {
            if (_pendingFullscreenWindowedFrames <= 0) return false;
            _pendingFullscreenWindowedFrames--;
            return _pendingFullscreenWindowedFrames == 0;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(System.IntPtr hWnd, System.IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(System.IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern System.IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out RECT pvParam, uint fWinIni);

        private const uint SPI_GETWORKAREA = 0x0030;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;

        internal static void ApplyFullscreenWindowedPlacement()
        {
            System.IntPtr hwnd = DisplayModeApplier.GetGameWindowHandle();
            if (hwnd == System.IntPtr.Zero) return;

            int screenW = Display.main.systemWidth;
            int screenH = Display.main.systemHeight;

            RECT work;
            if (!SystemParametersInfo(SPI_GETWORKAREA, 0, out work, 0))
            {
                work.Left = 0;
                work.Top = 0;
                work.Right = screenW;
                work.Bottom = screenH;
            }

            // When the taskbar is set to auto-hide the Windows work area covers the whole
            // screen. Reserve the taskbar strip explicitly so it stays visible / reachable
            // in Fullscreen Windowed.
            RECT taskbar;
            System.IntPtr tray = FindWindow("Shell_TrayWnd", null);
            if (tray != System.IntPtr.Zero && GetWindowRect(tray, out taskbar))
            {
                int barW = taskbar.Right - taskbar.Left;
                int barH = taskbar.Bottom - taskbar.Top;
                if (barW > barH && barH > 0 && barH <= 160)
                {
                    // Horizontal taskbar: bottom (most common) or top.
                    if (taskbar.Top >= screenH / 2 && work.Bottom > screenH - barH)
                        work.Bottom = screenH - barH;
                    else if (taskbar.Bottom <= screenH / 2 && work.Top < barH)
                        work.Top = barH;
                }
                else if (barH > barW && barW > 0 && barW <= 200)
                {
                    // Vertical taskbar: left or right.
                    if (taskbar.Left >= screenW / 2 && work.Right > screenW - barW)
                        work.Right = screenW - barW;
                    else if (taskbar.Right <= screenW / 2 && work.Left < barW)
                        work.Left = barW;
                }
            }

            int width = Mathf.Max(320, work.Right - work.Left);
            int height = Mathf.Max(240, work.Bottom - work.Top);
            SetWindowPos(hwnd, System.IntPtr.Zero, work.Left, work.Top, width, height,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
#else
        internal static void ApplyFullscreenWindowedPlacement()
        {
        }
#endif
    }
}
