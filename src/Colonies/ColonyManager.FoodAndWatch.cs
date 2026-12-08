using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.223.0, the Test 9.1 patch (PlaguePhreak 7 Dec 02:51): butchering without a Butcher (bug 21), the food emergency (bug 24),
/// hiring newcomers at once (bug 26), the Mayor answering join requests (bug 27), former traders moving to their
/// trade (Q1), and the night watch with rough shields (D3).
/// </summary>
public partial class ColonyManager
{
    void TickFoodAndWatch(Colony colony, double now)
    {
        Step(colony, "TickCarcasses", () => TickCarcasses(colony));
        Step(colony, "TickFoodEmergency", () => TickFoodEmergency(colony));
        Step(colony, "TickQuickHire", () => TickQuickHire(colony, now));
        Step(colony, "TickMayorAnswersJoin", () => TickMayorAnswersJoin(colony, now));
        Step(colony, "TickTraderTrade", () => TickTraderTrade(colony));
        Step(colony, "TickNightWatch", () => TickNightWatch(colony));
        Step(colony, "TickWarehouseCouriers", () => TickWarehouseCouriers(colony, now));
        Step(colony, "TickPrimitiveSurvival", () => TickPrimitiveSurvival(colony));
    }

    /// <summary>True for the colony's one and only builder.</summary>
    static bool OnlyBuilder(Colony colony, CitizenRecord c) =>
        c.JobCode == Jobs.Builder && colony.Citizens.Count(o => o.Alive && o.JobCode == Jobs.Builder) == 1;

    // ---- Bug 21: anyone with a knife butchers ----------------------------------------------------------------

    readonly Dictionary<string, long> lastCarcassCut = new();

    /// <summary>
    /// With no Hunter or Butcher at work, a settler with a knife near the hut cuts up a dead animal lying in a hut's
    /// storage (one a minute per colony), and the cuts stay in that storage for the cooks and the fires.
    /// </summary>
    void TickCarcasses(Colony colony)
    {
        ReleaseButchersWithoutMod(colony);
        if (!Config.AnyoneButchers) return;
        long ms = sapi.World.ElapsedMilliseconds;
        if (lastCarcassCut.TryGetValue(colony.ColonyId, out long last) && ms - last < 60_000) return;
        bool hunterWorks = colony.Citizens.Any(c => c.Alive && !c.IsDowned && c.JobCode is Jobs.Hunter or Jobs.Butcher && c.WorkplacePos != null);
        if (hunterWorks) return;
        foreach (var hut in colony.Buildings.Where(b => !b.IsStation && !b.Removing && b.Type != BuildingTypes.Butcher))
        {
            var storage = HutStorage(colony, hut).ToList();
            // Test 10 bug 3: a dead animal laid down by the hut counts too.
            var pile = CarcassOnGround(colony, hut, _ => false);
            if (pile == null && !storage.Any(c => c.Inventory.Any(s => !s.Empty && IsCarcass(s.Itemstack)))) continue;
            var cutter = colony.Citizens
                .Where(c => c.Alive && !c.Visitor && !c.IsChild && !c.IsDowned && CarriedItems(c).Any(IsKnife))
                .Select(c => (C: c, E: sapi.World.GetEntityById(c.EntityId)))
                .Where(x => x.E != null && x.E.Pos.SquareDistanceTo(hut.HutPos.X + 0.5, hut.HutPos.Y, hut.HutPos.Z + 0.5) < 48 * 48)
                .OrderBy(x => x.E!.Pos.SquareDistanceTo(hut.HutPos.X + 0.5, hut.HutPos.Y, hut.HutPos.Z + 0.5))
                .Select(x => x.C).FirstOrDefault();
            if (cutter == null) continue;
            var carcass = TakeItems(storage, s => IsCarcass(s), 1) ?? (pile == null ? null : TakeCarcassFromGround(pile));
            if (carcass == null) continue;
            var cuts = CutAnyCarcass(colony, cutter, hut, carcass);
            // 0.225.1: counted before storing, which empties the stacks (the log said "0 Raw hide").
            string got = CutsText(cuts);
            StoreCuts(colony, hut, cuts);
            WearCarriedTool(colony, cutter, s => IsKnife(s));
            lastCarcassCut[colony.ColonyId] = ms;
            Diary(cutter, $"cut up a {CarcassAnimalName(carcass)} at the {BuildingName(hut)} (no Hunter or Butcher)");
            Mod.Logger.Notification("[createacolony] [butcher] {0}: {1} cut up a {2} at the {3}: {4}", colony.Name, cutter.Name,
                CarcassAnimalName(carcass), BuildingName(hut), got);
            MarkDirty(colony);
            return;
        }
    }

