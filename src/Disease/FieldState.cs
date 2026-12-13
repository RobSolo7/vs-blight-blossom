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
        /// <summary>Worst severity this plant ever reached (decides whether its seed keeps a strain).</summary>
        public float PlantMaxSeverity;

        // Seed strain of the plant growing here (null = ordinary seed)
        public string Strain;
        public string StrainDisease;
        /// <summary>Server-computed: the local disease has adapted to this strain here.</summary>
        public bool StrainWorn;

        // Growing record of the plant here (set at planting; synced so clients can show it)
        /// <summary>Crop type and family of the plant here (null = none, or planted before 0.2).</summary>
        public string CropType, CropFamily;
        /// <summary>Ideal moisture band of that crop; NaN = none.</summary>
        public float IdealMin = float.NaN, IdealMax = float.NaN;
        /// <summary>Growth stages so far, and how many of them were in the ideal band.</summary>
        public int Stages, IdealStages;
        /// <summary>Planted after a different family (break-crop effect); after a legume; harvests of this family in a row since.</summary>
        public bool Rotated, AfterLegume;
        public int Repeats;
        /// <summary>How well the air temperature suited the crop, summed over its stages (each -1..1), and how many stages that covers.</summary>
        public float ClimateSum;
        public int ClimateStages;
        /// <summary>Crop order effect for following the previous family (families.json "after"), set at planting.</summary>
        public float Order;

        // Soil's crop history
        /// <summary>Family of the last crop this farmland grew, how many in a row, and what came before that run.</summary>
        public string PrevFamily;
        /// <summary>Type of that last crop, e.g. "spelt" (null = none, or recorded before 0.2.3).</summary>
        public string PrevCrop;
        public int FamilyRun;
        public bool RunAfterBreak, RunAfterLegume;

        public bool HasBand => !float.IsNaN(IdealMin);

        /// <summary>This crop's harvest already left its nutrients in the soil (not saved: a harvest is instant).</summary>
        public bool NutrientsReturned;

        /// <summary>A crop of this kind goes in: record it, and work out its rotation from the soil's history.</summary>
        public void Planted(string cropType, string family, float idealMin, float idealMax, float order = 0)
        {
            Order = PrevFamily != null && family != null && PrevFamily != family ? order : 0;
            CropType = cropType; CropFamily = family;
            IdealMin = idealMin; IdealMax = idealMax;
            NutrientsReturned = false;
            Stages = 0; IdealStages = 0;
            Rotated = false; AfterLegume = false; Repeats = 0;
            ClimateSum = 0; ClimateStages = 0;
            if (family == null || PrevFamily == null) return;
            if (PrevFamily != family)
            {
                Rotated = true;
                AfterLegume = PrevFamily == "legumes";
            }
            else
            {
                Rotated = RunAfterBreak;
                AfterLegume = RunAfterLegume;
                Repeats = FamilyRun;
            }
        }

        /// <summary>The plant here is gone (harvested, broken or dead): add it to the soil's history.</summary>
        /// <summary>Earlier crops of this family in a row on this farmland (soil fatigue); 0 after a different family.</summary>
        public int Fatigue => CropFamily != null && PrevFamily == CropFamily ? FamilyRun : 0;

        public void RecordCropHistory()
        {
            if (CropFamily == null) return;
            PrevCrop = CropType;
            if (PrevFamily == CropFamily) FamilyRun++;
            else
            {
                RunAfterBreak = PrevFamily != null;
                RunAfterLegume = PrevFamily == "legumes";
                PrevFamily = CropFamily;
                FamilyRun = 1;
            }
        }

        // Soil
        public Dictionary<string, float> Inoculum = new Dictionary<string, float>();
        /// <summary>NaN until first touched; then the soil pH.</summary>
        public float Ph = float.NaN;
        /// <summary>Total game hours at last soil decay update.</summary>
        public double LastSoilUpdateHours = -1;

        /// <summary>In-game day the soil became saturated (moisture above the waterlogged line), or -1 if it isn't.</summary>
        public double WetSinceDays = -1;

        /// <summary>Saturated for long enough to count as waterlogged.</summary>
        public bool Waterlogged;

        public bool Saturated => WetSinceDays >= 0;

        /// <summary>
        /// One moisture reading. Saturated soil becomes waterlogged after afterDays of unbroken
        /// saturation; any drier reading resets it. Returns true if anything changed.
        /// </summary>
        public bool UpdateWetness(bool wet, double totalDays, float afterDays)
        {
            bool changed = false;
            if (wet)
            {
                if (!Saturated || totalDays < WetSinceDays) { WetSinceDays = totalDays; changed = true; }
            }
            else if (Saturated) { WetSinceDays = -1; changed = true; }

            bool logged = wet && totalDays - WetSinceDays >= System.Math.Max(0, afterDays);
            if (logged != Waterlogged) { Waterlogged = logged; changed = true; }
            return changed;
        }

        public bool PlantInfected => !string.IsNullOrEmpty(PlantPathogen);

        public bool HasStrain => !string.IsNullOrEmpty(Strain);

        public bool IsEmpty => !PlantInfected && !HasStrain && PlantMaxSeverity <= 0 && Inoculum.Count == 0 && float.IsNaN(Ph) && !Saturated && !Waterlogged
            && CropType == null && PrevFamily == null;

        /// <summary>Clears the disease on the current plant.</summary>
        public void ClearPlant()
        {
            PlantPathogen = null;
            PlantSeverity = 0;
        }

        /// <summary>The plant is gone (harvested, broken, died): clear disease, strain and history.</summary>
        public void ClearCrop()
        {
            ClearPlant();
            PlantMaxSeverity = 0;
            Strain = null;
            StrainDisease = null;
            StrainWorn = false;
            CropType = null; CropFamily = null;
            IdealMin = float.NaN; IdealMax = float.NaN;
            Stages = 0; IdealStages = 0;
            Rotated = false; AfterLegume = false; Repeats = 0;
            ClimateSum = 0; ClimateStages = 0; Order = 0;
            NutrientsReturned = false;
        }

        public void SetSeverity(float s)
        {
            PlantSeverity = s;
            if (s > PlantMaxSeverity) PlantMaxSeverity = s;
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
            if (PlantMaxSeverity > 0) t.SetFloat("pm", PlantMaxSeverity);
            if (HasStrain)
            {
                t.SetString("sn", Strain);
                if (!string.IsNullOrEmpty(StrainDisease)) t.SetString("sd", StrainDisease);
                if (StrainWorn) t.SetBool("sw", true);
            }
            if (!float.IsNaN(Ph)) t.SetFloat("ph", Ph);
            t.SetDouble("lu", LastSoilUpdateHours);
            if (Saturated) t.SetDouble("ws", WetSinceDays);
            if (Waterlogged) t.SetBool("wl", true);
            if (CropType != null)
            {
                t.SetString("ct", CropType);
                if (CropFamily != null) t.SetString("cf", CropFamily);
                if (HasBand) { t.SetFloat("bl", IdealMin); t.SetFloat("bh", IdealMax); }
                t.SetInt("sg", Stages);
                t.SetInt("is", IdealStages);
                if (Rotated) t.SetBool("ro", true);
                if (AfterLegume) t.SetBool("al", true);
                if (Repeats > 0) t.SetInt("rp", Repeats);
                if (ClimateStages > 0) { t.SetFloat("cs", ClimateSum); t.SetInt("cn", ClimateStages); }
                if (Order != 0) t.SetFloat("oe", Order);
            }
            if (PrevFamily != null)
            {
                t.SetString("pf", PrevFamily);
                if (PrevCrop != null) t.SetString("pc", PrevCrop);
                t.SetInt("fr", FamilyRun);
                if (RunAfterBreak) t.SetBool("rb", true);
                if (RunAfterLegume) t.SetBool("rl", true);
            }

            var inoc = new TreeAttribute();
            foreach (var kv in Inoculum) inoc.SetFloat(kv.Key, kv.Value);
            t["inoc"] = inoc;

            parent[TreeKey] = t;
        }

        public void FromTree(ITreeAttribute parent)
        {
            Inoculum.Clear();
            ClearCrop();
            PrevFamily = null; PrevCrop = null; FamilyRun = 0; RunAfterBreak = false; RunAfterLegume = false;
            Ph = float.NaN;
            LastSoilUpdateHours = -1;
            WetSinceDays = -1;
            Waterlogged = false;

            if (!(parent[TreeKey] is ITreeAttribute t)) return;

            PlantPathogen = t.GetString("pp");
            PlantSeverity = t.GetFloat("ps");
            PlantMaxSeverity = t.GetFloat("pm");
            Strain = t.GetString("sn");
            StrainDisease = t.GetString("sd");
            StrainWorn = t.GetBool("sw");
            Ph = t.HasAttribute("ph") ? t.GetFloat("ph") : float.NaN;
            LastSoilUpdateHours = t.GetDouble("lu", -1);
            WetSinceDays = t.GetDouble("ws", -1);
            Waterlogged = t.GetBool("wl");
            CropType = t.GetString("ct");
            CropFamily = t.GetString("cf");
            IdealMin = t.HasAttribute("bl") ? t.GetFloat("bl") : float.NaN;
            IdealMax = t.HasAttribute("bh") ? t.GetFloat("bh") : float.NaN;
            Stages = t.GetInt("sg");
            IdealStages = t.GetInt("is");
            Rotated = t.GetBool("ro");
            AfterLegume = t.GetBool("al");
            Repeats = t.GetInt("rp");
            ClimateSum = t.GetFloat("cs");
            ClimateStages = t.GetInt("cn");
            Order = t.GetFloat("oe");
            PrevFamily = t.GetString("pf");
            PrevCrop = t.GetString("pc");
            FamilyRun = t.GetInt("fr");
            RunAfterBreak = t.GetBool("rb");
            RunAfterLegume = t.GetBool("rl");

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
