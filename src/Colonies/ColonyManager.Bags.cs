using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using ItemMatch = System.Func<Vintagestory.API.Common.ItemStack, bool>;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.217.0 (inventory rework + bag upgrades, PlaguePhreak 01:29-01:36). Every settler fills its 4 bag slots. Job bags take
/// a basket's place: the Hunter carries a quiver (and 2 Butchering Bags when the Butchering mod is on), the Miner
/// 2 or 3 mining bags. A better bag of the same kind (more slots, as the game file says) replaces the worst one,
/// and the old one goes back to storage. Those who carry most are served first. Once everyone has a full set, the
/// colony asks its makers for a better bag, one at a time.
/// </summary>
public partial class ColonyManager
{
    public const string BagKindNormal = "normal", BagKindQuiver = "quiver", BagKindMining = "mining", BagKindButchering = "butchering", BagKindOther = "other";
    /// <summary>The Butchering mod's bags (butcherybag-primitive, -standard, -leather, -sturdyleather).</summary>
    public const string ButcheringBagCode = "butchering:butcherybag-*";
    /// <summary>The Butchering mod's reed bag, which the Craftsman makes (PlaguePhreak 01:49).</summary>
    public const string ButcheringBagPrimitive = "butchering:butcherybag-primitive";
    const string BagUpgradeTag = "settlers-bags";

    ItemStack? arrowSample, oreSample, stoneSample;
    bool bagSamplesTried;

    void BagSamples()
    {
        if (bagSamplesTried) return;
        bagSamplesTried = true;
        ItemStack? Sample(string code)
        {
            var item = sapi.World.GetItem(new AssetLocation(code));
            if (item != null) return new ItemStack(item);
            var block = sapi.World.GetBlock(new AssetLocation(code));
            return block == null ? null : new ItemStack(block);
        }
        arrowSample = Sample("game:arrow-flint") ?? Sample("game:arrow-crude");
        oreSample = Sample("game:nugget-nativecopper") ?? Sample("game:ore-poor-nativecopper-granite");
        stoneSample = Sample("game:stone-granite");
    }

    /// <summary>What a bag is for: an ordinary bag, a quiver, a mining bag, a Butchering Bag, or another special bag.</summary>
    public string BagKind(ItemStack bag)
    {
        if (bag.Collectible.Code is { Domain: "butchering" } code && code.Path.StartsWith("butcherybag")) return BagKindButchering;
        if (IsNormalBag(bag)) return BagKindNormal;
        BagSamples();
        int flags = BagFlags(bag);
        if (arrowSample != null && BagTakes(flags, arrowSample)) return BagKindQuiver;
        if (oreSample != null && BagTakes(flags, oreSample) || stoneSample != null && BagTakes(flags, stoneSample)) return BagKindMining;
        return BagKindOther;
    }

    /// <summary>The job bags a settler aims for, by kind (PlaguePhreak 01:32/01:36). The rest of its 4 bag slots are ordinary bags.</summary>
    public Dictionary<string, int> JobBagsWanted(CitizenRecord citizen, Colony? colony = null, bool asking = false)
    {
        var wants = new Dictionary<string, int>();
        if (!Config.JobBags) return wants;
        // B1.0.2 (review N2): bags follow the settler's real job, so a Hunter lent out or away part time keeps its quiver,
        // and a part-timer at the Hunter's Hut does not swap its baskets for one.
        switch (RealJobOf(citizen))
        {
            case Jobs.Hunter:
                wants[BagKindQuiver] = 1;
                if (ButcheringMod) wants[BagKindButchering] = Math.Max(0, Config.HunterButcheringBags);
                // 0.218.0 (bug 82, PlaguePhreak 08:17): while a Butcher works the Hunter swaps its baskets for every spare
                // Butchering Bag the colony has (all bag places but the quiver's), so it brings more animals home a
                // trip. It still only asks for HunterButcheringBags of them.
                if (ButcheringMod && !asking && colony != null && Config.HunterFillsBagsForButcher && ButcherWorks(colony))
                    wants[BagKindButchering] = Math.Max(wants[BagKindButchering], MaxBags - 1);
                break;
            case Jobs.Miner:
                wants[BagKindMining] = Math.Max(0, Config.MinerMiningBags);
                break;
            case Jobs.Butcher:
                if (ButcheringMod) wants[BagKindButchering] = Math.Max(0, Config.ButcherButcheringBags);
                break;
        }
        return wants;
    }

    /// <summary>Who gets bags first (PlaguePhreak 01:36): those who carry the most.</summary>
    static int CarryRank(CitizenRecord c) => c.JobCode switch
    {
        Jobs.Gatherer => 0,
        Jobs.Courier => 1,
        Jobs.Hunter => 2,
        Jobs.Miner => 3,
        Jobs.Builder => 4,
        Jobs.Forester => 5,
        _ => 6
    };

    static bool IsBag(ItemStack s) => BagSlots(s) > 0;

