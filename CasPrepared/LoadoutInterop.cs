using BepInEx.Bootstrap;
#if STANDALONE
using CUCoreLib.Networking;
#else
using Together;
#endif

namespace CasPrepared.Interop
{
    /// <summary>
    /// Public contract for other mods (agreed with Starter Kits, mcshooturface.casualtiesunknown.starterkits).
    /// Found by reflection by full type name in either build (CasPrepared.dll / CasPreparedStandalone.dll),
    /// so neither mod depends on the other. Properties have no side effects.
    ///
    /// ItemProvider - who hands out the starting ITEMS in the current run/session:
    ///   "none"        CasPrepared is not active (turned off, or the multiplayer host has no CasPrepared 1.1+).
    ///   "pending"     multiplayer client only, before the host's status arrives.
    ///   "casprepared" the CasPrepared menu gives the items; Starter Kits gives none.
    ///   "starterkits" Starter Kits gives the items; CasPrepared stays idle.
    /// AllowStarterKitsPhysical - with "casprepared", Starter Kits may still apply traits/ailments,
    ///   amputations/prostheses, vitals and skills.
    ///
    /// Single player (standalone build): the player's choice. Multiplayer: the host's rule (read it on the host).
    /// The multiplayer build outside a Together session reports "none": it gives nothing in single player.
    /// </summary>
    public static class LoadoutInterop
    {
        public const int ApiVersion = 2;

        public const string ProviderNone = "none";
        public const string ProviderPending = "pending";
        public const string ProviderCasPrepared = "casprepared";
        public const string ProviderStarterKits = "starterkits";

        public const string StarterKitsGuid = "mcshooturface.casualtiesunknown.starterkits";

        /// <summary>First Starter Kits version that reads this contract. Older ones step aside whenever CasPrepared is installed.</summary>
        public static readonly System.Version StarterKitsMinVersion = new System.Version(1, 2, 0);

        // ---- API v2: rules for one run (Daily Seeds). Strings only, so callers need no shared types. ----

        /// <summary>
        /// Rules for the current / next run, in memory only: they replace the player's settings without changing them.
        /// Call it before the run starts; they survive the world load and are dropped by ClearRunRules or, as a
        /// safety net, when the game is back in the main menu after a run. In multiplayer: call it on the host.
        /// Returns false with a reason, and applies nothing, for malformed or unsupported rules.
        /// JSON keys are listed in RunRules.cs; only "version": 1 is required, missing ones take CasPrepared's defaults.
        /// </summary>
        public static bool SetRunRules(string rulesJson, out string error) => global::CasPrepared.RunRules.TrySet(rulesJson, out error);

        /// <summary>Back to the player's own settings.</summary>
        public static void ClearRunRules() => global::CasPrepared.RunRules.Clear();

        /// <summary>Hash of the rules in force (defaults included), or null. Read it after SetRunRules and compare later.</summary>
        public static string RunRulesHash => global::CasPrepared.RunRules.Hash;

        /// <summary>Loadouts handed out on this machine since the game started (host: to every player).</summary>
        public static int DeliveredCount => global::CasPrepared.LoadoutReport.Count;

        /// <summary>The latest one as JSON: rulesHash, kind, local, layer, budget, cost, items. Null when none.</summary>
        public static string LastDeliveredJson => DeliveredJson(DeliveredCount - 1);

        /// <summary>One of them by index (0 .. DeliveredCount - 1), or null.</summary>
        public static string DeliveredJson(int index) => global::CasPrepared.LoadoutReport.At(index);

        private static bool? _starterKitsInstalled;

        /// <summary>
        /// Starter Kits is loaded on this machine and is new enough to read this contract.
        /// An older Starter Kits steps aside on its own, so CasPrepared keeps giving the items and offers no choice.
        /// </summary>
        public static bool StarterKitsInstalled
        {
            get
            {
                // plugins load before any game frame runs, so the first real query sees the full list
                if (_starterKitsInstalled == null)
                    _starterKitsInstalled = Chainloader.PluginInfos.TryGetValue(StarterKitsGuid, out var info) &&
                                            info?.Metadata?.Version != null && info.Metadata.Version >= StarterKitsMinVersion;
                return _starterKitsInstalled.Value;
            }
        }

        /// <summary>Starter Kits is loaded but too old to read this contract (for the log only).</summary>
        internal static bool StarterKitsOutdated =>
            !StarterKitsInstalled && Chainloader.PluginInfos.ContainsKey(StarterKitsGuid);

        public static string ItemProvider
        {
            get
            {
#if STANDALONE
                // the standalone build stays idle in multiplayer sessions
                if (MultiplayerBridge.IsRunning) return ProviderNone;
#else
                // the multiplayer build gives nothing outside a Together session
                if (!Net.IsRunning) return ProviderNone;
                if (!Net.IsServer) return global::CasPrepared.LoadoutClient.HostItemProvider;
#endif
                return LocalItemProvider;
            }
        }

        public static bool AllowStarterKitsPhysical
        {
            get
            {
#if STANDALONE
                if (MultiplayerBridge.IsRunning) return true;
#else
                if (!Net.IsRunning) return true;
                if (!Net.IsServer) return global::CasPrepared.LoadoutClient.HostAllowsStarterKitsPhysical;
#endif
                return global::CasPrepared.RunRules.Get(global::CasPrepared.ModConfig.AllowStarterKitsPhysical);
            }
        }

        /// <summary>The setting on this machine (single player, or the host's rule in multiplayer).</summary>
        internal static string LocalItemProvider
        {
            get
            {
                if (!global::CasPrepared.RunRules.Get(global::CasPrepared.ModConfig.Enabled)) return ProviderNone;
                if (StarterKitsInstalled && global::CasPrepared.RunRules.Get(global::CasPrepared.ModConfig.ItemProvider) == global::CasPrepared.ItemProviderChoice.StarterKits)
                    return ProviderStarterKits;
                return ProviderCasPrepared;
            }
        }

        /// <summary>CasPrepared's own menu is active on this machine's side (host or single player).</summary>
        internal static bool CasPreparedGivesItems => LocalItemProvider == ProviderCasPrepared;

        private static string _logged;

        /// <summary>Logs the contract values when they change (for testing together with Starter Kits).</summary>
        internal static void LogChanges()
        {
            var now = ItemProvider + "/" + AllowStarterKitsPhysical;
            if (now == _logged) return;
            _logged = now;
            global::CasPrepared.Plugin.Logger.LogInfo($"Interop: provider={ItemProvider}, skPhysical={AllowStarterKitsPhysical}" +
                                              (StarterKitsInstalled ? " (Starter Kits installed)"
                                               : StarterKitsOutdated ? $" (Starter Kits older than {StarterKitsMinVersion}: it steps aside, no choice offered)"
                                               : string.Empty));
        }
    }
}
