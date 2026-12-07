using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.218.3 (PlaguePhreak, design BNfi699YkQRWEt526FxM3j): the Town Hall's Starting help switch puts raw materials for the
/// first huts (by default 128 cattail tops, 128 dry grass, 64 sticks, 16 flint; config StartingHelpItems) in the Town
/// Hall's own storage. On for new colonies; turning it on in an older colony gives the items then. Given once per
/// colony, fixed amounts (no scaling by settlers). Works like ColonyManager.StartingFood.cs.
/// </summary>
public partial class ColonyManager
{
    /// <summary>Puts the starting help in the Town Hall once, if its switch is on. Returns how many items went in.</summary>
    public int GiveStartingHelp(Colony colony)
    {
        if (!colony.StartingHelp || colony.StartingHelpGiven) return 0;
        var items = Config.StartingHelpItems;
        if (items == null || items.Length == 0) return 0;
        var townHall = colony.Buildings.Find(b => b.Type == BuildingTypes.TownHall);
        if (townHall == null) return 0;

        var given = new List<string>();
        int total = 0;
        foreach (var entry in items)
        {
            if (!TryParseHelpEntry(entry, out var code, out int amount)) continue;
            CollectibleObject? what = sapi.World.GetItem(new AssetLocation(code));
            if (what == null || what.IsMissing) what = sapi.World.GetBlock(new AssetLocation(code));
            if (what == null || what.IsMissing)
            {
                Mod.Logger.Warning("Starting help: no item or block {0} in the game, skipped", code);
                continue;
            }
            int left = amount;
            int stackSize = Math.Max(1, what.MaxStackSize);
            foreach (var store in HutStorage(colony, townHall))
            {
                while (left > 0)
                {
                    int moved = PutItems(store, new ItemStack(what, Math.Min(left, stackSize)));
                    if (moved <= 0) break;
                    left -= moved;
                }
                if (left <= 0) break;
            }
            // No room in the Town Hall: the rest goes to the Warehouse, else on the ground by the Town Hall.
            if (left > 0) left -= PutInWarehouse(colony, new ItemStack(what, left));
            while (left > 0)
            {
                int drop = Math.Min(left, stackSize);
                sapi.World.SpawnItemEntity(new ItemStack(what, drop), townHall.HutPos.ToVec3d().Add(0.5, 1.2, 0.5));
                left -= drop;
            }
            given.Add(amount + " " + new ItemStack(what).GetName());
            total += amount;
        }

        colony.StartingHelpGiven = true;
        string list = string.Join(", ", given);
        LogEvent(colony, "event-starting-help", list);
        Mod.Logger.Notification("Starting help for {0}: {1}", colony.Name, list);
        MarkDirty(colony);
        return total;
    }

    /// <summary>Reads one StartingHelpItems entry, "code*amount" (no amount = 1).</summary>
    static bool TryParseHelpEntry(string? entry, out string code, out int amount)
    {
        code = "";
        amount = 0;
        if (string.IsNullOrWhiteSpace(entry)) return false;
        var parts = entry.Split('*', 2);
        code = parts[0].Trim();
        amount = 1;
        if (parts.Length == 2 && !int.TryParse(parts[1].Trim(), out amount)) return false;
        if (!code.Contains(':')) code = "game:" + code;
        return code.Length > 0 && amount > 0;
    }
}
