using System;
using System.Globalization;
using BepInEx.Configuration;
using CUCoreLib.Data;
using CUCoreLib.Registries;
using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// "CasPrepared" tab in the game's settings menu (CUCoreLib ModOptions). The BepInEx config stays the
    /// storage: a change in the menu is written to the config entry, a change from the console is written
    /// back to the menu, so both always show the same value.
    /// Every row is LocalOnly: CUCoreLib would otherwise copy the host's menu values over a client's own
    /// settings. The host sends the values that matter with our own status replies anyway.
    /// </summary>
    internal static class SettingsMenu
    {
        private const string Tab = "CasPrepared";
        private const string Prefix = "casprepared.";
        private static bool _syncing;

        public static void Register()
        {
            try
            {
                RegisterRows();
            }
            catch (Exception e)
            {
                // the console and the config file still work
                Plugin.Logger.LogError("Settings menu rows could not be registered: " + e);
            }
        }

        private static void RegisterRows()
        {
            // ---- main ----
#if STANDALONE
            Bool("enabled", "Loadout menu", "Loadout menu after spawning in a new run.", ModConfig.Enabled);
#else
            Bool("enabled", "Loadout menu", "Loadout menu for multiplayer sessions you host.", ModConfig.Enabled);
#endif
            Int("budget", "Budget", "Loadout budget per player, in trader value units.", ModConfig.Budget, 0, 1000000);
            Float("mult", "Price multiplier", "Multiplier applied to trader prices.", ModConfig.PriceMultiplier, 0f, 5f,
                v => "x" + v.ToString("0.00", CultureInfo.InvariantCulture));
#if !STANDALONE
            Int("window", "Menu time limit (s)", "How long after spawning the menu stays available. 0 = no time limit.",
                ModConfig.WindowSeconds, 0, 86400);
#endif
            IntFromFloat("radius", "Spawn radius (tiles)", "How far a player may move from the spawn point before the menu closes.",
                ModConfig.MaxDistance, 1, 10000);
            Int("cratetime", "Crate lifetime (s)", "Supply crate lifetime. When it breaks, its contents drop on the floor.",
                ModConfig.CrateLifetimeSeconds, 10, 86400);
            Key("menukey", "Menu key", "Key that opens and closes the loadout menu.", ModConfig.MenuKey);
            // personal preferences, never locked
            Bool("hudicon", "Purchase icon", "Pulsing icon on the screen while a purchase is available and the menu is closed.",
                ModConfig.HudIconEnabled, lockable: false);
            Dropdown("hudcorner", "Purchase icon corner", "Screen corner of the purchase icon.", ModConfig.HudIconCorner,
                new[]
                {
                    new ModDropdownChoice("topright", "Top right"), new ModDropdownChoice("topleft", "Top left"),
                    new ModDropdownChoice("bottomright", "Bottom right"), new ModDropdownChoice("bottomleft", "Bottom left")
                }, lockable: false);

            // ---- random condition ----
            Bool("randomcondition", "Random item condition", "Purchased items arrive worn, sometimes wet, with magazines and bottles partly filled.",
                ModConfig.RandomCondition);
            Int("conditionmin", "Condition min %", "Lowest item condition.", ModConfig.ConditionMinPercent, 0, 100);
            Int("conditionmax", "Condition max %", "Highest item condition.", ModConfig.ConditionMaxPercent, 0, 100);
            Int("wetchance", "Wet chance %", "Chance that an item that can get wet arrives wet.", ModConfig.WetChancePercent, 0, 100);
            Int("fillmin", "Fill min %", "Lowest fill of magazines, guns and liquid containers.", ModConfig.FillMinPercent, 0, 100);
            Int("fillmax", "Fill max %", "Highest fill of magazines, guns and liquid containers.", ModConfig.FillMaxPercent, 0, 100);

            // ---- deeper starts ----
            Bool("delivery", "Delivery FX",
                "A visual effect and a line of dialogue from the scientists that accompanies the appearance of the crate.",
                ModConfig.DeliveryEffects);
            Bool("quickstartcrate", "Quickstart: random crate",
                "Runs that start deeper than the first layer (QoL Quickstart) skip the menu: every player gets a crate of random items worth the budget.",
                ModConfig.QuickstartCrate);
            Bool("quickstartcondition", "Quickstart: random condition", "Items of the Quickstart crate arrive in random condition.",
                ModConfig.QuickstartRandomCondition);

            // ---- every N layers ----
            Bool("repeat", "Menu every N layers", "Open the loadout menu again every N layers.", ModConfig.RepeatEnabled);
            Int("repeatlayers", "Every N layers", "Every how many layers the menu opens again.", ModConfig.RepeatEveryLayers, 1, 20);
            Int("repeatbudget", "Repeat budget", "Budget of a repeat purchase. 0 = same as the main budget.", ModConfig.RepeatBudget, 0, 1000000);

            // ---- Starter Kits ----
            Dropdown("provider", "Starting items from",
                "Only with Starter Kits 1.2.0 or newer installed: which mod gives the starting items.",
                ModConfig.ItemProvider,
                new[] { new ModDropdownChoice("casprepared", "CasPrepared"), new ModDropdownChoice("starterkits", "Starter Kits") });
            Bool("skphysical", "Starter Kits traits and body",
                "Only with Starter Kits 1.2.0 or newer: let it apply traits, body and skills while CasPrepared gives the items.",
                ModConfig.AllowStarterKitsPhysical);

#if !NO_UPDATER
            // ---- updates (personal preference, never locked) ----
            Bool("checkupdates", "Check for updates", "Look for a new CasPrepared release on GitHub when the game starts.",
                ModConfig.CheckForUpdates, lockable: false);
#endif
        }

        // ---- row builders ----

        private static void Bool(string key, string label, string description, ConfigEntry<bool> entry, bool lockable = true)
        {
            var id = Prefix + key;
            Add(ModOptionDefinition.Bool(id, label, description, Tab, entry.Value,
                v => FromMenu(id, entry, v, lockable)), id, entry);
        }

        private static void Int(string key, string label, string description, ConfigEntry<int> entry, int min, int max)
        {
            var id = Prefix + key;
            Add(ModOptionDefinition.Int(id, label, description, Tab, Mathf.Clamp(entry.Value, min, max), min, max,
                v => FromMenu(id, entry, v, true)), id, entry);
        }

        private static void IntFromFloat(string key, string label, string description, ConfigEntry<float> entry, int min, int max)
        {
            var id = Prefix + key;
            ModOptionsRegistry.Register(ModOptionDefinition.Int(id, label, description, Tab,
                    Mathf.Clamp(Mathf.RoundToInt(entry.Value), min, max), min, max,
                    v => FromMenu(id, entry, (float)v, true))
                .LocalOnly());
            entry.SettingChanged += (s, e) => ToMenu(id, Mathf.RoundToInt(entry.Value));
        }

        private static void Float(string key, string label, string description, ConfigEntry<float> entry, float min, float max,
            Func<float, string> format)
        {
            var id = Prefix + key;
            Add(ModOptionDefinition.Float(id, label, description, Tab, Mathf.Clamp(entry.Value, min, max), min, max,
                v => FromMenu(id, entry, (float)Math.Round(v, 2), true), format), id, entry);
        }

        private static void Key(string key, string label, string description, ConfigEntry<KeyCode> entry)
        {
            var id = Prefix + key;
            Add(ModOptionDefinition.Keybind(id, label, description, Tab, entry.Value,
                v => FromMenu(id, entry, v, false)), id, entry);
        }

        private static void Dropdown<TEnum>(string key, string label, string description, ConfigEntry<TEnum> entry,
            ModDropdownChoice[] choices, bool lockable = true) where TEnum : struct, Enum
        {
            var id = Prefix + key;
            ModOptionsRegistry.Register(ModOptionDefinition.Dropdown(id, label, description, Tab,
                    Mathf.Clamp(Convert.ToInt32(entry.Value), 0, choices.Length - 1), choices,
                    v => FromMenu(id, entry, (TEnum)Enum.ToObject(typeof(TEnum), v), lockable))
                .LocalOnly());
            entry.SettingChanged += (s, e) => ToMenu(id, Convert.ToInt32(entry.Value));
        }

        private static void Add<T>(ModOptionDefinition definition, string id, ConfigEntry<T> entry)
        {
            ModOptionsRegistry.Register(definition.LocalOnly());
            entry.SettingChanged += (s, e) => ToMenu(id, entry.Value);
        }

        // ---- two-way sync ----

        /// <summary>
        /// The game applies a menu value (at startup with the saved value, and on every change).
        /// Locked settings (a running campaign, see LoadoutCommands.MenuLockReason) snap back with an alert.
        /// </summary>
        private static void FromMenu<T>(string id, ConfigEntry<T> entry, T value, bool lockable)
        {
            if (_syncing || Equals(entry.Value, value)) return;
            var reason = lockable ? LoadoutCommands.MenuLockReason() : null;
            if (reason != null)
            {
                ToMenu(id, entry.Value);
                Alert(reason);
                return;
            }
            _syncing = true;
            try
            {
                entry.Value = value;
            }
            finally
            {
                _syncing = false;
            }
        }

        /// <summary>Writes a value changed elsewhere (console, Together's rules panel) into the game's settings file.</summary>
        private static void ToMenu(string id, object value)
        {
            if (_syncing) return;
            _syncing = true;
            try
            {
                var setting = Settings.Get<Setting>(id);
                if (setting == null) return;
                setting.SetValue(value);
                Settings.SaveSettings();
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Could not update settings menu row {id}: {e.Message}");
            }
            finally
            {
                _syncing = false;
            }
        }

        private static void Alert(string text)
        {
            if (PlayerCamera.main != null) PlayerCamera.main.DoAlert(text);
            ConsoleScript.instance?.LogToConsole("[CasPrepared] " + text);
        }
    }
}
