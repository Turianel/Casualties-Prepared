using System;
using System.Collections.Generic;
using System.Linq;
using CUCoreLib.Networking;
using CUCoreLib.Registries;
using CUCoreLib.Saving;
using Newtonsoft.Json.Linq;
using Together;
using UnityEngine;
using P = CasPrepared.LoadoutProtocol;

namespace CasPrepared
{
    /// <summary>
    /// Host-authoritative loadout logic. Runs only where Net.IsServer.
    /// Tracks each player (by SteamID, falling back to name) from the moment their body first appears,
    /// enforces time window + distance limit, validates purchases and spawns the supply crate.
    /// Layers: the first purchase can happen on any layer; with "every N layers" on, another one opens
    /// on every Nth layer (or the one a drill pod lands on, see LayerCount) below the campaign's start layer (own budget). A run that starts deeper
    /// (QoL Quickstart) gives every player a random crate instead of the first menu.
    /// </summary>
    internal static class LoadoutServer
    {
        private enum RecordState { Used, Expired }

        private enum Offer { None, First, Repeat }

        /// <summary>Last purchase (or lost chance) of a player, and the layer it belongs to.</summary>
        private sealed class Record
        {
            public RecordState State;
            public int Layer;
            public bool Quickstart;
        }

        private sealed class Pending
        {
            public ushort ClientId;
            public Vector2 Origin;
            public float StartTime;
            public ScavPlayer Player;
            /// <summary>When the player lost connection, -1 while connected. The timer stands still until they are back in the world.</summary>
            public float AwaySince = -1f;
            public bool Away => AwaySince >= 0f;
            public float Elapsed => (Away ? AwaySince : Time.realtimeSinceStartup) - StartTime;
            public int Layer;
            public bool Repeat;
            public bool Granted; // opened by casprep giveloadout
        }

        /// <summary>Subject numbers the players reported (status / buy), for the delivery line.</summary>
        private static readonly Dictionary<string, int> Specimens = new Dictionary<string, int>();
        /// <summary>Players granted a menu by casprep giveloadout whose window has not opened yet.</summary>
        private static readonly HashSet<string> GrantedKeys = new HashSet<string>();

        private static void RememberSpecimen(ScavPlayer plr, JToken payload)
        {
            int id = payload?.Value<int?>(P.KeySpecimen) ?? 0;
            if (plr != null && id > 0) Specimens[KeyOf(plr)] = id;
        }

        private static int SpecimenOf(string key) => Specimens.TryGetValue(key, out var id) ? id : 0;

        private static Delivery.Owner OwnerOf(ScavPlayer plr) =>
            new Delivery.Owner { Id = plr.playerId.id, Color = Delivery.PlayerColor(plr) };

        // Persisted per campaign (save file).
        private static readonly Dictionary<string, Record> Records = new Dictionary<string, Record>();
        // Session only: players whose menu window is currently open.
        private static readonly Dictionary<string, Pending> PendingByKey = new Dictionary<string, Pending>();

        // Campaign: layer it started on, and whether it was a deeper (Quickstart) start. Persisted too.
        private static bool _campaignKnown;
        private static int _startLayer;
        private static bool _quickstart;
        private static int _layer = -1;

        private static float _nextTick;

        public static void Init()
        {
            SaveRegistry.RegisterGlobalProvider("casprepared.players", new PlayersSaveProvider());

            // Sender-aware overload (internal in CUCoreLib, reachable through the publicizer):
            // the host must know who asks, never trust an id written by the client.
            MultiplayerBridge.RegisterServerHandler(P.StatusChannel,
                (uint sender, JToken payload) => HandleStatus(sender, payload));
            MultiplayerBridge.RegisterServerHandler(P.BuyChannel,
                (uint sender, JToken payload) => HandleBuy(sender, payload));
            SupplyCrateBehaviour.RegisterNetwork();
            MultiplayerBridge.RegisterServerHandler(P.GiveChannel,
                (uint sender, JToken payload) => HandleGive(sender, payload, fromHost: false));
        }

