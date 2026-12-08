using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace CreateAColony.Colonies;

/// <summary>
/// The Bailiff, the lord's manager of the estate while the players are away. One settler with the Bailiff job
/// works from the Town Hall. While on duty (not knocked out or sulking) they:
/// - answer wanderers at the Town Hall as the Bailiff tab says: welcome them, welcome them while a bed is free,
///   turn them away, or leave it to the players;
/// - give jobless settlers a job at a hut with a free place, the one they are best at;
/// - lend a worker who can't work at their own hut (no tool, nothing left to pick, everything in stock) to
///   another hut with a free place, or to hauling, for BailiffLendDays, then send them back;
/// - oversee the fields: farmers work faster (BailiffFarmBoost), everyone else a little faster (BailiffWorkBoost);
/// - on the first of each month collect taxes from settlers' purses and pay their wages in the Royal Mint's coins
///   (ColonyManager.Economy.cs), and keep a ledger of it;
/// - are not liked: every other settler has a small mood penalty (BailiffMood) while one watches over them.
/// The Bailiff tab also shows an estate report: every hut, who works there and what they are waiting on.
/// </summary>
public partial class ColonyManager
{
    /// <summary>How many days the bailiff's ledger keeps.</summary>
    public const int LedgerDays = 30;
    /// <summary>How often the bailiff looks for jobless settlers to put to work, in real milliseconds.</summary>
    const long BailiffJobCheckMs = 10_000;

    readonly Dictionary<string, long> lastBailiffJobCheck = new();
    readonly Dictionary<string, long> lastBailiffLoanCheck = new();
    /// <summary>Since when (total days) each worker has been stuck, by colony and citizen id. Not saved.</summary>
    readonly Dictionary<(string, int), double> stuckSince = new();

    /// <summary>Hut statuses that mean the worker can't do its job there now: nothing left, everything in stock, or nothing to work with.</summary>
    static readonly HashSet<string> StuckStatuses = new()
    {
        "no-hut-chest", "hut-chest-full", "no-trees", "no-fields", "growing", "gathered-all", "explored-all", "prospected-all",
        "hunter-nothing", "hunter-leaving-predator", "mine-no-readings", "mine-no-site", "mine-no-site-ore", "mine-blocked", "mine-shaft-blocked", "mine-shaft-done",
        "mine-no-shaft-spot", "mineshaft-done", "quarry-done", "quarry-no-room", "no-kiln-spot", "no-form-spot", "no-firepit",
        "firepit-busy", "oven-nofire", "smith-no-forge", "smith-no-anvil", "smith-forge-busy", "smelter-firepit-busy",
        "smelter-no-mold-spot", "tailor-nothing-to-mend", "jeweller-nothing-set"
    };

    /// <summary>Statuses that come and go during work and say nothing either way (walking about, fetching tools).</summary>
    static readonly HashSet<string> PassingStatuses = new() { "starting", "unreachable", "foraging-look", "fetching-tools", "searching", "mine-travelling", "getting-ready", "hunter-far-trip", "forester-further", "herder-catching", "planting-berries" };

    static bool IsStuckStatus(string status) =>
        StuckStatuses.Contains(status) || status.StartsWith("needs-") || status.Contains("-needs-") || status.EndsWith("-stocked");

    /// <summary>Jobs the bailiff never moves anyone out of: guards keep watch and healers wait for the hurt.</summary>
    static bool KeepsPost(string? job) => job is null or Jobs.Bailiff or Jobs.Mayor or Jobs.Guard or Jobs.Healer or Jobs.Builder or Jobs.Courier or Jobs.Priest;

    /// <summary>
    /// The settler keeps the job it has now: it is no longer lent out and no longer away part time. Used when a player,
    /// the Mayor or the apprentice rules give it a job, so that job is never undone later. B1.0.2: before, a settler
    /// away part time lost the new job when its part time ended.
    /// </summary>
    public static void EndLoan(CitizenRecord c)
    {
        ClearLoan(c);
        c.HomeJob = null;
        c.HomeWorkplacePos = null;
        c.OnPartTime = false;
    }

