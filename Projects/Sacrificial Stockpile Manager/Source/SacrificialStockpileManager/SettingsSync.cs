using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Utils;

namespace SacrificialStockpileManager;

/// <summary>
/// One set of settings for a whole faction, in a game hosted by a player who has the plugin. The host's settings are the
/// master copy: the others get them when they join, send the host each change they make, and get everyone's changes
/// back in the order the host applied them. Only the host moves items and queues work on the grids it can manage, so
/// two copies of the plugin never work against each other. Off until the host switches it on. A dedicated server
/// doesn't run the plugin, so there everyone keeps their own settings.
/// </summary>
internal static class SettingsSync
{
	private enum Message : byte
	{
		/// <summary>Player to host: is there anything to share?</summary>
		Hello = 1,
		/// <summary>Host to player: every setting. The flag asks for the player's own, once.</summary>
		State,
		/// <summary>Player to host: the player's own settings from before.</summary>
		Import,
		/// <summary>Either way: what changed.</summary>
		Patch,
		/// <summary>Host to player: the grids the host works on.</summary>
		Grids,
		/// <summary>Host to player: not shared (any more).</summary>
		Off,
		/// <summary>Player to host: Sort now, or with the flag Unload docked ships.</summary>
		OneShot,
		/// <summary>Host to player: how an unload of theirs went. First value: grid and notice, the rest log lines; the flag marks a problem.</summary>
		Notice
	}

	private const ushort Channel = 47653;

	private const int TickInterval = 60;

	/// <summary>How long a joining player's plugin waits for the host before it works by its own settings.</summary>
	private const double WaitSeconds = 15.0;

	private const double HelloSeconds = 15.0;

	private const double FirstHelloSeconds = 3.0;

	private static readonly List<KeyValuePair<string, string>> Nothing = new List<KeyValuePair<string, string>>();

	private static readonly HashSet<ulong> s_followers = new HashSet<ulong>();

	private static HashSet<long> s_hostGrids = new HashSet<long>();

	private static string s_sentGrids;

	private static bool s_registered;

	private static double s_started;

	private static double s_nextHello;

	private static bool s_answered;

	/// <summary>This player is in someone else's game and uses the host's settings.</summary>
	public static bool Following { get; private set; }

	/// <summary>This player's settings are the shared ones.</summary>
	public static bool Hosting => s_registered && IsServer && Store.Shared;

	public static bool Active => Following || Hosting;

	public static int Followers => s_followers.Count;

	/// <summary>Who last changed a shared setting, and when; null if nobody else did.</summary>
	public static string LastChange { get; private set; }

	public static bool IsServer => MyAPIGateway.Multiplayer?.IsServer ?? true;

	private static bool Waiting => s_registered && !IsServer && !Following && !s_answered && SsmSession.Now - s_started < WaitSeconds;