    /// <summary>
    /// Part of the settler kit tick: hands out bags, swaps a basket for a job bag, a worse bag for a better one of the
    /// same kind, and moves what no longer fits (an old save) to the settler's hut. One swap per settler a minute.
    /// Returns how many bag slots are still empty, for the basket requests.
    /// </summary>
    int GiveBags(Colony colony, List<BlockEntityContainer> stores)
    {
        int keep = Math.Min(Config.SettlerBaskets, MaxBags);
        var from = stores.Concat(MakerStores(colony, IsBag)).Distinct().ToList();
        int missing = 0;
        foreach (var citizen in colony.Citizens.Where(KeepsKit).OrderBy(CarryRank).ThenBy(c => c.Bags.Count).ThenBy(c => c.CitizenId).ToList())
        {
            // An old save (bigger own inventory, baskets of 2) or a bag taken off: what no longer fits goes to its hut.
            var overflow = TrimPack(colony, citizen);
            if (overflow.Count > 0) StoreOverflow(colony, citizen, overflow, stores);

            var wants = JobBagsWanted(citizen, colony);
            var bags = PackBags(citizen);
            ItemStack? Take(ItemMatch match)
            {
                if (from.Count == 0) return null;
                // The best of them: most slots.
                var best = from.SelectMany(c => c.Inventory).Where(s => !s.Empty && match(s.Itemstack)).Select(s => s.Itemstack)
                    .OrderByDescending(BagSlots).FirstOrDefault();
                if (best == null) return null;
                int slots = BagSlots(best);
                string code = best.Collectible.Code.ToString();
                return TakeItems(from, s => match(s) && BagSlots(s) == slots && s.Collectible.Code.ToString() == code, 1);
            }
            int Have(string kind) => bags.Count(b => BagKind(b) == kind);
            string? ShortKind() => wants.Where(w => Have(w.Key) < w.Value).Select(w => w.Key).FirstOrDefault(k => from.SelectMany(c => c.Inventory).Any(s => !s.Empty && IsBag(s.Itemstack) && BagKind(s.Itemstack) == k));

            // 1. Empty bag slots: a job bag it is short of first, else the best ordinary bag.
            while (bags.Count < keep)
            {
                var kind = ShortKind();
                var bag = kind != null ? Take(s => IsBag(s) && BagKind(s) == kind) : Take(s => IsBag(s) && BagKind(s) == BagKindNormal);
                if (bag == null) break;
                if (!AddBag(colony, citizen, bag))
                {
                    PutBack(stores, bag);
                    break;
                }
                bags = PackBags(citizen);
            }
            missing += Math.Max(0, keep - bags.Count);
            if (bags.Count < keep) continue;

            // 2. A job bag takes the place of its worst ordinary bag.
            if (ShortKind() is { } shortKind && bags.Select((b, i) => (b, i)).Where(x => BagKind(x.b) == BagKindNormal).OrderBy(x => BagSlots(x.b)).FirstOrDefault() is { b: not null } worst)
            {
                var jobBag = Take(s => IsBag(s) && BagKind(s) == shortKind);
                if (jobBag != null)
                {
                    SwapBag(colony, citizen, worst.i, jobBag, stores, "for its work");
                    continue;
                }
            }

            // 3. A better bag of the same kind replaces the worst one.
            foreach (var (bag, i) in bags.Select((b, i) => (b, i)).OrderBy(x => BagSlots(x.b)))
            {
                string kind = BagKind(bag);
                int slots = BagSlots(bag);
                if (!from.SelectMany(c => c.Inventory).Any(s => !s.Empty && IsBag(s.Itemstack) && BagKind(s.Itemstack) == kind && BagSlots(s.Itemstack) > slots)) continue;
                var better = Take(s => IsBag(s) && BagKind(s) == kind && BagSlots(s) > slots);
                if (better == null) continue;
                SwapBag(colony, citizen, i, better, stores, "a better one");
                break;
            }
        }
        AskForJobBags(colony, stores);
        if (missing == 0) AskForBetterBag(colony, stores);
        return missing;
    }

    /// <summary>Puts on the new bag in place of the old one; the old bag and what no longer fits go to storage.</summary>
    void SwapBag(Colony colony, CitizenRecord citizen, int index, ItemStack newBag, List<BlockEntityContainer> stores, string why)
    {
        var removed = RemoveBagAt(colony, citizen, index);
        if (removed == null)
        {
            PutBack(stores, newBag);
            return;
        }
        AddBag(colony, citizen, newBag);
        // What came out when the old bag did: back in, as far as the new bag takes it.
        var back = new List<ItemStack>();
        foreach (var stack in removed.Value.Overflow)
        {
            AddToPack(colony, citizen, stack, false);
            if (stack.StackSize > 0) back.Add(stack);
        }
        back.Add(removed.Value.Bag);
        StoreOverflow(colony, citizen, back, stores);
        Mod.Logger.Notification("[bags] {0} swapped a {1} for a {2} ({3})", citizen.Name, removed.Value.Bag.Collectible.Code, newBag.Collectible.Code, why);
    }

