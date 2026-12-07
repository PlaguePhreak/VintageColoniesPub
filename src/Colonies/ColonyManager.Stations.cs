using System.Collections.Generic;
using System.Linq;
using CreateAColony.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// Work stations (PlaguePhreak, 0.137.0): a block that goes inside another building's zone and gives one worker a job
/// there, with no hut or blueprint of its own. The first is the Healer's Station, which only goes in a Church.
/// A station is kept as a Building with HostId set to the building it stands in, so the hut window, worker
/// assignment and the job's AI all work as for a hut. Its level follows the host's, it has no work orders, and
/// its worker uses the host's storage (plus the station block's own). Couriers never empty a station: what is
/// in the host's storage is the host's business (ColonyManager.Church.cs keeps the healer's things there).
/// </summary>
public partial class ColonyManager
{
    /// <summary>The building types each station type may stand in.</summary>
    public static readonly Dictionary<string, string[]> StationHosts = new()
    {
        [BuildingTypes.Healer] = new[] { BuildingTypes.Church },
        [BuildingTypes.CourierStation] = new[] { BuildingTypes.Warehouse }
    };

    /// <summary>The building a station stands in, or null when it is gone (or the building is not a station).</summary>
    public Building? HostOf(Colony colony, Building station) =>
        station.HostId == 0 ? null : colony.Buildings.Find(b => b.BuildingId == station.HostId && !b.IsStation);

    /// <summary>The stations standing in a building.</summary>
    public IEnumerable<Building> StationsIn(Colony colony, Building host) => colony.Buildings.Where(b => b.HostId == host.BuildingId);

    /// <summary>
    /// The building a station of this type could go in at this spot: one of its host types whose zone holds the
    /// spot, the smallest first. Null when there is none.
    /// </summary>
    public Building? StationHostAt(Colony colony, string stationType, BlockPos pos)
    {
        if (!StationHosts.TryGetValue(stationType, out var hostTypes)) return null;
        // A Warehouse with no building of its own: anywhere its storage counts (WarehouseRadius).
        if (hostTypes.Contains(BuildingTypes.Warehouse))
        {
            foreach (var w in WarehouseSpots(colony))
            {
                if (GetBuilding(colony, w) is { Removing: false } warehouse
                    && System.Math.Abs(pos.X - w.X) <= WarehouseRadius && System.Math.Abs(pos.Z - w.Z) <= WarehouseRadius && System.Math.Abs(pos.Y - w.Y) <= WarehouseHeight)
                {
                    return warehouse;
                }
            }
        }
        return colony.Buildings
            .Where(b => !b.IsStation && !b.Removing && hostTypes.Contains(b.Type))
            .Select(b => (B: b, Box: BuildingBox(b)))
            .Where(z => InBox(pos, z.Box.Min, z.Box.Max))
            .OrderBy(z => (long)(z.Box.Max.X - z.Box.Min.X + 1) * (z.Box.Max.Y - z.Box.Min.Y + 1) * (z.Box.Max.Z - z.Box.Min.Z + 1))
            .Select(z => z.B)
            .FirstOrDefault();
    }

    /// <summary>Puts a station down in its host. It keeps no pickups of its own and starts at its host's level.</summary>
    public Building AddStation(Colony colony, string type, BlockPos pos, Building host)
    {
        var station = AddBuilding(colony, type, pos, 0);
        station.HostId = host.BuildingId;
        station.Level = System.Math.Max(1, host.Level);
        station.PickupPriority = 0;
        LogEvent(colony, "event-station-placed", "@building-" + type, BuildingName(host));
        MarkDirty(colony);
        return station;
    }

    /// <summary>The block a station type is (workstation-healer, workstation-courier).</summary>
    public static string StationBlockCode(string type) => type switch
    {
        BuildingTypes.Healer => "createacolony:workstation-healer",
        BuildingTypes.CourierStation => "createacolony:workstation-courier",
        _ => BlueprintLibrary.HutBlockCode(type)
    };

    /// <summary>True when the colony's pack has a Healer's Hut design (PlaguePhreak will make one later); until then the Healer works in the Church.</summary>
    bool HealerHutDesign(Colony colony)
    {
        var probe = new Building { Type = BuildingTypes.Healer, Style = ColonyStyle(colony) };
        probe.Variant = Blueprints.VariantFor(Blueprints.StyleFor(probe), BuildingTypes.Healer, "");
        return Blueprints.MaxLevel(probe) >= 1;
    }

    /// <summary>A built Church with no Healer's Station in it yet, or null.</summary>
    Building? ChurchForHealer(Colony colony) => colony.Buildings
        .Where(b => b.Type == BuildingTypes.Church && !b.IsStation && !b.Removing && b.Level >= 1 && !b.HasWorkOrder)
        .FirstOrDefault(b => !StationsIn(colony, b).Any(s => s.Type == BuildingTypes.Healer));

