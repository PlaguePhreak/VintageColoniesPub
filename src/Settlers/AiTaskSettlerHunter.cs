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
/// A hunter works from a Hunter's Hut (ColonyManager.Hunting.cs). It chases animals around the hut and strikes
/// them with its spear or other weapon until they fall, then skins them with its knife and takes the meat, hide
/// and the rest to the hut. An animal it cannot catch in time it lets go for a while. Without a knife it leaves
/// its kills for settlers without a job to skin. Animals eating the colony's crops come first, wherever they are
/// and whatever the Allowed to collect tab says (ColonyManager.CropPests.cs): the farmer calls the hunter for them.
/// While the colony has a butcher, it skins nothing: it picks up its kills whole and takes them to the Butcher's
/// Hut (ColonyManager.Butchery.cs), a few at a time.
/// </summary>
public class AiTaskSettlerHunter : AiTaskSettlerWorker
{
    const long LetGoMs = 300_000;

    long preyId;
    bool skinning;
    /// <summary>Picking up a kill whole for the butcher, instead of skinning it.</summary>
    bool pickingUp;
    /// <summary>Taking carcasses to this Butcher's Hut.</summary>
    int deliverTo;
    long chaseStartMs;
    /// <summary>Far trip (0.205.0): until then the hunter looks further out; travelling = walking to a far spot.</summary>
    long farUntilMs;
    bool travelling;
    readonly Dictionary<long, long> letGo = new();
    /// <summary>Bow or sling (0.209.5): shooting = the next work is a shot from a distance; collecting = picking a spent arrow up.</summary>
    bool shooting, collecting;
    /// <summary>Breaking a carcass block for its bones (0.209.10).</summary>
    bool breaking;
    long nextBoneLookMs;
    long ammoId;
    // 0.218.0 (report 08:32): misses in a row at the same animal; each 3 bring the hunter closer.
    long missPreyId;
    int missesInRow;
    float missHealth = -1;
    readonly HashSet<long> unreachableAmmo = new();

    /// <summary>Trapping (0.208.0, ColonyManager.Trapping.cs): what the hunter is doing about its traps right now.</summary>
    enum TrapMode { None, Visit, Place, Walk }
    TrapMode trapMode;
    /// <summary>A round of the traps is on: the traps still to look at, and whether supplies were fetched for it.</summary>
    bool trapRound;
    readonly List<BlockPos> trapsToVisit = new();
    bool fetchedTraps, fetchedBait;
    int trapWalks;
    double nextTrapRoundHours;

    public AiTaskSettlerHunter(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig) { }

    protected override string Job => Jobs.Hunter;
    protected override string HutType => BuildingTypes.Hunter;
    protected override EnumTool Tool => EnumTool.Spear;
    protected override ItemMatch Stock => _ => false;
    // A bow or sling is a hunter's weapon too (0.209.5, PlaguePhreak).
    protected override bool IsToolStack(ItemStack? stack) => stack != null && (ColonyManager.IsWeapon(stack) || ColonyManager.IsRangedWeapon(stack));
    bool Shooting => shooting && trapMode == TrapMode.None && deliverTo == 0 && !travelling && !skinning && !collecting && !breaking;
    ItemStack? Bow(CitizenRecord citizen) => manager!.BestRanged(citizen, Hand?.Itemstack);
    // Carcasses stay in its pack while there is a butcher to take them to; otherwise they go in the hut storage.
    protected override bool AlsoKeeps(ItemStack stack) => ColonyManager.IsKnife(stack)
        || cookingMeat && (manager!.IsRawMeat(stack) || ColonyManager.IsCookingFuel(stack))
        || ColonyManager.IsCarcass(stack) && Colony is { } c && manager!.ButcherDropOff(c, entity.Pos.XYZ) != null
        || trapRound && (ColonyManager.IsTrapItem(stack) || manager!.IsTrapBait(stack))
        // The arrows (or stones) for the bow or sling it carries.
        || ColonyManager.IsAmmo(stack) && Citizen is { } me && Bow(me) is { } bow && ColonyManager.IsAmmoFor(bow, stack);
    protected override bool WantsInHand(ItemStack? stack) => fishWork == FishWork.Throw ? ColonyManager.IsThrowingSpear(stack)
        : skinning && !pickingUp ? ColonyManager.IsKnife(stack)
        : stack != null && (Shooting ? ColonyManager.IsRangedWeapon(stack) : IsBestMelee(stack) || !hasMelee && ColonyManager.IsRangedWeapon(stack));
    bool hasMelee;

    /// <summary>A knife is the last choice to fight with: it is for skinning (0.209.8, the hunter fought with its knife while carrying a spear).</summary>
    static float MeleeScore(ItemStack stack) => !ColonyManager.IsWeapon(stack) ? -1f : ColonyManager.WeaponScore(stack) * (ColonyManager.IsKnife(stack) ? 0.01f : 1f);

    IEnumerable<ItemStack> Carried(CitizenRecord citizen)
    {
        if (Hand?.Itemstack is { } held) yield return held;
        foreach (var s in manager!.PackItems(citizen)) if (s != null) yield return s;
        foreach (var s in manager.ToolBarItems(citizen).OfType<ItemStack>()) yield return s;
    }

    /// <summary>True for the strongest spear, blade or club the hunter has on it.</summary>
    bool IsBestMelee(ItemStack stack)
    {
        float mine = MeleeScore(stack);
        if (mine < 0) return false;
        return Citizen is not { } me || mine >= Carried(me).Max(MeleeScore) - 0.0001f;
    }

    bool HasProperMelee(CitizenRecord citizen) => Carried(citizen).Any(s => ColonyManager.IsWeapon(s) && !ColonyManager.IsKnife(s));
    static bool ProperMelee(ItemStack? s) => s != null && ColonyManager.IsWeapon(s) && !ColonyManager.IsKnife(s);
    long nextWeaponAskMs, nextWornCheckMs, nextKnifeLookMs;
    /// <summary>A weapon with at least a fifth of its durability left (bug 30), or one that does not wear.</summary>
    static bool Fresh(ItemStack? s)
    {
        if (s == null) return false;
        int max = s.Collectible.GetMaxDurability(s);
        return max <= 0 || s.Collectible.GetRemainingDurability(s) >= max * 0.2f;
    }
    protected override bool WorkNeedsTool => deliverTo == 0 && trapMode == TrapMode.None && meatFire == MeatFire.None && fishWork is FishWork.None or FishWork.Throw;
    // With traps to look after, a hunter works without a weapon (0.208.0): it only hunts once it has one.
    protected override bool NeedsTool => !(Colony is { } c && Citizen is { } me && !HasWeapon(me) && manager!.TrapAtHand(c));

