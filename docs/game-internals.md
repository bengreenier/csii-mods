# Game internals the Better Asset Menu relies on

The mod uses several parts of Cities: Skylines II that aren't part of the
public modding typings (`BetterAssetMenu/UI/types`). They were found by reading the
game's UI bundle (`Cities2_Data/Content/Game/UI/index.js`, minified) and
reflecting over `Game.dll`. Game updates can rename or change them without
notice.

**After a game update, check this list first.** Each entry says where it's
used, what breaks if it changes, and how to re-find it.

Start with `npm run check-game` (in `BetterAssetMenu/UI`; needs `ilspycmd`). It
confirms that the UI modules, `cs2/bindings` members and vanilla bindings the UI
uses still exist in the game's bundle, and that the private `Game.dll` members
the C# reads by reflection are still there. It also fingerprints the vanilla
methods the mod copies or depends on (`ToolbarUISystem.BindAssets` and the
filters, `ToolSystem`'s info view path): `CHANGED` names what to compare. After
comparing, `npm run check-game -- --update-baseline` records the new
fingerprints. What it can't check (behaviour, input timing, the bulldozer's
group) is still in the sections below.

> Tip: searching `index.js` works best with a small Node script
> (`s.indexOf(...)` and print a slice). Regex over the 2 MB single line is very
> slow. Module paths appear as `Q.add("<path>", { get Export(){...} })`.

## Contents

