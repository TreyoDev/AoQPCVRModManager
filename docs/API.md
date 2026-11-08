# AoQ Mod Manager v2: menu API (`ModMenuBridge.cs`)

Give your mod its own menu in the AoQ Mod Manager without referencing the manager. Copy **one file**,
[`Bridge/ModMenuBridge.cs`](../Bridge/ModMenuBridge.cs), into your project. That's all.

- Everything in it is `internal`, in namespace `AoQMM`. Each mod has a private copy and no type is shared between mods.
- You don't reference `AoQModManager.dll` and you don't need a `[BepInDependency]` (a soft one is harmless).
- Without the Mod Manager every call does nothing. Your mod must still work through its `ConfigEntry`s, and those
  still show up in the v1 Mod Manager.
- The file compiles as C# 7.3, the default for `net46` SDK projects, so you don't need to change `LangVersion`.
- API family version: `ModMenu.ApiVersion = 1`.

## Quick start

```csharp
using AoQMM;

var menu = ModMenu.Menu("treyo.flytweaks", "Fly Tweaks")
    .Description("<b>Fly Tweaks</b> lets you glide or hover.")
    .Icon(ImageRef.Resource("FlyTweaks.icon.png"));

menu.Page("main", "Flying")
    .Toggle("Enabled", enabled)                               // ConfigEntry<bool>
    .Float("Speed", speed, 1f, 40f, 0.5f, "0.0").Unit("m/s")
    .Enum("Mode", mode).Tip("Glide keeps momentum, Hover stops in place.")
    .KeyBindName("Toggle key", hotkey)                        // string KeyCode name, "" = off
    .Trigger("Launch upwards", () => Launch(), "Go").HoldToRepeat()
    .Trigger("Reset everything", resetNow, "Reset").Confirm("Reset every Fly Tweaks setting?")
    .Status("Altitude", () => $"{Altitude():0} m");
```

Spec section 4.3 has a longer example. `tests/probes/_MMProbe/Plugin.cs` uses every call in this file.

## Rules

- **Threading.** Call from the main thread. `Awake` is fine.
- **Callbacks.** They run on the main thread inside the Mod Manager's try/catch, so an exception never reaches your
  code, Unity or the game.
  - The first failure of each row is logged once as a warning.
  - The error text is shown in red in the footer (getters only on their first failure).
  - A throwing getter keeps its last good value.
  - A throwing coroutine stops at the failing step.
- **Getters.** They run about 4x/s while the row is visible, so keep them cheap: no disk I/O, no `FindObjectsOfType`.
  For Unity objects use `x != null`, not `?.` or `??`. Never cache scene objects across scene loads.
- **Builders.** `PageBuilder` modifiers apply to the **last entry** of that page builder.
  - You can apply them right away (fluent) or later. A later `.Tip(...)` or `.When(...)` is picked up within about
    1 s, because the manager re-reads the message.
  - Adding entries to a page later also works.
- **Flags are UI hints only.** A `MasterOnly` action must still check that it runs on the master client.
- **No disk writes.** The manager never saves your config file. Widgets only set `entry.Value` when the user changes
  it, and BepInEx's `SaveOnConfigSet` writes it.

## Reference

### `ModMenu`

| member | what |
|---|---|
| `HostPresent`, `HostApiVersion` | the Mod Manager has attached to your assembly (0 without it) |
| `IsOpen`, `OpenMenuId` | the panel is open; the child menu shown right now (null when closed or on a home page) |
| `Menu(id, title)` | your child menu. Calling it again with the same id returns the same builder. Use a globally unique id: a second assembly using the same id is ignored, with a warning |
| `Open(menuId = null, pageId = null)` / `Close()` | open the home or your menu/page; close the panel |
| `Toast(text, kind, seconds)` | short message (0.5-30 s) |
| `Refresh()` | re-read getters and check `DynamicPages` revisions now |
| `Events(onOpened(menuId), onClosed)` | panel opened (with the shown child menu id, null = home) or closed |
| `AsButton(ConfigEntry<bool>)` | the auto config page shows this bool as a trigger (your `SettingChanged` resets it) |
| `HideInAutoConfig(ConfigEntryBase)` | leave this entry off the auto config page |

`Open`, `Close`, `Toast` and `Refresh` are dropped while no Mod Manager is attached. `Events`, `AsButton`,
`HideInAutoConfig` and every registration are kept and delivered when the manager attaches.

### `MenuBuilder`

