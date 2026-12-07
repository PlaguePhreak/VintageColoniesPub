using System.Collections.Generic;
using System.Linq;
using CreateAColony.Colonies;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;
using ItemMatch = System.Func<Vintagestory.API.Common.ItemStack, bool>;

namespace CreateAColony.Settlers;

/// <summary>
/// 0.217.8 (PlaguePhreak, 6 Dec 06:49-06:58): the Cook's Apprentice (ColonyManager.Apprentice.cs). A child (outside
/// lessons) or a grown settler helping the Cook at one Cook's Hut with the menial jobs: it fetches what the Cook's
/// Hut asked for from other huts and the warehouse, brings blood from the Butcher's barrel in a bucket for the blood
/// dishes, and lights the kitchen fire under food waiting on it. The cooking itself stays the Cook's. Every job done
/// teaches it some cooking. It keeps everything it carries until it is delivered.
/// </summary>
public class AiTaskSettlerApprentice : AiTaskSettlerWorker
{
    public AiTaskSettlerApprentice(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig) { }

    enum Work { None, Deliver, PutAway, Fuel, DrawBlood }
    Work work;
    long requestId;

    protected override string Job => Jobs.CookApprentice;
    protected override string HutType => BuildingTypes.Cook;
    protected override EnumTool Tool => EnumTool.Knife;
    protected override bool NeedsTool => false;
    protected override bool WorkNeedsTool => false;
    protected override ItemMatch Stock => _ => false;
    protected override float WorkSeconds => 2f;
    /// <summary>It carries things only to deliver them: nothing goes into the hut storage but by its own steps.</summary>
    protected override bool AlsoKeeps(ItemStack stack) => true;

    protected override bool IsMine(Colony colony, CitizenRecord citizen) => manager!.ApprenticeWorksNow(colony, citizen);

    protected override Building? WorkHut(Colony colony, CitizenRecord citizen) => manager!.ApprenticeHut(colony, citizen);

    protected override bool PlanWork(Colony colony, CitizenRecord citizen, Building hut, List<BlockEntityContainer> storage)
    {
        var m = manager!;
        work = Work.None;
        requestId = 0;
        var pack = m.PackItems(citizen);

        // 1. What it fetched for a request goes to the hut.
        var mine = colony.Requests.Find(r => r.LeasedByCitizenId == citizen.CitizenId && r.Remaining > 0);
        if (mine != null && m.PackCount(citizen, ColonyManager.Matcher(mine.ItemCode)) > 0)
        {
            requestId = mine.RequestId;
            work = Work.Deliver;
            workRange = 2.5f;
            SetStatus("apprentice-delivering");
            return GoWork(storage[0].Pos);
        }
        if (mine != null) m.ReleaseRequest(colony, mine);

        // 2. The kitchen fire: food is on it and the fire is out.
        var fuel = m.CookFuel(hut);
        if (m.CookFirepit(colony, hut) is { } pit && !IsUnreachable(pit.Pos) && FireWanted(pit))
        {
            if (m.PackCount(citizen, fuel) > 0)
            {
                work = Work.Fuel;
                workRange = 2.5f;
                SetStatus("apprentice-fire");
                return GoWork(pit.Pos);
            }
            var wood = storage.FirstOrDefault(c => !IsUnreachable(c.Pos) && c.Inventory.Any(s => !s.Empty && fuel(s.Itemstack)));
            if (wood != null && !m.PackFull(citizen))
            {
                SetStatus("apprentice-fetching");
                return FetchSupplies(wood.Pos, fuel, System.Math.Max(1, m.FuelPer(hut, m.Config.CookFirewood)));
            }
        }

        // 3. Blood for a blood dish, in a bucket from the Butcher's barrel.
        if (pack.Any(s => m.BloodIn(s) > 0))
        {
            work = Work.PutAway;
            workRange = 2.5f;
            SetStatus("apprentice-delivering");
            return GoWork(storage[0].Pos);
        }
        if (BloodWanted(colony, hut, citizen) is { } litres)
        {
            var barrel = m.BloodBarrels(colony, litres, hut.HutPos).FirstOrDefault(b => !IsUnreachable(b.Pos));
            if (barrel != null)
            {
                if (pack.Any(m.IsBloodVessel))
                {
                    work = Work.DrawBlood;
                    workRange = 2.5f;
                    SetStatus("apprentice-blood");
                    return GoWork(barrel.Pos);
                }
                var vessel = storage.FirstOrDefault(c => !IsUnreachable(c.Pos) && c.Inventory.Any(s => !s.Empty && m.IsBloodVessel(s.Itemstack) && m.BloodIn(s.Itemstack) == 0));
                if (vessel != null && !m.PackFull(citizen))
                {
                    SetStatus("apprentice-fetching");
                    return FetchSupplies(vessel.Pos, s => m.IsBloodVessel(s) && m.BloodIn(s) == 0, 1);
                }
            }
        }

        // 4. What the Cook's Hut asked for, from another hut or the warehouse.
        if (!m.PackFull(citizen) && m.OverdueOwnRequest(colony, citizen) is { } found && !IsUnreachable(found.Source.Pos))
        {
            m.LeaseAlong(colony, found.Request, citizen);
            var match = ColonyManager.Matcher(found.Request.ItemCode);
            SetStatus("apprentice-fetching");
            return FetchSupplies(found.Source.Pos, s => match(s) && found.Take(s), found.Request.Remaining);
        }

        // 5. Anything else it carries goes to the hut.
        if (pack.Count > 0)
        {
            work = Work.PutAway;
            workRange = 2.5f;
            SetStatus("apprentice-delivering");
            return GoWork(storage[0].Pos);
        }
        SetStatus("apprentice-idle");
        return false;
    }

