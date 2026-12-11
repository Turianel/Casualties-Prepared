using System;
using System.Globalization;
using System.Reflection;
using CUCoreLib.Registries;

namespace CasPrepared
{
    /// <summary>
    /// Every text the player sees, translatable through CUCoreLib (category "other", keys "casprepared.*").
    /// English is the fallback written here. Translations: Locales/&lt;language&gt;.json embedded in the DLL
    /// (ru-RU.json, zh-CN.json), or a loose "&lt;language&gt;-&lt;mod GUID&gt;.json" next to the DLL.
    /// "{0}" style placeholders must stay in translations. The console stays English on purpose.
    /// RegisterAll runs at load, so "createLocale &lt;mod GUID&gt;" exports every key at once.
    /// </summary>
    internal static class Text
    {
        private const string Prefix = "casprepared.";

        private static string T(string key, string english) => LocaleRegistry.Get("other", Prefix + key, english);

        /// <summary>string.Format that never throws on a broken translation (falls back to the raw text).</summary>
        public static string F(string format, params object[] args)
        {
            try
            {
                return string.Format(CultureInfo.InvariantCulture, format, args);
            }
            catch (FormatException)
            {
                return format;
            }
        }

        /// <summary>Registers every text under this mod (reads each property once).</summary>
        public static void RegisterAll()
        {
            try
            {
                using (LocaleRegistry.BeginOwnerRegistration(Plugin.ModGUID))
                    foreach (var prop in typeof(Text).GetProperties(BindingFlags.Public | BindingFlags.Static))
                        if (prop.PropertyType == typeof(string) && prop.GetIndexParameters().Length == 0)
                            prop.GetValue(null, null);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Texts could not be registered for translation: " + e.Message);
            }
        }

        // ---- loadout window ----
        public static string TitleSupplyDrop => T("ui.title", "SUPPLY DROP");
        public static string TitleItemList => T("ui.title.editor", "ITEM LIST");
        public static string TagRepeat => T("ui.repeat", "REPEAT");
        public static string ToggleHint => T("ui.togglehint", "[{0}] toggle menu");
        public static string EditOpen => T("ui.edit.open", "EDIT >");
        public static string EditClose => T("ui.edit.close", "EDIT <");
        public static string PresetsOpen => T("ui.presets.open", "PRESETS >");
        public static string PresetsClose => T("ui.presets.close", "PRESETS <");
        public static string Prices => T("ui.prices", "PRICES");
        public static string Time => T("ui.time", "TIME");
        public static string NoLimit => T("ui.nolimit", "NO LIMIT");
        public static string Range => T("ui.range", "RANGE");
        public static string RangeWarning => T("ui.rangewarning", "STAY NEAR YOUR SPAWN");
        public static string RangeAlert => T("ui.rangealert", "Stay near your spawn: the loadout menu closes {0} tiles away.");
        public static string Search => T("ui.search", "SEARCH");
        public static string Loading => T("ui.loading", "Item list is still loading...");
        public static string NothingToChoose => T("ui.empty", "Nothing to choose from here... yet.");
        public static string NoItemsFound => T("ui.notfound", "No items found.");
        public static string BuyHint => T("ui.buyhint", "click: +1   shift+click: +5");
        public static string EditHint => T("ui.edithint", "click: select   eye: hide / show   +: add to the list");
        public static string SelectedHeader => T("ui.selected", "SELECTED");
        public static string Clear => T("ui.clear", "CLEAR");
        public static string NothingSelected => T("ui.nothingselected", "Nothing selected yet.");
        public static string PickHint => T("ui.pickhint", "Pick items on the left. They arrive in a supply crate at your feet.");
        public static string Budget => T("ui.budget", "BUDGET");
        public static string Cost => T("ui.cost", "COST");
        public static string Left => T("ui.left", "LEFT");
        public static string OverBudget => T("ui.overbudget", "OVER BUDGET");
        public static string Spawn => T("ui.spawn", "SPAWN");
        public static string Spawning => T("ui.spawning", "SPAWNING...");
        public static string GroupAll => T("group.all", "All");
        public static string GroupNotSold => T("group.notsold", "Not sold");

