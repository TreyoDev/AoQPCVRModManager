// AoQ Mod Manager v2: test hooks for the menu API (WP4). Test builds only.
// They drive bridge entries through the model exactly like a widget would (Set + OnChanged, trigger run variants,
// list actions), so the bridge can be tested headless independently of the renderer.
//   call AoQModManager.TestHooks BridgeStatus
//   call AoQModManager.TestHooks BridgeEntry mmprobe "Int func"         (label, Id, or "pageId/label")
//   call AoQModManager.TestHooks BridgeSet mmprobe "Int func" 7
//   call AoQModManager.TestHooks BridgeRun mmprobe "Click me"
#if AOQMM_TESTBUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AoQModManager.Bridge;
using AoQModManager.Model;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager
{
    public static partial class TestHooks
    {
        private static readonly CultureInfo BInv = CultureInfo.InvariantCulture;

        /// "clients=2 [_MMProbe zz.aoqmm.probe replayed=0 received=97; ...] menus=3 events=1 hints=1/1"
        public static string BridgeStatus()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("clients=").Append(BridgeHost.Clients.Count).Append(" [");
                sb.Append(string.Join("; ", BridgeHost.Clients.Select(c => c.Name + " " + (c.PluginGuid ?? "-") +
                    " replayed=" + c.Replayed + " received=" + c.Received).ToArray()));
                sb.Append("] menus=").Append(BridgeHost.Menus.Count()).Append(" registry=").Append(MenuRegistry.All.Count)
                  .Append(" rev=").Append(MenuRegistry.Revision)
                  .Append(" events=").Append(BridgeHost.EventSubscribers)
                  .Append(" hints=").Append(AutoConfigHints.ButtonCount).Append('/').Append(AutoConfigHints.HiddenCount);
                return sb.ToString();
            }
            catch (Exception e) { return "error " + e.Message; }
        }

        /// Menu summary and its pages: "id 'title' prefix=.. shortcut=.. | page 'Title'[flags]{sub} n".
        public static string BridgeDump(string menuId)
        {
            try
            {
                var m = MenuRegistry.Find(menuId);
                if (m == null) return "no menu " + menuId;
                string status = null, view = null;
                try { status = m.Status?.Invoke(); } catch { }
                try { view = m.GetView != null ? m.GetView().ToString(BInv) : null; } catch { }
                var st = BridgeHost.FindMenu(menuId);
                var sb = new StringBuilder();
                sb.Append(m.Id).Append(" '").Append(m.Title).Append("' origin=").Append(m.Origin)
                  .Append(" guid=").Append(m.OwnerPluginGuid ?? "-")
                  .Append(" prefix=").Append(m.NamePrefix)
                  .Append(" shortcut=").Append(m.Shortcut ? (m.ShortcutLabel ?? m.Title) + "@" + m.ShortcutOrder : "no")
                  .Append(" hotkey=").Append(m.Hotkey)
                  .Append(" status=").Append(status ?? "-")
                  .Append(" views=").Append(m.Views != null ? string.Join("/", m.Views) : "-").Append(" view=").Append(view ?? "-")
                  .Append(" hideAuto=").Append(m.HideAutoConfig)
                  .Append(" icon=").Append(m.Icon != null ? m.Icon.ToString() : "-")
                  .Append(" desc=").Append(m.Description != null ? m.Description.Length.ToString(BInv) : "-")
                  .Append(" dyn=").Append(m.RebuildPages != null ? "rev" + m.BuiltPagesRevision + "/builds" + (st != null ? st.Rebuilds : 0) : "no");
                foreach (var p in m.Pages)
                    sb.Append(" | ").Append(p.Id).Append(" '").Append(p.Title).Append("'")
                      .Append(p.Flags != EntryFlags.None ? "[" + p.Flags + "]" : "")
                      .Append(p.IsSubPage ? "{sub}" : "")
                      .Append(p.HeaderImage != null ? "{img}" : "")
                      .Append(' ').Append(p.Entries.Count);
                return sb.ToString();
            }
            catch (Exception e) { return "error " + e.Message; }
        }

        /// Entries of one page: "Kind:Label[flags]" joined with " | ".
        public static string BridgePage(string menuId, string pageId)
        {
            try
            {
                var m = MenuRegistry.Find(menuId);
                var p = m?.FindPage(pageId);
                if (p == null) return "no page " + menuId + "/" + pageId;
                foreach (var e in p.Entries) e.Resync?.Invoke(e);
                return p.Entries.Count + ": " + string.Join(" | ", p.Entries.Select(e =>
                    (e.Kind == EntryKind.Unknown ? "Unknown(" + e.UnknownKind + ")" : e.Kind.ToString()) + ":" + e.Label +
                    (e.Flags != EntryFlags.None ? "[" + e.Flags + "]" : "")).ToArray());
            }
            catch (Exception e) { return "error " + e.Message; }
        }

        private static EntryDef BFind(string menuId, string label, out string err)
        {
            err = null;
            var m = MenuRegistry.Find(menuId);
            if (m == null) { err = "no menu " + menuId; return null; }
            string page = null;
            int slash = label.IndexOf('/');
            if (slash > 0 && m.FindPage(label.Substring(0, slash)) != null) { page = label.Substring(0, slash); label = label.Substring(slash + 1); }
            foreach (var p in m.Pages)
            {
                if (page != null && p.Id != page) continue;
                foreach (var e in p.Entries)
                {
                    e.Resync?.Invoke(e);
                    if (e.Label == label || e.Id == label) return e;
                }
            }
            err = "no entry '" + label + "' in " + menuId;
            return null;
        }

        private static string BFmt(object v)
        {
            if (v == null) return "null";
            if (v is float f) return f.ToString("0.###", BInv);
            if (v is double d) return d.ToString("0.###", BInv);
            if (v is Color c) return c.r.ToString("0.##", BInv) + "," + c.g.ToString("0.##", BInv) + "," + c.b.ToString("0.##", BInv) + "," + c.a.ToString("0.##", BInv);
            if (v is Vector3 v3) return v3.x.ToString("0.##", BInv) + "," + v3.y.ToString("0.##", BInv) + "," + v3.z.ToString("0.##", BInv);
            if (v is Vector2 v2) return v2.x.ToString("0.##", BInv) + "," + v2.y.ToString("0.##", BInv);
            if (v is IFormattable fm) return fm.ToString(null, BInv);
            return v.ToString();
        }

        private static object BParse(string s, Type t)
        {
            if (t == null || t == typeof(string) || t == typeof(object)) return s;
            if (t == typeof(bool)) return s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("on", StringComparison.OrdinalIgnoreCase);
            if (t.IsEnum) return Enum.Parse(t, s.Replace("|", ","), true);
            float[] F(int n)
            {
                var parts = s.Split(',');
                var r = new float[n];
                for (int i = 0; i < n; i++) r[i] = i < parts.Length ? float.Parse(parts[i], BInv) : (n == 4 && i == 3 ? 1f : 0f);
                return r;
            }
            if (t == typeof(Color)) { var f = F(4); return new Color(f[0], f[1], f[2], f[3]); }
            if (t == typeof(Vector3)) { var f = F(3); return new Vector3(f[0], f[1], f[2]); }
            if (t == typeof(Vector2)) { var f = F(2); return new Vector2(f[0], f[1]); }
            if (t == typeof(KeyboardShortcut)) return KeyboardShortcut.Deserialize(s);
            return Convert.ChangeType(s, t, BInv);
        }

        /// Everything the model knows about one entry (values read through the guarded getters).
        public static string BridgeEntry(string menuId, string label)
        {
            try
            {
                var e = BFind(menuId, label, out var err);
                if (e == null) return err;
                var g = GateState.Capture();
                var sb = new StringBuilder();
                sb.Append("kind=").Append(e.Kind);
                if (e.UnknownKind != null) sb.Append("(").Append(e.UnknownKind).Append(")");
                sb.Append(" label=").Append(e.Label).Append(" id=").Append(e.Id ?? "-").Append(" origin=").Append(e.Origin);
                if (e.ValueType != null) sb.Append(" type=").Append(e.ValueType.Name);
                if (e.Get != null) sb.Append(" value=").Append(BFmt(e.Get()));
                if (e.Config != null) sb.Append(" cfg=").Append(SettingMapper.Key(e.Config));
                sb.Append(" flags=").Append(e.Flags);
                sb.Append(" visible=").Append(Gates.IsVisible(e, g));
                sb.Append(" block=").Append(Gates.BlockReason(e, g) ?? "-");
                if (e.Tooltip != null) sb.Append(" tip=").Append(e.Tooltip);
                if (e.Info != null) sb.Append(" info=").Append(e.Info.Length);
                if (e.Icon != null) sb.Append(" icon=").Append(e.Icon);
                if (e.Badges != null) sb.Append(" badges=").Append(string.Join("/", e.Badges.Select(b => b.Text + (b.HasColor ? "#" + ColorUtility.ToHtmlStringRGB(b.Color) : "")).ToArray()));
                if (e.OnChanged != null) sb.Append(" onChanged");
                if (e.Toggle != null) sb.Append(" style=").Append(e.Toggle.Style);
                if (e.Trigger != null)
                {
                    var t = e.Trigger;
                    sb.Append(" run=").Append(t.Run != null ? "action" : t.RunText != null ? "text" : t.RunCoroutine != null ? "coroutine" : t.ButtonEntry != null ? "entry" : "none")
                      .Append(" button=").Append(t.ButtonText);
                    if (t.Confirm) sb.Append(" confirm=").Append(t.ConfirmPrompt ?? "inline");
                    if (t.RepeatDelay > 0) sb.Append(" repeat=").Append(BFmt(t.RepeatDelay)).Append('/').Append(BFmt(t.RepeatInterval));
                    if (t.HoldSeconds > 0) sb.Append(" hold=").Append(BFmt(t.HoldSeconds));
                    if (t.CooldownSeconds > 0) sb.Append(" cooldown=").Append(BFmt(t.CooldownSeconds));
                    if (t.DetectedBy != null) sb.Append(" detected=").Append(t.DetectedBy);
                }
                if (e.Number != null)
                {
                    var n = e.Number;
                    sb.Append(" range=").Append(BFmt(n.Min)).Append("..").Append(BFmt(n.Max)).Append(" step=").Append(BFmt(n.Step))
                      .Append(" fmt=").Append(n.Format).Append(" inputs=").Append(n.Inputs);
                    if (n.Unit != null) sb.Append(" unit=").Append(n.Unit);
                    if (n.StepChoices != null) sb.Append(" steps=").Append(string.Join("/", n.StepChoices.Select(x => BFmt(x)).ToArray()));
                    if (n.LogScale) sb.Append(" log");
                }
                if (e.Choice != null)
                {
                    var c = e.Choice;
                    var opts = c.Options?.Invoke() ?? new string[0];
                    sb.Append(" options=").Append(string.Join("/", opts.Select((o, i) => c.OptionText != null ? c.OptionText(i) : o).ToArray()))
                      .Append(" inputs=").Append(c.Inputs);
                    if (c.GetIndex != null) sb.Append(" index=").Append(c.GetIndex());
                    if (c.FlagValues != null) sb.Append(" flagValues=").Append(string.Join("/", c.FlagValues.Select(x => x.ToString(BInv)).ToArray()));
                }
                if (e.Text != null)
                {
                    var t = e.Text;
                    if (t.Presets != null) sb.Append(" presets=").Append(string.Join("/", t.Presets));
                    if (t.MaxLength > 0) sb.Append(" max=").Append(t.MaxLength);
                    if (t.Validate != null) sb.Append(" validate");
                    if (t.Password) sb.Append(" password");
                    sb.Append(" layout=").Append(t.Layout).Append(" sep=").Append(t.Separator);
                }
                if (e.Color != null) sb.Append(" alpha=").Append(e.Color.Alpha).Append(" swatches=").Append(e.Color.Swatches?.Length ?? 0);
                if (e.Vector != null)
                {
                    var v = e.Vector;
                    sb.Append(" dims=").Append(v.Dimensions).Append(" vstep=").Append(BFmt(v.Step));
                    if (!float.IsInfinity(v.Min.x)) sb.Append(" vmin=").Append(BFmt((Vector3)v.Min)).Append(" vmax=").Append(BFmt((Vector3)v.Max));
                    if (v.Capture != null) sb.Append(" capture=").Append(v.CaptureLabel);
                }
                if (e.KeyBind != null) sb.Append(" bind=").Append(e.KeyBind.Kind);
                if (e.Layout != null)
                {
                    var l = e.Layout;
                    if (l.RichText != null && e.Kind == EntryKind.Text) sb.Append(" text=").Append(l.RichText.Length);
                    if (l.RichTextGetter != null) sb.Append(" textGetter=").Append(l.RichTextGetter());
                    if (l.MaxLines > 0) sb.Append(" maxLines=").Append(l.MaxLines);
                    if (e.Kind == EntryKind.Spacer || e.Kind == EntryKind.Image) sb.Append(" mm=").Append(BFmt(l.HeightMm));
                    if (l.Image != null) sb.Append(" image=").Append(l.Image).Append(" exists=").Append(l.Image.ResolvedPath != null ? System.IO.File.Exists(l.Image.ResolvedPath).ToString() : "n/a");
                    if (l.Caption != null) sb.Append(" caption=").Append(l.Caption);
                    if (e.Kind == EntryKind.Link) sb.Append(" url=").Append(l.Url ?? "null");
                    if (l.PageId != null) sb.Append(" target=").Append(l.PageId);
                }
                if (e.Status != null)
                {
                    var s = e.Status;
                    if (s.Value != null) sb.Append(" status=").Append(s.Value());
                    if (s.Value01 != null) sb.Append(" p=").Append(BFmt(s.Value01()));
                    if (s.Level != null) sb.Append(" level=").Append(s.Level());
                    if (e.Kind == EntryKind.Status) sb.Append(" refresh=").Append(BFmt(s.RefreshSeconds));
                }
                if (e.List != null)
                {
                    var l = e.List;
                    var items = l.Items().Cast<object>().Take(l.MaxItems).ToList();
                    sb.Append(" items=").Append(string.Join("/", items.Select(l.Describe).ToArray()))
                      .Append(" actions=").Append(string.Join("/", l.Actions.Select(a => a.Label + (a.Flags != EntryFlags.None ? "[" + a.Flags + "]" : "")).ToArray()))
                      .Append(" max=").Append(l.MaxItems);
                    if (l.ItemIcon != null && items.Count > 0) sb.Append(" icon0=").Append(l.ItemIcon(items[0])?.ToString() ?? "null");
                }
                if (e.Table != null)
                {
                    var t = e.Table;
                    var rows = t.Items().Cast<object>().Take(t.MaxRows).ToList();
                    sb.Append(" columns=").Append(string.Join("/", t.Columns)).Append(" rows=").Append(rows.Count);
                    if (rows.Count > 0) sb.Append(" row0=").Append(string.Join("/", t.Cells(rows[0])));
                    sb.Append(" rowActions=").Append(string.Join("/", t.RowActions.Select(a => a.Label).ToArray()))
                      .Append(" sortable=").Append(t.Sortable).Append(" max=").Append(t.MaxRows);
                }
                if (e.LastError != null) sb.Append(" error=").Append(e.LastError).Append(" fails=").Append(e.FailureCount);
                return sb.ToString();
            }
            catch (Exception ex) { return "error " + ex.GetType().Name + ": " + ex.Message; }
        }

        /// Sets a value like a widget would: Set(value) then OnChanged. Choice entries take the option index.
        public static string BridgeSet(string menuId, string label, string value)
        {
            try
            {
                var e = BFind(menuId, label, out var err);
                if (e == null) return err;
                var g = GateState.Capture();
                var block = Gates.BlockReason(e, g);
                if (block != null) return "blocked: " + block;
                if (e.Kind == EntryKind.Choice && e.Choice?.SetIndex != null)
                    e.Choice.SetIndex(int.Parse(value, BInv));
                else
                {
                    if (e.Set == null) return "no setter";
                    e.Set(BParse(value, e.ValueType));
                }
                e.OnChanged?.Invoke();
                return "ok value=" + (e.Get != null ? BFmt(e.Get()) : "?") + (e.LastError != null ? " error=" + e.LastError : "");
            }
            catch (Exception ex) { return "error " + ex.GetType().Name + ": " + ex.Message; }
        }

        /// Runs a trigger like its button would (action / text / coroutine / bool-as-button), then OnChanged.
        public static string BridgeRun(string menuId, string label)
        {
            try
            {
                var e = BFind(menuId, label, out var err);
                if (e == null) return err;
                var t = e.Trigger;
                if (t == null) return "not a trigger: " + e.Kind;
                var block = Gates.BlockReason(e, GateState.Capture());
                if (block != null) return "blocked: " + block;
                string result = "ran";
                int fails = e.FailureCount;
                if (t.Run != null) t.Run();
                else if (t.RunText != null) result = "text=" + (t.RunText() ?? "null");
                else if (t.RunCoroutine != null)
                {
                    var host = Plugin.HostObject != null ? Plugin.HostObject.GetComponent<BridgeHost.Runner>() : null;
                    if (host == null) return "no runner";
                    host.StartCoroutine(t.RunCoroutine());
                    result = "coroutine started";
                }
                else if (t.ButtonEntry != null) { t.ButtonEntry.Value = true; result = "entry set true"; }
                else return "no action";
                if (e.FailureCount == fails) e.OnChanged?.Invoke();
                return result + (e.FailureCount != fails ? " FAILED error=" + e.LastError + " fails=" + e.FailureCount : "");
            }
            catch (Exception ex) { return "error " + ex.GetType().Name + ": " + ex.Message; }
        }

        /// Runs a list/table action on item index i.
        public static string BridgeListAct(string menuId, string label, string index, string action)
        {
            try
            {
                var e = BFind(menuId, label, out var err);
                if (e == null) return err;
                IEnumerable items; List<ListActionDef> acts;
                if (e.List != null) { items = e.List.Items(); acts = e.List.Actions; }
                else if (e.Table != null) { items = e.Table.Items(); acts = e.Table.RowActions; }
                else return "not a list: " + e.Kind;
                var item = items.Cast<object>().ElementAtOrDefault(int.Parse(index, BInv));
                var a = acts.FirstOrDefault(x => x.Label == action);
                if (a == null) return "no action " + action;
                if (a.Visible != null && !a.Visible(item)) return "hidden for this item";
                var block = Gates.FlagsBlock(a.Flags, GateState.Capture());
                if (block != null) return "blocked: " + block;
                a.Run?.Invoke(item);
                return "ok" + (e.LastError != null ? " error=" + e.LastError : "");
            }
            catch (Exception ex) { return "error " + ex.GetType().Name + ": " + ex.Message; }
        }

        /// Vector capture button.
        public static string BridgeCapture(string menuId, string label)
        {
            try
            {
                var e = BFind(menuId, label, out var err);
                if (e == null) return err;
                if (e.Vector?.Capture == null) return "no capture";
                var v = e.Vector.Capture();
                e.Set?.Invoke(v);
                e.OnChanged?.Invoke();
                return "ok value=" + BFmt(e.Get?.Invoke());
            }
            catch (Exception ex) { return "error " + ex.GetType().Name + ": " + ex.Message; }
        }

        /// Text validator result ("ok" or the error text).
        public static string BridgeValidate(string menuId, string label, string text)
        {
            try
            {
                var e = BFind(menuId, label, out var err);
                if (e == null) return err;
                if (e.Text?.Validate == null) return "no validator";
                return e.Text.Validate(text) ?? "ok";
            }
            catch (Exception ex) { return "error " + ex.GetType().Name + ": " + ex.Message; }
        }

        /// Checks the DynamicPages revision now (like the 4 Hz check while the menu is shown).
        public static string BridgeRebuild(string menuId)
        {
            try
            {
                var m = MenuRegistry.Find(menuId);
                if (m == null) return "no menu " + menuId;
                bool ok = m.EnsurePagesBuilt(false);
                var st = BridgeHost.FindMenu(menuId);
                return (ok ? "ok" : "build failed (pages kept)") + " rev=" + m.BuiltPagesRevision + " builds=" + (st != null ? st.Rebuilds : 0) +
                       " pages=" + string.Join(",", m.Pages.Select(p => p.Id + ":" + p.Entries.Count).ToArray());
            }
            catch (Exception ex) { return "error " + ex.GetType().Name + ": " + ex.Message; }
        }

        /// Auto config hints of a ConfigEntry of any plugin: "button=True hidden=False".
        public static string BridgeHint(string pluginGuid, string section, string key)
        {
            try
            {
                if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(pluginGuid, out var info) || info.Instance == null) return "no plugin " + pluginGuid;
                var cfg = info.Instance.Config;
                ConfigEntryBase entry = null;
                foreach (var kv in cfg) if (kv.Key.Section == section && kv.Key.Key == key) { entry = kv.Value; break; }
                if (entry == null) return "no entry " + section + "." + key;
                return "button=" + AutoConfigHints.IsExplicitButton(entry) + " hidden=" + AutoConfigHints.IsHidden(entry) +
                       " mapped=" + SettingMapper.Map(entry, null).Kind;
            }
            catch (Exception ex) { return "error " + ex.GetType().Name + ": " + ex.Message; }
        }
    }
}
#endif
