using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.Entities.Cube;
using VRage.Game;
using VRageMath;

namespace DamageReport;

/// <summary>
/// Turns a projector's live projection into a plan. Each projected block is mapped into the real grid's block
/// coordinates through world space, the same way MyProjectorBase.CanBuild finds the cell it would weld into, so
/// the projector's offset and rotation maths never has to be repeated here.
/// </summary>
internal static class Lineup
{
	/// <summary>Share of matched blocks among the blocks the projection overlaps; below this the line-up is refused.</summary>
	public const double MinFit = 0.6;

	/// <summary>Projectors on the grid that are showing a projection right now.</summary>
	public static List<MyProjectorBase> Projectors(MyCubeGrid grid)
	{
		if (grid == null)
		{
			return new List<MyProjectorBase>();
		}
		return grid.GetFatBlocks().OfType<MyProjectorBase>().Where(p => !p.Closed && p.ProjectedGrid != null).OrderBy(p => p.DisplayNameText ?? "").ToList();
	}

	/// <summary>Builds and checks the plan. Returns null with a reason when the projection can't be used.</summary>
	public static Plan Capture(MyCubeGrid grid, MyProjectorBase projector, out string message)
	{
		message = null;
		MyCubeGrid projected = projector?.ProjectedGrid;
		if (projected == null || projector.Closed || projector.CubeGrid != grid)
		{
			message = "That projector isn't showing a projection on this grid any more.";
			return null;
		}
		if (Math.Abs(projected.GridSize - grid.GridSize) > 0.01f)
		{
			message = "The projection's block size doesn't match the grid (large vs small, or a scaled projection).";
			return null;
		}
		MatrixD toGrid = MatrixD.Transpose(grid.WorldMatrix);
		MatrixD projectedMatrix = projected.WorldMatrix;
		Plan plan = new Plan
		{
			GridId = grid.EntityId,
			GridName = grid.DisplayName ?? "",
			LargeGrid = grid.GridSizeEnum == MyCubeSize.Large,
			Captured = DateTime.Now,
			Projector = projector.DisplayNameText ?? "",
			Offset = projector.ProjectionOffset.ToString(),
			Rotation = projector.ProjectionRotation.ToString(),
			SubgridsIgnored = Math.Max(0, (projector.Clipboard?.PreviewGrids?.Count ?? 1) - 1)
		};
		HashSet<Vector3I> cells = new HashSet<Vector3I>();
		int matched = 0;
		int conflicts = 0;
		foreach (MySlimBlock block in projected.GetBlocks())
		{
			if (block?.BlockDefinition == null)
			{
				continue;
			}
			Vector3I cell = grid.WorldToGridInteger(projected.GridIntegerToWorld(block.Position));
			if (!cells.Add(cell))
			{
				continue;
			}
			PlanBlock entry = new PlanBlock
			{
				Cell = cell,
				Forward = Map(block.Orientation.Forward, projectedMatrix, toGrid),
				Up = Map(block.Orientation.Up, projectedMatrix, toGrid),
				Color = block.ColorMaskHSV,
				Skin = block.SkinSubtypeId.String ?? ""
			};
			entry.Id = block.BlockDefinition.Id;
			plan.Blocks.Add(entry);
			MySlimBlock real = grid.GetCubeBlock(cell);
			if (real != null)
			{
				if (real.Position == cell && real.BlockDefinition?.Id == block.BlockDefinition.Id)
				{
					matched++;
				}
				else
				{
					conflicts++;
				}
			}
		}
		if (plan.Blocks.Count == 0)
		{
			message = "The projection has no blocks.";
			return null;
		}
		if (LooksOff(matched, conflicts, grid.BlocksCount))
		{
			message = $"The projection isn't lined up with the grid: {matched} of the grid's {grid.BlocksCount} blocks match it and {conflicts} sit where it expects other blocks. Line it up in the projector (offset and rotation) until it sits on the real blocks, then try again.";
			return null;
		}
		string subgrids = plan.SubgridsIgnored > 0 ? $" {plan.SubgridsIgnored} subgrid(s) in the blueprint are left out for now." : "";
		string few = matched < 10 ? " Only a few blocks were there to check the alignment against, so make sure the projection sits where it should." : "";
		message = $"Lined up: {plan.Blocks.Count} blocks saved, {matched} already in place.{subgrids}{few}";
		return plan;
	}

	/// <summary>
	/// Stricter than the survey's check, because a line-up should sit exactly: few blocks where the projection expects
	/// others, and most of the grid's blocks matched. An off-by-one projection over armor would otherwise pass (armor
	/// lands on armor) while everything else lands in gaps.
	/// </summary>
	internal static bool LooksOff(int matched, int conflicts, int realBlocks)
	{
		if (conflicts > Math.Max(2, 0.05 * (matched + conflicts)))
		{
			return true;
		}
		if (realBlocks >= 10 && matched < MinCoverage * realBlocks)
		{
			return true;
		}
		return Survey.LooksLost(matched, conflicts, realBlocks);
	}

	/// <summary>Share of the grid's blocks the projection must match at line-up (extra blocks the player added count against it).</summary>
	public const double MinCoverage = 0.75;

	/// <summary>A direction of the projected grid, as a direction of the real grid.</summary>
	private static Base6Directions.Direction Map(Base6Directions.Direction direction, MatrixD from, MatrixD toGrid)
	{
		Vector3D world = from.GetDirectionVector(direction);
		Vector3D local = Vector3D.TransformNormal(world, toGrid);
		return Base6Directions.GetClosestDirection((Vector3)local);
	}
}
