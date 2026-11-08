// AoQ Mod Manager v2: list rows (WP2, spec 3.4): click an item to select it, its actions appear
// under it, click it again to deselect. Items are re-enumerated while visible and matched with Equals. The list is
// expanded into sub rows (title, items, actions) so long lists stay virtualized like any page.
// Names: title <prefix><Label>, items <prefix>Item_<describe>, actions <prefix>Act_<Label>.
using System;
using System.Collections;
using System.Collections.Generic;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class ListFactory : IWidgetFactory, IRowExpander
    {
        public string PoolKey => "list";
        public int Priority => 0;
        public bool Handles(EntryDef e) => e != null && e.Kind == EntryKind.List && e.List != null;
        public IWidget Create(RectTransform parent, WidgetContext ctx) => new ListRowWidget().Create(parent, true, Theme.ItemColor);
        public float MeasureMm(EntryDef e, float widthMm) => Theme.RowH;

        public void Expand(EntryDef e, WidgetContext ctx, List<RowItem> into)
        {
            var L = e.List;
            string prefix = ctx?.NamePrefix ?? MenuDef.DefaultNamePrefix;
            string rowName = Naming.Row(prefix, e);
            string baseKey = "list:" + rowName;
            if (!string.IsNullOrEmpty(e.Label))
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = 0, SubKind = "title", Text = e.Label, Name = rowName, Key = baseKey + ":title", H = Theme.HeaderH });
            int count = 0, shown = 0;
            bool foundSel = false;
            var g = ctx != null ? ctx.Gates : GateState.Capture();
            try
            {
                var items = L.Items != null ? L.Items() : null;
                if (items != null)
                    foreach (var item in items)
                    {
                        count++;
                        if (shown >= Math.Max(1, L.MaxItems)) continue;
                        shown++;
                        string text = Describe(L, item, e);
                        bool sel = L.Selected != null && Equals(item, L.Selected);
                        into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = into.Count, SubKind = "item", Item = item, Text = text,
                            Name = Naming.Item(prefix, text), Key = baseKey + ":item:" + text, Selected = sel, H = Theme.RowH });
                        if (!sel) continue;
                        foundSel = true;
                        foreach (var a in L.Actions)
                        {
                            if (a == null || !Gates.FlagsVisible(a.Flags, g)) continue;
                            if (a.Visible != null) { bool vis; try { vis = a.Visible(item); } catch { vis = false; } if (!vis) continue; }
                            into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = into.Count, SubKind = "action", Item = item, Action = a, Text = a.Label,
                                Name = Naming.Act(prefix, a.Label), Key = baseKey + ":act:" + text + ":" + a.Label, H = Theme.RowH });
                        }
                    }
            }
            catch (Exception ex)
            {
                if (e.Fail(Theme.Inner(ex))) Plugin.Log.LogWarning("list " + e + " items threw: " + Theme.Inner(ex));
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = into.Count, SubKind = "empty", Text = "<color=" + Theme.ErrorHex + ">Error: " + e.LastError + "</color>",
                    Name = rowName + "_error", Key = baseKey + ":error", H = Theme.RowH });
                return;
            }
            if (count > shown)
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = into.Count, SubKind = "more", Text = "... " + (count - shown) + " more not shown",
                    Name = rowName + "_more", Key = baseKey + ":more", H = Theme.RowH });
            if (count == 0)
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = into.Count, SubKind = "empty", Text = "(empty)",
                    Name = rowName + "_empty", Key = baseKey + ":empty", H = Theme.RowH });
            if (!foundSel && L.Selected != null) L.Selected = null;
        }

        private static string Describe(ListSpec L, object item, EntryDef e)
        {
            try { return (L.Describe != null ? L.Describe(item) : item?.ToString()) ?? "(null)"; }
            catch (Exception ex) { if (e.Fail(ex)) Plugin.Log.LogWarning("list " + e + " Describe threw: " + ex.Message); return item?.ToString() ?? "(null)"; }
        }
    }

    internal sealed class ListRowWidget : RowWidget, ISubRowWidget
    {
        private RowItem row;
        private TMP_Text chevron;
        private Image actionBar;
        private string mode = "";

        protected override bool ShowBadges => mode == "title";
        protected override Color LabelColor => mode == "title" ? Theme.Accent : mode == "more" || mode == "empty" ? Theme.DimText : Theme.BtnText;
        protected override bool DimWhenBlocked => mode == "action";
        protected override bool RootAlwaysInteractable => mode == "item";

        protected override void Build()
        {
            chevron = Theme.MakeText(Rect, "Chevron", 6f, 0f, 14f, H, "", 12f, new Color(0.25f, 0.35f, 0.30f), TextAlignmentOptions.MidlineLeft);
            chevron.fontStyle = FontStyles.Bold;
            actionBar = Theme.MakeImage(Rect, "ActionBar", 10f, 3f, 3f, H - 6f, Theme.OnColor, Theme.Pill);
            ControlsLeft = W - 6f;
        }

        public void BindRow(RowItem r)
        {
            row = r;
            if (r == null) return;
            if (mode != r.SubKind)
            {
                mode = r.SubKind ?? "";
                bool title = mode == "title";
                LabelText.fontStyle = title ? FontStyles.Bold | FontStyles.UpperCase : FontStyles.Normal;
                LabelText.characterSpacing = title ? 4f : 0f;
                LabelText.fontSize = title ? 11f : Theme.LabelSize;
                SetLabelLeft(title ? 2f : mode == "action" ? 22f : 22f);
            }
            if (Rect.name != r.Name) Rect.name = r.Name;
            Theme.SetText(LabelText, r.Text);
            Tick();
        }

        protected override void OnUnbind() { row = null; }

        protected override void OnTick()
        {
            if (row == null) return;
            bool title = mode == "title", item = mode == "item", action = mode == "action";
            Theme.SetActive(chevron, item);
            Theme.SetActive(actionBar, action);
            if (item) Theme.SetText(chevron, row.Selected ? "v" : ">");
            Color bg = title ? new Color(0f, 0f, 0f, 0f) : item ? (row.Selected ? Theme.SelColor : Theme.ItemColor)
                : action ? Theme.BtnColor : new Color(1f, 1f, 1f, 0.05f);
            Theme.SetColor(RootImage, bg);
            bool enabled = item || (action && Interactable && ActionBlock() == null);
            Theme.SetInteractable(RootButton, enabled);
            if (action) Theme.SetColor(LabelText, enabled ? Theme.BtnText : Theme.GreyedText);
            if (title || mode == "more" || mode == "empty") RootButton.transition = Selectable.Transition.None;
            else RootButton.transition = Selectable.Transition.ColorTint;
        }

        private string ActionBlock() => row?.Action != null && Ctx != null ? Gates.FlagsBlock(row.Action.Flags, Ctx.Gates) : null;

        protected override void OnRowClick()
        {
            if (row == null || E?.List == null) return;
            var L = E.List;
            if (mode == "item")
            {
                bool deselect = L.Selected != null && Equals(L.Selected, row.Item);
                L.Selected = deselect ? null : row.Item;
                Plugin.Log.LogInfo("[click] " + (Ctx?.Page?.Title ?? "?") + " > " + Theme.StripTags(E.Label) + " item '" + Theme.StripTags(row.Text) + "'" + (deselect ? " (deselected)" : ""));
                if (deselect) Panel.RequestFull(); else Panel.RequestReveal(row.Key);
                return;
            }
            if (mode != "action" || row.Action == null) return;
            if (!Interactable || ActionBlock() != null) return;
            var a = row.Action; var it = row.Item;
            Plugin.Log.LogInfo("[click] " + (Ctx?.Page?.Title ?? "?") + " > " + Theme.StripTags(E.Label) + " '" + Theme.StripTags(row.Text) + "' on '" + Theme.StripTags(Describe(it)) + "'");
            if (SafeRun(() => a.Run?.Invoke(it)))
            {
                Ctx?.ValueChanged?.Invoke(E);
                Result("Done: " + Theme.StripTags(a.Label) + " (" + Theme.StripTags(Describe(it)) + ")");
            }
            Panel.RequestFull();
        }

        private string Describe(object it)
        {
            try { return E?.List?.Describe != null ? E.List.Describe(it) : it?.ToString(); } catch { return it?.ToString(); }
        }
    }
}
