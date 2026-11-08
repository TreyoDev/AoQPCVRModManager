// AoQ Mod Manager v2: WP5 test hooks (test builds only). Usage from a harness script:
//   call AoQModManager.TestHooks HomeTabs
//   call AoQModManager.TestHooks DumpPage mods|manage|settings|<plugin guid>
//   call AoQModManager.TestHooks Entry <page> <label|id>          kind and details of one row
//   call AoQModManager.TestHooks Click <page> <label|id>          like a laser click on the row's main control
//   call AoQModManager.TestHooks ReadAll <page>                   calls every getter once (a render pass)
//   call AoQModManager.TestHooks ModdedText | Banner | Manage | Pending
#if AOQMM_TESTBUILD
using System;
using System.Linq;
using System.Text;
using AoQModManager.Home;
using AoQModManager.Install;
using AoQModManager.Model;
using AoQModManager.Services;

namespace AoQModManager
{
    public static partial class TestHooks
    {
        public static string HomeTabs() => string.Join(",", HomeMenu.Menu.Pages.Select(p => p.Id + "=" + p.Title + (HomeMenu.IsPlaceholder(p) ? "(placeholder)" : "")).ToArray());

        private static PageDef ResolvePage(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var p = HomeMenu.Find(id) ?? AutoConfig.PageForGuid(id);
            if (p == null && id.StartsWith("mod:", StringComparison.Ordinal))
            {
                var m = ManageOps.Mods(0f).FirstOrDefault(x => x.Guid == id.Substring(4) || x.Name == id.Substring(4));
                if (m != null) p = ModsPage.ModPage(m);
            }
            if (p == null && id.StartsWith("details:", StringComparison.Ordinal))
            {
                var m = ManageOps.Mods(0f).FirstOrDefault(x => x.Guid == id.Substring(8) || x.Name == id.Substring(8));
                if (m != null) p = ModsPage.DetailPage(m);
            }
            if (p != null) p.EnsureBuilt(true, e => Plugin.Log.LogError("TestHooks: build of " + id + " failed: " + e));
            return p;
        }

        private static string Describe(EntryDef e, in GateState g)
        {
            var sb = new StringBuilder();
            sb.Append(e.Kind).Append('|').Append(Strip(e.Label));
            if (e.Id != null) sb.Append("|id=").Append(e.Id);
            if (e.Trigger != null) sb.Append("|btn=").Append(e.Trigger.ButtonText).Append(e.Trigger.DetectedBy != null ? "|rule=" + e.Trigger.DetectedBy : "").Append(e.Trigger.Confirm ? "|confirm" : "");
            if (e.Number != null) sb.Append("|num=").Append(e.Number.Integer ? "int" : "float").Append(e.Number.HasRange ? "[" + e.Number.Min + ".." + e.Number.Max + "]" : "").Append(e.Number.Percent ? "%" : "");
            if (e.Choice != null) { try { sb.Append("|opts=").Append(e.Choice.Options().Length).Append(e.Choice.FlagValues != null ? "flags" : ""); } catch { sb.Append("|opts=?"); } }
            if (e.Vector != null) sb.Append("|dims=").Append(e.Vector.Dimensions).Append(e.Vector.IsQuaternion ? "q" : "");
            if (e.KeyBind != null) sb.Append("|key=").Append(e.KeyBind.Kind);
            if (e.Flags != EntryFlags.None) sb.Append("|flags=").Append(e.Flags);
            if (e.Badges != null && e.Badges.Count > 0) sb.Append("|badges=").Append(string.Join("+", e.Badges.Select(b => b.Text).ToArray()));
            if (!Gates.IsVisible(e, g)) sb.Append("|hidden");
            string block = Gates.BlockReason(e, g);
            if (block != null) sb.Append("|blocked=").Append(block);
            if (e.Get != null) { try { sb.Append("|v=").Append(Convert.ToString(e.Get(), System.Globalization.CultureInfo.InvariantCulture)); } catch (Exception ex) { sb.Append("|v=!" + ex.Message); } }
            return sb.ToString();
        }

