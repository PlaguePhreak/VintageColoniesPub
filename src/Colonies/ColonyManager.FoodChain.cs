using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using ItemMatch = System.Func<Vintagestory.API.Common.ItemStack, bool>;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.218.0 (review of 6 Dec, test 6.2 bug 81, approved by PlaguePhreak 08:28). The food chain from kill to cooked meal:
/// - a Cook only counts as cooking once it has a fire pit (or oven) at its hut; until then the Hunter and home cooks
///   go on cooking and cooked food goes to the Town Hall, and the Cook lays a fire pit by its hut itself;
/// - while a Cook cooks, couriers bring raw meat and fish to the Cook's Hut and never take it to the Warehouse.
/// </summary>
public partial class ColonyManager
{
    readonly Dictionary<string, (long Ms, Building? Hut)> cookingKitchen = new();

    /// <summary>
    /// The Cook's Hut that really cooks: staffed by a Cook, with a fire pit or oven it can use. Null when none.
    /// Cached for a few seconds (fire pits are looked up in the world).
    /// </summary>
    public Building? CookingKitchen(Colony colony)
    {
        long now = sapi.World.ElapsedMilliseconds;
        if (cookingKitchen.TryGetValue(colony.ColonyId, out var hit) && now - hit.Ms < 5_000) return hit.Hut is { Removing: false } ? hit.Hut : null;
        Building? found = null;
        foreach (var b in colony.Buildings.Where(b => b.Type == BuildingTypes.Cook && !b.Removing && WorkersAt(colony, b).Count > 0))
        {
            if (!Config.CookNeedsFirepit || CookFirepit(colony, b) != null || CookOven(colony, b) != null)
            {
                found = b;
                break;
            }
        }
        cookingKitchen[colony.ColonyId] = (now, found);
        return found;
    }

    /// <summary>True while a staffed Cook's Hut has a fire to cook on.</summary>
    public bool CookCooks(Colony colony) => CookingKitchen(colony) != null;

    /// <summary>Forgets the cached answer (a fire pit was just laid).</summary>
    public void ForgetCookingKitchen(Colony colony) => cookingKitchen.Remove(colony.ColonyId);

    /// <summary>True within this many game hours before the settler's bedtime.</summary>
    public bool NearBedtime(Colony colony, CitizenRecord citizen, float hours)
    {
        if (hours <= 0) return false;
        float hour = sapi.World.Calendar.HourOfDay;
        if (IsSleepTime(colony, citizen, hour)) return true;
        float start = (BedHour + TraitAdd(citizen, "sleepStart") + 24) % 24;
        return InHours(hour, (start - hours + 24) % 24, start);
    }

    /// <summary>Raw meat or fish for the Cook's Hut (never fat).</summary>
    bool IsRawForCook(ItemStack s) => IsRawMeat(s);

    /// <summary>
    /// A courier's next move for bug 81: raw meat or fish lying in the Warehouse or a hut that is not the Cook's, while
    /// a Cook cooks, goes to the Cook's Hut. Null when there is none, or the Cook's Hut has no room.
    /// </summary>
    public (BlockEntityContainer From, BlockEntityContainer To, ItemMatch Match, int Amount)? FindRawMeatForCook(Colony colony)
    {
        if (!Config.RawMeatToCook || CookingKitchen(colony) is not { } kitchen) return null;
        var into = HutStorage(colony, kitchen).ToList();
        if (into.Count == 0) return null;
        ItemMatch match = IsRawForCook;
        var sources = WarehouseContainers(colony).Cast<BlockEntityContainer>()
            // 0.218.2 (double-check): never from another kitchen (a second Cook's Hut, a Bakery) that cooks it itself.
            .Concat(colony.Buildings.Where(b => b != kitchen && !b.Removing && b.Type is not (BuildingTypes.Hunter or BuildingTypes.Cook or BuildingTypes.Bakery) && !IsHome(b.Type)
                && HasOwnStorage(b.Type) && !b.IsStation).SelectMany(b => HutStorage(colony, b)))
            .Distinct().ToList();
        foreach (var from in sources)
        {
            var stack = from.Inventory.FirstOrDefault(s => !s.Empty && match(s.Itemstack))?.Itemstack;
            if (stack == null) continue;
            if (StoreWithRoom(into, stack) is not { } to) return null;
            int amount = CountItems(new[] { from }, match);
            return (from, to, match, amount);
        }
        return null;
    }
}
