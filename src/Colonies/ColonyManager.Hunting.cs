using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// The Hunter's Hut. Its hunter goes after animals around the hut with a spear (any weapon does), skins what
/// it kills with its knife (ColonyManager.HomeCooking.cs) and brings the meat, hides and the rest to the hut,
/// where couriers pick them up. It leaves monsters to the guards, and leaves alone animals bred in pens and
/// babies. A kill it leaves behind (it had no knife, or its hands were full) is marked as the colony's, so
/// settlers without a job skin it. The Allowed to collect tab says which animals it hunts.
/// </summary>
public partial class ColonyManager
{
    /// <summary>On a carcass: the colony whose hunter killed it.</summary>
    public const string HuntedByAttr = "createacolony:huntedBy";

    /// <summary>The key of an animal on the Allowed to collect tab: "animal-" and its entity code.</summary>
    public static string AnimalKey(Entity e) => "animal-" + e.Code.Path;

    /// <summary>Every animal a hunter could hunt: creatures with something to skin that are not monsters guards fight.</summary>
    List<CollectKind> AnimalKinds()
    {
        var kinds = new List<CollectKind>();
        foreach (var type in sapi.World.EntityTypes)
        {
            if (type?.Code == null || type.Server?.BehaviorsAsJsonObj?.Any(b => b["code"].AsString() == "harvestable") != true) continue;
            string path = type.Code.Path;
            if (Config.GuardTargets.Any(p => WildcardUtil.Match(p, path))) continue;
            if (path.StartsWith("player") || type.Code.Domain == "createacolony") continue;
            var item = sapi.World.GetItem(new AssetLocation(type.Code.Domain, "creature-" + path));
            var sample = item != null ? new ItemStack(item) : new ItemStack(sapi.World.GetItem(new AssetLocation("game:hide-raw-small")) ?? sapi.World.GetItem(new AssetLocation("game:stick")));
            if (sample.Collectible == null) continue;
            kinds.Add(new CollectKind("animal-" + path, sample));
        }
        return kinds.OrderBy(k => k.Key).ToList();
    }

    /// <summary>True for a living animal this hut's hunter may hunt.</summary>
    public bool IsPrey(Colony colony, Building hut, Entity e)
    {
        if (!e.Alive || e is not EntityAgent || e is EntityPlayer || e is Settlers.EntitySettler) return false;
        if (e.GetBehavior<EntityBehaviorHarvestable>() == null || IsThreat(e)) return false;
        if (IsSnake(e) || IsLivingDead(e)) return false; // 0.224.0 (D4): snakes are kept away from, not hunted
        if (!MayCollect(hut, AnimalKey(e))) return false;
        // Bred by players (generation 1 and up), tamed, or still a baby.
        if (Config.HunterSparesLivestock && IsLivestock(e)) return false;
        // Animals inside the colony's buildings are someone's livestock.
        return ZoneAt(colony, e.Pos.AsBlockPos) == null;
    }

    /// <summary>The nearest animal in the hut's work area (or within range, on a far trip) to hunt, or null.</summary>
    public Entity? FindPrey(Colony colony, Building hut, Vec3d from, System.Func<long, bool> skip, int range = 0)
    {
        int r = range > 0 ? range : GatherRadius(hut);
        var center = hut.HutPos.ToVec3d().Add(0.5, 0, 0.5);
        // 0.218.0 (bug 49): while feathers are asked for, birds come first.
        bool birdsFirst = Config.HunterSuppliesFeathers && FeathersWanted(colony);
        return sapi.World.GetEntitiesAround(from, Math.Min(r, 48), 16, e => !skip(e.EntityId) && IsPrey(colony, hut, e) && !DownInCave(from, e))
            .Where(e => e.Pos.HorDistanceTo(center) <= r)
            .OrderBy(e => birdsFirst && IsBird(e) ? 0 : 1)
            .ThenBy(e => e.Pos.SquareDistanceTo(from))
            .FirstOrDefault();
    }

    /// <summary>
    /// Bug 68 (0.218.0): the other is down in a cave (roofed over, and below the settler): fights and hunts don't
    /// follow it there. A settler already underground with it is not held back.
    /// </summary>
    public bool DownInCave(Vec3d from, Entity other)
    {
        if (!Config.NoFightsIntoCaves) return false;
        var at = other.Pos.AsBlockPos;
        if (other.Pos.Y > from.Y - 2 || !RoofedByGround(at)) return false;
        var me = new BlockPos((int)Math.Floor(from.X), (int)Math.Floor(from.Y), (int)Math.Floor(from.Z), at.dimension);
        return !RoofedByGround(me);
    }

