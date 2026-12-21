using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    public sealed class ModelFieldSchemaEntry
    {
        public string Difficulty { get; private set; }
        public string ModelRelativePath { get; private set; }
        public string BaselineFileSha256 { get; private set; }
        public string Section { get; private set; }
        public string ObjectName { get; private set; }
        public int OccurrenceIndex { get; private set; }
        public string RowCategory { get; private set; }
        public string UnitSubtype { get; private set; }
        public string FigureGroupId { get; private set; }
        public string FigureGroupDisplayName { get; private set; }
        public string Field { get; private set; }
        public int ColumnIndex { get; private set; }
        public string BaselineText { get; private set; }
        public bool IsKnownField { get; private set; }
        public bool IsCapabilityEligible { get; private set; }
        public string CapabilityIneligibleReason { get; private set; }
        public string StableAddress { get; private set; }

        internal ModelFieldSchemaEntry(string difficulty, string path, string fingerprint, string section,
            string objectName, int occurrenceIndex, string rowCategory, string field, int columnIndex,
            string baselineText, bool isKnownField)
            : this(difficulty, path, fingerprint, section, objectName, occurrenceIndex, rowCategory,
                String.Empty, field, columnIndex, baselineText, isKnownField, String.Empty)
        {
        }

        internal ModelFieldSchemaEntry(string difficulty, string path, string fingerprint, string section,
            string objectName, int occurrenceIndex, string rowCategory, string unitSubtype, string field,
            int columnIndex, string baselineText, bool isKnownField, string capabilityIneligibleReason)
        {
            Difficulty = difficulty;
            ModelRelativePath = path;
            BaselineFileSha256 = fingerprint;
            Section = section;
            ObjectName = objectName;
            OccurrenceIndex = occurrenceIndex;
            RowCategory = rowCategory;
            UnitSubtype = unitSubtype ?? String.Empty;
            FigureGroupId = FigureTargetGroupCatalog.GetGroupId(rowCategory);
            FigureGroupDisplayName = FigureTargetGroupCatalog.GetDisplayName(rowCategory);
            Field = field;
            ColumnIndex = columnIndex;
            BaselineText = baselineText;
            IsKnownField = isKnownField;
            CapabilityIneligibleReason = capabilityIneligibleReason ?? String.Empty;
            IsCapabilityEligible = IsEligibleCategory(rowCategory) || FigureTargetGroupCatalog.IsSelectableFigureCategory(rowCategory);
            if (!String.IsNullOrEmpty(CapabilityIneligibleReason)) IsCapabilityEligible = false;
            if (!isKnownField) IsCapabilityEligible = false;
            StableAddress = ModelRelativePath + "|" + Difficulty + "|" + Section + "|" + ObjectName + "#" +
                OccurrenceIndex.ToString(CultureInfo.InvariantCulture) + "|" + Field + "@" +
                ColumnIndex.ToString(CultureInfo.InvariantCulture);
        }

        private static bool IsEligibleCategory(string category)
        {
            return String.Equals(category, "building-candidate", StringComparison.Ordinal) ||
                String.Equals(category, "house-building-record", StringComparison.Ordinal) ||
                String.Equals(category, "elite-house-building-record", StringComparison.Ordinal) ||
                String.Equals(category, "regular-house", StringComparison.Ordinal) ||
                String.Equals(category, "elite-house", StringComparison.Ordinal) ||
                String.Equals(category, "shared-tax-rate", StringComparison.Ordinal) ||
                String.Equals(category, "tax-sentiment", StringComparison.Ordinal);
        }
    }

    public sealed class ModelFieldSchema
    {
        public string Edition { get; private set; }
        public ReadOnlyCollection<ModelFieldSchemaEntry> Entries { get; private set; }
        private readonly Dictionary<string, string> baselineByPath;
        private readonly Dictionary<string, ModelFieldSchemaEntry> entriesByAddress;

        private ModelFieldSchema(string edition, IList<ModelFieldSchemaEntry> entries)
        {
            Edition = edition;
            Entries = new ReadOnlyCollection<ModelFieldSchemaEntry>(new List<ModelFieldSchemaEntry>(entries));
            baselineByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            entriesByAddress = new Dictionary<string, ModelFieldSchemaEntry>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModelFieldSchemaEntry entry in entries)
            {
                if (!addresses.Add(entry.StableAddress)) throw new InvalidDataException("静态 Model 字段结构包含重复地址：" + entry.StableAddress);
                entriesByAddress.Add(entry.StableAddress, entry);
                string previous;
                if (baselineByPath.TryGetValue(entry.ModelRelativePath, out previous) &&
                    !String.Equals(previous, entry.BaselineFileSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("同一静态 Model 文件声明了多个基准指纹：" + entry.ModelRelativePath);
                baselineByPath[entry.ModelRelativePath] = entry.BaselineFileSha256;
            }
        }

        public static ModelFieldSchema Load(string path)
        {
            string sibling = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), "figure-field-schema.json");
            if (!File.Exists(sibling)) throw new FileNotFoundException("缺少 T05 人物字段静态目录。", sibling);
            return Load(path, sibling);
        }

        public static ModelFieldSchema Load(string path, string figureSchemaPath)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("缺少 ENG Model 只读字段结构。", path);
            string figureSchemaJson = String.Empty;
            if (!String.IsNullOrWhiteSpace(figureSchemaPath))
            {
                if (!File.Exists(figureSchemaPath)) throw new FileNotFoundException("缺少 T05 人物字段静态目录。", figureSchemaPath);
                figureSchemaJson = File.ReadAllText(figureSchemaPath);
            }
            return LoadJson(File.ReadAllText(path), figureSchemaJson);
        }

        internal static ModelFieldSchema LoadEmbedded()
        {
            Dictionary<string, object>[] roots = ModelSchemaDataReader.LoadEmbedded();
            return LoadRoots(roots[0], roots[1]);
        }

        private static ModelFieldSchema LoadJson(string modelSchemaJson, string figureSchemaJson)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 10 * 1024 * 1024;
            Dictionary<string, object> root = serializer.DeserializeObject(modelSchemaJson) as Dictionary<string, object>;
            Dictionary<string, object> figureRoot = null;
            if (!String.IsNullOrWhiteSpace(figureSchemaJson))
            {
                figureRoot = new JavaScriptSerializer { MaxJsonLength = 24 * 1024 * 1024 }.DeserializeObject(figureSchemaJson) as Dictionary<string, object>;
                if (figureRoot == null) throw new InvalidDataException("人物字段目录版本或游戏版本与 Model 字段目录不一致。");
            }
            return LoadRoots(root, figureRoot);
        }

        private static ModelFieldSchema LoadRoots(Dictionary<string, object> root, Dictionary<string, object> figureRoot)
        {
            if (root == null || ReadInt(root, "schema_version") != 1)
                throw new InvalidDataException("不支持的 Model 字段结构版本。" );
            Dictionary<string, object> provenance = root["provenance"] as Dictionary<string, object>;
            if (provenance == null || Convert.ToBoolean(provenance["static_values_are_gameplay_validated"], CultureInfo.InvariantCulture))
                throw new InvalidDataException("静态 Model 数据不能被标记为游戏效果验证记录。" );
            string edition = ReadString(root, "edition");
            List<ModelFieldSchemaEntry> entries = new List<ModelFieldSchemaEntry>();
            object[] modelFiles = root["model_files"] as object[];
            if (modelFiles == null || modelFiles.Length != 5) throw new InvalidDataException("ENG Model 字段结构必须包含五个难度文件。" );
            HashSet<string> difficulties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object modelFileObject in modelFiles)
            {
                Dictionary<string, object> modelFile = modelFileObject as Dictionary<string, object>;
                if (modelFile == null) throw new InvalidDataException("Model 字段结构包含无效难度文件。" );
                string difficulty = ReadDifficultyId(ReadString(modelFile, "source_difficulty"));
                if (!difficulties.Add(difficulty)) throw new InvalidDataException("Model 字段结构包含重复难度文件。" );
                string relativePath = ReadString(modelFile, "model_relative_path");
                string fingerprint = ReadString(modelFile, "baseline_sha256");
                object[] records = modelFile["records"] as object[];
                if (records == null) throw new InvalidDataException("Model 字段结构缺少记录。" );
                foreach (object recordObject in records)
                {
                    Dictionary<string, object> record = recordObject as Dictionary<string, object>;
                    if (record == null) throw new InvalidDataException("Model 字段结构包含无效记录。" );
                    string section = ReadString(record, "section");
                    string category = ReadString(record, "row_category");
                    if (String.Equals(category, "placeholder", StringComparison.Ordinal) ||
                        String.Equals(category, "identity-ambiguous", StringComparison.Ordinal)) continue;
                    string objectName = ReadString(record, "object");
                    int occurrence = ReadInt(record, "occurrence_index");
                    object[] fields = record["fields"] as object[];
                    if (fields == null) throw new InvalidDataException("Model 字段结构缺少字段映射。" );
                    foreach (object fieldObject in fields)
                    {
                        Dictionary<string, object> field = fieldObject as Dictionary<string, object>;
                        if (field == null) throw new InvalidDataException("Model 字段结构包含无效字段。" );
                        entries.Add(new ModelFieldSchemaEntry(difficulty, relativePath, fingerprint, section,
                            objectName, occurrence, category, ReadString(field, "name"), ReadInt(field, "column_index"),
                            ReadString(field, "baseline_value"), Convert.ToBoolean(field["known_field"], CultureInfo.InvariantCulture)));
                    }
                }
            }

            Dictionary<string, object> tax = root["tax_sentiment"] as Dictionary<string, object>;
            if (tax == null) throw new InvalidDataException("Model 字段结构缺少共享税率/民意表。" );
            string taxPath = ReadString(tax, "model_relative_path");
            string taxFingerprint = ReadString(tax, "baseline_sha256");
            object[] taxRows = tax["rows"] as object[];
            if (taxRows == null || taxRows.Length != 7) throw new InvalidDataException("税率/民意表应包含七个 coverage 行。" );
            foreach (object taxRowObject in taxRows)
            {
                Dictionary<string, object> taxRow = taxRowObject as Dictionary<string, object>;
                if (taxRow == null) throw new InvalidDataException("税率/民意表包含无效行。" );
                string coverage = ReadString(taxRow, "coverage");
                Dictionary<string, object> rate = taxRow["tax_rate"] as Dictionary<string, object>;
                entries.Add(new ModelFieldSchemaEntry("Shared", taxPath, taxFingerprint, "TAX", coverage, 0,
                    "shared-tax-rate", "TAX_RATE", ReadInt(rate, "column_index"), ReadString(rate, "baseline_value"), true));
                object[] sentiments = taxRow["sentiment"] as object[];
                if (sentiments == null || sentiments.Length != 5) throw new InvalidDataException("税表民意列必须显式映射五个难度。" );
                foreach (object sentimentObject in sentiments)
                {
                    Dictionary<string, object> sentiment = sentimentObject as Dictionary<string, object>;
                    if (sentiment == null) throw new InvalidDataException("税表包含无效民意字段。" );
                    entries.Add(new ModelFieldSchemaEntry(ReadDifficultyId(ReadString(sentiment, "difficulty")), taxPath,
                        taxFingerprint, "TAX", coverage, 0, "tax-sentiment", "SENTIMENT",
                        ReadInt(sentiment, "column_index"), ReadString(sentiment, "baseline_value"), true));
                }
            }
            if (figureRoot != null) AddFigureEntries(figureRoot, edition, entries);
            return new ModelFieldSchema(edition, entries);
        }

        private static void AddFigureEntries(Dictionary<string, object> root, string expectedEdition, IList<ModelFieldSchemaEntry> entries)
        {
            if (root == null || ReadInt(root, "schema_version") != 1 ||
                !String.Equals(ReadString(root, "edition"), expectedEdition, StringComparison.Ordinal))
                throw new InvalidDataException("人物字段目录版本或游戏版本与 Model 字段目录不一致。");
            Dictionary<string, object> provenance = root["provenance"] as Dictionary<string, object>;
            if (provenance == null || ReadBoolean(provenance, "static_values_are_gameplay_validated") ||
                !ReadBoolean(root, "difficulty_identity_sets_match"))
                throw new InvalidDataException("人物静态字段目录不得伪装成实测值，且五难度对象集合必须一致。");
            object[] difficulties = root["difficulties"] as object[];
            if (difficulties == null || difficulties.Length != 5)
                throw new InvalidDataException("人物字段目录必须明确包含五个难度文件。");
            HashSet<string> seenDifficulties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object difficultyObject in difficulties)
            {
                Dictionary<string, object> difficulty = difficultyObject as Dictionary<string, object>;
                if (difficulty == null) throw new InvalidDataException("人物字段目录包含无效难度文件。");
                string difficultyId = ReadDifficultyId(ReadString(difficulty, "difficulty"));
                string relativePath = ReadString(difficulty, "model_relative_path");
                string fingerprint = ReadString(difficulty, "baseline_sha256");
                bool validFingerprint = fingerprint.Length == 64;
                foreach (char character in fingerprint)
                    if (!Uri.IsHexDigit(character)) validFingerprint = false;
                if (!seenDifficulties.Add(difficultyId) || !seenPaths.Add(relativePath) ||
                    !relativePath.StartsWith("Model/", StringComparison.OrdinalIgnoreCase) ||
                    Path.IsPathRooted(relativePath) || !validFingerprint)
                    throw new InvalidDataException("人物字段目录中的难度、路径或基准指纹无效。");
                object[] records = difficulty["records"] as object[];
                int declaredCount = ReadInt(difficulty, "record_count");
                if (records == null || records.Length != declaredCount || records.Length == 0)
                    throw new InvalidDataException("人物字段目录记录数与声明不一致。");
                HashSet<string> recordAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (object recordObject in records)
                {
                    Dictionary<string, object> record = recordObject as Dictionary<string, object>;
                    if (record == null) throw new InvalidDataException("人物字段目录包含无效对象记录。");
                    string section = ReadString(record, "section");
                    string objectName = ReadString(record, "object");
                    string category = ReadString(record, "row_category");
                    string subtype = ReadString(record, "unit_subtype");
                    int occurrence = ReadInt(record, "occurrence_index");
                    if (String.IsNullOrEmpty(section) || String.IsNullOrEmpty(objectName) || occurrence < 0)
                        throw new InvalidDataException("人物字段目录缺少对象/分类地址。");
                    string rowKey = section + "|" + objectName + "#" + occurrence.ToString(CultureInfo.InvariantCulture);
                    if (!recordAddresses.Add(rowKey)) throw new InvalidDataException("人物字段目录存在重复对象地址：" + rowKey);
                    if (!FigureTargetGroupCatalog.IsSelectableFigureCategory(category)) continue;
                    object[] fields = record["fields"] as object[];
                    if (fields == null || fields.Length == 0) throw new InvalidDataException("人物对象缺少字段映射。");
                    HashSet<string> seenFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    HashSet<int> seenColumns = new HashSet<int>();
                    Dictionary<string, int> numericValues = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    List<Dictionary<string, object>> parsedFields = new List<Dictionary<string, object>>();
                    foreach (object fieldObject in fields)
                    {
                        Dictionary<string, object> field = fieldObject as Dictionary<string, object>;
                        if (field == null) throw new InvalidDataException("人物对象字段映射格式无效。");
                        string name = ReadString(field, "name");
                        int column = ReadInt(field, "column_index");
                        int value = ReadInt(field, "baseline_value");
                        if (String.IsNullOrEmpty(name) || column < 2 || !seenFields.Add(name) ||
                            !seenColumns.Add(column) ||
                            ReadBoolean(field, "gameplay_validated"))
                            throw new InvalidDataException("人物字段目录存在重复、无效或被错误标为实测的字段。");
                        numericValues.Add(name, value);
                        parsedFields.Add(field);
                    }
                    if (!numericValues.ContainsKey("Type") || !numericValues.ContainsKey("HitPoints") ||
                        !numericValues.ContainsKey("MissileAttack") || !numericValues.ContainsKey("MissileRate") ||
                        !numericValues.ContainsKey("Speed"))
                        throw new InvalidDataException("人物字段目录缺少固定的属性列映射。");
                    bool hasRangedAttack = numericValues["MissileAttack"] > 0;
                    foreach (Dictionary<string, object> field in parsedFields)
                    {
                        string name = ReadString(field, "name");
                        string ineligibleReason = String.Empty;
                        if (name == "MissileAttack" || name == "MissileRange" || name == "MissileRate")
                        {
                            if (!hasRangedAttack) ineligibleReason = "原版记录没有远程攻击；禁止添加远程能力。";
                        }
                        if (name == "Speed" && String.Equals(objectName, "Tower Sentry", StringComparison.Ordinal))
                            ineligibleReason = "固定塔楼守卫不开放移速修改。";
                        bool known = FigureTargetGroupCatalog.IsKnownFigureField(name);
                        if (String.Equals(category, "city-service-speed-only", StringComparison.Ordinal) &&
                            !String.Equals(name, "Speed", StringComparison.Ordinal))
                            known = false;
                        entries.Add(new ModelFieldSchemaEntry(difficultyId, relativePath, fingerprint, section,
                            objectName, occurrence, category, subtype, name, ReadInt(field, "column_index"),
                            ReadInt(field, "baseline_value").ToString(CultureInfo.InvariantCulture), known, ineligibleReason));
                    }
                }
            }
            if (seenDifficulties.Count != 5)
                throw new InvalidDataException("人物字段目录必须具有五个不同难度文件。");
        }

        public bool TryGetBaselineFingerprint(string relativePath, out string fingerprint)
        {
            return baselineByPath.TryGetValue(relativePath, out fingerprint);
        }

        public bool TryGetEntry(string stableAddress, out ModelFieldSchemaEntry entry)
        {
            return entriesByAddress.TryGetValue(stableAddress, out entry);
        }

        private static string ReadDifficultyId(string label)
        {
            if (String.Equals(label, "Very Easy", StringComparison.OrdinalIgnoreCase)) return "VeryEasy";
            if (String.Equals(label, "VeryHard", StringComparison.OrdinalIgnoreCase)) return "VeryHard";
            if (String.Equals(label, "Impossible", StringComparison.OrdinalIgnoreCase)) return "VeryHard";
            return label;
        }

        private static string ReadString(Dictionary<string, object> value, string key)
        {
            object item;
            return value.TryGetValue(key, out item) ? Convert.ToString(item, CultureInfo.InvariantCulture) : String.Empty;
        }

        private static int ReadInt(Dictionary<string, object> value, string key)
        {
            object item;
            if (!value.TryGetValue(key, out item)) throw new InvalidDataException("Model 字段结构缺少数值：" + key);
            return Convert.ToInt32(item, CultureInfo.InvariantCulture);
        }

        private static bool ReadBoolean(Dictionary<string, object> value, string key)
        {
            object item;
            return value.TryGetValue(key, out item) && Convert.ToBoolean(item, CultureInfo.InvariantCulture);
        }
    }

    public sealed class ModelFieldInventoryValue
    {
        public string CapabilityId { get; private set; }
        public string StableAddress { get; private set; }
        public string Difficulty { get; private set; }
        public string ModelRelativePath { get; private set; }
        public string Section { get; private set; }
        public string ObjectName { get; private set; }
        public int OccurrenceIndex { get; private set; }
        public string RowCategory { get; private set; }
        public string UnitSubtype { get; private set; }
        public string FigureGroupId { get; private set; }
        public string FigureGroupDisplayName { get; private set; }
        public string Field { get; private set; }
        public string BaselineText { get; private set; }
        public string CurrentText { get; private set; }
        public string VerifiedBoundary { get; private set; }
        public bool TrialAvailable { get; private set; }
        public string CandidateInputConstraint { get; private set; }
        public bool IsWritable { get; private set; }
        public bool IsCapabilityEligible { get; private set; }
        public string ReadOnlyReason { get; private set; }

        internal ModelFieldInventoryValue(ModelFieldSchemaEntry entry, string currentText,
            ModelValidationCapability capability, bool fileStateKnown)
        {
            StableAddress = entry.StableAddress;
            Difficulty = entry.Difficulty;
            ModelRelativePath = entry.ModelRelativePath;
            Section = entry.Section;
            ObjectName = entry.ObjectName;
            OccurrenceIndex = entry.OccurrenceIndex;
            RowCategory = entry.RowCategory;
            UnitSubtype = entry.UnitSubtype;
            FigureGroupId = entry.FigureGroupId;
            FigureGroupDisplayName = entry.FigureGroupDisplayName;
            Field = entry.Field;
            BaselineText = entry.BaselineText;
            CurrentText = currentText;
            TrialAvailable = capability != null && capability.TrialAvailable;
            CandidateInputConstraint = TrialAvailable ? capability.CandidateInputConstraint : String.Empty;
            IsCapabilityEligible = entry.IsCapabilityEligible;
            IsWritable = capability != null && fileStateKnown && entry.IsKnownField && IsCapabilityEligible;
            CapabilityId = IsWritable ? capability.Id : null;
            VerifiedBoundary = IsWritable ? DescribeBoundary(capability) : "未验证；只读";
            if (!entry.IsKnownField) ReadOnlyReason = "字段语义未映射；原样保留。";
            else if (!entry.IsCapabilityEligible) ReadOnlyReason = String.IsNullOrEmpty(entry.CapabilityIneligibleReason)
                ? "对象类别或字段不适用于修改；原样保留。" : entry.CapabilityIneligibleReason;
            else if (!fileStateKnown) ReadOnlyReason = "Model 文件不是已知基准/能力组合；只读。";
            else if (capability == null) ReadOnlyReason = "没有该字段的游戏效果能力记录；只读。";
            else ReadOnlyReason = "已登记字段能力。";
        }

        private static string DescribeBoundary(ModelValidationCapability capability)
        {
            if (capability.HasGeneralBounds)
                return capability.MinimumValue.ToString(CultureInfo.InvariantCulture) + "～" +
                    capability.MaximumValue.ToString(CultureInfo.InvariantCulture);
            List<string> values = new List<string>();
            foreach (int value in capability.VerifiedValues) values.Add(value.ToString(CultureInfo.InvariantCulture));
            return String.Join("、", values.ToArray());
        }
    }

    public sealed class ModelFieldInventoryService
    {
        private readonly string targetDirectory;
        private readonly ModelFieldSchema schema;
        private readonly ModelCapabilityCatalog capabilities;
        private readonly IModelFileOperations files;
        private readonly Dictionary<string, ModelValidationCapability> capabilitiesByAddress;

        public ModelFieldInventoryService(string targetDirectory, ModelFieldSchema schema,
            ModelCapabilityCatalog capabilities, IModelFileOperations files)
        {
            if (String.IsNullOrWhiteSpace(targetDirectory) || schema == null || capabilities == null || files == null)
                throw new ArgumentNullException();
            this.targetDirectory = Path.GetFullPath(targetDirectory);
            this.schema = schema;
            this.capabilities = capabilities;
            this.files = files;
            capabilitiesByAddress = capabilities.Capabilities.ToDictionary(item => item.StableAddress, StringComparer.OrdinalIgnoreCase);
        }

        public ReadOnlyCollection<ModelFieldInventoryValue> ReadCurrent()
        {
            Dictionary<string, byte[]> contentsByPath = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, bool> knownStateByPath = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (ModelFieldSchemaEntry entry in schema.Entries)
            {
                if (contentsByPath.ContainsKey(entry.ModelRelativePath)) continue;
                string fullPath = ResolveTargetPath(entry.ModelRelativePath);
                EnsureSafePath(fullPath);
                if (!files.FileExists(fullPath)) throw new FileNotFoundException("目标缺少 Model 字段盘点所需文件。", fullPath);
                byte[] current = files.ReadAllBytes(fullPath);
                contentsByPath.Add(entry.ModelRelativePath, current);
                knownStateByPath.Add(entry.ModelRelativePath, MatchesKnownBaseline(entry.ModelRelativePath, current, entry.BaselineFileSha256));
            }

            List<ModelFieldInventoryValue> values = new List<ModelFieldInventoryValue>();
            foreach (ModelFieldSchemaEntry entry in schema.Entries)
            {
                string current = ModelTextDocument.ReadText(contentsByPath[entry.ModelRelativePath], entry.Section,
                    entry.ObjectName, entry.ColumnIndex, entry.OccurrenceIndex);
                ModelValidationCapability capability;
                capabilitiesByAddress.TryGetValue(entry.StableAddress, out capability);
                values.Add(new ModelFieldInventoryValue(entry, current, capability, knownStateByPath[entry.ModelRelativePath]));
            }
            return new ReadOnlyCollection<ModelFieldInventoryValue>(values);
        }

        private bool MatchesKnownBaseline(string relativePath, byte[] current, string expectedBaselineFingerprint)
        {
            List<KeyValuePair<ModelValidationCapability, int>> restoreValues =
                new List<KeyValuePair<ModelValidationCapability, int>>();
            foreach (ModelValidationCapability capability in capabilities.Capabilities.Where(item =>
                String.Equals(item.ModelRelativePath, relativePath, StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    int currentValue = ModelTextDocument.ReadInteger(current, capability);
                    if (currentValue == capability.BaselineValue) continue;
                    if (!capability.IsValueAllowed(currentValue)) return false;
                    restoreValues.Add(new KeyValuePair<ModelValidationCapability, int>(capability, capability.BaselineValue));
                }
                catch { return false; }
            }
            byte[] candidateBaseline = ModelTextDocument.ReplaceIntegers(current, restoreValues);
            return String.Equals(ModelEditService.Sha256(candidateBaseline), expectedBaselineFingerprint,
                StringComparison.OrdinalIgnoreCase);
        }

        private string ResolveTargetPath(string relativePath)
        {
            if (String.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
                throw new InvalidDataException("Model 字段结构中的目标路径必须是相对路径。" );
            string root = targetDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullPath = Path.GetFullPath(Path.Combine(targetDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Model 字段结构路径越出游戏目录。" );
            return fullPath;
        }

        private static void EnsureSafePath(string path)
        {
            if (ExecutablePatchService.HasReparsePointInPath(path))
                throw new InvalidDataException("Model 只读盘点路径包含 junction 或符号链接：" + path);
        }
    }
}
