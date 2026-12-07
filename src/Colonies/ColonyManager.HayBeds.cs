using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// Test 9 design D2 (PlaguePhreak 16:10, answers Q1-Q3): settlers sleep in Residences, not at the Town Hall. The Craftsman
/// makes hay beds for settlers with no Residence bed, right after tool requests; the Mayor puts each one down on a
/// free floor spot inside a built Residence; auto housing then moves the household in (a family together). Town Hall
/// beds stay as spares.
/// </summary>
public partial class ColonyManager
{
    static bool IsHayBedKey(string key) => key.Contains("bed-hay");

    public bool MakesHayBeds(Building hut) => Config.CraftsmanMakesHayBeds && hut.Type == BuildingTypes.Craftsman;

    /// <summary>Settlers with no bed in a Residence, less free Residence beds. Capped at HayBedsMax.</summary>
    public int ResidenceBedsShort(Colony colony)
    {
        var boxes = ResidenceBoxes(colony);
        var homes = boxes.Where(h => h.B.Level >= 1 && !h.B.Removing && !h.B.HasWorkOrder && h.B.TakesAutoResidents).ToList();
        if (homes.Count == 0) return 0;
        int without = colony.Citizens.Count(c => c.Alive && !c.Visitor && !c.IsChild && (c.HomeBedPos == null || ResidenceAt(colony, c.HomeBedPos, boxes) == null));
        if (without == 0) return 0;
        var taken = BedsTaken(colony);
        int free = BedList(colony).Where(kv => ResidenceAt(colony, kv.Key, homes) != null).Sum(kv => Math.Max(0, kv.Value - taken.GetValueOrDefault(kv.Key)));
        return Math.Clamp(without - free, 0, Math.Max(0, Config.HayBedsMax));
    }

    /// <summary>How many hay beds the Craftsman should make now (the stock in storage is taken off by the caller).</summary>
    int HayBedWant(Colony colony, Building hut, string key)
    {
        if (!MakesHayBeds(hut) || !IsHayBedKey(key)) return 0;
        // Only the first hay bed kind, so two kinds don't both count the same need.
        var first = HutRecipeKinds(colony, hut.Type).FirstOrDefault(k => IsHayBedKey(k.Key));
        if (first == null || first.Key != key) return 0;
        return ResidenceBedsShort(colony);
    }

    /// <summary>
    /// Puts one bed from the colony's storage down inside a built Residence, feet on the spot and head one block on,
    /// as a player would. The Residence with most free beds goes first, so a family's beds end up together.
    /// </summary>
    bool PlaceResidenceBed(Colony colony, CitizenRecord mayor)
    {
        if (!Config.CraftsmanMakesHayBeds) return false;
        var stores = HutBlockStores(colony).Concat(colony.Buildings.Where(b => b.Type == BuildingTypes.Craftsman).SelectMany(b => HutStorage(colony, b))).Distinct().ToList();
        var chest = stores.FirstOrDefault(c => c.Inventory.Any(sl => !sl.Empty && sl.Itemstack.Block is BlockBed));
        if (chest == null) return false;
        var sample = chest.Inventory.First(sl => !sl.Empty && sl.Itemstack.Block is BlockBed).Itemstack.Block!;
        var boxes = ResidenceBoxes(colony);
        var homes = boxes.Where(h => h.B.Type == BuildingTypes.Residence && h.B.Level >= 1 && !h.B.Removing && !h.B.HasWorkOrder && h.B.TakesAutoResidents).ToList();
        if (homes.Count == 0) return false;
        var taken = BedsTaken(colony);
        var beds = BedList(colony);
        int FreeIn((Building B, BlockPos Min, BlockPos Max) h) => beds.Where(kv => InBox(kv.Key, h.Min, h.Max)).Sum(kv => Math.Max(0, kv.Value - taken.GetValueOrDefault(kv.Key)));
        var th = colony.TownHallPos;
        var ba = sapi.World.BlockAccessor;
        foreach (var h in homes.OrderByDescending(FreeIn).ThenBy(h => h.B.HutPos.DistanceSqTo(th.X, th.Y, th.Z)))
        {
            for (int y = h.Min.Y; y <= h.Max.Y; y++)
            for (int x = h.Min.X + 1; x < h.Max.X; x++)
            for (int z = h.Min.Z + 1; z < h.Max.Z; z++)
            foreach (var facing in BlockFacing.HORIZONTALS)
            {
                var feetPos = new BlockPos(x, y, z);
                var headPos = feetPos.AddCopy(facing);
                if (!InBox(headPos, new BlockPos(h.Min.X + 1, h.Min.Y, h.Min.Z + 1), new BlockPos(h.Max.X - 1, h.Max.Y, h.Max.Z - 1))) continue;
                if (!InsideBedSpot(ba, feetPos) || !InsideBedSpot(ba, headPos)) continue;
                var feet = sapi.World.GetBlock(sample.CodeWithVariants(new[] { "part", "side" }, new[] { "feet", facing.Opposite.Code }));
                var head = sapi.World.GetBlock(sample.CodeWithVariants(new[] { "part", "side" }, new[] { "head", facing.Opposite.Code }));
                if (feet == null || head == null || feet.Id == 0 || head.Id == 0) return false;
                if (TakeItems(new[] { chest }, st => st.Block is BlockBed && st.Block.FirstCodePart(1) == sample.FirstCodePart(1), 1) == null) return false;
                ba.SetBlock(feet.BlockId, feetPos);
                ba.SetBlock(head.BlockId, headPos);
                Mod.Logger.Notification("[createacolony] [beds] {0} put a bed in the {1}, feet at {2}, head at {3}", mayor.Name, BuildingName(h.B), feetPos, headPos);
                LogEvent(colony, "event-mayor-placed", mayor.Name, sample.GetPlacedBlockName(sapi.World, feetPos), Lang.Get("createacolony:mayor-why-residence-bed", BuildingName(h.B)));
                return true;
            }
        }
        return false;
    }

    /// <summary>Air with head room and a solid floor, not in front of a door, ladder or station, so no way in is blocked.</summary>
    bool InsideBedSpot(IBlockAccessor ba, BlockPos pos)
    {
        var here = ba.GetBlock(pos);
        if (here.Id != 0 && here.Replaceable < 6000 || here.IsLiquid()) return false;
        var up = ba.GetBlock(pos.UpCopy());
        if (up.Id != 0 && up.Replaceable < 6000) return false;
        if (!ba.GetBlock(pos.DownCopy()).SideSolid[BlockFacing.UP.Index]) return false;
        // Indoors: a roof within 6 blocks above, so a bed never goes in a yard or garden.
        bool roofed = false;
        for (int dy = 2; dy <= 6 && !roofed; dy++) roofed = ba.GetBlock(pos.UpCopy(dy)).Id != 0 && ba.GetBlock(pos.UpCopy(dy)).Replaceable < 6000;
        if (!roofed) return false;
        foreach (var f in BlockFacing.HORIZONTALS)
        {
            foreach (var n in new[] { pos.AddCopy(f), pos.AddCopy(f).Up() })
            {
                var path = ba.GetBlock(n).Code?.Path ?? "";
                if (path.Contains("door") || path.Contains("ladder") || path.Contains("gate") || path.Contains("workstation") || path.StartsWith("hut-")) return false;
            }
        }
        return true;
    }
}
