using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Definitions;
using VRage.Game;

namespace Ironclad;

/// <summary>What changes when one light block becomes its heavy partner.</summary>
internal sealed class Pair
{
	public string Light;
	public string Heavy;
	public string LightName;
	public string HeavyName;
	public float MassDelta;
	/// <summary>Part display name to the extra count (negative: the heavy block needs fewer).</summary>
	public Dictionary<string, int> PartDelta = new Dictionary<string, int>();
}

/// <summary>
/// Pairs light armor with heavy armor from the block definitions loaded in this world, so modded armor is covered
/// with nothing to point at. Built on the game thread; read-only afterwards, so the background check can use it.
/// Only plain armor blocks (type CubeBlock) are ever paired: functional blocks are never touched.
/// </summary>
internal sealed class ArmorMatcher
{
	private static ArmorMatcher s_current;

	/// <summary>Light subtype to its heavy partner.</summary>
	private readonly Dictionary<string, Pair> _pairs = new Dictionary<string, Pair>();

	/// <summary>Every plain block loaded: subtype to (display name, edge type).</summary>
	/// <remarks>Modded is false for base-game and DLC blocks.</remarks>
	private readonly Dictionary<string, (string Name, string Edge, bool Modded)> _plain = new Dictionary<string, (string, string, bool)>();

	public int ModdedPairs { get; private set; }

	/// <summary>The matcher for this world; definitions don't change during a session, so it's built once.</summary>
	public static ArmorMatcher Current => s_current ?? (s_current = new ArmorMatcher());

	public static void Unload()
	{
		s_current = null;
	}

	private ArmorMatcher()
	{
		Dictionary<string, MyCubeBlockDefinition> plain = new Dictionary<string, MyCubeBlockDefinition>();
		foreach (MyCubeBlockDefinition def in MyDefinitionManager.Static.GetAllDefinitions().OfType<MyCubeBlockDefinition>())
		{
			if (def.Id.TypeId == typeof(MyObjectBuilder_CubeBlock) && !string.IsNullOrEmpty(def.Id.SubtypeName))
			{
				plain[def.Id.SubtypeName] = def;
				_plain[def.Id.SubtypeName] = (def.DisplayNameText ?? def.Id.SubtypeName, def.EdgeType ?? "", def.Context != null && !def.Context.IsBaseGame);
			}
		}
		foreach (MyCubeBlockDefinition light in plain.Values)
		{
			MyCubeBlockDefinition heavy = null;
			string sub = light.Id.SubtypeName;
			if (VanillaPairs.LightToHeavy.TryGetValue(sub, out string heavySub))
			{
				plain.TryGetValue(heavySub, out heavy);
			}
			else if (light.Context != null && !light.Context.IsBaseGame)
			{
				heavy = ModdedHeavy(light, plain);
				if (heavy != null)
				{
					ModdedPairs++;
				}
			}
			if (heavy != null && heavy.Enabled)
			{
				_pairs[sub] = MakePair(light, heavy);
			}
		}
	}

	/// <summary>
	/// A modded pair counts only when exactly one heavy candidate exists with the same grid size, block size and shape.
	/// The candidate names follow the patterns vanilla uses (Light to Heavy, BlockArmor to HeavyBlockArmor, and so on).
	/// </summary>
	private static MyCubeBlockDefinition ModdedHeavy(MyCubeBlockDefinition a, Dictionary<string, MyCubeBlockDefinition> plain)
	{
		string sub = a.Id.SubtypeName;
		if (a.EdgeType == "Heavy" || sub.IndexOf("heavy", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return null;
		}
		HashSet<string> names = new HashSet<string>
		{
			ReplaceFirst(sub, "Light", "Heavy"), ReplaceFirst(sub, "light", "heavy"),
			ReplaceFirst(sub, "BlockArmor", "HeavyBlockArmor"), ReplaceFirst(sub, "BlockArmor", "BlockHeavyArmor"),
			ReplaceFirst(sub, "Half", "HeavyHalf"),
			ReplaceFirst(sub, "Armor", "HeavyArmor"), ReplaceFirst(sub, "Armor", "ArmorHeavy"),
		};
		names.Remove(sub);
		List<MyCubeBlockDefinition> ok = new List<MyCubeBlockDefinition>();
		foreach (string n in names)
		{
			if (plain.TryGetValue(n, out MyCubeBlockDefinition b) && b.EdgeType != "Light" && b.CubeSize == a.CubeSize && b.Size == a.Size && Topology(b) == Topology(a))
			{
				ok.Add(b);
			}
		}
		return ok.Count == 1 ? ok[0] : null;
	}

	private static string Topology(MyCubeBlockDefinition d)
	{
		return d.CubeDefinition == null ? "" : d.CubeDefinition.CubeTopology.ToString();
	}

	/// <summary>Like the script's String.replace: only the first match changes.</summary>
	private static string ReplaceFirst(string s, string find, string with)
	{
		int i = s.IndexOf(find, StringComparison.Ordinal);
		return i < 0 ? s : s.Substring(0, i) + with + s.Substring(i + find.Length);
	}

	private static Pair MakePair(MyCubeBlockDefinition light, MyCubeBlockDefinition heavy)
	{
		Pair pair = new Pair
		{
			Light = light.Id.SubtypeName,
			Heavy = heavy.Id.SubtypeName,
			LightName = light.DisplayNameText ?? light.Id.SubtypeName,
			HeavyName = heavy.DisplayNameText ?? heavy.Id.SubtypeName,
			MassDelta = heavy.Mass - light.Mass
		};
		AddParts(pair.PartDelta, heavy, 1);
		AddParts(pair.PartDelta, light, -1);
		foreach (string key in pair.PartDelta.Where(kv => kv.Value == 0).Select(kv => kv.Key).ToList())
		{
			pair.PartDelta.Remove(key);
		}
		return pair;
	}

	private static void AddParts(Dictionary<string, int> into, MyCubeBlockDefinition def, int sign)
	{
		if (def.Components == null)
		{
			return;
		}
		foreach (MyCubeBlockDefinition.Component c in def.Components)
		{
			if (c?.Definition == null)
			{
				continue;
			}
			string name = c.Definition.DisplayNameText ?? c.Definition.Id.SubtypeName;
			into.TryGetValue(name, out int had);
			into[name] = had + sign * c.Count;
		}
	}

	public Pair PairFor(string subtype)
	{
		return _pairs.TryGetValue(subtype, out Pair pair) ? pair : null;
	}

	/// <summary>
	/// For the "left as it is" list: a plain block that looks like light armor (its name says armor or light, or, for a modded
	/// block, the game
	/// calls its edges light) and isn't heavy already. Vanilla and DLC blocks go by name only: beams, barred windows and
	/// other light-edged decoration were never armor and have no heavy version.
	/// </summary>
	public bool LooksLikeLightArmor(string subtype)
	{
		if (subtype.IndexOf("heavy", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return false;
		}
		bool known = _plain.TryGetValue(subtype, out var info);
		if (known && info.Edge == "Heavy")
		{
			return false;
		}
		return (known && info.Modded && info.Edge == "Light")
			|| subtype.IndexOf("armor", StringComparison.OrdinalIgnoreCase) >= 0
			|| subtype.IndexOf("armour", StringComparison.OrdinalIgnoreCase) >= 0
			|| subtype.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0;
	}

	/// <summary>The block's display name, or its subtype with a note when no loaded mod defines it.</summary>
	public string NameOf(string subtype)
	{
		return _plain.TryGetValue(subtype, out var info) ? info.Name : subtype + " (not loaded in this world)";
	}
}