    protected override float WorkSeconds => fishWork == FishWork.Throw ? 1.2f : fishWork != FishWork.None ? 0.5f : meatFire != MeatFire.None ? 2f : breaking ? 2f : collecting ? 0.5f : Shooting ? (Hand?.Itemstack is { } drawn && ColonyManager.IsRangedWeapon(drawn) ? manager!.DrawSecondsOf(drawn) : 1f)
        : trapMode == TrapMode.Walk ? 0.5f : trapMode != TrapMode.None ? 3f : travelling || deliverTo != 0 ? 0.5f : pickingUp ? manager!.Config.CarcassPickUpSeconds : skinning
        ? (Hand is { } hand && entity.World.GetEntityById(preyId) is { } carcass ? ColonyManager.SkinSeconds(carcass, hand, entity) : 1f)
        : manager!.Config.HunterSecondsPerHit / (Colony is { } c && Citizen is { } me ? manager.SwingFactor(c, me) : 1f);

    long nextLookMs;

    /// <summary>
    /// On the walk out on a far trip the hunter looks around once a second, and stops for the first animal it may
    /// hunt (0.209.6, PlaguePhreak: it walked 300 blocks past many animals).
    /// </summary>
    protected override bool CutWalkShort()
    {
        if (!travelling || trapMode != TrapMode.None) return false;
        long now = entity.World.ElapsedMilliseconds;
        if (now < nextLookMs) return false;
        nextLookMs = now + 1000;
        if (Colony is not { } colony || Citizen?.WorkplacePos is not { } at || manager!.GetBuilding(colony, at) is not { } hut) return false;
        // A dead animal first (0.209.8, PlaguePhreak: it walked past bodies that then rotted), then a live one.
        if (Citizen is { } walker && !manager.PackFull(walker) && manager.HunterCarcass(colony, hut, entity.Pos.XYZ, CannotReach, entity.EntityId) is { } body
            && (HasKnife(walker) || manager.Config.HunterBringsCarcasses && manager.ButcherWorks(colony) && manager.ForTheButcher(colony, body)))
        {
            manager.Diary(walker, "stopped the far trip for a dead " + body.GetName());
            travelling = false;
            return true;
        }
        if (manager.FindPrey(colony, hut, entity.Pos.XYZ, SkipPrey, manager.FarTripRadius(hut)) is not { } seen) return false;
        if (Citizen is { } me) manager.Diary(me, "stopped the far trip for " + seen.GetName());
        travelling = false;
        return true;
    }

    /// <summary>0.216.0 (bug 40): an animal let go, or standing where she may not go today, is not picked.</summary>
    /// <remarks>B1.0.5 (Test 10 bug 5): nor one that goes after players (a boar) without a bow ready or others near (HunterMayTake).</remarks>
    bool SkipPrey(long id) => LetGo(id) || Colony is { } c && Citizen is { } me && entity.World.GetEntityById(id) is { } e
        && (manager!.IsOffLimits(c, me, e.Pos.XYZ) || manager.NearUnguardedThreat(c, e.Pos.XYZ) || !manager.HunterMayTake(me, entity, e));

    /// <summary>B1.0.5 (Test 10 bug 5): a crop eater it may take on (a boar only with a bow ready or others near).</summary>
    bool SkipPest(long id) => LetGo(id) || Citizen is { } me && entity.World.GetEntityById(id) is { } e && !manager!.HunterMayTake(me, entity, e);

    bool LetGo(long id)
    {
        if (!letGo.TryGetValue(id, out long until)) return false;
        if (entity.World.ElapsedMilliseconds < until) return true;
        letGo.Remove(id);
        return false;
    }

    /// <summary>A dead animal is only passed over when there is no way to it. One let go while alive is taken once dead.</summary>
    bool CannotReach(long id) => manager!.IsLostCarcass(id) || entity.World.GetEntityById(id) is { } e && IsUnreachable(e.Pos.AsBlockPos);

    /// <summary>0.216.0 (test 6.1 bug 38): a dead animal with no way to it (fallen into a cave) is left until it rots, not only for the day.</summary>
    /// <summary>
    /// Bug 61 (0.217.4, PlaguePhreak 03:15): the first failed walk to a dead animal leaves it for good. Wilda tried a fox
    /// that fell into a cave 6 times, was moved by willpower, and gave up working for 2 game hours.
    /// </summary>
    protected override void OnWalkFailed()
    {
        if ((skinning || pickingUp) && preyId != 0 && entity.World.GetEntityById(preyId) is { Alive: false } body)
            manager!.LoseCarcass(body);
    }

    protected override void OnWorkUnreachable()
    {
        if ((skinning || pickingUp) && preyId != 0 && entity.World.GetEntityById(preyId) is { Alive: false } body)
            manager!.LoseCarcass(body);
    }

    bool HasKnife(CitizenRecord citizen) => ColonyManager.IsKnife(Hand?.Itemstack) || manager!.PackCount(citizen, s => ColonyManager.IsKnife(s)) > 0;

    /// <summary>
    /// The trap round, before anything else and with or without a weapon: fetch traps and bait from the hut, look at
    /// every trap that is out, then put down new ones far out until the hut has as many as it keeps.
    /// </summary>
    protected override bool PlanFirst(Colony colony, CitizenRecord citizen, Building hut)
    {
        var m = manager!;
        trapMode = TrapMode.None;
        shooting = collecting = breaking = false;
        int wanted = m.TrapsWanted(hut);
        if (wanted <= 0 && hut.Traps.Count == 0) return false;
        double hours = entity.World.Calendar.TotalHours;
        var storage = m.HutStorage(colony, hut).Cast<BlockEntityContainer>().ToList();
        if (!trapRound)
        {
            if (hours < nextTrapRoundHours) return false;
            trapRound = true;
            fetchedTraps = fetchedBait = false;
            trapWalks = 0;
            trapsToVisit.Clear();
            trapsToVisit.AddRange(m.HunterTraps(colony, hut).OrderBy(p => p.DistanceSqTo(entity.Pos.X, entity.Pos.Y, entity.Pos.Z)).Select(p => p.Copy()));
            m.EnsureTrapRequest(colony, hut, citizen, storage);
        }
        int missing = System.Math.Max(0, wanted - hut.Traps.Count);
        int carriedTraps = m.PackCount(citizen, s => ColonyManager.IsTrapItem(s));
        if (!fetchedTraps && carriedTraps < missing && storage.FirstOrDefault(c => c.Inventory.Any(s => !s.Empty && ColonyManager.IsTrapItem(s.Itemstack))) is { } trapChest)
        {
            fetchedTraps = true;
            SetStatus("hunter-traps");
            return FetchSupplies(trapChest.Pos, s => ColonyManager.IsTrapItem(s), missing - carriedTraps);
        }
        int baitNeed = hut.Traps.Count + System.Math.Min(missing, m.PackCount(citizen, s => ColonyManager.IsTrapItem(s))) - m.PackCount(citizen, s => m.IsTrapBait(s));
        if (!fetchedBait && baitNeed > 0)
        {
            fetchedBait = true;
            var baitChest = storage.Concat(m.WarehouseContainers(colony)).FirstOrDefault(c => c.Inventory.Any(s => !s.Empty && m.IsTrapBait(s.Itemstack)));
            if (baitChest != null)
            {
                SetStatus("hunter-traps");
                return FetchSupplies(baitChest.Pos, s => m.IsTrapBait(s), baitNeed);
            }
        }
        while (trapsToVisit.Count > 0 && IsUnreachable(trapsToVisit[0])) trapsToVisit.RemoveAt(0);
        if (trapsToVisit.Count > 0)
        {
            trapMode = TrapMode.Visit;
            workRange = 2.5f;
            SetStatus("hunter-traps");
            return GoWork(trapsToVisit[0]);
        }
        if (hut.Traps.Count < wanted && m.PackCount(citizen, s => ColonyManager.IsTrapItem(s)) > 0 && trapWalks < 10
            && m.TrapSpot(colony, hut, entity.Pos.XYZ) is { } spot && !IsUnreachable(spot.Pos))
        {
            trapMode = spot.Far ? TrapMode.Place : TrapMode.Walk;
            if (!spot.Far) trapWalks++;
            workRange = spot.Far ? 2.5f : 4f;
            SetStatus("hunter-trap-set");
            return GoWork(spot.Pos);
        }
        // Round done: back to hunting until the next one.
        trapRound = false;
        nextTrapRoundHours = hours + System.Math.Max(1, m.Config.HunterTrapRoundHours);
        return false;
    }

