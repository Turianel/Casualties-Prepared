using System;
using System.Reflection;
using BepInEx.Bootstrap;

namespace CasPrepared
{
    /// <summary>
    /// Detects Daily Seeds and its seeded (competitive) runs through its public API, by reflection.
    /// CasPrepared itself never contacts the leaderboard: Daily Seeds downloads the rules, hands them over
    /// (Interop.LoadoutInterop.SetRunRules), reads the purchases back and sends the results.
    /// </summary>
    internal static class DailySeedsLink
    {
        private const string Guid = "dailyseeds.cu";
        private const string ApiType = "DailySeeds.DailySeedsApi";
        private const string ActiveProperty = "SeededRunActive";

        private static bool _resolved;
        private static Func<bool> _active;

        /// <summary>A seeded run is armed, resuming or being played.</summary>
        public static bool RunActive
        {
            get
            {
                if (!_resolved) Resolve();
                if (_active == null) return false;
                try
                {
                    return _active();
                }
                catch (Exception e)
                {
                    _active = null;
                    Plugin.Logger.LogWarning("Daily Seeds link lost: " + e.Message);
                    return false;
                }
            }
        }

        private static void Resolve()
        {
            // still loading plugins: Daily Seeds may come after us, ask again later
            if (!Chainloader.PluginInfos.TryGetValue(Guid, out var info))
            {
                _resolved = WorldGeneration.world != null || PreRunScript.instance != null;
                return;
            }
            if (info?.Instance == null) return;
            _resolved = true;
            try
            {
                var getter = info.Instance.GetType().Assembly.GetType(ApiType)?
                    .GetProperty(ActiveProperty, BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
                if (getter != null && getter.ReturnType == typeof(bool))
                    _active = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getter);
                Plugin.Logger.LogInfo($"Daily Seeds {info.Metadata.Version} found" +
                                      (_active != null ? "." : ", but without the expected API: seeded runs are not detected."));
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Daily Seeds link failed: " + e.Message);
            }
        }
    }
}
