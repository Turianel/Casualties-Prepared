using System.Collections.Generic;
using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// Random state of purchased items (host / single player, right after the item is created):
    /// condition, wetness, rounds in magazines and guns, liquid in containers. Ranges are percent settings.
    /// For liquid containers the game derives condition from the fill (WaterContainerItem.UpdateCondition),
    /// so only their liquid is changed.
    /// </summary>
    internal static class ItemCondition
    {
        // Item.Start resets wetTime, so wetness is set a frame after the item was created.
        private static readonly List<(Item item, int frame)> PendingWet = new List<(Item, int)>();

        public static void Apply(GameObject go)
        {
            if (go == null) return;
            var item = go.GetComponent<Item>();

            var liquid = go.GetComponent<WaterContainerItem>();
            if (liquid != null && liquid.stack != null && liquid.stack.Count > 0)
            {
                float fill = Roll(RunRules.Get(ModConfig.FillMinPercent), RunRules.Get(ModConfig.FillMaxPercent));
                float drain = liquid.CurrentTotal * (1f - fill);
                if (drain > 0f) liquid.Drain(liquid.CalculateDrain(drain));
            }
            else if (item != null && liquid == null)
            {
                // never 0: some items break at zero condition
                item.condition = Mathf.Max(0.01f, Roll(RunRules.Get(ModConfig.ConditionMinPercent), RunRules.Get(ModConfig.ConditionMaxPercent)));
            }

            var ammo = go.GetComponent<AmmoScript>();
            if (ammo != null && ammo.itemType == AmmoScript.AmmoItemType.Magazine && ammo.maxRounds > 0)
                ammo.rounds = Mathf.RoundToInt(ammo.maxRounds * Roll(RunRules.Get(ModConfig.FillMinPercent), RunRules.Get(ModConfig.FillMaxPercent)));

            var gun = go.GetComponent<GunScript>();
            if (gun != null && gun.roundsInMag > 0)
                gun.roundsInMag = Mathf.RoundToInt(gun.roundsInMag * Roll(RunRules.Get(ModConfig.FillMinPercent), RunRules.Get(ModConfig.FillMaxPercent)));

            if (item != null && Random.value * 100f < RunRules.Get(ModConfig.WetChancePercent))
                PendingWet.Add((item, Time.frameCount));
        }

        /// <summary>Called every frame by the plugin.</summary>
        public static void Tick()
        {
            if (PendingWet.Count == 0) return;
            for (int i = PendingWet.Count - 1; i >= 0; i--)
            {
                var (item, frame) = PendingWet[i];
                if (item == null)
                {
                    PendingWet.RemoveAt(i);
                    continue;
                }
                if (Time.frameCount <= frame + 1) continue;
                if (item.canGetWet) item.wetTime = Time.time;
                PendingWet.RemoveAt(i);
            }
        }

        /// <summary>Uniform value between two percent settings (in either order), as a 0..1 fraction.</summary>
        private static float Roll(int a, int b)
        {
            float lo = Mathf.Clamp(Mathf.Min(a, b), 0, 100) / 100f;
            float hi = Mathf.Clamp(Mathf.Max(a, b), 0, 100) / 100f;
            return Random.Range(lo, hi);
        }
    }
}
