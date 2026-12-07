using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// Primitive Survival support (0.224.0, Test 10 D4, PlaguePhreak 05:32). Only does anything with the mod (primitivesurvival)
/// loaded; no code of the mod is referenced, its blocks are worked through the game's own containers.
/// - Hunter: snares and deadfalls among its traps, 60 to 100 blocks out; a tripped one is set and baited again.
/// - Fisher: keeps PsFisherTraps (4) fish baskets and weir traps out in the water near its hut, empties and baits them.
/// - Cook (the Hunter until a Cook works): cuts spare raw meat and fish into jerky, which cures on its own.
/// - Farmer: with no water near a field, digs a furrow (the mod's furrowed land carries water) from the nearest water
///   up to PsFurrowMax (32) blocks away, a block at a time while working there.
/// - The living dead are never fought: everyone heads indoors while one is near. Snakes: settlers keep 5 blocks away
///   and only fight one when cornered; never hunted. Crabs are prey like any animal.
/// - The Craftsman makes cordage, snares, deadfalls and fish baskets; the Potter irrigation vessels (config lists).
/// Left for the player: spikes, trotlines (hung from a tree limb), mining bombs, rafts, the smoker.
/// </summary>
public partial class ColonyManager
{
    public const string PsDomain = "primitivesurvival";
    public const string PsSnareCode = "primitivesurvival:snare-set-north";
    public const string PsFishBasketCode = "primitivesurvival:fishbasket-north";

    bool? psLoaded;
    public bool PsLoaded => psLoaded ??= sapi.ModLoader.IsModEnabled(PsDomain);

    // ---- Hunter: snares and deadfalls ----------------------------------------------------------------------------

    /// <summary>A snare or deadfall, set or tripped.</summary>
    public static bool IsPsLandTrap(Block? block) => block?.Code?.Domain == PsDomain && block.Code.Path is { } p && (p.StartsWith("snare-") || p.StartsWith("deadfall-"));

    /// <summary>The "set" form of a snare or deadfall.</summary>
    Block PsSetVariant(Block block)
    {
        if (!IsPsLandTrap(block) || !block.Code.Path.Contains("tripped")) return block;
        return sapi.World.GetBlock(new AssetLocation(PsDomain, block.Code.Path.Replace("tripped", "set"))) ?? block;
    }

    /// <summary>A tripped snare or deadfall is set again, and an unbaited one gets bait from the hunter's pack.</summary>
    TrapVisit TendPsLandTrap(Colony colony, Building hut, CitizenRecord hunter, BlockPos pos)
    {
        var ba = sapi.World.BlockAccessor;
        var block = ba.GetBlock(pos);
        var result = TrapVisit.Nothing;
        if (block.Code.Path.Contains("tripped"))
        {
            var set = PsSetVariant(block);
            if (set.Id != block.Id)
            {
                ba.ExchangeBlock(set.BlockId, pos);
                ba.MarkBlockDirty(pos);
                result = TrapVisit.Caught;
                AddStat(hut, "trap-reset");
            }
        }
        if (ba.GetBlockEntity(pos) is BlockEntityContainer be && be.Inventory.Count > 0 && be.Inventory[0].Empty)
        {
            var bait = TakeFromPack(colony, hunter, s => IsTrapBait(s), 1);
            if (bait == null) return result == TrapVisit.Caught ? result : TrapVisit.NoBait;
            be.Inventory[0].Itemstack = bait;
            be.Inventory[0].MarkDirty();
            be.MarkDirty(true);
            if (result == TrapVisit.Nothing) result = TrapVisit.Rebaited;
        }
        return result;
    }

    // ---- Fisher: fish baskets and weir traps ------------------------------------------------------------------

    public static bool IsPsFishTrap(Block? block) => block?.Code?.Domain == PsDomain && block.Code.Path is { } p && (p.StartsWith("fishbasket-") || p.StartsWith("weirtrap-"));
    public static bool IsPsFishTrapItem(ItemStack? s) => IsPsFishTrap(s?.Block);

    /// <summary>The Fisher's Hut's traps still standing (Building.Traps); gone ones (in loaded land) are forgotten.</summary>
    public List<BlockPos> FisherTraps(Colony colony, Building hut)
    {
        var ba = sapi.World.BlockAccessor;
        int before = hut.Traps.Count;
        hut.Traps.RemoveAll(p => ba.GetChunkAtBlockPos(p) != null && !IsPsFishTrap(ba.GetBlock(p)));
        if (hut.Traps.Count != before) MarkDirty(colony);
        return hut.Traps;
    }

    public int FisherTrapsWanted(Building hut) => PsLoaded && hut.Type == BuildingTypes.Fisher ? Math.Max(0, Config.PsFisherTraps) : 0;

