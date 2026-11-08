// AoQ Mod Manager v2: entry kinds and the small enums shared by model, widgets, popups and the bridge (WP1).
// The numeric values of the enums mirrored from the public API (ModMenuBridge.cs, spec 4.2) MUST stay identical:
// WireReader casts the ints straight across. Append new values at the end only.
namespace AoQModManager.Model
{
    /// What a row is. One widget family per kind (WP2/WP3 register factories in Services.WidgetCatalog).
    internal enum EntryKind
    {
        Unknown = 0,       // from a newer bridge: placeholder row "needs a newer Mod Manager" (EntryDef.UnknownKind)
        // layout and text
        Header, Separator, Spacer, Text, Image, Link, SubPage,
        // live status
        Status, Progress, Indicator,
        // values
        Toggle, Trigger, Int, Float, Choice, Flags, TextField, StringList, Color, Vector, KeyBind, KeyBindName,
        ControllerBind,
        // collections
        List, Table,
        // anything else: read-only text of a value (auto config "anything else" row)
        ReadOnlyValue,
    }

    // ---- mirrored from the public API (same names, same values) ----

    [System.Flags] internal enum NumberInput { Auto = 0, Stepper = 1, Slider = 2, Numpad = 4 }
    [System.Flags] internal enum ChoiceInput { Auto = 0, Cycle = 1, Dropdown = 2 }
    internal enum ToggleStyle { Switch, Checkbox, OnOffButtons }
    internal enum KeyboardLayout { Full, Name, Numeric, Hex }
    internal enum StatusLevel { None, Ok, Warn, Error, Busy }
    internal enum ToastKind { Info, Success, Warning, Error }

    /// Where a menu/page/entry came from.
    internal enum EntryOrigin { Builtin, Bridge, AutoConfig }

    /// KeyBind variants (EntryKind.KeyBind).
    internal enum KeyBindKind { KeyCode, KeyboardShortcut }
}
