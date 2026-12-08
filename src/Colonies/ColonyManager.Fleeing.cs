using System;
using System.Collections.Generic;
using System.Linq;
using CreateAColony.Settlers;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// Settlers who are not guards run when a creature hurts them: home (their bed, else their work hut,
/// else the Town Hall) or to a guard, whichever is closer and does not mean running past the attacker.
/// The blow raises the alarm as before, so the nearest guard comes for the attacker. The running itself
/// is AiTaskSettlerFlee.
/// </summary>
public partial class ColonyManager
{
    /// <summary>Settlers running away right now, by entity id: who from, when they may stop (ms), and how many blows so far. Not saved.</summary>
    readonly Dictionary<long, (long Attacker, long Until, int Hits)> fleeing = new();

    /// <summary>True for settlers who run when hurt: everyone but guards, when FleeWhenAttacked is on.</summary>
    public bool FleesWhenHurt(CitizenRecord citizen) => (Config.FleeWhenAttacked || TraitFlag(citizen, "flees")) && citizen.JobCode != Jobs.Guard && !citizen.IsDowned;

    /// <summary>A creature that makes a settler run when it hurts it: any living creature but players and other settlers.</summary>
    static bool IsAttackerToFlee(Entity? e) => e is EntityAgent { Alive: true } && e is not EntityPlayer && e is not EntitySettler;

    /// <summary>
    /// Bug 29 (0.215.6, PlaguePhreak): a Hunter hurt by an animal that is not a predator (no wolf, bear, hyena or drifter)
    /// fights it instead of running, until its health drops under HunterFleeBelowHealth.
    /// </summary>
    public bool HunterStandsGround(CitizenRecord citizen, Entity settler, Entity? attacker)
    {
        if (citizen.JobCode != Jobs.Hunter || citizen.IsDowned || attacker == null) return false;
        // B1.0.5 (Test 10 bug 5, PlaguePhreak): the animal it is hunting, when it fights back, is fought to the end.
        if (IsOwnPrey(citizen, settler, attacker)) return true;
        // 0.216.0 (test 6.1 bug 40): any other animal that fights players (a boar it did not pick): it runs.
        if (IsDangerous(attacker.Properties)) return false;
        return settler.GetBehavior<EntityBehaviorHealth>() is not { } hp || hp.Health >= hp.MaxHealth * Config.HunterFleeBelowHealth;
    }

    /// <summary>B1.0.5 (Test 10 bug 5): the animal each hunter is after right now, by the hunter's entity id (AiTaskSettlerHunter).</summary>
    readonly Dictionary<long, long> huntTargets = new();

    public void SetHuntTarget(Entity hunter, long preyId)
    {
        if (preyId == 0) huntTargets.Remove(hunter.EntityId);
        else huntTargets[hunter.EntityId] = preyId;
    }

    /// <summary>
    /// True when the attacker is the animal this hunter is after, or one its hut hunts that it may take on (B1.0.5: a boar
    /// only with a bow ready or others to help, HunterMayTake).
    /// </summary>
    public bool IsOwnPrey(CitizenRecord citizen, Entity settler, Entity attacker)
    {
        if (citizen.JobCode != Jobs.Hunter) return false;
        if (huntTargets.TryGetValue(settler.EntityId, out long target) && target == attacker.EntityId) return true;
        return settler is EntitySettler es && es.ColonyId != null && GetById(es.ColonyId) is { } colony && citizen.WorkplacePos != null
            && GetBuilding(colony, citizen.WorkplacePos) is { } hut && IsPrey(colony, hut, attacker) && HunterMayTake(citizen, settler, attacker);
    }

    /// <summary>
    /// B1.0.5 (Test 10 bug 5, PlaguePhreak 7 Dec): an animal that fights back hard (a boar: it goes after players) is only hunted
    /// with a bow or sling ready, or with others to fight beside (GroupHuntSize armed settlers within 12 blocks, the hunter
    /// included). Anything else may be hunted as before.
    /// </summary>
    public bool HunterMayTake(CitizenRecord citizen, Entity hunter, Entity animal)
    {
        if (!Config.HunterSafePrey || !IsDangerous(animal.Properties)) return true;
        var hand = hunter is EntityAgent agent ? Settlers.AiTaskSettlerEat.ToolInHand(agent) : null;
        if (ReadyRanged(citizen, hand) != null) return true;
        return FightersNear(hunter) >= Math.Max(2, Config.GroupHuntSize);
    }

    /// <summary>
    /// 0.216.0 (bug 40): never an off-limits spot on or near colony land: within twice the off-limits radius of any of
    /// its buildings, or inside a building's outline.
    /// </summary>
    public bool NearColonyLand(Colony? colony, Vec3d spot)
    {
        if (colony == null) return false;
        if (ZoneAt(colony, spot.AsBlockPos) != null) return true;
        double r = Config.LostOffLimitsRadius * 2;
        return colony.Buildings.Any(b => !b.Removing && Sq(b.HutPos.X + 0.5 - spot.X) + Sq(b.HutPos.Z + 0.5 - spot.Z) <= r * r);
    }

    /// <summary>Takes away a settler's off-limits spot, with a diary line saying why.</summary>
    public void ClearOffLimits(CitizenRecord citizen, string why)
    {
        if (offLimits.Remove(citizen.CitizenId)) Diary(citizen, "may go back to the off-limits spot: " + why);
    }

    void StartFleeing(Colony colony, CitizenRecord citizen, EntitySettler settler, Entity attacker)
    {
        int hits = FleeState(settler) is { } running ? running.Hits + 1 : 1;
        bool stands = HunterStandsGround(citizen, settler, attacker);
        if (hits == 1 && !stands) LogEvent(colony, "event-fled", citizen.Name, attacker.GetName());
        if (hits == 1 && stands) Diary(citizen, $"hurt by {attacker.GetName()}: fights it");
        // Fresh start (0.214.0, PlaguePhreak): the attack spot is off limits to this settler for the rest of the day.
        // Not for a hunter fighting its prey (bug 29): it would leave the kill lying there unskinned.
        if (hits == 1 && !stands && Config.FreshStart && !IsOwnPlace(colony, citizen, settler.Pos.XYZ) && !NearColonyLand(colony, settler.Pos.XYZ))
        {
            offLimits[citizen.CitizenId] = (settler.Pos.XYZ.Clone(), Math.Floor(sapi.World.Calendar.TotalDays) + 1);
            Diary(citizen, $"attacked by {attacker.GetName()} at {settler.Pos.AsBlockPos.ToLocalPosition(sapi)}: keeps away from there for the rest of the day");
        }
        fleeing[settler.EntityId] = (attacker.EntityId, sapi.World.ElapsedMilliseconds + (long)(Config.FleeSeconds * 1000), hits);
    }

