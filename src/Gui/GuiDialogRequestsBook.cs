using System;
using System.Collections.Generic;
using System.Linq;
using CreateAColony.Colonies;
using CreateAColony.Network;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace CreateAColony.Gui;

/// <summary>
/// The Colony Requests Book's window (0.219.0, PlaguePhreak): every open request of the colony, hut by hut, with who asked,
/// what it is for and where it stands; Give (from anywhere) and Cancel (owner and officers, after a Yes/No). A second
/// page lists what settlers ask the player for in the quest book, read only.
/// </summary>
public class GuiDialogRequestsBook : GuiDialog
{
    const double Width = 620;
    const int RowsPerPage = 5;
    const double RowHeight = 84;
    const int SettlerRowsPerPage = 8;
    static readonly double[] MissingColor = { 1.0, 0.4, 0.35, 1.0 };

    readonly ColonyNetwork network;
    RequestsBookSnapshot snapshot;
    int page;
    /// <summary>0: all, 1: nobody has it (red), 2: waiting (yellow).</summary>
    int filter;
    bool settlersPage;
    /// <summary>The request whose Cancel was pressed once; its row asks "Cancel this request?".</summary>
    int confirmCancel;

    public override string? ToggleKeyCombinationCode => null;

    public GuiDialogRequestsBook(ICoreClientAPI capi, ColonyNetwork network, RequestsBookSnapshot snapshot) : base(capi)
    {
        this.network = network;
        this.snapshot = snapshot;
        Compose();
    }

    public void Update(RequestsBookSnapshot fresh)
    {
        snapshot = fresh;
        if (confirmCancel != 0 && !snapshot.Requests.Any(r => r.Row.RequestId == confirmCancel)) confirmCancel = 0;
        Compose();
    }

    ColonyRole ViewerRole => (ColonyRole)snapshot.ViewerRole;
    bool ViewerCreative => capi.World.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative;

    void Compose()
    {
        var dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
        var bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        bgBounds.BothSizing = ElementSizing.FitToChildren;
        var composer = capi.Gui.CreateCompo("createacolony-requestsbook", dialogBounds)
            .AddShadedDialogBG(bgBounds)
            .AddDialogTitleBar(Lang.Get("createacolony:book-title"), () => TryClose())
            .BeginChildElements(bgBounds);

        double y = 30;
        if (snapshot.ColonyId.Length == 0)
        {
            composer.Text(Lang.Get("createacolony:book-no-colony"), GuiKit.Body(), 0, y, Width);
            SingleComposer = composer.EndChildElements().Compose();
            return;
        }

        // The colony, with arrows when the player is part of several.
        int at = snapshot.ColonyIds.IndexOf(snapshot.ColonyId);
        if (snapshot.ColonyIds.Count > 1)
        {
            composer.AddSmallButton("<", () => SwitchColony(at - 1), ElementBounds.Fixed(0, y, 34, 28));
            composer.AddStaticText(snapshot.ColonyName, GuiKit.Heading().WithOrientation(EnumTextOrientation.Center), ElementBounds.Fixed(40, y + 2, Width - 80, 26));
            composer.AddSmallButton(">", () => SwitchColony(at + 1), ElementBounds.Fixed(Width - 34, y, 34, 28));
        }
        else composer.AddStaticText(snapshot.ColonyName, GuiKit.Heading(), ElementBounds.Fixed(0, y + 2, Width, 26));
        y += 36;

        // The two pages: the huts' requests and what settlers ask the player for.
        composer.AddToggleButton(Lang.Get("createacolony:book-tab-huts", snapshot.Requests.Count), CairoFont.ButtonText(),
            on => { settlersPage = false; page = 0; Compose(); }, ElementBounds.Fixed(0, y, 230, 28), "tabhuts");
        composer.AddToggleButton(Lang.Get("createacolony:book-tab-settlers", snapshot.Settlers.Count), CairoFont.ButtonText(),
            on => { settlersPage = true; page = 0; Compose(); }, ElementBounds.Fixed(240, y, 230, 28), "tabsettlers");
        y += 38;

        if (settlersPage) ComposeSettlers(composer, y);
        else ComposeRequests(composer, y);

        SingleComposer = composer.EndChildElements().Compose();
        SingleComposer.GetToggleButton("tabhuts")?.SetValue(!settlersPage);
        SingleComposer.GetToggleButton("tabsettlers")?.SetValue(settlersPage);
        for (int i = 0; i < 3; i++) SingleComposer.GetToggleButton("filter-" + i)?.SetValue(filter == i);
    }

