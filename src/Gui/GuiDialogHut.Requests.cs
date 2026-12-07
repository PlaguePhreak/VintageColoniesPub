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
/// The Requests tab every hut has (0.142.0): what the hut and its worker asked the couriers for, how much the colony
/// has, and who is bringing it or getting it. And the Courier's Station's Couriers tab: who hauls, what they are
/// doing, and from where to where.
/// </summary>
public partial class GuiDialogHut
{
    const int RequestRowsPerPage = 5;
    const double RequestRowHeight = 66;
    const int CourierRowsPerPage = 4;
    const double CourierRowHeight = 84;
    /// <summary>The request whose Cancel was pressed once on the Requests tab; its row asks "Cancel this request?".</summary>
    int confirmCancelRequest;

    /// <summary>In creative the give buttons hand things out for free, and the rows say so (0.200.0).</summary>
    bool ViewerCreative => capi.World.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative;

    void ComposeRequests(GuiComposer composer)
    {
        var rows = snapshot.Requests;
        // Give all: everything the viewer carries that this hut asked for (0.167.0).
        bool canGive = ViewerRole >= ColonyRole.Member;
        var givable = canGive ? rows.Where(r => r.PlayerHas > 0 && r.RequestId > 0).ToList() : new System.Collections.Generic.List<RequestView>();
        if (givable.Count > 0)
        {
            string all = string.Join(",", givable.Select(r => r.RequestId));
            composer.AddSmallButton(Lang.Get("createacolony:requests-give-all"), () => SendText(ColonyAction.FillRequests, BuildingId, all),
                ElementBounds.Fixed(Width - 150, 28, 150, 28));
            composer.AddHoverText(Lang.Get("createacolony:requests-give-all-hint"), GuiKit.Detail(), 260, ElementBounds.Fixed(Width - 150, 28, 150, 28));
        }
        double y = composer.Text(Lang.Get(canGive ? "createacolony:requests-hint-give" : "createacolony:requests-hint"), GuiKit.Muted(), 0, 30,
            givable.Count > 0 ? Width - 160 : Width, 8);
        if (givable.Count > 0) y = Math.Max(y, 66);
        // Keep spare fuel (0.202.0): huts that burn fuel keep one more firing in store.
        int perPage = RequestRowsPerPage;
        if (snapshot.BurnsFuel)
        {
            y = AutoFlagSwitch(composer, "sparefuel", "fuel", "createacolony:hut-keep-spare-fuel", snapshot.KeepSpareFuel, y);
            perPage--;
        }
        // Fuel per cook (0.213.26, PlaguePhreak): how much fuel goes on the fire in one go, and which fuel.
        if (snapshot.FuelPer > 0)
        {
            composer.AddStaticText(Lang.Get("createacolony:hut-fuel-per-cook", snapshot.FuelPer), GuiKit.Body(), ElementBounds.Fixed(0, y + 5, 170, 25));
            string kindName = Lang.Get("createacolony:fuelkind-" + (string.IsNullOrEmpty(snapshot.FuelKind) ? "any" : snapshot.FuelKind));
            if (Officer)
            {
                composer.AddSmallButton("-", () => SendText(ColonyAction.SetHutAutoFlag, BuildingId, "fuelper|" + Math.Max(1, snapshot.FuelPer - 1)), ElementBounds.Fixed(175, y, 34, 28));
                composer.AddSmallButton("+", () => SendText(ColonyAction.SetHutAutoFlag, BuildingId, "fuelper|" + Math.Min(64, snapshot.FuelPer + 1)), ElementBounds.Fixed(213, y, 34, 28));
                if (snapshot.FuelKinds.Count > 0)
                {
                    var kinds = new System.Collections.Generic.List<string> { "" };
                    kinds.AddRange(snapshot.FuelKinds);
                    string next = kinds[(kinds.IndexOf(snapshot.FuelKind ?? "") + 1) % kinds.Count];
                    var kindBounds = ElementBounds.Fixed(262, y, 290, 28);
                    composer.AddSmallButton(Lang.Get("createacolony:hut-fuel-kind", kindName), () => SendText(ColonyAction.SetHutAutoFlag, BuildingId, "fuelkind|" + next), kindBounds);
                    composer.AddHoverText(Lang.Get("createacolony:hut-fuel-kind-hint"), GuiKit.Detail(), 260, kindBounds);
                }
            }
            else if (snapshot.FuelKinds.Count > 0)
                composer.AddStaticText(Lang.Get("createacolony:hut-fuel-kind", kindName), GuiKit.Body(), ElementBounds.Fixed(262, y + 5, 290, 25));
            y += 38;
            perPage--;
        }
        if (rows.Count == 0)
        {
            composer.Text(Lang.Get("createacolony:requests-none"), GuiKit.Body(), 0, y, Width);
            return;
        }
        int pages = (rows.Count + perPage - 1) / perPage;
        page = Math.Clamp(page, 0, pages - 1);
        int onPage = Math.Min(perPage, rows.Count - page * perPage);
        composer.AddInset(ElementBounds.Fixed(0, y, Width, onPage * RequestRowHeight + 8), 3, 0.8f);
        double top = y + 4;
        foreach (var r in rows.Skip(page * perPage).Take(perPage))
        {
            double x = 10;
            bool give = canGive && r.PlayerHas > 0 && r.RequestId > 0;
            // Cancel (0.219.0, PlaguePhreak): owner and officers close a request that stayed open after they supplied it.
            bool cancel = Officer && r.RequestId > 0;
            bool confirming = cancel && confirmCancelRequest == r.RequestId;
            double textWidth = Width - x - (confirming ? 160 : (give ? 60 : 0) + (cancel ? 60 : 0) + 10);
            if (r.Stack.Length > 0)
            {
                var stack = new ItemStack(r.Stack);
                if (stack.ResolveBlockOrItem(capi.World))
                {
                    composer.AddRichtext(new RichTextComponentBase[] { new ItemstackTextComponent(capi, stack, 34, 6) }, ElementBounds.Fixed(6, top + 4, 44, 40));
                    x = 52;
                    textWidth -= 42;
                }
            }
            string title = Lang.Get("createacolony:requests-amount", r.Quantity, r.Name)
                + (r.Extra > 0 ? " " + Lang.Get("createacolony:requests-spare", r.Extra) : "")
                + (r.For.Length > 0 ? " " + Lang.Get("createacolony:requests-for", r.For) : "");
            composer.AddStaticText(title, GuiKit.Body(), ElementBounds.Fixed(x, top + 2, textWidth, 20));
            string counts = Lang.Get("createacolony:requests-counts", r.Delivered, r.Quantity, r.InColony)
                + (r.PlayerHas <= 0 ? "" : " " + (ViewerCreative ? Lang.Get("createacolony:requests-free") : Lang.Get("createacolony:requests-you-carry", r.PlayerHas)));
            composer.AddStaticText(counts, r.PlayerHas > 0 ? GuiKit.Detail().WithColor(GuiKit.GoodColor) : GuiKit.Detail(),
                ElementBounds.Fixed(x, top + 22, textWidth, 18));
            var color = r.Color == 0 ? GuiKit.GoodColor : r.Color == 1 ? GuiKit.WarnColor : MissingColor;
            composer.AddStaticText(r.Status, GuiKit.Detail().WithColor(color), ElementBounds.Fixed(x, top + 40, textWidth, 18));
            string rid = r.RequestId.ToString();
            if (confirming)
            {
                composer.AddStaticText(Lang.Get("createacolony:book-cancel-confirm"), GuiKit.Detail().WithColor(GuiKit.WarnColor), ElementBounds.Fixed(Width - 150, top + 2, 140, 18));
                composer.AddSmallButton(Lang.Get("createacolony:book-yes"), () => { confirmCancelRequest = 0; return SendText(ColonyAction.CancelRequests, BuildingId, rid); },
                    ElementBounds.Fixed(Width - 150, top + 24, 65, 28));
                composer.AddSmallButton(Lang.Get("createacolony:book-no"), () => { confirmCancelRequest = 0; Compose(); return true; }, ElementBounds.Fixed(Width - 75, top + 24, 65, 28));
            }
            else
            {
                double bx = Width - 50;
                if (cancel)
                {
                    int cancelId = r.RequestId;
                    composer.AddSmallButton("x", () => { confirmCancelRequest = cancelId; Compose(); return true; }, ElementBounds.Fixed(bx, top + 16, 40, 28));
                    composer.AddHoverText(Lang.Get("createacolony:book-cancel-hint"), GuiKit.Detail(), 240, ElementBounds.Fixed(bx, top + 16, 40, 28));
                    bx -= 50;
                }
                if (give)
                {
                    int amount = Math.Min(Math.Max(1, r.Needed), r.PlayerHas);
                    composer.AddSmallButton("^", () => SendText(ColonyAction.FillRequests, BuildingId, rid), ElementBounds.Fixed(bx, top + 16, 40, 28));
                    composer.AddHoverText(Lang.Get(ViewerCreative ? "createacolony:requests-give-free" : "createacolony:requests-give", amount), GuiKit.Detail(), 220, ElementBounds.Fixed(bx, top + 16, 40, 28));
                }
            }
            top += RequestRowHeight;
        }
        AddPager(composer, pages, y + perPage * RequestRowHeight + 16);
    }

