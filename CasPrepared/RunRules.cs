using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BepInEx.Configuration;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
#if !STANDALONE
using Together;
#endif

namespace CasPrepared
{
    /// <summary>
    /// Rules another mod sets for one run (Daily Seeds: every player of a seeded run gets the same loadout rules).
    /// They replace the player's own settings in memory only: the config and the item rules file never change.
    /// Anything the rules leave out takes the mod's DEFAULT, not the player's value, so runs stay comparable.
    /// A seeded run whose mod sets no rules gets the defaults too. Cosmetic settings (delivery effect, icon, menu key)
    /// always stay the player's own. Every gameplay setting is read through <see cref="Get{T}"/>. Format: see <see cref="TrySet"/>.
    /// </summary>
    internal static class RunRules
    {
        private const int FormatVersion = 1;

        private sealed class RuleSet
        {
            public readonly Dictionary<ConfigEntryBase, object> Values = new Dictionary<ConfigEntryBase, object>();
            public readonly ItemRules Items = new ItemRules();
            public int MaxPerItem = LoadoutCatalog.DefaultMaxPerItem;
            public int MaxTotalItems = LoadoutCatalog.DefaultMaxTotalItems;
            public string Hash;
        }

        private static RuleSet _set;
        private static RuleSet _defaults;
        private static bool _wasActive;
        private static bool _worldSeen;
        private static Dictionary<string, ConfigEntryBase> _keys;

        public static bool Active => Current != null;

        /// <summary>Rules in force: the ones handed over, else the defaults while a seeded run is on.</summary>
        private static RuleSet Current => _set ?? (DailySeedsLink.RunActive ? Defaults : null);

        private static RuleSet Defaults
        {
            get
            {
                if (_defaults != null) return _defaults;
                var set = Parse("{\"version\":" + FormatVersion + "}");
                // nobody chose who gives the items this run: that stays the player's choice
                set.Values.Remove(ModConfig.Enabled);
                set.Values.Remove(ModConfig.ItemProvider);
                set.Values.Remove(ModConfig.AllowStarterKitsPhysical);
                return _defaults = set;
            }
        }

        /// <summary>Hash of the rules handed over; null when there are none, also while the defaults apply.</summary>
        public static string Hash => _set?.Hash;

        /// <summary>Effective value of a gameplay setting: the run's rules, else the player's config.</summary>
        public static T Get<T>(ConfigEntry<T> entry) =>
            Current is RuleSet set && set.Values.TryGetValue(entry, out var value) ? (T)value : entry.Value;

        public static int RepeatBudget
        {
            get
            {
                int budget = Get(ModConfig.RepeatBudget);
                return budget > 0 ? budget : Get(ModConfig.Budget);
            }
        }

        /// <summary>Effective item rules of this machine (host / single player).</summary>
        public static ItemRules Items => Current?.Items ?? ItemRulesStore.Local;

        public static int MaxPerItem
        {
            get
            {
#if !STANDALONE
                if (Net.IsRunning && !Net.IsServer) return LoadoutClient.HostMaxPerItem;
#endif
                return Current?.MaxPerItem ?? LoadoutCatalog.DefaultMaxPerItem;
            }
        }

        public static int MaxTotalItems
        {
            get
            {
#if !STANDALONE
                if (Net.IsRunning && !Net.IsServer) return LoadoutClient.HostMaxTotalItems;
#endif
                return Current?.MaxTotalItems ?? LoadoutCatalog.DefaultMaxTotalItems;
            }
        }

        /// <summary>JSON key -> setting. Types and ranges come from the config entries.</summary>
        private static Dictionary<string, ConfigEntryBase> Keys => _keys ?? (_keys = new Dictionary<string, ConfigEntryBase>(StringComparer.Ordinal)
        {
            ["budget"] = ModConfig.Budget,
            ["priceMultiplier"] = ModConfig.PriceMultiplier,
#if !STANDALONE
            ["windowSeconds"] = ModConfig.WindowSeconds,
#endif
            ["maxDistance"] = ModConfig.MaxDistance,
            ["crateLifetimeSeconds"] = ModConfig.CrateLifetimeSeconds,
            ["starterKitsPhysical"] = ModConfig.AllowStarterKitsPhysical,
            ["randomCondition"] = ModConfig.RandomCondition,
            ["conditionMinPercent"] = ModConfig.ConditionMinPercent,
            ["conditionMaxPercent"] = ModConfig.ConditionMaxPercent,
            ["wetChancePercent"] = ModConfig.WetChancePercent,
            ["fillMinPercent"] = ModConfig.FillMinPercent,
            ["fillMaxPercent"] = ModConfig.FillMaxPercent,
            ["quickstartCrate"] = ModConfig.QuickstartCrate,
            ["quickstartRandomCondition"] = ModConfig.QuickstartRandomCondition,
            ["repeatEnabled"] = ModConfig.RepeatEnabled,
            ["repeatEveryLayers"] = ModConfig.RepeatEveryLayers,
            ["repeatBudget"] = ModConfig.RepeatBudget
        });

