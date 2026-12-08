using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace CreateAColony.Colonies;

/// <summary>
/// Part-time workers (0.216.0, design approved by PlaguePhreak 23:39). Every hut has one full-time place and two part-time
/// places. A settler works full time at its own hut and part time at up to two others: when its own hut has nothing
/// for it to do (waiting for seeds or a delivery, everything in stock, crops growing, nothing to hunt) for
/// PartTimeIdleHours, it goes to the first of its part-time huts that has work and does that hut's job there, by that
/// job's rules. PartTimeChecksPerDay times a working day it looks whether its own hut has work again (something it
/// waited for came) and goes back. A settler with no job of its own is a part-timer all day. The Mayor fills empty
/// part-time places with the settlers who stand idle most; players set them on the hut's Workers tab. It replaces the
/// Bailiff's lending of stuck workers: the Bailiff now gives them part-time places instead.
/// </summary>
public partial class ColonyManager
{
    /// <summary>Part-time places at a hut (beside its full-time places).</summary>
    public int PartTimeSlots(Building hut) => Config.PartTimeWork && JobOf(hut.Type) != null && !KeepsPost(JobOf(hut.Type))
        // 0.217.8 (PlaguePhreak 06:58): the Cook's Hut has its Cook and an apprentice, never part-timers.
        && hut.Type != BuildingTypes.Cook ? Math.Max(0, Config.PartTimePlaces) : 0;

    /// <summary>The settlers with a part-time place at this hut.</summary>
    public List<CitizenRecord> PartTimersOf(Colony colony, Building hut) =>
        colony.Citizens.Where(c => c.Alive && c.PartTimeHuts.Any(p => p.Equals(hut.HutPos))).OrderBy(c => c.CitizenId).ToList();

    /// <summary>The settler's own hut: where it works full time, also while it is away part time.</summary>
    public Building? OwnHutOf(Colony colony, CitizenRecord c)
    {
        var pos = c.OnPartTime ? c.HomeWorkplacePos : c.WorkplacePos;
        return pos == null ? null : GetBuilding(colony, pos);
    }

    /// <summary>
    /// True for the settler's own hut, and (B1.0.2, review fix 9) the hut it was lent away from: never a part-time place
    /// at either.
    /// </summary>
    bool IsOwnHut(Colony colony, CitizenRecord c, Building hut) =>
        OwnHutOf(colony, c) == hut || c.LoanWorkplacePos != null && c.LoanWorkplacePos.Equals(hut.HutPos);

    /// <summary>Gives a settler a part-time place at the hut. Returns a lang key on failure.</summary>
    public string? AddPartTime(Colony colony, Building hut, CitizenRecord c)
    {
        string? job = JobOf(hut.Type);
        if (job == null || PartTimeSlots(hut) == 0 || !c.Alive || c.IsChild || c.Visitor) return "createacolony:bad-building";
        if (c.PartTimeHuts.Any(p => p.Equals(hut.HutPos))) return null;
        if (IsOwnHut(colony, c, hut)) return "createacolony:parttime-own-hut";
        if (KeepsPost(RealJobOf(c)) && RealJobOf(c) != null) return "createacolony:parttime-keeps-post";
        if (IncapableOfJob(c, job) != null) return "createacolony:job-incapable";
        if (PartTimersOf(colony, hut).Count >= PartTimeSlots(hut)) return "createacolony:parttime-full";
        if (c.PartTimeHuts.Count >= Math.Max(1, Config.PartTimeHutsPerSettler)) return "createacolony:parttime-too-many";
        c.PartTimeHuts.Add(hut.HutPos.Copy());
        MarkDirty(colony);
        return null;
    }

    /// <summary>Takes a settler's part-time place at the hut away (and sends it home if it works there now).</summary>
    public string? RemovePartTime(Colony colony, Building hut, CitizenRecord c)
    {
        c.PartTimeHuts.RemoveAll(p => p.Equals(hut.HutPos));
        if (c.OnPartTime && c.WorkplacePos != null && c.WorkplacePos.Equals(hut.HutPos)) EndPartTime(colony, c, "its part-time place was taken away");
        MarkDirty(colony);
        return null;
    }

