using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            SingleInstanceGuard instance;
            bool acquired;
            try { acquired = SingleInstanceGuard.TryAcquire(out instance); }
            catch (Exception error)
            {
                MessageBox.Show("无法核验程序是否已在运行：" + error.Message,
                    "宙斯与波塞冬游戏工具0.2-beta", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (!acquired)
            {
                MessageBox.Show("宙斯与波塞冬游戏工具已在运行，请使用已打开的窗口。",
                    "宙斯与波塞冬游戏工具0.2-beta", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (instance) Run(args);
        }

        private static void Run(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            DirectoryInspectionResult initialTarget = GameDirectoryService.DetectFromApplicationDirectory(Application.ExecutablePath);
            if (!initialTarget.ModelDirectoryExists && !initialTarget.ZeusExecutableExists)
            {
                initialTarget = null;
            }

            string[] supplied = args ?? new string[0];
            string[] known = { "--production-candidate-test", "--granary-candidate-test" };
            bool valid = supplied.Distinct(StringComparer.Ordinal).Count() == supplied.Length &&
                supplied.All(value => known.Contains(value, StringComparer.Ordinal)) &&
                !(supplied.Contains("--production-candidate-test", StringComparer.Ordinal) &&
                  supplied.Contains("--granary-candidate-test", StringComparer.Ordinal));
            if (!valid)
            {
                MessageBox.Show(supplied.Contains("--resolution-candidate-test", StringComparer.Ordinal)
                    ? "请在“汉化与显示”页调整分辨率与慢动画修复。"
                    : "命令行参数无效。可无参数启动全部已登记功能；兼容参数为 --production-candidate-test 或 --granary-candidate-test。",
                    "宙斯与波塞冬游戏工具0.2-beta", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            bool productionCandidateTesting = valid && supplied.Contains("--production-candidate-test", StringComparer.Ordinal);
            bool granaryCandidateTesting = valid && supplied.Contains("--granary-candidate-test", StringComparer.Ordinal);
            Application.Run(new MainForm(initialTarget, false,
                productionCandidateTesting, granaryCandidateTesting, true));
        }
    }
}