- [UI module registry paths](#ui-module-registry-paths)
- [Binding names](#binding-names)
- [Escape, "Back" and the pause menu (input isolation)](#escape-back-and-the-pause-menu-input-isolation)
- [Keyboard focus and hasInputFieldFocus](#keyboard-focus-and-hasinputfieldfocus)
- [Hidden UI (free camera) and other screens](#hidden-ui-free-camera-and-other-screens)
- [Tool info views ("Show info views for menu selections")](#tool-info-views-show-info-views-for-menu-selections)
- [The bulldozer ("Bulldozer in the menu")](#the-bulldozer-bulldozer-in-the-menu)
- [Search filter data (assetMeta)](#search-filter-data-assetmeta)
- [Per-save data (favorites, collections)](#per-save-data-favorites-collections)
- [Find It](#find-it)
- [Nested categories (ExtraLib / Extra Assets Importer)](#nested-categories-extralib--extra-assets-importer)
- [Platter](#platter)
- [Caches](#caches)
- [Other runtime quirks](#other-runtime-quirks)
- [Log messages](#log-messages)

## UI module registry paths

| Module path | Export | Used in | If it breaks |
|---|---|---|---|
| `game-ui/common/input-events/input-controller.ts` | `useInputController` | `modal-input.ts` (`useModalInput`), driven by `isolateInput` from `BetterAssetMenuUISystem` | Guarded. Logs `useInputController not found` to `UI.log`; the menu works, but see the [pause-menu bug](#escape-back-and-the-pause-menu-input-isolation) |
| `game-ui/game/components/toolbar/top/toolbar-button-strip/toolbar-button-strip.tsx` | `ToolbarButtonStrip` | `hide-vanilla.tsx` (`trimStrip`) | Guarded (try/catch). The vanilla tab strip is no longer hidden |
| `game-ui/game/components/asset-menu/asset-menu.tsx` | `AssetMenu` | `hide-vanilla.tsx` | Same; the vanilla asset panel shows again |
| `game-ui/game/components/asset-menu/console-asset-menu.tsx` | `ConsoleAssetMenu` | `hide-vanilla.tsx` | Same, for the gamepad UI |
| `game-ui/game/components/toolbar/toolbar.module.scss`, `toolbar-legacy.module.scss` | `classes` (`toolbar`, `bulldozeBar`) | `views/sidebar/toolbar-insets.ts` | Guarded. The docked sidebar uses fixed insets (`layout.ts`), right only for the default interface at toolbar scale 100% |
| `game-ui/game/components/right-menu/right-menu.module.scss` | `classes` (`rightMenu`) | `views/sidebar/toolbar-insets.ts` | Same, for the right-hand buttons column |

Runtime exports that differ from the typings:

- `cs2/l10n` exports **`useLocalization`**, while the typings say
  `useCachedLocalization`. Handled in `localization.ts`.
- Enums in `cs2/bindings` (e.g. `ToolbarItemType`) are type-only and may not
  exist at runtime. The mod compares their numeric or string values instead.

## Binding names

Used through `cs2/bindings` / `cs2/api`:

- `toolbar.*`: `toolbarGroups$`, `assetCategories$`, `assets$`, `themes$`,
  `selectAssetMenu`, `selectAssetCategory`, `selectAsset`,
  `clearAssetSelection`, `setSelectedThemes` (the "Reset vanilla theme
  filter" button, with `CityConfigurationSystem.defaultTheme` from C#).
- `prefab.*`: `prefabDetails$`, `themes$`.
- `selectedInfo.clearSelection` and `map.disableMapTileView`.
- `app.setClipboard(text)` ("Copy ... link" in the context menu): C#
  `AppBindings.SetClipboard`, which sets `GUIUtility.systemCopyBuffer`.
- DLC Steam pages (`BetterAssetMenu.dlcSteamApps`, `BetterAssetMenuUISystem.StoreLinks.cs`):
  `Asset.dlc` is `Media/DLC/<name>.svg`, with `<name>` from
  `PlatformManager.GetDlcName`. Each DLC's Steam app ID is resolved as the
  game's Steam backend does (`SteamworksPlatform.RemapDLCs`):
  - `Game.Dlc.SteamworksDlcsMapping.Lookup` first (the oldest DLCs: Landmark
    Buildings, San Francisco Set, Bridges & Ports);
  - then the `steamAppId` in the DLC's attributes (`DlcHelper.GetDlcAttributes()`,
    loaded from each DLC's content `.ntl` file), via
    `DlcAttributeExtension.GetSteamAppId`.

  This is static data, available on any launcher (needs `Colossal.PSI.Common`
  and `Colossal.PSI.Steamworks` references). DLCs without an ID get no link
  action. A failure logs `Could not resolve DLC Steam app IDs`.

The mod replays vanilla's toolbar-button click sequence (see
`activateToolbarItem`). If the vanilla sequence changes, compare it with the
`toolbar-button-strip.tsx` source in `index.js`.

Localization keys:
- `Assets.NAME[<prefab name>]`: asset, menu and category titles.
- `ToolOptions.TOOLTIP_TITLE[<theme name>]`: theme titles.
- `Assets.NAME[<asset pack name>]`: asset pack titles (as in vanilla's pack
  filter buttons).

## Escape, "Back" and the pause menu (input isolation)

**Code:**
- `useModalInput` in `modal-input.ts`; `MenuShell` (`shell.tsx`, always
  mounted, owns the isolation) and `MenuSession` (`session.tsx`, the open
  menu: its search field, focus and blur on close);
- the `isolateInput` binding in `BetterAssetMenuUISystem.cs`.

C# sources below were read by decompiling `Game.dll` with ILSpy
(`ilspycmd -p -o <out> -r <Managed> <Managed>/Game.dll`).

### How the game routes Escape

1. **UI input stack (JS).** The UI keeps a stack of UI actions ("Back",
   "Pause Menu", panel hotkeys, …). React components contribute through
   **input controllers**: `useInputController(state, transformer)` in
   `game-ui/common/input-events/input-controller.ts`. Each transformer edits the
   stack, and the root rebuilds it whenever a controller attaches, detaches or
   changes.
2. **Sync to C#.** For each action whose stack position or context changed,
   the UI calls `input.setActionPriority(action, context, index)`. It keeps a
   per-action cache; see `setInputActionPriority` in
   `game-ui/common/input-events/input-bindings.ts`.
3. **`Game.UI.InputActionBindings` (C#)** turns priorities into enabled input
   actions:
   - Priority changes (plus action or control-scheme changes) mark it dirty.
   - `Update()` then runs `ResolveConflicts()`. For each UI action,
     `ActionState.UpdateState()` sets `DisabledMaskMismatch` when
     `availableDevices & InputManager.instance.mask & m_Mask == 0`; otherwise
     `Enabled` or `DisabledNoConsumer`.
   - Keys shared by several actions (Escape is "Back" and "Pause Menu") are
     resolved by priority.
   - The result enables or disables each action's `InputActivator`, which feeds
     `ProxyAction.UpdateState()`.
4. **`InputManager.mask`** (internal) is recomputed **every frame** in
   `InputManager.Update()` via `RefreshActiveControl()` /
   `GetMaskForControlScheme()`. With keyboard and mouse it's
   `hasInputFieldFocus ? Mouse : Keyboard | Mouse` (0 while an overlay is
   active).
   - **A mask change does not mark `InputActionBindings` dirty.** Only a
     priority, action or control-scheme change does.

### The bug this handles

1. The menu's hidden search field takes keyboard focus. That sets
   `InputManager.hasInputFieldFocus` (from
   `Game.SceneFlow.UserInterface.OnTextInputTypeChanged`), so the global mask
   drops the keyboard.
2. Any UI action resolve while the menu is open marks keyboard-only actions
   such as "Shortcuts/Pause Menu" `DisabledMaskMismatch`. This is expected.
3. When the menu closes, whatever priority change the close causes triggers a
   resolve **in the same frame or the next one**. That's before
   `InputManager.Update()` has put the keyboard back in the mask, so
   "Pause Menu" is resolved as disabled again.
4. The mask then recovers, but nothing marks the bindings dirty. "Pause Menu"
   stays disabled and **Escape no longer opens the pause menu**, until
   something unrelated changes UI priorities, e.g. opening a vanilla panel.

Two earlier attempts didn't work, and neither will their equivalents:
- **Blurring the field on unmount:** focus was already released correctly.
- **Clearing and restoring the stack on unmount** (a barrier tied to the open
  menu): the resolve still ran before the mask recovered.

Log evidence, from temporary `[escape-debug]` logging:

| Moment | Pause Menu action |
|---|---|
| before opening | `Shortcuts/Pause Menu: enabled=True mask=Keyboard` |
| menu open, field focused | `enabled=False` |
| after closing (old code) | stays `enabled=False`, with `fieldFocus=False` |

### The fix: a barrier that is released late

`useModalInput` works like vanilla's `InputActionBarrier`
(`game-ui/common/input-events/input-action-barrier.tsx`, which vanilla
`TextInput` wraps itself in while focused):
- It's an input controller whose transformer removes every action except
  `Debug UI`.
- It then pushes the menu's own `Back` handler, which reaches the open menu
  through `backRef`.

While it's active, Escape can only mean the menu's Back, and vanilla UI hotkeys
can't fire underneath the menu.

**When it's active is decided in C#** (`isolateInput` in `BetterAssetMenuUISystem`):
- It turns **on** when the menu opens.
- After the menu closes, it turns **off** only once `hasInputFieldFocus` has
  been false for **2 frames** (`kFocusClearFramesBeforeRelease`). By then
  `InputManager.Update()` has restored the keyboard in the mask.
- Releasing it changes every action's priority, so `InputActionBindings`
  re-resolves against the restored mask, and "Pause Menu" is enabled again.

During those few frames after closing, Escape does nothing: the stack holds
only the menu's `Back`, and `backRef` is null, so it isn't consumed.

It uses `useInputController` with `AlwaysActive` (numeric `2`) and `Disabled`
(`0`) rather than the barrier component itself. The barrier is `ActiveOnFocus`,
which follows the game's own focus tree, and the menu's hidden `<input>` isn't
part of that tree.

### The sidebar: isolated only while typing

The sidebar (a persistent view, `docs/ui-architecture.md`) stays open while
its field is unfocused, and the game must have its input then. C# isolates
while `IsTyping`: the menu is open and either it's a modal view or the
sidebar's field reports focus (`setSearchFocused`). Every blur releases
isolation through the same late path as closing (2 frames of clear
`hasInputFieldFocus`), so "Pause Menu" is re-resolved with the keyboard back.
The accept key is read only while `IsTyping`.

Checked in game (1.6.2f1, 2026-11-01): after picking from the sidebar, or a
click on the city, a single Escape cancels the tool or opens the pause menu.

### Caveats

- **Transformer order:** the root applies transformers in attach order. The
  controller attaches when isolation turns on, after the vanilla UI's, so it
  clears everything registered earlier. A vanilla controller that attaches
  *while isolated* would add its actions after it. This is rare: the menu's
  backdrop blocks clicks.
- **Escape while typing:** with the search field focused, the keyboard doesn't
  reach C# actions, so Escape is handled directly in the field's `onKeyDown`
  (as vanilla `TextInput` does). The stack's "Back" covers the unfocused case,
  e.g. mid-click. A 100 ms debounce stops one press from stepping back twice.
- **Release condition:** if a future update stops refreshing the mask every
  frame, 2 frames may not be enough. Check `InputManager.Update()`.

### If a game update breaks this

Symptoms:
- Escape opens the pause menu while the menu is open; or
- the pause menu won't open after closing the menu; or
- `UI.log` says `useInputController not found`.

What to check:
1. **UI input controller:** in `index.js`, find
   `Q.add("game-ui/common/input-events/input-controller.ts"`. Confirm
   `useInputController` and `InputControllerState` (`Disabled` 0,
   `AlwaysActive` 2). Find the input stack class (it has `push(e,t,n)`,
   `removeWhere(e)`, `dispatchInputEvent`) and confirm
   `push(action, context, callback)`.
2. **C# conflict resolution:** decompile `Game.UI.InputActionBindings` and
   `Game.Input.InputManager`. Check what marks conflicts dirty and how
   `ResolveConflicts` uses `InputManager.mask`. If a mask change now marks it
   dirty, the delayed release is no longer needed (but it's harmless).
3. **Live state:** temporarily log `InputManager.instance.actions` filtered to
   `Back` / `Pause` / `Cancel` (`enabled`, `mask`) each frame, together with
   `hasInputFieldFocus` and `isolateInput`. On the UI side, log
   `useContext(InputRootContext).stack._items`. Compare before opening, while
   open, and after closing with Escape.

## Clicks and the game's main screen

`game-main-screen` and its parent set `pointer-events: none`, so clicks on
empty screen reach the city. Anything appended to `Game` inherits that and
isn't hit-tested at all (clicks land on the city through it). The modal
views' backdrop sets `pointer-events: auto`; the sidebar's zero-size root
(`.overlay` in `shared.module.scss`) does too. With that set, clicks on the
sidebar don't reach the active tool underneath.

## Keyboard focus and hasInputFieldFocus

- A focused DOM `<input>` sets `Game.Input.InputManager.hasInputFieldFocus`,
  which blocks keyboard input actions, **including the mod's own actions**.
- `BetterAssetMenuUISystem` therefore reads bound keys directly while the menu is
  open: `InputSystem.FindControl(binding.path)` on `ProxyAction.bindings`,
  including modifiers.
  - "Open menu" (action `OpenBetterAssetMenu`; saved bindings are keyed by the
    action id, so renaming it resets the player's binding) only opens, so it's only
    needed while the menu is closed, when the field isn't focused: it's read
    as a normal action.
  - The "Accept suggestion / pick result" action is **only** read this
    way. It stays disabled (its binding is just data) and has its own usage,
    `BetterAssetMenuSearch`, so it never conflicts with game shortcuts. It fires the
    `acceptSuggestion` UI event.
- Collection prompts also accept Enter directly in the field's `onKeyDown`.
  Previously that handler discarded Enter and depended entirely on the C#
  accept event, leaving naming stuck when that event wasn't delivered. Search
  still uses only the rebindable C# event. Prompts handle either route through
  one handler, ahead of completion/row selection, and suppress a duplicate
  delivery for 100 ms even after returning to the previous search (otherwise
  one Enter could create a collection and place the result behind the prompt).
- The field is blurred in a layout-effect cleanup before it unmounts, matching
  vanilla, which blurs text fields on Escape/Enter.

## Hidden UI (free camera) and other screens

The game's "hide UI" is a screen, not a CSS toggle:
`GameScreenUISystem.activeScreen` (binding `game.activeScreen`) becomes
`GameScreen.FreeCamera` (1). The key for it, and photo mode's "Hide UI"
button (`showFreeCameraScreen` / `setActiveScreen(freeCamera)` in the UI
bundle), both go there. The in-game UI (`GameMainScreen`) isn't drawn then.
The pause menu, save/load and options are screens 10-14.

Our menu can't be seen with the UI hidden. But while it's open, its focused
search field blocks every game keyboard action (see above). That would
silently swallow WASD and every other key. So `BetterAssetMenuUISystem.OnUpdate`
closes the menu, and won't open it, unless `activeScreen` is
`GameScreen.Main`, and `gameMode` is `Game` too. Closing goes through the
normal path: the UI unmounts the field (blurring it first), and input
isolation is released once the focus has been clear for a few frames.

`GameScreenUISystem.SetScreen` is fingerprinted by `npm run check-game`.

- **If a game update breaks this:** check that `GameScreen.Main` is still
  the in-city screen and `FreeCamera` still means the UI is hidden
  (decompile `Game.UI.InGame.GameScreenUISystem`).

## Tool info views ("Show info views for menu selections")

**Code:** `ToolInfoviewSystem.cs`, which holds two systems.
**Setting:** `ShowToolInfoviews` (default on, which is vanilla behaviour).

How vanilla works (decompiled `Game.Tools`):

1. `ToolSystem.OnUpdate` runs the `PreTool` phase, then `ToolUpdate()`, then the
   `PostTool` phase.
2. Inside `ToolUpdate()`, the `ToolUpdate` phase runs first. There, tools
   (`NetToolSystem`, `ObjectToolSystem`, `ZoneToolSystem`, `AreaToolSystem`,
   `RouteToolSystem`, `TerrainToolSystem`, `UpgradeToolSystem`) call
   `ToolBaseSystem.UpdateInfoview(prefab)` from their `OnUpdate`. This sets the
   public `ToolBaseSystem.infoview` (and `infomodes`):
   - from the selected prefab's `PlaceableInfoviewItem` buffer;
   - for nets, from the `MakeOwner` sub-object.
3. `ToolUpdate()` then compares `activeTool.infoview` with its **private**
   `m_LastToolInfoview`:
   - **Only if it changed**, it calls `SetInfoview(...)`. That activates
     infomodes and sets `m_InfoviewUpdateRequired`.
   - It then records `m_LastToolInfoview` / `m_LastToolInfomodes`.
   - The shader flag `colossal_InfoviewOn` and the colours are only refreshed
     in `UpdateInfoviewColors()`, **at the end of `ToolUpdate()`**.

What the mod does:

- **Scope: menu selections only.** Attribution is by identity and
  event order, with no timing:
  - Vanilla's toolbar triggers (`ToolbarUISystem.SelectAsset` /
    `SelectAssetMenu` / `SelectAssetCategory` -> `Apply` ->
    `ToolSystem.ActivatePrefabTool`) change the active tool **synchronously**
    inside the trigger handler, and UI triggers are handled in order.
  - Every selection the menu makes goes through wrappers in
    `actions.ts`. These call the vanilla select, then the mod's
    `radialSelect` trigger, so `RadialSelection.Mark()` records exactly the
    resulting active tool and `GetPrefab()`.
  - `RadialSelection.Update` runs each frame in the `ToolUpdate` phase. It drops
    ownership as soon as the tool or prefab differs. After that, the selection
    isn't the menu's, even if the same asset is picked again elsewhere.
  - Both systems only act while `IsCurrent`, so the vanilla toolbar, hotkeys,
    picking a building and so on keep vanilla behaviour.
  - If a game update makes the vanilla handlers deferred instead of
    synchronous, `Mark()` would record the *previous* selection. Symptom: the
    setting stops affecting radial selections. Check
    `ToolbarUISystem.Apply` / `ActivatePrefabTool`.
- **`ToolInfoviewSystem` (primary)** runs in the `ToolUpdate` phase, after the
  game's tools (mod systems register later).
  - With the setting off, in-game, when the tool's info view is non-null and
    differs from `m_LastToolInfoview`, it writes it to `m_LastToolInfoview`
    (and the tool's infomodes to `m_LastToolInfomodes`) via reflection.
  - Vanilla then sees "no change" and **never applies it**: no flicker, and no
    `EventInfoviewChanged`.
  - An info view the player opens is untouched.
  - When the tool's info view goes back to null, vanilla clears the active info
    view as usual.
- **`ToolInfoviewFallbackSystem`** runs in `PostTool`. It's only effective if
  the primary couldn't prevent it, e.g. the private fields were renamed (the
  primary checks them on create and logs a warning if they're missing):
  - it undoes the applied info view (`ToolSystem.infoview = null`);
  - it sets `colossal_InfoviewOn` to 0 at once, because vanilla would only
    refresh it next frame. That was the source of the one-frame flicker in the
    first version;
  - it logs `Tool info view suppressed via fallback` once.

Confirmed in game:
- the primary path is used (no fallback message, no flicker);
- vanilla toolbar selections keep their overlays.

If a game update breaks this:
- **Symptoms:**
  - overlays still appear with the setting off;
  - they flicker;
  - the mod log shows the warning or the fallback message.
- **What to check:** decompile `Game.Tools.ToolSystem` (`OnUpdate`,
  `ToolUpdate`, `SetInfoview`, the `m_LastToolInfoview` / `m_LastToolInfomodes`
  fields) and `ToolBaseSystem.UpdateInfoview`.

## The bulldozer ("Bulldozer in the menu")

On PC the bulldozer is an ordinary item in `toolbar.toolbarGroups$`
(`ToolbarUISystem.ProcessToolbarBinding`), so the menu's top level gets
it for free, and the vanilla `ToolbarButtonStrip` draws it along with the tab
buttons. The mod recognises it by `selectSound === "bulldoze"`, which
`ProcessToolbarBinding` sets only for the `BulldozePrefab` item.

**Don't use `toolbar.bulldozeTool$`.** It's the same item on its own, but only
the gamepad toolbar reads it, and on PC it's never updated. `useValue` on it
throws `'toolbar.bulldozeTool.update' was not called before getValueUnsafe!`,
and because that ran inside the `ToolbarButtonStrip` extension it unmounted
the entire game UI. The vanilla extensions in `hide-vanilla.tsx` are now
wrapped in an error boundary that falls back to the untouched vanilla
component (`safely`).

With the setting off and "Hide vanilla toolbar tabs" on, the bulldozer is
moved next to the toolbar's right-hand buttons. The bottom toolbar's top row
is three flex areas, `start` / `middle` (the tab strip, `flex: 2.5`) / `end`
(`EconomyPanelToggle`, `TransportationOverviewToggle`, `CityStatisticsToggle`,
`ContourLineToggle`, `UndergroundModeToggle`, `PhotoModeToggle`, all in
`toolbar/top/toggles.tsx` except the underground toggle). CSS can't move the
bulldozer across areas; trimming the strip in place left it in the middle of
the toolbar, either drifted (`display: none` on the other groups) or at the
strip's right end (`visibility: hidden`), both confirmed in game.

So `hide-vanilla.tsx` hides the whole original strip (still mounted, so the
bulldozer hotkey works) and extends `EconomyPanelToggle` to render a **second
copy of the vanilla `ToolbarButtonStrip`** before it (`withMovedBulldozer`),
with `enableShortcuts={false}` (two handlers would toggle the hotkey twice)
and `.onlyGroup<k>` to show only the bulldozer's group. The strip renders one
div per `toolbarGroups$` group, in order, and vanilla ships the bulldozer
**alone in the last group** (confirmed in game, 4 groups):

```
Zones, Areas, Signatures | Roads, Electricity, Water & Sewage |
Health & Deathcare ... Landscaping | Bulldoze Tool
```

`useBulldozerPlacement` in `bulldozer.ts` finds the bulldozer's group; it
doesn't assume a position. The bulldozer stays in the menu (and the
whole strip is hidden) unless all of these hold, so it can't go missing from
both places:
- the `ToolbarButtonStrip` extension registered (`bulldozerHost.ready`);
- the `EconomyPanelToggle` wrapper is actually **mounted**
  (`useMarkBulldozerHostMounted`). Registering can succeed for a component
  that's never rendered, e.g. if an update or mod moves it off the toolbar;
- the bulldozer has a group to itself. If not (game update, or a mod adds to
  its group), a `bulldozer doesn't have a toolbar group to itself` warning in
  `UI.log` lists the groups.

Vanilla has two toolbars: `toolbar.tsx` (default) and `toolbar-legacy.tsx`
(Options > Interface > Use legacy interface; `body.legacy-interface`). Both
render the same strip and `EconomyPanelToggle`, so the hooks work in either,
but they're sized and styled apart (checked in game, 1.6.4f1):

| | Default | Legacy |
|---|---|---|
| Toolbar height | 100rem x "Toolbar scale" (80-130%) | 121rem; 135 at "Text scale" 150% |
| Right-hand buttons column, left edge from the right | 42rem; 51.6 at 130% | 56rem |
| Right-hand buttons | on a dark disc (`--toolbarButtonColor`) | ringed, no fill |
| Tab buttons | see-through (`--toolbarToolButtonColor`) | no fill |
| Divider between right-hand buttons | 10rem | 20rem |

So the moved bulldozer's copy overrides `--toolbarToolButtonColor` to get the
disc, and its divider follows `.legacy-interface`. It also drops the group's
left margin (60rem, 30 in legacy), which vanilla's `.group + .group` adds even
though the groups before it are hidden. The docked sidebar measures the toolbar
and column instead of assuming a size (`toolbar-insets.ts`).

Known side effects:
- There are two bulldozer buttons (the hidden original and the copy). A
  tutorial pointing at the bulldozer (`uiTag`) may target the hidden one.
- The copy joins the right-hand buttons' gamepad focus order. The gamepad
  toolbar (`ConsoleToolbarButtonStrip`) is separate and untouched.
- The copy renders whatever `ToolbarButtonStrip` the registry hands us, so a
  mod that extended it before us would have its additions in the copy too.

After a game update, check: `toolbarGroups$` still ends with the bulldozer
alone (the warning above), `toggles.tsx#EconomyPanelToggle` still exists and
is still the first right-hand button, and the strip still renders one div per
group.

Vanilla's CSS never uses `:not()` or `:nth-child(-n + k)`, only
`:nth-child(k)` and `:nth-child(n + k)`, so each `.onlyGroup<k>` hides the
groups before k one by one and the rest with `n + (k+1)`.

## Search filter data (assetMeta)

Some search filters need prefab data that vanilla's `toolbar.assets$` doesn't
send. `BetterAssetMenuUISystem.AssetMeta.cs` collects it into one raw value binding,
`BetterAssetMenu.assetMeta`: a list of `{ entity, packs, ... }`, one entry per
toolbar asset that has any such data. The UI keys it by `entityKey(entity)`
(`search.ts`).

- **Which prefabs:** entities with `PrefabData` + `UIObjectData`, i.e. anything
  that can appear in a toolbar category.
- **When:** built lazily on the first write, cached, and rebuilt in
  `OnGameLoadingComplete` (then `Update()` pushes it to the UI). The data is
  static per game load, so nothing is sent while playing.
- **Asset packs (`pack:`):** the prefab's `AssetPackElement` buffer, keeping
  elements whose `m_Pack` has `AssetPackData`, the same test as
  `ToolbarUISystem.FilterByPacks` / `BindPacks`. The pack's prefab name is
  sent; the UI adds its title.
- **Network width (`width:` in metres, `netWidth`):**
  `NetGeometryData.m_DefaultWidth` (metres) on network prefabs: roads, tracks,
  paths and so on.
- **Lot size (`size:`, `width:`, `depth:`):** `BuildingData.m_LotSize` (x = frontage, y = depth,
  in cells), for any building prefab.
- **Zone (`zone:`):** the zone prefab is `SpawnableBuildingData.m_ZonePrefab`
  for zoned buildings (e.g. signature buildings), or the prefab itself for the
  Zones tab's items. From its `ZoneData`:
  - `m_AreaType` gives residential / commercial / industrial. Offices are
    `Industrial` with `ZoneFlags.Office` (`ZoneData.IsOffice()`, as vanilla's
    `LevelSection` and `TaxationUISystem` check).
  - Density is `PropertyUtils.GetZoneDensity(ZoneData, ZonePropertiesData)`,
    which needs `ZonePropertiesData` on the zone prefab. It always returns
    Low for plain industrial, so no density is sent there.
- **Level (`level:`):** `SpawnableBuildingData.m_Level`.
- **Paradox Mods ID (`modId`, `mod:` / `modid:` search, metadata chip, "Copy Paradox Mods link"):**
  `prefab.asset.GetMeta().platformID`. `PrefabBase` adds `ModPrerequisiteData`
  exactly when that's set, which is also when `BindAsset` shows the Paradox
  Mods icon. Find It uses the same ID for its mods.paradoxplaza.com links.
- **Paradox Mods title (`modName`, nullable):** `ModNameLookup` snapshots titles
  once per `BuildAssetMeta`, keyed by the same `platformID`. Native
  `GameManager.instance.modManager` is enumerable over `ModInfo`; each
  `ModInfo.asset.GetMeta()` has `platformID` and `displayName` (the latter is
  the title, unlike `ModInfo.name`, which is the executable's full name).
  The manager only registers `ExecutableAsset.GetModAssets()`, so it does not
  cover asset-only packs such as Japan Pack (`94094`). Missing titles are
  filled from `EnvPath.kCacheDataPath/Mods/pdx_mods_cache.json`, whose root
  `items` array has `id` and `displayName`, using the game's `Colossal.Json`
  parser. Native titles win; unresolved titles stay null and IDs/links survive.
  Missing or malformed caches and individual bad native assets are guarded;
  no per-prefab disk reads or network requests. `PdxSdkPlatform` also exposes
  `GetModsInActivePlayset[Async]` / `GetLocalModDetails`, but these are async SDK
  operations, unsuitable for blocking in a binding writer. After a game update,
  re-decompile `ModManager` (`GetEnumerator`, `RegisterMods`), `SourceMeta`,
  `PdxSdkPlatform`, and re-check the cache schema.
- **Mods (`is:mod`):** no C# needed. `ToolbarUISystem.BindAsset` sets
  `Asset.dlc` to `Media/Glyphs/ParadoxModsCloud.svg` for prefabs with
  `ModPrerequisiteData`, overriding any DLC icon.
- **If a game update breaks this:** re-decompile `ToolbarUISystem`
  (`BindAsset`, `FilterByPacks`) and `PropertyUtils.GetZoneDensity` and
  compare. A missing component type fails
  the C# build rather than failing silently.

## Per-save data (favorites, collections)

`FavoritesSystem` stores the favorites inside each save, and
`CollectionsSystem` this city's collections (see Collections, below).

- **How it gets into the save:** the game's `SerializerSystem` builds a
  `SystemSerializerLibrary` from every system in the world that implements
  `IDefaultSerializable` (or `IJobSerializable`), and writes each one's
  `Serialize` output into the save as its own block. The block is keyed by the
  type's **assembly-qualified name** (`SystemSerializer` writes
  `AssemblyQualifiedName`; `DeserializeType` tries `Type.GetType`, then the
  `[FormerlySerializedAs]` table, dropping trailing `, ...` parts one at a
  time). Renaming the class, its namespace or the assembly orphans existing
  data unless the old name is added, e.g.
  `[FormerlySerializedAs("OldNamespace.FavoritesSystem, OldAssembly")]`.
  - The library is built once and only rebuilt when marked dirty, so
    `FavoritesSystem` is created in `Mod.OnLoad` and calls
    `systemLibrary.SetDirty()` in `OnCreate`, in case it was built earlier.
  - `SetDefaults` runs for a new city (no block in the save), and clears the
    list.
- **Without the mod:** a save's block for a system that no longer exists is
  read by `ObsoleteSystemSerializer`, which skips its size-prefixed data. The
  city loads normally; saving it again (mod still disabled) drops the block.
- **The block must be read exactly.** `ComponentSystemSerializer` wraps each
  system's data in a size-prefixed block and, after `Deserialize` returns,
  throws `Data size mismatch when deserializing system ...` unless every byte
  was read, which fails the whole load. So reading less (an early return on an
  unknown version, a partial read) is not safe.
- **Format:** for every version, exactly one `int` (our format version) and
  one `string`. Later versions may change what's in the string, never the
  layout, so any version reads the whole block. In v1 the string has one
  favorite per line, as `PrefabID.ToUrlSegment()` (`type/name/hash`, type and
  name URL-escaped), parsed back with `Uri.UnescapeDataString` and
  `Hash128.TryParse`. `PrefabSystem.TryGetPrefab(PrefabID)` looks prefabs up by
  type, name and hash. IDs that don't resolve are kept, not dropped.
- **Removing it from a city:** the "Remove Better Asset Menu data from this city"
  button (Options > Better Asset Menu > Utilities, only enabled in a city) calls
  `FavoritesSystem.ResetCityData`. After the city is saved, its block holds
  only the format version and a count of 0. A save with no block at all needs
  the mod disabled while saving. Anything else stored per save later must be
  cleared by `ResetCityData` too.
- **Deserialize can't break loading:** it always reads the int and the string
  first; everything after that (unknown version, unreadable lines) runs on the
  already-read string inside try/catch and at worst costs favorites. Resolving
  IDs to prefabs happens later, when the list is sent to the UI.
- **Collections** (`CollectionsSystem`) follow the same save rules in a
  block of their own, so the favorites block never changed format: one `int`
  (the format version) and one `string`, a JSON document. Only city
  collections go in the save; all-cities ones live in
  `EnvPath.kUserDataPath/ModsData/BetterAssetMenu/collections.json`, the same
  document. Ids start with `c` (city) or `g` (all cities), and each store
  drops the other kind's ids when reading.
  - **Document:** `{ "version": 1, "collections": [{ "id", "name",
    "assets": [{ "type", "name", "hash" }] }] }`, read and written with the
    game's `Colossal.Json` (`JSON.Load` + `JSON.MakeInto<T>`, `JSON.Dump`;
    public fields). `PrefabID` keeps its parts private, so they come from
    splitting its `ToUrlSegment()`; `hash` is empty for a prefab without one.
    Unreadable collections or assets are skipped, never the whole document;
    JSON that doesn't parse, or an unknown version, costs only those
    collections (`Deserialize` has read the block by then).
  - **The file** is read once when the system is created and rewritten
    (through a `.tmp` file, then `File.Replace`) on every change; a leftover
    `.tmp` is read if the file itself is missing. A file that exists but
    can't be read (bad JSON, a newer version) is never overwritten: changes
    to all-cities collections then last only until the game closes.
  - A save from before collections has no block, so `SetDefaults` runs, and
    loading one never carries over the previous city's collections (verified
    in game). `ResetCityData` clears only city collections.
  - **UI:** `BetterAssetMenu.collections` sends `{ id, name, global, assets }`
    (city ones first), with `assets` in the favorites' shape, when `Revision`
    changes and on menu open. Triggers: `createCollection(name, global,
    firstAsset)` (`Entity.Null` for none; the asset goes in at once, as the UI
    never learns the new id), `renameCollection(id, name)`,
    `deleteCollection(id)`, `addToCollection(id, asset)`,
    `removeFromCollection(id, asset)`. Empty or taken names (either kind,
    ignoring case) are refused; names are trimmed, single-spaced and capped
    at 40 characters.
- **UI:** `BetterAssetMenu.favorites` (raw value binding) sends each resolved
  favorite as `{ asset, menu, category }`: `asset` is written by
  `ToolbarUISystem.BindAsset`, and `menu` / `category` come from
  `UIObjectData.m_Group` and `UIAssetCategoryData.m_Menu`. It's re-sent when
  `FavoritesSystem.Revision` changes (polled, since `Deserialize` runs inside
  the game's load) and whenever the menu opens. Triggers `addFavorite` /
  `removeFavorite` take the asset's prefab entity.

## Find It

"Use Find It's catalogue" reads the Find It mod's prefab index at runtime
(`FindItBridge.cs`). Find It has no public API, and its repository
(github.com/JadHajjar/FindIt-CSII) has **no licence**, so nothing is copied
from it: we only read its public static state through reflection, with no
compile-time reference, since it's optional.

- **Detection:** `GameManager.instance.modManager.ListModsEnabled()` has an
  entry starting with `"FindIt, "` (the way Find It detects RoadBuilder).
  Mods load one at a time, and Find It may load **after** us (it does:
  "BetterAssetMenu" loads before "FindIt"). It can also load **minutes later**:
  `ListModsEnabled()` only lists *loaded* mods, and with mods in the local
  `Mods` folder the game loads those first, reaches the main menu, then loads
  the synced Paradox Mods playset (`ModManager.Initialize(reinitialize: true)`,
  a second "Active Playset" block in Modding.log), and there's no event for
  that. So `FindItDetectSystem` (all modes) re-checks as each load completes
  and as the Options screen opens (where the options are greyed out without
  it); nothing polls. Once found, it stays found (code mods don't unload
  without a restart).
- **Setting:** the saved choice is the hidden `UseFindItWanted` (default on).
  The visible `UseFindIt` is `[Exclude]`d from the settings file: it shows
  ticked only when wanted and Find It is enabled, and is greyed out (and
  ignores clicks) without Find It, so a disabled box never looks ticked.
- **Members read** (checked against the shipped v1.5.8 DLL, Paradox Mods
  77240):
  - `FindIt.Utilities.FindItUtil.CategorizedPrefabs`: `Dictionary<PrefabCategory,
    Dictionary<PrefabSubCategory, IndexedPrefabList>>`; `[Any = -1][Any = -1]`
    is everything. `IndexedPrefabList` is `IEnumerable<PrefabIndex>`.
  - `FindItUtil.IsReady`: set once its full index is built (in its
    `PrefabIndexingSystem.OnGameLoadingComplete`), and **never reset**. So
    after a second load it's already true before Find It re-indexes: we
    snapshot only once our own `OnGameLoadingComplete` has run too (every
    loading-complete callback, Find It's re-index included, finishes before
    our next update). Prefabs Find It adds later (its incremental `OnUpdate`
    indexing) aren't picked up until the next load, or until "Refresh
    Better Asset Menu data" (Utilities) is pressed. That re-reads the index in
    place (the integration never blinks off) and resends it; the UI's cached
    records rebuild in the background, since they're keyed on the resent
    arrays. See Caches.
  - `PrefabIndex.Prefab` (`PrefabBase`), `.Category`, `.SubCategory` (enums,
    read as ints; names via `Enum.GetName`).
  - The `CategoryIconAttribute.Icon` on the category enums, for icons.
    `coui://findit/...` and `Media/...` ones always load. The
    `coui://uil/...` ones only load with a separate icon library mod
    installed (Find It registers only the `findit` host); without it,
    `UI.log` shows `ResourceHandler: Invalid host locations map` for each.
    Menu items fall back via `<img onError>` (as vanilla's
    `missing-icon-handler.ts` does) to a thumbnail from inside the
    category (`fallbackIcon`).
- **Thumbnails:** an asset's `icon` (vanilla `BindAsset`) and its prefab
  details' `icon` are both `ImageSystem.GetThumbnail`: the prefab's
  `UIObject` icon if it has one (Asset Icon Library fills many in), otherwise
  a thumbnail-camera URL (`<thumbnailUrl>?width=128&height=128`). For some
  props (e.g. `Bicycle02Battery01`) that image doesn't load. Find It indexes
  a `FallbackThumbnail`, its subcategory's `CategoryIconAttribute` icon, for
  that (`PrefabIndexingSystem.AddPrefab`). We do the same:
  `useFindItFallbackIcon` (`find-it.ts`) looks up the asset's subcategory
  from `assetMeta.findItCategory`. Every item image falls back through the
  item's icon, that, and vanilla's `Media/Placeholder.svg`
  (`fallBackThrough`, `item-icon.tsx`).
- **Titles:** Find It's own locale keys, `Tooltip.LABEL[FindIt.<enum name>]`.
- **Sending it:** `findItCategories` (the tree), and `findItAssets` (a map
  by subcategory, each asset written by vanilla `ToolbarUISystem.BindAsset`,
  which works for any prefab), plus `findItActive`. `assetMeta` gains every
  catalogue entity and its `findItCategory` (for `cat:`), and is rebuilt when
  the snapshot arrives or the setting changes.
- **Placing:** `activatePrefab` calls `ToolSystem.ActivatePrefabTool`, as
  Find It's `TryActivatePrefabTool` does. Vanilla's
  `ToolbarUISystem.OnUpdate` then calls `SelectAsset` for toolbar assets,
  so its panel stays in sync.
- **Its toolbar button:** "Open this menu from Find It's button" (hidden
  `FindItButtonOpensMenuWanted`, default off, shown like `UseFindIt`).
  - The magnifying glass only sends `trigger("FindIt", "FindItIconToggled")`,
    and Find It has no hook for it. At each loading complete until found,
    `FindItBridge.HookIconButton` finds `FindIt.Systems.FindItUISystem` in the
    world, takes the `TriggerBinding` of that name from
    `UISystemBase.m_Bindings`, and replaces its private readonly `m_Callback`
    by reflection. That needs no Harmony, and no panel flash, as Find It's
    handler never runs.
  - The original still runs when `ShowFindItPanel` or `IsWindowLocked` is true
    (so the button can close a panel opened another way), when the setting is
    off, and outside a city's main screen (the editor's button sends the same
    trigger).
  - Not covered, on purpose: `SearchKeyBinding` calls `ToggleFindItPanel`
    directly, and still opens Find It's panel.
  - If the members are gone, it logs `Find It's button can't be redirected`, and
    the button and catalogue keep working.
- **Its Picker:** "Show Find It's picks in this menu" (hidden
  `PickerOpensMenuWanted`, default off, shown like `UseFindIt`). The Picker
  button still starts the tool; only what a pick opens changes.
  - `PickerToolSystem.OnUpdate` calls `ToggleFindItPanel` itself when
    `FindIt.Mod.Settings.OpenPanelOnPicker` is on, so there's no trigger to swap.
    While the tool (`toolID` `FindIt.Picker`) is active and the override is on,
    `UpdatePickerOverride` sets that option false, in memory, and restores it
    when the tool ends or a load starts. With it off, a pick only calls
    `ActivatePrefabTool`.
  - A pick is: the tool just ended, `InputManager.mouseOverUI` is false (so
    toolbar clicks don't count), and `ToolSystem.activePrefab` is in the
    snapshot. Don't use the tool's `HoveredPrefab` for this: it can be set for
    only the frame of a quick click, and is cleared as the tool stops. The menu then opens on that
    asset's subcategory. Not in the snapshot: the prefab tool is on, no menu.
  - Without the catalogue the override is off, and Find It behaves as usual.
  - Both options send one-shot requests (`openAtFindIt`, `pickedAsset`,
    `pickedSubCategory`), cleared by the UI's `openPlaceShown` or on close: the
    sidebar stays open, so they must work again on an open menu.
  - If the members are gone, it logs `Find It's picker can't be redirected`, and
    the Picker keeps working as Find It's.
- **If a Find It update breaks this:** any missing member or exception
  turns the integration off, logging
  `Find It integration off: <what> (Find It <version>)`. Re-decompile
  `FindItUtil`, `PrefabIndexBase`, `PrefabIndex` and compare.
- **Cost:** the snapshot's size and read time are logged after each load
  (`Find It <version>: read N catalogue entries (M subcategories) in T ms`).
  About 19k entries in testing, read in ~15 ms. Subscribing per search made
  C# resend the whole catalogue and the UI rebuild ~19k search records at
  the start of every search (a visible stall while typing). Instead:
  - the always-mounted menu root subscribes every subcategory once, while
    the integration is on (`find-it-catalogue.ts`), so C# sends it once per
    load;
  - search records are built per subcategory and cached (`search.ts`,
    `findItPart`), keyed on the subcategory's asset array and a shared
    record factory (themes, assetMeta and the locale id
    `app.activeLocale`; all module-cached, so every component shares them).
    Not the `loc` object: vanilla's `useLocalization()` returns a **new
    wrapper per component** (its own `useMemo`), so keying on it made each
    component invalidate the others' cache and rebuild all ~19k records;
  - those inputs are only replaced when their **content** changes: C#
    resends `favorites` (unchanged) on every menu open, and vanilla's
    `toolbar.themes$` changes with the selected category while repeating
    `prefabs.themes`. Keyed on identity, each made a new factory and a
    rebuild of every record (~190 ms on the first keystroke after opening);
  - favorites and collections aren't in the records at all: `is:favorite`,
    `col:` and their levels look keys up in `FilterContext.favoriteKeys` and
    `FilterContext.collections` (`useCollections`, kept per contents like
    the favorite keys), so adding or removing one rebuilds nothing;
  - wheel entries for results are cached per result object, so a broad
    query doesn't rebuild thousands of them per keystroke;
  - the root prewarms those parts in the background, one subcategory per
    tick, when the catalogue arrives or assetMeta changes, so even
    the first search doesn't stall;
  - the Find It parts in a scope are merged once per scope (`findItTail`)
    and cached with them; the prewarm also builds the root's merge of all of
    them. A search then only builds the small toolbar part and puts it in
    front (`combineParts`), instead of re-merging ~19k records (~20 ms);
  - a level keeps its search subscriptions and index once it has searched,
    until it unmounts, so clearing the query and typing again doesn't
    resubscribe every category (C# resends them all, ~30 ms) and re-merge.

## Nested categories (ExtraLib / Extra Assets Importer)

Extra Assets Importer (EAI) builds its menu with ExtraLib's category
prefabs, one level deeper than vanilla: **Extra Assets** (a vanilla
`UIAssetMenuPrefab`, "ExtraAssetsMenu") > **Surfaces / Decals / NetLanes**
(`UIAssetParentCategoryPrefab`) > **"Brick Surfaces"** etc.
(`UIAssetChildCategoryPrefab`, named `<pack category> <parent>`) > assets.
Checked against ExtraLib 75724 and EAI 80529, decompiled.

- The parent category drops `UIAssetMenuData` and has `UIAssetCategoryData`,
  so vanilla's `toolbar.assetCategories` lists it under the menu. Its
  `UIGroupElement` buffer holds the **child categories**, so vanilla's
  `ToolbarUISystem.BindAssets` (and our `allAssets` copy) list those as
  its "assets". Child categories have `UIAssetCategoryData` with the menu, and
  their buffer holds the assets.
- `toolbar.selectAsset` on a category activates no tool
  (`ToolSystem.ActivatePrefabTool` finds no tool for it and falls back to the
  default tool). That was issue #2: picking "Brick Surfaces" closed the menu
  and selected nothing.
- ExtraLib's own UI extends vanilla's `AssetCategoryTabBar` with a second tab
  row that calls `toolbar.selectAssetCategory(child)`. A Harmony postfix on
  `ToolbarUISystem.SelectAssetMenu` / `SelectAssetCategory` redirects a
  parent's selection to its deepest (last-selected or first) child.
- What the mod does: `subCategories` (`BetterAssetMenuUISystem.AllAssets.cs`)
  writes the leaf categories under a category (empty for ordinary ones).
  CategoryLevel shows those as categories to open (`selectAssetCategory`)
  instead of its assets, `Path.parent` remembers where Back goes, and search
  expands such a category into its leaves.
- **If this breaks** (Extra Assets items close the menu and select nothing
  again): re-decompile ExtraLib's `UIAssetParentCategoryPrefab` /
  `UIAssetChildCategoryPrefab` / `AssetMultiCategory` and vanilla's
  `ToolbarUISystem.BindAssets` / `GetSortedCategories`.

## Platter

Platter (lucarager, Paradox Mods 125278, github.com/lucarager/CS2-Platter; no
licence, so runtime interop only) adds placeable parcels with zone blocks.
Checked against Platter 1.6.4.0, decompiled. Everything is created at runtime
by `P_PrefabsCreateSystem.Install()`, once per session on its first
`OnGamePreload` (or `OnGameLoadingComplete`):

- `UIAssetCategoryPrefab "PlatterCat"` ("Platter - Parcels"), with `m_Menu`
  copied from vanilla's office zones category, so it's under **Zones**.
- One toolbar asset, `ParcelSelectorPrefab "Parcel"` (`m_Group` PlatterCat,
  icon `coui://platter/ParcelThumbnail.svg`). Harmony prefixes on
  `ObjectToolSystem.TrySetPrefab` / `GetObjectPrefab` swap it for the
  placeholder of the size picked in Platter's panel (`P_UISystem.SelectedParcelSize`).
- Per size, `ParcelPrefab "Parcel WxD"` and `ParcelPlaceholderPrefab
  "ParcelPlaceholder WxD"` (W 1-8, D 2-6: 40 sizes; `AvailableParcelLotSizes`).
  No `UIObject`, so not in the toolbar and no icon. Locale keys exist for
  `Assets.NAME[Parcel WxD]` ("Parcel (WxD)"), not for the placeholders.
  Platter's panel places a size by `ToolSystem.ActivatePrefabTool(placeholder)`
  (then points the toolbar at the selector by reflection), and its
  `OnUpdate` takes the panel's size from whichever placeholder the object tool has.
- Platter's panel (`ToolOptionsPanel` extension) shows while the object tool
  has a placeholder (`BINDING:ENABLE_TOOL_BUTTONS`), whatever selected it.

What the mod does (`BetterAssetMenuUISystem.Platter.cs`): finds PlatterCat, the
selector and every `Parcel WxD` / `ParcelPlaceholder WxD` pair by `PrefabID`
(probing up to 16x16) at loading complete and on menu open until found, and
sends the sizes as `platterParcels` (`{ category, assets }`, vanilla's
`BindAsset` shape with the selector's icon swapped in). CategoryLevel lists
them after the selector; search includes them wherever PlatterCat is in
scope; `assetMeta` gives them their lot size (`size:`). Picking one uses
`activatePrefab`, which places the size's **placeholder**, as Platter's panel
does. The (hidden) vanilla toolbar isn't pointed at the selector. Platter's
bindings aren't used.

- **If this breaks** (no sizes in Platter's category, or picking one places
  nothing or the wrong size): check `BetterAssetMenu.Mod.log` for `Platter:
  listing N parcel sizes`, then re-decompile Platter's
  `P_PrefabsCreateSystem` / `ParcelUtils.GetPrefabID` (names) and
  `P_UISystem.UpdateSelectedPrefab` / `OnUpdate` (how a size is placed).

## Caches

Nothing the mod caches should ever require reloading a city. Most caches
refresh themselves; the rest are rebuilt by the **"Refresh Better Asset Menu
data"** button (Utilities, needs a city; `BetterAssetMenuUISystem.Refresh.cs`).

| Cache | Where | Refreshes |
|---|---|---|
| Favorites | C# `favorites` | on every change |
| Collections | C# `collections` | on every change |
| Unfiltered asset lists | C# `allAssets` | whenever the menu opens |
| Nested categories | C# `subCategories` | whenever the menu opens |
| Platter's parcel sizes | C# `platterParcels` | once per load (looked up at loading complete, or on menu open until Platter's prefabs exist), and on Refresh |
| `assetMeta` (packs, lot, zone, level, net width, mod ID/title, Find It category) | C# | on load, when the Find It snapshot changes, when Platter's sizes are found, and on Refresh |
| DLC Steam app IDs | C# `dlcSteamApps` | once per session, and on Refresh |
| Find It snapshot | C# `findItCategories` / `findItAssets` | on load, and on Refresh (in place) |
| `fx:` effect terms | UI `FX_CACHE` (search.ts) | on Refresh (the `dataRefreshed` event) |
| assetMeta lookup, themes, favorite keys, collection index | UI (asset-data.ts, favorites.ts, collections.ts) | whenever the data they come from changes |
| Record factory, Find It search records | UI (search.ts) | whenever themes (by content), assetMeta, the locale or the catalogue change |
| Menu items for results | UI (levels/items.ts) | whenever their results change |

When adding a cache, either key it on data C# resends, or clear it in
`HandleDataRefresh` / the UI's `dataRefreshed` handler.

## Other runtime quirks

- **rem** is about 1px at 1080p. Size UI in hundreds of rem.
- **The pane (not yet checked in game).** The pane relies on these; confirm
  them and update this note:
  - A **visible** `<input>` shows its caret, placeholder and typed text
    (the wheel's field is invisible, so this was never exercised).
  - `keydown` `preventDefault` on Up/Down keeps the caret where it is, and
    `selectionStart` reports the caret (Right only opens a level with the
    caret at the end).
  - The list doesn't use Gameface's overflow scrolling or vanilla's
    `Scrollable`: rows are absolutely positioned from a scroll offset that
    `onWheel` changes, and only the visible ones are mounted
    (`views/pane/highlight.ts`). This only needs `onWheel` (confirmed above)
    and `position: absolute`.
  - `onMouseMove` on a row doesn't fire for rows scrolled under a still
    cursor, so scrolling doesn't move the highlight.
- **Right mouse button bindings** (from the game's input asset in
  `Cities2_Data/resources.assets`, found by searching for `<Mouse>/rightButton`):
  the UI "Secondary Action" and the tool actions "Cancel" and "Secondary
  Apply". The UI "Back" action is Escape and gamepad buttons only, so
  right-clicks reach the menu only as DOM mouse events. The menu's
  input isolation removes "Secondary Action" while it's open.
- **Text ("I-beam") cursor:** the game shows whatever cursor the UI view
  reports (`UserInterface.OnCursorChanged`, from
  `view.Listener.CursorChanged`). Checked with temporary logging on
  2026-09-27: the menu's hidden search field never changes the cursor
  (open, type, close: no events). The stray "T" came with the menu closed and
  no field focused: on the main menu around starting a new game, briefly
  during loading, and over vanilla text fields in the city. Like any cursor,
  it stays until the mouse moves (Gameface only re-evaluates on mouse move), so
  it can seem stuck after a click. It's vanilla behaviour, not the mod's. To
  recheck, log `GameManager.instance.userInterface.view.Listener.CursorChanged`
  (needs a `cohtml.Net` reference).
- **Colouring glyphs:** the `Media/Glyphs/*.svg` icons (e.g. the stars) are
  black. As an `<img>` they stay black; draw them as a `mask-image` over a
  coloured `background-color` instead, like vanilla's `TintedIcon`
  (`game-ui/common/image/tinted-icon.tsx`: `mask-size: contain`, centred, no
  repeat). Ours is `tinted-icon.tsx`.
- **`:nth-child(n + k)`** only parses with the spaces (vanilla's form). The
  production build's CSS minifier writes `n+k`, which Gameface rejects: the
  whole rule is dropped, with `CSS parsing error "syntax error" near text: +k`
  in `UI.log`. Use `:nth-child(k) ~ *` instead (`hide-vanilla.module.scss`).
- **A just-mounted element measures 0x0.** Gameface lays out later than a
  browser: `getBoundingClientRect()` on a new element (in `useLayoutEffect`,
  or straight after `appendChild`) returns all zeros. Checked in game on
  2026-11-08: the collections flyout never flipped away from the screen's right
  edge until `context-submenu.tsx` computed its size from its fixed CSS
  geometry instead. Elements that were already laid out (the row it anchors
  to) measure fine. `ContextMenu`'s own edge clamp measures itself the same
  way, so it doesn't flip either: seen overhanging the right margin by 5px
  (its width is content-sized, so it can't simply be computed). Not fixed yet.
- **Adjacent JSX text nodes** render as separate lines in Gameface. Build one
  string per element.
- **Font:** the UI font lacks `·` `→` `…`. Keep hub text ASCII.
- **Settings text is markup.** `[SettingsUIMultilineText]` renders through
  `FormattedParagraphs` / `FormattedText` using
  `game-ui/common/text/renderers/markup-renderer.tsx`:
  - `<data>` or `<data|label>` becomes a **clickable, green link**. It does
    nothing for mod settings. A literal `<name>` in help text showed up this way.
  - `**text**` is bold.
  - A line starting with `- ` is a list item.
  - `\` escapes the next character.
  - Every line is its own paragraph, and **blank lines are dropped**.

  Avoid these characters in plain help text (`Setting.cs`, `LocaleEn`).
- **Mouse position:** the game UI view covers the whole screen, so DOM
  `mousemove` / `mousedown` on `window` fire **over the city too**, not just
  over UI elements (confirmed in game). `clientX` / `clientY` are view pixels,
  matching CSS `px`.
  - "Open at mouse cursor" relies on this: `lastMouse` in `mouse.ts`.
  - If a game update stops delivering these events, the menu opens centred
    instead. The fallback would be reading `Mouse.current.position` in C#
    (bottom-left origin, screen pixels) and converting to view coordinates.
- **Mouse wheel:** React `onWheel` works, and `deltaY` is populated (vanilla
  scroll views read it too). Wheel events over the menu's full-screen
  backdrop don't zoom the camera (confirmed in game), so result paging needs
  no input-stack handling. `onWheel` in `session.tsx`.
- **Cursor:** it only re-evaluates on mouse move. The wheel forces
  `cursor: default` everywhere, so elements swapped under a still mouse don't
  leave a stale cursor.
- **Theme and pack selection:** `toolbar.assets$` only includes the themes and
  asset packs selected in the vanilla asset menu's filters
  (`ToolbarUISystem.FilterByThemes` / `FilterByPacks`). Search reads
  `BetterAssetMenu.allAssets` instead: a copy of `ToolbarUISystem.BindAssets` without
  those filters (and so does wheel browsing with "Show every theme and asset
  pack" on). It uses the public `ToolbarUISystem.BindAsset`,
  `UIObjectInfo.GetObjects` (the overload taking the category, as vanilla does
  since 1.7: an asset can be in several categories, with a priority for each)
  and `UniqueAssetTrackingSystem`. After a game
  update, compare `BetterAssetMenuUISystem.AllAssets.cs` with `BindAssets`. See
  `search-schema.md`, Known limitations.

## Log messages

The mod logs very little: routine logging stays quiet, and the remaining
messages mostly exist to flag breakage after a game update.

**C#** (`Logs/BetterAssetMenu.Mod.log`):

| Message | Meaning |
|---|---|
| `OnLoad`, `Current mod asset at ...`, `OnDispose` | Normal mod lifecycle, once per session |
| `Reset key bindings` | The "Reset key bindings" button was used |
| `Favorites saved: N` / `Favorites loaded: N` | Once per save (autosaves too) / load of a city. `(K unreadable, skipped)` if some lines couldn't be parsed |
| `Favorites not loaded: unknown format version N` (warning) | The save was written by a newer version of the mod; the city loads with no favorites |
| `Favorites could not be read from the save; starting empty` (error) | The favorites block was unreadable; the city still loads |
| `City collections saved: N` / `City collections loaded: N` | As for favorites. `(K entries unreadable, skipped)` if some collections or assets couldn't be read |
| `Global collections loaded: N` | Once per game start, from `ModsData/BetterAssetMenu/collections.json` (nothing if the file doesn't exist yet) |
| `City collections not loaded: unknown format version N` / `Global collections not loaded: ...` (warning) | Written by a newer version of the mod; those collections start empty. The global file is then never overwritten this session |
| `City collections could not be read from the save; starting empty` / `Global collections could not be read from ...` (error) | The JSON didn't parse; the city still loads. The global file is then never overwritten this session |
| `Global collections could not be written to ...` (error) | The file couldn't be saved; the change holds until the game closes |
| `Global collections not saved: ... left as is` (warning) | A change to all-cities collections after the file couldn't be read at start; it holds until the game closes |
| `Removed Better Asset Menu data from this city` | The "Remove Better Asset Menu data from this city" button was confirmed; `Remove Better Asset Menu data skipped: no city loaded` if there was no city |
| `Could not resolve DLC Steam app IDs; DLC assets get no store link` (warning) | The game's DLC data couldn't be read (after a game update?); DLC assets offer no "Copy Steam store link" |
| `Could not read the Paradox Mods ID of <prefab>; ...` (warning, once) | An asset's mod metadata couldn't be read; that asset (and any other failing one) gets no ID search, ID chip or "Copy Paradox Mods link" |
| `Could not read a native mod title; ...` (warning, once) | A native mod title lookup failed; the local Paradox Mods cache is still tried |
| `Could not read cached Paradox Mods names; ...` (warning, once) | Optional cached titles couldn't be loaded; native titles and ID search/links still work |
| `Find It <version>: read N catalogue entries (M subcategories) in T ms` | Once per load with the Find It integration on |
| `Refresh Better Asset Menu data requested`, `Refreshed Better Asset Menu data`, and with Find It `Find It <version>: rebuilt N catalogue entries ...` | The "Refresh Better Asset Menu data" button was pressed |
| `Find It integration off: <what> (Find It <version>)...` (warning) | Find It's internals didn't look as expected (after a Find It update?); the menu works without it |
| `Reset vanilla theme filter` | The "Reset vanilla theme filter" button was used; followed by `... skipped: no city loaded` if there was no city |
| `ToolSystem.m_LastToolInfoview/m_LastToolInfomodes not found; ...` (warning) | A game update renamed vanilla's private fields. The flicker-free tool info view path is off, and the fallback is used. See [Tool info views](#tool-info-views-show-info-views-for-menu-selections). |
| `Tool info view suppressed via fallback ...` | The fallback ran, once per session: the overlay may flash for a frame. Normally absent. |

**UI** (`Logs/UI.log`, as JS console output):

| Message | Meaning |
|---|---|
| `[BetterAssetMenu] UI error, disabling mod UI: ...` | A render error was caught by the error boundary; the menu is hidden, the game UI is unaffected |
| `[BetterAssetMenu] Could not extend <path>#<export>` | A vanilla component to hide was renamed; that part of the vanilla toolbar stays visible |
| `[BetterAssetMenu] ...useInputController not found; ...` | Menu input isolation is disabled (see [Escape, "Back" and the pause menu](#escape-back-and-the-pause-menu-input-isolation)) |
