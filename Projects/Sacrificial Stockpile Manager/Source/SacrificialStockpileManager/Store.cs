using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sandbox.ModAPI;
using TimShared;
using VRage.Utils;

namespace SacrificialStockpileManager;

/// <summary>
/// Keeps the player's settings and the last-seen grid snapshots in the plugin's local storage, one pair of
/// files per world. Nothing is written to blocks. Settings are private to this player unless the host shares them
/// (see <see cref="SettingsSync"/>).
/// </summary>
internal static class Store
{
	private const string FilePrefix = "SacrificialStockpileManager_";

	private static readonly object s_writeLock = new object();

	private static SettingsFile s_settings = new SettingsFile();

	private static readonly Dictionary<long, BlockRules> s_blockRules = new Dictionary<long, BlockRules>();

	private static readonly Dictionary<long, GridRules> s_gridRules = new Dictionary<long, GridRules>();

	private static readonly Dictionary<long, GridSnapshot> s_grids = new Dictionary<long, GridSnapshot>();

	private static readonly Dictionary<long, GridSnapshot> s_dockedViews = new Dictionary<long, GridSnapshot>();

	private static string s_world;

	private static bool s_gridsDirty;

	/// <summary>Using the host's settings: they go to a file of their own, so this player's stay as they were.</summary>
	private static bool s_following;

	/// <summary>The settings as the other players last knew them.</summary>
	private static Dictionary<string, string> s_sharedValues = new Dictionary<string, string>();

	public static IEnumerable<GridSnapshot> Grids => s_grids.Values;

	public static List<DisplayRule> Displays => s_settings.Displays;

	/// <summary>Assemblers the plugin switched to disassembly mode. Call <see cref="SaveSettings"/> after changing it.</summary>
	public static List<long> Disassemblers => s_settings.Disassemblers;

	/// <summary>How much Stockpile Manager says in chat. The same in every world; call <see cref="SavePreferences"/> after changing it.</summary>
	public static TimShared.Personality.Chattiness Chattiness { get; set; } = TimShared.Personality.Chattiness.Normal;

	/// <summary>The chat name the player chose; blank for the character's own. Saved with <see cref="SavePreferences"/>.</summary>
	public static string DisplayName { get; set; } = "";

	private static string PreferencesFileName => FilePrefix + "Preferences.xml";

	public static void Load()
	{
		PreferencesFile preferences = Read<PreferencesFile>(PreferencesFileName);
		Chattiness = preferences != null && Enum.TryParse(preferences.Personality, true, out TimShared.Personality.Chattiness level) ? level : TimShared.Personality.Chattiness.Normal;
		DisplayName = preferences?.DisplayName ?? "";
		s_world = WorldName();
		s_following = false;
		bool upgraded = ReadSettings();
		s_grids.Clear();
		s_dockedViews.Clear();
		GridsFile grids = Read<GridsFile>(GridsFileName());
		if (grids?.Grids != null)
		{
			foreach (GridSnapshot grid in grids.Grids)
			{
				grid.GridIds ??= new List<long>();
				grid.CoreGridIds ??= new List<long>();
				grid.Blocks ??= new List<BlockSnapshot>();
				s_grids[grid.Key] = grid;
			}
		}
		s_gridsDirty = false;
		if (upgraded && s_settings.Grids.Count > 0)
		{
			SaveSettings();
		}
	}

	/// <summary>
	/// Files are named after the world, so when it's saved under another name (Save As), the settings and grids are
	/// saved under that name too. The old world keeps its own files.
	/// </summary>
	public static void FollowWorldName()
	{
		if (s_world == null || s_following || MyAPIGateway.Session?.Name == null)
		{
			return;
		}
		string world = WorldName();
		if (world == s_world)
		{
			return;
		}
		string old = s_world;
		s_world = world;
		KeepReplacedSettings();
		// Written right away, not in the background: this can be on the way out of the world.
		Write(SettingsFileName(), MyAPIGateway.Utilities.SerializeToXML(s_settings), ++s_saveSequence);
		s_gridsDirty = true;
		MyLog.Default.WriteLineAndConsole($"[SSM] World {old} is now saved as {world}; its settings are kept under that name too");
	}

