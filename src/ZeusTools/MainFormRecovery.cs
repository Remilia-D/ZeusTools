using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal sealed partial class MainForm
    {
        private sealed class RecoveryAvailability
        {
            internal BeforeUseBackupAvailability BeforeUse;
            internal string BeforeUseError;
            internal bool Interrupted;
        }

        private static RecoveryAvailability ReadRecoveryAvailability(string root)
        {
            // A broken historical backup must not hide the interrupted-write recovery path.
            var result = new RecoveryAvailability { Interrupted = UnifiedInstallationTransaction.NeedsRecovery(root) };
            try { result.BeforeUse = new BeforeUseSnapshotService(root).Inspect(); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { result.BeforeUseError = "无法读取使用前备份：" + error.Message; }
            return result;
        }

        private void ShowRecoveryMaintenance()
        {
            if (UiOperationRunner.IsBusy(this) || initializationPending) return;
            if (String.IsNullOrWhiteSpace(targetPath.Text))
            {
                using (var empty = new RecoveryMaintenanceDialog(RecoveryMaintenanceCatalog.NormalActions
                    .Select(action => new RecoveryMaintenanceOption(action, false, "请先选择游戏目录。"))))
                    empty.ShowDialog(this);
                return;
            }
            string root = targetPath.Text;
            long generation = targetGeneration;
            UiOperationRunner.RunReadOnly(this, "正在读取恢复记录…", text => interactionStatus.Text = text,
                () => ReadRecoveryAvailability(root),
                delegate(RecoveryAvailability availability, Exception error)
                {
                    if (generation != targetGeneration) return;
                    if (error != null) { interactionStatus.Text = "无法读取恢复记录：" + error.Message; return; }
                    bool supported = activeApplication != null && modelPageAvailable && exePageAvailable;
                    string blocked = availability.Interrupted ? "请先处理上方的未完成操作。" :
                        "当前版本或文件不支持此恢复；请读取刷新后查看状态。";
                    bool before = availability.BeforeUse != null && availability.BeforeUse.CanRestore && !availability.Interrupted;
                    var options = new[] {
                        new RecoveryMaintenanceOption(RecoveryMaintenanceAction.RestoreBeforeUse,
                            before ? availability.BeforeUse.Description : null, before,
                            availability.Interrupted ? blocked : availability.BeforeUse == null
                                ? availability.BeforeUseError : availability.BeforeUse.Reason),
                        new RecoveryMaintenanceOption(RecoveryMaintenanceAction.KeepLocalizationAndRepairs,
                            supported && !availability.Interrupted, blocked),
                        new RecoveryMaintenanceOption(RecoveryMaintenanceAction.RestoreOriginal,
                            supported && !availability.Interrupted, blocked)
                    };
                    var interrupted = availability.Interrupted ? new RecoveryMaintenanceOption(
                        RecoveryMaintenanceAction.RecoverInterruptedOperation, true, null) : null;
                    RecoveryMaintenanceAction selected;
                    using (var dialog = new RecoveryMaintenanceDialog(options, interrupted))
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK) return;
                        selected = dialog.SelectedAction;
                    }
                    if (generation != targetGeneration) return;
                    if (selected == RecoveryMaintenanceAction.RestoreBeforeUse)
                        BeginRestoreBeforeUse(root, generation, new string[0]);
                    else if (selected == RecoveryMaintenanceAction.RecoverInterruptedOperation)
                        BeginRecoverInterruptedOperation(root, generation);
                    else if (selected == RecoveryMaintenanceAction.KeepLocalizationAndRepairs ||
                        selected == RecoveryMaintenanceAction.RestoreOriginal)
                        BeginPrepareRecovery(selected, new string[0]);
                });
        }

        private void BeginPrepareRecovery(RecoveryMaintenanceAction action, string[] approvedPaths)
        {
            if (UiOperationRunner.IsBusy(this) || activeApplication == null) return;
            ZeusApplicationService application = activeApplication;
            long generation = targetGeneration;
            var service = new UnifiedRecoveryService(application);
            string title = RecoveryMaintenanceCatalog.Name(action);
            UiOperationRunner.RunReadOnly(this, "正在准备" + title + "预览…", text => interactionStatus.Text = text,
                () => action == RecoveryMaintenanceAction.KeepLocalizationAndRepairs
                    ? service.PrepareKeepLocalizationAndFixes() : service.PrepareOriginal(approvedPaths),
                delegate(UnifiedRecoveryPreparation preparation, Exception error)
                {
                    if (generation != targetGeneration || !Object.ReferenceEquals(application, activeApplication)) return;
                    if (error != null) { interactionStatus.Text = "恢复预览未完成：" + error.Message; return; }
                    if (preparation.Conflicts.Count > 0 && preparation.Issues.Count == 0)
                    {
                        string[] selected = UnifiedLocalizationPage.ChooseConflictApprovals(this, preparation.Conflicts);
                        if (selected != null && selected.Length > 0)
                            BeginPrepareRecovery(action, approvedPaths.Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
                        return;
                    }
                    bool canApply = preparation.CanApply && preparation.HasChanges;
                    if (!RestoreImpactPreviewDialog.Confirm(this, preparation.Preview, canApply, title + "预览") || !canApply) return;
                    if (!EnsurePendingResolvedForRecovery()) return;
                    UiOperationRunner.Run(this, "正在" + title + "…", text => interactionStatus.Text = text,
                        () => service.Apply(preparation), (result, applyError) => CompleteRecovery(generation, result, applyError));
                });
        }

        private void BeginRestoreBeforeUse(string root, long generation, string[] approvedPaths)
        {
            if (UiOperationRunner.IsBusy(this) || generation != targetGeneration) return;
            var service = new BeforeUseSnapshotService(root);
            UiOperationRunner.RunReadOnly(this, "正在核验使用前备份…", text => interactionStatus.Text = text,
                () => service.PreviewRestore(approvedPaths), delegate(UnifiedInstallPlan plan, Exception error)
                {
                    if (generation != targetGeneration) return;
                    if (error != null) { interactionStatus.Text = "使用前备份预览未完成：" + error.Message; return; }
                    string preview = String.Join(Environment.NewLine + Environment.NewLine,
                        new[] { plan.Description, String.Join(Environment.NewLine, plan.Changes.ToArray()),
                            String.Join(Environment.NewLine, plan.Warnings.ToArray()) });
                    if (plan.Conflicts.Count > 0 && plan.Errors.Count == 0)
                    {
                        string[] selected = UnifiedLocalizationPage.ChooseConflictApprovals(this, plan.Conflicts);
                        if (selected != null && selected.Length > 0)
                            BeginRestoreBeforeUse(root, generation, approvedPaths.Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
                        return;
                    }
                    bool canApply = plan.CanApply && (plan.Files.Count > 0 || plan.StateChanged);
                    if (!RestoreImpactPreviewDialog.Confirm(this, preview, canApply, "还原使用前状态预览") || !canApply) return;
                    if (!EnsurePendingResolvedForRecovery()) return;
                    UiOperationRunner.Run(this, "正在还原使用前状态…", text => interactionStatus.Text = text,
                        () => service.Apply(plan), (result, applyError) => CompleteRecovery(generation, result, applyError));
                });
        }

        private void BeginRecoverInterruptedOperation(string root, long generation)
        {
            if (!EnsurePendingResolvedForRecovery()) return;
            if (!RestoreImpactPreviewDialog.Confirm(this,
                "按事务日志恢复上次未完成的写入，然后重新读取游戏状态。未知外部文件会停止恢复，不会被覆盖。",
                true, "处理未完成操作")) return;
            UiOperationRunner.Run(this, "正在处理未完成操作…", text => interactionStatus.Text = text,
                () => UnifiedInstallationTransaction.Recover(root),
                (result, error) => CompleteRecovery(generation, result, error));
        }

        private void CompleteRecovery(long generation, UnifiedOperationResult result, Exception error)
        {
            if (generation != targetGeneration) return;
            string message = error != null ? "恢复未完成：" + error.Message :
                result == null ? "未取得恢复结果，请读取刷新后检查。" : result.Message;
            ReinspectTarget();
            originalResetNotice = message;
            SetInitializationStatus(initializationPending ? "正在重新核验目录。" : message);
        }
    }
}
