using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace CreateAColony.Colonies;

/// <summary>
/// Painted zones (0.224.0, Test 10 D2, PlaguePhreak 03:20-03:22). The player paints squares (8x8 or 16x16 blocks) on the
/// Town map with a zone: Town center, Farming, Industry, Residential, Markets, or one of their own. Each zone lists the
/// buildings it is for. The Mayor still chooses what to build, and puts it inside a zone that lists it. A full zone:
/// the Mayor builds just outside its edge and asks for more room in its notes; it never paints zones itself. With
/// nothing painted there are no zones and the Mayor places freely (the 0.222.0 rings round the Town Hall are gone).
/// </summary>
public partial class ColonyManager
{
    public const int ZoneCell = 8;

    public static long CellKey(int cx, int cz) => ((long)cx << 32) | (uint)cz;
    public static (int X, int Z) CellOf(long key) => ((int)(key >> 32), (int)(key & 0xffffffff));
    static int CellCoord(int block) => (int)Math.Floor(block / (double)ZoneCell);

    /// <summary>The starting zones: key, colour and the building types each is for.</summary>
    static readonly (string Key, int Color, string[] Types)[] StartZones =
    {
        ("center", 0x6699ff, new[] { BuildingTypes.TownHall, BuildingTypes.Warehouse, BuildingTypes.Church, BuildingTypes.School, BuildingTypes.Mint, BuildingTypes.Archive, BuildingTypes.Builder }),
        ("farming", 0x5ccc5c, new[] { BuildingTypes.Farmer, BuildingTypes.ChickenCoop, BuildingTypes.Piggery, BuildingTypes.Shepherd, BuildingTypes.Goatherd, BuildingTypes.Herdsman, BuildingTypes.Apiary, BuildingTypes.Composter }),
        ("industry", 0xd98c40, new[] { BuildingTypes.Potter, BuildingTypes.Smelter, BuildingTypes.Blacksmith, BuildingTypes.Armourer, BuildingTypes.Weaponsmith, BuildingTypes.Sawmill,
            BuildingTypes.Craftsman, BuildingTypes.Tailor, BuildingTypes.Jeweller, BuildingTypes.CharcoalBurner, BuildingTypes.Stonemason, BuildingTypes.Tannery, BuildingTypes.Butcher,
            BuildingTypes.Fletcher, BuildingTypes.Quarry, BuildingTypes.Miner, BuildingTypes.MineshaftEntrance, BuildingTypes.Prospector }),
        ("residential", 0xcc66cc, new[] { BuildingTypes.Residence, BuildingTypes.BoardingHouse }),
        ("markets", 0xe6cc4d, new[] { BuildingTypes.Market, BuildingTypes.Tavern, BuildingTypes.Cook, BuildingTypes.Bakery }),
    };

    /// <summary>Colours for the player's own zones, in turn.</summary>
    static readonly int[] CustomZoneColors = { 0x4dd9d9, 0xe65c5c, 0x9966ff, 0x99cc33, 0xff99cc, 0xb3b3b3 };

