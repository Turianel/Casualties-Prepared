using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
#if !STANDALONE
using Together;
#endif
using Icon = CasPrepared.PixelIcons.Icon;

namespace CasPrepared
{
    /// <summary>
    /// Edit mode of the loadout window: hide / show items, custom prices, items traders do not sell,
    /// hide everything / show everything, import / export (RulesLibrary).
    /// Available to the multiplayer host with sv_cheats on, and in single player in the sandbox
    /// or in a run where cheats were used. Hidden items stay in the list here, greyed out.
    /// Every change is saved to the rules file right away (multiplayer clients get it with the next status).
    /// </summary>
    internal static class RuleEditor
    {
        public const string NotSoldGroup = "Not sold";
        private const string PriceControl = "casprep_rule_price";
        private const float ConfirmSeconds = 3f;

        public static bool Active { get; private set; }
        public static bool PriceFocused { get; private set; }

        private static string _targetId;
        private static string _priceText = string.Empty;
        private static string _priceFor;
        private static string _message;
        private static bool _messageIsError;
        private static string _confirmKey;
        private static float _confirmUntil;

        // game items that are not on the list ("Not sold" tab)
        private static List<CatalogEntry> _unlisted = new List<CatalogEntry>();
        private static string _unlistedStamp;

        // ---- access ----

        public static bool InSandbox =>
            TutorialHandler.main != null && TutorialHandler.main.activeCourse is SandboxCourse;

        public static bool CanEdit
        {
            get
            {
                if (RunRules.Active) return false;
#if STANDALONE
                if (InSandbox) return true;
                return WorldGeneration.world != null && SteamManager.disableAchievements;
#else
                if (Net.IsRunning) return Net.IsServer && Multiplayer.rules.sv_cheats;
                return InSandbox;
#endif
            }
        }

        /// <summary>Why the edit button is off (shown as its tooltip line).</summary>
        public static string LockedReason
        {
            get
            {
                if (RunRules.Active) return Text.SettingsLockedRules;
#if STANDALONE
                return Text.EditorLockedSolo;
#else
                if (Net.IsRunning && !Net.IsServer) return Text.EditorLockedClient;
                return Text.EditorLockedHost;
#endif
            }
        }

        public static void Toggle()
        {
            if (Active)
            {
                Close();
                return;
            }
            if (!CanEdit) return;
            Active = true;
            _message = null;
            _confirmKey = null;
        }

        public static void Close()
        {
            Active = false;
            PriceFocused = false;
            _confirmKey = null;
            RulesLibrary.Close();
        }

        /// <summary>
        /// Every frame. Leaves edit mode when access is gone (sv_cheats turned off).
        /// In the sandbox there is no purchase, so the menu key opens the window straight into the editor.
        /// </summary>
        public static void Tick()
        {
            if (Active && !CanEdit) Close();
            if (!InSandbox || !MenuKey.Consume()) return;
            if (LoadoutUI.IsOpen) LoadoutUI.Close();
            else LoadoutUI.OpenEditor();
        }

        // ---- list ----

        /// <summary>Changes whenever the edit view's list changes (filter cache key).</summary>
        public static string ListStamp => LoadoutCatalog.Version + ":" + RefreshUnlisted();

        public static IEnumerable<string> Groups =>
            LoadoutCatalog.AllGroups.Concat(new[] { NotSoldGroup });

        public static IEnumerable<CatalogEntry> EntriesOf(string group, string allGroup)
        {
            if (group == NotSoldGroup)
            {
                RefreshUnlisted();
                return _unlisted;
            }
            var all = LoadoutCatalog.AllEntries;
            return group == allGroup ? all : all.Where(e => e.Group == group);
        }

