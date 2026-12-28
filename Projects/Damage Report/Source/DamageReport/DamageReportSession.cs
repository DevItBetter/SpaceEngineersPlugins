using System;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using TimShared;
using VRage.Game.Components;
using VRage.Utils;

namespace DamageReport;

/// <summary>
/// Wires up the /dr chat command, the HUD, the plugin switcher, the Surveyor's chat lines and the split/merge watch.
/// Client only. It reads what the game already has on this PC and sends nothing to the server.
/// </summary>
[MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
public class DamageReportSession : MySessionComponentBase
{
	/// <summary>The character's name (identity and colour); the player can rename what chat shows.</summary>
	public const string ChatSender = "Surveyor";

	private const string ChatCommand = "/dr";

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
			Watch.Start();
			_started = true;
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] BeforeStart failed: {ex}");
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
			Watch.Stop();
			Hud.Unload();
			if (_started)
			{
				Settings.Save();
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] Unload: {ex}");
		}
		PlanStore.Unload();
		_started = false;
	}

	public override void UpdateAfterSimulation()
	{
		if (!_started)
		{
			return;
		}
		try
		{
			Hud.Update();
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] HUD: {ex}");
			Settings.Hud = false;
		}
	}

	public override void Draw()
	{
		if (!_started)
		{
			return;
		}
		try
		{
			Highlight.Draw();
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] Highlight: {ex}");
			Highlight.Clear();
		}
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
		switch (sub)
		{
		case "chat":
			SetChatLevel(words.Length > 2 ? words[2] : null);
			return;
		case "hud":
			if (words.Length > 2 && words[2].Equals("move", StringComparison.OrdinalIgnoreCase))
			{
				Hud.RequestMove();
			}
			else
			{
				Hud.Toggle();
			}
			return;
		case "highlight":
		case "hl":
			Highlight.Toggle();
			return;
		case "name":
			int start = messageText.IndexOf(words[1], StringComparison.OrdinalIgnoreCase) + words[1].Length;
			Chatter.SetDisplayName(messageText.Substring(start));
			return;
		default:
			OpenWindow();
			return;
		}
	}

	private static void SetChatLevel(string word)
	{
		if (word == null || !Enum.TryParse(word, true, out Personality.Chattiness level) || !Enum.IsDefined(typeof(Personality.Chattiness), level))
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, $"Chat personality is {Settings.Chattiness}. Change it with /dr chat off, quiet, normal or chatty.");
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
			MyGuiSandbox.AddScreen(new DamageReportScreen());
			Personality.Say("menu_opened");
		}
		catch (Exception ex)
		{
			MyAPIGateway.Utilities.ShowMessage(Plugin.Name, "Could not open the window: " + ex.Message);
			MyLog.Default.WriteLineAndConsole($"[DamageReport] {ex}");
		}
	}
}
