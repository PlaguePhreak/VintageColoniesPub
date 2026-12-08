using System.Collections.Generic;
using CreateAColony.Colonies;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace CreateAColony.Settlers;

/// <summary>
/// Before and during a temporal storm, settlers go to their bed (or the Town Hall if they have none)
/// and stay there until the storm is over. B1.0.5 (R1): with no bed indoors, the Town Hall or its work hut, the
/// nearest finished building; with no finished building at all, everyone gathers at the Town Hall.
/// B1.0.5 (R2, PlaguePhreak 7 Dec): a shelter it can't reach is tried again every 30 seconds; after 3 failures it goes
/// to the next one, and when none works it joins the nearest group of settlers.
/// </summary>
public class AiTaskSettlerShelter : SettlerTaskBase
{
    const long RetryMs = 30_000;
    const int TriesPerSpot = 3;

    /// <summary>Never given up, however often the walk fails (0.200.0).</summary>
    protected override bool CanGiveUp => false;

    bool doorsShut;
    readonly List<BlockPos> spots = new();
    int spotIndex;
    int fails;
    /// <summary>Waiting to try the same shelter again, until then (ms); 0 when walking.</summary>
    long retryAtMs;
    bool toGroup;
    bool settled;

    public AiTaskSettlerShelter(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig) { }

    public override bool ShouldExecute()
    {
        var citizen = Citizen;
        var colony = Colony;
        return manager != null && citizen != null && colony != null && Hides(colony, citizen) && !CalledToArms;
    }

    /// <summary>A temporal storm, or a raid on its way or under way (0.181.0, guards stay out for both).</summary>
    bool Hides(Colony colony, CitizenRecord citizen) =>
        manager!.IsStormNear() && !manager.StaysOutInStorms(colony, citizen) || manager.HidesFromRaid(colony, citizen);

    public override void StartExecute()
    {
        base.StartExecute();
        var colony = Colony!;
        var citizen = Citizen!;
        manager!.EnsureBed(colony, citizen);
        manager.NoteNoShelter(colony);
        // Test 9.1 bug 29: inside a closed building: the bed only when it is indoors, else the Town Hall.
        spots.Clear();
        spots.AddRange(manager.ShelterSpots(colony, citizen, entity.Pos.XYZ));
        spotIndex = 0;
        fails = 0;
        toGroup = false;
        settled = false;
        doorsShut = false;
        WalkToSpot(colony, citizen);
    }

    /// <summary>Walks to the shelter it is on, or, with none left, to the nearest group of settlers.</summary>
    void WalkToSpot(Colony colony, CitizenRecord citizen)
    {
        retryAtMs = 0;
        if (spotIndex < spots.Count)
        {
            WalkTo(spots[spotIndex].ToVec3d().Add(0.5, 0, 0.5), 1.5f);
            return;
        }
        if (manager!.GroupToJoin(colony, citizen, entity) is { } group)
        {
            toGroup = true;
            manager.Diary(citizen, "could reach no shelter from the storm: joins the others");
            WalkTo(group, 2.5f);
            return;
        }
        Settle(colony);
    }

    /// <summary>Waits it out where it is; huddles on the floor.</summary>
    void Settle(Colony colony)
    {
        settled = true;
        StopWalking();
        PlayAnimation("shelter");
        // Test 9.1 bug 29: shut the doors of the building it hides in.
        if (!doorsShut)
        {
            doorsShut = true;
            manager!.ShutDoorsAround(colony, entity.Pos.AsBlockPos);
        }
    }

    public override bool ContinueExecute(float dt)
    {
        if (Colony is not { } colony || Citizen is not { } citizen || !Hides(colony, citizen) || CalledToArms) return false;
        if (settled) return true;

        long now = entity.World.ElapsedMilliseconds;
        if (retryAtMs > 0)
        {
            if (now >= retryAtMs) WalkToSpot(colony, citizen);
            return true;
        }
        if (Arrived)
        {
            Settle(colony);
            return true;
        }
        if (PathFailed)
        {
            // The last resort failed too: stay put.
            if (toGroup)
            {
                Settle(colony);
                return true;
            }
            if (++fails >= TriesPerSpot)
            {
                manager!.Diary(citizen, $"could not reach shelter at {spots[spotIndex].ToLocalPosition(entity.Api)} after {fails} tries: tries the next one");
                spotIndex++;
                fails = 0;
                WalkToSpot(colony, citizen);
                return true;
            }
            // Try the same one again in a while (a door may open, a builder may finish a wall).
            StopWalking();
            retryAtMs = now + RetryMs;
            return true;
        }

        KeepWalking();
        return true;
    }

    public override void FinishExecute(bool cancelled)
    {
        StopAnimation("shelter");
        base.FinishExecute(cancelled);
    }

    public override string Describe(Colony colony, CitizenRecord citizen) =>
        Vintagestory.API.Config.Lang.Get(manager?.HidesFromRaid(colony, citizen) == true ? "createacolony:activity-hiding-raid" : "createacolony:activity-sheltering");
}