        /// <summary>Our menu is on and, when Starter Kits is installed, the host picked CasPrepared for items.</summary>
        public static bool Enabled => Interop.LoadoutInterop.CasPreparedGivesItems;

        /// <summary>Local entry point for the host's own player (no network round-trip).</summary>
        public static JToken HandleLocal(string channel, uint sender, JToken payload)
        {
            switch (channel)
            {
                case P.BuyChannel: return HandleBuy(sender, payload);
                case P.GiveChannel: return HandleGive(sender, payload, fromHost: true);
                default: return HandleStatus(sender, payload);
            }
        }

        public static bool WorldReady()
        {
            return WorldGeneration.world != null && WorldGeneration.world.worldExists;
        }

        private static int CurrentLayer => LayerCount.Total;

        public static void Tick()
        {
            // Records belong to the campaign (world/save), not to the server session - kept across sessions.
            if (!Net.IsRunning || !Net.IsServer || !WorldReady()) return;
            if (Time.unscaledTime < _nextTick) return;
            _nextTick = Time.unscaledTime + 0.5f;

            LayerCount.Observe(); // counts layers even while the menu is off
            if (!Enabled) return;
            EnsureCampaign();
            if (!WorldGeneration.world.generatingWorld && _layer != CurrentLayer)
            {
                // a new layer: windows of the previous one are gone, except for players who lost connection
                _layer = CurrentLayer;
                foreach (var key in PendingByKey.Where(p => !p.Value.Away).Select(p => p.Key).ToList()) Expire(key, key, "went to another layer");
            }
            TrackPlayers();
        }

        /// <summary>
        /// First look at a new campaign. Mods that start the run deeper (QoL Quickstart) set debugStartDepth
        /// in their own WorldGeneration.Awake postfix, so this waits until the world exists.
        /// A loaded save overrides these values from its own data.
        /// </summary>
        private static void EnsureCampaign()
        {
            LayerCount.Observe();
            if (_campaignKnown) return;
            _campaignKnown = true;
            _startLayer = CurrentLayer;
            _quickstart = !SaveSystem.loadedRun && WorldGeneration.world.debugStartDepth > 0;
            if (_quickstart) Plugin.Logger.LogInfo($"Run starts on layer {LayerCount.Number(_startLayer)}: Quickstart rules apply.");
        }

        private static void TrackPlayers()
        {
            var present = new HashSet<string>();
            foreach (var plr in ScavPlayer.AllPlayers.ToList())
            {
                if (plr == null) continue;
                var key = KeyOf(plr);
                present.Add(key);
                // Windows are opened by the player's own "ready" status request (see TryOpenWindow),
                // because during the loading screen the body sits at a temporary position.
                if (!PendingByKey.TryGetValue(key, out var pending)) continue;

                // a new connection (even if the old one was never seen dropping): wait for their "ready" request
                if (!ReferenceEquals(pending.Player, plr)) MarkAway(key, pending);
                pending.Player = plr;
                pending.ClientId = plr.playerId.id;
                if (pending.Away) continue;
                var reason = Evaluate(pending, plr, out _, out _);
                if (reason != null) Expire(key, plr.playerName, reason);
            }

            // Leaving pauses the window: a lost connection must not cost the loadout, and rejoining does not refill the timer.
            foreach (var pair in PendingByKey)
                if (!present.Contains(pair.Key)) MarkAway(pair.Key, pair.Value);
        }

        private static void MarkAway(string key, Pending pending)
        {
            if (pending.Away) return;
            pending.AwaySince = Time.realtimeSinceStartup;
            Plugin.Logger.LogInfo($"Loadout window paused for {key}: lost connection.");
        }

        /// <summary>A player who lost connection stands in the world again: the window goes on where it stopped.</summary>
        private static void Resume(string key, Pending pending, ScavPlayer plr)
        {
            if (pending.Away) pending.StartTime += Time.realtimeSinceStartup - pending.AwaySince;
            pending.AwaySince = -1f;
            pending.Player = plr;
            pending.ClientId = plr.playerId.id;
            // Together puts a returning player at their last spot or next to another player, possibly far from
            // the old spawn point or on another layer. They did not walk there, so the zone moves with them.
            Vector2 pos = plr.body.transform.position;
            if (pending.Layer != CurrentLayer || Vector2.Distance(pos, pending.Origin) > RunRules.Get(ModConfig.MaxDistance))
                pending.Origin = pos;
            pending.Layer = CurrentLayer;
            Plugin.Logger.LogInfo($"Loadout window resumed for {plr.playerName} ({key}) at {pos}, {pending.Elapsed:0}s used.");
        }

