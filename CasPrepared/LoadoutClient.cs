using System;
using System.Collections.Generic;
using System.Linq;
using CUCoreLib.Networking;
using Newtonsoft.Json.Linq;
using Together;
using UnityEngine;
using P = CasPrepared.LoadoutProtocol;

namespace CasPrepared
{
    /// <summary>
    /// Local player side (clients and the host's own player). Polls the host for status,
    /// opens the menu automatically when the window opens, sends purchase requests.
    /// </summary>
    internal static class LoadoutClient
    {
        private const float PollInterval = 2f;
        private const float IdlePollInterval = 10f; // after use / while disabled: still notice GiveLoadout or re-enable
        private const float RequestTimeout = 10f;
        private const int MissedRepliesForNoMod = 3; // unanswered status requests before we assume the host lacks the mod
        private const float NoModPollInterval = 60f;  // keep checking slowly in case the host restarts with the mod
        private const float SettleSeconds = 3f;
        private const float TeleportJump = 5f; // per-frame move bigger than this = teleport, not walking

        private static float _settledSince = -1f;
        private static Vector2? _lastBodyPos;

        public static JObject Status { get; private set; }

        /// <summary>Item rules received from the host (empty until the host sends them).</summary>
        public static readonly ItemRules RemoteRules = new ItemRules();
        private static string _remoteRulesHash = string.Empty;

        /// <summary>Clients price and filter the list with the host's rules; host and offline use the local file.</summary>
        public static ItemRules ActiveRules => Net.IsRunning && !Net.IsServer ? RemoteRules : RunRules.Items;
        public static float StatusReceivedAt { get; private set; }
        public static bool BuyInFlight { get; private set; }

        private static bool _statusInFlight;
        private static float _statusSentAt;
        private static float _buySentAt;
        private static float _nextPoll;
        private static bool _wasRunning;
        private static int _missedReplies;
        /// <summary>The host never answered: it most likely does not have CasPrepared.</summary>
        public static bool HostLacksMod { get; private set; }

        public static string State => Status?.Value<string>(P.KeyState) ?? P.StateWaiting;
        public static bool IsAvailable => State == P.StateAvailable;
        public static bool IsFinished => State == P.StateUsed || State == P.StateExpired;
        public static bool HasStatus => Status != null;
        /// <summary>Known to be off on the host (null status = unknown yet).</summary>
        public static bool IsDisabled => State == P.StateDisabled;

        /// <summary>Host's item provider for Interop.LoadoutInterop (clients only).</summary>
        public static string HostItemProvider =>
            HasStatus ? (Status.Value<string>(P.KeyProvider) ?? (IsDisabled ? Interop.LoadoutInterop.ProviderNone : Interop.LoadoutInterop.ProviderCasPrepared))
            : HostLacksMod ? Interop.LoadoutInterop.ProviderNone : Interop.LoadoutInterop.ProviderPending;

        public static bool HostAllowsStarterKitsPhysical =>
            HasStatus ? Status.Value<bool?>(P.KeySkPhysical) ?? true : !HostLacksMod ? false : true;

        private static string DisabledMessage =>
            HostItemProvider == Interop.LoadoutInterop.ProviderStarterKits
                ? Text.HostStarterKits
                : Text.HostTurnedOff;
        public static int Budget => Status?.Value<int?>(P.KeyBudget) ?? 0;
        /// <summary>The open window is a repeat purchase (every N layers).</summary>
        public static bool IsRepeat => Status?.Value<bool?>(P.KeyRepeat) ?? false;
        /// <summary>1-based layer of the next repeat purchase, 0 when there is none.</summary>
        public static int NextLayer => Status?.Value<int?>(P.KeyNextLayer) ?? 0;
        private static bool _quickstartAlerted;
        public static float Multiplier => Status?.Value<float?>(P.KeyMultiplier) ?? 1f;
        public static int HostMaxPerItem => Status?.Value<int?>(P.KeyMaxPerItem) ?? LoadoutCatalog.DefaultMaxPerItem;
        public static int HostMaxTotalItems => Status?.Value<int?>(P.KeyMaxTotalItems) ?? LoadoutCatalog.DefaultMaxTotalItems;
        public static float MaxDistance => Status?.Value<float?>(P.KeyMaxDistance) ?? 0f;
        public static float Distance => Status?.Value<float?>(P.KeyDistance) ?? 0f;

