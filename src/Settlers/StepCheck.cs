using System;
using CreateAColony.Colonies;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Essentials;

namespace CreateAColony.Settlers;

/// <summary>
/// Keeps the game's pathfinder from planning steps a settler cannot climb. When it checks a step up onto a
/// block, it only looks for head room on top and never compares the height of the step with how high the
/// walker can step. So it plans paths over fences, walls and other blocks taller than a full block (1.5
/// blocks for a fence), and the settler then walks into them and stays there. While it plans for a settler
/// (DoorPathing knows when), a step up that rises more than the settler's step height is refused.
///
/// It also never checks head room where the step starts: it checks that the settler fits standing on top of
/// the block, but not that it can rise there from where it stands. A block hanging at head height over the
/// spot before a step (a low roof edge, a floating block, a beam) stops the climb, and the settler walked into
/// it over and over. A step up is refused unless the settler's whole body fits at the new height over the
/// spot it starts from and halfway across.
///
/// Drops are limited too: a path may walk down at most MaxDropHeight blocks (2) at a time, where the game allows 4.
/// </summary>
public static class StepCheck
{
    /// <summary>A little room for blocks whose top is a hair above a whole number.</summary>
    const double Tolerance = 0.05;

    /// <summary>Config MaxDropHeight: deeper drops are refused. Set once on the main thread when the server starts.</summary>
    static int maxDrop = 2;

    [ThreadStatic] static BlockPos? tmpPos;
    [ThreadStatic] static Vec3d? tmpVec;
    [ThreadStatic] static CollisionTester? collisionTester;

    public static void Init(ColonyConfig config)
    {
        maxDrop = Math.Max(1, config.MaxDropHeight);
        avoidFire = config.SettlersAvoidFire;
        caveDepth = Math.Max(0, config.SurfaceWalkCaveDepth);
    }

    /// <summary>
    /// 0.216.0 (test 6, bug 35, PlaguePhreak): a walk from the surface to the surface never goes this many blocks or more under
    /// the ground (a cave mouth, a hole): Wilda chased animals across a cave mouth and fell in twice. 0 = off.
    /// </summary>
    static int caveDepth = 3;
    [ThreadStatic] static int planStartX, planStartY, planStartZ, planEndX, planEndY, planEndZ;
    /// <summary>0 not worked out yet for this plan, 1 surface walk, 2 not.</summary>
    [ThreadStatic] static int surfaceWalk;

    /// <summary>
    /// Test 7 bug 3: steps this mod refused in the current plan (too deep a drop, a cave step on a surface walk, too high
    /// a step, no head room), so a failed walk can say whether our own rules stopped it.
    /// </summary>
    [ThreadStatic] public static int RefusedDrop, RefusedCave, RefusedHigh, RefusedHead, RefusedFire;

    /// <summary>Test 9 bug 17 (PlaguePhreak 14:37): fires, lit fire pits and pit kilns, and the cells beside them, are no-walk.</summary>
    static bool avoidFire = true;

    /// <summary>A block that burns a settler standing in or right beside it.</summary>
    static bool IsHot(Block b)
    {
        string? path = b.Code?.Path;
        if (path == null || b.Id == 0) return false;
        return path == "fire" || path.StartsWith("fire-") || path.StartsWith("firepit-lit") || path.StartsWith("pitkiln") || path.StartsWith("burning");
    }

    /// <summary>A pit kiln that is burning (Test 9.1 bug 28).</summary>
    static bool LitKiln(IBlockAccessor ba, BlockPos pos, Block b) =>
        b.Code?.Path.StartsWith("pitkiln") == true && ba.GetBlockEntity(pos) is Vintagestory.GameContent.BlockEntityPitKiln { Lit: true };

    /// <summary>
    /// True when the cell, the floor under it, or a cell beside it (floor, feet and head level) is hot. Test 9.1 bug 28:
    /// a lit pit kiln and its fire (one block up, at head height beside it) count too, and the ring round them is
    /// no-walk even as the walk's goal; an unlit pit kiln only on its own cell, so the Potter can load it.
    /// </summary>
    static bool NearFire(IBlockAccessor ba, BlockPos pos, int x, int y, int z)
    {
        if (IsHot(ba.GetBlock(pos.Set(x, y, z))) || IsHot(ba.GetBlock(pos.Set(x, y - 1, z)))) return true;
        bool goal = x == planEndX && y == planEndY && z == planEndZ;
        for (int dx = -1; dx <= 1; dx++)
        for (int dz = -1; dz <= 1; dz++)
        for (int dy = -1; dy <= 1; dy++)
        {
            if (dx == 0 && dz == 0) continue;
            pos.Set(x + dx, y + dy, z + dz);
            var near = ba.GetBlock(pos);
            if (!IsHot(near)) continue;
            bool kiln = near.Code?.Path.StartsWith("pitkiln") == true;
            if (kiln && !LitKiln(ba, pos, near)) continue;
            // Open fire beside the goal used to be let through for a Potter at a kiln; never for a lit one or its fire.
            if (goal && !kiln && near.Code?.Path != "fire" && dy != 1) continue;
            return true;
        }
        return false;
    }

    /// <summary>The refusals of the plan just finished, in words, or null when there were none.</summary>
    public static string? RefusalText()
    {
        if (RefusedDrop + RefusedCave + RefusedHigh + RefusedHead + RefusedFire == 0) return null;
        return $"our step rules refused {RefusedDrop} deep drops, {RefusedCave} cave steps, {RefusedHigh} high steps, {RefusedHead} steps with no head room, {RefusedFire} steps by a fire";
    }