    /// <summary>0.217.4: a player took one of this settler's part-time places away lately, so the Mayor leaves it out.</summary>
    public bool MayorPartTimePaused(CitizenRecord c) => c.NoMayorPartTimeUntilDays > sapi.World.Calendar.TotalDays;

    /// <summary>0.217.4 (job window): a player gave a part-time place; it is the player's, not the Mayor's.</summary>
    public string? PlayerAddsPartTime(Colony colony, Building hut, CitizenRecord c)
    {
        if (!c.PartTimeMarked)
        {
            // An old save's places are the Mayor's (as in FillPartTimePlaces); the new one is not.
            c.PartTimeMarked = true;
            foreach (var p in c.PartTimeHuts) if (!c.MayorPartTimeHuts.Any(m => m.Equals(p))) c.MayorPartTimeHuts.Add(p.Copy());
        }
        string? error = AddPartTime(colony, hut, c);
        if (error == null && c.MayorPartTimeHuts.RemoveAll(m => m.Equals(hut.HutPos)) > 0) MarkDirty(colony);
        return error;
    }

    /// <summary>0.217.4 (job window, PlaguePhreak): a player took a part-time place away; no Mayor's places for PartTimeRemovedDays.</summary>
    public string? PlayerRemovesPartTime(Colony colony, Building hut, CitizenRecord c)
    {
        c.MayorPartTimeHuts.RemoveAll(m => m.Equals(hut.HutPos));
        string? error = RemovePartTime(colony, hut, c);
        if (Config.PartTimeRemovedDays > 0)
        {
            c.NoMayorPartTimeUntilDays = sapi.World.Calendar.TotalDays + Config.PartTimeRemovedDays;
            Diary(c, $"a player took its part-time place at the {BuildingName(hut)} away; the Mayor gives it none for {Config.PartTimeRemovedDays:0.#} days");
        }
        MarkDirty(colony);
        return error;
    }

    /// <summary>
    /// 0.217.4 (job window): for each job, the first hut of that job where this settler could get a part-time place now
    /// (a free place, not its own hut, not one it already has). Empty when it has no places left.
    /// </summary>
    public List<(string Job, int BuildingId)> OpenPartTimeJobs(Colony colony, CitizenRecord c)
    {
        var list = new List<(string, int)>();
        if (!Config.PartTimeWork || !c.Alive || c.IsChild || c.Visitor || c.PartTimeHuts.Count >= Math.Max(1, Config.PartTimeHutsPerSettler)) return list;
        string? main = RealJobOf(c);
        if (main != null && KeepsPost(main)) return list;
        foreach (var hut in colony.Buildings.OrderBy(b => b.BuildingId))
        {
            if (JobOf(hut.Type) is not { } job || list.Any(l => l.Item1 == job)) continue;
            if (IsOwnHut(colony, c, hut) || PartTimeSlots(hut) == 0 || PartTimersOf(colony, hut).Count >= PartTimeSlots(hut)) continue;
            if (c.PartTimeHuts.Any(p => p.Equals(hut.HutPos)) || IncapableOfJob(c, job) != null) continue;
            list.Add((job, hut.BuildingId));
        }
        return list;
    }

    static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>Since when (total hours) each settler has had nothing to do where it works now, and how idle it has been lately.</summary>
    readonly Dictionary<(string, int), double> idleSince = new();
    readonly Dictionary<(string, int), double> idleHours = new();
    /// <summary>Part-time huts a settler found without work, until when (total hours).</summary>
    readonly Dictionary<(string, int, int), double> partHutIdle = new();
    /// <summary>When each settler went part time, and whether its own hut was then waiting for a delivery.</summary>
    readonly Dictionary<(string, int), (double Hours, bool Waiting)> partTimeLeft = new();
    readonly Dictionary<string, double> lastPartTimeTick = new();
    readonly Dictionary<string, double> lastPartTimeFill = new();

