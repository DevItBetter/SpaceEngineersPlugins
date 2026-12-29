using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces;
using Sandbox.ModAPI.Interfaces.Terminal;
using TimShared;
using VRage.Utils;

namespace FireControl;

/// <summary>How the turrets of a weapon group behave.</summary>
internal enum TurretMode
{
	/// <summary>As you set them up: WeaponCore's turret AI tracks and shoots on its own. Fire Control changes nothing.</summary>
	Turret,

	/// <summary>WeaponCore's Manual control mode: they aim where your crosshair points, so from the cockpit they act like forward guns.</summary>
	Crosshair,

	/// <summary>Targeting switched off, so they sit at their rest position and fire along it like fixed guns.</summary>
	Fixed
}

/// <summary>
/// Switches the turrets of a group between turret, crosshair and fixed mode, on the player's press only, through the
/// same WeaponCore terminal settings the player would change by hand (Control Mode, and the Grids / Projectiles /
/// Biologicals / Meteors target switches). The settings each turret had before are kept per world and put back when
/// the group goes back to turret mode. Changes are sent a few per tick so a big group doesn't flood the server.
/// Turrets WeaponCore runs use its settings; other turrets use their own target switches (fixed mode also turns
/// them straight out from the mount, azimuth and elevation 0) and have no crosshair mode. Fixed guns are left alone.
/// </summary>
internal static class Turrets
{
	private const string ControlModes = "WC_ControlModes";

	private const long ControlAuto = 0;

	private const long ControlManual = 1;

	private const int ChangesPerTick = 4;

	private static readonly string[] TargetSwitches = { "WC_Grids", "WC_Projectiles", "WC_Biologicals", "WC_Meteors" };

	/// <summary>The target switches of a turret WeaponCore doesn't run, and its idle rotation.</summary>
	private static readonly string[] VanillaSwitches = { "TargetMeteors", "TargetMissiles", "TargetSmallShips", "TargetLargeShips", "TargetCharacters", "TargetStations", "EnableIdleRotation" };

	private sealed class Saved
	{
		public long Control;

		public readonly Dictionary<string, bool> Switches = new Dictionary<string, bool>();
	}

	private struct Change
	{
		public IMyTerminalBlock Block;

		public string Property;

		public long Number;

		public bool IsSwitch;

		public bool On;

		/// <summary>Turn a non-WeaponCore turret to azimuth 0, elevation 0 (straight out from its mount).</summary>
		public bool Home;
	}

	private static readonly Dictionary<long, Saved> s_saved = new Dictionary<long, Saved>();

	private static readonly Dictionary<string, TurretMode> s_modes = new Dictionary<string, TurretMode>();

	private static readonly Queue<Change> s_queue = new Queue<Change>();

	private static string s_file;

	/// <summary>
	/// A turret: any turret block, run by WeaponCore or not, or another WeaponCore weapon that tracks targets (a
	/// launcher with guided ammo, a sorter turret). The visibility checks used here only read the block.
	/// </summary>
	public static bool IsTracking(IMyTerminalBlock block)
	{
		if (block is IMyLargeTurretBase)
		{
			return true;
		}
		if (!Armory.IsWeaponCore(block) || block.GetProperty(ControlModes) == null)
		{
			return false;
		}
		foreach (string id in TargetSwitches)
		{
			if (Shown(block, id))
			{
				return true;
			}
		}
		return false;
	}

	private static bool Shown(IMyTerminalBlock block, string id)
	{
		try
		{
			return block.GetProperty(id) is IMyTerminalControl control && control.Visible != null && control.Visible(block);
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[FireControl] Visible check {id}: {ex.Message}");
			return false;
		}
	}

	private static string Key(IMyShipController seat, WeaponGroup group)
	{
		return seat.CubeGrid.EntityId + "/" + group.Name;
	}

