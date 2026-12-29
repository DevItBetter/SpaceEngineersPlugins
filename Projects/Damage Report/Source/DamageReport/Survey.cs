using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using VRage.Game;
using VRageMath;

namespace DamageReport;

internal enum RowKind
{
	Missing,
	Damaged,
	Changed,
	Ok,
	Extra
}

internal sealed class Row
{
	public RowKind Kind;

	public string Name = "";

	public Vector3I Cell;

	/// <summary>The block's footprint in grid cells (the planned one for a missing block), for the in-world highlight.</summary>
	public Vector3I Min;

	public Vector3I Max;

	public string Detail = "";

	public string CellText => $"{Cell.X}, {Cell.Y}, {Cell.Z}";
}

/// <summary>
/// Compares a grid to its plan, a slice per frame (slim-block state is only safe to read on the game thread, so the
/// work is spread out instead of moved to a background thread). Reads only; changes nothing.
/// </summary>
internal sealed class Survey
{
	/// <summary>Time per frame, in milliseconds.</summary>
	private const double Budget = 2.0;

	private const float PaintTolerance = 0.02f;

	public readonly Plan Plan;

	public readonly MyCubeGrid Grid;

	public readonly List<Row> Rows = new List<Row>();

	/// <summary>Parts to repair damaged blocks and rebuild missing ones, by component subtype.</summary>
	public readonly Dictionary<string, int> Parts = new Dictionary<string, int>();

	/// <summary>Parts to rebuild changed blocks as planned (not in the main total).</summary>
	public readonly Dictionary<string, int> ChangedParts = new Dictionary<string, int>();

	public int Matched;

	public int Conflicts;

	public bool Done;

	/// <summary>Set when the survey stopped early: grid gone, out of reach, alignment lost.</summary>
	public string Failed;

	public bool Lost;

	private readonly HashSet<MySlimBlock> _accounted = new HashSet<MySlimBlock>();

	private readonly Dictionary<string, int> _scratch = new Dictionary<string, int>();

	private List<MySlimBlock> _real;

	private int _index;

	private bool _realPhase;

	public Survey(Plan plan, MyCubeGrid grid)
	{
		Plan = plan;
		Grid = grid;
	}

	public double Progress => _realPhase ? 0.9 + 0.1 * _index / Math.Max(1, _real.Count) : 0.9 * _index / Math.Max(1, Plan.Blocks.Count);

	public int Count(RowKind kind) => Rows.Count(r => r.Kind == kind);

	/// <summary>
	/// Too few matches for the plan to still fit the grid. A damaged ship keeps its remaining blocks in the right
	/// cells (few conflicts); a grid whose coordinates changed (merged into another, re-based) puts other blocks
	/// where the plan expects its own.
	/// </summary>
	public static bool LooksLost(int matched, int conflicts, int realBlocks)
	{
		if (conflicts >= 3 && matched < Lineup.MinFit * (matched + conflicts))
		{
			return true;
		}
		return matched == 0 && realBlocks >= 3;
	}

	/// <summary>Does one frame's share. Returns true when finished.</summary>
	public bool Step()
	{
		if (Done)
		{
			return true;
		}
		if (!Grids.CanRead(Grid, out string why))
		{
			return Finish(why);
		}
		Stopwatch watch = Stopwatch.StartNew();
		try
		{
			while (watch.Elapsed.TotalMilliseconds < Budget)
			{
				if (!_realPhase)
				{
					if (_index >= Plan.Blocks.Count)
					{
						_realPhase = true;
						_index = 0;
						_real = Grid.GetBlocks().ToList();
						continue;
					}
					Check(Plan.Blocks[_index++]);
				}
				else
				{
					if (_index >= _real.Count)
					{
						Lost = LooksLost(Matched, Conflicts, _real.Count);
						return Finish(Lost ? $"Alignment lost: only {Matched} of {Matched + Conflicts} blocks in the plan's cells match. The grid's block coordinates have probably changed (a merge, or it isn't the same ship). Line up again with a projector." : null);
					}
					MySlimBlock block = _real[_index++];
					if (block != null && !_accounted.Contains(block))
					{
						Rows.Add(new Row { Kind = RowKind.Extra, Name = Name(block.BlockDefinition, null), Cell = block.Position, Detail = "not in the plan" });
					}
				}
			}
		}
		catch (Exception ex)
		{
			// The grid can change under us between frames; report instead of crashing.
			return Finish("The survey stopped: " + ex.Message);
		}
		return false;
	}

	private bool Finish(string failed)
	{
		Failed = failed;
		Done = true;
		return true;
	}

