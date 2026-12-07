using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Config;

namespace CreateAColony.Colonies;

/// <summary>The tabs of the Builder's Wand building list, in order, and the building types on each.</summary>
public static class BuildingCategories
{
    /// <summary>A tab. Subs, when set, are its own tabs along the top (Types is then all their types).</summary>
    public record Category(string Code, string[] Types, Category[]? Subs = null);

    static Category Group(string code, params Category[] subs) => new(code, subs.SelectMany(s => s.Types).ToArray(), subs);

    /// <summary>Tabs with no types yet still show, as placeholders for buildings to come.</summary>
    public static readonly Category[] All =
    {
        new("fundamentals", new[] { BuildingTypes.TownHall, BuildingTypes.Builder, BuildingTypes.Tavern, BuildingTypes.Market, BuildingTypes.Residence, BuildingTypes.BoardingHouse }),
        Group("agriculture",
            new("land", new[] { BuildingTypes.Farmer, BuildingTypes.Forester, BuildingTypes.Gatherer, BuildingTypes.Hunter, BuildingTypes.Fisher, BuildingTypes.Composter }),
            new("animals", new[] { BuildingTypes.ChickenCoop, BuildingTypes.Piggery, BuildingTypes.Shepherd, BuildingTypes.Goatherd, BuildingTypes.Herdsman, BuildingTypes.Apiary })),
        Group("craftsmanship",
            new("woodworking", new[] { BuildingTypes.Sawmill, BuildingTypes.Fletcher }),
            new("food", new[] { BuildingTypes.Cook, BuildingTypes.Bakery, BuildingTypes.Butcher }),
            new("metallurgy", new[] { BuildingTypes.CharcoalBurner, BuildingTypes.Smelter, BuildingTypes.Blacksmith, BuildingTypes.Armourer, BuildingTypes.Weaponsmith, BuildingTypes.Mint }),
            new("primitive", new[] { BuildingTypes.Potter, BuildingTypes.Craftsman, BuildingTypes.Stonemason, BuildingTypes.Tannery }),
            new("luxury", new[] { BuildingTypes.Tailor, BuildingTypes.Jeweller })),
        new("mining", new[] { BuildingTypes.Prospector, BuildingTypes.Miner, BuildingTypes.MineshaftEntrance, BuildingTypes.Quarry }),
        new("education", new[] { BuildingTypes.Church, BuildingTypes.Graveyard, BuildingTypes.Archive, BuildingTypes.School }),
        new("infrastructure", new[] { BuildingTypes.Warehouse, BuildingTypes.Explorer }),
        new("military", new[] { BuildingTypes.GuardTower, BuildingTypes.Barracks }),
        new("walls", System.Array.Empty<string>()),
        new("decoration", System.Array.Empty<string>()),
    };
}

/// <summary>
/// Blueprint styles, the asset packs of the Builder's Wand. Each pack is a folder under blueprints/ with a
/// packinfo.json (its name, author and description), in the mod or in ModConfig/createacolony/blueprints/, so
/// players add their own packs by dropping a folder in (0.226.0). A player picks the pack they build with, and a
/// building keeps the pack it was placed in for all its levels. The folder name is the pack's id, saved with
/// buildings and players; the shown name can change freely.
/// </summary>
public static class BlueprintStyles
{
    /// <summary>PlaguePhreak's first builds, shown as "Plague's Pack" (was "Dev's Builds" until 0.226.0; the id stays for saves).</summary>
    public const string DevsBuilds = "devsbuilds";
    /// <summary>PlaguePhreak's new set of builds (0.207.0), shown as "Default Test 1". Imported from his exports as they are.</summary>
    public const string TestBuilds1 = "testbuilds1";
    /// <summary>MineColonies' Medieval Oak style, converted (0.48.0), removed in 0.226.0. Buildings saved with it move to the default pack.</summary>
    public const string OldMedievalOak = "medievaloak";
    /// <summary>The old Medieval Oak (Alt) pack, merged into Medieval Oak in 0.66.0 and removed with it.</summary>
    public const string OldMedievalOakAlt = "medievaloakalt";
    /// <summary>The old Testing style (blueprints/&lt;type&gt;/), removed in 0.46.0. Buildings saved with it move to a pack that still exists.</summary>
    public const string OldTesting = "testing";

    /// <summary>The pack for buildings and players with none (or one that is not installed).</summary>
    public const string Default = TestBuilds1;

    /// <summary>The pack a player starts with before picking one (0.209.0): PlaguePhreak's smallest, simplest builds.</summary>
    public const string NewPlayerPack = TestBuilds1;

    /// <summary>One pack: its id (folder name) and what its packinfo.json says. Empty name or description fall back to the lang file.</summary>
    public record PackInfo(string Id, string Name, string Author, string Description);

    static PackInfo[] packs = { new(TestBuilds1, "", "", ""), new(DevsBuilds, "", "", "") };
    static string[] ids = packs.Select(p => p.Id).ToArray();

    /// <summary>The installed packs, the mod's two first, then the others by name.</summary>
    public static string[] All => ids;

    public static IReadOnlyList<PackInfo> Packs => packs;

    /// <summary>Sets the installed packs (the server's scan, or the list the server sent). The default pack is always there.</summary>
    public static void SetPacks(IEnumerable<PackInfo> found)
    {
        var list = found.GroupBy(p => p.Id).Select(g => g.First()).ToList();
        if (!list.Any(p => p.Id == Default)) list.Add(new PackInfo(Default, "", "", ""));
        int Rank(PackInfo p) => p.Id == TestBuilds1 ? 0 : p.Id == DevsBuilds ? 1 : 2;
        packs = list.OrderBy(Rank).ThenBy(p => DisplayName(p), StringComparer.OrdinalIgnoreCase).ToArray();
        ids = packs.Select(p => p.Id).ToArray();
    }

    public static bool Exists(string? style) => style != null && Array.IndexOf(ids, style) >= 0;

    public static string Normalize(string? style) => Exists(style) ? style! : Default;

    /// <summary>The style's folder under blueprints/.</summary>
    public static string Folder(string style) => Normalize(style);

    static PackInfo? Find(string? style) => packs.FirstOrDefault(p => p.Id == style);

    /// <summary>The name players see: from packinfo.json, else the lang file (style-&lt;id&gt;), else the id.</summary>
    public static string DisplayName(string? style) => Find(style) is { } info ? DisplayName(info) : NameFromLang(style ?? "");

    static string DisplayName(PackInfo info) => info.Name.Length > 0 ? info.Name : NameFromLang(info.Id);

    static string NameFromLang(string id) =>
        Lang.HasTranslation("createacolony:style-" + id, false, false) ? Lang.Get("createacolony:style-" + id) : id;

    /// <summary>The pack's description for the pack list, with its author when packinfo.json names one.</summary>
    public static string Description(string? style)
    {
        var info = Find(style);
        string text = info is { Description.Length: > 0 } ? info.Description
            : Lang.HasTranslation("createacolony:pack-desc-" + style, false, false) ? Lang.Get("createacolony:pack-desc-" + style) : "";
        if (info is { Author.Length: > 0 }) text = (text.Length > 0 ? text + " " : "") + Lang.Get("createacolony:wand-pack-by", info.Author);
        return text;
    }
}