    /// <summary>
    /// 0.218.2 (double-check of bug 68): true when rock or earth is overhead, not only leaves. The rain map alone
    /// counted an animal under trees below a hill as "in a cave", so hunters left it alone in woods.
    /// </summary>
    public bool RoofedByGround(BlockPos pos)
    {
        var ba = sapi.World.BlockAccessor;
        int top = Math.Min(ba.GetRainMapHeightAt(pos), pos.Y + 48);
        if (top <= pos.Y + 2) return false;
        var p = pos.Copy();
        for (int y = pos.Y + 2; y <= top; y++)
        {
            p.Y = y;
            var block = ba.GetBlock(p);
            if ((block.BlockMaterial is EnumBlockMaterial.Stone or EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel
                or EnumBlockMaterial.Sand or EnumBlockMaterial.Ore) && block.SideSolid[BlockFacing.UP.Index]) return true;
        }
        return false;
    }

    static readonly string[] BirdWords = { "chicken", "pheasant", "fowl", "duck", "goose", "turkey", "bird", "grouse", "quail" };

    /// <summary>0.218.0 (bug 49): an animal that gives feathers.</summary>
    public static bool IsBird(Entity e) => e.Code?.Path is { } path && BirdWords.Any(w => path.Contains(w));

    public static bool IsFeather(ItemStack? stack) => stack?.Collectible?.Code?.Path is { } path && path.StartsWith("feather");

    /// <summary>0.218.0 (bug 49): some hut has an open request that a feather fills.</summary>
    public bool FeathersWanted(Colony colony)
    {
        var sample = sapi.World.GetItem(new AssetLocation("game:feather"));
        if (sample == null) return false;
        var stack = new ItemStack(sample);
        return colony.Requests.Any(r => r.Remaining > 0 && ParseToolCode(r.ItemCode) == null && Matcher(r.ItemCode)(stack));
    }

    /// <summary>0.218.0 (bug 49): the nearest loose feather on land the colony works, while feathers are asked for.</summary>
    public Entity? LooseFeatherNear(Colony colony, EntityAgent hunter, float radius, HashSet<long> skip)
    {
        if (!Config.HunterSuppliesFeathers || !FeathersWanted(colony)) return null;
        return sapi.World.GetEntitiesAround(hunter.Pos.XYZ, radius, 8, e => e.Alive && !skip.Contains(e.EntityId)
                && e is EntityItem item && IsFeather(item.Itemstack) && CanWorkAt(colony, e.Pos.AsBlockPos))
            .OrderBy(e => e.Pos.SquareDistanceTo(hunter.Pos.XYZ)).FirstOrDefault();
    }

    /// <summary>
    /// A predator in the hut's work area (a bear, a wolf, a hyena: anything guards fight). Hunters leave those to the
    /// guards (PlaguePhreak, 0.202.0), and their status says so.
    /// </summary>
    public Entity? PredatorLeftToGuards(Building hut, Vec3d from)
    {
        int r = GatherRadius(hut);
        var center = hut.HutPos.ToVec3d().Add(0.5, 0, 0.5);
        return sapi.World.GetEntitiesAround(from, Math.Min(r, 48), 16, e => IsThreat(e) && e is not Settlers.EntityBandit && RaidOf(e) == null)
            .Where(e => e.Pos.HorDistanceTo(center) <= r)
            .OrderBy(e => e.Pos.SquareDistanceTo(from))
            .FirstOrDefault();
    }

    /// <summary>0.217.0 (bug 57): within HunterDefendRadius of any of the colony's buildings.</summary>
    public bool NearHome(Colony colony, Vec3d spot)
    {
        double r = Math.Max(8, Config.HunterDefendRadius);
        return colony.Buildings.Any(b => !b.Removing && Sq(b.HutPos.X + 0.5 - spot.X) + Sq(b.HutPos.Z + 0.5 - spot.Z) <= r * r);
    }

    /// <summary>0.217.0 (bug 57): a guard who can answer: alive, on its feet, and within 128 blocks of the threat.</summary>
    public bool GuardCanCome(Colony colony, Entity threat) => colony.Citizens.Any(c => c.Alive && !c.IsDowned && c.JobCode == Jobs.Guard
        && sapi.World.GetEntityById(c.EntityId) is { Alive: true } body && body.Pos.DistanceTo(threat.Pos) <= 128);

    readonly Dictionary<long, long> monsterWarnedMs = new();

