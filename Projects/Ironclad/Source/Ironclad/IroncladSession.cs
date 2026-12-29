using System;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using TimShared;
using VRage.Game.Components;
using VRage.Utils;

namespace Ironclad;

/// <summary>
/// Wires up the /ironclad chat command, the plugin switcher and the Shipwright's chat lines.
/// Client only: it reads and writes local blueprint files on this PC and sends nothing to the server.
/// </summary>
[MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
public class IroncladSession : MySessionComponentBase
{
	/// <summary>The character's name (identity and colour); the player can rename what chat shows.</summary>
	public const string ChatSender = "Shipwright";

	public const string ChatCommand = "/ironclad";

	private bool _started;

	public override void BeforeStart()
	{
		try
		{
			if (MyAPIGateway.Utilities.IsDedicated)
			{
				return;
			}
			Settings.Load();
			MyAPIGateway.Utilities.MessageEntered += OnMessageEntered;
			PluginSwitcher.Register(Plugin.Name, OpenWindow);
			Personality.Level = Settings.Chattiness;
			Personality.DisplayName = Settings.DisplayName;
			Personality.Changed += Chatter.Save;
			Personality.Register(ChatSender);
			_started = true;
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[Ironclad] BeforeStart failed: {ex}");
		}
	}

	protected override void UnloadData()
	{
		try
		{
			MyAPIGateway.Utilities.MessageEntered -= OnMessageEntered;
			PluginSwitcher.Unregister();
			Personality.Unregister();
			Personality.Changed -= Chatter.Save;
			if (_started)
			{
				Settings.Save();
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[Ironclad] Unload: {ex}");
		}
		ArmorMatcher.Unload();
		_started = false;
	}

	private void OnMessageEntered(string messageText, ref bool sendToOthers)
	{
		string[] words = (messageText ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
		if (words.Length == 0 || !words[0].Equals(ChatCommand, StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		sendToOthers = false;
		string sub = words.Length > 1 ? words[1].ToLowerInvariant() : "";
		string rest = words.Length > 1 ? messageText.Substring(messageText.IndexOf(words[1], StringComparison.OrdinalIgnoreCase) + words[1].Length).Trim() : "";
		switch (sub)
		{
		case "chat":
			SetChatLevel(words.Length > 2 ? words[2] : null);
			return;
		case "name":
			Chatter.SetDisplayName(rest);
			return;
		case "check":
			Run(rest, write: false);
			return;
		case "make":
			Run(rest, write: true);
			return;
		default:
			OpenWindow();
			return;
		}
	}

	/// <summary>/ironclad check|make &lt;blueprint&gt;: the same as the window's buttons, reported in chat.</summary>
	private static void Run(string name, bool write)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, $"Give the blueprint's name, for example {ChatCommand} {(write ? "make" : "check")} My Ship.");
			return;
		}
		Blueprint bp = HeavyCopy.Find(name);
		if (bp == null)
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, $"No local blueprint called \"{name}\".");
			return;
		}
		ArmorMatcher matcher = ArmorMatcher.Current;
		Report report = null;
		MyAPIGateway.Parallel.StartBackground(() =>
		{
			report = HeavyCopy.Check(bp, matcher);
			if (write && report.SwappedCount > 0)
			{
				HeavyCopy.Write(report);
			}
		}, () => Tell(report, write));
	}

	internal static void Tell(Report report, bool write)
	{
		if (report == null)
		{
			return;
		}
		MyAPIGateway.Utilities.ShowMessage(Plugin.Name, HeavyCopy.Summary(report));
		if (report.Error != null)
		{
			return;
		}
		if (report.Written != null)
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, $"Written: {System.IO.Path.GetFileName(report.Written)}. The original is unchanged. Heavy armor weighs much more: check thrust in a test world first.");
			Personality.Say("written", "blueprint", report.Source.Name, "mass", HeavyCopy.FormatMass(report.MassDelta));
		}
		else if (report.SwappedCount == 0)
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, "Nothing to swap, so nothing written.");
			Personality.Say("nothing_to_swap", "blueprint", report.Source.Name);
		}
		else if (!write)
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, $"Check only: nothing written. {ChatCommand} make {report.Source.Name} writes the copy.");
			Personality.Say("checked", "blueprint", report.Source.Name, "swapped", report.SwappedCount.ToString(), "left", report.LeftCount.ToString());
		}
	}

	private static void SetChatLevel(string word)
	{
		if (word == null || !Enum.TryParse(word, true, out Personality.Chattiness level) || !Enum.IsDefined(typeof(Personality.Chattiness), level))
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, $"Chat personality is {Settings.Chattiness}. Change it with {ChatCommand} chat off, quiet, normal or chatty.");
			return;
		}
		Chatter.SetLevel(level);
		MyAPIGateway.Utilities.ShowMessage(Plugin.Name, $"Chat personality: {level}. {Chatter.LevelHint(level)}");
	}

	internal static void OpenWindow()
	{
		if (MyAPIGateway.Session?.Player == null)
		{
			return;
		}
		try
		{
			MyGuiSandbox.AddScreen(new IroncladScreen());
			Personality.Say("menu_opened");
		}
		catch (Exception ex)
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, "Could not open the window: " + ex.Message);
			MyLog.Default.WriteLineAndConsole($"[Ironclad] {ex}");
		}
	}
}
