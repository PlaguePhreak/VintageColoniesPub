using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.224.0, the Test 10 patch (PlaguePhreak 7 Dec 05:26). Bug 4, the start deadlock: the Builder's Hut waited hours for soil
/// and dry grass that only unbuilt huts make. Now a hut whose soil or dry grass has waited SelfFetchAfterHours (2 game
/// hours) with nobody bringing it gets it itself: its worker digs soil anywhere at least SelfDigKeepAway (30) blocks
/// from the colony's buildings, and cuts tall grass with a knife.
/// </summary>
public partial class ColonyManager
{
    /// <summary>When this session first saw each open request (not saved: after a reload the wait starts again).</summary>
    readonly Dictionary<int, double> requestSeenHours = new();

    /// <summary>
    /// True when an open request of the hut that takes this item has waited SelfFetchAfterHours game hours and nobody
    /// has taken it on (no live lease).
    /// </summary>
    public bool WaitedLong(Colony colony, Building hut, ItemStack sample)
    {
        if (!Config.SelfFetchWhenStuck) return false;
        double now = sapi.World.Calendar.TotalHours;
        foreach (var r in colony.Requests)
        {
            if (r.Remaining <= 0 || !Matcher(r.ItemCode)(sample) || RequestHut(colony, r) != hut) continue;
            if (!requestSeenHours.TryGetValue(r.RequestId, out double seen)) requestSeenHours[r.RequestId] = seen = now;
            bool leased = r.LeasedByCitizenId != 0 && r.LeaseUntilTotalHours > now;
            if (!leased && now - seen >= Config.SelfFetchAfterHours) return true;
        }
        return false;
    }

    /// <summary>Soil a stuck hut may dig: on top of the ground, at least SelfDigKeepAway blocks from every building.</summary>
    bool StuckSoilSpot(Colony colony, BlockPos pos) => !CloseToColony(colony, pos, Math.Max(8, Config.SelfDigKeepAway));

    ItemStack? dryGrassSample;

    /// <summary>
    /// Tall grass for a worker whose hut has waited long for dry grass and who carries a knife: the nearest within
    /// WorkerSoilRadius, not by a building. Null otherwise.
    /// </summary>
    public BlockPos? StuckGrassSpot(Colony colony, Building hut, CitizenRecord worker, Vec3d from, System.Func<BlockPos, bool>? skip = null)
    {
        if (dryGrassSample == null && sapi.World.GetItem(DryGrassCode) is { } dry) dryGrassSample = new ItemStack(dry);
        if (dryGrassSample == null || PackFull(worker) || !PackItems(worker).Any(IsKnife)) return null;
        if (!WaitedLong(colony, hut, dryGrassSample)) return null;
        var ba = sapi.World.BlockAccessor;
        int r = Math.Max(8, Config.WorkerSoilRadius);
        var center = from.AsBlockPos;
        var pos = new BlockPos(center.dimension);
        BlockPos? best = null;
        double bestDist = double.MaxValue;
        for (int dx = -r; dx <= r; dx++)
        for (int dz = -r; dz <= r; dz++)
        {
            if (dx * dx + dz * dz > r * r) continue;
            pos.Set(center.X + dx, 0, center.Z + dz);
            if (ba.GetChunkAtBlockPos(pos) == null) continue;
            pos.Y = ba.GetRainMapHeightAt(pos) + 1;
            if (!IsCuttableGrass(ba.GetBlock(pos))) continue;
            double dist = pos.DistanceSqTo(from.X, from.Y, from.Z);
            if (dist >= bestDist || skip?.Invoke(pos) == true || !CanWorkAt(colony, pos) || NearBuilding(colony, pos)) continue;
            best = pos.Copy();
            bestDist = dist;
        }
        return best;
    }

    /// <summary>Cuts tall grass for a stuck hut with the worker's knife; the dry grass goes into the pack, else the hut.</summary>
    public bool CutGrassForHut(Colony colony, Building hut, CitizenRecord worker, BlockPos pos)
    {
        var ba = sapi.World.BlockAccessor;
        var block = ba.GetBlock(pos);
        if (!IsCuttableGrass(block)) return false;
        var drops = ToolDrops(block, EnumTool.Knife);
        var cut = sapi.World.GetBlock(block.CodeWithVariant("tallgrass", "eaten"));
        if (cut == null || cut.Id == 0) BreakQuietly(pos);
        else
        {
            ba.SetBlock(cut.BlockId, pos);
            ba.MarkBlockDirty(pos);
        }
        foreach (var drop in drops)
        {
            AddToPack(colony, worker, drop, toolBar: false);
            if (drop.StackSize > 0) StoreMade(colony, hut, worker, drop, pos);
        }
        WearCarriedTool(colony, worker, s => IsKnife(s));
        AddStat(hut, "grass-cut");
        if (!loggedSelfFetch.Contains(hut.BuildingId + "#grass"))
        {
            loggedSelfFetch.Add(hut.BuildingId + "#grass");
            Mod.Logger.Notification("[createacolony] [selffetch] {0}: {1} cuts dry grass for the {2}: nobody brought it in {3:0.#} h", colony.Name, worker.Name, BuildingName(hut), Config.SelfFetchAfterHours);
        }
        MarkDirty(colony);
        return true;
    }

