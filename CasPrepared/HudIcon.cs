using CUCoreLib.Helpers;
using UnityEngine;

namespace CasPrepared
{
    internal enum HudCorner { TopRight, TopLeft, BottomRight, BottomLeft }

    /// <summary>
    /// Pulsing icon with the menu key under it, shown while a purchase is available and the menu is closed.
    /// Turns red when the time runs out or the player is about to leave the purchase zone.
    /// </summary>
    internal static class HudIcon
    {
#if !STANDALONE
        private const float UrgentSeconds = 30f;
#endif
        private const float UrgentRange = 0.75f; // share of the allowed distance
        private const int SpriteSize = 32;

        private static readonly Color UrgentColor = new Color(1f, 0.25f, 0.2f);
        private static Sprite _sprite;
        private static bool _tried;
        private static GUIStyle _keyStyle, _keySource;

        private static Sprite Icon
        {
            get
            {
                if (_tried) return _sprite;
                _tried = true;
                _sprite = AssetLoader.LoadEmbeddedSprite("images.button.png", SpriteSize, typeof(HudIcon).Assembly);
                if (_sprite != null && _sprite.texture != null) _sprite.texture.filterMode = FilterMode.Point;
                return _sprite;
            }
        }

        private static bool Visible
        {
            get
            {
                if (!ModConfig.HudIconEnabled.Value || LoadoutUI.IsOpen || !LoadoutClient.IsAvailable) return false;
                var world = WorldGeneration.world;
                return world != null && !world.generatingWorld && PlayerCamera.main != null && !PauseHandler.paused;
            }
        }

        private static bool Urgent =>
#if !STANDALONE // single player has no time limit
            (LoadoutClient.HasTimeLimit && LoadoutClient.RemainingSeconds <= UrgentSeconds) ||
#endif
            LoadoutClient.Distance > LoadoutClient.MaxDistance * UrgentRange;

        public static void Draw()
        {
            if (Event.current.type != EventType.Repaint || !Visible) return;
            PixelSkin.Ensure();
            float u = PixelSkin.Unit;
            float size = Mathf.Max(1, Mathf.RoundToInt(u * 2.4f / SpriteSize)) * SpriteSize * 1.5f;
            float textH = Mathf.Round(u * 1.2f);
            float margin = Mathf.Round(u * 0.8f);

            var corner = ModConfig.HudIconCorner.Value;
            bool left = corner == HudCorner.TopLeft || corner == HudCorner.BottomLeft;
            bool top = corner == HudCorner.TopLeft || corner == HudCorner.TopRight;
            var icon = new Rect(left ? margin : Screen.width - margin - size,
                top ? margin : Screen.height - margin - size - textH, size, size);

            bool urgent = Urgent;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (urgent ? 7f : 2.5f));
            var tint = urgent ? UrgentColor : Color.white;
            tint.a = Mathf.Lerp(0.5f, 1f, pulse);

            var prev = GUI.color;
            try
            {
                // dark backing: the sprite is white and see-through, snow and bright light would swallow it
                float px = size / SpriteSize;
                GUI.color = new Color(0f, 0f, 0f, 0.45f);
                GUI.DrawTexture(new Rect(icon.x + px, icon.y + px, size - 2f * px, size - 2f * px), Texture2D.whiteTexture);
                GUI.color = tint;
                PixelSkin.DrawSprite(icon, Icon);

                if (ModConfig.MenuKey.Value == KeyCode.None) return;
                EnsureKeyStyle();
                var key = ModConfig.MenuKey.Value.ToString();
                var style = PixelSkin.Fit(_keyStyle, key, size);
                var label = new Rect(icon.x, icon.yMax, size, textH);
                GUI.color = new Color(0f, 0f, 0f, 0.8f); // shadow
                GUI.Label(new Rect(label.x + 1f, label.y + 1f, label.width, label.height), key, style);
                GUI.color = new Color(tint.r, tint.g, tint.b, 1f);
                GUI.Label(label, key, style);
            }
            finally
            {
                GUI.color = prev;
            }
        }

        private static void EnsureKeyStyle()
        {
            if (_keyStyle != null && _keySource == PixelSkin.Small) return;
            _keySource = PixelSkin.Small;
            _keyStyle = new GUIStyle(_keySource) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            _keyStyle.normal.textColor = Color.white;
        }
    }
}
