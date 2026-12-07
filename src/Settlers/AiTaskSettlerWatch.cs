using System.Collections.Generic;
using CreateAColony.Colonies;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace CreateAColony.Settlers;

/// <summary>
/// D3 (PlaguePhreak 6 Dec 16:39): with no guard, one settler a night keeps watch with a spear and, once the Craftsman has made
/// one, a rough shield. It walks between the Town Hall and the homes, and goes for anything that comes close (as a
/// helper would: AiTaskSettlerDefend fights it, to the kill, breaking off below 30% health). It sleeps in after.
/// </summary>
public class AiTaskSettlerWatch : SettlerTaskBase
{
    protected override bool CanGiveUp => false;

    int next;
    long nextLookMs;
    float pauseLeft;

    public AiTaskSettlerWatch(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig) { }

    public override bool ShouldExecute() =>
        manager != null && Colony is { } colony && Citizen is { } citizen && manager.IsNightWatcher(colony, citizen)
        && !manager.IsStormNear();

    public override void StartExecute()
    {
        base.StartExecute();
        nextLookMs = 0;
        pauseLeft = 0;
        if (Colony is { } colony && Citizen is { } citizen && manager!.WatchRoundStarts(colony, citizen))
            manager.Mod.Logger.Notification("[createacolony] [watch] {0}: {1} starts the round ({2} spots)", colony.Name, citizen.Name, manager.WatchRound(colony).Count);
        WalkOn();
    }

    void WalkOn()
    {
        if (Colony is not { } colony) return;
        List<BlockPos> round = manager!.WatchRound(colony);
        if (round.Count == 0) return;
        next = (next + 1) % round.Count;
        WalkTo(round[next].ToVec3d().Add(0.5, 0, 0.5), 3f);
    }

    public override bool ContinueExecute(float dt)
    {
        var m = manager!;
        if (Colony is not { } colony || Citizen is not { } citizen || !m.IsNightWatcher(colony, citizen) || m.IsStormNear()) return false;
        if (entity.World.ElapsedMilliseconds >= nextLookMs)
        {
            nextLookMs = entity.World.ElapsedMilliseconds + 1000;
            m.SetShieldUp(citizen, entity, true);
            // Something close: the fight task takes over.
            if (m.WatcherEngages(colony, citizen, entity)) return false;
        }
        // Test 10 bug 2: a short stop at each spot, then on round the loop.
        if (Arrived || PathFailed)
        {
            if (pauseLeft <= 0 && Arrived) pauseLeft = 5f;
            else if ((pauseLeft -= dt) <= 0 || PathFailed)
            {
                pauseLeft = 0;
                WalkOn();
            }
            return true;
        }
        KeepWalking();
        return true;
    }

    public override void FinishExecute(bool cancelled)
    {
        if (Citizen is { } c) manager?.SetShieldUp(c, entity, false);
        base.FinishExecute(cancelled);
    }

    public override string Describe(Colony colony, CitizenRecord citizen) =>
        Vintagestory.API.Config.Lang.Get("createacolony:activity-night-watch");
}
