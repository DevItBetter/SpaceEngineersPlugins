using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Sandbox.Game.GUI;

namespace Ironclad;

/// <summary>One local blueprint: its folder and the name shown for it (the path below the local blueprint folder).</summary>
internal sealed class Blueprint
{
	public string Folder;
	public string Name;
	public DateTime Changed;
}

/// <summary>What a check found, and the new blueprint text if anything is to be swapped.</summary>
internal sealed class Report
{
	public Blueprint Source;
	public string Error;
	public int Blocks;
	public int SkippedProjected;
	/// <summary>Pair to how many blocks of it are swapped.</summary>
	public Dictionary<Pair, int> Swapped = new Dictionary<Pair, int>();
	/// <summary>Light-looking armor with no heavy partner, by subtype.</summary>
	public Dictionary<string, int> Left = new Dictionary<string, int>();
	public float MassDelta;
	public Dictionary<string, int> PartDelta = new Dictionary<string, int>();
	public string NewText;
	/// <summary>Set after a write: the new folder.</summary>
	public string Written;

	public int SwappedCount => Swapped.Values.Sum();
	public int LeftCount => Left.Values.Sum();
	public string Destination => Source.Folder + " (heavy)";
}

/// <summary>
/// Makes a heavy-armor copy of a local blueprint. The original is only ever read. Only the subtype of placed plain
/// armor blocks changes; position, orientation, colour, skin and every functional block stay as they are.
/// Check and Write do file work and run off the game thread.
/// </summary>
internal static class HeavyCopy
{
	private const string Suffix = " (heavy)";

	// A placed block's opening tag and subtype, as the game writes blueprints. Group 2 is the xsi:type, if any.
	private static readonly Regex BlockRegex = new Regex("(<MyObjectBuilder_CubeBlock(\\s[^>]*)?>\\s*<SubtypeName>)([^<]*)(</SubtypeName>)", RegexOptions.Compiled);

	private static readonly Regex XsiType = new Regex("xsi:type=\"([^\"]*)\"", RegexOptions.Compiled);

	private static readonly Regex BlueprintId = new Regex("(<Id\\s[^>]*ShipBlueprintDefinition\"[^>]*\\bSubtype=\")([^\"]*)(\")", RegexOptions.Compiled);

	private static readonly Regex WorkshopIds = new Regex("<WorkshopIds>[\\s\\S]*?</WorkshopIds>", RegexOptions.Compiled);

	private static readonly Regex WorkshopId = new Regex("<WorkshopId>\\d+</WorkshopId>", RegexOptions.Compiled);

	public static string LocalFolder => MyBlueprintUtils.BLUEPRINT_FOLDER_LOCAL;

	/// <summary>Local blueprints, newest first, including those in sub-folders (up to three deep).</summary>
	public static List<Blueprint> List()
	{
		List<Blueprint> list = new List<Blueprint>();
		if (Directory.Exists(LocalFolder))
		{
			Collect(LocalFolder, 0, list);
		}
		return list.OrderByDescending(b => b.Changed).ToList();
	}

	private static void Collect(string dir, int depth, List<Blueprint> list)
	{
		string[] subs;
		try
		{
			subs = Directory.GetDirectories(dir);
		}
		catch (Exception)
		{
			return;
		}
		foreach (string sub in subs)
		{
			string bp = Path.Combine(sub, MyBlueprintUtils.BLUEPRINT_LOCAL_NAME);
			if (File.Exists(bp))
			{
				list.Add(new Blueprint
				{
					Folder = sub,
					Name = sub.Substring(LocalFolder.Length).TrimStart('\\', '/'),
					Changed = File.GetLastWriteTimeUtc(bp)
				});
			}
			else if (depth < 2)
			{
				Collect(sub, depth + 1, list);
			}
		}
	}