        /// <summary>False when the host set the window timer to 0 (off).</summary>
        public static bool HasTimeLimit => (Status?.Value<float?>(P.KeyRemaining) ?? 0f) >= 0f;

        public static float RemainingSeconds
        {
            get
            {
                var remaining = Status?.Value<float?>(P.KeyRemaining) ?? 0f;
                return Mathf.Max(0f, remaining - (Time.realtimeSinceStartup - StatusReceivedAt));
            }
        }

        private static bool _wasClient;
        /// <summary>Selection of a client who lost connection before buying; comes back with the menu.</summary>
        private static Dictionary<string, int> _lostSelection;

        public static void Tick()
        {
            if (!Net.IsRunning)
            {
                if (_wasRunning)
                {
                    if (_wasClient && IsAvailable && LoadoutUI.HasSelection) _lostSelection = LoadoutUI.SelectionSnapshot();
                    ResetLocal();
                }
                _wasRunning = false;
                return;
            }
            _wasRunning = true;
            _wasClient = !Net.IsServer;
            RestoreSelection();

            if (!LoadoutServer.WorldReady()) return;

            var local = ScavPlayer.LocalPlayer;
            if (local == null || local.body == null) // dedicated server or not spawned yet
            {
                _settledSince = -1f;
                return;
            }

            var now = Time.realtimeSinceStartup;
            UpdateSettled(local.body, now);
            if (_statusInFlight && now - _statusSentAt > RequestTimeout) OnStatusTimeout(now);
            if (BuyInFlight && now - _buySentAt > RequestTimeout)
            {
                BuyInFlight = false;
                LoadoutUI.SetMessage(Text.HostNoAnswer);
            }

            // Don't talk to the host until the loading screen is gone and the body stopped teleporting:
            // during loading the body sits at a temporary spot (map centre) before being moved to the pod.
            if (IsSettled(now) && !_statusInFlight && now >= _nextPoll)
            {
                _nextPoll = now + (IsFinished || IsDisabled ? IdlePollInterval : PollInterval);
                RequestStatus();
            }

            if (MenuKey.Consume()) ToggleMenu();
        }

        private static void RestoreSelection()
        {
            if (_lostSelection == null || !HasStatus) return;
            if (Net.IsServer || IsFinished || IsDisabled || LoadoutUI.HasSelection) _lostSelection = null;
            else if (IsAvailable && LoadoutCatalog.IsLoaded)
            {
                LoadoutUI.LoadSelection(_lostSelection);
                _lostSelection = null;
            }
        }

        public static void ToggleMenu()
        {
            if (LoadoutUI.IsOpen)
            {
                LoadoutUI.Close();
                return;
            }
            if (IsAvailable)
            {
                LoadoutUI.Open();
                return;
            }
            if (RuleEditor.CanEdit)
            {
                LoadoutUI.OpenEditor();
                return;
            }
            var next = NextLayer > 0 ? " " + Text.F(Text.NextPurchase, NextLayer) : string.Empty;
            Alert(HostLacksMod && !HasStatus ? Text.F(Text.HostNoMod, Plugin.ModVersion)
                : IsDisabled ? DisabledMessage
                : State == P.StateUsed ? (NextLayer > 0 ? Text.AlreadyTaken : Text.AlreadyTakenCampaign) + next
                : State == P.StateExpired ? Text.WindowHasClosed + next
                : Text.NotAvailableYet);
        }

