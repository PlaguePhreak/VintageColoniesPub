using System.Linq;
using Vintagestory.API.Common;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.216.0 (design "Hunter cooks meat when there is no Cook", PlaguePhreak 5 Dec): while the colony has no staffed Cook's Hut,
/// the Hunter grills the raw meat it brings home on a fire pit by its hut (laying one when there is none), at the start
/// and the end of its day and whenever HunterCookAtMeat pieces wait. Any fuel, cheapest first, only what the batch
/// needs. The cooked meat stays in the Hunter's Hut, where hungry settlers find it. Fat is never put on the fire.
/// </summary>
public partial class ColonyManager
{
    /// <summary>Raw meat or fish a fire pit grills by itself: never fat, never anything else.</summary>
    public bool IsRawMeat(ItemStack stack)
    {
        string path = stack.Collectible.Code?.Path ?? "";
        if (IsFat(stack) || !(path.Contains("meat") || path.Contains("poultry") || path.Contains("fish"))) return false;
        return IsGrillable(stack);
    }

    /// <summary>True while the colony has no Cook's Hut with a worker, so the Hunter cooks its own meat.</summary>
    /// 0.218.0 (bug 81): a Cook with no fire pit or oven yet does not count; the Hunter goes on cooking until it has one.
    public bool HunterCooks(Colony colony) => Config.HunterCooksMeat && !CookCooks(colony);
}
