using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace CasPrepared
{
    /// <summary>
    /// Single-player build: no Casualties: Together needed. If Together is installed anyway,
    /// this build stays idle during multiplayer sessions (use the multiplayer build there).
    /// </summary>
    [BepInPlugin(ModGUID, ModName, ModVersion)]
    [BepInDependency("net.cucorelib", BepInDependency.DependencyFlags.HardDependency)]
    // Both builds draw the same menu and register the same commands: never run them together.
    [BepInIncompatibility(MultiplayerGUID)]
    public class Plugin : BaseUnityPlugin
    {
        public const string ModGUID = "com.casprepared.standalone";
        public const string MultiplayerGUID = "com.casprepared.loadout";
        public const string ModName = "CasPrepared Standalone";
        public const string ModVersion = "1.4.0";

        internal static new ManualLogSource Logger;
        private readonly Harmony _harmony = new Harmony(ModGUID);

        private float _nextErrorLogTime;
        private float _nextGuiErrorLogTime;

        public void Awake()
        {
            Logger = base.Logger;

            ModConfig.Init(Config);
            Text.RegisterAll();
            SettingsMenu.Register();
            ItemRulesStore.Load();
            SupplyCrate.Register();
            Delivery.Init();
            LoadoutClient.Init();
            LoadoutCommands.Register();
            _harmony.PatchAll();

            ModRunner.Start(Tick, Gui);

            Logger.LogInfo($"{ModName} v{ModVersion} loaded.");
        }

        private void Tick()
        {
            try
            {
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
                SoloMenu.Draw();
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
    }
}
