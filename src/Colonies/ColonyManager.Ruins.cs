using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// Ruins to loot (0.224.0, Test 10 D3, PlaguePhreak 05:31; written for Better Ruins, works on the game's own ruins too).
/// On its stops the Explorer notes ruins: chests, crates, trunks, barrels, storage vessels and baskets (all vanilla
/// blocks, filled by the game's loot randomizers) and cracked vessels, with aged or ruined blocks round them. Each ruin
/// gets a Ruins (or Megastructure) marker that says "N containers left" or "Looted". The Explorer goes back, empties
/// every container, brings the empty chests, trunks, crates and baskets home too (Q10), and takes the loot to the
/// Warehouse (else the Town Hall); lore books go to the Town Hall (Q13). It makes as many trips as it takes.
/// Megastructures only with a guard along (Q11). Broken translocators are left alone (Q14). Ruins up to
/// ExplorerMaxRadius (10,000 blocks, Q12) away; far land loads round the explorer as it walks (FarWork).
/// </summary>
public partial class ColonyManager
{
    static readonly string[] RuinContainerStarts = { "chest-", "chest", "labeledchest", "crate", "trunk", "barrel", "storagevessel", "stationarybasket", "lootvessel" };

    /// <summary>A container a ruin may hold, or a cracked vessel.</summary>
    static bool IsRuinContainer(Block block)
    {
        string path = block.Code?.Path ?? "";
        if (block.Code?.Domain is not ("game" or "betterruins")) return false;
        return RuinContainerStarts.Any(path.StartsWith);
    }

    /// <summary>Blocks that tell a ruin from a player's own camp: aged, ruined, cracked, mossy, rotten.</summary>
    static bool IsAgedBlock(Block block)
    {
        string path = block.Code?.Path ?? "";
        return path.Contains("aged") || path.Contains("ruin") || path.Contains("cracked") || path.Contains("mossy") || path.Contains("rotten")
            || path.StartsWith("lootvessel") || path.Contains("broken") || path.StartsWith("cobweb") || path.StartsWith("spiderweb");
    }

    /// <summary>The game's loot randomizer items (left in place: they become loot only when a player opens the chest).</summary>
    static bool IsRandomizer(ItemStack s) => s.Collectible.Code.Path.StartsWith("randomizer") || s.Collectible.GetType().Name.Contains("Randomizer");

    public static bool IsLoreBook(ItemStack s) => s.Collectible.Code.Path.StartsWith("lore-");

    /// <summary>
    /// At an Explorer stop: containers round it that stand in a ruin (aged blocks near, far from the colony, on land
    /// the colony may work) are added to the ruin they belong to, or start a new one, and its marker is updated.
    /// </summary>
    public void LookForRuinContainers(Colony colony, Building hut, BlockPos center, int radius)
    {
        if (!Config.ExplorerLootsRuins || hut.MarkersOff.Contains("landmarks")) return;
        if (CloseToColony(colony, center, Math.Max(16, Config.RuinKeepFromColony))) return;
        var ba = sapi.World.BlockAccessor;
        var found = new List<BlockPos>();
        ba.WalkBlocks(center.AddCopy(-radius, -16, -radius), center.AddCopy(radius, 24, radius), (block, x, y, z) =>
        {
            if (found.Count < 200 && IsRuinContainer(block)) found.Add(new BlockPos(x, y, z, center.dimension));
        });
        if (found.Count == 0) return;
        var touched = new HashSet<RuinSite>();
        foreach (var pos in found)
        {
            if (CloseToColony(colony, pos, Math.Max(16, Config.RuinKeepFromColony)) || !CanWorkAt(colony, pos)) continue;
            if (colony.Ruins.Any(r => r.Left.Any(p => p.Equals(pos)))) continue;
            if (Config.RuinNeedsAgedBlocks && !AgedNear(ba, pos)) continue;
            int group = Math.Max(16, Config.RuinGroupRadius);
            var site = colony.Ruins.FirstOrDefault(r => Math.Abs(r.Center.X - pos.X) <= group && Math.Abs(r.Center.Z - pos.Z) <= group);
            if (site == null)
            {
                site = new RuinSite { Id = colony.NextRuinId++, Center = pos.Copy(), FoundDays = sapi.World.Calendar.TotalDays, MinX = pos.X, MaxX = pos.X, MinZ = pos.Z, MaxZ = pos.Z };
                colony.Ruins.Add(site);
            }
            site.Left.Add(pos.Copy());
            site.MinX = Math.Min(site.MinX, pos.X); site.MaxX = Math.Max(site.MaxX, pos.X);
            site.MinZ = Math.Min(site.MinZ, pos.Z); site.MaxZ = Math.Max(site.MaxZ, pos.Z);
            touched.Add(site);
        }
        foreach (var site in touched)
        {
            bool wasMega = site.Mega;
            site.Mega = site.Left.Count + site.Emptied >= Math.Max(2, Config.RuinMegaContainers)
                || site.MaxX - site.MinX >= Config.RuinMegaSpan || site.MaxZ - site.MinZ >= Config.RuinMegaSpan;
            if (site.Mega && !wasMega) Mod.Logger.Notification("[createacolony] [ruins] {0}: the ruin at {1} is a megastructure: the Explorer only goes with a guard", colony.Name, site.Center.ToLocalPosition(sapi));
            UpdateRuinMarker(colony, hut, site);
            Mod.Logger.Notification("[createacolony] [ruins] {0}: ruin {1} at {2}: {3} container(s) to empty", colony.Name, site.Id, site.Center.ToLocalPosition(sapi), site.Left.Count);
        }
        MarkDirty(colony);
    }