    void ComposeCouriers(GuiComposer composer)
    {
        double y = composer.Text(snapshot.Info, GuiKit.Body(), 0, 30, Width, 4);
        y = composer.Text(Lang.Get("createacolony:couriers-hint"), GuiKit.Muted(), 0, y, Width, 8);
        var rows = snapshot.Couriers;
        if (rows.Count == 0)
        {
            composer.Text(Lang.Get("createacolony:couriers-none"), GuiKit.Body().WithColor(GuiKit.WarnColor), 0, y, Width);
            return;
        }
        int pages = (rows.Count + CourierRowsPerPage - 1) / CourierRowsPerPage;
        page = Math.Clamp(page, 0, pages - 1);
        int onPage = Math.Min(CourierRowsPerPage, rows.Count - page * CourierRowsPerPage);
        composer.AddInset(ElementBounds.Fixed(0, y, Width, onPage * CourierRowHeight + 8), 3, 0.8f);
        double top = y + 4;
        foreach (var c in rows.Skip(page * CourierRowsPerPage).Take(CourierRowsPerPage))
        {
            string name = c.Helping ? Lang.Get("createacolony:couriers-helping", c.Name) : c.Name;
            composer.AddStaticText(name, GuiKit.Body(), ElementBounds.Fixed(10, top + 2, Width - 20, 20));
            composer.AddStaticText(c.Doing, GuiKit.Detail(), ElementBounds.Fixed(10, top + 22, Width - 20, 18));
            string route = c.From.Length > 0 && c.To.Length > 0 ? Lang.Get("createacolony:couriers-route", c.From, c.To)
                : c.To.Length > 0 ? Lang.Get("createacolony:couriers-to", c.To) : "";
            if (route.Length > 0) composer.AddStaticText(route, GuiKit.Detail().WithColor(GuiKit.GoodColor), ElementBounds.Fixed(10, top + 40, Width - 20, 18));
            composer.AddStaticText(c.Carrying.Length > 0 ? Lang.Get("createacolony:couriers-carrying", c.Carrying) : Lang.Get("createacolony:couriers-empty"),
                GuiKit.Muted(), ElementBounds.Fixed(10, top + 58, Width - 20, 18));
            top += CourierRowHeight;
        }
        AddPager(composer, pages, y + CourierRowsPerPage * CourierRowHeight + 16);
    }

