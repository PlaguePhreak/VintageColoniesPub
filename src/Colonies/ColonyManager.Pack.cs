using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;
using ItemMatch = System.Func<Vintagestory.API.Common.ItemStack, bool>;

namespace CreateAColony.Colonies;

/// <summary>
/// A settler's own inventory, kept on its record so nothing is lost on a save or a trip cut short.
/// 0.217.0 (inventory rework, PlaguePhreak 01:29): 9 slots that take anything, and up to four bags (baskets, backpacks,
/// quivers, mining bags, butchering bags...) add exactly the slots the game gives them. A bag with a limit (its
/// storageFlags) only takes what it allows, as for the player; matching items go into such bags first.
/// The inventory is kept as a plain list of stacks: which bag a stack sits in is worked out (PackLayout).
/// </summary>
public partial class ColonyManager
{
    /// <summary>The settler's own inventory slots, beside its bags.</summary>
    public const int PackBaseSlots = 9;
    /// <summary>The player's number of bag slots.</summary>
    public const int MaxBags = 4;
    /// <summary>The game's "general" storage flag: what an ordinary bag takes.</summary>
    public const int GeneralStorage = 1;

    /// <summary>Slots a bag adds, or 0 if the item is not a bag.</summary>
    public static int BagSlots(ItemStack stack) => stack.ItemAttributes?["backpack"]?["quantitySlots"]?.AsInt(0) ?? 0;

    /// <summary>What a bag takes (the game's storageFlags; ordinary bags take general items).</summary>
    public static int BagFlags(ItemStack bag) => bag.ItemAttributes?["backpack"]?["storageFlags"]?.AsInt(GeneralStorage) ?? GeneralStorage;

    /// <summary>The colour the game tints a bag's slots with, or null.</summary>
    public static string? BagColor(ItemStack bag) => bag.ItemAttributes?["backpack"]?["slotBgColor"]?.AsString(null);

    /// <summary>True for a bag that takes general items (a basket, a backpack); false for a quiver, mining bag and the like.</summary>
    public static bool IsNormalBag(ItemStack bag) => (BagFlags(bag) & GeneralStorage) != 0;

    /// <summary>True when the bag may hold the item, by the game's rule: they share a storage flag.</summary>
    public static bool BagTakes(int bagFlags, ItemStack item) => (bagFlags & (int)item.Collectible.StorageFlags) != 0;

    /// <summary>One group of slots in a settler's inventory: its own 9 (Flags 0, take anything) or one bag's.</summary>
    public sealed record PackPool(int Slots, int Flags, string? Color)
    {
        public bool Takes(ItemStack stack) => Flags == 0 || BagTakes(Flags, stack);
        /// <summary>A bag only for some things (a quiver): matching items go here first.</summary>
        public bool Special => Flags != 0 && (Flags & GeneralStorage) == 0;
    }

    /// <summary>The settler's slot groups: its own slots (with the Pack Mule trait and Hauling perks), then each bag.</summary>
    public List<PackPool> PackPools(CitizenRecord citizen)
    {
        var bags = PackBags(citizen);
        int bagSlots = bags.Sum(BagSlots);
        int extra = (int)Math.Round((PackBaseSlots + bagSlots) * TraitMult(citizen, "packSlots")) - (PackBaseSlots + bagSlots) // Pack Mule
            + (ColonyOf(citizen) is { } colony ? (int)Math.Round(SkillPerk(colony, citizen, "packSlots")) : 0); // Hauling and Strength perks
        var pools = new List<PackPool> { new(Math.Max(1, PackBaseSlots + extra), 0, null) };
        foreach (var bag in bags)
        {
            if (BagSlots(bag) > 0) pools.Add(new PackPool(BagSlots(bag), BagFlags(bag), BagColor(bag)));
        }
        return pools;
    }

