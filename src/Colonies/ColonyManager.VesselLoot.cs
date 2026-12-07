using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// D2 (PlaguePhreak 6 Dec 09:54): every settler out working breaks cracked vessels (the game's loot vessels) it comes within
/// VesselLootRadius blocks of (8), picks up what falls out and takes it to the Warehouse (the Town Hall before there is
/// one). Only cracked vessels: other ruin loot and digging ruins out stay the Explorer's job. The walk is
/// AiTaskSettlerLoot.
/// </summary>
public partial class ColonyManager
{
    /// <summary>Vessels another settler is on its way to, so two do not go for the same one.</summary>
    public readonly HashSet<BlockPos> VesselsTaken = new();

    /// <summary>The nearest cracked vessel within VesselLootRadius of the settler that it may break, or null.</summary>
    public BlockPos? NearVessel(Colony colony, Vintagestory.API.Common.Entities.Entity settler, System.Func<BlockPos, bool> skip)
    {
        int r = Math.Max(0, Config.VesselLootRadius);
        if (r == 0) return null;
        var ba = sapi.World.BlockAccessor;
        var at = settler.Pos.AsBlockPos;
        var pos = new BlockPos(at.dimension);
        BlockPos? best = null;
        double bestDist = double.MaxValue;
        List<(BlockPos Min, BlockPos Max)>? boxes = null;
        for (int dx = -r; dx <= r; dx++)
        for (int dz = -r; dz <= r; dz++)
        {
            if (dx * dx + dz * dz > r * r) continue;
            for (int dy = -3; dy <= 3; dy++)
            {
                pos.Set(at.X + dx, at.Y + dy, at.Z + dz);
                if (pos.Y < 1 || !IsLootVessel(ba.GetBlock(pos))) continue;
                double dist = dx * dx + dz * dz + dy * dy;
                if (dist >= bestDist || VesselsTaken.Contains(pos) || ruinLeftAlone.Contains(pos) || skip(pos)) continue;
                boxes ??= colony.Buildings.Select(b => BuildingBox(b)).ToList();
                var p = pos;
                if (boxes.Any(b => p.X >= b.Min.X && p.X <= b.Max.X && p.Y >= b.Min.Y && p.Y <= b.Max.Y && p.Z >= b.Min.Z && p.Z <= b.Max.Z)) continue;
                if (!CanWorkAt(colony, pos)) continue;
                best = pos.Copy();
                bestDist = dist;
            }
        }
        return best;
    }

    /// <summary>Breaks the vessel and puts what falls out in the settler's pack. Returns the loot (empty when none), or null if it could not be broken.</summary>
    public List<ItemStack>? BreakVessel(Colony colony, CitizenRecord worker, BlockPos pos)
    {
        var block = sapi.World.BlockAccessor.GetBlock(pos);
        if (!IsLootVessel(block)) return null;
        ItemStack[] drops;
        try
        {
            drops = block.GetDrops(sapi.World, pos, null) ?? Array.Empty<ItemStack>();
        }
        catch (Exception e)
        {
            sapi.Logger.Warning("[createacolony] [loot] Could not take the loot of {0} at {1}, left alone: {2}", block.Code, pos, e.Message);
            ruinLeftAlone.Add(pos.Copy());
            return null;
        }
        BreakQuietly(pos);
        var kept = new List<ItemStack>();
        foreach (var drop in drops.Where(d => d != null && d.StackSize > 0))
        {
            var copy = drop.Clone();
            AddToPack(colony, worker, drop, toolBar: false);
            // What does not fit stays on the ground, where the settler picks it up or a player finds it.
            if (drop.StackSize > 0) sapi.World.SpawnItemEntity(drop, pos.ToVec3d().Add(0.5, 0.5, 0.5));
            copy.StackSize -= drop.StackSize;
            if (copy.StackSize > 0) kept.Add(copy);
        }
        // A ruin for the Explorer to look at (no marker when it already has one nearby).
        AddMarker(colony, null, "landmark-ruins", pos.ToVec3d().Add(0.5, 0.5, 0.5));
        Mod.Logger.Notification("[createacolony] [loot] {0} broke a cracked vessel at {1} and took {2}", worker.Name, pos.ToLocalPosition(sapi), kept.Count == 0 ? "nothing" : StackList(kept));
        Diary(worker, "broke a cracked vessel: " + (kept.Count == 0 ? "nothing in it" : StackList(kept)));
        Tally(worker, "vessels broken");
        MarkDirty(colony);
        return kept;
    }

    /// <summary>Where the loot goes: the nearest Warehouse chest with room, else the Town Hall's storage.</summary>
    public BlockEntityContainer? LootStore(Colony colony, Vec3d from, List<ItemStack> loot)
    {
        var stores = WarehouseContainers(colony).ToList();
        if (stores.Count == 0) stores = CommonStores(colony);
        return stores.Where(c => c.Inventory.Any(s => s.Empty) || loot.Any(l => c.Inventory.Any(s => !s.Empty && s.Itemstack.Collectible == l.Collectible)))
            .OrderBy(c => c.Pos.DistanceSqTo(from.X, from.Y, from.Z)).FirstOrDefault();
    }

    /// <summary>Puts the loot from the settler's pack into the store. Returns how many items went in.</summary>
    public int StoreLoot(Colony colony, CitizenRecord worker, BlockEntityContainer store, List<ItemStack> loot)
    {
        int moved = 0;
        foreach (var l in loot)
        {
            var taken = TakeFromPack(colony, worker, s => s.Collectible == l.Collectible, l.StackSize);
            if (taken == null) continue;
            int put = PutItems(store, taken);
            moved += put;
            if (taken.StackSize > 0) AddToPack(colony, worker, taken, toolBar: false);
        }
        if (moved > 0) Diary(worker, $"put {moved} loot from a cracked vessel in storage at {store.Pos.ToLocalPosition(sapi)}");
        return moved;
    }
}
