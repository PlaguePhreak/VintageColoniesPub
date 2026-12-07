using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using ItemMatch = System.Func<Vintagestory.API.Common.ItemStack, bool>;

namespace CreateAColony.Colonies;

/// <summary>
/// Where the colony's food is kept (0.216.0, PlaguePhreak 23:49): with no staffed Cook's Hut, cooked food (the Hunter's
/// grilled meat, the Gatherer's roasted roots) is carried to the Town Hall's storage, for everyone. Once a Cook's Hut
/// has a worker, all food goes to the Cook's Hut and stays there. Food in a family's own pantry, and anything cooked at
/// a home, stays at the home. When the store is full, food stays in the hut that made it.
/// </summary>
public partial class ColonyManager
{
    /// <summary>The food store this hut's worker carries food to, and which food; null when it keeps its food.</summary>
    public (List<BlockEntityContainer> Store, ItemMatch Food)? FoodStorePlan(Colony colony, Building hut)
    {
        if (!Config.FoodToStore) return null;
        // What the hut itself asked for or keeps in stock (trap bait, a recipe's food) stays with it.
        var wants = RequestsOf(colony, hut).Select(r => Matcher(r.ItemCode)).Concat(hut.MinStock.Where(m => m.Count > 0).Select(m => Matcher(m.Code))).ToList();
        var plan = StorePlanFor(colony, hut);
        if (plan == null || wants.Count == 0) return plan;
        var food = plan.Value.Food;
        return (plan.Value.Store, s => food(s) && !wants.Any(w => w(s)));
    }

    (List<BlockEntityContainer> Store, ItemMatch Food)? StorePlanFor(Colony colony, Building hut)
    {
        if (hut.Type is BuildingTypes.Cook or BuildingTypes.TownHall or BuildingTypes.Warehouse || IsHome(hut.Type)) return null;
        // 0.218.0 (bug 81): only a Cook's Hut whose Cook has a fire pit or oven to cook on takes the food.
        var cook = CookingKitchen(colony);
        if (cook != null)
        {
            var kitchen = HutStorage(colony, cook).ToList();
            return kitchen.Count == 0 ? null : (kitchen, IsStoredFood);
        }
        var townHall = GetBuilding(colony, colony.TownHallPos);
        if (townHall == null || townHall == hut) return null;
        var hall = HutStorage(colony, townHall).ToList();
        return hall.Count == 0 ? null : (hall, IsStoreCookedFood);
    }

    /// <summary>Food for the Cook's Hut: anything with nutrition, and raw meat, fish and roots it cooks.</summary>
    bool IsStoredFood(ItemStack s) => s.Collectible.NutritionProps != null || IsGrillable(s);

    /// <summary>Food cooked on a fire (roasted roots, grilled meat, bread), or a cooked meal.</summary>
    public bool IsStoreCookedFood(ItemStack s) => IsCookedFood(s) || s.Collectible.NutritionProps != null
        && (KitchenKinds().Any(k => k.IsMine(s)) || s.Collectible.Code.Path.Contains("charred"));


    /// <summary>A container of the store with room for this item, or null when the store is full.</summary>
    public BlockEntityContainer? StoreWithRoom(IEnumerable<BlockEntityContainer> store, ItemStack sample) =>
        store.FirstOrDefault(c => c.Inventory.Any(sl => sl.Empty
            || sl.Itemstack.Equals(sapi.World, sample, Vintagestory.API.Config.GlobalConstants.IgnoredStackAttributes) && sl.Itemstack.StackSize < sl.Itemstack.Collectible.MaxStackSize));
}
