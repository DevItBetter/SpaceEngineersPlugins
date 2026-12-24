using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace SacrificialStockpileManager;

internal static class Program
{
	private static int s_failed;

	private static int s_passed;

	private const string Steel = "Component/SteelPlate";

	private const string Motor = "Component/Motor";

	private static void PerWeapon()
	{
		SettingsFile host = Sample(), other = Sample();
		host.Grids[0].Quotas.Add(new ItemLimit { Item = Motor, PerWeaponMin = 10, PerWeaponMax = 20, Min = 60, Max = 120 });
		Check(Send(other, SharedSettings.Diff(SharedSettings.Flatten(other), SharedSettings.Flatten(host))), "a per-weapon quota is accepted");
		ItemLimit got = other.Grids[0].Quotas.First(q => q.Item == Motor);
		Check(got.PerWeaponMin == 10 && got.PerWeaponMax == 20, "a per-weapon quota keeps its amounts per weapon");
		got.Min = 70;
		Check(Same(host, other), "a different weapon count isn't sent as a change");
		Check(SharedSettings.Apply(other, "G|21|quota|" + Motor, "5;-1") && !other.Grids[0].Quotas.First(q => q.Item == Motor).PerWeapon, "a plain quota replaces a per-weapon one");
		GridRules rules = other.Grids[0];
		Check(rules.UnloadOnDock && rules.NeverUnloadOnDock && rules.UnloadOnly.Count == 2 && rules.TakeOnly.Count == 1, "unload settings and filters are kept");
	}

	private static int Main(string[] args)
	{
		RoundTrip("sample", Sample());
		if (args.Length > 0)
		{
			using StreamReader reader = new StreamReader(args[0]);
			SettingsFile file = (SettingsFile)new XmlSerializer(typeof(SettingsFile)).Deserialize(reader);
			RoundTrip("file", file);
			Console.WriteLine($"      {SharedSettings.Flatten(file).Count} values, {SharedSettings.Pack(2, true, SharedSettings.Flatten(file)).Length} bytes sent");
		}
		Removal();
		PerWeapon();
		TwoEditors();
		Importing();
		BadInput();
		Console.WriteLine($"\n{s_passed} passed, {s_failed} failed");
		return s_failed == 0 ? 0 : 1;
	}

	private static void Check(bool ok, string what)
	{
		s_passed += ok ? 1 : 0;
		s_failed += ok ? 0 : 1;
		Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
	}

	private static ItemLimit Limit(string item, double min, double max = -1.0) => new ItemLimit { Item = item, Min = min, Max = max };

	private static SettingsFile Sample()
	{
		SettingsFile s = new SettingsFile { Version = 2 };
		BlockRules block = new BlockRules { BlockId = 11, Role = BlockRole.Stock, Priority = -3 };
		block.Accept.AddRange(new[] { "Ingot", "Ingot/Iron" });
		block.Limits.Add(Limit(Steel, 0.1, 1e6));
		block.Bill.Add(new BillLine { Item = Motor, Amount = 12.5, Keep = true, Source = "3 x Drill; 50% | a=b\nline two" });
		block.Bill.Add(new BillLine { Item = Motor, Amount = 2, Done = true });
		s.Blocks.Add(block);
		GridRules grid = new GridRules { GridId = 21, Automation = true, DrainOutputs = false, FillBottles = true };
		grid.Quotas.Add(Limit(Steel, 500));
		grid.OrePriority.AddRange(new[] { "Ore/Iron", "Ore/Nickel" });
		grid.ShepherdMine.Add("Sorting");
		grid.TypeLimits.Add(new TypeLimits { Kind = BlockKind.Reactor, Limits = { Limit("Ingot/Uranium", 5, 10) } });
		grid.UnloadOnDock = true;
		grid.NeverUnloadOnDock = true;
		grid.UnloadOnly.AddRange(new[] { "Ore", "Ingot/Iron" });
		grid.TakeOnly.Add("Ore/Ice");
		s.Grids.Add(grid);
		s.Displays.Add(new DisplayRule { BlockId = 31, Surface = 2, Page = "Tools & bottles", SourceGrid = 21 });
		return s;
	}

	private static bool Same(SettingsFile a, SettingsFile b) => SharedSettings.Diff(SharedSettings.Flatten(a), SharedSettings.Flatten(b)).Count == 0;

	private static bool Send(SettingsFile to, IEnumerable<KeyValuePair<string, string>> values)
	{
		SharedSettings.Unpack(SharedSettings.Pack(4, false, values.ToList()), out _, out _, out List<KeyValuePair<string, string>> got);
		return got.Aggregate(true, (ok, v) => ok & SharedSettings.Apply(to, v.Key, v.Value));
	}

	private static void RoundTrip(string name, SettingsFile from)
	{
		SettingsFile to = new SettingsFile();
		Check(Send(to, SharedSettings.Flatten(from)), name + ": every value is accepted");
		Check(Same(from, to), name + ": arrives the same");
		Check(Xml(from) == Xml(to), name + ": the saved file is the same too");
	}

	/// <summary>The saved form, without what isn't shared, so a setting added to the model but not here shows up.</summary>
	private static string Xml(SettingsFile s)
	{
		SettingsFile copy = new SettingsFile { Blocks = s.Blocks.Where(b => !b.IsEmpty).ToList(), Grids = s.Grids, Displays = s.Displays };
		foreach (GridRules grid in copy.Grids)
		{
			grid.TypeLimits.RemoveAll(t => t.Limits.Count == 0);
		}
		using StringWriter writer = new StringWriter();
		new XmlSerializer(typeof(SettingsFile)).Serialize(writer, copy);
		return writer.ToString();
	}

