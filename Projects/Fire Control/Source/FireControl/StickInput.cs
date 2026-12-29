using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Input;
using VRage.Utils;
#if !LINUX
using SharpDX.DirectInput;
#endif

namespace FireControl;

/// <summary>
/// One bindable input: a button or a hat direction on one device. Device is "di:&lt;instance guid&gt;" for a device
/// Fire Control reads itself (every button and hat), or "slot:0" / "slot:1" for the game's own two joysticks
/// (buttons 1-16 and one hat), used where Fire Control can't open devices itself.
/// Index: 0-127 = button 1-128; 1000 + hat * 4 + direction (0 up, 1 right, 2 down, 3 left) = a hat direction.
/// </summary>
internal struct StickButton
{
	public const int HatBase = 1000;

	public string Device;

	public string DeviceName;

	public int Index;

	public bool IsSet => !string.IsNullOrEmpty(Device);

	public bool Same(StickButton other)
	{
		return IsSet && other.IsSet && Device == other.Device && Index == other.Index;
	}

	public string Text => IsSet ? ShortName(DeviceName) + " " + InputName(Index) : "(not bound)";

	public static string InputName(int index)
	{
		if (index >= HatBase)
		{
			int hat = (index - HatBase) / 4;
			string[] dirs = { "up", "right", "down", "left" };
			return "hat " + (hat + 1) + " " + dirs[(index - HatBase) % 4];
		}
		return "button " + (index + 1);
	}

	/// <summary>
	/// A short device name for the window: "Throttle", "Stick" or "Pedals" when the name says so (an X-56 shows up as
	/// "Saitek Pro Flight X-56 Rhino Throttle" and "... Stick"), else the last two words.
	/// </summary>
	internal static string ShortName(string name)
	{
		name = (name ?? "").Trim();
		string lower = name.ToLowerInvariant();
		if (lower.Contains("throttle"))
		{
			return "Throttle";
		}
		if (lower.Contains("pedal") || lower.Contains("rudder"))
		{
			return "Pedals";
		}
		if (lower.Contains("stick"))
		{
			return "Stick";
		}
		string[] words = name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
		string tail = words.Length <= 2 ? name : words[words.Length - 2] + " " + words[words.Length - 1];
		return tail.Length == 0 ? "Stick" : tail.Length > 14 ? tail.Substring(0, 14) : tail;
	}

	/// <summary>Stored as device|index|name; the name is last because it may hold anything.</summary>
	public override string ToString()
	{
		return IsSet ? Device + "|" + Index + "|" + DeviceName : "";
	}

	public static bool TryParse(string text, out StickButton button)
	{
		button = default;
		string[] parts = (text ?? "").Split(new[] { '|' }, 3);
		if (parts.Length < 2 || parts[0].Length == 0 || !int.TryParse(parts[1], out int index) || index < 0)
		{
			return false;
		}
		button = new StickButton { Device = parts[0], Index = index, DeviceName = parts.Length > 2 ? parts[2] : "" };
		return true;
	}
}

/// <summary>
/// Reads joysticks. On Windows it opens every attached game controller itself through DirectInput, non-exclusive and
/// in the background (the same way the game opens its own), so all buttons and hats of a HOTAS stick and throttle can
/// be bound. If that isn't possible (Linux, or DirectInput fails), it falls back to the game's two joystick slots.
/// Polled once per tick on the game thread.
/// </summary>
internal static class StickInput
{
	private const int MaxButtons = 128;

	private const int MaxHats = 4;

	private const int Size = MaxButtons + MaxHats * 4;

	private sealed class Device
	{
		public string Key;

		public string Name;

		public bool[] Now = new bool[Size];

		public bool[] Before = new bool[Size];

		public int Buttons;

		public int Hats;

		public bool Failed;

		/// <summary>Main stick axes, -1 to 1 (Y: -1 pushed forward).</summary>
		public float X;

		public float Y;

		/// <summary>Stick twist, -1 to 1 (positive: twisted right).</summary>
		public float Twist;
#if !LINUX
		public Joystick Stick;
#endif
	}

	private static readonly List<Device> s_devices = new List<Device>();

	private static readonly MyJoystickButtonsEnum[] SlotButtons = BuildSlotButtons();

	private static bool s_direct;

	private static int s_tick;

	private static int s_rescanAt;

	private static string s_problem;

	private static bool s_retry;

#if !LINUX
	private static DirectInput s_directInput;
#endif

	/// <summary>True when Fire Control reads the devices itself; false when it uses the game's two joystick slots.</summary>
	public static bool Direct => s_direct;

	public static string Problem => s_problem;

	public static IEnumerable<string> DeviceNames
	{
		get
		{
			foreach (Device d in s_devices)
			{
				yield return d.Hats > 0 || d.Buttons > 0 ? $"{StickButton.ShortName(d.Name)} ({d.Buttons} buttons, {d.Hats} hat{(d.Hats == 1 ? "" : "s")})" : StickButton.ShortName(d.Name);
			}
		}
	}

