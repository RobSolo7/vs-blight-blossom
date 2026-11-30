using System;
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

    static int Main(string[] args)
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
        string cfgDir = Path.Combine(root, "resources/assets/blightblossom/config");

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

        Console.WriteLine("4. Harmony patch targets");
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
