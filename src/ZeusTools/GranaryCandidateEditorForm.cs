using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ZeusTweaker
{
    /// <summary>Explicit T10 test surface for the locked ENG and current Chinese EXE editions.</summary>
    internal sealed class GranaryCandidateEditorForm : Form
    {
        private ExecutablePatchService service;
        private readonly ComboBox tier;
        private readonly Label currentState;
        private readonly TextBox preview;
        private readonly Label status;
        private readonly Button apply;
        private readonly Button export;
        private readonly Button discard;
        private ExecutablePatchPlan plan;

        internal GranaryCandidateEditorForm(ExecutablePatchService patchService)
        {
            if (patchService == null) throw new ArgumentNullException("patchService");
            service = patchService;
            Text = "T10 粮仓容量候选";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(700, 490);
            Size = new Size(880, 570);
            Font = new Font("Microsoft YaHei UI", 9F);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(18);
            root.ColumnCount = 1;
            root.RowCount = 6;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            Controls.Add(root);

            Label heading = new Label();
            heading.Text = "粮仓容量档位：原版、64、128、256 单位。只接受已登记的 ENG GOG 或当前汉化版本。";
            heading.Dock = DockStyle.Fill;
            heading.TextAlign = ContentAlignment.MiddleLeft;
            heading.Font = new Font(Font.FontFamily, 10F, FontStyle.Bold);
            root.Controls.Add(heading, 0, 0);

            FlowLayoutPanel choices = new FlowLayoutPanel();
            choices.Dock = DockStyle.Fill;
            choices.Controls.Add(new Label { Text = "粮仓容量（单位）", AutoSize = true, Margin = new Padding(0, 10, 10, 0) });
            tier = new CompactChoiceComboBox { Name = "GranaryCapacityTierSelector", DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 170, Margin = new Padding(0, 4, 10, 0) };
            tier.Items.Add("original");
            foreach (string item in GranaryPatchCandidateCatalog.TierIds) tier.Items.Add(item);
            CompactComboBoxLayout.FitToItems(tier, 82, 132, null);
            tier.SelectedIndexChanged += delegate { ClearDraft(); status.Text = "档位已改变，请重新生成预览。"; };
            choices.Controls.Add(tier);
            root.Controls.Add(choices, 0, 1);

            currentState = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            root.Controls.Add(currentState, 0, 2);
            preview = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9F) };
            preview.Text = "选择档位并生成预览；当前目录只会在点击“应用”后写入。";
            root.Controls.Add(preview, 0, 3);

            FlowLayoutPanel actions = CreateActionsPanel();
            root.Controls.Add(actions, 0, 4);
            Button create = NewButton("生成预览", CreatePreview);
            apply = NewButton("应用到当前目标", ApplyPlan);
            export = NewButton("导出 Zeus.exe", ExportPlan);
            discard = NewButton("撤销草稿", DiscardDraft);
            actions.Controls.Add(create);
            actions.Controls.Add(apply);
            actions.Controls.Add(export);
            actions.Controls.Add(discard);
            status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            root.Controls.Add(status, 0, 5);

            RefreshState("粮仓档位可生成预览。", true);
            ClearDraft();
        }

        internal static FlowLayoutPanel CreateActionsPanel()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        }

        private static Button NewButton(string text, EventHandler handler)
        {
            Button button = new Button { Text = text, AutoSize = true, Height = 32,
                Margin = new Padding(0, 4, 8, 4) };
            button.Click += handler;
            return button;
        }

        private void CreatePreview(object sender, EventArgs e)
        {
            try
            {
                plan = service.CreateGranaryCandidatePlan(Convert.ToString(tier.SelectedItem));
                preview.Text = plan.Preview + Environment.NewLine + Environment.NewLine +
                    "九个绘制区间维持原几何；真实容量、取货、贴图、混合食物和读档须逐档测试。";
                apply.Enabled = !String.Equals(plan.InputFingerprint, plan.OutputFingerprint,
                    StringComparison.OrdinalIgnoreCase);
                export.Enabled = true;
                discard.Enabled = true;
                RefreshState("预览完成；尚未写入 EXE。", false);
            }
            catch (Exception error)
            {
                ClearDraft();
                RefreshState("预览失败：" + error.Message, false);
            }
        }

        private void ApplyPlan(object sender, EventArgs e)
        {
            if (plan == null) return;
            ExecutablePatchPlan previous = plan;
            try
            {
                ExecutablePatchOperationResult result = service.ApplyPendingPlan();
                preview.AppendText(Environment.NewLine + Environment.NewLine + result.Message);
                if (result.Succeeded || !result.TargetMatchesExpectedState) ClearDraft();
                RefreshState(result.Message, result.Succeeded);
            }
            catch (Exception error)
            {
                ClearDraft();
                RefreshState("应用失败：" + error.Message, false);
            }
        }

        private void ExportPlan(object sender, EventArgs e)
        {
            if (plan == null) return;
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "导出 T10 粮仓候选 Zeus.exe";
                dialog.FileName = "Zeus.exe";
                dialog.Filter = "Windows 可执行文件|*.exe|所有文件|*.*";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    ExecutablePatchOperationResult result = service.ExportPendingPlan(dialog.FileName);
                    preview.AppendText(Environment.NewLine + Environment.NewLine + result.Message);
                    if (result.Succeeded)
                        preview.AppendText(Environment.NewLine + "候选清单：" + Path.Combine(
                            Path.GetDirectoryName(dialog.FileName), "ZeusTweaker-exe-export-manifest.json"));
                    if (!result.TargetMatchesExpectedState) ClearDraft();
                    RefreshState(result.Message, false);
                }
                catch (Exception error)
                {
                    ClearDraft();
                    RefreshState("导出失败：" + error.Message, false);
                }
            }
        }



        internal void RebindService(ExecutablePatchService patchService)
        {
            if (patchService == null) throw new ArgumentNullException("patchService");
            if (Object.ReferenceEquals(service, patchService)) return;
            ClearDraft();
            service = patchService;
            preview.Text = "EXE 已变化；旧预览已撤销，待选档位保留。";
        }

        internal void RefreshForPageActivation()
        {
            try
            {
                ExecutablePatchInspection inspection = service.Inspect();
                if (plan != null && !String.Equals(plan.InputFingerprint, inspection.Fingerprint,
                    StringComparison.OrdinalIgnoreCase))
                {
                    ClearDraft();
                    preview.Text = "EXE 已变化；旧预览已撤销，待选档位保留。";
                }
                RefreshState("已重新读取粮仓状态；未写入文件。", false);
            }
            catch (Exception error)
            {
                ClearDraft();
                tier.Enabled = false;
                currentState.Text = "当前 EXE 状态不可确认：" + error.Message;
                status.Text = "旧预览已撤销；未写入文件。";
            }
        }

        private void DiscardDraft(object sender, EventArgs e)
        {
            ClearDraft();
            preview.Text = "草稿已撤销；EXE 未改变。";
            RefreshState("草稿已撤销。", false);
        }

        private void ClearDraft()
        {
            service.DiscardDraft();
            plan = null;
            apply.Enabled = export.Enabled = discard.Enabled = false;
        }

        private void RefreshState(string message, bool selectCurrent)
        {
            try
            {
                ExecutablePatchInspection inspection = service.Inspect();
                if (selectCurrent)
                {
                    string selected = inspection.VariantFor(GranaryPatchCandidateCatalog.GranaryCapacityId) ?? "original";
                    int index = tier.Items.IndexOf(selected);
                    tier.SelectedIndex = index < 0 ? 0 : index;
                }
                currentState.Text = "当前粮仓=" + (inspection.VariantFor(GranaryPatchCandidateCatalog.GranaryCapacityId) ??
                    ExecutablePatchPlan.DescribeState(inspection.StateFor(GranaryPatchCandidateCatalog.GranaryCapacityId))) +
                    "；版本=" + (inspection.SupportedVersion ? "已识别" : "未知/不支持") +
                    "；SHA-256=" + inspection.Fingerprint;
                bool safe = inspection.SupportedVersion;
                foreach (ExecutablePatchState state in inspection.PatchStates.Values)
                    if (state == ExecutablePatchState.PartiallyApplied || state == ExecutablePatchState.Conflict ||
                        state == ExecutablePatchState.UnknownVersion) safe = false;
                tier.Enabled = safe;
            }
            catch (Exception error)
            {
                currentState.Text = "当前 EXE 状态不可确认：" + error.Message;
                tier.Enabled = false;
                ClearDraft();
            }
            status.Text = message;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            service.DiscardDraft();
            base.OnFormClosed(e);
        }
    }
}
