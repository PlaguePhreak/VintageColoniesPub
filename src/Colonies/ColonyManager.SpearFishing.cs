using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// Spear fishing (0.216.0, design approved by PlaguePhreak 13:42 with all six picks): a Hunter with nothing to hunt on land,
/// or while food is low, throws a real spear at fish in shallow water near a bank, as a player does. The spear can
/// miss; it is waded for and picked up again. Only fish up to SpearFishMaxHealth (pike size), only while it carries a
/// second spear or blade to fight with, and never in water a Fisher works. The game's own fish despawn rule stays.
/// </summary>
public partial class ColonyManager
{
    /// <summary>A spear the game lets a player throw (it names the entity it flies as).</summary>
    public static bool IsThrowingSpear(ItemStack? s) => s?.Collectible is ItemSpear && s.Collectible.Attributes?["spearEntityCode"].AsString(null) != null;

    /// <summary>A freshwater (or any) fish swimming about.</summary>
    static bool IsFish(Entity e) => e.Code?.Path.StartsWith("fish") == true;

    static float MaxHealthOf(Entity e) => e.GetBehavior<EntityBehaviorHealth>()?.MaxHealth ?? 0f;

    /// <summary>
    /// The fish to spear nearest the hunter: alive, small enough, in water at most SpearFishMaxDepth deep, a dry bank
    /// within SpearFishBankReach, inside the hut's work area, and not near a staffed Fisher's Hut. Null when none.
    /// </summary>
    public Entity? FishToSpear(Colony colony, Building hut, EntityAgent hunter, System.Func<long, bool> skip, System.Func<BlockPos, bool> unreachable)
    {
        if (!Config.HunterSpearFishing) return null;
        int radius = Math.Max(8, GatherRadius(hut));
        var fishers = colony.Buildings.Where(b => b.Type == BuildingTypes.Fisher && !b.Removing && WorkersAt(colony, b).Count > 0).Select(b => b.HutPos).ToList();
        var ba = sapi.World.BlockAccessor;
        var found = sapi.World.GetEntitiesAround(hut.HutPos.ToVec3d(), radius, 24, e => e.Alive && IsFish(e));
        foreach (var fish in found.OrderBy(f => f.Pos.SquareDistanceTo(hunter.Pos.XYZ)))
        {
            if (skip(fish.EntityId)) continue;
            if (MaxHealthOf(fish) > Config.SpearFishMaxHealth) continue;
            var at = fish.Pos.AsBlockPos;
            if (fishers.Any(p => p.DistanceTo(at) <= Config.SpearFishFisherKeepAway)) continue;
            if (WaterDepth(ba, at) > Config.SpearFishMaxDepth) continue;
            if (BankNear(hunter, at) is not { } bank || unreachable(bank)) continue;
            return fish;
        }
        return null;
    }

    /// <summary>How deep the water is at the spot, counting down from the top of the water.</summary>
    static int WaterDepth(IBlockAccessor ba, BlockPos at)
    {
        var p = at.Copy();
        while (ba.GetBlock(p.UpCopy(), BlockLayersAccess.Fluid).IsLiquid()) p.Up();
        int depth = 0;
        while (depth < 12 && ba.GetBlock(p, BlockLayersAccess.Fluid).IsLiquid())
        {
            depth++;
            p.Down();
        }
        return depth;
    }

    /// <summary>A dry spot to stand on within SpearFishBankReach of the fish: where the hunter throws from.</summary>
    public BlockPos? BankNear(EntityAgent hunter, BlockPos fish)
    {
        var spot = FreeSpotNear(hunter, fish, Math.Max(2, Config.SpearFishBankReach), minRadius: 1);
        if (spot == null) return null;
        var feet = spot.AsBlockPos;
        return sapi.World.BlockAccessor.GetBlock(feet, BlockLayersAccess.Fluid).IsLiquid() ? null : feet;
    }