    /// <summary>The creature this settler runs from, or null when it is not running (or the attacker is dead, gone, or long ago).</summary>
    public Entity? FleeingFrom(Entity settler) => FleeState(settler)?.Attacker;

    /// <summary>The creature this settler runs from and how many blows it has taken while running.</summary>
    public (Entity Attacker, int Hits)? FleeState(Entity settler)
    {
        if (!fleeing.TryGetValue(settler.EntityId, out var f)) return null;
        var attacker = sapi.World.GetEntityById(f.Attacker);
        if (!settler.Alive || f.Until < sapi.World.ElapsedMilliseconds || attacker == null || !attacker.Alive)
        {
            fleeing.Remove(settler.EntityId);
            return null;
        }
        return (attacker, f.Hits);
    }

    public void StopFleeing(Entity settler) => fleeing.Remove(settler.EntityId);

    /// <summary>
    /// Fresh start (0.214.0): no time limit while the attacker is still near. Each look at it while running or
    /// hiding pushes the end on, so the state only ends when the attacker dies, goes, or stays away.
    /// </summary>
    public void KeepFleeing(Entity settler, Entity attacker)
    {
        if (!Config.FreshStart || !fleeing.TryGetValue(settler.EntityId, out var f)) return;
        double safe = Config.FleeSafeDistance;
        if (settler.Pos.SquareDistanceTo(attacker.Pos.XYZ) > safe * safe) return;
        fleeing[settler.EntityId] = (f.Attacker, Math.Max(f.Until, sapi.World.ElapsedMilliseconds + (long)(Config.FleeSeconds * 1000)), f.Hits);
    }

    /// <summary>
    /// Test 9.1 bug 23 (PlaguePhreak 16:38): a settler fighting keeps at it until the attacker is dead (or it is badly hurt):
    /// each blow or look pushes the end of the fight on, so it no longer ends after a short burst.
    /// </summary>
    public void KeepFighting(Entity settler, Entity attacker)
    {
        if (!Config.FightToTheKill || !fleeing.TryGetValue(settler.EntityId, out var f)) return;
        fleeing[settler.EntityId] = (f.Attacker, Math.Max(f.Until, sapi.World.ElapsedMilliseconds + (long)(Math.Max(5, Config.FleeSeconds) * 1000)), f.Hits);
    }

    /// <summary>Test 9.1 bug 30: a fighter that is badly hurt now runs (as one hit itself), whether it came to help or not.</summary>
    public void BreakOff(Entity settler)
    {
        if (!fleeing.TryGetValue(settler.EntityId, out var f)) return;
        fleeing[settler.EntityId] = (f.Attacker, sapi.World.ElapsedMilliseconds + (long)(Math.Max(5, Config.FleeSeconds) * 1000), Math.Max(1, f.Hits));
    }

    // ---- Near home first (fresh start, 0.214.0) ----------------------------------------------------------------

    /// <summary>Until when (game hours) each settler looks for work near home first.</summary>
    readonly Dictionary<int, double> freshNearHome = new();
    /// <summary>The settler whose work planner is on its near-home pass right now, or 0.</summary>
    int nearHomePass;

    /// <summary>A fresh start: the settler forgets the far spot and looks for work near home first for a while.</summary>
    public void MarkFreshStart(CitizenRecord citizen, string why)
    {
        if (!Config.FreshStart || Config.FreshStartNearHours <= 0) return;
        freshNearHome[citizen.CitizenId] = sapi.World.Calendar.TotalHours + Config.FreshStartNearHours;
        Diary(citizen, "fresh start (" + why + "): work near home first");
    }

    /// <summary>True while the settler should look near home first.</summary>
    public bool FreshNearHome(CitizenRecord citizen)
    {
        if (!freshNearHome.TryGetValue(citizen.CitizenId, out double until)) return false;
        if (until >= sapi.World.Calendar.TotalHours) return true;
        freshNearHome.Remove(citizen.CitizenId);
        return false;
    }

    /// <summary>Nothing near home to do: the full range again.</summary>
    public void EndFreshNearHome(CitizenRecord citizen) => freshNearHome.Remove(citizen.CitizenId);

    /// <summary>Starts or ends the planner's near-home pass for this settler.</summary>
    public void NearHomePass(CitizenRecord? citizen) => nearHomePass = citizen?.CitizenId ?? 0;

    /// <summary>True when a goal is too far from home for the near-home pass.</summary>
    bool OutsideNearHomePass(Colony? colony, CitizenRecord citizen, Vec3d goal)
    {
        if (nearHomePass != citizen.CitizenId) return false;
        double r = Math.Max(8, Config.FreshStartNearBlocks);
        bool Near(BlockPos? b) => b != null && (b.X + 0.5 - goal.X) * (b.X + 0.5 - goal.X) + (b.Z + 0.5 - goal.Z) * (b.Z + 0.5 - goal.Z) <= r * r;
        return !Near(citizen.WorkplacePos) && !Near(citizen.HomeBedPos) && !(colony != null && Near(colony.TownHallPos));
    }