    double PartTimeCheckHours => Math.Max(0.5, (BedHour - 6.0) / Math.Max(1, Config.PartTimeChecksPerDay));

    /// <summary>Part of the colony tick: settlers go part time, come back, and the Mayor fills empty part-time places.</summary>
    void TickPartTime(Colony colony)
    {
        if (!Config.PartTimeWork) return;
        double hours = sapi.World.Calendar.TotalHours;
        double dt = lastPartTimeTick.TryGetValue(colony.ColonyId, out double last) ? Math.Clamp(hours - last, 0, 1) : 0;
        lastPartTimeTick[colony.ColonyId] = hours;
        foreach (var c in colony.Citizens.Where(c => c.Alive && !c.Visitor && !c.IsChild && !c.WaitingForRoom && c.ApprenticeAt == null).ToList())
        {
            var key = (colony.ColonyId, c.CitizenId);
            int before = c.PartTimeHuts.Count;
            c.PartTimeHuts.RemoveAll(p => GetBuilding(colony, p) is not { Removing: false } b || PartTimeSlots(b) == 0);
            if (c.PartTimeHuts.Count != before) MarkDirty(colony);
            string status = WorkerStatus.GetValueOrDefault(c.CitizenId, "");
            // 0.217.3 (bug 62): a worker on its way to fetch what its hut waits for is busy, not idle (Oliver, needing
            // sticks, went part time 20 seconds after setting off to fetch them).
            bool idle = c.JobCode == null ? !c.OnPartTime
                : IsStuckStatus(status) && !colony.Requests.Any(r => r.LeasedByCitizenId == c.CitizenId && r.Remaining > 0)
                    && OverdueOwnRequest(colony, c) == null && !HutWorkInProgress(colony, c);
            if (idle) idleHours[key] = idleHours.GetValueOrDefault(key) + dt;
            else idleHours[key] = idleHours.GetValueOrDefault(key) * Math.Max(0, 1 - dt / 24);
            if (!idle) idleSince.Remove(key);
            else if (!idleSince.ContainsKey(key)) idleSince[key] = hours;
            double idleFor = idle ? hours - idleSince[key] : 0;
            if (c.IsDowned || IsBrokenDown(c)) continue;
            if (c.OnPartTime) KeepPartTime(colony, c, hours, idleFor);
            else if (c.PartTimeHuts.Count > 0 && hours >= c.PartTimeCheckAtHours)
            {
                bool jobless = c.JobCode == null;
                if (jobless || !KeepsPost(c.JobCode) && idleFor >= Config.PartTimeIdleHours) TryPartTime(colony, c, hours, status);
            }
        }
        if (!lastPartTimeFill.TryGetValue(colony.ColonyId, out double filled) || hours - filled >= 1)
        {
            lastPartTimeFill[colony.ColonyId] = hours;
            if (MayorOnDuty(colony) != null && colony.MayorMode != 0) FillPartTimePlaces(colony);
        }
    }

