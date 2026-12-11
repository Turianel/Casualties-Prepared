using BepInEx.Configuration;
using UnityEngine;

namespace CasPrepared
{
    /// <summary>Who gives the starting items when Starter Kits is installed too (see Interop.LoadoutInterop).</summary>
    internal enum ItemProviderChoice { CasPrepared, StarterKits }

    /// <summary>
    /// Host-side tuning values. Only the host's values matter: clients receive them with every status reply.
    /// Gameplay code reads them through RunRules.Get, so the rules of a seeded run can replace them.
    /// Changed through the in-game console (see LoadoutCommands) and persisted in the BepInEx config file.
    /// </summary>
    internal static class ModConfig
    {
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<int> Budget;
        public static ConfigEntry<float> PriceMultiplier;
#if !STANDALONE
        public static ConfigEntry<int> WindowSeconds; // standalone: no time limit, only the distance limit
#endif
        public static ConfigEntry<float> MaxDistance;
        public static ConfigEntry<int> CrateLifetimeSeconds;
        public static ConfigEntry<KeyCode> MenuKey;
        public static ConfigEntry<ItemProviderChoice> ItemProvider;
        public static ConfigEntry<bool> AllowStarterKitsPhysical;

        // random item condition (whole numbers, percent)
        public static ConfigEntry<bool> RandomCondition;
        public static ConfigEntry<int> ConditionMinPercent;
        public static ConfigEntry<int> ConditionMaxPercent;
        public static ConfigEntry<int> WetChancePercent;
        public static ConfigEntry<int> FillMinPercent;
        public static ConfigEntry<int> FillMaxPercent;

        // runs that start deeper (QoL Quickstart and similar)
        public static ConfigEntry<bool> QuickstartCrate;
        public static ConfigEntry<bool> QuickstartRandomCondition;
        public static ConfigEntry<bool> DeliveryEffects;

        // another purchase every N layers
        public static ConfigEntry<bool> RepeatEnabled;
        public static ConfigEntry<int> RepeatEveryLayers;
        public static ConfigEntry<int> RepeatBudget;

        // HUD icon while a purchase is available
        public static ConfigEntry<bool> HudIconEnabled;
        public static ConfigEntry<HudCorner> HudIconCorner;

#if !NO_UPDATER
        public static ConfigEntry<bool> CheckForUpdates;
#endif

#if STANDALONE
        private const string Section = "Loadout";
        private const string KeySection = "Loadout";
#else
        private const string Section = "Host";
        private const string KeySection = "Client";
#endif