	public static void Start()
	{
		s_tick = 0;
		s_rescanAt = 0;
#if !LINUX
		try
		{
			s_directInput = new DirectInput();
			s_direct = true;
			s_problem = null;
		}
		catch (Exception ex)
		{
			s_direct = false;
			s_problem = "Can't read joysticks directly (" + ex.Message + "); using the game's two joysticks, buttons 1-16.";
			MyLog.Default.WriteLineAndConsole("[FireControl] DirectInput unavailable: " + ex.Message);
		}
#else
		s_direct = false;
		s_problem = "On Linux Fire Control uses the game's two joysticks, buttons 1-16 and one hat each.";
#endif
		Rescan();
	}

	public static void Stop()
	{
		Close();
#if !LINUX
		try
		{
			s_directInput?.Dispose();
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole("[FireControl] DirectInput dispose: " + ex.Message);
		}
		s_directInput = null;
#endif
		s_devices.Clear();
	}

	private static void Close()
	{
#if !LINUX
		foreach (Device d in s_devices)
		{
			try
			{
				d.Stick?.Unacquire();
				d.Stick?.Dispose();
			}
			catch (Exception ex)
			{
				MyLog.Default.WriteLineAndConsole("[FireControl] Joystick close: " + ex.Message);
			}
		}
#endif
		s_devices.Clear();
	}

	/// <summary>Finds the attached devices again: at start, every 10 seconds while none is found, and after a device drops out.</summary>
	public static void Rescan()
	{
		Close();
		s_retry = false;
		s_rescanAt = s_tick + 600;
		if (s_direct)
		{
#if !LINUX
			try
			{
				foreach (DeviceInstance instance in s_directInput.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly))
				{
					Joystick stick = new Joystick(s_directInput, instance.InstanceGuid);
					SetAxisRange(stick);
					stick.Acquire();
					s_devices.Add(new Device
					{
						Key = "di:" + instance.InstanceGuid.ToString("N"),
						Name = (instance.InstanceName ?? "Joystick").Replace("\0", "").Trim(),
						Buttons = Math.Min(MaxButtons, stick.Capabilities.ButtonCount),
						Hats = Math.Min(MaxHats, stick.Capabilities.PovCount),
						Stick = stick
					});
				}
			}
			catch (Exception ex)
			{
				MyLog.Default.WriteLineAndConsole("[FireControl] Joystick scan: " + ex.Message);
			}
#endif
			return;
		}
		VRage.ModAPI.IMyInput input = MyAPIGateway.Input;
		List<string> names = input?.EnumerateJoystickNames();
		for (int slot = 0; slot <= 1; slot++)
		{
			string name = slot == 0 ? input?.JoystickInstanceName : SecondSlotName();
			if (!string.IsNullOrEmpty(name) || slot == 0 && names != null && names.Count > 0)
			{
				s_devices.Add(new Device { Key = "slot:" + slot, Name = string.IsNullOrEmpty(name) ? "Joystick " + (slot + 1) : name, Buttons = 16, Hats = 1 });
			}
		}
	}

	private static string SecondSlotName()
	{
		try
		{
			return (MyInput.Static as MyVRageInput)?.JoystickInstanceNameSecondary;
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole("[FireControl] Second joystick name: " + ex.Message);
			return null;
		}
	}

	private const int AxisRange = 1000;

#if !LINUX
	/// <summary>Every axis reads -1000 to 1000, whatever the device reports by default.</summary>
	private static void SetAxisRange(Joystick stick)
	{
		foreach (DeviceObjectInstance axis in stick.GetObjects(DeviceObjectTypeFlags.Axis))
		{
			try
			{
				stick.GetObjectPropertiesById(axis.ObjectId).Range = new InputRange(-AxisRange, AxisRange);
			}
			catch (Exception ex)
			{
				MyLog.Default.WriteLineAndConsole("[FireControl] Axis range: " + ex.Message);
			}
		}
	}