    /// <summary>Huts whose self-fetch was logged this session, so the log says it once per hut and item.</summary>
    readonly HashSet<string> loggedSelfFetch = new();

    void LogSelfDig(Colony colony, CitizenRecord worker, Building hut)
    {
        if (!loggedSelfFetch.Add(hut.BuildingId + "#soil")) return;
        Mod.Logger.Notification("[createacolony] [selffetch] {0}: {1} digs soil for the {2}: nobody brought it in {3:0.#} h", colony.Name, worker.Name, BuildingName(hut), Config.SelfFetchAfterHours);
    }

    // ---- D1 (PlaguePhreak 03:18): the Warehouse hires its couriers -------------------------------------------------

    readonly Dictionary<string, double> lastCourierHire = new();

    void TickTest10(Colony colony, double now)
    {
        TickWarehouseCouriers(colony, now);
        TickPrimitiveSurvival(colony);
    }

    /// <summary>Courier places: CouriersPerWarehouseLevel for each level of each built Warehouse.</summary>
    public int WarehouseCourierPlaces(Colony colony) => !Config.WarehouseHiresCouriers ? 0
        : colony.Buildings.Where(b => b.Type == BuildingTypes.Warehouse && !b.IsStation && !b.Removing)
            .Sum(b => Math.Max(0, b.Level) * Math.Max(0, Config.CouriersPerWarehouseLevel));

    /// <summary>
    /// Every game hour, with auto hiring (or a Mayor) on and no Bailiff handing out jobs: while the colony has fewer
    /// couriers than its Warehouses have places, a settler without a job becomes a courier at the Warehouse.
    /// </summary>
    void TickWarehouseCouriers(Colony colony, double now)
    {
        if (!Config.WarehouseHiresCouriers) return;
        double hours = now * 24;
        if (lastCourierHire.TryGetValue(colony.ColonyId, out double last) && hours - last < 1) return;
        lastCourierHire[colony.ColonyId] = hours;
        if (!(colony.AutoHiring || MayorOnDuty(colony) != null) || BailiffHires(colony)) return;
        var warehouses = colony.Buildings.Where(b => b.Type == BuildingTypes.Warehouse && !b.IsStation && !b.Removing && b.Level >= 1).ToList();
        if (warehouses.Count == 0) return;
        int places = WarehouseCourierPlaces(colony);
        int couriers = colony.Citizens.Count(c => c.Alive && c.JobCode == Jobs.Courier);
        while (couriers < places)
        {
            var free = colony.Citizens.Where(c => IsJobless(c) && c.ApprenticeAt == null).ToList();
            if (PickWorker(free, Jobs.Courier) is not { } pick) break;
            // The Warehouse with the fewest couriers of its own places, per level, gets them first.
            var at = warehouses.OrderBy(w => colony.Citizens.Count(c => c.Alive && c.JobCode == Jobs.Courier && c.WorkplacePos != null && c.WorkplacePos.Equals(w.HutPos)) / (double)Math.Max(1, w.Level)).First();
            TakeJob(pick, at, Jobs.Courier);
            couriers++;
            LogEvent(colony, "event-autohire", pick.Name, "@job-" + Jobs.Courier, BuildingName(at));
            Mod.Logger.Notification("[createacolony] [courier] {0}: {1} hired as a courier at the {2} ({3} of {4} places)", colony.Name, pick.Name, BuildingName(at), couriers, places);
            MarkDirty(colony);
        }
    }

