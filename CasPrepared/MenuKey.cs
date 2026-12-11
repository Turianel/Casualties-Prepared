using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// The menu key, read two ways: Unity hides key presses from Input.GetKeyDown while an IMGUI text field
    /// (ours or another mod's) has the keyboard, so the GUI key event is the fallback. One press is handed out once.
    /// </summary>
    internal static class MenuKey
    {
        private static int _inputFrame = -10;
        private static int _guiFrame = -10;
        private static int _consumedFrame = -10;
        private static bool _held;
        private static float _lastDown;

        /// <summary>Call first in OnGUI.</summary>
        public static void OnGui()
        {
            var e = Event.current;
            var key = ModConfig.MenuKey.Value;
            if (key == KeyCode.None || e.keyCode != key) return;
            if (e.type == EventType.KeyUp) _held = false;
            else if (e.type == EventType.KeyDown)
            {
                // a held key repeats its event; the time limit covers a missed KeyUp
                bool fresh = !_held || Time.unscaledTime - _lastDown > 1f;
                _held = true;
                _lastDown = Time.unscaledTime;
                if (fresh && _inputFrame != Time.frameCount) _guiFrame = Time.frameCount;
            }
        }

        /// <summary>True once per press. Ignored while the player types into our window, unless it is an F key.</summary>
        public static bool Consume()
        {
            int frame = Time.frameCount;
            if (_consumedFrame == frame) return false;
            bool input = Input.GetKeyDown(ModConfig.MenuKey.Value);
            if (input) _inputFrame = frame;
            if (!input && frame - _guiFrame > 1) return false;
            _guiFrame = -10;
            _consumedFrame = frame;
            var key = ModConfig.MenuKey.Value;
            bool types = key < KeyCode.F1 || key > KeyCode.F15;
            return !(types && LoadoutUI.IsSearchFocused);
        }
    }
}