    /// <summary>
    /// 0.225.0 (PlaguePhreak 06:48): without the Butchering mod nobody works at a Butcher's Hut. A butcher hired before (an old
    /// save, or the mod taken out) loses the job and is free for another; the hut stays.
    /// </summary>
    void ReleaseButchersWithoutMod(Colony colony)
    {
        if (ButcheringMod) return;
        foreach (var c in colony.Citizens.Where(c => c.Alive && c.JobCode == Jobs.Butcher).ToList())
        {
            if (c.WorkplacePos != null && GetBuilding(colony, c.WorkplacePos) is { } hut) UnassignWorker(colony, hut, c);
            else { c.JobCode = null; c.WorkplacePos = null; MarkDirty(colony); }
            Diary(c, "left the Butcher's Hut: it needs the Butchering mod");
        }
    }

    static string CutsText(List<ItemStack> cuts) => cuts.Count == 0 ? "nothing" : string.Join(", ", cuts.Select(c => c.StackSize + " " + c.GetName()));

    /// <summary>Test 10 bug 3: cuts up the Butchering mod's dead animal at the hut block (our own carcass item is gone, 0.225.0).</summary>
    List<ItemStack> CutAnyCarcass(Colony colony, CitizenRecord cutter, Building hut, ItemStack carcass) =>
        sapi.World.GetEntityById(cutter.EntityId) is EntityAgent agent ? CutModWhole(hut, agent, carcass) : new List<ItemStack> { carcass };

    /// <summary>
    /// Test 10 bug 3 (PlaguePhreak 05:26): a settler home with a dead animal (and no Butcher to take it) cuts it up at the hut
    /// when it has a knife; else puts it in the hut storage or down by the hut, where anyone with a knife cuts it up.
    /// </summary>
    public void HandleCarriedCarcasses(Colony colony, CitizenRecord citizen, Building hut)
    {
        if (!Config.AnyoneButchers || ButcherWorks(colony) && citizen.JobCode is Jobs.Hunter or Jobs.Butcher) return;
        if (citizen.JobCode == Jobs.Butcher) return;
        while (TakeFromPack(colony, citizen, s => IsCarcass(s), 1) is { } dead)
        {
            string name = CarcassAnimalName(dead);
            if (!ButcherWorks(colony) && CarriedItems(citizen).Any(IsKnife))
            {
                var cuts = CutAnyCarcass(colony, citizen, hut, dead);
                string got = CutsText(cuts);
                StoreCuts(colony, hut, cuts);
                WearCarriedTool(colony, citizen, s => IsKnife(s));
                Diary(citizen, $"cut up a {name} at the {BuildingName(hut)}");
                Mod.Logger.Notification("[createacolony] [butcher] {0}: {1} cut up a {2} at the {3}: {4}", colony.Name, citizen.Name, name, BuildingName(hut), got);
                continue;
            }
            foreach (var chest in HutStorage(colony, hut))
            {
                if (dead.StackSize <= 0) break;
                PutItems(chest, dead);
            }
            if (dead.StackSize > 0 && !LayCarcassDown(colony, hut, dead))
                sapi.World.SpawnItemEntity(dead, hut.HutPos.ToVec3d().Add(0.5, 1.2, 0.5));
            Diary(citizen, $"put a {name} down at the {BuildingName(hut)} for someone with a knife");
            Mod.Logger.Notification("[createacolony] [butcher] {0}: {1} put a {2} down at the {3} (no knife)", colony.Name, citizen.Name, name, BuildingName(hut));
        }
        MarkDirty(colony);
    }