    /// <summary>
    /// The Warehouse's Contents tab: every item in all the colony's Warehouses with how many, most first; and what
    /// couriers are carrying toward a Warehouse right now.
    /// </summary>
    public (List<(string Name, int Count)> Items, List<(string Name, int Count)> Coming) WarehouseContents(Colony colony)
    {
        var items = new Dictionary<string, int>();
        foreach (var c in WarehouseContainers(colony))
        {
            foreach (var slot in c.Inventory)
            {
                if (slot.Itemstack is not { } stack) continue;
                string name = stack.GetName();
                items[name] = items.GetValueOrDefault(name) + stack.StackSize;
            }
        }
        var coming = new Dictionary<string, int>();
        foreach (var c in colony.Citizens.Where(c => c.Alive && c.JobCode == Jobs.Courier))
        {
            if (sapi.World.GetEntityById(c.EntityId) is not EntityAgent agent) continue;
            var task = agent.GetBehavior<Vintagestory.GameContent.EntityBehaviorTaskAI>()?.TaskManager.ActiveTasksBySlot.OfType<Settlers.AiTaskSettlerCourier>().FirstOrDefault();
            if (task == null) continue;
            var (_, to) = task.Route(colony);
            if (to != null) continue; // null destination = the Warehouse
            foreach (var stack in PackItems(c))
            {
                string name = stack.GetName();
                coming[name] = coming.GetValueOrDefault(name) + stack.StackSize;
            }
        }
        return (items.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Select(p => (p.Key, p.Value)).ToList(),
            coming.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Select(p => (p.Key, p.Value)).ToList());
    }

    // ---- S2 (PlaguePhreak 05:28): food starts earlier -----------------------------------------------------------------

    readonly Dictionary<string, (long Ms, string[] Order)> startOrderCache = new();

    /// <summary>
    /// The Mayor's opening list (config MayorStartOrder). With no crop seeds anywhere in the colony, the Farmer's Hut
    /// becomes a Fisher's Hut when water is near the Town Hall (EarlyFoodWaterRadius), else a Hunter's Hut. Once one of
    /// those stands it stays in the list. Worked out at most every 30 seconds.
    /// </summary>
    public string[] StartOrder(Colony colony)
    {
        var order = Config.MayorStartOrder ?? Array.Empty<string>();
        if (!Config.EarlyFoodWithoutSeeds || !order.Contains(BuildingTypes.Farmer)) return order;
        long now = sapi.World.ElapsedMilliseconds;
        if (startOrderCache.TryGetValue(colony.ColonyId, out var cached) && now - cached.Ms < 30_000) return cached.Order;
        string? swap = colony.Buildings.Any(b => b.Type == BuildingTypes.Fisher && !b.Removing) ? BuildingTypes.Fisher
            : colony.Buildings.Any(b => b.Type == BuildingTypes.Hunter && !b.Removing) ? BuildingTypes.Hunter : null;
        if (swap == null && !colony.Buildings.Any(b => b.Type == BuildingTypes.Farmer && !b.Removing) && !ColonyHasSeeds(colony))
        {
            swap = CanMayorBuild(colony, BuildingTypes.Fisher) && FindSurfaceWaterFar(colony, colony.TownHallPos, Math.Max(8, Config.EarlyFoodWaterRadius)) != null
                ? BuildingTypes.Fisher : BuildingTypes.Hunter;
            Mod.Logger.Notification("[createacolony] [food] {0}: no crop seeds, so the opening has a {1} instead of a Farmer's Hut", colony.Name, TypeName(swap));
        }
        var result = swap == null ? order : order.Select(t => t == BuildingTypes.Farmer ? swap : t).ToArray();
        startOrderCache[colony.ColonyId] = (now, result);
        return result;
    }


    // ---- S3 (PlaguePhreak 05:28): hive memory, and leaves by hives -----------------------------------------------------

    /// <summary>True within HiveKeepAway blocks of a hive the colony knows of.</summary>
    public bool NearKnownHive(Colony colony, BlockPos pos)
    {
        if (colony.KnownHives.Count == 0 || Config.HiveKeepAway <= 0) return false;
        long r2 = (long)Config.HiveKeepAway * Config.HiveKeepAway;
        foreach (var h in colony.KnownHives)
        {
            long dx = h.X - pos.X, dz = h.Z - pos.Z;
            if (dx * dx + dz * dz <= r2 && Math.Abs(h.Y - pos.Y) <= 12) return true;
        }
        return false;
    }

