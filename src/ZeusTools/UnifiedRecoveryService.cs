using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    public enum UnifiedRecoveryKind { KeepLocalizationAndFixes, Original }

    public sealed class UnifiedRecoveryPreparation
    {
        public UnifiedRecoveryKind Kind { get; internal set; }
        public bool CanApply { get; internal set; }
        public bool HasChanges { get; internal set; }
        public string Preview { get; internal set; }
        public ReadOnlyCollection<string> Issues { get; internal set; }
        public ReadOnlyCollection<string> Conflicts { get; internal set; }
        public ReadOnlyCollection<string> ChangedFiles { get; internal set; }
        internal UnifiedRecoveryService Owner;
        internal ManagedOriginalResetPreparation Managed;
        internal UnifiedInstallPlan Installation;
        internal bool Consumed;
    }

    // Recovery intent is composed before committing. No recovery action chains
    // independent Apply calls or invents missing first-use snapshots.
    public sealed class UnifiedRecoveryService
    {
        private readonly ZeusApplicationService application;
        public UnifiedRecoveryService(ZeusApplicationService application)
        {
            if (application == null) throw new ArgumentNullException("application");
            this.application = application;
        }

        public UnifiedRecoveryPreparation PrepareKeepLocalizationAndFixes()
        {
            UnifiedRecoveryPreparation result = NewPreparation(UnifiedRecoveryKind.KeepLocalizationAndFixes);
            try
            {
                RequireNoInterruptedOperation();
                result.Managed = new ManagedOriginalResetService(application).Prepare();
                result.Issues = result.Managed.Issues;
                result.HasChanges = result.Managed.HasChanges;
                result.CanApply = result.Managed.CanApply;
                result.ChangedFiles = ChangedPaths(result.Managed.PreparedProfile);
                result.Preview = "保留【汉化与修复】当前已应用的设置，将【修改与扩展】【自定义编辑】还原为原版值。" +
                    Environment.NewLine + result.Managed.Preview;
            }
            catch (Exception error) { Block(result, error); }
            return result;
        }

        public UnifiedRecoveryPreparation PrepareOriginal(IEnumerable<string> approvedPaths = null)
        {
            UnifiedRecoveryPreparation result = NewPreparation(UnifiedRecoveryKind.Original);
            try
            {
                RequireNoInterruptedOperation();
                ManagedOriginalResetPreparation managed = new ManagedOriginalResetService(application).Prepare();
                ProfilePreparation profile = managed.PreparedProfile;
                if (managed.Issues.Count != 0 || profile == null)
                    throw new InvalidDataException(String.Join(Environment.NewLine, managed.Issues.ToArray()));
                if (profile.ExecutablePlans.Count != 1)
                    throw new InvalidDataException("原版恢复缺少唯一的 EXE 组合计划。");
                ExecutablePatchPlan executable = profile.ExecutablePlans[0];
                UnifiedInstallerService installer = new UnifiedInstallerService(application.TargetDirectory);
                UnifiedInstallPlan plan = installer.Preview(new UnifiedTargetState(), approvedPaths ?? new string[0]);
                result.Installation = plan;
                result.Conflicts = plan.Conflicts;
                if (plan.Errors.Count != 0) throw new InvalidDataException(String.Join(Environment.NewLine, plan.Errors.ToArray()));
                UnifiedCapturedFile captured;
                if (!plan.Captured.TryGetValue("Zeus.exe", out captured) || captured.Hash != executable.InputFingerprint)
                    throw new IOException("生成恢复预览期间 EXE 已变化；请重新读取。");
                string reason;
                if (!profile.VerifyInputsCurrent(out reason)) throw new IOException("恢复预览输入已变化：" + reason);

                UnifiedFileTransition rendered;
                byte[] input = plan.Files.TryGetValue("Zeus.exe", out rendered) ? rendered.After : executable.InputBytes;
                byte[] original = ExecutablePatchService.CreateCombinedPlan(input, ExecutablePatchCatalog.ForEngGog(), executable.TargetVariants).OutputBytes;
                if (ModelEditService.Sha256(original) != ExecutablePatchCatalog.EngGogBaselineSha256)
                    throw new InvalidDataException("最终 EXE 不匹配登记的 GOG 原版；没有生成恢复计划。");
                UnifiedInstallPlanComposition.AddTransition(application, plan, "Zeus.exe", executable.InputBytes, original, "exe");
                if (profile.ModelPlan != null)
                {
                    foreach (ModelBatchFileChange file in profile.ModelPlan.FileChanges)
                        UnifiedInstallPlanComposition.AddTransition(application, plan, file.RelativePath, file.InputBytes, file.OutputBytes, "modification");
                    UnifiedInstallPlanComposition.CaptureModelInputs(application, plan, profile.ModelPlan);
                }
                // Restoring an existing installation cannot establish first-use history.
                plan.CaptureInitial = false;
                plan.Operation = "restore_original";
                result.HasChanges = plan.Files.Count != 0;
                if (result.HasChanges) UnifiedInstallPlanComposition.UpdateExecutableMetadata(plan, original);
                else plan.StateChanged = false;
                plan.CanApply = result.HasChanges && plan.Conflicts.Count == 0;
                result.CanApply = plan.CanApply;
                result.ChangedFiles = ReadOnly(plan.Files.Keys.OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
                plan.Description = "还原原版：" + plan.Files.Count + " 个文件变化。";
                var lines = new List<string> {
                    "将本工具管理的 EXE、汉化与显示资源、玩法及自定义数值还原为 GOG 原版。",
                    "保留存档、自制冒险及未管理文件；不修复未知或损坏的 Model 文件。",
                    "关闭数据上限翻倍不会转换存档；扩容存档无法用原版读取。",
                    plan.Description
                };
                if (!result.HasChanges) lines.Add("当前已是受管理范围的原版状态；没有需要写入的文件。");
                lines.AddRange(result.ChangedFiles.Select(p => "还原：" + p));
                lines.AddRange(plan.Warnings);
                if (plan.Conflicts.Count != 0) lines.Add("以下外部资源需明确批准后重新预览：" + String.Join("；", plan.Conflicts.ToArray()));
                result.Preview = String.Join(Environment.NewLine, lines.ToArray());
                UnifiedInstallationTransaction.ValidateOperationPaths(application.TargetDirectory, plan.Files.Values, false, plan.ConfigBackup);
            }
            catch (Exception error) { Block(result, error); }
            return result;
        }

        public UnifiedOperationResult Apply(UnifiedRecoveryPreparation preparation)
        {
            if (preparation == null || !Object.ReferenceEquals(preparation.Owner, this) || preparation.Consumed || !preparation.CanApply)
                return Failure("恢复计划无效、已使用或尚未通过预检；没有写入。");
            preparation.Consumed = true;
            try
            {
                RequireNoInterruptedOperation();
                if (preparation.Kind == UnifiedRecoveryKind.KeepLocalizationAndFixes)
                {
                    ProfileApplyResult result = preparation.Managed.Apply(application.CreateFileTransaction());
                    return new UnifiedOperationResult { Succeeded = result.Succeeded, Message = result.Message };
                }
                return new UnifiedInstallerService(application.TargetDirectory).Apply(preparation.Installation);
            }
            catch (Exception error) { return Failure("恢复未完成：" + error.Message); }
        }

        private void RequireNoInterruptedOperation()
        {
            if (UnifiedInstallationTransaction.NeedsRecovery(application.TargetDirectory))
                throw new IOException("请先恢复未完成操作，再选择还原方案。");
        }
        private UnifiedRecoveryPreparation NewPreparation(UnifiedRecoveryKind kind)
        {
            return new UnifiedRecoveryPreparation { Owner = this, Kind = kind, Preview = String.Empty,
                Issues = ReadOnly(new string[0]), Conflicts = ReadOnly(new string[0]), ChangedFiles = ReadOnly(new string[0]) };
        }
        private static ReadOnlyCollection<string> ChangedPaths(ProfilePreparation profile)
        {
            var paths = new List<string>();
            if (profile != null)
            {
                if (profile.ModelPlan != null) paths.AddRange(profile.ModelPlan.FileChanges.Select(f => f.RelativePath));
                if (profile.ExecutablePlans.Any(p => p.InputFingerprint != p.OutputFingerprint)) paths.Add("Zeus.exe");
            }
            return ReadOnly(paths.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        }
        private static void Block(UnifiedRecoveryPreparation result, Exception error)
        {
            if (error is OperationCanceledException) throw error;
            result.CanApply = false;
            result.Issues = ReadOnly(new[] { error.Message });
            result.Preview = "无法生成恢复计划：" + error.Message;
        }
        private static ReadOnlyCollection<string> ReadOnly(IEnumerable<string> values)
        { return new ReadOnlyCollection<string>(values.ToList()); }
        private static UnifiedOperationResult Failure(string message)
        { return new UnifiedOperationResult { Succeeded = false, Message = message }; }
    }

    // Shared by ordinary pending changes and recovery: one captured input and
    // one final output for each path, preserving the same preflight metadata.
    internal static class UnifiedInstallPlanComposition
    {
        internal static void AddTransition(ZeusApplicationService application, UnifiedInstallPlan plan,
            string path, byte[] before, byte[] after, string category)
        {
            string beforeHash = before == null ? null : ModelEditService.Sha256(before);
            string afterHash = after == null ? null : ModelEditService.Sha256(after);
            UnifiedCapturedFile captured;
            if (!plan.Captured.TryGetValue(path, out captured))
            {
                captured = new UnifiedCapturedFile { Hash = beforeHash, Length = before == null ? 0 : before.Length,
                    ReadOnly = UnifiedInstallationTransaction.IsReadOnly(UnifiedInstallationTransaction.Resolve(application.TargetDirectory, path)) };
                plan.Captured[path] = captured;
            }
            else if (captured.Hash != beforeHash) throw new IOException("同一文件的组合输入不一致：" + path);
            if (beforeHash == afterHash) { plan.Files.Remove(path); return; }
            plan.Files[path] = new UnifiedFileTransition { Path = path, Before = before, After = after, AfterHash = afterHash,
                BeforeReadOnly = captured.ReadOnly, AfterReadOnly = captured.ReadOnly, Category = category };
        }

        internal static void CaptureModelInputs(ZeusApplicationService application, UnifiedInstallPlan plan, ModelEditBatchPlan inputs)
        {
            foreach (ModelBatchInputFileSnapshot input in inputs.InputFiles)
            {
                byte[] bytes = application.OperationFiles.ReadAllBytes(Path.Combine(application.TargetDirectory, input.RelativePath));
                if (ModelEditService.Sha256(bytes) != input.InputFingerprint) throw new IOException("检查期间 Model 已发生变化：" + input.RelativePath);
                plan.Captured[input.RelativePath] = new UnifiedCapturedFile { Hash = input.InputFingerprint, Length = bytes.Length,
                    ReadOnly = UnifiedInstallationTransaction.IsReadOnly(UnifiedInstallationTransaction.Resolve(application.TargetDirectory, input.RelativePath)) };
            }
        }

        internal static void UpdateExecutableMetadata(UnifiedInstallPlan plan, byte[] bytes)
        {
            if (plan.NextState == null) throw new InvalidDataException("组合安装计划缺少恢复状态元数据。");
            string hash = ModelEditService.Sha256(bytes);
            Dictionary<string, object> managed = UnifiedInstallationTransaction.Map(plan.NextState, "managed_files", false);
            managed["Zeus.exe"] = new Dictionary<string, object> { { "category", "exe" }, { "sha256", hash } };
            Dictionary<string, object> live = UnifiedInstallationTransaction.Map(plan.NextState, "managed_paths", false);
            live["Zeus.exe"] = new Dictionary<string, object> { { "category", "exe" }, { "sha256", hash }, { "exists", true } };
            plan.StateChanged = true;
        }
    }
}