	public static void Start()
	{
		Reset();
		s_started = SsmSession.Now;
		MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Channel, OnMessage);
		s_registered = true;
		Store.MarkShared();
	}

	public static void Stop()
	{
		if (s_registered)
		{
			MyAPIGateway.Multiplayer?.UnregisterSecureMessageHandler(Channel, OnMessage);
		}
		Reset();
	}

	private static void Reset()
	{
		s_registered = false;
		Following = false;
		LastChange = null;
		s_answered = false;
		s_nextHello = 0.0;
		s_sentGrids = null;
		s_followers.Clear();
		s_hostGrids = new HashSet<long>();
	}

	public static void Update(SsmSession session, int tick)
	{
		if (!s_registered || tick % TickInterval != 0)
		{
			return;
		}
		if (IsServer)
		{
			if (Hosting && s_followers.Count > 0)
			{
				CheckFollowers();
				SendGrids(session, null);
			}
			return;
		}
		double now = SsmSession.Now;
		if (!Following && now >= s_nextHello)
		{
			// Keeps asking now and then: the host may switch sharing on later, or this player may join the faction.
			s_nextHello = now + (Waiting ? FirstHelloSeconds : HelloSeconds);
			SendToHost(Message.Hello, false, Nothing);
		}
	}

	// ---- What the rest of the plugin asks ----

	/// <summary>True when the host's plugin works on this grid, so this one only shows it. Also while waiting for the host's first answer.</summary>
	public static bool HostRuns(Construct construct)
	{
		if (Waiting)
		{
			return true;
		}
		return Following && construct?.Snapshot != null && construct.Snapshot.GridIds.Any(s_hostGrids.Contains);
	}

	/// <summary>While settings are shared, faction members' blocks count as managed together (if the game lets this player use them).</summary>
	public static bool Shares(long owner)
	{
		return Active && owner != 0 && SameFaction(owner, MyAPIGateway.Session?.Player?.IdentityId ?? 0);
	}

	/// <summary>While settings are shared: a faction member's grid with something on it this player may use. A private one stays off the list.</summary>
	public static bool SharesBlocks(MyCubeGrid grid)
	{
		return Active && grid.SmallOwners.Any(Shares) && grid.GetFatBlocks().Any(b => b is IMyTerminalBlock block && Shares(block.OwnerId) && block.HasLocalPlayerAccess());
	}

	public static void SwitchHosting(bool on)
	{
		if (!IsServer || Store.Shared == on)
		{
			return;
		}
		if (!on)
		{
			foreach (ulong follower in s_followers)
			{
				Send(follower, Message.Off, false, Nothing);
			}
			s_followers.Clear();
		}
		else
		{
			Store.BackUpSettings();
		}
		Store.Shared = on;
		Store.MarkShared();
		Store.SaveSettings();
	}

	/// <summary>Asks the host to run a Sort now or an unload.</summary>
	public static void RequestOneShot(Construct construct, bool unload)
	{
		SendToHost(Message.OneShot, unload, new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(construct.Key.ToString(CultureInfo.InvariantCulture), null) });
	}

	/// <summary>Host: shows a player how an unload went, on their screen and in their log of the grid.</summary>
	public static void Tell(ulong player, Construct construct, string notice, bool problem, IEnumerable<string> log)
	{
		if (Hosting && s_followers.Contains(player))
		{
			List<KeyValuePair<string, string>> values = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(construct.Key.ToString(CultureInfo.InvariantCulture), notice) };
			values.AddRange(log.Select(l => new KeyValuePair<string, string>(l, null)));
			Send(player, Message.Notice, problem, values);
		}
	}

	/// <summary>Called whenever settings were saved: passes on what this player changed.</summary>
	public static void OnSaved()
	{
		if (!Active)
		{
			return;
		}
		List<KeyValuePair<string, string>> changes = Store.TakeChanges();
		if (changes.Count == 0)
		{
			return;
		}
		if (Following)
		{
			SendToHost(Message.Patch, false, changes);
			return;
		}
		// The player who made a change gets it back too: that way everyone ends up with the host's order.
		foreach (ulong follower in s_followers)
		{
			Send(follower, Message.Patch, false, changes);
		}
	}

	// ---- Receiving ----

	private static void OnMessage(ushort channel, byte[] data, ulong sender, bool fromServer)
	{
		try
		{
			if (!s_registered || !SharedSettings.Unpack(data, out byte kind, out bool flag, out List<KeyValuePair<string, string>> values))
			{
				return;
			}
			if (IsServer)
			{
				OnHostMessage((Message)kind, flag, values, sender);
			}
			else if (fromServer)
			{
				OnPlayerMessage((Message)kind, flag, values);
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[SSM] Shared settings: {ex}");
		}
	}

	private static void OnHostMessage(Message kind, bool flag, List<KeyValuePair<string, string>> values, ulong sender)
	{
		if (!Hosting || !Allowed(sender))
		{
			s_followers.Remove(sender);
			Send(sender, Message.Off, false, Nothing);
			return;
		}
		SsmSession session = SsmSession.Instance;
		switch (kind)
		{
		case Message.Hello:
			s_followers.Add(sender);
			SendGrids(session, sender);
			SendState(sender);
			break;
		case Message.Import:
			if (!Store.Imported.Contains(sender))
			{
				Store.Imported.Add(sender);
				int added = Store.Import(values, GridWithSettings, Exists);
				MyLog.Default.WriteLineAndConsole($"[SSM] Shared settings: added {added} value(s) from {NameOf(sender)}");
				if (added > 0)
				{
					Changed(sender, added);
				}
			}
			SendState(sender);
			break;
		case Message.Patch:
			// Followers never remove a whole grid's settings (removing it from their list keeps them), so that is ignored.
			List<KeyValuePair<string, string>> mapped = values
				.Where(v => v.Value != null || v.Key.Count(c => c == '|') > 1)
				.Select(v => new KeyValuePair<string, string>(SharedSettings.MapGrid(v.Key, GridWithSettings), v.Value))
				.ToList();
			bool clean = Store.ApplyShared(mapped) && mapped.Count == values.Count && !mapped.Where((v, i) => v.Key != values[i].Key).Any();
			Changed(sender, mapped.Count);
			if (!clean)
			{
				SendState(sender);
			}
			break;
		case Message.OneShot:
			if (values.Count == 1 && long.TryParse(values[0].Key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long grid))
			{
				Construct construct = session?.Constructs.FirstOrDefault(c => c.Key == grid) ?? session?.Constructs.FirstOrDefault(c => c.Snapshot != null && c.Snapshot.GridIds.Contains(grid));
				if (construct != null)
				{
					construct.AddLog($"{NameOf(sender)} asked for {(flag ? "Unload docked ships" : "Sort now")}");
					session.StartOneShot(construct, flag, sender);
				}
			}
			break;
		}
	}

	private static void OnPlayerMessage(Message kind, bool flag, List<KeyValuePair<string, string>> values)
	{
		s_answered = true;
		switch (kind)
		{
		case Message.Grids:
			s_hostGrids = new HashSet<long>(values.Select(v => long.TryParse(v.Key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long id) ? id : 0L));
			break;
		case Message.State:
			List<KeyValuePair<string, string>> own = null;
			if (!Following)
			{
				own = Store.SharedValues();
				Store.Follow(values);
				Following = true;
				MyLog.Default.WriteLineAndConsole("[SSM] Shared settings: using the host's");
			}
			else
			{
				Store.ReplaceShared(values);
			}
			if (flag && own != null)
			{
				SendToHost(Message.Import, false, own);
			}
			break;
		case Message.Patch:
			if (Following)
			{
				Store.ApplyShared(values);
				LastChange = $"changed {DateTime.Now:HH:mm}";
			}
			break;
		case Message.Notice:
			if (Following && values.Count > 0)
			{
				Notices.Show(values[0].Value ?? "", flag ? 8000 : 3000, flag ? VRage.Game.MyFontEnum.Red : VRage.Game.MyFontEnum.White);
				Construct about = long.TryParse(values[0].Key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long aboutGrid) ? SsmSession.Instance?.Constructs.FirstOrDefault(c => c.Snapshot != null && c.Snapshot.GridIds.Contains(aboutGrid)) : null;
				foreach (KeyValuePair<string, string> line in values.Skip(1))
				{
					about?.AddLog(line.Key);
				}
			}
			break;
		case Message.Off:
			if (Following)
			{
				Following = false;
				s_hostGrids = new HashSet<long>();
				LastChange = null;
				Store.Unfollow();
				MyLog.Default.WriteLineAndConsole("[SSM] Shared settings: the host stopped sharing, back to your own");
			}
			break;
		}
	}

	private static void Changed(ulong sender, int count)
	{
		string name = NameOf(sender);
		LastChange = $"{name} {DateTime.Now:HH:mm}";
		MyLog.Default.WriteLineAndConsole($"[SSM] Shared settings: {name} changed {count} value(s)");
	}

	// ---- Sending ----

	private static void SendState(ulong player)
	{
		Send(player, Message.State, !Store.Imported.Contains(player), Store.SharedValues());
	}

	/// <summary>Tells one player, or everyone if it changed, which grids the host works on.</summary>
	private static void SendGrids(SsmSession session, ulong? player)
	{
		if (session == null)
		{
			return;
		}
		// A grid with nothing on it the host may use is left to its owner's own plugin.
		List<string> ids = session.Constructs
			.Where(c => c.Snapshot != null && c.Blocks.Any(b => !b.NotYours && b.Block.HasInventory))
			.SelectMany(c => c.Snapshot.GridIds).Distinct().OrderBy(id => id)
			.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList();
		List<KeyValuePair<string, string>> values = ids.Select(id => new KeyValuePair<string, string>(id, null)).ToList();
		if (player.HasValue)
		{
			Send(player.Value, Message.Grids, false, values);
			return;
		}
		string signature = string.Join(",", ids);
		if (signature == s_sentGrids)
		{
			return;
		}
		s_sentGrids = signature;
		foreach (ulong follower in s_followers)
		{
			Send(follower, Message.Grids, false, values);
		}
	}

	private static void Send(ulong player, Message kind, bool flag, List<KeyValuePair<string, string>> values)
	{
		MyAPIGateway.Multiplayer.SendMessageTo(Channel, SharedSettings.Pack((byte)kind, flag, values), player, true);
	}

	private static void SendToHost(Message kind, bool flag, List<KeyValuePair<string, string>> values)
	{
		MyAPIGateway.Multiplayer.SendMessageToServer(Channel, SharedSettings.Pack((byte)kind, flag, values), true);
	}

	// ---- Players and grids ----

	/// <summary>Drops players who left the game, and tells the ones who left the faction that they're on their own.</summary>
	private static void CheckFollowers()
	{
		List<IMyPlayer> players = new List<IMyPlayer>();
		MyAPIGateway.Players.GetPlayers(players);
		HashSet<ulong> online = new HashSet<ulong>(players.Select(p => p.SteamUserId));
		s_followers.RemoveWhere(f => !online.Contains(f));
		foreach (ulong follower in s_followers.Where(f => !Allowed(f)).ToList())
		{
			s_followers.Remove(follower);
			Send(follower, Message.Off, false, Nothing);
		}
	}

	private static bool Allowed(ulong player)
	{
		long identity = MyAPIGateway.Players.TryGetIdentityId(player);
		return identity != 0 && SameFaction(identity, MyAPIGateway.Session?.Player?.IdentityId ?? 0);
	}

	private static bool SameFaction(long one, long other)
	{
		if (one == other)
		{
			return true;
		}
		IMyFaction faction = MyAPIGateway.Session?.Factions?.TryGetPlayerFaction(one);
		return faction != null && faction.IsMember(other);
	}

	private static string NameOf(ulong player)
	{
		List<IMyPlayer> players = new List<IMyPlayer>();
		MyAPIGateway.Players.GetPlayers(players, p => p.SteamUserId == player);
		return players.FirstOrDefault()?.DisplayName ?? "another player";
	}

	private static bool Exists(long id)
	{
		IMyEntity entity = MyAPIGateway.Entities.GetEntityById(id);
		return entity != null && !entity.Closed;
	}

	/// <summary>The grid of the same ship or station that already has settings, else the grid itself.</summary>
	private static long GridWithSettings(long id)
	{
		if (Store.HasGridRules(id) || !(MyAPIGateway.Entities.GetEntityById(id) is IMyCubeGrid grid))
		{
			return id;
		}
		List<IMyCubeGrid> group = new List<IMyCubeGrid>();
		MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, group);
		return group.Select(g => g.EntityId).Where(Store.HasGridRules).DefaultIfEmpty(id).First();
	}
}
