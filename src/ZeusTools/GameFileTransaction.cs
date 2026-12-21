using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Globalization;
using System.Web.Script.Serialization;
using System.Linq;

namespace ZeusTweaker
{
    public sealed class GameFileChangeSnapshot
    {
        public string RelativePath { get; private set; }
        internal byte[] InputBytes { get; private set; }
        internal byte[] OutputBytes { get; private set; }

        public GameFileChangeSnapshot(string relativePath, byte[] inputBytes, byte[] outputBytes)
        {
            if (inputBytes == null || outputBytes == null) throw new ArgumentNullException();
            RelativePath = relativePath;
            InputBytes = (byte[])inputBytes.Clone();
            OutputBytes = (byte[])outputBytes.Clone();
        }
    }

    public sealed class GameFileTransactionResult
    {
        public bool Succeeded { get; private set; }
        public bool TargetMatchesExpectedState { get; private set; }
        public string Message { get; private set; }
        public ReadOnlyCollection<string> ChangedFiles { get; private set; }
        public ReadOnlyCollection<string> RestoredFiles { get; private set; }
        public ReadOnlyCollection<string> ResidualFiles { get; private set; }

        internal GameFileTransactionResult(bool succeeded, bool matches, string message,
            IList<string> changed, IList<string> restored, IList<string> residual)
        {
            Succeeded = succeeded;
            TargetMatchesExpectedState = matches;
            Message = message;
            ChangedFiles = new ReadOnlyCollection<string>(new List<string>(changed));
            RestoredFiles = new ReadOnlyCollection<string>(new List<string>(restored));
            ResidualFiles = new ReadOnlyCollection<string>(new List<string>(residual));
        }
    }

    public sealed class GameFileExportResult
    {
        public bool Succeeded { get; private set; }
        public string Message { get; private set; }
        public string ExportDirectory { get; private set; }
        public ReadOnlyCollection<string> ExportedFiles { get; private set; }
        public ReadOnlyCollection<string> ResidualFiles { get; private set; }

        internal GameFileExportResult(bool succeeded, string message, string exportDirectory,
            IList<string> exportedFiles, IList<string> residualFiles)
        {
            Succeeded = succeeded;
            Message = message;
            ExportDirectory = exportDirectory;
            ExportedFiles = new ReadOnlyCollection<string>(new List<string>(exportedFiles));
            ResidualFiles = new ReadOnlyCollection<string>(new List<string>(residualFiles));
        }
    }

    /// <summary>Target-bound CAS commits with transient staging and in-memory recovery.</summary>
    public sealed class GameFileTransaction
    {
        private readonly IModelFileOperations files;
        private readonly IGameProcessInspector processes;
        private readonly bool captureBeforeUse;
        public string TargetDirectory { get; private set; }

        public GameFileTransaction(string targetDirectory, IModelFileOperations files,
            IGameProcessInspector processes)
            : this(targetDirectory, files, processes, true)
        {
        }

        private GameFileTransaction(string targetDirectory, IModelFileOperations files,
            IGameProcessInspector processes, bool captureBeforeUse)
        {
            if (files == null || processes == null) throw new ArgumentNullException();
            TargetDirectory = Path.GetFullPath(targetDirectory);
            this.files = files;
            this.processes = processes;
            this.captureBeforeUse = captureBeforeUse;
            EnsureSafe(TargetDirectory);
        }

        internal GameFileTransaction ForRecovery()
        {
            return new GameFileTransaction(TargetDirectory, files, processes, false);
        }

        public GameFileTransactionResult ApplyAtomically(string operation,
            IEnumerable<GameFileChangeSnapshot> changes)
        {
            return UnifiedInstallationTransaction.ApplyExisting(TargetDirectory, operation, changes, files, processes, captureBeforeUse);
        }