    /// <summary>Sends the settler to the first of its part-time huts that has not been found idle lately. True if it went.</summary>
    bool TryPartTime(Colony colony, CitizenRecord c, double hours, string ownStatus)
    {
        foreach (var pos in c.PartTimeHuts)
        {
            if (GetBuilding(colony, pos) is not { } hut || !Staffable(hut) || JobOf(hut.Type) is not { } job) continue;
            if (partHutIdle.TryGetValue((colony.ColonyId, c.CitizenId, hut.BuildingId), out double until) && hours < until) continue;
            if (IncapableOfJob(c, job) != null) continue;
            // Test 9 bug 2: never take the only field or work spot from the hut's own worker.
            if (OwnWorkerNeedsSpot(colony, hut, c)) continue;
            var own = c.WorkplacePos == null ? null : GetBuilding(colony, c.WorkplacePos);
            bool waiting = own != null && WaitsForDelivery(colony, own, ownStatus);
            if (!c.OnPartTime)
            {
                // B1.0.2 (review fix 9): a lent worker keeps its loan (and its real job) in LoanJob; HomeJob only holds
                // what it leaves for part time.
                c.HomeJob = c.JobCode ?? "";
                c.HomeWorkplacePos = c.WorkplacePos?.Copy();
                partTimeLeft[(colony.ColonyId, c.CitizenId)] = (hours, waiting);
            }
            c.JobCode = job;
            c.WorkplacePos = hut.HutPos.Copy();
            c.WorkRole = 0;
            c.OnPartTime = true;
            c.PartTimeCheckAtHours = hours + PartTimeCheckHours;
            idleSince.Remove((colony.ColonyId, c.CitizenId));
            // 0.218.2: no status yet showed the raw key "createacolony:workstatus-" in the diary.
            string why = own == null ? "no job of its own" : string.IsNullOrEmpty(ownStatus) ? "own hut has nothing to do"
                : "own hut: " + Lang.Get("createacolony:workstatus-" + ownStatus);
            Diary(c, "went part time to the " + BuildingName(hut) + " (" + why + ")");
            SetNote(c, Lang.Get("createacolony:note-parttime", BuildingName(hut)), 600);
            if (PathDebug) Mod.Logger.Notification("[parttime] {0}: {1} part time at {2} ({3})", colony.Name, c.Name, BuildingName(hut), why);
            MarkDirty(colony);
            return true;
        }
        c.PartTimeCheckAtHours = hours + PartTimeCheckHours / 2;
        return false;
    }

    /// <summary>While part time: on to the next part-time hut when this one runs dry, home when its own hut has work again.</summary>
    void KeepPartTime(Colony colony, CitizenRecord c, double hours, double idleFor)
    {
        var part = c.WorkplacePos == null ? null : GetBuilding(colony, c.WorkplacePos);
        if (part == null || part.Removing || !c.PartTimeHuts.Any(p => p.Equals(part.HutPos)))
        {
            EndPartTime(colony, c, "the part-time place is gone");
            return;
        }
        // Test 9 bug 2 (PlaguePhreak 13:01): the hut's own worker is back and wants the work: the part-timer steps aside.
        if (OwnWorkerNeedsSpot(colony, part, c))
        {
            partHutIdle[(colony.ColonyId, c.CitizenId, part.BuildingId)] = hours + PartTimeCheckHours;
            Diary(c, "steps aside at the " + BuildingName(part) + ": its own worker is back");
            foreach (var f in colony.Fields.Where(f => f.FarmerCitizenId == c.CitizenId)) f.FarmerCitizenId = 0;
            if (!TryPartTime(colony, c, hours, "")) EndPartTime(colony, c, "the " + BuildingName(part) + "'s own worker is back");
            return;
        }
        // Bug 58 (0.217.0, test 6.2): stuck at a part-time hut that can't work ("needs sticks"): when no other hut or the
        // warehouse can spare what it waits for (she would fetch it herself), she moves on after PartTimeStuckHours.
        bool stuckNoSpare = idleFor >= Math.Max(0.05, Config.PartTimeStuckHours)
            && IsStuckStatus(WorkerStatus.GetValueOrDefault(c.CitizenId, "")) && OverdueOwnRequest(colony, c) == null;
        if (idleFor >= Config.PartTimeIdleHours || stuckNoSpare)
        {
            if (stuckNoSpare && idleFor < Config.PartTimeIdleHours)
                Diary(c, "nothing to work with at the " + BuildingName(part) + " and no hut can spare it: tries the next part-time place");
            partHutIdle[(colony.ColonyId, c.CitizenId, part.BuildingId)] = hours + PartTimeCheckHours;
            if (!TryPartTime(colony, c, hours, "")) EndPartTime(colony, c, "nothing to do at the " + BuildingName(part) + " either");
            return;
        }
        if (hours < c.PartTimeCheckAtHours) return;
        c.PartTimeCheckAtHours = hours + PartTimeCheckHours;
        var own = c.HomeWorkplacePos == null ? null : GetBuilding(colony, c.HomeWorkplacePos);
        if (own == null) return; // no job of its own: stays a part-timer all day
        // Test 9.1 bug 24: in a food emergency the food hut comes first.
        if (FoodEmergency(colony) && c.EmergencyPlace != null && c.EmergencyPlace.Equals(part.HutPos)) return;
        if (OwnHutHasWork(colony, c, own)) EndPartTime(colony, c, "its own hut has work again");
    }