        // ---- layers ----

        /// <summary>First repeat layer after <paramref name="layer"/>, or -1 when repeats are off.</summary>
        private static int NextRepeatLayer(int layer) => LayerCount.NextRepeat(layer, _startLayer);

        private static Offer OfferFor(string key, int layer)
        {
            if (!Records.TryGetValue(key, out var record)) return Offer.First;
            return LayerCount.RepeatDue(record.Layer, _startLayer, layer) ? Offer.Repeat : Offer.None;
        }

        private static int BudgetOf(bool repeat) => repeat ? RunRules.RepeatBudget : RunRules.Get(ModConfig.Budget);

        /// <summary>Returns null when the window is still valid, otherwise a human-readable reason.</summary>
        private static string Evaluate(Pending pending, ScavPlayer plr, out float remaining, out float distance)
        {
            distance = 0f;
            if (RunRules.Get(ModConfig.WindowSeconds) <= 0)
            {
                remaining = -1f; // no time limit
            }
            else
            {
                remaining = RunRules.Get(ModConfig.WindowSeconds) - pending.Elapsed;
                if (remaining <= 0f) return "time ran out";
            }

            var body = plr.body;
            // body can briefly be null during layer transitions - don't punish that
            if (body == null) return null;
            if (!body.alive) return "died";

            distance = Vector2.Distance(body.transform.position, pending.Origin);
            if (distance > RunRules.Get(ModConfig.MaxDistance)) return "moved too far from spawn";
            return null;
        }

        private static void Expire(string key, string name, string reason)
        {
            int layer = PendingByKey.TryGetValue(key, out var pending) ? pending.Layer : CurrentLayer;
            PendingByKey.Remove(key);
            Records[key] = new Record { State = RecordState.Expired, Layer = layer };
            Plugin.Logger.LogInfo($"Loadout window closed for {name}: {reason}.");
        }

        private static string KeyOf(ScavPlayer plr)
        {
            return plr.SteamId != 0 ? "steam:" + plr.SteamId : "name:" + plr.playerName;
        }

        private static ScavPlayer FindPlayer(uint clientId)
        {
            ScavPlayer.ClientIdToPlayerDict.TryGetValue(new knetid((ushort)clientId), out var plr);
            return plr;
        }

        private static JObject BuildStatus(ScavPlayer plr)
        {
            var status = new JObject
            {
                [P.KeyBudget] = RunRules.Get(ModConfig.Budget),
                [P.KeyMultiplier] = RunRules.Get(ModConfig.PriceMultiplier),
                [P.KeyMaxDistance] = RunRules.Get(ModConfig.MaxDistance),
                [P.KeyProvider] = Interop.LoadoutInterop.LocalItemProvider,
                [P.KeySkPhysical] = RunRules.Get(ModConfig.AllowStarterKitsPhysical),
                [P.KeyLayer] = LayerCount.Number(CurrentLayer),
                [P.KeyState] = P.StateWaiting
            };
            if (RunRules.Active)
            {
                status[P.KeyMaxPerItem] = RunRules.MaxPerItem;
                status[P.KeyMaxTotalItems] = RunRules.MaxTotalItems;
            }
            if (!Enabled)
            {
                status[P.KeyState] = P.StateDisabled;
                return status;
            }
            if (plr == null) return status;

            var key = KeyOf(plr);
            if (PendingByKey.TryGetValue(key, out var pending))
            {
                if (pending.Away) return status; // still loading after a reconnect
                var reason = Evaluate(pending, plr, out var remaining, out var distance);
                if (reason != null)
                {
                    Expire(key, plr.playerName, reason);
                    status[P.KeyState] = P.StateExpired;
                    status[P.KeyReason] = reason;
                    AddNextLayer(status, CurrentLayer);
                    return status;
                }
                status[P.KeyState] = P.StateAvailable;
                status[P.KeyBudget] = BudgetOf(pending.Repeat);
                status[P.KeyRepeat] = pending.Repeat;
                status[P.KeyRemaining] = remaining;
                status[P.KeyDistance] = distance;
                return status;
            }

            if (Records.TryGetValue(key, out var record) && OfferFor(key, CurrentLayer) == Offer.None)
            {
                status[P.KeyState] = record.State == RecordState.Used ? P.StateUsed : P.StateExpired;
                if (record.Quickstart && record.Layer == CurrentLayer) status[P.KeyReason] = P.ReasonQuickstart;
                AddNextLayer(status, Math.Max(record.Layer, CurrentLayer));
            }
            return status;
        }