        private static string RefreshUnlisted()
        {
            if (!LoadoutCatalog.IsLoaded) return "-";
            var stamp = (Item.GlobalItems?.Count ?? 0) + ":" + ItemRulesStore.Local.Revision;
            if (_unlistedStamp == stamp) return stamp;
            _unlistedStamp = stamp;
            var listed = new HashSet<string>(LoadoutCatalog.AllEntries.Select(e => e.Id));
            _unlisted = LoadoutCatalog.AllItemIds
                .Where(id => !listed.Contains(id) && !ItemRulesStore.Local.IsAdded(id) && LoadoutCatalog.IsSpawnable(id))
                .Select(id => new CatalogEntry
                {
                    Id = id,
                    Name = LoadoutCatalog.NameOf(id),
                    Group = NotSoldGroup,
                    Description = Item.GlobalItems[id]?.description ?? string.Empty,
                    BaseValue = LoadoutCatalog.TraderValueOf(id),
                    VanillaValue = LoadoutCatalog.TraderValueOf(id),
                    Hidden = true,
                    NotListed = true
                })
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return stamp;
        }

        private static CatalogEntry Target
        {
            get
            {
                if (_targetId == null) return null;
                if (LoadoutCatalog.TryGetAny(_targetId, out var e)) return e;
                RefreshUnlisted();
                return _unlisted.FirstOrDefault(x => x.Id == _targetId);
            }
        }

        // ---- drawing ----

        /// <summary>Catalog row in edit mode: click selects the item, the eye on the right hides / shows it.</summary>
        public static void DrawCatalogRow(Rect row, CatalogEntry entry, float mult, float u)
        {
            bool selected = entry.Id == _targetId;
            float btn = row.height - 2f;
            var eye = new Rect(row.xMax - btn, row.y + 1f, btn, btn);
            var body = new Rect(row.x, row.y, row.width - btn - 2f, row.height);

            if (GUI.Button(body, GUIContent.none, PixelSkin.Row)) Select(entry);
            if (selected && Event.current.type == EventType.Repaint) PixelSkin.TabActive.Draw(body, false, false, false, false);

            var icon = entry.NotListed ? Icon.Plus : entry.Hidden ? Icon.EyeOff : Icon.Eye;
            if (GUI.Button(eye, GUIContent.none, PixelSkin.SmallButton))
            {
                if (entry.NotListed) Add(entry);
                else SetHidden(entry, !entry.Hidden);
            }
            PixelIcons.Draw(eye, icon, entry.Hidden && !entry.NotListed ? PixelSkin.DangerColor : PixelSkin.TextColor);

            var prevColor = GUI.color;
            if (entry.Hidden) GUI.color = new Color(1f, 1f, 1f, 0.45f);
            float pad = u * 0.3f;
            var iconRect = new Rect(body.x + pad, body.y + 2f, body.height - 4f, body.height - 4f);
            PixelSkin.DrawSprite(iconRect, entry.Icon);
            float priceW = u * 4.5f;
            var name = new Rect(iconRect.xMax + pad, body.y, body.width - iconRect.width - priceW - pad * 4f, body.height);
            PixelSkin.MarqueeLabel(name, entry.Name, entry.CustomPrice || entry.Extra ? PixelSkin.ItemNameAccent : PixelSkin.ItemName,
                "e:" + entry.Id, row.Contains(Event.current.mousePosition));
            var price = new Rect(body.xMax - priceW - pad, body.y, priceW, body.height);
            GUI.Label(price, entry.NotListed && entry.BaseValue <= 0f ? "-" : LoadoutUI.UnitPrice(entry, mult), PixelSkin.ItemPrice);
            GUI.color = prevColor;
        }

