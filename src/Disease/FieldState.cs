using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace BlightBlossom.Disease
{
    /// <summary>
    /// Disease state for one farmland block: the plant growing on it and the soil itself.
    /// Saved inside the vanilla farmland block entity's data (tree key "blightblossom"),
    /// so it persists with the world and syncs to clients without new block types.
    /// </summary>
    public class FieldState
    {
        public const string TreeKey = "blightblossom";

        // Plant
        public string PlantPathogen;
        public float PlantSeverity;

        // Soil
        public Dictionary<string, float> Inoculum = new Dictionary<string, float>();
        /// <summary>NaN until first touched; then the soil pH.</summary>
        public float Ph = float.NaN;
        /// <summary>Total game hours at last soil decay update.</summary>
        public double LastSoilUpdateHours = -1;

        public bool PlantInfected => !string.IsNullOrEmpty(PlantPathogen);

        public bool IsEmpty => !PlantInfected && Inoculum.Count == 0 && float.IsNaN(Ph);

        public void ClearPlant()
        {
            PlantPathogen = null;
            PlantSeverity = 0;
        }

        public float GetInoculum(string pathogen) => Inoculum.TryGetValue(pathogen, out var v) ? v : 0f;

        public void AddInoculum(string pathogen, float amount)
        {
            if (amount <= 0) return;
            Inoculum[pathogen] = Math.Min(1f, GetInoculum(pathogen) + amount);
        }

        public void ToTree(ITreeAttribute parent)
        {
            if (IsEmpty) { parent.RemoveAttribute(TreeKey); return; }

            var t = new TreeAttribute();
            if (PlantInfected)
            {
                t.SetString("pp", PlantPathogen);
                t.SetFloat("ps", PlantSeverity);
            }
            if (!float.IsNaN(Ph)) t.SetFloat("ph", Ph);
            t.SetDouble("lu", LastSoilUpdateHours);

            var inoc = new TreeAttribute();
            foreach (var kv in Inoculum) inoc.SetFloat(kv.Key, kv.Value);
            t["inoc"] = inoc;

            parent[TreeKey] = t;
        }

        public void FromTree(ITreeAttribute parent)
        {
            Inoculum.Clear();
            ClearPlant();
            Ph = float.NaN;
            LastSoilUpdateHours = -1;

            if (!(parent[TreeKey] is ITreeAttribute t)) return;

            PlantPathogen = t.GetString("pp");
            PlantSeverity = t.GetFloat("ps");
            Ph = t.HasAttribute("ph") ? t.GetFloat("ph") : float.NaN;
            LastSoilUpdateHours = t.GetDouble("lu", -1);

            if (t["inoc"] is ITreeAttribute inoc)
            {
                foreach (var kv in inoc)
                {
                    if (kv.Value is FloatAttribute f && f.value > 0.0005f) Inoculum[kv.Key] = f.value;
                }
            }
        }
    }

    /// <summary>Attaches a FieldState to each live farmland block entity.</summary>
    public static class FieldStore
    {
        static readonly ConditionalWeakTable<BlockEntityFarmland, FieldState> states = new ConditionalWeakTable<BlockEntityFarmland, FieldState>();

        public static FieldState Get(BlockEntityFarmland be) => states.GetValue(be, _ => new FieldState());

        public static bool TryGet(BlockEntityFarmland be, out FieldState state) => states.TryGetValue(be, out state);
    }
}
