using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using ItemMatch = System.Func<Vintagestory.API.Common.ItemStack, bool>;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.217.8 (PlaguePhreak, 6 Dec 06:49-06:52, design "the Cook cooks with blood, and a Cook's Apprentice"): with the
/// Butchering mod, the Cook makes the mod's blood dishes (black pudding, blood sausage, blood dough, and blood
/// fishing bait while a Fisher works) whenever it can, with blood taken only for the dish from the Butcher's barrel,
/// and cleans the Butcher's bloody offal in a water barrel by the Cook's Hut (the mod's 24 hour barrel recipe).
/// The mod's recipes take the blood from inside a bucket, bowl or jug (grid recipe attribute liquidContainerProps);
/// here the cook carries the blood in a bucket or jug and makes the dish at the hut. Nothing references the mod's
/// code: its recipes are read from the game's recipe list.
/// </summary>
public partial class ColonyManager
{
    /// <summary>One blood dish: its solid parts, the litres of blood it takes, and what it makes.</summary>
    public sealed class BloodRecipe
    {
        public required SawRecipe Parts;
        public required float Litres;
        public required ItemStack Output;
        public bool IsBait => Output.Collectible.Code.Path.Contains("bait");
    }

    List<BloodRecipe>? bloodRecipes;

    /// <summary>The blood dishes of the game's grid recipes, one per dish. Empty without the Butchering mod.</summary>
    public List<BloodRecipe> BloodRecipes()
    {
        if (bloodRecipes != null) return bloodRecipes;
        var list = new List<BloodRecipe>();
        if (!ButcheringMod || !Config.CookMakesBloodDishes || string.IsNullOrEmpty(Config.ButcheringBloodCode)) return bloodRecipes = list;
        var blood = new AssetLocation(Config.ButcheringBloodCode);
        var seen = new HashSet<string>();
        foreach (var recipe in sapi.World.GridRecipes)
        {
            try
            {
                var output = recipe?.Output?.ResolvedItemStack;
                if (recipe == null || output == null || !recipe.Enabled || recipe.ResolvedIngredients == null) continue;
                var props = recipe.Attributes?["liquidContainerProps"];
                if (props == null || !props.Exists) continue;
                string? need = props["requiresContent"]["code"].AsString();
                if (need == null) continue;
                var needCode = new AssetLocation(need);
                if (!need.Contains(':')) needCode = new AssetLocation(output.Collectible.Code.Domain, need);
                if (!needCode.Equals(blood)) continue;
                float litres = props["requiresLitres"].AsFloat(0);
                if (litres <= 0) continue;
                string key = output.Collectible.Code.ToString();
                if (!seen.Add(key)) continue; // the same dish made in a bucket, a bowl or a jug: one is enough
                var parts = recipe.ResolvedIngredients.Where(i => i != null).Select(i => i!).ToList();
                // The vessel the blood is in is not used up: it is left out of the parts.
                var solids = parts.Where(i => !IsVesselPart(i) && i.Consume && !i.IsTool).ToList();
                if (solids.Count == 0) continue;
                var grouped = solids.GroupBy(i => i.Type + ":" + i.Code)
                    .Select(g => (Part: (CraftingRecipeIngredient)g.First(), Quantity: g.Sum(i => Math.Max(1, i.Quantity)))).ToList();
                list.Add(new BloodRecipe { Parts = new SawRecipe { Inputs = grouped, Output = output.Clone() }, Litres = litres, Output = output.Clone() });
            }
            catch (Exception e)
            {
                Mod.Logger.Warning("Skipped a blood recipe: {0}", e.Message);
            }
        }
        Mod.Logger.Notification("[butchering] the Cook can make {0} blood dishes: {1}", list.Count, string.Join(", ", list.Select(r => r.Output.Collectible.Code.Path)));
        return bloodRecipes = list;
    }

    /// <summary>The bucket, bowl or jug a blood recipe holds the blood in.</summary>
    static bool IsVesselPart(CraftingRecipeIngredient part)
    {
        if (part.ResolvedItemStack?.Collectible is BlockLiquidContainerBase) return true;
        string path = part.Code?.Path ?? "";
        return path.StartsWith("woodbucket") || path.StartsWith("bowl-") || path.StartsWith("jug-") || path.StartsWith("bucket");
    }

    /// <summary>True for blood (the Butchering mod's portion).</summary>
    public bool IsBlood(ItemStack? liquid) => liquid != null && !string.IsNullOrEmpty(Config.ButcheringBloodCode)
        && liquid.Collectible.Code.Equals(new AssetLocation(Config.ButcheringBloodCode));

