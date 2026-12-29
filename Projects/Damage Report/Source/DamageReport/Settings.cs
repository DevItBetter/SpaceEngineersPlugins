using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TimShared;
using VRage.Utils;

namespace DamageReport;

/// <summary>The plugin's settings, kept in its own local storage file (never in Custom Data).</summary>
internal static class Settings
{
	private const string FileName = "DamageReport_Settings.txt";

	/// <summary>List repainted blocks (other colour or skin) as changed. Off by default.</summary>
	public static bool CountPaint;

	/// <summary>List, count and highlight changed blocks. On by default.</summary>
	public static bool ShowChanged = true;

	public static Personality.Chattiness Chattiness = Personality.Chattiness.Normal;

	public static string DisplayName = "";

	/// <summary>The HUD overlay on or off, its hotkey and its top-left corner in GUI coordinates (0-1 is the 4:3 middle of the screen; wide screens reach past it).</summary>
	/// <summary>Outline missing, damaged and changed blocks in the world.</summary>
	public static bool Highlight;

	public static bool Hud;

	public static string HudKey = "Ctrl+Alt+D";

	public static float HudX = 0.02f;

	public static float HudY = 0.25f;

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
			CountPaint = values.TryGetValue("CountPaint", out string paint) ? paint == "1" : CountPaint;
			ShowChanged = values.TryGetValue("ShowChanged", out string showChanged) ? showChanged != "0" : ShowChanged;
			if (values.TryGetValue("Personality", out string level) && Enum.TryParse(level, true, out Personality.Chattiness parsed) && Enum.IsDefined(typeof(Personality.Chattiness), parsed))
			{
				Chattiness = parsed;
			}
			if (values.TryGetValue("DisplayName", out string displayName))
			{
				DisplayName = displayName;
			}
			Highlight = values.TryGetValue("Highlight", out string highlight) ? highlight == "1" : Highlight;
			Hud = values.TryGetValue("Hud", out string hud) ? hud == "1" : Hud;
			if (values.TryGetValue("HudKey", out string hudKey) && hudKey.Length > 0)
			{
				HudKey = hudKey;
			}
			HudX = Coordinate(values, "HudX", HudX);
			HudY = Coordinate(values, "HudY", HudY);
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] Could not read settings: {ex.Message}");
		}
	}

	private static float Coordinate(Dictionary<string, string> values, string key, float fallback)
	{
		return values.TryGetValue(key, out string text) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? Math.Max(-0.5f, Math.Min(1.5f, value)) : fallback;
	}

	public static void Save()
	{
		try
		{
			using TextWriter writer = PluginStorage.Write(FileName, typeof(Settings));
			writer.WriteLine("CountPaint=" + (CountPaint ? "1" : "0"));
			writer.WriteLine("ShowChanged=" + (ShowChanged ? "1" : "0"));
			writer.WriteLine("Personality=" + Chattiness);
			writer.WriteLine("DisplayName=" + DisplayName);
			writer.WriteLine("Highlight=" + (Highlight ? "1" : "0"));
			writer.WriteLine("Hud=" + (Hud ? "1" : "0"));
			writer.WriteLine("HudKey=" + HudKey);
			writer.WriteLine("HudX=" + HudX.ToString("0.###", CultureInfo.InvariantCulture));
			writer.WriteLine("HudY=" + HudY.ToString("0.###", CultureInfo.InvariantCulture));
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] Could not save settings: {ex.Message}");
		}
	}
}
