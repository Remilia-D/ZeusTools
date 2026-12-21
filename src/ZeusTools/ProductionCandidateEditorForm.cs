using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    /// <summary>Compact entry for registered EXE mechanisms and grouped ordinary production.</summary>
    internal sealed class ProductionCandidateEditorForm : Form, IUiOperationHost,
        IUiReadOnlyOperationView, IUiPageRefresh
    {
        IModelFileOperations IUiOperationHost.OperationFiles { get { return service.OperationFiles; } }
        private int FeatureRowHeight { get { return ExecutableFeatureGridLayout.RowHeight(Font); } }
        private int CardRowHeight { get { return ModelPresetGridLayout.CardHeight(Font); } }

        private sealed class FeatureControls
        {
            internal ExecutableFeatureUiDefinition Definition;
            internal Button Toggle;
            internal Label NameLabel;
            internal ComboBox TierSelector;
            internal Label CurrentState;
            internal string ClippedOptionToolTip;
            internal bool SelectorInitialized;
        }

        private sealed class SuboptionGroupControls
        {
            internal string GroupId;
            internal string DisplayName;
            internal bool Expanded;
            internal IList<ExecutableFeatureUiDefinition> Definitions;
            internal Button Toggle;
            internal Label Summary;
            internal TableLayoutPanel Grid;
            internal Panel Card;
            internal TableLayoutPanel CardContent;
            internal Panel DetailsPanel;
        }

        private ExecutablePatchService service;
        private readonly ZeusApplicationService application;
        private readonly Dictionary<string, FeatureControls> featureControls =
            new Dictionary<string, FeatureControls>(StringComparer.Ordinal);
        private readonly Dictionary<string, SuboptionGroupControls> suboptionGroups =
            new Dictionary<string, SuboptionGroupControls>(StringComparer.Ordinal);
        private readonly List<Panel> featureCards = new List<Panel>();
        private readonly TableLayoutPanel root;
        private FlowLayoutPanel featureGrid;
        private TableLayoutPanel productionSuboptionsGrid;
        private Panel productionCard;
        private TableLayoutPanel productionCardContent;
        private Panel productionDetailsPanel;
        private Button productionSuboptionsToggle;
        private Label productionSuboptionsSummary;
        private readonly Label currentState;
        private readonly TextBox preview;
        private readonly Label status;
        private readonly Button previewDetails;
        private readonly Button export;
        private readonly Button discardPreview;
        private readonly Font activeToggleFont;
        private readonly ToolTip featureScopeToolTip;
        private ExecutablePatchPlan plan;
        private IList<string> planMigrationNotes=new string[0];
        private bool updatingControls;
        private bool layingOutFeatureCards;
        private readonly HashSet<TableLayoutPanel> arrangingFeatureRows = new HashSet<TableLayoutPanel>();
        private bool productionSuboptionsExpanded;
        private ExecutablePatchInspection renderedInspection;
        private Exception renderedFailure;
        private bool readOnlyOperation;
        private readonly Dictionary<Control, bool> readOnlyEnabled = new Dictionary<Control, bool>();

        internal ProductionCandidateEditorForm(ExecutablePatchService patchService, ZeusApplicationService applicationService = null)
            : this(patchService, applicationService, null)
        {
        }

        internal ProductionCandidateEditorForm(ExecutablePatchService patchService, ZeusApplicationService applicationService,
            ExecutablePatchInspection initialInspection)
        {
            if (UiOperationRunner.IsBusy(this)) throw new InvalidOperationException("当前操作尚未完成，不能切换EXE服务。");
            if (patchService == null) throw new ArgumentNullException("patchService");
            service = patchService;
            application = applicationService ?? patchService.CreateApplicationService();
            if (!String.Equals(application.TargetDirectory, patchService.TargetDirectory, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("EXE页面与应用服务必须绑定同一游戏目录。", "applicationService");
            SuspendLayout();
            Text = "EXE 文件修改";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(780, 520);
            Size = new Size(940, 620);
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = EditorVisualTheme.PageBack;
            activeToggleFont = new Font(Font, FontStyle.Bold);
            featureScopeToolTip = new ToolTip
            {
                AutoPopDelay = 15000,
                InitialDelay = 500,
                ReshowDelay = 100
            };
            productionSuboptionsExpanded = false;

            root = new TableLayoutPanel
            {
                Name = "ExeFeatureRoot",
                Dock = DockStyle.Fill,
                Padding = new Padding(8),
                ColumnCount = 1,
                RowCount = 6,
                BackColor = EditorVisualTheme.PageBack
            };
            root.SuspendLayout();
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            Controls.Add(root);

            Label heading = new Label
            {
                Name = "ExeFeatureHeading",
                Text = "按钮颜色提示启闭状态；悬停查看效果和实际状态，展开项可分别设置。",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = Font,
                AutoEllipsis = true,
                ForeColor = EditorVisualTheme.MutedText
            };
            root.Controls.Add(heading, 0, 0);
            featureScopeToolTip.SetToolTip(heading,
                "“产量修改”包含13组普通产业、马匹6匹和战车4辆；展开后可分别设置15项产量。" +
                "住宅物资、快速生产和产业原料自动补充可分别展开配置；展开和收起只改变界面显示。");

            currentState = new Label
            {
                Name = "ExeFeatureSummary",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                ForeColor = EditorVisualTheme.MutedText
            };
            root.Controls.Add(currentState, 0, 1);

            featureGrid = CreateFeatureGrid();
            root.Controls.Add(featureGrid, 0, 2);
            UpdateFeatureCardLayout();

            FlowLayoutPanel actions = CreateActionsPanel();
            root.Controls.Add(actions, 0, 3);

            previewDetails = CreateActionButton("查看预览");
            previewDetails.AccessibleDescription = "查看各项功能按当前EXE实际状态生成的中文计划摘要。";
            previewDetails.Click += TogglePreview;
            actions.Controls.Add(previewDetails);

            export = CreateActionButton("导出 Zeus.exe");
            export.AccessibleDescription = "导出按当前EXE实际状态生成的计划；不会把关闭功能自动改为关闭或开启。";
            export.Click += ExportPlan;
            actions.Controls.Add(export);

            discardPreview = CreateActionButton("撤销预览");
            discardPreview.Enabled = false;
            discardPreview.Click += DiscardPreview;
            actions.Controls.Add(discardPreview);

            preview = new TextBox
            {
                Name = "ExeFeaturePreviewDetails",
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true,
                Font = new Font("Consolas", 9F),
                Visible = false,
                Text = "预览按重新读取的实际状态生成；关闭功能待开启选择不会进入计划。"
            };
            root.Controls.Add(preview, 0, 4);

            status = new Label
            {
                Name = "ExeFeatureStatus",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            root.Controls.Add(status, 0, 5);

            if (initialInspection == null) RefreshState("当前显示为EXE实际读取状态；", false);
            else RefreshFromInspection(initialInspection, "当前显示为EXE实际读取状态；", null);
            root.ResumeLayout(true);
            ResumeLayout(true);
        }

        internal bool ProductionSuboptionsExpanded { get { return productionSuboptionsExpanded; } }

        internal bool HasUnappliedSelectionChanges
        {
            get
            {
                if (plan != null) return true;
                return featureControls.Values.Any(c => c.TierSelector != null && c.SelectorInitialized &&
                    !String.Equals(SelectedVariantId(c),
                        renderedInspection != null && ExecutableFeatureUiPresentation.StateFor(c.Definition, renderedInspection) == ExecutablePatchState.Applied
                        ? ExecutableFeatureUiPresentation.VariantFor(c.Definition, renderedInspection)
                        : c.Definition.EnabledVariantId, StringComparison.Ordinal));
            }
        }


        internal void RebindService(ExecutablePatchService patchService)
        {
            if (UiOperationRunner.IsBusy(this)) throw new InvalidOperationException("当前操作尚未完成，不能切换EXE服务。");
            if (patchService == null) throw new ArgumentNullException("patchService");
            if (Object.ReferenceEquals(service, patchService)) return;

            service.DiscardDraft();
            service = patchService;
            renderedInspection = null;
            renderedFailure = new InvalidOperationException("EXE服务已更新，请重新读取状态。");
            plan = null;
            discardPreview.Enabled = false;
            if (preview.Visible) preview.Text = "EXE 服务已更新；旧预览计划已撤销。";
            status.Text = "EXE 服务已更新；待选档位和展开状态已保留。";
        }

        internal void RefreshForPageActivation()
        {
            if (UiOperationRunner.IsBusy(this)) return;
            Func<Action> refresh = ((IUiPageRefresh)this).PreparePageRefresh();
            UiOperationRunner.RunReadOnly(this, "正在读取 EXE 状态…", text => status.Text = text,
                refresh, delegate(Action publish, Exception error)
                {
                    if (error is OperationCanceledException)
                    { status.Text = "检查已取消；保留上次显示和预览，请重新检查。未写入文件。"; return; }
                    if (error != null) { RefreshFromInspection(null, null, error); return; }
                    if (publish != null) publish();
                });
        }

        Func<Action> IUiPageRefresh.PreparePageRefresh()
        {
            ExecutablePatchService inspectedService = service;
            ExecutablePatchPlan activatedPlan = plan;
            Dictionary<FeatureControls, int> pendingTiers = featureControls.Values
                .Where(controls => controls.TierSelector != null)
                .ToDictionary(controls => controls,
                    controls => controls.TierSelector.SelectedIndex);
            return delegate
            {
                ExecutablePatchInspection inspection = null;
                Exception failure = null;
                try { inspection = inspectedService.Inspect(); }
                catch (OperationCanceledException) { throw; }
                catch (Exception error) { failure = error; }
                return delegate
                {
                    if (IsDisposed || Disposing || !Object.ReferenceEquals(service, inspectedService)) return;
                    PublishPageRefresh(inspection, failure, activatedPlan, pendingTiers);
                };
            };
        }

        private void PublishPageRefresh(ExecutablePatchInspection inspection, Exception error,
            ExecutablePatchPlan activatedPlan, Dictionary<FeatureControls, int> pendingTiers)
        {
            Point scroll = featureGrid.AutoScrollPosition;
            inspection = RefreshFromInspection(inspection, error == null ? "已重新读取 EXE 状态。" : null, error);
            updatingControls = true;
            try
            {
                foreach (KeyValuePair<FeatureControls, int> pendingTier in pendingTiers)
                {
                    FeatureControls controls = pendingTier.Key;
                    bool preservePending = inspection == null ||
                        ExecutableFeatureUiPresentation.StateFor(controls.Definition, inspection) ==
                            ExecutablePatchState.Original ||
                        ExecutableFeatureUiPresentation.IsMixed(controls.Definition, inspection);
                    if (preservePending) controls.TierSelector.SelectedIndex = pendingTier.Value;
                }
            }
            finally { updatingControls = false; }
            featureGrid.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
            if (activatedPlan == null) return;

            if (inspection != null && String.Equals(inspection.Fingerprint,
                activatedPlan.InputFingerprint, StringComparison.OrdinalIgnoreCase)) return;

            InvalidatePreview();
            string message = inspection == null
                ? "无法重新确认 Zeus.exe 状态；旧预览计划已撤销。"
                : "检测到 Zeus.exe 已变化；旧预览计划已撤销，并已刷新实际状态。";
            if (preview.Visible) preview.Text = message;
            status.Text = message + "已保留待选档位；未写入文件。";
        }

        void IUiReadOnlyOperationView.SetReadOnlyOperation(bool active)
        {
            if (active)
            {
                readOnlyOperation = true;
                FreezeWriteControls();
                return;
            }
            readOnlyOperation = false;
            foreach (KeyValuePair<Control, bool> entry in readOnlyEnabled)
                if (!entry.Key.IsDisposed) entry.Key.Enabled = entry.Value;
            readOnlyEnabled.Clear();
        }

        private void FreezeWriteControls()
        {
            FreezeWriteControl(export);
            FreezeWriteControl(discardPreview);
            foreach (FeatureControls controls in featureControls.Values)
            {
                FreezeWriteControl(controls.Toggle);
                FreezeWriteControl(controls.TierSelector);
            }
        }

        private void FreezeWriteControl(Control control)
        {
            if (control == null || control.IsDisposed) return;
            if (!readOnlyEnabled.ContainsKey(control)) readOnlyEnabled.Add(control, control.Enabled);
            control.Enabled = false;
        }

        private sealed class ViewState
        {
            internal bool ProductionExpanded, PreviewExpanded;
            internal string[] ExpandedGroups;
            internal Point Scroll;
        }

        internal object CaptureViewState()
        {
            return new ViewState { ProductionExpanded = productionSuboptionsExpanded,
                PreviewExpanded = root.RowStyles[4].Height > 0,
                ExpandedGroups = suboptionGroups.Values.Where(group => group.Expanded).Select(group => group.GroupId).ToArray(),
                Scroll = featureGrid.AutoScrollPosition };
        }

        internal void RestoreViewState(object saved)
        {
            ViewState state = saved as ViewState;
            if (state == null) return;
            SetProductionSuboptionsExpanded(state.ProductionExpanded);
            foreach (SuboptionGroupControls group in suboptionGroups.Values)
                SetSuboptionsExpanded(group.GroupId, state.ExpandedGroups.Contains(group.GroupId));
            preview.Visible = state.PreviewExpanded;
            root.RowStyles[4].Height = state.PreviewExpanded ? 150 : 0;
            previewDetails.Text = state.PreviewExpanded ? "收起预览" : "查看预览";
            featureGrid.PerformLayout();
            featureGrid.AutoScrollPosition = new Point(-state.Scroll.X, -state.Scroll.Y);
        }

        internal void SetProductionSuboptionsExpanded(bool expanded)
        {
            if (productionSuboptionsExpanded == expanded) return;
            if (expanded && productionSuboptionsGrid == null)
            {
                productionSuboptionsGrid = CreateFeatureRows("ProductionSuboptionsGrid", ProductionSuboptionDefinitions(), 10);
                productionDetailsPanel.Controls.Add(productionSuboptionsGrid);
                RefreshFromInspection(renderedInspection, null, renderedFailure);
            }
            productionSuboptionsExpanded = expanded;
            productionSuboptionsToggle.Text = ExpandButtonText(expanded,
                productionSuboptionsGrid == null ? 15 : productionSuboptionsGrid.RowCount);
            productionSuboptionsToggle.AccessibleDescription = ProductionGroupDescription();
            featureScopeToolTip.SetToolTip(productionSuboptionsToggle, ProductionGroupDescription());
            SetCardExpanded(productionCard, productionCardContent, productionDetailsPanel,
                productionSuboptionsGrid, expanded);
        }

        private string ProductionGroupDescription()
        {
            return "自定义各产业产量当前" + (productionSuboptionsExpanded ? "已展开" : "已收起") +
                "；可查看13组普通产业、马匹和战车共15项操作。仅改变界面显示，不生成计划、不应用补丁，也不写入 Zeus.exe。" +
                (productionSuboptionsSummary == null || String.IsNullOrWhiteSpace(productionSuboptionsSummary.Text)
                    ? String.Empty : "当前状态：" + productionSuboptionsSummary.AccessibleDescription);
        }

        private void RefreshProductionSuboptionsSummary(ExecutablePatchInspection inspection)
        {
            if (inspection == null)
            {
                productionSuboptionsSummary.Text = "自定义各产业产量：状态未知；可展开查看子项";
                productionSuboptionsSummary.AccessibleDescription = productionSuboptionsSummary.Text;
            }
            else
            {
                int enabledOrdinaryGroups = ProductionPatchCandidateCatalog.OrdinaryGroupIds.Count(id =>
                    inspection.StateFor(id) == ExecutablePatchState.Applied);
                ExecutableFeatureUiDefinition horse = ExecutableFeatureUiPresentation.Find(
                    ProductionPatchCandidateCatalog.HorseMaximumId);
                ExecutableFeatureUiDefinition chariot = ExecutableFeatureUiPresentation.Find(
                    ProductionPatchCandidateCatalog.ChariotMaximumId);
                string horseState = ExecutableFeatureUiPresentation.DescribeCurrentState(horse, inspection);
                string chariotState = ExecutableFeatureUiPresentation.DescribeCurrentState(chariot, inspection);
                productionSuboptionsSummary.Text = "普通产业 " + enabledOrdinaryGroups + "/13；马匹" +
                    (inspection.StateFor(horse.PatchId) == ExecutablePatchState.Applied ? "已开启" :
                        inspection.StateFor(horse.PatchId) == ExecutablePatchState.Original ? "已关闭" : "状态不可用") +
                    "；战车" + (inspection.StateFor(chariot.PatchId) == ExecutablePatchState.Applied ? "已开启" :
                        inspection.StateFor(chariot.PatchId) == ExecutablePatchState.Original ? "已关闭" : "状态不可用");
                productionSuboptionsSummary.AccessibleDescription = "自定义各产业产量：普通产业组 " + enabledOrdinaryGroups +
                    "/13；马匹产量：" + horseState + "；战车产量：" + chariotState;
            }
            productionSuboptionsToggle.AccessibleDescription = ProductionGroupDescription();
            featureScopeToolTip.SetToolTip(productionSuboptionsToggle, ProductionGroupDescription());
        }

        private void ToggleProductionSuboptions(object sender, EventArgs e)
        {
            SetProductionSuboptionsExpanded(!productionSuboptionsExpanded);
            status.Text = "自定义各产业产量已" + (productionSuboptionsExpanded ? "展开" : "收起") +
                "；此操作只改变界面显示。";
        }

        internal bool IsSuboptionsExpanded(string groupId)
        {
            SuboptionGroupControls group;
            return suboptionGroups.TryGetValue(groupId, out group) && group.Expanded;
        }

        internal void SetSuboptionsExpanded(string groupId, bool expanded)
        {
            SuboptionGroupControls group;
            if (!suboptionGroups.TryGetValue(groupId, out group) || group.Expanded == expanded) return;
            if (expanded && group.Grid == null)
            {
                group.Grid = CreateFeatureRows("FeatureGroupItems_" + group.GroupId, group.Definitions, 14);
                group.DetailsPanel.Controls.Add(group.Grid);
                RefreshFromInspection(renderedInspection, null, renderedFailure);
            }
            group.Expanded = expanded;
            group.Toggle.Text = ExpandButtonText(expanded, group.Definitions.Count);
            SetCardExpanded(group.Card, group.CardContent, group.DetailsPanel, group.Grid, expanded);
            group.Toggle.AccessibleDescription = SuboptionGroupDescription(group);
            featureScopeToolTip.SetToolTip(group.Toggle, group.Toggle.AccessibleDescription);
        }

        private void SetCardExpanded(Panel card, TableLayoutPanel cardContent, Panel detailsPanel,
            TableLayoutPanel detailsGrid, bool expanded)
        {
            Point scrollPosition = featureGrid.AutoScrollPosition;
            detailsPanel.Visible = expanded;
            int detailsHeight = expanded
                ? FeatureRowHeight * detailsGrid.RowCount + detailsPanel.Padding.Vertical + 2
                : 0;
            cardContent.RowStyles[2].Height = detailsHeight;
            cardContent.PerformLayout();
            card.Height = CardRowHeight * 2 + detailsHeight + card.Padding.Vertical + 2;
            featureGrid.PerformLayout();
            featureGrid.AutoScrollPosition = new Point(-scrollPosition.X, -scrollPosition.Y);
        }

        private void UpdateFeatureCardLayout()
        {
            if (featureGrid == null || layingOutFeatureCards) return;
            layingOutFeatureCards = true;
            try
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    int availableWidth = Math.Max(1,
                        featureGrid.ClientSize.Width - featureGrid.Padding.Horizontal);
                    ExecutableFeatureGridLayout.ApplyCardWidths(featureGrid, featureCards,
                        availableWidth, Font);
                    int updatedWidth = Math.Max(1,
                        featureGrid.ClientSize.Width - featureGrid.Padding.Horizontal);
                    if (updatedWidth == availableWidth) break;
                }
            }
            finally
            {
                layingOutFeatureCards = false;
            }
        }

        private string SuboptionGroupDescription(SuboptionGroupControls group)
        {
            string summary = group.Summary == null || String.IsNullOrWhiteSpace(group.Summary.AccessibleDescription)
                ? String.Empty : "当前状态：" + group.Summary.AccessibleDescription;
            return "自定义" + group.DisplayName + "当前" + (group.Expanded ? "已展开" : "已收起") +
                "；可查看" + group.Definitions.Count + "项独立子项。仅改变界面显示，不生成计划、不应用补丁，也不写入 Zeus.exe。" +
                (String.IsNullOrEmpty(summary) ? String.Empty : summary);
        }

        private void ToggleSuboptionGroup(object sender, EventArgs e)
        {
            Button button = sender as Button;
            SuboptionGroupControls group = button == null ? null : button.Tag as SuboptionGroupControls;
            if (group == null) return;
            SetSuboptionsExpanded(group.GroupId, !group.Expanded);
            status.Text = "自定义" + group.DisplayName + "已" + (group.Expanded ? "展开" : "收起") +
                "；此操作只改变界面显示。";
        }

        private void RefreshSuboptionGroupSummaries(ExecutablePatchInspection inspection)
        {
            foreach (SuboptionGroupControls group in suboptionGroups.Values)
            {
                if (inspection == null)
                {
                    group.Summary.Text = "状态未知；可展开查看子项";
                    group.Summary.AccessibleDescription = group.Summary.Text;
                }
                else
                {
                    int active = group.Definitions.Count(definition =>
                        ExecutableFeatureUiPresentation.StateFor(definition, inspection) ==
                            ExecutablePatchState.Applied);
                    int unavailable = group.Definitions.Count(definition =>
                    {
                        ExecutablePatchState state = ExecutableFeatureUiPresentation.StateFor(definition, inspection);
                        return state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied;
                    });
                    group.Summary.Text = unavailable > 0
                        ? "状态不可用；已开启 " + active + "/" + group.Definitions.Count
                        : "已开启 " + active + "/" + group.Definitions.Count + " 项子项";
                    group.Summary.AccessibleDescription = group.DisplayName + "子项：" + group.Summary.Text;
                }
                group.Toggle.AccessibleDescription = SuboptionGroupDescription(group);
                featureScopeToolTip.SetToolTip(group.Toggle, group.Toggle.AccessibleDescription);
            }
        }

        private static bool IsProductionSuboption(ExecutableFeatureUiDefinition definition)
        {
            return ProductionPatchCandidateCatalog.IsOrdinaryGroupId(definition.PatchId) ||
                definition.PatchId == ProductionPatchCandidateCatalog.HorseMaximumId ||
                definition.PatchId == ProductionPatchCandidateCatalog.ChariotMaximumId;
        }

        private static List<ExecutableFeatureUiDefinition> ProductionSuboptionDefinitions()
        {
            return ExecutableFeatureUiPresentation.Definitions.Where(IsProductionSuboption).ToList();
        }

        private FlowLayoutPanel CreateFeatureGrid()
        {
            List<ExecutableFeatureUiDefinition> productionDefinitions = ProductionSuboptionDefinitions();
            ExecutableFeatureUiDefinition allOrdinary = ExecutableFeatureUiPresentation.Find(
                ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId);
            List<SuboptionGroupControls> groups = new List<SuboptionGroupControls>
            {
                CreateSuboptionGroup(ExecutableFeatureGroupRules.AllHousingId, "住宅物资自动补充"),
                CreateSuboptionGroup(ExecutableFeatureGroupRules.AllFastId, "快速生产"),
                CreateSuboptionGroup(ExecutableFeatureGroupRules.AllInputId, "产业原料自动补充"),
                CreateSuboptionGroup(WalkerSpeedPatchCatalog.Id, "单位移速")
            };
            HashSet<string> groupedIds = new HashSet<string>(StringComparer.Ordinal)
            {
                ExecutableFeatureGroupRules.AllHousingId,
                ExecutableFeatureGroupRules.FoodId,
                ExecutableFeatureGroupRules.AllFastId,
                ExecutableFeatureGroupRules.AllInputId,
                WalkerSpeedPatchCatalog.Id
            };
            foreach (SuboptionGroupControls group in groups)
                foreach (string targetId in ExecutableFeatureGroupRules.TargetIds(group.GroupId))
                    groupedIds.Add(targetId);
            List<ExecutableFeatureUiDefinition> topLevelDefinitions = ExecutableFeatureUiPresentation.Definitions
                .Where(definition => !IsProductionSuboption(definition) &&
                    definition.PatchId != ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId &&
                    !groupedIds.Contains(definition.PatchId)).ToList();
            if (allOrdinary == null || productionDefinitions.Count != 15 || groups.Any(group =>
                group.Definitions.Count == 0 || !SuboptionsCoverTargets(group) ||
                ExecutableFeatureUiPresentation.Find(group.GroupId) == null) ||
                topLevelDefinitions.Count == 0 ||
                ExecutableFeatureUiPresentation.Definitions.Select(definition => definition.PatchId)
                    .Distinct(StringComparer.Ordinal).Count() != ExecutableFeatureUiPresentation.Definitions.Count)
                throw new InvalidOperationException("EXE界面缺少分组或细分操作，或功能目录为空/重复。");

            FlowLayoutPanel grid = new FlowLayoutPanel
            {
                Name = "ExeFeatureGrid",
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Padding = new Padding(8, 6, 8, 6),
                Margin = Padding.Empty
            };
            grid.ClientSizeChanged += delegate { UpdateFeatureCardLayout(); };

            productionCard = CreateProductionCard(allOrdinary, productionDefinitions);
            AddFeatureCard(grid, productionCard);
            foreach (SuboptionGroupControls group in groups)
            {
                ExecutableFeatureUiDefinition aggregate = ExecutableFeatureUiPresentation.Find(group.GroupId);
                group.Card = CreateSuboptionGroupCard(group, aggregate);
                suboptionGroups.Add(group.GroupId, group);
                AddFeatureCard(grid, group.Card);
            }

            foreach (ExecutableFeatureUiDefinition definition in topLevelDefinitions)
                AddFeatureCard(grid, CreateStandaloneFeatureCard(definition));

            return grid;
        }

        private void AddFeatureCard(FlowLayoutPanel grid, Panel card)
        {
            featureCards.Add(card);
            grid.Controls.Add(card);
        }

        private Panel CreateProductionCard(ExecutableFeatureUiDefinition allOrdinary,
            IList<ExecutableFeatureUiDefinition> definitions)
        {
            Panel card = CreateFeatureCard("ProductionFeatureCard");
            productionCardContent = CreateExpandableCardContent("ProductionFeatureCardContent");

            TableLayoutPanel allProductionRow = CreateFeatureRows(
                "AllOrdinaryProductionRow", new[] { allOrdinary }, 8, true);
            productionCardContent.Controls.Add(allProductionRow, 0, 0);

            productionSuboptionsToggle = CreateExpandButton("ProductionSuboptionsToggle",
                "自定义各产业产量", ProductionGroupDescription());
            productionSuboptionsToggle.Text = ExpandButtonText(false, definitions.Count);
            productionSuboptionsToggle.Click += ToggleProductionSuboptions;
            productionSuboptionsSummary = CreateSummaryLabel("ProductionSuboptionsState", "产业产量实际状态");
            TableLayoutPanel header = CreateGroupHeaderRow("ProductionSuboptionsHeader",
                "自定义各产业产量", productionSuboptionsToggle, definitions.Count);
            StyleFeatureRow(header, EditorVisualTheme.GroupHeaderBack, false);
            productionCardContent.Controls.Add(header, 0, 1);

            productionDetailsPanel = CreateDetailsPanel("ProductionSuboptionsDetails", null);
            productionDetailsPanel.Visible = false;
            productionCardContent.Controls.Add(productionDetailsPanel, 0, 2);
            productionCard = card;
            card.Controls.Add(productionCardContent);
            SetCardContentHeights(productionCardContent, 0);
            ResizeCard(card, productionCardContent, 0);
            productionSuboptionsToggle.AccessibleDescription = ProductionGroupDescription();
            featureScopeToolTip.SetToolTip(productionSuboptionsToggle, ProductionGroupDescription());
            return card;
        }

        private Panel CreateSuboptionGroupCard(SuboptionGroupControls group,
            ExecutableFeatureUiDefinition aggregate)
        {
            Panel card = CreateFeatureCard("FeatureGroupCard_" + group.GroupId);
            group.CardContent = CreateExpandableCardContent("FeatureGroupCardContent_" + group.GroupId);

            TableLayoutPanel aggregateRow = CreateFeatureRows("FeatureGroupAggregate_" + group.GroupId,
                new[] { aggregate }, 8, true);
            group.CardContent.Controls.Add(aggregateRow, 0, 0);

            group.Toggle = CreateExpandButton("FeatureGroupExpand_" + group.GroupId,
                "自定义" + group.DisplayName, SuboptionGroupDescription(group));
            group.Toggle.Tag = group;
            group.Toggle.Text = ExpandButtonText(group.Expanded, group.Definitions.Count);
            group.Toggle.Click += ToggleSuboptionGroup;
            group.Summary = CreateSummaryLabel("FeatureGroupState_" + group.GroupId,
                group.DisplayName + "子项实际状态");
            TableLayoutPanel header = CreateGroupHeaderRow("FeatureGroupHeader_" + group.GroupId,
                "自定义" + group.DisplayName, group.Toggle, group.Definitions.Count);
            StyleFeatureRow(header, EditorVisualTheme.GroupHeaderBack, false);
            group.CardContent.Controls.Add(header, 0, 1);

            group.DetailsPanel = CreateDetailsPanel("FeatureGroupDetails_" + group.GroupId, group.Grid);
            group.DetailsPanel.Visible = false;
            group.CardContent.Controls.Add(group.DetailsPanel, 0, 2);
            card.Controls.Add(group.CardContent);
            SetCardContentHeights(group.CardContent, 0);
            ResizeCard(card, group.CardContent, 0);
            group.Toggle.AccessibleDescription = SuboptionGroupDescription(group);
            featureScopeToolTip.SetToolTip(group.Toggle, group.Toggle.AccessibleDescription);
            return card;
        }

        private Panel CreateStandaloneFeatureCard(ExecutableFeatureUiDefinition definition)
        {
            Panel card = CreateFeatureCard("FeatureCard_" + definition.PatchId);
            TableLayoutPanel row = CreateFeatureRows("FeatureCardRow_" + definition.PatchId,
                new[] { definition }, 8, true);
            card.Controls.Add(row);
            card.Height = CardRowHeight + card.Padding.Vertical + 2;
            return card;
        }

        private Panel CreateFeatureCard(string name)
        {
            return new Panel
            {
                Name = name,
                BorderStyle = BorderStyle.None,
                BackColor = EditorVisualTheme.CardBorder,
                Padding = new Padding(1),
                Margin = Padding.Empty,
                AutoSize = false
            };
        }

        private TableLayoutPanel CreateExpandableCardContent(string name)
        {
            TableLayoutPanel content = new TableLayoutPanel
            {
                Name = name,
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = Padding.Empty,
                Margin = Padding.Empty,
                BackColor = EditorVisualTheme.CardBack
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, CardRowHeight));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, CardRowHeight));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            return content;
        }

        private TableLayoutPanel CreateGroupHeaderRow(string name, string title,
            Button toggle, int itemCount)
        {
            TableLayoutPanel header = CreateFeatureRow(name);
            header.RowCount = 1;
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, CardRowHeight));
            Label titleLabel = ExecutableFeatureGridLayout.NameLabel(name + "Name", title, 8);
            header.Controls.Add(titleLabel, 0, 0);
            header.Controls.Add(toggle, 1, 0);
            toggle.Text = ExpandButtonText(false, itemCount);
            header.SetColumnSpan(toggle, ExecutableFeatureGridLayout.ExpandButtonColumnSpan);
            ConfigureFeatureRowLayout(header);
            return header;
        }

        private TableLayoutPanel CreateFeatureRow(string name)
        {
            return new TableLayoutPanel
            {
                Name = name,
                Dock = DockStyle.Fill,
                ColumnCount = ExecutableFeatureGridLayout.FeatureColumnCount,
                RowCount = 0,
                Padding = Padding.Empty,
                Margin = Padding.Empty
            };
        }

        private Button CreateExpandButton(string name, string accessibleName, string description)
        {
            Button button = new Button
            {
                Name = name,
                Text = "展开",
                Dock = DockStyle.Fill,
                Margin = new Padding(3, 4, 3, 4),
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                BackColor = EditorVisualTheme.GroupHeaderBack,
                ForeColor = EditorVisualTheme.Accent,
                AccessibleName = accessibleName,
                AccessibleDescription = description
            };
            button.FlatAppearance.BorderColor = EditorVisualTheme.CardBorder;
            button.FlatAppearance.MouseOverBackColor = EditorVisualTheme.NoticeBack;
            featureScopeToolTip.SetToolTip(button, description);
            return button;
        }

        private static string ExpandButtonText(bool expanded, int itemCount)
        {
            return (expanded ? "收起" : "展开") + itemCount + " 项";
        }

        private static Label CreateSummaryLabel(string name, string accessibleName)
        {
            return new Label
            {
                Name = name,
                Text = "状态读取中",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Margin = new Padding(0, 2, 2, 2),
                ForeColor = EditorVisualTheme.MutedText,
                AccessibleName = accessibleName
            };
        }

        private Panel CreateDetailsPanel(string name, TableLayoutPanel grid)
        {
            Panel details = new Panel
            {
                Name = name,
                Dock = DockStyle.Fill,
                BackColor = EditorVisualTheme.CardBorder,
                BorderStyle = BorderStyle.None,
                Padding = new Padding(1),
                Margin = Padding.Empty
            };
            if (grid != null)
            {
                grid.BackColor = EditorVisualTheme.CardBack;
                details.Controls.Add(grid);
            }
            return details;
        }

        private void SetCardContentHeights(TableLayoutPanel content, int detailsHeight)
        {
            content.RowStyles[2].Height = detailsHeight;
            content.PerformLayout();
        }

        private void ResizeCard(Panel card, TableLayoutPanel content, int detailsHeight)
        {
            SetCardContentHeights(content, detailsHeight);
            card.Height = CardRowHeight * 2 + detailsHeight + card.Padding.Vertical + 2;
        }

        private static void StyleFeatureRow(TableLayoutPanel row, Color backColor, bool boldName)
        {
            row.BackColor = backColor;
            foreach (Control control in row.Controls)
            {
                Label label = control as Label;
                if (label == null) continue;
                label.BackColor = backColor;
                if (boldName && control == row.GetControlFromPosition(0, 0))
                    label.Font = new Font(label.Font, FontStyle.Bold);
            }
        }

        private SuboptionGroupControls CreateSuboptionGroup(string groupId, string displayName)
        {
            IList<ExecutableFeatureUiDefinition> definitions = SuboptionDefinitionsFor(groupId);
            return new SuboptionGroupControls
            {
                GroupId = groupId,
                DisplayName = displayName,
                Expanded = false,
                Definitions = definitions
            };
        }

        private static IList<ExecutableFeatureUiDefinition> SuboptionDefinitionsFor(string groupId)
        {
            if (groupId == ExecutableFeatureGroupRules.AllHousingId)
            {
                List<ExecutableFeatureUiDefinition> definitions = new List<ExecutableFeatureUiDefinition>();
                ExecutableFeatureUiDefinition food = ExecutableFeatureUiPresentation.Find(
                    ExecutableFeatureGroupRules.FoodId);
                if (food != null) definitions.Add(food);
                HashSet<string> foodIds = new HashSet<string>(
                    ExecutableFeatureGroupRules.TargetIds(ExecutableFeatureGroupRules.FoodId), StringComparer.Ordinal);
                foreach (string targetId in ExecutableFeatureGroupRules.TargetIds(groupId))
                {
                    if (foodIds.Contains(targetId)) continue;
                    ExecutableFeatureUiDefinition definition = ExecutableFeatureUiPresentation.Find(targetId);
                    if (definition != null) definitions.Add(definition);
                }
                return definitions.AsReadOnly();
            }

            return ExecutableFeatureGroupRules.TargetIds(groupId)
                .Select(ExecutableFeatureUiPresentation.Find)
                .Where(definition => definition != null).ToList().AsReadOnly();
        }

        private static bool SuboptionsCoverTargets(SuboptionGroupControls group)
        {
            HashSet<string> actualTargets = new HashSet<string>(StringComparer.Ordinal);
            foreach (ExecutableFeatureUiDefinition definition in group.Definitions)
            {
                IEnumerable<string> targets = ExecutableFeatureGroupRules.IsGroupId(definition.PatchId)
                    ? (IEnumerable<string>)ExecutableFeatureGroupRules.TargetIds(definition.PatchId)
                    : new[] { definition.PatchId };
                foreach (string target in targets) actualTargets.Add(target);
            }
            return actualTargets.SetEquals(ExecutableFeatureGroupRules.TargetIds(group.GroupId));
        }

        private TableLayoutPanel CreateFeatureRows(string name,
            IList<ExecutableFeatureUiDefinition> definitions, int indent, bool roomy = false)
        {
            TableLayoutPanel grid = new TableLayoutPanel
            {
                Name = name,
                Dock = DockStyle.Fill,
                ColumnCount = ExecutableFeatureGridLayout.FeatureColumnCount,
                RowCount = definitions.Count,
                Padding = Padding.Empty,
                Margin = Padding.Empty,
                BackColor = EditorVisualTheme.CardBack
            };
            grid.SuspendLayout();
            for (int row = 0; row < definitions.Count; row++)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, roomy ? CardRowHeight : FeatureRowHeight));
                AddFeatureRow(grid, row, definitions[row], indent);
            }
            ConfigureFeatureRowLayout(grid);
            grid.ResumeLayout(true);
            return grid;
        }

        private void ConfigureFeatureRowLayout(TableLayoutPanel grid)
        {
            grid.SizeChanged += delegate { ApplyFeatureRowLayout(grid); };
            foreach (Button button in grid.Controls.OfType<Button>())
            {
                button.TextChanged += delegate { ApplyFeatureRowLayout(grid); };
                button.FontChanged += delegate { ApplyFeatureRowLayout(grid); };
            }
            ApplyFeatureRowLayout(grid);
        }

        private void ApplyFeatureRowLayout(TableLayoutPanel grid)
        {
            if (grid == null || grid.IsDisposed || !arrangingFeatureRows.Add(grid)) return;
            try
            {
                ExecutableFeatureGridLayout.ConfigureRowColumns(grid, Font,
                    grid.Controls.OfType<ComboBox>().Any() ||
                    grid.Controls.OfType<Button>().Any(button => grid.GetColumnSpan(button) > 1));
                int maximumWidth = ExecutableFeatureGridLayout.SelectorMaximumWidth(grid, Font);
                int minimumWidth = Math.Min(ExecutableFeatureGridLayout.Scale(Font, 80), maximumWidth);
                for (int row = 0; row < grid.RowCount; row++)
                {
                    ComboBox selector = grid.GetControlFromPosition(ExecutableFeatureGridLayout.SelectorColumn, row) as ComboBox;
                    if (selector == null) continue;
                    featureScopeToolTip.SetToolTip(selector, String.Empty);
                    CompactComboBoxLayout.FitToItems(selector, minimumWidth, maximumWidth, featureScopeToolTip);
                    ExecutableFeatureUiDefinition definition = selector.Tag as ExecutableFeatureUiDefinition;
                    FeatureControls controls;
                    if (definition != null && featureControls.TryGetValue(definition.PatchId, out controls))
                    {
                        controls.ClippedOptionToolTip = featureScopeToolTip.GetToolTip(selector);
                        UpdateFeatureToolTips(controls);
                    }
                }
            }
            finally { arrangingFeatureRows.Remove(grid); }
        }

        private void AddFeatureRow(TableLayoutPanel grid, int row,
            ExecutableFeatureUiDefinition definition, int indent)
        {
            FeatureControls controls = new FeatureControls();
            controls.Definition = definition;
            string effectToolTip = FeatureToolTip(definition);
            controls.NameLabel = ExecutableFeatureGridLayout.NameLabel(
                "FeatureName_" + definition.PatchId, definition.DisplayName, indent);
            controls.NameLabel.AccessibleDescription = definition.DisplayName + "；" + effectToolTip;
            featureScopeToolTip.SetToolTip(controls.NameLabel, definition.DisplayName + "；" + effectToolTip);
            grid.Controls.Add(controls.NameLabel, 0, row);
            controls.Toggle = new Button
            {
                Name = "FeatureToggle_" + definition.PatchId,
                Text = "读取中",
                Tag = definition,
                Dock = DockStyle.Fill,
                Margin = new Padding(3, 4, 3, 4),
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                BackColor = EditorVisualTheme.DisabledBack,
                ForeColor = EditorVisualTheme.DisabledText,
                AccessibleName = definition.DisplayName
            };
            controls.Toggle.FlatAppearance.BorderColor = EditorVisualTheme.CardBorder;
            controls.Toggle.FlatAppearance.MouseOverBackColor = EditorVisualTheme.NoticeBack;
            controls.Toggle.AccessibleDescription = effectToolTip;
            if (!String.IsNullOrWhiteSpace(definition.FixedEffectText))
                featureScopeToolTip.SetToolTip(controls.Toggle, effectToolTip);
            controls.Toggle.Click += ToggleFeature;
            if (definition.PatchId == WalkerSpeedPatchCatalog.Id ||
                WalkerSpeedPatchCatalog.Options.Any(option => option.Id == definition.PatchId))
            {
                var menu = new ContextMenuStrip();
                menu.Items.Add("关闭并恢复原版移速", null, (sender, args) =>
                {
                    if (!UiOperationRunner.IsBusy(this)) BeginFeatureOperation(controls, "original", false, true);
                });
                controls.Toggle.ContextMenuStrip = menu;
            }
            grid.Controls.Add(controls.Toggle, 1, row);

            if (definition.HasTierSelector)
            {
                controls.TierSelector = new CompactChoiceComboBox
                {
                    Name = "FeatureTier_" + definition.PatchId,
                    Tag = definition,
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    Dock = DockStyle.Fill,
                    Font = Font,
                    BackColor = EditorVisualTheme.CardBack,
                    ForeColor = EditorVisualTheme.Text,
                    Margin = new Padding(0, 5, 6, 5),
                    AccessibleName = definition.DisplayName + "档位"
                };
                CenteredSelectorLayout.Apply(controls.TierSelector);
                foreach (ExecutableFeatureUiOption option in definition.Options)
                    controls.TierSelector.Items.Add(option);
                controls.TierSelector.Width = ExecutableFeatureGridLayout.Scale(Font, 80);
                if (!String.IsNullOrWhiteSpace(effectToolTip))
                    featureScopeToolTip.SetToolTip(controls.TierSelector, effectToolTip);
                controls.TierSelector.SelectedIndexChanged += TierSelectionChanged;
                grid.Controls.Add(controls.TierSelector, ExecutableFeatureGridLayout.SelectorColumn, row);
            }
            controls.CurrentState = new Label
            {
                Name = "FeatureCurrentState_" + definition.PatchId,
                Text = "状态读取中",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Margin = new Padding(0, 2, 2, 2),
                AccessibleName = definition.DisplayName + "实际状态"
            };
            controls.CurrentState.AccessibleDescription = "状态读取中";
            featureControls.Add(definition.PatchId, controls);
        }

        internal static FlowLayoutPanel CreateActionsPanel()
        {
            return new FlowLayoutPanel
            {
                Name = "ExeFeatureActions", Dock = DockStyle.Fill, WrapContents = true,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight
            };
        }

        private static Button CreateActionButton(string text)
        {
            return new Button
            {
                Text = text,
                AutoSize = true,
                Height = 32,
                Margin = new Padding(0, 4, 8, 4)
            };
        }

        private static string FeatureToolTip(ExecutableFeatureUiDefinition definition)
        {
            if (definition == null) return String.Empty;
            if (definition.PatchId == AnnualTradePatchCatalog.QuantityId)
                return "可将各城市商品的年度贸易量设为2倍、4倍或无限制。无限制档持续清除年度已用量，保留零配额、贸易方向及其它条件；不增加商人或单趟载货量，已清记录无法恢复。";
            if (definition.PatchId == ProductionPatchCandidateCatalog.WorkshopId)
                return definition.FixedEffectText + Environment.NewLine +
                    "雕像产量对应数量：16单位为4尊、32单位为8尊、64单位为16尊、128单位为32尊。";
            return definition.FixedEffectText;
        }

        private void UpdateFeatureToolTips(FeatureControls controls)
        {
            if (controls == null || controls.Definition == null) return;
            string state = controls.CurrentState == null
                ? String.Empty : controls.CurrentState.AccessibleDescription;
            string effect = FeatureToolTip(controls.Definition);
            string actualAndEffect = JoinToolTipLines(
                controls.Definition.DisplayName,
                String.IsNullOrWhiteSpace(state) ? String.Empty : "实际状态：" + state,
                effect);

            if (controls.NameLabel != null)
            {
                controls.NameLabel.AccessibleDescription = actualAndEffect;
                featureScopeToolTip.SetToolTip(controls.NameLabel, actualAndEffect);
            }
            if (controls.Toggle != null)
                featureScopeToolTip.SetToolTip(controls.Toggle,
                    JoinToolTipLines(controls.Toggle.AccessibleDescription, effect));
            if (controls.TierSelector != null)
                featureScopeToolTip.SetToolTip(controls.TierSelector,
                    JoinToolTipLines(actualAndEffect, controls.TierSelector.AccessibleDescription,
                        controls.ClippedOptionToolTip));
        }

        private static string JoinToolTipLines(params string[] lines)
        {
            return String.Join(Environment.NewLine, (lines ?? new string[0])
                .Where(line => !String.IsNullOrWhiteSpace(line))
                .Distinct(StringComparer.Ordinal));
        }

        private static string SelectedVariantId(FeatureControls controls)
        {
            ExecutableFeatureUiOption option = controls.TierSelector == null
                ? null : controls.TierSelector.SelectedItem as ExecutableFeatureUiOption;
            return option == null ? null : option.VariantId;
        }

        private static void SelectVariant(FeatureControls controls, string variantId)
        {
            if (controls.TierSelector == null) return;
            for (int i = 0; i < controls.TierSelector.Items.Count; i++)
            {
                ExecutableFeatureUiOption item = controls.TierSelector.Items[i] as ExecutableFeatureUiOption;
                if (item != null && String.Equals(item.VariantId, variantId, StringComparison.Ordinal))
                {
                    controls.TierSelector.SelectedIndex = i;
                    return;
                }
            }
            if (controls.TierSelector.Items.Count > 0) controls.TierSelector.SelectedIndex = 0;
        }

        private sealed class FeatureOperationResult
        {
            internal ExecutablePatchInspection Inspection;
            internal Exception ReadError;
            internal string Message;
        }

        private void ToggleFeature(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            Button button = sender as Button;
            ExecutableFeatureUiDefinition definition = button == null ? null : button.Tag as ExecutableFeatureUiDefinition;
            FeatureControls controls;
            if (definition == null || !featureControls.TryGetValue(definition.PatchId, out controls)) return;
            BeginFeatureOperation(controls, SelectedVariantId(controls), false);
        }

        private void TierSelectionChanged(object sender, EventArgs e)
        {
            if (updatingControls || UiOperationRunner.IsBusy(this)) return;
            ComboBox selector = sender as ComboBox;
            ExecutableFeatureUiDefinition definition = selector == null ? null : selector.Tag as ExecutableFeatureUiDefinition;
            FeatureControls controls;
            if (definition == null || !featureControls.TryGetValue(definition.PatchId, out controls)) return;
            BeginFeatureOperation(controls, SelectedVariantId(controls), true);
        }

        private void BeginFeatureOperation(FeatureControls controls, string selectedVariant, bool tierChange, bool forceClose = false)
        {
            InvalidatePreview();
            ExecutableFeatureUiDefinition definition = controls.Definition;
            UiOperationRunner.Run(this, definition.DisplayName + "：正在处理…", text => status.Text = text,
                delegate
                {
                    var result = new FeatureOperationResult();
                    try
                    {
                        ExecutableReadSnapshot snapshot = service.ReadSnapshot();
                        ExecutablePatchInspection inspection = snapshot.Inspection;
                        if (!CanWrite(inspection)) throw new InvalidOperationException("EXE版本或功能状态不可确认。");
                        ExecutableFeatureUiIntent intent = forceClose
                            ? ExecutableFeatureUiPresentation.BuildIntent(definition, false, "original") : tierChange
                            ? ExecutableFeatureUiPresentation.BuildTierSelectionIntent(definition, inspection, selectedVariant)
                            : ExecutableFeatureUiPresentation.BuildToggleIntent(definition, inspection, selectedVariant);
                        if (intent == null)
                        {
                            result.Inspection = inspection;
                            result.Message = ExecutableFeatureUiPresentation.StateFor(definition, inspection) == ExecutablePatchState.Original
                                ? definition.DisplayName + "仍关闭；待开启档位：" + ExecutableFeatureUiPresentation.DescribeVariant(definition, selectedVariant)
                                : definition.DisplayName + "已处于所选档位；未写入文件。";
                            return result;
                        }
                        result.Message = ExecuteFeatureChange(intent, snapshot);
                        result.Inspection = service.Inspect();
                        if (!IsTargetConfirmed(result.Inspection, intent))
                            result.Message += "；重读状态不符合目标，界面已显示实际读取值。";
                    }
                    catch (Exception error)
                    {
                        result.Message = definition.DisplayName + "操作失败：" +
                            ExecutableFeatureUiPresentation.LocalizeServiceMessage(error.Message);
                        try { result.Inspection = service.Inspect(); }
                        catch (Exception readError) { result.ReadError = readError; }
                    }
                    finally { service.DiscardDraft(); }
                    return result;
                },
                delegate(FeatureOperationResult result, Exception failure)
                {
                    plan = null;
                    discardPreview.Enabled = false;
                    RefreshFromInspection(result == null ? null : result.Inspection, null,
                        failure ?? (result == null ? null : result.ReadError));
                    status.Text = failure == null ? result.Message : "操作失败：" + failure.Message;
                    if (preview.Visible) preview.Text = status.Text;
                    UpdateFeatureToolTips(controls);
                });
        }

        private string ExecuteFeatureChange(ExecutableFeatureUiIntent intent, ExecutableReadSnapshot snapshot)
        {
            var executableIntents = intent.ToggleIntents.Select(item => new ProfileExecutableIntent(item.Key, item.Value))
                .Concat(intent.CandidateIntents.Select(item => new ProfileExecutableIntent(item.Key, item.Value)));
            if (WalkerSpeedModelRestore.ClosedOptions(executableIntents).Length > 0)
            {
                var joint = WalkerSpeedModelRestore.Prepare(application, intent);
                if (joint.Issues.Count > 0) throw new InvalidDataException(joint.Preview);
                if (!joint.CanApplyAll)
                {
                    string reason;
                    if (!joint.VerifyInputsCurrent(out reason) || !joint.VerifyWalkerOriginal())
                        throw new InvalidDataException(reason ?? "EXE与Model未能确认全部恢复原版。");
                    return "EXE与对应Model行人移速已为原版；重读确认完成。";
                }
                var restored = joint.ApplyAll(application.CreateFileTransaction());
                if (!restored.Succeeded || !restored.TargetMatchesExpectedState) throw new InvalidDataException(restored.Message);
                return "EXE与对应五难度Model行人移速已恢复原版；请重新运行游戏。";
            }
            ExecutablePatchPlan operationPlan = service.CreateUnifiedProfilePlanFromSnapshot(
                intent.ToggleIntents, intent.CandidateIntents, false, snapshot);
            if (String.Equals(operationPlan.InputFingerprint, operationPlan.OutputFingerprint, StringComparison.OrdinalIgnoreCase))
                return "当前功能已处于所选状态；未写入文件。";
            ExecutablePatchOperationResult result = service.ApplyPendingPlan();
            return result.Succeeded ? intent.Definition.DisplayName + "已完成；已按EXE重读状态刷新。"
                : ExecutableFeatureUiPresentation.LocalizeServiceMessage(result.Message);
        }

        private static bool IsTargetConfirmed(ExecutablePatchInspection inspection, ExecutableFeatureUiIntent intent)
        {
            if (inspection == null || !inspection.SupportedVersion) return false;
            if (intent.CandidateIntents.Count > 0)
            {
                return intent.CandidateIntents.All(target =>
                {
                    ExecutablePatchState current = inspection.StateFor(target.Key);
                    return target.Value == "original"
                        ? current == ExecutablePatchState.Original
                        : current == ExecutablePatchState.Applied &&
                            String.Equals(inspection.VariantFor(target.Key), target.Value, StringComparison.Ordinal);
                });
            }
            ExecutablePatchState state = inspection.StateFor(intent.Definition.PatchId);
            if (intent.Enabled)
            {
                return !inspection.RequiresByteLayoutUpgrade(intent.Definition.PatchId) &&
                    state == ExecutablePatchState.Applied &&
                    (!intent.Definition.HasTierSelector ||
                     String.Equals(inspection.VariantFor(intent.Definition.PatchId), intent.VariantId,
                        StringComparison.Ordinal));
            }
            return state == ExecutablePatchState.Original;
        }

        private void TogglePreview(object sender, EventArgs e)
        {
            bool busy = UiOperationRunner.IsBusy(this);
            if (busy && !UiOperationRunner.IsReadOnlyBusy(this)) return;
            if (root.RowStyles[4].Height > 0)
            {
                preview.Visible = false;
                root.RowStyles[4].Height = 0;
                previewDetails.Text = "查看预览";
                return;
            }

            preview.Visible = true;
            root.RowStyles[4].Height = 150;
            previewDetails.Text = "收起预览";
            if (plan == null && !busy) BeginCurrentStatePreview(null);
        }

        private sealed class PreviewResult
        {
            internal ExecutablePatchPlan Plan;
            internal ExecutablePatchInspection Inspection;
            internal IList<string> MigrationNotes;
        }

        private Dictionary<string, string> CapturePendingVariants()
        {
            // Unopened rows have no pending user choice. Include their registered defaults
            // so preview/export cover every feature independently of control creation.
            return ExecutableFeatureUiPresentation.Definitions.ToDictionary(definition => definition.PatchId,
                definition => featureControls.ContainsKey(definition.PatchId)
                    ? SelectedVariantId(featureControls[definition.PatchId]) : definition.EnabledVariantId,
                StringComparer.Ordinal);
        }

        private PreviewResult PrepareCurrentStatePreview(IDictionary<string, string> pendingVariants)
        {
            ExecutableReadSnapshot snapshot = service.ReadSnapshot();
            ExecutablePatchInspection inspection = snapshot.Inspection;
            if (!CanWrite(inspection)) throw new InvalidOperationException("EXE版本或功能状态不可确认，当前不能生成计划预览。");
            var toggles = new Dictionary<string, bool>(StringComparer.Ordinal);
            var candidates = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ExecutableFeatureUiDefinition definition in ExecutableFeatureUiPresentation.Definitions)
            {
                if (definition.PatchId == ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId || IsAggregateFeatureGroup(definition.PatchId)) continue;
                if (ExecutableFeatureUiPresentation.UsesGroupRules(definition.PatchId))
                {
                    foreach (string targetId in ExecutableFeatureGroupRules.TargetIds(definition.PatchId))
                    {
                        ExecutablePatchState state = inspection.StateFor(targetId);
                        if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied)
                            throw new InvalidOperationException("组内子项状态不可确认：" + targetId);
                        string variant = state == ExecutablePatchState.Original ? "original" : inspection.VariantFor(targetId);
                        if (String.IsNullOrEmpty(variant)) throw new InvalidOperationException("组内子项档位不可确认：" + targetId);
                        candidates.Add(targetId, variant);
                    }
                    continue;
                }
                ExecutableFeatureUiIntent intent = ExecutableFeatureUiPresentation.BuildIntentFromCurrentState(
                    definition, inspection, pendingVariants[definition.PatchId]);
                foreach (var pair in intent.ToggleIntents) toggles.Add(pair.Key, pair.Value);
                foreach (var pair in intent.CandidateIntents) candidates.Add(pair.Key, pair.Value);
            }
            ExecutablePatchPlan prepared = service.CreateUnifiedProfilePlanFromSnapshot(toggles, candidates, false, snapshot);
            return new PreviewResult { Plan = prepared, Inspection = inspection,
                MigrationNotes = ExecutableFeatureUiPresentation.CurrentStateMigrationNotes(inspection, prepared.TargetVariants) };
        }

        private void DisplayCurrentStatePreview(PreviewResult result)
        {
            RefreshFromInspection(result.Inspection, null, null);
            plan = result.Plan;
            planMigrationNotes = result.MigrationNotes;
            preview.Text = FormatPlanPreview(plan, planMigrationNotes);
            discardPreview.Enabled = true;
            status.Text = planMigrationNotes.Count == 0
                ? "预览已生成；没有写入目标 Zeus.exe。当前已关闭功能保持关闭。"
                : "导出计划包含旧布局更新：" + String.Join("；", planMigrationNotes.ToArray());
        }

        private void BeginCurrentStatePreview(Action afterPreview)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            Dictionary<string, string> variants = CapturePendingVariants();
            UiOperationRunner.Run(this, "正在生成预览…", text => status.Text = text,
                () => PrepareCurrentStatePreview(variants), delegate(PreviewResult result, Exception error)
                {
                    if (error != null) { ShowPreviewFailure(error); return; }
                    DisplayCurrentStatePreview(result);
                    if (afterPreview != null) afterPreview();
                });
        }

        // Purely synchronous seam retained for hidden diagnostics; user actions use the runner.
        private ExecutablePatchPlan CreateCurrentStatePreview()
        {
            try { DisplayCurrentStatePreview(PrepareCurrentStatePreview(CapturePendingVariants())); return plan; }
            catch (Exception error) { ShowPreviewFailure(error); return null; }
        }

        private void ShowPreviewFailure(Exception error)
        {
            InvalidatePreview();
            preview.Text = "无法生成预览：" + ExecutableFeatureUiPresentation.LocalizeServiceMessage(error.Message);
            status.Text = "预览生成失败；当前EXE状态保持原值。";
        }

        private static string FormatPlanPreview(ExecutablePatchPlan value,IList<string> migrations)
        {
            List<string> lines = new List<string>();
            lines.Add(migrations.Count == 0 ? "当前 EXE 状态快照（预览，不写入目标文件）"
                : "EXE 导出计划（包含旧布局更新，尚未写入目标文件）");
            lines.AddRange(migrations);
            foreach (ExecutableFeatureUiDefinition definition in ExecutableFeatureUiPresentation.Definitions)
            {
                if (definition.PatchId == AnnualTradePatchCatalog.QuantityId ||
                    ExecutableFeatureGroupRules.IsGroupId(definition.PatchId)) continue;
                string variant;
                if (value.TargetVariants.TryGetValue(definition.PatchId, out variant))
                    lines.Add(definition.DisplayName + "：" +
                        ExecutableFeatureUiPresentation.DescribePlanTarget(definition, variant));
            }
            AddFoodGroupPlanLine(lines, value.TargetVariants);
            AddAnnualTradePlanLine(lines, value.TargetVariants);
            ExecutableFeatureUiDefinition allOrdinary = ExecutableFeatureUiPresentation.Find(
                ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId);
            string[] ordinaryTargets = ProductionPatchCandidateCatalog.OrdinaryGroupIds
                .Where(value.TargetVariants.ContainsKey)
                .Select(id => value.TargetVariants[id]).Distinct(StringComparer.Ordinal).ToArray();
            bool fullProductionTarget = ordinaryTargets.Length == 1 &&
                ProductionPatchCandidateCatalog.AllProductionIds.All(value.TargetVariants.ContainsKey) &&
                new[] { ProductionPatchCandidateCatalog.HorseMaximumId, ProductionPatchCandidateCatalog.ChariotMaximumId }
                    .All(id => value.TargetVariants[id] == (ordinaryTargets[0] == "original" ? "original" : "maximum"));
            if (fullProductionTarget)
                lines.Add(allOrdinary.DisplayName + "：" +
                    ExecutableFeatureUiPresentation.DescribePlanTarget(allOrdinary, ordinaryTargets[0]) +
                    (ordinaryTargets[0] == "original" ? String.Empty : "；马匹6匹、战车4辆"));
            int changedBytes = 0;
            for (int i = 0; i < value.InputBytes.Length && i < value.OutputBytes.Length; i++)
                if (value.InputBytes[i] != value.OutputBytes[i]) changedBytes++;
            lines.Add("登记区间：" + value.Ranges.Count + " 段；实际变化：" + changedBytes + " 字节");
            lines.Add("输入 SHA-256：" + value.InputFingerprint);
            lines.Add("输出 SHA-256：" + value.OutputFingerprint);
            lines.Add("计划按当前启闭状态及上方列出的布局更新生成；关闭功能的待开启档位不会进入计划。");
            return String.Join(Environment.NewLine, lines.ToArray());
        }

        private static bool IsAggregateFeatureGroup(string patchId)
        {
            return patchId == ExecutableFeatureGroupRules.AllHousingId ||
                patchId == ExecutableFeatureGroupRules.AllFastId ||
                patchId == ExecutableFeatureGroupRules.AllInputId || patchId == WalkerSpeedPatchCatalog.Id;
        }

        private static void AddFoodGroupPlanLine(List<string> lines,
            IDictionary<string, string> targets)
        {
            IList<string> foodIds = ExecutableFeatureGroupRules.TargetIds(ExecutableFeatureGroupRules.FoodId);
            if (!foodIds.All(targets.ContainsKey)) return;
            int enabled = foodIds.Count(id => !String.Equals(targets[id], "original", StringComparison.Ordinal));
            ExecutableFeatureUiDefinition food = ExecutableFeatureUiPresentation.Find(
                ExecutableFeatureGroupRules.FoodId);
            string target = enabled == 0 ? "original" : enabled == foodIds.Count ? "enabled" : null;
            string description = target == null
                ? "部分开启（" + enabled + "/" + foodIds.Count + " 种食物）"
                : ExecutableFeatureUiPresentation.DescribePlanTarget(food, target);
            lines.Add(food.DisplayName + "：" + description);
        }

        private static void AddAnnualTradePlanLine(List<string> lines,
            IDictionary<string, string> targets)
        {
            string quantityVariant;
            string unlimitedVariant;
            if (!targets.TryGetValue(AnnualTradePatchCatalog.QuantityId, out quantityVariant) ||
                !targets.TryGetValue(AnnualTradePatchCatalog.UnlimitedId, out unlimitedVariant)) return;
            ExecutableFeatureUiDefinition quantity = ExecutableFeatureUiPresentation.Find(
                AnnualTradePatchCatalog.QuantityId);
            string selectedVariant = String.Equals(unlimitedVariant, "original", StringComparison.Ordinal)
                ? quantityVariant : "unlimited";
            lines.Add(quantity.DisplayName + "：" +
                ExecutableFeatureUiPresentation.DescribePlanTarget(quantity, selectedVariant));
        }

        private void ExportPlan(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            if (plan == null) { BeginCurrentStatePreview(() => ExportPlan(sender, e)); return; }
            string destination;
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = planMigrationNotes.Count == 0 ? "导出当前 EXE 状态计划"
                    : "导出计划：" + String.Join("；", planMigrationNotes.ToArray());
                dialog.FileName = "Zeus.exe";
                dialog.Filter = "Windows 可执行文件|*.exe|所有文件|*.*";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                destination = dialog.FileName;
            }
            UiOperationRunner.Run(this, "正在导出 Zeus.exe…", text => status.Text = text,
                delegate
                {
                    var result = new FeatureOperationResult();
                    try
                    {
                        var exported = service.ExportPendingPlan(destination);
                        result.Message = ExecutableFeatureUiPresentation.LocalizeServiceMessage(exported.Message);
                        if (exported.Succeeded) result.Message += Environment.NewLine + "导出清单：" +
                            Path.Combine(Path.GetDirectoryName(destination), "ZeusTweaker-exe-export-manifest.json");
                        if (!exported.TargetMatchesExpectedState) service.DiscardDraft();
                    }
                    catch (Exception error) { service.DiscardDraft(); result.Message = "导出失败：" + error.Message; }
                    try { result.Inspection = service.Inspect(); }
                    catch (Exception error) { result.ReadError = error; }
                    return result;
                }, delegate(FeatureOperationResult result, Exception failure)
                {
                    if (failure != null) { ShowPreviewFailure(failure); return; }
                    InvalidatePreview();
                    RefreshFromInspection(result.Inspection, null, result.ReadError);
                    status.Text = result.Message;
                    if (preview.Visible) preview.Text = (plan == null ? String.Empty : FormatPlanPreview(plan, planMigrationNotes) + Environment.NewLine) + result.Message;
                });
        }

        private void DiscardPreview(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            InvalidatePreview();
            preview.Text = "预览已撤销；目标 Zeus.exe 未改变。";
            status.Text = "预览已撤销。";
        }



        private void InvalidatePreview()
        {
            service.DiscardDraft();
            plan = null;
            planMigrationNotes=new string[0];
            discardPreview.Enabled = false;
        }

        private static bool CanWrite(ExecutablePatchInspection inspection)
        {
            return inspection != null && inspection.SupportedVersion && inspection.PatchStates.Values.All(state =>
                state == ExecutablePatchState.Original || state == ExecutablePatchState.Applied);
        }

        private ExecutablePatchInspection ReadAndRefresh(string message, bool updateStatus)
        {
            try { return RefreshFromInspection(service.Inspect(), message, null); }
            catch (Exception error) { return RefreshFromInspection(null, message, error); }
        }

        private ExecutablePatchInspection RefreshFromInspection(ExecutablePatchInspection inspection, string message, Exception failure)
        {
            renderedInspection = inspection;
            renderedFailure = failure;
            root.SuspendLayout();
            try
            {
                if (failure != null) throw failure;
                if (inspection == null) throw new InvalidOperationException("无法读取EXE状态。");
                bool safe = CanWrite(inspection);
                updatingControls = true;
                foreach (FeatureControls controls in featureControls.Values)
                {
                    ExecutablePatchState featureState = ExecutableFeatureUiPresentation.StateFor(controls.Definition, inspection);
                    string visibleState = ExecutableFeatureUiPresentation.DescribeCurrentState(
                        controls.Definition, inspection);
                    controls.Toggle.Enabled = safe;
                    string writeGateNotice = !inspection.SupportedVersion
                        ? "当前EXE版本或文件结构未知，所有写入操作已停用。"
                        : !safe ? "检测到冲突或部分应用状态，所有写入操作已停用。" : String.Empty;
                    if (!String.IsNullOrWhiteSpace(writeGateNotice))
                        visibleState = writeGateNotice + "本项状态：" + visibleState;
                    bool active = featureState == ExecutablePatchState.Applied;
                    bool mixed = ExecutableFeatureUiPresentation.IsMixed(controls.Definition, inspection);
                    bool mixedOrdinaryAggregate = mixed && controls.Definition.PatchId ==
                        ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId;
                    if (mixedOrdinaryAggregate) visibleState += "；请选择统一档位";
                    bool drawingUpgrade = inspection.RequiresByteLayoutUpgrade(controls.Definition.PatchId);
                    bool isMarket = controls.Definition.PatchId == RetiredMarketPatchCatalog.StockId;
                    bool marketUpgrade = isMarket && MarketStockGeneration3.IsCurrent(inspection.VariantFor(RetiredMarketPatchCatalog.StockId));
                    bool retiredMarket = isMarket && !marketUpgrade;
                    string upgradeNotice = marketUpgrade ? "；待更新马匹采购修复" : retiredMarket ? "；旧市场补丁待清理" : "；待更新绘制";
                    if (drawingUpgrade) visibleState += upgradeNotice;
                    controls.CurrentState.Text = ExecutableFeatureUiPresentation.DescribeCompactCurrentState(controls.Definition, inspection) +
                        (drawingUpgrade ? upgradeNotice : mixedOrdinaryAggregate ? "；请选择统一档位" : String.Empty);
                    controls.CurrentState.AccessibleDescription = visibleState;
                    string buttonState = drawingUpgrade ? (marketUpgrade ? "更新采购" : retiredMarket ? "清理旧补丁" : "更新绘制") : featureState == ExecutablePatchState.Original ? "开启" :
                        mixed && ExecutableFeatureGroupRules.IsGroupId(controls.Definition.PatchId)
                            ? "全部开启"
                            : featureState == ExecutablePatchState.Applied ? "关闭" : "不可用";
                    controls.Toggle.Text = buttonState;
                    controls.Toggle.BackColor = !safe ? EditorVisualTheme.DisabledBack :
                        mixed ? EditorVisualTheme.NoticeBack : active ? EditorVisualTheme.EnabledBack : EditorVisualTheme.GroupHeaderBack;
                    controls.Toggle.ForeColor = !safe ? EditorVisualTheme.DisabledText :
                        mixed ? EditorVisualTheme.NoticeText : active ? EditorVisualTheme.EnabledText : EditorVisualTheme.Accent;
                    controls.Toggle.Font = active ? activeToggleFont : Font;
                    controls.Toggle.AccessibleDescription = visibleState +
                        (String.IsNullOrWhiteSpace(controls.Definition.FixedEffectText) ? String.Empty :
                            "；" + controls.Definition.FixedEffectText) +
                        "；" + (!safe
                            ? "当前安全核验未通过，操作已停用。"
                            : drawingUpgrade
                            ? (marketUpgrade ? "点击保留当前市场档位并更新马匹采购修复。" : retiredMarket ? "点击清理已登记旧市场补丁并恢复本功能原版。" : "点击保持当前容量并更新货物绘制；更新后按按钮可关闭。")
                            : "点击此按钮切换本项功能。");
                    if (controls.TierSelector != null)
                    {
                        if (active)
                        {
                            string actualVariant = ExecutableFeatureUiPresentation.VariantFor(controls.Definition, inspection);
                            if (!String.IsNullOrEmpty(actualVariant)) SelectVariant(controls, actualVariant);
                            else if (mixedOrdinaryAggregate) controls.TierSelector.SelectedIndex = -1;
                            else if (!controls.SelectorInitialized &&
                                !(mixed && ExecutableFeatureUiPresentation.UsesGroupRules(controls.Definition.PatchId)))
                                SelectVariant(controls, controls.Definition.EnabledVariantId);
                            controls.SelectorInitialized = true;
                        }
                        else if (!controls.SelectorInitialized || SelectedVariantId(controls) == null)
                        {
                            SelectVariant(controls, controls.Definition.EnabledVariantId);
                            controls.SelectorInitialized = true;
                        }
                        controls.TierSelector.Enabled = safe;
                        controls.TierSelector.Tag = controls.Definition;
                        controls.TierSelector.AccessibleDescription = controls.Definition.DisplayName +
                            (!safe ? "；" + writeGateNotice + "操作已停用。"
                                : active ? mixedOrdinaryAggregate
                                ? "当前两组档位混合；请选择统一档位以立即应用。"
                                : "当前已开启；改档将立即应用。"
                                : "当前已关闭；改档仅保存待开启选择。");
                    }
                    UpdateFeatureToolTips(controls);
                }
                RefreshProductionSuboptionsSummary(inspection);
                RefreshSuboptionGroupSummaries(inspection);
                updatingControls = false;

                if (!inspection.SupportedVersion)
                {
                    currentState.Text = "当前 Zeus.exe 版本或文件结构未知；所有写入操作已停用。";
                    currentState.ForeColor = EditorVisualTheme.NoticeText;
                }
                else if (!safe)
                {
                    currentState.Text = "检测到冲突或部分应用状态；所有写入操作已停用。";
                    currentState.ForeColor = EditorVisualTheme.NoticeText;
                }
                else
                {
                    currentState.Text = "当前 Zeus.exe 版本已识别；实际颜色和状态来自重新读取。";
                    currentState.ForeColor = EditorVisualTheme.MutedText;
                }
                if (message != null) status.Text = message;
                return inspection;
            }
            catch (Exception error)
            {
                renderedInspection = null;
                renderedFailure = error;
                updatingControls = false;
                currentState.Text = "当前 Zeus.exe 状态不可确认；所有写入操作已停用。";
                currentState.ForeColor = EditorVisualTheme.NoticeText;
                string failureReason = ExecutableFeatureUiPresentation.LocalizeServiceMessage(error.Message);
                foreach (FeatureControls controls in featureControls.Values)
                {
                    controls.Toggle.Enabled = false;
                    controls.Toggle.Text = "不可用";
                    controls.Toggle.BackColor = EditorVisualTheme.DisabledBack;
                    controls.Toggle.ForeColor = EditorVisualTheme.DisabledText;
                    if (controls.TierSelector != null) controls.TierSelector.Enabled = false;
                    controls.CurrentState.Text = "状态未知；操作不可用";
                    controls.CurrentState.AccessibleDescription = controls.CurrentState.Text +
                        (String.IsNullOrWhiteSpace(failureReason) ? String.Empty : "；" + failureReason);
                    controls.Toggle.AccessibleDescription = controls.CurrentState.AccessibleDescription;
                    if (controls.TierSelector != null)
                        controls.TierSelector.AccessibleDescription = controls.CurrentState.AccessibleDescription;
                    UpdateFeatureToolTips(controls);
                }
                RefreshProductionSuboptionsSummary(null);
                RefreshSuboptionGroupSummaries(null);
                if (plan != null && !readOnlyOperation) InvalidatePreview();
                if (message != null || failure != null)
                    status.Text = (message == null ? String.Empty : message + Environment.NewLine) +
                        ExecutableFeatureUiPresentation.LocalizeServiceMessage(error.Message);
                return null;
            }
            finally
            {
                if (readOnlyOperation) FreezeWriteControls();
                root.ResumeLayout(false);
            }
        }

        private void RefreshState(string message, bool updateStatus)
        {
            ReadAndRefresh(message, updateStatus);
            if (message == null && updateStatus)
                status.Text = "当前按钮及颜色只反映 EXE 实际状态；";
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            service.DiscardDraft();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (activeToggleFont != null) activeToggleFont.Dispose();
                if (featureScopeToolTip != null) featureScopeToolTip.Dispose();
                if (productionSuboptionsSummary != null) productionSuboptionsSummary.Dispose();
                foreach (SuboptionGroupControls group in suboptionGroups.Values)
                    if (group.Summary != null) group.Summary.Dispose();
                foreach (FeatureControls controls in featureControls.Values)
                    if (controls.CurrentState != null) controls.CurrentState.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