    /// <summary>0.217.0 (bug 57): a hunter who can't fight it tells the colony about a monster near home, once every few minutes for each.</summary>
    public void WarnOfMonster(Colony colony, CitizenRecord hunter, Entity threat)
    {
        long now = sapi.World.ElapsedMilliseconds;
        if (monsterWarnedMs.TryGetValue(threat.EntityId, out long at) && now - at < 300_000) return;
        if (monsterWarnedMs.Count > 200) monsterWarnedMs.Clear();
        monsterWarnedMs[threat.EntityId] = now;
        LogEvent(colony, "event-hunter-warns", hunter.Name, threat.GetName(), NearestPlaceName(colony, threat.Pos.AsBlockPos));
        Diary(hunter, $"warned of the {threat.GetName()} near home and keeps away from it");
    }

    /// <summary>0.217.0 (bug 57): a spot within 16 blocks of a monster near home that no guard can come for. Hunters keep away.</summary>
    public bool NearUnguardedThreat(Colony colony, Vec3d spot) =>
        sapi.World.GetEntitiesAround(spot, 16, 8, e => IsThreat(e) && e is not Settlers.EntityBandit && RaidOf(e) == null).Any(e => !GuardCanCome(colony, e));

    /// <summary>
    /// 0.210.0 (PlaguePhreak, 4 Dec): a dangerous animal (wolf, hyena, bear) on the colony's land that the hunters and guards
    /// take on together, or null. Only with enough fighters near: GroupHuntSize for most, GroupHuntBearSize for a
    /// bear. With fewer they keep away from it, as before.
    /// </summary>
    public Entity? GroupHuntTarget(Colony colony, Vec3d from)
    {
        if (Config.GroupHuntSize <= 0) return null;
        var target = sapi.World.GetEntitiesAround(from, 64, 16, e => e.Alive && IsThreat(e) && e is not Settlers.EntityBandit && RaidOf(e) == null
                && e.GetBehavior<EntityBehaviorHarvestable>() != null && InClaim(colony, e.Pos.AsBlockPos))
            .OrderBy(e => e.Pos.SquareDistanceTo(from)).FirstOrDefault();
        if (target == null) return null;
        int need = target.Code.Path.StartsWith("bear") ? Config.GroupHuntBearSize : Config.GroupHuntSize;
        int fighters = colony.Citizens.Count(c => c.Alive && !c.IsDowned && c.JobCode is Jobs.Hunter or Jobs.Guard
            && sapi.World.GetEntityById(c.EntityId) is { Alive: true } body && body.Pos.DistanceTo(target.Pos) <= 96);
        return fighters >= need ? target : null;
    }

    /// <summary>A carcass this hut's hunter killed that still has things on it, nearest first.</summary>
    /// <remarks>
    /// Since 0.209.0 (PlaguePhreak): any dead animal in the hut's work area too, whoever killed it (settlers fighting back,
    /// guards, the player), once it has lain for HunterLeavesKillsSeconds and no other settler is on its way to it.
    /// </remarks>
    /// <summary>Dead animals no hunter can get to (bug 38), by entity id; an id goes once the body rots away.</summary>
    readonly HashSet<long> lostCarcasses = new();

    public void LoseCarcass(Entity body)
    {
        if (lostCarcasses.Count > 200) lostCarcasses.RemoveWhere(id => sapi.World.GetEntityById(id) == null);
        if (lostCarcasses.Add(body.EntityId)) Mod.Logger.Notification("[hunting] dead {0} at {1} has no way to it; left until it rots", body.Code?.Path, body.Pos.AsBlockPos.ToLocalPosition(sapi));
    }

    public bool IsLostCarcass(long id) => lostCarcasses.Contains(id);

    /// <summary>
    /// Bug 61 (0.217.4): a dead animal down a hole or in a cave (HunterCarcassDepth blocks or more under the ground
    /// above it, while the hunter is up top) is left for good, with one log line, before any walk to it.
    /// </summary>
    bool BuriedCarcass(Entity body, Vec3d hunterAt)
    {
        int depth = Config.HunterCarcassDepth;
        if (depth <= 0 || body.Alive) return false;
        var at = body.Pos.AsBlockPos;
        int ground = sapi.World.BlockAccessor.GetTerrainMapheightAt(at);
        if (ground - at.Y < depth || Math.Abs(hunterAt.Y - body.Pos.Y) < depth) return false;
        LoseCarcass(body);
        return true;
    }