    /// <summary>
    /// Support allies: armed settlers near a settler that a creature hurt come to fight it too. They are marked
    /// as fighting the attacker with no blows taken, which AiTaskSettlerDefend reads as helping.
    /// </summary>
    void CallAllies(Colony colony, CitizenRecord hurt, EntitySettler settler, Entity attacker)
    {
        if (!SupportAllies(colony)) return;
        // Test 9 bug 14: nobody comes for bees.
        if (IsBeeSwarm(attacker)) return;
        // Test 9.1 bug 29: nobody goes out to help in a storm (B1.0.5, R1: only when there is a finished building to hide in).
        // B1.0.5 (R4): only creatures on NeverFightCodes keep helpers away; a hard hitter is fought together.
        if (StormKeepsInside(colony, settler) || Config.SettlersNeverFightDeadly && NeverFights(attacker, settler)) return;
        // Test 9 bugs 8 + 13a (PlaguePhreak 13:40): when a settler who is not a guard or hunter is hit, everyone within 32 blocks
        // comes ready to defend, and together they fight anything. Before that only small fights got help.
        if (!Config.SettlersFightAsGroup && TooStrongToFight(attacker)) return;
        double radius = Math.Max(Config.SupportAllyRadius, Config.SettlersFightAsGroup ? 32 : 0);
        if (IsGroupFightFoe(attacker)) radius = Math.Max(radius, Config.GroupFightRadius);
        // B1.0.5 (Test 10 bug 6): alone and losing, it shouts for help: anyone within CallForHelpRadius comes.
        bool shouts = LosingAlone(colony, hurt, settler, attacker);
        if (shouts) radius = Math.Max(radius, Config.CallForHelpRadius);
        long until = sapi.World.ElapsedMilliseconds + (long)(Config.FleeSeconds * 1000);
        int called = 0;
        foreach (var other in colony.Citizens)
        {
            if (other == hurt || !other.Alive) continue;
            if (sapi.World.GetEntityById(other.EntityId) is not EntitySettler { Alive: true } ally || ally.EntityId == settler.EntityId) continue;
            if (ally.Pos.SquareDistanceTo(settler.Pos.XYZ) > radius * radius || FleeState(ally) != null) continue;
            // Bug 68 (0.218.0): nobody walks down into a cave to help (two helpers got stuck down there too).
            if (DownInCave(ally.Pos.XYZ, settler) || DownInCave(ally.Pos.XYZ, attacker)) continue;
            if (!FightsBack(colony, other, ally, helping: true)) continue;
            fleeing[ally.EntityId] = (attacker.EntityId, until, 0);
            called++;
        }
        if (shouts && (!shoutedAt.TryGetValue(settler.EntityId, out long was) || was != attacker.EntityId))
        {
            shoutedAt[settler.EntityId] = attacker.EntityId;
            if (shoutedAt.Count > 200) shoutedAt.Clear();
            Mod.Logger.Notification("[createacolony] [fight] {0}: {1} is losing to the {2} alone and shouts for help: {3} come", colony.Name, hurt.Name, attacker.GetName(), called);
            Diary(hurt, $"losing to {attacker.GetName()} alone: shouts for help and runs to the others");
        }
    }

    /// <summary>B1.0.5 (Test 10 bug 6): the attacker each settler last shouted for help against, so it is logged once per fight.</summary>
    readonly Dictionary<long, long> shoutedAt = new();

    /// <summary>
    /// B1.0.5 (Test 10 bug 6, PlaguePhreak 7 Dec): fighting alone and losing. At one blow each, the settler would fall before
    /// the creature does (a flint spear's 2.2 against a wolf's 8 a bite). Never when another armed settler is near or it is caught.
    /// </summary>
    public bool LosingAlone(Colony colony, CitizenRecord citizen, Entity settler, Entity foe)
    {
        if (!Config.CallForHelpWhenLosing || citizen.JobCode == Jobs.Guard) return false;
        if (settler.GetBehavior<EntityBehaviorHealth>() is not { } hp || foe.GetBehavior<EntityBehaviorHealth>() is not { } its) return false;
        float bite = worstHitByKind.GetValueOrDefault(foe.Code?.ToString() ?? "");
        if (bite <= 0 || IsCornered(settler) || FightersNear(settler) >= 2) return false;
        var weapon = settler is EntityAgent agent ? CivilianWeapon(citizen, Settlers.AiTaskSettlerEat.ToolInHand(agent)) : null;
        float blow = weapon != null ? WeaponDamage(weapon) * Math.Max(1f, DamageFactor(colony, citizen)) : Config.GuardFistDamage;
        double mine = Math.Ceiling(hp.Health / bite);
        double theirs = Math.Ceiling(its.Health / Math.Max(0.1f, blow));
        return mine <= theirs;
    }

    /// <summary>The weapon a settler would fight with: the one in its hand, else the hardest-hitting one it carries.</summary>
    public ItemStack? BestWeapon(CitizenRecord citizen)
    {
        var held = sapi.World.GetEntityById(citizen.EntityId) is EntityAgent agent && Settlers.AiTaskSettlerEat.ToolInHand(agent) is { } h && IsWeapon(h) ? h : null;
        var carried = CarriedItems(citizen).Where(IsWeapon).OrderByDescending(WeaponDamage).FirstOrDefault();
        if (held == null) return carried;
        return carried != null && WeaponDamage(carried) > WeaponDamage(held) ? carried : held;
    }

    /// <summary>
    /// Test 7 bug 7 (PlaguePhreak 6 Dec 11:07): the weapons a settler who is not a guard fights with: knives, spears and falxes
    /// (the game's falx is a sword). An axe or other tool does not count.
    /// </summary>
    public static bool IsSelfDefenceWeapon(ItemStack stack) => stack.Collectible.Tool is EnumTool.Knife or EnumTool.Spear or EnumTool.Sword;

