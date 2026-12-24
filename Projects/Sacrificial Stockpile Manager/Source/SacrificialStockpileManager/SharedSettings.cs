using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace SacrificialStockpileManager;

/// <summary>
/// The settings as a flat list of single values ("G|grid|quota|Component/Computer" = "500;-1"), so two players can
/// change different things on one grid without overwriting each other. Only plain data here: no game calls, so it can
/// be tested on its own. <see cref="SettingsSync"/> does the sending.
/// Keys: B|block|role, prio, bill, accept|x, limit|item. G|grid (it has settings), and G|grid|flag|x, ore, shep,
/// unloadonly, takeonly, quota|item, type|kind|item. D|block|surface.
/// </summary>
internal static class SharedSettings
{
	private const int MaxMessageBytes = 16 * 1024 * 1024;

	/// <summary>Marks a quota set per weapon. Its minimum and maximum aren't sent: every game works them out from the weapon count.</summary>
	private const string PerWeapon = "w";

	private const int Magic = 0x314D5353;

	private static readonly string[] Flags = { "automation", "autocraft", "drain", "kits", "disassemble", "bottles", "shared", "dockunload", "nodockunload" };

	// ---- Settings to values ----

	public static Dictionary<string, string> Flatten(SettingsFile settings)
	{
		Dictionary<string, string> values = new Dictionary<string, string>();
		foreach (BlockRules block in settings.Blocks)
		{
			string prefix = "B|" + Id(block.BlockId) + "|";
			if (block.Role != BlockRole.Auto)
			{
				values[prefix + "role"] = block.Role.ToString();
			}
			if (block.Priority != 0)
			{
				values[prefix + "prio"] = block.Priority.ToString(CultureInfo.InvariantCulture);
			}
			foreach (string accept in block.Accept)
			{
				values[prefix + "accept|" + accept] = "";
			}
			foreach (ItemLimit limit in block.Limits)
			{
				values[prefix + "limit|" + limit.Item] = Limit(limit);
			}
			if (block.Bill != null && block.Bill.Count > 0)
			{
				values[prefix + "bill"] = string.Join("\n", block.Bill.Select(Bill));
			}
		}
		foreach (GridRules grid in settings.Grids)
		{
			string key = "G|" + Id(grid.GridId);
			values[key] = "";
			foreach (string flag in Flags)
			{
				values[key + "|flag|" + flag] = Flag(grid, flag) ? "1" : "0";
			}
			if (grid.OrePriority.Count > 0)
			{
				values[key + "|ore"] = string.Join("\n", grid.OrePriority);
			}
			if (grid.ShepherdMine != null && grid.ShepherdMine.Count > 0)
			{
				values[key + "|shep"] = string.Join("\n", grid.ShepherdMine);
			}
			if (grid.UnloadOnly.Count > 0)
			{
				values[key + "|unloadonly"] = string.Join("\n", grid.UnloadOnly);
			}
			if (grid.TakeOnly.Count > 0)
			{
				values[key + "|takeonly"] = string.Join("\n", grid.TakeOnly);
			}
			foreach (ItemLimit quota in grid.Quotas)
			{
				values[key + "|quota|" + quota.Item] = quota.PerWeapon ? PerWeapon + Number(quota.PerWeaponMin) + ";" + Number(quota.PerWeaponMax) : Limit(quota);
			}
			foreach (TypeLimits type in grid.TypeLimits)
			{
				foreach (ItemLimit limit in type.Limits)
				{
					values[key + "|type|" + type.Kind + "|" + limit.Item] = Limit(limit);
				}
			}
		}
		foreach (DisplayRule display in settings.Displays)
		{
			values["D|" + Id(display.BlockId) + "|" + display.Surface.ToString(CultureInfo.InvariantCulture)] = Id(display.SourceGrid) + ";" + display.Page;
		}
		return values;
	}

	/// <summary>What changed from one to the other. A null value means the setting was removed.</summary>
	public static List<KeyValuePair<string, string>> Diff(Dictionary<string, string> before, Dictionary<string, string> after)
	{
		List<KeyValuePair<string, string>> changes = new List<KeyValuePair<string, string>>();
		foreach (string key in before.Keys.Where(k => !after.ContainsKey(k)))
		{
			changes.Add(new KeyValuePair<string, string>(key, null));
		}
		foreach (KeyValuePair<string, string> entry in after)
		{
			if (!before.TryGetValue(entry.Key, out string old) || old != entry.Value)
			{
				changes.Add(entry);
			}
		}
		return changes;
	}

	// ---- Values to settings ----

