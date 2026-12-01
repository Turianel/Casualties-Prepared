using System;
using System.Reflection;
using HarmonyLib;
using Together;
using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// "CasPrepared: Loadout menu" row in Together's Server settings (rules) panel.
    /// Pinned under the rules list instead of being slotted into Together's categories:
    /// the value lives in our BepInEx config (Together's rules struct is sent by memcpy and can't
    /// get new fields), and the category layout changes between Together versions.
    /// Only the host machine can change it; clients see the state the host reported.
    /// </summary>
    internal static class RulesPanelRow
    {
        private const string TooltipKey = "casprep_rule_enabled";

        private static bool IsHostMachine => !Net.IsRunning || Net.IsServer;
        // locked mid-campaign without sv_cheats, like the console setters
        private static bool CanEdit => IsHostMachine && LoadoutCommands.ConfigLockReason() == null;

        private static GUIStyle _label;
        private static GUIStyle _source;

        /// <summary>Own copy of the skin's label style, so Together's alignment/width state can't hide our text.</summary>
        private static GUIStyle LabelStyle()
        {
            if (_label == null || _source != GUI.skin.label)
            {
                _source = GUI.skin.label;
                _label = new GUIStyle(_source) { wordWrap = false, alignment = TextAnchor.MiddleLeft };
            }
            return _label;
        }

        /// <summary>Draws our rows (each its own horizontal group) at the current layout position.</summary>
        internal static void Draw(float panelWidth)
        {
            string remote = !LoadoutClient.HasStatus ? "?" : LoadoutClient.IsDisabled ? Text.RuleOff : Text.RuleOn;
            ToggleRow(panelWidth, Text.RuleMenu, TooltipKey, Text.RuleMenuTip, ModConfig.Enabled.Value, v => ModConfig.Enabled.Value = v, remote);

            // Starter Kits choice: only on a host that has Starter Kits too
            if (!IsHostMachine || !Interop.LoadoutInterop.StarterKitsInstalled) return;
            ToggleRow(panelWidth, Text.RuleSkItems, SkItemsKey, Text.RuleSkItemsTip,
                ModConfig.ItemProvider.Value == ItemProviderChoice.StarterKits,
                v => ModConfig.ItemProvider.Value = v ? ItemProviderChoice.StarterKits : ItemProviderChoice.CasPrepared, null);
            ToggleRow(panelWidth, Text.RuleSkPhysical, SkPhysicalKey, Text.RuleSkPhysicalTip,
                ModConfig.AllowStarterKitsPhysical.Value, v => ModConfig.AllowStarterKitsPhysical.Value = v, null);
        }

        private const string SkItemsKey = "casprep_rule_skitems";
        private const string SkPhysicalKey = "casprep_rule_skphysical";

        /// <summary>
        /// "Name [x] on/off" for the host (editable unless locked), "Name: value" otherwise.
        /// <paramref name="remoteValue"/> is shown on clients; null = use the local value.
        /// </summary>
        private static void ToggleRow(float panelWidth, string name, string tooltipKey, string tooltip,
            bool current, Action<bool> set, string remoteValue)
        {
            var style = LabelStyle();
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            bool hover;
            if (CanEdit)
            {
                GUILayout.Label(name, style, GUILayout.ExpandWidth(false));
                hover = UIBullshit.CheckCursorOverlap(GUIUtility.GUIToScreenRect(GUILayoutUtility.GetLastRect()));
                bool next = GUILayout.Toggle(current, "", GUILayout.ExpandWidth(false));
                hover |= UIBullshit.CheckCursorOverlap(GUIUtility.GUIToScreenRect(GUILayoutUtility.GetLastRect()));
                GUILayout.Label(next ? Text.RuleOn : Text.RuleOff, style, GUILayout.ExpandWidth(false),
                    GUILayout.Width(Mathf.Max(40f, panelWidth * 0.1f)));
                if (next != current)
                {
                    set(next);
                    try { CasualtiesTogetherUtils.Util.PlayUISound(PlayerCamera.UISoundType.MiniClick); } catch { /* cosmetic */ }
                }
            }
            else
            {
                string value = IsHostMachine || remoteValue == null ? (current ? Text.RuleOn : Text.RuleOff) : remoteValue;
                GUILayout.Label($"{name}: {value}", style, GUILayout.ExpandWidth(false));
                hover = UIBullshit.CheckCursorOverlap(GUIUtility.GUIToScreenRect(GUILayoutUtility.GetLastRect()));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (hover) UIBullshit._GUI_SetTooltip(tooltipKey, tooltip);
        }
    }

    [HarmonyPatch]
    internal static class UIMainMenu_RulesList_Patch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(UIMainMenu), "_GUI___ConnectionSecondPanel_ContentRender_RenderRulesList");

        // Runs after Together closed its scroll view: the row stays fixed under the list.
        private static void Postfix(Rect r2)
        {
            try
            {
                var panel = r2; // copy: reading a field of a non-ref patch parameter trips Harmony003
                RulesPanelRow.Draw(panel.width);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("Rules row failed: " + e.Message);
            }
        }
    }
}
