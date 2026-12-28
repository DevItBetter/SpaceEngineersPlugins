using System;
using System.Collections.Generic;
using System.IO;
using Sandbox.ModAPI;
using TimShared;
using VRage.Input;
using VRage.Utils;

namespace FireControl;

/// <summary>What a joystick button can be bound to.</summary>
internal enum StickAction
{
	NextGroup,
	PreviousGroup,
	NextGun,
	PreviousGun,
	Fire,
	GroupOrSingle
}

/// <summary>
/// One joystick button: the game's joystick slot (0 = the joystick picked in Controls, 1 = the second one) and the
/// button or hat direction on it.
/// </summary>
internal struct StickButton
{
	public int Device;

	public MyJoystickButtonsEnum Button;

	public bool IsSet => Button != MyJoystickButtonsEnum.None;

	public string Text
	{
		get
		{
			if (!IsSet)
			{
				return "(not bound)";
			}
			string name = ButtonName(Button);
			return Device == 0 ? "Stick 1 " + name : "Stick 2 " + name;
		}
	}

	public override string ToString()
	{
		return IsSet ? Device + ":" + Button : "";
	}

	public static bool TryParse(string text, out StickButton button)
	{
		button = default;
		string[] parts = (text ?? "").Split(':');
		if (parts.Length != 2 || !int.TryParse(parts[0], out int device) || device < 0 || device > 1
			|| !Enum.TryParse(parts[1], out MyJoystickButtonsEnum b) || !Enum.IsDefined(typeof(MyJoystickButtonsEnum), b))
		{
			return false;
		}
		button = new StickButton { Device = device, Button = b };
		return true;
	}

	public static string ButtonName(MyJoystickButtonsEnum button)
	{
		switch (button)
		{
		case MyJoystickButtonsEnum.JDUp:
			return "hat up";
		case MyJoystickButtonsEnum.JDDown:
			return "hat down";
		case MyJoystickButtonsEnum.JDLeft:
			return "hat left";
		case MyJoystickButtonsEnum.JDRight:
			return "hat right";
		default:
			// J01 .. J16 -> "button 1" .. "button 16".
			return "button " + ((int)button - (int)MyJoystickButtonsEnum.J01 + 1);
		}
	}
}

/// <summary>
/// The button bindings and the HUD switch, the same in every world. Stored as name=value lines in
/// FireControl_Settings.txt in the plugin's local storage.
/// </summary>
internal static class Settings
{
	private const string FileName = "FireControl_Settings.txt";

	public static readonly StickAction[] Actions = (StickAction[])Enum.GetValues(typeof(StickAction));

	private static readonly StickButton[] s_binds = new StickButton[Actions.Length];

	public static bool Hud = true;

	public static StickButton Get(StickAction action)
	{
		return s_binds[(int)action];
	}

	/// <summary>Binds a button to an action. A button can only do one thing, so any other action that had it loses it.</summary>
	public static void Set(StickAction action, StickButton button)
	{
		if (button.IsSet)
		{
			for (int i = 0; i < s_binds.Length; i++)
			{
				if (s_binds[i].Device == button.Device && s_binds[i].Button == button.Button)
				{
					s_binds[i] = default;
				}
			}
		}
		s_binds[(int)action] = button;
		Save();
	}

	public static string Label(StickAction action)
	{
		switch (action)
		{
		case StickAction.NextGroup:
			return "Next group";
		case StickAction.PreviousGroup:
			return "Previous group";
		case StickAction.NextGun:
			return "Next gun";
		case StickAction.PreviousGun:
			return "Previous gun";
		case StickAction.Fire:
			return "Fire (hold)";
		default:
			return "Group / single gun";
		}
	}

	public static void Load()
	{
		try
		{
			if (!PluginStorage.FileExists(FileName, typeof(Settings)))
			{
				return;
			}
			Dictionary<string, string> values = new Dictionary<string, string>();
			using (TextReader reader = PluginStorage.Read(FileName, typeof(Settings)))
			{
				string line;
				while ((line = reader.ReadLine()) != null)
				{
					int equals = line.IndexOf('=');
					if (equals > 0)
					{
						values[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
					}
				}
			}
			foreach (StickAction action in Actions)
			{
				if (values.TryGetValue(action.ToString(), out string text) && StickButton.TryParse(text, out StickButton button))
				{
					s_binds[(int)action] = button;
				}
			}
			if (values.TryGetValue("Hud", out string hud) && bool.TryParse(hud, out bool on))
			{
				Hud = on;
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[FireControl] Could not read the settings: {ex.Message}");
		}
	}

	public static void Save()
	{
		try
		{
			using (TextWriter writer = PluginStorage.Write(FileName, typeof(Settings)))
			{
				foreach (StickAction action in Actions)
				{
					writer.WriteLine(action + "=" + s_binds[(int)action]);
				}
				writer.WriteLine("Hud=" + Hud);
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[FireControl] Could not save the settings: {ex.Message}");
			MyAPIGateway.Utilities?.ShowMessage(Plugin.Name, "Could not save the settings: " + ex.Message);
		}
	}
}