    /// <summary>Ends only the Bailiff's loan; part time is left as it is.</summary>
    static void ClearLoan(CitizenRecord c)
    {
        c.LoanJob = null;
        c.LoanWorkplacePos = null;
        c.LentWaiting = false;
        c.LentUntilTotalDays = 0;
    }

    /// <summary>True while the Bailiff has lent this settler out (B1.0.2, review fix 9: the loan has its own fields).</summary>
    public static bool OnLoan(CitizenRecord c) => c.LoanJob != null;

    /// <summary>The settler's real job: its own, also while lent out or away part time. Null for none.</summary>
    public static string? RealJobOf(CitizenRecord c) =>
        c.LoanJob != null ? NullIfEmpty(c.LoanJob) : c.OnPartTime ? NullIfEmpty(c.HomeJob) : c.JobCode;

    /// <summary>
    /// B1.0.2 (review fix 9): saves from before B1.0.2 kept a loan in HomeJob. A settler with HomeJob set but not on part
    /// time is on loan: it moves to the loan's own fields.
    /// </summary>
    static void MoveOldLoans(Colony colony)
    {
        foreach (var c in colony.Citizens.Where(c => c.HomeJob != null && !c.OnPartTime && c.LoanJob == null))
        {
            c.LoanJob = c.HomeJob;
            c.LoanWorkplacePos = c.HomeWorkplacePos?.Copy();
            c.HomeJob = null;
            c.HomeWorkplacePos = null;
        }
    }

    /// <summary>Free places at a hut, counting workers lent away from it, or away part time, as still there.</summary>
    int FreePlaces(Colony colony, Building hut)
    {
        string? job = JobOf(hut.Type);
        if (job == null) return 0;
        int away = colony.Citizens.Count(c => c.Alive && (c.LoanJob == job && c.LoanWorkplacePos != null && c.LoanWorkplacePos.Equals(hut.HutPos)
            || c.OnPartTime && c.HomeJob == job && c.HomeWorkplacePos != null && c.HomeWorkplacePos.Equals(hut.HutPos)));
        // 0.216.0: part-timers working here now have part-time places, not the full-time ones.
        return WorkerSlots(hut) - WorkersAt(colony, hut).Count(w => !w.OnPartTime) - away;
    }

    /// <summary>
    /// True when a hut can have workers now: built, or (0.198.0, Config.WorkAtUnbuiltHuts) just its hut block placed,
    /// so workers start before the builder gets to it. A hut being taken down never.
    /// </summary>
    public bool Staffable(Building hut) => !hut.Removing && (hut.Level >= 1 || Config.WorkAtUnbuiltHuts)
        // 0.225.0 (PlaguePhreak 06:48): a Butcher's Hut takes nobody without the Butchering mod.
        && !(hut.Type == BuildingTypes.Butcher && !ButcheringMod);

    /// <summary>
    /// Huts the Bailiff, the Mayor and auto hiring put workers in (0.201.0): never one whose first build is queued or
    /// under way. A Cook was given a Cook's Hut that was not there yet, and a Blacksmith asked for a hammer for an
    /// unbuilt smithy. A player can still put a worker there by hand.
    /// </summary>
    public bool AutoStaffable(Building hut) => Staffable(hut) && !(hut.Level < 1 && hut.HasWorkOrder);

    /// <summary>
    /// 0.217.3 (bugs 59 + 62, PlaguePhreak 03:26): also a hut being (re)built whose own build waits for something only it can
    /// make (the Primitive Craftsman's packed dirt and baskets). Its worker makes those parts for its own build.
    /// </summary>
    public bool AutoStaffable(Colony colony, Building hut) =>
        AutoStaffable(hut) || Staffable(hut) && hut.Level < 1 && hut.HasWorkOrder && BuildWaitsOnOwnMake(colony, hut)
        // 0.220.0: the opening's huts take workers on day 1, before their build.
        || OpeningWorksUnbuilt(colony, hut);