        public GameFileExportResult ExportAtomically(string operation, IEnumerable<GameFileChangeSnapshot> changes,
            string destinationParent)
        {
            List<string> exported = new List<string>();
            List<string> residual = new List<string>();
            List<string> createdFiles = new List<string>();
            List<string> createdDirectories = new List<string>();
            string exportDirectory = null;
            string manifestPath = null;
            try
            {
                if (String.IsNullOrWhiteSpace(operation)) throw new ArgumentException("导出操作名称不能为空。", "operation");
                if (String.IsNullOrWhiteSpace(destinationParent)) throw new ArgumentNullException("destinationParent");
                List<GameFileChangeSnapshot> normalized = NormalizeChanges(changes);
                if (normalized.Count == 0) throw new InvalidOperationException("方案没有文件差异；没有生成导出目录。");
                foreach (GameFileChangeSnapshot change in normalized)
                {
                    string target = ResolveTargetPath(change.RelativePath);
                    if (!files.FileExists(target) ||
                        !String.Equals(ModelEditService.Sha256(files.ReadAllBytes(target)),
                            ModelEditService.Sha256(change.InputBytes), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("方案预览后目标文件发生变化；拒绝导出过期计划：" + change.RelativePath);
                }
                string parent = Path.GetFullPath(destinationParent);
                if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("请选择已存在的导出父目录。");
                string targetRoot = TargetDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (String.Equals(parent, TargetDirectory, StringComparison.OrdinalIgnoreCase) ||
                    parent.StartsWith(targetRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("方案导出目录必须位于当前游戏目录之外。");
                EnsureSafe(parent);
                string safeOperation = new String(operation.Where(character => Char.IsLetterOrDigit(character) || character == '-' || character == '_').Take(36).ToArray());
                if (String.IsNullOrEmpty(safeOperation)) safeOperation = "profile";
                exportDirectory = Path.Combine(parent, "ZeusTweaker-" + safeOperation + "-" + Guid.NewGuid().ToString("N"));
                EnsureSafe(exportDirectory);
                files.CreateDirectory(exportDirectory);
                createdDirectories.Add(exportDirectory);

                List<Dictionary<string, object>> manifestFiles = new List<Dictionary<string, object>>();
                foreach (GameFileChangeSnapshot change in normalized)
                {
                    string outputPath = Path.GetFullPath(Path.Combine(exportDirectory,
                        change.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                    string exportRoot = exportDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (!outputPath.StartsWith(exportRoot, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("导出相对路径逃逸输出目录：" + change.RelativePath);
                    if (String.Equals(Path.GetFileName(outputPath), "ZeusTweaker-profile-export-manifest.json", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("方案差异路径与导出清单保留名冲突。");
                    EnsureSafe(Path.GetDirectoryName(outputPath));
                    string outputParent = Path.GetDirectoryName(outputPath);
                    if (!Directory.Exists(outputParent)) createdDirectories.Add(outputParent);
                    files.CreateDirectory(Path.GetDirectoryName(outputPath));
                    EnsureSafe(outputPath);
                    createdFiles.Add(outputPath);
                    files.WriteAllBytes(outputPath, change.OutputBytes);
                    if (!files.FileExists(outputPath) ||
                        !String.Equals(ModelEditService.Sha256(files.ReadAllBytes(outputPath)),
                            ModelEditService.Sha256(change.OutputBytes), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("方案导出文件指纹复核失败：" + change.RelativePath);
                    exported.Add(change.RelativePath);
                    manifestFiles.Add(new Dictionary<string, object>
                    {
                        { "relative_path", change.RelativePath },
                        { "input_sha256", ModelEditService.Sha256(change.InputBytes) },
                        { "output_sha256", ModelEditService.Sha256(change.OutputBytes) }
                    });
                }
                Dictionary<string, object> manifest = new Dictionary<string, object>
                {
                    { "schema_version", 1 }, { "target_directory", TargetDirectory },
                    { "operation", operation }, { "created_utc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) },
                    { "files", manifestFiles.ToArray() }
                };
                manifestPath = Path.Combine(exportDirectory, "ZeusTweaker-profile-export-manifest.json");
                EnsureSafe(manifestPath);
                createdFiles.Add(manifestPath);
                files.WriteAllText(manifestPath, ReadableJson.Format(new JavaScriptSerializer().Serialize(manifest)));
                Dictionary<string, object> writtenManifest = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(manifestPath)) as Dictionary<string, object>;
                if (writtenManifest == null || !String.Equals(Convert.ToString(writtenManifest["target_directory"], CultureInfo.InvariantCulture),
                    TargetDirectory, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("方案导出清单写入或目录绑定校验失败。");
                return new GameFileExportResult(true, "完整方案已导出；所有差异文件和目录绑定清单均已逐一校验，游戏目录未改变。",
                    exportDirectory, exported, residual);
            }
            catch (Exception error)
            {
                if (!String.IsNullOrEmpty(exportDirectory) && Directory.Exists(exportDirectory))
                {
                    try
                    {
                        EnsureNoReparseBelow(exportDirectory);
                        foreach (string file in createdFiles.Distinct(StringComparer.OrdinalIgnoreCase))
                        {
                            try { if (files.FileExists(file)) files.DeleteFile(file); }
                            catch (Exception cleanupError) { residual.Add(file + "（清理失败：" + cleanupError.Message + "）"); }
                        }
                        foreach (string directory in createdDirectories.Distinct(StringComparer.OrdinalIgnoreCase)
                            .OrderByDescending(item => item.Length))
                        {
                            try { if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0) Directory.Delete(directory); }
                            catch (Exception cleanupError) { residual.Add(directory + "（清理失败：" + cleanupError.Message + "）"); }
                        }
                        if (Directory.Exists(exportDirectory) && Directory.GetFileSystemEntries(exportDirectory).Length == 0)
                            Directory.Delete(exportDirectory);
                        else if (Directory.Exists(exportDirectory)) residual.Add(exportDirectory + "（仍有未清理内容）");
                    }
                    catch (Exception cleanupError) { residual.Add(exportDirectory + "（输出目录清理失败：" + cleanupError.Message + "）"); }
                }
                return new GameFileExportResult(false, "完整方案导出失败；" + (residual.Count == 0 ? "已清理不完整输出。" : "残留文件需手动处理：" + String.Join("；", residual.ToArray())) +
                    "原因：" + error.Message, exportDirectory, exported, residual);
            }
        }

        private static void EnsureNoReparseBelow(string directory)
        {
            if (!Directory.Exists(directory)) return;
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("拒绝递归删除 junction 或符号链接目录。");
            foreach (string entry in Directory.GetFileSystemEntries(directory))
            {
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("拒绝递归删除含有 junction 或符号链接的导出目录。");
                if ((File.GetAttributes(entry) & FileAttributes.Directory) != 0) EnsureNoReparseBelow(entry);
            }
        }

        private void WriteVerifiedStage(string path, byte[] bytes, IList<string> stages)
        {
            EnsureSafe(path);
            if (files.FileExists(path)) throw new IOException("临时路径已存在：" + path);
            stages.Add(path);
            files.WriteAllBytes(path, bytes);
            EnsureSafe(path);
            if (!Matches(path, bytes)) throw new IOException("临时文件指纹不符：" + path);
        }

        private bool Matches(string path, byte[] bytes)
        {
            EnsureSafe(path);
            return files.FileExists(path) && String.Equals(ModelEditService.Sha256(files.ReadAllBytes(path)),
                ModelEditService.Sha256(bytes), StringComparison.OrdinalIgnoreCase);
        }

        private void RequireStoppedGame()
        {
            if (processes.IsRunning(Path.Combine(TargetDirectory, "Zeus.exe")))
                throw new IOException("目标游戏正在运行或进程路径无法核验；无法提交修改。");
        }

        private List<GameFileChangeSnapshot> NormalizeChanges(IEnumerable<GameFileChangeSnapshot> changes)
        {
            if (changes == null) throw new ArgumentNullException("changes");
            Dictionary<string, GameFileChangeSnapshot> unique = new Dictionary<string, GameFileChangeSnapshot>(StringComparer.OrdinalIgnoreCase);
            foreach (GameFileChangeSnapshot change in changes)
            {
                if (change == null) throw new InvalidDataException("事务包含空文件项。");
                string relative = NormalizeRelativePath(change.RelativePath);
                ResolveTargetPath(relative);
                if (unique.ContainsKey(relative)) throw new InvalidDataException("事务包含重复目标：" + relative);
                unique.Add(relative, new GameFileChangeSnapshot(relative, change.InputBytes, change.OutputBytes));
                if (unique.Count > 1000) throw new InvalidDataException("单次事务文件数超出上限。");
            }
            return unique.Values.Where(change => !change.InputBytes.SequenceEqual(change.OutputBytes))
                .OrderBy(change => change.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private string ResolveTargetPath(string relative)
        {
            string full = Path.GetFullPath(Path.Combine(TargetDirectory, NormalizeRelativePath(relative).Replace('/', Path.DirectorySeparatorChar)));
            string root = TargetDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("事务路径逃逸目标目录。");
            EnsureSafe(full);
            return full;
        }

        private static string NormalizeRelativePath(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new InvalidDataException("事务相对路径为空。");
            string path = value.Replace('\\', '/');
            if (Path.IsPathRooted(path) || path.Contains(":") || path.IndexOf('\0') >= 0 ||
                path.Split('/').Any(part => part.Length == 0 || part == "." || part == ".."))
                throw new InvalidDataException("事务路径必须是普通相对路径。");
            return path;
        }

        private static void EnsureSafe(string path)
        {
            if (ExecutablePatchService.HasReparsePointInPath(path))
                throw new InvalidDataException("事务路径包含 junction 或符号链接：" + path);
        }
    }
}
