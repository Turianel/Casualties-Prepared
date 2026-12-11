using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// How deep the run has really gone, shared by both builds. WorldGeneration.biomeDepth goes back to 1 after
    /// every Endless loop; this count only grows. A drill pod that jumps over a layer counts as two.
    /// Only the host (or single player) keeps it; it is saved with the campaign.
    /// </summary>
    internal static class LayerCount
    {
        private const int LastLayer = 10; // the flesh layer: Endless goes on from here to layer index 1

        private static bool _known;
        private static int _depth;
        private static int _total;

        /// <summary>0-based count of layers; equals biomeDepth until the first Endless loop.</summary>
        public static int Total => _known ? _total : WorldGeneration.world != null ? WorldGeneration.world.biomeDepth : 0;

        public static void Reset()
        {
            _known = false;
            _depth = _total = 0;
        }

        /// <summary>Picks up a layer change. Call often; does nothing while the world is loading.</summary>
        public static void Observe()
        {
            var world = WorldGeneration.world;
            if (world == null || !world.worldExists || world.generatingWorld) return;
            int depth = world.biomeDepth;
            if (!_known)
            {
                // a new run, or a save made before 1.4
                _known = true;
                _depth = depth;
                _total = depth + world.endlessLoops * LastLayer;
                return;
            }
            // Endless sets the depth to 0 for a moment before it generates layer 1
            if (depth == _depth || (depth == 0 && _depth > 0)) return;
            _total += depth > _depth ? depth - _depth : 1;
            _depth = depth;
        }

        public static void Save(JObject data)
        {
            if (!_known) return;
            data["layersTotal"] = _total;
            data["layerDepth"] = _depth;
        }

        public static void Load(JObject data)
        {
            var total = data.Value<int?>("layersTotal");
            var depth = data.Value<int?>("layerDepth");
            if (total == null || depth == null || (_known && _total >= total.Value)) return;
            _known = true;
            _total = total.Value;
            _depth = depth.Value;
        }

        /// <summary>The layer number players know (1-based, restarts with every Endless loop) for a count.</summary>
        public static int Number(int total)
        {
            if (WorldGeneration.world == null) return total + 1;
            int depth = WorldGeneration.world.biomeDepth + (total - Total);
            if (total > Total)
                while (depth > LastLayer) depth -= LastLayer;
            return Mathf.Max(0, depth) + 1;
        }

        // ---- every N layers ----

        public static bool RepeatOn => RunRules.Get(ModConfig.RepeatEnabled) && RunRules.Get(ModConfig.RepeatEveryLayers) > 0;

        private static int RepeatsBy(int layer, int start) => Mathf.Max(0, layer - start) / RunRules.Get(ModConfig.RepeatEveryLayers);

        /// <summary>A repeat layer was reached or jumped over (drill pod) since the last purchase.</summary>
        public static bool RepeatDue(int lastPurchase, int start, int now) =>
            RepeatOn && RepeatsBy(now, start) > RepeatsBy(lastPurchase, start);

        /// <summary>First repeat layer after <paramref name="layer"/>, or -1 when repeats are off.</summary>
        public static int NextRepeat(int layer, int start) =>
            RepeatOn ? start + (RepeatsBy(layer, start) + 1) * RunRules.Get(ModConfig.RepeatEveryLayers) : -1;
    }
}