	/// <summary>Another world had this name before: keeps a copy of its settings before they're written over.</summary>
	private static void KeepReplacedSettings()
	{
		try
		{
			if (PluginStorage.FileExists(SettingsFileName(), typeof(Store)))
			{
				using TextReader reader = PluginStorage.Read(SettingsFileName(), typeof(Store));
				Write($"{FilePrefix}{s_world}_Settings_Replaced.xml", reader.ReadToEnd(), ++s_saveSequence);
			}
		}
		catch (Exception e)
		{
			MyLog.Default.WriteLineAndConsole($"[SSM] Could not keep the earlier settings of {s_world}: {e}");
		}
	}

	/// <summary>Reads the settings file. Returns true when it was in an older format and should be saved again.</summary>
	private static bool ReadSettings()
	{
		s_settings = Read<SettingsFile>(SettingsFileName()) ?? new SettingsFile();
		s_settings.Blocks ??= new List<BlockRules>();
		s_settings.Grids ??= new List<GridRules>();
		s_settings.Displays ??= new List<DisplayRule>();
		s_settings.Disassemblers ??= new List<long>();
		s_settings.Imported ??= new List<ulong>();
		bool upgraded = false;
		if (s_settings.Version < 2)
		{
			// Version 2 made "clean production blocks" (DrainOutputs) on by default. Grids saved before then only
			// had it off because that was the old default, so switch it on for them too.
			foreach (GridRules rules in s_settings.Grids)
			{
				rules.DrainOutputs = true;
			}
			s_settings.Version = 2;
			upgraded = true;
		}
		Index();
		return upgraded;
	}

	/// <summary>Fills in missing lists and rebuilds the lookups from the settings.</summary>
	private static void Index()
	{
		s_blockRules.Clear();
		foreach (BlockRules rules in s_settings.Blocks)
		{
			rules.Accept ??= new List<string>();
			rules.Limits ??= new List<ItemLimit>();
			rules.Bill ??= new List<BillLine>();
			s_blockRules[rules.BlockId] = rules;
		}
		s_gridRules.Clear();
		foreach (GridRules rules in s_settings.Grids)
		{
			rules.Quotas ??= new List<ItemLimit>();
			rules.OrePriority ??= new List<string>();
			rules.TypeLimits ??= new List<TypeLimits>();
			foreach (TypeLimits type in rules.TypeLimits)
			{
				type.Limits ??= new List<ItemLimit>();
			}
			s_gridRules[rules.GridId] = rules;
		}
	}

	public static void Unload()
	{
		if (s_world != null)
		{
			FollowWorldName();
			SaveGrids(background: false);
		}
		s_world = null;
		s_blockRules.Clear();
		s_gridRules.Clear();
		s_grids.Clear();
		s_dockedViews.Clear();
		s_settings = new SettingsFile();
		s_sharedValues = new Dictionary<string, string>();
		s_following = false;
	}

	// ---- Settings shared by the host (see SettingsSync) ----

	/// <summary>The host's switch. Call <see cref="SaveSettings"/> after changing it.</summary>
	public static bool Shared
	{
		get => s_settings.Shared;
		set => s_settings.Shared = value;
	}

	public static List<ulong> Imported => s_settings.Imported;

	public static bool HasGridRules(long gridId) => s_gridRules.ContainsKey(gridId);

	public static List<KeyValuePair<string, string>> SharedValues() => SharedSettings.Flatten(s_settings).ToList();

	/// <summary>Everyone has the settings as they are now.</summary>
	public static void MarkShared() => s_sharedValues = SharedSettings.Flatten(s_settings);

	/// <summary>What changed since the others were last told.</summary>
	public static List<KeyValuePair<string, string>> TakeChanges()
	{
		Dictionary<string, string> now = SharedSettings.Flatten(s_settings);
		List<KeyValuePair<string, string>> changes = SharedSettings.Diff(s_sharedValues, now);
		s_sharedValues = now;
		return changes;
	}

	/// <summary>Applies another player's changes. On the host, saving passes them on to everyone. False if some made no sense.</summary>
	public static bool ApplyShared(List<KeyValuePair<string, string>> changes)
	{
		// Anything of this player's that isn't sent yet goes first, or it would be taken for part of these changes.
		SettingsSync.OnSaved();
		bool valid = true;
		foreach (KeyValuePair<string, string> change in changes)
		{
			valid &= SharedSettings.Apply(s_settings, change.Key, change.Value);
		}
		Index();
		if (s_following)
		{
			MarkShared();
		}
		SaveSettings();
		return valid;
	}

