using System;
using System.Collections.Generic;
using System.IO;
using TimShared;
using VRage.Utils;

namespace Ironclad;

/// <summary>The plugin's settings, kept in its own local storage file (never in Custom Data).</summary>
internal static class Settings
{
	private const string FileName = "Ironclad_Settings.txt";

	public static Personality.Chattiness Chattiness = Personality.Chattiness.Normal;

	public static string DisplayName = "";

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
			if (values.TryGetValue("Personality", out string level) && Enum.TryParse(level, true, out Personality.Chattiness parsed) && Enum.IsDefined(typeof(Personality.Chattiness), parsed))
			{
				Chattiness = parsed;
			}
			if (values.TryGetValue("DisplayName", out string displayName))
			{
				DisplayName = displayName;
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[Ironclad] Could not read settings: {ex.Message}");
		}
	}

	public static void Save()
	{
		try
		{
			using TextWriter writer = PluginStorage.Write(FileName, typeof(Settings));
			writer.WriteLine("Personality=" + Chattiness);
			writer.WriteLine("DisplayName=" + DisplayName);
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[Ironclad] Could not save settings: {ex.Message}");
		}
	}
}
