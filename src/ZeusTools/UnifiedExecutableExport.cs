using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    internal static class UnifiedExecutableExport
    {
        internal static string Write(ZeusApplicationService app, UnifiedPendingChanges pending, UnifiedPendingPlan plan, string file)
        {
            string destination = Path.GetFullPath(file);
            string root = Path.GetFullPath(app.TargetDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("EXE 导出路径不能位于目标游戏目录中。");
            string directory = Path.GetDirectoryName(destination);
            string manifest = Path.Combine(directory, "ZeusTools-exe-export-manifest.json");
            string source = Path.Combine(app.TargetDirectory, "Zeus.exe");
            EnsureOrdinary(source); EnsureOrdinary(destination); EnsureOrdinary(manifest);
            var files = app.OperationFiles;
            if (files.FileExists(destination) || files.FileExists(manifest))
                throw new IOException("导出文件或清单已存在；请选择新的文件夹或文件名。");
            if (ModelEditService.Sha256(files.ReadAllBytes(source)) != plan.ExecutableFingerprint)
                throw new IOException("检查后 EXE 已变化；请重新检查，没有导出。");
            byte[] output = pending.GetExecutableOutput(plan);
            string hash = ModelEditService.Sha256(output);
            bool wroteExe = false, wroteManifest = false;
            try
            {
                files.CreateDirectory(directory);
                EnsureOrdinary(destination); EnsureOrdinary(manifest);
                // CreateNew preserves another process's file if it appears after the checks.
                using (var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { wroteExe = true; stream.Write(output, 0, output.Length); }
                EnsureOrdinary(destination); EnsureOrdinary(manifest);
                if (ModelEditService.Sha256(files.ReadAllBytes(destination)) != hash) throw new IOException("导出 EXE 校验失败。");
                string metadata = new JavaScriptSerializer().Serialize(new Dictionary<string, object>
                {
                    { "tool", "宙斯与波塞冬游戏工具0.2-beta" }, { "operation", "export" },
                    { "source_sha256", plan.ExecutableFingerprint }, { "output_sha256", hash },
                    { "source_directory", app.TargetDirectory }, { "pending_revision", plan.Revision },
                    { "other_planned_files", plan.ChangedFiles.Where(path => path != "Zeus.exe").ToArray() },
                    { "notice", "仅导出EXE；其他配套文件未导出，当前游戏目录未改变。" }
                });
                using (var stream = new FileStream(manifest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
                { wroteManifest = true; writer.Write(metadata); }
            }
            catch (Exception failure)
            {
                var remaining = new List<string>();
                if (wroteExe) Cleanup(destination, remaining);
                if (wroteManifest) Cleanup(manifest, remaining);
                throw new IOException("EXE 导出失败，当前游戏目录未改变。" + (remaining.Count == 0 ? "已清理本次不完整导出。" :
                    "需人工处理的残留：" + String.Join("；", remaining.ToArray())) + " " + failure.Message, failure);
            }
            return "已导出 EXE 与适配清单；当前游戏目录未改变。汉化和组件等配套文件需按同一方案另行处理。";
        }
        private static void EnsureOrdinary(string path)
        { if (ExecutablePatchService.HasReparsePointInPath(path)) throw new IOException("导出或来源路径含符号链接 / junction，请使用普通目录。"); }
        private static void Cleanup(string path, IList<string> remaining)
        {
            try { EnsureOrdinary(path); File.Delete(path); }
            catch { remaining.Add(path); }
        }
    }
}