        /// <summary>Right panel in edit mode (replaces the selection list).</summary>
        public static void DrawPanel(float u, float maxWidth)
        {
            if (_confirmKey != null && Time.unscaledTime > _confirmUntil) _confirmKey = null;
            var rules = ItemRulesStore.Local;

            // fixed width: long texts wrap instead of pushing the panel out of the window
            GUILayout.BeginVertical(PixelSkin.Panel, GUILayout.Width(maxWidth), GUILayout.ExpandHeight(true));
            float inner = maxWidth - PixelSkin.Panel.padding.horizontal;
            GUILayout.BeginHorizontal(GUILayout.Width(inner));
            string shown = Text.F(Text.ShownCount, LoadoutCatalog.Entries.Count, LoadoutCatalog.AllEntries.Count);
            float countW = PixelSkin.FitLabel(shown, PixelSkin.Label, inner * 0.5f, GUILayout.Height(u * 1.6f));
            PixelSkin.FitLabel(Text.RulesHeader, PixelSkin.Muted, inner - countW - 4f, GUILayout.Height(u * 1.6f));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (rules.HideAll) GUILayout.Label(Text.HideAllMode, Wrap(SmallColored(PixelSkin.WarningColor)));

            var target = Target;
            if (target == null)
            {
                GUILayout.Label(Text.ClickToPrice, Wrap(PixelSkin.Muted));
                GUILayout.Label(Text.F(Text.EyeHint, Text.GroupNotSold), Wrap(PixelSkin.Small));
            }
            else
            {
                DrawTarget(u, inner, target, rules);
            }

            GUILayout.FlexibleSpace();

            float h = u * 1.7f;
            GUILayout.BeginHorizontal(GUILayout.Width(inner));
            if (Button(Text.HideAll, "hideall", h)) HideAll();
            GUILayout.Space(u * 0.2f);
            if (Button(Text.ShowAll, "showall", h)) ShowAll();
            GUILayout.EndHorizontal();
            GUILayout.Space(u * 0.2f);
            if (PixelSkin.FitButton(RulesLibrary.IsOpen ? Text.ImportExportClose : Text.ImportExportOpen,
                    RulesLibrary.IsOpen ? PixelSkin.TabActive : PixelSkin.SmallButton, GUILayout.Width(inner), GUILayout.Height(h)))
                RulesLibrary.Toggle();

            GUILayout.Label(_message ?? " ", SmallColored(_messageIsError ? PixelSkin.DangerColor : PixelSkin.SuccessColor), GUILayout.Height(u * 2.2f));
            GUILayout.EndVertical();
            PriceFocused = GUI.GetNameOfFocusedControl() == PriceControl;
        }

        private static void DrawTarget(float u, float inner, CatalogEntry target, ItemRules rules)
        {
            GUILayout.BeginHorizontal(PixelSkin.Inset, GUILayout.Width(inner - PixelSkin.Inset.margin.horizontal));
            var iconRect = GUILayoutUtility.GetRect(u * 2.2f, u * 2.2f, GUILayout.Width(u * 2.2f), GUILayout.Height(u * 2.2f));
            PixelSkin.DrawSprite(iconRect, target.Icon);
            GUILayout.BeginVertical();
            GUILayout.Label(target.Name, Wrap(PixelSkin.Label));
            GUILayout.Label(target.Id, Wrap(PixelSkin.Small));
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            string state = target.NotListed ? Text.StateNotListed
                : target.Hidden ? Text.StateHidden
                : target.Extra ? Text.StateAdded
                : Text.StateListed;
            GUILayout.Label(state, Wrap(target.Hidden ? PixelSkin.Warning : PixelSkin.Muted));
            GUILayout.Label(target.VanillaValue > 0f ? Text.F(Text.TraderPrice, Num(target.VanillaValue)) : Text.NotSoldByTraders, Wrap(PixelSkin.Small));

            if (_priceFor != target.Id)
            {
                _priceFor = target.Id;
                _priceText = rules.TryGetPrice(target.Id, out var custom) ? Num(custom) : string.Empty;
            }

            float h = u * 1.6f;
            // [PRICE][field][SET][RESET]: the caption is as wide as its text, the field sits right next to it
            GUILayout.BeginHorizontal(GUILayout.Width(inner));
            float labelW = PixelSkin.FitLabel(Text.Price, PixelSkin.Muted, inner * 0.3f, GUILayout.Height(h));
            float rest = inner - labelW;
            GUI.SetNextControlName(PriceControl);
            _priceText = GUILayout.TextField(_priceText ?? string.Empty, 10, PixelSkin.Field, GUILayout.Height(h), GUILayout.Width(Mathf.Max(u * 3f, rest * 0.4f)));
            if (PixelSkin.FitButton(Text.Set, PixelSkin.SmallButton, GUILayout.Height(h), GUILayout.ExpandWidth(true))) SetPrice(target);
            var prev = GUI.enabled;
            GUI.enabled = prev && rules.TryGetPrice(target.Id, out _) && !target.NotListed;
            if (PixelSkin.FitButton(Text.Reset, PixelSkin.SmallButton, GUILayout.Height(h), GUILayout.ExpandWidth(true))) ResetPrice(target);
            GUI.enabled = prev;
            GUILayout.EndHorizontal();
            GUILayout.Label(Text.F(Text.PriceNote, Num(ModConfig.PriceMultiplier.Value)), Wrap(PixelSkin.Small));

            // hide / show is the eye in the row; only actions without a row button here
            if (target.NotListed)
            {
                if (PixelSkin.FitButton(Text.AddToList, PixelSkin.SmallButton, GUILayout.Width(inner), GUILayout.Height(h))) Add(target);
            }
            else if (target.Extra)
            {
                if (Button(Text.RemoveFromList, "remove:" + target.Id, h, GUILayout.Width(inner))) Remove(target);
            }
        }