    /// <summary>True when an open material request of the hut's own build asks for something the hut makes.</summary>
    public bool BuildWaitsOnOwnMake(Colony colony, Building hut)
    {
        string tag = ColonyManager.RequestTag(hut);
        var open = colony.Requests.Where(r => r.RequestedBy == tag && r.Remaining > 0 && IsBuildRequest(colony, r)).ToList();
        if (open.Count == 0) return false;
        var kinds = MakerKinds(colony, hut).ToList();
        return kinds.Count > 0 && open.Any(r => { var match = Matcher(r.ItemCode); return kinds.Any(k => match(k.Sample)); });
    }

    /// <summary>
    /// 0.217.3: true when a request is for a building's construction (its builder asked, delivered to the builder's hut),
    /// not for the hut's own work (delivered to its own storage). Both carry the building's tag.
    /// </summary>
    public bool IsBuildRequest(Colony colony, DeliveryRequest r)
    {
        var b = colony.Buildings.Find(x => ColonyManager.RequestTag(x) == r.RequestedBy);
        if (b == null || !b.HasWorkOrder) return false;
        return !HutStorage(colony, b).Any(c => c.Pos.Equals(r.DestPos));
    }

    /// <summary>Game days a worker who waits for a delivery keeps the job before the Bailiff moves them: the colony's own, else the config's.</summary>
    public int BailiffWaitDaysOf(Colony colony) => colony.BailiffWaitDays > 0 ? colony.BailiffWaitDays : Math.Max(1, Config.BailiffWaitDays);

    /// <summary>True when a hut's worker is only waiting for something to be brought: it has open requests, or needs a tool or a material.</summary>
    bool WaitsForDelivery(Colony colony, Building hut, string status) =>
        status.StartsWith("needs-") || status.Contains("-needs-") || RequestsOf(colony, hut).Count > 0;

    /// <summary>The colony's bailiff, or null.</summary>
    public CitizenRecord? BailiffOf(Colony colony) =>
        colony.Citizens.Find(c => c.Alive && !c.Visitor && !c.IsChild && c.JobCode == Jobs.Bailiff);

    /// <summary>The bailiff when they are fit to work: not knocked out and not sulking.</summary>
    public CitizenRecord? BailiffOnDuty(Colony colony) =>
        BailiffOf(colony) is { IsDowned: false } b && !IsBrokenDown(b) ? b : null;

    /// <summary>Multiply work speed by this: farmers work faster with a bailiff overseeing the fields, the others a little.</summary>
    public float BailiffWorkFactor(Colony colony, CitizenRecord c)
    {
        if (c.JobCode == null || c.JobCode == Jobs.Bailiff || BailiffOnDuty(colony) == null) return 1f;
        return Math.Max(0.1f, c.JobCode == Jobs.Farmer ? Config.BailiffFarmBoost : Config.BailiffWorkBoost);
    }

    /// <summary>The mood points a settler has from the bailiff watching over them; 0 for the bailiff and when there is none.</summary>
    int BailiffMoodFor(Colony colony, CitizenRecord c) =>
        c.JobCode != Jobs.Bailiff && BailiffOnDuty(colony) != null ? Config.BailiffMood : 0;

    /// <summary>Part of the colony tick: the bailiff answers wanderers, hands out jobs and lends workers, and on payday collects taxes and pays wages.</summary>
    void TickBailiff(Colony colony, double now)
    {
        var bailiff = BailiffOnDuty(colony);
        long ms = sapi.World.ElapsedMilliseconds;
        if (bailiff == null)
        {
            // B1.0.2 (review fix 10): lent workers still go home when their time is up, with no Bailiff on duty to send them.
            if (!lastBailiffLoanCheck.TryGetValue(colony.ColonyId, out long lastBack) || ms - lastBack >= BailiffJobCheckMs)
            {
                lastBailiffLoanCheck[colony.ColonyId] = ms;
                SendLentWorkersBack(colony, null, now);
            }
            return;
        }
        AnswerWanderers(colony, bailiff, now);

        if (colony.BailiffGivesJobs && (!lastBailiffJobCheck.TryGetValue(colony.ColonyId, out long last) || ms - last >= BailiffJobCheckMs))
        {
            lastBailiffJobCheck[colony.ColonyId] = ms;
            GiveOutJobs(colony, bailiff);
        }
        if (!lastBailiffLoanCheck.TryGetValue(colony.ColonyId, out long lastLoan) || ms - lastLoan >= BailiffJobCheckMs)
        {
            lastBailiffLoanCheck[colony.ColonyId] = ms;
            SendLentWorkersBack(colony, bailiff, now);
            if (colony.BailiffLendsWorkers) LendStuckWorkers(colony, bailiff, now);
        }
        // Taxes and wages on the first of each month (ColonyManager.Economy.cs).
        Payday(colony, bailiff, now);
    }

