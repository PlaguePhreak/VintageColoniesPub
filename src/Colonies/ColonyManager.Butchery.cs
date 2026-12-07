using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// The Butcher's Hut. It only works with the Butchering mod by CaptainOats (0.225.0, PlaguePhreak 2026-12-07 06:42: "the
/// butcher was only added for when we had the butchering mod"); nothing of the mod is copied, bundled or compiled
/// against. Without the mod its recipe is off (patches/butchering.json), the Mayor never builds one, nobody is hired
/// there, and every settler skins dead animals where they fall.
///
/// With the mod, while the colony has a butcher, the hunter (and the butcher itself, for animals that died on the
/// colony's land or that herders culled) picks dead animals up whole as the mod's own item, as a player does, and
/// brings them to the hut (ColonyManager.ButcheringMod.cs). The butcher hangs, skins and cuts them on the mod's hooks
/// and table there, or at the hut block with its knife while the hut has none. What it cuts goes in the hut storage
/// (food in the coolest chest first), and couriers take it to the warehouse and its cellar. Our own carcass item
/// (createacolony:carcass, 0.170.0) is gone.
/// </summary>
public partial class ColonyManager
{
    /// <summary>Set once the Butchering mod is found, so the static hut-junk test can keep empty buckets.</summary>
    static bool butcheringModLoaded;

    /// <summary>A whole dead animal: the Butchering mod's (0.217.0). Our own carcass item is gone (0.225.0).</summary>
    public static bool IsCarcass(ItemStack? s) => IsModCarcass(s);

    /// <summary>An empty bucket or other open liquid container, kept at the Butcher's Hut for blood when the Butchering mod is installed.</summary>
    public static bool IsEmptyBucketForBlood(ItemStack? s) =>
        butcheringModLoaded && s?.Block is BlockLiquidContainerTopOpened lc && lc.GetContent(s) == null;

    /// <summary>True when the Butchering mod is installed.</summary>
    public bool ButcheringMod => butcheringModLoaded = !string.IsNullOrEmpty(Config.ButcheringModId) && sapi.ModLoader.IsModEnabled(Config.ButcheringModId);

    /// <summary>
    /// True while a living butcher works at a Butcher's Hut, with the Butchering mod installed (0.225.0). Then hunters
    /// (and herders) bring dead animals home whole, and settlers without a job leave them for the butcher.
    /// </summary>
    public bool ButcherWorks(Colony colony) =>
        ButcheringMod && colony.Citizens.Any(c => c.Alive && c.JobCode == Jobs.Butcher && c.WorkplacePos != null && GetBuilding(colony, c.WorkplacePos) is { Type: BuildingTypes.Butcher, Removing: false });

    /// <summary>True when this dead animal should go to the butcher whole: there is one, and nobody has started skinning it.</summary>
    public bool ForTheButcher(Colony colony, Entity carcass) =>
        !carcass.Alive && carcass.GetBehavior<EntityBehaviorHarvestable>() is { IsHarvested: false } && ButcherWorks(colony)
        // 0.225.0: only an animal the mod lets you pick up whole; any other is skinned where it lies.
        && CanPickUpWhole(carcass)
        // Bug 72 (0.217.6): with the Butchering mod, only while a hook or table can be reached; else skinned where it lies.
        && (!ButcheringMod || ButcherStationReachable(colony));

    /// <summary>
    /// Picks up a dead animal whole as the Butchering mod's own item, as a player does; the dead animal is gone. Null
    /// without the mod, for an animal the mod has no whole item for, or one already skinned (skin it instead).
    /// </summary>
    public ItemStack? PickUpCarcass(Colony colony, EntityAgent settler, Entity animal)
    {
        if (animal.Alive || animal.GetBehavior<EntityBehaviorHarvestable>() is not { IsHarvested: false }) return null;
        if (PickUpModCarcass(animal) is not { } modWhole) return null;
        carcassClaims.Remove(animal.EntityId);
        sapi.World.DespawnEntity(animal, new EntityDespawnData { Reason = EnumDespawnReason.Removed });
        sapi.World.PlaySoundAt(new AssetLocation("sounds/player/collect"), settler, null, true, 16);
        return modWhole;
    }