    // ---- Bug 24: the food emergency ----------------------------------------------------------------------------

    readonly HashSet<string> foodEmergency = new();
    /// <summary>Part-time places the food emergency added, to take back when it ends: (colony, citizen) to hut.</summary>
    readonly Dictionary<(string, int), BlockPos> emergencyPlaces = new();

    public bool FoodEmergency(Colony colony) => foodEmergency.Contains(colony.ColonyId);

    static bool IsFoodJob(string? job) => job is Jobs.Gatherer or Jobs.Hunter or Jobs.Farmer or Jobs.Fisher or Jobs.Cook;

    /// <summary>
    /// Under FoodEmergencyDays of food: fire pits that went out with food on them are fed and lit again by whoever is
    /// near, and everyone but guards goes part time at a food hut (Gatherer, Hunter, Fisher, Farmer) until food is
    /// back over FoodEmergencyEndDays.
    /// </summary>
    void TickFoodEmergency(Colony colony)
    {
        if (Config.FoodEmergencyDays <= 0) return;
        double days = FoodDays(colony);
        bool on = FoodEmergency(colony);
        if (!on && days < Config.FoodEmergencyDays)
        {
            foodEmergency.Add(colony.ColonyId);
            on = true;
            MayorNote(colony, $"Food emergency: {days:0.#} days of food. Food work comes first for everyone.");
            Mod.Logger.Notification("[createacolony] [food] {0}: food emergency ({1:0.#} days): fires relit, everyone on food work", colony.Name, days);
            LogEvent(colony, "event-food-emergency", days.ToString("0.#"));
        }
        else if (on && days > Config.FoodEmergencyEndDays)
        {
            foodEmergency.Remove(colony.ColonyId);
            on = false;
            Mod.Logger.Notification("[createacolony] [food] {0}: food emergency over ({1:0.#} days)", colony.Name, days);
            LogEvent(colony, "event-food-emergency-over", days.ToString("0.#"));
            foreach (var key in emergencyPlaces.Keys.Where(k => k.Item1 == colony.ColonyId).ToList())
            {
                if (colony.Citizens.Find(c => c.CitizenId == key.Item2) is { } c)
                {
                    c.PartTimeHuts.RemoveAll(p => p.Equals(emergencyPlaces[key]));
                    if (c.OnPartTime && c.WorkplacePos?.Equals(emergencyPlaces[key]) == true) EndPartTime(colony, c, "the food emergency is over");
                }
                emergencyPlaces.Remove(key);
            }
        }
        if (!on) return;
        RelightFoodFires(colony);
        // Food huts first: a part-time place at the nearest food hut for everyone not on food work.
        var foodHuts = colony.Buildings.Where(b => !b.Removing && b.Level >= 1 && b.Type is BuildingTypes.Gatherer or BuildingTypes.Hunter
            or BuildingTypes.Fisher or (BuildingTypes.Farmer) && PartTimeSlots(b) > 0).ToList();
        if (foodHuts.Count == 0) return;
        foreach (var c in colony.Citizens.Where(c => c.Alive && !c.Visitor && !c.IsChild && !c.IsDowned && !c.WaitingForRoom && c.ApprenticeAt == null))
        {
            string? job = c.OnPartTime ? NullIfEmpty(c.HomeJob) : c.JobCode;
            if (IsFoodJob(job) || job != null && KeepsPost(job)) continue;
            if (emergencyPlaces.ContainsKey((colony.ColonyId, c.CitizenId))) continue;
            var hut = foodHuts.Where(h => IncapableOfJob(c, JobOf(h.Type)!) == null && PartTimersOf(colony, h).Count < PartTimeSlots(h))
                .OrderBy(h => h.Type == BuildingTypes.Farmer && colony.Fields.Count == 0)
                .ThenBy(h => c.WorkplacePos == null ? 0 : h.HutPos.DistanceSqTo(c.WorkplacePos.X, c.WorkplacePos.Y, c.WorkplacePos.Z))
                .FirstOrDefault();
            if (hut == null) continue;
            if (!c.PartTimeHuts.Any(p => p.Equals(hut.HutPos))) c.PartTimeHuts.Insert(0, hut.HutPos.Copy());
            emergencyPlaces[(colony.ColonyId, c.CitizenId)] = hut.HutPos.Copy();
            if (c.OnPartTime) EndPartTime(colony, c, "food emergency: food work first");
            c.PartTimeCheckAtHours = 0;
            TryPartTime(colony, c, sapi.World.Calendar.TotalHours, "");
            Diary(c, "food emergency: helps at the " + BuildingName(hut));
            MarkDirty(colony);
        }
    }