    /// <summary>Called as the pathfinder starts a plan (DoorPathing.PlanStart).</summary>
    public static void NewPlan(BlockPos? start, BlockPos? end)
    {
        RefusedDrop = RefusedCave = RefusedHigh = RefusedHead = RefusedFire = 0;
        surfaceWalk = start == null || end == null ? 2 : 0;
        if (start == null || end == null) return;
        planStartX = start.X; planStartY = start.Y; planStartZ = start.Z;
        planEndX = end.X; planEndY = end.Y; planEndZ = end.Z;
    }

    static bool SurfaceWalk(IBlockAccessor ba)
    {
        if (surfaceWalk == 0)
        {
            bool onTop(int x, int y, int z) => y >= ba.GetTerrainMapheightAt(new BlockPos(x, 0, z)) - 1;
            surfaceWalk = caveDepth > 0 && onTop(planStartX, planStartY, planStartZ) && onTop(planEndX, planEndY, planEndZ) ? 1 : 2;
        }
        return surfaceWalk == 1;
    }

    public static void Patch(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(AStar), "traversable") ?? throw new MissingMethodException(nameof(AStar), "traversable"),
            prefix: new HarmonyMethod(typeof(StepCheck), nameof(Before)),
            postfix: new HarmonyMethod(typeof(StepCheck), nameof(After)));
    }

    /// <summary>Remembers the height the pathfinder starts the step at; it moves node up or down while it checks.</summary>
    static void Before(PathNode node, out int __state) => __state = node.Y;

    static void After(AStar __instance, PathNode node, float stepHeight, Cuboidf entityCollBox, Cardinal fromDir, int __state, ref bool __result)
    {
        if (!__result || !DoorPathing.Planning) return;
        // node only ends up lower when the pathfinder walked off an edge; it goes down by the blocks fallen.
        // The game lets creatures drop 4 blocks, deep enough that settlers walked into holes and pits.
        if (__state - node.Y > maxDrop)
        {
            RefusedDrop++;
            __result = false;
            return;
        }
        // Bug 35: on a walk from the surface to the surface, no step down into a cave mouth or hole.
        if (node.Y < __state && PathBlocks.blockAccess?.Invoke(__instance) is { } cba && SurfaceWalk(cba)
            && node.Y <= cba.GetTerrainMapheightAt(new BlockPos(node.X, 0, node.Z)) + 1 - caveDepth)
        {
            RefusedCave++;
            __result = false;
            return;
        }
        // Test 9 bug 17: never through or right beside a fire or a firing kiln.
        if (avoidFire && PathBlocks.blockAccess?.Invoke(__instance) is { } fba)
        {
            var fpos = tmpPos ??= new BlockPos(0);
            fpos.dimension = node.dimension;
            if (NearFire(fba, fpos, node.X, node.Y, node.Z))
            {
                RefusedFire++;
                __result = false;
                return;
            }
        }
        // node only ends up higher when the pathfinder stepped up onto the block in front.
        if (node.Y <= __state || PathBlocks.blockAccess == null) return;
        var ba = PathBlocks.blockAccess(__instance);
        if (ba == null) return;
        var pos = tmpPos ??= new BlockPos(0);
        pos.dimension = node.dimension;

        double top = Top(ba, pos.Set(node.X, __state, node.Z));
        if (top <= 0) return;
        double from = Floor(ba, pos, node.X - fromDir.Normali.X, __state, node.Z - fromDir.Normali.Z);
        if (__state + top - from > stepHeight + Tolerance)
        {
            RefusedHigh++;
            __result = false;
            return;
        }

        // Head room for the climb: the body at the new height, over the spot it starts from and halfway across.
        var tester = collisionTester ??= new CollisionTester();
        var at = tmpVec ??= new Vec3d();
        double x = node.X - fromDir.Normali.X + __instance.centerOffsetX, z = node.Z - fromDir.Normali.Z + __instance.centerOffsetZ;
        double y = __state + top + Tolerance;
        if (tester.IsColliding(ba, entityCollBox, at.Set(x, y, z), false)
            || tester.IsColliding(ba, entityCollBox, at.Set(x + fromDir.Normali.X * 0.5, y, z + fromDir.Normali.Z * 0.5), false))
        {
            RefusedHead++;
            __result = false;
        }
    }

    /// <summary>
    /// Where the feet are when standing in the cell at x, y, z: on a low block in the cell (a slab, a path), else
    /// on the block below. Unknown floors (water) count as the bottom of the cell, which lets the step through.
    /// </summary>
    static double Floor(IBlockAccessor ba, BlockPos pos, int x, int y, int z)
    {
        double inCell = Top(ba, pos.Set(x, y, z));
        if (inCell > 0 && inCell < 1) return y + inCell;
        double below = Top(ba, pos.Set(x, y - 1, z));
        return below > 0 ? y - 1 + below : y;
    }

    /// <summary>The top of the block's collision boxes, relative to its own cell; 0 when it has none.</summary>
    static double Top(IBlockAccessor ba, BlockPos pos)
    {
        var boxes = ba.GetBlock(pos, BlockLayersAccess.Solid).GetCollisionBoxes(ba, pos);
        if (boxes == null) return 0;
        double top = 0;
        foreach (var box in boxes)
        {
            if (box != null) top = Math.Max(top, box.Y2);
        }
        return top;
    }
}