	private void Check(PlanBlock planned)
	{
		MyCubeBlockDefinition definition = null;
		MyDefinitionId? id = planned.Id;
		if (id != null)
		{
			MyDefinitionManager.Static.TryGetCubeBlockDefinition(id.Value, out definition);
		}
		string name = Name(definition, planned);
		MySlimBlock real = Grid.GetCubeBlock(planned.Cell);
		if (real == null)
		{
			Footprint(definition, planned, out Vector3I min, out Vector3I max);
			Rows.Add(new Row { Kind = RowKind.Missing, Name = name, Cell = planned.Cell, Min = min, Max = max, Detail = definition == null ? "block type not loaded in this world" : "" });
			AddAll(Parts, definition);
			return;
		}
		_accounted.Add(real);
		if (real.Position != planned.Cell || id == null || real.BlockDefinition?.Id != id.Value)
		{
			Conflicts++;
			string now = Name(real.BlockDefinition, null);
			bool variant = definition != null && !string.IsNullOrEmpty(definition.BlockPairName) && definition.BlockPairName == real.BlockDefinition?.BlockPairName;
			Rows.Add(new Row { Kind = RowKind.Changed, Name = name, Cell = planned.Cell, Min = real.Min, Max = real.Max, Detail = (variant ? "other variant: " : "other block: ") + now });
			AddAll(ChangedParts, definition);
			return;
		}
		Matched++;
		List<string> damage = Damage(real);
		bool rotated = (real.Orientation.Forward != planned.Forward || real.Orientation.Up != planned.Up) && !IsFullCube(definition);
		bool repainted = Settings.CountPaint && (Vector3.DistanceSquared(real.ColorMaskHSV, planned.Color) > PaintTolerance * PaintTolerance || (real.SkinSubtypeId.String ?? "") != (planned.Skin ?? ""));
		if (rotated)
		{
			damage.Insert(0, "rotated");
			Rows.Add(new Row { Kind = RowKind.Changed, Name = name, Cell = planned.Cell, Min = real.Min, Max = real.Max, Detail = string.Join(", ", damage) });
			AddAll(ChangedParts, definition);
			return;
		}
		if (damage.Count > 0)
		{
			if (repainted)
			{
				damage.Add("repainted");
			}
			Rows.Add(new Row { Kind = RowKind.Damaged, Name = name, Cell = planned.Cell, Min = real.Min, Max = real.Max, Detail = string.Join(", ", damage) });
			_scratch.Clear();
			real.GetMissingComponents(_scratch);
			foreach (KeyValuePair<string, int> part in _scratch)
			{
				Add(Parts, part.Key, part.Value);
			}
			return;
		}
		if (repainted)
		{
			Rows.Add(new Row { Kind = RowKind.Changed, Name = name, Cell = planned.Cell, Min = real.Min, Max = real.Max, Detail = "repainted (no parts needed)" });
			return;
		}
		Rows.Add(new Row { Kind = RowKind.Ok, Name = name, Cell = planned.Cell });
	}

	/// <summary>Where a planned block would sit: the plan keeps its position cell (MySlimBlock.Position), so work back to its Min.</summary>
	private static void Footprint(MyCubeBlockDefinition definition, PlanBlock planned, out Vector3I min, out Vector3I max)
	{
		min = max = planned.Cell;
		if (definition == null || !Base6Directions.IsValidBlockOrientation(planned.Forward, planned.Up))
		{
			return;
		}
		MyBlockOrientation orientation = new MyBlockOrientation(planned.Forward, planned.Up);
		Vector3I offset = MySlimBlock.ComputePositionInGrid(new MatrixI(orientation), definition, Vector3I.Zero);
		min = planned.Cell - offset;
		MySlimBlock.ComputeMax(definition, orientation, ref min, out max);
	}

	/// <summary>What's wrong with a block that's in the right place: missing parts, lost integrity, deformation.</summary>
	private List<string> Damage(MySlimBlock real)
	{
		List<string> reasons = new List<string>();
		_scratch.Clear();
		real.GetMissingComponents(_scratch);
		int missing = _scratch.Values.Sum();
		if (missing > 0)
		{
			reasons.Add($"{missing} part(s) missing");
		}
		if (real.MaxIntegrity > 0 && real.Integrity < real.MaxIntegrity - 0.001f)
		{
			reasons.Add($"integrity {Math.Floor(100.0 * real.Integrity / real.MaxIntegrity):0}%");
		}
		if (real.HasDeformation)
		{
			reasons.Add("deformed");
		}
		return reasons;
	}

	/// <summary>Full-cube blocks (armor cubes, modded ones too) look the same any way round.</summary>
	private static bool IsFullCube(MyCubeBlockDefinition definition)
	{
		MyCubeTopology? topology = definition?.CubeDefinition?.CubeTopology;
		return topology == MyCubeTopology.Box || topology == MyCubeTopology.StandaloneBox;
	}

	private static string Name(MyCubeBlockDefinition definition, PlanBlock planned)
	{
		string name = definition?.DisplayNameText;
		if (string.IsNullOrEmpty(name))
		{
			name = planned?.Subtype;
		}
		return string.IsNullOrEmpty(name) ? (definition?.Id.SubtypeName ?? "?") : name;
	}

	private static void AddAll(Dictionary<string, int> into, MyCubeBlockDefinition definition)
	{
		if (definition?.Components == null)
		{
			return;
		}
		foreach (MyCubeBlockDefinition.Component component in definition.Components)
		{
			if (component?.Definition != null)
			{
				Add(into, component.Definition.Id.SubtypeName, component.Count);
			}
		}
	}

	private static void Add(Dictionary<string, int> into, string key, int count)
	{
		into.TryGetValue(key, out int have);
		into[key] = have + count;
	}

	/// <summary>A component's name as the game shows it (modded components too).</summary>
	public static string ComponentName(string subtype)
	{
		MyComponentDefinition definition = null;
		try
		{
			definition = MyDefinitionManager.Static.GetComponentDefinition(new MyDefinitionId(typeof(MyObjectBuilder_Component), subtype));
		}
		catch (Exception)
		{
			// Not a component of this world (mod not loaded): fall back to the id.
		}
		return string.IsNullOrEmpty(definition?.DisplayNameText) ? subtype : definition.DisplayNameText;
	}
}