    /// <summary>Fire pits on colony land that went out with food on them: fed from the nearest stock and lit again.</summary>
    void RelightFoodFires(Colony colony)
    {
        foreach (var pit in FindBlockEntities<BlockEntityFirepit>(colony))
        {
            if (!FireWentOutWithFood(pit)) continue;
            var near = colony.Citizens.Where(c => c.Alive && !c.IsDowned && !c.Visitor)
                .FirstOrDefault(c => sapi.World.GetEntityById(c.EntityId) is { } e && e.Pos.SquareDistanceTo(pit.Pos.X + 0.5, pit.Pos.Y, pit.Pos.Z + 0.5) < 24 * 24);
            if (near == null) continue;
            if (pit.fuelSlot.Empty)
            {
                var hut = colony.Buildings.Where(b => !b.IsStation).OrderBy(b => b.HutPos.DistanceSqTo(pit.Pos.X, pit.Pos.Y, pit.Pos.Z)).FirstOrDefault();
                var stores = (hut == null ? new List<BlockEntityContainer>() : HutStorage(colony, hut).ToList()).Concat(StockSources(colony)).Distinct().ToList();
                var fuel = TakeItems(stores, IsCookingFuel, 4) ?? TakeFromPack(colony, near, IsCookingFuel, 4);
                if (fuel == null) continue;
                pit.fuelSlot.Itemstack = fuel;
                pit.fuelSlot.MarkDirty();
            }
            pit.igniteFuel();
            pit.canIgniteFuel = true;
            pit.MarkDirty(true);
            Diary(near, "food emergency: fed and lit the fire pit with food on it");
            Mod.Logger.Notification("[createacolony] [food] {0}: {1} relit the fire pit at {2} (food on it)", colony.Name, near.Name, pit.Pos);
        }
    }

    // ---- Bug 26: newcomers get a job at once -------------------------------------------------------------------

    readonly Dictionary<string, double> lastQuickHire = new();

    /// <summary>With a Mayor or auto hiring, a jobless settler gets an open job within the hour, not next morning.</summary>
    void TickQuickHire(Colony colony, double now)
    {
        if (Config.AutoHireEveryHours <= 0) return;
        if (!(colony.AutoHiring || MayorOnDuty(colony) != null) || BailiffHires(colony)) return;
        double hours = now * sapi.World.Calendar.HoursPerDay;
        if (lastQuickHire.TryGetValue(colony.ColonyId, out double last) && hours - last < Config.AutoHireEveryHours) return;
        lastQuickHire[colony.ColonyId] = hours;
        if (!Jobless(colony).Any()) return;
        if (AutoHire(colony) > 0) MarkDirty(colony);
    }

    // ---- Bug 27: the Mayor answers join requests -------------------------------------------------------------

