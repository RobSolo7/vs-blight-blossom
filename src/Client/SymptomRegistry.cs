using System.Collections.Concurrent;
using System.Collections.Generic;
using BlightBlossom.Disease;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BlightBlossom.Client
{
    /// <summary>What the client needs to draw symptoms on one crop.</summary>
    public class Symptom
    {
        public string Pathogen;
        /// <summary>Which symptom look the disease uses (see SymptomLooks).</summary>
        public string Look;
        public float Severity;
        /// <summary>0 = nothing visible, 1 = light, 2 = heavy, 3 = dying.</summary>
        public int Stage;
        /// <summary>The farmland that registered it: only that one may remove it.</summary>
        public BlockEntityFarmland Owner;
    }

    /// <summary>
    /// Client-side list of crops showing symptoms, keyed by the crop's block position.
    /// Filled from the farmland data the server syncs; read by the particle ticker and,
    /// from the chunk tesselation thread, by the crop tint patch.
    /// </summary>
    public static class SymptomRegistry
    {
        /// <summary>Pathogen code -> look, loaded on the client.</summary>
        public static volatile Dictionary<string, string> Looks = new Dictionary<string, string>();

        public static readonly ConcurrentDictionary<(int, int, int), Symptom> ByCropPos = new ConcurrentDictionary<(int, int, int), Symptom>();

        public static int StageFor(float severity) => BlightBlossom.Data.SeverityBands.Stage(severity);

        public static (int, int, int) Key(BlockPos cropPos) => (cropPos.X, cropPos.Y, cropPos.Z);

        public static bool TryGet(BlockPos cropPos, out Symptom s) => ByCropPos.TryGetValue(Key(cropPos), out s);

        /// <summary>Called on the client whenever a farmland's data arrives from the server.</summary>
        public static void OnFarmlandSynced(BlockEntityFarmland be, FieldState st, IWorldAccessor world)
        {
            if (world?.Side != EnumAppSide.Client || be.Pos == null) return;

            var cropPos = be.Pos.UpCopy();
            var key = Key(cropPos);
            int stage = st != null && st.PlantInfected ? StageFor(st.PlantSeverity) : 0;

            ByCropPos.TryGetValue(key, out var old);
            int oldStage = old?.Stage ?? 0;

            if (stage == 0) ByCropPos.TryRemove(key, out _);
            else ByCropPos[key] = new Symptom
            {
                Pathogen = st.PlantPathogen,
                Look = Looks.TryGetValue(st.PlantPathogen, out var look) ? look : "wilt",
                Severity = st.PlantSeverity,
                Stage = stage,
                Owner = be
            };

            // Redraw the crop so its look matches the new stage (or the new disease).
            if ((stage != oldStage || (old != null && stage > 0 && old.Pathogen != st.PlantPathogen)) && be.Api != null)
            {
                world.BlockAccessor.MarkBlockDirty(cropPos);
            }
        }

        /// <summary>
        /// This farmland is gone. Only removes its own entry: when a chunk is resent (common while
        /// a world loads) the new copy registers before the old copy unloads, and removing by
        /// position alone wiped the new copy's symptoms (sick crops looked healthy after a reload).
        /// </summary>
        public static void Forget(BlockEntityFarmland be)
        {
            if (be?.Pos == null) return;
            var key = (be.Pos.X, be.Pos.Y + 1, be.Pos.Z);
            if (ByCropPos.TryGetValue(key, out var s) && (s.Owner == null || ReferenceEquals(s.Owner, be)))
                ((ICollection<KeyValuePair<(int, int, int), Symptom>>)ByCropPos).Remove(new KeyValuePair<(int, int, int), Symptom>(key, s));
        }

        /// <summary>
        /// The last sick crop drawn at each position, so a crop that dies can keep its look in the
        /// moment between the dead-crop block arriving and its contents (which crop it was) arriving.
        /// </summary>
        public static readonly ConcurrentDictionary<(int, int, int), (Block block, string look)> LastSick =
            new ConcurrentDictionary<(int, int, int), (Block, string)>();

        public static void Clear() { ByCropPos.Clear(); LastSick.Clear(); }

        public static List<KeyValuePair<(int, int, int), Symptom>> Snapshot() => new List<KeyValuePair<(int, int, int), Symptom>>(ByCropPos);
    }
}
