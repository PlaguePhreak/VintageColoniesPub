using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.MathTools;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.217.8 (PlaguePhreak, 6 Dec 06:49-06:58): the Cook's Apprentice. Each Cook's Hut takes one apprentice, a child or a
/// grown settler. Free settlers ask a Cook to take them on, and the Cook says yes when it has no apprentice and is
/// not too unhappy; a player can also name one in the job window. The apprentice fetches what the Cook's Hut asked
/// for, brings blood from the Butcher's barrel for the blood dishes, and feeds the kitchen fires
/// (AiTaskSettlerApprentice). It learns cooking, faster while the Cook's cooking level is at least twice its own.
/// Children work only outside lessons, near town, and never in a raid. A grown apprentice has the job code
/// "cookapprentice" and no workplace (it does not take the Cook's place at the hut); a child keeps no job code.
/// </summary>
public partial class ColonyManager
{
    /// <summary>The Cook's Hut the settler is the apprentice at, or null.</summary>
    public Building? ApprenticeHut(Colony colony, CitizenRecord c) =>
        c.ApprenticeAt != null && GetBuilding(colony, c.ApprenticeAt) is { Type: BuildingTypes.Cook, Removing: false } hut ? hut : null;

    /// <summary>The living apprentice of this Cook's Hut, or null.</summary>
    public CitizenRecord? ApprenticeOf(Colony colony, Building hut) =>
        colony.Citizens.Find(c => c.Alive && c.ApprenticeAt != null && c.ApprenticeAt.Equals(hut.HutPos));

    /// <summary>True when the apprentice may work now: not downed or broken down; a child only outside lessons and with no raid on.</summary>
    public bool ApprenticeWorksNow(Colony colony, CitizenRecord c)
    {
        if (!Config.CookApprentices || c.ApprenticeAt == null || !c.Alive || c.IsDowned || IsBrokenDown(c)) return false;
        if (c.IsChild)
        {
            if (RaidOn(colony) != null) return false;
            if (LessonTime() && SchoolFor(colony, c) != null) return false;
        }
        return true;
    }

    /// <summary>
    /// Makes the settler the apprentice at this Cook's Hut (or the first one with no apprentice). Returns an error
    /// lang key, or null when it worked.
    /// </summary>
    public string? MakeApprentice(Colony colony, CitizenRecord c, Building? hut, bool byPlayer)
    {
        if (!Config.CookApprentices) return "createacolony:apprentice-off";
        if (!c.Alive || c.Visitor || c.WaitingForRoom) return "createacolony:bad-citizen";
        hut ??= colony.Buildings.Where(b => b.Type == BuildingTypes.Cook && !b.Removing && ApprenticeOf(colony, b) is null)
            .OrderBy(b => b.BuildingId).FirstOrDefault();
        if (hut == null) return "createacolony:apprentice-no-place";
        if (ApprenticeOf(colony, hut) is { } other && other != c) return "createacolony:apprentice-no-place";
        if (!c.IsChild)
        {
            EndLoan(c);
            c.JobCode = Jobs.CookApprentice;
            c.WorkplacePos = null;
            c.JobSetByPlayer = byPlayer;
        }
        c.ApprenticeAt = hut.HutPos.Copy();
        Diary(c, "became the Cook's Apprentice at the " + BuildingName(hut) + (byPlayer ? " (set by a player)" : ""));
        MarkDirty(colony);
        return null;
    }

    /// <summary>Ends the apprenticeship (the hut is gone, another job was given, or a player took it away).</summary>
    public void EndApprentice(Colony colony, CitizenRecord c, string why)
    {
        if (c.ApprenticeAt == null) return;
        c.ApprenticeAt = null;
        if (c.JobCode == Jobs.CookApprentice) c.JobCode = null;
        Diary(c, "is no longer the Cook's Apprentice: " + why);
        MarkDirty(colony);
    }

    readonly System.Collections.Generic.Dictionary<string, double> lastApprenticeTick = new();