    /// <summary>Things a settler cannot keep go to its hut's storage, else the colony's stores; dropped at its feet as a last resort.</summary>
    void StoreOverflow(Colony colony, CitizenRecord citizen, List<ItemStack> stacks, List<BlockEntityContainer> stores)
    {
        var hut = OwnHutOf(colony, citizen) ?? (citizen.WorkplacePos == null ? null : GetBuilding(colony, citizen.WorkplacePos));
        var targets = (hut == null ? new List<BlockEntityContainer>() : HutStorage(colony, hut).ToList()).Concat(stores).ToList();
        foreach (var stack in stacks)
        {
            PutBack(targets, stack);
            if (stack.StackSize <= 0) continue;
            var at = sapi.World.GetEntityById(citizen.EntityId)?.Pos.XYZ ?? hut?.HutPos.ToVec3d().Add(0.5, 1, 0.5);
            if (at != null) sapi.World.SpawnItemEntity(stack, at);
        }
    }

    /// <summary>
    /// Hunters ask for the Butchering Bags they lack (the Craftsman makes the reed one, PlaguePhreak 01:49); quivers and mining
    /// bags are asked for only when a hut of the colony makes them.
    /// </summary>
    void AskForJobBags(Colony colony, List<BlockEntityContainer> stores)
    {
        var lacking = new Dictionary<string, int>();
        foreach (var citizen in colony.Citizens.Where(KeepsKit))
        {
            var bags = PackBags(citizen);
            foreach (var (kind, n) in JobBagsWanted(citizen, colony, asking: true))
            {
                int short_ = n - bags.Count(b => BagKind(b) == kind);
                if (short_ > 0) lacking[kind] = lacking.GetValueOrDefault(kind) + short_;
            }
        }
        foreach (var kind in new[] { BagKindButchering, BagKindQuiver, BagKindMining })
        {
            string? code = kind == BagKindButchering ? ButcheringBagPrimitive : MadeBagCode(colony, kind, 0);
            int inStores = CountItems(stores, s => IsBag(s) && BagKind(s) == kind);
            int need = Math.Max(0, lacking.GetValueOrDefault(kind) - inStores);
            var open = colony.Requests.Where(r => r.RequestedBy == SettlersTag && r.ItemCode == code).ToList();
            if (code == null || need <= 0)
            {
                foreach (var r in open.Where(r => r.LeasedByCitizenId == 0 && r.Delivered == 0)) CancelRequest(colony, r, "no settler lacks that bag now");
                continue;
            }
            if (kind == BagKindButchering && !ColonyMakes(colony, s => s.Collectible.Code.ToString() == ButcheringBagPrimitive)) continue;
            if (open.Count > 0) continue;
            var dest = BagRequestDest(colony);
            if (dest != null) AddRequest(colony, code, Math.Min(need, 2), dest.Pos, SettlersTag);
        }
    }

    /// <summary>
    /// PlaguePhreak 01:36 (q10): once everyone has a full set of bags, the colony asks a maker for a better ordinary bag than
    /// the worst one carried, one bag at a time, after real requests.
    /// </summary>
    void AskForBetterBag(Colony colony, List<BlockEntityContainer> stores)
    {
        if (!Config.AskForBetterBags) return;
        // One at a time; asked last, so the colony's real requests (older) come first.
        if (colony.Requests.Any(r => r.RequestedBy == BagUpgradeTag && r.Remaining > 0)) return;
        var worst = colony.Citizens.Where(KeepsKit).SelectMany(PackBags).Where(b => BagKind(b) == BagKindNormal).Select(BagSlots).DefaultIfEmpty(0).Min();
        if (worst <= 0) return;
        if (CountItems(stores, s => IsBag(s) && BagKind(s) == BagKindNormal && BagSlots(s) > worst) > 0) return;
        var code = MadeBagCode(colony, BagKindNormal, worst);
        var dest = BagRequestDest(colony);
        if (code != null && dest != null) AddRequest(colony, code, 1, dest.Pos, BagUpgradeTag);
    }

    BlockEntityContainer? BagRequestDest(Colony colony)
    {
        var townHall = GetBuilding(colony, colony.TownHallPos);
        return (townHall == null ? null : HutStorage(colony, townHall).FirstOrDefault()) ?? WarehouseContainers(colony).FirstOrDefault();
    }

    /// <summary>The code of a bag of that kind with more than minSlots slots that a staffed hut of the colony makes (the smallest such), or null.</summary>
    string? MadeBagCode(Colony colony, string kind, int minSlots)
    {
        foreach (var hut in colony.Buildings.Where(b => !b.Removing && HasHutRecipes(b.Type) && WorkersAt(colony, b).Count > 0))
        {
            var made = HutRecipeKinds(colony, hut.Type).Where(k => IsBag(k.Sample) && BagKind(k.Sample) == kind && BagSlots(k.Sample) > minSlots)
                .OrderBy(k => BagSlots(k.Sample)).FirstOrDefault();
            if (made != null) return made.Sample.Collectible.Code.ToString();
        }
        return null;
    }

    /// <summary>True when a staffed hut of the colony makes something that passes the test.</summary>
    bool ColonyMakes(Colony colony, ItemMatch what) =>
        colony.Buildings.Any(b => !b.Removing && HasHutRecipes(b.Type) && WorkersAt(colony, b).Count > 0 && HutRecipeKinds(colony, b.Type).Any(k => what(k.Sample)));
}
