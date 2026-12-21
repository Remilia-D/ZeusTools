using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using ZeusTweaker;

// fresh-small-fixture report expected-DLL-sha256
// Exercises the production transferred owner wrapper and observation scope.
// No WinForms, game files, game launch, target deployment or transaction.
internal static class UiObservationReadProbe
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    static readonly List<object> Checks = new List<object>();
    static string phase = "identity";

    static int Main(string[] args)
    {
        string failure = null, sha = Hash(File.ReadAllBytes(Product.Location));
        try
        {
            if (args.Length != 3) throw new ArgumentException("fresh-small-fixture report expected-DLL-sha256");
            Check(sha == args[2], "actual candidate identity");
            if (Directory.Exists(args[0])) throw new IOException("Fresh small fixture required");
            Directory.CreateDirectory(args[0]);
            Run(Path.GetFullPath(args[0]));
        }
        catch (Exception error) { failure = Unwrap(error).ToString(); }
        if (args.Length == 3)
            File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new {
                passed = failure == null, candidate_sha256 = sha, checks = Checks, error = failure, phase = phase,
                scope = "Real transferred TargetInitializationFileOperations with physical small/sparse files; operation cache boundaries, array isolation, source identity, 32 MiB limit, writes, thread ownership and untransferred startup observations. No GUI or game."
            }), new UTF8Encoding(false));
        Console.WriteLine((failure == null ? "PASS " : "FAIL ") + Checks.Count);
        if (failure != null) Console.Error.WriteLine(failure);
        return failure == null ? 0 : 1;
    }

    static void Run(string root)
    {
        string path = Path.Combine(root, "observation.bin");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        var source = new TrackedFiles();
        IModelFileOperations wrapper = Transfer(root, source, path);
        phase = "one-worker-observation";
        object lease = Call(wrapper, "ReserveBackgroundUse");
        Exception workerError = null;
        using (var entered = new ManualResetEvent(false))
        using (var allowFinish = new ManualResetEvent(false))
        {
            var worker = new Thread(delegate()
            {
                try
                {
                    Call(lease, "Enter");
                    using (Scope())
                    {
                        int before = source.Reads;
                        byte[] first = wrapper.ReadAllBytes(path);
                        first[0] = 99;
                        byte[] second = wrapper.ReadAllBytes(Path.Combine(root, ".", "observation.bin"));
                        second[1] = 88;
                        byte[] third = wrapper.ReadAllBytes(path);
                        Check(source.Reads == before + 1, "same worker scope and normalized path read underlying source once");
                        Check(first != second && second != third && third[0] == 1 && third[1] == 2,
                            "cached observation returns isolated caller arrays");
                        File.WriteAllBytes(path, new byte[] { 5, 6, 7, 8 });
                        Check(wrapper.ReadAllBytes(path)[0] == 1 && source.Reads == before + 1,
                            "one observation keeps its initial bytes after external replacement");
                        CheckThrows<InvalidOperationException>(() => Scope(), "nested observation scope rejected");
                        int writes = source.Writes;
                        CheckThrows<InvalidOperationException>(() => wrapper.WriteAllBytes(path, new byte[] { 9 }), "scope blocks WriteAllBytes");
                        CheckThrows<InvalidOperationException>(() => wrapper.WriteAllText(path, "blocked"), "scope blocks WriteAllText");
                        CheckThrows<InvalidOperationException>(() => wrapper.CreateDirectory(Path.Combine(root, "blocked")), "scope blocks CreateDirectory");
                        CheckThrows<InvalidOperationException>(() => wrapper.DeleteFile(path), "scope blocks DeleteFile");
                        CheckThrows<InvalidOperationException>(() => wrapper.ReplaceContentsIfUnchanged(path, "invalid", path + ".staged", new byte[] { 9 }), "scope blocks replacement");
                        Check(source.Writes == writes && File.ReadAllBytes(path)[0] == 5, "blocked writes do not reach underlying source");
                        entered.Set();
                        if (!allowFinish.WaitOne(10000)) throw new TimeoutException("owner test did not resume worker");
                    }
                    int outside = source.Reads;
                    Check(wrapper.ReadAllBytes(path)[0] == 5 && source.Reads == outside + 1,
                        "scope disposal restores fresh uncached reads");
                    using (Scope())
                    {
                        int next = source.Reads;
                        Check(wrapper.ReadAllBytes(path)[0] == 5 && wrapper.ReadAllBytes(path)[0] == 5 && source.Reads == next + 1,
                            "next scope reads external change again and starts a new cache");
                    }
                }
                catch (Exception error) { workerError = Unwrap(error); entered.Set(); }
                finally
                {
                    try { ((IDisposable)lease).Dispose(); }
                    catch (Exception error) { if (workerError == null) workerError = Unwrap(error); }
                }
            });
            worker.Start();
            if (!entered.WaitOne(15000)) throw new TimeoutException("worker observation did not start");
            try
            {
                if (workerError != null) throw workerError;
                CheckThrows<InvalidOperationException>(() => wrapper.ReadAllBytes(path), "UI owner cannot read while real worker lease is active");
                CheckThrows<InvalidOperationException>(() => wrapper.WriteAllBytes(path, new byte[] { 8 }), "UI owner cannot write during worker lease");
            }
            finally { allowFinish.Set(); }
            if (!worker.Join(15000)) throw new TimeoutException("worker observation did not finish");
            if (workerError != null) throw workerError;
        }
        int restored = source.Reads;
        Check(wrapper.ReadAllBytes(path)[0] == 5 && source.Reads == restored + 1, "worker lease restores original owner and fresh reads");

        phase = "source-isolation";
        var otherSource = new TrackedFiles();
        IModelFileOperations otherWrapper = Transfer(root, otherSource, path);
        Check(source.Equals(otherSource) && !Object.ReferenceEquals(source, otherSource), "distinct file sources may be value-equal");
        using (Scope())
        {
            int firstCount = source.Reads, otherCount = otherSource.Reads;
            wrapper.ReadAllBytes(path); otherWrapper.ReadAllBytes(path);
            wrapper.ReadAllBytes(path); otherWrapper.ReadAllBytes(path);
            Check(source.Reads == firstCount + 1 && otherSource.Reads == otherCount + 1,
                "different source instances retain independent cache entries despite Equals override");
        }

        phase = "scope-thread-ownership";
        IDisposable ownedScope = Scope();
        Exception wrongDispose = null;
        var wrong = new Thread(delegate() { try { ownedScope.Dispose(); } catch (Exception error) { wrongDispose = error; } });
        wrong.Start(); if (!wrong.Join(10000)) throw new TimeoutException();
        Check(wrongDispose is InvalidOperationException, "scope rejects disposal by another thread");
        int ownedReads = source.Reads;
        wrapper.ReadAllBytes(path); wrapper.ReadAllBytes(path);
        Check(source.Reads == ownedReads + 1, "wrong-thread disposal does not detach owner cache");
        ownedScope.Dispose();

        phase = "cache-byte-boundary";
        string large = Path.Combine(root, "boundary.bin");
        const int maximum = 32 * 1024 * 1024;
        using (var file = new FileStream(large, FileMode.CreateNew, FileAccess.Write)) { file.SetLength(maximum); file.Position = maximum - 1; file.WriteByte(20); }
        using (Scope())
        {
            int before = source.Reads;
            Check(wrapper.ReadAllBytes(large)[maximum - 1] == 20, "exact-limit physical file is read");
            using (var file = new FileStream(large, FileMode.Open, FileAccess.Write)) { file.Position = maximum - 1; file.WriteByte(21); }
            Check(wrapper.ReadAllBytes(large)[maximum - 1] == 20 && source.Reads == before + 1,
                "exactly 32 MiB fits within one otherwise empty scope");
        }
        using (var file = new FileStream(large, FileMode.Open, FileAccess.Write)) { file.SetLength(maximum + 1L); file.Position = maximum; file.WriteByte(22); }
        using (Scope())
        {
            int before = source.Reads;
            Check(wrapper.ReadAllBytes(large)[maximum] == 22, "over-limit physical file is read");
            using (var file = new FileStream(large, FileMode.Open, FileAccess.Write)) { file.Position = maximum; file.WriteByte(23); }
            Check(wrapper.ReadAllBytes(large)[maximum] == 23 && source.Reads == before + 2,
                "file larger than 32 MiB is never retained by the scope");
        }
        File.Delete(large);

        phase = "untransferred-observations";
        var initialSource = new TrackedFiles();
        IModelFileOperations initial = NewWrapper(initialSource);
        File.WriteAllBytes(path, new byte[] { 30, 31, 32 });
        using (Scope())
        {
            int before = initialSource.Reads;
            initial.ReadAllBytes(path);
            File.WriteAllBytes(path, new byte[] { 33, 34, 35 });
            CheckThrows<IOException>(() => initial.ReadAllBytes(path), "untransferred repeated observation detects changed physical bytes inside display scope");
            Check(initialSource.Reads > before + 1, "startup repeated observation remains uncached");
            Check(!(bool)Call(initial, "TryTransferToCurrentThread", GameDirectoryService.Inspect(root)),
                "startup transfer refuses changed observed bytes");
            CheckThrows<InvalidOperationException>(() => initial.WriteAllText(path, "blocked"), "untransferred wrapper remains write protected");
        }
        Exception foreignRead = null;
        var foreign = new Thread(delegate() { try { initial.ReadAllBytes(path); } catch (Exception error) { foreignRead = error; } });
        foreign.Start(); if (!foreign.Join(10000)) throw new TimeoutException();
        Check(foreignRead is InvalidOperationException, "untransferred wrapper still rejects foreign threads");
        Check(source.Writes == 0 && otherSource.Writes == 0 && initialSource.Writes == 0,
            "all product write attempts stayed outside underlying file operations");
    }

    static IModelFileOperations NewWrapper(TrackedFiles source)
    {
        return (IModelFileOperations)Activator.CreateInstance(Product.GetType("ZeusTweaker.TargetInitializationFileOperations", true),
            All, null, new object[] { source, Thread.CurrentThread.ManagedThreadId }, null);
    }
    static IModelFileOperations Transfer(string root, TrackedFiles source, string path)
    {
        IModelFileOperations wrapper = NewWrapper(source);
        wrapper.ReadAllBytes(path);
        Check((bool)Call(wrapper, "TryTransferToCurrentThread", GameDirectoryService.Inspect(root)), "production owner wrapper validates and transfers observed fixture");
        return wrapper;
    }
    static IDisposable Scope()
    {
        return (IDisposable)Product.GetType("ZeusTweaker.UiObservationReadScope", true).GetMethod("Enter", All).Invoke(null, null);
    }
    static object Call(object value, string name, params object[] args) { return value.GetType().GetMethod(name, All).Invoke(value, args); }
    static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    static void Check(bool value, string name) { Checks.Add(new { name = name, passed = value }); if (!value) throw new InvalidDataException(name); }
    static void CheckThrows<T>(Action action, string name) where T : Exception
    {
        Exception caught = null;
        try { action(); } catch (Exception error) { caught = Unwrap(error); }
        Check(caught is T, name);
    }
    static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }

    sealed class TrackedFiles : IModelFileOperations
    {
        readonly PhysicalModelFileOperations inner = new PhysicalModelFileOperations();
        internal int Reads, Writes;
        public override bool Equals(object other) { return other is TrackedFiles; }
        public override int GetHashCode() { return 1; }
        public bool FileExists(string path) { return inner.FileExists(path); }
        public byte[] ReadAllBytes(string path) { Interlocked.Increment(ref Reads); return inner.ReadAllBytes(path); }
        void RejectWrite() { Interlocked.Increment(ref Writes); throw new InvalidOperationException("Underlying fixture writes are forbidden"); }
        public void WriteAllBytes(string path, byte[] bytes) { RejectWrite(); }
        public void WriteAllText(string path, string value) { RejectWrite(); }
        public void CreateDirectory(string path) { RejectWrite(); }
        public void DeleteFile(string path) { RejectWrite(); }
        public bool ReplaceContentsIfUnchanged(string path, string expected, string staged, byte[] recovery) { RejectWrite(); return false; }
    }
}