    bool HasWeapon(CitizenRecord citizen) => IsToolStack(Hand?.Itemstack) || manager!.PackCount(citizen, s => IsToolStack(s)) > 0;

    /// <summary>Off to the Butcher's Hut with the whole animals it carries (its own hut when the Butcher's can't be reached).</summary>
    bool DeliverKills(Colony colony, Building hut, List<BlockEntityContainer> storage)
    {
        var m = manager!;
        skinning = false;
        workRange = 2f;
        // A Butcher's Hut it cannot get to: into its own hut's storage, where the butcher fetches them.
        var drop = m.ButcherDropOff(colony, entity.Pos.XYZ);
        bool reachable = drop != null && !IsUnreachable(drop.Value.At);
        deliverTo = reachable ? drop!.Value.Hut.BuildingId : hut.BuildingId;
        SetStatus("hunter-to-butcher");
        return GoWork(reachable ? drop!.Value.At : storage[0].Pos);
    }

    protected override bool PlanWork(Colony colony, CitizenRecord citizen, Building hut, List<BlockEntityContainer> storage)
    {
        var m = manager!;
        long now = entity.World.ElapsedMilliseconds;
        trapMode = TrapMode.None;
        shooting = collecting = breaking = false;
        hasMelee = Hand?.Itemstack is { } inHand && ColonyManager.IsWeapon(inHand) || m.PackCount(citizen, s => ColonyManager.IsWeapon(s)) > 0;
        // A trapper with no weapon yet (0.208.0) does not chase animals bare-handed; the hut asks for a weapon meanwhile.
        if (!HasWeapon(citizen))
        {
            var weaponChest = storage.FirstOrDefault(c => c.Inventory.Any(s => !s.Empty && IsToolStack(s.Itemstack))) ?? m.SpareToolChest(colony, s => IsToolStack(s), hut);
            if (weaponChest != null) return FetchSupplies(weaponChest.Pos, s => IsToolStack(s), 1);
            RequestTool(colony, hut);
            SetStatus("hunter-traps");
            return false;
        }
        // Only a knife to fight with (the spear broke): take a spear or blade from the hut or the colony's spares, or
        // ask for one, and hunt on with what there is meanwhile (0.209.8).
        if (!HasProperMelee(citizen) && now >= nextWeaponAskMs)
        {
            nextWeaponAskMs = now + 60_000;
            var spearChest = storage.FirstOrDefault(c => c.Inventory.Any(s => !s.Empty && ProperMelee(s.Itemstack))) ?? m.SpareToolChest(colony, s => ProperMelee(s), hut);
            if (spearChest != null && !IsUnreachable(spearChest.Pos) && !m.PackFull(citizen))
            {
                m.Diary(citizen, "went for a spear or blade: had only a knife to fight with");
                return FetchSupplies(spearChest.Pos, s => ProperMelee(s), 1);
            }
            RequestTool(colony, hut);
        }
        // Bug 30 (0.215.6, PlaguePhreak): a weapon under a fifth of its durability is swapped for a fresh one from its own hut,
        // the Craftsman's Hut, any other hut, the Town Hall or the Warehouse; the hut asks the Craftsman when there is none.
        if (now >= nextWornCheckMs)
        {
            nextWornCheckMs = now + 60_000;
            bool wornMelee = HasProperMelee(citizen) && !Carried(citizen).Any(s => ProperMelee(s) && Fresh(s));
            bool wornBow = Carried(citizen).Any(ColonyManager.IsRangedWeapon) && !Carried(citizen).Any(s => ColonyManager.IsRangedWeapon(s) && Fresh(s));
            if (wornMelee || wornBow)
            {
                ItemMatch fresh = wornMelee ? s => ProperMelee(s) && Fresh(s) : s => ColonyManager.IsRangedWeapon(s) && Fresh(s);
                var freshChest = storage.FirstOrDefault(c => c.Inventory.Any(sl => !sl.Empty && fresh(sl.Itemstack))) ?? m.SpareToolChest(colony, fresh, hut);
                if (freshChest != null && !IsUnreachable(freshChest.Pos) && !m.PackFull(citizen))
                {
                    m.Diary(citizen, "went for a new " + (wornMelee ? "spear or blade" : "bow") + ": the one it has is nearly worn out");
                    return FetchSupplies(freshChest.Pos, fresh, 1);
                }
                if (wornMelee) RequestTool(colony, hut);
            }
        }
        pickingUp = false;
        deliverTo = 0;
        travelling = false;
        fishWork = FishWork.None;
        // Spear fishing (0.216.0): a thrown spear is waded for and picked up, then the fish it got.
        if (PlanAfterThrow(colony, citizen)) return true;
        int roam = now < farUntilMs ? m.FarTripRadius(hut) : 0;
        bool knife = HasKnife(citizen);
        bool forButcher = m.Config.HunterBringsCarcasses && m.ButcherWorks(colony);
        int carried = m.PackCount(citizen, ColonyManager.IsCarcass);
        // Carrying a full load of carcasses: off to the butcher. 0.218.0 (bug 82, PlaguePhreak 08:17): it no longer goes home
        // after one kill because no other body lies near; it hunts on until the bags are full, one starts to spoil,
        // the pack is full or the day is nearly over (or there is nothing left to hunt, below).
        if (carried > 0 && forButcher
            && (carried >= m.CarcassLoadFor(citizen) || m.CarcassSpoiling(citizen) || m.PackFull(citizen) || m.NearBedtime(colony, citizen, m.Config.HunterHomeBeforeBedHours)))
            return DeliverKills(colony, hut, storage);
        // A knife to skin with (bug 30, 0.215.6): from its own hut, else the Craftsman's Hut, any other hut, the Town
        // Hall or the Warehouse; with none anywhere the hut asks the Craftsman for one.
        if (!knife && !forButcher && now >= nextKnifeLookMs)
        {
            nextKnifeLookMs = now + 30_000;
            var knifeChest = storage.FirstOrDefault(c => c.Inventory.Any(s => !s.Empty && ColonyManager.IsKnife(s.Itemstack)))
                ?? m.SpareToolChest(colony, s => ColonyManager.IsKnife(s), hut);
            if (knifeChest != null && !IsUnreachable(knifeChest.Pos) && !m.PackFull(citizen))
            {
                if (!storage.Contains(knifeChest)) m.Diary(citizen, "went for a knife to skin with");
                return FetchSupplies(knifeChest.Pos, s => ColonyManager.IsKnife(s), 1);
            }
            if (knifeChest == null) m.EnsureToolRequest(colony, hut, hut, new ColonyManager.ToolNeed(EnumTool.Knife, 0));
        }
        // An animal eating the crops first: the farmer called for it.
        bool onPest = preyId != 0 && entity.World.GetEntityById(preyId) is { } current && m.IsCropPest(colony, current) && !SkipPest(preyId);
        if (!onPest && m.CropPestForHunter(colony, entity.Pos.XYZ, SkipPest) is { } pest)
        {
            preyId = pest.EntityId;
            chaseStartMs = now;
            onPest = true;
        }
        // Dead animals next, before they rot, and before any live one (0.209.8, PlaguePhreak): whole for the butcher, else
        // skinned. Only an animal eating the crops or one attacking the hunter comes first.
        bool attacked = m.FleeingFrom(entity) is { Alive: true };
        // 0.216.0 (test 6.1 bug 41): never off to skin while chasing or fighting a live animal; the kill first, then
        // every body nearby.
        bool inChase = preyId != 0 && !skinning && entity.World.GetEntityById(preyId) is { Alive: true } && !LetGo(preyId);
        if (!onPest && !attacked && !inChase && !m.PackFull(citizen) && m.HunterCarcass(colony, hut, entity.Pos.XYZ, CannotReach, entity.EntityId) is { } carcass
            && (knife || forButcher && m.ForTheButcher(colony, carcass)))
        {
            skinning = true;
            pickingUp = forButcher && m.ForTheButcher(colony, carcass);
            preyId = carcass.EntityId;
            m.ClaimCarcass(carcass, entity);
            workRange = 2f;
            SetStatus(pickingUp ? "hunter-picking-up" : "hunter-skinning");
            return GoWork(carcass.Pos.AsBlockPos);
        }
        skinning = false;
        // 0.216.0 (design, PlaguePhreak): with no Cook, the Hunter grills its raw meat by its hut; never mid-chase or far out.
        if (!onPest && !attacked && !inChase && roam == 0 && PlanCookMeat(colony, citizen, hut, storage)) return true;
        if (!onPest && m.PackFull(citizen)) return false;

        // Carcasses lying about (skinned earlier, or rotted): broken for their bones, after the dead animals and
        // before a new hunt. Looked for every few seconds, and not in the middle of a chase.
        bool midChase = preyId != 0 && entity.World.GetEntityById(preyId) is { Alive: true } && !LetGo(preyId);
        if (!onPest && !attacked && !midChase && now >= nextBoneLookMs)
        {
            nextBoneLookMs = now + 5000;
            if (m.BoneCarcassNear(colony, hut, entity.Pos.XYZ, IsUnreachable) is { } bones)
            {
                nextBoneLookMs = 0;
                breaking = true;
                preyId = 0;
                workRange = 2f;
                SetStatus("hunter-bones");
                return GoWork(bones);
            }
        }
        // An animal that hurt the hunter is hunted again at once, even one it had let go (0.209.6, PlaguePhreak: a wounded
        // caribou came back at the hunter, who was off on a far trip and ignored it).
        if (m.FleeingFrom(entity) is { Alive: true } attacker && attacker.EntityId != preyId)
        {
            letGo.Remove(attacker.EntityId);
            // Bug 29 (0.215.6): any animal that is not a predator is fought back, on the hunt list or not.
            if (m.IsPrey(colony, hut, attacker) && m.HunterMayTake(citizen, entity, attacker) || m.HunterStandsGround(citizen, entity, attacker))
            {
                preyId = attacker.EntityId;
                chaseStartMs = now;
                m.Diary(citizen, "turned on " + attacker.GetName() + ", which hurt it");
            }
        }
        var prey = entity.World.GetEntityById(preyId);
        // Bow or sling (0.209.5): top up on arrows from the hut or the warehouse, ask for more when low, and pick
        // spent arrows back up while no animal is being chased.
        var bow = Bow(citizen);
        if (bow != null)
        {
            int ammo = m.AmmoCount(citizen, bow);
            if (ammo < m.Config.GuardAmmoLow)
            {
                var ammoChest = storage.Concat(m.WarehouseContainers(colony)).FirstOrDefault(c => c.Inventory.Any(sl => !sl.Empty && ColonyManager.IsAmmoFor(bow, sl.Itemstack)));
                if (ammoChest != null && !m.PackFull(citizen) && !IsUnreachable(ammoChest.Pos))
                {
                    SetStatus("hunter-arrows");
                    return FetchSupplies(ammoChest.Pos, st => ColonyManager.IsAmmoFor(bow, st), m.Config.GuardAmmoCarried - ammo);
                }
                m.EnsureAmmoRequest(colony, hut, bow);
            }
            bool chasing = prey is { Alive: true } && !LetGo(preyId);
            if (!chasing && !m.PackFull(citizen) && m.LooseAmmoNear(colony, entity, System.Math.Max(40f, m.Config.ArrowPickupRadius), unreachableAmmo, true) is { } loose)
            {
                if (IsUnreachable(loose.Pos.AsBlockPos)) unreachableAmmo.Add(loose.EntityId);
                else
                {
                    collecting = true;
                    ammoId = loose.EntityId;
                    preyId = 0;
                    workRange = 1.5f;
                    SetStatus("hunter-arrows");
                    return GoWork(loose.Pos.AsBlockPos);
                }
            }
        }
        // 0.218.0 (bug 49): loose feathers are picked up while some hut asks for them.
        if (!(prey is { Alive: true } && !LetGo(preyId)) && !m.PackFull(citizen) && m.LooseFeatherNear(colony, entity, 32f, unreachableAmmo) is { } feather)
        {
            if (IsUnreachable(feather.Pos.AsBlockPos)) unreachableAmmo.Add(feather.EntityId);
            else
            {
                collecting = true;
                ammoId = feather.EntityId;
                preyId = 0;
                workRange = 1.5f;
                SetStatus("hunter-feathers");
                return GoWork(feather.Pos.AsBlockPos);
            }
        }
        // A bow with nothing to shoot and no spear or blade: wait for arrows instead of chasing bare-handed.
        var ranged = m.ReadyRanged(citizen, Hand?.Itemstack);
        if (ranged == null && !hasMelee)
        {
            RequestTool(colony, hut);
            SetStatus("hunter-no-arrows");
            return false;
        }
        // 0.210.0: a wolf or bear on the colony's land, with enough hunters and guards near, is fought together.
        bool group = false;
        if (m.GroupHuntTarget(colony, entity.Pos.XYZ) is { } danger)
        {
            if (preyId != danger.EntityId) m.Diary(citizen, "joins the others against " + danger.GetName());
            prey = danger;
            preyId = danger.EntityId;
            chaseStartMs = now;
            group = true;
        }
        // Bug 57 (0.217.0, test 6.2): a monster or predator near home with no guard able to come is treated like an
        // attacker: an armed, healthy hunter fights it; otherwise she warns the colony and keeps away from it.
        // Either way she goes on hunting other animals instead of standing idle.
        Entity? unguarded = null;
        if (!group && m.Config.HunterDefendsHome && m.PredatorLeftToGuards(hut, entity.Pos.XYZ) is { } near && m.NearHome(colony, near.Pos.XYZ)
            && !m.GuardCanCome(colony, near))
        {
            unguarded = near;
            bool healthy = entity.GetBehavior<EntityBehaviorHealth>() is not { } hp || hp.Health >= hp.MaxHealth * m.Config.HunterDefendAboveHealth;
            if ((hasMelee || ranged != null) && healthy && !LetGo(near.EntityId))
            {
                if (preyId != near.EntityId)
                {
                    m.Diary(citizen, $"no guard to come: fights the {near.GetName()} near home");
                    chaseStartMs = now;
                }
                prey = near;
                preyId = near.EntityId;
                group = true;
            }
            else m.WarnOfMonster(colony, citizen, near);
        }
        bool fightingBack = prey != null && m.FleeingFrom(entity) is { } hurtBy && hurtBy.EntityId == prey.EntityId && m.HunterStandsGround(citizen, entity, prey);
        if (!group && !fightingBack && (prey == null || !(m.IsPrey(colony, hut, prey) || m.IsCropPest(colony, prey)) || SkipPrey(preyId) && !onPest))
        {
            // Spear fishing (0.216.0, PlaguePhreak's picks): only with nothing on land to hunt, or while food is low.
            if (roam == 0 && m.FoodDays(colony) < m.Config.MayorFoodDaysLow && PlanFishing(colony, citizen, hut)) return true;
            prey = m.FindPrey(colony, hut, entity.Pos.XYZ, SkipPrey, roam);
            if (prey == null && roam == 0 && PlanFishing(colony, citizen, hut)) return true;
            // 0.216.0 (bug 40): an off-limits spot that leaves her nothing to hunt nearby is cleared.
            if (prey == null && roam == 0 && m.OffLimitsZone(citizen.CitizenId) != null && m.FindPrey(colony, hut, entity.Pos.XYZ, LetGo, roam) != null)
            {
                m.ClearOffLimits(citizen, "it left nothing else to hunt");
                prey = m.FindPrey(colony, hut, entity.Pos.XYZ, SkipPrey, roam);
            }
            if (prey == null && roam == 0 && m.Config.HunterFarTrips && (unguarded != null || m.PredatorLeftToGuards(hut, entity.Pos.XYZ) == null))
            {
                // Nothing left near the hut: go further out for a while.
                farUntilMs = now + (long)(m.Config.FarTripMinutes * 60_000);
                roam = m.FarTripRadius(hut);
                prey = m.FindPrey(colony, hut, entity.Pos.XYZ, SkipPrey, roam);
            }
            if (prey == null && roam > 0 && m.FarTripSpot(hut) is { } spot)
            {
                preyId = 0;
                travelling = true;
                workRange = 4f;
                SetStatus("hunter-far-trip");
                return GoWork(spot);
            }
            if (prey == null)
            {
                preyId = 0;
                // 0.218.0 (bug 82): nothing left to hunt: the kills it carries go to the butcher now.
                if (m.Config.HunterBringsCarcasses && m.ButcherWorks(colony) && m.PackCount(citizen, ColonyManager.IsCarcass) > 0)
                    return DeliverKills(colony, hut, storage);
                // Bears, wolves and hyenas are the guards' (0.202.0): say so instead of "no animals".
                if (m.PredatorLeftToGuards(hut, entity.Pos.XYZ) is { } predator)
                {
                    SetStatus("hunter-leaving-predator");
                    m.SetNote(citizen, Lang.Get("createacolony:note-hunter-leaves", predator.GetName().ToLowerInvariant()));
                }
                else SetStatus("hunter-nothing");
                return false;
            }
            preyId = prey.EntityId;
            chaseStartMs = now;
            m.Diary(citizen, $"picked {prey.GetName()} to hunt, {(int)entity.Pos.DistanceTo(prey.Pos.XYZ)} blocks away");
        }
        if (now - chaseStartMs > m.Config.HunterChaseSeconds * 1000)
        {
            // It got away: leave it be for a while.
            letGo[preyId] = now + LetGoMs;
            m.Diary(citizen, $"let {prey.GetName()} go: not hit or shot for {(int)m.Config.HunterChaseSeconds} seconds, it was {(int)entity.Pos.DistanceTo(prey.Pos.XYZ)} blocks away");
            m.Tally(citizen, "animals let go");
            preyId = 0;
            m.SetHuntTarget(entity, 0);
            SetStatus("hunter-lost");
            return false;
        }
        // PlaguePhreak (0.209.5): arrows from a distance to wear the animal down, then the spear or blade to finish it:
        // once it is hurt enough, or when it has come close anyway.
        bool finish = false;
        if (ranged != null && hasMelee && !m.Config.HunterAlwaysBow)
        {
            var health = prey.GetBehavior<EntityBehaviorHealth>();
            bool low = health != null && health.MaxHealth > 0 && health.Health <= health.MaxHealth * m.Config.HunterFinishBelow;
            finish = low || entity.Pos.DistanceTo(prey.Pos.XYZ) <= m.Config.RangedCloseRange;
        }
        shooting = ranged != null && !finish;
        // B1.0.5 (Test 10 bug 5): the animal it is after; if it turns on the hunter, it is fought to the end.
        m.SetHuntTarget(entity, prey.EntityId);
        workRange = shooting ? System.Math.Min(m.RangeOf(ranged!), ShootRangeFor(prey)) : 2.2f;
        SetStatus(onPest ? "hunter-pest" : "hunting");
        return GoWork(prey.Pos.AsBlockPos);
    }