    /// <summary>
    /// Where each stack sits: one list per slot group (PackPools), and what fits nowhere. Stacks with the fewest
    /// places go first; each goes to a bag only for its kind first, then the settler's own slots, then an ordinary bag.
    /// </summary>
    public static List<List<ItemStack>> PackLayout(List<ItemStack> items, List<PackPool> pools, out List<ItemStack> overflow)
    {
        var placed = pools.Select(_ => new List<ItemStack>()).ToList();
        overflow = new List<ItemStack>();
        var order = items.Select((s, i) => (s, i, n: pools.Count(p => p.Takes(s)))).OrderBy(x => x.n).ThenBy(x => x.i);
        foreach (var (stack, _, _) in order)
        {
            int best = -1, bestRank = int.MaxValue;
            for (int i = 0; i < pools.Count; i++)
            {
                if (!pools[i].Takes(stack) || placed[i].Count >= pools[i].Slots) continue;
                int rank = pools[i].Special ? 0 : pools[i].Flags == 0 ? 1 : 2;
                if (rank < bestRank) { best = i; bestRank = rank; }
            }
            if (best >= 0) placed[best].Add(stack);
            else overflow.Add(stack);
        }
        return placed;
    }

    /// <summary>True when the stacks all fit in the settler's slots.</summary>
    bool AllFit(List<ItemStack> items, List<PackPool> pools)
    {
        PackLayout(items, pools, out var overflow);
        return overflow.Count == 0;
    }

    /// <summary>
    /// The inventory as the settler window shows it: the 9 own slots, then each bag's slots, with empty slots as null.
    /// What fits nowhere (an old save, a bag taken off) comes last.
    /// </summary>
    public List<ItemStack?> PackDisplay(CitizenRecord citizen, out List<PackPool> pools)
    {
        pools = PackPools(citizen);
        var placed = PackLayout(PackItems(citizen), pools, out var overflow);
        var display = new List<ItemStack?>();
        for (int i = 0; i < pools.Count; i++)
        {
            display.AddRange(placed[i]);
            for (int n = placed[i].Count; n < pools[i].Slots; n++) display.Add(null);
        }
        display.AddRange(overflow);
        return display;
    }

    /// <summary>The slot group a slot of the window's inventory belongs to (PackDisplay order), or null past the end.</summary>
    public static PackPool? PoolAt(List<PackPool> pools, int index)
    {
        foreach (var pool in pools)
        {
            if (index < pool.Slots) return pool;
            index -= pool.Slots;
        }
        return null;
    }

    List<ItemStack> Resolve(List<byte[]> data)
    {
        var stacks = new List<ItemStack>();
        foreach (var bytes in data)
        {
            var stack = new ItemStack(bytes);
            if (stack.ResolveBlockOrItem(sapi.World) && stack.StackSize > 0) stacks.Add(stack);
        }
        return stacks;
    }

    public List<ItemStack> PackItems(CitizenRecord citizen)
    {
        // Settlers saved before they had an inventory carried a single stack.
        if (citizen.CarriedStack != null)
        {
            citizen.Pack.Add(citizen.CarriedStack);
            citizen.CarriedStack = null;
        }
        return Resolve(citizen.Pack);
    }

    public List<ItemStack> PackBags(CitizenRecord citizen) => Resolve(citizen.Bags);

    /// <summary>A reed hand basket (basket, basket-*), never the reed chest or a basket trap.</summary>
    public static bool IsBasket(ItemStack stack) => stack.Collectible.Code is { Domain: "game" } code
        && (code.Path == "basket" || code.Path.StartsWith("basket-")) && BagSlots(stack) > 0;

    /// <summary>All the settler's slots: its own and its bags' (0.217.0: a basket adds the game's 3, config BasketPackSlots is gone).</summary>
    public int PackSlots(CitizenRecord citizen) => PackPools(citizen).Sum(p => p.Slots);

    public bool PackEmpty(CitizenRecord citizen) => citizen.Pack.Count == 0 && citizen.CarriedStack == null;

