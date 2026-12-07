using CreateAColony.Colonies;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Blocks;

/// <summary>
/// A hut's own storage: a plain container inside the hut block (25 slots, set by the block's
/// attributes), opened with sneak + right-click or the Storage button of the hut window. Chests next
/// to the hut add more room. A hut with a model ("drawtype": "json") turns it like the Town Hall does,
/// to its building's blueprint rotation; a plain cube hut keeps its plain block look.
/// </summary>
public class BlockEntityColonyHut : BlockEntityGenericTypedContainer
{
    /// <summary>The hut building's blueprint rotation in degrees; -1 until known.</summary>
    public int Rotation = -1;

    MeshData? mesh;
    int meshRotation = -1;

    bool HasModel => Block?.DrawType == EnumDrawType.JSON;

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        // A hut placed before it could turn takes its building's rotation.
        if (api.Side == EnumAppSide.Server && Rotation < 0
            && api.ModLoader.GetModSystem<ColonyManager>() is { } manager && manager.GetAt(Pos) is { } colony
            && manager.GetBuilding(colony, Pos) is { } building)
        {
            Rotation = building.Rotation;
            MarkDirty(true);
        }
    }

    /// <summary>Turns the model to a blueprint rotation and sends it to players.</summary>
    public void SetRotation(int rotation)
    {
        Rotation = rotation;
        MarkDirty(true);
    }

    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
    {
        if (!HasModel) return false;
        // A hut whose building is not known yet draws unturned (blueprint rotation 90) rather than through the game's
        // own path, which can fail on a model with a liquid element (below).
        int rotation = Rotation < 0 ? 90 : Rotation;
        if (broken) return true;
        try
        {
            if (mesh == null || meshRotation != rotation)
            {
                tesselator.TesselateBlock(Block, out var turned);
                // Blueprint rotation 90 faces a player looking north, whose model needs no turn.
                turned.Rotate(new Vec3f(0.5f, 0.5f, 0.5f), 0, (rotation - 90) * GameMath.DEG2RAD, 0);
                SolidPassOnly(turned);
                mesh = turned;
                meshRotation = rotation;
            }
            mesher.AddMeshData(mesh);
        }
        catch (System.Exception e)
        {
            // 0.215.8 (test 6.1 bug 36): one hut model that fails must never stop the game drawing the rest of its
            // chunk. It is left undrawn (still solid) and the reason logged once.
            broken = true;
            Api?.Logger.Warning("[createacolony] Hut model {0} at {1} could not be drawn and is left out: {2}", Block?.Code, Pos, e.Message);
        }
        return true;
    }

    bool broken;

    /// <summary>
    /// 0.215.8 (bug 36): the Farmer's Hut model has an element in the liquid render pass (its "piss" puddle, pass 4).
    /// Drawn as part of a block entity in a chunk the game's tesselator threw on it, and that throw blanked the whole
    /// chunk (Builder's and Gatherer's Huts nearby turned invisible). Liquid-pass faces are drawn in the transparent pass
    /// instead, which looks the same for a puddle. The model file is left as it is.
    /// </summary>
    static void SolidPassOnly(MeshData mesh)
    {
        var passes = mesh.RenderPassesAndExtraBits;
        if (passes == null) return;
        for (int i = 0; i < passes.Length; i++)
        {
            if ((passes[i] & 0x3FF) == (short)EnumChunkRenderPass.Liquid)
                passes[i] = (short)((passes[i] & ~0x3FF) | (short)EnumChunkRenderPass.Transparent);
        }
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        tree.SetInt("rotation", Rotation);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
    {
        base.FromTreeAttributes(tree, worldAccessForResolve);
        int rotation = tree.GetInt("rotation", -1);
        bool turned = rotation != Rotation;
        Rotation = rotation;
        if (turned && Api?.Side == EnumAppSide.Client) MarkDirty(true);
    }
}
