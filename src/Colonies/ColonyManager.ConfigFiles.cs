using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace CreateAColony.Colonies;

/// <summary>
/// B1.0.2: reading the settings files safely (review fixes 7 and 18), and telling players in chat when something in the
/// save or the settings could not be read (fixes 5, 6 and 7).
/// </summary>
public partial class ColonyManager
{
    /// <summary>Problems found while loading (a lang key and its values), said in chat to each player as they join.</summary>
    readonly List<(string Key, object[] Args)> loadWarnings = new();

    /// <summary>
    /// Reads createacolony.json, then the short createacolony-main.json over it, and writes both back. A file that cannot be
    /// read is renamed to a backup first (fix 7), so a typo never wipes a player's settings; the defaults stand in for it.
    /// </summary>
    void LoadConfig(ICoreServerAPI api)
    {
        string fullPath = Path.Combine(GamePaths.ModConfig, ColonyConfig.FileName);
        bool fullBroken = false;
        try
        {
            Config = api.LoadModConfig<ColonyConfig>(ColonyConfig.FileName) ?? new ColonyConfig();
        }
        catch (Exception e)
        {
            fullBroken = true;
            Config = new ColonyConfig();
            string? backup = BackUpBrokenFile(fullPath);
            Mod.Logger.Error("[createacolony] {0} could not be read ({1}). It was kept as {2}; the default settings are used until it is fixed.",
                ColonyConfig.FileName, e.Message, backup ?? "(no copy could be made)");
            loadWarnings.Add(("createacolony:load-warning-config", new object[] { ColonyConfig.FileName, Path.GetFileName(backup ?? "?") }));
        }
        UpgradeConfig(Config);
        ApplyMainFile(fullBroken);
        try { api.StoreModConfig(Config, ColonyConfig.FileName); }
        catch (Exception e) { Mod.Logger.Error("[createacolony] Could not write {0}: {1}", ColonyConfig.FileName, e.Message); }
        WriteMainFile();
    }

    static string MainPath => Path.Combine(GamePaths.ModConfig, ColonyConfig.MainFileName);

    /// <summary>Puts the values of the short main file over the full settings (fix 18). Its values win.</summary>
    void ApplyMainFile(bool fullBroken)
    {
        if (!File.Exists(MainPath)) return;
        JObject main;
        try
        {
            main = JObject.Parse(File.ReadAllText(MainPath));
        }
        catch (Exception e)
        {
            string? backup = BackUpBrokenFile(MainPath);
            Mod.Logger.Error("[createacolony] {0} could not be read ({1}). It was kept as {2}; the values in {3} are used.",
                ColonyConfig.MainFileName, e.Message, backup ?? "(no copy could be made)", ColonyConfig.FileName);
            loadWarnings.Add(("createacolony:load-warning-config", new object[] { ColonyConfig.MainFileName, Path.GetFileName(backup ?? "?") }));
            return;
        }
        foreach (string name in ColonyConfig.MainSettings)
        {
            if (!main.TryGetValue(name, StringComparison.OrdinalIgnoreCase, out var token)) continue;
            var field = typeof(ColonyConfig).GetField(name);
            if (field == null) continue;
            try
            {
                field.SetValue(Config, token.ToObject(field.FieldType));
            }
            catch (Exception e)
            {
                Mod.Logger.Warning("[createacolony] {0}: the value of {1} could not be read ({2}); {3} is used.", ColonyConfig.MainFileName, name, e.Message, field.GetValue(Config));
            }
        }
        if (fullBroken) Mod.Logger.Notification("[createacolony] The settings from {0} were kept.", ColonyConfig.MainFileName);
    }

    /// <summary>Writes the short main file with the current values of the main settings, in a fixed order.</summary>
    void WriteMainFile()
    {
        try
        {
            var main = new JObject
            {
                ["ReadMe"] = "The Vintage Colonies settings players change most. These win over the same settings in "
                    + ColonyConfig.FileName + ", which has every setting. Change a value here and restart the world."
            };
            foreach (string name in ColonyConfig.MainSettings)
            {
                if (typeof(ColonyConfig).GetField(name) is not { } field) continue;
                main[name] = JToken.FromObject(field.GetValue(Config)!);
            }
            Directory.CreateDirectory(GamePaths.ModConfig);
            File.WriteAllText(MainPath, main.ToString(Formatting.Indented));
        }
        catch (Exception e)
        {
            Mod.Logger.Error("[createacolony] Could not write {0}: {1}", ColonyConfig.MainFileName, e.Message);
        }
    }

    /// <summary>Renames an unreadable file to name.broken-date-time so it is not written over. Returns the new path, or null.</summary>
    static string? BackUpBrokenFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string backup = path + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Move(path, backup);
            return backup;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Says each load problem in chat to a player when they join.</summary>
    void TellLoadWarnings(IServerPlayer player)
    {
        foreach (var (key, args) in loadWarnings) player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get(key, args), EnumChatType.Notification);
    }
}
