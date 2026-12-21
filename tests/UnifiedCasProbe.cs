using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

internal static class UnifiedCasProbe
{
    private static readonly List<string> checks = new List<string>();
    private static string fixtureRoot;
    private static FieldInfo fault;
    private static string candidateSha;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length < 2 || args.Length > 3)
                throw new ArgumentException("arguments: new-isolated-directory report.json [expected-candidate-sha256]");
            fixtureRoot = Path.GetFullPath(args[0]);
            if (Directory.Exists(fixtureRoot)) throw new IOException("Probe requires a new isolated directory.");
            Directory.CreateDirectory(fixtureRoot);
            candidateSha = ModelEditService.Sha256(File.ReadAllBytes(typeof(UnifiedInstallationTransaction).Assembly.Location));
            if (args.Length == 3) Check(String.Equals(candidateSha, args[2], StringComparison.OrdinalIgnoreCase), "actual candidate SHA matches requested identity");
            fault = typeof(UnifiedInstallationTransaction).GetField("FaultForTesting", BindingFlags.Static | BindingFlags.NonPublic);
            if (fault == null) throw new MissingFieldException("FaultForTesting");
            ExclusiveCommit();
            ExclusiveFailure();
            UnknownBeforeLock();
            KnownRollbackWithExternalConflict();
            WriteReport(args[1], true, null);
            Console.WriteLine("PASS " + checks.Count + " real Physical CAS assertions; game not launched.");
            return 0;
        }
        catch (Exception error)
        {
            if (fault != null) fault.SetValue(null, null);
            if (args.Length > 1) WriteReport(args[1], false, error.ToString());
            Console.Error.WriteLine(error); return 1;
        }
    }

    private static void ExclusiveCommit()
    {
        string root = Fixture("commit");
        File.SetAttributes(Path.Combine(root, "Model/a.txt"), FileAttributes.ReadOnly);
        int compared = 0;
        PhysicalModelFileOperations files = Physical(stream => { compared++; AssertExclusive(stream, "commit"); });
        GameFileTransactionResult result = new GameFileTransaction(root, files, new NotRunning()).ApplyAtomically("physical-cas", Pair());
        Check(result.Succeeded && result.TargetMatchesExpectedState, "physical modifier transaction commits");
        Check(compared == 2, "both changed files reached original exclusive compare/write seam");
        Check(Read(root, "a")[0] == 11 && Read(root, "b")[0] == 12, "committed physical bytes match plan");
        Check(IsReadOnly(root, "a"), "physical commit preserves read-only flag");
        NoHistory(root, "commit");
    }

    private static void ExclusiveFailure()
    {
        string root = Fixture("write-failure");
        File.SetAttributes(Path.Combine(root, "Model/a.txt"), FileAttributes.ReadOnly);
        bool injected = false;
        int compared = 0;
        PhysicalModelFileOperations files = Physical(stream =>
        {
            compared++;
            AssertExclusive(stream, "write failure and same-handle restoration");
            if (!injected) { injected = true; throw new IOException("injected physical write failure after locked comparison"); }
        });
        GameFileTransactionResult result = new GameFileTransaction(root, files, new NotRunning()).ApplyAtomically("physical-failure", Pair());
        Check(!result.Succeeded && result.TargetMatchesExpectedState, "physical write failure restores operation input");
        Check(injected && compared == 2, "failed write and immediate restoration both retain exclusive handle");
        Check(Read(root, "a")[0] == 1 && Read(root, "b")[0] == 2 && IsReadOnly(root, "a"), "physical failure preserves both original files and read-only flag");
        NoHistory(root, "physical failure");
    }

    private static void UnknownBeforeLock()
    {
        string root = Fixture("external-before-lock");
        bool changed = false;
        int compared = 0;
        PhysicalModelFileOperations files = Physical(stream => { compared++; AssertExclusive(stream, "unexpected write"); });
        fault.SetValue(null, new Action<string, string>((name, path) =>
        {
            if (name == "readonly_cleared" && path == "Model/a.txt" && !changed)
            { changed = true; File.WriteAllBytes(Path.Combine(root, path), new byte[] { 99 }); }
        }));
        GameFileTransactionResult result;
        try { result = new GameFileTransaction(root, files, new NotRunning()).ApplyAtomically("unknown-before-lock", Pair()); }
        finally { fault.SetValue(null, null); }
        Check(changed && !result.Succeeded && !result.TargetMatchesExpectedState, "external change before locked comparison rejects commit");
        Check(compared == 0 && Read(root, "a")[0] == 99 && Read(root, "b")[0] == 2, "unknown external bytes survive without any physical write");
        Check(UnifiedInstallationTransaction.NeedsRecovery(root), "external conflict retains durable recovery materials");
        Check(!File.Exists(Path.Combine(root, ".zeus-mod-installer/initial-backup.json")), "external conflict creates no long-term modification backup");
        File.WriteAllBytes(Path.Combine(root, "Model/a.txt"), new byte[] { 1 });
        Check(UnifiedInstallationTransaction.Recover(root).Succeeded, "recovery completes after external conflict is explicitly resolved");
        NoHistory(root, "resolved external conflict");
    }

    private static void KnownRollbackWithExternalConflict()
    {
        string root = Fixture("known-rollback");
        File.SetAttributes(Path.Combine(root, "Model/a.txt"), FileAttributes.ReadOnly);
        int compared = 0;
        bool changed = false;
        PhysicalModelFileOperations files = Physical(stream => { compared++; AssertExclusive(stream, "known output rollback"); });
        fault.SetValue(null, new Action<string, string>((name, path) =>
        {
            if (name == "after_write" && path == "Model/a.txt" && !changed)
            {
                changed = true;
                File.WriteAllBytes(Path.Combine(root, "Model/b.txt"), new byte[] { 99 });
                throw new IOException("injected external conflict after first known output");
            }
        }));
        GameFileTransactionResult result;
        try { result = new GameFileTransaction(root, files, new NotRunning()).ApplyAtomically("known-output-rollback", Pair()); }
        finally { fault.SetValue(null, null); }
        Check(changed && !result.Succeeded && !result.TargetMatchesExpectedState, "known-output recovery reports unresolved external conflict");
        Check(compared == 2, "forward write and best-effort rollback both use physical exclusive comparison");
        Check(Read(root, "a")[0] == 1 && Read(root, "b")[0] == 99 && IsReadOnly(root, "a"), "known output restored while unknown second file and original attribute are preserved");
        Check(UnifiedInstallationTransaction.NeedsRecovery(root), "unknown second file retains pending journal");
        File.WriteAllBytes(Path.Combine(root, "Model/b.txt"), new byte[] { 2 });
        Check(UnifiedInstallationTransaction.Recover(root).Succeeded, "retained physical transaction recovers after conflict resolution");
        NoHistory(root, "known-output recovery");
    }

    private static PhysicalModelFileOperations Physical(Action<FileStream> hook)
    {
        ConstructorInfo constructor = typeof(PhysicalModelFileOperations).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Action<FileStream>) }, null);
        if (constructor == null) throw new MissingMethodException("PhysicalModelFileOperations locked write test seam");
        return (PhysicalModelFileOperations)constructor.Invoke(new object[] { hook });
    }

    private static void AssertExclusive(FileStream stream, string context)
    {
        // The existing hook runs after SHA comparison and SetLength, before data writes;
        // it must remain under the same FileShare.None handle for commit and recovery.
        bool blocked = false;
        try { using (FileStream competing = new FileStream(stream.Name, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { } }
        catch (IOException) { blocked = true; }
        Check(blocked, context + ": external write blocked after final comparison");
        string candidate = stream.Name + ".external-replacement";
        File.WriteAllBytes(candidate, new byte[] { 99 });
        blocked = false;
        try { File.Replace(candidate, stream.Name, null); }
        catch (IOException) { blocked = true; }
        finally { if (File.Exists(candidate)) File.Delete(candidate); }
        Check(blocked, context + ": external path replacement blocked after final comparison");
    }

    private static string Fixture(string name)
    {
        string root = Path.Combine(fixtureRoot, name);
        Directory.CreateDirectory(Path.Combine(root, "Model"));
        File.WriteAllBytes(Path.Combine(root, "Model/a.txt"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(root, "Model/b.txt"), new byte[] { 2 });
        return root;
    }

    private static GameFileChangeSnapshot[] Pair()
    {
        return new[] { new GameFileChangeSnapshot("Model/a.txt", new byte[] { 1 }, new byte[] { 11 }),
            new GameFileChangeSnapshot("Model/b.txt", new byte[] { 2 }, new byte[] { 12 }) };
    }
    private static byte[] Read(string root, string name) { return File.ReadAllBytes(Path.Combine(root, "Model/" + name + ".txt")); }
    private static bool IsReadOnly(string root, string name)
    { return (File.GetAttributes(Path.Combine(root, "Model/" + name + ".txt")) & FileAttributes.ReadOnly) != 0; }
    private static void NoHistory(string root, string context)
    {
        Check(!UnifiedInstallationTransaction.NeedsRecovery(root), context + ": no pending transaction");
        Check(!File.Exists(Path.Combine(root, ".zeus-mod-installer/initial-backup.json")), context + ": no long-term modification backup");
        string transactions = Path.Combine(root, ".zeus-mod-installer/transactions");
        Check(!Directory.Exists(transactions) || Directory.GetDirectories(transactions).Length == 0, context + ": successful transient snapshots removed");
    }
    private static void Check(bool condition, string name)
    { if (!condition) throw new InvalidOperationException("FAIL: " + name); checks.Add(name); }
    private static void WriteReport(string path, bool passed, string error)
    {
        string output = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        File.WriteAllText(output, new JavaScriptSerializer().Serialize(new Dictionary<string, object> {
            { "schema", 1 }, { "passed", passed }, { "actual_candidate_sha256", candidateSha },
            { "check_count", checks.Count }, { "checks", checks.ToArray() }, { "error", error },
            { "scope", "real physical modifier commit and recovery CAS only; installer atomic replacement and game behavior are outside this probe" }
        }), new UTF8Encoding(false));
    }
    private sealed class NotRunning : IGameProcessInspector { public bool IsRunning(string executablePath) { return false; } }
}
