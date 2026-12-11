using System.Collections.Generic;
using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// Purchase validation and supply crate spawn, shared by the multiplayer host and the standalone build.
    /// </summary>
    internal static class LoadoutOrder
    {
        public sealed class Line
        {
            public CatalogEntry Entry;
            public int Count;
        }

        /// <summary>
        /// Checks the selection against the catalog, per-item / total limits and the budget.
        /// Returns null on success (order, cost and total filled) or an error message.
        /// </summary>
        public static string Build(IEnumerable<KeyValuePair<string, int>> items, out List<Line> order, out long cost, out int total)
            => Build(items, RunRules.Get(ModConfig.Budget), out order, out cost, out total);

        /// <summary>Same check against another budget (repeat purchases have their own).</summary>
        public static string Build(IEnumerable<KeyValuePair<string, int>> items, int budget, out List<Line> order, out long cost, out int total)
        {
            order = new List<Line>();
            cost = 0;
            total = 0;
            if (items == null) return "Nothing selected.";

            var mult = RunRules.Get(ModConfig.PriceMultiplier);
            foreach (var pair in items)
            {
                if (!LoadoutCatalog.TryGet(pair.Key, out var entry) || !LoadoutCatalog.IsSpawnable(entry.Id))
                    return "Item is not available: " + pair.Key;
                int count = pair.Value;
                if (count <= 0) continue;
                if (count > LoadoutCatalog.MaxPerItem) return $"Too many of {entry.Name} (max {LoadoutCatalog.MaxPerItem}).";
                total += count;
                cost += LoadoutCatalog.PriceOf(entry, mult, count);
                order.Add(new Line { Entry = entry, Count = count });
            }
            if (order.Count == 0) return "Nothing selected.";
            if (total > LoadoutCatalog.MaxTotalItems) return $"Too many items (max {LoadoutCatalog.MaxTotalItems}).";
            if (cost > budget) return $"Loadout costs {cost}, budget is {budget}.";
            return null;
        }

        /// <summary>
        /// Random loadout worth up to <paramref name="budget"/> from the current list (Quickstart).
        /// Picks affordable items one by one, preferring items not picked yet, at most MaxRandomPerItem of each.
        /// Free items are skipped (they would fill the crate).
        /// </summary>
        public static List<Line> Random(int budget, out long cost)
        {
            var mult = RunRules.Get(ModConfig.PriceMultiplier);
            var pool = new List<CatalogEntry>();
            foreach (var e in LoadoutCatalog.Entries)
                if (LoadoutCatalog.PriceOf(e, mult) > 0 && LoadoutCatalog.IsSpawnable(e.Id)) pool.Add(e);

            var counts = new Dictionary<string, int>();
            cost = 0;
            int total = 0;
            var affordable = new List<(CatalogEntry entry, long step, float weight)>();
            while (total < MaxRandomItems)
            {
                affordable.Clear();
                float weightSum = 0f;
                foreach (var e in pool)
                {
                    counts.TryGetValue(e.Id, out var n);
                    if (n >= MaxRandomPerItem) continue;
                    // price of the line with one more, minus the line now (loose rounds are rounded per line)
                    long step = LoadoutCatalog.PriceOf(e, mult, n + 1) - LoadoutCatalog.PriceOf(e, mult, n);
                    if (cost + step > budget) continue;
                    float w = n == 0 ? 1f : 0.25f;
                    affordable.Add((e, step, w));
                    weightSum += w;
                }
                if (affordable.Count == 0) break;

                float roll = UnityEngine.Random.value * weightSum;
                var pick = affordable[affordable.Count - 1];
                foreach (var a in affordable)
                {
                    roll -= a.weight;
                    if (roll > 0f) continue;
                    pick = a;
                    break;
                }
                counts.TryGetValue(pick.entry.Id, out var have);
                counts[pick.entry.Id] = have + 1;
                cost += pick.step;
                total++;
            }

            var order = new List<Line>();
            foreach (var pair in counts)
                if (LoadoutCatalog.TryGet(pair.Key, out var entry))
                    order.Add(new Line { Entry = entry, Count = pair.Value });
            return order;
        }

        private const int MaxRandomPerItem = 3;
        private const int MaxRandomItems = 40;

        /// <summary>Spawns the supply crate at the body's feet and loads the order into it.</summary>
        public static void Spawn(Body body, List<Line> order) => Spawn(body, order, RunRules.Get(ModConfig.RandomCondition));

        public static void Spawn(Body body, List<Line> order, bool randomCondition) =>
            Spawn((Vector2)body.transform.position, order, randomCondition);

        /// <summary>The crate with the order inside, at a point (the delivery spawns it after its effect).</summary>
        public static void Spawn(Vector2 pos, List<Line> order, bool randomCondition, Color? owner = null)
        {
            var crateGo = Utils.Create(SupplyCrate.ItemId, pos, 0f);
            if (owner.HasValue && crateGo != null) SupplyCrateBehaviour.SetOwnerColor(crateGo, owner.Value);
            var crate = crateGo != null ? crateGo.GetComponent<Container>() : null;
            if (crate == null) Plugin.Logger.LogWarning("Supply crate failed to spawn, items will be dropped on the floor.");

            foreach (var line in order)
            {
                for (int i = 0; i < line.Count; i++)
                {
                    // Plain prefab spawn, same as traders do (in multiplayer Together registers new objects for sync).
                    var go = Utils.Create(line.Entry.Id, pos, 0f);
                    LoadoutCatalog.PrepareSpawned(go);
                    if (randomCondition) ItemCondition.Apply(go);
                    if (go == null || crate == null) continue;
                    var item = go.GetComponent<Item>();
                    if (item != null && crate.CanHoldItem(item)) crate.LoadItem(item);
                }
            }
        }
    }
}