| member | what |
|---|---|
| `Description(rich)` / `Icon(ImageRef)` | landing text, tab-column icon |
| `Shortcut(label = title, order = 100)` | retired, ignored: the manager adds only **Mods** to the game menu; menus open from inside it |
| `Hotkey("F2")` | flat-screen key that opens this menu, `""` = none. Call it again when your setting changes |
| `NamePrefix("DM_")` | prefix of the GameObject names (default `MM_`) |
| `Status(Func<string>)` | title-bar text while this menu is shown |
| `ViewSwitch(string[] views, Func<int> get, Action<int> set)` | buttons above the tabs |
| `HideAutoConfig()` | no "All settings" tab for your mod |
| `OnOpen(Action)` / `OnClose(Action)` | your menu became the shown one / stopped being it (several calls add up) |
| `Page(id, title, flags)` | a tab. The same id returns the same page builder. A page used as a `SubPage` target is not shown as a tab |
| `DynamicPages(Func<int> revision, Action<MenuBuilder> build)` | see below |

**DynamicPages.** `build` runs:
- once when the manager attaches;
- whenever `revision()` changes, checked 4x/s while your menu is shown, on open, and on `ModMenu.Refresh()`.

Each build replaces all pages of the menu. If the build throws, the previous pages stay (one warning). Messages sent
during a build are never queued, so repeated rebuilds cost no memory.

### `PageBuilder`

Page level: `Description(rich)`, `HeaderImage(ImageRef, heightMm = 60)`.

| group | calls |
|---|---|
| layout | `Header(text)`, `Separator()`, `Spacer(mm = 6)`, `Text(rich or Func<string>, maxLines = 0)`, `Image(ImageRef, heightMm = 0, caption)`, `Link(label, https url)`, `SubPage(label, pageId)` |
| status | `Status(label, Func<string>, refreshSeconds = 0.25)`, `Progress(label, Func<float> 0..1, Func<string> text)`, `Indicator(label, Func<StatusLevel>, Func<string> text)` |
| bool | `Toggle(label, ConfigEntry<bool>)`, `Toggle(label, get, set)`, `.Style(ToggleStyle)` |
| triggers | `Trigger(label, Action / Func<string> (footer) / Func<IEnumerator> (spinner) / ConfigEntry<bool> (bool-as-button), buttonText = "Run")`, `.Confirm(prompt = null)` (null = "Confirm?" second click), `.HoldToRepeat(delay, interval)`, `.HoldToActivate(seconds)`, `.Cooldown(seconds)` |
| numbers | `Int(label, entry or get/set, min, max, step = 1)`, `Float(label, entry or get/set, min, max, step = 0, format = "0.##")`, `.Inputs(NumberInput)`, `.Unit(s)`, `.StepChoices(...)`, `.LogScale()`. Values are clamped to min..max |
| choices | `Enum<T>(label, entry or get/set)` (a `[Flags]` enum becomes a checklist), `Choice(label, string[] options, ConfigEntry<string> or Func<int>/Action<int> index)`, `.Inputs(ChoiceInput)`, `.OptionText(Func<int,string>)` |
| text | `TextField(label, entry or get/set)`, `.Presets(...)`, `.MaxLength(n)`, `.Validate(Func<string,string> errorOrNull)`, `.Password()`, `.Layout(KeyboardLayout)`, `StringList(label, entry, separator = ',')` |
| color, vectors, binds | `Color(label, entry or get/set, alpha)`, `.Swatches(...)`, `Vector(label, ConfigEntry<Vector3> or get/set, step)`, `Vector2(label, get, set, step)`, `.Range(min, max)`, `.Capture(label, Func<Vector3>)`, `KeyBind(label, ConfigEntry<KeyCode> or ConfigEntry<KeyboardShortcut>)`, `KeyBindName(label, ConfigEntry<string>)`, `ControllerBind(label, ConfigEntry<string>)` ("LTouch:One") |
| any entry | `Setting(ConfigEntryBase, label = key)`: the widget is chosen like on the auto config page |
| collections | `List<T>(title, items, describe)` then `.Action(label, run, flags, visible, tooltip)`, `.ItemIcon(...)`, `.MaxItems(n = 200)`, `.End()`. `Table<T>(title, columns, items, cells)` then `.RowAction(label, run, flags)`, `.Sortable()`, `.MaxRows(n = 200)`, `.End()` |
| modifiers (last entry) | `Tip`, `Info` ((i) popup), `Icon`, `Badge(text, color)`, `Flags(...)` (adds), `MasterOnly`, `InRoomOnly`, `OfflineOnly`, `Advanced` (`Private` is retired: accepted, ignored), `When(Func<bool> visible)`, `EnabledWhen(Func<bool>, whyNot)`, `OnChanged(Action)` (after a user change or trigger run), `Id(stableName)` |
| advanced | `Raw(kind, label, keys)` sends any entry kind with raw wire keys. `LastWire` is the last entry's dictionary |

