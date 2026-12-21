using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

// argv: fixed-model-reference new-run-root report.json candidate-sha256
// Actual managed EXE/Model bytes in sparse isolated fixtures; no UI/game execution.
internal static class BeforeUseSnapshotProbe
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const string Manifest = ".zeus-mod-installer/before-use/manifest.json";
    private static readonly List<string> checks = new List<string>();
    private static readonly List<object> diagnostics = new List<object>();
    private static readonly FieldInfo snapshotFault = typeof(BeforeUseSnapshotService).GetField("FaultForTesting", All);
    private static readonly FieldInfo transactionFault = typeof(UnifiedInstallationTransaction).GetField("FaultForTesting", All);
    private static string source, run, identity;
    private static ModelValidationCapability capability;
    private static readonly Dictionary<string, byte[]> models = new Dictionary<string, byte[]>();
    private static byte[] plainExe, modifiedExe;

    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference new-root report candidate-sha");
            source = args[0]; run = args[1];
            identity = Hash(File.ReadAllBytes(typeof(BeforeUseSnapshotService).Assembly.Location));
            Check(identity == args[3], "actual candidate identity");
            if (Directory.Exists(run)) throw new IOException("Fixture directory must be new");
            Directory.CreateDirectory(run);
            object[] rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
            foreach (Dictionary<string, object> row in rows)
            {
                string path = (string)row["path"];
                if (!path.StartsWith("Model/", StringComparison.Ordinal) || path.Contains("..")) throw new InvalidDataException("Invalid model path");
                byte[] raw = File.ReadAllBytes(Path.Combine(source, path));
                Check(raw.Length == Convert.ToInt32(row["bytes"]) && Hash(raw) == (string)row["sha256"], "real input " + path);
                models.Add(path, raw);
            }
            plainExe = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false));
            modifiedExe = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, true));
            FullNoOp();
            SameNameProfile();
            PureModelAndRestore();
            MixedAndRollback();
            CaptureFailures();
            LegacyHistory();
        }
        catch (Exception failure)
        {
            while (failure is TargetInvocationException && failure.InnerException != null) failure = failure.InnerException;
            error = failure.ToString();
        }
        finally { snapshotFault.SetValue(null, null); transactionFault.SetValue(null, null); }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new {
            role = "before-use-snapshot", passed = error == null, candidate_sha256 = identity, checks_count = checks.Count,
            checks = checks, diagnostics = diagnostics, error = error, scope = "Real sparse managed inputs; complete first snapshot, read-only/no-op, prior edits, mixed/Model writes, immutable history, absent files, corruption/legacy missing history, CAS and rollback. No game/UI."
        }), new UTF8Encoding(false));
        Console.WriteLine((error == null ? "PASS" : "FAIL") + " before-use snapshot: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return error == null ? 0 : 1;
    }

    private static string Fixture(string name)
    {
        string root = Path.Combine(run, name); Directory.CreateDirectory(root);
        Put(root, "Zeus.exe", plainExe);
        foreach (var pair in models) Put(root, pair.Key, pair.Value);
        byte[] config = new byte[0x33c]; config[0] = 0x10; config[0x10] = 2; config[100] = 7;
        Put(root, "Zeus.inf", config);
        if (capability == null) capability = new ZeusApplicationService(root).LoadModelCapabilities().Capabilities
            .First(item => item.VerifiedValues.Any(value => value != item.BaselineValue));
        return root;
    }

    private static byte[] ChangedModel(string root)
    {
        var catalog = new ZeusApplicationService(root).LoadModelCapabilities();
        var service = new ModelEditService(root, catalog, capability.Id);
        ModelEditPlan plan = service.CreatePlan(capability.VerifiedValues.First(value => value != capability.BaselineValue));
        return (byte[])typeof(ModelEditPlan).GetProperty("OutputBytes", All).GetValue(plan, null);
    }
    private static GameFileTransactionResult ModelApply(string root, byte[] after)
    {
        return new GameFileTransaction(root, new PhysicalModelFileOperations(), new Stopped()).ApplyAtomically("snapshot-probe-edit",
            new[] { new GameFileChangeSnapshot(capability.ModelRelativePath, Read(root, capability.ModelRelativePath), after) });
    }

    private static void FullNoOp()
    {
        string root = Fixture("full-no-op");
        foreach (var pair in UnifiedPayload.Shared.Resources(false, null)) Put(root, pair.Key, pair.Value);
        var installer = new UnifiedInstallerService(root);
        UnifiedInstallPlan plan = installer.Preview(new UnifiedTargetState());
        Check(plan.CanApply && installer.Apply(plan).Succeeded && !File.Exists(Path.Combine(root, ".zeus-mod-installer/state.json")) &&
            !File.Exists(Path.Combine(root, Manifest)), "full original installation no-op writes neither state nor first snapshot");
        Check(ModelApply(root, ChangedModel(root)).Succeeded && new BeforeUseSnapshotService(root).Inspect().CanRestore,
            "actual edit after original no-op remains eligible for first snapshot");
    }

    private static void SameNameProfile()
    {
        string root = Fixture("same-name-profile");
        var profiles = new ZeusApplicationService(root).CreateUserProfileService(false, true);
        var applied = profiles.CaptureAppliedState("恢复本修改器管理的原版状态");
        var profile = new ZeusUserProfile(applied.Name, applied.GameEdition, applied.BaselineExecutableSha256,
            new[] { new ProfileModelValueIntent(capability.Id, capability.StableAddress, capability.Difficulty,
                capability.VerifiedValues.First(value => value != capability.BaselineValue)) }, null, null);
        ProfilePreparation prepared = profiles.ValidateAndPrepare(profile);
        Check(prepared.CanApplyAll && prepared.ApplyAll(new GameFileTransaction(root, new PhysicalModelFileOperations(), new Stopped())).Succeeded,
            "ordinary user profile can use the same display name as managed recovery");
        Check(new BeforeUseSnapshotService(root).Inspect().CanRestore &&
            Hash(Read(root, ".zeus-mod-installer/before-use/files/" + capability.ModelRelativePath)) == Hash(models[capability.ModelRelativePath]),
            "same-name profile still captures actual pre-use state through the normal transaction policy");
    }

    private static void PureModelAndRestore()
    {
        string root = Fixture("model"); string model = capability.ModelRelativePath;
        byte[] priorModifiedModel = ChangedModel(root);
        Put(root, model, priorModifiedModel); Put(root, "Zeus.exe", modifiedExe);
        File.SetAttributes(Path.Combine(root, model), FileAttributes.ReadOnly);
        var snapshots = new BeforeUseSnapshotService(root);
        Check(!snapshots.Inspect().CanRestore && !File.Exists(Path.Combine(root, Manifest)), "read-only inspection never captures history");
        Check(ModelApply(root, priorModifiedModel).Succeeded && !File.Exists(Path.Combine(root, Manifest)), "no-op does not capture history");
        Type scope = typeof(BeforeUseSnapshotService).Assembly.GetType("ZeusTweaker.BackgroundOperationScope", true);
        using ((IDisposable)scope.GetMethod("Enter", All).Invoke(null, new object[] { true, null, null }))
            Check(!ModelApply(root, models[model]).Succeeded, "read-only operation cannot create snapshot or write game bytes");
        Check(!File.Exists(Path.Combine(root, Manifest)) && Hash(Read(root, model)) == Hash(priorModifiedModel), "read-only rejection preserves all input bytes");
        Check(ModelApply(root, models[model]).Succeeded, "first pure Model edit commits after full snapshot");
        var available = snapshots.Inspect();
        Check(available.CanRestore && available.RecordedAtUtc.HasValue && available.Description.Contains("起始时间") && available.Description.Contains("旧版纯修改"), "first snapshot exposes time and historical limit");
        var manifest = Object(new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(Read(root, Manifest))));
        var files = Object(manifest["files"]);
        var expectedPaths = new HashSet<string>(new ZeusApplicationService(root).LoadModelFieldSchema().Entries.Select(entry => entry.ModelRelativePath), StringComparer.OrdinalIgnoreCase);
        foreach (bool chinese in new[] { false, true })
            foreach (string resolution in new string[] { null }.Concat(UnifiedPayload.Shared.Resolutions))
                expectedPaths.UnionWith(UnifiedPayload.Shared.ResourceReferences(chinese, resolution).Keys);
        expectedPaths.UnionWith(UnifiedPayload.Shared.DDrawReferences().Keys);
        expectedPaths.UnionWith(new[] { "Zeus.exe", "Zeus.inf" });
        Check(expectedPaths.SetEquals(files.Keys), "snapshot exactly covers all schema fields and every resource/component destination");
        Check(!files.ContainsKey("Model/monster_behavior_Normal.txt") &&
            Hash(Read(root, "Model/monster_behavior_Normal.txt")) == Hash(models["Model/monster_behavior_Normal.txt"]),
            "read-only monster reference is outside managed restoration paths and remains untouched");
        Check(!(bool)Object(files["ddraw.dll"])["exists"], "future component creation has explicit absent record");
        string originalManifest = Hash(Read(root, Manifest));
        Check(ModelApply(root, priorModifiedModel).Succeeded && Hash(Read(root, Manifest)) == originalManifest, "later modification never replaces first snapshot");
        Check(ModelApply(root, models[model]).Succeeded, "second Model change remains supported");
        UnifiedInstallPlan preview = snapshots.PreviewRestore();
        Check(preview.CanApply && preview.Conflicts.Count == 0 && preview.Changes.Count == 1, "recognized custom Model has one restoration change without external approval");
        Put(root, model, priorModifiedModel);
        Check(!snapshots.Apply(preview).Succeeded && Hash(Read(root, model)) == Hash(priorModifiedModel), "stale restoration input rejects by CAS");
        Put(root, model, models[model]);
        Check(snapshots.Apply(snapshots.PreviewRestore()).Succeeded && Hash(Read(root, model)) == Hash(priorModifiedModel) &&
            Hash(Read(root, "Zeus.exe")) == Hash(modifiedExe) && IsReadOnly(root, model), "restore returns original pre-existing edits and read-only attribute, not vanilla");
        string backup = ".zeus-mod-installer/before-use/files/" + model;
        byte[] valid = Read(root, backup), corrupt = (byte[])valid.Clone(); corrupt[0] ^= 1; Put(root, backup, corrupt);
        Check(snapshots.Inspect().CanRestore && !snapshots.PreviewRestore().CanApply, "light inspection avoids blob hashing; actual restore rejects equal-length corruption");
        Put(root, backup, valid); File.Delete(Path.Combine(root, backup));
        Check(!snapshots.Inspect().CanRestore && !snapshots.PreviewRestore().CanApply, "missing snapshot file disables restoration");
        Put(root, backup, valid);
        byte[] manifestBytes = Read(root, Manifest);
        var editedManifest = Object(new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(manifestBytes)));
        byte[] unknownExe = (byte[])modifiedExe.Clone(); unknownExe[0] ^= 1;
        Put(root, ".zeus-mod-installer/before-use/files/Zeus.exe", unknownExe);
        Object(Object(editedManifest["files"])["Zeus.exe"])["sha256"] = Hash(unknownExe);
        byte[] editedBytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(editedManifest));
        Put(root, Manifest, editedBytes); Put(root, ".zeus-mod-installer/before-use/manifest.sha256", Encoding.ASCII.GetBytes(Hash(editedBytes)));
        Check(!snapshots.PreviewRestore().CanApply, "self-consistent metadata cannot authorize unsupported snapshot EXE");
        var editedFiles = Object(editedManifest["files"]);
        editedFiles["ZEUS.EXE"] = editedFiles["Zeus.exe"]; editedFiles.Remove("Zeus.exe");
        editedBytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(editedManifest));
        Put(root, Manifest, editedBytes); Put(root, ".zeus-mod-installer/before-use/manifest.sha256", Encoding.ASCII.GetBytes(Hash(editedBytes)));
        Check(!snapshots.PreviewRestore().CanApply, "manifest path casing cannot bypass strict EXE identity check");
        Put(root, ".zeus-mod-installer/before-use/files/Zeus.exe", modifiedExe);
        Object(editedFiles["ZEUS.EXE"])["sha256"] = Hash(modifiedExe);
        editedFiles["ZEUS.INF"] = editedFiles["Zeus.inf"]; editedFiles.Remove("Zeus.inf");
        Object(editedFiles["ZEUS.INF"])["restore_scope"] = "whole-file";
        editedBytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(editedManifest));
        Put(root, Manifest, editedBytes); Put(root, ".zeus-mod-installer/before-use/manifest.sha256", Encoding.ASCII.GetBytes(Hash(editedBytes)));
        Check(!snapshots.PreviewRestore().CanApply, "manifest path casing cannot broaden configuration restoration scope");
    }

    private static void MixedAndRollback()
    {
        string root = Fixture("mixed"); string model = capability.ModelRelativePath;
        byte[] targetConfig = Read(root, "Zeus.inf"); targetConfig[0x10] = 3;
        var outputs = new Dictionary<string, byte[]> { { "Zeus.exe", modifiedExe }, { model, ChangedModel(root) },
            { "ddraw.dll", UnifiedPayload.Shared.DDrawFiles()["ddraw.dll"] }, { "Zeus.inf", targetConfig } };
        UnifiedInstallPlan plan = MixedPlan(root, outputs);
        UnifiedOperationResult applied = new UnifiedInstallerService(root).Apply(plan);
        diagnostics.Add(new { operation = "mixed-first-write", plan_root = Get(plan, "Root"), normalized_root = Path.GetFullPath(root),
            can_apply = plan.CanApply, errors = Get(plan, "Errors"), conflicts = plan.Conflicts, succeeded = applied.Succeeded, message = applied.Message });
        Check(applied.Succeeded, "mixed EXE Model component and resolution commit through one installation plan: " + applied.Message);
        var snapshots = new BeforeUseSnapshotService(root);
        Check(snapshots.Inspect().CanRestore, "mixed first write creates complete backup");
        string manifest = Hash(Read(root, Manifest));
        byte[] currentConfig = Read(root, "Zeus.inf"); currentConfig[100] = 22; Put(root, "Zeus.inf", currentConfig);
        const string statePath = ".zeus-mod-installer/state.json";
        byte[] state = Encoding.UTF8.GetBytes("{\"version\":1}"); Put(root, statePath, state);
        snapshotFault.SetValue(null, (Action<string, string>)delegate(string stage, string path) {
            if (stage == "restore_state_read") Put(root, statePath, Encoding.UTF8.GetBytes("invalid concurrent state"));
        });
        UnifiedInstallPlan raced;
        try { raced = snapshots.PreviewRestore(); }
        finally { snapshotFault.SetValue(null, null); }
        Check(raced.CanApply && !snapshots.Apply(raced).Succeeded,
            "preview parses captured metadata bytes once and CAS rejects later state mutation");
        Put(root, statePath, state);
        UnifiedInstallPlan restore = snapshots.PreviewRestore();
        Check(restore.CanApply && restore.Conflicts.Count == 0 && restore.Changes.Count == 4, "recognized mixed outputs restore without extra per-file approval");
        string before = LiveHash(root);
        bool injected = false;
        transactionFault.SetValue(null, (Action<string, string>)delegate(string stage, string path) {
            if (stage == "after_write" && !injected) { injected = true; throw new IOException("injected restore failure"); }
        });
        try { Check(!snapshots.Apply(restore).Succeeded, "restoration write failure is reported"); }
        finally { transactionFault.SetValue(null, null); }
        Check(injected && LiveHash(root) == before && Hash(Read(root, Manifest)) == manifest && !UnifiedInstallationTransaction.NeedsRecovery(root),
            "failed restoration rolls all live paths back in the same transaction and retains first history");
        Check(snapshots.Apply(snapshots.PreviewRestore()).Succeeded && !File.Exists(Path.Combine(root, "ddraw.dll")), "restore removes component absent at first use");
        Check(Read(root, "Zeus.inf")[0x10] == 2 && Read(root, "Zeus.inf")[100] == 22, "configuration restores resolution field only and keeps later preferences");
        Check(Hash(Read(root, "Zeus.exe")) == Hash(plainExe) && Hash(Read(root, model)) == Hash(models[model]), "mixed restore returns snapshot bytes for EXE and Model");
        Put(root, model, models[model].Concat(new byte[] { 13, 10, 35 }).ToArray());
        UnifiedInstallPlan unknown = snapshots.PreviewRestore();
        Check(!unknown.CanApply && unknown.Conflicts.Contains(model), "unknown external Model content requires exact path approval");
        Check(snapshots.Apply(snapshots.PreviewRestore(new[] { model })).Succeeded, "explicit approval restores proven snapshot with CAS");
    }

    private static void CaptureFailures()
    {
        string root = Fixture("capture-failure"); string model = capability.ModelRelativePath;
        byte[] target = ChangedModel(root); string before = LiveHash(root);
        snapshotFault.SetValue(null, (Action<string, string>)delegate(string stage, string path) {
            if (stage == "snapshot_ready") throw new IOException("injected snapshot publish failure");
        });
        try { Check(!ModelApply(root, target).Succeeded, "snapshot write/publish failure rejects modification"); }
        finally { snapshotFault.SetValue(null, null); }
        Check(LiveHash(root) == before && !File.Exists(Path.Combine(root, Manifest)) && !new BeforeUseSnapshotService(root).Inspect().CanRestore,
            "incomplete snapshot is not usable and no game bytes are written");
        snapshotFault.SetValue(null, (Action<string, string>)delegate(string stage, string path) {
            if (stage == "snapshot_ready")
                foreach (string temporary in Directory.GetDirectories(Path.Combine(root, ".zeus-mod-installer"), "before-use-staging-*"))
                {
                    string saved = Path.Combine(temporary, "files/" + model);
                    if (File.Exists(saved)) File.Delete(saved);
                }
        });
        try { Check(!ModelApply(root, target).Succeeded && !File.Exists(Path.Combine(root, Manifest)), "missing staged file cannot be published as complete snapshot"); }
        finally { snapshotFault.SetValue(null, null); }
        string other = models.Keys.First(path => path != model);
        snapshotFault.SetValue(null, (Action<string, string>)delegate(string stage, string path) {
            if (stage == "snapshot_ready") Put(root, other, models[other].Concat(new byte[] { 35 }).ToArray());
        });
        try { Check(!ModelApply(root, target).Succeeded, "changing an untouched managed file during capture rejects entire snapshot"); }
        finally { snapshotFault.SetValue(null, null); }
        Check(Hash(Read(root, model)) == Hash(models[model]) && !File.Exists(Path.Combine(root, Manifest)), "capture consistency rejection prevents target write and completed marker");
        Put(root, other, models[other]);
        Check(ModelApply(root, target).Succeeded && new BeforeUseSnapshotService(root).Inspect().CanRestore, "safe retry starts a new complete snapshot rather than reusing partial files");
    }

    private static void LegacyHistory()
    {
        foreach (string marker in new[] { "state.json", "initial-backup.json", "transactions/" + new string('a', 32) + "/unrecorded.txt" })
        {
            string root = Fixture("legacy-" + marker.Split('/')[0]);
            Put(root, ".zeus-mod-installer/" + marker, Encoding.UTF8.GetBytes(marker == "state.json" ? "{\"version\":1}" : "{}"));
            byte[] old = Read(root, ".zeus-mod-installer/" + marker);
            Check(ModelApply(root, ChangedModel(root)).Succeeded && !File.Exists(Path.Combine(root, Manifest)), "existing legacy marker never establishes first history: " + marker);
            Check(!new BeforeUseSnapshotService(root).Inspect().CanRestore && Hash(old) == Hash(Read(root, ".zeus-mod-installer/" + marker)),
                "legacy history absence is explicit and old bytes retained: " + marker);
        }
    }

    private static UnifiedInstallPlan MixedPlan(string root, IDictionary<string, byte[]> outputs)
    {
        var plan = new UnifiedInstallPlan(); Set(plan, "Root", Path.GetFullPath(root)); Set(plan, "Operation", "snapshot-probe-mixed");
        typeof(UnifiedInstallPlan).GetProperty("CanApply").SetValue(plan, true, null);
        IDictionary files = (IDictionary)Get(plan, "Files"), captured = (IDictionary)Get(plan, "Captured");
        Assembly assembly = typeof(UnifiedInstallPlan).Assembly;
        foreach (var pair in outputs)
        {
            byte[] before = File.Exists(Path.Combine(root, pair.Key)) ? Read(root, pair.Key) : null;
            object transition = Activator.CreateInstance(assembly.GetType("ZeusTweaker.UnifiedFileTransition", true), true);
            Set(transition, "Path", pair.Key); Set(transition, "Before", before); Set(transition, "After", pair.Value);
            Set(transition, "BeforeReadOnly", false); Set(transition, "AfterReadOnly", false); Set(transition, "Category", pair.Key == capability.ModelRelativePath ? "modification" : "exe");
            files.Add(pair.Key, transition);
            object input = Activator.CreateInstance(assembly.GetType("ZeusTweaker.UnifiedCapturedFile", true), true);
            Set(input, "Hash", before == null ? null : Hash(before)); Set(input, "Length", before == null ? 0 : before.Length); Set(input, "ReadOnly", false);
            captured.Add(pair.Key, input);
        }
        return plan;
    }
    private static string LiveHash(string root)
    {
        var paths = models.Keys.Concat(new[] { "Zeus.exe", "Zeus.inf", "ddraw.dll" }).OrderBy(path => path);
        return String.Join("|", paths.Select(path => path + ":" + (File.Exists(Path.Combine(root, path)) ? Hash(Read(root, path)) + ":" + IsReadOnly(root, path) : "absent")));
    }
    private sealed class Stopped : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private static Dictionary<string, object> Object(object value) { return (Dictionary<string, object>)value; }
    private static object Get(object value, string name) { return value.GetType().GetField(name, All).GetValue(value); }
    private static void Set(object value, string name, object data) { value.GetType().GetField(name, All).SetValue(value, data); }
    private static byte[] Read(string root, string path) { return File.ReadAllBytes(Path.Combine(root, path)); }
    private static string Hash(byte[] value) { return ModelEditService.Sha256(value); }
    private static bool IsReadOnly(string root, string path) { return (File.GetAttributes(Path.Combine(root, path)) & FileAttributes.ReadOnly) != 0; }
    private static void Put(string root, string path, byte[] bytes)
    {
        string full = Path.Combine(root, path); Directory.CreateDirectory(Path.GetDirectoryName(full));
        bool readOnly = File.Exists(full) && IsReadOnly(root, path);
        if (readOnly) File.SetAttributes(full, File.GetAttributes(full) & ~FileAttributes.ReadOnly);
        File.WriteAllBytes(full, bytes);
        if (readOnly) File.SetAttributes(full, File.GetAttributes(full) | FileAttributes.ReadOnly);
    }
    private static void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); checks.Add(name); }
}
