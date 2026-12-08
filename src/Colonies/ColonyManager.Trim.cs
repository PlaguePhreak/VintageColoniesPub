using System;
using System.Collections.Generic;

namespace CreateAColony.Colonies;

/// <summary>
/// B1.0.2 (review fix 16): a few saved lists only ever grew. Once a game day each is cut back to its newest entries, so
/// over a long game lookups stay quick and saves stay small. Kept as they are: ore sites (miners dig at them), ruins
/// (their map markers show what was looted) and dead settlers (families and graves need them).
/// </summary>
public partial class ColonyManager
{
    /// <summary>Parts of caves an Explorer remembers seeing. Forgetting the oldest only means it may look there again.</summary>
    const int MaxCaveSeen = 20000;
    /// <summary>Caves an Explorer has been all through; the oldest may be explored again.</summary>
    const int MaxCavesDone = 300;
    /// <summary>Field trips the Archive will not offer again.</summary>
    const int MaxFieldTripsDone = 500;

    readonly Dictionary<string, int> lastTrimDay = new();

    void TrimOldLists(Colony colony, double now)
    {
        int today = (int)now;
        if (lastTrimDay.TryGetValue(colony.ColonyId, out int last) && last == today) return;
        lastTrimDay[colony.ColonyId] = today;
        bool trimmed = false;
        foreach (var hut in colony.Buildings)
        {
            trimmed |= KeepNewest(hut.CaveSeen, MaxCaveSeen);
            trimmed |= KeepNewest(hut.CavesDone, MaxCavesDone);
        }
        trimmed |= KeepNewest(colony.FieldTripsDone, MaxFieldTripsDone);
        if (trimmed) MarkDirty(colony);
    }

    /// <summary>Drops the oldest entries (the front of the list) past max. True if any went.</summary>
    static bool KeepNewest<T>(List<T> list, int max)
    {
        if (list.Count <= max) return false;
        list.RemoveRange(0, list.Count - max);
        return true;
    }
}
