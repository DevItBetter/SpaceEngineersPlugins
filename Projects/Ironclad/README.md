# Ironclad

A Space Engineers client plugin (Pulsar) that makes a heavy-armor copy of a local blueprint. Every light armor block (cubes, slopes, corners, half blocks, panels and round armor) becomes its heavy version. The original blueprint is never changed.

The plugin's character is the **Shipwright**.

## Use

1. `/ironclad` opens the window. Pick a blueprint. It's checked straight away and nothing is written. You see each kind of light block, what it becomes and how many, then the light armor with no heavy match. You also see how much heavier the copy is and how many more parts it takes to build.
2. **Make Heavy Copy** writes the copy as a new local blueprint, `<name> (heavy)`, with the original's picture. It never overwrites: if that blueprint already exists, it stops.
3. In the blueprint screen (F10), press Refresh to see the copy. Load it in a projector or a test world. Heavy armor is much heavier, so check thrust first.

Chat commands:

| Command | What it does |
|---|---|
| `/ironclad` | Opens the window |
| `/ironclad check <blueprint>` | Reports in chat, writes nothing |
| `/ironclad make <blueprint>` | Writes the heavy copy |
| `/ironclad chat off\|quiet\|normal\|chatty` | How much the Shipwright comments |
| `/ironclad name <name>` | Renames the Shipwright in chat; on its own it puts the name back |

## What changes

- Only the block type of placed plain armor blocks changes. Position, rotation, colour, skin and every functional block (with its inventory and toolbar) stay as they are.
- The copy gets its own name and no Workshop id, so publishing it can't overwrite the original's Workshop item. The game's `bp.sbcB5` cache isn't copied; the game rebuilds it.
- A projection saved inside one of the ship's projectors is left as it is.

## Which blocks have a match

- **Vanilla:** all 116 light armor blocks that have a heavy version. The old round armor (`LargeRoundArmor_Slope`, `_Corner`, `_CornerInv`, hidden from the block menu) and the blast door blocks have no heavy version, so they're left and listed.
- **Modded armor** is read from the mods loaded in the current world. A modded block is swapped only when exactly one heavy block with the same grid size, block size and shape exists under the usual names (Light to Heavy, BlockArmor to HeavyBlockArmor, Half to HeavyHalf, Armor to HeavyArmor). Otherwise it's left and listed with a count.

## Server

Client only. It reads and writes blueprint files on your PC and sends nothing to the server. It gives no in-game advantage: you could make the same blueprint by hand.

## Credit

The vanilla light-to-heavy pairs were derived from the block table in [MalzSmith's Drydock](https://github.com/MalzSmith/Drydock) (GPL-3.0). Ironclad is GPL-3.0 as well, like the rest of this repository.