    /// <summary>True when the kitchen fire pit has the Cook's food on it, nothing done in it, and no fire.</summary>
    bool FireWanted(BlockEntityFirepit pit)
    {
        var m = manager!;
        if (pit.inputSlot.Empty || !pit.outputSlot.Empty || pit.IsBurning || !pit.fuelSlot.Empty) return false;
        var input = pit.inputSlot.Itemstack;
        return input.Block is BlockCookingContainer ? m.PotWillCook(pit) : m.IsGrillable(input);
    }

    /// <summary>The litres of blood the Cook's next blood dish still needs brought, or null when none.</summary>
    float? BloodWanted(Colony colony, Building hut, CitizenRecord me)
    {
        var m = manager!;
        if (m.WorkerAt(colony, hut, Jobs.Cook) is not { } cook || m.NextBloodDish(colony, hut, cook) is not { } dish) return null;
        if (m.BloodCarried(cook) >= dish.Litres - 0.001f) return null;
        bool inHut = m.KitchenStores(colony, hut).Any(c => c.Inventory.Any(s => !s.Empty && m.BloodIn(s.Itemstack) >= dish.Litres - 0.001f));
        if (inHut) return null;
        return dish.Litres;
    }

    protected override string WorkAnimation(ItemSlot? hand) => "interactstatic";

    protected override void DoWork(Colony colony, CitizenRecord citizen, Building hut)
    {
        var m = manager!;
        switch (work)
        {
            case Work.Deliver:
            {
                var request = colony.Requests.Find(r => r.RequestId == requestId);
                if (request == null) { PutAway(colony, citizen, hut, _ => true); break; }
                var match = ColonyManager.Matcher(request.ItemCode);
                int moved = PutAway(colony, citizen, hut, match);
                m.RecordDelivery(colony, request, moved);
                break;
            }
            case Work.PutAway:
                PutAway(colony, citizen, hut, _ => true);
                break;
            case Work.Fuel:
                if (entity.World.BlockAccessor.GetBlockEntity(target) is BlockEntityFirepit pit) m.FuelFirepit(colony, citizen, pit);
                break;
            case Work.DrawBlood:
                if (entity.World.BlockAccessor.GetBlockEntity(target) is not BlockEntityBarrel barrel
                    || BloodWanted(colony, hut, citizen) is not { } litres || m.DrawBlood(colony, citizen, barrel, litres) <= 0)
                {
                    MarkUnreachable(target);
                    return;
                }
                break;
            default:
                return;
        }
        m.ApprenticeLearns(colony, citizen, hut);
    }

    /// <summary>Puts what it carries (that matches) into the Cook's Hut storage. Returns how many went in.</summary>
    int PutAway(Colony colony, CitizenRecord citizen, Building hut, ItemMatch match)
    {
        var m = manager!;
        var items = m.PackItems(citizen);
        var storage = m.HutStorage(colony, hut).ToList();
        int moved = 0;
        foreach (var stack in items.Where(s => match(s)).ToList())
        {
            int before = stack.StackSize;
            foreach (var chest in storage)
            {
                if (stack.StackSize <= 0) break;
                m.PutItems(chest, stack);
            }
            moved += before - stack.StackSize;
        }
        items.RemoveAll(s => s.StackSize <= 0);
        m.SavePack(colony, citizen, items);
        return moved;
    }

    protected override string DescribeWork() => Lang.Get("createacolony:activity-apprentice-" + work.ToString().ToLowerInvariant());
}