    /// <summary>Wanderers who have waited BailiffAnswerHours get the bailiff's answer, as the Bailiff tab says.</summary>
    void AnswerWanderers(Colony colony, CitizenRecord bailiff, double now)
    {
        if (colony.WandererRule == BailiffWanderers.Ask) return;
        double wait = Math.Max(0, Config.BailiffAnswerHours) / 24.0;
        foreach (var visitor in colony.Citizens.Where(c => c.Visitor && c.Alive).ToList())
        {
            double arrived = visitor.VisitorUntilTotalDays - Config.WandererWaitDays;
            if (now < arrived + wait) continue;
            bool welcome = colony.WandererRule switch
            {
                BailiffWanderers.Welcome => true,
                BailiffWanderers.IfBed => FreeBeds(colony) > 0,
                _ => false
            };
            // A full colony has no room for them whatever the rule says.
            if (welcome && Welcome(colony, visitor) == null)
            {
                Today(colony).Welcomed++;
                LogEvent(colony, "event-bailiff-welcomed", bailiff.Name, visitor.Name);
            }
            else
            {
                TurnAway(colony, visitor);
                Today(colony).TurnedAway++;
                LogEvent(colony, "event-bailiff-turned-away", bailiff.Name, visitor.Name);
            }
        }
    }

    /// <summary>Settlers the bailiff may put to work: grown, at home in the colony and without a job.</summary>
    IEnumerable<CitizenRecord> Jobless(Colony colony) =>
        colony.Citizens.Where(c => c.Alive && !c.Visitor && !c.IsChild && !c.WaitingForRoom && !c.IsDowned && c.JobCode == null && c.HomeJob == null && c.LoanJob == null);

    /// <summary>
    /// Gives each hut with a free place the jobless settler best at its job, through the job picker (0.207.0): the
    /// same order and choice as the Mayor and auto hiring. Huts whose worker has no tool and can't get one wait.
    /// </summary>
    void GiveOutJobs(Colony colony, CitizenRecord bailiff)
    {
        FillHuts(colony, (pick, hut, job) =>
        {
            Today(colony).JobsGiven++;
            LogEvent(colony, "event-bailiff-job", bailiff.Name, pick.Name, "@job-" + job, BuildingName(hut));
            TellMembers(colony, "createacolony:bailiff-gave-job", bailiff.Name, pick.Name, Lang.Get("createacolony:job-" + job));
        });
    }

    /// <summary>
    /// Watches each worker's hut status. One that has been stuck for BailiffStuckHours (no tool, nothing left to
    /// pick, everything in stock) is lent to the hut with a free place they are best at, or to hauling when there
    /// is none, for BailiffLendDays. Their own place stays theirs meanwhile.
    /// </summary>
    void LendStuckWorkers(Colony colony, CitizenRecord bailiff, double now)
    {
        double need = Math.Max(0, Config.BailiffStuckHours) / 24.0;
        foreach (var c in colony.Citizens.Where(c => c.Alive && !c.Visitor && !c.IsChild && !c.IsDowned && c.HomeJob == null && c.LoanJob == null
            && !c.OnPartTime && !KeepsPost(c.JobCode) && c.WorkplacePos != null).ToList())
        {
            var key = (colony.ColonyId, c.CitizenId);
            // A job a player gave by hand stays until the player changes it (0.201.0).
            if (c.JobSetByPlayer)
            {
                stuckSince.Remove(key);
                continue;
            }
            string status = WorkerStatus.GetValueOrDefault(c.CitizenId, "");
            if (!IsStuckStatus(status))
            {
                if (!PassingStatuses.Contains(status)) stuckSince.Remove(key);
                continue;
            }
            if (!stuckSince.TryGetValue(key, out double since))
            {
                stuckSince[key] = now;
                continue;
            }
            if (GetBuilding(colony, c.WorkplacePos!) is not { } home) continue;
            // A worker who only waits for a delivery keeps the job (0.201.0, PlaguePhreak): the Bailiff moves them after
            // BailiffWaitDays game days with nothing delivered and nothing made. Every delivery starts the wait again.
            bool waiting = WaitsForDelivery(colony, home, status);
            if (waiting && lastDelivery.TryGetValue((colony.ColonyId, home.BuildingId), out double delivered) && delivered > since)
            {
                stuckSince[key] = since = delivered;
            }
            if (now - since < (waiting ? BailiffWaitDaysOf(colony) : need)) continue;
            // Nobody is moved twice within BailiffMoveAgainDays.
            if (c.LastMovedTotalDays > 0 && now - c.LastMovedTotalDays < Math.Max(0, Config.BailiffMoveAgainDays)) continue;
            if (Lend(colony, bailiff, c, home, status, now, waiting)) stuckSince.Remove(key);
        }
    }