    /// <summary>True when an aged or ruined block lies within 6 blocks.</summary>
    static bool AgedNear(IBlockAccessor ba, BlockPos pos)
    {
        bool aged = false;
        ba.WalkBlocks(pos.AddCopy(-6, -3, -6), pos.AddCopy(6, 4, 6), (block, x, y, z) => { if (!aged && IsAgedBlock(block)) aged = true; });
        return aged;
    }

    /// <summary>Puts the ruin's marker on the map, or renames it: "Ruin: 5 containers left", "Megastructure: Looted".</summary>
    void UpdateRuinMarker(Colony colony, Building? hut, RuinSite site)
    {
        string title = Lang.Get(site.Mega ? "createacolony:ruin-mega-title" : "createacolony:ruin-title",
            site.Left.Count == 0 ? Lang.Get("createacolony:ruin-looted") : Lang.Get("createacolony:ruin-left", site.Left.Count));
        var marker = site.MarkerId == 0 ? null : colony.Markers.Find(m => m.MarkerId == site.MarkerId);
        if (marker == null)
        {
            var at = site.Center.ToVec3d().Add(0.5, 0.5, 0.5);
            // A Ruins marker already near (the explorer saw the cracked vessels first) becomes this ruin's marker.
            marker = colony.Markers.Where(m => m.Kind == "landmark-ruins").OrderBy(m => (m.X - at.X) * (m.X - at.X) + (m.Z - at.Z) * (m.Z - at.Z))
                .FirstOrDefault(m => (m.X - at.X) * (m.X - at.X) + (m.Z - at.Z) * (m.Z - at.Z) < 48 * 48);
            if (marker == null && AddMarker(colony, hut, "landmark-ruins", at, title)) marker = colony.Markers[^1];
            if (marker == null) return;
            site.MarkerId = marker.MarkerId;
        }
        if (marker.Title == title) return;
        marker.Title = title;
        ShareMarkers(colony);
    }

    /// <summary>
    /// The ruin the explorer should loot next: one with containers left, within ExplorerMaxRadius of the hut, nearest
    /// the hut first. Megastructures only when withGuard.
    /// </summary>
    public RuinSite? NextRuinSite(Colony colony, Building hut, bool withGuard)
    {
        long max = (long)Math.Max(100, Config.ExplorerMaxRadius);
        return colony.Ruins.Where(r => r.Left.Count > 0 && (!r.Mega || withGuard))
            .Where(r => (long)(r.Center.X - hut.HutPos.X) * (r.Center.X - hut.HutPos.X) + (long)(r.Center.Z - hut.HutPos.Z) * (r.Center.Z - hut.HutPos.Z) <= max * max)
            .OrderBy(r => r.Center.HorDistanceSqTo(hut.HutPos.X, hut.HutPos.Z)).FirstOrDefault();
    }

    /// <summary>The site's next container, nearest the explorer. Ones already gone (in loaded land) are struck off.</summary>
    public BlockPos? NextRuinContainer(Colony colony, RuinSite site, BlockPos from, System.Func<BlockPos, bool> skip)
    {
        var ba = sapi.World.BlockAccessor;
        foreach (var pos in site.Left.ToList())
        {
            if (ba.GetChunkAtBlockPos(pos) == null) continue;
            if (!IsRuinContainer(ba.GetBlock(pos)))
            {
                site.Left.Remove(pos);
                site.Emptied++;
            }
        }
        if (site.Left.Count == 0) UpdateRuinMarker(colony, null, site);
        return site.Left.Where(p => !skip(p)).OrderBy(p => p.DistanceSqTo(from.X, from.Y, from.Z)).FirstOrDefault();
    }