    /// <summary>
    /// Part of the colony tick, every few game minutes: apprenticeships that ended are tidied up, a child who grew
    /// up keeps its apprenticeship as its job, and a free settler asks a Cook with no apprentice to take them on.
    /// </summary>
    void TickApprentices(Colony colony)
    {
        if (!Config.CookApprentices) return;
        double hours = sapi.World.Calendar.TotalHours;
        if (lastApprenticeTick.TryGetValue(colony.ColonyId, out double last) && hours - last < 0.1 && hours >= last) return;
        lastApprenticeTick[colony.ColonyId] = hours;

        foreach (var c in colony.Citizens.Where(c => c.ApprenticeAt != null).ToList())
        {
            if (!c.Alive) { c.ApprenticeAt = null; continue; }
            if (ApprenticeHut(colony, c) == null) { EndApprentice(colony, c, "the Cook's Hut is gone"); continue; }
            if (!c.IsChild && c.JobCode != Jobs.CookApprentice)
            {
                // Grown up as an apprentice: it stays one. Given another job: the apprenticeship ends.
                if (string.IsNullOrEmpty(c.JobCode)) { c.JobCode = Jobs.CookApprentice; c.WorkplacePos = null; MarkDirty(colony); }
                else EndApprentice(colony, c, "it took the job of " + c.JobCode);
            }
        }
        // 0.218.0 (review N4, PlaguePhreak 08:28): a grown apprentice the colony picked takes a free full-time job when one fits
        // it, and the Cook's Hut asks for another apprentice. Children stay apprentices; ones a player set stay too.
        if (Config.GrownApprenticesTakeFreeJobs)
            foreach (var c in colony.Citizens.Where(c => c.Alive && !c.IsChild && c.ApprenticeAt != null && c.JobCode == Jobs.CookApprentice && !c.JobSetByPlayer).ToList())
            {
                if (!FreeFullTimePlaceFits(colony, c)) continue;
                EndApprentice(colony, c, "a full-time job is free for them");
                c.ApprenticeAskedDay = sapi.World.Calendar.TotalDays;
            }

        // A grown settler whose job was set to apprentice by hand, with no place: the first free Cook's Hut.
        foreach (var c in colony.Citizens.Where(c => c.Alive && c.JobCode == Jobs.CookApprentice && c.ApprenticeAt == null).ToList())
        {
            if (MakeApprentice(colony, c, null, c.JobSetByPlayer) != null) { c.JobCode = null; MarkDirty(colony); }
        }

        // Asking (PlaguePhreak 06:52: "Children can request to become an apprentice, the huts main worker must accept them").
        double today = sapi.World.Calendar.TotalDays;
        double askEvery = Math.Max(0.5, Config.ApprenticeAskHours) / 24.0;
        foreach (var hut in colony.Buildings.Where(b => b.Type == BuildingTypes.Cook && !b.Removing && b.Level >= 1).ToList())
        {
            if (ApprenticeOf(colony, hut) != null) continue;
            if (WorkerAt(colony, hut, Jobs.Cook) is not { } cook || cook.IsDowned) continue;
            var asker = colony.Citizens
                .Where(c => c.Alive && !c.Visitor && !c.IsDowned && !c.WaitingForRoom && c.ApprenticeAt == null
                    && (c.IsChild || IsJobless(c) && !(Config.GrownApprenticesTakeFreeJobs && FreeFullTimePlaceFits(colony, c))) && today - c.ApprenticeAskedDay >= askEvery && IncapableOfJob(c, Jobs.Cook) == null)
                .OrderBy(c => c.IsChild ? 0 : 1)
                .ThenByDescending(c => SkillXp(c, "cooking"))
                .ThenBy(c => c.CitizenId)
                .FirstOrDefault();
            if (asker == null) continue;
            asker.ApprenticeAskedDay = today;
            MarkDirty(colony);
            if (IsBrokenDown(cook))
            {
                Diary(asker, "asked " + cook.Name + " to be the Cook's Apprentice; " + cook.Name + " was too unhappy to say yes");
                continue;
            }
            if (MakeApprentice(colony, asker, hut, false) == null)
            {
                LogEvent(colony, "event-apprentice-taken", asker.Name, cook.Name, BuildingName(hut));
                Mod.Logger.Notification("[apprentice] {0} asked {1} to take them on at the {2}: yes", asker.Name, cook.Name, BuildingName(hut));
            }
        }
    }

    /// <summary>
    /// Cooking XP for a piece of apprentice work: ApprenticeXpPerWork, times ApprenticeXpBoost while the hut's Cook
    /// has at least twice the apprentice's cooking level (PlaguePhreak 06:58).
    /// </summary>
    public void ApprenticeLearns(Colony colony, CitizenRecord apprentice, Building hut)
    {
        int xp = Math.Max(0, Config.ApprenticeXpPerWork);
        if (xp == 0) return;
        if (WorkerAt(colony, hut, Jobs.Cook) is { } cook)
        {
            int mine = SkillLevel(apprentice, "cooking"), theirs = SkillLevel(cook, "cooking");
            if (theirs > 0 && theirs >= 2 * mine) xp = (int)Math.Round(xp * Math.Max(1f, Config.ApprenticeXpBoost));
        }
        // A child's learning counts once it grows up, as what it learns watching a parent does.
        if (apprentice.IsChild) apprentice.WatchedXp["cooking"] = apprentice.WatchedXp.GetValueOrDefault("cooking") + xp;
        else AddSkillXp(colony, apprentice, "cooking", xp);
    }
}
