using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace CreateAColony.Settlers;

/// <summary>
/// The settler animations. Settlers use the player's own model (SettlerLooks), so they have every player
/// animation: chopping, digging, mining, placing, sitting, eating. This class names the ones tasks start and
/// copies the player's animation settings into the settler entity types.
/// </summary>
public class SettlerAnimations : ModSystem
{
    /// <summary>Codes of the player model's animations, so tasks know they can use them (filled by SettlerLooks).</summary>
    public static readonly HashSet<string> PlayerAnimations = new();

    /// <summary>
    /// The player's own settings for these animations (blend, weights, speed) are copied into the settler entity
    /// types, so tasks can start them by code: holding a torch or lantern, the idle fidgets, sitting and eating.
    /// Other player animations an item asks for (GetHeldTpIdleAnimation) come along too.
    /// </summary>
    public static readonly string[] FidgetAnimations = { "lookaround", "headscratch", "cough", "stretch", "yawn" };
    /// <summary>Sitting on the floor, as a player does.</summary>
    public const string SitFloor = "sitflooridle";
    /// <summary>Sitting on the edge of a block with the legs hanging down, as a player does; used for chairs and benches.</summary>
    public const string SitSeat = "sitflooredge";
    /// <summary>Settler animations whose settings are taken from the player's (CopyPlayerAnimationConfigs).</summary>
    static readonly string[] PlayerInPlaceOfVillager = { "walk", "idle", "hurt", "die" };

    /// <summary>
    /// Copies the player's animation settings (from player.json) into a settler entity type's client animations,
    /// for every player animation the settler type does not set itself. "eat" is taken from the player too: the
    /// hand-to-mouth eating, in place of the villager's hand on the belly. The copies are never started by the
    /// player's controls (no triggeredBy), and run on the server so every player sees them.
    /// </summary>
    internal static int CopyPlayerAnimationConfigs(JObject playerType, JObject settlerClient)
    {
        if (playerType["client"]?["animations"] is not JArray source) return 0;
        if (settlerClient["animations"] is not JArray target) settlerClient["animations"] = target = new JArray();

        if (source.OfType<JObject>().Any(a => (string?)a["code"] == "eat"))
        {
            foreach (var old in target.OfType<JObject>().Where(a => (string?)a["code"] == "eat").ToList()) old.Remove();
        }
        // Sleeping uses the player's own lying pose, the one a player has in bed; the villager's does not fit the player model.
        if (PlayerAnimations.Contains("lie"))
        {
            foreach (var sleep in target.OfType<JObject>().Where(a => (string?)a["code"] == "sleep"))
            {
                sleep["animation"] = "lie";
                sleep.Remove("blendMode");
            }
        }
        // Walking, standing, getting hurt and dying use the player's own animations too, in place of the villager's.
        foreach (string code in PlayerInPlaceOfVillager)
        {
            if (source.OfType<JObject>().FirstOrDefault(a => (string?)a["code"] == code) is not { } playerAnim) continue;
            if (!PlayerAnimations.Contains((string?)playerAnim["animation"] ?? code)) continue;
            foreach (var old in target.OfType<JObject>().Where(a => (string?)a["code"] == code).ToList())
            {
                var copy = (JObject)playerAnim.DeepClone();
                copy.Remove("clientSide");
                // The standing pose stays the one that plays when nothing else does.
                if (old["triggeredBy"] is { } trigger) copy["triggeredBy"] = trigger.DeepClone();
                else copy.Remove("triggeredBy");
                // Dying still plays over everything else, as the villager's did.
                if (copy["weight"] == null && old["weight"] is { } weight) copy["weight"] = weight.DeepClone();
                old.Replace(copy);
            }
        }
        // Sheltering from a storm, they sit on the floor as a player does.
        if (PlayerAnimations.Contains(SitFloor))
        {
            foreach (var shelter in target.OfType<JObject>().Where(a => (string?)a["code"] == "shelter"))
            {
                shelter["animation"] = SitFloor;
                shelter.Remove("blendMode");
            }
        }
        // 0.215.0 (test 6, bug 13): the player starts its eating by animation code alone ("eat"), with no entry in
        // player.json, so the villager's hand on the belly stayed. When the player's hand-to-mouth eating was copied
        // into the settler shapes, "eat" now plays it.
        if (PlayerAnimations.Contains("eat"))
        {
            foreach (var old in target.OfType<JObject>().Where(a => (string?)a["code"] == "eat").ToList()) old.Remove();
            if (!source.OfType<JObject>().Any(a => (string?)a["code"] == "eat"))
                target.Add(new JObject { ["code"] = "eat", ["animation"] = "eat", ["weight"] = 5 });
        }
        var have = new HashSet<string>(target.Select(a => (string?)a["code"] ?? "").Where(c => c.Length > 0));
        int added = 0;
        foreach (var anim in source.OfType<JObject>())
        {
            string? code = (string?)anim["code"];
            if (code == null || code.EndsWith("-fp") || code.EndsWith("-ifp") || have.Contains(code)) continue;
            var copy = (JObject)anim.DeepClone();
            copy.Remove("triggeredBy");
            copy.Remove("clientSide");
            target.Add(copy);
            have.Add(code);
            added++;
        }
        return added;
    }
}
