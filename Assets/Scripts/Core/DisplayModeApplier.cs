using System.Diagnostics;
using UnityEngine;

namespace ClashRoyale.Core
{
    /// <summary>
    /// Runtime helper (standalone Windows player only) that applies the deferred
    /// Fullscreen Windowed window placement after Unity has applied the mode change.
    /// </summary>
    public sealed class DisplayModeApplier : MonoBehaviour
    {
        private static System.IntPtr _cachedHandle;

        private void Update()
        {
            if (GameSettings.ConsumeFullscreenWindowedRequest())
            {
                GameSettings.ApplyFullscreenWindowedPlacement();
            }
        }

        internal static System.IntPtr GetGameWindowHandle()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (_cachedHandle == System.IntPtr.Zero)
            {
                Process process = Process.GetCurrentProcess();
                _cachedHandle = process.MainWindowHandle;
            }
            return _cachedHandle;
#else
            return System.IntPtr.Zero;
#endif
        }
    }
}