    /// <summary>
    /// 0.218.0 (report 08:32, 24 arrows at one hare from 14 blocks): small animals are shot from HunterSmallGameRange,
    /// and every HunterMissesBeforeCloser misses in a row at the same animal bring the hunter HunterCloserBy nearer.
    /// </summary>
    float ShootRangeFor(Entity prey)
    {
        var m = manager!;
        float range = System.Math.Max(4f, m.Config.HunterShootRange);
        var box = prey.CollisionBox;
        if (box != null && box.XSize <= 0.7f && box.YSize <= 0.8f) range = System.Math.Min(range, System.Math.Max(4f, m.Config.HunterSmallGameRange));
        if (prey.EntityId == missPreyId && m.Config.HunterMissesBeforeCloser > 0)
            range -= missesInRow / m.Config.HunterMissesBeforeCloser * m.Config.HunterCloserBy;
        return System.Math.Max(4f, range);
    }

    /// <summary>Called before each shot: a shot that left the animal's health as it was counts as a miss.</summary>
    void CountMiss(Entity prey)
    {
        float health = prey.GetBehavior<EntityBehaviorHealth>()?.Health ?? -1;
        if (prey.EntityId != missPreyId)
        {
            missPreyId = prey.EntityId;
            missesInRow = 0;
        }
        else if (missHealth >= 0 && health >= missHealth) missesInRow++;
        else missesInRow = 0;
        missHealth = health;
    }

