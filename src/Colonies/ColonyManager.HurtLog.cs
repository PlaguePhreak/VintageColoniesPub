using System;
using CreateAColony.Settlers;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// Test 7 bug 5 (PlaguePhreak 6 Dec): nothing said what hurt a settler. Every blow a settler takes (after shield and armor)
/// now writes a [hurt] line in the server log and the settler's diary: who, by what, how much, where, health left.
/// Small bits of the same kind (cold, hunger) are logged at most once a game hour per settler so the log stays readable.
/// </summary>
public partial class ColonyManager
{
    readonly System.Collections.Generic.Dictionary<(int, string), double> lastHurtLog = new();

    void LogSettlerHurt(Colony colony, CitizenRecord citizen, EntitySettler settler, DamageSource source, Entity? attacker, float damage)
    {
        if (damage <= 0 || source.Type == EnumDamageType.Heal || SettlerUnhurt(settler)) return;
        string by = attacker != null ? attacker is EntityPlayer p ? "player " + (p.Player?.PlayerName ?? "?") : attacker.GetName() ?? attacker.Code?.ToString() ?? "?"
            : source.Source + "/" + source.Type;
        // Hunger, cold and the like tick often: once a game hour per kind is enough.
        if (attacker == null)
        {
            double now = sapi.World.Calendar.TotalHours;
            var key = (citizen.CitizenId, by);
            if (lastHurtLog.TryGetValue(key, out double last) && now - last < 1) { Tally(citizen, "hurt by " + by); return; }
            lastHurtLog[key] = now;
        }
        float health = 0, max = 0;
        if (settler.GetBehavior<EntityBehaviorHealth>() is { } hp) { health = hp.Health; max = hp.MaxHealth; }
        float left = Math.Max(0, health - damage);
        string where = settler.Pos.AsBlockPos.ToLocalPosition(sapi).ToString();
        Mod.Logger.Notification("[createacolony] [hurt] {0} ({1}) hit by {2} for {3:0.#} at {4}: health {5:0.#} of {6:0.#}{7}",
            citizen.Name, string.IsNullOrEmpty(citizen.JobCode) ? "no job" : citizen.JobCode, by, damage, where, left, max, left <= 0 ? " (falls)" : "");
        Diary(citizen, $"hurt by {by} for {damage:0.#} at {where}: health {left:0.#} of {max:0.#}");
        Tally(citizen, "hurt by " + by);
    }
}