        private static void AddNextLayer(JObject status, int fromLayer)
        {
            var next = NextRepeatLayer(fromLayer);
            if (next >= 0) status[P.KeyNextLayer] = LayerCount.Number(next);
        }

        private static JToken HandleStatus(uint sender, JToken payload)
        {
            if (!Net.IsServer) return null;
            var plr = FindPlayer(sender);
            RememberSpecimen(plr, payload);
            if (payload?.Value<bool?>(P.KeyReady) == true) TryOpenWindow(plr);
            var status = BuildStatus(plr);
            var rules = RunRules.Items;
            status[P.KeyRulesHash] = rules.Hash;
            if (payload?.Value<string>(P.KeyRulesHash) != rules.Hash) status[P.KeyRules] = rules.ToJson();
            return status;
        }

        /// <summary>
        /// Opens the window when the player reports their loading screen is gone and their body settled.
        /// The spawn point is taken from the host's copy of the body at that moment.
        /// </summary>
        private static void TryOpenWindow(ScavPlayer plr)
        {
            if (!Enabled || plr == null || plr.body == null || !plr.body.alive) return;
            if (!WorldReady() || WorldGeneration.world.generatingWorld) return;
            EnsureCampaign();
            var key = KeyOf(plr);
            if (PendingByKey.TryGetValue(key, out var open))
            {
                if (open.Away || !ReferenceEquals(open.Player, plr)) Resume(key, open, plr);
                return;
            }
            int layer = CurrentLayer;
            var offer = OfferFor(key, layer);
            if (offer == Offer.None) return;

            if (offer == Offer.First && _quickstart && RunRules.Get(ModConfig.QuickstartCrate))
            {
                GiveQuickstart(plr, key, layer);
                return;
            }

            PendingByKey[key] = new Pending
            {
                ClientId = plr.playerId.id,
                Player = plr,
                Origin = plr.body.transform.position,
                StartTime = Time.realtimeSinceStartup,
                Layer = layer,
                Repeat = offer == Offer.Repeat,
                Granted = GrantedKeys.Remove(key)
            };
            Plugin.Logger.LogInfo($"Loadout window opened for {plr.playerName} ({key}) on layer {LayerCount.Number(layer)}" +
                                  (offer == Offer.Repeat ? " (repeat purchase)" : string.Empty) + $" at {plr.body.transform.position}.");
        }

        /// <summary>Deeper start: a random crate worth the budget instead of the first menu.</summary>
        private static void GiveQuickstart(ScavPlayer plr, string key, int layer)
        {
            var order = LoadoutOrder.Random(RunRules.Get(ModConfig.Budget), out var cost);
            bool random = RunRules.Get(ModConfig.QuickstartRandomCondition);
            var owner = OwnerOf(plr);
            if (order.Count > 0) Delivery.Send(plr.body, false, SpecimenOf(key), pos => LoadoutOrder.Spawn(pos, order, random, owner.Color), owner);
            Records[key] = new Record { State = RecordState.Used, Layer = layer, Quickstart = true };
            if (order.Count > 0) LoadoutReport.Add("quickstart", plr.IsLocal, RunRules.Get(ModConfig.Budget), cost, order);
            var msg = $"{plr.playerName} received a random Quickstart crate ({order.Sum(l => l.Count)} items, cost {cost}/{RunRules.Get(ModConfig.Budget)}).";
            Plugin.Logger.LogInfo(msg);
            ConsoleScript.instance?.LogToConsole(msg);
        }

