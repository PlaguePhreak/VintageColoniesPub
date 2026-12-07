using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Colonies;

/// <summary>
/// 0.224.0 D5 (PlaguePhreak, Test 10): each field has its own size (default 5 by 5, largest 15 by 15) and shape
/// (square, circle, L or painted cell by cell), set in the field marker's window. Everything that asks
/// "is this ground in a field?" goes through InField.
/// </summary>
public partial class ColonyManager
{
    public const int FieldMaxSize = 15;
    public static readonly string[] FieldShapes = { "rect", "circle", "l", "custom" };

    /// <summary>The field's width in blocks: its own, or the old Config.FieldRadius square for fields from before 0.224.0.</summary>
    public int FieldSizeOf(FieldRecord f) => f.Size > 0 ? Math.Min(FieldMaxSize, f.Size) : Math.Min(FieldMaxSize, Math.Max(1, Config.FieldRadius) * 2 + 1);

    /// <summary>How far the field reaches from its marker at most, in any direction.</summary>
    public int FieldHalf(FieldRecord f) => f.Shape == "custom" ? FieldMaxSize / 2 : FieldSizeOf(f) / 2;

    /// <summary>The cell offsets the field covers, marker included.</summary>
    public static bool FieldCell(string shape, int size, List<int>? cells, int dx, int dz)
    {
        if (shape == "custom")
        {
            if (Math.Abs(dx) > 7 || Math.Abs(dz) > 7 || cells == null) return false;
            return cells.Contains((dx + 7) * 15 + (dz + 7));
        }
        int lo = -(size - 1) / 2, hi = size / 2;
        if (dx < lo || dx > hi || dz < lo || dz > hi) return false;
        switch (shape)
        {
            case "circle":
                double c = (lo + hi) / 2.0, r = size / 2.0;
                return (dx - c) * (dx - c) + (dz - c) * (dz - c) <= r * r;
            case "l":
                // An L: the square with its far corner quarter cut out.
                int cut = lo + (size + 1) / 2;
                return !(dx >= cut && dz < lo + size / 2);
            default:
                return true;
        }
    }

    /// <summary>True when the column x, z is part of this field.</summary>
    public bool InField(FieldRecord f, int x, int z) => FieldCell(f.Shape ?? "rect", FieldSizeOf(f), f.Cells, x - f.Pos.X, z - f.Pos.Z);

    /// <summary>The columns this field covers, as offsets from the marker.</summary>
    public IEnumerable<(int Dx, int Dz)> FieldOffsets(FieldRecord f)
    {
        int h = FieldHalf(f);
        for (int dx = -h; dx <= h; dx++)
        for (int dz = -h; dz <= h; dz++)
        {
            if (InField(f, f.Pos.X + dx, f.Pos.Z + dz)) yield return (dx, dz);
        }
    }

    /// <summary>Every seed a field may be set to, for the marker window: code, name.</summary>
    List<(string Code, string Name)>? sowableSeeds;
    public List<(string Code, string Name)> SowableSeeds()
    {
        if (sowableSeeds != null) return sowableSeeds;
        var list = new List<(string, string)>();
        foreach (var item in sapi.World.Items)
        {
            if (item?.Code == null || item is not ItemPlantableSeed) continue;
            var stack = new ItemStack(item);
            if (!IsSowable(stack)) continue;
            list.Add((item.Code.ToString(), stack.GetName()));
        }
        return sowableSeeds = list.OrderBy(s => s.Item2).ToList();
    }

    /// <summary>What the field window shows about the field now: farmland, sown, ripe, dry.</summary>
    public (int Cells, int Farmland, int Sown, int Ripe, int Dry) FieldState(FieldRecord f)
    {
        int cells = 0, farmland = 0, sown = 0, ripe = 0, dry = 0;
        var ba = sapi.World.BlockAccessor;
        foreach (var (dx, dz) in FieldOffsets(f))
        {
            if (dx == 0 && dz == 0) continue;
            cells++;
            for (int dy = 0; dy >= -2; dy--)
            {
                var pos = new BlockPos(f.Pos.X + dx, f.Pos.Y + dy - 1, f.Pos.Z + dz, f.Pos.dimension);
                if (ba.GetBlockEntity(pos) is not BlockEntityFarmland land) continue;
                farmland++;
                if (land.MoistureLevel < Config.FarmerWaterBelow) dry++;
                if (ba.GetBlock(pos.UpCopy()) is BlockCrop crop)
                {
                    sown++;
                    if (crop.CurrentCropStage >= crop.CropProps.GrowthStages) ripe++;
                }
                break;
            }
        }
        return (cells, farmland, sown, ripe, dry);
    }

    /// <summary>
    /// A change from the field marker window. Text is "x,y,z|what|value": seed (code, empty = farmer chooses),
    /// size (1-15), shape (rect/circle/l/custom), cell (dx,dz toggles a painted cell), remove. Null when done,
    /// else a lang key for the error.
    /// </summary>
    public string? FieldAction(Colony colony, string text, System.Func<BlockPos, bool> removeMarker)
    {
        var parts = text.Split('|');
        if (parts.Length < 2) return "createacolony:field-gone";
        var xyz = parts[0].Split(',');
        if (xyz.Length != 3 || !int.TryParse(xyz[0], out int x) || !int.TryParse(xyz[1], out int y) || !int.TryParse(xyz[2], out int z)) return "createacolony:field-gone";
        var field = colony.Fields.Find(f => f.Pos.X == x && f.Pos.Y == y && f.Pos.Z == z);
        if (field == null) return "createacolony:field-gone";
        string value = parts.Length > 2 ? parts[2] : "";
        switch (parts[1])
        {
            case "seed":
                field.Seed = value.Length == 0 || SowableSeeds().Any(s => s.Code == value) ? value : field.Seed;
                break;
            case "size":
                if (!int.TryParse(value, out int size)) return null;
                field.Size = Math.Clamp(size, 1, FieldMaxSize);
                if (field.Shape == "custom") field.Shape = "rect";
                break;
            case "shape":
                if (!FieldShapes.Contains(value)) return null;
                if (value == "custom" && field.Shape != "custom")
                {
                    // Painting starts from what the field covers now.
                    var start = FieldOffsets(field).Select(o => (o.Dx + 7) * 15 + (o.Dz + 7)).ToList();
                    if (field.Size == 0) field.Size = FieldSizeOf(field);
                    field.Shape = "custom";
                    field.Cells = start;
                }
                else
                {
                    if (field.Size == 0) field.Size = FieldSizeOf(field);
                    field.Shape = value;
                }
                break;
            case "cell":
                var d = value.Split(',');
                if (d.Length != 2 || !int.TryParse(d[0], out int dx) || !int.TryParse(d[1], out int dz) || Math.Abs(dx) > 7 || Math.Abs(dz) > 7) return null;
                if (dx == 0 && dz == 0) return null; // the marker itself
                if (field.Shape != "custom") FieldAction(colony, parts[0] + "|shape|custom", removeMarker);
                int key = (dx + 7) * 15 + (dz + 7);
                if (!field.Cells.Remove(key)) field.Cells.Add(key);
                break;
            case "remove":
                if (!removeMarker(field.Pos)) RemoveField(colony, field.Pos);
                break;
            default:
                return null;
        }
        MarkDirty(colony);
        return null;
    }
}