    /// <summary>
    /// Test 7 bug 7 (PlaguePhreak 6 Dec 11:05): an armed worker fights one wolf or something smaller, but still runs from a bear
    /// (config SelfDefenceRunFrom), from anything much tougher (SelfDefenceRunAboveHealth), and from a pack (two or more
    /// of the same kind near it). Helpers keep away from the same fights.
    /// </summary>
    public bool TooStrongToFight(Entity foe, Entity? settler = null)
    {
        // Test 9 bug 14 (PlaguePhreak 13:51): a bee swarm can't be killed: never fought, by anyone.
        if (IsBeeSwarm(foe)) return true;
        // 0.224.0 (Test 10 D4): Primitive Survival's living dead are never fought; a snake only when cornered.
        if (IsLivingDead(foe)) return true;
        if (IsSnake(foe) && !(settler != null && IsCornered(settler))) return true;
        // Test 9.1 bug 29: never what kills in 2-3 hits, not even together.
        if (Config.SettlersNeverFightDeadly && Deadly(foe, settler)) return true;
        // B1.0.3 (Test World 11 bug 1): a bear only together, counting everyone armed within GroupFightRadius.
        if (IsGroupFightFoe(foe)) return settler == null || !GroupFightReady(foe, settler);
        // Test 9 bug 8 (PlaguePhreak 13:31): together, settlers fight anything.
        if (settler != null && Config.SettlersFightAsGroup && FightersNear(settler) >= 2) return false;
        // Alone: anything but a bear or a group of attackers (two or more of the same kind that hit settlers lately).
        string code = foe.Code?.ToString() ?? "";
        if (Config.SelfDefenceRunFrom?.Any(p => Vintagestory.API.Util.WildcardUtil.Match(p, code)) == true) return true;
        if (foe.GetBehavior<EntityBehaviorHealth>() is { } hp && hp.MaxHealth > Config.SelfDefenceRunAboveHealth) return true;
        if (Config.SelfDefencePackSize > 1)
        {
            string kind = foe.Code?.FirstCodePart() ?? "";
            long recent = sapi.World.ElapsedMilliseconds - 20_000;
            int pack = sapi.World.GetEntitiesAround(foe.Pos.XYZ, 12, 4, e => e.Alive && e.Code?.FirstCodePart() == kind
                && (e.EntityId == foe.EntityId || recentAttackers.TryGetValue(e.EntityId, out long at) && at >= recent)).Length;
            if (pack >= Config.SelfDefencePackSize) return true;
        }
        return false;
    }

    /// <summary>Test 9.1 bug 29: the hardest hit seen from each kind of creature (entity code).</summary>
    readonly Dictionary<string, float> worstHitByKind = new();

    /// <summary>
    /// Test 9.1 bug 29 (PlaguePhreak 02:51): a creature no settler ever fights, alone or in a group: one listed in NeverFightCodes
    /// (bears, the Deepsplit shiver) or one whose kind has hit a settler hard enough to kill it in DeadlyHits hits.
    /// </summary>
    public bool Deadly(Entity foe, Entity? settler)
    {
        // B1.0.3 (Test World 11 bug 1): a bear with enough fighters near is fought together, however hard it hits.
        if (settler != null && GroupFightReady(foe, settler)) return false;
        if (OnNeverFightList(foe)) return true;
        // B1.0.5 (R4): a hard hitter only keeps a settler from fighting alone. Beside another armed settler, or caught, it fights.
        if (settler == null || IsCornered(settler) || FightersNear(settler) >= 2) return false;
        string code = foe.Code?.ToString() ?? "";
        if (settler.GetBehavior<EntityBehaviorHealth>() is { } hp && worstHitByKind.TryGetValue(code, out float worst)
            && worst * Math.Max(1, Config.DeadlyHits) >= hp.MaxHealth) return true;
        return false;
    }

    /// <summary>B1.0.5 (R4): a creature on NeverFightCodes (the Deepsplit shiver), unless it is a group-fight one with enough fighters near.</summary>
    public bool NeverFights(Entity foe, Entity? settler) => !(settler != null && GroupFightReady(foe, settler)) && OnNeverFightList(foe);

    bool OnNeverFightList(Entity foe)
    {
        string code = foe.Code?.ToString() ?? "";
        return Config.NeverFightCodes?.Any(p => Vintagestory.API.Util.WildcardUtil.Match(p, code)) == true;
    }

    /// <summary>Test 9.1 bugs 23/30: below FightBackMinHealth (30%) a settler always breaks off and runs inside.</summary>
    public bool BadlyHurt(Entity settler) =>
        settler.GetBehavior<EntityBehaviorHealth>() is { } hp && hp.Health < hp.MaxHealth * Config.FightBackMinHealth;

    /// <summary>True when this blow leaves the settler badly hurt.</summary>
    public bool BadlyHurtAfter(Entity settler, float damage) =>
        settler.GetBehavior<EntityBehaviorHealth>() is { } hp && hp.Health - damage < hp.MaxHealth * Config.FightBackMinHealth;

    /// <summary>Test 9.1 bug 25: settlers caught while running (the attacker kept up FleeTurnSeconds), until when (ms).</summary>
    readonly Dictionary<long, long> cornered = new();

    public void MarkCornered(Entity settler) => cornered[settler.EntityId] = sapi.World.ElapsedMilliseconds + 30_000;

    /// <summary>B1.0.5 (R3): caught while running (for 30 s after the attacker kept up FleeTurnSeconds).</summary>
    public bool IsCornered(Entity settler) => cornered.TryGetValue(settler.EntityId, out long until) && until > sapi.World.ElapsedMilliseconds;

    /// <summary>
    /// Test 9.1 bug 29: during a temporal storm (warned or under way) settlers outdoors don't go to help or start fights.
    /// B1.0.5 (R1, PlaguePhreak 7 Dec): only once the colony has a finished building to hide in. With none, everyone gathers at
    /// the Town Hall and fights as a group. A settler that is hit always fights back (FightsBack).
    /// </summary>
    public bool StormKeepsInside(Colony colony, Entity settler) =>
        (Config.StormSettlersStayInside && IsStormNear() || UndeadNear(colony)) && HasShelterBuilding(colony) && !InsideBuiltBuilding(colony, settler.Pos.AsBlockPos);

    /// <summary>B1.0.5 (R1): the colony has at least one finished building (not a station) to hide in.</summary>
    public bool HasShelterBuilding(Colony colony) => colony.Buildings.Any(b => !b.IsStation && !b.Removing && b.Level >= 1);

    /// <summary>B1.0.5 (R1): when each colony last wrote that it has no building to hide in from a storm (game days).</summary>
    readonly Dictionary<string, double> noShelterNoted = new();