    bool SwitchColony(int index)
    {
        int count = snapshot.ColonyIds.Count;
        if (count == 0) return true;
        page = 0;
        confirmCancel = 0;
        network.SendBookRequest(snapshot.ColonyIds[((index % count) + count) % count]);
        return true;
    }

    void ComposeRequests(GuiComposer composer, double y)
    {
        // Filters: all, nobody has it, waiting.
        string[] filters = { "book-filter-all", "book-filter-nobody", "book-filter-waiting" };
        for (int i = 0; i < filters.Length; i++)
        {
            int index = i;
            composer.AddToggleButton(Lang.Get("createacolony:" + filters[i]), CairoFont.ButtonText(),
                on => { filter = index; page = 0; Compose(); }, ElementBounds.Fixed(i * 160, y, 150, 26), "filter-" + i);
        }
        y += 34;
        var rows = snapshot.Requests.Where(r => filter == 0 || filter == 1 && r.Row.Color == 2 || filter == 2 && r.Row.Color == 1).ToList();
        y = composer.Text(Lang.Get(snapshot.CanCancel ? "createacolony:book-hint-cancel" : "createacolony:book-hint"), GuiKit.Muted(), 0, y, Width, 8);
        if (rows.Count == 0)
        {
            composer.Text(Lang.Get(snapshot.Requests.Count == 0 ? "createacolony:book-none" : "createacolony:book-none-filter"), GuiKit.Body(), 0, y, Width);
            return;
        }
        int pages = (rows.Count + RowsPerPage - 1) / RowsPerPage;
        page = Math.Clamp(page, 0, pages - 1);
        int onPage = Math.Min(RowsPerPage, rows.Count - page * RowsPerPage);
        composer.AddInset(ElementBounds.Fixed(0, y, Width, onPage * RowHeight + 8), 3, 0.8f);
        double top = y + 4;
        bool canGive = ViewerRole >= ColonyRole.Member;
        foreach (var line in rows.Skip(page * RowsPerPage).Take(RowsPerPage))
        {
            var r = line.Row;
            double x = 10;
            bool give = canGive && r.PlayerHas > 0 && r.RequestId > 0 && line.BuildingId > 0;
            bool cancel = snapshot.CanCancel && r.RequestId > 0;
            bool confirming = cancel && confirmCancel == r.RequestId;
            double buttons = confirming ? 150 : (give ? 50 : 0) + (cancel ? 50 : 0);
            double textWidth = Width - x - buttons - 10;
            if (r.Stack.Length > 0)
            {
                var stack = new ItemStack(r.Stack);
                if (stack.ResolveBlockOrItem(capi.World))
                {
                    composer.AddRichtext(new RichTextComponentBase[] { new ItemstackTextComponent(capi, stack, 34, 6) }, ElementBounds.Fixed(6, top + 8, 44, 40));
                    x = 52;
                    textWidth -= 42;
                }
            }
            // "12 Planks, Builder's Hut (Hamon)"
            string who = line.Workers.Length > 0 ? Lang.Get("createacolony:book-who-workers", line.HutName, line.Workers) : line.HutName;
            composer.AddStaticText(Lang.Get("createacolony:book-line", Math.Max(1, r.Quantity - r.Delivered), r.Name, who), GuiKit.Body(), ElementBounds.Fixed(x, top + 2, textWidth, 20));
            composer.AddStaticText(Lang.Get("createacolony:book-purpose", line.Purpose), GuiKit.Detail(), ElementBounds.Fixed(x, top + 22, textWidth, 18));
            string counts = Lang.Get("createacolony:requests-counts", r.Delivered, r.Quantity, r.InColony)
                + (r.PlayerHas <= 0 ? "" : " " + (ViewerCreative ? Lang.Get("createacolony:requests-free") : Lang.Get("createacolony:requests-you-carry", r.PlayerHas)));
            composer.AddStaticText(counts, r.PlayerHas > 0 ? GuiKit.Detail().WithColor(GuiKit.GoodColor) : GuiKit.Muted(), ElementBounds.Fixed(x, top + 40, textWidth, 18));
            var color = r.Color == 0 ? GuiKit.GoodColor : r.Color == 1 ? GuiKit.WarnColor : MissingColor;
            composer.AddStaticText(r.Status, GuiKit.Detail().WithColor(color), ElementBounds.Fixed(x, top + 58, textWidth, 18));

            string id = r.RequestId.ToString();
            if (confirming)
            {
                composer.AddStaticText(Lang.Get("createacolony:book-cancel-confirm"), GuiKit.Detail().WithColor(GuiKit.WarnColor),
                    ElementBounds.Fixed(Width - 150, top + 6, 140, 18));
                composer.AddSmallButton(Lang.Get("createacolony:book-yes"), () => Cancel(id), ElementBounds.Fixed(Width - 150, top + 30, 65, 28));
                composer.AddSmallButton(Lang.Get("createacolony:book-no"), () => { confirmCancel = 0; Compose(); return true; }, ElementBounds.Fixed(Width - 75, top + 30, 65, 28));
            }
            else
            {
                double bx = Width - 50;
                if (cancel)
                {
                    int rid = r.RequestId;
                    composer.AddSmallButton("x", () => { confirmCancel = rid; Compose(); return true; }, ElementBounds.Fixed(bx, top + 24, 40, 28));
                    composer.AddHoverText(Lang.Get("createacolony:book-cancel-hint"), GuiKit.Detail(), 240, ElementBounds.Fixed(bx, top + 24, 40, 28));
                    bx -= 50;
                }
                if (give)
                {
                    int amount = Math.Min(Math.Max(1, r.Needed), r.PlayerHas);
                    int hutId = line.BuildingId;
                    composer.AddSmallButton("^", () => Give(hutId, id), ElementBounds.Fixed(bx, top + 24, 40, 28));
                    composer.AddHoverText(Lang.Get(ViewerCreative ? "createacolony:requests-give-free" : "createacolony:requests-give", amount), GuiKit.Detail(), 220, ElementBounds.Fixed(bx, top + 24, 40, 28));
                }
            }
            top += RowHeight;
        }
        composer.Pager(page, pages, y + RowsPerPage * RowHeight + 16, Width, p => { page = p; Compose(); });
    }

