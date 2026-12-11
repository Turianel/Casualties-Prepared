using CUCoreLib.Data;
using CUCoreLib.Helpers;
using CUCoreLib.Registries;
using HarmonyLib;
#if !STANDALONE
using CUCoreLib.Networking;
using Together;
#endif
using System;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace CasPrepared
{
    /// <summary>
    /// Temporary supply crate: unlimited storage, cannot be picked up, worn or put into other containers.
    /// Breaks after CrateLifetimeSeconds; vanilla Container.ContainerBroke() then drops the contents on the floor.
    /// </summary>
    internal static class SupplyCrate
    {
        public const string ItemId = "casprep_supplycrate";
        private const float HugeCapacity = 1000000f;

        public static void Register()
        {
            var info = new CustomItemInfo
            {
                fullName = "Supply Crate",
                description = "A very heavy crate made of quickly disposable materials. Contains your belongings",
                category = "container",
                slotRotation = 0f,
                usable = false,
                usableOnLimb = false,
                weight = 999f,
                value = 0,
                untradeable = true,
                destroyAtZeroCondition = true,
                // 0 = no natural decay. Lifetime is driven by the host timer in SupplyCrateBehaviour.
                decayMinutes = 0f,
                tags = "noautopickup",
                rec = new Recognition(0),
                SpawnFrequency = 0,
                Container = new ContainerProperties
                {
                    Capacity = HugeCapacity,
                    MaxWeightPerItem = HugeCapacity,
                    EncumbranceReduction = 1f,
                    ItemsVisible = false
                }
            }.AddSpawnComponent<SupplyCrateBehaviour>();

            ItemRegistry.Register(ItemId, info, AssetLoader.LoadEmbeddedSprite("images.supplycrate.png"));
        }

        public static bool IsCrate(Item item)
        {
            return item != null && item.GetComponent<SupplyCrateBehaviour>() != null;
        }
    }

    public sealed class SupplyCrateBehaviour : MonoBehaviour
    {
        /// <summary>Owner colour as RRGGBB, stored in the crate (CUCoreLib item custom data, saved with the game).</summary>
        internal const string OwnerKey = "casprep.owner";
        /// <summary>Client -> host: "what colour is the crate here?" (CUCoreLib does not sync item custom data).</summary>
        internal const string ColorChannel = "casprepared.cratecolor";
        /// <summary>The screen on the crate glows: 4 sprite pixels (8 per unit) above the centre.</summary>
        private static readonly Vector3 LightOffset = new Vector3(0f, 0.5f, 0f);
        private const int MaxLookups = 6;

        private static readonly List<SupplyCrateBehaviour> Live = new List<SupplyCrateBehaviour>();

        private Item _item;
        private float _elapsed;
        private Light2D _glow;
        private SpriteRenderer _mask;
        private bool _colorDone;
#pragma warning disable CS0649 // set only by the multiplayer build
        private bool _asking;
#pragma warning restore CS0649
        private int _lookups;
        private float _nextLookup;

        private void OnEnable() => Live.Add(this);
        private void OnDisable() => Live.Remove(this);

        private void Start()
        {
            _item = GetComponent<Item>();
            // Resume from condition so a save/load keeps the remaining lifetime.
            if (_item != null)
                _elapsed = (1f - Mathf.Clamp01(_item.condition)) * Lifetime;
            // Visual only, so every machine adds its own.
            _glow = CrateGlow.Attach(transform, LightOffset);
            _mask = CrateMask.Attach(this, CrateGlow.GlowColor);
            // just teleported in (this machine played the effect for this spot): lightning for a few seconds
            if (Delivery.TakeDrop(transform.position)) Delivery.AttachCrateSparks(transform);
            _nextLookup = Time.unscaledTime + 0.5f; // let a client's copy settle where the host's is
        }

        private static float Lifetime => Mathf.Max(1f, RunRules.Get(ModConfig.CrateLifetimeSeconds));

        private void Update()
        {
            if (_item == null) return;
            CrateGlow.Animate(_glow, _item.condition);
            if (!_colorDone && !_asking && Time.unscaledTime >= _nextLookup) ResolveColor();
            // Host is authoritative; clients just follow the synced destruction.
#if !STANDALONE
            if (Net.IsRunning && !Net.IsServer) return;
#endif

            _elapsed += Time.deltaTime;
            // Condition doubles as a visible countdown ("Supply Crate (42%)").
            // At 0 vanilla Item.Update calls ContainerBroke() and destroys the crate.
            _item.condition = Mathf.Clamp01(1f - _elapsed / Lifetime);
        }

        // ---- owner colour ----

        /// <summary>Host / single player: marks the crate with its owner's colour.</summary>
        internal static void SetOwnerColor(GameObject crate, Color color)
        {
            var item = crate != null ? crate.GetComponent<Item>() : null;
            if (item != null) ItemRegistry.SetCustomData(item, OwnerKey, ColorUtility.ToHtmlStringRGB(color));
        }

        private bool TryOwnColor(out Color color)
        {
            color = default;
            return ItemRegistry.TryGetCustomData<string>(_item, OwnerKey, out var hex) && !string.IsNullOrEmpty(hex) &&
                   ColorUtility.TryParseHtmlString("#" + hex, out color);
        }

        private void ResolveColor()
        {
            if (++_lookups > MaxLookups)
            {
                _colorDone = true; // an old host, or a crate without an owner: keeps the default colour
                return;
            }
            _nextLookup = Time.unscaledTime + 2f;
#if !STANDALONE
            if (Net.IsRunning && !Net.IsServer)
            {
                _asking = true;
                bool sent = MultiplayerApi.RequestServer(ColorChannel, new JObject { ["x"] = transform.position.x, ["y"] = transform.position.y },
                    response =>
                    {
                        _asking = false;
                        if (this == null) return;
                        var hex = response?.Value<string>("color");
                        if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString("#" + hex, out var c)) ApplyColor(c);
                    });
                if (!sent) _asking = false;
                return;
            }
#endif
            // host or single player: the crate carries it (set at spawn, or restored from the save a moment later)
            if (TryOwnColor(out var own)) ApplyColor(own);
        }

        private void ApplyColor(Color color)
        {
            _colorDone = true;
            if (_glow != null) _glow.color = color;
            if (_mask != null) _mask.color = CrateMask.Tint(color);
        }

#if !STANDALONE
        internal static void RegisterNetwork()
        {
            MultiplayerBridge.RegisterServerHandler(ColorChannel, (uint sender, JToken payload) => HandleColorRequest(payload));
        }

        /// <summary>Host: the owner colour of the nearest crate to the asked point.</summary>
        private static JToken HandleColorRequest(JToken payload)
        {
            if (!Net.IsServer || payload == null) return null;
            var pos = new Vector2(payload.Value<float>("x"), payload.Value<float>("y"));
            SupplyCrateBehaviour best = null;
            float bestDist = 3f;
            foreach (var crate in Live)
            {
                if (crate == null || crate._item == null) continue;
                float d = Vector2.Distance(crate.transform.position, pos);
                if (d < bestDist)
                {
                    best = crate;
                    bestDist = d;
                }
            }
            return best != null && best.TryOwnColor(out var c)
                ? new JObject { ["color"] = ColorUtility.ToHtmlStringRGB(c) }
                : new JObject();
        }
#endif
    }

    /// <summary>
    /// Overlay in the owner's colour (multiplayer): images/supplycrate_mask.png, the crate's size, white where
    /// the colour goes. Drawn right above the crate's own sprite. Without the image only the glow is coloured.
    /// </summary>
    internal static class CrateMask
    {
        private static Sprite _sprite;
        private static bool _tried;

        private static Sprite Sprite
        {
            get
            {
                if (_tried) return _sprite;
                _tried = true;
                if (typeof(CrateMask).Assembly.GetManifestResourceNames().Any(n => n.EndsWith("images.supplycrate_mask.png")))
                    _sprite = AssetLoader.LoadEmbeddedSprite("images.supplycrate_mask.png", AssetLoader.PPU_WORLD, typeof(CrateMask).Assembly);
                return _sprite;
            }
        }

        /// <summary>The coloured screen on top of the crate (default glow colour until the owner's is known).</summary>
        /// <summary>The screen lets 25% of the crate's own pixels through.</summary>
        private const float Opacity = 0.75f;

        internal static Color Tint(Color color) => new Color(color.r, color.g, color.b, Opacity);

        public static SpriteRenderer Attach(SupplyCrateBehaviour crate, Color color)
        {
            try
            {
                var sprite = Sprite;
                var main = crate.GetComponent<SpriteRenderer>();
                if (sprite == null || main == null) return null;
                var go = new GameObject("CasPrepMask");
                go.transform.SetParent(crate.transform, false);
                var r = go.AddComponent<SpriteRenderer>();
                r.sprite = sprite;
                r.color = Tint(color);
                r.sharedMaterial = main.sharedMaterial; // lit like the crate
                r.sortingLayerID = main.sortingLayerID;
                r.sortingOrder = main.sortingOrder + 1;
                r.flipX = main.flipX;
                r.flipY = main.flipY;
                return r;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Crate colour mask unavailable: " + e.Message);
                return null;
            }
        }
    }

    /// <summary>Faint blue point light around the crate. Settings are copied from a light the game already uses
    /// so it lands on the right sorting layers; colour, radius and intensity are ours.</summary>
    internal static class CrateGlow
    {
        internal static readonly Color GlowColor = new Color(0.45f, 0.75f, 1f);
        private const float BaseIntensity = 0.55f;
        private const float OuterRadius = 2.6f;
        private const float InnerRadius = 0.25f;

        private static readonly FieldInfo SortingLayersField =
            typeof(Light2D).GetField("m_ApplyToSortingLayers", BindingFlags.Instance | BindingFlags.NonPublic);
        private static Light2D _template;

        public static Light2D Attach(Transform parent) => Attach(parent, Vector3.zero);

        public static Light2D Attach(Transform parent, Vector3 localOffset)
        {
            try
            {
                var go = new GameObject("CasPrepGlow");
                go.transform.SetParent(parent, false);
                go.transform.localPosition = localOffset;
                var light = go.AddComponent<Light2D>();
                light.lightType = Light2D.LightType.Point;

                var template = FindTemplate();
                int[] layers = template != null ? SortingLayersField?.GetValue(template) as int[] : null;
                if (layers == null || layers.Length == 0) layers = SortingLayer.layers.Select(l => l.id).ToArray();
                SortingLayersField?.SetValue(light, layers.ToArray());
                if (template != null) light.blendStyleIndex = template.blendStyleIndex;

                light.color = GlowColor;
                light.intensity = BaseIntensity;
                light.pointLightOuterRadius = OuterRadius;
                light.pointLightInnerRadius = InnerRadius;
                light.falloffIntensity = 0.7f;
                light.shadowsEnabled = false;
                return light;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Supply crate glow unavailable: " + e.Message);
                return null;
            }
        }

        /// <summary>Slow pulse; flickers during the last 15% of the crate's life as a warning.</summary>
        public static void Animate(Light2D light, float condition)
        {
            if (light == null) return;
            float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * 2f);
            if (condition < 0.15f && Mathf.PerlinNoise(Time.time * 6f, 0.3f) < 0.35f) pulse *= 0.35f;
            light.intensity = BaseIntensity * pulse;
        }

        private static Light2D FindTemplate()
        {
            if (_template != null) return _template;
            foreach (var l in Resources.FindObjectsOfTypeAll<Light2D>())
            {
                if (l == null || l.lightType != Light2D.LightType.Point) continue;
                if (l.gameObject.name == "CasPrepGlow") continue;
                var layers = SortingLayersField?.GetValue(l) as int[];
                if (layers == null || layers.Length == 0) continue;
                _template = l;
                break;
            }
            return _template;
        }
    }

    [HarmonyPatch(typeof(Body), nameof(Body.PickUpItem))]
    internal static class Body_PickUpItem_CratePatch
    {
        private static bool Prefix(Body __instance, Item item)
        {
            if (!SupplyCrate.IsCrate(item)) return true;
            if (PlayerCamera.main != null && PlayerCamera.main.body == __instance)
                PlayerCamera.main.DoAlert(Text.CrateTooHeavy);
            return false;
        }
    }

    [HarmonyPatch(typeof(Container), nameof(Container.LoadItem))]
    internal static class Container_LoadItem_CratePatch
    {
        private static bool Prefix(Item item)
        {
            return !SupplyCrate.IsCrate(item);
        }
    }
}
