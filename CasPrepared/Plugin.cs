using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace CasPrepared
{
    [BepInPlugin(ModGUID, ModName, ModVersion)]
    [BepInDependency("net.cucorelib", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("CasualtiesMP", BepInDependency.DependencyFlags.HardDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string ModGUID = "com.casprepared.loadout";
        public const string ModName = "CasPrepared";
        public const string ModVersion = "1.4.0";

        internal static new ManualLogSource Logger;
        private readonly Harmony _harmony = new Harmony(ModGUID);

        // Avoid spamming the log every frame if a tick keeps throwing.
        private float _nextErrorLogTime;

        public void Awake()
        {
            Logger = base.Logger;

            ModConfig.Init(Config);
            Text.RegisterAll();
            SettingsMenu.Register();
            ItemRulesStore.Load();
            LoadoutCatalog.RulesProvider = () => LoadoutClient.ActiveRules;
            SupplyCrate.Register();
            Delivery.Init();
            LoadoutServer.Init();
            LoadoutCommands.Register();
            _harmony.PatchAll();

            ModRunner.Start(Tick, Gui);

            Logger.LogInfo($"{ModName} v{ModVersion} loaded.");
        }

        private void Tick()
        {
            try
            {
                LoadoutServer.Tick();
                RunRules.Tick();
                LoadoutClient.Tick();
                LoadoutUI.RangeTick();
                ItemCondition.Tick();
                Delivery.Tick();
                RuleEditor.Tick();
#if !NO_UPDATER
                Updater.Tick();
#endif
                Interop.LoadoutInterop.LogChanges();
            }
            catch (Exception e)
            {
                if (UnityEngine.Time.unscaledTime >= _nextErrorLogTime)
                {
                    _nextErrorLogTime = UnityEngine.Time.unscaledTime + 5f;
                    Logger.LogError("Tick failed: " + e);
                }
            }
        }

        private void Gui()
        {
            try
            {
                MenuKey.OnGui();
                HudIcon.Draw();
                LoadoutUI.Draw();
#if !NO_UPDATER
                Updater.DrawNotice();
#endif
            }
            catch (Exception e)
            {
                if (UnityEngine.Time.unscaledTime >= _nextGuiErrorLogTime)
                {
                    _nextGuiErrorLogTime = UnityEngine.Time.unscaledTime + 5f;
                    Logger.LogError("GUI failed: " + e);
                }
            }
        }

        private float _nextGuiErrorLogTime;
    }
}