	/// <summary>Host only: adds what a joining player had set and the host hadn't. Returns how many values.</summary>
	public static int Import(List<KeyValuePair<string, string>> theirs, Func<long, long> gridWithSettings, Func<long, bool> exists)
	{
		int added = SharedSettings.Import(s_settings, theirs, gridWithSettings, exists);
		Index();
		SaveSettings();
		return added;
	}

	/// <summary>Starts using the host's settings. This player's own stay in their file, for games that aren't shared.</summary>
	public static void Follow(List<KeyValuePair<string, string>> values)
	{
		List<long> disassemblers = s_settings.Disassemblers;
		s_following = true;
		// Which assemblers this plugin switched is not shared, but has to survive a restart.
		disassemblers = disassemblers.Union(Read<SettingsFile>(SettingsFileName())?.Disassemblers ?? new List<long>()).ToList();
		s_settings = new SettingsFile { Version = 2, Disassemblers = disassemblers };
		foreach (KeyValuePair<string, string> value in values)
		{
			SharedSettings.Apply(s_settings, value.Key, value.Value);
		}
		Index();
		MarkShared();
		SaveSettings();
	}

	/// <summary>Brings everything in line with the host's settings, whatever was different.</summary>
	public static void ReplaceShared(List<KeyValuePair<string, string>> values)
	{
		Dictionary<string, string> theirs = values.ToDictionary(v => v.Key, v => v.Value);
		foreach (KeyValuePair<string, string> change in SharedSettings.Diff(SharedSettings.Flatten(s_settings), theirs))
		{
			SharedSettings.Apply(s_settings, change.Key, change.Value);
		}
		Index();
		MarkShared();
		SaveSettings();
	}

	/// <summary>Back to this player's own settings.</summary>
	public static void Unfollow()
	{
		s_following = false;
		ReadSettings();
	}

	/// <summary>Keeps a copy of the settings from before they were first shared.</summary>
	public static void BackUpSettings()
	{
		string fileName = $"{FilePrefix}{s_world}_Settings_BeforeSharing.xml";
		if (s_world != null && !PluginStorage.FileExists(fileName, typeof(Store)))
		{
			Write(fileName, MyAPIGateway.Utilities.SerializeToXML(s_settings), ++s_saveSequence);
		}
	}

	// ---- Block rules ----

	public static BlockRules BlockRules(long blockId)
	{
		return s_blockRules.TryGetValue(blockId, out BlockRules rules) ? rules : null;
	}

	/// <summary>The block's rules, created when missing. Call <see cref="SaveSettings"/> after changing them.</summary>
	public static BlockRules EditBlockRules(long blockId)
	{
		if (!s_blockRules.TryGetValue(blockId, out BlockRules rules))
		{
			rules = new BlockRules { BlockId = blockId };
			s_blockRules[blockId] = rules;
			s_settings.Blocks.Add(rules);
		}
		return rules;
	}

	// ---- Grid rules ----

	/// <summary>The rules stored against any of the grid's ids (the main grid can change when ships merge or split).</summary>
	public static GridRules GridRules(GridSnapshot grid)
	{
		// Only the grid's own grids: GridIds also lists ships that were docked to it. Snapshots saved before
		// CoreGridIds existed only match their own key until they're refreshed.
		return grid == null ? null : GridRules(grid.Key, grid.CoreGridIds ?? new List<long>());
	}

	public static GridRules GridRules(long key, IEnumerable<long> gridIds)
	{
		if (s_gridRules.TryGetValue(key, out GridRules rules))
		{
			return rules;
		}
		foreach (long id in gridIds)
		{
			if (s_gridRules.TryGetValue(id, out rules))
			{
				return rules;
			}
		}
		return null;
	}

	public static GridRules EditGridRules(GridSnapshot grid)
	{
		GridRules rules = GridRules(grid);
		if (rules == null)
		{
			rules = new GridRules { GridId = grid.Key };
			s_gridRules[grid.Key] = rules;
			s_settings.Grids.Add(rules);
		}
		return rules;
	}

	// ---- Displays ----

	public static DisplayRule Display(long blockId, int surface)
	{
		return s_settings.Displays.FirstOrDefault(d => d.BlockId == blockId && d.Surface == surface);
	}