    /// <summary>Asks the Craftsman for fish baskets while the hut has fewer than it keeps out.</summary>
    public void EnsureFisherTrapRequest(Colony colony, Building hut, CitizenRecord fisher, List<BlockEntityContainer> storage)
    {
        int have = hut.Traps.Count + CountItems(storage, IsPsFishTrapItem) + PackCount(fisher, IsPsFishTrapItem);
        int missing = FisherTrapsWanted(hut) - have;
        if (missing > 0 && sapi.World.GetBlock(new AssetLocation(PsFishBasketCode)) != null) EnsureCraftRequest(colony, hut, PsFishBasketCode, missing);
    }

    /// <summary>
    /// Water for a new fish trap: a water block near the hut's fishing spots with water on all four sides, nothing
    /// solid in it, and no other trap within 4 blocks. Null when none.
    /// </summary>
    public BlockPos? FishTrapSpot(Colony colony, Building hut)
    {
        var ba = sapi.World.BlockAccessor;
        bool Water(BlockPos p) => ba.GetBlock(p, BlockLayersAccess.Fluid).Code?.Path.Contains("water") == true;
        foreach (var spot in FishingSpots(hut))
        {
            for (int dx = -3; dx <= 3; dx++)
            for (int dz = -3; dz <= 3; dz++)
            {
                var p = spot.Water.AddCopy(dx, 0, dz);
                if (!Water(p) || ba.GetBlock(p).Id != 0 && ba.GetBlock(p).Replaceable < 6000) continue;
                if (!BlockFacing.HORIZONTALS.All(f => Water(p.AddCopy(f)))) continue;
                if (hut.Traps.Any(t => t.DistanceTo(p) < 4) || !CanWorkAt(colony, p)) continue;
                return p;
            }
        }
        return null;
    }

    /// <summary>Puts a fish trap from the fisher's pack into the water.</summary>
    public bool PlaceFishTrap(Colony colony, Building hut, CitizenRecord fisher, BlockPos pos)
    {
        var item = TakeFromPack(colony, fisher, IsPsFishTrapItem, 1);
        if (item?.Block == null) return false;
        var ba = sapi.World.BlockAccessor;
        ba.SetBlock(item.Block.BlockId, pos);
        if (!IsPsFishTrap(ba.GetBlock(pos)))
        {
            AddToPack(colony, fisher, item);
            return false;
        }
        hut.Traps.Add(pos.Copy());
        AddStat(hut, "trap-set");
        Mod.Logger.Notification("[createacolony] [fishtrap] {0}: {1} set a {2} at {3}", colony.Name, fisher.Name, item.Block.Code.Path, pos.ToLocalPosition(sapi));
        MarkDirty(colony);
        return true;
    }

    /// <summary>
    /// Empties a fish trap: each caught fish becomes raw fish in the fisher's pack (the mod's caught fish, as the
    /// player gets them); a fish basket with no bait gets bait from the pack. Returns how many were taken.
    /// </summary>
    public int TendFishTrap(Colony colony, Building hut, CitizenRecord fisher, BlockPos pos)
    {
        var ba = sapi.World.BlockAccessor;
        var block = ba.GetBlock(pos);
        if (!IsPsFishTrap(block) || ba.GetBlockEntity(pos) is not BlockEntityContainer be) return 0;
        bool basket = block.Code.Path.StartsWith("fishbasket");
        int got = 0;
        for (int i = basket ? 1 : 0; i < be.Inventory.Count; i++)
        {
            var slot = be.Inventory[i];
            if (slot.Empty) continue;
            var stack = slot.Itemstack;
            ItemStack take = stack.Collectible.Code.Path.Contains("waterfish") && sapi.World.GetItem(new AssetLocation("game:fish-raw")) is { } fish
                ? new ItemStack(fish, Math.Max(1, Config.PsFishPerCatch)) : stack.Clone();
            slot.Itemstack = null;
            slot.MarkDirty();
            got += take.StackSize;
            AddToPack(colony, fisher, take, toolBar: false);
            if (take.StackSize > 0) StoreMade(colony, hut, fisher, take, pos);
        }
        if (basket && be.Inventory.Count > 0 && be.Inventory[0].Empty && TakeFromPack(colony, fisher, s => IsFishBait(s) || IsTrapBait(s), 1) is { } bait)
        {
            be.Inventory[0].Itemstack = bait;
            be.Inventory[0].MarkDirty();
        }
        be.MarkDirty(true);
        if (got > 0)
        {
            AddStat(hut, "fish", got);
            Mod.Logger.Notification("[createacolony] [fishtrap] {0}: {1} took {2} from the trap at {3}", colony.Name, fisher.Name, got, pos.ToLocalPosition(sapi));
        }
        MarkDirty(colony);
        return got;
    }