        /// <summary>A new WorldGeneration means a new run or a loaded save: start a fresh campaign.
        /// For a loaded save the save provider restores the records right after.</summary>
        public static void OnNewWorld()
        {
            Records.Clear();
            PendingByKey.Clear();
            GrantedKeys.Clear();
            LayerCount.Reset();
            _campaignKnown = false;
            _startLayer = 0;
            _quickstart = false;
            _layer = -1;
        }

        private static JToken HandleBuy(uint sender, JToken payload)
        {
            if (!Net.IsServer) return null;
            var plr = FindPlayer(sender);
            RememberSpecimen(plr, payload);
            try
            {
                var error = TryBuy(plr, payload);
                return new JObject
                {
                    [P.KeyOk] = error == null,
                    [P.KeyError] = error,
                    [P.KeyDelivery] = Delivery.Enabled,
                    [P.KeyStatus] = BuildStatus(plr)
                };
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Loadout purchase failed: " + e);
                return new JObject
                {
                    [P.KeyOk] = false,
                    [P.KeyError] = "Host error while spawning the loadout.",
                    [P.KeyStatus] = BuildStatus(plr)
                };
            }
        }

        /// <summary>Validates and executes a purchase. Returns null on success or an error message.</summary>
        private static string TryBuy(ScavPlayer plr, JToken payload)
        {
            if (!Enabled) return "The host has turned the loadout menu off.";
            if (plr == null) return "Player not found on host.";
            var key = KeyOf(plr);
            if (!PendingByKey.TryGetValue(key, out var pending))
            {
                if (Records.TryGetValue(key, out var record))
                    return record.State == RecordState.Used ? "Loadout already taken." : "Loadout window has closed.";
                return "Loadout is not available yet.";
            }
            if (pending.Away) return "Loadout is not available yet.";

            var reason = Evaluate(pending, plr, out _, out _);
            if (reason != null)
            {
                Expire(key, plr.playerName, reason);
                return "Loadout window has closed: " + reason + ".";
            }
            if (plr.body == null || !plr.body.alive) return "Your character is not in the world.";

            if (!(payload?[P.KeyItems] is JObject items) || !items.HasValues) return "Nothing selected.";

            // The client's payload is untrusted: parse amounts here, the shared check does the rest.
            var selection = new List<KeyValuePair<string, int>>();
            foreach (var prop in items.Properties())
            {
                int count;
                try { count = prop.Value.Value<int>(); }
                catch { return "Bad amount for " + (LoadoutCatalog.TryGet(prop.Name, out var bad) ? bad.Name : prop.Name); }
                selection.Add(new KeyValuePair<string, int>(prop.Name, count));
            }
            int budget = BudgetOf(pending.Repeat);
            var error = LoadoutOrder.Build(selection, budget, out var order, out var cost, out var total);
            if (error != null) return error;

            bool random = RunRules.Get(ModConfig.RandomCondition);
            var owner = OwnerOf(plr);
            Delivery.Send(plr.body, pending.Repeat || pending.Granted, SpecimenOf(key), pos => LoadoutOrder.Spawn(pos, order, random, owner.Color), owner);

            PendingByKey.Remove(key);
            Records[key] = new Record { State = RecordState.Used, Layer = pending.Layer };
            LoadoutReport.Add(pending.Repeat ? "repeat" : "first", plr.IsLocal, budget, cost, order);
            var msg = $"{plr.playerName} received a loadout ({total} items, cost {cost}/{budget})" +
                      (pending.Repeat ? $", repeat purchase on layer {LayerCount.Number(pending.Layer)}." : ".");
            Plugin.Logger.LogInfo(msg);
            if (ConsoleScript.instance != null) ConsoleScript.instance.LogToConsole(msg);
            return null;
        }

        // ---- GiveLoadout (cheat) ----

