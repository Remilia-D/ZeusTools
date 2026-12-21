using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    // Embedded in Overview. Loading a profile only adds targets to the common session.
    internal sealed class PlayerProfileManagementForm : Form, IUiOperationHost, IUiReadOnlyOperationView, IUiPageRefresh
    {
        private readonly ZeusApplicationService application;
        private readonly ZeusUserProfileService profiles;
        private readonly TextBox profileName;
        private readonly TextBox profileSummary;
        private readonly Button applyProfile;
        private readonly Button saveProfile;
        private readonly Button importProfile;
        private readonly Label profileNotice;
        private readonly Panel profileActions;
        private readonly Panel profileNameGroup;
        private readonly Label profileNameLabel;
        private readonly ModernInputFrame profileNameFrame;
        private readonly ModernSurface summarySurface;
        private bool arrangingOverview;
        private int preferredOverviewHeight;
        private Dictionary<Control, bool> readOnlyEnabled;
        private UnifiedPendingChanges pendingChanges;
        private UnifiedPendingProfile prepared;
        private long preparedRevision;
        internal Func<string, string> SelectSavePathForTesting;
        internal Func<string> SelectImportPathForTesting;
        internal Func<UnifiedPendingProfile, string[]> ChooseProfileConflictsForTesting;
        internal int PreferredOverviewHeight { get { return preferredOverviewHeight; } }
        internal event EventHandler PreferredOverviewHeightChanged;
        IModelFileOperations IUiOperationHost.OperationFiles { get { return application.OperationFiles; } }
        Func<Action> IUiPageRefresh.PreparePageRefresh() { return PreparePageRefresh(); }
        void IUiReadOnlyOperationView.SetReadOnlyOperation(bool active) { SetReadOnlyOperation(active); }

        internal PlayerProfileManagementForm(ZeusApplicationService application,
            bool resolutionCandidateTesting, bool productionCandidateTesting)
        {
            if (application == null) throw new ArgumentNullException("application");
            this.application = application;
            profiles = application.CreateUserProfileService(resolutionCandidateTesting, productionCandidateTesting);
            Text = "方案管理";
            StartPosition = FormStartPosition.CenterParent;
            Font = EditorVisualTheme.BodyFont();
            MinimumSize = new Size(320, 0); Size = new Size(650, 180);
            BackColor = EditorVisualTheme.CardBack;
            Padding = new Padding(16, 4, 16, 12);
            AutoScroll = false;
            profileNotice = new Label { Name = "ProfileScopeNotice", AutoSize = false, ForeColor = EditorVisualTheme.MutedText,
                Text = "导出【修改与扩展】【自定义编辑】方案，不包括【汉化与修复】。导入先比较再执行。" };
            profileActions = new Panel { Name = "ProfileActions", Margin = Padding.Empty };
            profileNameGroup = new Panel { Name = "ProfileNameGroup", Margin = Padding.Empty };
            profileNameLabel = new Label { Text = "方案名称", AutoSize = false, ForeColor = EditorVisualTheme.Text,
                TextAlign = ContentAlignment.MiddleLeft };
            profileName = new TextBox { Name = "ProfileName", MaxLength = 128,
                Text = "我的方案", BorderStyle = BorderStyle.None, BackColor = EditorVisualTheme.CardBack, ForeColor = EditorVisualTheme.Text };
            profileNameFrame = new ModernInputFrame(profileName, ModernIcon.None);
            profileNameGroup.Controls.AddRange(new Control[] { profileNameLabel, profileNameFrame });
            importProfile = CreateButton("导入方案", "importProfile"); importProfile.Click += ImportProfile;
            saveProfile = CreateButton("导出方案", "saveProfile"); saveProfile.Click += SaveProfile;
            applyProfile = CreateButton("加入待执行", "applyProfile"); applyProfile.Enabled = false; applyProfile.Visible = false;
            ((ModernButton)saveProfile).Icon = ModernIcon.Export;
            ((ModernButton)importProfile).Icon = ModernIcon.Folder;
            ((ModernButton)applyProfile).Kind = ModernButtonKind.Primary;
            applyProfile.Click += delegate { if (!UiOperationRunner.IsBusy(this)) BeginApplyPreparedProfile(); };
            profileActions.Controls.AddRange(new Control[] { profileNameGroup, importProfile, saveProfile, applyProfile });
            profileSummary = new TextBox { Name = "ProfileSummary", Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.None, WordWrap = true, BorderStyle = BorderStyle.None,
                BackColor = EditorVisualTheme.PageBack, ForeColor = EditorVisualTheme.Text, Text = String.Empty };
            summarySurface = new ModernSurface { Padding = new Padding(12, 8, 12, 8),
                FillColor = EditorVisualTheme.PageBack, BorderColor = EditorVisualTheme.PageBack, Margin = Padding.Empty };
            summarySurface.Controls.Add(profileSummary);
            Controls.AddRange(new Control[] { profileNotice, profileActions, summarySurface });
            profileSummary.TextChanged += delegate { ArrangeOverviewContent(); };
            ArrangeOverviewContent();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            ArrangeOverviewContent();
        }

        private void ArrangeOverviewContent()
        {
            if (arrangingOverview || profileSummary == null || summarySurface == null) return;
            arrangingOverview = true;
            try
            {
                int viewportWidth = Math.Max(160, ClientSize.Width - Padding.Horizontal);
                int labelWidth = TextRenderer.MeasureText(profileNameLabel.Text, Font, Size.Empty, TextFormatFlags.SingleLine).Width;
                int width = Math.Max(viewportWidth, Math.Max(labelWidth + 68,
                    Math.Max(importProfile.GetPreferredSize(Size.Empty).Width, Math.Max(saveProfile.GetPreferredSize(Size.Empty).Width,
                    prepared == null ? 0 : applyProfile.GetPreferredSize(Size.Empty).Width))));
                int left = Padding.Left, top = Padding.Top;
                int noticeHeight = TextRenderer.MeasureText(profileNotice.Text, Font, new Size(width, Int32.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
                profileNotice.SetBounds(left, top, width, noticeHeight);
                int nameWidth = Math.Min(width, labelWidth + 8 + (width >= 600 ? 220 : 180));
                int inputHeight = Math.Max(38, profileName.PreferredHeight + 16);
                profileNameGroup.Size = new Size(nameWidth, inputHeight);
                profileNameLabel.SetBounds(0, 0, labelWidth, inputHeight);
                profileNameFrame.SetBounds(labelWidth + 8, 0, Math.Max(60, nameWidth - labelWidth - 8), inputHeight);
                bool hasPrepared = prepared != null;
                applyProfile.Visible = hasPrepared;
                var items = new List<Control> { profileNameGroup, importProfile, saveProfile };
                if (hasPrepared) items.Add(applyProfile);
                int x = 0, y = 0, rowHeight = 0;
                foreach (Control item in items)
                {
                    Size size = item == profileNameGroup ? item.Size : item.GetPreferredSize(Size.Empty);
                    if (x > 0 && x + size.Width > width) { x = 0; y += rowHeight + 8; rowHeight = 0; }
                    item.SetBounds(x, y, size.Width, Math.Max(36, size.Height));
                    x += item.Width + 8; rowHeight = Math.Max(rowHeight, item.Height);
                }
                int actionsTop = top + noticeHeight + 10;
                int actionsHeight = y + rowHeight;
                profileActions.SetBounds(left, actionsTop, width, actionsHeight);
                int naturalHeight = Padding.Vertical + noticeHeight + 10 + actionsHeight;
                bool hasSummary = !String.IsNullOrEmpty(profileSummary.Text);
                summarySurface.Visible = hasSummary;
                if (hasSummary)
                {
                    int textWidth = Math.Max(64, width - summarySurface.Padding.Horizontal);
                    int textHeight = TextRenderer.MeasureText(profileSummary.Text, profileSummary.Font,
                        new Size(textWidth, Int32.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height + 4;
                    int textLimit = hasPrepared ? 216 : 112;
                    profileSummary.ScrollBars = textHeight > textLimit ? ScrollBars.Vertical : ScrollBars.None;
                    int summaryHeight = Math.Min(textLimit, Math.Max(profileSummary.Font.Height + 4, textHeight)) + summarySurface.Padding.Vertical;
                    summarySurface.SetBounds(left, actionsTop + actionsHeight + 10, width, summaryHeight);
                    naturalHeight += 10 + summaryHeight;
                }
                else profileSummary.ScrollBars = ScrollBars.None;
                if (preferredOverviewHeight != naturalHeight)
                {
                    preferredOverviewHeight = naturalHeight;
                    EventHandler changed = PreferredOverviewHeightChanged;
                    if (changed != null) changed(this, EventArgs.Empty);
                }
            }
            finally { arrangingOverview = false; }
        }

        internal void BindPendingChanges(UnifiedPendingChanges changes)
        {
            if (pendingChanges != null) pendingChanges.Changed -= PendingChanged;
            pendingChanges = changes;
            if (pendingChanges != null) pendingChanges.Changed += PendingChanged;
            DiscardPreparedProfile();
        }

        private void PendingChanged(object sender, EventArgs e)
        {
            if (IsDisposed || pendingChanges == null) return;
            Control dispatcher = this;
            while (dispatcher.Parent != null) dispatcher = dispatcher.Parent;
            if (dispatcher.InvokeRequired)
            {
                try { dispatcher.BeginInvoke((Action)(() => PendingChanged(sender, e))); }
                catch (InvalidOperationException) { }
                return;
            }
            if (prepared != null && pendingChanges.Revision != preparedRevision)
            {
                DiscardPreparedProfile();
                profileSummary.Text = "待执行目标已变化；请重新导入方案比较差异。已有待执行修改保留。";
            }
        }

        internal void ApplyFeatureFilter(string query, bool pendingOnly, bool enabledOnly)
        {
            // A profile is an action, not an enabled game feature or a pending setting.
            Visible = !pendingOnly && !enabledOnly && (String.IsNullOrWhiteSpace(query) ||
                ("方案管理 导入方案 导出方案 玩法参数 功能".IndexOf(query.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0));
        }

        internal string ProfileSummaryText { get { return profileSummary.Text; } }
        internal ZeusUserProfile CaptureCurrentProfile(string name) { return profiles.CaptureAppliedState(name); }
        internal void SaveCurrentProfile(string filePath) { PublishSavedProfile(SaveProfileWork(filePath, profileName.Text)); }
        private ZeusUserProfile SaveProfileWork(string filePath, string name)
        {
            BackgroundOperationScope.Stage("正在读取当前已应用的玩法状态…");
            ZeusUserProfile profile = profiles.CaptureAppliedState(name);
            BackgroundOperationScope.Stage("正在导出并核验方案文件…");
            profiles.Save(filePath, profile); return profile;
        }
        private void PublishSavedProfile(ZeusUserProfile profile)
        {
            profileSummary.Text = "已导出“" + profile.Name + "”：数值 " + profile.ModelValues.Count + " 项、功能 " +
                profile.ExecutableIntents.Count + " 项。未包含汉化、显示和待执行修改。";
        }

        private UnifiedPendingProfile PrepareProfileWork(ZeusUserProfile profile)
        {
            if (pendingChanges == null) throw new InvalidOperationException("当前目录的待执行会话尚未建立。");
            BackgroundOperationScope.Stage("正在读取方案差异并比较已有待执行目标…");
            return pendingChanges.PrepareProfile(profile);
        }
        internal UnifiedPendingProfile ImportPendingProfileDocument(ZeusUserProfile profile)
        {
            UnifiedPendingProfile candidate = PrepareProfileWork(profile);
            PublishPreparedProfile(candidate, profile.Name, pendingChanges.Revision); return candidate;
        }
        // Kept for callers that inspect the historic profile validation result. Never applies.
        internal ProfilePreparation ImportProfileDocument(ZeusUserProfile profile)
        {
            ImportPendingProfileDocument(profile);
            return profiles.ValidateAndPrepareIsolated(profile);
        }
        private void PublishPreparedProfile(UnifiedPendingProfile result, string name, long revision)
        {
            if (pendingChanges == null || revision != pendingChanges.Revision)
            {
                DiscardPreparedProfile();
                profileSummary.Text = "待执行目标已变化；请重新导入方案。"; return;
            }
            prepared = result; preparedRevision = revision; profileName.Text = name;
            applyProfile.Enabled = result.CanStage;
            var lines = new List<string> { "方案“" + name + "”已读取；尚未加入待执行，也未写入游戏文件。" };
            foreach (var row in result.Rows)
                lines.Add(row.DisplayName + "：当前 " + row.CurrentValue + "；已有目标 " + row.ExistingTarget + "；方案 " + row.ProfileTarget +
                    (row.IsConflict ? "（冲突，默认保留已有目标）" : String.Empty));
            if (result.Issues != null) lines.AddRange(result.Issues.Select(issue => "无法加入：" + issue));
            profileSummary.Text = String.Join(Environment.NewLine, lines.ToArray());
            ArrangeOverviewContent();
        }

        internal Func<Action> PreparePageRefresh()
        { return () => (Action)(() => { if (!IsDisposed) PendingChanged(this, EventArgs.Empty); }); }
        internal void RefreshForPageActivation() { PendingChanged(this, EventArgs.Empty); }
        internal ProfileApplyResult ApplyPreparedProfile()
        { throw new InvalidOperationException("方案已改为统一待执行流程，请先加入待执行，再从底部检查并执行。"); }

        internal bool BeginSaveCurrentProfile(string filePath, string name)
        {
            return UiOperationRunner.Run(this, "正在导出已应用状态…", text => profileSummary.Text = text,
                () => SaveProfileWork(filePath, name), delegate(ZeusUserProfile result, Exception error)
                { if (error != null) profileSummary.Text = "导出失败；没有省略未能读取的状态：" + error.Message; else PublishSavedProfile(result); });
        }
        internal bool BeginImportProfile(string filePath)
        {
            if (pendingChanges == null) return false;
            long revision = pendingChanges.Revision;
            return UiOperationRunner.RunReadOnly(this, "正在读取方案差异…", text => profileSummary.Text = text,
                delegate { ZeusUserProfile source = profiles.Load(filePath); return new PreparedResult { Name = source.Name, Candidate = PrepareProfileWork(source) }; },
                delegate(PreparedResult result, Exception error)
                {
                    if (error != null)
                    {
                        DiscardPreparedProfile();
                        profileSummary.Text = error is OperationCanceledException ? "导入已取消；已有待执行修改保留。" : "导入失败；已有待执行修改保留：" + error.Message;
                    }
                    else PublishPreparedProfile(result.Candidate, result.Name, revision);
                });
        }
        internal bool BeginApplyPreparedProfile()
        {
            UnifiedPendingProfile candidate = prepared;
            if (candidate == null || !candidate.CanStage || pendingChanges == null || readOnlyEnabled != null) return false;
            if (pendingChanges.Revision != preparedRevision) { PendingChanged(this, EventArgs.Empty); return false; }
            string[] replacements = ChooseProfileConflictsForTesting != null ? ChooseProfileConflictsForTesting(candidate) : ChooseProfileTargets(this, candidate);
            if (replacements == null) return false;
            try
            {
                pendingChanges.StageProfile(candidate, replacements);
                DiscardPreparedProfile();
                profileSummary.Text = "方案已加入公共待执行修改。相同目标已合并，未涉及项和未勾选的冲突保持原选择；请在底部执行变更。";
                return true;
            }
            catch (Exception error) { profileSummary.Text = "未能加入方案：" + error.Message; return false; }
        }

        internal static string[] ChooseProfileTargets(IWin32Window owner, UnifiedPendingProfile candidate)
        {
            using (var dialog = new Form { Text = "比较方案与待执行目标", StartPosition = FormStartPosition.CenterParent,
                Size = new Size(960, 600), MinimumSize = new Size(640, 440), BackColor = EditorVisualTheme.PageBack,
                Font = EditorVisualTheme.BodyFont(), ShowInTaskbar = false, MinimizeBox = false })
            {
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 4 };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(new Label { AutoSize = true, Dock = DockStyle.Fill, Text = "比较方案与待执行目标",
                    Font = new Font(dialog.Font.FontFamily, 14F, FontStyle.Bold), ForeColor = EditorVisualTheme.Text,
                    Margin = new Padding(0, 0, 0, 8) }, 0, 0);
                layout.Controls.Add(new Label { AutoSize = true, Dock = DockStyle.Fill,
                    Text = "冲突项默认保留已有目标。勾选后改用方案值；方案未涉及的修改保留。\r\n加入待执行后，仍需在主窗口点击执行变更。",
                    ForeColor = EditorVisualTheme.MutedText, Margin = new Padding(0, 0, 0, 16) }, 0, 1);
                var grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false,
                    AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                    BackgroundColor = EditorVisualTheme.CardBack, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                    Font = dialog.Font };
                EditorVisualTheme.StyleGrid(grid);
                grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "设置", Name = "Setting", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
                grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "当前已生效", Name = "Current", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
                grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "已有待执行目标", Name = "Existing", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
                grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "方案目标", Name = "Profile", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
                grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "冲突改用方案值", Name = "Replace", Width = 115 });
                foreach (var row in candidate.Rows)
                {
                    int index = grid.Rows.Add(row.DisplayName, row.CurrentValue, row.ExistingTarget, row.ProfileTarget, false);
                    grid.Rows[index].Tag = row.IsConflict ? row.Key : null;
                    grid.Rows[index].Cells[4].ReadOnly = !row.IsConflict;
                    if (row.IsConflict) grid.Rows[index].DefaultCellStyle.BackColor = EditorVisualTheme.NoticeBack;
                }
                var gridSurface = new ModernSurface { Dock = DockStyle.Fill, Padding = new Padding(1),
                    FillColor = EditorVisualTheme.CardBack, BorderColor = EditorVisualTheme.CardBorder, Margin = Padding.Empty };
                gridSurface.Controls.Add(grid); layout.Controls.Add(gridSurface, 0, 2);
                var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
                    AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true,
                    Padding = new Padding(0, 16, 0, 0), Margin = Padding.Empty };
                var cancel = new ModernButton { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel,
                    Kind = ModernButtonKind.Standard, MinimumSize = new Size(88, 36), Margin = new Padding(8, 0, 0, 0) };
                var stage = new ModernButton { Text = "加入待执行", AutoSize = true, DialogResult = DialogResult.OK,
                    Kind = ModernButtonKind.Primary, MinimumSize = new Size(112, 36), Margin = new Padding(8, 0, 0, 0) };
                actions.Controls.Add(stage); actions.Controls.Add(cancel);
                layout.Controls.Add(actions, 0, 3); dialog.Controls.Add(layout); dialog.CancelButton = cancel; dialog.AcceptButton = cancel;
                EditorVisualTheme.Attach(dialog);
                if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
                grid.EndEdit();
                return grid.Rows.Cast<DataGridViewRow>().Where(row => row.Tag != null && Convert.ToBoolean(row.Cells[4].Value)).Select(row => (string)row.Tag).ToArray();
            }
        }

        private void SaveProfile(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            try
            {
                string path; string name = profileName.Text;
                if (SelectSavePathForTesting != null) path = SelectSavePathForTesting(name);
                else using (var dialog = new SaveFileDialog { Title = "导出方案（已应用设置）", Filter = "宙斯修改方案|*.json|所有文件|*.*", DefaultExt = "json", AddExtension = true, FileName = SafeFileName(name) + ".json" })
                    path = dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
                if (path != null) BeginSaveCurrentProfile(path, name);
            }
            catch (Exception error) { profileSummary.Text = "导出失败：" + error.Message; }
        }
        private void ImportProfile(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            try
            {
                string path;
                if (SelectImportPathForTesting != null) path = SelectImportPathForTesting();
                else using (var dialog = new OpenFileDialog { Title = "导入方案", Filter = "宙斯修改方案|*.json|所有文件|*.*" })
                    path = dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
                if (path != null) BeginImportProfile(path);
            }
            catch (Exception error) { profileSummary.Text = "导入失败；已有待执行修改保留：" + error.Message; }
        }
        private void SetReadOnlyOperation(bool active)
        {
            if (active)
            {
                if (readOnlyEnabled != null) return;
                readOnlyEnabled = new Dictionary<Control, bool>();
                foreach (Control control in new Control[] { profileName, saveProfile, importProfile, applyProfile })
                { readOnlyEnabled.Add(control, control.Enabled); control.Enabled = false; }
            }
            else if (readOnlyEnabled != null)
            {
                foreach (var item in readOnlyEnabled) if (!item.Key.IsDisposed) item.Key.Enabled = item.Value;
                readOnlyEnabled = null;
                applyProfile.Enabled = prepared != null && prepared.CanStage && pendingChanges != null &&
                    pendingChanges.Revision == preparedRevision;
            }
        }
        private void DiscardPreparedProfile() { prepared = null; applyProfile.Enabled = false; ArrangeOverviewContent(); }
        private sealed class PreparedResult { internal string Name; internal UnifiedPendingProfile Candidate; }
        private static Button CreateButton(string text, string name)
        {
            return new ModernButton { Name = name, Text = text, AutoSize = false,
                Kind = ModernButtonKind.Standard, MinimumSize = new Size(0, 36), Margin = Padding.Empty };
        }
        private static string SafeFileName(string value)
        {
            string name = String.IsNullOrWhiteSpace(value) ? "我的方案" : value.Trim();
            foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_'); return name;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && pendingChanges != null) pendingChanges.Changed -= PendingChanged;
            base.Dispose(disposing);
        }
    }
}