    /// <summary>True when no slot that takes ordinary things is free, so the next new kind of item has nowhere to go.</summary>
    public bool PackFull(CitizenRecord citizen)
    {
        var pools = PackPools(citizen);
        var placed = PackLayout(PackItems(citizen), pools, out var overflow);
        if (overflow.Count > 0) return true;
        for (int i = 0; i < pools.Count; i++)
        {
            if ((pools[i].Flags == 0 || (pools[i].Flags & GeneralStorage) != 0) && placed[i].Count < pools[i].Slots) return false;
        }
        return true;
    }

    /// <summary>True when one more stack of this kind would fit somewhere (a bag only for its kind counts).</summary>
    public bool PackHasRoomFor(CitizenRecord citizen, ItemStack stack)
    {
        var items = PackItems(citizen);
        var one = stack.Clone();
        one.StackSize = 1;
        if (items.Any(s => s.StackSize < s.Collectible.MaxStackSize && s.Equals(sapi.World, one, GlobalConstants.IgnoredStackAttributes))) return true;
        items.Add(one);
        return AllFit(items, PackPools(citizen));
    }

    /// <summary>How many matching items the settler carries, in its inventory and on its tool bar.</summary>
    public int PackCount(CitizenRecord citizen, ItemMatch match) => CarriedItems(citizen).Where(match).Sum(s => s.StackSize);

    /// <summary>The inventory and the tool bar together, for jobs looking for a tool or weapon they carry.</summary>
    public List<ItemStack> CarriedItems(CitizenRecord citizen) => PackItems(citizen).Concat(ToolBarItems(citizen).OfType<ItemStack>()).ToList();

    /// <summary>Stores the inventory back after stacks were changed in place; empty stacks are dropped.</summary>
    public void SavePack(Colony colony, CitizenRecord citizen, IEnumerable<ItemStack> stacks)
    {
        citizen.Pack = stacks.Where(s => s.StackSize > 0).Select(s => s.ToBytes()).ToList();
        MarkDirty(colony);
    }

    /// <summary>
    /// Puts as much of the stack as fits into the settler's inventory. A tool, weapon or shield goes to its
    /// free tool bar slot first, unless toolBar is false (a courier's load). The stack keeps what did not fit.
    /// </summary>
    public int AddToPack(Colony colony, CitizenRecord citizen, ItemStack stack, bool toolBar = true)
    {
        int moved = 0;
        if (toolBar && stack.StackSize > 0 && PutOnToolBar(colony, citizen, stack))
        {
            moved = 1;
            if (stack.StackSize <= 0) return moved;
        }
        var items = PackItems(citizen);
        var pools = PackPools(citizen);
        foreach (var slot in items)
        {
            if (stack.StackSize <= 0) break;
            if (!slot.Equals(sapi.World, stack, GlobalConstants.IgnoredStackAttributes)) continue;
            int n = Math.Min(stack.StackSize, slot.Collectible.MaxStackSize - slot.StackSize);
            if (n <= 0) continue;
            slot.StackSize += n;
            stack.StackSize -= n;
            moved += n;
        }
        while (stack.StackSize > 0 && items.Count < pools.Sum(p => p.Slots))
        {
            var part = stack.Clone();
            part.StackSize = Math.Min(stack.StackSize, Math.Max(1, stack.Collectible.MaxStackSize));
            items.Add(part);
            // A bag with a limit takes only its kind (0.217.0): no room for this kind anywhere, it stays out.
            if (!AllFit(items, pools))
            {
                items.RemoveAt(items.Count - 1);
                break;
            }
            stack.StackSize -= part.StackSize;
            moved += part.StackSize;
        }
        if (moved > 0) SavePack(colony, citizen, items);
        return moved;
    }

