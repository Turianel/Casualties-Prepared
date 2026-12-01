using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Icon = CasPrepared.PixelIcons.Icon;

namespace CasPrepared
{
    internal sealed class SavedItemList
    {
        public string Name;
        public string Path;
        public DateTime Modified;
        public string Summary;
    }

    /// <summary>
    /// Import / export of item rules: one JSON file per saved list in BepInEx/config/CasPrepared/ItemLists
    /// (kept outside the plugin folder: mod managers replace that folder on update).
    /// The window opens over the loadout window from the rule editor: saved lists, a name field to export
    /// the current rules, import and delete for the selected list (both ask for a second click).
    /// </summary>
    internal static class RulesLibrary
    {
        private const int WindowId = 0x0CA59EB;
        private const string NameControl = "casprep_list_name";
        private const float ConfirmSeconds = 3f;
        private const int FormatVersion = 1;

        public static string Folder => Path.Combine(Path.Combine(Paths.ConfigPath, "CasPrepared"), "ItemLists");

        public static bool IsOpen { get; private set; }
        public static bool NameFocused { get; private set; }
        public static Rect Rect { get; private set; }

        private static List<SavedItemList> _lists = new List<SavedItemList>();
        private static SavedItemList _selected;
        private static string _name = string.Empty;
        private static Vector2 _scroll;
        private static string _message;
        private static bool _messageIsError;
        private static string _confirmKey;
        private static float _confirmUntil;

        public static void Toggle()
        {
            if (IsOpen)
            {
                Close();
                return;
            }
            IsOpen = true;
            _message = null;
            _confirmKey = null;
            Refresh();
        }

        public static void Close()
        {
            IsOpen = false;
            NameFocused = false;
            _confirmKey = null;
        }

        public static bool ContainsMouse(Vector2 guiPoint) => IsOpen && Rect.Contains(guiPoint);

        // ---- storage ----

        private static void Refresh()
        {
            var lists = new List<SavedItemList>();
            try
            {
                if (Directory.Exists(Folder))
                    foreach (var path in Directory.GetFiles(Folder, "*.json"))
                    {
                        var list = ReadHeader(path);
                        if (list != null) lists.Add(list);
                    }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not list {Folder}: {e.Message}");
            }
            _lists = lists.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (_selected != null) _selected = _lists.FirstOrDefault(l => l.Path == _selected.Path);
        }

        private static SavedItemList ReadHeader(string path)
        {
            try
            {
                var root = JToken.Parse(File.ReadAllText(path)) as JObject;
                if (!(root?["rules"] is JObject json)) return null;
                var rules = new ItemRules();
                rules.ReplaceWith(json);
                var name = PresetStore.CleanName(root.Value<string>("name"));
                if (name.Length == 0) name = System.IO.Path.GetFileNameWithoutExtension(path);
                return new SavedItemList
                {
                    Name = name,
                    Path = path,
                    Modified = File.GetLastWriteTime(path),
                    Summary = Describe(rules)
                };
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Skipping item list {path}: {e.Message}");
                return null;
            }
        }

        private static string Describe(ItemRules rules)
        {
            var parts = new List<string>();
            parts.Add(rules.HideAll ? Text.F(Text.ListSummaryHideAll, rules.Shown.Count()) : Text.F(Text.ListSummaryHidden, rules.BannedCount));
            parts.Add(Text.F(Text.ListSummaryAdded, rules.AddedCount));
            parts.Add(Text.F(Text.ListSummaryPrices, rules.Prices.Count));
            return string.Join(", ", parts);
        }

        private static string FileNameOf(string name)
        {
            var invalid = System.IO.Path.GetInvalidFileNameChars();
            var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
            var file = new string(chars).Trim().TrimEnd('.');
            return (file.Length == 0 ? "list" : file) + ".json";
        }

