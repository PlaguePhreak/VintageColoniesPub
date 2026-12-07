using System.Collections.Generic;
using System.Linq;
using CreateAColony.Colonies;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using ItemMatch = System.Func<Vintagestory.API.Common.ItemStack, bool>;

namespace CreateAColony.Settlers;

/// <summary>
/// A butcher works from a Butcher's Hut (ColonyManager.Butchery.cs), only with the Butchering mod (0.225.0). It hangs,
/// skins and cuts up the mod's dead animals that hunters bring on the mod's hooks and table in the hut, or at the hut
/// block with its knife while the hut has none. When none are waiting it
/// fetches carcasses left at a Hunter's Hut or in the warehouse, and picks up dead animals lying on the colony's
/// land or culled by herders, within its work area. The meat, hides, fat and bones go in the hut storage, where
/// couriers pick them up.
/// </summary>
public class AiTaskSettlerButcher : AiTaskSettlerWorker
{
    enum Work { None, Cut, PickUp, Hang, TakeDown, Table, SkinHung, FromGround }
    int hookRoom = int.MaxValue;

    Work work;
    long animalId;
    BlockPos? station;

    public AiTaskSettlerButcher(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig) { }

    protected override string Job => Jobs.Butcher;
    protected override string HutType => BuildingTypes.Butcher;
    protected override EnumTool Tool => EnumTool.Knife;
    protected override ItemMatch Stock => _ => false;
    protected override bool AlsoKeeps(ItemStack stack) => ColonyManager.IsCarcass(stack);
    protected override bool WorkNeedsTool => work is Work.Cut or Work.Hang or Work.Table or Work.SkinHung;

    /// <summary>Bug 72 (0.217.6): to a hook or table on a wall it walks to the floor beside it, not to the block itself.</summary>
    bool GoStation(Colony colony, Building hut, BlockPos at)
    {
        station = at;
        var stand = manager!.StationStand(colony, hut, at);
        workRange = stand != null ? 1.2f : 2.2f;
        return GoWork(stand ?? at);
    }

    ItemStack? CarriedCarcass(CitizenRecord citizen) => manager!.PackItems(citizen).FirstOrDefault(ColonyManager.IsCarcass);

    static bool ModIn(ItemStack s, string state) => ColonyManager.IsModCarcass(s) && ColonyManager.ModCarcassState(s) == state;

    protected override float WorkSeconds => work switch
    {
        Work.PickUp or Work.TakeDown => manager!.Config.CarcassPickUpSeconds,
        Work.SkinHung => 4.6f,
        Work.FromGround => manager!.Config.CarcassPickUpSeconds,
        Work.Hang => ColonyManager.ModCarcassSeconds(Citizen is { } h ? manager!.PackItems(h).FirstOrDefault(s => ModIn(s, "dead")) : null),
        Work.Table => ColonyManager.ModCarcassSeconds(Citizen is { } t ? manager!.PackItems(t).FirstOrDefault(s => ModIn(s, "bledout")) : null),
        // 0.225.0: at the hut block it skins and cuts in one go, so both steps' time.
        _ => Citizen is { } me ? 2 * ColonyManager.ModCarcassSeconds(CarriedCarcass(me)) : 10f
    };

