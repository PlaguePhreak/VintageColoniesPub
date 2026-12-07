using System.Collections.Generic;
using System.Linq;
using CreateAColony.Colonies;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using ItemMatch = System.Func<Vintagestory.API.Common.ItemStack, bool>;

namespace CreateAColony.Settlers;

/// <summary>
/// 0.217.8 (PlaguePhreak, 6 Dec 06:49-06:52): with the Butchering mod the Cook makes the blood dishes whenever it can
/// (ColonyManager.BloodCooking.cs), taking the blood only for the dish from the Butcher's barrel (or a bucket of it
/// an apprentice brought), and cleans the Butcher's bloody offal in a water barrel by the hut.
/// </summary>
public partial class AiTaskSettlerCook
{
    ColonyManager.BloodRecipe? bloodDish;
    bool offalWork;

    bool KeepsForBlood(ItemStack stack)
    {
        var m = manager!;
        if (bloodDish != null && (bloodDish.Parts.IsInput(stack) || m.IsBloodVessel(stack))) return true;
        return offalWork && (ColonyManager.IsBloodyOffal(stack) || ColonyManager.IsWaterVessel(stack));
    }

    bool PlanBlood(Colony colony, CitizenRecord citizen, Building hut, List<BlockEntityContainer> storage)
    {
        var m = manager!;
        bloodDish = null;
        if (!m.ButcheringMod || !m.Config.CookMakesBloodDishes) return false;
        var dish = m.NextBloodDish(colony, hut, citizen);
        if (dish == null)
        {
            m.AskForBloodParts(colony, hut, citizen);
            return false;
        }
        bloodDish = dish;
        bool blood = m.BloodCarried(citizen) >= dish.Litres - 0.001f;
        if (blood && m.HasSawInputs(citizen, dish.Parts))
        {
            work = Work.BloodMake;
            workRange = 2.5f;
            SetStatus("blood-cooking");
            return GoWork(storage[0].Pos);
        }
        // The parts first: blood is only fetched once the rest of the dish is at hand.
        var stores = storage.Concat(m.WarehouseContainers(colony)).ToList();
        foreach (var (part, quantity) in dish.Parts.Inputs)
        {
            ItemMatch fits = s => part.SatisfiesAsIngredient(s, false);
            int missing = quantity - m.PackCount(citizen, fits);
            if (missing <= 0) continue;
            var chest = stores.FirstOrDefault(c => !IsUnreachable(c.Pos) && c.Inventory.Any(s => !s.Empty && fits(s.Itemstack)));
            if (chest != null && !m.PackFull(citizen))
            {
                SetStatus("blood-fetching");
                return FetchSupplies(chest.Pos, fits, missing);
            }
            bloodDish = null;
            return false;
        }
        if (blood) return false;
        // A bucket of blood in the hut (an apprentice brought it, or one left from before).
        var bucket = storage.FirstOrDefault(c => !IsUnreachable(c.Pos) && c.Inventory.Any(s => !s.Empty && m.BloodIn(s.Itemstack) >= dish.Litres - 0.001f));
        if (bucket != null && !m.PackFull(citizen))
        {
            SetStatus("blood-fetching");
            return FetchSupplies(bucket.Pos, s => m.BloodIn(s) >= dish.Litres - 0.001f, 1);
        }
        // An apprentice at work fetches the blood: the cook goes on with other work.
        if (m.ApprenticeOf(colony, hut) is { } apprentice && m.ApprenticeWorksNow(colony, apprentice))
        {
            bloodDish = null;
            return false;
        }
        var barrel = m.BloodBarrels(colony, dish.Litres, hut.HutPos).FirstOrDefault(b => !IsUnreachable(b.Pos));
        if (barrel == null) { bloodDish = null; return false; }
        if (!m.PackItems(citizen).Any(m.IsBloodVessel))
        {
            var vessel = storage.FirstOrDefault(c => !IsUnreachable(c.Pos) && c.Inventory.Any(s => !s.Empty && m.IsBloodVessel(s.Itemstack) && m.BloodIn(s.Itemstack) == 0));
            if (vessel == null || m.PackFull(citizen))
            {
                m.EnsureCookRequest(colony, hut, "game:woodbucket", 1);
                bloodDish = null;
                return false;
            }
            SetStatus("blood-bucket");
            return FetchSupplies(vessel.Pos, s => m.IsBloodVessel(s) && m.BloodIn(s) == 0, 1);
        }
        work = Work.BloodDraw;
        workRange = 2.5f;
        SetStatus("blood-drawing");
        return GoWork(barrel.Pos);
    }

