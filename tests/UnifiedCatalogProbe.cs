using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// Standalone actual-assembly probe. No product entry point or form is invoked.
// argv: candidate.exe report.json smoke|full [passed-smoke-report.json]
internal static class UnifiedCatalogProbe
{
    private static readonly List<Dictionary<string, object>> Checks = new List<Dictionary<string, object>>();
    private static readonly List<Dictionary<string, object>> Samples = new List<Dictionary<string, object>>();
    private static readonly List<Dictionary<string, object>> Skipped = new List<Dictionary<string, object>>();
    private static readonly HashSet<string> ReusedNames = new HashSet<string>(StringComparer.Ordinal);
    private static readonly List<Dictionary<string, object>> Bases = new List<Dictionary<string, object>>();
    private static Assembly assembly;
    private static MethodInfo inspectCore, renderCore, inspectPatches, createPlan, buildIntent, stripLayers;
    private static Type targetType;
    private static int failed, executed, reused, publicFeatures, publicVariants;

    private static int Main(string[] args)
    {
        if (args.Length < 3 || args.Length > 4 || (args[2] != "smoke" && args[2] != "full"))
            throw new ArgumentException("candidate.exe report.json smoke|full [passed-smoke-report.json]");
        string candidate = Path.GetFullPath(args[0]), reportPath = Path.GetFullPath(args[1]);
        string candidateHash = Hash(File.ReadAllBytes(candidate));
        var json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        try
        {
            assembly = Assembly.LoadFrom(candidate);
            Type core = TypeOf("UnifiedExecutableCore"), patches = TypeOf("ExecutablePatchService");
            targetType = TypeOf("UnifiedTargetState");
            inspectCore = Static(core, "Inspect", 1); renderCore = Static(core, "Render", 2);
            inspectPatches = Static(patches, "InspectBytes", 2); createPlan = Static(patches, "CreateCombinedPlan", 3);
            Type presentation = TypeOf("ExecutableFeatureUiPresentation");
            buildIntent = Static(presentation, "BuildIntent", 3);
            stripLayers = Static(TypeOf("ExecutableCompatibilityLayers"), "StripAll", 1);
            if (args.Length == 4) LoadReuse(args[3], candidateHash, json);
            object[] ui = ((IEnumerable)GetStatic(presentation, "Definitions")).Cast<object>().ToArray();
            publicFeatures = ui.Length;
            publicVariants = ui.Sum(item => Variants(item).Length);
            foreach (bool chinese in new[] { false, true })
                RunFamily(chinese, ui, args[2] == "smoke");
        }
        catch (Exception error) { Check("catalog probe completed", false, Error(error)); }
        var report = new Dictionary<string, object> {
            { "schema", 1 }, { "passed", failed == 0 }, { "phase", args[2] },
            { "actual_candidate_sha256", candidateHash }, { "candidate_sha256", candidateHash },
            { "checks_count", Checks.Count }, { "passed_checks", Checks.Count - failed }, { "failed", failed },
            { "executed_samples", executed }, { "reused_samples", reused }, { "public_feature_count_per_family", publicFeatures },
            { "public_variant_count_per_family", publicVariants }, { "bases", Bases }, { "samples", Samples },
            { "skipped", Skipped }, { "checks", Checks },
            { "scope", "Actual assembly UI intent-to-catalog-to-unified-core byte path; same-family original resolution; no UI, game or emitted CPU code executed" }
        };
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
        File.WriteAllText(reportPath, json.Serialize(report), new UTF8Encoding(false));
        Console.WriteLine("Catalog " + args[2] + ": " + (Checks.Count - failed) + "/" + Checks.Count +
            "; samples=" + executed + "; reused=" + reused + "; report=" + reportPath);
        return failed == 0 ? 0 : 1;
    }

