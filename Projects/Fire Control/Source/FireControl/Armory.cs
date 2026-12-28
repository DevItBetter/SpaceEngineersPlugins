using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces;
using VRage.Game.Entity;

namespace FireControl;

/// <summary>A block group on the ship that holds at least one weapon, with only its weapons.</summary>
internal sealed class WeaponGroup
{
	public string Name;

	public readonly List<IMyTerminalBlock> Guns = new List<IMyTerminalBlock>();

	/// <summary>How many of the guns are WeaponCore tracking weapons (turrets), counted when the groups are read.</summary>
	public int Turrets;
}

/// <summary>
/// The weapon groups of the ship you're seated in, which one is selected, and firing.
///
/// Firing uses each weapon block's own "Shoot_On" / "Shoot_Off" terminal actions, the same ones a toolbar slot runs.
/// On WeaponCore weapons (and vanilla guns, which WeaponCore takes over) those send WeaponCore's shoot request for that
/// player, so one gun of a group can fire alone. The plugin never aims, picks targets or fires on its own: it fires
/// only while the Fire button is held, and stops when it's let go.
/// </summary>
internal static class Armory
{
	private const string ShootOn = "Shoot_On";

	private const string ShootOff = "Shoot_Off";

	private static readonly List<WeaponGroup> s_groups = new List<WeaponGroup>();

	private static readonly List<IMyTerminalBlock> s_firing = new List<IMyTerminalBlock>();

	private static readonly List<Sandbox.ModAPI.Ingame.IMyBlockGroup> s_groupScratch = new List<Sandbox.ModAPI.Ingame.IMyBlockGroup>();

	private static readonly List<Sandbox.ModAPI.Ingame.IMyTerminalBlock> s_blockScratch = new List<Sandbox.ModAPI.Ingame.IMyTerminalBlock>();

	private static IMyShipController s_seat;

	private static int s_groupIndex;

	private static int s_gunIndex;

	private static string s_groupName;

	private static long s_gunId;

	public static bool Single { get; private set; }

	public static bool Firing => s_firing.Count > 0;

	public static IReadOnlyList<WeaponGroup> Groups => s_groups;

	public static IMyShipController Seat => s_seat;

	public static WeaponGroup Group => s_groupIndex >= 0 && s_groupIndex < s_groups.Count ? s_groups[s_groupIndex] : null;

	public static IMyTerminalBlock Gun
	{
		get
		{
			WeaponGroup group = Group;
			return group != null && s_gunIndex >= 0 && s_gunIndex < group.Guns.Count ? group.Guns[s_gunIndex] : null;
		}
	}

	/// <summary>
	/// Rereads the weapon groups of the ship the player is seated in (null when not seated). Keeps the selection by
	/// group name and gun when they're still there.
	/// </summary>
	public static void Refresh(IMyShipController seat)
	{
		s_seat = seat;
		s_groups.Clear();
		if (seat?.CubeGrid == null)
		{
			return;
		}
		IMyGridTerminalSystem terminal = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(seat.CubeGrid);
		if (terminal == null)
		{
			return;
		}
		s_groupScratch.Clear();
		terminal.GetBlockGroups(s_groupScratch);
		foreach (Sandbox.ModAPI.Ingame.IMyBlockGroup blockGroup in s_groupScratch)
		{
			s_blockScratch.Clear();
			blockGroup.GetBlocks(s_blockScratch);
			WeaponGroup group = null;
			foreach (Sandbox.ModAPI.Ingame.IMyTerminalBlock block in s_blockScratch)
			{
				if (block is IMyTerminalBlock gun && IsWeapon(gun) && gun.HasLocalPlayerAccess())
				{
					group = group ?? new WeaponGroup { Name = blockGroup.Name };
					group.Guns.Add(gun);
				}
			}
			if (group != null)
			{
				group.Guns.Sort((a, b) => string.Compare(a.CustomName, b.CustomName, StringComparison.CurrentCultureIgnoreCase));
				group.Turrets = Turrets.TrackingCount(group);
				s_groups.Add(group);
			}
		}
		s_groups.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
		s_groupScratch.Clear();
		s_blockScratch.Clear();

		s_groupIndex = Math.Max(0, s_groups.FindIndex(g => g.Name == s_groupName));
		WeaponGroup selected = Group;
		s_gunIndex = selected == null ? 0 : Math.Max(0, selected.Guns.FindIndex(g => g.EntityId == s_gunId));
		Remember();
	}

	/// <summary>
	/// A gun the player can fire from a toolbar: a vanilla gun or turret, or a WeaponCore weapon (WeaponCore puts its
	/// CoreComponent on the block). Either way it must have the Shoot_On action. The action's Enabled check isn't
	/// asked here: on WeaponCore weapons it can send a request to the server, so it's left to Apply, as a toolbar does.
	/// </summary>
	private static bool IsWeapon(IMyTerminalBlock block)
	{
		if (block.Closed || block.GetActionWithName(ShootOn) == null)
		{
			return false;
		}
		return block is IMyUserControllableGun || IsWeaponCore(block);
	}

	/// <summary>WeaponCore runs this block (it puts its CoreComponent on it). On TDU that includes vanilla guns and turrets.</summary>
	public static bool IsWeaponCore(IMyTerminalBlock block)
	{
		if (block is MyEntity entity && entity.Components != null)
		{
			foreach (Type type in entity.Components.GetComponentTypes())
			{
				if (type.Name == "CoreComponent")
				{
					return true;
				}
			}
		}
		return false;
	}

	public static void NextGroup(int step)
	{
		if (s_groups.Count == 0)
		{
			return;
		}
		s_groupIndex = (s_groupIndex + step + s_groups.Count) % s_groups.Count;
		s_gunIndex = 0;
		Remember();
	}