        private static string Strip(string s) => s == null ? "" : System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "");

        public static string DumpPage(string id)
        {
            var p = ResolvePage(id);
            if (p == null) return "no page " + id;
            var g = GateState.Capture();
            return p.Entries.Count + " rows: " + string.Join(" ; ", p.Entries.Select(e => Describe(e, g)).ToArray());
        }

        private static EntryDef FindEntry(PageDef p, string labelOrId)
            => p?.Entries.FirstOrDefault(e => e.Id == labelOrId) ?? p?.Entries.FirstOrDefault(e => Strip(e.Label) == labelOrId)
               ?? p?.Entries.FirstOrDefault(e => Strip(e.Label).StartsWith(labelOrId + " ", StringComparison.Ordinal));

        public static string Entry(string page, string label)
        {
            var e = FindEntry(ResolvePage(page), label);
            return e == null ? "no entry " + label + " on " + page : Describe(e, GateState.Capture());
        }

        /// Main control of a row: trigger -> Run (confirm treated as confirmed), toggle -> flip. Honours gates.
        public static string Click(string page, string label)
        {
            var e = FindEntry(ResolvePage(page), label);
            if (e == null) return "no entry " + label + " on " + page;
            var g = GateState.Capture();
            string block = Gates.BlockReason(e, g);
            if (block != null) return "blocked: " + block;
            try
            {
                switch (e.Kind)
                {
                    case EntryKind.Trigger:
                        if (e.Trigger.Run != null) e.Trigger.Run();
                        else if (e.Trigger.RunText != null) return "ran: " + e.Trigger.RunText();
                        else if (e.Trigger.ButtonEntry != null) e.Trigger.ButtonEntry.Value = true;
                        return "ran " + Strip(e.Label);
                    case EntryKind.Toggle:
                        bool v = Convert.ToBoolean(e.Get());
                        e.Set(!v);
                        return "toggled " + Strip(e.Label) + " -> " + !v;
                    default: return "not clickable: " + e.Kind;
                }
            }
            catch (Exception ex) { e.Fail(ex); return "threw: " + (ex.InnerException ?? ex).Message; }
        }

        /// One render pass: every getter of every row (no writes).
        public static string ReadAll(string page)
        {
            var p = ResolvePage(page);
            if (p == null) return "no page " + page;
            int n = 0, fail = 0;
            foreach (var e in p.Entries)
            {
                try
                {
                    if (e.Get != null) { e.Get(); n++; }
                    if (e.Status?.Value != null) { e.Status.Value(); n++; }
                    if (e.Choice?.Options != null) { e.Choice.Options(); n++; }
                    if (e.Choice?.GetIndex != null) { e.Choice.GetIndex(); n++; }
                    if (e.Visible != null) { e.Visible(); n++; }
                    if (e.Enabled != null) { e.Enabled(); n++; }
                }
                catch { fail++; }
            }
            return "read " + n + " getters, " + fail + " failed";
        }

        public static string ModdedText() => HomeRunner.CurrentModdedText ?? "(DevVersion text not found)";

        public static string Manage()
        {
            ManageOps.Rescan();
            return "shim=" + (ManageOps.ShimInstalled ? 1 : 0) + " disabledDir=" + ManageOps.DisabledFolderName + " : " +
                   string.Join(" ; ", ManageOps.Mods(0f).Select(m => m.Name + "|" + (m.Loaded ? "loaded" : m.Disabled ? "disabled" : "notloaded") + "|" + m.Folder + "|" + (ManageOps.SessionNote(m) ?? "")).ToArray());
        }

        public static string Pending() => string.Join(" ; ", ManageOps.Pending().Select(p => p.TxId + " " + p.Summary).ToArray());
    }
}
#endif