    public Entity? HunterCarcass(Colony colony, Building hut, Vec3d from, System.Func<long, bool> skip, long hunterId = 0)
    {
        long now = sapi.World.ElapsedMilliseconds;
        int r = GatherRadius(hut);
        var center = hut.HutPos.ToVec3d().Add(0.5, 0, 0.5);
        if (carcassSeen.Count > 500) carcassSeen.Clear();
        bool Mine(Entity e)
        {
            if (e.WatchedAttributes.GetString(HuntedByAttr) == colony.ColonyId) return true;
            if (!Config.HunterSkinsAnyKill || e.Pos.HorDistanceTo(center) > r || !CanWorkAt(colony, e.Pos.AsBlockPos)) return false;
            if (BuriedCarcass(e, from)) return false;
            if (carcassClaims.TryGetValue(e.EntityId, out var c) && c.By != hunterId && c.Until >= now) return false;
            // 0.209.8 (PlaguePhreak): dead animals come first, with no wait, before they rot. A wait can still be set.
            if (Config.HunterLeavesKillsSeconds <= 0) return true;
            if (!carcassSeen.TryGetValue(e.EntityId, out long since)) carcassSeen[e.EntityId] = since = now;
            return now - since >= Config.HunterLeavesKillsSeconds * 1000L;
        }
        return sapi.World.GetEntitiesAround(from, 60, 16, e => !skip(e.EntityId) && Skinnable(e) && Mine(e))
            .OrderBy(e => e.Pos.SquareDistanceTo(from))
            .FirstOrDefault();
    }

    /// <summary>
    /// For the report (0.209.8): every dead animal within 60 blocks of the hunter, and whether it is the hunter's
    /// to take or why not.
    /// </summary>
    public List<string> CarcassLines(Colony colony, Building hut, Entity hunter)
    {
        var lines = new List<string>();
        long now = sapi.World.ElapsedMilliseconds;
        int r = GatherRadius(hut);
        var center = hut.HutPos.ToVec3d().Add(0.5, 0, 0.5);
        foreach (var e in sapi.World.GetEntitiesAround(hunter.Pos.XYZ, 60, 16, e => !e.Alive && e is EntityAgent && e is not EntityPlayer && e is not Settlers.EntitySettler && e.GetBehavior<EntityBehaviorHarvestable>() != null)
            .OrderBy(e => e.Pos.SquareDistanceTo(hunter.Pos.XYZ)))
        {
            string why;
            if (!Skinnable(e)) why = "already skinned, nothing left on it";
            else if (e.WatchedAttributes.GetString(HuntedByAttr) == colony.ColonyId) why = "the colony's kill, to be skinned";
            else if (!Config.HunterSkinsAnyKill) why = "left: not a hunter's kill (HunterSkinsAnyKill is off)";
            else if (e.Pos.HorDistanceTo(center) > r) why = $"left: outside the hut's work area ({(int)e.Pos.HorDistanceTo(center)} of {r} blocks)";
            else if (!CanWorkAt(colony, e.Pos.AsBlockPos)) why = "left: on land claimed by someone else";
            else if (carcassClaims.TryGetValue(e.EntityId, out var c) && c.By != hunter.EntityId && c.Until >= now) why = "left: another settler is on its way to it";
            else why = "to be skinned";
            lines.Add($"{e.GetName()} at {e.Pos.AsBlockPos.ToLocalPosition(sapi)}, {(int)e.Pos.DistanceTo(hunter.Pos.XYZ)} blocks away: {why}");
        }
        return lines;
    }

    HashSet<int>? boneCarcassIds;

    /// <summary>The blocks the game leaves where a dead animal rotted or was skinned (each animal's "decayedBlock").</summary>
    HashSet<int> BoneCarcassIds()
    {
        if (boneCarcassIds != null) return boneCarcassIds;
        var ids = new HashSet<int>();
        foreach (var type in sapi.World.EntityTypes)
        {
            var behaviors = type?.Server?.BehaviorsAsJsonObj;
            if (behaviors == null) continue;
            foreach (var b in behaviors)
            {
                if (b["code"].AsString() != "deaddecay" || b["decayedBlock"].AsString() is not { } code) continue;
                if (sapi.World.GetBlock(new AssetLocation(code)) is { Id: > 0 } block) ids.Add(block.Id);
            }
        }
        return boneCarcassIds = ids;
    }

