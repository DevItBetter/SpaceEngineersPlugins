using System;
using System.Reflection;
using HarmonyLib;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Input;
using VRage.Utils;

namespace FireControl;

/// <summary>
/// "Stick as mouse": the flight stick's main axes are added to the mouse movement the game reads for looking
/// around (MyVRageInput.GetMouseXForGamePlayF / GetMouseYForGamePlayF, which the game's look rotation is built from).
/// On foot it turns your view; seated (if allowed) it does what the mouse does there: turns the ship, or the view
/// with free look. Never while a window or chat is open. Nothing beyond what moving the mouse would do.
/// </summary>
internal static class StickLook
{
	private const string HarmonyId = "FireControl.StickLook";

	private const float DeadZone = 0.12f;

	private static Harmony s_harmony;

	private static float s_x;

	private static float s_y;

	public static void Apply()
	{
		try
		{
			s_harmony = new Harmony(HarmonyId);
			MethodInfo x = AccessTools.Method(typeof(MyVRageInput), nameof(MyVRageInput.GetMouseXForGamePlayF));
			MethodInfo y = AccessTools.Method(typeof(MyVRageInput), nameof(MyVRageInput.GetMouseYForGamePlayF));
			if (x == null || y == null)
			{
				MyLog.Default.WriteLineAndConsole("[FireControl] Stick look: the game's mouse methods weren't found; stick look is off.");
				return;
			}
			s_harmony.Patch(x, postfix: new HarmonyMethod(typeof(StickLook), nameof(AddX)));
			s_harmony.Patch(y, postfix: new HarmonyMethod(typeof(StickLook), nameof(AddY)));
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole("[FireControl] Stick look patch failed: " + ex);
		}
	}

	public static void Remove()
	{
		try
		{
			s_harmony?.UnpatchAll(HarmonyId);
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole("[FireControl] Stick look unpatch: " + ex.Message);
		}
		s_harmony = null;
		Stop();
	}

	public static void Stop()
	{
		s_x = 0f;
		s_y = 0f;
	}

	/// <summary>Called every tick from the session: works out how far the stick turns the view this tick.</summary>
	public static void Update()
	{
		object controlled = MyAPIGateway.Session?.ControlledObject;
		bool place = controlled is IMyCharacter || Settings.LookSeated && controlled is Sandbox.ModAPI.IMyShipController;
		if (!Settings.StickLook || !place
			|| MyAPIGateway.Gui.IsCursorVisible || MyAPIGateway.Gui.ChatEntryVisible
			|| !StickInput.LookAxes(out float x, out float y))
		{
			Stop();
			return;
		}
		s_x = Curve(x) * Settings.LookSpeed;
		// Mouse down looks down. By default pushing the stick forward looks down too, as when flying.
		s_y = -Curve(y) * Settings.LookSpeed * (Settings.LookInvert ? -1f : 1f);
	}

	/// <summary>Dead zone in the middle, then a gentle curve so small moves aim finely.</summary>
	private static float Curve(float v)
	{
		float a = Math.Abs(v);
		if (a <= DeadZone)
		{
			return 0f;
		}
		float t = Math.Min(1f, (a - DeadZone) / (1f - DeadZone));
		return Math.Sign(v) * t * t;
	}

	private static void AddX(ref float __result)
	{
		__result += s_x;
	}

	private static void AddY(ref float __result)
	{
		__result += s_y;
	}
}
