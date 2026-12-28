using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace DamageReport;

public partial class DamageReportScreen
{
	private void CreateHelp()
	{
		MyGuiControlMultilineText help = new MyGuiControlMultilineText(new Vector2(0f, -0.315f), new Vector2(0.84f, 0.62f), null, "Blue", 0.8f, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP, null, drawScrollbarV: true, drawScrollbarH: false, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP)
		{
			OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP
		};
		help.AppendText(HelpText);
		Add(help, _helpControls);
		AddButton(0.315f, 0.375f, "Back", () => ShowPage(_mainControls), _helpControls);
	}

	private const string HelpText =
		"WHAT IT DOES\n" +
		"Damage Report compares a ship or station to its blueprint and tells you which blocks are missing, which are damaged and which are changed, and how many parts it takes to put everything right. It reads your grid and changes nothing.\n\n" +
		"LINING UP (ONCE)\n" +
		"Load the grid's blueprint in a projector on the grid and line it up as you would for welding, so the projection sits on the real blocks. Open this window, pick the grid at the top and the projector at the bottom, and press Line Up. The plugin saves every block of the projection, in the grid's own block positions, as the grid's plan. From then on it works without the projector, even if the projector is turned off, reloaded with something else or destroyed.\n" +
		"Line Up refuses a projection that doesn't sit exactly on the grid and says so: more than a few blocks where it expects others, or less than three quarters of the grid's blocks matched (blocks you added since the blueprint count against it). Pressing it again on a grid that has a plan replaces the plan, after asking.\n" +
		"Only the main grid of the blueprint is saved for now. Subgrids (on rotors, pistons and hinges) are left out, and the plan says how many.\n\n" +
		"THE LISTS\n" +
		"Missing: in the plan, but nothing is there.\n" +
		"Damaged: the right block in the right place, but short of parts, below full integrity, or deformed.\n" +
		"Changed: something else is there (another block or another variant of it), or the right block turned another way. Armor cubes look the same any way round, so their rotation doesn't count. With the Changed dropdown at the bottom left on blocks + paint, another colour or skin counts too; on hidden, changed blocks are left out of the lists, counts, parts, HUD and highlight.\n" +
		"OK: as planned. Not in plan: blocks on the grid the plan doesn't have. OK and Not in plan show one line per block type.\n" +
		"Positions are the grid's own block coordinates. Click a header to sort; Find keeps the rows with what you type.\n\n" +
		"THE PARTS TOTAL\n" +
		"Repair: the parts to rebuild every missing block and finish every damaged one (what the game says each block is short of). Damage that hasn't destroyed a part needs only welding, so it adds nothing. +Changed: what rebuilding the changed blocks as planned would take. Paint needs no parts. Part names come from the game, so modded parts show by their own names.\n\n" +
		"THE HUD\n" +
		"HUD: on shows a short report at the side of the screen: the grid's name and its missing, damaged and changed counts (or all clear), the four parts it needs most for repairs, and any warning. It follows the grid you're piloting when that grid has a plan, otherwise the grid picked last in this window, and checks again every ten seconds. Move HUD closes this window; move the mouse to place the HUD and left click to keep it there (Esc or right click leaves it where it was). The hotkey Ctrl+Alt+D turns it on and off; change it with HudKey= in the settings file. Hiding the game's HUD hides it too.\n\n" +
		"HIGHLIGHT\n" +
		"Highlight blocks outlines the blocks of the report in the world, seen through walls: missing in red, damaged in yellow, changed in blue (up to 500). It follows the same grid as the HUD (the one you're piloting if it has a plan, otherwise the one picked here) and checks again every ten seconds; a block drops out as soon as it's built or welded to full. /dr highlight does the same.\n\n" +
		"WHEN IT ASKS YOU TO LINE UP AGAIN\n" +
		"If the plan no longer fits the grid (too many blocks where the plan expects others), it says the alignment is lost instead of calling the whole ship missing. That happens when the grid's block positions change, for example when it merged into another grid. When the grid split or merged since the line-up, a yellow line says so; the report still shows if it fits.\n" +
		"If a grid comes back with a new id, a plan saved for a grid of the same name and size is tried, and moved to it if it fits.\n\n" +
		"WHICH GRIDS\n" +
		"Your own grids, your faction's and grids nobody owns, within reach: within 15 m of you or connected to you by antenna, the same rule as the terminal. The grid you're piloting comes first; grids with a plan have a * after their name.\n\n" +
		"WHAT THE SERVER SEES\n" +
		"Nothing: it sends no request and uses only what the game has already sent to your PC.\n\n" +
		"COMMANDS\n" +
		"/dr opens this window. /dr chat off, quiet, normal or chatty sets how much the Surveyor comments. /dr hud turns the HUD on or off and /dr hud move places it. /dr highlight (or /dr hl) turns the block highlight on or off. /dr name and a name changes what its chat lines show under; on its own it puts it back. /tim opens whichever of our plugin windows you used last, and the list at the top left of this window switches to another of our plugins. The terminal (K or I) has a Toolbox tab that lists our loaded plugins.\n\n" +
		"FILES\n" +
		"Settings are in DamageReport_Settings.txt, the plans in DamageReport_Plan_<grid id>.xml with a list in DamageReport_Plans.xml, all in %AppData%\\SpaceEngineers\\Storage\\DamageReport. Plans aren't tied to a world, so they follow a ship between servers and sectors.";
}
