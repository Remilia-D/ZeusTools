using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal sealed class GameplayAdjustmentViewState
    {
        internal string Query;
        internal bool PendingOnly;
        internal bool DisabledOnly;
        internal string[] Expanded;
        internal string[] CollapsedMatches;
        internal int ScrollPosition;
    }

    /// <summary>Player-oriented Model presets and EXE features sharing one pending target.</summary>
    internal sealed class GameplayAdjustmentPage : UserControl, IUiOperationHost,
        IUiReadOnlyOperationView, IUiPageRefresh
    {
        private sealed class Snapshot
        {
            internal ModelQuickToggleService Quick;
            internal ExecutablePatchInspection Executable;
            internal Dictionary<string, ModelQuickToggleState> ModelStates;
            internal Dictionary<string, ModelQuickToggleState> ModelTargets;
            internal IDictionary<string, int> ModelDraft;
            internal Dictionary<string, ModelQuickToggleUiGroup> ModelGroups;
            internal Dictionary<string, string[]> ModelTargetFields;
            internal ModelEditBatchService ModelService;
            internal Dictionary<string, ModelValidationCapability[]> WalkerRestoreTargets;
            internal Dictionary<string, int> WalkerValues;
            internal Exception ModelError;
            internal Exception ExecutableError;
        }

        private sealed class FeatureRow
        {
            internal FeatureNavigationEntry Entry;
            internal ExecutableFeatureUiDefinition Executable;
            internal ModelQuickToggleUiGroup Model;
            internal Panel Card;
            internal Panel Children;
            internal readonly List<FeatureRow> ChildRows = new List<FeatureRow>();
            internal bool ChildrenExpanded;
            internal bool ChildrenVisible;
            internal Label Name;
            internal Label Description;
            internal Label Notice;
            internal Label State;
            internal FlowLayoutPanel Actions;
            internal CheckBox Target;
            internal TargetToggleButtons Toggle;
            internal Button RestoreSpeed;
            internal bool ShowRestoreSpeed;
            internal Button UpgradePause;
            internal bool ShowUpgradePause;
            internal bool Visible;
            internal Button Expand;
            internal ComboBox Choice;
            internal bool ActualEnabled;
            internal bool ActualDisabled;
            internal bool Pending;
            internal bool TargetEnabled;
            internal bool TargetDisabled;
            internal bool Available;
            internal bool HasChildren;
            internal string SelectedOptionId;
            internal string CurrentText;
            internal string TargetText;
            internal string Presentation;
        }

        private readonly ZeusApplicationService application;
        private readonly UnifiedPendingChanges pending;
        private readonly int ownerThread;
        private readonly Panel features;
        private readonly Panel featureCanvas;
        private readonly Label status;
        private readonly Label empty;
        private readonly Button exportExecutable;
        internal event Action ExportExecutableRequested;
        private readonly Dictionary<string, FeatureRow> rows = new Dictionary<string, FeatureRow>(StringComparer.Ordinal);
        private readonly List<FeatureRow> orderedRows = new List<FeatureRow>();
        private readonly List<FeatureRow> parentRows = new List<FeatureRow>();
        private readonly Dictionary<string, Label> groupHeadings = new Dictionary<string, Label>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<FeatureRow>> groupedParents = new Dictionary<string, List<FeatureRow>>(StringComparer.Ordinal);
        private readonly HashSet<string> collapsedMatches = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> expanded = new HashSet<string>(StringComparer.Ordinal);
        private Snapshot snapshot;
        private string query = String.Empty;
        private bool pendingOnly;
        private bool disabledOnly;
        private bool updating;
        private bool layingOut;
        private bool scrollLayoutQueued;
        private bool readOnlyOperation;
        private bool renderQueued;
        private bool rowLayoutDirty;
        private bool showingEmpty = true;
        private int readGeneration;
        private int layoutGeneration;
        private int appliedLayoutGeneration = -1;
        private int appliedLayoutWidth = -1;
        private readonly System.Windows.Forms.Timer materializeTimer;
        private bool pageActive = true;
        private bool filterQueued;
        private long renderedRevision = -1;
        private Snapshot renderedSnapshot;

        public IModelFileOperations OperationFiles { get { return application.OperationFiles; } }

        internal static Func<Control> Prepare(ZeusApplicationService application)
        {
            if (application == null) throw new ArgumentNullException("application");
            Snapshot initial = ReadSnapshot(application);
            return () => new GameplayAdjustmentPage(application, initial);
        }

        private static Snapshot ReadSnapshot(ZeusApplicationService app)
        {
            var value = new Snapshot();
            try
            {
                value.Executable = app.CreateExecutableEditor(app.LoadExecutablePatchCatalog()).Inspect();
                app.PendingChanges.ObserveExecutable(value.Executable);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { value.ExecutableError = error; }
            try
            {
                var capabilities = app.LoadModelCapabilities();
                var schema = app.LoadModelFieldSchema();
                value.Quick = app.CreateModelQuickToggleService(capabilities, schema);
                value.ModelStates = value.Quick.ReadStates().ToDictionary(item => item.Definition.Id, StringComparer.Ordinal);
                value.ModelService = app.CreateModelBatchEditor(capabilities, schema);
                value.ModelDraft = value.ModelService.DraftValues;
                value.ModelTargets = value.ModelDraft.Count == 0 ? value.ModelStates :
                    value.Quick.ReadCachedStates(true).ToDictionary(item => item.Definition.Id, StringComparer.Ordinal);
                value.ModelGroups = GameplayModelPresetCatalog.BuildGroups(value.Quick.Definitions)
                    .ToDictionary(item => "model:" + item.Id, StringComparer.Ordinal);
                value.ModelTargetFields = new Dictionary<string, string[]>(StringComparer.Ordinal);
                foreach (var group in value.ModelGroups)
                {
                    var fields = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string id in group.Value.Options.SelectMany(option => GameplayModelPresetCatalog.DefinitionIds(option.Definition.Id)))
                    {
                        // Unavailable recipes still have readable UI states; they
                        // must not make the complete page snapshot unavailable.
                        ModelQuickToggleState state;
                        if (value.ModelStates.TryGetValue(id, out state) && state.Available)
                            fields.UnionWith(value.Quick.GetPendingTargets(id, false).Keys);
                    }
                    value.ModelTargetFields.Add(group.Key, fields.ToArray());
                }
                value.WalkerRestoreTargets = WalkerSpeedPatchCatalog.Options.ToDictionary(option => option.Id,
                    option => WalkerSpeedModelRestore.Targets(capabilities, new[] { option.Id }).ToArray(), StringComparer.Ordinal);
                value.WalkerRestoreTargets.Add(WalkerSpeedPatchCatalog.Id,
                    value.WalkerRestoreTargets.Values.SelectMany(items => items).ToArray());
                value.WalkerValues = new Dictionary<string, int>(value.ModelService.ObservedValues, StringComparer.Ordinal);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { value.ModelError = error; }
            return value;
        }

        private GameplayAdjustmentPage(ZeusApplicationService app, Snapshot initial)
        {
            application = app;
            pending = app.PendingChanges;
            ownerThread = Thread.CurrentThread.ManagedThreadId;
            snapshot = initial;
            Name = "GameplayAdjustmentPage";
            Dock = DockStyle.Fill;
            BackColor = EditorVisualTheme.PageBack;
            Font = EditorVisualTheme.BodyFont();
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                Padding = Padding.Empty, BackColor = EditorVisualTheme.PageBack };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            features = new Panel { Name = "GameplayFeatures", Dock = DockStyle.Fill, AutoScroll = true,
                BackColor = EditorVisualTheme.PageBack, Margin = Padding.Empty };
            featureCanvas = new Panel { Name = "GameplayFeatureCanvas", BackColor = EditorVisualTheme.PageBack,
                Location = Point.Empty, Margin = Padding.Empty };
            features.Controls.Add(featureCanvas);
            featureCanvas.SizeChanged += delegate { QueueScrollLayout(); };
            features.SizeChanged += delegate { LayoutRows(); };
            layout.Controls.Add(features, 0, 0);
            status = NewLabel(String.Empty, EditorVisualTheme.MutedText);
            status.Name = "GameplayStatus";
            status.AutoSize = true;
            status.Dock = DockStyle.Fill;
            status.Padding = new Padding(0, 8, 12, 8);
            var footer = new TableLayoutPanel { Name = "GameplayFooter", Dock = DockStyle.Fill, AutoSize = true,
                ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 6, 0, 0), BackColor = EditorVisualTheme.PageBack };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.Controls.Add(status, 0, 0);
            exportExecutable = NewButton("导出 EXE…");
            exportExecutable.Name = "ExportGameplayExecutable";
            ((ModernButton)exportExecutable).Icon = ModernIcon.Export;
            ((ModernButton)exportExecutable).Kind = ModernButtonKind.Quiet;
            exportExecutable.Click += delegate
            {
                if (readOnlyOperation || UiOperationRunner.IsBusy(this)) return;
                Action requested = ExportExecutableRequested;
                if (requested != null) requested();
                else status.Text = "导出独立 EXE 文件，不写入游戏目录。";
            };
            footer.Controls.Add(exportExecutable, 1, 0);
            layout.Controls.Add(footer, 0, 1);
            empty = NewLabel("没有符合筛选的功能。", EditorVisualTheme.MutedText);
            empty.AutoSize = true;
            empty.Margin = new Padding(12);
            materializeTimer = new System.Windows.Forms.Timer { Interval = 15 };
            materializeTimer.Tick += delegate { MaterializeNextBatch(); };
            BuildRows();
            foreach (FeatureRow row in parentRows.Take(8)) EnsureRowControls(row);
            featureCanvas.Controls.Add(empty);
            pending.Changed += PendingChanged;
            RenderStates();
            materializeTimer.Start();
        }

        private static Button NewButton(string text)
        {
            var button = new ModernButton { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Kind = ModernButtonKind.Standard, MinimumSize = new Size(72, 34),
                Margin = new Padding(0, 0, 6, 0), Padding = new Padding(12, 5, 12, 5) };
            EditorVisualTheme.StyleAction(button, false);
            return button;
        }

        private static Label NewLabel(string text, Color color)
        {
            return new Label { Text = text ?? String.Empty, ForeColor = color, AutoSize = false,
                UseMnemonic = false, Margin = Padding.Empty, BackColor = Color.Transparent };
        }

        private void BuildRows()
        {
            var groups = snapshot.ModelGroups ?? new Dictionary<string, ModelQuickToggleUiGroup>();
            var children = FeatureNavigationCatalog.Entries.Where(item => item.PageId == "Exe" && item.ParentKey.Length > 0)
                .ToLookup(item => item.ParentKey, StringComparer.Ordinal);
            foreach (string group in FeatureNavigationCatalog.GameplayGroups)
            {
                var heading = NewLabel(group, EditorVisualTheme.Text);
                heading.Name = "GameplayGroupHeading_" + group;
                heading.Font = new Font(Font.FontFamily, Font.Size + 1F, FontStyle.Bold, GraphicsUnit.Point);
                groupHeadings.Add(group, heading);
                groupedParents.Add(group, new List<FeatureRow>());
                featureCanvas.Controls.Add(heading);
                foreach (FeatureNavigationEntry entry in FeatureNavigationCatalog.GameplayParents(group))
                {
                    AddRow(entry, groups, children[entry.StableKey].Any());
                    groupedParents[group].Add(rows[entry.StableKey]);
                    foreach (FeatureNavigationEntry child in children[entry.StableKey]) AddRow(child, groups, false);
                }
            }
        }

        private void AddRow(FeatureNavigationEntry entry, IDictionary<string, ModelQuickToggleUiGroup> modelGroups, bool hasChildren)
        {
            var row = new FeatureRow { Entry = entry, HasChildren = hasChildren };
            if (entry.Kind == "Executable") row.Executable = ExecutableFeatureUiPresentation.Find(entry.StableKey);
            else modelGroups.TryGetValue(entry.StableKey, out row.Model);
            rows.Add(entry.StableKey, row);
            orderedRows.Add(row);
            if (entry.ParentKey.Length > 0) rows[entry.ParentKey].ChildRows.Add(row);
            else parentRows.Add(row);
        }

        private void MaterializeNextBatch()
        {
            if (IsDisposed || Disposing || !pageActive) { materializeTimer.Stop(); return; }
            if (readOnlyOperation) return;
            FeatureRow[] next = parentRows.Where(row => row.Visible && row.Card == null).Take(4).ToArray();
            if (next.Length == 0) { materializeTimer.Stop(); return; }
            foreach (FeatureRow row in next) EnsureRowControls(row);
            FilterRows();
        }

        internal void SetPageActive(bool active)
        {
            if (pageActive == active) return;
            pageActive = active;
            if (!active) { materializeTimer.Stop(); return; }
            if (renderQueued && (FindForm() == null || !UiOperationRunner.IsBusy(this))) RenderStates();
            if (filterQueued) FilterRows();
            materializeTimer.Start();
        }

        // State/filtering exists for every catalog entry. Folded children allocate
        // their native controls only when first revealed, then retain them for reuse.
        private void EnsureRowControls(FeatureRow row)
        {
            if (row.Card != null) return;
            FeatureNavigationEntry entry = row.Entry;
            bool child = entry.ParentKey.Length > 0;
            row.Card = new ModernSurface { Name = "GameplayRow_" + entry.StableKey,
                FillColor = child ? EditorVisualTheme.PageBack : EditorVisualTheme.CardBack,
                BorderColor = child ? EditorVisualTheme.PageBack : EditorVisualTheme.CardBorder,
                BackColor = child ? EditorVisualTheme.PageBack : EditorVisualTheme.CardBack,
                CornerRadius = child ? 4 : 8, Margin = Padding.Empty, TabStop = false };
            row.Name = NewLabel(entry.DisplayName, EditorVisualTheme.Text);
            row.Name.Font = new Font(Font.FontFamily, Font.Size + (child ? 0 : 0.5F), child ? FontStyle.Regular : FontStyle.Bold, GraphicsUnit.Point);
            row.Description = NewLabel(child ? String.Empty : entry.Description, EditorVisualTheme.MutedText);
            row.Notice = NewLabel(child ? String.Empty : entry.ImportantNotice, EditorVisualTheme.NoticeText);
            row.State = NewLabel(String.Empty, EditorVisualTheme.Accent);
            row.Actions = new FlowLayoutPanel { AutoSize = false, WrapContents = false,
                Margin = Padding.Empty, BackColor = Color.Transparent, TabIndex = 1, TabStop = false };
            row.Target = new CheckBox { Name = "Target_" + entry.StableKey, ThreeState = true };
            row.Toggle = new TargetToggleButtons(row.Target) { Name = "Toggle_" + entry.StableKey, Margin = Padding.Empty };
            row.Target.CheckStateChanged += delegate { if (!updating) StageRow(row, row.Target.Checked); };
            row.Actions.Controls.Add(row.Toggle);
            if ((row.Executable != null && row.Executable.HasTierSelector) || (row.Model != null && row.Model.HasTiers))
            {
                row.Choice = new CompactChoiceComboBox { Name = "Choice_" + entry.StableKey, DropDownStyle = ComboBoxStyle.DropDownList, TabIndex = 1,
                    Width = 160, Margin = new Padding(8, 0, 0, 0), Font = Font };
                if (row.Executable != null) foreach (ExecutableFeatureUiOption option in row.Executable.Options) row.Choice.Items.Add(option);
                else foreach (ModelQuickToggleUiOption option in row.Model.Options) row.Choice.Items.Add(option);
                row.Choice.SelectedIndex = 0;
                ((CompactChoiceComboBox)row.Choice).RefreshMetrics();
                row.Choice.SelectedIndexChanged += delegate { if (!updating) StageRow(row, true); };
                row.Actions.Controls.Add(row.Choice);
            }
            if (row.HasChildren)
            {
                row.Children = new Panel { Name = "Children_" + entry.StableKey,
                    BackColor = EditorVisualTheme.PageBack, Margin = Padding.Empty, Visible = false, TabIndex = 3, TabStop = false };
                row.Expand = NewButton("子项");
                ((ModernButton)row.Expand).Kind = ModernButtonKind.Disclosure;
                ((ModernButton)row.Expand).Icon = ModernIcon.ArrowRight;
                row.Expand.MinimumSize = new Size(84, 28);
                row.Expand.Padding = new Padding(8, 2, 8, 2);
                row.Expand.Name = "Expand_" + entry.StableKey;
                row.Expand.TabIndex = 0;
                row.Expand.Click += delegate { ToggleChildren(row); };
                row.Name.Cursor = Cursors.Hand;
                row.Name.Click += delegate { ToggleChildren(row); };
                row.Card.Controls.Add(row.Expand);
                row.Card.Controls.Add(row.Children);
            }
            if (entry.StableKey == WalkerSpeedPatchCatalog.Id || entry.ParentKey == WalkerSpeedPatchCatalog.Id)
            {
                row.RestoreSpeed = NewButton("恢复原版速度");
                row.RestoreSpeed.Name = "RestoreSpeed_" + entry.StableKey;
                row.RestoreSpeed.TabIndex = 2;
                ((ModernButton)row.RestoreSpeed).Kind = ModernButtonKind.Quiet;
                row.RestoreSpeed.AccessibleDescription = "将该范围的旧移速修改或自定义速度恢复为原版值，加入待执行。";
                row.RestoreSpeed.Click += delegate { StageRow(row, false); };
                row.Card.Controls.Add(row.RestoreSpeed);
            }
            if (entry.StableKey == ConvenienceRulePatchCatalog.LoadPauseAfterLoadId)
            {
                row.UpgradePause = NewButton("更新暂停修复");
                row.UpgradePause.Name = "UpgradePause_" + entry.StableKey;
                row.UpgradePause.TabIndex = 2;
                row.UpgradePause.AccessibleDescription = "将旧版暂停修复更新为支持新冒险的版本，加入待执行。";
                row.UpgradePause.Click += delegate { StageRow(row, true); };
                row.Card.Controls.Add(row.UpgradePause);
            }
            row.Card.Controls.AddRange(new Control[] { row.Name, row.Description, row.Notice, row.State, row.Actions });
            if (child)
            {
                FeatureRow parent = rows[entry.ParentKey];
                row.Card.TabIndex = parent.ChildRows.IndexOf(row);
                parent.Children.Controls.Add(row.Card);
            }
            else
            {
                row.Card.TabIndex = parentRows.IndexOf(row);
                featureCanvas.Controls.Add(row.Card);
            }
            bool wasUpdating = updating;
            updating = true;
            try { if (row.CurrentText != null) ApplyRowPresentation(row); }
            finally { updating = wasUpdating; }
            rowLayoutDirty = true;
        }

        private void ToggleChildren(FeatureRow row)
        {
            if (row.ChildrenExpanded)
            {
                expanded.Remove(row.Entry.StableKey);
                collapsedMatches.Add(row.Entry.StableKey);
            }
            else
            {
                expanded.Add(row.Entry.StableKey);
                collapsedMatches.Remove(row.Entry.StableKey);
            }
            FilterRows();
        }

        private void StageRow(FeatureRow row, bool enabled)
        {
            if (updating || readOnlyOperation || UiOperationRunner.IsBusy(this)) return;
            // A user interaction has already changed the source control. Rebind even
            // if validation rejects it and the authoritative state stays unchanged.
            row.Presentation = null;
            renderedRevision = -1;
            try
            {
                if (row.Executable != null)
                {
                    var option = row.Choice == null ? null : row.Choice.SelectedItem as ExecutableFeatureUiOption;
                    pending.StageExecutable(ExecutableFeatureUiPresentation.BuildIntent(row.Executable, enabled,
                        option == null ? row.Executable.EnabledVariantId : option.VariantId));
                }
                else if (row.Model != null)
                {
                    var option = row.Choice == null ? row.Model.Options[0] : row.Choice.SelectedItem as ModelQuickToggleUiOption;
                    if (option == null) return;
                    pending.StageGameplayModelPreset(option.Definition.Id, enabled);
                }
                // Staging publishes Changed synchronously; the shared event already
                // refreshed every affected row once.
                status.Text = String.Empty;
            }
            catch (Exception error)
            {
                status.Text = "未能更新目标：" + error.Message;
                RenderStates();
            }
        }

        private void PendingChanged(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;
            if (Thread.CurrentThread.ManagedThreadId != ownerThread)
            {
                if (IsHandleCreated) try { BeginInvoke(new Action(PublishPendingChange)); } catch (InvalidOperationException) { }
                return;
            }
            PublishPendingChange();
        }

        private void PublishPendingChange()
        {
            if (IsDisposed || Disposing) return;
            if (!pageActive || FindForm() != null && UiOperationRunner.IsBusy(this)) { renderQueued = true; return; }
            if (!updating) RenderStates();
        }

        private void RenderStates()
        {
            if (IsDisposed || Disposing || updating) return;
            if (!pageActive) { renderQueued = true; return; }
            long revision = pending.Revision;
            if (Object.ReferenceEquals(renderedSnapshot, snapshot) && renderedRevision == revision)
            { renderQueued = false; return; }
            updating = true;
            renderQueued = false;
            try
            {
                var numericDraft = snapshot.ModelService == null ? null : snapshot.ModelService.DraftValues;
                if (snapshot.Quick != null && snapshot.ModelError == null && !SameValues(snapshot.ModelDraft, numericDraft))
                {
                    snapshot.ModelDraft = numericDraft;
                    snapshot.ModelTargets = numericDraft.Count == 0 ? snapshot.ModelStates :
                        snapshot.Quick.ReadCachedStates(true).ToDictionary(item => item.Definition.Id, StringComparer.Ordinal);
                }
                Dictionary<string, ModelQuickToggleState> modelTargets = snapshot.ModelTargets;
                foreach (FeatureRow row in orderedRows)
                {
                    if (row.Executable != null) RenderExecutable(row);
                    else RenderModel(row, modelTargets, numericDraft);
                    UpdateSpeedRestore(row, numericDraft);
                    ApplyRowPresentation(row);
                }
                renderedSnapshot = snapshot;
                renderedRevision = revision;
            }
            finally { updating = false; }
            FilterRows();
        }

        private static bool SameValues(IDictionary<string, int> left, IDictionary<string, int> right)
        {
            if (Object.ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            foreach (var item in left)
            {
                int value;
                if (!right.TryGetValue(item.Key, out value) || value != item.Value) return false;
            }
            return true;
        }

        private void RenderExecutable(FeatureRow row)
        {
            if (snapshot.Executable == null || snapshot.ExecutableError != null)
            {
                RenderUnavailable(row, snapshot.ExecutableError == null ? "未取得当前状态。" : snapshot.ExecutableError.Message);
                return;
            }
            ExecutablePatchState current = ExecutableFeatureUiPresentation.StateFor(row.Executable, snapshot.Executable);
            row.ActualEnabled = current == ExecutablePatchState.Applied;
            bool available = current == ExecutablePatchState.Original || current == ExecutablePatchState.Applied;
            var off = ExecutableFeatureUiPresentation.BuildIntent(row.Executable, false, null);
            row.ActualDisabled = available && off.MemoryPlanTargets.Keys.Any(id => snapshot.Executable.StateFor(id) == ExecutablePatchState.Original);
            row.Pending = pending.IsFeaturePending(row.Executable.PatchId);
            string selectedVariant = null;
            bool targetOff = TargetsMatch(off.MemoryPlanTargets);
            if (row.Executable.HasTierSelector)
            {
                foreach (ExecutableFeatureUiOption option in row.Executable.Options)
                    if (TargetsMatch(ExecutableFeatureUiPresentation.BuildIntent(row.Executable, true, option.VariantId).MemoryPlanTargets))
                        selectedVariant = option.VariantId;
                if (selectedVariant != null) row.SelectedOptionId = selectedVariant;
            }
            else if (TargetsMatch(ExecutableFeatureUiPresentation.BuildIntent(row.Executable, true, row.Executable.EnabledVariantId).MemoryPlanTargets))
                selectedVariant = row.Executable.EnabledVariantId;
            row.TargetEnabled = selectedVariant != null;
            SetButtons(row, available, row.TargetEnabled, targetOff);
            string currentText = ExecutableFeatureUiPresentation.DescribeCompactCurrentState(row.Executable, snapshot.Executable);
            string targetText = targetOff ? "关闭" : selectedVariant == null ? "部分开启／档位混合" :
                row.Executable.HasTierSelector ? "启用 · " + row.Executable.FindOption(selectedVariant).DisplayText : "启用";
            if (row.Entry.StableKey == ConvenienceRulePatchCatalog.LoadPauseAfterLoadId)
            {
                row.ShowUpgradePause = available && !targetOff && snapshot.Executable.RequiresByteLayoutUpgrade(row.Executable.PatchId);
                if (row.ShowUpgradePause && row.Pending) targetText = "更新暂停修复";
            }
            DisplayState(row, currentText, targetText, available);
        }

        private bool TargetsMatch(IDictionary<string, string> expected)
        {
            foreach (KeyValuePair<string, string> item in expected)
            {
                string actual = pending.GetExecutableTarget(item.Key);
                if (actual == null)
                {
                    ExecutablePatchState state = snapshot.Executable.StateFor(item.Key);
                    actual = state == ExecutablePatchState.Original ? "original" : snapshot.Executable.VariantFor(item.Key);
                    if (state == ExecutablePatchState.Applied && String.IsNullOrEmpty(actual)) actual = "enabled";
                }
                if (!String.Equals(actual, item.Value, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private void RenderModel(FeatureRow row, IDictionary<string, ModelQuickToggleState> targets, IDictionary<string, int> draft)
        {
            if (row.Model == null || snapshot.ModelStates == null || targets == null || snapshot.ModelError != null)
            {
                RenderUnavailable(row, snapshot.ModelError == null ? "未取得当前数值。" : snapshot.ModelError.Message);
                return;
            }
            var actualStates = GameplayModelPresetCatalog.ReadStates(row.Model, snapshot.ModelStates);
            var targetStates = GameplayModelPresetCatalog.ReadStates(row.Model, targets);
            row.ActualEnabled = actualStates.Any(item => item.Available && item.Enabled);
            string[] fields;
            row.Pending = draft != null && snapshot.ModelTargetFields != null &&
                snapshot.ModelTargetFields.TryGetValue(row.Entry.StableKey, out fields) && fields.Any(draft.ContainsKey);
            ModelQuickToggleState target = targetStates.FirstOrDefault(item => item.Enabled);
            bool available = actualStates.All(item => item.Available) && targetStates.All(item => item.Available);
            row.ActualDisabled = available && (row.Model.Id == GameplayModelPresetCatalog.EliteGroup ?
                !actualStates.Any(item => item.Enabled) : actualStates.Any(item => !item.Enabled));
            bool targetOff = targetStates.All(item => item.Available && item.StatusText.IndexOf("原版值", StringComparison.Ordinal) >= 0);
            row.TargetEnabled = target != null;
            if (row.Model.HasTiers && target != null) row.SelectedOptionId = target.Definition.Id;
            SetButtons(row, available, row.TargetEnabled, targetOff);
            string actualText = DescribeModelState(row, actualStates);
            DisplayState(row, actualText, DescribeModelState(row, targetStates), available);
        }

        private static string DescribeModelState(FeatureRow row, IList<ModelQuickToggleState> states)
        {
            if (states.Any(item => !item.Available))
                return "不可用 · " + String.Join("；", states.Where(item => !item.Available)
                    .Select(item => item.StatusText).Distinct().ToArray());
            ModelQuickToggleState enabled = states.FirstOrDefault(item => item.Enabled);
            if (enabled != null) return row.Model.HasTiers ? "启用 · " + row.Model.Options.First(option =>
                option.Definition.Id == enabled.Definition.Id).Text : "启用";
            if (states.Any(item => item.NeedsScopeUpdate))
                return String.Join("；", states.Where(item => item.NeedsScopeUpdate).Select(item => item.StatusText).Distinct().ToArray());
            return states.All(item => item.StatusText.IndexOf("原版值", StringComparison.Ordinal) >= 0) ? "关闭" :
                "自定义／混合值";
        }

        private static void DisplayState(FeatureRow row, string current, string target, bool available)
        {
            row.CurrentText = current;
            row.TargetText = target;
            row.Available = available;
        }

        private void RenderUnavailable(FeatureRow row, string reason)
        {
            row.ActualEnabled = false; row.ActualDisabled = false; row.Pending = false; row.TargetEnabled = false;
            row.ShowUpgradePause = false;
            SetButtons(row, false, false, false);
            DisplayState(row, "不可用 · " + reason, null, false);
        }

        private void SetButtons(FeatureRow row, bool available, bool enabled, bool disabled)
        {
            row.Available = available;
            row.TargetEnabled = enabled;
            row.TargetDisabled = disabled;
        }

        private void UpdateInteraction(FeatureRow row)
        {
            if (row.Card == null) return;
            row.Toggle.Enabled = row.Available && !readOnlyOperation;
            if (row.Choice != null) row.Choice.Enabled = row.Available && !readOnlyOperation;
            if (row.RestoreSpeed != null) row.RestoreSpeed.Enabled = !readOnlyOperation;
            if (row.UpgradePause != null) row.UpgradePause.Enabled = row.ShowUpgradePause && !readOnlyOperation && !row.Pending;
        }

        private void ApplyRowPresentation(FeatureRow row)
        {
            if (row.Card == null) return;
            string presentation = String.Join("\0", new[] { row.CurrentText, row.TargetText, row.SelectedOptionId,
                row.Available.ToString(), row.TargetEnabled.ToString(), row.TargetDisabled.ToString(), row.Pending.ToString(),
                row.ActualEnabled.ToString(), row.ShowRestoreSpeed.ToString(), row.ShowUpgradePause.ToString() });
            if (row.Presentation == presentation) return;
            row.Presentation = presentation;
            row.Card.SuspendLayout(); row.Actions.SuspendLayout();
            try
            {
                row.Target.CheckState = row.TargetEnabled ? CheckState.Checked : row.TargetDisabled ? CheckState.Unchecked : CheckState.Indeterminate;
                if (row.Choice != null && row.SelectedOptionId != null)
                {
                    // Refreshed Model groups contain new option objects; match the
                    // stable ID against the existing Items instead of object identity.
                    object selected = row.Choice.Items.Cast<object>().FirstOrDefault(option =>
                        row.Executable != null ? ((ExecutableFeatureUiOption)option).VariantId == row.SelectedOptionId :
                        ((ModelQuickToggleUiOption)option).Definition.Id == row.SelectedOptionId);
                    if (selected != null) row.Choice.SelectedItem = selected;
                }
                UpdateInteraction(row);
                ((ModernSurface)row.Card).AccentLine = row.Pending;
                row.Toggle.SetObservedState(row.CurrentText, row.TargetText, row.Available, row.Pending, row.ActualEnabled);
                bool exceptional = !row.Available || row.CurrentText.IndexOf("旧范围", StringComparison.Ordinal) >= 0 ||
                    row.CurrentText.IndexOf("旧版暂停", StringComparison.Ordinal) >= 0;
                row.State.Text = exceptional ? row.CurrentText : String.Empty;
                row.State.AccessibleDescription = "当前：" + row.CurrentText + (row.Pending ? "；待执行目标：" + row.TargetText : String.Empty);
                row.State.ForeColor = !row.Available ? EditorVisualTheme.NoticeText : EditorVisualTheme.MutedText;
                if (row.UpgradePause != null) row.UpgradePause.Text = row.Pending ? "已加入待执行" : "更新暂停修复";
            }
            finally { row.Actions.ResumeLayout(false); row.Card.ResumeLayout(false); }
            rowLayoutDirty = true;
        }

        private void UpdateSpeedRestore(FeatureRow row, IDictionary<string, int> draft)
        {
            if (row.Entry.StableKey != WalkerSpeedPatchCatalog.Id && row.Entry.ParentKey != WalkerSpeedPatchCatalog.Id) return;
            ModelValidationCapability[] scope;
            row.ShowRestoreSpeed = false;
            if (snapshot.Executable != null && snapshot.ModelError == null && snapshot.ExecutableError == null &&
                snapshot.WalkerRestoreTargets != null && snapshot.WalkerValues != null &&
                snapshot.WalkerRestoreTargets.TryGetValue(row.Entry.StableKey, out scope) &&
                ExecutableFeatureUiPresentation.StateFor(row.Executable, snapshot.Executable) == ExecutablePatchState.Original &&
                row.TargetDisabled)
            {
                row.ShowRestoreSpeed = scope.Any(field =>
                {
                    int value;
                    return (draft != null && draft.TryGetValue(field.Id, out value) || snapshot.WalkerValues.TryGetValue(field.Id, out value)) &&
                        value != field.BaselineValue;
                });
            }
        }

        internal void ApplyFeatureFilter(string text, bool onlyPending, bool onlyDisabled)
        {
            string next = text == null ? String.Empty : text.Trim();
            bool changed = query != next || pendingOnly != onlyPending || disabledOnly != onlyDisabled;
            if (changed) collapsedMatches.Clear();
            query = next; pendingOnly = onlyPending; disabledOnly = onlyDisabled;
            if (!pageActive) { filterQueued |= changed; return; }
            if (renderQueued && (FindForm() == null || !UiOperationRunner.IsBusy(this))) RenderStates();
            else if (changed) FilterRows();
        }

        internal void ApplyFilter(string text, bool onlyPending, bool onlyDisabled)
        {
            ApplyFeatureFilter(text, onlyPending, onlyDisabled);
        }

        private bool Matches(FeatureRow row)
        {
            return row.Entry.Matches(query) && (!pendingOnly || row.Pending) && (!disabledOnly || row.ActualDisabled);
        }

        private void FilterRows()
        {
            if (IsDisposed) return;
            filterQueued = false;
            features.SuspendLayout();
            bool any = false;
            bool layoutChanged = false;
            try
            {
                bool reveal = query.Length > 0 || pendingOnly || disabledOnly;
                foreach (FeatureRow parent in parentRows)
                {
                    var children = parent.ChildRows;
                    bool childMatch = children.Any(Matches);
                    bool visible = Matches(parent) || childMatch && reveal;
                    if (visible && reveal) EnsureRowControls(parent);
                    if (parent.Visible != visible) { parent.Visible = visible; if (parent.Card != null) parent.Card.Visible = visible; rowLayoutDirty = true; }
                    any |= parent.Visible;
                    bool open = expanded.Contains(parent.Entry.StableKey) || reveal && childMatch && !collapsedMatches.Contains(parent.Entry.StableKey);
                    if (parent.ChildrenExpanded != open) { parent.ChildrenExpanded = open; rowLayoutDirty = true; }
                    foreach (FeatureRow child in children)
                    {
                        bool childVisible = parent.Visible && open && Matches(child);
                        if (childVisible) { EnsureRowControls(parent); EnsureRowControls(child); }
                        if (child.Visible != childVisible)
                        {
                            child.Visible = childVisible;
                            if (child.Card != null) child.Card.Visible = childVisible;
                            rowLayoutDirty = true;
                        }
                    }
                    bool childrenVisible = open && children.Any(child => child.Visible);
                    if (parent.Children != null && parent.ChildrenVisible != childrenVisible)
                    { parent.ChildrenVisible = childrenVisible; parent.Children.Visible = childrenVisible; }
                    if (parent.Expand != null)
                    {
                        parent.Expand.Text = (open ? "收起 " : "子项 ") + parent.ChildRows.Count;
                        ((ModernButton)parent.Expand).Icon = open ? ModernIcon.ArrowDown : ModernIcon.ArrowRight;
                        ((ModernButton)parent.Expand).Selected = open;
                        parent.Expand.AccessibleName = (open ? "收起" : "展开") + parent.Entry.DisplayName + "子项";
                        parent.Expand.AccessibleDescription = parent.ShowRestoreSpeed ? "包含恢复原版速度操作。" : null;
                    }
                }
                if (showingEmpty != !any) { showingEmpty = !any; empty.Visible = showingEmpty; }
                layoutChanged = rowLayoutDirty;
                if (layoutChanged) { rowLayoutDirty = false; InvalidateLayoutCache(); }
                LayoutRows();
            }
            finally { features.ResumeLayout(layoutChanged); }
            if (pageActive && parentRows.Any(row => row.Visible && row.Card == null)) materializeTimer.Start();
        }

        internal void FocusFeature(string key)
        {
            FeatureRow row;
            if (!rows.TryGetValue(key, out row)) return;
            if (row.Entry.ParentKey.Length > 0) { expanded.Add(row.Entry.ParentKey); collapsedMatches.Remove(row.Entry.ParentKey); }
            if (row.Entry.ParentKey.Length == 0) EnsureRowControls(row);
            else EnsureRowControls(rows[row.Entry.ParentKey]);
            FilterRows();
            if (row.Visible)
            {
                Point location = featureCanvas.PointToClient(row.Card.PointToScreen(Point.Empty));
                features.AutoScrollPosition = new Point(0, Math.Max(0, location.Y));
                if (row.Toggle.Enabled) row.Toggle.SelectNextControl(null, true, true, true, false);
            }
        }

        private void InvalidateLayoutCache()
        {
            unchecked { layoutGeneration++; }
        }

        private void LayoutRows()
        {
            if (layingOut || features == null || featureCanvas == null || empty == null || features.ClientSize.Width == 0) return;
            layingOut = true;
            bool arranged = false;
            try
            {
                // Height-only changes need no new geometry. Native scrollbar changes
                // can change ClientSize.Width during layout, so check that width again.
                for (int pass = 0; pass < 3; pass++)
                {
                    int actualWidth = features.ClientSize.Width;
                    int generation = layoutGeneration;
                    if (actualWidth == appliedLayoutWidth && generation == appliedLayoutGeneration) return;
                    LayoutRowsCore(actualWidth);
                    arranged = true;
                    appliedLayoutWidth = actualWidth;
                    appliedLayoutGeneration = generation;
                    if (features.ClientSize.Width == actualWidth && layoutGeneration == generation) return;
                }
                // A later resize or content change must retry an unsettled layout.
                appliedLayoutWidth = -1;
                appliedLayoutGeneration = -1;
            }
            finally
            {
                layingOut = false;
                if (arranged) QueueScrollLayout();
            }
        }

        private void QueueScrollLayout()
        {
            if (scrollLayoutQueued || !IsHandleCreated || IsDisposed || Disposing) return;
            scrollLayoutQueued = true;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    try
                    {
                        if (IsDisposed || Disposing || features.IsDisposed) return;
                        // Native DPI scaling may change child bounds after our
                        // cached layout. Recompute only in that exceptional case.
                        if (featureCanvas.Size != features.AutoScrollMinSize) InvalidateLayoutCache();
                        LayoutRows();
                        // AutoScroll can still hold the previous range when its
                        // SizeChanged handler resized the canvas inside layout.
                        features.PerformLayout();
                    }
                    finally { scrollLayoutQueued = false; }
                }));
            }
            catch (InvalidOperationException) { scrollLayoutQueued = false; }
        }

        private void LayoutRowsCore(int actualWidth)
        {
            // Geometry is assigned explicitly below. Suspend container layout while
            // resizing cards so each bounds update does not traverse the whole canvas.
            featureCanvas.SuspendLayout();
            foreach (FeatureRow row in orderedRows)
            {
                if (row.Card == null) continue;
                row.Card.SuspendLayout();
                if (row.Children != null) row.Children.SuspendLayout();
                row.Actions.SuspendLayout();
            }
            try
            {
                float scale = Math.Max(1F, Font.Height / 19F);
                int gap = (int)Math.Ceiling(12 * scale);
                int available = Math.Max(120, actualWidth - SystemInformation.VerticalScrollBarWidth - 2);
                FeatureRow[] parents = parentRows.Where(row => row.Visible && row.Card != null).ToArray();
                int minimumWidth = parents.Select(row => MinimumRowWidth(row, gap)).DefaultIfEmpty(120).Max();
                foreach (FeatureRow parent in parents)
                    if (parent.ChildrenExpanded)
                        foreach (FeatureRow child in parent.ChildRows)
                            if (child.Visible) minimumWidth = Math.Max(minimumWidth, MinimumRowWidth(child, Math.Max(6, gap / 2)) + gap * 2);
                int canvasWidth = Math.Max(available, minimumWidth);
                int preferredWidth = Math.Max(minimumWidth, (int)Math.Ceiling(420 * scale));
                int columns = Math.Max(1, Math.Min(parents.Length, (canvasWidth + gap) / (preferredWidth + gap)));
                int width = (canvasWidth - (columns - 1) * gap) / columns;
                int y = 0;
                foreach (string group in FeatureNavigationCatalog.GameplayGroups)
                {
                    FeatureRow[] groupRows = groupedParents[group].Where(row => row.Visible && row.Card != null).ToArray();
                    Label heading = groupHeadings[group];
                    heading.Visible = groupRows.Length > 0;
                    if (groupRows.Length == 0) continue;
                    if (y > 0) y += gap;
                    SetLabelBounds(heading, 2, y, canvasWidth - 4);
                    y = heading.Bottom + Math.Max(6, gap / 2);
                    int column = 0, bandHeight = 0;
                    foreach (FeatureRow parent in groupRows)
                    {
                        bool showChildren = parent.ChildrenExpanded && parent.ChildRows.Any(child => child.Visible);
                        // An expanded parent spans the available row so its children can
                        // use the full window width instead of remaining in a narrow card.
                        if (showChildren)
                        {
                            if (column > 0) { y += bandHeight + gap; column = 0; bandHeight = 0; }
                            LayoutRow(parent, canvasWidth, gap);
                            LayoutChildren(parent, canvasWidth - gap * 2, gap, scale);
                            parent.Children.SetBounds(gap, parent.Card.Height - gap, canvasWidth - gap * 2, parent.Children.Height);
                            parent.Card.Height = parent.Children.Bottom + gap;
                            parent.Card.Location = new Point(0, y);
                            y += parent.Card.Height + gap;
                            continue;
                        }
                        LayoutRow(parent, width, gap);
                        parent.Card.Location = new Point(column * (width + gap), y);
                        bandHeight = Math.Max(bandHeight, parent.Card.Height);
                        column++;
                        if (column == columns) { y += bandHeight + gap; column = 0; bandHeight = 0; }
                    }
                    if (column > 0) y += bandHeight + gap;
                }
                empty.SetBounds(gap, gap, Math.Max(40, available - gap * 2), empty.PreferredHeight);
                featureCanvas.Size = new Size(canvasWidth, Math.Max(y, parents.Length == 0 ? empty.Bottom + gap : 1));
                features.AutoScrollMinSize = new Size(canvasWidth, featureCanvas.Height);
            }
            finally
            {
                foreach (FeatureRow row in orderedRows)
                {
                    if (row.Card == null) continue;
                    // Actions alone use FlowLayout; publish its final arrangement
                    // once. The remaining containers already have explicit bounds.
                    row.Actions.ResumeLayout(true);
                    if (row.Children != null) row.Children.ResumeLayout(false);
                    row.Card.ResumeLayout(false);
                }
                featureCanvas.ResumeLayout(false);
            }
        }

        private void LayoutChildren(FeatureRow parent, int width, int gap, float scale)
        {
            FeatureRow[] children = parent.ChildRows.Where(row => row.Visible).ToArray();
            int inset = Math.Max(6, gap / 2);
            int childGap = Math.Max(4, gap / 2);
            int minimum = children.Select(row => MinimumRowWidth(row, inset)).DefaultIfEmpty(120).Max();
            int preferred = Math.Max(minimum, (int)Math.Ceiling(280 * scale));
            int columns = Math.Max(1, Math.Min(children.Length, (width + childGap) / (preferred + childGap)));
            int childWidth = (width - (columns - 1) * childGap) / columns;
            int y = 0, column = 0, bandHeight = 0;
            foreach (FeatureRow child in children)
            {
                LayoutRow(child, childWidth, inset);
                child.Card.Location = new Point(column * (childWidth + childGap), y);
                bandHeight = Math.Max(bandHeight, child.Card.Height);
                column++;
                if (column == columns) { y += bandHeight + childGap; column = 0; bandHeight = 0; }
            }
            if (column > 0) y += bandHeight + childGap;
            parent.Children.Size = new Size(width, Math.Max(1, y - childGap));
        }

        private static int MinimumRowWidth(FeatureRow row, int gap)
        {
            int minimum = row.Toggle.ToggleButton.GetPreferredSize(Size.Empty).Width;
            if (row.Choice != null) minimum = Math.Max(minimum,
                row.Choice.GetPreferredSize(Size.Empty).Width + row.Choice.Margin.Horizontal);
            if (row.Expand != null) minimum = Math.Max(minimum, row.Expand.GetPreferredSize(Size.Empty).Width);
            if (row.RestoreSpeed != null && row.ShowRestoreSpeed)
                minimum = Math.Max(minimum, row.RestoreSpeed.GetPreferredSize(Size.Empty).Width);
            if (row.UpgradePause != null && row.ShowUpgradePause)
                minimum = Math.Max(minimum, row.UpgradePause.GetPreferredSize(Size.Empty).Width);
            return Math.Max(120, minimum) + gap * 2;
        }

        private void LayoutRow(FeatureRow row, int width, int gap)
        {
            row.Card.Width = width;
            int inner = Math.Max(40, width - gap * 2);
            Size toggleSize = row.Toggle.GetPreferredSize(new Size(inner, 0));
            row.Toggle.Size = toggleSize;
            if (row.Choice != null)
            {
                var choice = (CompactChoiceComboBox)row.Choice;
                choice.RefreshMetrics();
                int desired = choice.GetPreferredSize(Size.Empty).Width;
                choice.Width = desired;
            }
            int actionsWidth = row.Actions.Controls.Cast<Control>().Sum(control => control.Width + control.Margin.Horizontal);
            int titleWidth = TextRenderer.MeasureText(row.Name.Text, row.Name.Font, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            bool stacked = inner < actionsWidth + Math.Max(120, Math.Min(180, titleWidth)) + gap;
            int textWidth = stacked ? inner : inner - actionsWidth - gap;
            int y = gap;
            int titleX = gap;
            SetLabelBounds(row.Name, titleX, y, Math.Max(40, textWidth - titleX + gap));
            y = row.Name.Bottom + 3;
            row.Description.Visible = !String.IsNullOrEmpty(row.Description.Text);
            if (row.Description.Text.Length > 0) { SetLabelBounds(row.Description, titleX, y, Math.Max(40, textWidth - titleX + gap)); y = row.Description.Bottom + 3; }
            row.Actions.WrapContents = actionsWidth > inner;
            int actionWidth = Math.Min(inner, actionsWidth);
            int actionHeight = MeasureActionRows(row.Actions, actionWidth);
            row.Actions.SetBounds(stacked ? gap : width - gap - actionWidth, stacked ? y : gap, actionWidth, actionHeight);
            y = Math.Max(y, row.Actions.Bottom) + 3;
            if (row.Expand != null)
            {
                Size size = row.Expand.GetPreferredSize(Size.Empty);
                row.Expand.SetBounds(gap, y, size.Width, size.Height);
                y = row.Expand.Bottom + 3;
            }
            if (!String.IsNullOrEmpty(row.State.Text)) { SetLabelBounds(row.State, gap, y, inner); y = row.State.Bottom + 3; row.State.Visible = true; }
            else row.State.Visible = false;
            if (!String.IsNullOrEmpty(row.Notice.Text)) { SetLabelBounds(row.Notice, gap, y, inner); y = row.Notice.Bottom + 3; row.Notice.Visible = true; }
            else row.Notice.Visible = false;
            if (row.RestoreSpeed != null)
            {
                row.RestoreSpeed.Visible = row.ShowRestoreSpeed && (row.Entry.ParentKey.Length > 0 || row.ChildrenExpanded);
                if (row.ShowRestoreSpeed && (row.Entry.ParentKey.Length > 0 || row.ChildrenExpanded))
                {
                    Size size = row.RestoreSpeed.GetPreferredSize(Size.Empty);
                    row.RestoreSpeed.SetBounds(gap, y, size.Width, size.Height); y = row.RestoreSpeed.Bottom + 3;
                }
            }
            if (row.UpgradePause != null)
            {
                row.UpgradePause.Visible = row.ShowUpgradePause;
                if (row.ShowUpgradePause)
                {
                    Size size = row.UpgradePause.GetPreferredSize(Size.Empty);
                    row.UpgradePause.SetBounds(gap, y, size.Width, size.Height); y = row.UpgradePause.Bottom + 3;
                }
            }
            row.Card.Height = y + gap;
        }

        private static int MeasureActionRows(FlowLayoutPanel actions, int availableWidth)
        {
            int width = Math.Max(1, availableWidth - actions.Padding.Horizontal);
            int used = 0, rowHeight = 0, height = actions.Padding.Vertical;
            foreach (Control control in actions.Controls)
            {
                int itemWidth = control.Width + control.Margin.Horizontal;
                if (actions.WrapContents && used > 0 && used + itemWidth > width)
                { height += rowHeight; used = 0; rowHeight = 0; }
                used += itemWidth;
                rowHeight = Math.Max(rowHeight, control.Height + control.Margin.Vertical);
            }
            return height + rowHeight;
        }

        private static void SetLabelBounds(Label label, int x, int y, int width)
        {
            int height = TextRenderer.MeasureText(label.Text.Length == 0 ? " " : label.Text, label.Font,
                new Size(Math.Max(40, width), Int32.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 3;
            label.SetBounds(x, y, Math.Max(40, width), height);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            InvalidateLayoutCache();
            base.OnFontChanged(e);
            if (rows == null) return;
            if (groupHeadings != null)
                foreach (Label heading in groupHeadings.Values)
                {
                    Font previous = heading.Font;
                    heading.Font = new Font(Font.FontFamily, Font.Size + 1F, FontStyle.Bold, GraphicsUnit.Point);
                    previous.Dispose();
                }
            foreach (FeatureRow row in rows.Values)
            {
                if (row.Card == null) continue;
                Font previous = row.Name.Font;
                bool child = row.Entry.ParentKey.Length > 0;
                row.Name.Font = new Font(Font.FontFamily, Font.Size + (child ? 0 : 0.5F), child ? FontStyle.Regular : FontStyle.Bold, GraphicsUnit.Point);
                previous.Dispose();
                if (row.Choice != null) row.Choice.Font = Font;
            }
            LayoutRows();
        }

        internal GameplayAdjustmentViewState CaptureViewState()
        {
            return new GameplayAdjustmentViewState { Query = query, PendingOnly = pendingOnly,
                DisabledOnly = disabledOnly, Expanded = expanded.ToArray(), CollapsedMatches = collapsedMatches.ToArray(),
                ScrollPosition = Math.Max(0, -features.AutoScrollPosition.Y) };
        }

        internal void RestoreViewState(GameplayAdjustmentViewState view)
        {
            if (view == null) return;
            query = view.Query ?? String.Empty; pendingOnly = view.PendingOnly; disabledOnly = view.DisabledOnly;
            // Restoring an explicit scroll offset requires the full existing
            // extent, rather than clamping the offset to the first batch.
            foreach (FeatureRow row in parentRows) EnsureRowControls(row);
            expanded.Clear(); foreach (string key in view.Expanded ?? new string[0]) expanded.Add(key);
            collapsedMatches.Clear(); foreach (string key in view.CollapsedMatches ?? new string[0]) collapsedMatches.Add(key);
            FilterRows();
            features.AutoScrollPosition = new Point(0, Math.Max(0, view.ScrollPosition));
        }

        public void SetReadOnlyOperation(bool active)
        {
            if (readOnlyOperation == active) return;
            readOnlyOperation = active;
            exportExecutable.Enabled = !active;
            foreach (FeatureRow row in orderedRows) UpdateInteraction(row);
        }

        public Func<Action> PreparePageRefresh()
        {
            int request = ++readGeneration;
            return delegate
            {
                Snapshot fresh = ReadSnapshot(application);
                return delegate
                {
                    if (IsDisposed || request != readGeneration) return;
                    bool unchanged = SameSnapshot(snapshot, fresh);
                    bool alreadyRendered = unchanged && Object.ReferenceEquals(renderedSnapshot, snapshot) && renderedRevision == pending.Revision;
                    snapshot = fresh;
                    if (alreadyRendered) { renderedSnapshot = fresh; renderQueued = false; return; }
                    if (fresh.ModelGroups != null)
                    {
                        foreach (ModelQuickToggleUiGroup group in fresh.ModelGroups.Values)
                        {
                            FeatureRow row;
                            if (rows.TryGetValue("model:" + group.Id, out row)) row.Model = group;
                        }
                    }
                    RenderStates();
                };
            };
        }

        private static bool SameSnapshot(Snapshot previous, Snapshot next)
        {
            if (previous == null || next == null || previous.ModelError != null || next.ModelError != null ||
                previous.ExecutableError != null || next.ExecutableError != null || previous.Executable == null || next.Executable == null)
                return false;
            return Object.ReferenceEquals(previous.Quick, next.Quick) &&
                previous.Executable.Fingerprint == next.Executable.Fingerprint &&
                previous.Executable.SupportedVersion == next.Executable.SupportedVersion &&
                SameValues(previous.WalkerValues, next.WalkerValues) && SameValues(previous.ModelDraft, next.ModelDraft);
        }

        internal void RefreshForPageActivation()
        {
            if (IsDisposed || UiOperationRunner.IsBusy(this)) return;
            UiOperationRunner.RunReadOnly(this, "正在读取玩法设置…", text => status.Text = text,
                PreparePageRefresh(), delegate(Action publish, Exception error)
                {
                    if (error is OperationCanceledException) { status.Text = "已取消读取，待执行目标保留。"; return; }
                    if (error != null) { status.Text = "读取失败：" + error.Message; return; }
                    if (publish != null) publish();
                });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                readGeneration++;
                if (materializeTimer != null) { materializeTimer.Stop(); materializeTimer.Dispose(); }
                pending.Changed -= PendingChanged;
                foreach (FeatureRow row in rows.Values) if (row.Name != null) row.Name.Font.Dispose();
                foreach (Label heading in groupHeadings.Values) heading.Font.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
