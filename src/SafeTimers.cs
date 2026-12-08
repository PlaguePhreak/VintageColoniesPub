using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace CreateAColony;

/// <summary>
/// B1.0.2 (review fix 1): the mod's timers with a safety net. The game re-throws an error from a timer that has no
/// error handler, which stops the rest of that server tick (fire pits, forges and other block timers, delayed game
/// events) and runs the same failing timer again at once, every tick, until it stops failing. With a handler the
/// game carries on and the timer simply runs again at its next turn. Each error is written to the log at most once a
/// minute per timer, so a repeating error does not flood it.
/// </summary>
public static class SafeTimers
{
    const long LogEveryMs = 60_000;
    static readonly Dictionary<string, long> lastLogged = new();
    static readonly Dictionary<string, int> skipped = new();

    /// <summary>RegisterGameTickListener with an error handler: an error is logged and the timer runs again next time.</summary>
    public static long Every(ICoreAPI api, string name, Action<float> tick, int intervalMs, int initialDelayMs = 0) =>
        api.Event.RegisterGameTickListener(tick, e => Report(api, name, e), intervalMs, initialDelayMs);

    /// <summary>RegisterCallback that cannot throw into the game: an error is logged instead.</summary>
    public static long Once(ICoreAPI api, string name, Action<float> callback, int delayMs) =>
        api.Event.RegisterCallback(dt => Run(api, name, () => callback(dt)), delayMs);

    /// <summary>Runs one step and catches its error, so the steps after it still run. True if it ran without error.</summary>
    public static bool Run(ICoreAPI api, string name, Action step)
    {
        try
        {
            step();
            return true;
        }
        catch (Exception e)
        {
            Report(api, name, e);
            return false;
        }
    }

    /// <summary>Writes the error to the log, at most once a minute for the same name.</summary>
    public static void Report(ICoreAPI api, string name, Exception e)
    {
        long now = Environment.TickCount64;
        lock (lastLogged)
        {
            if (lastLogged.TryGetValue(name, out long last) && now - last < LogEveryMs)
            {
                skipped[name] = skipped.GetValueOrDefault(name) + 1;
                return;
            }
            lastLogged[name] = now;
            int hidden = skipped.GetValueOrDefault(name);
            skipped.Remove(name);
            api.Logger.Error("[createacolony] {0} hit an error and carries on{1}: {2}", name,
                hidden > 0 ? $" (the same spot failed {hidden} more times in the last minute)" : "", e);
        }
    }
}