    /// <summary>The animal moves: walk to where it is now.</summary>
    protected override Vec3d WalkGoal() => trapMode == TrapMode.None && deliverTo == 0 && !travelling && !breaking && entity.World.GetEntityById(preyId)?.Pos.XYZ is { } at ? at : target.ToVec3d().Add(0.5, 0, 0.5);

    protected override bool CloseEnough() => trapMode == TrapMode.None && deliverTo == 0 && !travelling && !breaking && entity.World.GetEntityById(preyId) is { } e
        // A shot needs a clear line too: with something in the way the hunter keeps walking closer.
        ? entity.Pos.DistanceTo(e.Pos.XYZ) <= workRange + 0.5 && (!Shooting || manager!.ClearShot(entity, e))
        : base.CloseEnough();

    // Bug 28 (0.215.6): the hunter keeps after the animal while it swings, and faces it while drawing a bow.
    protected override Vintagestory.API.Common.Entities.Entity? MovingTarget => trapMode == TrapMode.None && deliverTo == 0 && !travelling && !breaking
        && !collecting && !pickingUp && !skinning && preyId != 0 ? entity.World.GetEntityById(preyId) : null;
    protected override bool FollowWhileWorking => !Shooting;
    protected override float CancelBeyond => Shooting ? 4f : 2f;

