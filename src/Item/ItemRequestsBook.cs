using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace CreateAColony.Items;

/// <summary>
/// The Colony Requests Book (0.219.0, PlaguePhreak): right-click it anywhere to see every open request of the colony you
/// are part of, who asked, what it is for, with Give and Cancel (ColonyNetwork.RequestsBook.cs).
/// </summary>
public class ItemRequestsBook : Item
{
    public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
    {
        if (!firstEvent || byEntity is not EntityPlayer { Player: { } player })
        {
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
            return;
        }
        handling = EnumHandHandling.PreventDefault;
        if (api.Side != EnumAppSide.Server || player is not IServerPlayer serverPlayer) return;
        api.ModLoader.GetModSystem<Network.ColonyNetwork>().OpenRequestsBook(serverPlayer);
    }
}
