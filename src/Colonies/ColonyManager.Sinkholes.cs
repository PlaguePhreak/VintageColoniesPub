using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// Design "filling sinkhole mouths" (PlaguePhreak 06:22-06:23, Test 6 doc; bug 68): the Builder caps every open drop into
/// the caves inside the colony's claim, so nobody falls 30-40 blocks down. Only the top SinkholePlugDepth layers are
/// filled, flush with the ground round the mouth, and only with soil (gravel falls). Once the colony has a Miner's or
/// Explorer's Hut, the mouth nearest that hut stays open as the colony's way into the caves.
/// </summary>
public partial class ColonyManager
{
    sealed class SinkholeMouth
    {
        public List<(int X, int Z)> Columns = new();
        public int GroundY;
        public BlockPos Center = null!;
    }

    readonly Dictionary<string, (double AtHours, List<SinkholeMouth> Mouths)> sinkholes = new();

    static bool IsPlugSoil(ItemStack s) => s?.Block != null && s.Collectible.Code.Path.StartsWith("soil-");

    /// <summary>The open drops to caves inside the claim, looked for again every SinkholeScanHours.</summary>
    List<SinkholeMouth> SinkholeMouths(Colony colony)
    {
        double now = sapi.World.Calendar.TotalHours;
        if (sinkholes.TryGetValue(colony.ColonyId, out var cached) && now - cached.AtHours < Math.Max(1, Config.SinkholeScanHours)) return cached.Mouths;
        var ba = sapi.World.BlockAccessor;
        var th = colony.TownHallPos;
        int r = Math.Max(16, colony.ClaimRadius);
        int depth = Math.Max(4, Config.SinkholeMinDepth);
        var open = new HashSet<(int, int)>();
        var heights = new Dictionary<(int, int), int>();
        // 0.218.2 (double-check): buildings, mine shafts and their surroundings are never a sinkhole, and the ground
        // height leaves out trees and roofs. Before, the rain map was used: a column between tall trees or beside a
        // house looked like the bottom of a funnel, and the plug would have been laid up in the air.
        var keepOut = colony.Buildings.Where(b => !b.Removing).Select(b =>
        {
            var f = Footprint(b);
            return (X1: f.X1 - 3, Z1: f.Z1 - 3, X2: f.X2 + 3, Z2: f.Z2 + 3);
        }).Concat(colony.Buildings.Where(b => b.ShaftPos != null).Select(b => (X1: b.ShaftPos!.X - 8, Z1: b.ShaftPos.Z - 8, X2: b.ShaftPos.X + 8, Z2: b.ShaftPos.Z + 8)))
            .ToList();
        bool KeptOut(int x, int z) => keepOut.Any(k => x >= k.X1 && x <= k.X2 && z >= k.Z1 && z <= k.Z2);
        int H(int x, int z)
        {
            if (heights.TryGetValue((x, z), out int h)) return h;
            h = ba.GetChunkAtBlockPos(x, th.Y, z) == null || KeptOut(x, z) ? int.MinValue : NaturalGroundY(x, z, th.dimension);
            heights[(x, z)] = h;
            return h;
        }
        var pos = new BlockPos(th.dimension);
        for (int dx = -r; dx <= r; dx++)
        for (int dz = -r; dz <= r; dz++)
        {
            if (dx * dx + dz * dz > r * r) continue;
            int x = th.X + dx, z = th.Z + dz;
            int h = H(x, z);
            if (h == int.MinValue) continue;
            // Ground round about, 5 blocks away: a funnel is lower than the ground on at least 3 of the 4 sides
            // (a valley or the foot of a cliff only on 2).
            var around = new[] { H(x + 5, z), H(x - 5, z), H(x, z + 5), H(x, z - 5) }.Where(v => v != int.MinValue).OrderByDescending(v => v).ToList();
            if (around.Count < 4 || around[2] - h < depth) continue;
            pos.Set(x, h, z);
            if (ba.GetBlock(pos, BlockLayersAccess.Fluid).IsLiquid() || ba.GetBlock(pos.UpCopy(), BlockLayersAccess.Fluid).IsLiquid()) continue;
            if (!InClaim(colony, pos.UpCopy())) continue;
            open.Add((x, z));
        }
        var mouths = new List<SinkholeMouth>();
        var seen = new HashSet<(int, int)>();
        foreach (var start in open)
        {
            if (!seen.Add(start)) continue;
            var mouth = new SinkholeMouth();
            var queue = new Queue<(int X, int Z)>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                mouth.Columns.Add(c);
                foreach (var n in new[] { (c.X + 1, c.Z), (c.X - 1, c.Z), (c.X, c.Z + 1), (c.X, c.Z - 1) })
                    if (open.Contains(n) && seen.Add(n)) queue.Enqueue(n);
            }
            if (mouth.Columns.Count < 2) continue;
            // The ground the plug is flush with: the usual height of the columns just outside the mouth.
            var cols = new HashSet<(int, int)>(mouth.Columns);
            var rim = mouth.Columns.SelectMany(c => new[] { (c.X + 1, c.Z), (c.X - 1, c.Z), (c.X, c.Z + 1), (c.X, c.Z - 1) })
                .Where(n => !cols.Contains(n)).Select(n => H(n.Item1, n.Item2)).Where(v => v != int.MinValue).OrderBy(v => v).ToList();
            if (rim.Count == 0) continue;
            mouth.GroundY = rim[rim.Count / 2];
            int cx = (int)Math.Round(mouth.Columns.Average(c => c.X)), cz = (int)Math.Round(mouth.Columns.Average(c => c.Z));
            mouth.Center = new BlockPos(cx, mouth.GroundY, cz, th.dimension);
            mouths.Add(mouth);
        }
        sinkholes[colony.ColonyId] = (now, mouths);
        if (mouths.Count > 0) Mod.Logger.Notification("[createacolony] [sinkholes] {0}: {1} open drop(s) into caves inside the claim: {2}", colony.Name, mouths.Count,
            string.Join("; ", mouths.Select(m => m.Center.ToLocalPosition(sapi) + " (" + m.Columns.Count + " columns)")));
        return mouths;
    }

    /// <summary>
    /// The top of the natural ground in a column: the first soil, stone, gravel, sand or ore from the rain map height
    /// down (trees, snow, plants and anything built are passed over). int.MinValue when none within 48 blocks.
    /// </summary>
    int NaturalGroundY(int x, int z, int dimension)
    {
        var ba = sapi.World.BlockAccessor;
        var p = new BlockPos(x, 0, z, dimension);
        int top = ba.GetRainMapHeightAt(p);
        for (int y = top; y > top - 48 && y > 0; y--)
        {
            p.Y = y;
            var block = ba.GetBlock(p);
            if (block.BlockMaterial is EnumBlockMaterial.Soil or EnumBlockMaterial.Stone or EnumBlockMaterial.Gravel
                or EnumBlockMaterial.Sand or EnumBlockMaterial.Ore)
                return ba.GetBlockEntity(p) == null ? y : int.MinValue; // a block entity is something placed: leave the column out
        }
        return int.MinValue;
    }

    /// <summary>The mouths to fill: all of them, except the one kept as the way into the caves once a Miner's or Explorer's Hut exists.</summary>
    List<SinkholeMouth> MouthsToFill(Colony colony)
    {
        var mouths = SinkholeMouths(colony);
        var caveHut = colony.Buildings.Where(b => !b.Removing && (b.Type == BuildingTypes.Miner || b.Type == BuildingTypes.Explorer)).Select(b => b.HutPos).FirstOrDefault();
        if (caveHut == null || mouths.Count == 0) return mouths;
        var keep = mouths.OrderBy(m => m.Center.HorDistanceSqTo(caveHut.X, caveHut.Z)).First();
        return mouths.Where(m => m != keep).ToList();
    }

    /// <summary>
    /// The next air block of a plug to fill with soil: the lowest plug layer first, and only next to something solid
    /// (the mouth's side or soil already laid), nearest the builder. Null when every plug is done.
    /// </summary>
    public BlockPos? NextSinkholeCell(Colony colony, Vec3d from, ICollection<BlockPos> skip)
    {
        if (!Config.BuilderFillsSinkholes) return null;
        var ba = sapi.World.BlockAccessor;
        int plug = Math.Max(1, Config.SinkholePlugDepth);
        BlockPos? best = null;
        double bestScore = double.MaxValue;
        var p = new BlockPos(colony.TownHallPos.dimension);
        foreach (var mouth in MouthsToFill(colony))
        {
            for (int y = mouth.GroundY - plug + 1; y <= mouth.GroundY; y++)
            {
                foreach (var (x, z) in mouth.Columns)
                {
                    p.Set(x, y, z);
                    var block = ba.GetBlock(p);
                    if (block.Replaceable < 6000) continue;
                    if (ba.GetBlock(p, BlockLayersAccess.Fluid).IsLiquid() || skip.Contains(p) || NearBuilding(colony, p)) continue;
                    bool supported = BlockFacing.ALLFACES.Where(f => f != BlockFacing.UP).Any(f =>
                    {
                        var n = p.AddCopy(f);
                        return ba.GetBlock(n).GetCollisionBoxes(ba, n) is { Length: > 0 };
                    });
                    if (!supported) continue;
                    double score = (y - mouth.GroundY + plug) * 10000 + p.DistanceSqTo(from.X, from.Y, from.Z);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = p.Copy();
                    }
                }
                if (best != null) return best; // finish a layer before the one above
            }
        }
        return best;
    }

    /// <summary>Soil still needed for every plug, for the Builder's request.</summary>
    public int SinkholeSoilNeeded(Colony colony)
    {
        var ba = sapi.World.BlockAccessor;
        int plug = Math.Max(1, Config.SinkholePlugDepth), n = 0;
        var p = new BlockPos(colony.TownHallPos.dimension);
        foreach (var mouth in MouthsToFill(colony))
            for (int y = mouth.GroundY - plug + 1; y <= mouth.GroundY; y++)
                foreach (var (x, z) in mouth.Columns)
                {
                    p.Set(x, y, z);
                    if (ba.GetBlock(p).Replaceable >= 6000 && !ba.GetBlock(p, BlockLayersAccess.Fluid).IsLiquid()) n++;
                }
        return n;
    }

    /// <summary>Asks for soil for the plugs at the Builder's Hut, once at a time (at most SinkholeSoilAsk at once).</summary>
    public void EnsureSinkholeSoilRequest(Colony colony, Building builderHut)
    {
        var chest = HutStorage(colony, builderHut).FirstOrDefault();
        if (chest == null) return;
        const string code = "game:soil-*";
        string tag = RequestTag(builderHut);
        if (colony.Requests.Any(r => r.RequestedBy == tag && r.ItemCode == code)) return;
        int need = Math.Min(Math.Max(1, Config.SinkholeSoilAsk), SinkholeSoilNeeded(colony));
        if (need > 0) AddRequest(colony, code, need, chest.Pos, tag);
    }

    /// <summary>Lays one soil block from the builder's pack into the plug. False when it has none or the spot is taken.</summary>
    public bool FillSinkholeCell(Colony colony, CitizenRecord builder, BlockPos cell)
    {
        var ba = sapi.World.BlockAccessor;
        if (ba.GetBlock(cell).Replaceable < 6000) return false;
        var soil = TakeFromPack(colony, builder, IsPlugSoil, 1);
        if (soil?.Block == null) return false;
        ba.SetBlock(soil.Block.Id, cell);
        ba.MarkBlockDirty(cell);
        if (soil.Block.Sounds?.Place != null) sapi.World.PlaySoundAt(soil.Block.Sounds.Place, cell, 0);
        MarkDirty(colony);
        return true;
    }

    public bool CarriesSoil(CitizenRecord builder) => PackCount(builder, IsPlugSoil) > 0;

    /// <summary>A chest with soil the builder may take for the plugs: its own hut's, then the warehouse's.</summary>
    public BlockEntityContainer? SoilChest(Colony colony, Building builderHut) =>
        HutStorage(colony, builderHut).Concat(WarehouseContainers(colony)).FirstOrDefault(c => c.Inventory.Any(s => !s.Empty && IsPlugSoil(s.Itemstack)));

    /// <summary>Takes soil from the chest into the builder's pack, up to SinkholeSoilCarry.</summary>
    public void TakeSoil(Colony colony, CitizenRecord builder, BlockEntityContainer chest)
    {
        int want = Math.Max(1, Config.SinkholeSoilCarry) - PackCount(builder, IsPlugSoil);
        if (want > 0 && TakeItems(new[] { chest }, IsPlugSoil, want) is { } soil) AddToPack(colony, builder, soil, false);
    }
}
