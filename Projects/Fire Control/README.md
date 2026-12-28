# Fire Control

A client-side Pulsar plugin for Space Engineers that puts your ship's weapon groups on your joystick or HOTAS. Cycle through the weapon groups and the guns in them with stick buttons or the hat, hold a button to fire the whole group or just one gun, and see what's selected in a line on the HUD. Your toolbar stays exactly as it is.

- **Weapon groups**: the block groups (terminal, K) on the ship you're seated in that hold at least one weapon you can use, in name order. Only the weapons in a group count. WeaponCore weapons and vanilla guns both work.
- **Group or single gun**: fire the whole group, or pick one gun of it and fire that alone.
- **Hold to fire**: fires while the button is held and stops when you let go. Changing the selection while holding moves the fire to the new pick.
- **HUD line**: the selected group or gun and whether it's firing (red while firing). Can be switched off; changes of selection still show for a moment.

Fire Control never aims, picks targets or fires on its own. It presses the same *Shoot On* / *Shoot Off* action a toolbar slot does, only while you hold the button, and no faster than the weapons allow.

## Controls

- **Window**: `/fc` in chat, or `/tim` / the plugin switcher. One row per stick action with its button, **Bind** (then press the stick button or hat direction) and **Clear**; the HUD switch; the joysticks the game is using; what's selected on your ship. **Help** explains everything.
- **Toolbox**: the terminal (K or I) has a Toolbox tab listing our loaded plugins, each with an Open button. Fire Control's row says how many buttons are bound.
- **Stick actions**:

| Action | Does |
|---|---|
| Next / Previous group | Cycles through the weapon groups |
| Next / Previous gun | Picks one gun of the group; in group mode the first press switches to that gun alone, then it cycles |
| Fire (hold) | Fires the group or the gun while held |
| Group / single gun | Switches between the whole group and the one gun |

- **Chat**:

| Command | Does |
|---|---|
| `/fc` | Opens the window |
| `/fc hud` | Turns the HUD line on or off |

**Joysticks**: the game reads two joysticks, the ones picked in Options > Controls (a HOTAS stick and throttle can be the first and second), with buttons 1 to 16 and one hat each. Fire Control uses the same two. A button that is also bound in the game's own Controls does both things, so use free buttons. The stick does nothing while a window or chat is open, and held fire stops then.

## What the server sees

| Feature | Sent to the server |
|---|---|
| Fire | Each weapon's own *Shoot On* when you press, *Shoot Off* when you let go: the same request as clicking that weapon in a toolbar slot (on WeaponCore weapons, WeaponCore's own shoot request). The server and WeaponCore check access and the weapon's settings as for a click. |
| Selecting groups and guns, HUD line | Nothing. Read from what your game already has. |
| Settings, window, chat commands | Nothing. Settings stay on your PC; nothing is written to your grids (no Custom Data, no names, no toolbar slots). |

## Files

| File (plugin local storage) | What |
|---|---|
| `FireControl_Settings.txt` | The button bindings and the HUD switch, the same in every world |

## Build

`dotnet build -c Release` in `Source` (or `Build.ps1 "Fire Control"` at the repo root). Needs the game's `Bin64` folder; pass `-p:Bin64=...` if it isn't in the default Steam path.

## Licence

GPL-3.0, like the rest of the repo.