    /// <summary>
    /// Empties one container into the explorer's pack and, once it is empty, brings the container itself (Q10); breaks
    /// a cracked vessel for its loot. False when nothing could be taken (pack full).
    /// </summary>
    public bool LootRuinContainer(Colony colony, Building hut, CitizenRecord worker, RuinSite site, BlockPos pos)
    {
        var ba = sapi.World.BlockAccessor;
        var block = ba.GetBlock(pos);
        if (!IsRuinContainer(block))
        {
            site.Left.RemoveAll(p => p.Equals(pos));
            site.Emptied++;
            UpdateRuinMarker(colony, hut, site);
            return true;
        }
        var taken = new List<ItemStack>();
        bool full = false;
        if (IsLootVessel(block))
        {
            ItemStack[] drops;
            try { drops = block.GetDrops(sapi.World, pos, null) ?? Array.Empty<ItemStack>(); }
            catch (Exception e)
            {
                sapi.Logger.Warning("[createacolony] [ruins] Could not take the loot of {0} at {1}, left alone: {2}", block.Code, pos, e.Message);
                site.Left.RemoveAll(p => p.Equals(pos));
                return false;
            }
            BreakQuietly(pos);
            foreach (var d in drops.Where(d => d != null && d.StackSize > 0))
            {
                taken.Add(d.Clone());
                AddToPack(colony, worker, d, toolBar: false);
                if (d.StackSize > 0) sapi.World.SpawnItemEntity(d, pos.ToVec3d().Add(0.5, 0.5, 0.5));
            }
        }
        else if (ba.GetBlockEntity(pos) is BlockEntityContainer box)
        {
            foreach (var slot in box.Inventory)
            {
                if (slot.Empty || IsRandomizer(slot.Itemstack)) continue;
                var stack = slot.TakeOutWhole();
                int had = stack.StackSize;
                AddToPack(colony, worker, stack, toolBar: false);
                if (had - stack.StackSize > 0) { var t = stack.Clone(); t.StackSize = had - stack.StackSize; taken.Add(t); }
                if (stack.StackSize > 0)
                {
                    slot.Itemstack = stack;
                    full = true;
                }
                slot.MarkDirty();
                if (full) break;
            }
            box.MarkDirty(true);
            if (!full && box.Inventory.All(s => s.Empty || IsRandomizer(s.Itemstack)))
            {
                // Empty: the chest, trunk, crate or basket comes home too.
                var item = Config.RuinTakeContainers ? block.OnPickBlock(sapi.World, pos) : null;
                if (item != null)
                {
                    var copy = item.Clone();
                    AddToPack(colony, worker, item, toolBar: false);
                    if (item.StackSize > 0) full = true;
                    else
                    {
                        ba.SetBlock(0, pos);
                        ba.TriggerNeighbourBlockUpdate(pos);
                        taken.Add(copy);
                    }
                }
                if (!full) site.Left.RemoveAll(p => p.Equals(pos));
                if (!full) site.Emptied++;
            }
        }
        else
        {
            site.Left.RemoveAll(p => p.Equals(pos));
            site.Emptied++;
        }
        if (IsLootVessel(block))
        {
            site.Left.RemoveAll(p => p.Equals(pos));
            site.Emptied++;
        }
        AddStat(hut, "looted");
        UpdateRuinMarker(colony, hut, site);
        Mod.Logger.Notification("[createacolony] [ruins] {0}: {1} emptied a {2} at {3}: {4}; {5} left in this ruin", colony.Name, worker.Name, block.Code?.Path,
            pos.ToLocalPosition(sapi), taken.Count == 0 ? "nothing" : StackList(taken), site.Left.Count);
        MarkDirty(colony);
        return taken.Count > 0 || !full;
    }

    /// <summary>Where the explorer's ruin loot goes: lore books to the Town Hall, the rest to the Warehouse (else the Town Hall).</summary>
    public BlockEntityContainer? RuinLootStore(Colony colony, CitizenRecord worker, Vec3d from, List<ItemStack> loot, out bool lore)
    {
        lore = loot.Any(IsLoreBook);
        if (lore && GetBuilding(colony, colony.TownHallPos) is { } townHall && HutStorage(colony, townHall).FirstOrDefault(c => c.Inventory.Any(s => s.Empty)) is { } thChest)
            return thChest;
        lore = false;
        return LootStore(colony, from, loot.Where(s => !IsLoreBook(s)).ToList());
    }

    // ---- Megastructures: a guard goes along (Q11) ---------------------------------------------------------------

    /// <summary>Explorer's Huts whose explorer is on a megastructure trip, so a towerless guard escorts it.</summary>
    public readonly HashSet<int> MegaTripHuts = new();

    /// <summary>Q12: how far an Explorer's Hut's explorer goes now: its work area, grown once all of it is seen.</summary>
    public int ExplorerRange(Building hut, int baseRange) => Math.Min(Math.Max(baseRange, Config.ExplorerMaxRadius), Math.Max(baseRange, hut.ExplorerReach));
}