        /// <summary>Footer in edit mode.</summary>
        public static void DrawFooter(float u)
        {
            GUILayout.BeginHorizontal(PixelSkin.Inset, GUILayout.Height(u * 3.5f));
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            PixelSkin.FitLabel(Text.EditorFooter, PixelSkin.Accent, GUILayout.ExpandWidth(true));
#if STANDALONE
            GUILayout.Label(Text.SavedRightAway, RuleEditor.Wrap(PixelSkin.Small));
#else
            GUILayout.Label(Text.SavedRightAwayHost, RuleEditor.Wrap(PixelSkin.Small));
#endif
            GUILayout.EndVertical();
            GUILayout.Space(u * 0.5f);
            if (PixelSkin.FitButton(Text.Done, PixelSkin.BigButton, GUILayout.Width(u * 8f), GUILayout.ExpandHeight(true))) Close();
            GUILayout.EndHorizontal();
        }

        // ---- actions ----

        private static void Select(CatalogEntry entry)
        {
            _targetId = entry.Id;
            _priceFor = null;
            _confirmKey = null;
            GUI.FocusControl(null);
        }

        private static void SetHidden(CatalogEntry entry, bool hidden)
        {
            Apply(() => ItemRulesStore.Local.SetHidden(entry.Id, hidden),
                Text.F(hidden ? Text.MsgHidden : Text.MsgShown, entry.Name));
        }

        private static void Add(CatalogEntry entry)
        {
            Select(entry);
            if (!ParsePrice(out var price, allowEmpty: entry.VanillaValue > 0f)) return;
            Apply(() =>
            {
                var rules = ItemRulesStore.Local;
                bool changed = rules.Add(entry.Id);
                if (price.HasValue) rules.SetPrice(entry.Id, price.Value);
                return changed;
            }, Text.F(Text.MsgAdded, entry.Name));
        }

        private static void SetPrice(CatalogEntry entry)
        {
            if (entry.NotListed)
            {
                Add(entry);
                return;
            }
            if (!ParsePrice(out var price, allowEmpty: false)) return;
            Apply(() =>
            {
                ItemRulesStore.Local.SetPrice(entry.Id, price.Value);
                return true;
            }, Text.F(Text.MsgPrice, entry.Name, Num(price.Value)));
            GUI.FocusControl(null);
        }