    /// <summary>True when something waits to be carried: a hut's spare things, or a request the warehouse can fill.</summary>
    bool HaulingNeeded(Colony colony)
    {
        if (FindHutJunk(colony) != null) return true;
        var stores = WarehouseContainers(colony).ToList();
        return colony.Requests.Any(r => r.Remaining > 0 && r.LeasedByCitizenId == 0 && CountItems(stores, Matcher(r.ItemCode)) > 0);
    }

    /// <summary>Lends a stuck worker to another hut, or to hauling. False when there is nowhere useful to send them (0.205.0, note 107).</summary>
    bool Lend(Colony colony, CitizenRecord bailiff, CitizenRecord c, Building home, string status, double now, bool waiting = false)
    {
        var target = colony.Buildings
            .Where(b => AutoStaffable(colony, b) && JobOf(b.Type) is { } job && job != c.JobCode && !KeepsPost(job)
                && IncapableOfJob(c, job) == null && FreePlaces(colony, b) > 0)
            .OrderByDescending(b => JobScore(c, JobOf(b.Type)!)).ThenBy(b => b.BuildingId).FirstOrDefault();
        // No hut has a place and nothing waits to be carried: lending them to hauling would only make them idle elsewhere.
        if (target == null && !HaulingNeeded(colony))
        {
            noLendWhy[(colony.ColonyId, c.CitizenId)] = "no hut has a free place and nothing needs carrying";
            return false;
        }
        noLendWhy.Remove((colony.ColonyId, c.CitizenId));
        // 0.216.0 (part-time workers, PlaguePhreak): the Bailiff gives a stuck worker a part-time place instead of lending it out;
        // it goes over while its own hut has nothing for it, and comes back on its own.
        if (target != null && Config.PartTimeWork && PartTimeSlots(target) > 0 && AddPartTime(colony, target, c) == null)
        {
            c.LastMovedTotalDays = now;
            Today(colony).Lent++;
            LogEvent(colony, "event-bailiff-parttime", bailiff.Name, c.Name, BuildingName(target));
            return true;
        }
        if (target != null && Config.PartTimeWork && PartTimeSlots(target) > 0) target = null;
        if (target == null && !HaulingNeeded(colony)) return false;
        c.LoanJob = c.JobCode;
        c.LoanWorkplacePos = c.WorkplacePos!.Copy();
        c.LentUntilTotalDays = now + Math.Max(0.05, Config.BailiffLendDays);
        c.LentWaiting = waiting;
        c.LastMovedTotalDays = now;
        Mod.Logger.Notification("[bailiff] {0}: {1} lent {2} from {3} to {4} ({5}{6})", colony.Name, bailiff.Name, c.Name, BuildingName(home),
            target != null ? BuildingName(target) : "hauling", status, waiting ? ", after waiting " + BailiffWaitDaysOf(colony) + " days for a delivery" : "");
        // No hut has room: they help with hauling, as jobless settlers do.
        c.JobCode = target != null ? JobOf(target.Type) : null;
        c.WorkplacePos = target?.HutPos.Copy();
        Today(colony).Lent++;
        if (target != null) LogEvent(colony, "event-bailiff-lent", bailiff.Name, c.Name, BuildingName(home), BuildingName(target), "@workstatus-" + status);
        else LogEvent(colony, "event-bailiff-lent-hauling", bailiff.Name, c.Name, BuildingName(home), "@workstatus-" + status);
        MarkDirty(colony);
        return true;
    }