    private static void RunFamily(bool chinese, object[] definitions, bool smoke)
    {
        string family = chinese ? "compact" : "source";
        object payload = GetStatic(TypeOf("UnifiedPayload"), "Shared");
        object canonical = payload.GetType().GetMethod("GetCanonical").Invoke(payload, new object[] { chinese, null, false });
        byte[] basis = (byte[])payload.GetType().GetMethod("ReadCanonical").Invoke(payload, new object[] { canonical });
        string baseHash = Hash(basis);
        Bases.Add(new Dictionary<string, object> { { "family", family }, { "sha256", baseHash }, { "bytes", basis.Length } });
        object catalog = Static(TypeOf("ExecutablePatchCatalog"), chinese ? "ForChineseCompact" : "ForEngGog", 0).Invoke(null, null);
        object[] physical = ((IEnumerable)Get(catalog, "Definitions")).Cast<object>().ToArray();
        var publicIds = new HashSet<string>(definitions.Select(item => Text(item, "PatchId")), StringComparer.Ordinal);
        foreach (object item in physical)
        {
            string id = Text(item, "Id");
            if (!publicIds.Contains(id) || Bool(item, "IsRecoveryOnly"))
                Skipped.Add(new Dictionary<string, object> { { "family", family }, { "id", id },
                    { "reason", Bool(item, "IsRecoveryOnly") ? "历史恢复目录，不能作为新启用档位；关闭/全恢复路径保持原规则" :
                        id.StartsWith("internal-", StringComparison.Ordinal) ?
                        "依赖派生组件；由真实公开功能意图自动补齐，不单独构造非法组件状态" :
                        "没有独立界面入口；通过公开功能组或参数生成合法字节，不增加人工构造单项" } });
        }
        object target = Activator.CreateInstance(targetType, true);
        targetType.GetProperty("Chinese").SetValue(target, chinese, null);
        byte[] blank = CoreRender(basis, target);
        foreach (object definition in definitions)
        {
            string id = Text(definition, "PatchId");
            string[] variants = Variants(definition);
            if (smoke && !new[] { "sanctuary-count", "storage-storehouse-capacity", "production-fast-mint" }.Contains(id)) continue;
            if (smoke) variants = variants.Take(1).ToArray();
            byte[] previous = basis;
            foreach (string variant in variants)
            {
                string name = family + ":" + id + "=" + variant;
                if (ReusedNames.Contains(name)) { reused++; continue; }
                executed++;
                var row = new Dictionary<string, object> { { "name", name }, { "family", family }, { "id", id }, { "variant", variant } };
                Samples.Add(row);
                try
                {
                    Dictionary<string, string> on = Intent(definition, true, variant);
                    object plan = Plan(previous, catalog, on);
                    byte[] sample = (byte[])Get(plan, "OutputBytes");
                    previous = sample; // Later tiers exercise an actual adjacent-tier switch.
                    string sampleHash = Hash(sample); row["enabled_sha256"] = sampleHash;
                    object known = PatchInspect(sample, catalog);
                    RequireSupported(known, "SupportedVersion");
                    Dictionary<string, string> expected = NativeFeatures(known, physical);
                    object state = CoreInspect(sample);
                    bool recognized = Bool(state, "Supported");
                    Check(name + ": enabled sample recognized", recognized, Text(state, "Message"));
                    if (!recognized) continue;
                    Check(name + ": input choices", Equal(expected, CoreFeatures(state)), "active=" + expected.Count);
                    byte[] rendered = CoreRender(sample, target);
                    Check(name + ": canonical core equality", Hash(Strip(rendered)) == sampleHash,
                        "Strip only established outer layers; compare complete managed bytes");
                    object after = CoreInspect(rendered); RequireSupported(after, "Supported");
                    Check(name + ": rendered choices", Equal(expected, CoreFeatures(after)), "active=" + expected.Count);
                    row["active_features"] = expected.Count;
                    Dictionary<string, string> off = Intent(definition, false, variant);
                    byte[] closed = (byte[])Get(Plan(rendered, catalog, off), "OutputBytes");
                    object knownClosed = PatchInspect(closed, catalog); RequireSupported(knownClosed, "SupportedVersion");
                    Dictionary<string, string> expectedClosed = NativeFeatures(knownClosed, physical);
                    byte[] closedRendered = CoreRender(closed, target);
                    object closedState = CoreInspect(closedRendered); RequireSupported(closedState, "Supported");
                    Check(name + ": close retains dependency semantics", Equal(expectedClosed, CoreFeatures(closedState)),
                        "remaining active=" + expectedClosed.Count);
                    Check(name + ": close retains language and outer fixes", Bool(closedState, "Chinese") == chinese &&
                        Bool(closedState, "TextBounds") == chinese && !Bool(closedState, "Animation") &&
                        String.IsNullOrEmpty(Text(closedState, "Resolution")), "Original-resolution language target");
                    byte[] reset;
                    if (expectedClosed.Count == 0)
                    {
                        reset = closedRendered;
                        row["reset_evidence"] = "Close already restored every managed choice; reuse these exact bytes";
                    }
                    else
                    {
                        var originals = physical.ToDictionary(item => Text(item, "Id"), item => "original", StringComparer.Ordinal);
                        byte[] resetPlan = (byte[])Get(Plan(closedRendered, catalog, originals), "OutputBytes");
                        reset = CoreRender(resetPlan, target);
                        row["reset_evidence"] = "Explicit complete original reset removes retained compatibility component";
                    }
                    Check(name + ": complete restore byte equality", Hash(reset) == Hash(blank),
                        "Language/outer fixes retained; all managed EXE edits restored");
                    row["closed_sha256"] = Hash(closedRendered);
                    row["restore_sha256"] = Hash(reset);
                    row["passed"] = true;
                }
                catch (Exception error) { row["passed"] = false; row["error"] = Error(error); Check(name + ": legal UI path completed", false, Error(error)); }
            }
        }
    }

