using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProtoBuf;

namespace BlightBlossom.Data
{
    /// <summary>Reads the config text, moving settings from older layouts into the current one.</summary>
    public static class ConfigLoader
    {
        /// <summary>Old flat 0.1.0-dev keys -> (section, new key).</summary>
        static readonly Dictionary<string, (string, string)> v1Keys = new Dictionary<string, (string, string)>
        {
            { "DiseaseRateMultiplier", ("Disease", "RateMultiplier") },
            { "ProgressionMultiplier", ("Disease", "ProgressionMultiplier") },
            { "LethalDiseases", ("Disease", "LethalDiseases") },
            { "SoilPersistenceMultiplier", ("Soil", "PersistenceMultiplier") },
            { "DefaultSoilPh", ("Lime", "DefaultSoilPh") },
            { "LimePhPerUse", ("Lime", "PhPerUse") },
            { "MaxSoilPh", ("Lime", "MaxPh") },
            { "PhDriftPerYear", ("Lime", "PhDriftPerYear") },
            { "OverLimePh", ("Lime", "OverLimePh") },
            { "OverLimeGrowthPenalty", ("Lime", "OverLimeGrowthPenalty") },
            { "LimeItems", ("Lime", "Items") },
            { "StrainsEnabled", ("Strains", "Enabled") },
            { "StrainChanceMultiplier", ("Strains", "ChanceMultiplier") },
            { "SymptomParticles", ("Visuals", "Particles") },
            { "SymptomTint", ("Visuals", "SymptomTextures") },
            { "ExtraFamilyPatterns", ("Crops", "ExtraFamilyPatterns") },
            { "ExtraExcludedCrops", ("Crops", "ExtraExcludedCrops") },
        };

        public static BlightConfig Parse(string json)
        {
            var root = JObject.Parse(json);
            int version = root.Value<int?>("ConfigVersion") ?? 1;
            if (version < 2) MigrateV1(root);
            if (version < 3) MigrateV2(root);
            if (version < 4) MigrateV3(root);
            if (version < 5) MigrateV4(root);
            var cfg = root.ToObject<BlightConfig>(JsonSerializer.Create(new JsonSerializerSettings
            {
                ObjectCreationHandling = ObjectCreationHandling.Replace
            })) ?? new BlightConfig();
            cfg.ConfigVersion = new BlightConfig().ConfigVersion;
            cfg.Pathogens ??= new Dictionary<string, JObject>();
            cfg.StrainTypes ??= new Dictionary<string, JObject>();
            cfg.Disease ??= new DiseaseSettings();
            cfg.Soil ??= new SoilSettings();
            cfg.Lime ??= new LimeSettings();
            cfg.Strains ??= new StrainSettings();
            cfg.Visuals ??= new VisualSettings();
            cfg.Irrigation ??= new IrrigationSettings();
            cfg.Growing ??= new GrowingSettings();
            cfg.Crops ??= new CropSettings();
            return cfg;
        }

        static void MigrateV1(JObject root)
        {
            foreach (var kv in v1Keys)
            {
                var token = root[kv.Key];
                if (token == null) continue;
                root.Remove(kv.Key);
                var (section, key) = kv.Value;
                if (!(root[section] is JObject sec)) root[section] = sec = new JObject();
                sec[key] = token;
            }
            // DisabledPathogens -> Pathogens.<code>.Enabled = false
            if (root["DisabledPathogens"] is JArray disabled)
            {
                root.Remove("DisabledPathogens");
                if (!(root["Pathogens"] is JObject paths)) root["Pathogens"] = paths = new JObject();
                foreach (var code in disabled.Values<string>())
                {
                    if (string.IsNullOrEmpty(code)) continue;
                    if (!(paths[code] is JObject entry)) paths[code] = entry = new JObject();
                    entry["Enabled"] = false;
                }
            }
            root.Remove("_comment");
        }

        /// <summary>
        /// 0.1.x -> 0.2: lime no longer speeds up clubroot's decay in the soil (it suppresses
        /// infection; there's little evidence it shortens spore survival). Only reset values that
        /// still hold the old default, so a player's own tuning is kept. Strains.LoseAtSeverity
        /// (strain lost on a sick plant) was replaced by cross-pollination and is simply dropped.
        /// </summary>
        static void MigrateV2(JObject root)
        {
            if (root["Pathogens"]?["clubroot"]?["Ph"] is JObject ph
                && ph.Value<float?>("FastDecayAbove") == 7.0f && ph.Value<float?>("DecayMul") == 2f)
            {
                ph["FastDecayAbove"] = 99f;
                ph["DecayMul"] = 1f;
            }
            (root["Strains"] as JObject)?.Remove("LoseAtSeverity");
        }