    protected override string WorkAnimation(ItemSlot? hand) => Shooting && hand?.Itemstack is { } aimed && ColonyManager.IsRangedWeapon(aimed) ? ColonyManager.AimAnimation(aimed)
        : breaking || collecting || trapMode != TrapMode.None || travelling || deliverTo != 0 || pickingUp ? "interactstatic" : skinning ? "knifecut" : base.WorkAnimation(hand);

    // ---- Spear fishing (0.216.0, design approved by PlaguePhreak 13:42) ------------------------------------

    enum FishWork { None, Throw, Spear, Fish }
    FishWork fishWork;
    long fishId, spearId, thrownMs;
    bool spearOut;
    Vec3d? thrownAt;
    readonly Dictionary<long, long> fishLeft = new();

    bool FishSkipped(long id) => fishLeft.TryGetValue(id, out long until) && entity.World.ElapsedMilliseconds < until;

    /// <summary>A fish to throw at: walks to the bank beside it and throws from there.</summary>
    bool PlanFishing(Colony colony, CitizenRecord citizen, Building hut)
    {
        var m = manager!;
        if (!m.Config.HunterSpearFishing || spearOut) return false;
        var carried = Carried(citizen).ToList();
        if (!carried.Any(ColonyManager.IsThrowingSpear) || carried.Count(ProperMelee) < 2) return false;
        var fish = m.FishToSpear(colony, hut, entity, FishSkipped, IsUnreachable);
        if (fish == null) return false;
        var bank = m.BankNear(entity, fish.Pos.AsBlockPos);
        if (bank == null) return false;
        fishId = fish.EntityId;
        fishLeft[fishId] = entity.World.ElapsedMilliseconds + 60_000; // one try at each fish a minute
        fishWork = FishWork.Throw;
        preyId = 0;
        workRange = 7f;
        SetStatus("hunter-fishing");
        return GoWork(fish.Pos.AsBlockPos);
    }

    /// <summary>After a throw: the spear back first (wading in up to SpearFishMaxDepth), then any fish lying about.</summary>
    bool PlanAfterThrow(Colony colony, CitizenRecord citizen)
    {
        var m = manager!;
        if (thrownAt == null) return false;
        long now = entity.World.ElapsedMilliseconds;
        if (now - thrownMs > 120_000)
        {
            if (spearOut) m.Diary(citizen, "left a thrown spear it could not get back");
            thrownAt = null;
            spearOut = false;
            return false;
        }
        if (spearOut && now - thrownMs > 1500)
        {
            var spear = m.OwnSpearNear(entity, 24f);
            if (spear == null || IsUnreachable(spear.Pos.AsBlockPos))
            {
                if (spear != null) m.Diary(citizen, "left a thrown spear it could not reach");
                spearOut = false;
            }
            else
            {
                spearId = spear.EntityId;
                fishWork = FishWork.Spear;
                workRange = 1.6f;
                SetStatus("hunter-fishing");
                return GoWork(spear.Pos.AsBlockPos);
            }
        }
        if (spearOut) return false;
        if (!m.PackFull(citizen) && m.LooseFishNear(thrownAt, 6f) is { } fish && !IsUnreachable(fish.Pos.AsBlockPos))
        {
            fishId = fish.EntityId;
            fishWork = FishWork.Fish;
            workRange = 1.6f;
            SetStatus("hunter-fishing");
            return GoWork(fish.Pos.AsBlockPos);
        }
        thrownAt = null;
        return false;
    }

    // ---- Cooking meat with no Cook (0.216.0, design approved by PlaguePhreak) ----------------------------

    enum MeatFire { None, Cook, Collect, Relight, Watch }
    MeatFire meatFire;
    /// <summary>True while it carries raw meat and fuel to the fire (kept in its pack, not put away).</summary>
    bool cookingMeat;
    bool meatBatch;
    long meatWatchUntilMs, nextMeatPitTryMs;

    void StartMeatBatch()
    {
        meatBatch = true;
        meatWatchUntilMs = entity.World.ElapsedMilliseconds + (long)(manager!.Config.GathererWatchMinutes * 60_000);
    }