	/// <summary>Next or previous gun in the group. In group mode the first press switches to the selected gun alone.</summary>
	public static void NextGun(int step)
	{
		WeaponGroup group = Group;
		if (group == null || group.Guns.Count == 0)
		{
			return;
		}
		if (!Single)
		{
			Single = true;
		}
		else
		{
			s_gunIndex = (s_gunIndex + step + group.Guns.Count) % group.Guns.Count;
		}
		Remember();
	}

	public static void ToggleSingle()
	{
		Single = !Single;
	}

	private static void Remember()
	{
		s_groupName = Group?.Name;
		s_gunId = Gun?.EntityId ?? 0;
	}

	/// <summary>
	/// Holds fire on what's selected (the group, or the single gun) while <paramref name="hold"/> is true. A change of
	/// selection while firing moves the fire to the new selection.
	/// </summary>
	public static void SetFire(bool hold)
	{
		if (!hold)
		{
			StopFire();
			return;
		}
		WeaponGroup group = Group;
		if (group == null)
		{
			StopFire();
			return;
		}
		IMyTerminalBlock gun = Gun;
		bool same = Single ? s_firing.Count == 1 && s_firing[0] == gun : s_firing.Count == group.Guns.Count && s_firing.TrueForAll(group.Guns.Contains);
		if (same)
		{
			return;
		}
		StopFire();
		if (Single)
		{
			Shoot(gun, true);
		}
		else
		{
			foreach (IMyTerminalBlock block in group.Guns)
			{
				Shoot(block, true);
			}
		}
	}

	public static void StopFire()
	{
		foreach (IMyTerminalBlock block in s_firing)
		{
			Shoot(block, false, remember: false);
		}
		s_firing.Clear();
	}

	private static void Shoot(IMyTerminalBlock block, bool on, bool remember = true)
	{
		if (block == null || block.Closed)
		{
			return;
		}
		try
		{
			block.GetActionWithName(on ? ShootOn : ShootOff)?.Apply(block);
		}
		catch (Exception ex)
		{
			VRage.Utils.MyLog.Default.WriteLineAndConsole($"[FireControl] {(on ? ShootOn : ShootOff)} failed on {block.CustomName}: {ex.Message}");
		}
		if (on && remember)
		{
			s_firing.Add(block);
		}
	}

	/// <summary>The HUD line: what's selected and whether it's firing.</summary>
	public static string Status()
	{
		WeaponGroup group = Group;
		if (group == null)
		{
			return "Fire Control: no weapon groups on this ship";
		}
		string fire = Firing ? "FIRING" : "ready";
		string turrets = group.Turrets == 0 ? "" : " [turrets: " + Turrets.Label(Turrets.ModeOf(s_seat, group)) + (Turrets.Busy ? ", switching" : "") + "]";
		if (!Single)
		{
			return $"Fire Control: {group.Name} (all {group.Guns.Count}){turrets} - {fire}";
		}
		IMyTerminalBlock gun = Gun;
		string off = gun != null && !gun.IsWorking ? " (not working)" : "";
		return $"Fire Control: {group.Name} {s_gunIndex + 1}/{group.Guns.Count} {gun?.CustomName}{off}{turrets} - {fire}";
	}

	/// <summary>
	/// /fc check: what the selected group holds and how each gun is set up, so firing and turret-mode problems can be
	/// explained. A summary goes to chat, one line per gun to the game log. Only reads the blocks.
	/// </summary>
	public static void Check()
	{
		WeaponGroup group = Group;
		if (group == null)
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, s_seat == null ? "Sit in a cockpit, control seat or remote control first." : "No weapon groups on this ship.");
			return;
		}
		string[] modeNames = { "AI Shoot", "Mouse Control", "Key Toggle", "Key Fire" };
		Dictionary<string, int> counts = new Dictionary<string, int>();
		int turrets = 0, wcTurrets = 0, vanilla = 0;
		foreach (IMyTerminalBlock gun in group.Guns)
		{
			bool wc = IsWeaponCore(gun);
			bool turret = Turrets.IsTracking(gun);
			string mode = "no Shoot Mode";
			if (gun.GetProperty("Shoot Mode") != null)
			{
				long m = gun.GetValue<long>("Shoot Mode");
				mode = m >= 0 && m < modeNames.Length ? modeNames[m] : "mode " + m;
			}
			counts[mode] = counts.TryGetValue(mode, out int n) ? n + 1 : 1;
			turrets += turret ? 1 : 0;
			wcTurrets += turret && wc ? 1 : 0;
			vanilla += wc ? 0 : 1;
			long control = gun.GetProperty("ControlModes") != null ? gun.GetValue<long>("ControlModes") : -1;
			VRage.Utils.MyLog.Default.WriteLineAndConsole($"[FireControl] check {group.Name}: '{gun.CustomName}' type={gun.BlockDefinition.TypeIdString}/{gun.BlockDefinition.SubtypeId} wc={wc} turret={turret} shootMode={mode} control={control} working={gun.IsWorking}");
		}
		string modes = string.Join(", ", counts.Select(kv => kv.Value + " " + kv.Key));
		MyAPIGateway.Utilities.ShowMessage(Plugin.Name, $"{group.Name}: {group.Guns.Count} guns ({turrets} turrets, {wcTurrets} of them WeaponCore; {vanilla} guns without WeaponCore). Shoot Mode: {modes}. Details in the game log.");
	}

	public static void Clear()
	{
		StopFire();
		s_groups.Clear();
		s_seat = null;
		Single = false;
		s_groupIndex = 0;
		s_gunIndex = 0;
		s_groupName = null;
		s_gunId = 0;
	}
}