    /// <summary>
    /// Test 9 bug 2: true when the hut's own full-time worker is there (not away part time) and has nothing to do, or the
    /// hut is a Farmer's Hut with one field or fewer: then a part-timer would take its only work.
    /// </summary>
    bool OwnWorkerNeedsSpot(Colony colony, Building hut, CitizenRecord partTimer)
    {
        if (!Config.PartTimersStepAside) return false;
        var owners = WorkersAt(colony, hut).Where(w => w != partTimer && !w.OnPartTime && !w.IsDowned).ToList();
        if (owners.Count == 0) return false;
        if (hut.Type == BuildingTypes.Farmer && colony.Fields.Count <= 1) return true;
        return owners.Any(w => IsStuckStatus(WorkerStatus.GetValueOrDefault(w.CitizenId, "")));
    }

    /// <summary>
    /// Whether the settler's own hut can use it again: when it left waiting for a delivery, only once something came or
    /// nothing is asked for any more; otherwise (crops growing, nothing to hunt, stock full) it goes and looks.
    /// </summary>
    bool OwnHutHasWork(Colony colony, CitizenRecord c, Building own)
    {
        if (!partTimeLeft.TryGetValue((colony.ColonyId, c.CitizenId), out var left) || !left.Waiting) return true;
        double leftDays = left.Hours / sapi.World.Calendar.HoursPerDay;
        return lastDelivery.TryGetValue((colony.ColonyId, own.BuildingId), out double delivered) && delivered > leftDays
            || RequestsOf(colony, own).Count == 0;
    }

    /// <summary>Back to its own job and hut (or to no job, for a settler without one).</summary>
    public void EndPartTime(Colony colony, CitizenRecord c, string why)
    {
        if (!c.OnPartTime) return;
        var part = c.WorkplacePos == null ? null : GetBuilding(colony, c.WorkplacePos);
        c.JobCode = NullIfEmpty(c.HomeJob);
        c.WorkplacePos = c.HomeWorkplacePos?.Copy();
        c.HomeJob = null;
        c.HomeWorkplacePos = null;
        c.OnPartTime = false;
        ReleaseForageClaim(c.EntityId);
        c.WorkRole = 0;
        double hours = sapi.World.Calendar.TotalHours;
        // Not straight back out again: it gives its own hut a while first.
        c.PartTimeCheckAtHours = hours + (c.JobCode == null ? PartTimeCheckHours / 2 : Math.Max(Config.PartTimeIdleHours, 0.5));
        partTimeLeft.Remove((colony.ColonyId, c.CitizenId));
        idleSince.Remove((colony.ColonyId, c.CitizenId));
        Diary(c, "back from part-time work" + (part != null ? " at the " + BuildingName(part) : "") + ": " + why);
        if (PathDebug) Mod.Logger.Notification("[parttime] {0}: {1} back ({2})", colony.Name, c.Name, why);
        MarkDirty(colony);
    }

