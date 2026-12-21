using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal sealed partial class MainForm : Form, IUiOperationHost, IUiReadOnlyOperationView, IUiOperationObserver, IUiContinuousOperationView
    {
        IModelFileOperations IUiOperationHost.OperationFiles { get { return activeApplication == null ? null : activeApplication.OperationFiles; } }
        private const string OverviewPageId = "Overview";
        private const string ModelPageId = "Model";
        private const string ExePageId = "Exe";
        private const string ProfilesPageId = "Profiles";
        private const string LocalizationPageId = "Localization";

        private readonly TextBox targetPath;
        private TextBox diagnostic;
        private readonly Label interactionStatus;
        private Button productionCandidate;
        private readonly TabControl mainPages;
        private readonly TabPage overviewTab;
        private readonly TabPage modelTab;
        private readonly TabPage exeTab;
        private readonly TabPage profilesTab;
        private readonly TabPage localizationTab;
        private readonly Button restoreOriginalButton;
        private readonly Control overviewContent;
        private Control exePageContentHost;
        private readonly Dictionary<string, Control> pageContents = new Dictionary<string, Control>(StringComparer.Ordinal);
        private readonly bool productionCandidateTesting;
        private readonly bool granaryCandidateTesting;
        private ZeusApplicationService activeApplication;
        private string lastModelBindingKey;
        private GameVersionIdentity currentVersionIdentity;
        private DirectoryInspectionResult currentInspection;
        private bool modelPageAvailable;
        private bool exePageAvailable;
        private bool profilesPageAvailable;
        private bool unifiedRecoveryRequired;
        private bool changingSelectedPage;
        private int requestedModelModeIndex;
        private bool requestedModelModePending;
        private readonly bool deferTargetInitialization;
        private bool initializationPending;
        private bool windowShown;
        private string originalResetNotice;
        private TargetInitializationCoordinator initializationCoordinator;
        private readonly int uiThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
        private Icon applicationIcon;
        private long targetGeneration;
        private long pageActivationGeneration;
        private Button cancelReadOnlyCheck;
        private string browseAfterCheck;
        private string returnPageAfterInspection;
        private readonly Dictionary<string, object> retainedViewStates = new Dictionary<string, object>();
        private readonly Dictionary<Control, bool> readOnlyEnabled = new Dictionary<Control, bool>();
        private readonly Dictionary<string, Button> navigation = new Dictionary<string, Button>(StringComparer.Ordinal);
        private Panel profileHost;
        private Label profileUnavailable;
        private TextBox featureSearch;
        private CheckBox pendingOnlyFilter, disabledOnlyFilter;
        private ListBox searchResults;
        private TableLayoutPanel contentLayout;
        private System.Windows.Forms.Timer searchTimer;
        private Button executeChanges, discardChanges;
        private Label pendingSummary;
        private UnifiedPendingChanges boundPending;
        private readonly HashSet<string> approvedPendingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string focusFeatureAfterActivation;
        private bool filterStatesObserved;
        private bool filterUpdateQueued;
        private bool targetReadRequired;
        private Label pageTitle, pageDescription;
        private OverviewStatusView overviewStatus;
        private TableLayoutPanel overviewSections, overviewGuide;
        private readonly List<Label> overviewParagraphs = new List<Label>();
        private bool arrangingOverview;
        private bool overviewLayoutQueued;
        private EditorThemeSession themeSession;
        private CompactChoiceComboBox themeChoice;


        private bool operationPresentationActive;
        private readonly HashSet<Control> frozenPages = new HashSet<Control>();
        private System.Windows.Forms.Timer navigationTimer;
        private string scheduledNavigation;
        private readonly Dictionary<string, Label> loadingPages = new Dictionary<string, Label>();
        private bool publishingInspection;
        private IList<PlayerFeatureStatus> pendingOverviewStatuses;
        private bool overviewNeedsPublish;

        public void SetReadOnlyOperation(bool active) { SetOperationState(active, true); }

        public void SetOperationState(bool active, bool readOnly)
        {
            if (active && !operationPresentationActive)
            {
                operationPresentationActive = true;
                readOnlyEnabled.Clear();
                if (searchTimer != null) searchTimer.Stop();
                if (featureSearch != null) { FreezeForRead(featureSearch); FreezeForRead(pendingOnlyFilter); FreezeForRead(disabledOnlyFilter); }
                foreach (Control control in Controls.Find("GameFilesGroup", true)) FreezeForRead(control);
                if (productionCandidate != null) FreezeForRead(productionCandidate);
                FreezeForRead(restoreOriginalButton);
                FreezeSelectedPage();
            }
            else if (!active && operationPresentationActive)
            {
                operationPresentationActive = false;
                foreach (var pair in readOnlyEnabled) if (!pair.Key.IsDisposed) pair.Key.Enabled = pair.Value;
                readOnlyEnabled.Clear();
                foreach (Control page in frozenPages)
                {
                    var view = page as IUiReadOnlyOperationView;
                    if (!page.IsDisposed && view != null) view.SetReadOnlyOperation(false);
                }
                frozenPages.Clear();
            }
            if (cancelReadOnlyCheck != null)
            { cancelReadOnlyCheck.Visible = active && readOnly; cancelReadOnlyCheck.Enabled = active && readOnly; }
            UpdatePendingControls();
        }

        private void FreezeSelectedPage()
        {
            Control page;
            string id = GetPageId(mainPages.SelectedTab);
            if (id == OverviewPageId) id = ProfilesPageId;
            if (!pageContents.TryGetValue(id, out page) || !frozenPages.Add(page)) return;
            var view = page as IUiReadOnlyOperationView;
            if (view != null) view.SetReadOnlyOperation(true); else FreezeForRead(page);
        }

        private void QueueNavigationRefresh()
        {
            string page = GetPageId(mainPages.SelectedTab);
            if (UiOperationRunner.IsBusy(this))
            {
                if (navigationTimer != null) navigationTimer.Stop();
                scheduledNavigation = null; browseAfterCheck = page;
                return;
            }
            scheduledNavigation = page;
            if (navigationTimer == null)
            {
                navigationTimer = new System.Windows.Forms.Timer { Interval = 15 };
                navigationTimer.Tick += delegate
                {
                    navigationTimer.Stop();
                    string requested = scheduledNavigation; scheduledNavigation = null;
                    if (!IsDisposed && GetPageId(mainPages.SelectedTab) == requested) RefreshSelectedPage();
                };
            }
            navigationTimer.Stop(); navigationTimer.Start();
        }

        private void PresentSelectedPage()
        {
            string pageId = GetPageId(mainPages.SelectedTab);
            foreach (var pair in pageContents)
            {
                var gameplay = pair.Value as GameplayAdjustmentPage;
                if (gameplay != null) gameplay.SetPageActive(pair.Key == pageId);
            }
            if (pageId == OverviewPageId) PublishOverviewStatus();
            else if (!pageContents.ContainsKey(pageId))
            {
                Label loading;
                if (!loadingPages.TryGetValue(pageId, out loading))
                {
                    loading = new Label { Name = "PageLoading" + pageId, Text = "正在读取…", Dock = DockStyle.Fill,
                        TextAlign = ContentAlignment.MiddleCenter, BackColor = EditorVisualTheme.PageBack,
                        ForeColor = EditorVisualTheme.MutedText };
                    loadingPages.Add(pageId, loading); GetPageContentHost(pageId).Controls.Add(loading);
                }
                loading.BringToFront();
            }
            if (operationPresentationActive) FreezeSelectedPage();
            mainPages.Invalidate();
        }

        private void PublishOverviewStatus()
        {
            if (!overviewNeedsPublish || overviewStatus == null) return;
            overviewNeedsPublish = false;
            overviewStatus.Bind(pendingOverviewStatuses, "尚未读取功能状态。");
            LayoutOverviewSections();
        }

        private void FreezeForRead(Control control)
        { readOnlyEnabled[control] = control.Enabled; control.Enabled = false; }

        public void OperationFinished()
        {
            UpdatePendingControls();
            if (UiOperationRunner.IsBusy(this)) return;
            // Consume only the final navigation request, retaining the freeze across
            // the handoff. No intermediate page reads or enable/disable repaint cycle.
            string requested = browseAfterCheck;
            browseAfterCheck = null;
            if (requested != null && GetPageId(mainPages.SelectedTab) == requested)
            {
                if (navigationTimer != null) navigationTimer.Stop();
                scheduledNavigation = null;
                RefreshSelectedPage();
            }
            if (!UiOperationRunner.IsBusy(this)) ApplyGlobalFilter();
        }

        public MainForm(DirectoryInspectionResult initialTarget)
            : this(initialTarget, false, false)
        {
        }

        internal MainForm(DirectoryInspectionResult initialTarget, bool resolutionCandidateTesting)
            : this(initialTarget, resolutionCandidateTesting, false)
        {
        }

        internal MainForm(DirectoryInspectionResult initialTarget, bool resolutionCandidateTesting,
            bool productionCandidateTesting)
            : this(initialTarget, resolutionCandidateTesting, productionCandidateTesting, false)
        {
        }

        internal MainForm(DirectoryInspectionResult initialTarget, bool resolutionCandidateTesting,
            bool productionCandidateTesting, bool granaryCandidateTesting)
            : this(initialTarget, resolutionCandidateTesting, productionCandidateTesting,
                granaryCandidateTesting, false)
        {
        }

        internal MainForm(DirectoryInspectionResult initialTarget, bool resolutionCandidateTesting,
            bool productionCandidateTesting, bool granaryCandidateTesting, bool deferTargetInitialization)
        {
            this.deferTargetInitialization = deferTargetInitialization;
            this.productionCandidateTesting = productionCandidateTesting;
            this.granaryCandidateTesting = granaryCandidateTesting;
            EditorVisualTheme.Initialize();
            SuspendLayout();
            Font = EditorVisualTheme.BodyFont();
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = CurrentAutoScaleDimensions;
            BackColor = EditorVisualTheme.PageBack;
            ForeColor = EditorVisualTheme.Text;
            Text = "宙斯与波塞冬游戏工具0.2-beta";
            applicationIcon = EmbeddedApplicationData.ReadApplicationIcon();
            Icon = applicationIcon;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(820, 600);
            Size = new Size(1160, 820);


            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(16);
            root.Name = "ApplicationLayout";
            root.BackColor = EditorVisualTheme.PageBack;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowCount = 3;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
            Controls.Add(root);

            ModernSurface gameFiles = new ModernSurface();
            gameFiles.Name = "GameFilesGroup";
            gameFiles.Dock = DockStyle.Fill;
            gameFiles.Padding = new Padding(16, 8, 16, 10);
            root.Controls.Add(gameFiles, 0, 0);

            TableLayoutPanel targetPanel = new TableLayoutPanel();
            targetPanel.Dock = DockStyle.Fill;
            targetPanel.ColumnCount = 3;
            targetPanel.RowCount = 2;
            targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            targetPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            targetPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            gameFiles.Controls.Add(targetPanel);

            Label pathLabel = new Label();
            pathLabel.Text = "当前游戏目录";
            pathLabel.ForeColor = EditorVisualTheme.MutedText;
            pathLabel.Dock = DockStyle.Fill;
            pathLabel.TextAlign = ContentAlignment.MiddleLeft;
            targetPanel.Controls.Add(pathLabel, 0, 0);

            targetPath = new TextBox();
            targetPath.Name = "TargetPath";
            targetPath.ReadOnly = true;
            targetPath.Dock = DockStyle.Fill;
            targetPath.BackColor = SystemColors.Window;
            targetPanel.Controls.Add(new ModernInputFrame(targetPath, ModernIcon.Folder) { Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 1);

            Button browse = new ModernButton();
            browse.Name = "BrowseGameDirectory";
            browse.CausesValidation = false;
            browse.Text = "选择游戏目录";
            browse.Dock = DockStyle.Fill;
            browse.Margin = new Padding(8, 0, 0, 0);
            browse.Click += BrowseForDirectory;
            targetPanel.Controls.Add(browse, 1, 1);

            Button refresh = new ModernButton { Icon = ModernIcon.Refresh };
            refresh.Name = "RefreshTarget";
            refresh.CausesValidation = false;
            refresh.Text = "读取刷新";
            refresh.Dock = DockStyle.Fill;
            refresh.Margin = new Padding(8, 0, 0, 0);
            refresh.Click += RefreshTarget;
            targetPanel.Controls.Add(refresh, 2, 1);

            restoreOriginalButton = new ModernButton { Kind = ModernButtonKind.Quiet, Icon = ModernIcon.Restore, TextAlign = ContentAlignment.MiddleLeft };
            restoreOriginalButton.Name = "RestoreOriginal";
            restoreOriginalButton.Text = "恢复与维护";
            restoreOriginalButton.AccessibleDescription = "还原使用前状态、仅保留汉化与修复，或还原原版。";
            restoreOriginalButton.Dock = DockStyle.Fill;
            restoreOriginalButton.Margin = new Padding(4, 6, 4, 8);
            restoreOriginalButton.Enabled = true;
            restoreOriginalButton.Click += delegate { ShowRecoveryMaintenance(); };

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 212));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.Controls.Add(body, 0, 1);
            var sidebar = new TableLayoutPanel { Name = "PrimaryNavigation", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8,
                BackColor = EditorVisualTheme.SidebarBack, Margin = new Padding(0, 4, 16, 0), Padding = new Padding(10) };
            sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            for (int n = 0; n < 4; n++) sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            sidebar.Controls.Add(new ModernBrand { Name = "ToolBrand", Dock = DockStyle.Fill }, 0, 0);
            string[] ids = { OverviewPageId, LocalizationPageId, ExePageId, ModelPageId };
            string[] labels = { "总览", "汉化与修复", "修改与扩展", "自定义编辑" };
            ModernIcon[] icons = { ModernIcon.Home, ModernIcon.Display, ModernIcon.Adjust, ModernIcon.Grid };
            for (int n = 0; n < ids.Length; n++)
            {
                string id = ids[n];
                var button = new ModernButton { Kind = ModernButtonKind.Navigation, Icon = icons[n], Name = "Navigate" + id, Text = labels[n], Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 8, 0), Margin = new Padding(0, 3, 0, 3), FlatStyle = FlatStyle.Flat };
                button.Click += delegate { NavigateToPage(id, id == ModelPageId ? 1 : 0); };
                navigation.Add(id, button); sidebar.Controls.Add(button, 0, n + 1);
            }
            var themeRow = new TableLayoutPanel { Name = "ThemePreference", Dock = DockStyle.Fill,
                ColumnCount = 2, RowCount = 1, Margin = new Padding(4, 0, 4, 0) };
            themeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            themeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            themeRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            themeRow.Controls.Add(new Label { Text = "主题", AutoSize = true, Anchor = AnchorStyles.Left,
                ForeColor = EditorVisualTheme.MutedText, Margin = new Padding(0, 0, 6, 0) }, 0, 0);
            themeChoice = new CompactChoiceComboBox { Name = "ThemeModeSelector", Dock = DockStyle.Fill,
                AccessibleName = "界面主题", AccessibleDescription = "跟随 Windows 应用主题，或固定使用浅色、深色。",
                CausesValidation = false, Margin = new Padding(0, 3, 0, 3) };
            themeChoice.Items.AddRange(new object[] { "跟随系统", "浅色", "深色" });
            themeChoice.SelectedIndex = (int)EditorVisualTheme.Mode;
            themeChoice.SelectionChangeCommitted += delegate
            {
                if (themeChoice.SelectedIndex < 0) return;
                if (!EditorVisualTheme.SetMode((EditorThemeMode)themeChoice.SelectedIndex, true))
                    interactionStatus.Text = "主题已在本次会话中切换，但未能保存偏好设置。";
            };
            themeRow.Controls.Add(themeChoice, 1, 0);
            sidebar.Controls.Add(themeRow, 0, 6);
            sidebar.Controls.Add(restoreOriginalButton, 0, 7);
            body.Controls.Add(sidebar, 0, 0);

            contentLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            contentLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            contentLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 116));
            contentLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            contentLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var searchRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            searchRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            featureSearch = new TextBox { Name = "GlobalFeatureSearch", Dock = DockStyle.Fill, Margin = new Padding(0, 7, 8, 3),
                AccessibleName = "搜索功能名称和说明" };
            pendingOnlyFilter = new ModernFilterCheckBox { Name = "OnlyPending", Text = "仅看待执行", AutoSize = true, Anchor = AnchorStyles.Left };
            disabledOnlyFilter = new ModernFilterCheckBox { Name = "OnlyDisabled", Text = "仅看未启用", AutoSize = true, Anchor = AnchorStyles.Left };
            searchRow.Controls.Add(new ModernInputFrame(featureSearch, ModernIcon.Search) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0) }, 0, 0); searchRow.Controls.Add(pendingOnlyFilter, 1, 0); searchRow.Controls.Add(disabledOnlyFilter, 2, 0);
            var headingArea = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(4, 4, 4, 10), Margin = Padding.Empty };
            headingArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            headingArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            headingArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            headingArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pageTitle = new Label { Name = "PageTitle", Text = "总览", Dock = DockStyle.Fill, Font = new Font(Font.FontFamily, 18F, FontStyle.Bold), ForeColor = EditorVisualTheme.Text, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty };
            pageDescription = new Label { Name = "PageDescription", Dock = DockStyle.Fill, ForeColor = EditorVisualTheme.MutedText, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Margin = Padding.Empty };
            headingArea.Controls.Add(pageTitle, 0, 0); headingArea.Controls.Add(pageDescription, 0, 1); headingArea.Controls.Add(searchRow, 0, 2);
            contentLayout.Controls.Add(headingArea, 0, 0);
            searchResults = new ListBox { Name = "GlobalSearchResults", Dock = DockStyle.Fill, Visible = false, IntegralHeight = false, BorderStyle = BorderStyle.None, BackColor = EditorVisualTheme.CardBack, ForeColor = EditorVisualTheme.Text, ItemHeight = 30 };
            searchResults.DoubleClick += delegate { ActivateSearchResult(); };
            searchResults.KeyDown += delegate(object sender, KeyEventArgs args) { if (args.KeyCode == Keys.Enter) { ActivateSearchResult(); args.Handled = true; } };
            contentLayout.Controls.Add(searchResults, 0, 1);
            searchTimer = new System.Windows.Forms.Timer { Interval = 180 };
            searchTimer.Tick += delegate { searchTimer.Stop(); ApplyGlobalFilter(); };
            featureSearch.TextChanged += delegate { searchTimer.Stop(); searchTimer.Start(); };
            pendingOnlyFilter.CheckedChanged += delegate { ApplyGlobalFilter(); };
            disabledOnlyFilter.CheckedChanged += delegate { ApplyGlobalFilter(); };
            body.Controls.Add(contentLayout, 1, 0);

            mainPages = new NavigationPageHost();
            mainPages.Name = "MainPages";
            mainPages.Dock = DockStyle.Fill;
            mainPages.SelectedIndexChanged += MainPagesSelectedIndexChanged;
            mainPages.Selecting += MainPagesSelecting;
            mainPages.ClientSizeChanged += MainPagesClientSizeChanged;
            contentLayout.Controls.Add(mainPages, 0, 2);

            overviewTab = CreateMainTab(OverviewPageId, "总览");
            modelTab = CreateMainTab(ModelPageId, "自定义编辑");
            exeTab = CreateMainTab(ExePageId, "修改与扩展");
            profilesTab = CreateMainTab(ProfilesPageId, "方案");
            localizationTab = CreateMainTab(LocalizationPageId, "汉化与修复");
            mainPages.TabPages.AddRange(new[] { overviewTab, localizationTab, exeTab, modelTab });
            requestedModelModeIndex = 1;
            mainPages.SelectedTab = overviewTab;
            SynchronizeMainTabPageBounds();

            overviewContent = CreateOverviewContent();
            overviewTab.Controls.Add(overviewContent);
            InitializeExePageContentHost();

            interactionStatus = new Label();
            interactionStatus.Name = "InteractionStatus";
            interactionStatus.Dock = DockStyle.Fill;
            interactionStatus.ForeColor = EditorVisualTheme.MutedText;
            interactionStatus.TextAlign = ContentAlignment.MiddleLeft;
            var statusPanel = new TableLayoutPanel { Name = "SharedPendingActions", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            statusPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            statusPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            statusPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var pendingActions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Padding = new Padding(0, 6, 0, 0), Margin = Padding.Empty };
            pendingActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int n = 1; n < 4; n++) pendingActions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pendingActions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            executeChanges = new ModernButton { Name = "ExecuteAllChanges", Text = "执行变更", AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
            discardChanges = new ModernButton { Kind = ModernButtonKind.Quiet, Name = "DiscardAllChanges", Text = "放弃待执行", AutoSize = true, CausesValidation = false, Margin = new Padding(8, 0, 0, 0) };
            executeChanges.Click += delegate { ExecutePendingChanges(); };
            discardChanges.Click += delegate { DiscardPendingChanges(); };
            pendingSummary = new Label { Name = "PendingChangesSummary", AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(4, 0, 8, 0), ForeColor = EditorVisualTheme.Text };
            cancelReadOnlyCheck = new ModernButton { Name = "CancelReadOnlyCheck", Text = "取消检查", AutoSize = true, Visible = false, Margin = new Padding(8, 0, 0, 0) };
            cancelReadOnlyCheck.Click += delegate { UiOperationRunner.CancelReadOnly(this); cancelReadOnlyCheck.Enabled = false; };
            pendingActions.Controls.Add(pendingSummary, 0, 0); pendingActions.Controls.Add(discardChanges, 1, 0);
            pendingActions.Controls.Add(cancelReadOnlyCheck, 2, 0); pendingActions.Controls.Add(executeChanges, 3, 0);
            statusPanel.Controls.Add(pendingActions, 0, 0);
            statusPanel.Controls.Add(interactionStatus, 0, 1);
            root.Controls.Add(statusPanel, 0, 2);
            interactionStatus.TextChanged += delegate
            {
                bool hasMessage = !String.IsNullOrWhiteSpace(interactionStatus.Text);
                interactionStatus.Visible = hasMessage;
                int actionsHeight = Math.Max(48, Font.Height + 24);
                statusPanel.RowStyles[0].Height = actionsHeight;
                root.RowStyles[2].Height = actionsHeight + Math.Max(30, Font.Height + 12);
            };
            EditorVisualTheme.StyleAction(executeChanges, true);
            UpdateNavigation();
            UpdatePendingControls();

            if (initialTarget == null)
            {
                ClearDisplayedTarget("未在工具所在目录发现游戏文件。请选择游戏目录；程序不会扫描其他位置。");
                interactionStatus.Text = "请先选择游戏目录。";
            }
            else
            {
                DisplayTarget(initialTarget);
                interactionStatus.Text = "自动检测来源：工具文件所在目录。";
                if (deferTargetInitialization) BeginDeferredInspection();
                else RefreshEditorAvailability();
            }
            themeSession = EditorVisualTheme.Attach(this, true);
            ResumeLayout(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            windowShown = true;
            if (deferTargetInitialization && initializationPending) BeginDeferredInspection();
        }

        private void BeginDeferredInspection()
        {
            if (IsDisposed || Disposing || String.IsNullOrWhiteSpace(targetPath.Text)) return;
            initializationPending = true;
            SetPageAvailability(false, false, false);
            if (productionCandidate != null) productionCandidate.Enabled = false;
            SelectOverviewTab();
            diagnostic.Text = "正在核验游戏文件，请稍候。";
            interactionStatus.Text = "正在核验游戏文件；可重新选择目录。";
            if (!windowShown && deferTargetInitialization) return;
            if (!IsHandleCreated) { IntPtr handle = Handle; }
            if (initializationCoordinator == null)
            {
                initializationCoordinator = new TargetInitializationCoordinator(
                    PostInitializationCompletion,
                    delegate(string directory)
                    {
                        PreparedTargetInitialization prepared = TargetInitializationInspection.Prepare(directory,
                            productionCandidateTesting, granaryCandidateTesting);
                        if (!prepared.PrepareTransferToThread(uiThreadId))
                            throw new IOException("游戏文件在后台核验期间发生变化；请刷新状态重试。");
                        return prepared;
                    },
                    CompleteDeferredInspection);
            }
            initializationCoordinator.Request(targetPath.Text);
        }

        private void PostInitializationCompletion(Action action)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try { BeginInvoke(action); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void CompleteDeferredInspection(string directory, PreparedTargetInitialization prepared,
            Exception error)
        {
            if (System.Threading.Thread.CurrentThread.ManagedThreadId != uiThreadId ||
                IsDisposed || Disposing || !initializationPending ||
                !String.Equals(NormalizePath(targetPath.Text), NormalizePath(directory),
                    StringComparison.OrdinalIgnoreCase)) return;
            if (error != null || prepared == null)
            {
                initializationPending = false;
                SetPageAvailability(false, false, false);
                diagnostic.Text = "游戏文件核验失败：" + (error == null ? "未取得核验结果。" : error.Message);
                SetInitializationStatus("核验未完成；请检查目录或刷新状态。");
                return;
            }
            bool transferred;
            try { transferred = prepared.TryTransferToCurrentThread(); }
            catch (Exception transferError)
            {
                initializationPending = false;
                SetPageAvailability(false, false, false);
                diagnostic.Text = "游戏文件核验失败：" + transferError.Message;
                SetInitializationStatus("核验未完成；请检查目录或刷新状态。");
                return;
            }
            if (!transferred)
            {
                BeginDeferredInspection();
                SetInitializationStatus("游戏文件已发生变化，正在重新核验。");
                return;
            }
            if (activeApplication != null && !Object.ReferenceEquals(activeApplication, prepared.Application))
                activeApplication.DiscardSharedDrafts();
            activeApplication = prepared.Application;
            BindPendingChanges();
            currentVersionIdentity = prepared.Identity;
            lastModelBindingKey = prepared.Identity == null ? null : CreateModelBindingKey(prepared.Identity);
            DisplayTarget(prepared.Inspection);
            initializationPending = false;
            ApplyInspectionStatus(prepared);
            SetInitializationStatus("已完成只读核验。");
            RestorePageAfterInspection();
        }

        private void SetInitializationStatus(string message)
        {
            string warning = currentInspection != null && !currentInspection.IsComplete ? currentInspection.Diagnostic :
                diagnostic == null ? null : diagnostic.Lines.FirstOrDefault(line =>
                    new[] { "失败", "无法", "未完成", "不支持", "冲突", "待清理", "待更新", "禁用" }.Any(line.Contains));
            if (!String.IsNullOrEmpty(warning) && !(message ?? String.Empty).Contains(warning))
                message = message + " " + warning;
            interactionStatus.Text = String.IsNullOrEmpty(originalResetNotice)
                ? message : originalResetNotice + " " + message;
        }

        private void ApplyInspectionStatus(PreparedTargetInitialization prepared)
        {
            targetReadRequired = prepared.Inspection == null || !prepared.Inspection.IsComplete ||
                prepared.Identity == null || prepared.Identity.Family == GameVersionFamily.Unknown;
            publishingInspection = true;
            try { diagnostic.Lines = prepared.Lines.ToArray(); }
            finally { publishingInspection = false; }
            SetPageAvailability(prepared.ModelAvailable, prepared.ExeAvailable,
                prepared.ProfilesAvailable);
            EnsureOverviewProfiles();
            UpdatePendingControls();
            if (unifiedRecoveryRequired)
                diagnostic.AppendText(Environment.NewLine + "发现未完成的安装事务，请到“恢复与维护”入口恢复未完成操作后再修改。");
            pendingOverviewStatuses = prepared.FeatureStatuses;
            overviewNeedsPublish = true;
            if (GetPageId(mainPages.SelectedTab) == OverviewPageId) PublishOverviewStatus();
            if (productionCandidate != null) productionCandidate.Enabled = prepared.CandidateAvailable;
            diagnostic.SelectionStart = 0;
            diagnostic.SelectionLength = 0;
            diagnostic.ScrollToCaret();
        }

        private static TabPage CreateMainTab(string id, string text)
        {
            TabPage page = new TabPage(text);
            page.Name = id + "Page";
            page.AccessibleName = text;
            page.UseVisualStyleBackColor = false;
            page.BackColor = EditorVisualTheme.PageBack;
            return page;
        }

        private Control CreateOverviewContent()
        {
            var viewport = new Panel { Name = "OverviewContent", Dock = DockStyle.Fill, AutoScroll = true, BackColor = EditorVisualTheme.PageBack };
            var overview = new TableLayoutPanel { Name = "OverviewSections", Dock = DockStyle.Top, AutoSize = false,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 3, Padding = new Padding(4, 8, 4, 12) };
            overviewSections = overview;
            overview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            overview.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
            overview.RowStyles.Add(new RowStyle(SizeType.Absolute, 140));
            overview.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
            var guide = new TableLayoutPanel { Name = "OverviewUsageGuide", Dock = DockStyle.Fill, ColumnCount = 1,
                RowCount = OverviewPagePresentation.Paragraphs.Length, Padding = new Padding(12, 0, 12, 8), Margin = Padding.Empty };
            overviewGuide = guide;
            guide.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < OverviewPagePresentation.Paragraphs.Length; i++)
            {
                guide.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var paragraph = new Label { Name = "OverviewUsageParagraph" + i, AutoSize = true, Dock = DockStyle.Top,
                    Text = OverviewPagePresentation.Paragraphs[i], Margin = Padding.Empty, UseMnemonic = false };
                overviewParagraphs.Add(paragraph); guide.Controls.Add(paragraph, 0, i);
            }
            guide.SizeChanged += delegate { LayoutOverviewSections(); };
            Panel usage = CreateOverviewCard("UsageGuideGroup", "使用说明", guide);
            usage.Margin = new Padding(0, 0, 0, 10);
            overview.Controls.Add(usage, 0, 0);
            diagnostic = new TextBox { Name = "VersionDetails", Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical, WordWrap = true, BorderStyle = BorderStyle.None, BackColor = EditorVisualTheme.CardBack,
                ForeColor = EditorVisualTheme.Text, Margin = new Padding(12, 10, 12, 10) };
            overviewStatus = new OverviewStatusView(diagnostic, Font);
            overviewStatus.PreferredOverviewHeightChanged += delegate { LayoutOverviewSections(); };
            diagnostic.TextChanged += delegate
            {
                if (publishingInspection) return;
                overviewStatus.Bind(null, String.IsNullOrEmpty(targetPath.Text)
                    ? "选择游戏目录后显示当前功能状态。"
                    : "功能状态尚未读取完成，请稍候或点击“读取刷新”重试。");
            };
            Panel diagnosis = CreateOverviewCard("VersionStatusGroup", "游戏状态", overviewStatus);
            diagnosis.Margin = new Padding(0, 0, 0, 10); overview.Controls.Add(diagnosis, 0, 1);
            profileHost = new Panel { Name = "OverviewProfilesHost", Dock = DockStyle.Fill };
            profileUnavailable = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
                Text = "选择游戏目录后，可导入或导出玩法方案。", ForeColor = EditorVisualTheme.MutedText };
            profileHost.Controls.Add(profileUnavailable);
            overview.Controls.Add(CreateOverviewCard("ProfilesGroup", "方案管理", profileHost), 0, 2);
            overview.SizeChanged += delegate { LayoutOverviewSections(); };
            viewport.Controls.Add(overview);
            return viewport;
        }

        private void LayoutOverviewSections()
        {
            if (arrangingOverview || overviewGuide == null || overviewStatus == null || profileHost == null || profileHost.Parent == null) return;
            arrangingOverview = true;
            try
            {
                // A changed page scrollbar can alter the available width during layout.
                // Re-measure only when that width actually changed, never from stale card bounds.
                for (int pass = 0; pass < 3; pass++)
                {
                    int measuredWidth = overviewSections.ClientSize.Width;
                    int width = Math.Max(120, OverviewBodyWidth(overviewGuide) - overviewGuide.Padding.Horizontal);
                    int guideHeight = overviewGuide.Padding.Vertical;
                    for (int i = 0; i < overviewParagraphs.Count; i++)
                    {
                        Label paragraph = overviewParagraphs[i];
                        paragraph.MaximumSize = new Size(width, 0);
                        int gap = i + 1 == overviewParagraphs.Count ? 0 : Math.Max(8, Font.Height / 2);
                        paragraph.Margin = new Padding(0, 0, 0, gap);
                        guideHeight += paragraph.PreferredHeight + gap;
                    }
                    overviewSections.RowStyles[0].Height = OverviewSectionHeight(overviewGuide, guideHeight);
                    overviewSections.RowStyles[1].Height = OverviewSectionHeight(overviewStatus, overviewStatus.MeasureOverviewHeight(OverviewBodyWidth(overviewStatus)));
                    var profile = profileHost.Controls.OfType<PlayerProfileManagementForm>().FirstOrDefault();
                    overviewSections.RowStyles[2].Height = OverviewSectionHeight(profileHost,
                        profile == null ? Math.Max(56, Font.Height * 3) : profile.PreferredOverviewHeight);
                    overviewSections.Height = overviewSections.Padding.Vertical +
                        overviewSections.RowStyles.Cast<RowStyle>().Sum(row => (int)Math.Ceiling(row.Height));
                    if (overviewSections.ClientSize.Width == measuredWidth) break;
                }
            }
            finally
            {
                arrangingOverview = false;
                // RowStyles can change while the table is already arranging a child.
                // Publish the resulting row sizes once that native layout has ended.
                int[] actual = overviewSections.GetRowHeights();
                if (!overviewLayoutQueued && IsHandleCreated && !IsDisposed && !Disposing &&
                    actual.Length == overviewSections.RowStyles.Count &&
                    actual.Where((height, index) => height != (int)Math.Ceiling(overviewSections.RowStyles[index].Height)).Any())
                {
                    overviewLayoutQueued = true;
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            try
                            {
                                if (IsDisposed || Disposing || overviewSections.IsDisposed) return;
                                overviewSections.PerformLayout();
                                LayoutOverviewSections();
                            }
                            finally { overviewLayoutQueued = false; }
                        }));
                    }
                    catch (InvalidOperationException) { overviewLayoutQueued = false; }
                }
            }
        }

        private int OverviewBodyWidth(Control body)
        {
            var layout = (TableLayoutPanel)body.Parent;
            Control card = layout.Parent;
            return Math.Max(1, overviewSections.ClientSize.Width - overviewSections.Padding.Horizontal -
                card.Margin.Horizontal - card.Padding.Horizontal - layout.Padding.Horizontal - body.Margin.Horizontal);
        }

        private static int OverviewSectionHeight(Control body, int contentHeight)
        {
            var layout = (TableLayoutPanel)body.Parent;
            Control card = layout.Parent;
            return contentHeight + body.Margin.Vertical + layout.Padding.Vertical +
                (int)Math.Ceiling(layout.RowStyles[0].Height) + card.Padding.Vertical + card.Margin.Vertical;
        }

        private Panel CreateOverviewCard(string name, string title, Control body)
        {
            Panel card = new ModernSurface
            {
                Name = name, Dock = DockStyle.Fill, Padding = new Padding(8),
                BackColor = EditorVisualTheme.CardBack
            };
            TableLayoutPanel content = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                BackColor = EditorVisualTheme.CardBack, Margin = Padding.Empty
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute,
                OverviewPagePresentation.Scale(Font.Height, 40)));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Label heading = new Label
            {
                Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 8, 0), Margin = Padding.Empty,
                Font = new Font(Font.FontFamily, 12F, FontStyle.Bold), ForeColor = EditorVisualTheme.Text,
                BackColor = EditorVisualTheme.CardBack
            };
            content.Controls.Add(heading, 0, 0);
            content.Controls.Add(body, 0, 1);
            card.Controls.Add(content);
            return card;
        }

        private void InitializeExePageContentHost()
        {
            if (!productionCandidateTesting && !granaryCandidateTesting) return;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Name = "ExePageContentLayout";
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.RowCount = 2;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            string candidateLabel = granaryCandidateTesting
                ? "T10 粮仓候选（隔离副本）"
                : "T08/T09/T10 候选（隔离副本）";
            productionCandidate = new ModernButton();
            productionCandidate.Name = "CandidateCompatibilityEntry";
            productionCandidate.Text = candidateLabel;
            productionCandidate.Enabled = false;
            productionCandidate.AutoSize = true;
            productionCandidate.Margin = new Padding(8, 3, 0, 3);
            productionCandidate.AccessibleDescription = "隔离副本候选测试入口；位于 EXE 修改标签。";
            productionCandidate.Click += OpenProductionCandidate;
            layout.Controls.Add(productionCandidate, 0, 0);

            Panel contentHost = new Panel();
            contentHost.Name = "ExePageContentHost";
            contentHost.Dock = DockStyle.Fill;
            layout.Controls.Add(contentHost, 0, 1);
            exePageContentHost = contentHost;
            exeTab.Controls.Add(layout);
        }

        private void BrowseForDirectory(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择包含 Zeus.exe 和 Model 文件夹的游戏目录。";
                dialog.ShowNewFolderButton = false;
                if (!String.IsNullOrEmpty(targetPath.Text)) dialog.SelectedPath = targetPath.Text;
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    interactionStatus.Text = String.IsNullOrEmpty(targetPath.Text)
                        ? "已取消选择；当前没有目标目录。"
                        : "已取消选择；当前目标保持不变。";
                    return;
                }
                DropTargetState();
                DisplayTarget(GameDirectoryService.Inspect(dialog.SelectedPath));
                if (deferTargetInitialization && (initializationPending || activeApplication == null))
                    BeginDeferredInspection();
                else
                {
                    RefreshEditorAvailability();
                    if (!initializationPending)
                        interactionStatus.Text = "已完成只读检查；尚未对游戏文件执行任何操作。";
                }
            }
        }

        private void ClearTarget(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            DropTargetState();
            ClearDisplayedTarget("已清除目标目录。请选择游戏目录以查看诊断。");
            SetPageAvailability(false, false, false);
            interactionStatus.Text = "目标已清除；没有读取或修改游戏内容。";
        }

        private void RefreshTarget(object sender, EventArgs e)
        {
            if (activeApplication != null) RefreshEditorAvailabilityCore(true); else ReinspectTarget();
        }

        internal void ReinspectTarget()
        {
            if (UiOperationRunner.IsBusy(this)) return;
            if (String.IsNullOrEmpty(targetPath.Text))
            {
                interactionStatus.Text = "请先选择游戏目录。";
                return;
            }
            string returnPage = GetPageId(mainPages.SelectedTab);
            object viewState = null;
            Control currentPage;
            if (pageContents.TryGetValue(returnPage, out currentPage))
            {
                var model = currentPage as ModelBatchEditorForm;
                var exe = currentPage as ProductionCandidateEditorForm;
                if (model != null) { viewState = model.CaptureViewState(); requestedModelModeIndex = model.SelectedModeIndex; }
                if (exe != null) viewState = exe.CaptureViewState();
                var gameplay = currentPage as GameplayAdjustmentPage;
                if (gameplay != null) viewState = gameplay.CaptureViewState();
            }
            DropTargetState();
            returnPageAfterInspection = returnPage;
            if (viewState != null) retainedViewStates[returnPage] = viewState;
            if (deferTargetInitialization) BeginDeferredInspection();
            else RefreshEditorAvailability();
            if (!initializationPending)
                interactionStatus.Text = "已重新读取 Model 与 EXE；旧草稿已清除，未写入游戏文件。";
        }

        private void RepairLegacyWalkerModel(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this) || initializationPending || activeApplication == null || !restoreOriginalButton.Enabled) return;
            ZeusApplicationService application = activeApplication;
            long request = targetGeneration;
            var service = new LegacyWalkerModelRepairService(application);
            UiOperationRunner.RunReadOnly(this, "正在读取旧版行人移速…", text => interactionStatus.Text = text,
                () => service.ReadCandidates(), delegate(System.Collections.ObjectModel.ReadOnlyCollection<ModelBatchValueSnapshot> candidates, Exception error)
                {
                    if (request != targetGeneration || !Object.ReferenceEquals(activeApplication, application)) return;
                    if (error != null) { interactionStatus.Text = error.Message; return; }
                    if (candidates.Count == 0) { interactionStatus.Text = "未发现可选择修复的行人 Model 移速 18 字段。"; return; }
                    string[] ids;
                    using (var dialog = new LegacyWalkerModelRepairDialog(candidates))
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK) return;
                        ids = dialog.SelectedIds.ToArray();
                    }
                    UiOperationRunner.RunReadOnly(this, "正在准备行人移速恢复预览…", text => interactionStatus.Text = text,
                        () => service.Prepare(ids), delegate(ProfilePreparation plan, Exception prepareError)
                        {
                            if (request != targetGeneration || !Object.ReferenceEquals(activeApplication, application)) return;
                            if (prepareError != null) { interactionStatus.Text = prepareError.Message; return; }
                            if (plan.Issues.Count != 0) { interactionStatus.Text = plan.Preview; return; }
                            if (!RestoreImpactPreviewDialog.Confirm(this, plan.Preview + Environment.NewLine +
                                "操作完成后会重新读取目录，清除未应用草稿和待选档位。", true, "旧版行人移速修复预览")) return;
                            if (!EnsurePendingResolvedForRecovery()) return;
                            UiOperationRunner.Run(this, "正在恢复所选行人移速…", text => interactionStatus.Text = text,
                                () => plan.ApplyAll(application.CreateFileTransaction()), delegate(ProfileApplyResult result, Exception applyError)
                                {
                                    if (request != targetGeneration || !Object.ReferenceEquals(activeApplication, application)) return;
                                    if (applyError != null) { interactionStatus.Text = "旧移速修复未完成：" + applyError.Message; return; }
                                    if (result.Succeeded || !result.TargetMatchesExpectedState || result.ResidualFiles.Count > 0) ReinspectTarget();
                                    originalResetNotice = result.Succeeded ? "已恢复所选行人 Model 移速；请关闭 EXE 移速增强并重开游戏。" : "旧移速修复未完成：" + result.Message;
                                    if (result.ResidualFiles.Count > 0) originalResetNotice += " 需人工处理：" + String.Join("；", result.ResidualFiles.ToArray());
                                    SetInitializationStatus(initializationPending ? "正在重新核验目录。" : originalResetNotice);
                                });
                        });
                });
        }

        internal void BeginPrepareOriginalReset(Action<ManagedOriginalResetPreparation> completed)
        {
            if (UiOperationRunner.IsBusy(this) || initializationPending || activeApplication == null) return;
            ZeusApplicationService application = activeApplication;
            long request = targetGeneration;
            UiOperationRunner.RunReadOnly(this, "正在读取修改项并生成恢复预览…", text => interactionStatus.Text = text,
                () => new ManagedOriginalResetService(application).Prepare(), delegate(ManagedOriginalResetPreparation preparation, Exception error)
                {
                    if (request != targetGeneration || !Object.ReferenceEquals(activeApplication, application)) return;
                    if (error != null) { interactionStatus.Text = "恢复预览未完成：" + error.Message; return; }
                    if (!preparation.CanApply || !preparation.HasChanges) { interactionStatus.Text = preparation.Preview; return; }
                    completed(preparation);
                });
        }

        internal void BeginApplyOriginalReset(ManagedOriginalResetPreparation preparation)
        {
            if (UiOperationRunner.IsBusy(this) || activeApplication == null || preparation == null) return;
            if (!EnsurePendingResolvedForRecovery()) return;
            ZeusApplicationService application = activeApplication;
            long request = targetGeneration;
            UiOperationRunner.Run(this, "正在恢复修改项原版值…", text => interactionStatus.Text = text,
                () => preparation.Apply(application.CreateFileTransaction()), delegate(ProfileApplyResult result, Exception error)
                {
                    if (request != targetGeneration || !Object.ReferenceEquals(activeApplication, application)) return;
                    if (error != null) { interactionStatus.Text = "恢复修改项原版值未完成：" + error.Message + "。请刷新状态后核查。"; return; }
                    CompleteOriginalReset(result);
                });
        }

        private void RestoreOriginal(object sender, EventArgs e)
        {
            if (activeApplication == null || !modelPageAvailable || !exePageAvailable) { interactionStatus.Text = "当前目录不能恢复修改项；请先检查游戏状态。"; return; }
            BeginPrepareOriginalReset(delegate(ManagedOriginalResetPreparation preparation)
            {
                string description = preparation.Preview + Environment.NewLine + Environment.NewLine +
                    "确认后将统一提交恢复方案。恢复成功后清除未应用草稿和待选档位，并重新核验目录。";
                if (RestoreImpactPreviewDialog.Confirm(this, description, true, "恢复修改项原版值预览")) BeginApplyOriginalReset(preparation);
            });
        }

        private void HandleOriginalResetCompleted(ProfileApplyResult result)
        {
            ReinspectTarget();
            string message = result.Succeeded
                ? "已恢复修改项原版值；汉化与显示、修复设置保留。"
                : "恢复未完成：" + result.Message;
            if (result.ResidualFiles.Count > 0)
                message += " 需人工处理：" + String.Join("；", result.ResidualFiles.ToArray());
            originalResetNotice = message;
            SetInitializationStatus(initializationPending
                ? "正在重新核验目录。" : "已重新读取目录；旧草稿已清除。");
        }

        internal void CompleteOriginalReset(ProfileApplyResult result)
        {
            if (result == null) throw new ArgumentNullException("result");
            if (result.Succeeded || !result.TargetMatchesExpectedState || result.ResidualFiles.Count > 0)
                HandleOriginalResetCompleted(result);
            else interactionStatus.Text = result.Message;
        }

        private void DisplayTarget(DirectoryInspectionResult result)
        {
            string selectedDirectory = NormalizePath(result == null ? null : result.TargetPath);
            string previousDirectory = NormalizePath(targetPath.Text);
            if (!String.IsNullOrEmpty(previousDirectory) && !String.IsNullOrEmpty(selectedDirectory) &&
                !String.Equals(previousDirectory, selectedDirectory, StringComparison.OrdinalIgnoreCase))
                DropTargetState();

            targetPath.Text = result == null ? String.Empty : result.TargetPath ?? String.Empty;
            currentInspection = result;
            bool previousPublishing = publishingInspection;
            publishingInspection = result != null && result.IsComplete && String.Equals(previousDirectory,
                selectedDirectory, StringComparison.OrdinalIgnoreCase);
            try { diagnostic.Text = result == null || result.IsComplete ? String.Empty : result.Diagnostic; }
            finally { publishingInspection = previousPublishing; }
            diagnostic.ForeColor = EditorVisualTheme.Text;
        }

        private void ClearDisplayedTarget(string message)
        {
            targetPath.Text = String.Empty;
            currentInspection = null;
            if (productionCandidate != null) productionCandidate.Enabled = false;
            diagnostic.Text = message;
            diagnostic.ForeColor = EditorVisualTheme.Text;
        }

        private void RefreshAfterSuccessfulCommit(string message)
        {
            // A successful transaction keeps the same service bindings. Re-read real
            // bytes into those views instead of disposing their controls and state.
            approvedPendingPaths.Clear();
            originalResetNotice = message;
            targetReadRequired = true;
            filterStatesObserved = false;
            RefreshEditorAvailabilityCore(true);
        }

        private void RefreshEditorAvailability()
        { RefreshEditorAvailabilityCore(false); }

        private void InvalidateDisplayedTargetState(string message)
        {
            approvedPendingPaths.Clear();
            targetReadRequired = true;
            currentVersionIdentity = null;
            SetPageAvailability(false, false, false);
            pendingOverviewStatuses = null; overviewNeedsPublish = false;
            overviewStatus.Bind(null, "状态读取未完成，请读取刷新。");
            LayoutOverviewSections();
            diagnostic.Text = message;
            SetInitializationStatus(message);
        }

        private void RefreshEditorAvailabilityCore(bool refreshCurrentPage)
        {
            if (initializationPending || UiOperationRunner.IsBusy(this)) return;
            if (String.IsNullOrWhiteSpace(targetPath.Text)) return;
            if (activeApplication == null) { BeginDeferredInspection(); return; }
            ZeusApplicationService application = activeApplication;
            long generation = targetGeneration;
            string oldBinding = lastModelBindingKey;
            string pageId = GetPageId(mainPages.SelectedTab);
            Control currentPage;
            pageContents.TryGetValue(pageId, out currentPage);
            var refreshable = refreshCurrentPage ? currentPage as IUiPageRefresh : null;
            Func<Action> refreshWork = refreshable == null ? null : refreshable.PreparePageRefresh();
            Action publish = null;
            UiOperationRunner.RunReadOnly(this, "正在后台核验当前目录…", text => interactionStatus.Text = text,
                delegate
                {
                    using (UiObservationReadScope.Enter())
                    {
                    BackgroundOperationScope.Stage("正在检查目录与版本…");
                    DirectoryInspectionResult inspection = application.InspectTarget();
                    GameVersionIdentity identity = inspection != null && inspection.IsComplete
                        ? application.InspectVersionIdentity() : null;
                    PreparedTargetInitialization prepared = TargetInitializationInspection.InspectExisting(application,
                        inspection, identity, productionCandidateTesting, granaryCandidateTesting);
                    // A version/baseline change invalidates captured service bindings.
                    if (refreshWork != null && identity != null && identity.Family != GameVersionFamily.Unknown &&
                        String.Equals(oldBinding, CreateModelBindingKey(identity), StringComparison.Ordinal))
                        publish = refreshWork();
                    return prepared;
                    }
                },
                delegate(PreparedTargetInitialization prepared, Exception error)
                {
                    if (generation != targetGeneration || !Object.ReferenceEquals(activeApplication, application)) return;
                    if (error != null || prepared == null)
                    {
                        InvalidateDisplayedTargetState("目录核验未完成：" + (error == null ? "未取得结果。" : error.Message));
                        return;
                    }
                    try
                    {
                        string nextBinding = prepared.Identity == null ? null : CreateModelBindingKey(prepared.Identity);
                        bool bindingChanged = !String.IsNullOrEmpty(oldBinding) &&
                            !String.Equals(oldBinding, nextBinding, StringComparison.Ordinal);
                        if (bindingChanged)
                        {
                            approvedPendingPaths.Clear();
                            DropCachedPages();
                        }
                        currentVersionIdentity = prepared.Identity;
                        lastModelBindingKey = nextBinding;
                        DisplayTarget(prepared.Inspection);
                        ApplyInspectionStatus(prepared);
                        if (!bindingChanged && refreshCurrentPage && !targetReadRequired && currentPage != null &&
                            !currentPage.IsDisposed && GetPageId(mainPages.SelectedTab) == pageId)
                        {
                            if (publish != null) publish();
                            else
                            {
                                var localization = currentPage as UnifiedLocalizationPage;
                                if (localization != null) localization.RefreshForPageActivation();
                            }
                            ApplyPageFilter(currentPage);
                        }
                        SetInitializationStatus(bindingChanged
                            ? "游戏版本或 Model 基准已变化；旧预览已失效，请检查目录后继续。"
                            : "已重新读取当前文件状态。");
                        RestorePageAfterInspection();
                    }
                    catch (Exception failure)
                    { InvalidateDisplayedTargetState("状态更新未完成：" + failure.Message + "。请读取刷新后再执行。"); }
                });
        }

        private void SetPageAvailability(bool model, bool exe, bool profiles)
        {
            unifiedRecoveryRequired = !String.IsNullOrWhiteSpace(targetPath.Text) &&
                UnifiedInstallationTransaction.NeedsRecovery(targetPath.Text);
            modelPageAvailable = model && !unifiedRecoveryRequired;
            exePageAvailable = exe && !unifiedRecoveryRequired;
            profilesPageAvailable = profiles && !unifiedRecoveryRequired;
            restoreOriginalButton.Enabled = true;
            UpdatePendingControls();
        }

        private void MainPagesSelecting(object sender, TabControlCancelEventArgs e)
        {
            if (UiOperationRunner.IsBusy(this))
            {
                // Browsing is presentation-only while the worker owns file services.
                e.Cancel = false;
                return;
            }
            string pageId = GetPageId(e.TabPage);
            ModelBatchEditorForm currentModel;
            Control modelContent;
            if (mainPages.SelectedTab == modelTab &&
                pageContents.TryGetValue(ModelPageId, out modelContent))
            {
                currentModel = modelContent as ModelBatchEditorForm;
                if (currentModel != null && !currentModel.TryDeactivatePage())
                {
                    e.Cancel = true;
                    interactionStatus.Text = "当前 Model 单元格输入无效；修正输入后再切换页面。";
                    return;
                }
            }

            if (pageId == OverviewPageId) return;
            if (String.IsNullOrWhiteSpace(targetPath.Text))
            {
                e.Cancel = true;
                interactionStatus.Text = "请先选择游戏目录。";
                return;
            }
            string reason;
            if (!CanEnterPage(pageId, out reason))
            {
                e.Cancel = true;
                interactionStatus.Text = reason;
            }
        }

        private void MainPagesSelectedIndexChanged(object sender, EventArgs e)
        {
            UpdateNavigation();
            if (!Visible || changingSelectedPage || mainPages.SelectedTab == null) return;
            PresentSelectedPage();
            QueueNavigationRefresh();
        }

        private void RefreshSelectedPage()
        {
            string pageId = GetPageId(mainPages.SelectedTab);
            if (UiOperationRunner.IsBusy(this))
            {
                browseAfterCheck = pageId;
                return;
            }
            if (pageId == OverviewPageId)
            {
                RefreshEditorAvailability();
                return;
            }

            try
            {
                if (pageId == LocalizationPageId)
                {
                    string localizationReason;
                    if (!CanEnterPage(pageId, out localizationReason))
                    {
                        interactionStatus.Text = localizationReason;
                        SelectOverviewTab();
                        return;
                    }
                    UnifiedLocalizationPage localization = (UnifiedLocalizationPage)GetOrCreatePageContentCore(pageId);
                    AttachPageContent(pageId, localization);
                    localization.RefreshForPageActivation();
                    ApplyPageFilter(localization);
                    FocusPendingSearch(localization);
                    interactionStatus.Text = String.Empty;
                    return;
                }
                BeginCheckedPageActivation(pageId);
            }
            catch (Exception error)
            {
                diagnostic.Text = "无法打开页面：" + error.Message;
                interactionStatus.Text = "页面状态读取失败；没有修改游戏文件。";
                SelectOverviewTab();
            }
        }

        private sealed class CheckedPageActivation
        {
            internal DirectoryInspectionResult Inspection;
            internal GameVersionIdentity Identity;
            internal PreparedTargetInitialization Availability;
            internal Func<Control> Create;
            internal ExecutablePatchService Executable;
            internal bool BindingChanged;
            internal Action Refresh;
        }

        // The UI owns controls; the exclusive worker owns identity/catalog/file reads.
        // Completion is accepted only for this application, target and requested page.
        private void BeginCheckedPageActivation(string pageId)
        {
            if (UiOperationRunner.IsBusy(this) || initializationPending) return;
            ZeusApplicationService application = GetCurrentApplication();
            long targetRequest = targetGeneration, pageRequest = ++pageActivationGeneration;
            string oldBinding = lastModelBindingKey;
            bool needsAvailability = currentVersionIdentity == null;
            int modeIndex = 1;
            Control existing;
            pageContents.TryGetValue(pageId, out existing);
            var refreshable = existing as IUiPageRefresh;
            Func<Action> refreshWork = refreshable == null ? null : refreshable.PreparePageRefresh();
            UiOperationRunner.RunReadOnly(this, "正在后台读取页面状态…", text => interactionStatus.Text = text,
                delegate
                {
                    using (UiObservationReadScope.Enter())
                    {
                    var result = new CheckedPageActivation();
                    result.Inspection = application.InspectTarget();
                    if (result.Inspection == null || !result.Inspection.IsComplete)
                        throw new IOException(result.Inspection == null ? "无法检查游戏目录。" : result.Inspection.Diagnostic);
                    result.Identity = application.InspectVersionIdentity();
                    result.BindingChanged = !String.IsNullOrEmpty(oldBinding) &&
                        !String.Equals(oldBinding, CreateModelBindingKey(result.Identity), StringComparison.Ordinal);
                    if (result.BindingChanged || needsAvailability)
                        result.Availability = TargetInitializationInspection.InspectExisting(application,
                            result.Inspection, result.Identity, productionCandidateTesting, granaryCandidateTesting);
                    if (result.Identity == null || result.Identity.Family == GameVersionFamily.Unknown)
                    {
                        if (result.Availability == null)
                            result.Availability = TargetInitializationInspection.InspectExisting(application,
                                result.Inspection, result.Identity, productionCandidateTesting, granaryCandidateTesting);
                        return result;
                    }
                    if (pageId == ExePageId && granaryCandidateTesting)
                    {
                        var catalog = ExecutablePatchCatalog.ForGranaryCandidateFile(Path.Combine(application.TargetDirectory, "Zeus.exe"));
                        var service = application.CreateExecutableEditor(catalog);
                        result.Executable = service;
                        if (existing == null && !result.BindingChanged) result.Create = () => new GranaryCandidateEditorForm(service);
                    }
                    else if (existing == null && !result.BindingChanged)
                        result.Create = pageId == ProfilesPageId
                            ? (Func<Control>)(() => new PlayerProfileManagementForm(application, false, productionCandidateTesting))
                            : PrepareEditorPageFactory(application, pageId, modeIndex);
                    if (!result.BindingChanged && refreshWork != null)
                    {
                        BackgroundOperationScope.Stage("版本已核验，正在读取页面内容…");
                        result.Refresh = refreshWork();
                    }
                    return result;
                    }
                },
                delegate(CheckedPageActivation prepared, Exception error)
                {
                    if (targetRequest != targetGeneration || pageRequest != pageActivationGeneration ||
                        !Object.ReferenceEquals(activeApplication, application) || GetPageId(mainPages.SelectedTab) != pageId) return;
                    try
                    {
                        if (error != null) throw error;
                        if (prepared.BindingChanged)
                        {
                            approvedPendingPaths.Clear();
                            DropCachedPages();
                                currentVersionIdentity = prepared.Identity;
                            lastModelBindingKey = CreateModelBindingKey(prepared.Identity);
                            DisplayTarget(prepared.Inspection);
                            ApplyInspectionStatus(prepared.Availability);
                            interactionStatus.Text = "游戏版本或 Model 基准已变化；旧预览已失效，请重新检查目录。";
                            return;
                        }
                        currentVersionIdentity = prepared.Identity;
                        lastModelBindingKey = CreateModelBindingKey(prepared.Identity);
                        currentInspection = prepared.Inspection;
                        if (prepared.Availability != null) ApplyInspectionStatus(prepared.Availability);
                        string reason;
                        if (!CanEnterPage(pageId, out reason)) throw new IOException(reason);
                        Control content = existing;
                        if (content == null)
                        {
                            content = prepared.Create();
                            pageContents.Add(pageId, content);
                        }
                        else if (prepared.Executable != null)
                        {
                            ProductionCandidateEditorForm executable = content as ProductionCandidateEditorForm;
                            if (executable != null) executable.RebindService(prepared.Executable);
                            GranaryCandidateEditorForm granary = content as GranaryCandidateEditorForm;
                            if (granary != null) granary.RebindService(prepared.Executable);
                        }
                        AttachPageContent(pageId, content);
                        RestoreRetainedView(pageId, content);
                        bool modeChanged = ApplyRequestedModelMode(content);
                        if (!modeChanged && prepared.Refresh != null) prepared.Refresh();
                        else if (existing != null && !modeChanged) RefreshPageContentCore(pageId, content);
                        ApplyPageFilter(content);
                        FocusPendingSearch(content);
                        interactionStatus.Text = "已在后台确认当前页面身份；待执行修改保留。";
                    }
                    catch (Exception failure)
                    {
                        InvalidateDisplayedTargetState("页面核验未完成：" + failure.Message +
                            "。待执行修改保留；请读取刷新后再执行。");
                        SelectOverviewTab();
                    }
                });
        }

        private void BeginCreateEditorPage(string pageId)
        {
            BeginCheckedPageActivation(pageId);
        }

        private static Func<Control> PrepareEditorPageFactory(ZeusApplicationService application, string pageId, int modeIndex)
        {
            if (pageId == ModelPageId)
            {
                ModelCapabilityCatalog catalog = application.LoadModelCapabilities();
                ModelFieldSchema schema = application.LoadModelFieldSchema();
                ModelEditBatchService service = application.CreateModelBatchEditor(catalog, schema);
                ModelQuickToggleService quick = application.CreateModelQuickToggleService(catalog, schema);
                ModelDisplayCatalog display = application.LoadModelDisplayCatalog();
                ModelFieldInventoryService inventory = application.CreateModelInventory(catalog, schema);
                Dictionary<string, ModelQuickToggleState> states = modeIndex == 1 ? null :
                    quick.ReadStates().ToDictionary(item => item.Definition.Id, StringComparer.Ordinal);
                ModelBatchEditorForm.ModelRowsSnapshot rows = modeIndex == 1 ?
                    ModelBatchEditorForm.ReadInitialRows(service, inventory) : null;
                return delegate { var page = new ModelBatchEditorForm(service, inventory, 1, quick, display, schema, states, rows);
                    page.ConfigureCustomOnly(application.PendingChanges); return page; };
            }
            return GameplayAdjustmentPage.Prepare(application);
        }

        private bool ApplyRequestedModelMode(Control content)
        {
            if (!requestedModelModePending) return false;
            ModelBatchEditorForm model = content as ModelBatchEditorForm;
            bool changed = false;
            if (model != null)
            {
                int previousMode = model.SelectedModeIndex;
                model.SelectMode(requestedModelModeIndex);
                changed = previousMode != model.SelectedModeIndex;
            }
            requestedModelModePending = false;
            return changed;
        }

        private void MainPagesClientSizeChanged(object sender, EventArgs e)
        {
            SynchronizeMainTabPageBounds();
        }

        private void SynchronizeMainTabPageBounds()
        {
            if (mainPages == null || mainPages.IsDisposed) return;
            Rectangle display = mainPages.DisplayRectangle;
            foreach (TabPage page in mainPages.TabPages)
            {
                if (page.Location != display.Location) page.Location = display.Location;
                if (page.Size != display.Size) page.Size = display.Size;
            }
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            SynchronizeMainTabPageBounds();
        }

        private bool CanEnterPage(string pageId, out string reason)
        {
            reason = String.Empty;
            if (pageId == OverviewPageId) return true;
            if (initializationPending)
            {
                reason = "正在核验游戏文件，请稍候。";
                return false;
            }
            if (pageId == LocalizationPageId) return true;
            if (currentInspection == null || !currentInspection.IsComplete)
            {
                reason = "请先选择完整的游戏目录。";
                return false;
            }
            if (unifiedRecoveryRequired) reason = "请先到“恢复与维护”入口恢复未完成操作。";
            else if (pageId == ModelPageId && !modelPageAvailable) reason = "当前目录的 Model 数值修改功能不可用。";
            else if (pageId == ExePageId && !exePageAvailable && !modelPageAvailable) reason = "当前目录的 EXE 修改功能不可用。";
            else if (pageId == ProfilesPageId && !profilesPageAvailable) reason = "当前目录无法读取已应用修改，不能管理方案。";
            else return true;
            return false;
        }

        private void SelectOverviewTab()
        {
            if (mainPages.SelectedTab == overviewTab) return;
            changingSelectedPage = true;
            try { mainPages.SelectedTab = overviewTab; }
            finally { changingSelectedPage = false; }
            UpdateNavigation();
        }

        private static string GetPageId(TabPage page)
        {
            return page == null ? String.Empty : page.Name.Replace("Page", String.Empty);
        }

        internal Control GetOrCreatePageContent(string pageId)
        {
            string canonicalPageId = CanonicalizePageId(pageId);
            if (canonicalPageId == OverviewPageId) return overviewContent;
            if (canonicalPageId == LocalizationPageId)
            {
                if (String.IsNullOrWhiteSpace(targetPath.Text)) throw new InvalidOperationException("请先选择游戏目录。");
                return GetOrCreatePageContentCore(canonicalPageId);
            }
            if (initializationPending) throw new InvalidOperationException("正在核验游戏文件，请稍候。");

            string reason;
            if (!CanEnterPage(canonicalPageId, out reason)) throw new InvalidOperationException(reason);
            Control content;
            if (pageContents.TryGetValue(canonicalPageId, out content)) return content;
            throw new InvalidOperationException("页面尚未完成后台准备；请切换到相应页面后重试。");
        }

        internal void RefreshPageContent(string pageId)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            string canonicalPageId = CanonicalizePageId(pageId);
            if (canonicalPageId == OverviewPageId) { RefreshEditorAvailability(); return; }
            if (canonicalPageId == LocalizationPageId)
            {
                UnifiedLocalizationPage page = (UnifiedLocalizationPage)GetOrCreatePageContent(canonicalPageId);
                page.RefreshForPageActivation();
                return;
            }
            BeginCheckedPageActivation(canonicalPageId);
        }

        private Control GetOrCreatePageContentCore(string pageId)
        {
            Control existing;
            if (pageContents.TryGetValue(pageId, out existing)) return existing;

            ZeusApplicationService application = GetCurrentApplication();
            Control content;
            if (pageId == LocalizationPageId)
            {
                content = new UnifiedLocalizationPage(this, targetPath.Text, UnifiedOperationCompleted,
                    UpdateUnifiedRecoveryGate);
                ((UnifiedLocalizationPage)content).BindPendingChanges(application.PendingChanges);
            }
            else if (pageId == ModelPageId || (pageId == ExePageId && !granaryCandidateTesting))
            {
                content = PrepareEditorPageFactory(application, pageId, requestedModelModeIndex)();
            }
            else if (pageId == ExePageId)
            {
                ExecutablePatchCatalog catalog = ExecutablePatchCatalog.ForGranaryCandidateFile(
                    Path.Combine(application.TargetDirectory, "Zeus.exe"));
                content = new GranaryCandidateEditorForm(application.CreateExecutableEditor(catalog));
            }
            else if (pageId == ProfilesPageId)
            {
                content = new PlayerProfileManagementForm(application, false, productionCandidateTesting);
                ((PlayerProfileManagementForm)content).BindPendingChanges(application.PendingChanges);
            }

            else
            {
                throw new ArgumentOutOfRangeException("pageId", pageId, "未知的主页面标识。");
            }

            pageContents.Add(pageId, content);
            return content;
        }

        private void RefreshPageContentCore(string pageId, Control content)
        {
            UnifiedLocalizationPage localization = content as UnifiedLocalizationPage;
            if (localization != null)
            {
                localization.RefreshForPageActivation();
                return;
            }
            ModelBatchEditorForm model = content as ModelBatchEditorForm;
            if (model != null)
            {
                model.RefreshForPageActivation();
                return;
            }
            GameplayAdjustmentPage gameplay = content as GameplayAdjustmentPage;
            if (gameplay != null) { BeginCheckedPageActivation(ExePageId); return; }
            ProductionCandidateEditorForm production = content as ProductionCandidateEditorForm;
            if (production != null)
            {
                production.RefreshForPageActivation();
                return;
            }
            GranaryCandidateEditorForm granary = content as GranaryCandidateEditorForm;
            if (granary != null)
            {
                granary.RefreshForPageActivation();
                return;
            }
            PlayerProfileManagementForm profiles = content as PlayerProfileManagementForm;
            if (profiles != null)
            {
                profiles.RefreshForPageActivation();
                return;
            }
        }

        private void AttachPageContent(string pageId, Control content)
        {
            if (content == null) return;
            Control host = GetPageContentHost(pageId);
            if (content.Parent == host) return;
            content.Dock = DockStyle.Fill;
            var custom = content as ModelBatchEditorForm;
            if (custom != null) { custom.EditStateChanged -= ModelEditStateChanged; custom.EditStateChanged += ModelEditStateChanged; }
            var gameplay = content as GameplayAdjustmentPage;
            if (gameplay != null) { gameplay.ExportExecutableRequested -= BeginExportExecutable; gameplay.ExportExecutableRequested += BeginExportExecutable; }
            var profile = content as PlayerProfileManagementForm;
            if (profile != null) { profile.PreferredOverviewHeightChanged -= OverviewProfileHeightChanged; profile.PreferredOverviewHeightChanged += OverviewProfileHeightChanged; }
            Form childForm = content as Form;
            if (childForm != null)
            {
                childForm.TopLevel = false;
                childForm.FormBorderStyle = FormBorderStyle.None;
                childForm.ControlBox = false;
                childForm.MinimumSize = Size.Empty;
            }
            host.SuspendLayout();
            Label loading;
            if (loadingPages.TryGetValue(pageId, out loading))
            { loadingPages.Remove(pageId); loading.Dispose(); }
            host.Controls.Add(content);
            content.BringToFront();
            host.ResumeLayout(true);
            if (gameplay != null) gameplay.SetPageActive(GetPageId(mainPages.SelectedTab) == pageId);
            if (operationPresentationActive && GetPageId(mainPages.SelectedTab) == pageId) FreezeSelectedPage();
            if (childForm != null) childForm.Show();
            if (profile != null) LayoutOverviewSections();
        }

        private void OverviewProfileHeightChanged(object sender, EventArgs e) { LayoutOverviewSections(); }

        private Control GetPageContentHost(string pageId)
        {
            if (pageId == ProfilesPageId) return profileHost;
            return pageId == ExePageId && exePageContentHost != null
                ? exePageContentHost
                : GetTabPage(pageId);
        }

        private TabPage GetTabPage(string pageId)
        {
            if (pageId == ModelPageId) return modelTab;
            if (pageId == ExePageId) return exeTab;
            if (pageId == ProfilesPageId) return profilesTab;
            if (pageId == LocalizationPageId) return localizationTab;
            return overviewTab;
        }

        private static string CanonicalizePageId(string pageId)
        {
            if (String.Equals(pageId, OverviewPageId, StringComparison.OrdinalIgnoreCase)) return OverviewPageId;
            if (String.Equals(pageId, ModelPageId, StringComparison.OrdinalIgnoreCase)) return ModelPageId;
            if (String.Equals(pageId, ExePageId, StringComparison.OrdinalIgnoreCase)) return ExePageId;
            if (String.Equals(pageId, ProfilesPageId, StringComparison.OrdinalIgnoreCase)) return ProfilesPageId;
            if (String.Equals(pageId, LocalizationPageId, StringComparison.OrdinalIgnoreCase)) return LocalizationPageId;
            throw new ArgumentException("主页面标识无效。", "pageId");
        }

        private static string CreateModelBindingKey(GameVersionIdentity identity)
        {
            return ZeusApplicationService.ModelBindingKey(identity);
        }

        private void NavigateToPage(string pageId, int modelModeIndex)
        {
            if (initializationPending) return;
            if (pageId == ModelPageId)
            {
                requestedModelModeIndex = modelModeIndex;
                requestedModelModePending = true;
            }
            if (UiOperationRunner.IsBusy(this))
            {
                browseAfterCheck = pageId;
                mainPages.SelectedTab = GetTabPage(pageId);
                PresentSelectedPage();
                return;
            }
            TabPage page = GetTabPage(pageId);
            if (mainPages.SelectedTab == page)
            {
                if (pageId == ModelPageId)
                {
                    ModelBatchEditorForm model;
                    Control content;
                    if (pageContents.TryGetValue(ModelPageId, out content) &&
                        (model = content as ModelBatchEditorForm) != null)
                    {
                        int previousMode = model.SelectedModeIndex;
                        model.SelectMode(modelModeIndex);
                        requestedModelModePending = false;
                        if (previousMode == modelModeIndex) model.RefreshForPageActivation();
                    }
                }
                else
                {
                    RefreshPageContent(pageId);
                }
                return;
            }
            mainPages.SelectedTab = page;
            if (mainPages.SelectedTab != page) requestedModelModePending = false;
        }

        private void OpenProductionCandidate(object sender, EventArgs e)
        {
            if ((!productionCandidateTesting && !granaryCandidateTesting) ||
                productionCandidate == null || !productionCandidate.Enabled) return;
            NavigateToPage(ExePageId, 0);
        }

        internal static string DescribePatchForDiagnostic(ExecutablePatchInspection inspection,
            ExecutablePatchDefinition definition)
        {
            ExecutablePatchState state = inspection.SupportedVersion
                ? inspection.StateFor(definition.Id) : inspection.LocalByteStateFor(definition.Id);
            string variant = inspection.SupportedVersion
                ? inspection.VariantFor(definition.Id) : inspection.LocalByteVariantFor(definition.Id);
            string value = state == ExecutablePatchState.Original ? "未修改" :
                state == ExecutablePatchState.Applied ? "已修改" :
                ExecutablePatchPlan.DescribeState(state);
            if (state == ExecutablePatchState.Applied && !String.IsNullOrEmpty(variant))
            {
                ExecutableFeatureUiDefinition presentation = ExecutableFeatureUiPresentation.Find(definition.Id);
                value += "（" + (presentation == null ? "已登记档位" :
                    ExecutableFeatureUiPresentation.DescribeVariant(presentation, variant)) + "）";
            }
            if (!inspection.SupportedVersion)
                value = "局部字节" + value + "；版本未确认，仅供诊断，禁止写入";
            return definition.DisplayName + "：" + value;
        }

        private ZeusApplicationService GetCurrentApplication()
        {
            if (String.IsNullOrWhiteSpace(targetPath.Text)) throw new InvalidOperationException("请先选择游戏目录。");
            string selectedDirectory = Path.GetFullPath(targetPath.Text);
            if (activeApplication != null && !String.Equals(activeApplication.TargetDirectory, selectedDirectory,
                StringComparison.OrdinalIgnoreCase))
            {
                activeApplication.DiscardSharedDrafts();
                DropCachedPages();
                activeApplication = null;
                lastModelBindingKey = null;
                currentVersionIdentity = null;
            }
            if (activeApplication == null) activeApplication = new ZeusApplicationService(selectedDirectory);
            BindPendingChanges();
            return activeApplication;
        }

        private static string NormalizePath(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return String.Empty;
            try { return Path.GetFullPath(path); }
            catch { return path; }
        }

        private void DropTargetState()
        {
            CancelActiveGridEdits();
            if (boundPending != null) boundPending.Changed -= PendingChangesChanged;
            boundPending = null; approvedPendingPaths.Clear(); filterStatesObserved = false;
            targetGeneration++;
            pageActivationGeneration++;
            returnPageAfterInspection = null;
            retainedViewStates.Clear();
            browseAfterCheck = null;
            originalResetNotice = null;
            initializationPending = false;
            if (initializationCoordinator != null) initializationCoordinator.Cancel();
            if (activeApplication != null) activeApplication.DiscardSharedDrafts();
            DropCachedPages();
            activeApplication = null;
            lastModelBindingKey = null;
            currentVersionIdentity = null;
            currentInspection = null;
            targetReadRequired = true;
        }

        private void UpdateUnifiedRecoveryGate(bool needsRecovery)
        {
            unifiedRecoveryRequired = needsRecovery;
            if (needsRecovery)
            {
                modelPageAvailable = exePageAvailable = profilesPageAvailable = false;
                restoreOriginalButton.Enabled = true;
                interactionStatus.Text = "发现未完成的安装事务，请先在恢复与维护入口恢复。";
            }
        }

        private void RestorePageAfterInspection()
        {
            string page = returnPageAfterInspection;
            returnPageAfterInspection = null;
            if (String.IsNullOrEmpty(page) || page == OverviewPageId) return;
            string reason;
            if (!CanEnterPage(page, out reason)) return;
            TabPage tab = mainPages.TabPages.Cast<TabPage>().FirstOrDefault(item => GetPageId(item) == page);
            if (tab == null) return;
            changingSelectedPage = true;
            try { mainPages.SelectedTab = tab; }
            finally { changingSelectedPage = false; }
            RefreshSelectedPage();
        }

        private void RestoreRetainedView(string page, Control content)
        {
            object state;
            if (!retainedViewStates.TryGetValue(page, out state)) return;
            retainedViewStates.Remove(page);
            var model = content as ModelBatchEditorForm;
            var exe = content as ProductionCandidateEditorForm;
            if (model != null) model.RestoreViewState(state);
            if (exe != null) exe.RestoreViewState(state);
            var gameplay = content as GameplayAdjustmentPage;
            if (gameplay != null) gameplay.RestoreViewState(state as GameplayAdjustmentViewState);
        }

        private void UnifiedOperationCompleted(string message)
        {
            ReinspectTarget();
            originalResetNotice = message;
            SetInitializationStatus(initializationPending ? "正在重新核验目录。" : "已重新读取目录；旧草稿已清除。");
        }


        private void BeginReadFilterStates()
        {
            UnifiedPendingChanges pending = boundPending;
            long request = targetGeneration;
            UiOperationRunner.RunReadOnly(this, "正在读取功能状态…", text => interactionStatus.Text = text,
                delegate { pending.RefreshObservedState(); return true; }, delegate(bool loaded, Exception error)
                {
                    if (request != targetGeneration || !Object.ReferenceEquals(boundPending, pending)) return;
                    if (error != null)
                    {
                        disabledOnlyFilter.Checked = false;
                        interactionStatus.Text = "功能状态读取未完成：" + error.Message;
                    }
                    else { filterStatesObserved = true; ApplyGlobalFilter(); }
                });
        }

        private void BeginExportExecutable()
        {
            if (UiOperationRunner.IsBusy(this) || boundPending == null || activeApplication == null || unifiedRecoveryRequired) return;
            UnifiedPendingChanges pending = boundPending;
            ZeusApplicationService app = activeApplication;
            long request = targetGeneration;
            string[] approvals = approvedPendingPaths.ToArray();
            UiOperationRunner.RunReadOnly(this, "正在检查 EXE 导出目标…", text => interactionStatus.Text = text,
                () => pending.Preview(approvals), delegate(UnifiedPendingPlan plan, Exception error)
                {
                    if (request != targetGeneration || !Object.ReferenceEquals(boundPending, pending)) return;
                    if (error != null) { approvedPendingPaths.Clear(); interactionStatus.Text = "导出检查未完成：" + error.Message; return; }
                    if (!plan.Verified || plan.Conflicts.Count > 0)
                    {
                        interactionStatus.Text = plan.Description;
                        if (ApprovePendingConflicts(plan, false)) BeginExportExecutable();
                        return;
                    }
                    string destination;
                    using (var dialog = new SaveFileDialog { Title = "导出单独的 Zeus.exe（不写入当前游戏目录）",
                        Filter = "游戏可执行文件 (*.exe)|*.exe", FileName = "Zeus.exe", AddExtension = true, OverwritePrompt = true })
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK) { approvedPendingPaths.Clear(); return; }
                        destination = dialog.FileName;
                    }
                    UiOperationRunner.Run(this, "正在导出 EXE 与适配清单…", text => interactionStatus.Text = text,
                        () => UnifiedExecutableExport.Write(app, pending, plan, destination), delegate(string message, Exception exportError)
                        {
                            if (request != targetGeneration) return;
                            approvedPendingPaths.Clear();
                            interactionStatus.Text = exportError == null ? message : "导出未完成：" + exportError.Message;
                            UpdatePendingControls();
                        });
                });
        }

        private void BindPendingChanges()
        {
            if (activeApplication == null) return;
            UnifiedPendingChanges next = activeApplication.PendingChanges;
            if (Object.ReferenceEquals(next, boundPending)) return;
            if (boundPending != null) boundPending.Changed -= PendingChangesChanged;
            boundPending = next;
            boundPending.Changed += PendingChangesChanged;
            approvedPendingPaths.Clear();
            UpdatePendingControls();
        }

        private void PendingChangesChanged(object sender, EventArgs args)
        {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)(() => PendingChangesChanged(sender, args))); }
                catch (InvalidOperationException) { }
                return;
            }
            approvedPendingPaths.Clear();
            UpdatePendingControls();
            QueueGlobalFilter();
        }

        private void QueueGlobalFilter()
        {
            if (filterUpdateQueued || IsDisposed || !IsHandleCreated || UiOperationRunner.IsBusy(this)) return;
            filterUpdateQueued = true;
            BeginInvoke((Action)delegate
            {
                filterUpdateQueued = false;
                if (!IsDisposed && !UiOperationRunner.IsBusy(this)) ApplyGlobalFilter();
            });
        }

        private ModelBatchEditorForm CurrentModelEditor()
        {
            Control page;
            return pageContents.TryGetValue(ModelPageId, out page) ? page as ModelBatchEditorForm : null;
        }

        private void ModelEditStateChanged(object sender, EventArgs args) { UpdatePendingControls(); }

        private void UpdatePendingControls()
        {
            if (executeChanges == null || IsDisposed) return;
            bool busy = UiOperationRunner.IsBusy(this) || initializationPending;
            bool has = boundPending != null && boundPending.HasChanges;
            ModelBatchEditorForm model = CurrentModelEditor();
            bool editing = model != null && model.HasActiveEdit;
            executeChanges.Enabled = !busy && (has || editing) && !unifiedRecoveryRequired && !targetReadRequired && (model == null || !model.HasReadFailure);
            discardChanges.Enabled = !busy && (has || editing);
            pendingSummary.Text = has ? "待执行 " + boundPending.PendingSettingCount + " 项设置" : editing ? "有数值正在编辑" : "没有待执行修改";
        }

        private bool ApprovePendingConflicts(UnifiedPendingPlan plan, bool executeAfterApproval)
        {
            if (plan.Conflicts == null || plan.Conflicts.Count == 0) { approvedPendingPaths.Clear(); return false; }
            string[] selected = UnifiedLocalizationPage.ChooseConflictApprovals(this, plan.Conflicts, executeAfterApproval);
            if (selected == null || selected.Length == 0)
            {
                approvedPendingPaths.Clear();
                interactionStatus.Text = "存在未批准覆盖的文件，未执行修改；待执行选择已保留。";
                return false;
            }
            foreach (string path in selected) approvedPendingPaths.Add(path);
            return true;
        }

        private sealed class PendingExecution
        {
            internal UnifiedPendingPlan Plan;
            internal UnifiedOperationResult Result;
        }

        internal void ExecutePendingChanges()
        {
            if (UiOperationRunner.IsBusy(this) || initializationPending || unifiedRecoveryRequired || targetReadRequired ||
                boundPending == null) return;
            ModelBatchEditorForm model = CurrentModelEditor();
            if (model != null && model.HasReadFailure)
            {
                interactionStatus.Text = "自定义数值读取未完成；请先读取刷新，待执行修改保留。";
                return;
            }
            if (model != null && !model.TryDeactivatePage())
            {
                interactionStatus.Text = "当前单元格输入无效；请修正后重试，输入已保留。";
                return;
            }
            if (!boundPending.HasChanges) { UpdatePendingControls(); return; }
            UnifiedPendingChanges pending = boundPending;
            long request = targetGeneration;
            string[] approvals = approvedPendingPaths.ToArray();
            // One exclusive worker owns both preflight and commit. The runner first
            // commits active grid edits; no reusable preview or second click is needed.
            UiOperationRunner.Run(this, "正在执行变更…", text => interactionStatus.Text = text,
                delegate
                {
                    UnifiedPendingPlan plan = pending.Preview(approvals);
                    return new PendingExecution { Plan = plan, Result = plan.CanApply ? pending.Apply(plan) : null };
                }, delegate(PendingExecution execution, Exception error)
                {
                    if (request != targetGeneration || !Object.ReferenceEquals(boundPending, pending)) return;
                    if (error != null || execution == null)
                    {
                        approvedPendingPaths.Clear();
                        interactionStatus.Text = "执行未完成：" + (error == null ? "未取得结果，请重新读取状态。" : error.Message);
                        UpdateUnifiedRecoveryGate(UnifiedInstallationTransaction.NeedsRecovery(targetPath.Text));
                        UpdatePendingControls(); return;
                    }
                    UnifiedPendingPlan plan = execution.Plan;
                    UnifiedOperationResult result = execution.Result;
                    if (result == null)
                    {
                        interactionStatus.Text = plan.Description;
                        UpdateUnifiedRecoveryGate(UnifiedInstallationTransaction.NeedsRecovery(targetPath.Text));
                        UpdatePendingControls();
                        if (ApprovePendingConflicts(plan, true)) ExecutePendingChanges();
                        return;
                    }
                    approvedPendingPaths.Clear();
                    if (result.Succeeded)
                    {
                        string committed = result.Message;
                        RefreshAfterSuccessfulCommit(committed);
                    }
                    else
                    {
                        interactionStatus.Text = result.Message;
                        UpdateUnifiedRecoveryGate(UnifiedInstallationTransaction.NeedsRecovery(targetPath.Text));
                        UpdatePendingControls();
                    }
                });
        }

        internal bool EnsurePendingResolvedForRecovery()
        {
            ModelBatchEditorForm model = CurrentModelEditor();
            if ((boundPending == null || !boundPending.HasChanges) && (model == null || !model.HasActiveEdit)) return true;
            interactionStatus.Text = "恢复前请先执行或放弃待执行修改；当前选择和正在编辑的内容已保留。";
            UpdatePendingControls();
            return false;
        }

        private static void CancelGridEdits(Control root)
        {
            DataGridView grid = root as DataGridView;
            if (grid != null && grid.IsCurrentCellInEditMode)
            {
                grid.CancelEdit();
                // CancelEdit restores the prior value but can leave a clean
                // editing control alive. Finish it before releasing the page.
                if (grid.IsCurrentCellInEditMode) grid.EndEdit();
            }
            foreach (Control child in root.Controls) CancelGridEdits(child);
        }

        private void CancelActiveGridEdits()
        {
            ModelBatchEditorForm model = CurrentModelEditor();
            if (model != null) CancelGridEdits(model);
        }

        private void DiscardPendingChanges()
        {
            if (UiOperationRunner.IsBusy(this) || initializationPending) return;
            // Discard is allowed even when the current cell is invalid. Cancel its
            // editor before clearing shared targets; never validate or commit it.
            CancelActiveGridEdits();
            if (boundPending != null) boundPending.DiscardAll();
            approvedPendingPaths.Clear();
            interactionStatus.Text = "已放弃待执行修改；未改动游戏文件。";
            UpdatePendingControls();
        }

        private void EnsureOverviewProfiles()
        {
            if (profileHost == null || activeApplication == null) return;
            Control existing;
            if (profilesPageAvailable && !pageContents.TryGetValue(ProfilesPageId, out existing))
            {
                var profile = new PlayerProfileManagementForm(activeApplication, false, productionCandidateTesting);
                profile.BindPendingChanges(activeApplication.PendingChanges);
                pageContents.Add(ProfilesPageId, profile);
                existing = profile;
            }
            if (pageContents.TryGetValue(ProfilesPageId, out existing))
            {
                existing.Enabled = profilesPageAvailable;
                AttachPageContent(ProfilesPageId, existing);
                profileUnavailable.Visible = false;
            }
            else
            {
                profileUnavailable.Visible = true;
                profileUnavailable.Text = "当前目录尚未完成检查，或不支持导入和导出玩法方案。";
            }
            LayoutOverviewSections();
        }

        private void UpdateNavigation()
        {
            if (mainPages == null) return;
            string selected = GetPageId(mainPages.SelectedTab);
            foreach (var pair in navigation)
            {
                bool active = pair.Key == selected;
                var modern = pair.Value as ModernButton;
                if (modern != null) modern.Selected = active;
                pair.Value.AccessibleDescription = active ? "当前页面" : "切换到" + pair.Value.Text;
            }
            if (pageTitle != null)
            {
                pageTitle.Text = mainPages.SelectedTab == null ? "总览" : mainPages.SelectedTab.Text;
                pageDescription.Text = selected == LocalizationPageId ? "调整游戏语言、画面与兼容修复。" :
                    selected == ExePageId ? "按游戏用途选择功能，调整后在底部统一执行。" :
                    selected == ModelPageId ? "精细调整数值，支持字段搜索与批量编辑。" : "检查游戏状态，管理已应用的修改方案。";
            }
        }

        private void ApplyGlobalFilter()
        {
            if (featureSearch == null || UiOperationRunner.IsBusy(this)) return;
            if (disabledOnlyFilter.Checked && !filterStatesObserved && boundPending != null && !initializationPending)
            {
                BeginReadFilterStates(); return;
            }
            string query = featureSearch.Text.Trim();
            var matches = new List<FeatureNavigationEntry>();
            if (query.Length > 0)
                foreach (var entry in FeatureNavigationCatalog.Search(query))
                {
                    if (pendingOnlyFilter.Checked && !FeatureNavigationCatalog.IsPending(boundPending, entry.StableKey)) continue;
                    if (disabledOnlyFilter.Checked && !FeatureNavigationCatalog.IsDisabled(boundPending, entry.StableKey)) continue;
                    matches.Add(entry);
                }
            if (!searchResults.Items.Cast<FeatureNavigationEntry>().Select(item => item.StableKey)
                .SequenceEqual(matches.Select(item => item.StableKey)))
            {
                string selected = (searchResults.SelectedItem as FeatureNavigationEntry) == null ? null :
                    ((FeatureNavigationEntry)searchResults.SelectedItem).StableKey;
                searchResults.BeginUpdate();
                try
                {
                    searchResults.Items.Clear();
                    foreach (var entry in matches) searchResults.Items.Add(entry);
                    if (selected != null) searchResults.SelectedItem = matches.FirstOrDefault(item => item.StableKey == selected);
                }
                finally { searchResults.EndUpdate(); }
            }
            bool visible = query.Length > 0;
            searchResults.Visible = visible;
            float height = visible ? Math.Min(126, Math.Max(30, searchResults.Items.Count * searchResults.ItemHeight + 6)) : 0;
            if (contentLayout.RowStyles[1].Height != height) contentLayout.RowStyles[1].Height = height;
            Control selectedPage;
            if (pageContents.TryGetValue(GetPageId(mainPages.SelectedTab), out selectedPage)) ApplyPageFilter(selectedPage);
            if (visible && searchResults.Items.Count == 0) interactionStatus.Text = "没有匹配的功能；筛选不会清除待执行修改。";
        }

        private void ApplyPageFilter(Control page)
        {
            string query = featureSearch.Text.Trim();
            var gameplay = page as GameplayAdjustmentPage;
            var model = page as ModelBatchEditorForm;
            var localization = page as UnifiedLocalizationPage;
            if (gameplay != null) gameplay.ApplyFeatureFilter(query, pendingOnlyFilter.Checked, disabledOnlyFilter.Checked);
            if (model != null) model.ApplyFeatureFilter(query, pendingOnlyFilter.Checked, disabledOnlyFilter.Checked);
            if (localization != null) localization.ApplyFeatureFilter(query, pendingOnlyFilter.Checked, disabledOnlyFilter.Checked);
        }

        private void ActivateSearchResult()
        {
            var entry = searchResults.SelectedItem as FeatureNavigationEntry;
            if (entry == null || UiOperationRunner.IsBusy(this)) return;
            focusFeatureAfterActivation = entry.StableKey;
            NavigateToPage(entry.PageId, 1);
            Control page;
            if (pageContents.TryGetValue(entry.PageId, out page)) FocusPendingSearch(page);
        }

        private void FocusPendingSearch(Control page)
        {
            if (String.IsNullOrEmpty(focusFeatureAfterActivation)) return;
            string key = focusFeatureAfterActivation;
            var gameplay = page as GameplayAdjustmentPage;
            var model = page as ModelBatchEditorForm;
            var localization = page as UnifiedLocalizationPage;
            if (gameplay != null) gameplay.FocusFeature(key);
            if (model != null) model.FocusFeature(key);
            if (localization != null) localization.FocusFeature(key);
            focusFeatureAfterActivation = null;
        }

        private void ShowRecoveryGuide()
        {
            PendingChangesDialog.Show(this, "恢复与维护说明",
                "关闭功能：在功能行选择关闭，加入统一待执行修改，只撤销该项。\r\n\r\n" +
                "恢复修改项原版值：撤销受管理的玩法修改，保留汉化、显示和修复。\r\n\r\n" +
                "恢复安装前状态：使用首次安装快照，预览会说明整文件影响；Zeus.inf 仅恢复分辨率字段。\r\n\r\n" +
                "恢复未完成操作：按日志处理失败或中断的写入，未知外部字节不会覆盖。\r\n\r\n" +
                "有待执行修改时，可先查看说明与预览；请先用底部按钮执行或放弃，再进行恢复。", null);
        }

        private void OpenLocalizationRecovery(bool transaction)
        {
            if (UiOperationRunner.IsBusy(this) || initializationPending || String.IsNullOrEmpty(targetPath.Text)) return;
            var page = (UnifiedLocalizationPage)GetOrCreatePageContentCore(LocalizationPageId);
            changingSelectedPage = true;
            try { mainPages.SelectedTab = localizationTab; }
            finally { changingSelectedPage = false; }
            AttachPageContent(LocalizationPageId, page);
            UpdateNavigation();
            if (transaction) page.BeginRecoverTransaction(); else page.BeginRestoreInitial();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // A write operation owns the editor until it finishes. Its runner
            // handles the deferred close; idle closing never validates a draft.
            if (!UiOperationRunner.IsBusy(this))
            {
                CancelActiveGridEdits();
                // Form validation may already have cancelled closing before
                // this callback. Idle close discards the editor's input.
                e.Cancel = false;
            }
            base.OnFormClosing(e);
        }

        private void DropCachedPages()
        {
            foreach (KeyValuePair<string, Control> page in pageContents.ToArray())
            {
                Control host = GetPageContentHost(page.Key);
                if (page.Value.Parent == host) host.Controls.Remove(page.Value);
                page.Value.Dispose();
            }
            pageContents.Clear(); frozenPages.Clear();
            foreach (Label loading in loadingPages.Values) loading.Dispose();
            loadingPages.Clear();
            if (profileUnavailable != null) profileUnavailable.Visible = true;
            if (productionCandidate != null) productionCandidate.Enabled = false;
            SetPageAvailability(false, false, false);
            SelectOverviewTab();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (themeSession != null) { themeSession.Dispose(); themeSession = null; }
                initializationPending = false;
                if (initializationCoordinator != null) initializationCoordinator.Dispose();
                if (boundPending != null) boundPending.Changed -= PendingChangesChanged;
                if (searchTimer != null) { searchTimer.Stop(); searchTimer.Dispose(); }
                if (navigationTimer != null) { navigationTimer.Stop(); navigationTimer.Dispose(); navigationTimer = null; }
                if (activeApplication != null && !UiOperationRunner.IsBusy(this)) activeApplication.DiscardSharedDrafts();
                DropCachedPages();
            }
            base.Dispose(disposing);
            if (disposing && applicationIcon != null)
            {
                applicationIcon.Dispose();
                applicationIcon = null;
            }
        }
    }
}