    /// <summary>Every building type the Mayor can place, for the zone lists.</summary>
    public static IEnumerable<string> ZoneableTypes() => typeof(BuildingTypes).GetFields()
        .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!)
        .Where(t => t != BuildingTypes.CourierStation && t != BuildingTypes.Healer);

    /// <summary>Gives the colony its five starting zones (unpainted) the first time zones are looked at.</summary>
    public void EnsureStartZones(Colony colony)
    {
        if (colony.PaintedZones.Count > 0) return;
        foreach (var (key, color, types) in StartZones)
            colony.PaintedZones.Add(new PaintedZone { Id = colony.NextZoneId++, Key = key, Color = color, Types = types.ToList() });
        MarkDirty(colony);
    }

    public static string ZoneName(PaintedZone zone) => zone.Name.Length > 0 ? zone.Name : Lang.Get("createacolony:zone-" + zone.Key);

    /// <summary>True once any zone has a painted square.</summary>
    public static bool HasPaintedZones(Colony colony) => colony.PaintedZones.Any(z => z.Cells.Count > 0);

    /// <summary>The painted zones that list this type.</summary>
    static List<PaintedZone> ZonesFor(Colony colony, string type) => colony.PaintedZones.Where(z => z.Cells.Count > 0 && z.Types.Contains(type)).ToList();

    /// <summary>Painted squares by key, with their zone.</summary>
    static Dictionary<long, PaintedZone> CellMap(Colony colony)
    {
        var map = new Dictionary<long, PaintedZone>();
        foreach (var z in colony.PaintedZones) foreach (long c in z.Cells) map[c] = z;
        return map;
    }

    /// <summary>Every square a box covers, with the zone painted there (null for none).</summary>
    static IEnumerable<PaintedZone?> ZonesUnder(Dictionary<long, PaintedZone> cells, Cuboidi box)
    {
        for (int cx = CellCoord(box.X1); cx <= CellCoord(box.X2); cx++)
        for (int cz = CellCoord(box.Z1); cz <= CellCoord(box.Z2); cz++)
            yield return cells.GetValueOrDefault(CellKey(cx, cz));
    }

    /// <summary>
    /// What a building's space may cover: with zones for its type, only their squares (inside) or the land within
    /// ZoneEdgeBlocks of them that no other zone holds (edge). Without, any land no zone holds for other buildings.
    /// </summary>
    Func<Cuboidi, bool> ZoneFilter(Colony colony, string type, bool edge)
    {
        var cells = CellMap(colony);
        var mine = ZonesFor(colony, type);
        if (mine.Count == 0) return box => ZonesUnder(cells, box).All(z => z == null || z.Types.Contains(type));
        if (!edge) return box => ZonesUnder(cells, box).All(z => z != null && z.Types.Contains(type));
        int reach = Math.Max(1, Config.ZoneEdgeBlocks / ZoneCell);
        var near = new HashSet<long>();
        foreach (var z in mine)
        foreach (long c in z.Cells)
        {
            var (cx, cz) = CellOf(c);
            for (int i = -reach; i <= reach; i++)
            for (int j = -reach; j <= reach; j++) near.Add(CellKey(cx + i, cz + j));
        }
        return box =>
        {
            for (int cx = CellCoord(box.X1); cx <= CellCoord(box.X2); cx++)
            for (int cz = CellCoord(box.Z1); cz <= CellCoord(box.Z2); cz++)
            {
                long k = CellKey(cx, cz);
                if (!near.Contains(k)) return false;
                if (cells.GetValueOrDefault(k) is { } other && !other.Types.Contains(type)) return false;
            }
            return true;
        };
    }

    /// <summary>The Mayor's spot search with painted zones; null result means "use the old search".</summary>
    (BlockPos Pos, int Rotation)? FindSpotInPaintedZones(Colony colony, string type, string style, string variant, out bool used)
    {
        used = false;
        if (!Config.PaintedZones || !HasPaintedZones(colony)) return null;
        used = true;
        var mine = ZonesFor(colony, type);
        if (FindSpotFrom(colony, type, style, variant, 0, ZoneFilter(colony, type, edge: false)) is { } inside) return inside;
        if (mine.Count == 0) return null;
        string names = string.Join(", ", mine.Select(ZoneName));
        if (FindSpotFrom(colony, type, style, variant, 0, ZoneFilter(colony, type, edge: true)) is { } outside)
        {
            MayorNote(colony, Lang.Get("createacolony:zone-full-edge", names, TypeName(type)));
            Mod.Logger.Notification("[createacolony] [zones] {0}: the {1} zone is full; the {2} goes just outside its edge", colony.Name, names, TypeName(type));
            return outside;
        }
        MayorNote(colony, Lang.Get("createacolony:zone-full", names, TypeName(type)));
        Mod.Logger.Notification("[createacolony] [zones] {0}: no room for the {1} in or by the {2} zone", colony.Name, TypeName(type), names);
        return null;
    }

    /// <summary>Fields keep to land a farming zone holds, or its edge, once zones are painted; never on another zone's land.</summary>
    bool FieldSpotInPaintedZone(Colony colony, int x, int z)
    {
        if (!Config.PaintedZones || !HasPaintedZones(colony)) return true;
        var cells = CellMap(colony);
        var here = cells.GetValueOrDefault(CellKey(CellCoord(x), CellCoord(z)));
        if (here != null) return here.Types.Contains(BuildingTypes.Farmer);
        var farms = ZonesFor(colony, BuildingTypes.Farmer);
        if (farms.Count == 0) return true;
        int reach = Math.Max(1, Config.ZoneEdgeBlocks / ZoneCell), cx = CellCoord(x), cz = CellCoord(z);
        return farms.Any(f => f.Cells.Any(c => { var (fx, fz) = CellOf(c); return Math.Abs(fx - cx) <= reach && Math.Abs(fz - cz) <= reach; }));
    }

    // ---- Painting, from the Town map (officers) ----------------------------------------------------------------

    /// <summary>
    /// Text "paint|zoneId|x1,z1;x2,z2;..." (cells, 8-block squares; zoneId 0 erases), "types|zoneId|type,type",
    /// "add|name", "rename|zoneId|name", "remove|zoneId", "clear|zoneId". Returns a lang key on failure.
    /// </summary>
    public string? ZoneAction(Colony colony, string text)
    {
        EnsureStartZones(colony);
        var parts = text.Split('|');
        int id = parts.Length > 1 && int.TryParse(parts[1], out int n) ? n : -1;
        var zone = colony.PaintedZones.Find(z => z.Id == id);
        switch (parts[0])
        {
            case "paint" when parts.Length == 3 && (zone != null || id == 0):
            {
                var keys = new List<long>();
                foreach (string cell in parts[2].Split(';', StringSplitOptions.RemoveEmptyEntries).Take(4096))
                {
                    var xz = cell.Split(',');
                    if (xz.Length == 2 && int.TryParse(xz[0], out int cx) && int.TryParse(xz[1], out int cz)) keys.Add(CellKey(cx, cz));
                }
                var set = keys.ToHashSet();
                foreach (var z in colony.PaintedZones) z.Cells.RemoveAll(set.Contains);
                if (zone != null) zone.Cells.AddRange(set);
                break;
            }
            case "types" when parts.Length == 3 && zone != null:
                zone.Types = parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries).Where(t => ZoneableTypes().Contains(t)).Distinct().ToList();
                break;
            case "add" when parts.Length >= 2:
            {
                string name = parts[1].Trim();
                if (name.Length == 0 || name.Length > 30) return "createacolony:bad-name";
                if (colony.PaintedZones.Count >= 16) return "createacolony:zone-too-many";
                int custom = colony.PaintedZones.Count(z => z.Key.Length == 0);
                colony.PaintedZones.Add(new PaintedZone { Id = colony.NextZoneId++, Name = name, Color = CustomZoneColors[custom % CustomZoneColors.Length] });
                break;
            }
            case "rename" when parts.Length == 3 && zone != null:
            {
                string name = parts[2].Trim();
                if (name.Length > 30) return "createacolony:bad-name";
                zone.Name = name;
                break;
            }
            case "remove" when zone != null:
                colony.PaintedZones.Remove(zone);
                break;
            case "clear" when zone != null:
                zone.Cells.Clear();
                break;
            default:
                return "createacolony:zone-bad";
        }
        MarkDirty(colony);
        return null;
    }
}
