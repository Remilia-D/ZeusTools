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

// Compile against the candidate DLL. No game or visible UI is used.
// args: hash-bound-model-reference NEW-isolated-root report.json expected-dll-sha256
internal static class UnifiedPendingProbe
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly List<string> checks = new List<string>();
    private static readonly Assembly product = typeof(ZeusApplicationService).Assembly;
    private static FieldInfo fault;
    private static string candidateHash;
    private static int Main(string[] args)
    {
        string failure = null;
        try
        {
            if (args.Length != 4 || Directory.Exists(args[1])) throw new ArgumentException("model-reference NEW-root report.json dll-sha256");
            candidateHash = Hash(File.ReadAllBytes(product.Location));
            Check(candidateHash == args[3], "actual candidate SHA matches run input");
            Directory.CreateDirectory(args[1]);
            fault = typeof(UnifiedInstallationTransaction).GetField("FaultForTesting", BindingFlags.Static | BindingFlags.NonPublic);
            Mixed(CreateFixture(args[0], Path.Combine(args[1], "mixed")));
            Staging(CreateFixture(args[0], Path.Combine(args[1], "staging")));
        }
        catch (Exception error) { failure = Unwrap(error).ToString(); }
        finally { if (fault != null) fault.SetValue(null, null); }
        if (args.Length > 2) File.WriteAllText(args[2], new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(new
        { passed = failure == null, candidate_sha256 = candidateHash, checks = checks, error = failure,
          scope = "Sparse fixed EXE, Model and installer resources only; no full game copy, launch or visible UI" }), new UTF8Encoding(false));
        if (failure != null) { Console.Error.WriteLine(failure); return 1; }
        Console.WriteLine("PASS " + checks.Count + " unified pending assertions"); return 0;
    }
    private static string CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        object[] rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> row in rows)
        {
            string path = (string)row["path"];
            if (!path.StartsWith("Model/", StringComparison.Ordinal) || path.Contains("..")) throw new InvalidDataException("fixture path");
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, path));
            if (Hash(bytes) != (string)row["sha256"] || bytes.Length != Convert.ToInt32(row["bytes"])) throw new InvalidDataException(path);
            Put(root, path, bytes);
        }
        foreach (var resource in UnifiedPayload.Shared.Resources(false, null)) Put(root, resource.Key, resource.Value);
        Put(root, "Zeus.exe", UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
        return root;
    }
    private static void Mixed(string root)
    {
        var app = new ZeusApplicationService(root);
        object pending = Get(app, "PendingChanges"); Call(pending, "RefreshObservedState");
        var model = app.CreateModelBatchEditor(app.LoadModelCapabilities(), app.LoadModelFieldSchema());
        var capability = model.Capabilities.First(item => item.IsValueAllowed(item.BaselineValue + 1));
        string before = ContentHash(root), originalExe = Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe")));
        model.SetValue(capability.Id, capability.BaselineValue + 1);
        Call(pending, "StageInstallationField", "Chinese", true); StageExe(pending, "sanctuary-count", true);
        Check(ContentHash(root) == before, "mixed staging changes no game or metadata bytes");
        object plan = Call(pending, "Preview", (object)null);
        Check((bool)Get(plan, "CanApply"), "mixed installation, Model and EXE preview applies: " + Get(plan, "Description"));
        Check(ContentHash(root) == before, "mixed preview is read-only");
        int prepared = 0, writes = 0;
        fault.SetValue(null, new Action<string, string>((name, path) => { if (name == "journal_prepared") prepared++; if (name == "after_write" && writes++ == 0) throw new IOException("injected mixed failure"); }));
        var failed = (UnifiedOperationResult)Call(pending, "Apply", plan); fault.SetValue(null, null);
        Check(!failed.Succeeded && prepared == 1 && ContentHash(root) == before && (bool)Get(pending, "HasChanges"), "one mixed journal rolls back all files and preserves targets on failure");
        plan = Call(pending, "Preview", (object)null); prepared = 0; int exeWrites = 0;
        fault.SetValue(null, new Action<string, string>((name, path) => { if (name == "journal_prepared") prepared++; if (name == "after_write" && path == "Zeus.exe") exeWrites++; }));
        var success = (UnifiedOperationResult)Call(pending, "Apply", plan); fault.SetValue(null, null);
        Check(success.Succeeded && prepared == 1 && exeWrites == 1 && !(bool)Get(pending, "HasChanges"), "mixed success commits one journal and one final EXE write, then clears targets");
        var manifest = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(root, ".zeus-mod-installer/initial-backup.json")));
        var snapshots = (Dictionary<string, object>)manifest["files"];
        Check(!snapshots.ContainsKey(capability.ModelRelativePath) &&
            (string)((Dictionary<string, object>)snapshots["Zeus.exe"])["sha256"] == originalExe,
            "first installation snapshot excludes edited numeric Model file and captures pre-transaction EXE (localized event text remains installer-owned)");
        var installer = new UnifiedInstallerService(root);
        var installed = installer.Inspect();
        Check(installed.Supported && installed.State.Chinese, "composed EXE metadata is accepted by installation inspection");
        string modelHash = Hash(File.ReadAllBytes(Path.Combine(root, capability.ModelRelativePath)));
        var restore = installer.PreviewRestoreInitial();
        Check(restore.CanApply && installer.Apply(restore).Succeeded && Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == originalExe &&
            Hash(File.ReadAllBytes(Path.Combine(root, capability.ModelRelativePath))) == modelHash,
            "initial installation restore restores pre-operation EXE and keeps independently modified Model");
    }
    private static void Staging(string root)
    {
        var app = new ZeusApplicationService(root); object pending = Get(app, "PendingChanges"); Call(pending, "RefreshObservedState");
        var model = app.CreateModelBatchEditor(app.LoadModelCapabilities(), app.LoadModelFieldSchema());
        var capability = model.Capabilities.First(item => item.IsValueAllowed(item.BaselineValue + 1) && item.IsValueAllowed(item.BaselineValue + 2));
        string unchanged = ContentHash(root);
        object noChanges = Call(pending, "Preview", (object)null);
        Check(!(bool)Get(noChanges, "CanApply") && Hash((byte[])Call(pending, "GetExecutableOutput", noChanges)) == Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))), "no-change checked plan exports recognized current EXE without enabling Apply");
        ExportCheckedPlan(app, pending, noChanges, unchanged);
        model.SetValue(capability.Id, capability.BaselineValue + 1);
        var profile = new ZeusUserProfile("pending conflict", "ENG GOG", ExecutablePatchCatalog.EngGogBaselineSha256,
            new[] { new ProfileModelValueIntent(capability.Id, capability.StableAddress, capability.Difficulty, capability.BaselineValue + 2) }, new ProfileExecutableIntent[0], null);
        object candidate = Call(pending, "PrepareProfile", profile);
        Check((bool)Get(candidate, "CanStage") && ((IEnumerable)Get(candidate, "Rows")).Cast<object>().Any(item => (bool)Get(item, "IsConflict")), "profile preparation identifies individual existing-target conflict");
        Call(pending, "StageProfile", candidate, new string[0]);
        Check(model.ReadCurrent().Single(item => item.CapabilityId == capability.Id).ProposedValue == capability.BaselineValue + 1, "profile default keeps existing conflicting target");
        candidate = Call(pending, "PrepareProfile", profile);
        Call(pending, "StageProfile", candidate, new[] { "model:" + capability.Id });
        Check(model.ReadCurrent().Single(item => item.CapabilityId == capability.Id).ProposedValue == capability.BaselineValue + 2 && ContentHash(root) == unchanged, "explicit profile conflict replacement stages without writing");
        model.SetValue(capability.Id, capability.BaselineValue);
        Check(!(bool)Get(pending, "HasChanges"), "choosing actual Model value removes pending target");
        var housingProfile = new ZeusUserProfile("housing profile", "ENG GOG", ExecutablePatchCatalog.EngGogBaselineSha256,
            new ProfileModelValueIntent[0], new[] { new ProfileExecutableIntent("housing-supply-food", true) }, null);
        candidate = Call(pending, "PrepareProfile", housingProfile);
        Call(pending, "StageProfile", candidate, new string[0]);
        StageExe(pending, "housing-supply-food", false);
        Check(!(bool)Get(pending, "HasChanges") && !(bool)Get(Call(pending, "Preview", (object)null), "CanApply"),
            "profile-enabled dependent feature returned to actual original clears all pending, with no inferred component residue");
        StageExe(pending, "housing-supply-food", true);
        var unrelated = new ZeusUserProfile("unrelated sanctuary", "ENG GOG", ExecutablePatchCatalog.EngGogBaselineSha256,
            new ProfileModelValueIntent[0], new[] { new ProfileExecutableIntent("sanctuary-count", true) }, null);
        candidate = Call(pending, "PrepareProfile", unrelated);
        Check((bool)Get(candidate, "CanStage") && ((IEnumerable)Get(candidate, "Rows")).Cast<object>().All(item => !((string)Get(item, "Key")).Contains("component")), "unrelated profile differences exclude inferred hidden components");
        Call(pending, "StageProfile", candidate, new string[0]);
        Check((bool)Get(Call(pending, "Preview", (object)null), "CanApply") && (bool)Call(pending, "IsFeaturePending", "housing-supply-food"), "unrelated profile keeps pending dependent feature and recomputes shared component in final preview");
        Call(pending, "DiscardAll");
        model.SetValue(capability.Id, capability.BaselineValue + 1); StageExe(pending, "sanctuary-count", true);
        object plan = Call(pending, "Preview", (object)null);
        byte[] modelBytes = File.ReadAllBytes(Path.Combine(root, capability.ModelRelativePath));
        byte[] external = (byte[])modelBytes.Clone(); external[external.Length - 1] ^= 1; Put(root, capability.ModelRelativePath, external);
        var stale = (UnifiedOperationResult)Call(pending, "Apply", plan);
        Check(!stale.Succeeded && Hash(File.ReadAllBytes(Path.Combine(root, capability.ModelRelativePath))) == Hash(external), "external Model changes reject combined apply without overwriting external input");
        Put(root, capability.ModelRelativePath, modelBytes); plan = Call(pending, "Preview", (object)null);
        var committed = (UnifiedOperationResult)Call(pending, "Apply", plan);
        Check(committed.Succeeded && !File.Exists(Path.Combine(root, ".zeus-mod-installer/initial-backup.json")) && !File.Exists(Path.Combine(root, ".zeus-mod-installer/state.json")), "gameplay-only transaction creates no installation management or initial backup");
        Call(pending, "RefreshObservedState"); model.SetValue(capability.Id, capability.BaselineValue + 2);
        object notificationPlan = Call(pending, "Preview", (object)null);
        EventInfo changed = pending.GetType().GetEvent("Changed", Any);
        EventHandler notificationFailure = delegate { throw new InvalidOperationException("injected committed notification failure"); };
        changed.GetAddMethod(true).Invoke(pending, new object[] { notificationFailure });
        UnifiedOperationResult notificationResult;
        try { notificationResult = (UnifiedOperationResult)Call(pending, "Apply", notificationPlan); }
        finally { changed.GetRemoveMethod(true).Invoke(pending, new object[] { notificationFailure }); }
        Check(notificationResult.Succeeded && notificationResult.Message.Contains("已提交") && !(bool)Get(pending, "HasChanges"),
            "committed notification failure remains successful and prevents duplicate submission");
        WalkerRoundTrips(app, pending, model);
        model.ReadCurrent(); model.SetValue(capability.Id, capability.BaselineValue);
        byte[] validExe = File.ReadAllBytes(Path.Combine(root, "Zeus.exe")); byte[] unknown = (byte[])validExe.Clone(); unknown[0] ^= 1; Put(root, "Zeus.exe", unknown);
        bool refused = false; try { app.InspectVersionIdentity(); } catch { refused = true; }
        Check(refused && (bool)Get(pending, "HasChanges") && !(bool)Get(Call(pending, "Preview", (object)null), "CanApply"), "identity change keeps pending targets and blocks stale binding");
        Put(root, "Zeus.exe", validExe); Call(pending, "DiscardAll");
    }
    private static void ExportCheckedPlan(ZeusApplicationService app, object pending, object plan, string unchanged)
    {
        MethodInfo write = product.GetType("ZeusTweaker.UnifiedExecutableExport", true).GetMethod("Write", BindingFlags.Static | BindingFlags.NonPublic);
        string destination = Path.Combine(Path.GetDirectoryName(app.TargetDirectory), "export-check", "Zeus.exe");
        write.Invoke(null, new object[] { app, pending, plan, destination });
        string outputHash = Hash(File.ReadAllBytes(destination));
        var manifest = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(Path.GetDirectoryName(destination), "ZeusTools-exe-export-manifest.json")));
        Check(outputHash == (string)manifest["output_sha256"] && outputHash == Hash((byte[])Call(pending, "GetExecutableOutput", plan)) && ContentHash(app.TargetDirectory) == unchanged,
            "actual EXE export writes checked output and hash manifest outside game without changing game bytes");
        bool duplicate = false, gamePath = false;
        try { write.Invoke(null, new object[] { app, pending, plan, destination }); } catch (TargetInvocationException) { duplicate = true; }
        try { write.Invoke(null, new object[] { app, pending, plan, Path.Combine(app.TargetDirectory, "exported.exe") }); } catch (TargetInvocationException) { gamePath = true; }
        Check(duplicate && Hash(File.ReadAllBytes(destination)) == outputHash && gamePath && !File.Exists(Path.Combine(app.TargetDirectory, "exported.exe")) && ContentHash(app.TargetDirectory) == unchanged,
            "actual EXE export refuses duplicate destination and source game directory without overwriting either");
    }

    private static void WalkerRoundTrips(ZeusApplicationService app, object pending, ModelEditBatchService model)
    {
        object[] options = ((IEnumerable)product.GetType("ZeusTweaker.WalkerSpeedPatchCatalog", true).GetField("Options", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)).Cast<object>().ToArray();
        var capability = model.Capabilities.First(item => item.Section == "ALL FIGURES" && item.Field == "Speed" && item.OccurrenceIndex == 0 &&
            item.IsValueAllowed(item.BaselineValue + 1) && item.IsValueAllowed(item.BaselineValue + 2) && options.Any(option => (string)Get(option, "NativeName") == item.ObjectName));
        string optionId = (string)Get(options.First(option => (string)Get(option, "NativeName") == capability.ObjectName), "Id");
        model.SetValue(capability.Id, capability.BaselineValue + 1);
        Check(((UnifiedOperationResult)Call(pending, "Apply", Call(pending, "Preview", (object)null))).Succeeded,
            "walker fixture applies legal custom Speed while walker EXE remains original");
        Call(pending, "RefreshObservedState");
        string before = ContentHash(app.TargetDirectory);
        StageExe(pending, optionId, false);
        Check(((IDictionary<string, int>)Get(model, "DraftValues"))[capability.Id] == capability.BaselineValue,
            "original walker close stages the derived baseline cleanup");
        StageExe(pending, optionId, true);
        object originalRoundTrip = Call(pending, "Preview", (object)null);
        Check(!((IDictionary<string, int>)Get(model, "DraftValues")).ContainsKey(capability.Id) &&
            ((IEnumerable)Get(originalRoundTrip, "ChangedFiles")).Cast<string>().All(path => path == "Zeus.exe") && ContentHash(app.TargetDirectory) == before,
            "original EXE with applied custom Speed close then enable withdraws derived Model cleanup, leaving only EXE target");
        Check(((UnifiedOperationResult)Call(pending, "Apply", originalRoundTrip)).Succeeded,
            "walker enabled fixture commits without resetting applied custom Speed");
        Call(pending, "RefreshObservedState"); before = ContentHash(app.TargetDirectory);
        StageExe(pending, optionId, false); StageExe(pending, optionId, true);
        Check(!(bool)Get(pending, "HasChanges") && ((IDictionary<string, int>)Get(model, "DraftValues")).Count == 0 &&
            !(bool)Get(Call(pending, "Preview", (object)null), "CanApply") && ContentHash(app.TargetDirectory) == before,
            "already enabled walker with applied custom Speed close then enable returns to no pending targets and no writes");
        model.SetValue(capability.Id, capability.BaselineValue + 2);
        StageExe(pending, optionId, false); StageExe(pending, optionId, true);
        Check(((IDictionary<string, int>)Get(model, "DraftValues"))[capability.Id] == capability.BaselineValue + 2 && ContentHash(app.TargetDirectory) == before,
            "walker reopen restores the pre-close manual Model draft");
        Call(pending, "DiscardAll");
        StageExe(pending, optionId, false);
        model.SetValue(capability.Id, capability.BaselineValue); // Same value is an explicit manual choice.
        StageExe(pending, optionId, true);
        Check(((IDictionary<string, int>)Get(model, "DraftValues"))[capability.Id] == capability.BaselineValue && ContentHash(app.TargetDirectory) == before,
            "walker reopen preserves a manual same-value edit made after derived closure");
        Call(pending, "DiscardAll");
    }

    private static void StageExe(object pending, string id, bool enabled)
    {
        Type presentation = product.GetType("ZeusTweaker.ExecutableFeatureUiPresentation", true);
        object definition = presentation.GetMethod("Find", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { id });
        object intent = presentation.GetMethod("BuildIntent", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { definition, enabled, null });
        Call(pending, "StageExecutable", intent);
    }
    private static object Get(object value, string name) { return value.GetType().GetProperty(name, Any).GetValue(value, null); }
    private static object Call(object value, string name, params object[] args)
    { return value.GetType().GetMethods(Any).Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(value, args); }
    private static void Put(string root, string path, byte[] value) { string full = Path.Combine(root, path); Directory.CreateDirectory(Path.GetDirectoryName(full)); File.WriteAllBytes(full, value); }
    private static string ContentHash(string root)
    {
        return Hash(Encoding.UTF8.GetBytes(String.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => !path.Contains(".zeus-mod-installer") && !path.EndsWith(".zeus-tools.transaction.lock", StringComparison.Ordinal))
            .OrderBy(path => path, StringComparer.Ordinal).Select(path => path.Substring(root.Length) + ":" + Hash(File.ReadAllBytes(path))).ToArray())));
    }
    private static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks.Add(message); }
    private static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
}