	public static void SetDisplay(long blockId, int surface, string page, long sourceGrid)
	{
		s_settings.Displays.RemoveAll(d => d.BlockId == blockId && d.Surface == surface);
		if (page != null)
		{
			s_settings.Displays.Add(new DisplayRule { BlockId = blockId, Surface = surface, Page = page, SourceGrid = sourceGrid });
		}
		SaveSettings();
	}

	// ---- Grid snapshots ----

	/// <summary>A grid's snapshot, or the view of a ship docked to one (see <see cref="GridSnapshot.ForDockedShip"/>).</summary>
	public static GridSnapshot Grid(long key)
	{
		if (key == 0)
		{
			return null;
		}
		if (s_grids.TryGetValue(key, out GridSnapshot grid))
		{
			return grid;
		}
		foreach (GridSnapshot parent in s_grids.Values)
		{
			DockedShip ship = parent.DockedShips?.FirstOrDefault(d => d.Key == key);
			if (ship == null)
			{
				continue;
			}
			// Made once per snapshot of the grid it's docked to, so a view keeps its parsed item totals.
			if (!s_dockedViews.TryGetValue(key, out GridSnapshot view) || view.DockedTo != parent)
			{
				view = parent.ForDockedShip(ship);
				s_dockedViews[key] = view;
			}
			return view;
		}
		return null;
	}

	/// <summary>The ships docked to a grid, as views like <see cref="Grid"/> returns.</summary>
	public static List<GridSnapshot> DockedShips(GridSnapshot grid)
	{
		return grid?.DockedShips == null ? new List<GridSnapshot>() : grid.DockedShips.Select(d => Grid(d.Key)).Where(v => v != null && v.DockedTo == grid).ToList();
	}

	/// <summary>Stores a fresh snapshot and drops older ones that covered any of the same grids (docked, merged or renamed ships).</summary>
	public static void PutGrid(GridSnapshot grid)
	{
		HashSet<long> ids = new HashSet<long>(grid.GridIds);
		foreach (GridSnapshot old in s_grids.Values.Where(g => g.Key != grid.Key && g.GridIds.Any(ids.Contains)).ToList())
		{
			s_grids.Remove(old.Key);
		}
		s_grids[grid.Key] = grid;
		s_gridsDirty = true;
	}

	/// <summary>
	/// Removes a grid from the list together with its settings (grid settings, block settings and displays on its
	/// blocks), for grids that were deleted or destroyed. Returns how many block and display settings went with it.
	/// </summary>
	public static int ForgetGrid(long key)
	{
		if (!s_grids.TryGetValue(key, out GridSnapshot grid))
		{
			return 0;
		}
		s_grids.Remove(key);
		if (s_following)
		{
			// The settings are everyone's: tidying this player's list doesn't remove them.
			s_gridsDirty = true;
			SaveGrids(background: true);
			return 0;
		}
		HashSet<long> blockIds = new HashSet<long>(grid.Blocks.Select(b => b.Id));
		int removed = s_settings.Blocks.RemoveAll(r => blockIds.Contains(r.BlockId));
		foreach (long id in blockIds)
		{
			s_blockRules.Remove(id);
		}
		removed += s_settings.Displays.RemoveAll(d => blockIds.Contains(d.BlockId));
		// Other grids' displays that showed this grid go back to showing their own grid.
		foreach (DisplayRule display in s_settings.Displays.Where(d => d.SourceGrid == key || grid.GridIds.Contains(d.SourceGrid)))
		{
			display.SourceGrid = 0;
		}
		HashSet<long> gridIds = new HashSet<long>(grid.GridIds) { key };
		s_settings.Grids.RemoveAll(r => gridIds.Contains(r.GridId));
		foreach (long id in gridIds)
		{
			s_gridRules.Remove(id);
		}
		SaveSettings();
		s_gridsDirty = true;
		SaveGrids(background: true);
		return removed;
	}

	/// <summary>How many block and display settings <see cref="ForgetGrid"/> would remove with a grid.</summary>
	public static int SettingsCount(GridSnapshot grid)
	{
		HashSet<long> blockIds = new HashSet<long>(grid.Blocks.Select(b => b.Id));
		return s_settings.Blocks.Count(r => blockIds.Contains(r.BlockId)) + s_settings.Displays.Count(d => blockIds.Contains(d.BlockId));
	}

