using System;
using System.Collections.Generic;
using System.Linq;
using CreateAColony.Settlers;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// Bug 68 (0.218.0, approved 08:28): a settler stuck underground for DigOutAfterHours digs a stair up to the
/// surface, as a player would: two steps every colony tick, towards home, through soil and stone, never through
/// liquids, block entities or the colony's buildings. What it digs goes into its pack (or drops if the pack is full).
/// </summary>
public partial class ColonyManager
{
    readonly Dictionary<int, double> trappedSince = new();
    readonly HashSet<int> diggingOut = new();

    /// <summary>True when the settler is digging (or just dug) its way up this tick; the lost-settler checks skip it.</summary>
    bool DigOutIfTrapped(Colony colony, CitizenRecord citizen, EntitySettler entity, double nowDays)
    {
        if (Config.DigOutAfterHours <= 0 || citizen.JobCode == Jobs.Miner)
        {
            trappedSince.Remove(citizen.CitizenId);
            return false;
        }
        var ba = sapi.World.BlockAccessor;
        var at = entity.Pos.AsBlockPos;
        // 0.218.2: earth or rock overhead, not tree tops (RoofedByGround); under trees nobody digs.
        bool underground = RoofedByGround(at);
        bool stuck = entity.GetBehavior<EntityBehaviorColonyCitizen>()?.Willpower.Reason is { } reason && reason != StuckReason.None
            || WorkerStatus.GetValueOrDefault(citizen.CitizenId) == "unreachable";
        if (!underground || !stuck && !diggingOut.Contains(citizen.CitizenId))
        {
            trappedSince.Remove(citizen.CitizenId);
            diggingOut.Remove(citizen.CitizenId);
            return false;
        }
        if (!trappedSince.TryGetValue(citizen.CitizenId, out double since))
        {
            trappedSince[citizen.CitizenId] = nowDays;
            return false;
        }
        if ((nowDays - since) * 24 < Config.DigOutAfterHours) return false;

        if (diggingOut.Add(citizen.CitizenId))
        {
            Diary(citizen, "stuck underground: digs a stair up to the surface");
            Mod.Logger.Notification("[createacolony] [digout] {0} is stuck underground at {1}: digging a stair up", citizen.Name, at.ToLocalPosition(sapi));
        }
        var home = (citizen.HomeBedPos ?? colony.TownHallPos).ToVec3d();
        for (int i = 0; i < 2; i++)
        {
            at = entity.Pos.AsBlockPos;
            if (!RoofedByGround(at))
            {
                trappedSince.Remove(citizen.CitizenId);
                diggingOut.Remove(citizen.CitizenId);
                Diary(citizen, "dug its way up to the surface");
                entity.GetBehavior<EntityBehaviorTaskAI>()?.TaskManager?.StopTasks();
                return true;
            }
            if (!DigStep(colony, citizen, entity, at, home))
            {
                // Nowhere to dig (water, a building): the old rescue takes over.
                trappedSince.Remove(citizen.CitizenId);
                diggingOut.Remove(citizen.CitizenId);
                return false;
            }
        }
        return true;
    }

    /// <summary>One step of the stair: clears head room here and two blocks ahead one up, then steps up onto it.</summary>
    bool DigStep(Colony colony, CitizenRecord citizen, EntitySettler entity, BlockPos at, Vec3d home)
    {
        var ba = sapi.World.BlockAccessor;
        var faces = BlockFacing.HORIZONTALS
            .OrderBy(f => new Vec3d(at.X + 0.5 + f.Normali.X, at.Y, at.Z + 0.5 + f.Normali.Z).HorizontalSquareDistanceTo(home.X, home.Z))
            .ToList();
        foreach (var face in faces)
        {
            var ahead = at.AddCopy(face);
            var cells = new[] { at.UpCopy(2), ahead.UpCopy(1), ahead.UpCopy(2) };
            var floor = ahead.Copy();
            if (!cells.All(c => Diggable(colony, c)) || ba.GetBlock(floor).GetCollisionBoxes(ba, floor) is not { Length: > 0 }) continue;
            // Nothing liquid next to what is opened up.
            if (cells.Any(c => BlockFacing.ALLFACES.Any(f => ba.GetBlock(c.AddCopy(f), BlockLayersAccess.Fluid).IsLiquid()))) continue;
            foreach (var c in cells)
            {
                var block = ba.GetBlock(c);
                if (block.Id == 0) continue;
                var drops = DropsOf(block, c);
                BreakQuietly(c);
                foreach (var d in drops)
                {
                    AddToPack(colony, citizen, d, false);
                    if (d.StackSize > 0) sapi.World.SpawnItemEntity(d, entity.Pos.XYZ);
                }
                if (block.Sounds?.Break != null) sapi.World.PlaySoundAt(block.Sounds.Break, c, 0);
            }
            entity.TeleportToDouble(ahead.X + 0.5, ahead.Y + 1, ahead.Z + 0.5);
            return true;
        }
        return false;
    }

    bool Diggable(Colony colony, BlockPos pos)
    {
        var ba = sapi.World.BlockAccessor;
        var block = ba.GetBlock(pos);
        if (block.Id == 0) return true;
        if (block.IsLiquid() || ba.GetBlockEntity(pos) != null) return false;
        if (block.BlockMaterial is EnumBlockMaterial.Metal or EnumBlockMaterial.Mantle) return false;
        if (NearBuilding(colony, pos)) return false;
        return block.Resistance < 20;
    }
}