    void TickMayorAnswersJoin(Colony colony, double now)
    {
        if (Config.MayorAnswersJoinHours <= 0 || colony.MayorMode == 0 || MayorOnDuty(colony) is not { } mayor) return;
        double waitDays = Config.MayorAnswersJoinHours / Math.Max(1, sapi.World.Calendar.HoursPerDay);
        foreach (var visitor in colony.Citizens.Where(c => c.Visitor && c.Alive).ToList())
        {
            double arrived = visitor.VisitorUntilTotalDays - Config.WandererWaitDays;
            if (now - arrived < waitDays) continue;
            int settlers = colony.Citizens.Count(c => c.Alive && !c.Visitor);
            bool yes = settlers < Config.MayorJoinYesUnder || FreeBeds(colony) > 0;
            if (yes && Welcome(colony, visitor) == null)
            {
                Mod.Logger.Notification("[createacolony] [join] {0}: Mayor {1} let {2} join ({3} settlers, {4} free beds)", colony.Name, mayor.Name, visitor.Name, settlers, FreeBeds(colony));
                LogEvent(colony, "event-mayor-welcomed", mayor.Name, visitor.Name);
            }
            else if (!yes)
            {
                Mod.Logger.Notification("[createacolony] [join] {0}: Mayor {1} turned {2} away ({3} settlers, no free bed)", colony.Name, mayor.Name, visitor.Name, settlers);
                TurnAway(colony, visitor);
            }
        }
    }

    // ---- Q1: former traders move to their trade ----------------------------------------------------------------

    /// <summary>
    /// PlaguePhreak 7 Dec 02:51: a trader who joined moves to its trade's hut once one has room, but only if its old job can be
    /// filled: a jobless settler who can do it takes it over.
    /// </summary>
    void TickTraderTrade(Colony colony)
    {
        if (!Config.TraderMovesToTrade) return;
        foreach (var c in colony.Citizens.Where(c => c.Alive && !c.Visitor && !c.IsChild && !c.IsDowned && !c.OnPartTime
            && c.FormerTrade.Length > 0 && c.PlannedJob.Length > 0 && c.JobCode != c.PlannedJob).ToList())
        {
            var trade = colony.Buildings.FirstOrDefault(b => JobOf(b.Type) == c.PlannedJob && b.Level >= 1 && !b.Removing && FreePlaces(colony, b) > 0);
            if (trade == null) continue;
            var old = c.WorkplacePos == null ? null : GetBuilding(colony, c.WorkplacePos);
            CitizenRecord? stand = null;
            if (old != null && JobOf(old.Type) is { } oldJob)
            {
                stand = Jobless(colony).FirstOrDefault(j => j != c && IncapableOfJob(j, oldJob) == null);
                if (stand == null) continue; // nobody to take the old job: stays
            }
            if (old != null) UnassignWorker(colony, old, c);
            if (AssignWorker(colony, trade, c) != null)
            {
                if (old != null) AssignWorker(colony, old, c);
                continue;
            }
            if (old != null && stand != null) AssignWorker(colony, old, stand);
            Diary(c, "moves to the " + BuildingName(trade) + ", its own trade" + (stand != null ? $"; {stand.Name} takes over at the {BuildingName(old!)}" : ""));
            Mod.Logger.Notification("[createacolony] [jobs] {0}: {1} moves to the {2} (its trade){3}", colony.Name, c.Name, BuildingName(trade),
                stand != null ? $"; {stand.Name} takes the {BuildingName(old!)}" : "");
            MarkDirty(colony);
        }
    }

    // ---- D3: the night watch -----------------------------------------------------------------------------------

    /// <summary>Tonight's watcher by colony: the citizen and the night (see NightKey).</summary>
    readonly Dictionary<string, (int CitizenId, long Night)> nightWatcher = new();
    /// <summary>The last night each settler kept watch, so they take turns.</summary>
    readonly Dictionary<(string, int), long> lastWatchNight = new();

