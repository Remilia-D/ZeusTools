using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

internal static class UnifiedInstallerProbe
{
    private static readonly List<string> checks = new List<string>();
    private static string fixtureRoot;
    private static FieldInfo fault;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2) throw new ArgumentException("arguments: isolated-fixture-directory report.json");
            fixtureRoot = Path.GetFullPath(args[0]);
            if (Directory.Exists(fixtureRoot)) throw new IOException("Probe requires a new isolated directory.");
            Directory.CreateDirectory(fixtureRoot);
            fault = typeof(UnifiedInstallationTransaction).GetField("FaultForTesting", BindingFlags.Static | BindingFlags.NonPublic);
            if (fault == null) throw new MissingFieldException("FaultForTesting");
            ExistingTransactions();
            LegacyJournals();
            LongPathPreflight();
            InstallerRoundTrip();
            WriteReport(args[1], true, null);
            Console.WriteLine("PASS " + checks.Count + " unified installer and transaction assertions; game not launched.");
            return 0;
        }
        catch (Exception error)
        {
            if (fault != null) fault.SetValue(null, null);
            if (args.Length > 1) WriteReport(args[1], false, error.ToString());
            Console.Error.WriteLine(error); return 1;
        }
    }

    private static void ExistingTransactions()
    {
        string root = NewDirectory("modifier-success");
        Put(root, "Model/a.txt", new byte[] { 1 }); Put(root, "Model/b.txt", new byte[] { 2 });
        File.SetAttributes(Path.Combine(root, "Model/a.txt"), FileAttributes.ReadOnly);
        GameFileChangeSnapshot[] changes = Pair();
        GameFileTransactionResult result = Transaction(root).ApplyAtomically("modifier", changes);
        Check(result.Succeeded && Get(root, "Model/a.txt")[0] == 11 && Get(root, "Model/b.txt")[0] == 12, "modifier two-file commit");
        Check((File.GetAttributes(Path.Combine(root, "Model/a.txt")) & FileAttributes.ReadOnly) != 0, "modifier preserves read-only flag");
        Check(!File.Exists(Path.Combine(root, ".zeus-mod-installer/initial-backup.json")) && !UnifiedInstallationTransaction.NeedsRecovery(root), "modifier creates no initial backup and leaves no pending history");
        string tx = Path.Combine(root, ".zeus-mod-installer/transactions");
        Check(!Directory.Exists(tx) || Directory.GetDirectories(tx).Length == 0, "modifier transient snapshots removed after success");

        root = NewDirectory("modifier-failure");
        Put(root, "Model/a.txt", new byte[] { 1 }); Put(root, "Model/b.txt", new byte[] { 2 });
        int triggered = 0;
        fault.SetValue(null, new Action<string, string>((name, path) => { if (name == "after_write" && triggered++ == 0) throw new IOException("injected after-write"); }));
        result = Transaction(root).ApplyAtomically("failure", Pair());
        fault.SetValue(null, null);
        Check(!result.Succeeded && result.TargetMatchesExpectedState && Get(root, "Model/a.txt")[0] == 1 && Get(root, "Model/b.txt")[0] == 2, "modifier failure restores full input");
        Check(!UnifiedInstallationTransaction.NeedsRecovery(root), "modifier failed transaction leaves no pending state after successful rollback");

        root = NewDirectory("modifier-readonly-failure");
        Put(root, "Model/a.txt", new byte[] { 1 }); Put(root, "Model/b.txt", new byte[] { 2 });
        File.SetAttributes(Path.Combine(root, "Model/a.txt"), FileAttributes.ReadOnly);
        triggered = 0;
        fault.SetValue(null, new Action<string, string>((name, path) => { if (name == "readonly_cleared" && triggered++ == 0) throw new IOException("injected readonly clear"); }));
        result = Transaction(root).ApplyAtomically("readonly", Pair());
        fault.SetValue(null, null);
        Check(!result.Succeeded && result.TargetMatchesExpectedState && (File.GetAttributes(Path.Combine(root, "Model/a.txt")) & FileAttributes.ReadOnly) != 0, "failure immediately after read-only clear restores attributes");

        root = NewDirectory("modifier-stale");
        Put(root, "Model/a.txt", new byte[] { 99 }); Put(root, "Model/b.txt", new byte[] { 2 });
        result = Transaction(root).ApplyAtomically("stale", Pair());
        Check(!result.Succeeded && Get(root, "Model/a.txt")[0] == 99 && Get(root, "Model/b.txt")[0] == 2, "stale modifier plan preserves unknown external bytes");

        root = NewDirectory("modifier-adapter-failure");
        Put(root, "Model/a.txt", new byte[] { 1 }); Put(root, "Model/b.txt", new byte[] { 2 });
        FaultingFileOperations adapter = new FaultingFileOperations();
        result = new GameFileTransaction(root, adapter, new NotRunning()).ApplyAtomically("adapter", Pair());
        Check(!result.Succeeded && result.TargetMatchesExpectedState && adapter.Replacements >= 3 && Get(root, "Model/a.txt")[0] == 1 && Get(root, "Model/b.txt")[0] == 2, "file adapter used consistently for staging CAS and rollback");

        root = NewDirectory("modifier-external-during-failure");
        Put(root, "Model/a.txt", new byte[] { 1 }); Put(root, "Model/b.txt", new byte[] { 2 });
        triggered = 0;
        string externalRoot = root;
        fault.SetValue(null, new Action<string, string>((name, path) => { if (name == "after_write" && triggered++ == 0) { Put(externalRoot, "Model/b.txt", new byte[] { 99 }); throw new IOException("injected external second file"); } }));
        result = Transaction(root).ApplyAtomically("external", Pair());
        fault.SetValue(null, null);
        Check(!result.Succeeded && !result.TargetMatchesExpectedState && Get(root, "Model/a.txt")[0] == 1 && Get(root, "Model/b.txt")[0] == 99, "modifier recovers other known outputs while preserving unknown external file");
        Check(UnifiedInstallationTransaction.NeedsRecovery(root), "unresolved external file retains durable journal");
        Put(root, "Model/b.txt", new byte[] { 2 });
        Check(UnifiedInstallationTransaction.Recover(root).Succeeded && !UnifiedInstallationTransaction.NeedsRecovery(root), "retained modifier journal recovers once external conflict is resolved");
    }

    private static void LegacyJournals()
    {
        string root = NewDirectory("legacy-interrupt");
        string id = "11111111111111111111111111111111";
        Put(root, "Zeus.exe", new byte[] { 11 });
        Put(root, ".zeus-mod-installer/transactions/" + id + "/snapshots/Zeus.exe", new byte[] { 1 });
        Dictionary<string, object> journal = LegacyJournal(id, new byte[] { 1 }, new byte[] { 11 });
        PutJson(root, ".zeus-mod-installer/transactions/" + id + "/journal.json", journal);
        Check(UnifiedInstallationTransaction.NeedsRecovery(root), "legacy pending journal detected");
        UnifiedOperationResult recovered = UnifiedInstallationTransaction.Recover(root);
        Check(recovered.Succeeded && Get(root, "Zeus.exe")[0] == 1 && !UnifiedInstallationTransaction.NeedsRecovery(root), "legacy Python journal and byte snapshot recovered");

        root = NewDirectory("legacy-unknown");
        Put(root, "Zeus.exe", new byte[] { 99 });
        Put(root, ".zeus-mod-installer/transactions/" + id + "/snapshots/Zeus.exe", new byte[] { 1 });
        PutJson(root, ".zeus-mod-installer/transactions/" + id + "/journal.json", journal);
        recovered = UnifiedInstallationTransaction.Recover(root);
        Check(!recovered.Succeeded && Get(root, "Zeus.exe")[0] == 99 && UnifiedInstallationTransaction.NeedsRecovery(root), "legacy recovery refuses unknown external file bytes");

        root = NewDirectory("legacy-corrupt-snapshot");
        Put(root, "Zeus.exe", new byte[] { 11 });
        Put(root, ".zeus-mod-installer/transactions/" + id + "/snapshots/Zeus.exe", new byte[] { 77 });
        PutJson(root, ".zeus-mod-installer/transactions/" + id + "/journal.json", journal);
        recovered = UnifiedInstallationTransaction.Recover(root);
        Check(!recovered.Succeeded && Get(root, "Zeus.exe")[0] == 11, "legacy recovery refuses corrupt snapshot before writing");

        root = NewDirectory("legacy-unknown-state");
        Put(root, "Zeus.exe", new byte[] { 11 });
        Put(root, ".zeus-mod-installer/transactions/" + id + "/snapshots/Zeus.exe", new byte[] { 1 });
        PutJson(root, ".zeus-mod-installer/transactions/" + id + "/journal.json", journal);
        byte[] externalState = Encoding.UTF8.GetBytes("{\"version\":1,\"external\":true}");
        Put(root, ".zeus-mod-installer/state.json", externalState);
        recovered = UnifiedInstallationTransaction.Recover(root);
        Check(!recovered.Succeeded && Get(root, "Zeus.exe")[0] == 11 && Get(root, ".zeus-mod-installer/state.json").SequenceEqual(externalState), "legacy unprovable external state record is preserved");

        root = NewDirectory("legacy-stage-race");
        Put(root, "Zeus.exe", new byte[] { 11 });
        Put(root, ".zeus-mod-installer/transactions/" + id + "/snapshots/Zeus.exe", new byte[] { 1 });
        PutJson(root, ".zeus-mod-installer/transactions/" + id + "/journal.json", journal);
        string temporary = ".Zeus.exe." + id + ".install-tmp";
        Put(root, temporary, new byte[] { 11 });
        string raceRoot = root;
        fault.SetValue(null, new Action<string, string>((name, path) => { if (name == "before_recovery_temp_cleanup") Put(raceRoot, temporary, new byte[] { 99 }); }));
        recovered = UnifiedInstallationTransaction.Recover(root);
        fault.SetValue(null, null);
        Check(!recovered.Succeeded && Get(root, "Zeus.exe")[0] == 1 && Get(root, temporary)[0] == 99 && UnifiedInstallationTransaction.NeedsRecovery(root), "recovery cleanup preserves a stage replaced after validation and leaves restored target intact");
    }

    private static void InstallerRoundTrip()
    {
        string root = NewDirectory("installer-roundtrip");
        UnifiedPayload payload = UnifiedPayload.Shared;
        Dictionary<string, byte[]> english = payload.Resources(false, null);
        foreach (KeyValuePair<string, byte[]> pair in english) Put(root, pair.Key, pair.Value);
        byte[] originalExe = payload.ReadCanonical(payload.GetCanonical(false, null, false));
        Put(root, "Zeus.exe", originalExe);
        byte[] originalConfig = Config(2); Put(root, "Zeus.inf", originalConfig);
        byte[] marker = Encoding.UTF8.GetBytes("custom Model values preserved"); Put(root, "Model/probe-preserved.txt", marker);
        string customized = english.Keys.First(path => !path.Equals("Zeus.exe", StringComparison.OrdinalIgnoreCase));
        byte[] customResource = new byte[] { 3, 5, 7, 11, 13 };
        Put(root, customized, customResource);
        File.SetAttributes(Path.Combine(root, customized.Replace('/', Path.DirectorySeparatorChar)), FileAttributes.ReadOnly);
        UnifiedInstallerService service = new UnifiedInstallerService(root);
        UnifiedInstallInspection initial = service.Inspect();
        Check(initial.Supported && !initial.HasInitialBackup && !initial.NeedsRecovery && !initial.State.Chinese, "source EXE inspection tolerates and reports repairable resource mismatch");
        UnifiedTargetState target = new UnifiedTargetState { Chinese = true, Resolution = "1920x1080", Animation = true, DDraw = true };
        UnifiedInstallPlan plan = service.Preview(target);
        Check(!plan.CanApply && plan.Conflicts.Contains(customized), "unknown whole-resource overwrite requires path approval");
        plan = service.Preview(target, plan.Conflicts);
        Check(plan.CanApply, "explicit resource path approval produces applicable plan: " + plan.Description);
        UnifiedOperationResult applied = service.Apply(plan);
        Check(applied.Succeeded, "Chinese high-resolution and cnc-ddraw file transaction: " + applied.Message);
        UnifiedInstallInspection installed = service.Inspect();
        Check(installed.Supported && installed.HasInitialBackup && installed.State.Chinese && installed.State.Animation && installed.State.DDraw && installed.State.Resolution == "1920x1080", "installed actual bytes match requested combined state");
        byte[] configured = Get(root, "Zeus.inf");
        Check(BitConverter.ToInt32(configured, 0x10) == 3 && configured.Take(0x10).SequenceEqual(originalConfig.Take(0x10)) && configured.Skip(0x14).SequenceEqual(originalConfig.Skip(0x14)), "Zeus.inf owns only four resolution bytes");
        Check(Get(root, "Model/probe-preserved.txt").SequenceEqual(marker), "resource apply preserves custom Model file");
        Check(!service.Apply(plan).Succeeded, "completed preview cannot be replayed against changed state");
        UnifiedInstallPlan same = service.Preview(target);
        Check(same.CanApply && !same.Changes.Any(row => row.StartsWith("替换 ") || row.StartsWith("新增 ") || row.StartsWith("删除 ")), "repeated target produces no file writes");

        byte[] personalIni = Encoding.UTF8.GetBytes("[ddraw]\nwidth=1536\ncustom-key=preserve\n");
        Put(root, "ddraw.ini", personalIni);
        target.DDraw = false;
        plan = service.Preview(target);
        Check(plan.CanApply && service.Apply(plan).Succeeded && !File.Exists(Path.Combine(root, "ddraw.ini")), "cnc-ddraw disable backs up and removes live config");
        target.DDraw = true;
        plan = service.Preview(target);
        Check(plan.CanApply && service.Apply(plan).Succeeded && Get(root, "ddraw.ini").SequenceEqual(personalIni), "cnc-ddraw re-enable restores exact personal config");
        byte[] laterConfig = Get(root, "Zeus.inf"); laterConfig[0x30] ^= 0x5a; Put(root, "Zeus.inf", laterConfig);
        Put(root, "ddraw.ini", Encoding.UTF8.GetBytes("[ddraw]\nnewer-user-setting=keep-until-approved\n"));
        byte[] externallyEdited = new byte[] { 41, 43, 47 };
        File.SetAttributes(Path.Combine(root, customized.Replace('/', Path.DirectorySeparatorChar)), FileAttributes.Normal);
        Put(root, customized, externallyEdited);
        plan = service.PreviewRestoreInitial();
        Check(!plan.CanApply && plan.Conflicts.Contains(customized) && plan.Conflicts.Contains("ddraw.ini"), "initial restore requires approval for newer resource and user-config edits");
        plan = service.PreviewRestoreInitial(plan.Conflicts);
        Check(plan.CanApply && service.Apply(plan).Succeeded, "approved initial restore applies exact first snapshots");
        byte[] restoredConfig = Get(root, "Zeus.inf");
        Check(BitConverter.ToInt32(restoredConfig, 0x10) == 2 && restoredConfig[0x30] == laterConfig[0x30], "initial restore keeps later nonresolution game settings");
        Check(Get(root, customized).SequenceEqual(customResource) && (File.GetAttributes(Path.Combine(root, customized.Replace('/', Path.DirectorySeparatorChar))) & FileAttributes.ReadOnly) != 0, "initial restore preserves original custom resource and read-only bit");
        Check(Get(root, "Zeus.exe").SequenceEqual(originalExe) && Get(root, "Model/probe-preserved.txt").SequenceEqual(marker), "initial restore returns exact EXE while preserving Model values");
        Check(!File.Exists(Path.Combine(root, "ddraw.ini")) && service.Inspect().HasInitialBackup, "initial restore removes newly-added config and retains immutable backup");

        // Legacy first-manifest imports omit restore_scope; the current field ownership still applies.
        Dictionary<string, object> manifest = ReadJson(root, ".zeus-mod-installer/initial-backup.json");
        Dictionary<string, object> entries = (Dictionary<string, object>)manifest["files"];
        ((Dictionary<string, object>)entries["Zeus.inf"]).Remove("restore_scope");
        PutJson(root, ".zeus-mod-installer/initial-backup.json", manifest);
        byte[] legacyCurrent = Get(root, "Zeus.inf"); Buffer.BlockCopy(BitConverter.GetBytes(3), 0, legacyCurrent, 0x10, 4); legacyCurrent[0x31] ^= 0x33; Put(root, "Zeus.inf", legacyCurrent);
        plan = service.PreviewRestoreInitial();
        Check(plan.CanApply && service.Apply(plan).Succeeded && Get(root, "Zeus.inf")[0x31] == legacyCurrent[0x31] && BitConverter.ToInt32(Get(root, "Zeus.inf"), 0x10) == 2, "legacy unscoped config snapshot imports with current field-only restore semantics");

        target.DDraw = false;
        plan = service.Preview(target);
        plan = service.Preview(target, plan.Conflicts);
        byte[] staleConfig = Get(root, "Zeus.inf"); staleConfig[0x32] ^= 0x7f; Put(root, "Zeus.inf", staleConfig);
        Check(!service.Apply(plan).Succeeded && Get(root, "Zeus.exe").SequenceEqual(originalExe), "stale preview rejects unrelated config edits before any product write");

        plan = service.Preview(target); plan = service.Preview(target, plan.Conflicts);
        int triggered = 0;
        fault.SetValue(null, new Action<string, string>((name, path) => { if (name == "after_state_write" && triggered++ == 0) throw new IOException("injected after state write"); }));
        applied = service.Apply(plan);
        fault.SetValue(null, null);
        Check(!applied.Succeeded && !UnifiedInstallationTransaction.NeedsRecovery(root) && Get(root, "Zeus.exe").SequenceEqual(originalExe), "new journal target-state SHA enables complete rollback after state commit interruption");
    }

    private static void LongPathPreflight()
    {
        if (Path.DirectorySeparatorChar != '\\') return;
        if (fixtureRoot.Length >= 160) throw new IOException("Probe fixture root is too long; use the short test root.");
        string root = Path.Combine(fixtureRoot, new string('p', 179 - fixtureRoot.Length));
        Directory.CreateDirectory(root);
        UnifiedPayload payload = UnifiedPayload.Shared;
        Put(root, "Zeus.exe", payload.ReadCanonical(payload.GetCanonical(false, null, false)));
        UnifiedInstallPlan plan = new UnifiedInstallerService(root).Preview(new UnifiedTargetState { Chinese = true });
        Check(!plan.CanApply && plan.Description.Contains("目录层级过深") && !Directory.Exists(Path.Combine(root, ".zeus-mod-installer")), "long journal and snapshot paths are rejected during read-only preview");
    }

    private static Dictionary<string, object> LegacyJournal(string id, byte[] before, byte[] after)
    {
        return new Dictionary<string, object> { { "version", 1 }, { "installer_version", "1.7" }, { "transaction_id", id },
            { "status", "applying" }, { "created_at", 1760000000 }, { "previous_state_exists", false },
            { "completed_paths", new[] { "Zeus.exe" } }, { "in_flight", null },
            { "paths", new object[] { new Dictionary<string, object> {
                { "path", "Zeus.exe" }, { "snapshot", "Zeus.exe" }, { "previous_exists", true }, { "previous_sha256", Sha(before) },
                { "previous_read_only", false }, { "target_exists", true }, { "target_sha256", Sha(after) }, { "target_read_only", false },
                { "category", "exe" }, { "temp_name", ".Zeus.exe." + id + ".install-tmp" } } } } };
    }
    private static GameFileChangeSnapshot[] Pair()
    { return new[] { new GameFileChangeSnapshot("Model/a.txt", new byte[] { 1 }, new byte[] { 11 }), new GameFileChangeSnapshot("Model/b.txt", new byte[] { 2 }, new byte[] { 12 }) }; }
    private static GameFileTransaction Transaction(string root) { return new GameFileTransaction(root, new PhysicalModelFileOperations(), new NotRunning()); }
    private sealed class NotRunning : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class FaultingFileOperations : IModelFileOperations
    {
        private readonly PhysicalModelFileOperations inner = new PhysicalModelFileOperations();
        internal int Replacements;
        public bool FileExists(string path) { return inner.FileExists(path); }
        public byte[] ReadAllBytes(string path) { return inner.ReadAllBytes(path); }
        public void WriteAllBytes(string path, byte[] bytes) { inner.WriteAllBytes(path, bytes); }
        public void WriteAllText(string path, string text) { inner.WriteAllText(path, text); }
        public void CreateDirectory(string path) { inner.CreateDirectory(path); }
        public void DeleteFile(string path) { inner.DeleteFile(path); }
        public bool ReplaceContentsIfUnchanged(string path, string expected, string staged, byte[] before)
        { Replacements++; if (Replacements == 2) throw new IOException("injected second adapter CAS"); return inner.ReplaceContentsIfUnchanged(path, expected, staged, before); }
    }
    private static string NewDirectory(string name) { string root = Path.Combine(fixtureRoot, name); Directory.CreateDirectory(root); return root; }
    private static byte[] Config(int selection)
    { byte[] value = Enumerable.Range(0, 0x33c).Select(index => (byte)(index % 251)).ToArray(); Buffer.BlockCopy(BitConverter.GetBytes(0x20), 0, value, 0, 4); Buffer.BlockCopy(BitConverter.GetBytes(selection), 0, value, 0x10, 4); return value; }
    private static void Put(string root, string path, byte[] value)
    { string full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(full)); File.WriteAllBytes(full, value); }
    private static byte[] Get(string root, string path) { return File.ReadAllBytes(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar))); }
    private static void PutJson(string root, string path, object value) { Put(root, path, Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = 16777216 }.Serialize(value))); }
    private static Dictionary<string, object> ReadJson(string root, string path) { return (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 16777216 }.DeserializeObject(Encoding.UTF8.GetString(Get(root, path))); }
    private static string Sha(byte[] value) { return ModelEditService.Sha256(value); }
    private static void Check(bool value, string name) { if (!value) throw new InvalidOperationException("FAIL: " + name); checks.Add(name); }
    private static void WriteReport(string path, bool passed, string error)
    {
        Dictionary<string, object> report = new Dictionary<string, object> { { "passed", passed }, { "assertions", checks.Count },
            { "checks", checks.ToArray() }, { "error", error }, { "assembly_sha256", Sha(File.ReadAllBytes(typeof(UnifiedInstallerService).Assembly.Location)) },
            { "scope", "isolated ordinary files and registered EXE/resource bytes; game and GUI not run" } };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        File.WriteAllText(path, new JavaScriptSerializer { MaxJsonLength = 16777216 }.Serialize(report), new UTF8Encoding(false));
    }
}
