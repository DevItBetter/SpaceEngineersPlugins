using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;

namespace DamageReport;

/// <summary>Which grids the player may survey: their own (or their faction's, or nobody's) and in terminal reach.</summary>
internal static class Grids
{
	private static readonly HashSet<IMyEntity> s_entities = new HashSet<IMyEntity>();

	/// <summary>Owned by the player or their faction, or by nobody (armor only). Checked again before every read.</summary>
	public static bool IsMine(MyCubeGrid grid)
	{
		IMyPlayer player = MyAPIGateway.Session?.Player;
		if (grid == null || player == null)
		{
			return false;
		}
		List<long> owners = grid.BigOwners;
		if (owners == null || owners.Count == 0)
		{
			return true;
		}
		long me = player.IdentityId;
		IMyFaction mine = MyAPIGateway.Session.Factions?.TryGetPlayerFaction(me);
		foreach (long owner in owners)
		{
			if (owner == me)
			{
				return true;
			}
			if (mine != null && MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner)?.FactionId == mine.FactionId)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>The grid may be read now: real (not a projection), loaded, the player's, and in reach.</summary>
	public static bool CanRead(MyCubeGrid grid, out string why)
	{
		why = null;
		if (grid == null || grid.Closed || grid.MarkedForClose)
		{
			why = "The grid isn't loaded here (out of range or gone).";
		}
		else if (grid.Projector != null || grid.IsPreview)
		{
			why = "That's a projection, not a real grid.";
		}
		else if (!IsMine(grid))
		{
			why = "That grid isn't yours or your faction's.";
		}
		else if (!Reach.InReach(grid))
		{
			why = "Out of reach: get within 15 m of the grid or connect to it by antenna.";
		}
		return why == null;
	}

	/// <summary>The grid the player controls (cockpit, remote), or null.</summary>
	public static MyCubeGrid Controlled()
	{
		IMyEntity entity = MyAPIGateway.Session?.ControlledObject?.Entity;
		return (entity as IMyCubeBlock)?.CubeGrid as MyCubeGrid;
	}

	/// <summary>Grids the player may survey, the controlled one first, then grids with a plan, then by name.</summary>
	public static List<MyCubeGrid> Readable()
	{
		s_entities.Clear();
		MyAPIGateway.Entities.GetEntities(s_entities, e => e is MyCubeGrid);
		MyCubeGrid controlled = Controlled();
		List<MyCubeGrid> grids = s_entities.OfType<MyCubeGrid>().Where(g => g.BlocksCount > 0 && CanRead(g, out _)).ToList();
		s_entities.Clear();
		return grids.OrderByDescending(g => g == controlled).ThenByDescending(g => PlanStore.Has(g.EntityId)).ThenBy(g => g.DisplayName ?? "").ToList();
	}

	public static MyCubeGrid Find(long id)
	{
		return MyAPIGateway.Entities.GetEntityById(id) as MyCubeGrid;
	}
}