    readonly Dictionary<BlockPos, double> fishTrapVisited = new();

    /// <summary>The fisher's next trap to look at: one not seen for PsTrapVisitHours game hours.</summary>
    public BlockPos? FishTrapDue(Colony colony, Building hut)
    {
        double now = sapi.World.Calendar.TotalHours;
        return FisherTraps(colony, hut).FirstOrDefault(p => now - fishTrapVisited.GetValueOrDefault(p, double.MinValue) >= Config.PsTrapVisitHours);
    }

    public void NoteFishTrapVisited(BlockPos pos) => fishTrapVisited[pos.Copy()] = sapi.World.Calendar.TotalHours;

    // ---- Jerky: the Cook (or the Hunter before there is one) ------------------------------------------------------

    readonly Dictionary<int, long> lastJerkyMs = new();

    /// <summary>
    /// Each minute: a Cook's Hut (or, with no Cook at work, a Hunter's Hut) holding more than PsJerkyAboveRaw raw meat
    /// or fish, with a knife at hand, cuts one piece into jerky (4 from red or bush meat, 4 per fish), which cures by
    /// itself in storage.
    /// </summary>
    void TickJerky(Colony colony)
    {
        if (!PsLoaded || !Config.PsMakesJerky) return;
        bool cookWorks = colony.Buildings.Any(b => b.Type == BuildingTypes.Cook && WorkerAt(colony, b, Jobs.Cook) != null);
        long ms = sapi.World.ElapsedMilliseconds;
        foreach (var hut in colony.Buildings.Where(b => b.Type == (cookWorks ? BuildingTypes.Cook : BuildingTypes.Hunter)))
        {
            if (lastJerkyMs.TryGetValue(hut.BuildingId, out long last) && ms - last < 60_000) continue;
            lastJerkyMs[hut.BuildingId] = ms;
            var worker = WorkerAt(colony, hut, cookWorks ? Jobs.Cook : Jobs.Hunter);
            if (worker == null || !PackItems(worker).Concat(ToolBarItems(worker).OfType<ItemStack>()).Any(IsKnife) && CountItems(HutStorage(colony, hut), IsKnife) == 0) continue;
            var storage = HutStorage(colony, hut).ToList();
            foreach (var (raw, jerky) in new[] { ("redmeat-raw", "jerky-redmeat-raw"), ("bushmeat-raw", "jerky-bushmeat-raw"), ("fish-raw", "jerky-fish-raw") })
            {
                bool Raw(ItemStack s) => s.Collectible.Code.Domain == "game" && s.Collectible.Code.Path == raw;
                if (CountItems(storage, Raw) <= Math.Max(0, Config.PsJerkyAboveRaw)) continue;
                if (sapi.World.GetItem(new AssetLocation(PsDomain, jerky)) is not { } jerkyItem) continue;
                if (TakeItems(storage, Raw, 1) is not { StackSize: > 0 }) continue;
                var made = new ItemStack(jerkyItem, 4);
                StoreMade(colony, hut, worker, made, hut.HutPos);
                AddStat(hut, "jerky", 4);
                Mod.Logger.Notification("[createacolony] [jerky] {0}: {1} cut 1 {2} into 4 jerky", colony.Name, worker.Name, raw);
                break;
            }
        }
    }

    // ---- Farmer: furrows from water -------------------------------------------------------------------------------

    readonly Dictionary<int, long> lastFurrowMs = new();