        private static void ResetPrice(CatalogEntry entry)
        {
            _priceFor = null;
            Apply(() => ItemRulesStore.Local.ResetPrice(entry.Id), Text.F(Text.MsgPriceReset, entry.Name));
        }

        private static void Remove(CatalogEntry entry)
        {
            if (!Confirm("remove:" + entry.Id))
            {
                Say(Text.MsgRemoveConfirm, true);
                return;
            }
            Apply(() => ItemRulesStore.Local.Remove(entry.Id), Text.F(Text.MsgRemoved, entry.Name));
        }

        private static void HideAll()
        {
            if (!Confirm("hideall"))
            {
                Say(Text.MsgHideAllConfirm, true);
                return;
            }
            Apply(() =>
            {
                ItemRulesStore.Local.HideEverything();
                return true;
            }, Text.MsgHiddenAll);
        }

        private static void ShowAll()
        {
            if (!Confirm("showall"))
            {
                Say(Text.MsgShowAllConfirm, true);
                return;
            }
            Apply(() =>
            {
                ItemRulesStore.Local.ShowEverything();
                return true;
            }, Text.MsgShownAll);
        }

        private static void Apply(Func<bool> change, string done)
        {
            try
            {
                if (!change()) return;
                ItemRulesStore.Save();
                Say(done, false);
            }
            catch (Exception e)
            {
                Say(e.Message, true);
            }
        }

        private static bool ParsePrice(out float? price, bool allowEmpty)
        {
            price = null;
            var text = (_priceText ?? string.Empty).Trim().Replace(',', '.');
            if (text.Length == 0)
            {
                if (allowEmpty) return true;
                Say(Text.MsgTypePrice, true);
                return false;
            }
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !ItemRules.IsValidPrice(value))
            {
                Say(Text.F(Text.MsgPriceRange, ItemRules.MaxPrice.ToString("0", CultureInfo.InvariantCulture)), true);
                return false;
            }
            price = value;
            return true;
        }

        private static bool Button(string text, string confirmKey, float height, GUILayoutOption width = null)
        {
            bool armed = _confirmKey == confirmKey;
            var style = armed ? PixelSkin.TabActive : PixelSkin.SmallButton;
            return width != null
                ? PixelSkin.FitButton(text, style, width, GUILayout.Height(height))
                : PixelSkin.FitButton(text, style, GUILayout.Height(height), GUILayout.ExpandWidth(true));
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

        internal static void Say(string text, bool error)
        {
            _message = text;
            _messageIsError = error;
        }

        private static string Num(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private static readonly Dictionary<GUIStyle, GUIStyle> Wrapped = new Dictionary<GUIStyle, GUIStyle>();

        /// <summary>Word-wrapping copy of a skin style (rebuilt with the skin).</summary>
        private static readonly Dictionary<Color, GUIStyle> SmallByColor = new Dictionary<Color, GUIStyle>();
        private static GUIStyle _smallSource;

        /// <summary>Small wrapping text in a colour (status messages: smaller than the normal coloured labels).</summary>
        private static GUIStyle SmallColored(Color color)
        {
            if (_smallSource != PixelSkin.Small)
            {
                _smallSource = PixelSkin.Small;
                SmallByColor.Clear();
            }
            if (SmallByColor.TryGetValue(color, out var style)) return style;
            style = new GUIStyle(PixelSkin.Small) { wordWrap = true };
            style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = color;
            SmallByColor[color] = style;
            return style;
        }

        internal static GUIStyle Wrap(GUIStyle style)
        {
            if (Wrapped.TryGetValue(style, out var wrapped)) return wrapped;
            if (Wrapped.Count > 64) Wrapped.Clear(); // the skin was rebuilt: drop copies of old styles
            wrapped = new GUIStyle(style) { wordWrap = true };
            Wrapped[style] = wrapped;
            return wrapped;
        }
    }
}
