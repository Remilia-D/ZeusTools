using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    // A view over the same target as the Model, EXE and profile pages. All reads,
    // plans and writes are performed by the unified C# services.
    internal sealed class UnifiedLocalizationPage : UserControl, IUiReadOnlyOperationView
    {
        private readonly MainForm operationOwner;
        private readonly Action<string> operationCompleted;
        private readonly Action<bool> recoveryChanged;
        private readonly string targetDirectory;
        private readonly TextBox inspectionText;
        private readonly TextBox previewText;
        private readonly Label operationStatus;
        private readonly CheckBox resolution;
        private string preservedResolution = "1024x768";
        private readonly CheckBox chinese;
        private readonly CheckBox animation;
        private readonly CheckBox ddraw;
        private readonly CheckBox uncapped;
        private readonly CheckBox entityCapacity;
        private readonly CheckBox customAdventure;
        private readonly CheckBox animationFreeze;
        private readonly CheckBox animationRepair;
        private readonly CheckBox keyboardRemapping;
        private readonly CheckBox cityExport;
        private readonly Control targetChoices;
        private readonly Button applyButton;
        private readonly Button upgradeQolButton;
        private readonly Button upgradeCapacityButton, checkSaveButton;
        private int preservedCapacityRevision = 2;
        private readonly Button restoreInitialButton;
        private readonly Button recoverButton;
        private readonly Button approveConflictsButton;
        private readonly HashSet<string> approvedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private UnifiedInstallInspection inspection;
        private UnifiedInstallPlan pendingPlan;
        private bool readingChoices;
        private bool operationRunning;
        private bool restoreMode;
        private bool hasUserTargetChoices;
        private bool readOnlyChecking;
        private UnifiedPendingChanges pendingChanges;
        private readonly FlowLayoutPanel content;
        private readonly FlowLayoutPanel maintenanceActions;
        private readonly List<GreekFeatureRow> featureRows = new List<GreekFeatureRow>();
        private readonly Dictionary<string, Label> groupHeaders = new Dictionary<string, Label>();
        private readonly Dictionary<string, string> featureGroups = new Dictionary<string, string>();
        private string filterQuery;
        private bool filterPending, filterDisabled;
        private Action afterMaintenanceInspection;
        private bool arrangingFeatures;
        private readonly HashSet<string> visibleFeatureIds = new HashSet<string>();

        public void SetReadOnlyOperation(bool active)
        {
            readOnlyChecking = active;
            UpdateButtonState();
        }

        internal string BoundDirectory { get { return targetDirectory; } }
        internal UnifiedInstallPlan PendingPlan { get { return pendingPlan; } }
        internal bool ApplyEnabled { get { return applyButton.Enabled; } }
        internal bool HasUnappliedChanges
        {
            get { return pendingChanges != null ? featureRows.Any(row => FeatureNavigationCatalog.IsPending(pendingChanges, row.FeatureId)) :
                hasUserTargetChoices || (inspection != null && inspection.Supported && inspection.State != null &&
                !SameState(CurrentTargetChoices(), inspection.State)); }
        }

        internal UnifiedLocalizationPage(MainForm operationOwner, string directory,
            Action<string> operationCompleted, Action<bool> recoveryChanged)
        {
            if (operationOwner == null) throw new ArgumentNullException("operationOwner");
            this.operationOwner = operationOwner;
            this.operationCompleted = operationCompleted;
            this.recoveryChanged = recoveryChanged;
            targetDirectory = Path.GetFullPath(directory);
            Name = "UnifiedLocalizationContent";
            Font = EditorVisualTheme.BodyFont();
            BackColor = EditorVisualTheme.PageBack;
            Dock = DockStyle.Fill;

            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8, 4, 8, 12) };
            content = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty };
            scroll.Controls.Add(content);
            Controls.Add(scroll);
            scroll.SizeChanged += delegate { ResizeContent(Math.Max(120, scroll.ClientSize.Width - scroll.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth)); };
            var choices = new Panel { Name = "UnifiedTargetChoices", Margin = Padding.Empty, Padding = Padding.Empty };
            targetChoices = choices;
            content.Controls.Add(choices);
            chinese = NewChoice("Chinese", "简体中文汉化");
            animation = NewChoice("Animation", "慢动画修复");
            ddraw = NewChoice("DDraw", @"无边框\窗口模式");
            ddraw.ThreeState = true;
            ddraw.CheckedChanged -= TargetChanged;
            ddraw.CheckStateChanged += TargetChanged;
            uncapped = NewChoice("Uncapped", "解除帧率上限");
            entityCapacity = NewChoice("EntityCapacity", "数据上限翻倍");
            customAdventure = NewChoice("CustomAdventure", "自定义冒险读取修复");
            animationFreeze = NewChoice("AnimationFreeze", "动画静止修复");
            keyboardRemapping = NewChoice("KeyboardRemapping", "自定义键位绑定");
            cityExport = NewChoice("CityExport", "城市全景图导出");
            animation.Visible = animationFreeze.Visible = false;
            choices.Controls.AddRange(new Control[] { animation, animationFreeze });
            animationRepair = NewChoice("AnimationRepair", "动画修复");
            animationRepair.ThreeState = true;
            animationRepair.CheckedChanged -= TargetChanged;
            animationRepair.CheckStateChanged += AnimationRepairChanged;
            resolution = NewChoice("Resolution", "游戏内分辨率");
            AddGroup(choices, "汉化");
            AddFeature(choices, "Chinese", new TargetToggleButtons(chinese));
            AddGroup(choices, "显示");
            AddFeature(choices, "Resolution", new TargetToggleButtons(resolution));
            AddFeature(choices, "DDraw", new TargetToggleButtons(ddraw));
            AddFeature(choices, "Uncapped", new TargetToggleButtons(uncapped));
            AddGroup(choices, "修复");
            AddFeature(choices, "Animation", new TargetToggleButtons(animationRepair));
            AddFeature(choices, "CustomAdventure", new TargetToggleButtons(customAdventure));
            AddFeature(choices, "EntityCapacity", new TargetToggleButtons(entityCapacity));
            AddGroup(choices, "便捷功能");
            AddFeature(choices, "KeyboardRemapping", new TargetToggleButtons(keyboardRemapping));
            AddFeature(choices, "CityExport", new TargetToggleButtons(cityExport));
            upgradeQolButton = NewButton("UpgradeQolRuntime", "更新显示与便捷功能", delegate
            {
                if (pendingChanges == null || inspection == null || !inspection.QolNeedsUpgrade) return;
                UnifiedTargetState target = pendingChanges.InstallationTarget;
                if (target == null) return;
                if (target.KeyboardRemapping) pendingChanges.StageInstallationField("KeyboardRemapping", true);
                if (target.CityExport) pendingChanges.StageInstallationField("CityExport", true);
                if (target.Resolution != null) pendingChanges.StageInstallationField("Resolution", target.Resolution);
            });
            upgradeQolButton.Visible = false;
            content.Controls.Add(upgradeQolButton);
            upgradeCapacityButton = NewButton("UpgradeDataLimits", "将旧3000档升级为数据上限翻倍", delegate
            {
                if (pendingChanges != null && inspection != null && inspection.State != null && inspection.State.EffectiveCapacityRevision == 1)
                    pendingChanges.StageInstallationField("EntityCapacity", 2);
            });
            upgradeCapacityButton.Visible = false;
            content.Controls.Add(upgradeCapacityButton);
            checkSaveButton = NewButton("CheckSaveCapacity", "检查存档容量（只读）", delegate { CheckSaveCapacity(); });
            content.Controls.Add(checkSaveButton);
            previewText = new TextBox { Name = "UnifiedPreview", Multiline = true, ReadOnly = true,
                Height = 180, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                BorderStyle = BorderStyle.None, ForeColor = EditorVisualTheme.Text,
                BackColor = EditorVisualTheme.CardBack, Margin = new Padding(0, 16, 0, 8), Visible = false };
            content.Controls.Add(previewText);
            maintenanceActions = new FlowLayoutPanel { AutoSize = true, WrapContents = true,
                Margin = new Padding(0, 0, 0, 8), Visible = false };
            applyButton = NewButton("ApplyUnifiedChanges", "执行安装前恢复", ApplyPreview);
            restoreInitialButton = NewButton("PreviewRestoreInitial", "重新预览安装前恢复", delegate { BeginPreview(true); });
            recoverButton = NewButton("RecoverUnifiedTransaction", "恢复未完成操作", RecoverTransaction);
            approveConflictsButton = NewButton("ApproveUnifiedConflicts", "批准冲突并重预览", ApproveConflicts);
            // Normal settings are submitted only through the common pending bar.
            maintenanceActions.Controls.AddRange(new Control[] { applyButton, restoreInitialButton,
                recoverButton, approveConflictsButton });
            content.Controls.Add(maintenanceActions);
            inspectionText = new TextBox { Name = "UnifiedInspection", Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.None, WordWrap = true, BorderStyle = BorderStyle.None,
                BackColor = EditorVisualTheme.PageBack, ForeColor = EditorVisualTheme.NoticeText,
                Margin = new Padding(0, 12, 0, 0), Visible = false };
            content.Controls.Add(inspectionText);
            operationStatus = new Label { Name = "UnifiedOperationStatus", AutoSize = true,
                Margin = new Padding(0, 12, 0, 8), ForeColor = EditorVisualTheme.MutedText,
                Text = String.Empty, Visible = false };
            operationStatus.TextChanged += delegate { operationStatus.Visible = !String.IsNullOrWhiteSpace(operationStatus.Text); };
            content.Controls.Add(operationStatus);
            ResizeContent(700);
            UpdateButtonState();
        }

        private void AddGroup(Panel choices, string title)
        {
            var header = new Label { Text = title, Height = 34, ForeColor = EditorVisualTheme.Text,
                Font = new Font(Font.FontFamily, 11F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent, Margin = new Padding(0, 24, 0, 10), Padding = Padding.Empty };
            groupHeaders.Add(title, header); choices.Controls.Add(header);
        }

        private void AddFeature(Panel choices, string id, Control action)
        {
            FeatureNavigationEntry entry = FeatureNavigationCatalog.Find(id);
            var row = new GreekFeatureRow(id, entry.DisplayName, entry.Description, action, entry.ImportantNotice);
            featureRows.Add(row); featureGroups.Add(id, entry.Group); visibleFeatureIds.Add(id); choices.Controls.Add(row);
            row.SizeChanged += delegate { LayoutFeatures(); };
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (content != null && operationStatus != null) ResizeContent(content.Width);
        }

        private void ResizeContent(int width)
        {
            content.SuspendLayout();
            try
            {
                content.Width = width;
                foreach (Control control in content.Controls) control.Width = Math.Max(80, width - control.Margin.Horizontal);
                operationStatus.MaximumSize = new Size(width, 0);
                LayoutFeatures();
                LayoutInspection();
            }
            finally { content.ResumeLayout(true); }
        }

        private void LayoutFeatures()
        {
            if (arrangingFeatures || targetChoices == null) return;
            arrangingFeatures = true;
            targetChoices.SuspendLayout();
            try
            {
                int gap = Math.Max(10, (int)Math.Ceiling(12 * Font.Height / 19.0));
                var active = featureRows.Select(row => featureGroups[row.FeatureId]).Distinct().Where(group => featureRows.Any(row => featureGroups[row.FeatureId] == group && visibleFeatureIds.Contains(row.FeatureId))).ToList();
                int minimumWidth = (int)Math.Ceiling(440 * Math.Max(1, Font.Height / 19.0));
                int columns = Math.Max(1, Math.Min(active.Count, (targetChoices.Width + gap) / (minimumWidth + gap)));
                int width = Math.Max(80, (targetChoices.Width - (columns - 1) * gap) / columns);
                var heights = new List<int>();
                foreach (string group in active)
                {
                    int height = groupHeaders[group].Font.Height + 12;
                    foreach (GreekFeatureRow row in featureRows.Where(row => featureGroups[row.FeatureId] == group && visibleFeatureIds.Contains(row.FeatureId)))
                    { row.Width = width; height += row.Height + gap / 2; }
                    heights.Add(height + gap);
                }
                var starts = ColumnStarts(heights, columns);
                int y = 0, maximum = 0, column = 0;
                for (int i = 0; i < active.Count; i++)
                {
                    if (column + 1 < starts.Length && i == starts[column + 1])
                    { maximum = Math.Max(maximum, y); y = 0; column++; }
                    int x = column * (width + gap);
                    Label header = groupHeaders[active[i]];
                    header.SetBounds(x, y, width, header.Font.Height + 6); y = header.Bottom + 6;
                    foreach (GreekFeatureRow row in featureRows.Where(row => featureGroups[row.FeatureId] == active[i] && visibleFeatureIds.Contains(row.FeatureId)))
                    { row.Location = new Point(x, y); y = row.Bottom + gap / 2; }
                    y += gap;
                }
                targetChoices.Height = Math.Max(1, Math.Max(maximum, y) - gap);
            }
            finally { targetChoices.ResumeLayout(false); arrangingFeatures = false; }
        }

        private static int[] ColumnStarts(IList<int> heights, int columns)
        {
            int n = heights.Count;
            if (n == 0) return new[] { 0 };
            columns = Math.Max(1, Math.Min(columns, n));
            var sums = new int[n + 1];
            for (int i = 0; i < n; i++) sums[i + 1] = sums[i] + heights[i];
            var cost = new int[columns + 1, n + 1];
            var cuts = new int[columns + 1, n + 1];
            for (int end = 1; end <= n; end++) cost[1, end] = sums[end];
            for (int count = 2; count <= columns; count++)
                for (int end = count; end <= n; end++)
                {
                    cost[count, end] = Int32.MaxValue;
                    for (int cut = count - 1; cut < end; cut++)
                    {
                        int candidate = Math.Max(cost[count - 1, cut], sums[end] - sums[cut]);
                        if (candidate < cost[count, end]) { cost[count, end] = candidate; cuts[count, end] = cut; }
                    }
                }
            var result = new int[columns];
            for (int count = columns, end = n; count > 1; count--)
            { end = cuts[count, end]; result[count - 1] = end; }
            return result;
        }

        private void LayoutInspection()
        {
            if (inspectionText == null) return;
            int height = TextRenderer.MeasureText(inspectionText.Text, inspectionText.Font,
                new Size(Math.Max(64, inspectionText.Width), Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height + 8;
            int limit = Math.Max(200, inspectionText.Font.Height * 10);
            inspectionText.ScrollBars = height > limit ? ScrollBars.Vertical : ScrollBars.None;
            inspectionText.Height = Math.Min(limit, Math.Max(32, height));
        }

        private void DisplayInspection(string description, bool important)
        {
            // Normal state is shown on the overview and feature controls. Only
            // actionable errors/warnings use this existing feedback area below them.
            inspectionText.Text = important ? description : String.Empty;
            inspectionText.Visible = important;
            LayoutInspection();
        }

        internal void BindPendingChanges(UnifiedPendingChanges changes)
        {
            if (pendingChanges != null) pendingChanges.Changed -= PendingChanged;
            pendingChanges = changes;
            if (pendingChanges != null)
            {
                pendingChanges.Changed += PendingChanged;
                if (inspection != null) pendingChanges.ObserveInstallation(inspection);
                PendingChanged(this, EventArgs.Empty);
            }
        }

        private void PendingChanged(object sender, EventArgs e)
        {
            if (IsDisposed || pendingChanges == null) return;
            if (operationOwner.InvokeRequired)
            {
                try { operationOwner.BeginInvoke((Action)(() => PendingChanged(sender, e))); }
                catch (InvalidOperationException) { }
                return;
            }
            UnifiedTargetState target = pendingChanges.InstallationTarget;
            bool unknownDDraw = inspection != null && !inspection.DDrawKnown && !pendingChanges.IsFeaturePending("UnifiedTargetState.DDraw");
            if (target != null) DisplayTarget(target);
            if (unknownDDraw)
            {
                readingChoices = true;
                try { ddraw.CheckState = CheckState.Indeterminate; }
                finally { readingChoices = false; }
            }
            RefreshFeatureStates();
        }

        internal void ApplyFeatureFilter(string query, bool pendingOnly, bool disabledOnly)
        {
            filterQuery = query; filterPending = pendingOnly; filterDisabled = disabledOnly;
            visibleFeatureIds.Clear();
            foreach (GreekFeatureRow row in featureRows)
            { bool show = row.Matches(null, pendingOnly, false) && (!disabledOnly || (pendingChanges != null ? FeatureNavigationCatalog.IsDisabled(pendingChanges, row.FeatureId) : row.AppliedKnown && !row.AppliedEnabled)) && FeatureNavigationCatalog.Find(row.FeatureId).Matches(query); row.Visible = show; if (show) visibleFeatureIds.Add(row.FeatureId); }
            foreach (var pair in groupHeaders)
                pair.Value.Visible = featureRows.Any(row => featureGroups[row.FeatureId] == pair.Key && visibleFeatureIds.Contains(row.FeatureId));
            LayoutFeatures();
        }

        internal void FocusFeature(string id)
        {
            if (String.Equals(id, "AnimationFreeze", StringComparison.OrdinalIgnoreCase)) id = "Animation";
            GreekFeatureRow row = featureRows.FirstOrDefault(item => String.Equals(item.FeatureId, id, StringComparison.OrdinalIgnoreCase));
            if (row == null) return;
            row.Visible = true; visibleFeatureIds.Add(row.FeatureId); groupHeaders[featureGroups[row.FeatureId]].Visible = true; LayoutFeatures();
            ((ScrollableControl)content.Parent).ScrollControlIntoView(row);
            row.SelectNextControl(null, true, true, true, false);
        }

        private void RefreshFeatureStates()
        {
            UnifiedTargetState current = inspection == null ? null : inspection.State;
            UnifiedTargetState target = CurrentTargetChoices();
            foreach (GreekFeatureRow row in featureRows)
            {
                string before = current == null ? "尚未读取" : FeatureValue(current, row.FeatureId);
                string after = FeatureValue(target, row.FeatureId);
                bool known = current != null && inspection.Supported && (row.FeatureId != "DDraw" || inspection.DDrawKnown);
                if (row.FeatureId == "DDraw" && current != null && !inspection.DDrawKnown) before = "未识别";
                if (current != null && !inspection.Supported) before = inspection.Message ?? "不支持";
                if (row.FeatureId == "Uncapped" && inspection != null && inspection.LegacyFps60) before = "60 FPS（旧设置）";
                bool differs = pendingChanges != null ? FeatureNavigationCatalog.IsPending(pendingChanges, row.FeatureId) :
                    known && !String.Equals(before, after, StringComparison.Ordinal);
                row.SetState(before, after, known, differs, current != null && FeatureEnabled(current, row.FeatureId));
            }
            UpdateQolUpgradeButton();
            UpdateCapacityButtons();
            ApplyFeatureFilter(filterQuery, filterPending, filterDisabled);
        }

        private static bool FeatureEnabled(UnifiedTargetState state, string id)
        { return id == "Resolution" ? state.Resolution != null : id == "Animation" ? state.Animation || state.AnimationFreeze : FeatureValue(state, id) == "启用"; }
        private static string FeatureValue(UnifiedTargetState state, string id)
        {
            if (id == "Resolution") return state.Resolution == null ? "关闭" : "启用";
            if (id == "Animation") return state.Animation == state.AnimationFreeze ? (state.Animation ? "启用" : "关闭") : "部分启用";
            bool enabled = id == "Chinese" ? state.Chinese : id == "Animation" ? state.Animation :
                id == "DDraw" ? state.DDraw : id == "Uncapped" ? state.Uncapped : id == "EntityCapacity" ? state.EntityCapacity :
                id == "CustomAdventure" ? state.CustomAdventure : id == "KeyboardRemapping" ? state.KeyboardRemapping :
                id == "CityExport" ? state.CityExport : state.AnimationFreeze;
            return enabled ? "启用" : "关闭";
        }

        internal void BeginRestoreInitial()
        {
            EnsureMaintenanceInspection(delegate
            {
                if (inspection.NeedsRecovery) { operationStatus.Text = "请先恢复未完成事务。"; return; }
                if (!inspection.HasInitialBackup) { operationStatus.Text = "当前目录没有可用的安装前恢复快照。"; return; }
                BeginPreview(true);
            });
        }
        internal void BeginRecoverTransaction()
        {
            EnsureMaintenanceInspection(delegate
            {
                if (!inspection.NeedsRecovery) { operationStatus.Text = "当前目录没有未完成事务。"; return; }
                RecoverTransaction(this, EventArgs.Empty);
            });
        }
        private void EnsureMaintenanceInspection(Action action)
        {
            previewText.Visible = maintenanceActions.Visible = true;
            if (inspection != null && !operationRunning) { action(); return; }
            afterMaintenanceInspection = action;
            if (!operationRunning) RefreshForPageActivation();
        }

        private CheckBox NewChoice(string id, string label)
        {
            var result = new CheckBox
            {
                Name = "Unified" + id, Text = label, AutoSize = true, CheckState = CheckState.Indeterminate,
                Margin = new Padding(4, 3, 4, 3)
            };
            result.CheckedChanged += TargetChanged;
            return result;
        }

        private static Button NewButton(string name, string text, EventHandler click)
        {
            var button = new ModernButton { Name = name, Text = text, AutoSize = true,
                MinimumSize = new Size(0, 36), Margin = new Padding(0, 0, 8, 8), Kind = ModernButtonKind.Standard };
            button.Click += click;
            return button;
        }

        internal void RefreshForPageActivation()
        {
            if (operationRunning || IsDisposed) return;
            bool preserveChoices = HasUnappliedChanges;
            string previousPreview = pendingPlan == null ? null : previewText.Text;
            InvalidatePreview("正在重新读取目录；旧预览已撤销。");
            if (!String.IsNullOrEmpty(previousPreview)) previewText.Text = previousPreview + Environment.NewLine + "以上为上次预览，仅供查看；恢复前需重新生成预览。";
            RunOperation("正在读取汉化与显示状态…",
                () => new UnifiedInstallerService(targetDirectory).Inspect(),
                delegate(UnifiedInstallInspection value, Exception error)
                {
                    if (error is OperationCanceledException) { afterMaintenanceInspection = null; operationStatus.Text = error.Message; UpdateButtonState(); return; }
                    if (error != null || value == null)
                    {
                        afterMaintenanceInspection = null;
                        bool needsRecovery = UnifiedInstallationTransaction.NeedsRecovery(targetDirectory);
                        inspection = new UnifiedInstallInspection
                        {
                            Supported = false, NeedsRecovery = needsRecovery,
                            Message = "读取失败", Warnings = new List<string>().AsReadOnly()
                        };
                        DisplayInspection("汉化与修复读取失败：" + (error == null ? "未取得结果。" : error.Message), true);
                        recoveryChanged(needsRecovery);
                        operationStatus.Text = needsRecovery ? "可尝试恢复未完成操作；日志损坏时会显示具体错误。" :
                            "读取未完成；可刷新目录后重试。";
                        RefreshFeatureStates();
                        UpdateButtonState();
                        return;
                    }
                    inspection = value;
                    if (pendingChanges != null)
                    {
                        pendingChanges.ObserveInstallation(value);
                        PendingChanged(this, EventArgs.Empty);
                    }
                    else if (!preserveChoices && value.State != null) DisplayInitialChoices(value);
                    RefreshFeatureStates();
                    bool hasWarnings = value.Warnings != null && value.Warnings.Count > 0;
                    DisplayInspection(BuildInspectionDescription(value),
                        value.NeedsRecovery || !value.Supported || !value.DDrawKnown || hasWarnings);
                    recoveryChanged(value.NeedsRecovery);
                    operationStatus.Text = value.NeedsRecovery ? "请先恢复未完成操作。" :
                        !value.Supported || value.State == null ? "当前状态不支持修改，请查看读取提示。" :
                        !value.DDrawKnown && ddraw.CheckState == CheckState.Indeterminate ? "cnc-ddraw 状态未识别，请明确选择启用或关闭后执行变更。" :
                        String.Empty;
                    UpdateButtonState();
                    Action continuation = afterMaintenanceInspection;
                    afterMaintenanceInspection = null;
                    if (continuation != null) continuation();
                }, true);
        }

        private static string BuildInspectionDescription(UnifiedInstallInspection value)
        {
            var lines = new List<string> { value.Message ?? String.Empty };
            if (value.NeedsRecovery) lines.Add("发现未完成操作，请到恢复与维护处理后再修改。");
            if (value.Supported && value.State != null && !value.NeedsRecovery && !value.DDrawKnown)
                lines.Add(@"无边框\窗口模式状态未识别，请明确选择启用或关闭后执行变更。");
            if (value.Warnings != null) lines.AddRange(value.Warnings.Select(item => "提示：" + item));
            return String.Join(Environment.NewLine, lines.ToArray());
        }


        private static UnifiedTargetState InitialTargetChoices(UnifiedInstallInspection value)
        {
            return value.State.Copy();
        }

        private void DisplayInitialChoices(UnifiedInstallInspection value)
        {
            DisplayTarget(InitialTargetChoices(value));
            readingChoices = true;
            try
            {
                if (!value.DDrawKnown) ddraw.CheckState = CheckState.Indeterminate;
            }
            finally { readingChoices = false; }
        }

        private void DisplayTarget(UnifiedTargetState state)
        {
            hasUserTargetChoices = false;
            readingChoices = true;
            try
            {
                // Indeterminate also reports Checked=true; assign the full state
                // so the first click after observing an enabled feature can turn it off.
                chinese.CheckState = state.Chinese ? CheckState.Checked : CheckState.Unchecked;
                animation.CheckState = state.Animation ? CheckState.Checked : CheckState.Unchecked;
                ddraw.CheckState = state.DDraw ? CheckState.Checked : CheckState.Unchecked;
                uncapped.CheckState = state.Uncapped ? CheckState.Checked : CheckState.Unchecked;
                entityCapacity.CheckState = state.EntityCapacity ? CheckState.Checked : CheckState.Unchecked;
                preservedCapacityRevision = state.EntityCapacity ? state.EffectiveCapacityRevision : 2;
                customAdventure.CheckState = state.CustomAdventure ? CheckState.Checked : CheckState.Unchecked;
                animationFreeze.CheckState = state.AnimationFreeze ? CheckState.Checked : CheckState.Unchecked;
                keyboardRemapping.CheckState = state.KeyboardRemapping ? CheckState.Checked : CheckState.Unchecked;
                cityExport.CheckState = state.CityExport ? CheckState.Checked : CheckState.Unchecked;
                animationRepair.CheckState = state.Animation == state.AnimationFreeze
                    ? (state.Animation ? CheckState.Checked : CheckState.Unchecked) : CheckState.Indeterminate;
                // Preserve registered initial-mode identity for upgrades and unrelated
                // edits. Only the game chooses a display mode; this control is a toggle.
                preservedResolution = state.Resolution ?? (inspection != null && inspection.State != null
                    ? inspection.State.Resolution : null) ?? "1024x768";
                resolution.CheckState = state.Resolution != null ? CheckState.Checked : CheckState.Unchecked;
            }
            finally { readingChoices = false; }
        }

        private UnifiedTargetState ReadTarget()
        {
            if (ddraw.CheckState == CheckState.Indeterminate)
                throw new InvalidOperationException("请明确选择启用或关闭 cnc-ddraw。");
            return CurrentTargetChoices();
        }

        private UnifiedTargetState CurrentTargetChoices()
        {
            return new UnifiedTargetState
            {
                Chinese = chinese.Checked, Resolution = resolution.Checked ? preservedResolution : null,
                Animation = animation.Checked, DDraw = ddraw.CheckState == CheckState.Checked, Uncapped = uncapped.Checked,
                EntityCapacity = entityCapacity.Checked, CapacityRevision = entityCapacity.Checked ? preservedCapacityRevision : 0, CustomAdventure = customAdventure.Checked,
                AnimationFreeze = animationFreeze.Checked, KeyboardRemapping = keyboardRemapping.Checked, CityExport = cityExport.Checked
            };
        }

        private static bool SameState(UnifiedTargetState first, UnifiedTargetState second)
        {
            return first.Chinese == second.Chinese && String.Equals(first.Resolution, second.Resolution,
                StringComparison.Ordinal) && first.Animation == second.Animation && first.DDraw == second.DDraw &&
                first.Uncapped == second.Uncapped && first.EffectiveCapacityRevision == second.EffectiveCapacityRevision &&
                first.CustomAdventure == second.CustomAdventure && first.AnimationFreeze == second.AnimationFreeze &&
                first.KeyboardRemapping == second.KeyboardRemapping && first.CityExport == second.CityExport;
        }

        private void AnimationRepairChanged(object sender, EventArgs e)
        {
            if (readingChoices || animationRepair.CheckState == CheckState.Indeterminate) return;
            bool enabled = animationRepair.CheckState == CheckState.Checked;
            readingChoices = true;
            try { animation.Checked = animationFreeze.Checked = enabled; }
            finally { readingChoices = false; }
            hasUserTargetChoices = true;
            InvalidatePreview("功能选择已改变，可在底部执行变更。");
            if (pendingChanges != null) pendingChanges.StageAnimationRepairs(enabled);
            operationStatus.Text = String.Empty;
            RefreshFeatureStates();
        }

        private void TargetChanged(object sender, EventArgs e)
        {
            if (readingChoices) return;
            hasUserTargetChoices = true;
            InvalidatePreview("功能选择已改变，可在底部执行变更。");
            if (pendingChanges != null)
            {
                Control changed = sender as Control;
                if (changed == entityCapacity) preservedCapacityRevision = entityCapacity.Checked ? 2 : 0;
                if (changed == resolution)
                {
                    pendingChanges.StageInstallationField("Resolution", resolution.Checked ? preservedResolution : null);
                }
                else if (changed is CheckBox)
                {
                    CheckBox choice = (CheckBox)changed;
                    if (choice.CheckState != CheckState.Indeterminate)
                        pendingChanges.StageInstallationField(choice.Name.Substring("Unified".Length), choice.Checked);
                }
                operationStatus.Text = ddraw.CheckState == CheckState.Indeterminate
                    ? "目标已暂存；无边框组件状态未识别，请明确选择启用或关闭后执行。"
                    : String.Empty;
            }
            RefreshFeatureStates();
        }

        private void InvalidatePreview(string message)
        {
            pendingPlan = null;
            restoreMode = false;
            approvedPaths.Clear();
            if (previewText != null) previewText.Text = message;
            UpdateButtonState();
        }

        private void BeginPreview(bool initialRestore)
        {
            if (operationRunning || inspection == null || inspection.NeedsRecovery) return;
            if (!initialRestore && !inspection.Supported) return;
            if (!initialRestore && ddraw.CheckState == CheckState.Indeterminate)
            {
                operationStatus.Text = "请明确选择启用或关闭 cnc-ddraw，再执行变更。";
                return;
            }
            if (initialRestore && !inspection.HasInitialBackup) return;
            approvedPaths.Clear();
            PreviewWithApprovals(initialRestore);
        }

        private void PreviewWithApprovals(bool initialRestore)
        {
            pendingPlan = null;
            restoreMode = initialRestore;
            UnifiedTargetState target = initialRestore ? null : ReadTarget();
            string[] approvals = approvedPaths.ToArray();
            RunOperation(initialRestore ? "正在预览安装前恢复…" : "正在计算统一变更…",
                delegate
                {
                    var service = new UnifiedInstallerService(targetDirectory);
                    return initialRestore ? service.PreviewRestoreInitial(approvals) : service.Preview(target, approvals);
                },
                delegate(UnifiedInstallPlan value, Exception error)
                {
                    if (error is OperationCanceledException) { operationStatus.Text = error.Message; UpdateButtonState(); return; }
                    if (error != null || value == null)
                    {
                        previewText.Text = "预览失败：" + (error == null ? "未取得计划。" : error.Message);
                        operationStatus.Text = "预览未完成，没有写入文件。";
                        UpdateButtonState();
                        return;
                    }
                    pendingPlan = value;
                    previewText.Text = DescribePlan(value);
                    operationStatus.Text = value.CanApply ? "预览已生成；请核对后点击应用。" :
                        value.Conflicts.Count > 0 ? "存在需要明确批准的外部资源；批准后将重新预览。" : "此计划不能应用，请查看预览说明。";
                    UpdateButtonState();
                }, true);
        }

        private static string DescribePlan(UnifiedInstallPlan plan)
        {
            var lines = new List<string> { plan.Description ?? String.Empty };
            if (plan.Changes != null) lines.AddRange(plan.Changes);
            if (plan.Warnings != null) lines.AddRange(plan.Warnings.Select(value => "提示：" + value));
            if (plan.Conflicts != null && plan.Conflicts.Count > 0)
            {
                lines.Add(String.Empty);
                lines.Add("尚未批准的外部资源（不会自动覆盖）：");
                lines.AddRange(plan.Conflicts);
            }
            return String.Join(Environment.NewLine, lines.ToArray());
        }

        private void ApproveConflicts(object sender, EventArgs e)
        {
            if (operationRunning || pendingPlan == null || pendingPlan.Conflicts.Count == 0) return;
            string[] selected = ChooseConflictApprovals(operationOwner, pendingPlan.Conflicts);
            if (selected == null || selected.Length == 0) return;
            foreach (string path in selected) approvedPaths.Add(path);
            PreviewWithApprovals(restoreMode);
        }

        private void ApplyPreview(object sender, EventArgs e)
        {
            UnifiedInstallPlan plan = pendingPlan;
            if (operationRunning || plan == null || !plan.CanApply || plan.Conflicts.Count != 0) return;
            if (!restoreMode) { operationStatus.Text = "请点击底部“执行变更”。"; return; }
            if (!operationOwner.EnsurePendingResolvedForRecovery()) return;
            string warning = restoreMode
                ? "恢复安装前状态会按预览恢复整份文件，可能撤销安装后另行应用的修改；Zeus.inf 仅恢复分辨率项。"
                : "将按此预览统一提交所选功能，并保留其他已识别设置。";
            string description = DescribePlan(plan) + Environment.NewLine + Environment.NewLine + warning +
                Environment.NewLine + "操作完成后会重新读取当前目录并更新页面状态。";
            if (!ConfirmOperation(operationOwner, restoreMode ? "恢复安装前状态" : "应用汉化与显示变更",
                description, restoreMode ? "按预览恢复安装前状态" : "应用此预览")) return;
            RunOperation("正在提交统一变更…", () => new UnifiedInstallerService(targetDirectory).Apply(plan),
                delegate(UnifiedOperationResult result, Exception error)
                {
                    string message = error != null ? "操作未完成：" + error.Message :
                        result == null ? "未取得操作结果，请重新读取目录。" : result.Message;
                    pendingPlan = null;
                    operationCompleted(message);
                });
        }

        private void RecoverTransaction(object sender, EventArgs e)
        {
            if (operationRunning || inspection == null || !inspection.NeedsRecovery) return;
            if (!operationOwner.EnsurePendingResolvedForRecovery()) return;
            if (!ConfirmOperation(operationOwner, "恢复未完成操作",
                "将按事务日志恢复上次未完成的文件写入。未知外部字节会停止恢复。" + Environment.NewLine +
                "恢复后会重新读取当前目录并更新页面状态。", "恢复未完成操作")) return;
            RunOperation("正在恢复未完成操作…", () => new UnifiedInstallerService(targetDirectory).Recover(),
                delegate(UnifiedOperationResult result, Exception error)
                {
                    string message = error != null ? "事务恢复未完成：" + error.Message :
                        result == null ? "未取得恢复结果，请重新读取目录。" : result.Message;
                    operationCompleted(message);
                });
        }

        private void RunOperation<T>(string status, Func<T> work, Action<T, Exception> completed, bool readOnly = false)
        {
            if (operationRunning || IsDisposed) return;
            operationRunning = true;
            UpdateButtonState();
            Action<T, Exception> finish = delegate(T result, Exception error)
                {
                    operationRunning = false;
                    if (IsDisposed || Disposing) return;
                    completed(result, error);
                };
            bool started = readOnly
                ? UiOperationRunner.RunReadOnly(operationOwner, status, value => operationStatus.Text = value, work, finish)
                : UiOperationRunner.Run(operationOwner, status, value => operationStatus.Text = value, work, finish);
            if (!started)
            {
                operationRunning = false;
                UpdateButtonState();
            }
        }

        private void UpdateCapacityButtons()
        {
            if (upgradeCapacityButton == null) return;
            UnifiedTargetState target = pendingChanges == null ? null : pendingChanges.InstallationTarget;
            bool old = inspection != null && inspection.Supported && inspection.State != null && inspection.State.EffectiveCapacityRevision == 1;
            upgradeCapacityButton.Visible = old;
            upgradeCapacityButton.Enabled = old && target != null && target.EffectiveCapacityRevision == 1 && !operationRunning && !readOnlyChecking && !inspection.NeedsRecovery;
            upgradeCapacityButton.Text = old && target != null && target.EffectiveCapacityRevision == 2 ? "翻倍升级已加入待执行" : "将旧3000档升级为数据上限翻倍";
            checkSaveButton.Enabled = !operationRunning && !readOnlyChecking;
        }


        private void CheckSaveCapacity()
        {
            using (var choose = new OpenFileDialog { Title = "检查存档容量（只读）", Filter = "宙斯存档 (*.sav)|*.sav|所有文件 (*.*)|*.*", CheckFileExists = true })
            {
                if (choose.ShowDialog(this) != DialogResult.OK) return;
                string path = choose.FileName;
                RunOperation("正在只读检查存档容量…", () => DataSaveInspection.Describe(DataSaveInspection.Read(path)),
                    delegate(string report, Exception error) { MessageBox.Show(this, error == null ? report : "检查未通过：" + error.Message, "存档容量检查", MessageBoxButtons.OK, error == null ? MessageBoxIcon.Information : MessageBoxIcon.Warning); UpdateButtonState(); }, true);
            }
        }

        private void UpdateQolUpgradeButton()
        {
            if (upgradeQolButton == null) return;
            UnifiedTargetState target = pendingChanges == null ? null : pendingChanges.InstallationTarget;
            bool show = inspection != null && inspection.Supported && inspection.QolNeedsUpgrade &&
                target != null && (target.KeyboardRemapping || target.CityExport || target.Resolution != null);
            bool staged = show && ((target.KeyboardRemapping && pendingChanges.HasInstallationFieldTarget("KeyboardRemapping")) ||
                (target.CityExport && pendingChanges.HasInstallationFieldTarget("CityExport")) ||
                (target.Resolution != null && pendingChanges.HasInstallationFieldTarget("Resolution")));
            upgradeQolButton.Visible = show;
            upgradeQolButton.Enabled = show && !staged && !operationRunning && !readOnlyChecking && !inspection.NeedsRecovery;
            upgradeQolButton.Text = staged ? "修复已加入待执行" : "更新显示与便捷功能";
        }

        private void UpdateButtonState()
        {
            if (applyButton == null) return;
            UpdateQolUpgradeButton();
            UpdateCapacityButtons();
            bool ready = !operationRunning && !readOnlyChecking && inspection != null && !inspection.NeedsRecovery;
            targetChoices.Enabled = ready && inspection.Supported;
            restoreInitialButton.Enabled = ready && inspection.HasInitialBackup;
            recoverButton.Enabled = !operationRunning && !readOnlyChecking && inspection != null && inspection.NeedsRecovery;
            applyButton.Enabled = ready && pendingPlan != null && pendingPlan.CanApply && pendingPlan.Conflicts.Count == 0;
            applyButton.Text = restoreMode ? "执行安装前恢复" : "应用预览变更";
            approveConflictsButton.Enabled = ready && pendingPlan != null && pendingPlan.Conflicts.Count > 0;
        }

        internal static bool ConfirmOperation(IWin32Window owner, string title, string description, string applyCaption)
        {
            return PendingChangesDialog.Show(owner, title, description, applyCaption);
        }

        internal static string[] ChooseConflictApprovals(IWin32Window owner, IEnumerable<string> conflicts, bool executeAfterApproval = false)
        {
            using (var dialog = new Form())
            {
                dialog.Text = "选择允许覆盖的外部资源";
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.Size = new Size(780, 500);
                dialog.MinimumSize = new Size(620, 380);
                dialog.Font = EditorVisualTheme.BodyFont();
                dialog.BackColor = EditorVisualTheme.PageBack;
                dialog.ShowInTaskbar = false;
                dialog.MinimizeBox = false;
                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 5
                };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(new Label
                {
                    AutoSize = true, Dock = DockStyle.Fill, Text = "选择允许覆盖的外部资源",
                    Font = new Font(dialog.Font.FontFamily, 14F, FontStyle.Bold), ForeColor = EditorVisualTheme.Text,
                    Margin = new Padding(0, 0, 0, 8)
                }, 0, 0);
                layout.Controls.Add(new Label
                {
                    AutoSize = true, Dock = DockStyle.Fill,
                    Text = "这些文件与已登记资源不同。仅勾选允许本次操作覆盖或恢复的文件。\r\n" + (executeAfterApproval ? "批准后重新核对，全部冲突解决后执行变更。" : "确认后重新核对，再继续导出或恢复预览。"),
                    ForeColor = EditorVisualTheme.MutedText, Margin = new Padding(0, 0, 0, 16)
                }, 0, 1);
                var paths = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true,
                    BorderStyle = BorderStyle.None, BackColor = EditorVisualTheme.CardBack, ForeColor = EditorVisualTheme.Text,
                    IntegralHeight = false };
                foreach (string path in conflicts) paths.Items.Add(path, false);
                var selectionButtons = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    WrapContents = true, Margin = new Padding(0, 0, 0, 8)
                };
                var selectAll = new ModernButton { Text = "全选", AutoSize = true,
                    Kind = ModernButtonKind.Standard, MinimumSize = new Size(88, 32), Margin = new Padding(0, 0, 8, 0) };
                var selectNone = new ModernButton { Text = "全不选", AutoSize = true,
                    Kind = ModernButtonKind.Standard, MinimumSize = new Size(88, 32), Margin = Padding.Empty };
                selectAll.Click += delegate { for (int i = 0; i < paths.Items.Count; i++) paths.SetItemChecked(i, true); };
                selectNone.Click += delegate { for (int i = 0; i < paths.Items.Count; i++) paths.SetItemChecked(i, false); };
                selectionButtons.Controls.Add(selectAll);
                selectionButtons.Controls.Add(selectNone);
                layout.Controls.Add(selectionButtons, 0, 2);
                var pathSurface = new ModernSurface { Dock = DockStyle.Fill, Padding = new Padding(16),
                    FillColor = EditorVisualTheme.CardBack, BorderColor = EditorVisualTheme.CardBorder, Margin = Padding.Empty };
                pathSurface.Controls.Add(paths); layout.Controls.Add(pathSurface, 0, 3);
                var buttons = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = true,
                    AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Padding = new Padding(0, 16, 0, 0), Margin = Padding.Empty
                };
                var cancel = new ModernButton { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel,
                    Kind = ModernButtonKind.Standard, MinimumSize = new Size(88, 36), Margin = new Padding(8, 0, 0, 0) };
                var approve = new ModernButton { Text = executeAfterApproval ? "批准并继续执行" : "批准勾选项", AutoSize = true, DialogResult = DialogResult.OK,
                    Kind = ModernButtonKind.Primary, MinimumSize = new Size(112, 36), Margin = new Padding(8, 0, 0, 0) };
                buttons.Controls.Add(approve);
                buttons.Controls.Add(cancel);
                layout.Controls.Add(buttons, 0, 4);
                dialog.Controls.Add(layout);
                dialog.CancelButton = cancel;
                dialog.AcceptButton = cancel;
                EditorVisualTheme.Attach(dialog);
                return dialog.ShowDialog(owner) == DialogResult.OK ? paths.CheckedItems.Cast<string>().ToArray() : null;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (pendingChanges != null) pendingChanges.Changed -= PendingChanged;
                pendingChanges = null;
                pendingPlan = null;
                approvedPaths.Clear();
                inspection = null;
            }
            base.Dispose(disposing);
        }
    }
}