    long NightKey(Colony colony) => (long)Math.Floor((sapi.World.Calendar.TotalHours - BedHour) / 24.0);

    bool IsNight(Colony colony)
    {
        float hour = sapi.World.Calendar.HourOfDay;
        return InHours(hour, BedHour, WakeHour(colony));
    }

    bool HasGuard(Colony colony) => colony.Citizens.Any(c => c.Alive && !c.IsDowned && c.JobCode == Jobs.Guard);

    /// <summary>True for tonight's watcher while the night lasts: it stays up.</summary>
    public bool IsNightWatcher(Colony colony, CitizenRecord citizen) =>
        Config.NightWatch && nightWatcher.TryGetValue(colony.ColonyId, out var w) && w.CitizenId == citizen.CitizenId
        && w.Night == NightKey(colony) && IsNight(colony) && !citizen.IsDowned;

    /// <summary>D3 Q4: last night's watcher sleeps NightWatchSleepInHours past wake-up time and starts work later.</summary>
    public bool SleepsInAfterWatch(Colony colony, CitizenRecord citizen, float hour)
    {
        if (!Config.NightWatch || Config.NightWatchSleepInHours <= 0) return false;
        if (!lastWatchNight.TryGetValue((colony.ColonyId, citizen.CitizenId), out long night) || night != NightKey(colony)) return false;
        float wake = WakeHour(colony);
        return InHours(hour, wake, (float)((wake + Config.NightWatchSleepInHours) % 24));
    }

    /// <summary>At bedtime with no guard, the Mayor picks the settler who watched longest ago; it gets a spear and a shield.</summary>
    void TickNightWatch(Colony colony)
    {
        if (!Config.NightWatch || !IsNight(colony) || HasGuard(colony)) return;
        long night = NightKey(colony);
        if (nightWatcher.TryGetValue(colony.ColonyId, out var w) && w.Night == night
            && colony.Citizens.Find(c => c.CitizenId == w.CitizenId) is { Alive: true, IsDowned: false }) return;
        var pick = colony.Citizens
            .Where(c => c.Alive && !c.Visitor && !c.IsChild && !c.IsDowned && !c.WaitingForRoom && sapi.World.GetEntityById(c.EntityId) != null)
            .Where(c => !(nightWatcher.TryGetValue(colony.ColonyId, out var was) && was.Night == night && was.CitizenId == c.CitizenId))
            // 0.224.0 (Test 10 S1, PlaguePhreak): never the colony's only builder, and the Mayor only when nobody else can.
            .OrderBy(c => OnlyBuilder(colony, c) ? 2 : c.JobCode == Jobs.Mayor || c.CitizenId == MayorOnDuty(colony)?.CitizenId ? 1 : 0)
            .ThenBy(c => lastWatchNight.GetValueOrDefault((colony.ColonyId, c.CitizenId), long.MinValue))
            .ThenByDescending(c => CarriedItems(c).Any(s => s.Collectible.Tool == EnumTool.Spear))
            .ThenBy(c => c.CitizenId)
            .FirstOrDefault();
        if (pick == null) return;
        // The only builder keeps watch only when there is no other grown-up at all.
        if (OnlyBuilder(colony, pick) && colony.Citizens.Count(c => c.Alive && !c.Visitor && !c.IsChild && !c.IsDowned) > 1) return;
        nightWatcher[colony.ColonyId] = (pick.CitizenId, night);
        lastWatchNight[(colony.ColonyId, pick.CitizenId)] = night;
        ArmWatcher(colony, pick);
        bool shield = ToolBarItems(pick)[OffhandSlot] is { } off && IsShield(off);
        Diary(pick, "keeps watch tonight" + (shield ? " with a shield" : ""));
        Mod.Logger.Notification("[createacolony] [watch] {0}: {1} keeps watch tonight{2}", colony.Name, pick.Name, shield ? " (shield and spear)" : " (spear, no shield yet)");
        LogEvent(colony, "event-night-watch", pick.Name);
    }