	public static TurretMode ModeOf(IMyShipController seat, WeaponGroup group)
	{
		return seat?.CubeGrid != null && group != null && s_modes.TryGetValue(Key(seat, group), out TurretMode mode) ? mode : TurretMode.Turret;
	}

	public static int TrackingCount(WeaponGroup group)
	{
		return group?.Guns.Count(IsTracking) ?? 0;
	}

	public static string Label(TurretMode mode)
	{
		switch (mode)
		{
		case TurretMode.Crosshair:
			return "crosshair";
		case TurretMode.Fixed:
			return "fixed";
		default:
			return "turret AI";
		}
	}

	/// <summary>Turret AI, then crosshair, then fixed, then back. Returns false when the group has no turrets to switch.</summary>
	public static bool Cycle(IMyShipController seat, WeaponGroup group)
	{
		if (seat?.CubeGrid == null || group == null || TrackingCount(group) == 0)
		{
			return false;
		}
		TurretMode next = (TurretMode)(((int)ModeOf(seat, group) + 1) % 3);
		Set(seat, group, next);
		return true;
	}

	public static void Set(IMyShipController seat, WeaponGroup group, TurretMode mode)
	{
		int noCrosshair = 0;
		foreach (IMyTerminalBlock gun in group.Guns)
		{
			if (!IsTracking(gun))
			{
				continue;
			}
			bool weaponCore = Armory.IsWeaponCore(gun) && gun.GetProperty(ControlModes) != null;
			// A turret WeaponCore doesn't run has no crosshair mode (aiming it at the crosshair would be the plugin
			// aiming); it stays on its own AI.
			TurretMode own = !weaponCore && mode == TurretMode.Crosshair ? TurretMode.Turret : mode;
			if (own != mode)
			{
				noCrosshair++;
			}
			if (!s_saved.TryGetValue(gun.EntityId, out Saved saved))
			{
				if (own == TurretMode.Turret)
				{
					continue;
				}
				saved = new Saved { Control = weaponCore ? gun.GetValue<long>(ControlModes) : -1 };
				foreach (string id in weaponCore ? TargetSwitches : VanillaSwitches)
				{
					if (weaponCore ? Shown(gun, id) : gun.GetProperty(id) != null)
					{
						saved.Switches[id] = gun.GetValueBool(id);
					}
				}
				s_saved[gun.EntityId] = saved;
			}
			if (saved.Control >= 0)
			{
				Queue(gun, own == TurretMode.Turret ? saved.Control : own == TurretMode.Crosshair ? ControlManual : ControlAuto);
			}
			foreach (KeyValuePair<string, bool> sw in saved.Switches)
			{
				Queue(gun, sw.Key, own == TurretMode.Fixed ? false : sw.Value);
			}
			if (own == TurretMode.Fixed && saved.Control < 0)
			{
				s_queue.Enqueue(new Change { Block = gun, Home = true });
			}
			if (own == TurretMode.Turret)
			{
				s_saved.Remove(gun.EntityId);
			}
		}
		if (noCrosshair > 0)
		{
			MyAPIGateway.Utilities.ShowNotification($"Fire Control: {noCrosshair} turret(s) without WeaponCore have no crosshair mode and stay on turret AI", 3000);
		}
		if (mode == TurretMode.Turret)
		{
			s_modes.Remove(Key(seat, group));
		}
		else
		{
			s_modes[Key(seat, group)] = mode;
		}
		Save();
	}

	private static void Queue(IMyTerminalBlock gun, long control)
	{
		if (gun.GetValue<long>(ControlModes) != control)
		{
			s_queue.Enqueue(new Change { Block = gun, Property = ControlModes, Number = control });
		}
	}

	private static void Queue(IMyTerminalBlock gun, string id, bool on)
	{
		if (gun.GetValueBool(id) != on)
		{
			s_queue.Enqueue(new Change { Block = gun, Property = id, IsSwitch = true, On = on });
		}
	}

	public static bool Busy => s_queue.Count > 0;