    /// <summary>B1.0.5 (R1, Q1 yes): once a storm, with no finished building anywhere, the Mayor writes that everyone gathers at the Town Hall.</summary>
    public void NoteNoShelter(Colony colony)
    {
        if (HasShelterBuilding(colony) || !IsStormNear()) return;
        double today = sapi.World.Calendar.TotalDays;
        if (noShelterNoted.TryGetValue(colony.ColonyId, out double at) && today - at < 1) return;
        noShelterNoted[colony.ColonyId] = today;
        string mayor = MayorOf(colony)?.Name ?? Lang.Get("createacolony:job-mayor");
        LogEvent(colony, "event-storm-no-shelter", mayor);
        Mod.Logger.Notification("[createacolony] [storm] {0}: no finished building to hide in, so everyone gathers at the Town Hall", colony.Name);
    }

    /// <summary>Test 9.1 bug 29: closes every door and gate of the finished building around a spot.</summary>
    public void ShutDoorsAround(Colony colony, BlockPos pos)
    {
        var b = colony.Buildings.FirstOrDefault(x => !x.IsStation && !x.Removing && x.Level >= 1 && InBuildingBox(x, pos));
        if (b == null) return;
        var (min, max) = BuildingBox(b);
        var ba = sapi.World.BlockAccessor;
        var at = new BlockPos(0, 0, 0);
        int shut = 0;
        for (int x = min.X; x <= max.X; x++)
        for (int y = min.Y; y <= max.Y; y++)
        for (int z = min.Z; z <= max.Z; z++)
        {
            at.Set(x, y, z);
            if (ba.GetBlockEntity(at)?.GetBehavior<Vintagestory.GameContent.BEBehaviorDoor>() is { Opened: true } && DoorPathing.SetOpen(sapi.World, at.Copy(), false)) shut++;
        }
        if (shut > 0)
        {
            Mod.Logger.Notification("[createacolony] [storm] {0}: shut {1} door(s) of the {2}", colony.Name, shut, BuildingName(b));
            lastDoorsShut[colony.ColonyId] = $"day {sapi.World.Calendar.TotalDays:0.00}, {shut} door(s) of the {BuildingName(b)}";
        }
    }

    /// <summary>True inside the box of one of the colony's finished buildings.</summary>
    public bool InsideBuiltBuilding(Colony colony, BlockPos pos) =>
        colony.Buildings.Any(b => !b.IsStation && !b.Removing && b.Level >= 1 && InBuildingBox(b, pos));

    /// <summary>
    /// Test 9.1 bugs 29/30: where to hide indoors: its bed when that is inside a finished building, else the Town Hall,
    /// else its finished work hut. B1.0.5 (R1, PlaguePhreak): else the nearest finished building of any kind; with none at
    /// all, the Town Hall spot, where everyone gathers.
    /// </summary>
    public BlockPos ShelterSpot(Colony colony, CitizenRecord citizen) =>
        ShelterSpots(colony, citizen, sapi.World.GetEntityById(citizen.EntityId)?.Pos.XYZ ?? colony.TownHallPos.ToVec3d())[0];

    /// <summary>B1.0.5 (R1, R2): every place to hide, best first (see ShelterSpot). Never empty.</summary>
    public List<BlockPos> ShelterSpots(Colony colony, CitizenRecord citizen, Vec3d from)
    {
        var spots = new List<BlockPos>();
        void Add(BlockPos? p)
        {
            if (p != null && !spots.Any(s => s.Equals(p))) spots.Add(p);
        }
        if (citizen.HomeBedPos is { } bed && InsideBuiltBuilding(colony, bed)) Add(bed);
        if (GetBuilding(colony, colony.TownHallPos) is { Level: >= 1, Removing: false }) Add(colony.TownHallPos);
        if (citizen.WorkplacePos is { } work && GetBuilding(colony, work) is { Level: >= 1, Removing: false, IsStation: false }) Add(work);
        foreach (var b in colony.Buildings.Where(b => !b.IsStation && !b.Removing && b.Level >= 1)
                     .OrderBy(b => Sq(b.HutPos.X + 0.5 - from.X) + Sq(b.HutPos.Z + 0.5 - from.Z)))
            Add(b.HutPos);
        if (spots.Count == 0) Add(colony.TownHallPos);
        return spots;
    }

    /// <summary>
    /// B1.0.5 (R2): where a settler that can reach no shelter goes last: the nearest other settler that has company
    /// (another settler within 8 blocks), else the nearest other settler. Null when it is alone.
    /// </summary>
    public Vec3d? GroupToJoin(Colony colony, CitizenRecord citizen, Entity settler)
    {
        var bodies = colony.Citizens.Where(c => c != citizen && c.Alive && !c.IsDowned)
            .Select(c => sapi.World.GetEntityById(c.EntityId)).OfType<EntitySettler>().Where(e => e.Alive && e.EntityId != settler.EntityId).ToList();
        if (bodies.Count == 0) return null;
        bool Company(EntitySettler e) => bodies.Any(o => o != e && o.Pos.SquareDistanceTo(e.Pos.XYZ) <= 8 * 8);
        var best = bodies.OrderBy(e => Company(e) ? 0 : 1).ThenBy(e => e.Pos.SquareDistanceTo(settler.Pos.XYZ)).First();
        return best.Pos.XYZ;
    }

    /// <summary>When each creature last hurt a settler (ms). A group of attackers is two or more of a kind that did lately.</summary>
    readonly Dictionary<long, long> recentAttackers = new();

    /// <summary>Notes the creature that just hurt a settler (Test 9 bug 8).</summary>
    void NoteAttacker(Entity attacker, float damage = 0)
    {
        long now = sapi.World.ElapsedMilliseconds;
        recentAttackers[attacker.EntityId] = now;
        // Test 9.1 bug 29: the hardest hit each kind of creature has dealt, to know what kills in 2-3 hits.
        string kind = attacker.Code?.ToString() ?? "";
        if (damage > 0 && kind.Length > 0 && damage > worstHitByKind.GetValueOrDefault(kind)) worstHitByKind[kind] = damage;
        if (recentAttackers.Count > 200) foreach (var k in recentAttackers.Where(kv => kv.Value < now - 60_000).Select(kv => kv.Key).ToList()) recentAttackers.Remove(k);
    }

