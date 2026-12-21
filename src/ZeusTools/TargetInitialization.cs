using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace ZeusTweaker
{
    /// <summary>
    /// A complete read-only startup inspection that can be accepted by one UI thread.
    /// The application and its file facade stay owned by the preparation worker until transfer.
    /// </summary>
    public sealed class PreparedTargetInitialization
    {
        private readonly TargetInitializationFileOperations transferFiles;
        private readonly bool transferAllowed;

        public ZeusApplicationService Application { get; private set; }
        public DirectoryInspectionResult Inspection { get; private set; }
        public GameVersionIdentity Identity { get; private set; }
        public IList<string> Lines { get; private set; }
        public IList<PlayerFeatureStatus> FeatureStatuses { get; private set; }
        public bool ModelAvailable { get; private set; }
        public bool ExeAvailable { get; private set; }
        public bool ProfilesAvailable { get; private set; }
        public bool OriginalResetAvailable { get; private set; }
        public bool CandidateAvailable { get; private set; }

        internal PreparedTargetInitialization(ZeusApplicationService application,
            DirectoryInspectionResult inspection, GameVersionIdentity identity, IList<string> lines,
            bool modelAvailable, bool exeAvailable, bool profilesAvailable, bool originalResetAvailable,
            bool candidateAvailable, TargetInitializationFileOperations transferFiles, bool transferAllowed,
            IList<PlayerFeatureStatus> featureStatuses = null)
        {
            Application = application;
            Inspection = inspection;
            Identity = identity;
            Lines = new ReadOnlyCollection<string>((lines ?? new List<string>()).ToList());
            FeatureStatuses = new ReadOnlyCollection<PlayerFeatureStatus>((featureStatuses ??
                PlayerVersionStatusPresentation.DescribeFeatures(identity, null, null, null, null, null)).ToList());
            ModelAvailable = modelAvailable;
            ExeAvailable = exeAvailable;
            ProfilesAvailable = profilesAvailable;
            OriginalResetAvailable = originalResetAvailable;
            CandidateAvailable = candidateAvailable;
            this.transferFiles = transferFiles;
            this.transferAllowed = transferAllowed;
        }

        /// <summary>
        /// Rechecks the directory shape and all observed file states before granting the
        /// current thread exclusive use of the prepared application service.
        /// </summary>
        public bool TryTransferToCurrentThread()
        {
            if (!transferAllowed || transferFiles == null || Application == null || Inspection == null) return false;
            return transferFiles.TryTransferToCurrentThread(Inspection);
        }

        // Called by the preparation worker immediately before publication. The UI
        // claims this once under the coordinator's target/generation check; it does
        // not repeat all file reads on its message loop.
        internal bool PrepareTransferToThread(int ownerThread)
        {
            return transferAllowed && transferFiles != null && Application != null && Inspection != null &&
                transferFiles.PrepareTransferToThread(Inspection, ownerThread);
        }
    }

    /// <summary>
    /// Builds a private application service on the caller's worker thread and preserves the
    /// exact status/availability logic shared with the synchronous refresh path.
    /// </summary>
    public static class TargetInitializationInspection
    {
        public static PreparedTargetInitialization Prepare(string target, bool production, bool granary)
        {
            return Prepare(target, production, granary, new PhysicalModelFileOperations(),
                new WindowsGameProcessInspector());
        }

        internal static PreparedTargetInitialization Prepare(string target, bool production, bool granary,
            IModelFileOperations files, IGameProcessInspector processes)
        {
            if (String.IsNullOrWhiteSpace(target)) throw new ArgumentException("必须选择游戏目录。", "target");
            if (files == null) throw new ArgumentNullException("files");
            if (processes == null) throw new ArgumentNullException("processes");

            TargetInitializationFileOperations readOnlyFiles =
                new TargetInitializationFileOperations(files, Thread.CurrentThread.ManagedThreadId);
            ZeusApplicationService application = new ZeusApplicationService(target, readOnlyFiles, processes);
            DirectoryInspectionResult inspection = application.InspectTarget();
            if (inspection == null || !inspection.IsComplete)
            {
                List<string> incompleteLines = new List<string>();
                incompleteLines.Add(inspection == null ? "无法检查游戏目录。" : inspection.Diagnostic);
                return CreateResult(application, inspection, null, incompleteLines,
                    false, false, false, false, false, readOnlyFiles, true);
            }

            GameVersionIdentity identity;
            try
            {
                identity = application.InspectVersionIdentity();
            }
            catch (Exception error)
            {
                return CreateResult(application, inspection, null,
                    new List<string> { "游戏版本读取失败：" + error.Message },
                    false, false, false, false, false, readOnlyFiles, true);
            }

            return InspectExistingCore(application, inspection, identity, production, granary,
                readOnlyFiles, true);
        }

        /// <summary>
        /// Recalculates the same status block for an already-owned synchronous service.
        /// Its result is descriptive only and deliberately cannot transfer service ownership.
        /// </summary>
        public static PreparedTargetInitialization InspectExisting(ZeusApplicationService app,
            DirectoryInspectionResult inspection, GameVersionIdentity identity,
            bool production, bool granary)
        {
            return InspectExistingCore(app, inspection, identity, production, granary, null, false);
        }

        private static PreparedTargetInitialization InspectExistingCore(ZeusApplicationService application,
            DirectoryInspectionResult inspection, GameVersionIdentity versionIdentity,
            bool productionCandidateTesting, bool granaryCandidateTesting,
            TargetInitializationFileOperations transferFiles, bool transferAllowed)
        {
            if (inspection == null || !inspection.IsComplete)
            {
                return CreateResult(application, inspection, versionIdentity,
                    new List<string> { inspection == null ? "无法检查游戏目录。" : inspection.Diagnostic },
                    false, false, false, false, false, transferFiles, transferAllowed);
            }
            if (application == null)
            {
                return CreateResult(null, inspection, versionIdentity,
                    new List<string> { "无法读取游戏目录：应用服务不可用。" },
                    false, false, false, false, false, transferFiles, transferAllowed);
            }

            List<string> lines = new List<string>();
            bool statusIncomplete = false;
            int modificationLines = 0;
            bool modelPageAvailable = false;
            bool exePageAvailable = false;
            bool profilesPageAvailable = false;
            bool originalResetAvailable = false;
            bool candidateAvailable = false;
            ModelCapabilityCatalog observedModelCatalog = null;
            IList<ModelBatchValueSnapshot> observedModelValues = null;
            IList<ModelQuickToggleState> observedModelStates = null;
            ExecutablePatchInspection observedExecutable = null;
            byte[] observedExecutableBytes = null;
            UnifiedInstallInspection observedInstallation = null;

            try
            {
                lines.Add(PlayerVersionStatusPresentation.DescribeVersion(versionIdentity));
                if (versionIdentity != null && versionIdentity.Family == GameVersionFamily.Unknown)
                    lines.Add("版本尚未识别，Model 和 EXE 修改入口已禁用。");
                if (versionIdentity != null && versionIdentity.Family != GameVersionFamily.Unknown &&
                    !String.IsNullOrEmpty(versionIdentity.Resolution) && versionIdentity.Resolution != "original")
                {
                    lines.Add("分辨率：" + versionIdentity.Resolution);
                    modificationLines++;
                }
                if (versionIdentity != null && versionIdentity.AnimationFrameFix)
                {
                    lines.Add("慢动画修复：已开启");
                    modificationLines++;
                }
            }
            catch (Exception error)
            {
                statusIncomplete = true;
                lines.Add("游戏版本读取失败：" + error.Message);
            }

            if (versionIdentity != null && versionIdentity.SupportsModelEditing)
            {
                try
                {
                    ModelCapabilityCatalog catalog = application.LoadModelCapabilities();
                    ModelFieldSchema schema = application.LoadModelFieldSchema();
                    ModelEditBatchService model = application.CreateModelBatchEditor(catalog, schema);
                    ModelQuickToggleService quick = application.CreateModelQuickToggleService(catalog, schema);
                    IList<ModelBatchValueSnapshot> values = model.ReadCurrent();
                    observedModelCatalog = catalog;
                    observedModelValues = values;
                    observedModelStates = quick.ReadCachedStates(false);
                    foreach (string line in PlayerVersionStatusPresentation.DescribeModelChanges(values, quick, observedModelStates))
                    {
                        lines.Add(line);
                        modificationLines++;
                    }
                    modelPageAvailable = catalog.Capabilities.Count > 0;
                    profilesPageAvailable = true;
                }
                catch (Exception error)
                {
                    statusIncomplete = true;
                    lines.Add("Model 文件读取失败，数值修改入口已禁用：" + error.Message);
                }
            }
            else
            {
                statusIncomplete = true;
                if (versionIdentity != null && versionIdentity.Family != GameVersionFamily.Unknown)
                    lines.Add("此版本暂不支持 Model 数值修改。");
            }

            if (versionIdentity != null && (versionIdentity.Family == GameVersionFamily.EngGog ||
                versionIdentity.Family == GameVersionFamily.ChineseCompact))
            {
                try
                {
                    ExecutablePatchCatalog catalog = application.LoadExecutablePatchCatalog();
                    ExecutablePatchService editor = application.CreateExecutableEditor(catalog);
                    ExecutableReadSnapshot snapshot = editor.ReadSnapshot();
                    ExecutablePatchInspection executable = snapshot.Inspection;
                    observedExecutableBytes = snapshot.CopyBytes(editor);
                    observedExecutable = executable;
                    bool safeState = executable.SupportedVersion;
                    foreach (ExecutablePatchState state in executable.PatchStates.Values)
                        if (state == ExecutablePatchState.PartiallyApplied || state == ExecutablePatchState.Conflict ||
                            state == ExecutablePatchState.UnknownVersion) safeState = false;
                    exePageAvailable = safeState;
                    foreach (string line in PlayerVersionStatusPresentation.DescribeExecutableChanges(executable, catalog))
                    {
                        lines.Add(line);
                        modificationLines++;
                    }
                    if (!safeState)
                    {
                        statusIncomplete = true;
                        lines.Add("EXE 修改状态存在冲突或不完整，功能入口已禁用，请重新检查。");
                    }
                }
                catch (Exception error)
                {
                    statusIncomplete = true;
                    lines.Add("EXE 修改状态读取失败，功能入口已禁用：" + error.Message);
                }
            }
            else
            {
                statusIncomplete = true;
                if (versionIdentity != null && versionIdentity.Family != GameVersionFamily.Unknown)
                    lines.Add("此版本的 EXE 修改功能尚未适配。");
            }

            originalResetAvailable = modelPageAvailable && exePageAvailable;
            if (!statusIncomplete && modificationLines == 0) lines.Add("尚未应用修改。");

            if (productionCandidateTesting || granaryCandidateTesting)
            {
                try
                {
                    ExecutablePatchCatalog candidateCatalog = granaryCandidateTesting
                        ? ExecutablePatchCatalog.ForGranaryCandidateFile(Path.Combine(application.TargetDirectory, "Zeus.exe"))
                        : application.LoadExecutablePatchCatalog();
                    ExecutablePatchInspection candidate = application.CreateExecutableEditor(candidateCatalog).Inspect();
                    bool candidateSafe = candidate.SupportedVersion && versionIdentity != null &&
                        versionIdentity.Family != GameVersionFamily.Unknown && candidate.PatchStates.Values.All(state =>
                            state == ExecutablePatchState.Original || state == ExecutablePatchState.Applied);
                    candidateAvailable = candidateSafe;
                    lines.Add((granaryCandidateTesting ? "T10 粮仓候选测试：" :
                        "T08/T09/T10 产业产量、货栈与粮仓候选测试：") + candidate.Message +
                        (candidateSafe ? String.Empty : "；候选入口保持禁用。"));
                }
                catch (Exception error)
                {
                    lines.Add("候选入口状态读取失败并保持禁用：" + error.Message);
                }
            }

            // Supplemental, read-only presentation data. Its failure does not
            // change any established editor/recovery availability decision above.
            try { observedInstallation = ReadInstallationStatus(application, observedExecutableBytes); }
            catch (Exception error) { lines.Add("汉化与显示状态读取失败：" + error.Message); }
            IList<PlayerFeatureStatus> featureStatuses = PlayerVersionStatusPresentation.DescribeFeatures(
                versionIdentity, observedInstallation, observedModelStates, observedModelValues,
                observedModelCatalog, observedExecutable);

            return CreateResult(application, inspection, versionIdentity, lines,
                modelPageAvailable, exePageAvailable, profilesPageAvailable, originalResetAvailable,
                candidateAvailable, transferFiles, transferAllowed, featureStatuses);
        }

        // Status needs only the already-inspected EXE and the registered ddraw
        // core. Do not rehash localization resources or read saved target receipts.
        private static UnifiedInstallInspection ReadInstallationStatus(ZeusApplicationService application, byte[] executableBytes)
        {
            IModelFileOperations files = application.OperationFiles;
            string root = application.TargetDirectory;
            if (executableBytes == null) executableBytes = files.ReadAllBytes(UnifiedInstallationTransaction.Resolve(root, "Zeus.exe"));
            UnifiedExecutableState executable = UnifiedExecutableCore.Inspect(executableBytes);
            var result = new UnifiedInstallInspection { Supported = executable.Supported, Message = executable.Message,
                LegacyFps60 = executable.LegacyFps60, Warnings = new ReadOnlyCollection<string>(new List<string>()),
                State = new UnifiedTargetState { Chinese = executable.Chinese, Resolution = executable.Resolution,
                    Animation = executable.Animation, Uncapped = executable.Uncapped, EntityCapacity = executable.EntityCapacity, CapacityRevision = executable.CapacityRevision,
                    CustomAdventure = executable.CustomAdventure, AnimationFreeze = executable.AnimationFreeze,
                        KeyboardRemapping = executable.KeyboardRemapping, CityExport = executable.CityExport } };
            try
            {
                UnifiedPayload payload = UnifiedPayload.Shared;
                int total = 0, present = 0;
                bool recognized = true;
                foreach (KeyValuePair<string, string> reference in payload.DDrawReferences())
                {
                    string[] parts = reference.Key.Replace('\\', '/').Split('/');
                    if (parts.Last().Equals("ddraw.ini", StringComparison.OrdinalIgnoreCase) || parts.Any(part =>
                        part.Equals("shader", StringComparison.OrdinalIgnoreCase) || part.Equals("shaders", StringComparison.OrdinalIgnoreCase))) continue;
                    total++;
                    string path = UnifiedInstallationTransaction.Resolve(root, reference.Key);
                    if (!files.FileExists(path)) continue;
                    byte[] bytes = files.ReadAllBytes(path); present++;
                    if (bytes.Length != payload.ObjectLength(reference.Value) || ModelEditService.Sha256(bytes) != reference.Value) recognized = false;
                }
                result.DDrawKnown = recognized && (present == 0 || (total > 0 && present == total));
                result.State.DDraw = result.DDrawKnown && present > 0;
            }
            catch { result.DDrawKnown = false; }
            return result;
        }

        private static PreparedTargetInitialization CreateResult(ZeusApplicationService application,
            DirectoryInspectionResult inspection, GameVersionIdentity identity, IList<string> lines,
            bool model, bool exe, bool profiles, bool reset, bool candidate,
            TargetInitializationFileOperations files, bool transferAllowed, IList<PlayerFeatureStatus> featureStatuses = null)
        {
            return new PreparedTargetInitialization(application, inspection, identity, lines,
                model, exe, profiles, reset, candidate, files, transferAllowed, featureStatuses);
        }
    }

    /// <summary>
    /// Coalesces startup inspection requests while keeping at most one worker active.
    /// Only the UI thread may request or cancel; worker completion is posted back and revalidated.
    /// </summary>
    public sealed class TargetInitializationCoordinator : IDisposable
    {
        private readonly Action<Action> postToUi;
        private readonly Func<string, PreparedTargetInitialization> inspect;
        private readonly Action<string, PreparedTargetInitialization, Exception> completed;
        private readonly Action<Action> queueBackground;
        private readonly int uiThreadId;
        private readonly object sync = new object();
        private bool activeWorker;
        private bool hasPendingRequest;
        private string pendingTarget;
        private long pendingGeneration;
        private long generation;
        private bool disposed;

        public TargetInitializationCoordinator(Action<Action> postToUi,
            Func<string, PreparedTargetInitialization> inspect,
            Action<string, PreparedTargetInitialization, Exception> completed)
            : this(postToUi, inspect, completed, QueueOnThreadPool)
        {
        }

        internal TargetInitializationCoordinator(Action<Action> postToUi,
            Func<string, PreparedTargetInitialization> inspect,
            Action<string, PreparedTargetInitialization, Exception> completed,
            Action<Action> queueBackground)
        {
            if (postToUi == null) throw new ArgumentNullException("postToUi");
            if (inspect == null) throw new ArgumentNullException("inspect");
            if (completed == null) throw new ArgumentNullException("completed");
            if (queueBackground == null) throw new ArgumentNullException("queueBackground");
            this.postToUi = postToUi;
            this.inspect = inspect;
            this.completed = completed;
            this.queueBackground = queueBackground;
            uiThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        public void Request(string target)
        {
            RequireUiThread();
            if (String.IsNullOrWhiteSpace(target)) throw new ArgumentException("必须选择游戏目录。", "target");

            WorkItem start = null;
            lock (sync)
            {
                ThrowIfDisposed();
                generation++;
                pendingTarget = target;
                pendingGeneration = generation;
                hasPendingRequest = true;
                if (!activeWorker)
                {
                    start = TakePendingRequest();
                    activeWorker = true;
                }
            }
            if (start != null) QueueInspection(start);
        }

        public void Cancel()
        {
            RequireUiThread();
            lock (sync)
            {
                if (disposed) return;
                generation++;
                hasPendingRequest = false;
                pendingTarget = null;
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                generation++;
                hasPendingRequest = false;
                pendingTarget = null;
            }
        }

        private void QueueInspection(WorkItem work)
        {
            try
            {
                queueBackground(delegate { RunInspection(work); });
            }
            catch (Exception error)
            {
                FinishInspection(work, null, error);
            }
        }

        private void RunInspection(WorkItem work)
        {
            PreparedTargetInitialization result = null;
            Exception failure = null;
            try
            {
                using (BackgroundOperationScope.Enter(true,
                    () => { lock (sync) { return disposed || work.Generation != generation; } }, null))
                {
                    BackgroundOperationScope.Checkpoint();
                    result = inspect(work.Target);
                    BackgroundOperationScope.Checkpoint();
                }
            }
            catch (Exception error) { failure = error; }
            FinishInspection(work, result, failure);
        }

        private void FinishInspection(WorkItem work, PreparedTargetInitialization result, Exception failure)
        {
            WorkItem next = null;
            bool publish = false;
            lock (sync)
            {
                if (disposed)
                {
                    activeWorker = false;
                    return;
                }

                if (hasPendingRequest)
                {
                    next = TakePendingRequest();
                }
                else
                {
                    activeWorker = false;
                    publish = work.Generation == generation;
                }
            }

            if (next != null)
            {
                QueueInspection(next);
                return;
            }
            if (!publish) return;

            try
            {
                postToUi(delegate
                {
                    lock (sync)
                    {
                        if (disposed || work.Generation != generation) return;
                        completed(work.Target, result, failure);
                    }
                });
            }
            catch (ObjectDisposedException)
            {
                // The owning window may close between the worker finishing and BeginInvoke.
            }
            catch (InvalidOperationException)
            {
                // The owning window may have no live handle when the callback is posted.
            }
        }

        private WorkItem TakePendingRequest()
        {
            WorkItem work = new WorkItem(pendingTarget, pendingGeneration);
            hasPendingRequest = false;
            pendingTarget = null;
            return work;
        }

        private void RequireUiThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != uiThreadId)
                throw new InvalidOperationException("初始化请求只能由创建协调器的 UI 线程发出。");
        }

        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException("TargetInitializationCoordinator");
        }

        private static void QueueOnThreadPool(Action action)
        {
            if (!ThreadPool.QueueUserWorkItem(delegate { action(); }))
                throw new InvalidOperationException("无法排队游戏目录后台核验工作。");
        }

        private sealed class WorkItem
        {
            internal readonly string Target;
            internal readonly long Generation;

            internal WorkItem(string target, long requestGeneration)
            {
                Target = target;
                Generation = requestGeneration;
            }
        }
    }

    /// <summary>
    /// Strong read-only initialization boundary that records every successful path observation.
    /// Once accepted, it is owned by one thread and delegates uncached reads and ordinary writes.
    /// </summary>
    internal sealed class TargetInitializationFileOperations : IModelFileOperations
    {
        private readonly IModelFileOperations inner;
        private readonly object sync = new object();
        private readonly Dictionary<string, FileObservation> observations =
            new Dictionary<string, FileObservation>(StringComparer.OrdinalIgnoreCase);
        private int ownerThreadId;
        private bool transferred;
        private bool acceptancePending;
        private BackgroundLease backgroundLease;

        internal TargetInitializationFileOperations(IModelFileOperations inner, int initializationThreadId)
        {
            if (inner == null) throw new ArgumentNullException("inner");
            this.inner = inner;
            ownerThreadId = initializationThreadId;
        }

        public bool FileExists(string path)
        {
            BackgroundOperationScope.Checkpoint();
            bool isTransferred = RequireOwnerThread();
            if (isTransferred) return inner.FileExists(path);
            bool exists = inner.FileExists(path);
            string fingerprint = exists ? TryReadFingerprint(path) : null;
            RecordObservation(path, exists, fingerprint);
            return exists;
        }

        public byte[] ReadAllBytes(string path)
        {
            BackgroundOperationScope.Checkpoint();
            bool isTransferred = RequireOwnerThread();
            try
            {
                byte[] contents = isTransferred ? UiObservationReadScope.Read(inner, path) : inner.ReadAllBytes(path);
                if (!isTransferred) RecordObservation(path, true, Fingerprint(contents));
                return contents;
            }
            catch
            {
                if (!isTransferred)
                {
                    bool exists = false;
                    try { exists = inner.FileExists(path); }
                    catch { }
                    string fingerprint = exists ? TryReadFingerprint(path) : null;
                    RecordObservation(path, exists, fingerprint);
                }
                throw;
            }
        }

        public void WriteAllBytes(string path, byte[] contents)
        {
            RequireWritableOwnerThread();
            inner.WriteAllBytes(path, contents);
        }

        public void WriteAllText(string path, string contents)
        {
            RequireWritableOwnerThread();
            inner.WriteAllText(path, contents);
        }

        public void CreateDirectory(string path)
        {
            RequireWritableOwnerThread();
            inner.CreateDirectory(path);
        }

        public bool ReplaceContentsIfUnchanged(string targetPath, string expectedFingerprint,
            string stagedPath, byte[] recoveryContents)
        {
            RequireWritableOwnerThread();
            return inner.ReplaceContentsIfUnchanged(targetPath, expectedFingerprint, stagedPath, recoveryContents);
        }

        public void DeleteFile(string path)
        {
            RequireWritableOwnerThread();
            inner.DeleteFile(path);
        }

        internal bool TryTransferToCurrentThread(DirectoryInspectionResult originalInspection)
        {
            lock (sync)
            {
                if (transferred)
                {
                    if (!acceptancePending || ownerThreadId != Thread.CurrentThread.ManagedThreadId) return false;
                    acceptancePending = false;
                    return true;
                }
                return TransferAfterValidation(originalInspection, Thread.CurrentThread.ManagedThreadId, false);
            }
        }

        internal bool PrepareTransferToThread(DirectoryInspectionResult originalInspection, int ownerThread)
        {
            lock (sync)
            {
                if (transferred || Thread.CurrentThread.ManagedThreadId != ownerThreadId || ownerThread <= 0) return false;
                return TransferAfterValidation(originalInspection, ownerThread, true);
            }
        }

        private bool TransferAfterValidation(DirectoryInspectionResult originalInspection, int ownerThread, bool pending)
        {
                if (originalInspection == null) return false;

                DirectoryInspectionResult currentInspection;
                try { currentInspection = GameDirectoryService.Inspect(originalInspection.TargetPath); }
                catch { return false; }
                if (!SameDirectoryObservation(originalInspection, currentInspection)) return false;

                foreach (KeyValuePair<string, FileObservation> item in observations)
                {
                    bool exists;
                    try { exists = inner.FileExists(item.Key); }
                    catch { return false; }
                    if (exists != item.Value.Exists) return false;
                    if (!exists || item.Value.Fingerprint == null) continue;

                    byte[] contents;
                    try { contents = inner.ReadAllBytes(item.Key); }
                    catch { return false; }
                    if (!String.Equals(Fingerprint(contents), item.Value.Fingerprint,
                        StringComparison.OrdinalIgnoreCase)) return false;
                }

                transferred = true;
                ownerThreadId = ownerThread;
                acceptancePending = pending;
                return true;
        }

        // Only the verified owner can reserve a handoff. UI access is revoked while
        // queued/running; the same owner is restored before any UI completion callback.
        internal BackgroundLease ReserveBackgroundUse()
        {
            lock (sync)
            {
                RequireWritableOwnerThread();
                if (acceptancePending) throw new InvalidOperationException("后台核验结果尚未由界面接收。");
                if (backgroundLease != null) throw new InvalidOperationException("文件服务已有后台操作。");
                backgroundLease = new BackgroundLease(this, ownerThreadId);
                ownerThreadId = 0;
                return backgroundLease;
            }
        }

        internal sealed class BackgroundLease : IDisposable
        {
            private readonly TargetInitializationFileOperations files;
            private readonly int returnThread;
            private int workerThread;
            private bool finished;
            internal BackgroundLease(TargetInitializationFileOperations files, int returnThread)
            { this.files = files; this.returnThread = returnThread; }

            internal void Enter()
            {
                lock (files.sync)
                {
                    if (finished || workerThread != 0 || files.backgroundLease != this ||
                        Thread.CurrentThread.ManagedThreadId == returnThread)
                        throw new InvalidOperationException("后台文件服务移交状态无效。");
                    workerThread = Thread.CurrentThread.ManagedThreadId;
                    files.ownerThreadId = workerThread;
                }
            }

            public void Dispose()
            {
                lock (files.sync)
                {
                    if (finished) return;
                    int caller = Thread.CurrentThread.ManagedThreadId;
                    if ((workerThread == 0 && caller != returnThread) ||
                        (workerThread != 0 && caller != workerThread))
                        throw new InvalidOperationException("只能由本次操作的所有者归还文件服务。");
                    files.ownerThreadId = returnThread;
                    files.backgroundLease = null;
                    finished = true;
                }
            }
        }

        private void RecordObservation(string path, bool exists, string fingerprint)
        {
            string fullPath = Path.GetFullPath(path);
            lock (sync)
            {
                FileObservation previous;
                if (observations.TryGetValue(fullPath, out previous))
                {
                    if (previous.Exists != exists)
                        throw new IOException("游戏文件在初始化期间发生变化；中止状态核验：" + fullPath);
                    if (previous.Fingerprint != null && fingerprint != null &&
                        !String.Equals(previous.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("游戏文件在重复读取期间发生变化；中止状态核验：" + fullPath);
                    if (previous.Fingerprint == null && fingerprint != null)
                        previous.Fingerprint = fingerprint;
                    return;
                }
                observations.Add(fullPath, new FileObservation(exists, fingerprint));
            }
        }

        private bool RequireOwnerThread()
        {
            lock (sync)
            {
                if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
                    throw new InvalidOperationException("初始化文件服务只能由当前所有者线程访问。");
                if (acceptancePending) throw new InvalidOperationException("后台核验结果尚未由界面接收。");
                return transferred;
            }
        }

        private void RequireWritableOwnerThread()
        {
            UiObservationReadScope.DemandWrite();
            BackgroundOperationScope.DemandWrite();
            lock (sync)
            {
                if (!transferred)
                    throw new InvalidOperationException("游戏文件初始化期间处于强制只读状态。");
                if (acceptancePending) throw new InvalidOperationException("后台核验结果尚未由界面接收。");
                if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
                    throw new InvalidOperationException("初始化文件服务只能由移交后的所有者线程访问。");
            }
        }

        private static bool SameDirectoryObservation(DirectoryInspectionResult original,
            DirectoryInspectionResult current)
        {
            if (current == null) return false;
            string originalPath;
            string currentPath;
            try
            {
                originalPath = Path.GetFullPath(original.TargetPath ?? String.Empty);
                currentPath = Path.GetFullPath(current.TargetPath ?? String.Empty);
            }
            catch { return false; }
            return String.Equals(originalPath, currentPath, StringComparison.OrdinalIgnoreCase) &&
                original.DirectoryExists == current.DirectoryExists &&
                original.ModelDirectoryExists == current.ModelDirectoryExists &&
                original.ZeusExecutableExists == current.ZeusExecutableExists;
        }

        private string TryReadFingerprint(string path)
        {
            try { return Fingerprint(inner.ReadAllBytes(path)); }
            catch { return null; }
        }

        private static string Fingerprint(byte[] contents)
        {
            if (contents == null) return null;
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(contents);
                return BitConverter.ToString(hash).Replace("-", String.Empty);
            }
        }

        private sealed class FileObservation
        {
            internal readonly bool Exists;
            internal string Fingerprint;

            internal FileObservation(bool exists, string fingerprint)
            {
                Exists = exists;
                Fingerprint = fingerprint;
            }
        }
    }
}