    /// <summary>True when this dead animal can be picked up whole: the Butchering mod is installed and has an item for it.</summary>
    public bool CanPickUpWhole(Entity animal) => PickUpModCarcass(animal) != null;

    /// <summary>The name of a whole dead animal, as the mod names it.</summary>
    public static string CarcassAnimalName(ItemStack carcass) => carcass.GetName();

    /// <summary>Puts what the butcher cut into the hut storage (food in the coolest chest first); what does not fit lands by the hut.</summary>
    public void StoreCuts(Colony colony, Building hut, IEnumerable<ItemStack> cuts)
    {
        var storage = HutStorage(colony, hut).ToList();
        foreach (var cut in cuts)
        {
            foreach (var chest in CanSpoil(cut) ? CoolestFirst(storage, cut) : storage)
            {
                if (cut.StackSize <= 0) break;
                PutItems(chest, cut);
            }
            if (cut.StackSize > 0) sapi.World.SpawnItemEntity(cut, hut.HutPos.ToVec3d().Add(0.5, 1, 0.5));
        }
    }

    /// <summary>
    /// A Butchering mod hook or table in the Butcher's Hut (or within a few blocks of its block), where the butcher
    /// works. Null without the mod or without one.
    /// </summary>
    public BlockPos? ButcheringStation(Colony colony, Building hut)
    {
        if (!ButcheringMod || Config.ButcheringStations is not { Length: > 0 } codes) return null;
        long now = sapi.World.ElapsedMilliseconds;
        if (stationCache.TryGetValue(hut.BuildingId, out var cached) && now < cached.Until) return cached.Pos;
        var patterns = codes.Select(c => new AssetLocation(c)).ToArray();
        BlockPos min, max;
        if (hut.Level > 0)
        {
            (min, max) = ZoneOf(hut);
        }
        else
        {
            min = hut.HutPos.AddCopy(-6, -2, -6);
            max = hut.HutPos.AddCopy(6, 3, 6);
        }
        BlockPos? found = null;
        double best = double.MaxValue;
        var h = hut.HutPos;
        sapi.World.BlockAccessor.WalkBlocks(min, max, (block, x, y, z) =>
        {
            if (block.Id == 0 || block.Code == null || !patterns.Any(p => WildcardUtil.Match(p, block.Code))) return;
            double d = (x - h.X) * (x - h.X) + (y - h.Y) * (y - h.Y) + (z - h.Z) * (z - h.Z);
            if (d < best)
            {
                best = d;
                found = new BlockPos(x, y, z, h.dimension);
            }
        });
        stationCache[hut.BuildingId] = (found, now + 30_000);
        return found;
    }

    readonly Dictionary<int, (BlockPos? Pos, long Until)> stationCache = new();

    /// <summary>A dead animal for this butcher to pick up: within its work area, on the colony's land or killed by its hunters or herders, not skinned yet and not taken by someone else.</summary>
    public Entity? CarcassForButcher(Colony colony, Building hut, EntityAgent butcher, System.Func<BlockPos, bool> skip)
    {
        long now = sapi.World.ElapsedMilliseconds;
        int r = GatherRadius(hut);
        var center = hut.HutPos.ToVec3d().Add(0.5, 0, 0.5);
        return sapi.World.GetEntitiesAround(center, Math.Min(r, 64), 24, e => !e.Alive && e.GetBehavior<EntityBehaviorHarvestable>() is { IsHarvested: false })
            .Where(e => e.Pos.HorDistanceTo(center) <= r && !skip(e.Pos.AsBlockPos) && e is not EntityPlayer && e is not Settlers.EntitySettler && CanPickUpWhole(e))
            .Where(e => e.WatchedAttributes.GetString(HuntedByAttr) == colony.ColonyId || InClaim(colony, e.Pos.AsBlockPos) || ZoneAt(colony, e.Pos.AsBlockPos) != null)
            .Where(e => !carcassClaims.TryGetValue(e.EntityId, out var c) || c.By == butcher.EntityId || c.Until < now)
            .OrderBy(e => e.Pos.SquareDistanceTo(butcher.Pos.XYZ))
            .FirstOrDefault();
    }