	/// <summary>Sends the next few setting changes. Each is the terminal's own request, as if set by hand.</summary>
	public static void Update()
	{
		for (int i = 0; i < ChangesPerTick && s_queue.Count > 0; i++)
		{
			Change c = s_queue.Dequeue();
			if (c.Block == null || c.Block.Closed)
			{
				continue;
			}
			try
			{
				if (c.Home)
				{
					if (c.Block is IMyLargeTurretBase turret)
					{
						turret.SetManualAzimuthAndElevation(0f, 0f);
						turret.SyncAzimuth();
						turret.SyncElevation();
					}
				}
				else if (c.IsSwitch)
				{
					c.Block.SetValueBool(c.Property, c.On);
				}
				else
				{
					c.Block.SetValue(c.Property, c.Number);
				}
			}
			catch (Exception ex)
			{
				MyLog.Default.WriteLineAndConsole($"[FireControl] Setting {c.Property ?? "home"} on {c.Block.CustomName}: {ex.Message}");
			}
		}
	}

	private static string WorldFile()
	{
		string world = MyAPIGateway.Session?.Name ?? "Unknown";
		string safe = new string(world.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());
		return $"FireControl_{safe}_Turrets.txt";
	}

	/// <summary>
	/// Lines: "mode=&lt;grid id&gt;/&lt;group&gt;=&lt;Crosshair|Fixed&gt;" and
	/// "saved=&lt;block id&gt;=&lt;control&gt;;Grids:1;Projectiles:0..." (the settings to put back).
	/// </summary>
	public static void LoadWorld()
	{
		s_saved.Clear();
		s_modes.Clear();
		s_queue.Clear();
		s_file = WorldFile();
		try
		{
			if (!PluginStorage.FileExists(s_file, typeof(Turrets)))
			{
				return;
			}
			using TextReader reader = PluginStorage.Read(s_file, typeof(Turrets));
			string line;
			while ((line = reader.ReadLine()) != null)
			{
				int eq = line.IndexOf('=');
				int last = line.LastIndexOf('=');
				if (eq <= 0 || last <= eq)
				{
					continue;
				}
				string kind = line.Substring(0, eq);
				string key = line.Substring(eq + 1, last - eq - 1);
				string value = line.Substring(last + 1);
				if (kind == "mode" && Enum.TryParse(value, out TurretMode mode) && mode != TurretMode.Turret)
				{
					s_modes[key] = mode;
				}
				else if (kind == "saved" && long.TryParse(key, out long id))
				{
					string[] parts = value.Split(';');
					if (!long.TryParse(parts[0], out long control))
					{
						continue;
					}
					Saved saved = new Saved { Control = control };
					for (int i = 1; i < parts.Length; i++)
					{
						string[] kv = parts[i].Split(':');
						if (kv.Length == 2 && (TargetSwitches.Contains(kv[0]) || VanillaSwitches.Contains(kv[0])))
						{
							saved.Switches[kv[0]] = kv[1] == "1";
						}
					}
					s_saved[id] = saved;
				}
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[FireControl] Could not read {s_file}: {ex.Message}");
		}
	}

	private static void Save()
	{
		if (s_file == null)
		{
			return;
		}
		try
		{
			using TextWriter writer = PluginStorage.Write(s_file, typeof(Turrets));
			foreach (KeyValuePair<string, TurretMode> m in s_modes)
			{
				writer.WriteLine("mode=" + m.Key + "=" + m.Value);
			}
			foreach (KeyValuePair<long, Saved> s in s_saved)
			{
				writer.WriteLine("saved=" + s.Key + "=" + s.Value.Control + string.Concat(s.Value.Switches.Select(sw => ";" + sw.Key + ":" + (sw.Value ? "1" : "0"))));
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[FireControl] Could not save {s_file}: {ex.Message}");
		}
	}

	/// <summary>Called on world unload. Changes not yet sent are dropped; the saved settings stay for next time.</summary>
	public static void UnloadWorld()
	{
		s_queue.Clear();
		s_file = null;
	}
}
