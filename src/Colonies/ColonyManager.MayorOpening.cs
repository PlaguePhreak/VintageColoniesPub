using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace CreateAColony.Colonies;

/// <summary>
/// The Mayor's opening (0.220.0, PlaguePhreak 6 Dec 2026 09:13, design UchKuXH4nHwTEMboTYcmSk approved 09:18):
/// - on its first look the Mayor puts every building of MayorStartOrder down in one go (Gatherer, Builder, Forester,
///   Craftsman, Farmer, Warehouse, two Residences) and orders all their builds; the Builder works through them in order;
/// - in "Ask first" mode one yes covers the whole opening;
/// - the opening's hut blocks are free while the Town Hall's "Mayor gets hut blocks free" switch is on; with it off the
///   Mayor asks for all of them at once on the Requests tab (PlaguePhreak 09:19);
/// - workers are hired on day 1 and work from the hut block until the builder gets to their building;
/// - one field goes down beside the Farmer's Hut;
/// - the Craftsman gets a part-time place at the Farmer's Hut that the Mayor never takes back;
/// - no 2nd Builder's Hut until the whole opening has been put down (PlaguePhreak, Q3).
/// </summary>
public partial class ColonyManager
{
    /// <summary>The reason the opening's plans carry; the first one asks "Ask first" colonies for all of it at once.</summary>
    const string OpeningReason = "mayor-why-opening";

    /// <summary>True while this colony's opening is still being put down all at once.</summary>
    bool OpeningAtOnce(Colony colony) => Config.MayorOpeningAtOnce && colony.MayorOpening && !colony.MayorOpeningPlaced;

    /// <summary>True when the colony's opening hut blocks need not be found in storage.</summary>
    bool OpeningHutsFree(Colony colony) => colony.MayorFreeHuts || Config.MayorOpeningHutsFree;

    /// <summary>Q3: the 2nd Builder's Hut waits until every opening building is down.</summary>
    bool SecondBuilderWaitsForOpening(Colony colony) =>
        Config.MayorSecondBuilderAfterOpening && colony.MayorOpening && !colony.MayorOpeningPlaced;

    /// <summary>
    /// What of the opening is not down yet: each type with how many more are needed (MayorStartOrder may list one twice).
    /// Types skipped on the Mayor tab, or with no design in the colony's style, are left out.
    /// </summary>
    Dictionary<string, int> OpeningMissing(Colony colony)
    {
        var wanted = new Dictionary<string, int>();
        foreach (var type in StartOrder(colony))
        {
            if (Skipped(colony, type) || !CanMayorBuild(colony, type)) continue;
            wanted[type] = wanted.GetValueOrDefault(type) + 1;
        }
        var missing = new Dictionary<string, int>();
        foreach (var (type, count) in wanted)
        {
            int have = colony.Buildings.Count(b => b.Type == type && !b.Removing);
            if (have < count) missing[type] = count - have;
        }
        return missing;
    }

    /// <summary>Marks the opening done once every building of it is down. Called after each look.</summary>
    void UpdateOpeningPlaced(Colony colony, CitizenRecord mayor)
    {
        if (!colony.MayorOpening || colony.MayorOpeningPlaced) return;
        if (OpeningMissing(colony).Count > 0) return;
        colony.MayorOpeningPlaced = true;
        colony.Requests.RemoveAll(r => r.RequestedBy == MayorTag && r.Remaining <= 0);
        MarkDirty(colony);
        Mod.Logger.Notification("[mayor] {0}: {1} has put the whole opening down", colony.Name, mayor.Name);
    }

    /// <summary>
    /// With the free switch off (PlaguePhreak 09:19): one request for every opening hut block the colony doesn't have yet, so
    /// the player sees the whole list at once instead of one block after another.
    /// </summary>
    void AskForOpeningHutBlocks(Colony colony)
    {
        var stores = HutBlockStores(colony).ToList();
        foreach (var (type, need) in OpeningMissing(colony))
        {
            string code = BlueprintLibrary.HutBlockCode(type);
            var loc = new AssetLocation(code);
            int stored = CountItems(stores, s => s.Collectible.Code == loc);
            int ask = need - stored;
            if (ask <= 0) continue;
            var open = colony.Requests.FirstOrDefault(r => r.RequestedBy == MayorTag && r.ItemCode == code && r.Remaining > 0);
            if (open != null && open.Remaining >= ask) continue;
            if (open != null) colony.Requests.Remove(open);
            var townHall = colony.Buildings.Find(b => b.Type == BuildingTypes.TownHall);
            var dest = (townHall == null ? null : HutStorage(colony, townHall).FirstOrDefault()) ?? WarehouseContainers(colony).FirstOrDefault();
            if (dest == null) return;
            AddRequest(colony, code, ask, dest.Pos, MayorTag);
        }
    }

    /// <summary>
    /// Day 1 jobs: while the opening's huts have free places and someone has no job, hire straight away instead of at
    /// the next morning's hiring. Two passes, so a hut whose tool only the Craftsman makes (Forester's axe, Farmer's hoe)
    /// gets its worker once the Craftsman has one.
    /// </summary>
    void OpeningHires(Colony colony)
    {
        if (!Config.MayorOpeningHiresAtOnce || !colony.MayorOpening || BailiffHires(colony)) return;
        var start = StartOrder(colony);
        for (int pass = 0; pass < 2; pass++)
        {
            if (!Jobless(colony).Any()) return;
            bool open = colony.Buildings.Any(b => start.Contains(b.Type) && JobOf(b.Type) != null && AutoStaffable(colony, b) && FreePlaces(colony, b) > 0);
            if (!open || AutoHire(colony) == 0) return;
            // 0.221.2: what tools the colony can get is worked out again for the 2nd pass (the Craftsman was just hired).
            toolKnown.Clear();
        }
    }

