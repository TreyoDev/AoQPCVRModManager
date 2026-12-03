// AoQ Mod Manager v2: GameObject names for the harness (WP2, spec 3.8).
// the same scheme child menus have always used, so `ui` / `click` work the same way: rich-text tags stripped, / : @ " \ . [ ] become _.
using AoQModManager.Model;

namespace AoQModManager.UI
{
    internal static class Naming
    {
        internal const string Back = "MM_Back", Close = "MM_Close", PageNext = "MM_PageNext", PagePrev = "MM_PagePrev";
        internal const string CloseGame = "MM_CloseGame", GameMenuButton = "ModManagerButton", GameMenu = "MM_GameMenu";
        internal const string Float = "MM_Float", Grab = "MM_Grab", Resize = "MM_Resize";
        internal const string HomeButton = "MM_Home";   // tab column inside a child menu: back to the Mod Manager's own tabs
        internal const string PanelName = "AoQModManagerPanel";

        /// GameObject-name-safe text.
        internal static string Clean(string s)
        {
            s = Theme.StripTags(s);
            if (string.IsNullOrEmpty(s)) return "_";
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
                sb.Append(c == '/' || c == ':' || c == '@' || c == '"' || c == '\\' || c == '.' || c == '[' || c == ']' || c == '\n' || c == '\r' ? '_' : c);
            string r = sb.ToString().Trim();
            return r.Length == 0 ? "_" : r;
        }

        internal static string Prefix(MenuDef m) => m != null && !string.IsNullOrEmpty(m.NamePrefix) ? m.NamePrefix : MenuDef.DefaultNamePrefix;

        /// Row root: <prefix><Label> (Id(...) overrides the label).
        internal static string Row(string prefix, EntryDef e) => prefix + Clean(e == null ? "" : !string.IsNullOrEmpty(e.Id) ? e.Id
            : !string.IsNullOrEmpty(Theme.StripTags(e.Label)) ? e.Label : e.Kind.ToString());   // label-less rows: MM_Separator, MM_Spacer

        internal static string Tab(string prefix, string title) => prefix + "Tab_" + Clean(title);
        internal static string HomeTab(PageDef p) => "MM_Tab_" + Clean(p.Title);
        internal static string MenuTab(MenuDef m) => "MM_Menu_" + Clean(m.Id);
        internal static string View(string prefix, string view) => prefix + "View_" + Clean(view);
        internal static string Item(string prefix, string text) => prefix + "Item_" + Clean(text);
        internal static string Act(string prefix, string label) => prefix + "Act_" + Clean(label);
        internal static string Shortcut(MenuDef m) => "MM_Shortcut_" + Clean(m.Id);
    }
}
