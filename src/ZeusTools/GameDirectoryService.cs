using System;
using System.IO;

namespace ZeusTweaker
{
    public sealed class DirectoryInspectionResult
    {
        public string TargetPath { get; private set; }
        public bool DirectoryExists { get; private set; }
        public bool ModelDirectoryExists { get; private set; }
        public bool ZeusExecutableExists { get; private set; }
        public string Diagnostic { get; private set; }

        public bool IsComplete
        {
            get { return DirectoryExists && ModelDirectoryExists && ZeusExecutableExists; }
        }

        internal DirectoryInspectionResult(string targetPath, bool directoryExists, bool modelDirectoryExists, bool zeusExecutableExists, string diagnostic)
        {
            TargetPath = targetPath;
            DirectoryExists = directoryExists;
            ModelDirectoryExists = modelDirectoryExists;
            ZeusExecutableExists = zeusExecutableExists;
            Diagnostic = diagnostic;
        }
    }

    public static class GameDirectoryService
    {
        public static DirectoryInspectionResult Inspect(string directoryPath)
        {
            if (String.IsNullOrWhiteSpace(directoryPath))
            {
                return new DirectoryInspectionResult(String.Empty, false, false, false, "尚未选择游戏目录。");
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(directoryPath);
            }
            catch (Exception ex)
            {
                return new DirectoryInspectionResult(directoryPath, false, false, false, "目录路径无效：" + ex.Message);
            }

            bool directoryExists = Directory.Exists(fullPath);
            bool modelExists = directoryExists && Directory.Exists(Path.Combine(fullPath, "Model"));
            bool executableExists = directoryExists && File.Exists(Path.Combine(fullPath, "Zeus.exe"));
            string diagnostic;

            if (!directoryExists)
            {
                diagnostic = "目标目录不存在；请选择有效的游戏目录。";
            }
            else if (!modelExists && !executableExists)
            {
                diagnostic = "目录中未找到 Model 文件夹或 Zeus.exe；此目录尚不能识别为游戏目录。";
            }
            else if (!modelExists || !executableExists)
            {
                diagnostic = "目录仅找到部分游戏文件；缺少的项目已标出，尚不能作为完整目标。";
            }
            else
            {
                diagnostic = "已找到 Model 文件夹和 Zeus.exe。";
            }

            return new DirectoryInspectionResult(fullPath, directoryExists, modelExists, executableExists, diagnostic);
        }

        public static DirectoryInspectionResult DetectFromApplicationDirectory(string executablePath)
        {
            if (String.IsNullOrWhiteSpace(executablePath))
            {
                return Inspect(String.Empty);
            }

            try
            {
                string applicationDirectory = Path.GetDirectoryName(Path.GetFullPath(executablePath));
                return Inspect(applicationDirectory);
            }
            catch (Exception ex)
            {
                return new DirectoryInspectionResult(executablePath, false, false, false, "无法检查工具所在目录：" + ex.Message);
            }
        }
    }
}