    /// <summary>
    /// The opening's huts take workers on day 1 although their build is queued (normally a hut with its first build
    /// queued takes none: a Cook was once given a Cook's Hut that was not there yet). They work from the hut block.
    /// </summary>
    bool OpeningWorksUnbuilt(Colony colony, Building hut) =>
        Config.MayorOpeningHiresAtOnce && colony.MayorOpening && Staffable(hut) && hut.Level < 1 && hut.HasWorkOrder
        && JobOf(hut.Type) != null && StartOrder(colony).Contains(hut.Type);

    /// <summary>One field marker beside the opening's Farmer's Hut, once. A field a player laid first counts.</summary>
    void OpeningField(Colony colony, CitizenRecord mayor)
    {
        if (!Config.MayorOpeningField || !colony.MayorOpening || colony.MayorOpeningFieldDone) return;
        if (colony.Fields.Count > 0)
        {
            colony.MayorOpeningFieldDone = true;
            MarkDirty(colony);
            return;
        }
        var farm = colony.Buildings.Where(b => b.Type == BuildingTypes.Farmer && !b.Removing).OrderBy(b => b.BuildingId).FirstOrDefault();
        if (farm == null) return;
        var ba = sapi.World.BlockAccessor;
        if (ba.GetChunkAtBlockPos(farm.HutPos) == null) return;
        var marker = sapi.World.GetBlock(new AssetLocation("createacolony:fieldmarker"));
        if (marker == null || marker.Id == 0) return;
        var spot = NewFieldSpot(colony, farm);
        if (spot == null)
        {
            MayorNote(colony, "Opening: no open soil for the field beside the Farmer's Hut yet.");
            return;
        }
        ba.SetBlock(marker.Id, spot);
        ba.MarkBlockDirty(spot);
        AddField(colony, spot);
        colony.MayorOpeningFieldDone = true;
        LogEvent(colony, "event-mayor-field", mayor.Name, BuildingName(farm));
        Mod.Logger.Notification("[mayor] {0}: {1} laid the opening's field at {2} by the {3}", colony.Name, mayor.Name, spot, BuildingName(farm));
        MarkDirty(colony);
    }

    /// <summary>The job a settler really has, also while it is away working part time.</summary>
    static string? RealJobOf(CitizenRecord c) => c.OnPartTime ? (string.IsNullOrEmpty(c.HomeJob) ? null : c.HomeJob) : c.JobCode;

    /// <summary>The opening's fixed part-time places, as (job, hut type) pairs from MayorOpeningPartTime ("craftsman>farmer").</summary>
    IEnumerable<(string Job, string Type)> OpeningPartTimes()
    {
        foreach (var entry in Config.MayorOpeningPartTime ?? Array.Empty<string>())
        {
            var parts = entry.Split('>');
            if (parts.Length != 2 || parts[0].Trim().Length == 0 || parts[1].Trim().Length == 0) continue;
            yield return (parts[0].Trim(), parts[1].Trim());
        }
    }

    /// <summary>True when this part-time place is one of the opening's fixed ones, which the Mayor never takes back.</summary>
    bool IsOpeningPartTime(Colony colony, CitizenRecord c, Building? hut) =>
        hut != null && colony.MayorOpening && Config.PartTimeWork && !c.JobSetByPlayer
        && OpeningPartTimes().Any(p => p.Type == hut.Type && p.Job == RealJobOf(c));

    /// <summary>
    /// Gives the opening's fixed part-time places (the Craftsman at the Farmer's Hut): to every settler with that job,
    /// at the first hut of that type, unless a player set the job or took a part-time place away lately.
    /// </summary>
    void OpeningPartTime(Colony colony, CitizenRecord mayor)
    {
        if (!colony.MayorOpening || !Config.PartTimeWork) return;
        foreach (var (job, type) in OpeningPartTimes())
        {
            var hut = colony.Buildings.Where(b => b.Type == type && !b.Removing && PartTimeSlots(b) > 0).OrderBy(b => b.BuildingId).FirstOrDefault();
            if (hut == null) continue;
            foreach (var c in colony.Citizens.Where(c => c.Alive && !c.Visitor && !c.IsChild && RealJobOf(c) == job && !c.JobSetByPlayer && !MayorPartTimePaused(c)).ToList())
            {
                if (c.PartTimeHuts.Any(p => p.Equals(hut.HutPos))) continue;
                if (AddPartTime(colony, hut, c) != null) continue;
                if (!c.MayorPartTimeHuts.Any(m => m.Equals(hut.HutPos))) c.MayorPartTimeHuts.Add(hut.HutPos.Copy());
                Diary(c, "the Mayor gave a part-time place at the " + BuildingName(hut) + " (the opening: it helps there when its own hut has nothing to do)");
                LogEvent(colony, "event-mayor-parttime", mayor.Name, c.Name, BuildingName(hut));
                MarkDirty(colony);
            }
        }
    }
}