    bool PlanOffal(Colony colony, CitizenRecord citizen, Building hut, List<BlockEntityContainer> storage)
    {
        var m = manager!;
        offalWork = false;
        if (!m.CookCleansOffal) return false;
        var barrels = m.OffalBarrels(hut).Where(b => !IsUnreachable(b.Pos)).ToList();
        if (barrels.Count == 0) return false;
        // Clean offal ready: out it comes.
        if (barrels.FirstOrDefault(b => !b.Sealed && !b.Inventory[0].Empty && ColonyManager.IsCleanOffal(b.Inventory[0].Itemstack)) is { } done)
        {
            work = Work.OffalTake;
            workRange = 2.5f;
            SetStatus("offal-taking");
            return GoWork(done.Pos);
        }
        var free = barrels.FirstOrDefault(b => !b.Sealed && b.Inventory[0].Empty);
        if (free == null) return false;
        int carried = m.PackCount(citizen, ColonyManager.IsBloodyOffal);
        var stores = storage.Concat(m.WarehouseContainers(colony)).ToList();
        int batch = System.Math.Max(1, m.Config.CookOffalBatch);
        if (carried == 0)
        {
            var chest = stores.FirstOrDefault(c => !IsUnreachable(c.Pos) && c.Inventory.Any(s => !s.Empty && ColonyManager.IsBloodyOffal(s.Itemstack)));
            if (chest == null)
            {
                // The Butcher's Hut keeps it: ask for it to come over.
                if (colony.Buildings.Any(b => b.Type == BuildingTypes.Butcher && !b.Removing)) m.EnsureCookRequest(colony, hut, "butchering:offal-bloody", 4);
                return false;
            }
            if (m.PackFull(citizen)) return false;
            offalWork = true;
            SetStatus("offal-fetching");
            return FetchSupplies(chest.Pos, ColonyManager.IsBloodyOffal, batch);
        }
        offalWork = true;
        int pieces = System.Math.Min(carried, batch);
        float water = m.CookWaterLitres(citizen) + ColonyManager.BarrelLitres(free);
        if (water >= pieces - 0.001f)
        {
            work = Work.OffalSoak;
            workRange = 2.5f;
            SetStatus("offal-soaking");
            return GoWork(free.Pos);
        }
        // Water for the barrel, from the water near the hut.
        if (!m.PackItems(citizen).Any(ColonyManager.IsWaterVessel))
        {
            var vessel = m.KitchenStores(colony, hut).FirstOrDefault(c => !IsUnreachable(c.Pos) && c.Inventory.Any(s => !s.Empty && ColonyManager.IsWaterVessel(s.Itemstack)));
            if (vessel == null || m.PackFull(citizen))
            {
                m.EnsureCookRequest(colony, hut, "game:woodbucket", 1);
                offalWork = false;
                return false;
            }
            SetStatus("fetching-bucket");
            return FetchSupplies(vessel.Pos, ColonyManager.IsWaterVessel, 1);
        }
        var spot = m.WashWater(colony, hut.HutPos);
        if (spot == null || IsUnreachable(spot)) { offalWork = false; return false; }
        work = Work.Water;
        SetStatus("fetching-water");
        return GoWork(spot);
    }

    /// <summary>The work of the blood and offal steps. True when the step was one of them.</summary>
    bool DoBloodWork(Colony colony, CitizenRecord citizen, Building hut)
    {
        var m = manager!;
        switch (work)
        {
            case Work.BloodMake:
                if (bloodDish != null && m.MakeBloodDish(colony, hut, citizen, bloodDish))
                {
                    if (m.SkillForJob(Jobs.Cook) is { } skill) m.AddSkillXp(colony, citizen, skill.Code, skill.XpPerWork);
                }
                bloodDish = null;
                return true;
            case Work.BloodDraw:
                if (bloodDish == null || entity.World.BlockAccessor.GetBlockEntity(target) is not BlockEntityBarrel barrel
                    || m.DrawBlood(colony, citizen, barrel, bloodDish.Litres - m.BloodCarried(citizen)) <= 0) MarkUnreachable(target);
                return true;
            case Work.OffalSoak:
                if (entity.World.BlockAccessor.GetBlockEntity(target) is not BlockEntityBarrel soak || m.SoakOffal(colony, hut, citizen, soak) == 0) MarkUnreachable(target);
                return true;
            case Work.OffalTake:
                if (entity.World.BlockAccessor.GetBlockEntity(target) is BlockEntityBarrel taken) m.TakeCleanOffal(colony, hut, taken);
                return true;
        }
        return false;
    }
}
