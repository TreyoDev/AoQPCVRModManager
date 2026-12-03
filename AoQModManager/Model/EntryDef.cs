// AoQ Mod Manager v2: one row of a page (WP1).
// Every page (home pages, auto config, API child menus) is a list of EntryDef drawn by the widget kit.
//
// Shape: common fields on EntryDef + one kind-specific spec object (Number, Choice, Text, ...), null when unused.
// Values go through untyped Get/Set (boxed): widgets convert with the spec's ValueType. Delegates supplied by mods
// are called by the UI inside try/catch (EntryDef.Fail records the first failure); a getter must be cheap.
//
// Live data (spec 4.1): bridge entries keep their wire dictionary by reference in Wire. WP4's WireReader installs
// Resync, which the renderer calls before (re)binding a row and at the 4 Hz refresh of visible rows, so modifiers a
// mod applies after registration show up. Builtin/auto-config entries leave Wire/Resync null.
using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Model
{
    internal sealed class BadgeDef
    {
        internal string Text;
        internal Color Color;
        internal bool HasColor;   // false = Theme picks the colour from the text (HOST/MP/SP/UPDATE/...)
        internal BadgeDef(string text) { Text = text; }
        internal BadgeDef(string text, Color color) { Text = text; Color = color; HasColor = true; }
    }

    internal sealed class EntryDef
    {
        // ---- identity
        internal EntryKind Kind;
        internal string UnknownKind;          // Kind == Unknown: the kind string from the newer bridge
        internal string Id;                   // Id(...) override; else names come from Label (UI/Naming.cs)
        internal bool PinBottom;              // drawn under the scrolling rows, always visible (at most Panel.MaxPinned per page)
        internal string Label;
        internal EntryOrigin Origin;
        internal string OwnerName;            // mod display name, for logs ("Toggle 'Fly' of SomeMod threw ...")

        // ---- modifiers (spec 4.2 "modifiers for the last entry")
        internal string Tooltip;
        internal string Info;                 // (i) -> Info popup, rich text
        internal ImageRef Icon;
        internal List<BadgeDef> Badges;       // custom badges; flag badges are derived by Gates.BadgesFor
        internal EntryFlags Flags;
        internal Func<bool> Visible;          // null = visible
        internal Func<bool> Enabled;          // null = interactable
        internal string WhyNot;               // footer text when Enabled() is false
        internal Action OnChanged;            // after a successful Set / trigger run

        // ---- value access (value kinds)
        internal Type ValueType;              // bool, int, float, string, enum type, Color, Vector2/3/4, KeyCode, ...
        internal Func<object> Get;
        internal Action<object> Set;
        internal ConfigEntryBase Config;      // set when the entry is backed by a ConfigEntry (Setting/auto config)

        // ---- kind-specific (exactly one is set for kinds that need it)
        internal LayoutSpec Layout;           // Header Separator Spacer Text Image Link SubPage
        internal StatusSpec Status;           // Status Progress Indicator ReadOnlyValue
        internal ToggleSpec Toggle;
        internal TriggerSpec Trigger;
        internal NumberSpec Number;           // Int Float
        internal ChoiceSpec Choice;           // Choice Flags
        internal TextSpec Text;               // TextField StringList KeyBindName ControllerBind
        internal ColorSpec Color;
        internal VectorSpec Vector;
        internal KeyBindSpec KeyBind;
        internal ListSpec List;
        internal TableSpec Table;

        // ---- bridge live data (WP4)
        internal IDictionary<string, object> Wire;
        internal Action<EntryDef> Resync;

        // ---- runtime state owned by the UI (not part of the definition)
        internal string LastError;            // shown in red in the footer
        internal bool FailureLogged;          // first failure per entry is logged, later ones only counted
        internal int FailureCount;

        internal EntryDef(EntryKind kind, string label) { Kind = kind; Label = label; }

        internal EntryDef AddBadge(BadgeDef b) { (Badges ?? (Badges = new List<BadgeDef>())).Add(b); return this; }

        /// Records a callback failure. Returns true the first time (the caller logs it once).
        internal bool Fail(Exception e)
        {
            FailureCount++;
            LastError = e is System.Reflection.TargetInvocationException t && t.InnerException != null ? t.InnerException.Message : e.Message;
            if (FailureLogged) return false;
            FailureLogged = true;
            return true;
        }

        public override string ToString() => Kind + " '" + Label + "'" + (OwnerName != null ? " of " + OwnerName : "");
    }

    // ------------------------------------------------------------------ kind specs

    internal sealed class LayoutSpec
    {
        internal string RichText;             // Header/Text static text
        internal Func<string> RichTextGetter; // Text(Func<string>)
        internal int MaxLines;                // Text: 0 = grow, > 0 = scroll in place after that many lines
        internal float HeightMm;              // Spacer height; Image height (0 = from aspect)
        internal ImageRef Image;              // Image
        internal string Caption;              // Image
        internal string Url;                  // Link (https only, opens after confirm)
        internal string PageId;               // SubPage target
    }

    internal sealed class StatusSpec
    {
        internal Func<string> Value;          // Status text / Progress text / Indicator text / ReadOnlyValue
        internal Func<float> Value01;         // Progress
        internal Func<StatusLevel> Level;     // Indicator
        internal float RefreshSeconds = 0.25f;
    }

    internal sealed class ToggleSpec
    {
        internal ToggleStyle Style;
    }

    internal sealed class TriggerSpec
    {
        // exactly one of the four is set
        internal Action Run;
        internal Func<string> RunText;                 // returned text goes to the footer
        internal Func<IEnumerator> RunCoroutine;       // spinner until done
        internal ConfigEntry<bool> ButtonEntry;        // bool-as-button: click sets Value = true

        internal string ButtonText = "Run";
        internal bool Confirm;                         // Confirm() modifier present
        internal string ConfirmPrompt;                 // null = inline "Confirm?" second click; text = confirm popup
        internal float RepeatDelay, RepeatInterval;    // HoldToRepeat (0 = off)
        internal float HoldSeconds;                    // HoldToActivate (0 = off)
        internal float CooldownSeconds;
        internal bool Silent;                          // navigation buttons: no "Done: <label>" footer line

        // auto config bool-as-button detection (spec 4.4): which rule matched, and the 1 s self-correction state
        internal string DetectedBy;                    // null = explicit API trigger
        internal bool ConvertedToToggle;               // the mod didn't reset the value: shown as a toggle this session

        // runtime
        internal float CooldownUntil;
        internal bool Running;                         // coroutine in progress
    }

    internal sealed class NumberSpec
    {
        internal bool Integer;
        internal double Min = double.NegativeInfinity, Max = double.PositiveInfinity;
        internal bool HasRange => !double.IsInfinity(Min) && !double.IsInfinity(Max);
        internal double Step;                 // 0 = derived from the range
        internal string Format = "0.##";
        internal string Unit;
        internal NumberInput Inputs;          // Auto = Stepper|Numpad (+Slider with a range)
        internal float[] StepChoices;         // step precision chooser (x10 / /10 like v1 when null)
        internal bool LogScale;
        internal bool Percent;                // ShowRangeAsPercent
    }

    internal sealed class ChoiceSpec
    {
        internal Func<string[]> Options;      // display options (re-read while visible)
        internal Func<int> GetIndex;
        internal Action<int> SetIndex;
        internal Func<int, string> OptionText;// display override
        internal ChoiceInput Inputs;          // Auto = Cycle|Dropdown
        internal EntryDef Pair;               // builtin only: a second Choice drawn as a dropdown in the same row (Mods list Show + Sort)
        // Flags (checklist): bit value per option; GetIndex/SetIndex unused, Get/Set carry the enum value
        internal long[] FlagValues;
    }

    internal sealed class TextSpec
    {
        internal string[] Presets;
        internal int MaxLength;               // 0 = unlimited
        internal Func<string, string> Validate;   // error text or null
        internal bool Password;
        internal KeyboardLayout Layout;
        internal char Separator = ',';        // StringList
    }

    internal sealed class ColorSpec
    {
        internal bool Alpha;
        internal Color[] Swatches;
    }

    internal sealed class VectorSpec
    {
        internal int Dimensions = 3;          // 2, 3, 4 (Quaternion is shown as a 3D Euler vector)
        internal bool IsQuaternion;
        internal float Step = 0.1f;
        internal Vector4 Min = new Vector4(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        internal Vector4 Max = new Vector4(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        internal string CaptureLabel;
        internal Func<Vector3> Capture;
    }

    internal sealed class KeyBindSpec
    {
        internal KeyBindKind Kind;
    }

    internal sealed class ListActionDef
    {
        internal string Label;
        internal Action<object> Run;
        internal EntryFlags Flags;
        internal Func<object, bool> Visible;
        internal string Tooltip;
    }

    internal sealed class ListSpec
    {
        internal Func<IEnumerable> Items;     // re-enumerated while visible, matched with Equals
        internal Func<object, string> Describe;
        internal List<ListActionDef> Actions = new List<ListActionDef>();
        internal Func<object, ImageRef> ItemIcon;
        internal int MaxItems = 200;
        // runtime
        internal object Selected;
    }

    internal sealed class TableSpec
    {
        internal string[] Columns;
        internal Func<IEnumerable> Items;
        internal Func<object, string[]> Cells;
        internal List<ListActionDef> RowActions = new List<ListActionDef>();
        internal bool Sortable;
        internal int MaxRows = 200;
        // runtime
        internal int SortColumn = -1;
        internal bool SortDescending;
    }
}