        public static void RequestStatus()
        {
            _statusInFlight = true;
            _statusSentAt = Time.realtimeSinceStartup;
            var payload = new JObject { [P.KeyReady] = true, [P.KeyRulesHash] = Net.IsServer ? RunRules.Items.Hash : _remoteRulesHash,
                [P.KeySpecimen] = WoundView.specimenId };
            if (!Send(P.StatusChannel, payload, OnStatus)) _statusInFlight = false;
        }

        private static bool LocalLoadingDone()
        {
            var world = WorldGeneration.world;
            if (world == null || !world.worldExists || world.generatingWorld) return false;
            if (world.loadingObject != null && world.loadingObject.activeSelf) return false;
            return true;
        }

        /// <summary>Tracks how long the local body has stayed put (no teleport jumps) after loading finished.</summary>
        private static void UpdateSettled(Body body, float now)
        {
            Vector2 pos = body.transform.position;
            bool jumped = _lastBodyPos.HasValue && Vector2.Distance(pos, _lastBodyPos.Value) > TeleportJump;
            _lastBodyPos = pos;

            if (!LocalLoadingDone() || !body.alive || jumped) _settledSince = -1f;
            else if (_settledSince < 0f)
            {
                _settledSince = now;
                // new spawn (first one or a new layer): ask right after settling, not on the idle timer
                _nextPoll = 0f;
            }
        }

        private static bool IsSettled(float now) => _settledSince >= 0f && now - _settledSince >= SettleSeconds;

        public static void Buy(Dictionary<string, int> selection)
        {
            if (BuyInFlight) return;
            var items = new JObject();
            foreach (var pair in selection)
                if (pair.Value > 0) items[pair.Key] = pair.Value;

            BuyInFlight = true;
            _buySentAt = Time.realtimeSinceStartup;
            if (!Send(P.BuyChannel, new JObject { [P.KeyItems] = items, [P.KeySpecimen] = WoundView.specimenId }, OnBuy))
            {
                BuyInFlight = false;
                LoadoutUI.SetMessage(Text.HostUnreachable);
            }
        }

        /// <summary>Host's own player is handled locally; clients go through Cas:Together via CUCoreLib.</summary>
        private static bool Send(string channel, JObject payload, Action<JToken> onResponse)
        {
            if (Net.IsServer)
            {
                var local = ScavPlayer.LocalPlayer;
                if (local == null) return false;
                onResponse(LoadoutServer.HandleLocal(channel, local.playerId.id, payload));
                return true;
            }
            return MultiplayerApi.RequestServer(channel, payload, onResponse);
        }

        private static void OnStatusTimeout(float now)
        {
            _statusInFlight = false;
            if (HasStatus) return; // the host answered before: just a lost packet
            _missedReplies++;
            if (_missedReplies >= MissedRepliesForNoMod && !HostLacksMod)
            {
                HostLacksMod = true;
                Alert(Text.F(Text.HostNoModLong, Plugin.ModVersion));
            }
            if (HostLacksMod) _nextPoll = now + NoModPollInterval;
        }

        private static void OnStatus(JToken response)
        {
            _statusInFlight = false;
            _missedReplies = 0;
            HostLacksMod = false;
            if (response is JObject status) ApplyStatus(status);
        }

        private static void OnBuy(JToken response)
        {
            BuyInFlight = false;
            if (!(response is JObject result)) return;
            if (result[P.KeyStatus] is JObject status) ApplyStatus(status);

            if (result.Value<bool?>(P.KeyOk) == true)
            {
                LoadoutUI.Close();
                LoadoutUI.ClearSelection();
                // with the teleport delivery the Corporation's line says it; older hosts don't send the flag
                if (result.Value<bool?>(P.KeyDelivery) != true) Alert(Text.Delivered);
            }
            else
            {
                LoadoutUI.SetMessage(result.Value<string>(P.KeyError) ?? Text.PurchaseFailed);
            }
        }

