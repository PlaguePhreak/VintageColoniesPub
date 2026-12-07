using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.217.5 (test 6.2, bug 67, PlaguePhreak): every work spot the mod picks for a hut (the Potter's clay forming spot, the
/// Craftsman's knapping stone, a pit kiln, a Blacksmith's anvil or forge) is at the hut's floor level, inside or right
/// beside the hut, can be walked to from outside, and is never on a roof. A saved spot that no longer passes is given
/// up (what lies there goes back to the hut) and a new one is picked.
/// </summary>
public partial class ColonyManager
{
    /// <summary>How far above or below the hut block's own level a work spot may be.</summary>
    const int WorkSpotRise = 1;

    /// <summary>True when a worker can stand at the spot and walk out of the hut from there, at the hut's floor level.</summary>
    public bool WorkSpotOk(Colony colony, Building hut, BlockPos spot)
    {
        if (Math.Abs(spot.Y - hut.HutPos.Y) > WorkSpotRise) return false;
        return WalksOut(colony, hut, spot);
    }

    readonly Dictionary<(int, int, int, int), (long Ms, bool Ok)> walksOut = new();

    /// <summary>
    /// A short walk check on the blocks (no pathfinder): from the spot, over ground a settler can stand on, one block up
    /// or down per step, through doors, to 2 blocks outside the hut's space. Worked out again every 30 seconds per spot.
    /// </summary>
    bool WalksOut(Colony colony, Building hut, BlockPos spot)
    {
        long now = sapi.World.ElapsedMilliseconds;
        var key = (hut.BuildingId, spot.X, spot.Y, spot.Z);
        if (walksOut.TryGetValue(key, out var known) && now - known.Ms < 30_000) return known.Ok;
        if (walksOut.Count > 2000) walksOut.Clear();
        bool ok = WalkCheck(hut, spot);
        walksOut[key] = (now, ok);
        return ok;
    }

    bool WalkCheck(Building hut, BlockPos spot)
    {
        var ba = sapi.World.BlockAccessor;
        var box = Footprint(hut);
        int minY = hut.HutPos.Y - 4, maxY = hut.HutPos.Y + 3;
        int reach = Math.Max(Math.Max(box.X2 - box.X1, box.Z2 - box.Z1), 4) + 8;
        bool Outside(int x, int z) => x < box.X1 - 2 || x > box.X2 + 2 || z < box.Z1 - 2 || z > box.Z2 + 2;
        var tmp = new BlockPos(spot.dimension);
        bool Open(int x, int y, int z)
        {
            tmp.Set(x, y, z);
            var block = ba.GetBlock(tmp);
            if (block.Id == 0 || IsDoorLike(block)) return true;
            if (ba.GetBlock(tmp, BlockLayersAccess.Fluid).Id != 0 && block.Replaceable >= 6000) return false;
            var boxes = block.GetCollisionBoxes(ba, tmp);
            return boxes == null || boxes.Length == 0;
        }
        bool Floor(int x, int y, int z)
        {
            tmp.Set(x, y - 1, z);
            var block = ba.GetBlock(tmp);
            if (IsDoorLike(block)) return false;
            var boxes = block.GetCollisionBoxes(ba, tmp);
            return boxes != null && boxes.Length > 0;
        }
        bool Stand(int x, int y, int z) => y >= minY && y <= maxY && Floor(x, y, z) && Open(x, y, z) && Open(x, y + 1, z);

        // The spot itself holds the work block (or will): the walk starts from any open place beside it.
        var queue = new Queue<(int X, int Y, int Z)>();
        var seen = new HashSet<(int, int, int)>();
        foreach (var face in BlockFacing.HORIZONTALS)
            for (int dy = -1; dy <= 1; dy++)
            {
                int x = spot.X + face.Normali.X, y = spot.Y + dy, z = spot.Z + face.Normali.Z;
                if (Stand(x, y, z) && seen.Add((x, y, z))) queue.Enqueue((x, y, z));
            }
        while (queue.Count > 0 && seen.Count < 3000)
        {
            var (cx, cy, cz) = queue.Dequeue();
            if (Outside(cx, cz)) return true;
            foreach (var face in BlockFacing.HORIZONTALS)
            {
                int nx = cx + face.Normali.X, nz = cz + face.Normali.Z;
                if (Math.Abs(nx - spot.X) > reach || Math.Abs(nz - spot.Z) > reach) continue;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = cy + dy;
                    if (seen.Contains((nx, ny, nz)) || !Stand(nx, ny, nz)) continue;
                    // Up a step: room over the head first. Down a step: room for the head going over the edge.
                    if (dy == 1 && !Open(cx, cy + 2, cz)) continue;
                    if (dy == -1 && !Open(nx, cy + 1, nz)) continue;
                    seen.Add((nx, ny, nz));
                    queue.Enqueue((nx, ny, nz));
                }
            }
        }
        return false;
    }

    /// <summary>
    /// 0.217.6 (test 6.2, bug 72): where a worker stands to use a work block that is not on the floor (a Butchering mod
    /// hook on a wall, a table): a floor cell within 2 blocks of it, at the hut's floor level, that it can walk out
    /// from. Null when there is none (the block is out of reach).
    /// </summary>
    public BlockPos? StationStand(Colony colony, Building hut, BlockPos station)
    {
        var ba = sapi.World.BlockAccessor;
        BlockPos? best = null;
        double bestD = double.MaxValue;
        var footprint = Footprint(hut);
        for (int dx = -2; dx <= 2; dx++)
        for (int dz = -2; dz <= 2; dz++)
        for (int dy = -3; dy <= 1; dy++)
        {
            if (dx == 0 && dz == 0 && dy >= -1) continue;
            var pos = station.AddCopy(dx, dy, dz);
            if (Math.Abs(pos.Y - hut.HutPos.Y) > WorkSpotRise) continue;
            if (!Room(ba, pos) || !HasFloor(ba, pos)) continue;
            double d = dx * dx + dz * dz + (dy + 1) * (dy + 1);
            // 0.218.0 (bug 80, PlaguePhreak 08:05): inside the hut's own walls first, so a spot outside wins only when no
            // spot inside will do.
            if (!footprint.Contains(pos.X, pos.Y, pos.Z)) d += 8;
            if (d >= bestD || !WorkSpotOk(colony, hut, pos)) continue;
            // Bug 80: nothing solid between the settler and the hook or table: no working through a wall.
            if (!ClearReach(ba, pos, station)) continue;
            best = pos;
            bestD = d;
        }
        return best;
    }

    /// <summary>
    /// 0.218.0 (bug 80): true when nothing solid stands on the straight line from a settler's chest at this spot to
    /// the middle of the station (the station's own block and the spot itself do not count).
    /// </summary>
    static bool ClearReach(IBlockAccessor ba, BlockPos stand, BlockPos station)
    {
        var from = new Vec3d(stand.X + 0.5, stand.Y + 1.2, stand.Z + 0.5);
        var to = new Vec3d(station.X + 0.5, station.Y + 0.5, station.Z + 0.5);
        double len = from.DistanceTo(to);
        int steps = Math.Max(2, (int)Math.Ceiling(len / 0.2));
        var cell = new BlockPos(station.dimension);
        for (int i = 1; i < steps; i++)
        {
            double t = (double)i / steps;
            double x = from.X + (to.X - from.X) * t, y = from.Y + (to.Y - from.Y) * t, z = from.Z + (to.Z - from.Z) * t;
            cell.Set((int)Math.Floor(x), (int)Math.Floor(y), (int)Math.Floor(z));
            if (cell.Equals(station) || cell.X == stand.X && cell.Z == stand.Z && (cell.Y == stand.Y || cell.Y == stand.Y + 1)) continue;
            var boxes = ba.GetBlock(cell).GetCollisionBoxes(ba, cell);
            if (boxes == null) continue;
            foreach (var box in boxes)
            {
                if (box.Contains(x - cell.X, y - cell.Y, z - cell.Z)) return false;
            }
        }
        return true;
    }

    readonly Dictionary<(string, int), long> lastSpotCheck = new();

    /// <summary>
    /// The hut's saved work spots (clay forming block, knapping stone) checked every 30 seconds: one on a roof, a
    /// ledge or anywhere it cannot be walked to is given up. The clay or stone on it goes back to the hut storage.
    /// </summary>
    public void CheckWorkSpots(Colony colony, Building hut)
    {
        long now = sapi.World.ElapsedMilliseconds;
        var key = (colony.ColonyId, hut.BuildingId);
        if (lastSpotCheck.TryGetValue(key, out long last) && now - last < 30_000) return;
        lastSpotCheck[key] = now;
        var ba = sapi.World.BlockAccessor;
        if (hut.FormPos is { } form && !WorkSpotOk(colony, hut, form))
        {
            if (ba.GetBlockEntity(form) is BlockEntityClayForm clay && clay.SelectedRecipe is { } recipe)
            {
                var tree = new Vintagestory.API.Datastructures.TreeAttribute();
                clay.ToTreeAttributes(tree);
                var material = tree.GetItemstack("baseMaterial");
                material?.ResolveBlockOrItem(sapi.World);
                ba.SetBlock(0, form);
                ba.TriggerNeighbourBlockUpdate(form);
                if (material != null)
                {
                    material.StackSize = ClayCost(recipe);
                    GiveBackToHut(colony, hut, material, form);
                }
            }
            sapi.Logger.Notification($"[createacolony] [workspot] {BuildingName(hut)}: clay forming spot {form} given up (not at floor level or cannot be walked to)");
            hut.FormPos = null;
            MarkDirty(colony);
        }
        if (hut.KnapPos is { } knap && !WorkSpotOk(colony, hut, knap))
        {
            if (ba.GetBlockEntity(knap) is BlockEntityKnappingSurface surface)
            {
                var tree = new Vintagestory.API.Datastructures.TreeAttribute();
                surface.ToTreeAttributes(tree);
                var stone = tree.GetItemstack("baseMaterial");
                stone?.ResolveBlockOrItem(sapi.World);
                ba.SetBlock(0, knap);
                ba.TriggerNeighbourBlockUpdate(knap);
                if (stone != null)
                {
                    stone.StackSize = 1;
                    GiveBackToHut(colony, hut, stone, knap);
                }
            }
            sapi.Logger.Notification($"[createacolony] [workspot] {BuildingName(hut)}: knapping spot {knap} given up (not at floor level or cannot be walked to)");
            hut.KnapPos = null;
            MarkDirty(colony);
        }
    }

    /// <summary>Into the hut storage; what does not fit lands by the hut block.</summary>
    void GiveBackToHut(Colony colony, Building hut, ItemStack stack, BlockPos from)
    {
        foreach (var chest in HutStorage(colony, hut))
        {
            if (stack.StackSize <= 0) return;
            PutItems(chest, stack);
        }
        if (stack.StackSize > 0) sapi.World.SpawnItemEntity(stack, hut.HutPos.ToVec3d().Add(0.5, 1, 0.5));
    }
}
