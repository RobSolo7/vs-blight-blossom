using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BlightBlossom.Data;
using BlightBlossom.Disease;
using HarmonyLib;
using BlightBlossom.Client;
using BlightBlossom.Discovery;
using BlightBlossom.Strains;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BlightBlossom
{
    public class BlightBlossomModSystem : ModSystem
    {
        public const string ModId = "blightblossom";
        const string ConfigFile = "blightblossom.json";

        // In singleplayer the client and the server each run their own copy of this mod system in
        // one process, sharing these statics. Each side registers itself. Patches are applied once
        // per process and never removed: the server can dispose its mod systems before its final
        // chunk save, and unpatching then saved every farmland without its disease data (soil,
        // pH, crop history all reset on reload). Every patch is a no-op when no mod system is live.
        static readonly List<BlightBlossomModSystem> live = new List<BlightBlossomModSystem>();
        static readonly object liveLock = new object();

        /// <summary>The running mod system: the server's if there is one (so its config wins), else the client's.</summary>
        public static BlightBlossomModSystem Instance
        {
            get
            {
                lock (liveLock)
                {
                    return live.FirstOrDefault(m => m.api?.Side == EnumAppSide.Server) ?? live.LastOrDefault();
                }
            }
        }

        /// <summary>Server-side disease engine. Null on a pure client.</summary>
        public static DiseaseEngine Engine { get; private set; }

        public BlightConfig Config { get; private set; } = new BlightConfig();

        static Harmony harmony;
        ICoreAPI api;
        SymptomClient symptoms;
        DiscoveryClient discoveryClient;
        DiscoveryServer discoveryServer;
        ExistingWorldNotice existingWorldNotice;
        bool ownsEngine;

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            Config = LoadConfig(api);
            api.RegisterBlockClass("BlightBlossom.BlockDike", typeof(Dike.BlockDike));
            api.RegisterBlockClass("BlightBlossom.BlockDikeCrossing", typeof(Dike.BlockDikeCrossing));

            lock (liveLock)
            {
                live.Add(this);
                if (harmony == null)
                {
                    harmony = new Harmony(ModId);
                    harmony.PatchAll(typeof(BlightBlossomModSystem).Assembly);
                }
            }
        }

        BlightConfig LoadConfig(ICoreAPI api)
        {
            string path = Path.Combine(GamePaths.ModConfig, ConfigFile);
            BlightConfig cfg;
            try
            {
                if (!File.Exists(path))
                {
                    cfg = new BlightConfig();
                    configReadOk = true;
                }
                else
                {
                    cfg = ConfigLoader.Parse(File.ReadAllText(path));
                    configReadOk = true;
                }
            }
            catch (Exception e)
            {
                // Don't overwrite a file the player is halfway through editing.
                Mod.Logger.Error("Could not read {0} ({1}). Using defaults for this session; fix or delete the file.", ConfigFile, e.Message);
                cfg = new BlightConfig();
                configReadOk = false;
            }
            SeverityBands.Set(cfg.Disease);
            return cfg;
        }

        bool configReadOk;

        /// <summary>Writes the config back with every current setting listed (new ones included).</summary>
        void SaveConfig(ICoreAPI api)
        {
            if (!configReadOk) return;
            try { api.StoreModConfig(Config, ConfigFile); }
            catch (Exception e) { Mod.Logger.Warning("Could not save {0}: {1}", ConfigFile, e.Message); }
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;

            var families = api.Assets.Get(new AssetLocation(ModId, "config/families.json")).ToObject<FamiliesFile>();
            var pathogens = api.Assets.Get(new AssetLocation(ModId, "config/pathogens.json")).ToObject<PathogensFile>();

            // Per-disease settings: mod defaults, then the player's config on top.
            Config.Pathogens ??= new Dictionary<string, Newtonsoft.Json.Linq.JObject>();
            foreach (var u in BlightConfig.MergeEntries(Config.Pathogens, pathogens.Pathogens, p => p.Code, "Code", "Look", "Color", "Particles"))
                Mod.Logger.Warning("Config Pathogens has '{0}', which is not a disease in this version. Ignored.", u);

            var registry = new CropRegistry(families, Config);
            Engine = new DiseaseEngine(api, Config, registry, pathogens.Pathogens);
            ownsEngine = true;
            StrainCatalog.Load(api);
            if (api is ICoreServerAPI sapiForStrains)
            {
                Engine.Strains = new StrainService(sapiForStrains, Config, Engine);
                Engine.Strains.Load();
            }

            int attached = 0;
            var summary = new SortedDictionary<string, SortedSet<string>>();
            foreach (var block in api.World.Blocks)
            {
                if (block?.Code == null || block.CropProps == null) continue;

                var info = registry.Register(block);
                string key = info.Family ?? "(no family - no diseases)";
                if (!summary.TryGetValue(key, out var set)) summary[key] = set = new SortedSet<string>();
                set.Add(block.Code.Domain + ":" + info.TypeName);

                if (info.Family == null) continue;   // every family crop: diseases, and the growing record

                var list = block.CropProps.Behaviors?.ToList() ?? new List<CropBehavior>();
                if (list.Any(b => b is DiseaseCropBehavior)) continue;
                list.Add(new DiseaseCropBehavior(block));
                block.CropProps.Behaviors = list.ToArray();
                attached++;
            }

            SaveConfig(api);
            Mod.Logger.Notification("Loaded {0} pathogens; disease tracking added to {1} crop blocks.", Engine.Pathogens.Count, attached);
            if (Config.LogCropAssignments)
            {
                foreach (var kv in summary)
                    Mod.Logger.Notification("  {0}: {1}", kv.Key, string.Join(", ", kv.Value));
            }
        }

        public override void StartClientSide(ICoreClientAPI capi)
        {
            // A client connected to someone else's server writes its own file only for Visuals.
            if (!capi.IsSinglePlayer && !File.Exists(Path.Combine(GamePaths.ModConfig, ConfigFile))) SaveConfig(capi);

            // Message types are registered in the same order on both sides.
            var channel = capi.Network.RegisterChannel(ModId)
                .RegisterMessageType<ConfigSyncPacket>()
                .RegisterMessageType<DiscoveredPacket>()
                .RegisterMessageType<DiscoverPacket>()
                .SetMessageHandler<ConfigSyncPacket>(packet => OnServerConfig(capi, packet))
                .SetMessageHandler<DiscoveredPacket>(packet => discoveryClient?.OnKnown(packet));

            capi.Event.BlockTexturesLoaded += () => StrainCatalog.Load(capi);
            symptoms = new SymptomClient(capi, Config);
            symptoms.Start();
            discoveryClient = new DiscoveryClient(capi, channel, () => Config);
            discoveryClient.Start();
        }

        void OnServerConfig(ICoreClientAPI capi, ConfigSyncPacket packet)
        {
            if (capi.IsSinglePlayer || string.IsNullOrEmpty(packet?.Json)) return; // same file on both sides
            try
            {
                Config = ConfigLoader.FromServer(packet.Json, Config);
                SeverityBands.Set(Config.Disease);
                if (StrainCatalog.File != null) StrainCatalog.ApplyConfig(capi, Config);
            }
            catch (Exception e)
            {
                Mod.Logger.Warning("Could not apply the server's settings: {0}", e.Message);
            }
        }

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            var channel = sapi.Network.RegisterChannel(ModId)
                .RegisterMessageType<ConfigSyncPacket>()
                .RegisterMessageType<DiscoveredPacket>()
                .RegisterMessageType<DiscoverPacket>();
            discoveryServer = new DiscoveryServer(channel, code => Engine?.Pathogens.ContainsKey(code) == true);
            channel.SetMessageHandler<DiscoverPacket>((player, packet) => discoveryServer.OnDiscover(player, packet));
            sapi.Event.PlayerJoin += player =>
            {
                channel.SendPacket(new ConfigSyncPacket { Json = ConfigLoader.Serialize(Config) }, player);
                discoveryServer.SendKnown(player);
            };

            existingWorldNotice = new ExistingWorldNotice(sapi, () => Config);
            sapi.Event.SaveGameLoaded += () =>
            {
                Engine?.Strains?.Load();
                existingWorldNotice.OnSaveGameLoaded();
            };
            sapi.Event.PlayerNowPlaying += player => existingWorldNotice.OnPlayerNowPlaying(player);
            sapi.Event.GameWorldSave += () => Engine?.Strains?.Save();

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
                        st.SetSeverity(Math.Clamp((float)args[1], 0.01f, 1f));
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
                .BeginSubCommand("chance")
                    .WithDescription("Show each disease's infection chance per growth stage for the crop you are looking at (pH, soil, waterlogging, weather included)")
                    .HandleWith(args => WithFarmland(args, (be, st) =>
                    {
                        var crop = Engine.Crops.Get(be.GetCrop());
                        if (crop == null) return "No crop with diseases here";
                        if (st.PlantInfected) return "Already infected with " + st.PlantPathogen + " (healthy crops roll for infection)";
                        var cond = Engine.ConditionsAt(be, sapi.World.Calendar.TotalHours, 0);
                        var parts = new List<string>();
                        foreach (var p in Engine.Pathogens.Values)
                        {
                            float susc = CropRegistry.Susceptibility(p, crop);
                            if (susc <= 0) continue;
                            float c = Engine.InfectionChance(be, st, p, crop, susc, cond);
                            parts.Add(p.Code + " " + (c * 100).ToString("0.0") + "%");
                        }
                        return crop.TypeName + ", pH " + st.Ph.ToString("0.00") + ": " + (parts.Count == 0 ? "no diseases" : string.Join(", ", parts));
                    }))
                .EndSubCommand()
                .BeginSubCommand("strain")
                    .WithDescription("Tag the seeds in your hand with a strain (none to remove). Resistant and heirloom need a disease.")
                    .WithArgs(parsers.Word("strain"), parsers.OptionalWord("disease"))
                    .HandleWith(args =>
                    {
                        var slot = args.Caller.Player?.InventoryManager?.ActiveHotbarSlot;
                        if (slot?.Itemstack == null || !StrainCatalog.IsSeed(slot.Itemstack)) return TextCommandResult.Error("Hold some seeds");
                        string strain = ((string)args[0])?.ToLowerInvariant();
                        string disease = args.Parsers[1].IsMissing ? null : ((string)args[1])?.ToLowerInvariant();
                        if (strain == "none") { StrainCatalog.Tag(slot.Itemstack, null, null); slot.MarkDirty(); return TextCommandResult.Success("Strain removed"); }
                        var def = StrainCatalog.Get(strain);
                        if (def == null) return TextCommandResult.Error("Unknown strain. Known: " + string.Join(", ", StrainCatalog.All.Select(d => d.Code)) + ", none");
                        if (def.HasNamedDisease && (disease == null || !Engine.Pathogens.ContainsKey(disease)))
                            return TextCommandResult.Error(strain + " needs a disease: " + string.Join(", ", Engine.Pathogens.Keys));
                        StrainCatalog.Tag(slot.Itemstack, strain, def.HasNamedDisease ? disease : null);
                        slot.MarkDirty();
                        return TextCommandResult.Success("Seeds tagged: " + strain + (def.HasNamedDisease ? " (" + disease + ")" : ""));
                    })
                .EndSubCommand()
                .BeginSubCommand("strainhere")
                    .WithDescription("Show which strain a wild crop of the type you are looking at would carry here")
                    .HandleWith(args =>
                    {
                        var sel = args.Caller.Player?.CurrentBlockSelection;
                        var block = sel == null ? null : api.World.BlockAccessor.GetBlock(sel.Position);
                        var crop = Engine?.Crops.Get(block);
                        if (crop == null) return TextCommandResult.Error("Look at a crop");
                        var found = Engine.Strains?.WildStrainAt(crop, sel.Position);
                        return TextCommandResult.Success(found == null ? "No strain in this patch" : "Strain here: " + found.Value.strain + (found.Value.disease != null ? " (" + found.Value.disease + ")" : ""));
                    })
                .EndSubCommand()
                .BeginSubCommand("strainodds")
                    .WithDescription("Scan wild-patch cells around you for a crop type and count strains (tests rarity)")
                    .WithArgs(parsers.Word("croptype"), parsers.OptionalInt("cells", 2000))
                    .HandleWith(args =>
                    {
                        string type = (string)args[0];
                        var crop = Engine?.Crops.All.FirstOrDefault(c => c.TypeName == type && c.Family != null);
                        if (crop == null) return TextCommandResult.Error("Unknown or untracked crop type");
                        int cells = Math.Clamp((int)args[1], 100, 200000);
                        int size = Math.Max(1, Config.Strains.PatchSize);
                        var p0 = args.Caller.Player.Entity.Pos.AsBlockPos;
                        var counts = new Dictionary<string, int>();
                        int side = (int)Math.Ceiling(Math.Sqrt(cells));
                        var pos = p0.Copy();
                        for (int i = 0; i < side * side; i++)
                        {
                            pos.Set(p0.X + (i % side) * size, p0.Y, p0.Z + (i / side) * size);
                            var f = Engine.Strains.WildStrainAt(crop, pos);
                            string k = f == null ? "none" : f.Value.strain;
                            counts[k] = counts.TryGetValue(k, out var c) ? c + 1 : 1;
                        }
                        return TextCommandResult.Success("Patches checked: " + side * side + ". " + string.Join(", ", counts.OrderBy(kv => kv.Key).Select(kv => kv.Key + " " + kv.Value + (kv.Key == "none" ? "" : " (1 in " + Math.Round(side * side / (double)kv.Value) + ")"))));
                    })
                .EndSubCommand()
                .BeginSubCommand("fatigue")
                    .WithDescription("Clear all strain fatigue")
                    .HandleWith(args => { Engine?.Strains?.ClearFatigue(); return TextCommandResult.Success("Strain fatigue cleared"); })
                .EndSubCommand()
                .BeginSubCommand("discoveries")
                    .WithDescription("Forget which diseases you've been told about, so the first-sighting messages show again")
                    .HandleWith(args =>
                    {
                        if (!(args.Caller.Player is IServerPlayer sp)) return TextCommandResult.Error("Players only");
                        sp.ServerData.CustomPlayerData.Remove(DiscoveryServer.DataKey);
                        discoveryServer.SendKnown(sp);
                        return TextCommandResult.Success("Disease discoveries reset");
                    })
                .EndSubCommand()
                .BeginSubCommand("notice")
                    .WithDescription("Show the warning about farms in a world the mod was added to")
                    .HandleWith(args =>
                    {
                        if (!(args.Caller.Player is IServerPlayer sp)) return TextCommandResult.Error("Players only");
                        return existingWorldNotice.Send(sp)
                            ? TextCommandResult.Success()
                            : TextCommandResult.Success("Realistic water and ideal-moisture growth are both off: nothing to warn about.");
                    })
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
            sb.Append(" (worst ").Append((st.PlantMaxSeverity * 100).ToString("0")).Append("%)");
            if (st.HasStrain)
            {
                sb.Append(" | Strain: ").Append(st.Strain);
                if (!string.IsNullOrEmpty(st.StrainDisease)) sb.Append(" vs ").Append(st.StrainDisease);
                if (st.StrainWorn) sb.Append(" (worn out here)");
                var crop2 = Engine.Crops.Get(be.GetCrop());
                if (crop2 != null) sb.Append(", ").Append(Engine.Strains?.CountInArea(be.Pos, crop2.TypeName, st.Strain, st.StrainDisease) ?? 0).Append(" in this area");
            }
            if (st.HasBand)
                sb.Append(" | Band ").Append((st.IdealMin * 100).ToString("0")).Append('-').Append((st.IdealMax * 100).ToString("0"))
                  .Append("%, ").Append(st.IdealStages).Append('/').Append(st.Stages).Append(" stages in it");
            if (st.Rotated) sb.Append(" | Rotated after ").Append(st.AfterLegume ? "legumes" : st.PrevFamily).Append(", repeats ").Append(st.Repeats);
            sb.Append(" | Soil history ").Append(st.PrevFamily ?? "none").Append(" x").Append(st.FamilyRun);
            if (st.PrevCrop != null) sb.Append(" (last ").Append(st.PrevCrop).Append(')');
            sb.Append(" | Harvest ").Append((DiseaseEngine.HarvestBonus(st, Config.Growing) * 100).ToString("+0;-0;0")).Append("% (order ").Append((st.Order * 100).ToString("+0;-0;0"))
              .Append(", fatigue x").Append(st.Fatigue).Append(", climate ").Append(st.ClimateStages > 0 ? (st.ClimateSum / st.ClimateStages).ToString("0.00") : "-").Append(')');
            sb.Append(" | pH ").Append(st.Ph.ToString("0.00"));
            var cond = Engine.ConditionsAt(be, be.Api.World.Calendar.TotalHours, 0);
            sb.Append(" | ").Append(cond.Temp.ToString("0")).Append("°C, air dampness ").Append((cond.Air * 100).ToString("0")).Append('%');
            sb.Append(" | Moisture ").Append((be.MoistureLevel * 100).ToString("0")).Append('%');
            if (Config.Irrigation.RealisticWater)
            {
                // The floor ground water keeps the soil at; above it is rain or watering that dries off over ~4 days.
                float? floor = Irrigation.WaterModel.FloorAt(be, Config.Irrigation);
                sb.Append(", ground water keeps it at ").Append(floor == null ? "? (chunk not loaded)" : (floor.Value * 100).ToString("0") + "%");
            }
            if (Config.Irrigation.SubsoilDrainage)
            {
                var drainage = Irrigation.Subsoil.Scan(be.Api.World.BlockAccessor, be.Pos);
                sb.Append(", drainage ").Append(drainage == null ? "? (chunk not loaded)" : drainage.Value.ToString().ToLowerInvariant());
            }
            if (st.Waterlogged) sb.Append(" (waterlogged)");
            else if (st.Saturated) sb.Append(" (saturated ").Append((be.Api.World.Calendar.TotalDays - st.WetSinceDays).ToString("0.0")).Append(" of ").Append(Config.Disease.WaterloggedAfterDays.ToString("0.#")).Append(" days)");
            sb.Append(" | Soil: ").Append(st.Inoculum.Count == 0 ? "clean" : string.Join(", ", st.Inoculum.Select(kv => kv.Key + " " + (kv.Value * 100).ToString("0") + "%")));
            return sb.ToString();
        }

        public override void Dispose()
        {
            symptoms?.Stop();
            symptoms = null;
            discoveryClient?.Stop();
            discoveryClient = null;
            if (ownsEngine) { Engine = null; ownsEngine = false; }

            api?.Logger?.Notification("[blightblossom] Mod system shutting down ({0}); patches stay so the final save keeps disease data", api.Side);
            lock (liveLock)
            {
                live.Remove(this);
            }
        }
    }
}
