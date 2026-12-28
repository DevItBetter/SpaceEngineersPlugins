using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Serialization;
using VRage.Game;
using VRageMath;

namespace DamageReport;

/// <summary>
/// A grid's blueprint, saved at line-up: every block the projection showed, in the real grid's own block
/// coordinates. Matching later needs nothing else, so the projector can go away.
/// </summary>
[XmlRoot("DamageReportPlan")]
public class Plan
{
	[XmlAttribute]
	public int Version = 1;

	public long GridId;

	public string GridName = "";

	public bool LargeGrid;

	public DateTime Captured;

	/// <summary>Name of the projector used for the line-up (info only).</summary>
	public string Projector = "";

	/// <summary>The projector's offset and rotation at line-up, as the terminal shows them (info only).</summary>
	public string Offset = "";

	public string Rotation = "";

	/// <summary>Subgrids in the projection that this version leaves out.</summary>
	public int SubgridsIgnored;

	/// <summary>Set when the grid split or merged since line-up; cleared by the next line-up.</summary>
	public string Warning = "";

	[XmlElement("b")]
	public List<PlanBlock> Blocks = new List<PlanBlock>();
}

/// <summary>One block of the plan. Short attribute names keep a 20,000-block plan small.</summary>
public class PlanBlock
{
	/// <summary>Definition type, e.g. MyObjectBuilder_CubeBlock (works for modded blocks too).</summary>
	[XmlAttribute("t")]
	public string Type = "";

	[XmlAttribute("s")]
	public string Subtype = "";

	/// <summary>The block's position cell in the real grid's coordinates.</summary>
	[XmlIgnore]
	public Vector3I Cell;

	[XmlIgnore]
	public Base6Directions.Direction Forward;

	[XmlIgnore]
	public Base6Directions.Direction Up;

	/// <summary>Paint as hue, saturation, value (the game's colour mask).</summary>
	[XmlIgnore]
	public Vector3 Color;

	[XmlAttribute("k")]
	public string Skin = "";

	[XmlAttribute("p")]
	public string CellText
	{
		get => $"{Cell.X},{Cell.Y},{Cell.Z}";
		set
		{
			int[] v = Ints(value, 3);
			Cell = new Vector3I(v[0], v[1], v[2]);
		}
	}

	[XmlAttribute("o")]
	public string OrientationText
	{
		get => $"{(int)Forward},{(int)Up}";
		set
		{
			int[] v = Ints(value, 2);
			Forward = (Base6Directions.Direction)v[0];
			Up = (Base6Directions.Direction)v[1];
		}
	}

	[XmlAttribute("c")]
	public string ColorText
	{
		get => string.Format(CultureInfo.InvariantCulture, "{0:0.###},{1:0.###},{2:0.###}", Color.X, Color.Y, Color.Z);
		set
		{
			string[] parts = (value ?? "").Split(',');
			float F(int i) => i < parts.Length && float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f;
			Color = new Vector3(F(0), F(1), F(2));
		}
	}

	private MyDefinitionId? _id;

	/// <summary>The definition id, or null when the type doesn't parse (a mod that isn't loaded can still parse).</summary>
	[XmlIgnore]
	public MyDefinitionId? Id
	{
		get
		{
			if (_id == null && MyDefinitionId.TryParse(Type, Subtype, out MyDefinitionId id))
			{
				_id = id;
			}
			return _id;
		}
		set
		{
			_id = value;
			Type = value?.TypeId.ToString() ?? "";
			Subtype = value?.SubtypeName ?? "";
		}
	}

	private static int[] Ints(string text, int count)
	{
		string[] parts = (text ?? "").Split(',');
		int[] values = new int[count];
		for (int i = 0; i < count && i < parts.Length; i++)
		{
			int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]);
		}
		return values;
	}
}

/// <summary>A line of the plan index: which grids have a plan, so a grid can be found again by name.</summary>
public class PlanIndexEntry
{
	[XmlAttribute]
	public long GridId;

	[XmlAttribute]
	public string GridName = "";

	[XmlAttribute]
	public bool LargeGrid;

	[XmlAttribute]
	public DateTime Captured;

	[XmlAttribute]
	public int Blocks;
}

[XmlRoot("DamageReportPlans")]
public class PlanIndex
{
	[XmlElement("Plan")]
	public List<PlanIndexEntry> Entries = new List<PlanIndexEntry>();
}
