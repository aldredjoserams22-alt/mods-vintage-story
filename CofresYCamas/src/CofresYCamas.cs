using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CofresYCamas
{
    /// <summary>
    /// Permite usar almacenes y camas en las construcciones protegidas del juego
    /// (comerciantes, aldea, etc.). Romper y colocar bloques sigue prohibido, y las
    /// zonas reclamadas por jugadores o grupos no cambian.
    /// </summary>
    public class CofresYCamasSystem : ModSystem
    {
        ICoreAPI api;

        // Se registra en cliente y servidor: los dos comprueban el permiso.
        public override void Start(ICoreAPI api)
        {
            this.api = api;
            api.Event.OnTestBlockAccessClaim += OnTestAccess;
        }

        public override void Dispose()
        {
            if (api != null) api.Event.OnTestBlockAccessClaim -= OnTestAccess;
            api = null;
        }

        EnumWorldAccessResponse OnTestAccess(IPlayer player, BlockSelection blockSel, EnumBlockAccessFlags accessType,
            ref string claimant, LandClaim claim, EnumWorldAccessResponse response)
        {
            if (response != EnumWorldAccessResponse.LandClaimed || accessType != EnumBlockAccessFlags.Use) return response;
            if (claim == null || blockSel?.Position == null) return response;
            if (!string.IsNullOrEmpty(claim.OwnedByPlayerUid) || claim.OwnedByPlayerGroupUid > 0) return response;
            if (!IsStorageOrBed(blockSel.Position)) return response;

            claimant = null;
            return EnumWorldAccessResponse.Granted;
        }

        bool IsStorageOrBed(BlockPos pos)
        {
            IBlockAccessor blocks = api.World.BlockAccessor;
            Block block = blocks.GetBlock(pos);

            // Los baúles ocupan dos bloques: el contenido está en el principal.
            IMultiblockOffset part = block.GetInterface<IMultiblockOffset>(api.World, pos);
            if (part != null)
            {
                pos = part.GetControlBlockPos(pos);
                block = blocks.GetBlock(pos);
            }

            if (block is BlockBed) return true;

            // Cofres, baúles, vasijas y cestas; los cajones apilables usan su propia clase.
            BlockEntity be = blocks.GetBlockEntity(pos);
            return be is BlockEntityGenericTypedContainer || be is BlockEntityGenericContainer || be is BlockEntityCrate;
        }
    }
}