    /// <summary>
    /// Throws a spear at the fish, as ItemSpear does for a player: the spear flies on an arc to where the fish is going,
    /// off by a little, and lands (or sticks) where it can be picked up. It throws the poorest throwing spear it
    /// carries, never its only weapon. False when it threw nothing.
    /// </summary>
    public bool ThrowSpear(Colony colony, CitizenRecord citizen, EntityAgent shooter, ItemSlot hand, Entity target)
    {
        var all = new[] { hand.Itemstack }.Concat(CarriedItems(citizen)).OfType<ItemStack>().ToList();
        if (all.Count(s => IsWeapon(s) && !IsKnife(s)) < 2) return false;
        var pick = all.Where(IsThrowingSpear).OrderBy(WeaponScore).FirstOrDefault();
        if (pick == null) return false;
        ItemStack? spear;
        if (hand.Itemstack != null && ReferenceEquals(hand.Itemstack, pick)) { spear = hand.TakeOut(1); hand.MarkDirty(); }
        else spear = TakeFromPack(colony, citizen, s => s.Collectible.Code.Equals(pick.Collectible.Code), 1);
        if (spear == null) return false;
        var type = sapi.World.GetEntityType(new AssetLocation(spear.Collectible.Attributes["spearEntityCode"].AsString()));
        if (type == null || sapi.World.ClassRegistry.CreateEntity(type) is not { } thrown || thrown is not IProjectile projectile)
        {
            AddToPack(colony, citizen, spear, false);
            return false;
        }
        projectile.FiredBy = shooter;
        projectile.Damage = (spear.Collectible.Attributes?["damage"].AsFloat(1.5f) ?? 1.5f) * DamageFactor(colony, citizen);
        projectile.DamageTier = spear.Collectible.Attributes?["damageTier"].AsInt(0) ?? 0;
        projectile.ProjectileStack = spear;
        projectile.DropOnImpactChance = 1.1f;
        projectile.DamageStackOnImpact = true;
        projectile.Weight = 0.3f;

        var from = Eye(shooter);
        var to = Body(target);
        double speed = 0.65, gravity = GlobalConstants.GravityPerSecond / 60.0;
        var velocity = AimArc(from, to, speed, gravity);
        double spread = Config.RangedSpreadDegrees * 1.5 / Math.Max(0.5, SwingFactor(colony, citizen)) * GameMath.DEG2RAD;
        var rand = sapi.World.Rand;
        double yaw = Math.Atan2(velocity.X, velocity.Z) + (rand.NextDouble() + rand.NextDouble() - 1) * spread;
        double flat = Math.Sqrt(velocity.X * velocity.X + velocity.Z * velocity.Z);
        double pitch = Math.Atan2(velocity.Y, flat) + (rand.NextDouble() + rand.NextDouble() - 1) * spread;
        double length = velocity.Length();
        velocity = new Vec3d(Math.Sin(yaw) * Math.Cos(pitch) * length, Math.Sin(pitch) * length, Math.Cos(yaw) * Math.Cos(pitch) * length);
        shooter.Pos.Yaw = (float)Math.Atan2(to.X - shooter.Pos.X, to.Z - shooter.Pos.Z);
        thrown.Pos.SetFrom(shooter.Pos);
        thrown.Pos.SetPos(from.AddCopy(velocity.Clone().Normalize() * 0.5));
        thrown.Pos.Motion.Set(velocity);
        thrown.World = sapi.World;
        projectile.PreInitialize();
        sapi.World.SpawnPriorityEntity(thrown);
        sapi.World.PlaySoundAt(new AssetLocation("sounds/player/throw"), shooter, null, false, 8f, 1f);
        shooter.StartAnimation("throw");
        return true;
    }

    /// <summary>A spear this hunter threw that lies (or sticks) somewhere within radius, or null.</summary>
    public Entity? OwnSpearNear(EntityAgent hunter, float radius) =>
        sapi.World.GetEntitiesAround(hunter.Pos.XYZ, radius, 12, e => e.Alive && e is EntityProjectileBase shot && shot.ProjectileStack?.Collectible is ItemSpear
            && (shot.FiredBy?.EntityId ?? shot.WatchedAttributes.GetLong("firedBy")) == hunter.EntityId)
        .OrderBy(e => e.Pos.SquareDistanceTo(hunter.Pos.XYZ)).FirstOrDefault();

    /// <summary>Fish lying loose (a speared fish's drops) within radius of a spot, or null.</summary>
    public Entity? LooseFishNear(Vec3d at, float radius) =>
        sapi.World.GetEntitiesAround(at, radius, 8, e => e.Alive && e is EntityItem item && item.Itemstack?.Collectible.Code.Path.StartsWith("fish") == true)
        .OrderBy(e => e.Pos.SquareDistanceTo(at)).FirstOrDefault();

    /// <summary>Picks up a loose item into the pack. False when there was nothing to take.</summary>
    public bool PickUpLoose(Colony colony, CitizenRecord citizen, EntityAgent by, Entity loose)
    {
        if (!loose.Alive || loose is not EntityItem item || item.Itemstack == null) return false;
        var stack = item.Itemstack.Clone();
        loose.Die(EnumDespawnReason.PickedUp);
        AddToPack(colony, citizen, stack, false);
        if (stack.StackSize > 0) sapi.World.SpawnItemEntity(stack, by.Pos.XYZ);
        return true;
    }
}