A getter/setter entry without a setter is read-only. An `http://` link and a trigger without an action are greyed out
with the reason in the footer.

### `ImageRef`

`File(path)` (absolute, or relative to **your DLL's folder**), `Resource(name, asm = your assembly)` (full manifest
name), `Texture(Texture2D)`, `Sprite(Sprite)`. The manager never destroys textures or sprites you pass in. Images
decode on first view. A missing file shows a grey placeholder and logs once.

## How it works

1. Every call builds a `Dictionary<string, object>` message. Until the manager attaches, registrations wait in your
   assembly's queue.
2. The manager looks for the type `AoQMM.ModMenu` in every assembly. It checks the ones already loaded at its
   `Awake`, each new one on `AppDomain.AssemblyLoad`, all of them again at `Start`, and once more 5 s later.
3. When it finds one it calls `private static int __AoQMMAttach(Func<object, object> host, int hostApi)`.
4. The bridge replays the queue, drops it, and from then on sends straight to the host. The manager logs
   `attached to <Assembly> (<n> queued)`.
5. Load order doesn't matter. A mod that loads before the manager is replayed; one that loads after is attached
   before its `Awake` runs.

The manager keeps every dictionary **by reference**. Each modifier bumps the dictionary's `rev` counter. The manager
re-reads changed dictionaries at the end of the frame they arrived in, once a second, and whenever the renderer binds
or refreshes a row.

## Wire format (API family 1)

This section is for the host and for anyone writing a bridge in another language. A message is a
`Dictionary<string, object>`; the host never changes it. Delegates and BCL/Unity/BepInEx objects (`ConfigEntryBase`,
`Type`, `Texture2D`, `Color`, `Vector3`) are passed as they are. Mod-defined types never cross assemblies: the bridge
wraps them as `object` or `int` delegates.

**Every message** has these keys:

| key | type | |
|---|---|---|
| `api` | int | bridge API family (1) |
| `op` | string | `menu`, `page`, `entry`, `control`, `query` |
| `seq` | int | per-assembly sequence number |
| `owner`, `location` | string | assembly name and DLL path. `location` is the base folder for relative image paths |
| `rev` | int | bumped on every later change; the host re-reads when it differs |
| `dyn` | bool | sent during a `DynamicPages` build (never queued) |

