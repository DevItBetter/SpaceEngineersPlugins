using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sandbox.ModAPI;
using TimShared;
using VRage.Utils;

namespace DamageReport;

/// <summary>
/// Plans on disk: one file per grid (DamageReport_Plan_&lt;grid id&gt;.xml) and an index (DamageReport_Plans.xml).
/// Not per world, because on Nexus every sector is its own world and the plan has to follow the ship.
/// </summary>
internal static class PlanStore
{
	private const string IndexFile = "DamageReport_Plans.xml";

	private static PlanIndex s_index;

	private static readonly Dictionary<long, Plan> s_loaded = new Dictionary<long, Plan>();

	private static string FileFor(long gridId) => $"DamageReport_Plan_{gridId}.xml";

	public static PlanIndex Index
	{
		get
		{
			if (s_index == null)
			{
				s_index = new PlanIndex();
				try
				{
					if (PluginStorage.FileExists(IndexFile, typeof(PlanStore)))
					{
						s_index = PluginStorage.ReadXml<PlanIndex>(IndexFile, typeof(PlanStore)) ?? new PlanIndex();
						s_index.Entries ??= new List<PlanIndexEntry>();
						s_index.Entries.RemoveAll(e => e == null);
					}
				}
				catch (Exception ex)
				{
					MyLog.Default.WriteLineAndConsole($"[DamageReport] Could not read {IndexFile}: {ex.Message}");
				}
			}
			return s_index;
		}
	}

	public static bool Has(long gridId) => Index.Entries.Any(e => e.GridId == gridId);

	/// <summary>The grid's plan, or null.</summary>
	public static Plan Get(long gridId)
	{
		if (s_loaded.TryGetValue(gridId, out Plan plan))
		{
			return plan;
		}
		if (!Has(gridId))
		{
			return null;
		}
		string file = FileFor(gridId);
		try
		{
			if (PluginStorage.FileExists(file, typeof(PlanStore)))
			{
				plan = PluginStorage.ReadXml<Plan>(file, typeof(PlanStore));
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] Could not read {file}: {ex.Message}");
		}
		if (plan?.Blocks == null || plan.Blocks.Count == 0)
		{
			return null;
		}
		plan.GridId = gridId;
		s_loaded[gridId] = plan;
		return plan;
	}

	/// <summary>Plans for other grid ids with this name and size, newest first: a ship that came back with a new id.</summary>
	public static List<PlanIndexEntry> ByName(string gridName, bool largeGrid, long exceptId)
	{
		return Index.Entries.Where(e => e.GridId != exceptId && e.LargeGrid == largeGrid && string.Equals(e.GridName, gridName, StringComparison.Ordinal)).OrderByDescending(e => e.Captured).ToList();
	}

	public static void Save(Plan plan)
	{
		s_loaded[plan.GridId] = plan;
		Write(FileFor(plan.GridId), MyAPIGateway.Utilities.SerializeToXML(plan));
		Index.Entries.RemoveAll(e => e.GridId == plan.GridId);
		Index.Entries.Add(new PlanIndexEntry { GridId = plan.GridId, GridName = plan.GridName, LargeGrid = plan.LargeGrid, Captured = plan.Captured, Blocks = plan.Blocks.Count });
		SaveIndex();
	}

	/// <summary>Moves a plan to a new grid id (the same ship, back with another id).</summary>
	public static void Rekey(Plan plan, long newGridId, string newName)
	{
		long old = plan.GridId;
		Forget(old);
		plan.GridId = newGridId;
		plan.GridName = newName ?? plan.GridName;
		Save(plan);
	}

	/// <summary>
	/// Drops a plan. Shared storage has no delete, so the file is overwritten with an empty plan (read back as none)
	/// and removed from the index.
	/// </summary>
	public static void Forget(long gridId)
	{
		s_loaded.Remove(gridId);
		Write(FileFor(gridId), MyAPIGateway.Utilities.SerializeToXML(new Plan { GridId = gridId }));
		Index.Entries.RemoveAll(e => e.GridId == gridId);
		SaveIndex();
	}

	/// <summary>Saves a changed warning without touching the index.</summary>
	public static void SaveQuiet(Plan plan)
	{
		Write(FileFor(plan.GridId), MyAPIGateway.Utilities.SerializeToXML(plan));
	}

	public static void Unload()
	{
		s_loaded.Clear();
		s_index = null;
	}

	private static void SaveIndex()
	{
		Write(IndexFile, MyAPIGateway.Utilities.SerializeToXML(Index));
	}

	private static void Write(string file, string text)
	{
		try
		{
			using TextWriter writer = PluginStorage.Write(file, typeof(PlanStore));
			writer.Write(text);
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] Could not save {file}: {ex.Message}");
		}
	}
}
