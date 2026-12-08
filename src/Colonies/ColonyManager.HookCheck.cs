using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// B1.0.2 (review fix 4): the mod reaches into private parts of the game by name in several places. When a game update
/// renames one, that feature turns itself off quietly. At world load this writes one line to the log that names every
/// such part that was not found, so a report like "the cook ignores my oven" has a clue in the log.
/// (Parts of other mods are looked up only when that mod is installed, and say so on their own when they fail.)
/// </summary>
public partial class ColonyManager
{
    void ReportGameHooks()
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var hooks = new List<(string What, bool Found)>
        {
            ("doors: open a wing (BEBehaviorDoor.ToggleDoorWing)", DoorPathing.toggleWing != null),
            ("doors: open state (BEBehaviorDoor.opened)", DoorPathing.openedField != null),
            ("doors: hit boxes (BEBehaviorDoor.UpdateHitBoxes)", DoorPathing.updateHitBoxes != null),
            ("potter: pit kiln stage (BlockEntityPitKiln.currentBuildStage)", KilnStageField != null),
            ("gatherer: berry cutting wait (BEBehaviorFruitingBush.yearsBetweenCuttings)", YearsBetweenCuttingsField != null),
            ("smelter: bloomery contents (BlockEntityBloomery.bloomeryInv)", BloomeryInvField != null),
            ("creatures that hunt settlers (AiTaskBaseTargetable / AiTaskBaseTargetableR)", OldBeginsWith != null || OldFirstLetters != null || NewConfig != null),
            ("smelter: mould units (BlockEntityToolMold.requiredUnits)", MoldUnitsField != null),
            ("cooks: animal drops (EntityBehaviorHarvestable.jsonDrops)", HarvestDropsField != null),
            ("cooks: drop amount (EntityBehaviorHarvestable.dropQuantityMultiplier)", HarvestMultiplierProp != null),
            ("smiths: piece on the anvil (BlockEntityAnvil.workItemStack)", AnvilWorkItemField != null),
            ("farmers: fruit tree harvest (BlockEntityFruitTreePart.harvested)", FruitHarvestedField != null),
            ("cooks: clay oven fuel (BlockEntityOven.TryAddFuel)", typeof(BlockEntityOven).GetMethod("TryAddFuel", any, null, new[] { typeof(Vintagestory.API.Common.ItemSlot) }, null) != null),
            ("far work: hand land back (RemoveChunkColumnFromForceLoadedList)", sapi.World.GetType().GetMethod("RemoveChunkColumnFromForceLoadedList", any, null, new[] { typeof(long) }, null) != null),
            ("traders: world structures (GenStructures.scfg)", HarmonyLib.AccessTools.Field(typeof(Vintagestory.ServerMods.GenStructures), "scfg") != null),
        };
        var missing = hooks.Where(h => !h.Found).Select(h => h.What).ToList();
        if (missing.Count == 0) Mod.Logger.Notification("[createacolony] Game hooks: all {0} found", hooks.Count);
        else Mod.Logger.Warning("[createacolony] Game hooks NOT found ({0} of {1}), those features are off: {2}", missing.Count, hooks.Count, string.Join("; ", missing));
    }
}
