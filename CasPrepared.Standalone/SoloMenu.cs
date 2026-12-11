using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// Menu-side UI of the standalone build: a switch on the character select (run settings) screen,
    /// where the run that will be affected is being set up.
    /// Without Starter Kits: ON / OFF. With Starter Kits: who gives the items (CasPrepared / Starter Kits / nobody),
    /// plus whether Starter Kits may still apply traits and body while CasPrepared gives the items.
    /// </summary>
    internal static class SoloMenu
    {
        private enum Mode { CasPrepared, StarterKits, Off }

        public static void Draw()
        {
            if (WorldGeneration.world != null || RunRules.Active) return;
            var pre = PreRunScript.instance;
            if (pre == null) return;

            if (IsRunSettingsOpen(pre)) DrawSwitch();
        }

        private static bool IsRunSettingsOpen(PreRunScript pre) =>
            pre.runSettingsScreen != null && pre.runSettingsScreen.activeInHierarchy && !pre.startedLoading;

        private static bool WithStarterKits => Interop.LoadoutInterop.StarterKitsInstalled;

        private static Mode Current =>
            !ModConfig.Enabled.Value ? Mode.Off
            : WithStarterKits && ModConfig.ItemProvider.Value == ItemProviderChoice.StarterKits ? Mode.StarterKits
            : Mode.CasPrepared;

        private static void Set(Mode mode)
        {
            ModConfig.Enabled.Value = mode != Mode.Off;
            if (mode != Mode.Off)
                ModConfig.ItemProvider.Value = mode == Mode.StarterKits ? ItemProviderChoice.StarterKits : ItemProviderChoice.CasPrepared;
        }

        private static Mode Next(Mode mode)
        {
            if (!WithStarterKits) return mode == Mode.Off ? Mode.CasPrepared : Mode.Off;
            switch (mode)
            {
                case Mode.CasPrepared: return Mode.StarterKits;
                case Mode.StarterKits: return Mode.Off;
                default: return Mode.CasPrepared;
            }
        }

        private static string Caption(Mode mode)
        {
            if (!WithStarterKits) return mode == Mode.Off ? Text.SoloMenuOff : Text.SoloMenuOn;
            switch (mode)
            {
                case Mode.CasPrepared: return Text.SoloItemsCasPrepared;
                case Mode.StarterKits: return Text.SoloItemsStarterKits;
                default: return Text.SoloMenuOff;
            }
        }

        private static string Note(Mode mode)
        {
            switch (mode)
            {
                case Mode.CasPrepared: return Text.SoloNoteOn;
                case Mode.StarterKits: return Text.SoloNoteSk;
                default: return WithStarterKits ? Text.SoloNoteSkUsual : Text.SoloNoteOff;
            }
        }

        /// <summary>Framed switch in the top-left corner of the character select screen (keeps the screen title clear).</summary>
        private static void DrawSwitch()
        {
            PixelSkin.Ensure();
            float u = PixelSkin.Unit;
            var mode = Current;
            string note = Note(mode);
            bool physicalRow = WithStarterKits && mode == Mode.CasPrepared;
            string physical = Text.F(Text.SoloSkPhysical, ModConfig.AllowStarterKitsPhysical.Value ? Text.On : Text.Off);

            var noteStyle = mode == Mode.Off ? PixelSkin.Muted : PixelSkin.Accent;
            float w = Mathf.Max(Mathf.Max(PixelSkin.BigButton.CalcSize(new GUIContent(Text.SoloItemsStarterKits)).x,
                                PixelSkin.BigButton.CalcSize(new GUIContent(Caption(mode))).x) + u * 2f,
                                noteStyle.CalcSize(new GUIContent(note)).x + u * 2f);
            float h = u * (physicalRow ? 6.6f : 4.6f);
            var panel = new Rect(u * 0.6f, u * 0.6f, w, h);

            var prevSkin = GUI.skin;
            GUI.skin = PixelSkin.Skin;
            try
            {
                GUI.Box(panel, GUIContent.none, PixelSkin.Panel);
                var button = new Rect(panel.x + u * 0.5f, panel.y + u * 0.5f, panel.width - u, u * 2.2f);
                if (GUI.Button(button, Caption(mode), PixelSkin.BigButton))
                {
                    Set(Next(mode));
                    Click();
                }
                var noteRect = new Rect(panel.x, button.yMax + u * 0.2f, panel.width, u * 1.4f);
                GUI.Label(noteRect, note, new GUIStyle(noteStyle) { alignment = TextAnchor.MiddleCenter });

                if (physicalRow)
                {
                    var small = new Rect(button.x, noteRect.yMax + u * 0.1f, button.width, u * 1.6f);
                    if (GUI.Button(small, physical, PixelSkin.Fit(PixelSkin.SmallButton, physical, small.width)))
                    {
                        ModConfig.AllowStarterKitsPhysical.Value = !ModConfig.AllowStarterKitsPhysical.Value;
                        Click();
                    }
                }
            }
            finally
            {
                GUI.skin = prevSkin;
            }
        }

        private static void Click()
        {
            try { PlayerCamera.PlayUISound("click"); } catch { /* cosmetic */ }
        }
    }
}
