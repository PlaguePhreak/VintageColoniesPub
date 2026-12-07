using System.Collections.Generic;
using System.Linq;
using CreateAColony.Colonies;
using CreateAColony.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace CreateAColony.Network;

/// <summary>
/// 0.224.0 D5 (PlaguePhreak, Test 10): the field marker window. Right-click a field marker with an empty hand and it opens:
/// pick the seed, the size (5 by 5 to start, 15 by 15 at most) and the shape, see how the field is doing, or remove it.
/// While it is open the field's outline shows on the ground.
/// </summary>
public partial class ColonyNetwork
{
    const int FieldOutlineSlot = 7431;
    /// <summary>Which field each player has the window of open: player uid -> (colony, marker).</summary>
    readonly Dictionary<string, (string ColonyId, BlockPos Pos)> fieldViewers = new();

    /// <summary>Opens (or refreshes) the field window for this player and shows the outline.</summary>
    public void SendFieldWindow(IServerPlayer player, Colony colony, FieldRecord field)
    {
        var m = Manager;
        var role = colony.RoleOf(player.PlayerUID);
        var snapshot = new FieldSnapshot
        {
            ColonyId = colony.ColonyId,
            X = field.Pos.X, Y = field.Pos.Y, Z = field.Pos.Z,
            Seed = field.Seed ?? "",
            Size = m.FieldSizeOf(field),
            Shape = field.Shape ?? "rect",
            CanEdit = role >= ColonyRole.Member,
        };
        var stock = m.StockSources(colony);
        foreach (var (code, name) in m.SowableSeeds())
        {
            snapshot.SeedCodes.Add(code);
            snapshot.SeedNames.Add(name);
            snapshot.SeedCounts.Add(m.CountItems(stock, s => s.Collectible.Code?.ToString() == code));
        }
        foreach (var (dx, dz) in m.FieldOffsets(field)) snapshot.Cells.Add((dx + 7) * 15 + (dz + 7));
        var farmer = colony.Citizens.Find(c => c.CitizenId == field.FarmerCitizenId && c.Alive && c.JobCode == Jobs.Farmer);
        snapshot.Farmer = farmer?.Name ?? "";
        (snapshot.Plots, snapshot.Farmland, snapshot.Sown, snapshot.Ripe, snapshot.Dry) = m.FieldState(field);
        fieldViewers[player.PlayerUID] = (colony.ColonyId, field.Pos.Copy());
        ShowFieldOutline(player, field);
        serverChannel!.SendPacket(snapshot, player);
    }

    void ShowFieldOutline(IServerPlayer player, FieldRecord field)
    {
        var positions = new List<BlockPos>();
        var colors = new List<int>();
        int green = ColorUtil.ToRgba(90, 60, 220, 60);
        foreach (var (dx, dz) in Manager.FieldOffsets(field))
        {
            if (dx == 0 && dz == 0) continue;
            positions.Add(new BlockPos(field.Pos.X + dx, field.Pos.Y - 1, field.Pos.Z + dz, field.Pos.dimension));
            colors.Add(green);
        }
        sapi!.World.HighlightBlocks(player, FieldOutlineSlot, positions, colors, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Arbitrary);
    }

    void ClearFieldOutline(IServerPlayer player)
    {
        fieldViewers.Remove(player.PlayerUID);
        sapi!.World.HighlightBlocks(player, FieldOutlineSlot, new List<BlockPos>(), new List<int>());
    }

    void FieldWindowAction(IServerPlayer player, Colony colony, ColonyRole role, ColonyActionPacket packet)
    {
        var bits = packet.Text.Split('|');
        if (bits.Length > 1 && bits[1] == "close")
        {
            // Only when it is the window still open: switching fields opens the new one before the old one says it closed.
            if (fieldViewers.TryGetValue(player.PlayerUID, out var open) && $"{open.Pos.X},{open.Pos.Y},{open.Pos.Z}" == bits[0]) ClearFieldOutline(player);
            return;
        }
        if (role < ColonyRole.Member)
        {
            player.SendIngameError("createacolony-denied", Lang.GetL(player.LanguageCode, "createacolony:denied-member"));
            return;
        }
        bool removed = bits.Length > 1 && bits[1] == "remove";
        string? error = Manager.FieldAction(colony, packet.Text, pos =>
        {
            // Breaking the marker drops it for the player and takes the field off the colony (BlockFieldMarker.OnBlockRemoved).
            if (sapi!.World.BlockAccessor.GetBlock(pos) is not Blocks.BlockFieldMarker) return false;
            sapi.World.BlockAccessor.BreakBlock(pos, player);
            return true;
        });
        if (error != null)
        {
            player.SendIngameError("createacolony-denied", Lang.GetL(player.LanguageCode, error));
            ClearFieldOutline(player);
            return;
        }
        if (removed)
        {
            ClearFieldOutline(player);
            player.SendMessage(0, Lang.GetL(player.LanguageCode, "createacolony:field-removed"), EnumChatType.Notification);
            return;
        }
        var at = packet.Text.Split('|')[0].Split(',');
        var field = colony.Fields.Find(f => $"{f.Pos.X},{f.Pos.Y},{f.Pos.Z}" == string.Join(",", at));
        if (field != null) SendFieldWindow(player, colony, field);
    }

    GuiDialogFieldMarker? fieldDialog;

    void OnFieldSnapshot(FieldSnapshot snapshot)
    {
        if (fieldDialog != null && fieldDialog.IsOpened() && fieldDialog.Same(snapshot))
        {
            fieldDialog.Update(snapshot);
            return;
        }
        fieldDialog?.TryClose();
        fieldDialog = new GuiDialogFieldMarker(capi!, this, snapshot);
        fieldDialog.TryOpen();
    }
}