    /// <summary>A chest of the colony's other huts or the warehouse with carcasses in it (a Hunter's Hut first), nearest first.</summary>
    public BlockEntityContainer? CarcassChest(Colony colony, Building butcherHut, Vec3d from)
    {
        var chests = colony.Buildings.Where(b => b.Type is BuildingTypes.Hunter && !b.Removing).SelectMany(b => HutStorage(colony, b))
            .Concat(WarehouseContainers(colony))
            .Where(c => c.Inventory.Any(s => !s.Empty && IsCarcass(s.Itemstack)));
        return chests.OrderBy(c => c.Pos.DistanceSqTo(from.X, from.Y, from.Z)).FirstOrDefault();
    }

    /// <summary>
    /// Where a hunter takes its carcasses: the nearest Butcher's Hut with a butcher, and the place there to walk to (a
    /// free hook's standing spot, else a chest with room, else the hut block, by which it lays them on the ground).
    /// Null when there is none.
    /// </summary>
    public (Building Hut, BlockPos At)? ButcherDropOff(Colony colony, Vec3d from)
    {
        foreach (var hut in colony.Buildings.Where(b => b.Type == BuildingTypes.Butcher && !b.Removing && WorkerAt(colony, b, Jobs.Butcher) != null)
            .OrderBy(b => b.HutPos.DistanceSqTo(from.X, from.Y, from.Z)))
        {
            if (ButcheringMod && FreeHook(colony, hut) is { } hook && StationStand(colony, hut, hook) is { } stand) return (hut, stand);
            var chest = HutStorage(colony, hut).FirstOrDefault(c => c.Inventory.Any(s => s.Empty));
            if (chest != null) return (hut, chest.Pos);
            return (hut, hut.HutPos);
        }
        return null;
    }

    /// <summary>
    /// Leaves the carcasses a settler carries at this Butcher's Hut. Bug 72 (0.217.6, PlaguePhreak 06:41): a whole animal of
    /// the Butchering mod goes on a free hook first (big ones fit only a Butchering Bag, never a chest); then into the
    /// hut storage if it fits; else it is laid on the ground by the hut for the Butcher. Returns how many it left.
    /// </summary>
    public int DeliverCarcasses(Colony colony, CitizenRecord citizen, Building butcherHut)
    {
        int n = 0;
        var storage = HutStorage(colony, butcherHut).ToList();
        while (TakeFromPack(colony, citizen, IsCarcass, 1) is { } carcass)
        {
            if (IsModCarcass(carcass) && ModCarcassState(carcass) == "dead" && FreeHook(colony, butcherHut) is { } hook && HangWhole(hook, carcass))
            {
                n++;
                continue;
            }
            foreach (var chest in storage)
            {
                if (carcass.StackSize <= 0) break;
                PutItems(chest, carcass);
            }
            if (carcass.StackSize > 0 && IsModCarcass(carcass) && LayCarcassDown(colony, butcherHut, carcass)) carcass.StackSize = 0;
            if (carcass.StackSize > 0)
            {
                AddToPack(colony, citizen, carcass, false);
                break;
            }
            n++;
        }
        return n;
    }

    /// <summary>The Butcher's Hut window lines.</summary>
    List<string> ButcherInfo(Colony colony, Building hut)
    {
        if (!ButcheringMod) return new List<string> { Lang.Get("createacolony:butcher-needs-mod") };
        var lines = new List<string>
        {
            Lang.Get("createacolony:butcher-progress", hut.StatTotals.Where(s => s.Key.StartsWith("butchered:")).Sum(s => s.Value)),
            Lang.Get("createacolony:butcher-waiting", HutStorage(colony, hut).Sum(c => c.Inventory.Where(s => !s.Empty && IsCarcass(s.Itemstack)).Sum(s => s.StackSize)))
        };
        if (ButcheringMod)
        {
            lines.Add(Lang.Get(ButcheringStation(colony, hut) != null ? "createacolony:butchering-mod-station" : "createacolony:butchering-mod-nostation"));
        }
        return lines;
    }
}