        /// <summary>
        /// Grants a fresh loadout window. Gated like Together's cheat commands:
        /// sv_cheats must be on, and for clients AllowClientCheatCommands too.
        /// </summary>
        private static JToken HandleGive(uint sender, JToken payload, bool fromHost)
        {
            if (!Net.IsServer) return null;
            var requester = FindPlayer(sender);
            string error = null, message = null;
            try
            {
                error = TryGive(requester, payload?.Value<string>(P.KeyTarget), fromHost, out message);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("GiveLoadout failed: " + e);
                error = "Host error while granting the loadout.";
            }
            return new JObject
            {
                [P.KeyOk] = error == null,
                [P.KeyError] = error,
                [P.KeyMessage] = message,
                [P.KeyStatus] = BuildStatus(requester)
            };
        }

        public static string CheatBlockReason(bool fromHost)
        {
            if (!Multiplayer.rules.sv_cheats) return "Server rule 'sv_cheats' is disabled.";
            if (!fromHost && !Multiplayer.rules.AllowClientCheatCommands) return "Server rule 'AllowClientCheatCommands' is disabled.";
            return null;
        }

        private static string TryGive(ScavPlayer requester, string target, bool fromHost, out string message)
        {
            message = null;
            if (!Enabled) return "The loadout menu is turned off on the host.";
            var blocked = CheatBlockReason(fromHost);
            if (blocked != null) return blocked;

            ScavPlayer plr = requester;
            if (!string.IsNullOrWhiteSpace(target))
            {
                plr = ScavPlayer.AllPlayers.FirstOrDefault(p => p != null &&
                    (string.Equals(p.playerName, target, StringComparison.OrdinalIgnoreCase) || p.SteamId.ToString() == target));
                if (plr == null) return $"No player named '{target}'.";
            }
            if (plr == null) return "Player not found on host.";

            var key = KeyOf(plr);
            Records.Remove(key);
            PendingByKey.Remove(key);
            GrantedKeys.Add(key); // the delivery line treats it as a repeat request
            // A granted menu is always a normal one, never the Quickstart crate.
            bool quick = _quickstart;
            _quickstart = false;
            try
            {
                // Open right away at the current position; if the body is not in the world yet,
                // the player's next "ready" status check opens it after spawning.
                TryOpenWindow(plr);
            }
            finally
            {
                _quickstart = quick;
            }

            message = PendingByKey.ContainsKey(key)
                ? $"Loadout menu granted to {plr.playerName}."
                : $"Loadout menu granted to {plr.playerName}; it opens once they are in the world.";
            Plugin.Logger.LogInfo($"GiveLoadout: {message} (requested by {requester?.playerName ?? "?"})");
            return null;
        }

        // ---- console helpers ----

        public static IEnumerable<string> DescribePlayers()
        {
            if (LayerCount.RepeatOn)
            {
                var next = NextRepeatLayer(CurrentLayer);
                yield return $"Layer {LayerCount.Number(CurrentLayer)}; repeat purchases every {RunRules.Get(ModConfig.RepeatEveryLayers)} layer(s), " +
                             $"next on layer {LayerCount.Number(next)}, budget {RunRules.RepeatBudget}.";
            }
            foreach (var plr in ScavPlayer.AllPlayers.ToList())
            {
                if (plr == null) continue;
                var key = KeyOf(plr);
                string state;
                if (PendingByKey.TryGetValue(key, out var p))
                    state = (p.Away ? "lost connection, paused: " : string.Empty) + (p.Repeat ? "repeat purchase " : string.Empty) +
                            (RunRules.Get(ModConfig.WindowSeconds) <= 0 ? "available (no time limit)"
                                : $"available ({Mathf.Max(0f, RunRules.Get(ModConfig.WindowSeconds) - p.Elapsed):0}s left)");
                else if (Records.TryGetValue(key, out var rec))
                    state = (rec.Quickstart ? "quickstart crate" : rec.State.ToString().ToLowerInvariant()) + $" on layer {LayerCount.Number(rec.Layer)}";
                else state = "waiting for spawn";
                yield return $"{plr.playerName} [{key}] - {state}";
            }
        }