        /// <summary>Display name of a catalog group (the group ids stay English).</summary>
        public static string Group(string group)
        {
            switch (group)
            {
                case "Weapons": return T("group.weapons", "Weapons");
                case "Ammo": return T("group.ammo", "Ammo");
                case "Gear": return T("group.gear", "Gear");
                case "Medical": return T("group.medical", "Medical");
                case "Drug": return T("group.drug", "Drug");
                case "Food": return T("group.food", "Food");
                case "Water": return T("group.water", "Water");
                case "Tool": return T("group.tool", "Tool");
                case "Utility": return T("group.utility", "Utility");
                case "Container": return T("group.container", "Container");
                case "Other": return T("group.other", "Other");
                default: return group;
            }
        }

        // the switch above only reads keys when called: list them for RegisterAll
        public static string GroupWeapons => Group("Weapons");
        public static string GroupAmmo => Group("Ammo");
        public static string GroupGear => Group("Gear");
        public static string GroupMedical => Group("Medical");
        public static string GroupDrug => Group("Drug");
        public static string GroupFood => Group("Food");
        public static string GroupWater => Group("Water");
        public static string GroupTool => Group("Tool");
        public static string GroupUtility => Group("Utility");
        public static string GroupContainer => Group("Container");
        public static string GroupOther => Group("Other");

        // ---- presets ----
        public static string PresetsTitle => T("presets.title", "PRESETS");
        public static string NoPresets => T("presets.none", "No presets yet.");
        public static string NoPresetsHint => T("presets.nonehint", "Pick items, type a name above and press save.");
        public static string PresetInfo => T("presets.info", "{0}: {1} items, cost {2} / {3}");
        public static string PresetMissing => T("presets.missing", "* {0} item type(s) not available here, skipped on load");
        public static string PresetSelectLocal => T("presets.select.local", "Select a preset. Costs use the current prices.");
        public static string PresetSelectHost => T("presets.select.host", "Select a preset. Costs use this host's prices.");
        public static string PresetOverwrite => T("presets.overwrite", "Click again to overwrite '{0}'.");
        public static string PresetSaved => T("presets.saved", "Saved '{0}'.");
        public static string PresetDelete => T("presets.delete", "Click again to delete '{0}'.");
        public static string PresetDeleted => T("presets.deleted", "Deleted '{0}'.");
        public static string PresetLoaded => T("presets.loaded", "Loaded '{0}'.");
        public static string PresetLoadedSkipped => T("presets.loadedskipped", "Loaded '{0}', {1} item(s) skipped.");
        public static string PresetNeedName => T("presets.needname", "Type a name for the preset.");
        public static string PresetNothing => T("presets.nothing", "Nothing selected to save.");
        public static string PresetTooMany => T("presets.toomany", "Too many presets (max {0}). Delete one first.");
        public static string PresetWriteError => T("presets.writeerror", "Could not save presets (see BepInEx log).");

