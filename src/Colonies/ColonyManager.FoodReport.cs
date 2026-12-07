using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace CreateAColony.Colonies;

/// <summary>
/// Test 7 bug 6 (PlaguePhreak 6 Dec): the report did not say where the food was. PlaguePhreak had to look by hand to find bread in the
/// Town Hall and in each settler's packed food slots. Now the report has a Food section (Town Hall storage, every
/// settler's packed food, days of food in storage and packed), the low-food warning counts the packed food too, and
/// every meal writes an [eat] line in the log.
/// </summary>
public partial class ColonyManager
{
    /// <summary>Writes "[eat] who ate what (satiety) from where" into the server log.</summary>
    void LogEat(CitizenRecord citizen, string what, float satiety, string from)
    {
        Mod.Logger.Notification("[createacolony] [eat] {0} ate {1} ({2:0} satiety) from {3}, belly now {4:0}", citizen.Name, what, satiety, from, citizen.Saturation);
        Tally(citizen, "meals");
    }

    /// <summary>Days of food everyone carries in their packed food slots (any settler's food counts for the whole colony).</summary>
    public double PackedFoodDays(Colony colony)
    {
        var people = colony.Citizens.Where(c => c.Alive && !c.Visitor).ToList();
        var eater = people.Select(c => sapi.World.GetEntityById(c.EntityId) as EntityAgent).FirstOrDefault(e => e != null);
        if (people.Count == 0 || eater == null) return 0;
        double perDay = people.Count * Math.Max(1f, Config.HungerPerDay);
        double have = 0;
        foreach (var c in people)
        foreach (var stack in LunchItems(c))
        {
            if (LunchProps(stack, eater) is { } props) have += props.Sum(p => p.Satiety) * (stack.Block is Vintagestory.GameContent.BlockMeal ? 1 : stack.StackSize);
        }
        return have / perDay;
    }

    /// <summary>The Food section of /colony report.</summary>
    public List<string> FoodReportLines(Colony colony)
    {
        var lines = new List<string>();
        double stored = FoodDays(colony), packed = PackedFoodDays(colony);
        lines.Add($"Food for everyone: {stored + packed:0.0} days ({stored:0.0} in storage, {packed:0.0} packed by settlers). Low below {Config.MayorFoodDaysLow:0.#} days.");
        var townHall = GetBuilding(colony, colony.TownHallPos);
        if (townHall != null)
        {
            foreach (var chest in HutStorage(colony, townHall))
            {
                int used = chest.Inventory.Count(s => !s.Empty);
                lines.Add($"Town Hall storage at {chest.Pos.ToLocalPosition(sapi)}, {used} of {chest.Inventory.Count} slots: "
                    + (used == 0 ? "empty" : StackList(chest.Inventory.Where(s => !s.Empty).Select(s => s.Itemstack))));
            }
        }
        foreach (var c in colony.Citizens.Where(c => c.Alive && !c.Visitor))
        {
            var lunch = LunchItems(c);
            lines.Add($"{c.Name}: belly {c.Saturation:0} of {Config.SaturationMax:0}, packed food " + (lunch.Count == 0 ? "none" : StackList(lunch)));
        }
        return lines;
    }
}