    /// <summary>Armed settlers (not children or downed) within 12 blocks of this one, itself included.</summary>
    int FightersNear(Entity settler) => sapi.World.GetEntitiesAround(settler.Pos.XYZ, 12, 4, e => e is EntitySettler { Alive: true } s
        && s.ColonyId != null && GetById(s.ColonyId) is { } c && c.Citizens.Find(x => x.EntityId == s.EntityId) is { IsChild: false, IsDowned: false } r
        && CivilianWeapon(r, Settlers.AiTaskSettlerEat.ToolInHand(s)) != null).Length;

    /// <summary>B1.0.3 (Test World 11 bug 1): a creature settlers fight only together (GroupFightCodes: bears).</summary>
    public bool IsGroupFightFoe(Entity? e)
    {
        string code = e?.Code?.ToString() ?? "";
        return code.Length > 0 && Config.GroupFightCodes?.Any(p => Vintagestory.API.Util.WildcardUtil.Match(p, code)) == true;
    }

    /// <summary>
    /// B1.0.3 (Test World 11 bug 1): armed adult settlers within GroupFightRadius of the foe, plus players (not in creative or
    /// spectator) that close. The settler asking counts when it is armed.
    /// </summary>
    public int GroupFighters(Entity foe)
    {
        double r = Math.Max(8, Config.GroupFightRadius);
        int settlers = sapi.World.GetEntitiesAround(foe.Pos.XYZ, (float)r, 16, e => e is EntitySettler { Alive: true } s
            && s.ColonyId != null && GetById(s.ColonyId) is { } c && c.Citizens.Find(x => x.EntityId == s.EntityId) is { IsChild: false, IsDowned: false, Visitor: false } rec
            && CivilianWeapon(rec, Settlers.AiTaskSettlerEat.ToolInHand(s)) != null).Length;
        int players = sapi.World.AllOnlinePlayers.Count(p => p.Entity is { Alive: true } pe
            && (p.WorldData?.CurrentGameMode ?? EnumGameMode.Survival) is EnumGameMode.Survival or EnumGameMode.Guest
            && pe.Pos.SquareDistanceTo(foe.Pos.XYZ) <= r * r);
        return settlers + players;
    }

    /// <summary>B1.0.3: a group-fight creature (a bear) with at least GroupFightMinFighters near it, so this settler fights.</summary>
    public bool GroupFightReady(Entity foe, Entity settler) =>
        Config.SettlersFightAsGroup && IsGroupFightFoe(foe) && GroupFighters(foe) >= Math.Max(1, Config.GroupFightMinFighters);

    /// <summary>Bears already announced, by entity id, so the colony event is written once per bear.</summary>
    readonly HashSet<long> groupFightAnnounced = new();

    /// <summary>
    /// B1.0.3 (Test World 11 bug 1, PlaguePhreak 8 Dec 04:02): a bear on colony land, or near one of its settlers, with enough
    /// fighters near: every armed adult settler within GroupFightRadius drops its work and fights it, before anyone is hurt.
    /// Runs on the colony tick (every 10 s).
    /// </summary>
    void TickGroupFights(Colony colony)
    {
        if (!Config.SettlersFightAsGroup || Config.GroupFightCodes is not { Length: > 0 } || !SupportAllies(colony)) return;
        double r = Math.Max(8, Config.GroupFightRadius);
        var bodies = colony.Citizens.Where(c => c.Alive).Select(c => (Rec: c, Body: sapi.World.GetEntityById(c.EntityId) as EntitySettler))
            .Where(x => x.Body is { Alive: true }).ToList();
        if (bodies.Count == 0) return;
        var foes = new Dictionary<long, Entity>();
        foreach (var (_, body) in bodies)
            foreach (var e in sapi.World.GetEntitiesAround(body!.Pos.XYZ, (float)r, 16, e => e.Alive && IsGroupFightFoe(e)))
                foes[e.EntityId] = e;
        if (foes.Count == 0) { groupFightAnnounced.Clear(); return; }
        long until = sapi.World.ElapsedMilliseconds + (long)(Math.Max(5, Config.FleeSeconds) * 1000);
        foreach (var foe in foes.Values)
        {
            // Only one on the colony's land, or close to a settler (within half the radius): a bear far off in the woods is left.
            bool near = InClaim(colony, foe.Pos.AsBlockPos) || bodies.Any(x => x.Body!.Pos.SquareDistanceTo(foe.Pos.XYZ) <= r * r / 4);
            if (!near || StormKeepsInside(colony, bodies[0].Body!) || GroupFighters(foe) < Math.Max(1, Config.GroupFightMinFighters)) continue;
            int called = 0;
            foreach (var (rec, body) in bodies)
            {
                if (body!.Pos.SquareDistanceTo(foe.Pos.XYZ) > r * r || FleeState(body) != null) continue;
                if (DownInCave(body.Pos.XYZ, foe)) continue;
                if (!FightsBack(colony, rec, body, helping: true)) continue;
                fleeing[body.EntityId] = (foe.EntityId, until, 0);
                called++;
            }
            if (called > 0 && groupFightAnnounced.Add(foe.EntityId))
            {
                Mod.Logger.Notification("[createacolony] [fight] {0}: {1} settler(s) gather to fight the {2} at {3}", colony.Name, called, foe.GetName(), foe.Pos.AsBlockPos.ToLocalPosition(sapi));
                LogEvent(colony, "event-group-fight", foe.GetName(), called.ToString());
            }
        }
        if (groupFightAnnounced.Count > 100) groupFightAnnounced.Clear();
    }

    /// <summary>Test 9 bug 14: a swarm of bees (the game's bee mob), by config BeeSwarmCodes.</summary>
    public bool IsBeeSwarm(Entity? e)
    {
        string code = e?.Code?.ToString() ?? "";
        return code.Length > 0 && Config.BeeSwarmCodes?.Any(p => Vintagestory.API.Util.WildcardUtil.Match(p, code)) == true;
    }

