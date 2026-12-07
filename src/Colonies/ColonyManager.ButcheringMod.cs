using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.217.0 (design "Butcher with the Butchering mod", PlaguePhreak 01:48-01:51). Only when the Butchering mod by
/// CaptainOats is installed (nothing of it is copied, bundled or compiled against: its classes are found by name).
/// - Settlers pick up a dead animal whole as the mod's own item (butchering:dead...-dead), as a player does, while a
///   Butcher works; it goes into a Butchering Bag first.
/// - The Butcher hangs it on a free skinning hook in its hut and skins it with a knife (hide, fat and fur come off),
///   the mod then lets it bleed out by itself (1 to 4 hours, blood into a bucket under the hook if there is one), and
///   the Butcher takes it down and cuts it up on the butchering table (80, 100 or 120% of the meat), with bones from
///   the carcass. The mod's own code needs a player for these steps, so the same sums are done here.
/// - The Butcher asks for a better table once a hut of the colony makes one, and swaps it in.
/// Without hooks and a table in the hut, the Butcher cuts the mod's dead animal up whole at the hut block. Without the
/// mod there is no Butcher at all (0.225.0, PlaguePhreak 2026-12-07; our own carcass item is gone).
/// </summary>
public partial class ColonyManager
{
    /// <summary>What the skinning hook gives (the rest comes off on the table), as in the mod.</summary>
    static readonly string[] SkinningRackExclusives = { "hide-", "fat", "feather", "fleece-", "wool-", "hair-", "fur-", "pelt-", "ivory-" };
    /// <summary>Besides food, these come off lighter from a thin animal, as in the mod.</summary>
    static readonly string[] AnimalWeightDoesApply = { "sinew", "offal" };

    /// <summary>A whole dead animal of the Butchering mod (any state: dead, skinned, bled out, rotten).</summary>
    public static bool IsModCarcass(ItemStack? s) => s?.Collectible is { } c && c.Code?.Domain == "butchering" && c.GetType().Name == "ItemButcherable";

    /// <summary>The mod carcass's state: dead, skinned, bledout or rotten.</summary>
    public static string ModCarcassState(ItemStack s) => s.Collectible.Variant?["state"] ?? "";

    static string WorkLoad(ItemStack s) => s.ItemAttributes?["butcheringWorkLoad"]?.AsString("small") ?? "small";

    /// <summary>Seconds a step takes at the hook or table, as for a player (2.6, 4.6 or 6.6 by the animal's size).</summary>
    public static float ModCarcassSeconds(ItemStack? s) => s == null ? 4.6f : WorkLoad(s) switch { "large" => 6.6f, "medium" => 4.6f, _ => 2.6f };

    /// <summary>True when the Butcher works the mod's way: the mod is installed and its hut has a hook and a table.</summary>
    public bool ButcherUsesHooks(Colony colony, Building hut) => ButcheringMod && ButcherHooks(colony, hut).Count > 0 && ButcherTable(colony, hut) != null;

    readonly Dictionary<int, (List<BlockPos> Hooks, BlockPos? Table, long Until)> butcherStations = new();

    void ScanButcherStations(Colony colony, Building hut)
    {
        long now = sapi.World.ElapsedMilliseconds;
        if (butcherStations.TryGetValue(hut.BuildingId, out var cached) && now < cached.Until) return;
        BlockPos min, max;
        if (hut.Level > 0) (min, max) = ZoneOf(hut);
        else
        {
            min = hut.HutPos.AddCopy(-6, -2, -6);
            max = hut.HutPos.AddCopy(6, 3, 6);
        }
        var hooks = new List<BlockPos>();
        BlockPos? table = null;
        var ba = sapi.World.BlockAccessor;
        ba.WalkBlocks(min, max, (block, x, y, z) =>
        {
            if (block.Id == 0 || block.Code?.Domain != "butchering" || block.EntityClass == null) return;
            if (block.EntityClass == "ButcherHook") hooks.Add(new BlockPos(x, y, z, hut.HutPos.dimension));
            else if (block.EntityClass == "ButcherTable" && table == null) table = new BlockPos(x, y, z, hut.HutPos.dimension);
        });
        // Bug 72 (0.217.6): only hooks and a table a settler can stand by at the hut's floor level count (one 2 up past
        // packed dirt was never reached).
        hooks.RemoveAll(h => StationStand(colony, hut, h) == null);
        if (table != null && StationStand(colony, hut, table) == null) table = null;
        butcherStations[hut.BuildingId] = (hooks, table, now + 30_000);
    }