    const int ContentRowsPerPage = 14;

    /// <summary>
    /// 0.224.0 (Test 10 D1, PlaguePhreak): everything in the colony's Warehouses, one row per item with how many, most first,
    /// with a search box and the total at the top, then what couriers are bringing in.
    /// </summary>
    void ComposeContents(GuiComposer composer)
    {
        int total = snapshot.ContentCounts.Sum();
        double y = composer.Text(Lang.Get("createacolony:contents-total", total, snapshot.ContentNames.Count), GuiKit.Body(), 0, 30, Width, 4);
        composer.AddTextInput(ElementBounds.Fixed(0, y, Width - 10, 28), text =>
        {
            if (settingSearch || text == contentsSearch) return;
            contentsSearch = text;
            page = 0;
            Compose();
        }, GuiKit.Body(), "contentssearch");
        y += 36;
        bool Match(string name) => contentsSearch.Length == 0 || name.IndexOf(contentsSearch, StringComparison.OrdinalIgnoreCase) >= 0;
        var rows = new List<(string Name, int Count, bool Coming)>();
        for (int i = 0; i < snapshot.ContentNames.Count; i++) if (Match(snapshot.ContentNames[i])) rows.Add((snapshot.ContentNames[i], snapshot.ContentCounts[i], false));
        var coming = new List<(string Name, int Count, bool Coming)>();
        for (int i = 0; i < snapshot.ComingNames.Count; i++) if (Match(snapshot.ComingNames[i])) coming.Add((snapshot.ComingNames[i], snapshot.ComingCounts[i], true));
        if (coming.Count > 0)
        {
            rows.Add((Lang.Get("createacolony:contents-coming"), -1, true));
            rows.AddRange(coming);
        }
        if (rows.Count == 0)
        {
            composer.Text(Lang.Get(snapshot.ContentNames.Count == 0 ? "createacolony:contents-empty" : "createacolony:contents-search-none"), GuiKit.Body(), 0, y, Width);
            return;
        }
        int pages = (rows.Count + ContentRowsPerPage - 1) / ContentRowsPerPage;
        page = Math.Clamp(page, 0, pages - 1);
        const double rowHeight = 22;
        int onPage = Math.Min(ContentRowsPerPage, rows.Count - page * ContentRowsPerPage);
        composer.AddInset(ElementBounds.Fixed(0, y, Width, onPage * rowHeight + 8), 3, 0.8f);
        double top = y + 4;
        foreach (var row in rows.Skip(page * ContentRowsPerPage).Take(ContentRowsPerPage))
        {
            if (row.Count < 0)
            {
                composer.AddStaticText(row.Name, GuiKit.Body().WithColor(GuiKit.GoodColor), ElementBounds.Fixed(10, top + 1, Width - 20, 20));
            }
            else
            {
                var font = row.Coming ? GuiKit.Detail().WithColor(GuiKit.GoodColor) : GuiKit.Body();
                composer.AddStaticText(row.Name, font, ElementBounds.Fixed(10, top + 1, Width - 110, 20));
                composer.AddStaticText((row.Coming ? "+" : "") + row.Count, font.Clone().WithOrientation(EnumTextOrientation.Right), ElementBounds.Fixed(Width - 100, top + 1, 90, 20));
            }
            top += rowHeight;
        }
        AddPager(composer, pages, y + ContentRowsPerPage * rowHeight + 16);
    }
}