    static bool IsAt(BlockPos? pos, Building hut) => pos != null && pos.Equals(hut.HutPos);

    /// <summary>Why the Bailiff could not move a stuck worker last time it tried, for the report (0.205.0, note 88).</summary>
    readonly Dictionary<(string, int), string> noLendWhy = new();

    /// <summary>Why a stuck worker has not been moved although the wait is over, or null.</summary>
    public string? NotMovedWhy(Colony colony, CitizenRecord c, double now)
    {
        if (BailiffOnDuty(colony) == null) return "the Bailiff is not on duty";
        if (!colony.BailiffLendsWorkers) return "moving stuck workers is turned off";
        if (c.LastMovedTotalDays > 0 && now - c.LastMovedTotalDays < Math.Max(0, Config.BailiffMoveAgainDays))
            return $"moved {(now - c.LastMovedTotalDays) * sapi.World.Calendar.HoursPerDay:0.#} game hours ago, not again so soon";
        if (c.IsDowned) return "downed";
        return noLendWhy.GetValueOrDefault((colony.ColonyId, c.CitizenId));
    }

    /// <summary>
    /// Lent workers whose time is up go back to their own hut, if their place there is still free; else they stay.
    /// B1.0.2: also with no Bailiff on duty (review fix 10; bailiff is null then), and a lent worker away part time ends
    /// that first, so it goes home to its real job (fix 9).
    /// </summary>
    void SendLentWorkersBack(Colony colony, CitizenRecord? bailiff, double now)
    {
        foreach (var c in colony.Citizens.Where(c => c.LoanJob != null).ToList())
        {
            var home = c.LoanWorkplacePos == null ? null : GetBuilding(colony, c.LoanWorkplacePos);
            // What the loan has them doing now: the loan hut's job, or hauling (null). Part time keeps it in HomeJob.
            string? loanWork = c.OnPartTime ? NullIfEmpty(c.HomeJob) : c.JobCode;
            // Back as soon as their own hut can work again (0.201.0): something it asked for has come, or nothing is
            // asked for any more. Otherwise when the day is up.
            bool early = false;
            if (now < c.LentUntilTotalDays)
            {
                if (home == null) continue;
                double lentAt = c.LentUntilTotalDays - Math.Max(0.05, Config.BailiffLendDays);
                early = lastDelivery.TryGetValue((colony.ColonyId, home.BuildingId), out double delivered) && delivered > lentAt
                    || c.LentWaiting && RequestsOf(colony, home).Count == 0
                    // Lent to hauling and nothing needs carrying (0.205.0, note 107).
                    || loanWork == null && !HaulingNeeded(colony);
                if (!early) continue;
            }
            string homeJob = c.LoanJob!;
            if (early) Mod.Logger.Notification("[bailiff] {0}: {1} goes back to {2} early, it can work again", colony.Name, c.Name, BuildingName(home!));
            ClearLoan(c);
            MarkDirty(colony);
            if (!c.Alive || home == null || home.Removing || JobOf(home.Type) != homeJob || FreePlaces(colony, home) <= 0) continue;
            if (c.OnPartTime) EndPartTime(colony, c, "its loan is over: back to its own hut");
            c.JobCode = homeJob;
            c.WorkplacePos = home.HutPos.Copy();
            // Never a part-time place at its own hut.
            c.PartTimeHuts.RemoveAll(p => p.Equals(home.HutPos));
            c.MayorPartTimeHuts.RemoveAll(p => p.Equals(home.HutPos));
            if (bailiff != null) LogEvent(colony, "event-bailiff-back", bailiff.Name, c.Name, BuildingName(home));
            else LogEvent(colony, "event-lent-back", c.Name, BuildingName(home));
        }
    }

