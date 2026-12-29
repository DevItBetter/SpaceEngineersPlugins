using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRage.Game.Entity;
using VRage.Utils;

namespace DamageReport;

/// <summary>
/// Notes on a grid's plan when the grid splits or merges, so the window can say the alignment may be off. Only grids
/// with a plan are watched; nothing is changed on them.
/// </summary>
internal static class Watch
{
	private static readonly HashSet<MyCubeGrid> s_hooked = new HashSet<MyCubeGrid>();

	public static void Start()
	{
		MyEntities.OnEntityAdd += OnEntityAdd;
		foreach (MyEntity entity in MyEntities.GetEntities())
		{
			OnEntityAdd(entity);
		}
	}

	public static void Stop()
	{
		MyEntities.OnEntityAdd -= OnEntityAdd;
		foreach (MyCubeGrid grid in s_hooked)
		{
			Unhook(grid);
		}
		s_hooked.Clear();
	}

	/// <summary>Starts watching a grid that just got a plan.</summary>
	public static void Add(MyCubeGrid grid)
	{
		if (grid != null && s_hooked.Add(grid))
		{
			grid.OnGridSplit += OnSplit;
			grid.OnGridMerge += OnMerge;
			grid.OnClose += OnClose;
		}
	}

	private static void OnEntityAdd(MyEntity entity)
	{
		try
		{
			if (entity is MyCubeGrid grid && grid.Projector == null && PlanStore.Has(grid.EntityId))
			{
				Add(grid);
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] Watch: {ex.Message}");
		}
	}

	private static void Unhook(MyCubeGrid grid)
	{
		grid.OnGridSplit -= OnSplit;
		grid.OnGridMerge -= OnMerge;
		grid.OnClose -= OnClose;
	}

	private static void OnClose(MyEntity entity)
	{
		if (entity is MyCubeGrid grid && s_hooked.Remove(grid))
		{
			Unhook(grid);
		}
	}

	private static void OnSplit(MyCubeGrid original, MyCubeGrid split)
	{
		Note(original, "The grid split since line-up: blocks on the part that broke off show as missing.");
	}

	private static void OnMerge(MyCubeGrid a, MyCubeGrid b)
	{
		Note(a, "The grid merged with another since line-up: if positions look wrong, line up again.");
		Note(b, "The grid merged with another since line-up: if positions look wrong, line up again.");
	}

	private static void Note(MyCubeGrid grid, string warning)
	{
		try
		{
			Plan plan = grid == null ? null : PlanStore.Get(grid.EntityId);
			if (plan != null && plan.Warning != warning)
			{
				plan.Warning = warning;
				PlanStore.SaveQuiet(plan);
			}
		}
		catch (Exception ex)
		{
			MyLog.Default.WriteLineAndConsole($"[DamageReport] Watch: {ex.Message}");
		}
	}
}
