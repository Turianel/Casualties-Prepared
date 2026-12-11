using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// IMGUI loadout window in the Together / game settings style (see PixelSkin):
    /// catalog with search and category tabs, selected list, budget bar, spawn button.
    /// Spawn is disabled while cost exceeds budget. The host re-validates everything anyway.
    /// </summary>
    internal static class LoadoutUI
    {
        private const int WindowId = 0x0CA59E9;
        private const string SearchControl = "casprep_search";
        private const string AllGroup = "All";

        public static bool IsOpen { get; private set; }
        /// <summary>A text field of the loadout window (search or preset name) has keyboard focus.</summary>
        public static bool IsSearchFocused => IsOpen &&
            (_searchFocused || PresetPanel.NameFocused || RuleEditor.PriceFocused || RulesLibrary.NameFocused);
        private static bool _searchFocused;
        private static bool _dropFocus; // a field focused before closing must not keep the keyboard
        private static int _prunedVersion = -1;

        private static readonly Dictionary<string, int> Selected = new Dictionary<string, int>();
        private static Rect _window;
        private static bool _placed;
        private static string _search = string.Empty;
        private static string _group = AllGroup;
        private static string _filterKey;
        private static List<CatalogEntry> _filtered = new List<CatalogEntry>();
        private static Vector2 _catalogScroll;
        private static Vector2 _selectedScroll;
        private static float _catalogViewHeight = 2000f;
        private static float _selectedViewHeight = 2000f;
        private static string _message;
        private static CatalogEntry _hovered;
        private static CatalogEntry _hoveredNext;

        /// <summary>True while game input should be ignored (typing in search or mouse over the window).</summary>
        public static bool BlocksGameInput
        {
            get
            {
                if (!IsOpen) return false;
                if (IsSearchFocused) return true;
                var mouse = Input.mousePosition;
                var point = new Vector2(mouse.x, Screen.height - mouse.y);
                return _window.Contains(point) || PresetPanel.ContainsMouse(point) || RulesLibrary.ContainsMouse(point);
            }
        }

        public static void Open()
        {
            IsOpen = true;
            _message = null;
            _filterKey = null; // rebuild filter (catalog may have loaded since)
        }

        /// <summary>Opens the window straight into the item list editor (sandbox, or no purchase available).</summary>
        public static void OpenEditor()
        {
            Open();
            if (!RuleEditor.Active) RuleEditor.Toggle();
        }

        public static void Close()
        {
            if (IsOpen) _dropFocus = true;
            IsOpen = false;
            RuleEditor.Close();
            _searchFocused = false;
            _hovered = _hoveredNext = null;
        }

        public static void ClearSelection() => Selected.Clear();

        public static bool HasSelection => Selected.Count > 0;

        public static Dictionary<string, int> SelectionSnapshot() => new Dictionary<string, int>(Selected);

        /// <summary>
        /// Replaces the selection with a preset. Items missing from the current list are skipped,
        /// amounts are cut to the per-item and total limits. Returns how many item types were skipped or cut.
        /// </summary>
        public static int LoadSelection(IEnumerable<KeyValuePair<string, int>> items)
        {
            Selected.Clear();
            int skipped = 0, total = 0;
            foreach (var pair in items)
            {
                if (pair.Value <= 0) continue;
                if (!LoadoutCatalog.TryGet(pair.Key, out _))
                {
                    skipped++;
                    continue;
                }
                int amount = Mathf.Min(pair.Value, LoadoutCatalog.MaxPerItem, LoadoutCatalog.MaxTotalItems - total);
                if (amount < pair.Value) skipped++;
                if (amount <= 0) continue;
                Selected[pair.Key] = amount;
                total += amount;
            }
            _message = null;
            return skipped;
        }

        public static void SetMessage(string message) => _message = message;

        public static void Draw()
        {
            if (_dropFocus)
            {
                // right after closing: Unity swallows the menu key while the hidden field has focus
                _dropFocus = false;
                _searchFocused = false;
                GUIUtility.keyboardControl = 0;
                GUI.UnfocusWindow();
            }
            if (!IsOpen) return;
            PixelSkin.Ensure();
            PlaceWindow();

            var prevSkin = GUI.skin;
            GUI.skin = PixelSkin.Skin;
            try
            {
                _window = GUI.Window(WindowId, _window, DrawWindow, GUIContent.none, PixelSkin.Window);
                _window = ClampToScreen(_window);
                PresetPanel.Draw(_window);
                RulesLibrary.Draw(_window);
            }
            finally
            {
                GUI.skin = prevSkin;
            }
        }

        private static void PlaceWindow()
        {
            float u = PixelSkin.Unit;
            float w = Mathf.Min(55f * u, Screen.width - 2f * u);
            float h = Mathf.Min(37f * u, Screen.height - 2f * u);
            if (!_placed || !Mathf.Approximately(_window.width, w) || !Mathf.Approximately(_window.height, h))
            {
                var centre = _placed ? _window.center : new Vector2(Screen.width / 2f, Screen.height / 2f);
                _window = new Rect(centre.x - w / 2f, centre.y - h / 2f, w, h);
                _placed = true;
            }
        }

        private static Rect ClampToScreen(Rect r)
        {
            r.x = Mathf.Clamp(r.x, 0f, Mathf.Max(0f, Screen.width - r.width));
            r.y = Mathf.Clamp(r.y, 0f, Mathf.Max(0f, Screen.height - r.height));
            return r;
        }

        private static void DrawWindow(int id)
        {
            GUI.skin = PixelSkin.Skin; // window callbacks run outside our Draw() scope
            float u = PixelSkin.Unit;
            int budget = LoadoutClient.Budget;
            float mult = LoadoutClient.Multiplier;
            long cost = TotalCost(mult);
            int count = Selected.Values.Sum();
            bool overBudget = cost > budget;
            if (Event.current.type == EventType.Layout)
            {
                _hovered = _hoveredNext;
                _hoveredNext = null;
            }

            GUILayout.BeginVertical();

            DrawTitleBar(u);
            DrawStatusStrip(u, mult);

            // ---- body: catalog | selection ----
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawCatalog(u, mult);
            GUILayout.Space(u * 0.4f);
            if (RuleEditor.Active) RuleEditor.DrawPanel(u, RightPanelWidth(u));
            else DrawSelection(u, mult, count);
            GUILayout.EndHorizontal();

            DrawDescription(u);
            if (RuleEditor.Active) RuleEditor.DrawFooter(u);
            else DrawFooter(u, budget, cost, count, overBudget);

            GUILayout.EndVertical();

            _searchFocused = GUI.GetNameOfFocusedControl() == SearchControl;
            GUI.DragWindow(new Rect(0, 0, 10000, u * 2.2f));
        }

        /// <summary>Inner width of the window (between its frame paddings).</summary>
        private static float InnerWidth => _window.width - PixelSkin.Window.padding.horizontal;

        /// <summary>Width left for the right panel next to the catalog (panel margins and the gap included).</summary>
        private static float RightPanelWidth(float u) =>
            Mathf.Max(u * 6f, InnerWidth - _window.width * 0.56f - u * 0.4f - PixelSkin.Panel.margin.horizontal * 2f - 2f);

        private static void DrawTitleBar(float u)
        {
            bool edit = RuleEditor.CanEdit;
            // buttons on the right: [EDIT] [PRESETS] [X] with their gaps
            float buttons = (edit ? u * 6f + u * 0.3f : 0f) + u * 6.5f + u * 0.3f + u * 1.6f + 6f * 4f;
            float free = Mathf.Max(u * 4f, InnerWidth - buttons);

            GUILayout.BeginHorizontal(GUILayout.Height(u * 1.8f));
            free -= PixelSkin.FitLabel(RuleEditor.Active ? Text.TitleItemList : Text.TitleSupplyDrop, PixelSkin.Title, free, GUILayout.ExpandHeight(true));
            if (!RuleEditor.Active && LoadoutClient.IsRepeat && free > u)
                free -= PixelSkin.FitLabel(Text.TagRepeat, PixelSkin.Accent, free, GUILayout.ExpandHeight(true));
            if (free > u) PixelSkin.FitLabel(Text.F(Text.ToggleHint, ModConfig.MenuKey.Value), PixelSkin.Muted, free, GUILayout.ExpandHeight(true));
            GUILayout.FlexibleSpace();
            if (edit)
            {
                if (PixelSkin.FitButton(RuleEditor.Active ? Text.EditClose : Text.EditOpen, RuleEditor.Active ? PixelSkin.TabActive : PixelSkin.SmallButton,
                        GUILayout.Width(u * 6f), GUILayout.Height(u * 1.6f)))
                {
                    RuleEditor.Toggle();
                    _filterKey = null;
                    _catalogScroll = Vector2.zero;
                }
                GUILayout.Space(u * 0.3f);
            }
            if (PixelSkin.FitButton(PresetPanel.IsOpen ? Text.PresetsClose : Text.PresetsOpen, PresetPanel.IsOpen ? PixelSkin.TabActive : PixelSkin.SmallButton,
                    GUILayout.Width(u * 6.5f), GUILayout.Height(u * 1.6f)))
                PresetPanel.Toggle();
            GUILayout.Space(u * 0.3f);
            if (GUILayout.Button("X", PixelSkin.SmallButton, GUILayout.Width(u * 1.6f), GUILayout.Height(u * 1.6f))) Close();
            GUILayout.EndHorizontal();
        }

        private static void DrawStatusStrip(float u, float mult)
        {
            GUILayout.BeginHorizontal(PixelSkin.Inset, GUILayout.Height(u * 1.7f));
            // only the warning may take the free space: the captions would spread over the strip otherwise
            var natural = GUILayout.ExpandWidth(false);

            GUILayout.Label(Text.Prices, PixelSkin.Muted, natural);
            GUILayout.Label("x" + mult.ToString("0.##", CultureInfo.InvariantCulture),
                Mathf.Approximately(mult, 1f) ? PixelSkin.Label : PixelSkin.Accent, natural);
            GUILayout.Space(u);

#if !STANDALONE // standalone has no time limit
            GUILayout.Label(Text.Time, PixelSkin.Muted, natural);
            if (LoadoutClient.HasTimeLimit)
            {
                var secs = LoadoutClient.RemainingSeconds;
                var t = TimeSpan.FromSeconds(secs);
                GUILayout.Label($"{(int)t.TotalMinutes:00}:{t.Seconds:00}",
                    secs < 20f ? PixelSkin.Danger : secs < 60f ? PixelSkin.Warning : PixelSkin.Label, natural);
            }
            else
            {
                GUILayout.Label(Text.NoLimit, PixelSkin.Label, natural);
            }
            GUILayout.Space(u);
#endif

            float frac = RangeFraction;
            GUILayout.Label(Text.Range, PixelSkin.Muted, natural);
            GUILayout.Label($"{LoadoutClient.Distance:0.0}/{LoadoutClient.MaxDistance:0}",
                frac > 0.85f ? PixelSkin.Danger : frac > RangeWarnFraction ? PixelSkin.Warning : PixelSkin.Label, natural);
            GUILayout.Space(u);

            if (frac > RangeWarnFraction) PixelSkin.FitLabel(Text.RangeWarning, PixelSkin.Danger, GUILayout.ExpandWidth(true));
            else GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        // ---- range warning ----

        private const float RangeWarnFraction = 0.5f;
        private const float RangeRearmFraction = 0.4f;
        private static bool _rangeWarned;

        private static float RangeFraction
        {
            get
            {
                float max = LoadoutClient.MaxDistance;
                return max > 0f ? LoadoutClient.Distance / max : 0f;
            }
        }

        /// <summary>
        /// Called every frame: past half of the allowed range, warn once with a game alert
        /// when the window is closed (an open window shows the warning in its status strip).
        /// </summary>
        public static void RangeTick()
        {
            if (!LoadoutClient.IsAvailable)
            {
                _rangeWarned = false;
                return;
            }
            float frac = RangeFraction;
            if (frac < RangeRearmFraction) _rangeWarned = false;
            else if (frac > RangeWarnFraction && !_rangeWarned)
            {
                _rangeWarned = true;
                if (!IsOpen && PlayerCamera.main != null)
                    PlayerCamera.main.DoAlert(Text.F(Text.RangeAlert, LoadoutClient.MaxDistance.ToString("0", System.Globalization.CultureInfo.InvariantCulture)));
            }
        }

        // ---- catalog ----

        private static void DrawCatalog(float u, float mult)
        {
            GUILayout.BeginVertical(PixelSkin.Panel, GUILayout.Width(_window.width * 0.56f), GUILayout.ExpandHeight(true));

            GUILayout.BeginHorizontal();
            PixelSkin.FitLabel(Text.Search, PixelSkin.Muted, _window.width * 0.2f, GUILayout.Height(u * 1.6f));
            GUI.SetNextControlName(SearchControl);
            _search = GUILayout.TextField(_search ?? string.Empty, 40, PixelSkin.Field, GUILayout.Height(u * 1.6f), GUILayout.ExpandWidth(true));
            if (GUILayout.Button("X", PixelSkin.SmallButton, GUILayout.Width(u * 1.6f), GUILayout.Height(u * 1.6f)))
            {
                _search = string.Empty;
                GUI.FocusControl(null);
            }
            GUILayout.EndHorizontal();

            DrawGroupTabs(u);
            RefreshFilter();

            float rowH = Mathf.Round(u * 1.7f);
            _catalogScroll = GUILayout.BeginScrollView(_catalogScroll, false, true, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            if (_filtered.Count == 0)
            {
                GUILayout.Label(!LoadoutCatalog.IsLoaded ? Text.Loading
                    : !RuleEditor.Active && LoadoutCatalog.Entries.Count == 0 ? Text.NothingToChoose
                    : Text.NoItemsFound, RuleEditor.Wrap(PixelSkin.Muted));
            }
            else
            {
                var area = GUILayoutUtility.GetRect(10f, _filtered.Count * rowH, GUILayout.ExpandWidth(true));
                for (int i = 0; i < _filtered.Count; i++)
                {
                    var row = new Rect(area.x, area.y + i * rowH, area.width, rowH - 1f);
                    // only rows in view (the list can hold a few hundred items)
                    if (row.yMax < _catalogScroll.y || row.y > _catalogScroll.y + _catalogViewHeight) continue;
                    if (row.Contains(Event.current.mousePosition)) _hoveredNext = _filtered[i];
                    if (RuleEditor.Active) RuleEditor.DrawCatalogRow(row, _filtered[i], mult, u);
                    else DrawCatalogRow(row, _filtered[i], mult, u);
                }
            }
            GUILayout.EndScrollView();
            if (Event.current.type == EventType.Repaint) _catalogViewHeight = GUILayoutUtility.GetLastRect().height;

            GUILayout.Label(RuleEditor.Active ? Text.EditHint : Text.BuyHint, PixelSkin.Small);
            GUILayout.EndVertical();
        }

        private static void DrawGroupTabs(float u)
        {
            var groups = RuleEditor.Active ? RuleEditor.Groups.ToList() : LoadoutCatalog.Groups.ToList();
            if (groups.Count == 0) return;
            var labels = new List<string> { AllGroup };
            labels.AddRange(groups);
            if (!labels.Contains(_group)) _group = AllGroup;

            int perRow = Mathf.Clamp(Mathf.FloorToInt(_window.width * 0.56f / (u * 5.2f)), 3, labels.Count);
            for (int start = 0; start < labels.Count; start += perRow)
            {
                GUILayout.BeginHorizontal();
                for (int i = start; i < start + perRow; i++)
                {
                    if (i >= labels.Count)
                    {
                        // keep cell widths equal on the last row
                        GUILayout.Label(GUIContent.none, PixelSkin.TabFiller, GUILayout.Height(u * 1.3f));
                        continue;
                    }
                    bool active = labels[i] == _group;
                    if (PixelSkin.FitButton(GroupLabel(labels[i]), active ? PixelSkin.TabActive : PixelSkin.Tab, GUILayout.Height(u * 1.3f)) && !active)
                    {
                        _group = labels[i];
                        _catalogScroll = Vector2.zero;
                    }
                }
                GUILayout.EndHorizontal();
            }
        }

        /// <summary>Translated tab caption (group ids stay English).</summary>
        private static string GroupLabel(string group) =>
            group == AllGroup ? Text.GroupAll : group == RuleEditor.NotSoldGroup ? Text.GroupNotSold : Text.Group(group);

        private static void DrawCatalogRow(Rect row, CatalogEntry entry, float mult, float u)
        {
            Selected.TryGetValue(entry.Id, out var inCart);
            if (GUI.Button(row, GUIContent.none, PixelSkin.Row))
                Add(entry.Id, Event.current.shift ? 5 : 1);
            if (row.Contains(Event.current.mousePosition)) _hoveredNext = entry;

            float pad = u * 0.3f;
            var icon = new Rect(row.x + pad, row.y + 2f, row.height - 4f, row.height - 4f);
            PixelSkin.DrawSprite(icon, entry.Icon);

            float priceW = u * 4.5f;
            var name = new Rect(icon.xMax + pad, row.y, row.width - icon.width - priceW - pad * 4f, row.height);
            PixelSkin.MarqueeLabel(name, entry.Name, inCart > 0 ? PixelSkin.ItemNameAccent : PixelSkin.ItemName,
                "c:" + entry.Id, row.Contains(Event.current.mousePosition));
            var price = new Rect(row.xMax - priceW - pad, row.y, priceW, row.height);
            GUI.Label(price, UnitPrice(entry, mult), PixelSkin.ItemPrice);
        }

        // ---- selection ----

        private static void DrawSelection(float u, float mult, int count)
        {
            GUILayout.BeginVertical(PixelSkin.Panel, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.BeginHorizontal();
            string counter = count + " / " + LoadoutCatalog.MaxTotalItems;
            float headerFree = RightPanelWidth(u) - PixelSkin.Panel.padding.horizontal - u * 4.5f - PixelSkin.TextWidth(PixelSkin.Label, counter) - 16f;
            PixelSkin.FitLabel(Text.SelectedHeader, PixelSkin.Muted, headerFree, GUILayout.Height(u * 1.6f));
            GUILayout.Label(counter, PixelSkin.Label, GUILayout.Height(u * 1.6f));
            GUILayout.FlexibleSpace();
            var prev = GUI.enabled;
            GUI.enabled = prev && Selected.Count > 0;
            if (PixelSkin.FitButton(Text.Clear, PixelSkin.SmallButton, GUILayout.Width(u * 4.5f), GUILayout.Height(u * 1.6f))) Selected.Clear();
            GUI.enabled = prev;
            GUILayout.EndHorizontal();

            float rowH = Mathf.Round(u * 1.7f);
            _selectedScroll = GUILayout.BeginScrollView(_selectedScroll, false, true, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            if (Selected.Count == 0)
            {
                GUILayout.Label(Text.NothingSelected, PixelSkin.Muted);
                GUILayout.Label(Text.PickHint, RuleEditor.Wrap(PixelSkin.Small));
            }
            else
            {
                var lines = Selected.ToList();
                var area = GUILayoutUtility.GetRect(10f, lines.Count * rowH, GUILayout.ExpandWidth(true));
                for (int i = 0; i < lines.Count; i++)
                {
                    if (!LoadoutCatalog.TryGet(lines[i].Key, out var entry)) continue;
                    var row = new Rect(area.x, area.y + i * rowH, area.width, rowH - 1f);
                    if (row.yMax < _selectedScroll.y || row.y > _selectedScroll.y + _selectedViewHeight) continue;
                    DrawSelectedRow(row, entry, lines[i].Value, mult, u);
                }
            }
            GUILayout.EndScrollView();
            if (Event.current.type == EventType.Repaint) _selectedViewHeight = GUILayoutUtility.GetLastRect().height;
            GUILayout.EndVertical();
        }

        private static void DrawSelectedRow(Rect row, CatalogEntry entry, int amount, float mult, float u)
        {
            bool hovered = row.Contains(Event.current.mousePosition);
            if (hovered) _hoveredNext = entry;
            float pad = u * 0.3f;
            float btn = row.height - 2f;

            var plus = new Rect(row.xMax - btn, row.y + 1f, btn, btn);
            var minus = new Rect(plus.x - btn - 2f, row.y + 1f, btn, btn);
            if (GUI.Button(plus, "+", PixelSkin.SmallButton)) Add(entry.Id, Event.current.shift ? 5 : 1);
            if (GUI.Button(minus, "-", PixelSkin.SmallButton)) Add(entry.Id, Event.current.shift ? -5 : -1);

            // fixed columns on the right: [count][price][-][+], sized for "x50" and "9999"
            EnsureCountStyle();
            float priceW = PixelSkin.ItemPrice.CalcSize(new GUIContent("9999")).x;
            var price = new Rect(minus.x - priceW - pad, row.y, priceW, row.height);
            GUI.Label(price, LoadoutCatalog.PriceOf(entry, mult, amount).ToString(), PixelSkin.ItemPrice);

            float countW = _countStyle.CalcSize(new GUIContent("x" + LoadoutCatalog.MaxPerItem)).x;
            var count = new Rect(price.x - countW, row.y, countW, row.height);
            if (amount > 1) GUI.Label(count, "x" + amount, _countStyle);

            var icon = new Rect(row.x + pad, row.y + 2f, row.height - 4f, row.height - 4f);
            PixelSkin.DrawSprite(icon, entry.Icon);
            var name = new Rect(icon.xMax + pad, row.y, count.x - icon.xMax - pad * 2f, row.height);
            PixelSkin.MarqueeLabel(name, entry.Name, PixelSkin.ItemName, "s:" + entry.Id, hovered);
        }

        private static GUIStyle _countStyle, _countSource;

        /// <summary>Accent item font, right-aligned (sits next to the price).</summary>
        private static void EnsureCountStyle()
        {
            if (_countStyle != null && _countSource == PixelSkin.ItemNameAccent) return;
            _countSource = PixelSkin.ItemNameAccent;
            _countStyle = new GUIStyle(_countSource) { alignment = TextAnchor.MiddleRight };
        }

        // ---- footer ----

        private static void DrawDescription(float u)
        {
            var text = _hovered == null ? " " :
                string.IsNullOrEmpty(_hovered.Description) ? _hovered.Name : _hovered.Name + ": " + _hovered.Description;
            GUILayout.BeginVertical(GUILayout.Height(u * 3.6f));
            if (!string.IsNullOrEmpty(_message)) GUILayout.Label(_message, PixelSkin.Danger);
            GUILayout.Label(text, PixelSkin.Small, GUILayout.ExpandHeight(true));
            GUILayout.EndVertical();
        }

        private static void DrawFooter(float u, int budget, long cost, int count, bool overBudget)
        {
            GUILayout.BeginHorizontal(PixelSkin.Inset, GUILayout.Height(u * 3.5f));

            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.BeginHorizontal();
            GUILayout.Label(Text.Budget, PixelSkin.Muted);
            GUILayout.Label(budget.ToString(), PixelSkin.Label);
            GUILayout.Space(u);
            GUILayout.Label(Text.Cost, PixelSkin.Muted);
            GUILayout.Label(cost.ToString(), overBudget ? PixelSkin.Danger : PixelSkin.Label);
            GUILayout.Space(u);
            GUILayout.Label(overBudget ? Text.OverBudget : Text.Left, overBudget ? PixelSkin.Danger : PixelSkin.Muted);
            if (!overBudget) GUILayout.Label((budget - cost).ToString(), PixelSkin.Success);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            var bar = GUILayoutUtility.GetRect(10f, u * 0.9f, GUILayout.ExpandWidth(true));
            PixelSkin.DrawBar(bar, budget > 0 ? cost / (float)budget : (cost > 0 ? 1f : 0f), overBudget);
            GUILayout.EndVertical();

            GUILayout.Space(u * 0.5f);
            bool canSpawn = LoadoutClient.IsAvailable && !LoadoutClient.BuyInFlight && count > 0 && !overBudget;
            var prev = GUI.enabled;
            GUI.enabled = prev && canSpawn;
            if (PixelSkin.FitButton(LoadoutClient.BuyInFlight ? Text.Spawning : Text.Spawn, PixelSkin.BigButton,
                    GUILayout.Width(u * 8f), GUILayout.ExpandHeight(true)))
            {
                _message = null;
                LoadoutClient.Buy(new Dictionary<string, int>(Selected));
            }
            GUI.enabled = prev;
            GUILayout.EndHorizontal();
        }

        // ---- logic ----

        private static void Add(string id, int delta)
        {
            Selected.TryGetValue(id, out var current);
            int total = Selected.Values.Sum();
            if (delta > 0)
            {
                delta = Mathf.Min(delta, LoadoutCatalog.MaxPerItem - current, LoadoutCatalog.MaxTotalItems - total);
                if (delta <= 0) return;
            }
            current += delta;
            if (current <= 0) Selected.Remove(id);
            else Selected[id] = current;
        }

        private static long TotalCost(float mult)
        {
            long cost = 0;
            foreach (var pair in Selected)
                if (LoadoutCatalog.TryGet(pair.Key, out var entry))
                    cost += LoadoutCatalog.PriceOf(entry, mult, pair.Value);
            return cost;
        }

        /// <summary>Whole numbers for normal items, decimals for loose rounds (line total is rounded up once).</summary>
        internal static string UnitPrice(CatalogEntry entry, float mult)
        {
            var unit = entry.BaseValue * Mathf.Max(0f, mult);
            return Mathf.Approximately(unit, Mathf.Round(unit))
                ? Mathf.RoundToInt(unit).ToString()
                : unit.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static void RefreshFilter()
        {
            var entries = LoadoutCatalog.Entries;
            if (_prunedVersion != LoadoutCatalog.Version && LoadoutCatalog.IsLoaded)
            {
                // the host hid or removed items: drop them from the selection
                _prunedVersion = LoadoutCatalog.Version;
                foreach (var id in Selected.Keys.ToList())
                    if (!LoadoutCatalog.TryGet(id, out _)) Selected.Remove(id);
            }
            bool edit = RuleEditor.Active;
            var key = _group + "\n" + _search + "\n" + entries.Count + "\n" + LoadoutCatalog.Version + "\n" +
                      (edit ? "edit:" + RuleEditor.ListStamp : "buy");
            if (_filterKey == key) return;
            _filterKey = key;
            var query = (_search ?? string.Empty).Trim();
            var source = edit ? RuleEditor.EntriesOf(_group, AllGroup) : LoadoutCatalog.Entries.Where(e => _group == AllGroup || e.Group == _group);
            _filtered = source
                .Where(e => query.Length == 0 ||
                            e.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            e.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            e.Group.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
        }
    }

    /// <summary>Stops the character from reacting to keys/clicks aimed at the loadout window.</summary>
    [HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.HandleInput))]
    internal static class PlayerCamera_HandleInput_LoadoutPatch
    {
        private static bool Prefix() => !LoadoutUI.BlocksGameInput;
    }
}
