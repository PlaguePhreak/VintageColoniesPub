using System.Collections.Generic;
using System.Linq;
using Cairo;
using CreateAColony.Network;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace CreateAColony.Gui;

/// <summary>
/// 0.224.0 D5 (PlaguePhreak, Test 10): the field marker window. Seeds (or "Farmer chooses"), size with - and +,
/// shape (square, circle, L, paint your own on a 15 by 15 grid), how the field is doing, and Remove field.
/// The server shows the field's outline on the ground while this is open.
/// </summary>
public class GuiDialogFieldMarker : GuiDialog
{
    const double Width = 360;
    const double CellPx = 18;

    readonly ColonyNetwork network;
    FieldSnapshot snapshot;
    ElementBounds? gridBounds;

    public override string? ToggleKeyCombinationCode => null;

    public GuiDialogFieldMarker(ICoreClientAPI capi, ColonyNetwork network, FieldSnapshot snapshot) : base(capi)
    {
        this.network = network;
        this.snapshot = snapshot;
        Compose();
    }

    public bool Same(FieldSnapshot other) => other.ColonyId == snapshot.ColonyId && other.X == snapshot.X && other.Y == snapshot.Y && other.Z == snapshot.Z;

    public void Update(FieldSnapshot fresh)
    {
        snapshot = fresh;
        Compose();
    }

    string Where => $"{snapshot.X},{snapshot.Y},{snapshot.Z}";

    void Send(string what, string value = "") => network.SendAction(new ColonyActionPacket
    {
        ColonyId = snapshot.ColonyId,
        Action = ColonyAction.FieldAction,
        Text = Where + "|" + what + "|" + value,
    });

    void Compose()
    {
        var dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle).WithFixedAlignmentOffset(-20, 0);
        var bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        bgBounds.BothSizing = ElementSizing.FitToChildren;

        var composer = capi.Gui.CreateCompo("createacolony-fieldmarker", dialogBounds)
            .AddShadedDialogBG(bgBounds)
            .AddDialogTitleBar(Lang.Get("createacolony:fieldwin-title"), () => TryClose())
            .BeginChildElements(bgBounds);

        double y = 30;
        bool edit = snapshot.CanEdit;

        // SEEDS
        y = composer.Section(Lang.Get("createacolony:fieldwin-seeds"), y, Width);
        var codes = new List<string> { "" };
        var names = new List<string> { Lang.Get("createacolony:fieldwin-farmer-chooses") };
        for (int i = 0; i < snapshot.SeedCodes.Count; i++)
        {
            codes.Add(snapshot.SeedCodes[i]);
            names.Add(Lang.Get("createacolony:fieldwin-seed-count", snapshot.SeedNames[i], snapshot.SeedCounts[i]));
        }
        int selected = System.Math.Max(0, codes.IndexOf(snapshot.Seed));
        if (edit)
        {
            composer.AddDropDown(codes.ToArray(), names.ToArray(), selected, (code, on) => Send("seed", code), ElementBounds.Fixed(0, y, Width, 28), "fieldseed");
            y += 36;
        }
        else
        {
            y = composer.Text(names[selected], GuiKit.Body(), 0, y, Width);
        }

        // SIZE
        y = composer.Section(Lang.Get("createacolony:fieldwin-size"), y, Width);
        bool custom = snapshot.Shape == "custom";
        string sizeText = custom ? Lang.Get("createacolony:fieldwin-size-painted", snapshot.Cells.Count) : Lang.Get("createacolony:fieldwin-size-value", snapshot.Size);
        if (edit)
        {
            composer
                .AddSmallButton("-", () => { Send("size", (System.Math.Max(1, snapshot.Size - 1)).ToString()); return true; }, ElementBounds.Fixed(0, y, 36, 28))
                .AddStaticText(sizeText, GuiKit.Body().WithOrientation(EnumTextOrientation.Center), ElementBounds.Fixed(44, y + 4, 140, 24))
                .AddSmallButton("+", () => { Send("size", (System.Math.Min(15, snapshot.Size + 1)).ToString()); return true; }, ElementBounds.Fixed(192, y, 36, 28));
            y += 36;
        }
        else
        {
            y = composer.Text(sizeText, GuiKit.Body(), 0, y, Width);
        }

