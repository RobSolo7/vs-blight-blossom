using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BlightBlossom.Data;
using BlightBlossom.Disease;
using HarmonyLib;
using BlightBlossom.Client;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BlightBlossom
{
    public class BlightBlossomModSystem : ModSystem
    {
        public const string ModId = "blightblossom";
        const string ConfigFile = "blightblossom.json";

        public static BlightBlossomModSystem Instance { get; private set; }

        /// <summary>Server-side disease engine. Null on a pure client.</summary>
        public static DiseaseEngine Engine { get; private set; }

        public BlightConfig Config { get; private set; } = new BlightConfig();

        static Harmony harmony;
        ICoreAPI api;
        SymptomClient symptoms;

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            Instance = this;
            Config = LoadConfig(api);

            if (harmony == null)
            {
                harmony = new Harmony(ModId);
                harmony.PatchAll(typeof(BlightBlossomModSystem).Assembly);
            }
        }

        BlightConfig LoadConfig(ICoreAPI api)
        {
            try
            {
                var cfg = api.LoadModConfig<BlightConfig>(ConfigFile);
                if (cfg == null)
                {
                    cfg = new BlightConfig();
                    api.StoreModConfig(cfg, ConfigFile);
                }
                return cfg;
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read {0}, using defaults: {1}", ConfigFile, e.Message);
                return new BlightConfig();
            }
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;

            var families = api.Assets.Get(new AssetLocation(ModId, "config/families.json")).ToObject<FamiliesFile>();
            var pathogens = api.Assets.Get(new AssetLocation(ModId, "config/pathogens.json")).ToObject<PathogensFile>();

            var registry = new CropRegistry(families, Config);
            Engine = new DiseaseEngine(api, Config, registry, pathogens.Pathogens);

            int attached = 0;
            var summary = new SortedDictionary<string, SortedSet<string>>();
            foreach (var block in api.World.Blocks)
            {
                if (block?.Code == null || block.CropProps == null) continue;

                var info = registry.Register(block);
                string key = info.Family ?? "(no family - no diseases)";
                if (!summary.TryGetValue(key, out var set)) summary[key] = set = new SortedSet<string>();
                set.Add(block.Code.Domain + ":" + info.TypeName);

                if (info.Family == null) continue;
                if (!Engine.Pathogens.Values.Any(p => CropRegistry.Susceptibility(p, info) > 0)) continue;

                var list = block.CropProps.Behaviors?.ToList() ?? new List<CropBehavior>();
                if (list.Any(b => b is DiseaseCropBehavior)) continue;
                list.Add(new DiseaseCropBehavior(block));
                block.CropProps.Behaviors = list.ToArray();
                attached++;
            }

            Mod.Logger.Notification("Loaded {0} pathogens; disease tracking added to {1} crop blocks.", Engine.Pathogens.Count, attached);
            if (Config.LogCropAssignments)
            {
                foreach (var kv in summary)
                    Mod.Logger.Notification("  {0}: {1}", kv.Key, string.Join(", ", kv.Value));
            }
        }

        public override void StartClientSide(ICoreClientAPI capi)
        {
            symptoms = new SymptomClient(capi, Config);
            symptoms.Start();
        }

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("blight")
                .WithDescription("Blight & Blossom admin and test tools. Look at a farmland or crop block.")
                .RequiresPrivilege(Privilege.controlserver)
                .RequiresPlayer()
                .BeginSubCommand("info")
                    .WithDescription("Show the disease state of the farmland you are looking at")
                    .HandleWith(args => WithFarmland(args, (be, st) => Describe(be, st)))
                .EndSubCommand()
                .BeginSubCommand("infect")
                    .WithDescription("Infect the crop you are looking at")
                    .WithArgs(parsers.Word("pathogen"), parsers.OptionalFloat("severity", 0.3f))
                    .HandleWith(args => WithFarmland(args, (be, st) =>
                    {
                        string code = (string)args[0];
                        if (!Engine.Pathogens.ContainsKey(code)) return "Unknown pathogen. Known: " + string.Join(", ", Engine.Pathogens.Keys);
                        st.PlantPathogen = code;
                        st.PlantSeverity = Math.Clamp((float)args[1], 0.01f, 1f);
                        be.MarkDirty(true);
                        return "Infected with " + code;
                    }))
                .EndSubCommand()
                .BeginSubCommand("soil")
                    .WithDescription("Set soil inoculum (0-1) for a pathogen on the farmland you are looking at")
                    .WithArgs(parsers.Word("pathogen"), parsers.Float("amount"))
                    .HandleWith(args => WithFarmland(args, (be, st) =>
                    {
                        string code = (string)args[0];
                        if (!Engine.Pathogens.ContainsKey(code)) return "Unknown pathogen. Known: " + string.Join(", ", Engine.Pathogens.Keys);
                        Engine.UpdateSoil(st);
                        st.Inoculum[code] = Math.Clamp((float)args[1], 0f, 1f);
                        be.MarkDirty(true);
                        return "Soil " + code + " set to " + st.Inoculum[code];
                    }))
                .EndSubCommand()
                .BeginSubCommand("clear")
                    .WithDescription("Remove all disease from the farmland you are looking at")
                    .HandleWith(args => WithFarmland(args, (be, st) =>
                    {
                        st.ClearPlant();
                        st.Inoculum.Clear();
                        be.MarkDirty(true);
                        return "Cleared";
                    }))
                .EndSubCommand()
                .BeginSubCommand("grow")
                    .WithDescription("Force the crop you are looking at to try its next growth stage")
                    .HandleWith(args => WithFarmland(args, (be, st) =>
                    {
                        bool grew = be.TryGrowCrop(sapi.World.Calendar.TotalHours);
                        return (grew ? "Grew. " : "Did not grow. ") + Describe(be, FieldStore.Get(be));
                    }))
                .EndSubCommand()
                .BeginSubCommand("crops")
                    .WithDescription("List which family each crop was assigned to")
                    .HandleWith(args =>
                    {
                        var sb = new StringBuilder();
                        foreach (var g in Engine.Crops.All.GroupBy(c => c.Family ?? "(none)").OrderBy(g => g.Key))
                            sb.AppendLine(g.Key + ": " + string.Join(", ", g.Select(c => c.Block.Code.Domain + ":" + c.TypeName).Distinct().OrderBy(s => s)));
                        return TextCommandResult.Success(sb.ToString());
                    })
                .EndSubCommand();
        }

        TextCommandResult WithFarmland(TextCommandCallingArgs args, System.Func<BlockEntityFarmland, FieldState, string> action)
        {
            if (Engine == null) return TextCommandResult.Error("Disease engine not loaded");
            var sel = args.Caller.Player?.CurrentBlockSelection;
            if (sel == null) return TextCommandResult.Error("Look at a farmland or crop block");

            var ba = api.World.BlockAccessor;
            var be = ba.GetBlockEntity(sel.Position) as BlockEntityFarmland
                     ?? ba.GetBlockEntity(sel.Position.DownCopy()) as BlockEntityFarmland;
            if (be == null) return TextCommandResult.Error("Not a farmland or crop block");

            var st = FieldStore.Get(be);
            Engine.UpdateSoil(st);
            return TextCommandResult.Success(action(be, st));
        }

        string Describe(BlockEntityFarmland be, FieldState st)
        {
            var crop = Engine.Crops.Get(be.GetCrop());
            var sb = new StringBuilder();
            sb.Append("Crop: ").Append(crop == null ? "none" : crop.TypeName + " (" + (crop.Family ?? "no family") + ")");
            sb.Append(" | Plant: ").Append(st.PlantInfected ? st.PlantPathogen + " " + (st.PlantSeverity * 100).ToString("0") + "%" : "healthy");
            sb.Append(" | pH ").Append(st.Ph.ToString("0.00"));
            sb.Append(" | Moisture ").Append((be.MoistureLevel * 100).ToString("0")).Append('%');
            sb.Append(" | Soil: ").Append(st.Inoculum.Count == 0 ? "clean" : string.Join(", ", st.Inoculum.Select(kv => kv.Key + " " + (kv.Value * 100).ToString("0") + "%")));
            return sb.ToString();
        }

        public override void Dispose()
        {
            symptoms?.Stop();
            symptoms = null;
            if (Instance == this) { Instance = null; Engine = null; }
            harmony?.UnpatchAll(ModId);
            harmony = null;
        }
    }
}