    private static void LoadReuse(string path, string candidateHash, JavaScriptSerializer json)
    {
        byte[] bytes = File.ReadAllBytes(path);
        var report = (Dictionary<string, object>)json.DeserializeObject(Encoding.UTF8.GetString(bytes));
        if (!Convert.ToBoolean(report["passed"], CultureInfo.InvariantCulture) ||
            Convert.ToString(report["actual_candidate_sha256"], CultureInfo.InvariantCulture) != candidateHash ||
            Convert.ToString(report["phase"], CultureInfo.InvariantCulture) != "smoke")
            throw new InvalidDataException("Reuse requires a passed smoke report from this exact candidate SHA");
        foreach (object value in (object[])report["samples"])
        {
            var sample = (Dictionary<string, object>)value;
            if (!sample.ContainsKey("passed") || !Convert.ToBoolean(sample["passed"], CultureInfo.InvariantCulture))
                throw new InvalidDataException("Smoke sample lacks successful completion");
            string name = Convert.ToString(sample["name"], CultureInfo.InvariantCulture);
            if (!ReusedNames.Add(name)) throw new InvalidDataException("Repeated smoke sample name");
            var copy = new Dictionary<string, object>(sample);
            copy["reused_from_sha256"] = Hash(bytes); Samples.Add(copy);
        }
        Check("reuse exact candidate evidence", ReusedNames.Count == 6,
            "reference=" + Hash(bytes) + "; samples=" + ReusedNames.Count);
    }

    private static string[] Variants(object definition)
    {
        object[] options = ((IEnumerable)Get(definition, "Options")).Cast<object>().ToArray();
        return options.Length == 0 ? new[] { Text(definition, "EnabledVariantId") } :
            options.Select(item => Text(item, "VariantId")).ToArray();
    }
    private static Dictionary<string, string> Intent(object definition, bool enabled, string variant)
    {
        object intent = buildIntent.Invoke(null, new object[] { definition, enabled, variant });
        return new Dictionary<string, string>((IDictionary<string, string>)Get(intent, "MemoryPlanTargets"), StringComparer.Ordinal);
    }
    private static object Plan(byte[] bytes, object catalog, IDictionary<string, string> targets)
    { return createPlan.Invoke(null, new object[] { bytes, catalog, targets }); }
    private static object PatchInspect(byte[] bytes, object catalog)
    { return inspectPatches.Invoke(null, new object[] { bytes, catalog }); }
    private static object CoreInspect(byte[] bytes) { return inspectCore.Invoke(null, new object[] { bytes }); }
    private static byte[] CoreRender(byte[] bytes, object target) { return (byte[])renderCore.Invoke(null, new object[] { bytes, target }); }
    private static byte[] Strip(byte[] bytes) { return (byte[])Get(stripLayers.Invoke(null, new object[] { bytes }), "BaseBytes"); }
    private static Dictionary<string, string> NativeFeatures(object inspection, object[] definitions)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        MethodInfo stateFor = inspection.GetType().GetMethod("StateFor"), variantFor = inspection.GetType().GetMethod("VariantFor");
        foreach (object definition in definitions)
        {
            string id = Text(definition, "Id"), state = stateFor.Invoke(inspection, new object[] { id }).ToString();
            if (state == "Original") continue;
            if (state != "Applied") throw new InvalidDataException("Non-writable native feature " + id + ": " + state);
            result.Add(id, Convert.ToString(variantFor.Invoke(inspection, new object[] { id }), CultureInfo.InvariantCulture));
        }
        return result;
    }
    private static Dictionary<string, string> CoreFeatures(object state)
    {
        return ((IDictionary<string, string>)Get(state, "FeatureVariants")).Where(pair => pair.Value != "original")
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }
    private static bool Equal(Dictionary<string, string> left, Dictionary<string, string> right)
    { return left.Count == right.Count && left.All(pair => right.ContainsKey(pair.Key) && right[pair.Key] == pair.Value); }
    private static void RequireSupported(object state, string property)
    { if (!Bool(state, property)) throw new InvalidDataException(Text(state, "Message")); }
    private static Type TypeOf(string name) { return assembly.GetType("ZeusTweaker." + name, true); }
    private static MethodInfo Static(Type type, string name, int count)
    { return type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Single(m => m.Name == name && m.GetParameters().Length == count); }
    private static object GetStatic(Type type, string name)
    { return type.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null, null); }
    private static object Get(object value, string name)
    { return value.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(value, null); }
    private static string Text(object value, string name) { return Convert.ToString(Get(value, name), CultureInfo.InvariantCulture); }
    private static bool Bool(object value, string name) { return Convert.ToBoolean(Get(value, name), CultureInfo.InvariantCulture); }
    private static void Check(string name, bool passed, string detail)
    {
        Checks.Add(new Dictionary<string, object> { { "name", name }, { "passed", passed }, { "detail", detail } });
        if (!passed) { failed++; Console.Error.WriteLine("FAIL " + name + ": " + detail); }
    }
    private static string Error(Exception error)
    {
        while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
        return error.GetType().FullName + ": " + error.Message;
    }
    private static string Hash(byte[] bytes)
    { using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
