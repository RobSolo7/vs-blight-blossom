using System.Collections.Concurrent;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BlightBlossom.Client
{
    /// <summary>
    /// A dead crop is still the plant, not vanilla's generic dead grass: the dead crop block is
    /// drawn with the stored crop's own shape in a final ("dying") look: the killing disease's,
    /// blackened for frost, scorched for heat. Crops eaten by animals and disabled symptom
    /// textures keep the vanilla look.
    /// </summary>
    public static class DeadCropLook
    {
        /// <summary>On the dead crop's stored crop stack: the pathogen that killed it.</summary>
        public const string AttrPathogen = "blightblossomDiedOf";

        const int DyingStage = 3;

        /// <summary>Dead crops drawn before their textures were built: redraw them once they are.</summary>
        public static readonly ConcurrentDictionary<(int, int, int), (int blockId, string look)> Pending =
            new ConcurrentDictionary<(int, int, int), (int, string)>();

        /// <summary>
        /// The look a dead crop is drawn with, or null for vanilla's dead grass: the killing
        /// disease's look; frost blackens (blight look); heat scorches and dries (wilt look).
        /// Crops eaten by animals stay vanilla stubble.
        /// </summary>
        public static string LookFor(string pathogen, EnumCropStressType reason)
        {
            if (pathogen != null) return SymptomRegistry.Looks.TryGetValue(pathogen, out var l) ? l : SymptomLooks.Wilt;
            switch (reason)
            {
                case EnumCropStressType.TooCold: return SymptomLooks.Blight;
                case EnumCropStressType.TooHot: return SymptomLooks.Wilt;
                default: return null;
            }
        }

        /// <summary>Chunk tesselation thread. True when it drew the dead crop.</summary>
        public static bool Draw(BlockEntityDeadCrop dead, ITerrainMeshPool mesher, ITesselatorAPI tess)
        {
            if (!TintedTextures.Enabled || dead?.Pos == null) return false;
            var key = (dead.Pos.X, dead.Pos.Y, dead.Pos.Z);
            var stack = dead.Inventory?[0]?.Itemstack;
            Block block;
            string look;
            if (stack?.Block != null)
            {
                block = stack.Block;
                look = LookFor(stack.Attributes?.GetString(AttrPathogen), dead.deathReason);
                SymptomRegistry.LastSick.TryRemove(key, out _);
            }
            else if (SymptomRegistry.LastSick.TryGetValue(key, out var last))
            {
                // The block changed before its contents arrived (they come in a second update):
                // keep showing the crop that was dying here, rather than a flash of dead grass.
                block = last.block;
                look = last.look;
            }
            else return false;
            if (look == null || block == null) return false;

            tess.TesselateBlock(block, out MeshData mesh);
            if (mesh == null) return false;

            var plain = mesh;
            TintedTextures.Apply(block, ref mesh, look, DyingStage);
            if (ReferenceEquals(plain, mesh))
            {
                // Not tinted yet (textures still being made): keep vanilla's look until they are.
                Pending[key] = (block.BlockId, look);
                return false;
            }
            Pending.TryRemove(key, out _);

            // Same sink into the farmland as the vanilla dead crop and live crops.
            mesh.Translate(0, -0.0625f, 0);
            mesher.AddMeshData(mesh);
            return true;
        }
    }
}

namespace BlightBlossom.Patches
{
    /// <summary>Client: draw disease-killed crops as the withered plant (see Client.DeadCropLook).</summary>
    [HarmonyPatch(typeof(BlockEntity), nameof(BlockEntity.OnTesselation))]
    public static class Patch_DeadCrop_OnTesselation
    {
        public static void Postfix(BlockEntity __instance, ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator, ref bool __result)
        {
            if (__result || !(__instance is BlockEntityDeadCrop dead)) return;
            try { if (Client.DeadCropLook.Draw(dead, mesher, tessThreadTesselator)) __result = true; }
            catch { /* never break chunk drawing over a dead crop */ }
        }
    }
}