    /// <summary>
    /// The Mayor's part-time places (0.217.3, bug 62, approved by PlaguePhreak 03:25). Before, every empty place at every hut was
    /// filled in build order with any idle settler, so the Forester's Hut, which one forester keeps up with, always got
    /// a second. Now:
    /// - places go only to huts the colony waits on: another hut has an open request this hut makes or gathers, open
    ///   at least PartTimeWaitHours, longest wait first, and the hut's own worker is busy or missing (can't keep up);
    /// - a jobless settler who fits a free full-time place gets that job first, not a part-time place;
    /// - a settler whose job a player set is never given part-time places by the Mayor;
    /// - the Mayor takes back its places at huts that no longer need help, and from player-set workers.
    /// Places a player gave on the Workers tab are left alone.
    /// </summary>
    void FillPartTimePlaces(Colony colony)
    {
        double hours = sapi.World.Calendar.TotalHours;
        foreach (var c in colony.Citizens.Where(c => c.Alive))
        {
            if (!c.PartTimeMarked)
            {
                // Saves from 0.216-0.217.2: every place there was given by the Mayor.
                c.PartTimeMarked = true;
                foreach (var p in c.PartTimeHuts) if (!c.MayorPartTimeHuts.Any(m => m.Equals(p))) c.MayorPartTimeHuts.Add(p.Copy());
                MarkDirty(colony);
            }
            int before = c.MayorPartTimeHuts.Count;
            c.MayorPartTimeHuts.RemoveAll(m => !c.PartTimeHuts.Any(p => p.Equals(m)));
            if (c.MayorPartTimeHuts.Count != before) MarkDirty(colony);
        }

        // 0.217.5 (bug 65): a herder hut with no animals of its kinds about has no work for anyone.
        var needs = colony.Buildings.Where(b => AutoStaffable(colony, b) && PartTimeSlots(b) > 0 && HerdHutHasAnimals(b))
            .Select(b => (Hut: b, Wait: PartTimeHelpWait(colony, b, hours))).ToList();

        // Take back the Mayor's places that are no longer needed.
        foreach (var c in colony.Citizens.Where(c => c.Alive && c.MayorPartTimeHuts.Count > 0).ToList())
        {
            foreach (var pos in c.MayorPartTimeHuts.ToList())
            {
                var hut = GetBuilding(colony, pos);
                // 0.220.0: the opening's fixed places (the Craftsman at the farm) stay.
                if (IsOpeningPartTime(colony, c, hut)) continue;
                bool needed = hut != null && needs.Any(n => n.Hut == hut && n.Wait > 0);
                if (needed && !c.JobSetByPlayer && !FitsFreeJob(colony, c)) continue;
                c.MayorPartTimeHuts.RemoveAll(m => m.Equals(pos));
                if (hut != null)
                {
                    RemovePartTime(colony, hut, c);
                    Diary(c, "the Mayor took back its part-time place at the " + BuildingName(hut) + (c.JobSetByPlayer ? " (job set by a player)" : needed ? " (a full-time job is free)" : " (the hut no longer needs help)"));
                }
                else c.PartTimeHuts.RemoveAll(p => p.Equals(pos));
                MarkDirty(colony);
            }
        }

        foreach (var (hut, wait) in needs.Where(n => n.Wait > 0).OrderByDescending(n => n.Wait).ThenBy(n => n.Hut.BuildingId).ToList())
        {
            if (PartTimersOf(colony, hut).Count >= PartTimeSlots(hut)) continue;
            string job = JobOf(hut.Type)!;
            var pick = colony.Citizens
                .Where(c => c.Alive && !c.Visitor && !c.IsChild && !c.WaitingForRoom && !c.IsDowned && !c.JobSetByPlayer
                    && c.PartTimeHuts.Count < Math.Max(1, Config.PartTimeHutsPerSettler) && !c.PartTimeHuts.Any(p => p.Equals(hut.HutPos))
                    && !IsOwnHut(colony, c, hut) && !(KeepsPost(RealJobOf(c)) && RealJobOf(c) != null)
                    && IncapableOfJob(c, job) == null
                    && !FitsFreeJob(colony, c) && !MayorPartTimePaused(c)
                    && idleHours.GetValueOrDefault((colony.ColonyId, c.CitizenId)) >= Config.PartTimeMayorIdleHours)
                // B1.0.5 (Test 10 Q25): the Mayor is the Hunter only when nobody else can be.
            .OrderBy(c => job == Jobs.Hunter && IsWorkingMayor(colony, c) ? 1 : 0)
            .ThenByDescending(c => idleHours.GetValueOrDefault((colony.ColonyId, c.CitizenId)))
                .ThenByDescending(c => JobScore(c, job)).FirstOrDefault();
            if (pick == null) continue;
            if (AddPartTime(colony, hut, pick) != null) continue;
            pick.MayorPartTimeHuts.Add(hut.HutPos.Copy());
            Diary(pick, "the Mayor gave a part-time place at the " + BuildingName(hut) + $" (the colony has waited {wait:0.#} h for what it makes)");
            if (MayorOf(colony) is { } mayor) LogEvent(colony, "event-mayor-parttime", mayor.Name, pick.Name, BuildingName(hut));
        }
    }

