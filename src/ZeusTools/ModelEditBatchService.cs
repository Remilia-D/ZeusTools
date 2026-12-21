using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    public sealed class ModelBatchValueSnapshot
    {
        public string CapabilityId { get; private set; }
        public string StableAddress { get; private set; }
        public string Difficulty { get; private set; }
        public string ObjectName { get; private set; }
        public string Field { get; private set; }
        public string FilePath { get; private set; }
        public int BaselineValue { get; private set; }
        public int CurrentValue { get; private set; }
        public int? ProposedValue { get; private set; }
        public string VerifiedBoundary { get; private set; }
        public bool IsTrialAvailable { get; private set; }
        public string CandidateInputConstraint { get; private set; }

        internal ModelBatchValueSnapshot(ModelValidationCapability capability, string filePath, int currentValue, int? proposedValue)
        {
            CapabilityId = capability.Id;
            StableAddress = capability.StableAddress;
            Difficulty = capability.Difficulty;
            ObjectName = capability.ObjectName;
            Field = capability.Field;
            FilePath = filePath;
            BaselineValue = capability.BaselineValue;
            CurrentValue = currentValue;
            ProposedValue = proposedValue;
            IsTrialAvailable = capability.TrialAvailable;
            CandidateInputConstraint = capability.CandidateInputConstraint;
            if (capability.HasGeneralBounds)
            {
                VerifiedBoundary = capability.MinimumValue.ToString(CultureInfo.InvariantCulture) + "～" +
                    capability.MaximumValue.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                List<string> values = new List<string>();
                foreach (int value in capability.VerifiedValues) values.Add(value.ToString(CultureInfo.InvariantCulture));
                VerifiedBoundary = values.Count == 0 ? "未实测" : String.Join("、", values.ToArray());
            }
        }
    }

    public sealed class ModelBatchFileChange
    {
        public string RelativePath { get; private set; }
        public string FilePath { get; private set; }
        public string InputFingerprint { get; private set; }
        public string OutputFingerprint { get; private set; }
        internal byte[] InputBytes { get; private set; }
        internal byte[] OutputBytes { get; private set; }

        internal ModelBatchFileChange(string relativePath, string filePath, byte[] input, byte[] output)
        {
            RelativePath = relativePath;
            FilePath = filePath;
            InputBytes = (byte[])input.Clone();
            OutputBytes = (byte[])output.Clone();
            InputFingerprint = ModelEditService.Sha256(input);
            OutputFingerprint = ModelEditService.Sha256(output);
        }
    }

    internal sealed class ModelBatchInputFileSnapshot
    {
        internal string RelativePath { get; private set; }
        internal string InputFingerprint { get; private set; }

        internal ModelBatchInputFileSnapshot(string relativePath, byte[] input)
        {
            RelativePath = relativePath;
            InputFingerprint = ModelEditService.Sha256(input);
        }
    }

    public sealed class ModelEditBatchPlan
    {
        public string Id { get; private set; }
        public ReadOnlyCollection<ModelBatchFileChange> FileChanges { get; private set; }
        public ReadOnlyCollection<ModelBatchValueSnapshot> Values { get; private set; }
        internal ReadOnlyCollection<ModelBatchInputFileSnapshot> InputFiles { get; private set; }
        public string Preview { get; private set; }

        internal ModelEditBatchPlan(IList<ModelBatchFileChange> changes, IList<ModelBatchValueSnapshot> values,
            IList<ModelBatchInputFileSnapshot> inputFiles)
        {
            Id = Guid.NewGuid().ToString("N");
            FileChanges = new ReadOnlyCollection<ModelBatchFileChange>(new List<ModelBatchFileChange>(changes));
            Values = new ReadOnlyCollection<ModelBatchValueSnapshot>(new List<ModelBatchValueSnapshot>(values));
            InputFiles = new ReadOnlyCollection<ModelBatchInputFileSnapshot>(
                new List<ModelBatchInputFileSnapshot>(inputFiles));
            List<string> lines = new List<string>();
            foreach (ModelBatchValueSnapshot value in Values)
            {
                if (value.ProposedValue.HasValue)
                {
                    lines.Add(value.Difficulty + " / " + value.ObjectName + " / " + value.Field + ": " +
                        value.CurrentValue.ToString(CultureInfo.InvariantCulture) + " → " +
                        value.ProposedValue.Value.ToString(CultureInfo.InvariantCulture));
                }
            }
            foreach (ModelBatchFileChange change in FileChanges)
            {
                lines.Add("文件：" + change.RelativePath + Environment.NewLine +
                    "输入 SHA-256：" + change.InputFingerprint + Environment.NewLine +
                    "输出 SHA-256：" + change.OutputFingerprint);
            }
            Preview = String.Join(Environment.NewLine + Environment.NewLine, lines.ToArray());
        }
    }

    public sealed class ModelBatchOperationResult
    {
        public bool Succeeded { get; private set; }
        public bool TargetMatchesExpectedState { get; private set; }
        public string Message { get; private set; }
        public ReadOnlyCollection<string> ChangedFiles { get; private set; }

        internal ModelBatchOperationResult(bool succeeded, bool targetMatchesExpectedState, string message,
            IList<string> changedFiles)
        {
            Succeeded = succeeded;
            TargetMatchesExpectedState = targetMatchesExpectedState;
            Message = message;
            ChangedFiles = new ReadOnlyCollection<string>(new List<string>(changedFiles));
        }
    }

    /// <summary>
    /// Holds one shared draft for simple presets and advanced edits. A preset writes
    /// a complete set of baseline-derived target values through SetValues; individual
    /// advanced edits update the same map through SetValue.
    /// </summary>
    public sealed class ModelEditBatchService
    {
        private sealed class FileState
        {
            internal string RelativePath;
            internal string FullPath;
            internal string BaselineFingerprint;
            internal byte[] BaselineBytes;
            internal readonly List<ModelValidationCapability> Capabilities = new List<ModelValidationCapability>();
            internal readonly HashSet<string> KnownFingerprints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private readonly string targetDirectory;
        private readonly string executablePath;
        private readonly ModelCapabilityCatalog catalog;
        private readonly ModelFieldSchema fieldSchema;
        private readonly IModelFileOperations files;
        internal IModelFileOperations OperationFiles { get { return files; } }
        private readonly IGameProcessInspector gameProcesses;
        private readonly Dictionary<string, ModelValidationCapability> capabilities = new Dictionary<string, ModelValidationCapability>(StringComparer.Ordinal);
        private readonly Dictionary<string, FileState> fileStates = new Dictionary<string, FileState>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ReadOnlyCollection<ModelFieldSchemaEntry>> schemaEntriesByRecord =
            new Dictionary<string, ReadOnlyCollection<ModelFieldSchemaEntry>>(StringComparer.Ordinal);
        private Dictionary<string, int> draftValues = new Dictionary<string, int>(StringComparer.Ordinal);
        private ModelEditBatchPlan pendingPlan;
        private Dictionary<string, int> observedValues = new Dictionary<string, int>(StringComparer.Ordinal);
        internal event EventHandler DraftChanged;
        internal event Action<IEnumerable<string>> DraftFieldsChanged;
        internal IDictionary<string, int> DraftValues { get { return new Dictionary<string, int>(draftValues, StringComparer.Ordinal); } }
        internal IDictionary<string, int> ObservedValues { get { return new Dictionary<string, int>(observedValues, StringComparer.Ordinal); } }

        internal bool HasUnappliedDrafts { get { return draftValues.Count != 0 || pendingPlan != null; } }

        public string TargetDirectory { get { return targetDirectory; } }
        public ReadOnlyCollection<ModelValidationCapability> Capabilities { get { return catalog.Capabilities; } }

        public ModelEditBatchService(string targetDirectory, ModelCapabilityCatalog catalog)
            : this(targetDirectory, catalog, new PhysicalModelFileOperations(), new WindowsGameProcessInspector())
        {
        }

        public ModelEditBatchService(string targetDirectory, ModelCapabilityCatalog catalog,
            IModelFileOperations files, IGameProcessInspector gameProcesses)
            : this(targetDirectory, catalog, files, gameProcesses, null)
        {
        }

        public ModelEditBatchService(string targetDirectory, ModelCapabilityCatalog catalog,
            IModelFileOperations files, IGameProcessInspector gameProcesses, ModelFieldSchema fieldSchema)
        {
            if (catalog == null || files == null || gameProcesses == null) throw new ArgumentNullException();
            if (catalog.RequiresSchemaValidation && fieldSchema == null)
                throw new InvalidOperationException("发行版 Model 能力必须经过静态字段结构清单校验。");
            this.targetDirectory = Path.GetFullPath(targetDirectory);
            this.catalog = catalog;
            this.fieldSchema = fieldSchema;
            this.files = files;
            this.gameProcesses = gameProcesses;
            if (fieldSchema != null)
            {
                Dictionary<string, List<ModelFieldSchemaEntry>> entriesByRecord =
                    new Dictionary<string, List<ModelFieldSchemaEntry>>(StringComparer.Ordinal);
                foreach (ModelFieldSchemaEntry entry in fieldSchema.Entries)
                {
                    string key = SchemaRecordKey(entry.ModelRelativePath, entry.Difficulty, entry.Section,
                        entry.ObjectName, entry.OccurrenceIndex);
                    List<ModelFieldSchemaEntry> recordEntries;
                    if (!entriesByRecord.TryGetValue(key, out recordEntries))
                    {
                        recordEntries = new List<ModelFieldSchemaEntry>();
                        entriesByRecord.Add(key, recordEntries);
                    }
                    recordEntries.Add(entry);
                }
                foreach (KeyValuePair<string, List<ModelFieldSchemaEntry>> record in entriesByRecord)
                    schemaEntriesByRecord.Add(record.Key,
                        new ReadOnlyCollection<ModelFieldSchemaEntry>(record.Value));
            }
            executablePath = Path.Combine(this.targetDirectory, "Zeus.exe");
            EnsureSafePath(this.targetDirectory);
            EnsureSafePath(executablePath);
            RequireExecutableIdentity();

            foreach (ModelValidationCapability capability in catalog.Capabilities)
            {
                if (fieldSchema != null)
                {
                    ModelFieldSchemaEntry schemaEntry;
                    if (!fieldSchema.TryGetEntry(capability.StableAddress, out schemaEntry) ||
                        !schemaEntry.IsKnownField || !schemaEntry.IsCapabilityEligible ||
                        !String.Equals(schemaEntry.BaselineFileSha256, capability.BaselineModelSha256, StringComparison.OrdinalIgnoreCase) ||
                        !String.Equals(schemaEntry.BaselineText,
                            capability.BaselineValue.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
                        throw new InvalidDataException("字段能力指向占位、未映射或语义未确认的 Model 记录：" + capability.StableAddress);
                }
                FileState state;
                if (!fileStates.TryGetValue(capability.ModelRelativePath, out state))
                {
                    string fullPath = ResolveTargetPath(this.targetDirectory, capability.ModelRelativePath);
                    EnsureSafePath(fullPath);
                    if (!files.FileExists(fullPath))
                        throw new FileNotFoundException("目标缺少能力清单要求的 Model 文件。", fullPath);
                    state = new FileState
                    {
                        RelativePath = capability.ModelRelativePath,
                        FullPath = fullPath,
                        BaselineFingerprint = capability.BaselineModelSha256
                    };
                    fileStates.Add(capability.ModelRelativePath, state);
                }
                else if (!String.Equals(state.BaselineFingerprint, capability.BaselineModelSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("同一 Model 文件的能力记录声明了不同基准指纹。");
                }
                state.Capabilities.Add(capability);
                capabilities.Add(capability.Id, capability);
            }

            if (fieldSchema != null)
            {
                foreach (ModelPresetTargetEvidence target in catalog.PresetTargetEvidence)
                {
                    ModelValidationCapability capability = capabilities[target.CapabilityId];
                    ModelFieldSchemaEntry entry;
                    int baseline;
                    if (!fieldSchema.TryGetEntry(capability.StableAddress, out entry) ||
                        !FigureTargetGroupCatalog.CanUseSimplePreset(entry.RowCategory, target.PresetId) ||
                        !entry.IsCapabilityEligible ||
                        !Int32.TryParse(entry.BaselineText, NumberStyles.AllowLeadingSign,
                            CultureInfo.InvariantCulture, out baseline) || baseline <= 0 ||
                        !String.Equals(entry.BaselineText, capability.BaselineValue.ToString(CultureInfo.InvariantCulture),
                            StringComparison.Ordinal))
                        throw new InvalidDataException("人物预设实测目标不适用于该对象分组或静态基准：" + capability.StableAddress);
                }
            }

            foreach (FileState state in fileStates.Values) LoadFileState(state);
        }

        public ReadOnlyCollection<ModelBatchValueSnapshot> ReadCurrent()
        {
            RequireExecutableIdentity();
            Dictionary<string, byte[]> contentsByPath = ReadKnownFiles();
            List<ModelBatchValueSnapshot> snapshots = new List<ModelBatchValueSnapshot>();
            Dictionary<string, int> observed = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (ModelValidationCapability capability in catalog.Capabilities)
            {
                FileState state = fileStates[capability.ModelRelativePath];
                int current = ModelTextDocument.ReadInteger(contentsByPath[capability.ModelRelativePath], capability);
                observed[capability.Id] = current;
                int proposed;
                int? proposedValue = draftValues.TryGetValue(capability.Id, out proposed) ? (int?)proposed : null;
                snapshots.Add(new ModelBatchValueSnapshot(capability, state.FullPath, current, proposedValue));
            }
            observedValues = observed;
            return new ReadOnlyCollection<ModelBatchValueSnapshot>(snapshots);
        }

        // Presentation-only overlay on a previously observed value. This does not
        // assert that disk still matches it: preview and commit retain their fresh
        // identity/file checks. Editing a draft must not reopen the game files.
        internal ModelBatchValueSnapshot WithCurrentDraft(ModelBatchValueSnapshot observed)
        {
            if (observed == null) throw new ArgumentNullException("observed");
            ModelValidationCapability capability = FindCapability(observed.CapabilityId);
            int proposed;
            int? draft = draftValues.TryGetValue(capability.Id, out proposed) ? (int?)proposed : null;
            if (observed.ProposedValue == draft) return observed;
            return new ModelBatchValueSnapshot(capability, observed.FilePath, observed.CurrentValue, draft);
        }

        public void SetValue(string capabilityId, int value)
        {
            ModelValidationCapability capability = FindCapability(capabilityId);
            ValidateProposedValue(capability, value);
            int current;
            if (observedValues.TryGetValue(capability.Id, out current) && current == value) draftValues.Remove(capability.Id);
            else draftValues[capability.Id] = value;
            pendingPlan = null;
            NotifyDraftFieldsChanged(new[] { capability.Id });
            NotifyDraftChanged();
        }

        public void SetValues(IDictionary<string, int> values)
        {
            if (values == null) throw new ArgumentNullException("values");
            Dictionary<string, int> validated = new Dictionary<string, int>(draftValues, StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> pair in values)
            {
                ModelValidationCapability capability = FindCapability(pair.Key);
                ValidateProposedValue(capability, pair.Value);
                int current;
                if (observedValues.TryGetValue(capability.Id, out current) && current == pair.Value) validated.Remove(capability.Id);
                else validated[capability.Id] = pair.Value;
            }
            draftValues = validated;
            pendingPlan = null;
            NotifyDraftFieldsChanged(values.Keys);
            NotifyDraftChanged();
        }

        // Restore the pre-derived session intent; null means there was no draft.
        internal void RestoreDraftTargets(IDictionary<string, int?> values)
        {
            Dictionary<string, int> restored = new Dictionary<string, int>(draftValues, StringComparer.Ordinal);
            foreach (KeyValuePair<string, int?> item in values)
            {
                ModelValidationCapability capability = FindCapability(item.Key);
                int actual;
                if (!item.Value.HasValue) restored.Remove(item.Key);
                else
                {
                    ValidateProposedValue(capability, item.Value.Value);
                    if (observedValues.TryGetValue(item.Key, out actual) && actual == item.Value.Value) restored.Remove(item.Key);
                    else restored[item.Key] = item.Value.Value;
                }
            }
            draftValues = restored;
            pendingPlan = null;
            NotifyDraftFieldsChanged(values.Keys);
            NotifyDraftChanged();
        }

        public void DiscardDraft()
        {
            draftValues.Clear();
            pendingPlan = null;
            NotifyDraftFieldsChanged(null);
            NotifyDraftChanged();
        }

        private void NotifyDraftFieldsChanged(IEnumerable<string> fields)
        {
            Action<IEnumerable<string>> handler = DraftFieldsChanged;
            if (handler != null) handler(fields);
        }

        private void NotifyDraftChanged()
        {
            EventHandler handler = DraftChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        internal ModelEditBatchPlan CreateDetachedPlan(IDictionary<string, int> values)
        { return CreatePlanForValues(values, false); }

        /// <summary>
        /// Commits a fixed feature target set independently from the user's custom
        /// draft. Any intersecting draft field blocks the operation; unrelated draft
        /// values remain available for the custom editor after the file transaction.
        /// </summary>
        public ModelBatchOperationResult ApplyTargetValuesImmediately(IDictionary<string, int> targets)
        {
            if (targets == null) throw new ArgumentNullException("targets");
            using (GameTransactionLock.Acquire(targetDirectory))
            {
                pendingPlan = null;
                if (targets.Count == 0)
                    return new ModelBatchOperationResult(false, true, "没有可立即提交的 Model 目标。",
                        new List<string>());
                foreach (KeyValuePair<string, int> target in targets)
                {
                    ModelValidationCapability capability = FindCapability(target.Key);
                    if (draftValues.ContainsKey(capability.Id))
                        return new ModelBatchOperationResult(false, true,
                            "一键目标与同字段的未提交自定义草稿冲突；草稿已保留，没有写入 Model 文件。", new List<string>());
                    ValidateProposedValue(capability, target.Value);
                }
                try
                {
                    ModelEditBatchPlan directPlan = CreatePlanForValues(targets, false);
                    return ApplyPlanCore(directPlan, false);
                }
                catch (Exception error)
                {
                    pendingPlan = null;
                    return new ModelBatchOperationResult(false, false,
                        "无法建立一键目标事务；没有写入 Model 文件。原因：" + error.Message,
                        new List<string>());
                }
            }
        }

        internal bool HasValidatedPresetCombination(string presetId, IDictionary<string, int> targets)
        {
            return catalog.HasValidatedPresetCombination(presetId, targets);
        }

        internal bool TryGetFieldSchemaEntry(string capabilityId, out ModelFieldSchemaEntry entry)
        {
            entry = null;
            ModelValidationCapability capability;
            return fieldSchema != null && capabilities.TryGetValue(capabilityId ?? String.Empty, out capability) &&
                fieldSchema.TryGetEntry(capability.StableAddress, out entry);
        }

        internal IList<ModelFieldSchemaEntry> GetFieldSchemaEntriesForRecord(ModelValidationCapability capability)
        {
            if (capability == null || fieldSchema == null) return new List<ModelFieldSchemaEntry>();
            ReadOnlyCollection<ModelFieldSchemaEntry> entries;
            if (schemaEntriesByRecord.TryGetValue(SchemaRecordKey(capability.ModelRelativePath,
                capability.Difficulty, capability.Section, capability.ObjectName, capability.OccurrenceIndex),
                out entries)) return entries;
            return new List<ModelFieldSchemaEntry>();
        }

        private static string SchemaRecordKey(string modelPath, string difficulty, string section,
            string objectName, int occurrenceIndex)
        {
            return (modelPath ?? String.Empty).ToUpperInvariant() + "|" +
                (difficulty ?? String.Empty).ToUpperInvariant() + "|" +
                (section ?? String.Empty).ToUpperInvariant() + "|" +
                (objectName ?? String.Empty) + "#" + occurrenceIndex.ToString(CultureInfo.InvariantCulture);
        }

        internal bool TryGetValidatedPresetTarget(string presetId, string capabilityId, out int value)
        {
            return catalog.TryGetValidatedPresetTarget(presetId, capabilityId, out value);
        }

        public ModelEditBatchPlan CreatePlan()
        {
            return CreatePlanForValues(draftValues, true);
        }

        private ModelEditBatchPlan CreatePlanForValues(IDictionary<string, int> values, bool publishPendingPlan)
        {
            if (values == null) throw new ArgumentNullException("values");
            if (values.Count == 0) throw new InvalidOperationException("草稿为空；请先选择 Model 修改目标。");
            RequireExecutableIdentity();
            Dictionary<string, byte[]> inputs = ReadKnownFiles();
            Dictionary<string, byte[]> outputs = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, byte[]> input in inputs) outputs[input.Key] = (byte[])input.Value.Clone();
            Dictionary<string, List<KeyValuePair<ModelValidationCapability, int>>> editsByFile =
                new Dictionary<string, List<KeyValuePair<ModelValidationCapability, int>>>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, int> edit in values)
            {
                ModelValidationCapability capability = FindCapability(edit.Key);
                string relative = capability.ModelRelativePath;
                byte[] currentInput = inputs[relative];
                int currentValue = ModelTextDocument.ReadInteger(currentInput, capability);
                if (!capability.IsValueAllowed(currentValue))
                    throw new InvalidDataException("字段当前值不属于已识别状态；拒绝覆盖：" + capability.StableAddress);
                ValidateProposedValue(capability, edit.Value);
                if (currentValue != edit.Value)
                {
                    List<KeyValuePair<ModelValidationCapability, int>> fileEdits;
                    if (!editsByFile.TryGetValue(relative, out fileEdits))
                    {
                        fileEdits = new List<KeyValuePair<ModelValidationCapability, int>>();
                        editsByFile.Add(relative, fileEdits);
                    }
                    fileEdits.Add(new KeyValuePair<ModelValidationCapability, int>(capability, edit.Value));
                }
            }
            foreach (KeyValuePair<string, List<KeyValuePair<ModelValidationCapability, int>>> fileEdits in editsByFile)
                outputs[fileEdits.Key] = ModelTextDocument.ReplaceIntegers(inputs[fileEdits.Key], fileEdits.Value);

            List<ModelBatchFileChange> changes = new List<ModelBatchFileChange>();
            foreach (FileState state in fileStates.Values)
            {
                byte[] input = inputs[state.RelativePath];
                byte[] output = outputs[state.RelativePath];
                if (!ModelEditService.Sha256(input).Equals(ModelEditService.Sha256(output), StringComparison.OrdinalIgnoreCase))
                    changes.Add(new ModelBatchFileChange(state.RelativePath, state.FullPath, input, output));
            }
            List<ModelBatchValueSnapshot> snapshots = new List<ModelBatchValueSnapshot>();
            foreach (ModelValidationCapability capability in catalog.Capabilities)
            {
                byte[] input = inputs[capability.ModelRelativePath];
                int current = ModelTextDocument.ReadInteger(input, capability);
                int proposed;
                int? proposedValue = values.TryGetValue(capability.Id, out proposed) ? (int?)proposed : null;
                snapshots.Add(new ModelBatchValueSnapshot(capability, fileStates[capability.ModelRelativePath].FullPath, current, proposedValue));
            }
            List<ModelBatchInputFileSnapshot> inputFiles = fileStates.Values
                .OrderBy(state => state.RelativePath, StringComparer.OrdinalIgnoreCase)
                .Select(state => new ModelBatchInputFileSnapshot(state.RelativePath, inputs[state.RelativePath]))
                .ToList();
            ModelEditBatchPlan plan = new ModelEditBatchPlan(changes, snapshots, inputFiles);
            if (publishPendingPlan) pendingPlan = plan;
            return plan;
        }

        internal bool VerifyPlanInputs(ModelEditBatchPlan plan, out string reason)
        {
            reason = null;
            if (plan == null)
            {
                reason = "Model 恢复计划缺少输入快照。";
                return false;
            }
            try
            {
                RequireExecutableIdentity();
                if (plan.InputFiles.Count != fileStates.Count)
                {
                    reason = "Model 恢复计划未覆盖全部受管理输入文件。";
                    return false;
                }
                foreach (ModelBatchInputFileSnapshot snapshot in plan.InputFiles)
                {
                    FileState state;
                    if (!fileStates.TryGetValue(snapshot.RelativePath, out state))
                    {
                        reason = "Model 恢复计划含有未知输入文件：" + snapshot.RelativePath;
                        return false;
                    }
                    EnsureSafePath(state.FullPath);
                    if (!files.FileExists(state.FullPath))
                    {
                        reason = "Model 预览后文件缺失：" + snapshot.RelativePath;
                        return false;
                    }
                    byte[] current = files.ReadAllBytes(state.FullPath);
                    string fingerprint = ModelEditService.Sha256(current);
                    if (!String.Equals(fingerprint, snapshot.InputFingerprint, StringComparison.OrdinalIgnoreCase))
                    {
                        reason = "Model 文件在恢复预览后发生变化；CAS 拒绝覆盖：" + snapshot.RelativePath;
                        return false;
                    }
                }
                return true;
            }
            catch (Exception error)
            {
                reason = "Model 输入复核失败；没有恢复文件：" + error.Message;
                return false;
            }
        }

        public ModelEditBatchPlan PendingPlan { get { return pendingPlan; } }

        internal void AcceptVerifiedExternalPlan(ModelEditBatchPlan plan, bool clearDraft = true)
        {
            if (plan == null) return;
            foreach (ModelBatchFileChange change in plan.FileChanges)
            {
                FileState state;
                if (!fileStates.TryGetValue(change.RelativePath, out state))
                    throw new InvalidDataException("统一计划含有未知 Model 文件，不能登记已验证输出：" + change.RelativePath);
                state.KnownFingerprints.Add(change.OutputFingerprint);
            }
            Dictionary<string, int> observed = new Dictionary<string, int>(observedValues, StringComparer.Ordinal);
            foreach (ModelBatchValueSnapshot value in plan.Values)
                observed[value.CapabilityId] = value.ProposedValue ?? value.CurrentValue;
            observedValues = observed;
            pendingPlan = null;
            if (clearDraft) draftValues.Clear();
            else
            {
                // Explicitly applied fields replace their drafts; unrelated edits survive.
                foreach (ModelBatchValueSnapshot value in plan.Values.Where(item => item.ProposedValue.HasValue))
                    draftValues.Remove(value.CapabilityId);
            }
        }

        internal void ReconcileRestoredFiles(IEnumerable<string> relativePaths)
        {
            if (relativePaths == null) throw new ArgumentNullException("relativePaths");
            RequireExecutableIdentity();
            HashSet<string> requested = new HashSet<string>(relativePaths.Where(path => !String.IsNullOrWhiteSpace(path))
                .Select(path => path.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
            foreach (FileState state in fileStates.Values)
            {
                if (!requested.Contains(state.RelativePath.Replace('\\', '/'))) continue;
                EnsureSafePath(state.FullPath);
                byte[] current = files.ReadAllBytes(state.FullPath);
                List<KeyValuePair<ModelValidationCapability, int>> restoreValues =
                    new List<KeyValuePair<ModelValidationCapability, int>>();
                foreach (ModelValidationCapability capability in state.Capabilities)
                {
                    int value = ModelTextDocument.ReadInteger(current, capability);
                    if (value != capability.BaselineValue)
                    {
                        if (!capability.IsValueAllowed(value))
                            throw new InvalidDataException("恢复后的 Model 字段值不属于已登记的输入状态，拒绝登记缓存：" + capability.StableAddress);
                        restoreValues.Add(new KeyValuePair<ModelValidationCapability, int>(capability, capability.BaselineValue));
                    }
                }
                byte[] reconstructed = ModelTextDocument.ReplaceIntegers(current, restoreValues);
                if (!String.Equals(ModelEditService.Sha256(reconstructed), state.BaselineFingerprint, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("恢复后的 Model 文件仍含能力目录之外的差异，拒绝登记缓存：" + state.RelativePath);
                state.KnownFingerprints.Add(ModelEditService.Sha256(current));
            }
            pendingPlan = null;
            draftValues.Clear();
        }

        public ModelBatchOperationResult ApplyPendingPlan()
        {
            using (GameTransactionLock.Acquire(targetDirectory))
                return ApplyPendingPlanCore();
        }

        private ModelBatchOperationResult ApplyPendingPlanCore()
        {
            if (pendingPlan == null) throw new InvalidOperationException("请先生成多文件预览。");
            return ApplyPlanCore(pendingPlan, true);
        }

        private ModelBatchOperationResult ApplyPlanCore(ModelEditBatchPlan plan, bool clearDraftOnSuccess)
        {
            List<string> affected = new List<string>();
            if (plan.FileChanges.Count == 0)
            {
                pendingPlan = null;
                if (clearDraftOnSuccess) draftValues.Clear();
                return new ModelBatchOperationResult(true, true, "所有选中字段已处于目标值；没有文件差异。", affected);
            }
            if (gameProcesses.IsRunning(executablePath))
                return new ModelBatchOperationResult(false, true, "目标游戏正在运行或进程路径无法核验；没有写入 Model 文件。", affected);

            Dictionary<string, byte[]> currentFiles;
            try
            {
                RequireExecutableIdentity();
                currentFiles = ReadKnownFiles();
                foreach (ModelBatchFileChange change in plan.FileChanges)
                {
                    if (!String.Equals(ModelEditService.Sha256(currentFiles[change.RelativePath]),
                        change.InputFingerprint, StringComparison.OrdinalIgnoreCase))
                    {
                        pendingPlan = null;
                        return new ModelBatchOperationResult(false, false,
                            "Model 文件在预览后发生变化；已丢弃过期计划，没有写入任何文件。", affected);
                    }
                }
            }
            catch (Exception error)
            {
                pendingPlan = null;
                return new ModelBatchOperationResult(false, false,
                    "无法复核应用计划；没有写入任何文件。原因：" + error.Message, affected);
            }

            GameFileTransactionResult result = new GameFileTransaction(targetDirectory, files, gameProcesses)
                .ApplyAtomically("Model 编辑", plan.FileChanges.Select(change =>
                    new GameFileChangeSnapshot(change.RelativePath, change.InputBytes, change.OutputBytes)));
            if (result.Succeeded)
            {
                foreach (ModelBatchFileChange change in plan.FileChanges)
                    fileStates[change.RelativePath].KnownFingerprints.Add(change.OutputFingerprint);
                if (clearDraftOnSuccess) draftValues.Clear();
            }
            pendingPlan = null;
            return new ModelBatchOperationResult(result.Succeeded, result.TargetMatchesExpectedState,
                result.Message, result.ChangedFiles);
        }

        public ModelEditBatchPlan CreateRestoreOriginalPlan()
        {
            Dictionary<string, int> originalValues = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (ModelValidationCapability capability in catalog.Capabilities)
                originalValues.Add(capability.Id, capability.BaselineValue);
            SetValues(originalValues);
            return CreatePlan();
        }

        public ModelBatchOperationResult RestoreOriginal()
        {
            using (GameTransactionLock.Acquire(targetDirectory))
            {
                CreateRestoreOriginalPlan();
                return ApplyPendingPlan();
            }
        }

        public ModelBatchOperationResult ExportPendingPlan(string destinationDirectory)
        {
            if (pendingPlan == null) throw new InvalidOperationException("请先生成多文件预览。");
            ModelEditBatchPlan plan = pendingPlan;
            RequireExecutableIdentity();
            Dictionary<string, byte[]> currentFiles = ReadKnownFiles();
            foreach (ModelBatchFileChange change in plan.FileChanges)
            {
                if (!String.Equals(ModelEditService.Sha256(currentFiles[change.RelativePath]),
                    change.InputFingerprint, StringComparison.OrdinalIgnoreCase))
                {
                    pendingPlan = null;
                    return new ModelBatchOperationResult(false, false,
                        "Model 文件在预览后发生变化；已丢弃过期计划，没有导出。", new List<string>());
                }
            }

            string exportRoot = Path.GetFullPath(destinationDirectory);
            if (IsWithinDirectory(exportRoot, targetDirectory) || String.Equals(exportRoot, Path.GetFullPath(targetDirectory), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Model 导出目录不能位于目标游戏目录内。");
            EnsureSafePath(exportRoot);
            files.CreateDirectory(exportRoot);
            EnsureSafePath(exportRoot);
            string manifestPath = Path.Combine(exportRoot, "ZeusTweaker-model-export-manifest.json");
            EnsureSafePath(manifestPath);
            if (files.FileExists(manifestPath)) throw new IOException("导出清单已存在；请选择新的空目录。");

            List<string> written = new List<string>();
            List<string> leftovers = new List<string>();
            try
            {
                List<Dictionary<string, object>> manifestFiles = new List<Dictionary<string, object>>();
                foreach (ModelBatchFileChange change in plan.FileChanges)
                {
                    string outputPath = ResolveTargetPath(exportRoot, change.RelativePath);
                    string outputDirectory = Path.GetDirectoryName(outputPath);
                    EnsureSafePath(outputDirectory);
                    files.CreateDirectory(outputDirectory);
                    EnsureSafePath(outputPath);
                    if (files.FileExists(outputPath)) throw new IOException("导出目标文件已存在：" + outputPath);
                    written.Add(outputPath);
                    files.WriteAllBytes(outputPath, change.OutputBytes);
                    if (!String.Equals(ModelEditService.Sha256(files.ReadAllBytes(outputPath)),
                        change.OutputFingerprint, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("导出文件指纹校验失败：" + change.RelativePath);
                    Dictionary<string, object> item = new Dictionary<string, object>();
                    item["relative_path"] = change.RelativePath;
                    item["source_sha256"] = change.InputFingerprint;
                    item["output_sha256"] = change.OutputFingerprint;
                    manifestFiles.Add(item);
                }
                GameVersionIdentity identity = GameVersionIdentityService.InspectExecutable(executablePath, files, gameProcesses);
                Dictionary<string, object> manifest = new Dictionary<string, object>();
                manifest["schema_version"] = 1;
                manifest["edition"] = identity.Edition;
                manifest["target_executable_sha256"] = identity.Sha256;
                manifest["operation"] = "model-batch-export";
                manifest["created_utc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                manifest["files"] = manifestFiles.ToArray();
                EnsureSafePath(manifestPath);
                written.Add(manifestPath);
                files.WriteAllText(manifestPath, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(manifest));
                return new ModelBatchOperationResult(true, true,
                    "已导出多文件 Model 变更与适配清单；源游戏目录未改变。", written);
            }
            catch (Exception error)
            {
                foreach (string path in written.AsEnumerable().Reverse())
                {
                    try { if (files.FileExists(path)) files.DeleteFile(path); }
                    catch { leftovers.Add(path); }
                    try { if (files.FileExists(path)) leftovers.Add(path); }
                    catch { leftovers.Add(path + "（状态无法确认）"); }
                }
                string cleanup = leftovers.Count == 0
                    ? "已清理不完整导出。"
                    : "清理失败，残留路径请手动处理：" + String.Join("；", leftovers.Distinct().ToArray());
                return new ModelBatchOperationResult(false, true,
                    "多文件导出失败；" + cleanup + "源游戏目录未改变。原因：" + error.Message, written);
            }
        }

        private void LoadFileState(FileState state)
        {
            EnsureSafePath(state.FullPath);
            if (!files.FileExists(state.FullPath))
                throw new FileNotFoundException("目标缺少能力清单要求的 Model 文件。", state.FullPath);
            byte[] current = files.ReadAllBytes(state.FullPath);
            string currentFingerprint = ModelEditService.Sha256(current);
            List<KeyValuePair<ModelValidationCapability, int>> restoreValues =
                new List<KeyValuePair<ModelValidationCapability, int>>();
            foreach (ModelValidationCapability capability in state.Capabilities)
            {
                int value = ModelTextDocument.ReadInteger(current, capability);
                if (value != capability.BaselineValue)
                {
                    if (!capability.IsValueAllowed(value))
                        throw new InvalidDataException("Model 文件含未知字段值，编辑入口保持禁用：" + capability.StableAddress);
                    restoreValues.Add(new KeyValuePair<ModelValidationCapability, int>(capability, capability.BaselineValue));
                }
            }
            byte[] candidateBaseline = ModelTextDocument.ReplaceIntegers(current, restoreValues);
            string reconstructedFingerprint = ModelEditService.Sha256(candidateBaseline);
            if (!String.Equals(reconstructedFingerprint, state.BaselineFingerprint, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Model 文件不是基准或已登记字段值组合；检测到其它或未知变化，编辑入口保持禁用：" + state.RelativePath);
            state.BaselineBytes = candidateBaseline;
            state.KnownFingerprints.Add(state.BaselineFingerprint);
            state.KnownFingerprints.Add(currentFingerprint);
        }

        private Dictionary<string, byte[]> ReadKnownFiles()
        {
            Dictionary<string, byte[]> results = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (FileState state in fileStates.Values)
            {
                byte[] contents = files.ReadAllBytes(state.FullPath);
                string fingerprint = ModelEditService.Sha256(contents);
                if (!state.KnownFingerprints.Contains(fingerprint))
                    throw new InvalidDataException("Model 文件指纹不属于本会话识别的基准或已知结果：" + state.FullPath);
                results.Add(state.RelativePath, contents);
            }
            return results;
        }

        private ModelValidationCapability FindCapability(string id)
        {
            ModelValidationCapability capability;
            if (String.IsNullOrEmpty(id) || !capabilities.TryGetValue(id, out capability))
                throw new KeyNotFoundException("能力清单中没有 Model 字段能力：" + id);
            return capability;
        }

        private static void ValidateProposedValue(ModelValidationCapability capability, int value)
        {
            if (capability.IsValueAllowed(value)) return;
            if (capability.HasGeneralBounds)
                throw new InvalidOperationException("当前只允许已验证范围 " + capability.MinimumValue.ToString(CultureInfo.InvariantCulture) +
                    "～" + capability.MaximumValue.ToString(CultureInfo.InvariantCulture) + " 内的整数值。");
            throw new InvalidOperationException("当前值超出已登记可写入范围，且不属于 schema 明确开放的 Int32 输入：" + capability.StableAddress);
        }

        private void RequireExecutableIdentity()
        {
            if (!files.FileExists(executablePath)) throw new FileNotFoundException("目标目录缺少 Zeus.exe。", executablePath);
            GameVersionIdentity identity = GameVersionIdentityService.InspectExecutable(executablePath, files, gameProcesses);
            if (!identity.SupportsModelEditing)
            {
                if (identity.Family == GameVersionFamily.Unknown)
                {
                    throw new InvalidDataException("Zeus.exe 版本身份未识别；未知版本仅可只读诊断，禁止修改 Model。");
                }
                if (identity.Family == GameVersionFamily.OfficialChinese)
                {
                    throw new InvalidDataException("当前目标为《宙斯：众神之王》官方中文版（本体无资料片）；未开放波塞冬资料片 Model 编辑。");
                }
                if (identity.Family == GameVersionFamily.ChineseB042)
                {
                    throw new InvalidDataException("当前目标为旧版汉化（b042 布局；待迁移/未开放写入）；禁止修改 Model。");
                }
                throw new InvalidDataException("Zeus.exe 当前版本身份未开放 Model 编辑：" + identity.Edition);
            }
        }

        private static void EnsureSafePath(string path)
        {
            if (ExecutablePatchService.HasReparsePointInPath(path))
                throw new InvalidDataException("路径包含 junction 或符号链接；操作已停止以避免写入目标目录之外的文件：" + path);
        }

        private static bool IsWithinDirectory(string path, string directory)
        {
            string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveTargetPath(string root, string relativePath)
        {
            if (String.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
                throw new InvalidDataException("能力清单中的 Model 路径必须是有效相对路径。");
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullPath = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("能力清单中的 Model 路径越出游戏目录。");
            return fullPath;
        }
    }
}
