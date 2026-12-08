using System;
using System.Collections.Generic;
using System.Linq;
using CreateAColony.Colonies;
using CreateAColony.Gui;
using CreateAColony.Quests;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace CreateAColony.Network;

/// <summary>
/// The Colony Requests Book (0.219.0, PlaguePhreak, design doc WD4N9JrwqiNuhNzXrYiV3h): every open request of a colony the
/// player belongs to, from anywhere in the world, with who asked, what it is for, Give and Cancel; and the settlers'
/// requests of the quest book, read only.
/// </summary>
public partial class ColonyNetwork
{
    /// <summary>Players with the book open, and the colony it shows.</summary>
    readonly Dictionary<string, string> bookViewers = new();

    void StartRequestsBookServer(ICoreServerAPI api)
    {
        SafeTimers.Every(api, "Requests book refresh", _ =>
        {
            foreach (var (uid, colonyId) in bookViewers.ToList())
            {
                if (api.World.PlayerByUid(uid) is IServerPlayer p && p.ConnectionState == EnumClientState.Playing) SendRequestsBook(p, colonyId, openWindow: false);
                else bookViewers.Remove(uid);
            }
        }, 3000, 1500);
        api.Event.PlayerDisconnect += player => bookViewers.Remove(player.PlayerUID);
    }

    /// <summary>Opens the book for a player (the book item calls this).</summary>
    public void OpenRequestsBook(IServerPlayer player) => SendRequestsBook(player, "", openWindow: true);

    void OnRequestsBookOpen(IServerPlayer player, RequestsBookOpenRequest req)
    {
        if (req.Close)
        {
            bookViewers.Remove(player.PlayerUID);
            return;
        }
        SendRequestsBook(player, req.ColonyId, openWindow: false);
    }

    /// <summary>Sends the book to everyone reading this colony's book, after something changed.</summary>
    void RefreshBookViewers(Colony colony)
    {
        foreach (var (uid, colonyId) in bookViewers.Where(kv => kv.Value == colony.ColonyId).ToList())
        {
            if (sapi!.World.PlayerByUid(uid) is IServerPlayer p && p.ConnectionState == EnumClientState.Playing) SendRequestsBook(p, colonyId, openWindow: false);
        }
    }

    void SendRequestsBook(IServerPlayer player, string colonyId, bool openWindow)
    {
        string uid = player.PlayerUID;
        // The colonies the player is part of: the one they own first, then by rank.
        var mine = Manager.All.Where(c => c.RoleOf(uid) >= ColonyRole.Member)
            .OrderByDescending(c => c.RoleOf(uid)).ThenBy(c => c.Name).ToList();
        var colony = mine.Find(c => c.ColonyId == colonyId) ?? mine.FirstOrDefault();
        var snapshot = new RequestsBookSnapshot
        {
            OpenWindow = openWindow,
            ColonyIds = mine.Select(c => c.ColonyId).ToList(),
            ColonyNames = mine.Select(c => c.Name).ToList()
        };
        if (colony != null)
        {
            snapshot.ColonyId = colony.ColonyId;
            snapshot.ColonyName = colony.Name;
            var role = colony.RoleOf(uid);
            snapshot.ViewerRole = (int)role;
            snapshot.CanCancel = role >= ColonyRole.Officer;
            AddBookLines(snapshot, colony, player);
            bookViewers[uid] = colony.ColonyId;
        }
        else bookViewers[uid] = "";
        serverChannel!.SendPacket(snapshot, player);
    }

    void AddBookLines(RequestsBookSnapshot snapshot, Colony colony, IPlayer viewer)
    {
        var seen = new HashSet<int>();
        var wanted = new Dictionary<int, List<ColonyManager.SawKind>>();
        // Hut by hut, as their Requests tabs show them.
        foreach (var hut in colony.Buildings.Where(b => !b.IsStation && (ColonyManager.HasOwnStorage(b.Type) || ColonyManager.JobOf(b.Type) != null))
            .OrderBy(b => ColonyManager.BuildingName(b)))
        {
            var rows = Manager.RequestRows(colony, hut).Where(r => seen.Add(r.Request.RequestId)).ToList();
            if (rows.Count == 0) continue;
            string hutName = ColonyManager.BuildingName(hut);
            string workers = string.Join(", ", Manager.WorkersAt(colony, hut).Select(c => c.Name));
            foreach (var row in rows)
            {
                snapshot.Requests.Add(new BookRequestView
                {
                    Row = MakeRequestView(colony, hut, row, viewer),
                    BuildingId = hut.BuildingId,
                    HutName = hutName,
                    Workers = workers,
                    Purpose = Manager.RequestPurpose(colony, row.Request, row.Sample, hut, wanted)
                });
            }
        }
        // Requests that belong to no hut: the Mayor's, the settlers' kit, a player's own.
        var rest = colony.Requests.Where(r => r.Remaining > 0 && !seen.Contains(r.RequestId)).OrderBy(r => r.RequestId).ToList();
        if (rest.Count > 0)
        {
            foreach (var row in Manager.RequestRows(colony, null, rest))
            {
                snapshot.Requests.Add(new BookRequestView
                {
                    Row = MakeRequestView(colony, null, row, viewer),
                    BuildingId = 0,
                    HutName = Manager.RequestAskerName(colony, row.Request),
                    Purpose = Manager.RequestPurpose(colony, row.Request, row.Sample, null, wanted)
                });
            }
        }
        // Settlers asking you: the quest book's Requests chapter (PlaguePhreak: yes, read only).
        double now = sapi!.World.Calendar.TotalDays;
        foreach (var open in colony.QuestRequests.OrderBy(r => r.PostedTotalDays))
        {
            if (Manager.Quests.Get(open.Code) is not { } quest) continue;
            snapshot.Settlers.Add(new BookSettlerRequestView
            {
                Code = open.Code,
                Settler = colony.Citizens.Find(c => c.CitizenId == open.CitizenId)?.Name ?? "",
                Title = QuestLibrary.TitleL(viewer is IServerPlayer sp ? sp.LanguageCode : "en", quest),
                DaysLeft = Math.Max(0, ColonyManager.RequestLastsDays - (now - open.PostedTotalDays))
            });
        }
    }

    // ---- Client ---------------------------------------------------------------------------

    GuiDialogRequestsBook? bookDialog;

    void OnRequestsBookSnapshot(RequestsBookSnapshot snapshot)
    {
        if (bookDialog != null && bookDialog.IsOpened())
        {
            bookDialog.Update(snapshot);
            return;
        }
        if (!snapshot.OpenWindow) return;
        bookDialog = new GuiDialogRequestsBook(capi!, this, snapshot);
        bookDialog.TryOpen();
    }

    /// <summary>The book asks for another colony's lines, or says it closed.</summary>
    public void SendBookRequest(string colonyId, bool close = false) =>
        clientChannel?.SendPacket(new RequestsBookOpenRequest { ColonyId = colonyId, Close = close });
}
