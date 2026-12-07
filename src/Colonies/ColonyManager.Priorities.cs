using System.Collections.Generic;
using System.Linq;

namespace CreateAColony.Colonies;

/// <summary>
/// The Priorities tab (PlaguePhreak, TRADERS_DRAFT.md): every hut that can do more than one thing lists what it was
/// asked to do, in the order it does it, and officers move things up and down. Builders work down the colony's
/// work order queue (building orders and trader houses together, Colony.OrderQueue). Crafting huts make what is
/// short in their own order (Building.Priorities); until someone changes it, the most wanted comes first.
/// </summary>
public partial class ColonyManager
{
    public const int MoveUp = -1;
    public const int MoveDown = 1;
    public const int MoveTop = -1000;

    public static string OrderKey(Building b) => "b:" + b.BuildingId;
    public static string OrderKey(TeardownOrder t) => "t:" + t.Id;

    /// <summary>Where a key sits in a priority list; things nobody placed come after the rest.</summary>
    static int PriorityIndex(List<string> order, string key)
    {
        int i = order.IndexOf(key);
        return i < 0 ? int.MaxValue : i;
    }

    // ---- Builders ---------------------------------------------------------------------------

    /// <summary>The work orders and trader houses, in the order builders take them: the queue, then new ones oldest first.</summary>
    public List<(Building? Building, TeardownOrder? Teardown)> BuilderQueue(Colony colony)
    {
        var all = colony.Buildings.Where(b => b.HasWorkOrder || b.Removing).OrderBy(b => b.BuildingId)
            .Select(b => (Key: OrderKey(b), Item: ((Building?)b, (TeardownOrder?)null)))
            .Concat(colony.Teardowns.OrderBy(t => t.Id).Select(t => (Key: OrderKey(t), Item: ((Building?)null, (TeardownOrder?)t))))
            .ToList();
        // D1 (PlaguePhreak 6 Dec 09:47): Builder's Hut, Forester's Hut, Craftsman, Warehouse first, then the rest in the order
        // the Mayor planned them (by need). An order set on the Priorities tab still comes first.
        return all.Select((e, n) => (e, n)).OrderBy(x => PriorityIndex(colony.OrderQueue, x.e.Key))
            .ThenBy(x => BuildOrderRank(x.e.Item.Item1)).ThenBy(x => x.n).Select(x => x.e.Item).ToList();
    }

    /// <summary>D1: where a build's type sits in BuildStartOrder; a new build comes before an upgrade; the rest after.</summary>
    int BuildOrderRank(Building? b)
    {
        if (b == null) return int.MaxValue;
        var order = Config.BuildStartOrder ?? System.Array.Empty<string>();
        int i = System.Array.IndexOf(order, b.Type);
        return b.Level == 0 && i >= 0 ? i : order.Length;
    }

    /// <summary>
    /// D1 (PlaguePhreak 6 Dec 09:47, test 7 bug 4): a builder sticks to the one build it is on until it is done. It only lets it
    /// go when the build is stuck at a block, or has waited BuilderLeavesStarvedHours for materials that never came.
    /// The build it leaves goes back to being a plan: its open material requests are dropped.
    /// </summary>
    bool KeepsOwnBuild(Colony colony, Building b) =>
        !IsBuildStuck(b) && !(Config.BuilderLeavesStarvedHours > 0 && BuildStarvedHours(colony, b) >= Config.BuilderLeavesStarvedHours);

    void ReleaseBuild(Colony colony, Building b, string why)
    {
        b.BuilderCitizenId = 0;
        string tag = RequestTag(b);
        int dropped = colony.Requests.RemoveAll(r => r.RequestedBy == tag && r.LeasedByCitizenId == 0);
        if (dropped > 0) Mod.Logger.Notification("[createacolony] [build] {0} goes back to a plan ({1}); {2} material requests dropped", BuildingName(b), why, dropped);
    }