        /// <summary>Resets the record for players matching name / steam id / "all". Returns how many were reset.</summary>
        public static int Reset(string target)
        {
            if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase))
            {
                var n = Records.Count + PendingByKey.Count;
                Records.Clear();
                PendingByKey.Clear();
                return n;
            }

            var keys = new HashSet<string>();
            foreach (var plr in ScavPlayer.AllPlayers.ToList())
            {
                if (plr == null) continue;
                if (string.Equals(plr.playerName, target, StringComparison.OrdinalIgnoreCase) ||
                    plr.SteamId.ToString() == target)
                    keys.Add(KeyOf(plr));
            }
            keys.Add("steam:" + target);
            keys.Add("name:" + target);

            int count = 0;
            foreach (var key in keys)
            {
                if (Records.Remove(key)) count++;
                if (PendingByKey.Remove(key)) count++;
            }
            return count;
        }

        // ---- persistence (stored once in the shared multiplayer save) ----

        private sealed class PlayersSaveProvider : ICustomSaveProvider
        {
            // 1: { players: { key: "used" | "expired" } }
            // 2: { startLayer, quickstart, layersTotal, layerDepth (since 1.4), players: { key: { state, layer, quick } } }
            public int GetVersion() => 2;

            public JToken Capture()
            {
                if (Net.IsRunning && !Net.IsServer) return null;
                var players = new JObject();
                foreach (var pair in Records)
                    players[pair.Key] = new JObject
                    {
                        ["state"] = pair.Value.State == RecordState.Used ? P.StateUsed : P.StateExpired,
                        ["layer"] = pair.Value.Layer,
                        ["quick"] = pair.Value.Quickstart
                    };
                // A window still open at save time counts as spent: reloading must not grant a fresh one.
                // Players who lost connection keep their chance.
                foreach (var pair in PendingByKey)
                    if (!pair.Value.Away)
                        players[pair.Key] = new JObject { ["state"] = P.StateExpired, ["layer"] = pair.Value.Layer };
                var data = new JObject
                {
                    ["startLayer"] = _startLayer,
                    ["quickstart"] = _quickstart,
                    ["players"] = players
                };
                LayerCount.Save(data);
                return data;
            }

            public void Restore(JToken payload, int version, SaveRestoreContext context)
            {
                if (Net.IsRunning && !Net.IsServer) return;
                if (!(payload is JObject root)) return;
                // Merge, never clear: Together also force-loads per-player checkpoint saves mid-run,
                // which must not wipe the campaign records. Clearing happens in OnNewWorld().
                _campaignKnown = true;
                _startLayer = root.Value<int?>("startLayer") ?? 0; // 1.1 saves: campaigns started on the first layer
                _quickstart = root.Value<bool?>("quickstart") ?? false;
                LayerCount.Load(root);
                if (!(root["players"] is JObject players)) return;
                foreach (var prop in players.Properties())
                {
                    var record = ReadRecord(prop.Value);
                    if (record == null) continue;
                    // open in this session (a save read mid-run, e.g. for a rejoining player): the live window is newer
                    if (PendingByKey.ContainsKey(prop.Name)) continue;
                    if (!Records.TryGetValue(prop.Name, out var existing) || existing.Layer < record.Layer ||
                        (existing.Layer == record.Layer && existing.State != RecordState.Used))
                        Records[prop.Name] = record;
                }
                Plugin.Logger.LogInfo($"Restored loadout records for {Records.Count} player(s), campaign start layer {_startLayer + 1}.");
            }

            private static Record ReadRecord(JToken token)
            {
                if (token.Type == JTokenType.String) // version 1
                    return new Record { State = token.Value<string>() == P.StateUsed ? RecordState.Used : RecordState.Expired, Layer = _startLayer };
                if (!(token is JObject obj)) return null;
                return new Record
                {
                    State = obj.Value<string>("state") == P.StateUsed ? RecordState.Used : RecordState.Expired,
                    Layer = obj.Value<int?>("layer") ?? _startLayer,
                    Quickstart = obj.Value<bool?>("quick") ?? false
                };
            }
        }
    }
}
