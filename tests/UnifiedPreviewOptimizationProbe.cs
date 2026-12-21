using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// Standalone: no compile-time product reference. Measure old/new DLLs in separate
// processes against the same sparse directory created by --check.
internal static class UnifiedPreviewOptimizationProbe
{
    private static readonly BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly List<string> checks = new List<string>();
    private static readonly List<object> observations = new List<object>();
    private static Assembly product;
    private static object payload;
    private static string candidateHash;
    private static FieldInfo observer;

    private sealed class Counts
    {
        internal readonly Dictionary<string, int> Values = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        internal void Add(string kind, string path)
        { string key = kind + ":" + path; int n; Values.TryGetValue(key, out n); Values[key] = n + 1; }
        internal int Get(string kind, string path)
        { int n; return Values.TryGetValue(kind + ":" + path, out n) ? n : 0; }
        internal int Total(string kind) { return Values.Where(p => p.Key.StartsWith(kind + ":", StringComparison.Ordinal)).Sum(p => p.Value); }
    }

    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4 || (args[0] != "--check" && args[0] != "--measure"))
                throw new ArgumentException("--check candidate.dll NEW-fixture-root report.json | --measure candidate.dll existing-stable-root report.json");
            byte[] raw = File.ReadAllBytes(args[1]); candidateHash = Hash(raw);
            Stopwatch load = Stopwatch.StartNew(); product = Assembly.Load(raw); load.Stop();
            if (args[0] == "--measure") Measure(args[2], load.Elapsed.TotalMilliseconds);
            else CheckBehavior(args[2]);
        }
        catch (Exception failure) { error = Unwrap(failure).ToString(); }
        finally { if (observer != null) observer.SetValue(null, null); }
        if (args.Length == 4)
        {
            var report = new { schema = 1, passed = error == null, mode = args[0], candidate_sha256 = candidateHash,
                checks_count = checks.Count, checks = checks, observations = observations, error = error,
                scope = "Sparse offline files only; timings are real Stopwatch observations, not disk-cold benchmarks; no game or visible UI" };
            File.WriteAllText(args[3], Json(report), new UTF8Encoding(false));
        }
        if (error != null) { Console.Error.WriteLine(error); return 1; }
        Console.WriteLine("PASS " + checks.Count + " preview optimization checks"); return 0;
    }

    private static void CheckBehavior(string root)
    {
        root = Path.GetFullPath(root);
        if (Directory.Exists(root) || File.Exists(root)) throw new IOException("Check requires a new isolated fixture root");
        Directory.CreateDirectory(root);
        payload = product.GetType("ZeusTweaker.UnifiedPayload", true).GetProperty("Shared").GetValue(null, null);
        observer = product.GetType("ZeusTweaker.UnifiedInstallerService", true).GetField("ObserveForTesting", BindingFlags.Static | BindingFlags.NonPublic);
        if (observer == null) throw new MissingFieldException("ObserveForTesting");
        string stable = Path.Combine(root, "stable"); Directory.CreateDirectory(stable);
        object target = NewTarget(true, "1920x1080", true);
        object image = Call(payload, "GetCanonical", true, "1920x1080", false);
        byte[] basis = (byte[])Call(payload, "ReadCanonical", image);
        byte[] executable = (byte[])Static("UnifiedExecutableCore", "Render", basis, target);
        Put(stable, "Zeus.exe", executable);
        IDictionary resources = (IDictionary)Call(payload, "Resources", true, "1920x1080");
        IDictionary ddraw = (IDictionary)Call(payload, "DDrawFiles");
        foreach (DictionaryEntry pair in resources) Put(stable, (string)pair.Key, (byte[])pair.Value);
        foreach (DictionaryEntry pair in ddraw) Put(stable, (string)pair.Key, (byte[])pair.Value);
        byte[] config = new byte[0x33c]; Buffer.BlockCopy(BitConverter.GetBytes(0x10), 0, config, 0, 4);
        Buffer.BlockCopy(BitConverter.GetBytes(3), 0, config, 0x10, 4); Put(stable, "Zeus.inf", config);
        byte[] marker = Encoding.ASCII.GetBytes("unmanaged Model marker"); Put(stable, "Model/probe-preserved.txt", marker);
        object service = Service(stable);
        object adoption = Preview(service, target);
        Check(CanApply(adoption) && Files(adoption).Count == 0 && (bool)Field(adoption, "StateChanged"), "explicit false choices require first metadata adoption, not game writes");
        Check(Succeeded(Call(service, "Apply", adoption)), "first metadata adoption applies");
        object inspection = Call(service, "Inspect");
        Check((bool)Get(inspection, "CustomAdventureConfigured") && (bool)Get(inspection, "AnimationFreezeConfigured"), "explicit false repair choices remain configured");

        Counts counts = Observe(); object same;
        try { same = Preview(service, target); }
        finally { observer.SetValue(null, null); }
        string[] resourcePaths = resources.Keys.Cast<string>().ToArray(), ddrawPaths = ddraw.Keys.Cast<string>().ToArray();
        Check(CanApply(same) && Files(same).Count == 0 && !(bool)Field(same, "StateChanged"), "stable target has neither game nor metadata changes");
        Check(resourcePaths.All(p => counts.Get("read", p) == 1 && counts.Get("hash", p) == 1), "all 61 resources are freshly read and hashed exactly once");
        Check(ddrawPaths.All(p => counts.Get("read", p) == 1 && counts.Get("hash", p) == 1), "DDraw classifier and NextState reuse each captured file");
        Check(counts.Get("read", ".zeus-mod-installer/state.json") == 1 && counts.Get("read", ".zeus-mod-installer/initial-backup.json") == 1, "metadata is captured once and parsed from those bytes");
        Check(counts.Total("object") == 0, "same resource and DDraw targets load no payload object or clone");
        observations.Add(new { case_name = "stable-preview", counts = counts.Values, resource_count = resourcePaths.Length,
            resource_bytes = resources.Values.Cast<byte[]>().Sum(b => (long)b.Length), game_files_changed = Files(same).Count });
        string noOpBefore = DirectoryHash(stable); int writes = 0;
        FieldInfo fault = product.GetType("ZeusTweaker.UnifiedInstallationTransaction", true).GetField("FaultForTesting", BindingFlags.Static | BindingFlags.NonPublic);
        fault.SetValue(null, new Action<string, string>((kind, path) => { writes++; }));
        try { Check(Succeeded(Call(service, "Apply", same)), "stable Apply succeeds"); }
        finally { fault.SetValue(null, null); }
        Check(writes == 0 && DirectoryHash(stable) == noOpBefore, "stable Apply creates no journal, snapshot or content write");

        string resource = resourcePaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).First();
        byte[] expected = Read(stable, resource), external = new byte[] { 7, 11, 13, 17 };
        object stale = Preview(service, target); Put(stable, resource, external);
        Check(!Succeeded(Call(service, "Apply", stale)) && Read(stable, resource).SequenceEqual(external), "fresh Apply validation rejects a changed unmodified resource without overwriting it");
        object conflict = Preview(service, target);
        Check(!CanApply(conflict) && Strings(Get(conflict, "Conflicts")).Contains(resource), "a new plan sees unknown resource bytes and still requires approval");
        counts = Observe(); object repair;
        try { repair = Preview(service, target, new[] { resource }); }
        finally { observer.SetValue(null, null); }
        Check(CanApply(repair) && Files(repair).Count == 1 && counts.Total("object") == 1 && counts.Get("object", resource) == 1, "repair loads only the one differing resource object");
        Check(Succeeded(Call(service, "Apply", repair)) && Read(stable, resource).SequenceEqual(expected), "approved one-resource repair applies exact target bytes");
        object restore = Call(service, "PreviewRestoreInitial");
        Check(CanApply(restore) && Succeeded(Call(service, "Apply", restore)) && Read(stable, resource).SequenceEqual(external), "first snapshot restores original unknown resource bytes");
        Put(stable, resource, expected);
        Check(Succeeded(Call(service, "Apply", Preview(service, target))), "metadata adoption remains valid after historical restore");

        foreach (string metadata in new[] { ".zeus-mod-installer/state.json", ".zeus-mod-installer/initial-backup.json" })
        {
            byte[] original = Read(stable, metadata), changedMetadata = Encoding.ASCII.GetBytes("{external-invalid"); bool injected = false;
            observer.SetValue(null, new Action<string, string>((kind, path) => {
                if (!injected && kind == "captured" && path == metadata)
                { injected = true; Put(stable, metadata, changedMetadata); }
            }));
            object captured;
            try { captured = Preview(service, target); }
            finally { observer.SetValue(null, null); }
            Check(injected && CanApply(captured), "metadata parsing uses the same captured bytes: " + metadata);
            Check(!Succeeded(Call(service, "Apply", captured)) && Read(stable, metadata).SequenceEqual(changedMetadata), "fresh Apply refuses metadata changed after capture: " + metadata);
            Put(stable, metadata, original);
        }
        object capturePlan = Activator.CreateInstance(product.GetType("ZeusTweaker.UnifiedInstallPlan", true));
        Call(service, "Capture", capturePlan, resource); Put(stable, resource, external); bool rejected = false;
        try { Call(service, "Capture", capturePlan, resource); } catch (Exception e) { rejected = Unwrap(e) is IOException; }
        finally { Put(stable, resource, expected); }
        Check(rejected, "explicit recapture retains its fresh-read external-change check");

        string shader = ddrawPaths.First(p => p.Split('/').Any(x => x.Equals("Shaders", StringComparison.OrdinalIgnoreCase) || x.Equals("Shader", StringComparison.OrdinalIgnoreCase)));
        byte[] personalShader = Encoding.ASCII.GetBytes("personal shader preserved"), personalIni = Encoding.ASCII.GetBytes("[ddraw]\nwidth=1536\ncustom-key=keep\n");
        Put(stable, shader, personalShader); Put(stable, "ddraw.ini", personalIni);
        Check(Succeeded(Call(service, "Apply", Preview(service, target))), "keeping DDraw adopts personal config without rewriting personal bytes");
        Set(target, "DDraw", false); object off = Preview(service, target);
        Check(CanApply(off) && Succeeded(Call(service, "Apply", off)) && !File.Exists(Path.Combine(stable, "ddraw.ini")), "DDraw disable saves the personal config using captured bytes");
        Set(target, "DDraw", true); object on = Preview(service, target);
        Check(CanApply(on) && Succeeded(Call(service, "Apply", on)) && Read(stable, "ddraw.ini").SequenceEqual(personalIni) && Read(stable, shader).SequenceEqual(personalShader), "DDraw re-enable restores saved config and preserves personal shader");
        Set(target, "Resolution", "3840x2160"); counts = Observe(); object full4k;
        try { full4k = Preview(service, target); } finally { observer.SetValue(null, null); }
        Check(CanApply(full4k) && counts.Total("object") == 27, "resolution switch loads exactly its 27 differing resource objects while scanning the full set");
        Set(target, "Resolution", "1920x1080");
        object unchanged = Preview(service, target);
        Check(CanApply(unchanged) && Files(unchanged).Count == 0, "unapplied resolution preview leaves stable target intact");
        Check(Read(stable, "Model/probe-preserved.txt").SequenceEqual(marker) && Read(stable, "Zeus.exe").SequenceEqual(executable), "all preview optimizations preserve unmanaged Model and unrelated executable bytes");
        observations.Add(new { stable_fixture_root = stable, directory_sha256 = DirectoryHash(stable),
            measure_command = "UnifiedPreviewOptimizationProbe.exe --measure candidate.dll \"" + stable + "\" report.json" });
    }

    private static void Measure(string root, double assemblyLoadMs)
    {
        root = Path.GetFullPath(root);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Measure requires an existing stable sparse fixture");
        string before = DirectoryHash(root);
        Stopwatch timer = Stopwatch.StartNew(); object service = Service(root); timer.Stop(); double createMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart(); object inspection = Call(service, "Inspect"); timer.Stop(); double inspectMs = timer.Elapsed.TotalMilliseconds;
        Check((bool)Get(inspection, "Supported"), "measurement fixture is supported");
        object state = Get(inspection, "State"), target = Activator.CreateInstance(product.GetType("ZeusTweaker.UnifiedTargetState", true));
        foreach (string name in new[] { "Chinese", "Resolution", "Animation", "DDraw", "Uncapped", "EntityCapacity", "CustomAdventure", "AnimationFreeze" }) Set(target, name, Get(state, name));
        List<double> elapsed = new List<double>(); List<string> plans = new List<string>();
        for (int i = 0; i != 4; i++)
        {
            timer.Restart(); object plan = Preview(service, target); timer.Stop(); elapsed.Add(timer.Elapsed.TotalMilliseconds);
            Check(CanApply(plan) && Files(plan).Count == 0 && !(bool)Field(plan, "StateChanged"), "measurement preview is a complete no-op " + i);
            plans.Add(PlanHash(plan));
        }
        Check(plans.Distinct().Count() == 1 && DirectoryHash(root) == before, "all timed plans agree and measurement changes no target files");
        observations.Add(new { fixture_root = root, assembly_load_ms = assemblyLoadMs, service_create_ms = createMs,
            first_inspect_ms = inspectMs, first_preview_ms = elapsed[0], repeated_preview_ms = elapsed.Skip(1).ToArray(),
            repeated_preview_mean_ms = elapsed.Skip(1).Average(), plan_sha256 = plans[0], directory_sha256 = before,
            cache_scope = "Directory contents hashed before timing: filesystem cache warmed; product caches start in a fresh process; no Apply invoked" });
    }

    private static Counts Observe()
    { Counts counts = new Counts(); observer.SetValue(null, new Action<string, string>(counts.Add)); return counts; }
    private static object Service(string root)
    { return Activator.CreateInstance(product.GetType("ZeusTweaker.UnifiedInstallerService", true), new object[] { root }); }
    private static object NewTarget(bool chinese, string resolution, bool ddraw)
    { object t = Activator.CreateInstance(product.GetType("ZeusTweaker.UnifiedTargetState", true)); Set(t, "Chinese", chinese); Set(t, "Resolution", resolution); Set(t, "DDraw", ddraw); return t; }
    private static object Preview(object service, object target, string[] approvals = null)
    { return approvals == null ? Call(service, "Preview", target) : Call(service, "Preview", target, approvals); }
    private static object Call(object target, string name, params object[] args)
    { return target.GetType().GetMethods(Any).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(target, args); }
    private static object Static(string type, string name, params object[] args)
    { return product.GetType("ZeusTweaker." + type, true).GetMethod(name, BindingFlags.Static | BindingFlags.Public).Invoke(null, args); }
    private static object Get(object target, string name) { return target.GetType().GetProperty(name).GetValue(target, null); }
    private static void Set(object target, string name, object value) { target.GetType().GetProperty(name).SetValue(target, value, null); }
    private static object Field(object target, string name) { return target.GetType().GetField(name, Any).GetValue(target); }
    private static IDictionary Files(object plan) { return (IDictionary)Field(plan, "Files"); }
    private static bool CanApply(object plan) { return (bool)Get(plan, "CanApply"); }
    private static bool Succeeded(object result) { return (bool)Get(result, "Succeeded"); }
    private static string[] Strings(object values) { return ((IEnumerable)values).Cast<object>().Select(v => (string)v).ToArray(); }
    private static string PlanHash(object plan)
    {
        IDictionary captured = (IDictionary)Field(plan, "Captured"); var fingerprints = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (DictionaryEntry pair in captured) fingerprints[(string)pair.Key] = new object[] { Field(pair.Value, "Hash"), Field(pair.Value, "ReadOnly") };
        return Hash(Encoding.UTF8.GetBytes(Canonical(new Dictionary<string, object> { { "description", Get(plan, "Description") },
            { "changes", Strings(Get(plan, "Changes")) }, { "warnings", Strings(Get(plan, "Warnings")) },
            { "conflicts", Strings(Get(plan, "Conflicts")) }, { "next_state", Field(plan, "NextState") }, { "captured", fingerprints } })));
    }
    private static string Canonical(object value)
    {
        IDictionary map = value as IDictionary;
        if (map != null)
        {
            var keys = map.Keys.Cast<object>().Select(k => (string)k).OrderBy(k => k, StringComparer.Ordinal);
            return "{" + String.Join(",", keys.Select(k => Json(k) + ":" + Canonical(map[k])).ToArray()) + "}";
        }
        IEnumerable sequence = value as IEnumerable;
        if (sequence != null && !(value is string)) return "[" + String.Join(",", sequence.Cast<object>().Select(Canonical).ToArray()) + "]";
        return Json(value);
    }
    private static string DirectoryHash(string root)
    {
        var rows = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1).Replace('\\', '/') + ":" + Hash(File.ReadAllBytes(p)) + ":" + ((File.GetAttributes(p) & FileAttributes.ReadOnly) != 0));
        return Hash(Encoding.UTF8.GetBytes(String.Join("\n", rows.ToArray())));
    }
    private static byte[] Read(string root, string path) { return File.ReadAllBytes(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar))); }
    private static void Put(string root, string path, byte[] bytes)
    { string full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(full)); File.WriteAllBytes(full, bytes); }
    private static void Check(bool passed, string name) { if (!passed) throw new InvalidDataException(name); checks.Add(name); }
    private static Exception Unwrap(Exception error)
    { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static string Json(object value) { return new JavaScriptSerializer { MaxJsonLength = 16777216 }.Serialize(value); }
    private static string Hash(byte[] bytes)
    { using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