    /// <summary>A spear (else any weapon it may fight with) and a shield for the watcher, from storage or the last watcher.</summary>
    void ArmWatcher(Colony colony, CitizenRecord watcher)
    {
        var stores = StockSources(colony).Concat(colony.Buildings.Where(b => b.Type == BuildingTypes.Craftsman).SelectMany(b => HutStorage(colony, b))).Distinct().ToList();
        if (!CarriedItems(watcher).Any(IsSelfDefenceWeapon))
        {
            var weapon = TakeItems(stores, s => s.Collectible.Tool == EnumTool.Spear, 1) ?? TakeItems(stores, IsSelfDefenceWeapon, 1);
            if (weapon != null) AddToPack(colony, watcher, weapon);
        }
        var bar = ToolBarItems(watcher);
        if (bar[OffhandSlot] is { } held && IsShield(held)) return;
        ItemStack? shield = TakeItems(stores, IsShield, 1);
        if (shield == null)
        {
            // The shield another settler (not a guard) kept from an earlier watch goes to tonight's watcher.
            foreach (var other in colony.Citizens.Where(c => c != watcher && c.Alive && c.JobCode != Jobs.Guard))
            {
                var obar = ToolBarItems(other);
                if (obar[OffhandSlot] is { } os && IsShield(os))
                {
                    shield = os;
                    obar[OffhandSlot] = null;
                    SaveToolBar(colony, other, obar);
                    break;
                }
            }
        }
        if (shield == null) return;
        if (bar[OffhandSlot] is { } light) AddToPack(colony, watcher, light, toolBar: false);
        bar[OffhandSlot] = shield;
        SaveToolBar(colony, watcher, bar);
    }

    /// <summary>
    /// The spots the watcher walks between: the Town Hall and every finished home. Test 10 bug 2 (0.223.1): with no
    /// home yet, a loop of WatchRoundPoints spots WatchRoundRadius blocks round the Town Hall, and the huts.
    /// </summary>
    public List<BlockPos> WatchRound(Colony colony)
    {
        var spots = new List<BlockPos> { colony.TownHallPos };
        var homes = colony.Buildings.Where(b => IsHome(b.Type) && b.Level >= 1 && !b.Removing).Select(b => b.HutPos).ToList();
        spots.AddRange(homes);
        if (homes.Count == 0)
        {
            var ba = sapi.World.BlockAccessor;
            var th = colony.TownHallPos;
            int n = Math.Max(3, Config.WatchRoundPoints);
            for (int i = 0; i < n; i++)
            {
                double a = i * 2 * Math.PI / n;
                var col = new BlockPos(th.X + (int)Math.Round(Math.Cos(a) * Config.WatchRoundRadius), 0, th.Z + (int)Math.Round(Math.Sin(a) * Config.WatchRoundRadius));
                if (ba.GetChunkAtBlockPos(col) == null) continue;
                col.Y = ba.GetTerrainMapheightAt(col) + 1;
                if (Math.Abs(col.Y - th.Y) > 6) continue;
                spots.Add(col);
            }
            spots.AddRange(colony.Buildings.Where(b => !b.IsStation && !b.Removing && b.Level >= 1 && b.Type != BuildingTypes.TownHall).Select(b => b.HutPos));
        }
        return spots;
    }