    /// <summary>
    /// How good a settler would be at a job (the job picker, 0.207.0): its skill level, a passion for it counting as
    /// more, and a job they like or dislike counting one level up or down (JobLikeWeight).
    /// </summary>
    int JobScore(CitizenRecord c, string job)
    {
        int like = JobLike(c, job) * Config.JobLikeWeight;
        if (SkillForJob(job) is not { } skill) return like;
        return SkillLevel(c, skill.Code) * 10 + c.Passions.GetValueOrDefault(skill.Code) * 15 + like;
    }

    /// <summary>Today's line of the ledger, added if needed; old days drop off.</summary>
    LedgerDay Today(Colony colony)
    {
        int today = (int)sapi.World.Calendar.TotalDays;
        var day = colony.Ledger.Count > 0 && colony.Ledger[^1].Day == today ? colony.Ledger[^1] : null;
        if (day == null)
        {
            day = new LedgerDay { Day = today };
            colony.Ledger.Add(day);
            if (colony.Ledger.Count > LedgerDays) colony.Ledger.RemoveRange(0, colony.Ledger.Count - LedgerDays);
        }
        MarkDirty(colony);
        return day;
    }

    /// <summary>
    /// The estate report for the Bailiff tab: one line per hut with who works there and what they are doing or
    /// waiting on, huts nobody works at, then the fields and the jobless.
    /// </summary>
    public List<string> EstateReport(Colony colony)
    {
        var lines = new List<string>();
        foreach (var hut in colony.Buildings.Where(b => JobOf(b.Type) != null && !b.Removing).OrderBy(b => b.Level < 1).ThenBy(b => b.BuildingId))
        {
            string name = BuildingName(hut);
            if (hut.Level < 1)
            {
                lines.Add(Lang.Get("createacolony:estate-not-built", name));
                continue;
            }
            var workers = WorkersAt(colony, hut);
            double now = sapi.World.Calendar.TotalDays;
            foreach (var away in colony.Citizens.Where(c => c.Alive && (IsAt(c.LoanWorkplacePos, hut) || c.LoanJob == null && c.OnPartTime && IsAt(c.HomeWorkplacePos, hut))))
            {
                if (away.LoanJob == null)
                {
                    lines.Add(name + ": " + away.Name + " is " + PartTimeLine(colony, away));
                    continue;
                }
                var at = away.WorkplacePos == null ? null : GetBuilding(colony, away.WorkplacePos);
                int hours = (int)Math.Ceiling(Math.Max(0, away.LentUntilTotalDays - now) * sapi.World.Calendar.HoursPerDay);
                lines.Add(at != null ? Lang.Get("createacolony:estate-lent", name, away.Name, BuildingName(at), hours)
                    : Lang.Get("createacolony:estate-lent-hauling", name, away.Name, hours));
            }
            if (workers.Count == 0 && colony.Citizens.Any(c => IsAt(c.HomeWorkplacePos, hut) || IsAt(c.LoanWorkplacePos, hut))) continue;
            if (workers.Count == 0)
            {
                lines.Add(Lang.Get("createacolony:estate-no-worker", name));
                continue;
            }
            foreach (var w in workers)
            {
                string status = WorkerStatus.TryGetValue(w.CitizenId, out var ws) ? ws : WorkStatus.TryGetValue(hut.BuildingId, out var s) ? s : "";
                string what = IsBrokenDown(w) ? Lang.Get("createacolony:estate-sulking")
                    : w.IsDowned ? Lang.Get("createacolony:estate-downed")
                    : status.Length > 0 ? Lang.Get("createacolony:workstatus-" + status) : Lang.Get("createacolony:estate-working");
                lines.Add(Lang.Get("createacolony:estate-worker", name, w.Name, what));
            }
        }
        int farmers = colony.Citizens.Count(c => c.Alive && c.JobCode == Jobs.Farmer);
        lines.Add(Lang.Get("createacolony:estate-fields", colony.Fields.Count, farmers));
        var idle = Jobless(colony).Select(c => c.Name).ToList();
        if (idle.Count > 0) lines.Add(Lang.Get("createacolony:estate-jobless", string.Join(", ", idle)));
        return lines;
    }
}