#endif

	/// <summary>
	/// The main X/Y axes of the flight stick: the first device with "stick" in its name that isn't a throttle, else the
	/// first that isn't a throttle. False when there is none.
	/// </summary>
	public static bool LookAxes(out float x, out float y, out float twist)
	{
		Device pick = null;
		foreach (Device d in s_devices)
		{
			string name = d.Name.ToLowerInvariant();
			if (d.Failed || name.Contains("throttle"))
			{
				continue;
			}
			if (name.Contains("stick"))
			{
				pick = d;
				break;
			}
			pick = pick ?? d;
		}
		x = pick?.X ?? 0f;
		y = pick?.Y ?? 0f;
		twist = pick?.Twist ?? 0f;
		return pick != null;
	}

	public static void Update()
	{
		s_tick++;
		bool lost = false;
		foreach (Device d in s_devices)
		{
			bool[] swap = d.Before;
			d.Before = d.Now;
			d.Now = swap;
			Array.Clear(d.Now, 0, Size);
			if (d.Failed)
			{
				continue;
			}
			try
			{
				Read(d);
			}
			catch (Exception ex)
			{
				MyLog.Default.WriteLineAndConsole($"[FireControl] {d.Name} dropped out: {ex.Message}");
				d.Failed = true;
				lost = true;
			}
		}
		if (lost)
		{
			// Look again in two seconds (a replugged stick comes back), not every tick.
			s_rescanAt = Math.Min(s_rescanAt, s_tick + 120);
			s_retry = true;
		}
		if ((s_retry || s_devices.Count == 0) && s_tick >= s_rescanAt)
		{
			Rescan();
		}
	}

	private static void Read(Device d)
	{
#if !LINUX
		if (d.Stick != null)
		{
			d.Stick.Poll();
			JoystickState state = d.Stick.GetCurrentState();
			bool[] buttons = state.Buttons;
			for (int i = 0; i < d.Buttons && i < buttons.Length; i++)
			{
				d.Now[i] = buttons[i];
			}
			d.X = state.X / (float)AxisRange;
			d.Y = state.Y / (float)AxisRange;
			d.Twist = state.RotationZ / (float)AxisRange;
			int[] povs = state.PointOfViewControllers;
			for (int h = 0; h < d.Hats && h < povs.Length; h++)
			{
				SetHat(d.Now, h, povs[h]);
			}
			return;
		}
#endif
		VRage.ModAPI.IMyInput input = MyAPIGateway.Input;
		int slot = d.Key == "slot:1" ? 1 : 0;
		for (int i = 0; i < SlotButtons.Length; i++)
		{
			d.Now[i] = input.IsJoystickButtonPressed(SlotButtons[i], slot);
		}
		d.Now[MaxButtons + 0] = input.IsJoystickButtonPressed(MyJoystickButtonsEnum.JDUp, slot);
		d.Now[MaxButtons + 1] = input.IsJoystickButtonPressed(MyJoystickButtonsEnum.JDRight, slot);
		d.Now[MaxButtons + 2] = input.IsJoystickButtonPressed(MyJoystickButtonsEnum.JDDown, slot);
		d.Now[MaxButtons + 3] = input.IsJoystickButtonPressed(MyJoystickButtonsEnum.JDLeft, slot);
		d.X = input.GetJoystickAxisStateForGameplay(MyJoystickAxesEnum.Xpos, slot) - input.GetJoystickAxisStateForGameplay(MyJoystickAxesEnum.Xneg, slot);
		d.Y = input.GetJoystickAxisStateForGameplay(MyJoystickAxesEnum.Ypos, slot) - input.GetJoystickAxisStateForGameplay(MyJoystickAxesEnum.Yneg, slot);
		d.Twist = input.GetJoystickAxisStateForGameplay(MyJoystickAxesEnum.RotationZpos, slot) - input.GetJoystickAxisStateForGameplay(MyJoystickAxesEnum.RotationZneg, slot);
	}

	/// <summary>A hat reads -1 (or 65535) when centred, else hundredths of a degree clockwise from up. Diagonals count as both directions.</summary>
	private static void SetHat(bool[] now, int hat, int value)
	{
		if (value < 0 || value >= 36000)
		{
			return;
		}
		int i = MaxButtons + hat * 4;
		now[i + 0] = value >= 31500 || value <= 4500;
		now[i + 1] = value >= 4500 && value <= 13500;
		now[i + 2] = value >= 13500 && value <= 22500;
		now[i + 3] = value >= 22500 && value <= 31500;
	}

	private static MyJoystickButtonsEnum[] BuildSlotButtons()
	{
		MyJoystickButtonsEnum[] list = new MyJoystickButtonsEnum[16];
		for (int i = 0; i < 16; i++)
		{
			list[i] = (MyJoystickButtonsEnum)((int)MyJoystickButtonsEnum.J01 + i);
		}
		return list;
	}

	private static int Slot(int index)
	{
		return index >= StickButton.HatBase ? MaxButtons + (index - StickButton.HatBase) : index;
	}

	private static Device Find(string key)
	{
		foreach (Device d in s_devices)
		{
			if (d.Key == key)
			{
				return d;
			}
		}
		return null;
	}

	public static bool IsDown(StickButton b)
	{
		if (!b.IsSet)
		{
			return false;
		}
		Device d = Find(b.Device);
		int i = Slot(b.Index);
		return d != null && i >= 0 && i < Size && d.Now[i];
	}

	public static bool IsNewPress(StickButton b)
	{
		if (!b.IsSet)
		{
			return false;
		}
		Device d = Find(b.Device);
		int i = Slot(b.Index);
		return d != null && i >= 0 && i < Size && d.Now[i] && !d.Before[i];
	}

	/// <summary>The first input pressed this tick on any device, for binding.</summary>
	public static bool AnyNewPress(out StickButton button)
	{
		foreach (Device d in s_devices)
		{
			for (int i = 0; i < Size; i++)
			{
				if (d.Now[i] && !d.Before[i])
				{
					int index = i < MaxButtons ? i : StickButton.HatBase + (i - MaxButtons);
					button = new StickButton { Device = d.Key, DeviceName = d.Name, Index = index };
					return true;
				}
			}
		}
		button = default;
		return false;
	}
}