    /// <summary>
    /// Game hours the colony has waited on this hut (0.217.3, bug 62): the oldest open request by another hut for
    /// something it makes or gathers, open at least PartTimeWaitHours, while its own worker is busy or missing. 0 when
    /// the hut needs no help.
    /// </summary>
    double PartTimeHelpWait(Colony colony, Building hut, double hours)
    {
        if (JobOf(hut.Type) is not { } job) return 0;
        // Its own worker stands idle: a part-timer would stand idle beside it.
        var workers = WorkersAt(colony, hut).Where(w => !w.OnPartTime).ToList();
        if (workers.Count > 0 && workers.All(w => IsStuckStatus(WorkerStatus.GetValueOrDefault(w.CitizenId, "")))) return 0;
        string tag = RequestTag(hut);
        var kinds = MakerKinds(colony, hut).ToList();
        double longest = 0;
        foreach (var r in colony.Requests)
        {
            if (r.Remaining <= 0 || r.RequestedBy == tag && !IsBuildRequest(colony, r)) continue;
            if (!requestSeen.TryGetValue(r.RequestId, out double since)) continue;
            double waited = hours - since;
            if (waited < Math.Max(0, Config.PartTimeWaitHours) || waited <= longest) continue;
            var match = Matcher(r.ItemCode);
            if (kinds.Any(k => match(k.Sample)) || Gathers(hut.Type, r.ItemCode)) longest = waited;
        }
        return longest;
    }

    /// <summary>
    /// 0.217.3 (PlaguePhreak 03:33): the settler's own hut has work under way that it tends: a Potter's pit kiln being built,
    /// ready or burning. It stays home for it, not off part time.
    /// </summary>
    bool HutWorkInProgress(Colony colony, CitizenRecord c)
    {
        if (c.OnPartTime || c.WorkplacePos == null || GetBuilding(colony, c.WorkplacePos) is not { } hut) return false;
        return hut.Type == BuildingTypes.Potter
            && Kilns(colony, hut).Any(k => k.State is KilnState.Building or KilnState.Ready or KilnState.Lit);
    }

    /// <summary>True when a jobless settler fits a free full-time place (it gets that job first, not part-time work).</summary>
    bool FitsFreeJob(Colony colony, CitizenRecord c)
    {
        if (RealJobOf(c) != null) return false;
        return FreeFullTimePlaceFits(colony, c);
    }

    /// <summary>0.218.0 (review N4): a free full-time place this grown settler could take, whatever it does now.</summary>
    public bool FreeFullTimePlaceFits(Colony colony, CitizenRecord c)
    {
        if (c.IsChild || c.Visitor) return false;
        return colony.Buildings.Any(b => AutoStaffable(colony, b) && b.TakesAutoHires && !b.IsStation && JobOf(b.Type) is { } job
            && job != Jobs.Priest && job != Jobs.Bailiff && job != Jobs.Mayor && FreePlaces(colony, b) > 0 && IncapableOfJob(c, job) == null);
    }

    /// <summary>A line for the report: who works part time where, and what their own hut is doing.</summary>
    public string PartTimeLine(Colony colony, CitizenRecord c)
    {
        if (!c.OnPartTime) return "";
        var part = c.WorkplacePos == null ? null : GetBuilding(colony, c.WorkplacePos);
        var own = c.HomeWorkplacePos == null ? null : GetBuilding(colony, c.HomeWorkplacePos);
        return "part-time at the " + (part == null ? "?" : BuildingName(part)) + (own == null ? " (no job of its own)" : " (own hut: " + BuildingName(own) + ")");
    }
}