    public List<BlockPos> ButcherHooks(Colony colony, Building hut)
    {
        ScanButcherStations(colony, hut);
        return butcherStations[hut.BuildingId].Hooks;
    }

    public BlockPos? ButcherTable(Colony colony, Building hut)
    {
        ScanButcherStations(colony, hut);
        return butcherStations[hut.BuildingId].Table;
    }

    /// <summary>The one slot of a hook or table (the mod's block entities are containers with one slot).</summary>
    ItemSlot? StationSlot(BlockPos pos) => sapi.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityContainer c && c.Inventory.Count > 0 ? c.Inventory[0] : null;

    /// <summary>0.218.0 (bug 79): how many hooks have nothing on them.</summary>
    public int FreeHookCount(Colony colony, Building hut) => ButcherHooks(colony, hut).Count(p => StationSlot(p) is { Empty: true });

    /// <summary>
    /// 0.218.0 (bug 79): dead animals the Butcher carries with no free hook for them: into the hut's storage when they
    /// fit a chest (small animals), else on the floor inside the hut. Returns how many were put down.
    /// </summary>
    public int PutDownWaitingCarcasses(Colony colony, CitizenRecord butcher, Building hut, int count)
    {
        int done = 0;
        var storage = HutStorage(colony, hut).ToList();
        for (int i = 0; i < count; i++)
        {
            if (TakeFromPack(colony, butcher, s => IsModCarcass(s) && ModCarcassState(s) == "dead", 1) is not { } dead) break;
            foreach (var chest in storage)
            {
                if (dead.StackSize <= 0) break;
                PutItems(chest, dead);
            }
            if (dead.StackSize > 0 && !LayCarcassDown(colony, hut, dead))
            {
                AddToPack(colony, butcher, dead, false);
                break;
            }
            done++;
        }
        if (done > 0) Diary(butcher, $"put {done} dead animal(s) down at the hut to wait for a free hook");
        return done;
    }

    /// <summary>A hook with nothing on it.</summary>
    public BlockPos? FreeHook(Colony colony, Building hut) => ButcherHooks(colony, hut).FirstOrDefault(p => StationSlot(p) is { Empty: true });

    /// <summary>A hook whose animal has bled out (or rotted) and can come down.</summary>
    public BlockPos? HookReady(Colony colony, Building hut) => ButcherHooks(colony, hut)
        .FirstOrDefault(p => StationSlot(p) is { Empty: false } slot && IsModCarcass(slot.Itemstack) && ModCarcassState(slot.Itemstack) is "bledout" or "rotten");