**`menu`**: `menu` (id), `title`, `description`, `icon` (image), `shortcut` (bool), `shortcutLabel`, `shortcutOrder` (int) (the three shortcut keys are ignored),
`hotkey`, `prefix`, `status` (`Func<string>`), `views` (`string[]`), `getView` (`Func<int>`),
`setView` (`Action<int>`), `hideAutoConfig` (bool), `onOpen`/`onClose` (`Action`), `dynRevision` (`Func<int>`),
`dynBuild` (`Action`, which runs the mod's build).

**`page`**: `menu`, `page` (id), `title`, `flags` (int), `description`, `headerImage` (image), `headerImageHeight`
(float).

**`entry`**: `menu`, `page`, `kind`, `label`, `flags` (int, `EntryFlags` bits), plus the kind keys below.

Modifier keys, which can be set on any kind:

| key | type |
|---|---|
| `tooltip`, `info`, `whyNot`, `id` | string |
| `icon` | image |
| `badges` | `List<object>` of `{text, color: Color}` |
| `visible`, `enabled` | `Func<bool>` |
| `changed` | `Action` |

Value kinds take either `entry` (`ConfigEntry<T>`) or `get`/`set` (`Func<T>`/`Action<T>`).

| kind | keys |
|---|---|
| `header` `separator` | (label = header text) |
| `spacer` | `mm` |
| `text` | `text` (string) or `textGetter` (`Func<string>`), `maxLines` |
| `image` | `image`, `height`, `caption` |
| `link` | `url` (https only) |
| `subpage` | `target` (page id) |
| `status` | `value` (`Func<string>`), `refresh` |
| `progress` | `value01` (`Func<float>`), `text` (`Func<string>`) |
| `indicator` | `level` (`Func<int>`, `StatusLevel`), `text` |
| `toggle` | value bool, `style` (int) |
| `trigger` | `run` (`Action`) / `runText` (`Func<string>`) / `runCoroutine` (`Func<IEnumerator>`) / `entry` (`ConfigEntry<bool>`), `button`, `confirm` (bool), `confirmPrompt`, `repeatDelay`, `repeatInterval`, `hold`, `cooldown` |
| `int` `float` | value int/float, `min` `max` `step` (double), `format`, `unit`, `inputs` (int), `stepChoices` (`float[]`), `log` (bool) |
| `enum` | `type` (`System.Type`), value `object` (boxed enum), `inputs`, `optionText` (`Func<int,string>`) |
| `choice` | `options` (`string[]`), value `string` (entry) or `int` index (get/set), `inputs`, `optionText` |
| `textfield` `keybindname` `controllerbind` | value string, `presets` (`string[]`), `maxLength`, `validate` (`Func<string,string>`), `password`, `layout` (int) |
| `stringlist` | value string, `separator` (string, first char) |
| `color` | value `Color`, `alpha`, `swatches` (`Color[]`) |
| `vector` | `dims` (2/3), value `Vector2`/`Vector3`, `step`, `min`/`max` (`Vector3`), `captureLabel`, `capture` (`Func<Vector3>`) |
| `keybind` | `entry` (`ConfigEntry<KeyCode>` or `ConfigEntry<KeyboardShortcut>`) |
| `setting` | `entry` (`ConfigEntryBase`) |
| `list` | `items` (`Func<IEnumerable>`), `describe` (`Func<object,string>`), `actions` (`List<object>` of `{label, run: Action<object>, flags, visible: Func<object,bool>, tooltip}`), `itemIcon` (`Func<object,object>` returning an image), `maxItems` |
| `table` | `columns` (`string[]`), `items`, `cells` (`Func<object,string[]>`), `actions` (`{label, run, flags}`), `sortable`, `maxRows` |

**image**: `{src: "file", path}`, `{src: "resource", name, assembly}`, `{src: "texture", texture}` or
`{src: "sprite", sprite}`.

**`control`**: `control` is one of:
- `open` (`menu`, `page`), `close`, `refresh`;
- `toast` (`text`, `kind` int, `seconds`);
- `events` (`onOpened`: `Action<string>`, `onClosed`: `Action`);
- `asButton` / `hideInAutoConfig` (`entry`).

**`query`**: `query` is `isOpen` (returns bool), `openMenuId` (string or null) or `hostVersion` (string).

**Compatibility rules:**
- An unknown `kind` becomes a placeholder row "needs a newer Mod Manager" (logged once per kind).
- Unknown keys, unknown `op`s and unknown `control`s are ignored.
- An older bridge always works with a newer host.
- `ApiVersion` changes only for breaking changes.

## For other Mod Manager packages (host side)

- `Bridge/BridgeHost.cs` turns messages into `Model` objects in `MenuRegistry`, with `Origin = Bridge`.
  - Each `EntryDef` keeps its dictionary in `Wire` and has `Resync` installed. Call `e.Resync(e)` before binding a row
    and on its 4 Hz refresh. It is cheap when nothing changed.
  - Mod delegates are already wrapped. `Get`, `Set`, `Trigger.Run`/`RunText`/`RunCoroutine`, list actions,
    validators and gates never throw.
  - A failure sets `e.LastError`, increments `e.FailureCount`, is logged once, and (for user actions) calls
    `INavigator.ShowError`. Compare `FailureCount` before and after a call to tell success from failure. Don't
    overwrite the footer with a success result after a failure.
- The renderer calls `EntryDef.OnChanged` after a successful `Set` or trigger run. The bridge does not call it itself.
- `MenuDef.OnOpen`/`OnClose` stay null for bridge menus. `BridgeHost` calls the mod's handlers by watching
  `INavigator.IsOpen`/`CurrentMenu` every frame, and fires `ModMenu.Events` the same way.
- `DynamicPages` installs `MenuDef.PagesRevision`/`RebuildPages`. `EnsurePagesBuilt(false)` is idempotent, so the
  navigator may call it too.
- `Bridge/SettingMapper.cs`: `PageBuilder.Setting()` uses `SettingMapper.Map`. The auto config package can plug in
  its mapper through `SettingMapper.Override`. Without it, `Default` maps the spec 4.4 table without the heuristics.
- `Bridge/SettingMapper.cs` also has `AutoConfigHints`: `IsExplicitButton(entry)` (`AsButton` or a `"button"` /
  `"aoqmm:button"` description tag), `IsHidden(entry)` and `Revision`.
- Test builds have `TestHooks.Bridge*` (`Bridge/TestHooks.Bridge.cs`): `BridgeStatus`, `BridgeDump`, `BridgePage`,
  `BridgeEntry`, `BridgeSet`, `BridgeRun`, `BridgeListAct`, `BridgeCapture`, `BridgeValidate`, `BridgeRebuild`,
  `BridgeHint`.