        /// <summary>
        /// Applies rules from JSON. Returns false with a reason, and changes nothing, when anything is wrong:
        /// an unknown key means rules this version cannot enforce, so it is an error as well.
        /// </summary>
        public static bool TrySet(string json, out string error)
        {
            try
            {
                var set = Parse(json);
                _set = set;
                _worldSeen = false;
                error = null;
                Plugin.Logger.LogInfo($"Run rules set by another mod ({set.Hash}): items from {Interop.LoadoutInterop.LocalItemProvider}, " +
                                      $"budget {Get(ModConfig.Budget)}, {set.Items.Prices.Count} prices{(set.Items.HideAll ? " (only these items)" : string.Empty)}.");
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                Plugin.Logger.LogWarning("Run rules refused: " + error);
                return false;
            }
        }

        public static void Clear()
        {
            if (_set == null) return;
            _set = null;
            Plugin.Logger.LogInfo("Run rules cleared: back to the player's own settings.");
        }

        /// <summary>Safety net: back in the main menu after a run, rules the other mod forgot must not stay.</summary>
        public static void Tick()
        {
            if (Active != _wasActive)
            {
                _wasActive = Active;
                Plugin.Logger.LogInfo(_wasActive
                    ? "Settings locked: " + (_set != null ? "rules set by another mod." : "seeded run without loadout rules, CasPrepared's defaults apply.")
                    : "Settings unlocked.");
            }
            if (_set == null) return;
            if (WorldGeneration.world != null) _worldSeen = true;
            else if (_worldSeen && PreRunScript.instance != null) Clear();
        }

        // ---- parsing ----

        private static RuleSet Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new Exception("rules are empty");
            var obj = JObject.Parse(json);
            var set = new RuleSet();
            foreach (var entry in Keys.Values) set.Values[entry] = entry.DefaultValue;

            int version = 0;
            string provider = Interop.LoadoutInterop.ProviderCasPrepared;
            bool allowOnly = false;
            var prices = new Dictionary<string, float>(StringComparer.Ordinal);
            var banned = new List<string>();

            foreach (var prop in obj.Properties())
            {
                switch (prop.Name)
                {
                    case "version": version = ReadInt(prop, 0, int.MaxValue); break;
                    case "provider": provider = ReadProvider(prop); break;
                    case "allowOnly": allowOnly = ReadBool(prop); break;
                    case "prices": ReadPrices(prop, prices); break;
                    case "banned": ReadIds(prop, banned); break;
                    case "maxPerItem": set.MaxPerItem = ReadInt(prop, 1, LoadoutCatalog.DefaultMaxPerItem); break;
                    case "maxTotalItems": set.MaxTotalItems = ReadInt(prop, 1, LoadoutCatalog.DefaultMaxTotalItems); break;
#if STANDALONE
                    // one JSON serves both builds; single player has no time limit
                    case "windowSeconds": ReadInt(prop, 0, 86400); break;
#endif
                    default:
                        if (!Keys.TryGetValue(prop.Name, out var entry)) throw new Exception($"unknown rule '{prop.Name}'");
                        set.Values[entry] = ReadSetting(prop, entry);
                        break;
                }
            }
            if (version != FormatVersion) throw new Exception($"rules version {version} is not supported (expected {FormatVersion})");

            bool casPrepared = provider == Interop.LoadoutInterop.ProviderCasPrepared;
            bool starterKits = provider == Interop.LoadoutInterop.ProviderStarterKits;
            if (starterKits && !Interop.LoadoutInterop.StarterKitsInstalled) throw new Exception("provider 'starterkits': Starter Kits is not installed");
            set.Values[ModConfig.Enabled] = casPrepared || starterKits;
            set.Values[ModConfig.ItemProvider] = starterKits ? ItemProviderChoice.StarterKits : ItemProviderChoice.CasPrepared;

            if (allowOnly)
            {
                if (casPrepared && prices.Count == 0) throw new Exception("allowOnly needs at least one item in prices");
                // listed prices are final, so the server can check an order without game data
                if ((float)set.Values[ModConfig.PriceMultiplier] != 1f) throw new Exception("allowOnly needs priceMultiplier 1");
            }
            if (Item.GlobalItems != null && Item.GlobalItems.Count > 0)
                foreach (var id in prices.Keys)
                    if (!LoadoutCatalog.IsGameItem(id)) throw new Exception($"unknown item '{id}'");

            var priceJson = new JObject();
            foreach (var pair in prices) priceJson[pair.Key] = pair.Value;
            set.Items.ReplaceWith(new JObject
            {
                ["prices"] = priceJson,
                ["added"] = new JArray(prices.Keys), // a priced item is on the list even when traders do not sell it
                ["banned"] = new JArray(banned),
                ["hideAll"] = allowOnly
            });
            set.Hash = ComputeHash(set);
            return set;
        }