    protected override bool PlanWork(Colony colony, CitizenRecord citizen, Building hut, List<BlockEntityContainer> storage)
    {
        var m = manager!;
        work = Work.None;
        int load = System.Math.Max(1, m.Config.CarcassLoad);
        int carried = m.PackCount(citizen, ColonyManager.IsCarcass);
        bool knife = HoldsOrCarriesKnife(citizen);
        var pack = m.PackItems(citizen);

        // 0.217.0 (Butchering mod, PlaguePhreak 01:48): hang, skin, let bleed, take down, cut up on the table.
        bool hooks = m.ButcherUsesHooks(colony, hut);
        ItemMatch fetchable = ColonyManager.IsCarcass;
        if (hooks)
        {
            m.UpgradeButcherTable(colony, hut);
            m.AskForBloodBucket(colony, hut);
            var table = m.ButcherTable(colony, hut)!;
            var freeHook = m.FreeHook(colony, hut);
            // Rotten: no good to anyone; it goes in the storage (compost).
            if (pack.Any(s => ModIn(s, "rotten")))
            {
                while (m.TakeFromPack(colony, citizen, s => ModIn(s, "rotten"), 1) is { } rotten) m.StoreCuts(colony, hut, new[] { rotten });
            }
            if (knife && pack.Any(s => ModIn(s, "bledout")))
            {
                work = Work.Table;
                SetStatus("butcher-table");
                return GoStation(colony, hut, table);
            }
            if (!m.PackFull(citizen) && m.HookReady(colony, hut) is { } ready)
            {
                work = Work.TakeDown;
                SetStatus("butcher-takedown");
                return GoStation(colony, hut, ready);
            }
            // Bug 72 (0.217.6): an animal a Hunter hung up whole is skinned where it hangs.
            if (knife && m.HookWithDead(colony, hut) is { } hung)
            {
                work = Work.SkinHung;
                SetStatus("butcher-hanging");
                return GoStation(colony, hut, hung);
            }
            if (knife && freeHook != null && pack.Any(s => ModIn(s, "dead")))
            {
                work = Work.Hang;
                SetStatus("butcher-hanging");
                return GoStation(colony, hut, freeHook);
            }
            // Bug 72: an animal laid on the ground by the hut (no hook was free, and it fits no chest).
            if (freeHook != null && m.CarcassOnGround(colony, hut, IsUnreachable) is { } lying)
            {
                work = Work.FromGround;
                station = lying;
                workRange = 2f;
                SetStatus("butcher-picking-up");
                return GoWork(lying);
            }
            // Fetch only what can be worked now: dead ones while a hook is free, bled-out ones for the table.
            // 0.218.2 (double-check): a dead one only while a hook is still free for it after the ones carried; else a
            // butcher with no knife fetched one, put it down for want of a hook and fetched it again, round and round.
            fetchable = s => ModIn(s, "dead") && freeHook != null && hookRoom > 0 || ModIn(s, "bledout") || ModIn(s, "rotten");
            // With hooks and a table every animal is worked there, never cut whole at the hut block.
            carried = 0;
            // 0.218.0 (bug 79, PlaguePhreak 08:05): no more dead animals picked up than there are free hooks. Ones carried
            // with no hook for them go into the hut's storage (small ones fit a chest), or on the floor inside the hut.
            hookRoom = m.FreeHookCount(colony, hut) - pack.Where(s => ModIn(s, "dead")).Sum(s => s.StackSize);
            if (hookRoom < 0 && entity.Pos.DistanceTo(hut.HutPos.ToVec3d().Add(0.5, 0, 0.5)) <= 8 && m.PutDownWaitingCarcasses(colony, citizen, hut, -hookRoom) > 0)
                hookRoom = 0;
        }
        else hookRoom = int.MaxValue;

        // A dead animal in hand and no hook and table: cut it up whole at the hut (or by a lone hook or table there).
        if (carried > 0 && knife)
        {
            var station = m.ButcheringStation(colony, hut);
            work = Work.Cut;
            workRange = 2.2f;
            SetStatus("butcher-cutting");
            return GoWork(station ?? hut.HutPos);
        }
        if (m.PackFull(citizen)) return false;

        // Carcasses waiting in the hut storage.
        if (storage.FirstOrDefault(c => c.Inventory.Any(s => !s.Empty && fetchable(s.Itemstack))) is { } chest)
        {
            SetStatus("butcher-fetching");
            return FetchSupplies(chest.Pos, fetchable, 1);
        }

        // Dead animals lying around the colony, or culled by its herders.
        if (carried < load && hookRoom > 0 && m.CarcassForButcher(colony, hut, entity, IsUnreachable) is { } animal)
        {
            work = Work.PickUp;
            animalId = animal.EntityId;
            m.ClaimCarcass(animal, entity);
            workRange = 2f;
            SetStatus("butcher-picking-up");
            return GoWork(animal.Pos.AsBlockPos);
        }

        // Carcasses left at a Hunter's Hut or in the warehouse.
        if (hooks && m.PackCount(citizen, s => ModIn(s, "dead")) > 0)
        {
            SetStatus("butcher-hooks-full");
            return false;
        }
        if (m.CarcassChest(colony, hut, entity.Pos.XYZ) is { } away && !IsUnreachable(away.Pos)
            && (!hooks || away.Inventory.Any(sl => !sl.Empty && fetchable(sl.Itemstack))))
        {
            SetStatus("butcher-fetching");
            // 0.218.0 (bug 79): with hooks, only what can be worked now, and no more dead ones than free hooks.
            return hooks ? FetchSupplies(away.Pos, fetchable, System.Math.Max(1, System.Math.Min(load, hookRoom))) : FetchSupplies(away.Pos, ColonyManager.IsCarcass, load);
        }

        SetStatus("butcher-nothing");
        return false;
    }

    bool HoldsOrCarriesKnife(CitizenRecord citizen) => ColonyManager.IsKnife(Hand?.Itemstack) || manager!.PackCount(citizen, s => ColonyManager.IsKnife(s)) > 0;

    protected override Vec3d WalkGoal() => work == Work.PickUp && entity.World.GetEntityById(animalId) is { } e ? e.Pos.XYZ : base.WalkGoal();

    protected override bool CloseEnough() => work == Work.PickUp && entity.World.GetEntityById(animalId) is { } e
        ? entity.Pos.DistanceTo(e.Pos.XYZ) <= workRange + 0.5
        : base.CloseEnough();