        private static void ApplyStatus(JObject status)
        {
            if (!Net.IsServer && status[P.KeyRules] is JObject rules)
            {
                var hash = status.Value<string>(P.KeyRulesHash) ?? string.Empty;
                RemoteRules.ReplaceWith(rules, hash);
                _remoteRulesHash = hash;
                Plugin.Logger.LogInfo($"Item rules from the host: {RemoteRules.Prices.Count} custom prices, {(RemoteRules.HideAll ? "everything hidden except " + RemoteRules.Shown.Count() : RemoteRules.BannedCount.ToString())} hidden, {RemoteRules.AddedCount} added.");
            }

            var wasAvailable = IsAvailable;
            Status = status;
            StatusReceivedAt = Time.realtimeSinceStartup;

            if (IsAvailable && !wasAvailable)
            {
                if (IsRepeat)
                {
                    // repeat purchase: only a notice, the player opens the menu when they want
                    var layer = status.Value<int?>(P.KeyLayer) ?? 0;
                    Alert(Text.F(Text.RepeatAvailable, layer, ModConfig.MenuKey.Value, Budget));
                }
                else
                {
                    // first window after spawn, or a new one granted by GiveLoadout
                    LoadoutUI.Open();
                    Alert(Text.F(Text.MenuAvailable, ModConfig.MenuKey.Value));
                }
            }
            else if (State == P.StateUsed && status.Value<string>(P.KeyReason) == P.ReasonQuickstart && !_quickstartAlerted)
            {
                _quickstartAlerted = true;
                Alert(Text.QuickstartCrate);
            }
            else if (wasAvailable && !IsAvailable && !BuyInFlight)
            {
                LoadoutUI.Close();
                var reason = status.Value<string>(P.KeyReason);
                if (State == P.StateExpired)
                    Alert(string.IsNullOrEmpty(reason) ? Text.WindowClosed : Text.F(Text.WindowClosedReason, Text.Reason(reason)));
                else if (IsDisabled)
                    Alert(DisabledMessage);
            }
        }

        /// <summary>GiveLoadout: ask the host for a fresh window (for us, or for the named player).</summary>
        public static void Give(string target)
        {
            var payload = new JObject();
            if (!string.IsNullOrWhiteSpace(target)) payload[P.KeyTarget] = target.Trim();
            if (!Send(P.GiveChannel, payload, OnGive)) Log("Could not reach the host.");
        }

        private static void OnGive(JToken response)
        {
            if (!(response is JObject result)) return;
            if (result.Value<bool?>(P.KeyOk) == true)
            {
                Log(result.Value<string>(P.KeyMessage) ?? "Loadout menu granted.");
                // allow the next poll right away so the menu opens without waiting
                _nextPoll = 0f;
            }
            else
            {
                Log("GiveLoadout failed: " + (result.Value<string>(P.KeyError) ?? "unknown error"));
            }
            if (result[P.KeyStatus] is JObject status) ApplyStatus(status);
        }

        private static void Log(string text)
        {
            if (ConsoleScript.instance != null) ConsoleScript.instance.LogToConsole("[CasPrepared] " + text);
        }

        private static void Alert(string text)
        {
            if (PlayerCamera.main != null) PlayerCamera.main.DoAlert(text);
            if (ConsoleScript.instance != null) ConsoleScript.instance.LogToConsole("[CasPrepared] " + text);
        }

        public static void ResetLocal()
        {
            Status = null;
            RemoteRules.ReplaceWith(null);
            _remoteRulesHash = string.Empty;
            _missedReplies = 0;
            HostLacksMod = false;
            _quickstartAlerted = false;
            _settledSince = -1f;
            _lastBodyPos = null;
            _statusInFlight = false;
            BuyInFlight = false;
            _nextPoll = 0f;
            LoadoutUI.Close();
            LoadoutUI.ClearSelection();
        }
    }
}
