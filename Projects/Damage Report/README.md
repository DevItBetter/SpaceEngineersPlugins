# Damage Report

A client-side Pulsar plugin that compares a ship or station to its blueprint and tells you:

- which blocks are **missing**;
- which are **damaged**: short of parts, below full integrity, or deformed;
- which are **changed**: another block or variant in that spot, the right block turned another way, or (optional) another colour or skin;

and how many parts it takes to repair everything. It reads your grid and changes nothing.

Status: first version, not yet tested in game. Single grids only; subgrids (rotors, pistons, hinges) come later.

## How to use it

1. Load the grid's blueprint in a projector on the grid and line it up as you would for welding, so the projection sits on the real blocks.
2. Type `/dr` to open the window. Pick the grid at the top and the projector at the bottom, and press **Line Up**.
3. The plugin saves the projection, in the grid's own block positions, as the grid's plan. From then on it works without the projector, even if the projector is turned off, reused or destroyed.
4. Open the window any time to see the lists and the parts total. **Refresh** checks again.

Line Up refuses a projection that doesn't sit exactly on the grid and says why: more than a few blocks where it expects others, or less than three quarters of the grid's blocks matched. Pressing it again on a grid with a plan replaces the plan, after asking. Only the blueprint's main grid is saved for now; the plan says how many subgrids were left out.

## The window

- **Grid**: your grids, your faction's and unowned ones within reach (15 m, or connected by antenna). The one you're piloting comes first; grids with a plan show a `*`.
- **List**: Missing, Damaged, Changed, OK or Not in plan, with counts. OK and Not in plan show one line per block type. Positions are the grid's own block coordinates. Find narrows the list.
- **Parts**: *Repair* is what rebuilding the missing blocks and finishing the damaged ones takes (what the game says each block is short of). *+Changed* is what rebuilding the changed blocks as planned would take. Paint needs no parts.
- **Changed** dropdown: *blocks* (default) lists swapped and turned blocks as Changed; *blocks + paint* also counts another colour or skin; *hidden* leaves changed blocks out of the lists, counts, parts (+Changed), HUD and highlight.
- **HUD: on/off** shows a short report on screen: grid name, missing/damaged/changed counts (or all clear), the four parts most needed and any warning. It follows the grid you're piloting if it has a plan, otherwise the grid picked last in the window, and refreshes every 10 seconds. **Move HUD** closes the window so you can place it with the mouse (left click keeps it, Esc or right click cancels). Hotkey `Ctrl+Alt+D` (`HudKey=` in the settings file); hiding the game HUD hides it too.
- **Highlight blocks** outlines the report's blocks in the world, through walls: missing red, damaged yellow, changed blue (up to 500). Same grid as the HUD, rechecked every 10 seconds; a block drops out as soon as it's built or welded to full. `/dr highlight` (or `/dr hl`) toggles it.
- **Forget Plan** deletes the grid's plan after asking. **Help** explains everything in game.

## When it asks you to line up again

If the plan no longer fits the grid (too many blocks where the plan expects others), the window says the alignment is lost instead of calling the whole ship missing. That happens when the grid's block positions change, for example when it merged into another grid. A yellow line says when the grid split or merged since the line-up; the report still shows if the plan still fits.

If a grid comes back with a new id, a plan saved for a grid with the same name and size is tried, and moved to it if it fits.

Blocks are matched by their definition id, so modded blocks (WeaponCore weapons and others) work like vanilla ones.

## Fair play and what the server sees

| Part | What the server receives |
|---|---|
| Line Up, lists, parts total | Nothing. It reads what the game has already sent to your PC. |

It only reads grids you own (or your faction owns, or nobody owns) within the terminal's reach, and shows what you could see by walking up to each block. Servers have their own rules about plugins. Ask the admins before using any plugin on a server.

## Chat personality

The Chat dropdown at the top right sets how much the Surveyor comments: Off, Quiet, Normal or Chatty. `/dr chat <level>` does the same, and `/dr name <name>` renames it in chat.

## Names used by this plugin

| What | Name |
|---|---|
| Assembly / namespace | `DamageReport` |
| Chat commands | `/dr`, `/dr hud`, `/dr hud move`, `/dr highlight`, `/dr chat <level>`, `/dr name <name>` |
| Settings file (local storage) | `DamageReport_Settings.txt` |
| Plans (local storage, not per world) | `DamageReport_Plan_<grid id>.xml`, index `DamageReport_Plans.xml` |
| Toolbar actions, GPS markers, Custom Data | none |

## Reporting bugs

Open an issue on [GitHub](https://github.com/scotlandsyard/SpaceEngineersPlugins/issues) with "Damage Report" in the title. Say what you did, what you expected and what happened instead, and include the game log (`%AppData%\SpaceEngineers\SpaceEngineers_<date>.log`) and Pulsar's log (`%AppData%\Pulsar\Legacy\info.log`).

## Building

```
cd "Projects/Damage Report/Source"
dotnet build -c Release
```
The DLL is `Source/bin/Release/net481/DamageReport.dll` (`net10.0` for Pulsar Interim). The project links `Shared/PluginSwitcher.cs`, `Shared/Toolbox.cs`, `Shared/ListSearch.cs`, `Shared/Personality.cs` and `Shared/PluginStorage.cs`, so a Pulsar hub release lists those next to `Projects/Damage Report/Source/`.