    /// <summary>
    /// Every 20 seconds per field: a field with no water within FarmerWaterRadius and water within PsFurrowMax blocks
    /// gets the next block of a furrow (furrowed land) dug on the straight line from the water to it, while the
    /// field's farmer works within 24 blocks of that block.
    /// </summary>
    void TickFurrows(Colony colony)
    {
        if (!PsLoaded || !Config.PsFarmerFurrows) return;
        long ms = sapi.World.ElapsedMilliseconds;
        var ba = sapi.World.BlockAccessor;
        foreach (var field in colony.Fields)
        {
            int key = field.Pos.GetHashCode();
            if (lastFurrowMs.TryGetValue(key, out long last) && ms - last < 20_000) continue;
            lastFurrowMs[key] = ms;
            if (ba.GetChunkAtBlockPos(field.Pos) == null) continue;
            var farmer = colony.Citizens.Find(c => c.Alive && c.CitizenId == field.FarmerCitizenId);
            if (farmer == null || sapi.World.GetEntityById(farmer.EntityId) is not { } entity) continue;
            if (FindWaterNear(colony, field.Pos, Math.Max(2, Config.FarmerWaterRadius)) != null) continue;
            if (FindSurfaceWaterFar(colony, field.Pos, Math.Max(4, Config.PsFurrowMax)) is not { } water) continue;
            // Along the line from the water to the field's edge: the first soil block not yet furrowed.
            int steps = Math.Max(Math.Abs(field.Pos.X - water.X), Math.Abs(field.Pos.Z - water.Z));
            for (int i = 1; i < steps - Math.Max(1, Config.FieldRadius); i++)
            {
                int x = water.X + (int)Math.Round((field.Pos.X - water.X) * i / (double)steps);
                int z = water.Z + (int)Math.Round((field.Pos.Z - water.Z) * i / (double)steps);
                var top = new BlockPos(x, ba.GetTerrainMapheightAt(new BlockPos(x, 0, z)), z, field.Pos.dimension);
                var block = ba.GetBlock(top);
                if (block.Code?.Domain == PsDomain && block.Code.Path.StartsWith("furrowedland")) continue;
                if (block.Code?.Path.StartsWith("soil-") != true && block.Code?.Path.StartsWith("farmland") != true) break; // rock, a path, a building: the furrow stops
                if (entity.Pos.HorDistanceTo(top.ToVec3d()) > 24 || !CanWorkAt(colony, top)) break;
                string fert = block.Variant["fertility"] ?? "medium";
                var furrow = sapi.World.GetBlock(new AssetLocation(PsDomain, "furrowedland-" + fert)) ?? sapi.World.GetBlock(new AssetLocation(PsDomain, "furrowedland-soil"));
                if (furrow == null) return;
                ba.SetBlock(furrow.BlockId, top);
                ba.MarkBlockDirty(top);
                Mod.Logger.Notification("[createacolony] [furrow] {0}: {1} dug a furrow block at {2} ({3} of {4} from the water)", colony.Name, farmer.Name, top.ToLocalPosition(sapi), i, steps);
                break;
            }
        }
    }

    // ---- The living dead and snakes ---------------------------------------------------------------------------

    /// <summary>The mod's living dead: never fought; while one is near the colony everyone heads indoors.</summary>
    public bool IsLivingDead(Entity? e) => e != null && (Config.PsLivingDeadCodes ?? Array.Empty<string>()).Any(p => Vintagestory.API.Util.WildcardUtil.Match(p, e.Code?.ToString() ?? ""));

    /// <summary>The mod's snakes: kept away from, fought only when cornered, never hunted.</summary>
    public bool IsSnake(Entity? e) => e != null && (Config.PsSnakeCodes ?? Array.Empty<string>()).Any(p => Vintagestory.API.Util.WildcardUtil.Match(p, e.Code?.ToString() ?? ""));

    readonly Dictionary<string, long> undeadSeenMs = new();

    /// <summary>True for a minute after a living dead was seen within PsUndeadRadius of the Town Hall.</summary>
    public bool UndeadNear(Colony colony)
    {
        if (!PsLoaded) return false;
        long ms = sapi.World.ElapsedMilliseconds;
        if (undeadSeenMs.TryGetValue(colony.ColonyId, out long seen) && ms - seen < 60_000) return true;
        return false;
    }

    readonly Dictionary<string, long> undeadLookMs = new();

    void TickUndead(Colony colony)
    {
        if (!PsLoaded) return;
        long ms = sapi.World.ElapsedMilliseconds;
        if (undeadLookMs.TryGetValue(colony.ColonyId, out long last) && ms - last < 5_000) return;
        undeadLookMs[colony.ColonyId] = ms;
        int r = Math.Max(16, Config.PsUndeadRadius);
        var near = sapi.World.GetEntitiesAround(colony.TownHallPos.ToVec3d(), r, 24, e => e.Alive && IsLivingDead(e)).FirstOrDefault();
        if (near == null) return;
        bool was = undeadSeenMs.ContainsKey(colony.ColonyId) && ms - undeadSeenMs[colony.ColonyId] < 60_000;
        undeadSeenMs[colony.ColonyId] = ms;
        if (!was)
        {
            Mod.Logger.Notification("[createacolony] [undead] {0}: a {1} is near at {2}: everyone heads indoors", colony.Name, near.Code?.Path, near.Pos.AsBlockPos.ToLocalPosition(sapi));
            LogEvent(colony, "event-undead-near");
        }
    }

    void TickPrimitiveSurvival(Colony colony)
    {
        if (!PsLoaded) return;
        TickJerky(colony);
        TickFurrows(colony);
        TickUndead(colony);
    }
}
