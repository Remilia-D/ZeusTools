using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

// export-old output-root report expected-DLL-sha
// verify old-root output-root report expected-DLL-sha
// Compile/run export-old against the prior delivered DLL; verify against the candidate.
internal static class AdventurePauseCoreProbe
{
    const string Id = "load-pause-after-load";
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly Type Core = typeof(ZeusApplicationService).Assembly.GetType("ZeusTweaker.UnifiedExecutableCore", true);
    static readonly List<object> Checks = new List<object>();
    static readonly List<object> Files = new List<object>();
    static string hash;
    static int Main(string[] a)
    {
        string error = null; string report = a.Length >= 4 ? a[a.Length - 2] : "adventure-pause-error.json";
        try
        {
            Require(a.Length == (a[0] == "export-old" ? 4 : 5), "argument count");
            hash = Hash(File.ReadAllBytes(typeof(ZeusApplicationService).Assembly.Location));
            Require(hash == a[a.Length - 1], "actual assembly SHA matches expected");
            string output = a[0] == "export-old" ? a[1] : a[2];
            if (Directory.Exists(output)) throw new IOException("Fixture output must be new");
            Directory.CreateDirectory(output);
            byte[] original = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false));
            Require(Hash(original) == ExecutablePatchCatalog.EngGogBaselineSha256, "actual fixed original resource identity");
            foreach (bool chinese in new[] { false, true }) foreach (bool qol in new[] { false, true })
            {
                string label = (chinese ? "chinese" : "english") + (qol ? "-qol" : "");
                var target = new UnifiedTargetState { Chinese = chinese, KeyboardRemapping = qol, CityExport = qol };
                byte[] basis = Render(original, target);
                var catalog = chinese ? ExecutablePatchCatalog.ForChineseCompact() : ExecutablePatchCatalog.ForEngGog();
                if (a[0] == "export-old")
                {
                    var definition = catalog.Definitions.Single(d => d.Id == Id);
                    Require(definition.Ranges.Count == 1 && definition.Ranges[0].FileOffset == 0x11168E,
                        label + " previous actual catalog is the delivered save-only recipe");
                    byte[] legacy = Apply(basis, catalog, "enabled");
                    Put(output, label + "-legacy.bin", legacy);
                    Put(output, label + "-closed.bin", Apply(legacy, catalog, "original"));
                    continue;
                }
                byte[] old = File.ReadAllBytes(Path.Combine(a[1], label + "-legacy.bin"));
                byte[] oldClosed = File.ReadAllBytes(Path.Combine(a[1], label + "-closed.bin"));
                var seen = ExecutablePatchService.InspectBytes(old, catalog);
                Require(seen.SupportedVersion && seen.StateFor(Id) == ExecutablePatchState.Applied &&
                    seen.VariantFor(Id) == "enabled" && seen.RequiresByteLayoutUpgrade(Id), label + " exact old layout recognized with explicit upgrade metadata");
                CheckPending(seen, output, true, label + " old");
                Require(Apply(old, catalog, "original").SequenceEqual(oldClosed), label + " old direct close restores exact old close output");
                byte[] enabled = Apply(old, catalog, "enabled");
                var current = ExecutablePatchService.InspectBytes(enabled, catalog);
                Require(current.SupportedVersion && current.StateFor(Id) == ExecutablePatchState.Applied && !current.RequiresByteLayoutUpgrade(Id), label + " upgrade creates current layout");
                CheckPending(current, output, false, label + " current");
                Require(Apply(enabled, catalog, "enabled").SequenceEqual(enabled), label + " repeat enable is byte identical");
                Require(Apply(enabled, catalog, "original").SequenceEqual(oldClosed), label + " current close restores exact old close output");
                Require(Apply(basis, catalog, "enabled").SequenceEqual(enabled), label + " clean enable and legacy upgrade converge");
                Require(Get<bool>(Inspect(enabled), "Supported") && Get<bool>(Inspect(enabled), "KeyboardRemapping") == qol &&
                    Get<bool>(Inspect(enabled), "CityExport") == qol, label + " outer QOL flags retained");
                byte[] unrelated = ExecutablePatchService.CreateCombinedPlan(old, catalog,
                    new Dictionary<string,string> { { "map-desirability-maximum", "enabled" } }).OutputBytes;
                Require(ExecutablePatchService.InspectBytes(unrelated, catalog).StateFor(Id) == ExecutablePatchState.Applied,
                    label + " unrelated edit preserves accepted old enabled state");
                Put(output, label + "-enabled.bin", enabled); Put(output, label + "-disabled.bin", oldClosed);
                if (!qol)
                {
                    foreach (int offset in new[] { 0x111694, 0x11D418 })
                    {
                        byte[] bad = (byte[])enabled.Clone(); bad[offset] ^= 0x40;
                        RequireRejected(bad, catalog, label + " unknown hook bytes rejected at " + offset);
                    }
                    byte[] partial = (byte[])enabled.Clone(); Buffer.BlockCopy(old, 0x11D418, partial, 0x11D418, 6);
                    RequireRejected(partial, catalog, label + " partial new hook/payload layout rejected");
                    var coexist = ExecutablePatchService.CreateCombinedPlan(enabled, catalog,
                        new Dictionary<string,string> { { "sanctuary-no-prayer-interval", "enabled" }, { "enemy-invasion-frequency", "2" } }).OutputBytes;
                    Require(ExecutablePatchService.InspectBytes(coexist, catalog).StateFor(Id) == ExecutablePatchState.Applied,
                        label + " adjacent prayer and invasion code slots coexist");
                }
            }
            if (a[0] != "export-old")
            {
                byte[] english = File.ReadAllBytes(Path.Combine(output, "english-qol-enabled.bin"));
                var translated = new UnifiedTargetState { Chinese = true, Resolution = "1920x1080", Animation = true,
                    AnimationFreeze = true, EntityCapacity = true, CustomAdventure = true, KeyboardRemapping = true, CityExport = true };
                byte[] combined = Render(english, translated);
                Require(Get<bool>(Inspect(combined), "Supported") && Get<bool>(Inspect(combined), "EntityCapacity") &&
                    Get<bool>(Inspect(combined), "KeyboardRemapping"), "language display entity adventure rebuild preserves QOL");
                Require(ExecutablePatchService.InspectBytes(combined, ExecutablePatchCatalog.ForChineseCompact()).StateFor(Id) == ExecutablePatchState.Applied,
                    "language display entity adventure rebuild preserves pause");
                Put(output, "chinese-layered-enabled.bin", combined);
                ExecutableRegionRegistry.ValidateNoLocalizationOverlap();
                Require(true, "registered ranges do not overlap localization");
                var def = ExecutablePatchCatalog.ForEngGog().Definitions.Single(d => d.Id == Id);
                Require(def.Ranges.Count == 3 && def.Ranges.Any(r => r.FileOffset == 0x11D418 && r.Length == 6), "actual compiled recipe has old saved-game site plus new scenario hook and code slot");
                File.WriteAllText(Path.Combine(output, "pause-contract.json"), new JavaScriptSerializer().Serialize(new {
                    candidate_sha256 = hash, feature_id = Id,
                    families = new[] { ExecutablePatchCatalog.ForEngGog(), ExecutablePatchCatalog.ForChineseCompact() }.Select(c => new {
                        family = c.Family.ToString(), definition = c.Definitions.Single(d => d.Id == Id) }) }), new UTF8Encoding(false));
            }
        }
        catch (Exception e) { while(e is TargetInvocationException && e.InnerException != null)e=e.InnerException; error=e.ToString(); }
        File.WriteAllText(report, new JavaScriptSerializer().Serialize(new { passed = error == null, role = "adventure-pause-core", candidate_sha256 = hash,
            checks_count = Checks.Count, checks = Checks, exported_files = Files, error = error,
            scope = "Actual prior and current assembly recipes; strict recognition, upgrade, close, current/legacy combinations and QOL preservation. No game launched." }), new UTF8Encoding(false));
        Console.WriteLine((error == null ? "PASS" : "FAIL") + " adventure-pause-core " + Checks.Count);
        if(error != null)Console.Error.WriteLine(error); return error==null ? 0 : 1;
    }
    static void RequireRejected(byte[] bytes, ExecutablePatchCatalog catalog, string label)
    {
        var inspection = ExecutablePatchService.InspectBytes(bytes, catalog);
        bool rejected = false;
        try { Apply(bytes, catalog, "enabled"); } catch (InvalidDataException) { rejected = true; }
        Require((!inspection.SupportedVersion || (inspection.StateFor(Id) != ExecutablePatchState.Applied &&
            inspection.StateFor(Id) != ExecutablePatchState.Original)) && rejected, label);
    }
    static void CheckPending(ExecutablePatchInspection inspection, string directory, bool expected, string label)
    {
        var assembly = typeof(ZeusApplicationService).Assembly;
        Type pendingType = assembly.GetType("ZeusTweaker.UnifiedPendingChanges", true);
        Type presentation = assembly.GetType("ZeusTweaker.ExecutableFeatureUiPresentation", true);
        object pending = Activator.CreateInstance(pendingType, All, null, new object[] { new ZeusApplicationService(directory) }, null);
        pendingType.GetMethod("ObserveExecutable", All).Invoke(pending, new object[] { inspection });
        object definition = presentation.GetMethod("Find", All).Invoke(null, new object[] { Id });
        object intent = presentation.GetMethod("BuildIntent", All).Invoke(null, new object[] { definition, true, "enabled" });
        pendingType.GetMethod("StageExecutable", All).Invoke(pending, new object[] { intent });
        Require(Get<bool>(pending, "HasChanges") == expected, label + " same-value enabled stages only old-layout upgrade");
    }
    static byte[] Apply(byte[] b, ExecutablePatchCatalog c, string value) { return ExecutablePatchService.CreateCombinedPlan(b,c,new Dictionary<string,string>{{Id,value}}).OutputBytes; }
    static byte[] Render(byte[] b, UnifiedTargetState t) { return (byte[])Core.GetMethod("Render",All).Invoke(null,new object[]{b,t}); }
    static object Inspect(byte[] b) { return Core.GetMethod("Inspect",All).Invoke(null,new object[]{b}); }
    static T Get<T>(object o,string p) { return (T)o.GetType().GetProperty(p,All).GetValue(o,null); }
    static void Put(string root,string name,byte[] b) { File.WriteAllBytes(Path.Combine(root,name),b); Files.Add(new {name=name,bytes=b.Length,sha256=Hash(b)}); }
    static string Hash(byte[] b) { using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant(); }
    static void Require(bool v,string n) { Checks.Add(new{name=n,passed=v});if(!v)throw new InvalidOperationException(n); }
}