    /// <summary>
    /// Test 10 bug 2: where a settler with no bed sleeps: its own ground spot round the Town Hall, at least a block
    /// from the next, outside buildings. The k-th bedless settler takes the k-th spot, nearest first.
    /// </summary>
    public BlockPos GroundSleepSpot(Colony colony, CitizenRecord citizen)
    {
        var bedless = colony.Citizens.Where(c => c.Alive && !c.Visitor && c.HomeBedPos == null).OrderBy(c => c.CitizenId).ToList();
        int k = bedless.IndexOf(citizen);
        if (k < 0) return colony.TownHallPos;
        var ba = sapi.World.BlockAccessor;
        var th = colony.TownHallPos;
        var spots = new List<BlockPos>();
        for (int r = 3; r <= 10 && spots.Count <= k; r++)
        for (int dx = -r; dx <= r && spots.Count <= k; dx += 2)
        for (int dz = -r; dz <= r && spots.Count <= k; dz += 2)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
            var col = new BlockPos(th.X + dx, 0, th.Z + dz);
            if (ba.GetChunkAtBlockPos(col) == null) continue;
            var p = new BlockPos(col.X, ba.GetTerrainMapheightAt(col) + 1, col.Z);
            if (Math.Abs(p.Y - th.Y) > 3) continue;
            if (ba.GetBlock(p).Replaceable < 6000 || ba.GetBlock(p.UpCopy()).Replaceable < 6000 || ba.GetBlock(p, BlockLayersAccess.Fluid).IsLiquid()) continue;
            if (!ba.GetBlock(p.DownCopy()).SideSolid[BlockFacing.UP.Index] || NearBuilding(colony, p)) continue;
            if (spots.Any(s => Math.Abs(s.X - p.X) < 2 && Math.Abs(s.Z - p.Z) < 2)) continue;
            spots.Add(p);
        }
        return k < spots.Count ? spots[k] : th;
    }

    readonly Dictionary<(string, int), long> roundLogged = new();

    /// <summary>True the first time tonight this watcher starts its round (for one log line a night).</summary>
    public bool WatchRoundStarts(Colony colony, CitizenRecord citizen)
    {
        long night = NightKey(colony);
        if (roundLogged.TryGetValue((colony.ColonyId, citizen.CitizenId), out long was) && was == night) return false;
        roundLogged[(colony.ColonyId, citizen.CitizenId)] = night;
        return true;
    }

    /// <summary>A threat near the watcher that it should go for (not bees, not a deadly one): it fights it as a helper would.</summary>
    public bool WatcherEngages(Colony colony, CitizenRecord citizen, EntityAgent watcher)
    {
        if (FleeState(watcher) != null) return false;
        var threat = FindThreat(watcher.Pos.XYZ, 16);
        if (threat == null || IsBeeSwarm(threat) || Deadly(threat, watcher) || DownInCave(watcher.Pos.XYZ, threat)) return false;
        fleeing[watcher.EntityId] = (threat.EntityId, sapi.World.ElapsedMilliseconds + (long)(Math.Max(5, Config.FleeSeconds) * 1000), 0);
        Mod.Logger.Notification("[createacolony] [watch] {0}: {1} goes for a {2}", colony.Name, citizen.Name, threat.GetName());
        return true;
    }

    // ---- D3: rough shields from the Craftsman ------------------------------------------------------------------

    static bool IsShieldKey(string key) => key.Contains("shield-crude");

    /// <summary>One rough shield per guard without one, plus one for the night watch when there is no guard.</summary>
    int ShieldWant(Colony colony, Building hut, string key)
    {
        if (!Config.CraftsmanMakesShields || hut.Type != BuildingTypes.Craftsman || !IsShieldKey(key)) return 0;
        var first = HutRecipeKinds(colony, hut.Type).FirstOrDefault(k => IsShieldKey(k.Key));
        if (first == null || first.Key != key) return 0;
        int guards = colony.Citizens.Count(c => c.Alive && c.JobCode == Jobs.Guard && !(ToolBarItems(c)[OffhandSlot] is { } s && IsShield(s)));
        bool watchShield = colony.Citizens.Any(c => c.Alive && c.JobCode != Jobs.Guard && ToolBarItems(c)[OffhandSlot] is { } s && IsShield(s));
        int watch = Config.NightWatch && !HasGuard(colony) && !watchShield ? 1 : 0;
        return guards + watch;
    }
}
