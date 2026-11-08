// AoQ Mod Manager v2: registers WP3's widget factories (priority 10, over WP2's core widgets where both handle an
// entry: the slider over the plain stepper when a range is known, the dropdown over the cycle row when only
// Dropdown is asked for).
using AoQModManager.Model;
using AoQModManager.Services;

namespace AoQModManager.UI.Widgets
{
    internal static class AdvancedWidgets
    {
        internal const int Priority = 10;

        internal static void Register()
        {
            WidgetCatalog.Register(new SimpleFactory("slider", Priority, SliderWidget.Wants, p => new SliderWidget().Create(p, false)));
            WidgetCatalog.Register(new SimpleFactory("dropdown", Priority, DropdownWidget.Wants, p => new DropdownWidget().Create(p, false)));
            WidgetCatalog.Register(new SimpleFactory("choicepair", Priority + 5, ChoicePairWidget.Wants, p => new ChoicePairWidget().Create(p, false)));
            WidgetCatalog.Register(new SimpleFactory("textfield", Priority, e => e.Kind == EntryKind.TextField, p => new TextFieldWidget().Create(p, false)));
            WidgetCatalog.Register(new SimpleFactory("color", Priority, e => e.Kind == EntryKind.Color, p => new ColorWidget().Create(p, false)));
            WidgetCatalog.Register(new SimpleFactory("vector", Priority, e => e.Kind == EntryKind.Vector, p => new VectorWidget().Create(p, false),
                (e, w) => VectorWidget.Height(e)));
            WidgetCatalog.Register(new SimpleFactory("keybind", Priority,
                e => e.Kind == EntryKind.KeyBind || e.Kind == EntryKind.KeyBindName || e.Kind == EntryKind.ControllerBind,
                p => new KeyBindWidget().Create(p, false)));
            WidgetCatalog.Register(new SimpleFactory("link", Priority, e => e.Kind == EntryKind.Link, p => new LinkWidget().Create(p, true)));
            WidgetCatalog.Register(new TextBlockFactory());
            WidgetCatalog.Register(new ImageFactory());
            WidgetCatalog.Register(new TableFactory());
            WidgetCatalog.Register(new StringListFactory());
        }
    }
}
