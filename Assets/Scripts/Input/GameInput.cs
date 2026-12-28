using UnityEngine;
using UnityEngine.InputSystem;

namespace ClashRoyale.InputSystem
{
    /// <summary>
    /// Thin shim over the new Input System that mirrors the old Input Manager API
    /// used across the project (mouse position/buttons, WASD axes, mouse look,
    /// scroll wheel, number keys, E/Escape). Lets gameplay code ask questions
    /// without wiring up InputActionAssets everywhere.
    /// Buttons/keys use WasPressedThisFrame etc., which - like the old
    /// GetMouseButtonDown/GetKeyDown - are only true during the Update frame in
    /// which the press edge occurred. Poll from MonoBehaviour.Update.
    /// </summary>
    public static class GameInput
    {
        public static Vector2 MousePosition => Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;

        public static bool MouseButton(int button)
        {
            var m = Mouse.current;
            if (m == null) return false;
            return button switch
            {
                0 => m.leftButton.isPressed,
                1 => m.rightButton.isPressed,
                2 => m.middleButton.isPressed,
                _ => false,
            };
        }

        public static bool MouseButtonDown(int button)
        {
            var m = Mouse.current;
            if (m == null) return false;
            return button switch
            {
                0 => m.leftButton.wasPressedThisFrame,
                1 => m.rightButton.wasPressedThisFrame,
                2 => m.middleButton.wasPressedThisFrame,
                _ => false,
            };
        }

        // Old "Mouse X/Y" axes had sensitivity 0.1 in InputManager.asset, so a pixel of
        // mouse motion contributed 0.1 to the axis. SCALE raw pixel delta by the same
        // 0.1 so the effective look gain is identical to before the migration
        // (2.4 sensitivity field * 0.1), instead of spinning 10x too fast.
        private const float LegacyMouseAxisSensitivity = 0.1f;

        public static Vector2 MouseDelta => Mouse.current != null
            ? Mouse.current.delta.ReadValue() * LegacyMouseAxisSensitivity
            : Vector2.zero;

        /// <summary>Signed wheel steps this frame (old "Mouse ScrollWheel" axis, +1 per notch up).</summary>
        public static float ScrollWheel
        {
            get
            {
                if (Mouse.current == null) return 0f;
                float y = Mouse.current.scroll.ReadValue().y;
                return y > 0.01f ? 1f : y < -0.01f ? -1f : 0f;
            }
        }

        /// <summary>Keyboard + WASD/arrow move axes, each in [-1, 1] (old Horizontal/Vertical raw).</summary>
        public static float Horizontal
        {
            get
            {
                var kb = Keyboard.current;
                if (kb == null) return 0f;
                float v = 0f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) v += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) v -= 1f;
                return v;
            }
        }

        public static float Vertical
        {
            get
            {
                var kb = Keyboard.current;
                if (kb == null) return 0f;
                float v = 0f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) v += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) v -= 1f;
                return v;
            }
        }

        public static bool KeyDown(Key key) => Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame;

        public static bool KeyPressed(Key key) => Keyboard.current != null && Keyboard.current[key].isPressed;

        // Convenience verbs matching the old call sites.
        public static bool Alpha1Down => KeyDown(Key.Digit1);
        public static bool Alpha2Down => KeyDown(Key.Digit2);
        public static bool Alpha3Down => KeyDown(Key.Digit3);
        public static bool Alpha4Down => KeyDown(Key.Digit4);
        public static bool EscapeDown => KeyDown(Key.Escape);
        public static bool EDown => KeyDown(Key.E);
    }
}