    /// <summary>
    /// Picks up a dead animal whole as the Butchering mod's item, the way the mod does for a player. Null when the
    /// animal has no such item (or the mod is not installed).
    /// </summary>
    ItemStack? PickUpModCarcass(Entity animal)
    {
        if (!ButcheringMod) return null;
        var behavior = animal.SidedProperties?.Behaviors?.FirstOrDefault(b => b.GetType().Name == "EntityBehaviorButcherable");
        if (behavior?.GetType().GetField("item", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(behavior) is not CollectibleObject item) return null;
        CollectibleObject? kind = item;
        if (!string.IsNullOrEmpty(item.Variant?["texture"]))
        {
            kind = sapi.World.GetItem(item.CodeWithVariant("texture", (animal.WatchedAttributes.GetInt("textureIndex") + 1).ToString()))
                ?? sapi.World.GetItem(item.CodeWithVariant("texture", "1"));
        }
        if (kind == null) return null;
        var stack = new ItemStack(kind);
        if (animal.GetBehavior<EntityBehaviorHarvestable>() is { } h)
        {
            stack.Attributes.SetFloat("animalWeight", h.AnimalWeight);
            if (HarvestDropsField?.GetValue(h) is BlockDropItemStack[] drops) stack.Attributes.SetString("AnimalDrops", JsonConvert.SerializeObject(drops));
        }
        if (animal.WatchedAttributes.HasAttribute("generation")) stack.Attributes.SetInt("generation", animal.WatchedAttributes.GetInt("generation"));
        if (animal.GetBehavior<EntityBehaviorDeadDecay>() is { } decay
            && decay.GetType().GetField("typeAttributes", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(decay) is JsonObject typeAttrs
            && typeAttrs["decayedBlock"].Exists)
        {
            stack.Attributes.SetString("AnimalCarcass", typeAttrs["decayedBlock"].AsString());
        }
        return stack;
    }

    /// <summary>
    /// How many whole animals a settler takes home at once: config CarcassLoad, or as many as its Butchering Bags
    /// hold when it has them (PlaguePhreak 01:50: home when the bags are full).
    /// </summary>
    public int CarcassLoadFor(CitizenRecord citizen)
    {
        int bagSlots = PackPools(citizen).Where(p => p.Special && (p.Flags & 32768) != 0).Sum(p => p.Slots);
        return Math.Max(Math.Max(1, Config.CarcassLoad), bagSlots);
    }

    /// <summary>PlaguePhreak 01:50 (q2): home before the first animal carried would rot: one of them has used up half its fresh time.</summary>
    public bool CarcassSpoiling(CitizenRecord citizen)
    {
        foreach (var stack in PackItems(citizen).Where(IsModCarcass))
        {
            var state = stack.Collectible.UpdateAndGetTransitionState(sapi.World, new DummySlot(stack), EnumTransitionType.Perish);
            if (state != null && state.FreshHours > 0 && state.FreshHoursLeft <= state.FreshHours * 0.5f) return true;
        }
        return false;
    }

    /// <summary>
    /// A mod carcass the Butcher's Hut has no hook or table for: both steps at once at the hut block, with the same
    /// sums (the hut block counts as a simple table).
    /// </summary>
    public List<ItemStack> CutModWhole(Building hut, EntityAgent worker, ItemStack carcass)
    {
        var at = sapi.World.BlockAccessor.GetBlock(hut.HutPos);
        var loot = ModCarcassLoot(carcass, at, worker, skin: true);
        loot.AddRange(ModCarcassLoot(carcass, at, worker, skin: false));
        if (carcass.Attributes.GetString("AnimalCarcass") is { } carcassCode && sapi.World.GetBlock(new AssetLocation(carcassCode)) is { } bones)
        {
            foreach (var drop in bones.Drops ?? Array.Empty<BlockDropItemStack>())
            {
                drop.Resolve(sapi.World, "Vintage Colonies carcass ", bones.Code);
                if (drop.GetNextItemStack() is { StackSize: > 0 } bone) loot.Add(bone);
            }
        }
        return loot;
    }

    /// <summary>A copy of the carcass in another state, keeping what it carries (weight, drops, carcass block).</summary>
    ItemStack? ModCarcassAs(ItemStack old, string state, bool resetTexture)
    {
        var c = old.Collectible;
        var code = resetTexture && !string.IsNullOrEmpty(c.Variant?["texture"])
            ? c.CodeWithVariants(new[] { "texture", "state" }, new[] { "1", state })
            : c.CodeWithVariant("state", state);
        if (sapi.World.GetItem(code) is not { } item) return null;
        var stack = new ItemStack(item);
        foreach (var key in new[] { "animalWeight", "AnimalCarcass", "AnimalDrops" })
        {
            if (!old.Attributes.HasAttribute(key)) continue;
            if (key == "animalWeight") stack.Attributes.SetFloat(key, old.Attributes.GetFloat(key));
            else stack.Attributes.SetString(key, old.Attributes.GetString(key));
        }
        return stack;
    }

    /// <summary>What the mod gives at a hook (skin=true) or at the table, for this carcass and station block.</summary>
    List<ItemStack> ModCarcassLoot(ItemStack carcass, Block station, EntityAgent worker, bool skin)
    {
        var rewards = carcass.ItemAttributes?[skin ? "skinningRewards" : "butcheringRewards"]?.AsObject<BlockDropItemStack[]>(Array.Empty<BlockDropItemStack>(), carcass.Collectible.Code.Domain)
            ?? Array.Empty<BlockDropItemStack>();
        var animal = Array.Empty<BlockDropItemStack>();
        try { animal = JsonConvert.DeserializeObject<BlockDropItemStack[]>(carcass.Attributes.GetString("AnimalDrops", "[]")) ?? animal; }
        catch (Exception e) { Mod.Logger.Warning("[butchering] could not read the animal's drops: {0}", e.Message); }
        var excluded = carcass.ItemAttributes?["excludeRewards"]?.AsArray<string>(Array.Empty<string>()) ?? Array.Empty<string>();
        float efficiency = station.Attributes?["butcheringEfficiency"]?.AsFloat(1f) ?? 1f;
        float weight = carcass.Attributes.GetFloat("animalWeight", 1f);
        var loot = new List<ItemStack>();
        foreach (var drop in rewards.Concat(animal))
        {
            if (drop?.Code == null) continue;
            bool rack = SkinningRackExclusives.Any(x => drop.Code.Path.StartsWith(x));
            if (rack != skin || excluded.Any(x => drop.Code.Path == x)) continue;
            drop.Resolve(sapi.World, "Vintage Colonies butchering ", carcass.Collectible.Code);
            if (drop.ResolvedItemstack == null) continue;
            float mult = drop.DropModbyStat != null ? worker.Stats.GetBlended(drop.DropModbyStat) : 1f;
            var obj = drop.ResolvedItemstack.Collectible;
            var smelted = obj.CombustibleProps?.SmeltedStack?.ResolvedItemstack;
            if (obj.NutritionProps != null || smelted?.Collectible?.NutritionProps != null || AnimalWeightDoesApply.Any(x => drop.Code.Path.StartsWith(x))) mult *= weight;
            var stack = drop.GetNextItemStack(efficiency * mult * worker.Stats.GetBlended("animalLootDropRate"));
            if (stack != null && stack.StackSize > 0) loot.Add(stack);
        }
        if (skin)
        {
            // Antlers and the like the animal carried come off at the hook too.
            for (int i = 0; carcass.Attributes.HasAttribute("harvestableinventory-" + i); i++)
            {
                if (carcass.Attributes.GetItemstack("harvestableinventory-" + i) is { } extra && extra.ResolveBlockOrItem(sapi.World)) loot.Add(extra);
            }
        }
        return loot;
    }

    /// <summary>Hangs the carcass on the hook and skins it. The mod bleeds it out from here by itself. False when the hook is taken.</summary>
    public bool HangAndSkin(Colony colony, Building hut, EntityAgent worker, BlockPos hook, ItemStack carcass)
    {
        if (StationSlot(hook) is not { Empty: true } slot || sapi.World.BlockAccessor.GetBlockEntity(hook) is not { } be) return false;
        var block = sapi.World.BlockAccessor.GetBlock(hook);
        StoreCuts(colony, hut, ModCarcassLoot(carcass, block, worker, skin: true));
        var skinned = ModCarcassAs(carcass, "skinned", resetTexture: true) ?? carcass;
        slot.Itemstack = skinned;
        slot.MarkDirty();
        be.GetType().GetField("skinnedAt")?.SetValue(be, sapi.World.Calendar.ElapsedHours);
        be.MarkDirty(true);
        PutBucketUnder(colony, hut, hook);
        return true;
    }

    // ---- Bug 72 (0.217.6, test 6.2, PlaguePhreak 06:41) -------------------------------------------------------

    /// <summary>
    /// A hook with a whole animal on it that nobody has skinned yet (a Hunter hung it there): the Butcher skins it
    /// where it hangs.
    /// </summary>
    public BlockPos? HookWithDead(Colony colony, Building hut) => ButcherHooks(colony, hut)
        .FirstOrDefault(p => StationSlot(p) is { Empty: false } slot && IsModCarcass(slot.Itemstack) && ModCarcassState(slot.Itemstack) == "dead");

    /// <summary>Hangs a whole animal on a free hook without skinning it (a Hunter has no time to). False when the hook is taken.</summary>
    public bool HangWhole(BlockPos hook, ItemStack carcass)
    {
        if (StationSlot(hook) is not { Empty: true } slot || sapi.World.BlockAccessor.GetBlockEntity(hook) is not { } be) return false;
        slot.Itemstack = carcass;
        slot.MarkDirty();
        be.MarkDirty(true);
        return true;
    }

    /// <summary>Skins the animal hanging on the hook, as HangAndSkin does once it is up. False when there is none to skin.</summary>
    public bool SkinOnHook(Colony colony, Building hut, EntityAgent worker, BlockPos hook)
    {
        if (StationSlot(hook) is not { Empty: false } slot || slot.Itemstack is not { } dead || !IsModCarcass(dead) || ModCarcassState(dead) != "dead") return false;
        if (sapi.World.BlockAccessor.GetBlockEntity(hook) is not { } be) return false;
        var block = sapi.World.BlockAccessor.GetBlock(hook);
        StoreCuts(colony, hut, ModCarcassLoot(dead, block, worker, skin: true));
        slot.Itemstack = ModCarcassAs(dead, "skinned", resetTexture: true) ?? dead;
        slot.MarkDirty();
        be.GetType().GetField("skinnedAt")?.SetValue(be, sapi.World.Calendar.ElapsedHours);
        be.MarkDirty(true);
        PutBucketUnder(colony, hut, hook);
        return true;
    }

    /// <summary>
    /// A hook or table of a staffed Butcher's Hut that a settler can stand by (bug 72): only then are dead animals
    /// carried home whole. With none, hunters skin where the animal lies, as before.
    /// </summary>
    public bool ButcherStationReachable(Colony colony)
    {
        foreach (var hut in colony.Buildings.Where(b => b.Type == BuildingTypes.Butcher && !b.Removing && WorkerAt(colony, b, Jobs.Butcher) != null))
        {
            if (ButcherTable(colony, hut) != null || ButcherHooks(colony, hut).Count > 0) return true;
        }
        return false;
    }

    /// <summary>
    /// Lays a whole animal on the ground by the Butcher's Hut (PlaguePhreak 06:41: "the next best thing is to leave the
    /// animal on the floor"), as a player lays an item down. False when there is no spot.
    /// </summary>
    public bool LayCarcassDown(Colony colony, Building hut, ItemStack carcass)
    {
        var props = carcass.Collectible.GetBehavior<CollectibleBehaviorGroundStorable>()?.StorageProps;
        var pileBlock = sapi.World.GetBlock(new AssetLocation("game:groundstorage"));
        if (props == null || pileBlock == null) return false;
        var ba = sapi.World.BlockAccessor;
        var spot = FindPotterySpot(colony, hut, allowInside: true, insideFirst: true, test: ground =>
        {
            var pos = ground.UpCopy();
            if (!ba.GetBlock(ground).SideSolid[BlockFacing.UP.Index] || ba.GetBlock(pos).Replaceable < 6000 || ba.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) return null;
            if (hut.FormPos != null && pos.Equals(hut.FormPos) || hut.KnapPos != null && pos.Equals(hut.KnapPos)) return null;
            return pos;
        });
        if (spot == null) return false;
        ba.SetBlock(pileBlock.BlockId, spot);
        if (ba.GetBlockEntity(spot) is not BlockEntityGroundStorage pile)
        {
            ba.SetBlock(0, spot);
            return false;
        }
        pile.Inventory[0].Itemstack = carcass.Clone();
        pile.Inventory[0].MarkDirty();
        pile.DetermineStorageProperties(null);
        pile.MarkDirty(true);
        sapi.Logger.Notification("[createacolony] [butcher] {0} laid on the ground at {1} by the {2}", carcass.Collectible.Code, spot, BuildingName(hut));
        return true;
    }

    /// <summary>A whole animal lying on the ground by the Butcher's Hut, for the Butcher to pick up. Null when none.</summary>
    public BlockPos? CarcassOnGround(Colony colony, Building hut, System.Func<BlockPos, bool> skip)
    {
        var ba = sapi.World.BlockAccessor;
        int r = Math.Max(2, Config.PotterSpotRadius) + 2;
        BlockPos? best = null;
        var pos = new BlockPos(hut.HutPos.dimension);
        for (int dx = -r; dx <= r; dx++)
        for (int dz = -r; dz <= r; dz++)
        for (int dy = -2; dy <= 2; dy++)
        {
            pos.Set(hut.HutPos.X + dx, hut.HutPos.Y + dy, hut.HutPos.Z + dz);
            if (ba.GetBlockEntity(pos) is not BlockEntityGroundStorage pile || pile is BlockEntityPitKiln) continue;
            if (!pile.Inventory.Any(s => !s.Empty && IsModCarcass(s.Itemstack)) || skip(pos)) continue;
            if (best == null || pos.DistanceSqTo(hut.HutPos.X, hut.HutPos.Y, hut.HutPos.Z) < best.DistanceSqTo(hut.HutPos.X, hut.HutPos.Y, hut.HutPos.Z)) best = pos.Copy();
        }
        return best;
    }

    /// <summary>Takes a whole animal off a pile on the ground. Null when there is none.</summary>
    public ItemStack? TakeCarcassFromGround(BlockPos pos)
    {
        var ba = sapi.World.BlockAccessor;
        if (ba.GetBlockEntity(pos) is not BlockEntityGroundStorage pile) return null;
        var slot = pile.Inventory.FirstOrDefault(s => !s.Empty && IsModCarcass(s.Itemstack));
        if (slot == null) return null;
        var stack = slot.TakeOutWhole();
        slot.MarkDirty();
        if (pile.Inventory.All(s => s.Empty)) ba.SetBlock(0, pos);
        else pile.MarkDirty(true);
        return stack;
    }

    /// <summary>Takes the bled-out (or rotten) animal off the hook. Null when there is none.</summary>
    public ItemStack? TakeOffHook(BlockPos hook)
    {
        if (StationSlot(hook) is not { Empty: false } slot || sapi.World.BlockAccessor.GetBlockEntity(hook) is not { } be) return null;
        var stack = slot.TakeOutWhole();
        be.GetType().GetField("skinnedAt")?.SetValue(be, 0.0);
        be.MarkDirty(true);
        return stack;
    }

    /// <summary>Cuts up a bled-out animal on the table: meat and the rest, and the bones of its carcass.</summary>
    public List<ItemStack> CutOnTable(BlockPos table, EntityAgent worker, ItemStack carcass)
    {
        var block = sapi.World.BlockAccessor.GetBlock(table);
        var loot = ModCarcassLoot(carcass, block, worker, skin: false);
        if (carcass.Attributes.GetString("AnimalCarcass") is { } carcassCode && sapi.World.GetBlock(new AssetLocation(carcassCode)) is { } bones)
        {
            foreach (var drop in bones.Drops ?? Array.Empty<BlockDropItemStack>())
            {
                drop.Resolve(sapi.World, "Vintage Colonies carcass ", bones.Code);
                if (drop.GetNextItemStack() is { StackSize: > 0 } bone) loot.Add(bone);
            }
        }
        return loot;
    }

    /// <summary>
    /// PlaguePhreak 01:50 (q3): blood goes into a bucket only when the Butcher has one. A spare empty bucket from the hut
    /// storage is set on the floor under the hook, where the mod pours the blood (up to 6 blocks down).
    /// </summary>
    void PutBucketUnder(Colony colony, Building hut, BlockPos hook)
    {
        if (!Config.ButcherCatchesBlood) return;
        var ba = sapi.World.BlockAccessor;
        for (int dy = 1; dy <= 6; dy++)
        {
            var at = hook.DownCopy(dy);
            if (ba.GetBlockEntity(at) is BlockEntityBucket) return;
            if (ba.GetBlock(at).Replaceable < 6000) return; // something solid before any bucket: nowhere to put one
            if (ba.GetBlock(at.DownCopy()).SideSolid[BlockFacing.UP.Index])
            {
                foreach (var chest in HutStorage(colony, hut))
                {
                    var slot = chest.Inventory.FirstOrDefault(s => !s.Empty && s.Itemstack.Block is BlockBucket b && b.GetContent(s.Itemstack) == null);
                    if (slot == null) continue;
                    var bucket = slot.TakeOut(1);
                    slot.MarkDirty();
                    chest.MarkDirty(true);
                    ba.SetBlock(bucket.Block.Id, at);
                    return;
                }
                return;
            }
        }
    }

    /// <summary>
    /// 0.217.7 (PlaguePhreak 06:46: "when buckets are available he collects blood"): when an animal comes off the hook, the
    /// blood in the bucket under it is poured into a barrel of the hut; with no barrel with room the bucket itself is
    /// carried into the hut storage, and the next animal gets a fresh empty one (PutBucketUnder). True when a bucket was brought in.
    /// </summary>
    public bool BringBloodIn(Colony colony, Building hut, BlockPos hook)
    {
        var ba = sapi.World.BlockAccessor;
        for (int dy = 1; dy <= 6; dy++)
        {
            var at = hook.DownCopy(dy);
            if (ba.GetBlockEntity(at) is BlockEntityBucket be)
            {
                var block = ba.GetBlock(at);
                if (be.GetContent() is not { } blood) return false;
                // PlaguePhreak 06:47: full or not, the blood goes into a barrel in the Butcher's Hut when one has room;
                // the empty bucket stays under the hook for the next animal.
                if (block is BlockLiquidContainerBase bucketBlock)
                {
                    string code = blood.Collectible.Code.ToString();
                    var barrel = AllNear<BlockEntityBarrel>(hut.HutPos, 8)
                        .Where(b => !b.Sealed && b.Inventory[0].Empty && (b.Inventory[1].Empty || b.Inventory[1].Itemstack.Collectible.Code.ToString() == code))
                        .OrderByDescending(b => b.Inventory[1].Empty ? 0 : 1)
                        .FirstOrDefault(b => BarrelLitres(b) < b.CapacityLitres - 0.1f);
                    if (barrel != null && ba.GetBlock(barrel.Pos) is BlockLiquidContainerBase barrelBlock)
                    {
                        float litres = bucketBlock.GetCurrentLitres(at);
                        int moved = barrelBlock.TryPutLiquid(barrel.Pos, blood.Clone(), litres);
                        if (moved > 0)
                        {
                            bucketBlock.TryTakeContent(at, moved);
                            be.MarkDirty(true);
                            barrel.MarkDirty(true);
                            Mod.Logger.Notification("[butchering] {0}: poured {1:0.#} L of blood into the barrel at {2}", BuildingName(hut), moved / (BlockLiquidContainerBase.GetContainableProps(blood)?.ItemsPerLitre ?? 1f), barrel.Pos);
                            if (be.GetContent() == null) return true;
                            blood = be.GetContent()!;
                        }
                    }
                }
                // No barrel with room: the bucket itself goes into the hut storage.
                var stack = block.OnPickBlock(sapi.World, at);
                if (stack == null) return false;
                ba.SetBlock(0, at);
                ba.TriggerNeighbourBlockUpdate(at);
                StoreCuts(colony, hut, new[] { stack });
                Mod.Logger.Notification("[butchering] {0}: brought a bucket of blood in from under the hook", BuildingName(hut));
                return true;
            }
            if (ba.GetBlock(at).Replaceable < 6000) return false;
        }
        return false;
    }

    /// <summary>
    /// 0.217.7: a Butcher with hooks asks for a wooden bucket when it has no empty one (in storage or under a free hook),
    /// once some hut of the colony makes buckets.
    /// </summary>
    public void AskForBloodBucket(Colony colony, Building hut)
    {
        if (!Config.ButcherCatchesBlood) return;
        bool Empty(ItemStack s) => s.Block is BlockBucket b && b.GetContent(s) == null;
        if (HutStorage(colony, hut).Any(c => c.Inventory.Any(sl => !sl.Empty && Empty(sl.Itemstack)))) return;
        var ba = sapi.World.BlockAccessor;
        foreach (var hook in ButcherHooks(colony, hut))
            for (int dy = 1; dy <= 6; dy++)
                if (ba.GetBlockEntity(hook.DownCopy(dy)) is BlockEntityBucket be && be.GetContent() == null) return;
        if (!ColonyMakes(colony, s => s.Block is BlockBucket)) return;
        EnsureCraftRequest(colony, hut, "game:woodbucket", 1);
    }

    /// <summary>
    /// PlaguePhreak 01:50 (q4): the Butcher asks for a better table (simple, then advanced) once a hut of the colony makes
    /// one; when it is in the hut storage, it takes the old table's place (same spot and facing) and the old one is stored.
    /// </summary>
    public void UpgradeButcherTable(Colony colony, Building hut)
    {
        if (!Config.ButcherAsksBetterTable || ButcherTable(colony, hut) is not { } pos) return;
        var ba = sapi.World.BlockAccessor;
        var table = ba.GetBlock(pos);
        string type = table.Variant?["type"] ?? "";
        string? next = type switch { "primitive" => "simple", "simple" => "advanced", _ => null };
        if (next == null) return;
        var storage = HutStorage(colony, hut).ToList();
        string wanted = "butchering:butchertable-" + next + "-*";
        bool Fits(ItemStack s) => s.Collectible.Code.Domain == "butchering" && s.Collectible.Code.Path.StartsWith("butchertable-" + next);
        if (TakeItems(storage, Fits, 1) is { } better)
        {
            var replacement = sapi.World.GetBlock(table.CodeWithVariant("type", next));
            if (replacement == null)
            {
                PutBack(storage, better);
                return;
            }
            ba.ExchangeBlock(replacement.Id, pos);
            ba.MarkBlockDirty(pos);
            var old = sapi.World.GetBlock(table.CodeWithVariant("side", "north")) ?? table;
            StoreCuts(colony, hut, new[] { new ItemStack(old) });
            foreach (var r in colony.Requests.Where(r => r.ItemCode == wanted && r.LeasedByCitizenId == 0).ToList()) CancelRequest(colony, r, "the better table is in");
            butcherStations.Remove(hut.BuildingId);
            Mod.Logger.Notification("[butchering] {0}: the {1} table replaced the {2} one", BuildingName(hut), next, type);
            return;
        }
        if (colony.Requests.Any(r => r.ItemCode == wanted)) return;
        if (!ColonyMakes(colony, Fits)) return;
        if (storage.FirstOrDefault() is { } dest) AddRequest(colony, wanted, 1, dest.Pos, RequestTag(hut));
    }
}
