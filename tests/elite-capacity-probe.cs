using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

internal static class EliteCapacityProbe
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    static readonly List<string> Checks = new List<string>();
    static Type helper = Product.GetType("ZeusTweaker.GameplayModelPresetCatalog", true);
    static string sha;

    static int Main(string[] args)
    {
        string error = null;
        try
        {
            sha = Hash(File.ReadAllBytes(Product.Location));
            Check(args.Length == 4 && sha == args[3] && !Directory.Exists(args[1]), "candidate identity and new isolated fixture");
            Fixture(args[0], args[1]);
            Run(args[1]);
        }
        catch (Exception ex) { while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException; error = ex.ToString(); }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new {
            passed = error == null, candidate_sha256 = sha, checks_count = Checks.Count, checks = Checks, error = error,
            scope = "Sparse hash-bound real Model inputs and canonical EXE only; linked drafts, two tiers, actual byte commits, restore, profile, mixed and unavailable state. No game or visible UI."
        }), new UTF8Encoding(false));
        Console.WriteLine((error == null ? "PASS" : "FAIL") + " elite capacity: " + Checks.Count);
        if (error != null) Console.Error.WriteLine(error);
        return error == null ? 0 : 1;
    }

    static void Run(string root)
    {
        var app = new ZeusApplicationService(root);
        var pending = Get(app, "PendingChanges");
        Call(pending, "RefreshObservedState");
        var catalog = app.LoadModelCapabilities();
        var model = app.CreateModelBatchEditor(catalog, app.LoadModelFieldSchema());
        var quick = app.CreateModelQuickToggleService(catalog, app.LoadModelFieldSchema());
        var groups = ((IEnumerable)Static(helper, "BuildGroups", quick.Definitions)).Cast<object>().ToArray();
        var elite = groups.Single(g => (string)Field(g, "Id") == "elite-population");
        Check(groups.All(g => (string)Field(g, "Id") != "horse-storage" && (string)Field(g, "Id") != "armor-storage"),
            "public groups expose only the merged elite control");
        var originals = Directory.GetFiles(Path.Combine(root, "Model")).ToDictionary(p => p, File.ReadAllBytes);
        string originalExe = Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe")));
        string initial = ContentHash(root);
        var union = new HashSet<string>();
        foreach (int tier in new[] { 2, 4 })
        {
            var expected = Expected(quick, tier, true);
            union.UnionWith(expected.Keys);
            var selected = catalog.Capabilities.Where(c => expected.ContainsKey(c.Id)).ToArray();
            Check(selected.Select(c => c.Difficulty).Distinct().Count() == 5 &&
                new[] { "EVO_CAPACITY", "EVO_MAX_HORSES", "EVO_MAX_ARMOR" }.All(f => selected.Any(c => c.Field == f)),
                tier + "x covers all five difficulties and all three fields");
            Check(selected.All(c => expected[c.Id] == c.BaselineValue * tier),
                tier + "x derives each target from its own original value");
            Call(pending, "StageGameplayModelPreset", "elite-population-" + tier + "x", true);
            Check(Equal(Draft(model), expected) && ContentHash(root) == initial, tier + "x stages complete union without writes");
            Check((bool)Call(pending, "IsFeaturePending", "model:elite-population") &&
                !(bool)Call(pending, "IsFeatureEnabled", "model:elite-population"), "draft does not change actual state");
            var target = States(elite, quick, true);
            Check(target.Count(s => s.Enabled) == 1 && target.Single(s => s.Enabled).Definition.Id == "elite-population-" + tier + "x",
                tier + "x target state matches all component recipes");
        }
        Call(pending, "DiscardAll");
        Check(Draft(model).Count == 0 && ContentHash(root) == initial, "discard leaves original bytes");
        // Refuse a missing component before SetValues can publish anything.
        var recipes = (IDictionary)Field(quick, "recipeTargets");
        object saved = recipes["armor-storage-2x"]; recipes.Remove("armor-storage-2x");
        bool refused = false;
        try { Call(pending, "StageGameplayModelPreset", "elite-population-2x", true); } catch (TargetInvocationException) { refused = true; }
        finally { recipes["armor-storage-2x"] = saved; }
        Check(refused && Draft(model).Count == 0 && ContentHash(root) == initial, "unavailable component rejects entire staged change");

        // Old profiles remain exact field intentions, even if their three tiers differ.
        var legacy = Expected(quick, 2, true);
        foreach (var pair in (IDictionary<string,int>)Call(quick, "GetPendingTargets", "horse-storage-4x", true)) legacy[pair.Key] = pair.Value;
        var profile = new ZeusUserProfile("old independent settings", "ENG GOG", ExecutablePatchCatalog.EngGogBaselineSha256,
            legacy.Select(pair => { var c = catalog.Capabilities.Single(x => x.Id == pair.Key);
                return new ProfileModelValueIntent(c.Id, c.StableAddress, c.Difficulty, pair.Value); }),
            new ProfileExecutableIntent[0], null);
        var prepared = Call(pending, "PrepareProfile", profile);
        Check((bool)Get(prepared, "CanStage"), "legacy independent profile still accepted");
        Call(pending, "StageProfile", prepared, new string[0]);
        Check(Equal(Draft(model), legacy) && !States(elite, quick, true).Any(s => s.Enabled),
            "legacy profile preserves differing tiers and displays mixed");
        Commit(pending, "legacy mixed fixture");
        Call(pending, "RefreshObservedState");
        Check(!(bool)Call(pending, "IsFeatureEnabled", "model:elite-population") &&
            (bool)Call(pending, "IsFeatureDisabled", "model:elite-population"), "mixed observed tiers do not advertise unified enabled");
        CheckOverview(app, quick, model, "自定义／混合值");

        var unrelated = catalog.Capabilities.First(c => c.Field == "EVO_TAX_RATE" && c.IsValueAllowed(c.BaselineValue + 1));
        model.SetValue(unrelated.Id, unrelated.BaselineValue + 1);
        foreach (int tier in new[] { 2, 4, 2 })
        {
            Call(pending, "StageGameplayModelPreset", "elite-population-" + tier + "x", true);
            Commit(pending, "linked " + tier + "x");
            Call(pending, "RefreshObservedState");
            var expected = Expected(quick, tier, true);
            var values = model.ReadCurrent().ToDictionary(v => v.CapabilityId);
            Check(expected.All(p => values[p.Key].CurrentValue == p.Value) &&
                values[unrelated.Id].CurrentValue == unrelated.BaselineValue + 1,
                tier + "x physical values and unrelated edit preserved");
            Check((bool)Call(pending, "IsFeatureEnabled", "model:elite-population") &&
                !(bool)Call(pending, "IsFeatureDisabled", "model:elite-population"), "unified enabled actual filtering");
            CheckOverview(app, quick, model, tier + " 倍");
            Call(pending, "StageGameplayModelPreset", "elite-population-" + tier + "x", true);
            Check(!(bool)Get(pending, "HasChanges"), "reselecting observed tier is a no-op");
        }
        var exported = app.CreateUserProfileService(false).CaptureAppliedState("linked applied");
        var expected2 = Expected(quick, 2, true);
        Check(expected2.All(p => exported.ModelValues.Any(v => v.CapabilityId == p.Key && v.Value == p.Value)),
            "export includes applied population armor and horse/chariot fields");
        Call(pending, "StageGameplayModelPreset", "elite-population-2x", false);
        Commit(pending, "linked disable");
        Call(pending, "RefreshObservedState");
        Check(States(elite, quick, false).All(s => s.StatusText == "已关闭（原版值）") &&
            model.ReadCurrent().Single(v => v.CapabilityId == unrelated.Id).CurrentValue == unrelated.BaselineValue + 1,
            "disable restores all component baselines and keeps unrelated applied value");
        model.SetValue(unrelated.Id, unrelated.BaselineValue);
        Commit(pending, "fixture unrelated restore");
        Check(originals.All(p => Hash(File.ReadAllBytes(p.Key)) == Hash(p.Value)) &&
            Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == originalExe,
            "all Model bytes round-trip exactly and EXE never changes");
        var off = States(elite, quick, false);
        var observed = quick.ReadStates().ToDictionary(s => s.Definition.Id);
        observed.Remove("horse-storage-4x");
        var missing = (IList<ModelQuickToggleState>)Static(helper, "ReadStates", elite, observed);
        Check(!missing.Single(s => s.Definition.Id == "elite-population-4x").Available,
            "missing component state is unavailable rather than falsely off");
    }

    static void CheckOverview(ZeusApplicationService app, ModelQuickToggleService quick, ModelEditBatchService model, string expected)
    {
        var states = quick.ReadStates();
        var result = ((IEnumerable)Static(Product.GetType("ZeusTweaker.PlayerVersionStatusPresentation"), "DescribeFeatures",
            app.InspectVersionIdentity(), null, states, model.ReadCurrent(), app.LoadModelCapabilities(), null)).Cast<object>().ToArray();
        var row = result.Single(r => (string)Get(r, "StableKey") == "model:elite-population");
        Check((string)Get(row, "StateText") == expected, "overview merged state: " + expected);
        Check(result.All(r => (string)Get(r, "StableKey") != "model:horse-storage" && (string)Get(r, "StableKey") != "model:armor-storage"),
            "overview has no obsolete separate entries");
    }
    static IList<ModelQuickToggleState> States(object group, ModelQuickToggleService quick, bool draft)
    { return (IList<ModelQuickToggleState>)Static(helper, "ReadStates", group,
        ((IEnumerable<ModelQuickToggleState>)Call(quick, "ReadCachedStates", draft)).ToDictionary(s => s.Definition.Id)); }
    static Dictionary<string,int> Expected(ModelQuickToggleService quick, int tier, bool enabled)
    {
        var result = new Dictionary<string,int>();
        foreach (string id in new[] { "elite-population", "horse-storage", "armor-storage" })
            foreach (var p in (IDictionary<string,int>)Call(quick, "GetPendingTargets", id + "-" + tier + "x", enabled)) result[p.Key] = p.Value;
        return result;
    }
    static void Commit(object pending, string label)
    {
        var plan = Call(pending, "Preview", (object)null);
        Check((bool)Get(plan, "CanApply"), label + " plan: " + Get(plan, "Description"));
        var result = (UnifiedOperationResult)Call(pending, "Apply", plan);
        Check(result.Succeeded, label + " apply: " + result.Message);
    }
    static IDictionary<string,int> Draft(ModelEditBatchService model) { return (IDictionary<string,int>)Get(model, "DraftValues"); }
    static bool Equal(IDictionary<string,int> a, IDictionary<string,int> b) { return a.Count == b.Count && a.All(p => b.ContainsKey(p.Key) && b[p.Key] == p.Value); }
    static object Get(object obj, string name) { return obj.GetType().GetProperty(name, Any).GetValue(obj, null); }
    static object Field(object obj, string name) { return obj.GetType().GetField(name, Any).GetValue(obj); }
    static object Call(object obj, string name, params object[] args) { return obj.GetType().GetMethods(Any).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(obj, args); }
    static object Static(Type type, string name, params object[] args) { return type.GetMethods(Any).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(null, args); }
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); Checks.Add(message); }
    static string Hash(byte[] bytes) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    static string ContentHash(string root) { return Hash(Encoding.UTF8.GetBytes(String.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(p => !p.Contains(".zeus-mod-installer") && !p.EndsWith(".zeus-tools.transaction.lock")).OrderBy(p => p).Select(p => p + ":" + Hash(File.ReadAllBytes(p)))))); }
    static void Fixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        var rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string,object> row in rows)
        {
            string path = (string)row["path"]; var bytes = File.ReadAllBytes(Path.Combine(source, path));
            if (!path.StartsWith("Model/") || path.Contains("..") || bytes.Length != Convert.ToInt32(row["bytes"]) || Hash(bytes) != (string)row["sha256"]) throw new InvalidDataException(path);
            string output = Path.Combine(root,path); Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllBytes(output,bytes);
        }
        File.WriteAllBytes(Path.Combine(root,"Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false,null,false)));
    }
}