    /// <summary>
    /// The nearest carcass block (bones) within 16 blocks that lies in the hut's work area, for the hunter to break
    /// (0.209.10, PlaguePhreak). Not inside the colony's buildings, where one may be kept on purpose.
    /// </summary>
    public BlockPos? BoneCarcassNear(Colony colony, Building hut, Vec3d from, System.Func<BlockPos, bool> skip)
    {
        var ids = BoneCarcassIds();
        if (ids.Count == 0) return null;
        var ba = sapi.World.BlockAccessor;
        int r = GatherRadius(hut);
        var center = hut.HutPos.ToVec3d().Add(0.5, 0, 0.5);
        var at = from.AsBlockPos;
        BlockPos? best = null;
        double bestDist = double.MaxValue;
        var p = new BlockPos(at.dimension);
        for (int dx = -16; dx <= 16; dx++)
        for (int dz = -16; dz <= 16; dz++)
        for (int dy = -4; dy <= 4; dy++)
        {
            p.Set(at.X + dx, at.Y + dy, at.Z + dz);
            if (!ids.Contains(ba.GetBlock(p).Id)) continue;
            double d = dx * dx + dy * dy + dz * dz;
            // Bug 61: bones down a hole or in a cave are left too.
            if (Config.HunterCarcassDepth > 0 && ba.GetTerrainMapheightAt(p) - p.Y >= Config.HunterCarcassDepth && Math.Abs(from.Y - p.Y) >= Config.HunterCarcassDepth) continue;
            if (d >= bestDist || skip(p) || Math.Sqrt((p.X + 0.5 - center.X) * (p.X + 0.5 - center.X) + (p.Z + 0.5 - center.Z) * (p.Z + 0.5 - center.Z)) > r || !CanWorkAt(colony, p) || ZoneAt(colony, p) != null) continue;
            bestDist = d;
            best = p.Copy();
        }
        return best;
    }

    /// <summary>Breaks a carcass block and puts the bones in the settler's pack. Returns what was taken.</summary>
    public string? BreakBoneCarcass(Colony colony, CitizenRecord citizen, BlockPos pos)
    {
        var ba = sapi.World.BlockAccessor;
        var block = ba.GetBlock(pos);
        if (!BoneCarcassIds().Contains(block.Id)) return null;
        var bones = DropsOf(block, pos);
        ba.SetBlock(0, pos);
        ba.MarkBlockDirty(pos);
        sapi.World.PlaySoundAt(new AssetLocation("sounds/block/dirt"), pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5, null, true, 16);
        // Bug 207: a drop of nothing read "0x Bone" in the diary.
        bones = bones.Where(b => b != null && b.StackSize > 0).ToArray();
        string list = bones.Length == 0 ? "nothing" : StackList(bones);
        foreach (var bone in bones)
        {
            AddToPack(colony, citizen, bone, false);
            if (bone.StackSize > 0) sapi.World.SpawnItemEntity(bone, pos.ToVec3d().Add(0.5, 0.3, 0.5));
        }
        Tally(citizen, "carcasses broken for bones");
        Diary(citizen, "broke a carcass for " + list);
        return list;
    }

    /// <summary>When (world ms) the hunters first saw each dead animal that was not their own kill.</summary>
    readonly Dictionary<long, long> carcassSeen = new();

    /// <summary>A hunter strikes an animal; returns true when it died.</summary>
    public bool HunterStrike(Colony colony, CitizenRecord citizen, Building hut, EntityAgent hunter, Entity prey)
    {
        var hand = hunter.RightHandItemSlot;
        var weapon = hand?.Itemstack is { } held && IsWeapon(held) ? held : null;
        float damage = weapon != null ? WeaponDamage(weapon) : Config.GuardFistDamage;
        damage *= ClampEffect(1f + 0.03f * UsableLevel(colony, citizen, "hunting") + 0.03f * UsableLevel(colony, citizen, Strength));
        damage += TraitAdd(citizen, "damageAdd");
        this.SafeHit(prey, new DamageSource
        {
            Source = EnumDamageSource.Entity,
            SourceEntity = hunter,
            CauseEntity = hunter,
            Type = weapon != null ? EnumDamageType.PiercingAttack : EnumDamageType.BluntAttack,
            DamageTier = weapon?.Collectible.ToolTier ?? 0
        }, damage);
        if (weapon != null && hand != null) WearTool(hunter, hand);
        if (prey.Alive) return false;
        prey.WatchedAttributes.SetString(HuntedByAttr, colony.ColonyId);
        AddStat(hut, "kill:" + prey.Code.Path);
        return true;
    }

    /// <summary>The Hunter's Hut window line.</summary>
    string HunterInfo(Building hut) => Lang.Get("createacolony:hunter-progress", hut.StatTotals.Where(s => s.Key.StartsWith("kill:")).Sum(s => s.Value));
}
