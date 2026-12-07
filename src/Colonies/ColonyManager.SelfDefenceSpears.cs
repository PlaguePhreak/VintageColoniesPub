using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// D3 (PlaguePhreak 6 Dec 11:05, answers 11:06): every adult settler carries a spear for self defence. The Primitive Craftsman
/// makes them right after the first job tools (axe, knife, shovel, hoe): one for each adult who has none, plus one
/// spare. Adults only. A settler swaps only when theirs breaks (GiveSpareWeapons hands out a spear only to someone
/// with none). Guards and Hunters keep their own weapons.
/// </summary>
public partial class ColonyManager
{
    static readonly EnumTool[] FirstJobTools = { EnumTool.Axe, EnumTool.Knife, EnumTool.Shovel, EnumTool.Hoe };
    readonly Dictionary<string, (long Ms, bool Ready, int Need)> spearCache = new();

    /// <summary>True for a settler who should carry a spear: a grown settler who is not a guard or a hunter.</summary>
    static bool CarriesSelfDefenceSpear(CitizenRecord c) => KeepsKit(c) && c.JobCode != Jobs.Guard && c.JobCode != Jobs.Hunter;

    /// <summary>True when the settler carries a spear or a falx (a knife is a work tool here).</summary>
    bool HasSelfDefenceSpear(CitizenRecord c, EntityAgent? agent)
    {
        bool Fits(ItemStack s) => IsSelfDefenceWeapon(s) && s.Collectible.Tool != EnumTool.Knife;
        if (agent?.RightHandItemSlot?.Itemstack is { } held && Fits(held)) return true;
        return CarriedItems(c).Any(Fits);
    }

    /// <summary>
    /// Whether the first job tools exist (one each of axe, knife, shovel and hoe, stored or carried), and how many spears
    /// are wanted: one for each adult without one, plus a spare. Worked out at most every 20 seconds.
    /// </summary>
    (bool Ready, int Need) SpearNeed(Colony colony)
    {
        long now = sapi.World.ElapsedMilliseconds;
        if (spearCache.TryGetValue(colony.ColonyId, out var c) && now - c.Ms < 20_000) return (c.Ready, c.Need);
        var stores = colony.Buildings.Where(b => HasOwnStorage(b.Type) && !b.IsStation).SelectMany(b => HutStorage(colony, b))
            .Concat(WarehouseContainers(colony)).Cast<BlockEntityContainer>().Distinct().ToList();
        var carried = colony.Citizens.Where(x => x.Alive).SelectMany(x => CarriedItems(x)
            .Concat(sapi.World.GetEntityById(x.EntityId) is EntityAgent a && a.RightHandItemSlot?.Itemstack is { } h ? new[] { h } : Array.Empty<ItemStack>())).ToList();
        bool ready = FirstJobTools.All(t => carried.Any(s => s.Collectible.Tool == t) || CountItems(stores, s => s.Collectible.Tool == t) > 0);
        int need = colony.Citizens.Count(x => CarriesSelfDefenceSpear(x) && !HasSelfDefenceSpear(x, sapi.World.GetEntityById(x.EntityId) as EntityAgent)) + 1;
        spearCache[colony.ColonyId] = (now, ready, need);
        return (ready, need);
    }

    /// <summary>The one spear kind the Craftsman makes for self defence: flint if it can, else the first spear it knows.</summary>
    KnapKind? SelfDefenceSpearKind() =>
        KnapKinds().Where(k => k.Sample.Collectible.Tool == EnumTool.Spear).OrderByDescending(k => k.Key.Contains("flint")).FirstOrDefault();

    /// <summary>
    /// D3: how many of a knapped thing the Craftsman wants, with the self defence spears. Until the first job tools are
    /// made, spears are only made for orders (not for stock); after that, at least one per adult without one plus a spare.
    /// </summary>
    int KnapWantWithSpears(Colony colony, Building hut, KnapKind kind, int want)
    {
        if (!Config.SettlersCarrySpears || hut.Type != BuildingTypes.Craftsman || kind.Sample.Collectible.Tool != EnumTool.Spear) return want;
        var (ready, need) = SpearNeed(colony);
        if (!ready) return Math.Max(0, want - CraftKeep(hut, kind.Key));
        return SelfDefenceSpearKind() == kind ? Math.Max(want, need) : want;
    }

    /// <summary>
    /// 0.221.2 (PlaguePhreak 6 Dec 12:36, Test 8): every starting settler arrives with a spear (config StartingSettlerSpear),
    /// so the first wolf is not a death sentence. It counts as the settler's self defence spear (D3).
    /// </summary>
    void GiveStartingSpear(Colony colony, CitizenRecord settler)
    {
        if (string.IsNullOrEmpty(Config.StartingSettlerSpear)) return;
        var code = new AssetLocation(Config.StartingSettlerSpear);
        CollectibleObject? what = sapi.World.GetItem(code);
        if (what == null || what.IsMissing) what = SelfDefenceSpearKind()?.Sample.Collectible;
        if (what == null || what.IsMissing)
        {
            Mod.Logger.Warning("Starting spear: no item {0} in the game, none given", Config.StartingSettlerSpear);
            return;
        }
        var spear = new ItemStack(what, 1);
        string name = spear.GetName();
        if (AddToPack(colony, settler, spear) > 0) Diary(settler, "arrives carrying a " + name + " for self defence");
        else Mod.Logger.Warning("Starting spear: no room in {0}'s pack", settler.Name);
    }
}
