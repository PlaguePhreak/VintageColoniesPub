using System.Collections.Generic;
using CreateAColony.Colonies;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Settlers;

/// <summary>
/// D2 (PlaguePhreak 6 Dec 09:54): a settler out working that comes within 8 blocks of a cracked vessel walks over, breaks it,
/// and takes the loot to the Warehouse (the Town Hall's storage before there is one), then goes back to work. Not while
/// fleeing, fighting, called to arms, or for children and visitors. ColonyManager.VesselLoot.cs has the rules.
/// </summary>
public class AiTaskSettlerLoot : SettlerTaskBase
{
    const long CheckMs = 5_000;
    const long UnreachableForgetMs = 600_000;

    BlockPos? vessel;
    BlockPos? store;
    List<ItemStack>? loot;
    long nextCheckMs;
    bool walking;
    readonly Dictionary<BlockPos, long> unreachable = new();

    public AiTaskSettlerLoot(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig) { }

    public override bool ShouldExecute()
    {
        if (manager == null || !manager.Config.SettlersBreakVessels || entity.World.ElapsedMilliseconds < nextCheckMs) return false;
        nextCheckMs = entity.World.ElapsedMilliseconds + CheckMs + entity.World.Rand.Next(2000);
        if (Colony is not { } colony || Citizen is not { } citizen || citizen.IsDowned || citizen.IsChild || citizen.Visitor
            || string.IsNullOrEmpty(citizen.JobCode) || CalledToArms || manager.FleeingFrom(entity) != null || manager.PackFull(citizen)) return false;
        if (manager.NearVessel(colony, entity, IsUnreachable) is not { } found) return false;
        vessel = found;
        manager.VesselsTaken.Add(found);
        return true;
    }

    bool IsUnreachable(BlockPos pos)
    {
        if (!unreachable.TryGetValue(pos, out long until)) return false;
        if (entity.World.ElapsedMilliseconds < until) return true;
        unreachable.Remove(pos);
        return false;
    }

    void Head(BlockPos to, float near)
    {
        walking = entity.Pos.XYZ.DistanceTo(to.ToVec3d().Add(0.5, 0.5, 0.5)) > near + 0.5f;
        if (walking) WalkTo(to.ToVec3d().Add(0.5, 0, 0.5), near);
    }

    public override void StartExecute()
    {
        base.StartExecute();
        store = null;
        loot = null;
        if (vessel != null) Head(vessel, 1.8f);
    }

    public override bool ContinueExecute(float dt)
    {
        if (Colony is not { } colony || Citizen is not { } citizen || manager == null) return false;
        if (manager.FleeingFrom(entity) != null || CalledToArms) return false;
        if (walking)
        {
            if (PathFailed)
            {
                var at = store ?? vessel;
                if (at != null) unreachable[at.Copy()] = entity.World.ElapsedMilliseconds + UnreachableForgetMs;
                return false;
            }
            if (!Arrived)
            {
                KeepWalking();
                return true;
            }
            StopWalking();
            walking = false;
        }
        if (loot == null && vessel != null)
        {
            loot = manager.BreakVessel(colony, citizen, vessel);
            manager.VesselsTaken.Remove(vessel);
            vessel = null;
            if (loot == null || loot.Count == 0) return false;
            if (manager.LootStore(colony, entity.Pos.XYZ, loot) is not { } box) return false; // no store yet: it stays in the pack
            store = box.Pos.Copy();
            Head(store, 1.5f);
            return true;
        }
        if (loot != null && store != null)
        {
            if (entity.World.BlockAccessor.GetBlockEntity(store) is BlockEntityContainer box) manager.StoreLoot(colony, citizen, box, loot);
            return false;
        }
        return false;
    }

    public override void FinishExecute(bool cancelled)
    {
        if (vessel != null) manager?.VesselsTaken.Remove(vessel);
        vessel = null;
        base.FinishExecute(cancelled);
    }

    protected override bool CountsForWillpower => false;

    public override string Describe(Colony colony, CitizenRecord citizen) =>
        Lang.Get(loot != null ? "createacolony:activity-loot-store" : "createacolony:activity-loot-vessel");
}
