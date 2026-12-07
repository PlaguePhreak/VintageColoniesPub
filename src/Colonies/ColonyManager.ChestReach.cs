using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.218.0 (report 08:32, Test 6.2): the Warehouse level 2 has vessels on a raised shelf behind vessels on the floor.
/// Settlers picked a spot on top of the floor vessels (or the roof edge) to reach them, could never get there, and,
/// because the Warehouse is never given up, kept trying: about 25 failed walks, and the sticks and carrots there were
/// never fetched. Now the spot to stand at is never on top of a chest, vessel or basket, and one on the walker's own
/// level wins over a nearer one up high. A chest still not reached twice is left out of the colony's storage for a while.
/// </summary>
public partial class ColonyManager
{
    /// <summary>Where to stand to use a chest: beside it, never on top of storage, on the walker's level when there is one.</summary>
    public Vec3d? ChestStandSpot(Entity entity, BlockPos chest, int radius = 2)
    {
        var ba = sapi.World.BlockAccessor;
        // -3 (0.218.2): a vessel on a shelf 3 above the floor is still reached from the floor, as a player does.
        int[] heights = { 0, -1, 1, -2, 2, -3 };
        Vec3d? best = null;
        double bestScore = double.MaxValue;
        for (int dx = -radius; dx <= radius; dx++)
        for (int dz = -radius; dz <= radius; dz++)
        {
            int ring = Math.Max(Math.Abs(dx), Math.Abs(dz));
            if (ring < 1) continue;
            foreach (int dy in heights)
            {
                var p = chest.AddCopy(dx, dy, dz);
                if (!CanStandAt(entity, p)) continue;
                // Standing on a chest, vessel or basket is no floor (they were the "spot" on the shelf's far side).
                if (ba.GetBlockEntity(p.DownCopy()) is BlockEntityContainer) continue;
                var spot = new Vec3d(p.X + 0.5, p.Y, p.Z + 0.5);
                double score = ring * 3 + Math.Abs(spot.Y - entity.Pos.Y) * 4 + Math.Max(0, dy) * 2 + spot.DistanceTo(entity.Pos.XYZ) * 0.05;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = spot;
                }
                break; // the first free height in this column (own level first) will do
            }
        }
        return best ?? FreeSpotNear(entity, chest, radius, minRadius: 1);
    }

    sealed class ChestMiss
    {
        public int Fails;
        public double UntilHours;
        public double LastFailHours;
    }

    readonly Dictionary<BlockPos, ChestMiss> chestMisses = new();

    /// <summary>A walk to use this chest failed. After ChestFailsBeforeSkip fails it is left out of the colony's storage for ChestSkipHours.</summary>
    public void NoteChestNotReached(Colony? colony, CitizenRecord? who, BlockPos chest)
    {
        if (Config.ChestFailsBeforeSkip <= 0 || sapi.World.BlockAccessor.GetBlockEntity(chest) is not BlockEntityContainer) return;
        if (!chestMisses.TryGetValue(chest, out var miss)) chestMisses[chest.Copy()] = miss = new ChestMiss();
        double now = sapi.World.Calendar.TotalHours;
        if (miss.UntilHours > now) return;
        // Fails far apart (a chest briefly walled in by a build) do not add up.
        if (now - miss.LastFailHours > Math.Max(1, Config.ChestSkipHours)) miss.Fails = 0;
        miss.LastFailHours = now;
        if (++miss.Fails < Config.ChestFailsBeforeSkip) return;
        miss.Fails = 0;
        miss.UntilHours = now + Math.Max(0.5, Config.ChestSkipHours);
        Mod.Logger.Notification("[createacolony] [storage] nobody can reach the {0} at {1} ({2} gave up last): left out of the colony's storage for {3:0.#} h",
            sapi.World.BlockAccessor.GetBlock(chest).GetPlacedBlockName(sapi.World, chest), chest.ToLocalPosition(sapi), who?.Name ?? "a settler", Config.ChestSkipHours);
        if (who != null) Diary(who, $"could not reach the storage at {chest.ToLocalPosition(sapi)}: the colony leaves it alone for a while");
    }

    /// <summary>A walk to this chest arrived: it is reachable after all.</summary>
    public void NoteChestReached(BlockPos chest)
    {
        if (chestMisses.TryGetValue(chest, out var miss)) miss.Fails = 0;
    }

    public bool ChestOutOfReach(BlockPos pos) =>
        chestMisses.Count > 0 && chestMisses.TryGetValue(pos, out var miss) && miss.UntilHours > sapi.World.Calendar.TotalHours;

    /// <summary>For the report's trouble list.</summary>
    public IEnumerable<string> ChestsOutOfReachLines()
    {
        double now = sapi.World.Calendar.TotalHours;
        foreach (var (pos, miss) in chestMisses.Where(kv => kv.Value.UntilHours > now))
            yield return $"Storage at {pos.ToLocalPosition(sapi)} can't be reached by anyone: left out of the colony's storage for {miss.UntilHours - now:0.#} more hours.";
    }
}