    void ComposeSettlers(GuiComposer composer, double y)
    {
        composer.AddSmallButton(Lang.Get("createacolony:book-open-quests"), () => { network.RequestQuestBook(); return true; }, ElementBounds.Fixed(Width - 200, y, 200, 28));
        y = Math.Max(composer.Text(Lang.Get("createacolony:book-settlers-hint"), GuiKit.Muted(), 0, y, Width - 210, 8), y + 36);
        var rows = snapshot.Settlers;
        if (rows.Count == 0)
        {
            composer.Text(Lang.Get("createacolony:book-settlers-none"), GuiKit.Body(), 0, y, Width);
            return;
        }
        int pages = (rows.Count + SettlerRowsPerPage - 1) / SettlerRowsPerPage;
        page = Math.Clamp(page, 0, pages - 1);
        int onPage = Math.Min(SettlerRowsPerPage, rows.Count - page * SettlerRowsPerPage);
        composer.AddInset(ElementBounds.Fixed(0, y, Width, onPage * 44 + 8), 3, 0.8f);
        double top = y + 4;
        foreach (var s in rows.Skip(page * SettlerRowsPerPage).Take(SettlerRowsPerPage))
        {
            string asks = s.Settler.Length > 0 ? Lang.Get("createacolony:book-settler-asks", s.Settler, s.Title) : s.Title;
            composer.AddStaticText(asks, GuiKit.Body(), ElementBounds.Fixed(10, top + 2, Width - 20, 20));
            composer.AddStaticText(Lang.Get("createacolony:book-days-left", s.DaysLeft.ToString("0.#")), GuiKit.Muted(), ElementBounds.Fixed(10, top + 22, Width - 20, 18));
            top += 44;
        }
        composer.Pager(page, pages, y + SettlerRowsPerPage * 44 + 16, Width, p => { page = p; Compose(); });
    }

    bool Give(int buildingId, string id)
    {
        network.SendAction(new ColonyActionPacket { ColonyId = snapshot.ColonyId, Action = ColonyAction.FillRequests, BuildingId = buildingId, Text = id });
        return true;
    }

    bool Cancel(string id)
    {
        confirmCancel = 0;
        network.SendAction(new ColonyActionPacket { ColonyId = snapshot.ColonyId, Action = ColonyAction.CancelRequests, Text = id });
        return true;
    }

    public override void OnGuiClosed()
    {
        network.SendBookRequest("", close: true);
        base.OnGuiClosed();
    }
}