    protected override string WorkAnimation(ItemSlot? hand) => work is Work.Cut or Work.Hang or Work.Table ? "knifecut" : "interactstatic";

    protected override void DoWork(Colony colony, CitizenRecord citizen, Building hut)
    {
        var m = manager!;
        if (work == Work.PickUp)
        {
            if (entity.World.GetEntityById(animalId) is not { } animal) return;
            if (m.PickUpCarcass(colony, entity, animal) is { } whole)
            {
                // Bug 72: a big animal without a Butchering Bag to carry it in is laid down by the hut instead.
                if (m.AddToPack(colony, citizen, whole, false) == 0 && !(ColonyManager.IsModCarcass(whole) && m.LayCarcassDown(colony, hut, whole)))
                    entity.World.SpawnItemEntity(whole, entity.Pos.XYZ.Add(0, 0.5, 0));
            }
            return;
        }
        if (work == Work.FromGround)
        {
            if (station == null || m.TakeCarcassFromGround(station) is not { } lying) return;
            // Straight onto a free hook (a big animal fits no chest, and only a Butchering Bag), else into the pack,
            // else back on the ground.
            if (m.FreeHook(colony, hut) is { } hook && m.HangWhole(hook, lying)) return;
            if (m.AddToPack(colony, citizen, lying, false) == 0 && !m.LayCarcassDown(colony, hut, lying))
                entity.World.SpawnItemEntity(lying, entity.Pos.XYZ.Add(0, 0.5, 0));
            return;
        }
        if (work == Work.TakeDown)
        {
            if (station != null && m.TakeOffHook(station) is { } down && m.AddToPack(colony, citizen, down, false) == 0) m.StoreCuts(colony, hut, new[] { down });
            // 0.217.7 (PlaguePhreak 06:46-06:47): the blood under the hook goes into a barrel (or the bucket into storage).
            if (station != null) m.BringBloodIn(colony, hut, station);
            return;
        }
        if (Hand is not { } hand || !ColonyManager.IsKnife(hand.Itemstack)) return;
        if (work == Work.SkinHung)
        {
            if (station == null || !m.SkinOnHook(colony, hut, entity, station)) return;
            WearKnife(hand);
            m.AddStat(hut, "skinned");
            return;
        }
        if (work == Work.Hang)
        {
            if (station == null || m.TakeFromPack(colony, citizen, s => ModIn(s, "dead"), 1) is not { } dead) return;
            if (!m.HangAndSkin(colony, hut, entity, station, dead))
            {
                if (m.AddToPack(colony, citizen, dead, false) == 0) m.StoreCuts(colony, hut, new[] { dead });
                return;
            }
            WearKnife(hand);
            m.AddStat(hut, "skinned:" + dead.Collectible.Code.Path.Split('-')[0]);
            return;
        }
        if (work == Work.Table)
        {
            if (station == null || m.TakeFromPack(colony, citizen, s => ModIn(s, "bledout"), 1) is not { } bled) return;
            m.StoreCuts(colony, hut, m.CutOnTable(station, entity, bled));
            WearKnife(hand);
            entity.World.PlaySoundAt(new AssetLocation("sounds/thud"), entity, null, true, 16);
            m.AddStat(hut, "butchered:" + bled.Collectible.Code.Path.Split('-')[0]);
            return;
        }
        if (work != Work.Cut) return;
        if (m.TakeFromPack(colony, citizen, ColonyManager.IsCarcass, 1) is not { } carcass) return;
        // The mod's animal, but the hut has no hook and table: both steps at once at the hut (0.225.0, PlaguePhreak 06:48).
        m.StoreCuts(colony, hut, m.CutModWhole(hut, entity, carcass));
        WearKnife(hand);
        entity.World.PlaySoundAt(new AssetLocation("sounds/player/scrape"), entity, null, true, 16);
        m.AddStat(hut, "butchered:" + carcass.Collectible.Code.Path.Split('-')[0]);
    }

    void WearKnife(ItemSlot hand)
    {
        for (int i = 0; i < System.Math.Max(1, manager!.Config.ButcherKnifeWear); i++) manager.WearTool(entity, hand);
        SyncHand();
    }

    protected override string DescribeWork() => Lang.Get(work switch
    {
        Work.PickUp => "createacolony:activity-butcher-pick-up",
        Work.Hang or Work.SkinHung => "createacolony:activity-butcher-hang",
        Work.FromGround => "createacolony:activity-butcher-pick-up",
        Work.TakeDown => "createacolony:activity-butcher-takedown",
        Work.Table => "createacolony:activity-butcher-table",
        Work.Cut => "createacolony:activity-butcher-cut",
        _ => "createacolony:activity-butcher-idle"
    });
}