	private static void Removal()
	{
		SettingsFile s = Sample();
		foreach (string key in SharedSettings.Flatten(s).Keys)
		{
			SharedSettings.Apply(s, key, null);
		}
		Check(s.Blocks.All(b => b.IsEmpty) && s.Grids.Count == 0 && s.Displays.Count == 0, "removing every value leaves nothing");
		Check(SharedSettings.Apply(s, "G|99|quota|" + Steel, null) && s.Grids.Count == 0, "removing what isn't there makes no rule");
	}

	private static void TwoEditors()
	{
		SettingsFile host = Sample(), a = Sample(), b = Sample();
		Dictionary<string, string> before = SharedSettings.Flatten(host);
		a.Grids[0].Quotas[0].Min = 900;
		b.Grids[0].Quotas.Add(Limit(Motor, 50));
		Send(host, SharedSettings.Diff(before, SharedSettings.Flatten(a)));
		Send(host, SharedSettings.Diff(before, SharedSettings.Flatten(b)));
		Check(host.Grids[0].Quota(Steel).Min == 900 && host.Grids[0].Quota(Motor).Min == 50, "two players changing different quotas both count");

		// Both change the same quota. The host puts them in an order and sends both to both.
		SettingsFile c = Sample(), d = Sample();
		host = Sample();
		c.Grids[0].Quotas[0].Min = 1;
		d.Grids[0].Quotas[0].Min = 2;
		foreach (List<KeyValuePair<string, string>> patch in new[] { SharedSettings.Diff(before, SharedSettings.Flatten(c)), SharedSettings.Diff(before, SharedSettings.Flatten(d)) })
		{
			Send(host, patch);
			Send(c, patch);
			Send(d, patch);
		}
		Check(host.Grids[0].Quotas[0].Min == 2 && Same(host, c) && Same(host, d), "the same quota changed twice ends the same for everyone");
	}

	private static void Importing()
	{
		SettingsFile host = Sample();
		SettingsFile theirs = new SettingsFile();
		// 22 is another grid of the same station as 21; 90 no longer exists.
		GridRules station = new GridRules { GridId = 22, Automation = false, Autocraft = true };
		station.Quotas.Add(Limit(Steel, 7));
		station.Quotas.Add(Limit(Motor, 8));
		theirs.Grids.Add(station);
		theirs.Grids.Add(new GridRules { GridId = 23, Automation = true });
		theirs.Grids.Add(new GridRules { GridId = 90, Automation = true });
		theirs.Blocks.Add(new BlockRules { BlockId = 11, Accept = { "Ore" } });
		theirs.Blocks.Add(new BlockRules { BlockId = 12, Role = BlockRole.Manual });
		theirs.Displays.Add(new DisplayRule { BlockId = 31, Surface = 2, Page = "Log" });
		theirs.Displays.Add(new DisplayRule { BlockId = 31, Surface = 0, Page = "Log" });
		SharedSettings.Import(host, SharedSettings.Flatten(theirs), id => id == 22 ? 21 : id, id => id != 90);
		GridRules mine = host.Grids.Single(g => g.GridId == 21);
		Check(mine.Quota(Steel).Min == 500, "import: the host's quota wins");
		Check(mine.Quota(Motor)?.Min == 8, "import: a quota the host didn't have is added");
		Check(mine.Automation && !mine.Autocraft && !mine.DrainOutputs, "import: the host's switches win");
		Check(host.Grids.All(g => g.GridId != 22), "import: one set of settings per station");
		Check(host.Grids.Any(g => g.GridId == 23 && g.Automation), "import: a grid only they had set is added");
		Check(host.Grids.All(g => g.GridId != 90), "import: a grid that's gone is skipped");
		Check(!host.Blocks.Single(b => b.BlockId == 11).Accept.Contains("Ore"), "import: a block the host set up is left alone");
		Check(host.Blocks.Any(b => b.BlockId == 12 && b.Role == BlockRole.Manual), "import: a block only they set up is added");
		Check(host.Displays.Single(d => d.Surface == 2).Page == "Tools & bottles" && host.Displays.Any(d => d.Surface == 0), "import: the same for screens");
		Dictionary<string, string> once = SharedSettings.Flatten(host);
		Check(SharedSettings.Import(host, SharedSettings.Flatten(theirs), id => id == 22 ? 21 : id, id => id != 90) == 0 && SharedSettings.Diff(once, SharedSettings.Flatten(host)).Count == 0, "import: a second time adds nothing");
	}

	private static void BadInput()
	{
		SettingsFile s = new SettingsFile();
		string[] bad = { "", "B", "B|x|role=Stock", "B|1|role=99", "B|1|role=Boss", "B|1|limit|A=1", "B|1|limit|A=NaN;1", "B|1|bill=x", "B|1|bill=a;1;1;1;", "B|1|nope=1", "G|1|flag|nope=1", "G|1|flag|drain=2", "G|1|type|Nope|A=1;1", "D|1|0=5", "D|1|-1=0;Log", "X|1|a=1" };
		Check(bad.All(b => !SharedSettings.Apply(s, b.Split('=')[0], b.Contains('=') ? b.Split('=')[1] : "")), "nonsense is refused");
		Check(SharedSettings.Flatten(s).Count == 0, "and changes nothing");
		byte[] good = SharedSettings.Pack(1, false, new List<KeyValuePair<string, string>>());
		Check(SharedSettings.Unpack(good, out byte kind, out _, out _) && kind == 1, "an empty message is read");
		Check(!SharedSettings.Unpack(new byte[] { 1, 2, 3 }, out _, out _, out _) && !SharedSettings.Unpack(good.Take(good.Length / 2).ToArray(), out _, out _, out _), "another mod's or a cut-off message is ignored");
	}
}