        private static Exception Bad(JProperty prop, string expected) => new Exception($"rule '{prop.Name}' must be {expected}");

        private static bool IsNumber(JToken token) => token.Type == JTokenType.Integer || token.Type == JTokenType.Float;

        private static bool ReadBool(JProperty prop)
        {
            if (prop.Value.Type != JTokenType.Boolean) throw Bad(prop, "true or false");
            return prop.Value.Value<bool>();
        }

        private static int ReadInt(JProperty prop, int min, int max)
        {
            if (prop.Value.Type != JTokenType.Integer) throw Bad(prop, "a whole number");
            var value = prop.Value.Value<double>();
            if (!(value >= min && value <= max)) throw Bad(prop, $"between {min} and {max}");
            return (int)value;
        }

        private static object ReadSetting(JProperty prop, ConfigEntryBase entry)
        {
            object value;
            if (entry.SettingType == typeof(bool)) return ReadBool(prop);
            if (entry.SettingType == typeof(int)) value = ReadInt(prop, int.MinValue, int.MaxValue);
            else
            {
                if (!IsNumber(prop.Value)) throw Bad(prop, "a number");
                value = prop.Value.Value<float>();
            }
            var range = entry.Description.AcceptableValues;
            if (range != null && !range.IsValid(value)) throw Bad(prop, "in the range of the CasPrepared setting");
            return value;
        }

        private static string ReadProvider(JProperty prop)
        {
            var value = prop.Value.Type == JTokenType.String ? prop.Value.Value<string>() : null;
            if (value != Interop.LoadoutInterop.ProviderNone && value != Interop.LoadoutInterop.ProviderCasPrepared &&
                value != Interop.LoadoutInterop.ProviderStarterKits)
                throw Bad(prop, "none, casprepared or starterkits");
            return value;
        }

        private static void ReadPrices(JProperty prop, Dictionary<string, float> into)
        {
            if (!(prop.Value is JObject obj)) throw Bad(prop, "an object of item: price");
            foreach (var item in obj.Properties())
            {
                var price = IsNumber(item.Value) ? item.Value.Value<float>() : float.NaN;
                if (string.IsNullOrWhiteSpace(item.Name) || !ItemRules.IsValidPrice(price)) throw new Exception($"bad price of '{item.Name}'");
                into[item.Name] = price;
            }
        }

        private static void ReadIds(JProperty prop, List<string> into)
        {
            if (!(prop.Value is JArray array)) throw Bad(prop, "a list of items");
            foreach (var t in array)
            {
                if (t.Type != JTokenType.String) throw Bad(prop, "a list of items");
                into.Add(t.Value<string>());
            }
        }

        /// <summary>Every effective value, defaults included, so the hash tells runs with different conditions apart.</summary>
        private static string ComputeHash(RuleSet set)
        {
            var sb = new StringBuilder();
            foreach (var pair in Keys.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(pair.Key).Append('=').Append(Convert.ToString(set.Values[pair.Value], CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("enabled=").Append(set.Values[ModConfig.Enabled]).Append('\n');
            sb.Append("provider=").Append(set.Values[ModConfig.ItemProvider]).Append('\n');
            sb.Append("max=").Append(set.MaxPerItem).Append('/').Append(set.MaxTotalItems).Append('\n');
            sb.Append(set.Items.ToJson().ToString(Formatting.None));
            ulong h = 14695981039346656037UL;
            foreach (var b in Encoding.UTF8.GetBytes(sb.ToString()))
            {
                h ^= b;
                h *= 1099511628211UL;
            }
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Loadouts handed out on this machine (host / single player) since the game started, for other mods.</summary>
    internal static class LoadoutReport
    {
        private static readonly List<string> Delivered = new List<string>();

        public static int Count => Delivered.Count;
        public static string At(int index) => index >= 0 && index < Delivered.Count ? Delivered[index] : null;

        /// <param name="kind">"first", "repeat" or "quickstart"</param>
        /// <param name="local">Bought by the player of this machine (false: another player of a hosted session)</param>
        public static void Add(string kind, bool local, int budget, long cost, List<LoadoutOrder.Line> order)
        {
            try
            {
                var mult = RunRules.Get(ModConfig.PriceMultiplier);
                var items = new JArray();
                foreach (var line in order)
                    items.Add(new JObject
                    {
                        ["id"] = line.Entry.Id,
                        ["count"] = line.Count,
                        ["unitPrice"] = line.Entry.BaseValue,
                        ["cost"] = LoadoutCatalog.PriceOf(line.Entry, mult, line.Count)
                    });
                Delivered.Add(new JObject
                {
                    ["rulesHash"] = RunRules.Hash,
                    ["kind"] = kind,
                    ["local"] = local,
                    ["layer"] = LayerCount.Total,
                    ["budget"] = budget,
                    ["cost"] = cost,
                    ["items"] = items
                }.ToString(Formatting.None));
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Loadout report failed: " + e.Message); // never blocks a delivery
            }
        }
    }
}