    /// <summary>
    /// The work a builder does now: the first in the queue nobody else is on. A builder that was on something
    /// lower down lets it go, so "Do next" takes effect at once.
    /// </summary>
    public (Building? Building, TeardownOrder? Teardown) NextBuilderJob(Colony colony, CitizenRecord builder)
    {
        bool Busy(int citizenId) => citizenId != builder.CitizenId && colony.Citizens.Find(c => c.CitizenId == citizenId) is { Alive: true, JobCode: Jobs.Builder };
        // A build stuck at a block it failed twice over goes after the others, so one bad block cannot hold up the town.
        var queue = BuilderQueue(colony);
        // D1: the build this builder is already on stays its build (bug 4: it hopped between four builds and finished none).
        if (Config.OneBuildPerBuilder)
        {
            var mine = colony.Buildings.FirstOrDefault(o => (o.HasWorkOrder || o.Removing) && o.BuilderCitizenId == builder.CitizenId);
            if (mine != null && KeepsOwnBuild(colony, mine))
            {
                foreach (var other in colony.Buildings.Where(o => o != mine && o.BuilderCitizenId == builder.CitizenId)) ReleaseBuild(colony, other, "its builder has another build");
                foreach (var other in colony.Teardowns.Where(o => o.BuilderCitizenId == builder.CitizenId)) other.BuilderCitizenId = 0;
                return (mine, null);
            }
            var tornDown = colony.Teardowns.FirstOrDefault(o => o.BuilderCitizenId == builder.CitizenId);
            if (mine == null && tornDown != null) return (null, tornDown);
        }
        // A build that has waited for materials comes after those that have theirs (0.201.0): before, one build
        // nobody could supply kept the only builder while the next one had no builder at all.
        int Rank((Building? Building, TeardownOrder? Teardown) e) => e.Building == null ? 0 : IsBuildStuck(e.Building) ? 2
            : (Config.OneBuildPerBuilder ? !KeepsOwnBuild(colony, e.Building) : IsBuildStarved(colony, e.Building)) ? 1 : 0;
        queue = queue.Select((e, n) => (e, n)).OrderBy(x => Rank(x.e)).ThenBy(x => x.n).Select(x => x.e).ToList();
        foreach (var (b, t) in queue)
        {
            if (Busy(b?.BuilderCitizenId ?? t!.BuilderCitizenId)) continue;
            foreach (var other in colony.Buildings.Where(o => o != b && o.BuilderCitizenId == builder.CitizenId))
            {
                if (Config.OneBuildPerBuilder) ReleaseBuild(colony, other, IsBuildStuck(other) ? "stuck at a block" : "waited too long for materials");
                else other.BuilderCitizenId = 0;
            }
            foreach (var other in colony.Teardowns.Where(o => o != t && o.BuilderCitizenId == builder.CitizenId)) other.BuilderCitizenId = 0;
            if (b != null) b.BuilderCitizenId = builder.CitizenId;
            if (t != null) t.BuilderCitizenId = builder.CitizenId;
            MarkDirty(colony);
            return (b, t);
        }
        return (null, null);
    }

    /// <summary>Moves a work order or trader house up, down or to the top of the builders' queue. Returns a lang key on failure.</summary>
    public string? MoveBuilderOrder(Colony colony, string key, int move)
    {
        var keys = BuilderQueue(colony).Select(e => e.Building != null ? OrderKey(e.Building) : OrderKey(e.Teardown!)).ToList();
        if (!Move(keys, key, move)) return "createacolony:bad-building";
        colony.OrderQueue = keys;
        MarkDirty(colony);
        return null;
    }

    static bool Move(List<string> keys, string key, int move)
    {
        int i = keys.IndexOf(key);
        if (i < 0) return false;
        int to = move == MoveTop ? 0 : System.Math.Clamp(i + move, 0, keys.Count - 1);
        keys.RemoveAt(i);
        keys.Insert(to, key);
        return true;
    }

    // ---- Crafting huts ----------------------------------------------------------------------

    /// <summary>
    /// What is short, in the hut's priority order. Before anyone set an order, the most wanted (the furthest
    /// below what the hut keeps) comes first.
    /// </summary>
    /// <remarks>
    /// 0.215.0 (test 6, bug 5, PlaguePhreak): what another hut has asked for comes first, a tool a worker is waiting on
    /// before anything else asked for, and only then the hut's own stock (crude arrows no longer take the sticks for
    /// the Forester's axe). Within each of those the Priorities tab order, then the most wanted.
    /// </remarks>
    public IEnumerable<T> ByPriority<T>(Building hut, IEnumerable<(T Kind, string Key, int Short)> wanted)
    {
        var colony = ColonyOfBuilding(hut);
        var list = wanted.ToList();
        var urgent = new Dictionary<string, int>();
        foreach (var w in list) urgent.TryAdd(w.Key, colony == null ? 0 : MakeUrgency(colony, hut, w.Key));
        var byUrgency = list.OrderBy(w => urgent[w.Key]);
        return hut.Priorities.Count == 0
            ? byUrgency.ThenByDescending(w => w.Short).Select(w => w.Kind)
            : byUrgency.ThenBy(w => PriorityIndex(hut.Priorities, w.Key)).ThenByDescending(w => w.Short).Select(w => w.Kind);
    }

    /// <summary>Huts with a Priorities tab: those that make more than one kind of thing.</summary>
    public bool HasPriorities(string type) =>
        CraftTabOf(type) != null || HasHutRecipes(type) || type is BuildingTypes.Cook or BuildingTypes.Potter or BuildingTypes.Gatherer;

    /// <summary>
    /// Moves one thing a crafting hut keeps up, down or to the top. The list shown (keys, in the order shown) is
    /// saved, so what the worker does matches the tab from then on. Returns a lang key on failure.
    /// </summary>
    public string? MoveHutPriority(Colony colony, Building hut, List<string> shown, string key, int move)
    {
        var keys = shown.Distinct().ToList();
        if (!Move(keys, key, move)) return "createacolony:bad-building";
        // Things kept before but not shown now (nothing wanted of them today) keep their place after the rest.
        keys.AddRange(hut.Priorities.Where(k => !keys.Contains(k)));
        hut.Priorities = keys;
        MarkDirty(colony);
        return null;
    }
}