        public static void Init(ConfigFile cfg)
        {
#if STANDALONE
            Enabled = cfg.Bind(Section, "Enabled", true,
                "Loadout menu after spawning in a new run. " +
                "Also toggled on the character select screen or with 'casprep enable' (main menu only).");
#else
            Enabled = cfg.Bind(Section, "Enabled", true,
                "Loadout menu for multiplayer sessions you host. " +
                "Also toggled from Together's Server settings or with 'casprep enable'.");
#endif

            Budget = cfg.Bind(Section, "Budget", 100,
                new ConfigDescription("Loadout budget per player (in trader value units).",
                    new AcceptableValueRange<int>(0, 1000000)));

            PriceMultiplier = cfg.Bind(Section, "PriceMultiplier", 1.0f,
                new ConfigDescription("Multiplier applied to base trader prices.",
                    new AcceptableValueRange<float>(0f, 100f)));

#if !STANDALONE
            WindowSeconds = cfg.Bind(Section, "WindowSeconds", 300,
                new ConfigDescription("How long after spawning the loadout menu stays available. 0 = no time limit.",
                    new AcceptableValueRange<int>(0, 86400)));
#endif

            MaxDistance = cfg.Bind(Section, "MaxDistance", 100f,
                new ConfigDescription("How far (tiles) a player may move from the spawn point before the menu closes.",
                    new AcceptableValueRange<float>(1f, 10000f)));

            CrateLifetimeSeconds = cfg.Bind(Section, "CrateLifetimeSeconds", 300,
                new ConfigDescription("Supply crate lifetime. When it breaks, its contents drop on the floor.",
                    new AcceptableValueRange<int>(10, 86400)));

            MenuKey = cfg.Bind(KeySection, "MenuKey", KeyCode.F6, "Key that toggles the loadout menu.");

            ItemProvider = cfg.Bind("StarterKits", "ItemProvider", ItemProviderChoice.CasPrepared,
                "Only used when the Starter Kits mod is installed: which mod gives the starting items. " +
                "CasPrepared = this loadout menu, StarterKits = Starter Kits' full kit (this menu stays off). " +
                "In multiplayer the host's value applies.");
            AllowStarterKitsPhysical = cfg.Bind("StarterKits", "AllowStarterKitsPhysical", true,
                "Only used when the Starter Kits mod is installed and CasPrepared gives the items: " +
                "let Starter Kits still apply traits, ailments, amputations, prostheses, vitals and skills.");

            const string cond = "ItemCondition";
            RandomCondition = cfg.Bind(cond, "Enabled", false,
                "Purchased items arrive in random condition: worn, sometimes wet, magazines and bottles partly filled.");
            ConditionMinPercent = cfg.Bind(cond, "ConditionMinPercent", 50, Percent("Lowest item condition."));
            ConditionMaxPercent = cfg.Bind(cond, "ConditionMaxPercent", 100, Percent("Highest item condition."));
            WetChancePercent = cfg.Bind(cond, "WetChancePercent", 10, Percent("Chance that an item that can get wet arrives wet (it dries like any wet item)."));
            FillMinPercent = cfg.Bind(cond, "FillMinPercent", 30, Percent("Lowest fill of magazines, guns and liquid containers."));
            FillMaxPercent = cfg.Bind(cond, "FillMaxPercent", 100, Percent("Highest fill of magazines, guns and liquid containers."));

            const string quick = "Quickstart";
            QuickstartCrate = cfg.Bind(quick, "RandomCrate", true,
                "When a run starts deeper than the first layer (QoL Quickstart), skip the menu and give every player " +
                "a crate of random items worth the budget right away.");
            QuickstartRandomCondition = cfg.Bind(quick, "RandomCondition", true,
                "Items of that crate arrive in random condition (uses the ItemCondition ranges).");

            DeliveryEffects = cfg.Bind("Delivery", "Teleport", true,
                "The Corporation teleports the crate in: a voice line, then the teleport effect and the crate a few seconds later. " +
                "Off: the crate appears right away.");

            const string repeat = "EveryNLayers";
            RepeatEnabled = cfg.Bind(repeat, "Enabled", false, "Open the loadout menu again every N layers.");
            RepeatEveryLayers = cfg.Bind(repeat, "Layers", 3,
                new ConfigDescription("Every how many layers the menu opens again.", new AcceptableValueRange<int>(1, 20)));
            RepeatBudget = cfg.Bind(repeat, "Budget", 0,
                new ConfigDescription("Budget of a repeat purchase. 0 = same as the main budget.", new AcceptableValueRange<int>(0, 1000000)));

            HudIconEnabled = cfg.Bind("Hud", "Icon", true,
                "Show a pulsing icon with the menu key while a purchase is available and the menu is closed.");
            HudIconCorner = cfg.Bind("Hud", "IconCorner", HudCorner.TopRight, "Screen corner of that icon.");

#if !NO_UPDATER
            CheckForUpdates = cfg.Bind("Updates", "CheckOnStart", true,
                "Look for a new CasPrepared release on GitHub when the game starts.");
#endif
        }

        private static ConfigDescription Percent(string text) =>
            new ConfigDescription(text, new AcceptableValueRange<int>(0, 100));
    }
}