    /// <summary>A bucket or jug (not a barrel, not a bowl) that is empty or holds blood.</summary>
    public bool IsBloodVessel(ItemStack s) => s.Collectible is BlockLiquidContainerBase box && box is not BlockBarrel && !IsEmptyBowl(s)
        && box.CapacityLitres >= 1 && (box.GetContent(s) == null || IsBlood(box.GetContent(s)));

    /// <summary>Litres of blood in this stack (a bucket or jug of it).</summary>
    public float BloodIn(ItemStack s) => IsBloodVessel(s) && ContentOf(s) is { } c && IsBlood(c) ? LitresOf(c) * s.StackSize : 0;

    /// <summary>Litres of blood the settler carries.</summary>
    public float BloodCarried(CitizenRecord c) => PackItems(c).Sum(BloodIn);

    /// <summary>The barrels by the colony's Butcher's Huts that hold at least this much blood, nearest to the spot first.</summary>
    public List<BlockEntityBarrel> BloodBarrels(Colony colony, float litres, BlockPos near) =>
        colony.Buildings.Where(b => b.Type == BuildingTypes.Butcher && !b.Removing)
            .SelectMany(b => AllNear<BlockEntityBarrel>(b.HutPos, 8))
            .Where(b => !b.Sealed && b.Inventory[1].Itemstack is { } l && IsBlood(l) && LitresOf(l) >= litres - 0.001f)
            .GroupBy(b => b.Pos.ToString()).Select(g => g.First())
            .OrderBy(b => b.Pos.DistanceSqTo(near.X, near.Y, near.Z)).ToList();

    /// <summary>
    /// Fills an empty (or blood) bucket or jug the settler carries with this much blood from the barrel. Returns the
    /// litres taken.
    /// </summary>
    public float DrawBlood(Colony colony, CitizenRecord who, BlockEntityBarrel barrel, float litres)
    {
        var slot = barrel.Inventory[1];
        if (slot.Itemstack is not { } inBarrel || !IsBlood(inBarrel) || barrel.Sealed) return 0;
        var items = PackItems(who);
        float took = 0;
        var vessel = items.FirstOrDefault(s => IsBloodVessel(s) && s.StackSize == 1 && BloodIn(s) > 0)
            ?? items.FirstOrDefault(s => IsBloodVessel(s) && s.StackSize == 1)
            ?? items.FirstOrDefault(IsBloodVessel);
        if (vessel == null) return 0;
        if (vessel.StackSize > 1)
        {
            // A stack of empty buckets: one comes off the stack to be filled.
            vessel.StackSize--;
            var one = vessel.Clone();
            one.StackSize = 1;
            items.Add(one);
            vessel = one;
        }
        var box = (BlockLiquidContainerBase)vessel.Collectible;
        float room = box.CapacityLitres - BloodIn(vessel);
        float want = Math.Min(room, Math.Min(litres, LitresOf(inBarrel)));
        if (want <= 0.001f) return 0;
        float perLitre = BlockLiquidContainerBase.GetContainableProps(inBarrel)?.ItemsPerLitre ?? 100f;
        var portion = inBarrel.Clone();
        portion.StackSize = Math.Min(inBarrel.StackSize, (int)Math.Ceiling(want * perLitre));
        int moved = box.TryPutLiquid(vessel, portion, want);
        if (moved <= 0) return 0;
        inBarrel.StackSize -= moved;
        if (inBarrel.StackSize <= 0) slot.Itemstack = null;
        slot.MarkDirty();
        barrel.MarkDirty(true);
        took = moved / perLitre;
        SavePack(colony, who, items);
        sapi.World.PlaySoundAt(new AssetLocation("sounds/block/water"), barrel.Pos.X + 0.5, barrel.Pos.Y + 0.5, barrel.Pos.Z + 0.5, null);
        return took;
    }

