// AoQ Mod Manager v2: registers WP2's core widget factories (priority 0). WP3 registers its advanced widgets with a
// higher priority where both handle an entry (e.g. a Slider over the plain stepper when a range is known).
using AoQModManager.Model;
using AoQModManager.Services;

namespace AoQModManager.UI.Widgets
{
    internal static class CoreWidgets
    {
        internal const int Priority = 0;

        internal static void Register()
        {
            WidgetCatalog.Register(new SimpleFactory("toggle", Priority, e => e.Kind == EntryKind.Toggle,
                p => new ToggleWidget().Create(p, true)));
            WidgetCatalog.Register(new SimpleFactory("trigger", Priority, e => e.Kind == EntryKind.Trigger,
                p => new TriggerWidget().Create(p, true)));
            WidgetCatalog.Register(new SimpleFactory("stepper", Priority, e => e.Kind == EntryKind.Int || e.Kind == EntryKind.Float,
                p => new StepperWidget().Create(p, false)));
            WidgetCatalog.Register(new SimpleFactory("cycle", Priority,
                e => e.Kind == EntryKind.Choice && (e.Choice != null || (e.ValueType != null && e.ValueType.IsEnum)),
                p => new CycleWidget().Create(p, false)));
            WidgetCatalog.Register(new SimpleFactory("header", Priority, e => e.Kind == EntryKind.Header,
                p => new HeaderWidget().Create(p, false), (e, w) => Theme.HeaderH));
            WidgetCatalog.Register(new SimpleFactory("separator", Priority, e => e.Kind == EntryKind.Separator,
                p => new SeparatorWidget().Create(p, false), (e, w) => Theme.SeparatorH));
            WidgetCatalog.Register(new SimpleFactory("spacer", Priority, e => e.Kind == EntryKind.Spacer,
                p => new SpacerWidget().Create(p, false), (e, w) => SpacerWidget.Height(e)));
            WidgetCatalog.Register(new SimpleFactory("status", Priority,
                e => e.Kind == EntryKind.Status || e.Kind == EntryKind.Progress || e.Kind == EntryKind.Indicator || e.Kind == EntryKind.ReadOnlyValue,
                p => new StatusWidget().Create(p, false)));
            WidgetCatalog.Register(new SimpleFactory("subpage", Priority, e => e.Kind == EntryKind.SubPage,
                p => new SubPageWidget().Create(p, true)));
            WidgetCatalog.Register(new ListFactory());
        }

        /// The renderer's fallback for entries no registered factory handles (not in the catalog).
        internal static readonly IWidgetFactory Placeholder = new SimpleFactory("placeholder", int.MinValue, e => true,
            p => new PlaceholderWidget().Create(p, false));
    }
}