    BlockEntityContainer? FuelChest(Colony colony, Building hut, List<BlockEntityContainer> storage) =>
        storage.Where(c => c.Inventory.Any(s => !s.Empty && ColonyManager.IsCookingFuel(s.Itemstack)))
            .OrderBy(c => c.Inventory.Where(s => !s.Empty && ColonyManager.IsCookingFuel(s.Itemstack)).Min(s => ColonyManager.CookingFuelRank(s.Itemstack))).FirstOrDefault()
        ?? manager!.HomeSupply(colony, hut, ColonyManager.IsCookingFuel);

    int MeatFuelToFetch(CitizenRecord citizen, BlockEntityContainer chest, BlockEntityFirepit pit)
    {
        var m = manager!;
        var fuel = chest.Inventory.Where(sl => !sl.Empty && ColonyManager.IsCookingFuel(sl.Itemstack)).Select(sl => sl.Itemstack).OrderBy(ColonyManager.CookingFuelRank).FirstOrDefault();
        var meat = pit.inputSlot.Itemstack ?? m.PackItems(citizen).FirstOrDefault(m.IsRawMeat);
        if (fuel == null || meat == null) return m.Config.CookFirewood;
        int count = pit.inputSlot.Itemstack != null ? meat.StackSize : System.Math.Min(m.Config.HunterCookBatch, m.PackCount(citizen, m.IsRawMeat));
        return System.Math.Max(1, ColonyManager.FuelFor(meat, count, fuel));
    }

    /// <summary>
    /// The fire pit by the hut, the way the Gatherer roasts roots: cooked meat off first, a cold fire with meat on lit
    /// again, a batch on the fire watched until it is done, and raw meat from the hut put on with fuel.
    /// </summary>
    bool PlanCookMeat(Colony colony, CitizenRecord citizen, Building hut, List<BlockEntityContainer> storage)
    {
        var m = manager!;
        meatFire = MeatFire.None;
        cookingMeat = false;
        if (!m.HunterCooks(colony))
        {
            meatBatch = false;
            return false;
        }
        long now = entity.World.ElapsedMilliseconds;
        if (meatBatch && now > meatWatchUntilMs) meatBatch = false;
        int rawWaiting = m.PackCount(citizen, m.IsRawMeat) + m.CountItems(storage, m.IsRawMeat);
        var pit = m.HomeFirepit(colony, hut);
        bool time = meatBatch || m.FireTendingTime(colony, citizen) || rawWaiting >= System.Math.Max(1, m.Config.HunterCookAtMeat);
        // Cooked meat left on the fire comes off whenever it is passed, before it chars.
        if (pit != null && !IsUnreachable(pit.Pos) && ColonyManager.FireHasOutput(pit) && (meatBatch || pit.inputSlot.Empty || !pit.IsBurning) && !m.PackFull(citizen))
        {
            meatFire = MeatFire.Collect;
            workRange = 2.5f;
            SetStatus("hunter-cooking");
            return GoWork(pit.Pos);
        }
        if (!time) return false;
        if (pit == null)
        {
            if (rawWaiting == 0 || now < nextMeatPitTryMs) return false;
            nextMeatPitTryMs = now + 60_000;
            if (!m.SetUpFirepit(colony, hut, citizen)) return false;
            pit = m.HomeFirepit(colony, hut);
        }
        if (pit == null || IsUnreachable(pit.Pos))
        {
            meatBatch = false;
            return false;
        }
        workRange = 2.5f;
        if (pit.inputSlot.Itemstack is { } onFire && m.IsRawMeat(onFire))
        {
            if (ColonyManager.FireWentOutWithFood(pit))
            {
                cookingMeat = true;
                if (!m.CanFuel(colony, hut, citizen, pit)) return false;
                if (pit.fuelSlot.Empty && m.PackCount(citizen, ColonyManager.IsCookingFuel) == 0)
                {
                    if (FuelChest(colony, hut, storage) is not { } fuelChest || m.PackFull(citizen)) return false;
                    SetStatus("hunter-cooking");
                    return FetchSupplies(fuelChest.Pos, ColonyManager.IsCookingFuel, MeatFuelToFetch(citizen, fuelChest, pit));
                }
                meatFire = MeatFire.Relight;
                SetStatus("hunter-cooking");
                return GoWork(pit.Pos);
            }
            if (meatBatch && pit.IsBurning)
            {
                meatFire = MeatFire.Watch;
                SetStatus("hunter-cooking");
                return GoWork(pit.Pos);
            }
            return false;
        }
        if (meatBatch && pit.inputSlot.Empty && !ColonyManager.FireHasOutput(pit))
        {
            meatBatch = false;
            m.Diary(citizen, "cooked a batch of meat and took it off the fire");
        }
        if (!pit.inputSlot.Empty || rawWaiting == 0) return false;
        cookingMeat = true;
        if (!m.CanFuel(colony, hut, citizen, pit)) return false;
        bool carries = m.PackCount(citizen, m.IsRawMeat) > 0;
        if (!carries)
        {
            var meatChest = storage.FirstOrDefault(c => c.Inventory.Any(sl => !sl.Empty && m.IsRawMeat(sl.Itemstack)));
            if (meatChest == null || m.PackFull(citizen)) return false;
            SetStatus("hunter-cooking");
            return FetchSupplies(meatChest.Pos, m.IsRawMeat, m.Config.HunterCookBatch);
        }
        if (!pit.IsBurning && pit.fuelSlot.Empty && m.PackCount(citizen, ColonyManager.IsCookingFuel) == 0 && FuelChest(colony, hut, storage) is { } wood)
        {
            SetStatus("hunter-cooking");
            return FetchSupplies(wood.Pos, ColonyManager.IsCookingFuel, MeatFuelToFetch(citizen, wood, pit));
        }
        meatFire = MeatFire.Cook;
        SetStatus("hunter-cooking");
        return GoWork(pit.Pos);
    }