        /// <summary>
        /// 0.2.0/0.2.1 -> 0.2.2: white rot is rarer and spreads less far (see below), and water reaches further, so a field between two channels is watered evenly
        /// and how deep the water sits sets how wet (about 90% level, 65% one block down, 45% two
        /// down). Only values still on the old defaults are moved; the fade (Strength, Reach,
        /// MaxDistance) moves as one, so a player's own tuning is never mixed with the new shape.
        /// </summary>
        static void MigrateV3(JObject root)
        {
            // White rot has to arrive and spreads root to root along a row, not across beds: half the
            // background chance, reach 1 block at half the weight, less spill into the next farmland.
            if (root["Pathogens"]?["whiterot"] is JObject wr)
            {
                if (wr.Value<float?>("BaseChance") == 0.004f) wr["BaseChance"] = 0.002f;
                if (wr.Value<int?>("NeighbourRadius") == 2 && wr.Value<float?>("NeighbourWeight") == 0.2f)
                {
                    wr["NeighbourRadius"] = 1;
                    wr["NeighbourWeight"] = 0.1f;
                }
                if (wr.Value<float?>("SpillToNeighbours") == 0.35f) wr["SpillToNeighbours"] = 0.15f;
            }
            if (!(root["Irrigation"] is JObject irr)) return;
            if (irr.Value<float?>("Strength") == 3f && irr.Value<float?>("Reach") == 0.85f && irr.Value<int?>("MaxDistance") == 4)
            {
                irr["Strength"] = 0.4f;
                irr["Reach"] = 5f;
                irr["MaxDistance"] = 8;
            }
            if (irr.Value<float?>("MaxSunken") == 0.8f) irr["MaxSunken"] = 0.68f;
            if (irr.Value<float?>("MaxDeep") == 0.45f) irr["MaxDeep"] = 0.47f;
            // Each rescan now reads 4x the blocks, so rescan less often (and a water table is slow anyway).
            if (irr.Value<float?>("RecheckHours") == 1f) irr["RecheckHours"] = 3f;
        }

        /// <summary>
        /// 0.2.2 rebalance (after the V3 changes): the ideal moisture band is the norm rather than a bonus (being
        /// out of it costs instead), the break-crop bonus halves, and the legume bonus moves into the
        /// crop order (families.json). The three long-lived soil diseases that kept cabbage, turnip,
        /// onion and flax below vanilla even when rotated (clubroot, white rot, Fusarium wilt) fade
        /// in about a year and leave less in the soil. Only values still on the old defaults are moved.
        /// </summary>
        static void MigrateV4(JObject root)
        {
            if (root["Growing"] is JObject g)
            {
                if (g.Value<float?>("IdealMoistureBonus") == 0.25f) g["IdealMoistureBonus"] = 0f;
                if (g.Value<float?>("RotationBonus") == 0.2f) g["RotationBonus"] = 0.1f;
                if (g.Value<float?>("AfterLegumeBonus") == 0.1f) g["AfterLegumeBonus"] = 0f;
            }
            if (!(root["Pathogens"] is JObject ps)) return;
            void Move(string code, string key, float from, float to)
            {
                if (ps[code] is JObject p && p.Value<float?>(key) == from) p[key] = to;
            }
            Move("clubroot", "BaseChance", 0.006f, 0.004f);
            Move("clubroot", "SoilHalfLifeMonths", 18f, 12f);
            Move("clubroot", "SoilDeposit", 0.6f, 0.3f);
            Move("whiterot", "SoilHalfLifeMonths", 60f, 12f);
            Move("whiterot", "SoilDeposit", 0.8f, 0.4f);
            Move("fusariumwilt", "BaseChance", 0.006f, 0.004f);
            Move("fusariumwilt", "SoilHalfLifeMonths", 30f, 12f);
            Move("fusariumwilt", "SoilDeposit", 0.7f, 0.3f);
        }

        public static string Serialize(BlightConfig cfg) => JsonConvert.SerializeObject(cfg, Formatting.Indented);

        /// <summary>
        /// The server's config replaces the client's in multiplayer (so tooltips, severity bands
        /// and lime checks match the server), except the client's own Visuals.
        /// </summary>
        public static BlightConfig FromServer(string serverJson, BlightConfig client)
        {
            var cfg = Parse(serverJson);
            if (client?.Visuals != null) cfg.Visuals = client.Visuals;
            cfg.LogCropAssignments = client?.LogCropAssignments ?? cfg.LogCropAssignments;
            return cfg;
        }
    }

    [ProtoContract]
    public class ConfigSyncPacket
    {
        [ProtoMember(1)] public string Json;
    }
}
