using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Utils;
using VRageMath;
using VRageRender;

namespace DamageReport;

/// <summary>
/// Outlines the blocks of the last report in the world: missing in red, damaged in yellow, changed in blue. Drawn on
/// top of everything (like Reach) so blocks inside the ship show through walls. Each frame a row is checked against
/// the grid again, so a block disappears from the highlight as soon as it is built or welded to full.
/// </summary>
internal static class Highlight
{
	private const int MaxBoxes = 500;

	private const MyBillboard.BlendTypeEnum Blend = MyBillboard.BlendTypeEnum.PostPP;

	private static readonly MyStringId LineMaterial = MyStringId.GetOrCompute("WeaponLaser");

	private static readonly MyStringId FaceMaterial = MyStringId.GetOrCompute("Square");

	private static readonly Color MissingColor = new Color(255, 70, 60);

	private static readonly Color DamagedColor = new Color(255, 200, 40);

	private static readonly Color ChangedColor = new Color(80, 170, 255);

	private static MyCubeGrid s_grid;

	private static readonly List<Row> s_rows = new List<Row>();

	public static int Count => s_rows.Count;

	public static void Toggle()
	{
		Settings.Highlight = !Settings.Highlight;
		Settings.Save();
		Hud.RefreshSoon();
		MyAPIGateway.Utilities.ShowNotification($"Damage Report highlight {(Settings.Highlight ? "on" : "off")}", 2000);
	}

	/// <summary>Takes the rows of a finished survey; a lost or failed one clears the highlight.</summary>
	public static void Set(Survey survey)
	{
		s_rows.Clear();
		s_grid = null;
		if (survey == null || !survey.Done || survey.Failed != null || survey.Lost)
		{
			return;
		}
		s_grid = survey.Grid;
		s_rows.AddRange(survey.Rows.Where(r => r.Kind == RowKind.Missing || r.Kind == RowKind.Damaged || r.Kind == RowKind.Changed).Take(MaxBoxes));
	}

	public static void Clear()
	{
		s_rows.Clear();
		s_grid = null;
	}

	/// <summary>Called every frame from the session's Draw.</summary>
	public static void Draw()
	{
		MyCubeGrid grid = s_grid;
		if (!Settings.Highlight || grid == null || s_rows.Count == 0)
		{
			return;
		}
		if (grid.Closed || grid.MarkedForClose)
		{
			Clear();
			return;
		}
		MatrixD matrix = grid.WorldMatrix;
		float size = grid.GridSize;
		Vector3D half = new Vector3D(size * 0.5 + size * 0.04);
		float thickness = size * 0.025f;
		foreach (Row row in s_rows)
		{
			MySlimBlock block = grid.GetCubeBlock(row.Cell);
			Color color;
			Vector3I min = row.Min;
			Vector3I max = row.Max;
			switch (row.Kind)
			{
			case RowKind.Missing:
				if (block != null)
				{
					continue; // built since the report
				}
				color = MissingColor;
				break;
			case RowKind.Damaged:
				if (block == null)
				{
					color = MissingColor; // destroyed since the report
				}
				else if (block.IsFullIntegrity && !block.HasDeformation)
				{
					continue; // welded since the report
				}
				else
				{
					color = DamagedColor;
					min = block.Min;
					max = block.Max;
				}
				break;
			default:
				if (!Settings.ShowChanged)
				{
					continue;
				}
				color = ChangedColor;
				if (block != null)
				{
					min = block.Min;
					max = block.Max;
				}
				break;
			}
			BoundingBoxD box = new BoundingBoxD(min * size - half, max * size + half);
			Color face = color * 0.12f;
			MySimpleObjectDraw.DrawTransparentBox(ref matrix, ref box, ref face, MySimpleObjectRasterizer.Solid, 1, thickness, FaceMaterial, null, false, -1, Blend);
			MySimpleObjectDraw.DrawTransparentBox(ref matrix, ref box, ref color, MySimpleObjectRasterizer.Wireframe, 1, thickness, null, LineMaterial, false, -1, Blend);
		}
	}
}