        private static void Export(string name)
        {
            name = PresetStore.CleanName(name);
            if (name.Length == 0)
            {
                Say(Text.ListNeedName, true);
                return;
            }
            var path = System.IO.Path.Combine(Folder, FileNameOf(name));
            if (File.Exists(path) && !Confirm("export:" + path.ToLowerInvariant()))
            {
                Say(Text.F(Text.ListOverwrite, name), true);
                return;
            }
            try
            {
                Directory.CreateDirectory(Folder);
                var root = new JObject
                {
                    ["name"] = name,
                    ["format"] = FormatVersion,
                    ["mod"] = Plugin.ModVersion,
                    ["rules"] = ItemRulesStore.Local.ToJson()
                };
                File.WriteAllText(path, root.ToString(Formatting.Indented));
                _name = string.Empty;
                GUI.FocusControl(null);
                Refresh();
                _selected = _lists.FirstOrDefault(l => l.Path == path);
                Say(Text.F(Text.ListExported, name), false);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not write {path}: {e.Message}");
                Say(Text.ListWriteError, true);
            }
        }

        private static void Import(SavedItemList list)
        {
            if (!Confirm("import:" + list.Path))
            {
                Say(Text.F(Text.ListImportConfirm, list.Name), true);
                return;
            }
            try
            {
                var root = JToken.Parse(File.ReadAllText(list.Path)) as JObject;
                if (!(root?["rules"] is JObject json)) throw new Exception("no rules in the file");
                ItemRulesStore.Local.ReplaceWith(json);
                ItemRulesStore.Save();
                Say(Text.F(Text.ListImported, list.Name), false);
                RuleEditor.Say(Text.F(Text.ListRulesReplaced, list.Name), false);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not import {list.Path}: {e.Message}");
                Say(Text.ListReadError, true);
            }
        }

        private static void Delete(SavedItemList list)
        {
            if (!Confirm("del:" + list.Path))
            {
                Say(Text.F(Text.ListDeleteConfirm, list.Name), true);
                return;
            }
            try
            {
                File.Delete(list.Path);
                if (_selected == list) _selected = null;
                Refresh();
                Say(Text.F(Text.ListDeleted, list.Name), false);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not delete {list.Path}: {e.Message}");
                Say(Text.ListDeleteError, true);
            }
        }

        // ---- window ----

        /// <summary>Drawn over the middle of the loadout window.</summary>
        public static void Draw(Rect main)
        {
            if (!IsOpen)
            {
                NameFocused = false;
                return;
            }
            float u = PixelSkin.Unit;
            float w = Mathf.Min(27.6f * u, Screen.width - 2f * u);
            float h = Mathf.Min(26f * u, Screen.height - 2f * u);
            Rect = new Rect(Mathf.Round(main.center.x - w / 2f), Mathf.Round(main.center.y - h / 2f), w, h);
            GUI.Window(WindowId, Rect, DrawWindow, GUIContent.none, PixelSkin.Window);
            GUI.BringWindowToFront(WindowId);
        }