        // SHAPE
        y = composer.Section(Lang.Get("createacolony:fieldwin-shape"), y, Width);
        if (edit)
        {
            string[] shapes = { "rect", "circle", "l", "custom" };
            double bw = (Width - 18) / 4;
            for (int i = 0; i < shapes.Length; i++)
            {
                string shape = shapes[i];
                string label = Lang.Get("createacolony:fieldwin-shape-" + shape);
                if (shape == snapshot.Shape) label = "[" + label + "]";
                composer.AddSmallButton(label, () => { Send("shape", shape); return true; }, ElementBounds.Fixed(i * (bw + 6), y, bw, 28));
            }
            y += 36;
        }

        // The grid: the field as it is now; in "paint your own", click a cell to add or take it away.
        double side = CellPx * 15;
        gridBounds = ElementBounds.Fixed((Width - side) / 2, y, side, side);
        composer.AddStaticCustomDraw(gridBounds, DrawGrid);
        y += side + 4;
        if (edit && custom) y = composer.Text(Lang.Get("createacolony:fieldwin-paint-hint"), GuiKit.Muted(), 0, y, Width);
        else if (edit) y = composer.Text(Lang.Get("createacolony:fieldwin-grid-hint"), GuiKit.Muted(), 0, y, Width);

        // STATE
        y = composer.Section(Lang.Get("createacolony:fieldwin-state"), y, Width);
        y = composer.Row(Lang.Get("createacolony:fieldwin-farmer"), snapshot.Farmer.Length > 0 ? snapshot.Farmer : Lang.Get("createacolony:field-no-farmer"), 0, y, Width);
        y = composer.Row(Lang.Get("createacolony:fieldwin-tilled"), Lang.Get("createacolony:fieldwin-of", snapshot.Farmland, snapshot.Plots), 0, y, Width);
        y = composer.Row(Lang.Get("createacolony:fieldwin-sown"), snapshot.Sown.ToString(), 0, y, Width);
        y = composer.Row(Lang.Get("createacolony:fieldwin-ripe"), snapshot.Ripe.ToString(), 0, y, Width, snapshot.Ripe > 0 ? GuiKit.GoodColor : null);
        y = composer.Row(Lang.Get("createacolony:fieldwin-dry"), snapshot.Dry.ToString(), 0, y, Width, snapshot.Dry > 0 ? GuiKit.WarnColor : null);
        int seedCount = snapshot.Seed.Length == 0 ? snapshot.SeedCounts.Sum() : snapshot.SeedCodes.IndexOf(snapshot.Seed) is int si and >= 0 ? snapshot.SeedCounts[si] : 0;
        y = composer.Row(Lang.Get("createacolony:fieldwin-instock"), seedCount.ToString(), 0, y, Width, seedCount == 0 ? GuiKit.WarnColor : null);

        y += 6;
        composer.AddSmallButton(Lang.Get("createacolony:close"), () => TryClose(), ElementBounds.Fixed(0, y, 120, 28));
        if (edit) composer.AddSmallButton(Lang.Get("createacolony:fieldwin-remove"), () => { Send("remove"); TryClose(); return true; }, ElementBounds.Fixed(Width - 140, y, 140, 28));

        SingleComposer?.Dispose();
        SingleComposer = composer.EndChildElements().Compose();
    }

    void DrawGrid(Context ctx, ImageSurface surface, ElementBounds bounds)
    {
        var cells = new HashSet<int>(snapshot.Cells);
        double px = GuiElement.scaled(CellPx);
        for (int i = 0; i < 15; i++)
        for (int j = 0; j < 15; j++)
        {
            int dx = i - 7, dz = j - 7;
            double x = bounds.drawX + i * px, yy = bounds.drawY + j * px;
            ctx.Rectangle(x + 1, yy + 1, px - 2, px - 2);
            if (dx == 0 && dz == 0) ctx.SetSourceRGBA(0.9, 0.75, 0.3, 1);
            else if (cells.Contains(i * 15 + j)) ctx.SetSourceRGBA(0.35, 0.65, 0.25, 0.95);
            else ctx.SetSourceRGBA(0.2, 0.2, 0.2, 0.6);
            ctx.Fill();
        }
    }

    public override void OnMouseDown(MouseEvent args)
    {
        if (snapshot.CanEdit && gridBounds != null && gridBounds.PointInside(args.X, args.Y))
        {
            double px = GuiElement.scaled(CellPx);
            int i = (int)((args.X - gridBounds.absX) / px), j = (int)((args.Y - gridBounds.absY) / px);
            if (i is >= 0 and < 15 && j is >= 0 and < 15 && !(i == 7 && j == 7))
            {
                Send("cell", $"{i - 7},{j - 7}");
                args.Handled = true;
                return;
            }
        }
        base.OnMouseDown(args);
    }

    public override void OnGuiClosed()
    {
        base.OnGuiClosed();
        Send("close");
    }
}
