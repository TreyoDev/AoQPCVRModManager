// AoQ Mod Manager v2: string list rows (WP3, spec 3.4): an editable list stored as one separated string entry.
// Expanded into sub rows: title <row> with <row>_add (keyboard), items <row>_Item<i> (click = edit in the keyboard)
// with <row>_Item<i>_up / _down / _remove. Items are trimmed; empty items are dropped; saved joined by the separator.
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class StringListFactory : IWidgetFactory, IRowExpander
    {
        public string PoolKey => "stringlist";
        public int Priority => AdvancedWidgets.Priority;
        public bool Handles(EntryDef e) => e != null && e.Kind == EntryKind.StringList;
        public IWidget Create(RectTransform parent, WidgetContext ctx) => new StringListWidget().Create(parent, false, Theme.ItemColor);
        public float MeasureMm(EntryDef e, float widthMm) => Theme.RowH;

        internal static char Sep(EntryDef e) => e?.Text != null && e.Text.Separator != '\0' ? e.Text.Separator : ',';

        internal static List<string> Items(EntryDef e)
        {
            var l = new List<string>();
            object v;
            try { v = e.Get != null ? e.Get() : null; }
            catch (Exception x) { if (e.Fail(x)) Plugin.Log.LogWarning("string list " + e + " threw: " + x.Message); return l; }
            string s = v as string ?? (v != null ? v.ToString() : "");
            foreach (var part in s.Split(Sep(e)))
            {
                var t = part.Trim();
                if (t.Length > 0) l.Add(t);
            }
            return l;
        }

        internal static string Join(EntryDef e, List<string> items) => string.Join(Sep(e).ToString(), items.ToArray());

        public void Expand(EntryDef e, WidgetContext ctx, List<RowItem> into)
        {
            string prefix = ctx?.NamePrefix ?? MenuDef.DefaultNamePrefix;
            string rowName = Naming.Row(prefix, e);
            string baseKey = "slist:" + rowName;
            var items = Items(e);
            into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = -1, SubKind = "title", Text = e.Label, Name = rowName, Key = baseKey + ":title", H = Theme.RowH });
            for (int i = 0; i < items.Count && i < 500; i++)
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = i, SubKind = "item", Item = items[i], Text = items[i],
                    Name = rowName + "_Item" + i, Key = baseKey + ":item:" + i, H = Theme.RowH });
            if (items.Count == 0)
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = -1, SubKind = "empty", Text = "(empty: use Add)", Name = rowName + "_empty", Key = baseKey + ":empty", H = Theme.RowH });
        }
    }

    internal sealed class StringListWidget : RowWidget, ISubRowWidget
    {
        private Button add, up, down, remove, edit;
        private RowItem row;
        private string mode = "";

        protected override bool ShowBadges => mode == "title";
        protected override Color LabelColor => mode == "empty" ? Theme.DimText : Theme.BtnText;

        protected override void Build()
        {
            add = Theme.MakeButton(Rect, "row_add", W - 74f, 2f, 70f, H - 4f, "+ Add", () => Add(), Theme.Accent, 10.5f);
            edit = Theme.MakeButton(Rect, "row_edit", 22f, 2f, W - 22f - 112f, H - 4f, "", () => Edit(), new Color(1f, 1f, 1f, 0.0f), 11f);
            var et = Theme.ButtonLabel(edit);
            et.alignment = TextAlignmentOptions.MidlineLeft;
            et.richText = false;
            up = Theme.MakeButton(Rect, "row_up", W - 106f, 2f, 30f, H - 4f, "^", () => Move(-1), Theme.TabColor, 11f);
            down = Theme.MakeButton(Rect, "row_down", W - 72f, 2f, 30f, H - 4f, "v", () => Move(1), Theme.TabColor, 11f);
            remove = Theme.MakeButton(Rect, "row_remove", W - 38f, 2f, 34f, H - 4f, "X", () => Remove(), Theme.CloseColor, 10f);
            ControlsLeft = W - 78f;
        }

        public void BindRow(RowItem r)
        {
            row = r;
            if (r == null) return;
            mode = r.SubKind ?? "";
            if (Rect.name != r.Name) Rect.name = r.Name;
            bool item = mode == "item", title = mode == "title";
            Theme.SetActive(add, title);
            Theme.SetActive(edit, item);
            Theme.SetActive(up, item);
            Theme.SetActive(down, item);
            Theme.SetActive(remove, item);
            Theme.SetActive(LabelText, !item);
            if (title) { if (add.name != r.Name + "_add") add.name = r.Name + "_add"; }
            if (item)
            {
                if (up.name != r.Name + "_up") { up.name = r.Name + "_up"; down.name = r.Name + "_down"; remove.name = r.Name + "_remove"; edit.name = r.Name + "_edit"; }
                Theme.SetText(Theme.ButtonLabel(edit), (r.Sub + 1) + ".  " + (r.Text ?? ""));
            }
            LabelText.fontStyle = mode == "empty" ? FontStyles.Italic : FontStyles.Normal;
            SetLabelLeft(mode == "empty" ? 22f : 9f);
            Theme.SetText(LabelText, mode == "title" ? E?.Label : r.Text);
            Tick();
        }

        protected override void OnUnbind() { row = null; }

        protected override void OnTick()
        {
            if (row == null) return;
            bool item = mode == "item";
            Theme.SetColor(RootImage, item ? Theme.ItemColor : mode == "empty" ? new Color(1f, 1f, 1f, 0.05f) : Theme.BtnColor);
            bool pop = Ctx?.Popups != null;
            Theme.SetInteractable(add, Interactable && pop);
            Theme.SetInteractable(edit, Interactable && pop);
            Theme.SetInteractable(remove, Interactable);
            if (item)
            {
                int n = StringListFactory.Items(E).Count;
                Theme.SetInteractable(up, Interactable && row.Sub > 0);
                Theme.SetInteractable(down, Interactable && row.Sub < n - 1);
            }
        }

        private void Save(List<string> items, string what)
        {
            LogClick(what);
            SafeSet(StringListFactory.Join(E, items));
            Panel.RequestFull();
        }

        private string Check(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Trim().Length == 0) return "Enter some text";
            if (s.IndexOf(StringListFactory.Sep(E)) >= 0) return "Can't contain '" + StringListFactory.Sep(E) + "'";
            var t = E?.Text;
            if (t?.Validate != null) { try { return t.Validate(s); } catch (Exception x) { return "Validator error: " + x.Message; } }
            return null;
        }

        private KeyboardRequest Request(string title, string value, Action<string> ok)
        {
            var t = E?.Text;
            return new KeyboardRequest
            {
                Title = title,
                Value = value,
                Layout = t != null ? t.Layout : KeyboardLayout.Full,
                MaxLength = t != null ? t.MaxLength : 0,
                Presets = t?.Presets,
                Validate = Check,
                Ok = ok,
            };
        }

        private void Add()
        {
            if (E == null || !Interactable || Ctx?.Popups == null || mode != "title") return;
            var self = this; var e = E;
            LogClick("[add]");
            Ctx.Popups.Keyboard(Request("Add to " + Theme.StripTags(E.Label), "", s =>
            {
                if (self.E != e) return;
                var items = StringListFactory.Items(e);
                items.Add(s.Trim());
                self.Save(items, "[added '" + s.Trim() + "']");
            }));
        }

        private void Edit()
        {
            if (E == null || !Interactable || Ctx?.Popups == null || row == null || mode != "item") return;
            var self = this; var e = E; int idx = row.Sub; string old = row.Text;
            LogClick("[edit " + (idx + 1) + "]");
            Ctx.Popups.Keyboard(Request("Edit " + Theme.StripTags(E.Label) + " #" + (idx + 1), old, s =>
            {
                if (self.E != e) return;
                var items = StringListFactory.Items(e);
                if (idx < 0 || idx >= items.Count || items[idx] != old) { self.Result("The list changed meanwhile; nothing saved."); return; }
                items[idx] = s.Trim();
                self.Save(items, "[edited " + (idx + 1) + " = '" + s.Trim() + "']");
            }));
        }

        private void Move(int dir)
        {
            if (E == null || !Interactable || row == null || mode != "item") return;
            var items = StringListFactory.Items(E);
            int i = row.Sub, j = i + dir;
            if (i < 0 || i >= items.Count || j < 0 || j >= items.Count || items[i] != row.Text) return;
            var t = items[i]; items[i] = items[j]; items[j] = t;
            Save(items, "[move " + (i + 1) + (dir < 0 ? " up]" : " down]"));
        }

        private void Remove()
        {
            if (E == null || !Interactable || row == null || mode != "item") return;
            var items = StringListFactory.Items(E);
            int i = row.Sub;
            if (i < 0 || i >= items.Count || items[i] != row.Text) return;
            items.RemoveAt(i);
            Save(items, "[removed '" + row.Text + "']");
        }
    }
}