    /// <summary>After a sting: the nearest wild beehive within 16 blocks is remembered (once).</summary>
    void RememberHiveNear(Colony colony, CitizenRecord citizen, BlockPos at)
    {
        if (citizen.JobCode == Jobs.Beekeeper) return; // stings are part of the job
        var ba = sapi.World.BlockAccessor;
        BlockPos? best = null;
        double bestDist = double.MaxValue;
        ba.WalkBlocks(at.AddCopy(-16, -8, -16), at.AddCopy(16, 12, 16), (block, x, y, z) =>
        {
            if (!IsHiveBlock(block) || block.Code.Path.StartsWith("skep")) return;
            double d = at.DistanceSqTo(x, y, z);
            if (d < bestDist) { bestDist = d; best = new BlockPos(x, y, z, at.dimension); }
        });
        if (best == null || colony.KnownHives.Any(h => h.Equals(best))) return;
        colony.KnownHives.Add(best);
        if (colony.KnownHives.Count > 64) colony.KnownHives.RemoveAt(0);
        Diary(citizen, "was stung; keeps away from the hive at " + best);
        Mod.Logger.Notification("[createacolony] [hive] {0}: {1} was stung; the colony keeps {2} blocks away from the hive at {3}", colony.Name, citizen.Name, Config.HiveKeepAway, best);
        MarkDirty(colony);
    }

    readonly Dictionary<BlockPos, (bool ByHive, long Ms)> leavesByHive = new();

    /// <summary>Leaves within HiveTreeKeep blocks of a wild beehive are left on the tree (the hive's cover).</summary>
    bool LeavesByHive(BlockPos pos)
    {
        int r = Math.Max(0, Config.HiveTreeKeep);
        if (r == 0) return false;
        long ms = sapi.World.ElapsedMilliseconds;
        if (leavesByHive.TryGetValue(pos, out var known) && ms - known.Ms < 600_000) return known.ByHive;
        bool found = false;
        sapi.World.BlockAccessor.WalkBlocks(pos.AddCopy(-r, -r, -r), pos.AddCopy(r, r, r), (block, x, y, z) => { if (!found && IsHiveBlock(block)) found = true; });
        if (leavesByHive.Count > 4000) leavesByHive.Clear();
        leavesByHive[pos.Copy()] = (found, ms);
        return found;
    }

    // ---- S4 (PlaguePhreak 05:28): storm countdown --------------------------------------------------------------------

    /// <summary>When each colony last shut doors for a storm (not saved), for the report.</summary>
    readonly Dictionary<string, string> lastDoorsShut = new();

    /// <summary>"Temporal storm in about 2 days" (or hours, or now); null when storms are off or none is known.</summary>
    public string? StormCountdown()
    {
        if (sapi.World.Config.GetString("temporalStorms", "sometimes") == "off") return null;
        var data = sapi.ModLoader.GetModSystem<Vintagestory.GameContent.SystemTemporalStability>()?.StormData;
        if (data == null) return null;
        if (data.nowStormActive) return Lang.Get("createacolony:storm-now");
        double days = data.nextStormTotalDays - sapi.World.Calendar.TotalDays;
        if (days < 0) return null;
        double hours = days * sapi.World.Calendar.HoursPerDay;
        if (hours < 24) return Lang.Get("createacolony:storm-in-hours", Math.Max(1, (int)Math.Round(hours)));
        return Lang.Get("createacolony:storm-in-days", Math.Round(days, days < 3 ? 1 : 0));
    }

    // ---- S5 (PlaguePhreak 05:28): the Busy line ----------------------------------------------------------------------

    /// <summary>Every role a settler holds now: Mayor, its job, part-time places, night watch, hauling.</summary>
    public List<string> BusyRoles(Colony colony, CitizenRecord c)
    {
        var roles = new List<string>();
        if (!c.Alive) return roles;
        if (MayorOf(colony)?.CitizenId == c.CitizenId) roles.Add("Mayor");
        string? job = c.OnPartTime ? NullIfEmpty(c.HomeJob) : c.JobCode;
        if (job != null && job != Jobs.Mayor) roles.Add(Lang.Get("createacolony:job-" + job));
        foreach (var p in c.PartTimeHuts)
            if (GetBuilding(colony, p) is { } b) roles.Add("part-time " + BuildingName(b) + (c.OnPartTime && c.WorkplacePos?.Equals(p) == true ? " (there now)" : ""));
        if (nightWatcher.TryGetValue(colony.ColonyId, out var w) && w.CitizenId == c.CitizenId && w.Night == NightKey(colony)) roles.Add(IsNight(colony) ? "night watch (now)" : "night watch tonight");
        if (c.JobCode != Jobs.Courier && sapi.World.GetEntityById(c.EntityId) is EntityAgent agent
            && agent.GetBehavior<Vintagestory.GameContent.EntityBehaviorTaskAI>()?.TaskManager.ActiveTasksBySlot.OfType<Settlers.AiTaskSettlerCourier>().Any() == true)
            roles.Add("hauling (courier help)");
        return roles;
    }
}
