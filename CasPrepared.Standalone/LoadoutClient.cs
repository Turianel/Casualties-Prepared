using System.Collections.Generic;
using CUCoreLib.Networking;
using CUCoreLib.Registries;
using CUCoreLib.Saving;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// Single-player loadout logic: the local game is its own "host".
    /// One loadout per run (saved with the run). The menu opens once the player has spawned
    /// and stays available until they move MaxDistance away from the spawn point or die (no time limit).
    /// With "every N layers" on, another purchase (own budget) opens on every Nth layer below the start layer.
    /// A run that starts deeper (QoL Quickstart) gives a random crate instead of the first menu.
    /// Exposes the same members the shared UI and commands use from the multiplayer client.
    /// </summary>
    internal static class LoadoutClient
    {
        private enum RunState { None, Used, Expired }

        private const float SettleSeconds = 3f;
        private const float TeleportJump = 5f; // per-frame move bigger than this = teleport, not walking
        private const string StateUsed = "used";
        private const string StateExpired = "expired";

        // Persisted with the run: last purchase (or lost chance) and its layer; the run's start layer.
        private static RunState _record;
        private static int _recordLayer;
        private static bool _recordQuickstart;
        private static bool _runKnown;
        private static int _startLayer;
        private static bool _quickstart;

        // The menu is currently available.
        private static bool _pending;
        private static bool _pendingRepeat;
        private static int _pendingLayer;
        private static Vector2 _origin;
        private static int _layer = -1;

        private static float _settledSince = -1f;
        private static Vector2? _lastBodyPos;
        private static bool _mpNoticeShown;

        // ---- members used by the shared UI ----
        public static bool IsAvailable => _pending;
        public static bool BuyInFlight => false;
        public static bool IsRepeat => _pending && _pendingRepeat;
        public static int Budget => IsRepeat ? RunRules.RepeatBudget : RunRules.Get(ModConfig.Budget);
        public static float Multiplier => RunRules.Get(ModConfig.PriceMultiplier);
        public static float MaxDistance => RunRules.Get(ModConfig.MaxDistance);
        public static float Distance { get; private set; }

        public static void Init()
        {
            SaveRegistry.RegisterGlobalProvider("casprepared.solo", new RunSaveProvider());
        }

        private static bool WorldReady()
        {
            var world = WorldGeneration.world;
            return world != null && world.worldExists;
        }

        /// <summary>Tutorial runs are left alone.</summary>
        private static bool IsTutorial =>
            WorldGeneration.world != null && WorldGeneration.world.biomeOverride == WorldGeneration.OverrideSceneType.Tutorial;

        private static string Tiles => RunRules.Get(ModConfig.MaxDistance).ToString("0", System.Globalization.CultureInfo.InvariantCulture);

        private static int CurrentLayer => LayerCount.Total;

        public static void Tick()
        {
            if (!WorldReady() || IsTutorial) return;

            // Together installed and a multiplayer session running: that is the multiplayer build's job.
            if (MultiplayerBridge.IsRunning)
            {
                if (_pending) LoadoutUI.Close();
                if (!_mpNoticeShown)
                {
                    _mpNoticeShown = true;
                    Plugin.Logger.LogInfo("Multiplayer session detected: the standalone build stays idle. Use the multiplayer build of CasPrepared.");
                }
                return;
            }
            LayerCount.Observe(); // counts layers even while the menu is off
            // off, or Starter Kits gives the items this run
            if (!Interop.LoadoutInterop.CasPreparedGivesItems) return;

            EnsureRun();
            if (!WorldGeneration.world.generatingWorld && _layer != CurrentLayer)
            {
                _layer = CurrentLayer;
                if (_pending) Expire("went to another layer");
            }

            var body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (body == null)
            {
                _settledSince = -1f;
                return;
            }

            var now = Time.realtimeSinceStartup;
            UpdateSettled(body, now);

            if (_pending)
            {
                var reason = Evaluate(body);
                if (reason != null) Expire(reason);
            }
            else if (IsSettled(now))
            {
                TryOpen(body);
            }

            if (MenuKey.Consume()) ToggleMenu();
        }

        /// <summary>First look at a new run (Quickstart sets debugStartDepth in WorldGeneration.Awake).</summary>
        private static void EnsureRun()
        {
            if (_runKnown) return;
            _runKnown = true;
            _startLayer = CurrentLayer;
            _quickstart = !SaveSystem.loadedRun && WorldGeneration.world.debugStartDepth > 0;
            if (_quickstart) Plugin.Logger.LogInfo($"Run starts on layer {LayerCount.Number(_startLayer)}: Quickstart rules apply.");
        }

        // ---- layers ----

        /// <summary>First repeat layer after <paramref name="layer"/>, or -1 when repeats are off.</summary>
        private static int NextRepeatLayer(int layer) => LayerCount.NextRepeat(layer, _startLayer);

        private static void TryOpen(Body body)
        {
            if (!body.alive || WorldGeneration.world.generatingWorld) return;
            int layer = CurrentLayer;
            bool first = _record == RunState.None;
            bool repeat = !first && LayerCount.RepeatDue(_recordLayer, _startLayer, layer);
            if (!first && !repeat) return;

            if (first && _quickstart && RunRules.Get(ModConfig.QuickstartCrate))
            {
                GiveQuickstart(body, layer);
                return;
            }

            _pending = true;
            _pendingRepeat = repeat;
            _pendingLayer = layer;
            _origin = body.transform.position;
            Distance = 0f;
            Plugin.Logger.LogInfo($"Loadout window opened on layer {LayerCount.Number(layer)}" + (repeat ? " (repeat purchase)" : string.Empty) + $" at {_origin}.");
            if (repeat)
            {
                Alert(Text.F(Text.RepeatAvailableSolo, LayerCount.Number(layer), ModConfig.MenuKey.Value, Budget, Tiles));
            }
            else
            {
                LoadoutUI.Open();
                Alert(Text.F(Text.MenuAvailableSolo, ModConfig.MenuKey.Value, Tiles));
            }
        }

        private static void GiveQuickstart(Body body, int layer)
        {
            var order = LoadoutOrder.Random(RunRules.Get(ModConfig.Budget), out var cost);
            try
            {
                bool random = RunRules.Get(ModConfig.QuickstartRandomCondition);
                if (order.Count > 0) Delivery.Send(body, false, WoundView.specimenId, pos => LoadoutOrder.Spawn(pos, order, random));
            }
            catch (System.Exception e)
            {
                Plugin.Logger.LogError("Quickstart crate failed: " + e);
            }
            SetRecord(RunState.Used, layer, quickstart: true);
            if (order.Count > 0) LoadoutReport.Add("quickstart", true, RunRules.Get(ModConfig.Budget), cost, order);
            Plugin.Logger.LogInfo($"Quickstart crate: {order.Count} item type(s), cost {cost}/{RunRules.Get(ModConfig.Budget)}.");
            Alert(Text.QuickstartCrate);
        }

        private static void SetRecord(RunState state, int layer, bool quickstart = false)
        {
            _record = state;
            _recordLayer = layer;
            _recordQuickstart = quickstart;
        }

        /// <summary>Returns null while the window is valid, otherwise the reason it closes.</summary>
        private static string Evaluate(Body body)
        {
            if (!body.alive) return "died";
            Distance = Vector2.Distance(body.transform.position, _origin);
            if (Distance > RunRules.Get(ModConfig.MaxDistance)) return "moved too far from spawn";
            return null;
        }

        private static void Expire(string reason)
        {
            _pending = false;
            SetRecord(RunState.Expired, _pendingLayer);
            LoadoutUI.Close();
            Plugin.Logger.LogInfo("Loadout window closed: " + reason + ".");
            Alert(Text.F(Text.WindowClosedReason, Text.Reason(reason)) + NextLayerNote());
        }

        private static string NextLayerNote()
        {
            var next = NextRepeatLayer(System.Math.Max(_recordLayer, CurrentLayer));
            return next >= 0 ? " " + Text.F(Text.NextPurchase, LayerCount.Number(next)) : string.Empty;
        }

        public static void ToggleMenu()
        {
            if (LoadoutUI.IsOpen)
            {
                LoadoutUI.Close();
                return;
            }
            if (_pending)
            {
                LoadoutUI.Open();
                return;
            }
            if (RuleEditor.CanEdit)
            {
                LoadoutUI.OpenEditor();
                return;
            }
            Alert(!RunRules.Get(ModConfig.Enabled) ? Text.MenuTurnedOff
                : !Interop.LoadoutInterop.CasPreparedGivesItems ? Text.StarterKitsThisRun
                : MultiplayerBridge.IsRunning ? Text.StandaloneInMultiplayer
                : _record == RunState.Used ? (LayerCount.RepeatOn ? Text.AlreadyTaken : Text.AlreadyTakenRun) + NextLayerNote()
                : _record == RunState.Expired ? Text.WindowHasClosed + NextLayerNote()
                : Text.NotAvailableYet);
        }

        public static void Buy(Dictionary<string, int> selection)
        {
            var body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (!_pending)
            {
                LoadoutUI.SetMessage(Text.NotAvailable);
                return;
            }
            if (body == null || !body.alive)
            {
                LoadoutUI.SetMessage(Text.NotInWorld);
                return;
            }
            var reason = Evaluate(body);
            if (reason != null)
            {
                Expire(reason);
                return;
            }

            int budget = Budget;
            var error = LoadoutOrder.Build(selection, budget, out var order, out var cost, out var total);
            if (error != null)
            {
                LoadoutUI.SetMessage(error);
                return;
            }

            try
            {
                bool random = RunRules.Get(ModConfig.RandomCondition);
                Delivery.Send(body, _pendingRepeat, WoundView.specimenId, pos => LoadoutOrder.Spawn(pos, order, random));
            }
            catch (System.Exception e)
            {
                Plugin.Logger.LogError("Loadout spawn failed: " + e);
                LoadoutUI.SetMessage(Text.SpawnError);
                return;
            }

            _pending = false;
            SetRecord(RunState.Used, _pendingLayer);
            LoadoutReport.Add(_pendingRepeat ? "repeat" : "first", true, budget, cost, order);
            Plugin.Logger.LogInfo($"Loadout received ({total} items, cost {cost}/{budget}) on layer {LayerCount.Number(_pendingLayer)}.");
            LoadoutUI.Close();
            LoadoutUI.ClearSelection();
            if (!Delivery.Enabled) Alert(Text.Delivered); // otherwise the Corporation's line says it
        }

        public static string DescribeState()
        {
            if (!WorldReady()) return "not in a run";
            if (IsTutorial) return "tutorial (mod inactive)";
            if (!RunRules.Get(ModConfig.Enabled)) return "loadout menu is off";
            if (!Interop.LoadoutInterop.CasPreparedGivesItems) return "Starter Kits gives the items";
            var layer = $"layer {LayerCount.Number(CurrentLayer)}";
            if (_pending)
                return (_pendingRepeat ? "repeat purchase " : string.Empty) +
                       $"available ({Distance:0.0}/{RunRules.Get(ModConfig.MaxDistance):0} tiles from spawn), {layer}";
            switch (_record)
            {
                case RunState.Used: return (_recordQuickstart ? "quickstart crate given" : "loadout taken") + $" on layer {LayerCount.Number(_recordLayer)}." + NextLayerNote();
                case RunState.Expired: return $"window closed on layer {LayerCount.Number(_recordLayer)}." + NextLayerNote();
                default: return "waiting for spawn, " + layer;
            }
        }

        // ---- spawn detection (same rules as the multiplayer client) ----

        private static bool LocalLoadingDone()
        {
            var world = WorldGeneration.world;
            if (world == null || !world.worldExists || world.generatingWorld) return false;
            if (world.loadingObject != null && world.loadingObject.activeSelf) return false;
            return true;
        }

        private static void UpdateSettled(Body body, float now)
        {
            Vector2 pos = body.transform.position;
            bool jumped = _lastBodyPos.HasValue && Vector2.Distance(pos, _lastBodyPos.Value) > TeleportJump;
            _lastBodyPos = pos;

            if (!LocalLoadingDone() || !body.alive || jumped) _settledSince = -1f;
            else if (_settledSince < 0f) _settledSince = now;
        }

        private static bool IsSettled(float now) => _settledSince >= 0f && now - _settledSince >= SettleSeconds;

        private static void Alert(string text)
        {
            if (PlayerCamera.main != null) PlayerCamera.main.DoAlert(text);
            if (ConsoleScript.instance != null) ConsoleScript.instance.LogToConsole("[CasPrepared] " + text);
        }

        /// <summary>New run or loaded save (WorldGeneration.Awake). A loaded save restores its record right after.</summary>
        public static void ResetLocal()
        {
            SetRecord(RunState.None, 0);
            LayerCount.Reset();
            _runKnown = false;
            _startLayer = 0;
            _quickstart = false;
            _pending = false;
            _pendingRepeat = false;
            _layer = -1;
            Distance = 0f;
            _settledSince = -1f;
            _lastBodyPos = null;
            _mpNoticeShown = false;
            LoadoutUI.Close();
            LoadoutUI.ClearSelection();
        }

        // ---- persistence ----

        private sealed class RunSaveProvider : ICustomSaveProvider
        {
            // 1: { state }
            // 2: { state, layer, quick, startLayer, quickstart, layersTotal, layerDepth (since 1.4) }
            public int GetVersion() => 2;

            public JToken Capture()
            {
                // A window still open at save time counts as spent: reloading must not grant a fresh one.
                var state = _pending ? StateExpired
                    : _record == RunState.Used ? StateUsed
                    : _record == RunState.Expired ? StateExpired
                    : null;
                var data = new JObject { ["startLayer"] = _startLayer, ["quickstart"] = _quickstart };
                LayerCount.Save(data);
                if (state != null)
                {
                    data["state"] = state;
                    data["layer"] = _pending ? _pendingLayer : _recordLayer;
                    data["quick"] = _recordQuickstart && !_pending;
                }
                return data;
            }

            public void Restore(JToken payload, int version, SaveRestoreContext context)
            {
                if (!(payload is JObject data)) return;
                _runKnown = true;
                _startLayer = data.Value<int?>("startLayer") ?? 0; // 1.1 saves: runs started on the first layer
                _quickstart = data.Value<bool?>("quickstart") ?? false;
                LayerCount.Load(data);
                var state = data.Value<string>("state");
                var layer = data.Value<int?>("layer") ?? _startLayer;
                if (state == StateUsed) SetRecord(RunState.Used, layer, data.Value<bool?>("quick") ?? false);
                else if (state == StateExpired) SetRecord(RunState.Expired, layer);
                else return;
                _pending = false;
                LoadoutUI.Close();
                Plugin.Logger.LogInfo($"Restored loadout state for this run: {state} on layer {layer + 1}.");
            }
        }
    }
}
