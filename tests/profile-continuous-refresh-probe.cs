using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// model-reference fresh-fixture report expected-DLL-sha256
// Hidden actual MainForm, real transferred file owner and actual profile import /
// staging. No visible windows, game launch, transaction or product file writes.
internal static class ProfileContinuousRefreshProbe
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    static readonly List<object> Checks = new List<object>();
    static int uiThread;
    static string phase = "setup";

    [STAThread] static int Main(string[] args)
    {
        string failure = null, sha = Hash(File.ReadAllBytes(Product.Location));
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference fresh-fixture report expected-DLL-sha256");
            Check(sha == args[3], "actual candidate identity");
            if (Directory.Exists(args[1])) throw new IOException("Fresh sparse fixture required");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls = true; uiThread = Thread.CurrentThread.ManagedThreadId;
            string root = CreateFixture(args[0], Path.Combine(args[1], "target"));
            Run(root, Path.Combine(args[1], "profile.json"));
        }
        catch (Exception error) { failure = Unwrap(error).ToString(); }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new {
            passed = failure == null, candidate_sha256 = sha, checks = Checks, error = failure, phase = phase,
            scope = "Hidden real MainForm/profile import/background owner/pending staging and post-publication unfreeze. Invalid import and changed pending preparation never reactivate stale stage action. Product writes rejected; no visible or game acceptance."
        }), new UTF8Encoding(false));
        Console.WriteLine((failure == null ? "PASS " : "FAIL ") + Checks.Count);
        if (failure != null) Console.Error.WriteLine(failure);
        return failure == null ? 0 : 1;
    }

    static void Run(string root, string path)
    {
        var files = new NoWrites();
        PreparedTargetInitialization prepared = null; Exception prepareError = null; bool ticket = false;
        var worker = new Thread(delegate()
        {
            try
            {
                MethodInfo method = typeof(TargetInitializationInspection).GetMethods(All).Single(m => m.Name == "Prepare" && m.GetParameters().Length == 5);
                prepared = (PreparedTargetInitialization)method.Invoke(null, new object[] { root, false, false, files, new NoGame() });
                ticket = (bool)Call(prepared, "PrepareTransferToThread", uiThread);
            }
            catch (Exception error) { prepareError = Unwrap(error); }
        });
        worker.Start(); PumpUntil(() => !worker.IsAlive);
        if (prepareError != null) throw prepareError;
        Check(ticket && prepared != null && prepared.TryTransferToCurrentThread(), "real initialization transfers owner from worker to UI");
        ZeusApplicationService app = prepared.Application;
        using (var main = (Form)Activator.CreateInstance(Product.GetType("ZeusTweaker.MainForm", true), new object[] { null }))
        {
            IntPtr handle = main.Handle;
            Call(main, "DisplayTarget", prepared.Inspection); Set(main, "activeApplication", app); Set(main, "currentVersionIdentity", prepared.Identity);
            Set(main, "lastModelBindingKey", typeof(ZeusApplicationService).GetMethod("ModelBindingKey", All).Invoke(null, new object[] { prepared.Identity }));
            Call(main, "BindPendingChanges"); Call(main, "ApplyInspectionStatus", prepared);
            object pending = Field(main, "boundPending");
            var pages = (IDictionary)Field(main, "pageContents");
            Check(pages.Contains("Profiles") && !main.Visible && Property(app, "OperationFiles").GetType().Name == "TargetInitializationFileOperations",
                "hidden actual MainForm hosts overview profile page with production owner wrapper");
            var profile = (Control)pages["Profiles"];
            var apply = (Button)Field(profile, "applyProfile");
            var summary = (TextBox)Field(profile, "profileSummary");
            ModelCapabilityCatalog catalog = app.LoadModelCapabilities();
            ModelEditBatchService model = app.CreateModelBatchEditor(catalog, app.LoadModelFieldSchema());
            ModelValidationCapability field = catalog.Capabilities.First(item => item.IsValueAllowed(item.BaselineValue + 1) && item.IsValueAllowed(item.BaselineValue + 2));
            GameVersionIdentity basis = app.LoadVersionIdentityCatalog().Find(ExecutablePatchCatalog.EngGogBaselineSha256);
            ZeusUserProfileStore.Save(path, new ZeusUserProfile("流畅度方案回归", basis.Edition, basis.Sha256,
                new[] { new ProfileModelValueIntent(field.Id, field.StableAddress, field.Difficulty, field.BaselineValue + 1) },
                new ProfileExecutableIntent[0], null), root);
            string original = GameHash(root);
            int wrongThreadUi = 0;
            summary.TextChanged += delegate { if (Thread.CurrentThread.ManagedThreadId != uiThread) wrongThreadUi++; };
            FieldInfo chooseField = profile.GetType().GetField("ChooseProfileConflictsForTesting", All);
            ParameterExpression candidate = Expression.Parameter(chooseField.FieldType.GetGenericArguments()[0], "candidate");
            chooseField.SetValue(profile, Expression.Lambda(chooseField.FieldType, Expression.Constant(new string[0]), candidate).Compile());

            phase = "first-import-publish-before-unfreeze";
            Check(!apply.Enabled && Field(profile, "prepared") == null, "initial stage action has no applicable preparation");
            files.Reset(); files.BlockNext();
            try
            {
                Check((bool)Call(profile, "BeginImportProfile", path), "real profile import starts");
                PumpUntil(() => files.Entered.WaitOne(0));
                Check(IsBusy(main) && !apply.Enabled && Field(profile, "readOnlyEnabled") != null && (bool)Field(main, "operationPresentationActive"),
                    "continuous main operation freezes real profile actions during worker preparation");
            }
            finally { files.Release.Set(); }
            PumpBusy(main);
            Check(apply.Enabled && Field(profile, "prepared") != null && (bool)Property(Field(profile, "prepared"), "CanStage"),
                "fresh imported preparation remains enabled after callback publication and unfreeze");
            Check(Field(profile, "readOnlyEnabled") == null && !(bool)Field(main, "operationPresentationActive"), "unfreeze finishes after publishing profile result");
            Check(!(bool)Property(pending, "HasChanges") && files.Reads > 0 && files.UiReads == 0 && files.Writes == 0,
                "import only prepares differences on worker without staging or game writes");

            phase = "real-stage-action";
            Click(apply); Application.DoEvents();
            var draft = (IDictionary<string, int>)Property(model, "DraftValues");
            Check((bool)Property(pending, "HasChanges") && draft.ContainsKey(field.Id) && draft[field.Id] == field.BaselineValue + 1,
                "actual stage button adds selected profile value to common pending session");
            Check(!apply.Enabled && Field(profile, "prepared") == null && files.Writes == 0 && GameHash(root) == original,
                "staging consumes preparation and keeps game bytes unchanged");

            phase = "failed-reimport-does-not-revive-old-enabled-state";
            Check((bool)Call(profile, "BeginImportProfile", path), "reimport starts with existing pending targets"); PumpBusy(main);
            Check(apply.Enabled && Field(profile, "prepared") != null, "reimport creates fresh valid preparation before failure case");
            string invalid = Path.Combine(Path.GetDirectoryName(path), "invalid-profile.json"); File.WriteAllText(invalid, "{invalid", new UTF8Encoding(false));
            Check((bool)Call(profile, "BeginImportProfile", invalid), "invalid profile import uses real worker path"); PumpBusy(main);
            Check(!apply.Enabled && Field(profile, "prepared") == null && Field(profile, "readOnlyEnabled") == null,
                "failed import discards preparation and unfreeze cannot restore former enabled action");
            Check((bool)Property(pending, "HasChanges") && ((IDictionary<string, int>)Property(model, "DraftValues"))[field.Id] == field.BaselineValue + 1,
                "failed import preserves previously staged target");

            phase = "changed-pending-invalidates-preparation";
            Check((bool)Call(profile, "BeginImportProfile", path), "valid profile can be imported after failure"); PumpBusy(main);
            Check(apply.Enabled, "new valid import restores stage action");
            model.SetValue(field.Id, field.BaselineValue + 2); Application.DoEvents();
            Check(Field(profile, "prepared") == null && !apply.Enabled, "new pending revision invalidates old profile preparation");
            Call(main, "RefreshEditorAvailability"); PumpBusy(main);
            Check(Field(profile, "prepared") == null && !apply.Enabled && Field(profile, "readOnlyEnabled") == null,
                "later real background refresh and unfreeze do not resurrect invalidated preparation");
            Check(wrongThreadUi == 0 && !main.Visible && files.Writes == 0 && GameHash(root) == original,
                "all UI publication stays on UI thread and complete profile paths write no game files");
        }
    }

    static string CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        object[] rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> row in rows)
        {
            string path = (string)row["path"];
            if (!path.StartsWith("Model/", StringComparison.Ordinal) || path.Contains("..")) throw new InvalidDataException(path);
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, path));
            if (bytes.Length != Convert.ToInt32(row["bytes"]) || Hash(bytes) != (string)row["sha256"]) throw new InvalidDataException(path);
            string output = Path.Combine(root, path); Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllBytes(output, bytes);
        }
        Check(rows.Length > 0, "sparse Model fixture verifies actual manifest bytes and SHA");
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
        File.WriteAllBytes(Path.Combine(root, ".zeus-tools.transaction.lock"), new byte[0]);
        return Path.GetFullPath(root);
    }
    sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    sealed class NoWrites : IModelFileOperations
    {
        readonly PhysicalModelFileOperations inner = new PhysicalModelFileOperations();
        int block;
        internal int Reads, UiReads, Writes;
        internal readonly ManualResetEvent Entered = new ManualResetEvent(false), Release = new ManualResetEvent(true);
        internal void Reset() { Reads = UiReads = Writes = 0; }
        internal void BlockNext() { Entered.Reset(); Release.Reset(); Interlocked.Exchange(ref block, 1); }
        public bool FileExists(string path) { return inner.FileExists(path); }
        public byte[] ReadAllBytes(string path)
        {
            Interlocked.Increment(ref Reads); if (Thread.CurrentThread.ManagedThreadId == uiThread) Interlocked.Increment(ref UiReads);
            if (Interlocked.Exchange(ref block, 0) == 1) { Entered.Set(); if (!Release.WaitOne(15000)) throw new TimeoutException("profile read barrier timeout"); }
            return inner.ReadAllBytes(path);
        }
        void Reject() { Interlocked.Increment(ref Writes); throw new InvalidOperationException("Product writes forbidden by profile probe"); }
        public void WriteAllBytes(string path, byte[] bytes) { Reject(); }
        public void WriteAllText(string path, string text) { Reject(); }
        public void CreateDirectory(string path) { Reject(); }
        public void DeleteFile(string path) { Reject(); }
        public bool ReplaceContentsIfUnchanged(string path, string expected, string staged, byte[] recovery) { Reject(); return false; }
    }
    static bool IsBusy(Control main) { return (bool)Product.GetType("ZeusTweaker.UiOperationRunner", true).GetMethod("IsBusy", All).Invoke(null, new object[] { main }); }
    static void PumpBusy(Control main) { PumpUntil(() => !IsBusy(main) && !(bool)Field(main, "operationPresentationActive")); Application.DoEvents(); }
    static void PumpUntil(Func<bool> done) { var watch = Stopwatch.StartNew(); while (!done()) { if (watch.ElapsedMilliseconds > 60000) throw new TimeoutException(phase); Application.DoEvents(); Thread.Sleep(1); } Application.DoEvents(); }
    static void Click(Control button) { typeof(Control).GetMethod("OnClick", All).Invoke(button, new object[] { EventArgs.Empty }); }
    static object Field(object value, string name) { return value.GetType().GetField(name, All).GetValue(value); }
    static object Property(object value, string name) { return value.GetType().GetProperty(name, All).GetValue(value, null); }
    static object Call(object value, string name, params object[] args) { return value.GetType().GetMethod(name, All).Invoke(value, args); }
    static void Set(object value, string name, object content) { value.GetType().GetField(name, All).SetValue(value, content); }
    static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    static void Check(bool value, string name) { Checks.Add(new { name = name, passed = value }); if (!value) throw new InvalidDataException(name); }
    static string GameHash(string root) { return String.Join("|", Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).Select(path => path.Substring(root.Length) + ":" + Hash(File.ReadAllBytes(path))).ToArray()); }
    static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