        private static void DrawWindow(int id)
        {
            GUI.skin = PixelSkin.Skin;
            float u = PixelSkin.Unit;
            if (_confirmKey != null && Time.unscaledTime > _confirmUntil) _confirmKey = null;

            GUILayout.BeginVertical();
            GUILayout.BeginHorizontal(GUILayout.Height(u * 1.8f));
            PixelSkin.FitLabel(Text.ListsTitle, PixelSkin.Title, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("X", PixelSkin.SmallButton, GUILayout.Width(u * 1.6f), GUILayout.Height(u * 1.6f))) Close();
            GUILayout.EndHorizontal();

            // export row
            PixelSkin.FitLabel(Text.ExportAs, PixelSkin.Muted, GUILayout.ExpandWidth(true));
            GUILayout.BeginHorizontal(PixelSkin.Inset);
            GUI.SetNextControlName(NameControl);
            _name = GUILayout.TextField(_name ?? string.Empty, PresetStore.MaxNameLength, PixelSkin.Field,
                GUILayout.Height(u * 1.6f), GUILayout.ExpandWidth(true));
            var clean = PresetStore.CleanName(_name);
            var overwrite = clean.Length > 0 && File.Exists(System.IO.Path.Combine(Folder, FileNameOf(clean)));
            if (IconButton(GUILayoutUtility.GetRect(u * 1.6f, u * 1.6f, GUILayout.Width(u * 1.6f), GUILayout.Height(u * 1.6f)),
                    Icon.Save, clean.Length > 0, overwrite ? "export:" + System.IO.Path.Combine(Folder, FileNameOf(clean)).ToLowerInvariant() : null))
                Export(clean);
            GUILayout.EndHorizontal();

            // saved lists
            PixelSkin.FitLabel(Text.SavedLists, PixelSkin.Muted, GUILayout.ExpandWidth(true));
            float rowH = Mathf.Round(u * 2.6f);
            GUILayout.BeginVertical(PixelSkin.Panel, GUILayout.ExpandHeight(true));
            _scroll = GUILayout.BeginScrollView(_scroll, false, true, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            if (_lists.Count == 0)
            {
                GUILayout.Label(Text.NoLists, PixelSkin.Muted);
                GUILayout.Label(Text.NoListsHint, RuleEditor.Wrap(PixelSkin.Small));
            }
            else
            {
                var area = GUILayoutUtility.GetRect(10f, _lists.Count * rowH, GUILayout.ExpandWidth(true));
                for (int i = 0; i < _lists.Count; i++)
                    DrawRow(new Rect(area.x, area.y + i * rowH, area.width, rowH - 1f), _lists[i], u);
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            // actions
            var sel = _selected;
            float h = u * 1.8f;
            GUILayout.BeginHorizontal();
            if (IconButton(GUILayoutUtility.GetRect(u, h, GUILayout.ExpandWidth(true), GUILayout.Height(h)),
                    Icon.Load, sel != null, sel == null ? null : "import:" + sel.Path))
                Import(sel);
            GUILayout.Space(u * 0.2f);
            if (IconButton(GUILayoutUtility.GetRect(u, h, GUILayout.ExpandWidth(true), GUILayout.Height(h)),
                    Icon.Delete, sel != null, sel == null ? null : "del:" + sel.Path))
                Delete(sel);
            GUILayout.EndHorizontal();

            GUILayout.Label(Text.ListsNote, RuleEditor.Wrap(PixelSkin.Small));
            GUILayout.Label(_message ?? " ", _messageIsError ? PixelSkin.Danger : PixelSkin.Success, GUILayout.Height(u * 1.4f));
            GUILayout.EndVertical();

            NameFocused = GUI.GetNameOfFocusedControl() == NameControl;
        }

        private static void DrawRow(Rect row, SavedItemList list, float u)
        {
            bool selected = list == _selected;
            if (GUI.Button(row, GUIContent.none, PixelSkin.Row) && !selected)
            {
                _selected = list;
                _confirmKey = null;
            }
            if (selected && Event.current.type == EventType.Repaint) PixelSkin.TabActive.Draw(row, false, false, false, false);
            float pad = u * 0.3f;
            var top = new Rect(row.x + pad, row.y, row.width - pad * 2f, row.height * 0.55f);
            var bottom = new Rect(row.x + pad, row.y + row.height * 0.5f, row.width - pad * 2f, row.height * 0.5f);
            PixelSkin.MarqueeLabel(top, list.Name, selected ? PixelSkin.ItemNameAccent : PixelSkin.ItemName,
                "l:" + list.Path, row.Contains(Event.current.mousePosition));
            GUI.Label(bottom, list.Summary + ", " + list.Modified.ToString("yyyy-MM-dd"), PixelSkin.Small);
        }

        private static bool IconButton(Rect rect, Icon icon, bool enabled, string confirmKey)
        {
            var prev = GUI.enabled;
            GUI.enabled = prev && enabled;
            bool clicked = GUI.Button(rect, GUIContent.none, PixelSkin.SmallButton);
            GUI.enabled = prev;
            bool armed = confirmKey != null && confirmKey == _confirmKey;
            var color = !enabled ? new Color(1f, 1f, 1f, 0.35f) : armed ? PixelSkin.DangerColor : PixelSkin.TextColor;
            PixelIcons.Draw(rect, icon, color);
            return clicked && enabled;
        }

        private static bool Confirm(string key)
        {
            if (_confirmKey == key && Time.unscaledTime <= _confirmUntil)
            {
                _confirmKey = null;
                return true;
            }
            _confirmKey = key;
            _confirmUntil = Time.unscaledTime + ConfirmSeconds;
            return false;
        }

        private static void Say(string text, bool error)
        {
            _message = text;
            _messageIsError = error;
        }
    }
}