	/// <summary>Whether a grid has anything set: block or display settings, or grid quotas.</summary>
	public static bool HasSettings(GridSnapshot grid)
	{
		return SettingsCount(grid) > 0 || (GridRules(grid)?.Quotas.Count ?? 0) > 0;
	}

	// ---- Saving ----

	public static void SaveSettings()
	{
		if (s_world == null)
		{
			return;
		}
		// Drop rules that no longer say anything, so the file doesn't collect empty entries.
		s_settings.Blocks.RemoveAll(r => r.IsEmpty);
		foreach (long id in s_blockRules.Where(e => e.Value.IsEmpty).Select(e => e.Key).ToList())
		{
			s_blockRules.Remove(id);
		}
		try
		{
			// Settings are small and change from the menu, so they are serialised here and written in the background.
			string xml = MyAPIGateway.Utilities.SerializeToXML(s_settings);
			string fileName = SettingsFileName();
			long sequence = ++s_saveSequence;
			MyAPIGateway.Parallel.StartBackground(() => Write(fileName, xml, sequence));
		}
		catch (Exception e)
		{
			MyLog.Default.WriteLineAndConsole($"[SSM] Could not save settings: {e}");
		}
		SettingsSync.OnSaved();
	}

	public static void SavePreferences()
	{
		try
		{
			string xml = MyAPIGateway.Utilities.SerializeToXML(new PreferencesFile { Personality = Chattiness.ToString(), DisplayName = DisplayName ?? "" });
			string fileName = PreferencesFileName;
			long sequence = ++s_saveSequence;
			MyAPIGateway.Parallel.StartBackground(() => Write(fileName, xml, sequence));
		}
		catch (Exception e)
		{
			MyLog.Default.WriteLineAndConsole($"[SSM] Could not save preferences: {e}");
		}
	}

	public static void SaveGridsIfDirty()
	{
		if (s_gridsDirty)
		{
			SaveGrids(background: true);
		}
	}

	private static void SaveGrids(bool background)
	{
		if (s_world == null)
		{
			return;
		}
		s_gridsDirty = false;
		// Snapshots are never changed after they are built, so a copy of the list is safe to serialise off-thread.
		GridsFile file = new GridsFile { Grids = s_grids.Values.ToList() };
		string fileName = GridsFileName();
		long sequence = ++s_saveSequence;
		if (!background)
		{
			Write(fileName, MyAPIGateway.Utilities.SerializeToXML(file), sequence);
			return;
		}
		MyAPIGateway.Parallel.StartBackground(() =>
		{
			try
			{
				Write(fileName, MyAPIGateway.Utilities.SerializeToXML(file), sequence);
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLineAndConsole($"[SSM] Could not save grids: {e}");
			}
		});
	}

	private static long s_saveSequence;

	private static readonly Dictionary<string, long> s_writtenSequence = new Dictionary<string, long>();

	/// <summary>Writes a file unless a newer save of it has already been written (background saves can finish out of order).</summary>
	private static void Write(string fileName, string xml, long sequence)
	{
		lock (s_writeLock)
		{
			if (s_writtenSequence.TryGetValue(fileName, out long written) && written > sequence)
			{
				return;
			}
			s_writtenSequence[fileName] = sequence;
			try
			{
				using TextWriter writer = PluginStorage.Write(fileName, typeof(Store));
				writer.Write(xml);
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLineAndConsole($"[SSM] Could not write {fileName}: {e}");
			}
		}
	}

	private static T Read<T>(string fileName) where T : class
	{
		try
		{
			if (PluginStorage.FileExists(fileName, typeof(Store)))
			{
				return PluginStorage.ReadXml<T>(fileName, typeof(Store));
			}
		}
		catch (Exception e)
		{
			MyLog.Default.WriteLineAndConsole($"[SSM] Could not read {fileName}: {e}");
		}
		return null;
	}

	private static string WorldName()
	{
		string world = MyAPIGateway.Session?.Name ?? "Unknown";
		return new string(world.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());
	}

	private static string SettingsFileName() => $"{FilePrefix}{s_world}_{(s_following ? "Shared" : "Settings")}.xml";

	private static string GridsFileName() => $"{FilePrefix}{s_world}_Grids.xml";
}