    protected override void DoWork(Colony colony, CitizenRecord citizen, Building hut)
    {
        var m = manager!;
        if (fishWork != FishWork.None)
        {
            var work = fishWork;
            fishWork = FishWork.None;
            if (work == FishWork.Throw && entity.World.GetEntityById(fishId) is { Alive: true } fish && Hand is { } hand)
            {
                if (m.ThrowSpear(colony, citizen, entity, hand, fish))
                {
                    SyncHand();
                    thrownAt = fish.Pos.XYZ;
                    thrownMs = entity.World.ElapsedMilliseconds;
                    spearOut = true;
                    m.Tally(citizen, "spears thrown at fish");
                }
            }
            else if (work == FishWork.Spear && entity.World.GetEntityById(spearId) is { } spear)
            {
                if (m.PickUpAmmo(colony, citizen, entity, spear)) spearOut = false;
            }
            else if (work == FishWork.Fish && entity.World.GetEntityById(fishId) is { } loose && m.PickUpLoose(colony, citizen, entity, loose))
            {
                m.AddStat(hut, "fish-speared");
                m.Diary(citizen, "picked up a speared fish");
            }
            return;
        }
        if (meatFire != MeatFire.None)
        {
            var work = meatFire;
            meatFire = MeatFire.None;
            if (entity.World.BlockAccessor.GetBlockEntity(target) is not BlockEntityFirepit pit) return;
            if (work == MeatFire.Collect && ColonyManager.FireHasOutput(pit))
            {
                m.EmptyFirepit(colony, citizen, pit);
                m.AddStat(hut, "meat-cooked");
            }
            else if (work == MeatFire.Relight && !pit.IsBurning)
            {
                m.FuelFirepit(colony, citizen, pit, forBatch: true);
                if (pit.IsBurning && pit.inputSlot.Itemstack is { } onFire && m.IsRawMeat(onFire)) StartMeatBatch();
            }
            else if (work == MeatFire.Cook && pit.inputSlot.Empty
                && m.PackItems(citizen).FirstOrDefault(m.IsRawMeat) is { } raw && m.KitchenKindOf(raw) is { } kind)
            {
                m.LoadFirepit(colony, citizen, pit, kind, m.Config.HunterCookBatch, fuelForBatch: true);
                if (!pit.inputSlot.Empty)
                {
                    StartMeatBatch();
                    m.Diary(citizen, "put " + pit.inputSlot.StackSize + " " + pit.inputSlot.Itemstack!.GetName() + " on the fire: no Cook in the colony");
                }
            }
            return;
        }
        if (trapMode != TrapMode.None)
        {
            var mode = trapMode;
            trapMode = TrapMode.None;
            if (mode == TrapMode.Visit)
            {
                trapsToVisit.RemoveAll(p => p.Equals(target));
                if (m.TendTrap(colony, hut, citizen, entity, target) == ColonyManager.TrapVisit.Caught)
                    m.SetNote(citizen, Lang.Get("createacolony:note-hunter-trap-caught"));
            }
            else if (mode == TrapMode.Place && m.PlaceTrap(colony, hut, citizen, target))
            {
                // Baited at once when the hunter carries bait.
                m.TendTrap(colony, hut, citizen, entity, target);
            }
            return;
        }
        if (breaking)
        {
            breaking = false;
            m.BreakBoneCarcass(colony, citizen, target);
            return;
        }
        if (collecting)
        {
            collecting = false;
            if (entity.World.GetEntityById(ammoId) is { } loose)
            {
                if (m.PickUpAmmo(colony, citizen, entity, loose)) m.Tally(citizen, "arrows picked up");
                else
                {
                    unreachableAmmo.Add(ammoId);
                    m.Tally(citizen, "arrows not reached");
                }
            }
            return;
        }
        if (travelling)
        {
            // Got there: the next plan looks for animals round here.
            travelling = false;
            return;
        }
        if (deliverTo != 0)
        {
            if (colony.Buildings.Find(b => b.BuildingId == deliverTo) is { } butcherHut) m.DeliverCarcasses(colony, citizen, butcherHut);
            deliverTo = 0;
            return;
        }
        var e = entity.World.GetEntityById(preyId);
        if (e == null) return;
        if (pickingUp)
        {
            if (m.PickUpCarcass(colony, entity, e) is { } whole && m.AddToPack(colony, citizen, whole, false) == 0)
            {
                entity.World.SpawnItemEntity(whole, entity.Pos.XYZ.Add(0, 0.5, 0));
            }
            m.AddStat(hut, "carried:" + e.Code.Path);
            return;
        }
        if (skinning)
        {
            if (!ColonyManager.Skinnable(e) || Hand is not { } hand) return;
            bool done = e.GetBehavior<EntityBehaviorHarvestable>()?.IsHarvested == true;
            if (!done && !ColonyManager.IsKnife(hand.Itemstack)) return;
            m.Skin(colony, citizen, entity, e, hand);
            SyncHand();
            return;
        }
        if (Shooting && Hand is { Itemstack: { } held } bowHand && ColonyManager.IsRangedWeapon(held))
        {
            // One arrow or stone, as the guards shoot. A kill is counted when the shot lands (ColonyManager.OnShotKill).
            if (!e.Alive || entity.Pos.DistanceTo(e.Pos.XYZ) > workRange + 4) return;
            // The animal moved behind something while the bow was drawn (0.209.19, PlaguePhreak: arrows shot into a bank):
            // no shot. The next plan walks to where it can be seen.
            if (!m.ClearShot(entity, e))
            {
                m.Tally(citizen, "shots held (no line of sight)");
                return;
            }
            CountMiss(e);
            if (m.Shoot(colony, citizen, entity, bowHand, e))
            {
                chaseStartMs = entity.World.ElapsedMilliseconds;
                m.Tally(citizen, "shots fired");
                m.Diary(citizen, $"shot at {e.GetName()} from {(int)entity.Pos.DistanceTo(e.Pos.XYZ)} blocks, {m.AmmoCount(citizen, held)} left");
            }
            else m.Diary(citizen, "wanted to shoot but had nothing to shoot");
            SyncHand();
            return;
        }
        // Too far: it ran off while the hunter swung. Plan walks after it again.
        if (!e.Alive || entity.Pos.DistanceTo(e.Pos.XYZ) > workRange + 1) return;
        entity.Pos.Yaw = (float)System.Math.Atan2(e.Pos.X - entity.Pos.X, e.Pos.Z - entity.Pos.Z);
        // Every blow starts the chase count again, so a wounded animal is not let go (0.209.6, PlaguePhreak).
        bool killed = m.HunterStrike(colony, citizen, hut, entity, e);
        m.Tally(citizen, "blows struck");
        if (killed)
        {
            m.Tally(citizen, "kills by hand");
            m.Diary(citizen, "killed " + e.GetName() + " with " + (Hand?.Itemstack?.GetName() ?? "bare hands"));
        }
        chaseStartMs = entity.World.ElapsedMilliseconds;
        SyncHand();
    }

    protected override string DescribeWork() => Lang.Get(trapMode == TrapMode.Visit ? "createacolony:activity-hunter-traps" : trapMode == TrapMode.Place ? "createacolony:activity-hunter-trap-set"
        : trapMode == TrapMode.Walk ? "createacolony:activity-hunter-trap-walk" : travelling ? "createacolony:activity-hunter-far" : deliverTo != 0 ? "createacolony:activity-hunter-to-butcher" : pickingUp ? "createacolony:activity-hunter-pick-up"
        : breaking ? "createacolony:activity-hunter-bones" : collecting ? "createacolony:activity-hunter-arrows" : skinning ? "createacolony:activity-hunter-skin" : "createacolony:activity-hunter-hunt");
}