    /// <summary>
    /// A spot inside such a Church for the Mayor to put a Healer's Station: air with a solid floor under it and air
    /// above, nearest the Church's own block first. Only used when the Church's design has no station of its own.
    /// </summary>
    BlockPos? HealerStationSpot(Colony colony)
    {
        if (ChurchForHealer(colony) is not { } church) return null;
        var block = sapi.World.GetBlock(new AssetLocation(StationBlockCode(BuildingTypes.Healer)));
        if (block == null) return null;
        var ba = sapi.World.BlockAccessor;
        var (min, max) = BuildingBox(church);
        var hut = church.HutPos;
        var taken = new HashSet<BlockPos>(colony.Buildings.Select(b => b.HutPos));
        BlockPos? best = null;
        long bestDist = long.MaxValue;
        for (int x = min.X; x <= max.X; x++)
        for (int y = min.Y; y <= max.Y; y++)
        for (int z = min.Z; z <= max.Z; z++)
        {
            var at = new BlockPos(x, y, z, hut.dimension);
            long d = (long)(x - hut.X) * (x - hut.X) + (long)(y - hut.Y) * (y - hut.Y) + (long)(z - hut.Z) * (z - hut.Z);
            if (d >= bestDist || taken.Contains(at)) continue;
            if (!ba.GetBlock(at).IsReplacableBy(block) || ba.GetBlock(at).Replaceable < 6000) continue;
            if (!ba.GetBlock(at.DownCopy()).SideSolid[BlockFacing.UP.Index] || ba.GetBlock(at.UpCopy()).Replaceable < 6000) continue;
            if (StationHostAt(colony, BuildingTypes.Healer, at) != church) continue;
            best = at;
            bestDist = d;
        }
        return best;
    }

    readonly Dictionary<Colony, long> stationScanAt = new();

    /// <summary>
    /// 0.221.1 (PlaguePhreak 11:41): a station block a Builder put up as part of a building's design (the Healer's Station in
    /// his Church) becomes that building's station, as if a player had placed it by hand.
    /// </summary>
    public void RegisterBuiltStations(Colony colony, Building host)
    {
        if (host.IsStation || host.Removing || host.Level < 1) return;
        var (min, max) = BuildingBox(host);
        foreach (var be in FindBlockEntities<BlockEntityColonyHut>(new Cuboidi(min.X, min.Y, min.Z, max.X, max.Y, max.Z)).ToList())
        {
            if (be.Block is not Blocks.BlockWorkStation ws) continue;
            string type = ws.BuildingType;
            if (!StationHosts.TryGetValue(type, out var hostTypes) || !hostTypes.Contains(host.Type)) continue;
            if (colony.Buildings.Any(b => b.HutPos.Equals(be.Pos))) continue;
            if (StationHostAt(colony, type, be.Pos) != host) continue;
            AddStation(colony, type, be.Pos.Copy(), host);
            Mod.Logger.Notification("[createacolony] [build] {0}: the {1} in its design is now its {2} at {3}", BuildingName(host), type, type, be.Pos);
        }
    }

    /// <summary>Part of the colony tick: each station's level follows its host's; one whose host is gone stops at 0.</summary>
    void TickStations(Colony colony)
    {
        long now = sapi.World.ElapsedMilliseconds;
        if (!stationScanAt.TryGetValue(colony, out var due) || now >= due)
        {
            stationScanAt[colony] = now + 30000;
            foreach (var host in colony.Buildings.Where(b => !b.IsStation && !b.Removing && b.Level >= 1
                && StationHosts.Values.Any(h => h.Contains(b.Type))).ToList())
            {
                RegisterBuiltStations(colony, host);
            }
        }
        // Test 9 bug 9: a Courier's Station the Mayor put inside a Warehouse that is not built yet is taken out again; the
        // Warehouse's own design brings one if it has a spot for it.
        if (Config.CourierStationOnlyInDesign)
        {
            foreach (var bad in colony.Buildings.Where(b => b.IsStation && b.Type == BuildingTypes.CourierStation
                && HostOf(colony, b) is { } wh && wh.Level < 1 && wh.HasWorkOrder).ToList())
            {
                var ba = sapi.World.BlockAccessor;
                if (ba.GetChunkAtBlockPos(bad.HutPos) == null) continue;
                if (ba.GetBlock(bad.HutPos) is Blocks.BlockWorkStation) ba.SetBlock(0, bad.HutPos);
                RemoveBuilding(colony, bad.HutPos);
                Mod.Logger.Notification("[createacolony] [build] {0}: took out the Courier's Station at {1}: its Warehouse is not built yet", colony.Name, bad.HutPos);
            }
        }
        foreach (var station in colony.Buildings.Where(b => b.IsStation))
        {
            int level = HostOf(colony, station) is { } host ? System.Math.Max(1, host.Level) : 0;
            if (station.Level == level) continue;
            station.Level = level;
            MarkDirty(colony);
        }
    }

    /// <summary>A line about the station for its window: the building it stands in, or that it has none.</summary>
    public string StationInfo(Colony colony, Building station) => HostOf(colony, station) is { } host
        ? Lang.Get("createacolony:station-in", BuildingName(host))
        : Lang.Get("createacolony:station-no-host", string.Join(", ", (StationHosts.GetValueOrDefault(station.Type) ?? System.Array.Empty<string>()).Select(t => Lang.Get("createacolony:building-" + t))));
}
