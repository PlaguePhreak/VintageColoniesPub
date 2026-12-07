using System;
using System.Collections.Generic;
using Vintagestory.API.MathTools;

namespace CreateAColony.Colonies;

/// <summary>
/// Bug 73 (0.218.0, approved 07:33): the Explorer was teleported home at bedtime from deep in a cave, and the cave
/// was then banned for 3 days. Now an Explorer out exploring (on land or in a cave) ignores bedtime. After 3 to 7
/// nights awake (more with a better Exploring skill) it goes home and rests a whole day; a tired Explorer walks a
/// little slower. Not saved: a reload starts the count again.
/// </summary>
public partial class ColonyManager
{
    sealed class ExplorerNight
    {
        public int Nights;
        public long LastNightKey = long.MinValue;
        public double RestUntilHours;
    }

    readonly Dictionary<long, ExplorerNight> explorerNights = new();

    /// <summary>Nights an Explorer stays up before it needs a day's rest: ExplorerNightsMin, up to ExplorerNightsMax at the top skill.</summary>
    int ExplorerNightLimit(CitizenRecord c)
    {
        int min = Math.Max(1, Config.ExplorerNightsMin), max = Math.Max(min, Config.ExplorerNightsMax);
        double skill = SkillForJob(Jobs.Explorer) is { } s ? SkillLevel(c, s.Code) / (double)MaxLevel : 0;
        return min + (int)Math.Round((max - min) * Math.Clamp(skill, 0, 1));
    }

    /// <summary>
    /// For IsSleepTime: true (rest now), false (stay up, it is out exploring), or null (the usual hours).
    /// </summary>
    bool? ExplorerSleep(Colony colony, CitizenRecord c, bool night)
    {
        if (!Config.ExplorersStayUp || c.JobCode != Jobs.Explorer) return null;
        double now = sapi.World.Calendar.TotalHours;
        if (!explorerNights.TryGetValue(c.CitizenId, out var rec)) explorerNights[c.CitizenId] = rec = new ExplorerNight();
        if (rec.RestUntilHours > now) return true;
        if (!ExplorerOut(colony, c)) return null;
        if (!night) return false;
        // One count for each night spent out (the night is keyed by the day it started on).
        long key = (long)Math.Floor((now - BedHour) / 24.0);
        if (rec.LastNightKey != key)
        {
            rec.LastNightKey = key;
            rec.Nights++;
            if (rec.Nights > ExplorerNightLimit(c))
            {
                rec.Nights = 0;
                rec.RestUntilHours = now + Math.Max(4, Config.ExplorerRestHours);
                Diary(c, "too tired after nights out exploring: goes home to rest for a day");
                return true;
            }
            Diary(c, $"stays out exploring through the night ({rec.Nights} of {ExplorerNightLimit(c)} nights before it must rest)");
        }
        return false;
    }

    /// <summary>Out exploring: at least ExplorerOutBlocks from its bed, or underground.</summary>
    bool ExplorerOut(Colony colony, CitizenRecord c)
    {
        if (sapi.World.GetEntityById(c.EntityId) is not { } e) return false;
        var home = c.HomeBedPos ?? colony.TownHallPos;
        double far = Math.Max(16, Config.ExplorerOutBlocks);
        if (e.Pos.HorDistanceTo(new Vec3d(home.X + 0.5, e.Pos.Y, home.Z + 0.5)) >= far) return true;
        return RoofedByGround(e.Pos.AsBlockPos);
    }

    /// <summary>An Explorer on its day of rest after nights out.</summary>
    public bool ExplorerResting(CitizenRecord c) => c.JobCode == Jobs.Explorer && explorerNights.TryGetValue(c.CitizenId, out var rec)
        && rec.RestUntilHours > sapi.World.Calendar.TotalHours;

    /// <summary>A tired Explorer walks a little slower: ExplorerTiredSlowdown less per night awake, at most 25%.</summary>
    float ExplorerTiredFactor(CitizenRecord c) =>
        c.JobCode == Jobs.Explorer && explorerNights.TryGetValue(c.CitizenId, out var rec) && rec.Nights > 0
            ? Math.Max(0.75f, 1f - Config.ExplorerTiredSlowdown * rec.Nights) : 1f;
}