    /// <summary>
    /// The blood dishes the Cook could make now, fewest in the colony first: under CookBloodDishKeep, with their
    /// blood to be had (carried, in the Cook's Hut, or in a Butcher's barrel). Bait only while a Fisher works.
    /// </summary>
    public List<BloodRecipe> BloodDishesWanted(Colony colony, Building hut, CitizenRecord cook)
    {
        var recipes = BloodRecipes();
        if (recipes.Count == 0) return new List<BloodRecipe>();
        float carried = BloodCarried(cook);
        var stores = KitchenStores(colony, hut).ToList();
        var warehouse = WarehouseContainers(colony).ToList();
        float stored = stores.SelectMany(c => c.Inventory).Where(s => !s.Empty).Max(s => (float?)BloodIn(s.Itemstack)) ?? 0;
        bool fisher = colony.Citizens.Any(c => c.Alive && c.JobCode == Jobs.Fisher);
        int keep = Math.Max(0, Config.CookBloodDishKeep);
        var wanted = new List<(BloodRecipe R, int Have)>();
        foreach (var r in recipes)
        {
            if (r.IsBait && !fisher) continue;
            ItemMatch same = s => s.Collectible.Code.Equals(r.Output.Collectible.Code);
            int have = CountItems(stores, same) + CountItems(warehouse, same) + PackCount(cook, same);
            if (have >= keep) continue;
            bool blood = carried >= r.Litres - 0.001f || stored >= r.Litres - 0.001f || BloodBarrels(colony, r.Litres, hut.HutPos).Count > 0;
            if (blood) wanted.Add((r, have));
        }
        return wanted.OrderBy(w => w.Have).Select(w => w.R).ToList();
    }

    /// <summary>True when the cook carries, or the Cook's Hut and the warehouse hold, every part of the dish.</summary>
    public bool BloodPartsAtHand(Colony colony, Building hut, CitizenRecord cook, BloodRecipe r)
    {
        var stores = KitchenStores(colony, hut).Concat(WarehouseContainers(colony)).ToList();
        return r.Parts.Inputs.All(p => PackCount(cook, s => p.Part.SatisfiesAsIngredient(s, false)) + CountItems(stores, s => p.Part.SatisfiesAsIngredient(s, false)) >= p.Quantity);
    }

    /// <summary>The blood dish the Cook makes next: the first wanted one whose parts are at hand. Null when none.</summary>
    public BloodRecipe? NextBloodDish(Colony colony, Building hut, CitizenRecord cook) =>
        BloodDishesWanted(colony, hut, cook).FirstOrDefault(r => BloodPartsAtHand(colony, hut, cook, r));

    /// <summary>With no dish at hand: asks for the missing parts of the dish the colony has fewest of (one dish at a time).</summary>
    public void AskForBloodParts(Colony colony, Building hut, CitizenRecord cook)
    {
        if (BloodDishesWanted(colony, hut, cook).FirstOrDefault() is not { } r) return;
        var stores = KitchenStores(colony, hut).Concat(WarehouseContainers(colony)).ToList();
        foreach (var (part, quantity) in r.Parts.Inputs)
        {
            int have = PackCount(cook, s => part.SatisfiesAsIngredient(s, false)) + CountItems(stores, s => part.SatisfiesAsIngredient(s, false));
            // Clean offal is the Cook's own work (the offal barrel): nobody to ask.
            if (CookCleansOffal && part.Code?.Path == "offal-clean") continue;
            if (have < quantity) EnsureCookRequest(colony, hut, PartRequestCode(part), quantity - have);
        }
    }

    /// <summary>The code to ask couriers for when a part of a blood dish is missing (one variant of a wildcard part).</summary>
    public static string PartRequestCode(CraftingRecipeIngredient part)
    {
        string code = part.Code.ToString();
        if (part.MatchingType == EnumRecipeMatchType.Exact) return code;
        if (part.AllowedVariants is { Length: > 0 } allowed) return code.Replace("*", allowed[0]);
        return code;
    }

    /// <summary>Makes the blood dish from what the cook carries: the parts, and the blood from its bucket or jug. The dish goes into the hut storage.</summary>
    public bool MakeBloodDish(Colony colony, Building hut, CitizenRecord cook, BloodRecipe recipe)
    {
        if (BloodCarried(cook) < recipe.Litres - 0.001f || !HasSawInputs(cook, recipe.Parts)) return false;
        if (!SawCraftInputs(colony, cook, recipe.Parts)) return false;
        // The blood, from the fullest bucket or jug first.
        var items = PackItems(cook);
        float left = recipe.Litres;
        foreach (var vessel in items.Where(s => BloodIn(s) > 0).OrderByDescending(BloodIn).ToList())
        {
            if (left <= 0.001f) break;
            var box = (BlockLiquidContainerBase)vessel.Collectible;
            var taken = box.TryTakeLiquid(vessel, left);
            if (taken != null) left -= LitresOf(taken);
        }
        SavePack(colony, cook, items);
        var made = recipe.Output.Clone();
        StoreCuts(colony, hut, new[] { made });
        AddStat(hut, "blooddish:" + recipe.Output.Collectible.Code.Path);
        Mod.Logger.Notification("[butchering] {0}: {1} made {2} with {3:0.#} L of blood", BuildingName(hut), cook.Name, recipe.Output.GetName(), recipe.Litres);
        return true;
    }

    // ---- Clean offal --------------------------------------------------------------------------

