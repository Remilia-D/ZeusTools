using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal sealed class ModelBatchEditorForm : Form, IUiOperationHost, IUiReadOnlyOperationView, IUiPageRefresh
    {
        IModelFileOperations IUiOperationHost.OperationFiles { get { return service.OperationFiles; } }
        private sealed class InventoryCellContext
        {
            internal readonly ModelFieldInventoryValue InventoryValue;
            internal readonly ModelFieldSchemaEntry SchemaEntry;
            internal readonly ModelValidationCapability Capability;
            internal readonly string StableAddress;
            internal readonly string Difficulty;
            internal readonly string RelativePath;
            internal readonly string Section;
            internal readonly string ObjectName;
            internal readonly int OccurrenceIndex;
            internal readonly string Field;
            internal readonly int ColumnIndex;
            internal readonly string BaselineText;
            internal readonly string CurrentText;
            internal readonly string ProposedText;
            internal readonly string DraftText;
            internal readonly string ConstraintText;
            internal readonly string ReadOnlyReason;
            internal readonly ModelDisplayLabel ObjectLabel;
            internal readonly ModelDisplayLabel FieldLabel;
            internal readonly bool IsAggregate;
            internal readonly bool IsComplete;
            internal readonly ReadOnlyCollection<InventoryCellContext> Members;
            internal readonly ReadOnlyCollection<string> StableAddresses;
            internal readonly ReadOnlyCollection<ModelValidationCapability> TargetCapabilities;

            internal bool IsWritable
            {
                get
                {
                    if (!IsComplete) return false;
                    if (IsAggregate) return Members.Count == 5 && Members.All(item => item.IsWritable);
                    return Capability != null && (InventoryValue == null || InventoryValue.IsWritable);
                }
            }

            internal InventoryCellContext(ModelFieldInventoryValue value, ModelFieldSchemaEntry entry,
                ModelValidationCapability capability, ModelBatchValueSnapshot snapshot,
                ModelDisplayLabel objectLabel, ModelDisplayLabel fieldLabel)
            {
                InventoryValue = value;
                SchemaEntry = entry;
                Capability = capability;
                StableAddress = value.StableAddress;
                Difficulty = value.Difficulty;
                RelativePath = value.ModelRelativePath;
                Section = value.Section;
                ObjectName = value.ObjectName;
                OccurrenceIndex = value.OccurrenceIndex;
                Field = value.Field;
                ColumnIndex = entry.ColumnIndex;
                BaselineText = value.BaselineText;
                CurrentText = value.CurrentText;
                ProposedText = snapshot != null && snapshot.ProposedValue.HasValue
                    ? snapshot.ProposedValue.Value.ToString(CultureInfo.InvariantCulture) : value.CurrentText;
                DraftText = snapshot != null && snapshot.ProposedValue.HasValue
                    ? snapshot.ProposedValue.Value.ToString(CultureInfo.InvariantCulture) : "无";
                ConstraintText = DescribeConstraint(value, capability);
                ReadOnlyReason = value.ReadOnlyReason;
                ObjectLabel = objectLabel;
                FieldLabel = fieldLabel;
                IsAggregate = false;
                IsComplete = true;
                Members = new ReadOnlyCollection<InventoryCellContext>(new List<InventoryCellContext> { this });
                StableAddresses = new ReadOnlyCollection<string>(new List<string> { StableAddress });
                TargetCapabilities = new ReadOnlyCollection<ModelValidationCapability>(capability == null
                    ? new List<ModelValidationCapability>() : new List<ModelValidationCapability> { capability });
            }

            internal InventoryCellContext(ModelValidationCapability capability, ModelBatchValueSnapshot snapshot,
                ModelFieldSchemaEntry entry, ModelDisplayLabel objectLabel, ModelDisplayLabel fieldLabel)
            {
                InventoryValue = null;
                SchemaEntry = entry;
                Capability = capability;
                StableAddress = capability.StableAddress;
                Difficulty = capability.Difficulty;
                RelativePath = capability.ModelRelativePath;
                Section = capability.Section;
                ObjectName = capability.ObjectName;
                OccurrenceIndex = capability.OccurrenceIndex;
                Field = capability.Field;
                ColumnIndex = capability.ColumnIndex;
                BaselineText = capability.BaselineValue.ToString(CultureInfo.InvariantCulture);
                CurrentText = snapshot.CurrentValue.ToString(CultureInfo.InvariantCulture);
                ProposedText = snapshot.ProposedValue.HasValue
                    ? snapshot.ProposedValue.Value.ToString(CultureInfo.InvariantCulture) : CurrentText;
                DraftText = snapshot.ProposedValue.HasValue
                    ? snapshot.ProposedValue.Value.ToString(CultureInfo.InvariantCulture) : "无";
                ConstraintText = DescribeConstraint(snapshot, capability);
                ReadOnlyReason = String.Empty;
                ObjectLabel = objectLabel;
                FieldLabel = fieldLabel;
                IsAggregate = false;
                IsComplete = true;
                Members = new ReadOnlyCollection<InventoryCellContext>(new List<InventoryCellContext> { this });
                StableAddresses = new ReadOnlyCollection<string>(new List<string> { StableAddress });
                TargetCapabilities = new ReadOnlyCollection<ModelValidationCapability>(capability == null
                    ? new List<ModelValidationCapability>() : new List<ModelValidationCapability> { capability });
            }

            internal InventoryCellContext(IList<InventoryCellContext> members, bool isComplete,
                string incompleteReason, string familyPath)
            {
                if (members == null || members.Count == 0) throw new ArgumentException("All 难度聚合单元格至少需要一项。", "members");
                InventoryCellContext first = members[0];
                InventoryValue = null;
                SchemaEntry = first.SchemaEntry;
                Capability = first.Capability;
                IsAggregate = true;
                IsComplete = isComplete;
                Members = new ReadOnlyCollection<InventoryCellContext>(members.OrderBy(item =>
                    DifficultySortIndex(item.Difficulty)).ToList());
                StableAddresses = new ReadOnlyCollection<string>(Members.SelectMany(item => item.StableAddresses)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList());
                TargetCapabilities = new ReadOnlyCollection<ModelValidationCapability>(Members
                    .SelectMany(item => item.TargetCapabilities).GroupBy(item => item.Id, StringComparer.Ordinal)
                    .Select(group => group.First()).ToList());
                StableAddress = first.StableAddress;
                Difficulty = "All";
                RelativePath = familyPath;
                Section = first.Section;
                ObjectName = first.ObjectName;
                OccurrenceIndex = first.OccurrenceIndex;
                Field = first.Field;
                ColumnIndex = first.ColumnIndex;
                BaselineText = MergeText(Members.Select(item => item.BaselineText));
                CurrentText = MergeText(Members.Select(item => item.CurrentText));
                ProposedText = MergeText(Members.Select(item => item.ProposedText));
                string[] drafts = Members.Select(item => item.DraftText).ToArray();
                DraftText = drafts.All(value => value == "无") ? "无" :
                    drafts.All(value => value == drafts[0]) ? drafts[0] :
                    ModelEditorUiCatalog.AllDifficultyMixedDraftText;
                ConstraintText = String.Join(Environment.NewLine, Members.Select(item =>
                    ModelEditorUiCatalog.GetDifficultyName(item.Difficulty) + "：" + item.ConstraintText).ToArray());
                if (!isComplete) ReadOnlyReason = incompleteReason;
                else ReadOnlyReason = String.Join(Environment.NewLine, Members.Where(item => !item.IsWritable)
                    .Select(item => ModelEditorUiCatalog.GetDifficultyName(item.Difficulty) + "：" + item.ReadOnlyReason)
                    .Where(item => !String.IsNullOrWhiteSpace(item)).Distinct().ToArray());
                ObjectLabel = first.ObjectLabel;
                FieldLabel = first.FieldLabel;
            }

            private static string MergeText(IEnumerable<string> values)
            {
                string[] distinct = values.Distinct(StringComparer.Ordinal).ToArray();
                return distinct.Length == 1 ? distinct[0] : ModelEditorUiCatalog.AllDifficultyMixedValueText;
            }

            private static int DifficultySortIndex(string difficulty)
            {
                string canonical = ModelEditorUiCatalog.CanonicalDifficulty(difficulty);
                string[] ordered = { "VeryEasy", "Easy", "Normal", "Hard", "VeryHard" };
                return Array.FindIndex(ordered, item => String.Equals(item, canonical, StringComparison.OrdinalIgnoreCase));
            }

            private static string DescribeConstraint(ModelFieldInventoryValue value,
                ModelValidationCapability capability)
            {
                if (capability == null) return value.ReadOnlyReason;
                if (capability.TrialAvailable)
                    return "可输入：" + capability.CandidateInputConstraint;
                if (capability.HasGeneralBounds)
                    return "可输入范围：" + capability.MinimumValue.ToString(CultureInfo.InvariantCulture) + "～" +
                        capability.MaximumValue.ToString(CultureInfo.InvariantCulture);
                return "可选数值：" + String.Join("、", capability.VerifiedValues.Select(number =>
                    number.ToString(CultureInfo.InvariantCulture)).ToArray());
            }

            private static string DescribeConstraint(ModelBatchValueSnapshot snapshot,
                ModelValidationCapability capability)
            {
                if (snapshot.IsTrialAvailable)
                    return "可输入：" + snapshot.CandidateInputConstraint;
                if (capability.HasGeneralBounds)
                    return "可输入范围：" + capability.MinimumValue.ToString(CultureInfo.InvariantCulture) + "～" +
                        capability.MaximumValue.ToString(CultureInfo.InvariantCulture);
                return "可选数值：" + String.Join("、", capability.VerifiedValues.Select(number =>
                    number.ToString(CultureInfo.InvariantCulture)).ToArray());
            }
        }

        private sealed class InventoryRowContext
        {
            internal readonly string RelativePath;
            internal readonly string Difficulty;
            internal readonly string Section;
            internal readonly string ObjectName;
            internal readonly int OccurrenceIndex;
            internal readonly ModelDisplayLabel ObjectLabel;
            internal readonly string SearchText;

            internal InventoryRowContext(InventoryCellContext first, IEnumerable<InventoryCellContext> cells)
            {
                RelativePath = first.RelativePath;
                Difficulty = first.Difficulty;
                Section = first.Section;
                ObjectName = first.ObjectName;
                OccurrenceIndex = first.OccurrenceIndex;
                ObjectLabel = first.ObjectLabel;
                SearchText = String.Join(" ", cells.SelectMany(cell => new string[]
                {
                    cell.ObjectLabel == null ? cell.ObjectName : cell.ObjectLabel.SearchText,
                    cell.FieldLabel == null ? cell.Field : cell.FieldLabel.SearchText,
                    cell.StableAddress, cell.Section, cell.RelativePath, cell.Difficulty
                }).Where(item => !String.IsNullOrWhiteSpace(item)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            }
        }

        private sealed class QuickToggleRowContext
        {
            internal readonly ModelQuickToggleUiGroup Group;
            internal readonly Button Toggle;
            internal readonly ComboBox Choice;
            internal string SelectedDefinitionId;
            internal string RenderedStateKey;

            internal QuickToggleRowContext(ModelQuickToggleUiGroup group, Button toggle,
                ComboBox choice, string selectedDefinitionId)
            {
                Group = group;
                Toggle = toggle;
                Choice = choice;
                SelectedDefinitionId = selectedDefinitionId;
            }
        }

        private readonly ModelEditBatchService service;
        private readonly ModelQuickToggleService quickToggles;
        private readonly ModelFieldInventoryService inventory;
        private readonly ModelDisplayCatalog displayCatalog;
        private readonly ModelFieldSchema modelSchema;
        private readonly List<ModelFieldSchemaEntry> schemaEntries;
        private readonly Dictionary<string, ModelFieldSchemaEntry> displaySchemaEntries;
        private readonly Dictionary<string, ModelValidationCapability> capabilitiesById;
        private readonly DataGridView fields;
        private readonly TextBox search;
        private readonly System.Windows.Forms.Timer searchTimer;
        private bool searchPending;
        private int searchFilterApplications;
        private int searchFilterThread;
        private int rowsReadGeneration;
        private bool readOnlyOperation;
        private bool rowsRefreshFailed;
        private readonly Dictionary<Control, bool> readOnlyEnabled = new Dictionary<Control, bool>();
        private readonly Dictionary<string, List<DataGridViewCell>> draftCellsByCapability =
            new Dictionary<string, List<DataGridViewCell>>(StringComparer.Ordinal);
        private readonly Dictionary<string, MatrixViewState> matrixViews =
            new Dictionary<string, MatrixViewState>(StringComparer.Ordinal);
        private string renderedMatrixView;
        private readonly TextBox selectedValue;
        private readonly TextBox selectedDetails;
        private readonly TableLayoutPanel detailsPanel;
        private readonly Label detailCaption;
        private readonly Button difficultyDetailsButton;
        private readonly Label selectionSummary;
        private bool detailsExpanded;
        private bool sizingAdvancedArea;
        private readonly TextBox preview;
        private readonly Label status;
        private readonly Label sectionCaption;
        private readonly Button apply;
        private readonly Button export;
        private readonly TableLayoutPanel root;
        private readonly TabControl modes;
        private readonly TableLayoutPanel advancedContent;
        private readonly FlowLayoutPanel filters;
        private readonly FlowLayoutPanel quickToggleList;
        private readonly ComboBox difficultySelector;
        private readonly ComboBox fileSelector;
        private readonly ComboBox sectionSelector;
        private readonly ToolTip filePathToolTip;
        private readonly ToolTip quickToggleToolTip;
        private readonly List<QuickToggleRowContext> quickToggleRows = new List<QuickToggleRowContext>();
        private List<ModelFieldInventoryValue> currentInventory = new List<ModelFieldInventoryValue>();
        private Dictionary<string, ModelBatchValueSnapshot> currentSnapshots =
            new Dictionary<string, ModelBatchValueSnapshot>(StringComparer.Ordinal);
        private Control customActions;
        private Control bulkActionsControl;
        private ModelEditBatchPlan plan;
        private UnifiedPendingChanges unifiedPending;
        private bool customOnly;
        private bool pendingOverlayQueued;
        private string globalQuery = String.Empty;
        private bool globalPendingOnly;
        private bool globalInactiveOnly;
        private Dictionary<string, int> renderedDraft = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly int uiThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
        internal event EventHandler ReviewRequested;
        internal event EventHandler EditStateChanged;
        internal bool HasActiveEdit
        { get { return fields != null && fields.IsCurrentCellInEditMode && fields.IsCurrentCellDirty; } }
        private bool updatingSelectors;
        private bool rebuildingGrid;
        private int matrixContentGeneration;
        private bool matrixSnapshotComplete;
        private bool restoringView;
        private bool customContentLoaded;
        private int renderedModeIndex = -1;
        private string currentDifficultyId = "All";
        private string currentFilePath;
        private string currentFilePurpose;
        private HashSet<string> currentFilePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool currentFileIsAllDifficulty;
        private string currentSection;

        public ModelBatchEditorForm(ModelEditBatchService modelEditBatchService)
            : this(modelEditBatchService, null, 1)
        {
        }

        internal ModelBatchEditorForm(ModelEditBatchService modelEditBatchService, int initialModeIndex)
            : this(modelEditBatchService, null, initialModeIndex)
        {
        }

        internal ModelBatchEditorForm(ModelEditBatchService modelEditBatchService,
            ModelFieldInventoryService modelFieldInventoryService, int initialModeIndex)
            : this(modelEditBatchService, modelFieldInventoryService, initialModeIndex, null, null, null)
        {
        }



        internal ModelBatchEditorForm(ModelEditBatchService modelEditBatchService,
            ModelFieldInventoryService modelFieldInventoryService, int initialModeIndex,
            ModelQuickToggleService quickToggleService,
            ModelDisplayCatalog displayCatalog, ModelFieldSchema schema)
            : this(modelEditBatchService, modelFieldInventoryService, initialModeIndex, quickToggleService,
                displayCatalog, schema, null, null)
        {
        }

        internal ModelBatchEditorForm(ModelEditBatchService modelEditBatchService,
            ModelFieldInventoryService modelFieldInventoryService, int initialModeIndex,
            ModelQuickToggleService quickToggleService, ModelDisplayCatalog displayCatalog, ModelFieldSchema schema,
            Dictionary<string, ModelQuickToggleState> initialStates, ModelRowsSnapshot initialRows)
        {
            if (modelEditBatchService == null) throw new ArgumentNullException("modelEditBatchService");
            service = modelEditBatchService;
            quickToggles = quickToggleService ?? new ModelQuickToggleService(service);
            inventory = modelFieldInventoryService;
            this.displayCatalog = displayCatalog ?? ModelDisplayCatalog.LoadEmbedded();
            modelSchema = schema ?? ModelFieldSchema.LoadEmbedded();
            schemaEntries = modelSchema.Entries.Where(entry => ModelEditorUiCatalog.IsCustomFieldVisible(entry)).ToList();
            displaySchemaEntries = schemaEntries.ToDictionary(entry => entry.StableAddress, StringComparer.OrdinalIgnoreCase);
            capabilitiesById = service.Capabilities.ToDictionary(item => item.Id, StringComparer.Ordinal);
            filePathToolTip = new ToolTip();
            quickToggleToolTip = new ToolTip();
            quickToggleToolTip.AutoPopDelay = 30000;

            SuspendLayout();
            Text = "自定义编辑";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(980, 700);
            Size = new Size(1240, 820);
            Font = EditorVisualTheme.BodyFont();
            BackColor = EditorVisualTheme.PageBack;
            ForeColor = EditorVisualTheme.Text;

            root = new TableLayoutPanel();
            root.SuspendLayout();
            root.Name = "ModelEditorRoot";
            root.Dock = DockStyle.Fill;
            root.Padding = Padding.Empty;
            root.BackColor = EditorVisualTheme.PageBack;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 72));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 28));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            Controls.Add(root);

            modes = new TabControl();
            modes.Name = "ModelModes";
            modes.Dock = DockStyle.Fill;
            root.Controls.Add(modes, 0, 0);
            modes.Selecting += ModelModesSelecting;

            TabPage oneClickMode = new TabPage("预设功能");
            oneClickMode.UseVisualStyleBackColor = false;
            oneClickMode.BackColor = EditorVisualTheme.PageBack;
            modes.TabPages.Add(oneClickMode);
            TableLayoutPanel quickContent = new TableLayoutPanel();
            quickContent.Dock = DockStyle.Fill;
            quickContent.Padding = new Padding(10);
            quickContent.BackColor = EditorVisualTheme.PageBack;
            quickContent.ColumnCount = 1;
            quickContent.RowCount = 2;
            quickContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            quickContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            oneClickMode.Controls.Add(quickContent);
            Label quickNote = new Label();
            quickNote.Dock = DockStyle.Fill;
            quickNote.TextAlign = ContentAlignment.MiddleLeft;
            quickNote.ForeColor = EditorVisualTheme.MutedText;
            quickNote.Text = "按钮颜色提示启闭状态；悬停查看实际状态、档位说明、修改对象与禁用原因。开启后改档立即切换，关闭时改档只选择。";
            quickContent.Controls.Add(quickNote, 0, 0);
            quickToggleList = new FlowLayoutPanel();
            quickToggleList.Name = "QuickToggleList";
            quickToggleList.Dock = DockStyle.Fill;
            quickToggleList.FlowDirection = FlowDirection.LeftToRight;
            quickToggleList.WrapContents = true;
            quickToggleList.AutoScroll = true;
            quickToggleList.Padding = new Padding(3);
            quickToggleList.BackColor = EditorVisualTheme.PageBack;
            quickToggleList.SizeChanged += ResizeQuickToggleRows;
            quickContent.Controls.Add(quickToggleList, 0, 1);
            BuildQuickToggleRows();

            TabPage customMode = new TabPage("自定义修改");
            customMode.UseVisualStyleBackColor = false;
            customMode.BackColor = EditorVisualTheme.PageBack;
            modes.TabPages.Add(customMode);
            modes.SelectedIndex = initialModeIndex < 0 || initialModeIndex >= modes.TabPages.Count ? 1 : initialModeIndex;
            modes.SelectedIndexChanged += ModelModeSelectionChanged;

            advancedContent = new TableLayoutPanel();
            advancedContent.Name = "AdvancedContent";
            advancedContent.Dock = DockStyle.Fill;
            advancedContent.BackColor = EditorVisualTheme.PageBack;
            advancedContent.Margin = Padding.Empty;
            advancedContent.ColumnCount = 1;
            advancedContent.RowCount = 4;
            advancedContent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            advancedContent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            advancedContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            advancedContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
            advancedContent.SizeChanged += ResizeAdvancedFilterArea;
            customMode.Controls.Add(advancedContent);

            filters = new FlowLayoutPanel();
            filters.Name = "AdvancedFilters";
            filters.Dock = DockStyle.Fill;
            filters.WrapContents = true;
            filters.AutoScroll = false;
            filters.AutoSize = true;
            filters.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            filters.BackColor = EditorVisualTheme.PageBack;
            filters.Margin = new Padding(0, 0, 0, 4);

            filters.Controls.Add(CreateCaption("难度"));
            difficultySelector = CreateSelector("DifficultySelector", 92);
            foreach (ModelEditorDifficultyOption option in ModelEditorUiCatalog.Difficulties)
                difficultySelector.Items.Add(option);
            CompactComboBoxLayout.FitToItems(difficultySelector, 84, 108, null);
            difficultySelector.SelectedItem = ModelEditorUiCatalog.Difficulties.Single(item => item.Id == "All");
            filters.Controls.Add(difficultySelector);

            filters.Controls.Add(CreateCaption("数据"));
            fileSelector = CreateSelector("ModelFileSelector", 270);
            filters.Controls.Add(fileSelector);

            sectionCaption = CreateCaption("分类");
            filters.Controls.Add(sectionCaption);
            sectionSelector = CreateSelector("SectionSelector", 145);
            filters.Controls.Add(sectionSelector);

            filters.Controls.Add(CreateCaption("搜索"));
            search = new TextBox();
            searchTimer = new System.Windows.Forms.Timer { Interval = 150 };
            searchTimer.Tick += ApplyPendingSearch;
            search.Name = "AdvancedSearch";
            search.Width = 208;
            search.BorderStyle = BorderStyle.FixedSingle;
            search.BackColor = EditorVisualTheme.CardBack;
            search.ForeColor = EditorVisualTheme.Text;
            search.Margin = new Padding(0, 4, 4, 4);
            search.TextChanged += FilterRows;
            search.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { search.Clear(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Enter) { ApplyPendingSearch(this, EventArgs.Empty); e.SuppressKeyPress = true; }
            };
            filePathToolTip.SetToolTip(search, "搜索对象、字段名称或原始编号；按 Esc 清空。");
            FlowLayoutPanel searchGroup = new FlowLayoutPanel { Name = "FieldSearchGroup", AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            searchGroup.Controls.Add(search);
            Button clearSearch = CreateButton("清空");
            clearSearch.Name = "ClearFieldSearch";
            clearSearch.MinimumSize = new Size(52, 30);
            clearSearch.Padding = new Padding(8, 3, 8, 3);
            clearSearch.Margin = new Padding(0, 0, 0, 0);
            clearSearch.Click += delegate { search.Clear(); search.Focus(); };
            searchGroup.Controls.Add(clearSearch);
            filters.Controls.Add(searchGroup);
            GroupFilterPairs(filters);
            advancedContent.Controls.Add(filters, 0, 0);

            FlowLayoutPanel bulkActions = new FlowLayoutPanel();
            bulkActionsControl = bulkActions;
            bulkActions.Name = "SelectedCellActions";
            bulkActions.Dock = DockStyle.Fill;
            bulkActions.WrapContents = true;
            bulkActions.AutoSize = true;
            bulkActions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            bulkActions.MinimumSize = new Size(0, 34);
            bulkActions.Margin = new Padding(0, 0, 0, 6);
            bulkActions.BackColor = EditorVisualTheme.PageBack;
            bulkActions.FlowDirection = FlowDirection.LeftToRight;
            bulkActions.AutoScroll = false;
            bulkActions.Controls.Add(CreateCaption("选中值"));
            selectedValue = new TextBox();
            selectedValue.Name = "SelectedValue";
            selectedValue.Width = 84;
            selectedValue.BorderStyle = BorderStyle.FixedSingle;
            selectedValue.BackColor = EditorVisualTheme.CardBack;
            selectedValue.ForeColor = EditorVisualTheme.Text;
            selectedValue.Margin = new Padding(0, 4, 8, 4);
            bulkActions.Controls.Add(selectedValue);
            Button setSelected = CreateButton("批量设置");
            setSelected.Name = "SetSelectedFields";
            setSelected.Click += SetSelectedValues;
            bulkActions.Controls.Add(setSelected);
            Button restoreSelected = CreateButton("还原选中值");
            restoreSelected.Name = "RestoreSelectedFields";
            restoreSelected.Click += RestoreSelectedValues;
            bulkActions.Controls.Add(restoreSelected);
            selectionSummary = CreateCaption("蓝色为待执行值 · 灰字为只读");
            selectionSummary.Name = "SelectionSummary";
            selectionSummary.Margin = new Padding(0, 7, 8, 0);
            advancedContent.Controls.Add(bulkActions, 0, 1);

            fields = new DataGridView();
            fields.Name = "AdvancedFields";
            fields.Dock = DockStyle.Fill;
            fields.AllowUserToAddRows = false;
            fields.AllowUserToDeleteRows = false;
            fields.AllowUserToResizeRows = false;
            fields.AutoGenerateColumns = false;
            fields.RowHeadersVisible = false;
            fields.MultiSelect = true;
            fields.SelectionMode = DataGridViewSelectionMode.CellSelect;
            fields.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            fields.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            fields.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
            fields.Margin = new Padding(0, 0, 0, 6);
            fields.Font = Font;
            EditorVisualTheme.StyleGrid(fields);
            fields.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            fields.DefaultCellStyle.Padding = new Padding(8, 2, 8, 2);
            fields.RowTemplate.Height = Math.Max(28, Font.Height + 10);
            fields.ColumnHeadersDefaultCellStyle.Padding = new Padding(7, 5, 7, 5);
            fields.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            fields.ColumnHeadersHeight = Math.Max(34, Font.Height + 14);
            fields.CellValidating += ValidateProposedCell;
            fields.CellEndEdit += CommitProposedCell;
            fields.CurrentCellDirtyStateChanged += NotifyEditStateChanged;
            fields.CellEndEdit += delegate { NotifyEditStateChanged(this, EventArgs.Empty); };
            fields.SelectionChanged += UpdateSelectedFieldDetails;
            fields.CurrentCellChanged += UpdateSelectedFieldDetails;
            advancedContent.Controls.Add(fields, 0, 2);

            detailsPanel = new TableLayoutPanel();
            detailsPanel.Name = "SelectedFieldDetailsPanel";
            detailsPanel.Dock = DockStyle.Fill;
            detailsPanel.BackColor = EditorVisualTheme.CardBack;
            detailsPanel.Padding = new Padding(12, 7, 12, 7);
            detailsPanel.Margin = Padding.Empty;
            detailsPanel.ColumnCount = 1;
            detailsPanel.RowCount = 2;
            detailsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            detailsPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            TableLayoutPanel detailsHeading = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                ColumnCount = 2, RowCount = 1, BackColor = EditorVisualTheme.CardBack };
            detailsHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            detailsHeading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            detailCaption = new Label();
            detailCaption.Text = "字段说明";
            detailCaption.Dock = DockStyle.Fill;
            detailCaption.AutoEllipsis = true;
            detailCaption.Margin = new Padding(0, 0, 12, 0);
            detailCaption.TextAlign = ContentAlignment.MiddleLeft;
            detailCaption.Font = new Font(Font.FontFamily, 10F, FontStyle.Bold, GraphicsUnit.Point);
            detailCaption.ForeColor = EditorVisualTheme.Text;
            detailsHeading.Controls.Add(detailCaption, 0, 0);
            difficultyDetailsButton = CreateButton("各难度详情");
            difficultyDetailsButton.Name = "DifficultyDetails";
            difficultyDetailsButton.MinimumSize = new Size(90, 24);
            difficultyDetailsButton.Padding = new Padding(6, 1, 6, 1);
            difficultyDetailsButton.Margin = Padding.Empty;
            difficultyDetailsButton.Visible = false;
            difficultyDetailsButton.Click += delegate { detailsExpanded = !detailsExpanded; UpdateSelectedFieldDetails(this, EventArgs.Empty); };
            detailsHeading.Controls.Add(difficultyDetailsButton, 1, 0);
            detailsPanel.Controls.Add(detailsHeading, 0, 0);
            selectedDetails = new TextBox();
            selectedDetails.Name = "SelectedFieldDetails";
            selectedDetails.Dock = DockStyle.Fill;
            selectedDetails.Multiline = true;
            selectedDetails.ReadOnly = true;
            selectedDetails.BorderStyle = BorderStyle.None;
            selectedDetails.BackColor = EditorVisualTheme.CardBack;
            selectedDetails.ForeColor = EditorVisualTheme.MutedText;
            selectedDetails.Margin = Padding.Empty;
            selectedDetails.ScrollBars = ScrollBars.None;
            selectedDetails.Text = "选中表格中的数值可查看说明；双击数值进行修改。";
            detailsPanel.Controls.Add(selectedDetails, 0, 1);
            advancedContent.Controls.Add(detailsPanel, 0, 3);

            FlowLayoutPanel actions = new FlowLayoutPanel();
            actions.Name = "CustomActions";
            actions.Dock = DockStyle.Fill;
            actions.FlowDirection = FlowDirection.LeftToRight;
            actions.WrapContents = true;
            actions.AutoSize = true;
            actions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            actions.MinimumSize = new Size(0, 34);
            actions.BackColor = EditorVisualTheme.PageBack;
            actions.Margin = Padding.Empty;
            actions.AutoScroll = false;
            customActions = actions;
            root.Controls.Add(actions, 0, 1);
            Button createPreview = CreateButton("预览修改");
            createPreview.Name = "CreateModelPreview";
            createPreview.Click += CreatePreview;
            actions.Controls.Add(createPreview);
            apply = CreateButton("应用修改");
            apply.Name = "ApplyModelDraft";
            apply.Enabled = false;
            apply.Click += ApplyPlan;
            actions.Controls.Add(apply);
            export = CreateButton("导出数值文件");
            export.Name = "ExportModelDraft";
            ((ModernButton)export).Icon = ModernIcon.Export;
            ((ModernButton)export).Kind = ModernButtonKind.Quiet;
            export.Enabled = false;
            export.Click += ExportPlan;
            actions.Controls.Add(export);
            Button restoreOriginal = CreateButton("预览数值还原");
            restoreOriginal.Name = "RestoreModelPreview";
            restoreOriginal.Click += CreateRestoreOriginalPlan;
            actions.Controls.Add(restoreOriginal);
            Button undo = CreateButton("撤销数值修改");
            ((ModernButton)undo).Kind = ModernButtonKind.Quiet;
            undo.Name = "UndoModelDraft";
            filePathToolTip.SetToolTip(undo, "撤销所有未执行的自定义数值与玩法数值目标；已生效设置不变。");
            undo.Click += UndoDraft;
            actions.Controls.Add(undo);
            Button refresh = CreateButton("读取刷新");
            refresh.Name = "RefreshModelState";
            ((ModernButton)refresh).Icon = ModernIcon.Refresh;
            ((ModernButton)refresh).Kind = ModernButtonKind.Quiet;
            refresh.Click += delegate { if (!UiOperationRunner.IsBusy(this) && TryEndGridEdit()) BeginRefreshRows(); };
            actions.Controls.Add(refresh);
            preview = new TextBox();
            preview.Name = "ModelPreview";
            preview.Dock = DockStyle.Fill;
            preview.Multiline = true;
            preview.ReadOnly = true;
            preview.ScrollBars = ScrollBars.Both;
            preview.WordWrap = false;
            preview.Font = EditorVisualTheme.BodyFont();
            preview.BorderStyle = BorderStyle.FixedSingle;
            preview.BackColor = EditorVisualTheme.CardBack;
            preview.ForeColor = EditorVisualTheme.Text;
            preview.Text = "统一预览、应用和导出包含全部难度与文件的草稿。";
            root.Controls.Add(preview, 0, 2);

            status = new Label();
            status.Name = "ModelStatus";
            status.Dock = DockStyle.Fill;
            status.AutoSize = true;
            status.Padding = new Padding(0, 8, 0, 8);
            status.ForeColor = EditorVisualTheme.MutedText;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Text = "就绪。";
            root.Controls.Add(status, 0, 3);

            difficultySelector.SelectedIndexChanged += DifficultySelectionChanged;
            fileSelector.SelectedIndexChanged += FileSelectionChanged;
            sectionSelector.SelectedIndexChanged += SectionSelectionChanged;
            ResizeAdvancedFilterArea(advancedContent, EventArgs.Empty);
            UpdateModeLayout(modes);
            if (modes.SelectedIndex == 1) InitializeCustomContent(initialRows);
            else if (initialStates != null) DisplayQuickToggleRows(initialStates, null);
            else RefreshQuickToggleRows();
            renderedModeIndex = modes.SelectedIndex;
            root.ResumeLayout(true);
            ResumeLayout(true);
        }

        internal void ConfigureCustomOnly(UnifiedPendingChanges pending)
        {
            if (pending == null) throw new ArgumentNullException("pending");
            if (unifiedPending != null) unifiedPending.Changed -= SharedPendingChanged;
            unifiedPending = pending;
            customOnly = true;
            Text = "自定义编辑";
            MinimumSize = Size.Empty;
            // Keep the old mode index for view-state and offline compatibility, while
            // the numeric table itself becomes the page's sole visible content.
            restoringView = true;
            try { modes.SelectedIndex = 1; } finally { restoringView = false; }
            if (!customContentLoaded) LoadCustomContent();
            if (advancedContent.Parent != root)
            {
                if (advancedContent.Parent != null) advancedContent.Parent.Controls.Remove(advancedContent);
                root.Controls.Remove(modes);
                modes.Visible = false;
                root.Controls.Add(advancedContent, 0, 0);
            }
            foreach (Control control in customActions.Controls)
                if (control.Name == "CreateModelPreview" || control.Name == "ApplyModelDraft" || control.Name == "RestoreModelPreview")
                    control.Visible = false;
            preview.Visible = false;
            if (customActions.Parent != bulkActionsControl)
            {
                root.Controls.Remove(customActions);
                customActions.Dock = DockStyle.None;
                customActions.Margin = Padding.Empty;
                bulkActionsControl.Controls.Add(customActions);
                bulkActionsControl.Controls.Add(selectionSummary);
            }
            UpdateModeLayout(modes);
            renderedDraft = new Dictionary<string, int>(service.DraftValues, StringComparer.Ordinal);
            unifiedPending.Changed += SharedPendingChanged;
            export.Enabled = renderedDraft.Count > 0;
            status.Text = String.Empty;
            status.Visible = false;
            status.TextChanged += delegate { status.Visible = !String.IsNullOrWhiteSpace(status.Text); };
            ResizeAdvancedFilterArea(this, EventArgs.Empty);
            RefreshDraftCells(currentSnapshots.Keys.ToArray());
        }

        private void SharedPendingChanged(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;
            if (System.Threading.Thread.CurrentThread.ManagedThreadId != uiThread)
            {
                if (IsHandleCreated) try { BeginInvoke(new Action(QueueSharedOverlay)); } catch (InvalidOperationException) { }
                return;
            }
            QueueSharedOverlay();
        }

        private void QueueSharedOverlay()
        {
            if (IsDisposed || Disposing) return;
            pendingOverlayQueued = true;
            searchPending = true;
            searchTimer.Stop();
            searchTimer.Start();
        }

        private void RefreshSharedOverlay()
        {
            if (!customOnly || !pendingOverlayQueued) return;
            pendingOverlayQueued = false;
            IDictionary<string, int> current = service.DraftValues;
            string[] changed = renderedDraft.Keys.Concat(current.Keys).Distinct(StringComparer.Ordinal).Where(id =>
            {
                int before, after;
                return !renderedDraft.TryGetValue(id, out before) || !current.TryGetValue(id, out after) || before != after;
            }).ToArray();
            renderedDraft = new Dictionary<string, int>(current, StringComparer.Ordinal);
            if (changed.Length > 0) RefreshDraftCells(changed);
            InvalidatePlan();
        }

        internal void ApplyFeatureFilter(string text, bool onlyPending, bool onlyInactive)
        {
            globalQuery = text == null ? String.Empty : text.Trim();
            globalPendingOnly = onlyPending;
            globalInactiveOnly = onlyInactive;
            FilterRows(this, EventArgs.Empty);
        }

        internal void FocusFeature(string key)
        {
            if (String.IsNullOrEmpty(key) || !key.StartsWith("custom:", StringComparison.Ordinal) || !TryEndGridEdit()) return;
            string section = key.Substring("custom:".Length);
            string purpose = section == "ALL FIGURES" || section == "ALL ENEMIES" ? "单位与人物" : "建筑与住宅";
            PopulateFileChoices(purpose, null);
            PopulateSectionChoices(section);
            RebuildMatrix();
            fields.Focus();
        }

        internal void RefreshForPageActivation()
        {
            if (IsDisposed || UiOperationRunner.IsBusy(this)) return;
            Func<Action> work = PreparePageRefresh();
            UiOperationRunner.RunReadOnly(this, "正在后台读取 Model 页面…", text => status.Text = text,
                work, delegate(Action publish, Exception error)
                {
                    if (error is OperationCanceledException) { status.Text = "已取消读取；当前展示与未应用草稿保留。"; return; }
                    if (error != null) { status.Text = "Model 页面读取失败：" + error.Message; return; }
                    if (publish != null) publish();
                });
        }

        Func<Action> IUiPageRefresh.PreparePageRefresh() { return PreparePageRefresh(); }

        internal Func<Action> PreparePageRefresh()
        {
            if (!TryEndGridEdit()) return () => null;
            int mode = modes.SelectedIndex;
            int request = ++rowsReadGeneration;
            bool hadPlan = plan != null;
            InvalidatePlan();
            if (mode == 1 && !customContentLoaded)
            {
                PopulateFileChoices("建筑与住宅", null);
                PopulateSectionChoices(null);
                customContentLoaded = true;
            }
            ModelRowsComparison comparison = mode == 1 ? CaptureRowsComparison() : null;
            return delegate
            {
                ModelRowsSnapshot rows = null;
                Dictionary<string, ModelQuickToggleState> states = null;
                Exception failure = null;
                if (mode == 1) rows = ReadRowsSnapshot(comparison);
                else
                {
                    try { states = quickToggles.ReadStates().ToDictionary(item => item.Definition.Id, StringComparer.Ordinal); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception error) { failure = error; }
                }
                return delegate
                {
                    if (IsDisposed || request != rowsReadGeneration) return;
                    if (mode == 1) DisplayRowsSnapshot(rows);
                    else DisplayQuickToggleRows(states, failure);
                    if (hadPlan)
                        preview.Text = "页面重新读取后，旧预览计划已撤销；未应用修改与选择项已保留。";
                };
            };
        }

        public void SetReadOnlyOperation(bool active)
        {
            if (active == readOnlyOperation || IsDisposed) return;
            if (active && !TryEndGridEdit())
                throw new InvalidOperationException("当前 Model 输入无效；请修正后再开始读取或执行，输入已保留。");
            readOnlyOperation = active;
            if (active)
            {
                readOnlyEnabled.Clear();
                foreach (Control control in new Control[] { difficultySelector, fileSelector, sectionSelector,
                    bulkActionsControl, customActions, quickToggleList })
                {
                    readOnlyEnabled[control] = control.Enabled;
                }
                foreach (Control control in readOnlyEnabled.Keys) control.Enabled = false;
                fields.ReadOnly = true;
            }
            else
            {
                foreach (KeyValuePair<Control, bool> item in readOnlyEnabled)
                    if (!item.Key.IsDisposed) item.Key.Enabled = item.Value;
                readOnlyEnabled.Clear();
                fields.ReadOnly = rowsRefreshFailed;
                // Completion may have changed the read gate while interaction
                // was still frozen. Never restore the pre-read availability.
                bulkActionsControl.Enabled = !rowsRefreshFailed;
            }
        }

        internal int SelectedModeIndex { get { return modes.SelectedIndex; } }

        internal bool HasReadFailure { get { return rowsRefreshFailed; } }

        internal bool TryDeactivatePage()
        {
            return readOnlyOperation || (!UiOperationRunner.IsBusy(this) && TryEndGridEdit());
        }

        internal void SelectMode(int index)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            if (customOnly && index != 1) return;
            if (index < 0 || index >= modes.TabPages.Count) return;
            if (index != modes.SelectedIndex && !TryEndGridEdit()) return;
            modes.SelectedIndex = index;
            SynchronizeSelectedMode();
        }

        private void ModelModesSelecting(object sender, TabControlCancelEventArgs e)
        {
            if (restoringView) return;
            if (UiOperationRunner.IsBusy(this) || !TryEndGridEdit()) e.Cancel = true;
        }

        private void ModelModeSelectionChanged(object sender, EventArgs e)
        {
            if (restoringView) return;
            SynchronizeSelectedMode();
        }

        private void SynchronizeSelectedMode()
        {
            if (renderedModeIndex == modes.SelectedIndex) return;
            renderedModeIndex = modes.SelectedIndex;
            bool hadPlan = plan != null;
            InvalidatePlan();
            UpdateModeLayout(modes);
            if (renderedModeIndex == 0) BeginQuickRefresh();
            else LoadCustomContent();
            if (hadPlan)
            {
                preview.Text = "Model 页面已切换，旧预览计划已撤销；未应用修改与选择项已保留。";
                status.Text = "Model 页面已切换；旧预览已撤销，待应用修改仍保留。";
            }
        }

        private void LoadCustomContent()
        {
            if (!customContentLoaded)
            {
                PopulateFileChoices("建筑与住宅", null);
                PopulateSectionChoices(null);
                customContentLoaded = true;
            }
            BeginRefreshRows();
        }

        private void InitializeCustomContent(ModelRowsSnapshot initialRows)
        {
            if (!customContentLoaded)
            {
                PopulateFileChoices("建筑与住宅", null);
                PopulateSectionChoices(null);
                customContentLoaded = true;
            }
            if (initialRows == null) RefreshRows();
            else DisplayRowsSnapshot(initialRows);
        }

        private static ComboBox CreateSelector(string name, int width)
        {
            ComboBox combo = new CompactChoiceComboBox();
            combo.Name = name;
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.Width = width;
            combo.Height = 30;
            combo.Margin = new Padding(0, 4, 0, 4);
            combo.Font = EditorVisualTheme.BodyFont();
            CompactComboBoxLayout.BindPopupWidthToControl(combo);
            return combo;
        }

        private static Label CreateCaption(string value)
        {
            Label label = new Label();
            label.Text = value;
            label.AutoSize = true;
            label.Margin = new Padding(0, 7, 8, 0);
            label.ForeColor = EditorVisualTheme.MutedText;
            return label;
        }

        private static Button CreateButton(string value)
        {
            Button button = new ModernButton { Kind = ModernButtonKind.Standard };
            button.Text = value;
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.MinimumSize = new Size(68, 32);
            button.Height = 32;
            button.Padding = new Padding(10, 4, 10, 4);
            button.Margin = new Padding(0, 0, 6, 2);
            return button;
        }

        private static void GroupFilterPairs(FlowLayoutPanel container)
        {
            // Keep each caption with its existing selector as the toolbar wraps.
            // Controls retain their identities and handlers; only their visual parent changes.
            Control[] controls = container.Controls.Cast<Control>().ToArray();
            container.Controls.Clear();
            for (int index = 0; index < controls.Length; index += 2)
            {
                var pair = new FlowLayoutPanel { Name = "FilterPair_" + controls[index + 1].Name,
                    AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
                    Margin = new Padding(0, 0, 12, 2), BackColor = EditorVisualTheme.PageBack };
                pair.Controls.Add(controls[index]);
                pair.Controls.Add(controls[index + 1]);
                container.Controls.Add(pair);
            }
        }

        private void BuildQuickToggleRows()
        {
            ReadOnlyCollection<ModelQuickToggleUiGroup> groups =
                ModelEditorUiCatalog.BuildQuickToggleGroups(quickToggles.Definitions);
            List<Control> cards = new List<Control>();
            foreach (ModelQuickToggleUiGroup group in groups)
            {
                TableLayoutPanel card = new TableLayoutPanel();
                card.Name = "QuickToggleRow_" + MakeControlName(group.Id);
                card.BackColor = EditorVisualTheme.CardBack;
                card.ForeColor = EditorVisualTheme.Text;
                ModelPresetGridLayout.Configure(card, Font, group.HasTiers);

                int tierWidth = group.HasTiers
                    ? CompactComboBoxLayout.MeasureWidth(group.Options.Select(option => option.Text), Font, 76, 148)
                    : 0;
                Label name = new Label();
                name.Name = "QuickToggleName_" + MakeControlName(group.Id);
                name.Dock = DockStyle.Fill;
                name.Text = group.Name;
                name.TextAlign = ContentAlignment.MiddleLeft;
                name.AutoEllipsis = true;
                name.Margin = Padding.Empty;
                name.Padding = new Padding(7, 0, 2, 0);
                name.BackColor = Color.Transparent;
                name.ForeColor = EditorVisualTheme.Text;
                name.AccessibleName = group.Name;
                name.AccessibleDescription = group.Name;
                card.Controls.Add(name, ModelPresetGridLayout.NameColumn, 0);

                Button toggle = new ModernButton { Kind = ModernButtonKind.Segment };
                toggle.Name = "QuickToggleAction_" + MakeControlName(group.Id);
                toggle.Dock = DockStyle.Fill;
                toggle.Text = "开启";
                toggle.Margin = new Padding(3, 4, 3, 4);
                toggle.FlatStyle = FlatStyle.Flat;
                toggle.UseVisualStyleBackColor = false;
                toggle.FlatAppearance.BorderColor = EditorVisualTheme.CardBorder;
                toggle.FlatAppearance.BorderSize = 1;
                toggle.FlatAppearance.MouseOverBackColor = EditorVisualTheme.NoticeBack;
                toggle.BackColor = EditorVisualTheme.DisabledBack;
                toggle.ForeColor = EditorVisualTheme.DisabledText;
                toggle.AccessibleName = group.Name;
                toggle.Click += QuickToggleClicked;
                card.Controls.Add(toggle, ModelPresetGridLayout.ActionColumn, 0);

                ComboBox choice = null;
                if (group.HasTiers)
                {
                    choice = CreateSelector("QuickToggleTier_" + MakeControlName(group.Id), tierWidth);
                    CenteredSelectorLayout.Apply(choice);
                    choice.Font = Font;
                    choice.BackColor = EditorVisualTheme.CardBack;
                    choice.ForeColor = EditorVisualTheme.Text;
                    foreach (ModelQuickToggleUiOption option in group.Options) choice.Items.Add(option);
                    CompactComboBoxLayout.FitToItems(choice, 76, 148, null);
                    choice.SelectedIndex = 0;
                    choice.SelectedIndexChanged += QuickToggleTierChanged;
                    card.Controls.Add(choice, ModelPresetGridLayout.ChoiceColumn, 0);
                }

                QuickToggleRowContext context = new QuickToggleRowContext(group, toggle, choice,
                    group.Options[0].Definition.Id);
                toggle.Tag = context;
                if (choice != null) choice.Tag = context;
                quickToggleRows.Add(context);
                cards.Add(card);
            }
            quickToggleList.Controls.AddRange(cards.ToArray());
            ResizeQuickToggleRows(quickToggleList, EventArgs.Empty);
        }

        private string BuildQuickToggleToolTip(QuickToggleRowContext row,
            ModelQuickToggleState selectedState, IList<ModelQuickToggleState> optionStates,
            string rowStateText, out string visibleToolTip)
        {
            ModelQuickToggleDefinition definition = selectedState.Definition;
            ModelQuickToggleUiOption selectedOption = row.Group.Options.First(option =>
                String.Equals(option.Definition.Id, definition.Id, StringComparison.Ordinal));
            bool isMilitaryMaximum = FigureTargetGroupCatalog.IsMilitaryMaximumPreset(definition.PresetId);
            List<string> stateLines = new List<string>
            {
                "实际状态：" + rowStateText,
                row.Group.HasTiers
                    ? (selectedState.Enabled ? "当前档位：" : "当前选中档位：") + selectedOption.Text
                    : "当前方案：" + row.Group.Name,
                row.Group.HasTiers ? "各档位读取状态：" : "预设读取状态："
            };
            foreach (ModelQuickToggleUiOption option in row.Group.Options)
            {
                ModelQuickToggleState optionState = optionStates.FirstOrDefault(item =>
                    String.Equals(item.Definition.Id, option.Definition.Id, StringComparison.Ordinal));
                if (optionState == null)
                {
                    stateLines.Add("• " + option.Text + "：状态未读取");
                    continue;
                }
                string state = !optionState.Available ? "不可用" : optionState.NeedsScopeUpdate
                    ? "需要更新范围" : optionState.Enabled ? "已开启" : "未开启或存在自定义值";
                stateLines.Add("• " + option.Text + "：" + state);
                if (!String.IsNullOrWhiteSpace(optionState.StatusText))
                    stateLines.Add("  读取说明：" + optionState.StatusText);
                else if (!optionState.Available)
                    stateLines.Add("  禁用原因：服务未提供原因说明。");
            }

            if (!selectedState.Available)
            {
                const string unavailablePrefix = "不可用：";
                string reason = selectedState.StatusText ?? String.Empty;
                reason = reason.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
                if (reason.StartsWith(unavailablePrefix, StringComparison.Ordinal))
                    reason = reason.Substring(unavailablePrefix.Length);
                stateLines.Add("当前选项禁用原因：" + (String.IsNullOrWhiteSpace(reason) ? "服务未提供原因说明。" : reason));
            }

            List<string> lines = new List<string>(stateLines)
            {
                definition.Description,
                "实际修改对象与字段（跨难度相同对象合并）："
            };

            List<ModelValidationCapability> targetCapabilities = quickToggles.GetRecipeTargetIds(definition.Id)
                .Select(id => capabilitiesById[id]).ToList();
            List<IGrouping<string, ModelValidationCapability>> targetRecords = targetCapabilities.GroupBy(
                capability => capability.Section + "|" + capability.ObjectName + "#" +
                    capability.OccurrenceIndex.ToString(CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (IGrouping<string, ModelValidationCapability> record in targetRecords)
            {
                ModelValidationCapability first = record.First();
                string objectName = GetObjectLabel(first).DisplayText;
                string[] fieldsInRecord = record.Select(capability => GetFieldLabel(capability).DisplayText)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                lines.Add("• " + objectName + "：" + String.Join("、", fieldsInRecord));
            }
            if (targetCapabilities.Count == 0)
                lines.Add("当前登记目录没有可写目标字段。");

            List<ModelFieldSchemaEntry> sharedRecords = FigureTargetGroupCatalog.IsMilitaryMaximumPreset(definition.PresetId)
                ? modelSchema.Entries.Where(entry =>
                    String.Equals(entry.FigureGroupId, "player-main", StringComparison.Ordinal) &&
                    String.Equals(entry.RowCategory, "player-main-shared", StringComparison.Ordinal))
                .GroupBy(entry => entry.ObjectName + "#" + entry.OccurrenceIndex.ToString(CultureInfo.InvariantCulture),
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).ToList()
                : new List<ModelFieldSchemaEntry>();
            if (sharedRecords.Count > 0)
            {
                lines.Add("共用记录说明：一条物理 Model 记录可能映射多个兵种，写入这条记录不能按兵种分别设置。现有玩家主力共用记录：");
                foreach (ModelFieldSchemaEntry entry in sharedRecords)
                    lines.Add("• " + displayCatalog.GetObjectLabel(entry).DisplayText);
            }
            string fullDescription = String.Join(Environment.NewLine, lines.ToArray());
            if (isMilitaryMaximum)
            {
                visibleToolTip = fullDescription;
                return fullDescription;
            }

            List<string> summaryLines = new List<string>(stateLines);
            summaryLines.Add(definition.Description);
            summaryLines.Add("实际目标范围：跨难度合并后 " +
                targetRecords.Count.ToString(CultureInfo.InvariantCulture) + " 个对象");
            string[] actualFields = targetCapabilities.Select(capability => GetFieldLabel(capability).DisplayText)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            summaryLines.Add("实际修改字段：" + (actualFields.Length == 0
                ? "当前登记目录没有可写目标字段。"
                : String.Join("、", actualFields)));
            visibleToolTip = String.Join(Environment.NewLine, summaryLines.ToArray());
            return fullDescription;
        }

        private static string MakeControlName(string id)
        {
            return new string((id ?? String.Empty).Select(character =>
                Char.IsLetterOrDigit(character) ? character : '_').ToArray());
        }

        private void ResizeQuickToggleRows(object sender, EventArgs e)
        {
            if (quickToggleList == null) return;
            int marginWidth = quickToggleRows.Count == 0 ? 10 : quickToggleRows[0].Toggle.Parent.Margin.Horizontal;
            int scrollBarWidth = quickToggleList.VerticalScroll.Visible
                ? SystemInformation.VerticalScrollBarWidth : 0;
            int columns = ModelPresetGridLayout.GetColumnCount(quickToggleList.ClientSize.Width, Font,
                quickToggleList.Padding.Horizontal, marginWidth, scrollBarWidth);
            int cardWidth = ModelPresetGridLayout.GetCardWidth(quickToggleList.ClientSize.Width, columns,
                quickToggleList.Padding.Horizontal, marginWidth, scrollBarWidth);
            foreach (Control card in quickToggleList.Controls)
                card.Width = cardWidth;
        }

        private void ResizeAdvancedFilterArea(object sender, EventArgs e)
        {
            if (advancedContent == null || filters == null || sizingAdvancedArea) return;
            sizingAdvancedArea = true;
            try
            {
                int width = Math.Max(280, advancedContent.ClientSize.Width);
                filters.MaximumSize = new Size(width, 0);
                if (bulkActionsControl != null) bulkActionsControl.MaximumSize = new Size(width, 0);
                if (customActions != null) customActions.MaximumSize = new Size(width, 0);
                if (selectedDetails != null)
                {
                    int available = Math.Max(160, width - detailsPanel.Padding.Horizontal);
                    int textHeight = TextRenderer.MeasureText(selectedDetails.Text, selectedDetails.Font,
                        new Size(available, Int32.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 4;
                    int cap = detailsExpanded ? Math.Max(112, Math.Min(240, advancedContent.Height / 2)) : 112;
                    int visibleHeight = Math.Min(Math.Max(selectedDetails.Font.Height * 2 + 8, textHeight), cap);
                    selectedDetails.ScrollBars = textHeight > visibleHeight ? ScrollBars.Vertical : ScrollBars.None;
                    advancedContent.RowStyles[3].Height = visibleHeight + detailsPanel.Padding.Vertical + 26;
                }
            }
            finally { sizingAdvancedArea = false; }
        }

        private void UpdateModeLayout(TabControl modes)
        {
            bool customMode = modes.SelectedIndex == 1;
            if (customOnly)
            {
                root.RowStyles[0].SizeType = SizeType.Percent; root.RowStyles[0].Height = 100;
                root.RowStyles[1].SizeType = SizeType.Absolute; root.RowStyles[1].Height = 0;
                root.RowStyles[2].SizeType = SizeType.Absolute; root.RowStyles[2].Height = 0;
                root.RowStyles[3].SizeType = SizeType.AutoSize; root.RowStyles[3].Height = 0;
                customActions.Visible = true; preview.Visible = false;
                root.PerformLayout();
                return;
            }
            root.RowStyles[0].SizeType = SizeType.Percent;
            root.RowStyles[0].Height = customMode ? 72 : 100;
            root.RowStyles[1].SizeType = SizeType.Absolute;
            root.RowStyles[1].Height = customMode ? 44 : 0;
            root.RowStyles[2].SizeType = SizeType.Percent;
            root.RowStyles[2].Height = customMode ? 28 : 0;
            root.RowStyles[3].SizeType = SizeType.Absolute;
            root.RowStyles[3].Height = 32;
            if (customActions != null) customActions.Visible = customMode;
            if (preview != null) preview.Visible = customMode;
            root.PerformLayout();
        }

        private void DifficultySelectionChanged(object sender, EventArgs e)
        {
            if (updatingSelectors) return;
            if (!TryEndGridEdit())
            {
                RestoreDifficultySelection();
                return;
            }
            ModelEditorDifficultyOption option = difficultySelector.SelectedItem as ModelEditorDifficultyOption;
            if (option == null) return;
            string previousPurpose = currentFilePurpose;
            currentDifficultyId = option.Id;
            PopulateFileChoices(previousPurpose, currentFilePath);
            PopulateSectionChoices(currentSection);
            RebuildMatrix();
        }

        private void FileSelectionChanged(object sender, EventArgs e)
        {
            if (updatingSelectors) return;
            if (!TryEndGridEdit())
            {
                RestoreFileSelection();
                return;
            }
            ModelEditorFileOption option = fileSelector.SelectedItem as ModelEditorFileOption;
            if (option == null) return;
            currentFilePath = option.RelativePath;
            currentFilePurpose = option.Purpose;
            currentFilePaths = new HashSet<string>(option.RelativePaths, StringComparer.OrdinalIgnoreCase);
            currentFileIsAllDifficulty = option.IsAllDifficulty;
            filePathToolTip.SetToolTip(fileSelector, option.ToolTipText);
            PopulateSectionChoices(null);
            RebuildMatrix();
        }

        private void SectionSelectionChanged(object sender, EventArgs e)
        {
            if (updatingSelectors) return;
            if (!TryEndGridEdit())
            {
                RestoreSectionSelection();
                return;
            }
            ModelEditorSectionOption option = sectionSelector.SelectedItem as ModelEditorSectionOption;
            if (option == null) return;
            currentSection = option.Id;
            RebuildMatrix();
        }

        private bool TryEndGridEdit()
        {
            if (fields.IsCurrentCellInEditMode)
            {
                string reason;
                int parsedValue;
                if (!TryValidateCellInput(fields.CurrentCell, fields.CurrentCell.EditedFormattedValue,
                    out parsedValue, out reason))
                {
                    status.Text = reason + "；当前输入未丢弃。";
                    return false;
                }
                if (!fields.EndEdit())
                {
                    status.Text = "当前单元格输入无效；请修正后再切换视图，当前输入未丢弃。";
                    return false;
                }
            }
            return true;
        }

        private void RestoreDifficultySelection()
        {
            updatingSelectors = true;
            try
            {
                difficultySelector.SelectedItem = ModelEditorUiCatalog.Difficulties.FirstOrDefault(item => item.Id == currentDifficultyId);
            }
            finally { updatingSelectors = false; }
        }

        private void RestoreFileSelection()
        {
            updatingSelectors = true;
            try
            {
                fileSelector.SelectedItem = fileSelector.Items.Cast<ModelEditorFileOption>()
                    .FirstOrDefault(item => String.Equals(item.RelativePath, currentFilePath, StringComparison.OrdinalIgnoreCase));
            }
            finally { updatingSelectors = false; }
        }

        private void RestoreSectionSelection()
        {
            updatingSelectors = true;
            try
            {
                sectionSelector.SelectedItem = sectionSelector.Items.Cast<ModelEditorSectionOption>()
                    .FirstOrDefault(item => String.Equals(item.Id, currentSection, StringComparison.OrdinalIgnoreCase));
            }
            finally { updatingSelectors = false; }
        }

        private void PopulateFileChoices(string preferredPurpose, string preferredPath)
        {
            IList<ModelEditorFileOption> options = schemaEntries.Count == 0
                ? BuildCapabilityFileOptions(currentDifficultyId)
                : ModelEditorUiCatalog.BuildFileOptions(schemaEntries, currentDifficultyId);
            updatingSelectors = true;
            try
            {
                fileSelector.Items.Clear();
                foreach (ModelEditorFileOption option in options) fileSelector.Items.Add(option);
                CompactComboBoxLayout.FitToItems(fileSelector, 132, 292, null);
                ModelEditorFileOption selected = options.FirstOrDefault(option =>
                    !String.IsNullOrEmpty(preferredPath) && String.Equals(option.RelativePath, preferredPath,
                        StringComparison.OrdinalIgnoreCase));
                if (selected == null && !String.IsNullOrEmpty(preferredPurpose))
                    selected = options.FirstOrDefault(option => String.Equals(option.Purpose, preferredPurpose,
                        StringComparison.Ordinal));
                if (selected == null) selected = options.FirstOrDefault();
                fileSelector.SelectedItem = selected;
                currentFilePath = selected == null ? String.Empty : selected.RelativePath;
                currentFilePurpose = selected == null ? String.Empty : selected.Purpose;
                currentFilePaths = selected == null
                    ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(selected.RelativePaths, StringComparer.OrdinalIgnoreCase);
                currentFileIsAllDifficulty = selected != null && selected.IsAllDifficulty;
                filePathToolTip.SetToolTip(fileSelector, selected == null ? String.Empty : selected.ToolTipText);
            }
            finally { updatingSelectors = false; }
        }

        private IList<ModelEditorFileOption> BuildCapabilityFileOptions(string difficulty)
        {
            return BuildCapabilityFileOptions(service.Capabilities, displaySchemaEntries, difficulty);
        }

        internal static IList<ModelEditorFileOption> BuildCapabilityFileOptions(
            IEnumerable<ModelValidationCapability> capabilities,
            IDictionary<string, ModelFieldSchemaEntry> schemaEntriesByAddress, string difficulty)
        {
            if (capabilities == null) throw new ArgumentNullException("capabilities");
            List<ModelEditorFileOption> options = new List<ModelEditorFileOption>();
            ModelValidationCapability[] allCapabilities = capabilities.ToArray();
            HashSet<string> hiddenTaxPaths = new HashSet<string>(allCapabilities.Where(capability =>
            {
                if (String.Equals(capability.Section, "TAX", StringComparison.OrdinalIgnoreCase)) return true;
                ModelFieldSchemaEntry entry;
                return schemaEntriesByAddress != null &&
                    schemaEntriesByAddress.TryGetValue(capability.StableAddress, out entry) &&
                    (String.Equals(entry.RowCategory, "shared-tax-rate", StringComparison.OrdinalIgnoreCase) ||
                     String.Equals(entry.RowCategory, "tax-sentiment", StringComparison.OrdinalIgnoreCase));
            })
                .Select(capability => capability.ModelRelativePath), StringComparer.OrdinalIgnoreCase);
            bool allDifficulty = String.Equals(ModelEditorUiCatalog.CanonicalDifficulty(difficulty), "All",
                StringComparison.OrdinalIgnoreCase);
            IEnumerable<ModelValidationCapability> visible = allCapabilities.Where(capability =>
                ModelEditorUiCatalog.IsCustomFieldVisible(capability.Field) &&
                !hiddenTaxPaths.Contains(capability.ModelRelativePath) &&
                (allDifficulty || String.Equals(ModelEditorUiCatalog.CanonicalDifficulty(capability.Difficulty),
                    ModelEditorUiCatalog.CanonicalDifficulty(difficulty), StringComparison.OrdinalIgnoreCase) ||
                 String.Equals(capability.Difficulty, "Shared", StringComparison.OrdinalIgnoreCase)));
            foreach (IGrouping<string, ModelValidationCapability> file in visible.GroupBy(item => allDifficulty &&
                !String.Equals(item.Difficulty, "Shared", StringComparison.OrdinalIgnoreCase)
                    ? ModelEditorUiCatalog.GetDifficultyFamilyPath(item.ModelRelativePath)
                    : item.ModelRelativePath, StringComparer.OrdinalIgnoreCase))
            {
                bool figures = file.Any(item =>
                {
                    if (String.Equals(item.Section, "ALL FIGURES", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(item.Section, "ALL ENEMIES", StringComparison.OrdinalIgnoreCase)) return true;
                    ModelFieldSchemaEntry entry;
                    return schemaEntriesByAddress != null &&
                        schemaEntriesByAddress.TryGetValue(item.StableAddress, out entry) &&
                        !String.IsNullOrEmpty(entry.FigureGroupId);
                });
                string purpose = figures ? "单位与人物" : "建筑与住宅";
                int order = figures ? 1 : 0;
                string[] paths = file.Select(item => item.ModelRelativePath)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                int difficultyCount = file.Select(item => ModelEditorUiCatalog.CanonicalDifficulty(item.Difficulty))
                    .Where(value => !String.Equals(value, "Shared", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count();
                options.Add(new ModelEditorFileOption(purpose, file.Key, order, paths,
                    allDifficulty && order != 2, difficultyCount));
            }
            return options.OrderBy(item => item.Order).ThenBy(item => item.RelativePath,
                StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void PopulateSectionChoices(string preferredSection)
        {
            IEnumerable<string> sectionValues;
            if (inventory != null)
            {
                sectionValues = schemaEntries.Where(entry => IsSelectedFileEntry(entry.ModelRelativePath,
                    entry.Difficulty, entry.Section)).Select(entry => entry.Section);
            }
            else
            {
                sectionValues = service.Capabilities.Where(capability => IsSelectedFileEntry(
                    capability.ModelRelativePath, capability.Difficulty, capability.Section))
                    .Where(capability => ModelEditorUiCatalog.IsCustomFieldVisible(capability.Field))
                    .Select(capability => capability.Section);
            }
            List<string> sections = new List<string>();
            foreach (string value in sectionValues)
                if (!sections.Contains(value, StringComparer.OrdinalIgnoreCase)) sections.Add(value);
            updatingSelectors = true;
            try
            {
                sectionSelector.Items.Clear();
                foreach (string section in sections) sectionSelector.Items.Add(new ModelEditorSectionOption(section));
                CompactComboBoxLayout.FitToItems(sectionSelector, 104, 178, null);
                string selected = sections.FirstOrDefault(value => String.Equals(value, preferredSection,
                    StringComparison.OrdinalIgnoreCase));
                if (selected == null) selected = sections.FirstOrDefault();
                sectionSelector.SelectedItem = sectionSelector.Items.Cast<ModelEditorSectionOption>()
                    .FirstOrDefault(item => String.Equals(item.Id, selected, StringComparison.OrdinalIgnoreCase));
                currentSection = selected ?? String.Empty;
                sectionSelector.Visible = sections.Count > 1;
                sectionCaption.Visible = sections.Count > 1;
            }
            finally { updatingSelectors = false; }
        }

        private bool IsSelectedFileEntry(string path, string difficulty, string section)
        {
            if (!currentFilePaths.Contains(path ?? String.Empty)) return false;
            if (String.Equals(currentFilePurpose, "共享税表", StringComparison.Ordinal)) return true;
            if (currentFileIsAllDifficulty) return true;
            return String.Equals(ModelEditorUiCatalog.CanonicalDifficulty(difficulty),
                ModelEditorUiCatalog.CanonicalDifficulty(currentDifficultyId), StringComparison.OrdinalIgnoreCase);
        }

        private sealed class QuickOperationResult
        {
            internal Dictionary<string, ModelQuickToggleState> States;
            internal Exception ReadError;
            internal string Message;
            internal ModelRowsSnapshot Rows;
        }

        private void QuickToggleTierChanged(object sender, EventArgs e)
        {
            if (updatingSelectors || UiOperationRunner.IsBusy(this)) return;
            ComboBox combo = sender as ComboBox;
            QuickToggleRowContext row = combo == null ? null : combo.Tag as QuickToggleRowContext;
            ModelQuickToggleUiOption selected = combo == null ? null : combo.SelectedItem as ModelQuickToggleUiOption;
            if (row == null || selected == null) return;
            string previousId = row.SelectedDefinitionId;
            row.SelectedDefinitionId = selected.Definition.Id;
            BeginQuickOperation(row.Group, selected.Definition.Id, previousId, true);
        }

        private void QuickToggleClicked(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            Button button = sender as Button;
            QuickToggleRowContext row = button == null ? null : button.Tag as QuickToggleRowContext;
            if (row != null) BeginQuickOperation(row.Group, GetSelectedDefinitionId(row), null, false);
        }

        private static string GetSelectedDefinitionId(QuickToggleRowContext row)
        {
            ModelQuickToggleUiOption selected = row.Choice == null ? null : row.Choice.SelectedItem as ModelQuickToggleUiOption;
            return selected == null ? row.SelectedDefinitionId : selected.Definition.Id;
        }

        private void BeginQuickOperation(ModelQuickToggleUiGroup group, string selectedId,
            string previousId, bool tierChange)
        {
            if (customOnly)
            {
                if (UiOperationRunner.IsBusy(this)) return;
                try
                {
                    ModelQuickToggleState target = unifiedPending.GetModelPresetTargetState(selectedId);
                    unifiedPending.StageModelPreset(selectedId, tierChange || !target.Enabled);
                }
                catch (Exception error) { status.Text = "未能更新待执行目标：" + error.Message; }
                return;
            }
            InvalidatePlan();
            bool refreshMatrix = customContentLoaded;
            UiOperationRunner.Run(this, "正在处理一键功能…", text => status.Text = text,
                delegate
                {
                    var result = new QuickOperationResult();
                    try
                    {
                        var states = quickToggles.ReadStates().ToDictionary(item => item.Definition.Id, StringComparer.Ordinal);
                        var active = group.Options.Select(option => states[option.Definition.Id])
                            .Where(state => state.Available && state.Enabled).ToArray();
                        if (tierChange && (active.Length == 0 || selectedId == previousId))
                        {
                            result.States = states;
                            result.Message = "待开启档位已保留；未写入文件。";
                            return result;
                        }
                        string id = !tierChange && active.Length == 1 ? active[0].Definition.Id : selectedId;
                        bool enable = tierChange || !(active.Length == 1 || states[selectedId].Enabled);
                        result.Message = (enable ? quickToggles.Enable(id) : quickToggles.Disable(id)).Message;
                    }
                    catch (Exception error) { result.Message = "一键事务失败：" + error.Message; }
                    try { result.States = quickToggles.ReadStates().ToDictionary(item => item.Definition.Id, StringComparer.Ordinal); }
                    catch (Exception error) { result.ReadError = error; }
                    if (refreshMatrix) result.Rows = ReadRowsSnapshot();
                    return result;
                },
                delegate(QuickOperationResult result, Exception error)
                {
                    DisplayQuickToggleRows(result == null ? null : result.States,
                        error ?? (result == null ? null : result.ReadError));
                    if (result != null && result.Rows != null) DisplayRowsSnapshot(result.Rows);
                    string operation = error != null ? "一键操作失败：" + error.Message :
                        result == null ? "未取得一键操作结果，请重新读取目录。" : result.Message;
                    status.Text = WithReloadOutcome(operation, result == null ? null : result.Rows,
                        result == null ? null : result.ReadError);
                });
        }

        private static string WithReloadOutcome(string operation, ModelRowsSnapshot rows, Exception stateError)
        {
            Exception error = stateError ?? (rows == null ? null : rows.Error);
            return error == null ? operation : operation + Environment.NewLine +
                "操作后状态重读失败：" + error.Message + "；当前显示可能为旧状态，请重新读取后再操作。";
        }

        private void RefreshQuickToggleRows()
        {
            try { DisplayQuickToggleRows(quickToggles.ReadStates().ToDictionary(item => item.Definition.Id,
                StringComparer.Ordinal), null); }
            catch (Exception error) { DisplayQuickToggleRows(null, error); }
        }

        private void BeginQuickRefresh()
        {
            UiOperationRunner.RunReadOnly(this, "正在读取一键功能状态…", text => status.Text = text,
                () => quickToggles.ReadStates().ToDictionary(item => item.Definition.Id, StringComparer.Ordinal),
                delegate(Dictionary<string, ModelQuickToggleState> states, Exception error)
                {
                    if (error is OperationCanceledException) { status.Text = "已取消读取；当前展示与待选档位保留。"; return; }
                    DisplayQuickToggleRows(states, error);
                    status.Text = error == null ? "已重新读取一键功能状态。" : "读取失败：" + error.Message;
                });
        }

        private void DisplayQuickToggleRows(Dictionary<string, ModelQuickToggleState> states, Exception failure)
        {
            quickToggleList.SuspendLayout();
            try
            {
                if (failure != null) throw failure;
                foreach (QuickToggleRowContext row in quickToggleRows)
                {
                    List<ModelQuickToggleState> optionStates = row.Group.Options.Select(option => states[option.Definition.Id]).ToList();
                    List<ModelQuickToggleState> enabled = optionStates.Where(item => item.Available && item.Enabled).ToList();
                    ModelQuickToggleState selected = optionStates.FirstOrDefault(item =>
                        String.Equals(item.Definition.Id, row.SelectedDefinitionId, StringComparison.Ordinal));
                    if (enabled.Count == 1)
                    {
                        selected = enabled[0];
                        row.SelectedDefinitionId = selected.Definition.Id;
                    }
                    if (selected == null) selected = optionStates.FirstOrDefault();
                    if (row.Choice != null && selected != null && !String.Equals(
                        GetSelectedDefinitionId(row), selected.Definition.Id, StringComparison.Ordinal))
                    {
                        updatingSelectors = true;
                        try { row.Choice.SelectedItem = row.Group.Options.First(option =>
                            option.Definition.Id == selected.Definition.Id); }
                        finally { updatingSelectors = false; }
                    }

                    // Length-prefixed values avoid ambiguity in service-provided status text.
                    string renderKey = String.Join("", new[] { row.SelectedDefinitionId ?? String.Empty }
                        .Concat(optionStates.SelectMany(item => new[] { item.Definition.Id,
                            item.Available.ToString(), item.Enabled.ToString(), item.NeedsScopeUpdate.ToString(),
                            item.StatusText ?? String.Empty }))
                        .Select(value => value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value));
                    if (String.Equals(row.RenderedStateKey, renderKey, StringComparison.Ordinal)) continue;
                    bool available = optionStates.Any(item => item.Available);
                    string text;
                    Color backColor;
                    Color foreColor;
                    if (!available)
                    {
                        text = "不可用";
                        backColor = EditorVisualTheme.DisabledBack;
                        foreColor = EditorVisualTheme.DisabledText;
                    }
                    else if (enabled.Count == 1)
                    {
                        ModelQuickToggleUiOption activeOption = row.Group.Options.First(option =>
                            option.Definition.Id == enabled[0].Definition.Id);
                        text = "已开启" + (row.Group.HasTiers ? " · " + activeOption.Text : String.Empty);
                        backColor = EditorVisualTheme.EnabledBack;
                        foreColor = EditorVisualTheme.EnabledText;
                    }
                    else if (selected != null && selected.NeedsScopeUpdate)
                    {
                        text = selected.StatusText;
                        backColor = EditorVisualTheme.NoticeBack;
                        foreColor = EditorVisualTheme.NoticeText;
                    }
                    else if (enabled.Count > 1 || optionStates.Any(item => item.Available &&
                        item.StatusText.IndexOf("自定义/混合值", StringComparison.Ordinal) >= 0))
                    {
                        text = "自定义/混合值";
                        backColor = EditorVisualTheme.NoticeBack;
                        foreColor = EditorVisualTheme.NoticeText;
                    }
                    else
                    {
                        text = "已关闭（原版值）";
                        backColor = EditorVisualTheme.DisabledBack;
                        foreColor = EditorVisualTheme.DisabledText;
                    }
                    row.Toggle.BackColor = backColor;
                    row.Toggle.ForeColor = foreColor;
                    EditorVisualTheme.StyleAction(row.Toggle, enabled.Count == 1 || (selected != null && selected.Enabled));
                    row.Toggle.Text = selected != null && selected.NeedsScopeUpdate ?
                        ((selected.Definition.PresetId == "military-max-missile-rate-50" ||
                            selected.Definition.PresetId == "military-max-missile-range-32") ? "更新数值" : "更新范围") :
                        enabled.Count == 1 || (selected != null && selected.Enabled) ? "关闭" : "开启";
                    string visibleToolTip;
                    string quickTooltip = BuildQuickToggleToolTip(row, selected, optionStates, text, out visibleToolTip);
                    row.Toggle.AccessibleDescription = quickTooltip;
                    quickToggleToolTip.SetToolTip(row.Toggle, visibleToolTip);
                    Label name = row.Toggle.Parent.Controls.OfType<Label>().First(item => item.Name.StartsWith("QuickToggleName_"));
                    name.AccessibleDescription = quickTooltip;
                    quickToggleToolTip.SetToolTip(name, visibleToolTip);
                    quickToggleToolTip.SetToolTip(row.Toggle.Parent, visibleToolTip);
                    row.Toggle.Enabled = selected != null && (selected.Available || enabled.Count == 1);
                    if (row.Choice != null)
                    {
                        row.Choice.Enabled = available;
                        row.Choice.AccessibleName = row.Group.Name + "档位";
                        row.Choice.AccessibleDescription = quickTooltip;
                        quickToggleToolTip.SetToolTip(row.Choice, visibleToolTip);
                    }
                    row.RenderedStateKey = renderKey;
                }
            }
            catch (Exception error)
            {
                foreach (QuickToggleRowContext row in quickToggleRows)
                {
                    row.RenderedStateKey = null;
                    string errorToolTip = "实际状态：读取失败。\r\n读取失败原因：" + error.Message;
                    quickToggleToolTip.SetToolTip(row.Toggle.Parent, errorToolTip);
                    row.Toggle.BackColor = EditorVisualTheme.DisabledBack;
                    row.Toggle.ForeColor = EditorVisualTheme.DisabledText;
                    EditorVisualTheme.StyleAction(row.Toggle, false);
                    row.Toggle.AccessibleDescription = errorToolTip;
                    quickToggleToolTip.SetToolTip(row.Toggle, errorToolTip);
                    Label name = row.Toggle.Parent.Controls.OfType<Label>().FirstOrDefault(item =>
                        item.Name.StartsWith("QuickToggleName_", StringComparison.Ordinal));
                    if (name != null)
                    {
                        name.AccessibleDescription = errorToolTip;
                        quickToggleToolTip.SetToolTip(name, errorToolTip);
                    }
                    row.Toggle.Enabled = false;
                    if (row.Choice != null)
                    {
                        row.Choice.Enabled = false;
                        row.Choice.AccessibleDescription = errorToolTip;
                        quickToggleToolTip.SetToolTip(row.Choice, errorToolTip);
                    }
                }
            }
            finally { quickToggleList.ResumeLayout(false); }
        }

        private ModelDisplayLabel GetObjectLabel(ModelFieldSchemaEntry entry)
        {
            if (entry != null) return displayCatalog.GetObjectLabel(entry);
            return CreatePendingDisplayLabel("object", String.Empty, String.Empty);
        }

        private ModelDisplayLabel GetFieldLabel(ModelFieldSchemaEntry entry, string section, string field,
            string stableAddress)
        {
            if (entry != null) return displayCatalog.GetFieldLabel(entry);
            string key = (section ?? String.Empty) + "|" + (field ?? String.Empty);
            ModelDisplayLabel label;
            if (displayCatalog.TryGetLabel("field", key, out label) ||
                displayCatalog.TryGetLabel("field", "*|" + (field ?? String.Empty), out label))
                return label.WithSearchAlias(stableAddress);
            return CreatePendingDisplayLabel("field", key, field, stableAddress);
        }

        private ModelDisplayLabel GetObjectLabel(ModelValidationCapability capability)
        {
            ModelFieldSchemaEntry entry;
            if (displaySchemaEntries.TryGetValue(capability.StableAddress, out entry))
                return displayCatalog.GetObjectLabel(entry);
            string key = ModelDisplayCatalog.CreateObjectKey(capability.Section, String.Empty,
                capability.ObjectName, capability.OccurrenceIndex);
            ModelDisplayLabel label;
            if (displayCatalog.TryGetLabel("object", key, out label)) return label.WithSearchAlias(capability.StableAddress);
            if (displayCatalog.TryGetObjectLabel(capability.Section, capability.ObjectName,
                capability.OccurrenceIndex, out label)) return label.WithSearchAlias(capability.StableAddress);
            return CreatePendingDisplayLabel("object", key, capability.ObjectName, capability.StableAddress);
        }

        private ModelDisplayLabel GetFieldLabel(ModelValidationCapability capability)
        {
            ModelFieldSchemaEntry entry;
            if (displaySchemaEntries.TryGetValue(capability.StableAddress, out entry))
                return displayCatalog.GetFieldLabel(entry);
            return GetFieldLabel(null, capability.Section, capability.Field, capability.StableAddress);
        }

        private static ModelDisplayLabel CreatePendingDisplayLabel(string kind, string key,
            string originalId, string stableAddress = null)
        {
            List<string> aliases = String.IsNullOrWhiteSpace(stableAddress)
                ? new List<string>() : new List<string> { stableAddress };
            return new ModelDisplayLabel(kind, key, String.Empty, String.Empty, originalId,
                aliases, "原始标识回退", "pending", "未登记译名时保留原标识并标为待确认。");
        }

        private sealed class MatrixViewState
        {
            internal readonly Dictionary<string, int> Widths = new Dictionary<string, int>(StringComparer.Ordinal);
            internal readonly HashSet<string> Selected = new HashSet<string>(StringComparer.Ordinal);
            internal string Current;
            internal string FirstRow;
            internal int HorizontalOffset;
        }

        private sealed class EditorViewState
        {
            internal int Mode;
            internal string Difficulty, File, Purpose, Section, Query;
            internal string MatrixKey;
            internal MatrixViewState Matrix;
        }

        private static string RowViewKey(DataGridViewRow row)
        {
            InventoryRowContext value = row == null ? null : row.Tag as InventoryRowContext;
            return value == null ? String.Empty : value.RelativePath + "|" + value.Difficulty + "|" +
                value.Section + "|" + value.ObjectName + "#" + value.OccurrenceIndex.ToString(CultureInfo.InvariantCulture);
        }

        private static string CellViewKey(DataGridViewCell cell)
        {
            return cell == null || cell.OwningColumn == null ? null : RowViewKey(cell.OwningRow) + "|" + cell.OwningColumn.Name;
        }

        private string CurrentMatrixViewKey()
        {
            return currentDifficultyId + "|" + currentFilePath + "|" + currentSection;
        }

        private MatrixViewState CaptureMatrixView()
        {
            var view = new MatrixViewState { Current = CellViewKey(fields.CurrentCell), HorizontalOffset = fields.HorizontalScrollingOffset };
            foreach (DataGridViewColumn column in fields.Columns) view.Widths[column.Name] = column.Width;
            foreach (DataGridViewCell cell in fields.SelectedCells) view.Selected.Add(CellViewKey(cell));
            int first = fields.FirstDisplayedScrollingRowIndex;
            if (first >= 0 && first < fields.Rows.Count) view.FirstRow = RowViewKey(fields.Rows[first]);
            return view;
        }

        private void RestoreMatrixView(MatrixViewState view)
        {
            if (view == null) return;
            foreach (DataGridViewColumn column in fields.Columns)
            {
                int width;
                if (view.Widths.TryGetValue(column.Name, out width)) column.Width = Math.Max(column.MinimumWidth, width);
            }
            DataGridViewCell current = null;
            DataGridViewRow first = null;
            foreach (DataGridViewRow row in fields.Rows)
            {
                if (!row.Visible) continue;
                if (RowViewKey(row) == view.FirstRow) first = row;
                foreach (DataGridViewCell cell in row.Cells)
                    if (CellViewKey(cell) == view.Current) current = cell;
            }
            if (current != null) fields.CurrentCell = current;
            fields.ClearSelection();
            foreach (DataGridViewRow row in fields.Rows)
                if (row.Visible)
                    foreach (DataGridViewCell cell in row.Cells)
                        if (view.Selected.Contains(CellViewKey(cell))) cell.Selected = true;
            if (first != null && !first.Frozen) fields.FirstDisplayedScrollingRowIndex = first.Index;
            fields.HorizontalScrollingOffset = Math.Max(0, view.HorizontalOffset);
        }

        internal object CaptureViewState()
        {
            return new EditorViewState { Mode = modes.SelectedIndex, Difficulty = currentDifficultyId,
                File = currentFilePath, Purpose = currentFilePurpose, Section = currentSection,
                Query = search.Text, MatrixKey = renderedMatrixView, Matrix = CaptureMatrixView() };
        }

        internal void RestoreViewState(object state)
        {
            EditorViewState view = state as EditorViewState;
            if (view == null || IsDisposed) return;
            restoringView = true;
            try
            {
                currentDifficultyId = ModelEditorUiCatalog.Difficulties.Any(item => item.Id == view.Difficulty) ? view.Difficulty : "All";
                RestoreDifficultySelection();
                PopulateFileChoices(view.Purpose, view.File);
                PopulateSectionChoices(view.Section);
                modes.SelectedIndex = !customOnly && view.Mode == 0 ? 0 : 1;
                renderedModeIndex = modes.SelectedIndex;
                UpdateModeLayout(modes);
                search.Text = view.Query ?? String.Empty;
                if (view.MatrixKey != null && view.Matrix != null) matrixViews[view.MatrixKey] = view.Matrix;
                // These are only view coordinates. No old draft, input bytes or plan
                // is transferred to a newly inspected service.
                renderedMatrixView = null;
                if (customContentLoaded) RebuildMatrix();
            }
            finally { restoringView = false; }
        }

        internal sealed class ModelRowsSnapshot
        {
            internal Dictionary<string, ModelBatchValueSnapshot> Values;
            internal List<ModelFieldInventoryValue> Inventory;
            internal Exception Error;
            internal ModelRowsComparison ComparedWith;
            internal bool Unchanged;
        }

        internal sealed class ModelRowsComparison
        {
            internal Dictionary<string, ModelBatchValueSnapshot> Values;
            internal List<ModelFieldInventoryValue> Inventory;
            internal string ViewKey;
            internal int Generation;
        }

        private ModelRowsComparison CaptureRowsComparison()
        {
            if (renderedMatrixView == null || !matrixSnapshotComplete) return null;
            // Values are immutable DTOs. Copy the containers before the worker starts:
            // a queued draft overlay may replace entries in currentSnapshots on the UI.
            return new ModelRowsComparison
            {
                Values = new Dictionary<string, ModelBatchValueSnapshot>(currentSnapshots, StringComparer.Ordinal),
                Inventory = new List<ModelFieldInventoryValue>(currentInventory),
                ViewKey = renderedMatrixView,
                Generation = matrixContentGeneration
            };
        }

        private ModelRowsSnapshot ReadRowsSnapshot()
        {
            return ReadInitialRows(service, inventory);
        }

        private ModelRowsSnapshot ReadRowsSnapshot(ModelRowsComparison comparison)
        {
            ModelRowsSnapshot rows = ReadRowsSnapshot();
            rows.ComparedWith = comparison;
            rows.Unchanged = comparison != null && rows.Error == null && SameRowsSnapshot(comparison, rows);
            return rows;
        }

        private static bool SameRowsSnapshot(ModelRowsComparison previous, ModelRowsSnapshot next)
        {
            if (previous.Values.Count != next.Values.Count || previous.Inventory.Count != next.Inventory.Count) return false;
            foreach (KeyValuePair<string, ModelBatchValueSnapshot> pair in previous.Values)
            {
                ModelBatchValueSnapshot right;
                if (!next.Values.TryGetValue(pair.Key, out right)) return false;
                ModelBatchValueSnapshot left = pair.Value;
                if (left.CapabilityId != right.CapabilityId || left.StableAddress != right.StableAddress ||
                    left.Difficulty != right.Difficulty || left.ObjectName != right.ObjectName || left.Field != right.Field ||
                    left.FilePath != right.FilePath || left.BaselineValue != right.BaselineValue ||
                    left.CurrentValue != right.CurrentValue || left.ProposedValue != right.ProposedValue ||
                    left.VerifiedBoundary != right.VerifiedBoundary || left.IsTrialAvailable != right.IsTrialAvailable ||
                    left.CandidateInputConstraint != right.CandidateInputConstraint) return false;
            }
            for (int index = 0; index < previous.Inventory.Count; index++)
            {
                ModelFieldInventoryValue left = previous.Inventory[index], right = next.Inventory[index];
                if (left.CapabilityId != right.CapabilityId || left.StableAddress != right.StableAddress ||
                    left.Difficulty != right.Difficulty || left.ModelRelativePath != right.ModelRelativePath ||
                    left.Section != right.Section || left.ObjectName != right.ObjectName ||
                    left.OccurrenceIndex != right.OccurrenceIndex || left.RowCategory != right.RowCategory ||
                    left.UnitSubtype != right.UnitSubtype || left.FigureGroupId != right.FigureGroupId ||
                    left.FigureGroupDisplayName != right.FigureGroupDisplayName || left.Field != right.Field ||
                    left.BaselineText != right.BaselineText || left.CurrentText != right.CurrentText ||
                    left.VerifiedBoundary != right.VerifiedBoundary || left.TrialAvailable != right.TrialAvailable ||
                    left.CandidateInputConstraint != right.CandidateInputConstraint || left.IsWritable != right.IsWritable ||
                    left.IsCapabilityEligible != right.IsCapabilityEligible || left.ReadOnlyReason != right.ReadOnlyReason)
                    return false;
            }
            return true;
        }

        internal static ModelRowsSnapshot ReadInitialRows(ModelEditBatchService service, ModelFieldInventoryService inventory)
        {
            try
            {
                return new ModelRowsSnapshot
                {
                    Values = service.ReadCurrent().ToDictionary(value => value.CapabilityId, StringComparer.Ordinal),
                    Inventory = inventory == null ? new List<ModelFieldInventoryValue>() : inventory.ReadCurrent().ToList()
                };
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { return new ModelRowsSnapshot { Error = error }; }
        }

        private void DisplayRowsSnapshot(ModelRowsSnapshot snapshot)
        {
            if (snapshot == null || snapshot.Error != null)
            {
                rowsRefreshFailed = true;
                fields.ReadOnly = true;
                bulkActionsControl.Enabled = false;
                InvalidatePlan();
                status.Text = "刷新 Model 矩阵失败：" + (snapshot == null ? "未取得结果。" : snapshot.Error.Message) +
                    "；当前显示为旧状态，请点击“重新读取”。";
                return;
            }
            bool wasReadFailure = rowsRefreshFailed;
            rowsRefreshFailed = false;
            fields.ReadOnly = readOnlyOperation;
            bulkActionsControl.Enabled = !readOnlyOperation;
            ModelRowsComparison comparison = snapshot.ComparedWith;
            if (comparison != null && comparison.Generation != matrixContentGeneration)
            {
                // A queued overlay may run between read and publication. Keep the
                // newly observed disk values, but never replace a newer UI draft.
                foreach (string id in snapshot.Values.Keys.ToArray())
                    snapshot.Values[id] = service.WithCurrentDraft(snapshot.Values[id]);
            }
            currentSnapshots = snapshot.Values;
            currentInventory = snapshot.Inventory;
            if (wasReadFailure) status.Text = "已重新读取当前状态。";
            if (snapshot.Unchanged && comparison != null && matrixSnapshotComplete && comparison.Generation == matrixContentGeneration &&
                String.Equals(comparison.ViewKey, CurrentMatrixViewKey(), StringComparison.Ordinal) &&
                String.Equals(renderedMatrixView, comparison.ViewKey, StringComparison.Ordinal)) return;
            RebuildMatrix();
        }

        private void RefreshRows()
        {
            DisplayRowsSnapshot(ReadRowsSnapshot());
        }

        private void BeginRefreshRows()
        {
            if (IsDisposed || UiOperationRunner.IsBusy(this)) return;
            int request = ++rowsReadGeneration;
            ModelRowsComparison comparison = CaptureRowsComparison();
            UiOperationRunner.RunReadOnly(this, "正在后台读取 Model 矩阵…", text => status.Text = text,
                () => ReadRowsSnapshot(comparison), delegate(ModelRowsSnapshot rows, Exception error)
                {
                    if (IsDisposed || request != rowsReadGeneration) return;
                    if (error is OperationCanceledException) { status.Text = "已取消读取；当前展示与未应用草稿保留。"; return; }
                    if (error != null) { status.Text = "Model 矩阵读取失败：" + error.Message; return; }
                    DisplayRowsSnapshot(rows);
                });
        }

        private void RebuildMatrix()
        {
            matrixContentGeneration++;
            matrixSnapshotComplete = false;
            string viewKey = CurrentMatrixViewKey();
            List<InventoryCellContext> visibleCells = GetCurrentViewCells();
            List<IGrouping<int, InventoryCellContext>> columnGroups = visibleCells.GroupBy(item => item.ColumnIndex)
                .OrderBy(group => group.Key).ToList();
            List<IGrouping<string, InventoryCellContext>> records = visibleCells.GroupBy(
                GetRecordKey, StringComparer.OrdinalIgnoreCase).ToList();
            if (TryRefreshMatrixValues(viewKey, visibleCells, columnGroups, records))
            {
                matrixSnapshotComplete = true;
                return;
            }
            if (renderedMatrixView != null) matrixViews[renderedMatrixView] = CaptureMatrixView();
            MatrixViewState savedView;
            matrixViews.TryGetValue(viewKey, out savedView);
            Dictionary<int, int> columnIndexes = new Dictionary<int, int>();
            rebuildingGrid = true;
            fields.SuspendLayout();
            try
            {
                fields.Rows.Clear();
                fields.Columns.Clear();
                draftCellsByCapability.Clear();
                DataGridViewTextBoxColumn objectColumn = new DataGridViewTextBoxColumn();
                objectColumn.Name = "Object";
                objectColumn.HeaderText = "对象";
                objectColumn.Width = 170;
                objectColumn.MinimumWidth = 110;
                objectColumn.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
                objectColumn.ReadOnly = true;
                objectColumn.SortMode = DataGridViewColumnSortMode.NotSortable;
                objectColumn.Frozen = true;
                fields.Columns.Add(objectColumn);
                foreach (IGrouping<int, InventoryCellContext> group in columnGroups)
                {
                    List<string> names = group.Select(item => GetFieldHeader(item))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    DataGridViewTextBoxColumn column = new DataGridViewTextBoxColumn();
                    column.Name = "FieldColumn_" + group.Key.ToString(CultureInfo.InvariantCulture);
                    column.HeaderText = names.Count == 1 ? names[0] : String.Join(" / ", names.ToArray());
                    column.Width = Math.Max(92, Math.Min(158, TextRenderer.MeasureText(column.HeaderText, fields.Font).Width + 22));
                    column.MinimumWidth = 70;
                    column.ReadOnly = false;
                    column.SortMode = DataGridViewColumnSortMode.NotSortable;
                    column.ToolTipText = String.Join(Environment.NewLine, group.Select(item => item.FieldLabel.DisplayText + "：" +
                        ModelEditorUiCatalog.GetFieldDescription(item.Field)).Distinct().ToArray());
                    int index = fields.Columns.Add(column);
                    columnIndexes.Add(group.Key, index);
                }

                var preparedRows = new List<DataGridViewRow>(records.Count);
                foreach (IGrouping<string, InventoryCellContext> record in records)
                {
                    List<InventoryCellContext> cells = record.ToList();
                    InventoryCellContext first = cells[0];
                    InventoryRowContext rowContext = new InventoryRowContext(first, cells);
                    DataGridViewRow row = new DataGridViewRow();
                    row.CreateCells(fields);
                    foreach (DataGridViewCell cell in row.Cells) cell.ReadOnly = true;
                    row.Tag = rowContext;
                    row.Cells[0].Value = ModelEditorUiCatalog.GetCompactLabel(first.ObjectLabel);
                    row.Cells[0].ToolTipText = first.ObjectLabel.DisplayText + Environment.NewLine + "记录字段地址：" + Environment.NewLine + String.Join(Environment.NewLine,
                        cells.SelectMany(item => item.StableAddresses).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
                    foreach (InventoryCellContext cell in cells)
                    {
                        int columnIndex;
                        if (!columnIndexes.TryGetValue(cell.ColumnIndex, out columnIndex)) continue;
                        DataGridViewCell gridCell = row.Cells[columnIndex];
                        gridCell.Value = cell.ProposedText;
                        gridCell.Tag = cell;
                        gridCell.ReadOnly = !cell.IsWritable;
                        gridCell.Style.ForeColor = cell.IsWritable ? EditorVisualTheme.Text : EditorVisualTheme.MutedText;
                        if (cell.DraftText != "无") gridCell.Style.BackColor = EditorVisualTheme.AccentSoft;
                        gridCell.ToolTipText = DescribeCellToolTip(cell);
                    }
                    preparedRows.Add(row);
                }
                // Attach once so the grid updates its row collection and viewport
                // for the complete matrix, instead of once per object.
                if (preparedRows.Count != 0) fields.Rows.AddRange(preparedRows.ToArray());
                for (int rowIndex = 0; rowIndex < fields.Rows.Count; rowIndex++)
                {
                    // Attaching rows can reset per-cell state. Reapply it to the
                    // actual attached cells before filtering or restoring focus.
                    foreach (DataGridViewCell gridCell in fields.Rows[rowIndex].Cells)
                    {
                        InventoryCellContext cell = gridCell.Tag as InventoryCellContext;
                        gridCell.ReadOnly = cell == null || !cell.IsWritable;
                        if (cell != null)
                            foreach (ModelValidationCapability capability in cell.TargetCapabilities)
                            {
                                List<DataGridViewCell> affected;
                                if (!draftCellsByCapability.TryGetValue(capability.Id, out affected))
                                    draftCellsByCapability.Add(capability.Id, affected = new List<DataGridViewCell>());
                                affected.Add(gridCell);
                            }
                    }
                }
                ApplyRowFilter();
                RestoreMatrixView(savedView);
                renderedMatrixView = viewKey;
                UpdateViewCount(visibleCells);
            }
            finally
            {
                fields.ResumeLayout();
                rebuildingGrid = false;
            }
            UpdateSelectedFieldDetails(this, EventArgs.Empty);
            matrixSnapshotComplete = true;
        }

        // A reread of the same file/section normally changes values, not the matrix.
        // Validate the complete shape before touching any cell; a structural change
        // falls back to the existing rebuild and saved-view restoration.
        private bool TryRefreshMatrixValues(string viewKey, IList<InventoryCellContext> visibleCells,
            IList<IGrouping<int, InventoryCellContext>> columns,
            IList<IGrouping<string, InventoryCellContext>> records)
        {
            if (!String.Equals(renderedMatrixView, viewKey, StringComparison.Ordinal) ||
                fields.Columns.Count != columns.Count + 1 || fields.Rows.Count != records.Count) return false;
            var indexes = new Dictionary<int, int>();
            for (int index = 0; index < columns.Count; index++)
            {
                if (fields.Columns[index + 1].Name != "FieldColumn_" + columns[index].Key.ToString(CultureInfo.InvariantCulture))
                    return false;
                indexes.Add(columns[index].Key, index + 1);
            }
            var replacements = new List<KeyValuePair<DataGridViewCell, InventoryCellContext>>();
            for (int rowIndex = 0; rowIndex < records.Count; rowIndex++)
            {
                DataGridViewRow row = fields.Rows[rowIndex];
                InventoryCellContext first = records[rowIndex].First();
                InventoryRowContext previousRow = row.Tag as InventoryRowContext;
                if (previousRow == null || previousRow.RelativePath != first.RelativePath ||
                    previousRow.Difficulty != first.Difficulty || previousRow.Section != first.Section ||
                    previousRow.ObjectName != first.ObjectName || previousRow.OccurrenceIndex != first.OccurrenceIndex)
                    return false;
                var occupied = new HashSet<int>();
                foreach (InventoryCellContext next in records[rowIndex])
                {
                    int columnIndex = indexes[next.ColumnIndex];
                    if (!occupied.Add(columnIndex)) return false;
                    DataGridViewCell cell = row.Cells[columnIndex];
                    InventoryCellContext previous = cell.Tag as InventoryCellContext;
                    if (previous == null || previous.IsAggregate != next.IsAggregate ||
                        !previous.StableAddresses.SequenceEqual(next.StableAddresses, StringComparer.OrdinalIgnoreCase) ||
                        !previous.TargetCapabilities.Select(item => item.Id).SequenceEqual(
                            next.TargetCapabilities.Select(item => item.Id), StringComparer.Ordinal)) return false;
                    replacements.Add(new KeyValuePair<DataGridViewCell, InventoryCellContext>(cell, next));
                }
                for (int columnIndex = 1; columnIndex < row.Cells.Count; columnIndex++)
                    if (!occupied.Contains(columnIndex) && row.Cells[columnIndex].Tag != null) return false;
            }
            rebuildingGrid = true;
            fields.SuspendLayout();
            try
            {
                foreach (KeyValuePair<DataGridViewCell, InventoryCellContext> pair in replacements)
                    UpdateMatrixCell(pair.Key, pair.Value);
                ApplyRowFilter();
                UpdateViewCount(visibleCells);
            }
            finally { fields.ResumeLayout(false); rebuildingGrid = false; }
            UpdateSelectedFieldDetails(this, EventArgs.Empty);
            return true;
        }

        private static bool SameCellValues(InventoryCellContext previous, InventoryCellContext next)
        {
            if (previous.BaselineText != next.BaselineText || previous.CurrentText != next.CurrentText ||
                previous.ProposedText != next.ProposedText || previous.DraftText != next.DraftText ||
                previous.ConstraintText != next.ConstraintText || previous.ReadOnlyReason != next.ReadOnlyReason ||
                previous.IsComplete != next.IsComplete || previous.IsWritable != next.IsWritable) return false;
            if (!previous.IsAggregate) return true;
            return previous.Members.Count == next.Members.Count && previous.Members.Zip(next.Members,
                (left, right) => SameCellValues(left, right)).All(same => same);
        }

        private static void UpdateMatrixCell(DataGridViewCell gridCell, InventoryCellContext next)
        {
            InventoryCellContext previous = gridCell.Tag as InventoryCellContext;
            bool changed = previous == null || !SameCellValues(previous, next);
            if (changed) gridCell.Tag = next;
            if (!Object.Equals(gridCell.Value, next.ProposedText)) gridCell.Value = next.ProposedText;
            if (gridCell.ReadOnly != !next.IsWritable) gridCell.ReadOnly = !next.IsWritable;
            Color foreground = next.IsWritable ? EditorVisualTheme.Text : EditorVisualTheme.MutedText;
            Color background = next.DraftText == "无" ? Color.Empty : EditorVisualTheme.AccentSoft;
            if (gridCell.Style.ForeColor != foreground) gridCell.Style.ForeColor = foreground;
            if (gridCell.Style.BackColor != background) gridCell.Style.BackColor = background;
            if (changed) gridCell.ToolTipText = DescribeCellToolTip(next);
        }

        private static string DescribeDifficultyValues(InventoryCellContext cell)
        {
            return "各难度的基准值、当前值和草稿值：" + Environment.NewLine + String.Join(Environment.NewLine,
                cell.Members.Select(member => ModelEditorUiCatalog.GetDifficultyName(member.Difficulty) + "：基准 " +
                    member.BaselineText + "，当前 " + member.CurrentText + "，草稿 " + member.DraftText).ToArray());
        }

        private static string DescribeAggregateDifficultyDetails(InventoryCellContext cell)
        {
            if (cell == null || !cell.IsAggregate) return String.Empty;
            string values = DescribeDifficultyValues(cell);
            string synchronization = DescribeAllDifficultySynchronization(cell);
            return String.IsNullOrWhiteSpace(synchronization)
                ? values : values + Environment.NewLine + synchronization;
        }

        private static string DescribeAllDifficultySynchronization(InventoryCellContext cell)
        {
            if (cell == null || !cell.IsAggregate || !cell.IsComplete || !cell.IsWritable ||
                cell.Members.Count != 5 || cell.TargetCapabilities.Count != 5)
                return String.Empty;

            string[] expectedDifficulties = { "VeryEasy", "Easy", "Normal", "Hard", "VeryHard" };
            foreach (string expected in expectedDifficulties)
            {
                if (cell.Members.Count(member => String.Equals(
                    ModelEditorUiCatalog.CanonicalDifficulty(member.Difficulty), expected,
                    StringComparison.OrdinalIgnoreCase)) != 1 ||
                    cell.TargetCapabilities.Count(capability => String.Equals(
                        ModelEditorUiCatalog.CanonicalDifficulty(capability.Difficulty), expected,
                        StringComparison.OrdinalIgnoreCase)) != 1)
                    return String.Empty;
            }
            if (cell.Members.Select(member => member.RelativePath).Distinct(
                StringComparer.OrdinalIgnoreCase).Count() != expectedDifficulties.Length ||
                cell.TargetCapabilities.Select(capability => capability.ModelRelativePath).Distinct(
                StringComparer.OrdinalIgnoreCase).Count() != expectedDifficulties.Length)
                return String.Empty;

            return "全难度：输入数值会同时修改五个难度；点击底部“执行变更”后生效。只查看而不改值，不会产生待执行修改。";
        }

        private string GetRecordKey(InventoryCellContext value)
        {
            string sectionKey = String.Equals(currentFilePurpose, "共享税表", StringComparison.Ordinal) ?
                String.Empty : value.Section;
            string pathKey = currentFileIsAllDifficulty ? currentFilePath : value.RelativePath;
            return pathKey + "|" + sectionKey + "|" + value.ObjectName + "#" +
                value.OccurrenceIndex.ToString(CultureInfo.InvariantCulture);
        }

        private string GetFieldHeader(InventoryCellContext value)
        {
            string label = ModelEditorUiCatalog.GetCompactLabel(value.FieldLabel);
            if (String.Equals(currentFilePurpose, "共享税表", StringComparison.Ordinal) &&
                String.Equals(value.Field, "SENTIMENT", StringComparison.OrdinalIgnoreCase))
                return ModelEditorUiCatalog.GetDifficultyName(value.Difficulty) + "·" + label;
            return label;
        }

        private List<InventoryCellContext> GetCurrentViewCells()
        {
            List<InventoryCellContext> physicalCells = new List<InventoryCellContext>();
            if (inventory != null)
            {
                foreach (ModelFieldInventoryValue value in currentInventory.Where(item =>
                    currentFilePaths.Contains(item.ModelRelativePath) &&
                    (String.Equals(currentFilePurpose, "共享税表", StringComparison.Ordinal) ||
                        String.Equals(item.Section, currentSection, StringComparison.OrdinalIgnoreCase)) &&
                    (currentFileIsAllDifficulty || String.Equals(currentFilePurpose, "共享税表", StringComparison.Ordinal) ||
                        String.Equals(ModelEditorUiCatalog.CanonicalDifficulty(item.Difficulty), currentDifficultyId,
                            StringComparison.OrdinalIgnoreCase))))
                {
                    ModelFieldSchemaEntry entry;
                    if (!displaySchemaEntries.TryGetValue(value.StableAddress, out entry)) continue;
                    ModelValidationCapability capability = null;
                    ModelBatchValueSnapshot snapshot = null;
                    if (!String.IsNullOrEmpty(value.CapabilityId))
                    {
                        capabilitiesById.TryGetValue(value.CapabilityId, out capability);
                        currentSnapshots.TryGetValue(value.CapabilityId, out snapshot);
                    }
                    physicalCells.Add(new InventoryCellContext(value, entry, capability, snapshot,
                        displayCatalog.GetObjectLabel(entry), displayCatalog.GetFieldLabel(entry)));
                }
            }
            else
            {
                foreach (ModelValidationCapability capability in service.Capabilities.Where(item =>
                    ModelEditorUiCatalog.IsCustomFieldVisible(item.Field) &&
                    currentFilePaths.Contains(item.ModelRelativePath) &&
                    (String.Equals(currentFilePurpose, "共享税表", StringComparison.Ordinal) ||
                        String.Equals(item.Section, currentSection, StringComparison.OrdinalIgnoreCase)) &&
                    (currentFileIsAllDifficulty || String.Equals(currentFilePurpose, "共享税表", StringComparison.Ordinal) ||
                        String.Equals(ModelEditorUiCatalog.CanonicalDifficulty(item.Difficulty), currentDifficultyId,
                            StringComparison.OrdinalIgnoreCase))))
                {
                    ModelBatchValueSnapshot snapshot;
                    if (!currentSnapshots.TryGetValue(capability.Id, out snapshot)) continue;
                    ModelFieldSchemaEntry entry;
                    displaySchemaEntries.TryGetValue(capability.StableAddress, out entry);
                    physicalCells.Add(new InventoryCellContext(capability, snapshot, entry,
                        GetObjectLabel(capability), GetFieldLabel(capability)));
                }
            }
            if (!currentFileIsAllDifficulty || String.Equals(currentFilePurpose, "共享税表", StringComparison.Ordinal))
                return physicalCells;

            string[] expectedDifficulties = { "VeryEasy", "Easy", "Normal", "Hard", "VeryHard" };
            List<InventoryCellContext> aggregated = new List<InventoryCellContext>();
            foreach (IGrouping<string, InventoryCellContext> logicalCell in physicalCells.GroupBy(item =>
                item.Section + "|" + item.ObjectName + "#" + item.OccurrenceIndex.ToString(CultureInfo.InvariantCulture) +
                "|" + item.Field + "@" + item.ColumnIndex.ToString(CultureInfo.InvariantCulture),
                StringComparer.OrdinalIgnoreCase))
            {
                List<InventoryCellContext> members = logicalCell.ToList();
                string[] presentDifficulties = members.Select(item =>
                    ModelEditorUiCatalog.CanonicalDifficulty(item.Difficulty)).ToArray();
                bool complete = expectedDifficulties.All(expected => presentDifficulties.Count(item =>
                    String.Equals(item, expected, StringComparison.OrdinalIgnoreCase)) == 1) && members.Count == 5;
                string[] missing = expectedDifficulties.Where(expected => !presentDifficulties.Any(item =>
                    String.Equals(item, expected, StringComparison.OrdinalIgnoreCase))).ToArray();
                string reason = complete ? String.Empty : "对应不完整：" + (missing.Length == 0
                    ? "难度有重复或结构不一致" : "缺少 " + String.Join("、", missing.Select(ModelEditorUiCatalog.GetDifficultyName).ToArray())) + "；不可编辑。";
                aggregated.Add(new InventoryCellContext(members, complete, reason, currentFilePath));
            }
            return aggregated;
        }

        private void UpdateViewCount(IList<InventoryCellContext> cells)
        {
            string sectionName = String.IsNullOrEmpty(currentSection) ? String.Empty :
                new ModelEditorSectionOption(currentSection).Name;
            Text = "Model 数值修改 — " + ModelEditorUiCatalog.GetDifficultyName(currentDifficultyId) +
                " — " + sectionName;
            if (cells.Count == 0) status.Text = "当前文件分类没有可显示的字段。";
        }

        private void FilterRows(object sender, EventArgs e)
        {
            if (fields == null || rebuildingGrid) return;
            searchPending = true;
            searchTimer.Stop();
            searchTimer.Start();
        }

        private void ApplyPendingSearch(object sender, EventArgs e)
        {
            searchTimer.Stop();
            if (IsDisposed || Disposing || !searchPending) return;
            // Never commit, replace or hide a cell while WinForms is still editing it.
            // A later UI tick applies the latest query after EndEdit/cancel completes.
            if (rebuildingGrid || fields.IsCurrentCellInEditMode || (UiOperationRunner.IsBusy(this) && !readOnlyOperation))
            {
                searchTimer.Start();
                return;
            }
            RefreshSharedOverlay();
            ApplyRowFilter();
            UpdateSelectedFieldDetails(this, EventArgs.Empty);
        }

        private bool MatchesRowFilter(DataGridViewRow row, string text)
        {
            InventoryRowContext context = row.Tag as InventoryRowContext;
            string searchable = context == null ? String.Empty : context.SearchText;
            if (text.Length > 0 && searchable.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (globalQuery.Length > 0)
            {
                FeatureNavigationEntry category = context == null ? null : FeatureNavigationCatalog.Find("custom:" + context.Section);
                if (searchable.IndexOf(globalQuery, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (category == null || !category.Matches(globalQuery))) return false;
            }
            IEnumerable<InventoryCellContext> cells = row.Cells.Cast<DataGridViewCell>()
                .Select(cell => cell.Tag as InventoryCellContext).Where(cell => cell != null);
            if (globalPendingOnly && !cells.Any(cell => cell.DraftText != "无")) return false;
            if (globalInactiveOnly && !cells.SelectMany(cell => cell.Members).Any(cell =>
                String.Equals(cell.CurrentText, cell.BaselineText, StringComparison.Ordinal))) return false;
            return true;
        }

        private void ApplyRowFilter()
        {
            if (searchTimer != null) searchTimer.Stop();
            searchPending = false;
            searchFilterApplications++;
            searchFilterThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            string query = search.Text.Trim();
            if (fields.CurrentCell != null)
            {
                if (!MatchesRowFilter(fields.CurrentCell.OwningRow, query)) fields.CurrentCell = null;
            }
            foreach (DataGridViewRow row in fields.Rows)
            {
                bool visible = MatchesRowFilter(row, query);
                if (row.Visible != visible) row.Visible = visible;
                if (!visible && row.Selected) row.Selected = false;
            }
        }

        private static string DescribeCellToolTip(InventoryCellContext cell)
        {
            return ModelEditorUiCatalog.GetFieldDescription(cell.Field) + Environment.NewLine +
                "原版：" + cell.BaselineText + "　当前：" + cell.CurrentText + "　待执行：" + cell.DraftText +
                (cell.IsAggregate ? Environment.NewLine + DescribeAggregateDifficultyDetails(cell) : String.Empty) +
                Environment.NewLine + cell.ConstraintText +
                (String.IsNullOrWhiteSpace(cell.ReadOnlyReason) ? String.Empty : Environment.NewLine + cell.ReadOnlyReason) +
                Environment.NewLine + String.Join(Environment.NewLine, cell.StableAddresses.ToArray());
        }

        private void UpdateSelectedFieldDetails(object sender, EventArgs e)
        {
            if (selectedDetails == null || rebuildingGrid) return;
            InventoryCellContext context = fields.CurrentCell == null ? null : fields.CurrentCell.Tag as InventoryCellContext;
            if (selectionSummary != null)
            {
                int count = fields.SelectedCells.Cast<DataGridViewCell>().Count(cell => cell.Tag != null);
                selectionSummary.Text = (count == 0 ? String.Empty : "已选 " + count + " 项 · ") + "蓝色为待执行值 · 灰字为只读";
            }
            if (context == null)
            {
                detailCaption.Text = "字段说明";
                difficultyDetailsButton.Visible = false;
                selectedDetails.Text = "选中表格中的数值可查看说明；双击数值进行修改。";
                ResizeAdvancedFilterArea(this, EventArgs.Empty);
                return;
            }
            string objectName = ModelEditorUiCatalog.GetCompactLabel(context.ObjectLabel);
            string fieldName = ModelEditorUiCatalog.GetCompactLabel(context.FieldLabel);
            detailCaption.Text = objectName + " · " + fieldName;
            filePathToolTip.SetToolTip(detailCaption, detailCaption.Text);
            difficultyDetailsButton.Visible = context.IsAggregate;
            difficultyDetailsButton.Text = detailsExpanded ? "收起各难度" : "各难度详情";
            bool trial = context.TargetCapabilities.Any(item => item.TrialAvailable);
            string[] constraints = context.Members.Select(item => item.ConstraintText).Distinct().ToArray();
            string constraint = constraints.Length == 1 ? constraints[0] : "各难度的可用范围不同，请查看各难度详情。";
            string permission = !context.IsWritable ? "只读：" + context.ReadOnlyReason :
                trial ? "可试调；游戏效果尚未验证。" : String.Empty;
            selectedDetails.Text = ModelEditorUiCatalog.GetFieldDescription(context.Field) + Environment.NewLine +
                "原版：" + context.BaselineText + "　当前：" + context.CurrentText +
                "　待执行：" + context.DraftText + (context.IsAggregate ? "　（全难度）" : String.Empty) + Environment.NewLine +
                constraint + (String.IsNullOrWhiteSpace(permission) ? String.Empty : "　" + permission) +
                (context.IsAggregate && detailsExpanded ? Environment.NewLine + DescribeAggregateDifficultyDetails(context) +
                    (constraints.Length > 1 ? Environment.NewLine + context.ConstraintText : String.Empty) : String.Empty);
            filePathToolTip.SetToolTip(selectedDetails, DescribeCellToolTip(context));
            selectedDetails.AccessibleDescription = DescribeCellToolTip(context);
            ResizeAdvancedFilterArea(this, EventArgs.Empty);
        }

        internal void SetSelectedValues(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this) || rowsRefreshFailed || !TryEndGridEdit()) return;
            int value;
            if (!Int32.TryParse(selectedValue.Text, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out value))
            {
                status.Text = "请输入有效整数。";
                return;
            }
            DataGridViewCell[] selected = fields.SelectedCells.Cast<DataGridViewCell>().ToArray();
            List<InventoryCellContext> contexts = selected.Select(cell => cell.Tag as InventoryCellContext).ToList();
            if (contexts.Count == 0)
            {
                status.Text = "请先选择一个或多个字段单元格。";
                return;
            }
            if (contexts.Any(context => context == null || !context.IsWritable))
            {
                status.Text = "选择中包含只读或未登记字段；没有修改任何字段。";
                return;
            }
            Dictionary<string, int> values = contexts.SelectMany(context => context.TargetCapabilities)
                .GroupBy(capability => capability.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => value, StringComparer.Ordinal);
            try
            {
                service.SetValues(values);
                InvalidatePlan();
                status.Text = "已将选中的 " + contexts.Count.ToString(CultureInfo.InvariantCulture) + " 项加入待执行修改。";
                RefreshDraftCells(values.Keys);
            }
            catch (Exception error) { status.Text = "草稿未更改：" + error.Message; }
        }

        private void RestoreSelectedValues(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this) || rowsRefreshFailed || !TryEndGridEdit()) return;
            DataGridViewCell[] selected = fields.SelectedCells.Cast<DataGridViewCell>().ToArray();
            List<InventoryCellContext> contexts = selected.Select(cell => cell.Tag as InventoryCellContext).ToList();
            if (contexts.Count == 0)
            {
                status.Text = "请先选择一个或多个字段单元格。";
                return;
            }
            if (contexts.Any(context => context == null || !context.IsWritable))
            {
                status.Text = "选择中包含只读或未登记字段；没有修改任何字段。";
                return;
            }
            Dictionary<string, int> values = contexts.SelectMany(context => context.TargetCapabilities)
                .GroupBy(capability => capability.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().BaselineValue, StringComparer.Ordinal);
            try
            {
                service.SetValues(values);
                InvalidatePlan();
                status.Text = "已将 " + values.Count.ToString(CultureInfo.InvariantCulture) + " 个选中字段的原版值加入待执行修改。";
                RefreshDraftCells(values.Keys);
            }
            catch (Exception error) { status.Text = "无法恢复选中字段：" + error.Message; }
        }

        private void ValidateProposedCell(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (rebuildingGrid) return;
            if (e.RowIndex < 0 || e.ColumnIndex == 0) return;
            DataGridViewCell cell = fields.Rows[e.RowIndex].Cells[e.ColumnIndex];
            InventoryCellContext context = cell.Tag as InventoryCellContext;
            // WinForms also validates when leaving a selected read-only cell.
            // Rejecting that selection traps focus and can cancel window closing,
            // although there is no editable input to validate or commit.
            if (cell.ReadOnly || context == null || !context.IsWritable) return;
            string reason;
            int value;
            if (!TryValidateCellInput(cell, e.FormattedValue, out value, out reason))
            {
                e.Cancel = true;
                status.Text = reason + "；当前输入未丢弃。";
            }
        }

        private void NotifyEditStateChanged(object sender, EventArgs e)
        {
            EventHandler handler = EditStateChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private static bool TryValidateCellInput(DataGridViewCell cell, object formattedValue,
            out int parsedValue, out string reason)
        {
            parsedValue = 0;
            InventoryCellContext context = cell == null ? null : cell.Tag as InventoryCellContext;
            if (context == null || !context.IsWritable)
            {
                reason = "该字段只读，不能输入";
                return false;
            }
            if (!Int32.TryParse(Convert.ToString(formattedValue, CultureInfo.InvariantCulture),
                NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsedValue))
            {
                string formattedText = Convert.ToString(formattedValue, CultureInfo.InvariantCulture);
                if (context.IsAggregate && cell.DataGridView != null &&
                    ModelEditorUiCatalog.IsUntouchedAllDifficultyMixedValue(context.ProposedText,
                        formattedText, cell.DataGridView.IsCurrentCellDirty))
                {
                    reason = String.Empty;
                    return true;
                }
                reason = "待应用值必须是有效整数";
                return false;
            }
            int candidateValue = parsedValue;
            if (context.TargetCapabilities.Count == 0 || context.TargetCapabilities.Any(capability =>
                !capability.IsValueAllowed(candidateValue)))
            {
                reason = "数值超出该字段允许的输入约束";
                return false;
            }
            reason = String.Empty;
            return true;
        }

        private void CommitProposedCell(object sender, DataGridViewCellEventArgs e)
        {
            if (rebuildingGrid || rowsRefreshFailed || readOnlyOperation) return;
            if (e.RowIndex < 0 || e.ColumnIndex == 0) return;
            DataGridViewCell cell = fields.Rows[e.RowIndex].Cells[e.ColumnIndex];
            InventoryCellContext context = cell.Tag as InventoryCellContext;
            int value;
            if (context == null || !context.IsWritable ||
                !TryGetChangedCellValue(context.ProposedText, cell.Value, out value)) return;
            try
            {
                service.SetValues(context.TargetCapabilities.ToDictionary(capability => capability.Id,
                    capability => value, StringComparer.Ordinal));
                InvalidatePlan();
                status.Text = "已加入待执行修改。";
                RefreshDraftCells(context.TargetCapabilities.Select(item => item.Id));
            }
            catch (Exception error)
            {
                status.Text = "待应用值不符合该字段输入约束：" + error.Message;
                RefreshDraftCells(context.TargetCapabilities.Select(item => item.Id));
            }
        }

        // CellEndEdit runs inside the grid's focus/cell transition. Replacing rows
        // here invalidates the cell WinForms is still using during a double click.
        private InventoryCellContext WithCurrentDraft(InventoryCellContext previous)
        {
            if (previous.IsAggregate)
                return new InventoryCellContext(previous.Members.Select(WithCurrentDraft).ToList(),
                    previous.IsComplete, previous.ReadOnlyReason, previous.RelativePath);
            if (previous.Capability == null) return previous;
            ModelBatchValueSnapshot observed;
            if (!currentSnapshots.TryGetValue(previous.Capability.Id, out observed)) return previous;
            return previous.InventoryValue == null
                ? new InventoryCellContext(previous.Capability, observed, previous.SchemaEntry, previous.ObjectLabel, previous.FieldLabel)
                : new InventoryCellContext(previous.InventoryValue, previous.SchemaEntry, previous.Capability,
                    observed, previous.ObjectLabel, previous.FieldLabel);
        }

        // A draft edit changes only the overlay. Keep the last observed disk values,
        // all row/cell objects and the current edit/focus transition intact.
        private void RefreshDraftCells(IEnumerable<string> changedCapabilities)
        {
            matrixContentGeneration++;
            matrixSnapshotComplete = false;
            var affectedCells = new HashSet<DataGridViewCell>();
            foreach (string id in changedCapabilities.Distinct(StringComparer.Ordinal))
            {
                ModelBatchValueSnapshot observed;
                if (currentSnapshots.TryGetValue(id, out observed)) currentSnapshots[id] = service.WithCurrentDraft(observed);
                List<DataGridViewCell> cells;
                if (draftCellsByCapability.TryGetValue(id, out cells))
                    foreach (DataGridViewCell cell in cells) affectedCells.Add(cell);
            }
            rebuildingGrid = true;
            try
            {
                foreach (DataGridViewCell gridCell in affectedCells)
                {
                    InventoryCellContext previous = gridCell.Tag as InventoryCellContext;
                    if (previous == null || gridCell.DataGridView != fields) continue;
                    InventoryCellContext cell = WithCurrentDraft(previous);
                    UpdateMatrixCell(gridCell, cell);
                }
            }
            finally { rebuildingGrid = false; }
            UpdateSelectedFieldDetails(this, EventArgs.Empty);
            matrixSnapshotComplete = true;
        }

        internal static bool TryGetChangedCellValue(string previousText, object currentValue, out int value)
        {
            if (!Int32.TryParse(Convert.ToString(currentValue, CultureInfo.InvariantCulture),
                NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)) return false;
            int previousValue;
            return !Int32.TryParse(previousText, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out previousValue) || previousValue != value;
        }

        private void InvalidatePlan()
        {
            plan = null;
            apply.Enabled = false;
            export.Enabled = customOnly && !readOnlyOperation && service.HasUnappliedDrafts;
        }

        private void CreatePreview(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this) || rowsRefreshFailed || !TryEndGridEdit()) return;
            if (customOnly) { RequestCommonReview(); return; }
            BeginModelPreview(false);
        }

        private void RequestCommonReview()
        {
            EventHandler handler = ReviewRequested;
            if (handler != null) handler(this, EventArgs.Empty);
            else status.Text = "请使用底部“执行变更”。";
        }

        private void BeginModelPreview(bool restore)
        {
            InvalidatePlan();
            UiOperationRunner.RunReadOnly(this, "正在生成 Model 预览…", text => status.Text = text,
                () => restore ? service.CreateRestoreOriginalPlan() : service.CreatePlan(),
                delegate(ModelEditBatchPlan value, Exception error)
                {
                    if (error is OperationCanceledException) { status.Text = "已取消预览；未应用草稿保留，没有写入文件。"; return; }
                    if (error != null) { status.Text = "无法生成预览：" + error.Message; return; }
                    plan = value;
                    int draftCount = plan.Values.Count(item => item.ProposedValue.HasValue);
                    preview.Text = BuildPreview(plan, draftCount) + (restore ? Environment.NewLine + "基准恢复仅生成预览计划。" : String.Empty);
                    apply.Enabled = plan.FileChanges.Count > 0;
                    export.Enabled = (!restore && draftCount > 0) || plan.FileChanges.Count > 0;
                    status.Text = "预览完成：草稿共 " + draftCount.ToString(CultureInfo.InvariantCulture) +
                        " 个字段，涉及 " + plan.FileChanges.Count.ToString(CultureInfo.InvariantCulture) + " 个文件；目标文件未修改。";
                });
        }

        private string BuildPreview(ModelEditBatchPlan editPlan, int draftCount)
        {
            List<string> lines = new List<string>
            {
                "Model 修改预览",
                "共享草稿字段：" + draftCount.ToString(CultureInfo.InvariantCulture),
                "本次变更文件：" + editPlan.FileChanges.Count.ToString(CultureInfo.InvariantCulture)
            };
            foreach (ModelBatchValueSnapshot value in editPlan.Values.Where(item => item.ProposedValue.HasValue))
            {
                ModelFieldSchemaEntry entry;
                displaySchemaEntries.TryGetValue(value.StableAddress, out entry);
                ModelDisplayLabel objectLabel = entry == null ? null : displayCatalog.GetObjectLabel(entry);
                ModelDisplayLabel fieldLabel = entry == null ? null : displayCatalog.GetFieldLabel(entry);
                string objectName = objectLabel == null || String.IsNullOrWhiteSpace(objectLabel.ChineseName)
                    ? value.ObjectName : objectLabel.ChineseName;
                string fieldName = fieldLabel == null || String.IsNullOrWhiteSpace(fieldLabel.ChineseName)
                    ? value.Field : fieldLabel.ChineseName;
                lines.Add("难度：" + ModelEditorUiCatalog.GetDifficultyName(value.Difficulty) +
                    "；对象：" + objectName + "；字段：" + fieldName +
                    "；当前值：" + value.CurrentValue.ToString(CultureInfo.InvariantCulture) +
                    "；草稿值：" + value.ProposedValue.Value.ToString(CultureInfo.InvariantCulture) +
                    "；地址：" + value.StableAddress + "；输入约束：" + DescribeSnapshotConstraint(value));
            }
            foreach (ModelBatchFileChange change in editPlan.FileChanges)
                lines.Add("文件：" + change.RelativePath + Environment.NewLine +
                    "输入指纹：" + change.InputFingerprint + Environment.NewLine +
                    "输出指纹：" + change.OutputFingerprint);
            return String.Join(Environment.NewLine + Environment.NewLine, lines.ToArray());
        }

        private static string DescribeSnapshotConstraint(ModelBatchValueSnapshot value)
        {
            if (value.IsTrialAvailable)
                return "候选约束：" + value.CandidateInputConstraint;
            return "可输入范围：" + value.VerifiedBoundary;
        }

        private sealed class ModelApplyResult
        {
            internal ModelBatchOperationResult Operation;
            internal Exception Error;
            internal ModelRowsSnapshot Rows;
        }

        private void ApplyPlan(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this)) return;
            if (customOnly) { RequestCommonReview(); return; }
            UiOperationRunner.Run(this, "正在应用 Model 修改…", text => status.Text = text,
                delegate
                {
                    var result = new ModelApplyResult();
                    try { result.Operation = service.ApplyPendingPlan(); }
                    catch (Exception error) { result.Error = error; }
                    result.Rows = ReadRowsSnapshot();
                    return result;
                },
                delegate(ModelApplyResult result, Exception error)
                {
                    InvalidatePlan();
                    if (result != null) DisplayRowsSnapshot(result.Rows);
                    Exception failure = error ?? (result == null ? null : result.Error);
                    string operation = failure != null ? "应用失败：" + failure.Message :
                        result == null || result.Operation == null ? "未取得应用结果，请重新读取目录。" : result.Operation.Message;
                    status.Text = WithReloadOutcome(operation, result == null ? null : result.Rows, null);
                });
        }

        private void ExportPlan(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this) || !TryEndGridEdit()) return;
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择游戏目录之外的 Model 导出目录。";
                dialog.ShowNewFolderButton = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string destination = dialog.SelectedPath;
                UiOperationRunner.Run(this, "正在导出 Model 修改…", text => status.Text = text,
                    delegate
                    {
                        // Export retains its independent, out-of-game destination.
                        // The custom-only page prepares this output from the current
                        // shared Model draft without submitting game-directory files.
                        if (customOnly) service.CreatePlan();
                        return service.ExportPendingPlan(destination);
                    },
                    delegate(ModelBatchOperationResult result, Exception error)
                    {
                        if (error != null || (!result.Succeeded && !result.TargetMatchesExpectedState)) InvalidatePlan();
                        status.Text = error == null ? result.Message : "导出失败：" + error.Message;
                    });
            }
        }

        private void CreateRestoreOriginalPlan(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this) || rowsRefreshFailed || !TryEndGridEdit()) return;
            if (customOnly) { status.Text = "全部原版值恢复请使用“恢复与维护”；选中字段还原只加入待执行目标。"; return; }
            BeginModelPreview(true);
        }

        private void UndoDraft(object sender, EventArgs e)
        {
            if (UiOperationRunner.IsBusy(this) || !TryEndGridEdit()) return;
            string[] changed = currentSnapshots.Values.Where(item => item.ProposedValue.HasValue)
                .Select(item => item.CapabilityId).ToArray();
            service.DiscardDraft();
            InvalidatePlan();
            preview.Text = "全部草稿已撤销；目标文件未修改。";
            status.Text = "已撤销所有待执行的数值修改。";
            RefreshDraftCells(changed);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                rowsReadGeneration++;
                if (unifiedPending != null) unifiedPending.Changed -= SharedPendingChanged;
                if (customOnly && modes.Parent == null) modes.Dispose();
                searchPending = false;
                if (searchTimer != null)
                {
                    searchTimer.Stop();
                    searchTimer.Tick -= ApplyPendingSearch;
                    searchTimer.Dispose();
                }
                if (filePathToolTip != null) filePathToolTip.Dispose();
                if (quickToggleToolTip != null) quickToggleToolTip.Dispose();
            }
            base.Dispose(disposing);
        }


    }
}
