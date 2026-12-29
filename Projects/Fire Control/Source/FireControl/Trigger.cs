using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces;
using TimShared;
using VRage.Utils;

namespace FireControl;

/// <summary>
/// Holds fire on a set of guns while the Fire button is held.
///
/// WeaponCore only keeps a gun firing from its Shoot On action when the gun's Shoot Mode is Key Toggle or Key Fire:
/// in Mouse Control it stops the gun again unless the left mouse button is down, and in AI Shoot it doesn't take the
/// action as a manual trigger. So for those two modes the gun is switched to Key Toggle when the button goes down
/// (the same setting change as in the terminal), fired once the server has confirmed the switch, and put back to
/// its own mode when the button comes up, so the mouse keeps working as before. Guns already on Key Toggle / Key
/// Fire, and guns WeaponCore doesn't run, are just fired.
///
/// Modes still to put back are kept in a per-world file, so a crash or disconnect mid-burst is undone the next time
/// the gun is seen.
/// </summary>
internal static class Trigger
{
	private const string ShootOn = "Shoot_On";

	private const string ShootOff = "Shoot_Off";

	private const string ShootMode = "WC_Shoot Mode";

	private const long KeyToggle = 2;

	private const int WaitTicks = 180;

	private sealed class Shot
	{
		public IMyTerminalBlock Gun;

		/// <summary>The gun's own Shoot Mode to put back, or -1 if it wasn't switched.</summary>
		public long Mode = -1;

		public bool On;

		public int Waited;
	}

	private static readonly List<Shot> s_shots = new List<Shot>();

	/// <summary>Block id to Shoot Mode, for guns switched to Key Toggle and not yet put back.</summary>
	private static readonly Dictionary<long, long> s_restore = new Dictionary<long, long>();

	private static string s_file;

	public static bool Firing => s_shots.Count > 0;

	/// <summary>Fires these guns while called every tick; a different set stops the old one first.</summary>
	public static void Hold(IList<IMyTerminalBlock> guns)
	{
		if (!Same(guns))
		{
			Release();
			foreach (IMyTerminalBlock gun in guns)
			{
				if (gun != null && !gun.Closed)
				{
					Start(gun);
				}
			}
			Save();
		}
		foreach (Shot shot in s_shots)
		{
			if (shot.On || shot.Gun.Closed)
			{
				continue;
			}
			if (shot.Gun.GetValue<long>(ShootMode) == KeyToggle)
			{
				Apply(shot.Gun, ShootOn);
				shot.On = true;
			}
			else if (++shot.Waited == WaitTicks)
			{
				MyLog.Default.WriteLineAndConsole($"[FireControl] {shot.Gun.CustomName}: the server didn't confirm Key Toggle in {WaitTicks / 60} s; not fired.");
			}
		}
	}

	private static bool Same(IList<IMyTerminalBlock> guns)
	{
		if (guns.Count != s_shots.Count)
		{
			return false;
		}
		for (int i = 0; i < guns.Count; i++)
		{
			if (s_shots[i].Gun != guns[i])
			{
				return false;
			}
		}
		return true;
	}

	private static void Start(IMyTerminalBlock gun)
	{
		Shot shot = new Shot { Gun = gun };
		s_shots.Add(shot);
		long mode = gun.GetProperty(ShootMode) != null ? gun.GetValue<long>(ShootMode) : -1;
		if (mode == 0 || mode == 1)
		{
			shot.Mode = mode;
			s_restore[gun.EntityId] = mode;
			Set(gun, KeyToggle);
		}
		else
		{
			Apply(gun, ShootOn);
			shot.On = true;
		}
	}

	/// <summary>Stops firing and puts every switched gun back to its own Shoot Mode.</summary>
	public static void Release()
	{
		if (s_shots.Count == 0)
		{
			return;
		}
		foreach (Shot shot in s_shots)
		{
			if (shot.Gun.Closed)
			{
				continue;
			}
			if (shot.On)
			{
				Apply(shot.Gun, ShootOff);
			}
			if (shot.Mode >= 0)
			{
				// Sent even if the switch to Key Toggle hasn't come back yet: the server gets both in order.
				Set(shot.Gun, shot.Mode);
				s_restore.Remove(shot.Gun.EntityId);
			}
		}
		s_shots.Clear();
		Save();
	}

	/// <summary>A gun seen again after a crash or disconnect mid-burst: put its Shoot Mode back.</summary>
	public static void Seen(IMyTerminalBlock gun)
	{
		if (s_restore.Count == 0 || !s_restore.TryGetValue(gun.EntityId, out long mode) || s_shots.Any(s => s.Gun == gun))
		{
			return;
		}
		if (gun.GetProperty(ShootMode) != null && gun.GetValue<long>(ShootMode) == KeyToggle)
		{
			Set(gun, mode);
		}
		s_restore.Remove(gun.EntityId);
		Save();
	}

	private static void Apply(IMyTerminalBlock gun, string action)
	{
		try
		{
			gun.GetActionWithName(action)?.Apply(gun);
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[FireControl] {action} failed on {gun.CustomName}: {ex.Message}");
		}
	}

	private static void Set(IMyTerminalBlock gun, long mode)
	{
		try
		{
			gun.SetValue(ShootMode, mode);
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[FireControl] Shoot Mode on {gun.CustomName}: {ex.Message}");
		}
	}

	private static string WorldFile()
	{
		string world = MyAPIGateway.Session?.Name ?? "Unknown";
		string safe = new string(world.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());
		return $"FireControl_{safe}_ShootModes.txt";
	}

	/// <summary>Lines "&lt;block id&gt;=&lt;Shoot Mode&gt;".</summary>
	public static void LoadWorld()
	{
		s_shots.Clear();
		s_restore.Clear();
		s_file = WorldFile();
		try
		{
			if (!PluginStorage.FileExists(s_file, typeof(Trigger)))
			{
				return;
			}
			using TextReader reader = PluginStorage.Read(s_file, typeof(Trigger));
			string line;
			while ((line = reader.ReadLine()) != null)
			{
				string[] parts = line.Split('=');
				if (parts.Length == 2 && long.TryParse(parts[0], out long id) && long.TryParse(parts[1], out long mode) && mode >= 0 && mode <= 3)
				{
					s_restore[id] = mode;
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
			using TextWriter writer = PluginStorage.Write(s_file, typeof(Trigger));
			foreach (KeyValuePair<long, long> r in s_restore)
			{
				writer.WriteLine(r.Key + "=" + r.Value);
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[FireControl] Could not save {s_file}: {ex.Message}");
		}
	}

	/// <summary>World unload: stop and put modes back while the guns can still be reached.</summary>
	public static void UnloadWorld()
	{
		Release();
		s_file = null;
	}
}