    public static bool IsBloodyOffal(ItemStack s) => s.Collectible.Code.Domain == "butchering" && s.Collectible.Code.Path == "offal-bloody";
    public static bool IsCleanOffal(ItemStack s) => s.Collectible.Code.Domain == "butchering" && s.Collectible.Code.Path == "offal-clean";

    /// <summary>True when the Cook cleans offal: the Butchering mod is in and config CookCleansOffal.</summary>
    public bool CookCleansOffal => ButcheringMod && Config.CookCleansOffal;

    /// <summary>
    /// The barrels by the Cook's Hut the cook may clean offal in: not sealed, holding nothing, or only water and
    /// bloody or clean offal. Barrels the cook brews in are left alone.
    /// </summary>
    public List<BlockEntityBarrel> OffalBarrels(Building cookHut) =>
        AllNear<BlockEntityBarrel>(cookHut.HutPos, Math.Max(1, Config.CookBrewRadius))
            .Where(b => (b.Inventory[1].Empty || IsWater(b.Inventory[1].Itemstack))
                && (b.Inventory[0].Empty || IsBloodyOffal(b.Inventory[0].Itemstack) || IsCleanOffal(b.Inventory[0].Itemstack)))
            .ToList();

    /// <summary>
    /// At an offal barrel: pours in the water the cook carries (1 litre for each piece), adds the bloody offal and
    /// seals the barrel once the game finds the recipe. Returns the pieces put in.
    /// </summary>
    public int SoakOffal(Colony colony, Building hut, CitizenRecord cook, BlockEntityBarrel barrel)
    {
        if (barrel.Sealed || !barrel.Inventory[0].Empty && !IsBloodyOffal(barrel.Inventory[0].Itemstack)) return 0;
        var items = PackItems(cook);
        int offal = items.Where(IsBloodyOffal).Sum(s => s.StackSize);
        int water = (int)Math.Floor(CookWaterLitres(cook) + BarrelLitres(barrel) + 0.001f);
        int pieces = Math.Min(Math.Min(offal, water), Math.Max(1, Config.CookOffalBatch));
        if (pieces <= 0) return 0;
        float wantWater = Math.Max(0, pieces - BarrelLitres(barrel));
        if (wantWater > 0.001f && PourWater(barrel, CookWaterLitres(cook), pieces) is var poured && poured > 0)
        {
            // The water came out of the cook's buckets.
            float left = poured;
            foreach (var s in items.Where(IsWaterVessel).ToList())
            {
                if (left <= 0.001f) break;
                var box = (BlockLiquidContainerBase)s.Collectible;
                var taken = box.TryTakeLiquid(s, left);
                if (taken != null) left -= LitresOf(taken);
            }
        }
        if (BarrelLitres(barrel) < pieces - 0.001f)
        {
            SavePack(colony, cook, items);
            return 0;
        }
        int put = 0;
        foreach (var s in items.Where(IsBloodyOffal).ToList())
        {
            int take = Math.Min(s.StackSize, pieces - put);
            if (take <= 0) break;
            if (barrel.Inventory[0].Empty)
            {
                var part = s.Clone();
                part.StackSize = take;
                barrel.Inventory[0].Itemstack = part;
            }
            else barrel.Inventory[0].Itemstack.StackSize += take;
            s.StackSize -= take;
            put += take;
        }
        items.RemoveAll(s => s.StackSize <= 0);
        SavePack(colony, cook, items);
        barrel.Inventory[0].MarkDirty();
        barrel.Inventory[1].MarkDirty();
        barrel.MarkDirty(true);
        if (barrel.CurrentRecipe != null && IsCleanOffal(barrel.CurrentRecipe.Output?.ResolvedItemStack ?? new ItemStack()))
        {
            barrel.SealBarrel();
            barrel.MarkDirty(true);
            Mod.Logger.Notification("[butchering] {0}: {1} put {2} bloody offal to soak (24 h)", BuildingName(hut), cook.Name, put);
        }
        return put;
    }

    /// <summary>Takes the clean offal out of a barrel that has finished, into the Cook's Hut storage. Returns how many.</summary>
    public int TakeCleanOffal(Colony colony, Building hut, BlockEntityBarrel barrel)
    {
        var slot = barrel.Inventory[0];
        if (barrel.Sealed || slot.Empty || !IsCleanOffal(slot.Itemstack)) return 0;
        var clean = slot.TakeOutWhole();
        int n = clean.StackSize;
        slot.MarkDirty();
        barrel.MarkDirty(true);
        StoreCuts(colony, hut, new[] { clean });
        return n;
    }
}
