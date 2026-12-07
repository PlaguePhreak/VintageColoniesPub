using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.218.4 (PlaguePhreak, design Vi3HmV6nPGYGWmYA88LyHv): every settler has their own base max health between
/// SettlerBaseHealthMin and SettlerBaseHealthMax (20-60, usually near 40: twice the old fixed 20). Strong parents have
/// strong children. Healing is unchanged (2 HP an hour resting), so the church and the healer matter more. Fitness,
/// traits and research still add on top (ApplyHealthBonus). Enemies are not changed.
/// </summary>
public partial class ColonyManager
{
    /// <summary>The settler's base health, rolled the first time it is needed (old saves included).</summary>
    public float EnsureBaseHealth(Colony colony, CitizenRecord c)
    {
        if (c.BaseHealth > 0) return c.BaseHealth;
        float min = Math.Max(1f, Config.SettlerBaseHealthMin), max = Math.Max(min, Config.SettlerBaseHealthMax);
        var rand = sapi.World.Rand;
        var parents = ParentsOf(colony, c).Where(p => p.CitizenId != c.CitizenId).ToList();
        float value;
        if (parents.Count > 0)
        {
            float avg = parents.Average(p => EnsureBaseHealth(colony, p));
            value = avg + ((float)rand.NextDouble() * 2 - 1) * Config.SettlerBaseHealthInherit;
        }
        else
        {
            // Average of three rolls: a bell around the middle, the ends still possible.
            double sum = 0;
            for (int i = 0; i < 3; i++) sum += rand.NextDouble();
            value = min + (float)(sum / 3) * (max - min);
        }
        c.BaseHealth = (float)Math.Round(Math.Clamp(value, min, max));
        MarkDirty(colony);
        return c.BaseHealth;
    }

    /// <summary>The base health that applies now (a child's share until grown up).</summary>
    public float BaseHealthNow(Colony colony, CitizenRecord c)
    {
        float full = EnsureBaseHealth(colony, c);
        return c.IsChild ? (float)Math.Round(full * Math.Clamp(Config.ChildBaseHealthShare, 0.05f, 1f)) : full;
    }

    /// <summary>
    /// Puts the settler's base on the game's health behavior. When it changes, current health keeps the same share.
    /// Test 7 bug 1: setting BaseMaxHealth alone does not work out MaxHealth again (the game's SetMaxHealthModifiers
    /// skips the update when the bonus is 0), so most settlers stayed at 20/20 until their first hit. Now the max is
    /// worked out here whenever it is not what it should be, on join and on every load, and a settler at full health
    /// stays full.
    /// </summary>
    void ApplyBaseHealth(Colony colony, CitizenRecord c, EntityBehaviorHealth hp)
    {
        float wanted = BaseHealthNow(colony, c);
        float bonus = HealthBonus(colony, c);
        float expected = wanted + bonus + (hp.entity.Stats.GetBlended("maxhealthExtraPoints") - 1f);
        bool baseOff = Math.Abs(hp.BaseMaxHealth - wanted) >= 0.01f;
        bool maxOff = Math.Abs(hp.MaxHealth - expected) >= 0.01f;
        if (!baseOff && !maxOff) return;
        float share = hp.MaxHealth > 0 ? Math.Clamp(hp.Health / hp.MaxHealth, 0f, 1f) : 1f;
        hp.BaseMaxHealth = wanted;
        hp.SetMaxHealthModifiers("createacolony-fitness", bonus);
        hp.MarkDirty(); // works out MaxHealth again (UpdateMaxHealth)
        if (hp.entity.Alive) hp.Health = share * hp.MaxHealth;
    }
}