    /// <summary>
    /// Takes up to max items of one kind (the first match decides the kind) out of the settler's inventory,
    /// or a matching tool off its tool bar when the inventory has none.
    /// </summary>
    public ItemStack? TakeFromPack(Colony colony, CitizenRecord citizen, ItemMatch match, int max)
    {
        if (!PackItems(citizen).Any(match) && max > 0 && TakeFromToolBar(colony, citizen, match) is { } tool) return tool;
        var items = PackItems(citizen);
        ItemStack? taken = null;
        foreach (var slot in items)
        {
            if (!match(slot)) continue;
            if (taken != null && !taken.Equals(sapi.World, slot, GlobalConstants.IgnoredStackAttributes)) continue;
            int n = Math.Min(max - (taken?.StackSize ?? 0), slot.StackSize);
            if (n <= 0) break;
            if (taken == null)
            {
                taken = slot.Clone();
                taken.StackSize = n;
            }
            else
            {
                taken.StackSize += n;
            }
            slot.StackSize -= n;
        }
        if (taken != null) SavePack(colony, citizen, items);
        return taken;
    }

    /// <summary>Empties the settler's inventory into the containers, as far as they have room. Returns true if it is empty now.</summary>
    public bool UnloadPack(Colony colony, CitizenRecord citizen, IEnumerable<BlockEntityContainer> containers, ItemMatch? which = null)
    {
        var items = PackItems(citizen);
        var targets = containers.ToList();
        foreach (var stack in items)
        {
            if (which != null && !which(stack)) continue;
            // Food that can spoil goes in the coolest of them first, such as a cellar chest (ColonyManager.Freshness.cs).
            foreach (var container in CoolestFirst(targets, stack))
            {
                if (stack.StackSize <= 0) break;
                PutItems(container, stack);
            }
        }
        SavePack(colony, citizen, items);
        return PackEmpty(citizen);
    }

    /// <summary>Everything the settler has, for dropping where it died. Clears the inventory, bags, tool bar and packed food.</summary>
    public List<ItemStack> EmptyPackAndBags(Colony colony, CitizenRecord citizen)
    {
        var all = PackItems(citizen).Concat(PackBags(citizen)).Concat(ToolBarItems(citizen).OfType<ItemStack>()).Concat(LunchItems(citizen)).ToList();
        if (FirstAidOf(citizen) is { } aid) all.Add(aid);
        citizen.FirstAid = null;
        citizen.Pack.Clear();
        citizen.Bags.Clear();
        citizen.ToolBar.Clear();
        citizen.Lunch.Clear();
        MarkDirty(colony);
        return all;
    }

    /// <summary>Gives the settler a bag. False if it is not a bag or all bag slots are taken.</summary>
    public bool AddBag(Colony colony, CitizenRecord citizen, ItemStack bag)
    {
        if (BagSlots(bag) <= 0 || citizen.Bags.Count >= MaxBags) return false;
        var one = bag.Clone();
        one.StackSize = 1;
        citizen.Bags.Add(one.ToBytes());
        MarkDirty(colony);
        return true;
    }

    /// <summary>Takes back the last bag. Items that no longer fit come out with it.</summary>
    public (ItemStack Bag, List<ItemStack> Overflow)? RemoveBag(Colony colony, CitizenRecord citizen)
    {
        var bags = PackBags(citizen);
        if (bags.Count == 0) return null;
        return RemoveBagAt(colony, citizen, bags.Count - 1);
    }

    /// <summary>Takes back one bag. Items that no longer fit come out with it.</summary>
    public (ItemStack Bag, List<ItemStack> Overflow)? RemoveBagAt(Colony colony, CitizenRecord citizen, int index)
    {
        var bags = PackBags(citizen);
        if (index < 0 || index >= bags.Count) return null;
        var bag = bags[index];
        bags.RemoveAt(index);
        citizen.Bags = bags.Select(b => b.ToBytes()).ToList();
        return (bag, TrimPack(colony, citizen));
    }

    /// <summary>Takes out of the inventory what no longer fits its slots (a bag taken off, an old save), and returns it.</summary>
    public List<ItemStack> TrimPack(Colony colony, CitizenRecord citizen)
    {
        var pools = PackPools(citizen);
        var placed = PackLayout(PackItems(citizen), pools, out var overflow);
        if (overflow.Count > 0) SavePack(colony, citizen, placed.SelectMany(p => p));
        return overflow;
    }
}
