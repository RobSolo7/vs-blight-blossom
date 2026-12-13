using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BlightBlossom.Data;
using BlightBlossom.Disease;
using HarmonyLib;
using Newtonsoft.Json;
using Vintagestory.API.Datastructures;

// Offline sanity checks for things that don't need a running game:
//  1. JSON data files parse and every pathogen/family reference is valid
//  2. Crop names (vanilla + known modded) land in the expected family
//  3. Disease state survives a save/load round trip
//  4. Every Harmony patch finds its target method
static class Program
{
    static int failures;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "  PASS " : "  FAIL ") + what); if (!ok) failures++; }

    /// <summary>Stands in for a game interface: answers the calls it's told about, notes every call.</summary>
    public class Fake : DispatchProxy
    {
        public Dictionary<string, Func<object[], object>> On = new();
        public List<string> Calls = new();
        protected override object Invoke(MethodInfo m, object[] args)
        {
            Calls.Add(m.Name);
            if (On.TryGetValue(m.Name, out var f)) return f(args);
            return m.ReturnType.IsValueType && m.ReturnType != typeof(void) ? Activator.CreateInstance(m.ReturnType) : null;
        }
        public static (T obj, Fake fake) Of<T>() where T : class { var o = Create<T, Fake>(); return (o, (Fake)(object)o); }
    }

    static void CheckDikeBreaking()
    {
        BlightBlossom.Dike.BlockDike Dike(string grass, int id)
        {
            var v = new Vintagestory.API.Datastructures.OrderedDictionary<string, string> { ["depth"] = "1", ["soil"] = "medium", ["conn"] = "ns", ["grass"] = grass };
            var b = new BlightBlossom.Dike.BlockDike { BlockId = id, Code = new Vintagestory.API.Common.AssetLocation("blightblossom", $"dike-1-medium-ns-{grass}"), Resistance = 1 };
            b.VariantStrict = v;
            var variant = typeof(Vintagestory.API.Common.RegistryObject).GetField("Variant");
            variant.SetValue(b, Activator.CreateInstance(variant.FieldType, v));
            return b;
        }
        var bare = Dike("none", 1);
        // Which block ends up placed, and what drops, when a player breaks `block` on the server.
        (bool cleared, int? placed, int drops, string asked) Break(BlightBlossom.Dike.BlockDike block, Vintagestory.API.Common.EnumTool? tool)
        {
            bool cleared; int? placed = null; string asked = null; int drops = 0;
            var (ba, fba) = Fake.Of<Vintagestory.API.Common.IBlockAccessor>();
            fba.On["ExchangeBlock"] = fba.On["SetBlock"] = a => { placed = (int)a[0]; return null; };
            var (world, fw) = Fake.Of<Vintagestory.API.Common.IWorldAccessor>();
            fw.On["get_Side"] = _ => Vintagestory.API.Common.EnumAppSide.Server;
            fw.On["get_BlockAccessor"] = _ => ba;
            fw.On["GetBlock"] = a => { asked = a[0].ToString(); return bare; };
            fw.On["GetItem"] = _ => new Vintagestory.API.Common.Item(7) { Code = new Vintagestory.API.Common.AssetLocation("game", "drygrass") };
            fw.On["SpawnItemEntity"] = _ => { drops++; return null; };
            cleared = block.ClearGrass(world, new Vintagestory.API.MathTools.BlockPos(0, 0, 0, 0), null, tool, false);
            return (cleared, placed, drops, asked);
        }
        var cut = new[] { "verysparse", "sparse", "normal" }.Select((g, i) => Break(Dike(g, i + 2), null)).ToList();
        Check(cut.All(c => c.cleared && c.placed == 1 && c.drops == 0 && c.asked == "blightblossom:dike-1-medium-ns-none"), "breaking a grassy dike clears the grass and leaves the bare dike");
        var again = Break(bare, null);
        Check(!again.cleared && again.placed == null, "a bare dike has no grass to clear, so it breaks as usual");
        Check(Break(Dike("normal", 4), Vintagestory.API.Common.EnumTool.Knife).drops == 1 && Break(Dike("sparse", 3), Vintagestory.API.Common.EnumTool.Knife).drops == 0,
            "a knife on full grown grass gives one dry grass");
        Check(Dike("normal", 4).GetResistance(null, null) < bare.GetResistance(null, null), "grass comes off quicker than the dike breaks");
        var guard = new BlightBlossom.Dike.DikeGrass.HoldGuard();
        bool before = guard.StillHeld(0);
        guard.Cut(1000);
        bool held = Enumerable.Range(1, 100).All(i => guard.StillHeld(1000 + i * 40));
        Check(!before && held && !guard.StillHeld(1000 + 100 * 40 + 300), "holding the button stops at the bare dike; letting go and breaking again takes it");
    }

    static int Main(string[] args)
    {
        // Preview mode: apply every symptom look to raw textures, for the preview sheets.
        //   dotnet run -c Release -- preview <indir with .argb files> <outdir>
        if (args.Length == 3 && args[0] == "preview")
        {
            Directory.CreateDirectory(args[2]);
            foreach (var f in Directory.GetFiles(args[1], "*.argb"))
            {
                var data = File.ReadAllBytes(f);
                int w = BitConverter.ToInt32(data, 0), h = BitConverter.ToInt32(data, 4);
                var px = new int[w * h];
                Buffer.BlockCopy(data, 8, px, 0, w * h * 4);
                string name = Path.GetFileNameWithoutExtension(f);
                foreach (var look in BlightBlossom.Client.SymptomLooks.All)
                    for (int stage = 1; stage <= 3; stage++)
                        File.WriteAllBytes(Path.Combine(args[2], $"{name}__{look}__{stage}.rgba"),
                            BlightBlossom.Client.SymptomLooks.Apply(px, w, h, look, stage, BlightBlossom.Client.SymptomLooks.SeedFor(name)));
            }
            return 0;
        }

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
        string cfgDir = Path.Combine(root, "resources/assets/blightblossom/config");

        // Example config: the file a new world writes, with every disease and strain filled in.
        //   dotnet run -c Release -- example-config <out.json>
        if (args.Length == 2 && args[0] == "example-config")
        {
            var ex = new BlightConfig();
            BlightConfig.MergeEntries(ex.Pathogens, JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json"))).Pathogens, p => p.Code, "Code", "Look", "Color", "Particles");
            BlightConfig.MergeEntries(ex.StrainTypes, JsonConvert.DeserializeObject<StrainsFile>(File.ReadAllText(Path.Combine(cfgDir, "strains.json"))).Strains, x => x.Code, "Code", "Color");
            File.WriteAllText(args[1], ConfigLoader.Serialize(ex));
            return 0;
        }

        Console.WriteLine("1. Data files");
        var families = JsonConvert.DeserializeObject<FamiliesFile>(File.ReadAllText(Path.Combine(cfgDir, "families.json")));
        var pathogens = JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json")));
        var lang = JsonConvert.DeserializeObject<System.Collections.Generic.Dictionary<string, string>>(File.ReadAllText(Path.Combine(root, "resources/assets/blightblossom/lang/en.json")));
        Check(families.Families.Length == 12, $"12 families ({families.Families.Length})");
        Check(pathogens.Pathogens.Length >= 10, $"pathogens loaded ({pathogens.Pathogens.Length})");
        var famCodes = families.Families.Select(f => f.Code).ToHashSet();
        foreach (var p in pathogens.Pathogens)
        {
            var badFam = p.Hosts.Keys.Where(k => k.StartsWith("family:") && !famCodes.Contains(k.Substring(7))).ToList();
            Check(badFam.Count == 0, $"{p.Code}: host families exist {string.Join(",", badFam)}");
            Check(lang.ContainsKey("pathogen-" + p.Code), $"{p.Code}: has a lang name");
            Check(BlightBlossom.Client.SymptomLooks.All.Contains(p.Look), $"{p.Code}: look '{p.Look}' exists");
        }
        Check(pathogens.Pathogens.First(p => p.Code == "clubroot").Effect == EffectType.Lethal, "effect enum parses (clubroot = lethal)");
        Check(pathogens.Pathogens.First(p => p.Code == "clubroot").Ph.SuppressAbove == 7.2f, "nested ph settings parse");

        Console.WriteLine("2. Crop family matching");
        var cfg = new BlightConfig();
        var expect = new (string type, string family)[] {
            ("spelt","grasses"),("rye","grasses"),("rice","grasses"),("corn","grasses"),("sugarcane","grasses"),
            ("cabbage","brassicas"),("turnip","brassicas"),
            ("carrot","umbellifers"),("parsnip","umbellifers"),("fennel","umbellifers"),
            ("onion","alliums"),("soybean","legumes"),("peanut","legumes"),("licorice","legumes"),
            ("pumpkin","cucurbits"),("potato","nightshades"),("sunflower","asters"),("flax","flax"),
            ("amaranth","amaranths"),("sugarbeet","amaranths"),("cassava","spurges"),("pineapple","bromeliads"),
            ("aloe",null),("healbulb",null),("peppermint",null),("buckwheat",null),("sweetpotato",null),
            ("tomato","nightshades"),("garlic","alliums"),("watermelon","cucurbits"),("chickpea","legumes"),("barley","grasses")
        };
        var patterns = families.Families.SelectMany(f => f.Patterns.Select(p => (f.Code, p))).ToList();
        foreach (var (type, fam) in expect)
        {
            string got = families.Exclude.Any(e => Wildcard.Match(e, type)) ? null
                : patterns.FirstOrDefault(x => Wildcard.Match(x.p, type)).Code;
            Check(got == fam, $"{type} -> {got ?? "none"} (expected {fam ?? "none"})");
        }

        Console.WriteLine("3. Save/load round trip");
        var st = new FieldState { PlantPathogen = "clubroot", PlantSeverity = 0.42f, Ph = 7.1f, LastSoilUpdateHours = 1234.5 };
        st.Inoculum["clubroot"] = 0.6f; st.Inoculum["whiterot"] = 0.1f;
        var tree = new TreeAttribute();
        st.ToTree(tree);
        var bytes = tree.ToBytes();
        var tree2 = TreeAttribute.CreateFromBytes(bytes);
        var st2 = new FieldState(); st2.FromTree(tree2);
        Check(st2.PlantPathogen == "clubroot" && Math.Abs(st2.PlantSeverity - 0.42f) < 1e-5, "plant state");
        Check(Math.Abs(st2.Ph - 7.1f) < 1e-5 && st2.LastSoilUpdateHours == 1234.5, "pH and timestamp");
        Check(st2.Inoculum.Count == 2 && Math.Abs(st2.GetInoculum("clubroot") - 0.6f) < 1e-5, "soil inoculum");
        var empty = new TreeAttribute(); new FieldState().ToTree(empty);
        Check(!empty.HasAttribute(FieldState.TreeKey), "clean soil writes nothing");

        Console.WriteLine("4. Symptom visuals");
        {
            // PNG writer: signature, chunks and pixel data round-trip
            var rgba = new byte[] { 255,0,0,255,  0,255,0,128,  0,0,255,0,  10,20,30,40 };
            var png = BlightBlossom.Client.Png.EncodeRgba(2, 2, rgba);
            Check(png.Length > 33 && png[0] == 137 && png[1] == 80 && png[2] == 78 && png[3] == 71, "PNG signature");
            int idat = 8 + 25; // after signature and IHDR chunk
            int len = (png[idat] << 24) | (png[idat + 1] << 16) | (png[idat + 2] << 8) | png[idat + 3];
            using var zs = new System.IO.Compression.ZLibStream(new MemoryStream(png, idat + 8, len), System.IO.Compression.CompressionMode.Decompress);
            var raw = new MemoryStream(); zs.CopyTo(raw); var pix = raw.ToArray();
            Check(pix.Length == 2 * (1 + 8) && pix[0] == 0 && pix[1] == 255 && pix[9] == 0 && pix[10 + 7] == 40, "PNG pixel data round-trips");
            File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "png-check.png"), png);

            // Severity stages match the info text thresholds
            Check(BlightBlossom.Client.SymptomRegistry.StageFor(0.2f) == 0 && BlightBlossom.Client.SymptomRegistry.StageFor(0.25f) == 1
                  && BlightBlossom.Client.SymptomRegistry.StageFor(0.5f) == 2 && BlightBlossom.Client.SymptomRegistry.StageFor(0.85f) == 3, "symptom stages 25/50/85%");

            // Looks: alpha kept, deterministic, stronger at later stages, and all six differ
            var leaf = new int[16 * 16];
            for (int i = 0; i < leaf.Length; i++) leaf[i] = (i % 5 == 0) ? 0 : unchecked((int)0xFF3C7A2A) + (i % 7) * 0x000500;
            int seed = BlightBlossom.Client.SymptomLooks.SeedFor("test");
            double Diff(byte[] a) { double d = 0; for (int i = 0; i < leaf.Length; i++) { int c = leaf[i]; d += Math.Abs(a[i*4] - ((c >> 16) & 255)) + Math.Abs(a[i*4+1] - ((c >> 8) & 255)) + Math.Abs(a[i*4+2] - (c & 255)); } return d; }
            var outputs = new System.Collections.Generic.List<string>();
            foreach (var look in BlightBlossom.Client.SymptomLooks.All)
            {
                var s1 = BlightBlossom.Client.SymptomLooks.Apply(leaf, 16, 16, look, 1, seed);
                var s3 = BlightBlossom.Client.SymptomLooks.Apply(leaf, 16, 16, look, 3, seed);
                var again = BlightBlossom.Client.SymptomLooks.Apply(leaf, 16, 16, look, 3, seed);
                bool alphaKept = true;
                for (int i = 0; i < leaf.Length; i++) if (s3[i * 4 + 3] != ((leaf[i] >> 24) & 255)) alphaKept = false;
                Check(alphaKept && s3.AsSpan().SequenceEqual(again) && Diff(s3) > Diff(s1) && Diff(s1) > 0, $"look '{look}': visible, stronger when worse, stable, keeps transparency");
                outputs.Add(Convert.ToBase64String(s3));
            }
            Check(outputs.Distinct().Count() == BlightBlossom.Client.SymptomLooks.All.Length, "all six looks are different");

            // On demand: the first draw of a sick crop asks for textures and leaves the mesh alone
            var tt = typeof(BlightBlossom.Client.TintedTextures);
            BlightBlossom.Client.TintedTextures.Reset();
            var mesh = new Vintagestory.API.Client.MeshData(4, 6, false, true, true, false);
            mesh.VerticesPerFace = 4;
            float[] uvs = { 0.1f,0.1f, 0.2f,0.1f, 0.2f,0.2f, 0.1f,0.2f };
            for (int i = 0; i < 4; i++) mesh.AddVertex(0, 0, 0, uvs[i * 2], uvs[i * 2 + 1], new byte[] { 255, 255, 255, 255 });
            var block = new Vintagestory.API.Common.Block { BlockId = 42 };
            var first = mesh;
            BlightBlossom.Client.TintedTextures.Apply(block, ref first, "blight", 2);
            Check(ReferenceEquals(first, mesh) && BlightBlossom.Client.TintedTextures.HasPending, "first sick draw requests textures, mesh unchanged");

            // Once built: a face inside the original texture moves to the same spot in the copy
            var remapType = tt.GetNestedType("Remap", BindingFlags.NonPublic);
            var remap = Activator.CreateInstance(remapType);
            var orig = new Vintagestory.API.Client.TextureAtlasPosition { x1 = 0.1f, y1 = 0.1f, x2 = 0.2f, y2 = 0.2f, atlasTextureId = 7 };
            var tint = new Vintagestory.API.Client.TextureAtlasPosition { x1 = 0.5f, y1 = 0.6f, x2 = 0.55f, y2 = 0.65f, atlasTextureId = 7 };
            remapType.GetField("Orig").SetValue(remap, orig);
            ((Vintagestory.API.Client.TextureAtlasPosition[])remapType.GetField("ByStage").GetValue(remap))[2] = tint;
            var arr = Array.CreateInstance(remapType, 1); arr.SetValue(remap, 0);
            var dict = tt.GetField("byBlock", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            dict.GetType().GetMethod("TryAdd").Invoke(dict, new object[] { (42, "blight"), arr });
            var m2 = mesh;
            BlightBlossom.Client.TintedTextures.Apply(block, ref m2, "blight", 2);
            Check(!ReferenceEquals(m2, mesh) && mesh.Uv[0] == 0.1f, "original mesh left untouched (shared by all crops)");
            Check(Math.Abs(m2.Uv[0] - 0.5f) < 1e-5 && Math.Abs(m2.Uv[4] - 0.55f) < 1e-5 && Math.Abs(m2.Uv[5] - 0.65f) < 1e-5, "UVs moved onto the symptom texture");
            var m3 = mesh;
            BlightBlossom.Client.TintedTextures.Apply(block, ref m3, "rust", 2);
            Check(ReferenceEquals(m3, mesh), "a different disease look is built separately");
            BlightBlossom.Client.TintedTextures.Reset();
        }

        Console.WriteLine("5. Seed strains");
        {
            var strains = JsonConvert.DeserializeObject<StrainsFile>(File.ReadAllText(Path.Combine(cfgDir, "strains.json")));
            BlightBlossom.Strains.StrainCatalog.Set(strains);
            Check(strains.Strains.Length == 4 && strains.Strains.All(x => lang.ContainsKey("strain-" + x.Code)), "4 strains, each with a name");
            double any = strains.Strains.Sum(x => 1.0 / x.Odds);
            Check(Math.Abs(1 / any - 105) < 2, $"any strain about 1 in 105 ({1 / any:0})");

            // Rarity: roll a million wild patch cells with the real hash and count
            var counts = new System.Collections.Generic.Dictionary<string, int>();
            int n = 1_000_000;
            for (int i = 0; i < n; i++)
            {
                float r = BlightBlossom.Strains.StrainService.Hash01(12345, i % 1000, i / 1000, 777);
                var d = BlightBlossom.Strains.StrainService.Roll(r, strains.Strains, 1f);
                if (d != null) counts[d.Code] = counts.TryGetValue(d.Code, out var c) ? c + 1 : 1;
            }
            foreach (var def in strains.Strains)
            {
                double expected = n / def.Odds;
                int got = counts.TryGetValue(def.Code, out var c) ? c : 0;
                Check(Math.Abs(got - expected) < expected * 0.15 + 10, $"{def.Code}: 1 in {def.Odds} -> {got} of {n} (expected ~{expected:0})");
            }
            var doubled = BlightBlossom.Strains.StrainService.Roll(0.012f, strains.Strains, 2f);
            Check(doubled != null && BlightBlossom.Strains.StrainService.Roll(0.012f, strains.Strains, 1f) == null, "StrainChanceMultiplier 2 makes strains twice as common");

            // Effects
            float M(string strain, string named, string p, bool worn = false) => BlightBlossom.Strains.StrainCatalog.DiseaseMul(strain, named, p, worn);
            Check(M("resistant", "clubroot", "clubroot") == 0.15f && M("resistant", "clubroot", "whitemold") == 1f, "Resistant: 85% less of its disease, normal for others");
            Check(M("hardy", null, "clubroot") == 0.6f && M("hardy", null, "whitemold") == 0.6f, "Hardy: 40% less of everything");
            Check(M("bountiful", null, "clubroot") == 1f && BlightBlossom.Strains.StrainCatalog.YieldMul("bountiful") == 1.25f, "Bountiful: no protection, 25% more produce");
            Check(M("heirloom", "clubroot", "clubroot") == 0.15f && M("heirloom", "clubroot", "whitemold") == 0.6f && BlightBlossom.Strains.StrainCatalog.YieldMul("heirloom") == 1.1f, "Heirloom: both protections and 10% more produce");
            Check(M("resistant", "clubroot", "clubroot", true) == 1f && M("hardy", null, "clubroot", true) == 1f, "worn-out strain loses its protection");

            // Seeds carry the strain
            var seed = new Vintagestory.API.Common.ItemStack();
            BlightBlossom.Strains.StrainCatalog.Tag(seed, "resistant", "clubroot");
            Check(BlightBlossom.Strains.StrainCatalog.TryGetStrain(seed, out var sn, out var sd) && sn == "resistant" && sd == "clubroot", "seed stack carries strain and disease");
            var plain = new Vintagestory.API.Common.ItemStack();
            Check(!seed.Attributes.Equals(null, plain.Attributes), "strain seed attributes differ from plain seed (won't stack)");
            BlightBlossom.Strains.StrainCatalog.Tag(seed, null, null);
            Check(!BlightBlossom.Strains.StrainCatalog.TryGetStrain(seed, out _, out _), "strain can be removed");

            // Field state remembers strain, worst severity and wear
            var fs = new FieldState { Strain = "heirloom", StrainDisease = "whiterot", StrainWorn = true };
            fs.SetSeverity(0.6f); fs.SetSeverity(0.2f);
            var ft = new TreeAttribute(); fs.ToTree(ft);
            var fs2 = new FieldState(); fs2.FromTree(TreeAttribute.CreateFromBytes(ft.ToBytes()));
            Check(fs2.Strain == "heirloom" && fs2.StrainDisease == "whiterot" && fs2.StrainWorn && Math.Abs(fs2.PlantMaxSeverity - 0.6f) < 1e-5, "strain, worst severity and wear survive save/load");
            fs2.ClearCrop();
            Check(!fs2.HasStrain && fs2.PlantMaxSeverity == 0 && !fs2.PlantInfected, "harvest clears the plant's strain and history");
        }

        Console.WriteLine("5b. Waterlogging");
        {
            var w = new FieldState();
            w.UpdateWetness(true, 10, 3);
            Check(w.Saturated && !w.Waterlogged, "saturated soil isn't waterlogged straight away");
            w.UpdateWetness(true, 12.9, 3);
            Check(!w.Waterlogged, "still not waterlogged after 2.9 days");
            w.UpdateWetness(true, 13.1, 3);
            Check(w.Waterlogged, "waterlogged after 3 days of saturation");
            w.UpdateWetness(false, 13.2, 3);
            Check(!w.Waterlogged && !w.Saturated, "one drier reading clears it");
            w.UpdateWetness(true, 14, 3); w.UpdateWetness(true, 15, 3);
            Check(!w.Waterlogged, "a rainy spell shorter than 3 days doesn't count");
            var wt = new TreeAttribute(); w.UpdateWetness(true, 18, 3); w.ToTree(wt);
            var w2 = new FieldState(); w2.FromTree(TreeAttribute.CreateFromBytes(wt.ToBytes()));
            Check(w2.Waterlogged && w2.WetSinceDays == 14, "waterlogging survives save/load and syncs to clients");
            var w3 = new FieldState(); w3.UpdateWetness(true, 5, 0);
            Check(w3.Waterlogged, "WaterloggedAfterDays 0 = immediate");
        }

        Console.WriteLine("6. Config");
        {
            // Defaults round-trip and every section is present
            var def = new BlightConfig();
            var back = ConfigLoader.Parse(ConfigLoader.Serialize(def));
            Check(back.Disease.RateMultiplier == 1 && back.Lime.Items.Count == 1 && back.Strains.SeedsPerHarvest == 2 && back.Visuals.ParticleRange == 48,
                "default config saves and loads unchanged (lime list not duplicated)");

            // Old flat layout moves into sections
            var v1 = "{ \"DiseaseRateMultiplier\": 2.5, \"LimeItems\": [\"game:lime\", \"mymod:chalk\"], \"StrainsEnabled\": false, \"SymptomTint\": false, \"DisabledPathogens\": [\"whiterot\"], \"ExtraExcludedCrops\": [\"*mint*\"] }";
            var m = ConfigLoader.Parse(v1);
            Check(m.Disease.RateMultiplier == 2.5f && m.Lime.Items.SequenceEqual(new[] { "game:lime", "mymod:chalk" }) && !m.Strains.Enabled
                  && !m.Visuals.SymptomTextures && m.Crops.ExtraExcludedCrops.Contains("*mint*") && m.ConfigVersion == def.ConfigVersion,
                "old flat config is moved into the new sections");
            var defs = JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json"))).Pathogens;
            BlightConfig.MergeEntries(m.Pathogens, defs, p => p.Code, "Code", "Look", "Color", "Particles");
            Check(!defs.First(p => p.Code == "whiterot").Enabled && defs.Where(p => p.Code != "whiterot").All(p => p.Enabled), "old DisabledPathogens becomes Enabled: false");

            // Per-disease entries: user values win, everything else is listed with its default
            var cfg2 = new BlightConfig();
            cfg2.Pathogens["clubroot"] = Newtonsoft.Json.Linq.JObject.Parse("{ \"BaseChance\": 0.5, \"Effect\": \"Yield\", \"Hosts\": { \"family:brassicas\": 0.2 }, \"Trigger\": { \"TempMin\": 2 } }");
            cfg2.Pathogens["nosuchthing"] = new Newtonsoft.Json.Linq.JObject();
            var defs2 = JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json"))).Pathogens;
            var club0 = JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json"))).Pathogens.First(p => p.Code == "clubroot");
            var unknown = BlightConfig.MergeEntries(cfg2.Pathogens, defs2, p => p.Code, "Code", "Look", "Color", "Particles");
            var club = defs2.First(p => p.Code == "clubroot");
            Check(club.BaseChance == 0.5f && club.Effect == EffectType.Yield && club.Hosts["family:brassicas"] == 0.2f && club.Trigger.TempMin == 2,
                "a disease's config entry overrides its defaults (incl. hosts and trigger)");
            Check(club.Trigger.TempMax == club0.Trigger.TempMax && club.SoilHalfLifeMonths == club0.SoilHalfLifeMonths && club.Ph.SuppressAbove == club0.Ph.SuppressAbove,
                "fields left out of the entry keep their defaults");
            Check(cfg2.Pathogens.Count == defs2.Length + 1 && unknown.SequenceEqual(new[] { "nosuchthing" }), "every disease is listed in the config; unknown entries are reported");
            var entry = cfg2.Pathogens["clubroot"];
            Check(entry["Effect"]?.ToString() == "Yield" && entry["Code"] == null && entry["Look"] == null && entry["Trigger"]?["TempMax"] != null && entry["Enabled"] != null,
                "written entry is complete and readable (effect as a word, no internal fields)");

            // Bait items are an array, so a saved entry replaces them rather than adding to them on every load
            var cfgB = new BlightConfig();
            cfgB.Pathogens["whiterot"] = Newtonsoft.Json.Linq.JObject.Parse("{ \"Bait\": { \"Items\": [\"game:vegetable-onion\"], \"Kill\": 0.5 } }");
            var defsB = JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json"))).Pathogens;
            BlightConfig.MergeEntries(cfgB.Pathogens, defsB, p => p.Code, "Code", "Look", "Color", "Particles");
            var defsB2 = JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json"))).Pathogens;
            BlightConfig.MergeEntries(cfgB.Pathogens, defsB2, p => p.Code, "Code", "Look", "Color", "Particles");
            var wrB = defsB2.First(p => p.Code == "whiterot");
            Check(wrB.Bait.Items.SequenceEqual(new[] { "game:vegetable-onion" }) && wrB.Bait.Kill == 0.5f,
                "a disease's bait list in the config replaces the default and doesn't grow on reload");

            // Per-strain entries
            var sf = JsonConvert.DeserializeObject<StrainsFile>(File.ReadAllText(Path.Combine(cfgDir, "strains.json")));
            var cfg3 = new BlightConfig();
            cfg3.StrainTypes["bountiful"] = Newtonsoft.Json.Linq.JObject.Parse("{ \"Odds\": 3000, \"YieldMul\": 1.5 }");
            cfg3.StrainTypes["hardy"] = Newtonsoft.Json.Linq.JObject.Parse("{ \"Enabled\": false }");
            BlightBlossom.Strains.StrainCatalog.Set(sf);
            BlightBlossom.Strains.StrainCatalog.ApplyConfig(null, cfg3);
            Check(BlightBlossom.Strains.StrainCatalog.Get("bountiful").Odds == 3000 && BlightBlossom.Strains.StrainCatalog.YieldMul("bountiful") == 1.5f,
                "strain config entry changes odds and yield");
            int hardyHits = 0;
            for (int i = 0; i < 200000; i++)
                if (BlightBlossom.Strains.StrainService.Roll(BlightBlossom.Strains.StrainService.Hash01(1, i, 0, 3), sf.Strains, 1f)?.Code == "hardy") hardyHits++;
            Check(hardyHits == 0 && cfg3.StrainTypes.Count == 4 && cfg3.StrainTypes["resistant"]["Color"] == null, "a disabled strain is never found; all four strains listed");

            // Severity bands
            var d = new DiseaseSettings { SymptomsShowAt = 0.4f, HeavyAt = 0.6f, DyingAt = 0.9f };
            SeverityBands.Set(d);
            Check(SeverityBands.Stage(0.3f) == 0 && SeverityBands.Stage(0.45f) == 1 && SeverityBands.Stage(0.7f) == 2 && SeverityBands.Word(0.95f) == "dying",
                "severity thresholds follow the config");
            SeverityBands.Set(new DiseaseSettings { SymptomsShowAt = 0.7f, HeavyAt = 0.2f, DyingAt = 0.1f });
            Check(SeverityBands.HeavyAt >= SeverityBands.ShowAt && SeverityBands.DyingAt >= SeverityBands.HeavyAt, "out-of-order thresholds are kept in order");
            SeverityBands.Set(new DiseaseSettings());

            // Multiplayer: server settings, client's own visuals
            var server = new BlightConfig(); server.Disease.HeavyAt = 0.7f; server.Visuals.Particles = true;
            var client = new BlightConfig(); client.Visuals.Particles = false; client.Visuals.ParticleRange = 20;
            var merged = ConfigLoader.FromServer(ConfigLoader.Serialize(server), client);
            Check(merged.Disease.HeavyAt == 0.7f && !merged.Visuals.Particles && merged.Visuals.ParticleRange == 20, "client takes the server's rules but keeps its own visuals");

            // Every config field is documented
            string doc = File.ReadAllText(Path.Combine(root, "docs/CONFIG.md"));
            var missing = new[] { typeof(DiseaseSettings), typeof(SoilSettings), typeof(LimeSettings), typeof(StrainSettings), typeof(VisualSettings), typeof(CropSettings) }
                .Concat(new[] { typeof(IrrigationSettings), typeof(GrowingSettings) })
                .SelectMany(t => t.GetFields().Select(f => t.Name.Replace("Settings", "") + "." + f.Name))
                .Concat(typeof(PathogenDef).GetFields().Select(f => "Pathogens." + f.Name).Where(n => !n.EndsWith(".Code") && !n.EndsWith(".Look") && !n.EndsWith(".Color") && !n.EndsWith(".Particles")))
                .Concat(typeof(TriggerDef).GetFields().Select(f => "Trigger." + f.Name))
                .Concat(typeof(PhEffectDef).GetFields().Select(f => "Ph." + f.Name))
                .Concat(typeof(StrainDef).GetFields().Select(f => "StrainTypes." + f.Name).Where(n => !n.EndsWith(".Code") && !n.EndsWith(".Color")))
                .Where(n => !doc.Contains("`" + n.Substring(n.IndexOf('.') + 1) + "`"))
                .ToList();
            Check(missing.Count == 0, "every config setting is in docs/CONFIG.md " + string.Join(", ", missing));
        }

        Console.WriteLine("7. Science rules");
        {
            var defs = JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json"))).Pathogens;
            PathogenDef P(string c) => defs.First(p => p.Code == c);

            // Leaf diseases read damp weather, root diseases read the soil
            var leaf = new[] { "lateblight", "grainrust", "riceblast", "powderymildew" };
            Check(leaf.All(c => P(c).Trigger.UsesAir) && defs.Where(p => !leaf.Contains(p.Code)).All(p => !p.Trigger.UsesAir),
                "late blight, rust, blast and mildew answer to damp weather; the rest to soil moisture");
            var blight = P("lateblight");
            var wetSoilDryAir = new DiseaseEngine.Conditions { Temp = 18, Soil = 1f, Air = 0.3f, Stage = 2 };
            var drySoilWetAir = new DiseaseEngine.Conditions { Temp = 18, Soil = 0.1f, Air = 0.9f, Stage = 2 };
            Check(DiseaseEngine.WeatherFactor(blight, wetSoilDryAir) == 0 && DiseaseEngine.WeatherFactor(blight, drySoilWetAir) == 1,
                "watering doesn't bring late blight; rainy weather does");
            Check(DiseaseEngine.WeatherFactor(P("phytophthora"), new DiseaseEngine.Conditions { Temp = 25, Soil = 0.75f, Air = 0f }) == 1,
                "Phytophthora is fully active in soil at 75% (a wet spell on a moist field) in hot weather");
            // White rot counter-measures: flooding drowns it, onions bait it out of empty soil
            var wrot = P("whiterot"); var fus = P("fusariumwilt"); var club2 = P("clubroot");
            var dry = new FieldState(); var flooded = new FieldState { Waterlogged = true };
            double hlDry = DiseaseEngine.SoilHalfLifeDays(wrot, dry, 9, 1), hlFlood = DiseaseEngine.SoilHalfLifeDays(wrot, flooded, 9, 1);
            Check(Math.Abs(hlDry - 108) < 1e-6 && Math.Abs(hlFlood - 9) < 1e-6 && DiseaseEngine.SoilHalfLifeDays(fus, flooded, 9, 1) == 18
                  && DiseaseEngine.SoilHalfLifeDays(club2, flooded, 9, 1) == DiseaseEngine.SoilHalfLifeDays(club2, dry, 9, 1),
                $"flooding drowns white rot (half-life {hlDry / 9:0} months -> {hlFlood / 9:0}) and Fusarium wilt, not clubroot");
            Check(wrot.Bait.Enabled && wrot.Bait.Items.Any(pat => BlightBlossom.Disease.Wildcard.Match(pat, "game:vegetable-onion"))
                  && wrot.Bait.Items.Any(pat => BlightBlossom.Disease.Wildcard.Match(pat, "somemod:vegetable-garlic"))
                  && !wrot.Bait.Items.Any(pat => BlightBlossom.Disease.Wildcard.Match(pat, "game:seeds-onion"))
                  && defs.Where(p => p.Code != "whiterot").All(p => !p.Bait.Enabled),
                "onions, garlic (any mod) bait white rot, onion seed doesn't; no other disease has a bait");
            float good = DiseaseEngine.WeatherFactor(wrot, 16, 0.6f, 0), cold = DiseaseEngine.WeatherFactor(wrot, -5, 0.6f, 0), dryS = DiseaseEngine.WeatherFactor(wrot, 16, 0.1f, 0);
            Check(DiseaseEngine.BaitKill(wrot, good) == 0.6f && DiseaseEngine.BaitKill(wrot, cold) == 0 && DiseaseEngine.BaitKill(wrot, dryS) == 0,
                "an onion bait kills 60% of white rot in warm, moist soil, nothing when it's too cold or dry for it to stir");

            Check(Math.Abs(DiseaseEngine.AirDampness(0.5f, 0f) - 0.5f) < 1e-5 && DiseaseEngine.AirDampness(0.2f, 0f) < 0.4f && DiseaseEngine.AirDampness(0.2f, 0.4f) >= 0.9f,
                "air dampness: region sets the base, recent rain raises it");

            // Lime: helps against clubroot, hurts against take-all and heart rot
            var limed = new FieldState { Ph = 7.5f };
            Check(DiseaseEngine.SoilMultiplier(P("clubroot"), limed, 0, 75) < 0.5f, "lime holds back clubroot");
            Check(DiseaseEngine.SoilMultiplier(P("takeall"), limed, 0, 75) == 1.5f && DiseaseEngine.SoilMultiplier(P("heartrot"), limed, 0, 75) == 2f,
                "lime makes take-all and heart rot worse");
            Check(DiseaseEngine.SoilMultiplier(P("takeall"), new FieldState { Ph = 6.3f }, 0, 75) == 1f, "unlimed soil: no change");
            Check(P("clubroot").Ph.DecayMul == 1f, "lime no longer speeds up clubroot's decay");
            Check(DiseaseEngine.SoilMultiplier(P("riceblast"), new FieldState { Waterlogged = true }, 0, 75) == 0.5f, "flooded paddies halve rice blast");

            // Hosts
            var oatKey = P("takeall").Hosts.Keys.FirstOrDefault(k => !k.StartsWith("family:") && Wildcard.Match(k, "oats"));
            Check(oatKey != null && P("takeall").Hosts[oatKey] == 0 && !P("takeall").Hosts.Keys.Any(k => !k.StartsWith("family:") && Wildcard.Match(k, "spelt")),
                "oats are immune to take-all; spelt keeps the grass family's full susceptibility");
            Check(P("grainrust").HostSpecific && !P("lateblight").HostSpecific, "rust only spreads between plants of the same crop");

            // Particles
            Check(new[] { "clubroot", "takeall", "whiterot", "fusariumwilt", "dampingoff", "phytophthora", "heartrot" }.All(c => P(c).Particles == "none")
                  && P("cassavamosaic").Particles == "insects" && leaf.All(c => P(c).Particles == "spores"),
                "root diseases give off nothing, the mosaic virus has whiteflies, leaf diseases have spores");

            // Strains
            var sf = JsonConvert.DeserializeObject<StrainsFile>(File.ReadAllText(Path.Combine(cfgDir, "strains.json")));
            BlightBlossom.Strains.StrainCatalog.Set(sf);
            Check(BlightBlossom.Strains.StrainCatalog.Fatigues("resistant") && BlightBlossom.Strains.StrainCatalog.Fatigues("heirloom")
                  && !BlightBlossom.Strains.StrainCatalog.Fatigues("hardy"), "single-gene strains wear out; Hardy (broad resistance) doesn't");
            Check(BlightBlossom.Strains.StrainCatalog.IsOutcrossing("rye") && BlightBlossom.Strains.StrainCatalog.IsOutcrossing("cabbage")
                  && BlightBlossom.Strains.StrainCatalog.IsOutcrossing("pumpkin") && !BlightBlossom.Strains.StrainCatalog.IsOutcrossing("spelt")
                  && !BlightBlossom.Strains.StrainCatalog.IsOutcrossing("soybean") && !BlightBlossom.Strains.StrainCatalog.IsOutcrossing("cassava"),
                "rye, cabbage and pumpkin cross-pollinate; spelt, soybean and cassava breed true");
            Check(BlightBlossom.Strains.StrainCatalog.CrossPollinationLoss(8, 0) == 0 && BlightBlossom.Strains.StrainCatalog.CrossPollinationLoss(0, 8) > 0.85f
                  && BlightBlossom.Strains.StrainCatalog.CrossPollinationLoss(4, 4) < BlightBlossom.Strains.StrainCatalog.CrossPollinationLoss(0, 4),
                "isolated strain plants breed true; the more plain neighbours, the more seed comes out plain");

            // Config from 0.1.x
            var old = "{ \"ConfigVersion\": 2, \"Strains\": { \"LoseAtSeverity\": 0.5, \"PatchSize\": 12 }, \"Pathogens\": { \"clubroot\": { \"Ph\": { \"SuppressAbove\": 7.2, \"InfectionMul\": 0.2, \"FastDecayAbove\": 7.0, \"DecayMul\": 2.0 } }, \"whiterot\": { \"Ph\": { \"FastDecayAbove\": 7.0, \"DecayMul\": 2.0 } } } }";
            var mig = ConfigLoader.Parse(old);
            Check(mig.ConfigVersion == new BlightConfig().ConfigVersion && mig.Strains.PatchSize == 12 && (float)mig.Pathogens["clubroot"]["Ph"]["DecayMul"] == 1f
                  && (float)mig.Pathogens["whiterot"]["Ph"]["DecayMul"] == 2f, "0.1 config: clubroot's old lime decay reset, player's own tuning elsewhere kept");

            // Config from 0.2.0: old water defaults move to the new ones, a player's own tuning stays
            var w020 = ConfigLoader.Parse("{ \"ConfigVersion\": 3, \"Irrigation\": { \"Strength\": 3.0, \"Reach\": 0.85, \"MaxDistance\": 4, \"MaxSunken\": 0.8, \"MaxDeep\": 0.45, \"RecheckHours\": 1.0 } }");
            var wOwn = ConfigLoader.Parse("{ \"ConfigVersion\": 3, \"Irrigation\": { \"Strength\": 3.0, \"Reach\": 1.2, \"MaxDistance\": 4, \"MaxSunken\": 0.7, \"MaxDeep\": 0.45, \"RecheckHours\": 2.0 } }");
            var wDef = new IrrigationSettings();
            Check(w020.Irrigation.Reach == wDef.Reach && w020.Irrigation.Strength == wDef.Strength && w020.Irrigation.MaxDistance == wDef.MaxDistance
                  && w020.Irrigation.MaxSunken == wDef.MaxSunken && w020.Irrigation.MaxDeep == wDef.MaxDeep
                  && wOwn.Irrigation.Reach == 1.2f && wOwn.Irrigation.Strength == 3f && wOwn.Irrigation.MaxSunken == 0.7f && wOwn.Irrigation.MaxDeep == wDef.MaxDeep,
                "0.2.0 config: old water defaults move to the new even-field ones, a player's own water tuning is kept");
            Check(wDef.RecheckHours == 3f && w020.Irrigation.RecheckHours == 3f && wOwn.Irrigation.RecheckHours == 2f,
                "0.2.0 config: water rescans move from every hour to every 3 hours, a player's own interval is kept");

            // 0.2.0 white rot (written out in full in the config) moves to the new, gentler spread
            var wr020 = ConfigLoader.Parse("{ \"ConfigVersion\": 3, \"Pathogens\": { \"whiterot\": { \"BaseChance\": 0.004, \"NeighbourRadius\": 2, \"NeighbourWeight\": 0.2, \"SpillToNeighbours\": 0.35, \"SoilHalfLifeMonths\": 60 } } }");
            var wrOwn = ConfigLoader.Parse("{ \"ConfigVersion\": 3, \"Pathogens\": { \"whiterot\": { \"BaseChance\": 0.01, \"NeighbourRadius\": 3, \"NeighbourWeight\": 0.2, \"SpillToNeighbours\": 0.5 } } }");
            var wrDefs = JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json"))).Pathogens;
            var wrNew = wrDefs.First(p => p.Code == "whiterot");
            var e020 = wr020.Pathogens["whiterot"]; var eOwn = wrOwn.Pathogens["whiterot"];
            Check(wrNew.BaseChance == 0.002f && wrNew.NeighbourRadius == 1 && wrNew.NeighbourWeight == 0.1f && wrNew.SpillToNeighbours == 0.15f
                  && (float)e020["BaseChance"] == 0.002f && (int)e020["NeighbourRadius"] == 1 && (float)e020["NeighbourWeight"] == 0.1f && (float)e020["SpillToNeighbours"] == 0.15f
                  && (float)eOwn["BaseChance"] == 0.01f && (int)eOwn["NeighbourRadius"] == 3 && (float)eOwn["SpillToNeighbours"] == 0.5f,
                "0.2.0 config: white rot moves to the rarer, shorter-reaching defaults; a player's own white rot tuning is kept");
            var g022 = ConfigLoader.Parse("{ \"ConfigVersion\": 4, \"Growing\": { \"IdealMoistureBonus\": 0.25, \"RotationBonus\": 0.2, \"AfterLegumeBonus\": 0.1 } }").Growing;
            var gOwn = ConfigLoader.Parse("{ \"ConfigVersion\": 4, \"Growing\": { \"IdealMoistureBonus\": 0.3, \"RotationBonus\": 0.25, \"AfterLegumeBonus\": 0.05 } }").Growing;
            Check(g022.IdealMoistureBonus == 0 && g022.RotationBonus == 0.1f && g022.AfterLegumeBonus == 0
                  && gOwn.IdealMoistureBonus == 0.3f && gOwn.RotationBonus == 0.25f && gOwn.AfterLegumeBonus == 0.05f,
                "0.2.2 config: the rebalance moves bonuses still on the old defaults; a player's own are kept");
            var d022 = ConfigLoader.Parse("{ \"ConfigVersion\": 4, \"Pathogens\": { \"clubroot\": { \"BaseChance\": 0.006, \"SoilHalfLifeMonths\": 18, \"SoilDeposit\": 0.6 }, \"whiterot\": { \"SoilHalfLifeMonths\": 60, \"SoilDeposit\": 0.8 }, \"fusariumwilt\": { \"BaseChance\": 0.01, \"SoilHalfLifeMonths\": 30, \"SoilDeposit\": 0.7 } } }").Pathogens;
            var softDefs = JsonConvert.DeserializeObject<PathogensFile>(File.ReadAllText(Path.Combine(cfgDir, "pathogens.json"))).Pathogens;
            var club = softDefs.First(p => p.Code == "clubroot"); var rot = softDefs.First(p => p.Code == "whiterot"); var wilt = softDefs.First(p => p.Code == "fusariumwilt");
            Check(club.SoilHalfLifeMonths == 12 && club.SoilDeposit == 0.3f && club.BaseChance == 0.004f && rot.SoilHalfLifeMonths == 12 && rot.SoilDeposit == 0.3f
                  && wilt.SoilHalfLifeMonths == 12 && wilt.SoilDeposit == 0.3f && wilt.BaseChance == 0.004f
                  && rot.FloodHalfLifeMonths < rot.SoilHalfLifeMonths && wilt.FloodHalfLifeMonths < wilt.SoilHalfLifeMonths,
                "clubroot, white rot and Fusarium wilt fade in about a year; flooding still clears white rot and wilt faster");
            Check((float)d022["clubroot"]["SoilHalfLifeMonths"] == 12f && (float)d022["clubroot"]["SoilDeposit"] == 0.3f && (float)d022["clubroot"]["BaseChance"] == 0.004f
                  && (float)d022["whiterot"]["SoilHalfLifeMonths"] == 12f && (float)d022["whiterot"]["SoilDeposit"] == 0.3f
                  && (float)d022["fusariumwilt"]["SoilHalfLifeMonths"] == 12f && (float)d022["fusariumwilt"]["BaseChance"] == 0.01f,
                "0.2.2 config: the three soil diseases move to the softer defaults; a player's own value is kept");

            // Discovery storage
            var set = BlightBlossom.Discovery.DiscoveryServer.Parse("clubroot, takeall,,lateblight");
            Check(set.Count == 3 && set.Contains("takeall") && BlightBlossom.Discovery.DiscoveryServer.Parse(null).Count == 0, "discovered diseases are read back from player data");
        }

        Console.WriteLine("8. Water model");
        {
            var w = new IrrigationSettings();
            float F(IEnumerable<(int, int, int)> water) => BlightBlossom.Irrigation.WaterModel.Floor(water, w);
            IEnumerable<(int, int, int)> Channel(int dist, int dy) => Enumerable.Range(-20, 41).Select(z => (-dist, dy, z));
            // A field 10 wide between two long channels: even across, and the depth sets how wet.
            float[] Bed(int dy) => Enumerable.Range(1, 10).Select(x => F(Channel(x, dy).Concat(Channel(x - 11, dy)))).ToArray();
            float[] lvl = Bed(0), sun = Bed(-1), deep = Bed(-2);
            Check(sun.Min() > 0.62f && sun.Max() < 0.68f && sun.Max() - sun.Min() < 0.04f,
                $"a field between sunken channels 10 apart is evenly moist, about 65% ({sun.Min():0.00}-{sun.Max():0.00})");
            Check(deep.Min() > 0.42f && deep.Max() < 0.48f && deep.Max() - deep.Min() < 0.03f,
                $"channels two blocks down give an even, drained field, about 45% ({deep.Min():0.00}-{deep.Max():0.00})");
            Check(lvl.Min() > 0.85f && lvl.Max() <= 0.95f, $"level channels keep the whole field saturated: a paddy ({lvl.Min():0.00}-{lvl.Max():0.00})");
            float s1 = F(Channel(1, -1)), s4 = F(Channel(4, -1)), s8 = F(Channel(8, -1));
            Check(s1 > 0.6f && s4 > 0.55f && s8 > 0.38f && s8 < s4 && s4 < s1, $"one sunken channel fades slowly ({s1:0.00}/{s4:0.00}/{s8:0.00} at 1/4/8 blocks)");
            Check(F(Channel(1, 0)) > 0.8f && F(Channel(1, 0)) <= 0.95f, "a level channel saturates the row beside it (the water table is in the root zone)");
            Check(F(new[] { (1, 0, 0) }) < 0.35f && F(new[] { (1, 0, 1) }) < F(new[] { (1, 0, 0) }) && F(new[] { (2, 0, 0) }) < F(new[] { (1, 0, 0) }),
                "a single water block only wets a little, less further away");
            var underField = Enumerable.Range(-8, 17).SelectMany(x => Enumerable.Range(-8, 17).Select(z => (x, -1, z))).ToList();
            var deepField = underField.Select(t => (t.Item1, -2, t.Item3)).ToList();
            Check(F(underField) <= 0.68f && F(deepField) <= 0.47f, "a water table 1 or 2 blocks down caps moisture at 68% / 47%, however much water");
            Check(F(new (int, int, int)[0]) == 0 && F(new[] { (9, 0, 0) }) == 0, "no water, or water too far: nothing");
            Check(Math.Abs(BlightBlossom.Irrigation.WaterModel.FloorToVanillaDistance(0.75f) - 1f) < 1e-5
                  && BlightBlossom.Irrigation.WaterModel.FloorToVanillaDistance(1f) == 0, "floor converts to vanilla's 1 - distance/4");
            double Due(double roll) => BlightBlossom.Irrigation.WaterModel.NextDue(100, w, roll) - 100;
            var rng = new Random(7);
            var gaps = Enumerable.Range(0, 2000).Select(_ => Due(rng.NextDouble())).ToList();
            Check(Due(0) == 1.5 && Due(1) == 4.5 && gaps.Min() >= 1.5 && gaps.Max() <= 4.5 && Math.Abs(gaps.Average() - 3) < 0.1
                  && gaps.Select(g => Math.Round(g, 1)).Distinct().Count() > 20,
                $"water rescans come every 3 in-game hours on average, each block 1.5-4.5 h apart so a farm's blocks don't rescan together (mean {gaps.Average():0.00} h)");

            // Watertight walls: water whose straight path to the farmland crosses masonry doesn't count.
            bool Blk(int dx, int dz, params (int, int)[] wall) => BlightBlossom.Irrigation.WaterModel.Blocked(dx, dz, (x, z) => wall.Contains((x, z)));
            List<(int, int)> Path(int dx, int dz) { var seen = new List<(int, int)>(); BlightBlossom.Irrigation.WaterModel.Blocked(dx, dz, (x, z) => { seen.Add((x, z)); return false; }); return seen; }
            Check(w.WallsBlockWater, "walls block ground water by default");
            Check(Blk(3, 0, (1, 0)) && Blk(3, 0, (2, 0)) && Blk(0, -4, (0, -2)) && !Blk(3, 0, (3, 0), (0, 0)) && !Blk(1, 0) && !Blk(1, 1),
                "one block of wall between water and farmland stops it; the water's and the farmland's own cells don't count");
            var gapWall = Enumerable.Range(-8, 17).Where(z => z != 0).Select(z => (2, z)).ToArray();
            Check(!Blk(4, 0, gapWall) && Blk(4, 1, gapWall) && Blk(4, -3, gapWall), "a gap in the wall lets water through along its line, not elsewhere");
            Check(Path(4, 1).SequenceEqual(new[] { (1, 0), (2, 0), (2, 1), (3, 1) }) && Path(-4, -1).SequenceEqual(new[] { (-1, 0), (-2, 0), (-2, -1), (-3, -1) })
                  && Path(1, 3).SequenceEqual(new[] { (0, 1), (1, 1), (1, 2) }) && Path(-8, 0).SequenceEqual(Enumerable.Range(1, 7).Select(i => (-i, 0))),
                "a slanting line steps edge to edge through the cells it crosses");
            Check(Enumerable.Range(-8, 17).SelectMany(x => Enumerable.Range(-8, 17).Select(z => (x, z))).All(t => Path(t.Item1, t.Item2).Count <= Math.Max(0, Math.Abs(t.Item1) + Math.Abs(t.Item2) - 1)),
                "at most |dx| + |dz| - 1 cells are looked at per water block");
            Check(!Blk(2, 2, (1, 0)) && !Blk(2, 2, (0, 1)) && Blk(2, 2, (1, 0), (0, 1))
                  && Blk(3, 3, Enumerable.Range(-8, 17).Select(k => (k, 3 - k)).ToArray()) && Blk(-5, 5, Enumerable.Range(-8, 17).Select(k => (k, k + 3)).ToArray()),
                "an exact diagonal goes round a lone corner block, but not through a wall of blocks touching at the corners");
            bool Tight(Vintagestory.API.Common.EnumBlockMaterial m, string code) => BlightBlossom.Irrigation.WaterModel.IsWatertight(m, code);
            Check(Tight(Vintagestory.API.Common.EnumBlockMaterial.Stone, "cobblestone-granite") && Tight(Vintagestory.API.Common.EnumBlockMaterial.Stone, "stonebricks-granite") && Tight(Vintagestory.API.Common.EnumBlockMaterial.Stone, "polishedrockold-cobbled-granite")
                  && Tight(Vintagestory.API.Common.EnumBlockMaterial.Brick, "claybricks-fire") && Tight(Vintagestory.API.Common.EnumBlockMaterial.Ceramic, "clayshingle") && Tight(Vintagestory.API.Common.EnumBlockMaterial.Metal, "metalblock-new-riveted-iron") && Tight(Vintagestory.API.Common.EnumBlockMaterial.Glass, "glass-plain"),
                "built masonry is watertight: cobble, stone bricks, polished rock, clay brick, fired clay, metal, glass");
            Check(!Tight(Vintagestory.API.Common.EnumBlockMaterial.Stone, "rock-granite") && !Tight(Vintagestory.API.Common.EnumBlockMaterial.Stone, "crackedrock-granite") && !Tight(Vintagestory.API.Common.EnumBlockMaterial.Ore, "ore-poor-nativecopper-granite")
                  && !Tight(Vintagestory.API.Common.EnumBlockMaterial.Stone, "rocktyped-rubble-free") && !Tight(Vintagestory.API.Common.EnumBlockMaterial.Stone, "regolith-granite") && !Tight(Vintagestory.API.Common.EnumBlockMaterial.Stone, "mantle"),
                "natural rock and ore let ground water through: a field on a rock base still gets its ditch water");
            Check(new[] { Vintagestory.API.Common.EnumBlockMaterial.Soil, Vintagestory.API.Common.EnumBlockMaterial.Gravel, Vintagestory.API.Common.EnumBlockMaterial.Sand, Vintagestory.API.Common.EnumBlockMaterial.Wood, Vintagestory.API.Common.EnumBlockMaterial.Plant, Vintagestory.API.Common.EnumBlockMaterial.Air, Vintagestory.API.Common.EnumBlockMaterial.Leaves }.All(m => !Tight(m, "x")),
                "soil, gravel, sand, wood and plants aren't watertight");
            // A pond raised one block behind a stone retaining wall at x = -1, the field from x = 0.
            var pond = Enumerable.Range(2, 7).SelectMany(x => Enumerable.Range(-8, 17).Select(z => (-x, 1, z))).ToList();
            var held = pond.Where(t => !BlightBlossom.Irrigation.WaterModel.Blocked(t.Item1, t.Item3, (x, z) => x == -1)).ToList();
            var bank = pond.Where(t => !BlightBlossom.Irrigation.WaterModel.Blocked(t.Item1, t.Item3, (x, z) => false)).ToList();
            Check(F(bank) > 0.8f && held.Count == 0 && F(held) == 0, $"a raised pond behind an earth bank waterlogs the field beside it ({F(bank):0.00}); behind a stone wall, nothing");
        }

        Console.WriteLine("8b. Subsoil drainage");
        {
            var w = new IrrigationSettings();
            var L = (Func<Vintagestory.API.Common.EnumBlockMaterial, string, BlightBlossom.Irrigation.SubsoilLayer>)BlightBlossom.Irrigation.Subsoil.Layer;
            var C = (Func<BlightBlossom.Irrigation.SubsoilLayer, BlightBlossom.Irrigation.SubsoilLayer, BlightBlossom.Irrigation.Drainage>)BlightBlossom.Irrigation.Subsoil.Classify;
            const BlightBlossom.Irrigation.SubsoilLayer perm = BlightBlossom.Irrigation.SubsoilLayer.Permeable, coarse = BlightBlossom.Irrigation.SubsoilLayer.Coarse, tight = BlightBlossom.Irrigation.SubsoilLayer.Watertight;
            Check(L(Vintagestory.API.Common.EnumBlockMaterial.Gravel, "gravel-granite") == coarse && L(Vintagestory.API.Common.EnumBlockMaterial.Sand, "sand-granite") == coarse
                  && L(Vintagestory.API.Common.EnumBlockMaterial.Stone, "rock-granite") == tight && L(Vintagestory.API.Common.EnumBlockMaterial.Brick, "claybricks") == tight
                  && L(Vintagestory.API.Common.EnumBlockMaterial.Soil, "rawclay-blue-none") == tight && L(Vintagestory.API.Common.EnumBlockMaterial.Soil, "soil-medium-none") == perm
                  && L(Vintagestory.API.Common.EnumBlockMaterial.Air, "air") == perm,
                "gravel and sand are coarse; rock, bricks and raw clay are watertight; soil and air let water through");
            Check(C(coarse, perm) == BlightBlossom.Irrigation.Drainage.Free && C(coarse, coarse) == BlightBlossom.Irrigation.Drainage.Free,
                "gravel or sand over soil (or more gravel) drains freely");
            Check(C(coarse, tight) == BlightBlossom.Irrigation.Drainage.Normal, "gravel on rock has no outlet: normal");
            Check(C(tight, perm) == BlightBlossom.Irrigation.Drainage.Poor && C(tight, tight) == BlightBlossom.Irrigation.Drainage.Poor, "farmland straight on rock or clay drains poorly");
            Check(C(perm, tight) == BlightBlossom.Irrigation.Drainage.Normal && C(perm, perm) == BlightBlossom.Irrigation.Drainage.Normal, "soil below: normal, today's behaviour");

            float free = BlightBlossom.Irrigation.Subsoil.Rate(BlightBlossom.Irrigation.Drainage.Free, w), poor = BlightBlossom.Irrigation.Subsoil.Rate(BlightBlossom.Irrigation.Drainage.Poor, w);
            Check(BlightBlossom.Irrigation.Subsoil.Rate(BlightBlossom.Irrigation.Drainage.Normal, w) == 1 && free == 2.5f && poor == 0.5f, "rates: normal 1, free 2.5, poor 0.5 of vanilla drying");

            // Hour by hour, as vanilla does it: dry 1/96 an hour, floor at the ground water, then drainage.
            float Run(float start, float floor, float rate, int hours)
            {
                float m = start;
                for (int h = 0; h < hours; h++)
                {
                    float before = m;
                    float after = Math.Max(floor, m - 1 / 96f);
                    m = BlightBlossom.Irrigation.Subsoil.Drain(before, after, 1, 96, Math.Max(w.FieldCapacity, floor), rate);
                }
                return m;
            }
            int HoursTo(float start, float floor, float rate, float below) { for (int h = 0; h < 2000; h++) if (Run(start, floor, rate, h) <= below) return h; return -1; }
            int tFree = HoursTo(1f, 0f, free, 0.71f), tNorm = HoursTo(1f, 0f, 1f, 0.71f), tPoor = HoursTo(1f, 0f, poor, 0.71f);
            Check(tFree <= 13 && tNorm >= 27 && tPoor >= 50, $"soaked soil back to field capacity: free {tFree} h, normal {tNorm} h, poor {tPoor} h");
            Check(HoursTo(1f, 0f, free, 0.8f) <= 9 && HoursTo(1f, 0f, poor, 0.8f) >= 36, "free-draining soil is below saturation within 9 h of a soaking; poorly drained takes over a day and a half");
            float below = Run(0.6f, 0f, free, 10), belowN = Run(0.6f, 0f, 1f, 10);
            Check(Math.Abs(below - belowN) < 1e-5 && Math.Abs(Run(0.6f, 0f, poor, 10) - belowN) < 1e-5, "below field capacity every subsoil dries like vanilla");
            Check(Math.Abs(Run(1f, 0f, free, 48) - 0.7f) < 1e-4 || Run(1f, 0f, free, 48) < 0.7f, "free drainage stops at field capacity, then vanilla drying carries on");
            Check(Math.Abs(BlightBlossom.Irrigation.Subsoil.Drain(0.95f, 0.94f, 1, 96, 0.7f, free) - 0.7f) > 0.2f && BlightBlossom.Irrigation.Subsoil.Drain(0.72f, 0.71f, 5, 96, 0.7f, free) == 0.7f,
                "faster drainage never takes the soil below field capacity");
            Check(Run(0.95f, 0.9f, free, 72) >= 0.9f - 1e-5 && Run(0.95f, 0.9f, free, 72) > w.FieldCapacity, "never below the ground-water floor: gravel beside a level channel still waterlogs");
            Check(BlightBlossom.Irrigation.Subsoil.Drain(0.5f, 0.9f, 1, 96, 0.7f, poor) == 0.9f, "rain landing on dry soil isn't topped up by slow drainage");
            Check(BlightBlossom.Irrigation.Subsoil.Drain(0.9f, 0.85f, 0, 96, 0.7f, free) == 0.85f, "no time passed: no drainage");
            Check(w.SubsoilDrainage && ConfigLoader.Parse("{ \"Irrigation\": { \"SubsoilDrainage\": false } }").Irrigation.FieldCapacity == 0.7f
                  && !ConfigLoader.Parse("{ \"Irrigation\": { \"SubsoilDrainage\": false } }").Irrigation.SubsoilDrainage, "on by default; an old config without the keys gets the defaults");
        }

        Console.WriteLine("9. Growing well");
        {
            var g = new GrowingSettings();
            const float wl = 0.8f;

            // Legumes leave nitrogen behind
            var famFile = JsonConvert.DeserializeObject<FamiliesFile>(File.ReadAllText(Path.Combine(cfgDir, "families.json")));
            var legumeN = CropRegistry.NutrientArray(famFile.Families.First(f => f.Code == "legumes").NutrientReturn);
            Check(legumeN != null && legumeN[0] == 15 && legumeN[1] == 0 && legumeN[2] == 0
                  && famFile.Families.Where(f => f.Code != "legumes").All(f => CropRegistry.NutrientArray(f.NutrientReturn) == null),
                "legumes return 15 nitrogen on harvest; no other family returns anything");
            Check(CropRegistry.NutrientArray(new Dictionary<string, float> { { "k", 4 }, { "P", 2 }, { "X", 9 }, { "NP", 5 } }).SequenceEqual(new[] { 0f, 2f, 4f })
                  && CropRegistry.NutrientArray(new Dictionary<string, float> { { "N", 0 } }) == null && CropRegistry.NutrientArray(null) == null,
                "nutrientReturn reads N, P and K in any case and ignores anything else");
            var pool = new[] { 0f, 10f, 145f };
            DiseaseEngine.AddToPool(pool, new[] { 15f, 0f, 15f }, 1f);
            var pool2 = new[] { 5f, 0f, 0f };
            DiseaseEngine.AddToPool(pool2, new[] { 15f, 0f, 0f }, 0.5f);
            Check(pool.SequenceEqual(new[] { 15f, 10f, 150f }) && pool2[0] == 12.5f, "it goes into the slow-release pool, capped at 150 like fertiliser, scaled by the multiplier");
            Check(g.NutrientReturnMultiplier == 1f, "nutrient return is on by default");
            Check(HarmonyLib.AccessTools.Field(typeof(Vintagestory.GameContent.BlockEntitySoilNutrition), "slowReleaseNutrients")?.FieldType == typeof(float[])
                  && HarmonyLib.AccessTools.Method(typeof(Vintagestory.GameContent.BlockEntityFarmland), "HasRipeCrop") != null,
                "vanilla's slow-release fertiliser pool and HasRipeCrop are where the mod expects them");
            Check(DiseaseEngine.GrowthFactor(0.6f, 0.5f, 0.8f, false, g, wl) == 1f && DiseaseEngine.GrowthFactor(0.95f, 0.5f, 0.8f, false, g, wl) == 1f,
                "full speed inside the band, and after rain (not waterlogged)");
            Check(Math.Abs(DiseaseEngine.GrowthFactor(0.3f, 0.5f, 0.8f, false, g, wl) - 0.6f) < 1e-4, "20 points too dry: 40% slower");
            Check(DiseaseEngine.GrowthFactor(0.95f, 0.5f, 0.8f, true, g, wl) == g.WaterloggedGrowth && DiseaseEngine.GrowthFactor(0.95f, 0.7f, 1f, true, g, wl) == 1f,
                "waterlogged slows most crops but not rice");
            Check(DiseaseEngine.GrowthFactor(0.05f, 0.5f, 0.8f, false, g, wl) == 0f && DiseaseEngine.GrowthFactor(0.12f, 0.5f, 0.8f, false, g, wl) == g.MinGrowth,
                "nothing grows below 10%; never slower than MinGrowth above it");
            Check(DiseaseEngine.InIdealBand(0.6f, 0.5f, 0.8f, false, wl) && !DiseaseEngine.InIdealBand(0.4f, 0.5f, 0.8f, false, wl)
                  && !DiseaseEngine.InIdealBand(0.95f, 0.5f, 0.8f, true, wl) && DiseaseEngine.InIdealBand(0.95f, 0.7f, 1f, true, wl),
                "in band: wet enough, and not waterlogged unless it's rice");
            Check(DiseaseEngine.AboveBand(1f, 0.75f) && !DiseaseEngine.AboveBand(0.75f, 0.75f) && !DiseaseEngine.AboveBand(0.754f, 0.75f)
                  && !DiseaseEngine.AboveBand(0.6f, 0.75f) && !DiseaseEngine.AboveBand(1f, float.NaN),
                "info panel: 100% on a 40-75% crop reads wetter than ideal, 75% doesn't");

            // Crop history and rotation
            var f = new FieldState();
            f.Planted("spelt", "grasses", 0.4f, 0.75f);
            Check(!f.Rotated, "first crop on new farmland: no rotation bonus");
            f.RecordCropHistory(); f.ClearCrop();
            f.Planted("turnip", "brassicas", 0.5f, 0.8f);
            Check(f.Rotated && !f.AfterLegume && f.Repeats == 0, "turnip after spelt: rotated");
            f.Stages = 8; f.IdealStages = 8;
            Check(Math.Abs(DiseaseEngine.HarvestBonus(f, g) - (g.IdealMoistureBonus + g.RotationBonus)) < 1e-5, "full moisture bonus plus rotation bonus");
            f.RecordCropHistory(); f.ClearCrop();
            f.Planted("turnip", "brassicas", 0.5f, 0.8f);
            Check(f.Rotated && f.Repeats == 1 && f.Fatigue == 1 && Math.Abs(DiseaseEngine.HarvestBonus(f, g) - (g.RotationBonus / 2 - g.FatigueStep)) < 1e-5,
                "turnip again: the rotation bonus halves and the soil tires");
            f.RecordCropHistory(); f.ClearCrop();
            f.Planted("soybean", "legumes", 0.4f, 0.7f); f.RecordCropHistory(); f.ClearCrop();
            f.Planted("spelt", "grasses", 0.4f, 0.75f);
            Check(f.Rotated && f.AfterLegume && Math.Abs(DiseaseEngine.HarvestBonus(f, g) - g.RotationBonus - g.AfterLegumeBonus) < 1e-5, "spelt after soybean: rotation and legume bonus");
            f.Stages = 4; f.IdealStages = 2;
            Check(Math.Abs(DiseaseEngine.HarvestBonus(f, g) - (g.RotationBonus + g.AfterLegumeBonus - g.OutOfBandYieldLoss / 2)) < 1e-5,
                "half the stages out of the moisture band: half the out-of-band loss");
            f.ClimateSum = 3f; f.ClimateStages = 4;
            var ft = new TreeAttribute(); f.ToTree(ft);
            var f2 = new FieldState(); f2.FromTree(TreeAttribute.CreateFromBytes(ft.ToBytes()));
            Check(f2.ClimateStages == 4 && Math.Abs(f2.ClimateSum - 3f) < 1e-5, "climate record survives save/load");
            Check(f2.CropType == "spelt" && f2.IdealStages == 2 && f2.Stages == 4 && f2.AfterLegume && f2.PrevFamily == "legumes" && Math.Abs(f2.IdealMax - 0.75f) < 1e-5,
                "growing record and crop history survive save/load and sync to clients");
            Check(f.PrevCrop == "soybean" && f2.PrevCrop == "soybean", "the last crop is remembered by name and survives save/load");
            Check(DiseaseEngine.ReadableType("spelt") == "Spelt" && DiseaseEngine.ReadableType("sweetPotato") == "Sweet potato" && DiseaseEngine.ReadableType("sweet_potato") == "Sweet potato",
                "modded crop types read as names in the info panel");
            f.ClearCrop();
            Check(f.PrevFamily == "legumes" && !f.HasBand && f.CropType == null, "clearing the plant keeps the soil's history");
            f.Planted("rye", "grasses", 0.35f, 0.7f); f.RecordCropHistory(); f.ClearCrop();
            f.Planted("spelt", "grasses", 0.4f, 0.75f); f.RecordCropHistory(); f.ClearCrop();
            Check(f.PrevCrop == "spelt" && f.PrevFamily == "grasses" && f.FamilyRun == 2, "same family, different crop: the latest crop is the one remembered");

            // Soil fatigue: the same family again and again tires the soil, up to FatigueMax; another family resets it.
            var tired = new FieldState();
            for (int i = 0; i < 7; i++) { tired.Planted("onion", "alliums", 0.55f, 0.8f); tired.Stages = 6; tired.IdealStages = 6; if (i < 6) { tired.RecordCropHistory(); tired.ClearCrop(); } }
            Check(tired.Fatigue == 6 && Math.Abs(DiseaseEngine.FatigueLoss(tired, g) - g.FatigueMax) < 1e-5 && DiseaseEngine.HarvestBonus(tired, g) <= -g.FatigueMax + 1e-5f,
                "seventh onion in a row: soil fatigue at its cap");
            tired.RecordCropHistory(); tired.ClearCrop();
            tired.Planted("spelt", "grasses", 0.4f, 0.75f, 0.1f);
            Check(tired.Fatigue == 0 && Math.Abs(tired.Order - 0.1f) < 1e-6, "a different family resets fatigue and takes its crop order effect");
            var once = new FieldState(); once.Planted("spelt", "grasses", 0.4f, 0.75f, 0.15f);
            Check(once.Order == 0, "no crop order effect on new farmland");

            // Region: a stage inside the ideal temperature counts 1, ClimateFade outside 0, twice that -1.
            Check(CropRegistry.ClimateScore(15, 12, 22, 4) == 1 && Math.Abs(CropRegistry.ClimateScore(26, 12, 22, 4)) < 1e-6
                  && CropRegistry.ClimateScore(4, 12, 22, 4) == -1 && CropRegistry.ClimateScore(-20, 12, 22, 4) == -1, "climate score");
            var warm = new FieldState { ClimateSum = 6, ClimateStages = 6 }; var cold = new FieldState { ClimateSum = -6, ClimateStages = 6 };
            Check(Math.Abs(DiseaseEngine.ClimateEffect(warm, g) - g.ClimateBonus) < 1e-6 && Math.Abs(DiseaseEngine.ClimateEffect(cold, g) + g.ClimatePenalty) < 1e-6,
                "the right region pays ClimateBonus, the wrong one costs ClimatePenalty");

            // The cap: everything together never passes MaxHarvestBonus.
            var best = new FieldState(); best.Planted("soybean", "legumes", 0.4f, 0.7f); best.RecordCropHistory(); best.ClearCrop();
            best.Planted("spelt", "grasses", 0.4f, 0.75f, 0.5f); best.Stages = 6; best.IdealStages = 6; best.ClimateSum = 6; best.ClimateStages = 6;
            Check(Math.Abs(DiseaseEngine.HarvestBonus(best, g) - g.MaxHarvestBonus) < 1e-6, "bonuses stack only up to MaxHarvestBonus");
            Check(g.IdealMoistureBonus == 0 && g.OutOfBandYieldLoss > 0 && g.AfterLegumeBonus == 0, "being in the moisture band is the norm, not a bonus");

            var fams = JsonConvert.DeserializeObject<FamiliesFile>(File.ReadAllText(Path.Combine(cfgDir, "families.json")));
            var codes = new HashSet<string>(fams.Families.Select(x => x.Code));
            Check(fams.Families.All(x => x.IdealTemp?.Length == 2 && x.IdealTemp[0] < x.IdealTemp[1] && x.After != null && x.After.Keys.All(codes.Contains) && !x.After.ContainsKey(x.Code))
                  && fams.IdealTemp.Values.All(b => b.Length == 2 && b[0] < b[1]),
                "every family has an ideal temperature and a crop order naming only real families");
            Check(fams.Families.First(x => x.Code == "grasses").After["legumes"] > 0 && fams.Families.First(x => x.Code == "legumes").After["alliums"] < 0,
                "a legume is a good crop before a grain; onions are a poor one before beans");
            Check(fams.Families.All(x => x.IdealMoisture?.Length == 2 && x.IdealMoisture[0] < x.IdealMoisture[1]) && fams.IdealMoisture["rice"][1] >= 0.95f,
                "every family has an ideal moisture band; rice's reaches saturation");
        }

        Console.WriteLine("10. Existing-world warning");
        {
            Check(BlightBlossom.Discovery.ExistingWorldNotice.IsExistingWorld(false, 40) && !BlightBlossom.Discovery.ExistingWorldNotice.IsExistingWorld(true, 40)
                  && !BlightBlossom.Discovery.ExistingWorldNotice.IsExistingWorld(false, 0.5), "only a world already played gets the warning");
            var en = JsonConvert.DeserializeObject<System.Collections.Generic.Dictionary<string, string>>(File.ReadAllText(Path.Combine(root, "resources/assets/blightblossom/lang/en.json")));
            Check(new[] { "title", "water", "growth", "fix", "admin" }.All(k => en.ContainsKey("existingworld-" + k)), "warning text exists");
            Check(en["existingworld-fix"].Contains("handbook://blightblossom:wetsoil") && en["existingworld-fix"].Contains("handbook://blightblossom:growingwell"),
                "warning links to the handbook pages");
        }

        Console.WriteLine("10b. Dike");
        {
            string assets = Path.Combine(root, "resources/assets/blightblossom");
            var dike = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(assets, "blocktypes/dike.json")));
            var crossing = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(assets, "blocktypes/dikecrossing.json")));
            string[] States(Newtonsoft.Json.Linq.JObject b, string group) =>
                b["variantgroups"].First(g => (string)g["code"] == group)["states"].Select(s => (string)s).ToArray();
            // Worlds save placed blocks by code: renaming, removing or reordering a variant group or
            // state turns every placed dike into an unknown block. New states may only be added.
            var frozen = new (Newtonsoft.Json.Linq.JObject block, string name, (string group, string[] states)[] groups)[]
            {
                (dike, "dike", new[] {
                    ("depth", new[] { "1", "2" }),
                    ("soil", (string[])null),
                    ("conn", new[] { "ns", "we", "n", "s", "w", "e", "nw", "ne", "sw", "se", "nsw", "nse", "nwe", "swe", "nswe" }),
                    ("grass", new[] { "none", "verysparse", "sparse", "normal" }) }),
                (crossing, "dikecrossing", new[] {
                    ("depth", new[] { "1", "2" }),
                    ("soil", (string[])null),
                    ("wood", new[] { "aged", "veryaged" }),
                    ("conn", new[] { "ns", "we" }),
                    ("grass", new[] { "none", "verysparse", "sparse", "normal" }) }),
            };
            foreach (var (block, name, groups) in frozen)
            {
                var actual = block["variantgroups"].Select(g => (string)g["code"]).ToArray();
                bool sameGroups = actual.SequenceEqual(groups.Select(g => g.group));
                var lost = groups.Where(g => g.states != null)
                    .SelectMany(g => g.states.Except(States(block, g.group)).Select(s => g.group + ":" + s)).ToList();
                Check(sameGroups && lost.Count == 0 && (string)block["code"] == name,
                    $"{name} codes unchanged, so placed blocks still load" + (lost.Count > 0 ? ": lost " + string.Join(", ", lost) : sameGroups ? "" : ": groups now " + string.Join("-", actual)));
            }

            var conns = States(dike, "conn");
            Check(conns.Length == 15 && conns.Distinct().Count() == 15, $"15 joining patterns ({conns.Length})");
            var missing = new[] { "1", "2" }.SelectMany(d => conns.Select(c => $"dike-{d}-{c}")
                .Concat(States(crossing, "conn").Select(c => $"dikecrossing-{d}-{c}")))
                .SelectMany(n => Enumerable.Range(1, 4).Select(alt => $"{n}-{alt}"))
                .Where(n => !File.Exists(Path.Combine(assets, "shapes/block/dike", n + ".json"))).ToList();
            Check(missing.Count == 0, "four looks for every dike and crossing variant" + (missing.Count > 0 ? ": missing " + string.Join(", ", missing) : ""));
            Check(States(dike, "grass").SequenceEqual(BlightBlossom.Dike.DikeGrass.Levels) && States(crossing, "grass").SequenceEqual(BlightBlossom.Dike.DikeGrass.Levels),
                "grass levels match the growth steps");
            var shapeText = File.ReadAllText(Path.Combine(assets, "shapes/block/dike/dikecrossing-1-ns-1.json"));
            var crossShape = Newtonsoft.Json.Linq.JObject.Parse(shapeText);
            double plankBottom = crossShape["elements"].Where(e => ((string)e["name"]).StartsWith("Plank")).Min(e => (double)e["from"][1]);
            double ridgeTop = crossShape["elements"].Where(e => ((string)e["name"]).StartsWith("Lip")).Max(e => (double)e["to"][1]);
            Check(plankBottom > ridgeTop, $"crossing planks rest on top of the banks ({plankBottom:0.0} over {ridgeTop:0.0})");

            bool OverCentre(Vintagestory.API.MathTools.Cuboidf c) => c.X2 > 5f / 16 && c.X1 < 11f / 16 && c.Z2 > 5f / 16 && c.Z1 < 11f / 16;
            Check(conns.All(c => !BlightBlossom.Dike.BlockDike.BankBoxes(c, 1).Any(OverCentre)), "hit boxes leave the middle open for a bucket, every pattern");
            var ns = BlightBlossom.Dike.BlockDike.BankBoxes("ns", 1);
            Check(!ns.Any(c => c.X2 > 5f / 16 && c.X1 < 11f / 16), "straight dike: the whole channel is open, banks are hit boxes");
            Check(BlightBlossom.Dike.BlockDike.BankBoxes("nswe", 1).Length == 4 && BlightBlossom.Dike.BlockDike.BankBoxes("n", 1).Length == 7,
                "crossroads keeps only its 4 corners, a dead end closes 3 sides");

            CheckDikeBreaking();

            var recipes = Newtonsoft.Json.Linq.JArray.Parse(File.ReadAllText(Path.Combine(assets, "recipes/grid/dike.json")));
            var soils = new[] { "verylow", "low", "medium", "compost", "high" };
            var outputs = recipes.Select(r => (string)r["output"]["code"]).ToList();
            Check(recipes.Count == 10 && new[] { "1", "2" }.All(d => soils.All(s => outputs.Contains($"blightblossom:dike-{d}-{s}-ns-none"))),
                "a recipe for each depth and soil");
            Check(recipes.All(r => ((string)r["ingredientPattern"]).Count(ch => ch == 'S') == int.Parse(((string)r["output"]["code"]).Split('-')[1])),
                "one soil per block of depth");
        }

        Console.WriteLine("11. Harmony patch targets");
        var asm = typeof(BlightBlossom.BlightBlossomModSystem).Assembly;
        foreach (var t in asm.GetTypes().Where(t => t.GetCustomAttributes<HarmonyPatch>().Any()))
        {
            var a = t.GetCustomAttribute<HarmonyPatch>().info;
            var target = AccessTools.Method(a.declaringType, a.methodName, a.argumentTypes);
            Check(target != null && target.DeclaringType == a.declaringType, $"{t.Name} -> {a.declaringType?.Name}.{a.methodName}");
        }
        try
        {
            var h = new Harmony("blightblossom.test");
            h.PatchAll(asm);
            Check(h.GetPatchedMethods().Count() == asm.GetTypes().Count(t => t.GetCustomAttributes<HarmonyPatch>().Any()), "all patches apply at runtime");
        }
        catch (Exception e) { Check(false, "PatchAll threw: " + e.Message); }

        Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) failed.");
        return failures == 0 ? 0 : 1;
    }
}