        // ---- item list editor ----
        public static string EditorLockedSolo => T("editor.locked.solo", "Item list editor: in the sandbox, or in a run after using cheats.");
        public static string EditorLockedClient => T("editor.locked.client", "Item list editor: host only.");
        public static string EditorLockedHost => T("editor.locked.host", "Item list editor: host with sv_cheats on, or the sandbox.");
        public static string RulesHeader => T("editor.header", "ITEM RULES");
        public static string ShownCount => T("editor.shown", "{0} / {1} shown");
        public static string HideAllMode => T("editor.hideallmode", "Hide-all mode: only shown and added items are offered.");
        public static string ClickToPrice => T("editor.clickhint", "Click an item to change its price.");
        public static string EyeHint => T("editor.eyehint", "The eye hides or shows it. In \"{0}\", + adds an item traders do not sell.");
        public static string HideAll => T("editor.hideall", "HIDE ALL");
        public static string ShowAll => T("editor.showall", "SHOW ALL");
        public static string ImportExportOpen => T("editor.importexport.open", "IMPORT / EXPORT >");
        public static string ImportExportClose => T("editor.importexport.close", "IMPORT / EXPORT <");
        public static string StateNotListed => T("editor.state.notlisted", "Not on the list.");
        public static string StateHidden => T("editor.state.hidden", "Hidden from the list.");
        public static string StateAdded => T("editor.state.added", "Added by you, on the list.");
        public static string StateListed => T("editor.state.listed", "On the list.");
        public static string TraderPrice => T("editor.traderprice", "Trader price: {0}");
        public static string NotSoldByTraders => T("editor.notsold", "Traders do not sell it.");
        public static string Price => T("editor.price", "PRICE");
        public static string Set => T("editor.set", "SET");
        public static string Reset => T("editor.reset", "RESET");
        public static string PriceNote => T("editor.pricenote", "Price per unit before the x{0} multiplier.");
        public static string AddToList => T("editor.add", "ADD TO LIST");
        public static string RemoveFromList => T("editor.remove", "REMOVE FROM LIST");
        public static string EditorFooter => T("editor.footer", "ITEM LIST EDITOR");
        public static string SavedRightAway => T("editor.saved.solo", "Changes are saved right away.");
        public static string SavedRightAwayHost => T("editor.saved.host", "Changes are saved right away. Players get the new list within seconds.");
        public static string Done => T("editor.done", "DONE");
        public static string MsgHidden => T("editor.msg.hidden", "{0}: hidden.");
        public static string MsgShown => T("editor.msg.shown", "{0}: shown.");
        public static string MsgAdded => T("editor.msg.added", "{0} added to the list.");
        public static string MsgPrice => T("editor.msg.price", "{0}: price {1}.");
        public static string MsgPriceReset => T("editor.msg.pricereset", "{0}: back to the trader price.");
        public static string MsgRemoveConfirm => T("editor.msg.removeconfirm", "Click again to remove.");
        public static string MsgRemoved => T("editor.msg.removed", "{0} removed from the list.");
        public static string MsgHideAllConfirm => T("editor.msg.hideallconfirm", "Click again to hide everything.");
        public static string MsgHiddenAll => T("editor.msg.hiddenall", "Everything hidden. Use the eye to show items.");
        public static string MsgShowAllConfirm => T("editor.msg.showallconfirm", "Click again to show everything.");
        public static string MsgShownAll => T("editor.msg.shownall", "Everything shown.");
        public static string MsgTypePrice => T("editor.msg.typeprice", "Type a price first.");
        public static string MsgPriceRange => T("editor.msg.pricerange", "Price: 0 to {0}.");

        // ---- import / export ----
        public static string ListsTitle => T("lists.title", "ITEM LISTS");
        public static string ExportAs => T("lists.exportas", "EXPORT CURRENT RULES AS");
        public static string SavedLists => T("lists.saved", "SAVED LISTS");
        public static string NoLists => T("lists.none", "No saved lists yet.");
        public static string NoListsHint => T("lists.nonehint", "Type a name above and press save.");
        public static string ListsNote => T("lists.note", "Import replaces the current item rules. Folder: config/CasPrepared/ItemLists");
        public static string ListSummaryHideAll => T("lists.summary.hideall", "everything hidden, {0} shown");
        public static string ListSummaryHidden => T("lists.summary.hidden", "{0} hidden");
        public static string ListSummaryAdded => T("lists.summary.added", "{0} added");
        public static string ListSummaryPrices => T("lists.summary.prices", "{0} prices");
        public static string ListNeedName => T("lists.needname", "Type a name for the list.");
        public static string ListOverwrite => T("lists.overwrite", "Click again to overwrite '{0}'.");
        public static string ListExported => T("lists.exported", "Exported '{0}'.");
        public static string ListWriteError => T("lists.writeerror", "Could not save the list (see BepInEx log).");
        public static string ListImportConfirm => T("lists.importconfirm", "Click again to replace the current rules with '{0}'.");
        public static string ListImported => T("lists.imported", "Imported '{0}'.");
        public static string ListRulesReplaced => T("lists.replaced", "Item rules replaced with '{0}'.");
        public static string ListReadError => T("lists.readerror", "Could not read the list (see BepInEx log).");
        public static string ListDeleteConfirm => T("lists.deleteconfirm", "Click again to delete '{0}'.");
        public static string ListDeleted => T("lists.deleted", "Deleted '{0}'.");
        public static string ListDeleteError => T("lists.deleteerror", "Could not delete the list (see BepInEx log).");