	/// <summary>
	/// Sets one value, or removes it when null. Changes the existing rule objects rather than replacing them. Returns
	/// false for a key or value that makes no sense (nothing is changed then): it may come from another player.
	/// </summary>
	public static bool Apply(SettingsFile settings, string key, string value)
	{
		string[] parts = (key ?? "").Split(new[] { '|' }, 5);
		if (parts.Length < 2 || !TryId(parts[1], out long id) || id == 0)
		{
			return false;
		}
		switch (parts[0])
		{
		case "B":
			return ApplyBlock(settings, id, parts, value);
		case "G":
			return ApplyGrid(settings, id, parts, value);
		case "D":
			return ApplyDisplay(settings, id, parts, value);
		default:
			return false;
		}
	}

	private static bool ApplyBlock(SettingsFile settings, long id, string[] parts, string value)
	{
		if (parts.Length < 3)
		{
			return false;
		}
		// Everything is read before anything is created, so a bad value leaves no empty rule behind.
		BlockRules rules = settings.Blocks.FirstOrDefault(r => r.BlockId == id);
		BlockRules Edit()
		{
			if (rules == null)
			{
				rules = new BlockRules { BlockId = id };
				settings.Blocks.Add(rules);
			}
			return rules;
		}
		if (value == null && rules == null)
		{
			return true;
		}
		switch (parts[2])
		{
		case "role" when parts.Length == 3:
			BlockRole role = BlockRole.Auto;
			if (value != null && !TryEnum(value, out role))
			{
				return false;
			}
			Edit().Role = role;
			return true;
		case "prio" when parts.Length == 3:
			int priority = 0;
			if (value != null && !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out priority))
			{
				return false;
			}
			Edit().Priority = priority;
			return true;
		case "accept" when parts.Length == 4 && parts[3].Length > 0:
			if (value == null)
			{
				rules.Accept.Remove(parts[3]);
			}
			else if (!Edit().Accept.Contains(parts[3]))
			{
				rules.Accept.Add(parts[3]);
			}
			return true;
		case "limit" when parts.Length == 4:
			return ApplyLimit(value == null ? rules.Limits : null, () => Edit().Limits, parts[3], value);
		case "bill" when parts.Length == 3:
			List<BillLine> bill = new List<BillLine>();
			foreach (string line in Lines(value))
			{
				if (!TryBill(line, out BillLine parsed))
				{
					return false;
				}
				bill.Add(parsed);
			}
			Edit().Bill.Clear();
			rules.Bill.AddRange(bill);
			return true;
		default:
			return false;
		}
	}

	private static bool ApplyGrid(SettingsFile settings, long id, string[] parts, string value)
	{
		GridRules rules = settings.Grids.FirstOrDefault(r => r.GridId == id);
		GridRules Edit()
		{
			if (rules == null)
			{
				rules = new GridRules { GridId = id };
				settings.Grids.Add(rules);
			}
			return rules;
		}
		if (parts.Length == 2)
		{
			if (value == null)
			{
				settings.Grids.RemoveAll(r => r.GridId == id);
			}
			else
			{
				Edit();
			}
			return true;
		}
		if (value == null && rules == null)
		{
			return true;
		}
		switch (parts[2])
		{
		case "flag" when parts.Length == 4 && Flags.Contains(parts[3]):
			if (value != null && value != "0" && value != "1")
			{
				return false;
			}
			SetFlag(Edit(), parts[3], value == null ? Flag(new GridRules(), parts[3]) : value == "1");
			return true;
		case "ore" when parts.Length == 3:
			Edit().OrePriority.Clear();
			rules.OrePriority.AddRange(Lines(value).Distinct());
			return true;
		case "shep" when parts.Length == 3:
			Edit().ShepherdMine ??= new List<string>();
			rules.ShepherdMine.Clear();
			rules.ShepherdMine.AddRange(Lines(value).Distinct());
			return true;
		case "unloadonly" when parts.Length == 3:
			Edit().UnloadOnly.Clear();
			rules.UnloadOnly.AddRange(Lines(value).Distinct());
			return true;
		case "takeonly" when parts.Length == 3:
			Edit().TakeOnly.Clear();
			rules.TakeOnly.AddRange(Lines(value).Distinct());
			return true;
		case "quota" when parts.Length == 4:
			return ApplyLimit(value == null ? rules.Quotas : null, () => Edit().Quotas, parts[3], value);
		case "type" when parts.Length == 5:
			if (!TryEnum(parts[3], out BlockKind kind))
			{
				return false;
			}
			TypeLimits type = rules?.Type(kind);
			if (value == null)
			{
				if (type != null)
				{
					type.Limits.RemoveAll(l => l.Item == parts[4]);
					if (type.Limits.Count == 0)
					{
						rules.TypeLimits.Remove(type);
					}
				}
				return true;
			}
			return ApplyLimit(null, () =>
			{
				if (type == null)
				{
					type = new TypeLimits { Kind = kind };
					Edit().TypeLimits.Add(type);
				}
				return type.Limits;
			}, parts[4], value);
		default:
			return false;
		}
	}

	private static bool ApplyDisplay(SettingsFile settings, long id, string[] parts, string value)
	{
		if (parts.Length != 3 || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int surface))
		{
			return false;
		}
		if (value == null)
		{
			settings.Displays.RemoveAll(d => d.BlockId == id && d.Surface == surface);
			return true;
		}
		int split = value.IndexOf(';');
		if (split < 0 || split == value.Length - 1 || !TryId(value.Substring(0, split), out long source))
		{
			return false;
		}
		DisplayRule display = settings.Displays.FirstOrDefault(d => d.BlockId == id && d.Surface == surface);
		if (display == null)
		{
			display = new DisplayRule { BlockId = id, Surface = surface };
			settings.Displays.Add(display);
		}
		display.Page = value.Substring(split + 1);
		display.SourceGrid = source;
		return true;
	}

	private static bool ApplyLimit(List<ItemLimit> removeFrom, Func<List<ItemLimit>> limits, string item, string value)
	{
		if (string.IsNullOrEmpty(item))
		{
			return false;
		}
		if (value == null)
		{
			removeFrom?.RemoveAll(l => l.Item == item);
			return true;
		}
		bool perWeapon = value.StartsWith(PerWeapon, StringComparison.Ordinal);
		string[] numbers = (perWeapon ? value.Substring(PerWeapon.Length) : value).Split(';');
		if (numbers.Length != 2 || !TryNumber(numbers[0], out double min) || !TryNumber(numbers[1], out double max))
		{
			return false;
		}
		List<ItemLimit> list = limits();
		ItemLimit limit = list.FirstOrDefault(l => l.Item == item);
		if (limit == null)
		{
			limit = new ItemLimit { Item = item };
			list.Add(limit);
		}
		limit.PerWeaponMin = perWeapon ? min : -1.0;
		limit.PerWeaponMax = perWeapon ? max : -1.0;
		if (!perWeapon)
		{
			limit.Min = min;
			limit.Max = max;
		}
		return true;
	}

	// ---- A player's own settings, the first time they join ----

	/// <summary>
	/// Adds what another player had set and the host hadn't. The host's always win: a block or screen the host set up
	/// is left as it is, and on a grid the host has settings for, only missing quotas, type limits and an unset ore
	/// priority are added. Blocks and grids that are gone from the world are skipped. Returns how many values were added.
	/// </summary>
	public static int Import(SettingsFile host, IEnumerable<KeyValuePair<string, string>> theirs, Func<long, long> gridWithSettings, Func<long, bool> exists)
	{
		Dictionary<string, string> mine = Flatten(host);
		HashSet<string> blocks = new HashSet<string>(host.Blocks.Where(b => !b.IsEmpty).Select(b => Id(b.BlockId)));
		HashSet<string> grids = new HashSet<string>(host.Grids.Select(g => Id(g.GridId)));
		int added = 0;
		foreach (KeyValuePair<string, string> entry in theirs)
		{
			string[] parts = entry.Key.Split(new[] { '|' }, 4);
			if (entry.Value == null || parts.Length < 2 || !TryId(parts[1], out long id) || !exists(id))
			{
				continue;
			}
			string key = entry.Key;
			if (parts[0] == "B" && blocks.Contains(parts[1]))
			{
				continue;
			}
			if (parts[0] == "G")
			{
				key = MapGrid(key, gridWithSettings);
				string field = parts.Length > 2 ? parts[2] : "";
				if (grids.Contains(key.Split('|')[1]) && (field == "" || field == "flag" || field == "shep" || field == "unloadonly" || field == "takeonly"))
				{
					continue;
				}
			}
			if (!mine.ContainsKey(key) && Apply(host, key, entry.Value))
			{
				added++;
			}
		}
		return added;
	}

	/// <summary>
	/// A grid's settings can be kept under any grid of the same ship or station, and two players may have picked
	/// different ones. Points a key at the one the host already uses.
	/// </summary>
	public static string MapGrid(string key, Func<long, long> gridWithSettings)
	{
		string[] parts = key.Split(new[] { '|' }, 3);
		if (parts[0] != "G" || parts.Length < 2 || !TryId(parts[1], out long id))
		{
			return key;
		}
		parts[1] = Id(gridWithSettings(id));
		return string.Join("|", parts);
	}

	// ---- Messages ----

	public static byte[] Pack(byte kind, bool flag, ICollection<KeyValuePair<string, string>> values)
	{
		using MemoryStream stream = new MemoryStream();
		using (GZipStream zip = new GZipStream(stream, CompressionMode.Compress, true))
		using (BinaryWriter writer = new BinaryWriter(zip, Encoding.UTF8))
		{
			writer.Write(Magic);
			writer.Write(kind);
			writer.Write(flag);
			writer.Write(values.Count);
			foreach (KeyValuePair<string, string> entry in values)
			{
				writer.Write(entry.Key);
				writer.Write(entry.Value != null);
				if (entry.Value != null)
				{
					writer.Write(entry.Value);
				}
			}
		}
		return stream.ToArray();
	}

	/// <summary>Reads a message; false when it isn't one of ours (another mod may use the same channel) or is damaged.</summary>
	public static bool Unpack(byte[] message, out byte kind, out bool flag, out List<KeyValuePair<string, string>> values)
	{
		kind = 0;
		flag = false;
		values = new List<KeyValuePair<string, string>>();
		try
		{
			using MemoryStream plain = new MemoryStream();
			using (GZipStream zip = new GZipStream(new MemoryStream(message), CompressionMode.Decompress))
			{
				byte[] buffer = new byte[16384];
				int read;
				while ((read = zip.Read(buffer, 0, buffer.Length)) > 0)
				{
					if (plain.Length + read > MaxMessageBytes)
					{
						return false;
					}
					plain.Write(buffer, 0, read);
				}
			}
			plain.Position = 0;
			using BinaryReader reader = new BinaryReader(plain, Encoding.UTF8);
			if (reader.ReadInt32() != Magic)
			{
				return false;
			}
			kind = reader.ReadByte();
			flag = reader.ReadBoolean();
			int count = reader.ReadInt32();
			for (int i = 0; i < count; i++)
			{
				string key = reader.ReadString();
				values.Add(new KeyValuePair<string, string>(key, reader.ReadBoolean() ? reader.ReadString() : null));
			}
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	}

	// ---- Single values ----

	private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

	private static bool TryId(string text, out long id) => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out id);

	private static string Number(double number) => number.ToString("R", CultureInfo.InvariantCulture);

	private static bool TryNumber(string text, out double number)
	{
		return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && !double.IsNaN(number) && !double.IsInfinity(number);
	}

	private static string Limit(ItemLimit limit) => Number(limit.Min) + ";" + Number(limit.Max);

	private static bool TryEnum<T>(string text, out T value) where T : struct
	{
		return Enum.TryParse(text, out value) && Enum.IsDefined(typeof(T), value);
	}

	private static IEnumerable<string> Lines(string value)
	{
		return (value ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
	}

	private static string Bill(BillLine line)
	{
		return string.Join(";", Uri.EscapeDataString(line.Item ?? ""), Number(line.Amount), line.Keep ? "1" : "0", line.Done ? "1" : "0", line.Source == null ? "-" : "+" + Uri.EscapeDataString(line.Source));
	}

	private static bool TryBill(string text, out BillLine line)
	{
		line = null;
		string[] parts = text.Split(';');
		if (parts.Length != 5 || parts[0].Length == 0 || parts[4].Length == 0 || !TryNumber(parts[1], out double amount))
		{
			return false;
		}
		line = new BillLine
		{
			Item = Uri.UnescapeDataString(parts[0]),
			Amount = amount,
			Keep = parts[2] == "1",
			Done = parts[3] == "1",
			Source = parts[4][0] == '-' ? null : Uri.UnescapeDataString(parts[4].Substring(1))
		};
		return true;
	}

	private static bool Flag(GridRules rules, string flag)
	{
		switch (flag)
		{
		case "automation":
			return rules.Automation;
		case "autocraft":
			return rules.Autocraft;
		case "drain":
			return rules.DrainOutputs;
		case "kits":
			return rules.UseSurvivalKits;
		case "disassemble":
			return rules.Disassemble;
		case "bottles":
			return rules.FillBottles;
		case "dockunload":
			return rules.UnloadOnDock;
		case "nodockunload":
			return rules.NeverUnloadOnDock;
		default:
			return rules.IncludeShared;
		}
	}

	private static void SetFlag(GridRules rules, string flag, bool on)
	{
		switch (flag)
		{
		case "automation":
			rules.Automation = on;
			break;
		case "autocraft":
			rules.Autocraft = on;
			break;
		case "drain":
			rules.DrainOutputs = on;
			break;
		case "kits":
			rules.UseSurvivalKits = on;
			break;
		case "disassemble":
			rules.Disassemble = on;
			break;
		case "bottles":
			rules.FillBottles = on;
			break;
		case "dockunload":
			rules.UnloadOnDock = on;
			break;
		case "nodockunload":
			rules.NeverUnloadOnDock = on;
			break;
		default:
			rules.IncludeShared = on;
			break;
		}
	}
}
