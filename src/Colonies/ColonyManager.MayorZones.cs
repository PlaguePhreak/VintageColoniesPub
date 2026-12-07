using System;
using Vintagestory.API.MathTools;

namespace CreateAColony.Colonies;

/// <summary>
/// Test 9 design D1 (PlaguePhreak 12:58-13:01): the Mayor plans the town in zones, rings round the Town Hall. Town center
/// first, then the worker and home rings, then farms and rough work (charcoal, tanning, butchering, mines) on the
/// outskirts, which start at the outer part of the colony's first border and move out as the border grows. Guard
/// Towers have no zone. Each zone grows outward: the Mayor still takes the nearest good spot, just never one inside
/// the zone's inner edge. Old buildings never move.
/// </summary>
public partial class ColonyManager
{
    public enum TownZone { None, Center, Worker, Home, Farming, Rough }

    public static TownZone ZoneFor(string type) => type switch
    {
        BuildingTypes.TownHall or BuildingTypes.Warehouse or BuildingTypes.Market or BuildingTypes.Church or BuildingTypes.Tavern
            or BuildingTypes.School or BuildingTypes.CourierStation or BuildingTypes.Mint or BuildingTypes.Archive => TownZone.Center,
        BuildingTypes.Residence or BuildingTypes.BoardingHouse => TownZone.Home,
        BuildingTypes.Farmer or BuildingTypes.ChickenCoop or BuildingTypes.Piggery or BuildingTypes.Shepherd or BuildingTypes.Goatherd
            or BuildingTypes.Herdsman or BuildingTypes.Apiary or BuildingTypes.Composter => TownZone.Farming,
        BuildingTypes.CharcoalBurner or BuildingTypes.Tannery or BuildingTypes.Butcher or BuildingTypes.Miner or BuildingTypes.Quarry
            or BuildingTypes.MineshaftEntrance or BuildingTypes.Graveyard => TownZone.Rough,
        BuildingTypes.GuardTower or BuildingTypes.Barracks => TownZone.None,
        _ => TownZone.Worker,
    };

    /// <summary>Where the outskirts start: a share of the colony's border now (it grows with the border).</summary>
    public int OutskirtsFrom(Colony colony) =>
        Math.Max(Config.ZoneCenterRadius + 8, (int)Math.Round(Math.Max(colony.ClaimRadius, ClaimSize(BuildingTypes.TownHall) / 2) * Config.ZoneOutskirtsShare));

    /// <summary>How far from the Town Hall a zone starts (blocks); 0 for no inner edge.</summary>
    public int ZoneInner(Colony colony, TownZone zone)
    {
        if (!Config.MayorZones) return 0;
        return zone switch
        {
            TownZone.Worker => Config.ZoneWorkerFrom,
            TownZone.Home => Config.ZoneCenterRadius,
            TownZone.Farming or TownZone.Rough => OutskirtsFrom(colony),
            _ => 0,
        };
    }

    /// <summary>True when a spot dx/dz from the Town Hall lies inside the inner edge of the type's zone.</summary>
    bool InsideZoneEdge(Colony colony, string type, int dx, int dz, int inner) => inner > 0 && dx * dx + dz * dz < inner * inner;

    /// <summary>Fields grow outward: never nearer the Town Hall than the field they grow from, and not inside the outskirts.</summary>
    bool FieldSpotInZone(Colony colony, BlockPos from, int x, int z)
    {
        if (!Config.MayorZones) return true;
        var th = colony.TownHallPos;
        double was = Math.Sqrt((from.X - th.X) * (from.X - th.X) + (from.Z - th.Z) * (from.Z - th.Z));
        double now = Math.Sqrt((x - th.X) * (x - th.X) + (z - th.Z) * (z - th.Z));
        if (now + 2 < was) return false;
        int inner = OutskirtsFrom(colony) - Math.Max(1, Config.FieldRadius) - 2;
        return now >= inner || now + 2 >= was && was < inner;
    }
}