        // ---- alerts and messages ----
        public static string MenuAvailable => T("msg.available", "Loadout menu available ({0}).");
        public static string MenuAvailableSolo => T("msg.available.solo", "Loadout menu available ({0}). It closes if you move {1} tiles away.");
        public static string RepeatAvailable => T("msg.repeat", "Supply drop available again on layer {0}: press {1}. Budget {2}.");
        public static string RepeatAvailableSolo => T("msg.repeat.solo", "Supply drop available again on layer {0}: press {1}. Budget {2}. It closes if you move {3} tiles away.");
        public static string QuickstartCrate => T("msg.quickstart", "Quickstart: a supply crate with random items is at your feet.");

        // ---- delivery: the Corporation's voice at the drop point ({0} = subject number, e.g. #48213) ----
        public static string DeliveryFirst1 => T("delivery.first1", "Request received. Package sent.");
        public static string DeliveryFirst2 => T("delivery.first2", "Subject {0} is calling and requested stuff. Send it to them");
        public static string DeliveryFirst3 => T("delivery.first3", "Triangulating your position...");
        public static string DeliveryFirst4 => T("delivery.first4", "Testing teleporter... sending their garbage.");
        public static string DeliveryRepeat1 => T("delivery.repeat1", "Subject {0} is alive. Accept their request.");
        public static string DeliveryRepeat2 => T("delivery.repeat2", "They're still breathing? Send them a motivational gift.");
        public static string DeliveryRepeat3 => T("delivery.repeat3", "Promising results. Let's give them a reward.");
        public static string[] DeliveryFirstLines => new[] { DeliveryFirst1, DeliveryFirst2, DeliveryFirst3, DeliveryFirst4 };
        public static string[] DeliveryRepeatLines => new[] { DeliveryRepeat1, DeliveryRepeat2, DeliveryRepeat3 };
        public static string Delivered => T("msg.delivered", "Supply crate delivered at your feet.");
        public static string WindowClosed => T("msg.closed", "Loadout window closed.");
        public static string WindowClosedReason => T("msg.closedreason", "Loadout window closed: {0}.");
        public static string WindowHasClosed => T("msg.hasclosed", "Loadout window has closed.");
        public static string AlreadyTaken => T("msg.taken", "Loadout already taken.");
        public static string AlreadyTakenCampaign => T("msg.taken.campaign", "Loadout already taken this campaign.");
        public static string AlreadyTakenRun => T("msg.taken.run", "Loadout already taken this run.");
        public static string NextPurchase => T("msg.next", "Next purchase on layer {0}.");
        public static string NotAvailableYet => T("msg.notyet", "Loadout is not available yet.");
        public static string NotAvailable => T("msg.notavailable", "Loadout is not available.");
        public static string HostNoMod => T("msg.hostnomod", "The host does not have CasPrepared {0} installed.");
        public static string HostNoModLong => T("msg.hostnomod.long", "The host does not have CasPrepared {0} (missing or another version). Loadout menu is unavailable.");
        public static string HostStarterKits => T("msg.hostsk", "The host gives starting kits with Starter Kits.");
        public static string HostTurnedOff => T("msg.hostoff", "The host has turned the loadout menu off.");
        public static string HostNoAnswer => T("msg.noanswer", "Host did not answer. Try again.");
        public static string HostUnreachable => T("msg.unreachable", "Could not reach the host.");
        public static string PurchaseFailed => T("msg.purchasefailed", "Purchase failed.");
        public static string MenuTurnedOff => T("msg.off", "The loadout menu is turned off.");
        public static string StarterKitsThisRun => T("msg.skrun", "Starter Kits gives the starting items this run.");
        public static string StandaloneInMultiplayer => T("msg.standalonemp", "The standalone build does not work in multiplayer.");
        public static string NotInWorld => T("msg.notinworld", "Your character is not in the world.");
        public static string SpawnError => T("msg.spawnerror", "Error while spawning the loadout.");
        public static string CrateTooHeavy => T("msg.tooheavy", "The supply crate is far too heavy to lift.");
        public static string SettingsLockedRun => T("msg.locked.run", "Settings are locked during a run. Change them in the main menu.");
        public static string SettingsLockedRules => T("msg.locked.rules", "Settings are locked: the rules of this run are set by the leaderboard.");
        public static string SettingsLockedCampaign => T("msg.locked.campaign", "Settings are locked during a running campaign. Change them in the main menu or enable sv_cheats.");

