using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// B1.0.5 (Test 10 bug 7, PlaguePhreak 7 Dec): a Farmer with no seeds anywhere in the colony goes out like a Gatherer and
/// picks fully grown wild crops for their seeds, then sows them on its fields. Wild crops within FarmerWildCropRadius of
/// the Farmer's Hut, nearest first, on land the colony may work and not beside its buildings.
/// </summary>
public partial class ColonyManager
{
    /// <summary>True when the colony has no seeds at all: none in any chest, none with any settler.</summary>
    public bool ColonyOutOfSeeds(Colony colony) => !ColonyHasSeeds(colony);

    /// <summary>The nearest fully grown wild crop to pick for seeds, or null.</summary>
    public BlockPos? WildCropForSeeds(Colony colony, Building hut, Vec3d from, System.Func<BlockPos, bool> skip)
    {
        if (Config.FarmerWildCropRadius <= 0) return null;
        var ba = sapi.World.BlockAccessor;
        var scanner = Scanner(hut, "wildcrops", ScanWildCrops, Config.FarmerWildCropRadius);
        BlockPos? best = null;
        double bestDist = double.MaxValue;
        foreach (var pos in scanner.Found.Keys.ToList())
        {
            bool grown;
            if (ba.GetChunkAtBlockPos(pos) == null) grown = scanner.Found[pos];
            else
            {
                var block = ba.GetBlock(pos);
                if (!IsWildCrop(block, pos))
                {
                    scanner.Found.Remove(pos);
                    continue;
                }
                grown = scanner.Found[pos] = IsFullyGrown((BlockCrop)block);
            }
            if (!grown || skip(pos) || !CanWorkAt(colony, pos) || NearBuilding(colony, pos)) continue;
            double d = pos.DistanceSqTo(from.X, from.Y, from.Z);
            if (d < bestDist)
            {
                bestDist = d;
                best = pos;
            }
        }
        return best;
    }

    /// <summary>Picks a fully grown wild crop into the farmer's pack (its seeds and the crop), as a Gatherer does. False when it is gone.</summary>
    public bool PickWildCrop(Colony colony, Building hut, CitizenRecord worker, BlockPos pos)
    {
        var ba = sapi.World.BlockAccessor;
        var block = ba.GetBlock(pos);
        if (!IsWildCrop(block, pos) || !IsFullyGrown((BlockCrop)block) || !CanWorkAt(colony, pos)) return false;
        var drops = DropsOf(block, pos);
        long brokeAt = sapi.World.ElapsedMilliseconds;
        BreakQuietly(pos);
        if (block.Sounds?.Break != null) sapi.World.PlaySoundAt(block.Sounds.Break, pos, 0);
        ForgetPickedCrops(colony, pos);
        StoreHarvest(colony, hut, worker, drops, pos);
        PickUpDropsNear(colony, hut, worker, pos, brokeAt - 500);
        Diary(worker, $"picked a wild {block.GetPlacedBlockName(sapi.World, pos)} for its seeds");
        Mod.Logger.Notification("[createacolony] [farming] {0}: {1} picked a wild crop at {2} for seeds (the colony had none)", colony.Name, worker.Name, pos.ToLocalPosition(sapi));
        MarkDirty(colony);
        return true;
    }

    /// <summary>Notes every wild crop on the ground of a chunk column, and whether it is fully grown.</summary>
    void ScanWildCrops(int chunkX, int chunkZ, AreaScanner scanner)
    {
        var ba = sapi.World.BlockAccessor;
        int size = GlobalConstants.ChunkSize;
        var pos = new BlockPos(0);
        for (int x = 0; x < size; x++)
        for (int z = 0; z < size; z++)
        {
            int wx = chunkX * size + x, wz = chunkZ * size + z;
            if (!scanner.InRange(wx, wz)) continue;
            pos.Set(wx, 0, wz);
            int top = ba.GetTerrainMapheightAt(pos);
            for (int y = top - 2; y <= top + 2; y++)
            {
                pos.Y = y;
                var found = ba.GetBlock(pos);
                if (IsWildCrop(found, pos)) scanner.Found[pos.Copy()] = IsFullyGrown((BlockCrop)found);
            }
        }
    }
}
