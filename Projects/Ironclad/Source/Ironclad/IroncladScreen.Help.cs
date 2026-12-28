using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace Ironclad;

public partial class IroncladScreen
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
		"Ironclad makes a heavy-armor copy of one of your local blueprints: every light armor block (cubes, slopes, corners, half blocks, panels, round armor) becomes its heavy version. The original blueprint is never changed.\n\n" +
		"CHECK, THEN MAKE\n" +
		"Pick a blueprint at the top. It's checked straight away and nothing is written: the list shows each kind of light block, what it becomes and how many, then the light armor that has no heavy match (in yellow). The line above says how much heavier the copy is, and the table on the right how many more parts it takes to build.\n" +
		"Make Heavy Copy writes the copy as a new blueprint called \"<name> (heavy)\" next to the original, with the original's picture. It won't overwrite anything: if that blueprint already exists, rename or delete it first. In the blueprint screen (F10), press Refresh to see the new one.\n\n" +
		"WHAT CHANGES AND WHAT DOESN'T\n" +
		"Only the block type of placed plain armor blocks changes. Position, rotation, colour, skin and every functional block (thrusters, turrets, cargo, and their inventories and toolbars) stay exactly as they are. The copy gets no Workshop id, so publishing it can't overwrite the original's Workshop item. A projection saved inside one of the ship's projectors is left as it is.\n\n" +
		"WHICH BLOCKS HAVE A MATCH\n" +
		"Vanilla: all 116 light armor blocks that have a heavy version. A few have none and are left: the old round armor (LargeRoundArmor_Slope, _Corner, _CornerInv, no longer in the block menu) and the blast door blocks.\n" +
		"Modded armor: read from the mods loaded in this world, so open the plugin in a world with the ship's mods. A modded block is swapped only when exactly one heavy block of the same grid size, block size and shape exists under the usual names (Light to Heavy, BlockArmor to HeavyBlockArmor, Half to HeavyHalf, Armor to HeavyArmor). Otherwise it's left and listed. Blocks from mods that aren't loaded show \"not loaded in this world\".\n\n" +
		"HEAVY ARMOR IS HEAVY\n" +
		"Heavy armor weighs several times more than light armor. Check the copy's thrust and lift in a test world before you build it.\n\n" +
		"WHAT THE SERVER SEES\n" +
		"Nothing: it only reads and writes blueprint files on your PC and sends nothing to the server.\n\n" +
		"COMMANDS\n" +
		"/ironclad opens this window. /ironclad check <blueprint> reports in chat and writes nothing; /ironclad make <blueprint> writes the copy. /ironclad chat off, quiet, normal or chatty sets how much the Shipwright comments. /ironclad name and a name changes what its chat lines show under; on its own it puts it back. /tim opens whichever of our plugin windows you used last, and the list at the top left of this window switches to another of our plugins.\n\n" +
		"FILES\n" +
		"Settings are in Ironclad_Settings.txt in %AppData%\\SpaceEngineers\\Storage\\Ironclad. Blueprints are in %AppData%\\SpaceEngineers\\Blueprints\\local.\n\n" +
		"CREDIT\n" +
		"The vanilla light-to-heavy pairs were derived from the block table in MalzSmith's Drydock (GPL-3.0).";
}
