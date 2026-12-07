using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace CreateAColony.Colonies;

/// <summary>
/// The Colony Requests Book (0.219.0, PlaguePhreak, design doc WD4N9JrwqiNuhNzXrYiV3h): what each request is for, and the
/// player's Cancel (book and Requests tab). A cancelled request may come back, but the hut waits
/// <see cref="CancelHoldHours"/> before asking for the same thing again, so a stuck line does not reappear at once.
/// </summary>
public partial class ColonyManager
{
    /// <summary>In-game hours a hut waits before asking again for a thing a player cancelled (PlaguePhreak: 1 hour).</summary>
    public const double CancelHoldHours = 1;

    /// <summary>(colony, requested by, item code) -> total hours until which no new request is made. Not saved.</summary>
    readonly Dictionary<(string Colony, string Tag, string Code), double> cancelHolds = new();

    /// <summary>True while a player's cancel of this thing for this asker still holds (AddRequest makes no request then).</summary>
    bool HeldAfterCancel(Colony colony, string requestedBy, string itemCode)
    {
        var key = (colony.ColonyId, requestedBy, itemCode);
        if (!cancelHolds.TryGetValue(key, out double until)) return false;
        if (sapi.World.Calendar.TotalHours < until) return true;
        cancelHolds.Remove(key);
        return false;
    }

    /// <summary>A player pressed Cancel on a request (Colony Requests Book or Requests tab).</summary>
    public void CancelByPlayer(Colony colony, DeliveryRequest request, string playerName)
    {
        string item = RequestItemName(colony, request);
        string asker = RequestAskerName(colony, request);
        CancelRequest(colony, request, "cancelled by " + playerName);
        if (cancelHolds.Count > 2000) cancelHolds.Clear();
        // Only requests the colony makes by itself wait; a player's own /colony request can be made again at once.
        if (IsColonyTag(request.RequestedBy)) cancelHolds[(colony.ColonyId, request.RequestedBy, request.ItemCode)] = sapi.World.Calendar.TotalHours + CancelHoldHours;
        LogEvent(colony, "event-request-cancelled", playerName, item, asker);
    }

    static bool IsColonyTag(string tag) =>
        tag.StartsWith("building:") || tag.StartsWith("minstock:") || tag == MayorTag || tag == SettlersTag || tag == BagUpgradeTag;

    /// <summary>The name of what a request asks for: "Firewood", "any axe".</summary>
    public string RequestItemName(Colony colony, DeliveryRequest r)
    {
        if (ParseToolCode(r.ItemCode) is { } tool)
            return Lang.Get("createacolony:items-tool", Lang.Get("createacolony:tool-" + tool.Type.ToString().ToLowerInvariant()));
        var warehouse = WarehouseContainers(colony).ToList();
        return RequestSample(r.ItemCode, warehouse, Matcher(r.ItemCode))?.GetName() ?? r.ItemCode;
    }

    /// <summary>Who asked: the hut's name, the Mayor, the settlers, or the player who asked with /colony request.</summary>
    public string RequestAskerName(Colony colony, DeliveryRequest r)
    {
        if (RequestHut(colony, r) is { } hut) return BuildingName(hut);
        if (colony.Buildings.Find(b => RequestTag(b) == r.RequestedBy || MinStockTag(b) == r.RequestedBy) is { } own) return BuildingName(own);
        return r.RequestedBy switch
        {
            MayorTag => Lang.Get("createacolony:book-asker-mayor"),
            SettlersTag or BagUpgradeTag => Lang.Get("createacolony:book-asker-settlers"),
            _ when r.RequestedBy.StartsWith("building:") || r.RequestedBy.Length == 0 => Lang.Get("createacolony:book-asker-colony"),
            _ => r.RequestedBy
        };
    }

    /// <summary>
    /// What a request is for, in a few words, worked out from who asked and what: "to build Smelter 2", "fuel",
    /// "to make Clay bowl", "minimum stock you set". wanted caches each hut's short recipes for one book.
    /// </summary>
    public string RequestPurpose(Colony colony, DeliveryRequest r, ItemStack? sample, Building? hut, Dictionary<int, List<SawKind>> wanted)
    {
        if (r.RequestedBy == MayorTag) return Lang.Get("createacolony:book-for-mayor");
        if (r.RequestedBy == SettlersTag || r.RequestedBy == BagUpgradeTag) return Lang.Get("createacolony:book-for-settlers");
        if (r.RequestedBy.StartsWith("minstock:")) return Lang.Get("createacolony:book-for-minstock");
        if (!r.RequestedBy.StartsWith("building:")) return Lang.Get("createacolony:book-for-player", r.RequestedBy);
        // A builder's requests carry the tag of the building it is working on.
        if (hut == null || r.RequestedBy != RequestTag(hut))
        {
            if (int.TryParse(r.RequestedBy.Substring(9), out int id) && colony.Buildings.Find(b => b.BuildingId == id) is { } order && order != hut)
                return Lang.Get("createacolony:book-for-build", BuildingName(order) + (order.TargetLevel > 0 ? " " + order.TargetLevel : ""));
        }
        if (ParseToolCode(r.ItemCode) != null) return Lang.Get("createacolony:book-for-tool");
        if (hut != null && sample != null && HasHutRecipes(hut.Type))
        {
            if (!wanted.TryGetValue(hut.BuildingId, out var kinds))
            {
                try { kinds = WantedRecipes(colony, hut, WorkerAt(colony, hut, JobOf(hut.Type) ?? "")); }
                catch { kinds = new List<SawKind>(); }
                wanted[hut.BuildingId] = kinds;
            }
            if (kinds.FirstOrDefault(k => k.IsInput(sample)) is { } making) return Lang.Get("createacolony:book-for-make", making.Sample.GetName());
        }
        if (hut != null && sample != null && BurnsFuel(hut.Type) && sample.Collectible.CombustibleProps is { BurnDuration: > 0 } burn && burn.SmeltedStack == null)
            return Lang.Get("createacolony:book-for-fuel");
        return hut != null ? Lang.Get("createacolony:book-for-work", BuildingName(hut)) : Lang.Get("createacolony:book-for-colony");
    }
}