        /// <summary>Why a window closed (the host sends these in English).</summary>
        public static string Reason(string reason)
        {
            switch (reason)
            {
                case "time ran out": return T("reason.time", "time ran out");
                case "died": return T("reason.died", "died");
                case "moved too far from spawn": return T("reason.far", "moved too far from spawn");
                case "went to another layer": return T("reason.layer", "went to another layer");
                case "left the game": return T("reason.left", "left the game");
                default: return reason;
            }
        }

        public static string ReasonTime => Reason("time ran out");
        public static string ReasonDied => Reason("died");
        public static string ReasonFar => Reason("moved too far from spawn");
        public static string ReasonLayer => Reason("went to another layer");
        public static string ReasonLeft => Reason("left the game");

        // ---- character select switch (standalone) ----
        public static string SoloMenuOn => T("solo.on", "LOADOUT MENU: ON");
        public static string SoloMenuOff => T("solo.off", "LOADOUT MENU: OFF");
        public static string SoloItemsCasPrepared => T("solo.items.cp", "ITEMS: CASPREPARED");
        public static string SoloItemsStarterKits => T("solo.items.sk", "ITEMS: STARTER KITS");
        public static string SoloNoteOn => T("solo.note.on", "Loadout menu opens after you spawn.");
        public static string SoloNoteSk => T("solo.note.sk", "Starter Kits gives the full kit.");
        public static string SoloNoteSkUsual => T("solo.note.skusual", "Starter Kits works as usual.");
        public static string SoloNoteOff => T("solo.note.off", "No loadout menu this run.");
        public static string SoloSkPhysical => T("solo.skphysical", "SK TRAITS & BODY: {0}");
        public static string On => T("on", "ON");
        public static string Off => T("off", "OFF");

        // ---- Together's Server settings rows ----
        public static string RuleMenu => T("rule.menu", "CasPrepared: Loadout menu");
        public static string RuleMenuTip => T("rule.menu.tip", "Enables the loadout menu on spawn. Budget, range and other settings: the CasPrepared tab in Settings.");
        public static string RuleSkItems => T("rule.skitems", "CasPrepared: Starter Kits gives items");
        public static string RuleSkItemsTip => T("rule.skitems.tip", "On: players get Starter Kits' full kit and the CasPrepared menu stays off. Off: the CasPrepared menu gives the items.");
        public static string RuleSkPhysical => T("rule.skphysical", "CasPrepared: Starter Kits traits and body");
        public static string RuleSkPhysicalTip => T("rule.skphysical.tip", "While CasPrepared gives the items, Starter Kits may still apply traits, ailments, amputations, prostheses, vitals and skills.");
        public static string RuleOn => T("rule.on", "on");
        public static string RuleOff => T("rule.off", "off");

        // ---- updates ----
        public static string UpdateTitle => T("update.title", "CASPREPARED UPDATE");
        public static string UpdateButton => T("update.button", "UPDATE");
        public static string UpdateLater => T("update.later", "LATER");
        public static string UpdateOk => T("update.ok", "OK");
        public static string UpdateChecking => T("update.checking", "Checking for updates...");
        public static string UpdateModManager => T("update.modmanager", "CasPrepared was installed by a mod manager: update it there.");
        public static string UpdateDownloading => T("update.downloading", "Downloading CasPrepared {0}...");
        public static string UpdateProgress => T("update.progress", "Downloading {0}... {1}%");
        public static string UpdateNoGitHub => T("update.nogithub", "Could not reach GitHub ({0}).");
        public static string UpdateFailed => T("update.failed", "Update failed: {0}");
        public static string UpdateUpToDate => T("update.uptodate", "CasPrepared {0} is up to date.");
        public static string UpdateMissing => T("update.missing", "CasPrepared {0} is out, but its download is missing. Get it from {1}");
        public static string UpdateOutModManager => T("update.out.modmanager", "CasPrepared {0} is out. Update it in your mod manager.");
        public static string UpdateOut => T("update.out", "CasPrepared {0} is out (you have {1}).");
        public static string UpdateReady => T("update.ready", "CasPrepared {0} is ready: restart the game to finish the update.");
    }
}