    /// <summary>The colony's Self Defence switch (Colony militia tab).</summary>
    public bool SelfDefence(Colony colony) => colony.SelfDefence ?? Config.FightBackWhenAttacked;

    /// <summary>The colony's Support allies switch (Colony militia tab).</summary>
    public bool SupportAllies(Colony colony) => colony.SupportAllies ?? Config.SupportAllies;

    /// <summary>
    /// True when a settler hurt by a creature fights it instead of running (AiTaskSettlerDefend): not a guard
    /// or a child, it carries a weapon, it is not badly hurt, and no guard is near enough to deal with it.
    /// helping is for a settler that came to help another (Support allies) rather than one that was hurt itself.
    /// </summary>
    public bool FightsBack(Colony colony, CitizenRecord citizen, EntityAgent settler, bool helping = false)
    {
        if (!(helping ? SupportAllies(colony) || MilitiaEngaged(colony, settler) : SelfDefence(colony))) return false;
        if (citizen.JobCode == Jobs.Guard || citizen.IsDowned || citizen.IsChild || citizen.Visitor) return false;
        // B1.0.5 (R3, PlaguePhreak 7 Dec): caught (the attacker kept up while it ran), an armed settler always fights back,
        // whatever its health or job. Creatures on NeverFightCodes are still never fought.
        bool caught = !helping && IsCornered(settler);
        if (BadlyHurt(settler) && !caught) return false;
        // Test 9.1 bug 29: in a storm only indoors. B1.0.5 (R1): that only stops a settler going to help; one that is hit fights back.
        if (helping && StormKeepsInside(colony, settler)) return false;
        // A Hunter keeps at it until under half its health (PlaguePhreak, 3 Dec), then runs. B1.0.5 (Test 10 bug 5): its own prey
        // it fights to the end.
        if (!caught && citizen.JobCode == Jobs.Hunter && Config.FreshStart && settler.GetBehavior<EntityBehaviorHealth>() is { } hhp
            && hhp.Health < hhp.MaxHealth * Config.HunterFleeBelowHealth && !(FleeingFrom(settler) is { } prey && IsOwnPrey(citizen, settler, prey))) return false;
        // A melee weapon, or a bow or sling with something to shoot (PlaguePhreak, 0.178.0: ranged is the last choice, see CivilianWeapon).
        if (CivilianWeapon(citizen, Settlers.AiTaskSettlerEat.ToolInHand(settler)) == null) return false;
        // Test 7 bug 7: one wolf or smaller; run from bears and packs. Hunters keep their own rules (HunterStandsGround).
        if (FleeingFrom(settler) is { } bees && IsBeeSwarm(bees)) return false;
        if (FleeingFrom(settler) is { } deadly && Config.SettlersNeverFightDeadly && (helping ? NeverFights(deadly, settler) : Deadly(deadly, settler))) return false;
        // B1.0.5 (Test 10 bug 6): alone and losing, it runs to the others and shouts for help (CallAllies) instead of fighting on.
        // Not a Hunter against its own prey (bug 5: fought to the end).
        if (!helping && !caught && FleeingFrom(settler) is { } strong && !(citizen.JobCode == Jobs.Hunter && IsOwnPrey(citizen, settler, strong))
            && LosingAlone(colony, citizen, settler, strong)) return false;
        // Test 9.1 bug 25: a helper or a settler caught while running fights whatever it is (bears and deadly ones aside);
        // a group of attackers no longer keeps the helpers away.
        bool together = helping && Config.SettlersFightAsGroup || IsCornered(settler);
        if (citizen.JobCode != Jobs.Hunter && !together && FleeingFrom(settler) is { } foe && TooStrongToFight(foe, settler)) return false;
        if (together && FleeingFrom(settler) is { } bear && !GroupFightReady(bear, settler) && Config.SelfDefenceRunFrom?.Any(p => Vintagestory.API.Util.WildcardUtil.Match(p, bear.Code?.ToString() ?? "")) == true) return false;
        // An armed hunter fights back whether a guard is near or not (0.209.6, PlaguePhreak).
        if (citizen.JobCode == Jobs.Hunter) return true;
        // Fresh start (0.214.0, PlaguePhreak): armed settlers fight back together, beside a guard too.
        if (Config.FreshStart && Config.FightBackWithGuards) return true;
        return !GuardNear(colony, settler.Pos.XYZ, Config.FightBackGuardRadius);
    }

    /// <summary>A worker carrying no weapon takes one from its hut's storage, to fight back with if attacked.</summary>
    public void TakeSpareWeapon(Colony colony, CitizenRecord citizen, IEnumerable<BlockEntityContainer> storage)
    {
        if (!Config.FightBackWhenAttacked || PackCount(citizen, IsWeapon) > 0) return;
        // A spear if there is one (PlaguePhreak, 0.178.0: settlers prefer spears), else any weapon.
        var list = storage.ToList();
        var weapon = TakeItems(list, s => IsWeapon(s) && s.Collectible.Tool == EnumTool.Spear, 1) ?? TakeItems(list, IsWeapon, 1);
        if (weapon != null) AddToPack(colony, citizen, weapon);
    }