	/// <summary>Finds a blueprint by its shown name or folder name, ignoring case.</summary>
	public static Blueprint Find(string name)
	{
		name = (name ?? "").Trim().Trim('"');
		List<Blueprint> all = List();
		return all.FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
			?? all.FirstOrDefault(b => Path.GetFileName(b.Folder).Equals(name, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>Reads the blueprint and works out the swap. Writes nothing. Safe off the game thread.</summary>
	public static Report Check(Blueprint source, ArmorMatcher matcher)
	{
		Report report = new Report { Source = source };
		try
		{
			string text = File.ReadAllText(Path.Combine(source.Folder, MyBlueprintUtils.BLUEPRINT_LOCAL_NAME));
			List<(int Start, int End)> projected = Ranges(text, "ProjectedGrids").Concat(Ranges(text, "ProjectedGrid")).ToList();
			string result = BlockRegex.Replace(text, m =>
			{
				report.Blocks++;
				if (projected.Any(r => m.Index > r.Start && m.Index < r.End))
				{
					// A projection saved inside a projector of the ship: not part of the ship, left as it is.
					report.SkippedProjected++;
					return m.Value;
				}
				Match type = XsiType.Match(m.Groups[2].Value);
				if (type.Success && type.Groups[1].Value != "MyObjectBuilder_CubeBlock")
				{
					return m.Value;
				}
				string sub = m.Groups[3].Value;
				Pair pair = matcher.PairFor(sub);
				if (pair == null)
				{
					if (matcher.LooksLikeLightArmor(sub))
					{
						report.Left.TryGetValue(sub, out int n);
						report.Left[sub] = n + 1;
					}
					return m.Value;
				}
				report.Swapped.TryGetValue(pair, out int count);
				report.Swapped[pair] = count + 1;
				return m.Groups[1].Value + pair.Heavy + m.Groups[4].Value;
			});
			if (report.Blocks == 0)
			{
				report.Error = "No blocks found in bp.sbc. The file may be damaged or in a format this plugin doesn't know.";
				return report;
			}
			foreach (KeyValuePair<Pair, int> kv in report.Swapped)
			{
				report.MassDelta += kv.Key.MassDelta * kv.Value;
				foreach (KeyValuePair<string, int> part in kv.Key.PartDelta)
				{
					report.PartDelta.TryGetValue(part.Key, out int had);
					report.PartDelta[part.Key] = had + part.Value * kv.Value;
				}
			}
			if (report.SwappedCount > 0)
			{
				// The copy gets its own name and no Workshop id, so it can't be published over the original.
				result = BlueprintId.Replace(result, m => m.Groups[1].Value + m.Groups[2].Value + Suffix + m.Groups[3].Value, 1);
				result = WorkshopIds.Replace(result, "");
				report.NewText = WorkshopId.Replace(result, "<WorkshopId>0</WorkshopId>");
			}
		}
		catch (Exception ex)
		{
			report.Error = "Could not read the blueprint: " + ex.Message;
		}
		return report;
	}

	/// <summary>Writes the checked copy as a new blueprint folder. Never overwrites: stops if the folder exists.</summary>
	public static void Write(Report report)
	{
		if (report.Error != null || report.NewText == null)
		{
			return;
		}
		string dest = report.Destination;
		try
		{
			if (Directory.Exists(dest) || File.Exists(dest))
			{
				report.Error = $"\"{Path.GetFileName(dest)}\" already exists. Rename or delete it first; nothing was written.";
				return;
			}
			Directory.CreateDirectory(dest);
			File.WriteAllText(Path.Combine(dest, MyBlueprintUtils.BLUEPRINT_LOCAL_NAME), report.NewText, new UTF8Encoding(false));
			// The bp.sbcB5 cache is left out on purpose: the game rebuilds it from bp.sbc.
			string thumb = Path.Combine(report.Source.Folder, MyBlueprintUtils.THUMB_IMAGE_NAME);
			if (File.Exists(thumb))
			{
				File.Copy(thumb, Path.Combine(dest, MyBlueprintUtils.THUMB_IMAGE_NAME));
			}
			report.Written = dest;
		}
		catch (Exception ex)
		{
			report.Error = "Could not write the copy: " + ex.Message;
		}
	}

	/// <summary>Start and end of each outermost &lt;tag&gt;...&lt;/tag&gt; section.</summary>
	private static IEnumerable<(int, int)> Ranges(string text, string tag)
	{
		string open = "<" + tag + ">", close = "</" + tag + ">";
		int depth = 0, start = 0, i = 0;
		while (true)
		{
			int o = text.IndexOf(open, i, StringComparison.Ordinal);
			int c = text.IndexOf(close, i, StringComparison.Ordinal);
			if (c < 0)
			{
				yield break;
			}
			if (o >= 0 && o < c)
			{
				if (depth++ == 0)
				{
					start = o;
				}
				i = o + open.Length;
			}
			else
			{
				if (depth > 0 && --depth == 0)
				{
					yield return (start, c);
				}
				i = c + close.Length;
			}
		}
	}

	/// <summary>The short report for chat.</summary>
	public static string Summary(Report r)
	{
		if (r.Error != null)
		{
			return r.Error;
		}
		StringBuilder sb = new StringBuilder();
		sb.Append($"{r.Source.Name}: {r.Blocks} blocks, {r.SwappedCount} to heavy, {r.LeftCount} light armor left as it is");
		if (r.SwappedCount > 0)
		{
			sb.Append($", {FormatMass(r.MassDelta)} heavier");
		}
		sb.Append('.');
		foreach (KeyValuePair<string, int> kv in r.Left.OrderByDescending(kv => kv.Value).Take(5))
		{
			sb.Append($"\nLeft: {kv.Value} x {kv.Key}");
		}
		if (r.Left.Count > 5)
		{
			sb.Append($"\n...and {r.Left.Count - 5} more kinds (see the window).");
		}
		return sb.ToString();
	}

	public static string FormatMass(float kg)
	{
		return Math.Abs(kg) >= 1000f ? $"{kg / 1000f:#,0.0} t" : $"{kg:#,0} kg";
	}
}