    /// <summary>
    /// Where a hurt settler runs: home, or the guard it is safest to run to. Each choice costs its distance,
    /// three times as much when the way there leads towards the attacker or it ends next to it; a guard costs
    /// a quarter less, since it fights back. Home is the bed, else the work hut, else the Town Hall.
    /// </summary>
    public (Vec3d Spot, EntityAgent? Guard) FleeDestination(Colony colony, CitizenRecord citizen, EntityAgent settler, Entity attacker)
    {
        var here = settler.Pos.XYZ;
        var from = attacker.Pos.XYZ;
        // B1.0.5 (R4 + Test 10 bug 6, PlaguePhreak): too weak to fight it alone, or losing alone: to the nearest armed settler
        // (who was called to help), not home.
        bool badly = BadlyHurt(settler), storm = StormKeepsInside(colony, settler);
        bool never = Config.SettlersNeverFightDeadly && NeverFights(attacker, settler);
        bool weakAlone = !never && (Config.SettlersNeverFightDeadly && Deadly(attacker, settler) || LosingAlone(colony, citizen, settler, attacker));
        if (weakAlone && !badly && !storm && ArmedAllyToRunTo(colony, citizen, settler, attacker) is { } armedAlly)
            return (armedAlly.Pos.XYZ, armedAlly);
        // Test 9.1 bugs 29/30: badly hurt, in a storm, or from something deadly: straight inside a building.
        if (badly || storm || never || weakAlone)
            return (ShelterSpot(colony, citizen).ToVec3d().Add(0.5, 0, 0.5), null);
        BlockPos homePos = citizen.HomeBedPos ?? citizen.WorkplacePos ?? colony.TownHallPos;
        Vec3d best = homePos.ToVec3d().Add(0.5, 0, 0.5);
        double bestCost = FleeCost(here, from, best);
        EntityAgent? bestGuard = null;
        // Test 9.1 bug 25: toward people: the Town Hall is a choice too.
        var thSpot = colony.TownHallPos.ToVec3d().Add(0.5, 0, 0.5);
        if (FleeCost(here, from, thSpot) * 0.9 < bestCost)
        {
            bestCost = FleeCost(here, from, thSpot) * 0.9;
            best = thSpot;
        }

        double reach = Config.FleeGuardRadius;
        // Test 9 bug 8: alone against something too strong, it runs toward the others to group up.
        if (Config.SettlersFightAsGroup && !IsBeeSwarm(attacker))
        {
            foreach (var other in colony.Citizens)
            {
                if (other == citizen || !other.Alive || other.IsDowned || other.IsChild || other.JobCode == Jobs.Guard) continue;
                if (sapi.World.GetEntityById(other.EntityId) is not EntityAgent { Alive: true } ally || ally.EntityId == settler.EntityId) continue;
                if (ally.Pos.SquareDistanceTo(here) > reach * reach) continue;
                // Test 9.1 bug 25: toward the others, armed ones best.
                bool armed = CivilianWeapon(other, Settlers.AiTaskSettlerEat.ToolInHand(ally)) != null;
                double cost = FleeCost(here, from, ally.Pos.XYZ) * (armed ? 0.8 : 0.95);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = ally.Pos.XYZ;
                }
            }
        }
        foreach (var other in colony.Citizens)
        {
            if (!other.Alive || other.IsDowned || other.JobCode != Jobs.Guard) continue;
            if (sapi.World.GetEntityById(other.EntityId) is not EntityAgent { Alive: true } guard || GuardsRetreating.Contains(guard.EntityId)) continue;
            if (guard.Pos.SquareDistanceTo(here) > reach * reach) continue;
            double cost = FleeCost(here, from, guard.Pos.XYZ) * 0.75;
            if (cost < bestCost)
            {
                bestCost = cost;
                best = guard.Pos.XYZ;
                bestGuard = guard;
            }
        }
        return (best, bestGuard);
    }

    /// <summary>
    /// B1.0.5 (R4, Q2 yes): the armed adult settler or guard to run to, within twice CallForHelpRadius, by FleeCost (so not
    /// past the attacker). Null when there is none.
    /// </summary>
    EntityAgent? ArmedAllyToRunTo(Colony colony, CitizenRecord citizen, EntityAgent settler, Entity attacker)
    {
        double reach = Math.Max(Config.FleeGuardRadius, Config.CallForHelpRadius * 2);
        EntityAgent? best = null;
        double bestCost = double.MaxValue;
        foreach (var other in colony.Citizens)
        {
            if (other == citizen || !other.Alive || other.IsDowned || other.IsChild || other.Visitor) continue;
            if (sapi.World.GetEntityById(other.EntityId) is not EntityAgent { Alive: true } ally || ally.EntityId == settler.EntityId) continue;
            if (ally.Pos.SquareDistanceTo(settler.Pos.XYZ) > reach * reach || GuardsRetreating.Contains(ally.EntityId)) continue;
            if (other.JobCode != Jobs.Guard && CivilianWeapon(other, Settlers.AiTaskSettlerEat.ToolInHand(ally)) == null) continue;
            double cost = FleeCost(settler.Pos.XYZ, attacker.Pos.XYZ, ally.Pos.XYZ);
            if (cost < bestCost)
            {
                bestCost = cost;
                best = ally;
            }
        }
        return best;
    }

    static double FleeCost(Vec3d here, Vec3d attacker, Vec3d to)
    {
        double tx = to.X - here.X, tz = to.Z - here.Z;
        double ax = attacker.X - here.X, az = attacker.Z - here.Z;
        double toLen = Math.Sqrt(tx * tx + tz * tz), atLen = Math.Sqrt(ax * ax + az * az);
        double cost = to.DistanceTo(here);
        // Running past the attacker: it stands between here and there, roughly in the way.
        bool pastIt = toLen > 1 && atLen > 0.1 && atLen < toLen && (tx * ax + tz * az) / (toLen * atLen) > 0.6;
        bool endsBesideIt = to.SquareDistanceTo(attacker) < 4 * 4;
        return pastIt || endsBesideIt ? cost * 3 : cost;
    }

    /// <summary>A spot about this far straight away from the attacker where the settler can stand, or null.</summary>
    public Vec3d? RunAwaySpot(EntityAgent settler, Entity attacker, double distance)
    {
        double dx = settler.Pos.X - attacker.Pos.X, dz = settler.Pos.Z - attacker.Pos.Z;
        double len = Math.Sqrt(dx * dx + dz * dz);
        if (len < 0.1) { dx = 1; dz = 0; len = 1; }
        var ba = sapi.World.BlockAccessor;
        var column = new BlockPos((int)Math.Floor(settler.Pos.X + dx / len * distance), (int)settler.Pos.Y, (int)Math.Floor(settler.Pos.Z + dz / len * distance));
        if (ba.GetChunkAtBlockPos(column) == null) return null;
        // Out in the open the ground may rise or fall on the way: look on the surface there too.
        return FreeSpotNear(settler, column, 3) ?? FreeSpotNear(settler, new BlockPos(column.X, ba.GetTerrainMapheightAt(column) + 1, column.Z), 3);
    }
}
